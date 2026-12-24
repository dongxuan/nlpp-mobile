using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Development console for pasting readable *.galgame.txt Native calls and
    /// executing them against the same presentation sinks used by game scenes.
    /// </summary>
    public sealed class LovePlusInstructionDebugPage : MonoBehaviour
    {
        private static readonly Color Ink = new Color(0.18f, 0.27f, 0.29f);
        private static readonly Color Mint = new Color(0.48f, 0.87f, 0.83f);
        private static readonly Color Error = new Color(0.76f, 0.18f, 0.24f);
        private readonly List<string> history = new List<string>();
        private Font font;
        private NativeCommandRegistry commands;
        private ScenarioRuntime runtime;
        private Action close;
        private Action resetSession;
        private InputField commandInput;
        private Text statusText;
        private Text originalFashionStateText;
        private Camera previewCamera;
        private GameObject previewCharacterRoot;
        private GameObject executionStatusPanel;
        private GameObject originalFashionPanel;
        private GameObject commandInputObject;
        private GameObject previewLabelObject;
        private Text dragModeButtonText;
        private Text immersiveButtonText;
        private LovePlusOriginalFashionState originalFashionState;
        private LovePlusOriginalFashionDescriptorComposer originalDescriptorComposer;
        private Text fashionViewButtonText;
        private uint originalDescriptorGirl;
        private string lastOriginalDescriptorDiff = "尚无组件变化";
        private bool showOriginalDescriptor;
        private bool suppressSubmit;
        private bool immersivePreview;
        private bool previewBaselineCaptured;
        private Vector3 previewBaselineCameraPosition;
        private float previewBaselineOrthographicSize;
        private bool previewBaselineOrthographic;
        private float previewBaselineFieldOfView;
        private Quaternion previewBaselineCharacterRotation;
        private bool rotatePreviewDrag;

        public bool IsVisible => gameObject.activeSelf;
        public string CommandText
        {
            get => commandInput?.text ?? string.Empty;
            set
            {
                if (commandInput != null)
                {
                    commandInput.text = value ?? string.Empty;
                }
            }
        }
        public string Status => statusText?.text ?? string.Empty;
        public string OriginalFashionState =>
            originalFashionStateText?.text ?? string.Empty;
        public string OriginalFashionDescriptor =>
            originalDescriptorComposer == null || originalFashionState == null
                ? string.Empty
                : originalDescriptorComposer.Compose(
                    originalFashionState.Capture(originalDescriptorGirl)).FormatCompact();
        public bool LastExecutionSucceeded { get; private set; }
        public int LastExecutedCommandCount { get; private set; }
        public uint LastReturnValue { get; private set; }
        public bool IsImmersivePreview => immersivePreview;
        public Vector3 PreviewCameraPosition =>
            previewCamera == null ? Vector3.zero : previewCamera.transform.position;
        public float PreviewOrthographicSize =>
            previewCamera == null ? 0f : previewCamera.orthographicSize;
        public Quaternion PreviewCharacterRotation =>
            previewCharacterRoot == null
                ? Quaternion.identity
                : previewCharacterRoot.transform.rotation;
        public bool IsPreviewRotationMode => rotatePreviewDrag;

        public void Initialize(
            Font uiFont,
            NativeCommandRegistry commandRegistry,
            ScenarioRuntime commandRuntime,
            LovePlusFashionDocument fashionDatabase,
            Camera characterCamera,
            GameObject characterSceneRoot,
            Action resetFashionSession,
            Action closeAction)
        {
            font = uiFont ?? throw new ArgumentNullException(nameof(uiFont));
            commands = commandRegistry ?? throw new ArgumentNullException(nameof(commandRegistry));
            runtime = commandRuntime ?? throw new ArgumentNullException(nameof(commandRuntime));
            originalFashionState = new LovePlusOriginalFashionState(
                fashionDatabase ?? throw new ArgumentNullException(nameof(fashionDatabase)), runtime.GameState);
            originalDescriptorComposer =
                new LovePlusOriginalFashionDescriptorComposer(fashionDatabase);
            previewCamera = characterCamera ??
                throw new ArgumentNullException(nameof(characterCamera));
            previewCharacterRoot = characterSceneRoot ??
                throw new ArgumentNullException(nameof(characterSceneRoot));
            resetSession = resetFashionSession ??
                throw new ArgumentNullException(nameof(resetFashionSession));
            close = closeAction ?? throw new ArgumentNullException(nameof(closeAction));
            BuildInterface();
            gameObject.SetActive(false);
        }

        public void Show()
        {
            resetSession();
            suppressSubmit = false;
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            history.Clear();
            LastExecutionSucceeded = false;
            LastExecutedCommandCount = 0;
            LastReturnValue = 0;
            CommandText = string.Empty;
            showOriginalDescriptor = false;
            CapturePreviewBaseline();
            SetPreviewRotationMode(false);
            SetImmersivePreview(false);
            ResetOriginalFashionState();
            AppendStatus(
                $"调试器已就绪 · {LovePlusNativeCommandTextParser.SupportedFunctions.Count} 条已接入指令",
                false);
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
            {
                ResetPreviewView();
                SetImmersivePreview(false);
                resetSession();
                suppressSubmit = true;
                gameObject.SetActive(false);
            }
        }

        public void ExecuteInput()
        {
            LastExecutionSucceeded = false;
            LastExecutedCommandCount = 0;
            try
            {
                var invocations = LovePlusNativeCommandTextParser.ParseMany(CommandText);
                foreach (var invocation in invocations)
                {
                    if (!commands.IsRegistered(invocation.FunctionId))
                    {
                        throw new NotSupportedException(
                            $"第 {invocation.LineNumber} 行：{invocation.Function} " +
                            $"(Native {invocation.FunctionId}) 尚未接入当前游戏运行时。");
                    }

                    var operation = new ScenarioOperation
                    {
                        op = "call_native",
                        function_id = invocation.FunctionId,
                        function = invocation.Function,
                        argument_count = invocation.Arguments.Count
                    };
                    var arguments = invocation.Arguments;
                    if (invocation.FunctionId == 69 && arguments.Count >= 3)
                    {
                        // Preserve the instruction page's selector, girl, [display]
                        // input format while the SBIN dispatcher uses the VM's final pushes.
                        arguments = arguments.Skip(3)
                            .Concat(new[] { arguments[2], arguments[0], arguments[1] }).ToArray();
                    }
                    var result = commands.Execute(new NativeCommandContext(runtime, operation, arguments));
                    LastReturnValue = result.ReturnValue;
                    var originalTransition = originalFashionState.Execute(
                        invocation.FunctionId,
                        invocation.Arguments);
                    LastExecutedCommandCount++;
                    AppendStatus(
                        $"✓ {invocation.Function}({string.Join(", ", invocation.Arguments.Select(FormatValue))})" +
                        $"  → {FormatValue(result.ReturnValue)}",
                        false);
                    if (originalTransition != null)
                    {
                        AppendStatus(
                            originalTransition.FormatCompact() +
                            $"；return={originalTransition.ReturnValue}",
                            false);
                        if (originalTransition.Before != null &&
                            originalTransition.After != null)
                        {
                            originalDescriptorGirl =
                                originalTransition.StoryGirlAxis.Value;
                            var descriptorDiff = originalDescriptorComposer.Diff(
                                originalDescriptorComposer.Compose(
                                    originalTransition.Before),
                                originalDescriptorComposer.Compose(
                                    originalTransition.After));
                            lastOriginalDescriptorDiff =
                                descriptorDiff.FormatCompact();
                            AppendStatus(lastOriginalDescriptorDiff, false);
                        }
                        RefreshOriginalFashionState();
                    }
                    Debug.Log(
                        $"LOVEPLUS_INSTRUCTION_DEBUG_EXECUTED: id={invocation.FunctionId}, " +
                        $"function={invocation.Function}, " +
                        $"arguments=[{string.Join(",", invocation.Arguments)}], " +
                        $"return={result.ReturnValue}",
                        this);

                    if (result.IsSuspended)
                    {
                        AppendStatus(
                            $"⚠ {result.Ticket} 需要场景调度器续行，本次批量执行已暂停。",
                            false);
                        break;
                    }
                }
                LastExecutionSucceeded = LastExecutedCommandCount > 0;
            }
            catch (Exception exception)
            {
                AppendStatus("✕ " + exception.Message, true);
                Debug.LogWarning(
                    "LOVEPLUS_INSTRUCTION_DEBUG_FAILED: " + exception,
                    this);
            }
            finally
            {
                CommandText = string.Empty;
            }
        }

        private void Update()
        {
            if (LovePlusNavigationInput.BackPressed)
            {
                RequestClose();
            }
        }

        private void SubmitCommand(string value)
        {
            if (suppressSubmit || string.IsNullOrWhiteSpace(value))
            {
                return;
            }
            ExecuteInput();
        }

        private void RequestClose()
        {
            suppressSubmit = true;
            close();
        }

        private void BuildInterface()
        {
            var root = transform as RectTransform;
            if (root == null)
            {
                throw new InvalidOperationException(
                    "LovePlusInstructionDebugPage requires a RectTransform.");
            }
            Stretch(root);

            var header = CreateRect("Header", root);
            Anchor(header, 0f, 1f, 1f, 1f, 0f, -36f, 0f, 0f);
            AddImage(header, new Color(0.12f, 0.16f, 0.15f, 0.96f));
            var title = CreateText("Title", header, "指令调试", 12, Color.white);
            Anchor(title.rectTransform, 0.2f, 0f, 0.64f, 1f, 0f, 0f, 0f, 0f);
            title.alignment = TextAnchor.MiddleCenter;
            CreateButton(
                "Back", header, "返回",
                0f, 0.12f, 0.2f, 0.88f, 6f, 0f, -2f, 0f,
                RequestClose);
            CreateButton(
                "Reset Fashion", header, "重置镜像",
                0.64f, 0.12f, 0.82f, 0.88f, 2f, 0f, -2f, 0f,
                ResetOriginalFashionState);
            var viewButton = CreateButton(
                "Fashion View", header, "查看组件",
                0.82f, 0.12f, 1f, 0.88f, 2f, 0f, -6f, 0f,
                ToggleOriginalFashionView);
            fashionViewButtonText = viewButton.transform.Find("Label")?
                .GetComponent<Text>();

            var previewLabel = CreateText(
                "Preview Label", root, "运行时预览区", 7,
                new Color(1f, 1f, 1f, 0.78f));
            Anchor(previewLabel.rectTransform, 0f, 1f, 1f, 1f, 8f, -55f, -8f, -39f);
            previewLabel.alignment = TextAnchor.MiddleCenter;
            previewLabelObject = previewLabel.gameObject;

            var gestureViewport = CreateRect("Preview Gesture Viewport", root);
            Anchor(gestureViewport, 0f, 0f, 1f, 1f, 0f, 39f, 0f, -83f);
            var gestureImage = AddImage(gestureViewport, Color.clear);
            gestureImage.raycastTarget = true;
            var gestureInput = gestureViewport.gameObject.AddComponent<
                LovePlusInstructionPreviewInput>();
            gestureInput.Panned = HandlePreviewDrag;
            gestureInput.Pinched = ZoomPreviewByPinchDelta;
            gestureInput.Scrolled = ZoomPreviewByScroll;
            gestureInput.ResetRequested = ResetPreviewView;

            var statusPanel = CreateRect("Execution Status", root);
            Anchor(statusPanel, 0f, 0f, 1f, 0f, 8f, 39f, -8f, 87f);
            AddImage(statusPanel, new Color(0.05f, 0.08f, 0.08f, 0.72f));
            executionStatusPanel = statusPanel.gameObject;
            statusText = CreateText("Status Text", statusPanel, string.Empty, 7, Color.white);
            Stretch(statusText.rectTransform, 5f, 4f, -5f, -4f);
            statusText.alignment = TextAnchor.UpperLeft;
            statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            statusText.verticalOverflow = VerticalWrapMode.Truncate;

            var fashionPanel = CreateRect("Original Fashion State", root);
            Anchor(fashionPanel, 0f, 0f, 1f, 0f, 8f, 91f, -8f, 205f);
            AddImage(fashionPanel, new Color(0.08f, 0.13f, 0.12f, 0.82f));
            originalFashionPanel = fashionPanel.gameObject;
            originalFashionStateText = CreateText(
                "Original Fashion State Text",
                fashionPanel,
                string.Empty,
                6,
                new Color(0.82f, 1f, 0.94f));
            Stretch(originalFashionStateText.rectTransform, 5f, 4f, -5f, -4f);
            originalFashionStateText.alignment = TextAnchor.UpperLeft;
            originalFashionStateText.horizontalOverflow = HorizontalWrapMode.Wrap;
            originalFashionStateText.verticalOverflow = VerticalWrapMode.Truncate;

            commandInput = CreateSingleLineInput("Command Input", root);
            commandInputObject = commandInput.gameObject;
            Anchor(
                commandInput.GetComponent<RectTransform>(),
                0f, 0f, 1f, 0f, 7f, 7f, -7f, 35f);
            commandInput.onEndEdit.AddListener(SubmitCommand);

            var previewControls = CreateRect("Preview Controls", root);
            Anchor(previewControls, 0f, 1f, 1f, 1f, 7f, -82f, -7f, -59f);
            CreateButton(
                "Frame Whole Character", previewControls, "全身",
                0f, 0f, 1f / 6f, 1f, 0f, 0f, -2f, 0f,
                FrameWholeCharacter);
            var dragModeButton = CreateButton(
                "Preview Drag Mode", previewControls, "移动",
                1f / 6f, 0f, 2f / 6f, 1f, 2f, 0f, -2f, 0f,
                TogglePreviewDragMode);
            dragModeButtonText = dragModeButton.transform.Find("Label")?
                .GetComponent<Text>();
            CreateButton(
                "Zoom Out Preview", previewControls, "缩小",
                2f / 6f, 0f, 3f / 6f, 1f, 2f, 0f, -2f, 0f,
                () => ZoomPreviewByFactor(1.22f));
            CreateButton(
                "Zoom In Preview", previewControls, "放大",
                3f / 6f, 0f, 4f / 6f, 1f, 2f, 0f, -2f, 0f,
                () => ZoomPreviewByFactor(0.82f));
            CreateButton(
                "Reset Preview", previewControls, "复位",
                4f / 6f, 0f, 5f / 6f, 1f, 2f, 0f, -2f, 0f,
                ResetPreviewView);
            var immersiveButton = CreateButton(
                "Immersive Preview", previewControls, "沉浸",
                5f / 6f, 0f, 1f, 1f, 2f, 0f, 0f, 0f,
                ToggleImmersivePreview);
            immersiveButtonText = immersiveButton.transform.Find("Label")?
                .GetComponent<Text>();
        }

        public void PanPreview(Vector2 screenDelta)
        {
            if (previewCamera == null)
            {
                return;
            }
            var verticalWorldSize = previewCamera.orthographic
                ? 2f * previewCamera.orthographicSize
                : 2f * PreviewCharacterDistance() * Mathf.Tan(
                    previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var worldUnitsPerPixel = verticalWorldSize /
                Mathf.Max(1f, Screen.height);
            previewCamera.transform.position -= new Vector3(
                screenDelta.x * worldUnitsPerPixel,
                screenDelta.y * worldUnitsPerPixel,
                0f);
        }

        public void RotatePreview(Vector2 screenDelta)
        {
            if (previewCharacterRoot == null)
            {
                return;
            }
            previewCharacterRoot.transform.Rotate(
                Vector3.up,
                -screenDelta.x * 0.35f,
                Space.World);
        }

        public void TogglePreviewDragMode() =>
            SetPreviewRotationMode(!rotatePreviewDrag);

        public void ZoomPreviewByFactor(float factor)
        {
            if (previewCamera == null)
            {
                return;
            }
            if (previewCamera.orthographic)
            {
                previewCamera.orthographicSize = Mathf.Clamp(
                    previewCamera.orthographicSize * factor,
                    0.24f,
                    3.2f);
            }
            else
            {
                previewCamera.fieldOfView = Mathf.Clamp(
                    previewCamera.fieldOfView * factor,
                    10f,
                    90f);
            }
        }

        public void FrameWholeCharacter()
        {
            if (previewCamera == null || previewCharacterRoot == null)
            {
                return;
            }
            var renderers = previewCharacterRoot
                .GetComponentsInChildren<Renderer>(true)
                .Where(value => value.enabled && value.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
            {
                AppendStatus("⚠ 当前没有可取景的人物，请先执行 on(girl)。", false);
                return;
            }
            var bounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }
            var cameraPosition = previewCamera.transform.position;
            cameraPosition.x = bounds.center.x;
            cameraPosition.y = bounds.center.y;
            var verticalSize = bounds.extents.y * 1.12f;
            var horizontalSize = bounds.extents.x /
                Mathf.Max(0.1f, previewCamera.aspect) * 1.12f;
            LovePlusCharacterFraming.Orthographic(previewCamera,
                Mathf.Clamp(Mathf.Max(verticalSize, horizontalSize), .24f, 3.2f), cameraPosition);
        }

        public void ResetPreviewView()
        {
            if (!previewBaselineCaptured || previewCamera == null)
            {
                return;
            }
            previewCamera.transform.position = previewBaselineCameraPosition;
            previewCamera.orthographic = previewBaselineOrthographic;
            previewCamera.orthographicSize = previewBaselineOrthographicSize;
            previewCamera.fieldOfView = previewBaselineFieldOfView;
            if (previewCharacterRoot != null)
            {
                previewCharacterRoot.transform.rotation =
                    previewBaselineCharacterRotation;
            }
        }

        public void ToggleImmersivePreview() =>
            SetImmersivePreview(!immersivePreview);

        private void CapturePreviewBaseline()
        {
            if (previewCamera == null)
            {
                return;
            }
            previewBaselineCameraPosition = previewCamera.transform.position;
            previewBaselineOrthographic = previewCamera.orthographic;
            previewBaselineOrthographicSize = previewCamera.orthographicSize;
            previewBaselineFieldOfView = previewCamera.fieldOfView;
            previewBaselineCharacterRotation = previewCharacterRoot == null
                ? Quaternion.identity
                : previewCharacterRoot.transform.rotation;
            previewBaselineCaptured = true;
        }

        private void HandlePreviewDrag(Vector2 screenDelta)
        {
            if (rotatePreviewDrag)
            {
                RotatePreview(screenDelta);
            }
            else
            {
                PanPreview(screenDelta);
            }
        }

        private void SetPreviewRotationMode(bool enabled)
        {
            rotatePreviewDrag = enabled;
            if (dragModeButtonText != null)
            {
                dragModeButtonText.text = enabled ? "旋转" : "移动";
            }
        }

        private float PreviewCharacterDistance()
        {
            if (previewCharacterRoot == null)
            {
                return 5f;
            }
            return Mathf.Max(
                0.1f,
                Mathf.Abs(previewCamera.transform.position.z -
                    previewCharacterRoot.transform.position.z));
        }

        private void SetImmersivePreview(bool visible)
        {
            immersivePreview = visible;
            executionStatusPanel?.SetActive(!visible);
            originalFashionPanel?.SetActive(!visible);
            commandInputObject?.SetActive(!visible);
            previewLabelObject?.SetActive(!visible);
            if (immersiveButtonText != null)
            {
                immersiveButtonText.text = visible ? "退出沉浸" : "沉浸";
            }
        }

        private void ZoomPreviewByPinchDelta(float screenDelta)
        {
            ZoomPreviewByFactor(Mathf.Exp(-screenDelta * 0.004f));
        }

        private void ZoomPreviewByScroll(float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) > 0.01f)
            {
                ZoomPreviewByFactor(scrollDelta > 0f ? 0.88f : 1.12f);
            }
        }

        private void AppendStatus(string message, bool isError)
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            history.Add($"[{timestamp}] {message}");
            if (history.Count > 5)
            {
                history.RemoveAt(0);
            }
            statusText.text = string.Join("\n", history);
            statusText.color = isError ? Error : Color.white;
        }

        public void ResetOriginalFashionState()
        {
            originalFashionState?.Reset();
            originalDescriptorGirl = 0;
            lastOriginalDescriptorDiff = "尚无组件变化";
            RefreshOriginalFashionState();
        }

        public void ToggleOriginalFashionView()
        {
            showOriginalDescriptor = !showOriginalDescriptor;
            RefreshOriginalFashionState();
        }

        private void RefreshOriginalFashionState()
        {
            if (originalFashionStateText != null && originalFashionState != null)
            {
                originalFashionStateText.text = showOriginalDescriptor
                    ? OriginalFashionDescriptor + "\n" + lastOriginalDescriptorDiff
                    : originalFashionState.FormatAllCharacters();
            }
            if (fashionViewButtonText != null)
            {
                fashionViewButtonText.text = showOriginalDescriptor
                    ? "查看状态"
                    : "查看组件";
            }
        }

        private InputField CreateSingleLineInput(
            string name,
            RectTransform parent)
        {
            var rect = CreateRect(name, parent);
            var image = AddImage(rect, Color.white);
            var text = CreateText("Text", rect, string.Empty, 6, Ink);
            Stretch(text.rectTransform, 5f, 2f, -5f, -2f);
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            var placeholder = CreateText(
                "Placeholder",
                rect,
                "输入一条指令，按键盘“确定”执行",
                6,
                new Color(Ink.r, Ink.g, Ink.b, 0.48f));
            Stretch(placeholder.rectTransform, 5f, 2f, -5f, -2f);
            placeholder.alignment = TextAnchor.MiddleLeft;
            placeholder.horizontalOverflow = HorizontalWrapMode.Overflow;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;
            var input = rect.gameObject.AddComponent<InputField>();
            input.targetGraphic = image;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.text = string.Empty;
            input.lineType = InputField.LineType.SingleLine;
            input.characterLimit = 4096;
            return input;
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
            Anchor(rect, minX, minY, maxX, maxY, left, bottom, right, top);
            var image = AddImage(rect, new Color(0.88f, 0.96f, 0.94f, 1f));
            var labelText = CreateText("Label", rect, label, 8, Ink);
            Stretch(labelText.rectTransform);
            labelText.alignment = TextAnchor.MiddleCenter;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.92f, 1f, 0.98f);
            colors.pressedColor = Mint;
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                action();
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            });
            return button;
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

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return (RectTransform)result.transform;
        }

        private static Image AddImage(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private static void Stretch(RectTransform rect) =>
            Stretch(rect, 0f, 0f, 0f, 0f);

        private static void Stretch(
            RectTransform rect,
            float left,
            float bottom,
            float right,
            float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(right, top);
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

        private static string FormatValue(uint value) =>
            value >= 16
                ? $"0x{value:x8}"
                : value.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed class LovePlusInstructionPreviewInput : MonoBehaviour,
        IPointerDownHandler,
        IPointerUpHandler,
        IDragHandler,
        IScrollHandler,
        IPointerClickHandler
    {
        private readonly Dictionary<int, Vector2> pointers =
            new Dictionary<int, Vector2>();

        public Action<Vector2> Panned { get; set; }
        public Action<float> Pinched { get; set; }
        public Action<float> Scrolled { get; set; }
        public Action ResetRequested { get; set; }

        public void OnPointerDown(PointerEventData eventData)
        {
            pointers[eventData.pointerId] = eventData.position;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            pointers.Remove(eventData.pointerId);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (pointers.Count < 2)
            {
                pointers[eventData.pointerId] = eventData.position;
                Panned?.Invoke(eventData.delta);
                return;
            }

            var ids = pointers.Keys.Take(2).ToArray();
            var previousDistance = Vector2.Distance(
                pointers[ids[0]], pointers[ids[1]]);
            pointers[eventData.pointerId] = eventData.position;
            var currentDistance = Vector2.Distance(
                pointers[ids[0]], pointers[ids[1]]);
            Pinched?.Invoke(currentDistance - previousDistance);
        }

        public void OnScroll(PointerEventData eventData)
        {
            Scrolled?.Invoke(eventData.scrollDelta.y);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.clickCount >= 2)
            {
                ResetRequested?.Invoke();
            }
        }

        private void OnDisable()
        {
            pointers.Clear();
        }
    }
}
