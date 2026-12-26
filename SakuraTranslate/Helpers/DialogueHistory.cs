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
            @"^(?:[#@\[](?:scene|map|event|chapter)\b|(?:第[0-9０-９一二三四五六七八九十百]+[章幕話節]|序章|終章|プロローグ|エピローグ)(?:$|[\s:：・])|[-=─━—*＊◆◇■□※]{3,}$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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
            internal string Source;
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

        private static string Plain(string text)
        {
            var parts = GameSyntax.Scan(text);
            if (parts.Exists(p => p.Type == GameSyntax.Kind.Broken)) return "";
            return GameSyntax.Visible(text, parts).Trim();
        }

        internal Turn Begin(string source, DateTime now)
        {
            var turn = new Turn();
            if (_size == 0) return turn;
            string clean = Plain(source);
            bool boundary = source.Trim().Length == 0 || source.IndexOf('\f') >= 0 ||
                Scene.IsMatch(source.Trim()) || Scene.IsMatch(clean);
            if (boundary || (now - _last).TotalSeconds > _timeout)
            {
                _entries.Clear();
                ++_scene;
            }
            if (boundary || !Relevant(clean)) return turn;
            _last = now;
            turn.Scene = _scene;
            turn.Id = ++_next;
            turn.Source = clean;
            int remaining = _budget;
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                var pair = _entries[i].Text;
                if (pair.Key == clean) continue;
                remaining -= pair.Key.Length + pair.Value.Length;
                if (remaining < 0) break;
                turn.Previous.Add(pair);
            }
            turn.Previous.Reverse();
            return turn;
        }

        // A delayed reply must not overtake a newer line or revisit a scene that has closed.
        internal void Complete(Turn turn, string output)
        {
            if (turn.Source == null || turn.Scene != _scene) return;
            string clean = Plain(output);
            if (clean.Length == 0 || clean == turn.Source || clean.Length + turn.Source.Length > _budget) return;
            int duplicate = _entries.FindIndex(e => e.Text.Key == turn.Source);
            if (duplicate >= 0)
            {
                if (_entries[duplicate].Id >= turn.Id) return;
                _entries.RemoveAt(duplicate);
            }
            int index = _entries.FindIndex(e => e.Id > turn.Id);
            _entries.Insert(index < 0 ? _entries.Count : index,
                new Entry { Id = turn.Id, Text = new Pair(turn.Source, clean) });
            if (_entries.Count > _size) _entries.RemoveAt(0);
        }
    }
}
