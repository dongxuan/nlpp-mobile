using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private GameObject loverCalendarRoot;
        private LovePlusFirstTutorialDialog loverCalendarTutorial;
        private LovePlusLoverCalendarMonth loverCalendarMonth;
        private RectTransform loverCalendarContent;
        private RectTransform loverCalendarDiary;
        private ILookup<DateTime, string> loverCalendarPromises;
        private IReadOnlyList<LovePlusPhotoAlbumEntry> loverCalendarPhotos;
        private HashSet<DateTime> loverCalendarPhotoDates;
        private LovePlusPhotoViewer loverCalendarPhotoViewer;
        private const float LoverCalendarContentTop = 29;
        private const float LoverCalendarFooterHeight = 33;
        private const float LoverCalendarPaperBottomPadding = 8;
        private const float LoverCalendarActionRowHeight = 26;
        // Fixed scale height covering calendar + 4 diary cards + compact outside-slot row + action row,
        // keeping full-width framing on mobile while preventing scale jumps across date clicks.
        private const float LoverCalendarStableScaleHeight = LovePlusOriginalCalendarUi.Height + 172f + LoverCalendarActionRowHeight;

        private void ShowLoverCalendar()
        {
            if (IsSkipHome) return;
            var observed = storyModeSession.LoverCurrentDay?.Date;
            if (!observed.HasValue) return;
            if (persistentSession?.ScenarioState != null &&
                persistentSession.ScenarioState.ReadBitFlag(0x04000695) != 0)
            {
                // Native 0x004591a4 -> FUN_0025c33c clears calendar NEW bit 0x04000695 on entry.
                persistentSession.ScenarioState.WriteBitFlag(0x04000695, 0);
                MarkBrowsingViewFlagDirty("lover-calendar-viewed");
            }
            loverCalendarMonth = new LovePlusLoverCalendarMonth(observed.Value);
            RenderLoverCalendar();
            // CalendarRTM and InputScheduleRTM publish the same group 2.
            loverCalendarTutorial = LovePlusFirstTutorialDialog.ShowEventRecords(
                loverCalendarRoot.transform, uiFont, persistentSession, PlayUiSoundEffect);
        }

        private void HideLoverCalendar()
        {
            loverCalendarTutorial?.Dispose();
            loverCalendarTutorial = null;
            if (loverCalendarPhotoViewer != null)
            {
                loverCalendarPhotoViewer.Close();
                loverCalendarPhotoViewer = null;
            }
            if (loverCalendarRoot != null)
            {
                loverCalendarRoot.SetActive(false);
                LovePlusOriginalLayoutUi.DisposeObject(loverCalendarRoot);
                loverCalendarRoot = null;
                loverCalendarContent = null;
                loverCalendarDiary = null;
                loverCalendarPromises = null;
                loverCalendarPhotos = null;
                loverCalendarPhotoDates = null;
            }
        }

        private void RenderLoverCalendar()
        {
            SetPrimaryPanelsInactive();
            HideLoverCalendar();
            loverCalendarRoot = CreateLoverRoomPage("Lover Calendar", "日历");
            var lover = persistentSession.Progression.LoverMode;
            var anniversary = persistentSession.Progression.ProfileConfessionDate ?? lover.RelationshipStartedDate;
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile, anniversary, lover.GirlId);
            try { loverCalendarPhotos = PhotoAlbum.Read(); }
            catch (Exception error)
            {
                // The calendar remains navigable if the photo directory is unavailable.
                Debug.LogWarning("Calendar photograph index: " + error.Message);
                loverCalendarPhotos = Array.Empty<LovePlusPhotoAlbumEntry>();
            }
            loverCalendarPhotoDates = new HashSet<DateTime>();
            for (var i = 0; i < loverCalendarPhotos.Count; i++)
            {
                var record = loverCalendarPhotos[i]?.Record;
                if (record != null && DateTime.TryParse(record.taken_at, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var captured))
                    loverCalendarPhotoDates.Add(captured.Date);
            }
            bool HasPhotoOnDate(DateTime date) => loverCalendarPhotoDates != null && loverCalendarPhotoDates.Contains(date.Date);
            var presentation = new LovePlusLoverCalendarPresentation(calendar, anniversary, lover.GirlId,
                lover.Appointments, persistentSession.StoryMode.LoverDiary, HasPhotoOnDate);
            // Stretch the 256-unit original calendar flush edge-to-edge across the page;
            // short viewports or days with action buttons scroll cleanly inside the body area.
            var viewportRect = LovePlusOriginalLayoutUi.Rect("Calendar Viewport", loverCalendarRoot.transform,
                Vector2.zero, Vector2.zero);
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(0f, LoverCalendarFooterHeight);
            viewportRect.offsetMax = new Vector2(0f, -LoverCalendarContentTop);
            var viewportHit = viewportRect.gameObject.AddComponent<Image>();
            viewportHit.color = Color.clear;
            viewportRect.gameObject.AddComponent<RectMask2D>();
            var scrollContent = LovePlusOriginalLayoutUi.Rect("Calendar Scroll Content", viewportRect,
                Vector2.zero, Vector2.zero);
            scrollContent.anchorMin = scrollContent.anchorMax = scrollContent.pivot = new Vector2(.5f, 1f);
            var scroll = viewportRect.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = scrollContent;
            scroll.horizontal = false;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 18f;
            var paperRoot = LovePlusOriginalLayoutUi.Rect("Calendar white background", scrollContent,
                Vector2.zero, Vector2.zero);
            paperRoot.anchorMin = paperRoot.anchorMax = paperRoot.pivot = new Vector2(.5f, 1);
            var paper = paperRoot.gameObject.AddComponent<Image>();
            paper.color = Color.white; paper.raycastTarget = false;
            var content = LovePlusOriginalLayoutUi.Rect("Calendar and diary", scrollContent,
                Vector2.zero, new Vector2(256, LovePlusOriginalCalendarUi.Height + LovePlusLoverDiaryView.Height));
            content.anchorMin = content.anchorMax = new Vector2(.5f, 1);
            content.pivot = new Vector2(.5f, 1);
            loverCalendarContent = content;
            loverCalendarRoot.AddComponent<LoverCalendarViewport>().Initialize(content, paperRoot, scroll, scrollContent, viewportHit);
            var monthRoot = LovePlusOriginalLayoutUi.Rect("Original calendar", content,
                Vector2.zero, new Vector2(256, LovePlusOriginalCalendarUi.Height));
            monthRoot.anchorMin = monthRoot.anchorMax = monthRoot.pivot = new Vector2(.5f, 1);
            // The view's local origin is its top; its children use original
            // centered pane pivots with coordinates measured down from that top.
            var view = monthRoot.gameObject.AddComponent<LovePlusOriginalCalendarUi>();
            loverCalendarPromises = ReadCompanionPromises();
            if (loverCalendarPromises != null) view.HasPromise = loverCalendarPromises.Contains;
            view.Initialize(uiFont, loverCalendarMonth, storyModeSession.LoverCurrentDay.Date,
                presentation.Resolve, RefreshLoverCalendarDiary,
                HasPhotoOnDate,
                () => OpenLoverCalendarPhotos(loverCalendarMonth.SelectedDate),
                playSound: PlayUiSoundEffect, showTopPhotoButton: false);
            RefreshLoverCalendarDiary(loverCalendarMonth.SelectedDate);
            var back = LovePlusMyroomBackButton.Create(loverCalendarRoot.transform, uiFont, () =>
            {
                if (audioFrameDispatchPending) return;
                PlayUiSoundEffect(0x0100031bu);
                RunAfterAudioFrame(ReturnToLoverHome);
            });
            BindRoomSubmenuPressSound(back);
        }

        private void OpenLoverCalendarPhotos(DateTime date)
        {
            if (loverCalendarPhotos == null) return;
            var entries = LovePlusPhotoAlbum.OnDate(loverCalendarPhotos, date);
            if (entries.Count == 0) return;
            var hostParent = canvas != null ? canvas.transform : loverCalendarRoot.transform;
            loverCalendarPhotoViewer = LovePlusPhotoViewer.Open(hostParent, uiFont, entries,
                date.ToString("yyyy年M月d日"), PlayUiSoundEffect);
        }

        private void RefreshLoverCalendarDiary(DateTime date)
        {
            if (loverCalendarDiary != null)
            {
                loverCalendarDiary.gameObject.SetActive(false);
                LovePlusOriginalLayoutUi.DisposeObject(loverCalendarDiary.gameObject);
            }
            var content = loverCalendarContent != null
                ? loverCalendarContent
                : (RectTransform)loverCalendarRoot.transform.Find("Calendar and diary");
            var diarySnap = persistentSession.StoryMode.LoverDiary?.FindDay(date);
            var model = new LovePlusLoverDiaryPresentation(date, diarySnap,
                storyModeSession.LoverCurrentDay.Date, storyModeSession.LoverCurrentDay.Plan);
            var diaryHeight = LovePlusLoverDiaryView.HeightFor(model);
            var diaryBottom = LovePlusLoverDiaryView.ContentBottomFor(model);
            var hasDiaryLock = diarySnap != null;
            var hasPhotos = loverCalendarPhotoDates != null && loverCalendarPhotoDates.Contains(date.Date);
            var hasTravelReplay = HasTravelReplayOnDate(date);
            var hasActionRow = hasDiaryLock || hasPhotos || hasTravelReplay;
            var extraHeight = hasActionRow ? LoverCalendarActionRowHeight : 0f;
            var hasPromises = loverCalendarPromises?.Contains(date.Date) == true;
            var reminderSpace = hasPromises ? LovePlusPromiseMarkers.Height + 6f : 0f;
            var diaryTop = LovePlusOriginalCalendarUi.Height + reminderSpace;
            loverCalendarRoot.GetComponent<LoverCalendarViewport>().SetHeights(
                diaryTop + diaryHeight + extraHeight,
                diaryTop + diaryBottom + extraHeight);
            loverCalendarDiary = LovePlusOriginalLayoutUi.Rect("Diary", content,
                new Vector2(0, -diaryTop), new Vector2(256, diaryHeight + extraHeight));
            loverCalendarDiary.anchorMin = loverCalendarDiary.anchorMax = new Vector2(.5f, 1);
            loverCalendarDiary.pivot = new Vector2(.5f, 1);
            var diary = loverCalendarDiary;
            loverCalendarDiary.gameObject.AddComponent<LovePlusLoverDiaryView>().Initialize(uiFont, model, entry =>
            {
                if (loverCalendarDiary == diary && diary != null && diary.gameObject.activeInHierarchy &&
                    loverCalendarMonth.SelectedDate == date && entry.SummaryIndex.HasValue)
                {
                    PlayUiSoundEffect(0x0100031au);
                    OpenLoverDiaryRecord(date, entry.SummaryIndex.Value);
                }
            });
            if (hasPromises)
            {
                var banner = LovePlusPromiseMarkers.Banner(diary, loverCalendarRoot.transform, uiFont,
                    date, loverCalendarPromises[date.Date], today: false);
                banner.anchorMin = banner.anchorMax = new Vector2(.5f, 1);
                banner.anchoredPosition = new Vector2(0, reminderSpace * .5f);
            }
            var actionButtonY = -diaryBottom - 16f;
            const float compactWidth = 52f;
            const float compactHeight = 20f;
            const float compactGap = 6f;
            const float rightEdge = 124f;
            var rightSlotCount = 0;
            if (hasDiaryLock)
            {
                var isLocked = persistentSession.StoryMode.LoverDiary.IsDayLocked(date);
                var lockX = rightEdge - compactWidth * 0.5f - rightSlotCount * (compactWidth + compactGap);
                rightSlotCount++;
                var lockBtn = CreateCalendarActionButton(diary, "Diary Lock Toggle",
                    isLocked ? "已锁定" : "锁定", isLocked,
                    new Vector2(lockX, actionButtonY), new Vector2(compactWidth, compactHeight), () =>
                    {
                        if (loverCalendarDiary == diary && diary.gameObject.activeInHierarchy && loverCalendarMonth.SelectedDate == date)
                        {
                            PlayUiSoundEffect(0x0100031au);
                            persistentSession.StoryMode.LoverDiary.ToggleDayLock(date);
                            TryPersistBrowsingMutation("lover-diary-lock-toggled");
                            RefreshLoverCalendarDiary(date);
                        }
                    });
                BindRoomSubmenuPressSound(lockBtn);
            }
            if (hasPhotos)
            {
                var photoX = rightEdge - compactWidth * 0.5f - rightSlotCount * (compactWidth + compactGap);
                rightSlotCount++;
                var photoBtn = CreateCalendarActionButton(diary, "Photographs",
                    "照片", false,
                    new Vector2(photoX, actionButtonY), new Vector2(compactWidth, compactHeight), () =>
                    {
                        if (loverCalendarDiary == diary && diary.gameObject.activeInHierarchy && loverCalendarMonth.SelectedDate == date)
                        {
                            PlayUiSoundEffect(0x0100032du);
                            OpenLoverCalendarPhotos(date);
                        }
                    });
                BindRoomSubmenuPressSound(photoBtn);
            }
            if (hasTravelReplay)
            {
                var travelBtn = CreateCalendarActionButton(diary, "Travel Replay Button",
                    "旅行回放", false,
                    new Vector2(-124f + 34f, actionButtonY), new Vector2(68f, compactHeight), () =>
                    {
                        if (loverCalendarDiary == diary && diary.gameObject.activeInHierarchy && loverCalendarMonth.SelectedDate == date)
                        {
                            PlayUiSoundEffect(0x0100031au);
                            ShowTravelReplayList(date);
                        }
                    });
                BindRoomSubmenuPressSound(travelBtn);
            }
        }

        private Button CreateCalendarActionButton(Transform parent, string name, string label, bool highlighted,
            Vector2 position, Vector2 size, Action onClick)
        {
            var root = LovePlusOriginalLayoutUi.Rect(name, parent, position, size);
            root.anchorMin = root.anchorMax = new Vector2(.5f, 1f);
            var surface = root.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            surface.ConfigureBorder(5f, 1.5f,
                highlighted ? new Color(0.29f, 0.71f, 0.66f, 1f) : new Color(0.73f, 0.76f, 0.78f, 1f));
            surface.color = highlighted ? new Color(0.93f, 0.99f, 0.98f, 1f) : Color.white;
            var text = LovePlusOriginalLayoutUi.Rect("Label", root, Vector2.zero, size - new Vector2(6f, 2f))
                .gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, uiFont);
            text.text = label;
            text.fontSize = 10;
            text.color = highlighted ? new Color(0.16f, 0.50f, 0.47f, 1f) : Ink;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            var button = root.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = Color.white,
                pressedColor = new Color(0.86f, 0.94f, 0.94f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.82f, 0.82f, 0.82f, 0.7f),
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
            button.onClick.AddListener(() =>
            {
                if (button != null && button.IsActive() && button.IsInteractable()) onClick?.Invoke();
            });
            return button;
        }

        private void OpenLoverDiaryRecord(DateTime date, ushort summaryId)
        {
            var snapshot = SelectLoverDiaryArchiveDay(date);
            var day = LovePlusLoverDiaryDay.Restore(snapshot);
            if (day == null || !day.TryGetArchiveOwners(out var summaries, out _, out var indices) ||
                Array.IndexOf(indices, summaryId) < 0)
            {
                ShowLoverDiaryNotice("这项旧记录缺少回放资料。");
                return;
            }
            var record = summaries.Get(summaryId);
            if (IsPendingLoverDate(record)) StartDeferredLoverDate(date, summaryId);
            else if (LovePlusLoverDeferredEventSession.CanExecute(record)) StartLoverDeferred(date, summaryId, snapshot);
            else if (CanReplayLoverArchive(record)) StartLoverArchiveReplay(date, summaryId);
            else ShowLoverDiaryNotice("这项日记尚无完整的回放片段。");
        }

        private void ShowLoverDiaryNotice(string text)
        {
            if (loverCalendarRoot == null) return;
            var notice = loverCalendarRoot.GetComponent<LovePlusMyroomSaveDialog>();
            if (notice == null)
            {
                notice = loverCalendarRoot.AddComponent<LovePlusMyroomSaveDialog>();
                notice.Initialize(loverCalendarRoot.transform, uiFont, () => false, null, null);
            }
            notice.ShowMessage(text);
        }

        // Existing archive/deferred replay callers return to the selected day
        // in the combined calendar instead of reopening the old diary page.
        private void ShowLoverDiary(DateTime date)
        {
            HideScenarioDialogue();
            loverCalendarMonth = new LovePlusLoverCalendarMonth(date);
            RenderLoverCalendar();
        }

        private sealed class LoverCalendarViewport : MonoBehaviour
        {
            private const float CalendarHeaderTransparentHeight = 68f;
            private RectTransform content;
            private RectTransform paper;
            private ScrollRect scrollRect;
            private RectTransform scrollContent;
            private Graphic scrollRaycast;
            private float visibleHeight;

            public void Initialize(RectTransform contentRoot, RectTransform paperRoot,
                ScrollRect scroll = null, RectTransform scrollBody = null, Graphic raycastGraphic = null)
            {
                content = contentRoot;
                paper = paperRoot;
                scrollRect = scroll;
                scrollContent = scrollBody;
                scrollRaycast = raycastGraphic;
            }

            public void SetHeights(float height, float visible)
            {
                visibleHeight = visible;
                content.sizeDelta = new Vector2(256, height);
                OnRectTransformDimensionsChange();
            }

            private void OnRectTransformDimensionsChange()
            {
                if (content == null || visibleHeight <= 0) return;
                var page = ((RectTransform)transform).rect;
                if (page.width <= 0f) return;
                var availableHeight = Mathf.Max(0, page.height - LoverCalendarContentTop - LoverCalendarFooterHeight);
                var scale = Mathf.Max(.1f, page.width / 256f);
                content.localScale = Vector3.one * scale;
                var totalHeight = visibleHeight * scale + LoverCalendarPaperBottomPadding;
                if (paper != null)
                {
                    var paperTop = CalendarHeaderTransparentHeight * scale;
                    paper.anchoredPosition = new Vector2(0f, -paperTop);
                    paper.sizeDelta = new Vector2(page.width, Mathf.Max(0f, totalHeight - paperTop));
                }
                if (scrollContent != null)
                {
                    scrollContent.sizeDelta = new Vector2(page.width, totalHeight);
                }
                if (scrollRect != null)
                {
                    var canScroll = totalHeight > availableHeight + 0.5f;
                    scrollRect.vertical = canScroll;
                    if (scrollRaycast != null) scrollRaycast.raycastTarget = canScroll;
                    if (!canScroll && scrollContent != null)
                        scrollContent.anchoredPosition = Vector2.zero;
                }
            }
        }
    }
}
