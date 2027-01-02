using System;
using LovePlus.Models;

namespace LovePlus.Scenario
{
    public interface IScenarioSkinshipLowerMotionSource
    {
        LovePlusNativeMotionRegionState ResolveSkinshipLowerMotion(uint storyGirl);
    }

    /// <summary>Temporary lower track of a Gently or Naughty interaction.
    /// The actor and its pre-contact selector belong to this task only.</summary>
    internal sealed class LovePlusSkinshipLowerMotion : IDisposable
    {
        private readonly LovePlusNativeMotionRegionState lower;
        private readonly int saved;
        private int previousSituation;

        internal LovePlusSkinshipLowerMotion(LovePlusNativeMotionRegionState lower, int saved)
        {
            this.lower = lower;
            this.saved = saved;
        }

        internal void Refresh(int situation)
        {
            // These are the shared controller's values, not the raw 215
            // values. Only the walking track has a running phase to preserve.
            if (situation == previousSituation || situation < 1 || situation > 4) return;
            previousSituation = situation;
            int selector = situation == 1 ? 0 : situation == 2 ? 1 : situation == 3 ? 3 : 2;
            lower.SelectSkinship(this, selector, false);
        }

        public void Dispose() => lower.SelectSkinship(this, saved, true);
    }
}
