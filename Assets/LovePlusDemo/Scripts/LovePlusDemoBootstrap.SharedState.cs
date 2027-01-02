using System;
using LovePlus.Scenario;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private void ConfigureSharedStateOwners(ScenarioRuntime runtime, LovePlusProgressionState progression,
            LovePlusEventGalleryPlaybackContext gallery, int contextMode, byte replay, Action validateOwner)
        {
            if (gallery != null)
            {
                LovePlusSharedFlagProcessOwners.BindState(runtime, contextMode, replay, validateOwner, counterPresent: false);
                return;
            }
            var input = LovePlusSharedFlagProcessOwners.ForProgression(runtime, progression, contextMode, replay, validateOwner);
            // Developer previews can run with Replay=0. Retain day queries without a writable counter.
            if (activePlayMode is DemoPlayMode.SceneReplay or DemoPlayMode.ScriptBankReplay ||
                profilePreviewOnly || IsMyroomDebugTest || dateTravelDebugOriginal != null ||
                IsVoiceBlowDebugActive || travelDreamDebugOriginal != null || loverTravelSession?.IsDebugDirectScript == true)
                input.ClockStatistics = null;
            LovePlusSharedFlagProcessOwners.BindInputs(runtime, input);
        }
    }
}
