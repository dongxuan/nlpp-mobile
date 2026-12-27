using System;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private const float LoverScheduleAbilityTop = LovePlusMyroomHeaderLayout.Height + 16f;
        private const float LoverScheduleSectionGap = 6f;
        private const float LoverSchedulePreviewHeight = 34f;

        private readonly LovePlusStoryScheduleIconPlayer[,] loverPlanIcons = new LovePlusStoryScheduleIconPlayer[4, 5];
        private readonly LovePlusScheduleCarousel[] loverPlanCarousels = new LovePlusScheduleCarousel[4];
        private readonly LoverScheduleCostBadge[] loverPlanCostBadges = new LoverScheduleCostBadge[4];
        private ScheduleAbilityPanel loverPlanAbilities;
        private LovePlusMyroomListStyle.ActionPoints loverPlanActionPoints;
        private Button loverPlanConfirm;

        private void RenderLoverOriginalSchedule(int changedSlot = -1)
        {
            var opening = loverScheduleRoot == null || loverScheduleRoot.name != "Lover Schedule";
            if (opening)
            {
                if (loverScheduleRoot != null) { loverScheduleRoot.SetActive(false); Destroy(loverScheduleRoot); }
                loverScheduleRoot = CreateLoverRoomPage("Lover Schedule", "日程");
                var page = loverScheduleRoot.transform;
                loverPlanAbilities = new ScheduleAbilityPanel(this, page, LoverScheduleAbilityTop, loverRoomBackdrop);

                var rows = new RectTransform[LovePlusCalendarState.OriginalDayPartCount];
                for (var slot = 0; slot < rows.Length; slot++)
                {
                    var index = slot;
                    var row = CreateRectObject("Lover Plan Action " + slot, page);
                    rows[slot] = (RectTransform)row.transform;
                    SetRect(rows[slot], Vector2.zero, new Vector2(ScheduleRowWidth, ScheduleRowHeight));
                    CreateScheduleTimePlate(row.transform, slot);
                    var carousel = row.AddComponent<LovePlusScheduleCarousel>();
                    loverPlanCarousels[slot] = carousel;
                    var positions = new[] { -46f, -29f, 0f, 29f, 46f };
                    var sizes = new[] { 28f, 36f, 52f, 36f, 28f };
                    // Draw the center last so its neighbours cannot cover it.
                    foreach (var visual in new[] { 0, 4, 1, 3, 2 })
                    {
                        var icon = CreateStorySlotIcon("Candidate " + visual, row.transform,
                            new Vector2(positions[visual], 0), sizes[visual], visual == 2 ? Color.white :
                            new Color(.65f, .70f, .70f), visual == 0 || visual == 4);
                        loverPlanIcons[slot, visual] = icon;
                        carousel.Register(visual, (RectTransform)icon.transform, icon.GetComponent<CanvasGroup>());
                    }
                    var editable = !loverPlanningSession.IsSlotLocked(slot);
                    if (editable && loverPlanningSession.Candidates[slot].Count > 1)
                    {
                        CreateStorySlotArrow(row.transform, true, new Vector2(-88, 0),
                            () => ChangeLoverScheduleCandidate(index, -1));
                        CreateStorySlotArrow(row.transform, false, new Vector2(88, 0),
                            () => ChangeLoverScheduleCandidate(index, 1));
                    }
                    var select = AddTransparentButton("Select destination", row.transform, Vector2.zero, new Vector2(80, ScheduleRowHeight));
                    select.interactable = editable;
                    select.onClick.AddListener(() => RenderLoverOutingMap(index));
                    var badge = CreateRectObject("Cost Badge", row.transform);
                    SetRect((RectTransform)badge.transform, new Vector2(68f, 22f), new Vector2(24f, 24f));
                    var badgeColor = new Color32(63, 141, 208, 255);
                    AddSolidImage("Rim", badge.transform, badgeColor, Vector2.zero, new Vector2(24f, 24f))
                        .sprite = WhiteCircleSprite();
                    AddSolidImage("Face", badge.transform, Color.white, Vector2.zero, new Vector2(21.5f, 21.5f))
                        .sprite = WhiteCircleSprite();
                    var costBadge = AddText("Action cost", badge.transform, "", 10, badgeColor,
                        Vector2.zero, new Vector2(23f, 18f), TextAnchor.MiddleCenter);
                    costBadge.fontStyle = FontStyle.Bold;
                    costBadge.raycastTarget = false;
                    loverPlanCostBadges[slot] = badge.AddComponent<LoverScheduleCostBadge>();
                    loverPlanCostBadges[slot].Initialize(costBadge, !editable);
                }
                var previewRoot = (RectTransform)CreateRectObject("Active preview", page).transform;
                SetRect(previewRoot, Vector2.zero, new Vector2(ScheduleRowWidth, LoverSchedulePreviewHeight));
                loverPlanActionPoints = new LovePlusMyroomListStyle.ActionPoints(previewRoot, uiFont, new Vector2(0, 5f), fontSize: 12);
                loverScheduleStatus = LovePlusMyroomListStyle.Label(previewRoot, uiFont, "Plan Status", "",
                    new Vector2(0, -10f), new Vector2(ScheduleRowWidth, 16f), 10, Ink);
                var day = storyModeSession.LoverCurrentDay.Date;
                var reminder = LovePlusPromiseMarkers.Banner(page, page, uiFont, day,
                    ReadCompanionPromises()?[day], today: true);
                loverScheduleRoot.AddComponent<LoverScheduleLayout>().Initialize(rows, previewRoot, reminder);
                CreateScheduleFooterButton(page, "Cancel", false, () =>
                {
                    PlayUiSoundEffect(0x0100031bu);
                    StopLoverScheduleUi();
                    ReturnToLoverHome();
                });
                loverPlanConfirm = CreateScheduleFooterButton(page, "Confirm", true, () =>
                {
                    PlayUiSoundEffect(0x0100031au);
                    ConfirmLoverSchedule();
                });
            }
            loverScheduleRoot.SetActive(true);
            for (var slot = 0; slot < 4; slot++)
            {
                RefreshLoverScheduleRow(slot);
                if (slot == changedSlot)
                {
                    var action = loverPlanningSession.Selection(slot);
                    var cost = action.Category == 2 ? LovePlusLoverOutingMap.Cost(action) ?? 0
                        : LovePlusLoverSchedulePlanState.OrdinaryCost(action.Category);
                    loverPlanCostBadges[slot].Show(cost);
                }
            }
            var abilities = new LovePlusPlayerAbilityState(loverPlanningSession.State);
            loverPlanAbilities.Show(abilities.Snapshot(), loverPlanningSession.PreviewAbilityDeltas());
            var valid = loverPlanningSession.TryPreview(
                Enumerable.Range(0, 4).Select(i => LovePlusLoverOutingMap.Cost(loverPlanningSession.Selection(i))).ToArray(),
                Enumerable.Range(0, 4).Select(i => LovePlusLoverOutingMap.Cost(storyModeSession.LoverCurrentDay.Plan.Record(i).Action)).ToArray(),
                out var preview, out var remaining);
            var active = persistentSession.Progression.PlayerActive;
            var insufficient = preview.Status == LovePlusLoverSchedulePlanApplyStatus.InsufficientActive;
            loverPlanActionPoints.Show(valid || insufficient ? (int?)remaining : null, active.Effective, active.Maximum);
            var needsDestination = loverPlanningSession.NeedsOutingDestination;
            SetLoverScheduleStatus(needsDestination ? ResolveLoverScheduleMessage(0x11f) :
                valid ? "" : insufficient ? ResolveLoverScheduleMessage(0x121) : "日程无法确认，请重新选择。");
            loverPlanConfirm.interactable = valid && !needsDestination;
            loverScheduleRoot.transform.SetAsLastSibling();
        }

        private void SetLoverScheduleStatus(string message)
        {
            loverScheduleStatus.text = message;
            loverScheduleStatus.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }

        private static string ResolveLoverScheduleMessage(int index) =>
            LovePlusFriendMailTextCatalog.LoadFromResources().Resolve(0x1901, index);

        private void RefreshLoverScheduleRow(int slot)
        {
            var rows = loverPlanningSession.Candidates[slot];
            var action = loverPlanningSession.Selection(slot);
            var current = Enumerable.Range(0, rows.Count).First(i => rows[i].Category == action.Category);
            var indices = LovePlusScheduleCarousel.ResolveCandidateIndices(rows.Count, current);
            loverPlanCarousels[slot].SetVisibleSlots(indices);
            var confirmedOuting = LovePlusLoverOutingMap.Find(action) != null;
            for (var visual = 0; visual < 5; visual++)
                if (indices[visual] >= 0) loverPlanIcons[slot, visual].Show(new LovePlusScheduleCandidate(
                    LovePlusScheduleCandidateSource.Normal, new LovePlusScheduleAction(rows[indices[visual]].Category)),
                    visual == 2, confirmedOuting && visual == 2);
        }

        private void ChangeLoverScheduleCandidate(int slot, int direction)
        {
            if (loverPlanningSession.IsSlotLocked(slot)) return;
            var rows = loverPlanningSession.Candidates[slot];
            if (rows.Count <= 1) return;
            var current = Enumerable.Range(0, rows.Count).First(i => rows[i].Category == loverPlanningSession.Selection(slot).Category);
            var next = (current + direction + rows.Count) % rows.Count;
            loverPlanningSession.CycleTo(slot, next);
            PlayUiSoundEffect(0x01000328u);
            RenderLoverOriginalSchedule(slot);
            loverPlanCarousels[slot].Play(direction, next != current ? PlayScheduleFlip : (Action)null);
        }

        private sealed class LoverScheduleCostBadge : MonoBehaviour
        {
            private const float VisibleSeconds = 3f;
            private Text label;
            private float hideAt;

            public void Initialize(Text text, bool locked)
            {
                label = text;
                if (locked)
                {
                    label.fontSize = 8;
                    label.text = "已定";
                    enabled = false;
                }
                gameObject.SetActive(locked);
            }

            public void Show(int? cost)
            {
                if (!cost.HasValue)
                {
                    gameObject.SetActive(false);
                    return;
                }
                label.text = $"{-cost.Value:+0;-0;0}";
                hideAt = Time.unscaledTime + VisibleSeconds;
                gameObject.SetActive(true);
            }

            private void Update()
            {
                if (Time.unscaledTime >= hideAt)
                    gameObject.SetActive(false);
            }
        }

        private sealed class LoverScheduleLayout : MonoBehaviour
        {
            private RectTransform[] rows;
            private RectTransform preview, reminder;

            public void Initialize(RectTransform[] scheduleRows, RectTransform activePreview, RectTransform promise = null)
            {
                reminder = promise;
                rows = scheduleRows;
                preview = activePreview;
                OnRectTransformDimensionsChange();
            }

            private void OnRectTransformDimensionsChange()
            {
                if (rows == null) return;

                // Keep the rows and readout just above the footer. Short
                // screens shrink the stack to clear the fixed ability panel.
                var height = ((RectTransform)transform).rect.height;
                const float topInset = LoverScheduleAbilityTop + ScheduleAbilityPanel.Height + LoverScheduleSectionGap;
                const float bottomInset = ScheduleFooterHeight + LoverScheduleSectionGap;
                const float rowStep = ScheduleRowHeight + ScheduleRowGap;
                var bodyHeight = (rows.Length - 1) * rowStep + ScheduleRowHeight +
                    LoverScheduleSectionGap + LoverSchedulePreviewHeight;
                var extra = reminder == null ? 0f : LovePlusPromiseMarkers.Height + LoverScheduleSectionGap;
                var scale = Mathf.Clamp01((height - topInset - bottomInset) / (bodyHeight + extra));
                var center = -height * 0.5f + bottomInset + bodyHeight * scale * 0.5f;
                for (var slot = 0; slot < rows.Length; slot++)
                {
                    Position(rows[slot], bodyHeight * 0.5f - ScheduleRowHeight * 0.5f - slot * rowStep);
                }
                Position(preview, (LoverSchedulePreviewHeight - bodyHeight) * 0.5f);
                if (reminder != null)
                    Position(reminder, (bodyHeight + LovePlusPromiseMarkers.Height) * .5f + LoverScheduleSectionGap);

                void Position(RectTransform part, float offset)
                {
                    part.localScale = Vector3.one * scale;
                    part.anchoredPosition = new Vector2(0f, center + offset * scale);
                }
            }
        }
    }
}
