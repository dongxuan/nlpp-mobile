using System;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private bool loverSettingsFromSkip;
        private Texture2D roomWallpaperTexture;
        private Sprite roomWallpaperSprite;
        private bool roomWallpaperLoaded;
        private LovePlusRoomWallpaperStore RoomWallpaper => new LovePlusRoomWallpaperStore(gallerySaveRoot);

        private void ShowLoverSettingsMenu(bool fromSkip)
        {
            loverSettingsFromSkip = fromSkip;
            if (skipRoot != null) skipRoot.SetActive(false);
            StopLoverInventoryUi();
            loverInventoryRoot = CreateLoverRoomPage("Lover Settings Menu", "选项菜单");
            var entries = new System.Collections.Generic.List<(string Name, string Label, Action Handler, bool UseRoomSound)>
            {
                ("Wallpaper Settings", "壁纸设置", ShowLoverWallpaperMenu, true),
                ("Sound Display Settings", "声音显示", () =>
                {
                    settingsOverlay?.Show(LovePlusGameSettingsHost.Myroom, () => { RestoreLoverRoomMenuAfterOverlay(); },
                        loverInventoryRoot, loverRoomPageHeader);
                }, true),
#if UNITY_ANDROID || UNITY_EDITOR
                ("Graphics Settings", "画质设置", () =>
                    settingsOverlay?.ShowGraphics(LovePlusGameSettingsHost.Myroom, () => RestoreLoverRoomMenuAfterOverlay(),
                        loverInventoryRoot, loverRoomPageHeader), true),
#endif
                ("Lover Mode Switch", fromSkip ? "实时模式" : "跳过模式", ConfirmLoverModeSwitch, true)
            };
            if (!fromSkip)
                entries.Add(("Lover Time Settings", "时间设置", ShowLoverTimeSettings, true));
            if (IsDebugModeEnabled)
                entries.Add(("Lover UI Debug Settings", "调试菜单", ShowLoverRoomDebugMenu, false));
            entries.Add(("Lover About Settings", "关于", ShowLoverAboutPage, true));

            var rowsContainer = (RectTransform)CreateRectObject("Lover Settings Rows", loverInventoryRoot.transform).transform;
            Stretch(rowsContainer);
            var count = entries.Count;
            for (var i = 0; i < count; i++)
            {
                var entry = entries[i];
                if (entry.UseRoomSound)
                    RoomSettingsRow(entry.Name, entry.Label, i, count, entry.Handler, rowsContainer);
                else
                    SettingsRow(entry.Name, entry.Label, i, count, entry.Handler, rowsContainer);
            }
            if (count >= 6)
            {
                var requiredHeight = count * LovePlusOptionMenuItem.PatternedRowSpacing;
                rowsContainer.gameObject.AddComponent<DebugFormResponsiveFit>()
                    .Bind((RectTransform)loverInventoryRoot.transform, rowsContainer, requiredHeight);
            }
            var back = LovePlusMyroomBackButton.Create(loverInventoryRoot.transform, uiFont, () =>
            {
                if (loverInventoryRoot != null && LovePlusMenuSlide.IsPlaying(loverInventoryRoot.transform)) return;
                PlayUiSoundEffect(0x0100031bu);
                LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverInventoryRoot.transform, () =>
                {
                    StopLoverInventoryUi();
                    if (loverSettingsFromSkip && skipSession != null) { loverRoomShellRoot?.SetActive(false); RenderSkipDay(); }
                    else ReturnToLoverHome();
                });
            });
            BindRoomSubmenuPressSound(back);
        }
        private Button RoomSettingsRow(string name, string label, int index, int count, Action action, Transform parent = null)
        {
            var button = LovePlusOptionMenuItem.CreatePatterned(parent ?? loverInventoryRoot.transform, uiFont, name, label,
                LovePlusOptionMenuItem.PatternedRowPosition(index, count), () =>
                {
                    if (loverInventoryRoot != null && LovePlusMenuSlide.IsPlaying(loverInventoryRoot.transform)) return;
                    PlayUiSoundEffect(0x0100031au);
                    LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverInventoryRoot.transform, action);
                });
            BindRoomSubmenuPressSound(button);
            return button;
        }

        private Button SettingsRow(string name, string label, int index, int count, Action action, Transform parent = null) =>
            LovePlusOptionMenuItem.CreatePatterned(parent ?? loverInventoryRoot.transform, uiFont, name, label,
                LovePlusOptionMenuItem.PatternedRowPosition(index, count),
                () => LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverInventoryRoot.transform, action));

        private void ShowLoverRoomDebugMenu() => ShowGameDebugMenu(LovePlusGameSettingsHost.Myroom);

        private LovePlusMyroomSaveDialog SettingsPopup()
        {
            var popup = loverInventoryRoot.GetComponent<LovePlusMyroomSaveDialog>();
            if (popup == null)
            {
                popup = loverInventoryRoot.AddComponent<LovePlusMyroomSaveDialog>();
                popup.Initialize(loverInventoryRoot.transform, uiFont, () => false, null, PlayUiSoundEffect);
            }
            return popup;
        }
        private void ConfirmLoverModeSwitch()
        {
            var fromSkip = loverSettingsFromSkip;
            var page = loverInventoryRoot;
            var session = persistentSession;
            var prompt = fromSkip
                ? (skipSession?.Appointments?.HasDate == true
                    ? "切换到实时模式吗？\n跳过模式中未赴约的临时预约将被清空。"
                    : "切换到实时模式吗？")
                : "切换到跳过模式吗？";
            SettingsPopup().ShowDecision(prompt, () =>
            {
                PlayLoverSettingsTransition(page, session, () =>
                {
                    if (fromSkip) ReturnSkipToHome();
                    else ShowLoverSkip();
                });
            });
        }

        private void PlayLoverSettingsTransition(GameObject page, LovePlusPersistentSession owner, Action apply)
        {
            var transition = LovePlusScreenTransition.ForCanvas(canvas);
            transition.Play(() =>
            {
                if (page != null && page.activeInHierarchy && ReferenceEquals(loverInventoryRoot, page) &&
                    ReferenceEquals(persistentSession, owner)) apply();
            });
        }
        private void ShowLoverWallpaperMenu()
        {
            StopLoverInventoryUi(); loverInventoryRoot = CreateLoverRoomPage("Wallpaper Settings Menu", "壁纸设置");
            RoomSettingsRow("Wallpaper Pictures", "壁纸图片", 0, 3, () => OpenLoverWallpaperPicker(true));
            RoomSettingsRow("Album Pictures", "相册图片", 1, 3, () => OpenLoverWallpaperPicker(false));
            RoomSettingsRow("Remove Wallpaper", "删除壁纸", 2, 3, () =>
            {
                SettingsPopup().ShowDecision("是否删除房间的壁纸？", () =>
                {
                    try { RoomWallpaper.Delete(); InvalidateRoomWallpaper(); RefreshRoomBackground(); ShowLoverWallpaperMenu(); }
                    catch (Exception error) { SettingsPopup().ShowMessage("壁纸未能删除：" + error.Message); }
                }, warning: true);
            }).interactable = RoomWallpaper.HasWallpaper;
            var back = LovePlusMyroomBackButton.Create(loverInventoryRoot.transform, uiFont, () =>
            {
                PlayUiSoundEffect(0x0100031bu);
                ShowLoverSettingsMenu(loverSettingsFromSkip);
            });
            BindRoomSubmenuPressSound(back);
        }
        private void OpenLoverWallpaperPicker(bool standard)
        {
            StopLoverInventoryUi(); albumWallpaperPicker = true; albumWallpaperStandard = standard;
            albumFilter = LovePlusPhotoAlbumFilter.All;
            ShowLoverPhotoAlbumPage(0);
        }
        private void SetRoomWallpaper(Texture2D texture)
        {
            if (texture == null) throw new InvalidOperationException("照片尚未载入。");
            RoomWallpaper.Save(texture.EncodeToPNG());
            InvalidateRoomWallpaper(); RefreshRoomBackground();
        }
        private void InvalidateRoomWallpaper()
        {
            foreach (var backdrop in roomBackdrops) if (backdrop.Image != null && backdrop.Image.sprite == roomWallpaperSprite) backdrop.Image.sprite = null;
            if (roomWallpaperSprite != null) { if (Application.isPlaying) Destroy(roomWallpaperSprite); else DestroyImmediate(roomWallpaperSprite); }
            if (roomWallpaperTexture != null) ReleaseAlbumTexture(roomWallpaperTexture);
            roomWallpaperTexture = null; roomWallpaperSprite = null; roomWallpaperLoaded = false; roomBackgroundResourcePath = null;
        }
        private bool TryApplyRoomWallpaper()
        {
            if (persistentSession?.Progression?.LoverMode?.IsActive != true || persistentSession.Progression.IsRetrospectActive == true || string.IsNullOrWhiteSpace(gallerySaveRoot)) return false;
            if (!roomWallpaperLoaded)
            {
                roomWallpaperLoaded = true;
                try
                {
                    var bytes = RoomWallpaper.Read();
                    if (bytes == null) return false;
                    roomWallpaperTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!roomWallpaperTexture.LoadImage(bytes)) throw new System.IO.IOException("壁纸图像无法读取。");
                    roomWallpaperSprite = Sprite.Create(roomWallpaperTexture, new Rect(0, 0, roomWallpaperTexture.width, roomWallpaperTexture.height), new Vector2(.5f, .5f));
                }
                catch (Exception error) { InvalidateRoomWallpaper(); roomWallpaperLoaded = true; Debug.LogWarning("LOVEPLUS_WALLPAPER: " + error.Message); }
            }
            if (roomWallpaperSprite == null) return false;
            foreach (var backdrop in roomBackdrops)
            {
                backdrop.Rect.localEulerAngles = Vector3.zero; backdrop.Image.sprite = roomWallpaperSprite;
                backdrop.Image.color = Color.white; backdrop.Image.enabled = true; ResizeRoomBackgroundToClip(backdrop);
            }
            return true;
        }
        private void ShowLoverTimeSettings()
        {
            if (skipSession != null) return;
            StopLoverInventoryUi();
            var page = loverInventoryRoot = CreateLoverRoomPage("Lover Time Settings", "时间设置");
            var owner = persistentSession;
            var now = storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
            var timeView = page.AddComponent<LovePlusLoverTimeSettingsView>();
            void Apply(TimeSpan? advance) => PlayLoverSettingsTransition(page, owner, () =>
            {
                var syncing = !advance.HasValue;
                try
                {
                    EnsureLoverHomeFashion();
                    var device = LoverDeviceNow;
                    if (syncing) storyModeSession.SynchronizeLoverClock(device, loverHomeFashion, CreateLoverActionPicker(device));
                    else
                    {
                        var offset = LovePlusLoverClockSynchronizationState.ReadOffset(owner.ScenarioState) + advance.Value;
                        var target = device + offset;
                        storyModeSession.ObserveLoverClock(target, CreateLoverActionPicker(target), loverHomeFashion, applicationClock, offset);
                    }
                    timeView.ShowAppliedClock(storyModeSession.LoverCurrentDay.ObservedAt.Value);
                    PublishLoverHomeFashion();
                    if (syncing) SettingsPopup().ShowMessage("时间已同步。");
                }
                catch (Exception error)
                {
                    SettingsPopup().ShowMessage(syncing ? "时间未能同步。" : "时间未能调整。");
                    Debug.LogWarning("LOVEPLUS_SETTINGS_CLOCK: " + error);
                }
            });
            timeView.Initialize(uiFont, now, advance => Apply(advance), () =>
            {
                var target = LoverDeviceNow;
                var current = storyModeSession?.LoverCurrentDay?.ObservedAt;
                if (current.HasValue && current.Value.Ticks / TimeSpan.TicksPerMinute == target.Ticks / TimeSpan.TicksPerMinute &&
                    LovePlusLoverClockSynchronizationState.ReadOffset(owner.ScenarioState) == TimeSpan.Zero)
                {
                    SettingsPopup().ShowMessage("已与手机系统时间相同。\n时间不会更改。");
                    return;
                }
                SettingsPopup().ShowDecision("与手机系统时间同步吗？\n跨日同步会清除约定，向过去同步会清理之后的日记。", () => Apply(null));
            }, () => ShowLoverSettingsMenu(false), PlayUiSoundEffect);
            SettingsPopup().ShowMessage("可查看游戏中的时间，或与手机系统时间同步。\n\n更改时间前，请仔细阅读注意事项。");
        }
    }
}
