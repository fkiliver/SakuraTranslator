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

        private enum ReplyFailure { Invalid, Incomplete, Truncated }

        private string ParseReply(string body, int budget, out ReplyFailure failure)
        {
            failure = ReplyFailure.Invalid;
            if (string.IsNullOrEmpty(body) || !body.TrimEnd().EndsWith("}")) return null;
            JSONNode root;
            try { root = JSON.Parse(body); }
            catch (System.Exception) { return null; }
            if (root == null || !root.IsObject) return null;
            if (_useResponses)
            {
                // Only a declared budget limit is retryable. A refusal or provider error is final.
                if (root["status"].Value == "incomplete")
                {
                    failure = (root["error"] == null || root["error"].IsNull) && root["incomplete_details"].IsObject &&
                        root["incomplete_details"]["reason"].Value == "max_output_tokens"
                        ? ReplyFailure.Truncated : ReplyFailure.Incomplete;
                    return null;
                }
                var text = ReadResponseText(root);
                return IsPlainText(text) ? text : null;
            }
            if (!root["choices"].IsArray || root["choices"].Count == 0) return null;
            var choice = root["choices"][0];
            if (choice == null || !choice.IsObject || !choice["message"].IsObject) return null;
            var content = choice["message"]["content"];
            if (content == null || !content.IsString) return null;
            // SimpleJSON exposes JSON null as the text "null". Keep actual strings distinct.
            var reasonNode = choice["finish_reason"];
            var reason = reasonNode == null || reasonNode.IsNull ? null : reasonNode.Value;
            if (!string.IsNullOrEmpty(reason) && reason != "stop" && reason != "eos" && reason != "length") return null;
            if (reason == "length" || (string.IsNullOrEmpty(reason) && root["usage"].IsObject &&
                root["usage"]["completion_tokens"].AsInt >= budget))
            {
                failure = ReplyFailure.Truncated;
                return null;
            }
            return IsPlainText(content.Value) ? content.Value : null;
        }

        public IEnumerator Translate(ITranslationContext context)
        {
            var source = context.UntranslatedText;
            // CJK ideographs alone cannot identify a language. Only bypass a literal, opted-in
            // label. A matching menu never participates in history, script rewriting or conversion.
            if (_keepOriginal.Count != 0 && _keepOriginal.Contains(source.Trim()))
            {
                _dialogue.Begin(source, System.DateTime.UtcNow, observeOnly: true);
                context.Complete(source);
                yield break;
            }
            var timer = Stopwatch.StartNew();
            var format = new GameText(source, _protectGameText, _dict, _fullDictStr);
            if (format.Broken)
            {
                context.Fail("Sakura: Unclosed game expression or backtick. Check the source text.");
                yield break;
            }
            var turn = _dialogue.Begin(source, System.DateTime.UtcNow, format.Parts);
            var notes = _storyNotes == null || format.Local ? null : _storyNotes.Select(source, format.Parts);
            for (int attempt = 0; ; attempt++)
            {
                if (format.Local)
                {
                    string local = format.Request;
                    if (format.TryRestore(ref local, out var localMasked))
                    {
                        _dialogue.Complete(turn, local, format.RestoredParts);
                        context.Complete(_traditionalChinese ? format.Traditional(localMasked) : local);
                    }
                    else context.Fail("Sakura: Game text mismatch in local glossary.");
                    yield break;
                }
                var requestText = format.Request;
                var json = MakeRequestJson(requestText, format.Hints, turn.Previous, attempt * 0.2, notes);
                var remaining = _timeoutSeconds * 1000 - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    context.Fail("Sakura: " + ChatRequest.TimeoutMessage);
                    yield break;
                }
                var request = new ChatRequest(_endpoint, _apiKey, json, remaining);
                while (!request.Done)
                {
                    // Bound the entire turn even if the network worker is queued or abort is slow.
                    if (timer.ElapsedMilliseconds >= _timeoutSeconds * 1000L)
                    {
                        context.Fail("Sakura: " + ChatRequest.TimeoutMessage);
                        yield break;
                    }
                    yield return null;
                }
                if (request.Error != null)
                {
                    context.Fail("Sakura: " + request.Error);
                    yield break;
                }
                var output = ParseReply(request.Response, GetMaxTokens(requestText), out var failure);
                if (output != null) output = TranslationHelper.FixTranslationEnd(source, output);
                if (failure == ReplyFailure.Truncated || (output != null && output.Trim().Length == 0))
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES) continue;
                    context.Fail(_useResponses ? "Sakura: Responses incomplete. Check the token budget including reasoning."
                        : "Sakura: truncated or empty translation. Increase the token budget.");
                    yield break;
                }
                if (output == null)
                {
                    context.Fail(!_useResponses
                        ? "Sakura: expected plain choices[0].message.content. Use /v1/chat/completions without streaming or thinking tags."
                        : failure == ReplyFailure.Incomplete ? "Sakura: Responses incomplete. Check the provider's status."
                        : "Sakura: expected plain Responses output_text. Check ApiProtocol and Endpoint.");
                    yield break;
                }
                if (!format.TryRestore(ref output, out var masked))
                {
                    if (_fixDegeneration && attempt < DEGENERATION_MAX_RETRIES)
                    {
                        format.Prepare(true);
                        continue;
                    }
                    context.Fail(format.RuleMismatch || format.GuardedRules
                        ? "Sakura: Numeric rule mismatch. Check inclusive bounds, ranges, ratios, signs and percentages."
                        : "Sakura: Game text mismatch. Check placeholders, rich text tags and line breaks.");
                    yield break;
                }
                _dialogue.Complete(turn, output, format.RestoredParts);
                if (_traditionalChinese) output = format.Traditional(masked);
                if (_debug) XuaLogger.AutoTranslator.Debug($"Sakura: {_modelType}, {source.Length} -> {output.Length} chars, {timer.ElapsedMilliseconds} ms, retries={attempt}");
                context.Complete(output);
                yield break;
            }
        }
    }
}
