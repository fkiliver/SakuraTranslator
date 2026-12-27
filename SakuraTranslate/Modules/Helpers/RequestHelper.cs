using SakuraTranslate.Models;
using SimpleJSON;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint
    {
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

        private string MakeRequestJson(string line, string dictStr,
            List<KeyValuePair<string, string>> previous, double frequencyPenalty, string notes)
        {
            // Use the existing glossary area for a comment, never a forced src->dst mapping.
            // The 0.9 template has no glossary. Its comment precedes the translation instruction.
            if (!string.IsNullOrEmpty(notes))
                dictStr = string.IsNullOrEmpty(dictStr) ? notes : dictStr + "\n" + notes;
            switch (_modelType)
            {
                case TranslationModel.SakuraV0_9: return MakeSakuraPromptV0_9(line, notes, frequencyPenalty);
                case TranslationModel.SakuraV0_10: return MakeSakuraPromptV0_10(line, dictStr, frequencyPenalty);
                case TranslationModel.SakuraV1_0:
                case TranslationModel.SakuraV2: return MakeSakuraPromptV1_0(line, dictStr, previous, frequencyPenalty);
                case TranslationModel.GalTranslV2_6: return MakeGalTranslPromptV2_6(line, dictStr, frequencyPenalty);
                case TranslationModel.GalTranslV3: return MakeGalTranslPromptV3(line, dictStr, previous, frequencyPenalty);
                default: throw new InvalidOperationException("Invalid model type.");
            }
        }
    }
}
