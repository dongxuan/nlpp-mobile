using System;

namespace LovePlus.Scenario
{
    /// <summary>Independent TripModeStart/TripHome transaction. The start
    /// boundary stores both outfits and two diary days before TripHome opens.
    /// Callers publish only an explicit completed boundary; no source owner is
    /// modified while preparing or running a script.</summary>
    public sealed partial class LovePlusLoverTravelSession : IDisposable
    {
        private readonly LovePlusLoverTravelEventResolver events;
        private readonly LovePlusPlayerProfile profile;
        private readonly int travelGirl;
        private ScenarioRuntime runtime;
        private IScenarioBackgroundIdentitySource scriptBackground;
        private ulong activeToken;
        private ulong debugDirectToken;
        private DateTime debugDirectClock;
        private readonly LovePlusLoverTravelInputRecorder recordedInputs = new LovePlusLoverTravelInputRecorder();
        public bool IsDebugDirectScript => debugDirectToken != 0;
        public ScenarioGameState State { get; }
        public LovePlusProgressionState Progression { get; }
        public LovePlusStoryModeState Story { get; }
        public DateTime Departure { get; }
        public DateTime? Appointment { get; }
        public int Kind { get; }
        public int ArchiveIndex { get; }
        public LovePlusLoverTravelState Archive { get; }
        public LovePlusLoverTravelQueue Queue { get; private set; }
        public bool HomeOpened { get; private set; }
        public bool HasActiveScript => runtime != null;
        public bool IsDisposed { get; private set; }

        public LovePlusLoverTravelSession(ScenarioGameState sourceState, LovePlusProgressionState sourceProgression,
            LovePlusStoryModeState sourceStory, DateTime clock, LovePlusFriendConditionDatabase database,
            LovePlusLoverTravelState sharedArchive = null)
            : this(sourceState, sourceProgression, sourceStory, clock, database, false, sharedArchive) { }

        public static LovePlusLoverTravelSession Resume(ScenarioGameState state, LovePlusProgressionState progression,
            LovePlusStoryModeState story, DateTime clock, LovePlusFriendConditionDatabase database) =>
            new LovePlusLoverTravelSession(state, progression, story, clock, database, true);

        /// <summary>Explicit isolated debug session for directly testing a specific travel script (e.g. TripDream).</summary>
        public static LovePlusLoverTravelSession CreateDebugDirectScript(
            ScenarioGameState state,
            LovePlusProgressionState progression,
            LovePlusStoryModeState story,
            DateTime departureClock,
            DateTime scriptClock,
            ulong token,
            LovePlusFriendConditionDatabase database)
        {
            if (token == 0) throw new ArgumentOutOfRangeException(nameof(token));
            var session = new LovePlusLoverTravelSession(state, progression, story, departureClock, database, false);
            session.OpenHome(departureClock);
            session.debugDirectToken = token;
            session.debugDirectClock = scriptClock;
            return session;
        }

        private LovePlusLoverTravelSession(ScenarioGameState sourceState, LovePlusProgressionState sourceProgression,
            LovePlusStoryModeState sourceStory, DateTime clock, LovePlusFriendConditionDatabase database, bool resume,
            LovePlusLoverTravelState sharedArchive = null)
        {
            if (sourceState == null || sourceProgression == null || sourceStory == null || database == null)
                throw new ArgumentNullException();
            State = ScenarioGameState.FromSnapshot(sourceState.CaptureSnapshot());
            Progression = LovePlusProgressionState.FromSnapshot(sourceProgression.CaptureSnapshot());
            Story = LovePlusStoryModeState.FromSnapshot(sourceStory.CaptureSnapshot());
            profile = Story.Profile;
            var lover = Progression.LoverMode;
            travelGirl = lover.GirlId;
            events = new LovePlusLoverTravelEventResolver(database);
            Archive = (sharedArchive ?? Story.LoverTravel)?.Copy() ?? LovePlusLoverTravelState.CreateNew();
            if (resume)
            {
                Kind = checked((int)State.ReadU8Flag(0x0400083b));
                var index = State.ReadU8Flag(0x04000889);
                ArchiveIndex = index > 5 ? 0 : (int)index; //4c3174/43c104
                if (!lover.IsActive || !Archive.CurrentStarted.HasValue || Kind < 1 || Kind > 3)
                    throw new InvalidOperationException("No active original travel save exists.");
                var record = Archive.Record(lover.GirlId, ArchiveIndex);
                if (record.status != 1 || record.kind != Kind) throw new InvalidOperationException("Active travel archive does not match its persistent task flags.");
                Departure = Archive.CurrentStarted.Value;
                Appointment = null; //The consumed slot3 date is not retained by the original active task.
                return;
            }
            if (State.ReadU8Flag(0x0400083b) != 0) throw new InvalidOperationException("An active travel task must be resumed, not started again.");
            var appointment = lover.Appointments?.Record(3);
            if (!lover.IsActive || !lover.CharacterType.HasValue || !lover.Feeling.HasValue ||
                lover.Appearance == null || lover.FashionRelationship == null || lover.Inventory == null ||
                appointment?.Date == null || Story.LoverDiary == null)
                throw new InvalidOperationException("Travel requires the actual Lover, slot3 appointment, wardrobe and diary owners.");
            var gate = LovePlusLoverTravelStart.EvaluateDeparture(appointment.Date.Value, appointment.Status, clock);
            if (!gate.CanDepart) throw new InvalidOperationException("Original travel departure gate is not open.");
            Kind = checked((int)State.ReadU8Flag(0x04000885));
            if (Kind < 1 || Kind > 3) throw new InvalidOperationException("Original scheduled travel kind is missing.");
            Departure = DateTime.SpecifyKind(clock, DateTimeKind.Unspecified);
            Appointment = appointment.Date.Value;
            var charm = unchecked((short)new LovePlusPlayerAbilityState(State).Get(3));
            var count = (int)State.ReadU8Flag(0x04000885u + (uint)Kind);
            Func<int, bool> owns = id => lover.Inventory.TryReadSecondaryOwned(id, out var value) ? value :
                throw new InvalidOperationException("Original secondary item ownership is unavailable.");
            Func<int, bool> ownsSpecial = lover.Inventory.ReadDateAccessoryOwnership;
            var first = LovePlusLoverTravelCoordinate.Prepare((uint)lover.GirlId, Kind, 0, Departure, count,
                lover.CharacterType.Value, lover.Feeling.Value, lover.Appearance, lover.FashionRelationship,
                owns, ownsSpecial, State.NextRandom, 1, charm, State.ReadBitFlag(0x0400069e) != 0);
            var second = LovePlusLoverTravelCoordinate.Prepare((uint)lover.GirlId, Kind, 1, Departure, count,
                lover.CharacterType.Value, lover.Feeling.Value, lover.Appearance, lover.FashionRelationship,
                owns, ownsSpecial, State.NextRandom, 1, charm, State.ReadBitFlag(0x0400069e) != 0, first.Casual);
            NormalizeArchiveOutfit(first.Visible);
            NormalizeArchiveOutfit(second.Visible);
            lover.Appointments.Clear(3);
            LovePlusLoverTravelFlags.ResetForDeparture(State, lover.GirlId, Kind);
            State.WriteU8Flag(0x0400083b, (uint)Kind);
            var archivedContext = LovePlusLoverDiaryContextSnapshot.Capture(profile, Progression, State);
            if (LovePlusLoverHerNameSession.TryReadName(State, lover, lover.GirlId, out var heroineName)) archivedContext.record_50 = heroineName;
            ArchiveIndex = Archive.Begin(lover.GirlId, Kind, Departure, archivedContext,
                LovePlusLoverPlayerNameSession.CaptureArchive(State), first.Visible, second.Visible);
            State.WriteU8Flag(0x04000889, (uint)ArchiveIndex);
            var diary = Story.LoverDiary.Copy();
            foreach (var day in LovePlusLoverTravelStart.CreateDiaryPlan(Appointment.Value)) diary.ReplaceArchivedDay(day);
            Story.CommitLoverDiary(diary);
            Story.CommitLoverTravel(Archive);
        }

        private static void NormalizeArchiveOutfit(LovePlusCoordinateAppearance appearance)
        {
            //412c74 removes the first matching temporary item only.
            for (var i = 0; i < 7; i++)
            {
                var item = appearance.Items[i];
                if (item >= 0x171 && item <= 0x179 || item >= 0x181 && item <= 0x183)
                { appearance.Items[i] = -1; return; }
            }
        }

        //TripModeHome initialization4c43c4 sets zero day to1 after its start
        //save has completed. Kept distinct from the preceding save boundary.
        public void OpenHome(DateTime clock)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(LovePlusLoverTravelSession));
            if (HomeOpened) throw new InvalidOperationException("Travel Home is already open.");
            if (State.ReadU8Flag(0x0400083c) == 0) State.WriteU8Flag(0x0400083c, 1);
            PrepareHomeOutfit();
            HomeOpened = true;
            Refill(clock);
        }
        public void Refill(DateTime clock)
        {
            if (IsDisposed || !HomeOpened || HasActiveScript || ReturnNoticePending || ReturnCompleted) throw new InvalidOperationException("Travel queue needs an idle TripHome owner.");
            Queue = events.Refill(Progression.LoverMode.GirlId, Kind, State.ReadU8Flag(0x0400083c), clock,
                new LovePlusLoverTravelConditionContext(State, Progression, profile, clock, Departure, true));
        }
        public ulong DueToken(DateTime clock)
        {
            if (IsDisposed || !HomeOpened || HasActiveScript || ReturnNoticePending || ReturnCompleted) throw new InvalidOperationException("Travel queue is not idle.");
            if (!Queue.IsFirstValid(clock)) Refill(clock);
            return Queue.RemainingSeconds(clock) == 0 ? Queue.FirstToken : 0;
        }
        public void BindScript(ScenarioRuntime value, ulong token, DateTime clock, IScenarioBackgroundIdentitySource background = null)
        {
            if (value == null || !ReferenceEquals(value.GameState, State) || runtime != null || token == 0 ||
                (IsDebugDirectScript ? token != debugDirectToken || clock != debugDirectClock
                    : IsReplay ? token != ReplayToken || clock != ReplayClock || replayBound : token != DueToken(clock)))
                throw new InvalidOperationException("Travel script must be the current due original queue entry in this transaction.");
            if (value.LoverScriptProcess != null && !ReferenceEquals(value.LoverScriptProcess, Process))
                throw new InvalidOperationException("Travel VM already owns another ScriptProcess.");
            var liveRoot = !IsReplay && !IsDebugDirectScript && Process.Replay == 0;
            if (liveRoot && (value.Status != ScenarioRuntimeStatus.Idle ||
                !Progression.LoverMode.IsActive || Progression.LoverMode.GirlId != travelGirl))
                throw new InvalidOperationException("Travel requires an idle VM and the original active partner.");
            runtime = value; activeToken = token; replayBound = IsReplay;
            value.LoverScriptProcess = Process;
            value.BindScriptInputs(clock, profile);
            void ValidateScriptOwners()
            {
                if (IsDisposed || !HasActiveScript || !ReferenceEquals(runtime, value) ||
                    !ReferenceEquals(value.LoverScriptProcess, Process))
                    throw new InvalidOperationException("Travel state belongs to the actual active B5 Process.");
            }
            LovePlusLoverRtcEventCommands.BindHistory(value, ValidateScriptOwners);
            var flags = LovePlusSharedFlagProcessOwners.ForProgression(value, Progression, 0, Process.Replay, ValidateScriptOwners);
            if (IsDebugDirectScript) flags.ClockStatistics = null;
            LovePlusSharedFlagProcessOwners.BindInputs(value, flags);
            LovePlusFoodProgressionCommands.BindProcess(value, ValidateScriptOwners);
            LovePlusRelationshipParameterCommands.Bind(value, new LovePlusRelationshipParameterCommands.Inputs
            {
                Replay = Process.Replay, ContextMode = 0, Lover = Progression.LoverMode,
                Friends = Progression.Relationship, PlayerState = State, PlayerAxes = Progression.FriendMode.MailCallbacks,
                Validate = ValidateScriptOwners
            });
            LovePlusGiftInventoryCommands.Bind(value,
                LovePlusGiftInventoryCommands.ForProcess(value, Progression, Process.Replay, 0, 1, ValidateScriptOwners));
            scriptBackground = background;
            value.NativeCommandExecuted += ObserveScriptNative;
            if (!IsReplay) recordedInputs.Clear(); //5a0008;3f4180 resets the actual315 at root start.
            recordedSwimsuit = null; //5a005c resets the same script's +d0 recorder.
            BindMemorialInputArchive();
            BindTravelAccessoryCommands(value);
            LovePlusTravelPreparationCommands.Bind(value, new LovePlusTravelPreparationCommands.Inputs
            {
                Replay = Process.Replay,
                Lover = Progression.LoverMode,
                Validate = () =>
                {
                    if (IsDisposed || !ReferenceEquals(runtime, value) || !ReferenceEquals(value.LoverScriptProcess, Process))
                        throw new InvalidOperationException("Travel preparation belongs to a retired ScriptProcess.");
                }
            });
            if (!IsReplay) value.ExecutionResumed += RecordChoice;
            value.ScriptClockHour = (byte)clock.Hour;
            value.ScriptWeather = State.NativeWeather.weather;
            value.LoverHistoryGirl = Progression.LoverMode.GirlId;
            value.LoverHistoryDate = clock;
            // 4c3174 case 8 runs for each due TripHome root, before its first
            // instruction. Only the private transaction sees this until case 9.
            if (liveRoot) Progression.LoverMode.ApplyTravelScriptFeeling();
        }
        private void ObserveScriptNative(NativeCommandContext context, ScenarioCommandResult result)
        {
            if (context.Operation.function_id != 55 || context.Arguments.Count == 0) return;
            if (!(scriptBackground is IScenarioBackgroundSituationSource situation))
                throw new InvalidOperationException("Travel background command requires the actual resolved background owner.");
            Process.SetBackgroundFlags(context.Arguments.Count >= 2 ? context.RequireArgument(context.Arguments.Count - 2) : 0u,
                context.Arguments.Count >= 3 ? context.RequireArgument(context.Arguments.Count - 3) : 0u);
            Process.SetBackground(situation.CurrentSituationBackground, scriptBackground.CurrentScriptBackground);
        }
        private void RecordChoice(ScenarioAsyncTicket ticket, uint value)
        {
            //3e9af0 non-replay normal selection ->5a017c. These are replay
            //input bytes, not map location IDs, despite the old archive label.
            if (ticket.Kind == ScenarioTicketKind.Choice && LovePlusProcessSelectionLogCommands.IsEnabled(runtime) && recordedInputs.Count < 36)
                recordedInputs.RecordByte(unchecked((byte)value));
        }
        public void CompleteScript(DateTime clock) =>
            CompleteScript(clock, LovePlusLoverTravelTables.LogIndex(Progression.LoverMode.GirlId, Kind),
                recordedInputs.Capture());

        private void CompleteScript(DateTime clock, ulong[] originalScriptIndex, byte[] locations)
        {
            if (IsReplay || runtime == null || runtime.Status != ScenarioRuntimeStatus.Completed)
                throw new InvalidOperationException("Travel recording requires the original VM to finish.");
            Archive.SetCurrentToken(activeToken); //4c3174 case9: only after the VM has finished.
            fashionCheck?.End();
            Archive.RecordCompletedScript(Progression.LoverMode.GirlId, ArchiveIndex, clock, activeToken,
                originalScriptIndex, recordedSwimsuit, locations);
            recordedSwimsuit = null;
            Story.CommitLoverTravel(Archive);
            runtime.ExecutionResumed -= RecordChoice;
            runtime.NativeCommandExecuted -= ObserveScriptNative;
            scriptBackground = null;
            runtime = null; activeToken = 0;
            DisposeScriptResources();
            Refill(clock);
        }
    }
}
