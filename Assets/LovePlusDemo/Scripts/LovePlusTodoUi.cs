using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Portrait reconstruction of MenuQuestTop, MenuQuestList,
    /// MenuQuestHistory, MenuQuestInfo and My Data status pages.
    /// </summary>
    public sealed class LovePlusTodoUi : MonoBehaviour
    {
        private const string TodoResourceRoot = "LovePlusDemo/UI/Todo/";
        private const string MyroomResourceRoot = "LovePlusDemo/UI/Myroom/";
        private const uint AchievementViewedBase = 0x4c740000;
        private const float HeaderHeight = 22f;
        private static readonly Color Ink = new Color(0.16f, 0.17f, 0.18f, 1f);
        private static readonly Color Cyan = new Color(0.18f, 0.88f, 0.91f, 1f);
        private static readonly Color Gray = new Color(0.62f, 0.68f, 0.69f, 1f);
        private static readonly Color DetailLabel = new Color32(0xD8, 0xD8, 0xD8, 0xFF);
        private static readonly Color DetailBorder = new Color32(0xAA, 0xAA, 0xAA, 0xFF);

        private GameObject ownerRoot;
        private Font font;
        private Func<ScenarioGameState> stateProvider;
        private Func<int> gameDayProvider;
        private Func<int> relationshipDaysProvider;
        private Action returnToRoom;
        private Action persistSeenState;
        private Action<uint> playSound;
        private Func<bool> loverMenusAvailable;
        private Action openInventory;
        private Action openCamera;
        private Func<bool> inventoryHasNew;
        private Func<bool> cameraHasNew;
        private Func<int?> walletBalanceProvider;
        private Func<int> loverGirlProvider;
        private Func<LovePlusLoverItemInventory> loverInventoryProvider;
        private Func<int> photoCountProvider;
        private Text statusCategory;
        private Text statusMoney;
        private GameObject statusTabsBar;
        private GameObject statusGridBorder;
        private GameObject statusAbilityPanel;
        private Text statusViewToggleLabel;
        private bool statusShowingAbility;

        private GameObject mainPage;
        private GameObject todoMenuPage;
        private GameObject activePage;
        private GameObject historyPage;
        private GameObject statusPage;
        private GameObject detailOverlay;
        private LovePlusFirstTutorialDialog tutorial;
        private RectTransform activeContent;
        private RectTransform historyContent;
        private RectTransform statusContent;
        private string statusCategoryFilter;
        private readonly List<(string Category, Image Background, Text Label)> statusCategoryTabs =
            new List<(string, Image, Text)>();
        private GameObject statusUnlockOverlay;
        private LovePlusInformationDialog statusUnlockDialog;
        private Text statusUnlockBody;
        private Text historyPoints;
        private readonly List<GameObject> pageStack = new List<GameObject>();
        private readonly List<(GameObject Badge, Func<bool> Visible)> newBadges =
            new List<(GameObject, Func<bool>)>();

        public bool IsVisible => ownerRoot != null && ownerRoot.activeSelf;
        public bool HasNewMyData => HasNewTodo() || HasNewAchievement() || HasNewInventory() || HasNewCamera();

        public void Initialize(
            GameObject root,
            Font uiFont,
            Func<ScenarioGameState> currentState,
            Func<int> currentGameDay,
            Func<int> relationshipDays,
            Action onReturnToRoom,
            Action onPersistSeenState,
            Action<uint> onPlaySound = null)
        {
            ownerRoot = root ?? throw new ArgumentNullException(nameof(root));
            font = uiFont ?? throw new ArgumentNullException(nameof(uiFont));
            stateProvider = currentState ?? throw new ArgumentNullException(nameof(currentState));
            gameDayProvider = currentGameDay ?? throw new ArgumentNullException(nameof(currentGameDay));
            relationshipDaysProvider = relationshipDays ?? throw new ArgumentNullException(nameof(relationshipDays));
            returnToRoom = onReturnToRoom ?? throw new ArgumentNullException(nameof(onReturnToRoom));
            persistSeenState = onPersistSeenState;
            playSound = onPlaySound;

            mainPage = CreatePage("ToDo Main Page", "我的数据");
            todoMenuPage = CreatePage("ToDo Overview Page", "ToDo一览");
            activePage = CreatePage("ToDo Active Page", "ToDo列表");
            historyPage = CreatePage("ToDo History Page", "ToDo历史");
            statusPage = CreatePage("Achievement Status Page", "状 态");

            BuildMainPage();
            BuildTodoMenuPage();
            activeContent = BuildListPage(activePage, false, out _);
            historyContent = BuildListPage(historyPage, true, out historyPoints);
            BuildStatusPage();
            BuildDetailOverlay();
            HideImmediately();
        }

        public void ConfigureLoverMenus(Func<bool> available, Action inventory, Action camera,
            Func<int?> walletBalance = null, Func<bool> newInventory = null, Func<bool> newCamera = null,
            Func<int> loverGirl = null, Func<LovePlusLoverItemInventory> loverInventory = null, Func<int> photoCount = null)
        {
            loverMenusAvailable = available;
            openInventory = inventory;
            openCamera = camera;
            walletBalanceProvider = walletBalance;
            inventoryHasNew = newInventory;
            cameraHasNew = newCamera;
            loverGirlProvider = loverGirl;
            loverInventoryProvider = loverInventory;
            photoCountProvider = photoCount;
        }

        public void ShowMainMenu(LovePlusPersistentSession friendTutorialSlot = null)
        {
            ownerRoot.SetActive(true);
            var showCollections = loverMenusAvailable?.Invoke() == true;
            mainPage.transform.Find("Inventory Button").gameObject.SetActive(showCollections);
            mainPage.transform.Find("Camera Button").gameObject.SetActive(showCollections);
            var count = showCollections ? 4 : 2;
            ((RectTransform)mainPage.transform.Find("ToDo List Button")).anchoredPosition = LovePlusOptionMenuItem.PatternedRowPosition(0, count);
            ((RectTransform)mainPage.transform.Find("Status Button")).anchoredPosition = LovePlusOptionMenuItem.PatternedRowPosition(1, count);
            ShowPage(mainPage);
            tutorial?.Dispose();
            tutorial = LovePlusFirstTutorialDialog.ShowTodo(ownerRoot.transform, font, friendTutorialSlot, playSound);
        }

        public void HideImmediately()
        {
            tutorial?.Dispose();
            tutorial = null;
            if (detailOverlay != null)
            {
                detailOverlay.SetActive(false);
            }
            if (ownerRoot != null)
            {
                ownerRoot.SetActive(false);
            }
        }

        private void BuildMainPage()
        {
            AddMenuButton(mainPage.transform, "ToDo List Button", "ToDo列表", 0, 4, () =>
            {
                ShowPage(todoMenuPage);
            }, HasNewTodo);
            AddMenuButton(mainPage.transform, "Status Button", "状态", 1, 4, () =>
            {
                statusCategoryFilter = null;
                statusShowingAbility = false;
                RebuildStatusList(enablePendingSpecialItems: true);
                ShowPage(statusPage);
            }, HasNewAchievement);
            AddMenuButton(mainPage.transform, "Inventory Button", "物品列表", 2, 4, () =>
            {
                HideImmediately(); openInventory?.Invoke();
            }, HasNewInventory);
            AddMenuButton(mainPage.transform, "Camera Button", "我的相机", 3, 4, () =>
            {
                HideImmediately(); openCamera?.Invoke();
            }, HasNewCamera);
            AddBackButton(mainPage.transform, () =>
            {
                mainPage.transform.Find("Header")?.SetAsLastSibling();
                LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)mainPage.transform, () =>
                {
                    HideImmediately();
                    returnToRoom();
                });
            });
        }

        private void BuildTodoMenuPage()
        {
            AddMenuButton(todoMenuPage.transform, "Active ToDo Button", "ToDo列表", 0, 2, () =>
            {
                RebuildTodoList(false);
                ShowPage(activePage);
            }, () => LovePlusTodoCatalog.Active(stateProvider(), Math.Max(0, gameDayProvider())).Any(item => item.IsNew));
            AddMenuButton(todoMenuPage.transform, "History ToDo Button", "ToDo记录", 1, 2, () =>
            {
                RebuildTodoList(true);
                ShowPage(historyPage);
            }, () => LovePlusTodoCatalog.History(stateProvider(), Math.Max(0, gameDayProvider())).Any(item => item.IsNew));
            AddBackButton(todoMenuPage.transform, () => ShowPage(mainPage));
        }

        private RectTransform BuildListPage(
            GameObject page,
            bool history,
            out Text pointsText)
        {
            pointsText = null;
            var style = history ? LovePlusWindowStyle.TelephoneDialog : LovePlusWindowStyle.InventoryPatternRounded;
            var panel = LovePlusWindowFrame.Create(page.transform,
                history ? "History Grid Panel" : "Active Grid Panel", style, Vector2.zero).rectTransform;
            Stretch(panel);
            panel.offsetMin = new Vector2(9, 40);
            panel.offsetMax = new Vector2(-9, -56);
            if (history)
            {
                pointsText = panel.GetComponent<LovePlusWindowFrame>().CreateDialogTitle(font, string.Empty);
                pointsText.fontSize = pointsText.resizeTextMaxSize = 11;
            }
            var viewportObject = CreateRectObject("Viewport", panel);
            var viewport = (RectTransform)viewportObject.transform;
            Stretch(viewport);
            viewport.offsetMin = new Vector2(6, 6);
            viewport.offsetMax = new Vector2(-6, history ? -38 : -6);
            viewportObject.AddComponent<RectMask2D>();

            var contentObject = CreateRectObject("Content", viewport);
            var content = contentObject.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 1f);
            var layout = contentObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, 4, 4);
            layout.spacing = 4f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlHeight = false;
            layout.childControlWidth = false;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;
            var fitter = contentObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 16f;

            AddBackButton(page.transform, () => ShowPage(todoMenuPage));
            return content;
        }

        private void BuildStatusPage()
        {
            var categoryPanel = AddDetailPanel(
                "Achievement Category", statusPage.transform,
                new Vector2(0f, 104f), new Vector2(216f, 30f),
                Color.white, 3f, 3f);
            categoryPanel.gameObject.AddComponent<CanvasGroup>().alpha = 0.65f;
            categoryPanel.rectTransform.anchorMin = categoryPanel.rectTransform.anchorMax = new Vector2(.5f, 1);
            categoryPanel.rectTransform.anchoredPosition = new Vector2(0, -70);
            statusCategory = AddText(
                "Category Text", statusPage.transform, "Friend Part", 11, Ink,
                new Vector2(0f, 105f), new Vector2(160f, 26f), TextAnchor.MiddleCenter);
            statusCategory.fontStyle = FontStyle.Bold;
            statusCategory.rectTransform.anchorMin = statusCategory.rectTransform.anchorMax = new Vector2(.5f, 1);
            statusCategory.rectTransform.anchoredPosition = new Vector2(0, -70);
            statusMoney = AddText("Money Value", statusPage.transform, string.Empty, 14,
                new Color32(63, 141, 208, 255), new Vector2(60f, 105f), new Vector2(82f, 26f), TextAnchor.MiddleRight);
            statusMoney.resizeTextForBestFit = true;
            statusMoney.rectTransform.anchorMin = statusMoney.rectTransform.anchorMax = new Vector2(.5f, 1);
            statusMoney.rectTransform.anchoredPosition = new Vector2(60, -70);
            statusMoney.resizeTextMinSize = 10;
            statusMoney.resizeTextMaxSize = 14;
            statusMoney.gameObject.SetActive(false);

            var tabsBar = statusTabsBar = CreateRectObject("Achievement Category Tabs", statusPage.transform);
            var tabsRect = tabsBar.GetComponent<RectTransform>();
            tabsRect.anchorMin = tabsRect.anchorMax = new Vector2(0.5f, 1f);
            tabsRect.anchoredPosition = new Vector2(0f, -86f);
            tabsRect.sizeDelta = new Vector2(222f, 18f);
            var tabSpecs = new (string Category, string Label)[]
            {
                (null, "全部"),
                ("Friend Part", "朋友"),
                ("Lover Part", "恋人"),
                ("Communication", "通信"),
                ("Memories", "回忆")
            };
            statusCategoryTabs.Clear();
            const float tabWidth = 42f;
            const float tabGap = 2.5f;
            var totalWidth = tabSpecs.Length * tabWidth + (tabSpecs.Length - 1) * tabGap;
            for (var i = 0; i < tabSpecs.Length; i++)
            {
                var spec = tabSpecs[i];
                var x = -totalWidth * 0.5f + tabWidth * 0.5f + i * (tabWidth + tabGap);
                var tabObj = CreateRectObject("Achievement Filter " + (spec.Category ?? "All"), tabsBar.transform);
                SetRect(tabObj.GetComponent<RectTransform>(), new Vector2(x, 0f), new Vector2(tabWidth, 17f));
                var bg = tabObj.AddComponent<Image>();
                bg.color = new Color32(236, 245, 245, 235);
                var label = AddText("Label", tabObj.transform, spec.Label, 8, Ink, Vector2.zero, new Vector2(tabWidth - 2f, 16f), TextAnchor.MiddleCenter);
                label.raycastTarget = false;
                var tabButton = tabObj.AddComponent<Button>();
                tabButton.targetGraphic = bg;
                tabButton.onClick.AddListener(() =>
                {
                    if (statusCategoryFilter == spec.Category) return;
                    statusCategoryFilter = spec.Category;
                    PlayConfirm();
                    RebuildStatusList(enablePendingSpecialItems: false);
                });
                BindSelectionSound(tabButton);
                statusCategoryTabs.Add((spec.Category, bg, label));
            }

            statusTabsBar.SetActive(false);

            var panel = LovePlusWindowFrame.Create(statusPage.transform, "Achievement Grid Panel",
                LovePlusWindowStyle.InventoryPatternRounded, Vector2.zero).rectTransform;
            statusGridBorder = panel.gameObject;
            Stretch(panel);
            panel.offsetMin = new Vector2(9, 44);
            panel.offsetMax = new Vector2(-9, -88);
            var viewportObject = CreateRectObject("Viewport", panel.transform);
            var viewport = viewportObject.GetComponent<RectTransform>();
            Stretch(viewport);
            viewport.offsetMin = new Vector2(6, 6);
            viewport.offsetMax = new Vector2(-6, -6);
            viewportObject.AddComponent<RectMask2D>();
            var contentObject = CreateRectObject("Content", viewport);
            statusContent = contentObject.GetComponent<RectTransform>();
            statusContent.anchorMin = new Vector2(0f, 1f);
            statusContent.anchorMax = new Vector2(1f, 1f);
            statusContent.pivot = new Vector2(0.5f, 1f);
            statusContent.anchoredPosition = Vector2.zero;
            statusContent.sizeDelta = new Vector2(0f, 1f);
            var layout = contentObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, 4, 4);
            layout.spacing = 4f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlHeight = false;
            layout.childControlWidth = false;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;
            var fitter = contentObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = statusContent;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 16f;
            AddBackButton(statusPage.transform, () => ShowPage(mainPage));

            var toggleBtnObj = CreateRectObject("Status View Toggle", statusPage.transform);
            var toggleRect = toggleBtnObj.GetComponent<RectTransform>();
            toggleRect.anchorMin = toggleRect.anchorMax = new Vector2(1f, 0f);
            toggleRect.pivot = new Vector2(1f, 0f);
            toggleRect.anchoredPosition = new Vector2(-10f, 10f);
            toggleRect.sizeDelta = new Vector2(68f, 24f);
            var toggleBg = toggleBtnObj.AddComponent<Image>();
            toggleBg.color = new Color32(72, 184, 192, 235);
            statusViewToggleLabel = AddText("Label", toggleBtnObj.transform, "能力详情", 9, Color.white,
                Vector2.zero, new Vector2(64f, 22f), TextAnchor.MiddleCenter);
            statusViewToggleLabel.raycastTarget = false;
            var toggleButton = toggleBtnObj.AddComponent<Button>();
            toggleButton.targetGraphic = toggleBg;
            toggleButton.onClick.AddListener(() =>
            {
                PlayConfirm();
                statusShowingAbility = !statusShowingAbility;
                RefreshStatusViewMode();
            });
            BindSelectionSound(toggleButton);
            toggleBtnObj.SetActive(false);

            statusAbilityPanel = CreateRectObject("Status Ability Panel", statusPage.transform);
            var abilityRect = statusAbilityPanel.GetComponent<RectTransform>();
            Stretch(abilityRect);
            abilityRect.offsetMin = new Vector2(9, 44);
            abilityRect.offsetMax = new Vector2(-9, -68);
            statusAbilityPanel.SetActive(false);

            statusUnlockOverlay = CreateRectObject("Achievement Unlock Overlay", statusPage.transform);
            Stretch(statusUnlockOverlay.GetComponent<RectTransform>());
            statusUnlockOverlay.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.42f);
            statusUnlockDialog = LovePlusInformationDialog.Create(statusUnlockOverlay.transform, font,
                "Achievement Unlock Dialog", Vector2.zero, "I N F O R M A T I O N", "成就特典解锁");
            statusUnlockDialog.ConfirmButton.name = "Unlock Confirm Button";
            statusUnlockBody = statusUnlockDialog.MessageLabel;
            statusUnlockOverlay.SetActive(false);
        }

        private void BuildDetailOverlay()
        {
            detailOverlay = CreateRectObject("ToDo Detail Overlay", ownerRoot.transform);
            Stretch(detailOverlay.GetComponent<RectTransform>());
            var dim = detailOverlay.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.18f);
            var dismiss = detailOverlay.AddComponent<Button>();
            dismiss.transition = Selectable.Transition.None;
            dismiss.onClick.AddListener(CloseDetail);

            var panel = AddDetailPanel(
                "Detail Panel", detailOverlay.transform,
                new Vector2(0f, 2f), new Vector2(218f, 222f), Color.white, 3f);
            var blocker = panel.gameObject.AddComponent<Button>();
            blocker.transition = Selectable.Transition.None;
            blocker.onClick.AddListener(() => { });
            AddDetailPanel(
                "Detail Title Backing", panel.transform,
                new Vector2(0f, 76f), new Vector2(188f, 34f),
                DetailLabel, 2f);
            AddText(
                "Detail Title", panel.transform, string.Empty, 11, Ink,
                new Vector2(0f, 76f), new Vector2(180f, 32f), TextAnchor.MiddleCenter);
            AddDetailPanel(
                "Deadline Backing", panel.transform,
                new Vector2(0f, 40f), new Vector2(188f, 28f),
                Color.white, 2f);
            AddDetailPanel(
                "Deadline Label Backing", panel.transform,
                new Vector2(-67f, 40f), new Vector2(42f, 16f),
                DetailLabel, 1f);
            AddText(
                "Deadline Label", panel.transform, "期限", 9, Ink,
                new Vector2(-67f, 41f), new Vector2(36f, 14f), TextAnchor.MiddleLeft);
            AddText(
                "Detail Deadline", panel.transform, string.Empty, 10, Ink,
                new Vector2(30f, 40f), new Vector2(120f, 22f), TextAnchor.MiddleCenter);
            AddDetailPanel(
                "Condition Backing", panel.transform,
                new Vector2(0f, -22f), new Vector2(188f, 92f),
                Color.white, 2f);
            AddDetailPanel(
                "Condition Label Backing", panel.transform,
                new Vector2(-67f, 10f), new Vector2(42f, 16f),
                DetailLabel, 1f);
            AddText(
                "Condition Label", panel.transform, "成功条件", 9, Ink,
                new Vector2(-67f, 11f), new Vector2(36f, 14f), TextAnchor.MiddleLeft);
            var description = AddText(
                "Detail Description", panel.transform, string.Empty, 9, Ink,
                new Vector2(0f, -35f), new Vector2(174f, 56f), TextAnchor.UpperLeft);
            description.horizontalOverflow = HorizontalWrapMode.Wrap;
            description.verticalOverflow = VerticalWrapMode.Truncate;
            AddDetailCloseButton(panel.transform);
            detailOverlay.SetActive(false);
        }

        private void RebuildTodoList(bool history)
        {
            var content = history ? historyContent : activeContent;
            ClearChildren(content);
            var state = stateProvider();
            var day = Math.Max(0, gameDayProvider());
            var items = history
                ? LovePlusTodoCatalog.History(state, day)
                : LovePlusTodoCatalog.Active(state, day);
            if (historyPoints != null)
            {
                historyPoints.text = $"获得的ToDo积分：<b><color=#26BFE4>{LovePlusFriendQuestState.ReadQuestPoints(state):0000}</color></b> p";
                historyPoints.supportRichText = true;
            }
            foreach (var item in items)
            {
                CreateTodoRow(content, item);
            }
        }

        private void CreateTodoRow(Transform parent, LovePlusTodoSnapshot item)
        {
            var row = CreateRectObject($"ToDo {item.Definition.QuestId}", parent);
            SetRect(row.GetComponent<RectTransform>(), Vector2.zero, new Vector2(202f, 44f));
            row.AddComponent<LayoutElement>().preferredHeight = 44f;
            var baseSprite = LoadSprite("Quest_Btn02_base");
            var baseImage = row.AddComponent<Image>();
            baseImage.sprite = baseSprite;
            baseImage.type = baseSprite != null ? Image.Type.Simple : Image.Type.Sliced;
            baseImage.color = Color.white;
            baseImage.preserveAspect = baseSprite != null;
            var selected = AddImage(
                "Selected", row.transform, LoadSprite("Quest_Btn02_On"),
                Vector2.zero, new Vector2(202f, 44f));
            selected.color = Cyan;
            selected.gameObject.SetActive(false);
            AddImage(
                "Heroine Face", row.transform,
                LoadSprite($"Quest_Face_0{item.Definition.FaceIndex}"),
                new Vector2(-80f, 1.5f), new Vector2(34f, 36f));
            AddText(
                "ToDo Title", row.transform, item.Definition.Title, 9, Ink,
                new Vector2(20f, 0f), new Vector2(150f, 34f), TextAnchor.MiddleCenter);
            if (item.IsNew)
            {
                AddNewBadge(row.transform, new Vector2(73, 14));
            }
            var button = row.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() =>
            {
                // The original list updates the upper detail when a new row is selected.
                playSound?.Invoke(0x01000319u);
                selected.gameObject.SetActive(true);
                ShowDetail(item);
            });
        }

        private void ShowDetail(LovePlusTodoSnapshot item)
        {
            var state = stateProvider();
            LovePlusTodoCatalog.MarkSeen(state, item);
            persistSeenState?.Invoke();
            FindText(detailOverlay.transform, "Detail Title").text = item.Definition.Title;
            FindText(detailOverlay.transform, "Deadline Label").text =
                item.Lifecycle == LovePlusTodoLifecycle.Active ? "期限" : "达成日期";
            FindText(detailOverlay.transform, "Detail Deadline").text = FormatDeadline(item);
            FindText(detailOverlay.transform, "Detail Description").text = item.Definition.Description;
            detailOverlay.SetActive(true);
            detailOverlay.transform.SetAsLastSibling();
        }

        private static string FormatDeadline(LovePlusTodoSnapshot item)
        {
            if (item.Lifecycle != LovePlusTodoLifecycle.Active)
            {
                switch (item.Lifecycle)
                {
                    case LovePlusTodoLifecycle.Finished:
                        return item.CompletionDate?.ToString("yyyy-MM-dd") ?? "────────";
                    case LovePlusTodoLifecycle.Failed: return "未达成";
                    case LovePlusTodoLifecycle.Cancelled: return "已取消";
                }
            }
            if (!item.DeadlineDifference.HasValue)
            {
                return "────────";
            }
            return item.DeadlineDifference.Value >= 0
                ? $"还有 {item.DeadlineDifference.Value} 天"
                : "期限已过";
        }

        private void CloseDetail()
        {
            detailOverlay.SetActive(false);
            if (activePage.activeSelf)
            {
                RebuildTodoList(false);
            }
            else if (historyPage.activeSelf)
            {
                RebuildTodoList(true);
            }
        }

        private void RebuildStatusList(bool enablePendingSpecialItems = false)
        {
            var lover = loverMenusAvailable?.Invoke() == true;
            statusCategory.text = lover ? "持有金钱：" : (string.IsNullOrEmpty(statusCategoryFilter) ? "Friend Part" : statusCategoryFilter);
            statusCategory.alignment = lover ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
            statusCategory.rectTransform.anchoredPosition = new Vector2(lover ? -45f : 0f, -70f);
            statusCategory.rectTransform.sizeDelta = new Vector2(lover ? 112f : 160f, 26f);
            statusMoney.gameObject.SetActive(lover);
            statusMoney.text = lover ? walletBalanceProvider?.Invoke()?.ToString() ?? "—" : string.Empty;
            statusPage.transform.Find("Achievement Category").GetComponent<CanvasGroup>().alpha = lover ? 1f : .65f;
            foreach (var tab in statusCategoryTabs)
            {
                var active = tab.Category == statusCategoryFilter;
                tab.Background.color = active ? new Color32(72, 184, 192, 255) : new Color32(236, 245, 245, 235);
                tab.Label.color = active ? Color.white : Ink;
            }
            ClearChildren(statusContent);
            var state = stateProvider();
            var relationshipDays = Math.Max(0, relationshipDaysProvider());
            if (enablePendingSpecialItems)
            {
                var specialItems = new LovePlusLoverSpecialItemState(state);
                var girlId = loverGirlProvider != null ? loverGirlProvider() : -1;
                var synced = specialItems.SyncOfflineAchievements(relationshipDays, girlId,
                    loverInventoryProvider?.Invoke(), photoCountProvider != null ? photoCountProvider() : -1);
                var enabledItems = specialItems.EnablePendingNewItems(girlId);
                if (synced.Length > 0 || enabledItems.Length > 0)
                {
                    persistSeenState?.Invoke();
                    if (enabledItems.Length > 0 && statusUnlockOverlay != null && statusUnlockDialog != null)
                    {
                        var lines = enabledItems.Take(4).Select(LovePlusLoverSpecialItemState.DescribeReward).ToList();
                        if (enabledItems.Length > 4) lines.Add($"……等共 {enabledItems.Length} 项特典");
                        statusUnlockOverlay.SetActive(true);
                        statusUnlockOverlay.transform.SetAsLastSibling();
                        statusUnlockDialog.ShowAcknowledgement(string.Join("\n", lines), () =>
                        {
                            PlayConfirm();
                            statusUnlockOverlay.SetActive(false);
                        }, "确定");
                    }
                    RefreshNewBadges();
                }
                else if (statusUnlockOverlay != null)
                {
                    statusUnlockOverlay.SetActive(false);
                }
            }
            var achievements = string.IsNullOrEmpty(statusCategoryFilter)
                ? LovePlusAchievementCatalog.All
                : LovePlusAchievementCatalog.All.Where(a => a.Category == statusCategoryFilter).ToArray();
            foreach (var achievement in achievements)
            {
                var unlocked = LovePlusAchievementCatalog.IsUnlocked(
                    achievement, state, relationshipDays);
                if (unlocked) state.WriteNativeValue(AchievementViewedBase + (uint)achievement.Number, 1);
                var row = CreateRectObject($"Achievement {achievement.Number:000}", statusContent);
                SetRect(row.GetComponent<RectTransform>(), Vector2.zero, new Vector2(202f, 44f));
                row.AddComponent<LayoutElement>().preferredHeight = 44f;
                var sprite = LoadSprite("Quest_Btn02_base");
                var image = row.AddComponent<Image>();
                image.sprite = sprite;
                image.color = Color.white;
                image.preserveAspect = true;
                // The circle's visible bounds are (2, 2)-(39, 39), not the
                // texture's left edge. Coordinates here use the source's top-left.
                const float rowSpriteScale = 202f / 208f;
                var circleCenter = new Vector2(
                    -101f + 20.5f * rowSpriteScale, 0.5f * rowSpriteScale);
                // HeartOff has asymmetric transparent/soft padding. Its measured
                // alpha-weighted centre is (7.61, 6.72) in the 16px source.
                var heartOpticalOffset = new Vector2(7.61f - 8f, 8f - 6.72f) * (24f / 16f);
                var heart = AddImage(
                    "Achievement Heart", row.transform, LoadSprite("Achievement_Heart"),
                    circleCenter - heartOpticalOffset, new Vector2(24f, 24f));
                heart.color = unlocked ? Color.white : new Color(1f, 1f, 1f, 0.40f);
                heart.raycastTarget = false;
                var number = AddText(
                    "Achievement Number", row.transform, achievement.Number.ToString("000"),
                    9, Ink,
                    new Vector2(circleCenter.x, 1.5f), new Vector2(34f, 34f), TextAnchor.MiddleCenter);
                number.fontStyle = FontStyle.Bold;
                var condition = AddText(
                    "Achievement Condition", row.transform, achievement.Condition,
                    10, unlocked ? Ink : new Color32(170, 170, 170, 255),
                    new Vector2(20f, 0f), new Vector2(150f, 39f), TextAnchor.MiddleLeft);
                condition.horizontalOverflow = HorizontalWrapMode.Wrap;
                condition.verticalOverflow = VerticalWrapMode.Truncate;
            }
            RefreshStatusViewMode();
        }

        private void RefreshStatusViewMode()
        {
            // BUG 1206-001: keep category filter tabs and ability-details toggle hidden.
            statusShowingAbility = false;
            statusCategoryFilter = null;
            if (statusTabsBar != null) statusTabsBar.SetActive(false);
            if (statusGridBorder != null) statusGridBorder.SetActive(true);
            if (statusAbilityPanel != null) statusAbilityPanel.SetActive(false);
            return;

            ClearChildren(statusAbilityPanel.transform);
            var state = stateProvider();
            var abilities = new LovePlusPlayerAbilityState(state);
            var days = Math.Max(0, relationshipDaysProvider());
            var girl = loverGirlProvider != null ? loverGirlProvider() : -1;
            var girlName = girl == 0 ? "高岭 爱花" : girl == 1 ? "小早川 凛子" : girl == 2 ? "姊崎 宁宁" : "朋友阶段";
            var todoPoints = LovePlusFriendQuestState.ReadQuestPoints(state);
            var summaryCard = AddDetailPanel("Ability Relationship Summary", statusAbilityPanel.transform,
                Vector2.zero, new Vector2(216f, 44f), Color.white, 2f, 4f);
            var sRect = summaryCard.rectTransform;
            sRect.anchorMin = sRect.anchorMax = new Vector2(0.5f, 1f);
            sRect.pivot = new Vector2(0.5f, 1f);
            sRect.anchoredPosition = new Vector2(0f, -2f);
            var summaryText = loverMenusAvailable?.Invoke() == true
                ? $"女友：{girlName}   交往第 {days} 天\nToDo积分：{todoPoints} p   已解锁特典：{new LovePlusLoverSpecialItemState(state).Count}"
                : $"当前阶段：朋友模式（第 {Math.Max(1, gameDayProvider() + 1)} 天）\nToDo积分：{todoPoints} p";
            var sLabel = AddText("Summary Text", summaryCard.transform, summaryText, 9, Ink,
                Vector2.zero, new Vector2(204f, 36f), TextAnchor.MiddleLeft);
            sLabel.horizontalOverflow = HorizontalWrapMode.Wrap;

            var axisNames = new[] { "运动", "知识", "感性", "魅力" };
            var axisColors = new[]
            {
                new Color32(236, 134, 152, 255),
                new Color32(118, 184, 232, 255),
                new Color32(142, 208, 148, 255),
                new Color32(238, 190, 108, 255)
            };
            for (var axis = 0; axis < 4; axis++)
            {
                var value = abilities.Get(axis);
                var ratio = Mathf.Clamp01(value / 255f);
                var cardObj = new GameObject("Ability Card " + axis, typeof(RectTransform), typeof(CanvasRenderer), typeof(LovePlusAbilityCardGraphic));
                cardObj.transform.SetParent(statusAbilityPanel.transform, false);
                var cRect = cardObj.GetComponent<RectTransform>();
                cRect.anchorMin = cRect.anchorMax = new Vector2(0.5f, 1f);
                cRect.pivot = new Vector2(0.5f, 1f);
                cRect.anchoredPosition = new Vector2(0f, -54f - axis * 42f);
                cRect.sizeDelta = new Vector2(216f, 36f);
                var cardGraphic = cardObj.GetComponent<LovePlusAbilityCardGraphic>();
                cardGraphic.color = new Color32(250, 252, 252, 245);
                cardGraphic.Configure(68f, 68f, 10f, 8f, 7f);
                cardGraphic.raycastTarget = false;

                var title = AddText("Axis Name", cardObj.transform, axisNames[axis], 9, Ink,
                    new Vector2(-72f, 10f), new Vector2(54f, 14f), TextAnchor.MiddleCenter);
                title.fontStyle = FontStyle.Bold;
                AddText("Axis Value", cardObj.transform, $"{value:000} / 255", 9, Ink,
                    new Vector2(68f, 9f), new Vector2(62f, 14f), TextAnchor.MiddleRight);

                var track = AddRoundedPanel("Bar Track", cardObj.transform, new Vector2(0f, -6f),
                    new Vector2(188f, 10f), new Color32(226, 234, 236, 255), 3f);
                var fillObj = CreateRectObject("Bar Fill", track.transform);
                var fillRect = fillObj.GetComponent<RectTransform>();
                fillRect.anchorMin = new Vector2(0f, 0f);
                fillRect.anchorMax = new Vector2(Mathf.Max(0.02f, ratio), 1f);
                fillRect.offsetMin = new Vector2(1f, 1f);
                fillRect.offsetMax = new Vector2(-1f, -1f);
                fillObj.AddComponent<Image>().color = axisColors[axis];
            }
        }

        private GameObject CreatePage(string name, string caption)
        {
            var page = CreateRectObject(name, ownerRoot.transform);
            Stretch(page.GetComponent<RectTransform>());
            if (page.GetComponentInParent<LovePlusSafeArea>(true) == null)
                page.AddComponent<LovePlusSafeArea>();
            var header = CreateRectObject("Header", page.transform);
            var headerRect = header.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, HeaderHeight);
            var headerImage = header.AddComponent<Image>();
            headerImage.color = Color.white;
            headerImage.raycastTarget = false;
            LovePlusMyroomHeaderLayout.ExtendAbove(header.transform);

            var pattern = AddImage(
                "Header Pattern", header.transform,
                LovePlus.Content.LovePlusResources.Load<Sprite>(MyroomResourceRoot + "common_BG_top240_00"),
                Vector2.zero, new Vector2(240f, HeaderHeight));
            pattern.preserveAspect = false;
            pattern.raycastTarget = false;
            pattern.gameObject.AddComponent<LovePlusSpriteFrameAnimation>().Initialize(
                pattern,
                new[]
                {
                    MyroomResourceRoot + "common_BG_top240_00",
                    MyroomResourceRoot + "common_BG_top240_01",
                    MyroomResourceRoot + "common_BG_top240_02",
                    MyroomResourceRoot + "common_BG_top240_03",
                    MyroomResourceRoot + "common_BG_top240_04"
                },
                1.5f);
            var clipboardSprite = LovePlus.Content.LovePlusResources.Load<Sprite>("LovePlusDemo/UI/RoomIconRedraw/common_icon_MYdata_RGBA4")
                ?? LovePlus.Content.LovePlusResources.Load<Sprite>(MyroomResourceRoot + "common_icon_MYdata_RGBA4");
            var clipboardIcon = AddImage(
                "Clipboard Icon", header.transform,
                clipboardSprite,
                new Vector2(-103f, -6f), new Vector2(40f, 40f));
            clipboardIcon.preserveAspect = true;
            LovePlusMyroomHeaderLayout.PlaceIcon(clipboardIcon.rectTransform,
                LovePlusMyroomHeaderLayout.IconSize("MYdata"), "MYdata");
            var title = AddText("Header Title", header.transform, caption, 14, Ink,
                Vector2.zero, new Vector2(170f, 20f), TextAnchor.MiddleCenter);
            LovePlusMyroomHeaderLayout.StyleCaption(title);
            pageStack.Add(page);
            return page;
        }

        private void AddMenuButton(
            Transform parent,
            string name,
            string label,
            int index,
            int count,
            Action onClick,
            Func<bool> showNew)
        {
            var button = LovePlusOptionMenuItem.CreatePatterned(parent, font, name, label,
                LovePlusOptionMenuItem.PatternedRowPosition(index, count), () =>
                {
                    if (LovePlusMenuSlide.IsPlaying(parent)) return;
                    PlayConfirm();
                    parent.Find("Header").SetAsLastSibling();
                    LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)parent, onClick);
                });
            BindSelectionSound(button);
            if (showNew != null)
            {
                var badge = AddNewBadge(button.transform, new Vector2(72, 15));
                newBadges.Add((badge.gameObject, showNew));
            }
        }

        private static Image AddNewBadge(Transform parent, Vector2 position)
        {
            var rect = (RectTransform)CreateRectObject("New Badge", parent).transform;
            SetRect(rect, position, new Vector2(25, 12));
            var badge = rect.gameObject.AddComponent<LovePlusHighDefinitionUiImage>();
            badge.sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(MyroomResourceRoot + "common_icon_new_RGBA4");
            badge.raycastTarget = false;
            return badge;
        }

        private void RefreshNewBadges()
        {
            foreach (var (badge, visible) in newBadges) badge.SetActive(visible());
        }

        private bool HasNewTodo() => LovePlusTodoCatalog.HasNew(stateProvider(), Math.Max(0, gameDayProvider()));

        private bool HasNewAchievement()
        {
            var state = stateProvider();
            var specialItems = new LovePlusLoverSpecialItemState(state);
            if (specialItems.IsAvailable && specialItems.Notification) return true;
            var days = Math.Max(0, relationshipDaysProvider());
            return LovePlusAchievementCatalog.All.Any(achievement =>
                state.ReadNativeValue(AchievementViewedBase + (uint)achievement.Number) == 0 &&
                LovePlusAchievementCatalog.IsUnlocked(achievement, state, days));
        }

        private bool HasNewInventory() => loverMenusAvailable?.Invoke() == true && inventoryHasNew?.Invoke() == true;
        private bool HasNewCamera() => loverMenusAvailable?.Invoke() == true && cameraHasNew?.Invoke() == true;

        private void AddBackButton(Transform parent, Action onClick)
        {
            var button = LovePlusMyroomBackButton.Create(parent, font, () =>
            {
                if (LovePlusMenuSlide.IsPlaying(parent)) return;
                playSound?.Invoke(0x0100031bu);
                onClick();
            });
            BindSelectionSound(button);
        }

        private void BindSelectionSound(Button button) =>
            LovePlusButtonPressSound.Bind(button, () => playSound?.Invoke(0x01000319u));

        private Image AddRoundedPanel(
            string name,
            Transform parent,
            Vector2 position,
            Vector2 size,
            Color color,
            float radius)
        {
            var panel = CreateRectObject(name, parent);
            SetRect(panel.GetComponent<RectTransform>(), position, size);
            var graphic = panel.AddComponent<Image>();
            graphic.color = color;
            graphic.type = Image.Type.Simple;
            return graphic;
        }

        private LovePlusRoundedRectGraphic AddDetailPanel(
            string name,
            Transform parent,
            Vector2 position,
            Vector2 size,
            Color fill,
            float borderWidth,
            float radius = 2f)
        {
            // A custom Graphic needs an explicit CanvasRenderer; Image adds
            // one automatically, but MaskableGraphic does not.
            var panel = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer),
                typeof(LovePlusRoundedRectGraphic));
            panel.transform.SetParent(parent, false);
            SetRect((RectTransform)panel.transform, position, size);
            var border = panel.GetComponent<LovePlusRoundedRectGraphic>();
            border.color = DetailBorder;
            border.Configure(radius);

            var interior = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer),
                typeof(LovePlusRoundedRectGraphic));
            interior.transform.SetParent(panel.transform, false);
            var rect = (RectTransform)interior.transform;
            Stretch(rect);
            rect.offsetMin = Vector2.one * borderWidth;
            rect.offsetMax = -Vector2.one * borderWidth;
            var background = interior.GetComponent<LovePlusRoundedRectGraphic>();
            background.color = fill;
            background.Configure(Mathf.Max(0f, radius - borderWidth));
            background.raycastTarget = false;
            return border;
        }

        private void AddDetailCloseButton(Transform parent)
        {
            var face = AddDetailPanel(
                "Close Detail", parent,
                new Vector2(0f, -94f), new Vector2(92f, 25f),
                Color.white, 2f);
            AddText(
                "Label", face.transform, "关闭", 10, Ink,
                Vector2.zero, new Vector2(86f, 23f), TextAnchor.MiddleCenter).raycastTarget = false;
            var button = face.gameObject.AddComponent<Button>();
            button.targetGraphic = face.transform.Find("Fill").GetComponent<Graphic>();
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(0.90f, 1f, 1f, 1f),
                pressedColor = new Color(0.73f, 0.95f, 0.96f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.75f, 0.75f, 0.75f, 1f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
            button.onClick.AddListener(CloseDetail);
        }

        private Text AddText(
            string name,
            Transform parent,
            string value,
            int size,
            Color color,
            Vector2 position,
            Vector2 dimensions,
            TextAnchor alignment)
        {
            var gameObject = CreateRectObject(name, parent);
            SetRect(gameObject.GetComponent<RectTransform>(), position, dimensions);
            var text = gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        private void AddTextButton(
            Transform parent,
            string name,
            string label,
            Vector2 position,
            Vector2 size,
            int fontSize,
            Action onClick)
        {
            var image = AddRoundedPanel(
                name, parent, position, size,
                new Color(1f, 1f, 1f, 0.06f), 4f);
            AddText("Label", image.transform, label, fontSize, Ink,
                Vector2.zero, size, TextAnchor.MiddleCenter).raycastTarget = false;
            var button = image.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.ColorTint;
            button.onClick.AddListener(() => onClick());
        }

        private static Image AddImage(
            string name,
            Transform parent,
            Sprite sprite,
            Vector2 position,
            Vector2 size)
        {
            var gameObject = CreateRectObject(name, parent);
            SetRect(gameObject.GetComponent<RectTransform>(), position, size);
            var image = gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = sprite != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            image.preserveAspect = sprite != null;
            return image;
        }

        private Sprite LoadSprite(string name) =>
            LovePlus.Content.LovePlusResources.Load<Sprite>(TodoResourceRoot + name);

        private static Text FindText(Transform root, string name)
        {
            var texts = root.GetComponentsInChildren<Text>(true);
            return texts.First(value => value.name == name);
        }

        private static void ClearChildren(Transform parent)
        {
            for (var index = parent.childCount - 1; index >= 0; index--)
            {
                var child = parent.GetChild(index).gameObject;
                child.SetActive(false);
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
        }

        private void ShowPage(GameObject page)
        {
            if (detailOverlay != null)
            {
                detailOverlay.SetActive(false);
            }
            RefreshNewBadges();
            foreach (var candidate in pageStack)
            {
                candidate.SetActive(candidate == page);
            }
        }

        private void PlayConfirm() => playSound?.Invoke(0x0100031au);

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.transform.SetParent(parent, false);
            return gameObject;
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
