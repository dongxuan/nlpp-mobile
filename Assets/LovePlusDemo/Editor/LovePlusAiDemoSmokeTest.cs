using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
        private sealed class ControlledChat : ILovePlusAiChat
        {
            public readonly Queue<Task<LovePlusAiReply>> Replies = new Queue<Task<LovePlusAiReply>>();
            public IReadOnlyList<LovePlusAiMessage> Last;
            public Task<LovePlusAiReply> ReplyAsync(IReadOnlyList<LovePlusAiMessage> messages, CancellationToken cancellation)
            { Last = messages; return Replies.Dequeue(); }
        }
        public static async void RunContractsFromCommandLine()
        {
            try
            {
                await SpeechContractsAsync();
                CallTextContracts();
                MoodContracts();
                await PerformanceCatalogContracts();
                WardrobeCatalogContracts();
                DailyRoutineAndMemoryContracts();
                ImmersionSuiteContracts();
                var provider = new LovePlusAiChatSettings { base_url = "http://localhost:1234/v1", model = "another-model",
                    json_output = false, extra_body = JObject.Parse("{\"temperature\":0.4,\"max_completion_tokens\":200}") };
                new LovePlusAiSettings { chat = provider }.Validate();
                var request = LovePlusOpenAiChat.BuildRequest(provider, new[] { new LovePlusAiMessage("user", "test") });
                Need((string)request["model"] == "another-model" && request["thinking"] == null && request["response_format"] == null &&
                    (int)request["max_completion_tokens"] == 200 && request["max_tokens"] == null,
                    "Provider/model/extensions were hardcoded.");
                Need(LovePlusAiReply.Parse("{\"text_ja\":\"はい\",\"text_zh\":\"ok\",\"expression\":\"../../999\"}").expression == "neutral", "Unknown expression accepted.");
                Reject(() => LovePlusAiReply.Parse("{}"));
                Reject(() => LovePlusAiReply.Parse("{\"text_zh\":\"你好\"}"));
                Reject(() => LovePlusAiReply.Parse("{\"text_zh\":\"你好\",\"text_ja\":\" \"}"));
                var bilingual = LovePlusAiReply.Parse("{\"text_zh\":\"早上好\",\"text_ja\":\"おはよう\"}");
                Need(bilingual.text == "早上好" && bilingual.text_ja == "おはよう", "Display and speech texts were mixed.");
                Reject(() => LovePlusAiReply.Parse("{\"text_ja\":\"はい\",\"text_zh\":\" \"}"));
                Reject(() => LovePlusAiReply.Parse(" "));
                Reject(() => LovePlusAiReply.Parse("{\"text_ja\":\"はい\",\"text_zh\":\"" + new string('a', 401) + "\"}"));
                var pcm = LovePlusAiServices.DecodeSpeech("{\"code\":0,\"data\":\"AID/fw==\"}\n{\"code\":20000000}");
                Need(pcm.Length == 2 && pcm[0] == -1f && pcm[1] > .99f, "PCM16 sign or chunks changed.");
                Reject(() => LovePlusAiServices.DecodeSpeech("{\"code\":0,\"data\":\"AID/fw==\"}"));
                Reject(() => LovePlusAiServices.DecodeSpeech("{\"code\":50000000}"));
                Reject(() => LovePlusAiServices.DecodeSpeech("{\"code\":20000000}"));
                Need(LovePlusAiConversation.RequestedExpression("对着我笑一笑") == "smile", "Explicit smile was not resolved.");
                Need(LovePlusAiConversation.RequestedExpression("不要对着我笑一笑") == null &&
                    LovePlusAiConversation.RequestedExpression("她说让我笑一笑") == null, "Conversation/negation triggered an explicit command.");
                Need(LovePlusAiReply.Parse("{\"text_ja\":\"はい\",\"text_zh\":\"ok\",\"motion\":\"../../999\"}").motion == "idle", "Unknown motion accepted.");
                var diagnostics = new LovePlusAiDiagnostics("fixture-private-value");
                diagnostics.Add("request", new { api_key = "other-private-value", content = "fixture-private-value", Authorization = "Bearer secret-value" });
                Need(!diagnostics.Text.Contains("fixture-private-value") && !diagnostics.Text.Contains("other-private-value") &&
                    !diagnostics.Text.Contains("secret-value"), "Diagnostic secrets leaked.");
                for (var i = 0; i < 100; i++) diagnostics.Add("bounded", new string('x', 12000));
                Need(diagnostics.Text.Length < 50000, "Diagnostic session is not bounded.");
                var chat = new ControlledChat();
                var context = new LovePlusAiContext(1, null, "demo", "test player");
                using var conversation = new LovePlusAiConversation(context, chat);
                var late = new TaskCompletionSource<LovePlusAiReply>(); chat.Replies.Enqueue(late.Task);
                var old = conversation.SendAsync("old", DateTime.Now);
                Need(conversation.Busy, "Pending send not owned.");
                var doubleSend = conversation.SendAsync("double", DateTime.Now);
                try { await doubleSend; throw new Exception("Double send accepted."); } catch (InvalidOperationException) { }
                conversation.Cancel();
                chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text_ja = "返事だよ。", text = "new reply", expression = "smile" }));
                await conversation.SendAsync("new", DateTime.Now);
                late.SetResult(new LovePlusAiReply { text_ja = "返事だよ。", text = "stale reply" });
                try { await old; throw new Exception("Retired request published."); } catch (OperationCanceledException) { }
                Need(conversation.HistoryCount == 2 && !conversation.Busy, "Cancelled turn leaked into history.");
                Need(chat.Last[0].content.Contains("小早川凛子") && chat.Last[0].content.Contains("不能换衣服"), "Missing persona or capability limits.");
                var firstFloor = conversation.LastTrace.current;
                for (var i = 0; i < 20; i++)
                {
                    chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text_ja = "返事だよ。", text = "reply" }));
                    await conversation.SendAsync("turn" + i, DateTime.Now);
                }
                Need(conversation.HistoryCount == 24 && chat.Last.Count <= 26, "Conversation budget exceeded.");
                Need(conversation.LastTrace.ordered.Count == 12 && !conversation.LastTrace.ordered.Contains(firstFloor) &&
                    !chat.Last.Any(m => m.content.Contains(firstFloor)), "full context trace leaked or failed to trim");
                conversation.ForgetFloor(conversation.LastTrace.current);
                Need(conversation.HistoryCount == 22, "deleted floor retained in next context");
                var retired = new TaskCompletionSource<LovePlusAiReply>(); chat.Replies.Enqueue(retired.Task);
                var pending = conversation.SendAsync("exit", DateTime.Now); conversation.Dispose();
                retired.SetResult(new LovePlusAiReply { text_ja = "返事だよ。", text = "too late" });
                try { await pending; throw new Exception("Disposed conversation published."); } catch (OperationCanceledException) { }
                Need(conversation.HistoryCount == 0, "Disposed history retained.");
                Debug.Log("LOVEPLUS_AI_CONTRACTS_OK: parsing, PCM completion, bounded context, duplicate send, cancel/new turn, late reply and disposal");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        private static void CallTextContracts()
        {
            Need(LovePlusCallText.Spoken("（轻轻点头）好呀(眨眼)，明天见（挥手）！") == "好呀，明天见！",
                "Multiple call stage directions were not stripped.");
            Need(LovePlusCallText.Spoken("今天（动作：抬起手\n（对着镜头挥动））很开心。\n等你哦！") == "今天很开心。\n等你哦！",
                "A nested multiline stage direction affected the surrounding dialogue.");
            Need(LovePlusCallText.Spoken("（红着脸）") == "" && LovePlusCallText.Spoken("（点了点头）好！") == "好！",
                "Standalone direction or common gesture was left in the call dialogue.");
            const string ordinary = " 明天（周五）晚一点(18:30)，在车站（北口）买花（两束）。\n记得等我（如果下雨就在店里） ";
            Need(ReferenceEquals(LovePlusCallText.Spoken(ordinary), ordinary),
                "Ordinary parenthetical details or original whitespace changed.");
            Need(LovePlusCallText.Spoken("（微笑）下次见（具体时间再说") == "下次见（具体时间再说" &&
                 LovePlusCallText.Spoken("我向你挥手。") == "我向你挥手。",
                "An unclosed parenthetical or spoken gesture outside brackets was removed.");
        }

        private static async Task PerformanceCatalogContracts()
        {
            var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiPerformanceCatalog");
            Need(asset != null, "The full performance catalogue was not imported.");
            var performance = LovePlusAiPerformanceCatalog.Load(asset.text);
            for (var girl = 0; girl < 3; girl++)
            {
                Need(performance.Face(girl, 63).use.Length > 0 && performance.Motion(girl, 1369).seconds > 0,
                    "The full face or body selector range is incomplete.");
                var gestures = performance.GetConversationMotions(girl);
                Need(gestures.Length == 26 && gestures.Distinct().Count() == 26 &&
                    gestures.All(LovePlusAiPerformanceCatalog.IsConversationMotion),
                    "The close-up whitelist is incomplete or allows a wide shot.");
            }
            Need(LovePlusAiReply.Parse("{\"text_zh\":\"好\",\"text_ja\":\"はい\",\"expression\":\"face_063\",\"motion\":\"motion_1369\"}").motion == "motion_1369",
                "Valid full-range selector failed JSON parsing.");
            Need(LovePlusAiPerformanceCatalog.RequestedId("请播放动作 1369", false) == "motion_1369" &&
                LovePlusAiPerformanceCatalog.RequestedId("我不想看你播放动作 1369", false) == null &&
                LovePlusAiPerformanceCatalog.RequestedId("表情 64", true) == null,
                "Explicit numbered selection bypassed the syntax or range check.");
            var chat = new ControlledChat();
            using var conversation = new LovePlusAiConversation(new LovePlusAiContext(2, null, "demo", "fixture", performance), chat);
            chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text = "好", text_ja = "うん", expression = "face_019" }));
            var explicitMotion = await conversation.SendAsync("播放动作 834", DateTime.Now);
            Need(explicitMotion.motion == "motion_0834" && explicitMotion.ExplicitMotion && explicitMotion.expression == "face_019" &&
                chat.Last[0].content.Contains("motion_0834") && chat.Last[0].content.Contains("face_009"),
                "The requested motion or contextual face choices did not make the round trip.");
            chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text = "好", text_ja = "うん", motion = "motion_1369" }));
            var rejected = await conversation.SendAsync("你好", DateTime.Now);
            Need(rejected.motion == "idle" && rejected.ModelMotion == "motion_1369",
                "A model request outside its per-turn motion candidates escaped validation.");
            chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply {
                text = "等一下，不是那个意思。", text_ja = "待って、そういう意味じゃないよ。", expression = "face_021", motion = "motion_0746"
            }));
            var ordinary = await conversation.SendAsync("嗯", DateTime.Now);
            Need(ordinary.motion == "motion_0746" && ordinary.expression == "face_021" &&
                !ordinary.ExplicitMotion && chat.Last[0].content.Contains("motion_0746"),
                "An ordinary turn with no motion keywords could not select an expanded expression and gesture.");
            chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text = "嗯。", text_ja = "うん。" }));
            var gesture = await conversation.SendAsync("请点点头", DateTime.Now);
            Need(gesture.motion == "motion_0700" && gesture.ExplicitMotion,
                "A direct gesture request was lost.");
            chat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply { text = "嗯。", text_ja = "うん。" }));
            Need(!(await conversation.SendAsync("不要点点头", DateTime.Now)).ExplicitMotion,
                "Negated speech triggered a direct gesture.");
            Need(LovePlusAiConversation.RequestedGesture("叉个腰看看") == "motion_0702" &&
                LovePlusAiConversation.RequestedGesture("伸个懒腰吧") == "motion_0688" &&
                LovePlusAiConversation.RequestedGesture("转个圈给我看看") == "motion_0231" &&
                LovePlusAiConversation.RequestedGesture("捂住脸") == "motion_0594" &&
                LovePlusAiConversation.RequestedGesture("不要叉个腰") == null,
                "Expanded upper-body action requests or negation guard failed.");
            for (var girl = 0; girl < 3; girl++)
            {
                var selectable = performance.GetSelectableMotions(girl);
                Need(!selectable.Contains(834u) && !selectable.Contains(826u) &&
                    !selectable.Contains(770u) && !selectable.Contains(536u),
                    "Out-of-frame full-body motion remained in upper-body AI candidate list.");
            }
        }

        private static void MoodContracts()
        {
            var mood = new LovePlusAiMoodState();
            Need(mood.Mood == LovePlusAiMoodState.Calm && mood.GetBaselineFace().Selector == 0, "Initial mood should be calm.");
            mood.ApplyTurn("shy", 0.85f, "face_012", "motion_0046", 10.0);
            Need(mood.Mood == LovePlusAiMoodState.Shy && mood.RecentMotions.Contains("motion_0046") &&
                mood.ScaleTurnFaceStrength(12, false) >= 0.80f, "Shy turn did not record motion or blush strength.");
            // Transient blush decays into warm affection after quiet idle time, then to calm.
            mood.TickDecay(14.0, false);
            Need(mood.Mood == LovePlusAiMoodState.Affectionate && mood.GetBaselineFace().Selector == 5,
                "Shy blush did not soften into warm affection.");
            for (var t = 15.0; t <= 30.0; t += 1.0)
                mood.TickDecay(t, false);
            Need(mood.Mood == LovePlusAiMoodState.Calm && mood.GetBaselineFace().Selector == 0,
                "Idle mood did not relax back to calm.");
        }

        private static void WardrobeCatalogContracts()
        {
            var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiWardrobeCatalog");
            Need(asset != null, "The wardrobe catalogue was not imported.");
            var wardrobe = LovePlusAiWardrobeCatalog.Load(asset.text);
            for (var girl = 0; girl < 3; girl++)
            {
                Need(wardrobe.Outfits(girl).Count > 100 && wardrobe.Hairstyles(girl).Count >= 45,
                    "Wardrobe or hairstyle catalogue is incomplete for girl " + girl);
                var school = wardrobe.ResolveOutfit(girl, "冬季校服", null, null);
                Need(school.Matched && !school.IsReset && school.Selected.category == "校服",
                    "School uniform query did not resolve.");
                var sleep = wardrobe.ResolveOutfit(girl, "睡衣", null, null);
                Need(sleep.Matched && sleep.Selected.category == "居家睡衣",
                    "Nightwear query did not resolve.");
                var random = wardrobe.ResolveOutfit(girl, "random", null, school.Selected.selector);
                Need(random.Matched && random.Selected.category != "泳装" && random.Selected.selector != school.Selected.selector,
                    "Random everyday outfit picked swimsuit or repeated current selector.");
                var ponytail = wardrobe.ResolveHair(girl, null, "马尾", null, (null, null), 2);
                Need(ponytail.Matched && ponytail.Selected.group == "马尾",
                    "Single ponytail query matched wrong hair group.");
                var twin = wardrobe.ResolveHair(girl, "长发", "双马尾", null, (null, null), 2);
                Need(twin.Matched && twin.Selected.family == 2 && twin.Selected.group == "双马尾",
                    "Long twintail query failed.");
            }
            var tea = wardrobe.ResolveHairColor("茶色");
            Need(tea.Matched && !tea.IsReset && tea.Selected.kind == 8, "Tea hair color did not resolve.");
            var parsed = LovePlusAiReply.Parse(
                "{\"text_zh\":\"等我一下\",\"text_ja\":\"待ってて\",\"mood\":\"happy\",\"mood_intensity\":0.8," +
                "\"expression\":\"face_005\",\"motion\":\"motion_0070\",\"secondary_motion\":\"motion_0700\"," +
                "\"memory_note\":\"玩家喜欢夏季校服与高马尾\"," +
                "\"wardrobe\":{\"outfit\":\"夏季校服\",\"hair_style\":\"马尾\",\"after_text_zh\":\"换好啦\",\"after_text_ja\":\"着替えたよ\"}}");
            Need(parsed.mood == "happy" && parsed.secondary_motion == "motion_0700" &&
                parsed.memory_note == "玩家喜欢夏季校服与高马尾" &&
                parsed.wardrobe != null && parsed.wardrobe.outfit == "夏季校服" && parsed.wardrobe.hair_style == "马尾",
                "Extended mood/secondary_motion/memory_note/wardrobe JSON failed parsing.");
        }

        private static void DailyRoutineAndMemoryContracts()
        {
            var wardrobeAsset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiWardrobeCatalog");
            var wardrobe = LovePlusAiWardrobeCatalog.Load(wardrobeAsset.text);
            // Regular autumn Wednesday (non-holiday).
            var weekdayBase = new DateTime(2026, 10, 14, 10, 0, 0);
            for (var girl = 0; girl < 3; girl++)
            {
                var schoolNoon = LovePlusAiDailyRoutine.Evaluate(girl, weekdayBase, LovePlusAiTimePreset.Noon, _ => null);
                Need(schoolNoon.DayKind == 0 && schoolNoon.OutfitKind == LovePlusAiOutfitScheduleKind.SchoolUniform,
                    "Weekday noon did not select L+ school uniform routine for girl " + girl);
                var uniformSel = LovePlusAiDailyRoutine.SelectRoutineClothSelector(schoolNoon, wardrobe, null);
                Need(uniformSel.HasValue && wardrobe.FindOutfit(girl, uniformSel.Value)?.category == "校服",
                    "Weekday noon uniform selector failed for girl " + girl);

                var nightwear = LovePlusAiDailyRoutine.Evaluate(girl, weekdayBase, LovePlusAiTimePreset.Nightwear, _ => null);
                Need(nightwear.OutfitKind == LovePlusAiOutfitScheduleKind.Nightwear && !string.IsNullOrEmpty(nightwear.ActivityTitle),
                    "Night preset did not select L+ nightwear routine for girl " + girl);
                var sleepSel = LovePlusAiDailyRoutine.SelectRoutineClothSelector(nightwear, wardrobe, null);
                Need(sleepSel.HasValue && wardrobe.FindOutfit(girl, sleepSel.Value)?.category == "居家睡衣",
                    "Nightwear selector failed for girl " + girl);

                var lateNight = LovePlusAiDailyRoutine.Evaluate(girl, weekdayBase, LovePlusAiTimePreset.LateNight, _ => null);
                Need(lateNight.OutfitKind == LovePlusAiOutfitScheduleKind.Nightwear && lateNight.WelcomeExpression == "face_054",
                    "Late-night routine did not select sleepy expression.");
            }

            // Isolated persistent memory store contracts.
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lp-ai-mem-" + Guid.NewGuid().ToString("N"));
            var memPath = System.IO.Path.Combine(tmpDir, "ai-girlfriend-memory.json");
            try
            {
                var store = new LovePlusAiMemoryStore(memPath);
                var visit1 = store.RecordVisit(0, DateTime.UtcNow.AddHours(-2));
                Need(visit1.visit_count == 1, "First visit count mismatch.");
                store.RecordTurn(0, "我养了一只小猫起名叫糯米", "糯米这个名字真可爱！", "玩家养了一只叫糯米的小猫", "happy");
                store.UpdateAppearanceMemory(0, (2, 1), 8, "冬季校服");

                var reloaded = new LovePlusAiMemoryStore(memPath);
                var m0 = reloaded.ForGirl(0);
                Need(m0.visit_count == 1 && m0.notes.Contains("玩家养了一只叫糯米的小猫") &&
                    m0.saved_hair_family == 2 && m0.saved_hair_style == 1 && m0.saved_hair_color == 8 &&
                    m0.recent_topics.Count == 1,
                    "AI memory failed round-trip persistence.");
                for (var i = 0; i < 24; i++)
                    reloaded.AddNote(0, "测试记忆条目 " + i);
                Need(reloaded.ForGirl(0).notes.Count == LovePlusAiMemoryStore.MaxNotes,
                    "AI memory notes exceeded cap.");
                var longLine = new string('雪', 260) + "\n末尾";
                for (int i = 0; i < 35; i++)
                {
                    var trace = new LovePlusContextTrace();
                    m0.TraceTopics(trace, 3, false);
                    reloaded.RecordTurn(0, "重复台词", longLine, null, "happy", trace, "通信");
                }
                var reopened = new LovePlusAiMemoryStore(memPath);
                var floors = reopened.ForGirl(0).floors;
                Need(floors.Count == 36 && floors.Last().received == longLine && reopened.ForGirl(1).floors.Count == 0 &&
                    reopened.ForGirl(0).context.quotes.Contains(floors[34].id) && !reopened.ForGirl(0).context.quotes.Contains(floors[33].id),
                    "AI archive lost full text, scope, or duplicate attribution");
                Need(reopened.DeleteFloor(0, floors[35].id) && reopened.ForGirl(0).recent_topics.Single().Contains("糯米"),
                    "deleted floor remained in topics");
                reopened.RecordTurn(0, "下一轮", "嗯", null, "happy");
                Need(reopened.ForGirl(0).floors.Last().number == 37, "room floor id reused");
                reloaded = reopened;
                reloaded.ClearGirl(0);
                Need(reloaded.ForGirl(0).notes.Count == 0 && !reloaded.ForGirl(0).saved_hair_family.HasValue,
                    "ClearGirl did not reset heroine memory.");
            }
            finally
            {
                if (System.IO.Directory.Exists(tmpDir))
                    System.IO.Directory.Delete(tmpDir, true);
            }

            // 3D touch classification contracts.
            Need(LovePlusAiTouchSurface.ClassifyGesture(1, 5f, 1, 3f) == LovePlusAiTouchKind.HeadTap &&
                LovePlusAiTouchSurface.ClassifyGesture(1, 42f, 3, 20f) == LovePlusAiTouchKind.HeadStroke &&
                LovePlusAiTouchSurface.ClassifyGesture(10, 4f, 0, 4f) == LovePlusAiTouchKind.FaceTouch &&
                LovePlusAiTouchSurface.ClassifyGesture(22, 4f, 0, 4f) == LovePlusAiTouchKind.HandTouch &&
                LovePlusAiTouchSurface.ClassifyGesture(14, 4f, 0, 4f) == LovePlusAiTouchKind.ShoulderTap &&
                LovePlusAiTouchSurface.ClassifyGesture(10, 120f, 0, 110f) == LovePlusAiTouchKind.None,
                "3D MCB touch gesture classification failed.");
        }

        private static void ImmersionSuiteContracts()
        {
            // 1. Sentence-level pipelined Japanese splitting.
            var singleShort = LovePlusAiLipSyncTrack.SplitJapaneseSentences("おはよう、今日も元気？");
            Need(singleShort.Count == 1, "Short single sentence was unnecessarily split.");
            var multi = LovePlusAiLipSyncTrack.SplitJapaneseSentences(
                "うん！今日もお疲れさま。少し肩の力を抜いて、ゆっくり休んでね。ずっとそばにいるから！");
            Need(multi.Count >= 2 && multi.Count <= 3 && multi[0].StartsWith("うん！今日もお疲れさま。"),
                "Multi-sentence Japanese text did not split into clean 2..3 pipelined clauses.");

            // 2. Multi-location scene catalog & travel detection.
            Need(LovePlusAiSceneCatalog.All.Count == 13, "Unexpected scene spot count.");
            Need(LovePlusAiSceneCatalog.DetectSceneRequestFromInput("我们一起去海边走走吧")?.Id == "coast" &&
                LovePlusAiSceneCatalog.DetectSceneRequestFromInput("去学校天台看看")?.Id == "rooftop" &&
                LovePlusAiSceneCatalog.DetectSceneRequestFromInput("今天不想去海边") == null &&
                LovePlusAiSceneCatalog.DetectSceneRequestFromInput("海边的风很凉爽") == null,
                "Natural-language scene travel intent or negation guard failed.");
            var herRoom = LovePlusAiSceneCatalog.FindById("her_room");
            Need(herRoom.ResolveSelector(0) == 483u && herRoom.ResolveSelector(1) == 484u && herRoom.ResolveSelector(2) == 485u,
                "Per-heroine room selector mapping failed.");

            // 3. Focus timer detection & extended reply JSON parsing.
            Need(LovePlusAiConversation.DetectFocusMinutesFromInput("陪我专注学习 25 分钟") == 25 &&
                LovePlusAiConversation.DetectFocusMinutesFromInput("陪我看书半小时") == 30 &&
                LovePlusAiConversation.DetectFocusMinutesFromInput("开个番茄钟") == 25 &&
                LovePlusAiConversation.DetectFocusMinutesFromInput("取消专注计时") == null,
                "Focus timer intent parsing failed.");
            var sceneAndFocus = LovePlusAiReply.Parse(
                "{\"text_zh\":\"好呀，去咖啡馆陪你专注看书\",\"text_ja\":\"うん、カフェで一緒に集中しよう\"," +
                "\"scene\":\"cafe\",\"focus_minutes\":25}");
            Need(sceneAndFocus.scene == "cafe" && sceneAndFocus.focus_minutes == 25,
                "Scene or focus_minutes JSON fields failed parsing.");
            Need(LovePlusAiReply.Parse("{\"text_zh\":\"好\",\"text_ja\":\"はい\",\"scene\":\"../../invalid\",\"focus_minutes\":999}").scene == null,
                "Invalid scene escaped catalog whitelist.");

            // 4. 3DS microphone blow detector & PCM16 WAV encoder round-trip.
            const int sr = 16000;
            var blowSamples = new float[sr / 2]; // 0.5s broadband turbulent breath
            var rng = new System.Random(42);
            for (var i = 0; i < blowSamples.Length; i++)
                blowSamples[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.18f;
            Need(LovePlusAiVoiceInput.IsMicrophoneBlow(blowSamples, sr),
                "Broadband breath puff was not recognized as a microphone blow.");

            var vowelSamples = new float[sr / 2]; // 0.5s 220Hz periodic voiced speech
            for (var i = 0; i < vowelSamples.Length; i++)
                vowelSamples[i] = 0.25f * Mathf.Sin(2f * Mathf.PI * 220f * i / sr);
            Need(!LovePlusAiVoiceInput.IsMicrophoneBlow(vowelSamples, sr),
                "Periodic tonal speech triggered a false-positive microphone blow.");
            Need(!LovePlusAiVoiceInput.IsMicrophoneBlow(new float[sr / 2], sr),
                "Silence triggered a false-positive microphone blow.");

            var wav = LovePlusAiVoiceInput.EncodeMonoPcm16Wav(vowelSamples, sr);
            var decoded = LovePlusAiSpeechAudio.FromWave(wav);
            Need(decoded.SampleRate == sr && decoded.Channels == 1 && decoded.Samples.Length == vowelSamples.Length,
                "Voice input WAV encoding failed round-trip decoding.");
        }

        private static void Reject(Action action)
        { try { action(); } catch (FormatException) { return; } throw new Exception("Malformed result was accepted."); }
        private static void Need(bool value, string message) { if (!value) throw new Exception(message); }
    }
}
