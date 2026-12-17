using System;
using UnityEngine.Events;

namespace AIAssistant
{
    /// <summary>Lifecycle of one voice interaction.</summary>
    public enum AssistantState
    {
        Idle,
        Listening,
        Processing,
        Speaking
    }

    [Serializable] public class AssistantStateEvent : UnityEvent<AssistantState> { }

    [Serializable] public class StringEvent : UnityEvent<string> { }
}
