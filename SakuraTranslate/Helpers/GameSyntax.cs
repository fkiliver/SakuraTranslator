using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SakuraTranslate.Helpers
{
    // Scan only. The plugin never evaluates an expression or deserializes a script.
    internal static class GameSyntax
    {
        internal enum Kind { Control, Literal, Break, Broken }
        internal sealed class Part
        {
            internal readonly int Index, End;
            internal readonly string Value;
            internal readonly Kind Type;

            internal Part(string text, int index, int end, Kind kind)
            {
                Index = index;
                End = end;
                Value = text.Substring(index, end - index);
                Type = kind;
            }
        }

        internal static readonly Regex LineBreak = new Regex(@"\r\n?|\n");
        internal static readonly Regex Japanese = new Regex(@"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9f]");
        private static readonly Regex Resource = new Regex(
            @"(?:^|[/\\])(?:audio|img|movies|fonts|pictures|bgm|bgs|se|me)[/\\]|\.(?:(?![0-9]{3}$)[a-z0-9]{3}|jpeg|webp|webm|rpgmvp|rpgmvo|rpgmvm|ogg_|png_|m4a_|json|asset|prefab|unity|bundle)$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex Atom = new Regex(
            @"\G(?:控制符【[0-9]+】|⟦[SM][0-9]+⟧|\{\{[A-Za-z_0-9.:-]+\}\}|ZM[A-Z]Z|\{\{|\}\}|" +
            @"\{[A-Za-z0-9_]+(?:[ ]*,[ ]*-?[0-9]+)?[ ]*(?::[^{}\r\n]+)?\}|%%|%(?:[0-9]+\$)?[-+0]?[0-9]*(?:\.[0-9]+)?[sSdDifFuxX]|%[0-9]+)");
        private static readonly Regex Escape = new Regex(@"\G[\\\x1b¥￥](?:[A-Za-z_][A-Za-z_0-9]*|[{}\\$.|<>^!`])");
        private static readonly Regex Call = new Regex(@"\G\$?[A-Za-z_][A-Za-z_0-9]*(?:\??\.[A-Za-z_$][A-Za-z_0-9$]*)*(?=(?:\?\.)?[\[(]|`)");
        private const string Local = @"\u3041-\u3096\u30a1-\u30fa\u30fc\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9f";
        private static bool LocalStart(char c) => c >= '\u3041' && c <= '\u3096' ||
            c >= '\u30a1' && c <= '\u30fa' || c == '\u30fc' ||
            c >= '\u3400' && c <= '\u4dbf' || c >= '\u4e00' && c <= '\u9fff' ||
            c >= '\uff66' && c <= '\uff9f';
        // Require quotes or a numeric call followed by a member. 装備(武器) remains display text.
        private static readonly Regex LocalCall = new Regex(
            @"\G(?:[A-Za-z_$][A-Za-z0-9_$]*\??\.)*[" + Local + "][" + Local + @"0-9_]{0,31}" +
            @"(?:\??\.[" + Local + "A-Za-z_$][" + Local + @"A-Za-z0-9_$]{0,31})*" +
            @"(?=(?:\?\.)?(?:[\[(][ \t]*['""\x60]|\([ \t]*[0-9]+[ \t]*\)\??\.[" + Local + "A-Za-z_$]))");
        private static readonly Regex IndexKey = new Regex(@"\G[ \t]*['""\x60]");
        private static readonly Regex Member = new Regex(
            @"\G\??\.(?:[A-Za-z_$][A-Za-z0-9_$]*|[" + Local + "][" + Local + @"0-9_]{0,31}(?=\??\.|[\[(]))");
        private static readonly Regex Tag = new Regex(
            @"\G<(?:/?(?:b|i|s|u|br|color|size|font|style|link|sprite|mark|pos|alpha|align|material|voffset|space|nobr|noparse|sub|sup|quad|indent|cspace|mspace|line-height|rotate|width|margin|gradient|ruby|rt|a|allcaps|uppercase|lowercase|smallcaps|strikethrough|font-weight|line-indent|margin-left|margin-right|page)(?=[\s=>/])|#[0-9a-f]{3,8}>)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Symbol = new Regex(@"\G(?:[♡♥❤⭐♪♫♬★☆✦✧◆◇※♂♀↑↓→←↔◎●○■□▶▼▲△▽]|\ud83d[\udc93\udc95-\udc98\udc9d\udc9e])[\ufe0e\ufe0f]?");
        private static readonly Regex Code = new Regex(@"^\s*(?:[$a-z_][a-z0-9_.$?]*\s*\(|(?:let|const|var|return|function)\b|\([^()]*\)\s*=>|[a-z0-9_$]+\s*=>)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Quoted assignments and comments are opaque to locks as well as notes. More
        // ambiguous lines (e.g. HP=回復) remain translatable but do not activate notes.
        private static readonly Regex ScriptLine = new Regex(
            @"\G[ \t]*(?://|(?:(?:let|const|var)[ \t]+)?[a-z_$][a-z0-9_$.]*[ \t]*=[ \t]*['""\x60]|return[ \t]+['""\x60])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Statement = new Regex(
            @"(?<![^\r\n])[ \t]*(?:(?:let|const|var|function|return)\b|[a-z0-9_$.]+[ \t]*=(?!=)|//)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Comment = new Regex(@"\G<!--.*?(?:-->|\z)", RegexOptions.Singleline);
        private static readonly Regex Script = new Regex(@"\G<script(?=[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ScriptEnd = new Regex(@"</script\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Require an attribute or a closing tag. Bare labels such as <pageant> and
        // comparisons such as 5<HP remain prose, as in the original game corpus.
        private static readonly Regex CustomTag = new Regex(
            @"\G<(?:/[a-z][a-z0-9_.:-]*(?=[\s>])|[a-z][a-z0-9_.:-]*(?=\s*(?:=|/>)|(?:\s+[\p{L}_:][\p{L}\p{N}_.:-]*)+\s*=))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private const string Quotes = "'\"`";
        private static readonly char[] OpaqueTag = "`\\'\"".ToCharArray();

        internal static bool Word(char c) => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' ||
            c >= '0' && c <= '9' || c == '_';

        private static char Closing(char c) => c == '(' ? ')' : c == '[' ? ']' : c == '{' ? '}' : c == '<' ? '>' : c;

        // Iterative stack handles quoted delimiters, comments and templates nested in interpolation.
        private static int BalancedEnd(string s, int start)
        {
            var stack = new Stack<char>();
            stack.Push(Closing(s[start]));
            int i = start + 1;
            while (i < s.Length)
            {
                char c = s[i++], top = stack.Peek(), next = i < s.Length ? s[i] : '\0';
                if (c == '\\' && (Quotes.IndexOf(top) >= 0 || (Quotes + "\\{}[]()<>").IndexOf(next) >= 0)) ++i;
                else if (c == top)
                {
                    stack.Pop();
                    if (stack.Count == 0) return i;
                }
                else if (Quotes.IndexOf(top) >= 0)
                {
                    if (top == '`' && c == '$' && next == '{') { stack.Push('}'); ++i; }
                }
                else if (Quotes.IndexOf(c) >= 0) stack.Push(c);
                else if ("([{".IndexOf(c) >= 0) stack.Push(Closing(c));
                else if (top != '>' && ")]}".IndexOf(c) >= 0) return -1;
                else if (top != '>' && c == '/' && next == '*')
                {
                    int close = s.IndexOf("*/", i + 1, StringComparison.Ordinal);
                    if (close < 0) return -1;
                    i = close + 2;
                }
                else if (top != '>' && c == '/' && next == '/')
                    while (i < s.Length && s[i] != '\n' && s[i] != '\r') ++i;
            }
            return -1;
        }

        private static int CallEnd(string text, int i, int templateEnd)
        {
            var head = Call.Match(text, i);
            if (!head.Success) head = LocalCall.Match(text, i);
            if (!head.Success || i + head.Length == templateEnd) return 0;
            bool variable = text[i] == '$';
            i += head.Length;
            if (text[i] == '[' && !variable && !IndexKey.IsMatch(text, i + 1)) return 0;
            while (i > 0 && i < text.Length && i != templateEnd)
            {
                if (i + 2 < text.Length && text[i] == '?' && text[i + 1] == '.' &&
                    (text[i + 2] == '(' || text[i + 2] == '[')) i += 2;
                if (text[i] == '(' || text[i] == '[' || text[i] == '`') i = BalancedEnd(text, i);
                else
                {
                    var member = Member.Match(text, i);
                    if (!member.Success) break;
                    i += member.Length;
                }
            }
            return i;
        }

        internal static List<Part> NoteParts(string text, List<Part> parts) =>
            parts != null && !Statement.IsMatch(text) ? parts : Scan(text, null, true);

        internal static List<Part> Scan(string text, List<Part> reference = null) => Scan(text, reference, false);

        private static List<Part> Scan(string text, List<Part> reference, bool notes)
        {
            int i = 0, templateEnd = -1, previousCallEnd = -1;
            var parts = new List<Part>();
            while (i < text.Length)
            {
                int start = i;
                var kind = Kind.Control;
                Match block;
                char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (i == 0 || text[i - 1] == '\r' || text[i - 1] == '\n')
                {
                    var br = LineBreak.Match(text, i);
                    int end = br.Success ? br.Index : text.Length;
                    if (end > i && (Resource.IsMatch(text.Substring(i, end - i).Trim()) || ScriptLine.IsMatch(text, i) ||
                        notes && Statement.Match(text, i, end - i).Success))
                    {
                        parts.Add(new Part(text, i, end, Kind.Literal));
                        i = end;
                        continue;
                    }
                }
                if (c == '\r' || c == '\n')
                {
                    kind = Kind.Break;
                    i += c == '\r' && next == '\n' ? 2 : 1;
                }
                else if (c == '`')
                {
                    kind = Kind.Literal;
                    if (i == templateEnd) ++i;
                    else if (next == '`' && i + 2 < text.Length && text[i + 2] == '`')
                    {
                        int close = text.IndexOf("```", i + 3, StringComparison.Ordinal);
                        i = close < 0 ? -1 : close + 3;
                    }
                    else
                    {
                        int end = BalancedEnd(text, i);
                        if (end > 0)
                        {
                            var raw = text.Substring(i + 1, end - i - 2);
                            // A translated display template can consist entirely of a Latin name.
                            bool display = reference != null && parts.Count < reference.Count && reference[parts.Count].Value == "`";
                            if ((display || Japanese.IsMatch(raw)) && !Code.IsMatch(raw))
                            {
                                templateEnd = end - 1;
                                end = i + 1;
                            }
                        }
                        i = end;
                    }
                }
                else if ((c == '$' || c == '#' || c == '%') && next == '{')
                {
                    kind = Kind.Literal;
                    i = BalancedEnd(text, i + 1);
                }
                else if ("\\\x1b¥￥".IndexOf(c) >= 0)
                {
                    i += Escape.Match(text, i).Length;
                    if (i > start && i < text.Length && text[i - 1] == '$' && text[i] == '{')
                    {
                        kind = Kind.Literal;
                        i = BalancedEnd(text, i);
                    }
                    else if (i > start && i < text.Length && "[<(".IndexOf(text[i]) >= 0 && char.IsLetterOrDigit(text[i - 1]))
                    {
                        // An argument can be a speaker ID or a script, even when it looks like prose.
                        kind = Kind.Literal;
                        i = BalancedEnd(text, i);
                    }
                    else if (i > start && text[i - 1] == '`') kind = Kind.Literal;
                }
                else if (c == '<' && (block = Comment.Match(text, i)).Success)
                {
                    kind = Kind.Literal;
                    i += block.Length;
                }
                else if (c == '<' && Script.IsMatch(text, i))
                {
                    kind = Kind.Literal;
                    i = BalancedEnd(text, i);
                    // A self-closing script reference does not hide the following dialogue.
                    if (i > start && text[i - 2] != '/')
                    {
                        var close = ScriptEnd.Match(text, i);
                        i = close.Success ? close.Index + close.Length : text.Length;
                    }
                }
                else if (c == '<' && (Tag.IsMatch(text, i) || CustomTag.IsMatch(text, i)))
                {
                    i = BalancedEnd(text, i);
                    if (i > start && (text.IndexOfAny(OpaqueTag, start, i - start) >= 0 ||
                        text.Substring(start, i - start).Contains("${"))) kind = Kind.Literal;
                }
                else if ("{}%控⟦Z".IndexOf(c) >= 0)
                {
                    i += Atom.Match(text, i).Length;
                    if (c == '控' || c == '⟦') kind = Kind.Literal;
                }
                if (i == start && (c == '$' || (i == 0 || !Word(text[i - 1]) && ".$".IndexOf(text[i - 1]) < 0) &&
                    (Word(c) && !char.IsDigit(c) || LocalStart(c) && (i == 0 || !LocalStart(text[i - 1])))))
                {
                    int end = CallEnd(text, i, templateEnd);
                    // The conjunction between get() and 音声("星") is display text.
                    if (i == previousCallEnd && end > i + 1 && (c == 'と' || c == 'や') && LocalStart(next)) ++start;
                    previousCallEnd = end;
                    if (end > i && reference != null && parts.Count < reference.Count)
                    {
                        // A restored function may abut prose, e.g. 听音声("星").
                        var expected = reference[parts.Count].Value;
                        int at = end - expected.Length;
                        if (at > i && LocalStart(expected[0]) && string.CompareOrdinal(text, at, expected, 0, expected.Length) == 0)
                        {
                            int j = i;
                            while (j < at && LocalStart(text[j])) ++j;
                            if (j == at) start = at;
                        }
                    }
                    if (end != 0) { i = end; kind = Kind.Literal; }
                }
                if (i == start)
                {
                    kind = Kind.Literal;
                    i += Symbol.Match(text, i).Length;
                    if (i == start) { ++i; continue; }
                }
                if (i < 0) { i = text.Length; kind = Kind.Broken; }
                parts.Add(new Part(text, start, i, kind));
            }
            return parts;
        }

        internal static string Visible(string text, List<Part> parts)
        {
            if (parts.Count == 0) return text;
            var result = new StringBuilder();
            int start = 0;
            foreach (Part p in parts)
            {
                result.Append(text, start, p.Index - start);
                if (p.Type != Kind.Break) result.Append(' ');
                foreach (Match line in LineBreak.Matches(p.Value)) result.Append(line.Value);
                start = p.End;
            }
            return result.Append(text, start, text.Length - start).ToString();
        }
    }
}
