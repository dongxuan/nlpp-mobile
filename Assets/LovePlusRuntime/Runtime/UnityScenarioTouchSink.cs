using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LovePlus.Scenario
{
    /// <summary>
    /// ScriptProcess native212/213, 3e9794: pending0, body1, arm/hand2,
    /// background3, timeout5. Hit regions come from the active animated MCB.
    /// </summary>
    public sealed class UnityScenarioTouchSink : MonoBehaviour,
        IScenarioProcessTouchSink,
        IScenarioTicketCompletionSource
    {
        private sealed class TouchWait
        {
            public uint Remaining;
            public double SampleTime;
            public uint Status;
            public Vector2 Pointer;
            public bool HasPointer;
            public bool Unregistered;
            public LovePlusScenarioTouchCommands.Owner Owner;
        }

        private readonly Dictionary<long, TouchWait> waits = new Dictionary<long, TouchWait>();
        private Func<Vector2, byte> hitRegion;
        private Func<bool> blocked;
        private Func<bool> hasModel;
        private Func<bool> canShowHint;
        private Func<double> clock = () => Time.realtimeSinceStartupAsDouble;
        private Action<uint> playSound;
        private TouchWait hintOwner;
        private bool hintVisible;
        private uint lastStatus = 6; // ScriptProcess construction/reset sentinel.
        private uint iconSelector;

        public Predicate<Vector2> AcceptsPointer { get; set; }
        public event Action<uint> TouchIconChanged;
        public event Action<uint> TouchWaitCompleted;
        public event Action<Vector2> PointerAccepted;
        public event Action PointerAcceptedWithoutModel;
        public event Action<bool> HandshakeVisibilityChanged;
        public uint IconSelector => iconSelector;
        public bool HasPendingTouch => waits.Values.Any(wait => !wait.Unregistered);
        public bool HandshakeVisible => hintVisible;
        // Presentation must not carry an old wait into a replacement VM before
        // that wait's next poll has had an opportunity to retire it.
        public bool IsHandshakeVisibleFor(ScenarioRuntime runtime) => runtime!=null && hintVisible &&
            hintOwner?.Owner!=null && hintOwner.Owner.IsCurrent &&
            ReferenceEquals(hintOwner.Owner.Runtime,runtime);

        public void ConfigureProcessInput(Func<bool> inputBlocked, Func<bool> modelPresent,
            Func<bool> showHint, Action<uint> sound, Func<double> time = null)
        {
            blocked = inputBlocked;
            hasModel = modelPresent;
            canShowHint = showHint;
            playSound = sound;
            if (time != null) clock = time;
        }

        public void ConfigureHitResolver(Func<Vector2, byte> resolveHitRegion)
        {
            hitRegion = resolveHitRegion ?? throw new ArgumentNullException(nameof(resolveHitRegion));
        }

        public void SetTouchIcon(uint selector)
        {
            iconSelector = selector;
            TouchIconChanged?.Invoke(selector);
        }

        public ScenarioAsyncTicket CreateTouchWaitTicket(uint timeoutMilliseconds)
            => CreateWait(timeoutMilliseconds, null);

        public ScenarioAsyncTicket CreateTouchWaitTicket(ScenarioRuntime runtime, uint milliseconds)
        {
            var owner = LovePlusScenarioTouchCommands.Capture(runtime);
            return owner == null ? null : CreateWait(milliseconds, owner);
        }

        private ScenarioAsyncTicket CreateWait(uint timeoutMilliseconds, LovePlusScenarioTouchCommands.Owner owner)
        {
            var ticket = new ScenarioAsyncTicket(
                ScenarioTicketKind.Touch, timeoutMilliseconds, "waitToTouch");
            var wait = new TouchWait
            {
                Remaining = timeoutMilliseconds, SampleTime = clock(), Owner = owner
            };
            waits.Add(ticket.Id, wait);
            hintOwner = wait;
            lastStatus = 0;
            owner?.Publish(0);
            ShowHint(wait, true);
            playSound?.Invoke(0x01000354);
            if (owner != null)
            {
                owner.Runtime.ExecutionCompleted += (_, _) => RetireUnregisteredWait(ticket);
                owner.Runtime.ExecutionFaulted += _ => RetireUnregisteredWait(ticket);
            }
            return ticket;
        }

        public uint GetLastTouchStatus() => lastStatus;
        public uint GetLastTouchStatus(ScenarioRuntime runtime) => LovePlusScenarioTouchCommands.Read(runtime);

        public bool IsComplete(ScenarioAsyncTicket ticket)
        {
            if (ticket == null || ticket.Kind != ScenarioTicketKind.Touch ||
                !waits.TryGetValue(ticket.Id, out var wait)) return false;
            if (wait.Unregistered) return false;
            if (wait.Owner != null && !wait.Owner.IsCurrent)
            {
                RetireUnregisteredWait(ticket);
                return false;
            }
            var now = clock();
            var elapsed = Math.Floor(Math.Max(0, now - wait.SampleTime) * 1000);
            wait.SampleTime = now;
            var masked = blocked?.Invoke() == true;
            if (masked) wait.HasPointer = false;
            if (!masked && wait.HasPointer)
            {
                var model = hasModel?.Invoke() != false;
                var region = model ? hitRegion?.Invoke(wait.Pointer) ?? (byte)0 : (byte)0;
                wait.Status = region >= 20 && region <= 23 ? 2u : region == 0 || region > 24 ? 3u : 1u;
                playSound?.Invoke(model ? 0x01000349u : 0x0100034fu);
                if (model) PointerAccepted?.Invoke(wait.Pointer);
                else PointerAcceptedWithoutModel?.Invoke();
            }
            if (wait.Status == 0)
            {
                if (!masked) wait.Remaining = elapsed >= wait.Remaining ? 0u : wait.Remaining - (uint)elapsed;
                if (wait.Remaining != 0)
                {
                    if (masked) ShowHint(wait, false);
                    else if (ShouldRefreshHint(wait.Owner?.Runtime)) ShowHint(wait, true);
                    return false;
                }
                wait.Status = 5;
            }
            lastStatus = wait.Status;
            wait.Owner?.Publish(lastStatus);
            ShowHint(wait, false);
            waits.Remove(ticket.Id);
            TouchWaitCompleted?.Invoke(lastStatus);
            return true;
        }

        private void Update()
        {
            if (waits.Count == 0) return;
            // Touch takes precedence over Unity's synthesized mouse event.
            if (Input.touchCount > 0)
            {
                for (var index = 0; index < Input.touchCount; index++)
                {
                    var touch = Input.GetTouch(index);
                    if (touch.phase != TouchPhase.Began) continue;
                    AcceptPointerBegan(touch.position);
                    break;
                }
                return;
            }
            if (Input.GetMouseButtonDown(0)) AcceptPointerBegan(Input.mousePosition);
        }

#if UNITY_EDITOR
        public byte ResolveEditorRegion(Vector2 position) => hitRegion?.Invoke(position) ?? (byte)0;
        public void FeedEditorPointerBegan(Vector2 position) => AcceptPointerBegan(position);
#endif

        private void AcceptPointerBegan(Vector2 position)
        {
            if (waits.Count == 0 || blocked?.Invoke() == true || AcceptsPointer?.Invoke(position) == false) return;
            foreach (var wait in waits.Values)
            {
                if (wait.Unregistered || wait.Status != 0 || wait.HasPointer) continue;
                wait.Pointer = position;
                wait.HasPointer = true;
            }
        }

        private static bool ShouldRefreshHint(ScenarioRuntime runtime)
        {
            if (runtime == null) return true;
            var bank = runtime.CurrentScenarioObject?.route?.Key;
            //3e99ac avoids reasserting the UI for the active912/913 script.
            return !bank.HasValue || LovePlusOrdinaryInterruptRules.ScriptNumber(bank.Value) is not (912 or 913);
        }

        private void ShowHint(TouchWait wait, bool visible)
        {
            if (!ReferenceEquals(hintOwner, wait)) return;
            visible &= canShowHint?.Invoke() != false;
            if (hintVisible == visible) return;
            hintVisible = visible;
            HandshakeVisibilityChanged?.Invoke(visible);
        }

        public void CancelPendingTouches()
        {
            if (hintOwner != null) ShowHint(hintOwner, false);
            hintOwner = null;
            waits.Clear();
        }

        public void RetireUnregisteredWait(ScenarioAsyncTicket ticket, bool preserveHint = false)
        {
            if (ticket == null || !waits.TryGetValue(ticket.Id, out var wait)) return;
            if (preserveHint)
            {
                //A full native registration table still ran the212 body.
                //Its pending/result/UI fields remain until actual root cleanup.
                wait.Unregistered = true;
                return;
            }
            ShowHint(wait, false);
            waits.Remove(ticket.Id);
        }

        private void OnDisable()
        {
            CancelPendingTouches();
            lastStatus = 6;
        }
    }
}
