using System;
using System.Collections;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>Converts recorded speech to text.</summary>
    public interface ISpeechToText
    {
        /// <summary>Coroutine. Exactly one callback is invoked; onSuccess receives non-empty text.</summary>
        IEnumerator Transcribe(AudioClip clip, Action<string> onSuccess, Action<string> onError);
    }
}
