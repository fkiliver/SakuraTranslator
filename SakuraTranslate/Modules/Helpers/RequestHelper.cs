using SakuraTranslate.Models;
using SimpleJSON;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint
    {
        private static bool IsDialogue(string text)
        {
            var line = text.Trim();
            return (line.Contains("「") && line.EndsWith("」", StringComparison.Ordinal))
                || (line.Contains("『") && line.EndsWith("』", StringComparison.Ordinal));
        }

        // Only invoked on the game thread, and history is disabled for parallel requests.
        private IEnumerable<KeyValuePair<string, string>> DialogueFor(string text)
        {
            if (_historySize == 0 || !IsDialogue(text)) yield break;
            if ((DateTime.UtcNow - _lastDialogue).TotalMinutes > 2) _dialogue.Clear();
            foreach (var pair in _dialogue) yield return pair;
        }

        private void Remember(string text, string translation)
        {
            if (_historySize == 0 || !IsDialogue(text)) return;
            while (_dialogue.Count >= _historySize) _dialogue.Dequeue();
            _dialogue.Enqueue(new KeyValuePair<string, string>(text, translation));
            _lastDialogue = DateTime.UtcNow;
        }

        private string MakeRequestStr(List<PromptMessage> prompts, int maxTokens, double temperature,
            double topP, double frequencyPenalty = 0)
        {
            var messages = new JSONArray();
            foreach (var prompt in prompts)
                messages.Add(new JSONObject { ["role"] = prompt.Role, ["content"] = prompt.Content });

            // Keep only explicit local dialogue. Some Responses models reject sampling parameters.
            if (_useResponses)
                return string.Format(CultureInfo.InvariantCulture,
                    "{{\"model\":{0},\"input\":{1},\"max_output_tokens\":{2},\"store\":false,\"stream\":false}}",
                    new JSONString(_apiModel).ToString(), messages.ToString(), maxTokens);

            // XUnity's SimpleJSON formats numbers using the game's culture (e.g. 0,3).
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"model\":{0},\"messages\":{1},\"temperature\":{2},\"top_p\":{3}," +
                "\"max_tokens\":{4},\"frequency_penalty\":{5},\"stream\":false}}",
                new JSONString(_apiModel).ToString(), messages.ToString(),
                _enableTemperatureOverride ? _temperatureOverride : temperature,
                _enableTopPOverride ? _topPOverride : topP, maxTokens, frequencyPenalty);
        }

        private int GetMaxTokens(string text) => _maxTokensMode == MaxTokensMode.Static
            ? _staticMaxTokens
            : (int)Math.Min(1048576, Math.Max(Math.Ceiling(text.Length * _dynamicMaxTokensMultiplier), MIN_MAX_TOKENS));

        private string MakeRequestJson(string line, double frequencyPenalty = 0)
        {
            switch (_modelType)
            {
                case TranslationModel.SakuraV0_9: return MakeSakuraPromptV0_9(line, frequencyPenalty);
                case TranslationModel.SakuraV0_10: return MakeSakuraPromptV0_10(line, frequencyPenalty);
                case TranslationModel.SakuraV1_0:
                case TranslationModel.SakuraV2: return MakeSakuraPromptV1_0(line, frequencyPenalty);
                case TranslationModel.GalTranslV2_6: return MakeGalTranslPromptV2_6(line, frequencyPenalty);
                case TranslationModel.GalTranslV3: return MakeGalTranslPromptV3(line, frequencyPenalty);
                default: throw new InvalidOperationException("Invalid model type.");
            }
        }
    }
}
