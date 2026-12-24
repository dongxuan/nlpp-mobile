#if UNITY_ANDROID || UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        internal LovePlusPresentationDocument LabDatabase;
        private GameObject labPage, labStage, labActor;
        private RawImage labImage;
        private Material labDisplay;
        private Camera labCamera;
        private RenderTexture labTexture;
        private Text labStats, labStatus;
        private LovePlusTexturedButton labAngle, labZoom, labAA;
        private readonly LovePlusTexturedButton[] labGirls = new LovePlusTexturedButton[3];
        private readonly LovePlusTexturedButton[] labModes = new LovePlusTexturedButton[10];
        private readonly LovePlusTexturedButton[] labOptions = new LovePlusTexturedButton[4];
        private static readonly string[] LabKeys = { "_LovePlusFastCharacters", "_LovePlusFastBackgrounds",
            "_LovePlusNearestMip", "_LovePlusSkipSpecular", DiagnosticKey, "_LovePlusHairQuality" };
        private readonly float[] labSaved = new float[LabKeys.Length];
        private LovePlusTexturedButton labHair, labDye;
        private int previewQuality, previewTint;
        private readonly HashSet<Material> previewHair = new HashSet<Material>();
        private static readonly string[] TintNames = { "原色", "栗棕", "酒红", "靛蓝", "浅金" };
        private static readonly Color32[] TintColors =
        {
            default, new Color32(106,58,30,255), new Color32(127,29,56,255),
            new Color32(36,53,150,255), new Color32(184,148,79,255)
        };

        private int labGirl, labRotation, labDistance, labScale, labSamples, labFrames;
        private double labStart;
        private bool labRunning;

        private bool framingPreview;
        private int labFramingRevision;
        private LovePlusTexturedButton interactionCamera, gestureCamera;

        private void RefreshCameraSwitches()
        {
            interactionCamera.Label.text = "亲密互动用原版镜头　" + (interactionCamera.Selected ? "开" : "关");
            gestureCamera.Label.text = "三指触屏重置并保存镜头　" + (gestureCamera.Selected ? "开" : "关");
        }
        private RectTransform labHeader, labFooter, framingHeader, framingFooter;
        private Slider framingHeight, framingDistance;
        private Text heightLabel, distanceLabel, framingStatus;

        private void ExitLab()
        {
            if (framingPreview) CloseSubpage();
            else OpenTools();
        }

        private void RefreshFraming()
        {
            heightLabel.text = $"人物高度  {framingHeight.value:+0;-0;0}%";
            distanceLabel.text = $"镜头距离  {framingDistance.value:0}%";
            FrameLab();
        }

        private void PreparePreview()
        {
            labHeader.gameObject.SetActive(!framingPreview);
            labFooter.gameObject.SetActive(!framingPreview);
            framingHeader.gameObject.SetActive(framingPreview);
            framingFooter.gameObject.SetActive(framingPreview);
            var rect = labImage.rectTransform;
            rect.offsetMin = new Vector2(0, framingPreview ? 104 : 0);
            rect.offsetMax = new Vector2(0, framingPreview ? -94 : 0);
            if (!framingPreview) return;
            interactionCamera.Selected = settings.OriginalCameraForInteraction;
            gestureCamera.Selected = settings.OriginalCameraOnThreeFingers;
            RefreshCameraSwitches();
            framingHeight.SetValueWithoutNotify(settings.CharacterHeightPercent);
            framingDistance.SetValueWithoutNotify(settings.CameraDistancePercent);
            RefreshFraming();
        }

        private void BuildLab()
        {
            labPage = CreateRectObject("Live Lab", overlayRoot.transform);
            Stretch((RectTransform)labPage.transform);
            labPage.AddComponent<Image>().color = new Color32(193, 217, 229, 255);
            labImage = CreateRectObject("Live Portrait", labPage.transform).AddComponent<RawImage>();
            Stretch(labImage.rectTransform);
            labImage.raycastTarget = false;
            var area = (RectTransform)CreateRectObject("Lab Safe", labPage.transform).transform;
            Stretch(area);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            RectTransform Bar(string id, float anchor, float h)
            {
                var bar = (RectTransform)CreateRectObject(id, area).transform;
                bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(.5f, anchor);
                bar.anchoredPosition = Vector2.zero;
                bar.sizeDelta = new Vector2(238, h);
                bar.gameObject.AddComponent<Image>().color = new Color32(248, 253, 255, 240);
                return bar;
            }
            var top = labHeader = Bar("Lab Header", 1, 100);
            var bottom = labFooter = Bar("Lab Footer", 0, 144);
            LovePlusTexturedButton Key(RectTransform bar, string name, string text, float x, float y,
                float width, Action action) => LovePlusTexturedButton.Create(bar, font, "Lab " + name, text,
                    new Vector2(x,y), new Vector2(width,23), action, fontSize:10);
            labStats = SettingsLabel(top, "Lab FPS", "", 11, new Vector2(0, 38),
                new Vector2(234, 22), TextAnchor.MiddleCenter);
            for (int i = 0; i < 3; i++)
            {
                int id = i;
                labGirls[i] = Key(top, "Girl " + i, new[]{"爱花","凛子","宁宁"}[i],
                    -87 + i * 58, -5, 54, () => LoadLabGirl(id));
            }
            Key(top, "Exit", "退出", 87, -5, 54, ExitLab);
            labHair = Key(top, "Hair", "头发 · 原版", -58, -33, 112, () =>
            {
                previewQuality = (previewQuality + 1) % HairModes.Length;
                Shader.SetGlobalFloat("_LovePlusHairQuality", previewQuality);
                SetLabTest(0);
            });
            labDye = Key(top, "Dye", "试色 · 原色", 58, -33, 112, () =>
            {
                previewTint = (previewTint + 1) % TintNames.Length;
                ApplyPreviewTint();
                SetLabTest(0);
            });
            labStatus = SettingsLabel(bottom, "Lab Status", "", 10, new Vector2(0,60),
                new Vector2(234,20), TextAnchor.MiddleCenter);
            for (int i = 0; i < 6; i++)
            {
                int id = i;
                labModes[i] = Key(bottom, "Test " + i, new[]{"正常","眼睛","面部","头发","高光","混合"}[i],
                    -97.5f + i*39, 38, 37, () => SetLabTest(id));
            }
            labTiming = SettingsLabel(top, "Lab Times", "CPU --   GPU --", 9, new Vector2(0,19),
                new Vector2(234,16), TextAnchor.MiddleCenter);
            for (int i = 0; i < 4; i++)
            {
                int id = i + 6;
                labModes[id] = Key(bottom, "Test " + id, new[]{"纯色","仅头发","去头发","热力图"}[i],
                    -87 + i*58, 11, 54, () => SetLabTest(id));
            }
            for (int i = 0; i < 4; i++)
            {
                int id = i;
                labOptions[i] = Key(bottom, "Option " + i, new[]{"人物","背景","过滤","简光"}[i],
                    -87 + i*58, -16, 54, () =>
                    {
                        Shader.SetGlobalFloat(LabKeys[id], Shader.GetGlobalFloat(LabKeys[id]) == 0 ? 1 : 0);
                        UpdateLabControls();
                    });
            }
            labAngle = Key(bottom, "Angle", "正面", -91, -43, 49, () => { labRotation = (labRotation+1)%3; FrameLab(); });
            labZoom = Key(bottom, "Zoom", "近景", -39, -43, 49, () => { labDistance = (labDistance+1)%3; FrameLab(); });
            Key(bottom, "Down", "-", 2, -43, 29, () => { labScale = Mathf.Max(50,labScale-5); ResizeLab(); });
            Key(bottom, "Up", "+", 34, -43, 29, () => { labScale = Mathf.Min(100,labScale+5); ResizeLab(); });
            labAA = Key(bottom, "AA", "AA 关", 84, -43, 61, () =>
            {
                labSamples = labSamples == 1 ? 2 : labSamples == 2 ? 4 : 1;
                ResizeLab();
            });
            framingHeader = Bar("Framing Header", 1, 94);
            framingFooter = Bar("Framing Footer", 0, 104);
            for (int i = 0; i < 3; i++)
            {
                int id = i;
                Key(framingHeader, "Preview Girl " + i, new[]{"爱花","凛子","宁宁"}[i],
                    -87 + i * 58, 29, 54, () => LoadLabGirl(id));
            }
            Key(framingHeader, "Finish", "完成", 87, 29, 54, ExitLab);
            interactionCamera = Key(framingHeader, "Interaction Camera", "", 0, 0, 226, () =>
            {
                interactionCamera.Selected = !interactionCamera.Selected;
                RefreshCameraSwitches();
            });
            gestureCamera = Key(framingHeader, "Gesture Camera", "", 0, -29, 226, () =>
            {
                gestureCamera.Selected = !gestureCamera.Selected;
                RefreshCameraSwitches();
            });
            framingStatus = SettingsLabel(framingFooter, "Preview Status", "", 10,
                new Vector2(0, 41), new Vector2(232, 18), TextAnchor.MiddleCenter);
            Slider Control(string id, int y, int min, int max, out Text label)
            {
                label = SettingsLabel(framingFooter, id + " Label", "", 10, new Vector2(-63, y),
                    new Vector2(96, 22), TextAnchor.MiddleLeft);
                var slider = CreateSoundDisplaySlider(framingFooter, id, y, max);
                slider.minValue = min;
                slider.wholeNumbers = true;
                slider.onValueChanged.AddListener(_ => RefreshFraming());
                return slider;
            }
            framingHeight = Control("Character Height", 20, -LovePlusCharacterFraming.HeightLimit,
                LovePlusCharacterFraming.HeightLimit, out heightLabel);
            framingDistance = Control("Camera Distance", -5, LovePlusCharacterFraming.Near,
                LovePlusCharacterFraming.Far, out distanceLabel);
            Key(framingFooter, "Reset Framing", "恢复默认", 59, -33, 104, () =>
            {
                interactionCamera.Selected = gestureCamera.Selected = true;
                RefreshCameraSwitches();
                framingHeight.SetValueWithoutNotify(0);
                framingDistance.SetValueWithoutNotify(100);
                RefreshFraming();
            });
            Key(framingFooter, "Preview Zoom", "切换景别", -59, -33, 104, () =>
            {
                labDistance = (labDistance + 1) % 3;
                FrameLab();
            });
            labPage.SetActive(false);
        }

        private void StartLab()
        {
            for (int i=0;i<LabKeys.Length;i++) labSaved[i] = Shader.GetGlobalFloat(LabKeys[i]);
            labRunning = true;
            labDisplay = new Material(LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/LiveLabDisplay"));
            labImage.material = labDisplay;
            Shader.SetGlobalFloat(DiagnosticKey, 0);
            previewQuality = settings.HairQuality;
            previewTint = 0;
            Shader.SetGlobalFloat("_LovePlusHairQuality", previewQuality);
            labScale = settings.ResolutionPercent;
            labSamples = settings.WorldSamples;
            labDistance = labRotation = 0;
            PreparePreview();
            if (framingPreview) labDistance = 1;
            labStage = new GameObject("Live Preview Stage");
            labStage.transform.position = new Vector3(100,0,0);
            labCamera = labStage.AddComponent<Camera>();
            labCamera.cullingMask = 1 << 31;
            labCamera.clearFlags = CameraClearFlags.SolidColor;
            labCamera.backgroundColor = new Color32(190,218,233,255);
            labCamera.allowHDR = false;
            labCamera.orthographic = true;
            labCamera.nearClipPlane = .01f;
            labCamera.farClipPlane = 10f;
            labCamera.enabled = false;
            ResizeLab();
            LoadLabGirl(1);
        }

        private void ResizeLab()
        {
            int width = Mathf.Max(2,Mathf.RoundToInt(Screen.width * labScale / 100f));
            int height = Mathf.Max(2,Mathf.RoundToInt(Screen.height * labScale / 100f));
#if UNITY_EDITOR
            if (!Application.isPlaying) { width = 720 * labScale / 100; height = 1600 * labScale / 100; }
#endif
            var desc = new RenderTextureDescriptor(width,height,RenderTextureFormat.Default,24);
            desc.msaaSamples = LovePlusWorldResolution.SupportedSamples(desc, labSamples);
            var next = new RenderTexture(desc) { name="Lab Portrait", filterMode=FilterMode.Bilinear };
            if (!next.Create())
            {
                DisposeLabObject(next);
                labStatus.text = "显存不足，请降低分辨率";
                return;
            }
            Debug.Log($"Preview MSAA {SystemInfo.graphicsDeviceType} requested={labSamples} supported={desc.msaaSamples} texture={next.antiAliasing}");
            var old = labTexture;
            labImage.texture = labCamera.targetTexture = labTexture = next;
            labCamera.aspect = 1f * width / height;
            labCamera.allowMSAA = next.antiAliasing > 1;
            labCamera.enabled = true;
            if (old != null) { old.Release(); DisposeLabObject(old); }
            UpdateLabControls();
        }

        private int labVersion;
        private void LoadLabGirl(int id)
        {
            int version = ++labVersion;
            labStatus.text = "正在加载人物…";
            framingStatus.text = labStatus.text;
            var request = LovePlusResources.LoadAsync<GameObject>(LovePlusDemoBootstrap.OpeningCharacterResources[id]);
            request.completed += result =>
            {
                if (this == null || !labRunning || version != labVersion) return;
                InstallLabGirl(id, result.asset as GameObject);
            };
        }

        private void InstallLabGirl(int id, GameObject prefab)
        {
            var next = new GameObject("Live Actor");
            try
            {
                next.transform.position = new Vector3(100,0,4);
                next.AddComponent<LovePlusNativePresentationSpace>();
                var motion = next.AddComponent<LovePlusCharacterPresentationController>();
                motion.MotionCharacterAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)id);
                var avatar = next.AddComponent<LovePlusCharacterAvatarController>();
                avatar.Initialize(motion, LovePlusDemoBootstrap.ApplyOriginalUnlitMaterials);
                string path = LovePlusDemoBootstrap.OpeningCharacterResources[id];
                if (prefab == null || !avatar.LoadBaseVisual(prefab, path, LovePlusResources.LoadAll<AnimationClip>(path)))
                    throw new InvalidOperationException("Missing preview model " + path);
                if (LabDatabase == null)
                    LabDatabase = LovePlusPresentationDocument.FromJson(LovePlusResources.Load<TextAsset>(
                        "LovePlusDemo/Runtime/unity_presentation_v3").text);
                motion.SetDatabase(LabDatabase);
                motion.RequestMotion(1, false, new uint[] { 0, 1 });
                motion.TickNativePresentation(0);
                motion.TickNativePresentation(.05f);
                foreach (var child in next.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 31;
                RestoreDraws();
                DisposeLabObject(labActor);
                labActor = next;
                labGirl = id;
                foreach (var renderer in next.GetComponentsInChildren<Renderer>(true))
                    if (renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.forceRenderingOff)
                        labDraws.Add((renderer, renderer.sharedMaterials));
                foreach (var draw in labDraws)
                foreach (var material in draw.originals)
                {
                    if (material == null ||
                        !material.HasProperty("_LovePlusFastTev") || material.GetFloat("_LovePlusFastTev") != 5) continue;
                    previewHair.Add(material);
                }
                ApplyPreviewTint();
                SetLabTest(labTest);
                FrameLab();
            }
            catch (Exception ex)
            {
                DisposeLabObject(next);
                Debug.LogException(ex);
                labStatus.text = "人物加载失败，请检查资源包";
                framingStatus.text = labStatus.text;
            }
        }

        private void ApplyPreviewTint()
        {
            // The isolated prefab has black placeholder constants until a fashion state is applied.
            // Only touch the preview's owned hair materials, never the active gameplay character.
            Color tint = previewTint == 0
                ? LovePlusDemoBootstrap.DefaultOriginalHairColor("mrn"[labGirl])
                : (Color)TintColors[previewTint];
            foreach (var material in previewHair)
            {
                LovePlusNativeMaterialState.ApplyConstant1(material, tint);
                if (material.HasProperty("_HairColor")) material.SetColor("_HairColor", tint);
            }
        }

        private void FrameLab()
        {
            labFramingRevision = LovePlusCharacterFraming.Revision;
            if (labActor == null) return;
            labActor.transform.rotation = Quaternion.Euler(0,180 + labRotation*45,0);
            var size = new[]{.43f,.78f,1.36f}[labDistance];
            var center = new Vector3(100,new[]{1.31f,1.07f,.65f}[labDistance],0);
            if (framingPreview)
            {
                LovePlusCharacterFraming.Orthographic(labCamera, size, center,
                    (int)framingHeight.value, (int)framingDistance.value);
                var girl = new[]{"爱花","凛子","宁宁"}[labGirl];
                var shot = new[]{"近景","半身","全身"}[labDistance];
                framingStatus.text = $"{girl} · {shot}预览    向右上移 / 拉远";
            }
            else LovePlusCharacterFraming.Orthographic(labCamera, size, center);
            labAngle.Label.text = new[]{"正面","斜侧","侧面"}[labRotation];
            labZoom.Label.text = new[]{"近景","半身","全身"}[labDistance];
            UpdateLabControls();
        }

        private void UpdateLabControls()
        {
            int test = labTest;
            labHair.Label.text = "头发 · " + HairModes[previewQuality] + " ›";
            labDye.Label.text = "试色 · " + TintNames[previewTint] + " ›";
            labDye.Selected = previewTint != 0;
            labHair.Selected = previewQuality != 0;
            for (int i=0;i<3;i++) labGirls[i].Selected = labGirl==i;
            for (int i=0;i<10;i++) labModes[i].Selected = test==i;
            for (int i=0;i<4;i++) labOptions[i].Selected = Shader.GetGlobalFloat(LabKeys[i]) != 0;
            labAA.Label.text = labSamples == 1 ? "AA 关" : $"AA {labSamples}×";
            string title = new[]{"正常","T1 简化眼睛","T2 隐藏面部叠加","T3 简化头发",
                labOptions[3].Selected ? "T4 恢复高光" : "T4 跳过高光","T5 跳过混合",
                "T6 纯色","T7 仅头发","T8 隐藏头发","T9 几何重叠"}[test];
            labStatus.text = $"{title} · 匹配 {labHits} 个材质";
            if (test == 0) labStatus.text = $"正常渲染 · 头发可优化 {previewHair.Count} 个材质";
            if (test == 9) labStatus.text = $"T9 · {labHits}材质  蓝1 绿2–3 黄4–7 红8+";
            labTiming.text = "CPU --   GPU --";
            labStats.text = $"-- FPS   {labScale}%";
            labFrames = 0;
            labStart = Time.realtimeSinceStartupAsDouble;
        }

        private Text labTiming;
        private readonly FrameTiming[] labTimes = new FrameTiming[8];
        private int labTest, labHits;
        private readonly List<(Renderer renderer, Material[] originals)> labDraws =
            new List<(Renderer, Material[])>();
        private readonly Dictionary<int, Material> labProbes = new Dictionary<int, Material>();

        private void RestoreDraws()
        {
            foreach (var draw in labDraws)
            {
                if (draw.renderer == null) continue;
                draw.renderer.sharedMaterials = draw.originals;
                draw.renderer.forceRenderingOff = false;
            }
            labDraws.Clear();
            previewHair.Clear();
            foreach (var probe in labProbes.Values) DisposeLabObject(probe);
            labProbes.Clear();
        }

        private Material Probe(int cull, bool heat)
        {
            int key = cull + (heat ? 4 : 0);
            if (labProbes.TryGetValue(key, out var probe)) return probe;
            probe = new Material(LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/LiveLabHeat"));
            probe.SetFloat("_NativeCull", cull);
            if (!heat)
            {
                probe.SetFloat("_Write", 1);
                probe.SetFloat("_Compare", 4);
                probe.SetFloat("_Dst", 0);
                probe.SetVector("_Tint", new Vector4(.15f,.32f,.55f,1));
            }
            labProbes.Add(key, probe);
            return probe;
        }

        private void SetLabTest(int id)
        {
            labTest = id;
            Shader.SetGlobalFloat(DiagnosticKey, id <= 5 ? id : 0);
            labCamera.backgroundColor = id == 9 ? Color.black : (Color)new Color32(190,218,233,255);
            labDisplay.SetFloat("_Heat", id == 9 ? 1 : 0);
            var hits = new HashSet<Material>();
            foreach (var draw in labDraws)
            {
                var slots = (Material[])draw.originals.Clone();
                bool visible = false;
                for (int i=0; i<slots.Length; i++)
                {
                    var m = slots[i];
                    if (m == null) continue;
                    int role = m.HasProperty("_DiagnosticRole") ? (int)m.GetFloat("_DiagnosticRole") :
                        m.shader.name == "LovePlus/Character Unlit Hair" ? 3 :
                        m.shader.name == "LovePlus/Character Unlit Eye" ? 1 :
                        m.shader.name == "LovePlus/Character Unlit Face Overlay" ? 2 : 0;
                    bool match = id == 0 || id == 6 || id == 9 ||
                        (id <= 3 && id == role) || ((id == 7 || id == 8) && role == 3) ||
                        (id == 4 && m.HasProperty("_NativeLighting") && m.GetFloat("_NativeLighting") != 0) ||
                        (id == 5 && m.HasProperty("_NativeTevCount") && m.GetInt("_NativeTevCount") > 0);
                    if (match) hits.Add(m);
                    if ((id == 7 && role != 3) || (id == 8 && role == 3)) slots[i] = null;
                    else if (id == 6 || id == 9)
                        slots[i] = Probe(m.HasProperty("_NativeCull") ? (int)m.GetFloat("_NativeCull") : 0, id == 9);
                    if (slots[i] != null) visible = true;
                }
                draw.renderer.forceRenderingOff = !visible;
                draw.renderer.sharedMaterials = slots;
            }
            labHits = hits.Count;
            UpdateLabControls();
        }

        internal bool HandlePreviewCameraGesture()
        {
            if (!framingPreview || !labRunning) return false;
            if (!gestureCamera.Selected) return true;
            framingHeight.SetValueWithoutNotify(0);
            framingDistance.SetValueWithoutNotify(100);
            RefreshFraming();
            settings.OriginalCameraOnThreeFingers = true;
            settings.ResetCameraByGesture();
            CommitChange();
            framingStatus.text = "已恢复并保存原版镜头";
            return true;
        }

        private void TickLab()
        {
            if (labTexture == null) return;
            if (!framingPreview && labFramingRevision != LovePlusCharacterFraming.Revision) FrameLab();
            if (framingPreview)
            {
                var rect = labImage.rectTransform.rect;
                if (rect.height > 0 && rect.width > 0) labCamera.aspect = rect.width / rect.height;
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            bool timing = FrameTimingManager.IsFeatureEnabled();
            if (timing) FrameTimingManager.CaptureFrameTimings();
            labFrames++;
            if (now-labStart < 1) return;
            int count = timing ? (int)FrameTimingManager.GetLatestTimings((uint)labTimes.Length, labTimes) : 0;
            double cpu = 0, gpu = 0;
            int nc = 0, ng = 0;
            for (int i=0; i<count; i++)
            {
                if (labTimes[i].cpuFrameTime > 0) { cpu += labTimes[i].cpuFrameTime; nc++; }
                if (labTimes[i].gpuFrameTime > 0) { gpu += labTimes[i].gpuFrameTime; ng++; }
            }
            string Ms(double sum, int n) => n > 0 ? (sum/n).ToString("F1") + " ms" : "--";
            labTiming.text = $"CPU {Ms(cpu,nc)}    GPU {Ms(gpu,ng)}";
            labStats.text = $"{labFrames/(now-labStart):F0} FPS   {labScale}%   {labTexture.width}×{labTexture.height}   {LovePlusWorldResolution.SampleLabel(labSamples, labTexture.antiAliasing)}";
            labFrames = 0;
            labStart = now;
        }

        private static void DisposeLabObject(UnityEngine.Object item)
        {
            if (item == null) return;
            if (item is GameObject go) go.SetActive(false);
            if (Application.isPlaying) Destroy(item); else DestroyImmediate(item);
        }

        private void StopLab()
        {
            if (!labRunning) return;
            RestoreDraws();
            labTest = labHits = 0;
            labRunning = false;
            labVersion++;
            for (int i=0;i<LabKeys.Length;i++) Shader.SetGlobalFloat(LabKeys[i], labSaved[i]);
            if (labCamera != null) labCamera.targetTexture = null;
            if (labImage != null) labImage.texture = null;
            if (labImage != null) labImage.material = null;
            DisposeLabObject(labDisplay);
            DisposeLabObject(labStage);
            DisposeLabObject(labActor);
            labStage = labActor = null;
            if (labTexture != null) { labTexture.Release(); DisposeLabObject(labTexture); labTexture = null; }
            if (framingPreview)
            {
                framingPreview = false;
                // Commit pending edits on exit, including the system Back button.
                settings.OriginalCameraForInteraction = interactionCamera.Selected;
                settings.OriginalCameraOnThreeFingers = gestureCamera.Selected;
                settings.CharacterHeightPercent = (int)framingHeight.value;
                settings.CameraDistancePercent = (int)framingDistance.value;
                CommitChange();
            }
            if (diagnosticPage != null) RefreshDiagnostics();
        }
    }
}
#endif
