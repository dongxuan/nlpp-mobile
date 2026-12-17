using System;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.Content;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    /// <summary>Real room page builders, isolated state and rendering. No player saves or preferences.</summary>
    public static class LovePlusTelephoneMinigameUiSmokeTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static LovePlusDemoBootstrap host;
        private static readonly DateTime Clock = new DateTime(2026, 11, 2, 12, 0, 0);

        // Requires graphics. No -nographics; exits itself.
        public static void RunFromCommandLine()
        {
            var previousHd = LovePlusHighDefinitionUi.Enabled;
            GameObject holder = null, canvasRoot = null, cameraRoot = null;
            try
            {
                typeof(LovePlusTelephoneMinigameUiSmokeTest).Assembly.GetType("LovePlus.Scenario.Editor.LoverTelephoneMenuOwnersSmokeTest")
                    .GetMethod("RunFromCommandLine").Invoke(null, null);
                var output = Path.GetFullPath("build/telephone-minigame-ui");
                Directory.CreateDirectory(output);
                holder = new GameObject("Isolated menu host"); holder.SetActive(false);
                host = holder.AddComponent<LovePlusDemoBootstrap>();
                var session = new LovePlusPersistentSession(new LovePlusJsonSaveStore(Path.Combine(output, "fixture-saves")),
                    "fixture", () => Clock);
                session.Progression.LoverMode.CompleteConfession(0, session.Progression.Relationship(0), session.Progression.Calendar.OriginalDate);
                typeof(LovePlusStoryModeState).GetMethod("InitializeLoverDay", Private).Invoke(session.StoryMode, new object[] { Clock });
                Set("persistentSession", session);
                Set("profilePreviewOnly", true);
                Set("loverEditorClock", (Func<DateTime>)(() => Clock));
                // Explicit presentation fixtures exercise all original rows, not natural unlocks.
                new LovePlusLoverDateParentReturn(session.ScenarioState).ObserveRecentCall(4,
                    LovePlusLoverTelephoneManagerSession.NativeClock(Clock));
                new LovePlusLoverSharedStock(session.ScenarioState, session.Progression.LoverMode.Inventory).Acquire(2, 2, Clock);
                var appointments = session.Progression.LoverMode.Appointments;
                appointments.BeginDraft(3); appointments.SelectDate(Clock.AddDays(20)); appointments.SelectSpot(0); appointments.CommitDraft(false);
                var special = new LovePlusLoverSpecialItemState(session.ScenarioState);
                special.Acquire(0x91); special.Acquire(0x93);
                canvasRoot = new GameObject("Menu test canvas", typeof(Canvas));
                var canvas = canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
                Set("canvas", canvas);
                var safe = Rect("Safe Area", canvasRoot.transform);
                Set("safeAreaRoot", safe);
                Set("uiFont", LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular"));
                var shell = Rect("Fixture Room Environment", canvasRoot.transform);
                shell.gameObject.AddComponent<Image>().color = new Color(.91f, .94f, .94f);
                Set("loverRoomShellRoot", shell.gameObject);
                var header = Rect("Fixture Header", shell);
                Set("loverRoomPageHeader", header.gameObject);
                Set("loverRoomPageIcon", Rect("Header Icon", header).gameObject.AddComponent<Image>());
                var title = Rect("Header Title", header); title.sizeDelta = new Vector2(140, 16);
                Set("loverRoomPageTitle", title.gameObject.AddComponent<Image>());
                Set("loverRoomPageCaption", Rect("Header Caption", header).gameObject.AddComponent<Text>());
                shell.SetAsFirstSibling();
                cameraRoot = new GameObject("Menu test camera", typeof(Camera));
                var camera = cameraRoot.GetComponent<Camera>();
                camera.transform.position = new Vector3(0, 0, -10); camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.white;
                foreach (var height in new[] { 426, 530 })
                {
                    ((RectTransform)canvas.transform).sizeDelta = new Vector2(240, height);
                    safe.sizeDelta = shell.sizeDelta = new Vector2(240, height);
                    camera.orthographicSize = height / 2f;
                    foreach (var hd in new[] { false, true, false })
                    {
                        LovePlusHighDefinitionUi.SetEnabled(hd);
                        Call("ShowLoverMinigames");
                        var games = Get<GameObject>("loverInventoryRoot");
                        Require(!games.GetComponentsInChildren<Text>().Any(text => text.text.Contains("已解锁") || text.text == "游戏"), "Obsolete minigame text remains");
                        Require(games.GetComponentsInChildren<Button>().Length == 4, "Unlocked game list or back button changed");
                        Require(games.transform.Find("Minigame 0").GetComponent<LovePlusHighDefinitionUiImage>() != null, "Minigames bypass shared menu surface");
                        CheckBack(games);
                        Capture(camera, height, Path.Combine(output, "minigames-" + height + "-" + hd + ".png"));
                        Call("StopLoverInventoryUi");
                        Call("ShowLoverTelephone");
                        var telephone = Get<GameObject>("loverTelephoneRoot");
                        Require(Get<Text>("loverTelephoneStatus").text == "", "Telephone starts with unsolicited hint text");
                        Require(!telephone.GetComponentsInChildren<Text>().Any(text => text.text == "打电话聊聊"), "Guessed conversation row remains");
                        Require(telephone.transform.Find("Back Button")?.GetComponent<LovePlusArcButtonGraphic>() != null,
                            "Telephone bypassed the shared arced return.");
                        Require(telephone.GetComponentsInChildren<LovePlusIconMenuItem>().Length == 5 &&
                            telephone.GetComponentsInChildren<Graphic>().Count(graphic => graphic.GetType().Name == "LovePlusTelephoneMenuFrame") == 5,
                            "Telephone bypassed the shared telephone row style.");
                        Require(telephone.GetComponentsInChildren<Button>().Length == 6, "Expected five original no-date entries plus return");
                        foreach (var icon in telephone.GetComponentsInChildren<LovePlusHighDefinitionUiRawImage>().Where(icon => icon.name == "Icon"))
                        {
                            var original = icon.texture;
                            var rect = icon.rectTransform.sizeDelta; var uv = icon.uvRect;
                            LovePlusHighDefinitionUi.SetEnabled(!hd); Canvas.ForceUpdateCanvases();
                            LovePlusHighDefinitionUi.SetEnabled(hd); Canvas.ForceUpdateCanvases();
                            Require(ReferenceEquals(icon.texture, original) && icon.rectTransform.sizeDelta == rect && icon.uvRect == uv,
                                "HD switch changed logical icon geometry");
                            Require(original != null, "Telephone original icon missing");
                            if (hd) Require(LovePlusHighDefinitionUi.Resolve(original)?.Texture != null, "Telephone HD mapping missing");
                        }
                        Capture(camera, height, Path.Combine(output, "telephone-" + height + "-" + hd + ".png"));
                        var retiredInvite = telephone.transform.Find("Telephone InviteOut").GetComponentInChildren<Button>().onClick;
                        var retiredBack = telephone.transform.Find("Back Button").GetComponent<Button>().onClick;
                        Call("StopLoverTelephoneUi");
                        appointments.BeginDraft(0); appointments.SelectDate(Clock.AddHours(3)); appointments.SelectSpot(201); appointments.CommitDraft(false);
                        Call("ShowLoverTelephone");
                        var booked = Get<GameObject>("loverTelephoneRoot");
                        Require(booked.transform.Find("Telephone ReserveDate") == null && booked.transform.Find("Telephone CancelDate") != null &&
                            booked.transform.Find("Telephone ChangeDate") != null, "Booked menu did not replace the invitation rows");
                        var before = JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(session.Progression, session.ScenarioState,
                            session.Revision, DateTimeOffset.UnixEpoch, session.StoryMode));
                        retiredInvite.Invoke();
                        Require(ReferenceEquals(Get<GameObject>("loverTelephoneRoot"), booked) && Get<Text>("loverTelephoneStatus").text == "",
                            "A retired call row reached the replacement menu.");
                        retiredBack.Invoke();
                        Require(ReferenceEquals(Get<GameObject>("loverTelephoneRoot"), booked) && booked.activeInHierarchy &&
                            before == JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(session.Progression, session.ScenarioState,
                                session.Revision, DateTimeOffset.UnixEpoch, session.StoryMode)),
                            "A retired return button closed the replacement or changed the save.");
                        Capture(camera, height, Path.Combine(output, "telephone-booked-" + height + "-" + hd + ".png"));
                        Call("StopLoverTelephoneUi"); appointments.Clear(0);
                        Require(!safe.GetComponentsInChildren<Button>().Any(), "Closed telephone page retained active hit targets");
                    }
                }
                // Shared icon bar: repeated HD refresh does not bind another listener.
                var clicks = 0;
                var button = (Button)typeof(LovePlusDemoBootstrap).Assembly.GetType("LovePlus.Demo.LovePlusMyroomIconMenuButton")
                    .GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[]
                    { safe, Get<Font>("uiFont"), "Mail reuse", "收件箱", "LovePlusDemo/UI/Mail/mail_icon_jyusin_RGBA4",
                        Vector2.zero, (Action)(() => clicks++), 100f, null });
                for (var i = 0; i < 6; i++) LovePlusHighDefinitionUi.SetEnabled(i % 2 == 0);
                button.onClick.Invoke(); Require(clicks == 1, "Shared bar duplicated click binding");
                Require(button.transform.parent.Find("Icon").GetComponent<RawImage>().texture != null, "Mail icon reuse failed");
                Debug.Log("LOVEPLUS_TELEPHONE_MINIGAME_UI_OK: real page builders, two portrait ratios, repeated HD/off, shared Mail bar");
                EditorApplication.Exit(0);
            }
            catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
            finally
            {
                LovePlusHighDefinitionUi.SetEnabled(previousHd);
                if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
                if (canvasRoot != null) UnityEngine.Object.DestroyImmediate(canvasRoot);
                if (cameraRoot != null) UnityEngine.Object.DestroyImmediate(cameraRoot);
            }
        }

        private static void CheckBack(GameObject page) => Require(page.transform.Find("Back Button")?.GetComponent<LovePlusHighDefinitionUiImage>() != null, "Page bypassed shared return");
        private static void Capture(Camera camera, int height, string path)
        {
            Canvas.ForceUpdateCanvases();
            var target = new RenderTexture(720, height * 3, 24);
            var previous = RenderTexture.active;
            var pixels = new Texture2D(720, height * 3, TextureFormat.RGBA32, false);
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 720, height * 3), 0, 0); pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(target);
            }
        }
        private static RectTransform Rect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); return rect;
        }
        private static void Set(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, Private).SetValue(host, value);
        private static T Get<T>(string name) => (T)typeof(LovePlusDemoBootstrap).GetField(name, Private).GetValue(host);
        private static object Call(string name) => typeof(LovePlusDemoBootstrap).GetMethod(name, Private).Invoke(host, null);
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
