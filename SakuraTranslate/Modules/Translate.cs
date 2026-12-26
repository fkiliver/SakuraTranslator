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
        private static string ReadResponseText(JSONNode root)
        {
            if (root["status"].Value != "completed" || root["error"] != null && !root["error"].IsNull ||
                !root["output"].IsArray) return null;
            string result = null;
            var items = root["output"];
            for (int i = 0; i < items.Count; ++i)
            {
                var item = items[i];
                if (item == null || !item.IsObject) return null;
                if (item["type"].Value == "reasoning") continue;
                var status = item["status"];
                if (item["type"].Value != "message" || item["role"].Value != "assistant" ||
                    (status != null || status.IsNull) && status.Value != "completed") return null;
                if (item["phase"].Value == "commentary") continue;
                if (result != null || !item["content"].IsArray) return null;
                var builder = new System.Text.StringBuilder();
                var parts = item["content"];
                for (int j = 0; j < parts.Count; ++j)
                {
                    var part = parts[j];
                    if (part == null || !part.IsObject || part["type"].Value != "output_text" ||
                        !part["text"].IsString) return null;
                    builder.Append(part["text"].Value);
                }
                result = builder.ToString();
            }
            return result;
        }

        private static bool IsPlainText(string value) =>
            value != null && value.Trim().Length > 0 && value.IndexOf('\0') < 0 &&
            value.IndexOf("<think>", System.StringComparison.OrdinalIgnoreCase) < 0 &&
            value.IndexOf("</think>", System.StringComparison.OrdinalIgnoreCase) < 0;

        private string ParseReply(string body, int budget, out bool truncated)
        {
            truncated = false;
            if (string.IsNullOrEmpty(body) || !body.TrimEnd().EndsWith("}")) return null;
            JSONNode root;
            try { root = JSON.Parse(body); }
            catch (System.Exception) { return null; }
            if (root == null || !root.IsObject) return null;
            if (_useResponses)
            {
                truncated = root["status"].Value == "incomplete";
                var text = ReadResponseText(root);
                return IsPlainText(text) ? text : null;
            }
            if (!root["choices"].IsArray || root["choices"].Count == 0) return null;
            var choice = root["choices"][0];
            if (choice == null || !choice.IsObject || !choice["message"].IsObject) return null;
            var content = choice["message"]["content"];
            if (content == null || !content.IsString || !IsPlainText(content.Value)) return null;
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
            var format = new GameText(source, _protectGameText, _dict, _fullDictStr);
            if (format.Broken)
            {
                context.Fail("Sakura: Unclosed game expression or backtick. Check the source text.");
                yield break;
            }
            var turn = _dialogue.Begin(source, System.DateTime.UtcNow);
            if (format.Local)
            {
                string local = format.Request;
                if (format.TryRestore(ref local, out var localMasked))
                    context.Complete(_traditionalChinese ? format.Traditional(localMasked) : local);
                else context.Fail("Sakura: Game text mismatch in local glossary.");
                yield break;
            }
            for (int attempt = 0; ; attempt++)
            {
                var requestText = format.Request;
                var json = MakeRequestJson(requestText, format.Hints, turn.Previous, attempt * 0.2);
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
                    context.Fail(!_useResponses
                        ? "Sakura: expected plain choices[0].message.content. Use /v1/chat/completions without streaming or thinking tags."
                        : truncated ? "Sakura: Responses incomplete. Check the token budget including reasoning."
                        : "Sakura: expected plain Responses output_text. Check ApiProtocol and Endpoint.");
                    yield break;
                }
                output = TranslationHelper.FixTranslationEnd(source, output);
                if (truncated || output.Trim().Length == 0)
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES) continue;
                    context.Fail("Sakura: truncated or empty translation. Increase the token budget.");
                    yield break;
                }
                if (!format.TryRestore(ref output, out var masked))
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES)
                    {
                        format.Prepare(true);
                        continue;
                    }
                    context.Fail("Sakura: Game text mismatch. Check placeholders, rich text tags and line breaks.");
                    yield break;
                }
                _dialogue.Complete(turn, output);
                if (_traditionalChinese) output = format.Traditional(masked);
                if (_debug) XuaLogger.AutoTranslator.Debug($"Sakura: {_modelType}, {source.Length} -> {output.Length} chars, {timer.ElapsedMilliseconds} ms, retries={attempt}");
                context.Complete(output);
                yield break;
            }
        }
    }
}
