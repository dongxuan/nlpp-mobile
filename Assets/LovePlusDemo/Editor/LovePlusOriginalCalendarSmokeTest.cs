using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using LovePlus.Content;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    // Graphics required. Run without -nographics/-quit; exits itself.
    public static class LovePlusOriginalCalendarSmokeTest
    {
        private static readonly string Output = Path.GetFullPath("build/calendar-validation/render");
        public static void RunFromCommandLine()
        {
            try
            {
                Directory.CreateDirectory(Output);
                File.Delete(Path.Combine(Output, "result.txt"));
                LovePlusLoverDiaryPresentationSmokeTest.Run();
                LovePlusDiarySaveFixtureValidation.RunIfConfigured();
                VerifyDiaryGrid();
                VerifyNativeDays();
                VerifyPhotos();
                VerifyMarkerStates();
                VerifyView(480);
                VerifyView(600);
                VerifyHost(480);
                VerifyHost(600);
                VerifyHost(800);
                LovePlusWebAnimationSmokeTest.RunFromCommandLine();
                File.WriteAllText(Path.Combine(Output, "result.txt"), "PASS: 3288 native dates; date filter, photo navigation; original/HD calendar at 2 aspects; native breathing and event cycling; Web animation regression; actual host entrance/reopen and unchanged save state.");
                Debug.Log("LOVEPLUS_ORIGINAL_CALENDAR_OK");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Directory.CreateDirectory(Output);
                File.WriteAllText(Path.Combine(Output, "result.txt"), error.ToString());
                Debug.LogException(error); EditorApplication.Exit(1);
            }
        }
        private static void VerifyDiaryGrid()
        {
            var host = new GameObject("Diary grid render fixture", typeof(RectTransform), typeof(Canvas));
            var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)host.transform).sizeDelta = new Vector2(270, 220);
            var background = LovePlusOriginalLayoutUi.Rect("White paper", host.transform, Vector2.zero, new Vector2(270, 220));
            background.gameObject.AddComponent<Image>().color = Color.white;
            var root = LovePlusOriginalLayoutUi.Rect("Diary grid", host.transform, new Vector2(0, 99), new Vector2(256, 198));
            root.pivot = new Vector2(.5f, 1);
            var date = new DateTime(2027, 1, 1);
            var snapshot = new LovePlusLoverDiaryDaySnapshot
            {
                date = "2027-01-01",
                native_flags = 1,
                slots = Enumerable.Range(0, 4).Select(i => new LovePlusLoverDiarySlotSnapshot
                    { category = (byte)(i == 0 ? 8 : i == 1 ? 12 : i == 2 ? 29 : 25), grade = (byte)(i < 2 ? 2 : 5) }).ToArray(),
                events = Enumerable.Range(0, 8).Select(i => new LovePlusLoverDiaryEventSnapshot
                {
                    date = date.AddHours(new[] { 9, 9.5, 10, 10.5, 13, 17, 17.5, 22 }[i]).ToString("O"),
                    subtype = new byte[] { 6, 8, 9, 37, 10, 1, 1, 2 }[i], token = 1,
                    flags = i == 6 ? 3u : 1u
                }).ToArray()
            };
            var before = JsonConvert.SerializeObject(snapshot);
            var previousHd = LovePlusHighDefinitionUi.Enabled;
            try
            {
                LovePlusHighDefinitionUi.SetEnabled(true);
                root.gameObject.AddComponent<LovePlusLoverDiaryView>().Initialize(Font(), new LovePlusLoverDiaryPresentation(date, snapshot, date.AddDays(1)));
                Canvas.ForceUpdateCanvases();
                var words = root.GetComponentsInChildren<Text>();
                Require(words.Count(text => text.name == "Period") == 4 && words.Any(text => text.text == "AFTERNOON"), "All four diary periods");
                for (var i = 0; i < 4; i++)
                {
                    var card = (RectTransform)root.Find("Diary slot " + i);
                    Require(card.anchoredPosition == new Vector2(i%2 == 0 ? -64 : 64, -2-i/2*78), "Two rows and columns");
                    Require(Mathf.Abs(card.Find("Gray heading").position.y - (card.position.y-10.5f)) < .01f, "Header remains relative to the top pivot");
                    Require(((RectTransform)card.Find("Gray heading")).rect.width == card.rect.width-2 &&
                        card.Find("Gray heading").GetComponent<RectMask2D>() != null, "Heading preserves a one-pixel perimeter and clipped top corners");
                }
                Require(root.GetComponentsInChildren<Image>().Count(image => image.name == "Schedule icon" && image.sprite != null) == 4, "Original diary icons loaded");
                Require(root.GetComponentsInChildren<LovePlusRoundedRectGraphic>().All(graphic => graphic.GetComponent<CanvasRenderer>() != null), "Diary card surfaces have renderers");
                Require(root.GetComponentsInChildren<Image>().Where(image => image.name == "Recorded evaluation" || image.name == "Event badge")
                    .All(image => image.rectTransform.sizeDelta == new Vector2(28, 28)), "Original-scale evaluation and enlarged event badges");
                Require(root.GetComponentsInChildren<ScrollRect>().Any(row => row.content.rect.width > row.viewport.rect.width), "Multiple events remain in a horizontal overflow row");
                Require(JsonConvert.SerializeObject(snapshot) == before, "Diary grid changed historical records");
                var pixel = LovePlusResources.Load<Texture2D>("LovePlusDemo/HighDefinition/UI/Calendar/RedrawV2/Calendar_EventIcons");
                Require(pixel != null && pixel.filterMode == FilterMode.Point, "Pixel event atlas retains point filtering");
                var badges = root.GetComponentsInChildren<LovePlusHighDefinitionUiImage>()
                    .Where(image => image.name == "Event badge" || image.name == "Event symbol").ToArray();
                Require(badges.Count(image => image.name == "Event symbol") == 8 &&
                    badges.All(image => image.mainTexture != image.sprite.texture), "All eight native badge symbols and both HD bases resolve");
                Require(badges.Where(image => image.name == "Event symbol").All(image =>
                    ((Texture2D)image.mainTexture).filterMode == FilterMode.Point), "Diary HD symbols retain pixel filtering");
                var etcOriginal = LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Calendar/Diary/Scd_TimeLine_Btn02_Obj01");
                var spOriginal = LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Calendar/Diary/Scd_TimeLine_Btn03_Obj03");
                Require(etcOriginal != null && spOriginal != null, "Corrected original LA4 overlays are loadable");
                Require(!root.GetComponentsInChildren<Text>().Any(text => text.name == "Event kind"), "Native badge symbols replace manual EVENT lettering");
                Capture(canvas, 270, 220, "diary-grid-actual");
                for (var repeat = 0; repeat < 2; repeat++)
                {
                    LovePlusHighDefinitionUi.SetEnabled(false);
                    Require(badges.All(image => image.mainTexture == image.sprite.texture), "Original badge base and symbols restore on HD disable");
                    if (repeat == 0) Capture(canvas, 270, 220, "diary-grid-original");
                    LovePlusHighDefinitionUi.SetEnabled(true);
                    Require(badges.All(image => image.mainTexture != image.sprite.texture), "Repeated HD switching refreshes both native layers");
                }
                foreach (var badge in badges.GroupBy(image => image.sprite.texture).Select(group => group.First()))
                {
                    var entry = LovePlusHighDefinitionUi.Resolve(badge.sprite.texture);
                    var path = entry.highDefinition; var texture = entry.Texture;
                    try
                    {
                        entry.highDefinition = "LovePlusDemo/HighDefinition/UI/Calendar/missing-badge-fixture"; entry.Texture = null;
                        LovePlusHighDefinitionUi.SetEnabled(false); LovePlusHighDefinitionUi.SetEnabled(true);
                        Require(badge.mainTexture == badge.sprite.texture,
                            "Missing HD badge layer retains the corresponding original base or symbol");
                    }
                    finally
                    {
                        entry.highDefinition = path; entry.Texture = texture;
                        LovePlusHighDefinitionUi.SetEnabled(false); LovePlusHighDefinitionUi.SetEnabled(true);
                    }
                }
                foreach (var row in root.GetComponentsInChildren<ScrollRect>())
                    row.horizontalNormalizedPosition = 1;
                Canvas.ForceUpdateCanvases();
                Capture(canvas, 270, 220, "diary-grid-scroll");
            }
            finally { UnityEngine.Object.DestroyImmediate(host); LovePlusHighDefinitionUi.SetEnabled(previousHd); }
        }
        private static void VerifyNativeDays()
        {
            var proof = JObject.Parse(File.ReadAllText("tools/data/lover_calendar_presentation_native.json"));
            var profile = new LovePlusPlayerProfile("主人", "公", "しゅじん", "こう", 2, 29);
            var anniversary = new DateTime(2024, 1, 31);
            var resolvers = Enumerable.Range(0, 3).Select(girl => new LovePlusLoverCalendarPresentation(
                new LovePlusLoverCalendar(profile, anniversary, girl), anniversary, girl)).ToArray();
            foreach (var row in proof["rows"])
            {
                var actual = resolvers[(int)row["girl"]].Resolve(DateTime.Parse((string)row["date"]));
                Require(actual.Frame == (int)row["frame"], "Native date frame " + row);
                Require(actual.Events.Select(value => value.EventId).SequenceEqual(row["events"].ToObject<int[]>()), "Native event order " + row);
                Require(actual.Events.Select(value => value.IconIndex).SequenceEqual(row["icons"].ToObject<int[]>()), "Signed icon mapping " + row);
            }
        }
        private static void VerifyMarkerStates()
        {
            var proof = JObject.Parse(File.ReadAllText("tools/data/lover_calendar_presentation_native.json"));
            var rows = proof["markers"].ToArray();
            foreach (var row in rows)
            {
                var marks = new LovePlusLoverCalendarPresentation.DayMarks((bool)row["complete"], (bool)row["locked"], (bool)row["photos"]);
                Require(marks.ShowDiaryFrame == (bool)row["diary_frame"] && marks.BadgeVariant == (int)row["badge"], "Native marker projection " + row);
            }
            var unknown = new LovePlusLoverCalendarPresentation.DayMarks(null, null, false);
            Require(unknown.CompleteDiary == null && unknown.LockedDiary == null, "Missing diary owners must remain unknown");
            var archive = LovePlusLoverDiaryArchive.Restore(rows.Select((row, index) =>
            {
                var day = LovePlusLoverDiaryDay.Create(new DateTime(2026, 4, index + 1));
                for (var slot = 0; slot < 4; slot++) day.RecordOutcome(slot, (bool)row["complete"] ? (byte)2 : (byte)0, 5);
                var snapshot = day.CaptureSnapshot(); snapshot.native_flags = 1;
                return snapshot; // Explicit presentation fixture, not a natural diary-lock writer.
            }).ToArray());
            var resolver = new LovePlusLoverCalendarPresentation(new LovePlusLoverCalendar(LovePlusPlayerProfile.CreateDefault(), null, 0),
                null, 0, diary: archive, hasPhotographs: date => date.Month == 4 && date.Day <= 8 && (bool)rows[date.Day - 1]["photos"],
                lockedDiary: date => date.Month == 4 && date.Day <= 8 ? (bool?)rows[date.Day - 1]["locked"] : null);
            var host = new GameObject("Marker branch fixture", typeof(RectTransform), typeof(Canvas));
            var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)host.transform).sizeDelta = new Vector2(270, 480);
            var root = LovePlusOriginalLayoutUi.Rect("Marker calendar", host.transform, new Vector2(0, 180), new Vector2(256, LovePlusOriginalCalendarUi.Height));
            root.pivot = new Vector2(.5f, 1);
            try
            {
                var view = root.gameObject.AddComponent<LovePlusOriginalCalendarUi>();
                view.Initialize(Font(), new LovePlusLoverCalendarMonth(new DateTime(2026, 4, 7)), new DateTime(2026, 4, 7),
                    resolver.Resolve, _ => { }, date => resolver.Resolve(date).Marks.HasPhotographs, () => { });
                var images = root.GetComponentsInChildren<Image>();
                Require(images.Count(image => image.name == "Pic_RockFrame") == 6, "Completed/retained diary frame visibility");
                Require(images.Count(image => image.name == "Pic_RockObj") == 6, "Photo/retained diary badges");
                foreach (var variant in new[] { 0, 1, 2 })
                    Require(images.Count(image => image.name == "Pic_RockObj" && image.sprite.texture.name == "Scd_Calendar_RockObj" + variant.ToString("00")) == 2,
                        "Original badge variant " + variant);
                Capture(canvas, 270, 480, "markers-fixture");
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }
        private static void VerifyPhotos()
        {
            var directory = Path.Combine(Output, "photo-fixture-" + Guid.NewGuid().ToString("N"));
            var album = new LovePlusPhotoAlbum(directory);
            var source = new Texture2D(8, 4);
            source.SetPixels(Enumerable.Repeat(Color.cyan, 32).ToArray()); source.Apply();
            var png = source.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(source);
            var date = new DateTime(2026, 4, 7);
            album.Save(png, date.AddHours(9), 0, 8, 4, "calendar-fixture");
            album.Save(png, date.AddHours(14), 0, 8, 4, "calendar-fixture");
            album.Save(png, date.AddDays(1), 0, 8, 4, "calendar-fixture");
            var entries = LovePlusPhotoAlbum.OnDate(album.Read(), date);
            Require(entries.Count == 2 && LovePlusPhotoAlbum.OnDate(album.Read(), date.AddDays(-1)).Count == 0, "Photo date filter");
            var parent = new GameObject("Photo fixture", typeof(RectTransform), typeof(Canvas));
            parent.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)parent.transform).sizeDelta = new Vector2(270, 420);
            try
            {
                var control = LovePlusOriginalLayoutUi.Rect("Underlying control", parent.transform, Vector2.zero, new Vector2(20, 20)).gameObject.AddComponent<Button>();
                var viewer = LovePlusPhotoViewer.Open(parent.transform, Font(), entries, "测试照片");
                Require(!control.interactable, "Modal viewer must block underlying navigation");
                Require(LovePlusPhotoViewer.Open(parent.transform, Font(), entries, "重复点击") == viewer, "Repeated opens must reuse the modal");
                var image = viewer.GetComponentInChildren<RawImage>();
                Require(viewer.Index == 0 && image.texture != null, "First photograph");
                var first = image.texture;
                viewer.Move(1);
                Require(viewer.Index == 1 && image.texture != null && image.texture != first, "Second photograph must decode independently");
                viewer.Move(1); Require(viewer.Index == 1, "Photo upper boundary");
                viewer.Move(-1); Require(viewer.Index == 0, "Previous photograph");
                Capture(parent.GetComponent<Canvas>(), 270, 420, "photos-fixture");
                viewer.Close(); Require(viewer == null || image.texture == null && !viewer.gameObject.activeSelf, "Close releases image immediately");
                Require(control.interactable, "Closing must restore underlying controls");
            }
            finally { UnityEngine.Object.DestroyImmediate(parent); }
        }
        private static void VerifyView(int height)
        {
            var host = new GameObject("Calendar fixture", typeof(RectTransform), typeof(Canvas));
            var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            var canvasRect = (RectTransform)canvas.transform; canvasRect.sizeDelta = new Vector2(270, height);
            var root = LovePlusOriginalLayoutUi.Rect("Calendar view", host.transform, new Vector2(0, height / 2f - 56), new Vector2(256, LovePlusOriginalCalendarUi.Height));
            // The calendar's root origin sits at the top of its logical content.
            root.pivot = new Vector2(.5f, 1);
            var view = root.gameObject.AddComponent<LovePlusOriginalCalendarUi>();
            var anniversary = new DateTime(2024, 1, 31);
            var resolver = new LovePlusLoverCalendarPresentation(new LovePlusLoverCalendar(
                new LovePlusPlayerProfile("主人", "公", "しゅじん", "こう", 2, 29), anniversary, 0), anniversary, 0);
            var navigation = new LovePlusLoverCalendarMonth(new DateTime(2026, 4, 7));
            var selectedCount = 0;
            try
            {
                view.Initialize(Font(), navigation, navigation.SelectedDate, resolver.Resolve, _ => selectedCount++,
                    date => date.Day == 7, () => { });
                Canvas.ForceUpdateCanvases();
                Require(root.GetComponentsInChildren<Button>().Count(button => button.transform.parent.name.StartsWith("Date ")) == 30, "Every April date needs a touch target");
                var ring = root.GetComponentsInChildren<Image>().Single(image => image.name == "Pic_SelCur");
                var alpha = ring.color.a;
                root.GetComponentInChildren<LovePlusOriginalLayoutUi>().Advance(.5f);
                Require(ring.color.a < alpha && ring.transform.localScale.x > 1, "Original blue ring must breathe with the authored curve");
                foreach (var hd in new[] { false, true, false, true })
                {
                    var before = view.SelectedDate; var position = ring.rectTransform.position; var beforeAlpha = ring.color.a;
                    LovePlusHighDefinitionUi.SetEnabled(hd); Canvas.ForceUpdateCanvases();
                    Require(view.SelectedDate == before && ring.rectTransform.position == position && ring.color.a == beforeAlpha && selectedCount == 0,
                        "HD toggle may not reset selection, replay animation or invoke callbacks");
                    Capture(canvas, 270, height, "april-" + height + (hd ? "-hd" : "-original"));
                }
                var circle = root.GetComponentsInChildren<LovePlusHighDefinitionUiImage>().Single(image => image.name == "Day backing 0");
                var mapping = LovePlusHighDefinitionUi.Resolve(circle.sprite.texture);
                Require(mapping != null && circle.mainTexture != circle.sprite.texture, "Calendar HD circle must actually resolve");
                foreach (var region in mapping.regions)
                {
                    Require(Vector2.Distance(LovePlusHighDefinitionUi.MapUv(region.sourceBounds.min, mapping), region.targetBounds.min) < .0001f &&
                        Vector2.Distance(LovePlusHighDefinitionUi.MapUv(region.sourceBounds.max, mapping), region.targetBounds.max) < .0001f,
                        "Every original atlas region must align with the reviewed HD circle");
                }
                var hdPath = mapping.highDefinition; var hdTexture = mapping.Texture;
                try
                {
                    mapping.highDefinition = "LovePlusDemo/HighDefinition/UI/Calendar/missing-fixture";
                    mapping.Texture = null;
                    Require(circle.mainTexture == circle.sprite.texture, "Missing HD file must fall back to the original atlas");
                }
                finally { mapping.highDefinition = hdPath; mapping.Texture = hdTexture; }
                view.SelectDate(new DateTime(2026, 4, 8));
                Require(!root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Photographs"), "Photo artwork must hide on days without photographs");
                view.Today();
                view.MoveMonth(1); Require(view.SelectedDate == new DateTime(2026, 5, 7), "Next month");
                view.Today(); Require(view.SelectedDate == new DateTime(2026, 4, 7), "Today retains observed clock");
                view.SelectDate(new DateTime(2026, 10, 29));
                Capture(canvas, 270, height, "october-" + height);
                // Locate a real multiple-event day; do not synthesize UI events.
                var multiple = Enumerable.Range(0, 365).Select(i => new DateTime(2026, 1, 1).AddDays(i))
                    .First(date => resolver.Resolve(date).Events.Count > 1 && resolver.Resolve(date).Events[0].Label != resolver.Resolve(date).Events[1].Label);
                view.SelectDate(multiple);
                var label = root.GetComponentsInChildren<Text>().Single(text => text.name == "Selected event");
                Require(label.text == resolver.Resolve(multiple).Events[0].Label, "First original event");
                view.AdvanceEventTicks(59); Require(label.text == resolver.Resolve(multiple).Events[0].Label, "No early rotation");
                view.AdvanceEventTicks(1); Require(label.text == resolver.Resolve(multiple).Events[1].Label, "Icon and event text rotate at native threshold");
                view.SelectDate(multiple.AddDays(1)); view.SelectDate(multiple);
                var resetLabel = root.GetComponentsInChildren<Text>().Single(text => text.name == "Selected event");
                Require(resetLabel.text == resolver.Resolve(multiple).Events[0].Label, "New selection resets the caption to the first native event");
                view.SelectDate(new DateTime(1900, 1, 1)); view.MoveMonth(-1);
                Require(view.SelectedDate == new DateTime(1900, 1, 1), "Lower month boundary");
            }
            finally { LovePlusHighDefinitionUi.SetEnabled(true); UnityEngine.Object.DestroyImmediate(host); }
        }
        private static void VerifyHost(int height)
        {
            var holder = new GameObject("Inactive calendar host fixture"); holder.SetActive(false);
            var canvasRoot = new GameObject("Calendar host canvas", typeof(RectTransform), typeof(Canvas));
            var canvas = canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)canvasRoot.transform).sizeDelta = new Vector2(270, height);
            var safe = LovePlusOriginalLayoutUi.Rect("Safe area", canvasRoot.transform, Vector2.zero, new Vector2(270, height));
            var host = holder.AddComponent<LovePlusDemoBootstrap>();
            var date = new DateTime(2026, 4, 7, 12, 0, 0);
            var persistent = new LovePlusPersistentSession(new LovePlusJsonSaveStore(Path.Combine(Output, "host-save-fixture")),
                localNowProvider: () => date);
            persistent.Progression.OpeningProfile.SetRoomStyle(1);
            persistent.StoryMode.BeginOpening(); persistent.StoryMode.CompleteOpening();
            persistent.Progression.FriendMode.Complete(0);
            persistent.Progression.LoverMode.CompleteConfession(0, persistent.Progression.Relationship(0),
                persistent.Progression.Calendar.OriginalDate);
            persistent.StoryMode.CompleteFriendMode();
            var scheduler = new LovePlusStoryModeSession(persistent.Progression, persistent.ScenarioState,
                persistent.StoryMode, LovePlusStoryModeDemoContent.Create(), null);
            scheduler.InitializeLoverHome(enterHome: false, observedTime: date);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, flags).SetValue(host, value);
            void Call(string name) => typeof(LovePlusDemoBootstrap).GetMethod(name, flags).Invoke(host, null);
            Set("canvas", canvas); Set("safeAreaRoot", safe); Set("uiFont", Font());
            Set("persistentSession", persistent); Set("storyModeSession", scheduler); Set("gallerySaveRoot", Output);
            var diaryDate = date.AddDays(-1).Date;
            var diaryArchiveDay = LovePlusLoverDiaryDay.Restore(new LovePlusLoverDiaryDaySnapshot
            {
                date = diaryDate.ToString("yyyy-MM-dd"),
                native_flags = 1,
                slots = Enumerable.Range(0, 4).Select(i => new LovePlusLoverDiarySlotSnapshot
                    { category = (byte)(i == 0 ? 8 : 0), grade = (byte)(i == 0 ? 2 : 0) }).ToArray(),
                events = new[]
                {
                    new LovePlusLoverDiaryEventSnapshot
                    {
                        date = diaryDate.AddHours(22).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        subtype = 2, token = 1, flags = 1u,
                        context = new LovePlusLoverDiaryContextSnapshot(),
                        plan = new LovePlusLoverSchedulePlanSnapshot()
                    }
                }
            });
            persistent.StoryMode.LoverDiary.ReplaceArchivedDay(diaryArchiveDay);
            string Snapshot() => JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(persistent.Progression,
                persistent.ScenarioState, 1, new DateTimeOffset(date), persistent.StoryMode));
            var snapshot = Snapshot();
            try
            {
                Call("ShowLoverCalendar");
                var backdrop = canvasRoot.GetComponentsInChildren<Image>().Single(image => image.name == "Room Background (rotated source)");
                var roomSprite = backdrop.sprite;
                Require(roomSprite != null, "Actual room background must be restored for the host fixture");
                var view = canvasRoot.GetComponentInChildren<LovePlusOriginalCalendarUi>();
                Require(view != null, "Actual host calendar entrance");
                var contentRect = canvasRoot.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Calendar and diary");
                var emptyDayScale = contentRect.localScale.x;
                Require(canvasRoot.GetComponentInChildren<LovePlusLoverDiaryView>() != null &&
                    !canvasRoot.GetComponentInChildren<LovePlusLoverDiaryView>().GetComponentsInChildren<Text>().Any(label => label.name == "Date"),
                    "Diary stays below the calendar without a duplicate date heading");
                Require(!canvasRoot.GetComponentsInChildren<Text>().Any(label => label.text == "同步系统时间" || label.text == "回放记录"),
                    "Calendar omits synchronization and replay controls");
                Require(!canvasRoot.GetComponentsInChildren<Text>().Any(label => label.text == "暂无记录"),
                    "Empty diary cards omit redundant body text");
                Require(canvasRoot.GetComponentsInChildren<Image>().Count(image => image.name == "Schedule icon" &&
                    image.sprite != null && image.sprite.texture.name == "Scd_Acticon_L_38") == 4,
                    "Empty diary cards use the original speech-bubble face icon");
                view.SelectDate(date.AddDays(-1));
                Canvas.ForceUpdateCanvases();
                var diaryDayScale = contentRect.localScale.x;
                Require(Mathf.Abs(diaryDayScale - emptyDayScale) < .0001f,
                    $"Calendar scale jumped when clicking between diary and empty dates at height {height}: empty={emptyDayScale} diary={diaryDayScale}");
                Capture(canvas, 270, height, "host-calendar-diary-" + height);
                view.SelectDate(date.AddDays(1));
                Canvas.ForceUpdateCanvases();
                Require(Mathf.Abs(contentRect.localScale.x - emptyDayScale) < .0001f,
                    $"Calendar scale jumped on empty date at height {height}: {contentRect.localScale.x} vs {emptyDayScale}");
                var diary = canvasRoot.GetComponentInChildren<LovePlusLoverDiaryView>();
                var evening = (RectTransform)diary.transform.Find("Diary slot 2");
                var paper = canvasRoot.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Calendar white background");
                var corners = new Vector3[4];
                evening.GetWorldCorners(corners); var cardBottom = corners[0].y;
                paper.GetWorldCorners(corners);
                Require(Mathf.Abs(cardBottom-corners[0].y-8) < .05f,
                    "White paper ends 8 canvas pixels below the lower diary cards on an empty date at height " + height);
                view.MoveMonth(1); view.Today();
                Canvas.ForceUpdateCanvases();
                Require(Mathf.Abs(contentRect.localScale.x - emptyDayScale) < .0001f,
                    $"Calendar scale changed after month navigation at height {height}: {contentRect.localScale.x} vs {emptyDayScale}");
                Require(Snapshot() == snapshot && scheduler.LoverCurrentDay.Date == date.Date,
                    "Calendar browsing changed game progress or observed date");
                Capture(canvas, 270, height, "host-calendar-" + height);
                Call("HideLoverCalendar");
                Require(canvasRoot.GetComponentInChildren<LovePlusOriginalCalendarUi>() == null, "Calendar close cleanup");
                Call("ShowLoverCalendar");
                Require(canvasRoot.GetComponentsInChildren<LovePlusOriginalCalendarUi>().Length == 1, "Reopening accumulated calendars");
                Require(backdrop.sprite == roomSprite, "Calendar reopen replaced the shared room background");
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); UnityEngine.Object.DestroyImmediate(canvasRoot); }
        }
        private static Font Font() => LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular");
        internal static void Capture(Canvas canvas, int width, int height, string name, string directory = null)
        {
            var cameraRoot = new GameObject("Calendar capture camera");
            var camera = cameraRoot.AddComponent<Camera>();
            camera.orthographic = true; camera.orthographicSize = height / 2f;
            camera.transform.position = new Vector3(0, 0, -10);
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.52f, .66f, .67f);
            var target = new RenderTexture(width * 3, height * 3, 24);
            var capture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = target; canvas.worldCamera = camera;
                Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = target;
                capture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); capture.Apply();
                File.WriteAllBytes(Path.Combine(directory ?? Output, name + ".png"), capture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(capture); target.Release(); UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(cameraRoot);
            }
        }
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
