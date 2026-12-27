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
        private readonly bool _smart;
        private readonly List<Entry> _entries = new List<Entry>();
        private long _next, _scene;
        private DateTime _last;

        internal sealed class Turn
        {
            internal long Scene, Id;
            internal string[] Sources;
            internal List<GameSyntax.Part> Shape;
            internal readonly List<Pair> Previous = new List<Pair>();
        }
        private sealed class Entry
        {
            internal long Id;
            internal Pair Text;
        }

        internal DialogueHistory(int size, int chars, int seconds, bool smart)
        {
            _size = size;
            _budget = chars;
            _timeout = seconds;
            _smart = smart;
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

        // A newline inside a code fence or a nested call belongs to that token.
        // Only real display breaks can separate turns or close a scene.
        private string[] Project(string text, List<GameSyntax.Part> parts, out int first, out HashSet<int> speakers)
        {
            var lines = new List<string>();
            speakers = new HashSet<int>();
            first = 0;
            int from = 0, start = 0;
            var plain = new StringBuilder();
            for (int i = 0; i <= parts.Count; ++i)
            {
                var part = i == parts.Count ? null : parts[i];
                int end = part == null ? text.Length : part.Index;
                plain.Append(text, from, end - from);
                if (part != null && part.Type != GameSyntax.Kind.Break)
                {
                    if (part.Type == GameSyntax.Kind.Broken) return new string[0];
                    if (Speaker.IsMatch(part.Value) && plain.ToString().Trim().Length == 0) speakers.Add(lines.Count);
                    plain.Append(' ');
                }
                else
                {
                    string visible = plain.ToString().Trim(), raw = text.Substring(start, end - start).Trim();
                    lines.Add(visible);
                    if (_smart && raw.Length == 0 || Scene.IsMatch(visible) || Divider.IsMatch(raw) ||
                        plain.ToString().IndexOf('\f') >= 0) first = lines.Count;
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
            var lines = Project(source, parts, out var first, out var speakers);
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
                lines[i] = i >= first && Relevant(line, speakers.Contains(i)) ? line : null;
                if (lines[i] != null) relevant = true;
            }
            if (!relevant) return turn;
            _last = now;
            turn.Scene = _scene;
            turn.Id = _next;
            _next += lines.Length;
            turn.Sources = lines;
            if (_smart) turn.Shape = parts;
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
                lines = Project(output, parts, out _, out _);
            }
            else lines = new[] { Plain(output, parts) };
            if (lines.Length != turn.Sources.Length) return;
            for (int i = 0; i < lines.Length; ++i)
            {
                if (turn.Sources[i] == null) continue;
                // Removing a call before a case particle can leave a misleading fragment.
                if (_smart && turn.Shape.Count > 0 && MissingArgument.IsMatch(turn.Sources[i])) continue;
                Remember(turn.Id + i, turn.Sources[i], lines[i].Trim());
            }
        }

        private void Remember(long id, string source, string translation)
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
                new Entry { Id = id, Text = new Pair(source, translation) });
            if (_entries.Count > _size) _entries.RemoveAt(0);
        }
    }
}
