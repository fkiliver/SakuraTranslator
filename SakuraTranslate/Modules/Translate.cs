using SakuraTranslate.Helpers;
using SimpleJSON;
using System.Collections;
using System.Diagnostics;
using XUnity.AutoTranslator.Plugin.Core.Endpoints;
using XUnity.Common.Logging;

namespace SakuraTranslate
{
    public partial class SakuraTranslateEndpoint
    {
        private static string ParseReply(string body, int budget, out bool truncated)
        {
            truncated = false;
            if (string.IsNullOrEmpty(body) || !body.TrimEnd().EndsWith("}")) return null;
            JSONNode root;
            try { root = JSON.Parse(body); }
            catch (System.Exception) { return null; }
            if (root == null || !root.IsObject || !root["choices"].IsArray || root["choices"].Count == 0)
                return null;
            var choice = root["choices"][0];
            if (choice == null || !choice.IsObject || !choice["message"].IsObject) return null;
            var content = choice["message"]["content"];
            if (content == null || !content.IsString || content.Value.Trim().Length == 0) return null;
            if (content.Value.IndexOf("<think>", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                content.Value.IndexOf("</think>", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                content.Value.IndexOf('\0') >= 0) return null;
            // SimpleJSON exposes JSON null as the text "null". Keep actual strings distinct.
            var reasonNode = choice["finish_reason"];
            var reason = reasonNode == null || reasonNode.IsNull ? null : reasonNode.Value;
            if (!string.IsNullOrEmpty(reason) && reason != "stop" && reason != "eos" && reason != "length") return null;
            truncated = reason == "length" || (string.IsNullOrEmpty(reason) && root["usage"].IsObject &&
                root["usage"]["completion_tokens"].AsInt >= budget);
            return content.Value;
        }

        public IEnumerator Translate(ITranslationContext context)
        {
            var source = context.UntranslatedText;
            var timer = Stopwatch.StartNew();
            var format = _protectGameText ? new GameText(source) : null;
            var requestText = source;
            for (int attempt = 0; ; attempt++)
            {
                var json = MakeRequestJson(requestText, attempt * 0.2);
                var remaining = _timeoutSeconds * 1000 - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    context.Fail("Sakura: RequestTimeoutSeconds exceeded.");
                    yield break;
                }
                var request = new ChatRequest(_endpoint, _apiKey, json, remaining);
                while (!request.Done) yield return null;
                if (request.Error != null)
                {
                    context.Fail("Sakura: " + request.Error);
                    yield break;
                }
                bool truncated;
                var output = ParseReply(request.Response, GetMaxTokens(requestText), out truncated);
                if (output == null)
                {
                    context.Fail("Sakura: expected plain choices[0].message.content. Use /v1/chat/completions without streaming or thinking tags.");
                    yield break;
                }
                output = TranslationHelper.FixTranslationEnd(source, output);
                if (truncated || output.Trim().Length == 0)
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES) continue;
                    context.Fail("Sakura: truncated or empty translation. Increase the token budget.");
                    yield break;
                }
                if (format != null && !format.TryRestore(ref output))
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES)
                    {
                        requestText = format.MaskForRetry();
                        continue;
                    }
                    context.Fail("Sakura: Game text mismatch. Check placeholders, rich text tags and line breaks.");
                    yield break;
                }
                Remember(source, output);
                if (_traditionalChinese) output = format == null ? TranslationHelper.ToTraditional(output) : GameText.ToTraditional(output);
                if (_debug) XuaLogger.AutoTranslator.Debug($"Sakura: {_modelType}, {source.Length} -> {output.Length} chars, {timer.ElapsedMilliseconds} ms, retries={attempt}");
                context.Complete(output);
                yield break;
            }
        }
    }
}
