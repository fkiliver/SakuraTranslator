using SakuraTranslate.Helpers;
using SakuraTranslate.Models;
using SimpleJSON;
using System;
using System.Globalization;
using System.Net;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;
using XUnity.Common.Logging;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint : ITranslateEndpoint
    {
        public void Initialize(IInitializationContext context)
        {
            string Setting(string key, string fallback = "") =>
                (context.GetOrCreateSetting("Sakura", key, fallback) ?? fallback).Trim();
            bool Flag(string key) => bool.TryParse(Setting(key, "False"), out var b) && b;
            int Number(string key, int fallback, int min, int max)
            {
                return int.TryParse(Setting(key, fallback.ToString(CultureInfo.InvariantCulture)), out int n)
                    && n >= min && n <= max ? n : fallback;
            }

            var protocol = Setting("ApiProtocol", "ChatCompletions");
            _useResponses = string.Equals(protocol, "Responses", StringComparison.OrdinalIgnoreCase);
            if (!_useResponses && !string.Equals(protocol, "ChatCompletions", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Sakura: ApiProtocol must be ChatCompletions or Responses.");
            _endpoint = Setting("Endpoint", "http://127.0.0.1:8080/v1/" + (_useResponses ? "responses" : "chat/completions"));
            if (!Uri.TryCreate(_endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                uri.UserInfo.Length != 0)
                throw new ArgumentException("Sakura: Invalid [Sakura] Endpoint. Check the host and port. " +
                    "Use a full HTTP(S) URL without credentials, e.g. http://127.0.0.1:8080/v1/chat/completions");

            _apiModel = Setting("ApiModel", "sukinishiro");
            if (_apiModel.Length == 0) _apiModel = "sukinishiro";
            var useApiKey = Flag("UseApiKey");
            _apiKey = useApiKey ? Environment.GetEnvironmentVariable("SAKURA_API_KEY") : null;
            if (useApiKey && (string.IsNullOrEmpty(_apiKey) || _apiKey.Trim().Length == 0))
                throw new ArgumentException("Sakura: set SAKURA_API_KEY before launching the game or disable UseApiKey.");
            _timeoutSeconds = Number("RequestTimeoutSeconds", 60, 1, 120);
            _modelName = Setting("ModelName", "Sakura");
            _modelVersion = Setting("ModelVersion", "1.0");
            _modelType = TranslateModelHelper.GetTranslationModel(_modelName, _modelVersion);
            _maxTokensMode = Mode(Setting("MaxTokensMode", "Static"), MaxTokensMode.Static);
            _staticMaxTokens = Number("StaticMaxTokens", 512, 1, 1048576);
            if (!TryDecimal(Setting("DynamicMaxTokensMultiplier", "1.5"), 100, out _dynamicMaxTokensMultiplier)
                || _dynamicMaxTokensMultiplier <= 0) _dynamicMaxTokensMultiplier = 1.5;

            _dictMode = Mode(Setting("DictMode", "None"), DictMode.None);
            _dict = new TermIndex();
            var raw = Setting("Dict");
            if (_dictMode != DictMode.None && raw.Length > 0)
            {
                try
                {
                    var terms = JSON.Parse(raw);
                    if (terms == null || !terms.IsObject) throw new FormatException();
                    foreach (var term in terms)
                    {
                        var value = term.Value;
                        if (value == null || !value.IsString && !value.IsArray) throw new FormatException();
                        int count = value.IsArray ? value.Count : 1;
                        if (count < 1 || count > 3) throw new FormatException();
                        if (value.IsArray)
                            for (int i = 0; i < count; ++i)
                                if (value[i] == null || !value[i].IsString) throw new FormatException();
                        if (count == 3 && value[2].Value != "lock") throw new FormatException();
                        _dict.Add(term.Key, value.IsArray ? value[0].Value : value.Value,
                            count > 1 ? value[1].Value : "", count == 3);
                    }
                }
                catch (Exception)
                {
                    _dict = new TermIndex();
                    XuaLogger.AutoTranslator.Warn("Sakura: invalid Dict JSON, glossary disabled.");
                }
            }
            if (_dict.Empty) _dictMode = DictMode.None;
            _fullDictStr = _dictMode == DictMode.Full ? _dict.Full : null;

            try { _storyNotes = StoryNoteIndex.Parse(Setting("StoryNotes")); }
            catch (Exception)
            {
                _storyNotes = null;
                XuaLogger.AutoTranslator?.Warn("Sakura: invalid StoryNotes JSON, project notes disabled.");
            }

            _fixDegeneration = Flag("FixDegeneration");
            _protectGameText = Flag("ProtectGameText");
            _keepOriginal = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var keep = Setting("KeepOriginal");
            if (keep.Length > 0)
            {
                try
                {
                    var entries = JSON.Parse(keep);
                    if (entries == null || !entries.IsArray) throw new FormatException();
                    for (int i = 0; i < entries.Count; ++i)
                    {
                        var item = entries[i];
                        if (item == null || !item.IsString || item.Value.Trim().Length == 0 ||
                            item.Value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new FormatException();
                        _keepOriginal.Add(item.Value.Trim());
                    }
                }
                catch (Exception)
                {
                    _keepOriginal.Clear();
                    XuaLogger.AutoTranslator.Warn("Sakura: invalid KeepOriginal JSON, exact matches disabled.");
                }
            }
            _maxConcurrency = Number("MaxConcurrency", 1, 1, 128);
            if (_maxConcurrency > ServicePointManager.DefaultConnectionLimit)
                ServicePointManager.DefaultConnectionLimit = _maxConcurrency;
            int size = Number("HistorySize", 0, 0, 10);
            if (size > 0 && _modelType != TranslationModel.SakuraV2 && _modelType != TranslationModel.GalTranslV3)
            {
                size = 0;
                XuaLogger.AutoTranslator.Warn("Sakura: history requires GalTransl 3/4 or Sakura 2.");
            }
            string historyMode = Setting("HistoryMode", "Dialogue");
            bool story = string.Equals(historyMode, "Story", StringComparison.OrdinalIgnoreCase);
            _dialogue = new DialogueHistory(size, Number("HistoryChars", 1024, 16, 32768),
                Number("HistoryTimeoutSeconds", 120, 1, 3600),
                story || string.Equals(historyMode, "Smart", StringComparison.OrdinalIgnoreCase), story, _dict);
            _traditionalChinese = Flag("TraditionalChinese");
            if (_traditionalChinese && Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                _traditionalChinese = false;
                XuaLogger.AutoTranslator.Warn("Sakura: TraditionalChinese needs Windows. Keeping the original output.");
            }
            _enableShortDelay = Flag("EnableShortDelay");
            if (_enableShortDelay) context.SetTranslationDelay(0.1f);
            _disableSpamChecks = Flag("DisableSpamChecks");
            if (_disableSpamChecks) context.DisableSpamChecks();
            _enableTemperatureOverride = TryDecimal(Setting("TemperatureOverride"), 2, out _temperatureOverride);
            _enableTopPOverride = TryDecimal(Setting("TopPOverride"), 1, out _topPOverride);
            _debug = Flag("Debug");
            ImageButtonLabels.Configure(Setting("ImageButtonLabels"));
        }

        private static T Mode<T>(string text, T fallback) where T : struct
        {
            foreach (string name in Enum.GetNames(typeof(T)))
                if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                    return (T)Enum.Parse(typeof(T), name);
            return fallback;
        }

        private static bool TryDecimal(string text, double max, out double value)
        {
            return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && value >= 0 && value <= max;
        }
    }
}
