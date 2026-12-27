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
        internal const string TimeoutMessage = "Request timed out. Check the model server or RequestTimeoutSeconds.";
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
            catch (OperationCanceledException) { Error = TimeoutMessage; }
            catch (Exception ex) { Error = "Request failed (" + ex.GetType().Name + "). Check Endpoint and server."; }
            finally { Done = true; }
        }
#else
        private volatile bool _abortedForTimeout;

        // Mono may wrap a read timeout in IOException after the headers have arrived.
        // A disconnect before the deadline must still be reported as a transport error.
        private static bool IsTimeout(Exception error)
        {
            for (; error != null; error = error.InnerException)
            {
                if (error is TimeoutException) return true;
                var socket = error as System.Net.Sockets.SocketException;
                if (socket != null && socket.SocketErrorCode == System.Net.Sockets.SocketError.TimedOut) return true;
            }
            return false;
        }

        public ChatRequest(string endpoint, string key, string json, int timeoutMs)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(endpoint);
                    request.Method = "POST";
                    request.ContentType = "application/json; charset=utf-8";
                    request.AllowAutoRedirect = false;
                    if (!string.IsNullOrEmpty(key)) request.Headers["Authorization"] = "Bearer " + key;
                    var data = Encoding.UTF8.GetBytes(json);
                    request.ContentLength = data.Length;
                    int remaining = timeoutMs - (int)clock.ElapsedMilliseconds;
                    if (remaining <= 0) { Error = TimeoutMessage; return; }
                    request.Timeout = request.ReadWriteTimeout = remaining;
                    // A stalled response must also be cancelled if the host stops polling.
                    using (new Timer(state =>
                    {
                        _abortedForTimeout = true;
                        request.Abort();
                    }, null, remaining, Timeout.Infinite))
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
                        else if (ex.Status == WebExceptionStatus.Timeout || ex.Status == WebExceptionStatus.RequestCanceled || IsTimeout(ex))
                            Error = TimeoutMessage;
                        else
                            Error = "Connection failed (" + ex.Status + "). Check Endpoint and server.";
                    }
                }
                catch (Exception ex)
                {
                    Error = IsTimeout(ex) ? TimeoutMessage : "Request failed (" + ex.GetType().Name + ").";
                }
                finally
                {
                    // Abort can surface as a short read, an IOException or a WebException.
                    // Publish a single consistent result before waking the polling thread.
                    if (_abortedForTimeout || clock.ElapsedMilliseconds >= timeoutMs)
                    {
                        Response = null;
                        Error = TimeoutMessage;
                    }
                    Done = true;
                }
            });
        }
#endif
    }
}
