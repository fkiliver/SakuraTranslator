using SakuraTranslate.Models;
using SakuraTranslate.Helpers;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint : ITranslateEndpoint
    {
        // constants
        private const int DEGENERATION_MAX_RETRIES = 1;
        private const int MIN_MAX_TOKENS = 10;

        // params
        private string _endpoint;
        private string _apiModel;
        private bool _useResponses;
        private string _apiKey;
        private int _timeoutSeconds;
        private bool _traditionalChinese;
        private bool _protectGameText;
        private System.Collections.Generic.HashSet<string> _keepOriginal;
        private StoryNoteIndex _storyNotes;
        private DialogueHistory _dialogue;
        private string _modelName;
        private string _modelVersion;
        private MaxTokensMode _maxTokensMode;
        private int _staticMaxTokens;
        private double _dynamicMaxTokensMultiplier;
        private DictMode _dictMode;
        private TermIndex _dict;
        private bool _fixDegeneration;
        private int _maxConcurrency;
        private bool _enableShortDelay;
        private bool _disableSpamChecks;
        private bool _enableTemperatureOverride;
        private double _temperatureOverride;
        private bool _enableTopPOverride;
        private double _topPOverride;
        private bool _debug;

        // local var
        private TranslationModel _modelType;
        private string _fullDictStr;

        public string Id => "SakuraTranslate";

        public string FriendlyName => "Sakura Translator";

        public int MaxConcurrency => _maxConcurrency;

        public int MaxTranslationsPerRequest => 1;
    }
}
