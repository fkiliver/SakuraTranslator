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
    result = host.Run(endpoint, "犬", Reply.Text("", "length"), Reply.Text("小狗"));
    Check(result.Output == "小狗" && host.Requests.Length == 2, "Truncation before first visible token");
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
    var retry = host.Create(new() { ["ApiProtocol"] = "Responses", ["FixDegeneration"] = "True" });
    const string incomplete = """{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"}}""";
    result = host.Run(retry, "「こんにちは」", new Reply(incomplete), ok);
    Check(result.Output == "「你好」" && host.Requests.Length == 2, "Responses budget retry");
    foreach (var nonRetryable in new[] { incomplete.Replace("max_output_tokens", "content_filter"),
        """{"status":"incomplete","incomplete_details":null}""", incomplete.Insert(1, "\"error\":{},") })
    {
        result = host.Run(retry, "猫", new Reply(nonRetryable));
        Check(result.Error != null && host.Requests.Length == 1, "Responses refusal or provider error retried");
    }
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
        ("ZMCZの鍵", "钥匙"), ("命 %1$d", "生命 %d"),
        ("一\n二", "壹贰"), (@"朝\n夜", "早晚"),
        ("一\n\n二","壹\n贰\n"), ("薬", "⟦S0⟧药")
    })
    {
        var rejected = host.Run(endpoint, pair.Item1, Reply.Text(pair.Item2));
        Check(rejected.Output == null && rejected.Error?.Contains("Game text mismatch") == true, "Unsafe translation cached");
    }
    Success(endpoint,"「次」","「下一句」");
    Check(!host.Request.User.Contains("他的剑") && host.Request.User.Contains("勇者") && host.Request.User.Contains("元」") && !host.Request.User.Contains("<color"), "Failed check leaked into history");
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
        var result = host.Run(endpoint,"<link=\"汉字\">漢字</link>",Reply.Text("⟦S0⟧汉字</link>"));
        Check(result.Output == "<link=\"汉字\">漢字</link>", "Traditional mapping changed a link ID");
    }
    Success(host.Create(new()),"猫{0}","小猫"); // old unprotected INI
}


void ControlArguments()
{
    var endpoint = host.Create(new()
    {
        ["ProtectGameText"] = "True", ["ModelVersion"] = "2.0beta1", ["HistoryMode"] = "Smart", ["HistorySize"] = "2",
        ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"係員":"工作人员"}"""
    });
    const string prefix = @"\N<係員>\V[40]";
    const string source = prefix + "のレベルが上がったみたいです！";
    var result = host.Run(endpoint, source, Reply.Text("⟦S0⟧⟦S1⟧的等级好像提升了！"));
    Check(result.Output == prefix + "的等级好像提升了！" && host.Request.User.EndsWith("⟦S0⟧⟦S1⟧のレベルが上がったみたいです！") &&
          !host.Request.User.Contains("係員") && !host.Request.User.Contains("工作人员") && !host.Request.User.Contains(@"\V[40]"),
          "Control argument exposed in first request or matched by the dictionary");
    Success(endpoint, "「次は？」", "「接下来呢？」");
    var messages = host.Request.Messages;
    Check(messages.GetArrayLength() == 3 && messages[0].GetProperty("content").GetString() == "のレベルが上がったみたいです！" &&
          messages[1].GetProperty("content").GetString() == "的等级好像提升了！", "Control argument leaked into history");

    const string nested = @"\FX[効果(\V[2])]<link=道具>";
    result = host.Run(endpoint, nested + "鍵</link>{0:回}", Reply.Text("⟦S0⟧⟦S1⟧钥匙</link>⟦S2⟧"));
    Check(result.Output == nested + "钥匙</link>{0:回}" && !host.Request.User.Contains("効果") &&
          !host.Request.User.Contains("道具") && !host.Request.User.Contains("回"), "Nested argument or attribute changed");
    Check(host.Run(endpoint, prefix).Output == prefix && host.Requests.Length == 0, "Pure controls should stay local");
    foreach (var bad in new[] { @"\N<工作人员>\V[40]的等级提升了！", "⟦S1⟧⟦S0⟧等级提升了！", "⟦S1⟧等级提升了！" })
        Check(host.Run(endpoint, source, Reply.Text(bad)).Error?.Contains("Game text mismatch") == true,
              "Model replaced, reordered or lost a protected argument");
}

void SyntaxCorpus()
{
    var corpus = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game-syntax.json")));
    foreach (var row in corpus.RootElement.EnumerateArray())
    {
        string source = row[0].GetString()!;
        var parts = GameSyntax.Scan(source);
        Check(parts.All(p => p.Type != GameSyntax.Kind.Broken) &&
            parts.Where(p => p.Type != GameSyntax.Kind.Break).Select(p => p.Value)
                 .SequenceEqual(row[1].EnumerateArray().Select(x => x.GetString())), "Tokenizer mismatch: " + source);
        var plan = new GameText(source, true, new TermIndex(), null!);
        string text = plan.Request;
        Check(plan.TryRestore(ref text, out _) && text == source, "Mask round trip: " + source);
    }

    var endpoint = host.Create(new() { ["ProtectGameText"] = "True" });
    const string localized = "音声?.再生?.(\"オリオ\", f(`月${id}`))";
    var localResult = host.Run(endpoint, "ミカ、" + localized + "を聞いて。", Reply.Text("美嘉，听⟦S0⟧。"));
    Check(localResult.Output == "美嘉，听" + localized + "。" && !host.Request.User.Contains("オリオ"),
        "Restored Japanese call absorbed Chinese prose");
    foreach (var source in new[] { "<sprite name=\"花\">", "「⟦S0⟧{0}」", "`show(\"星乃\")`",
            "${fn(`月${a}`)}", "$gameActors.actor(1).name()", "img/朝.png", "♥☆", "音声(\"オリオ\")" })
    {
        var result = host.Run(endpoint, source);
        Check(result.Output == source && host.Requests.Length == 0, "Sent pure script / resource to model: " + source);
    }
    foreach (var source in new[] { "朝${f(2)", "「`開く」", @"夜\C[\V[2]", "音声(\"オリオ\"" })
        Check(host.Run(endpoint, source).Error?.Contains("Unclosed") == true, "Sent unclosed expression");
    var collision = host.Run(endpoint, "⟦S0⟧の鍵", Reply.Text("⟦S1⟧的钥匙"));
    Check(collision.Output == "⟦S0⟧的钥匙", "Source marker collision");
    foreach (var bad in new[] { "⟦S1⟧和⟦S0⟧", "⟦S0⟧和⟦S1⟧${fn()}", "⟦S0⟧和⟦S1⟧`", "⟦S0⟧和⟦S0⟧" })
        Check(host.Run(endpoint, "${a}と${b}", Reply.Text(bad)).Error != null, "Accepted modified game code");
}

void ProperNames()
{
    var endpoint = host.Create(new()
    {
        ["ProtectGameText"] = "True", ["ModelName"] = "GalTransl", ["ModelVersion"] = "4",
        ["DictMode"] = "MatchOriginalText", ["HistoryMode"] = "Smart", ["HistorySize"] = "3",
        ["Dict"] = """{"星":"小星","星乃":["星野","女主角","lock"],"魔法":"法术","魔法使い":"魔法师","ミカ":["美嘉","","lock"],"鍵":"钥匙","HP":"体力"}"""
    });
    var name = host.Run(endpoint, "「星乃♡ﾐｶ」");
    Check(name.Output == "「星野♡美嘉」" && host.Requests.Length == 0, "Locked names should be local");
    const string line = "星乃「`魔法使いの${secret(`鍵${n}`)}よ♡`」";
    var result = host.Run(endpoint, line, Reply.Text("⟦S0⟧「⟦S1⟧魔法师的⟦S2⟧呀⟦S3⟧⟦S4⟧」"));
    Check(result.Output == "星野「`魔法师的${secret(`鍵${n}`)}呀♡`」", "Nested template or name corrupted: " + result.Error);
    var request = host.Request.User;
    Check(request.Contains("历史翻译：「星野 美嘉」"), "Locally restored dialogue missing from next request");
    Check(request.Contains("专名 星野 女主角") && request.Contains("魔法使い->魔法师") && !request.Contains("星->") &&
        !request.Contains("魔法->") && !request.Contains("鍵") && !request.Contains("secret"), "Glossary exposed script or shorter alias");
    Success(endpoint, "「PHPだ」", "「是PHP」");
    Check(!host.Request.User.Contains("体力") && !host.Request.User.Contains("secret") &&
        !host.Request.User.Contains("⟦S") && host.Request.User.Contains("星野"), "History leaked a script or partial ASCII match");
    Success(endpoint, "ＨＰ回復", "恢复体力");
    Check(host.Request.User.Contains("HP->体力"), "Fullwidth match lost");
    var latin = host.Create(new()
    {
        ["ModelName"] = "GalTransl", ["ModelVersion"] = "4", ["HistoryMode"] = "Smart", ["HistorySize"] = "1",
        ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"星乃":["Hoshino","","lock"]}"""
    });
    Check(host.Run(latin, "`星乃`").Output == "`Hoshino`", "Latin term turned a display template into a script");
    Check(host.Run(latin, "「`星乃`」").Output == "「`Hoshino`」", "Quoted Latin term was not restored");
    Success(latin, "「おはよう」", "「早安」");
    Check(host.Request.User.Contains("历史翻译：「 Hoshino 」"), "Template text disappeared from history");
    if (OperatingSystem.IsWindows())
    {
        var convert = host.Create(new()
        {
            ["TraditionalChinese"] = "True", ["ProtectGameText"] = "True", ["FixDegeneration"] = "True",
            ["DictMode"] = "Full", ["Dict"] = """{"星乃":["星汉","角色","lock"]}"""
        });
        var retry = host.Run(convert, "「{0}の星乃と${fn(\"汉字\")}の字」", Reply.Text("「失败」"),
            Reply.Text("「⟦S0⟧的⟦S1⟧和⟦S2⟧的汉字」"));
        Check(retry.Output == "「{0}的星汉和${fn(\"汉字\")}的漢字」", "Retry changed locked name, script or visible text");
        Check(host.Requests[1].User.Contains("⟦S1⟧->⟦S1⟧ #专名 星汉") &&
            !host.Requests[1].User.Contains("fn("), "Retry retained stale marker assignments");
    }
    var index = new TermIndex();
    index.Add("ミカ", "美嘉", "", true);
    index.Add("ﾐｶ", "米卡", "", true);
    index.Add("ガイ", "盖", "", false);
    var forms = index.Matches("ﾐｶとミカとｶﾞｲ", new());
    Check(forms.Select(x => x.Value.Target).SequenceEqual(new[] { "米卡", "美嘉", "盖" }), "Width and exact spelling");
    foreach (var invalid in new[] { "${fn()}", "名\n字", "\\C[2]", "<think>", "" })
    {
        bool rejected = false;
        try { index.Add("名前", invalid, "", true); }
        catch (FormatException) { rejected = true; }
        Check(rejected, "Unsafe locked term allowed");
    }
}

void ButtonLabels()
{
    var rules = ImageButtonLabels.Parse("""{"Play|Icon":"开始","Play|Disabled":"暂无存档"}""");
    Check(ImageButtonLabels.Match(rules, "Play", "Icon") == "开始", "Exact image pair");
    Check(ImageButtonLabels.Match(rules, "Play", "Disabled") == "暂无存档", "Alternate sprite");
    Check(ImageButtonLabels.Match(rules, "Play", "Other") == null, "Matched unrelated sprite");
    Check(ImageButtonLabels.Match(rules, "play", "Icon") == null, "Case-insensitive match");
    Check(ImageButtonLabels.Match(rules, "Other", "Icon") == null, "Matched unrelated button");
    Check(ImageButtonLabels.Parse("").Count == 0, "Default overlays enabled");
    foreach (var invalid in new[] { "[]", """{"A|B":3}""", """{"Play":"text"}""",
            """{"|B":"text"}""", """{"A|B":"<b>label</b>"}""", """{"A|B":"bad\nline"}""" })
    {
        bool failed = false;
        try { ImageButtonLabels.Parse(invalid); }
        catch (FormatException) { failed = true; }
        Check(failed, "Accepted invalid text labels");
    }
}

void NumericRules()
{
    var file = Path.Combine(AppContext.BaseDirectory, "game-rules.json");
    foreach (var row in System.Text.Json.JsonSerializer.Deserialize<string[][]>(File.ReadAllText(file))!)
    {
        var parts = GameSyntax.Scan(row[0]);
        bool Same(string t) => GameSemantics.SameRules(row[0], parts, t, GameSyntax.Scan(t, parts));
        Check(Same(row[1]), "Valid translation rejected: " + row[1]);
        Check(!Same(row[2]), "Meaning changed without warning: " + row[2]);
    }
    var endpoint = host.Create(new() { ["ProtectGameText"] = "True", ["ModelVersion"] = "2.0beta1" });
    var failed = host.Run(endpoint, "合計22点以上", Reply.Text("总计超过22点"));
    Check(failed.Output == null && failed.Error?.Contains("Numeric rule") == true, "Saved changed threshold");
    var retry = host.Create(new() {
        ["FixDegeneration"] = "True", ["ProtectGameText"] = "True", ["ModelVersion"] = "2.0beta1"
    });
    var result = host.Run(retry, "合計22点以上", Reply.Text("总计超过22点"), Reply.Text("总计⟦S0⟧"));
    Check(result.Output == "总计22点及以上" && host.Requests[1].User.Contains("包含边界"), "No targeted numeric retry");
    Check(host.Requests[1].User.Contains("⟦S0⟧->⟦S0⟧ #数值条件 22点及以上"), "Retry lacks bound marker");
    var invalid = host.Run(retry, "合計22点以上", Reply.Text("总计超过21点"), Reply.Text("总计超过⟦S0⟧"));
    Check(invalid.Output == null && invalid.Error?.Contains("Numeric rule") == true, "Contradictory override");
    var local = host.Run(retry, "22点以上", Reply.Text("超过22点"));
    Check(local.Output == "22点及以上" && host.Requests.Length == 1, "Local bound recovery");
    Success(endpoint, "道が1つ", "一条路");
}

void LocalNames()
{
    var endpoint = host.Create(new() { ["ProtectGameText"] = "True", ["ModelVersion"] = "2.0beta1" });
    foreach (string label in new[] { "日本語", "简体中文\n繁體中文", "<b>日本語</b>", "  中文（繁體）  " })
        Check(host.Run(endpoint, label).Output == label && host.Requests.Length == 0, "Sent a language selector");
    Success(endpoint, "日本語を読む", "阅读日语");
    var name = host.Run(endpoint, "ミナ（Mina）", Reply.Text("米娜⟦S0⟧"));
    Check(name.Output == "米娜（Mina）", "Misspelled annotation");
    Check(host.Run(endpoint, "ミナ（Mina）", Reply.Text("米娜（Mia）")).Output == null, "Missing alias cached");
    var terms = new TermIndex();
    terms.Add("Mina", "Mia", "", true);
    var plan = new GameText("ミナ（Mina）", true, terms, null!);
    string translated = plan.Request;
    Check(plan.TryRestore(ref translated, out _) && translated == "ミナ（Mia）", "User override ignored");
    var named = host.Create(new() {
        ["ProtectGameText"] = "True", ["ModelVersion"] = "2.0beta1", ["DictMode"] = "MatchOriginalText",
        ["Dict"] = """{"ミナ":["米娜","角色","lock"]}"""
    });
    var message = host.Run(named, @"「ミナ（Mina）、\V[40]の値は17点未満だよ。」",
        Reply.Text("「⟦S0⟧⟦S1⟧的值不到17点哦。」"));
    Check(message.Output == @"「米娜（Mina），\V[40]的值不到17点哦。」" &&
        host.Request.User.Contains("专名 米娜（Mina） 角色") && host.Request.User.Contains("游戏变量") &&
        !host.Request.User.Contains("⟦S2⟧"), "Separate alias caused variable loss");
    var kept = host.Run(named, @"ミナ、\V[1]の順", Reply.Text("⟦S0⟧和⟦S1⟧的顺序"));
    Check(kept.Output == @"米娜和\V[1]的顺序", "Changed an existing connector");
    const string script = "${f(\"（Mina）\")}";
    Check(new GameText(script, true, terms, null!).Request == "⟦S0⟧", "Overlapping control and name locks");
}

void ExactMenus()
{
    var endpoint = host.Create(new() {
        ["ModelVersion"] = "2.0beta1", ["HistorySize"] = "3", ["HistoryMode"] = "Smart",
        ["KeepOriginal"] = """["玩法说明","设置","退出游戏","开始游戏","「本地！」","#scene 5","a=b"]""",
        ["ProtectGameText"] = "True", ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"设置":["配置","","lock"]}"""
    });
    Success(endpoint, "「猫だ」", "「小猫」");
    foreach (string label in new[] { "玩法说明", " 设置 ", "退出游戏", "开始游戏", "「本地！」", "a=b" })
        Check(host.Run(endpoint, label).Output == label && host.Requests.Length == 0, "Menu was modified or requested");
    Success(endpoint, "「設定を変える？」", "「要改设置吗？」");
    Check(host.Request.Messages.GetArrayLength() == 3, "Menu affected dialogue");
    Check(host.Run(endpoint, "#scene 5").Output == "#scene 5", "Preserved scene marker");
    Success(endpoint, "「設定」", "「设定」");
    Check(host.Request.Messages.GetArrayLength() == 1, "Kept scene did not clear history");
    Success(endpoint, "開始", "开始");
    Success(endpoint, "開始ゲーム", "开始游戏");
    Success(endpoint, "玩法说明を読む", "阅读说明");
    Success(endpoint, "a=B", "A");
    Success(host.Create(new()), "设置", "设定");
}

void LongStory()
{
    var glossary = new TermIndex();
    glossary.Add("ミカ", "美嘉", "", true);
    glossary.Add("星の鍵", "星之钥", "", false);
    var now = DateTime.UtcNow;
    var h = new DialogueHistory(3, 192, 20, true, true, glossary);
    void Say(string src, string dst) => h.Complete(h.Begin(src, now), dst);
    string[] Read(string src) => h.Begin(src, now).Previous.Select(p => p.Value).ToArray();
    const string clue = "美嘉「星之钥在井底。」";
    Say("ミカ「星の鍵は井戸の下。」", clue);
    for (int i = 0; i < 40; ++i) Say($"商人「客は{i}人だ。」", $"商人「客人有{i}位。」");
    Say("ミカ「別の森よ。」", "米卡「另一片森林。」");
    Check(Read("ﾐｶ「それを見つけた？」").SequenceEqual(new[] {clue, "商人「客人有38位。」", "商人「客人有39位。」"}),
        "Recall lost a distant speaker, latest dialogue or a locked target");
    Check(Read("旅人「星の鍵を返せ。」")[0] == clue, "Glossary link missing");
    Check(!Read("ミカ「星の鍵は井戸の下。」").Contains(clue), "Recalled the input itself");
    Check(Read("設定").Length == 0, "Menu inherited story");
    Say("ミカとミカ「ただいま。」", "美嘉「回来了。」");
    Check(!Read("ミカ「次は？」").Contains("美嘉「回来了。」"), "A repeated pin was silently dropped");
    for (int i = 40; i < 96; ++i) Say($"商人「客は{i}人だ。」", $"商人「客人有{i}位。」");
    Check(!Read("ミカ「また会ったね。」").Contains(clue), "Unbounded story memory");
    var previous = h.Begin("「古い話」", now);
    h.Begin("第三章", now);
    h.Complete(previous, "「旧闻」");
    Check(Read("「次の話」").Length == 0, "Old reply crossed a chapter");
    Say(@"\N<秘密役>うん", @"\N<秘密役>嗯");
    Say("店主「客だ。」", "店主「来客了。」");
    Say("店主「次だ。」", "店主「下一位。」");
    Say("店主「最後だ。」", "店主「最后一位。」");
    var links = h.Begin(@"\Name<秘密役>そう", now).Previous;
    Check(links.Count == 3 && links[0].Key == "うん" && links[0].Value == "嗯",
        "Speaker command entered the prompt or failed to match");
    Check(h.Begin("「本当？」", now.AddSeconds(22)).Previous.Count == 0, "Story never expired");

    var endpoint = host.Create(new() { ["ModelVersion"] = "2.0beta1", ["HistorySize"] = "3",
        ["HistoryMode"] = "Story", ["HistoryChars"] = "192" });
    Success(endpoint, "星乃「井戸にあるよ。」", "星野「在井里。」");
    for (int i=0; i<4; ++i) Success(endpoint, $"店主「{i}枚だ。」", $"老板「{i}枚。」");
    Success(endpoint, "星乃「見つけた？」", "星野「找到了？」");
    var messages = host.Request.Messages;
    Check(messages.GetArrayLength() == 7 && messages[1].GetProperty("content").GetString() == "星野「在井里。」",
        "Story setting not applied to Sakura prompt");
}

void SmartHistory()
{
    var now = DateTime.UtcNow;
    var history = new DialogueHistory(3, 64, 10, true);
    var a = history.Begin("星乃「朝だ」", now);
    var b = history.Begin("雨が降り始めた。", now);
    Check(b.Previous.Count == 0, "In-flight text was sent");
    history.Complete(b, "下起雨了。");
    history.Complete(a, "星野「早上了」");
    Check(history.Begin("設定", now).Previous.Count == 0, "Menu inherited chapter");
    var c = history.Begin("「行こう」", now);
    Check(c.Previous.Select(x => x.Value).SequenceEqual(new[] { "星野「早上了」", "下起雨了。" }), "Arrival order replaced narrative order");
    Check(history.Begin("星乃「朝だ」", now).Previous.Count == 1, "Current line in history");
    history.Begin("#scene 2", now);
    history.Complete(c, "「走吧」");
    var d = history.Begin("「夜だ」", now);
    Check(d.Previous.Count == 0, "Stale reply crossed chapter");
    history.Complete(d, "「晚上了」");
    Check(history.Begin("「次」", now.AddSeconds(11)).Previous.Count == 0, "Dialogue did not expire");
    var budget = new DialogueHistory(3, 16, 30, true);
    budget.Complete(budget.Begin("「最初」", now), "「第一句」");
    budget.Complete(budget.Begin("「次だ」", now), "「第二句」");
    Check(budget.Begin("「最後」", now).Previous.Single().Value == "「第二句」", "History split a pair");
    var endpoint = host.Create(new() { ["ModelVersion"] = "2.0beta1", ["MaxConcurrency"] = "4",
        ["HistorySize"] = "3", ["HistoryMode"] = "Smart", ["HistoryChars"] = "64" });
    Success(endpoint, "今日は晴れ。", "今天放晴了。");
    Success(endpoint, "設定", "设置");
    Success(endpoint, "「本当？」", "「真的？」");
    Check(host.Request.Messages.GetArrayLength() == 3, "History disabled for parallel host");
    Success(endpoint, "第二章", "第二章");
    Success(endpoint, "「最後」", "「最后」");
    Check(host.Request.Messages.GetArrayLength() == 1, "Context crossed chapter");

    var block = new DialogueHistory(3, 160, 30, true);
    block.Complete(block.Begin("「過去」", now), "「过去」");
    var stale = block.Begin("「遅い」", now);
    var current = block.Begin("「前」\r\n<color=red>第三章</color>\n設定\n「朝だ」\r\n「夜だ」", now);
    Check(current.Previous.Count == 0, "Multiline chapter inherited old history");
    block.Complete(current, "「之前」\r\n<color=red>第三章</color>\n设置\n「早晨」\r\n「夜晚」");
    block.Complete(stale, "「迟到」");
    var next = block.Begin("「次」", now);
    Check(next.Previous.Select(x => x.Value).SequenceEqual(new[] { "「早晨」", "「夜晚」" }),
        "Multiline history leaked menus, stale scenes or reordered dialogue");
    block.Complete(block.Begin("「日」\n設定", now), "错行");
    Check(block.Begin("「朝だ」", now).Previous.Single().Value == "「夜晚」",
        "Unaligned lines or repeated source entered history");
}

void DialogueMarkers()
{
    foreach (var item in new[] {
        ("「行こう」", "\"走吧", "「走吧」"), ("『本当？』", "“真的？”", "『真的？』"),
        (" 「本当？」 ", " \"真的？\" ", " 「真的？」 "), ("「本当？」", "真的？", "真的？"),
        ("「彼が『猫』と」", "“他说『猫』”", "“他说『猫』”"), ("「一\n二」", "“一\n二”", "“一\n二”"),
        ("「猫」", "“他说“好”", "“他说“好”"), ("「${fn(\"名前\")}だよ」", "\"⟦S0⟧哦\"", "「${fn(\"名前\")}哦」")
    })
    {
        var plan = new GameText(item.Item1, true, new TermIndex(), null!);
        string reply = item.Item2;
        Check(plan.TryRestore(ref reply, out _) && reply == item.Item3, "Unexpected dialogue quote repair");
    }
    var history = new DialogueHistory(5, 256, 30, true);
    var now = DateTime.UtcNow;
    history.Complete(history.Begin("「春」", now), "「春天」");
    var answer = history.Begin(@"\N<係員>うん", now);
    Check(answer.Previous.Count == 1, "A named short reply inherited no history");
    history.Complete(answer, @"\N<係員>嗯");
    foreach (var menu in new[] { "設定", "セーブしますか？", "ゲームを終了しますか？", "タイトル画面に戻りますか？", @"\N[1]設定" })
        Check(history.Begin(menu, now).Previous.Count == 0, "Menu inherited dialogue");
    const string hidden = "```js\n#scene 5\n◆◆◆\n\nf('秘密')\n```";
    history.Complete(history.Begin(hidden + "\n【ミカ】まだ", now), hidden + "\n【美嘉】还没");
    history.Complete(history.Begin("ミカ、音声(\"オリオ\")を聞いて。", now), "听到美嘉和音声(\"オリオ\")后。");
    history.Complete(history.Begin("人物[ \"カナ\" ].get(2)を表示します。", now), "显示人物[ \"カナ\" ].get(2)。");
    history.Complete(history.Begin("今はvoice.get(2).再生(\"始まり\")を聞いた。", now), "刚才听了voice.get(2).再生(\"始まり\")。");
    var styled = new DialogueHistory(2, 1024, 120, true);
    styled.Complete(styled.Begin(@"「\C[3]とても静かだ」", now), @"「\C[3]很安静」");
    styled.Complete(styled.Begin(@"「\C[4]がんばってね！」", now), @"「\C[4]加油！」");
    Check(styled.Begin("「次」",now).Previous.Count == 2, "Formatting hid a complete word");
    var partial = history.Begin("ちょっと、", now);
    Check(partial.Previous.Select(p => p.Key).SequenceEqual(new[] { "「春」", "うん", "【ミカ】まだ" }) &&
          partial.Previous.Select(p => p.Value).SequenceEqual(new[] { "「春天」", "嗯", "【美嘉】还没" }),
          "Hidden script reset dialogue or a speaker parameter leaked");
    history.Complete(history.Begin("「未完」\n\n「秋」", now), "「未完成」\n\n「秋天」");
    history.Complete(partial, "等一下，");
    history.Complete(history.Begin("「次」{0}", now), "「下一个」");
    Check(history.Begin("「最後」", now).Previous.Single().Value == "「秋天」", "Broken shape, blank boundary or stale turn");

    var endpoint = host.Create(new() {
        ["ModelVersion"] = "2.0beta1", ["HistorySize"] = "3", ["HistoryMode"] = "Smart", ["ProtectGameText"] = "True"
    });
    var result = host.Run(endpoint, @"\N<係員>うん", Reply.Text("⟦S0⟧嗯"));
    Check(result.Output == @"\N<係員>嗯", "Reply not restored");
    Success(endpoint, "「本当？」", "「是吗？」");
    var messages = host.Request.Messages;
    Check(messages.GetArrayLength() == 3 && messages[0].GetProperty("content").GetString() == "うん" &&
          messages[1].GetProperty("content").GetString() == "嗯", "Speaker argument in history");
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
    foreach (bool partial in new[] { false, true })
    {
        var result = host.Run(endpoint, "猫", new Reply(null, SendPartialBody: partial));
        Check(result.Output == null && result.Error?.Contains("timed out") == true,
              $"Stalled {(partial ? "body" : "headers")} did not time out: {result.Error ?? "reported success"}");
        Success(endpoint, "犬", "狗");
    }
    var closed = host.Run(host.Create(new()), "鳥", new Reply(null, SendPartialBody: true, CloseEarly: true));
    Check(closed.Output == null && closed.Error != null && !closed.Error.Contains("timed out"),
          "A peer that closes a partial response immediately is not a timeout");
}

foreach (var (name, test) in new (string, Action)[] {
    (nameof(ModelAliases), ModelAliases), (nameof(GalTransl), GalTransl),
    (nameof(Sakura), Sakura), (nameof(Replies), Replies), (nameof(Timeout), Timeout),
    (nameof(TraditionalChinese), TraditionalChinese), (nameof(EndpointSettings), EndpointSettings),
    (nameof(SyntaxCorpus), SyntaxCorpus), (nameof(ProperNames), ProperNames), (nameof(SmartHistory), SmartHistory),
    (nameof(ButtonLabels), ButtonLabels), (nameof(NumericRules), NumericRules), (nameof(LocalNames), LocalNames),
    ("StoryNotes.Validation", StoryNoteTests.Validation), ("StoryNotes.Selection", StoryNoteTests.Selection),
    ("StoryNotes.Templates", () => StoryNoteTests.Templates(host)),
    ("StoryNotes.Protection", () => StoryNoteTests.Protection(host)),
    ("StoryNotes.HiddenNames", () => StoryNoteTests.HiddenNames(host)),
    (nameof(LongStory), LongStory), (nameof(ExactMenus), ExactMenus),
    (nameof(DialogueMarkers), DialogueMarkers),
    (nameof(GameTextChecks), GameTextChecks), (nameof(ControlArguments), ControlArguments),
    (nameof(Responses), Responses), (nameof(PatchFormat), PatchFormat) })
{
    test();
    Console.WriteLine($"PASS {name}");
}
