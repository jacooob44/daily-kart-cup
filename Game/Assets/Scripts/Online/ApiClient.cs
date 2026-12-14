using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace DailyKartCup.Online
{
    /// <summary>What went wrong with a request. Code 0 = the server couldn't be reached at all.</summary>
    public readonly struct ApiError
    {
        public readonly long Code;
        public readonly string Message;

        public ApiError(long code, string message)
        {
            Code = code;
            Message = message;
        }

        public bool IsUnauthorized => Code == 401;
        public bool IsNetworkProblem => Code == 0;
        public override string ToString() => Message;
    }

    /// <summary>
    /// Thin wrapper around UnityWebRequest for talking to our ASP.NET Core API.
    /// Every call is a coroutine with a success and a failure callback, so the
    /// game never freezes while waiting for the network.
    /// </summary>
    public class ApiClient
    {
        public const string TokenHeader = "X-Player-Token";

        readonly MonoBehaviour host;
        readonly string baseUrl;

        public string Token { get; set; }

        public ApiClient(MonoBehaviour host, string baseUrl)
        {
            this.host = host;
            this.baseUrl = baseUrl.TrimEnd('/');
        }

        public void Get<T>(string path, Action<T> onSuccess, Action<ApiError> onError) =>
            host.StartCoroutine(Send("GET", path, null, onSuccess, onError));

        public void Post<T>(string path, object body, Action<T> onSuccess, Action<ApiError> onError) =>
            host.StartCoroutine(Send("POST", path, body, onSuccess, onError));

        IEnumerator Send<T>(string method, string path, object body, Action<T> onSuccess, Action<ApiError> onError)
        {
            using (var request = new UnityWebRequest(baseUrl + path, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    byte[] json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(body));
                    request.uploadHandler = new UploadHandlerRaw(json);
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                if (!string.IsNullOrEmpty(Token)) request.SetRequestHeader(TokenHeader, Token);
                // Free hosts put the server to sleep when nobody plays; waking it takes up to a minute.
                request.timeout = 75;

                yield return request.SendWebRequest();

                string text = request.downloadHandler.text;
                if (request.result == UnityWebRequest.Result.Success)
                {
                    T result;
                    try
                    {
                        result = JsonUtility.FromJson<T>(text);
                    }
                    catch (Exception e)
                    {
                        onError?.Invoke(new ApiError(request.responseCode, "Bad response from server: " + e.Message));
                        yield break;
                    }
                    onSuccess?.Invoke(result);
                }
                else
                {
                    onError?.Invoke(new ApiError(request.responseCode, ReadError(request, text)));
                }
            }
        }

        static string ReadError(UnityWebRequest request, string text)
        {
            if (request.result == UnityWebRequest.Result.ConnectionError) return "Can't reach the server.";
            if (!string.IsNullOrEmpty(text))
            {
                try
                {
                    var error = JsonUtility.FromJson<ErrorResponse>(text);
                    if (!string.IsNullOrEmpty(error?.error)) return error.error;
                }
                catch (ArgumentException)
                {
                    // Not JSON, fall through.
                }
            }
            return $"Server error {request.responseCode}.";
        }
    }
}
