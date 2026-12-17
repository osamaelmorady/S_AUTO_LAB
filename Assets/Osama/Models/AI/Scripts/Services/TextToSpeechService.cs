using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>
    /// ITextToSpeech using an OpenAI-compatible /audio/speech endpoint
    /// (default: Groq Orpheus, with a Saudi-Arabic voice chosen when the text is mostly Arabic).
    /// Long replies are split into chunks (Orpheus limit: 200 characters per request);
    /// the next chunk downloads while the current one plays.
    /// </summary>
    public class TextToSpeechService : ApiServiceBase, ITextToSpeech
    {
        [Serializable]
        public class VoiceProfile
        {
            public string model;
            public string voice;

            public VoiceProfile() { }
            public VoiceProfile(string model, string voice)
            {
                this.model = model;
                this.voice = voice;
            }
        }

        [Header("Voices")]
        [Tooltip("Voices: autumn, diana, hannah, austin, daniel, troy")]
        [SerializeField] private VoiceProfile englishVoice = new VoiceProfile("canopylabs/orpheus-v1-english", "troy");

        [Tooltip("Voices: abdullah, fahad, sultan, lulwa, noura, aisha")]
        [SerializeField] private VoiceProfile arabicVoice = new VoiceProfile("canopylabs/orpheus-arabic-saudi", "fahad");

        [Tooltip("Use the Arabic voice when the text is mostly Arabic letters.")]
        [SerializeField] private bool autoDetectArabic = true;

        [Header("Playback")]
        [Tooltip("AudioSource for the assistant's voice. Empty = a dedicated 2D AudioSource is added.")]
        [SerializeField] private AudioSource outputSource;

        [Tooltip("Groq Orpheus accepts at most 200 characters per request.")]
        [SerializeField, Min(20)] private int maxCharsPerRequest = 200;

        [Serializable]
        private class SpeechRequest
        {
            public string model;
            public string input;
            public string voice;
            public string response_format;
        }

        public bool IsSpeaking { get; private set; }

        // Incremented by every Speak()/StopSpeaking(); a running Speak() exits as soon as it changes.
        private int session;

        private void Awake()
        {
            if (outputSource != null) return;

            outputSource = gameObject.AddComponent<AudioSource>();
            outputSource.playOnAwake = false;
            outputSource.loop = false;
            outputSource.spatialBlend = 0f;
        }

        public void StopSpeaking()
        {
            session++;
            IsSpeaking = false;
            if (outputSource != null && outputSource.isPlaying)
                outputSource.Stop();
        }

        public IEnumerator Speak(string text, Action onPlaybackStarted, Action<string> onError)
        {
            int current = ++session;

            if (!TryGetApiKey(onError, out string apiKey)) yield break;

            string clean = SpeechTextUtility.CleanForSpeech(text);
            List<string> chunks = SpeechTextUtility.SplitIntoChunks(clean, maxCharsPerRequest);
            if (chunks.Count == 0)
            {
                onError?.Invoke("Nothing to speak (text is empty).");
                yield break;
            }

            VoiceProfile profile = autoDetectArabic && SpeechTextUtility.IsMostlyArabic(clean) ? arabicVoice : englishVoice;
            Debug.Log($"[TTS] Speaking {chunks.Count} chunk(s) with '{profile.model}' / '{profile.voice}'...", this);

            AudioClip nextClip = null;
            string nextError = null;
            bool nextReady = false;
            bool started = false;

            Action<AudioClip, string> onFetched = (clip, err) =>
            {
                if (current != session)
                {
                    if (clip != null) Destroy(clip); // stopped while downloading
                    return;
                }
                nextClip = clip;
                nextError = err;
                nextReady = true;
            };

            IsSpeaking = true;
            try
            {
                StartCoroutine(FetchChunk(apiKey, profile, chunks[0], 0, onFetched));

                for (int i = 0; i < chunks.Count; i++)
                {
                    while (!nextReady && current == session) yield return null;
                    if (current != session) yield break;

                    if (nextError != null)
                    {
                        onError?.Invoke(nextError);
                        yield break;
                    }

                    AudioClip clip = nextClip;
                    nextClip = null;
                    nextReady = false;

                    if (i + 1 < chunks.Count)
                        StartCoroutine(FetchChunk(apiKey, profile, chunks[i + 1], i + 1, onFetched));

                    outputSource.clip = clip;
                    outputSource.Play();
                    if (!started)
                    {
                        started = true;
                        onPlaybackStarted?.Invoke();
                    }

                    while (outputSource.isPlaying && current == session) yield return null;

                    if (outputSource.clip == clip)
                    {
                        outputSource.Stop();
                        outputSource.clip = null;
                    }
                    Destroy(clip);

                    if (current != session) yield break;
                }
            }
            finally
            {
                if (nextClip != null) Destroy(nextClip);
                if (current == session) IsSpeaking = false;
            }
        }

        private IEnumerator FetchChunk(string apiKey, VoiceProfile profile, string text, int index,
                                       Action<AudioClip, string> onDone)
        {
            SpeechRequest payload = new SpeechRequest
            {
                model = profile.model,
                input = text,
                voice = profile.voice,
                response_format = "wav"
            };
            byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

            bool ok = false;
            string error = null;
            byte[] data = null;
            yield return SendBytes(() => CreateJsonPost("audio/speech", apiKey, body), "TTS",
                                   (success, err, bytes) => { ok = success; error = err; data = bytes; });

            if (!ok)
            {
                onDone(null, "Text-to-speech request failed: " + error);
                yield break;
            }

            AudioClip clip = WavUtility.ToAudioClip(data, "TTS_" + index, out string decodeError);
            onDone(clip, clip == null ? "Could not decode text-to-speech audio: " + decodeError : null);
        }
    }
}
