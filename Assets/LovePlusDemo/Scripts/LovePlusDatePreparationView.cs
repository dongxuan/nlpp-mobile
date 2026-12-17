using System;
using System.Collections.Generic;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Single-screen presentation of the actual retained native135 child.
    /// Business content is supplied by CaptureAbilityPreview; drawing and sizing
    /// here do not change player state or determine any effect/skill conditions.</summary>
    public sealed class LovePlusDatePreparationView : MonoBehaviour
    {
        private static readonly Color Ink = new Color32(48, 65, 67, 255);
        private static readonly Color PlateGray = new Color32(95, 95, 95, 255);
        private const float InformationHeight = 250;
        private const float AllocationGap = 7;
        private float InformationPanelHeight => Preview?.RecommendedGrade > 3 ? 274 : InformationHeight;
        private Font font;
        private LovePlusLoverDatePreparation preparation;
        private LovePlusFriendMailTextCatalog text;
        private Func<bool> current;
        private Action<int[]> confirm;
        private int[] selected = new int[4];
        private readonly List<LovePlusDatePowerHeartGraphic>[] hearts = {
            new List<LovePlusDatePowerHeartGraphic>(), new List<LovePlusDatePowerHeartGraphic>(),
            new List<LovePlusDatePowerHeartGraphic>(), new List<LovePlusDatePowerHeartGraphic>() };
        private readonly List<RawImage> planImages = new List<RawImage>();
        private readonly List<RawImage> recommendationImages = new List<RawImage>();
        private readonly List<Text> rewardTexts = new List<Text>();
        private readonly List<RectTransform> planSlots = new List<RectTransform>();
        private readonly List<RectTransform> rewardRows = new List<RectTransform>();
        private readonly List<RectTransform> abilityRows = new List<RectTransform>();
        private RectTransform body, content, information, abilities;
        private RectTransform destination, planHeading, rewardHeading;
        private Text locationCaption, recommendationCaption;
        private Text location;
        private LovePlusTexturedButton details, accept;
        private GameObject helpRoot, noticeRoot;
        private RectTransform helpWindow;
        private CanvasGroup exitCanvasGroup;
        private bool exitFeedbackActive;
        private float exitFeedbackElapsed;
        private bool initialized, disposed;
        private Vector2 lastSize;
        public LovePlusLoverDateAbilityPreview Preview { get; private set; }
        public bool HelpVisible => helpRoot != null && helpRoot.activeSelf;
        public bool NoticeVisible => noticeRoot != null && noticeRoot.activeSelf;
        public IReadOnlyList<int> Selected => Array.AsReadOnly((int[])selected.Clone());

        public static LovePlusDatePreparationView Create(Transform parent, Font font,
            LovePlusLoverDatePreparation preparation, Func<bool> current, Action<int[]> confirm)
        {
            var root = Rect("Date Preparation", parent);
            Stretch(root);
            ExtendToScreenTop(root);
            var view = root.gameObject.AddComponent<LovePlusDatePreparationView>();
            view.font = font; view.preparation = preparation; view.current = current; view.confirm = confirm;
            view.text = LovePlusFriendMailTextCatalog.LoadFromResources();
            view.Build(); view.initialized = true; view.Layout(); view.Refresh();
            return view;
        }

        private bool IsCurrent => this != null && !disposed && gameObject.activeInHierarchy && current();

        private void Build()
        {
            var title = Rect("Preparation Instruction", transform);
            title.anchorMin = new Vector2(0, 1); title.anchorMax = Vector2.one;
            title.pivot = new Vector2(.5f, 1); title.sizeDelta = new Vector2(0, 18);
            title.gameObject.AddComponent<Image>().color = PlateGray;
            Label(title, "Instruction", "请选择本次要使用的男友力", 10, Color.white, Vector2.zero, new Vector2(230, 18));

            body = Rect("Preparation Viewport", transform);
            Stretch(body); body.offsetMin = new Vector2(4, 43); body.offsetMax = new Vector2(-4, -24);
            body.gameObject.AddComponent<Image>().color = Color.clear;
            body.gameObject.AddComponent<RectMask2D>();
            content = Rect("Preparation Content", body);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f, 1);
            var scroll = body.gameObject.AddComponent<ScrollRect>();
            scroll.content = content; scroll.viewport = body; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 24;

            var frame = LovePlusWindowFrame.Create(content, "Date Information",
                LovePlusWindowStyle.InventoryPatternRounded, Vector2.zero, new Vector2(232, InformationHeight));
            information = frame.rectTransform;
            information.anchorMin = information.anchorMax = new Vector2(.5f, 1);
            information.pivot = new Vector2(.5f, 1);
            locationCaption = Caption("Location Caption", "约会地点");
            destination = Plate(information, "Location Value", PlateGray, false);
            location = Label(destination, "Location Text", string.Empty, 11, Color.white, Vector2.zero, new Vector2(139, 18));
            planHeading = Section("Plan Heading", "约会计划");
            for (var i = 0; i < 12; i++)
            {
                var slot = Box(information, "Plan Slot " + i, Vector2.zero,
                    new Vector2(33, 33), 2, new Color32(222, 227, 225, 255), new Color32(165, 175, 172, 255));
                planSlots.Add(slot);
                var image = Rect("Plan Icon " + i, slot).gameObject.AddComponent<RawImage>();
                image.rectTransform.sizeDelta = new Vector2(31, 31); image.raycastTarget = false;
                planImages.Add(image);
            }
            rewardHeading = Section("Reward Heading", "约会奖励");
            recommendationCaption = Caption("Recommendation Caption", "推荐男友力");
            for (var i = 0; i < 6; i++)
            {
                var image = Rect("Recommended Heart " + i, information).gameObject.AddComponent<RawImage>();
                image.rectTransform.sizeDelta = new Vector2(19, 17.1f); image.raycastTarget = false;
                recommendationImages.Add(image);
            }
            for (var i = 0; i < 3; i++)
            {
                var row = Plate(information, "Reward " + i, PlateGray, false);
                rewardRows.Add(row);
                rewardTexts.Add(Label(row, "Reward Text " + i, string.Empty, 9, Color.white, Vector2.zero, new Vector2(108, 16)));
            }
            abilities = Rect("Ability Allocation", content);
            abilities.anchorMin = abilities.anchorMax = new Vector2(.5f, 1);
            abilities.pivot = new Vector2(.5f, 1);
            var available = preparation.AbilitySelectionAvailableGrades;
            if (available == null) throw new InvalidOperationException("The native135 ability snapshot is absent.");
            for (var axis = 0; axis < 4; axis++) BuildAbilityRow(axis, available[axis]);

            accept = LovePlusTexturedButton.CreateArced(transform, font, "Ability Confirm", "确定", Vector2.zero,
                arcOnRight: false, onClick: Confirm);
            var ar = (RectTransform)accept.transform; ar.anchorMin = ar.anchorMax = ar.pivot = new Vector2(1, 0);
            details = LovePlusTexturedButton.Create(information, font, "Ability Details", "详细", Vector2.zero,
                new Vector2(54, 18), ToggleHelp, padding: new RectOffset(3, 3, 1, 1), fontSize: 9);
        }

        private RectTransform Section(string name, string label)
        {
            var bar = Plate(information, name, Color.white);
            var caption = Label(bar, "Label", label, 11, Ink, Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            Stretch(caption.rectTransform); caption.rectTransform.offsetMin = new Vector2(6, 1);
            caption.rectTransform.offsetMax = new Vector2(-12, -1);
            return bar;
        }

        private Text Caption(string name, string value)
        {
            var label = Label(information, name, value, 10, Ink, Vector2.zero, new Vector2(60, 20), TextAnchor.MiddleLeft);
            var outline = label.gameObject.AddComponent<Outline>(); outline.effectColor = Color.white;
            outline.effectDistance = new Vector2(.6f, -.6f);
            return label;
        }

        private static RectTransform Plate(Transform parent, string name, Color fill, bool bordered = true)
        {
            var rect = Rect(name, parent);
            var graphic = rect.gameObject.AddComponent<LovePlusDatePreparationPlateGraphic>();
            graphic.Configure(fill, bordered); graphic.raycastTarget = false;
            return rect;
        }

        private void BuildAbilityRow(int axis, int available)
        {
            var row = Rect("Ability Axis " + axis, abilities);
            row.anchorMin = row.anchorMax = new Vector2(.5f, 1); row.pivot = new Vector2(.5f, 1);
            row.anchoredPosition = new Vector2(0, -axis * 48); row.sizeDelta = new Vector2(232, 44);
            abilityRows.Add(row);
            var graphic = row.gameObject.AddComponent<LovePlusDatePowerRowGraphic>();
            graphic.Configure(axis); graphic.raycastTarget = available > 0;
            if (available > 0)
            {
                var scrubber = row.gameObject.AddComponent<AbilityRowDragScrubber>();
                scrubber.Configure(this, row, axis, available);
            }
            var label = Label(row, "Ability Name", new[] { "运动", "知识", "感性", "魅力" }[axis], 9,
                new Color32(27, 27, 27, 255), Vector2.zero, new Vector2(58, 11));
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0, 1);
            label.rectTransform.anchoredPosition = new Vector2(40, -5);
            for (var index = 1; index <= 6; index++)
            {
                // Preserve the left-aligned input centers while shrinking
                //the visible artwork inside the unchanged input targets.
                var drawingSize = new Vector2(22, 20);
                // The dotted source's last row is transparent. Center its
                //visible ink (native bounds y=-11..12), not that empty row,
                //in the field between10 and41.5 below the row's top.
                var inkScale = Mathf.Min(drawingSize.x / 26, drawingSize.y / 24);
                var position = new Vector2(32 + (index - 1) * 30, -(10 + 41.5f) / 2 - .5f * inkScale);
                var background = Rect("Background Heart " + index, row).gameObject.AddComponent<LovePlusDatePowerHeartGraphic>();
                background.rectTransform.sizeDelta = drawingSize;
                AnchorTop(background.rectTransform);
                background.rectTransform.anchorMin = background.rectTransform.anchorMax = new Vector2(0, 1);
                background.rectTransform.anchoredPosition = position; background.raycastTarget = false;
                background.Configure(axis, false, true);
                if (index > available) continue;
                var root = Rect("Ability Heart " + axis + " " + index, row);
                root.anchorMin = root.anchorMax = new Vector2(0, 1);
                root.sizeDelta = new Vector2(30, 30); root.anchoredPosition = position;
                var heart = root.gameObject.AddComponent<LovePlusDatePowerHeartGraphic>();
                heart.SetDrawingSize(drawingSize);
                heart.Configure(axis, false); hearts[axis].Add(heart);
                var button = root.gameObject.AddComponent<Button>(); button.targetGraphic = heart;
                button.transition = Selectable.Transition.None;
                var heartScrubber = root.gameObject.AddComponent<AbilityHeartDragProxy>();
                heartScrubber.Configure(this, row, axis, available);
                var captured = index;
                button.onClick.AddListener(() =>
                {
                    if (heartScrubber.ConsumeDragged()) return;
                    SelectHeart(axis, captured);
                });
            }
        }

        private void SelectHeart(int axis, int oneBasedHeart)
        {
            if (!IsCurrent || HelpVisible || NoticeVisible) return;
            selected = LovePlusLoverDateAbilityInput.ClickHeart(selected, preparation.AbilitySelectionAvailableGrades, axis, oneBasedHeart);
            Refresh();
        }

        public void DragHeartGrade(int axis, int grade)
        {
            if (!IsCurrent || HelpVisible || NoticeVisible) return;
            var next = LovePlusLoverDateAbilityInput.SetGrade(selected, preparation.AbilitySelectionAvailableGrades, axis, grade);
            if (next[axis] == selected[axis]) return;
            selected = next;
            Refresh();
        }

        private static int ResolveDraggedGrade(RectTransform row, PointerEventData data, int available)
        {
            if (row == null || available <= 0) return 0;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(row, data.position, data.pressEventCamera, out var local))
                return 0;
            // Row pivot is (0.5, 1), width 232; convert local.x into left-origin x (0..232).
            // Hearts 1..6 are centered at x = 32 + (i - 1) * 30 with step 30 (left edge of heart 1 is 17).
            var fromLeft = local.x - row.rect.xMin;
            return fromLeft < 17f ? 0 : Mathf.Clamp(Mathf.FloorToInt((fromLeft - 17f) / 30f) + 1, 1, available);
        }

        private sealed class AbilityRowDragScrubber : MonoBehaviour, IPointerDownHandler, IDragHandler
        {
            private LovePlusDatePreparationView owner;
            private RectTransform row;
            private int axis, available;
            public void Configure(LovePlusDatePreparationView owner, RectTransform row, int axis, int available)
            { this.owner = owner; this.row = row; this.axis = axis; this.available = available; }
            public void OnPointerDown(PointerEventData data)
            {
                if (data.button != PointerEventData.InputButton.Left) return;
                owner?.DragHeartGrade(axis, ResolveDraggedGrade(row, data, available));
            }
            public void OnDrag(PointerEventData data)
            {
                if (data.button != PointerEventData.InputButton.Left) return;
                owner?.DragHeartGrade(axis, ResolveDraggedGrade(row, data, available));
            }
        }

        private sealed class AbilityHeartDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            private LovePlusDatePreparationView owner;
            private RectTransform row;
            private int axis, available;
            private bool dragged, forwardScroll;
            private ScrollRect parentScroll;
            public void Configure(LovePlusDatePreparationView owner, RectTransform row, int axis, int available)
            { this.owner = owner; this.row = row; this.axis = axis; this.available = available; }
            public bool ConsumeDragged()
            {
                var value = dragged;
                dragged = false;
                return value;
            }
            public void OnBeginDrag(PointerEventData data)
            {
                if (data.button != PointerEventData.InputButton.Left) return;
                parentScroll ??= GetComponentInParent<ScrollRect>();
                forwardScroll = parentScroll != null && Mathf.Abs(data.delta.y) > Mathf.Abs(data.delta.x);
                if (forwardScroll)
                {
                    dragged = true;
                    parentScroll.OnBeginDrag(data);
                    return;
                }
                dragged = true;
                owner?.DragHeartGrade(axis, ResolveDraggedGrade(row, data, available));
            }
            public void OnDrag(PointerEventData data)
            {
                if (!dragged) return;
                if (forwardScroll)
                {
                    parentScroll?.OnDrag(data);
                    return;
                }
                owner?.DragHeartGrade(axis, ResolveDraggedGrade(row, data, available));
            }
            public void OnEndDrag(PointerEventData data)
            {
                if (forwardScroll) parentScroll?.OnEndDrag(data);
                forwardScroll = false;
            }
        }

        private void Refresh()
        {
            Preview = preparation.CaptureAbilityPreview(selected);
            for (var axis = 0; axis < 4; axis++)
                for (var i = 0; i < hearts[axis].Count; i++) hearts[axis][i].Configure(axis, i < selected[axis]);
            location.text = Preview.Location?.MapTextTable is ushort table && Preview.Location.MapTextIndex is int index
                ? text.Resolve(table, index) : "—";
            for (var i = 0; i < planImages.Count; i++)
            {
                var slot = Preview.PlanSlots[i]; var image = planImages[i];
                image.gameObject.SetActive(!slot.IsEmpty);
                if (slot.IsEmpty) continue;
                image.texture = LovePlusDatePreparationAssets.PlanIcon(slot.IconIndex.Value);
                image.uvRect = LovePlusDatePreparationAssets.PlanIconUv(slot.IconIndex.Value);
            }
            var count = Preview.RecommendedGrade ?? 0;
            for (var i = 0; i < recommendationImages.Count; i++)
            {
                var image = recommendationImages[i];
                image.gameObject.SetActive(i < count && Preview.RecommendedAxis.HasValue);
                if (!image.gameObject.activeSelf) continue;
                image.texture = LovePlusDatePreparationAssets.RecommendationHeart(Preview.RecommendedAxis.Value);
                image.uvRect = LovePlusDatePreparationAssets.RecommendationHeartUv(Preview.RecommendedAxis.Value);
            }
            for (var i = 0; i < rewardTexts.Count; i++)
                rewardTexts[i].text = i < Preview.Rewards.Count ? text.Resolve(Preview.Rewards[i].TitleTable, Preview.Rewards[i].TitleIndex) : string.Empty;
            Layout();
        }

        private void Confirm()
        {
            if (!IsCurrent || HelpVisible || NoticeVisible || exitFeedbackActive) return;
            if (LovePlusLoverDateAbilityInput.RequiresSelectionNotice(selected, preparation.AbilitySelectionAvailableGrades))
            { ShowSelectionNotice(); return; }
            // Act04 exit feedback: highlight/press confirm button and start smooth exit fade
            // while immediately publishing selection so native 135/1 poll remains synchronous.
            exitFeedbackActive = true;
            exitFeedbackElapsed = 0f;
            if (accept != null)
            {
                accept.Selected = true;
                accept.transform.localScale = new Vector3(0.95f, 0.95f, 1f);
            }
            if (exitCanvasGroup == null) exitCanvasGroup = gameObject.GetComponent<CanvasGroup>();
            if (exitCanvasGroup == null) exitCanvasGroup = gameObject.AddComponent<CanvasGroup>();
            exitCanvasGroup.interactable = false;
            confirm((int[])selected.Clone());
        }

        private void ShowSelectionNotice()
        {
            noticeRoot = Rect("Ability Allocation Notice", transform).gameObject;
            Stretch((RectTransform)noticeRoot.transform);
            noticeRoot.AddComponent<Image>().color = new Color(0, 0, 0, .12f);
            var dialog = LovePlusInformationDialog.Create(noticeRoot.transform, font, "Allocation Information", Vector2.zero);
            dialog.ShowAcknowledgement(text.Resolve(LovePlusLoverDateAbilityInput.NoticeTable,
                LovePlusLoverDateAbilityInput.NoticeEntry), () => { if (IsCurrent) CloseNotice(); });
        }

        private void CloseNotice()
        {
            if (noticeRoot == null) return;
            noticeRoot.SetActive(false); Destroy(noticeRoot); noticeRoot = null;
        }

        private void ToggleHelp()
        {
            if (!IsCurrent || NoticeVisible) return;
            if (HelpVisible) { CloseHelp(); return; }
            helpRoot = Rect("Ability Help Overlay", transform).gameObject; Stretch((RectTransform)helpRoot.transform);
            var outside = Rect("Ability Help Outside", helpRoot.transform); Stretch(outside);
            var backdrop = outside.gameObject.AddComponent<Image>(); backdrop.color = Color.clear;
            var close = outside.gameObject.AddComponent<Button>(); close.targetGraphic = backdrop;
            close.transition = Selectable.Transition.None; close.onClick.AddListener(() => { if (IsCurrent) CloseHelp(); });
            var frame = LovePlusWindowFrame.Create(helpRoot.transform, "Ability Help Window",
                LovePlusWindowStyle.TelephoneGray, Vector2.zero, new Vector2(234, 266));
            helpWindow = frame.rectTransform;
            // The window intercepts clicks; only the backdrop and the details
            // button close it. Scroll/drag inside retains the native135 child.
            var hit = Rect("Ability Help Hit Area", helpWindow); Stretch(hit);
            hit.gameObject.AddComponent<Image>().color = Color.clear;
            var scroll = frame.CreateVerticalScroll(Preview.Details.Count * 82 + 12);
            // Keep the shared scrolling behaviour, with this page's requested
            //smaller side margins and full-width, one-piece cards.
            scroll.viewport.offsetMin = new Vector2(8, 9);
            // TelephoneGray's drawn frame is inset1.3 on the left and5 on
            //the right. Compensate its3.7 difference for equal visible gaps.
            scroll.viewport.offsetMax = new Vector2(-11.7f, -8);
            for (var i = 0; i < Preview.Details.Count; i++)
            {
                var entry = Preview.Details[i];
                var row = Rect("Ability Help Entry " + entry.EffectId, scroll.content);
                row.anchorMin = new Vector2(0, 1); row.anchorMax = Vector2.one; row.pivot = new Vector2(.5f, 1);
                row.anchoredPosition = new Vector2(0, -6 - i * 82); row.sizeDelta = new Vector2(-2, 75);
                var surface = row.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                surface.Configure(5); surface.color = new Color32(35, 38, 38, 235); surface.raycastTarget = false;
                var heading = Rect("Help Header", row);
                heading.anchorMin = new Vector2(0, 1); heading.anchorMax = Vector2.one; heading.pivot = new Vector2(.5f, 1);
                heading.anchoredPosition = new Vector2(0, -5); heading.sizeDelta = new Vector2(-12, 28);
                var icon = Rect("Help Icon", heading).gameObject.AddComponent<RawImage>();
                icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = new Vector2(0, .5f);
                icon.rectTransform.anchoredPosition = new Vector2(13, 0); icon.rectTransform.sizeDelta = new Vector2(26, 26);
                icon.texture = LovePlusDatePreparationAssets.PlanIcon(entry.IconIndex);
                icon.uvRect = LovePlusDatePreparationAssets.PlanIconUv(entry.IconIndex); icon.raycastTarget = false;
                var title = Label(heading, "Help Title", text.Resolve(entry.TitleTable, entry.TitleIndex), 11, Color.white,
                    Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
                Stretch(title.rectTransform); title.rectTransform.offsetMin = new Vector2(37, 0);
                title.rectTransform.offsetMax = new Vector2(-1, 0);
                var description = Rect("Help Body", row);
                description.anchorMin = new Vector2(0, 1); description.anchorMax = Vector2.one; description.pivot = new Vector2(.5f, 1);
                description.anchoredPosition = new Vector2(0, -34); description.sizeDelta = new Vector2(-18, 37);
                var label = Label(description, "Help Description", text.Resolve(entry.BodyTable, entry.BodyIndex), 11, Color.white,
                    Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
                Stretch(label.rectTransform);
            }
            details.Selected = true;
            // It normally scrolls with the allocation block. Lift the same
            //button above the modal backdrop while it acts as the close toggle.
            details.transform.SetParent(transform, true); details.transform.SetAsLastSibling();
            Layout();
        }

        private void CloseHelp()
        {
            if (helpRoot == null) return;
            helpRoot.SetActive(false); Destroy(helpRoot); helpRoot = null; helpWindow = null;
            details.Selected = false;
            details.transform.SetParent(information, false); LayoutDetails();
        }

        private void LateUpdate()
        {
            ExtendToScreenTop((RectTransform)transform);
            if (initialized && ((RectTransform)transform).rect.size != lastSize) Layout();
            if (exitFeedbackActive && exitCanvasGroup != null)
            {
                exitFeedbackElapsed += Time.unscaledDeltaTime;
                var t = Mathf.Clamp01(exitFeedbackElapsed / 0.16f);
                exitCanvasGroup.alpha = 1f - 0.35f * t;
                if (accept != null)
                {
                    var scale = Mathf.Lerp(0.95f, 1.02f, t);
                    accept.transform.localScale = new Vector3(scale, scale, 1f);
                }
            }
        }

        private static void ExtendToScreenTop(RectTransform root)
        {
            // The room controls retain Android safe-area insets. This full-page
            // instruction strip reaches the display top without the old room/HUD gap.
            var canvas = LovePlusSafeArea.ContentCanvasFor(root);
            if (canvas == null || !(root.parent is RectTransform parent)) return;
            var screen = (RectTransform)canvas.transform;
            var screenTop = parent.InverseTransformPoint(screen.TransformPoint(new Vector3(0, screen.rect.yMax)));
            var inset = Mathf.Max(0, screenTop.y - parent.rect.yMax);
            if (Mathf.Abs(root.offsetMax.y - inset) > .01f) root.offsetMax = new Vector2(0, inset);
        }

        private void OnRectTransformDimensionsChange()
        {
            if (initialized) Layout();
        }

        private void Layout()
        {
            ExtendToScreenTop((RectTransform)transform);
            var size = ((RectTransform)transform).rect.size;
            if (size.x <= 0 || size.y <= 0) return;
            lastSize = size;
            var width = Mathf.Min(350, size.x - 8);
            information.sizeDelta = new Vector2(width, InformationPanelHeight);
            var left = -width / 2 + 12;
            var innerWidth = width - 24;
            Top(locationCaption.rectTransform, left + 28, -20, 56, 20);
            var valueWidth = innerWidth - 61;
            Top(destination, left + 61 + valueWidth / 2, -20, valueWidth, 22);
            location.rectTransform.sizeDelta = new Vector2(valueWidth - 12, 20);
            // The plate's curved margin extends left; its text shares the
            //caption/grid baseline rather than adding another12px of inset.
            Top(planHeading, -3, -51, innerWidth + 6, 23);
            var slotSize = Mathf.Min(36, (innerWidth - 10) / 6);
            for (var i = 0; i < planSlots.Count; i++)
            {
                Top(planSlots[i], left + slotSize / 2 + i % 6 * (slotSize + 2), -85 - i / 6 * (slotSize + 3), slotSize, slotSize);
                planImages[i].rectTransform.sizeDelta = Vector2.one * (slotSize - 2);
            }
            Top(rewardHeading, -3, -157, innerWidth + 6, 23);
            Top(recommendationCaption.rectTransform, left + 39, -184, 78, 20);
            var rewardWidth = innerWidth - 86;
            for (var i = 0; i < rewardRows.Count; i++)
            {
                Top(rewardRows[i], left + 86 + rewardWidth / 2, -184 - i * 20, rewardWidth, 18);
                rewardTexts[i].rectTransform.sizeDelta = new Vector2(rewardWidth - 12, 16);
            }
            LayoutRecommendation();
            abilities.sizeDelta = new Vector2(width, 188);
            abilities.anchoredPosition = new Vector2(0, -InformationPanelHeight - AllocationGap);
            foreach (var row in abilityRows) row.sizeDelta = new Vector2(width, 44);
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, InformationPanelHeight + AllocationGap + 188);
            LayoutDetails();
            if (helpWindow != null) helpWindow.sizeDelta = new Vector2(Mathf.Min(234, size.x - 6), Mathf.Min(266, size.y - 90));
        }

        private void LayoutRecommendation()
        {
            var left = -information.rect.width / 2 + 12;
            // Fixed-size, left-aligned hearts. The original six-heart fallback
            //wraps rather than silently shrinking or dropping recommendations.
            for (var i = 0; i < recommendationImages.Count; i++)
                Top(recommendationImages[i].rectTransform, left + 9.5f + i % 3 * 23, -209 - i / 3 * 23, 19, 17.1f);
        }

        private void LayoutDetails()
        {
            if (details == null) return;
            var rect = (RectTransform)details.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1); rect.pivot = new Vector2(0, 1);
            var y = Preview?.RecommendedGrade > 3 ? -248f : -225f;
            // The allocation toggle must not cover a card once the modal is
            //open. Keep it immediately above that window, still on the left.
            if (HelpVisible) y = -((RectTransform)transform).rect.height / 2 + helpWindow.rect.height / 2 + 20;
            rect.anchoredPosition = new Vector2(-information.rect.width / 2 + 12, y);
        }

        private void OnDestroy() { disposed = true; }

        private Text Label(Transform parent, string name, string value, int size, Color tint,
            Vector2 position, Vector2 dimensions, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var rect = Rect(name, parent); rect.anchoredPosition = position; rect.sizeDelta = dimensions;
            var label = rect.gameObject.AddComponent<Text>(); LovePlusFonts.Bind(label, font);
            label.text = value; label.fontSize = size; label.color = tint; label.alignment = alignment;
            label.supportRichText = false; label.raycastTarget = false;
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 8; label.resizeTextMaxSize = size;
            return label;
        }

        private static RectTransform Box(Transform parent, string name, Vector2 position, Vector2 dimensions,
            float radius, Color fill, Color? border = null)
        {
            var rect = Rect(name, parent); rect.anchoredPosition = position; rect.sizeDelta = dimensions;
            var graphic = rect.gameObject.AddComponent<LovePlusRoundedRectGraphic>(); graphic.color = fill;
            if (border.HasValue) graphic.ConfigureBorder(radius, 1, border.Value, .3f); else graphic.Configure(radius);
            graphic.raycastTarget = false; return rect;
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f); return rect;
        }
        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void AnchorTop(RectTransform rect)
        {
            var position = rect.anchoredPosition;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.anchoredPosition = position;
        }

        private static void Top(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(width, height);
        }
    }
}
