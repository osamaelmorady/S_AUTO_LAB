using System;
using System.Collections;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>
    /// Single entry point of the voice assistant. Hook XR / UI events to:
    ///   AI_Listen()  - start recording              (Idle      -> Listening)
    ///   AI_Speak()   - stop recording and answer    (Listening -> Processing -> Speaking -> Idle)
    ///   AI_Toggle()  - one event for both
    ///   AI_Cancel()  - abort whatever is running and return to Idle
    ///
    /// The work is delegated to four modules found through their interfaces, so any of them
    /// can be replaced without touching this class:
    ///   ISpeechRecorder -> ISpeechToText -> IChatService -> ITextToSpeech
    /// </summary>
    [DisallowMultipleComponent]
    public class AI_Server_Controller : MonoBehaviour
    {
        [Header("Modules (empty = auto-found on this GameObject or its children)")]
        [Tooltip("Component implementing ISpeechRecorder, e.g. MicrophoneController.")]
        [SerializeField] private MonoBehaviour recorder;

        [Tooltip("Component implementing ISpeechToText, e.g. SpeechToTextService.")]
        [SerializeField] private MonoBehaviour speechToText;

        [Tooltip("Component implementing IChatService, e.g. LLMChatService.")]
        [SerializeField] private MonoBehaviour chat;

        [Tooltip("Optional. Component implementing ITextToSpeech, e.g. TextToSpeechService.")]
        [SerializeField] private MonoBehaviour textToSpeech;

        [Header("Behaviour")]
        [Tooltip("Read the reply aloud. It is always logged and sent through On Response.")]
        [SerializeField] private bool speakResponses = true;

        [Tooltip("Run AI_Speak automatically when the recorder reaches its maximum length.")]
        [SerializeField] private bool autoSpeakAtRecordingLimit = true;

        [Tooltip("Ignore AI_Listen calls arriving this soon after the previous one.")]
        [SerializeField, Min(0f)] private float listenDebounceSeconds = 0.35f;

        [Header("Events")]
        public AssistantStateEvent onStateChanged = new AssistantStateEvent();
        public StringEvent onTranscription = new StringEvent();
        public StringEvent onResponse = new StringEvent();
        public StringEvent onError = new StringEvent();

        public AssistantState State { get; private set; } = AssistantState.Idle;
        public bool IsBusy => State == AssistantState.Processing || State == AssistantState.Speaking;
        public event Action<AssistantState> StateChanged;

        private ISpeechRecorder recorderModule;
        private ISpeechToText speechToTextModule;
        private IChatService chatModule;
        private ITextToSpeech textToSpeechModule;

        private Coroutine conversation;
        private float lastListenTime = float.NegativeInfinity;

        // ------------------------------------------------------------------ public API

        /// <summary>Start recording. Ignored unless Idle.</summary>
        public void AI_Listen()
        {
            if (Time.unscaledTime - lastListenTime < listenDebounceSeconds) return;
            lastListenTime = Time.unscaledTime;

            if (State != AssistantState.Idle)
            {
                Log($"AI_Listen ignored ({State}).");
                return;
            }
            if (!HasRequiredModules()) return;

            textToSpeechModule?.StopSpeaking(); // never record the assistant's own voice

            if (!recorderModule.StartRecording(out string error))
            {
                ReportError(error);
                return;
            }
            SetState(AssistantState.Listening);
        }

        /// <summary>Stop recording and run speech-to-text, chat and text-to-speech. Ignored unless Listening.</summary>
        public void AI_Speak()
        {
            if (State != AssistantState.Listening)
            {
                Log($"AI_Speak ignored ({State}).");
                return;
            }

            AudioClip clip = recorderModule.StopRecording(out string error);
            if (clip == null)
            {
                ReportError(error);
                SetState(AssistantState.Idle);
                return;
            }

            SetState(AssistantState.Processing);
            conversation = StartCoroutine(RunConversation(clip));
        }

        /// <summary>Idle: AI_Listen. Listening: AI_Speak. Otherwise ignored.</summary>
        public void AI_Toggle()
        {
            switch (State)
            {
                case AssistantState.Idle:      AI_Listen(); break;
                case AssistantState.Listening: AI_Speak();  break;
                default:                       Log($"AI_Toggle ignored ({State})."); break;
            }
        }

        /// <summary>Abort recording, requests and playback, and return to Idle.</summary>
        public void AI_Cancel()
        {
            if (conversation != null)
            {
                StopCoroutine(conversation);
                conversation = null;
            }
            if (recorderModule != null && State == AssistantState.Listening)
                recorderModule.StopRecording(out _);
            textToSpeechModule?.StopSpeaking();
            SetState(AssistantState.Idle);
        }

        /// <summary>Forget the chat history.</summary>
        public void AI_ResetConversation() => chatModule?.ResetConversation();

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            recorderModule     = ResolveModule<ISpeechRecorder>(recorder, nameof(recorder));
            speechToTextModule = ResolveModule<ISpeechToText>(speechToText, nameof(speechToText));
            chatModule         = ResolveModule<IChatService>(chat, nameof(chat));
            textToSpeechModule = ResolveModule<ITextToSpeech>(textToSpeech, nameof(textToSpeech));
            HasRequiredModules();
        }

        private void Start() => SetState(AssistantState.Idle, force: true);

        private void Update()
        {
            if (autoSpeakAtRecordingLimit && State == AssistantState.Listening && !recorderModule.IsRecording)
            {
                Log("Recording limit reached.");
                AI_Speak();
            }
        }

        private void OnDisable() => AI_Cancel();

        private void OnValidate()
        {
            ValidateModuleField<ISpeechRecorder>(ref recorder);
            ValidateModuleField<ISpeechToText>(ref speechToText);
            ValidateModuleField<IChatService>(ref chat);
            ValidateModuleField<ITextToSpeech>(ref textToSpeech);
        }

        // ------------------------------------------------------------------ conversation

        private IEnumerator RunConversation(AudioClip clip)
        {
            try
            {
                string error = null;

                string transcription = null;
                yield return speechToTextModule.Transcribe(clip, t => transcription = t, e => error = e);
                if (error != null) { ReportError(error); yield break; }

                Log($"<b>You:</b> {transcription}");
                onTranscription.Invoke(transcription);

                string reply = null;
                yield return chatModule.Ask(transcription, r => reply = r, e => error = e);
                if (error != null) { ReportError(error); yield break; }

                Log($"<b>AI:</b> {reply}");
                onResponse.Invoke(reply);

                if (speakResponses && textToSpeechModule != null)
                {
                    yield return textToSpeechModule.Speak(reply, () => SetState(AssistantState.Speaking), e => error = e);
                    if (error != null) ReportError(error);
                }
            }
            finally
            {
                conversation = null;
                SetState(AssistantState.Idle);
            }
        }

        // ------------------------------------------------------------------ helpers

        private void SetState(AssistantState newState, bool force = false)
        {
            if (!force && newState == State) return;
            State = newState;
            StateChanged?.Invoke(newState);
            onStateChanged.Invoke(newState);
        }

        private bool HasRequiredModules()
        {
            bool ok = true;
            if (recorderModule == null)     { Debug.LogError("[AI] No ISpeechRecorder found (add MicrophoneController).", this); ok = false; }
            if (speechToTextModule == null) { Debug.LogError("[AI] No ISpeechToText found (add SpeechToTextService).", this); ok = false; }
            if (chatModule == null)         { Debug.LogError("[AI] No IChatService found (add LLMChatService).", this); ok = false; }
            return ok;
        }

        private T ResolveModule<T>(MonoBehaviour assigned, string fieldName) where T : class
        {
            if (assigned != null)
            {
                if (assigned is T module) return module;
                Debug.LogError($"[AI] '{fieldName}' ({assigned.GetType().Name}) does not implement {typeof(T).Name}.", this);
            }
            return GetComponentInChildren<T>();
        }

        private void ValidateModuleField<T>(ref MonoBehaviour field) where T : class
        {
            if (field != null && !(field is T))
            {
                Debug.LogWarning($"[AI] {field.GetType().Name} does not implement {typeof(T).Name}; field cleared.", this);
                field = null;
            }
        }

        private void ReportError(string message)
        {
            Debug.LogError("[AI] " + message, this);
            onError.Invoke(message);
        }

        private void Log(string message) => Debug.Log("[AI] " + message, this);
    }
}
