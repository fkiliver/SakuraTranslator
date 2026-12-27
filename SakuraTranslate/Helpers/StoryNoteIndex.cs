using SimpleJSON;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pair = System.Collections.Generic.KeyValuePair<string, string>;

namespace SakuraTranslate.Helpers
{
    // Project notes are explicit data. There is no history, model output or mutable selection here.
    internal sealed class StoryNoteIndex
    {
        private const string Heading = "# 剧情参考（仅供理解，勿照抄） ";
        private const string Separator = " ｜ ";
        private const string Forbidden = "<>[]{}|=\\`#%()¥￥｜";
        private static readonly Regex Anchor = new Regex(
            @"[\u3041-\u3096\u30a1-\u30fa\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9d]");
        private static readonly Regex Prompt = new Regex(
            @"(?:^|\s)(?:system|developer|assistant|user|tool|javascript|vbscript)\s*[:：]|控制符【\d+】|⟦[SM]\d+⟧",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // SimpleJSON accepts unquoted values, unfinished objects and duplicate keys. Check the
        // flat string-to-string grammar first, then let the host decode Unicode and JSON escapes.
        private const string Field = @"""(?:[^""\\\x00-\x1f]|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4})){1,128}""";
        private const string Member = @"[ \t]*(?<pair>" + Field + @"[ \t]*:[ \t]*" + Field + @")[ \t]*";
        private static readonly Regex Map = new Regex(@"\A\{(?:[ \t]*|" + Member +
            @"(?:," + Member + @"){0,255})\}\z");
        private readonly List<Pair> _notes = new List<Pair>();

        private static bool Valid(string value, int min, int max)
        {
            if (value.Length < min || value.Length > max || value.Trim() != value || Prompt.IsMatch(value))
                return false;
            for (int i = 0; i < value.Length; ++i)
            {
                if (Forbidden.IndexOf(value[i]) >= 0) return false;
                switch (CharUnicodeInfo.GetUnicodeCategory(value, i))
                {
                    case UnicodeCategory.Surrogate:
                    case UnicodeCategory.Control:
                    case UnicodeCategory.Format:
                    case UnicodeCategory.LineSeparator:
                    case UnicodeCategory.ParagraphSeparator: return false;
                }
                if (char.IsSurrogatePair(value, i)) ++i;
            }
            return true;
        }

        internal static StoryNoteIndex Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var shape = Map.Match(raw);
            if (!shape.Success) throw new FormatException();
            int count = shape.Groups["pair"].Captures.Count;
            if (count == 0) return null;
            var entries = JSON.Parse(raw);
            if (entries == null || !entries.IsObject || entries.Count != count) throw new FormatException();
            var index = new StoryNoteIndex();
            foreach (var entry in entries)
            {
                if (!Valid(entry.Key, 2, 48) || !Anchor.IsMatch(entry.Key) ||
                    entry.Value == null || !entry.Value.IsString || !Valid(entry.Value.Value, 1, 128))
                    throw new FormatException();
                index._notes.Add(new Pair(entry.Key, entry.Value.Value));
            }
            index._notes.Sort((a, b) => a.Key.Length != b.Key.Length
                ? b.Key.Length.CompareTo(a.Key.Length) : string.CompareOrdinal(a.Key, b.Key));
            return index;
        }

        internal string Select(string source, List<GameSyntax.Part> parts)
        {
            string visible = DialogueHistory.VisibleScene(source, GameSyntax.NoteParts(source, parts));
            if (visible.Length == 0) return "";
            var result = new StringBuilder();
            int count = 0;
            foreach (var note in _notes)
            {
                string prefix = count == 0 ? Heading : Separator;
                if (result.Length + prefix.Length + note.Key.Length + 1 + note.Value.Length > 384 ||
                    visible.IndexOf(note.Key, StringComparison.Ordinal) < 0) continue;
                result.Append(prefix).Append(note.Key).Append('：').Append(note.Value);
                if (++count == 3) break;
                // A shorter alias must have an independent occurrence, outside the longer name.
                visible = visible.Replace(note.Key, "\0");
            }
            return result.ToString();
        }
    }
}
