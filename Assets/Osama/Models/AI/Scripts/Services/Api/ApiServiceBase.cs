using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace AIAssistant
{
    /// <summary>Base class for services that call an OpenAI-compatible HTTP API.</summary>
    public abstract class ApiServiceBase : MonoBehaviour
    {
        [Header("API")]
        [SerializeField] protected ApiSettings api = new ApiSettings();

        /// <summary>Returns false (and reports through onError) when no API key is configured.</summary>
        protected bool TryGetApiKey(Action<string> onError, out string apiKey)
        {
            apiKey = api.ResolveApiKey();
            if (!string.IsNullOrEmpty(apiKey)) return true;

            onError?.Invoke(api.MissingKeyMessage);
            return false;
        }

        /// <summary>POST with a JSON body and bearer authentication.</summary>
        protected UnityWebRequest CreateJsonPost(string path, string apiKey, byte[] jsonBody)
        {
            UnityWebRequest request = new UnityWebRequest(api.Url(path), UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(jsonBody),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = api.timeoutSeconds
            };
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + apiKey);
            return request;
        }

        /// <summary>Sends with retries; onComplete(success, responseTextOrError).</summary>
        protected IEnumerator SendText(Func<UnityWebRequest> createRequest, string logTag, Action<bool, string> onComplete)
        {
            return OpenAIHttp.SendWithRetry(createRequest, api.maxRetries, logTag, onComplete);
        }

        /// <summary>Sends with retries; onComplete(success, errorOrNull, responseBytes).</summary>
        protected IEnumerator SendBytes(Func<UnityWebRequest> createRequest, string logTag, Action<bool, string, byte[]> onComplete)
        {
            return OpenAIHttp.SendWithRetryBytes(createRequest, api.maxRetries, logTag, onComplete);
        }
    }
}
