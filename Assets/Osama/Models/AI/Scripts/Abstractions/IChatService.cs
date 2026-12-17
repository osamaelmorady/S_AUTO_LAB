using System;
using System.Collections;

namespace AIAssistant
{
    /// <summary>Produces the assistant's reply to a user message.</summary>
    public interface IChatService
    {
        /// <summary>Coroutine. Exactly one callback is invoked; onSuccess receives a non-empty reply.</summary>
        IEnumerator Ask(string message, Action<string> onSuccess, Action<string> onError);

        /// <summary>Forgets the conversation history.</summary>
        void ResetConversation();
    }
}
