using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static LovePlus.Demo.LovePlusGalleryMenuStyle;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusEventGalleryUi
    {
        private Font sharedFont;
        private readonly List<LovePlusOptionMenuItem> sharedListRows = new();
        public Texture[] HeroineIcons { get; set; }
        private const float HeroineItemHeight = 52;
        private const float HeroineRowPitch = 54;
        private const int HeroineFontSize = 14;
        private const float EntryItemHeight = 44 * .8f;
        private float EntryRowPitch => UsesTitleHost ? EntryItemHeight + 2 : ListRowHeight;

        private Button GalleryPageArrow(Transform parent, bool next, Action action)
        {
            if (!UsesTitleHost) return PageArrow(parent, next, action);
            return LovePlusUiNavigationArrow.Create(parent, next ? "Gallery Next Page" : "Gallery Previous Page",
                new Vector2(next ? 102 : -102, 8), next, action);
        }

        private Button GalleryFooter(Transform parent, bool isConfirm, Action action)
        {
            if (!UsesTitleHost) return style.Footer(parent, isConfirm, action);
            var corner = new Vector2(isConfirm ? 1 : 0, 0);
            var holder = Rect(isConfirm ? "Gallery OK" : "Gallery Back", parent, Vector2.zero, new Vector2(80, 29));
            holder.anchorMin = holder.anchorMax = holder.pivot = corner;
            var canvas = parent.GetComponentInParent<Canvas>();
            if (canvas != null && canvas.renderMode != RenderMode.WorldSpace)
                holder.anchoredPosition = new Vector2(isConfirm ? LovePlusSafeArea.ContentSafeArea.xMax - Screen.width : LovePlusSafeArea.ContentSafeArea.xMin,
                    0f) / Mathf.Max(.001f, canvas.scaleFactor);
            var button = LovePlusTexturedButton.CreateArced(holder, sharedFont, "Button", isConfirm ? "确定" : "返回",
                Vector2.zero, !isConfirm, action);
            var rect = (RectTransform)button.transform;
            holder.sizeDelta = rect.sizeDelta;
            rect.anchorMin = rect.anchorMax = rect.pivot = corner;
            rect.anchoredPosition = Vector2.zero;
            return button;
        }

        private Button GalleryGirlButton(int girl, Action action)
        {
            var y = (1 - girl) * HeroineRowPitch;
            if (!UsesTitleHost) return style.GirlButton(pageRoot, girl, y - 8, action);
            var texture = HeroineIcons != null && girl < HeroineIcons.Length ? HeroineIcons[girl] : null;
            texture ??= LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot +
                "Gallery_icon_" + new[] { "m", "r", "n" }[girl]);
            return LovePlusIconMenuItem.CreateTelephone(pageRoot, sharedFont, "Gallery Girl " + girl,
                new[] { "高岭 爱花", "小早川 凛子", "姊崎 宁宁" }[girl], texture,
                new Vector2(0, y), action,
                width: 218, height: HeroineItemHeight, fontSize: HeroineFontSize);
        }

        private float BuildSharedEntryList(int count, Func<int, string> titleFor, Func<int, bool> isNew,
            Action<int> select, Action accept, int selected, float position, float topInset = 50,
            Action<RectTransform, int> adornRow = null, bool compactTripTitle = false)
        {
            entryListPanel = Rect("Gallery List Motion", pageRoot, Vector2.zero, Vector2.zero);
            entryListInput = pageRoot.gameObject.AddComponent<CanvasGroup>();
            const float bottomInset = 46, padding = 8;
            var height = ((RectTransform)transform).rect.height;
            var visibleRows = Mathf.Max(1, Mathf.FloorToInt((height - topInset - bottomInset - padding * 2) / EntryRowPitch));
            if (compactTripTitle) visibleRows = Mathf.Min(visibleRows, LovePlus.Scenario.LovePlusTravelGallery.SlotsPerGirl);
            var viewportHeight = visibleRows * EntryRowPitch;
            var panelHeight = viewportHeight + padding * 2;
            if (compactTripTitle)
                topInset = Mathf.Clamp(height * .46f - panelHeight / 2, topInset,
                    Mathf.Max(topInset, height - bottomInset - panelHeight));
            var center = new Vector2(0, height / 2 - topInset - panelHeight / 2);
            LovePlusWindowFrame.Create(entryListPanel, "Gallery TelephonePlus", LovePlusWindowStyle.TelephonePlus,
                center, new Vector2(224, panelHeight));
            var viewport = Rect("Gallery List Viewport", entryListPanel, center, new Vector2(206, viewportHeight));
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var content = Rect("Gallery List Content", viewport, Vector2.zero, new Vector2(206, Math.Max(visibleRows, count) * EntryRowPitch));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
            scroll.content = content;
            if (count > visibleRows)
            {
                var track = Rect("Gallery Scrollbar", entryListPanel, center + new Vector2(107, 0), new Vector2(3, viewportHeight));
                var background = track.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                background.Configure(1.5f); background.color = new Color32(222, 230, 231, 255);
                var sliding = Rect("Sliding Area", track, Vector2.zero, Vector2.zero);
                sliding.anchorMin = Vector2.zero; sliding.anchorMax = Vector2.one;
                sliding.offsetMin = sliding.offsetMax = Vector2.zero;
                var handle = Rect("Handle", sliding, Vector2.zero, Vector2.zero);
                var graphic = handle.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                graphic.Configure(1.5f); graphic.color = new Color32(143, 180, 186, 255);
                var scrollbar = track.gameObject.AddComponent<Scrollbar>();
                scrollbar.handleRect = handle; scrollbar.targetGraphic = graphic;
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scroll.verticalScrollbar = scrollbar;
            }
            newMarkers.Clear(); sharedListRows.Clear();
            if (count > 0)
            {
                newMarkerAnimation = viewport.gameObject.AddComponent<LovePlusGalleryNewAnimation>();
                newMarkerAnimation.Initialize();
            }
            for (var i = 0; i < count; i++)
            {
                var index = i;
                var fullTitle = titleFor(i);
                var option = LovePlusOptionMenuItem.Create(content, sharedFont, "Gallery Entry " + i, fullTitle,
                    new Vector2(0, -EntryRowPitch / 2f - i * EntryRowPitch), GuardPage(() => select(index)),
                    width: 200, height: EntryItemHeight);
                var rect = (RectTransform)option.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
                // Move only the left edge eight units inward, preserving the
                // right edge and NEW marker space.
                var clipWidth = compactTripTitle ? 162 : 144;
                var clip = Rect("Title Clip", option.Label.transform.parent,
                    new Vector2(-83 + clipWidth / 2f, 2.4f), new Vector2(clipWidth, 24));
                clip.gameObject.AddComponent<RectMask2D>();
                var title = option.Label;
                title.fontSize = compactTripTitle ? 11 : 12;
                title.name = "Event Title";
                title.rectTransform.SetParent(clip, false);
                title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(.5f, .5f);
                title.rectTransform.anchoredPosition = Vector2.zero; title.rectTransform.sizeDelta = clip.sizeDelta;
                title.horizontalOverflow = HorizontalWrapMode.Overflow; title.alignByGeometry = true;
                var glyphs = 0; var prefixEnd = 0;
                for (var character = 0; character < fullTitle.Length; character++)
                {
                    if (char.IsSurrogatePair(fullTitle, character)) character++;
                    if (++glyphs == 13) prefixEnd = character + 1;
                }
                var preview = !compactTripTitle && glyphs > 14 ? fullTitle.Substring(0, prefixEnd) + "…" : fullTitle;
                title.text = preview;
                listTitles.Add((title, fullTitle, preview, glyphs));
                if (compactTripTitle || preview != fullTitle) ShowListTitlePreview(i);
                var marker = Texture(rect, "New", "common_icon_new_RGBA4", new Vector2(81, -6), new Vector2(34, 16));
                marker.material = newMarkerAnimation.Material; marker.gameObject.SetActive(isNew(i));
                newMarkers.Add(marker.gameObject); sharedListRows.Add(option);
                adornRow?.Invoke(rect, i);
            }
            SetListCursor(selected);
            confirm = GalleryFooter(pageRoot, true, GuardPage(accept));
            confirm.transform.parent.gameObject.SetActive(selected >= 0);
            status = style.Label(pageRoot, "Gallery Status", "", new Vector2(0, 26), new Vector2(155, 26), 10);
            status.rectTransform.anchorMin = status.rectTransform.anchorMax = new Vector2(.5f, 0);
            Canvas.ForceUpdateCanvases(); scroll.verticalNormalizedPosition = position;
            SelectListTitle(selected);
            return topInset;
        }
    }

    /// <summary>Standalone host for the Gallery/Travel-Memories shared entry list
    /// (TelephonePlus frame, OptionMenuItem rows, title marquee, scrollbar and arced Confirm button)
    /// so Calendar travel replay shares the exact same visual layout as Gallery Travel Memories.</summary>
    public sealed class LovePlusStandaloneGalleryEntryList : MonoBehaviour
    {
        private const uint ListSelectSound = 0x01000319u;
        private const uint ListConfirmSound = 0x0100031au;
        private const int NativeTitleWindow = 176;
        private const int NativeTitleGlyphWidth = 13;
        private const float EntryItemHeight = 44f * .8f;
        private const float EntryRowPitch = EntryItemHeight + 2f;

        private readonly List<LovePlusOptionMenuItem> rows = new List<LovePlusOptionMenuItem>();
        private readonly List<(Text Label, string Full, string Preview, int GlyphCount)> titles =
            new List<(Text, string, string, int)>();
        private ScrollRect scroll;
        private GameObject confirmHolder;
        private Action<uint> playSound;
        private Action<int, float> confirmSelection;
        private Func<bool> ownerAlive;
        private int selectedIndex = -1;
        private int marqueeIndex = -1;
        private int marqueeFirstRow;
        private int marqueeLimit;
        private int marqueeOffset;
        private float marqueeFrameRemainder;

        public static LovePlusStandaloneGalleryEntryList Create(RectTransform pageRoot, Font font, int count,
            Func<int, string> titleFor, Func<int, string> rightTextFor, Action<int, float> onConfirm,
            Func<bool> isCurrent, Action<uint> playUiSound = null, string subtitle = null,
            int initialSelected = -1, float initialScroll = 1f)
        {
            var host = pageRoot.gameObject.AddComponent<LovePlusStandaloneGalleryEntryList>();
            host.Build(pageRoot, font, count, titleFor, rightTextFor, onConfirm, isCurrent, playUiSound,
                subtitle, initialSelected, initialScroll);
            return host;
        }

        public void SelectRow(int index) => OnRowClicked(index, allowDoubleClickConfirm: false);

        private void Build(RectTransform pageRoot, Font font, int count, Func<int, string> titleFor,
            Func<int, string> rightTextFor, Action<int, float> onConfirm, Func<bool> isCurrent,
            Action<uint> playUiSound, string subtitle, int initialSelected, float initialScroll)
        {
            confirmSelection = onConfirm;
            ownerAlive = isCurrent ?? (() => true);
            playSound = playUiSound;

            Canvas.ForceUpdateCanvases();
            var height = pageRoot.rect.height > 0f ? pageRoot.rect.height : 504f;
            var hasSubtitle = !string.IsNullOrWhiteSpace(subtitle);
            const float headerTopInset = 47f;
            const float subtitleHeight = 24f;
            const float subtitleGap = 5f;
            var listTopInset = hasSubtitle ? headerTopInset + subtitleHeight + subtitleGap : 50f;
            const float bottomInset = 46f;
            const float padding = 8f;

            if (hasSubtitle)
            {
                var subCenter = new Vector2(0f, height * .5f - headerTopInset - subtitleHeight * .5f);
                var subFrame = LovePlusWindowFrame.Create(pageRoot, "Travel Date Header",
                    LovePlusWindowStyle.TelephonePlus, subCenter, new Vector2(224f, subtitleHeight));
                var subText = Rect("Date Label", subFrame.transform, Vector2.zero, new Vector2(204f, subtitleHeight))
                    .gameObject.AddComponent<Text>();
                LovePlusFonts.Bind(subText, font);
                subText.text = subtitle;
                subText.fontSize = 12;
                subText.color = new Color32(50, 52, 52, 255);
                subText.alignment = TextAnchor.MiddleCenter;
                subText.raycastTarget = false;
            }

            var visibleRows = Mathf.Max(1, Mathf.FloorToInt((height - listTopInset - bottomInset - padding * 2f) / EntryRowPitch));
            var viewportHeight = visibleRows * EntryRowPitch;
            var panelHeight = viewportHeight + padding * 2f;
            var center = new Vector2(0f, height * .5f - listTopInset - panelHeight * .5f);

            LovePlusWindowFrame.Create(pageRoot, "Gallery TelephonePlus", LovePlusWindowStyle.TelephonePlus,
                center, new Vector2(224f, panelHeight));
            var viewport = Rect("Gallery List Viewport", pageRoot, center, new Vector2(206f, viewportHeight));
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var content = Rect("Gallery List Content", viewport, Vector2.zero,
                new Vector2(206f, Math.Max(visibleRows, count) * EntryRowPitch));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1f);
            scroll.content = content;

            if (count > visibleRows)
            {
                var track = Rect("Gallery Scrollbar", pageRoot, center + new Vector2(107f, 0f), new Vector2(3f, viewportHeight));
                var background = track.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                background.Configure(1.5f);
                background.color = new Color32(222, 230, 231, 255);
                var sliding = Rect("Sliding Area", track, Vector2.zero, Vector2.zero);
                sliding.anchorMin = Vector2.zero;
                sliding.anchorMax = Vector2.one;
                sliding.offsetMin = sliding.offsetMax = Vector2.zero;
                var handle = Rect("Handle", sliding, Vector2.zero, Vector2.zero);
                var graphic = handle.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                graphic.Configure(1.5f);
                graphic.color = new Color32(143, 180, 186, 255);
                var scrollbar = track.gameObject.AddComponent<Scrollbar>();
                scrollbar.handleRect = handle;
                scrollbar.targetGraphic = graphic;
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scroll.verticalScrollbar = scrollbar;
            }

            rows.Clear();
            titles.Clear();
            for (var i = 0; i < count; i++)
            {
                var index = i;
                var fullTitle = titleFor(i) ?? string.Empty;
                var rightText = rightTextFor?.Invoke(i);
                var hasRight = !string.IsNullOrWhiteSpace(rightText);
                var option = LovePlusOptionMenuItem.Create(content, font, "Gallery Entry " + i, fullTitle,
                    new Vector2(0f, -EntryRowPitch * .5f - i * EntryRowPitch),
                    () => OnRowClicked(index, allowDoubleClickConfirm: true),
                    width: 200f, height: EntryItemHeight);
                var rect = (RectTransform)option.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);

                var clipWidth = hasRight ? 138f : 172f;
                var clip = Rect("Title Clip", option.Label.transform.parent,
                    new Vector2(-83f + clipWidth * .5f, 2.4f), new Vector2(clipWidth, 24f));
                clip.gameObject.AddComponent<RectMask2D>();
                var title = option.Label;
                title.fontSize = 12;
                title.name = "Event Title";
                title.rectTransform.SetParent(clip, false);
                title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(.5f, .5f);
                title.rectTransform.anchoredPosition = Vector2.zero;
                title.rectTransform.sizeDelta = clip.sizeDelta;
                title.horizontalOverflow = HorizontalWrapMode.Overflow;
                title.alignByGeometry = true;

                var maxPreviewGlyphs = hasRight ? 12 : 14;
                var cutGlyphs = maxPreviewGlyphs - 1;
                var glyphs = 0;
                var prefixEnd = 0;
                for (var character = 0; character < fullTitle.Length; character++)
                {
                    if (char.IsSurrogatePair(fullTitle, character)) character++;
                    if (++glyphs == cutGlyphs) prefixEnd = character + 1;
                }
                var preview = glyphs > maxPreviewGlyphs ? fullTitle.Substring(0, prefixEnd) + "…" : fullTitle;
                title.text = preview;
                titles.Add((title, fullTitle, preview, glyphs));
                if (preview != fullTitle) ShowTitlePreview(i);

                if (hasRight)
                {
                    var timeLabel = Rect("Entry Time", option.Label.transform.parent.parent,
                        new Vector2(73f, 2.4f), new Vector2(36f, 22f)).gameObject.AddComponent<Text>();
                    LovePlusFonts.Bind(timeLabel, font);
                    timeLabel.text = rightText;
                    timeLabel.fontSize = 11;
                    timeLabel.color = new Color32(104, 122, 132, 255);
                    timeLabel.alignment = TextAnchor.MiddleRight;
                    timeLabel.alignByGeometry = true;
                    timeLabel.raycastTarget = false;
                }

                rows.Add(option);
            }

            var corner = new Vector2(1f, 0f);
            var holder = Rect("Gallery OK", pageRoot, Vector2.zero, new Vector2(80f, 29f));
            holder.anchorMin = holder.anchorMax = holder.pivot = corner;
            var okBtn = LovePlusTexturedButton.CreateArced(holder, font, "Button", "确定",
                Vector2.zero, arcOnRight: false, onClick: ConfirmCurrent);
            var okRect = (RectTransform)okBtn.transform;
            holder.sizeDelta = okRect.sizeDelta;
            okRect.anchorMin = okRect.anchorMax = okRect.pivot = corner;
            okRect.anchoredPosition = Vector2.zero;
            confirmHolder = holder.gameObject;

            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = Mathf.Clamp01(initialScroll);
            var validInitial = initialSelected >= 0 && initialSelected < count ? initialSelected : -1;
            ApplySelection(validInitial);
        }

        private void OnRowClicked(int index, bool allowDoubleClickConfirm)
        {
            if (!ownerAlive() || (uint)index >= (uint)rows.Count) return;
            if (selectedIndex == index && allowDoubleClickConfirm)
            {
                ConfirmCurrent();
                return;
            }
            ApplySelection(index);
            playSound?.Invoke(ListSelectSound);
        }

        private void ConfirmCurrent()
        {
            if (!ownerAlive() || selectedIndex < 0 || selectedIndex >= rows.Count) return;
            playSound?.Invoke(ListConfirmSound);
            confirmSelection?.Invoke(selectedIndex, scroll != null ? scroll.verticalNormalizedPosition : 1f);
        }

        private void ApplySelection(int index)
        {
            selectedIndex = index;
            for (var i = 0; i < rows.Count; i++)
                rows[i].Selected = i == index;
            if (confirmHolder != null)
                confirmHolder.SetActive(index >= 0);
            SelectMarqueeTitle(index);
        }

        private void SelectMarqueeTitle(int index)
        {
            if (marqueeIndex >= 0 && marqueeIndex < titles.Count)
                ShowTitlePreview(marqueeIndex);
            marqueeIndex = -1;
            if (index < 0 || index >= titles.Count) return;
            var (title, full, preview, glyphCount) = titles[index];
            if (preview == full) return;
            var limit = glyphCount * NativeTitleGlyphWidth;
            if (limit < NativeTitleWindow) return;
            var rect = title.rectTransform;
            var clip = (RectTransform)rect.parent;
            title.text = full;
            rect.localScale = Vector3.one;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(clip.rect.width, title.preferredWidth));
            marqueeIndex = index;
            marqueeFirstRow = Mathf.FloorToInt(Mathf.Max(0f, scroll.content.anchoredPosition.y) / EntryRowPitch);
            marqueeLimit = limit;
            marqueeOffset = 0;
            marqueeFrameRemainder = 0f;
            PositionMarquee(rect, clip.rect.width);
        }

        private void ShowTitlePreview(int index)
        {
            var (title, full, preview, _) = titles[index];
            var rect = title.rectTransform;
            var clipWidth = ((RectTransform)rect.parent).rect.width;
            title.text = preview;
            var width = preview != full ? Mathf.Max(clipWidth, title.preferredWidth + 1f) : clipWidth;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            rect.localScale = new Vector3(clipWidth / Mathf.Max(1f, width), 1f, 1f);
            rect.anchoredPosition = Vector2.zero;
        }

        private void PositionMarquee(RectTransform title, float clipWidth) =>
            title.anchoredPosition = new Vector2(
                (title.rect.width - clipWidth) * .5f - marqueeOffset * clipWidth / NativeTitleWindow, 0f);

        private void Update()
        {
            if (marqueeIndex < 0 || marqueeIndex >= titles.Count || scroll == null) return;
            var dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;
            var top = Mathf.Max(0f, scroll.content.anchoredPosition.y);
            var firstRow = Mathf.FloorToInt(top / EntryRowPitch);
            if (firstRow != marqueeFirstRow) marqueeOffset = 0;
            marqueeFirstRow = firstRow;
            marqueeFrameRemainder += dt * 60f;
            var frames = Mathf.FloorToInt(marqueeFrameRemainder);
            marqueeFrameRemainder -= frames;
            if (marqueeIndex >= firstRow && marqueeIndex * EntryRowPitch < top + scroll.viewport.rect.height)
            {
                marqueeOffset += frames;
                if (marqueeOffset > marqueeLimit) marqueeOffset = -NativeTitleWindow;
            }
            var title = titles[marqueeIndex].Label.rectTransform;
            PositionMarquee(title, ((RectTransform)title.parent).rect.width);
        }
    }
}
