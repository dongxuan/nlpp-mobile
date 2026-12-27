using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo.Editor
{
    internal static class LovePlusAlpSmoke
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly Type Director = typeof(LovePlusAiChatSettings).Assembly.GetType("LovePlus.Demo.LovePlusAlpDirector", true);
        static readonly string[] Actions = { "hold", "nod" };

        static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("ALP: " + label);
        }

        static T Read<T>(object instance, string name) =>
            (T)instance.GetType().GetField(name, Instance).GetValue(instance);

        static object Turn(object director, bool spontaneous = false, CancellationToken token = default)
        {
            var messages = new JArray(new JObject { ["role"] = "system", ["content"] = "fixture" });
            var state = new JObject { ["activity"] = "reading" };
            var task = (Task)Director.GetMethod("Run", Instance).Invoke(director,
                new object[] { messages, state, Actions, spontaneous, null, token });
            Require(task.IsCompleted, "offline transport completes on the calling thread");
            task.GetAwaiter().GetResult();
            return task.GetType().GetProperty("Result").GetValue(task);
        }

        static object Create(Func<JObject, CancellationToken, Task<JObject>> send) =>
            Activator.CreateInstance(Director, Instance, null,
                new object[] { new LovePlusAiChatSettings { model = "offline" }, true, send }, null);

        static JObject Response(JObject message) => new()
        {
            ["choices"] = new JArray(new JObject { ["message"] = message }),
            ["usage"] = new JObject { ["total_tokens"] = 17 }
        };

        static JObject Call(string id, string name, JObject arguments = null) => new()
        {
            ["id"] = id,
            ["type"] = "function",
            ["function"] = new JObject
            {
                ["name"] = name,
                ["arguments"] = arguments?.ToString(Formatting.None) ?? "{}"
            }
        };

        static JObject Calls(params JObject[] calls) =>
            Response(new JObject { ["role"] = "assistant", ["tool_calls"] = new JArray(calls) });

        static JObject Content(string content) => Response(new JObject { ["role"] = "assistant", ["content"] = content });

        static JObject Sequence(string text, string action) => new()
        {
            ["text_zh"] = text,
            ["steps"] = new JArray(new JObject { ["action"] = action, ["gaze"] = "player", ["expression"] = "smile" })
        };

        static void Tools()
        {
            var replies = new Queue<JObject>(new[]
            {
                Calls(Call("state", "get_current_state"), Call("actions", "search_actions")),
                Calls(Call("invalid", "play_sequence", Sequence("挥手", "wave"))),
                Calls(Call("valid", "play_sequence", Sequence("嗯", "nod")))
            });
            var requests = new List<JObject>();
            var director = Create((body, _) =>
            {
                requests.Add(body);
                return Task.FromResult(replies.Dequeue());
            });
            var field = Director.GetField("Profile", Instance);
            var profile = Activator.CreateInstance(field.FieldType);
            field.FieldType.GetField("promptText").SetValue(profile, "额外提示");
            field.SetValue(director, profile);
            var result = Turn(director);
            foreach (var request in requests)
            {
                var content = (string)request["messages"][0]["content"];
                Require(content.EndsWith("\n\n额外提示") &&
                    content.IndexOf("额外提示", StringComparison.Ordinal) == content.LastIndexOf("额外提示", StringComparison.Ordinal),
                    "custom text follows action rules exactly once on tool calls and retries");
            }
            var queryResults = (JArray)requests[1]["messages"];
            Require((string)queryResults[2]["tool_call_id"] == "state" &&
                (string)JObject.Parse((string)queryResults[2]["content"])["activity"] == "reading" &&
                (string)queryResults[3]["tool_call_id"] == "actions" &&
                ((string)queryResults[3]["content"]).Contains("hold、nod"), "query results retain IDs and current context");
            var retry = (JArray)requests[2]["messages"];
            Require((string)retry[5]["tool_call_id"] == "invalid" &&
                ((string)retry[5]["content"]).Contains("序列无效"), "unavailable action returns a tool error");
            var steps = Read<Array>(result, "Steps");
            Require(steps.Length == 1 && Read<string>(steps.GetValue(0), "Action") == "nod" &&
                Read<LovePlusAiReply>(result, "Reply").text == "嗯" &&
                Read<int>(result, "Requests") == 3 && Read<int>(result, "Calls") == 4 &&
                Read<int>(result, "Tokens") == 51, "only the valid sequence commits");
        }

        static void Json()
        {
            var silent = Turn(Create((_, _) => Task.FromResult(Calls(Call("quiet", "play_sequence",
                new JObject { ["steps"] = new JArray(), ["text_zh"] = "" })))), spontaneous: true);
            Require(Read<LovePlusAiReply>(silent, "Reply").text == "" &&
                Read<Array>(silent, "Steps").Length == 0, "spontaneous turn may be silent");

            int requests = 0;
            const string fake = "<DSML>play_sequence</DSML>";
            var result = Turn(Create((body, _) =>
            {
                if (++requests == 1) return Task.FromResult(Content(fake));
                Require(body["tools"] == null && (string)body["response_format"]?["type"] == "json_object" &&
                    ((JArray)body["messages"]).Count == 1 && !body.ToString().Contains(fake),
                    "text markup is discarded before JSON retry");
                return Task.FromResult(Content(Sequence("继续读吧", "hold").ToString(Formatting.None)));
            }));
            Require(Read<int>(result, "Calls") == 0 && Read<int>(result, "Requests") == 2 &&
                Read<LovePlusAiReply>(result, "Reply").text == "继续读吧", "JSON retry executes no text tool calls");

            var fallback = Create((body, _) =>
            {
                if (body["tools"] != null) throw new LovePlusAiServiceException("HTTP 400");
                return Task.FromResult(Content(Sequence("好", "hold").ToString(Formatting.None)));
            });
            Require(Read<int>(Turn(fallback), "Requests") == 2 &&
                Read<int>(Turn(fallback), "Requests") == 1, "provider rejection switches future turns to JSON");
        }

        static void DeskTimingAndWorld()
        {
            int reads = 0;
            Func<JObject> world = () => { reads++; return new JObject { ["weather"]="rain" }; };
            var director = Create((body, _) =>
            {
                if (body["tools"] != null) throw new LovePlusAiServiceException("HTTP 422");
                Require(body.ToString().Contains("rain"), "same-turn fallback receives authorized facts");
                var data = Sequence("嗯", "look_up");
                data["steps"][0]["seconds"] = 1.4;
                return Task.FromResult(Content(data.ToString(Formatting.None)));
            });
            var task = (Task)Director.GetMethod("Run", Instance).Invoke(director, new object[] {
                new JArray(new JObject { ["role"]="system", ["content"]="fixture" }), new JObject(),
                new[] { "look_up" }, false, world, CancellationToken.None });
            task.GetAwaiter().GetResult();
            var result = task.GetType().GetProperty("Result").GetValue(task);
            Require(reads == 1 && Read<bool>(result, "CheckedWorld") && !Read<bool>(result, "UsedSequenceTool") &&
                Read<float>(Read<Array>(result, "Steps").GetValue(0), "Seconds") == 4f,
                "desk action has enough lead-in even after fallback");
        }

        static void RepeatedGestures()
        {
            var data = Sequence("好呀", "nod");
            data["steps"] = new JArray(
                new JObject { ["action"]="nod", ["seconds"]=.8 },
                new JObject { ["action"]="nod", ["seconds"]=1.1 },
                new JObject { ["action"]="hold", ["gaze"]="activity", ["seconds"]=999 });
            var accepted = Turn(Create((_, _) => Task.FromResult(Calls(Call("repeat", "play_sequence", data)))));
            var beats = Read<Array>(accepted, "Steps");
            Require(beats.Length == 3 && Read<string>(beats.GetValue(0), "Action") == "nod" &&
                Read<string>(beats.GetValue(1), "Action") == "nod" &&
                Read<float>(beats.GetValue(1), "Seconds") == 1.1f &&
                Read<float>(beats.GetValue(2), "Seconds") == 4f, "repeat retains order and bounded timing");
        }

        static void Personality()
        {
            object ReadPause(string key, string value)
            {
                var beat = new JObject { ["action"] = "hold" };
                if (key != null) beat[key] = value;
                var data = new JObject { ["text_zh"]="嗯", ["impression"]="warm", ["steps"]=new JArray(beat) };
                var director = Create((body, _) =>
                {
                    var schemas = (JArray)body["tools"];
                    Require(schemas.Count > 0 && schemas.All(t => t.ToString().Contains("impression") ==
                        ((string)t["function"]["name"] == "play_sequence")) &&
                        body["messages"].ToString().Contains("impression"), "authorized sequence protocol");
                    return Task.FromResult(Calls(Call("reaction", "play_sequence", data)));
                });
                Director.GetField("Impressions", Instance).SetValue(director, true);
                var turn = Turn(director);
                Require(Read<LovePlusAiReply>(turn, "Reply").impression == "warm", "allowed sequence event");
                Director.GetMethod("FillPause", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { turn, LovePlusAiMoodState.Happy, Actions });
                return Read<Array>(turn, "Steps").GetValue(0);
            }
            var fallback = ReadPause(null, null);
            Require(Read<string>(fallback, "Action") == "nod" && Read<string>(fallback, "Gaze") == "player" &&
                Read<string>(fallback, "Face") == "smile", "gentle available fallback");
            var original = ReadPause("expression", "shy");
            Require(Read<string>(original, "Action") == "hold" && Read<string>(original, "Face") == "shy" &&
                Read<string>(ReadPause("gaze", "activity"), "Gaze") == "activity", "no overriding chosen expression or gaze");
        }

        static void Cancellation()
        {
            using var cancel = new CancellationTokenSource();
            int requests = 0;
            try
            {
                Turn(Create((_, token) =>
                {
                    Require(token == cancel.Token, "transport receives turn token");
                    requests++;
                    cancel.Cancel();
                    return Task.FromResult(Calls(Call("late", "play_sequence", Sequence("迟到", "nod"))));
                }), token: cancel.Token);
            }
            catch (OperationCanceledException)
            {
                Require(requests == 1, "a cancelled turn stops after the outstanding request");
                return;
            }
            throw new InvalidOperationException("ALP: cancelled turn accepted a late result");
        }

        internal static void Run()
        {
            Tools();
            Json();
            DeskTimingAndWorld();
            RepeatedGestures();
            Personality();
            Cancellation();
            UnityEngine.Debug.Log("ALP_SMOKE_OK");
        }
    }
}
