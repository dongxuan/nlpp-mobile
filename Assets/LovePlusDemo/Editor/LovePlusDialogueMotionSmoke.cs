using System;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusDialogueMotionSmoke
    {
        public static void Run()
        {
            const int pageSize = 8;
            const uint seatedAnchor = 795;
            const uint unknownAnchor = uint.MaxValue;
            var videoOffers = 0;
            var seatedOffers = 0;
            for (var girl = 0; girl < 3; girl++)
            for (var variant = 0; variant < 3; variant++)
            {
                var label = $"girl={girl} variant={variant}";
                var video = NewSearch(girl, variant, null);
                Need(video.Count >= 2 * pageSize, $"Too few video motions for {label}.");
                Need(string.IsNullOrEmpty(video.Inspect(FormatId(315))) && !video.Allows(315, variant, null),
                    $"An unoffered motion was accessible for {label}.");

                var firstPage = video.Offer("", "", pageSize);
                var secondPage = video.Offer("", "", pageSize, pageSize);
                Need(firstPage.Count == pageSize && secondPage.Count == pageSize,
                    $"Could not retrieve two full video pages for {label}.");
                Need(!firstPage.Keys.Intersect(secondPage.Keys).Any(), $"Video pages overlap for {label}.");
                foreach (var id in firstPage.Keys.Concat(secondPage.Keys))
                {
                    Need(!string.IsNullOrEmpty(video.Inspect(FormatId(id))), $"Missing inspection for {label} id={id}.");
                    Need(video.Allows(id, variant, null), $"Video offer was rejected for {label} id={id}.");
                    Need(!video.Allows(id, (variant + 1) % 3, null), $"Offer survived variant change for {label} id={id}.");
                    Need(!video.Allows(id, variant, seatedAnchor), $"Standing offer allowed while seated for {label} id={id}.");
                    Need(!video.Allows(id, variant, unknownAnchor), $"Offer allowed with unknown posture for {label} id={id}.");
                }
                videoOffers += firstPage.Count + secondPage.Count;

                var seated = NewSearch(girl, variant, seatedAnchor);
                var seatedPage = seated.Offer("", "", pageSize);
                Need(seated.Count > 0 && seatedPage.Count > 0, $"No seated companion offers for {label}.");
                foreach (var id in seatedPage.Keys)
                {
                    Need(seated.Allows(id, variant, seatedAnchor), $"Seated offer was rejected for {label} id={id}.");
                    Need(!seated.Allows(id, variant, null), $"Seated offer allowed in video for {label} id={id}.");
                }
                var standingSearch = seated.Offer("起身站立", "", pageSize);
                Need(!seatedPage.ContainsKey(1159) && !standingSearch.ContainsKey(1159)
                    && !seated.Allows(1159, variant, seatedAnchor),
                    $"Seated companion offered an animation that ends standing for {label}.");
                seatedOffers += seatedPage.Count;
            }

            var side = NewSearch(0, 0, 577);
            var sidePage = side.Offer("", "", 1400);
            Need(!sidePage.ContainsKey(1283) && !sidePage.ContainsKey(85) &&
                sidePage.ContainsKey(179) && sidePage.ContainsKey(137),
                "Side camera lost the seated look or admitted a forward-facing clip.");
            var front = NewSearch(0, 0, 1283);
            Need(!front.Offer("", "", 1400).ContainsKey(179), "Sideways seat accepted in front view.");

            // Cross-check accept/reject against actual per-frame head pitch, including a
            // bow with only 6.9 cm lateral and 1.2 cm vertical displacement.
            var floor = NewSearch(0, 0, 621);
            var allFloor = floor.Offer("", "", 1400);
            foreach (uint id in new uint[] { 621, 623, 816 })
                Need(!LovePlusDialogueMotions.Framed(0, 0, id) && !allFloor.ContainsKey(id),
                    $"Deep bow {id} reached close-up.");
            Need(allFloor.ContainsKey(818) && floor.Allows(818, 0, 621) && !floor.Allows(818, 0, 623),
                "Safe chin gesture unavailable or reused after the activity changed.");
            foreach (var request in new[] { "先举手，然后双手叉腰", "Raise one hand high then put both hands on your hips." })
            {
                var pair = NewSearch(0, 0, null).OfferTurn(request, "shy");
                Need(pair.Count <= 18 && pair.ContainsKey(51) && pair.Values.Any(v => v.Contains("双手叉腰")),
                    "Both parts of a two-gesture request should be in the initial menu.");
            }
            var videoSearch = NewSearch(0, 0, null);
            var cheekOffers = videoSearch.Offer("捧脸", "", pageSize);
            Need(cheekOffers.Keys.Any(id => videoSearch.Inspect(FormatId(id)).Contains("颊")),
                "Searching for 捧脸 did not find a cheek gesture.");

            var unknown = NewSearch(0, 0, unknownAnchor);
            Need(unknown.Count == 0 && unknown.Offer("", "").Count == 0, "An unknown posture offered motions.");

            uint? unavailableId = null;
            var filtered = new LovePlusDialogueMotions(0, 0, null, Array.Empty<string>(), id => id != unavailableId);
            var initial = filtered.Offer("", "", 1);
            Need(initial.Count == 1, "Playable video search returned no motions.");
            unavailableId = initial.Keys.Single();
            Need(!filtered.Allows(unavailableId.Value, 0, null), "An offered motion could not be played but was allowed.");
            var unavailable = new LovePlusDialogueMotions(0, 0, null, Array.Empty<string>(), _ => false);
            Need(unavailable.Offer("", "").Count == 0, "Search offered unplayable motions.");

            var gaze = new LovePlus.Models.LovePlusNativeGazeState();
            gaze.SetDirection(4);
            gaze.SetHead(true, 100);
            gaze.DialogueLook = true;
            Need(gaze.LookAtCamera && gaze.LookTargetAvailable && gaze.LookMode.Item1 == 18 &&
                !gaze.HeadEnabled && !gaze.EyesTargetAvailable && gaze.OverrideEyeMode == 4, "Script gaze overwritten.");
            gaze.AdvanceDelays(101);
            gaze.SetDirection(6);
            gaze.DialogueLook = null;
            Need(gaze.LookAtCamera && !gaze.LookTargetAvailable && gaze.LookMode.Item1 == 6,
                "Date stole a delayed script look or rolled back its current direction.");
            Need(LovePlusAiReply.Parse(new JObject { ["text_zh"]="嗯", ["text_ja"]="うん", ["gaze"]="elsewhere" }
                .ToString()).gaze == null, "Invalid gaze accepted.");
            Transport();
            Debug.Log($"LOVEPLUS_DIALOGUE_MOTION_OK slots=9 video={videoOffers} seated={seatedOffers}");
        }

        private static LovePlusDialogueMotions NewSearch(int girl, int variant, uint? anchor)
        {
            return new LovePlusDialogueMotions(girl, variant, anchor, Array.Empty<string>(), _ => true);
        }

        private static string FormatId(uint id)
        {
            return LovePlus.AI.LovePlusAiPerformanceCatalog.MotionId(id);
        }

        static JObject Call(string name, JObject parameters) => new()
        {
            ["choices"] = new JArray(new JObject { ["finish_reason"] = "tool_calls",
                ["message"] = new JObject { ["role"] = "assistant", ["tool_calls"] = new JArray(
                    new JObject { ["id"]="call_"+name, ["type"]="function", ["function"]=new JObject {
                        ["name"]=name, ["arguments"]=parameters.ToString() } }) } })
        };

        static JObject Answer(string id) => new()
        {
            ["choices"] = new JArray(new JObject { ["finish_reason"]="stop",
                ["message"]=new JObject { ["role"]="assistant", ["content"]=new JObject {
                    ["text_zh"]="好呀。", ["text_ja"]="はい。", ["motion"]=id, ["expression"]="smile"
                }.ToString() } })
        };

        static void Transport()
        {
            var settings = new LovePlusAiChatSettings { model="test" };
            var catalog = LovePlusAiPerformanceCatalog.Load(
                LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiPerformanceCatalog").text);
            var offline = new LovePlusAiOfflineChat();
            using var room = new LovePlusAiConversation(new LovePlusAiContext(0, 0, "", "", catalog), offline);
            var menu = NewSearch(0, 0, null);
            menu.Offer("问好", "", 1);
            room.MotionMenu = _ => menu.Offered;
            room.SharedMessages = (prompt, line, clock, trace) => new JArray(
                LovePlusAlpDirector.Message("system",prompt), LovePlusAlpDirector.Message("user",line));
            int calls = 0;
            string chosen = null;
            var tools = new LovePlusVideoMotionTools(settings, 128, (body, token) =>
            {
                var messages = (JArray)body["messages"];
                if (++calls == 1)
                {
                    Need(body["tools"]?.Count() == 2 && messages.Count == 2, "Video menu schema.");
                    return Task.FromResult(Call("search_motions", new JObject { ["query"]="双手捧脸" }));
                }
                var label = (string)messages.Last["content"];
                Need((string)messages.Last["role"] == "tool" && label.Contains("颊"), "Video tool output.");
                if (calls == 2)
                {
                    chosen = label.Split(' ')[0];
                    return Task.FromResult(Call("inspect_motion", new JObject { ["id"]=chosen }));
                }
                Need(body["tools"] == null && calls == 3, "Search round cap.");
                return Task.FromResult(Answer(chosen));
            });
            room.RoomReply = (messages, trace, token) => tools.Reply(messages, trace, menu, offline, token);
            var reply = room.SendAsync("你好", DateTime.Now).GetAwaiter().GetResult();
            Need(reply.motion == chosen && calls == 3, "New search result rejected.");
            room.RoomReply = (messages, trace, token) => Task.FromResult(LovePlusAiReply.Parse(
                (string)Answer("motion_1159")["choices"][0]["message"]["content"]));
            Need(room.SendAsync("动作1159", DateTime.Now).GetAwaiter().GetResult().motion == "idle",
                "Unsafe selector escaped the video menu.");
            room.MotionMenu = q => NewSearch(0, 0, null).OfferTurn(q, "");
            string secondary = "motion_0020";
            room.RoomReply = (messages, trace, token) => {
                Need(messages[0].content.Contains("secondary_motion") && messages[0].content.Contains("按顺序"),
                    "Two-gesture guidance missing.");
                return Task.FromResult(new LovePlusAiReply { text = "嗯。", text_ja = "うん。",
                    expression = "smile", motion = "motion_0051", secondary_motion = secondary });
            };
            LovePlusAiReply SendPair() => room.SendAsync("先举手，然后双手叉腰", DateTime.Now).GetAwaiter().GetResult();
            Need(SendPair().secondary_motion == secondary, "Short reply lost a valid second gesture.");
            secondary = "motion_0051";
            Need(SendPair().SecondaryStatus == "duplicate", "Duplicate was not rejected.");
            secondary = "motion_0621";
            Need(SendPair().SecondaryStatus == "unavailable", "Unsafe second gesture was accepted.");
            var seated = NewSearch(0, 0, 795);
            seated.Offer("", "", 1);
            var director = new LovePlusAlpDirector(settings, true, (body, token) =>
            {
                var messages = (JArray)body["messages"];
                if (messages.Count == 2) return Task.FromResult(Call("search_actions", new JObject { ["query"]="低头" }));
                string id = ((string)messages.Last["content"]).Split(' ')[0];
                Need(body["tools"].ToString().Contains(id), "ALP action missing from the next schema.");
                return Task.FromResult(Call("play_sequence", new JObject { ["text_zh"]="好呀。", ["text_ja"]="はい。",
                    ["steps"]=new JArray(new JObject { ["action"]=id }) }));
            }) { Menu=seated };
            var result = director.Run(new JArray(LovePlusAlpDirector.Message("system","test"),
                LovePlusAlpDirector.Message("user","你好")), new JObject(), new[]{"hold"}, false, null, default)
                .GetAwaiter().GetResult();
            Need(result.UsedSequenceTool && result.Requests == 2 && result.Steps[0].Action.StartsWith("motion_"),
                "ALP search-to-play failed.");
            Debug.Log("LOVEPLUS_MOTION_TOOLS_OK video=3 alp=2");
        }

        private static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
