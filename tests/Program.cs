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

void Responses()
{
    var endpoint = host.Create(new() { ["ApiProtocol"] = "responses", ["ApiModel"] = "my/alias",
        ["ModelVersion"] = "2.0beta1", ["HistorySize"] = "1", ["ProtectGameText"] = "True",
        ["UseApiKey"] = "True", ["TemperatureOverride"] = "0.25" });
    const string final = """{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"「你"},{"type":"output_text","text":"好」"}]}""";
    const string prefix = """{"status":"completed","output":[""";
    var ok = new Reply("""{"status":"completed","error":null,"output":[{"type":"reasoning"},{"type":"message","role":"assistant","phase":"commentary","content":[] },""" + final + "]}");
    var result = host.Run(endpoint, "「こんにちは」", ok);
    Check(result.Output == "「你好」" && result.Error == null, result.Error ?? "Incomplete final answer");
    var body = host.Request.Body;
    Check(body.GetProperty("model").GetString() == "my/alias" && host.Request.Authorization == "Bearer test-only", "Model ID and authentication");
    Check(body.GetProperty("max_output_tokens").GetInt32() == 512 && !body.GetProperty("store").GetBoolean()
        && !body.GetProperty("stream").GetBoolean() && body.EnumerateObject().Count() == 5, "Responses fields");
    Check(body.GetProperty("input")[0].GetProperty("content").GetString()!.EndsWith("「こんにちは」", StringComparison.Ordinal), "Responses source");
    result = host.Run(endpoint, "「もう一度」", new Reply(prefix + final.Replace("\"status\":\"completed\",","") + "]}"));
    Check(result.Output == "「你好」", result.Error ?? "Optional status");
    var history = host.Request.Body.GetProperty("input");
    Check(history.GetArrayLength() == 3 && history[1].GetProperty("role").GetString() == "assistant" &&
        history[1].GetProperty("content").GetString() == "「你好」", "Explicit history");
    foreach (var invalid in new[] { "{}", "null", """{"type":"function_call"}""", final + "," + final,
        final.Replace("output_text","refusal"), final.Replace("completed","incomplete"),
        final.Replace("\"completed\"","null"), final.Replace("你","<think>"), final.Replace("你","{0}") })
    {
        result = host.Run(endpoint, "「猫」", new Reply(prefix + invalid + "]}"));
        Check(result.Output == null && result.Error != null, "Invalid Responses message accepted: " + invalid);
    }
    result = host.Run(endpoint, "猫", new Reply(prefix.Replace("completed","incomplete") + final + "]}"));
    Check(result.Output == null && result.Error?.Contains("incomplete") == true, "Incomplete response cached");
    result = host.Run(endpoint, "猫", new Reply(prefix.Replace("{","{\"error\":{},") + final + "]}"));
    Check(result.Output == null && result.Error != null, "Provider error accepted");
    try { host.Create(new() { ["ApiProtocol"] = "invalid" }); throw new Exception("Unknown protocol accepted"); }
    catch (ArgumentException e) when (e.Message.Contains("ApiProtocol")) { }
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

void GameTextChecks()
{
    var settings = new Dictionary<string,string> { ["ProtectGameText"] = "True", ["ModelName"] = "GalTransl",
        ["ModelVersion"] = "4", ["HistorySize"] = "2" };
    var endpoint = host.Create(settings);
    const string source = "「<color=#ff0>勇者{{A}}</color>は{0:N0}円」";
    const string target = "「<color=#ff0>勇者{{A}}</color>有{0:N0}元」";
    Success(endpoint, source, target);
    var windows = host.Run(endpoint, "一\r\n二\n三", Reply.Text("壹\n贰\r叁"));
    Check(windows.Output == "壹\r\n贰\n叁", "Preserve per-line separators");
    foreach (var pair in new[] {
        ("{0}と{1}", "{1}和{0}"), ("{0}{0}人", "{0}个人"), ("猫", "<color=red>猫</color>"),
        ("<size=30>薬草</size>", "<size=40>草药</size>"), ("「{{A}}の剣」", "「他的剑」"),
        ("ZMCZの鍵", "钥匙"), ("<sprite name=\"花\">", "花"), ("命 %1$d", "生命 %d"),
        ("一\n二", "壹贰"), (@"朝\n夜", "早晚"), ("「⟦S0⟧{0}」","「⟦S0⟧」"),
        ("一\n\n二","壹\n贰\n"), ("薬", "⟦S0⟧药")
    })
    {
        var rejected = host.Run(endpoint, pair.Item1, Reply.Text(pair.Item2));
        Check(rejected.Output == null && rejected.Error?.Contains("Game text mismatch") == true, "Unsafe translation cached");
    }
    Success(endpoint,"「次」","「下一句」");
    Check(!host.Request.User.Contains("他的剑") && host.Request.User.Contains(target), "Failed check leaked into history");
    settings["FixDegeneration"] = "True";
    endpoint = host.Create(settings);
    var retried = host.Run(endpoint, source, Reply.Text("「勇者」"), Reply.Text("「⟦S0⟧勇者⟦S1⟧⟦S2⟧有⟦S3⟧元」"));
    Check(retried.Output == target && host.Requests.Length == 2, "Formatting retry did not restore controls");
    Check(host.Requests[1].User.EndsWith("「⟦S0⟧勇者⟦S1⟧⟦S2⟧は⟦S3⟧円」"), "Unexpected masking");
    foreach (var bad in new[] {"「⟦S1⟧⟦S0⟧」","「⟦S0⟧」","「⟦S0⟧⟦S1⟧⟦S1⟧」","「⟦S0⟧⟦S1⟧{2}」"})
    {
        var failed = host.Run(endpoint, "「{0}の{1}」", Reply.Text("无格式"), Reply.Text(bad));
        Check(failed.Output == null && host.Requests.Length == 2 && failed.Error != null, "Damaged marker accepted");
    }
    if (OperatingSystem.IsWindows())
    {
        settings["TraditionalChinese"] = "True";
        endpoint = host.Create(settings);
        var result = host.Run(endpoint,"<link=\"汉字\">漢字</link>",Reply.Text("<link=\"汉字\">汉字</link>"));
        Check(result.Output == "<link=\"汉字\">漢字</link>", "Traditional mapping changed a link ID");
    }
    Success(host.Create(new()),"猫{0}","小猫"); // old unprotected INI
}

void PatchFormat()
{
    // The JS test writes these same lines. Check them against the host decoder, not a second parser.
    var helper = typeof(ITranslationContext).Assembly.GetType("XUnity.AutoTranslator.Plugin.Core.Utilities.TextHelper", true)!;
    var decode = helper.GetMethod("ReadTranslationLineAndDecode",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
    var file = Path.Combine(AppContext.BaseDirectory,"xunity-pairs.json");
    var pairs = System.Text.Json.JsonSerializer.Deserialize<string[][]>(File.ReadAllText(file))!;
    foreach (string[] pair in pairs)
    {
        var decoded = (string[])decode.Invoke(null, [pair[2]])!;
        Check(decoded[0] == pair[0] && decoded[1] == pair[1],"XUnity failed to decode the exported correction");
    }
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
    (nameof(TraditionalChinese), TraditionalChinese), (nameof(EndpointSettings), EndpointSettings),
    (nameof(GameTextChecks), GameTextChecks), (nameof(Responses), Responses), (nameof(PatchFormat), PatchFormat) })
{
    test();
    Console.WriteLine($"PASS {name}");
}
