using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using static LovePlus.Scenario.Editor.LoverDateScriptSmokeTest;
using Database = LovePlus.Scenario.LovePlusFriendConditionDatabase;
using Trip = LovePlus.Scenario.LovePlusLoverTravelSession;

namespace LovePlus.Scenario.Editor
{
    public static class LoverTravelFeelingSmokeTest
    {
        private const int Girl = 2, Kind = 1;
        private static readonly DateTime Start = new DateTime(2012, 4, 15, 8, 0, 0);

        public static void RunFromCommandLine()
        {
            string Read(string name) => File.ReadAllText(Path.Combine("unity-assets/bootstrap/LovePlusDemo", name + ".json"));
            var metadata = Read("NativeCoordinateMetadata");
            LovePlusCoordinateAccessories.PrepareResourceData(metadata);
            LovePlusLoverDateAccessories.PrepareResourceData(metadata);
            LovePlusNativeFriendPrelude.PrepareResourceData(Read("NativeFriendPrelude"));
            LovePlusNativeLocationCoordinate.PrepareResourceData(Read("NativeFriendLocation"));
            LovePlusTitleNativeDocument.PrepareResourceData(Read("TitleNative"));
            LovePlusVisibleFashion.PrepareResourceData(Read("NativeVisibleFashion"));
            var path = Path.Combine(Path.GetTempPath(), "travel-feeling-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try { Verify(CreateSave(path), TimedEvents()); }
            finally { Directory.Delete(path, true); }
            Debug.Log("LOVER_TRAVEL_FEELING_PASS");
        }

        private static void Verify(LovePlusPersistentSession live, Database db)
        {
            var later = Start.AddHours(1);
            LovePlusSaveDocument Baseline() => LovePlusSaveCodec.Capture(live.Progression, live.ScenarioState,
                live.Revision, DateTimeOffset.UnixEpoch, live.StoryMode);
            Trip Resume() => Trip.Resume(live.ScenarioState, live.Progression, live.StoryMode, Start, db);
            void Publish(Trip session)
            {
                var baseline = Baseline();
                live.BeginEvent("lover-travel");
                live.PublishLoverTravelBoundary(session, baseline);
                live.Save();
                Require(live.TryLoad(), "Travel save did not reload.");
            }

            var first = LovePlusLoverTravelTables.LogIndex(Girl, Kind)[0];
            using (var direct = Trip.CreateDebugDirectScript(live.ScenarioState, live.Progression, live.StoryMode,
                Start, Start, first, db))
            {
                var preview = Vm(direct);
                direct.State.WriteNativeValue(LovePlusLoverStatisticsState.AvailabilityKey, 1);
                direct.State.WriteNativeValue(LovePlusLoverStatisticsState.ClockCounterA4Key, 15);
                direct.State.WriteNativeValue(LovePlusProgressDayCounterState.CurrentKey, 7);
                direct.BindScript(preview, first, Start);
                Execute(preview, Call(33, Girl));
                Require(direct.State.ReadNativeValue(LovePlusLoverStatisticsState.ClockCounterA4Key) == 15 &&
                    LovePlusSharedFlagCommands.ReadProgressDayCounter(preview) == 7,
                    "Debug on changed A4 or lost its read-only day counter.");
                Check(direct.Progression.LoverMode, 127, 128, "debug direct");
            }
            using var trip = new Trip(live.ScenarioState, live.Progression, live.StoryMode, Start, db);
            Check(trip.Progression.LoverMode, 127, 128, "departure");
            Publish(trip);
            Check(live.Progression.LoverMode, 127, 128, "departure save");
            trip.OpenHome(Start);
            Require(first != 0 && trip.DueToken(Start) == first, "Missing first root.");
            Check(trip.Progression.LoverMode, 127, 128, "home and query");

            using (var cancelled = Resume())
            {
                cancelled.OpenHome(Start);
                var baseline = Baseline();
                live.BeginEvent("lover-travel");
                cancelled.BindScript(Vm(cancelled), first, Start);
                Check(cancelled.Progression.LoverMode, 255, 127, "aborted root");
                Reject(() => live.PublishLoverTravelBoundary(cancelled, baseline));
                cancelled.Dispose();
                Reject(() => live.PublishLoverTravelBoundary(cancelled, baseline));
                live.AbortEvent();
                Check(live.Progression.LoverMode, 127, 128, "abort");
                Require(live.TryLoad(), "Lost departure save.");
            }

            using (var stale = Resume())
            {
                stale.OpenHome(Start);
                var owner = stale.Progression.LoverMode;
                owner.SuspendForFriendReplay();
                Reject(() => stale.BindScript(Vm(stale), first, Start));
                owner.ResumeFromFriend(0, LovePlusLoverTransitionSource.FromFriend(stale.Progression.Relationship(0)), true);
                Reject(() => stale.BindScript(Vm(stale), first, Start));
                Check(owner, 127, 128, "inactive or different partner");
            }

            using var resumed = Resume();
            resumed.OpenHome(Start);
            var lover = resumed.Progression.LoverMode;
            var commands = LovePlusNativeCommands.CreateDefault(null);
            commands.Register(65000, _ => ScenarioCommandResult.Suspended(new ScenarioAsyncTicket(ScenarioTicketKind.Timer)));
            var vm = new ScenarioRuntime(resumed.State, commands);
            Reject(() => resumed.BindScript(vm, first, Start.AddSeconds(-1)));
            Reject(() => resumed.BindScript(vm, first ^ 1UL, Start));
            Reject(() => resumed.BindScript(Vm(trip), first, Start));
            Reject(() => resumed.BindScript(new ScenarioRuntime(resumed.State, commands)
                { LoverScriptProcess = trip.Process }, first, Start));
            Check(lover, 127, 128, "resume, early or invalid binding");
            var random = resumed.State.CaptureRandomState();
            resumed.BindScript(vm, first, Start);
            Reject(() => resumed.BindScript(Vm(resumed), first, Start));
            Check(lover, 255, 127, "first root");
            Check(live.Progression.LoverMode, 127, 128, "unpublished root");
            Require(random.SequenceEqual(resumed.State.CaptureRandomState()) && lover.Friendship == 0 &&
                resumed.Archive.CurrentToken == 0, "Start changed RNG, friendship or the completed token.");
            uint? observed = null;
            vm.NativeCommandExecuted += (context, result) =>
            {
                if (context.Operation.function_id == 88) observed = result.ReturnValue;
            };
            var program = NativeAsyncRegistrationSmokeTest.Program(Call(88, Girl), Call(89, unchecked((uint)-12), Girl), Call(65000));
            Require(vm.Start(program) == ScenarioRuntimeStatus.Suspended, "Missing script wait.");
            Require(observed == 255, "Command 88 did not see the raw assignment.");
            Check(lover, 243, 255, "script delta");
            Reject(() => resumed.CompleteScript(Start));
            Require(vm.Resume(vm.PendingTicket) == ScenarioRuntimeStatus.Completed, "Resume failed.");
            resumed.CompleteScript(Start);
            Check(lover, 243, 255, "continuation and completion");
            Publish(resumed);
            Check(live.Progression.LoverMode, 243, 255, "script result save");

            var next = resumed.DueToken(later);
            Require(next != 0 && next != first, "The next due root did not replace the expired one.");
            Reject(() => resumed.BindScript(vm, next, later));
            Check(lover, 243, 255, "reuse of completed VM");
            var secondVm = Vm(resumed);
            resumed.BindScript(secondVm, next, later);
            Check(lover, 255, 243, "second root in the same trip");
            Execute(secondVm, Call(88, Girl));
            resumed.CompleteScript(later);
            Publish(resumed);
            Check(live.Progression.LoverMode, 255, 243, "second root save");
            using (var full = Resume())
            {
                full.OpenHome(later);
                Check(full.Progression.LoverMode, 255, 243, "reopen after save");
                full.BindScript(Vm(full), full.DueToken(later), later);
                Check(full.Progression.LoverMode, 255, 255, "assignment at maximum");
            }
            foreach (var gallery in new[] { false, true })
            {
                using var replay = gallery
                    ? Trip.CreateGalleryReplay(live.ScenarioState, live.Progression, live.StoryMode,
                        live.StoryMode.LoverTravel, Girl, resumed.ArchiveIndex, 0)
                    : Trip.CreateReplay(live.ScenarioState, live.Progression, live.StoryMode, resumed.ArchiveIndex, 0);
                var copy = replay.Progression.LoverMode;
                var before = copy.CaptureSnapshot();
                replay.BindScript(Vm(replay), replay.ReplayToken, replay.ReplayClock);
                Check(copy, before.feeling, before.feeling_previous, "archive replay");
            }
            var overnight = LovePlusLoverTravelTables.LogIndex(Girl, Kind).First(t => LovePlusLoverTravelTables.IsOvernight(Girl, t));
            resumed.RecordOvernightScript(overnight, later);
            Check(lover, 255, 243, "separate overnight recorder");
            resumed.State.WriteU8Flag(0x0400083c, 2);
            resumed.Queue.Clear();
            resumed.BeginReturn();
            resumed.CompleteReturnNotice(false, false, false, false);
            Check(lover, 255, 243, "return without another script");
            Check(live.Progression.LoverMode, 255, 243, "discard and replay isolation");
        }

        private static ScenarioRuntime Vm(Trip session) =>
            new ScenarioRuntime(session.State, LovePlusNativeCommands.CreateDefault(null));

        private static LovePlusPersistentSession CreateSave(string path)
        {
            var progress = new LovePlusProgressionState();
            progress.LoverMode.CompleteConfession(Girl, progress.Relationship(Girl), progress.Calendar.OriginalDate);
            progress.LoverMode.ApplyDateFeelingDelta(-1);
            var appointment = progress.LoverMode.Appointments;
            appointment.BeginDraft(3);
            appointment.SelectDate(Start);
            appointment.CommitDraft(false);
            var state = new ScenarioGameState();
            for (uint axis = 0; axis < 4; axis++)
                state.WriteNativeValue(LovePlusNativeStateKeys.PlayerAbility(axis), 25);
            var profile = LovePlusPlayerProfile.CreateDefault();
            LovePlusCameraWork.InitializeNewPlayer(state);
            LovePlusLoverPlayerNameSession.InitializeNewPlayer(state, profile);
            LovePlusLoverHerNameSession.InitializeNewPlayer(state);
            state.WriteU8Flag(0x04000885, Kind);
            var doc = LovePlusSaveCodec.Capture(progress, state, 1, DateTimeOffset.UnixEpoch, new LovePlusStoryModeState(profile));
            doc.progression.profile_confession_date = Start.AddDays(-6).ToString("O");
            doc.story_mode.opening_completed = true;
            doc.story_mode.phase = (int)LovePlusStoryModePhase.LoverHome;
            doc.story_mode.lover_current_day = LovePlusLoverDayState.CreateFreshClock(Start).CaptureSnapshot();
            doc.story_mode.lover_current_diary = LovePlusLoverDiaryDay.Create(Start).CaptureSnapshot();
            doc.story_mode.lover_diary = Array.Empty<LovePlusLoverDiaryDaySnapshot>();
            doc.story_mode.lover_diary_separated = true;
            return LovePlusPersistentSession.CreateFromPreloaded(new LovePlusJsonSaveStore(path), "save01", doc,
                LovePlusSaveCodec.Restore(doc), () => Start);
        }

        // A synthetic day-one STAT query. The real resolver handles both windows,
        // and the archive can resolve the tokens without loading any script assets.
        private static Database TimedEvents()
        {
            var tokens = LovePlusLoverTravelTables.LogIndex(Girl, Kind);
            using var stream = new MemoryStream(new byte[Database.OriginalByteLength]);
            using var writer = new BinaryWriter(stream);
            void Chunk(string name, int length, Action fill = null)
            {
                writer.Write(Encoding.ASCII.GetBytes(name));
                writer.Write(length);
                var end = stream.Position + length;
                fill?.Invoke();
                stream.Position = end;
            }
            void Time(short op, int hhmm) { writer.Write((short)291); writer.Write(op); writer.Write(hhmm); writer.Write(0); }
            void Node(params ushort[] fields) { foreach (var field in fields) writer.Write(field); }
            writer.Write(Encoding.ASCII.GetBytes("STAT"));
            writer.Write(Database.OriginalByteLength);
            Chunk("SINF", Database.OriginalResultCount * 16, () => { writer.Write(tokens[0]); writer.Write(0L); writer.Write(tokens[1]); });
            Chunk("INFO", 8);
            Chunk("COND", Database.OriginalPredicateCount * 12, () => { Time(2, 800); Time(3, 859); Time(2, 900); });
            Chunk("NPOS", Database.OriginalQueryCount * 8, () =>
            {
                for (var i = 0; i < Database.OriginalQueryCount - 1; i++) { writer.Write(i); writer.Write(0); }
                writer.Write(Database.NameHash(LovePlusLoverTravelEventResolver.QueryName(Girl, Kind, 1)));
            });
            Chunk("NODE", Database.OriginalNodeCount * 10, () =>
            {
                Node(0, 0, 0, 1, 2);
                Node(1, 1, 0, 0, 0);
                Node(2, 1, 1, 0, 0);
            });
            Chunk("U16B", Database.OriginalResultIndexCount * 2, () => Node(0, 1));
            return Database.Parse(stream.ToArray());
        }

        private static void Check(LovePlusLoverModeState owner, int? current, int? previous, string step) =>
            Require(owner.Feeling == current && owner.PreviousFeeling == previous,
                step + " got " + owner.Feeling + "/" + owner.PreviousFeeling);

        private static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Invalid travel binding or publication succeeded.");
        }

        private static void Require(bool value, string error)
        {
            if (!value) throw new InvalidOperationException(error);
        }
    }
}
