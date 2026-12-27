using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo
{
    // Read-only tools extend the current menu. Only the validated final reply can play anything.
    internal sealed class LovePlusVideoMotionTools
    {
        readonly LovePlusAiChatSettings settings;
        readonly int budget;
        readonly Func<JObject, CancellationToken, Task<JObject>> send;
        bool unsupported;

        internal LovePlusVideoMotionTools(LovePlusAiChatSettings chat, int budgetK,
            Func<JObject, CancellationToken, Task<JObject>> transport = null)
        {
            settings = chat;
            budget = budgetK;
            send = transport ?? Post;
        }

        async Task<JObject> Post(JObject body, CancellationToken token)
        {
            var bytes = await LovePlusAiHttp.Post(settings.base_url.TrimEnd('/') + "/chat/completions", body,
                LovePlusAiHttp.Bearer(settings.api_key), token, 80);
            token.ThrowIfCancellationRequested();
            return JObject.Parse(Encoding.UTF8.GetString(bytes));
        }

        internal async Task<LovePlusAiReply> Reply(IReadOnlyList<LovePlusAiMessage> messages,
            LovePlusContextTrace trace, LovePlusDialogueMotions menu, ILovePlusAiChat fallback, CancellationToken token)
        {
            if (unsupported || menu == null || menu.Count == 0) return await fallback.ReplyAsync(messages, token);
            var tools = new JArray(
                LovePlusAlpDirector.Tool("search_motions", "只在当前动作不合适时按关键词查询本镜头可用的原生动作",
                    LovePlusDialogueMotions.SearchParameters()),
                LovePlusAlpDirector.Tool("inspect_motion", "确认本轮已列出的动作细节",
                    new JObject { ["id"] = new JObject { ["type"]="string", ["description"]="motion_四位编号" } }, "id"));
            var body = LovePlusOpenAiChat.BuildRequest(settings, messages);
            var exchange = (JArray)body["messages"];
            var system = (string)exchange[0]["content"];
            exchange[0]["content"] = system + "\n候选合适时直接回复，无需查询。必要时最多查询两轮，结果也可选。最终仍只回复要求的JSON。";
            body.Remove("response_format");
            body["tools"] = tools;
            body["tool_choice"] = "auto";
            for (int i = 0; i < 3; i++)
            {
                token.ThrowIfCancellationRequested();
                if (i == 2)
                {
                    body.Remove("tools");
                    body.Remove("tool_choice");
                    if (settings.json_output) body["response_format"] = new JObject { ["type"]="json_object" };
                    exchange[0]["content"] = system + "\n请直接从本轮候选和查询结果中选择，返回JSON。";
                }
                if (!LovePlusCompanionContext.Fit(exchange, body["tools"] as JArray, budget, false, trace)) break;
                try
                {
                    var response = await send(body, token);
                    token.ThrowIfCancellationRequested();
                    var choice = response["choices"]?[0];
                    if (!(choice?["message"] is JObject answer)) break;
                    if ((string)choice["finish_reason"] == "stop" && !(answer["tool_calls"] is JArray { Count: > 0 }))
                        return LovePlusAiReply.Parse((string)answer["content"]);
                    if (i == 2 || !(answer["tool_calls"] is JArray requests) || requests.Count == 0 || requests.Count > 4) break;
                    var ids = new HashSet<string>();
                    exchange.Add(answer);
                    foreach (var call in requests)
                    {
                        var id = (string)call["id"];
                        if (string.IsNullOrEmpty(id) || !ids.Add(id)) throw new FormatException();
                        string result = menu.Query((string)call["function"]?["name"], (string)call["function"]?["arguments"]);
                        exchange.Add(new JObject { ["role"]="tool", ["tool_call_id"]=id, ["content"]=result });
                    }
                }
                catch (LovePlusAiServiceException e) when (e.Message.Contains("HTTP 400") || e.Message.Contains("HTTP 422"))
                {
                    unsupported = true;
                    break;
                }
                catch (Exception e) when (e is JsonException || e is FormatException) { break; }
            }
            // Do not reintroduce a history pair already omitted to fit the tool schema.
            token.ThrowIfCancellationRequested();
            var plain = new List<LovePlusAiMessage> { new("system", system) };
            for (int i = 1; i < exchange.Count && exchange[i]["tool_calls"] == null; i++)
                plain.Add(new LovePlusAiMessage((string)exchange[i]["role"], (string)exchange[i]["content"]));
            return await fallback.ReplyAsync(plain, token);
        }
    }
}
