using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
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

        static void CheckDateMeeting()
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
            using var menu = new LovePlusLoverFreeTimePanel(Get<Transform>("safeAreaRoot"), Get<Font>("uiFont"), _ => "Choice");
            using var free = new LovePlusLoverFreeTimeSession(menu.Show, menu.Close);
            void Field(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, Private).SetValue(host, value);
            Field("loverDateSession", date);
            Field("loverDateFreeTimePanel", menu);
            try
            {
                free.Start(LovePlusLoverFreeTimeRequest.ForDate(0, null, 0));
                var ticket = free.CreateAllWaitTicket();
                Invoke("OfferMeeting", menu.Root, true);
                menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Chat during free time").onClick.Invoke();
                var panel = Get<LovePlusAiPanel>("meetingPanel");
                Need(panel != null && Get<string>("meetingChannel") == "约会" && !free.IsComplete(ticket), "date entry");
                Click(panel, "AI Back");
                Need(!free.IsComplete(ticket) && menu.Root.GetComponent<CanvasGroup>().alpha > 0, "date menu not restored");
                menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Free Time Next").onClick.Invoke();
                Need(free.IsComplete(ticket) && free.EndType == 0, "normal date next did not resume");
                Debug.Log("LOVEPLUS_FORMAL_DATE_OK");
            }
            finally { Field("loverDateSession", null); Field("loverDateFreeTimePanel", null); }
        }

        // -formalCallSmoke uses a synthetic relationship, no real phone tokens or network.
        private static void TickFormalCall(LovePlusAiPanel panel)
        {
            var type = typeof(LovePlusDemoBootstrap);
            void Field(string name, object value) => type.GetField(name, Private).SetValue(host, value);
            if (uiStage == 100)
            {
                var clock = new DateTime(2026, 11, 12, 12, 20, 0);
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
                Set("Record", true); Set("Online", true); Set("Share", true); Set("Model", "fixture");
                Set("Url", "https://example.invalid/v1"); Set("Key", "fixture");
                Invoke("BindCompanion");
                session.Save();
                var key = (string)session.GetType().GetProperty("LocalContentId", Private).GetValue(session);
                var id = journal.EnsureRoomId(session.SlotName, 0, key);
                journal.AddTurn(session.SlotName, 0, key, new LovePlusCompanionJournal.Turn
                    { id = "1", sent = "今天学会做面了", received = "真想尝尝呢" });
                foreach (var name in new[] { "RoomLinks", "AiLplus", "IncomingCalls" })
                    ((HashSet<string>)options.GetType().GetField(name).GetValue(options)).Add(id);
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
                Tap("爱相随模式 0");
                Need(!(bool)phone.GetType().GetField("aiLplus", Private).GetValue(phone), "original choice");
                Tap("爱相随模式 1");
                Need((bool)phone.GetType().GetField("aiLplus", Private).GetValue(phone), "AI choice");
                phone.Back();
                Need(Get<GameObject>("titleOptionsMenu").activeInHierarchy, "title options not restored");
                Debug.Log("LOVEPLUS_FORMAL_TITLE_SETTINGS_OK");
                Invoke("ShowLoverHomeCore", true);
                uiStage = 109; return;
            }
            if (uiStage == 109)
            {
                Invoke("OpenPhone", false);
                var phone = Get<LovePlusCompanionPanel>("companionPanel");
                void Tap(string id) => phone.GetComponentsInChildren<Button>().Single(b => b.name == id).onClick.Invoke();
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
                Need(Get<string>("aiSceneId") == "classroom", "lunch call scene");
                Need(!panel.Root.GetComponentsInChildren<Button>().Any(b => b.name == "AI Settings"), "title controls in call");
                Need(Get<LovePlusAiConversation>("aiConversation").Context.Prompt(DateTime.Now).Contains("做面"), "SMS missing");
                Capture("video", 720, 1600);
                CheckSubtitles(panel, "video");
                panel.Input.text = "我很喜欢你";
                Click(panel, "AI Send"); uiStage++; return;
            }
            if (uiStage == 103)
            {
                if (panel.Busy) return;
                Need(Get<LovePlusAiMemoryStore>("aiMemory").ForGirl(0).recent_topics.Any(t => t.Contains("喜欢")), "call memory");
                Click(panel, "AI History Toggle");
                var archive = panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text;
                Need(archive.Contains("第 1 楼") && archive.Contains("11-12 12:20") && archive.Contains("我很喜欢你") && archive.Contains("离线演示"), "video history");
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
                Need(Get<RenderTexture>("callPreview") == null && Get<object>("aiRoomLink") == null, "call leak");
                Debug.Log("LOVEPLUS_FORMAL_CALL_OK");
                CheckDateMeeting();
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
                uiStage++; return;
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
                Need(Get<LovePlusAiConversation>("meetingConversation").Context.Prompt(DateTime.Now).Contains("喜欢"), "missing call topic");
                var dialogue = Get<LovePlusAiConversation>("meetingConversation");
                Field("meetingConversation", new LovePlusAiConversation(dialogue.Context, new LovePlusAiOfflineChat()));
                dialogue.Dispose();
                meeting.Input.text = "一起吃午饭吧";
                Click(meeting, "AI Send");
                uiStage++; return;
            }
            if (uiStage == 108)
            {
                var meeting = Get<LovePlusAiPanel>("meetingPanel");
                if (meeting.Busy) return;
                Need(Get<LovePlusAiConversation>("meetingConversation").HistoryCount == 2, "in-person turn");
                Click(meeting, "AI History Toggle");
                var text = meeting.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text;
                Need(text.Contains("第 1 楼 · 视频") && text.Contains("第 2 楼 · 爱相随") &&
                    text.Contains("一起吃午饭吧"), "shared video and meeting archive");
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
