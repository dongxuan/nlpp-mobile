using System;

namespace LovePlus.Scenario
{
    /// <summary>
    /// The legacy scene+110/+58 control record used by ordinary Renewal entry.
    /// This is distinct from the Renewal controller at+7c. It is constructed
    /// once per scene (with an optional DatePlay). Legacy D5/D6 and Renewal share the actual mode-point
    /// owner. Original scripts select Renewal or D5/D6 using their actual
    /// boot-mode inputs; an object's static call graph does not select a mode.
    /// </summary>
    public sealed class LovePlusLoverSkinshipControlOwner : LovePlusLoverScriptProcessState.IInteractionOwner, LovePlusLoverScriptProcessState.IInteractionResourceOwner, LovePlusLoverScriptProcessState.IInteractionEventKindOwner, LovePlusLoverScriptProcessState.IInteractionModePointOwner, LovePlusLoverScriptProcessState.IInteractionKissCounterOwner, LovePlusLoverScriptProcessState.IInteractionStarEffectOwner, LovePlusLoverScriptProcessState.IInteractionLegacyStateOwner, IDisposable
    {
        private readonly LovePlusLoverModeState lover;
        private readonly LovePlusRelationshipState friend;
        private readonly LovePlusLoverDateScriptState date;
        private readonly DateTime? checkpointClock;
        private readonly Action<bool> setInterruptPresentation;
        private readonly Action initializeInterruptPresentation;
        private Func<NativeCommandContext, short, bool, uint> starEffect;
        private bool disposed;
        public void BindStarEffect(Func<NativeCommandContext, short, bool, uint> present)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusLoverSkinshipControlOwner));
            starEffect = present ?? throw new ArgumentNullException(nameof(present));
        }
        public uint CreateStarEffect(NativeCommandContext context, short variant, bool sound)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusLoverSkinshipControlOwner));
            //The optional ordinary input child (+64) owns the touch position and effect.
            return starEffect?.Invoke(context, variant, sound) ?? 0;
        }
        //559638 and5595d0 initialize these three fields to zero. Renewal
        //does not seed these from Feeling or gauge; D5/D6 now use their real producers.
        //559638 constructor initializes+126=0;279/579f30 is its actual writer.
        public byte KissEventKind { get; private set; }
        public uint SetKissEventKind(byte kind)
        {
            ThrowIfDisposed();
            KissEventKind = kind;
            return 1;
        }
        public uint ReadKissEventKind()
        {
            ThrowIfDisposed();
            return KissEventKind;
        }
        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusLoverSkinshipControlOwner));
        }
        public uint RecordDontKiss(ScenarioGameState state)
        {
            //57a2e4: this control owns the live Player through its scene.
            ThrowIfDisposed();
            LovePlusKissDontCount.Record(state);
            return 1;
        }
        internal uint ExecuteLegacyKissState(NativeCommandContext context)
        {
            ThrowIfDisposed();
            switch (context.Operation.function_id)
            {
                case 239:
                    OrdinaryReaction.KissRequestedMode = context.Arguments.Count == 0 ? (short)0 :
                        unchecked((short)context.RequireLastArgument());
                    return 1;
                case 244: case 245: case 248: case 249: case 250: case 252:
                    return OrdinaryReaction.ReadOrWriteKissStatus(context);
                case 243: case 247: case 260: case 1041:
                    return 0; // The corresponding task has not been bound to this VM.
                case 255:
                    var delta = context.Arguments.Count == 0 ? 0 : unchecked((int)context.RequireLastArgument());
                    LegacyPoints.ApplyReserve(delta, date?.CheckDateEffect(24) == true, OrdinaryReaction.ReserveBoost50);
                    return 1;
                case 261: return OrdinaryReaction.KissRefrain;
                case 265: return OrdinaryReaction.KissFinishType;
                case 266: return OrdinaryReaction.SetApproach(context, friend?.GirlSelector ?? unchecked((uint)lover.GirlId));
                case 267:
                case 268:
                    OrdinaryReaction.RecordKissChain(context.GameState, context.Operation.function_id == 268);
                    return 1;
                case 270:
                    var runtime = context.Runtime;
                    var clock = runtime.LoverDateStageContext?.Clock ??
                        LovePlusLoverDateStageRules.Clock.FromDateTime(checkpointClock ?? runtime.ScriptInputClock ?? new DateTime(2000, 1, 1));
                    if (runtime.LoverDateStageContext == null && !checkpointClock.HasValue && runtime.ScriptInputWeekday.HasValue)
                        clock.weekday = runtime.ScriptInputWeekday.Value;
                    new LovePlusLoverScriptDateHistory(context.GameState).Record(clock);
                    return 1;
                case 273:
                    var selector = context.Arguments.Count == 0 ? (byte)0 : unchecked((byte)context.RequireLastArgument());
                    return unchecked((uint)LovePlusLegacyKissVoiceSelection.SelectScriptResponse(
                        Resources?.Ssb, OrdinaryReaction, lover, selector, bound => context.GameState.NextRandom(bound)));
                case 275: return OrdinaryReaction.ApproachType;
                default: throw new ArgumentOutOfRangeException(nameof(context));
            }
        }
        private Action<ScenarioRuntime, byte, byte> presentKissDrawMode;
        private Func<short> showKissWhiteout;

        public void BindLegacyKissDrawPresentation(Action<ScenarioRuntime, byte, byte> present, Func<short> whiteout)
        {
            ThrowIfDisposed();
            presentKissDrawMode = present ?? throw new ArgumentNullException(nameof(present));
            showKissWhiteout = whiteout ?? throw new ArgumentNullException(nameof(whiteout));
        }

        internal void SetLegacyKissDrawMode(ScenarioRuntime runtime, byte mode)
        {
            ThrowIfDisposed();
            var previous = OrdinaryReaction.SetKissDrawMode(mode);
            presentKissDrawMode?.Invoke(runtime, previous, mode);
            if (previous == 4 && mode != 4 && mode <= 5)
                Resources?.ReleaseEffectHandles();
            if (mode == 4 && previous != 4 && Resources?.CanCreateWhiteout == true && showKissWhiteout != null)
                Resources.SetEffectHandle(1, showKissWhiteout());
        }

        public void ReleaseLegacyKissDrawEffects() => Resources?.ReleaseEffectHandles();

        public LovePlusRenewalResourceSession Resources { get; private set; }
        public bool ResourcesReady => Resources?.IsReady == true;
        public short CapturedBackground44 { get; private set; } = -1;
        public void BindResources(LovePlusRenewalResourceSession.IHost host, Func<int> currentResolvedBackground)
        {
            if (host == null || currentResolvedBackground == null) throw new ArgumentNullException();
            if (Resources != null) throw new InvalidOperationException("Legacy Renewal resources are already bound.");
            Resources = new LovePlusRenewalResourceSession(host, () => friend != null
                ? new LovePlusRenewalResourceSession.RelationshipInput((int)friend.GirlSelector, (uint)friend.CharacterType)
                : lover.IsActive && lover.CharacterType.HasValue
                ? (LovePlusRenewalResourceSession.RelationshipInput?)new LovePlusRenewalResourceSession.RelationshipInput(lover.GirlId, (uint)lover.CharacterType.Value) : null,
                () => CapturedBackground44 = unchecked((short)LovePlusNativeResolvedBackground.Normalize(currentResolvedBackground())));
        }
        public uint AcquireResources() => (Resources ?? throw new InvalidOperationException("The actual Renewal resource bank is not bound.")).Acquire();
        public uint ReleaseResources() => (Resources ?? throw new InvalidOperationException("The actual Renewal resource bank is not bound.")).Release();
        public void Dispose() { OrdinaryReaction.NaughtyTasks.Retire(); Resources?.Dispose(); Resources = null; starEffect = null; presentKissDrawMode = null; showKissWhiteout = null; disposed = true; }
        public LovePlusLegacySkinshipPoints LegacyPoints { get; } = new LovePlusLegacySkinshipPoints();
        public LovePlusLegacyReactionState OrdinaryReaction { get; } = new LovePlusLegacyReactionState();
        public LovePlusLegacyReactionState LegacyReaction => OrdinaryReaction;
        public int Situation { get; private set; } = 1;
        private bool situationResolved;
        public sbyte SkinshipSituation { get; private set; }
        public bool InterruptEnabled { get; private set; }
        public bool? InterruptSpecialSetting { get; private set; }
        public byte InputMode { get; private set; } = 1;

        public bool TryEnterOrdinaryInput(LovePlusLegacyOrdinaryInput input, byte mappedRegion,
            uint personEyes, Func<ushort, uint> randomBelow)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var entered = false;
            if (!OrdinaryReaction.NativeInputBlocked)
            {
                //558870 captures Process+1e4, the person-eyes controller.
                //Current ports have no downloaded-map root (362928=-1),
                //so558870 leaves the constructor's child+51 false.
                InputMode = LovePlusLegacyOrdinaryInput.SelectInputMode(mappedRegion, personEyes, false, randomBelow);
                entered = input.TryEnter(true, InputMode, OrdinaryReaction.VoiceSelectionMode);
            }
            OrdinaryReaction.CaptureOrdinaryController(input, entered);
            return entered;
        }

        public LovePlusLoverSkinshipControlOwner(LovePlusLoverModeState lover,
            LovePlusLoverDateScriptState date, Action<bool> setInterruptPresentation, DateTime? checkpointClock = null,
            Action initializeInterruptPresentation = null)
        {
            this.checkpointClock = checkpointClock;
            this.lover = lover ?? throw new ArgumentNullException(nameof(lover));
            this.date = date;
            this.setInterruptPresentation = setInterruptPresentation ?? throw new ArgumentNullException(nameof(setInterruptPresentation));
            this.initializeInterruptPresentation = initializeInterruptPresentation ?? (() => this.setInterruptPresentation(true));
            if (!lover.IsActive) throw new InvalidOperationException("Original Lover record is required.");
        }

        public LovePlusLoverSkinshipControlOwner(LovePlusRelationshipState friend, Action<bool> setInterruptPresentation, DateTime? checkpointClock = null)
        {
            this.checkpointClock = checkpointClock;
            this.friend = friend ?? throw new ArgumentNullException(nameof(friend));
            this.setInterruptPresentation = setInterruptPresentation ?? throw new ArgumentNullException(nameof(setInterruptPresentation));
            initializeInterruptPresentation = () => this.setInterruptPresentation(true);
        }
        public void SetSituation(uint situation)
        {
            Situation = situation == 0 ? 1 : situation == 1 ? 3 : situation == 2 ? 2 : situation == 3 ? 4 : 0;
            situationResolved = Situation != 0;
            RecheckLowerMotion();
        }

        internal void ClearResolvedSituation()
        {
            Situation = 1;
            situationResolved = false;
        }

        internal void RecheckLowerMotion()
        {
            if (!disposed && situationResolved)
                OrdinaryReaction.NaughtyTasks.RefreshLowerMotion(OrdinaryReaction.Mode, Situation);
        }

        internal void StartLowerMotion(uint girl, IScenarioSkinshipLowerMotionSource source)
        {
            var mode = OrdinaryReaction.Mode;
            var tasks = OrdinaryReaction.NaughtyTasks;
            if (disposed || !situationResolved || lover?.IsActive != true || girl != lover.GirlId ||
                (mode != 1 && mode != 2) || tasks.Occupied) return;
            var task = source?.ResolveSkinshipLowerMotion(girl)?.BeginSkinship(Situation);
            if (task != null) tasks.BindLowerMotion(mode, task);
        }
        public void InitializeInterrupt()
        {
            //3f3968 calls5789dc then579674. The only active input child here
            //is the actual presentation supplied by the caller.
            OrdinaryReaction.Level14 = 0; //567a3c reinitializes the ordinary input child.
            OrdinaryReaction.InitializeNativeIdleStartMode();
            InputMode = 2;
            InterruptEnabled = true;
            initializeInterruptPresentation();
        }
        public void EnableInterrupt(bool? secondArgument)
        {
            OrdinaryReaction.Level14 = 0; //567a3c reinitializes the ordinary input child.
            OrdinaryReaction.InitializeNativeIdleStartMode();
            InputMode = 2; //558870+2
            if (secondArgument.HasValue)
            {
                InterruptSpecialSetting = secondArgument;
                OrdinaryReaction.NativeInputBlocked = secondArgument.Value;
            }
            InterruptEnabled = true;
            initializeInterruptPresentation();
        }
        public void DisableInterrupt(bool specialExit)
        {
            //5792cc -> 56776c keeps the current start/input mode on special exit.
            if (!specialExit) OrdinaryReaction.InitializeNativeIdleStartMode();
            InterruptEnabled = false;
            setInterruptPresentation(false);
        }
        public uint ChangeSkinshipSituation(sbyte situation)
        {
            SkinshipSituation = situation; //57a2c4: separate+f5; never changes215.
            OrdinaryReaction.SkinshipSituation = situation;
            return 1;
        }
        public uint ReadKissBootMode()
        {
            //57ad0c->268f5c binds the real active Lover record. Its
            //vtable8077ac+1c points to726aa0, which returns the constant3.
            ThrowIfDisposed();
            return LovePlusLoverKissBootMode.Resolve(true, lover?.IsActive == true ? 3u : null, date?.Stage);
        }
        public void AddModePoint(byte mode, short delta) => LegacyPoints.ApplyWithSkillQuery(mode, delta, () => date?.CheckDateEffect(24) == true);
        public void ClearModePoint(byte mode) => LegacyPoints.Clear(mode);
        public int ReadModePoint(byte mode) => LovePlusLoverSkinshipModePoints.Read(mode,
            LegacyPoints.First, LegacyPoints.Second, LegacyPoints.Signed, date?.CheckDateEffect(24) == true);
    }
}
