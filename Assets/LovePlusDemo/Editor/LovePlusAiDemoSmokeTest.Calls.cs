using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.AI;
using Newtonsoft.Json.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
        static ControlledChat videoChat;
        static JObject alpRequest;
        static bool NativeProof => Environment.GetCommandLineArgs().Contains("-nativeMotionSmoke");
        static bool HipProof => NativeProof && Environment.GetCommandLineArgs().Contains("-handsOnHipsSmoke");
        static bool RoomProof => NativeProof && Environment.GetCommandLineArgs().Contains("-roomHandsSmoke");
        static bool OutingProof => Environment.GetCommandLineArgs().Contains("-outingCallSmoke");
        static uint alpSelector, hipsSelector;

        static bool CaptureNativeBeat(string label, uint id, float at)
        {
            var player = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            Need(EditorApplication.timeSinceStartup < nextStage,
                $"Expected {label} motion {id}, actual {player.CurrentMotionSelector} at {player.MotionElapsedSeconds}");
            if (player.IsMotionStartPending || player.CurrentMotionSelector != id || player.MotionElapsedSeconds < at) return false;
            Capture(label, 720, 1600);
            Debug.Log($"LOVEPLUS_NATIVE_BEAT_OK {label} id={id} elapsed={player.MotionElapsedSeconds}");
            return true;
        }

        static void CheckSubtitles(LovePlusAiPanel panel, string label)
        {
            var bar = panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Subtitle Bar");
            var scroll = bar.GetComponentInChildren<ScrollRect>();
            var text = scroll.content.GetComponent<Text>();
            var original = text.text;
            const string paragraph = "明天放学后，一起去街边的小店坐一会儿吧。要是雪还没停，我们就慢慢走回去。";
            var longLine = "刚才还有件事想告诉你。\n" + string.Concat(Enumerable.Repeat(paragraph, 9)) + "\n记得带上蓝莓号！";
            void Layout(float lift)
            {
                typeof(LovePlusAiPanel).GetMethod("SetBottom", Private).Invoke(panel, new object[] { lift });
                Canvas.ForceUpdateCanvases();
            }
            Capture(label + "-long", 720, 1600, () =>
            {
                panel.SetSubtitle("高岭爱花", longLine);
                Layout(0);
                Need(text.text == "爱花：" + longLine, "lost line after newline");
                Need(scroll.verticalScrollbar.gameObject.activeInHierarchy && scroll.viewport.rect.height <= 88,
                    "missing scroll indicator or oversized subtitle");
                Need(scroll.vertical && scroll.content.rect.height > scroll.viewport.rect.height &&
                    scroll.viewport.rect.height > 32 && Mathf.Abs(scroll.content.anchoredPosition.y) < 1, "long subtitle layout");
                Need(scroll.content.rect.height >= text.preferredHeight - 1, "subtitle content too short");
            });
            Capture(label + "-last", 720, 1280, () =>
            {
                Layout(150);
                scroll.verticalNormalizedPosition = 0;
                Canvas.ForceUpdateCanvases();
                Need(scroll.viewport.rect.height > 0 && Mathf.Abs(scroll.content.anchoredPosition.y -
                    scroll.content.rect.height + scroll.viewport.rect.height) < 1, "subtitle end not reachable");
            });
            Layout(0);
            panel.SetSubtitle(null, "好呀！");
            Need(!scroll.vertical && !scroll.verticalScrollbar.gameObject.activeSelf &&
                Mathf.Abs(scroll.content.anchoredPosition.y) < 1, "new line not reset");
            bar.onClick.Invoke();
            Need(panel.Root.GetComponentsInChildren<CanvasGroup>().Single(g => g.name == "AI Conversation").alpha > 0,
                "tap did not open history");
            panel.SetHistoryExpanded(false);
            panel.SetSubtitle(null, original);
            Debug.Log("LOVEPLUS_AI_SUBTITLE_OK " + label);
        }

        sealed class PendingDateSpeech : ILovePlusAiSpeech
        {
            internal readonly TaskCompletionSource<LovePlusAiSpeechAudio> Result = new();
            internal CancellationToken Token;
            public Task<LovePlusAiSpeechAudio> SynthesizeAsync(int girl, string text, CancellationToken cancellation)
            {
                Token = cancellation;
                return Result.Task;
            }
        }

        static Task checkingDate;
        static async Task CheckDateMeeting()
        {
            var owner = Get<LovePlusPersistentSession>("persistentSession");
            var clock = new DateTime(2026, 11, 12, 12, 0, 0);
            var restored = LovePlusSaveCodec.Restore(LovePlusSaveCodec.Capture(owner.Progression, owner.ScenarioState,
                owner.Revision, storyMode: owner.StoryMode, guide: owner.Guide));
            var a = restored.Progression.LoverMode.Appointments;
            a.BeginDraft(0); a.SelectDate(clock); a.SelectSpot(201); a.CommitDraft(false);
            using var date = new LovePlusLoverDateSession(restored.ScenarioState, restored.Progression, restored.StoryMode.Profile,
                LovePlusLoverDateEntryContext.FromMainDateTask(a, clock), LovePlusFriendConditionDatabase.LoadFromResources(),
                new LovePlusLoverDateMailRequests(new LovePlusLoverDateMailRequests.Snapshot
                    { requests = Array.Empty<LovePlusLoverDateMailRequests.Request>() }), _ => false, (_, __) => false);
            // Batch mode's default 240x180 Game View is shorter than the portrait date UI.
            var viewport = LovePlusOriginalLayoutUi.Rect("Date test viewport", Get<Transform>("safeAreaRoot"),
                Vector2.zero, new Vector2(240, 320));
            using var menu = new LovePlusLoverFreeTimePanel(viewport, Get<Font>("uiFont"), _ => "Choice");
            using var free = new LovePlusLoverFreeTimeSession(menu.Show, menu.Close);
            void Field(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, Private).SetValue(host, value);
            Field("loverDateSession", date);
            Field("loverDateFreeTimePanel", menu);
            try
            {
                var snapshot = new LovePlusLoverDateScriptState().CaptureSnapshot();
                snapshot.invite_to_eat_rest = 1;
                menu.Meal = LovePlusDateMeal.Find(new[] { "吃汉堡" }, true);
                free.Start(LovePlusLoverFreeTimeRequest.ForDate(0, LovePlusLoverDateScriptState.Restore(snapshot), 0));
                var ticket = free.CreateAllWaitTicket();
                Invoke("OfferMeeting", menu.Root, true);
                var invitation = menu.Root.GetComponentsInChildren<Text>().SingleOrDefault(t => t.name == "Meal question")?.text;
                Need(invitation?.Contains("汉堡") == true && !free.IsComplete(ticket), "date invitation missing or took over free time");
                menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Chat during free time").onClick.Invoke();
                var panel = Get<LovePlusAiPanel>("meetingPanel");
                Need(panel != null && Get<string>("meetingChannel") == "约会" && !free.IsComplete(ticket), "date entry");
                var chat = Get<LovePlusAiConversation>("meetingConversation");
                var memory = Get<LovePlusAiRoomLink>("meetingLink").Memory;
                var floors = memory.ForGirl(0).floors;
                int previous = floors.Count;
                Need(chat.MotionMenu != null && chat.SharedMessages != null, "date chat missing room context");
                async Task Send(string line)
                {
                    panel.Input.text = line;
                    Click(panel, "AI Send");
                    while (panel.Busy) await Task.Yield();
                    Need(!free.IsComplete(ticket) && panel.Input.interactable, "date chat consumed free time or blocked input");
                }
                const string question = "一起学习吧？";
                bool rememberedInvitation = false;
                chat.RoomReply = (messages, _, _) =>
                {
                    rememberedInvitation = messages.Any(m => m.role == "system" && m.content.Contains(invitation));
                    return Task.FromException<LovePlusAiReply>(new LovePlusAiServiceException("fixture", 429));
                };
                await Send(question);
                Need(rememberedInvitation, "active invitation missing from the actual date request");
                Need(panel.Input.text == question && panel.Status.Contains("频繁") && floors.Count == previous &&
                    !panel.Transcript.Contains(question), "failed request not retryable");
                var speaker = panel.Root.AddComponent<LovePlusAiAudioPlayer>();
                Field("meetingSpeaker", speaker);
                var speech = new PendingDateSpeech();
                Field("meetingSpeech", speech);
                chat.RoomReply = (_, _, _) => Task.FromResult(new LovePlusAiReply { text = "我陪你一起学。", text_ja = "一緒に勉強しよう。" });
                await Send(question);
                Need(speech.Token.CanBeCanceled && panel.Transcript.Contains("我陪你一起学。") &&
                    floors.Count == previous + 1 && floors.Last().sent == question, "waiting for speech stalled date reply");
                speech.Result.SetException(new LovePlusAiServiceException("fixture"));
                await Task.Yield();
                Need(panel.Status.Contains("播放语音") && panel.Transcript.Contains("我陪你一起学。") &&
                    floors.Count == previous + 1, "failed speech lost the date reply");
                speech = new PendingDateSpeech();
                Field("meetingSpeech", speech);
                chat.RoomReply = (_, _, _) => Task.FromResult(new LovePlusAiReply { text = "先做数学吧。", text_ja = "数学からね。" });
                // Block only the fixture's temporary write, then check the next successful save.
                var blocked = Directory.CreateDirectory(memory.FilePath + ".tmp");
                try
                {
                    await Send("从哪一科开始？");
                    Need(memory.SaveFailed && panel.Status.Contains("记录未保存") && panel.Transcript.Contains("先做数学吧。") &&
                        floors.Count == previous + 2 && floors.Last().channel == "约会", "wrong status after date save failure");
                }
                finally { blocked.Delete(); }
                var outstanding = speech;
                speech = new PendingDateSpeech();
                Field("meetingSpeech", speech);
                chat.RoomReply = (_, _, _) => Task.FromResult(new LovePlusAiReply { text = "我去拿笔。", text_ja = "ペンを取ってくるね。" });
                await Send("那一起做第一题吧。");
                Need(outstanding.Token.IsCancellationRequested, "new date turn kept old speech");
                outstanding.Result.SetException(new LovePlusAiServiceException("late failure"));
                await Task.Yield();
                var reopened = new LovePlusAiMemoryStore(memory.FilePath).ForGirl(0).floors;
                Need(panel.Status == "" && panel.Transcript.Contains("我去拿笔。") && !memory.SaveFailed &&
                    reopened.Count == previous + 3 && reopened[previous + 1].received == "先做数学吧。" &&
                    reopened.Last().received == "我去拿笔。", "date recovery or late audio failure");
                Click(panel, "AI Back");
                Need(speech.Token.IsCancellationRequested, "speech survived date chat");
                speech.Result.SetCanceled();
                Debug.Log("LOVEPLUS_DATE_CHAT_RECOVERY_OK");
                Need(!free.IsComplete(ticket) && menu.Root.GetComponent<CanvasGroup>().alpha > 0, "date menu not restored");
                menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Free Time Next").onClick.Invoke();
                Need(free.IsComplete(ticket) && free.EndType == 0, "normal date next did not resume");
                Debug.Log("LOVEPLUS_FORMAL_DATE_OK");
            }
            finally
            {
                Field("loverDateSession", null); Field("loverDateFreeTimePanel", null);
                UnityEngine.Object.Destroy(viewport.gameObject);
            }
        }

        // -formalCallSmoke uses a synthetic relationship, no real phone tokens or network.
        private static void TickFormalCall(LovePlusAiPanel panel)
        {
            var type = typeof(LovePlusDemoBootstrap);
            void Field(string name, object value) => type.GetField(name, Private).SetValue(host, value);
            if (uiStage == 100)
            {
                var clock = OutingProof ? new DateTime(2026, 11, 15, 13, 5, 0) :
                    RoomProof ? new DateTime(2026, 12, 23, 10, 0, 0) : new DateTime(2026, 11, 12, 12, 20, 0);
                Field("loverEditorClock", (Func<DateTime>)(() => clock));
                var store = new LovePlusJsonSaveStore(Path.Combine(output, "test-slot"));
                var session = new LovePlusPersistentSession(store, "save03", localNowProvider: () => clock);
                session.StartNewGame();
                session.Progression.OpeningProfile.SetRoomStyle(1);
                session.StoryMode.BeginOpening();
                session.StoryMode.CompleteOpening();
                session.Progression.OpeningProfile.SetCharacter(0);
                session.Progression.FriendMode.Complete(0);
                session.Progression.LoverMode.CompleteConfession(0, session.Progression.Relationship(0),
                    new LovePlusOriginalCalendarDate(2026, 1, 1, LovePlusOriginalCalendarDateSeed.Id));
                session.StoryMode.CompleteFriendMode();
                session.Progression.GetType().GetMethod("RecordProfileConfessionDate", Private)
                    .Invoke(session.Progression, new object[] { 0u, clock.Date.AddDays(-7) });
                session.ScenarioState.WriteBitFlag(LovePlusLoverHomeInterruptResolver.TutorialStartedFlag, 1);
                LovePlusLoverHomeInterruptResolver.MarkInitialFirstDateSeen(session.ScenarioState);
                LovePlusLoverActivityStatistics.InitializeNewRelationship(session.ScenarioState);
                LovePlusRenewalRomanticStatistics.InitializeNewRelationship(session.ScenarioState, 0);
                Field("saveStore", store);
                Field("persistentSession", session);
                Invoke("RecreateStoryModeSession");
                Get<LovePlusStoryModeSession>("storyModeSession").InitializeLoverHome(observedTime: clock);
                var journal = new LovePlusCompanionJournal(output);
                Field("companionJournal", journal);
                var options = Activator.CreateInstance(type.GetField("companionOptions", Private).FieldType);
                Field("companionOptions", options);
                void Set(string name, object value) => options.GetType().GetField(name).SetValue(options, value);
                Set("Record", true); Set("Online", true); Set("Share", true); Set("World", true); Set("Personal", true); Set("Model", "fixture");
                Set("Url", "https://example.invalid/v1"); Set("Key", "fixture");
                Invoke("BindCompanion");
                session.Save();
                var key = (string)session.GetType().GetProperty("LocalContentId", Private).GetValue(session);
                var id = journal.EnsureRoomId(session.SlotName, 0, key);
                journal.AddTurn(session.SlotName, 0, key, new LovePlusCompanionJournal.Turn
                    { id = "1", sent = "今天学会做面了", received = "真想尝尝呢" });
                foreach (var name in new[] { "RoomLinks", "AiLplus", "IncomingCalls", "DateChats" })
                    ((HashSet<string>)options.GetType().GetField(name, Private | BindingFlags.Public).GetValue(options)).Add(id);
                Get<LovePlusTitlePresentationController>("titlePresentation").OnMenuButton(0);
                nextStage = EditorApplication.timeSinceStartup + 15;
                uiStage++; return;
            }
            if (uiStage == 101)
            {
                Need(EditorApplication.timeSinceStartup < nextStage, "title options did not open");
                var menu = Get<GameObject>("titleOptionsMenu");
                if (!menu.activeInHierarchy || Get<bool>("titleSettingsTransitionBusy")) return;
                var entries = menu.GetComponentsInChildren<Button>();
                foreach (var name in new[] { "Title Sound Display", "Title Graphics", "Title Password Input", "Title About" })
                    Need(entries.Any(b => b.name == name), name + " missing");
                Capture("game-settings", 720, 1600);
                entries.Single(b => b.name == "Title AI Settings").onClick.Invoke();
                nextStage = EditorApplication.timeSinceStartup + 8;
                uiStage = 110; return;
            }
            if (uiStage == 110)
            {
                var phone = Get<LovePlusCompanionPanel>("companionPanel");
                Need(EditorApplication.timeSinceStartup < nextStage, "game settings entry did not open");
                if (phone == null || Get<bool>("titleSettingsTransitionBusy")) return;
                Need(Get<object>("phone") == null, "settings started phone");
                Capture("ai-settings", 720, 1600);
                void Tap(string id) => phone.GetComponentsInChildren<Button>().Single(b => b.name == id).onClick.Invoke();
                Tap("LOVE PLUS"); Tap("原版 LOVE PLUS");
                Need(!(bool)phone.GetType().GetField("aiLplus", Private).GetValue(phone), "original choice");
                Tap("AI LOVE PLUS");
                Need((bool)phone.GetType().GetField("aiLplus", Private).GetValue(phone), "AI choice");
                phone.Back(); phone.Back();
                Need(Get<GameObject>("titleOptionsMenu").activeInHierarchy, "title options not restored");
                Debug.Log("LOVEPLUS_FORMAL_TITLE_SETTINGS_OK");
                Invoke("ShowLoverHomeCore", true);
                uiStage = 109; return;
            }
            if (uiStage == 109)
            {
                if (OutingProof)
                {
                    var now = Get<Func<DateTime>>("loverEditorClock")();
                    var label = (int)type.GetMethod("PhoneActivity", Private).Invoke(host, new object[] { now });
                    Need(label == LovePlusLpmStatusTextCatalog.GoingOutItem, "fixture must use the native outing status");
                    Need(LovePlusAiSceneCatalog.All.All(spot => spot.Id != LovePlusAiSceneCatalog.VideoOutdoors.Id) &&
                        LovePlusAiSceneCatalog.Resolve(LovePlusAiSceneCatalog.VideoOutdoors.Id) == null,
                        "video-only backdrop leaked into selectable locations");
                }
                Invoke("OpenPhone", false);
                var phone = Get<LovePlusCompanionPanel>("companionPanel");
                void Tap(string id) => phone.GetComponentsInChildren<Button>().Single(b => b.name == id).onClick.Invoke();
                if (RoomProof)
                {
                    // The previous scene wore an accessory whose mesh provided both hands.
                    var actor = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    var db = Get<LovePlusFashionDocument>("fashionDatabase");
                    uint hands = Enumerable.Range(0, db.item_selectors.Length).Select(i => (uint)i).First(i =>
                        db.TryResolveItemVisual(0, i, out var v) && v.model_component?.Contains("m_i_hand_051_00") == true);
                    Need(actor.SelectedGirl == 0, "Unexpected previous model in hand fixture");
                    actor.ReplaceItems(new[] { hands });
                    actor.Deactivate();
                    Debug.Log($"ROOM_PREVIOUS_HAND_ITEM selector={hands}");
                }
                Tap("Call"); Tap("视频通话");
                Need(Get<LovePlusAiPanel>("aiPanel") != null, "call did not open");
                // Replace the transport before preparation yields or any user turn is submitted.
                Get<LovePlusAiSettings>("aiSettings").mode = "offline";
                baseline = SourceState();
                uiStage = 102; return;
            }
            if (uiStage == 102)
            {
                if (panel == null || !Get<bool>("aiReady") || Get<LovePlusScreenTransition>("aiTransition").IsRunning) return;
                if (OutingProof)
                {
                    var background = Get<LovePlusBackgroundPresentationController>("backgroundPresentation");
                    if (background.IsLoading) return;
                    Need(Get<string>("aiSceneId") == LovePlusAiSceneCatalog.VideoOutdoors.Id &&
                        background.Current?.Resource.background_id == 10093u, "outing call did not show the daytime street");
                }
                else if (!RoomProof) Need(Get<string>("aiSceneId") == "classroom", "lunch call scene");
                else
                {
                    var actor = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    Need(Get<string>("aiSceneId") == "her_room" && Get<uint?>("aiRoutineClothSelector") == 482,
                        "Expected the holiday home outfit");
                    Need(actor.IsBaseRoleVisible("hands"), "Missing hands at the start of the home call.");
                }
                Need(!panel.Root.GetComponentsInChildren<Button>().Any(b => b.name == "AI Settings"), "title controls in call");
                var live = Get<LovePlusAiConversation>("aiConversation");
                videoChat = new ControlledChat();
                const string hipLine = "我很喜欢你，先举手，然后双手叉腰吧。";
                if (HipProof)
                    hipsSelector = live.MotionMenu(hipLine).Single(pair => pair.Value.StartsWith("双手叉腰，歪头后还原")).Key;
                videoChat.Replies.Enqueue(Task.FromResult(new LovePlusAiReply {
                    text = "（微微点头）我这就去吃饭，明天（周五）见！", text_ja = "またね。", expression = "smile", motion = HipProof ? "motion_0051" : NativeProof ? "motion_0315" : "idle",
                    secondary_motion = HipProof ? LovePlusAiPerformanceCatalog.MotionId(hipsSelector) : NativeProof ? "motion_0051" : null }));
                var fixture = new LovePlusAiConversation(live.Context, videoChat);
                fixture.MotionMenu = live.MotionMenu;
                var shared = live.GetType().GetProperty("SharedMessages", Private);
                shared.SetValue(fixture, shared.GetValue(live));
                Field("aiConversation", fixture);
                live.Dispose();
                Capture("video", 720, 1600);
                CheckSubtitles(panel, "video");
                panel.Input.text = HipProof ? hipLine : NativeProof ? "我很喜欢你，先双手捧脸，再高举右手吧。" : "我很喜欢你";
                nextStage = EditorApplication.timeSinceStartup + 15;
                Click(panel, "AI Send"); uiStage++; return;
            }
            if (uiStage == 103 && NativeProof)
            {
                if (!panel.Busy && (HipProof ? CaptureNativeBeat("video-raise", 51, 1.15f) :
                    CaptureNativeBeat("video-cheeks", 315, 1.75f))) uiStage = 111;
                return;
            }
            if (uiStage == 103 || uiStage == 111)
            {
                if (panel.Busy) return;
                if (NativeProof && !(HipProof ? CaptureNativeBeat("video-hips", hipsSelector, 2.25f) :
                    CaptureNativeBeat("video-follow", 51, 1.15f))) return;
                uiStage = 103;
                Need(videoChat.Last.Any(m => m.role == "user" && m.content.Contains("今天学会做面了")), "SMS missing in video");
                Need(panel.Transcript.Contains("明天（周五）见") && !panel.Transcript.Contains("微微点头"), "stage direction in transcript");
                Need(Get<LovePlusAiMemoryStore>("aiMemory").ForGirl(0).floors.Any(t => t.sent.Contains("喜欢")), "call memory");
                if (OutingProof)
                {
                    Need(videoChat.Last.Any(m => m.role == "system" &&
                        m.content.Contains("\"location\":\"外出中\"") && m.content.Contains("具体地点和目的地不明")),
                        "the video request did not carry the outing location");
                    Need(SourceState() == baseline, "outing call modified the save");
                    Click(panel, "AI Back");
                    Debug.Log("LOVEPLUS_OUTING_CALL_OK");
                    uiStopping = true; EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
                    return;
                }
                if (RoomProof)
                {
                    var actor = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    Need(actor.IsBaseRoleVisible("hands") && actor.ActiveVisual.GetComponentsInChildren<SkinnedMeshRenderer>()
                        .Any(r => r.enabled && r.name.StartsWith("hands::", StringComparison.Ordinal)),
                        "Detached outfit lost its hands after wearing a hand accessory.");
                    Click(panel, "AI Back");
                    Debug.Log("LOVEPLUS_ROOM_HANDS_OK");
                    uiStopping = true; EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
                    return;
                }
                Click(panel, "AI History Toggle");
                var archive = panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text;
                Need(archive.Contains("第 1 轮") && archive.Contains("11-12 12:20") && archive.Contains("我很喜欢你") && archive.Contains("明天（周五）见") && !archive.Contains("微微点头"), "video history");
                Capture("video-history", 720, 1600);
                Click(panel, "Manage Floors");
                Click(panel, "AI Modal Close");
                Need(panel.Root.GetComponentsInChildren<Text>().Any(t => t.name == "AI Log Details" &&
                    t.text.Contains("我很喜欢你")), "back from manage must retain floor");
                Click(panel, "AI Modal Close");
                Click(panel, "AI Immersion");
                Need(Get<GameObject>("callWindow") != null, "missing call preview");
                nextStage = EditorApplication.timeSinceStartup + .5;
                uiStage++; return;
            }
            if (uiStage == 104)
            {
                if (EditorApplication.timeSinceStartup < nextStage) return;
                var image = Get<RawImage>("callImage");
                Need(image.material.shader.name == "LovePlus/LiveLabDisplay" && image.material.GetFloat("_Heat") == 0,
                    "call preview must ignore camera material alpha");
                Capture("mini-call", 720, 1600);
                Invoke("ToggleCallWindow");
                Need(SourceState() == baseline, "video mutated relationship");
                Click(panel, "AI Back");
                nextStage = EditorApplication.timeSinceStartup + 1;
                uiStage++; return;
            }
            if (uiStage == 105)
            {
                if (EditorApplication.timeSinceStartup < nextStage) return;
                if (Get<LovePlusStoryModeSession>("storyModeSession").IsExecutingLoverHomeInterrupt)
                {
                    var vm = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
                    if (vm?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue) Invoke("OnScenarioAdvance");
                    nextStage = EditorApplication.timeSinceStartup + .2;
                    return;
                }
                if (LovePlusScreenTransition.ForCanvas(Get<Canvas>("canvas")).IsRunning) return;
                Need(panel == null && Get<GameObject>("loverHomeRoot").activeInHierarchy, "hangup did not restore home");
                Need(Get<RenderTexture>("callPreview") == null && Get<Material>("callPreviewMaterial") == null && Get<object>("aiRoomLink") == null, "call leak");
                Debug.Log("LOVEPLUS_FORMAL_CALL_OK");
                checkingDate = CheckDateMeeting();
                uiStage = 112; return;
            }
            if (uiStage == 112)
            {
                if (!checkingDate.IsCompleted) return;
                checkingDate.GetAwaiter().GetResult();
                checkingDate = null;
                var now = Get<Func<DateTime>>("loverEditorClock")();
                Field("loverEditorClock", (Func<DateTime>)(() => now.Date.AddHours(10)));
                var busy = (string)type.GetMethod("PlaceCompanionCall", Private).Invoke(host, new object[] { true, false, false });
                Field("loverEditorClock", (Func<DateTime>)(() => now));
                Need(busy != null && Get<string>("waitingCall") != null, "busy does not schedule callback");
                Field("ringUntil", 0f);
                Invoke("TickVideoInvite");
                var invite = Get<GameObject>("incomingVideo");
                Need(invite != null && Get<LovePlusAiPanel>("aiPanel") == null, "callback skipped consent");
                invite.GetComponentsInChildren<Button>().Single(b => b.name == "Decline").onClick.Invoke();
                Need(Get<GameObject>("incomingVideo") == null, "callback did not dismiss");
                Debug.Log("LOVEPLUS_FORMAL_CALLBACK_OK");
                Invoke("StartLplusHome");
                Need(Get<bool>("lplusEntering"), "L+ entry refused");
                nextStage = EditorApplication.timeSinceStartup + 45;
                uiStage = 106; return;
            }
            if (uiStage == 106)
            {
                var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
                if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue) { Invoke("OnScenarioAdvance"); return; }
                var guide = UnityEngine.Object.FindObjectsOfType<Button>().FirstOrDefault(b =>
                    b.name == "Lplus Guide Continue" || b.name == "Lplus Notification Continue");
                if (guide != null) { guide.onClick.Invoke(); return; }
                var chat = Get<GameObject>("lplusChatButton");
                Need(EditorApplication.timeSinceStartup < nextStage, "no idle chat button: " + (chat != null));
                if (chat == null || !chat.activeInHierarchy) return;
                Capture("idle", 720, 1600);
                chat.GetComponent<Button>().onClick.Invoke();
                Need(Get<LovePlusAiPanel>("meetingPanel") != null, "idle chat did not open");
                nextStage = EditorApplication.timeSinceStartup + .6;
                uiStage++; return;
            }
            if (uiStage == 107)
            {
                if (EditorApplication.timeSinceStartup < nextStage) return;
                Capture("together", 720, 1600);
                var meeting = Get<LovePlusAiPanel>("meetingPanel");
                Need(meeting != null, "idle chat lost");
                var session = Get<object>("alp");
                var director = session.GetType().GetField("Director", Private);
                alpRequest = null;
                Func<JObject,CancellationToken,Task<JObject>> respond = (body, token) =>
                {
                    alpRequest = body;
                    var reply = new JObject { ["text_zh"]="好呀。", ["text_ja"]="うん。" };
                    if (NativeProof)
                    {
                        var menu = ((LovePlusAlpDirector)director.GetValue(session)).Menu;
                        Need(menu != null && menu.Offered.Count > 0, "No compatible activity motions");
                        alpSelector = menu.Offered.Keys.First();
                        reply["steps"] = new JArray(new JObject {
                            ["action"]=LovePlusAiPerformanceCatalog.MotionId(alpSelector), ["seconds"]=3
                        });
                    }
                    return Task.FromResult(new JObject { ["choices"] = new JArray(
                        new JObject { ["message"]= new JObject { ["content"] = reply.ToString() } }) });
                };
                director.SetValue(session, Activator.CreateInstance(director.FieldType, Private, null,
                    new object[] { new LovePlusAiChatSettings { model="fixture" }, false, respond }, null));
                meeting.Input.text = "一起吃午饭吧";
                nextStage = EditorApplication.timeSinceStartup + 15;
                Click(meeting, "AI Send");
                uiStage++; return;
            }
            if (uiStage == 108)
            {
                var meeting = Get<LovePlusAiPanel>("meetingPanel");
                if (meeting.Busy) return;
                if (NativeProof && !CaptureNativeBeat("alp-native", alpSelector, 1f)) return;
                var messages = alpRequest?["messages"] as JArray;
                Need(messages != null && messages.Any(m => (string)m["content"] == "我这就去吃饭，明天（周五）见！") &&
                    messages.Any(m => ((string)m["content"]).Contains("今天学会做面了")), "SMS and call missing in AI LOVE PLUS");
                Need(meeting.Transcript.Contains("好呀。"), "ALP reply not shown, focused=" + Application.isFocused +
                    ", input restored=" + (meeting.Input.text.Length > 0));
                Click(meeting, "AI History Toggle");
                var text = meeting.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text;
                Need(text.Contains("第 2 轮 · 约会") && text.Contains("第 5 轮 · 爱相随") &&
                    text.Contains("一起吃午饭吧") && text.Contains("我去拿笔。"), "shared date and meeting archive");
                Click(meeting, "Older Floors");
                Need(meeting.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text.Contains("第 1 轮 · 视频"),
                    "missing earlier video floor");
                Click(meeting, "AI Modal Close");
                Capture("reply", 720, 1600);
                CheckSubtitles(meeting, "meeting");
                Click(meeting, "AI Back");
                Need(Get<LovePlusAiPanel>("meetingPanel") == null && Get<GameObject>("lplusChatButton").activeInHierarchy, "idle not restored");
                Debug.Log("LOVEPLUS_FORMAL_MEETING_OK");
                uiStopping = true; EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
            }
        }
    }
}
