using SakuraTranslate.Models;

namespace SakuraTranslate.Helpers
{
    public static class TranslateModelHelper
    {
        public static TranslationModel GetTranslationModel(string modelName, string modelVersion)
        {
            modelVersion = modelVersion.Trim().ToLowerInvariant().TrimStart('v');
            switch (modelName.Trim().ToLowerInvariant())
            {
                case "sakura":
                    switch (modelVersion)
                    {
                        case "0.9": return TranslationModel.SakuraV0_9;
                        case "0.10": return TranslationModel.SakuraV0_10;
                        case "1.0": return TranslationModel.SakuraV1_0;
                        case "2":
                        case "2.0":
                        case "2.0beta1": return TranslationModel.SakuraV2;
                        default: return TranslationModel.SakuraV1_0;
                    }
                case "galtransl":
                    switch (modelVersion)
                    {
                        case "2.6": return TranslationModel.GalTranslV2_6;
                        // 3.7, 3.8 and v4-4B-2601 share the v3 chat template.
                        case "3":
                        case "3.7":
                        case "3.8":
                        case "4":
                        case "4-4b-2601": return TranslationModel.GalTranslV3;
                        default: return TranslationModel.GalTranslV3;
                    }
                default:
                    return TranslationModel.SakuraV1_0;
            }
        }
    }
}
