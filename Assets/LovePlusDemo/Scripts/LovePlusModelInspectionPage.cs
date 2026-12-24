using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Lightweight viewer for the three resource-baseline character composites,
    /// original four-season object replays, explicit hair commands, and the
    /// independently recovered code.bin role descriptor fallback.
    /// </summary>
    public sealed class LovePlusModelInspectionPage : MonoBehaviour
    {
        private static readonly Color Paper =
            new Color(0.965f, 0.995f, 0.995f, 0.96f);
        private static readonly Color Ink =
            new Color(0.18f, 0.27f, 0.29f);
        private static readonly Color Mint =
            new Color(0.48f, 0.87f, 0.83f);
        private static readonly string[] CharacterLabels =
            { "爱花", "凛子", "宁宁" };
        private static readonly string[] AppearanceModeLabels =
            { "画面对照", "春", "夏", "秋", "冬", "发型指令", "原生回退" };
        private static readonly string[] SeasonLabels =
            { "春", "夏", "秋", "冬" };
        private const int ExplicitHairCommandMode = 4;
        private const int RoleDefaultDescriptorMode = 5;
        private const uint ExplicitHairCommandFieldOne = 6;

        private readonly Button[] characterButtons = new Button[3];
        private readonly Button[] appearanceModeButtons = new Button[7];
        private readonly Dictionary<string, ScenarioIrDocument>
            openingScenarioDocuments =
                new Dictionary<string, ScenarioIrDocument>(
                    StringComparer.Ordinal);
        private Font font;
        private Camera worldCamera;
        private LovePlusCharacterAvatarController avatar;
        private LovePlusFashionDocument fashionDatabase;
        private LovePlusFashionPresentationController replayFashion;
        private LovePlusExternalModelCommandSession externalSession;
        private GameObject characterRoot;
        private Transform rotationRoot;
        private Func<int, GameObject> selectCharacter;
        private Action close;
        private RectTransform gestureViewport;
        private RectTransform selectionPanel;
        private RectTransform fashionTracePanel;
        private Text appearanceText;
        private Text selectionMenuText;
        private Text fashionTraceText;
        private Button fullBodyButton;
        private Button faceButton;
        private Bounds wholeBodyBounds;
        private Bounds faceBounds;
        private bool hasBounds;
        private bool faceFocus;
        private int selectedGirl;
        private int selectedSeason = -1;
        private int appearanceLoadGeneration;
        private string localAppearanceStatus;
        private LovePlusFashionObjectReplayTrace activeFashionTrace;
        private float yawDegrees;
        private float zoomMultiplier = 1f;
        private float previousPinchDistance;
        private Rect cameraRectBeforeInspection;
        private bool hasCameraRectBeforeInspection;
        private int inspectionViewportScreenWidth = -1;
        private int inspectionViewportScreenHeight = -1;
        private Rect inspectionViewportSafeArea;

        public bool IsVisible => gameObject.activeSelf;
        public int SelectedGirl => selectedGirl;
        public int SelectedSeason => selectedSeason;
        public bool IsFaceFocus => faceFocus;
        public float YawDegrees => yawDegrees;
        public float ZoomMultiplier => zoomMultiplier;
        public string AppearanceSummary => appearanceText?.text ?? string.Empty;
        public string FashionTraceSummary =>
            fashionTraceText?.text ?? string.Empty;
        public int FashionTraceCommandCount =>
            activeFashionTrace?.Commands.Count ?? 0;
        public bool IsSelectionMenuVisible =>
            selectionPanel != null && selectionPanel.gameObject.activeSelf;
        public bool IsFashionTraceVisible =>
            fashionTracePanel != null &&
            fashionTracePanel.gameObject.activeSelf;

        public void Initialize(
            Font uiFont,
            Camera characterCamera,
            LovePlusCharacterAvatarController avatarController,
            LovePlusFashionDocument fashionDocument,
            GameObject characterSceneRoot,
            Func<int, GameObject> characterSelector,
            Action closeAction)
        {
            font = uiFont ?? throw new ArgumentNullException(nameof(uiFont));
            worldCamera = characterCamera ??
                throw new ArgumentNullException(nameof(characterCamera));
            avatar = avatarController ??
                throw new ArgumentNullException(nameof(avatarController));
            fashionDatabase = fashionDocument ??
                throw new ArgumentNullException(nameof(fashionDocument));
            replayFashion = gameObject.AddComponent<
                LovePlusFashionPresentationController>();
            replayFashion.Initialize(fashionDatabase);
            characterRoot = characterSceneRoot ??
                throw new ArgumentNullException(nameof(characterSceneRoot));
            rotationRoot = characterRoot.transform;
            selectCharacter = characterSelector ??
                throw new ArgumentNullException(nameof(characterSelector));
            close = closeAction ?? throw new ArgumentNullException(nameof(closeAction));
            externalSession = new LovePlusExternalModelCommandSession(
                avatar.transform,
                avatar);
            externalSession.BindCharacterCamera(worldCamera);
            externalSession.Changed += OnExternalSessionChanged;
            BuildInterface();
            gameObject.SetActive(false);
        }

        public void Show()
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            SaveAndApplyInspectionCameraViewport();
            faceFocus = false;
            yawDegrees = 0f;
            zoomMultiplier = 1f;
            previousPinchDistance = 0f;
            selectedSeason = -1;
            activeFashionTrace = null;
            SelectGirl(0);
            HideSelectionMenu();
            HideFashionTrace();
            Debug.Log("LOVEPLUS_MODEL_INSPECTION_PAGE_READY");
        }

        public void Hide()
        {
            appearanceLoadGeneration++;
            externalSession?.Deactivate();
            previousPinchDistance = 0f;
            RestoreCameraViewport();
            HideSelectionMenu();
            HideFashionTrace();
            if (rotationRoot != null)
            {
                rotationRoot.localRotation = Quaternion.identity;
            }
            if (characterRoot != null)
            {
                characterRoot.SetActive(false);
            }
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        public void SelectGirl(int girl)
        {
            if (girl < 0 || girl >= CharacterLabels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(girl));
            }

            selectedGirl = girl;
            appearanceLoadGeneration++;
            localAppearanceStatus = null;
            activeFashionTrace = null;
            externalSession?.Deactivate();
            faceFocus = false;
            yawDegrees = 0f;
            zoomMultiplier = 1f;
            previousPinchDistance = 0f;
            if (rotationRoot != null)
            {
                rotationRoot.localRotation = Quaternion.identity;
            }

            var visual = selectCharacter(girl);
            if (visual == null || avatar.ActiveFashionResourcePath != null)
            {
                throw new InvalidOperationException(
                    "Model inspection requires a clean base character without " +
                    "scenario fashion overrides.");
            }

            TryReplaySelectedAppearanceSynchronously();
            for (var index = 0; index < characterButtons.Length; index++)
            {
                SetButtonSelected(characterButtons[index], index == girl);
            }
            FrameCharacter(visual);
            RefreshAppearanceSummary();
            RefreshFashionTrace();
            RefreshAppearanceModeButtons();
            RefreshSelectionMenuLabel();
            RefreshFocusButtons();
            Debug.Log(
                $"LOVEPLUS_MODEL_INSPECTION_CHARACTER: storyGirl={girl}, " +
                $"resource={avatar.ActiveResourcePath}, summary={AppearanceSummary}");
            if (ShouldReloadSelectedAppearance())
            {
                _ = ReloadSelectedAppearanceAsync();
            }
        }

        private bool ShouldReloadSelectedAppearance()
        {
            if (!Application.isBatchMode)
            {
                return true;
            }
            if (selectedSeason < 0 ||
                selectedSeason == ExplicitHairCommandMode ||
                selectedSeason == RoleDefaultDescriptorMode ||
                fashionDatabase == null)
            {
                return false;
            }
            TryReplaySelectedAppearanceSynchronously();
            var resolution =
                activeFashionTrace?.FinalCommittedState?.Resolution;
            return resolution?.DemoVariant != null;
        }

        public void SelectAppearanceMode(int season)
        {
            if (season < -1 || season > RoleDefaultDescriptorMode)
            {
                throw new ArgumentOutOfRangeException(nameof(season));
            }
            selectedSeason = season;
            appearanceLoadGeneration++;
            localAppearanceStatus = null;
            activeFashionTrace = null;
            TryReplaySelectedAppearanceSynchronously();
            RefreshAppearanceModeButtons();
            RefreshAppearanceSummary();
            RefreshFashionTrace();
            RefreshSelectionMenuLabel();
            if (ShouldReloadSelectedAppearance())
            {
                _ = ReloadSelectedAppearanceAsync();
            }
        }

        public void ShowSelectionMenu()
        {
            HideFashionTrace();
            SetSelectionMenuVisible(true);
        }

        public void HideSelectionMenu()
        {
            SetSelectionMenuVisible(false);
        }

        public void ShowFashionTrace()
        {
            HideSelectionMenu();
            RefreshFashionTrace();
            SetFashionTraceVisible(true);
        }

        public void HideFashionTrace()
        {
            SetFashionTraceVisible(false);
        }

        public void ShowWholeBody()
        {
            faceFocus = false;
            zoomMultiplier = 1f;
            ApplyCameraFrame();
            RefreshFocusButtons();
        }

        public void ShowFace()
        {
            faceFocus = true;
            zoomMultiplier = 1f;
            ApplyCameraFrame();
            RefreshFocusButtons();
        }

        public void ResetView()
        {
            yawDegrees = 0f;
            zoomMultiplier = 1f;
            if (rotationRoot != null)
            {
                rotationRoot.localRotation = Quaternion.identity;
            }
            ApplyCameraFrame();
        }

        public void RotateByScreenDelta(float horizontalPixels)
        {
            yawDegrees = Mathf.Repeat(
                yawDegrees - horizontalPixels * 0.32f + 180f,
                360f) - 180f;
            if (rotationRoot != null)
            {
                rotationRoot.localRotation =
                    Quaternion.Euler(0f, yawDegrees, 0f);
            }
        }

        public void ZoomByFactor(float factor)
        {
            if (!float.IsFinite(factor) || factor <= 0f)
            {
                return;
            }
            zoomMultiplier = Mathf.Clamp(
                zoomMultiplier * factor,
                faceFocus ? 0.48f : 0.55f,
                faceFocus ? 2.4f : 1.8f);
            ApplyCameraFrame();
        }

        private int framingRevision;

        private void Update()
        {
            externalSession?.Tick(Time.unscaledDeltaTime);
            if (UpdateInspectionCameraViewport() || framingRevision != LovePlusCharacterFraming.Revision)
            {
                ApplyCameraFrame();
            }
            if (LovePlusNavigationInput.BackPressed)
            {
                if (IsFashionTraceVisible)
                {
                    HideFashionTrace();
                    return;
                }
                if (IsSelectionMenuVisible)
                {
                    HideSelectionMenu();
                    return;
                }
                close();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Minus) ||
                Input.GetKeyDown(KeyCode.KeypadMinus))
            {
                ZoomByFactor(1.12f);
            }
            if (Input.GetKeyDown(KeyCode.Equals) ||
                Input.GetKeyDown(KeyCode.Plus) ||
                Input.GetKeyDown(KeyCode.KeypadPlus))
            {
                ZoomByFactor(0.88f);
            }

            UpdatePinchGesture();
        }

        private void OnDisable()
        {
            appearanceLoadGeneration++;
            externalSession?.Deactivate();
            RestoreCameraViewport();
        }

        private void OnDestroy()
        {
            if (externalSession == null)
            {
                return;
            }
            externalSession.Changed -= OnExternalSessionChanged;
            externalSession.Dispose();
            externalSession = null;
        }

        private async Task ReloadSelectedAppearanceAsync()
        {
            if (externalSession == null)
            {
                return;
            }
            var generation = ++appearanceLoadGeneration;
            var girl = selectedGirl;
            var season = selectedSeason;
            try
            {
                if (season < 0)
                {
                    await externalSession.ActivateAsync(girl);
                }
                else if (season == ExplicitHairCommandMode)
                {
                    await externalSession.ApplyExplicitHairCommandAsync(
                        girl,
                        ExplicitHairCommandFieldOne);
                }
                else if (season == RoleDefaultDescriptorMode)
                {
                    await externalSession.ApplyRoleDefaultDescriptorAsync(girl);
                }
                else
                {
                    var trace = await EnsureFashionTraceAsync(
                        girl,
                        season);
                    if (generation != appearanceLoadGeneration ||
                        girl != selectedGirl ||
                        season != selectedSeason)
                    {
                        return;
                    }
                    activeFashionTrace = trace;
                    var state = trace.FinalCommittedState;
                    if (state == null)
                    {
                        throw new InvalidOperationException(
                            $"{trace.ScriptName}/object{season} did not commit " +
                            "a Fashion state.");
                    }
                    await externalSession.ApplyFashionStateAsync(state);
                }
            }
            catch (Exception exception) when (
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                Debug.LogError(
                    $"LOVEPLUS_MODEL_INSPECTION_EXTERNAL_FAILED: {exception}",
                    this);
            }
            if (generation != appearanceLoadGeneration ||
                girl != selectedGirl ||
                season != selectedSeason ||
                !IsVisible)
            {
                return;
            }
            var visual = externalSession.ActiveVisual;
            if (visual != null)
            {
                FrameCharacter(visual);
            }
            RefreshAppearanceSummary();
            RefreshFashionTrace();
            Debug.Log(
                "LOVEPLUS_MODEL_INSPECTION_STATE_READY: " +
                $"girl={girl}, season={season}, " +
                $"base={avatar.ActiveResourcePath}, " +
                $"fashion={avatar.ActiveFashionResourcePath ?? "<none>"}, " +
                $"accessory={avatar.ActiveAccessoryPath ?? "<none>"}");
        }

        private void OnExternalSessionChanged()
        {
            if (!IsVisible)
            {
                return;
            }
            RefreshAppearanceSummary();
            RefreshFashionTrace();
            var visual = externalSession?.ActiveVisual;
            if (visual != null && visual.activeInHierarchy)
            {
                FrameCharacter(visual);
            }
        }

        private void TryReplaySelectedAppearanceSynchronously()
        {
            if (selectedSeason < 0 ||
                selectedSeason == ExplicitHairCommandMode ||
                selectedSeason == RoleDefaultDescriptorMode ||
                replayFashion == null)
            {
                return;
            }
            var scriptName = ScriptNameForGirl(selectedGirl);
            if (activeFashionTrace != null &&
                activeFashionTrace.ScriptName == scriptName &&
                activeFashionTrace.ObjectIndex == selectedSeason &&
                activeFashionTrace.StoryGirlAxis == checked((uint)selectedGirl))
            {
                return;
            }
            try
            {
                if (!openingScenarioDocuments.TryGetValue(
                        scriptName,
                        out var document))
                {
                    var path = OpeningScenarioPath(scriptName);
                    if (path.IndexOf("://", StringComparison.Ordinal) >= 0 ||
                        !File.Exists(path))
                    {
                        return;
                    }
                    document = ScenarioIrDocument.FromJson(
                        File.ReadAllText(path));
                    openingScenarioDocuments.Add(scriptName, document);
                }
                activeFashionTrace = LovePlusFashionObjectReplay.Replay(
                    scriptName,
                    document,
                    selectedSeason,
                    checked((uint)selectedGirl),
                    replayFashion);
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is FormatException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                localAppearanceStatus =
                    $"原始 IR 重放失败: {exception.Message}";
                Debug.LogError(
                    $"LOVEPLUS_MODEL_INSPECTION_REPLAY_FAILED: {exception}",
                    this);
            }
        }

        private async Task<LovePlusFashionObjectReplayTrace>
            EnsureFashionTraceAsync(
                int girl,
                int season)
        {
            var scriptName = ScriptNameForGirl(girl);
            if (activeFashionTrace != null &&
                activeFashionTrace.ScriptName == scriptName &&
                activeFashionTrace.ObjectIndex == season &&
                activeFashionTrace.StoryGirlAxis == checked((uint)girl))
            {
                return activeFashionTrace;
            }
            if (!openingScenarioDocuments.TryGetValue(
                    scriptName,
                    out var document))
            {
                var path = OpeningScenarioPath(scriptName);
                string json;
                if (UnityScenarioAudioSink.TryGetLocalFilePath(path, out var localScenarioPath))
                {
                    json = await Task.Run(() => File.ReadAllText(localScenarioPath));
                }
                else
                {
                    using var request = UnityWebRequest.Get(path);
                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        await Task.Yield();
                    }
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        throw new IOException(
                            $"Cannot load {scriptName}: {request.error}");
                    }
                    json = request.downloadHandler.text;
                }
                var parsedDocument = ScenarioIrDocument.FromJson(json);
                if (!openingScenarioDocuments.TryGetValue(
                        scriptName,
                        out document))
                {
                    document = parsedDocument;
                    openingScenarioDocuments.Add(scriptName, document);
                }
            }
            return LovePlusFashionObjectReplay.Replay(
                scriptName,
                document,
                season,
                checked((uint)girl),
                replayFashion);
        }

        private static string ScriptNameForGirl(int girl)
        {
            return girl switch
            {
                0 => "t000",
                1 => "k000",
                2 => "a000",
                _ => throw new ArgumentOutOfRangeException(nameof(girl))
            };
        }

        private static string OpeningScenarioPath(string scriptName)
        {
            var fileName = $"script_{scriptName}.scenario.json";
            var externalPath = Path.Combine(
                LovePlus.Content.LovePlusExternalContentRoot.DefaultPath,
                "scenarios",
                fileName);
            if (File.Exists(externalPath))
            {
                return externalPath;
            }
            return LovePlus.Content.LovePlusResources.StreamingPath(
                $"LovePlusDemo/Scenario/{fileName}");
        }

        private void UpdatePinchGesture()
        {
            if (Input.touchCount != 2 || gestureViewport == null)
            {
                previousPinchDistance = 0f;
                return;
            }

            var first = Input.GetTouch(0);
            var second = Input.GetTouch(1);
            if (!RectTransformUtility.RectangleContainsScreenPoint(
                    gestureViewport, first.position) ||
                !RectTransformUtility.RectangleContainsScreenPoint(
                    gestureViewport, second.position))
            {
                previousPinchDistance = 0f;
                return;
            }

            var currentDistance = Vector2.Distance(first.position, second.position);
            if (previousPinchDistance > 1f && currentDistance > 1f)
            {
                ZoomByFactor(previousPinchDistance / currentDistance);
            }
            previousPinchDistance = currentDistance;
        }

        private void FrameCharacter(GameObject visual)
        {
            var renderers = visual.GetComponentsInChildren<Renderer>(true)
                .Where(value => value.enabled && value.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
            {
                throw new InvalidOperationException(
                    "The model inspection character has no visible renderers.");
            }

            wholeBodyBounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++)
            {
                wholeBodyBounds.Encapsulate(renderers[index].bounds);
            }

            var faceRenderers = renderers
                .Where(RendererUsesFaceTexture)
                .ToArray();
            if (faceRenderers.Length == 0)
            {
                var height = wholeBodyBounds.size.y;
                faceBounds = new Bounds(
                    new Vector3(
                        wholeBodyBounds.center.x,
                        wholeBodyBounds.max.y - height * 0.12f,
                        wholeBodyBounds.center.z),
                    new Vector3(
                        wholeBodyBounds.size.x * 0.45f,
                        height * 0.24f,
                        wholeBodyBounds.size.z));
            }
            else
            {
                faceBounds = faceRenderers[0].bounds;
                for (var index = 1; index < faceRenderers.Length; index++)
                {
                    faceBounds.Encapsulate(faceRenderers[index].bounds);
                }
            }
            hasBounds = true;
            ApplyCameraFrame();
        }

        private void SaveAndApplyInspectionCameraViewport()
        {
            if (worldCamera == null || gestureViewport == null)
            {
                return;
            }
            if (!hasCameraRectBeforeInspection)
            {
                cameraRectBeforeInspection = worldCamera.rect;
                hasCameraRectBeforeInspection = true;
            }
            inspectionViewportScreenWidth = -1;
            inspectionViewportScreenHeight = -1;
            UpdateInspectionCameraViewport();
        }

        private bool UpdateInspectionCameraViewport()
        {
            if (worldCamera == null ||
                gestureViewport == null ||
                Screen.width <= 0 ||
                Screen.height <= 0)
            {
                return false;
            }
            var safeArea = Screen.safeArea;
            if (inspectionViewportScreenWidth == Screen.width &&
                inspectionViewportScreenHeight == Screen.height &&
                inspectionViewportSafeArea == safeArea)
            {
                return false;
            }

            inspectionViewportScreenWidth = Screen.width;
            inspectionViewportScreenHeight = Screen.height;
            inspectionViewportSafeArea = safeArea;
            Canvas.ForceUpdateCanvases();
            var corners = new Vector3[4];
            gestureViewport.GetWorldCorners(corners);
            var cameraRect = Rect.MinMaxRect(
                Mathf.Clamp01(corners[0].x / Screen.width),
                Mathf.Clamp01(corners[0].y / Screen.height),
                Mathf.Clamp01(corners[2].x / Screen.width),
                Mathf.Clamp01(corners[2].y / Screen.height));
            if (cameraRect.width <= 0.01f || cameraRect.height <= 0.01f)
            {
                return false;
            }
            worldCamera.rect = cameraRect;
            return true;
        }

        private void RestoreCameraViewport()
        {
            if (worldCamera != null && hasCameraRectBeforeInspection)
            {
                worldCamera.rect = cameraRectBeforeInspection;
            }
            hasCameraRectBeforeInspection = false;
            inspectionViewportScreenWidth = -1;
            inspectionViewportScreenHeight = -1;
        }

        private void ApplyCameraFrame()
        {
            framingRevision = LovePlusCharacterFraming.Revision;
            if (!hasBounds || worldCamera == null)
            {
                return;
            }

            var target = faceFocus ? faceBounds : wholeBodyBounds;
            var aspect = Mathf.Max(0.1f, worldCamera.aspect);
            float baseSize;
            if (faceFocus)
            {
                baseSize = Mathf.Max(
                    target.extents.y * 1.5f,
                    target.extents.x / aspect * 1.35f,
                    wholeBodyBounds.extents.y * 0.16f);
            }
            else
            {
                baseSize = Mathf.Max(
                    target.extents.y * 1.08f,
                    target.extents.x / aspect * 1.08f);
            }

            worldCamera.orthographic = true;
            var size = Mathf.Max(
                0.04f,
                baseSize * zoomMultiplier);
            worldCamera.nearClipPlane = 0.01f;
            worldCamera.farClipPlane = 30f;
            worldCamera.clearFlags = CameraClearFlags.SolidColor;
            worldCamera.backgroundColor = new Color(0.91f, 0.96f, 0.96f);
            worldCamera.transform.rotation = Quaternion.identity;
            LovePlusCharacterFraming.Orthographic(worldCamera, size, new Vector3(
                    target.center.x,
                    target.center.y,
                    wholeBodyBounds.min.z - 5f));
        }

        private void RefreshAppearanceSummary()
        {
            if (!fashionDatabase.TryGetInitialAppearance(
                    checked((uint)selectedGirl),
                    out var appearance))
            {
                appearanceText.text =
                    $"{CharacterLabels[selectedGirl]} · 初始 Fashion 数据缺失";
                return;
            }

            if (selectedSeason < 0)
            {
                appearanceText.text =
                    $"{CharacterLabels[selectedGirl]} · 原版画面对照基础  " +
                    $"发型 {appearance.hair_model_base}  " +
                    $"RGB {string.Join("/", appearance.hair_color_rgb)}\n" +
                    $"直载 Package {appearance.hair_physical_package:D5} · " +
                    $"动态配置 {appearance.hair_cloth_components.Length}+1 · " +
                    "晒黑 0 · 无剧情覆盖 · " +
                    ExternalStatusSummary();
                return;
            }
            if (selectedSeason == ExplicitHairCommandMode)
            {
                var storyGirl = checked((uint)selectedGirl);
                var presentationAxis =
                    LovePlusCharacterAxes.PresentationAxisFromStoryGirl(
                        storyGirl);
                if (fashionDatabase.TryGetFashionHairDefault(
                        storyGirl,
                        out var hairDefault) &&
                    fashionDatabase.TryResolveHair(
                        presentationAxis,
                        ExplicitHairCommandFieldOne,
                        checked((uint)hairDefault.hair_lookup_field_04),
                        out var hairResolution))
                {
                    appearanceText.text =
                        $"{CharacterLabels[selectedGirl]} · 显式 " +
                        $"fashionSetHairType({ExplicitHairCommandFieldOne})  " +
                        $"selector {hairResolution.Selector}\n" +
                        $"发型 {string.Join("/", hairResolution.Resource.model_bases)} · " +
                        $"Package {hairResolution.Resource.physical_package:D5} · " +
                        ExternalStatusSummary();
                }
                else
                {
                    appearanceText.text =
                        $"{CharacterLabels[selectedGirl]} · 显式发型查表失败";
                }
                return;
            }
            if (selectedSeason == RoleDefaultDescriptorMode)
            {
                if (fashionDatabase.TryGetRoleDefaultDescriptor(
                        checked((uint)selectedGirl),
                        out var descriptor) &&
                    fashionDatabase.TryGetVisibleHairAssembly(
                        checked((uint)selectedGirl),
                        out var hairAssembly))
                {
                    appearanceText.text =
                        $"{CharacterLabels[selectedGirl]} · code.bin " +
                        "原生 descriptor 回退（非首帧结论）\n" +
                        $"body {descriptor.body_selector} " +
                        $"({string.Join("/", descriptor.body_model_bases)}) · " +
                        $"leg {descriptor.leg_selector} " +
                        $"({string.Join("/", descriptor.leg_model_bases)}) · " +
                        $"hair {descriptor.hair_selector} " +
                        $"({string.Join("/", descriptor.hair_model_bases)}) · " +
                        "native slot3 " +
                        $"({string.Join("/", hairAssembly.model_bases)}) " +
                        $"Package {hairAssembly.physical_package:D5} · " +
                        "共享 draw 保留，重复 association=0 · " +
                        $"RGB {string.Join("/", descriptor.hair_color_rgb)} · " +
                        ExternalStatusSummary();
                }
                else
                {
                    appearanceText.text =
                        $"{CharacterLabels[selectedGirl]} · " +
                        "原生 descriptor 回退数据缺失";
                }
                return;
            }

            if (activeFashionTrace == null)
            {
                appearanceText.text =
                    $"{CharacterLabels[selectedGirl]} · " +
                    $"{SeasonLabels[selectedSeason]}季 " +
                    $"{ScriptNameForGirl(selectedGirl)}/object{selectedSeason}\n" +
                    (string.IsNullOrWhiteSpace(localAppearanceStatus)
                        ? "正在读取并重放原始 IR Fashion 指令…"
                        : localAppearanceStatus);
                return;
            }
            var committed = activeFashionTrace.FinalCommittedState;
            var commandSummary = committed == null
                ? "未产生 commit"
                : FormatCommittedFashionSummary(committed);
            appearanceText.text =
                $"{CharacterLabels[selectedGirl]} · " +
                $"{SeasonLabels[selectedSeason]}季 " +
                $"{activeFashionTrace.ScriptName}/object{selectedSeason}  " +
                $"{commandSummary} · 原始 IR 重放\n" +
                ExternalStatusSummary();
        }

        private static string FormatCommittedFashionSummary(
            LovePlusCommittedFashionState state)
        {
            var result =
                $"cloth {state.Resolution.Selector}";
            if (state.ActiveItems.Count > 0)
            {
                result += $" · item {string.Join(",", state.ActiveItems)}";
            }
            if (state.CoordinateContext != 0)
            {
                result += $" · coordinate {state.CoordinateContext}";
            }
            if (state.Mp3Equip != 0)
            {
                result += $" · MP3 {state.Mp3Equip}";
            }
            if (state.CoatEquip != 0)
            {
                result += $" · coat {state.CoatEquip}";
            }
            if (state.OuterEquip != 0)
            {
                result += $" · outer {state.OuterEquip}";
            }
            return result;
        }

        private string ExternalStatusSummary()
        {
            if (Application.isBatchMode)
            {
                return "批处理：内嵌基准模型";
            }
            if (!string.IsNullOrWhiteSpace(localAppearanceStatus))
            {
                return localAppearanceStatus;
            }
            return externalSession?.Status ?? "外部模型会话未初始化";
        }

        private void RefreshAppearanceModeButtons()
        {
            for (var index = 0; index < appearanceModeButtons.Length; index++)
            {
                SetButtonSelected(
                    appearanceModeButtons[index],
                    index == selectedSeason + 1);
            }
        }

        private void RefreshSelectionMenuLabel()
        {
            if (selectionMenuText == null)
            {
                return;
            }
            selectionMenuText.text =
                $"{CharacterLabels[selectedGirl]} · " +
                $"{AppearanceModeLabels[selectedSeason + 1]}  ▾";
        }

        private void RefreshFashionTrace()
        {
            if (fashionTraceText == null)
            {
                return;
            }
            if (selectedSeason < 0)
            {
                fashionTraceText.text =
                    "画面对照基础不执行剧情 Fashion 指令。\n\n" +
                    "请选择春、夏、秋、冬，页面会从原始 " +
                    "t000/k000/a000 IR 中提取并重放该 object 的 " +
                    "Fashion 状态命令。";
                return;
            }
            if (selectedSeason == ExplicitHairCommandMode)
            {
                fashionTraceText.text =
                    "真实脚本 t037/k037/a037 都调用单参数 " +
                    "fashionSetHairType(field02=6)。\n\n" +
                    "此模式保留角色启动时缓存的 field04，再通过原始 FSP " +
                    "二字段索引解析并热替换手机外置 hair 组件；" +
                    "不会把该结果写回 Snapshot 基础发型。";
                return;
            }
            if (selectedSeason == RoleDefaultDescriptorMode)
            {
                fashionTraceText.text =
                    "此模式直接重放 code.bin 0x00412d60 的 role descriptor " +
                    "回退：body 78/161/243、leg 660/753/851、hair 0/45/61 " +
                    "与三角色默认 RGB。0x005bb3ec 还把固定角色资源 " +
                    "m_00_004/r_00_003/n_00_004 写入原生 component slot 3。\n\n" +
                    "它用于和 000/200/100 画面对照基础做 A/B 检查；" +
                    "0x0021f624 只负责 package 预载；后续场景按 slot 0、slot 3 " +
                    "提交组件，0x006b06c0 对重复逻辑 mesh ID 返回 association=0，" +
                    "但 0x006ac7b0 仍保留该 draw。此页不再隐藏 slot 3 的共享 mesh；" +
                    "原版 association=0 默认 render state 尚未完整移植，且它是否为" +
                    "新游戏首帧最终模型仍未证明。";
                return;
            }
            fashionTraceText.text = activeFashionTrace == null
                ? "正在读取原始 Scenario IR…"
                : activeFashionTrace.FormatDetails(
                    avatar?.ActiveFashionResourcePath ??
                    externalSession?.Status);
        }

        private void SetSelectionMenuVisible(bool visible)
        {
            if (selectionPanel == null)
            {
                return;
            }
            selectionPanel.gameObject.SetActive(visible);
            if (visible)
            {
                selectionPanel.SetAsLastSibling();
            }
        }

        private void SetFashionTraceVisible(bool visible)
        {
            if (fashionTracePanel == null)
            {
                return;
            }
            fashionTracePanel.gameObject.SetActive(visible);
            if (visible)
            {
                fashionTracePanel.SetAsLastSibling();
            }
        }

        private void RefreshFocusButtons()
        {
            SetButtonSelected(fullBodyButton, !faceFocus);
            SetButtonSelected(faceButton, faceFocus);
        }

        private void BuildInterface()
        {
            var root = transform as RectTransform;
            if (root == null)
            {
                throw new InvalidOperationException(
                    "LovePlusModelInspectionPage requires a RectTransform.");
            }
            Stretch(root);

            var header = CreateRect("Header", root);
            Anchor(header, 0f, 1f, 1f, 1f, 0f, -36f, 0f, 0f);
            AddImage(header, new Color(0.12f, 0.16f, 0.15f, 0.96f), false);
            var title = CreateText(
                "Title", header, "模型测试 · 基础 / 四季 / 原生回退", 11, Color.white);
            Anchor(title.rectTransform, 0.18f, 0f, 0.64f, 1f, 0f, 0f, 0f, 0f);
            title.alignment = TextAnchor.MiddleCenter;
            CreateButton(
                "Back", header, "返回",
                0f, 0.12f, 0.18f, 0.88f, 6f, 0f, -2f, 0f,
                close);
            var selectionMenuButton = CreateButton(
                "Selection Menu", header, "爱花 · 画面对照  ▾",
                0.74f, 0.12f, 1f, 0.88f, 2f, 0f, -6f, 0f,
                ShowSelectionMenu);
            selectionMenuText = selectionMenuButton
                .GetComponentInChildren<Text>(true);
            CreateButton(
                "Fashion Trace", header, "状态",
                0.64f, 0.12f, 0.74f, 0.88f, 2f, 0f, -2f, 0f,
                ShowFashionTrace);

            var status = CreateRect("Appearance Status", root);
            Anchor(status, 0f, 1f, 1f, 1f, 8f, -83f, -8f, -39f);
            AddImage(status, Paper, false);
            appearanceText = CreateText(
                "Appearance Text", status, string.Empty, 7, Ink);
            Stretch(appearanceText.rectTransform);
            appearanceText.alignment = TextAnchor.MiddleCenter;
            appearanceText.horizontalOverflow = HorizontalWrapMode.Wrap;
            appearanceText.verticalOverflow = VerticalWrapMode.Truncate;

            gestureViewport = CreateRect("Model Gesture Viewport", root);
            Anchor(
                gestureViewport,
                0f,
                0f,
                1f,
                1f,
                0f,
                58f,
                0f,
                -84f);
            AddImage(
                gestureViewport,
                new Color(1f, 1f, 1f, 0.001f),
                true);
            var trigger = gestureViewport.gameObject.AddComponent<EventTrigger>();
            AddTrigger(
                trigger,
                EventTriggerType.Drag,
                data => RotateByScreenDelta(
                    ((PointerEventData)data).delta.x));
            AddTrigger(
                trigger,
                EventTriggerType.Scroll,
                data =>
                {
                    var delta = ((PointerEventData)data).scrollDelta.y;
                    if (Mathf.Abs(delta) > 0.01f)
                    {
                        ZoomByFactor(delta > 0f ? 0.88f : 1.12f);
                    }
                });

            var hint = CreateText(
                "Gesture Hint",
                gestureViewport,
                "左右拖动旋转 · 双指/滚轮缩放",
                7,
                new Color(0.22f, 0.39f, 0.40f, 0.82f));
            Anchor(hint.rectTransform, 0f, 0f, 1f, 0f, 0f, 3f, 0f, 21f);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.raycastTarget = false;

            var controls = CreateRect("View Controls", root);
            Anchor(controls, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 58f);
            AddImage(controls, Paper, false);
            fullBodyButton = CreateButton(
                "Whole Body", controls, "全身",
                0f, 0.46f, 0.25f, 0.96f, 6f, 0f, -2f, 0f,
                ShowWholeBody);
            faceButton = CreateButton(
                "Face Focus", controls, "脸部",
                0.25f, 0.46f, 0.5f, 0.96f, 2f, 0f, -2f, 0f,
                ShowFace);
            CreateButton(
                "Zoom Out", controls, "－",
                0.52f, 0.46f, 0.67f, 0.96f, 0f, 0f, -2f, 0f,
                () => ZoomByFactor(1.12f));
            CreateButton(
                "Zoom In", controls, "＋",
                0.67f, 0.46f, 0.82f, 0.96f, 2f, 0f, -2f, 0f,
                () => ZoomByFactor(0.88f));
            CreateButton(
                "Reset View", controls, "复位",
                0.82f, 0.46f, 1f, 0.96f, 2f, 0f, -6f, 0f,
                ResetView);
            var controlHint = CreateText(
                "Control Hint",
                controls,
                "画面对照、四季 object、显式发型与原生回退共用手机外部装配器",
                6,
                new Color(0.31f, 0.46f, 0.47f));
            Anchor(
                controlHint.rectTransform,
                0f,
                0f,
                1f,
                0.42f,
                5f,
                0f,
                -5f,
                0f);
            controlHint.alignment = TextAnchor.MiddleCenter;
            controlHint.raycastTarget = false;

            selectionPanel = CreateRect("Selection Panel", root);
            Anchor(
                selectionPanel,
                0f,
                1f,
                1f,
                1f,
                8f,
                -153f,
                -8f,
                -39f);
            AddImage(
                selectionPanel,
                new Color(0.91f, 0.98f, 0.97f, 0.99f),
                true);

            var characterRow = CreateRect(
                "Character Selector",
                selectionPanel);
            Anchor(characterRow, 0f, 0.65f, 1f, 1f, 5f, -5f, -5f, -5f);
            for (var index = 0; index < characterButtons.Length; index++)
            {
                var captured = index;
                characterButtons[index] = CreateButton(
                    $"Girl {index}",
                    characterRow,
                    CharacterLabels[index],
                    index / 3f,
                    0f,
                    (index + 1) / 3f,
                    1f,
                    index == 0 ? 0f : 2f,
                    0f,
                    0f,
                    0f,
                    () => SelectGirl(captured));
            }

            var appearanceModeRow = CreateRect(
                "Appearance Mode Selector",
                selectionPanel);
            Anchor(
                appearanceModeRow,
                0f,
                0.32f,
                1f,
                0.63f,
                5f,
                0f,
                -5f,
                0f);
            for (var index = 0; index < appearanceModeButtons.Length; index++)
            {
                var capturedSeason = index - 1;
                appearanceModeButtons[index] = CreateButton(
                    $"Appearance Mode {index}",
                    appearanceModeRow,
                    AppearanceModeLabels[index],
                    index / (float)appearanceModeButtons.Length,
                    0f,
                    (index + 1) / (float)appearanceModeButtons.Length,
                    1f,
                    index == 0 ? 0f : 2f,
                    0f,
                    0f,
                    0f,
                    () => SelectAppearanceMode(capturedSeason));
            }
            CreateButton(
                "Selection Done",
                selectionPanel,
                "完成",
                0.72f,
                0.04f,
                0.98f,
                0.27f,
                0f,
                0f,
                0f,
                0f,
                HideSelectionMenu);
            selectionPanel.gameObject.SetActive(false);

            fashionTracePanel = CreateRect(
                "Fashion Trace Panel",
                root);
            Anchor(
                fashionTracePanel,
                0f,
                0.18f,
                1f,
                1f,
                8f,
                0f,
                -8f,
                -39f);
            AddImage(
                fashionTracePanel,
                new Color(0.91f, 0.98f, 0.97f, 0.995f),
                true);
            var traceTitle = CreateText(
                "Fashion Trace Title",
                fashionTracePanel,
                "原始 object · Fashion 状态轨迹",
                10,
                Ink);
            Anchor(
                traceTitle.rectTransform,
                0f,
                1f,
                0.76f,
                1f,
                8f,
                -34f,
                0f,
                -3f);
            traceTitle.alignment = TextAnchor.MiddleLeft;
            CreateButton(
                "Close Fashion Trace",
                fashionTracePanel,
                "关闭",
                0.78f,
                1f,
                1f,
                1f,
                0f,
                -34f,
                -5f,
                -3f,
                HideFashionTrace);

            var traceViewport = CreateRect(
                "Fashion Trace Viewport",
                fashionTracePanel);
            Anchor(
                traceViewport,
                0f,
                0f,
                1f,
                1f,
                7f,
                7f,
                -7f,
                -39f);
            AddImage(traceViewport, Color.clear, true);
            traceViewport.gameObject.AddComponent<RectMask2D>();
            var traceScroll = traceViewport.gameObject.AddComponent<ScrollRect>();
            traceScroll.viewport = traceViewport;
            traceScroll.horizontal = false;
            traceScroll.vertical = true;
            traceScroll.movementType = ScrollRect.MovementType.Clamped;
            traceScroll.scrollSensitivity = 22f;

            var traceContent = CreateRect(
                "Fashion Trace Content",
                traceViewport);
            traceContent.anchorMin = new Vector2(0f, 1f);
            traceContent.anchorMax = new Vector2(1f, 1f);
            traceContent.pivot = new Vector2(0.5f, 1f);
            traceContent.anchoredPosition = Vector2.zero;
            traceContent.sizeDelta = Vector2.zero;
            traceScroll.content = traceContent;
            var contentFitter = traceContent.gameObject.AddComponent<
                ContentSizeFitter>();
            contentFitter.verticalFit =
                ContentSizeFitter.FitMode.PreferredSize;
            var traceLayout = traceContent.gameObject.AddComponent<
                VerticalLayoutGroup>();
            traceLayout.padding = new RectOffset(5, 5, 3, 5);
            traceLayout.childControlWidth = true;
            traceLayout.childControlHeight = true;
            traceLayout.childForceExpandWidth = true;
            traceLayout.childForceExpandHeight = false;

            fashionTraceText = CreateText(
                "Fashion Trace Text",
                traceContent,
                string.Empty,
                7,
                Ink);
            fashionTraceText.rectTransform.anchorMin =
                new Vector2(0f, 1f);
            fashionTraceText.rectTransform.anchorMax =
                new Vector2(1f, 1f);
            fashionTraceText.rectTransform.pivot =
                new Vector2(0.5f, 1f);
            fashionTraceText.rectTransform.anchoredPosition =
                Vector2.zero;
            fashionTraceText.rectTransform.sizeDelta =
                Vector2.zero;
            fashionTraceText.alignment = TextAnchor.UpperLeft;
            fashionTraceText.horizontalOverflow =
                HorizontalWrapMode.Wrap;
            fashionTraceText.verticalOverflow =
                VerticalWrapMode.Overflow;
            fashionTracePanel.gameObject.SetActive(false);
        }

        private static bool RendererUsesFaceTexture(Renderer renderer)
        {
            return renderer.sharedMaterials.Any(material =>
            {
                var textureName = material?.mainTexture?.name;
                return !string.IsNullOrEmpty(textureName) &&
                    textureName.IndexOf("_face_", StringComparison.Ordinal) >= 0;
            });
        }

        private static void AddTrigger(
            EventTrigger trigger,
            EventTriggerType eventType,
            Action<BaseEventData> action)
        {
            var entry = new EventTrigger.Entry { eventID = eventType };
            entry.callback.AddListener(data => action(data));
            trigger.triggers.Add(entry);
        }

        private Button CreateButton(
            string name,
            RectTransform parent,
            string label,
            float minX,
            float minY,
            float maxX,
            float maxY,
            float left,
            float bottom,
            float right,
            float top,
            Action action)
        {
            var rect = CreateRect(name, parent);
            Anchor(
                rect,
                minX,
                minY,
                maxX,
                maxY,
                left,
                bottom,
                right,
                top);
            var image = AddImage(
                rect,
                new Color(0.88f, 0.96f, 0.94f, 1f),
                true);
            var text = CreateText("Label", rect, label, 8, Ink);
            Stretch(text.rectTransform);
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 1f, 0.98f);
            colors.pressedColor = Mint;
            colors.selectedColor = new Color(0.72f, 0.92f, 0.88f);
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
                action();
            });
            return button;
        }

        private static void SetButtonSelected(Button button, bool selected)
        {
            if (button?.targetGraphic is Image image)
            {
                image.color = selected
                    ? new Color(0.62f, 0.9f, 0.84f)
                    : new Color(0.88f, 0.96f, 0.94f);
            }
        }

        private Text CreateText(
            string name,
            RectTransform parent,
            string value,
            int size,
            Color color)
        {
            var rect = CreateRect(name, parent);
            var text = rect.gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.fontSize = size;
            text.color = color;
            text.text = value;
            return text;
        }

        private static Image AddImage(
            RectTransform parent,
            Color color,
            bool raycastTarget)
        {
            var image = parent.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return (RectTransform)result.transform;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void Anchor(
            RectTransform rect,
            float minX,
            float minY,
            float maxX,
            float maxY,
            float left,
            float bottom,
            float right,
            float top)
        {
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(right, top);
        }
    }
}
