using System;
using System.Collections;

namespace AIAssistant
{
    /// <summary>Speaks text aloud.</summary>
    public interface ITextToSpeech
    {
        bool IsSpeaking { get; }

        /// <summary>
        /// Coroutine that finishes when playback ends, fails or is stopped.
        /// onPlaybackStarted is invoked once, when the first audio actually starts playing.
        /// </summary>
        IEnumerator Speak(string text, Action onPlaybackStarted, Action<string> onError);

        /// <summary>Stops speaking immediately.</summary>
        void StopSpeaking();
    }
}
