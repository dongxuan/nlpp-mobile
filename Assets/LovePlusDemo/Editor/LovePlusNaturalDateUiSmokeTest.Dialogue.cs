using System;
using System.Linq;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusNaturalDateUiSmokeTest
    {
        static bool dateMotionProof, checkHomeChat, checkOpening;
        static bool checkStop, stopClicked;
        static double stopDeadline;
        static double openingDeadline;
        static int homeChat, homeTurns;
        static int dateBeat;
        static uint[] dateIds;
        static uint dateBase, dateFace;
        static double dateDeadline;
        static LovePlusNativeMotionOwnerState dateOwner;
        static ScenarioAsyncTicket dateTicket;

        static void ConfigureDateDialogue(LovePlusPersistentSession persistent)
        {
            if (!dateMotionProof) return;
            var journal = new LovePlusCompanionJournal(output);
            var settings = new LovePlusCompanionOptions {
                Record = true, Online = true, Share = true, Tools = false,
                Model = "fixture", Url = "https://example.invalid/v1", Key = "fixture"
            };
            Set("companionJournal", journal);
            Set("companionOptions", settings);
            Call("BindCompanion");
            Require(persistent.TryLoad() && persistent.LocalContentId != null, "Date companion identity unavailable.");
            var id = journal.EnsureRoomId(persistent.SlotName, fixtureGirl, persistent.LocalContentId);
            settings.RoomLinks.Add(id);
            settings.DateChats.Add(id);
            if (checkStop)
            {
                GrantReflection(settings);
                var life = journal.Read(persistent.SlotName, fixtureGirl, persistent.LocalContentId).life;
                var stamp = fixtureExecution.Date;
                var wish = new LovePlusCompanionSelf.Item {
                    id = Guid.NewGuid().ToString("N"), kind = "wish", phase = "open", need = "choice",
                    nextSpot = 3, approach = "shy", meaning = "想看场电影", motive = "不能展示的动机",
                    since = stamp.Ticks, changed = stamp.Ticks,
                    sources = new[] { LovePlusCompanionSelf.Source("w", stamp.ToString("yyyy-MM-dd")) }
                };
                life.self = new LovePlusCompanionSelf { last = stamp.Ticks, items = { wish } };
                journal.SaveLife(persistent.SlotName, fixtureGirl, persistent.LocalContentId, life);
            }
        }

        // Add a prior SMS only in the disposable live date, after the manual
        // chat. Avoid changing editor preferences or starting a reflection job.
        static void SeedHomeOpening()
        {
            var owner = Get<LovePlusPersistentSession>("persistentSession");
            var journal = Get<LovePlusCompanionJournal>("companionJournal");
            var settings = Get<LovePlusCompanionOptions>("companionOptions");
            GrantReflection(settings);
            LovePlusPromiseMarkersSmoke.SeedOpening(journal, owner.SlotName, fixtureGirl, owner.LocalContentId, fixtureExecution);
        }

        static void GrantReflection(LovePlusCompanionOptions settings)
        {
            settings.Personal = settings.World = true;
            var type = typeof(LovePlusCompanionOptions);
            var key = (string)type.GetMethod("MemoryModelPref", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static).Invoke(null, new object[] { LovePlusCompanionOptions.ReflectionModelIndex });
            Func<string,int> mode = name => name == key + "mode" ?
                (int)LovePlusCompanionOptions.MemoryModelMode.ConversationModel : 0;
            type.GetField("memoryModelCredentials", Private).SetValue(settings,
                type.GetMethod("DecodeMemoryCredentials", Private).Invoke(settings, new object[] { null, mode, new Func<string,string>(_ => "") }));
            settings.ReflectionRooms.Add(settings.DateChats.Single());
        }

        // The date writes its own weather before Home evaluates the clock again.
        // Validate both snapshots. Never refresh the player's state or skip any field.
        static void VerifyDateHomeWeather(LovePlusSaveDocument disk, LovePlusPersistentSession persistent)
        {
            var saved = disk.scenario_state.native_weather;
            Require(JsonConvert.SerializeObject(saved) == JsonConvert.SerializeObject(activeDate.State.CaptureNativeWeather()),
                "Stored weather differs from the completed date.");
            var scratch = new ScenarioGameState();
            scratch.RestoreNativeWeather(saved);
            var now = persistent.StoryMode.LoverCurrentDay.ObservedAt.Value;
            var calendar = new LovePlusLoverCalendar(persistent.StoryMode.Profile,
                persistent.Progression.ProfileConfessionDate, persistent.Progression.LoverMode.GirlId);
            Require(LovePlusLoverWeatherResolver.TryApply(scratch, now, calendar.ForcedSunny(now)),
                "Could not reproduce Home weather after the date.");
            disk.scenario_state.native_weather = scratch.CaptureNativeWeather();
            Debug.Log($"DATE_TEST_WEATHER saved={saved.weather} home={scratch.NativeWeather.weather}");
        }

        // The seated home close-up may have no safe body motions. Text and the original menu must still work.
        static bool CheckHomeChat(LovePlusLoverFreeTimePanel menu)
        {
            var free = Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime");
            var player = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            var panel = Get<LovePlusAiPanel>("meetingPanel");
            if (homeChat == 0)
            {
                if (checkOpening && menu.OpeningId == null)
                {
                    if (openingDeadline == 0) openingDeadline = EditorApplication.timeSinceStartup + 15;
                    Require(panel == null && menu.CanOfferDateOpening && EditorApplication.timeSinceStartup < openingDeadline,
                        "No spontaneous opening on the seated menu.");
                    return true;
                }
                dateTicket = free.CreateAllWaitTicket();
                dateOwner = player.MotionOwner;
                dateBase = player.CurrentMotionSelector;
                Capture("home-chat-menu");
                if (checkOpening)
                {
                    var card = menu.Root.transform.Find("Date opening") as RectTransform;
                    var camera = menu.Root.transform.Find("Free Time Action") as RectTransform;
                    Require(panel == null && !free.IsComplete(dateTicket) && card != null &&
                        (camera == null || card.anchoredPosition.y + card.rect.yMax < camera.anchoredPosition.y + camera.rect.yMin),
                        "Seated opening stole the menu or missed the upper strip.");
                    menu.Root.GetComponentsInChildren<Button>().Single(b => b.transform.parent.name == "Reply now").onClick.Invoke();
                    Get<LovePlusCompanionOptions>("companionOptions").ReflectionRooms.Clear();
                }
                else menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Chat during free time").onClick.Invoke();
                panel = Get<LovePlusAiPanel>("meetingPanel");
                Require(panel != null && !free.IsComplete(dateTicket), "Cannot open chat at home.");
                var chat = Get<LovePlusAiConversation>("meetingConversation");
                Require(chat.MotionMenu != null && chat.SharedMessages != null, "Missing shared conversation at home.");
                homeTurns = Get<LovePlusAiRoomLink>("meetingLink").Memory.ForGirl(fixtureGirl).floors.Count;
                if (checkOpening)
                {
                    Require(menu.OpeningId == null && panel.Transcript.Contains(LovePlusPromiseMarkersSmoke.OpeningLine),
                        "Missing opening on entering the conversation.");
                    Capture("home-opening-reply");
                }
                chat.RoomReply = (request, trace, token) => {
                    if (checkOpening) Require(request.Count(r => r.role == "assistant" &&
                        r.content.Contains(LovePlusPromiseMarkersSmoke.OpeningLine)) == 1 &&
                        request.Last().role == "user" && request.Last().content.Contains("学会了") &&
                        request.All(r => !r.content.Contains("不能展示的动机")), "Wrong speaker, duplicate or leaked private motive.");
                    return Task.FromResult(new LovePlusAiReply {
                        text = "好呀，我去拿笔。", text_ja = "うん、ペンを取ってくるね。", expression = "face_005", gaze = "player"
                    });
                };
                panel.Input.text = checkOpening ? "学会了，我把做法写给你吧？" : "要一起学习吗？";
                panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                homeChat = 1;
                dateDeadline = EditorApplication.timeSinceStartup + 30;
                return true;
            }
            Require(panel != null && !free.IsComplete(dateTicket) && EditorApplication.timeSinceStartup < dateDeadline,
                "Lost menu or timed out at home.");
            if (panel.Busy) return true;
            var memory = Get<LovePlusAiRoomLink>("meetingLink").Memory;
            var floors = memory.ForGirl(fixtureGirl).floors;
            Require(panel.Transcript.Contains("好呀，我去拿笔。") && panel.Status == "" && panel.Input.interactable &&
                !memory.SaveFailed && floors.Count == homeTurns + 1 && floors.Last().channel == "约会",
                "Missing reply or unsaved chat at home: " + panel.Status);
            Capture("home-chat-reply");
            panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Back").onClick.Invoke();
            Require(!free.IsComplete(dateTicket) && menu.Root.GetComponent<CanvasGroup>().alpha > 0 &&
                player.MotionOwner == dateOwner && player.CurrentMotionSelector == dateBase,
                "Chat disrupted the seated date.");
            Capture("home-chat-return");
            if (checkOpening)
            {
                Require(floors.Count(f => f.HerOpening) == 1 && menu.OpeningId == null && !menu.CanOfferDateOpening,
                    "Opening repeated after returning to the same date.");
                Debug.Log("LOVEPLUS_DATE_OPENING_OK live menu reply transcript resume");
            }
            Debug.Log($"LOVEPLUS_HOME_DATE_CHAT_OK base={dateBase} mode={free.Request.Mode}");
            homeChat = 2;
            return true;
        }

        static bool CheckDateDialogue(LovePlusLoverFreeTimePanel menu)
        {
            if (!dateMotionProof) return false;
            if (checkStop && !stopClicked && activeDate.Date.Stage == 14 && menu.Stops?.Personal == true)
                return CheckInvitation(menu);
            if (checkStop && !stopClicked && activeDate.Date.Stage == 14 && dateBeat is 0 or 3)
                Debug.Log("DATE_STOP_MENU candidates=" + string.Join(",", menu.Stops?.Candidates.Select(x => x.spot) ?? Array.Empty<int>()) +
                    " enabled=" + string.Join(",", menu.Root.GetComponentsInChildren<Button>().Where(b => b.IsInteractable()).Select(b => b.name)));
            if (checkHomeChat && homeChat < 2 && activeDate.Date.Stage == 27 &&
                Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime")?.Request?.Mode == 8)
            {
                if (checkStop && stopClicked)
                    Require(!menu.CanOfferDateOpening, "No second unsolicited opening after a next-stop proposal.");
                return CheckHomeChat(menu);
            }
            if (dateBeat == 3) return false;
            var player = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            var free = Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime");
            var panel = Get<LovePlusAiPanel>("meetingPanel");
            if (dateBeat == 0)
            {
                if (player?.DateBodyReady(fixtureGirl) != true ||
                    !(bool)typeof(LovePlusDemoBootstrap).GetProperty("DateShotVisible", Private).GetValue(demo))
                    return false;
                dateBase = player.CurrentMotionSelector;
                var preview = new LovePlusDialogueMotions(fixtureGirl, player.MotionVariantFor(fixtureGirl),
                    dateBase, Array.Empty<string>(), id => player.DateClipAvailable(id, fixtureGirl));
                if (preview.Count < 2) return false;
                dateOwner = player.MotionOwner;
                dateFace = player.ActivePresentation.CurrentFaceSelector;
                dateTicket = free.CreateAllWaitTicket();
                Debug.Log($"DATE_TEST_ENTER base={dateBase} pool={preview.Count}");
                menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Chat during free time").onClick.Invoke();
                panel = Get<LovePlusAiPanel>("meetingPanel");
                Require(panel != null && !free.IsComplete(dateTicket), "Chat consumed the date menu.");
                var chat = Get<LovePlusAiConversation>("meetingConversation");
                var offer = chat.MotionMenu;
                chat.MotionMenu = q => {
                    var menuNow = offer(q);
                    dateIds = menuNow.Keys.Take(2).ToArray();
                    return menuNow;
                };
                chat.RoomReply = (request, trace, token) => {
                    Require(dateIds.Length == 2 && request[0].content.Contains("约会") &&
                        request[0].content.Contains("gaze") && request[0].content.Contains("secondary_motion"),
                        "Date prompt/motion menu missing.");
                    return Task.FromResult(new LovePlusAiReply { text="好呀。", text_ja="うん。", expression="face_005",
                        gaze="player", motion=LovePlusAiPerformanceCatalog.MotionId(dateIds[0]),
                        secondary_motion=LovePlusAiPerformanceCatalog.MotionId(dateIds[1]) });
                };
                panel.Input.text = "做两个适合现在姿势的小动作吧。";
                panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                dateBeat = 1;
                dateDeadline = EditorApplication.timeSinceStartup + 30;
                return true;
            }
            Require(panel != null && !free.IsComplete(dateTicket), "Lost free-time ticket during chat.");
            Require(player.MotionOwner == dateOwner && player.CurrentMotionSelector == dateBase && !player.HasQueuedMotion,
                "AI changed scripted motion ownership.");
            Require(EditorApplication.timeSinceStartup < dateDeadline,
                $"Missing beat {dateBeat} active={player.DateMotionSelector} base={dateBase} busy={panel.Busy}");
            if (dateIds == null || player.DateMotionSelector != dateIds[dateBeat - 1] || player.DateMotionElapsed < .5f) return true;
            Require(player.ActivePresentation.CurrentFaceSelector == 5 && player.DateLookTarget == true, "Date expression was overwritten.");
            Capture("date-talk-" + dateBeat);
            Debug.Log($"DATE_TEST_PLAY beat={dateBeat} motion={player.DateMotionSelector} t={player.DateMotionElapsed}");
            if (++dateBeat < 3) return true;
            panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Back").onClick.Invoke();
            Require(!free.IsComplete(dateTicket) && menu.Root.GetComponent<CanvasGroup>().alpha > 0 &&
                player.DateMotionSelector == null && player.DateLookTarget == null && player.MotionOwner == dateOwner &&
                player.ActivePresentation.CurrentFaceSelector == dateFace, "Date gesture leaked on exit.");
            Debug.Log("LOVEPLUS_DATE_DIALOGUE_OK");
            if (checkOpening) SeedHomeOpening();
            return true;
        }

        static bool CheckInvitation(LovePlusLoverFreeTimePanel menu)
        {
            var free = Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime");
            var actor = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            if (stopDeadline == 0)
            {
                stopDeadline = EditorApplication.timeSinceStartup + 6;
                dateTicket = free.CreateAllWaitTicket();
                dateOwner = actor.MotionOwner;
                dateBase = actor.CurrentMotionSelector;
            }
            Button Control(string id) => menu.Root.GetComponentsInChildren<Button>().SingleOrDefault(b => b.transform.parent.name == id);
            var skip = Control("Skip invitation beat");
            if (skip == null)
            {
                Require(EditorApplication.timeSinceStartup < stopDeadline, "Director did not find a safe shot. " +
                    $"cue={menu.Approach}, body={actor.DateBodyReady(fixtureGirl)}, " +
                    $"visible={typeof(LovePlusDemoBootstrap).GetProperty("DateShotVisible", Private).GetValue(demo)}, " +
                    $"look={actor.DateLookTarget}, face={actor.ActivePresentation?.CurrentFaceSelector}");
                return true;
            }
            Require(menu.Approach == "shy" && actor.DateLookTarget.HasValue &&
                menu.Stops.Conversation.Contains("电影院") && !menu.Stops.Conversation.Contains("不能展示的动机"),
                "Unverified or private content in live invitation.");
            var question = (RectTransform)skip.transform.parent.parent;
            var corners = new Vector3[4];
            var frame = (RectTransform)menu.Root.transform;
            void CheckPlacement()
            {
                question.GetWorldCorners(corners);
                float top = frame.InverseTransformPoint(corners[1]).y;
                Require(frame.InverseTransformPoint(corners[0]).y > frame.rect.center.y &&
                    frame.InverseTransformPoint(corners[0]).x >= frame.rect.xMin - .5f &&
                    frame.InverseTransformPoint(corners[2]).x <= frame.rect.xMax + .5f &&
                    top <= frame.rect.yMax - 56, "Invitation is clipped or overlaps the date shot.");
                foreach (var id in new[] { "Free Time Action", "Chat during free time" })
                    if (frame.Find(id) is RectTransform control)
                    {
                        control.GetWorldCorners(corners);
                        Require(top < frame.InverseTransformPoint(corners[0]).y, "Invitation overlaps " + id);
                    }
            }
            Capture("date-invitation", CheckPlacement);
            LovePlusScenarioCapture.Capture(demo, output, "date-invitation-tall", 720, 1640, verify: CheckPlacement);
            skip.onClick.Invoke();
            Require(!free.IsComplete(dateTicket) && !menu.CanPlayInvitationBeat && actor.DateLookTarget == null &&
                actor.CurrentMotionSelector == dateBase && actor.MotionOwner == dateOwner, "Skip consumed the menu or changed motion.");
            var stop = menu.Stops;
            Control("Accept stop").onClick.Invoke();
            Require(stop.Conversation.Contains("他答应了") && free.Task.EndRequested,
                "Positive answer did not submit the actual native menu.");
            stopClicked = true;
            menus++;
            Debug.Log("DATE_STOP_LIVE_OK skipped and accepted");
            return true;
        }
    }
}
