using System;
using System.Collections;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>Converts recorded speech to text.</summary>
    public interface ISpeechToText
    {
        /// <summary>
        /// Coroutine. Exactly one callback is invoked. onSuccess receives the text, or an empty string
        /// when the clip holds no speech (too short, silent, nothing recognized); onError is for real failures.
        /// </summary>
        IEnumerator Transcribe(AudioClip clip, Action<string> onSuccess, Action<string> onError);
    }
}
