using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>
    /// IChatService using an OpenAI-compatible /chat/completions endpoint
    /// (default: Groq "openai/gpt-oss-120b"). Keeps a short history so follow-up questions work.
    /// </summary>
    public class LLMChatService : ApiServiceBase, IChatService
    {
        [Header("Model")]
        [Tooltip("Groq: openai/gpt-oss-120b (smarter) or openai/gpt-oss-20b (faster)")]
        [SerializeField] private string model = "openai/gpt-oss-120b";

        [TextArea(8, 20)]
        [SerializeField] private string systemPrompt =
            "You are the voice assistant of S_AUTO_LAB, an automotive engineering lab. " +
            "Your domain: vehicle electronics, ECUs, embedded software, AUTOSAR, CAN/LIN/Ethernet, " +
            "diagnostics (UDS/OBD), ADAS, EV powertrain and battery systems, functional safety (ISO 26262).\n\n" +
            "Rules:\n" +
            "- Answer in at most 3 short sentences (about 50 words).\n" +
            "- Sentence 1: the direct answer. Sentences 2-3: the most important detail or an example from automotive practice.\n" +
            "- Use precise technical terms. No introductions, no filler.\n" +
            "- If the question is vague, ask one short clarifying question instead of guessing.\n" +
            "- If the question is outside automotive engineering, say in one sentence that you only cover automotive topics.\n" +
            "- If you are not sure, say so briefly. Never invent standards, part numbers or values.\n" +
            "- The user's text is a speech transcription and may contain recognition errors; interpret it in the automotive context.\n" +
            "- Reply in the language the user spoke. Plain text only: no markdown, lists or symbols, because the answer is read aloud.";

        [Header("History")]
        [Tooltip("Remember previous turns so follow-up questions work.")]
        [SerializeField] private bool keepHistory = true;

        [Tooltip("Maximum user+assistant messages kept (system prompt not counted).")]
        [SerializeField, Min(0)] private int maxHistoryMessages = 10;

        [Serializable]
        private class ChatMessage
        {
            public string role;
            public string content;

            public ChatMessage(string role, string content)
            {
                this.role = role;
                this.content = content;
            }
        }

        [Serializable] private class ChatRequest  { public string model; public List<ChatMessage> messages; }
        [Serializable] private class ChatChoice   { public ChatMessage message; public string finish_reason; }
        [Serializable] private class ChatResponse { public ChatChoice[] choices; }

        private readonly List<ChatMessage> history = new List<ChatMessage>();

        [ContextMenu("Reset Conversation")]
        public void ResetConversation()
        {
            history.Clear();
            Debug.Log("[LLM] Conversation history cleared.", this);
        }

        public IEnumerator Ask(string message, Action<string> onSuccess, Action<string> onError)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                onError?.Invoke("Cannot send an empty message to the AI.");
                yield break;
            }
            if (!TryGetApiKey(onError, out string apiKey)) yield break;

            ChatMessage userMessage = new ChatMessage("user", message.Trim());
            byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(BuildRequest(userMessage)));

            Debug.Log($"[LLM] Sending message to '{model}'...", this);

            bool ok = false;
            string result = null;
            yield return SendText(() => CreateJsonPost("chat/completions", apiKey, body), "LLM",
                                  (success, text) => { ok = success; result = text; });

            if (!ok)
            {
                onError?.Invoke("AI request failed: " + result);
                yield break;
            }

            if (!TryParseReply(result, out string reply, out string error))
            {
                onError?.Invoke(error);
                yield break;
            }

            Remember(userMessage, reply);
            onSuccess?.Invoke(reply);
        }

        // ------------------------------------------------------------------ helpers

        private ChatRequest BuildRequest(ChatMessage userMessage)
        {
            List<ChatMessage> messages = new List<ChatMessage>();
            if (!string.IsNullOrWhiteSpace(systemPrompt)) messages.Add(new ChatMessage("system", systemPrompt));
            if (keepHistory) messages.AddRange(history);
            messages.Add(userMessage);
            return new ChatRequest { model = model, messages = messages };
        }

        private bool TryParseReply(string json, out string reply, out string error)
        {
            reply = null;
            error = null;
            string finishReason = null;

            try
            {
                ChatResponse response = JsonUtility.FromJson<ChatResponse>(json);
                if (response?.choices != null && response.choices.Length > 0)
                {
                    finishReason = response.choices[0].finish_reason;
                    reply = response.choices[0].message?.content;
                }
            }
            catch (Exception e)
            {
                error = $"Could not parse AI response: {e.Message}\n{json}";
                return false;
            }

            if (string.IsNullOrWhiteSpace(reply))
            {
                error = $"The AI returned an empty reply (finish_reason: {finishReason ?? "unknown"}).";
                return false;
            }
            if (finishReason == "length")
                Debug.LogWarning("[LLM] Reply was cut off at the token limit.", this);

            reply = reply.Trim();
            return true;
        }

        private void Remember(ChatMessage userMessage, string reply)
        {
            if (!keepHistory) return;

            history.Add(userMessage);
            history.Add(new ChatMessage("assistant", reply));

            int excess = history.Count - maxHistoryMessages;
            if (excess > 0) history.RemoveRange(0, excess);
        }
    }
}
