using System;

namespace LovePlus.Scenario
{
    /// <summary>57893c's manager+6c/+68 tasks D3/D4. These are independent
    /// of D5/D6 and Renewal+7c. Empty slots have no retirement side effect.</summary>
    public sealed class LovePlusNaughtySkinshipTaskSlots
    {
        private IDisposable first, second;
        private bool retiring;
        // The live session owns the input slot. A visual track can accompany it
        // without replacing its wait or input cleanup.
        private LovePlusSkinshipLowerMotion lowerMotion;
        private byte lowerMode;
        internal bool Occupied => lowerMotion != null || first != null || second != null;

        internal void BindLowerMotion(byte mode, LovePlusSkinshipLowerMotion task)
        {
            lowerMode = mode;
            lowerMotion = task;
        }

        internal void RefreshLowerMotion(byte mode, int situation)
        {
            if (mode == lowerMode) lowerMotion?.Refresh(situation);
        }

        public void BindFirst(IDisposable task) => Bind(ref first, task);
        public void BindSecond(IDisposable task) => Bind(ref second, task);
        private static void Bind(ref IDisposable slot, IDisposable task)
        {
            if (task == null) throw new ArgumentNullException(nameof(task));
            if (slot != null) throw new InvalidOperationException("The original NaughtySkinship task slot is occupied.");
            slot = task;
        }
        public void Retire()
        {
            if (retiring) return;
            var motion = lowerMotion;
            lowerMotion = null;
            try { motion?.Dispose(); }
            finally { RetireControllers(); }
        }

        internal void RetireControllers()
        {
            if (retiring) return;
            retiring = true;
            try
            {
                try { Release(ref first); }
                finally { Release(ref second); }
            }
            finally { retiring = false; }
        }

        private static void Release(ref IDisposable slot)
        {
            try { slot?.Dispose(); }
            finally { slot = null; }
        }
    }
}
