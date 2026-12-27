namespace SakuraTranslate.Helpers
{
    using System.Runtime.InteropServices;

    public static class TranslationHelper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int LCMapStringW(int locale, uint flags, string source,
            int length, [Out] char[] result, int capacity);

        internal static string ToTraditional(string text)
        {
            const uint TraditionalChinese = 0x04000000;
            const int ChinesePRC = 0x0804;
            int length = LCMapStringW(ChinesePRC, TraditionalChinese, text, text.Length, null, 0);
            if (length <= 0) return text;
            var result = new char[length];
            int written = LCMapStringW(ChinesePRC, TraditionalChinese, text, text.Length, result, length);
            return written > 0 ? new string(result, 0, written) : text;
        }

        private static readonly char[] DialogueMarks = "「」『』“”\"".ToCharArray();

        // Operate on masked text only. A single opening or closing quotation mark
        // is enough evidence for a simple, complete Japanese dialogue envelope.
        internal static string RestoreQuotes(string source, string target)
        {
            string line = source.Trim();
            if (line.Length < 3 || !(line[0] == '「' && line[line.Length - 1] == '」' ||
                line[0] == '『' && line[line.Length - 1] == '』') || GameSyntax.LineBreak.IsMatch(line) ||
                line.IndexOfAny(DialogueMarks, 1, line.Length - 2) >= 0) return target;
            string value = target.Trim();
            if (value.Length < 2 || GameSyntax.LineBreak.IsMatch(value)) return target;
            bool left = "「『“\"".IndexOf(value[0]) >= 0, right = "」』”\"".IndexOf(value[value.Length - 1]) >= 0;
            if (!left && !right || value[0] == line[0] && value[value.Length - 1] == line[line.Length - 1]) return target;
            int start = left ? 1 : 0;
            string inner = value.Substring(start, value.Length - start - (right ? 1 : 0));
            if (inner.Trim().Length == 0 || inner.IndexOfAny(DialogueMarks) >= 0) return target;
            int leading = target.Length - target.TrimStart().Length;
            return target.Substring(0, leading) + line[0] + inner + line[line.Length - 1] +
                target.Substring(leading + value.Length);
        }

        public static string FixTranslationEnd(string original, string translation)
        {
            if (translation.EndsWith("。") && !original.EndsWith("。"))
            {
                translation = translation.Substring(0, translation.Length - "。".Length);
            }
            if (translation.EndsWith("。」") && !original.EndsWith("。」"))
            {
                translation = translation.Substring(0, translation.Length - "。」".Length) + "」";
            }

            return translation;
        }
    }
}
