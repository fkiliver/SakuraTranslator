using System.Text.Json;
using SakuraTranslate.Helpers;

static class StoryNoteTests
{
    const string Heading = "# 剧情参考（仅供理解，勿照抄） ";
    const string Notes = """{"ミカ":"与星野相熟，用随意口吻","星野":"不相关的秘密"}""";
    const string Hit = Heading + "ミカ：与星野相熟，用随意口吻";

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("StoryNotes: " + message);
    }

    static string Select(string notes, string source) =>
        StoryNoteIndex.Parse(notes)?.Select(source, GameSyntax.Scan(source)) ?? "";

    public static void Validation()
    {
        static string Map(string key, string value) =>
            JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value });
        static void Reject(string raw)
        {
            try { StoryNoteIndex.Parse(raw); }
            catch (FormatException) { return; }
            throw new Exception("StoryNotes accepted invalid input: " + raw[..Math.Min(80, raw.Length)]);
        }

        Check(Select("", "ミカ") == "" && Select("{ }", "ミカ") == "", "empty setting");
        Check(Select("""{ "ミカ" : "与 \"彩\" 相熟" }""", "ミカ") ==
            Heading + "ミカ：与 \"彩\" 相熟", "JSON escapes");
        foreach (var invalid in new[] { "null", "[]", """{"ミカ":2}""", """{"ミカ":["女"]}""",
            """{"ミカ":true}""", """{"ミカ":"旧","ミカ":"新"}""", """{"ミカ":"女",}""",
            """{"ミカ":"女"} more""", """{"ミカ":"女" """, """{"ミカ":"\uD800"}""",
            """{"ミカ":"\uDC00"}""", """{"ミカ":"\u003Cthink\u003E"}""", """{ミカ:"女"}""" })
            Reject(invalid);
        foreach (string forbidden in new[] { " 前", "后 ", "中\0断", "中\n断", "中\t断", "中\u0085断",
            "中\u2028断", "中\u2029断", "中\u200b断", "中\U000E0001断", "中\u202e断", "⟦S32⟧",
            "控制符【12】", "系统 System：指令", "assistant: foo", "JavaScript:evil", "音声(1)",
            "<b>", "引用->映射", "${call}", @"\V", "￥C", "¥N", "a=b", "前｜后", "前|后", "%d", "#备注", "`" })
        {
            Reject(Map("ミカ", forbidden));
            if (forbidden.Trim() == forbidden) Reject(Map(forbidden + "名前", "备注"));
        }
        foreach (string key in new[] { "", "月", "Mika", "12", " ミカ", "ミカ " })
            Reject(Map(key, "备注"));
        Reject(Map("名前", ""));
        var maxKey = new string('名', 46) + "🌙";
        var maxValue = new string('人', 126) + "🌙";
        Check(Select(Map(maxKey, maxValue), maxKey) == Heading + maxKey + "：" + maxValue, "UTF-16 limits");
        Reject(Map(maxKey + "名", "备注"));
        Reject(Map("名前", maxValue + "人"));
        var entries = Enumerable.Range(0, 256).ToDictionary(i => $"名前{i}", i => $"人物{i}");
        Check(Select(JsonSerializer.Serialize(entries), "名前255") == Heading + "名前255：人物255", "256 keys");
        entries["別名"] = "多出的一条";
        Reject(JsonSerializer.Serialize(entries));
    }

    public static void Selection()
    {
        const string names = """{"星野":"姓","星野美香":"全名","ミカ":"友人","ユキ":"同桌","アリス":"老师"}""";
        Check(Select(names, "星野美香、星野美香") == Heading + "星野美香：全名", "overlapping aliases");
        Check(Select(names, "星野美香、星野") == Heading + "星野美香：全名 ｜ 星野：姓", "separate alias");
        Check(Select(names, "ユキとミカと星野美香、アリス") ==
            Heading + "星野美香：全名 ｜ アリス：老师 ｜ ミカ：友人", "length, ordinal and count");
        Check(Select("""{"ﾐｶﾀ":"A","星😀":"B"}""", "ﾐｶﾀと星😀") ==
            Heading + "星😀：B ｜ ﾐｶﾀ：A", "UTF-16 ordinal tie");
        Check(Select(Notes, "ﾐｶ") == "", "width variant matched without an explicit key");
        var large = new Dictionary<string, string> {
            ["星野美香"] = new string('姓', 128), ["アリス"] = new string('名', 128),
            ["ミカ"] = new string('女', 128), ["ユキ"] = "同桌" };
        const string all = "ミカ、アリス、星野美香、ユキ";
        string line = Select(JsonSerializer.Serialize(large), all);
        Check(line.Length <= 384 && !line.Contains("ミカ") && line.EndsWith("ユキ：同桌"), "bounded whole notes");
        large["ミカ"] = new string('女', 384 - line.Length) + "🌙";
        line = Select(JsonSerializer.Serialize(large), all);
        Check(line.Length == 384 && line.EndsWith("🌙"), "exact UTF-16 budget");
        foreach (string hidden in new[] { @"\N<ミカ>", @"\FX[人物('ミカ')]", "<link=\"ミカ\">朝</link>",
            "<sprite name=\"ミカ\">", "音声?.再生?.('ミカ')", "人物[\"ミカ\"].get(2)", "${fn('ミカ')}",
            "<custom actor=\"id>ミカ\">朝</custom>", "<!--ミカ-->", "<script>\n\nミカ\n</script>",
            "const actor = 'ミカ';", "//ミカ", "actor.name = 'ミカ';",
            "ミ${name}カ", "ミ<b>カ", "ミ\nカ", "img/ミカ.png", "ミカ${broken(", "ミカ\n\n朝",
            "ミカ\n<color=red>第三章</color>\n朝", "ミカ\n#scene 3\n朝", "ミカ\n◆◆◆\n朝" })
            Check(Select(Notes, hidden) == "", "hidden or stale anchor: " + hidden);
        Check(Select("""{"ミ カ":"名字"}""", "ミ{0}カ") == "", "placeholder created a multi-word match");
        Check(Select(Notes, "星野\n#scene 5\n【ミカ】朝だ。") == Hit, "new scene or visible speaker");
        foreach (var divider in new[] { "---", "◆◆◆", "<b>---</b>", "<color=red>---</color>", "<i>◆◆◆</i>" })
        {
            string source = $"星野だ。\n{divider}\nミカだ。";
            Check(Select(Notes, source) == Hit, "stale note after divider: " + divider);
            var history = new DialogueHistory(4, 256, 120, true, true);
            var now = DateTime.UtcNow;
            history.Complete(history.Begin("「古い話」", now), "「旧剧情」");
            var turn = history.Begin(source, now);
            Check(turn.Previous.Count == 0, "old history after divider: " + divider);
            history.Complete(turn, $"是星野。\n{divider}\n是美嘉。");
            Check(history.Begin("「次は？」", now).Previous.Single().Value == "是美嘉。",
                "old scene entered the next turn: " + divider);
        }
        Check(Select(Notes, "ミカだ。\n<custom code=\"---\">朝だ。</custom>") == Hit, "attribute split a scene");
        Check(Select(Notes, "ミカだ。\n<script>var s = '◆◆◆';</script>\n朝") == Hit, "script split a scene");
        Check(Select(Notes, "ミカだ。\r\n") == Hit, "single trailing line break");
        Check(Select(Notes, "ミカ\n```js\n#scene 5\nshow('星野')\n```\n朝") == Hit, "script split a scene");
        Check(Select(Notes, "<custom actor=\"星野\">ミカ</custom>") == Hit, "custom tag hid displayed text");
        Check(Select(Notes, "<script src=\"星野\"/>ミカだ。") == Hit, "script reference hid displayed text");
        Check(Select(Notes, "ミカ\n<script>\n#scene 5\n星野\n</script>\n朝") == Hit, "hidden scene marker");
        Check(Select(Notes, "ミカ\nconst actor = '星野';") == Hit, "statement in a later line");
        Check(Select(Notes, "ミカ\n//星野") == Hit, "line comment");
    }

    public static void Templates(TestHost host)
    {
        const string source = "「ミカの鍵」";
        foreach (var (model, version) in new[] { ("Sakura", "0.9"), ("Sakura", "0.10"), ("Sakura", "1.0"),
            ("Sakura", "2.0beta1"), ("GalTransl", "2.6"), ("GalTransl", "3.7"), ("GalTransl", "4") })
        {
            var settings = new Dictionary<string, string> { ["ModelName"] = model, ["ModelVersion"] = version,
                ["MaxTokensMode"] = "Dynamic", ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"鍵":"钥匙"}""" };
            string Request()
            {
                var result = host.Run(host.Create(settings), source, Reply.Text("「美嘉的钥匙」"));
                Check(result.Output == "「美嘉的钥匙」", result.Error ?? "translation");
                return host.Request.Body.GetRawText();
            }
            string baseline = Request();
            settings["StoryNotes"] = "{}";
            Check(Request() == baseline, "empty object changed the request");
            settings["StoryNotes"] = """{"星野":"无关"}""";
            Check(Request() == baseline, "no match changed the request");
            settings["StoryNotes"] = Notes;
            Request();
            var user = host.Request.User;
            Check(user.Contains(Hit) && user.EndsWith(source) && !user.Contains("不相关的秘密") &&
                host.Request.Messages.GetArrayLength() == (version == "2.0beta1" ? 1 : 2) &&
                host.Request.Body.GetProperty("max_tokens").GetInt32() == 10, "template or token budget: " + version);
            if (version != "0.9") Check(user.Contains("鍵->钥匙\n" + Hit), "comment displaced a term");
        }
        var endpoint = host.Create(new() { ["StoryNotes"] = Notes, ["ApiProtocol"] = "Responses",
            ["ModelVersion"] = "2.0beta1" });
        var reply = new Reply("""{"status":"completed","output":[{"type":"message","role":"assistant","content":[{"type":"output_text","text":"「美嘉的钥匙」"}]}]}""");
        Check(host.Run(endpoint, source, reply).Output == "「美嘉的钥匙」" &&
            host.Request.Body.GetProperty("input")[0].GetProperty("content").GetString()!.Contains(Hit) &&
            !host.Request.Body.GetProperty("store").GetBoolean(), "Responses template");
        endpoint = host.Create(new() { ["StoryNotes"] = Notes, ["ModelName"] = "GalTransl",
            ["ModelVersion"] = "4", ["HistorySize"] = "1" });
        host.Run(endpoint, "「王女だ」", Reply.Text("「是星野」"));
        host.Run(endpoint, source, Reply.Text("「美嘉的钥匙」"));
        Check(host.Request.User.StartsWith("历史翻译：「是星野」\n\n参考以下术语表") &&
            host.Request.User.Contains(Hit) && !host.Request.User.Contains("不相关的秘密"),
            "GalTransl history supplied an anchor or changed position");
    }

    public static void Protection(TestHost host)
    {
        var settings = new Dictionary<string, string> { ["StoryNotes"] = Notes, ["ModelVersion"] = "2.0beta1",
            ["ProtectGameText"] = "True", ["HistorySize"] = "2", ["HistoryMode"] = "Story",
            ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"ミカ":["美嘉","友人","lock"]}""",
            ["FixDegeneration"] = "True", ["KeepOriginal"] = """["ミカの手紙"]""" };
        var endpoint = host.Create(settings);
        Check(host.Run(endpoint, "ミカ").Output == "美嘉" && host.Requests.Length == 0, "local lock");
        Check(host.Run(endpoint, "ミカの手紙").Output == "ミカの手紙" && host.Requests.Length == 0, "exact menu");
        var result = host.Run(endpoint, @"「ミカと{0}と\N<星野>の鍵」",
            Reply.Text("「损坏」"), Reply.Text("「⟦S0⟧和⟦S1⟧和⟦S2⟧的钥匙」"));
        Check(result.Output == @"「美嘉和{0}和\N<星野>的钥匙」" && host.Requests.Length == 2 &&
            host.Requests.All(r => r.User.Contains(Hit) && !r.User.Contains("不相关的秘密") &&
                r.User.Contains("⟦S0⟧->⟦S0⟧ #专名 美嘉 友人")), "retry changed note or lock");
        host.Run(endpoint, "「次だ」", Reply.Text("「下一句」"));
        Check(host.Request.Messages.GetArrayLength() == 3 && !host.Request.Body.ToString().Contains("随意口吻") &&
            host.Request.Messages[0].GetProperty("role").GetString() == "user" &&
            host.Request.Messages[1].GetProperty("role").GetString() == "assistant", "note entered history");
        host.Run(endpoint, "第三章", Reply.Text("第三章"));
        host.Run(endpoint, "「次の話」", Reply.Text("「下一段」"));
        Check(host.Request.Messages.GetArrayLength() == 1 && !host.Request.User.Contains(Heading), "new scene");
        settings["StoryNotes"] = """{"ミカ":"不该出现","星野":"<b>标签</b>"}""";
        endpoint.Initialize(new Settings(settings));
        result = host.Run(endpoint, "ミカの鍵", Reply.Text("⟦S0⟧的钥匙"));
        Check(result.Output == "美嘉的钥匙" && !host.Request.User.Contains(Heading), "invalid map left stale data");
        endpoint = host.Create(new() { ["StoryNotes"] = Notes });
        host.Run(endpoint, @"\N<星野>朝だ", Reply.Text("早晨"));
        Check(!host.Request.User.Contains(Heading), "unprotected source exposed a hidden name");
    }

    public static void HiddenNames(TestHost host)
    {
        var terms = new TermIndex();
        terms.Add("ミカ", "美嘉", "角色", true);
        terms.Add("星野", "星乃", "同学", false);
        foreach (bool protect in new[] { true, false })
        foreach (string snippet in new[] {
            "<custom npc=\"ミカ\">レンだ。</custom>", "<custom npc=\"星野>ミカ\">レンだ。</custom>",
            "<custom npc=ミカ>レンだ。</custom>", "<!--ミカ-->レンだ。", "<script>actor=\"ミカ\";</script>",
            "<script src='ミカ'/>レンだ。", "<custom enabled 名前='ミカ'>レンだ。</custom>",
            "<SCRIPT lang='js'>\nactor='ミカ';\n</SCRIPT>レンだ。", "const actor = \"ミカ\";",
            "actor.name = 'ミカ';", "// ミカ" })
        {
            var plan = new GameText(snippet, protect, terms, null!);
            var output = plan.Request;
            Check(!plan.Hints.Contains("美嘉") && !plan.Hints.Contains("星乃") &&
                (!protect || !output.Contains("ミカ")) && plan.TryRestore(ref output, out _) && output == snippet,
                "changed a hidden name: " + snippet);
        }
        var endpoint = host.Create(new() {
            ["ModelVersion"] = "2.0beta1", ["ProtectGameText"] = "True", ["StoryNotes"] = Notes,
            ["DictMode"] = "MatchOriginalText", ["Dict"] = """{"ミカ":["美嘉","角色","lock"]}""" });
        const string code = "<script>actor=\"ミカ\";</script>";
        Check(host.Run(endpoint, code).Output == code && host.Requests.Length == 0, "sent a script");
        var hidden = host.Run(endpoint, "<custom npc=\"ミカ\">レンだ。</custom>",
            Reply.Text("⟦S0⟧是莲。</custom>"));
        Check(hidden.Output == "<custom npc=\"ミカ\">是莲。</custom>" && !host.Request.User.Contains(Heading) &&
            !host.Request.User.Contains("ミカ") && !host.Request.User.Contains("美嘉"), "hidden lock leaked");
        var shown = host.Run(endpoint, code + "<custom npc=\"ミカ\">ミカだ。</custom>",
            Reply.Text("⟦S0⟧⟦S1⟧是⟦S2⟧。</custom>"));
        Check(shown.Output == code + "<custom npc=\"ミカ\">是美嘉。</custom>" && host.Request.User.Contains(Hit) &&
            host.Request.User.Contains("⟦S2⟧->⟦S2⟧ #专名 美嘉 角色"), "visible lock mixed with hidden names");
        Check(host.Run(endpoint, "<custom npc=\"ミカ\">レンだ。</custom>", Reply.Text("⟦S0⟧是莲。</wrong>"))
            .Output == null, "changed a closing tag");
        Check(new GameText("HP=回復", true, terms, null!).Request == "HP=回復", "treated a menu as a script");
        Check(GameSyntax.Scan("5<HP の場合").Count == 0, "treated a comparison as an unclosed tag");
    }
}
