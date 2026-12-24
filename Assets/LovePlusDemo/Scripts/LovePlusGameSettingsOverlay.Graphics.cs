using System;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        private GameObject soundPage, graphicsPage, categoryPage;
        private RectTransform graphicsPanel, graphicsArea;
        private GameObject graphicsModalRoot;
        private RectTransform graphicsModalArea;
        private RectTransform graphicsBackendDialogPanel;
        private GameObject graphicsNoticeRoot;
        private LovePlusInformationDialog graphicsNoticeDialog;
        private bool fromCategoryMenu;

        public void ShowGraphics(LovePlusGameSettingsHost host, Action onClosed, params GameObject[] hidden)
        {
            Show(host, onClosed, hidden);
            SelectCategory(graphicsPage);
        }

        public void ShowCategories()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            fromCategoryMenu = true;
            SelectCategory(categoryPage);
#else
            SetDirectAboutEntryVisible(true);
#endif
        }

        private void SelectCategory(GameObject page)
        {
            DismissGraphicsModalImmediately();
            soundPage.SetActive(page == soundPage);
            graphicsPage.SetActive(page == graphicsPage);
            categoryPage.SetActive(page == categoryPage);
        }

        private void BackFromCategory()
        {
            if (IsGraphicsModalVisible)
            {
                Play(cancelSound);
                DismissGraphicsModalImmediately();
                return;
            }
            if (fromCategoryMenu && !categoryPage.activeSelf) SelectCategory(categoryPage);
            else Close();
        }

        public bool IsGraphicsModalVisible =>
            (graphicsModalRoot != null && graphicsModalRoot.activeSelf) ||
            (graphicsNoticeRoot != null && graphicsNoticeRoot.activeSelf);

        private void DismissGraphicsModalImmediately()
        {
            if (graphicsModalRoot != null) graphicsModalRoot.SetActive(false);
            if (graphicsNoticeRoot != null) graphicsNoticeRoot.SetActive(false);
        }

#if UNITY_ANDROID || UNITY_EDITOR
        private static readonly string[] HairModes = { "原版", "优化", "极速" };
        private static readonly string[] BackendChoices = { "自动（Unity 默认）", "Vulkan", "OpenGL ES 3" };
        private LovePlusTexturedButton hairQualityButton;
        private LovePlusTexturedButton graphicsBackendButton;
        private readonly LovePlusOptionMenuItem[] backendOptionItems = new LovePlusOptionMenuItem[3];
        private int pendingBackendChoice;
        private int editorBackendChoice;

        private int ReadGraphicsBackendChoice()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity != null) return Mathf.Clamp(activity.Call<int>("getGraphicsBackendChoice"), 0, BackendChoices.Length - 1);
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_GRAPHICS_BACKEND_READ: " + error.Message);
            }
            return 0;
#else
            return Mathf.Clamp(editorBackendChoice, 0, BackendChoices.Length - 1);
#endif
        }

        private bool WriteGraphicsBackendChoice(int choice)
        {
            choice = Mathf.Clamp(choice, 0, BackendChoices.Length - 1);
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                return activity != null && activity.Call<bool>("setGraphicsBackendChoice", choice);
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_GRAPHICS_BACKEND_WRITE: " + error.Message);
                return false;
            }
#else
            editorBackendChoice = choice;
            return true;
#endif
        }

        private bool ResetGraphicsBackendChoice()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                return activity != null && activity.Call<bool>("resetGraphicsBackend");
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_GRAPHICS_BACKEND_RESET: " + error.Message);
                return false;
            }
#else
            if (editorBackendChoice == 0) return false;
            editorBackendChoice = 0;
            return true;
#endif
        }

        private void OpenGraphicsBackendDialog()
        {
            if (graphicsModalRoot == null) return;
            if (graphicsNoticeRoot != null) graphicsNoticeRoot.SetActive(false);
            pendingBackendChoice = ReadGraphicsBackendChoice();
            RefreshGraphicsBackendOptionSelection();
            graphicsModalRoot.SetActive(true);
            graphicsModalRoot.transform.SetAsLastSibling();
            Play(cursorSound);
        }

        private void RefreshGraphicsBackendOptionSelection()
        {
            for (var i = 0; i < backendOptionItems.Length; i++)
                if (backendOptionItems[i] != null)
                    backendOptionItems[i].Selected = i == pendingBackendChoice;
        }

        private void ConfirmGraphicsBackendSelection()
        {
            var chosen = Mathf.Clamp(pendingBackendChoice, 0, BackendChoices.Length - 1);
            var ok = WriteGraphicsBackendChoice(chosen);
            if (graphicsModalRoot != null) graphicsModalRoot.SetActive(false);
            Play(confirmSound);
            ShowGraphicsNotice(ok
                ? "下次启动使用：\n" + BackendChoices[chosen] + "\n\n完全退出并重新打开游戏后生效。"
                : "图形接口设置保存失败，请重试。");
        }

        private void ShowGraphicsNotice(string message)
        {
            if (graphicsNoticeRoot == null || graphicsNoticeDialog == null) return;
            if (graphicsModalRoot != null) graphicsModalRoot.SetActive(false);
            graphicsNoticeRoot.SetActive(true);
            graphicsNoticeRoot.transform.SetAsLastSibling();
            graphicsNoticeDialog.ShowAcknowledgement(message, () =>
            {
                if (graphicsNoticeRoot != null) graphicsNoticeRoot.SetActive(false);
            }, "确定");
        }
#endif

        private void BuildGraphics()
        {
            categoryPage = CreateRectObject("Settings Categories", overlayRoot.transform);
            Stretch((RectTransform)categoryPage.transform);
            LovePlusTitleBar.Create(categoryPage.transform, font, "Category Title", "选项菜单");
            var menu = Area(categoryPage, "Category Area");
            LovePlusOptionMenuItem.Create(menu, font, "Room Sound", "声音显示", new Vector2(0, 56),
                () => SelectCategory(soundPage), alignment: TextAnchor.MiddleCenter);
#if UNITY_ANDROID || UNITY_EDITOR
            LovePlusOptionMenuItem.Create(menu, font, "Room Graphics", "画质设置", Vector2.zero,
                () => SelectCategory(graphicsPage), alignment: TextAnchor.MiddleCenter);
#endif
            LovePlusOptionMenuItem.Create(menu, font, "Room About", "关于", new Vector2(0, -56),
                OpenAboutSubpage, alignment: TextAnchor.MiddleCenter);
            Back(menu, "Category Back");
            categoryPage.SetActive(false);

            graphicsPage = CreateRectObject("Graphics Page", overlayRoot.transform);
            Stretch((RectTransform)graphicsPage.transform);
            LovePlusTitleBar.Create(graphicsPage.transform, font, "Graphics Title", "画质设置");
            var safe = Area(graphicsPage, "Graphics Safe Area");
            Back(safe, "Graphics Back");
            graphicsArea = (RectTransform)CreateRectObject("Graphics Area", safe).transform;
            Stretch(graphicsArea);
            graphicsArea.offsetMin = new Vector2(0, 40);
            graphicsArea.offsetMax = new Vector2(0, -40);
#if UNITY_ANDROID || UNITY_EDITOR
            const float height = 316;
#else
            const float height = 150;
#endif
            graphicsPanel = LovePlusWindowFrame.Create(graphicsArea, "Graphics Panel",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, height)).rectTransform;
            var panel = graphicsPanel;
#if UNITY_ANDROID || UNITY_EDITOR
            SettingsLabel(panel, "Frame Rate Label", "目标帧率", 11, new Vector2(-70, 131),
                new Vector2(58, 20), TextAnchor.MiddleLeft);
            frameRateValue = SettingsLabel(panel, "Frame Rate Value", "", 11, new Vector2(32, 131),
                new Vector2(62, 20), TextAnchor.MiddleCenter);
            FrameRateButton("Previous", "<", -19, -1);
            FrameRateButton("Next", ">", 83, 1);

            void FrameRateButton(string id, string label, float x, int direction) =>
                LovePlusTexturedButton.Create(panel, font, "Frame Rate " + id, label,
                    new Vector2(x, 131), new Vector2(33, 23), () =>
                    {
                        settings.TargetFps = settings.StepFrameRate(direction);
                        Play(cursorSound);
                        RefreshPictureQualityButtons();
                        CommitChange();
                    }, fontSize: 12);
            SettingsLabel(panel, "Resolution Label", "3D分辨率", 11, new Vector2(-72, 94),
                new Vector2(56, 20), TextAnchor.MiddleLeft);
            scaleDown = LovePlusTexturedButton.Create(panel, font, "Resolution Down", "-",
                new Vector2(-21, 94), new Vector2(40, 22), () => StepScale(-5), fontSize: 14);
            scaleValue = SettingsLabel(panel, "Resolution Value", "", 12, new Vector2(29, 94),
                new Vector2(54, 20), TextAnchor.MiddleCenter);
            scaleUp = LovePlusTexturedButton.Create(panel, font, "Resolution Up", "+",
                new Vector2(79, 94), new Vector2(40, 22), () => StepScale(5), fontSize: 14);
            void StepScale(int delta)
            {
                int next = settings.ResolutionPercent + delta;
                if (!LovePlusGameSettingsState.ValidScale(next)) return;
                settings.ResolutionPercent = next;
                Play(cursorSound);
                RefreshPictureQualityButtons();
                CommitChange();
            }
            RowLabel("AA Label", "抗锯齿", 57);
            aaToggle = LovePlusTexturedButton.Create(panel, font, "World AA", "抗锯齿 关",
                new Vector2(32, 57), new Vector2(134, 25), () =>
                {
                    settings.WorldSamples = settings.WorldSamples == 1 ? 2 : settings.WorldSamples == 2 ? 4 : 1;
                    Play(cursorSound);
                    RefreshPictureQualityButtons();
                    CommitChange();
                }, fontSize: 11);
            var actual = SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
                ? "OpenGL ES 3" : SystemInfo.graphicsDeviceType.ToString();
            RowLabel("Graphics Backend Label", "图形接口", 20);
            graphicsBackendButton = LovePlusTexturedButton.Create(panel, font, "Graphics Backend", actual + "  ›",
                new Vector2(32, 20), new Vector2(134, 25), OpenGraphicsBackendDialog, fontSize: 11);
            RowLabel("Hair Quality Label", "头发画质", -17);
            hairQualityButton = LovePlusTexturedButton.Create(panel, font, "Hair Quality", "原版",
                new Vector2(32, -17), new Vector2(134, 25), () =>
                {
                    settings.HairQuality = (settings.HairQuality + 1) % HairModes.Length;
                    Play(cursorSound);
                    RefreshPictureQualityButtons();
                    CommitChange();
                }, fontSize: 11);
            Rule("Test Divider", -42);
            LovePlusTexturedButton.Create(panel, font, "Experimental Optimizations", "实验性优化  ›",
                new Vector2(0, -65), new Vector2(198, 29), OpenOptimizations, fontSize: 11);
            LovePlusTexturedButton.Create(panel, font, "Developer Tools", "开发者工具  ›",
                new Vector2(51, -100), new Vector2(96, 29), OpenTools, fontSize: 11);
            LovePlusTexturedButton.Create(panel, font, "Character Framing", "人物镜头  ›",
                new Vector2(-51, -100), new Vector2(96, 29), () =>
                {
                    framingPreview = true;
                    ShowSubpage(labPage);
                }, fontSize: 11);
            LovePlusTexturedButton.Create(panel, font, "Reset Graphics", "恢复默认画质",
                new Vector2(0, -134), new Vector2(198, 25), () =>
                {
                    var backendReset = ResetGraphicsBackendChoice();
                    settings.ResetGraphics();
                    Shader.SetGlobalFloat(DiagnosticKey, 0);
                    RefreshPictureQualityButtons();
                    RefreshOptimizations();
                    CommitChange();
                    Play(cursorSound);
                    if (backendReset)
                        ShowGraphicsNotice("已恢复默认画质。\n下次启动将自动选择图形接口。");
                }, fontSize: 11);
            void Rule(string id, int y) => AddSolidImage(id, panel, new Color32(204, 210, 211, 255),
                new Vector2(0, y), new Vector2(198, 1));
            void RowLabel(string id, string text, int y) => SettingsLabel(panel, id, text, 11,
                new Vector2(-70, y), new Vector2(58, 22), TextAnchor.MiddleLeft);

            BuildGraphicsModals(actual);
#endif
            graphicsPage.SetActive(false);

            RectTransform Area(GameObject page, string id) => CreateSafeArea(page, id);
            void Back(RectTransform parent, string id)
            {
                var button = LovePlusTexturedButton.CreateArced(parent, font, id, "返回", Vector2.zero,
                    arcOnRight: true, onClick: BackFromCategory, height: 29);
                AnchorFontAction((RectTransform)button.transform, Vector2.zero);
            }
        }

        private static RectTransform CreateSafeArea(GameObject page, string id)
        {
            var area = (RectTransform)CreateRectObject(id, page.transform).transform;
            Stretch(area);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            return area;
        }

#if UNITY_ANDROID || UNITY_EDITOR
        private void BuildGraphicsModals(string actualBackend)
        {
            graphicsModalRoot = CreateRectObject("Graphics Backend Modal", graphicsPage.transform);
            Stretch((RectTransform)graphicsModalRoot.transform);
            graphicsModalRoot.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.24f);
            var modalSafe = CreateSafeArea(graphicsModalRoot, "Graphics Backend Modal Safe Area");
            graphicsModalArea = (RectTransform)CreateRectObject("Graphics Backend Modal Area", modalSafe).transform;
            Stretch(graphicsModalArea);
            graphicsModalArea.offsetMin = new Vector2(0f, 40f);
            graphicsModalArea.offsetMax = new Vector2(0f, -40f);

            var dialogFrame = LovePlusWindowFrame.Create(graphicsModalArea, "Graphics Backend Dialog",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226f, 232f));
            graphicsBackendDialogPanel = dialogFrame.rectTransform;

            var title = SettingsLabel(graphicsBackendDialogPanel, "Graphics Backend Dialog Title",
                "图形接口 · 当前 " + actualBackend, 12, new Vector2(0f, 92f), new Vector2(198f, 22f), TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 10;
            title.resizeTextMaxSize = 12;
            var subtitle = SettingsLabel(graphicsBackendDialogPanel, "Graphics Backend Dialog Subtitle",
                "保存后完全退出游戏，重新打开生效", 10, new Vector2(0f, 72f), new Vector2(198f, 18f), TextAnchor.MiddleCenter);
            subtitle.color = new Color32(96, 118, 122, 255);
            AddSolidImage("Graphics Backend Dialog Divider", graphicsBackendDialogPanel,
                new Color32(204, 210, 211, 255), new Vector2(0f, 58f), new Vector2(198f, 1f));

            for (var i = 0; i < BackendChoices.Length; i++)
            {
                var index = i;
                var y = 35f - i * 34f;
                var item = LovePlusOptionMenuItem.CreateDataPlate(graphicsBackendDialogPanel, font,
                    "Graphics Backend Option " + i, BackendChoices[i], new Vector2(0f, y),
                    () =>
                    {
                        if (pendingBackendChoice == index) return;
                        pendingBackendChoice = index;
                        Play(cursorSound);
                        RefreshGraphicsBackendOptionSelection();
                    }, width: 196f, alignment: TextAnchor.MiddleCenter);
                ((RectTransform)item.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 28f);
                item.Label.fontSize = 12;
                backendOptionItems[i] = item;
            }

            var cancel = LovePlusStandardButton.Create(graphicsBackendDialogPanel, font,
                "Graphics Backend Cancel", "取消", new Vector2(-50f, -83f), new Vector2(88f, 31f), () =>
                {
                    Play(cancelSound);
                    DismissGraphicsModalImmediately();
                });
            cancel.Label.resizeTextForBestFit = false;
            cancel.Label.fontSize = 12;

            var save = LovePlusStandardButton.Create(graphicsBackendDialogPanel, font,
                "Graphics Backend Save", "保存", new Vector2(50f, -83f), new Vector2(88f, 31f),
                ConfirmGraphicsBackendSelection);
            save.Label.resizeTextForBestFit = false;
            save.Label.fontSize = 12;
            graphicsModalRoot.SetActive(false);

            graphicsNoticeRoot = CreateRectObject("Graphics Notice Modal", graphicsPage.transform);
            Stretch((RectTransform)graphicsNoticeRoot.transform);
            graphicsNoticeRoot.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.18f);
            var noticeSafe = CreateSafeArea(graphicsNoticeRoot, "Graphics Notice Safe Area");
            graphicsNoticeDialog = LovePlusInformationDialog.Create(noticeSafe, font,
                "Graphics Notice Dialog", Vector2.zero, "I N F O R M A T I O N");
            graphicsNoticeDialog.ConfigureSysPopupSounds(Play);
            graphicsNoticeRoot.SetActive(false);
        }
#endif
    }
}
