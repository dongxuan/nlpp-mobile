using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo
{
    // One turn is a transaction. Read-only calls may be repeated, presentation is
    // committed once by the current L+ host, never by the network continuation.
    internal sealed class LovePlusAlpDirector
    {
        internal sealed class Beat
        {
            internal string Action, Gaze, Face;
            internal float Seconds;
        }

        internal sealed class Turn
        {
            internal LovePlusAiReply Reply;
            internal Beat[] Steps;
            internal string Plan;
            internal int Next;
            internal int Requests, Tokens, Calls;
            internal bool CheckedWorld, UsedSequenceTool;
        }

        internal static readonly Dictionary<string, uint> Faces = new()
        {
            ["neutral"] = 0, ["smile"] = 5, ["playful"] = 22, ["gentle"] = 21,
            ["curious"] = 40, ["sulky"] = 2, ["shy"] = 10, ["blush"] = 12
        };
        internal static readonly Dictionary<string, uint> BodyMotions = new()
        {
            ["wave"] = 941, ["fold_arms"] = 641, ["lean_head"] = 637, ["lean_side"] = 642, ["turn_head"] = 651,
            ["look_up"] = 795, ["ponder"] = 951, ["rest_hand"] = 952, ["raise_hands"] = 631
        };
        internal const int MaxSteps = 8;

        // Native clips have a lead-in. At the desk, a 1.4 s look_up ended
        // before the head came up. Keep short additive gestures independent.
        static float MinSeconds(string action) => action switch
        {
            "look_up" or "ponder" => 4f,
            "wave" or "lean_head" or "lean_side" or "raise_hands" or "rest_hand" or "fold_arms" => 2.6f,
            "turn_head" => 1.2f,
            _ => .45f
        };
        internal bool JsonOnly { get; private set; }
        readonly LovePlusAiChatSettings chat;
        readonly Func<JObject, CancellationToken, Task<JObject>> send;

        internal LovePlusAlpDirector(LovePlusAiChatSettings settings, bool tools,
            Func<JObject, CancellationToken, Task<JObject>> transport = null)
        {
            chat = settings;
            JsonOnly = !tools;
            send = transport ?? Post;
        }

        async Task<JObject> Post(JObject body, CancellationToken token)
        {
            var data = await LovePlusAiHttp.Post(chat.base_url.TrimEnd('/') + "/chat/completions", body,
                LovePlusAiHttp.Bearer(chat.api_key), token, 80);
            token.ThrowIfCancellationRequested();
            return JObject.Parse(Encoding.UTF8.GetString(data));
        }

        static JObject Text(string info) => new() { ["type"] = "string", ["description"] = info };
        static JObject Options(IEnumerable<string> values) =>
            new() { ["type"] = "string", ["enum"] = new JArray(values) };

        internal static JObject Tool(string name, string description, JObject properties, params string[] required) =>
            new() { ["type"] = "function", ["function"] = new JObject {
                ["name"] = name, ["description"] = description,
                ["parameters"] = new JObject { ["type"] = "object", ["properties"] = properties,
                    ["required"] = new JArray(required), ["additionalProperties"] = false }
            } };

        static JArray Schema(string[] actions, bool world, bool impressions)
        {
            var schema = new JArray {
                Tool("get_current_state", "查看当前活动、心情和相处状态", new JObject()),
                Tool("search_actions", "列出本姿势可以连续做的动作、视线与表情", new JObject()),
                Tool("play_sequence", "最后单独调用一次。安排自己的动作并同时回复。自动陪伴可安静不说话。", new JObject {
                    ["steps"] = new JObject { ["type"] = "array", ["maxItems"] = MaxSteps,
                        ["items"] = new JObject { ["type"] = "object", ["properties"] = new JObject {
                            ["action"] = Options(actions), ["gaze"] = Options(new[]{"player","activity","keep"}),
                            ["expression"] = Options(Faces.Keys),
                            ["seconds"] = new JObject { ["type"] = "number", ["minimum"] = .45, ["maximum"] = 4 }
                        }, ["required"] = new JArray("action"), ["additionalProperties"] = false } },
                    ["text_zh"] = Text("自然的短句，安静时为空"), ["text_ja"] = Text("同义日语"),
                    ["mood"] = Text("当前心情"), ["mood_intensity"] = new JObject { ["type"]="number" },
                    ["memory_note"] = Text("只记玩家明确说出的新事实"),
                    ["next_seconds"] = new JObject { ["type"]="integer", ["minimum"]=30, ["maximum"]=1800 },
                    ["plan"] = Text("接下来想做的一件事，不超过60字")
                }, "steps", "text_zh")
            };
            if (impressions)
                schema.Last["function"]["parameters"]["properties"]["impression"] = Text("他本轮新说的事，按约定标签填写");
            if (world) schema.Add(Tool("check_world", "查游戏里获准查看的天气、新闻、日程与场所", new JObject()));
            return schema;
        }

        static string Clean(JObject obj, string field, string fallback, int limit)
        {
            if (obj[field] == null || obj[field].Type == JTokenType.Null) return fallback;
            if (obj[field].Type != JTokenType.String) throw new FormatException();
            string text = ((string)obj[field]).Trim();
            if (text.Length > limit || text.IndexOf("DSML", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.Contains("<") || text.Contains(">") || text.Contains("tool_calls") ||
                text.Contains("play_sequence") || text.StartsWith("{")) throw new FormatException();
            return text;
        }

        static float Number(JObject data, string key, float fallback, float min, float max)
        {
            var value = data[key];
            if (value == null || value.Type == JTokenType.Null) return fallback;
            if (value.Type != JTokenType.Integer && value.Type != JTokenType.Float) throw new FormatException();
            var f = (float)value;
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new FormatException();
            return Math.Min(max, Math.Max(min, f));
        }

        internal static Turn Parse(JObject data, string[] actions, bool spontaneous)
        {
            var zh = Clean(data, "text_zh", "", 400);
            if (zh.Length == 0 && (!spontaneous || data["text_zh"]?.Type != JTokenType.String)) throw new FormatException();
            var ja = Clean(data, "text_ja", "", 400);
            var steps = data["steps"] as JArray;
            if (data["steps"] != null && steps == null || steps?.Count > MaxSteps) throw new FormatException();
            if (steps == null || steps.Count == 0)
            {
                steps = new JArray();
                if (zh.Length > 0) steps.Add(new JObject { ["action"]="hold", ["gaze"]="player",
                    ["expression"]=Clean(data, "expression", "neutral", 16), ["seconds"]=2 });
            }
            var beats = new List<Beat>();
            foreach (var step in steps)
            {
                if (!(step is JObject part) || part.Properties().Any(p =>
                    p.Name != "action" && p.Name != "expression" && p.Name != "gaze" && p.Name != "seconds"))
                    throw new FormatException();
                var action = Clean(part, "action", "", 24);
                var gaze = Clean(part, "gaze", "keep", 12);
                var face = Clean(part, "expression", null, 16);
                if (!actions.Contains(action) || (gaze != "player" && gaze != "activity" && gaze != "keep") ||
                    (face != null && !Faces.ContainsKey(face))) throw new FormatException();
                beats.Add(new Beat { Action = action, Gaze = gaze, Face = face,
                    Seconds = Number(part, "seconds", Math.Max(MinSeconds(action), 1.25f), MinSeconds(action), 4) });
            }
            return new Turn { Steps = beats.ToArray(), Reply = new LovePlusAiReply {
                text = zh, text_ja = ja, expression = beats.FirstOrDefault()?.Face ?? "neutral",
                mood = LovePlusAiMoodState.NormalizeMood(Clean(data, "mood", null, 32)),
                impression = spontaneous ? null : LovePlusCompanionImpression.Read(data["impression"]),
                mood_intensity = Number(data, "mood_intensity", .55f, .1f, 1),
                memory_note = spontaneous ? null : Clean(data, "memory_note", null, 80)
            }, Plan = Clean(data, "plan", "", 80), Next = (int)Number(data, "next_seconds", 105, 30, 1800) };
        }
        internal static JObject Message(string role, string text) => new() { ["role"]=role, ["content"]=text };

        internal int BudgetK = LovePlusCompanionContext.DefaultK;
        internal bool Impressions;

        internal static void FillPause(Turn turn, string tone, string[] actions)
        {
            if (tone == null || turn.Steps.Length != 1) return;
            var beat = turn.Steps[0];
            if (beat.Action != "hold" || beat.Face != null || beat.Gaze != "keep") return;
            switch (tone)
            {
                case LovePlusAiMoodState.Worried:
                    beat.Face = "gentle"; beat.Gaze = "player";
                    if (actions.Contains("tilt")) beat.Action = "tilt";
                    break;
                case LovePlusAiMoodState.Shy: beat.Face = "shy"; beat.Gaze = "activity"; break;
                case LovePlusAiMoodState.Sulky: beat.Face = "sulky"; beat.Gaze = "activity"; break;
                case LovePlusAiMoodState.Affectionate:
                case LovePlusAiMoodState.Happy:
                    beat.Face = "smile"; beat.Gaze = "player";
                    if (actions.Contains("nod")) beat.Action = "nod";
                    break;
            }
            if (beat.Face != null)
            {
                turn.Reply.expression = beat.Face;
                beat.Seconds = Math.Max(1.25f, beat.Seconds);
            }
        }
        internal LovePlusContextTrace Trace;
        internal LovePlusDialogueMotions Menu;
        internal LovePlusCompanionOptions.Profile Profile;

        internal async Task<Turn> Run(JArray messages, JObject state, string[] actions, bool spontaneous,
            Func<JObject> world, CancellationToken token)
        {
            var motions = Menu;
            var basics = actions;
            void Refresh()
            {
                if (motions != null)
                    actions = basics.Concat(motions.Offered.Keys.Select(LovePlusAiPerformanceCatalog.MotionId)).ToArray();
            }
            Refresh();
            var source = (JArray)messages.DeepClone();
            var exchange = (JArray)source.DeepClone();
            var available = string.Join("、", basics);
            var rules = "可用动作：" + available + "。hold维持，resume回到原活动，nod点头，shake摇头，tilt歪头，" +
                "wave挥手，fold_arms抱臂，lean_head/lean_side/turn_head侧头。只用可用列表的动作，按本次姿势决定，" +
                "look_up抬头，ponder沉思侧头，rest_hand放下手再抬回，raise_hands抬双手。每个动作只做一次，点两次头要写两步nod。" +
                "不可用时坦率回应，不要声称做到了。视线gaze为player看他、activity看回原处、keep保持。" +
                "每步expression可选：" + string.Join("、", Faces.Keys) + "。每步seconds为0.45至4秒。look_up与ponder需要4秒，快速对视请用hold加player视线。";
            var json = "只输出一个json对象，含text_zh、text_ja、mood、mood_intensity、steps、next_seconds、plan。" +
                "steps是至多8步的数组，每步仅含action、gaze、expression、seconds。plan为接下来一件小事，60字内。" +
                "next_seconds是过多久再留意他（30到1800秒）。";
            if (motions?.Offered.Count > 0)
                rules += "\n以下原生动作也可直接填入 action，按语境选用，每个会完整播放。请保持原来的姿势和手边的活动。\n" +
                    LovePlusDialogueMotions.Describe(motions.Offered);
            if (Impressions && !spontaneous) rules += "\n" + LovePlusCompanionImpression.Rule;
            int calls = 0, total = 0;
            bool forceJson = JsonOnly, checkedWorld = false;
            JObject facts = null;
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                token.ThrowIfCancellationRequested();
                bool tools = !forceJson && attempt < 5;
                Refresh();
                var schema = Schema(actions, world != null, Impressions && !spontaneous);
                if (tools && motions?.Count > 0)
                {
                    var search = schema.First(x => (string)x["function"]["name"] == "search_actions");
                    search["function"]["parameters"]["properties"] = LovePlusDialogueMotions.SearchParameters();
                    schema.Add(Tool("inspect_motion", "查看本轮原生动作详情", new JObject { ["id"] = Text("motion_编号") }, "id"));
                }
                var input = (JArray)exchange.DeepClone();
                if (!tools && world != null && state["world"] == null)
                {
                    facts ??= world();
                    checkedWorld = true;
                    input[0]["content"] += "\n游戏资料供参考 " + facts.ToString(Formatting.None);
                }
                input[0]["content"] = (string)input[0]["content"] + "\n" + rules + (tools ?
                    "必要时先查询，最终必须单独调用一次play_sequence提交动作和台词。不要用正文模拟调用。" : json);
                Profile?.ApplyPrompt(input);
                // Account for the actual system rules, tool schema and results on every request.
                int originalSize = input.Count;
                if (!LovePlusCompanionContext.Fit(input, tools ? schema : null, BudgetK, false, Trace, 4096))
                    throw new InvalidOperationException(LovePlusCompanionContext.TooLarge);
                // A retry may change the schema but must not reintroduce omitted pairs.
                for (int i = input.Count; i < originalSize; ++i)
                {
                    source.RemoveAt(1);
                    exchange.RemoveAt(1);
                }
                var body = new JObject { ["model"]=chat.model, ["stream"]=false, ["messages"]=input, ["max_tokens"]=4096 };
                if (tools) { body["tools"]=schema; body["tool_choice"]="auto"; }
                else if (chat.json_output) body["response_format"]=new JObject { ["type"]="json_object" };
                JObject response;
                try { response = await send(body, token); }
                catch (LovePlusAiServiceException e) when (tools && (e.Message.Contains("HTTP 400") || e.Message.Contains("HTTP 422")))
                {
                    forceJson = JsonOnly = true;
                    exchange = (JArray)source.DeepClone();
                    continue;
                }
                token.ThrowIfCancellationRequested();
                total += (int?)response["usage"]?["total_tokens"] ?? 0;
                var choice = response["choices"]?[0];
                if (!(choice?["message"] is JObject answer) || (string)choice["finish_reason"] is "length" or "content_filter")
                    throw new FormatException();
                Turn result = null;
                if (tools && answer["tool_calls"] is JArray requested && requested.Count > 0)
                {
                    if (requested.Count > 4) throw new FormatException();
                    exchange.Add(answer);
                    var ids = new HashSet<string>();
                    foreach (var call in requested)
                    {
                        var id = (string)call["id"];
                        if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) throw new FormatException();
                        var name = (string)call["function"]?["name"];
                        string output = "该操作不可用，请从候选动作中重新选择。";
                        calls++;
                        if (name == "get_current_state") output = state.ToString(Formatting.None);
                        else if (motions?.Count > 0 && (name == "search_actions" || name == "inspect_motion"))
                            output = motions.Query(name, (string)call["function"]?["arguments"]);
                        else if (name == "search_actions") output = rules;
                        else if (name == "check_world" && world != null)
                        {
                            facts ??= world();
                            checkedWorld = true;
                            output = facts.ToString(Formatting.None);
                        }
                        else if (name == "play_sequence" && requested.Count == 1)
                        {
                            try { result = Parse(JObject.Parse((string)call["function"]["arguments"] ?? ""), actions, spontaneous); }
                            catch (Exception e) when (e is FormatException || e is JsonException || e is OverflowException)
                            { output = "序列无效，检查动作、表情和台词。请重新提交。"; }
                        }
                        else if (name == "play_sequence") output = "先看查询结果，再单独提交一次序列。";
                        exchange.Add(new JObject { ["role"]="tool", ["tool_call_id"]=id, ["content"]=output });
                    }
                    if (result == null) continue;
                    result.UsedSequenceTool = true;
                }
                else
                {
                    try { result = Parse(JObject.Parse((string)answer["content"] ?? ""), actions, spontaneous); }
                    catch (Exception e) when ((e is JsonException || e is FormatException || e is OverflowException) && attempt < 5)
                    {
                        // Do not echo malformed text or execute tool markup emitted in the text channel.
                        forceJson = true;
                        exchange = (JArray)source.DeepClone();
                        exchange[0]["content"] += "上次回复格式无效，请只用给定的动作和表情，返回合法JSON。";
                        continue;
                    }
                }
                result.CheckedWorld = checkedWorld;
                result.Requests = attempt; result.Tokens = total; result.Calls = calls;
                return result;
            }
            throw new FormatException();
        }
    }
}
