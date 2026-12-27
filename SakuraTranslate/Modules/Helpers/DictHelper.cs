using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SakuraTranslate.Helpers
{
    internal sealed class TermIndex
    {
        internal sealed class Term
        {
            internal readonly string Key, Target, Note;
            internal readonly bool Locked;
            internal Term(string key, string target, string note, bool locked)
            {
                Key = key;
                Target = target;
                Note = note;
                Locked = locked;
            }
            internal string Hint => Key + "->" + Target + (Note.Length == 0 ? "" : " #" + Note);
        }

        internal sealed class Hit
        {
            internal readonly int Start, End;
            internal readonly Term Value;
            internal Hit(int start, int end, Term term) { Start = start; End = end; Value = term; }
        }

        // Keep original spellings in each leaf. Ambiguous width variants require an exact match.
        private sealed class Node
        {
            internal readonly Dictionary<string, Node> Next = new Dictionary<string, Node>(StringComparer.Ordinal);
            internal Dictionary<string, Term> Forms;
            internal Term Unique;
        }

        private struct Unit
        {
            internal int Start, End;
            internal string Key;
            internal bool Word => Key.Length == 1 && GameSyntax.Word(Key[0]);
        }

        private readonly Node _root = new Node();
        private static readonly Regex Unsafe = new Regex(@"[\0\r\n]|</?think>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly List<string> _full = new List<string>();
        internal bool Empty => _root.Next.Count == 0;
        internal string Full => string.Join("\n", _full.ToArray());

        // Normalize lookup units only. Never change an original file key or script.
        private static List<Unit> Pieces(string s, int start, int end)
        {
            var result = new List<Unit>(end - start);
            for (int i = start; i < end;)
            {
                int a = i;
                char c = s[i++];
                bool width = c >= '\uff01' && c <= '\uff9f';
                if (i < end && ((c >= '\uff66' && c <= '\uff9d' && (s[i] == '\uff9e' || s[i] == '\uff9f')) ||
                    s[i] == '\u3099' || s[i] == '\u309a' || (char.IsHighSurrogate(c) && char.IsLowSurrogate(s[i])))) ++i;
                string raw = s.Substring(a, i - a), key = raw;
                if (width || raw.Length > 1)
                {
                    try { key = raw.Normalize(NormalizationForm.FormKC); }
                    catch (ArgumentException) { /* Malformed host UTF-16. Keep exact spelling. */ }
                }
                result.Add(new Unit { Start = a, End = i, Key = key });
            }
            return result;
        }

        internal void Add(string key, string target, string note, bool locked)
        {
            if (key.Trim().Length == 0 || target.Trim().Length == 0 || Unsafe.IsMatch(key) ||
                Unsafe.IsMatch(target) || Unsafe.IsMatch(note) ||
                locked && (GameSyntax.Scan(key).Count > 0 || GameSyntax.Scan(target).Count > 0))
                throw new FormatException("Invalid glossary field or control inside a locked name.");
            var node = _root;
            foreach (var part in Pieces(key, 0, key.Length))
            {
                Node child;
                if (!node.Next.TryGetValue(part.Key, out child)) node.Next.Add(part.Key, child = new Node());
                node = child;
            }
            if (node.Forms == null) node.Forms = new Dictionary<string, Term>(StringComparer.Ordinal);
            var term = new Term(key, target, note, locked);
            node.Forms.Add(key, term);
            node.Unique = node.Forms.Count == 1 ? term : null;
            if (!locked) _full.Add(term.Hint);
        }

        private void Find(string s, int start, int end, List<Hit> result)
        {
            if (end <= start) return;
            var units = Pieces(s, start, end);
            for (int i = 0; i < units.Count;)
            {
                if (i > 0 && units[i - 1].Word && units[i].Word) { ++i; continue; }
                var node = _root;
                int next = i + 1;
                Hit best = null;
                for (int j = i; j < units.Count; ++j)
                {
                    if (!node.Next.TryGetValue(units[j].Key, out node)) break;
                    if (node.Forms == null || (j + 1 < units.Count && units[j].Word && units[j + 1].Word)) continue;
                    Term term = node.Unique;
                    if (term == null && !node.Forms.TryGetValue(s.Substring(units[i].Start, units[j].End - units[i].Start), out term))
                        continue;
                    best = new Hit(units[i].Start, units[j].End, term);
                    next = j + 1;
                }
                if (best != null) result.Add(best);
                i = next;
            }
        }

        internal List<Hit> VisibleMatches(string source)
        {
            var result = new List<Hit>();
            if (!Empty) Find(source, 0, source.Length, result);
            return result;
        }

        internal List<Hit> Matches(string source, List<GameSyntax.Part> parts)
        {
            var result = new List<Hit>();
            if (Empty) return result;
            int start = 0;
            foreach (var part in parts)
            {
                Find(source, start, part.Index, result);
                start = part.End;
            }
            Find(source, start, source.Length, result);
            return result;
        }
    }
}
