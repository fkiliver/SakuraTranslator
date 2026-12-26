using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SakuraTranslate.Helpers
{
    /// <summary>Verify the original control sequence before the host can cache a model response.</summary>
    internal sealed class GameText
    {
        // XUnity templates, composite format arguments, printf arguments and Unity rich text.
        private static readonly Regex Token = new Regex(
            @"\r\n|[\r\n]|\\[nrt]|\{\{[A-Za-z0-9_]+\}\}|ZM[A-Z]Z|⟦S\d+⟧" +
            @"|\{[a-zA-Z_0-9]+(?:,-?\d+)?(?::[^{}\r\n]+)?\}" +
            @"|%(?:\d+\$)?[-+0]?\d*(?:\.\d+)?[sdifuxX]|%\d+" +
            @"|<(?i:/?(?:b|i|s|u|br|color|size|font|style|link|sprite|mark|pos|alpha|align|material|voffset|space|nobr|noparse|sub|sup|quad|indent|cspace|mspace|line-height|rotate|width|margin|gradient)\b|#[0-9a-f]{3,8})[^<>\r\n]*>",
            RegexOptions.CultureInvariant);
        private static readonly Regex Marker = new Regex(@"⟦S(\d+)⟧");
        private static readonly Regex LineBreak = new Regex(@"\r\n?|\n");
        private readonly string _source;
        private readonly List<string> _tokens = new List<string>();
        private List<string> _masked;

        internal GameText(string source)
        {
            _source = source;
            foreach (Match m in Token.Matches(source)) _tokens.Add(m.Value);
        }

        private static bool IsBreak(string token) => token[0] == '\n' || token[0] == '\r';

        // Only retry with markers after an actual mismatch. Keep original line boundaries.
        internal string MaskForRetry()
        {
            if (_source.Contains("⟦S")) return _source;
            _masked = new List<string>();
            return Token.Replace(_source, match =>
            {
                if (IsBreak(match.Value)) return match.Value;
                string marker = "⟦S" + _masked.Count.ToString(CultureInfo.InvariantCulture) + "⟧";
                _masked.Add(match.Value);
                return marker;
            });
        }

        internal bool TryRestore(ref string output)
        {
            if (_masked != null)
            {
                int next = 0;
                bool valid = true;
                output = Marker.Replace(output, match =>
                {
                    if (next >= _masked.Count || match.Groups[1].Value != next.ToString(CultureInfo.InvariantCulture))
                    {
                        valid = false;
                        return "";
                    }
                    return _masked[next++];
                });
                if (!valid || next != _masked.Count || output.Contains("⟦S")) return false;
            }

            int index = 0;
            int start = 0;
            StringBuilder corrected = null;
            foreach (Match match in Token.Matches(output))
            {
                if (index >= _tokens.Count) return false;
                var original = _tokens[index++];
                if (original == match.Value) continue;
                if (!IsBreak(original) || !IsBreak(match.Value)) return false;
                if (corrected == null) corrected = new StringBuilder();
                corrected.Append(output, start, match.Index - start).Append(original);
                start = match.Index + match.Length;
            }
            if (index != _tokens.Count) return false;
            if (corrected != null) output = corrected.Append(output, start, output.Length - start).ToString();
            if (LineBreak.IsMatch(_source))
            {
                var sourceLines = LineBreak.Split(_source);
                var outputLines = LineBreak.Split(output);
                if (sourceLines.Length != outputLines.Length) return false;
                for (int i = 0; i < sourceLines.Length; ++i)
                    if ((sourceLines[i].Trim().Length == 0) != (outputLines[i].Trim().Length == 0)) return false;
            }
            return true;
        }

        // Converting the contents of a link, sprite name or format string could break the game.
        internal static string ToTraditional(string output)
        {
            var text = new StringBuilder();
            int start = 0;
            foreach (Match m in Token.Matches(output))
            {
                if (m.Index > start) text.Append(TranslationHelper.ToTraditional(output.Substring(start, m.Index - start)));
                text.Append(m.Value);
                start = m.Index + m.Length;
            }
            if (start < output.Length) text.Append(TranslationHelper.ToTraditional(output.Substring(start)));
            return text.ToString();
        }
    }
}
