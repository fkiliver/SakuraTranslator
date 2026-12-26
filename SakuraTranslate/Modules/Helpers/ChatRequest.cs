using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
#if NET6_0_OR_GREATER
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
#endif

namespace SakuraTranslate
{
    // Also targets Unity's .NET 3.5 runtime. All blocking I/O stays off the game thread.
    internal sealed class ChatRequest
    {
        public volatile bool Done;
        public string Response;
        public string Error;

#if NET6_0_OR_GREATER
        private static readonly HttpClient Client = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = Timeout.InfiniteTimeSpan };

        public ChatRequest(string endpoint, string key, string json, int timeoutMs)
        {
            _ = SendAsync(endpoint, key, json, timeoutMs);
        }

        private async Task SendAsync(string endpoint, string key, string json, int timeoutMs)
        {
            try
            {
                using var timeout = new CancellationTokenSource(timeoutMs);
                using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
                message.Content = new StringContent(json, Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(key)) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await Client.SendAsync(message, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                    Error = "HTTP " + (int)response.StatusCode + ". Check Endpoint, ApiModel and UseApiKey.";
                else Response = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { Error = "Request timed out. Check the model server or RequestTimeoutSeconds."; }
            catch (Exception ex) { Error = "Request failed (" + ex.GetType().Name + "). Check Endpoint and server."; }
            finally { Done = true; }
        }
#else
        public ChatRequest(string endpoint, string key, string json, int timeoutMs)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(endpoint);
                    request.Method = "POST";
                    request.ContentType = "application/json; charset=utf-8";
                    request.AllowAutoRedirect = false;
                    request.Timeout = request.ReadWriteTimeout = timeoutMs;
                    if (!string.IsNullOrEmpty(key)) request.Headers["Authorization"] = "Bearer " + key;
                    var data = Encoding.UTF8.GetBytes(json);
                    request.ContentLength = data.Length;
                    // A stalled response must also be cancelled if the host stops polling.
                    using (new Timer(state => request.Abort(), null, timeoutMs, Timeout.Infinite))
                    {
                        using (var stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
                        using (var response = (HttpWebResponse)request.GetResponse())
                        {
                            if ((int)response.StatusCode != 200)
                                Error = "HTTP " + (int)response.StatusCode + ". Check Endpoint.";
                            else
                                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                                    Response = reader.ReadToEnd();
                        }
                    }
                }
                catch (WebException ex)
                {
                    using (var response = ex.Response as HttpWebResponse)
                    {
                        if (response != null)
                            Error = "HTTP " + (int)response.StatusCode + ". Check Endpoint, ApiModel and UseApiKey.";
                        else if (ex.Status == WebExceptionStatus.Timeout || ex.Status == WebExceptionStatus.RequestCanceled)
                            Error = "Request timed out. Check the model server or RequestTimeoutSeconds.";
                        else
                            Error = "Connection failed (" + ex.Status + "). Check Endpoint and server.";
                    }
                }
                catch (Exception ex)
                {
                    Error = "Request failed (" + ex.GetType().Name + ").";
                }
                finally { Done = true; }
            });
        }
#endif
    }
}
