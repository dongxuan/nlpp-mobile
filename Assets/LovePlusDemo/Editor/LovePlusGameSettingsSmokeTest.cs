using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LovePlus.Scenario;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusGameSettingsSmokeTest
    {
        public static async void RunLabFromCommandLine()
        {
            try
            {
                var content = System.Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
                if (System.IO.File.Exists(System.IO.Path.Combine(content, "rom-index.json")))
                    content = System.IO.Directory.GetParent(content).FullName;
                var mount = LovePlus.Content.LovePlusResources.Mount(content);
                while (mount.MoveNext()) await System.Threading.Tasks.Task.Yield();
                foreach (var girl in new[] { "rinko", "manaka", "nene" })
                {
                    var request = LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(
                        "LovePlusDemo/Characters/" + girl + "_opening_presentation_animated");
                    while (!request.isDone) await System.Threading.Tasks.Task.Yield();
                    Require(request.asset != null, "Failed to load " + girl);
                }
                LovePlusLocalBackupSmoke.Run();
                RunSettingsTypographyFromCommandLine();
                EditorApplication.Exit(0);
            }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        // Real compact font-settings controls, including fonts whose line metrics exceed the old inset.
        public static void RunSettingsTypographyFromCommandLine()
        {
            var output = System.IO.Path.GetFullPath(Environment.GetEnvironmentVariable("LOVEPLUS_SETTINGS_UI_OUTPUT") ??
                "Builds/tmp/settings-chrome");
            System.IO.Directory.CreateDirectory(output);
            var content = Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
            if (!string.IsNullOrEmpty(content) && LovePlus.Content.LovePlusResources.MountedRoot == null)
            {
                if (System.IO.File.Exists(System.IO.Path.Combine(content, "rom-index.json")))
                    content = System.IO.Directory.GetParent(content).FullName;
                var mount = LovePlus.Content.LovePlusResources.Mount(content);
                while (mount.MoveNext())
                    if (mount.Current != null) throw new InvalidOperationException("Use a ROM-only test resource directory.");
            }
            var previous = new LovePlusGameSettingsState {
                InterfaceFontId = LovePlusFonts.SelectedId(LovePlusFontRole.Interface),
                StoryFontId = LovePlusFonts.SelectedId(LovePlusFontRole.Story) };
            var failures = new List<string>();
            GameObject root = null, cameraObject = null, host = null;
            RenderTexture target = null;
            var oldTarget = RenderTexture.active;
            try
            {
                root = new GameObject("Typography Canvas", typeof(RectTransform), typeof(Canvas));
                cameraObject = new GameObject("Typography Camera", typeof(Camera));
                host = new GameObject("Typography Host");
                target = new RenderTexture(720, 1600, 24);
                var camera = cameraObject.GetComponent<Camera>();
                camera.transform.position = new Vector3(0, 0, -10);
                camera.orthographic = true;
                camera.orthographicSize = 1600f / 6;
                camera.cullingMask = 1 << 30;
                camera.targetTexture = target;
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                canvas.scaleFactor = 3;
                ((RectTransform)root.transform).sizeDelta = new Vector2(240, 1600f / 3);
                var state = new LovePlusGameSettingsState();
                var overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                overlay.Initialize(root.transform, LovePlusFonts.Current(LovePlusFontRole.Interface), state,
                    _ => { });
                overlay.Show(() => { });
                foreach (var entry in LovePlusFonts.Entries)
                {
                    state.InterfaceFontId = entry.id;
                    LovePlusFonts.Configure(state);
                    foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    foreach (var name in new[] { "Story Font Settings", "Interface Font Settings" })
                    {
                        var label = RequireTransform(root, name).GetComponent<LovePlusTexturedButton>().Label;
                        Debug.Log($"SETTINGS_TYPOGRAPHY font={entry.id} button={name} height={label.rectTransform.rect.height} " +
                            $"verts={label.cachedTextGenerator.vertexCount} characters={label.cachedTextGenerator.characterCountVisible}");
                        if (label.cachedTextGenerator.vertexCount < 8)
                            failures.Add(entry.id + ": compact settings label has no glyph geometry");
                    }
                    if (entry.id == "sarasa-ui-sc")
                    {
                        var pixels = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); pixels.Apply();
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "sound-display-sarasa.png"), pixels.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(pixels);
                    }
                }
                VerifyBackgroundBlurControls(root, state);
                Require(!RequireTransform(root, "Graphics Page").gameObject.activeInHierarchy,
                    "Graphics must not overlap sound.");
                overlay.Close();
                overlay.ShowGraphics(LovePlusGameSettingsHost.Title, null);
                Require(!RequireTransform(root, "Sound Display Page").gameObject.activeInHierarchy &&
                    RequireTransform(root, "Resolution Up").gameObject.activeInHierarchy, "Graphics routing failed.");
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var graphicsShot = new Texture2D(720,1600,TextureFormat.RGB24,false);
                RenderTexture.active = target;
                graphicsShot.ReadPixels(new Rect(0,0,720,1600),0,0); graphicsShot.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"graphics.png"),graphicsShot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(graphicsShot);
                if (System.Environment.GetEnvironmentVariable("LOVEPLUS_LAB_TEST") == "1")
                {
                    ClickTest("Character Framing");
                    var height = RequireTransform(root, "Character Height").GetComponent<Slider>();
                    var distance = RequireTransform(root, "Camera Distance").GetComponent<Slider>();
                    Require(height.gameObject.activeInHierarchy && distance.gameObject.activeInHierarchy,
                        "Missing global framing controls.");
                    Canvas.ForceUpdateCanvases();
                    typeof(LovePlusGameSettingsOverlay).GetMethod("TickLab",
                        BindingFlags.Instance | BindingFlags.NonPublic).Invoke(overlay, null);
                    LabShot("framing-default");
                    var auto = RequireTransform(root, "Lab Interaction Camera").GetComponent<LovePlusTexturedButton>();
                    var gesture = RequireTransform(root, "Lab Gesture Camera").GetComponent<LovePlusTexturedButton>();
                    Require(auto.Selected && gesture.Selected, "Original camera defaults");
                    ClickTest("Lab Interaction Camera");
                    Require(!auto.Selected && gesture.Selected, "Interaction switch changed gesture");
                    ClickTest("Lab Gesture Camera");
                    Require(!auto.Selected && !gesture.Selected, "Gesture switch failed");
                    height.value = 12;
                    distance.value = 160;
                    LabShot("framing-adjusted");
                    overlay.Back();
                    Require(state.CharacterHeightPercent == 12 && state.CameraDistancePercent == 160,
                        "Back did not save framing.");
                    ClickTest("Character Framing");
                    Require(!auto.Selected && !gesture.Selected && height.value == 12 && distance.value == 160, "Preview lost settings.");
                    Require(overlay.HandlePreviewCameraGesture() && height.value == 12 && distance.value == 160,
                        "Disabled gesture changed the preview");
                    ClickTest("Lab Gesture Camera");
                    Require(overlay.HandlePreviewCameraGesture() && height.value == 0 && distance.value == 100 &&
                        !auto.Selected && gesture.Selected && state.CharacterHeightPercent == 0 &&
                        state.CameraDistancePercent == 100, "Gesture did not reset and save the preview");
                    overlay.Back();
                    ClickTest("Character Framing");
                    Require(!auto.Selected && gesture.Selected && height.value == 0 && distance.value == 100,
                        "Closing preview undid gesture or changed a switch");
                    ClickTest("Lab Reset Framing");
                    ClickTest("Lab Finish");
                    Require(state.OriginalCameraForInteraction && state.OriginalCameraOnThreeFingers &&
                        state.CharacterHeightPercent == 0 && state.CameraDistancePercent == 100,
                        "Framing reset failed.");
                    ClickTest("Developer Tools");
                    RequireTransform(root, "Graphics Lab").GetComponent<Button>().onClick.Invoke();
                    Require(RequireTransform(root, "Live Lab").gameObject.activeInHierarchy, "Lab shortcut failed.");
                    overlay.Back();
                    ClickTest("Tools Back");
                    Require(RequireTransform(root, "Graphics Page").gameObject.activeInHierarchy, "Lab did not return to graphics.");
                }
                Require(state.HairQuality == 0, "Hair quality must default to original (0).");
                foreach (int quality in new[] { 1, 2, 0 })
                {
                    RequireTransform(root, "Hair Quality").GetComponent<Button>().onClick.Invoke();
                    Require(state.HairQuality == quality, "Hair quality did not change.");
                }
                var backendBtn = RequireTransform(root, "Graphics Backend").GetComponent<LovePlusTexturedButton>();
                var originalBackendBtnText = backendBtn.Label.text;
                backendBtn.Label.text = "OpenGL ES 3  ›";
                foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var glesPanelShot = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                glesPanelShot.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); glesPanelShot.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "graphics-gles3-panel.png"), glesPanelShot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(glesPanelShot);

                backendBtn.GetComponent<Button>().onClick.Invoke();
                Require(overlay.IsGraphicsModalVisible &&
                    RequireTransform(root, "Graphics Backend Dialog").gameObject.activeInHierarchy,
                    "Graphics backend TelephonePlus selector did not open.");
                var backendTitle = RequireTransform(root, "Graphics Backend Dialog Title").GetComponent<Text>();
                var originalBackendTitleText = backendTitle.text;
                backendTitle.text = "图形接口 · 当前 OpenGL ES 3";
                foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var backendDialogShot = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                backendDialogShot.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); backendDialogShot.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "graphics-backend-dialog.png"), backendDialogShot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(backendDialogShot);
                backendBtn.Label.text = originalBackendBtnText;
                backendTitle.text = originalBackendTitleText;

                RequireTransform(root, "Graphics Backend Option 2").GetComponent<Button>().onClick.Invoke();
                Require(RequireTransform(root, "Graphics Backend Option 2").GetComponent<LovePlusOptionMenuItem>().Selected,
                    "Graphics backend CreateDataPlate option did not select.");
                RequireTransform(root, "Graphics Backend Save").GetComponent<Button>().onClick.Invoke();
                Require(RequireTransform(root, "Graphics Notice Dialog").gameObject.activeInHierarchy,
                    "Graphics backend shared LovePlusInformationDialog notice did not open.");
                foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var backendNoticeShot = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                backendNoticeShot.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); backendNoticeShot.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "graphics-backend-notice.png"), backendNoticeShot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(backendNoticeShot);
                RequireTransform(root, "Graphics Notice Dialog").GetComponent<LovePlusInformationDialog>().ConfirmButton.onClick.Invoke();
                Require(!overlay.IsGraphicsModalVisible, "Graphics notice dialog did not close on confirm.");
                var entryButton = RequireTransform(root, "Experimental Optimizations").GetComponent<Button>();
                entryButton.onClick.Invoke();
                var page = RequireTransform(root, "Experimental Optimization Page").gameObject;
                Require(page.activeInHierarchy, "Optimization panel did not open.");
                foreach (var flag in new[] { LovePlusGameSettingsState.Optimization.Character,
                    LovePlusGameSettingsState.Optimization.Background, LovePlusGameSettingsState.Optimization.NearestMip,
                    LovePlusGameSettingsState.Optimization.SkipSpecular })
                {
                    var toggle = RequireTransform(root, "Optimization " + flag).GetComponent<LovePlusTexturedButton>();
                    var beforeOptions = state.Optimizations;
                    toggle.onClick.Invoke();
                    Require(toggle.Selected && state.Optimizations == (beforeOptions | flag), "Toggle failed: " + flag);
                    toggle.onClick.Invoke();
                    Require(!toggle.Selected && state.Optimizations == beforeOptions, "Disable failed: " + flag);
                    toggle.onClick.Invoke();
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                Require(RequireTransform(root, "Optimization Title").GetComponent<Text>().cachedTextGenerator.vertexCount > 4,
                    "Optimization heading lost its glyphs.");
                var preview = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                preview.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); preview.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "experimental.png"), preview.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(preview);
                void LabShot(string name)
                {
                    var image = RequireTransform(root, "Live Portrait").GetComponent<RawImage>();
                    var cam = GameObject.Find("Live Preview Stage").GetComponent<Camera>();
                    Require(cam.targetTexture != null && image.texture == cam.targetTexture && GameObject.Find("Live Actor") != null,"No actor");
                    cam.Render();
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    var pic = new Texture2D(720,1600,TextureFormat.RGB24,false);
                    RenderTexture.active = target;
                    pic.ReadPixels(new Rect(0,0,720,1600),0,0); pic.Apply();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".png"),pic.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(pic);
                }
                void ClickTest(string key) => RequireTransform(root, key).GetComponent<Button>().onClick.Invoke();
                ClickTest("Close Optimizations");
                ClickTest("Developer Tools");
                ClickTest("Open Diagnostics");
                Require(RequireTransform(root, "Developer Diagnostics").gameObject.activeInHierarchy, "Test page hidden.");
                for (int id = 1; id <= 5; id++)
                {
                    ClickTest("Diagnostic " + id);
                    Require(Shader.GetGlobalFloat("_LovePlusDiagnostic") == id, "Wrong diagnostic.");
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var shot = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                shot.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0); shot.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "diagnostics.png"), shot.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(shot);
                ClickTest("Back Diagnostics");
                Require(RequireTransform(root,"Developer Page").gameObject.activeInHierarchy && Shader.GetGlobalFloat("_LovePlusDiagnostic") == 5, "Test lost on return.");
                if (System.Environment.GetEnvironmentVariable("LOVEPLUS_LAB_TEST") == "1")
                {
                    ClickTest("Graphics Lab");
                    foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                    void VerifyProbes(string girl)
                    {
                        ClickTest("Lab Test 0");
                        for (int dye=0; dye<5; dye++)
                        {
                            for (int quality=0; quality<3; quality++)
                            {
                                Require(Shader.GetGlobalFloat("_LovePlusHairQuality") == quality && state.HairQuality == 0,
                                    "Hair preview leaked into settings.");
                                LabShot(girl + "-d" + dye + "-q" + quality);
                                ClickTest("Lab Hair");
                            }
                            ClickTest("Lab Dye");
                        }
                        LabShot(girl + "-restored");
                        ClickTest("Lab Angle");
                        LabShot(girl + "-side0");
                        ClickTest("Lab Hair");
                        LabShot(girl + "-side1");
                        ClickTest("Lab Hair");
                        ClickTest("Lab Hair");
                        for (int id = 1; id <= 9; id++)
                        {
                            ClickTest("Lab Test " + id);
                            var status = RequireTransform(root, "Lab Status").GetComponent<Text>().text;
                            Debug.Log("LAB_MATCH " + girl + " " + status);
                            LabShot(girl + id);
                        }
                        ClickTest("Lab Test 0");
                    }
                    LabShot("lab");
                    VerifyProbes("rinko");
                    ClickTest("Lab Angle");
                    ClickTest("Lab Down");
                    ClickTest("Lab AA");
                    ClickTest("Lab Test 3");
                    ClickTest("Lab Option 0");
                    LabShot("angle");
                    ClickTest("Lab Girl 0");
                    ClickTest("Lab Zoom");
                    LabShot("manaka");
                    VerifyProbes("manaka");
                    ClickTest("Lab Girl 2");
                    LabShot("nene");
                    VerifyProbes("nene");
                    ClickTest("Lab Hair");
                    ClickTest("Lab Dye");
                    ClickTest("Lab Exit");
                    Require(Shader.GetGlobalFloat("_LovePlusHairQuality") == 0 && state.HairQuality == 0, "Hair override not restored.");
                    Require(Shader.GetGlobalFloat("_LovePlusDiagnostic")==5 && GameObject.Find("Live Preview Stage")==null, "Lab leak");
                }
                ClickTest("Open Diagnostics");
                ClickTest("Reset Diagnostics");
                Require(Shader.GetGlobalFloat("_LovePlusDiagnostic") == 0 &&
                    state.Optimizations == LovePlusGameSettingsState.Optimization.All, "Test reset changed settings.");
                ClickTest("Back Diagnostics");
                ClickTest("Tools Back");
                entryButton.onClick.Invoke();
                RequireTransform(root, "Reset Optimizations").GetComponent<Button>().onClick.Invoke();
                Require((int)state.Optimizations == 0 && state.TargetFps == 60 && state.ResolutionPercent == 100,
                    "Reset must only clear experiments.");
                RequireTransform(root, "Close Optimizations").GetComponent<Button>().onClick.Invoke();
                Require(entryButton.gameObject.activeInHierarchy && !page.activeSelf, "Failed to return to settings.");
                VerifyResolutionControls(root, state);
                state.BgmVolume = .25f;
                state.UseHighDefinitionCg = false;
                state.UseHighDefinitionBackgrounds = false;
                state.BlurSceneBackgrounds = true;
                state.ResolutionPercent = 60;
                state.WorldSamples = 4;
                state.Optimizations = LovePlusGameSettingsState.Optimization.All;
                ClickTest("Reset Graphics");
                Require(state.BgmVolume == .25f && !state.UseHighDefinitionCg && !state.UseHighDefinitionBackgrounds &&
                    state.BlurSceneBackgrounds && state.HairQuality == 0 && state.WorldSamples == 1 &&
                    state.ResolutionPercent == 100 && (int)state.Optimizations == 0, "Graphics reset failed.");
                if (overlay.IsGraphicsModalVisible)
                    RequireTransform(root, "Graphics Notice Dialog").GetComponent<LovePlusInformationDialog>().ConfirmButton.onClick.Invoke();
                state.UseHighDefinitionCg = true;
                state.UseHighDefinitionBackgrounds = true;
                state.BlurSceneBackgrounds = false;
                overlay.Close();
                overlay.Show(LovePlusGameSettingsHost.Myroom, null);
                overlay.ShowCategories();
                ClickTest("Room Graphics");
                Require(RequireTransform(root, "Graphics Page").gameObject.activeInHierarchy, "Room graphics missing.");
                overlay.Back();
                ClickTest("Room Sound");
                Require(RequireTransform(root, "Sound Display Page").gameObject.activeInHierarchy, "Room sound missing.");
                overlay.Back();
                overlay.Back();
                Require(!overlay.IsVisible, "Room category back failed.");
                overlay.Show(() => { });
                if (FindTransform(root, "Offline Content Setup") != null) failures.Add("Resource management remains in sound/display");
                var heading = RequireTransform(root, "Sound Display Title Bar");
                if (heading.parent.GetComponent<LovePlusSafeArea>() != null)
                    failures.Add("Sound/display title inherits the safe-area top gap");
                var row = LovePlusOptionMenuItem.Create(root.transform, LovePlusFonts.Current(LovePlusFontRole.Interface),
                    "Typography Option", "声音显示", Vector2.zero, () => { });
                if (row.Label.fontSize != 14) failures.Add("Option font has not been reduced to 14");
                var hitPosition = ((RectTransform)row.transform).anchoredPosition;
                var before = row.Label.rectTransform.position;
                var events = new GameObject("Typography Events", typeof(EventSystem));
                var pointer = new PointerEventData(events.GetComponent<EventSystem>()) { button = PointerEventData.InputButton.Left };
                row.OnPointerDown(pointer);
                var delta = row.Label.rectTransform.position - before;
                if (Vector2.Distance(delta, new Vector2(2, -2)) > .01f) failures.Add("Option press lacks diagonal visual displacement");
                if (((RectTransform)row.transform).anchoredPosition != hitPosition) failures.Add("Option press moved its hit area");
                row.OnPointerUp(pointer);
                if (Vector3.Distance(row.Label.rectTransform.position, before) > .01f) failures.Add("Option release did not restore visual position");
                row.OnPointerDown(pointer);
                row.interactable = false;
                if (Vector3.Distance(row.Label.rectTransform.position, before) > .01f) failures.Add("Disabling a pressed option left its face displaced");
                row.interactable = true;
                row.OnPointerDown(pointer);
                row.gameObject.SetActive(false); row.gameObject.SetActive(true);
                if (Vector3.Distance(row.Label.rectTransform.position, before) > .01f) failures.Add("Reopening an option retained its pressed displacement");
                UnityEngine.Object.DestroyImmediate(events);
                if (failures.Count > 0) throw new InvalidOperationException(string.Join("; ", failures));
                Debug.Log("LOVEPLUS_SETTINGS_TYPOGRAPHY_OK all catalog fonts, pinned title and diagonal menu press/release");
                EditorApplication.Exit(0);
            }
            catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
            finally
            {
                RenderTexture.active = oldTarget;
                UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject); UnityEngine.Object.DestroyImmediate(target);
                LovePlusFonts.Configure(previous);
            }
        }

        private static void VerifyResolutionControls(GameObject root, LovePlusGameSettingsState settings)
        {
            LovePlusTexturedButton Button(string id) =>
                RequireTransform(root, "Resolution " + id).GetComponent<LovePlusTexturedButton>();
            var aa = RequireTransform(root, "World AA").GetComponent<LovePlusTexturedButton>();
            aa.onClick.Invoke();
            for (int i = 0; i <= 20; ++i)
            {
                int percent = 50 + System.Math.Abs(10 - i) * 5;
                Require(settings.ResolutionPercent == percent && aa.Selected && settings.WorldSamples == 2 &&
                    Button("Down").interactable == (percent > 50) &&
                    Button("Up").interactable == (percent < 100), "Incorrect scale: " + percent);
                if (i < 20) Button(i < 10 ? "Down" : "Up").onClick.Invoke();
            }
            aa.onClick.Invoke();
            Require(settings.WorldSamples == 4 && aa.Selected && aa.Label.text.Contains("4×"), "4x AA failed.");
            aa.onClick.Invoke();
            Require(settings.WorldSamples == 1 && !aa.Selected, "AA toggle failed.");
        }

        private static void VerifyBackgroundBlurControls(GameObject root, LovePlusGameSettingsState settings)
        {
            var blurOn = RequireTransform(root, "Background Blur On").GetComponent<LovePlusTexturedButton>();
            var blurOff = RequireTransform(root, "Background Blur Off").GetComponent<LovePlusTexturedButton>();
            RectTransform Rect(string name) => (RectTransform)RequireTransform(root, name);
            var redrawn = Rect("Background Redrawn");
            var original = Rect("Background Original");
            var on = (RectTransform)blurOn.transform;
            var off = (RectTransform)blurOff.transform;
            Require(on.sizeDelta == redrawn.sizeDelta && off.sizeDelta == original.sizeDelta &&
                on.anchoredPosition - redrawn.anchoredPosition == off.anchoredPosition - original.anchoredPosition &&
                on.anchoredPosition.x == redrawn.anchoredPosition.x && on.anchoredPosition.y < redrawn.anchoredPosition.y,
                "Background blur must use the same two button columns as background quality.");
            var panel = Rect("Settings Panel");
            var help = Rect("Help View Label");
            var topGap = panel.rect.yMax - help.anchoredPosition.y - help.rect.yMax;
            Require(topGap >= 6f && topGap <= 16f && on.anchoredPosition.y + on.rect.yMin >= panel.rect.yMin + 10f,
                "Help and blur controls must fit inside the panel with padding at each edge.");
            Require(!settings.BlurSceneBackgrounds && blurOff.Selected && !blurOn.Selected,
                "Background blur must default to off.");
            blurOn.onClick.Invoke();
            Require(settings.BlurSceneBackgrounds && blurOn.Selected && !blurOff.Selected,
                "The background blur control did not enable its setting.");
            var preferences = new Dictionary<string, int>();
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var store = typeof(LovePlusGameSettingsStore);
            store.GetMethods(flags).Single(method => method.Name == "Save").Invoke(null, new object[]
            {
                settings, (Action<string, int>)((key, value) => preferences[key] = value),
                (Action<string, float>)((_, __) => { }), (Action<string>)(_ => { }), (Action)(() => { }), null
            });
            var restored = (LovePlusGameSettingsState)store.GetMethods(flags).Single(method => method.Name == "Load")
                .Invoke(null, new object[]
                {
                    (Func<string, int, int>)((key, fallback) => preferences.TryGetValue(key, out var value) ? value : fallback),
                    (Func<string, float, float>)((_, fallback) => fallback), (Func<string, bool>)preferences.ContainsKey, null
                });
            Require(restored.BlurSceneBackgrounds, "The background blur setting did not survive reloading.");
            blurOff.onClick.Invoke();
            Require(!settings.BlurSceneBackgrounds && blurOff.Selected && !blurOn.Selected,
                "The background blur control did not disable its setting.");
            Debug.Log("LOVEPLUS_BACKGROUND_BLUR_SETTINGS_OK");
        }

        [MenuItem("LovePlus/Verify Game Settings Overlay")]
        public static void RunFromMenu()
        {
            RunAll();
            EditorUtility.DisplayDialog(
                "LovePlus",
                "Game settings overlay passed.",
                "OK");
        }

        public static void RunFromCommandLine()
        {
            try
            {
                RunAll();
                Debug.Log("LOVEPLUS_GAME_SETTINGS_OVERLAY_OK");
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        public static void RunAboutAndDebugModeFromCommandLine()
        {
            GameObject canvasObject = null;
            GameObject cameraObject = null;
            GameObject host = null;
            RenderTexture target = null;
            var oldTarget = RenderTexture.active;
            try
            {
                canvasObject = new GameObject("About Settings Test Canvas", typeof(RectTransform), typeof(Canvas));
                host = new GameObject("About Settings Test Host");
                var state = new LovePlusGameSettingsState();
                var overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                var font = LovePlus.Content.LovePlusResources.Load<Font>(
                    "LovePlusDemo/Fonts/NotoSansCJKjp-Regular") ??
                    LovePlusFonts.Current(LovePlusFontRole.Interface) ??
                    Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                overlay.Initialize(canvasObject.transform, font, state, _ => { });
                VerifyAboutPageAndBugReport(canvasObject, overlay, state);
                VerifyBootstrapDebugModeGating();

                var outputDir = Environment.GetEnvironmentVariable("LOVEPLUS_ABOUT_UI_OUTPUT");
                if (!string.IsNullOrWhiteSpace(outputDir) && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    System.IO.Directory.CreateDirectory(outputDir);
                    UnityEngine.Object.DestroyImmediate(host);
                    UnityEngine.Object.DestroyImmediate(canvasObject);
                    canvasObject = new GameObject("About Preview Canvas", typeof(RectTransform), typeof(Canvas));
                    host = new GameObject("About Preview Host");
                    cameraObject = new GameObject("About Preview Camera", typeof(Camera));
                    target = new RenderTexture(720, 1600, 24);
                    var camera = cameraObject.GetComponent<Camera>();
                    camera.transform.position = new Vector3(0, 0, -10);
                    camera.orthographic = true;
                    camera.orthographicSize = 1600f / 6f;
                    camera.cullingMask = 1 << 30;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = new Color32(236, 245, 245, 255);
                    camera.targetTexture = target;

                    var canvas = canvasObject.GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.WorldSpace;
                    canvas.worldCamera = camera;
                    canvas.scaleFactor = 3f;
                    ((RectTransform)canvasObject.transform).sizeDelta = new Vector2(240f, 1600f / 3f);

                    overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                    overlay.Initialize(canvasObject.transform, font, new LovePlusGameSettingsState(), _ => { });
                    Canvas.ForceUpdateCanvases();

                    void SaveFrame(string filename)
                    {
                        foreach (var node in canvasObject.GetComponentsInChildren<Transform>(true))
                            node.gameObject.layer = 30;
                        Canvas.ForceUpdateCanvases();
                        camera.Render();
                        var tex = new Texture2D(720, 1600, TextureFormat.RGB24, false);
                        RenderTexture.active = target;
                        tex.ReadPixels(new Rect(0, 0, 720, 1600), 0, 0);
                        tex.Apply();
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(outputDir, filename), tex.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(tex);
                    }

                    overlay.ShowAbout(LovePlusGameSettingsHost.Myroom, null);
                    SaveFrame("about-page.png");
                    RequireTransform(canvasObject, "About Credits Item").GetComponent<Button>().onClick.Invoke();
                    SaveFrame("about-credits-dialog.png");
                    RequireTransform(canvasObject, "About Credits Close").GetComponent<Button>().onClick.Invoke();

                    overlay.ContributorsMarkdownProvider = () =>
                        "## 项目与代码贡献\n" +
                        "- yseternal、calm-prussian、RaVincentHuang、haruka-dev、rinko-chan、manaka-ai、nene-姉、akira-3ds、kobayashi\n" +
                        "## 测试反馈与社区致谢\n" +
                        "- konasukisuki、YuriYuriLove、towano-city、skip-mode、milk-tea、sakura-09、azahar-user、trollstore-14、loveplus-fan、moonlight、starry-sky、pixel-cat\n" +
                        "## AI 协作与工程辅助\n" +
                        "- codex、gemini、claude\n";
                    RequireTransform(canvasObject, "About Credits Item").GetComponent<Button>().onClick.Invoke();
                    SaveFrame("about-credits-dialog-many.png");
                    RequireTransform(canvasObject, "About Credits Close").GetComponent<Button>().onClick.Invoke();
                    overlay.ContributorsMarkdownProvider = null;

                    RequireTransform(canvasObject, "About Known Issues Item").GetComponent<Button>().onClick.Invoke();
                    SaveFrame("about-known-issues-dialog.png");
                    RequireTransform(canvasObject, "About Known Issues Close").GetComponent<Button>().onClick.Invoke();
                    // Simulate OFF -> ON transition to capture the Debug Mode enabled notice dialog
                    overlay.DefaultDebugEnvironmentProvider = () => false;
                    overlay.Settings.DebugModeOverride = null;
                    overlay.RefreshAboutControls();
                    RequireTransform(canvasObject, "About Debug Mode Item").GetComponent<Button>().onClick.Invoke();
                    SaveFrame("about-debug-notice-dialog.png");
                    RequireTransform(canvasObject, "About Debug Notice Confirm").GetComponent<Button>().onClick.Invoke();
                    overlay.ShowDebugMenu(LovePlusGameSettingsHost.Myroom, null, null, null, null, null);
                    SaveFrame("debug-menu-fps-toggle.png");
                    overlay.HideImmediately();
                }

                Debug.Log("LOVEPLUS_ABOUT_AND_DEBUG_MODE_GATING_OK");
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
            finally
            {
                RenderTexture.active = oldTarget;
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                if (canvasObject != null) UnityEngine.Object.DestroyImmediate(canvasObject);
                if (cameraObject != null) UnityEngine.Object.DestroyImmediate(cameraObject);
                if (target != null) UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // Real sliders and Bootstrap application without Awake, saves or
        // PlayerPrefs. Store serialization uses its existing delegates.
        public static void RunAudioBindingsFromCommandLine()
        {
            try
            {
                VerifyAudioBindings();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        private static void VerifyAudioBindings()
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var previousFonts = new LovePlusGameSettingsState
            {
                InterfaceFontId = LovePlusFonts.SelectedId(LovePlusFontRole.Interface),
                StoryFontId = LovePlusFonts.SelectedId(LovePlusFontRole.Story)
            };
            var previousHd = LovePlusHighDefinitionUi.Enabled;
            var canvas = new GameObject("Settings audio canvas", typeof(Canvas));
            var owner = new GameObject("Dormant settings Bootstrap"); owner.SetActive(false);
            var audio = new GameObject("Settings output owner");
            var overlayHost = new GameObject("Settings audio controls");
            try
            {
                var demo = owner.AddComponent<LovePlusDemoBootstrap>();
                var template = audio.AddComponent<AudioSource>(); template.playOnAwake = false;
                var sink = audio.AddComponent<UnityScenarioAudioSink>();
                sink.Initialize(new LovePlusAudioDocument(), template);
                var settings = new LovePlusGameSettingsState();
                typeof(LovePlusDemoBootstrap).GetField("gameSettings", flags).SetValue(demo, settings);
                typeof(LovePlusDemoBootstrap).GetField("audioPresentation", flags).SetValue(demo, sink);
                typeof(LovePlusDemoBootstrap).GetField("dialogueAudioSource", flags).SetValue(demo, template);
                var apply = typeof(LovePlusDemoBootstrap).GetMethod("ApplyGameSettings", flags);
                var changes = 0;
                var overlay = overlayHost.AddComponent<LovePlusGameSettingsOverlay>();
                overlay.Initialize(canvas.transform,
                    LovePlus.Content.LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular"),
                    settings, _ => { changes++; apply.Invoke(demo, null); });
                overlay.Show(LovePlusGameSettingsHost.Myroom, () => { });
                var cameraObject = new GameObject("Settings picture camera", typeof(Camera));
                cameraObject.transform.SetParent(audio.transform, false);
                var camera = cameraObject.GetComponent<Camera>();
                camera.orthographic = true;
                var background = audio.AddComponent<LovePlusBackgroundPresentationController>();
                background.Initialize(camera, LovePlusBackgroundDocument.FromJson(
                    LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusDemo/Runtime/unity_backgrounds_v1").text));
                background.SetBackground(10027u, 0u);
                typeof(LovePlusDemoBootstrap).GetField("backgroundPresentation", flags).SetValue(demo, background);
                foreach (var name in new[] { "Background Original", "Background Redrawn" })
                {
                    RequireTransform(canvas, name).GetComponent<Button>().onClick.Invoke();
                    Require(background.IsUsingHighDefinitionAsset == settings.UseHighDefinitionBackgrounds,
                        "Quality radio did not reach the actual background image: " + name);
                }
                Debug.Log("LOVEPLUS_GAME_SETTINGS_PICTURE_BINDINGS_OK: actual background 10027 through radio callbacks");
                foreach (var value in new[] { 0f, 64f / 127f, 1f })
                {
                    RequireTransform(canvas, "BGM Slider").GetComponent<Slider>().value = value;
                    RequireTransform(canvas, "Sound Effect Slider").GetComponent<Slider>().value = value / 2;
                    RequireTransform(canvas, "Voice Slider").GetComponent<Slider>().value = 1 - value;
                    Check();
                    sink.SetModeMuted(ScenarioAudioBus.SoundEffect, true);
                    sink.SetModeMuted(ScenarioAudioBus.Environment, true);
                    Check();
                    Require(!sink.IsModeMuted(ScenarioAudioBus.BackgroundMusic), "L+ mask muted BGM.");
                    sink.SetModeMuted(ScenarioAudioBus.SoundEffect, false);
                    sink.SetModeMuted(ScenarioAudioBus.Environment, false);
                    Check();
                }
                Require(changes >= 8, "Audio sliders bypassed their actual change callbacks.");
                var ints = new Dictionary<string, int>(); var floats = new Dictionary<string, float>();
                var strings = new Dictionary<string, string>(); var commits = 0;
                var storeFlags = BindingFlags.Static | BindingFlags.NonPublic;
                typeof(LovePlusGameSettingsStore).GetMethods(storeFlags).Single(m => m.Name == "Save").Invoke(null,
                    new object[] { settings, (Action<string, int>)((key, value) => ints[key] = value),
                        (Action<string, float>)((key, value) => floats[key] = value),
                        (Action<string>)(key => { ints.Remove(key); floats.Remove(key); strings.Remove(key); }),
                        (Action)(() => commits++), (Action<string, string>)((key, value) => strings[key] = value) });
                var restored = (LovePlusGameSettingsState)typeof(LovePlusGameSettingsStore).GetMethods(storeFlags)
                    .Single(m => m.Name == "Load").Invoke(null, new object[] {
                        (Func<string, int, int>)((key, fallback) => ints.TryGetValue(key, out var value) ? value : fallback),
                        (Func<string, float, float>)((key, fallback) => floats.TryGetValue(key, out var value) ? value : fallback),
                        (Func<string, bool>)(key => ints.ContainsKey(key) || floats.ContainsKey(key) || strings.ContainsKey(key)),
                        (Func<string, string, string>)((key, fallback) => strings.TryGetValue(key, out var value) ? value : fallback) });
                Require(commits == 1 && restored.BgmVolume == settings.BgmVolume &&
                    restored.SoundEffectVolume == settings.SoundEffectVolume && restored.VoiceVolume == settings.VoiceVolume,
                    "The real settings store lost audio values.");
                sink.Initialize(new LovePlusAudioDocument(), template);
                typeof(LovePlusDemoBootstrap).GetField("gameSettings", flags).SetValue(demo, restored);
                apply.Invoke(demo, null); Check();
                Require(sink.BackgroundMusic.DuckEnabled && sink.BackgroundMusic.DuckPercent == 75 &&
                    UnityScenarioVoicePlayback.Find(template).Queue.StopEnabled,
                    "Rebuilt audio work lost its natural duck/voice-stop defaults.");
                Debug.Log("LOVEPLUS_GAME_SETTINGS_AUDIO_BINDINGS_OK sliders=" + changes +
                    " actual Bootstrap, three volumes, independent L+ mask, memory store roundtrip and rebuild");

                void Check()
                {
                    Require(Mathf.Approximately(sink.UserVolume(ScenarioAudioBus.BackgroundMusic), settings.BgmVolume) &&
                        Mathf.Approximately(sink.UserVolume(ScenarioAudioBus.SoundEffect), settings.SoundEffectVolume) &&
                        Mathf.Approximately(sink.UserVolume(ScenarioAudioBus.Environment), settings.SoundEffectVolume) &&
                        Mathf.Approximately(template.volume, settings.VoiceVolume), "Settings UI did not reach actual audio owners.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlayHost); UnityEngine.Object.DestroyImmediate(canvas);
                UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(audio);
                LovePlusFonts.Configure(previousFonts); LovePlusHighDefinitionUi.SetEnabled(previousHd);
            }
        }

        // Batch graphics only: no Play mode, device, save or PlayerPrefs access.
        public static void RunVisualFromCommandLine()
        {
            var previousHd = LovePlusHighDefinitionUi.Enabled;
            var previousTarget = RenderTexture.active;
            var output = System.IO.Path.GetFullPath("Builds/Validation/hd-picture-settings");
            System.IO.Directory.CreateDirectory(output);
            var captures = 0;
            try
            {
                foreach (var height in new[] { 1280, 1600 })
                foreach (var context in new[] { LovePlusGameSettingsHost.Title, LovePlusGameSettingsHost.Myroom })
                {
                    var root = new GameObject("HD Settings Visual", typeof(RectTransform), typeof(Canvas));
                    var cameraHost = new GameObject("HD Settings Camera", typeof(Camera));
                    var host = new GameObject("HD Settings Host");
                    var target = new RenderTexture(720, height, 24);
                    var capture = new Texture2D(720, height, TextureFormat.RGB24, false);
                    try
                    {
                        var camera = cameraHost.GetComponent<Camera>();
                        camera.transform.position = new Vector3(0, 0, -10);
                        camera.orthographic = true;
                        camera.orthographicSize = height / 6f;
                        camera.clearFlags = CameraClearFlags.SolidColor;
                        camera.backgroundColor = new Color(.8f, .85f, .9f);
                        camera.cullingMask = 1 << 30;
                        camera.targetTexture = target;
                        var canvas = root.GetComponent<Canvas>();
                        canvas.renderMode = RenderMode.WorldSpace;
                        canvas.worldCamera = camera;
                        // Match dynamic font rasterization to the camera's three output pixels per UI unit.
                        canvas.scaleFactor = 3;
                        ((RectTransform)root.transform).sizeDelta = new Vector2(240, height / 3f);
                        var state = new LovePlusGameSettingsState { UseHighDefinitionCg = false };
                        LovePlusHighDefinitionUi.SetEnabled(true);
                        var overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                        overlay.Initialize(root.transform,
                            LovePlus.Content.LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular"),
                            state, _ => { });
                        overlay.Show(context, () => { });
                        Capture("mixed");
                        RequireTransform(root, "CG Redrawn").GetComponent<Button>().onClick.Invoke();
                        Require(state.UseHighDefinitionBackgrounds && state.UseHighDefinitionCg, "CG quality did not change independently");
                        Capture("on");
                        RequireTransform(root, "Background Original").GetComponent<Button>().onClick.Invoke();
                        RequireTransform(root, "CG Original").GetComponent<Button>().onClick.Invoke();
                        Require(!state.UseHighDefinitionBackgrounds && !state.UseHighDefinitionCg && LovePlusHighDefinitionUi.Enabled,
                            "Picture quality choices disabled HD UI");
                        Capture("off");
                        OpenComponentPreview(root, overlay, context == LovePlusGameSettingsHost.Myroom);
                        LovePlusHighDefinitionUi.SetEnabled(false);
                        Capture("component-preview-standard");
                        LovePlusHighDefinitionUi.SetEnabled(true);
                        Capture("component-preview-hd");
                        RequireTransform(root, "Title Bar Preview Tab").GetComponent<Button>().onClick.Invoke();
                        var titleBar = RequireTransform(root, "Text Title Bar").GetComponent<LovePlusTitleBar>();
                        var galleryTitle = RequireTransform(root, "Gallery Title Bar").GetComponent<LovePlusTitleBar>();
                        Require(titleBar.Label != null && galleryTitle.Label.text == "图集" &&
                            !titleBar.Label.raycastTarget && !galleryTitle.Label.raycastTarget &&
                            galleryTitle.Label.fontSize == 12 && ((Color32)galleryTitle.Label.color).Equals(new Color32(50, 52, 52, 255)),
                            "gallery and custom headings share the 12-point dark gray live text without intercepting input");
                        LovePlusHighDefinitionUi.SetEnabled(false);
                        Capture("component-preview-title-bar-native");
                        Require(galleryTitle.Plate.mainTexture.width == 252, "native plate remains available");
                        LovePlusHighDefinitionUi.SetEnabled(true);
                        Capture("component-preview-title-bar-hd");
                        Require(galleryTitle.Plate.mainTexture.width == 2016 && galleryTitle.Plate.mainTexture.height == 312,
                            "shared title bars resolve the full 8x plate without changing original layout");
                        Require(galleryTitle.Plate.mainTexture == LovePlus.Content.LovePlusResources.Load<Texture2D>(
                            LovePlusTitleBar.HighDefinitionPlateResource), "title bars resolve the approved plate identity");
                        RequireTransform(root, "Title Bar Change Text").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-title-bar-long");
                        Require(titleBar.Label.cachedTextGenerator.characterCountVisible == titleBar.Label.text.Length,
                            "long live titles fit inside the public title bar");
                        RequireTransform(root, "Title Bar Change Text").GetComponent<Button>().onClick.Invoke();
                        RequireTransform(root, "Textured Button Preview Tab").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-textured");
                        RequireTransform(root, "Arced Button Preview Tab").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-arced");
                        RequireTransform(root, "Option Menu Preview Tab").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-option-menu");
                        RequireTransform(root, "Show Patterned Option Samples").GetComponent<Button>().onClick.Invoke();
                        RequireTransform(root, "Show Mail Menu Samples").GetComponent<Button>().onClick.Invoke();
                        var draft = RequireTransform(root, "Option Menu Mail Drafts").GetComponent<Button>();
                        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                        draft.OnPointerDown(pointer);
                        Capture("component-preview-mail-menu-pressed");
                        draft.OnPointerUp(pointer);
                        Capture("component-preview-mail-menu");
                        RequireTransform(root, "Show Data Plate Menu Samples").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-data-plate");
                        var plates = RequireTransform(root, "Data Plate Menu Samples")
                            .GetComponentsInChildren<LovePlusOptionMenuItem>();
                        var plate = RequireTransform(root, "Data Plate Settings").GetComponent<LovePlusOptionMenuItem>();
                        plate.OnPointerDown(pointer);
                        foreach (var item in plates) item.Label.text = "个人资料";
                        Capture("component-preview-data-plate-text-states");
                        foreach (var item in plates) item.Label.enabled = false;
                        Capture("component-preview-data-plate-frames");
                        plate.OnPointerUp(pointer);
                        RequireTransform(root, "Show Classic Menu Samples").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-classic-menu");
                        var multiWindow = RequireTransform(root, "Classic Menu MultiWindow").GetComponent<LovePlusOptionMenuItem>();
                        var shadowButton = RequireTransform(root, "Classic Menu ShadowButton").GetComponent<LovePlusOptionMenuItem>();
                        multiWindow.OnPointerClick(pointer);
                        shadowButton.OnPointerDown(pointer);
                        foreach (var name in new[] { "Classic Menu PlainButton", "Classic Menu Window" })
                            RequireTransform(root, name).GetComponent<LovePlusOptionMenuItem>().Selected = true;
                        Capture("component-preview-classic-menu-active");
                        shadowButton.OnPointerUp(pointer);
                        RequireTransform(root, "Show Icon Menu Samples").GetComponent<Button>().onClick.Invoke();
                        var chat = RequireTransform(root, "Icon Menu Chat").GetComponent<LovePlusIconMenuItem>();
                        var animatedIcon = RequireTransform(root, "Icon Menu Animated").GetComponent<LovePlusIconMenuItem>();
                        LovePlusHighDefinitionUi.SetEnabled(false);
                        Capture("component-preview-icon-menu");
                        chat.OnPointerDown(pointer);
                        AdvanceIconPreview(animatedIcon);
                        Capture("component-preview-icon-menu-pressed");
                        chat.OnPointerUp(pointer);
                        RequireTransform(root, "Show Telephone Menu Samples").GetComponent<Button>().onClick.Invoke();
                        var telephone = RequireTransform(root, "Telephone Menu Calls").GetComponent<LovePlusIconMenuItem>();
                        Capture("component-preview-telephone-menu");
                        telephone.OnPointerDown(pointer);
                        Capture("component-preview-telephone-menu-pressed");
                        telephone.OnPointerUp(pointer);
                        RequireTransform(root, "Show Compact Icon Menu Samples").GetComponent<Button>().onClick.Invoke();
                        var compactIcon = RequireTransform(root, "Compact Menu Special").GetComponent<LovePlusIconMenuItem>();
                        Capture("component-preview-compact-menu");
                        compactIcon.OnPointerDown(pointer);
                        Capture("component-preview-compact-menu-pressed");
                        compactIcon.OnPointerUp(pointer);
                        RequireTransform(root, "Window Preview Tab").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-windows");
                        var motifToggle = RequireTransform(root, "Window Motif Toggle").GetComponent<Button>();
                        motifToggle.onClick.Invoke();
                        Require(RequireTransform(root, "Window Motif Samples").gameObject.activeInHierarchy,
                            "The window preview must show the patterned styles at both sizes.");
                        Capture("component-preview-window-motifs");
                        var motifSamples = RequireTransform(root, "Window Motif Samples");
                        motifSamples.gameObject.SetActive(false);
                        var mailDetail = LovePlusWindowFrame.Create(motifSamples.parent, "Mail Edge Detail",
                            LovePlusWindowStyle.MailPopup, Vector2.zero);
                        Capture("component-preview-mail-popup-edges");
                        UnityEngine.Object.DestroyImmediate(mailDetail.gameObject);
                        motifSamples.gameObject.SetActive(true);
                        motifToggle.onClick.Invoke();
                        var informationToggle = RequireTransform(root, "Information Dialog Toggle").GetComponent<Button>();
                        informationToggle.onClick.Invoke();
                        Capture("component-preview-information-confirm");
                        RequireTransform(root, "Information Confirm").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-information-loading");
                        RequireTransform(root, "Information Sample Multiline").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-information-multiline");
                        if (context == LovePlusGameSettingsHost.Title && height == 1280)
                        {
                            var information = RequireTransform(root, "Information Preview")
                                .GetComponent<LovePlusInformationDialog>();
                            var heading = RequireTransform(root, "Information Title").GetComponent<Text>();
                            heading.enabled = false;
                            information.ShowMessage(string.Empty);
                            Capture("component-preview-information-frame");
                            heading.enabled = true;
                            RequireTransform(root, "Information Sample Confirm").GetComponent<Button>().onClick.Invoke();
                        }
                        informationToggle.onClick.Invoke();
                        RequireTransform(root, "Window Background Toggle").GetComponent<Button>().onClick.Invoke();
                        var nextWindow = RequireTransform(root, "Next Room Window").GetComponent<Button>();
                        foreach (LovePlusWindowStyle style in Enum.GetValues(typeof(LovePlusWindowStyle)))
                        {
                            var window = RequireTransform(root, "Room Window " + style);
                            Require(window.gameObject.activeInHierarchy,
                                "The window preview must show each style over the room.");
                            Capture("component-preview-window-room-" + style);
                            if (style is LovePlusWindowStyle.TelephoneDialog or LovePlusWindowStyle.TelephoneGlass)
                            {
                                var scroll = window.GetComponentInChildren<ScrollRect>();
                                scroll.OnScroll(new PointerEventData(EventSystem.current)
                                    { scrollDelta = new Vector2(0, -3) });
                                Capture("component-preview-window-room-" + style + "-scrolling");
                            }
                            nextWindow.onClick.Invoke();
                        }
                        var roomScroll = RequireTransform(root, "Room Window InventoryPattern")
                            .GetComponentInChildren<ScrollRect>();
                        Canvas.ForceUpdateCanvases();
                        roomScroll.OnScroll(new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -3) });
                        Require(RequireTransform(roomScroll.transform.parent.gameObject, "Window Scrollbar")
                            .GetComponent<CanvasGroup>().alpha == 1,
                            "The moving scrollbar must be visible in the scrolling capture.");
                        Capture("component-preview-window-room-scrolling");
                        RequireTransform(root, "Toggle Room Window Width").GetComponent<Button>().onClick.Invoke();
                        RequireTransform(root, "Toggle Room Window Height").GetComponent<Button>().onClick.Invoke();
                        Capture("component-preview-window-room-resized");

                        if (context == LovePlusGameSettingsHost.Title && height == 1280)
                        {
                            RequireTransform(root, "Loading Preview Tab").GetComponent<Button>().onClick.Invoke();
                            var spinners = RequireTransform(root, "Loading Samples")
                                .GetComponentsInChildren<LovePlusLoadingSpinner>();
                            var sample = typeof(LovePlusLoadingSpinner).GetMethod("ApplyElapsedTime",
                                BindingFlags.Instance | BindingFlags.NonPublic);
                            for (var frame = 0; frame < 48; frame++)
                            {
                                foreach (var spinner in spinners) sample.Invoke(spinner, new object[] { frame / 20.0 });
                                Capture($"component-preview-loading-{frame:00}");
                            }
                        }

                        void Capture(string variant)
                        {
                            foreach (var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
                            Canvas.ForceUpdateCanvases();
                            camera.Render();
                            RenderTexture.active = target;
                            capture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                            capture.Apply();
                            if (variant == "component-preview-textured")
                            {
                                var borderY = height / 2 - 378;
                                var cyan = new Color32(119, 255, 255, 255);
                                Require(((Color32)capture.GetPixel(195, borderY)).Equals(cyan) &&
                                        ((Color32)capture.GetPixel(525, borderY)).Equals(cyan),
                                    "Both selected borders must render with the original cyan.");
                            }
                            if (variant == "component-preview-arced")
                            {
                                var topY = height / 2 - 43;
                                var normalTopY = height / 2 + 158;
                                var gray = new Color32(222, 222, 222, 255);
                                Require(((Color32)capture.GetPixel(192, normalTopY)).Equals(gray) &&
                                        ((Color32)capture.GetPixel(528, normalTopY)).Equals(gray),
                                    "Both unselected arced buttons must render the lighter gray border.");
                                var background = new Color32(231, 246, 245, 255);
                                Require(((Color32)capture.GetPixel(78, topY)).Equals(background) &&
                                        ((Color32)capture.GetPixel(642, topY)).Equals(background) &&
                                        ((Color32)capture.GetPixel(129, topY + 3)).Equals(background) &&
                                        ((Color32)capture.GetPixel(590, topY + 3)).Equals(background) &&
                                        ((Color32)capture.GetPixel(192, topY)).Equals(new Color32(114, 255, 255, 255)) &&
                                        ((Color32)capture.GetPixel(528, topY)).Equals(new Color32(117, 253, 253, 255)),
                                    "The selected arced buttons must show mirrored cutouts, rounded top joins and source border colors.");
                            }
                            if (variant == "component-preview-option-menu")
                            {
                                var center = height / 2;
                                var gray = (Color32)capture.GetPixel(360, center + 272);
                                var cyan = (Color32)capture.GetPixel(360, center + 128);
                                var shadow = (Color32)capture.GetPixel(360, center + 160);
                                var selectedShadow = (Color32)capture.GetPixel(360, center + 16);
                                Require(gray.r == 208 && gray.g == 208 && gray.b == 208 &&
                                        cyan.r < 125 && cyan.g == 255 && cyan.b == 255 &&
                                        shadow.r < 210 && shadow.Equals(selectedShadow),
                                    "The option menu must preserve the source frames and shadow in both states.");
                            }
                            if (variant == "component-preview-mail-menu")
                            {
                                var center = height / 2;
                                var background = capture.GetPixel(50, center + 210);
                                var face = capture.GetPixel(600, center + 210);
                                var right = capture.GetPixel(649, center + 210);
                                var bottom = capture.GetPixel(550, center + 168);
                                Require(face.r > .98f && right.r < background.r && bottom.r < background.r,
                                    "The mail menu must preserve a white face and render separate right and bottom shadows.");
                            }
                            if (variant == "component-preview-mail-menu-pressed" || variant == "component-preview-mail-menu")
                            {
                                var center = height / 2;
                                var cyan = new Color32(119, 255, 255, 255);
                                var expectedBorder = variant == "component-preview-mail-menu-pressed"
                                    ? cyan : new Color32(255, 255, 255, 255);
                                Require(((Color32)capture.GetPixel(550, center - 18)).Equals(expectedBorder) &&
                                        ((Color32)capture.GetPixel(550, center - 93)).Equals(expectedBorder) &&
                                        ((Color32)capture.GetPixel(95, center - 60)).Equals(expectedBorder) &&
                                        ((Color32)capture.GetPixel(613, center - 60)).Equals(expectedBorder),
                                    "The cyan mail border must surround the unselected row while the pointer is down.");
                                Require(((Color32)capture.GetPixel(550, center + 117)).Equals(cyan) &&
                                        ((Color32)capture.GetPixel(620, center + 75)).Equals(new Color32(255, 255, 255, 255)) &&
                                        ((Color32)capture.GetPixel(550, center - 60)).Equals(new Color32(255, 255, 255, 255)),
                                    "Selected and pressed mail rows must keep the white face and highlight only the border.");
                            }
                            if (variant == "component-preview-data-plate" || variant == "component-preview-data-plate-frames" ||
                                variant == "component-preview-data-plate-text-states")
                            {
                                var center = height / 2;
                                var gray = new Color32(208, 208, 208, 255);
                                var cyan = new Color32(113, 255, 255, 255);
                                var pressed = variant != "component-preview-data-plate";
                                Require(((Color32)capture.GetPixel(70, center + 210)).Equals(gray) &&
                                        ((Color32)capture.GetPixel(70, center + 42)).Equals(cyan) &&
                                        ((Color32)capture.GetPixel(70, center - 126)).Equals(pressed ? cyan : gray) &&
                                        ((Color32)capture.GetPixel(550, center + 42)).Equals(new Color32(255, 255, 255, 255)) &&
                                        ((Color32)capture.GetPixel(646, center + 42)).Equals(new Color32(157, 242, 242, 255)),
                                    "Data plate colors and right highlight must match the original in each state.");
                            }
                            if (variant == "component-preview-classic-menu" || variant == "component-preview-classic-menu-active")
                            {
                                var center = height / 2;
                                var cyan = new Color32(113, 255, 255, 255);
                                var white = new Color32(255, 255, 255, 255);
                                var active = variant == "component-preview-classic-menu-active";
                                Require(((Color32)capture.GetPixel(550, center + 290)).Equals(cyan) == active &&
                                        ((Color32)capture.GetPixel(500, center + 64)).Equals(active ? cyan : white) &&
                                        ((Color32)capture.GetPixel(480, center - 75)).Equals(white) &&
                                        ((Color32)capture.GetPixel(530, center - 251)).Equals(new Color32(118, 118, 118, 255)),
                                    "Only the two interactive classic frames should render cyan when clicked or pressed.");
                            }
                            if (variant == "component-preview-icon-menu" || variant == "component-preview-icon-menu-pressed")
                            {
                                var pressed = variant == "component-preview-icon-menu-pressed";
                                var ring = pressed ? new Color32(114, 255, 255, 255) : new Color32(187, 187, 187, 255);
                                Require(((Color32)capture.GetPixel(pressed ? 71 : 65, height / 2 + (pressed ? 170 : 176))).Equals(ring),
                                    "The icon menu must show the source ring colors at their respective rest and press positions.");
                            }
                            if (variant == "component-preview-telephone-menu" || variant == "component-preview-telephone-menu-pressed")
                            {
                                var offset = variant.EndsWith("-pressed", StringComparison.Ordinal) ? -6 : 0;
                                var xOffset = offset == 0 ? 0 : 6;
                                var border = offset == 0 ? new Color32(221, 221, 221, 255) : new Color32(119, 255, 255, 255);
                                Require(((Color32)capture.GetPixel(450+xOffset, height / 2 + 235 + offset)).Equals(border) &&
                                        ((Color32)capture.GetPixel(62+xOffset, height / 2 + 180 + offset)).Equals(border),
                                    "The telephone bar and icon ring must change color and move down/right together.");
                            }
                            if (variant == "component-preview-compact-menu" || variant == "component-preview-compact-menu-pressed")
                            {
                                var pressed = variant.EndsWith("-pressed", StringComparison.Ordinal);
                                var ring = pressed ? new Color32(114, 255, 255, 255) : new Color32(187, 187, 187, 255);
                                Require(((Color32)capture.GetPixel(252, height / 2 + (pressed ? 228 : 231))).Equals(ring) &&
                                        ((Color32)capture.GetPixel(319, height / 2 + (pressed ? 213 : 216))).Equals((Color32)Color.white),
                                    "The compact menu must highlight its ring and preserve a solid white face.");
                            }
                            if (variant == "component-preview-windows")
                            {
                                var center = height / 2;
                                var backdrop = new Color32(61, 89, 94, 255);
                                var glass = (Color32)capture.GetPixel(500, center - 60);
                                Require(((Color32)capture.GetPixel(500, center + 207)).Equals(backdrop) &&
                                        ((Color32)capture.GetPixel(152, center - 60)).Equals((Color32)Color.white) &&
                                        Mathf.Abs(glass.r - 113) <= 2 &&
                                        ((Color32)capture.GetPixel(156, center - 369)).Equals(new Color32(123, 123, 123, 255)),
                                    "Window fills must preserve transparent, white, translucent and gray source surfaces.");
                                var lightest = 0;
                                var darkest = 255;
                                for (var x = 140; x < 152; x++)
                                for (var y = center + 201; y < center + 213; y++)
                                {
                                    var value = ((Color32)capture.GetPixel(x, y)).r;
                                    lightest = Mathf.Max(lightest, value);
                                    darkest = Mathf.Min(darkest, value);
                                }
                                Require(Mathf.Abs(darkest - 164) <= 2 && Mathf.Abs(lightest - 203) <= 2,
                                    "The inventory window must render both levels of its translucent pattern.");
                                var dialogHeader = (Color32)capture.GetPixel(500, center - 251);
                                var dialogBody = (Color32)capture.GetPixel(500, center - 369);
                                Require(Mathf.Abs(dialogHeader.r - 229) <= 2 && dialogBody.r >= 162 && dialogBody.r <= 205,
                                    "The telephone dialog must render a brighter header above its translucent pattern.");
                            }
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,
                                context + "-" + variant + "-720x" + height + ".png"), capture.EncodeToPNG());
                            captures++;
                        }
                    }
                    finally
                    {
                        cameraHost.GetComponent<Camera>().targetTexture = null;
                        RenderTexture.active = previousTarget;
                        UnityEngine.Object.DestroyImmediate(host);
                        UnityEngine.Object.DestroyImmediate(root);
                        UnityEngine.Object.DestroyImmediate(cameraHost);
                        UnityEngine.Object.DestroyImmediate(target);
                        UnityEngine.Object.DestroyImmediate(capture);
                    }
                }
                Debug.Log("LOVEPLUS_HD_SETTINGS_VISUAL_OK captures=" + captures + " output=" + output);
            }
            finally
            {
                RenderTexture.active = previousTarget;
                LovePlusHighDefinitionUi.SetEnabled(previousHd);
            }
        }

        public static void RunCharacterFraming()
        {
            var values = new Dictionary<string, int>();
            LovePlusGameSettingsState Read() => LovePlusGameSettingsStore.Load(
                (k, v) => values.TryGetValue(k, out var n) ? n : v, (_, v) => v, values.ContainsKey);
            var state = Read();
            Require(state.CharacterHeightPercent == 0 && state.CameraDistancePercent == 100, "Legacy settings");
            Require(state.OriginalCameraForInteraction && state.OriginalCameraOnThreeFingers, "Legacy switch defaults");
            state.OriginalCameraForInteraction = false;
            state.CharacterHeightPercent = 12;
            state.CameraDistancePercent = 160;
            LovePlusGameSettingsStore.Save(state, (k,v) => values[k] = v, (_,__) => {}, k => values.Remove(k), () => {});
            state = Read();
            Require(state.CharacterHeightPercent == 12 && state.CameraDistancePercent == 160, "Framing persistence");
            Require(!state.OriginalCameraForInteraction && state.OriginalCameraOnThreeFingers, "Independent persistence");
            var host = new GameObject("Framing test", typeof(Camera));
            try
            {
                var camera = host.GetComponent<Camera>();
                camera.aspect = .5f;
                LovePlusCharacterFraming.Configure(state);
                var target = Vector3.forward * 3;
                var rotation = Quaternion.Euler(0, 0, 20);
                var right = rotation * Vector3.right;
                foreach (bool ortho in new[] { false, true })
                for (int i = 0; i < 2; i++)
                {
                    camera.orthographic = ortho;
                    camera.transform.rotation = rotation;
                    if (ortho) LovePlusCharacterFraming.Orthographic(camera, 3, Vector3.zero);
                    else
                    {
                        var position = Vector3.zero;
                        var focus = target;
                        float degrees = 90;
                        LovePlusCharacterFraming.Perspective(ref position, ref focus, rotation, ref degrees);
                        camera.fieldOfView = degrees;
                        camera.transform.position = position;
                    }
                    var point = camera.WorldToViewportPoint(target + right);
                    Require(Mathf.Abs(point.y - .62f) < .0001f &&
                        Mathf.Abs(point.x - (.5f + 1f / 4.8f)) < .0001f, "Framing drift " + point);
                }
                var custom = LovePlusCharacterFraming.FieldOfView(50);
                Require(!LovePlusCharacterFraming.Configure(state, true), "Disabled automatic switch");
                state.OriginalCameraForInteraction = true;
                Require(LovePlusCharacterFraming.Configure(state, true), "Automatic switch");
                var eye = Vector3.zero;
                var aim = Vector3.forward;
                float angle = 50;
                LovePlusCharacterFraming.Perspective(ref eye, ref aim, Quaternion.identity, ref angle);
                Require(eye == Vector3.zero && aim == Vector3.forward && angle == 50, "Original framing changed");
                Require(LovePlusCharacterFraming.Configure(state, false) &&
                    LovePlusCharacterFraming.FieldOfView(50) == custom && state.CharacterHeightPercent == 12 &&
                    state.CameraDistancePercent == 160, "Custom framing not restored");
                state.OriginalCameraOnThreeFingers = false;
                Require(!state.ResetCameraByGesture() && state.CharacterHeightPercent == 12 &&
                    state.CameraDistancePercent == 160, "Disabled gesture");
                state.OriginalCameraOnThreeFingers = true;
                LovePlusCharacterFraming.Configure(state, true);
                Require(state.ResetCameraByGesture() && !state.ResetCameraByGesture(), "Gesture reset must be idempotent");
                Require(!LovePlusCharacterFraming.Configure(state, false), "Interaction exit undid gesture reset");
                state.OriginalCameraForInteraction = false;
                LovePlusGameSettingsStore.Save(state, (k,v) => values[k] = v, (_,__) => {}, k => values.Remove(k), () => {});
                state = Read();
                Require(state.CharacterHeightPercent == 0 && state.CameraDistancePercent == 100 &&
                    !state.OriginalCameraForInteraction && state.OriginalCameraOnThreeFingers, "Gesture reset did not persist");
                state.ResetGraphics();
                LovePlusCharacterFraming.Configure(state);
                Require(LovePlusCharacterFraming.FieldOfView(50) == 50, "Default field of view");
                Debug.Log("CHARACTER_FRAMING_OK");
            }
            finally
            {
                LovePlusCharacterFraming.Configure(new LovePlusGameSettingsState());
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void RunAll()
        {
            var clamped = new LovePlusGameSettingsState
            {
                TextSpeed = 99,
                BgmVolume = -1f,
                SoundEffectVolume = 2f,
                VoiceVolume = 4f,
                MicrophoneSensitivity = 0
            };
            clamped.Clamp();
            Require(
                clamped.TextSpeed == 4 &&
                Mathf.Approximately(clamped.BgmVolume, 0f) &&
                Mathf.Approximately(clamped.SoundEffectVolume, 1f) &&
                Mathf.Approximately(clamped.VoiceVolume, 1f) &&
                clamped.MicrophoneSensitivity == 1,
                "settings ranges do not match the recovered 0..4 / 1..4 contract");
            Require(!new LovePlusGameSettingsState().ShowHelpEveryTime, "New settings must default to Help once.");
            clamped.ShowHelpEveryTime = true;
            clamped.ResetToDefaults();
            Require(!clamped.ShowHelpEveryTime, "Reset must restore Help once.");
            RunCharacterFraming();
            VerifyHighDefinitionSettingsPersistence();

            foreach (var resource in new[]
                     {
                         "LovePlusDemo/HighDefinition/Backgrounds/bs_0000_00_00",
                         "LovePlusDemo/HighDefinition/Backgrounds/bs_8050_20_00",
                         "LovePlusDemo/HighDefinition/EventSprites/t000_004a"
                     })
            {
                var sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(resource);
                Require(
                    sprite != null && sprite.texture.width >= 900 &&
                    sprite.texture.height >= 1600,
                    $"HD portrait sample is missing or too small: {resource}");
            }

            GameObject canvasObject = null;
            GameObject host = null;
            try
            {
                canvasObject = new GameObject("Settings Test Canvas", typeof(Canvas));
                host = new GameObject("Settings Test Host");
                var state = new LovePlusGameSettingsState { ShowHelpEveryTime = true };
                var changes = 0;
                var closed = false;
                var sounds = new List<uint>();
                var overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                var font = LovePlus.Content.LovePlusResources.Load<Font>(
                    "LovePlusDemo/Fonts/NotoSansCJKjp-Regular") ??
                    Resources.GetBuiltinResource<Font>("Arial.ttf");
                overlay.Initialize(
                    canvasObject.transform,
                    font,
                    state,
                    _ => changes++,
                    sounds.Add);
                overlay.Show(() => closed = true);

                Require(overlay.IsVisible, "overlay did not open");
                var heading = RequireTransform(canvasObject, "Sound Display Title Bar").GetComponent<LovePlusTitleBar>();
                var panel = RequireTransform(canvasObject, "Settings Panel").GetComponent<LovePlusWindowFrame>();
                var panelStyle = typeof(LovePlusWindowFrame).GetField("style",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Require(heading.Label.text == "声音显示" &&
                        (LovePlusWindowStyle)panelStyle.GetValue(panel) == LovePlusWindowStyle.TelephonePlus,
                    "Sound/display must use its shared title bar and TelephonePlus dialog.");
                Require(RequireTransform(canvasObject, "Help View Label").GetComponent<Text>().text == "帮助视图" &&
                        RequireTransform(canvasObject, "Text Speed Label").GetComponent<Text>().text == "文字显示速度",
                    "Original setting labels must render as live text.");
                var uiFont = LovePlusFonts.Current(LovePlusFontRole.Interface) ?? font;
                var storyFont = LovePlusFonts.Current(LovePlusFontRole.Story) ?? font;
                Require(RequireTransform(canvasObject, "Preview Text").GetComponent<Text>().font == uiFont &&
                        RequireTransform(canvasObject, "Interface Font Name").GetComponent<Text>().font == uiFont &&
                        RequireTransform(canvasObject, "Story Font Name").GetComponent<Text>().font == storyFont,
                    "Speed preview or font names are not bound to their respective fonts.");
                Require(FindTransform(canvasObject, "Reset Settings") == null &&
                        FindTransform(canvasObject, "Component Preview Entry") == null &&
                        FindTransform(canvasObject, "Offline Content Setup") == null,
                    "Removed controls are still present in the sound/display footer.");

                var everyTime = Choice("Every Time Button");
                var once = Choice("Once Button");
                var backgroundRedrawn = Choice("Background Redrawn");
                var backgroundOriginal = Choice("Background Original");
                var cgRedrawn = Choice("CG Redrawn");
                var cgOriginal = Choice("CG Original");
                Require(everyTime.Selected && !once.Selected && backgroundRedrawn.Selected && cgRedrawn.Selected,
                    "Initial radio selections did not reflect settings.");
                var previewClock = typeof(LovePlusGameSettingsOverlay).GetField("textSpeedPreviewSeconds",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                previewClock.SetValue(overlay, .37f);
                var beforePictureChanges = changes;
                backgroundOriginal.onClick.Invoke();
                backgroundOriginal.onClick.Invoke();
                Require(changes == beforePictureChanges + 1 && backgroundOriginal.Selected && !backgroundRedrawn.Selected && cgRedrawn.Selected &&
                        !state.UseHighDefinitionBackgrounds && state.UseHighDefinitionCg,
                    $"Background radio clicks must commit once and leave CG unchanged: changes={beforePictureChanges}->{changes}, active={backgroundOriginal.IsActive()}, " +
                    $"interactable={backgroundOriginal.IsInteractable()}, selected={backgroundOriginal.Selected}/{backgroundRedrawn.Selected}/{cgRedrawn.Selected}, " +
                    $"values={state.UseHighDefinitionBackgrounds}/{state.UseHighDefinitionCg}.");
                Require((float)previewClock.GetValue(overlay) == .37f, "Picture quality restarted the text preview.");
                cgOriginal.onClick.Invoke();
                var beforeHelp = sounds.Count;
                var helpTouch = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                ExecuteEvents.Execute(once.gameObject, helpTouch, ExecuteEvents.pointerDownHandler);
                Require(sounds.Skip(beforeHelp).SequenceEqual(new[] { 0x01000319u }) && !state.ShowHelpEveryTime,
                    "Changing the help selection must play CURSOL on press.");
                ExecuteEvents.Execute(once.gameObject, helpTouch, ExecuteEvents.pointerUpHandler);
                once.onClick.Invoke();
                Require(sounds.Count == beforeHelp + 1, "An already selected help option must stay silent.");
                Require(!state.ShowHelpEveryTime && once.Selected && !everyTime.Selected &&
                        !state.UseHighDefinitionCg && cgOriginal.Selected && !cgRedrawn.Selected,
                    "Help or CG did not reflect its selected radio option.");

                var canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                ((RectTransform)canvasObject.transform).sizeDelta = new Vector2(240, 520);
                Canvas.ForceUpdateCanvases();
                var bgm = RequireTransform(canvasObject, "BGM Slider").GetComponent<Slider>();
                var handleArea = (RectTransform)bgm.handleRect.parent;
                var drag = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                drag.position = RectTransformUtility.WorldToScreenPoint(null,
                    handleArea.TransformPoint(new Vector3(-handleArea.rect.width * .25f, 0, 0)));
                bgm.OnPointerDown(drag);
                Require(Mathf.Abs(state.BgmVolume - .25f) < .01f, "Pressing the empty track did not move the knob.");
                drag.position = RectTransformUtility.WorldToScreenPoint(null,
                    handleArea.TransformPoint(new Vector3(handleArea.rect.width * .25f, 0, 0)));
                bgm.OnDrag(drag);
                bgm.OnPointerUp(drag);
                Require(Mathf.Abs(state.BgmVolume - .75f) < .01f, "Dragging the slider did not update BGM.");
                var textSpeed = RequireTransform(canvasObject, "Text Speed Slider").GetComponent<Slider>();
                var textTrack = (RectTransform)textSpeed.handleRect.parent;
                var beforeTextDrag = sounds.Count;
                drag.position = RectTransformUtility.WorldToScreenPoint(null,
                    textTrack.TransformPoint(new Vector3(-textTrack.rect.width * .45f, 0, 0)));
                ExecuteEvents.Execute(textSpeed.gameObject, drag, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(textSpeed.gameObject, drag, ExecuteEvents.dragHandler);
                Require(sounds.Skip(beforeTextDrag).SequenceEqual(new[] { 0x01000319u }),
                    "Text speed must play CURSOL on press and silence a stationary drag.");
                drag.position = RectTransformUtility.WorldToScreenPoint(null,
                    textTrack.TransformPoint(new Vector3(textTrack.rect.width * .35f, 0, 0)));
                ExecuteEvents.Execute(textSpeed.gameObject, drag, ExecuteEvents.dragHandler);
                var selectedTextSpeed = state.TextSpeed;
                drag.position = RectTransformUtility.WorldToScreenPoint(null,
                    textTrack.TransformPoint(new Vector3(textTrack.rect.width * .33f, 0, 0)));
                ExecuteEvents.Execute(textSpeed.gameObject, drag, ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(textSpeed.gameObject, drag, ExecuteEvents.pointerUpHandler);
                Require(sounds.Skip(beforeTextDrag).SequenceEqual(new[] { 0x01000319u, 0x01000319u, 0x01000319u }) &&
                    state.TextSpeed == selectedTextSpeed,
                    "Text speed must play CURSOL on knob movement within a speed step and silence release.");
                textSpeed.value = 3.6f;
                RequireTransform(canvasObject, "Voice Slider").GetComponent<Slider>().value = .5f;
                Require(state.TextSpeed == 4 && Mathf.Approximately(state.VoiceVolume, .5f),
                    "Text speed lost its five steps or the voice slider was disconnected.");

                LovePlusTexturedButton Choice(string name) =>
                    RequireTransform(canvasObject, name).GetComponent<LovePlusTexturedButton>();

                RequireTransform(canvasObject, "Settings Back Button")
                    .GetComponent<Button>().onClick.Invoke();
                Require(!overlay.IsVisible && closed, "back button did not close the overlay");

                var roomSurface = new GameObject(
                    "Settings Test Myroom Surface",
                    typeof(RectTransform));
                roomSurface.transform.SetParent(canvasObject.transform, false);
                var roomTopBar = new GameObject("Settings Test Myroom Top Bar");
                roomTopBar.transform.SetParent(roomSurface.transform, false);
                var roomStatusBar = new GameObject("Settings Test Myroom Status Bar");
                roomStatusBar.transform.SetParent(roomSurface.transform, false);
                var roomIconGrid = new GameObject("Settings Test Myroom Icon Grid");
                roomIconGrid.transform.SetParent(roomSurface.transform, false);
                var roomClosed = false;
                overlay.Show(
                    LovePlusGameSettingsHost.Myroom,
                    () => roomClosed = true,
                    roomTopBar,
                    roomStatusBar,
                    roomIconGrid);
                Require(roomSurface.activeSelf && !roomTopBar.activeSelf && !roomStatusBar.activeSelf &&
                        !roomIconGrid.activeSelf && overlay.IsVisible && panel.gameObject.activeInHierarchy &&
                        heading.gameObject.activeInHierarchy && once.Selected && cgOriginal.Selected,
                    "Myroom must reuse the same page and current Title settings.");
                RequireTransform(canvasObject, "Settings Back Button").GetComponent<Button>().onClick.Invoke();
                Require(!overlay.IsVisible && roomClosed && roomSurface.activeSelf && roomTopBar.activeSelf &&
                        roomStatusBar.activeSelf && roomIconGrid.activeSelf,
                    "Myroom return did not restore the hidden room chrome.");
                VerifyRoomClockSounds(roomSurface.transform, font);

                var audioSink = host.AddComponent<UnityScenarioAudioSink>();
                audioSink.Initialize(new LovePlusAudioDocument(), null);
                audioSink.SetUserVolume(ScenarioAudioBus.BackgroundMusic, 0.35f);
                audioSink.SetUserVolume(ScenarioAudioBus.SoundEffect, 0.6f);
                Require(
                    Mathf.Approximately(
                        audioSink.UserVolume(ScenarioAudioBus.BackgroundMusic),
                        0.35f) &&
                    Mathf.Approximately(
                        audioSink.UserVolume(ScenarioAudioBus.SoundEffect),
                        0.6f),
                    "player volumes are not kept separately from script bus volume");

                var titleRoot = new GameObject("Settings Test Title", typeof(RectTransform));
                titleRoot.transform.SetParent(canvasObject.transform, false);
                var intro = CreateCanvasGroup("Intro", titleRoot.transform);
                var touch = CreateCanvasGroup("Touch", titleRoot.transform);
                var touchSurface = CreateCanvasGroup("Touch Surface", titleRoot.transform);
                var menu = CreateCanvasGroup("Menu", titleRoot.transform);
                var title = host.AddComponent<LovePlusTitlePresentationController>();
                title.Initialize(
                    titleRoot,
                    intro,
                    touch,
                    touchSurface,
                    menu,
                    Array.Empty<RectTransform>(),
                    Array.Empty<Image>(),
                    Array.Empty<RectTransform>(),
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    _ => { },
                    selection =>
                    {
                        if (selection != 0)
                        {
                            return false;
                        }
                        title.SetMenuSuspended(true);
                        overlay.Show(() => title.SetMenuSuspended(false));
                        return true;
                    });
                title.Show(DateTime.Now, false, false);
                var flow = typeof(LovePlusTitlePresentationController).GetField(
                    "flow",
                    BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(title)
                    as LovePlusTitleNativeFlow;
                Require(flow != null, "Title native flow is missing");
                flow.Advance(LovePlusTitleNativeFlow.IntroSeconds, false);
                title.OnTouchStart();
                title.OnMenuButton(0);
                Require(
                    title.Phase == LovePlusTitlePhase.Menu &&
                    overlay.IsVisible &&
                    !menu.gameObject.activeSelf &&
                    titleRoot.activeSelf,
                    "Title settings did not suspend Main Menu in place");
                overlay.Close();
                Require(
                    title.Phase == LovePlusTitlePhase.Menu &&
                    menu.gameObject.activeSelf,
                    "closing settings did not restore the same Title menu");
                var skipStarts = 0;
                var skipButton = RequireTransform(canvasObject, "Myroom Skip Mode").GetComponent<Button>();
                Require(!skipButton.gameObject.activeSelf, "Title exposed a stale Myroom mode action.");
                overlay.ShowMyroom(() => { }, () => skipStarts++);
                Require(skipButton.gameObject.activeSelf, "Myroom mode action is missing.");
                Require(!canvasObject.GetComponentsInChildren<Transform>(true).Any(part => part.name == "Debug Menu Entry"),
                    "Sound/display still creates its removed debug shortcut.");
                skipButton.onClick.Invoke(); skipButton.onClick.Invoke();
                Require(skipStarts == 1 && !overlay.IsVisible, "Repeated mode clicks started more than one host action.");
                overlay.ShowMyroom(() => { }, () => skipStarts++);
                overlay.HideImmediately();
                overlay.Show(() => { });
                skipButton.onClick.Invoke();
                Require(skipStarts == 1 && !skipButton.gameObject.activeSelf && overlay.IsVisible,
                    "A hidden mode callback survived into Title settings.");
                Require(!RequireTransform(canvasObject, "Component Preview Page").gameObject.activeSelf &&
                        RequireTransform(canvasObject, "Sound Display Title Bar").gameObject.activeSelf,
                    "A hidden component preview survived into Title settings.");
                VerifyComponentPreview(canvasObject, overlay);
                VerifyComponentPreview(canvasObject, overlay, fromRoom: true);
                VerifyAboutPageAndBugReport(canvasObject, overlay, state);
                overlay.Close();
            }
            finally
            {
                if (host != null)
                {
                    UnityEngine.Object.DestroyImmediate(host);
                }
                if (canvasObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(canvasObject);
                }
            }

            VerifyBootstrapDebugModeGating();
        }

        private static void OpenComponentPreview(GameObject root, LovePlusGameSettingsOverlay overlay, bool fromRoom)
        {
            overlay.ShowDebugMenu(fromRoom ? LovePlusGameSettingsHost.Myroom : LovePlusGameSettingsHost.Title,
                null, null, null, null, null);
            Require(RequireTransform(root, "UI Debug Menu").gameObject.activeInHierarchy,
                "Component preview must be reached through the debug menu.");
            RequireTransform(root, "Debug UI Components").GetComponent<Button>().onClick.Invoke();
        }

        private static Bounds StandardButtonSkinBounds(Image image)
        {
            using var mesh = new VertexHelper();
            image.GetType().GetMethod("OnPopulateMesh", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(VertexHelper) }, null)
                .Invoke(image, new object[] { mesh });
            var vertices = new List<UIVertex>();
            mesh.GetUIVertexStream(vertices);
            Require(vertices.Count > 0, "Standard button skin has no rendered geometry.");
            var bounds = new Bounds(vertices[0].position, Vector3.zero);
            foreach (var vertex in vertices) bounds.Encapsulate(vertex.position);
            return bounds;
        }

        private static void VerifyComponentPreview(GameObject root, LovePlusGameSettingsOverlay overlay, bool fromRoom = false)
        {
            var page = RequireTransform(root, "Component Preview Page").gameObject;
            var settingsPanel = RequireTransform(root, "Settings Panel").gameObject;
            var previousHd = LovePlusHighDefinitionUi.Enabled;
            try
            {
                OpenComponentPreview(root, overlay, fromRoom);
                Require(page.activeInHierarchy && !settingsPanel.activeInHierarchy, "Preview did not isolate settings controls.");
                Require(RequireTransform(root, "Pressed Sample").GetComponent<Image>().sprite.name == "StandardButtonPressed",
                    "The comparison sample did not keep its pressed skin after opening.");
                var button = RequireTransform(root, "Wide Sample").GetComponent<LovePlusStandardButton>();
                var image = (Image)button.targetGraphic;
                var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                Require(button.Label.text == "继续查看组件" && image.type == Image.Type.Sliced &&
                        image.rectTransform.sizeDelta == new Vector2(168, 33) &&
                        image.sprite.border == new Vector4(10, 0, 10, 0),
                    "The wide button did not retain its own text, dimensions, and side caps.");
                LovePlusHighDefinitionUi.SetEnabled(false);
                Require(image.mainTexture.width == 94, "Standard resolution normal skin is missing.");
                var rootRect = (RectTransform)button.transform;
                var rootPosition = rootRect.anchoredPosition;
                var labelPosition = button.Label.rectTransform.anchoredPosition;
                var skinBounds = StandardButtonSkinBounds(image);
                button.OnPointerDown(pointer);
                Require(rootRect.anchoredPosition == rootPosition &&
                    button.Label.rectTransform.anchoredPosition == labelPosition + new Vector2(2, -2) &&
                    (Vector2)StandardButtonSkinBounds(image).min == (Vector2)skinBounds.min + new Vector2(2, -2) &&
                    (Vector2)StandardButtonSkinBounds(image).max == (Vector2)skinBounds.max + new Vector2(2, -2),
                    "Standard button skin and label must move down-right together while the root hit area stays fixed.");
                Require(image.overrideSprite == button.spriteState.pressedSprite && image.mainTexture.width == 94,
                    "Pointer down did not select the standard resolution pressed skin.");
                LovePlusHighDefinitionUi.SetEnabled(true);
                Require(image.mainTexture.width == 564 && image.overrideSprite == button.spriteState.pressedSprite,
                    "HD refresh did not preserve the pressed state.");
                Require(button.Label.rectTransform.anchoredPosition == labelPosition + new Vector2(2, -2) &&
                    (Vector2)StandardButtonSkinBounds(image).min == (Vector2)skinBounds.min + new Vector2(2, -2),
                    "HD refresh must preserve the standard button's press displacement.");
                button.OnPointerUp(pointer);
                Require(button.Label.rectTransform.anchoredPosition == labelPosition &&
                    StandardButtonSkinBounds(image) == skinBounds, "Release must restore both skin and label without drift.");
                button.OnPointerDown(pointer);
                button.interactable = false;
                Require(button.Label.rectTransform.anchoredPosition == labelPosition &&
                    StandardButtonSkinBounds(image) == skinBounds, "Disabling a held button must clear its displacement.");
                button.interactable = true;
                button.OnPointerUp(pointer);
                button.OnPointerDown(pointer);
                button.gameObject.SetActive(false);
                button.gameObject.SetActive(true);
                Require(button.Label.rectTransform.anchoredPosition == labelPosition &&
                    StandardButtonSkinBounds(image) == skinBounds && rootRect.anchoredPosition == rootPosition,
                    "Reopening a hidden held button must restore its visuals and fixed hit area.");
                Require(image.overrideSprite == image.sprite && image.mainTexture.width == 564,
                    "Pointer up did not restore the HD normal skin.");
                var feedback = RequireTransform(root, "按住按钮查看反馈，松开完成点击").GetComponent<Text>();
                button.interactable = false;
                button.OnPointerClick(pointer);
                Require(feedback.text == "按住按钮查看反馈，松开完成点击", "A disabled sample accepted a click.");
                button.interactable = true;
                button.OnPointerClick(pointer);
                Require(feedback.text == "已点击 · 继续查看组件", "An enabled sample did not report its click.");
                VerifyTexturedButtonPreview(root);
                VerifyLoadingPreview(root);
                RequireTransform(root, "Component Preview Back").GetComponent<Button>().onClick.Invoke();
                Require(RequireTransform(root, "UI Debug Menu").gameObject.activeInHierarchy,
                    "Returning from UI Components must restore the debug menu.");
                RequireTransform(root, "Debug Menu Back").GetComponent<Button>().onClick.Invoke();
                Require(!page.activeSelf && !overlay.IsVisible,
                    "Returning from debug did not restore its host.");
            }
            finally
            {
                LovePlusHighDefinitionUi.SetEnabled(previousHd);
            }
        }

        private static void VerifyLoadingPreview(GameObject root)
        {
            RequireTransform(root, "Loading Preview Tab").GetComponent<Button>().onClick.Invoke();
            var white = RequireTransform(root, "Loading White").GetComponent<LovePlusLoadingSpinner>();
            var blue = RequireTransform(root, "Loading Blue").GetComponent<LovePlusLoadingSpinner>();
            Require(white.isActiveAndEnabled && blue.isActiveAndEnabled &&
                    ((Color32)white.color).Equals((Color32)Color.white) &&
                    ((Color32)blue.color).Equals(new Color32(171, 212, 212, 255)),
                "The preview must show both original loading colors.");
            var clock = typeof(LovePlusLoadingSpinner).GetField("startedAt", BindingFlags.Instance | BindingFlags.NonPublic);
            var update = typeof(LovePlusLoadingSpinner).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var spinner in new[] { white, blue })
            {
                clock.SetValue(spinner, Time.unscaledTimeAsDouble - .6);
                update.Invoke(spinner, null);
                Require(Mathf.Abs(Mathf.DeltaAngle(-90, spinner.rectTransform.localEulerAngles.z)) < 1,
                    "The loading ring must rotate clockwise once every 2.4 seconds.");
            }
        }

        private static void VerifyTexturedButtonPreview(GameObject root)
        {
            RequireTransform(root, "Textured Button Preview Tab").GetComponent<Button>().onClick.Invoke();
            var left = RequireTransform(root, "Textured Spacious Left").GetComponent<LovePlusTexturedButton>();
            var right = RequireTransform(root, "Textured Spacious Right").GetComponent<LovePlusTexturedButton>();
            var leftPattern = left.GetComponentInChildren<LovePlusTexturedButtonPattern>();
            var rightPattern = right.GetComponentInChildren<LovePlusTexturedButtonPattern>();
            var normal = new Color32(208, 208, 208, 255);
            var selected = new Color32(119, 255, 255, 255);
            Require(left.isActiveAndEnabled && !RequireTransform(root, "Wide Sample").gameObject.activeInHierarchy,
                "Switching tabs did not isolate the textured samples.");
            VerifyOriginalTexture(leftPattern.mainTexture);
            VerifyOriginalTexture(rightPattern.mainTexture);
            RequireTransform(root, "Randomize Textured Preview").GetComponent<Button>().onClick.Invoke();
            VerifyOriginalTexture(leftPattern.mainTexture);
            VerifyOriginalTexture(rightPattern.mainTexture);
            var compact = RequireTransform(root, "Textured Compact Left").GetComponent<LovePlusTexturedButton>();
            var twoLine = RequireTransform(root, "Textured Multiline Left").GetComponent<LovePlusTexturedButton>();
            Require(compact.Label.rectTransform.offsetMin == new Vector2(1, 1) &&
                    left.Label.rectTransform.offsetMin == new Vector2(18, 5) &&
                    twoLine.Label.text == "关闭\n照片",
                "The textured samples lost their configurable insets or line break.");
            var selectedSample = RequireTransform(root, "Textured Selected Left").GetComponent<LovePlusTexturedButton>();
            Require(selectedSample.Selected && ((Color32)selectedSample.targetGraphic.color).Equals(selected),
                "The comparison did not render the original selected border color.");
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            Require(((Color32)left.targetGraphic.color).Equals(normal) && ((Color32)right.targetGraphic.color).Equals(normal),
                "The two variants must use the original gray border.");
            var textureBeforePress = leftPattern.mainTexture;
            left.OnPointerDown(pointer);
            Require(((Color32)left.targetGraphic.color).Equals(selected) && ((Color32)right.targetGraphic.color).Equals(normal) &&
                    leftPattern.mainTexture == textureBeforePress,
                "The pressed border did not match the original cyan or leaked to the other sample.");
            left.OnPointerUp(pointer);
            Require(((Color32)left.targetGraphic.color).Equals(normal), "The temporary pressed color survived release.");
            RequireTransform(root, "Arced Button Preview Tab").GetComponent<Button>().onClick.Invoke();
            var arc = RequireTransform(root, "Arced Normal Left").GetComponent<LovePlusTexturedButton>();
            var selectedArc = RequireTransform(root, "Arced Selected Right").GetComponent<LovePlusTexturedButton>();
            var arcTexture = selectedArc.GetComponentInChildren<LovePlusTexturedButtonPattern>().mainTexture;
            Require(arc.isActiveAndEnabled && ((RectTransform)arc.transform).sizeDelta == new Vector2(82, 32) &&
                    ((RectTransform)selectedArc.transform).sizeDelta == new Vector2(82, 32) &&
                    arc.Label.text == "确定" && selectedArc.Label.text == "返回" &&
                    selectedArc.Label.horizontalOverflow == HorizontalWrapMode.Overflow &&
                    arcTexture.name == "C_Com_Btn_Efe06",
                "The arced preview must preserve the original proportions, original texture and two-character labels.");
            arc.OnPointerDown(pointer);
            Require(((Color32)arc.targetGraphic.color).Equals(new Color32(114, 255, 255, 255)),
                "The left arc did not take its original pressed color.");
            arc.OnPointerUp(pointer);
            RequireTransform(root, "Option Menu Preview Tab").GetComponent<Button>().onClick.Invoke();
            var firstChoice = RequireTransform(root, "Option Menu Gallery").GetComponent<LovePlusOptionMenuItem>();
            var nextChoice = RequireTransform(root, "Option Menu Map").GetComponent<LovePlusOptionMenuItem>();
            firstChoice.OnPointerClick(pointer);
            Require(firstChoice.Selected && !nextChoice.Selected &&
                    firstChoice.Label.alignment == TextAnchor.MiddleLeft && nextChoice.Label.alignment == TextAnchor.MiddleCenter &&
                    nextChoice.targetGraphic is LovePlusOptionMenuFrame &&
                    ((RectTransform)nextChoice.transform).sizeDelta == new Vector2(186, 44),
                "Menu examples must use both text alignments and the geometric frame at narrower widths.");
            nextChoice.OnPointerClick(pointer);
            Require(!firstChoice.Selected && nextChoice.Selected, "Clicking an option must move the selection to the new row.");
            RequireTransform(root, "Show Patterned Option Samples").GetComponent<Button>().onClick.Invoke();
            RequireTransform(root, "Show Mail Menu Samples").GetComponent<Button>().onClick.Invoke();
            var mail = RequireTransform(root, "Option Menu Mail Inbox").GetComponent<LovePlusOptionMenuItem>();
            var narrowMail = RequireTransform(root, "Option Menu Mail Close").GetComponent<LovePlusOptionMenuItem>();
            Require(!firstChoice.gameObject.activeInHierarchy && mail.isActiveAndEnabled &&
                    mail.targetGraphic is LovePlusMailMenuFrame &&
                    mail.GetComponentInChildren<LovePlusMailMenuPattern>().mainTexture.name == "milmnu_plus" &&
                    ((RectTransform)narrowMail.transform).sizeDelta == new Vector2(104, 32),
                "The mail preview must use the original centered texture and support narrow rows.");
            RequireTransform(root, "Show Data Plate Menu Samples").GetComponent<Button>().onClick.Invoke();
            var profile = RequireTransform(root, "Data Plate Profile").GetComponent<LovePlusOptionMenuItem>();
            var memories = RequireTransform(root, "Data Plate Memories").GetComponent<LovePlusOptionMenuItem>();
            Require(!mail.gameObject.activeInHierarchy && profile.isActiveAndEnabled &&
                    ((RectTransform)profile.transform).sizeDelta == new Vector2(196, 40) &&
                    profile.targetGraphic is LovePlusRoundedRectGraphic,
                "The data plate preview must use geometric plates at the original visible size.");
            memories.OnPointerClick(pointer);
            Require(memories.Selected && !profile.Selected, "Clicking the memories plate must select it.");
            profile.OnPointerClick(pointer);
            Require(profile.Selected && !memories.Selected, "Clicking a data plate must move the selection.");
            RequireTransform(root, "Show Classic Menu Samples").GetComponent<Button>().onClick.Invoke();
            var classic = RequireTransform(root, "Classic Menu MultiWindow").GetComponent<LovePlusOptionMenuItem>();
            var plain = RequireTransform(root, "Classic Menu PlainButton").GetComponent<LovePlusOptionMenuItem>();
            Require(classic.isActiveAndEnabled && classic.targetGraphic is LovePlusClassicMenuFrame &&
                    !plain.targetGraphic.raycastTarget, "Classic samples must use geometric frames and keep static labels passive.");
            var previousClassicSelection = classic.Selected;
            classic.OnPointerClick(pointer);
            Require(classic.Selected != previousClassicSelection, "Clicking a classic sample must toggle its selected state.");
            RequireTransform(root, "Show Icon Menu Samples").GetComponent<Button>().onClick.Invoke();
            var chat = RequireTransform(root, "Icon Menu Chat").GetComponent<LovePlusIconMenuItem>();
            var animated = RequireTransform(root, "Icon Menu Animated").GetComponent<LovePlusIconMenuItem>();
            var iconVisual = (RectTransform)RequireTransform(chat.gameObject, "Icon Menu Visual");
            var icon = RequireTransform(animated.gameObject, "Icon").GetComponent<LovePlusHighDefinitionUiRawImage>();
            Require(chat.isActiveAndEnabled && !classic.gameObject.activeInHierarchy &&
                    ((RectTransform)animated.transform).sizeDelta == new Vector2(260, 56) &&
                    icon.texture.name == "Title_btn02_05", "Icon menu must start at the first icon frame and support a wider bar.");
            AdvanceIconPreview(animated);
            Require(icon.texture.name == "Title_btn02_04", "The wide icon menu must advance its icon sequence.");
            chat.OnPointerDown(pointer);
            Require(iconVisual.anchoredPosition == new Vector2(2, -2) &&
                    ((RectTransform)chat.transform).anchoredPosition == new Vector2(0, 56),
                "Pressing the icon menu must move the visual down and right while keeping the hit box still.");
            chat.OnPointerUp(pointer);
            Require(iconVisual.anchoredPosition == Vector2.zero, "The icon menu must return after release.");
            chat.OnPointerClick(pointer);
            Require(RequireTransform(root, "按住查看高亮和位移").GetComponent<Text>().text == "已点击 · 聊天记录",
                "Clicking the icon menu must invoke its callback.");
            RequireTransform(root, "Show Telephone Menu Samples").GetComponent<Button>().onClick.Invoke();
            var telephone = RequireTransform(root, "Telephone Menu Calls").GetComponent<LovePlusIconMenuItem>();
            var telephoneVisual = (RectTransform)RequireTransform(telephone.gameObject, "Icon Menu Visual");
            var telephonePattern = RequireTransform(telephone.gameObject, "Telephone Pattern").GetComponent<RawImage>();
            Require(telephone.isActiveAndEnabled && telephonePattern.texture.name == "game_icon_plus_RGBA4_NEW",
                "The telephone menu must use the supplied background texture.");
            telephone.OnPointerDown(pointer);
            Require(telephoneVisual.anchoredPosition == new Vector2(2, -2) &&
                    ((RectTransform)telephone.transform).anchoredPosition == new Vector2(0, 56),
                "The telephone menu must move down and right without moving its hit box.");
            telephone.OnPointerUp(pointer);
            Require(telephoneVisual.anchoredPosition == Vector2.zero, "The telephone menu must return after release.");
            telephone.OnPointerClick(pointer);
            Require(RequireTransform(root, "按住查看双边框和下移").GetComponent<Text>().text == "已点击 · 通话记录",
                "Clicking the telephone menu must invoke its callback.");
            RequireTransform(root, "Show Compact Icon Menu Samples").GetComponent<Button>().onClick.Invoke();
            var compactMenu = RequireTransform(root, "Compact Menu Special").GetComponent<LovePlusIconMenuItem>();
            var compactVisual = (RectTransform)RequireTransform(compactMenu.gameObject, "Icon Menu Visual");
            var compactArt = RequireTransform(compactMenu.gameObject, "Icon").GetComponent<RawImage>();
            Require(compactMenu.isActiveAndEnabled && ((RectTransform)compactMenu.transform).sizeDelta == new Vector2(102, 38) &&
                    compactArt.texture != null && (compactArt.texture.name == "main_icon_special_top_RGBA4" ||
                    compactArt.texture.name == "SpecialHeart") &&
                    compactVisual.GetComponentInChildren<RawImage>() == compactArt,
                "The compact menu must use the short face and original blue heart.");
            compactMenu.OnPointerDown(pointer);
            Require(compactVisual.anchoredPosition == new Vector2(0, -1), "The compact menu must move on press.");
            compactMenu.OnPointerUp(pointer);
            Require(compactVisual.anchoredPosition == Vector2.zero, "The compact menu must return after release.");
            RequireTransform(root, "Show Plain Menu Samples").GetComponent<Button>().onClick.Invoke();
            RequireTransform(root, "Window Preview Tab").GetComponent<Button>().onClick.Invoke();
            Require(RequireTransform(root, "Window Samples").gameObject.activeInHierarchy &&
                    !RequireTransform(root, "Option Menu Samples").gameObject.activeInHierarchy,
                "The window preview must be accessible from its own tab.");
            var toggleWindowBackground = RequireTransform(root, "Window Background Toggle").GetComponent<Button>();
            toggleWindowBackground.onClick.Invoke();
            var roomWindow = RequireTransform(root, "Room Window InventoryPattern");
            var roomImage = RequireTransform(root, "Window Room Image").GetComponent<Image>();
            var roomMenu = roomWindow.GetComponentsInChildren<LovePlusOptionMenuItem>();
            Require(roomWindow.gameObject.activeInHierarchy && roomImage.sprite != null &&
                    roomImage.sprite.name == "bg_0000_00" && roomMenu.Length == 6 && roomMenu[1].Selected,
                "The room preview must use the original room backdrop and six selectable menu rows.");
            VerifyRoomWindowScroll(root, (RectTransform)roomWindow);
            roomMenu[0].OnPointerClick(pointer);
            Require(roomMenu[0].Selected && !roomMenu[1].Selected, "Clicking a room menu row must move the highlight.");
            RequireTransform(root, "Next Room Window").GetComponent<Button>().onClick.Invoke();
            Require(!roomWindow.gameObject.activeInHierarchy &&
                    RequireTransform(root, "Room Window PopupOutline").gameObject.activeInHierarchy,
                "The room preview must switch to the next window style.");
            RequireTransform(root, "Previous Room Window").GetComponent<Button>().onClick.Invoke();
            Require(roomWindow.gameObject.activeInHierarchy && roomMenu[0].Selected,
                "Returning to a room window must preserve its menu selection.");
            roomMenu[1].OnPointerClick(pointer);
            var previousWindow = RequireTransform(root, "Previous Room Window").GetComponent<Button>();
            previousWindow.onClick.Invoke();
            var roundedWindow = RequireTransform(root, "Room Window InventoryPatternRounded");
            Require(roundedWindow.gameObject.activeInHierarchy, "The rounded inventory variant must follow MailPopup in preview order.");
            VerifyRoomWindowScroll(root, (RectTransform)roundedWindow);
            VerifyInventoryWindowCorners(roomWindow.GetComponent<LovePlusWindowFrame>(),
                roundedWindow.GetComponent<LovePlusWindowFrame>());
            foreach (var style in new[] { LovePlusWindowStyle.MailPopup, LovePlusWindowStyle.ItemPopupPlus, LovePlusWindowStyle.PlayData,
                         LovePlusWindowStyle.TelephonePlus })
            {
                previousWindow.onClick.Invoke();
                var window = RequireTransform(root, "Room Window " + style);
                Require(window.gameObject.activeInHierarchy && window.GetComponentInChildren<ScrollRect>() != null,
                    "Each patterned dialog must use the shared scrolling viewport.");
            }
            previousWindow.onClick.Invoke();
            VerifyTelephoneDialog(RequireTransform(root, "Room Window TelephoneDialog"));
            var nextWindow = RequireTransform(root, "Next Room Window").GetComponent<Button>();
            for (var i = 0; i < 6; i++) nextWindow.onClick.Invoke();
            toggleWindowBackground.onClick.Invoke();
            Require(RequireTransform(root, "Window Color Samples").gameObject.activeInHierarchy,
                "The original background swatches must remain available.");
            VerifyInformationDialog(root);
            RequireTransform(root, "Standard Button Preview Tab").GetComponent<Button>().onClick.Invoke();
            Require(!left.gameObject.activeInHierarchy && RequireTransform(root, "Wide Sample").gameObject.activeInHierarchy,
                "Returning to the standard tab did not restore its samples.");

            void VerifyOriginalTexture(Texture texture)
            {
                Require((texture.name == "C_Com_Btn_Efe02" || texture.name == "C_Com_Btn_Efe04") &&
                        texture.width == 156 && texture.height == 28,
                    "Randomized samples must use one of the two original textures at its native dimensions.");
            }
        }

        private static void VerifyInformationDialog(GameObject root)
        {
            var toggle = RequireTransform(root, "Information Dialog Toggle").GetComponent<Button>();
            toggle.onClick.Invoke();
            var title = RequireTransform(root, "Information Title").GetComponent<Text>();
            var body = RequireTransform(root, "Information Message").GetComponent<Text>();
            var cancel = RequireTransform(root, "Information Cancel").GetComponent<Button>();
            var confirm = RequireTransform(root, "Information Confirm").GetComponent<Button>();
            var spinner = RequireTransform(root, "Information Loading").GetComponent<LovePlusLoadingSpinner>();
            Require(title.isActiveAndEnabled && title.alignment == TextAnchor.MiddleCenter &&
                    body.alignment == TextAnchor.MiddleCenter && confirm.isActiveAndEnabled &&
                    cancel.isActiveAndEnabled && !spinner.gameObject.activeSelf,
                "The information dialog must center its text and show both confirmation buttons.");
            cancel.onClick.Invoke();
            Require(body.text == "已取消保存。" && !confirm.gameObject.activeSelf,
                "The cancel button must invoke its action and release the confirmation controls.");
            var reset = RequireTransform(root, "Information Sample Confirm").GetComponent<Button>();
            reset.onClick.Invoke();
            confirm.onClick.Invoke();
            Require(spinner.isActiveAndEnabled && !confirm.gameObject.activeSelf && !cancel.gameObject.activeSelf &&
                    body.text == "正在保存数据。" && body.GetComponentInParent<ScrollRect>().viewport.anchoredPosition.y > 16,
                "The confirmation action must reveal the loading sample with room below its text.");
            RequireTransform(root, "Information Sample Multiline").GetComponent<Button>().onClick.Invoke();
            Require(body.text.Contains("\n") && body.horizontalOverflow == HorizontalWrapMode.Wrap &&
                    !spinner.gameObject.activeSelf, "The message sample must support centered multiline text.");
            reset.onClick.Invoke();
            toggle.onClick.Invoke();
        }

        private static void VerifyTelephoneDialog(Transform window)
        {
            var title = RequireTransform(window.gameObject, "Dialog Title").GetComponent<Text>();
            var scroll = window.GetComponentInChildren<ScrollRect>();
            Require(window.gameObject.activeInHierarchy && title.text == "通话记录" &&
                    title.transform.parent == window && scroll.viewport.offsetMax.y < title.rectTransform.offsetMin.y,
                "The telephone dialog must place its title above the scrolling viewport.");
            var position = title.rectTransform.anchoredPosition;
            scroll.OnScroll(new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -2) });
            Require(scroll.verticalNormalizedPosition < 1 && title.rectTransform.anchoredPosition == position,
                "The telephone dialog title must stay in place while the body scrolls.");
            scroll.verticalNormalizedPosition = 1;

            var (untitled, untitledScroll) = LovePlusWindowFrame.CreateTelephoneDialog(window, title.font,
                "Untitled Dialog", Vector2.zero, contentHeight: 300);
            try
            {
                Require(FindTransform(untitled.gameObject, "Dialog Title") == null &&
                        untitledScroll.viewport.offsetMax.y > scroll.viewport.offsetMax.y,
                    "The untitled dialog must use the space normally occupied by the header.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(untitled.gameObject);
            }
        }

        private static void VerifyInventoryWindowCorners(LovePlusWindowFrame original, LovePlusWindowFrame rounded)
        {
            var populate = typeof(LovePlusWindowFrame).GetMethod("OnPopulateMesh", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(VertexHelper) }, null);
            foreach (var size in new[] { new Vector2(201, 205), new Vector2(160, 153) })
            {
                original.rectTransform.sizeDelta = rounded.rectTransform.sizeDelta = size;
                Canvas.ForceUpdateCanvases();
                var rect = rounded.rectTransform.rect;
                var corner = new Vector2(rect.xMin + 1, rect.yMax - 1);
                Require(Covers(original, corner) && !Covers(rounded, corner),
                    "Only the new inventory variant must cut away the top corner of the frame.");
                foreach (var frame in new[] { original, rounded })
                {
                    var pattern = frame.transform.Find("Inventory Pattern").GetComponent<LovePlusWindowFrame>();
                    Require(!Covers(frame, new Vector2(rect.xMin + 1, rect.yMin + 1)) &&
                            Covers(pattern, rect.center), "Both inventory windows must keep rounded bottoms and a filled pattern center.");
                    var patternCorner = new Vector2(rect.xMin + 4.9f, rect.yMax - 3.1f);
                    Require(Covers(pattern, patternCorner) == (frame == original),
                        "The pattern must follow its owner's top corner without leaking outside the rounded inner face.");
                }
            }
            original.rectTransform.sizeDelta = rounded.rectTransform.sizeDelta = new Vector2(201, 205);

            bool Covers(LovePlusWindowFrame graphic, Vector2 point)
            {
                using var mesh = new VertexHelper();
                populate.Invoke(graphic, new object[] { mesh });
                var vertices = new List<UIVertex>();
                mesh.GetUIVertexStream(vertices);
                for (var i = 0; i < vertices.Count; i += 3)
                {
                    Vector2 a = vertices[i].position, b = vertices[i + 1].position, c = vertices[i + 2].position;
                    var area = Cross(b - a, c - a);
                    if (Mathf.Abs(area) < .00001f) continue;
                    var u = Cross(b - point, c - point) / area;
                    var v = Cross(c - point, a - point) / area;
                    if (u >= 0 && v >= 0 && u + v <= 1) return true;
                }
                return false;
            }

            float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        private static void VerifyRoomWindowScroll(GameObject root, RectTransform window)
        {
            var scroll = window.GetComponentInChildren<ScrollRect>();
            var indicator = RequireTransform(window.gameObject, "Window Scrollbar").GetComponent<CanvasGroup>();
            Canvas.ForceUpdateCanvases();
            var track = (RectTransform)indicator.transform;
            Require(Mathf.Approximately(track.offsetMax.x, -6) && Mathf.Approximately(track.rect.width, 4) &&
                    track.offsetMin.x > scroll.viewport.offsetMax.x,
                "The scrollbar must sit near the inside of the frame, beside the menu content.");
            Require(indicator.alpha == 0 && Mathf.Approximately(scroll.verticalNormalizedPosition, 1) &&
                    scroll.viewport.GetComponent<RectMask2D>() != null,
                "The room menu must clip at the viewport and open at the top with its scrollbar hidden.");
            var wheel = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -2) };
            var initialPosition = scroll.content.anchoredPosition.y;
            scroll.OnScroll(wheel);
            Require(indicator.alpha == 1 && scroll.content.anchoredPosition.y > initialPosition,
                "Scrolling the room menu must move the rows and reveal the scrollbar.");
            scroll.GetType().GetMethod("UpdateIndicator", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(scroll, new object[] { Time.unscaledTimeAsDouble + 1 });
            Require(indicator.alpha == 0, "The scrollbar must hide after the menu stops moving.");

            var size = window.sizeDelta;
            var viewport = scroll.viewport.rect.size;
            var widthToggle = RequireTransform(root, "Toggle Room Window Width").GetComponent<Button>();
            var heightToggle = RequireTransform(root, "Toggle Room Window Height").GetComponent<Button>();
            widthToggle.onClick.Invoke();
            Require(window.sizeDelta.x < size.x && Mathf.Approximately(window.sizeDelta.y, size.y) &&
                    scroll.viewport.rect.width < viewport.x,
                "Changing window width must resize the viewport independently of height.");
            heightToggle.onClick.Invoke();
            Require(window.sizeDelta.y < size.y && scroll.viewport.rect.height < viewport.y && indicator.alpha == 0,
                "Changing window height must resize the viewport without revealing the scrollbar.");
            widthToggle.onClick.Invoke();
            heightToggle.onClick.Invoke();
            scroll.verticalNormalizedPosition = 1;
        }

        private static void AdvanceIconPreview(LovePlusIconMenuItem item)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(LovePlusIconMenuItem);
            type.GetField("animationStart", fields).SetValue(item, Time.unscaledTimeAsDouble - .9);
            type.GetMethod("Update", fields).Invoke(item, null);
        }

        private static Transform RequireTransform(GameObject root, string name)
        {
            var result = FindTransform(root, name);
            Require(result != null, $"UI object is missing: {name}");
            return result;
        }

        private static Transform FindTransform(GameObject root, string name) =>
            root.GetComponentsInChildren<Transform>(true)
                .SingleOrDefault(value => value.name == name);

        private static CanvasGroup CreateCanvasGroup(string name, Transform parent)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            root.transform.SetParent(parent, false);
            return root.GetComponent<CanvasGroup>();
        }

        private static void VerifyRoomClockSounds(Transform parent, Font font)
        {
            var root = new GameObject("Room Clock Test", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var sounds = new List<uint>();
            TimeSpan? applied = null;
            var syncCount = 0;
            var backCount = 0;
            root.AddComponent<LovePlusLoverTimeSettingsView>().Initialize(font, new DateTime(2026, 11, 23),
                value => applied = value, () => syncCount++, () => backCount++, sounds.Add);

            var touch = new PointerEventData(EventSystem.current) { pointerId = 1, button = PointerEventData.InputButton.Left };
            var hourUp = RequireTransform(root, "Hour Up").GetComponent<Button>();
            ExecuteEvents.Execute(hourUp.gameObject, touch, ExecuteEvents.pointerDownHandler);
            Require(sounds.SequenceEqual(new[] { 0x0100032du }) &&
                    RequireTransform(root, "Offset Hours").GetComponent<Text>().text == "01",
                "A clock arrow must adjust and play CLICK_ON before release.");
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var update = hourUp.GetType().GetMethod("Update", privateInstance);
            update.Invoke(hourUp, null);
            Require(sounds.Count == 1, "A clock arrow repeated before its initial delay.");
            hourUp.GetType().GetField("repeatAt", privateInstance).SetValue(hourUp, Time.unscaledTimeAsDouble - .01d);
            update.Invoke(hourUp, null);
            ExecuteEvents.Execute(hourUp.gameObject, touch, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(hourUp.gameObject, touch, ExecuteEvents.pointerClickHandler);
            Require(sounds.SequenceEqual(new[] { 0x0100032du, 0x0100032du }),
                "Repeating a clock adjustment must play one cue and pointer release must stay silent.");

            var minuteDown = RequireTransform(root, "Minute Down").GetComponent<Button>();
            ExecuteEvents.Execute(minuteDown.gameObject, touch, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(minuteDown.gameObject, touch, ExecuteEvents.pointerExitHandler);
            Require(sounds.Last() == 0x0100032eu, "A downward clock adjustment must play CLICK_OFF.");
            RequireTransform(root, "Confirm Time Adjustment").GetComponent<Button>().onClick.Invoke();
            RequireTransform(root, "Sync Phone Time").GetComponent<Button>().onClick.Invoke();
            RequireTransform(root, "Back Button").GetComponent<Button>().onClick.Invoke();
            Require(applied == new TimeSpan(2, 59, 0) && syncCount == 1 && backCount == 1 &&
                    sounds.Skip(3).SequenceEqual(new[] { 0x0100031au, 0x0100031au, 0x0100031bu }),
                "Clock confirm, synchronization and return must keep their callbacks and original selectors.");
        }

        private static void VerifyHighDefinitionSettingsPersistence()
        {
            var keys = new[]
            {
                "LovePlus.Settings.HighDefinitionAssets",
                "LovePlus.Settings.HighDefinitionBackgrounds",
                "LovePlus.Settings.HighDefinitionCg",
                "LovePlus.Settings.HighDefinitionUi",
                "LovePlus.Settings.HighDefinitionAll"
            };
            var hadValues = keys.Select(PlayerPrefs.HasKey).ToArray();
            var previousValues = keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
            try
            {
                foreach (var key in keys) PlayerPrefs.DeleteKey(key);
                var fresh = LovePlusGameSettingsStore.Load();
                Require(fresh.UseHighDefinitionBackgrounds && fresh.UseHighDefinitionCg,
                    "first launch must enable both picture quality options");
                var defaults = new LovePlusGameSettingsState();
                Require(defaults.UseHighDefinitionBackgrounds && defaults.UseHighDefinitionCg,
                    "new settings state must enable both picture quality options");
                defaults.UseHighDefinitionBackgrounds = false;
                defaults.UseHighDefinitionCg = false;
                defaults.ResetToDefaults();
                Require(defaults.UseHighDefinitionBackgrounds && defaults.UseHighDefinitionCg,
                    "reset must enable both picture quality options");
                PlayerPrefs.SetInt(keys[0], 0);
                var legacyOff = LovePlusGameSettingsStore.Load();
                Require(!legacyOff.UseHighDefinitionBackgrounds && !legacyOff.UseHighDefinitionCg,
                    "existing legacy HD preference must be preserved");
                PlayerPrefs.SetInt(keys[0], 1);
                PlayerPrefs.DeleteKey(keys[1]);
                PlayerPrefs.DeleteKey(keys[2]);
                var migrated = LovePlusGameSettingsStore.Load();
                Require(
                    migrated.UseHighDefinitionBackgrounds &&
                    migrated.UseHighDefinitionCg,
                    "legacy HD setting was not migrated to both independent settings");

                migrated.UseHighDefinitionBackgrounds = false;
                migrated.UseHighDefinitionCg = true;
                LovePlusGameSettingsStore.Save(migrated);
                var reloaded = LovePlusGameSettingsStore.Load();
                Require(
                    !reloaded.UseHighDefinitionBackgrounds &&
                    reloaded.UseHighDefinitionCg,
                    "independent HD settings were not persisted separately");
            }
            finally
            {
                for (var index = 0; index < keys.Length; index++)
                {
                    if (hadValues[index])
                    {
                        PlayerPrefs.SetInt(keys[index], previousValues[index]);
                    }
                    else
                    {
                        PlayerPrefs.DeleteKey(keys[index]);
                    }
                }
                PlayerPrefs.Save();
            }
        }

        private static void VerifyAboutPageAndBugReport(
            GameObject root,
            LovePlusGameSettingsOverlay overlay,
            LovePlusGameSettingsState settings)
        {
            var openedUrls = new List<string>();
            string copiedClipboard = null;
            var defaultDebugEnv = false;

            overlay.OpenExternalUrlHandler = openedUrls.Add;
            overlay.ClipboardWriteHandler = text => copiedClipboard = text;
            overlay.DefaultDebugEnvironmentProvider = () => defaultDebugEnv;
            settings.DebugModeOverride = null;

            // 1. Direct About button visibility on Sound Display (for Friend Room / Travel Home)
            overlay.Show(LovePlusGameSettingsHost.Myroom, null);
            var directAbout = RequireTransform(root, "Settings About Button").GetComponent<LovePlusTexturedButton>();
            Require(!directAbout.gameObject.activeSelf, "Direct About button must default to hidden unless requested.");
            overlay.SetDirectAboutEntryVisible(true);
            Require(directAbout.gameObject.activeSelf, "SetDirectAboutEntryVisible(true) did not show Settings About Button.");
            directAbout.onClick.Invoke();
            Require(overlay.IsAboutVisible, "Clicking Settings About Button did not open the About subpage.");
            overlay.Back();
            Require(!overlay.IsAboutVisible && overlay.IsVisible, "Back from subpage About should return to Sound Display.");

            // 2. Host-launched About subpage (from Title Options / Lover Settings Menu)
            var hostClosed = false;
            overlay.ShowAbout(LovePlusGameSettingsHost.Title, () => hostClosed = true);
            Require(overlay.IsAboutVisible, "ShowAbout did not display the About page.");
            var titleBar = RequireTransform(root, "About Title Bar").GetComponent<LovePlusTitleBar>();
            Require(titleBar != null && titleBar.Label.text == "关于", "About page must use LovePlusTitleBar.");
            Require(RequireTransform(root, "About Panel").GetComponent<LovePlusWindowFrame>() != null,
                "About page must use LovePlusWindowFrame.");
            Require(RequireTransform(root, "About Project Title").GetComponent<Text>().text == "nlpp-mobile",
                "About page project title must be nlpp-mobile.");
            foreach (var itemName in new[]
                     {
                         "About Version Item",
                         "About Debug Mode Item",
                         "About Experimental Item",
                         "About Open Repository",
                         "About Report Bug",
                         "About Credits Item",
                         "About Known Issues Item",
                         "About Disclaimer Item"
                     })
            {
                Require(RequireTransform(root, itemName).GetComponent<LovePlusOptionMenuItem>() != null,
                    $"About item '{itemName}' must use LovePlusOptionMenuItem.CreateDataPlate.");
            }
            var knownIssuesRect = (RectTransform)RequireTransform(root, "About Known Issues Item");
            var disclaimerRect = (RectTransform)RequireTransform(root, "About Disclaimer Item");
            Require(knownIssuesRect.anchoredPosition.y > disclaimerRect.anchoredPosition.y,
                "Known Issues item must be placed directly above Disclaimer item.");
            var versionText = RequireTransform(root, "About Version Value").GetComponent<Text>().text;
            Require(versionText == (string.IsNullOrWhiteSpace(Application.version) ? "1.0.0" : Application.version),
                "About page version item must reflect Application.version.");

            // 3. Debug Mode ON/OFF DataPlate defaults to OFF in Release, shows notice on OFF->ON, and toggles OFF without notice
            var debugItem = RequireTransform(root, "About Debug Mode Item").GetComponent<LovePlusOptionMenuItem>();
            var debugStatusText = RequireTransform(root, "About Debug Status Text").GetComponent<Text>();
            Require(!debugItem.Selected && debugStatusText.text == "OFF", "Release build must default Debug Mode to OFF.");
            debugItem.onClick.Invoke();
            Require(settings.DebugModeOverride == true && debugItem.Selected && debugStatusText.text == "ON",
                "Clicking Debug Mode DataPlate did not toggle ON.");
            Require(overlay.IsDebugNoticeDialogVisible &&
                RequireTransform(root, "About Debug Notice Dialog").GetComponent<LovePlusWindowFrame>() != null,
                "Enabling Debug Mode must display a TelephonePlus notice dialog.");
            var debugNoticeBody = RequireTransform(root, "Debug Notice Dialog Body").GetComponent<Text>().text;
            Require(debugNoticeBody.Contains("调试菜单") && debugNoticeBody.Contains("Friend/RT") && debugNoticeBody.Contains("调整时间"),
                "Debug Mode notice dialog text is missing required guidance.");
            RequireTransform(root, "About Debug Notice Confirm").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(!overlay.IsDebugNoticeDialogVisible, "Confirming Debug Mode notice did not dismiss the dialog.");
            debugItem.onClick.Invoke();
            Require(settings.DebugModeOverride == false && !debugItem.Selected && debugStatusText.text == "OFF" &&
                !overlay.IsDebugNoticeDialogVisible,
                "Clicking Debug Mode DataPlate OFF must disable without showing the enabled notice dialog.");

            // 4. Open-Source Repository item
            var repoItem = RequireTransform(root, "About Open Repository").GetComponent<LovePlusOptionMenuItem>();
            repoItem.onClick.Invoke();
            Require(openedUrls.Count == 1 && openedUrls[0] == LovePlusGameSettingsOverlay.GitHubRepositoryUrl,
                "Open Repository item did not open the GitHub repository URL.");

            // 5. Bug Report consent flow using TelephonePlus dialog
            openedUrls.Clear();
            copiedClipboard = null;
            LovePlusDiagnosticLogBuffer.Clear();
            var syntheticHomePath = "/" + "Users" + "/demo-tester/local-save.json";
            LovePlusDiagnosticLogBuffer.RecordEntry("LOVEPLUS_SMOKE_DIAGNOSTIC path=" + syntheticHomePath,
                "SampleFrame ()", LogType.Error);

            var bugItem = RequireTransform(root, "About Report Bug").GetComponent<LovePlusOptionMenuItem>();
            bugItem.onClick.Invoke();
            Require(overlay.IsBugReportDialogVisible && copiedClipboard == null && openedUrls.Count == 0,
                "Bug report must prompt confirmation via TelephonePlus dialog before copying or opening GitHub.");
            Require(RequireTransform(root, "About Bug Report Dialog").GetComponent<LovePlusWindowFrame>() != null,
                "Bug report dialog must use LovePlusWindowFrame (TelephonePlus).");

            RequireTransform(root, "About Bug Cancel").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(!overlay.IsBugReportDialogVisible && copiedClipboard == null && openedUrls.Count == 0,
                "Cancelling Bug Report confirmation must not copy to clipboard or open GitHub.");

            bugItem.onClick.Invoke();
            Require(overlay.IsBugReportDialogVisible, "Bug Report dialog did not reopen.");
            RequireTransform(root, "About Bug Confirm").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(!overlay.IsBugReportDialogVisible &&
                !string.IsNullOrEmpty(copiedClipboard) &&
                copiedClipboard.Contains(Application.version) &&
                copiedClipboard.Contains("LOVEPLUS_SMOKE_DIAGNOSTIC") &&
                !copiedClipboard.Contains("demo-tester") &&
                openedUrls.Count == 1 &&
                openedUrls[0] == LovePlusGameSettingsOverlay.GitHubBugReportUrl,
                "Confirming Bug Report did not copy sanitized diagnostics/logs and open GitHub issue URL.");

            // 6. Credits TelephonePlus scrollable multi-chip dialog backed by CONTRIBUTORS.md
            LovePlusKnownIssuesSync.SyncContributorsFromDocs();
            openedUrls.Clear();
            RequireTransform(root, "About Credits Item").GetComponent<LovePlusOptionMenuItem>().onClick.Invoke();
            var creditsDialog = RequireTransform(root, "About Credits Dialog");
            Require(overlay.IsCreditsDialogVisible &&
                creditsDialog.GetComponent<LovePlusWindowFrame>() != null &&
                creditsDialog.GetComponentInChildren<ScrollRect>() != null,
                "Credits dialog must open with a scrollable TelephonePlus frame.");
            var expectedContributors = LovePlusGameSettingsOverlay.ParseContributorsMarkdown(
                    System.IO.File.ReadAllText("CONTRIBUTORS.md"))
                .SelectMany(section => section.Names)
                .ToArray();
            Require(expectedContributors.Length >= 3, "CONTRIBUTORS.md must contain contributor names.");
            foreach (var name in expectedContributors)
            {
                Require(RequireTransform(root, "Credit Name " + name).GetComponent<Text>().text == name,
                    $"Credits dialog missing '{name}' from CONTRIBUTORS.md.");
            }
            var multiChipRows = creditsDialog.GetComponentsInChildren<Transform>(true)
                .Count(t => t.name.StartsWith("Credits Row ", StringComparison.Ordinal) && t.childCount >= 2);
            Require(multiChipRows >= 1, "Credits dialog must pack multiple contributor chips onto a single row.");
            RequireTransform(root, "About Credits GitHub").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(openedUrls.Count == 1 && openedUrls[0] == LovePlusGameSettingsOverlay.GitHubContributorsDocUrl,
                "Clicking GitHub button in Credits dialog must open CONTRIBUTORS.md on GitHub.");
            openedUrls.Clear();
            overlay.Back();
            Require(!overlay.IsCreditsDialogVisible && overlay.IsAboutVisible,
                "Back from Credits dialog must return to About page.");

            // 7. Known Issues TelephonePlus scrollable dialog backed by docs/known-issues.txt
            LovePlusKnownIssuesSync.SyncFromDocs();
            RequireTransform(root, "About Known Issues Item").GetComponent<LovePlusOptionMenuItem>().onClick.Invoke();
            Require(overlay.IsKnownIssuesDialogVisible &&
                RequireTransform(root, "About Known Issues Dialog").GetComponent<LovePlusWindowFrame>() != null &&
                RequireTransform(root, "About Known Issues Dialog").GetComponentInChildren<ScrollRect>() != null,
                "Known Issues dialog must open with a scrollable TelephonePlus frame.");
            var knownIssuesBody = RequireTransform(root, "Known Issues Dialog Body").GetComponent<Text>().text;
            var docsSourceFirstLine = System.IO.File.ReadAllLines("docs/known-issues.txt").First(l => !string.IsNullOrWhiteSpace(l)).Trim();
            Require(knownIssuesBody.Contains(docsSourceFirstLine) && knownIssuesBody.Contains("3DS"),
                "Known Issues dialog must read content from docs/known-issues.txt.");
            RequireTransform(root, "About Known Issues Close").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(!overlay.IsKnownIssuesDialogVisible && overlay.IsAboutVisible,
                "Closing Known Issues dialog must return to About page.");

            // 8. Disclaimer TelephonePlus scrollable dialog
            RequireTransform(root, "About Disclaimer Item").GetComponent<LovePlusOptionMenuItem>().onClick.Invoke();
            Require(overlay.IsDisclaimerDialogVisible &&
                RequireTransform(root, "About Disclaimer Dialog").GetComponent<LovePlusWindowFrame>() != null,
                "Disclaimer dialog must open with TelephonePlus frame.");
            var disclaimerTexts = RequireTransform(root, "About Disclaimer Dialog").GetComponentsInChildren<Text>(true);
            Require(disclaimerTexts.Any(t => t.text.Contains("KONAMI")) &&
                disclaimerTexts.Any(t => t.text.Contains("MIT")),
                "Disclaimer dialog must display copyright and license notice.");
            RequireTransform(root, "About Disclaimer Close").GetComponent<LovePlusStandardButton>().onClick.Invoke();
            Require(!overlay.IsDisclaimerDialogVisible && overlay.IsAboutVisible,
                "Closing Disclaimer dialog must return to About page.");

            RequireTransform(root, "About Back Button").GetComponent<Button>().onClick.Invoke();
            Require(!overlay.IsVisible && hostClosed, "Back from host-launched About page did not close overlay.");

            overlay.OpenExternalUrlHandler = null;
            overlay.ClipboardWriteHandler = null;
            overlay.DefaultDebugEnvironmentProvider = null;
            settings.DebugModeOverride = null;
        }

        private static void VerifyBootstrapDebugModeGating()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var host = new GameObject("Debug Mode Gating Host");
            host.SetActive(false);
            Canvas canvas = null;
            try
            {
                var bootstrap = host.AddComponent<LovePlusDemoBootstrap>();
                var type = typeof(LovePlusDemoBootstrap);
                var settingsState = new LovePlusGameSettingsState { DebugModeOverride = null };
                type.GetField("gameSettings", flags).SetValue(bootstrap, settingsState);
                type.GetField("uiFont", flags).SetValue(bootstrap,
                    LovePlus.Content.LovePlusResources.Load<Font>("LovePlusDemo/Fonts/NotoSansCJKjp-Regular") ??
                    Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

                var simulatedDebugBuild = false; // Simulate Release build first
                type.GetField("debugEnvironmentOverride", flags).SetValue(bootstrap, (Func<bool>)(() => simulatedDebugBuild));

                type.GetMethod("CreateCanvas", flags).Invoke(bootstrap, null);
                canvas = (Canvas)type.GetField("canvas", flags).GetValue(bootstrap);
                var titleRoot = new GameObject("Title Screen", typeof(RectTransform));
                titleRoot.transform.SetParent(canvas.transform, false);
                type.GetField("titleRoot", flags).SetValue(bootstrap, titleRoot);

                var overlay = host.AddComponent<LovePlusGameSettingsOverlay>();
                overlay.Initialize(canvas.transform,
                    (Font)type.GetField("uiFont", flags).GetValue(bootstrap),
                    settingsState,
                    _ => bootstrap.RefreshDebugFeatureAvailability());
                overlay.DefaultDebugEnvironmentProvider = () => simulatedDebugBuild;
                overlay.BugReportProvider = bootstrap.BuildApplicationBugReport;
                type.GetField("settingsOverlay", flags).SetValue(bootstrap, overlay);
                type.GetMethod("CreateTitleOptions", flags).Invoke(bootstrap, null);

                // Create a top bar HUD to verify Season Badge (date dialog) & Mode Friend Icon (RT/FRIEND dialog) gating
                var hudType = type.GetNestedType("ScenarioHudWidgets", BindingFlags.NonPublic);
                var hud = Activator.CreateInstance(hudType);
                var hudHost = new GameObject("HUD Test Host", typeof(RectTransform));
                hudHost.transform.SetParent(canvas.transform, false);
                object[] topBarArgs = { hudHost.transform, hud, "自　宅", null, null };
                type.GetMethod("CreateOriginalTopBar", flags).Invoke(bootstrap, topBarArgs);
                var hudList = (System.Collections.IList)type.GetField("scenarioHudInstances", flags).GetValue(bootstrap);
                hudList.Add(hud);
                bootstrap.RefreshDebugFeatureAvailability();

                var safeArea = (RectTransform)type.GetField("safeAreaRoot", flags).GetValue(bootstrap);
                var fpsRoot = safeArea.Find("Debug Frame Rate").gameObject;
                var titleDebugBtn = RequireTransform(titleRoot, "Title Debug Menu").gameObject;
                var titleAboutBtn = RequireTransform(titleRoot, "Title About").gameObject;
                var seasonBtn = RequireTransform(hudHost, "Season Badge").GetComponent<Button>();
                var modeBtn = RequireTransform(hudHost, "Mode Friend Icon").GetComponent<Button>();

                // Release default: all 4 debug features must be disabled, while About remains available
                Require(!bootstrap.IsDebugModeEnabled, "Release build must default IsDebugModeEnabled to false.");
                Require(!fpsRoot.activeSelf, "Release build must hide FPS overlay by default.");
                Require(!titleDebugBtn.activeSelf && titleAboutBtn.activeSelf,
                    "Release build must hide Title Debug Menu while keeping Title About visible.");
                Require(!seasonBtn.interactable && !modeBtn.interactable,
                    "Release build must disable HUD Season Badge and Mode Friend Icon debug buttons by default.");
                type.GetMethod("ShowTitleDebugMenu", flags).Invoke(bootstrap, null);
                Require(!overlay.IsVisible, "ShowTitleDebugMenu must be blocked when Debug Mode is disabled.");

                type.GetMethod("ShowLoverSettingsMenu", flags).Invoke(bootstrap, new object[] { false });
                var loverSettingsRoot = (GameObject)type.GetField("loverInventoryRoot", flags).GetValue(bootstrap);
                Require(loverSettingsRoot.GetComponentsInChildren<Button>(true).All(b => b.name != "Lover UI Debug Settings") &&
                        loverSettingsRoot.GetComponentsInChildren<Button>(true).Any(b => b.name == "Lover About Settings"),
                    "Release build Lover Settings Menu must omit Lover UI Debug Settings while keeping Lover About Settings.");

                // Turning Debug Mode ON in Release enables FPS, Debug Menu, and HUD debug triggers
                settingsState.DebugModeOverride = true;
                bootstrap.RefreshDebugFeatureAvailability();
                Require(bootstrap.IsDebugModeEnabled, "Enabling DebugModeOverride in Release must activate IsDebugModeEnabled.");
                Require(fpsRoot.activeSelf, "Enabling Debug Mode must immediately show FPS overlay.");
                Require(titleDebugBtn.activeSelf, "Enabling Debug Mode must immediately reveal Title Debug Menu.");
                Require(seasonBtn.interactable, "Enabling Debug Mode must immediately enable Season Badge clock trigger.");
                type.GetMethod("ShowLoverSettingsMenu", flags).Invoke(bootstrap, new object[] { false });
                loverSettingsRoot = (GameObject)type.GetField("loverInventoryRoot", flags).GetValue(bootstrap);
                Require(loverSettingsRoot.GetComponentsInChildren<Button>(true).Any(b => b.name == "Lover UI Debug Settings") &&
                        loverSettingsRoot.GetComponentsInChildren<Button>(true).Any(b => b.name == "Lover About Settings"),
                    "Enabling Debug Mode in Lover Settings Menu must reveal Lover UI Debug Settings alongside Lover About Settings.");
                type.GetMethod("ShowTitleDebugMenu", flags).Invoke(bootstrap, null);
                Require(overlay.IsVisible && RequireTransform(canvas.gameObject, "UI Debug Menu").gameObject.activeInHierarchy,
                    "Enabling Debug Mode must allow opening UI Debug Menu.");

                // Debug Menu FPS toggle controls FPS overlay independently while Debug Mode stays ON
                var fpsToggle = RequireTransform(canvas.gameObject, "Debug FPS Toggle").GetComponent<LovePlusOptionMenuItem>();
                Require(fpsToggle.Label.text == "FPS 显示：开启" && fpsToggle.Selected && fpsRoot.activeSelf,
                    "Debug Menu FPS toggle must default to enabled when Debug Mode is ON.");
                fpsToggle.onClick.Invoke();
                Require(!settingsState.ShowDebugFps && fpsToggle.Label.text == "FPS 显示：关闭" &&
                    !fpsToggle.Selected && !fpsRoot.activeSelf && bootstrap.IsDebugModeEnabled,
                    "Toggling FPS OFF in Debug Menu must hide FPS while keeping Debug Mode enabled.");
                fpsToggle.onClick.Invoke();
                Require(settingsState.ShowDebugFps && fpsToggle.Label.text == "FPS 显示：开启" &&
                    fpsToggle.Selected && fpsRoot.activeSelf,
                    "Toggling FPS ON in Debug Menu must restore FPS overlay.");

                // Debug Menu Gallery Unlock toggle defaults to OFF (even in Debug Mode) and controls live LovePlusEventGalleryUi
                var galleryCatalog = LovePlus.Scenario.LovePlusEventGalleryCatalog.LoadResource();
                var galleryProgress = new LovePlus.Scenario.LovePlusEventGalleryProgress(galleryCatalog);
                var galleryHost = new GameObject("Debug Gallery Verification Host", typeof(RectTransform));
                galleryHost.transform.SetParent(canvas.transform, false);
                var galleryUi = galleryHost.AddComponent<LovePlusEventGalleryUi>();
                var uiFont = LovePlusFonts.Current(LovePlusFontRole.Interface) ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                galleryUi.Initialize(galleryCatalog, galleryProgress, uiFont, _ => { }, () => { }, () => { });
                Require(!galleryUi.AllContentAvailable, "LovePlusEventGalleryUi.Initialize must default AllContentAvailable to false.");
                type.GetField("eventGalleryUi", flags).SetValue(bootstrap, galleryUi);

                galleryUi.SelectKind(LovePlus.Scenario.LovePlusEventGalleryKind.Memory);
                galleryUi.SelectGirl(0);
                galleryUi.AdvanceEntryListTransition(1f);
                Require(galleryUi.DisplayedEntries.Count == 0,
                    "With empty gallery progress and Debug Gallery Unlock OFF, Memory gallery must show 0 unlocked entries.");

                var galleryToggle = RequireTransform(canvas.gameObject, "Debug Gallery Unlock Toggle").GetComponent<LovePlusOptionMenuItem>();
                Require(!settingsState.DebugUnlockAllGallery && !bootstrap.IsDebugGalleryUnlockEnabled &&
                    galleryToggle.Label.text == "解锁图集：关闭" && !galleryToggle.Selected,
                    "Debug Menu Gallery Unlock toggle must default to OFF.");
                galleryToggle.onClick.Invoke();
                Require(settingsState.DebugUnlockAllGallery && bootstrap.IsDebugGalleryUnlockEnabled &&
                    galleryToggle.Label.text == "解锁图集：开启" && galleryToggle.Selected &&
                    galleryUi.AllContentAvailable && galleryUi.DisplayedEntries.Count == 81,
                    "Toggling Gallery Unlock ON in Debug Menu must unlock all gallery entries immediately.");
                settingsState.DebugModeOverride = false;
                bootstrap.RefreshDebugFeatureAvailability();
                Require(!bootstrap.IsDebugGalleryUnlockEnabled && !galleryUi.AllContentAvailable &&
                    galleryUi.DisplayedEntries.Count == 0,
                    "Disabling Debug Mode must immediately re-lock gallery entries.");
                settingsState.DebugModeOverride = true;
                bootstrap.RefreshDebugFeatureAvailability();
                Require(bootstrap.IsDebugGalleryUnlockEnabled && galleryUi.AllContentAvailable &&
                    galleryUi.DisplayedEntries.Count == 81,
                    "Re-enabling Debug Mode must restore Debug Gallery Unlock when toggle is ON.");
                galleryToggle.onClick.Invoke();
                Require(!settingsState.DebugUnlockAllGallery && !bootstrap.IsDebugGalleryUnlockEnabled &&
                    galleryToggle.Label.text == "解锁图集：关闭" && !galleryToggle.Selected &&
                    !galleryUi.AllContentAvailable && galleryUi.DisplayedEntries.Count == 0 &&
                    galleryProgress.CaptureSnapshot().unlocked.Length == 0,
                    "Toggling Gallery Unlock OFF must restore real locked state without mutating real gallery progress.");
                UnityEngine.Object.DestroyImmediate(galleryHost);
                type.GetField("eventGalleryUi", flags).SetValue(bootstrap, null);
                overlay.HideImmediately();

                // Debug build default: DebugModeOverride == null defaults to enabled
                settingsState.DebugModeOverride = null;
                simulatedDebugBuild = true;
                bootstrap.RefreshDebugFeatureAvailability();
                Require(bootstrap.IsDebugModeEnabled && fpsRoot.activeSelf && titleDebugBtn.activeSelf && seasonBtn.interactable,
                    "Debug build must enable FPS, Debug Menu, and HUD debug triggers by default.");

                var fullReport = bootstrap.BuildApplicationBugReport();
                Require(fullReport.Contains("LovePlus Unity Bug 诊断报告") &&
                        fullReport.Contains("当前上下文与存档信息") &&
                        fullReport.Contains("最新运行日志"),
                    "Bootstrap bug report must include device header, context section, and recent logs.");
            }
            finally
            {
                if (canvas != null) UnityEngine.Object.DestroyImmediate(canvas.gameObject);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(
                    "Game settings overlay smoke failed: " + message);
            }
        }
    }
}
