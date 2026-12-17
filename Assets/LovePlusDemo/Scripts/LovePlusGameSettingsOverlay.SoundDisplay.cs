using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        private static readonly Vector2 SoundPanelSize = new Vector2(226, 450);
        private static readonly Color32 SettingLabelInk = new Color32(50, 52, 52, 255);
        private RectTransform soundPanel;
        private RectTransform soundPanelArea;
        private LovePlusTexturedButton everyTimeButton, onceButton;
        private LovePlusTexturedButton cgHd, cgOriginal, backgroundHd, backgroundOriginal;
        private LovePlusTexturedButton backgroundBlurOn, backgroundBlurOff;
#if UNITY_ANDROID || UNITY_EDITOR
        private Text frameRateValue;
        private LovePlusTexturedButton scaleDown, scaleUp, aaToggle;
        private UnityEngine.UI.Text scaleValue;
#endif
        private Text storyFontName;
        private Text interfaceFontName;
        private GameObject directAboutButton;

        private void BuildSoundDisplay()
        {
            var page = soundPage = CreateRectObject("Sound Display Page", overlayRoot.transform);
            Stretch((RectTransform)page.transform);
            LovePlusTitleBar.CreateScreen(page.transform, font, "Sound Display Title Bar", "声音显示");
            var safeArea = CreateRectObject("Sound Display Safe Area", page.transform);
            Stretch((RectTransform)safeArea.transform);
            safeArea.AddComponent<LovePlusSafeArea>();
            var root = safeArea.transform;
            soundPanelArea = (RectTransform)CreateRectObject("Sound Panel Area", root).transform;
            Stretch(soundPanelArea);
            soundPanelArea.offsetMin = new Vector2(0, 43);
            soundPanelArea.offsetMax = new Vector2(0, -40);
            var frame = LovePlusWindowFrame.Create(soundPanelArea, "Settings Panel", LovePlusWindowStyle.TelephonePlus,
                Vector2.zero, SoundPanelSize);
            soundPanel = frame.rectTransform;
            var panel = frame.transform;

            SectionLabel("Help View Label", "帮助视图", 204);
            everyTimeButton = HelpChoice("Every Time Button", "每次", -51, true);
            onceButton = HelpChoice("Once Button", "仅一次", 51, false);
            Divider("Help Divider", 159);

            SectionLabel("Text Speed Label", "文字显示速度", 138);
            textSpeedSlider = CreateSoundDisplaySlider(panel, "Text Speed Slider", 138, 4);
            textSpeedSlider.onValueChanged.AddListener(value =>
            {
                var speed = Mathf.RoundToInt(value);
                if (refreshing || speed == settings.TextSpeed) return;
                settings.TextSpeed = speed;
                RestartTextSpeedPreview();
                CommitChange();
            });
            BindSettingsSliderSound(textSpeedSlider);
            var previewBar = RoundedSurface(panel, "Text Speed Preview", new Vector2(0, 112),
                new Vector2(198, 23), 4, new Color32(88, 93, 95, 255));
            textSpeedPreview = AddText("Preview Text", previewBar.transform, string.Empty, 11, Color.white,
                Vector2.zero, new Vector2(182, 19), TextAnchor.MiddleLeft);
            textSpeedPreview.fontStyle = FontStyle.Normal;
            textSpeedPreview.GetComponent<Shadow>().enabled = false;
            textSpeedPreview.raycastTarget = false;

            storyFontName = FontRow("Story", "剧情字体", LovePlusFontRole.Story, 84);
            interfaceFontName = FontRow("Interface", "UI 字体", LovePlusFontRole.Interface, 61);
            Divider("Display Sound Divider", 44);

            bgmSlider = Volume("BGM", "BGM", 25, 0);
            soundEffectSlider = Volume("Sound Effect", "音量", 1, 1);
            voiceSlider = Volume("Voice", "语音", -23, 2);
            Divider("Sound Quality Divider", -42);

            SectionLabel("Picture Quality Heading", "高清素材", -61);
            SectionLabel("CG Quality Label", "CG图", -84, 10);
            cgHd = Choice("CG Redrawn", "重绘版", -51, -104, () => SetPictureQuality(false, true));
            cgOriginal = Choice("CG Original", "原版", 51, -104, () => SetPictureQuality(false, false));
            SectionLabel("Background Quality Label", "背景图", -128, 10);
            backgroundHd = Choice("Background Redrawn", "重绘版", -51, -148, () => SetPictureQuality(true, true));
            backgroundOriginal = Choice("Background Original", "原版", 51, -148, () => SetPictureQuality(true, false));
            SectionLabel("Background Blur Label", "背景虚化", -172, 10);
            backgroundBlurOn = Choice("Background Blur On", "开", -51, -192, () => SetBackgroundBlur(true));
            backgroundBlurOff = Choice("Background Blur Off", "关", 51, -192, () => SetBackgroundBlur(false));

            var back = LovePlusTexturedButton.CreateArced(root, font, "Settings Back Button", "返回",
                Vector2.zero, arcOnRight: true, onClick: BackFromCategory, height: 29);
            LovePlusButtonPressSound.Bind(back, () =>
            {
                if (navigationHost == LovePlusGameSettingsHost.Myroom) Play(cursorSound);
            });
            var backRect = (RectTransform)back.transform;
            backRect.anchorMin = backRect.anchorMax = backRect.pivot = Vector2.zero;
            backRect.anchoredPosition = Vector2.zero;
            skipModeButton = CreateOriginalTextButton("Myroom Skip Mode", root, "Skip 模式",
                Vector2.zero, new Vector2(76, 22), () =>
                {
                    var callback = enterSkip;
                    if (callback == null || !IsVisible) return;
                    Close();
                    callback();
                }, false).gameObject;
            PlaceSoundFooter(skipModeButton.transform, 71, 40);
            skipModeButton.SetActive(false);
            tutorialModeButton = CreateOriginalTextButton("Myroom Tutorial Button", root, "教程说明",
                Vector2.zero, new Vector2(76, 22), OpenTutorialBrowser, false).gameObject;
            PlaceSoundFooter(tutorialModeButton.transform, 71, 14);
            tutorialModeButton.SetActive(false);
            var aboutArc = LovePlusTexturedButton.CreateArced(root, font, "Settings About Button", "关于",
                Vector2.zero, arcOnRight: false, onClick: OpenAboutSubpage, height: 29);
            LovePlusButtonPressSound.Bind(aboutArc, () =>
            {
                if (navigationHost == LovePlusGameSettingsHost.Myroom) Play(cursorSound);
            });
            var aboutArcRect = (RectTransform)aboutArc.transform;
            aboutArcRect.anchorMin = aboutArcRect.anchorMax = aboutArcRect.pivot = new Vector2(1f, 0f);
            aboutArcRect.anchoredPosition = Vector2.zero;
            directAboutButton = aboutArc.gameObject;
            directAboutButton.SetActive(false);

            void SectionLabel(string name, string value, float y, int size = 11)
            {
                SettingsLabel(panel, name, value, size, new Vector2(-48, y),
                    new Vector2(102, 20), TextAnchor.MiddleLeft);
            }

            Text FontRow(string name, string label, LovePlusFontRole role, float y)
            {
                SettingsLabel(panel, name + " Font Label", label, 11, new Vector2(-70, y),
                    new Vector2(58, 20), TextAnchor.MiddleLeft);
                var value = SettingsLabel(panel, name + " Font Name", string.Empty, 11,
                    new Vector2(12, y), new Vector2(98, 20), TextAnchor.MiddleLeft);
                LovePlusFonts.Bind(value, font, role);
                value.resizeTextForBestFit = true;
                value.resizeTextMinSize = 8;
                value.resizeTextMaxSize = 11;
                LovePlusTexturedButton.Create(panel, font, name + " Font Settings", "设置",
                    new Vector2(81, y), new Vector2(38, 20), () => ShowFontSettings(role), fontSize: 10);
                return value;
            }

            LovePlusTexturedButton Choice(string name, string value, float x, float y, Action choose) =>
                LovePlusTexturedButton.Create(panel, font, name, value, new Vector2(x, y),
                    new Vector2(90, 24), choose, fontSize: 11);

            LovePlusTexturedButton HelpChoice(string name, string value, float x, bool everyTime)
            {
                var button = Choice(name, value, x, 180, () => SetHelpFrequency(everyTime));
                // Lyt_Opt_Scene changes the selected help option on touch-down (6c8ab0).
                LovePlusButtonPressSound.Bind(button, () => SetHelpFrequency(everyTime));
                return button;
            }

            void Divider(string name, float y) => AddSolidImage(name, panel,
                new Color32(204, 210, 211, 255), new Vector2(0, y), new Vector2(198, 1));

            Slider Volume(string name, string label, float y, int channel)
            {
                SectionLabel(name + " Label", label, y);
                var slider = CreateSoundDisplaySlider(panel, name + " Slider", y, 1);
                slider.onValueChanged.AddListener(value => SetVolume(channel, value));
                BindSettingsSliderSound(slider);
                return slider;
            }
        }

        private void BindSettingsSliderSound(Slider slider)
        {
            // Lyt_Opt_Sound and Lyt_Opt_Scene both call 6c45c8 on press
            // and 6c445c when the held slider changes.
            slider.gameObject.AddComponent<SettingsSliderSound>().Initialize(slider, () => Play(cursorSound));
        }

        private sealed class SettingsSliderSound : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
        {
            private Slider slider;
            private Action play;
            private int? pointerId;
            private float lastValue;

            public void Initialize(Slider target, Action playCursor)
            {
                slider = target;
                play = playCursor;
            }

            public void OnPointerDown(PointerEventData pointer)
            {
                if (pointer.button != PointerEventData.InputButton.Left || pointerId.HasValue || !slider.IsInteractable()) return;
                pointerId = pointer.pointerId;
                lastValue = slider.value;
                play();
            }

            public void OnDrag(PointerEventData pointer)
            {
                if (pointerId != pointer.pointerId || !slider.IsInteractable() || slider.value == lastValue) return;
                lastValue = slider.value;
                play();
            }

            public void OnPointerUp(PointerEventData pointer)
            {
                if (pointer.button == PointerEventData.InputButton.Left && pointerId == pointer.pointerId) pointerId = null;
            }

            private void OnDisable() => pointerId = null;
            private void OnApplicationFocus(bool focused)
            {
                if (!focused) pointerId = null;
            }
        }

        private Slider CreateSoundDisplaySlider(Transform panel, string name, float y, float maximum)
        {
            var root = (RectTransform)CreateRectObject(name, panel).transform;
            SetRect(root, new Vector2(43, y), new Vector2(122, 24));
            // The full row captures pointer presses. The knob and track share
            // the same endpoints in the inset handle area.
            root.gameObject.AddComponent<Image>().color = Color.clear;
            var track = RoundedSurface(root, "Slider Track", Vector2.zero, new Vector2(104, 5.5f), 2.75f,
                new Color32(53, 58, 59, 255));
            track.ConfigureBorder(2.75f, .7f, new Color32(169, 179, 181, 255), .5f);
            var handleArea = (RectTransform)CreateRectObject("Handle Slide Area", root).transform;
            handleArea.anchorMin = new Vector2(0, .5f);
            handleArea.anchorMax = new Vector2(1, .5f);
            handleArea.offsetMin = new Vector2(9, -8);
            handleArea.offsetMax = new Vector2(-9, 8);
            // Slider stretches its handle vertically to the handle area.
            var knob = RoundedSurface(handleArea, "Slider Knob", Vector2.zero, new Vector2(11, 0), 4,
                new Color32(245, 255, 255, 255));
            knob.ConfigureBorder(4, 2.2f, new Color32(47, 201, 208, 255), .8f);
            var slider = root.gameObject.AddComponent<Slider>();
            slider.targetGraphic = knob;
            slider.handleRect = knob.rectTransform;
            slider.maxValue = maximum;
            return slider;
        }

        private static LovePlusRoundedRectGraphic RoundedSurface(Transform parent, string name,
            Vector2 position, Vector2 size, float radius, Color color)
        {
            var surface = CreateRectObject(name, parent).AddComponent<LovePlusRoundedRectGraphic>();
            SetRect(surface.rectTransform, position, size);
            surface.Configure(radius);
            surface.color = color;
            surface.raycastTarget = false;
            return surface;
        }

        private Text SettingsLabel(Transform parent, string name, string value, int size,
            Vector2 position, Vector2 bounds, TextAnchor alignment)
        {
            var label = AddText(name, parent, value, size, SettingLabelInk, position, bounds, alignment);
            label.fontStyle = FontStyle.Normal;
            label.raycastTarget = false;
            label.GetComponent<Shadow>().enabled = false;
            return label;
        }

        private static void FitSettingsPanel(RectTransform panel, RectTransform area)
        {
            if (panel == null || !panel.gameObject.activeInHierarchy) return;
            var bounds = area.rect;
            var size = panel.sizeDelta;
            var scale = Mathf.Clamp(Mathf.Min(bounds.height / size.y, bounds.width / size.x), .05f, 1);
            if (!Mathf.Approximately(panel.localScale.x, scale))
                panel.localScale = Vector3.one * scale;
        }

        private static void PlaceSoundFooter(Transform item, float x, float y)
        {
            var rect = (RectTransform)item;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0);
            rect.anchoredPosition = new Vector2(x, y);
        }

        private void RefreshHelpButtons()
        {
            everyTimeButton.Selected = settings.ShowHelpEveryTime;
            onceButton.Selected = !settings.ShowHelpEveryTime;
        }

        private void RefreshPictureQualityButtons()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            hairQualityButton.Label.text = HairModes[settings.HairQuality] + "  ›";
            frameRateValue.text = settings.TargetFps + " FPS";
            scaleValue.text = settings.ResolutionPercent + "%";
            scaleDown.interactable = settings.ResolutionPercent > 50;
            scaleUp.interactable = settings.ResolutionPercent < 100;
            aaToggle.Selected = settings.WorldSamples > 1;
            aaToggle.Label.text = settings.WorldSamples > 1 ? $"MSAA {settings.WorldSamples}×" : "关闭";
#endif
            cgHd.Selected = settings.UseHighDefinitionCg;
            cgOriginal.Selected = !settings.UseHighDefinitionCg;
            backgroundHd.Selected = settings.UseHighDefinitionBackgrounds;
            backgroundOriginal.Selected = !settings.UseHighDefinitionBackgrounds;
            backgroundBlurOn.Selected = settings.BlurSceneBackgrounds;
            backgroundBlurOff.Selected = !settings.BlurSceneBackgrounds;
        }

        private void SetBackgroundBlur(bool enabled)
        {
            if (settings.BlurSceneBackgrounds == enabled) return;
            settings.BlurSceneBackgrounds = enabled;
            Play(cursorSound);
            RefreshPictureQualityButtons();
            CommitChange();
        }
    }
}
