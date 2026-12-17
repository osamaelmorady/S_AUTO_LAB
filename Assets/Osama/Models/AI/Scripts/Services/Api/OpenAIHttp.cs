using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace AIAssistant
{
    [Serializable]
    internal class ApiErrorWrapper
    {
        public ApiError error;
    }

    [Serializable]
    internal class ApiError
    {
        public string message;
        public string type;
        public string code;
    }

    /// <summary>
    /// Shared HTTP helpers for OpenAI-compatible APIs (OpenAI, Groq, local servers, ...):
    /// API key resolution, retries with exponential backoff, and readable error messages.
    /// </summary>
    public static class OpenAIHttp
    {
        /// <summary>
        /// Returns the API key from the environment variable first (process, then Windows
        /// user-level), falling back to the key typed in the Inspector. Returns null if none.
        /// </summary>
        public static string ResolveApiKey(string envVarName, string inspectorKey)
        {
            if (!string.IsNullOrWhiteSpace(envVarName))
            {
                string key = null;
                try
                {
                    key = Environment.GetEnvironmentVariable(envVarName);

                    // Unity Hub/Editor started before `setx` was run won't see the variable in
                    // its process environment; on Windows we can still read it from the registry.
                    if (string.IsNullOrWhiteSpace(key) && Application.platform == RuntimePlatform.WindowsEditor)
                        key = Environment.GetEnvironmentVariable(envVarName, EnvironmentVariableTarget.User);
                }
                catch (Exception)
                {
                    // Ignore and fall back to the Inspector value.
                }

                if (!string.IsNullOrWhiteSpace(key))
                    return key.Trim();
            }

            return string.IsNullOrWhiteSpace(inspectorKey) ? null : inspectorKey.Trim();
        }

        public static string JoinUrl(string baseUrl, string path)
        {
            return (baseUrl ?? string.Empty).TrimEnd('/') + "/" + path.TrimStart('/');
        }

        /// <summary>
        /// Sends a request built by <paramref name="createRequest"/>, retrying on connection
        /// errors, HTTP 429 (rate limit, but not exhausted quota) and HTTP 5xx.
        /// A new request is created per attempt because UnityWebRequest cannot be re-sent.
        /// onComplete(success, responseBodyOrErrorMessage).
        /// </summary>
        public static IEnumerator SendWithRetry(
            Func<UnityWebRequest> createRequest,
            int maxRetries,
            string logTag,
            Action<bool, string> onComplete)
        {
            return SendCore(createRequest, maxRetries, logTag, false, (ok, text, data) => onComplete(ok, text));
        }

        /// <summary>
        /// Same as SendWithRetry, but returns the raw response bytes on success (for audio).
        /// onComplete(success, errorMessage (null on success), responseBytes (null on failure)).
        /// </summary>
        public static IEnumerator SendWithRetryBytes(
            Func<UnityWebRequest> createRequest,
            int maxRetries,
            string logTag,
            Action<bool, string, byte[]> onComplete)
        {
            return SendCore(createRequest, maxRetries, logTag, true, onComplete);
        }

        private static IEnumerator SendCore(
            Func<UnityWebRequest> createRequest,
            int maxRetries,
            string logTag,
            bool wantBytes,
            Action<bool, string, byte[]> onComplete)
        {
            int attempt = 0;

            while (true)
            {
                float retryDelay = 0f;

                using (UnityWebRequest request = createRequest())
                {
                    yield return request.SendWebRequest();

                    long status = request.responseCode;

                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        if (wantBytes)
                            onComplete(true, null, request.downloadHandler != null ? request.downloadHandler.data : null);
                        else
                            onComplete(true, request.downloadHandler != null ? request.downloadHandler.text : null, null);
                        yield break;
                    }

                    string body = request.downloadHandler != null ? request.downloadHandler.text : null;

                    string error = DescribeError(request, body);
                    bool quotaExhausted = body != null && body.Contains("insufficient_quota");
                    bool retryable =
                        request.result == UnityWebRequest.Result.ConnectionError ||
                        (status == 429 && !quotaExhausted) ||
                        status >= 500;

                    if (retryable && attempt < maxRetries)
                    {
                        attempt++;
                        retryDelay = Mathf.Pow(2f, attempt); // 2 s, 4 s, 8 s ...
                        Debug.LogWarning($"[{logTag}] {error} — retrying in {retryDelay:0} s (attempt {attempt}/{maxRetries}).");
                    }
                    else
                    {
                        onComplete(false, error, null);
                        yield break;
                    }
                }

                yield return new WaitForSecondsRealtime(retryDelay);
            }
        }

        private static string DescribeError(UnityWebRequest request, string body)
        {
            long status = request.responseCode;
            string apiMessage = TryParseApiErrorMessage(body);

            if (request.result == UnityWebRequest.Result.ConnectionError)
                return $"Connection error: {request.error} (check internet connection, firewall, proxy, or the Base URL).";

            string hint;
            switch (status)
            {
                case 400: hint = "Bad request (check model name and request parameters)"; break;
                case 401: hint = "Unauthorized: the API key is missing or invalid"; break;
                case 403: hint = "Forbidden: this key/project has no access to the model or region"; break;
                case 404: hint = "Not found: wrong Base URL or model name"; break;
                case 413: hint = "Audio file too large"; break;
                case 415: hint = "Unsupported audio format"; break;
                case 429:
                    hint = body != null && body.Contains("insufficient_quota")
                        ? "Quota exhausted: add billing/credits to the API account"
                        : "Rate limited: too many requests";
                    break;
                default:
                    hint = status >= 500 ? "Server error at the API provider" : $"HTTP error ({request.error})";
                    break;
            }

            return string.IsNullOrEmpty(apiMessage)
                ? $"HTTP {status}: {hint}."
                : $"HTTP {status}: {hint}. API message: {apiMessage}";
        }

        private static string TryParseApiErrorMessage(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                ApiErrorWrapper wrapper = JsonUtility.FromJson<ApiErrorWrapper>(body);
                if (wrapper != null && wrapper.error != null && !string.IsNullOrEmpty(wrapper.error.message))
                    return wrapper.error.message;
            }
            catch (Exception)
            {
                // Body was not JSON.
            }
            return body.Length > 300 ? body.Substring(0, 300) + "..." : body;
        }
    }
}
