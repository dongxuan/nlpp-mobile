using System;
using System.Collections.Generic;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private ScenarioHudWidgets loverHomeHud;
        private Text loverHomeActive;
        private LovePlusMyroomSaveDialog loverSaveDialog;
        private Transform loverHomeContent;
        private long loverHomeClockMinute = -1;
        private float loverHomeActionRefreshAt;
        private Transform loverHomeMenu;
        private LovePlusHomeActionPanel loverHomeActionPanel;
        private LovePlusMyroomButtonAnimator loverHomeCalendarButton;

        private void CreateLoverOriginalHome()
        {
            loverHomeRoot = CreateSolidPanel("Lover Home", canvas.transform, Color.clear);
            Stretch((RectTransform)loverHomeRoot.transform);
            var content = CreateRectObject("Lover Myroom Content", loverHomeRoot.transform);
            Stretch((RectTransform)content.transform);
            loverHomeContent = content.transform;
            // Phone adaptation: the entire rising group clips below the header,
            // rather than clipping the rows below a stationary schedule card.
            content.AddComponent<RectMask2D>().padding = new Vector4(0, ScenarioStatusBarHeight, 0, 44);
            var sdArea = CreateRectObject("Lover SD Activity Area", content.transform);
            loverHomeSdArea = (RectTransform)sdArea.transform;
            sdArea.AddComponent<RectMask2D>();
            var menu = CreateRectObject("Lover Main Menu", content.transform);
            SetRect((RectTransform)menu.transform, Vector2.zero, new Vector2(240, 400));
            loverHomeMenu = menu.transform;
            var currentAction = CreateRectObject("Current Action Panel", menu.transform);
            SetRect((RectTransform)currentAction.transform, new Vector2(0, 130), new Vector2(220, 44));
            loverHomeActionPanel = currentAction.AddComponent<LovePlusHomeActionPanel>();
            loverHomeActionPanel.Initialize(uiFont);
            loverHomeStatus = loverHomeActionPanel.Feedback;
            var rows = CreateRectObject("Lover Main Menu Rows", menu.transform);
            SetRect((RectTransform)rows.transform, Vector2.zero, new Vector2(240, 400));
            loverHomePrimaryBar = CreateLoverSharedMenuBar(rows.transform, 0, new Vector2(0, LoverHomeMainBarTopY),
                "日程", "main_icon_scdule_RGBA4_NEW", DispatchLoverHomePrimary);
            loverHomeMailBar = CreateLoverSharedMenuBar(rows.transform, 1, new Vector2(0, LoverHomeMainBarTopY - MyroomMainBarSpacing),
                "邮件", "main_icon_mail_RGBA4_NEW", ShowLoverNativeMail);
            loverHomeTelephoneBar = CreateLoverHomeTelephoneBar(rows.transform, new Vector2(0, LoverHomeMainBarTopY - 2 * MyroomMainBarSpacing));
            loverHomePrimaryBar.Animator.RegisterExitFollower((RectTransform)currentAction.transform);
            roomMenuTransition.RegisterInstantHide(sdArea);
            var compactRow = CreateRectObject("Lover Compact Menu Row", menu.transform);
            SetRect((RectTransform)compactRow.transform, new Vector2(0, -80), new Vector2(240, 38));
            loverHomeLplusButton = CreateLoverHomeSmallButton(compactRow.transform, "爱相随", new Vector2(-58, 0), StartLplusHome,
                "main_icon_love_RGBA4");
            loverSleepButton = CreateLoverHomeSmallButton(compactRow.transform, "睡觉", new Vector2(58, 0), StartLoverHomeSecondary,
                "common_icon_sleep");
            var grid = CreateRectObject("Lover Icon Grid", content.transform);
            SetBottomAnchoredRect((RectTransform)grid.transform, new Vector2(240, 96),
                ScenarioStatusBarHeight + LovePlusHomeMenuLayout.IconGridFooterPadding);
            content.AddComponent<LovePlusHomeMenuLayout>().Initialize((RectTransform)menu.transform, loverHomeSdArea, (RectTransform)grid.transform);
            var ids = new[] { 4, 5, 6, 7, 9, 11, 10, 8 };
            var icons = new[] { "calender", "web", "map", "MYdata", "option", "game", "album", "save" };
            Action[] actions = { ShowLoverCalendar, ShowLoverWeb, ShowLoverTownMap, OpenLoverTodo,
                OpenLoverGameSettings, ShowLoverMinigames, ShowLoverPhotoAlbum, () => loverSaveDialog.Show() };
            for (var i = 0; i < ids.Length; i++)
            {
                var selected = i;
                CreateRoomIconButton(grid.transform, $"main_pts_btn{ids[i]:00}_0", new Vector2(-83 + i % 4 * 55, i < 4 ? 24 : -24),
                    "common_icon_" + icons[i] + "_RGBA4", () =>
                    {
                        if (roomMenuTransition.IsPlaying) return;
                        if (ids[selected] != 8) RememberLoverHomeMenu();
                        PlayRoomMenuExit(actions[selected]);
                    });
            }
            loverHomeHud = new ScenarioHudWidgets();
            var top = CreateOriginalTopBar(loverHomeRoot.transform, loverHomeHud, "自　宅", out loverHomeLocationCaption, out _).gameObject;
            loverHomeDate = loverHomeHud.RealDateText;
            var footer = CreateOriginalStatusSurface(loverHomeRoot.transform, "Active Footer");
            loverHomeActive = AddText("Active", footer.transform, "", 12, Ink, Vector2.zero, new Vector2(220, 28), TextAnchor.MiddleCenter);
            phoneBadge = LovePlusCompanionPanel.RoomIcon(loverHomeActive.transform, () => OpenPhone(false));
            loverSaveDialog = gameObject.AddComponent<LovePlusMyroomSaveDialog>();
            loverSaveDialog.Initialize(loverHomeRoot.transform, uiFont, () => TrySavePersistentSession("lover-manual-save"),
                ShowTitle, PlayUiSoundEffect, content, top, footer);
            loverSaveDialog.UseSaveAndReturn(() => TrySaveStoryBoundary("lover-save-and-return", returnToTitle: true));
            loverSaveDialog.SaveWhileShowingProgress = SaveLoverRoomAsync;
            loverSaveDialog.UseWhiteSaveTransition(canvas);
            loverSaveDialog.Closed += RestoreLoverRoomMenuAfterOverlay;
        }

        private Button CreateLoverHomeSmallButton(Transform parent, string label, Vector2 at, Action action, string icon)
        {
            var button = LovePlusIconMenuItem.CreateCompact(parent, uiFont, "Lover " + label, label,
                LoadRoomMenuIcon(icon), at,
                () =>
                {
                    if (roomMenuTransition.IsPlaying || audioFrameDispatchPending) return;
                    PlayUiSoundEffect(0x0100031au);
                    RunAfterAudioFrame(action);
                }, width: 92);
            button.UseNativeDisabledTint();
            button.Label.fontSize = button.Label.resizeTextMaxSize = 11;
            button.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
            button.Label.verticalOverflow = VerticalWrapMode.Overflow;
            button.IconTransform.localScale = Vector3.one * .85f;
            button.gameObject.AddComponent<LovePlusHomeMenuNotification>().Initialize(button, null,
                PlayUiSoundEffect, () => !roomMenuTransition.IsPlaying);
            roomMenuTransition.RegisterInstantHide(button.gameObject);
            return button;
        }

        private RoomMenuBar CreateLoverSharedMenuBar(Transform parent, int id, Vector2 at,
            string label, string icon, Action action)
        {
            return CreateSharedRoomMenuBar(parent, id, at, label, icon, () =>
            {
                RememberLoverHomeMenu();
                int? help = id switch
                {
                    0 when loverHomePrimaryChoice == 0 => LoverScheduleHelp,
                    1 => LoverMailHelp,
                    2 => LoverTelephoneHelp,
                    _ => null
                };
                ShowRoomHelpOrContinue(loverHomeRoot, IsSkipHome ? null : help, () => PlayRoomMenuExit(action));
            });
        }

        private RoomMenuBar CreateSharedRoomMenuBar(Transform parent, int id, Vector2 at,
            string label, string icon, Action action)
        {
            var root = CreateRectObject($"Room Bar main_btn{id:00}", parent);
            SetRect((RectTransform)root.transform, at, new Vector2(240, MyroomMainBarHeight));
            void Confirm()
            {
                if (roomMenuTransition.IsPlaying || IsHomeGuideVisible) return;
                PlayUiSoundEffect(0x0100031au);
                action();
            }
            var item = LovePlusIconMenuItem.Create(root.transform, uiFont, "Shared Icon Menu", label,
                LoadRoomMenuIcon(icon), Vector2.zero, Confirm);
            SetRoomMenuLabel(item, label);
            item.IconTransform.localScale = Vector3.one * .85f;
            // The shared component owns input and press feedback. Only the
            // original collective departure acts still belong to this wrapper.
            var animator = root.AddComponent<LovePlusMyroomButtonAnimator>();
            animator.Initialize($"main_pts_btn{id:00}_0_tag", Confirm, useCollectiveExit: true, animateAvailability: false);
            animator.RegisterPane($"main_anm_btn{id:00}_0", (RectTransform)item.transform, null);
            roomMenuTransition.RegisterMainBar(animator);
            var notification = item.gameObject.AddComponent<LovePlusHomeMenuNotification>();
            notification.Initialize(item, id == 0 ? null : $"main_pts_btn{id:00}_0_tag",
                PlayUiSoundEffect, () => !roomMenuTransition.IsPlaying);
            item.UseNativeDisabledTint();
            return new RoomMenuBar { Animator = animator, SharedItem = item, Notification = notification };
        }

        private static void SetRoomMenuLabel(LovePlusIconMenuItem item, string label)
        {
            item.Label.fontSize = item.Label.resizeTextMaxSize = 14;
            var rect = item.Label.rectTransform;
            rect.offsetMin = new Vector2(0, rect.offsetMin.y);
            rect.offsetMax = new Vector2(0, rect.offsetMax.y);
            item.Label.text = label == "日程" ? "日 程" : label == "邮件" ? "邮 件" : label == "电话" ? "电 话" : label;
        }

        private static Texture2D LoadRoomMenuIcon(string nativeName)
        {
            var artwork = nativeName switch
            {
                "main_icon_scdule_RGBA4_NEW" => "Schedule",
                "main_icon_mail_RGBA4_NEW" => "Mail",
                "main_icon_tel_RGBA4_NEW" => "Telephone",
                "main_icon_love_RGBA4" => "Love",
                "main_icon_special_top_RGBA4" => "Youth",
                "common_icon_sleep" => "Sleep",
                "common_icon_trip" => "Trip",
                "common_icon_date" => "Date",
                _ => null
            };
            var texture = artwork == null ? null : LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/MyroomIcons/" + artwork);
            if (texture == null && artwork != null)
                texture = LovePlusResources.Load<Texture2D>("LovePlusDemo/HighDefinition/UI/MyroomIcons/" + artwork);
            texture ??= LovePlusResources.Load<Texture2D>("LovePlusDemo/HighDefinition/UI/Myroom/" + nativeName);
            texture ??= LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Myroom/" + nativeName);
            if (texture == null && nativeName == "main_icon_special_top_RGBA4")
                texture = LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Components/SpecialHeart");
            return texture;
        }

        private void OpenLoverTodo()
        {
            HideLoverHome();
            EnsureLoverRoomShell();
            todoRoot.GetComponent<Image>().color = Color.clear;
            todoUi.ShowMainMenu();
        }

        private void OpenLoverGameSettings()
        {
            ShowLoverSettingsMenu(IsSkipHome);
        }

        private void RequestLoverSkip()
        {
            //31ba9c option row5 -> selection19 ->4d95cc task52. The
            //existing portrait settings combine the original nested options.
            loverSaveDialog.ShowConfirmation("进入 Skip 模式吗？\n行动结果在返回恋人生活时保存。", ShowLoverSkip);
        }

        private void RefreshLoverUiClock(ScenarioHudWidgets hud, DateTime time)
        {
            RestoreSkipDateHudStyle(hud);
            hud.SeasonBadge.SetMonth(time.Month);
            hud.ModeBadge.SetModeLabel("RT");
            UpdateHudBadgeDebugInteractivity(hud, isLoverHomeHud: ReferenceEquals(hud, loverHomeHud), IsDebugModeEnabled);
            hud.RealDateText.gameObject.SetActive(true);
            SetRect(hud.RealDateText.rectTransform, new Vector2(-34f, ScenarioTopBarHeight * .5f - 8f), new Vector2(68f, 16f));
            hud.RealDateText.alignment = TextAnchor.MiddleLeft;
            hud.RealDateText.fontSize = 10;
            hud.RealDateText.horizontalOverflow = HorizontalWrapMode.Overflow;
            hud.RealDateText.text = $"{time.Day}日（<color=#E86F78>{"日一二三四五六"[(int)time.DayOfWeek]}</color>）";
            var hour = time.Hour % 12;
            if (hud.RealTimeText != null)
            {
                hud.RealTimeText.gameObject.SetActive(true);
                SetRect(hud.RealTimeText.rectTransform, new Vector2(49f, ScenarioTopBarHeight * .5f - 8f), new Vector2(64f, 16f));
                hud.RealTimeText.alignment = TextAnchor.MiddleRight;
                hud.RealTimeText.fontSize = 10;
                hud.RealTimeText.horizontalOverflow = HorizontalWrapMode.Overflow;
                hud.RealTimeText.text = $"{(time.Hour < 12 ? "AM" : "PM")} {hour:00}:{time.Minute:00}";
            }
        }

        private RoomMenuBar CreateLoverHomeTelephoneBar(Transform parent, Vector2 position)
        {
            return CreateLoverSharedMenuBar(parent, 2, position, "电话", "main_icon_tel_RGBA4_NEW", OpenLoverHomeTelephone);
        }

        private void RefreshLoverHomePresentation(bool resumeFromBrowsing = false)
        {
            loverHomeContent.GetComponent<LovePlusHomeMenuLayout>().SetSkipMode(false);
            loverHomeSdArea.gameObject.SetActive(true);
            loverHomeActive.gameObject.SetActive(true);
            phoneBadge.transform.parent.gameObject.SetActive(companionOptions?.Enabled == true && !IsMyroomDebugTest && !profilePreviewOnly && dateTravelDebugOriginal == null);
            loverHomeActionPanel.gameObject.SetActive(true);
            if (loverHomeCalendarButton == null)
            {
                foreach (var button in loverHomeContent.GetComponentsInChildren<LovePlusMyroomButtonAnimator>(true))
                    if (button.name == "Room Icon btn04") { loverHomeCalendarButton = button; break; }
            }
            if (loverHomeCalendarButton != null) loverHomeCalendarButton.Interactable = true;
            var time = storyModeSession.LoverCurrentDay?.ObservedAt ?? DateTime.Now;
            RefreshLoverUiClock(loverHomeHud, time);
            var active = persistentSession.Progression.PlayerActive;
            loverHomeActive.text = FormatLoverHomeActive(active.Effective, active.Maximum);
            if (!resumeFromBrowsing || loverHomeSecondaryChoice < 0)
                RefreshLoverHomeSecondary(time);
            RefreshLoverHomeNativeAvailability(time);
            RefreshLoverHomeNewMarkers();
            RefreshRoomBackground();
        }

        private void UpdateLoverHomeClock()
        {
            if (loverHomeRoot == null || !loverHomeRoot.activeInHierarchy || loverHomeHud == null ||
                roomMenuTransition.IsPlaying || loverSaveDialog?.Stage == LovePlusMyroomSaveDialogStage.Saving ||
                questRewardOverlay?.activeInHierarchy == true ||
                loverTravelSession != null || loverTravelTransitioning) return;
            if (skipSession != null) return;
            var now = LoverLocalNow;
            if (Time.unscaledTime >= loverHomeActionRefreshAt)
            {
                loverHomeActionRefreshAt = Time.unscaledTime + 1;
                RefreshLoverHomeCurrentAction(now);
            }
            var minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (minute == loverHomeClockMinute) return;
            loverHomeClockMinute = minute;
            RefreshLoverUiClock(loverHomeHud, now);
            var wasAvailable = loverHomeNativeActionsAvailable;
            PollLoverHomeEconomyClock();
            if (loverHomeNativeActionsAvailable && !applicationPaused && !profilePreviewOnly &&
                !scenarioSessionActive && startupSequence?.IsLoading != true &&
                loverSaveDialog?.IsVisible != true && settingsOverlay?.IsVisible != true)
                RefreshLoverHomeClockDeliveries(now, deliverMail: !wasAvailable);
            RefreshLoverHomeCurrentAction(now);
            RefreshLoverHomeSecondary(now, true);
            RefreshLoverHomeNativeAvailability(now);
            RefreshRoomBackground();
            if (!wasAvailable && loverHomeNativeActionsAvailable) ContinueLoverHome(null);
        }

        private void PollLoverHomeEconomyClock()
        {
            // The original Home timer delivers recovery while the room is
            // idle. Menu/scene return uses the same observed-clock catch-up.
            if (skipSession != null || applicationPaused || profilePreviewOnly ||
                storyModeSession?.StoryMode.Phase != LovePlusStoryModePhase.LoverHome ||
                persistentSession.HasScheduledEventCheckpoint || LovePlusFriendTimeFlags.IsClockFrozen(persistentSession.ScenarioState) ||
                scenarioSessionActive || startupSequence?.IsLoading == true ||
                loverSaveDialog?.IsVisible == true || settingsOverlay?.IsVisible == true ||
                IsLoverIncomingTelephoneRinging || loverIncomingTelephoneTransaction != null ||
                loverTelephoneTransaction != null || loverInvitationTransaction != null ||
                loverCancellationTransaction != null || loverDateSession != null || callingDateSession != null) return;
            try
            {
                ObserveLoverHomeClock();
                loverHomeNativeActionsAvailable = true;
                var active = persistentSession.Progression.PlayerActive;
                if (active != null) loverHomeActive.text = FormatLoverHomeActive(active.Effective, active.Maximum);
            }
            catch (Exception exception)
            {
                loverHomeNativeActionsAvailable = false;
                Debug.LogWarning("LOVEPLUS_LOVER_CLOCK_RETRY: " + exception);
            }
        }

        private static string FormatLoverHomeActive(int current, int maximum) =>
            $"行动点数： <color=#359ED6>{current}</color>/{maximum}";

        private void RefreshLoverHomeNewMarkers()
        {
            // 6d0af4: these are original persisted notification owners, not
            // a blanket first-visit decoration on every enabled menu.
            SetLoverNew("Room Bar main_btn01", persistentSession.Progression.FriendMode.Communications.UnreadCount > 0);
            var web = new LovePlusLocalWebReadState(persistentSession.ScenarioState);
            web.Refresh(storyModeSession.LoverCurrentDay?.Date ?? DateTime.Now.Date);
            SetLoverNew("Room Icon btn05", web.IsNew(0) == true || web.IsNew(1) == true ||
                web.IsNew(2) == true || web.IsNew(3) == true);
            var map = new LovePlusLoverTownMap(persistentSession.ScenarioState);
            var newPlace = false;
            for (var area = 0; area < 7; area++) newPlace |= map.AreaHasNewPlaces(area);
            SetLoverNew("Room Icon btn06", newPlace);
            SetLoverNew("Room Icon btn04", persistentSession.ScenarioState.ReadBitFlag(0x04000695) != 0);
            SetLoverNew("Room Icon btn07", todoUi?.HasNewMyData == true);
            SetLoverNew("Room Icon btn11", persistentSession.ScenarioState.ReadBitFlag(0x04000692) != 0 ||
                persistentSession.ScenarioState.ReadBitFlag(0x04000693) != 0 || persistentSession.ScenarioState.ReadBitFlag(0x04000694) != 0);
        }

        private readonly Dictionary<(Transform content, string name), Transform> roomNewHostCache =
            new Dictionary<(Transform content, string name), Transform>();

        private void SetLoverNew(string name, bool visible) => SetRoomNew(loverHomeContent, name, visible);

        private void SetRoomNew(Transform content, string name, bool visible)
        {
            if (content == null) return;
            var cacheKey = (content, name);
            if (!roomNewHostCache.TryGetValue(cacheKey, out var host) || host == null)
            {
                host = null;
                foreach (var item in content.GetComponentsInChildren<Transform>(true))
                    if (item.name == name) { host = item; break; }
                if (host == null) return;
                roomNewHostCache[cacheKey] = host;
            }
            var shared = host.GetComponentInChildren<LovePlusHomeMenuNotification>(true);
            if (shared != null)
            {
                shared.Attention = visible;
                return;
            }
            var marker = host.Find("NEW");
            if (marker == null)
            {
                var badge = AddImage("NEW", host, "LovePlusDemo/UI/Myroom/common_icon_new_RGBA4",
                    new Vector2(0, MyroomIconButtonSize * .5f + 1), new Vector2(25, 12));
                badge.raycastTarget = false;
                marker = badge.transform;
            }
            if (marker.gameObject.activeSelf != visible) marker.gameObject.SetActive(visible);
        }
    }
}
