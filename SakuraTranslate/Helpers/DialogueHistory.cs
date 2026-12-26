using System;
using System.Collections.Generic;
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
        private readonly int _size, _budget, _timeout;
        private readonly bool _smart;
        private readonly List<Entry> _entries = new List<Entry>();
        private long _next, _scene;
        private DateTime _last;

        internal sealed class Turn
        {
            internal long Scene, Id;
            internal string[] Sources;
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

        private bool Relevant(string text)
        {
            if (_smart) return GameSyntax.Japanese.IsMatch(text) &&
                (Story.IsMatch(text) || text.Length >= 10 && Kana.IsMatch(text));
            return text.Contains("「") && text.EndsWith("」", StringComparison.Ordinal) ||
                text.Contains("『") && text.EndsWith("』", StringComparison.Ordinal);
        }

        private static string Plain(string text, List<GameSyntax.Part> parts)
        {
            if (parts == null) parts = GameSyntax.Scan(text);
            if (parts.Exists(p => p.Type == GameSyntax.Kind.Broken)) return "";
            return GameSyntax.Visible(text, parts);
        }

        internal Turn Begin(string source, DateTime now, List<GameSyntax.Part> parts = null)
        {
            var turn = new Turn();
            if (_size == 0) return turn;
            string clean = Plain(source, parts);
            var lines = GameSyntax.LineBreak.Split(clean);
            var raw = clean == source ? lines : GameSyntax.LineBreak.Split(source);
            int first = 0;
            for (int i = 0; i < lines.Length; ++i)
            {
                // Recognize chapter headings through rich text. Decorative dividers are hidden in clean.
                if (Scene.IsMatch(lines[i].Trim()) || Divider.IsMatch(raw[i].Trim()) ||
                    lines[i].IndexOf('\f') >= 0) first = i + 1;
            }
            bool boundary = first > 0 || source.Trim().Length == 0;
            if (boundary || (now - _last).TotalSeconds > _timeout)
            {
                _entries.Clear();
                ++_scene;
            }
            if (!_smart)
            {
                // Legacy quote mode stores a complete text box as one turn.
                if (boundary) return turn;
                lines = new[] { clean };
            }
            bool relevant = false;
            for (int i = 0; i < lines.Length; ++i)
            {
                var line = lines[i].Trim();
                lines[i] = i >= first && Relevant(line) ? line : null;
                if (lines[i] != null) relevant = true;
            }
            if (!relevant) return turn;
            _last = now;
            turn.Scene = _scene;
            turn.Id = _next;
            _next += lines.Length;
            turn.Sources = lines;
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
            string clean = Plain(output, parts);
            var lines = _smart ? GameSyntax.LineBreak.Split(clean) : new[] { clean };
            if (lines.Length != turn.Sources.Length) return;
            for (int i = 0; i < lines.Length; ++i)
                if (turn.Sources[i] != null) Remember(turn.Id + i, turn.Sources[i], lines[i].Trim());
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
