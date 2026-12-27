using System;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using Life = LovePlus.Scenario.LovePlusCompanionLife;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo.Editor
{
    // Run in a graphical Editor with -executeMethod LovePlus.Demo.Editor.LovePlusPromiseMarkersSmoke.Run -quit.
    public static class LovePlusPromiseMarkersSmoke
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        internal const string OpeningLine = "上次你说想学做面，后来怎么样了？";

        internal static void SeedOpening(Journal journal, string slot, int girl, string key, DateTime day)
        {
            var stamp = day.Date.AddHours(-5).ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
            var source = new Journal.Turn {
                id = Guid.NewGuid().ToString("N"), sent = "我准备跟妈妈学做面。", received = "我也想尝一口。",
                sentAt = new[] { stamp }, repliedAt = stamp, personal = true, expanded = true, world = true
            };
            Check(journal.AddTurn(slot, girl, key, source), "missing original message");
            var wish = new LovePlusCompanionSelf.Item {
                id = Guid.NewGuid().ToString("N"), kind = "wish", phase = "open", need = "curiosity",
                opener = OpeningLine, meaning = "想听听做面的事", motive = "不能展示的动机",
                since = day.Date.Ticks, changed = day.Date.Ticks,
                sources = new[] { LovePlusCompanionSelf.Source("t", source.id) }
            };
            var life = journal.Read(slot, girl, key).life;
            life.self = new LovePlusCompanionSelf { last = wish.changed, items = { wish } };
            journal.SaveLife(slot, girl, key, life);
        }

        public static void Run()
        {
            var day = new DateTime(2026, 12, 25);
            const string made = "2026-12-20", target = "2026-12-25", food = "圣诞节吃汉堡";
            var life = new Life();
            Check(life.Remember(Life.Promise, "一起去看灯饰", made, target) &&
                life.Remember(Life.Promise, food, made, target) &&
                life.Remember(Life.Promise, "明天去吃寿司", made, "2026-12-26", true) &&
                life.Remember(Life.Promise, "吃快餐", made) &&
                life.Remember(Life.Preference, "喜欢吃汉堡", made) &&
                life.Remember(Life.Promise, "吃午餐", made, "2026-12-27"), "note fixtures");
            life.notes.Last().done = true;
            var promises = LovePlusPromiseMarkers.Confirmed(life);
            Check(promises.Count == 1 && promises[day].Count() == 2 &&
                LovePlusPromiseMarkers.MealLabel(promises[day]) == "约定 · 汉堡", "only agreed target day");
            Check(LovePlusPromiseMarkers.MealLabel(new[] { "一起看灯饰", "汉堡店门口见", "不吃汉堡了" }) == null &&
                LovePlusPromiseMarkers.MealLabel(new[] { "去吃饭" }) == "用餐约定", "meal intent");
            Check(LovePlusPromiseMarkers.MealLabel(new[] { "圣诞节一起去新十羽野的汉堡店" }) == "约定 · 汉堡",
                "existing restaurant promise");
            var output = Path.GetFullPath("Builds/tmp/promises");
            Directory.CreateDirectory(output);
            var journal = new Journal(Path.Combine(output, Guid.NewGuid().ToString("N")));
            var key = Journal.Fingerprint("local");
            journal.SaveLife("save01", 0, key, life);
            Check(journal.ReadNotebook("save01", 0, key).notes.Count == 6 &&
                journal.ReadNotebook("save01", 1, key).notes.Count == 0 &&
                journal.ReadNotebook("save02", 0, key).notes.Count == 0 &&
                journal.ReadNotebook("save01", 0, Journal.Fingerprint("older")).notes.Count == 0, "snapshot isolation");

            var holder = new GameObject("Inactive host");
            holder.SetActive(false);
            var root = new GameObject("Promise fixture", typeof(RectTransform), typeof(Canvas));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)root.transform).sizeDelta = new Vector2(270, 530);
            var safe = LovePlusOriginalLayoutUi.Rect("Safe area", root.transform, Vector2.zero, new Vector2(270, 530));
            var host = holder.AddComponent<LovePlusDemoBootstrap>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, flags).SetValue(host, value);
            object Call(string name, params object[] args) => typeof(LovePlusDemoBootstrap).GetMethod(name, flags).Invoke(host, args);
            Text Label(string name) => root.GetComponentsInChildren<Text>().SingleOrDefault(t => t.name == name);
            void Capture(string name, int height = 530)
            {
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    LovePlusOriginalCalendarSmokeTest.Capture(canvas, 270, height, name, output);
            }
            try
            {
                var font = LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular");
                var save = new LovePlusPersistentSession(new LovePlusJsonSaveStore(output), localNowProvider: () => day);
                save.Progression.OpeningProfile.SetRoomStyle(1);
                save.StoryMode.BeginOpening(); save.StoryMode.CompleteOpening();
                save.Progression.FriendMode.Complete(0);
                save.Progression.LoverMode.CompleteConfession(0, save.Progression.Relationship(0), save.Progression.Calendar.OriginalDate);
                save.StoryMode.CompleteFriendMode();
                var story = new LovePlusStoryModeSession(save.Progression, save.ScenarioState, save.StoryMode,
                    LovePlusStoryModeDemoContent.Create(), null);
                story.InitializeLoverHome(enterHome: false, observedTime: day);
                var town = new LovePlusLoverTownMap(save.ScenarioState);
                var names = LovePlusFriendMailTextCatalog.LoadFromResources();
                Set("canvas", canvas); Set("safeAreaRoot", safe); Set("uiFont", font);
                Set("persistentSession", save); Set("storyModeSession", story); Set("gallerySaveRoot", output);
                var options = new LovePlusCompanionOptions { Record = true };
                Set("companionOptions", options);
                var pending = new Journal.Pending();
                pending.StageLife(life);
                Set("pendingOwner", save); Set("pendingMemory", pending); Set("pendingGirl", 1);
                Check(Call("ReadCompanionPromises") == null, "no foreign pending notes");
                Set("pendingGirl", 0);
                options.Record = false;
                Check(Call("ReadCompanionPromises") == null, "notebook off");
                options.Record = true;
                Call("ShowLoverCalendar");
                (typeof(LovePlusDemoBootstrap).GetField("loverCalendarTutorial", flags).GetValue(host) as IDisposable)?.Dispose();
                var view = root.GetComponentInChildren<LovePlusOriginalCalendarUi>();
                Check(Label("Promise mark") != null && Label("Promise count").text == "2条", "marked day and count");
                Check(Label("Promise mark").transform.GetSiblingIndex() >
                    ((RectTransform)typeof(LovePlusOriginalCalendarUi).GetField("cursor", flags).GetValue(view)).GetSiblingIndex(),
                    "selection ring must stay behind the promise marker");
                Capture("calendar");
                view.SelectDate(day.AddDays(1));
                Check(Label("Promise preview") == null, "tentative date and cleared details");
                view.MoveMonth(1);
                Check(Label("Promise mark") == null, "old month cleared");
                view.SelectDate(day);
                Check(Label("Promise mark") != null, "rebuild month");
                Call("HideLoverCalendar");

                var planner = new LovePlusLoverSchedulePlanningSession(save.Progression, save.ScenarioState,
                    story.LoverCurrentDay, (_, plan) => Enumerable.Range(0, 4).Select(i =>
                        new[] { new LovePlusLoverScheduleCandidate(plan.Record(i).Category, plan.Record(i).Event) }).ToArray());
                Set("loverPlanningSession", planner);
                Call("RenderLoverOriginalSchedule", -1);
                var bar = Label("Promise heading").transform.parent;
                Check(Label("Promise preview").text == "一起去看灯饰 · 圣诞节吃汉堡", "schedule reminder");
                Capture("schedule");
                bar.GetComponentInChildren<Button>().onClick.Invoke();
                var detail = root.GetComponentInChildren<LovePlusInformationDialog>();
                Check(detail.MessageLabel.text.Contains(food) && !detail.MessageLabel.supportRichText, "safe full text");
                Capture("details");
                detail.ConfirmButton.onClick.Invoke();
                Check(!planner.IsCommitted && !root.GetComponentInChildren<LovePlusInformationDialog>(), "read-only close");
                // Keep the reminder separate from the first timeslot on a short viewport.
                safe.sizeDelta = new Vector2(270, 420);
                Canvas.ForceUpdateCanvases();
                var row = (RectTransform)bar.parent.Find("Lover Plan Action 0");
                Check(bar.localPosition.y - LovePlusPromiseMarkers.Height * bar.localScale.y / 2 >
                    row.localPosition.y + row.sizeDelta.y * row.localScale.y / 2, "short screen row overlap");
                safe.sizeDelta = new Vector2(270, 530);
                bar.parent.gameObject.SetActive(false);
                Call("SetLoverRoomPageTitle", "");
                var longText = "<b>保留原文</b>" + new string('约', 106);
                var longBar = LovePlusPromiseMarkers.Banner(safe, safe, font, day, new[] { longText }, true);
                Check(Label("Promise preview").text.EndsWith("…") && !Label("Promise preview").supportRichText, "plain preview");
                longBar.GetComponentInChildren<Button>().onClick.Invoke();
                var full = root.GetComponentInChildren<LovePlusInformationDialog>();
                Check(full.MessageLabel.text == longText, "no data loss in full text");
                full.ConfirmButton.onClick.Invoke();
                longBar.gameObject.SetActive(false);

                var menuRoot = LovePlusOriginalLayoutUi.Rect("Free time", root.transform, Vector2.zero, new Vector2(270, 530));
                using var panel = new LovePlusLoverFreeTimePanel(menuRoot, font,
                    i => (string)Call("ResolveLoverDateMenuText", i)) { Meal = LovePlusDateMeal.Find(promises[day]) };
                using var session = new LovePlusLoverFreeTimeSession(panel.Show, panel.Close);
                var snapshot = new LovePlusLoverDateScriptState().CaptureSnapshot();
                snapshot.extra_spots_remaining = 2;
                foreach (byte remaining in new byte[] { 1, 2 })
                {
                    snapshot.invite_to_eat_rest = remaining;
                    session.Start(LovePlusLoverFreeTimeRequest.ForDate(0, LovePlusLoverDateScriptState.Restore(snapshot), 0));
                    var badge = Label("Meal promise text");
                    var button = badge.GetComponentInParent<LovePlusChoiceButton>();
                    Check(!badge.raycastTarget && button.Label.text == "去吃点东西" && button.name == "Free Time Menu " + (5 + remaining),
                        "meal decoration on correct button");
                    panel.OfferDateSuggestion("爱花");
                    Check(Label("Meal question") == null, "private planning disabled");
                    if (remaining == 1) Capture("meal");
                    button.onClick.Invoke();
                    Check(session.EndType == 1 && panel.Root == null, "original meal result");
                }
                var meal = panel.Meal = LovePlusDateMeal.Find(promises[day], true);
                snapshot.invite_to_eat_rest = 0;
                session.Start(LovePlusLoverFreeTimeRequest.ForDate(0, LovePlusLoverDateScriptState.Restore(snapshot), 0));
                panel.OfferDateSuggestion("爱花");
                Check(Label("Meal promise text") == null && meal.Conversation == null, "unavailable meal stays unavailable");
                session.Start(LovePlusLoverFreeTimeRequest.ForPlayerRoom(0, null, null));
                panel.OfferDateSuggestion("爱花");
                Check(Label("Meal promise text") == null && meal.Conversation == null, "DVD and music IDs cannot acquire meal marker");
                session.End();

                snapshot.invite_to_eat_rest = 2;
                void ShowMeal(Func<LovePlusDateMeal> candidate = null)
                {
                    session.Start(LovePlusLoverFreeTimeRequest.ForDate(0, LovePlusLoverDateScriptState.Restore(snapshot), 0));
                    panel.OfferDateSuggestion("爱花", candidate == null ? null :
                        new LovePlusLoverFreeTimePanel.Suggestion((_, _) => (candidate(), null, null)));
                }
                menuRoot.sizeDelta = new Vector2(240, 180);
                ShowMeal();
                Check(Label("Meal question") == null && Label("Meal promise text") != null &&
                    meal.Conversation == null, "short window keeps original controls and postpones invitation");
                session.End();
                menuRoot.sizeDelta = new Vector2(270, 420);
                ShowMeal(() => throw new InvalidOperationException("a wish overrode a promise"));
                panel.OfferDateSuggestion("爱花");
                Check(Label("Meal speaker").text == "爱花" && Label("Meal question").text.Contains("汉堡") &&
                    meal.Conversation.Contains(Label("Meal question").text) && meal.OrderFact == null, "offered once, not ordered");
                Capture("invite");
                var stale = Label("Later label").transform.parent.GetComponentInChildren<Button>().onClick;
                stale.Invoke();
                Check(Label("Meal question") == null && Label("Meal promise text") != null && session.Request != null &&
                    meal.Conversation.Contains("别再催"), "later preserves the menu");
                session.End();
                ShowMeal();
                Check(Label("Meal question") == null, "no nag on the next stop");
                session.End();
                menuRoot.sizeDelta = new Vector2(270, 530);
                meal = panel.Meal = LovePlusDateMeal.Find(promises[day], true);
                ShowMeal();
                stale.Invoke();
                Check(Label("Meal question") != null && !meal.Conversation.Contains("再逛逛"), "new date, stale defer");
                Label("Meal promise text").GetComponentInParent<LovePlusChoiceButton>().onClick.Invoke();
                Check(session.EndType == 1 && panel.Root == null && meal.OrderFact == null &&
                    meal.Conversation.Contains("他选了") && !life.notes[1].done, "native choice, no assumed order");
                Check(Enumerable.Range(0, 3).Select(g => LovePlusDateMeal.Find(promises[day], true).Ask((uint)g))
                    .Distinct().Count() == 3, "distinct voices");

                // A shared room with an unspoken wish, but no promise. Read a
                // real game menu and the saved journal without calling a provider.
                var topics = LovePlusDemoBootstrap.MealTopics(day.Month);
                Check(topics.Contains("汉堡") && !topics.Contains("肯德基"), "seasonal menu topics");
                var own = new LovePlusCompanionOptions {
                    Record = true, Share = true, Personal = true, World = true, Online = true,
                    Key = "fixture", Url = "https://fixture.invalid/v1", Model = "fixture"
                };
                Check(own.SaveMemoryConnection(LovePlusCompanionOptions.ReflectionModelIndex,
                    LovePlusCompanionOptions.MemoryModelMode.ConversationModel, new LovePlusMemoryEndpoint(), null, -1),
                    "test reflection configuration");
                const string ownSlot = "save02";
                var id = journal.EnsureRoomId(ownSlot, 0, key);
                own.DateChats.Add(id);
                var thought = new LovePlusCompanionSelf.Item {
                    id = Guid.NewGuid().ToString("N"), kind = "wish", phase = "open", need = "choice",
                    meal = "汉堡", meaning = "这次想自己选", motive = "不能展示的动机",
                    since = day.Ticks, changed = day.Ticks, sources = new[] { LovePlusCompanionSelf.Source("w", target) }
                };
                var ownLife = new Life { self = new LovePlusCompanionSelf { last = day.Ticks, items = { thought } } };
                journal.SaveLife(ownSlot, 0, key, ownLife);
                LovePlusDateMeal Wish() => LovePlusAiRoomLink.Open(own, journal, ownSlot, key, 0, 0, null)
                    ?.DateWish(day.AddHours(14), day.Month, true, Array.Empty<LovePlusCompanionWorld.Place>()).meal;
                Check(Wish() == null, "date grant alone cannot use private thought");
                own.ReflectionRooms.Add(id);
                Check(Wish()?.Topic == "汉堡", "authorized room reads persisted wish");
                own.DateChats.Clear();
                Check(Wish() == null, "date grant required");
                own.DateChats.Add(id);
                panel.Meal = LovePlusDateMeal.Recorder();
                LovePlusDateMeal Unexpected() => throw new InvalidOperationException("ineligible menu requested a wish");
                snapshot.invite_to_eat_rest = 0;
                ShowMeal(Unexpected);
                session.End();
                session.Start(LovePlusLoverFreeTimeRequest.ForPlayerRoom(0, null, null));
                panel.OfferDateSuggestion("爱花", (_, _) => (Unexpected(), null, null));
                session.End();
                snapshot.invite_to_eat_rest = 2;
                menuRoot.sizeDelta = new Vector2(240, 180);
                ShowMeal(Unexpected);
                session.End();
                menuRoot.sizeDelta = new Vector2(270, 530);
                ShowMeal(Wish);
                Check(Label("Meal question").text.Contains("汉堡") && !Label("Meal question").text.Contains("说好") &&
                    !panel.CanOfferDateOpening &&
                    !Label("Meal question").text.Contains(thought.motive) && Label("Meal promise text").text == "她想吃 · 汉堡" &&
                    panel.Meal.ProposalFact != null && !panel.Meal.HasPromise && ownLife.notes.Count == 0,
                    "personal invitation, not a promise or a purchase");
                Capture("own-meal");
                Label("Later label").transform.parent.GetComponentInChildren<Button>().onClick.Invoke();
                Check(Label("Meal question") == null && Label("Meal promise text") == null &&
                    panel.Meal.ProposalFact.Contains("逛逛") && panel.Meal.OrderFact == null &&
                    !panel.Meal.Highlight("汉堡包") && session.Request != null, "defer hides personal hints only");
                session.End();
                ShowMeal(Unexpected);
                Check(Label("Meal question") == null, "do not ask again at the next stop");
                session.End();
                panel.Meal = LovePlusDateMeal.Recorder();
                ShowMeal(Wish);
                Label("Meal promise text").GetComponentInParent<LovePlusChoiceButton>().onClick.Invoke();
                var personal = panel.Meal;
                Check(session.EndType == 1 && personal.Conversation.Contains("他选了") && personal.OrderFact == null,
                    "live button commits to the correct suggestion");
                using (var dishes = new LovePlusLoverFoodMenuPanel(menuRoot, font, new[] { 10, 11, 12 },
                    n => n == 10 ? "双层汉堡" : n == 11 ? "芝士汉堡" : "汉堡肉咖喱", _ => 20, n => n != 10,
                    _ => false, () => 30, highlight: personal.Highlight, suggestion: personal.Personal))
                {
                    var marked = dishes.Root.GetComponentsInChildren<Text>().Where(t => t.text.StartsWith("【")).ToArray();
                    Check(marked.Length == 1 && marked[0].text == "【她想吃】芝士汉堡", "no promise or unaffordable hints");
                    Capture("own-dish");
                }
                Debug.Log("DATE_INITIATIVE_UI_OK topics=" + string.Join(",", topics));

                var cinema = new LovePlusCompanionWorld.Place { spot = 3, name = "电影院", favorite = true };
                var zoo = new LovePlusCompanionWorld.Place { spot = 403, name = "山上动物园" };
                var park = new LovePlusCompanionWorld.Place { spot = 1, name = "喷泉公园" };
                var choices = new[] { cinema, zoo, park };
                var stops = panel.Stops = new LovePlusDateStops(new[] { "约好去动物园", "不去电影院", "看灯饰" }, choices, true);
                Check(stops.Pins(new[] { 1, 3, 403 }).Keys.SequenceEqual(new[] { 403 }), "only explicit unnegated stops");
                stops.Preview(new[] { 403 }, new[] { 3 }, 2, 12);
                Check(stops.Label == null && stops.Ask(0) == null, "no repeat visit");
                stops.Preview(Array.Empty<int>(), new[] { 3, 1 }, 2, 12, 2);
                panel.Meal = LovePlusDateMeal.Recorder();
                ShowMeal();
                Check(Label("Meal promise text") == null && Label("Destination promise text").text.Contains("换个") &&
                    Label("Meal question").text.Contains("下雨") && Label("Meal question").text.Contains("电影院"),
                    "rain alternative from allowed indoor places");
                Capture("rain");
                Check(stops.Pins(new[] { 3, 1 }).Single().Value == "她提议" &&
                    stops.Pins(new[] { 1 }).Count == 0 && stops.Pins(new[] { 403, 3 })[403] == "约定", "pins recheck retained options");
                Label("Later label").transform.parent.GetComponentInChildren<Button>().onClick.Invoke();
                Check(stops.Pins(new[] { 3 }).Count == 0 && stops.Conversation.Contains("不再催"), "deferred stop hides the alternative");
                session.End();
                stops = panel.Stops = new LovePlusDateStops(new[] { "看电影" }, choices, true);
                stops.Preview(Array.Empty<int>(), new[] { 3 }, 0, 16);
                snapshot.extra_spots_remaining = 1;
                ShowMeal();
                Check(Label("Destination promise text").text.Contains("电影院") && Label("Meal question").text.Contains("电影院"),
                    "movie alias on second-stop button");
                Capture("movie");
                Label("Destination promise text").GetComponentInParent<LovePlusChoiceButton>().onClick.Invoke();
                Check(session.EndType == 5 && stops.Conversation.Contains("到访只认") && panel.Root == null, "original extra stop choice");

                cinema.accessible = true;
                park.accessible = true;
                foreach (var taste in new[] { -1, 0, 1, 2 })
                {
                    var offer = new LovePlusDateStops(Array.Empty<string>(), choices, true);
                    offer.Preview(Array.Empty<int>(), new[] { 1, 3 }, 0, 16, taste, "测试片名");
                    Check(offer.Candidates.Any(p => p.spot == 3) == (taste > 0) &&
                        offer.Candidates.Any(p => p.spot == 3 && p.favorite) == (taste == 2) &&
                        offer.Candidates.Any(p => p.spot == 1) && cinema.favorite, "personal cinema preflight and isolation");
                    Check((offer.AskPersonal(0, 3)?.Contains("测试片名") == true) == (taste == 2),
                        "only positively matched programmes are mentioned");
                }
                var first = new LovePlusDateStops(new[] { "约好在喷泉公园散步" }, choices, true);
                first.Preview(Array.Empty<int>(), new[] { 1, 3 }, 0, 16);
                Check(first.HasPending && first.AskPersonal(0, 3) == null, "respect an outstanding stop");
                first.Preview(new[] { 10001 }, new[] { 1, 3 }, 0, 16, 2);
                Check(!first.HasPending && first.AskPersonal(0, 3) != null &&
                    first.Pins(new[] { 1, 3 }).Single().Key == 3, "a completed first stop frees the next choice");
                thought.meal = null;
                thought.nextSpot = cinema.spot;
                thought.approach = "shy";
                ownLife.self.revision++;
                journal.SaveLife(ownSlot, 0, key, ownLife);
                panel.Meal = LovePlusDateMeal.Recorder();
                var visits = new LovePlusLoverDateLocationVisits();
                visits.Append(10001); // a submap of the first stop, root 1
                LovePlusDateStops PreviewStops()
                {
                    var proposed = panel.Stops = new LovePlusDateStops(Array.Empty<string>(), choices, true);
                    proposed.Preview(new[] { 10001 }, new[] { 1, 3 }, 0, 16, 2);
                    Check(proposed.Candidates.Single().spot == cinema.spot && proposed.Pins(new[] { 3 }).Count == 0,
                        "only new places can be proposed, preview alone cannot add a pin");
                    return proposed;
                }
                bool liveMenu = true;
                void ShowStops()
                {
                    session.Start(LovePlusLoverFreeTimeRequest.ForDate(0, LovePlusLoverDateScriptState.Restore(snapshot), 0));
                    panel.OfferDateSuggestion("爱花", (dining, available) =>
                        LovePlusAiRoomLink.Open(own, journal, ownSlot, key, 0, 0, null)
                            .DateWish(day.AddHours(14), day.Month, dining, available), () => liveMenu);
                }
                stops = PreviewStops();
                own.ReflectionRooms.Clear();
                ShowStops();
                Check(Label("Meal question") == null, "no private next stop when reflection consent is off");
                session.End();
                own.ReflectionRooms.Add(id);
                snapshot.extra_spots_remaining = 0;
                ShowStops();
                Check(Label("Meal question") == null && !stops.Personal, "cannot suggest a disabled menu action");
                session.End();
                snapshot.extra_spots_remaining = 2;
                panel.Meal = LovePlusDateMeal.Find(promises[day], true);
                ShowStops();
                Check(!stops.Personal && Label("Meal question").text.Contains("说好"), "the real meal plan takes precedence");
                session.End();
                panel.Meal = LovePlusDateMeal.Recorder();
                ShowStops();
                Check(Label("Meal question").text.Contains("电影院") && !Label("Meal question").text.Contains("说好") &&
                    !Label("Meal question").text.Contains(thought.motive) && Label("Destination promise text").text == "她想去 · 电影院" &&
                    stops.Personal && !stops.HasGoals && ownLife.notes.Count == 0,
                    "the private wish leads to an optional question without writing an appointment");
                Capture("own-stop");
                int restored = 0;
                Check(panel.CanPlayInvitationBeat && panel.Approach == "shy", "approved cue survives the journal read");
                panel.StartInvitationBeat(() => restored++);
                Capture("own-stop-beat");
                Label("Skip label").transform.parent.GetComponentInChildren<Button>().onClick.Invoke();
                Check(restored == 1 && !panel.CanPlayInvitationBeat && Label("Reply label").text == "好啊" &&
                    !stops.Conversation.Contains("答应了"), "skipping does not accept or defer");
                Label("Later label").transform.parent.GetComponentInChildren<Button>().onClick.Invoke();
                Check(Label("Destination promise text") == null && stops.Pins(new[] { 3 }).Count == 0 &&
                    stops.ProposalFact(visits.CaptureSnapshot()).Contains("再逛逛"), "defer removes only her suggestion");
                var declined = stops.ProposalFact(null);
                session.End();
                ShowMeal(Unexpected);
                Check(Label("Meal question") == null, "a deferred stop cannot cause a second prompt");
                session.End();
                stops = PreviewStops();
                snapshot.extra_spots_remaining = 1;
                snapshot.invite_to_eat_rest = 0;
                void Accept()
                {
                    ShowStops();
                    panel.StartInvitationBeat(() => restored++);
                    var accept = Label("Reply label").transform.parent.GetComponentInChildren<Button>();
                    var click = accept.onClick;
                    liveMenu = false;
                    click.Invoke();
                    Check(panel.Root != null && !stops.Conversation.Contains("他答应了"), "stale answer rejected");
                    liveMenu = true;
                    click.Invoke();
                    click.Invoke();
                    Check(session.EndType == 5 && panel.Root == null && stops.Conversation.Contains("他答应了"),
                        "explicit answer uses the original enabled branch exactly once");
                }
                Accept();
                Check(restored == 2 && stops.ProposalFact(null).Contains("没打开地图"), "handoff interrupts beat, no invented map");
                var noMap = stops.ProposalFact(null);
                stops.ClearPreview();
                stops.OpenMap(new[] { 3 });
                stops.Select(3);
                Check(stops.ProposalFact(null).Contains("没打开地图") && stops.Pins(new[] { 3 }).Count == 0,
                    "later free time cannot supply the missing map");
                stops = PreviewStops();
                Accept();
                stops.OpenMap(new[] { 1 });
                stops.Select(3);
                stops.Select(1);
                stops.Select(3);
                Check(stops.ProposalFact(null).Contains("没有这里") && stops.ProposalFact(null).Contains("选了别处") &&
                    !stops.ProposalFact(null).Contains("选了这里"), "a diverging retained menu overrides the preview");
                var elsewhere = stops.ProposalFact(null);
                stops = PreviewStops();
                Accept();
                stops.OpenMap(new[] { 1, 3 });
                stops.Select(3);
                stops.Select(1);
                Check(stops.ProposalFact(null).Contains("他答应了") && stops.ProposalFact(null).Contains("选了这里") &&
                    stops.Pins(new[] { 3 }).Count == 0 && LovePlusDateStops.VisitedSuggestion(stops.ProposalFact(null)) == null,
                    "preserve the first answer and selection, retire the pin without assuming arrival");
                var agreed = stops;
                stops = PreviewStops();
                ShowStops();
                Label("Destination promise text").GetComponentInParent<LovePlusChoiceButton>().onClick.Invoke();
                Check(session.EndType == 5 && panel.Root == null &&
                    stops.Pins(new[] { 1, 3 })[3] == "她提议" && stops.Pins(new[] { 1 }).Count == 0 &&
                    stops.Pins(new[] { 3 }, false).Count == 0, "only pin on the actual extra map, never rain diversion");
                stops.OpenMap(new[] { 1, 3 });
                stops.Select(3);
                var selected = stops.ProposalFact(visits.CaptureSnapshot());
                Check(selected.Contains("地图上选了这里") && LovePlusDateStops.VisitedSuggestion(selected) == null,
                    "a selection is not a visit");
                var earlier = visits.CaptureSnapshot();
                earlier.roots[0] = 3;
                Check(LovePlusDateStops.VisitedSuggestion(stops.ProposalFact(earlier)) == null, "ignore pre-proposal slots");
                var diverted = new LovePlusLoverDateLocationVisits();
                diverted.RestoreSnapshot(visits.CaptureSnapshot());
                diverted.Append(403);
                Check(LovePlusDateStops.VisitedSuggestion(stops.ProposalFact(diverted.CaptureSnapshot())) == null,
                    "changing the destination must not fulfil her wish");
                visits.Append(10201); // cinema submap, root 3
                var arrived = stops.ProposalFact(visits.CaptureSnapshot());
                Check(LovePlusDateStops.VisitedSuggestion(arrived) == "电影院", "actual new visit under the proposed root");
                var fulfilled = agreed.ProposalFact(visits.CaptureSnapshot());
                Check(fulfilled.Contains("答应了") && fulfilled.Contains("选了这里") &&
                    LovePlusDateStops.VisitedSuggestion(fulfilled) == "电影院", "keep the answer together with confirmed arrival");
                string Delayed(string fact) => "2026-12-26 14:00 " + LovePlusDateReview.ForDay(fact, day, day.AddDays(1));
                var receipt = Delayed("和你约会去过喷泉公园、电影院");
                var through = day.AddDays(2);
                LovePlusDateReview Review(params string[] facts) => LovePlusDateReview.From(facts, through).SingleOrDefault();
                string Later(params string[] facts) => Review(facts)?.Message(new LovePlusCompanionWorld { girl = 0 }, ownLife, out _);
                Check(Review(Delayed(arrived)) == null && Review(receipt, Delayed(arrived)).Target == target &&
                    Later(receipt, Delayed(arrived)).Contains("亲自选地方") &&
                    !Later(receipt, Delayed(selected)).Contains("亲自选地方") && !Later(receipt).Contains("亲自选地方") &&
                    LovePlusDateStops.RecentlyProposed(new[] { Delayed(arrived) }, "电影院", through, 0),
                    "remember her contribution only with a real date, the original target and matching arrival evidence");
                Debug.Log("DATE_NEXT_STOP_UI_OK consent priority defer retained map visit redirection review");
                // Each route gets a fresh room. Check both live sharing and a new
                // journal instance after the normal save boundary, including rollback.
                foreach (var outcome in new[] { declined, noMap, elsewhere, selected, fulfilled })
                {
                    var folder = Path.Combine(output, Guid.NewGuid().ToString("N"));
                    var store = new Journal(folder);
                    var roomId = store.EnsureRoomId(ownSlot, 0, key);
                    own.RoomLinks.Add(roomId);
                    own.DateChats.Add(roomId);
                    var staged = new Journal.Pending();
                    var entry = Delayed(outcome);
                    staged.Stage(entry);
                    var live = LovePlusAiRoomLink.Open(own, store, ownSlot, key, 0, 0, staged);
                    Check(live.PhoneContext.Any(x => x.Contains(entry)) && store.Read(ownSlot, 0, key).events.Count == 0,
                        "a live receipt is shared without writing to the prior save");
                    var saved = Journal.Fingerprint("new");
                    store.Advance(ownSlot, 0, key, saved, staged);
                    var reopened = new Journal(folder);
                    var linkAfter = LovePlusAiRoomLink.Open(own, reopened, ownSlot, saved, 0, 0, null);
                    var data = reopened.Read(ownSlot, 0, saved);
                    var tools = new LovePlusCompanionTools(new LovePlusCompanionWorld { girl = 0, now = through },
                        data, new Journal.Pending(), "那次电影院呢？", true, true, 8);
                    Check(linkAfter.PhoneContext.Count(x => x.Contains(entry)) == 1 && tools.Context(true).Contains(entry) &&
                        tools.MeetingContext().Contains(entry) && reopened.Read(ownSlot, 0, key).events.Count == 0 &&
                        reopened.Read(ownSlot, 1, saved).events.Count == 0, "shared evidence after reload remains isolated");
                    own.RoomLinks.Remove(roomId);
                    own.DateChats.Remove(roomId);
                }
                Debug.Log("DATE_ANSWER_RELOAD_OK declined no_map elsewhere selection arrived");
                // Use the game's actual open map, labels and native candidate
                // filters as well as the controlled cinema/redirection cases.
                var native = LovePlusDemoBootstrap.DateStops(null, save.ScenarioState, 0,
                    save.Progression.LoverMode.CharacterType, true, true);
                var clock = LovePlusLoverDateStageRules.Clock.FromDateTime(day.AddHours(14));
                var afternoon = LovePlusLoverDateRainyMapSelection.BuildExtraCandidates(save.ScenarioState, clock, 0, null, -1, -1);
                native.Preview(Array.Empty<int>(), afternoon.Select(row => row.Spot), 0, 14);
                var availableStops = native.Candidates;
                Check(availableStops.Length > 0 && availableStops.All(p => afternoon.Any(r => r.Spot == p.spot)),
                    "a normal map without a notebook promise can supply real next stops");
                var actual = availableStops[0];
                thought.nextSpot = actual.spot;
                ownLife.self.revision++;
                journal.SaveLife(ownSlot, 0, key, ownLife);
                panel.Stops = native;
                ShowStops();
                Check(Label("Meal question").text.Contains(actual.name) && native.Pins(afternoon.Select(r => r.Spot)).Single().Key == actual.spot,
                    "persisted choice can propose a real extra destination without an existing promise");
                Capture("own-native-stop");
                session.End();
                Debug.Log("DATE_NEXT_STOP_NATIVE_OK candidates=" + availableStops.Length + " selected=" + actual.name);
                panel.Stops = null;
                panel.Meal = LovePlusDateMeal.Recorder();
                SeedOpening(journal, ownSlot, 0, key, day);
                LovePlusAiRoomLink Reload() => LovePlusAiRoomLink.Open(own, journal, ownSlot, key, 0, 0, null);
                var afternoonNow = day.AddHours(14);
                own.ReflectionRooms.Clear();
                Check(Reload().DateOpening(afternoonNow).id == null, "refuse ungranted opening");
                own.ReflectionRooms.Add(id);
                var link = Reload();
                var opening = link.DateOpening(afternoonNow);
                Check(link.HasDateOpening && opening.line == OpeningLine, "read an evidence-backed opening from disk");
                session.Start(LovePlusLoverFreeTimeRequest.ForPlayerRoom(0, null, null));
                int replies = 0;
                bool Present(Func<bool> saveLine) =>
                    panel.OfferDateOpening("爱花", opening.id, opening.line, saveLine, () => replies++);
                Check(!Present(() => false) && Label("Opening line") == null && session.IsActive, "failed write stays invisible");
                session.End();
                ShowMeal();
                bool Record() => link.Memory.RecordDateOpening(0, opening.id, opening.line, afternoonNow);
                Check(Present(Record) && !Present(Record) && !Record() && Label("Opening line").text == OpeningLine &&
                    !panel.Root.GetComponentsInChildren<Text>().Any(t => t.text.Contains("不能展示的动机")), "deliver only once");
                Capture("date-opening");
                var reply = Label("Reply label").transform.parent.GetComponentInChildren<Button>();
                Label("Later label").transform.parent.GetComponentInChildren<Button>().onClick.Invoke();
                reply.onClick.Invoke();
                Check(replies == 0 && session.IsActive && panel.OpeningId == null && !panel.CanOfferDateOpening,
                    "later leaves the date untouched and disables stale reply");
                session.End();
                ShowMeal();
                Check(!panel.CanOfferDateOpening, "next menu on the same date cannot interrupt again");
                session.End();
                var next = Reload();
                var trace = new LovePlusContextTrace();
                var messages = next.Messages("继续聊天", "学会啦！", afternoonNow.AddMinutes(1), trace);
                Check(next.DateOpening(afternoonNow.AddDays(1)).id == null && messages.Count == 5 &&
                    (string)messages[3]["role"] == "assistant" && ((string)messages[3]["content"]).EndsWith(OpeningLine) &&
                    (string)messages[4]["role"] == "user" && (string)messages[4]["content"] == "学会啦！" &&
                    trace.ordered.Last() == opening.id && LovePlusCompanionContext.Turns(messages) == 2,
                    "shared history includes the opening once, with no invented player line");
                messages[3]["content"] = new string('问', 18000);
                Check(LovePlusCompanionContext.Fit(messages, null, 16, false, trace) && messages.Count == 2 &&
                    (string)messages[1]["content"] == "学会啦！" && trace.ordered.Count == 0, "fit trims full history only");
                Check(next.Memory.DeleteFloor(0, opening.id), "delete the delivered opening");
                next.ForgetPrivate(opening.id);
                Check(!Reload().HasDateOpening && journal.Read(ownSlot, 0, key).turns.Count == 1,
                    "deletion removes the pending line but preserves the original SMS");
                Debug.Log("DATE_OPENING_UI_OK priority defer reload receipt context budget delete");
                var open = LovePlusLoverDateRainyMapSelection.BuildMealCandidates(save.ScenarioState, 0);
                var rows = town.OpenArea(0).Where(r => open.Any(c => c.Spot == r.Spot)).ToArray();
                string Area(int id) => names.Resolve(0x300, id + 2);
                string Place(int id) => names.Resolve(0x301, id);
                var leads = meal.SuggestedSpots(rows, Area, Place);
                var fast = rows.Single(r => Place(r.NameIndex).Contains("快餐"));
                Check(leads.SetEquals(new[] { fast.Spot }) &&
                    meal.SuggestedSpots(rows.Where(r => r != fast), Area, Place).Count == 0 &&
                    !LovePlusDateMeal.Find(new[] { "奥十羽野吃汉堡" }).SuggestedSpots(rows, Area, Place).Any() &&
                    LovePlusDateMeal.Find(new[] { "新十羽野的汉堡店" }).SuggestedSpots(rows, Area, Place).Contains(fast.Spot),
                    "retained district and available restaurant rows only");
                var mapRoot = LovePlusOriginalLayoutUi.Rect("Test map", root.transform, Vector2.zero, new Vector2(270, 530));
                var map = mapRoot.gameObject.AddComponent<LovePlusTownMapView>();
                map.Build(font, () => { });
                int picks = 0;
                var marker = map.CreateLabel(map.Surface, Place(fast.NameIndex), false, false, () => picks++);
                LovePlusPromiseMarkers.MarkRestaurant(marker, font);
                Check(!Label("Restaurant lead").raycastTarget && picks == 0 && meal.OrderFact == null, "hint cannot select or order");
                Capture("lead");
                mapRoot.gameObject.SetActive(false);

                string Dish(int id) => names.Resolve(0x6300, id);
                var winter = Enumerable.Range(1, 28).Select(id => LovePlusLoverFoodMenuCatalog.Foods((uint)id, day.Month))
                    .First(list => list.Any(id => Dish(id) == "汉堡包"));
                Check(meal.MatchesDish("汉堡包") && !meal.MatchesDish("汉堡肉咖喱") && !meal.MatchesDish("汉堡排"),
                    "burger and hamburger steak are different dishes");
                using (var winterMenu = new LovePlusLoverFoodMenuPanel(menuRoot, font, winter, Dish,
                    LovePlusLoverFoodMenuCatalog.BasePrice, _ => true, _ => false, () => 1000, highlight: meal.MatchesDish))
                {
                    var dishes = winterMenu.Root.GetComponentsInChildren<Text>();
                    var burger = dishes.FirstOrDefault(t => t.text == "【约】汉堡包");
                    Check(burger != null && dishes.All(t => t.text != "【约】汉堡肉咖喱"), "winter menu");
                    Canvas.ForceUpdateCanvases();
                    var scroll = burger.GetComponentInParent<ScrollRect>();
                    var burgerRow = (RectTransform)burger.GetComponentInParent<LovePlusOptionMenuItem>().transform;
                    var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                    var range = scroll.content.rect.height - viewport.rect.height;
                    if (range > 0) scroll.verticalNormalizedPosition = 1 - Mathf.Clamp01((-burgerRow.anchoredPosition.y - burgerRow.rect.height) / range);
                    Capture("winter");
                }
                using (var menu = new LovePlusLoverFoodMenuPanel(menuRoot, font, new[] { 10, 11, 12 },
                    id => id == 10 ? "双层汉堡" : id == 11 ? "芝士汉堡" : "咖啡", _ => 20, id => id != 10,
                    id => { meal.Purchased("芝士汉堡"); return true; }, () => 30, highlight: meal.MatchesDish))
                {
                    var labels = menu.Root.GetComponentsInChildren<Text>().Where(t => t.text.Contains("【约】")).ToArray();
                    Check(labels.Length == 1 && labels[0].text == "【约】芝士汉堡", "only affordable matching dishes");
                    Capture("dish");
                    labels[0].GetComponentInParent<LovePlusOptionMenuItem>().onClick.Invoke();
                    Check(meal.OrderFact == null, "preview is not an order");
                    menu.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Food Confirm").onClick.Invoke();
                    Check(meal.OrderFact == "约会时点了芝士汉堡" && !life.notes[1].done, "order fact distinct from fulfillment");
                }
                var world = new LovePlusCompanionWorld { now = day.AddDays(1) };
                var events = new[] { target + " 15:00 和你约会去过山上动物园、快餐", target + " 15:00 " + meal.OrderFact };
                var plans = world.PlansFor(life, events).Where(x => x.note.target == target).ToArray();
                Check(plans.Single(x => x.note.text == food).visit.EndsWith("芝士汉堡") &&
                    plans.Single(x => x.note.text.Contains("灯饰")).visit == null && plans.All(x => !x.note.done),
                    "one order is not evidence of sightseeing");
                Check(world.PlansFor(life, events.Take(1)).Where(x => x.note.target == target).All(x => x.visit == null),
                    "a fast-food stop does not prove burgers were ordered");
                Check(life.Remember(Life.Promise, food, made, "2026-12-28", replace: life.notes[1]), "move meal");
                promises = LovePlusPromiseMarkers.Confirmed(life);
                Check(LovePlusPromiseMarkers.MealLabel(promises[day]) == null &&
                    LovePlusPromiseMarkers.MealLabel(promises[day.AddDays(3)]) != null, "move marker only");
                life.notes.RemoveAt(1);
                Check(!LovePlusPromiseMarkers.Confirmed(life).Contains(day.AddDays(3)), "remove marker");
                Debug.Log("PROMISE_MARKERS_OK");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(holder);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
