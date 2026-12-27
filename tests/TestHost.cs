using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using SakuraTranslate;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;

sealed class Settings(Dictionary<string, string> fields) : IInitializationContext
{
    public string TranslatorDirectory => AppContext.BaseDirectory;
    public string SourceLanguage => "ja";
    public string DestinationLanguage => "zh";
    public T GetOrCreateSetting<T>(string section, string key, T fallback) =>
        section == "Sakura" && fields.TryGetValue(key, out var value) ? (T)(object)value : fallback;
    public T GetOrCreateSetting<T>(string section, string key) => GetOrCreateSetting<T>(section, key, default!);
    public void SetSetting<T>(string section, string key, T value) => throw new NotSupportedException();
    public void DisableCertificateChecksFor(params string[] hosts) => throw new NotSupportedException();
    public void DisableSpamChecks() { }
    public void SetTranslationDelay(float seconds) { }
}

sealed class Translation(string source) : ITranslationContext
{
    public string UntranslatedText => source;
    public string[] UntranslatedTexts => [source];
    public UntranslatedTextInfo UntranslatedTextInfo => throw new NotSupportedException();
    public UntranslatedTextInfo[] UntranslatedTextInfos => throw new NotSupportedException();
    public string SourceLanguage => "ja";
    public string DestinationLanguage => "zh";
    public object? UserState { get; set; }
    public string? Output { get; private set; }
    public string? Error { get; private set; }
    public int Callbacks { get; private set; }

    public void Complete(string output) { Output = output; Callbacks++; }
    public void Complete(string[] outputs) => Complete(outputs.Single());
    public void Fail(string error) { Error = error; Callbacks++; }
    public void Fail(string error, Exception cause) => Fail(error + " " + cause.Message);
}

record Reply(string? Body, int Status = 200, bool SendPartialBody = false, bool CloseEarly = false)
{
    public static Reply Text(string content, string finish_reason = "stop") =>
        new(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content }, finish_reason } } }));
}

record Request(JsonElement Body, string? Authorization)
{
    public JsonElement Messages => Body.GetProperty("messages");
    public string User => Messages[Messages.GetArrayLength() - 1].GetProperty("content").GetString()!;
}

sealed class TestHost : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    string path = "";
    public TestHost() => listener.Start();
    public void Dispose() => listener.Stop();
    public Request[] Requests { get; private set; } = [];
    public Request Request => Requests.Single();

    public SakuraTranslateEndpoint Create(Dictionary<string, string> settings)
    {
        path = string.Equals(settings.GetValueOrDefault("ApiProtocol"), "Responses", StringComparison.OrdinalIgnoreCase)
            ? "/v1/responses" : "/v1/chat/completions";
        settings["Endpoint"] = $"http://{listener.LocalEndpoint}{path}";
        var endpoint = new SakuraTranslateEndpoint();
        endpoint.Initialize(new Settings(settings));
        return endpoint;
    }

    public Translation Run(SakuraTranslateEndpoint endpoint, string source, params Reply[] replies)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var server = Respond(replies, deadline.Token);
        var translation = new Translation(source);
        var coroutine = endpoint.Translate(translation);
        while (coroutine.MoveNext())
        {
            if (server.IsFaulted) server.GetAwaiter().GetResult();
            deadline.Token.ThrowIfCancellationRequested();
            Thread.Sleep(2); // Poll as XUnity does from its update loop.
        }
        Requests = server.GetAwaiter().GetResult();
        if (translation.Callbacks != 1)
            throw new Exception($"Expected one callback, got {translation.Callbacks}");
        return translation;
    }

    // Bind to an ephemeral loopback port without URL reservations or a Unity installation.
    async Task<Request[]> Respond(Reply[] replies, CancellationToken token)
    {
        var requests = new List<Request>();
        foreach (var reply in replies)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var stream = client.GetStream();
            // Latin1 gives exactly one char per wire byte, including in the UTF-8 body.
            using var reader = new StreamReader(stream, Encoding.Latin1);
            if (await reader.ReadLineAsync(token) != $"POST {path} HTTP/1.1")
                throw new Exception("Unexpected request line");
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            {
                var separator = line.IndexOf(':');
                headers[line[..separator]] = line[(separator + 1)..].Trim();
            }
            var data = new char[int.Parse(headers["Content-Length"])];
            if (await reader.ReadBlockAsync(data, token) != data.Length)
                throw new Exception("Incomplete request body");
            var body = JsonSerializer.Deserialize<JsonElement>(Encoding.Latin1.GetBytes(data));
            requests.Add(new Request(body, headers.GetValueOrDefault("Authorization")));
            if (reply.Body == null)
            {
                if (reply.SendPartialBody)
                {
                    var partial = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n" +
                                  "Content-Length: 512\r\nConnection: close\r\n\r\n{\"choices\":[";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(partial), token);
                }
                if (reply.CloseEarly) continue;
                // Intentionally stall until the plugin times out and drops the connection.
                try { await stream.ReadExactlyAsync(new byte[1], token); }
                catch (IOException) { }
                continue;
            }
            var bytes = Encoding.UTF8.GetBytes(reply.Body);
            var head = $"HTTP/1.1 {reply.Status} Test\r\nContent-Type: application/json\r\n" +
                $"Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), token);
            await stream.WriteAsync(bytes, token);
        }
        return requests.ToArray();
    }
}
