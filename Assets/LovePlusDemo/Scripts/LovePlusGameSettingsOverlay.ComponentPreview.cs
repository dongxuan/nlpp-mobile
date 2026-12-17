using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        private RectTransform debugMenuPanel;
        private RectTransform debugMenuPanelArea;
        private RectTransform interactionGirlsPanel;
        private RectTransform interactionGirlsArea;
        private GameObject componentMenuHome;
        private RectTransform componentMenuPanel;
        private RectTransform componentMenuArea;
        private GameObject componentDetailHost;
        private RectTransform componentDetailPanel;
        private RectTransform componentDetailArea;
        private LovePlusTitleBar componentDetailTitleBar;
        private GameObject debugUiComponentsEntry;
        private GameObject scriptBankEntry;
        private System.Action scriptBankStart;
        private GameObject travelDreamTestEntry;
        private System.Action travelDreamTestStart;
        private LovePlusOptionMenuItem clockDebugButton, playerDebugButton;

        public void ConfigureLoverDebugEntries(System.Action editClock, System.Action editPlayer)
        {
            Configure(clockDebugButton, editClock);
            Configure(playerDebugButton, editPlayer);
            LayoutDebugMenuEntries();

            void Configure(Button button, System.Action action)
            {
                if (button == null) return;
                button.onClick.RemoveAllListeners();
                button.gameObject.SetActive(action != null);
                if (action != null) button.onClick.AddListener(() => action());
            }
        }

        public void ConfigureScriptBankEntry(System.Action onOpen)
        {
            scriptBankStart = onOpen;
            if (scriptBankEntry != null) scriptBankEntry.SetActive(onOpen != null);
            LayoutDebugMenuEntries();
        }

        public void ConfigureTravelDreamEntry(System.Action onOpen)
        {
            travelDreamTestStart = onOpen;
            if (travelDreamTestEntry != null) travelDreamTestEntry.SetActive(onOpen != null);
            LayoutDebugMenuEntries();
        }

        private GameObject componentPreviewRoot;
        private GameObject debugMenuRoot;
        private GameObject debugNoticePage;
        private LovePlusInformationDialog debugNotice;
        private GameObject interactionTestGirls;
        private bool debugMenuFromHost;
        private GameObject cameraTestEntry, interactionTestEntry;
        private System.Action cameraTestStart;
        private System.Action<int> interactionTestStart;
        private GameObject dateTravelTestEntry;
        private System.Action dateTravelTestStart;
        private GameObject weatherTestEntry;
        private System.Action weatherTestStart;
        private LovePlusOptionMenuItem fpsToggleItem;
        private LovePlusOptionMenuItem galleryUnlockToggleItem;
        private LovePlusOptionMenuItem extraResourcesToggleItem;
        private System.Action extraResourcesToggleAction;

        private void RefreshDebugFpsToggle()
        {
            if (fpsToggleItem == null || settings == null) return;
            fpsToggleItem.Label.text = settings.ShowDebugFps ? "FPS 显示：开启" : "FPS 显示：关闭";
            fpsToggleItem.Selected = settings.ShowDebugFps;
        }

        private void ToggleDebugFps()
        {
            if (settings == null) return;
            settings.ShowDebugFps = !settings.ShowDebugFps;
            Play(cursorSound);
            RefreshDebugFpsToggle();
            CommitChange();
        }

        private void RefreshDebugGalleryUnlockToggle()
        {
            if (galleryUnlockToggleItem == null || settings == null) return;
            galleryUnlockToggleItem.Label.text = settings.DebugUnlockAllGallery ? "解锁图集：开启" : "解锁图集：关闭";
            galleryUnlockToggleItem.Selected = settings.DebugUnlockAllGallery;
        }

        private void ToggleDebugGalleryUnlock()
        {
            if (settings == null) return;
            settings.DebugUnlockAllGallery = !settings.DebugUnlockAllGallery;
            Play(cursorSound);
            RefreshDebugGalleryUnlockToggle();
            CommitChange();
        }

        public void ConfigureExtraResourcesToggle(string label, System.Action onToggle)
        {
            extraResourcesToggleAction = onToggle;
            if (extraResourcesToggleItem == null) return;
            var visible = !string.IsNullOrEmpty(label) && onToggle != null;
            extraResourcesToggleItem.gameObject.SetActive(visible);
            if (visible) extraResourcesToggleItem.Label.text = label;
            LayoutDebugMenuEntries();
        }

        public void ShowDebugMenu(LovePlusGameSettingsHost host, System.Action onClosed, System.Action startCameraTest,
            System.Action grantCameraAccessories, System.Action<int> startInteractionTest,
            System.Action startDateTravelTest,
            params GameObject[] hideWhileOpen)
            => ShowDebugMenu(host, onClosed, startCameraTest, grantCameraAccessories, startInteractionTest,
                startDateTravelTest, null, hideWhileOpen);

        public void ShowDebugMenu(LovePlusGameSettingsHost host, System.Action onClosed, System.Action startCameraTest,
            System.Action grantCameraAccessories, System.Action<int> startInteractionTest,
            System.Action startDateTravelTest, System.Action startWeatherTest, params GameObject[] hideWhileOpen)
        {
            Show(host, onClosed, hideWhileOpen);
            debugMenuFromHost = true;
            cameraTestStart = startCameraTest;
            interactionTestStart = startInteractionTest;
            dateTravelTestStart = startDateTravelTest;
            weatherTestStart = startWeatherTest;
            ConfigureQuickStart(null, null, null);
            ConfigureLoverDebugEntries(null, null);
            ConfigureScriptBankEntry(null);
            ConfigureTravelDreamEntry(null);
            ConfigureExtraResourcesToggle(null, null);
            RefreshDebugFpsToggle();
            RefreshDebugGalleryUnlockToggle();
            SetMyroomDebugEntries(true);
            debugMenuRoot.GetComponent<Image>().color = host == LovePlusGameSettingsHost.Title
                ? new Color(0f, 0f, 0f, 0.24f) : Color.clear;
            ShowSubpage(debugMenuRoot);
        }

        public void ShowDebugMessage(string message)
        {
            if (debugNoticePage == null)
            {
                debugNoticePage = CreateRectObject("Debug Message Page", overlayRoot.transform);
                Stretch((RectTransform)debugNoticePage.transform);
                debugNoticePage.AddComponent<Image>().color = Color.clear;
                debugNotice = LovePlusInformationDialog.Create(debugNoticePage.transform, font,
                    "Debug Information", Vector2.zero);
            }
            debugNotice.ShowAcknowledgement(message, () => ShowSubpage(debugMenuRoot));
            ShowSubpage(debugNoticePage);
        }

        private void SetMyroomDebugEntries(bool visible)
        {
            cameraTestEntry.SetActive(visible && cameraTestStart != null);
            interactionTestEntry.SetActive(visible && interactionTestStart != null);
            dateTravelTestEntry.SetActive(visible && dateTravelTestStart != null);
            weatherTestEntry.SetActive(visible && weatherTestStart != null);
            LayoutDebugMenuEntries();
        }

        private void LayoutDebugMenuEntries()
        {
            if (debugMenuPanel == null) return;
            var entries = new[]
            {
                debugUiComponentsEntry,
                scriptBankEntry,
                cameraTestEntry,
                interactionTestEntry,
                quickEntry,
                dateTravelTestEntry,
                travelDreamTestEntry,
                weatherTestEntry,
                fpsToggleItem != null ? fpsToggleItem.gameObject : null,
                galleryUnlockToggleItem != null ? galleryUnlockToggleItem.gameObject : null,
                extraResourcesToggleItem != null ? extraResourcesToggleItem.gameObject : null,
                clockDebugButton != null ? clockDebugButton.gameObject : null,
                playerDebugButton != null ? playerDebugButton.gameObject : null
            };
            var visibleCount = 0;
            foreach (var entry in entries)
                if (entry != null && entry.activeSelf) visibleCount++;
            const float itemHeight = 27f;
            const float rowGap = 4f;
            const float step = itemHeight + rowGap;
            const float verticalPadding = 12f;
            var panelHeight = Mathf.Max(64f,
                verticalPadding * 2f + visibleCount * itemHeight + Mathf.Max(0, visibleCount - 1) * rowGap);
            debugMenuPanel.sizeDelta = new Vector2(226f, panelHeight);
            var y = panelHeight * 0.5f - verticalPadding - itemHeight * 0.5f;
            foreach (var entry in entries)
            {
                if (entry == null || !entry.activeSelf) continue;
                ((RectTransform)entry.transform).anchoredPosition = new Vector2(0f, y);
                y -= step;
            }
            FitSettingsPanels();
        }

        public void Back()
        {
            if (currentSubpage == null) { BackFromCategory(); return; }
#if UNITY_ANDROID || UNITY_EDITOR
            if (currentSubpage == labPage) { ExitLab(); return; }
            if (currentSubpage == diagnosticPage) { OpenTools(); return; }
            if (currentSubpage == optimizationPage || currentSubpage == toolsPage) { CloseSubpage(); return; }
#endif
            if (currentSubpage == quickPage) { BackQuick(); return; }
            if (currentSubpage == fontSettingsRoot) BackFromFontSettings();
            else if (currentSubpage == componentPreviewRoot)
            {
                if (componentDetailHost != null && componentDetailHost.activeSelf)
                {
                    componentDetailHost.SetActive(false);
                    componentMenuHome.SetActive(true);
                }
                else BackFromComponentPreview();
            }
            else if (debugNoticePage != null && currentSubpage == debugNoticePage) ShowSubpage(debugMenuRoot);
            else if (currentSubpage == interactionTestGirls) ShowSubpage(debugMenuRoot);
            else if (currentSubpage == debugMenuRoot) BackFromDebugMenu();
            else if (aboutPageRoot != null && currentSubpage == aboutPageRoot) BackFromAboutPage();
            else Close();
        }

        private void BackFromComponentPreview() => ShowSubpage(debugMenuRoot);

        private void BackFromDebugMenu()
        {
            if (debugMenuFromHost) Close();
            else
            {
                CloseSubpage();
                Play(cancelSound);
            }
        }

        private void BuildComponentPreview()
        {
            var page = CreateRectObject("Component Preview Page", overlayRoot.transform);
            componentPreviewRoot = page;
            Stretch((RectTransform)page.transform);
            page.AddComponent<Image>().color = Color.clear;

            // 1. Submenu directory page using common UI components
            componentMenuHome = CreateRectObject("Component Preview Submenu", page.transform);
            Stretch((RectTransform)componentMenuHome.transform);
            LovePlusTitleBar.CreateScreen(componentMenuHome.transform, font, "Component Menu Title Bar", "UI 组件");
            var menuSafe = CreateRectObject("Component Menu Safe Area", componentMenuHome.transform);
            Stretch((RectTransform)menuSafe.transform);
            menuSafe.AddComponent<LovePlusSafeArea>();
            componentMenuArea = (RectTransform)CreateRectObject("Component Menu Area", menuSafe.transform).transform;
            Stretch(componentMenuArea);
            componentMenuArea.offsetMin = new Vector2(0, 42);
            componentMenuArea.offsetMax = new Vector2(0, -40);
            var menuFrame = LovePlusWindowFrame.Create(componentMenuArea, "Component Menu Frame",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 336));
            componentMenuPanel = menuFrame.rectTransform;

            var menuHeading = AddText("Component Menu Heading", componentMenuPanel, "选择要预览的通用 UI 组件", 10,
                new Color32(40, 130, 126, 255), new Vector2(0, 150), new Vector2(198, 16), TextAnchor.MiddleCenter);
            menuHeading.GetComponent<Shadow>().enabled = false;
            var menuDivider = CreateRectObject("Component Menu Divider", componentMenuPanel);
            SetRect((RectTransform)menuDivider.transform, new Vector2(0, 139), new Vector2(196, 1));
            menuDivider.AddComponent<Image>().color = new Color32(206, 224, 224, 255);

            var standardTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Standard Button Preview Tab", "普通按钮",
                new Vector2(0, 118), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var texturedTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Textured Button Preview Tab", "纹理按钮",
                new Vector2(0, 80), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var arcedTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Arced Button Preview Tab", "异形按钮",
                new Vector2(0, 42), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var menuTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Option Menu Preview Tab", "选项菜单",
                new Vector2(0, 4), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var windowsTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Window Preview Tab", "窗口面板",
                new Vector2(0, -34), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var loadingTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Loading Preview Tab", "加载动画",
                new Vector2(0, -72), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);
            var titleBarTab = LovePlusOptionMenuItem.Create(componentMenuPanel, font, "Title Bar Preview Tab", "标题栏",
                new Vector2(0, -110), null, width: 202, alignment: TextAnchor.MiddleCenter, height: 34);

            var backButton = LovePlusTexturedButton.CreateArced(menuSafe.transform, font, "Component Preview Back", "返回",
                Vector2.zero, arcOnRight: true, onClick: BackFromComponentPreview, height: 29);
            var menuBackRect = (RectTransform)backButton.transform;
            menuBackRect.anchorMin = menuBackRect.anchorMax = menuBackRect.pivot = Vector2.zero;
            menuBackRect.anchoredPosition = Vector2.zero;

            // 2. Detail subpage host wrapped in common TitleBar + TelephonePlus frame
            componentDetailHost = CreateRectObject("Component Detail Host", page.transform);
            Stretch((RectTransform)componentDetailHost.transform);
            componentDetailTitleBar = LovePlusTitleBar.CreateScreen(componentDetailHost.transform, font,
                "Component Detail Title Bar", "普通按钮");
            var detailSafe = CreateRectObject("Component Detail Safe Area", componentDetailHost.transform);
            Stretch((RectTransform)detailSafe.transform);
            detailSafe.AddComponent<LovePlusSafeArea>();
            componentDetailArea = (RectTransform)CreateRectObject("Component Detail Area", detailSafe.transform).transform;
            Stretch(componentDetailArea);
            componentDetailArea.offsetMin = new Vector2(0, 42);
            componentDetailArea.offsetMax = new Vector2(0, -40);
            var detailFrame = LovePlusWindowFrame.Create(componentDetailArea, "Component Detail Frame",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 356));
            componentDetailPanel = detailFrame.rectTransform;

            var sampleStage = (RectTransform)CreateRectObject("Component Sample Stage", componentDetailPanel).transform;
            sampleStage.sizeDelta = new Vector2(240, 380);
            sampleStage.anchoredPosition = new Vector2(0, 22);
            sampleStage.localScale = Vector3.one * 0.88f;

            const string prompt = "按住按钮查看反馈，松开完成点击";
            var standard = CreateRectObject("Standard Button Samples", sampleStage);
            Stretch((RectTransform)standard.transform);
            var textured = CreateRectObject("Textured Button Samples", sampleStage);
            Stretch((RectTransform)textured.transform);
            textured.SetActive(false);
            BuildTexturedButtonPreview(textured.transform);

            var arced = CreateRectObject("Arced Button Samples", sampleStage);
            Stretch((RectTransform)arced.transform);
            arced.SetActive(false);
            BuildArcedButtonPreview(arced.transform);

            var menu = CreateRectObject("Option Menu Samples", sampleStage);
            Stretch((RectTransform)menu.transform);
            menu.SetActive(false);
            BuildOptionMenuPreview(menu.transform);

            var windows = CreateRectObject("Window Samples", sampleStage);
            Stretch((RectTransform)windows.transform);
            windows.SetActive(false);
            BuildWindowSamples(windows.transform);

            var loading = CreateRectObject("Loading Samples", sampleStage);
            Stretch((RectTransform)loading.transform);
            loading.SetActive(false);
            BuildLoadingSamples(loading.transform);

            var titleBars = CreateRectObject("Title Bar Samples", sampleStage);
            Stretch((RectTransform)titleBars.transform);
            titleBars.SetActive(false);
            BuildTitleBarSamples(titleBars.transform);

            AddCaption("LovePlusStandardButton", 114);
            AddCaption("普通", 44, x: -55);
            AddCaption("按压", 44, x: 55);
            AddStateSample("Normal Sample", -55, false);
            AddStateSample("Pressed Sample", 55, true);

            var feedback = AddCaption(prompt, -9);
            AddInteractiveSample("Compact Sample", "好", -48, new Vector2(54, 27));
            AddInteractiveSample("Wide Sample", "继续查看组件", -94, new Vector2(168, 33));
            AddInteractiveSample("Tall Sample", "自定义文案", -148, new Vector2(118, 43));

            var detailBack = LovePlusTexturedButton.CreateArced(detailSafe.transform, font, "Component Detail Back", "返回",
                Vector2.zero, arcOnRight: true, onClick: ShowComponentSubmenu, height: 29);
            var detailBackRect = (RectTransform)detailBack.transform;
            detailBackRect.anchorMin = detailBackRect.anchorMax = detailBackRect.pivot = Vector2.zero;
            detailBackRect.anchoredPosition = Vector2.zero;

            standardTab.onClick.AddListener(() => ShowSamples(standard, "普通按钮"));
            texturedTab.onClick.AddListener(() => ShowSamples(textured, "纹理按钮"));
            arcedTab.onClick.AddListener(() => ShowSamples(arced, "异形按钮"));
            menuTab.onClick.AddListener(() => ShowSamples(menu, "选项菜单"));
            windowsTab.onClick.AddListener(() => ShowSamples(windows, "窗口面板"));
            loadingTab.onClick.AddListener(() => ShowSamples(loading, "加载动画"));
            titleBarTab.onClick.AddListener(() => ShowSamples(titleBars, "标题栏"));
            componentDetailHost.SetActive(false);
            page.SetActive(false);

            debugMenuRoot = CreateRectObject("UI Debug Menu", overlayRoot.transform);
            Stretch((RectTransform)debugMenuRoot.transform);
            debugMenuRoot.AddComponent<Image>().color = Color.clear;
            LovePlusTitleBar.CreateScreen(debugMenuRoot.transform, font, "Debug Menu Title Bar", "调试菜单");
            var debugSafe = CreateRectObject("Debug Menu Safe Area", debugMenuRoot.transform);
            Stretch((RectTransform)debugSafe.transform);
            debugSafe.AddComponent<LovePlusSafeArea>();
            debugMenuPanelArea = (RectTransform)CreateRectObject("Debug Menu Panel Area", debugSafe.transform).transform;
            Stretch(debugMenuPanelArea);
            debugMenuPanelArea.offsetMin = new Vector2(0, 42);
            debugMenuPanelArea.offsetMax = new Vector2(0, -40);

            var debugFrame = LovePlusWindowFrame.Create(debugMenuPanelArea, "Debug Menu Frame",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 280));
            debugMenuPanel = debugFrame.rectTransform;

            const float debugItemHeight = 27f;
            debugUiComponentsEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug UI Components", "UI 组件预览",
                Vector2.zero, OpenPreview, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            scriptBankEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Script Bank", "脚本播放",
                Vector2.zero, () => scriptBankStart?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            scriptBankEntry.SetActive(false);
            cameraTestEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Camera Test", "相机测试",
                Vector2.zero, () => cameraTestStart?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            interactionTestEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Interaction Test", "抚摸＋接吻",
                Vector2.zero, () => ShowSubpage(interactionTestGirls), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            quickEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Quick Lover", "快速创建恋人存档",
                Vector2.zero, OpenQuickStart, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            quickEntry.SetActive(false);
            dateTravelTestEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Date Travel", "约会／旅行",
                Vector2.zero, () => dateTravelTestStart?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            travelDreamTestEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Travel Dream", "旅行梦境／过夜",
                Vector2.zero, () => travelDreamTestStart?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            travelDreamTestEntry.SetActive(false);
            weatherTestEntry = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Weather Test", "天气测试",
                Vector2.zero, () => weatherTestStart?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight).gameObject;
            fpsToggleItem = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug FPS Toggle", "FPS 显示：开启",
                Vector2.zero, ToggleDebugFps, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight);
            fpsToggleItem.Label.resizeTextForBestFit = true;
            fpsToggleItem.Label.resizeTextMinSize = 9;
            fpsToggleItem.Label.resizeTextMaxSize = 13;
            galleryUnlockToggleItem = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Gallery Unlock Toggle", "解锁图集：关闭",
                Vector2.zero, ToggleDebugGalleryUnlock, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight);
            galleryUnlockToggleItem.Label.resizeTextForBestFit = true;
            galleryUnlockToggleItem.Label.resizeTextMinSize = 9;
            galleryUnlockToggleItem.Label.resizeTextMaxSize = 13;
            extraResourcesToggleItem = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Extra Resources", "扩展资源 extra",
                Vector2.zero, () => extraResourcesToggleAction?.Invoke(), width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight);
            extraResourcesToggleItem.Label.resizeTextForBestFit = true;
            extraResourcesToggleItem.Label.resizeTextMinSize = 9;
            extraResourcesToggleItem.Label.resizeTextMaxSize = 13;
            extraResourcesToggleItem.gameObject.SetActive(false);

            clockDebugButton = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Lover Clock", "日期时间",
                Vector2.zero, null, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight);
            playerDebugButton = LovePlusOptionMenuItem.Create(debugMenuPanel, font, "Debug Lover Player", "玩家数据",
                Vector2.zero, null, width: 202, alignment: TextAnchor.MiddleCenter, height: debugItemHeight);
            ConfigureQuickStart(null, null, null);
            ConfigureLoverDebugEntries(null, null);
            SetMyroomDebugEntries(false);

            var debugBack = LovePlusTexturedButton.CreateArced(debugSafe.transform, font, "Debug Menu Back", "返回",
                Vector2.zero, arcOnRight: true, onClick: BackFromDebugMenu, height: 29);
            var debugBackRect = (RectTransform)debugBack.transform;
            debugBackRect.anchorMin = debugBackRect.anchorMax = debugBackRect.pivot = Vector2.zero;
            debugBackRect.anchoredPosition = Vector2.zero;
            debugMenuRoot.SetActive(false);

            interactionTestGirls = CreateRectObject("Debug Interaction Heroine Selection", overlayRoot.transform);
            Stretch((RectTransform)interactionTestGirls.transform);
            interactionTestGirls.AddComponent<Image>().color = Color.clear;
            LovePlusTitleBar.CreateScreen(interactionTestGirls.transform, font, "Debug Interaction Title Bar", "选择测试女主");
            var girlsSafe = CreateRectObject("Debug Interaction Safe Area", interactionTestGirls.transform);
            Stretch((RectTransform)girlsSafe.transform);
            girlsSafe.AddComponent<LovePlusSafeArea>();
            interactionGirlsArea = (RectTransform)CreateRectObject("Debug Interaction Area", girlsSafe.transform).transform;
            Stretch(interactionGirlsArea);
            interactionGirlsArea.offsetMin = new Vector2(0, 42);
            interactionGirlsArea.offsetMax = new Vector2(0, -40);
            var girlsFrame = LovePlusWindowFrame.Create(interactionGirlsArea, "Debug Interaction Frame",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 210));
            interactionGirlsPanel = girlsFrame.rectTransform;
            var names = new[] { "高岭爱花", "小早川凛子", "姊崎宁宁" };
            for (var girl = 0; girl < names.Length; girl++)
            {
                var selected = girl;
                LovePlusOptionMenuItem.Create(interactionGirlsPanel, font,
                    $"Debug Interaction Girl {girl}", names[girl], new Vector2(0, 52 - 52 * girl),
                    () => interactionTestStart?.Invoke(selected), width: 200, alignment: TextAnchor.MiddleCenter, height: 38);
            }
            var girlsBack = LovePlusTexturedButton.CreateArced(girlsSafe.transform, font, "Debug Interaction Girls Back",
                "返回", Vector2.zero, arcOnRight: true, onClick: Back, height: 29);
            var girlsBackRect = (RectTransform)girlsBack.transform;
            girlsBackRect.anchorMin = girlsBackRect.anchorMax = girlsBackRect.pivot = Vector2.zero;
            girlsBackRect.anchoredPosition = Vector2.zero;
            interactionTestGirls.SetActive(false);

            void OpenPreview()
            {
                feedback.text = prompt;
                ShowComponentSubmenu();
                ShowSubpage(page);
            }

            void ShowComponentSubmenu()
            {
                componentDetailHost.SetActive(false);
                componentMenuHome.SetActive(true);
            }

            void ShowSamples(GameObject samples, string title)
            {
                standard.SetActive(samples == standard);
                textured.SetActive(samples == textured);
                arced.SetActive(samples == arced);
                menu.SetActive(samples == menu);
                windows.SetActive(samples == windows);
                loading.SetActive(samples == loading);
                titleBars.SetActive(samples == titleBars);
                if (componentDetailTitleBar?.Label != null) componentDetailTitleBar.Label.text = title;
                componentMenuHome.SetActive(false);
                componentDetailHost.SetActive(true);
            }

            Text AddCaption(string label, float y, int fontSize = 11, float x = 0) =>
                AddPreviewCaption(standard.transform, label, y, fontSize, x);

            void AddStateSample(string name, float x, bool pressed)
            {
                var button = LovePlusStandardButton.Create(standard.transform, font, name, "是",
                    new Vector2(x, 77), new Vector2(94, 37), null);
                var image = (Image)button.targetGraphic;
                image.raycastTarget = false;
                if (pressed) image.sprite = button.spriteState.pressedSprite;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
            }

            void AddInteractiveSample(string name, string label, float y, Vector2 size)
            {
                LovePlusStandardButton.Create(standard.transform, font, name, label,
                    new Vector2(0, y), size, () =>
                    {
                        feedback.text = "已点击 · " + label;
                        Play(confirmSound);
                    });
            }
        }

        private void BuildTexturedButtonPreview(Transform parent)
        {
            AddPreviewCaption(parent, "LovePlusTexturedButton", 114);
            const string prompt = "按住按钮查看选中效果";
            var feedback = AddPreviewCaption(parent, prompt, -170);
            LovePlusStandardButton.Create(parent, font, "Randomize Textured Preview", "换一组",
                new Vector2(0, 86), new Vector2(104, 24), () =>
                {
                    foreach (var pattern in parent.GetComponentsInChildren<LovePlusTexturedButtonPattern>())
                        pattern.Randomize();
                    feedback.text = prompt;
                    Play(cursorSound);
                });

            AddRow("Compact", "紧凑", "确定", 41, new Vector2(39, 26), new RectOffset(1, 1, 1, 1), 12);
            AddRow("Spacious", "宽松", "确定", -17, new Vector2(104, 34), new RectOffset(18, 18, 5, 5), 13);
            AddRow("Multiline", "两行文字", "关闭\n照片", -79, new Vector2(44, 42), new RectOffset(2, 2, 1, 1), 12);
            AddRow("Selected", "选中态", "确定", -140, new Vector2(96, 31), new RectOffset(8, 8, 2, 2), 13, true);

            void AddRow(string name, string caption, string label, float y, Vector2 size, RectOffset padding,
                int fontSize, bool selected = false)
            {
                AddPreviewCaption(parent, caption, y + size.y / 2 + 8, 9);
                AddSample("Left", -55);
                AddSample("Right", 55);

                void AddSample(string side, float x)
                {
                    var button = LovePlusTexturedButton.Create(parent, font,
                        "Textured " + name + " " + side, label,
                        new Vector2(x, y), size, () =>
                        {
                            feedback.text = "已点击 · " + caption;
                            Play(confirmSound);
                        }, padding, fontSize);
                    button.Selected = selected;
                    button.navigation = new Navigation { mode = Navigation.Mode.None };
                }
            }
        }

        private void BuildArcedButtonPreview(Transform parent)
        {
            const string efe02 = "LovePlusDemo/UI/Title/C_Com_Btn_Efe02";
            const string efe06 = "LovePlusDemo/UI/Title/C_Com_Btn_Efe06";
            AddPreviewCaption(parent, "LovePlusTexturedButton · 异形", 114);
            AddPreviewCaption(parent, "左弧 · k", 87, x: -56);
            AddPreviewCaption(parent, "右弧 · m", 87, x: 56);
            var feedback = AddPreviewCaption(parent, "按住按钮查看选中效果", -87);

            AddPreviewCaption(parent, "未选中", 63, 9);
            AddPreviewCaption(parent, "选中", -4, 9);
            AddPair("确定", false, efe02);
            AddPair("返回", true, efe06);

            void AddPair(string label, bool arcOnRight, string texture)
            {
                var normal = AddSample(false);
                var selected = AddSample(true);
                selected.GetComponentInChildren<LovePlusTexturedButtonPattern>(true)
                    .CopyPatternFrom(normal.GetComponentInChildren<LovePlusTexturedButtonPattern>(true));

                LovePlusTexturedButton AddSample(bool isSelected)
                {
                    var state = isSelected ? "Selected" : "Normal";
                    var side = arcOnRight ? "Right" : "Left";
                    var button = LovePlusTexturedButton.CreateArced(parent, font,
                        "Arced " + state + " " + side, label,
                        new Vector2(arcOnRight ? 56 : -56, isSelected ? -29 : 38), arcOnRight, () =>
                        {
                            feedback.text = "已点击 · " + label;
                            Play(confirmSound);
                        }, patternResource: texture);
                    button.Selected = isSelected;
                    button.navigation = new Navigation { mode = Navigation.Mode.None };
                    return button;
                }
            }
        }

        private void BuildLoadingSamples(Transform parent)
        {
            AddSample(LovePlusLoadingColor.White, "白色", -56);
            AddSample(LovePlusLoadingColor.Blue, "蓝色", 56);
            LovePlusStandardButton.Create(parent, font, "White Transition Preview", "播放白屏过渡",
                new Vector2(0, -62), new Vector2(130, 30), () =>
                {
                    var transition=LovePlusScreenTransition.ForCanvas(parent.GetComponentInParent<Canvas>());
                    if(!transition.IsRunning)transition.StartCoroutine(PreviewScreenTransition(transition,LovePlusScreenTransition.TransitionColor.White));
                });
            LovePlusStandardButton.Create(parent, font, "Black Transition Preview", "播放黑屏过渡",
                new Vector2(0, -102), new Vector2(130, 30), () =>
                {
                    var transition=LovePlusScreenTransition.ForCanvas(parent.GetComponentInParent<Canvas>());
                    if(!transition.IsRunning)transition.StartCoroutine(PreviewScreenTransition(transition,LovePlusScreenTransition.TransitionColor.Black));
                });
            AddPreviewCaption(parent, "渐白／渐黑 → 等待就绪 → 渐显", -142, 11);

            void AddSample(LovePlusLoadingColor style, string label, float x)
            {
                AddPreviewCaption(parent, label, 83, 14, x);
                var card = (RectTransform)CreateRectObject("Loading Backdrop " + style, parent).transform;
                SetRect(card, new Vector2(x, 23), new Vector2(104, 96));
                var background = card.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                background.Configure(6);
                background.color = new Color32(56, 76, 81, 255);
                background.raycastTarget = false;
                LovePlusLoadingSpinner.Create(card, "Loading " + style, style, Vector2.zero, 88);
            }
        }
        private System.Collections.IEnumerator PreviewScreenTransition(LovePlusScreenTransition transition,
            LovePlusScreenTransition.TransitionColor color)
        {
            transition.Cover(color:color);
            while(!transition.IsCovered)yield return null;
            transition.Reveal();
        }

        private void BuildWindowSamples(Transform parent)
        {
            var samples = new (string label, LovePlusWindowStyle style, float x, float y)[]
            {
                ("道具纹理窗", LovePlusWindowStyle.InventoryPattern, -58, 78),
                ("道具空框", LovePlusWindowStyle.PopupOutline, 58, 78),
                ("道具白底面板", LovePlusWindowStyle.ItemPanel, -58, -20),
                ("电话半透明窗", LovePlusWindowStyle.TelephoneGlass, 58, -20),
                ("电话灰底窗", LovePlusWindowStyle.TelephoneGray, -58, -123),
                ("电话对话框", LovePlusWindowStyle.TelephoneDialog, 58, -123),
                ("电话十字窗", LovePlusWindowStyle.TelephonePlus, 0, 74),
                ("游玩数据窗", LovePlusWindowStyle.PlayData, 0, 0),
                ("道具十字窗", LovePlusWindowStyle.ItemPopupPlus, 0, -74),
                ("邮件弹窗", LovePlusWindowStyle.MailPopup, 0, -147),
                ("全圆角纹理窗", LovePlusWindowStyle.InventoryPatternRounded, 0, 0)
            };
            var swatches = CreateRectObject("Window Color Samples", parent);
            Stretch((RectTransform)swatches.transform);
            var motifs = CreateRectObject("Window Motif Samples", parent);
            Stretch((RectTransform)motifs.transform);
            motifs.SetActive(false);
            AddPreviewCaption(motifs.transform, "原尺寸", 108, 11, -56);
            AddPreviewCaption(motifs.transform, "调整尺寸", 108, 11, 56);
            foreach (var (label, style, x, y) in samples)
            {
                if (LovePlusWindowMotifs.Supports(style)) AddMotifPair(style, y);
                // Preserve the original six-source swatches; the rounded adaptation is available over the room.
                else if (style != LovePlusWindowStyle.InventoryPatternRounded) AddSample(label, style, x, y);
            }

            var room = CreateRectObject("Window Room Samples", parent);
            Stretch((RectTransform)room.transform);
            BuildWindowRoomSamples(room.transform, samples);
            room.SetActive(false);
            var information = CreateRectObject("Information Dialog Samples", parent);
            Stretch((RectTransform)information.transform);
            BuildInformationDialogSamples(information.transform);
            information.SetActive(false);
            var showMotifs = false;
            var showInformation = false;
            LovePlusStandardButton motifToggle = null;
            LovePlusStandardButton informationToggle = null;
            LovePlusStandardButton switchBackground = null;
            motifToggle = LovePlusStandardButton.Create(parent, font, "Window Motif Toggle", "纹样窗",
                new Vector2(0, 125), new Vector2(54, 19), () =>
                {
                    showMotifs = !showMotifs;
                    showInformation = false;
                    ShowSwatches();
                    Play(cursorSound);
                });
            informationToggle = LovePlusStandardButton.Create(parent, font, "Information Dialog Toggle", "信息框",
                new Vector2(0, -169), new Vector2(42, 18), () =>
                {
                    showInformation = !showInformation;
                    showMotifs = false;
                    ShowSwatches();
                    Play(cursorSound);
                });
            switchBackground = LovePlusStandardButton.Create(parent, font, "Window Background Toggle", "游戏背景",
                new Vector2(56, -193), new Vector2(104, 26), () =>
                {
                    var showRoom = !room.activeSelf;
                    room.SetActive(showRoom);
                    ShowSwatches();
                    Play(cursorSound);
                });

            void ShowSwatches()
            {
                var showRoom = room.activeSelf;
                swatches.SetActive(!showRoom && !showMotifs && !showInformation);
                motifs.SetActive(!showRoom && showMotifs);
                information.SetActive(!showRoom && showInformation);
                motifToggle.gameObject.SetActive(!showRoom && !showInformation);
                informationToggle.gameObject.SetActive(!showRoom && !showMotifs);
                ((RectTransform)informationToggle.transform).anchoredPosition =
                    new Vector2(0, showInformation ? 125 : -169);
                motifToggle.Label.text = showMotifs ? "其他窗" : "纹样窗";
                informationToggle.Label.text = showInformation ? "其他窗" : "信息框";
                switchBackground.Label.text = showRoom ? "返回样例" : "游戏背景";
            }

            void AddMotifPair(LovePlusWindowStyle style, float y)
            {
                const float scale = .28f;
                var original = LovePlusWindowFrame.ReferenceSize(style);
                var resized = original + new Vector2(style == LovePlusWindowStyle.MailPopup ? 38 : 0, 52);
                var left = LovePlusWindowFrame.Create(motifs.transform, "Motif Original " + style,
                    style, new Vector2(-56, y), original);
                var right = LovePlusWindowFrame.Create(motifs.transform, "Motif Tall " + style,
                    style, new Vector2(56, y), resized);
                left.transform.localScale = right.transform.localScale = Vector3.one * scale;
            }

            void AddSample(string label, LovePlusWindowStyle style, float x, float y)
            {
                const float scale = .375f;
                var size = LovePlusWindowFrame.ReferenceSize(style) * scale;
                var position = new Vector2(x, y);
                var fixture = CreateRectObject("Window Sample " + style, swatches.transform);
                var fixtureRect = (RectTransform)fixture.transform;
                fixtureRect.anchoredPosition = position;
                fixtureRect.sizeDelta = size;
                AddBackdrop(-1, new Color32(61, 89, 94, 255));
                AddBackdrop(1, new Color32(155, 187, 183, 255));
                var frame = style == LovePlusWindowStyle.TelephoneDialog
                    ? LovePlusWindowFrame.CreateTelephoneDialog(fixture.transform, font, "Frame", Vector2.zero,
                        contentHeight: 0, title: "通话记录").frame
                    : LovePlusWindowFrame.Create(fixture.transform, "Frame", style, Vector2.zero);
                frame.transform.localScale = Vector3.one * scale;
                AddPreviewCaption(swatches.transform, label, y + size.y / 2 + 10, 10, x);

                void AddBackdrop(float side, Color32 tint)
                {
                    var half = CreateRectObject("Backdrop", fixture.transform);
                    var halfRect = (RectTransform)half.transform;
                    halfRect.anchoredPosition = new Vector2(side * size.x / 4, 0);
                    halfRect.sizeDelta = new Vector2(size.x / 2, size.y);
                    var image = half.AddComponent<Image>();
                    image.color = tint;
                    image.raycastTarget = false;
                }
            }
        }

        private void BuildInformationDialogSamples(Transform parent)
        {
            var backdrop = BuildWindowRoomBackdrop(parent, "Information Room", new Vector2(0, -25), new Vector2(234, 240));
            var dialog = LovePlusInformationDialog.Create(backdrop, font, "Information Preview", Vector2.zero);
            dialog.transform.localScale = Vector3.one * .94f;
            AddMode("Information Sample Confirm", "确认", -69, Confirm);
            AddMode("Information Sample Multiline", "多行", 0,
                () => dialog.ShowMessage("照片已保存到相册。\n你可以稍后在相册中查看。"));
            AddMode("Information Sample Loading", "保存中", 69, Loading);
            Confirm();

            void Confirm() => dialog.ShowConfirmation("要保存存档吗？", Loading,
                () => dialog.ShowMessage("已取消保存。"));

            void Loading() => dialog.ShowLoading("正在保存数据。");

            void AddMode(string name, string label, float x, System.Action show) =>
                LovePlusStandardButton.Create(parent, font, name, label, new Vector2(x, -169),
                    new Vector2(62, 20), () =>
                    {
                        show();
                        Play(cursorSound);
                    });
        }

        private Transform BuildWindowRoomBackdrop(Transform parent, string name, Vector2 position, Vector2 backdropSize)
        {
            const string backdropResource = LovePlus.Scenario.LovePlusFriendModeHomeRoomResolver.ResourceDirectory + "/bg_0000_00";
            var backdrop = CreateRectObject(name + " Backdrop", parent);
            SetRect((RectTransform)backdrop.transform, position, backdropSize);
            backdrop.AddComponent<RectMask2D>();
            var roomImage = AddImage(name + " Image", backdrop.transform, backdropResource, Vector2.zero, Vector2.zero);
            roomImage.raycastTarget = false;
            roomImage.preserveAspect = false;
            if (roomImage.sprite != null)
            {
                var source = roomImage.sprite.rect.size;
                var upright = LovePlusBackgroundPresentationController.IsUprightStaticSprite(roomImage.sprite);
                var scale = upright
                    ? Mathf.Max(backdropSize.x / source.x, backdropSize.y / source.y)
                    : Mathf.Max(backdropSize.y / source.x, backdropSize.x / source.y);
                roomImage.rectTransform.sizeDelta = source * scale;
                roomImage.rectTransform.localEulerAngles = new Vector3(0, 0,
                    upright ? 0f : LovePlusBackgroundPresentationController.SourceRotationDegrees);
            }
            else roomImage.enabled = false;
            return backdrop.transform;
        }

        private void BuildWindowRoomSamples(Transform parent,
            (string label, LovePlusWindowStyle style, float x, float y)[] samples)
        {
            var backdrop = BuildWindowRoomBackdrop(parent, "Window Room", new Vector2(0, -26.5f), new Vector2(224, 263));
            var caption = AddPreviewCaption(parent, "窗口场景", 120, 13);
            var frames = new LovePlusWindowFrame[samples.Length];
            var labels = new[] { "日程安排", "通话记录", "个人资料", "邮件收件箱", "回忆相册", "游戏设置" };
            var size = new Vector2(201, 205);
            for (var i = 0; i < samples.Length; i++)
            {
                var style = samples[i].style;
                var name = "Room Window " + style;
                var contentHeight = labels.Length * 50;
                LovePlusWindowFrame frame;
                ScrollRect scroll;
                if (style == LovePlusWindowStyle.TelephoneDialog)
                    (frame, scroll) = LovePlusWindowFrame.CreateTelephoneDialog(backdrop, font, name,
                        Vector2.zero, contentHeight, title: "通话记录", size: size);
                else
                {
                    frame = LovePlusWindowFrame.Create(backdrop, name, style, Vector2.zero, size);
                    scroll = frame.CreateVerticalScroll(contentHeight);
                }
                frames[i] = frame;
                LovePlusOptionMenuItem selected = null;
                for (var row = 0; row < labels.Length; row++)
                {
                    LovePlusOptionMenuItem item = null;
                    item = LovePlusOptionMenuItem.Create(scroll.content, font, "Room Menu " + row, labels[row],
                        Vector2.zero, () =>
                        {
                            selected.Selected = false;
                            selected = item;
                            selected.Selected = true;
                            Play(cursorSound);
                        }, alignment: TextAnchor.MiddleCenter);
                    var rowRect = (RectTransform)item.transform;
                    rowRect.anchorMin = new Vector2(0, 1);
                    rowRect.anchorMax = Vector2.one;
                    rowRect.sizeDelta = new Vector2(-8, rowRect.sizeDelta.y);
                    rowRect.anchoredPosition = new Vector2(0, -25 - 50 * row);
                    if (row == 1) selected = item;
                }
                selected.Selected = true;
            }

            var index = 0;
            LovePlusStandardButton.Create(parent, font, "Previous Room Window", "上一款",
                new Vector2(-81, -169), new Vector2(50, 20), () => Move(-1));
            LovePlusStandardButton.Create(parent, font, "Next Room Window", "下一款",
                new Vector2(-27, -169), new Vector2(50, 20), () => Move(1));
            LovePlusStandardButton widthToggle = null;
            widthToggle = LovePlusStandardButton.Create(parent, font, "Toggle Room Window Width", "窄窗",
                new Vector2(27, -169), new Vector2(50, 20), () =>
                {
                    size.x = size.x == 201 ? 160 : 201;
                    widthToggle.Label.text = size.x == 201 ? "窄窗" : "宽窗";
                    ResizeWindows();
                });
            LovePlusStandardButton heightToggle = null;
            heightToggle = LovePlusStandardButton.Create(parent, font, "Toggle Room Window Height", "矮窗",
                new Vector2(81, -169), new Vector2(50, 20), () =>
                {
                    size.y = size.y == 205 ? 153 : 205;
                    heightToggle.Label.text = size.y == 205 ? "矮窗" : "高窗";
                    ResizeWindows();
                });
            ShowWindow();

            void ResizeWindows()
            {
                foreach (var frame in frames) frame.rectTransform.sizeDelta = size;
                Play(cursorSound);
            }

            void Move(int delta)
            {
                index = (index + delta + frames.Length) % frames.Length;
                ShowWindow();
                Play(cursorSound);
            }

            void ShowWindow()
            {
                caption.text = $"{index + 1}/{frames.Length}  {samples[index].label}";
                for (var i = 0; i < frames.Length; i++) frames[i].gameObject.SetActive(i == index);
            }
        }

        private void BuildOptionMenuPreview(Transform parent)
        {
            var plain = CreateRectObject("Plain Menu Samples", parent);
            var mail = CreateRectObject("Mail Menu Samples", parent);
            var patterned = CreateRectObject("Patterned Option Samples", parent);
            Stretch((RectTransform)patterned.transform);
            BuildOptionMenuRows(patterned.transform, mailStyle: false, patternedStyle: true);
            patterned.SetActive(false);
            var dataPlate = CreateRectObject("Data Plate Menu Samples", parent);
            var classic = CreateRectObject("Classic Menu Samples", parent);
            var icon = CreateRectObject("Icon Menu Samples", parent);
            var telephone = CreateRectObject("Telephone Menu Samples", parent);
            var compactIcon = CreateRectObject("Compact Icon Menu Samples", parent);
            var choices = CreateRectObject("Choice Button Samples", parent);
            Stretch((RectTransform)choices.transform);
            BuildChoiceButtonPreview(choices.transform);
            choices.SetActive(false);
            Stretch((RectTransform)plain.transform);
            Stretch((RectTransform)mail.transform);
            Stretch((RectTransform)dataPlate.transform);
            Stretch((RectTransform)classic.transform);
            Stretch((RectTransform)icon.transform);
            Stretch((RectTransform)telephone.transform);
            Stretch((RectTransform)compactIcon.transform);
            BuildOptionMenuRows(plain.transform, mailStyle: false);
            BuildOptionMenuRows(mail.transform, mailStyle: true);
            BuildDataPlateMenuRows(dataPlate.transform);
            BuildClassicMenuRows(classic.transform);
            BuildIconMenuRows(icon.transform);
            BuildTelephoneMenuRows(telephone.transform);
            BuildCompactIconMenuRows(compactIcon.transform);
            mail.SetActive(false);
            dataPlate.SetActive(false);
            classic.SetActive(false);
            icon.SetActive(false);
            telephone.SetActive(false);
            compactIcon.SetActive(false);

            LovePlusStandardButton.Create(plain.transform, font, "Show Choice Button Samples", "编号选择",
                new Vector2(80, 112), new Vector2(66, 20), () => ShowSamples(choices));
            LovePlusStandardButton.Create(choices.transform, font, "Show Choice Menu Return", "返回菜单样例",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(plain));

            LovePlusStandardButton.Create(plain.transform, font, "Show Patterned Option Samples", "房间纹理",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(patterned));
            LovePlusStandardButton.Create(patterned.transform, font, "Show Mail Menu Samples", "邮件纹理",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(mail));
            LovePlusStandardButton.Create(mail.transform, font, "Show Data Plate Menu Samples", "数据面板",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(dataPlate));
            LovePlusStandardButton.Create(dataPlate.transform, font, "Show Classic Menu Samples", "经典样式",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(classic));
            LovePlusStandardButton.Create(classic.transform, font, "Show Icon Menu Samples", "图标菜单",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(icon));
            LovePlusStandardButton.Create(icon.transform, font, "Show Telephone Menu Samples", "电话菜单",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(telephone));
            LovePlusStandardButton.Create(telephone.transform, font, "Show Compact Icon Menu Samples", "短图标菜单",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(compactIcon));
            LovePlusStandardButton.Create(compactIcon.transform, font, "Show Plain Menu Samples", "普通样式",
                new Vector2(56, -193), new Vector2(104, 26), () => ShowSamples(plain));

            void ShowSamples(GameObject active)
            {
                plain.SetActive(active == plain);
                patterned.SetActive(active == patterned);
                mail.SetActive(active == mail);
                dataPlate.SetActive(active == dataPlate);
                classic.SetActive(active == classic);
                icon.SetActive(active == icon);
                telephone.SetActive(active == telephone);
                compactIcon.SetActive(active == compactIcon);
                choices.SetActive(active == choices);
                Play(cursorSound);
            }
        }

        private void BuildCompactIconMenuRows(Transform parent)
        {
            const string room = "LovePlusDemo/UI/Myroom/";
            AddPreviewCaption(parent, "短图标菜单", 113, 12);
            var feedback = AddPreviewCaption(parent, "按住查看圆环高亮", -81, 11);
            AddItem("Compact Menu Special", "特殊", "main_icon_special_top_RGBA4", 61);
            AddItem("Compact Menu Sleep", "睡觉", "main_icon_sleep_on_RGBA4", 19, iconFillsBadge: true);
            AddItem("Compact Menu Love", "爱相随", "main_icon_love_RGBA4", -23);

            void AddItem(string name, string label, string icon, float y, bool iconFillsBadge = false)
            {
                var texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(room + icon);
                if (texture == null && icon == "main_icon_special_top_RGBA4")
                    texture = LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Components/SpecialHeart");
                // Both original hearts have a transparent row at the bottom.
                Rect? heartCrop = iconFillsBadge ? (Rect?)null : new Rect(0, 1f / 18, 1, 17f / 18);
                LovePlusIconMenuItem.CreateCompact(parent, font, name, label, texture, new Vector2(0, y), () =>
                {
                    feedback.text = "已点击 · " + label;
                    Play(confirmSound);
                }, iconFillsBadge: iconFillsBadge, iconUvRect: heartCrop);
            }
        }

        private void BuildTelephoneMenuRows(Transform parent)
        {
            var talk = LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Title/Title_btn02_05");
            AddPreviewCaption(parent, "电话图标菜单", 113, 12);
            AddPreviewCaption(parent, "原版宽度", 92, 11);
            AddPreviewCaption(parent, "加宽样例", -4, 11);
            var feedback = AddPreviewCaption(parent, "按住查看双边框和下移", -101, 11);
            LovePlusIconMenuItem.CreateTelephone(parent, font, "Telephone Menu Calls", "通话记录", talk,
                new Vector2(0, 56), () => Click("通话记录"));
            var wide = LovePlusIconMenuItem.CreateTelephone(parent, font, "Telephone Menu Wide", "查看全部通话", talk,
                new Vector2(0, -39), () => Click("查看全部通话"), width: 260);
            wide.transform.localScale = Vector3.one * .875f;

            void Click(string label)
            {
                feedback.text = "已点击 · " + label;
                Play(confirmSound);
            }
        }

        private void BuildIconMenuRows(Transform parent)
        {
            const string title = "LovePlusDemo/UI/Title/";
            var talk = LovePlus.Content.LovePlusResources.Load<Texture2D>(title + "Title_btn02_05");
            var alternate = LovePlus.Content.LovePlusResources.Load<Texture2D>(title + "Title_btn02_04");
            AddPreviewCaption(parent, "图标菜单", 113, 12);
            AddPreviewCaption(parent, "原版宽度", 92, 11);
            AddPreviewCaption(parent, "加宽与图标切换", -4, 11);
            var feedback = AddPreviewCaption(parent, "按住查看高亮和位移", -101, 11);
            LovePlusIconMenuItem.Create(parent, font, "Icon Menu Chat", "聊天记录", talk,
                new Vector2(0, 56), () => Click("聊天记录"));
            var animated = LovePlusIconMenuItem.Create(parent, font, "Icon Menu Animated", "查看互动记录", talk,
                new Vector2(0, -39), () => Click("查看互动记录"), width: 260);
            animated.transform.localScale = Vector3.one * .875f;
            if (alternate != null) animated.SetIconFrames(new Texture[] { talk, alternate }, .6f);

            void Click(string label)
            {
                feedback.text = "已点击 · " + label;
                Play(confirmSound);
            }
        }

        private void BuildClassicMenuRows(Transform parent)
        {
            AddPreviewCaption(parent, "经典菜单与窗口", 117, 12);
            AddItem(LovePlusClassicMenuStyle.MultiWindow, "多窗口菜单", 68, true);
            AddItem(LovePlusClassicMenuStyle.ShadowButton, "带阴影菜单", 6, true);
            AddItem(LovePlusClassicMenuStyle.PlainButton, "白底条目", -39, false);
            AddItem(LovePlusClassicMenuStyle.Window, "窗口面板", -116, false);

            void AddItem(LovePlusClassicMenuStyle style, string label, float y, bool selectable)
            {
                LovePlusOptionMenuItem item = null;
                item = LovePlusOptionMenuItem.CreateClassic(parent, font, "Classic Menu " + style,
                    label, new Vector2(0, y), style, selectable ? Toggle : null);
                item.transform.localScale = Vector3.one * .875f;

                void Toggle()
                {
                    item.Selected = !item.Selected;
                    Play(cursorSound);
                }
            }
        }

        private void BuildDataPlateMenuRows(Transform parent)
        {
            AddPreviewCaption(parent, "数据面板", 108, 12);
            LovePlusOptionMenuItem selected = null;
            AddItem("Data Plate Profile", "个人资料", 70);
            selected = AddItem("Data Plate Memories", "回忆记录", 14);
            selected.Selected = true;
            AddItem("Data Plate Settings", "游戏设置", -42);

            LovePlusOptionMenuItem AddItem(string name, string label, float y)
            {
                LovePlusOptionMenuItem item = null;
                item = LovePlusOptionMenuItem.CreateDataPlate(parent, font, name, label,
                    new Vector2(0, y), () =>
                    {
                        selected.Selected = false;
                        selected = item;
                        selected.Selected = true;
                        Play(cursorSound);
                    }, alignment: TextAnchor.MiddleCenter);
                return item;
            }
        }

        private void BuildOptionMenuRows(Transform parent, bool mailStyle, bool patternedStyle = false)
        {
            LovePlusOptionMenuItem selected = null;
            if (mailStyle)
            {
                AddPreviewCaption(parent, "邮件纹理", 108, 12);
                AddPreviewCaption(parent, "窄行居中裁切", -55, 11);
                AddItem("Mail Inbox", "收件箱", 70, 200, TextAnchor.MiddleLeft);
                selected = AddItem("Mail Sent", "已发送", 25, 218, TextAnchor.MiddleLeft);
                AddItem("Mail Drafts", "草稿", -20, 180, TextAnchor.MiddleLeft);
                AddItem("Mail Reply", "回复", -88, 126, TextAnchor.MiddleCenter);
                AddItem("Mail Close", "关闭", -130, 104, TextAnchor.MiddleCenter);
            }
            else
            {
                AddPreviewCaption(parent, "左对齐", 108, 12);
                AddPreviewCaption(parent, "居中对齐", -63, 12);
                AddItem("Diary", "日记", 70, 218, TextAnchor.MiddleLeft);
                selected = AddItem("Gallery", "回忆画廊", 22, 218, TextAnchor.MiddleLeft);
                AddItem("Photos", "照片相册", -26, 218, TextAnchor.MiddleLeft);
                AddItem("Map", "查看地图", -97, 186, TextAnchor.MiddleCenter);
                AddItem("Settings", "游戏设置", -145, 186, TextAnchor.MiddleCenter);
            }
            selected.Selected = true;

            LovePlusOptionMenuItem AddItem(string name, string label, float y, float width, TextAnchor alignment)
            {
                LovePlusOptionMenuItem item = null;
                var position = new Vector2(0, y);
                var objectName = (patternedStyle ? "Patterned Option " : "Option Menu ") + name;
                item = patternedStyle
                    ? LovePlusOptionMenuItem.CreatePatterned(parent, font, objectName, label, position, Select, width, alignment)
                    : mailStyle
                    ? LovePlusOptionMenuItem.CreateMail(parent, font, objectName, label, position, Select, width, alignment)
                    : LovePlusOptionMenuItem.Create(parent, font, objectName, label, position, Select, width, alignment);
                return item;

                void Select()
                {
                    selected.Selected = false;
                    selected = item;
                    selected.Selected = true;
                    Play(cursorSound);
                }
            }
        }

        private Text AddPreviewCaption(Transform parent, string label, float y, int fontSize = 11, float x = 0)
        {
            var caption = AddText(label, parent, label, fontSize, Ink,
                new Vector2(x, y), new Vector2(x == 0 ? 216 : 94, 22), TextAnchor.MiddleCenter);
            caption.fontStyle = FontStyle.Normal;
            caption.GetComponent<Shadow>().enabled = false;
            caption.raycastTarget = false;
            return caption;
        }
    }
}
