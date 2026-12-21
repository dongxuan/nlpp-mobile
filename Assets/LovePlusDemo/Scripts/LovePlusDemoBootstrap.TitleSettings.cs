using System;
using System.Collections;
using System.Linq;
using LovePlus.UiAnimation;
using UnityEngine;
using UnityEngine.UI;
using LovePlus.Scenario;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private GameObject titleOptionsRoot;
        private GameObject titleOptionsMenu;
        private LovePlusPasswordPage titlePasswordPage;
        private LovePlusOptionMenuItem titleSoundDisplayOption, titleGraphicsOption, titleAiOption;
        private LovePlusOptionMenuItem titlePasswordOption;
        private LovePlusOptionMenuItem titleDebugMenuOption;
        private LovePlusOptionMenuItem titleAboutOption;

        private void CreateTitleOptions()
        {
            titleOptionsRoot = CreateSolidPanel("Title Options", titleRoot.transform, Color.clear);
            titleOptionsMenu = CreateSolidPanel("Title Options Menu", titleOptionsRoot.transform, Color.clear);
            var safeArea = CreateRectObject("Title Options Safe Area", titleOptionsMenu.transform);
            Stretch((RectTransform)safeArea.transform);
            safeArea.AddComponent<LovePlusSafeArea>();
            var content = safeArea.transform;
            LovePlusTitleBar.Create(titleOptionsMenu.transform, uiFont, "Title Options Heading", "选项");
            titleSoundDisplayOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title Sound Display", "声音显示",
                new Vector2(0, 56), () =>
                    NavigateTitleSettings(() => settingsOverlay.Show(LovePlusGameSettingsHost.Title, null, titleOptionsRoot)),
                alignment: TextAnchor.MiddleCenter);
            titleGraphicsOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title Graphics", "画质设置",
                new Vector2(0, 0), () =>
                    NavigateTitleSettings(() => settingsOverlay.ShowGraphics(LovePlusGameSettingsHost.Title, null, titleOptionsRoot)),
                alignment: TextAnchor.MiddleCenter);
#if !(UNITY_ANDROID || UNITY_EDITOR)
            titleGraphicsOption.gameObject.SetActive(false);
#endif
            titleAiOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title AI Settings", "AI 陪伴",
                Vector2.zero, () => NavigateTitleSettings(OpenCompanionSettings), alignment: TextAnchor.MiddleCenter);
            titlePasswordOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title Password Input", "密码输入",
                Vector2.zero, () =>
                {
                    NavigateTitleSettings(() =>
                    {
                        titleOptionsMenu.SetActive(false);
                        titlePasswordPage.Show();
                    });
                }, alignment: TextAnchor.MiddleCenter);
            titleDebugMenuOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title Debug Menu", "调试菜单",
                new Vector2(0, -56), ShowTitleDebugMenu,
                alignment: TextAnchor.MiddleCenter);
            titleAboutOption = LovePlusOptionMenuItem.Create(content, uiFont, "Title About", "关于",
                new Vector2(0, -112), ShowTitleAboutPage,
                alignment: TextAnchor.MiddleCenter);
            RefreshTitleOptionsLayout();

            var back = LovePlusTexturedButton.CreateArced(titleOptionsMenu.transform, uiFont, "Title Options Back",
                "返回", Vector2.zero, arcOnRight: true, onClick: BackFromTitleOptions);
            var backRect = (RectTransform)back.transform;
            backRect.anchorMin = backRect.anchorMax = backRect.pivot = Vector2.zero;
            backRect.anchoredPosition = Vector2.zero;

            titlePasswordPage = LovePlusPasswordPage.Create(titleOptionsRoot.transform, uiFont,
                value => new LovePlusPasswordService(saveStore).Redeem(value), () => titleOptionsMenu.SetActive(true));
            titlePasswordPage.TryPageTransition = TryTitleSettingsTransition;
            settingsOverlay.TryTitlePageTransition = TryTitleSettingsTransition;
            titleOptionsRoot.SetActive(false);
        }

        private void ShowTitleOptions()
        {
            if (TryTitleSettingsTransition(ShowTitleOptions)) return;
            SetPrimaryPanelsInactiveCore(true, preserveTitlePresentation: true);
            EnsureTitleStoryBackground();
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            titlePasswordPage.Hide();
            RefreshTitleOptionsLayout();
            titleOptionsMenu.SetActive(true);
            titleOptionsRoot.SetActive(true);
            Debug.Log("LOVEPLUS_GAME_SETTINGS_OPENED: host=TitleOptionHome");
        }

        private void RefreshTitleOptionsLayout()
        {
            if (titleSoundDisplayOption == null || titleGraphicsOption == null || titlePasswordOption == null ||
                titleAiOption == null || titleDebugMenuOption == null || titleAboutOption == null)
                return;

            var showDebug = IsDebugModeEnabled;
            titleDebugMenuOption.gameObject.SetActive(showDebug);
            titleAiOption.gameObject.SetActive(companionOptions != null);
            var visible = new[] { titleSoundDisplayOption, titleGraphicsOption, titleAiOption, titlePasswordOption,
                titleDebugMenuOption, titleAboutOption }.Where(item => item.gameObject.activeSelf).ToArray();
            var spacing = visible.Length >= 6 ? 48f : showDebug ? 52f : 56f;
            for (var i = 0; i < visible.Length; i++)
            {
                var y = ((visible.Length - 1) * 0.5f - i) * spacing;
                ((RectTransform)visible[i].transform).anchoredPosition = new Vector2(0f, y);
            }
        }

        private void BackFromTitleOptions()
        {
            if (titlePasswordPage.IsVisible)
                titlePasswordPage.Back();
            else
                NavigateTitleSettings(ShowTitleMenu, returningToMainMenu: true);
        }

        private bool titleSettingsTransitionBusy, titleSettingsSwapping;
        private Coroutine titleSettingsTransition;
        private GameObject titleSettingsInputBlocker;
        private (RectTransform rect, Vector3 scale)[] titleSettingsMoving = Array.Empty<(RectTransform, Vector3)>();

        // Title settings, gallery and data management share one animated host.
        // Room settings keep their own navigation and never drive these strips.
        private bool TryTitleSettingsTransition(Action change)
        {
            if (titleSettingsSwapping || !Application.isPlaying || !isActiveAndEnabled) return false;
            NavigateTitleSettings(change);
            return true;
        }

        private void NavigateTitleSettings(Action change, bool returningToMainMenu = false)
        {
            if (titleSettingsTransitionBusy) return;
            titleSettingsTransitionBusy = true;
            titleSettingsTransition = StartCoroutine(AnimateTitleSettings(change, returningToMainMenu));
        }

        private bool TitleContentHostActive => titlePresentation != null && titleRoot != null &&
            titleRoot.activeInHierarchy && titlePresentation.StoryContentActive;

        private RectTransform[] TitleSettingsMotionTargets()
        {
            if (dataManagementUi?.IsVisible == true) return dataManagementUi.TitleMotionTargets;
            if (eventGalleryUi?.IsVisible == true) return eventGalleryUi.TitleMotionTargets;
            if (settingsOverlay.IsVisible) return settingsOverlay.TitleMotionTargets;
            if (titlePasswordPage.IsVisible) return new[] { (RectTransform)titlePasswordPage.Input.transform };
            var page = dateTravelDebugPage != null && dateTravelDebugPage.activeInHierarchy
                ? dateTravelDebugPage
                : travelDreamDebugPage != null && travelDreamDebugPage.activeInHierarchy
                    ? travelDreamDebugPage
                    : titleOptionsMenu.activeInHierarchy ? titleOptionsMenu : null;
            return page == null ? Array.Empty<RectTransform>() : page.GetComponentsInChildren<LovePlusOptionMenuItem>()
                .Select(item => (RectTransform)item.transform).ToArray();
        }

        private IEnumerator AnimateTitleSettings(Action change, bool returningToMainMenu)
        {
            if (titleSettingsInputBlocker == null)
                titleSettingsInputBlocker = CreateSolidPanel("Title Settings Transition Input", canvas.transform, Color.clear);
            titleSettingsInputBlocker.SetActive(true);
            titleSettingsInputBlocker.transform.SetAsLastSibling();
            try
            {
                var outgoing = TitleSettingsMotionTargets();
                if (outgoing.Length > 0 && TitleContentHostActive)
                {
                    titlePresentation.AnimateContentWhiteStrip(false);
                    yield return ScaleTitleSettings(outgoing, false);
                    // An external navigation can retire Title while the old
                    // content is closing. Never publish its stale destination.
                    if (!TitleContentHostActive) yield break;
                }
                titleSettingsSwapping = true;
                try { change(); }
                finally { titleSettingsSwapping = false; }
                // Keep the outgoing zero-width pose until it is retired. A
                // nested coroutine may resume its parent on the next frame.
                RestoreTitleSettingsScale();
                titleSettingsInputBlocker.transform.SetAsLastSibling();
                // A gallery confirmation may launch actual story/Dream/Capsule
                // playback. Its new presentation owns loading and input; do not
                // reopen the retired Title strip or rescale the playback page.
                if (titleRoot == null || !titleRoot.activeInHierarchy) yield break;
                if (!returningToMainMenu)
                {
                    if (!TitleContentHostActive) yield break;
                    titlePresentation.AnimateContentWhiteStrip(true);
                    yield return ScaleTitleSettings(TitleSettingsMotionTargets(), true);
                }
                else
                {
                    // ShowTitleMenu already owns the original menu Act06 and
                    // Hline Act02. Do not start either animation a second time.
                    while (titlePresentation.UsesOriginalUiTransitions &&
                        (!titlePresentation.OriginalMenuReady || !titlePresentation.ContentWhiteStripFinished))
                    {
                        if (titleRoot == null || !titleRoot.activeInHierarchy) yield break;
                        yield return null;
                    }
                }
            }
            finally
            {
                RestoreTitleSettingsScale();
                if (titleSettingsInputBlocker != null) titleSettingsInputBlocker.SetActive(false);
                titleSettingsTransitionBusy = false;
                titleSettingsTransition = null;
            }
        }

        private IEnumerator ScaleTitleSettings(RectTransform[] targets, bool opening)
        {
            titleSettingsMoving = targets.Where(rect => rect != null && rect.gameObject.activeInHierarchy)
                .Select(rect => (rect, rect.localScale)).ToArray();
            // Reuse the retail menu's Hermite ScaleX channel; Y, positions,
            // safe-area fitting and each button's press feedback remain intact.
            var act = titlePresentationPack?.menu?.button?.Act(opening ? 6 : 5);
            var channel = act?.sections.pai1.entries.Single(entry => entry.name == "Nul_Tit02_btn")
                .tags.Single(tag => tag.tag == "CLPA").entries.Single(entry => entry.target_name == "ScaleX");
            var ticks = 0f;
            while (true)
            {
                if (!TitleContentHostActive) yield break;
                var progress = Mathf.Clamp01(ticks / 12f);
                var frame = Mathf.Floor(((act?.sections.pai1.frame_size ?? 21) - 1) * progress);
                var width = channel != null ? LovePlusUiAnimationEvaluator.Evaluate(channel, frame)
                    : Mathf.SmoothStep(opening ? 0 : 1, opening ? 1 : 0, progress);
                foreach (var (rect, scale) in titleSettingsMoving)
                    if (rect != null) rect.localScale = new Vector3(scale.x * width, scale.y, scale.z);
                if (ticks >= 12f && titlePresentation.ContentWhiteStripFinished) break;
                yield return null;
                ticks += Mathf.Min(Time.unscaledDeltaTime, 1f / 15f) * 60f;
            }
        }

        private void RestoreTitleSettingsScale()
        {
            foreach (var (rect, scale) in titleSettingsMoving)
                if (rect != null) rect.localScale = scale;
            titleSettingsMoving = Array.Empty<(RectTransform, Vector3)>();
        }

        private void CancelTitleSettingsTransition()
        {
            if (titleSettingsSwapping) return;
            if (titleSettingsTransition != null) StopCoroutine(titleSettingsTransition);
            titleSettingsTransition = null;
            RestoreTitleSettingsScale();
            titleSettingsTransitionBusy = false;
            if (titleSettingsInputBlocker != null) titleSettingsInputBlocker.SetActive(false);
        }
    }
}
