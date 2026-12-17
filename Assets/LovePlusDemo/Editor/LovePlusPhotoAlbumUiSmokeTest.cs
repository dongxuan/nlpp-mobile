using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace LovePlus.Demo.Editor
{
    /// <summary>Actual album host, separate files, two mobile ratios, shared dialogs and live page turning.</summary>
    public static class LovePlusPhotoAlbumUiSmokeTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static LovePlusDemoBootstrap host;
        private static GameObject holder, canvasRoot, cameraRoot;
        private static LovePlusPhotoAlbumView view;
        private static string output;
        private static bool previousHd, previousPlayOptionsEnabled;
        private static EnterPlayModeOptions previousPlayOptions;
        private static double turnStarted;
        private static int animationStep;
        private static IEnumerator wallpaperFeedback;
        private static float previousTimeScale;
        private static readonly DateTime Clock = new DateTime(2026, 11, 2, 12, 0, 0);

        // Graphics required; exits itself after an Edit and Play mode check. Never opens real saves.
        public static void RunFromCommandLine()
        {
            previousHd = LovePlusHighDefinitionUi.Enabled; previousTimeScale = Time.timeScale;
            previousPlayOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            previousPlayOptions = EditorSettings.enterPlayModeOptions;
            try
            {
                typeof(LovePlus.Scenario.Editor.CameraSmokeTest).GetNestedType("Album", BindingFlags.NonPublic).GetMethod("Run").Invoke(null, null);
                typeof(LovePlusMyroomUiSmokeTest).GetMethod("VerifySaveDialog", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                output = Path.GetFullPath("Builds/tmp/album-ui-smoke/" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(output);
                holder = new GameObject("Isolated album host"); holder.SetActive(false); host = holder.AddComponent<LovePlusDemoBootstrap>();
                var session = new LovePlusPersistentSession(new LovePlusJsonSaveStore(Path.Combine(output, "saves")), "fixture", () => Clock);
                Set("persistentSession", session); Set("profilePreviewOnly", true); Set("loverEditorClock", (Func<DateTime>)(() => Clock));
                Set("gallerySaveRoot", Path.Combine(output, "gallery"));
                canvasRoot = new GameObject("Album test canvas", typeof(Canvas)); var canvas = canvasRoot.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace; canvas.scaleFactor = 3; Set("canvas", canvas);
                canvasRoot.AddComponent<GraphicRaycaster>();
                var safe = Rect("Safe Area", canvasRoot.transform); Set("safeAreaRoot", safe);
                Set("uiFont", LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular"));
                var shell = Rect("Fixture Room", canvasRoot.transform); shell.gameObject.AddComponent<Image>().color = new Color(.88f, .93f, .94f);
                shell.SetAsFirstSibling(); Set("loverRoomShellRoot", shell.gameObject);
                var header = Rect("Fixture Header", shell); Set("loverRoomPageHeader", header.gameObject);
                Set("loverRoomPageIcon", Rect("Header Icon", header).gameObject.AddComponent<Image>());
                var title = Rect("Header Title", header); title.sizeDelta = new Vector2(140, 16);
                Set("loverRoomPageTitle", title.gameObject.AddComponent<Image>());
                var caption = Rect("Header Caption", header).gameObject.AddComponent<Text>();
                LovePlusFonts.Bind(caption, Get<Font>("uiFont"));
                caption.fontSize = 14;
                caption.color = new Color32(34, 34, 34, 255);
                caption.rectTransform.sizeDelta = new Vector2(170, 20);
                Set("loverRoomPageCaption", caption);
                cameraRoot = new GameObject("Album camera", typeof(Camera)); var camera = cameraRoot.GetComponent<Camera>();
                camera.transform.position = new Vector3(0, 0, -10); camera.orthographic = true; camera.clearFlags = CameraClearFlags.SolidColor;
                canvas.worldCamera = camera;
                foreach (var height in new[] { 426, 530 })
                {
                    ((RectTransform)canvas.transform).sizeDelta = safe.sizeDelta = shell.sizeDelta = new Vector2(240, height);
                    camera.orthographicSize = height / 2f; Call("ShowLoverPhotoAlbum");
                    view = Get<LovePlusPhotoAlbumView>("albumView");
                    Require(((RectTransform)view.SearchButton.transform).rect.width < ((RectTransform)view.DeleteButton.transform).rect.width, "Search button must be narrower than bulk actions");
                    Require(view.GetComponentInChildren<LovePlusAlbumArrowMotion>(true) == null, "Obsolete side arrow");
                    var counter = view.GetComponentsInChildren<Text>().Single(t => t.name == "Album Page Number");
                    Require(counter.color == (Color)new Color32(174, 143, 117, 255) && counter.fontStyle == FontStyle.Italic, "Pagination color/style wrong");
                    Require(counter.transform.position.y < view.GetComponentInChildren<LovePlusAlbumFooterRule>().transform.position.y, "Counter not below dotted line");
                    Require(view.GetComponentsInChildren<Text>().Count(t => t.name.StartsWith("Page Dots ") && t.text == "···") == 2, "Missing page side dots");
                    Require(view.GetComponentsInChildren<RawImage>().Any(t => t.name == "Original Layered Paper Edge" && t.texture != null), "Missing original layered footer");
                    Require(view.PageSize == (height == 426 ? 9 : 12), "Unexpected mobile album capacity: " + view.PageSize);
                    Require(view.transform.Find("Back Button").GetComponent<LovePlusTexturedButton>() != null, "Common arced back action missing");
                    Require(view.GetComponentsInChildren<Text>().Any(t => t.text == "上一页") && view.GetComponentsInChildren<Text>().Any(t => t.text == "下一页"), "Missing footer page labels");
                    if (height == 426)
                    {
                        Require(view.transform.Find("Album Sheet 0/Album Import Preview") == null &&
                            !view.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("预览测试 CG")),
                            "Empty album must not display the test CG preview button.");
                        var seededAlbum = Get<LovePlusPhotoAlbum>("PhotoAlbum");
                        var sampleTex = new Texture2D(16, 12, TextureFormat.RGB24, false);
                        var samplePng = sampleTex.EncodeToPNG();
                        UnityEngine.Object.DestroyImmediate(sampleTex);
                        var offsets = new[] { 0, 0, 1, 2, 3, 5, 6, 7, 15, 25, 40, 60 };
                        for (var index = 0; index < 24; index++)
                        {
                            var photo = seededAlbum.Save(samplePng, Clock.AddDays(-offsets[index % offsets.Length]),
                                0, 16, 12, "fixture");
                            seededAlbum.Update(photo.id, "照片 " + (index + 1).ToString("00"), index % 5 == 0);
                        }
                        Require(seededAlbum.Read().Count == 24, "Seeded fixture album expected 24 photos.");
                    }
                    foreach (var hd in new[] { false, true, false })
                    {
                        LovePlusHighDefinitionUi.SetEnabled(hd); Call("RefreshAlbumPage", 0, false, 1);
                        Require(view.GetComponentsInChildren<RawImage>().Any(i => i.name == "Photo Image" && i.texture != null), "CG thumbnail not loaded");
                        Capture(camera, height, "album-" + height + "-" + hd);
                    }
                    Call("ShowAlbumSearch"); var popup = Get<LovePlusMyroomSaveDialog>("albumPopup");
                    Click("Popup Choice 4"); Click("Myroom Save No Button");
                    Require(Get<LovePlusPhotoAlbumFilter>("albumFilter") == LovePlusPhotoAlbumFilter.All && !popup.IsVisible, "Cancel applied filter");
                    Call("ShowAlbumSearch"); Click("Popup Choice 4"); Capture(camera, height, "search-" + height); Click("Myroom Save Yes Button");
                    Require(Get<LovePlusPhotoAlbumFilter>("albumFilter") == LovePlusPhotoAlbumFilter.Favorites, "Search choice not committed");
                    Require(view.GetComponentsInChildren<Button>().Count(b => b.name.StartsWith("Album Photo ")) == 5, "Favorites filter wrong");
                    VerifyFooterState(false, false);
                    Capture(camera, height, "single-page-footer-" + height);
                    Click("Album Search"); Click("Popup Choice 5"); Click("Myroom Save Yes Button");
                    Require(Get<LovePlusPhotoAlbumFilter>("albumFilter") == LovePlusPhotoAlbumFilter.PhotoMail &&
                        !view.GetComponentsInChildren<Button>().Any(b => b.name.StartsWith("Album Photo ")),
                        "Photo Mail filter must remain reachable and exclude ordinary photos");
                    VerifyFooterState(false, false);
                    Call("ConfirmAlbumExport", new object[] { Get<LovePlusPhotoAlbum>("PhotoAlbum").Read().ToArray() });
                    Capture(camera, height, "export-" + height); Click("Myroom Save No Button"); Require(!Get<bool>("albumExporting"), "Export cancel started work");
                    Call("DeleteAlbumUnfavorited"); Capture(camera, height, "delete-" + height); Click("Myroom Save No Button");
                    Require(Get<LovePlusPhotoAlbum>("PhotoAlbum").Read().Count == 24, "Delete cancel changed files");
                    Call("ShowAlbumSearch"); Click("Popup Choice 0"); Click("Myroom Save Yes Button");
                    VerifyPageTargets(camera, height);
                    var currentEntries = Get<LovePlusPhotoAlbum>("PhotoAlbum").Read();
                    var entry = currentEntries.First(e => e.Record.is_new == true);
                    var entrySlot = currentEntries.ToList().FindIndex(e => e.Record.id == entry.Record.id);
                    Require(entry.Record.is_new == true && view.GetComponentsInChildren<LovePlusAlbumNewBadge>().Any(b => b.PhotoId == entry.Record.id), "New photos have no badge");
                    var badge = view.GetComponentsInChildren<LovePlusAlbumNewBadge>().First(b => b.PhotoId == entry.Record.id);
                    var pulse = typeof(LovePlusAlbumNewBadge).GetMethod("Apply", Private);
                    pulse.Invoke(badge, new object[] { 0f }); var bright = badge.GetComponent<CanvasGroup>().alpha;
                    pulse.Invoke(badge, new object[] { 1.4f }); Require(badge.GetComponent<CanvasGroup>().alpha < bright, "NEW does not breathe slowly");
                    var moreButton = view.GetComponentsInChildren<Button>().Single(b => b.name == "Photo More " + entry.Record.id);
                    var card = moreButton.transform.parent.GetComponent<Button>();
                    Require(card.targetGraphic.transform.GetSiblingIndex() > moreButton.transform.GetSiblingIndex() &&
                        !card.targetGraphic.raycastTarget && card.colors.selectedColor.a > 0,
                        "The selected-card shade must cover the more icon without intercepting its input.");
                    ClickExpandedMoreTarget("Photo More " + entry.Record.id, camera);
                    Require(Get<GameObject>("albumFullscreenRoot") == null, "More opened photograph");
                    Require(view.GetComponentsInChildren<LovePlusAlbumNewBadge>().Any(b => b.PhotoId == entry.Record.id), "More cleared NEW");
                    Capture(camera, height, "photo-actions-" + height);
                    Click("Photo Action 0");
                    var details = Get<LovePlusPhotoDetailsDialog>("albumDetails");
                    Require(details != null && !popup.IsVisible && details.GetComponentsInChildren<InputField>().Length == 1, "Details still uses generic confirmation frame");
                    Require(details.GetComponentsInChildren<Text>().Count(t => t.name == "Header Text") == 5, "Original blue sections missing");
                    Require(!details.GetComponentsInChildren<Text>().Any(t => t.text == "保存" || t.text == "取消" || t.text.Contains("INFORMATION")), "Extra details actions remain");
                    var originalFavorite = entry.HasFavoriteState ? entry.Record.favorite : (bool?)null;
                    Click("Album Favorite ON"); Require(Get<LovePlusPhotoAlbum>("PhotoAlbum").Read().Single(e => e.Record.id == entry.Record.id).Record.favorite, "ON did not persist");
                    Click("Album Favorite OFF");
                    if (originalFavorite == true) Click("Album Favorite ON");
                    var titleField = details.GetComponentInChildren<InputField>(); titleField.text = "详情标题 " + height;
                    titleField.onEndEdit.Invoke(titleField.text);
                    Require(Get<LovePlusPhotoAlbum>("PhotoAlbum").Read().Single(e => e.Record.id == entry.Record.id).Record.title == titleField.text, "Title end-edit did not save");
                    var inside = details.GetComponentsInChildren<Button>().Single(b => b.name == "Original Photo Details"); inside.onClick.Invoke();
                    Require(details.gameObject.activeInHierarchy, "Inside click closed details");
                    foreach (var hd in new[] { false, true })
                    {
                        LovePlusHighDefinitionUi.SetEnabled(hd); Capture(camera, height, "details-" + height + "-" + hd);
                    }
                    Click("Album Details Outside"); Require(Get<LovePlusPhotoDetailsDialog>("albumDetails") == null, "Outside did not close details");
                    Require(view.GetComponentsInChildren<LovePlusAlbumNewBadge>().Any(b => b.PhotoId == entry.Record.id), "Metadata edit cleared NEW");
                    Click("Photo More " + entry.Record.id); Click("Photo Action 1"); Click("Myroom Save No Button");
                    Click("Photo More " + entry.Record.id); Click("Photo Action 3"); Click("Myroom Save No Button");
                    Click("Album Photo " + entrySlot);
                    var fullscreen = Get<GameObject>("albumFullscreenRoot");
                    Require(fullscreen != null && fullscreen.transform.parent == canvas.transform && fullscreen.GetComponent<Image>().color == Color.black && !popup.IsVisible,
                        "Photo viewer is not independent black full screen");
                    Require(fullscreen.GetComponentsInChildren<Image>().Count(image => image.name == "Close X Stroke" &&
                        !image.raycastTarget) == 2, "Fullscreen close must draw both strokes of the X.");
                    Capture(camera, height, "photo-" + height);
                    Require(!view.GetComponentsInChildren<LovePlusAlbumNewBadge>().Any(b => b.PhotoId == entry.Record.id), "Viewing did not clear NEW");
                    Require(Get<LovePlusPhotoAlbum>("PhotoAlbum").Read().Single(e => e.Record.id == entry.Record.id).Record.is_new == false,
                        "Viewed photo restored NEW on reread");
                    Click("Album Fullscreen Close"); Require(Get<GameObject>("albumFullscreenRoot") == null && Get<GameObject>("albumActionMenuRoot") == null, "X opened old actions dialog");
                    Click("Photo More " + entry.Record.id); Click("Photo Action 0"); Click("Album Details Outside"); Require(!popup.IsVisible, "Details retained generic popup");
                    Call("StopLoverInventoryUi");
                    VerifyDetailsEdges(camera, height);
                }
                VerifyLoverSettings(cameraRoot.GetComponent<Camera>());
                // Reopen in Play mode with the same explicit preview data; only this view starts coroutines.
                Call("ShowLoverPhotoAlbum"); view = Get<LovePlusPhotoAlbumView>("albumView");
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
                EditorApplication.playModeStateChanged += OnPlay; EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Fail(error); }
        }
        private static void OnPlay(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            EditorApplication.playModeStateChanged -= OnPlay;
            try { LovePlusHighDefinitionUi.SetEnabled(true); Call("RefreshAlbumPage", 1, true, 1); Require(view.IsTurning, "Page animation did not start"); turnStarted = EditorApplication.timeSinceStartup; EditorApplication.update += CheckAnimation; }
            catch (Exception error) { Fail(error); }
        }
        private static void CheckAnimation()
        {
            try
            {
                var elapsed = EditorApplication.timeSinceStartup - turnStarted;
                Require(elapsed < 12, "Page transition never completed loading/turning");
                if (animationStep == 7)
                {
                    if (wallpaperFeedback.MoveNext()) return;
                    Debug.Log("LOVEPLUS_ALBUM_UI_OK: 24 isolated CG, 9/12 slots, HD/off, dialogs, favorite protection; footer/NEW/read persistence, black fullscreen/X, shared Map actions, stable next/previous curl, footer page controls and cancellation; screenshots=" + output);
                    Finish(0);
                    return;
                }
                var curl = view.GetComponentInChildren<LovePlusAlbumPageTurn>();
                if ((animationStep == 0 || animationStep == 2) && curl != null)
                {
                    Require(view.GetComponentsInChildren<RectTransform>().Where(r => r.name.StartsWith("Album Sheet ")).All(r => r.localScale == Vector3.one), "Live sheets are still horizontally compressed");
                    var actualProgress = curl.Progress;
                    for (var frame = 0; frame <= 5; frame++)
                    {
                        curl.SetProgress(frame / 5f);
                        Capture(cameraRoot.GetComponent<Camera>(), 530, "turn-" + (animationStep == 0 ? "next" : "previous") + "-" + frame);
                    }
                    curl.SetProgress(actualProgress); animationStep++;
                }
                if (animationStep == 1 && !view.IsTurning)
                {
                    Require(view.Page == 1 && !view.GetComponentsInChildren<Image>().Any(i => i.name == "Album Turn Blocker"), "Forward turn did not settle");
                    Require(view.transform.Find("Album Previous Page").gameObject.activeSelf, "Previous page action missing");
                    previousTimeScale = Time.timeScale; Time.timeScale = 0;
                    Call("RefreshAlbumPage", 0, true, -1); animationStep = 2; return;
                }
                if (animationStep == 3 && !view.IsTurning)
                {
                    Require(view.Page == 0, "Reverse curl did not settle while game time paused");
                    Call("RefreshAlbumPage", 1, true, 1); view.gameObject.SetActive(false); view.gameObject.SetActive(true);
                    Require(!view.IsTurning && !view.GetComponentsInChildren<Image>().Any(i => i.name == "Album Turn Blocker") && view.GetComponentInChildren<LovePlusAlbumPageTurn>() == null,
                        "Cancelled loading retained overlay/blocker");
                    animationStep = 4; return;
                }
                if (animationStep == 4)
                {
                    if (view.GetComponentsInChildren<LovePlusAlbumSheet>().Any(owner => !owner.IsReady)) return;
                    Require(view.GetComponentsInChildren<RawImage>().Where(i => i.name == "Photo Image").All(i => i.texture != null), "Cancelled load did not resume");
                    Call("RefreshAlbumPage", 0, true, -1); animationStep = 5; return;
                }
                if (animationStep == 5)
                {
                    if (curl == null) return;
                    curl.SetProgress(.45f); view.gameObject.SetActive(false); view.gameObject.SetActive(true);
                    Require(!view.IsTurning && view.GetComponentInChildren<LovePlusAlbumPageTurn>() == null, "Cancelling an actual curl retained its surface");
                    animationStep = 6; return;
                }
                if (animationStep != 6) return;
                Require(!Resources.FindObjectsOfTypeAll<RenderTexture>().Any(rt => rt.name == "Album Stable Page"), "Page snapshot leaked after cancellation");
                Time.timeScale = previousTimeScale;
                Call("DeleteAlbumUnfavorited"); Click("Myroom Save Yes Button");
                var remaining = Get<LovePlusPhotoAlbum>("PhotoAlbum").Read();
                Require(remaining.Count == 5 && remaining.All(e => e.Record.favorite), "Bulk deletion lost favorites");
                VerifyMapListReuse();
                VerifyDetailsPersistence();
                wallpaperFeedback = VerifyWallpaperFeedback();
                turnStarted = EditorApplication.timeSinceStartup;
                animationStep = 7;
            }
            catch (Exception error) { Fail(error); }
        }

        private static IEnumerator VerifyWallpaperFeedback()
        {
            cameraRoot.AddComponent<AudioListener>();
            var audio = canvasRoot.AddComponent<UnityScenarioAudioSink>();
            var catalog = LovePlusResources.Load<TextAsset>("LovePlusDemo/Runtime/unity_audio_v1");
            audio.Initialize(LovePlusAudioDocument.FromJson(catalog.text), null);
            Set("audioPresentation", audio);
            var played = new List<uint>();
            audio.PlaybackStarted += (bus, entry) => played.Add(entry.selector);
            Call("OpenLoverWallpaperPicker", true);
            var picker = Get<LovePlusPhotoAlbumView>("albumView");
            var thumbnail = picker.GetComponentsInChildren<Button>().Single(button => button.name == "Album Photo 0");
            var pointer = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(thumbnail.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            while (played.Count == 0) yield return null;
            Require(played.SequenceEqual(new[] { 0x01000319u }) && Get<GameObject>("albumFullscreenRoot") == null,
                "Wallpaper thumbnail must play CURSOL on press before preview.");
            ExecuteEvents.Execute(thumbnail.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(thumbnail.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            var settled = EditorApplication.timeSinceStartup + .5;
            while (EditorApplication.timeSinceStartup < settled) yield return null;
            Require(played.Count == 1 && Get<GameObject>("albumFullscreenRoot") != null,
                "Wallpaper thumbnail release must open preview without an additional sound.");
            Debug.Log("LOVEPLUS_WALLPAPER_AUDIO_PASS selector=01000319");
        }

        private static void VerifyDetailsPersistence()
        {
            var parent = Rect("Details Lifecycle Fixture", canvasRoot.transform); parent.sizeDelta = new Vector2(240, 426);
            var saves = 0; var dismisses = 0; string savedTitle = null; bool? savedFavorite = null;
            var details = LovePlusPhotoDetailsDialog.Open(parent, Get<Font>("uiFont"), "原标题", "2026年11月2日", "屋顶", "无", null,
                (title, favorite) => { saves++; savedTitle = title; savedFavorite = favorite; }, () => dismisses++);
            var titleInput = details.GetComponentInChildren<InputField>(); titleInput.text = "  已编辑  "; titleInput.onEndEdit.Invoke(titleInput.text);
            var outside = details.GetComponent<Button>(); outside.onClick.Invoke(); outside.onClick.Invoke(); titleInput.onEndEdit.Invoke("迟到的旧输入");
            Require(saves == 1 && dismisses == 1 && savedTitle == "已编辑" && savedFavorite == null, "Details duplicated autosave, invented favorite or accepted stale callback");
            var fail = true; saves = 0; dismisses = 0;
            details = LovePlusPhotoDetailsDialog.Open(parent, Get<Font>("uiFont"), "", "未记录", "未记录", "未记录", false,
                (title, favorite) => { if (fail) throw new IOException("Expected details-save fixture failure"); saves++; }, () => dismisses++);
            titleInput = details.GetComponentInChildren<InputField>(); titleInput.text = "保留输入"; titleInput.onEndEdit.Invoke(titleInput.text);
            Require(details.gameObject.activeInHierarchy && titleInput.text == "保留输入" && saves == 0, "Failed save lost draft");
            fail = false; details.GetComponent<Button>().onClick.Invoke(); Require(saves == 1 && dismisses == 1, "Failed save could not retry on outside close");
            UnityEngine.Object.DestroyImmediate(parent.gameObject);
        }
        private static void VerifyLoverSettings(Camera camera)
        {
            var font = Get<Font>("uiFont");
            var overlay = holder.AddComponent<LovePlusGameSettingsOverlay>();
            overlay.Initialize(canvasRoot.transform, font, new LovePlusGameSettingsState(), _ => { });
            Set("settingsOverlay", overlay);
            LovePlusFonts.Bind(Get<Text>("loverRoomPageCaption"), font);
            var caption = Get<Text>("loverRoomPageCaption");
            caption.rectTransform.anchorMin = caption.rectTransform.anchorMax = new Vector2(.5f, .5f);
            caption.rectTransform.anchoredPosition = Vector2.zero; caption.rectTransform.sizeDelta = new Vector2(170, 20);
            caption.color = new Color32(34, 34, 34, 255); caption.alignment = TextAnchor.MiddleCenter; caption.fontSize = 14;
            var store = new LovePlusRoomWallpaperStore(Get<string>("gallerySaveRoot"));
            Require(!store.HasWallpaper, "Settings fixture already has wallpaper");
            Call("ShowLoverMinigames");
            var games = Get<GameObject>("loverInventoryRoot").GetComponentsInChildren<LovePlusOptionMenuItem>();
            Require(games.Length > 0 && games.All(item => item.Label.fontSize == 13) && caption.text == "小游戏",
                "Minigames must use the patterned menu defaults and a live centered heading.");
            Capture(camera, 530, "minigame-menu");
            Call("ShowLoverSettingsMenu", false);
            var savePreview = holder.AddComponent<LovePlusMyroomSaveDialog>();
            savePreview.Initialize(canvasRoot.transform, font, () => throw new InvalidOperationException("Preview cannot save"),
                null, null, Get<GameObject>("loverInventoryRoot"), Get<GameObject>("loverRoomPageHeader"));
            savePreview.Show();
            Require(canvasRoot.GetComponentsInChildren<LovePlusInformationDialog>().Any(), "Save did not use the shared dialog.");
            Capture(camera, 530, "room-save-confirmation");
            Click("Myroom Save No Button");
            Require(!savePreview.IsVisible && Get<GameObject>("loverInventoryRoot").activeInHierarchy,
                "Save cancel did not restore the original host.");
            Require(Get<GameObject>("loverInventoryRoot").GetComponentsInChildren<Button>().Count(b => b.name != "Back Button" && b.GetComponent<LovePlusOptionMenuItem>() != null) == 6,
                "Lover options must include the debug menu and About row alongside the other shared My Data rows");
            Capture(camera, 530, "lover-settings");
            Click("Lover UI Debug Settings");
            Require(overlay.IsVisible, "Lover options did not open the debug menu.");
            Click("Debug UI Components");
            Require(canvasRoot.GetComponentsInChildren<Button>().Any(b => b.name == "Loading Preview Tab"),
                "The debug menu did not open the complete component preview.");
            overlay.Back();
            Require(canvasRoot.GetComponentsInChildren<Button>().Any(b => b.name == "Debug UI Components"),
                "Back from the preview did not return to the debug menu.");
            overlay.Back();
            Require(!overlay.IsVisible && Get<GameObject>("loverInventoryRoot").activeInHierarchy,
                "Back from the debug menu did not restore Lover options.");
            Click("Sound Display Settings"); Require(overlay.IsVisible, "Sound/display submenu did not open existing settings");
            Require(!canvasRoot.GetComponentsInChildren<Transform>(true).Any(part => part.name == "Debug Menu Entry"),
                "Sound/display still creates the removed debug shortcut.");
            Require(!overlay.GetComponentsInChildren<Button>().Any(b => b.name == "Myroom Skip Mode"), "Mode row remains in sound/display");
            Capture(camera, 530, "sound-display"); overlay.Close();
            Click("Lover Mode Switch"); Capture(camera, 530, "mode-confirm"); Click("Myroom Save No Button");
            Click("Wallpaper Settings"); Require(!canvasRoot.GetComponentsInChildren<Button>().Single(b => b.name == "Remove Wallpaper").interactable,
                "Unset wallpaper deletion must be disabled");
            Capture(camera, 530, "wallpaper-menu-unset");
            Click("Wallpaper Pictures"); view = Get<LovePlusPhotoAlbumView>("albumView");
            Require(!view.DeleteButton.gameObject.activeSelf && !view.ExportButton.gameObject.activeSelf && !view.SearchButton.gameObject.activeSelf,
                "Standard wallpaper picker exposes album toolbar");
            Require(view.GetComponentsInChildren<Button>().Count(b => b.name.StartsWith("Album Photo ")) == 3 &&
                !view.GetComponentsInChildren<Button>().Any(b => b.name.StartsWith("Photo More ")), "Wallpaper picker does not use exactly the shipped three pictures");
            Capture(camera, 530, "standard-wallpapers");
            Click("Album Photo 0"); Capture(camera, 530, "wallpaper-fullscreen"); Click("Set Room Wallpaper");
            Require(store.HasWallpaper && new LovePlusRoomWallpaperStore(Get<string>("gallerySaveRoot")).Read().SequenceEqual(store.Read()), "Wallpaper did not persist");
            VerifyWallpaperBackdrop();
            Click("Myroom Save Yes Button"); Click("Back Button");
            Require(canvasRoot.GetComponentsInChildren<Button>().Single(b => b.name == "Remove Wallpaper").interactable, "Set wallpaper deletion remains disabled");
            Click("Remove Wallpaper"); Click("Myroom Save No Button"); Require(store.HasWallpaper, "Cancel deleted wallpaper");
            Click("Album Pictures"); view = Get<LovePlusPhotoAlbumView>("albumView");
            Require(!view.DeleteButton.gameObject.activeSelf && !view.ExportButton.gameObject.activeSelf && view.SearchButton.gameObject.activeSelf &&
                !view.GetComponentsInChildren<Button>().Any(b => b.name.StartsWith("Photo More ")), "Album wallpaper picker toolbar/actions wrong");
            Capture(camera, 530, "album-wallpaper-picker");
            Click("Album Search"); Click("Popup Choice 4"); Click("Myroom Save Yes Button");
            Require(view.GetComponentsInChildren<Button>().Count(b => b.name.StartsWith("Album Photo ")) == 5, "Wallpaper search bypasses album filters");
            Click("Album Photo 0"); Click("Set Room Wallpaper"); Click("Myroom Save Yes Button");
            var saved = store.Read();
            try { store.Save(new byte[] { 1, 2 }); throw new InvalidOperationException("Invalid wallpaper was accepted"); }
            catch (ArgumentException) { Require(store.Read().SequenceEqual(saved), "Invalid wallpaper lost previous selection"); }
            Click("Back Button"); Click("Remove Wallpaper"); Capture(camera, 530, "wallpaper-delete"); Click("Myroom Save Yes Button");
            Require(!store.HasWallpaper, "Wallpaper deletion did not persist");
            Call("ShowLoverSettingsMenu", true);
            Require(canvasRoot.GetComponentsInChildren<Text>().Any(t => t.text == "实时模式"), "Skip settings lacks real-time switch");
            Capture(camera, 530, "skip-settings");
            Call("ShowLoverSettingsMenu", false); Click("Lover Time Settings");
            Capture(camera, 530, "time-information"); Click("Myroom Save Yes Button");
            Click("Hour Up"); Click("Minute Down");
            Require(canvasRoot.GetComponentsInChildren<Text>().Any(t => t.name == "Offset Hours" && t.text == "01") &&
                canvasRoot.GetComponentsInChildren<Text>().Any(t => t.name == "Offset Minutes" && t.text == "59"), "Time UI draft cannot change");
            Capture(camera, 530, "time-settings"); Click("Sync Phone Time"); Click("Myroom Save No Button");
            Call("StopLoverInventoryUi");
            // The unchanged Friend entry opens this same overlay directly, with no Lover menu.
            overlay.Show(LovePlusGameSettingsHost.Myroom, null); Require(overlay.IsVisible, "Friend sound/display overlay regressed"); overlay.Close();
        }
        private static void VerifyWallpaperBackdrop()
        {
            // Explicit presentation fixture only; this does not claim a natural confession or old-save migration.
            var lover = Get<LovePlusPersistentSession>("persistentSession").Progression.LoverMode;
            var availability = lover.Availability; var mode = lover.NativeMode;
            var fixture = Rect("Wallpaper backdrop fixture", canvasRoot.transform); fixture.sizeDelta = new Vector2(240, 426);
            fixture.anchoredPosition = new Vector2(10000, 0);
            var backdrops = (IList)typeof(LovePlusDemoBootstrap).GetField("roomBackdrops", Private).GetValue(host);
            var count = backdrops.Count;
            try
            {
                Call("CreateRoomBackdrop", fixture);
                typeof(LovePlusLoverModeState).GetProperty("Availability").SetValue(lover, LovePlusLoverStateAvailability.Available);
                typeof(LovePlusLoverModeState).GetProperty("NativeMode").SetValue(lover, 2);
                Require((bool)Call("TryApplyRoomWallpaper"), "Saved wallpaper not applied to room backdrop");
                var image = fixture.GetComponentInChildren<Image>();
                Require(image.sprite != null && image.sprite.texture != null && Mathf.Abs(image.rectTransform.localEulerAngles.z) < .1f,
                    "Wallpaper retained sideways JPEG rotation");
                Require(image.rectTransform.rect.width >= 239 && image.rectTransform.rect.height >= 425, "Wallpaper does not cover room");
                typeof(LovePlusLoverModeState).GetProperty("NativeMode").SetValue(lover, 1);
                Require(!(bool)Call("TryApplyRoomWallpaper"), "Friend mode inherited Lover wallpaper override");
            }
            finally
            {
                typeof(LovePlusLoverModeState).GetProperty("Availability").SetValue(lover, availability);
                typeof(LovePlusLoverModeState).GetProperty("NativeMode").SetValue(lover, mode);
                while (backdrops.Count > count) backdrops.RemoveAt(backdrops.Count - 1);
                UnityEngine.Object.DestroyImmediate(fixture.gameObject);
            }
        }
        private static void VerifyMapListReuse()
        {
            var mapRoot = Rect("Map List Reuse Fixture", canvasRoot.transform); mapRoot.sizeDelta = new Vector2(240, 530);
            var map = mapRoot.gameObject.AddComponent<LovePlusTownMapView>();
            typeof(LovePlusTownMapView).GetField("chrome", Private).SetValue(map, mapRoot);
            typeof(LovePlusTownMapView).GetField("font", Private).SetValue(map, Get<Font>("uiFont"));
            var selected = 0;
            var retiredRowsPresented = 0;
            var places = new[] { "游乐园", "室内泳池", "天象馆" };
            Button FindButton(string name) => mapRoot.GetComponentsInChildren<Button>().Single(b => b.name == name);
            map.ShowPlaceList(places, _ => selected++, indices => retiredRowsPresented += indices.Count);
            var row = FindButton("Town Map Place Row 0");
            Require(row.transform.Find("List Row Background").GetComponent<LovePlusHighDefinitionUiRawImage>() != null, "Map bypassed shared action row");
            Capture(cameraRoot.GetComponent<Camera>(), 530, "shared-map-list");
            var oldDismiss = FindButton("Town Map Place List Overlay").onClick;
            var oldScroll = mapRoot.GetComponentInChildren<ScrollRect>();
            var oldScrollEvent = oldScroll.onValueChanged;
            var oldRow = row.onClick;
            oldDismiss.Invoke();
            Require(!map.HasPlaceList, "Current outside tap did not close the list.");
            var presentedAtClose = retiredRowsPresented;
            map.ShowPlaceList(places, _ => selected++, null);
            oldDismiss.Invoke(); oldScrollEvent.Invoke(Vector2.zero); oldRow.Invoke();
            Require(map.HasPlaceList && retiredRowsPresented == presentedAtClose && selected == 0,
                "Retired map list callback affected its replacement.");
            var currentRow = FindButton("Town Map Place Row 0").onClick;
            currentRow.Invoke(); currentRow.Invoke();
            Require(selected == 1 && !map.HasPlaceList, "Current map row must select and close exactly once.");
            UnityEngine.Object.DestroyImmediate(mapRoot.gameObject);
        }
        private static void Click(string name) => canvasRoot.GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();
        private static void ClickExpandedMoreTarget(string name, Camera camera)
        {
            // In this synchronous Editor fixture the newly rebuilt cards need a render to acquire UI depths.
            Capture(camera, Mathf.RoundToInt(camera.orthographicSize * 2), "more-target-" + Mathf.RoundToInt(camera.orthographicSize * 2));
            var target = canvasRoot.GetComponentsInChildren<Button>().Single(b => b.name == name);
            var rect = (RectTransform)target.transform; var icon = rect.Find("More Icon").GetComponent<LovePlusAlbumMoreGraphic>();
            Require(rect.rect.size == new Vector2(28, 28) && icon.rectTransform.rect.size == new Vector2(14, 14) && !icon.raycastTarget,
                "More target must grow without resizing the visible icon");
            var screen = (Vector2)camera.WorldToScreenPoint(rect.TransformPoint(new Vector3(-8, -8)));
            Require(!RectTransformUtility.RectangleContainsScreenPoint(icon.rectTransform, screen, camera), "Hit fixture is inside visible icon");
            var eventRoot = new GameObject("More target event fixture", typeof(EventSystem));
            try
            {
                var pointer = new PointerEventData(eventRoot.GetComponent<EventSystem>()) { position = screen, button = PointerEventData.InputButton.Left };
                var hits = new List<RaycastResult>(); canvasRoot.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
                Require(hits.Count > 0 && hits[0].gameObject == target.gameObject, "Expanded area hits the photo instead of its more button: " +
                    string.Join(",", hits.Select(hit => hit.gameObject.name)) + "; screen=" + screen + "; target=" + rect.position + "; depth=" + rect.GetComponent<Image>().depth);
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerClickHandler);
                Require(Get<GameObject>("albumActionMenuRoot") != null, "Expanded target did not open actions");
            }
            finally { UnityEngine.Object.DestroyImmediate(eventRoot); }
        }
        private static void VerifyFooterState(bool canGoBack, bool canGoForward)
        {
            var buttons = view.GetComponentsInChildren<Button>();
            Require(buttons.Single(b => b.name == "Album Previous Page").IsInteractable() == canGoBack &&
                buttons.Single(b => b.name == "Album Next Page").IsInteractable() == canGoForward,
                "Both footer buttons must be visible and reflect the available directions.");
        }

        private static void VerifyPageTargets(Camera camera, int height)
        {
            Call("RefreshAlbumPage", int.MaxValue, false, 1);
            VerifyFooterState(true, false);
            Call("RefreshAlbumPage", 0, false, 1);
            VerifyFooterState(false, true);
            var eventRoot = new GameObject("Arrow hit fixture", typeof(EventSystem));
            try
            {
                foreach (var name in new[] { "Album Previous Page", "Album Next Page" })
                {
                    Call("RefreshAlbumPage", name == "Album Previous Page" ? 1 : 0, false, 1);
                    var button = view.GetComponentsInChildren<Button>().Single(b => b.name == name);
                    var rect = (RectTransform)button.transform;
                    Require(rect.anchorMax == Vector2.right && rect.rect.height <= 36, "Page control outside footer");
                    Capture(camera, height, name + "-" + height);
                    var pointer = new PointerEventData(eventRoot.GetComponent<EventSystem>())
                        { position = camera.WorldToScreenPoint(rect.TransformPoint(rect.rect.center)) };
                    var hits = new List<RaycastResult>();
                    canvasRoot.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
                    Require(hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == button.gameObject,
                        "Footer page button did not receive the touch");
                }
                Call("RefreshAlbumPage", 0, false, 1); Capture(camera, height, "footer-and-more-targets-" + height);
                foreach (var button in view.GetComponentsInChildren<Button>().Where(b => b.name.StartsWith("Photo More ")))
                {
                    var point = (Vector2)camera.WorldToScreenPoint(button.transform.position);
                    var pointer = new PointerEventData(eventRoot.GetComponent<EventSystem>()) { position = point };
                    var hits = new List<RaycastResult>(); canvasRoot.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
                    Require(hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == button.gameObject,
                         "Photo more target received no touch: " + button.name);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(eventRoot); Call("RefreshAlbumPage", 0, false, 1); }
        }
        private static void VerifyDetailsEdges(Camera camera, int height)
        {
            LovePlusHighDefinitionUi.SetEnabled(true);
            var rect = Rect("Details Background Geometry Fixture", canvasRoot.transform); rect.sizeDelta = new Vector2(216, 200);
            rect.gameObject.AddComponent<LovePlusPhotoDetailsBackground>();
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(720, height * 3, 24); var pixels = new Texture2D(720, height * 3, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = rt; camera.Render(); RenderTexture.active = rt;
                pixels.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); pixels.Apply();
                File.WriteAllBytes(Path.Combine(output, "details-background-" + height + ".png"), pixels.EncodeToPNG());
                Func<float, float, Color> sample = (x, y) =>
                {
                    var point = camera.WorldToViewportPoint(rect.TransformPoint(new Vector3(x - 108, 100 - y)));
                    return pixels.GetPixel(Mathf.FloorToInt(point.x * rt.width), Mathf.FloorToInt(point.y * rt.height));
                };
                Require(sample(20, 3).r < .75f && sample(190, 3).r > .97f, "Gray top must taper to the right, white above slope");
                Require(sample(20, 196).r > .97f && sample(190, 196).r < .85f, "Cyan bottom must taper to the left, white below slope");
                foreach (var y in new[] { 10, 50, 100, 150, 190 })
                {
                    var edge = sample(214, y); Require(edge.r > .97f && edge.g > .97f && edge.b > .97f, "Unexpected colored right border");
                }
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(rect.gameObject);
            }
        }
        private static void Capture(Camera camera, int height, string name)
        {
            Canvas.ForceUpdateCanvases(); var rt = new RenderTexture(720, height * 3, 24); var pixels = new Texture2D(720, height * 3, TextureFormat.RGBA32, false); var previous = RenderTexture.active;
            try { camera.targetTexture = rt; camera.Render(); RenderTexture.active = rt; pixels.ReadPixels(new Rect(0, 0, 720, height * 3), 0, 0); pixels.Apply(); File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG()); }
            finally { camera.targetTexture = null; RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(rt); }
        }
        private static RectTransform Rect(string name, Transform parent) { var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false); return rect; }
        private static void Set(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, Private).SetValue(host, value);
        private static T Get<T>(string name)
        {
            var field = typeof(LovePlusDemoBootstrap).GetField(name, Private);
            if (field != null) return (T)field.GetValue(host);
            return (T)typeof(LovePlusDemoBootstrap).GetProperty(name, Private).GetValue(host);
        }
        private static object Call(string name, params object[] args) => typeof(LovePlusDemoBootstrap).GetMethod(name, Private).Invoke(host, args);
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        private static void Fail(Exception error) { Debug.LogException(error); Finish(1); }
        private static void Finish(int code)
        {
            EditorApplication.update -= CheckAnimation; EditorApplication.playModeStateChanged -= OnPlay;
            EditorSettings.enterPlayModeOptionsEnabled = previousPlayOptionsEnabled; EditorSettings.enterPlayModeOptions = previousPlayOptions;
            Time.timeScale = previousTimeScale; LovePlusHighDefinitionUi.SetEnabled(previousHd);
            EditorApplication.Exit(code);
        }
    }
}
