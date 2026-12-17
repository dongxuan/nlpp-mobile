using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private void ShowLoverMinigames()
        {
            StopLoverInventoryUi();
            HideLoverHome();
            loverInventoryRoot = CreateLoverRoomPage("Lover Minigames", "小游戏");
            var games = LovePlusLoverMiniGameMenu.Read(persistentSession.ScenarioState, out _);
            var names = new[] { "对战方块", "兵蜂", "功夫" };
            for (var index = 0; index < games.Count; index++)
            {
                var kind = games[index];
                var gameName = names[kind];
                var position = LovePlusOptionMenuItem.PatternedRowPosition(index, games.Count);
                var button = LovePlusOptionMenuItem.CreatePatterned(loverInventoryRoot.transform, uiFont,
                    "Minigame " + kind, gameName, position, () =>
                    {
                        if (loverInventoryRoot != null && LovePlusMenuSlide.IsPlaying(loverInventoryRoot.transform)) return;
                        PlayUiSoundEffect(0x0100031au);
                        if (kind == 0)
                        {
                            var host = new GameObject("Prism Duel");
                            host.transform.SetParent(loverInventoryRoot.transform, false);
                            host.AddComponent<Experiments.PrismMobileHost>().Open(canvas, uiFont, audioPresentation,
                                new Vector3(gameSettings?.BgmVolume ?? 1f, gameSettings?.SoundEffectVolume ?? 1f, gameSettings?.VoiceVolume ?? 1f));
                            return;
                        }
                        ShowLoverMinigameUnavailableDialog(gameName);
                    });
                BindRoomSubmenuPressSound(button);
                if (persistentSession.ScenarioState.ReadBitFlag(LovePlusLoverMiniGameMenu.NewFlag(kind)) != 0)
                    AddText("New", button.transform, "NEW", 10, new Color(.9f, .3f, .45f), new Vector2(92, 16), new Vector2(36, 16), TextAnchor.MiddleCenter);
            }
            // Original32f378 clears all three NEW flags upon presenting the list.
            var clearedAny = false;
            for (var kind = 0; kind < 3; kind++)
            {
                if (persistentSession.ScenarioState.ReadBitFlag(LovePlusLoverMiniGameMenu.NewFlag(kind)) != 0) clearedAny = true;
                persistentSession.ScenarioState.WriteBitFlag(LovePlusLoverMiniGameMenu.NewFlag(kind), 0);
            }
            if (clearedAny) MarkBrowsingViewFlagDirty("minigames-viewed");
            var back = LovePlusMyroomBackButton.Create(loverInventoryRoot.transform, uiFont, () =>
            {
                if (loverInventoryRoot != null && LovePlusMenuSlide.IsPlaying(loverInventoryRoot.transform)) return;
                PlayUiSoundEffect(0x0100031bu);
                LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverInventoryRoot.transform, () =>
                {
                    StopLoverInventoryUi();
                    ReturnToLoverHome();
                });
            });
            BindRoomSubmenuPressSound(back);
        }

        private void ShowLoverMinigameUnavailableDialog(string gameName)
        {
            if (loverInventoryRoot == null) return;
            var existing = loverInventoryRoot.transform.Find("Minigame Notice Overlay");
            if (existing != null) Destroy(existing.gameObject);
            var overlay = CreateSolidPanel("Minigame Notice Overlay", loverInventoryRoot.transform, new Color(0f, 0f, 0f, 0.35f));
            var dialog = LovePlusInformationDialog.Create(overlay.transform, uiFont, "Minigame Notice Dialog", Vector2.zero);
            dialog.ShowAcknowledgement("「" + gameName + "」小游戏暂未开放。", () =>
            {
                PlayUiSoundEffect(0x0100031au);
                if (overlay != null) Destroy(overlay);
            });
            overlay.transform.SetAsLastSibling();
        }

        private void BindRoomSubmenuPressSound(Button button) =>
            LovePlusButtonPressSound.Bind(button, () => PlayUiSoundEffect(0x01000319u));
    }
}
