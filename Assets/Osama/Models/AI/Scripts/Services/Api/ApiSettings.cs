using System;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>Connection settings shared by every OpenAI-compatible service (Groq, OpenAI, ...).</summary>
    [Serializable]
    public class ApiSettings
    {
        [Tooltip("Groq: https://api.groq.com/openai/v1   |   OpenAI: https://api.openai.com/v1")]
        public string baseUrl = "https://api.groq.com/openai/v1";

        [Tooltip("Environment variable holding the API key. Groq: GROQ_API_KEY | OpenAI: OPENAI_API_KEY")]
        public string apiKeyEnvironmentVariable = "GROQ_API_KEY";

        [Tooltip("Fallback only, for quick tests. Never commit a scene/prefab containing a real key.")]
        public string apiKeyOverride = "";

        [Min(1)] public int timeoutSeconds = 60;
        [Min(0)] public int maxRetries = 2;

        public string ResolveApiKey() => OpenAIHttp.ResolveApiKey(apiKeyEnvironmentVariable, apiKeyOverride);

        public string Url(string path) => OpenAIHttp.JoinUrl(baseUrl, path);

        public string MissingKeyMessage =>
            $"No API key found. Set the '{apiKeyEnvironmentVariable}' environment variable " +
            "(then restart Unity Hub and the Editor) or fill 'Api Key Override' in the Inspector.";
    }
}
