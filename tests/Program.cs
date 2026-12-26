using System.Globalization;
using System.Net;
using SakuraTranslate;
using SakuraTranslate.Helpers;
using SakuraTranslate.Models;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
HttpClient.DefaultProxy = new WebProxy(); // Keep tests local even when a proxy is configured.
Environment.SetEnvironmentVariable("SAKURA_API_KEY", "test-only");
Console.WriteLine($"XUnity {typeof(ITranslationContext).Assembly.GetName().Version}");
using var host = new TestHost();

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

void Success(SakuraTranslateEndpoint endpoint, string input, string expected)
{
    var result = host.Run(endpoint, input, Reply.Text(expected));
    Check(result.Output == expected && result.Error == null, result.Error ?? "Wrong translation");
}

void ModelAliases()
{
    foreach (var name in new[] { "3", "3.7", "3.8", "4", "v4-4B-2601" })
        Check(TranslateModelHelper.GetTranslationModel("GalTransl", name) == TranslationModel.GalTranslV3, name);
    Check(TranslateModelHelper.GetTranslationModel("GalTransl", "2.6") == TranslationModel.GalTranslV2_6, "2.6");
    Check(TranslateModelHelper.GetTranslationModel("Sakura", "0.10") == TranslationModel.SakuraV0_10, "0.10");
    Check(TranslateModelHelper.GetTranslationModel("Sakura", "unknown") == TranslationModel.SakuraV1_0, "fallback");
}

void GalTransl()
{
    const string model = "model/\"a\"\\b";
    const string source = "「花が\t\"咲いた\"\\n\n✨」";
    var endpoint = host.Create(new()
    {
        ["ModelName"] = "GalTransl", ["ModelVersion"] = "v4-4B-2601", ["ApiModel"] = model,
        ["UseApiKey"] = "true", ["HistorySize"] = "1", ["DictMode"] = "MatchOriginalText",
        ["Dict"] = """{"花":["小花","女"],"他":"其他"}""",
        ["MaxTokensMode"] = "Dynamic", ["DynamicMaxTokensMultiplier"] = "1,5",
    });
    Success(endpoint, source, "「花开了」");
    var body = host.Request.Body;
    Check(host.Request.Authorization == "Bearer test-only", "Expected opt-in Bearer header");
    Check(!body.ToString().Contains("test-only"), "API key in body");
    Check(body.GetProperty("model").GetString() == model, "Model escaping");
    Check(body.GetProperty("temperature").GetDouble() == 0.3 && body.GetProperty("top_p").GetDouble() == 0.8,
        "Sampling parameters under comma-decimal culture");
    Check(body.GetProperty("max_tokens").GetInt32() == Math.Ceiling(source.Length * 1.5), "Dynamic token budget");
    Check(!body.GetProperty("stream").GetBoolean(), "Unexpected stream");
    var user = host.Request.User;
    Check(user.Contains("花->小花 #女") && !user.Contains("其他"), "Glossary filtering or annotation");
    Check(user.EndsWith("\n" + source, StringComparison.Ordinal), "Preserve user text and prompt line break");
    Success(endpoint, "設定", "设置");
    Check(!host.Request.User.Contains("历史翻译"), "UI received dialogue context");
    Check(host.Request.Body.GetProperty("max_tokens").GetInt32() == 10, "Minimum token budget");
    Success(endpoint, "「次」", "「下一句」");
    Check(host.Request.User.StartsWith("历史翻译：「花开了」\n\n"), "Dialogue context lost after UI");
    Success(endpoint, "『最後』", "『最后』");
    Check(host.Request.User.Contains("下一句") && !host.Request.User.Contains("花开了"), "History limit");
}

void Sakura()
{
    var endpoint = host.Create(new()
    {
        ["ModelVersion"] = "2.0beta1", ["HistorySize"] = "2",
        ["TemperatureOverride"] = "0,25", ["TopPOverride"] = "0.75",
    });
    Success(endpoint, "「朝だ」", "「早晨」");
    Check(host.Request.Authorization == null, "API key sent without opt-in");
    var body = host.Request.Body;
    Check(body.GetProperty("temperature").GetDouble() == 0.25 && body.GetProperty("top_p").GetDouble() == 0.75,
        "Overrides under comma-decimal culture");
    Check(host.Request.Messages.GetArrayLength() == 1, "Unexpected system message for Sakura 2");
    Success(endpoint, "設定", "设置");
    Check(host.Request.Messages.GetArrayLength() == 1, "UI received dialogue history");
    Success(endpoint, "「おはよう」", "「早安」");
    var messages = host.Request.Messages;
    Check(messages.GetArrayLength() == 3, "Sakura 2 history size");
    Check(messages[0].GetProperty("role").GetString() == "user" &&
          messages[0].GetProperty("content").GetString() == "「朝だ」", "Missing source history");
    Check(messages[1].GetProperty("role").GetString() == "assistant" &&
          messages[1].GetProperty("content").GetString() == "「早晨」", "Missing translation history");
}

void Replies()
{
    var endpoint = host.Create(new() { ["FixDegeneration"] = "True" });
    Success(endpoint, "テスト", "\"引号\"\\n\n第二行");
    var result = host.Run(endpoint, "猫", new Reply("""{"choices":[{"message":{"content":"小猫。"}}]}"""));
    Check(result.Output == "小猫", "Missing optional usage and finish_reason, or punctuation mismatch");
    result = host.Run(endpoint, "猫", new Reply("""{"choices":[{"message":{"content":"猫咪"},"finish_reason":null}]}"""));
    Check(result.Output == "猫咪" && result.Error == null, "Explicit null finish_reason should behave like a missing field");
    var atLimit = new Reply("""{"choices":[{"message":{"content":"半"},"finish_reason":null}],"usage":{"completion_tokens":512}}""");
    result = host.Run(endpoint, "犬", atLimit, Reply.Text("小狗"));
    Check(result.Output == "小狗" && host.Requests.Length == 2, "Null finish_reason must not skip the token limit");
    result = host.Run(endpoint, "犬", Reply.Text("半", "length"), Reply.Text("小狗"));
    Check(result.Output == "小狗" && host.Requests.Length == 2, "Truncation retry");
    Check(host.Requests[1].Body.GetProperty("frequency_penalty").GetDouble() == 0.2, "Retry penalty");
    var truncated = new Reply("""{"choices":[{"message":{"content":"半"}}],"usage":{"completion_tokens":512}}""");
    result = host.Run(endpoint, "犬", truncated, truncated);
    Check(result.Error != null && result.Output == null, "Persistently truncated response cached");
    foreach (var reply in new[] { new Reply("broken"), new Reply("{}"), new Reply("""{"choices":[]}"""),
        Reply.Text(" "), Reply.Text("<think>draft</think>你好"), Reply.Text("草稿</THINK>你好"),
        Reply.Text("不可用", "content_filter"), Reply.Text("不可用", "null"), new Reply("test-only", 401) })
    {
        result = host.Run(endpoint, "猫", reply);
        Check(result.Error != null && !result.Error.Contains("test-only") && result.Output == null,
            "Invalid response accepted or echoed");
    }
}

void EndpointSettings()
{
    foreach (var endpoint in new[] { "http://127.0.0.1:8080:8080", "http://localhost:8080v1/chat/completions" })
    {
        try
        {
            new SakuraTranslateEndpoint().Initialize(new Settings(new() { ["Endpoint"] = endpoint }));
            throw new Exception("Invalid port accepted");
        }
        catch (ArgumentException e) when (e.Message.Contains("Endpoint")) { }
    }
    new SakuraTranslateEndpoint().Initialize(new Settings(new() { ["Endpoint"] = "https://example.test:9443/custom/translate" }));
}

void TraditionalChinese()
{
    if (!OperatingSystem.IsWindows()) return;
    var endpoint = host.Create(new() { ["TraditionalChinese"] = "True", ["HistorySize"] = "1",
        ["ModelName"] = "GalTransl", ["ModelVersion"] = "3.7" });
    var result = host.Run(endpoint, "「漢字」", Reply.Text("「汉字」"));
    Check(result.Output == "「漢字」", $"Windows Traditional Chinese conversion failed: {result.Error}");
    Success(endpoint, "「次」", "「下一句」");
    Check(host.Request.User.Contains("历史翻译：「汉字」"), "Output conversion changed the model's dialogue history");
}

void Timeout()
{
    var endpoint = host.Create(new() { ["RequestTimeoutSeconds"] = "1" });
    var result = host.Run(endpoint, "猫", new Reply(null));
    Check(result.Output == null && result.Error?.Contains("timed out") == true, "Stalled request did not time out");
}

foreach (var (name, test) in new (string, Action)[] {
    (nameof(ModelAliases), ModelAliases), (nameof(GalTransl), GalTransl),
    (nameof(Sakura), Sakura), (nameof(Replies), Replies), (nameof(Timeout), Timeout),
    (nameof(TraditionalChinese), TraditionalChinese), (nameof(EndpointSettings), EndpointSettings) })
{
    test();
    Console.WriteLine($"PASS {name}");
}
