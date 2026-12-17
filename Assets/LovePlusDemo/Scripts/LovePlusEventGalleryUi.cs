using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using static LovePlus.Demo.LovePlusGalleryMenuStyle;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusEventGalleryUi : MonoBehaviour
    {
        public enum Page { Home, Events, Girls, Entries, Illustrations, DreamGirls, DreamGrid, Special, SpecialGrid, SpecialPreview, Slideshow, CapsuleGirls, CapsuleEntries, TravelGirls, TravelTrips, TravelEntries }
        private enum ListTransition { None, Enter, Confirm, Back, ReplayReturn }
        private LovePlusEventGalleryCatalog catalog;
        private LovePlusEventGalleryProgress progress;
        private LovePlusGalleryMenuStyle style;
        private Action<LovePlusEventGalleryEntry> play;
        private Action persist;
        private Action exit;
        private Action<uint> playListSound;
        private const uint ListSelectSound = 0x01000319u;
        private const uint ListConfirmSound = 0x0100031au;
        private RectTransform pageRoot;
        private ScrollRect scroll;
        private readonly List<LovePlusBclanPanePlayer> listCursors = new List<LovePlusBclanPanePlayer>();
        private readonly List<(Text Label, string Full, string Preview, int GlyphCount)> listTitles =
            new List<(Text, string, string, int)>();
        private const int NativeTitleWindow = 176;
        private const int NativeTitleGlyphWidth = 13;
        private const int ListRowHeight = 32;
        private int listTitleIndex = -1;
        private int listTitleFirstRow;
        private int listTitleLimit;
        private int listTitleOffset;
        private float listTitleFrameRemainder;
        private readonly List<GameObject> newMarkers = new List<GameObject>();
        private LovePlusGalleryNewAnimation newMarkerAnimation;
        private Button confirm;
        private Text status;
        private LovePlusEventGalleryEntry[] entries = Array.Empty<LovePlusEventGalleryEntry>();
        private int selectedIndex = -1;
        private float scrollPosition = 1;
        private float renderedHeight;
        private const float GallerySlideFrames = 10;
        private const float ReplayReturnOffset = 42f;
        private readonly Button[] girlButtons = new Button[3];
        private const float HeaderSlideFrames = 2;
        private RectTransform galleryHeader;
        private Vector2 headerRest;
        private float headerFrames;
        private bool headerEntering;
        private bool headerMoving;
        private const float CategorySlideFrames = 12;
        private readonly List<Button> categoryButtons = new List<Button>();
        private readonly List<LovePlusGalleryButtonVisual> categoryVisuals = new List<LovePlusGalleryButtonVisual>();
        private Button categoryBack;
        private float categoryFrames;
        private int categoryActLastFrame;
        private bool categoryEntering;
        private Action finishCategoryExit;
        private Button girlBack;
        private Action finishGirlExit;
        private LovePlusGalleryButtonVisual girlConfirmation;
        private float girlExitFrames;
        private int pageGeneration;
        private RectTransform entryListPanel;
        private CanvasGroup entryListInput;
        private CanvasGroup replayReturnListVisual;
        private ListTransition listTransition;
        private float listTransitionFrames;
        private int displayedCursor = -1;
        private int listTransitionCursor = -1;
        // A Title host owns the animated cross and all page-to-page timing.
        // Standalone gallery fixtures retain their native page controls.
        public Func<Action, bool> TryTitlePageTransition { get; set; }
        public Action<Action> TransitionToReplay { get; set; }
        private bool UsesTitleHost => TryTitlePageTransition != null;
        public RectTransform[] TitleMotionTargets => pageRoot == null ? Array.Empty<RectTransform>() :
            pageRoot.Cast<RectTransform>().Where(child => child.gameObject.activeInHierarchy &&
                child.GetComponent<LovePlusTitleBar>() == null &&
                child.name != "Gallery Back" && child.name != "Gallery OK" &&
                child.name != "Gallery Options" && child.name != "Gallery Status")
                .ToArray();

        private void NavigateTitlePage(Action change)
        {
            if (TryTitlePageTransition?.Invoke(change) != true) change();
        }

        public Page CurrentPage { get; private set; }
        public LovePlusEventGalleryKind Kind { get; private set; }
        public int Girl { get; private set; }
        public bool AllContentAvailable { get; private set; }
        public IReadOnlyList<LovePlusEventGalleryEntry> DisplayedEntries => Array.AsReadOnly(entries);
        public bool IsVisible => gameObject.activeInHierarchy;
        public bool EntryListTransitionActive => listTransition != ListTransition.None;
        public bool CategoryTransitionActive => categoryEntering || finishCategoryExit != null;
        public LovePlusEventGalleryEntry SelectedEntry => selectedIndex < 0 ? null : entries[selectedIndex];

        public void Initialize(LovePlusEventGalleryCatalog data, LovePlusEventGalleryProgress state,
            Font font, Action<LovePlusEventGalleryEntry> start, Action save, Action close, bool allContentAvailable = false,
            Action<uint> listSound = null)
        {
            AllContentAvailable = allContentAvailable;
            catalog = data;
            progress = state;
            style = new LovePlusGalleryMenuStyle(font);
            sharedFont = font;
            play = start;
            persist = save;
            exit = close;
            playListSound = listSound;
        }

        public void SetAllContentAvailable(bool enabled)
        {
            if (AllContentAvailable == enabled) return;
            AllContentAvailable = enabled;
            if (IsVisible) Render();
        }

        public void ShowHome() => Show(Page.Home);
        public void ShowEvents() => Show(Page.Events);
        public void SelectKind(LovePlusEventGalleryKind kind)
        {
            Kind = kind;
            Show(Page.Girls);
        }
        public void SelectGirl(int girl)
        {
            if (girl < 0 || girl > 2) throw new ArgumentOutOfRangeException(nameof(girl));
            Girl = girl;
            selectedIndex = -1;
            scrollPosition = 1;
            Show(Page.Entries, enterEntryList: true);
        }
        public void ResumeList() => Show(Page.Entries);
        public void ResumeListAfterPlayback()
        {
            selectedIndex = -1;
            Show(Page.Entries, immediate: true);
            BeginEntryListTransition(ListTransition.ReplayReturn);
        }
        public void Hide()
        {
            SelectListTitle(-1);
            gameObject.SetActive(false);
        }
        public void Back()
        {
            if (capsuleBusy) return;
            switch (CurrentPage)
            {
                case Page.Home:
                    if (UsesTitleHost) exit();
                    else BeginCategoryExit(null, () => { Hide(); exit(); });
                    break;
                case Page.Events: BeginCategoryExit(null, ShowHome); break;
                case Page.Girls:
                case Page.CapsuleGirls:
                case Page.TravelGirls: BeginGirlExit(-1); break;
                case Page.Entries:
                case Page.CapsuleEntries:
                case Page.TravelTrips:
                case Page.TravelEntries: BeginEntryListTransition(ListTransition.Back); break;
                case Page.Illustrations: BeginCategoryExit(null, ShowHome); break;
                case Page.DreamGirls: Show(Page.Illustrations); break;
                case Page.DreamGrid: Show(Page.DreamGirls); break;
                case Page.Special: ShowIllustrations(); break;
                case Page.SpecialGrid: ShowSpecial(); break;
                case Page.SpecialPreview: Show(Page.SpecialGrid, immediate: true); break;
                case Page.Slideshow:
                    if (SlideshowOptionsVisible) ToggleSlideshowOptions();
                    else ShowSpecial();
                    break;
            }
        }

        public void SelectEntry(int index)
        {
            if (!IsVisible || EntryListTransitionActive || CurrentPage != Page.Entries ||
                index < 0 || index >= entries.Length) return;
            var changed = selectedIndex != index;
            selectedIndex = index;
            if (progress.MarkRead(entries[index])) persist();
            SetListCursor(index);
            if (changed) SelectListTitle(index);
            for (var i = 0; i < entries.Length; i++)
            {
                newMarkers[i].SetActive(progress.IsNew(entries[i]));
            }
            newMarkerAnimation?.Restart();
            confirm.transform.parent.gameObject.SetActive(true);
            if (changed) playListSound?.Invoke(ListSelectSound);
        }

        public void ConfirmSelection()
        {
            if (!IsVisible || EntryListTransitionActive || CurrentPage != Page.Entries ||
                SelectedEntry == null || (!AllContentAvailable && !progress.IsUnlocked(SelectedEntry))) return;
            scrollPosition = scroll.verticalNormalizedPosition;
            BeginEntryListTransition(ListTransition.Confirm);
        }

        public void ShowError(string message)
        {
            if (CurrentPage != Page.DreamGrid && TryTitlePageTransition?.Invoke(() => ShowError(message)) == true) return;
            if (CurrentPage == Page.DreamGrid) ResumeDreamGrid();
            else if (CurrentPage == Page.CapsuleEntries) ResumeCapsuleList();
            else ResumeList();
            status.text = message;
        }

        private void LateUpdate()
        {
            if (style == null || finishGirlExit != null || EntryListTransitionActive || CategoryTransitionActive ||
                Mathf.Abs(((RectTransform)transform).rect.height - renderedHeight) < .5f) return;
            if (CurrentPage == Page.Entries && scroll != null) scrollPosition = scroll.verticalNormalizedPosition;
            if (CurrentPage == Page.CapsuleEntries && scroll != null) capsuleScrollPosition = scroll.verticalNormalizedPosition;
            if (CurrentPage == Page.TravelTrips && scroll != null) travelTripScroll = scroll.verticalNormalizedPosition;
            if (CurrentPage == Page.TravelEntries && scroll != null) travelEventScroll = scroll.verticalNormalizedPosition;
            Render();
        }

        private void Show(Page page, bool enterEntryList = false, bool immediate = false)
        {
            if (capsuleBusy || (!immediate && TryTitlePageTransition?.Invoke(() => Show(page, enterEntryList)) == true)) return;
            if (CurrentPage == Page.CapsuleEntries && page != Page.CapsuleEntries) capsuleSelection?.Cancel();
            if (CurrentPage == Page.Slideshow && page != Page.Slideshow) specialMusic?.Invoke(null);
            CurrentPage = page;
            gameObject.SetActive(true);
            Render();
            if (UsesTitleHost || immediate) return;
            if (page == Page.Girls || page == Page.CapsuleGirls || page == Page.TravelGirls || enterEntryList || categoryBack != null)
                BeginHeaderMotion(entering: true);
            if (categoryBack != null) BeginCategoryMotion(entering: true, selected: null);
            if (enterEntryList) BeginEntryListTransition(ListTransition.Enter);
        }

        private Action GuardPage(Action action)
        {
            var generation = pageGeneration;
            return () => { if (IsVisible && generation == pageGeneration && !capsuleBusy) action(); };
        }

        private void Render()
        {
            pageGeneration++;
            RetireHeaderMotion();
            RetireCategoryMotion();
            RetireGirlExit();
            RetireEntryListTransition();
            renderedHeight = ((RectTransform)transform).rect.height;
            newMarkerAnimation?.Release();
            newMarkerAnimation = null;
            if (pageRoot != null) Remove(pageRoot.gameObject);
            ReleaseCg();
            pageRoot = Rect("Gallery " + CurrentPage, transform, Vector2.zero, Vector2.zero);
            pageRoot.anchorMin = Vector2.zero;
            pageRoot.anchorMax = Vector2.one;
            pageRoot.gameObject.AddComponent<RectMask2D>();
            var white = pageRoot.gameObject.AddComponent<Image>();
            // Thumbnail browsers own a quiet white surface. Category and
            // list navigation still exposes the continuously running Title.
            white.color = UsesTitleHost && CurrentPage != Page.DreamGrid && CurrentPage != Page.SpecialGrid
                ? Color.clear : Color.white;
            if (CurrentPage == Page.DreamGrid)
            {
                RenderDreamContent();
                return;
            }
            if (CurrentPage == Page.SpecialGrid) { RenderSpecialGrid(); return; }
            if (CurrentPage == Page.SpecialPreview || CurrentPage == Page.Slideshow) { RenderCg(); return; }
            if (!UsesTitleHost)
            {
                // Original side panels are 512 high. Stretch only the background on
                // tall phones; controls retain their native sizes and touch regions.
                var background = style.Part(pageRoot, "Pts_C_Title_Bg00", Vector2.zero);
                background.localScale = new Vector3(1, Mathf.Max(1, ((RectTransform)transform).rect.height / 320), 1);
                // The original layout leaves space beneath the vertical white band.
                // The event list omits that band, so tile both halves edge to edge.
                if (CurrentPage == Page.Entries || CurrentPage == Page.CapsuleEntries || CurrentPage == Page.TravelTrips || CurrentPage == Page.TravelEntries || CurrentPage == Page.Special)
                {
                    foreach (var rect in background.GetComponentsInChildren<RectTransform>())
                    {
                        if (rect.name.StartsWith("Pic_bg_00_00_") || rect.name.StartsWith("Pic_bg_00_01_"))
                            rect.anchoredPosition = new Vector2(rect.name.EndsWith("_R") ? 128 : -128, 0);
                    }
                }
                Texture(pageRoot, "Horizontal White Band", "Title_back_W_line", Vector2.zero, new Vector2(256, 94));
                if (CurrentPage != Page.Entries && CurrentPage != Page.CapsuleEntries && CurrentPage != Page.TravelTrips && CurrentPage != Page.TravelEntries && CurrentPage != Page.Special)
                    Texture(pageRoot, "Vertical White Band", "Title_back_W_line", Vector2.zero,
                        new Vector2(106, Mathf.Max(512, ((RectTransform)transform).rect.height)));
                if (CurrentPage == Page.Special)
                {
                    var veil = Texture(pageRoot, "Original Special Veil", "White_Base00", Vector2.zero,
                        new Vector2(240, ((RectTransform)transform).rect.height));
                    veil.color = new Color32(255, 255, 255, 180);
                }
            }
            galleryHeader = BuildHeader();
            headerRest = galleryHeader.anchoredPosition;
            Action goBack = Back;
            if (CurrentPage == Page.Home || CurrentPage == Page.Events || CurrentPage == Page.Illustrations ||
                CurrentPage == Page.Girls || CurrentPage == Page.CapsuleGirls || CurrentPage == Page.DreamGirls ||
                CurrentPage == Page.Entries || CurrentPage == Page.CapsuleEntries || CurrentPage == Page.TravelGirls ||
                CurrentPage == Page.TravelTrips || CurrentPage == Page.TravelEntries) goBack = GuardPage(Back);
            var back = GalleryFooter(pageRoot, false, goBack);
            switch (CurrentPage)
            {
                case Page.Home:
                    categoryBack = back;
                    AddCategoryButton("事件画廊", 35, ShowEvents);
                    AddCategoryButton("插画画廊", -13, ShowIllustrations);
                    break;
                case Page.Events:
                    categoryBack = back;
                    AddCategoryButton("回忆画廊", 35, () => SelectKind(LovePlusEventGalleryKind.Memory));
                    if (TravelGalleryVisible)
                        AddCategoryButton("旅行回忆画廊", -13, () => Show(Page.TravelGirls));
                    if (capsuleSelection != null)
                        AddCategoryButton("迷你剧画廊", TravelGalleryVisible ? -61 : -13, ShowCapsuleGirls);
                    break;
                case Page.Illustrations:
                    categoryBack = back;
                    AddCategoryButton("梦境画廊", 35, ShowDreamGirls);
                    AddCategoryButton("特别画廊", -13, ShowSpecial);
                    break;
                case Page.Girls:
                case Page.CapsuleGirls:
                case Page.TravelGirls:
                    girlBack = back;
                    for (var girl = 0; girl < girlButtons.Length; girl++)
                    {
                        var selectedGirl = girl;
                        girlButtons[girl] = GalleryGirlButton(girl,
                            GuardPage(() => BeginGirlExit(selectedGirl)));
                    }
                    break;
                case Page.DreamGirls:
                    for (var girl = 0; girl < 3; girl++)
                    {
                        var selectedGirl = girl;
                        GalleryGirlButton(girl, GuardPage(() => SelectDreamGirl(selectedGirl)));
                    }
                    break;
                case Page.Entries: BuildEntries(); break;
                case Page.CapsuleEntries: BuildCapsuleEntries(); break;
                case Page.TravelTrips: BuildTravelTrips(); break;
                case Page.TravelEntries: BuildTravelEntries(); break;
                case Page.Special: RenderSpecialMenu(); break;
            }
        }

        private void AddCategoryButton(string label, float y, Action action)
        {
            var count = CurrentPage == Page.Events
                ? 2 + (capsuleSelection != null ? 1 : 0) + (TravelGalleryVisible ? 1 : 0)
                : 2;
            Button button = null;
            button = UsesTitleHost
                ? LovePlusOptionMenuItem.Create(pageRoot, sharedFont, label, label,
                    new Vector2(0, (count - 1) * 28 - categoryButtons.Count * 56),
                    GuardPage(() => BeginCategoryExit(button, action)), alignment: TextAnchor.MiddleCenter)
                : style.MenuButton(pageRoot, label, y, GuardPage(() => BeginCategoryExit(button, action)));
            categoryButtons.Add(button);
            categoryVisuals.Add(button.GetComponent<LovePlusGalleryButtonVisual>());
        }

        private void BeginCategoryExit(Button selected, Action finish)
        {
            if (UsesTitleHost)
            {
                if (selected != null) playListSound?.Invoke(ListConfirmSound);
                NavigateTitlePage(finish);
                return;
            }
            if (!IsVisible || categoryBack == null || finishCategoryExit != null ||
                (categoryEntering && selected != null)) return;
            finishCategoryExit = finish;
            categoryBack.interactable = false;
            BeginHeaderMotion(entering: false);
            BeginCategoryMotion(entering: false, selected: selected);
            if (selected != null) playListSound?.Invoke(ListConfirmSound);
        }

        private void BeginCategoryMotion(bool entering, Button selected)
        {
            categoryEntering = entering;
            categoryFrames = 0;
            for (var i = 0; i < categoryButtons.Count; i++)
            {
                var button = categoryButtons[i];
                button.interactable = false;
                categoryActLastFrame = style.PrepareMenuAct(categoryVisuals[i], entering, button == selected);
            }
        }

        public void AdvanceCategoryMenu(float seconds)
        {
            if (!CategoryTransitionActive || seconds <= 0) return;
            categoryFrames = Mathf.Min(CategorySlideFrames, categoryFrames + seconds * 60);
            // 30aec8 drives the active clip through 6c33a8 using the 12-step page clock.
            var clipFrame = Mathf.Floor(categoryActLastFrame * Mathf.Floor(categoryFrames) / CategorySlideFrames);
            foreach (var visual in categoryVisuals) visual.SampleMenuAct(clipFrame);
            if (categoryFrames < CategorySlideFrames) return;
            if (categoryEntering)
            {
                categoryEntering = false;
                foreach (var button in categoryButtons) button.interactable = true;
                return;
            }
            var finish = finishCategoryExit;
            finishCategoryExit = null;
            finish();
        }

        private void RetireCategoryMotion()
        {
            categoryBack = null;
            categoryButtons.Clear();
            categoryVisuals.Clear();
            categoryEntering = false;
            finishCategoryExit = null;
        }

        private void BeginGirlExit(int girl)
        {
            if (UsesTitleHost)
            {
                if (girl >= 0) playListSound?.Invoke(ListConfirmSound);
                NavigateTitlePage(() =>
                {
                    if (girl < 0) ShowEvents();
                    else if (CurrentPage == Page.CapsuleGirls) SelectCapsuleGirl(girl);
                    else if (CurrentPage == Page.TravelGirls) SelectTravelGirl(girl);
                    else SelectGirl(girl);
                });
                return;
            }
            if (!IsVisible || girlBack == null || finishGirlExit != null) return;
            if (girl < 0) finishGirlExit = ShowEvents;
            else
            {
                girlConfirmation = style.PlayGirlConfirmation(girlButtons[girl]);
                if (CurrentPage == Page.CapsuleGirls) finishGirlExit = () => SelectCapsuleGirl(girl);
                else if (CurrentPage == Page.TravelGirls) finishGirlExit = () => SelectTravelGirl(girl);
                else finishGirlExit = () => SelectGirl(girl);
            }
            girlExitFrames = 0;
            BeginHeaderMotion(entering: false);
            girlBack.interactable = false;
            foreach (var button in girlButtons)
            {
                button.interactable = false;
                var visual = button.GetComponent<LovePlusGalleryButtonVisual>();
                if (visual != girlConfirmation) visual.ResetPress();
            }
            if (girl >= 0) playListSound?.Invoke(ListConfirmSound);
        }

        public void AdvanceGirlExit(float seconds)
        {
            if (finishGirlExit == null || seconds <= 0) return;
            girlExitFrames = Mathf.Min(GallerySlideFrames, girlExitFrames + seconds * 60);
            // Original 3437ac moves each outer pane by the same signed sine step on exit.
            var distance = girlConfirmation != null ? 300 : -300;
            var offset = distance * GallerySlideFraction(girlExitFrames);
            foreach (var button in girlButtons)
            {
                var row = (RectTransform)button.transform.parent;
                row.anchoredPosition = new Vector2(offset, row.anchoredPosition.y);
            }
            var clipFinished = girlConfirmation == null || girlConfirmation.AdvanceConfirmation(seconds);
            if (girlExitFrames < GallerySlideFrames || !clipFinished) return;
            var finish = finishGirlExit;
            RetireGirlExit();
            finish();
        }

        private void RetireGirlExit()
        {
            finishGirlExit = null;
            girlConfirmation = null;
            girlBack = null;
            Array.Clear(girlButtons, 0, girlButtons.Length);
        }

        private void BeginHeaderMotion(bool entering)
        {
            headerEntering = entering;
            headerMoving = true;
            headerFrames = 0;
            galleryHeader.gameObject.SetActive(true);
            galleryHeader.anchoredPosition = headerRest + Vector2.up * (entering ? 50 : 0);
        }

        public void AdvanceGalleryHeader(float seconds)
        {
            if (!headerMoving || seconds <= 0) return;
            headerFrames = Mathf.Min(HeaderSlideFrames, headerFrames + seconds * 60);
            // The original plate moves vertically and has its own two-step clock.
            var fraction = Mathf.Sin(Mathf.Floor(headerFrames) * (Mathf.PI / 2) / HeaderSlideFrames);
            galleryHeader.anchoredPosition = headerRest + Vector2.up * (50 * (headerEntering ? 1 - fraction : fraction));
            if (headerFrames < HeaderSlideFrames) return;
            headerMoving = false;
            if (!headerEntering) galleryHeader.gameObject.SetActive(false);
        }

        private void RetireHeaderMotion()
        {
            galleryHeader = null;
            headerMoving = false;
        }

        private static float GallerySlideFraction(float frames) =>
            Mathf.Sin(Mathf.Floor(frames) * (Mathf.PI / 2) / GallerySlideFrames);

        private void BeginEntryListTransition(ListTransition transition)
        {
            if (!IsVisible || entryListPanel == null || EntryListTransitionActive) return;
            if (transition == ListTransition.Confirm && TransitionToReplay != null)
            {
                playListSound?.Invoke(ListConfirmSound);
                TransitionToReplay(LaunchSelectedReplay);
                return;
            }
            if (UsesTitleHost && transition != ListTransition.ReplayReturn)
            {
                if (transition == ListTransition.Enter) return;
                if (transition == ListTransition.Confirm) playListSound?.Invoke(ListConfirmSound);
                NavigateTitlePage(() =>
                {
                    if (transition == ListTransition.Confirm)
                    {
                        LaunchSelectedReplay();
                    }
                    else BackFromEntryList();
                });
                return;
            }
            listTransition = transition;
            listTransitionFrames = 0;
            entryListInput.interactable = false;
            scroll.enabled = false;
            listTransitionCursor = displayedCursor;
            if (transition == ListTransition.ReplayReturn)
            {
                galleryHeader?.SetAsLastSibling();
                replayReturnListVisual = entryListPanel.gameObject.AddComponent<CanvasGroup>();
                replayReturnListVisual.alpha = 0f;
                entryListPanel.anchoredPosition = new Vector2(0f, ReplayReturnOffset);
            }
            else if (transition == ListTransition.Enter) entryListPanel.anchoredPosition = new Vector2(300, 0);
            else SetListCursor(-1);
            if (transition == ListTransition.Confirm) playListSound?.Invoke(ListConfirmSound);
        }

        public void AdvanceEntryListTransition(float seconds)
        {
            if (!EntryListTransitionActive || seconds <= 0 || listTransitionFrames >= GallerySlideFrames) return;
            listTransitionFrames = Mathf.Min(GallerySlideFrames, listTransitionFrames + seconds * 60);
            var fraction = GallerySlideFraction(listTransitionFrames);
            if (listTransition == ListTransition.ReplayReturn)
            {
                entryListPanel.anchoredPosition = new Vector2(0f, ReplayReturnOffset * (1f - fraction));
                replayReturnListVisual.alpha = fraction;
            }
            else
            {
                // 3523c8 moves Anm_Gal_list01 in from the right and out in the selected direction.
                var offset = listTransition == ListTransition.Enter ? 300 * (1 - fraction) :
                    (listTransition == ListTransition.Back ? -300 : 300) * fraction;
                entryListPanel.anchoredPosition = new Vector2(offset, 0);
            }
            if (listTransitionFrames < GallerySlideFrames) return;

            var panel = entryListPanel;
            try
            {
                if (listTransition == ListTransition.Confirm)
                {
                    LaunchSelectedReplay();
                }
                else if (listTransition == ListTransition.Back)
                {
                    BackFromEntryList();
                }
            }
            finally
            {
                // If playback or saving did not leave this page, restore the same list for retry.
                if (entryListPanel != null && entryListPanel == panel && IsVisible)
                {
                    listTransition = ListTransition.None;
                    panel.anchoredPosition = Vector2.zero;
                    SetListCursor(listTransitionCursor);
                    scroll.enabled = true;
                    entryListInput.interactable = true;
                }
            }
        }

        private void BackFromEntryList()
        {
            switch (CurrentPage)
            {
                case Page.CapsuleEntries: ShowCapsuleGirls(); break;
                case Page.TravelTrips: Show(Page.TravelGirls); break;
                case Page.TravelEntries: Show(Page.TravelTrips); break;
                default: Show(Page.Girls); break;
            }
        }

        private void LaunchSelectedReplay()
        {
            if (CurrentPage == Page.CapsuleEntries) CompleteCapsuleSelection();
            else if (CurrentPage == Page.TravelEntries)
                playTravelGallery(Girl, travelSlots[selectedTravelTrip], selectedTravelEvent);
            else play(SelectedEntry);
        }

        private void RetireEntryListTransition()
        {
            SelectListTitle(-1);
            listTransition = ListTransition.None;
            entryListPanel = null;
            entryListInput = null;
            replayReturnListVisual = null;
            listCursors.Clear();
            sharedListRows.Clear();
            listTitles.Clear();
            displayedCursor = -1;
        }

        private void SetListCursor(int index)
        {
            if (displayedCursor == index) return;
            if (UsesTitleHost)
            {
                for (var row = 0; row < sharedListRows.Count; row++) sharedListRows[row].Selected = row == index;
                displayedCursor = index;
                return;
            }
            if (displayedCursor >= 0) style.SetListCursor(listCursors[displayedCursor], selected: false);
            if (index >= 0) style.SetListCursor(listCursors[index], selected: true);
            displayedCursor = index;
        }

        private void SelectListTitle(int index)
        {
            if (listTitleIndex >= 0) ShowListTitlePreview(listTitleIndex);
            listTitleIndex = -1;
            if (index < 0 || CurrentPage == Page.TravelTrips) return;

            var (title, full, _, glyphCount) = listTitles[index];
            var limit = glyphCount * NativeTitleGlyphWidth;
            if (limit < NativeTitleWindow) return;
            var rect = title.rectTransform;
            var clip = (RectTransform)rect.parent;
            title.text = full;
            rect.localScale = Vector3.one;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(clip.rect.width, title.preferredWidth));
            listTitleIndex = index;
            listTitleFirstRow = Mathf.FloorToInt(Mathf.Max(0, scroll.content.anchoredPosition.y) / EntryRowPitch);
            listTitleLimit = limit;
            listTitleOffset = 0;
            listTitleFrameRemainder = 0;
            PositionListTitle(rect, clip.rect.width);
        }

        private void ShowListTitlePreview(int index)
        {
            var (title, full, preview, _) = listTitles[index];
            var rect = title.rectTransform;
            var clipWidth = ((RectTransform)rect.parent).rect.width;
            title.text = preview;
            var fitToClip = preview != full || CurrentPage == Page.TravelTrips;
            var width = fitToClip ? Mathf.Max(clipWidth, title.preferredWidth + 1) : clipWidth;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            rect.localScale = new Vector3(clipWidth / width, 1, 1);
            rect.anchoredPosition = Vector2.zero;
        }

        public void AdvanceEntryListTitle(float seconds)
        {
            if (!IsVisible || listTitleIndex < 0 || seconds <= 0) return;
            var top = Mathf.Max(0, scroll.content.anchoredPosition.y);
            var firstRow = Mathf.FloorToInt(top / EntryRowPitch);
            // 350a24 flags the first-row change; 3520b8 rebinds before its next sample.
            if (firstRow != listTitleFirstRow) listTitleOffset = 0;
            listTitleFirstRow = firstRow;
            listTitleFrameRemainder += seconds * 60;
            var frames = Mathf.FloorToInt(listTitleFrameRemainder);
            listTitleFrameRemainder -= frames;
            if (listTitleIndex >= firstRow && listTitleIndex * EntryRowPitch < top + scroll.viewport.rect.height)
            {
                listTitleOffset += frames;
                // 28ea24 keeps equality at the end, then wraps to the far side of the clip.
                if (listTitleOffset > listTitleLimit) listTitleOffset = -NativeTitleWindow;
            }
            var title = listTitles[listTitleIndex].Label.rectTransform;
            PositionListTitle(title, ((RectTransform)title.parent).rect.width);
        }

        private void PositionListTitle(RectTransform title, float clipWidth) =>
            title.anchoredPosition = new Vector2(
                (title.rect.width - clipWidth) / 2 - listTitleOffset * clipWidth / NativeTitleWindow, 0);

        private RectTransform BuildHeader()
        {
            var title = CurrentPage is Page.TravelGirls or Page.TravelTrips or Page.TravelEntries ? "旅行回忆" :
                CurrentPage == Page.Slideshow ? "幻灯片播放" :
                CurrentPage == Page.CapsuleGirls || CurrentPage == Page.CapsuleEntries ? "青春的第1页" :
                CurrentPage == Page.Special || CurrentPage == Page.SpecialGrid || CurrentPage == Page.SpecialPreview ? "特别画廊" :
                CurrentPage == Page.Illustrations ? "插图画廊" :
                CurrentPage == Page.DreamGirls || CurrentPage == Page.DreamGrid ? "梦境的回忆" :
                CurrentPage == Page.Home ? "图集" : CurrentPage == Page.Events ? "事件画廊" :
                Kind == LovePlusEventGalleryKind.Memory ? "告白前的回忆" : "梦境之后";
            return style.Header(pageRoot, title, screen: UsesTitleHost);
        }

        private void BuildEntries()
        {
            // Temporary open access never writes unlock flags into the real gallery save.
            entries = AllContentAvailable
                ? catalog.AllEntries.Where(entry => entry.Kind == Kind && entry.Girl == Girl).ToArray()
                : catalog.Entries(Kind, Girl).Where(progress.IsUnlocked).ToArray();
            if (selectedIndex >= entries.Length) selectedIndex = -1;
            BuildEntryList(entries.Length, i => entries[i].Title, i => progress.IsNew(entries[i]),
                SelectEntry, ConfirmSelection, selectedIndex, scrollPosition);
        }

        //Memory and Capsule share the same original panel, rows, scrolling and
        //footer. Their unlock/NEW/confirmation policies remain with each owner.
        private void BuildEntryList(int count, Func<int, string> titleFor, Func<int, bool> isNew,
            Action<int> select, Action accept, int selected, float position)
        {
            if (UsesTitleHost)
            {
                BuildSharedEntryList(count, titleFor, isNew, select, accept, selected, position);
                return;
            }
            entryListPanel = Rect("Gallery List Motion", pageRoot, Vector2.zero, Vector2.zero);
            entryListInput = pageRoot.gameObject.AddComponent<CanvasGroup>();
            newMarkers.Clear();
            const float topInset = 54;
            const float bottomInset = 46;
            const float panelPadding = 8;
            var height = ((RectTransform)transform).rect.height;
            var visibleRows = Mathf.Max(1, Mathf.FloorToInt((height - topInset - bottomInset - panelPadding * 2) / ListRowHeight));
            var viewportHeight = visibleRows * ListRowHeight;
            var panelHeight = viewportHeight + panelPadding * 2;
            var center = new Vector2(0, height / 2 - topInset - panelHeight / 2);
            ListPanel(entryListPanel, center, new Vector2(224, panelHeight));
            var viewport = Rect("Gallery List Viewport", entryListPanel, center, new Vector2(204, viewportHeight));
            viewport.gameObject.AddComponent<RectMask2D>();
            var touch = viewport.gameObject.AddComponent<Image>();
            touch.color = new Color(1, 1, 1, .001f);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var rowCount = Math.Max(visibleRows, count);
            var content = Rect("Gallery List Content", viewport, Vector2.zero, new Vector2(204, rowCount * ListRowHeight));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
            scroll.content = content;
            if (count != 0)
            {
                newMarkerAnimation = viewport.gameObject.AddComponent<LovePlusGalleryNewAnimation>();
                newMarkerAnimation.Initialize();
            }
            if (count > visibleRows)
            {
                var track = Rect("Gallery Scrollbar", entryListPanel, center + new Vector2(106, 0), new Vector2(4, viewportHeight));
                var sliding = Rect("Sliding Area", track, Vector2.zero, Vector2.zero);
                sliding.anchorMin = Vector2.zero;
                sliding.anchorMax = Vector2.one;
                var handle = Rect("Handle", sliding, Vector2.zero, Vector2.zero);
                var handleImage = handle.gameObject.AddComponent<Image>();
                handleImage.sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(ResourceRoot + "Gal_S_Bar02");
                var scrollbar = track.gameObject.AddComponent<Scrollbar>();
                scrollbar.handleRect = handle;
                scrollbar.targetGraphic = handleImage;
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scroll.verticalScrollbar = scrollbar;
            }
            for (var i = 0; i < rowCount; i++)
            {
                var index = i;
                var row = style.ListRow(content, i);
                if (i >= count)
                {
                    Texture(row, "Row", "Gal_iconPlt", Vector2.zero, row.sizeDelta);
                    continue;
                }
                listCursors.Add(style.ListCursor(row));
                // Reserve NEW's area and clip long original titles to the row.
                var clip = Rect("Title Clip", row, new Vector2(-15, 1), new Vector2(152, 26));
                clip.gameObject.AddComponent<RectMask2D>();
                var fullTitle = titleFor(i);
                var glyphCount = 0;
                var prefixEnd = 0;
                for (var character = 0; character < fullTitle.Length; character++)
                {
                    if (char.IsSurrogatePair(fullTitle, character)) character++;
                    if (++glyphCount == 13) prefixEnd = character + 1;
                }
                // 351018 / 351078 keep fourteen characters intact and shorten only longer titles.
                var preview = glyphCount > 14 ? fullTitle.Substring(0, prefixEnd) + "…" : fullTitle;
                var title = style.Label(clip, "Event Title", preview, Vector2.zero, clip.sizeDelta, 12, TextAnchor.MiddleLeft);
                // CJK font ascent/descent metrics put the ink below the button's center.
                title.alignByGeometry = true;
                listTitles.Add((title, fullTitle, preview, glyphCount));
                if (preview != fullTitle) ShowListTitlePreview(i);
                var marker = Texture(row, "New", "common_icon_new_RGBA4", new Vector2(81, -6), new Vector2(34, 16));
                marker.material = newMarkerAnimation.Material;
                marker.gameObject.SetActive(isNew(i));
                newMarkers.Add(marker.gameObject);
                Hit(row, row.sizeDelta, GuardPage(() => select(index)));
            }
            SetListCursor(selected);
            confirm = GalleryFooter(pageRoot, true, GuardPage(accept));
            confirm.transform.parent.gameObject.SetActive(selected >= 0);
            status = style.Label(pageRoot, "Gallery Status", "", new Vector2(0, 26), new Vector2(155, 26), 10);
            status.horizontalOverflow = HorizontalWrapMode.Wrap;
            status.rectTransform.anchorMin = status.rectTransform.anchorMax = new Vector2(.5f, 0);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = position;
            SelectListTitle(selected);
        }
    }
}
