using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SakuraTranslate.Helpers
{
    // Work only on display text. Never fold the width of game tokens or source keys.
    internal static class GameSemantics
    {
        private static readonly Regex Label = new Regex(@"日本語|にほんご|日本语|简体中文|簡體中文|繁体中文|繁體中文|中文[（(][简簡繁][体體][）)]|中文[（(][簡简繁][）)]|中国語[（(][簡繁]体字?[）)]|英語|英语|English|Japanese|한국어|韓国語|Français|Español|Deutsch|Italiano|Português|Русский|中文");
        private static readonly Regex Alias = new Regex(
            @"[（(][ \t　]*([A-Za-zＡ-Ｚａ-ｚ][A-Za-zＡ-Ｚａ-ｚ0-9０-９.'’＆&＋+·_-]{0,31}" +
            @"(?:[ 　][A-Za-zＡ-Ｚａ-ｚ0-9０-９.'’＆&＋+·_-]{1,24}){0,3})[ \t　]*[）)]");

        internal static void AddNames(string source, List<GameSyntax.Part> parts, List<TermIndex.Hit> locks)
        {
            var names = new List<Match>();
            foreach (Match m in Alias.Matches(source)) names.Add(m);
            if (Label.IsMatch(source))
            {
                var rows = GameSyntax.LineBreak.Split(GameSyntax.Visible(source, parts));
                int row = 0, start = 0;
                foreach (Match m in Label.Matches(source))
                {
                    foreach (Match br in GameSyntax.LineBreak.Matches(source.Substring(start, m.Index - start))) ++row;
                    start = m.Index + m.Length;
                    if (m.Value == rows[row].Trim()) names.Add(m);
                }
            }
            AddLocks(names, parts, locks, false);
        }

        // A semantic retry hides common literal conditions, keeping script arguments untouched.
        private static readonly Regex Guard = new Regex(
            @"(?<![0-9０-９.,，．])([+＋−－-]?[0-9０-９]+(?:[.．][0-9０-９]+)?[ \t]*[点分次秒人％%]?)(以上|以下|未満)" +
            @"|(?<![0-9０-９.,，．])[0-9０-９]+(?:[.．][0-9０-９]+)?(?:[ \t]*[:：~～〜][ \t]*[0-9０-９]+(?:[.．][0-9０-９]+)?[％%]?|[％%])");

        internal static void AddRules(string source, List<GameSyntax.Part> parts, List<TermIndex.Hit> locks)
        {
            var matches = new List<Match>();
            foreach (Match m in Guard.Matches(source)) matches.Add(m);
            AddLocks(matches, parts, locks, true);
        }

        private static void AddLocks(List<Match> names, List<GameSyntax.Part> parts,
            List<TermIndex.Hit> locks, bool numeric)
        {
            if (names.Count == 0) return;
            names.Sort((a, b) => a.Index.CompareTo(b.Index));
            int p = 0, t = 0, last = 0, count = locks.Count;
            foreach (var m in names)
            {
                int start = m.Index, end = start + m.Length;
                while (p < parts.Count && parts[p].End <= start) ++p;
                while (t < count && locks[t].End <= start) ++t;
                // Never mask inside a game token or override an explicit user mapping.
                if (start < last || (p < parts.Count && parts[p].Index < end) ||
                    (t < count && locks[t].Start < end)) continue;
                // Keep a locked display name and its adjacent alias in one placeholder.
                // Some models drop the game variable following a run of opaque IDs.
                if (!numeric && m.Groups.Count > 1 && t > 0 && locks[t - 1].End == start)
                {
                    var prior = locks[t - 1];
                    locks[t - 1] = new TermIndex.Hit(prior.Start, end, new TermIndex.Term(
                        prior.Value.Key + m.Value, prior.Value.Target + m.Value, prior.Value.Note, true));
                    last = end;
                    continue;
                }
                string target = m.Value;
                if (numeric && m.Groups[2].Success)
                    target = m.Groups[2].Value == "未満" ? "不足" + m.Groups[1].Value :
                        m.Groups[1].Value + "及" + m.Groups[2].Value;
                locks.Add(new TermIndex.Hit(start, end,
                    new TermIndex.Term(m.Value, target, numeric ? "数值条件" : "", true)));
                last = end;
            }
            locks.Sort((a, b) => a.Start.CompareTo(b.Start));
        }

        internal const string RetryHint = "以上->至少 #包含边界，以下含等号，未満不含等号，请保留数字、比例、区间、正负号和百分比";
        private static readonly Regex Digit = new Regex("[0-9０-９]");
        private static readonly Regex Qty = new Regex(@"(?:[0-9]{1,3}(?:,[0-9]{3})+(?![0-9])|[0-9]+)(?:\.[0-9]+)?(?:[ \t]*%)?");
        private const string Unit = @"(?:ターン|レベル|ポイント|時間|小时|小時|秒钟|秒鐘|分钟|分鐘|回合|[点點分枚張张回次人名位把個个件本匹日天秒時时岁歳歲円元级級层層階倍体體颗顆种種万萬年月台只隻连連]|[Ll][Vv]\.?|[HhMm][Pp])?";
        // Captures have the same order before and after the operand.
        private static readonly string[] Operators = { "ge", "le", "lt", "gt", "eq", "ne" };
        private static readonly Regex Before = new Regex("(?:" +
            "(大[于於]等[于於]|(?:大[于於]|高[于於]|超[过過])或等[于於]|(?:等[于於]|[达達]到)或(?:超[过過]|大[于於]|高[于於])|不[小低少][于於]|(?:至少|最少)(?:需要?|要)?(?:持有|[拥擁]?有|收集|[获獲]得|[击擊][败敗]|[达達]到)?|[达達]到?|[满滿]|>=|[≥≧])|" +
            "(小[于於]等[于於]|(?:小[于於]|低[于於]|少[于於])或等[于於]|等[于於]或(?:小[于於]|低[于於]|少[于於])|不[大高多][于於]|不超[出过過]|(?:至多|最多)(?:能|只?可(?:以)?)?(?:持有|[拥擁]?有|收集|[获獲]得|[携攜][带帶]|使用)?|<=|[≤≦])|" +
            "(未[达達]到?|[未不][满滿満]|不到|不足|[少低小][于於]|<)|" +
            "([高大多][于於]|超[过過]|>)|" +
            "(ちょうど|丁度|ぴったり|(?:恰好|刚好|剛好|正好|恰巧)(?:[为為是])?|等[于於]|==)|" +
            "(不等[于於]|!=|≠)" + ")$");
        private static readonly Regex After = new Regex("^" + Unit + " *(?:" +
            "((?:或|及|か|和)?以上|起步|を下回ら(?:ない|ず))|" +
            "((?:或|及|か|和)?(?:以下|以內|以内)|を超え(?:ない|ず|ません))|" +
            "(未[満满滿]|を下回|に満たな)|" +
            "(を[超越]え|を上回|超(?!过|過))|" +
            "(ちょうど|丁度|ぴったり)|" +
            "(ではない|でない)" + ")");
        private static readonly Regex Join = new Regex("^" + Unit + " *((?:~|〜|至|到|から|[-–—]|:|比))$");
        private static readonly Regex Clean = new Regex(@"[, \t]");
        private static string Relation(Match m)
        {
            if (m.Success)
                for (int i = 0; i < Operators.Length; ++i)
                    if (m.Groups[i + 1].Success) return Operators[i];
            return null;
        }

        private static string Narrow(string text)
        {
            var buffer = new StringBuilder(text.Length);
            foreach (char c in text)
                buffer.Append("０１２３４５６７８９，．％－＋：～＜＞＝".IndexOf(c) >= 0 ?
                    (char)(c - 0xfee0) : c == '−' ? '-' : c == '　' ? ' ' : c);
            return buffer.ToString();
        }

        private sealed class Facts
        {
            internal readonly List<string> Rules = new List<string>();
            internal readonly List<string> Values = new List<string>();
            internal readonly List<string> Sensitive = new List<string>();

            private static bool Equal(List<string> a, List<string> b)
            {
                if (a.Count != b.Count) return false;
                if (a.Count > 1)
                {
                    a.Sort(StringComparer.Ordinal);
                    b.Sort(StringComparer.Ordinal);
                }
                for (int i = 0; i < a.Count; ++i)
                    if (a[i] != b[i]) return false;
                return true;
            }

            // A number in ordinary dialogue may be spelled out. A bound, percentage,
            // sign, range or ratio must still be present on the same line.
            internal bool Accepts(Facts other) =>
                (Rules.Count == 0 || Equal(Rules, other.Rules)) &&
                (Sensitive.Count == 0 || Equal(Sensitive, other.Sensitive)) &&
                (Values.Count != other.Values.Count || Equal(Values, other.Values));
        }

        private static Facts Constraints(string line)
        {
            string text = Narrow(line).Replace('\t', ' '), prev = "";
            int end = 0;
            var facts = new Facts();
            foreach (Match m in Qty.Matches(text))
            {
                int i = m.Index, from = Math.Max(end, i - 24);
                string gap = text.Substring(from, i - from).Trim();
                var link = prev.Length > 0 && i - end <= 24 ? Join.Match(gap) : Match.Empty;
                string sign = !link.Success && gap.Length != 0 && "+-".IndexOf(gap[gap.Length - 1]) >= 0 ?
                    gap.Substring(gap.Length - 1) : "";
                string first = Relation(Before.Match(gap.Substring(0, gap.Length - sign.Length).TrimEnd()));
                end = i + m.Length;
                string last = Relation(After.Match(text.Substring(end, Math.Min(24, text.Length - end)).TrimStart()));
                string value = sign + Clean.Replace(m.Value, "");
                facts.Values.Add(value);
                if (link.Success)
                    facts.Rules.Add((":比".Contains(link.Groups[1].Value) ? "ratio" : "range") + prev + "|" + value);
                if (first != null) facts.Rules.Add(first + value);
                if (last != null && last != first) facts.Rules.Add(last + value);
                if (value.EndsWith("%", StringComparison.Ordinal) || sign.Length != 0) facts.Sensitive.Add(value);
                prev = value;
            }
            return facts;
        }

        internal static bool SameRules(string source, List<GameSyntax.Part> parts, string target, List<GameSyntax.Part> translated)
        {
            if (source == target || !Digit.IsMatch(source)) return true;
            var rows = GameSyntax.LineBreak.Split(GameSyntax.Visible(source, parts));
            string[] other = null;
            for (int i = 0; i < rows.Length; ++i)
            {
                if (!Digit.IsMatch(rows[i])) continue;
                if (other == null) other = GameSyntax.LineBreak.Split(GameSyntax.Visible(target, translated));
                if (!Constraints(rows[i]).Accepts(Constraints(i < other.Length ? other[i] : ""))) return false;
            }
            return true;
        }
    }
}
