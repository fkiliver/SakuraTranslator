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
