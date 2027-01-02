using System;
using System.Runtime.CompilerServices;

namespace LovePlus.Scenario
{
    /// <summary>
    /// Persisted original owners used by dream conditions. Native-value keys are
    /// saved by ScenarioGameState. Only a genuinely new save may construct zeros;
    /// legacy saves without these owners retain unavailable historical values.
    /// </summary>
    public sealed partial class LovePlusLoverStatisticsState
    {
        public const uint AvailabilityKey = 0x4C530000u;
        public const uint DateCountKey = AvailabilityKey + 1;
        public const uint CallingDateCountKey = AvailabilityKey + 2;
        public const uint DateStateKey = AvailabilityKey + 3;
        public const uint QuizCountKey = AvailabilityKey + 4;
        public const uint QuizCorrectCountKey = AvailabilityKey + 5;
        public const uint ClockCounterA4Key = AvailabilityKey + 8;
        public const uint ClockCounterE0Key = AvailabilityKey + 9;
        public const uint ClockCounterF4Key = AvailabilityKey + 10;
        public const uint ContactDaysKey = AvailabilityKey + 11;
        public const uint ContactKindKey = AvailabilityKey + 12;
        public const uint ContactOccurredKey = AvailabilityKey + 13;
        public const uint DateEvaluationKey = AvailabilityKey + 14;
        public const uint DateHistoryAvailableKey = AvailabilityKey + 19;
        public const uint DateEvaluationAvailableKey = AvailabilityKey + 20;
        public const uint ClockCounterB8AvailableKey = AvailabilityKey + 21;
        public const uint DateYearKey = AvailabilityKey + 22;
        public const uint DateMonthKey = AvailabilityKey + 23;
        public const uint DateDayKey = AvailabilityKey + 24;
        public const uint ClockCounterB8Key = AvailabilityKey + 25;
        public const uint FriendCompletedDayKey = AvailabilityKey + 26;
        public const uint MiniGameKey = AvailabilityKey + 16;
        public const uint QuizHistoryKey = AvailabilityKey + 200;
        public const uint ContactKey = AvailabilityKey + 32;
        private readonly ScenarioGameState state;
        private static readonly int[] ContactSpots = { 1, 2, 3, 4, 101, 102, 201, 202, 203, 204, 301, 304, 305, 306, 303, 302, 401, 404, 402, 103, 405, 406, 205, 403, 10201, 10202, 10203, 10204, 10205, 10206, 10401, 10402, 10403, 10404, 10406, 10405, 10407, 11001, 11002, 11003, 11004, 11005, 11006, 1, 10704, 10705, 10706, 10707, 11401, 11402, 11403, 11404, 11201, 11202, 11101, 11102, 11103, 11104, 11501, 11502, 11701, 11702, 11703, 11601, 11602, 11603, 12001, 12002, 12003, 10501, 10502, 10503, 104, 10601, 10602, 10603, 604, 603, 11801, 11802, 11803, 11902, 11901, 11903, 10901, 10902, 10903 };

        public LovePlusLoverStatisticsState(ScenarioGameState state)
        {
            this.state = state ?? throw new ArgumentNullException(nameof(state));
        }

        public bool IsAvailable => state.ReadNativeValue(AvailabilityKey) == 1;

        // 499c04/498ffc, 4916ac, 49c348 and 3e66a8 original constructors.
        public void InitializeNewSave()
        {
            // Derive the exact constructor-owned keys on an empty owner first.
            // Even a residual zero is historical data, not permission to reset.
            var fresh = new ScenarioGameState();
            new LovePlusLoverStatisticsState(fresh).InitializeNewSaveCore();
            var records = fresh.SnapshotNativeValues();
            foreach (var pair in records)
                if (state.TryReadNativeValue(pair.Key, out _))
                    throw new InvalidOperationException("Statistics already contains complete or partial historical records.");
            foreach (var pair in records) state.WriteNativeValue(pair.Key, pair.Value);
        }

        private void InitializeNewSaveCore()
        {
            if (IsAvailable) throw new InvalidOperationException("Statistics already initialized.");
            var anger = new LovePlusLoverDateAngerState(state);
            var neglect = new LovePlusLoverDateNeglectState(state);
            anger.EnsureCanInitializeNewSave();
            neglect.EnsureCanInitializeNewSave();
            new LovePlusLoverEventDateHistory(state).InitializeNewSave();
            anger.InitializeNewSave();
            neglect.InitializeNewSave();
            InitializeDateLocationsNewSave();
            InitializeDateResultsNewSave();
            InitializeReturnAppearanceNewSave();
            InitializePlayerRoomNewSave();
            InitializeAttendanceNewSave();
            InitializeInvitationClockNewSave();
            InitializeCallingDateNewSave();
            InitializeLoginNewSave();
            InitializeClockTotals();
            InitializeCallingNameCountNewSave();
            InitializeQuizRecordNewSave();
            state.WriteNativeValue(DateCountKey, 0);
            state.WriteNativeValue(CallingDateCountKey, 0);
            state.WriteNativeValue(DateStateKey, 2);
            state.WriteNativeValue(QuizCountKey, 0);
            state.WriteNativeValue(QuizCorrectCountKey, 0);
            for (uint i = 0; i < 3; i++) state.WriteNativeValue(MiniGameKey + i, 0);
            new LovePlusLoverMiniGameRecords(state).InitializeNewSave();
            for (uint i = 0; i < ContactSpots.Length; i++) state.WriteNativeValue(ContactKey + i, 0);
            for (uint i = 8; i <= 13; i++) state.WriteNativeValue(AvailabilityKey + i, 0);
            for (uint i = 0; i < 20; i++) state.WriteNativeValue(QuizHistoryKey + i, 65535);
            state.WriteNativeValue(DateEvaluationKey, 0);
            for (uint i = 19; i <= 21; i++) state.WriteNativeValue(AvailabilityKey + i, 1);
            for (uint i = 22; i <= 25; i++) state.WriteNativeValue(AvailabilityKey + i, 0);
            state.WriteNativeValue(FriendCompletedDayKey, 0);
            state.WriteNativeValue(AvailabilityKey, 1);
        }

        public bool TryRead(uint selector, uint argument, out uint value)
        {
            value = 0;
            if (selector == 7 || selector == 8) return TryReadAttendance(selector, out value);
            if (!IsAvailable && selector != 159 && selector != 160 && selector != 171) return false;
            switch (selector)
            {
                case 53: return state.TryReadNativeValue(ClockCounterA4Key, out value);
                case 150: return state.TryReadNativeValue(DateCountKey, out value);
                case 151: return state.TryReadNativeValue(CallingDateCountKey, out value);
                case 159:
                    if (state.ReadNativeValue(DateEvaluationAvailableKey) != 1) return false;
                    return state.TryReadNativeValue(DateEvaluationKey, out value);
                case 160:
                    if (state.ReadNativeValue(ClockCounterB8AvailableKey) != 1) return false;
                    return state.TryReadNativeValue(ClockCounterB8Key, out value);
                case 183:
                    if (!state.TryReadNativeValue(ContactDaysKey, out var days)) return false;
                    value = (ushort)days; return true;
                case 171: return TryReadCallingDateFeeling(out value);
                case 186:
                    if (argument >= ContactSpots.Length) return false;
                    return state.TryReadNativeValue(ContactKey + argument, out value);
                case 203: return state.TryReadNativeValue(QuizCountKey, out value);
                case 204: return state.TryReadNativeValue(QuizCorrectCountKey, out value);
                case 220:
                    if (argument > 2) return false;
                    // Predicate order differs from original minigame kind order.
                    return state.TryReadNativeValue(MiniGameKey + (argument == 2 ? 0 : argument + 1), out value);
                default: return false;
            }
        }

        // 40628c/9b compares the 05:00-adjusted condition day with date owner+90/94/95.
        public bool TryWasDateStartedOn(DateTime conditionDate, out bool result)
        {
            result = false;
            if (state.ReadNativeValue(DateHistoryAvailableKey) != 1) return false;
            if (!state.TryReadNativeValue(DateYearKey, out var year) || !state.TryReadNativeValue(DateMonthKey, out var month) ||
                !state.TryReadNativeValue(DateDayKey, out var day)) return false;
            var date = conditionDate.Hour < 5 ? conditionDate.Date.AddDays(-1) : conditionDate.Date;
            result = year == date.Year && month == date.Month && day == date.Day;
            return true;
        }

        // 3b17d4: actual non-preview date scene starts, before date activities.
        // 4996d0 copies its calendar record and clock primitive+b4 resets to zero.
        public void RecordDateStarted(DateTime date)
        {
            RecordDateStarted(LovePlusLoverDateStageRules.Clock.FromDateTime(date));
        }

        // 499770: the completed real date's evaluation is accepted only below five.
        public bool RecordDateEvaluation(uint evaluation)
        {
            if (evaluation >= 5) return false;
            state.WriteNativeValue(DateEvaluationKey, evaluation);
            state.WriteNativeValue(DateEvaluationAvailableKey, 1);
            return true;
        }

        public bool TryReadClockFeelingOwners(out uint counterA4, out uint counterE0, out uint counterF4,
            out ushort contactDays, out int contactKind)
        {
            counterA4 = counterE0 = counterF4 = 0; contactDays = 0; contactKind = 0;
            if (!IsAvailable || !state.TryReadNativeValue(ClockCounterA4Key, out var a4) ||
                !state.TryReadNativeValue(ClockCounterE0Key, out var e0) || !state.TryReadNativeValue(ClockCounterF4Key, out var f4) ||
                !state.TryReadNativeValue(ContactDaysKey, out var days) || !state.TryReadNativeValue(ContactKindKey, out var kind) ||
                !state.TryReadNativeValue(ContactOccurredKey, out _)) return false;
            counterA4 = a4; counterE0 = e0; counterF4 = f4; contactDays = (ushort)days; contactKind = unchecked((int)kind);
            return true;
        }

        // 3ec020: on resets the shared Process+70 counter even without a model.
        // The preceding current-girl check and the Process+90 date records are independent.
        internal static void RecordScriptAppearance(ScenarioRuntime runtime)
        {
            if (!LovePlusSharedFlagCommands.TryGetBoundInputs(runtime, out var input) ||
                !input.ProcessPresent || input.Replay != 0 || input.PlayerPresent != true ||
                input.ClockStatistics == null) return;
            input.Validate?.Invoke();
            var statistics = input.ClockStatistics;
            if (!ReferenceEquals(statistics.state, runtime.GameState) ||
                runtime.LoverDateStageContext?.IsCommandExecutionRetired == true)
                throw new InvalidOperationException("The script statistics belong to a different state or retired stage.");
            if (statistics.TryRead(53, 0, out _))
                statistics.state.WriteNativeValue(ClockCounterA4Key, 0);
        }

        // 4d10b8 invokes counter virtual+10 after the clock/feeling tick.
        public bool TryAdvanceClockCounters(uint elapsedDays)
        {
            // Validate late owners before an earlier counter publishes its Add.
            var progressDays = new LovePlusProgressDayCounterState(state);
            var progressKnown = progressDays.ReadNullable().HasValue;
            TryReadCallingDateClock(out _);
            foreach (var offset in ClockTotalsOffsets) TryReadClockTotal(offset, out _);
            AdvanceInvitationClock(elapsedDays);
            AdvanceClockTotals(elapsedDays);
            //Same4d10b8/Skip/Travel scalar Add as the other statistics axes.
            //An old missing current stays unknown until a real mode reset.
            if (progressKnown) progressDays.Advance(elapsedDays);
            if (IsAvailable)
                foreach (var key in new[] { ClockCounterA4Key, ClockCounterE0Key, ClockCounterF4Key })
                    if (state.TryReadNativeValue(key, out var current))
                        state.WriteNativeValue(key, Math.Min(0x3fffffffu, unchecked(current + elapsedDays)));
            if (state.ReadNativeValue(ClockCounterB8AvailableKey) == 1 && state.TryReadNativeValue(ClockCounterB8Key, out var b8))
                state.WriteNativeValue(ClockCounterB8Key,
                    Math.Min(0x3fffffffu, unchecked(b8 + elapsedDays)));
            return IsAvailable;
        }

        // 3e5bac after the daily contact-owner observation. Preserve ushort wrap.
        public bool TryAdvanceContactDay(uint elapsedDays)
        {
            var knownDays = state.TryReadNativeValue(ContactDaysKey, out var days);
            var knownContact = state.TryReadNativeValue(ContactOccurredKey, out var occurred);
            if (IsAvailable && elapsedDays != 0 && (!knownDays || !knownContact))
                throw new NotSupportedException("Original contact day history is incomplete.");
            LovePlusLegacyKissPlayerState.AdvanceRefrainDays(state, elapsedDays);
            if (!IsAvailable) return false;
            if (elapsedDays == 0) return true;
            var before = (ushort)days;
            var contacted = occurred == 1;
            state.WriteNativeValue(ContactDaysKey, AdvanceContactDays(before, elapsedDays, contacted));
            state.WriteNativeValue(ContactOccurredKey, 0);
            return true;
        }

        public static ushort AdvanceContactDays(ushort current, uint elapsedDays, bool contacted)
        {
            if (elapsedDays == 0) return current;
            var first = contacted ? 0 : Math.Min(65530, (int)unchecked((ushort)(current + 1)));
            return elapsedDays < 2 ? (ushort)first :
                (ushort)Math.Min(65530, (int)unchecked((ushort)((uint)first + elapsedDays - 1)));
        }

        // Native1081 callingDateCountUp -> 4998d8; signed-short clamp.
        public bool TryRecordCallingDate()
        {
            var incremented = TryIncrementCallingDateCount();
            ResetInvitationClock();
            return incremented;
        }

        //4998d8 and Clock+8c are separate original optional Process pointers.
        public bool TryIncrementCallingDateCount()
        {
            if (!IsAvailable) return false;
            if (!state.TryReadNativeValue(CallingDateCountKey, out var current)) return false;
            state.WriteNativeValue(CallingDateCountKey, Math.Min(32767u, current + 1));
            return true;
        }

        // 49966c is called at the original seasonal transition, not every sleep.
        public void ResetSeasonalDateCounters()
        {
            if (!IsAvailable) return;
            state.WriteNativeValue(DateCountKey, 0);
            state.WriteNativeValue(CallingDateCountKey, 0);
        }

        public bool ContainsQuizQuestion(ushort question, int lookback = 20)
        {
            if (lookback < 0 || lookback > 20) throw new ArgumentOutOfRangeException(nameof(lookback));
            RequireQuizHistory(lookback);
            for (uint i = 0; i < lookback; i++)
                if (state.ReadNativeValue(QuizHistoryKey + i) == question) return true;
            return false;
        }

        public void RequireQuizHistory(int count)
        {
            if (count < 0 || count > 20) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return;
            if (!IsAvailable) throw new NotSupportedException("Original quiz history is unavailable.");
            for (uint i = 0; i < count; i++)
            {
                if (!state.TryReadNativeValue(QuizHistoryKey + i, out var value))
                    throw new NotSupportedException("Original quiz history is incomplete.");
                if (value > ushort.MaxValue) throw new FormatException("Invalid original quiz history word.");
            }
        }

        public void RecordQuizQuestion(ushort question)
        {
            if (!IsAvailable) return;
            RequireQuizHistory(19);
            for (uint i = 19; i > 0; i--)
                state.WriteNativeValue(QuizHistoryKey + i, state.ReadNativeValue(QuizHistoryKey + i - 1));
            state.WriteNativeValue(QuizHistoryKey, question);
        }

        public bool TryBeginQuiz()
        {
            if (!IsAvailable) return false;
            RequireQuizHistory(20);
            if (!state.TryReadNativeValue(QuizCountKey, out var count))
            {
                ForgetQuizPreviousCount();
                return false;
            }
            RecordQuizPreviousCount(count);
            state.WriteNativeValue(QuizCountKey, unchecked(count + 1));
            return true;
        }

        public void CompleteQuizScene(bool quizStarted, bool correctFlag04000000)
        {
            if (IsAvailable && quizStarted && correctFlag04000000 && state.TryReadNativeValue(QuizCorrectCountKey, out var count))
                state.WriteNativeValue(QuizCorrectCountKey, unchecked(count + 1));
        }

        /// <summary>
        /// Call only from an actual minigame session finalization. Kind0 is
        /// PazzleDama, kind1 TwinBee; kind2 is the second shooting-game owner.
        /// Cancellation corresponds to the native session+53 byte and adds nothing.
        /// </summary>
        public bool TryCompleteMiniGame(int kind, bool cancelled)
        {
            if (kind < 0 || kind > 2) throw new ArgumentOutOfRangeException(nameof(kind));
            if (!IsAvailable) return false;
            var key = MiniGameKey + (uint)kind;
            if (!state.TryReadNativeValue(key, out var count)) return false;
            state.WriteNativeValue(key, CompleteMiniGameCount(count, cancelled));
            return true;
        }

        public static uint CompleteMiniGameCount(uint current, bool cancelled) =>
            !cancelled && current < 0x7fffffffu ? current + 1 : current;

        // 3f1700/5585d0 -> background spot -> 35f7bc -> 3e6144.
        // This is a completed contact interaction, not merely visiting its map.
        public bool TryRecordContactAtSpot(int spotId)
        {
            if (!IsAvailable) return false;
            state.WriteNativeValue(ContactDaysKey, 0);
            state.WriteNativeValue(ContactOccurredKey, 1);
            var index = Array.IndexOf(ContactSpots, spotId);
            if (index < 0) return false;
            var key = ContactKey + (uint)index;
            if (!state.TryReadNativeValue(key, out var count)) return false;
            state.WriteNativeValue(key, AddContactCounter((byte)count, 1));
            return true;
        }

        public static byte AddContactCounter(byte current, short delta) =>
            (byte)Math.Min(250, (int)unchecked((ushort)(current + delta)));

        internal void RestoreImportedMiniGameCounts(uint kind0, uint kind1, uint kind2)
        {
            state.WriteNativeValue(MiniGameKey, Math.Min(0x7fffffffu, kind0));
            state.WriteNativeValue(MiniGameKey + 1, Math.Min(0x7fffffffu, kind1));
            state.WriteNativeValue(MiniGameKey + 2, Math.Min(0x7fffffffu, kind2));
        }

        internal void RestoreImportedContactState(ushort contactDays, ushort contactOccurred, uint contactKind, ReadOnlySpan<byte> spotCounts)
        {
            state.WriteNativeValue(ContactDaysKey, Math.Min(65530u, (uint)contactDays));
            state.WriteNativeValue(ContactOccurredKey, contactOccurred != 0 ? 1u : 0u);
            state.WriteNativeValue(ContactKindKey, contactKind);
            var count = Math.Min(ContactSpots.Length, spotCounts.Length);
            for (var i = 0; i < count; i++)
                state.WriteNativeValue(ContactKey + (uint)i, Math.Min((byte)250, spotCounts[i]));
        }
    }

    /// <summary>Original quiz scene marker+30a is transient; owners are persisted.</summary>
    public static class LovePlusLoverQuizCommands
    {
        private sealed class Session { public bool QuizStarted; }
        private static readonly ConditionalWeakTable<ScenarioRuntime, Session> Sessions =
            new ConditionalWeakTable<ScenarioRuntime, Session>();

        public static void Initialize(NativeCommandContext context)
        {
            if (context.Arguments.Count == 0) return;
            var runtime = context.Runtime;
            var session = Sessions.GetValue(runtime, value =>
            {
                var created = new Session();
                value.ExecutionStarted += (scenario, selector, arguments) => created.QuizStarted = false;
                value.ExecutionFinalizing += (result, steps) =>
                {
                    new LovePlusLoverStatisticsState(value.GameState).CompleteQuizScene(
                        created.QuizStarted, value.GameState.ReadBitFlag(0x04000000) != 0);
                    created.QuizStarted = false;
                };
                value.ExecutionFaulted += error => created.QuizStarted = false;
                return created;
            });
            new LovePlusLoverStatisticsState(context.GameState).TryBeginQuiz();
            //3ec624 marks the scene even when its independent count is unknown.
            session.QuizStarted = true;
        }
    }
}
