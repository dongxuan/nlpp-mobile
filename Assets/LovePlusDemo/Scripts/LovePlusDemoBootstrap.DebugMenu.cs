using System;
using System.IO;
using LovePlus.Content;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusGameSettingsHost gameDebugHost;

        private void ShowTitleDebugMenu() => ShowGameDebugMenu(LovePlusGameSettingsHost.Title);

        private void ShowGameDebugMenu(LovePlusGameSettingsHost host)
        {
            if (!IsDebugModeEnabled) return;
            if (host == LovePlusGameSettingsHost.Title &&
                TryTitleSettingsTransition(() => ShowGameDebugMenu(host))) return;
            gameDebugHost = host;
            var realtimeTools = host == LovePlusGameSettingsHost.Title || !loverSettingsFromSkip;
            settingsOverlay?.ShowDebugMenu(host,
                host == LovePlusGameSettingsHost.Title ? null : RestoreLoverRoomMenuAfterOverlay,
                realtimeTools ? StartCameraTest : null, null,
                realtimeTools ? StartInteractionTest : null, ShowDateTravelDebugCategories, ShowWeatherDebugMenu,
                host == LovePlusGameSettingsHost.Title ? new[] { titleOptionsRoot } :
                    new[] { loverInventoryRoot, loverRoomPageHeader });
            if (host == LovePlusGameSettingsHost.Title)
                settingsOverlay?.ConfigureQuickStart(saveStore, storyModeContent, InvalidateTitleSaveSummaries);
            settingsOverlay?.ConfigureScriptBankEntry(OpenDebugScriptBank);
            settingsOverlay?.ConfigureTravelDreamEntry(ShowTravelDreamDebugMenu);
            if (host == LovePlusGameSettingsHost.Myroom && CanEditLoverDebugData)
                settingsOverlay?.ConfigureLoverDebugEntries(OpenDebugLoverClock, OpenDebugLoverPlayer);
            else
                settingsOverlay?.ConfigureLoverDebugEntries(ExplainRoomDebugEntry, ExplainRoomDebugEntry);
            RefreshDebugExtraResourcesToggle();

            void ExplainRoomDebugEntry() => settingsOverlay.ShowDebugMessage(
                "请读取要调试的恋人存档，在实时房间的「设置 → 调试菜单」里修改。");
        }

        private string ResolveDebugExtraContainerRoot()
        {
            if (!string.IsNullOrEmpty(LovePlusResources.MountedRoot) && Directory.Exists(LovePlusResources.MountedRoot))
                return LovePlusResources.MountedRoot;
            var romRoot = LovePlusResources.RomRoot;
            if (!string.IsNullOrEmpty(romRoot))
            {
                var parent = Path.GetDirectoryName(romRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) return parent;
            }
#if UNITY_EDITOR
            var editorResource = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource"));
            if (Directory.Exists(editorResource)) return editorResource;
#endif
            return null;
        }

        private void RefreshDebugExtraResourcesToggle()
        {
            var root = ResolveDebugExtraContainerRoot();
            if (string.IsNullOrEmpty(root))
            {
                settingsOverlay?.ConfigureExtraResourcesToggle(null, null);
                return;
            }
            var activeDir = Path.Combine(root, "extra");
            var disabledDir = Path.Combine(root, "extra.disabled");
            string label;
            if (Directory.Exists(activeDir)) label = "扩展资源 extra：开启";
            else if (Directory.Exists(disabledDir)) label = "扩展资源 extra：关闭";
            else label = "扩展资源 extra：未安装";
            settingsOverlay?.ConfigureExtraResourcesToggle(label, ToggleDebugExtraResources);
        }

        private void ToggleDebugExtraResources()
        {
            var root = ResolveDebugExtraContainerRoot();
            if (string.IsNullOrEmpty(root))
            {
                settingsOverlay?.ShowDebugMessage("当前未挂载外部资源目录，无法切换 extra。");
                return;
            }
            var activeDir = Path.Combine(root, "extra");
            var disabledDir = Path.Combine(root, "extra.disabled");
            var hasActive = Directory.Exists(activeDir);
            var hasDisabled = Directory.Exists(disabledDir);
            try
            {
                if (hasActive && hasDisabled)
                {
                    settingsOverlay?.ShowDebugMessage("同时存在 extra 与 extra.disabled 目录，请先手动清理其中一个。");
                    return;
                }
                if (hasActive)
                {
                    Directory.Move(activeDir, disabledDir);
                    RefreshDebugExtraResourcesToggle();
                    settingsOverlay?.ShowDebugMessage("已关闭扩展资源（extra → extra.disabled）。\n请重新启动应用使原版模式生效。");
                }
                else if (hasDisabled)
                {
                    Directory.Move(disabledDir, activeDir);
                    RefreshDebugExtraResourcesToggle();
                    settingsOverlay?.ShowDebugMessage("已开启扩展资源（extra.disabled → extra）。\n请重新启动应用使高清扩展资源生效。");
                }
                else
                {
                    settingsOverlay?.ShowDebugMessage("当前资源目录下没有 extra 或 extra.disabled 文件夹。");
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_DEBUG_EXTRA_TOGGLE_FAILED: " + error);
                settingsOverlay?.ShowDebugMessage("切换扩展资源失败：" + error.Message);
            }
        }

        private void ReturnToGameDebugMenu()
        {
            if (gameDebugHost == LovePlusGameSettingsHost.Title &&
                TryTitleSettingsTransition(ReturnToGameDebugMenu)) return;
            if (gameDebugHost == LovePlusGameSettingsHost.Title)
            {
                ShowTitleOptions();
                ShowTitleDebugMenu();
            }
            else
            {
                if (loverInventoryRoot == null || loverRoomShellRoot == null || !loverRoomShellRoot.activeInHierarchy)
                    ShowLoverSettingsMenu(loverSettingsFromSkip);
                ShowLoverRoomDebugMenu();
            }
        }

        private void ShowGameDebugMessage(string message)
        {
            if (gameDebugHost == LovePlusGameSettingsHost.Title &&
                TryTitleSettingsTransition(() => ShowGameDebugMessage(message))) return;
            if (gameDebugHost == LovePlusGameSettingsHost.Myroom)
            {
                if (loverInventoryRoot == null || loverRoomShellRoot == null || !loverRoomShellRoot.activeInHierarchy)
                    ShowLoverSettingsMenu(loverSettingsFromSkip);
                SettingsPopup().ShowMessage(message);
                return;
            }
            ReturnToGameDebugMenu();
            settingsOverlay.ShowDebugMessage(message);
        }
    }
}
