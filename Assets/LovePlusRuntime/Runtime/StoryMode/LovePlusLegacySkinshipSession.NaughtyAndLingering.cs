using System;

namespace LovePlus.Scenario
{
    public sealed partial class LovePlusLegacySkinshipSession
    {
        private sealed class NaughtyTaskSlotHandle : IDisposable
        {
            private readonly LovePlusLegacySkinshipSession owner;
            private readonly byte mode;
            private bool disposed;

            public NaughtyTaskSlotHandle(LovePlusLegacySkinshipSession owner, byte mode)
            {
                this.owner = owner;
                this.mode = mode;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                owner.OnNaughtySlotRetired(mode);
            }
        }

        private byte naughtyTask;
        private bool naughtyStartupQueued;
        private bool naughtyWaitPending;
        private int naughtyTouchCount;
        private long naughtyDeadline;
        private bool lingeringWaitActive;
        private long lingeringDeadline;
        private ScenarioAsyncTicket naughtyTicket;

        /// <summary>
        /// Fired when native 217 (skspFirst) or 218 (skspWait) re-arms D2 lingering ordinary dialogue touch
        /// after a quick kiss / naughty interrupt in [tka]912.
        /// </summary>
        public event Action LingeringDialogueReenableRequested;

        public bool IsNaughtyActive => naughtyTask != 0 || naughtyStartupQueued;
        public bool IsLingeringActive => lingeringWaitActive;
        public int NaughtyTouchCount => naughtyTouchCount;

        private void ConfigureNaughtyAndLingeringCommands(NativeCommandRegistry commands)
        {
            // 217 skspFirst (0x578b10): resets idle StartMode=1 and wakes D2 ordinary input.
            RegisterCommand(commands, 217, _ => ExecuteSkspFirst());

            // 218 skspWait (0x578990 + 0x3ec80c -> 0x578b84): re-arms D2 lingering touch input and
            // coordinates optional cmdAllWait lingering window.
            RegisterCommand(commands, 218, _ => ExecuteSkspWait());

            // 219 skspGetStatus (0x579218 -> 0x558964): reads child+0xf1 (SkinshipPhase).
            RegisterCommand(commands, 219, _ => ScenarioCommandResult.Completed(State.SkinshipPhase));

            // 220 skspCheckTouchFinish (0x57a3c0): Mode 1 -> +0x104 == 0x19 (25), Mode 2 -> +0x105 == 0x24 (36).
            RegisterCommand(commands, 220, _ => ScenarioCommandResult.Completed(State.CheckNaughtyTouchFinished() ? 1u : 0u));

            // 235 skspGetResult (0x579204 -> 0x5595c8): reads child+0xf4 (Success).
            RegisterCommand(commands, 235, _ => ScenarioCommandResult.Completed(State.Success));

            // 862 nskspStart (0x403ae8 -> 0x578bf4 + 0x3ec80c -> 0x578da4).
            RegisterCommand(commands, 862, ExecuteNaughtyStart);

            // 863 nskspWait (0x3ec80c -> 0x578d04).
            RegisterCommand(commands, 863, _ => ExecuteNaughtyWait());

            // 864 nskspEnd (0x403b20 -> 0x57893c): retires active D3/D4 naughty task slots.
            RegisterCommand(commands, 864, _ =>
            {
                naughtyStartupQueued = false;
                naughtyWaitPending = false;
                State.NaughtyTasks.Retire();
                return ScenarioCommandResult.Completed(1u);
            });

            // 865 nskspGetStatus: reads active D3/D4 naughty reaction status.
            RegisterCommand(commands, 865, _ => ScenarioCommandResult.Completed(State.ReadNaughtyStatus()));
        }

        private ScenarioCommandResult ExecuteSkspFirst()
        {
            CancelLingeringWait();
            State.InitializeNativeIdleStartMode();
            LingeringDialogueReenableRequested?.Invoke();
            return ScenarioCommandResult.Completed(1u);
        }

        private ScenarioCommandResult ExecuteSkspWait()
        {
            // Native 0x578990 wakes D2 (manager+0x64) and clears TalkWindow wait lock.
            // In [tka]912 obj[16] ep=8/9, 218 runs immediately before return without cmdAllWait so the
            // resumed dialogue line immediately accepts another lingering touch ("余韵续摸").
            // When followed by cmdAllWait (0x3ec80c -> 0x578b84), PollRegisteredWait(218) holds for a
            // brief lingering touch/reaction window until SkinshipPhase transitions to 2.
            State.InitializeNativeIdleStartMode();
            State.SkinshipPhase = 1;
            lingeringWaitActive = true;
            lingeringDeadline = host.Milliseconds + 1800;
            LingeringDialogueReenableRequested?.Invoke();
            if (!kissOwnsPointer && kissTask < 5 && naughtyTask == 0 && taskPhase == 0)
                BindTaskPointer(false);
            NotifyAuxTickerNeeded(218, "Original D2 lingering touch wait");
            return ScenarioCommandResult.Completed(1u);
        }

        private ScenarioCommandResult ExecuteNaughtyStart(NativeCommandContext context)
        {
            var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
            process?.ClearLegacyInterrupt();
            CancelLingeringWait();
            State.NaughtyTasks.Retire();

            if (ReferenceEquals(process?.InteractionLegacyState, State))
                process.StartLowerMotion(context, host as IScenarioSkinshipLowerMotionSource);

            // Resolve D3 (Mode 1) vs D4 (Mode 2): preserve captured ordinary controller 1/2 if set,
            // otherwise derive from 862's first argument (0 -> Mode 1, non-zero -> Mode 2).
            if (State.Mode != 1 && State.Mode != 2)
            {
                var arg0 = context.Arguments.Count > 0 ? context.Arguments[0] : 0u;
                State.Mode = (byte)(arg0 == 0u ? 1 : 2);
            }

            naughtyTouchCount = 0;
            State.Success = 0;
            State.FirstControllerState = 1;
            State.SecondControllerState = 0x1d;
            State.SkinshipPhase = 1;

            if (!registeredWaits)
                return BeginNaughtyStartup(suspendScript: true);

            naughtyStartupQueued = true;
            NotifyAuxTickerNeeded(862, "Original D3/D4 naughty touch startup");
            return ScenarioCommandResult.Completed(1u);
        }

        private ScenarioCommandResult BeginNaughtyStartup(bool suspendScript)
        {
            naughtyStartupQueued = false;
            var activeMode = State.Mode == 2 ? (byte)2 : (byte)1;
            State.Mode = activeMode;
            naughtyTask = activeMode;
            naughtyWaitPending = false;

            var slotHandle = new NaughtyTaskSlotHandle(this, activeMode);
            // Keep the lower track acquired by 862 across deferred input startup.
            State.NaughtyTasks.RetireControllers();
            if (activeMode == 1)
            {
                State.NaughtyTasks.BindFirst(slotHandle);
                State.FirstControllerState = 3;
            }
            else
            {
                State.NaughtyTasks.BindSecond(slotHandle);
                State.SecondControllerState = 0x1f;
            }

            started = host.Milliseconds;
            naughtyDeadline = started + 4500;
            BeginFaceStrength();
            if (kissTask < 5)
                BindTaskPointer(false);

            if (suspendScript)
                return SuspendNaughty(862, "Original D3/D4 naughty touch startup");

            NotifyAuxTickerNeeded(862, "Original D3/D4 naughty touch startup");
            return ScenarioCommandResult.Completed(1u);
        }

        private ScenarioCommandResult ExecuteNaughtyWait()
        {
            if (naughtyStartupQueued)
                BeginNaughtyStartup(suspendScript: false);

            if (naughtyTask == 0)
                return ScenarioCommandResult.Completed(1u);

            if (State.Mode == 2)
                State.SecondControllerState = 0x1f;
            else
                State.FirstControllerState = 3;

            State.SkinshipPhase = 2;
            naughtyWaitPending = true;
            started = host.Milliseconds;
            naughtyDeadline = started + 4500;
            if (kissTask < 5)
                BindTaskPointer(false);

            if (!registeredWaits)
                return SuspendNaughty(863, "Original D3/D4 naughty touch reaction");

            NotifyAuxTickerNeeded(863, "Original D3/D4 naughty touch reaction");
            return ScenarioCommandResult.Completed(1u);
        }

        private ScenarioCommandResult SuspendNaughty(uint native, string label)
        {
            if (naughtyTicket != null)
                throw new InvalidOperationException("The naughty interaction task already owns a script wait.");
            var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Platform, native, label);
            naughtyTicket = ticket;
            WaitStarted?.Invoke(ticket);
            return ScenarioCommandResult.Suspended(ticket);
        }

        private void NotifyAuxTickerNeeded(uint native, string label)
        {
            WaitStarted?.Invoke(new ScenarioAsyncTicket(ScenarioTicketKind.Platform, native, label));
        }

        private bool PollNaughtyOrLingeringRegisteredWait(uint native)
        {
            if (native == 218)
            {
                if (!lingeringWaitActive) return false;
                if (!ManagerReady) return true;
                TickLingering();
                return lingeringWaitActive && State.SkinshipPhase != 2;
            }

            if (native == 862)
            {
                if (!ManagerReady || !resources.Ready || !host.Ready) return true;
                if (naughtyStartupQueued)
                    BeginNaughtyStartup(suspendScript: false);
                return State.Mode == 2
                    ? State.SecondControllerState != 0x1d && State.SecondControllerState != 0x1f
                    : State.FirstControllerState != 1 && State.FirstControllerState != 3;
            }

            if (native == 863)
            {
                if (!ManagerReady) return false;
                if (naughtyTask == 0) return false;
                TickNaughty();
                return State.Mode == 2
                    ? State.SecondControllerState == 0x1f
                    : State.FirstControllerState == 3;
            }

            return false;
        }

        private void TickNaughtyAndLingering()
        {
            if (lingeringWaitActive)
                TickLingering();
            if (naughtyTask != 0)
                TickNaughty();
        }

        private void TickLingering()
        {
            if (!lingeringWaitActive) return;
            if (host.Milliseconds >= lingeringDeadline)
            {
                State.SkinshipPhase = 2;
                lingeringWaitActive = false;
                if (taskPhase == 0 && naughtyTask == 0 && kissTask < 5)
                    ReleaseTaskPointer(false, restoreOther: false);
            }
        }

        private void TickNaughty()
        {
            if (naughtyTask == 0 || !naughtyWaitPending) return;
            var waiting = State.Mode == 2
                ? State.SecondControllerState == 0x1f
                : State.FirstControllerState == 3;
            if (!waiting) return;

            if (host.Milliseconds >= naughtyDeadline)
            {
                // Gentle idle timeout: heroine calms down and script exits cleanly via L_091c (8 / 35).
                naughtyWaitPending = false;
                State.SkinshipPhase = 9;
                if (State.Mode == 2)
                    State.SecondControllerState = 35;
                else
                    State.FirstControllerState = 8;
                CompleteNaughtyWaitTicket();
            }
        }

        private bool TrySampleNaughtyOrLingering(bool pressed, bool held, int nativeRegion, float nativeX, float nativeY)
        {
            if (naughtyTask == 0 && !lingeringWaitActive)
                return false;

            var released = previousHeld && !held;
            if (pressed)
            {
                pressStarted = host.Milliseconds;
                pressX = nativeX;
                pressY = nativeY;
                pressRegion = nativeRegion;
            }

            if (held)
            {
                if (naughtyTask != 0) naughtyDeadline = host.Milliseconds + 4500;
                if (lingeringWaitActive) lingeringDeadline = host.Milliseconds + 1800;
            }

            // Note: previousHeld is updated by caller Sample() or here when taskPhase == 0.
            if (taskPhase == 0)
                previousHeld = held;

            if (!released || !IsEnabledRegion(pressRegion))
                return true;

            if (lingeringWaitActive)
            {
                AcceptedPresses++;
                var mapped = RegionMap[pressRegion];
                var axis = mapped == goodRegion ? (byte)1 : mapped == badRegion ? (byte)3 : (byte)2;
                if (resources.Ready)
                    React(3, axis, pressRegion);
                State.SkinshipPhase = 2;
                lingeringWaitActive = false;
                if (taskPhase == 0 && naughtyTask == 0 && kissTask < 5)
                    ReleaseTaskPointer(false, restoreOther: false);
                return true;
            }

            if (naughtyTask != 0 && naughtyWaitPending)
            {
                var waiting = State.Mode == 2
                    ? State.SecondControllerState == 0x1f
                    : State.FirstControllerState == 3;
                if (!waiting)
                    return true;

                AcceptedPresses++;
                naughtyTouchCount++;
                naughtyWaitPending = false;

                var mapped = RegionMap[pressRegion];
                var axis = mapped == goodRegion ? (byte)1 : mapped == badRegion ? (byte)3 : (byte)2;
                if (resources.Ready)
                    React(3, axis, pressRegion);
                else
                    State.LastTouchPosition = unchecked((sbyte)JudgeRegionMap[pressRegion]);

                var reachedFinish = naughtyTouchCount >= 3 || Points.Reserve >= 255;
                if (reachedFinish)
                {
                    State.Success = 1;
                    State.SkinshipPhase = 17;
                    if (State.Mode == 2)
                        State.SecondControllerState = 0x24; // 36
                    else
                        State.FirstControllerState = 0x19; // 25
                }
                else
                {
                    State.SkinshipPhase = 3;
                    if (State.Mode == 2)
                        State.SecondControllerState = 0x20; // 32 -> L_0942 blushing line + 220 check
                    else
                        State.FirstControllerState = 4;     // 4  -> L_0942 blushing line + 220 check
                }

                CompleteNaughtyWaitTicket();
                return true;
            }

            return true;
        }

        /// <summary>
        /// Direct test/input helper allowing deterministic D3/D4 tap injection without frame-timing dependencies.
        /// </summary>
        public bool SubmitNaughtyTap(int nativeRegion)
        {
            ThrowIfDisposed();
            if (!IsEnabledRegion(nativeRegion))
                return false;
            previousHeld = false;
            Sample(true, true, nativeRegion, 0f, 0f);
            Sample(false, false, nativeRegion, 0f, 0f);
            return true;
        }

        private void CompleteNaughtyWaitTicket()
        {
            var ticket = naughtyTicket;
            naughtyTicket = null;
            if (ticket != null)
                ResultReady?.Invoke(ticket, 1u);
        }

        private void OnNaughtySlotRetired(byte mode)
        {
            if (naughtyTask != mode && naughtyTask != 0)
                return;
            naughtyTask = 0;
            naughtyStartupQueued = false;
            naughtyWaitPending = false;
            naughtyTicket = null;
            if (taskPhase == 0 && !lingeringWaitActive && kissTask < 5)
                ReleaseTaskPointer(false, restoreOther: false);
        }

        private void CancelLingeringWait()
        {
            if (!lingeringWaitActive) return;
            lingeringWaitActive = false;
            if (taskPhase == 0 && naughtyTask == 0 && kissTask < 5)
                ReleaseTaskPointer(false, restoreOther: false);
        }
    }
}
