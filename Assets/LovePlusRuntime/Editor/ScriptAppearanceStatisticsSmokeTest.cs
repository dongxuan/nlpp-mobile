using System;
using System.Linq;
using UnityEngine;
using static LovePlus.Scenario.Editor.ScriptRandomAndFoodOffsetCommandSmokeTest;

namespace LovePlus.Scenario.Editor
{
    public static class ScriptAppearanceStatisticsSmokeTest
    {
        private const uint A4 = LovePlusLoverStatisticsState.ClockCounterA4Key;

        public static void RunFromCommandLine()
        {
            CheckLiveMeeting();
            CheckProcessGates();
            CheckWaitAndRestore();
            Debug.Log("LOVEPLUS_SCRIPT_APPEARANCE_STATISTICS_OK");
        }

        private static ScenarioGameState Fresh()
        {
            var state = new ScenarioGameState();
            new LovePlusLoverStatisticsState(state).InitializeNewSave();
            state.WriteNativeValue(A4, 15);
            state.WriteNativeValue(LovePlusLoverStatisticsState.ContactDaysKey, 11);
            state.WriteNativeValue(LovePlusLoverStatisticsState.ClockCounterE0Key, 9);
            state.WriteNativeValue(LovePlusLoverStatisticsState.ClockCounterF4Key, 7);
            return state;
        }

        private static void CheckLiveMeeting()
        {
            var now = new DateTime(2012, 4, 9, 18, 0, 0);
            var progression = new LovePlusProgressionState();
            progression.LoverMode.CompleteConfession(0, progression.Relationship(0), progression.Calendar.OriginalDate);
            var appointment = progression.LoverMode.Appointments;
            appointment.BeginDraft(2, initiatedByGirl: true);
            appointment.SelectDate(now);
            appointment.SelectSpot(501);
            appointment.CommitDraft(true);
            var live = Fresh();
            new LovePlusLoverDateArchiveHistory(live).InitializeNewSave();
            var copy = ScenarioGameState.FromSnapshot(live.CaptureSnapshot());
            using var meeting = new LovePlusLoverCallingDateSession(copy, progression, now);
            var commands = LovePlusNativeCommands.CreateDefault(null);
            var vm = new ScenarioRuntime(copy, commands);
            meeting.Configure(commands, vm);
            var feeling = progression.LoverMode.Feeling;
            var before = copy.SnapshotNativeValues();
            // No renderer. The selected lover is 0, while on displays 2.
            Execute(vm, 33, 99, 2);
            var after = copy.SnapshotNativeValues();
            Need(meeting.ScriptProcess.StudioGirl == 2 && progression.LoverMode.Feeling == feeling &&
                live.ReadNativeValue(A4) == 15 && after[A4] == 0 && before.Count == after.Count &&
                before.All(pair => pair.Key == A4 || after[pair.Key] == pair.Value),
                "on did not isolate the meeting's A4 from the source, relationship and other counters.");
            var statistics = new LovePlusLoverStatisticsState(copy);
            Need(statistics.TryAdvanceClockCounters(1) && statistics.TryRead(53, 0, out var days) && days == 1,
                "The next clock update did not start at the reset value.");
            Execute(vm, 34);
            Need(copy.ReadNativeValue(A4) == 1, "off reset A4.");
            Execute(vm, 33, 0);
            Need(copy.ReadNativeValue(A4) == 0, "A subsequent on did not reset the advanced counter.");
        }

        private static void CheckProcessGates()
        {
            var commands = LovePlusNativeCommands.CreateDefault(null);
            ScenarioRuntime Create(byte replay = 0, ScenarioGameState state = null) =>
                new ScenarioRuntime(state ?? Fresh(), commands) { LoverScriptProcess = new LovePlusLoverScriptProcessState(replay) };
            void Unchanged(ScenarioRuntime vm, params uint[] args)
            {
                var hadValue = vm.GameState.TryReadNativeValue(A4, out var before);
                Execute(vm, 33, args);
                Need(vm.GameState.TryReadNativeValue(A4, out var after) == hadValue && before == after,
                    "on changed an absent, invalid, preview or replay owner.");
            }
            var vm = Create();
            LovePlusSharedFlagProcessOwners.BindState(vm, 0, 0, null);
            Unchanged(vm);
            Unchanged(vm, 2, 3);
            Unchanged(vm, uint.MaxValue);
            foreach (var replay in new byte[] { 1, 2, 255 })
            {
                var playback = Create(replay);
                LovePlusSharedFlagProcessOwners.BindState(playback, 0, replay, null);
                Unchanged(playback, 2);
                Need(playback.LoverScriptProcess.StudioGirl == 2, "Replay lost its display command.");
            }
            var isolated = new ScenarioRuntime(Fresh(), commands);
            LovePlusSharedFlagProcessOwners.BindState(isolated, 0, 0, null);
            Unchanged(isolated, 1);
            var unbound = Create();
            LovePlusRelationshipStateWriteCommands.Bind(unbound,
                new LovePlusRelationshipStateWriteCommands.Inputs { StatisticsState = unbound.GameState });
            Unchanged(unbound, 1); // Process+90 alone is insufficient.
            LovePlusSharedFlagProcessOwners.BindState(unbound, 0, 0, null, counterPresent: false);
            Unchanged(unbound, 1);
            LovePlusSharedFlagCommands.Bind(unbound, new LovePlusSharedFlagCommands.Inputs
                { PlayerPresent = true, PlayerDayCounter = () => 15 });
            Unchanged(unbound, 1);
            var mismatched = Create();
            LovePlusSharedFlagProcessOwners.BindState(mismatched, 0, 1, null);
            Unchanged(mismatched, 0);
            var wrongState = Create();
            LovePlusSharedFlagCommands.Bind(wrongState, LovePlusSharedFlagProcessOwners.ForState(vm, 0, 0, null));
            Need(wrongState.Start(Program(Call(33, 10, 2))) == ScenarioRuntimeStatus.Faulted &&
                wrongState.GameState.ReadNativeValue(A4) == 15 && vm.GameState.ReadNativeValue(A4) == 15,
                "A foreign statistics binding wrote to a scenario state.");
            var legacy = new ScenarioGameState();
            legacy.WriteNativeValue(LovePlusLoverStatisticsState.AvailabilityKey, 1);
            var partial = Create(state: legacy);
            LovePlusSharedFlagProcessOwners.BindState(partial, 0, 0, null);
            Unchanged(partial, 0);
            legacy.WriteNativeValue(LovePlusLoverStatisticsState.AvailabilityKey, 0);
            legacy.WriteNativeValue(A4, 15);
            Unchanged(partial, 0);
            vm.LoverScriptProcess = new LovePlusLoverScriptProcessState();
            Need(vm.Start(Program(Call(33, 10, 1))) == ScenarioRuntimeStatus.Faulted &&
                vm.GameState.ReadNativeValue(A4) == 15, "A replacement Process borrowed a retired binding.");
        }

        private static void CheckWaitAndRestore()
        {
            var state = Fresh();
            var before = state.CaptureSnapshot();
            var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Platform, label: "appearance");
            uint? atWait = null;
            var commands = LovePlusNativeCommands.CreateDefault(null, createAllWaitTicket: () =>
            {
                atWait = state.ReadNativeValue(A4);
                return ticket;
            });
            var vm = new ScenarioRuntime(state, commands);
            NativeCommandContext captured = null;
            vm.NativeCommandStarted += context => captured = context;
            LovePlusReviewedStateQueryCommands.Bind(vm, new LovePlusReviewedStateQueryCommands.Inputs());
            LovePlusSharedFlagProcessOwners.BindProgression(vm, new LovePlusProgressionState(), 1, 0, null);
            Need(vm.Start(Program(Call(33, 10, 1))) == ScenarioRuntimeStatus.Suspended && atWait == 0 &&
                vm.RegisteredAsyncCommands.Contains(33u), "Implicit Process did not reset A4 before the wait.");
            Need(vm.Resume(ticket, 77) == ScenarioRuntimeStatus.Completed && vm.ReturnValue == 1,
                "on lost the native arity on resume.");
            var saved = LovePlusSaveCodec.Capture(new LovePlusProgressionState(), state, 1, DateTimeOffset.UnixEpoch);
            var loaded = LovePlusSaveCodec.DeserializeAndRestore(LovePlusSaveCodec.Serialize(saved), out _);
            state.RestoreSnapshot(before);
            Need(loaded.ScenarioState.ReadNativeValue(A4) == 0 && state.ReadNativeValue(A4) == 15,
                "Save round-trip or rollback lost the corresponding A4.");
            commands.Execute(captured);
            Need(state.ReadNativeValue(A4) == 15, "A direct presentation call after VM completion rewrote A4.");
        }

        private static void Execute(ScenarioRuntime vm, int native, params uint[] args) =>
            Need(vm.Start(Program(Call(native, 10, args))) == ScenarioRuntimeStatus.Completed &&
                vm.ReturnValue == args.Length, "Native " + native + " failed or changed arity: " + vm.Error);

        private static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
