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

        [Header("Avatar (optional)")]
        [Tooltip("AI Instructor avatar: runs the <action> part of each reply (walk, grab, look...) and removes it before speech.")]
        [SerializeField] private AIInstructor.AvatarAIBridge avatarBridge;

        [Header("Behaviour")]
        [Tooltip("Read the reply aloud. It is always logged and sent through On Response.")]
        [SerializeField] private bool speakResponses = true;

        [Tooltip("Run AI_Speak automatically when the recorder reaches its maximum length.")]
        [SerializeField] private bool autoSpeakAtRecordingLimit = true;

        [Tooltip("Ignore AI_Listen calls arriving this soon after the previous one.")]
        [SerializeField, Min(0f)] private float listenDebounceSeconds = 0.35f;

        [Tooltip("AI_Speak arriving sooner than this after AI_Listen counts as a tap: recording continues " +
                 "until the next select. Holding longer works as push-to-talk.")]
        [SerializeField, Min(0f)] private float minHoldSeconds = 0.5f;

        [Tooltip("AI_Listen (or AI_Toggle) while Processing or Speaking stops the assistant and starts listening.")]
        [SerializeField] private bool allowInterrupt = true;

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
        private int conversationId;
        private float lastListenTime = float.NegativeInfinity;
        private float listeningSince;

        // ------------------------------------------------------------------ public API

        /// <summary>
        /// Start recording. From Idle it just listens; while Processing or Speaking it interrupts
        /// the assistant first (when allowInterrupt is on). Ignored while already Listening.
        /// </summary>
        public void AI_Listen()
        {
            if (Time.unscaledTime - lastListenTime < listenDebounceSeconds) return;
            lastListenTime = Time.unscaledTime;

            if (IsBusy && allowInterrupt)
            {
                Log($"Interrupted while {State}.");
                StopConversation();
                SetState(AssistantState.Idle);
            }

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
            listeningSince = Time.unscaledTime;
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

            // Quick tap: keep recording; the next select's release (or AI_Toggle) stops it.
            if (recorderModule.IsRecording && Time.unscaledTime - listeningSince < minHoldSeconds)
            {
                Log("Tap detected: listening... select again to stop.");
                return;
            }

            AudioClip clip = recorderModule.StopRecording(out string error);
            if (clip == null)
            {
                if (error != null) ReportError(error);
                else Log("Nothing recorded; back to Idle.");
                SetState(AssistantState.Idle);
                return;
            }

            SetState(AssistantState.Processing);
            conversation = StartCoroutine(RunConversation(clip, ++conversationId));
        }

        /// <summary>Listening: AI_Speak. Idle, Processing or Speaking: AI_Listen (which interrupts when busy).</summary>
        public void AI_Toggle()
        {
            if (State == AssistantState.Listening) AI_Speak();
            else AI_Listen();
        }

        /// <summary>Abort recording, requests and playback, and return to Idle.</summary>
        public void AI_Cancel()
        {
            StopConversation();
            if (recorderModule != null && State == AssistantState.Listening)
                recorderModule.StopRecording(out _);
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

        private IEnumerator RunConversation(AudioClip clip, int runId)
        {
            try
            {
                string error = null;

                string transcription = null;
                yield return speechToTextModule.Transcribe(clip, t => transcription = t, e => error = e);
                if (error != null) { ReportError(error); yield break; }

                if (string.IsNullOrWhiteSpace(transcription))
                {
                    Log("Nothing heard; back to Idle.");
                    yield break;
                }

                Log($"<b>You:</b> {transcription}");
                onTranscription.Invoke(transcription);

                string reply = null;
                yield return chatModule.Ask(transcription, r => reply = r, e => error = e);
                if (error != null) { ReportError(error); yield break; }

                Log($"<b>AI:</b> {reply}");

                // Avatar: execute the actions in the reply and keep only the spoken text.
                if (avatarBridge != null) reply = avatarBridge.HandleAIReply(reply);
                onResponse.Invoke(reply);

                if (speakResponses && textToSpeechModule != null && !string.IsNullOrWhiteSpace(reply))
                {
                    yield return textToSpeechModule.Speak(reply, () => SetState(AssistantState.Speaking), e => error = e);
                    if (error != null) ReportError(error);
                }
            }
            finally
            {
                // An interrupted run must not touch the state of the run that replaced it.
                if (runId == conversationId)
                {
                    conversation = null;
                    SetState(AssistantState.Idle);
                }
            }
        }

        /// <summary>Stops the running conversation (requests and playback) without changing the state.</summary>
        private void StopConversation()
        {
            conversationId++;
            if (conversation != null)
            {
                StopCoroutine(conversation);
                conversation = null;
            }
            textToSpeechModule?.StopSpeaking();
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
