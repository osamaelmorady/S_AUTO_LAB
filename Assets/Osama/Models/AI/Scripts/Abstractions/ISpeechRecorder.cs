using UnityEngine;

namespace AIAssistant
{
    /// <summary>Records the user's voice.</summary>
    public interface ISpeechRecorder
    {
        /// <summary>True while audio is actually being captured (false once the length limit is reached).</summary>
        bool IsRecording { get; }

        /// <summary>Starts capturing. Returns false and an error message on failure.</summary>
        bool StartRecording(out string error);

        /// <summary>
        /// Stops capturing and returns the recorded clip. Returns null with error == null when nothing
        /// was captured, and null with an error message on a real failure.
        /// The recorder owns the clip; it stays valid until the next recording.
        /// </summary>
        AudioClip StopRecording(out string error);
    }
}
