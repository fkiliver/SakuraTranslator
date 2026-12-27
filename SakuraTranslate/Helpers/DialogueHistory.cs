using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Pair = System.Collections.Generic.KeyValuePair<string, string>;

namespace SakuraTranslate.Helpers
{
    /// <summary>Snapshot completed lines at request time. Only the game thread advances coroutines.</summary>
    internal sealed class DialogueHistory
    {
        private static readonly Regex Scene = new Regex(
            @"^(?:[#@\[](?:scene|map|event|chapter)\b|(?:第[0-9０-９一二三四五六七八九十百]+[章幕話節]|序章|終章|プロローグ|エピローグ)(?:$|[\s:：・]))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Divider = new Regex(@"^[-=─━—*＊◆◇■□※]{3,}$");
        private static readonly Regex Story = new Regex(@"[「『“]|[。！？!?…」』”]$|^[^:：\n]{1,16}[:：].+");
        private static readonly Regex Kana = new Regex(@"[ぁ-ゖ]");
        private static readonly Regex Speaker = new Regex(@"^[\\\x1b¥￥](?:N|Name)<[^<>\r\n]{1,64}>$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Label = new Regex(@"^【[^】]{1,24}】\s*\S");
        // A removed object can leave a leading を. Keep words such as とても after a color tag.
        private static readonly Regex MissingArgument = new Regex(@"(?:^|\s)を|[「『、，,]\s+[がにへと](?=[\u4e00-\u9fffァ-ヺ])");
        private static readonly Regex Menu = new Regex(
            @"^(?:(?:(?:ゲーム|データ)を)?(?:セーブ|ロード|終了|上書き)しますか|タイトル(?:画面)?に戻りますか)[?？]?$");
        private readonly int _size, _budget, _timeout;
        private static readonly Regex Named = new Regex(@"^(?:【([^】]{1,24})】|([\w・･ー々ﾞﾟ\u3099\u309a]{1,24})\s*(?=[「『“：:]))");
        private readonly bool _smart, _linked;
        private readonly TermIndex _glossary;
        private readonly List<Entry> _entries = new List<Entry>();
        private long _next, _scene;
        private DateTime _last;

        internal sealed class Turn
        {
            internal long Scene, Id;
            internal string[] Sources;
            internal HashSet<string>[] Tags;
            internal List<GameSyntax.Part> Shape;
            internal readonly List<Pair> Previous = new List<Pair>();
        }
        private sealed class Entry
        {
            internal long Id;
            internal Pair Text;
            internal HashSet<string> Tags;
        }

        internal DialogueHistory(int size, int chars, int seconds, bool smart, bool linked = false,
            TermIndex glossary = null)
        {
            _size = size;
            _budget = chars;
            _timeout = seconds;
            _smart = smart;
            _linked = linked && smart;
            _glossary = glossary;
        }

        private bool Relevant(string text, bool speaker)
        {
            if (_smart) return GameSyntax.Japanese.IsMatch(text) &&
                (speaker || !Menu.IsMatch(text) && (Story.IsMatch(text) || Label.IsMatch(text) ||
                (text.Length >= 10 || text.EndsWith("、", StringComparison.Ordinal)) && Kana.IsMatch(text)));
            return text.Contains("「") && text.EndsWith("」", StringComparison.Ordinal) ||
                text.Contains("『") && text.EndsWith("』", StringComparison.Ordinal);
        }

        private static string Plain(string text, List<GameSyntax.Part> parts)
        {
            if (parts == null) parts = GameSyntax.Scan(text);
            if (parts.Exists(p => p.Type == GameSyntax.Kind.Broken)) return "";
            return GameSyntax.Visible(text, parts);
        }

        // A note must match a real span of the current source. A NUL gap can never occur in
        // an anchor, including a multi-word name, and hidden speaker IDs are excluded.
        internal static string VisibleScene(string text, List<GameSyntax.Part> parts)
        {
            var lines = Project(text, parts, out var first, out _, smart: true, notes: true);
            return first >= lines.Length ? "" : string.Join("\n", lines, first, lines.Length - first);
        }

        // A newline inside a code fence or a nested call belongs to that token.
        // Only real display breaks can separate turns or close a scene.
        private static string[] Project(string text, List<GameSyntax.Part> parts, out int first,
            out Dictionary<int,string> speakers, bool smart, bool notes = false)
        {
            var lines = new List<string>();
            speakers = new Dictionary<int,string>();
            first = 0;
            int from = 0, start = 0, dividerSymbols = 0;
            var plain = new StringBuilder();
            for (int i = 0; i <= parts.Count; ++i)
            {
                var part = i == parts.Count ? null : parts[i];
                int end = part == null ? text.Length : part.Index;
                plain.Append(text, from, end - from);
                if (part != null && part.Type != GameSyntax.Kind.Break)
                {
                    if (part.Type == GameSyntax.Kind.Broken) return new string[0];
                    // Decorative symbols are normally opaque. Count only standalone tokens,
                    // never symbols embedded in a script, tag attribute or speaker identifier.
                    if (part.Value.Length == 1 && "◆◇■□※".IndexOf(part.Value[0]) >= 0) ++dividerSymbols;
                    if (!notes && Speaker.IsMatch(part.Value) && plain.ToString().Trim().Length == 0 && !speakers.ContainsKey(lines.Count))
                    {
                        int startName = part.Value.IndexOf('<') + 1;
                        speakers[lines.Count] = part.Value.Substring(startName, part.Value.Length - startName - 1);
                    }
                    plain.Append(notes ? '\0' : ' ');
                }
                else
                {
                    string line = plain.ToString();
                    string visible = line.Trim(), raw = text.Substring(start, end - start).Trim();
                    lines.Add(visible);
                    if (notes) visible = visible.Replace('\0', ' ').Trim();
                    // A single trailing newline leaves a virtual empty row, not a new scene.
                    bool blank = smart && raw.Length == 0 && (!notes || part != null);
                    if (blank || Scene.IsMatch(visible) || Divider.IsMatch(raw) || Divider.IsMatch(visible) ||
                        dividerSymbols >= 3 && visible.Length == 0 ||
                        line.IndexOf('\f') >= 0) first = lines.Count;
                    dividerSymbols = 0;
                    plain.Length = 0;
                    if (part != null) start = part.End;
                }
                if (part != null) from = part.End;
            }
            return lines.ToArray();
        }

        internal Turn Begin(string source, DateTime now, List<GameSyntax.Part> parts = null, bool observeOnly = false)
        {
            var turn = new Turn();
            if (_size == 0) return turn;
            if (parts == null) parts = GameSyntax.Scan(source);
            var lines = Project(source, parts, out var first, out var speakers, _smart);
            bool boundary = first > 0 || source.Trim().Length == 0;
            if (boundary || (now - _last).TotalSeconds > _timeout)
            {
                _entries.Clear();
                ++_scene;
            }
            if (observeOnly) return turn;
            if (!_smart)
            {
                // Legacy quote mode stores a complete text box as one turn.
                if (boundary) return turn;
                lines = new[] { Plain(source, parts) };
            }
            bool relevant = false;
            for (int i = 0; i < lines.Length; ++i)
            {
                var line = lines[i].Trim();
                lines[i] = i >= first && Relevant(line, speakers.ContainsKey(i)) ? line : null;
                if (lines[i] != null) relevant = true;
            }
            if (!relevant) return turn;
            _last = now;
            turn.Scene = _scene;
            turn.Id = _next;
            _next += lines.Length;
            turn.Sources = lines;
            if (_smart) turn.Shape = parts;
            if (_linked)
            {
                turn.Tags = new HashSet<string>[lines.Length];
                var current = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i] == null) continue;
                    speakers.TryGetValue(i, out string box);
                    turn.Tags[i] = Links(lines[i], box);
                    current.UnionWith(turn.Tags[i]);
                }
                SelectRelated(turn, current);
                return turn;
            }
            int remaining = _budget;
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                var pair = _entries[i].Text;
                if (Array.IndexOf(lines, pair.Key) >= 0) continue;
                remaining -= pair.Key.Length + pair.Value.Length;
                if (remaining < 0) break;
                turn.Previous.Add(pair);
            }
            turn.Previous.Reverse();
            return turn;
        }

        // A delayed reply must not overtake a newer line or revisit a scene that has closed.
        internal void Complete(Turn turn, string output, List<GameSyntax.Part> parts = null)
        {
            if (turn.Sources == null || turn.Scene != _scene) return;
            string[] lines;
            if (_smart)
            {
                if (parts == null) parts = GameSyntax.Scan(output, turn.Shape);
                if (parts.Count != turn.Shape.Count) return;
                for (int i = 0; i < parts.Count; ++i)
                    if (parts[i].Value != turn.Shape[i].Value &&
                        (parts[i].Type != GameSyntax.Kind.Break || turn.Shape[i].Type != GameSyntax.Kind.Break)) return;
                lines = Project(output, parts, out _, out _, _smart);
            }
            else lines = new[] { Plain(output, parts) };
            if (lines.Length != turn.Sources.Length) return;
            for (int i = 0; i < lines.Length; ++i)
            {
                if (turn.Sources[i] == null) continue;
                // Removing a call before a case particle can leave a misleading fragment.
                if (_smart && turn.Shape.Count > 0 && MissingArgument.IsMatch(turn.Sources[i])) continue;
                string target = lines[i].Trim();
                if (_linked && !MatchesLockedNames(turn.Sources[i], target)) continue;
                Remember(turn.Id + i, turn.Sources[i], target, _linked ? turn.Tags[i] : null);
            }
        }

        // Speaker box values never become message text. They only select a prior visible pair.
        private HashSet<string> Links(string line, string box)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(box))
            {
                var label = Named.Match(line);
                if (label.Success) box = label.Groups[1].Value + label.Groups[2].Value;
            }
            if (!string.IsNullOrEmpty(box))
            {
                try { result.Add("s:" + box.Trim().Normalize(NormalizationForm.FormKC)); }
                catch (ArgumentException) { /* Never match malformed game input. */ }
            }
            if (_glossary != null && !_glossary.Empty)
                foreach (var hit in _glossary.VisibleMatches(line)) result.Add("t:" + hit.Value.Key);
            return result;
        }

        private bool MatchesLockedNames(string source, string target)
        {
            if (_glossary == null || _glossary.Empty) return true;
            int cursor = 0;
            foreach (var hit in _glossary.VisibleMatches(source))
            {
                if (!hit.Value.Locked) continue;
                int index = target.IndexOf(hit.Value.Target, cursor, StringComparison.Ordinal);
                if (index < 0) return false;
                cursor = index + hit.Value.Target.Length;
            }
            return true;
        }

        private void SelectRelated(Turn turn, HashSet<string> current)
        {
            int reserve = current.Count == 0 || _size < 2 ? 0 : Math.Min(2, Math.Max(1, _size / 3));
            int budget = _budget;
            var chosen = new List<int>();
            var scores = new int[_entries.Count];
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                var entry = _entries[i];
                if (Array.IndexOf(turn.Sources, entry.Text.Key) >= 0) continue;
                int cost = entry.Text.Key.Length + entry.Text.Value.Length;
                if (cost > budget) continue;
                if (chosen.Count < _size - reserve)
                {
                    chosen.Add(i);
                    budget -= cost;
                }
                else
                {
                    scores[i] = 1;
                    foreach (string tag in entry.Tags)
                        if (current.Contains(tag)) scores[i] += tag.StartsWith("s:", StringComparison.Ordinal) ? 3 : 1;
                }
            }
            // Ties prefer the closest line. A cheap turn can still fit after a longer candidate.
            while (chosen.Count < _size)
            {
                int best = -1, score = 0;
                for (int i = scores.Length - 1; i >= 0; --i)
                {
                    var pair = _entries[i].Text;
                    if (scores[i] <= score || pair.Key.Length + pair.Value.Length > budget) continue;
                    best = i;
                    score = scores[i];
                }
                if (best < 0) break;
                chosen.Add(best);
                scores[best] = 0;
                budget -= _entries[best].Text.Key.Length + _entries[best].Text.Value.Length;
            }
            chosen.Sort();
            foreach (int i in chosen) turn.Previous.Add(_entries[i].Text);
        }

        private void Remember(long id, string source, string translation, HashSet<string> tags)
        {
            if (translation.Length == 0 || translation == source || translation.Length + source.Length > _budget) return;
            int duplicate = _entries.FindIndex(e => e.Text.Key == source);
            if (duplicate >= 0)
            {
                if (_entries[duplicate].Id >= id) return;
                _entries.RemoveAt(duplicate);
            }
            int index = _entries.FindIndex(e => e.Id > id);
            _entries.Insert(index < 0 ? _entries.Count : index,
                new Entry { Id = id, Text = new Pair(source, translation), Tags = tags });
            if (_entries.Count > (_linked ? Math.Max(_size, 96) : _size)) _entries.RemoveAt(0);
        }
    }
}
