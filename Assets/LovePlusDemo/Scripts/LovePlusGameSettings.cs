using System;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public enum LovePlusGameSettingsHost
    {
        Title,
        Myroom
    }

    [Serializable]
    public sealed class LovePlusGameSettingsState
    {
        public const int MinimumTextSpeed = 0;
        public const int MaximumTextSpeed = 4;
        public const int MinimumMicrophoneSensitivity = 1;
        public const int MaximumMicrophoneSensitivity = 4;
        internal const bool DefaultHelpEveryTime = false; // Original settings initializer 3d84d4 clears +0x20.

        public string InterfaceFontId = LovePlusFonts.DefaultInterface;
        public string StoryFontId = LovePlusFonts.DefaultStory;
        public bool ShowHelpEveryTime = DefaultHelpEveryTime;
        public int TextSpeed = 2;
        public float BgmVolume = 1f;
        public float SoundEffectVolume = 1f;
        public float VoiceVolume = 1f;
        public int MicrophoneSensitivity = 2;
        public bool UseHighDefinitionBackgrounds = true;
        public bool UseHighDefinitionCg = true;
        public bool BlurSceneBackgrounds;
        public int ResolutionPercent = 100;
        public int WorldSamples = 1;
        public int CharacterHeightPercent;
        public int CameraDistancePercent = 100;
        public bool OriginalCameraForInteraction = true;
        public bool OriginalCameraOnThreeFingers = true;
        public int HairQuality = 0; // 0 original, 1 exact specialization, 2 diffuse only
        public static bool ValidScale(int value) => value >= 50 && value <= 100 && value % 5 == 0;
        [Flags]
        public enum Optimization
        {
            None = 0, Character = 1, Background = 2, NearestMip = 4, SkipSpecular = 8,
            All = Character | Background | NearestMip | SkipSpecular
        }
        public Optimization Optimizations;
        public const int DefaultTargetFps = 60;
        private static readonly int[] FrameRates = { 30, 45, 48, 60, 72, 90, 120, 144 };
        public int TargetFps = DefaultTargetFps;

        public int StepFrameRate(int direction)
        {
            var index = Array.IndexOf(FrameRates, TargetFps);
            if (index < 0) return DefaultTargetFps;
            return FrameRates[(index + Math.Sign(direction) + FrameRates.Length) % FrameRates.Length];
        }
        public bool? DebugModeOverride;
        public bool ShowDebugFps = true;
        public bool DebugUnlockAllGallery;

        public static bool IsDefaultDebugEnvironment()
        {
            try { return Application.isEditor || Debug.isDebugBuild; }
            catch { return false; }
        }

        public bool IsDebugModeEnabled(bool defaultWhenUnset) =>
            DebugModeOverride ?? defaultWhenUnset;

        public bool EffectiveDebugMode =>
            DebugModeOverride ?? IsDefaultDebugEnvironment();

        public float TypewriterCharactersPerSecond
        {
            get
            {
                var speeds = new[] { 5f, 22f, 30f, 45f, 70f };
                return speeds[Mathf.Clamp(
                    TextSpeed,
                    MinimumTextSpeed,
                    MaximumTextSpeed)];
            }
        }

        public void Clamp()
        {
            if ((Optimizations & ~Optimization.All) != 0) Optimizations = Optimization.None;
            if (Array.IndexOf(FrameRates, TargetFps) < 0) TargetFps = DefaultTargetFps;
            CharacterHeightPercent = Mathf.Clamp(CharacterHeightPercent,
                -LovePlusCharacterFraming.HeightLimit, LovePlusCharacterFraming.HeightLimit);
            CameraDistancePercent = Mathf.Clamp(CameraDistancePercent,
                LovePlusCharacterFraming.Near, LovePlusCharacterFraming.Far);
            if (HairQuality < 0 || HairQuality > 2) HairQuality = 0;
            if (WorldSamples != 2 && WorldSamples != 4) WorldSamples = 1;
            if (!ValidScale(ResolutionPercent))
                ResolutionPercent = 100;
            if (string.IsNullOrWhiteSpace(InterfaceFontId)) InterfaceFontId = LovePlusFonts.DefaultInterface;
            if (string.IsNullOrWhiteSpace(StoryFontId)) StoryFontId = LovePlusFonts.DefaultStory;
            TextSpeed = Mathf.Clamp(
                TextSpeed,
                MinimumTextSpeed,
                MaximumTextSpeed);
            BgmVolume = Mathf.Clamp01(BgmVolume);
            SoundEffectVolume = Mathf.Clamp01(SoundEffectVolume);
            VoiceVolume = Mathf.Clamp01(VoiceVolume);
            MicrophoneSensitivity = Mathf.Clamp(
                MicrophoneSensitivity,
                MinimumMicrophoneSensitivity,
                MaximumMicrophoneSensitivity);
        }

        public void ResetToDefaults()
        {
            InterfaceFontId = LovePlusFonts.DefaultInterface;
            StoryFontId = LovePlusFonts.DefaultStory;
            ShowHelpEveryTime = DefaultHelpEveryTime;
            TextSpeed = 2;
            BgmVolume = 1f;
            SoundEffectVolume = 1f;
            VoiceVolume = 1f;
            MicrophoneSensitivity = 2;
            UseHighDefinitionBackgrounds = true;
            UseHighDefinitionCg = true;
            BlurSceneBackgrounds = false;
            ResetGraphics();
            DebugModeOverride = null;
            ShowDebugFps = true;
            DebugUnlockAllGallery = false;
        }

        internal bool ResetCameraByGesture()
        {
            if (!OriginalCameraOnThreeFingers ||
                (CharacterHeightPercent == 0 && CameraDistancePercent == 100)) return false;
            CharacterHeightPercent = 0;
            CameraDistancePercent = 100;
            return true;
        }

        public void ResetGraphics()
        {
            Optimizations = Optimization.None;
            TargetFps = DefaultTargetFps;
            CharacterHeightPercent = 0;
            CameraDistancePercent = 100;
            OriginalCameraForInteraction = OriginalCameraOnThreeFingers = true;
            HairQuality = 0;
            WorldSamples = 1;
            ResolutionPercent = 100;
        }
    }

    public static class LovePlusGameSettingsStore
    {
        private const string Prefix = "LovePlus.Settings.";
        private const string HighDefinitionAllKey = Prefix + "HighDefinitionAll";
        // The older HelpEveryTime key also saved the incorrect default when
        // players changed unrelated settings. Start at the native default.
        private const string HelpFrequencyKey = Prefix + "HelpFrequency";
        private const string DebugModeOverrideKey = Prefix + "DebugModeOverride";
        private const string ShowDebugFpsKey = Prefix + "ShowDebugFps";
        private const string DebugUnlockAllGalleryKey = Prefix + "DebugUnlockAllGallery";

        public static LovePlusGameSettingsState Load() => Load(PlayerPrefs.GetInt, PlayerPrefs.GetFloat, PlayerPrefs.HasKey, PlayerPrefs.GetString);

        internal static LovePlusGameSettingsState Load(Func<string, int, int> readInt,
            Func<string, float, float> readFloat, Func<string, bool> hasKey,
            Func<string, string, string> readString = null)
        {
            var legacyHighDefinitionAssets = readInt(
                Prefix + "HighDefinitionAssets",
                1);
            var settings = new LovePlusGameSettingsState
            {
                InterfaceFontId = readString?.Invoke(Prefix + "InterfaceFont", LovePlusFonts.DefaultInterface) ?? LovePlusFonts.DefaultInterface,
                StoryFontId = readString?.Invoke(Prefix + "StoryFont", LovePlusFonts.DefaultStory) ?? LovePlusFonts.DefaultStory,
                ShowHelpEveryTime = readInt(HelpFrequencyKey, LovePlusGameSettingsState.DefaultHelpEveryTime ? 1 : 0) != 0,
                TextSpeed = readInt(Prefix + "TextSpeed", 2),
                BgmVolume = readFloat(Prefix + "BgmVolume", 1f),
                SoundEffectVolume = readFloat(Prefix + "SeVolume", 1f),
                VoiceVolume = readFloat(Prefix + "VoiceVolume", 1f),
                MicrophoneSensitivity = readInt(
                    Prefix + "MicrophoneSensitivity",
                    2),
                UseHighDefinitionBackgrounds = readInt(
                    Prefix + "HighDefinitionBackgrounds",
                    legacyHighDefinitionAssets) != 0,
                UseHighDefinitionCg = readInt(
                    Prefix + "HighDefinitionCg",
                    legacyHighDefinitionAssets) != 0,
                Optimizations = (LovePlusGameSettingsState.Optimization)readInt(Prefix + "Optimizations", 0),
                TargetFps = readInt(Prefix + "TargetFps", LovePlusGameSettingsState.DefaultTargetFps),
                OriginalCameraForInteraction = readInt(Prefix + "OriginalCameraForInteraction", 1) != 0,
                OriginalCameraOnThreeFingers = readInt(Prefix + "OriginalCameraOnThreeFingers", 1) != 0,
                CharacterHeightPercent = readInt(Prefix + "CharacterHeightPercent", 0),
                CameraDistancePercent = readInt(Prefix + "CameraDistancePercent", 100),
                HairQuality = readInt(Prefix + "HairQuality", 0),
                WorldSamples = readInt(Prefix + "WorldSamples", readInt(Prefix + "WorldAA", 0) == 1 ? 4 : 1),
                ResolutionPercent = readInt(Prefix + "ResolutionPercent", 100),
                BlurSceneBackgrounds = readInt(Prefix + "BlurSceneBackgrounds", 0) != 0,
                DebugModeOverride = hasKey(DebugModeOverrideKey)
                    ? readInt(DebugModeOverrideKey, 0) != 0
                    : (bool?)null,
                ShowDebugFps = readInt(ShowDebugFpsKey, 1) != 0,
                DebugUnlockAllGallery = readInt(DebugUnlockAllGalleryKey, 0) != 0
            };
            if (hasKey(HighDefinitionAllKey))
                settings.UseHighDefinitionBackgrounds = settings.UseHighDefinitionCg = readInt(HighDefinitionAllKey, 1) != 0;
            settings.Clamp();
            return settings;
        }

        public static void Save(LovePlusGameSettingsState settings) => Save(settings,
            PlayerPrefs.SetInt, PlayerPrefs.SetFloat, PlayerPrefs.DeleteKey, PlayerPrefs.Save, PlayerPrefs.SetString);

        internal static void Save(LovePlusGameSettingsState settings, Action<string, int> writeInt,
            Action<string, float> writeFloat, Action<string> deleteKey, Action commit,
            Action<string, string> writeString = null)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }
            settings.Clamp();
            writeString?.Invoke(Prefix + "InterfaceFont", settings.InterfaceFontId);
            writeString?.Invoke(Prefix + "StoryFont", settings.StoryFontId);
            writeInt(HelpFrequencyKey, settings.ShowHelpEveryTime ? 1 : 0);
            writeInt(Prefix + "TextSpeed", settings.TextSpeed);
            writeFloat(Prefix + "BgmVolume", settings.BgmVolume);
            writeFloat(Prefix + "SeVolume", settings.SoundEffectVolume);
            writeFloat(Prefix + "VoiceVolume", settings.VoiceVolume);
            writeInt(
                Prefix + "MicrophoneSensitivity",
                settings.MicrophoneSensitivity);
            writeInt(
                Prefix + "HighDefinitionBackgrounds",
                settings.UseHighDefinitionBackgrounds ? 1 : 0);
            writeInt(
                Prefix + "HighDefinitionCg",
                settings.UseHighDefinitionCg ? 1 : 0);
            writeInt(Prefix + "Optimizations", (int)settings.Optimizations);
            writeInt(Prefix + "TargetFps", settings.TargetFps);
            writeInt(Prefix + "OriginalCameraForInteraction", settings.OriginalCameraForInteraction ? 1 : 0);
            writeInt(Prefix + "OriginalCameraOnThreeFingers", settings.OriginalCameraOnThreeFingers ? 1 : 0);
            writeInt(Prefix + "CharacterHeightPercent", settings.CharacterHeightPercent);
            writeInt(Prefix + "CameraDistancePercent", settings.CameraDistancePercent);
            writeInt(Prefix + "HairQuality", settings.HairQuality);
            writeInt(Prefix + "WorldSamples", settings.WorldSamples);
            writeInt(Prefix + "ResolutionPercent", settings.ResolutionPercent);
            writeInt(Prefix + "BlurSceneBackgrounds", settings.BlurSceneBackgrounds ? 1 : 0);
            if (settings.DebugModeOverride.HasValue)
                writeInt(DebugModeOverrideKey, settings.DebugModeOverride.Value ? 1 : 0);
            else
                deleteKey(DebugModeOverrideKey);
            writeInt(ShowDebugFpsKey, settings.ShowDebugFps ? 1 : 0);
            writeInt(DebugUnlockAllGalleryKey, settings.DebugUnlockAllGallery ? 1 : 0);
            deleteKey(HighDefinitionAllKey);
            commit();
        }
    }

    /// <summary>
    /// The shared sound and display settings for Title and Myroom.
    ///
    /// code.bin constructs Lyt_Opt_Scene at 0x002d3180 and Lyt_Opt_Sound at
    /// 0x002d3cb0. The display slider is a five-step 0..4 value; the microphone
    /// branch at 0x002d3c08 clamps its value to 1..4.
    /// </summary>
    public sealed partial class LovePlusGameSettingsOverlay : MonoBehaviour
    {
        private const string ResourceRoot = "LovePlusDemo/UI/Option/";
        private const string TextSpeedPreviewMessage = "文字显示速度预览";
        private static readonly Color Ink = new Color(0.12f, 0.16f, 0.17f);

        private GameObject overlayRoot;
        private Image blocker;
        private GameObject[] hiddenHostObjects = Array.Empty<GameObject>();
        private bool[] hiddenHostObjectStates = Array.Empty<bool>();
        private Font font;
        private LovePlusGameSettingsState settings;
        private Action<LovePlusGameSettingsState> changed;
        private Action closed;
        private Action enterSkip;
        private GameObject skipModeButton;
        private GameObject tutorialModeButton;
        public Func<LovePlus.Scenario.LovePlusGuideState> GuideProvider { get; set; }
        public Action OnTutorialStateChanged { get; set; }
        private Action<uint> playSoundEffect;
        private const uint confirmSound = 0x01000317u;
        private const uint cursorSound = 0x01000319u;
        private const uint cancelSound = 0x0100031bu;
        private Slider textSpeedSlider;
        private Slider bgmSlider;
        private Slider soundEffectSlider;
        private Slider voiceSlider;
        private Text textSpeedPreview;
        private float textSpeedPreviewSeconds;
        private int textSpeedPreviewCharacters = -1;
        private bool refreshing;

        public Func<Action, bool> TryTitlePageTransition { get; set; }
        private LovePlusGameSettingsHost navigationHost;
        private bool TryTransition(Action navigation) => navigationHost == LovePlusGameSettingsHost.Title &&
            TryTitlePageTransition?.Invoke(navigation) == true;

        public bool IsVisible => overlayRoot != null && overlayRoot.activeSelf;
        public LovePlusGameSettingsState Settings => settings;

        public void Initialize(
            Transform parent,
            Font uiFont,
            LovePlusGameSettingsState initialSettings,
            Action<LovePlusGameSettingsState> onChanged,
            Action<uint> onSoundEffect = null)
        {
            if (parent == null)
            {
                throw new ArgumentNullException(nameof(parent));
            }
            font = uiFont ?? throw new ArgumentNullException(nameof(uiFont));
            settings = initialSettings ?? throw new ArgumentNullException(nameof(initialSettings));
            settings.Clamp();
            LovePlusFonts.Configure(settings);
            changed = onChanged;
            playSoundEffect = onSoundEffect;
            Build(parent);
            RefreshControls();
            overlayRoot.SetActive(false);
        }

        public void Show(Action onClosed) =>
            Show(LovePlusGameSettingsHost.Title, onClosed);

        // The portrait settings surface combines the original option subpages.
        // Mode selection stays a host callback; the component never owns saves.
        public void ShowMyroom(Action onClosed, Action onEnterSkip, params GameObject[] hideWhileOpen)
        {
            Show(LovePlusGameSettingsHost.Myroom, onClosed, hideWhileOpen);
            enterSkip = onEnterSkip;
            skipModeButton.SetActive(enterSkip != null);
        }

        public void Show(
            LovePlusGameSettingsHost host,
            Action onClosed,
            params GameObject[] hideWhileOpen)
        {
            if (overlayRoot == null)
            {
                throw new InvalidOperationException("Settings overlay is not initialized.");
            }
            CloseSubpageImmediately();
            DismissGraphicsModalImmediately();
            fromCategoryMenu = false;
            SelectCategory(soundPage);
            navigationHost = host;
            debugMenuFromHost = false;
            aboutFromHost = false;
            debugMenuRoot.GetComponent<Image>().color = new Color32(231, 246, 245, 255);
            if (aboutPageRoot != null)
                aboutPageRoot.GetComponent<Image>().color = Color.clear;
            enterSkip = null;
            skipModeButton.SetActive(false);
            tutorialModeButton?.SetActive(false);
            directAboutButton?.SetActive(false);
            closed = onClosed;
            HideHostObjects(hideWhileOpen);
            RefreshControls();
            RestartTextSpeedPreview();
            overlayRoot.SetActive(true);
            overlayRoot.transform.SetAsLastSibling();
        }

        public void Close()
        {
            if (!IsVisible)
            {
                return;
            }
            if (TryTransition(Close)) return;
            Play(cancelSound);
            CloseSubpageImmediately();
            overlayRoot.SetActive(false);
            RestoreHostObjects();
            var callback = closed;
            closed = null;
            enterSkip = null;
            callback?.Invoke();
        }

        public void HideImmediately()
        {
            CloseSubpageImmediately();
            DismissGraphicsModalImmediately();
            if (overlayRoot != null)
            {
                overlayRoot.SetActive(false);
            }
            RestoreHostObjects();
            closed = null;
            enterSkip = null;
        }

        private void Update()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            if (labRunning) { TickLab(); return; }
#endif
            if (!IsVisible || textSpeedPreview == null)
            {
                return;
            }
            var charactersPerSecond = settings.TypewriterCharactersPerSecond;
            var typingSeconds = TextSpeedPreviewMessage.Length / charactersPerSecond;
            var cycleSeconds = typingSeconds + 0.85f;
            textSpeedPreviewSeconds = Mathf.Repeat(
                textSpeedPreviewSeconds + Time.unscaledDeltaTime,
                cycleSeconds);
            var characterCount = Mathf.Clamp(
                Mathf.FloorToInt(textSpeedPreviewSeconds * charactersPerSecond),
                0,
                TextSpeedPreviewMessage.Length);
            if (characterCount == textSpeedPreviewCharacters)
            {
                return;
            }
            textSpeedPreviewCharacters = characterCount;
            textSpeedPreview.text = TextSpeedPreviewMessage.Substring(0, characterCount);
        }

        private void Build(Transform parent)
        {
            overlayRoot = CreateRectObject("Game Settings Overlay", parent);
            Stretch((RectTransform)overlayRoot.transform);
            blocker = overlayRoot.AddComponent<Image>();
            blocker.color = Color.clear;
            BuildSoundDisplay();
            BuildGraphics();
#if UNITY_ANDROID || UNITY_EDITOR
            BuildOptimizationPage();
#endif
            BuildFontSettings();
            BuildComponentPreview();
            BuildTutorialBrowser();
            BuildAboutPage();
        }

        private void HideHostObjects(GameObject[] objects)
        {
            RestoreHostObjects();
            hiddenHostObjects = objects ?? Array.Empty<GameObject>();
            hiddenHostObjectStates = new bool[hiddenHostObjects.Length];
            for (var index = 0; index < hiddenHostObjects.Length; index++)
            {
                var target = hiddenHostObjects[index];
                if (target == null)
                {
                    continue;
                }
                hiddenHostObjectStates[index] = target.activeSelf;
                target.SetActive(false);
            }
        }

        private void RestoreHostObjects()
        {
            for (var index = 0; index < hiddenHostObjects.Length; index++)
            {
                if (hiddenHostObjects[index] != null)
                {
                    hiddenHostObjects[index].SetActive(hiddenHostObjectStates[index]);
                }
            }
            hiddenHostObjects = Array.Empty<GameObject>();
            hiddenHostObjectStates = Array.Empty<bool>();
        }

        private Button CreateOriginalTextButton(
            string name,
            Transform parent,
            string label,
            Vector2 position,
            Vector2 size,
            Action action,
            bool playConfirmSound = true,
            bool regularLabel = false)
        {
            var root = CreateRectObject(name, parent);
            SetRect((RectTransform)root.transform, position, size);
            var shadow = AddImage(
                "Original Shadow",
                root.transform,
                "LovePlusDemo/UI/Title/Com_btn_Shadow",
                Vector2.zero,
                size);
            shadow.preserveAspect = false;
            shadow.raycastTarget = false;
            var background = AddImage(
                "Original Base",
                root.transform,
                "LovePlusDemo/UI/Title/Com_btn_base",
                Vector2.zero,
                size - new Vector2(2f, 2f));
            background.preserveAspect = false;
            var text = AddText(
                "Label",
                root.transform,
                label,
                8,
                Ink,
                Vector2.zero,
                size,
                TextAnchor.MiddleCenter);
            if (regularLabel)
            {
                text.fontStyle = FontStyle.Normal;
                text.fontSize = 10;
                text.GetComponent<Shadow>().enabled = false;
            }
            text.raycastTarget = false;
            var button = root.AddComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.ColorTint;
            button.onClick.AddListener(() =>
            {
                if (playConfirmSound)
                {
                    Play(confirmSound);
                }
                action();
            });
            return button;
        }

        private void SetHelpFrequency(bool everyTime)
        {
            if (settings.ShowHelpEveryTime == everyTime)
            {
                return;
            }
            settings.ShowHelpEveryTime = everyTime;
            Play(cursorSound);
            RefreshHelpButtons();
            CommitChange();
        }

        private void SetVolume(int channel, float value)
        {
            if (refreshing)
            {
                return;
            }
            switch (channel)
            {
                case 0:
                    settings.BgmVolume = value;
                    break;
                case 1:
                    settings.SoundEffectVolume = value;
                    break;
                case 2:
                    settings.VoiceVolume = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(channel));
            }
            CommitChange();
        }

        private void SetPictureQuality(bool background, bool highDefinition)
        {
            if (background)
            {
                if (settings.UseHighDefinitionBackgrounds == highDefinition) return;
                settings.UseHighDefinitionBackgrounds = highDefinition;
            }
            else
            {
                if (settings.UseHighDefinitionCg == highDefinition) return;
                settings.UseHighDefinitionCg = highDefinition;
            }
            Play(cursorSound);
            RefreshPictureQualityButtons();
            CommitChange();
        }

        private void CommitChange()
        {
            settings.Clamp();
            LovePlusFonts.Configure(settings);
            changed?.Invoke(settings);
        }

        private void RefreshControls()
        {
            refreshing = true;
            settings.Clamp();
            RefreshHelpButtons();
            textSpeedSlider.value = settings.TextSpeed;
            bgmSlider.value = settings.BgmVolume;
            soundEffectSlider.value = settings.SoundEffectVolume;
            voiceSlider.value = settings.VoiceVolume;
            RefreshPictureQualityButtons();
            RefreshFontControls();
            RefreshAboutControls();
            RefreshDebugFpsToggle();
            RestartTextSpeedPreview();
            refreshing = false;
        }

        private void RestartTextSpeedPreview()
        {
            textSpeedPreviewSeconds = 0f;
            textSpeedPreviewCharacters = 0;
            if (textSpeedPreview != null)
            {
                textSpeedPreview.text = string.Empty;
            }
        }

        private void Play(uint selector) => playSoundEffect?.Invoke(selector);

        private Image AddImage(
            string name,
            Transform parent,
            string resource,
            Vector2 position,
            Vector2 size)
        {
            var root = CreateRectObject(name, parent);
            SetRect((RectTransform)root.transform, position, size);
            var image = root.AddComponent<LovePlusHighDefinitionUiImage>();
            image.sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(resource);
            image.preserveAspect = true;
            return image;
        }

        private Image AddSolidImage(
            string name,
            Transform parent,
            Color color,
            Vector2 position,
            Vector2 size)
        {
            var root = CreateRectObject(name, parent);
            SetRect((RectTransform)root.transform, position, size);
            var image = root.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Text AddText(
            string name,
            Transform parent,
            string value,
            int fontSize,
            Color color,
            Vector2 position,
            Vector2 size,
            TextAnchor alignment)
        {
            var root = CreateRectObject(name, parent);
            SetRect((RectTransform)root.transform, position, size);
            var text = root.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.color = color;
            text.alignment = alignment;
            text.text = value;
            text.supportRichText = false;
            var shadow = root.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.24f);
            shadow.effectDistance = new Vector2(0.7f, -0.7f);
            return text;
        }

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return result;
        }

        private static void SetRect(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
