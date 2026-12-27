using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SakuraTranslate.Helpers
{
    // A plan belongs to one coroutine. Retries reuse the same source, terms and dialogue snapshot.
    internal sealed class GameText
    {
        private static readonly Regex Marker = new Regex(@"⟦S[0-9]+⟧");
        private static readonly Regex Variable = new Regex(@"^[\\\x1b¥￥][Vv]\[");
        private static readonly Regex Prose = new Regex(@"[\p{L}\p{N}]");
        private readonly string _source, _terms;
        internal readonly List<GameSyntax.Part> Parts;
        internal List<GameSyntax.Part> RestoredParts { get; private set; }
        private readonly List<TermIndex.Hit> _locks = new List<TermIndex.Hit>();
        private readonly Dictionary<string, string> _mapped = new Dictionary<string, string>();
        private List<GameSyntax.Part> _expected;
        private List<KeyValuePair<string, string>> _separators;
        internal bool Protected { get; private set; }
        internal string Request { get; private set; }
        internal string Hints { get; private set; }
        internal bool RuleMismatch { get; private set; }
        private readonly bool _checkRules;
        internal bool GuardedRules { get; private set; }
        internal bool Broken => Protected && Parts.Exists(p => p.Type == GameSyntax.Kind.Broken);
        internal bool Local => Protected && _expected.Count != 0 &&
            !Prose.IsMatch(GameSyntax.Visible(Request, _expected));

        internal GameText(string source, bool protect, TermIndex dict, string full)
        {
            _source = source;
            if (!protect && dict.Empty)
            {
                Request = source;
                Hints = "";
                return;
            }
            Parts = GameSyntax.Scan(source);
            _terms = full ?? "";
            if (!dict.Empty)
            {
                var hints = new List<string>();
                var seen = new HashSet<string>();
                foreach (var match in dict.Matches(source, Parts))
                {
                    if (match.Value.Locked) _locks.Add(match);
                    else if (full == null && seen.Add(match.Value.Key)) hints.Add(match.Value.Hint);
                }
                if (full == null) _terms = string.Join("\n", hints.ToArray());
            }
            _checkRules = protect;
            if (protect) GameSemantics.AddNames(source, Parts, _locks);
            Protected = protect || _locks.Count != 0;
            Prepare(false);
        }

        // Hide code, names and any translatable text in markup on the first request.
        // Simple markup such as <color=#fff> stays visible until a formatting retry.
        internal void Prepare(bool retry)
        {
            if (retry && RuleMismatch && !GuardedRules)
            {
                GuardedRules = true;
                GameSemantics.AddRules(_source, Parts, _locks);
            }
            Hints = GuardedRules ? (_terms.Length == 0 ? "" : _terms + "\n") + GameSemantics.RetryHint : _terms;
            Request = _source;
            _expected = Parts;
            RestoredParts = null;
            _mapped.Clear();
            _separators = null;
            string address = null;
            if (!Protected || Broken || (Parts.Count == 0 && _locks.Count == 0)) return;
            var reserved = new HashSet<string>();
            foreach (Match m in Marker.Matches(_source)) reserved.Add(m.Value);
            var body = new StringBuilder();
            var hints = new StringBuilder(Hints);
            int p = 0, t = 0, start = 0, id = 0;
            while (p < Parts.Count || t < _locks.Count)
            {
                bool name = t < _locks.Count && (p == Parts.Count || _locks[t].Start < Parts[p].Index);
                int from, end;
                string value, note = "";
                if (name)
                {
                    var hit = _locks[t++];
                    from = hit.Start;
                    end = hit.End;
                    value = hit.Value.Target;
                    note = hit.Value.Note == "数值条件" ? " #数值条件 " + value + "，直接保留这个标记" :
                        " #专名 " + value + (hit.Value.Note.Length > 0 ? " " + hit.Value.Note : "");
                }
                else
                {
                    var part = Parts[p++];
                    if (part.Type == GameSyntax.Kind.Break) continue;
                    if (!retry && part.Type == GameSyntax.Kind.Control && !GameSyntax.Japanese.IsMatch(part.Value)) continue;
                    from = part.Index;
                    end = part.End;
                    value = part.Value;
                    if (Variable.IsMatch(value)) note = " #游戏变量，必须保留";
                }
                string key;
                do { key = "⟦S" + (id++).ToString(CultureInfo.InvariantCulture) + "⟧"; } while (reserved.Contains(key));
                _mapped.Add(key, value);
                if (address != null)
                {
                    if (_separators == null) _separators = new List<KeyValuePair<string, string>>();
                    _separators.Add(new KeyValuePair<string, string>(address, key));
                    address = null;
                }
                if (name && p < Parts.Count && Parts[p].Index == end + 1 &&
                    _source[end] == '、' && Variable.IsMatch(Parts[p].Value)) address = key;
                body.Append(_source, start, from - start).Append(key);
                if (hints.Length != 0) hints.Append('\n');
                hints.Append(key).Append("->").Append(key).Append(note);
                start = end;
            }
            if (_mapped.Count == 0) return;
            Request = body.Append(_source, start, _source.Length - start).ToString();
            _expected = GameSyntax.Scan(Request);
            Hints = hints.ToString();
        }

        private bool SameShape(string original, List<GameSyntax.Part> expected, ref string output)
        {
            var actual = GameSyntax.Scan(output, expected);
            if (actual.Count != expected.Count) return false;
            int start = 0;
            StringBuilder corrected = null;
            for (int i = 0; i < actual.Count; ++i)
            {
                var part = actual[i];
                if (part.Type == GameSyntax.Kind.Broken) return false;
                if (part.Value == expected[i].Value) continue;
                if (part.Type != GameSyntax.Kind.Break || expected[i].Type != GameSyntax.Kind.Break) return false;
                if (corrected == null) corrected = new StringBuilder();
                corrected.Append(output, start, part.Index - start).Append(expected[i].Value);
                start = part.End;
            }
            if (corrected != null) output = corrected.Append(output, start, output.Length - start).ToString();
            if (GameSyntax.LineBreak.IsMatch(original))
            {
                var before = GameSyntax.LineBreak.Split(original);
                var after = GameSyntax.LineBreak.Split(output);
                if (before.Length != after.Length) return false;
                for (int i = 0; i < before.Length; ++i)
                    if ((before[i].Trim().Length == 0) != (after[i].Trim().Length == 0)) return false;
            }
            // Reuse token positions in history. Corrected CR/LF sequences may shift the offsets.
            RestoredParts = corrected == null ? actual : GameSyntax.Scan(output, expected);
            return true;
        }

        internal bool TryRestore(ref string output, out string masked)
        {
            RuleMismatch = false;
            masked = output;
            if (!Protected) return true;
            output = TranslationHelper.RestoreQuotes(Request, output);
            if (Broken || !SameShape(Request, _expected, ref output)) return false;
            if (_checkRules && !GameSemantics.SameRules(Request, _expected, output, RestoredParts))
            {
                RuleMismatch = true;
                return false;
            }
            // Restore only a dropped separator between two verified, adjacent IDs.
            // Existing punctuation and translated conjunctions take precedence.
            if (_separators != null)
                foreach (var pair in _separators)
                    output = output.Replace(pair.Key + pair.Value, pair.Key + "，" + pair.Value);
            masked = output;
            if (_mapped.Count == 0) return true;
            int count = 0;
            output = Marker.Replace(output, m =>
            {
                string restored;
                if (!_mapped.TryGetValue(m.Value, out restored)) return m.Value;
                ++count;
                return restored;
            });
            if (count != _mapped.Count || !SameShape(_source, Parts, ref output)) return false;
            if (GuardedRules && !GameSemantics.SameRules(_source, Parts, output, RestoredParts))
            {
                RuleMismatch = true;
                return false;
            }
            return true;
        }

        // Do not convert script identifiers, sprite names, format arguments or manually locked names.
        internal string Traditional(string masked)
        {
            var text = new StringBuilder();
            int start = 0;
            foreach (var part in GameSyntax.Scan(masked))
            {
                if (part.Index > start) text.Append(TranslationHelper.ToTraditional(masked.Substring(start, part.Index - start)));
                string restored;
                text.Append(_mapped.TryGetValue(part.Value, out restored) ? restored : part.Value);
                start = part.End;
            }
            if (start < masked.Length) text.Append(TranslationHelper.ToTraditional(masked.Substring(start)));
            return text.ToString();
        }
    }
}
