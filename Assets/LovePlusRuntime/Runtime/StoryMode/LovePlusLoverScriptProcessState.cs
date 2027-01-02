using System;
using System.Collections.Generic;

namespace LovePlus.Scenario
{
    /// <summary>Transient ScriptProcess+288/+300/+301. Nested scripts share this
    /// owner; it must not be persisted as a player native-value dictionary.</summary>
    public sealed partial class LovePlusLoverScriptProcessState
    {
        // Presentation callbacks correspond to 57887c, 5789dc/579674/5794a4,
        // and 5792cc. Null means the original +110 owner is absent.
        public interface IInteractionOwner
        {
            void SetSituation(uint situation);
            void InitializeInterrupt();
            void EnableInterrupt(bool? secondArgument);
            void DisableInterrupt(bool specialExit);
            uint ChangeSkinshipSituation(sbyte situation);
            uint ReadKissBootMode();
            int ReadModePoint(byte mode);
        }

        public interface IInteractionModePointOwner
        {
            void AddModePoint(byte mode, short delta);
            void ClearModePoint(byte mode);
        }
        public interface IInteractionLegacyStateOwner
        {
            LovePlusLegacyReactionState LegacyReaction { get; }
        }
        internal LovePlusLegacyReactionState InteractionLegacyState =>
            (interaction as IInteractionLegacyStateOwner)?.LegacyReaction;
        internal LovePlusLoverSkinshipControlOwner SkinshipControl => interaction as LovePlusLoverSkinshipControlOwner;

        public interface IInteractionStarEffectOwner
        {
            uint CreateStarEffect(NativeCommandContext context, short variant, bool sound);
        }

        public interface IInteractionKissCounterOwner
        {
            uint RecordDontKiss(ScenarioGameState state);
        }

        public interface IInteractionEventKindOwner
        {
            uint SetKissEventKind(byte kind);
            uint ReadKissEventKind();
        }
        public interface IInteractionResourceOwner
        {
            uint AcquireResources();
            uint ReleaseResources();
            bool ResourcesReady { get; }
        }
        public bool IsInteractionResourceWaitPending(ScenarioRuntime runtime)
        {
            if (interaction == null) return false;
            // A retired Process cannot complete its original wait.
            if (Kvs.IsDisposed || runtime.LoverDateStageContext?.IsDisposed == true ||
                !ReferenceEquals(runtime.LoverScriptProcess ?? runtime.LoverDateStageContext?.Process, this))
                return true;
            return interaction is IInteractionResourceOwner owner && !owner.ResourcesReady;
        }

        //ScriptProcess+2f8 is shared by native1000 and404964's prefetched
        //350/1009/1118 results; nested scripts must not create another cursor.
        internal uint ReadArchivedPresent() => archiveReplay == null ? 0u :
            archiveReplay.ReadPresent(unchecked(archivedPresentCursor++));

        private IInteractionOwner interaction;
        public void SetInteractionOwner(IInteractionOwner owner) => interaction = owner;
        private readonly byte replay;
        private readonly Action<bool> refreshCamera;
        private readonly LovePlusLoverDateArchiveReader archiveReplay;
        private uint archivedPresentCursor;
        private int processBackground = -1;
        private int? sceneCameraSelector;
        public int? SceneCameraSelector => sceneCameraSelector;
        public byte Replay => replay;
        public LovePlusPhotoExhibitionTask CurrentPhotoExhibition { get; internal set; }
        private Action<uint> presentSceneWind;
        public uint? SceneWind { get; private set; }

        public void BindSceneWind(Action<uint> present) => presentSceneWind = present;

        public void SetSceneWind(uint value, IScenarioEnvironmentSink fallback = null)
        {
            SceneWind = value;
            if (presentSceneWind != null) presentSceneWind(value);
            else fallback?.SetWindStrength(value);
        }
        public LovePlusProcessKvs Kvs { get; } = new LovePlusProcessKvs();
        //Independent raw bytes: Context+99 copied to+e5, and launch+322.
        //Older hosts have not observed both inputs; replay must not supply them.
        public byte? ContextClockMode { get; }
        public byte? LaunchResourceSelector { get; }
        internal bool HasArchiveReader => archiveReplay != null;
        internal LovePlusLoverDateArchiveReader ArchiveReplayReader => archiveReplay;
        public short SelectedPresent { get; private set; } = 513;

        internal static ScenarioCommandResult ExecutePresentSlot(NativeCommandContext context,
            LovePlusLoverScriptProcessState process)
        {
            if (context.Operation.function_id == 1064)
                return ScenarioCommandResult.Completed(process == null || process.Replay == 1
                    ? 1u : unchecked((uint)process.SelectedPresent));
            var argc = (uint)context.Arguments.Count;
            if (argc != 0 && process != null && process.Replay != 1)
            {
                var value = unchecked((short)context.RequireLastArgument());
                process.SelectedPresent = unchecked((uint)value) > 512 ? (short)513 : value;
            }
            return ScenarioCommandResult.Completed(argc);
        }
        public bool HasInteractionOwner => interaction != null;
        public int CurrentBackground { get; private set; } = -1;
        internal short? SelectedOutingSpot { get; set; }
        internal short SelectedScriptMap { get; set; } = -1;
        //3efbec constructs+294 once per ScriptProcess; never player save data.
        public uint UmbrellaMode { get; private set; } = 1;
        public void SetUmbrellaMode(uint mode) { if (mode < 4) UmbrellaMode = mode; }
        internal ScenarioCommandResult SetUmbrellaMode(NativeCommandContext context)
        {
            if (context.Arguments.Count != 0) SetUmbrellaMode(context.RequireLastArgument());
            return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
        }
        internal LovePlusLoverAccessoryConversation AccessoryConversation { get; } = new LovePlusLoverAccessoryConversation();
        public uint Situation { get; private set; }
        //ScriptProcess +284 selects the plane channels for a later bgFadeIn.
        public uint BackgroundFadeTargetState { get; private set; }
        private Action<uint> restoreBackgroundFade;
        public void BindBackgroundFadeAtRoot(Action<uint> restore) => restoreBackgroundFade = restore;
        internal void RestoreBackgroundFadeAtRoot() => restoreBackgroundFade?.Invoke(BackgroundFadeTargetState);
        internal void SelectBackgroundFadeTarget(uint mode) => BackgroundFadeTargetState = BackgroundFadeTargetForMode(mode);
        public static uint BackgroundFadeTargetForMode(uint mode)
        {
            if (mode >= 13u || mode < 4u) return 1u;
            if (mode < 6u) return 3u;
            if (mode < 8u) return 4u;
            if (mode < 10u) return 2u;
            return 0u;
        }
        public uint BackgroundPeriodFlags { get; private set; }
        public uint BackgroundSeasonFlags { get; private set; }
        public sbyte Interrupt { get; private set; }
        public bool InterruptConsumed { get; private set; }
        public bool RepeatInterrupt { get; private set; }
        public void ConsumeInterrupt() { if (!RepeatInterrupt) InterruptConsumed = true; }
        internal void ResetInteractionForRoot() => RepeatInterrupt = InterruptConsumed = false;
        internal void ClearConsumedOnBackgroundChange()
        {
            if (!RepeatInterrupt) InterruptConsumed = false;
        }
        internal ScenarioCommandResult SetRepeatInterrupt(NativeCommandContext context)
        {
            if (context.Arguments.Count == 1) RepeatInterrupt = context.RequireLastArgument() != 0;
            return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
        }
        public bool CameraInterrupt { get; private set; }
        public bool BackgroundNameEnabled { get; set; } = true;
        public uint LipSyncMode { get; internal set; }
        public uint StudioGirl { get; internal set; } = uint.MaxValue;

        public LovePlusLoverScriptProcessState(byte replay = 0, IInteractionOwner interaction = null,
            Action<bool> refreshCamera = null, LovePlusLoverDateArchiveReader archiveReplay = null,
            byte? contextClockMode = null, byte? launchResourceSelector = null)
        {
            this.replay = replay;
            this.interaction = interaction;
            this.refreshCamera = refreshCamera;
            this.archiveReplay = archiveReplay;
            ContextClockMode = contextClockMode;
            LaunchResourceSelector = launchResourceSelector;
        }

        // 3f3968 inputs are produced by 3e7d88/3e7fa4 and VM+1da9.
        // The caller must supply those observations for a present interaction
        // owner; absence leaves the constructor's interrupt byte unchanged.
        public void InitializeInterrupt(bool scriptProhibited, sbyte scriptCallDepth, bool specialExit,
            ScenarioRuntime runtime = null)
        {
            if (interaction == null) return;
            if (scriptProhibited || replay != 0 || scriptCallDepth >= 5)
            {
                if (Interrupt != 0) interaction.DisableInterrupt(specialExit);
                Interrupt = 0;
            }
            else if (Interrupt == 0)
            {
                PublishInterruptBoost(runtime);
                interaction.InitializeInterrupt();
                Interrupt = 1;
            }
        }

        // 3f3a54: +25c is signed16; StudioModelManager+7c is its optional
        // scene CAMERA selector, written by26/27 ->3eb220 ->22d794.
        // It is not the heroine, clothing selector or loaded GLB model ID.
        public void ResolveSituation(int processBackground, int? cameraSelector)
        {
            this.processBackground = processBackground;
            sceneCameraSelector = cameraSelector.HasValue ? unchecked((short)cameraSelector.Value) : (int?)null;
            var background = unchecked((short)processBackground);
            uint situation = 0;
            if ((background >= 11078 && background <= 11093) ||
                (background >= 25000 && background <= 25005)) situation = 1;
            else if (cameraSelector.HasValue)
            {
                var camera = unchecked((short)cameraSelector.Value);
                switch (camera)
                {
                    case 7: case 8: case 9: case 26: case 92: case 93: case 94: case 111:
                    case 174: case 175: case 176: case 193:
                    case 10: case 11: case 12: case 27: case 28: case 29: case 95: case 96:
                    case 97: case 112: case 113: case 114: case 177: case 178: case 179:
                    case 194: case 195: case 196: situation = 2; break;
                    case 13: case 14: case 52: case 98: case 99: case 137: case 180:
                    case 181: case 219: situation = 3; break;
                }
            }
            if (background == -1 && !cameraSelector.HasValue && SkinshipControl != null)
            {
                Situation = 0;
                SkinshipControl.ClearResolvedSituation();
            }
            else SetSituation(situation);
        }

        //3eab44 retains the raw option masks, not resolved clock/season values.
        public void SetBackgroundFlags(uint period, uint season)
        {
            BackgroundPeriodFlags = period;
            BackgroundSeasonFlags = season;
        }

        public void SetBackground(int background, int resolvedBackground)
        {
            ClearConsumedOnBackgroundChange(); //3eab44 clears +313 when +314 is zero.
            CurrentBackground = resolvedBackground;
            ResolveSituation(background, sceneCameraSelector);
        }
        public void SetSceneCameraSelector(int? selector) => ResolveSituation(processBackground, selector);
        // Compatibility for old callers/fixtures whose parameter name preceded
        // recovery of the26/27 writer. The stored value was always camera+7c.
        public void SetVisibleModel(int? model) => SetSceneCameraSelector(model);
        //DatePlay3b1a94 reuses the process and calls3f4180. That start
        //recomputes288 through3f3a54, retaining25c/25e and scene camera+7c.
        public void RefreshSituation() => ResolveSituation(processBackground, sceneCameraSelector);

        // 239/242 clear +301, independently of the once-per-scene latch.
        internal void ClearLegacyInterrupt() => Interrupt = 0;

        internal void RestoreLegacyInterrupt(ScenarioRuntime runtime)
        {
            if (Interrupt == 0 || interaction == null) return;
            PublishInterruptBoost(runtime);
            interaction.InitializeInterrupt();
        }

        internal static ScenarioCommandResult ExecuteLegacyKissDrawMode(NativeCommandContext context,
            IScenarioMessageVisibilitySink message)
        {
            var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
            if (process?.interaction == null) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            var mode = context.Arguments.Count == 0 ? (byte)0 : unchecked((byte)context.RequireLastArgument());
            // 4041xx updates the Message before testing the manager's +58 child.
            message?.SetNativeMessageVisibility(context.Runtime, (byte)(mode is 0 or 5 ? 1 : 0));
            if (process.interaction is not LovePlusLoverSkinshipControlOwner control) return ScenarioCommandResult.Completed();
            control.SetLegacyKissDrawMode(context.Runtime, mode);
            return ScenarioCommandResult.Completed(1);
        }

        internal void StartLowerMotion(NativeCommandContext context, IScenarioSkinshipLowerMotionSource source)
        {
            if (context.Arguments.Count == 2 && context.Arguments[0] <= 1 && Replay == 0)
                SkinshipControl?.StartLowerMotion(context.RequireLastArgument(), source);
        }

        public void SetSituation(uint situation)
        {
            if (situation >= 4) return; //3e9cac unsigned guard
            Situation = situation;
            interaction?.SetSituation(situation);
        }

        public uint SetInterrupt(IReadOnlyList<uint> arguments, ScenarioRuntime runtime = null)
        {
            if (arguments.Count == 0 || replay != 0) return 1;
            if (interaction == null || Situation == 1 || Situation == 3) return 0;
            var enabled = arguments[arguments.Count - 1] != 0;
            if (Interrupt == (enabled ? 1 : 0)) return 1;
            if (enabled) PublishInterruptBoost(runtime);
            Interrupt = (sbyte)(enabled ? 1 : 0);
            if (enabled)
                interaction.EnableInterrupt(arguments.Count == 2 ? (bool?)(arguments[0] != 0) : null);
            else interaction.DisableInterrupt(false);
            return 1;
        }

        private void PublishInterruptBoost(ScenarioRuntime runtime)
        {
            //5789dc applies729110 only when initializing the actual+58 child.
            //Protocol fixtures without that child retain their explicit seam.
            var reaction = InteractionLegacyState;
            if (reaction == null || runtime == null) return;
            if (!ReferenceEquals(LovePlusScriptProcessCommands.GetProcess(runtime), this))
                throw new InvalidOperationException("The interrupt initializer has a different Process.");
            reaction.ReserveBoost50 = LovePlusSpotMoodCommands.Resolve(runtime);
        }

        internal void SetCameraInterrupt(bool enabled)
        {
            CameraInterrupt = enabled;
            refreshCamera?.Invoke(enabled);
        }

        internal static ScenarioCommandResult ExecuteKissResourceCommand(NativeCommandContext context) =>
            ExecuteKissResourceCommand(context, LovePlusScriptProcessCommands.GetProcess(context.Runtime));

        private static ScenarioCommandResult ExecuteKissResourceCommand(NativeCommandContext context,
            LovePlusLoverScriptProcessState process)
        {
            // 404290 / 4042bc distinguish an absent Process from an absent +110.
            if (process == null) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            if (process.interaction == null) return ScenarioCommandResult.Completed();
            var owner = process.interaction as IInteractionResourceOwner ??
                throw new NotSupportedException("The present legacy interaction owner has no resource lifecycle.");
            // The VM registers 875 when this handler returns. Only state 6 polls its resource predicate.
            return ScenarioCommandResult.Completed(context.Operation.function_id == 875 ?
                owner.AcquireResources() : owner.ReleaseResources());
        }

        internal static IReadOnlyList<uint> KissStateCommands { get; } =
            Array.AsReadOnly(new uint[] { 239, 241, 242, 243, 244, 245, 247, 248, 249, 250, 252, 254, 255, 260, 261, 263, 265, 266, 267,
                268, 269, 270, 273, 275, 279, 280, 1041 });

        internal static ScenarioCommandResult ExecuteKissStateCommand(NativeCommandContext context) =>
            ExecuteKissStateCommand(context, LovePlusScriptProcessCommands.GetProcess(context.Runtime));

        private static ScenarioCommandResult ExecuteKissStateCommand(NativeCommandContext context,
            LovePlusLoverScriptProcessState process)
        {
            var id = context.Operation.function_id;
            var argc = (uint)context.Arguments.Count;
            var manager = process?.interaction;

            // 402d28 clears the accumulator for these two queries, even when the manager is absent.
            if (id == 263) return ScenarioCommandResult.Completed(argc > 0 && manager != null ? 1u : 0u);
            if (id == 280)
                return ScenarioCommandResult.Completed((manager as IInteractionEventKindOwner)?.ReadKissEventKind() ?? 0);
            if (manager == null || id == 266 && argc < 2) return ScenarioCommandResult.Completed(argc);
            if (id is 239 or 242) process.ClearLegacyInterrupt();
            if (id == 242) return ScenarioCommandResult.Completed(1);
            if (id == 254)
            {
                process.RestoreLegacyInterrupt(context.Runtime);
                return ScenarioCommandResult.Completed();
            }
            if (id == 241)
                return ScenarioCommandResult.Completed((manager as LovePlusLoverSkinshipControlOwner)?.ReadKissBootMode() ?? 0);
            if (id == 269)
                return ScenarioCommandResult.Completed((manager as IInteractionKissCounterOwner)?.RecordDontKiss(context.GameState) ?? 0);
            if (id == 279)
            {
                var kind = argc == 0 ? (byte)0 : unchecked((byte)context.RequireLastArgument());
                return ScenarioCommandResult.Completed((manager as IInteractionEventKindOwner)?.SetKissEventKind(kind) ?? 0);
            }
            if (manager is LovePlusLoverSkinshipControlOwner control)
                return ScenarioCommandResult.Completed(control.ExecuteLegacyKissState(context));

            // 403ec8 dereferences +58 directly after finding +110. Represent the invalid
            // native object state explicitly without reading arbitrary memory.
            if (id == 275) throw new NotSupportedException("kissGetApproachType requires the legacy control child.");
            return ScenarioCommandResult.Completed();
        }

        public void ConfigureSeasonalSpotChoices(NativeCommandRegistry commands, Action<int, string> setText,
            LovePlusFriendMailTextCatalog text)
        {
            // The seasonal event's nested calls share the original +316/+318 list.
            var seasonalSpots = new List<short>(3);
            void PublishSpotLabel(int slot, short spot)
            {
                var row = spot switch
                {
                    0x1c9 => 0x1a,
                    0x1ca => 0x1b,
                    0x1ce => 0x1c,
                    0x1cf => 0x1e,
                    0x1d0 => 0x1d,
                    _ => -1
                };
                if (row >= 0) setText(slot, text.Resolve(0xb201, row));
            }

            commands.Register(1098, context =>
            {
                seasonalSpots.Clear();
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(1099, context =>
            {
                if (context.Arguments.Count == 1 && seasonalSpots.Count < 3)
                {
                    var spot = unchecked((short)context.RequireLastArgument());
                    PublishSpotLabel(24 + seasonalSpots.Count, spot);
                    seasonalSpots.Add(spot);
                }
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(1100, _ => ScenarioCommandResult.Completed((uint)seasonalSpots.Count), replace: true);
            commands.Register(1101, context =>
            {
                if (context.Arguments.Count != 1) return ScenarioCommandResult.Completed(0);
                var index = unchecked(context.RequireLastArgument() - 1u);
                var result = uint.MaxValue;
                if (index < (uint)seasonalSpots.Count)
                {
                    var spot = seasonalSpots[(int)index];
                    PublishSpotLabel(43, spot);
                    seasonalSpots.RemoveAt((int)index);
                    result = unchecked((uint)spot);
                }
                for (var i = 0; i < seasonalSpots.Count; i++) PublishSpotLabel(24 + i, seasonalSpots[i]);
                return ScenarioCommandResult.Completed(result);
            }, replace: true);
        }

        public void Configure(NativeCommandRegistry commands) => Configure(commands, null);

        // Scene owners can revoke callbacks without changing original command
        // semantics for DatePlay and other independently managed processes.
        internal void Configure(NativeCommandRegistry commands, Action<NativeCommandContext> validateBinding)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            void Register(uint id, NativeCommandHandler handler, bool replace)
            {
                commands.Register(id, context =>
                {
                    validateBinding?.Invoke(context);
                    if (id is 214 or 215 or 238 or 522 or 523 or 524 or 601 or 796 or 802 or 803 or
                        963 or 964 or 1063 or 1064 or 1163 or 1164)
                        LovePlusScriptProcessCommands.ValidateCommandOwner(context, this);
                    return handler(context);
                }, replace: replace);
            }
            foreach (var native in new uint[] { 802, 803 })
                Register(native, context => LovePlusLoverRoomEventCommands.Execute(context, this), replace: true);
            Register(1000, c => ScenarioCommandResult.Completed(LovePlusLoverGiftSession.ReadPresentItem(
                true, replay, archiveReplay != null, archiveReplay?.RecordEnabled,
                c.Arguments.Count, archiveReplay == null ? null : (Func<uint>)ReadArchivedPresent)), replace: true);
            Register(1063, c => ExecutePresentSlot(c, this), replace: true);
            Register(1064, c => ExecutePresentSlot(c, this), replace: true);
            foreach (var native in KissStateCommands)
                Register(native, context =>
                {
                    LovePlusScriptProcessCommands.ValidateCommandOwner(context, this);
                    return ExecuteKissStateCommand(context, this);
                }, replace: true);
            Register(1164, SetRepeatInterrupt, replace: true);
            Register(1163, c =>
            {
                //404484: only arity1/2 and a present manager reach579894.
                //Absent process/manager leaves the arity accumulator unchanged.
                if (c.Arguments.Count < 1 || c.Arguments.Count > 2 || interaction == null)
                    return ScenarioCommandResult.Completed((uint)c.Arguments.Count);
                var owner = interaction as IInteractionStarEffectOwner ??
                    throw new NotSupportedException("The present ordinary input owner has no star-effect binding.");
                return ScenarioCommandResult.Completed(owner.CreateStarEffect(c,
                    unchecked((short)c.RequireLastArgument()), c.Arguments.Count != 2 || c.RequireArgument(0) != 0));
            }, replace: true);
            Register(601, c =>
                SetUmbrellaMode(c), replace: true);
            foreach (var native in new uint[] { 875, 876 })
                Register(native, context =>
                {
                    LovePlusScriptProcessCommands.ValidateCommandOwner(context, this);
                    return ExecuteKissResourceCommand(context, this);
                }, replace: true);
            Register(1087, c => ScenarioCommandResult.Completed(BackgroundPeriodFlags), replace: true);
            Register(1088, c => ScenarioCommandResult.Completed(BackgroundSeasonFlags), replace: true);
            Register(214, c =>
            {
                if (c.Arguments.Count > 0) SetSituation(c.RequireLastArgument());
                return ScenarioCommandResult.Completed((uint)c.Arguments.Count);
            }, replace: true);
            Register(215, c => ScenarioCommandResult.Completed(Situation), replace: true);
            Register(231, c => ScenarioCommandResult.Completed(Situation == 1 ? 1u : 0u), replace: true);
            Register(522, c =>
            {
                if (c.Arguments.Count > 0 && replay == 0)
                {
                    SetCameraInterrupt(c.RequireLastArgument() != 0);
                    //3eee90 writes300 then3f2edc refreshes the optional camera
                    //controller. A present controller must apply its own busy,
                    //script308/e8 and visibility gates to this requested value.
                }
                return ScenarioCommandResult.Completed((uint)c.Arguments.Count);
            }, replace: true);
            Register(523, c => ScenarioCommandResult.Completed(SetInterrupt(c.Arguments, c.Runtime)), replace: true);
            Register(524, c => ScenarioCommandResult.Completed(unchecked((uint)Interrupt)), replace: true);
            //238 is a distinct Renewal+f5 byte via the third dispatcher,
            //not ScriptProcess+288. In particular it must not change215.
            Register(238, c => ScenarioCommandResult.Completed(c.Arguments.Count == 0 || interaction == null
                ? 0u : interaction.ChangeSkinshipSituation(unchecked((sbyte)c.RequireLastArgument()))), replace: true);
            // 402d28 leaves the return slot unchanged for both statements;
            // the original LOAD/PUSH arity marker is its incoming accumulator.
            Register(963, c =>
            {
                if (interaction is IInteractionModePointOwner owner)
                    owner.AddModePoint(c.Arguments.Count == 0 ? (byte)0 : unchecked((byte)c.RequireLastArgument()),
                        c.Arguments.Count < 2 ? (short)0 : unchecked((short)c.Arguments[c.Arguments.Count - 2]));
                return ScenarioCommandResult.Completed((uint)c.Arguments.Count);
            }, replace: true);
            Register(964, c =>
            {
                if (interaction is IInteractionModePointOwner owner)
                    owner.ClearModePoint(c.Arguments.Count == 0 ? (byte)0 : unchecked((byte)c.RequireLastArgument()));
                return ScenarioCommandResult.Completed((uint)c.Arguments.Count);
            }, replace: true);
            Register(796, c => ScenarioCommandResult.Completed(interaction == null ? 0u :
                unchecked((uint)interaction.ReadModePoint(c.Arguments.Count == 0 ? (byte)0 :
                    unchecked((byte)c.RequireLastArgument())))), replace: true);
        }
    }
}
