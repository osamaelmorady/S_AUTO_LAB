using UnityEngine;

namespace AIAssistant
{
    /// <summary>
    /// ISpeechRecorder implementation using Unity's Microphone API.
    /// Records up to maxRecordingSeconds, trims the unused tail and keeps only the latest clip in memory.
    /// </summary>
    [DisallowMultipleComponent]
    public class MicrophoneController : MonoBehaviour, ISpeechRecorder
    {
        [Header("Device")]
        [Tooltip("Exact device name. Empty = first available microphone.")]
        [SerializeField] private string deviceName = "";

        [Tooltip("16000 Hz is enough for speech recognition and keeps memory and uploads small.")]
        [SerializeField, Min(8000)] private int sampleRate = 16000;

        [Tooltip("Recording stops automatically after this many seconds.")]
        [SerializeField, Range(1, 300)] private int maxRecordingSeconds = 30;

        [Header("Debug")]
        [Tooltip("Optional. Used by the 'Play Last Recording' context menu.")]
        [SerializeField] private AudioSource debugPlaybackSource;

        /// <summary>The most recent trimmed recording (null if none).</summary>
        public AudioClip LastRecording { get; private set; }

        public bool IsRecording => activeClip != null && Microphone.IsRecording(activeDevice);

        private AudioClip activeClip;
        private string activeDevice;

        private void Start()
        {
            if (Microphone.devices.Length == 0)
                Debug.LogWarning("[Mic] No microphone detected.", this);
            else
                Debug.Log($"[Mic] Available: {string.Join(", ", Microphone.devices)} | Using: {ResolveDevice() ?? "default"}", this);
        }

        private void OnDisable()
        {
            if (activeClip != null)
            {
                Microphone.End(activeDevice);
                Destroy(activeClip);
                activeClip = null;
            }
        }

        private void OnDestroy() => ReplaceLastRecording(null);

        // ------------------------------------------------------------------ ISpeechRecorder

        public bool StartRecording(out string error)
        {
            error = null;
            if (activeClip != null)
            {
                error = "Already recording.";
                return false;
            }
            if (Microphone.devices.Length == 0)
            {
                error = "No microphone detected.";
                return false;
            }

            activeDevice = ResolveDevice();
            activeClip = Microphone.Start(activeDevice, false, maxRecordingSeconds, ResolveSampleRate(activeDevice));
            if (activeClip == null)
            {
                error = $"Could not start microphone '{activeDevice}'.";
                return false;
            }

            Debug.Log("[Mic] Recording...", this);
            return true;
        }

        public AudioClip StopRecording(out string error)
        {
            error = null;
            if (activeClip == null)
            {
                error = "Not recording.";
                return null;
            }

            // If the length limit was reached Unity already stopped; the whole clip is valid then.
            int capturedSamples = Microphone.IsRecording(activeDevice)
                ? Microphone.GetPosition(activeDevice)
                : activeClip.samples;
            Microphone.End(activeDevice);

            AudioClip raw = activeClip;
            activeClip = null;

            if (capturedSamples <= 0)
            {
                // Stopped before any sample arrived: nothing was said. Not an error (error stays null).
                Destroy(raw);
                Debug.Log("[Mic] Nothing captured.", this);
                return null;
            }

            AudioClip trimmed = Trim(raw, capturedSamples);
            Destroy(raw);
            ReplaceLastRecording(trimmed);

            Debug.Log($"[Mic] Recorded {trimmed.length:0.0} s.", this);
            return trimmed;
        }

        // ------------------------------------------------------------------ debug

        [ContextMenu("Play Last Recording")]
        private void PlayLastRecording()
        {
            if (LastRecording == null || debugPlaybackSource == null)
            {
                Debug.Log("[Mic] Nothing to play (no recording or no Debug Playback Source).", this);
                return;
            }
            debugPlaybackSource.clip = LastRecording;
            debugPlaybackSource.Play();
        }

        // ------------------------------------------------------------------ helpers

        private static AudioClip Trim(AudioClip source, int sampleCount)
        {
            float[] data = new float[sampleCount * source.channels];
            source.GetData(data, 0);

            AudioClip clip = AudioClip.Create("UserSpeech", sampleCount, source.channels, source.frequency, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void ReplaceLastRecording(AudioClip clip)
        {
            if (LastRecording != null && LastRecording != clip)
                Destroy(LastRecording);
            LastRecording = clip;
        }

        private string ResolveDevice()
        {
            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                foreach (string device in Microphone.devices)
                    if (device == deviceName) return device;
                Debug.LogWarning($"[Mic] Device '{deviceName}' not found; using the first available one.", this);
            }
            return Microphone.devices.Length > 0 ? Microphone.devices[0] : null;
        }

        private int ResolveSampleRate(string device)
        {
            Microphone.GetDeviceCaps(device, out int min, out int max);
            if (min == 0 && max == 0) return sampleRate; // any rate supported
            return Mathf.Clamp(sampleRate, min, max);
        }
    }
}
