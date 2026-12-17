using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        public RectTransform[] TitleMotionTargets
        {
            get
            {
                if (currentSubpage == null) return new[] { graphicsPage.activeSelf ? graphicsArea : soundPanelArea };
                if (currentSubpage == fontSettingsRoot) return new[] { fontPanelArea };
                if (currentSubpage == tutorialBrowserRoot) return new[] { tutorialPanelArea };
                if (currentSubpage == aboutPageRoot) return new[] { aboutPanelArea };
                var items = currentSubpage.GetComponentsInChildren<LovePlusOptionMenuItem>();
                return items.Length > 0 ? items.Select(item => (RectTransform)item.transform).ToArray()
                    : new[] { (RectTransform)currentSubpage.transform };
            }
        }

        private GameObject fontSettingsRoot;
        private GameObject tutorialBrowserRoot;
        private RectTransform tutorialPanelArea;
        private RectTransform tutorialPanel;
        private Text tutorialBrowserHeading;
        private GameObject tutorialListView;
        private RectTransform tutorialListContent;
        private Text tutorialEmptyLabel;
        private GameObject tutorialDetailView;
        private Text tutorialDetailBody;
        private ScrollRect tutorialDetailScroll;
        private LovePlus.Scenario.LovePlusFriendMailTextCatalog tutorialTexts;
        public Func<bool> FriendRoomContextProvider { get; set; }
        private GameObject currentSubpage;
        private (GameObject child, bool visible)[] subpageSiblings = Array.Empty<(GameObject, bool)>();
        private const float FontRowPitch = 39f;
        private RectTransform fontPanelArea;
        private RectTransform fontPanel;
        private Text fontSettingsTitle;
        private Text fontPreview;
        private ScrollRect fontList;
        private LovePlusOptionMenuItem[] fontOptions;
        private LovePlusFontRole editingFontRole;
        private string pendingFontId;
        private int fontPreviewVersion;

        private void OnEnable()
        {
            LovePlusFonts.Changed += RefreshFontControls;
            Canvas.preWillRenderCanvases += FitSettingsPanels;
        }

        private void OnDisable()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            StopLab();
#endif
            LovePlusFonts.Changed -= RefreshFontControls;
            Canvas.preWillRenderCanvases -= FitSettingsPanels;
        }

        private void FitSettingsPanels()
        {
            if (debugMenuPanel != null) FitSettingsPanel(debugMenuPanel, debugMenuPanelArea ?? (RectTransform)debugMenuRoot.transform);
            if (interactionGirlsPanel != null && interactionGirlsArea != null) FitSettingsPanel(interactionGirlsPanel, interactionGirlsArea);
            if (componentMenuPanel != null && componentMenuArea != null) FitSettingsPanel(componentMenuPanel, componentMenuArea);
            if (componentDetailPanel != null && componentDetailArea != null) FitSettingsPanel(componentDetailPanel, componentDetailArea);
            FitSettingsPanel(soundPanel, soundPanelArea);
            FitSettingsPanel(graphicsPanel, graphicsArea);
            if (graphicsBackendDialogPanel != null && graphicsModalArea != null)
                FitSettingsPanel(graphicsBackendDialogPanel, graphicsModalArea);
#if UNITY_ANDROID || UNITY_EDITOR
            FitSettingsPanel(optimizationPanel, optimizationArea);
            FitSettingsPanel(diagnosticPanel, diagnosticArea);
#endif
            FitSettingsPanel(fontPanel, fontPanelArea);
            FitSettingsPanel(tutorialPanel, tutorialPanelArea);
            if (aboutPanel != null && aboutPanelArea != null) FitSettingsPanel(aboutPanel, aboutPanelArea);
            if (aboutDialogArea != null)
            {
                if (aboutBugDialogRoot != null) FitSettingsPanel((RectTransform)aboutBugDialogRoot.transform, aboutDialogArea);
                if (aboutCreditsDialogRoot != null) FitSettingsPanel((RectTransform)aboutCreditsDialogRoot.transform, aboutDialogArea);
                if (aboutKnownIssuesDialogRoot != null) FitSettingsPanel((RectTransform)aboutKnownIssuesDialogRoot.transform, aboutDialogArea);
                if (aboutDisclaimerDialogRoot != null) FitSettingsPanel((RectTransform)aboutDisclaimerDialogRoot.transform, aboutDialogArea);
                if (aboutDebugNoticeDialogRoot != null) FitSettingsPanel((RectTransform)aboutDebugNoticeDialogRoot.transform, aboutDialogArea);
            }
        }

        private void ShowFontSettings(LovePlusFontRole role)
        {
            editingFontRole = role;
            pendingFontId = role == LovePlusFontRole.Story ? settings.StoryFontId : settings.InterfaceFontId;
            fontSettingsTitle.text = role == LovePlusFontRole.Story ? "剧情字体设置" : "UI 字体设置";
            fontPreview.font = LovePlusFonts.Current(role) ?? font;
            RefreshFontControls();
            ShowSubpage(fontSettingsRoot);
            var selected = Array.FindIndex(fontOptions, option => option.Selected);
            var hiddenHeight = fontList.content.sizeDelta.y - fontList.viewport.rect.height;
            fontList.StopMovement();
            fontList.verticalNormalizedPosition = hiddenHeight > 0
                ? 1 - Mathf.Clamp01((selected * FontRowPitch - FontRowPitch) / hiddenHeight)
                : 1;
        }

        private void ShowSubpage(GameObject page)
        {
            if (!IsVisible || currentSubpage == page) return;
            if (TryTransition(() => ShowSubpage(page))) return;
            CloseSubpageImmediately();
            subpageSiblings = overlayRoot.transform.Cast<Transform>()
                .Where(child => child.gameObject != page)
                .Select(child => (child.gameObject, child.gameObject.activeSelf)).ToArray();
            foreach (var (child, _) in subpageSiblings) child.SetActive(false);
            currentSubpage = page;
            page.SetActive(true);
#if UNITY_ANDROID || UNITY_EDITOR
            if (page == labPage) StartLab();
#endif
            page.transform.SetAsLastSibling();
            Play(cursorSound);
        }

        private void BuildFontSettings()
        {
            fontSettingsRoot = CreateRectObject("Font Settings Page", overlayRoot.transform);
            Stretch((RectTransform)fontSettingsRoot.transform);
            fontSettingsRoot.AddComponent<Image>().color = Color.clear;
            var safe = (RectTransform)CreateRectObject("Font Settings Safe Area", fontSettingsRoot.transform).transform;
            Stretch(safe);
            safe.gameObject.AddComponent<LovePlusSafeArea>();
            fontPanelArea = (RectTransform)CreateRectObject("Font Settings Panel Area", safe).transform;
            Stretch(fontPanelArea);
            fontPanelArea.offsetMin = new Vector2(0, 43);
            fontPanelArea.offsetMax = new Vector2(0, -10);
            var frame = LovePlusWindowFrame.Create(fontPanelArea, "Font Settings Background",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 382));
            fontPanel = frame.rectTransform;

            fontSettingsTitle = SettingsLabel(fontPanel, "Font Settings Title", string.Empty, 15,
                new Vector2(0, 167), new Vector2(200, 26), TextAnchor.MiddleCenter);
            fontPreview = SettingsLabel(fontPanel, "Font Preview", "今天也想见到你。\n今日も会いたいな。", 13,
                new Vector2(0, 124), new Vector2(198, 46), TextAnchor.MiddleCenter);
            fontPreview.lineSpacing = 1.15f;
            fontPreview.GetComponent<LovePlusFontBinding>().enabled = false;
            AddSolidImage("Font Preview Divider", fontPanel, new Color32(204, 210, 211, 255),
                new Vector2(0, 94), new Vector2(198, 1));

            var list = (RectTransform)CreateRectObject("Font List", fontPanel).transform;
            SetRect(list, new Vector2(0, -44), new Vector2(206, 252));
            list.gameObject.AddComponent<Image>().color = Color.clear;
            list.gameObject.AddComponent<RectMask2D>();
            var content = (RectTransform)CreateRectObject("Font List Content", list).transform;
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f, 1);
            content.sizeDelta = new Vector2(0, LovePlusFonts.Entries.Count * FontRowPitch + 4);
            content.anchoredPosition = Vector2.zero;
            fontList = list.gameObject.AddComponent<ScrollRect>();
            fontList.viewport = list;
            fontList.content = content;
            fontList.horizontal = false;
            fontList.movementType = ScrollRect.MovementType.Clamped;
            fontOptions = new LovePlusOptionMenuItem[LovePlusFonts.Entries.Count];
            for (var i = 0; i < fontOptions.Length; i++)
            {
                var entry = LovePlusFonts.Entries[i];
                var option = LovePlusOptionMenuItem.Create(content, font, "Font Option " + entry.id,
                    entry.label, Vector2.zero, () => ChooseFont(entry.id), width: 248,
                    alignment: TextAnchor.MiddleCenter);
                option.Label.fontStyle = FontStyle.Normal;
                option.Label.fontSize = 15;
                var row = (RectTransform)option.transform;
                row.anchorMin = row.anchorMax = new Vector2(.5f, 1);
                row.anchoredPosition = new Vector2(0, -20 - i * FontRowPitch);
                row.localScale = Vector3.one * .8f;
                fontOptions[i] = option;
            }

            var cancel = LovePlusTexturedButton.CreateArced(safe, font, "Font Settings Cancel", "取消",
                Vector2.zero, arcOnRight: true, onClick: BackFromFontSettings);
            var confirm = LovePlusTexturedButton.CreateArced(safe, font, "Font Settings Confirm", "确定",
                Vector2.zero, arcOnRight: false, onClick: ConfirmFontSettings);
            AnchorFontAction((RectTransform)cancel.transform, Vector2.zero);
            AnchorFontAction((RectTransform)confirm.transform, new Vector2(1, 0));
            fontSettingsRoot.SetActive(false);
        }

        private static void AnchorFontAction(RectTransform button, Vector2 corner)
        {
            button.anchorMin = button.anchorMax = button.pivot = corner;
            button.anchoredPosition = Vector2.zero;
        }

        private void ConfirmFontSettings()
        {
            if (currentSubpage != fontSettingsRoot) return;
            var id = pendingFontId;
            var previous = editingFontRole == LovePlusFontRole.Story ? settings.StoryFontId : settings.InterfaceFontId;
            if (id != previous)
            {
                if (editingFontRole == LovePlusFontRole.Story) settings.StoryFontId = id;
                else settings.InterfaceFontId = id;
                CommitChange();
            }
            CloseSubpage();
            Play(confirmSound);
        }

        private void BackFromFontSettings()
        {
            CloseSubpage();
            Play(cancelSound);
        }

        private void CloseSubpage()
        {
            if (currentSubpage == null || TryTransition(CloseSubpage)) return;
            CloseSubpageImmediately();
        }

        private void CloseSubpageImmediately()
        {
            if (currentSubpage == null) return;
            if (currentSubpage == fontSettingsRoot)
            {
                pendingFontId = null;
                fontPreviewVersion++;
            }
            if (currentSubpage == aboutPageRoot)
            {
                DismissAboutDialogImmediately();
            }
#if UNITY_ANDROID || UNITY_EDITOR
            if (currentSubpage == labPage) StopLab();
#endif
            currentSubpage.SetActive(false);
            currentSubpage = null;
            foreach (var (child, visible) in subpageSiblings)
                if (child != null) child.SetActive(visible);
            subpageSiblings = Array.Empty<(GameObject, bool)>();
        }

        private void ChooseFont(string id)
        {
            if (currentSubpage != fontSettingsRoot || pendingFontId == id) return;
            pendingFontId = id;
            var version = ++fontPreviewVersion;
            var entry = LovePlusFonts.Entries.First(item => item.id == id);
            if (!Application.isPlaying)
            {
                fontPreview.font = LovePlus.Content.LovePlusResources.Load<Font>(entry.resource) ?? font;
                RefreshFontControls();
                return;
            }
            var request = LovePlus.Content.LovePlusResources.LoadAsync<Font>(entry.resource);
            void ApplyPreview()
            {
                if (this == null || version != fontPreviewVersion || currentSubpage != fontSettingsRoot) return;
                fontPreview.font = request.asset as Font ?? font;
            }
            if (request.isDone) ApplyPreview();
            else request.completed += _ => ApplyPreview();
            RefreshFontControls();
            Play(cursorSound);
        }

        private void RefreshFontControls()
        {
            if (settings == null) return;
            if (storyFontName != null) storyFontName.text = LovePlusFonts.Label(settings.StoryFontId);
            if (interfaceFontName != null) interfaceFontName.text = LovePlusFonts.Label(settings.InterfaceFontId);
            if (fontOptions == null) return;
            var selected = pendingFontId ?? (editingFontRole == LovePlusFontRole.Story ? settings.StoryFontId : settings.InterfaceFontId);
            for (var i = 0; i < fontOptions.Length; i++)
                fontOptions[i].Selected = LovePlusFonts.Entries[i].id == selected;
        }

        private void BuildTutorialBrowser()
        {
            tutorialBrowserRoot = CreateRectObject("Tutorial Browser Page", overlayRoot.transform);
            Stretch((RectTransform)tutorialBrowserRoot.transform);
            tutorialBrowserRoot.AddComponent<Image>().color = Color.clear;
            LovePlusTitleBar.CreateScreen(tutorialBrowserRoot.transform, font, "Tutorial Browser Title Bar", "教程说明");
            var safe = (RectTransform)CreateRectObject("Tutorial Browser Safe Area", tutorialBrowserRoot.transform).transform;
            Stretch(safe);
            safe.gameObject.AddComponent<LovePlusSafeArea>();
            tutorialPanelArea = (RectTransform)CreateRectObject("Tutorial Panel Area", safe).transform;
            Stretch(tutorialPanelArea);
            tutorialPanelArea.offsetMin = new Vector2(0, 43);
            tutorialPanelArea.offsetMax = new Vector2(0, -40);
            var frame = LovePlusWindowFrame.Create(tutorialPanelArea, "Tutorial Browser Background",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(226, 382));
            tutorialPanel = frame.rectTransform;

            tutorialBrowserHeading = SettingsLabel(tutorialPanel, "Tutorial Browser Heading", "已查看的教程", 13,
                new Vector2(0, 167), new Vector2(200, 24), TextAnchor.MiddleCenter);
            AddSolidImage("Tutorial Browser Divider", tutorialPanel, new Color32(204, 210, 211, 255),
                new Vector2(0, 148), new Vector2(198, 1));

            tutorialListView = CreateRectObject("Tutorial List Viewport", tutorialPanel);
            SetRect((RectTransform)tutorialListView.transform, new Vector2(0, -18), new Vector2(204, 318));
            tutorialListView.AddComponent<Image>().color = Color.clear;
            tutorialListView.AddComponent<RectMask2D>();
            var listContentObj = CreateRectObject("Tutorial List Content", tutorialListView.transform);
            tutorialListContent = (RectTransform)listContentObj.transform;
            tutorialListContent.anchorMin = new Vector2(0, 1);
            tutorialListContent.anchorMax = Vector2.one;
            tutorialListContent.pivot = new Vector2(.5f, 1);
            tutorialListContent.anchoredPosition = Vector2.zero;
            tutorialListContent.sizeDelta = new Vector2(0, 0);
            var listLayout = listContentObj.AddComponent<VerticalLayoutGroup>();
            listLayout.padding = new RectOffset(2, 2, 4, 4);
            listLayout.spacing = 4f;
            listLayout.childAlignment = TextAnchor.UpperCenter;
            listLayout.childControlWidth = false;
            listLayout.childControlHeight = false;
            listLayout.childForceExpandWidth = false;
            listLayout.childForceExpandHeight = false;
            listContentObj.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var listScroll = tutorialListView.AddComponent<ScrollRect>();
            listScroll.viewport = (RectTransform)tutorialListView.transform;
            listScroll.content = tutorialListContent;
            listScroll.horizontal = false;
            listScroll.movementType = ScrollRect.MovementType.Clamped;

            tutorialEmptyLabel = SettingsLabel(tutorialPanel, "Tutorial Empty Label", "暂无已查看的教程说明。", 11,
                new Vector2(0, 0), new Vector2(196, 40), TextAnchor.MiddleCenter);
            tutorialEmptyLabel.gameObject.SetActive(false);

            tutorialDetailView = CreateRectObject("Tutorial Detail Viewport", tutorialPanel);
            SetRect((RectTransform)tutorialDetailView.transform, new Vector2(0, -18), new Vector2(198, 318));
            tutorialDetailView.AddComponent<Image>().color = Color.clear;
            tutorialDetailView.AddComponent<RectMask2D>();
            tutorialDetailBody = SettingsLabel(tutorialDetailView.transform, "Tutorial Detail Body", string.Empty, 11,
                Vector2.zero, new Vector2(194, 318), TextAnchor.UpperLeft);
            tutorialDetailBody.verticalOverflow = VerticalWrapMode.Overflow;
            tutorialDetailBody.lineSpacing = 1.2f;
            var bodyRect = tutorialDetailBody.rectTransform;
            bodyRect.anchorMin = new Vector2(0, 1);
            bodyRect.anchorMax = Vector2.one;
            bodyRect.pivot = new Vector2(.5f, 1);
            bodyRect.anchoredPosition = Vector2.zero;
            bodyRect.sizeDelta = new Vector2(0, 318);
            tutorialDetailBody.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            tutorialDetailScroll = tutorialDetailView.AddComponent<ScrollRect>();
            tutorialDetailScroll.viewport = (RectTransform)tutorialDetailView.transform;
            tutorialDetailScroll.content = bodyRect;
            tutorialDetailScroll.horizontal = false;
            tutorialDetailScroll.movementType = ScrollRect.MovementType.Clamped;
            tutorialDetailView.SetActive(false);

            var back = LovePlusTexturedButton.CreateArced(safe, font, "Tutorial Browser Back", "返回",
                Vector2.zero, arcOnRight: true, onClick: BackFromTutorialBrowser, height: 29);
            AnchorFontAction((RectTransform)back.transform, Vector2.zero);
            tutorialBrowserRoot.SetActive(false);
        }

        public void OpenTutorialBrowser()
        {
            if (!IsVisible) return;
            RebuildTutorialList();
            ShowSubpage(tutorialBrowserRoot);
        }

        private void RebuildTutorialList()
        {
            tutorialBrowserHeading.text = "已查看的教程";
            tutorialDetailView.SetActive(false);
            tutorialListView.SetActive(true);
            for (var i = tutorialListContent.childCount - 1; i >= 0; i--)
                DestroyImmediate(tutorialListContent.GetChild(i).gameObject);

            var guide = GuideProvider?.Invoke();
            if (guide == null)
            {
                tutorialEmptyLabel.gameObject.SetActive(true);
                return;
            }
            if (tutorialTexts == null)
            {
                try { tutorialTexts = LovePlus.Scenario.LovePlusFriendMailTextCatalog.LoadFromResources(); }
                catch { tutorialTexts = null; }
            }

            var added = 0;
            // Native 0x4d90f4 selection 11 -> task 0x9a (MypageTutorial) is always enabled
            // in Friend Mode (0x56000b03 bit 11). Expose a replayable Friend MyPage tutorial
            // combining group 0's explanatory pages and Friend Home HELP entries (0x1902 7..12).
            if (FriendRoomContextProvider?.Invoke() == true)
            {
                var row = CreateRectObject("Tutorial Friend Mypage", tutorialListContent);
                SetRect((RectTransform)row.transform, Vector2.zero, new Vector2(198, 30));
                row.AddComponent<LayoutElement>().preferredHeight = 30f;
                var btn = LovePlusTexturedButton.Create(row.transform, font, "Tutorial Friend Mypage Button",
                    "朋友主页操作说明", Vector2.zero, new Vector2(196, 28), ShowFriendMypageTutorialDetail, fontSize: 10);
                LovePlusButtonPressSound.Bind(btn, () => Play(cursorSound));
                added++;
            }

            var categoryCount = LovePlus.Scenario.LovePlusLplusPresentation.GuideCategoryCount;
            for (var cat = 0; cat < categoryCount; cat++)
            {
                LovePlus.Scenario.LovePlusLplusPresentation.GetGuideCategoryRange(cat, out var start, out var end);
                var seenIndices = new System.Collections.Generic.List<int>();
                for (var idx = start; idx < end; idx++)
                {
                    if (guide.HasSeenTutorial(idx)) seenIndices.Add(idx);
                }
                if (seenIndices.Count == 0) continue;
                // If only the opening confirmation question (start + 1) was marked seen
                // (e.g. player declined the first-time prompt), expand to the full
                // explanatory pages so the category remains readable on replay.
                var displayIndices = seenIndices.Count == 1 && seenIndices[0] == start + 1 && start + 2 < end
                    ? Enumerable.Range(start + 2, end - (start + 2)).ToArray()
                    : seenIndices.ToArray();
                var title = ResolveTutorialText(start, $"教程 {cat + 1:00}");
                var capturedTitle = title;
                var capturedSeenIndices = seenIndices.ToArray();
                var capturedDisplayIndices = displayIndices;
                var capturedHasNew = seenIndices.Any(guide.HasNewTutorial);
                var label = capturedHasNew ? $"[NEW] {capturedTitle}" : capturedTitle;
                var row = CreateRectObject($"Tutorial Category {cat:00}", tutorialListContent);
                SetRect((RectTransform)row.transform, Vector2.zero, new Vector2(198, 30));
                row.AddComponent<LayoutElement>().preferredHeight = 30f;
                var btn = LovePlusTexturedButton.Create(row.transform, font, $"Tutorial Category Button {cat:00}",
                    label, Vector2.zero, new Vector2(196, 28),
                    () => ShowTutorialDetail(capturedTitle, capturedDisplayIndices, capturedSeenIndices), fontSize: 10);
                LovePlusButtonPressSound.Bind(btn, () => Play(cursorSound));
                added++;
            }
            tutorialEmptyLabel.gameObject.SetActive(added == 0);
        }

        private void ShowFriendMypageTutorialDetail()
        {
            var builder = new System.Text.StringBuilder();
            var introStart = LovePlus.Scenario.LovePlusLplusPresentation.GuideTextIndex(0, 0);
            foreach (var offset in new[] { 2, 3 })
            {
                var body = ResolveTutorialText(introStart + offset, string.Empty);
                if (string.IsNullOrWhiteSpace(body)) continue;
                if (builder.Length > 0) builder.Append("\n\n");
                builder.Append(body);
            }
            var helpItems = new (string Label, int Index)[]
            {
                ("日程", 7), ("我的数据", 8), ("邮件", 9), ("睡觉", 10), ("选项", 11), ("保存", 12)
            };
            foreach (var (label, index) in helpItems)
            {
                var help = ResolveHelpText(index, string.Empty);
                if (string.IsNullOrWhiteSpace(help)) continue;
                if (builder.Length > 0) builder.Append("\n\n");
                builder.Append("【").Append(label).Append("】\n").Append(help);
            }
            if (builder.Length == 0)
                builder.Append("在朋友模式主页可安排日程、收发邮件、查看我的数据、调整选项并保存进度。");
            tutorialBrowserHeading.text = "朋友主页操作说明";
            tutorialDetailBody.text = builder.ToString();
            tutorialListView.SetActive(false);
            tutorialEmptyLabel.gameObject.SetActive(false);
            tutorialDetailView.SetActive(true);
            Canvas.ForceUpdateCanvases();
            tutorialDetailScroll.verticalNormalizedPosition = 1f;
            Play(confirmSound);
        }

        private void ShowTutorialDetail(string title, int[] indices, int[] newFlagIndices = null)
        {
            var guide = GuideProvider?.Invoke();
            var clearedAny = false;
            var toClear = newFlagIndices ?? indices;
            for (var i = 0; i < toClear.Length; i++)
            {
                var idx = toClear[i];
                if (guide != null && guide.HasNewTutorial(idx))
                {
                    guide.ClearTutorialNew(idx);
                    clearedAny = true;
                }
            }
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < indices.Length; i++)
            {
                var idx = indices[i];
                var body = ResolveTutorialText(idx, string.Empty);
                if (string.IsNullOrWhiteSpace(body) || body == title) continue;
                if (builder.Length > 0) builder.Append("\n\n");
                builder.Append(body);
            }
            if (builder.Length == 0 && indices.Length > 0)
                builder.Append(ResolveTutorialText(indices[0], title));
            if (clearedAny) OnTutorialStateChanged?.Invoke();

            tutorialBrowserHeading.text = title;
            tutorialDetailBody.text = builder.ToString();
            tutorialListView.SetActive(false);
            tutorialEmptyLabel.gameObject.SetActive(false);
            tutorialDetailView.SetActive(true);
            Canvas.ForceUpdateCanvases();
            tutorialDetailScroll.verticalNormalizedPosition = 1f;
            Play(confirmSound);
        }

        private string ResolveHelpText(int index, string fallback)
        {
            if (tutorialTexts == null) return fallback;
            try
            {
                var value = tutorialTexts.Resolve(0x1902, index);
                return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
            }
            catch { return fallback; }
        }

        private string ResolveTutorialText(int index, string fallback)
        {
            if (tutorialTexts == null) return fallback;
            try
            {
                var value = tutorialTexts.Resolve(0x1900, index);
                return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
            }
            catch { return fallback; }
        }

        private void BackFromTutorialBrowser()
        {
            if (tutorialDetailView != null && tutorialDetailView.activeSelf)
            {
                RebuildTutorialList();
                Play(cancelSound);
                return;
            }
            CloseSubpage();
            Play(cancelSound);
        }
    }
}
