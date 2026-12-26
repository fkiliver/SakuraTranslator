using SakuraTranslate.Models;
using System.Collections.Generic;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint : ITranslateEndpoint
    {
        private string MakeGalTranslPromptV3(string originalText, string dictStr,
            List<KeyValuePair<string, string>> dialogue, double frequencyPenalty)
        {
            var previous = new List<string>();
            foreach (var pair in dialogue) previous.Add(pair.Value);
            var history = previous.Count == 0 ? "" : "历史翻译：" + string.Join("\n", previous.ToArray()) + "\n\n";
            return MakeRequestStr(new List<PromptMessage>
            {
                new PromptMessage
                {
                    Role = "system",
                    Content = "你是一个视觉小说翻译模型，可以通顺地使用给定的术语表以指定的风格将日文翻译成简体中文，并联系上下文正确使用人称代词，注意不要混淆使役态和被动态的主语和宾语，不要擅自添加原文中没有的特殊符号，也不要擅自增加或减少换行。"
                },
                new PromptMessage
                {
                    Role = "user",
                    Content = history + $"参考以下术语表（可为空，格式为src->dst #备注）：{(string.IsNullOrEmpty(dictStr) ? string.Empty : "\n" + dictStr)}\n\n" +
                              $"根据以上术语表的对应关系和备注，结合历史剧情和上下文，将下面的文本从日文翻译成简体中文：\n{originalText}"
                }
            }, GetMaxTokens(originalText), 0.3, 0.8, frequencyPenalty);
        }
    }
}
