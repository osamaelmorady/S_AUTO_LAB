using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace AIAssistant
{
    /// <summary>
    /// ISpeechToText using an OpenAI-compatible /audio/transcriptions endpoint
    /// (default: Groq "whisper-large-v3-turbo"). Rejects empty or silent clips before any network call.
    /// </summary>
    public class SpeechToTextService : ApiServiceBase, ISpeechToText
    {
        [Header("Model")]
        [Tooltip("Groq: whisper-large-v3-turbo   |   OpenAI: gpt-transcribe")]
        [SerializeField] private string model = "whisper-large-v3-turbo";

        [Tooltip("Optional ISO-639-1 code (\"en\", \"de\", \"ar\"). Empty = auto-detect.")]
        [SerializeField] private string language = "";

        [Tooltip("Optional context to improve recognition of names or technical terms.")]
        [TextArea(1, 3)]
        [SerializeField] private string prompt = "";

        [Header("Audio preprocessing")]
        [Tooltip("Upload sample rate. 16 kHz is optimal for speech recognition.")]
        [SerializeField] private int targetSampleRate = 16000;

        [Tooltip("Samples below this amplitude at the start/end are trimmed.")]
        [SerializeField] private float trimThreshold = 0.0005f;

        [Tooltip("Recordings shorter than this (after trimming) are rejected.")]
        [SerializeField] private float minDurationSeconds = 0.3f;

        [Tooltip("Recordings quieter than this RMS level are rejected as silence.")]
        [SerializeField] private float minRms = 0.003f;

        [Header("Debug")]
        [Tooltip("Saves the uploaded WAV to Application.persistentDataPath/last_recording.wav")]
        [SerializeField] private bool saveDebugWav = false;

        private const int MaxUploadBytes = 25 * 1024 * 1024; // OpenAI and Groq free tier

        [Serializable]
        private class TranscriptionResponse
        {
            public string text;
        }

        public IEnumerator Transcribe(AudioClip clip, Action<string> onSuccess, Action<string> onError)
        {
            if (!TryGetApiKey(onError, out string apiKey)) yield break;

            if (!TryEncode(clip, out byte[] wav, out string error))
            {
                // error == null: the clip holds no usable speech (too short or silent). That is not a failure.
                if (error == null) onSuccess?.Invoke(string.Empty);
                else onError?.Invoke(error);
                yield break;
            }
            if (saveDebugWav) SaveDebugWav(wav);

            bool ok = false;
            string body = null;
            yield return SendText(() => BuildRequest(apiKey, wav), "STT", (success, result) => { ok = success; body = result; });

            if (!ok)
            {
                onError?.Invoke("Speech-to-text failed: " + body);
                yield break;
            }

            if (!TryParse(body, out string text, out error))
            {
                onError?.Invoke(error);
                yield break;
            }

            onSuccess?.Invoke(text);
        }

        // ------------------------------------------------------------------ steps

        private bool TryEncode(AudioClip clip, out byte[] wav, out string error)
        {
            wav = null;
            error = null;

            if (clip == null)
            {
                error = "No recording available.";
                return false;
            }

            float[] samples = WavUtility.ExtractMonoSamples(clip, trimThreshold);
            if (samples == null)
            {
                error = "Could not read audio data from the recording.";
                return false;
            }

            WavUtility.AudioStats stats = WavUtility.Analyze(samples, clip.frequency);
            if (stats.DurationSeconds < minDurationSeconds)
            {
                Debug.Log($"[STT] Recording too short ({stats.DurationSeconds:0.00} s); nothing to transcribe.", this);
                return false; // error stays null: no speech
            }
            if (stats.Rms < minRms)
            {
                Debug.Log($"[STT] Recording is silent (RMS {stats.Rms:0.0000}); nothing to transcribe. " +
                          "If you did speak, check the microphone device and input level.", this);
                return false; // error stays null: no speech
            }

            int rate = clip.frequency;
            if (targetSampleRate > 0 && targetSampleRate < rate)
            {
                samples = WavUtility.Downsample(samples, rate, targetSampleRate);
                rate = targetSampleRate;
            }

            wav = WavUtility.EncodeWav16(samples, rate);
            if (wav.Length > MaxUploadBytes)
            {
                error = $"Audio too large to upload ({wav.Length / (1024f * 1024f):0.0} MB, limit 25 MB).";
                return false;
            }

            Debug.Log($"[STT] Sending {stats.DurationSeconds:0.0} s ({wav.Length / 1024f:0} KB, {rate} Hz) to '{model}'...", this);
            return true;
        }

        private UnityWebRequest BuildRequest(string apiKey, byte[] wav)
        {
            List<IMultipartFormSection> form = new List<IMultipartFormSection>
            {
                new MultipartFormFileSection("file", wav, "recording.wav", "audio/wav"),
                new MultipartFormDataSection("model", model),
                new MultipartFormDataSection("response_format", "json")
            };
            if (!string.IsNullOrWhiteSpace(language)) form.Add(new MultipartFormDataSection("language", language.Trim()));
            if (!string.IsNullOrWhiteSpace(prompt))   form.Add(new MultipartFormDataSection("prompt", prompt.Trim()));

            UnityWebRequest request = UnityWebRequest.Post(api.Url("audio/transcriptions"), form);
            request.SetRequestHeader("Authorization", "Bearer " + apiKey);
            request.timeout = api.timeoutSeconds;
            return request;
        }

        private static bool TryParse(string json, out string text, out string error)
        {
            text = null;
            error = null;
            try
            {
                text = JsonUtility.FromJson<TranscriptionResponse>(json)?.text;
            }
            catch (Exception e)
            {
                error = $"Could not parse transcription response: {e.Message}\n{json}";
                return false;
            }

            text = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim(); // empty = no speech recognized
            return true;
        }

        private void SaveDebugWav(byte[] wav)
        {
            try
            {
                string path = Path.Combine(Application.persistentDataPath, "last_recording.wav");
                File.WriteAllBytes(path, wav);
                Debug.Log($"[STT] Debug WAV saved: {path}", this);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[STT] Could not save debug WAV: {e.Message}", this);
            }
        }
    }
}
