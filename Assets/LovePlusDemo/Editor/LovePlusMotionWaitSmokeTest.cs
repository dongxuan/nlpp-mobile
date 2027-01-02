using System;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using LovePlus.Models;
using LovePlus.Scenario;
using LovePlus.Scenario.Editor;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusMotionWaitSmokeTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        public static void RunRegressionsFromCommandLine()
        {
            VerifyMotionTail();
            RunNative50ProducerFromCommandLine();
            RunFromCommandLine();
            LovePlusEmbeddedMotionSmokeTest.RunFromCommandLine();
            LovePlusPendingMotionReplacementSmokeTest.RunFromCommandLine();
            NativeAsyncRegistrationSmokeTest.RunFromCommandLine();
            ScenarioRuntimeSmokeTest.RunNativeScriptCallFromCommandLine();
            Debug.Log("LOVEPLUS_MOTION_WAIT_REGRESSIONS_OK");
        }
        public static void VerifyMotionTail()
        {
            var body = new LovePlusNativeMotionOwnerState(3, _ => 3, phase: 2);
            body.ReleasePhase();
            body.Tick(100);
            Require(body.Phase == 3 && body.Complete && !body.NaturallyComplete,
                "The hand-off at the first frame of the tail was reported as the final pose.");
            body.Tick(100);
            Require(body.NaturallyComplete, "The last pose did not end a finite motion.");
            var single = new LovePlusNativeMotionOwnerState(0, _ => 1);
            single.BeginBlend(100, 1, 0);
            single.Tick(50);
            Require(!single.NaturallyComplete, "A blend completed before the previous pose was released.");
            single.Tick(50);
            Require(single.NaturallyComplete, "A short motion never reached its final pose.");
            foreach (var property in new[] { 1, 2, 4 })
            {
                var loop = new LovePlusNativeMotionOwnerState(property, _ => 3);
                for (int i = 0; i < 8; i++)
                {
                    loop.ReleasePhase();
                    loop.Tick(100);
                    Require(!loop.HasNaturalEnd && !loop.NaturallyComplete, "A loop invented a final pose.");
                }
            }
        }

        public static void RunNative50ProducerFromCommandLine()
        {
            VerifyRestaurantMotionLookup();
            RunNative50CapacityFromCommandLine();
            var data = JObject.Parse(File.ReadAllText("tools/data/motion_task_native.json"));
            foreach (var row in data["producer"])
            {
                var runtime = new ScenarioRuntime(new ScenarioGameState(), LovePlusNativeCommands.CreateDefault(null));
                typeof(ScenarioRuntime).GetProperty("MotionTaskSelector").SetValue(runtime, (short)0x1234);
                var arguments = row["arguments"].Values<uint>().ToArray();
                Require(runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(50, arguments))) ==
                    ScenarioRuntimeStatus.Suspended, "Native50 bypassed its original blocking model task wait.");
                var ticket = runtime.PendingTicket;
                Require(ticket.MotionWaitKind == ScenarioMotionWaitKind.ModelTask &&
                    unchecked((short)ticket.Payload) == (short)row["selector"], "Native50 changed its signed-short writer/arity: " + row);
                var rejected = false;
                try { runtime.Resume(new ScenarioAsyncTicket(ScenarioTicketKind.Motion)); }
                catch (InvalidOperationException) { rejected = true; }
                Require(rejected && runtime.MotionTaskSelector == (short)row["selector"], "Wrong ticket cleared the task selector.");
                Require(runtime.Resume(ticket, 999) == ScenarioRuntimeStatus.Completed, "Native50 did not resume.");
                var results = (System.Collections.Generic.Dictionary<int, uint>)typeof(ScenarioRuntime).GetField("operationResults", Private).GetValue(runtime);
                Require(results[0] == (uint)row["result"] && runtime.MotionTaskSelector == -1,
                    "Model task completion changed native arity or retained its selector.");
                runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(50, 545)));
                runtime.ReportExternalFailure(new OperationCanceledException("Isolated model task cancelled"));
                Require(runtime.PendingTicket == null && runtime.MotionTaskSelector == -1, "Cancellation retained a task ticket/selector.");
            }
            foreach (var row in data["waits"])
            {
                var ready = (string)row["shape"] == "no_controller" || (string)row["shape"] == "no_model" ||
                    ((string)row["shape"] == "model" && (int)row["manager_state"] >= 15);
                var owner = (bool)row["present"] ? new TaskOwner
                { Ready = ready, Resource = (bool)row["resource_ready"], Same = (bool)row["same_resource"] } : null;
                var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Motion, unchecked((ushort)(short)row["selector"]),
                    motionWaitKind: ScenarioMotionWaitKind.ModelTask);
                Require(ScenarioMotionWaitRules.IsComplete(ticket, owner) == (bool)row["complete"], "Model task predicate differs: " + row);
                if (owner != null)
                {
                    var expectedQueries = row["queries"].Select(value => (int)value[0] == 0x230df8 ? "resource" : "current")
                        .Concat((int)row["task_queries"] == 0 ? Array.Empty<string>() : new[] { "task" });
                    Require(owner.Queries.SequenceEqual(expectedQueries), "Model task query order/short-circuit differs: " + row);
                }
            }
            foreach (var row in data["aliases"]["rows"])
            {
                var group = (int)row["group"];
                var axis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)(group % 3));
                var bound = LovePlusNativeMotionCatalog.Target((uint)row["current_selector"], axis, group / 3);
                Require(bound.runtime_group == group &&
                    LovePlusNativeMotionCatalog.IsCurrentResource(bound, (short)row["selector"]) == (bool)row["same"],
                    "Motion resource alias differs from original7252d4/66e814: " + row);
            }
            Debug.Log("LOVEPLUS_NATIVE50_PRODUCER_OK seven actual default producers,320 original task predicates,324 resource aliases, arity preservation, signed selector, rejected ticket, reset and cancellation");
        }

        private static void VerifyRestaurantMotionLookup()
        {
            var database = LovePlusPresentationDocument.FromJson(File.ReadAllText(
                "unity-assets/content/LovePlusDemo/Runtime/unity_presentation_v3.json"));
            var neneAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl(2);
            foreach (var (selector, index, package, clips) in new[]
            {
                (72u, 13, 2528, new[] { "m_00062_00" }),
                (71u, 49, 2564, new[] { "m_01022_30", "m_01022_31", "m_01022_32" }),
                (2u, 63, 2578, new[] { "m_01072_00" }),
            })
            {
                Require(database.TryGetMotionTarget(selector, neneAxis, 0, out var target) &&
                    target.runtime_group == 2 && target.character_axis == neneAxis &&
                    target.native_motion_list_index == index && target.package_id == package &&
                    target.phase_groups.Select(phase => phase.primary).SequenceEqual(clips),
                    $"Nene restaurant motion {selector} must use the raw on(2) row.");
            }
            Debug.Log("LOVEPLUS_NENE_RESTAURANT_MOTION_LOOKUP_OK selectors=72,71,2 rawGirl=2 presentationAxis=1");
        }

        public static void RunNative50CapacityFromCommandLine()
        {
            foreach (var busy in new[] { false, true }) CheckNative50Capacity(busy);
            Debug.Log("LOVEPLUS_NATIVE50_CAPACITY_OK actual64 native6 producers, idle/busy generic completion, arity and preserved task selector");
        }

        private static void CheckNative50Capacity(bool busy)
        {
            var calls = 0;
            var runtime = new ScenarioRuntime(new ScenarioGameState(), LovePlusNativeCommands.CreateDefault(null,
                createAllWaitTicket: () => { calls++; return busy ? new ScenarioAsyncTicket(ScenarioTicketKind.AllPresentation) : null; }));
            Require(runtime.MotionTaskSelector == -1, "A fresh model task selector was not initialized to -1.");
            var operations = Enumerable.Range(0, 64).Select(_ => LoverDateScriptSmokeTest.Call(6))
                .Concat(new[] { LoverDateScriptSmokeTest.Call(50, 545) }).ToArray();
            Require(runtime.Start(NativeAsyncRegistrationSmokeTest.Program(operations)) ==
                (busy ? ScenarioRuntimeStatus.Suspended : ScenarioRuntimeStatus.Completed) && calls == 1,
                "Native50 ignored the saturated registry's old final command and selected its own task wait.");
            if (busy)
            {
                Require(runtime.PendingTicket.Kind == ScenarioTicketKind.AllPresentation, "Saturated native50 lost its selected generic wait.");
                Require(runtime.Resume(runtime.PendingTicket, 999) == ScenarioRuntimeStatus.Completed, "Saturated native50 did not resume.");
            }
            Require(runtime.MotionTaskSelector == 545 && runtime.RegisteredAsyncCommands.Count == 0,
                "Saturated generic completion cleared the task selector or retained its consumed registry.");
            var results = (System.Collections.Generic.Dictionary<int, uint>)typeof(ScenarioRuntime).GetField("operationResults", Private).GetValue(runtime);
            Require(results[64] == 1, "Saturated native50 lost the original arity result.");
        }

        private sealed class TaskOwner : IScenarioMotionWaitOwner, IScenarioMotionTaskWaitOwner
        {
            public bool Ready, Resource, Same;
            public readonly System.Collections.Generic.List<string> Queries = new System.Collections.Generic.List<string>();
            private bool Query(string name, bool result) { Queries.Add(name); return result; }
            public bool IsModelTaskReady => Query("task", Ready);
            public bool IsMotionResourceReady(short selector) => Query("resource", Resource);
            public bool IsCurrentMotionResource(short selector) => Query("current", Same);
            public bool IsMotionComplete => throw new InvalidOperationException("Task wait queried phase completion.");
            public bool IsMotionStartPending => throw new InvalidOperationException("Task wait queried start deadline.");
            public float MotionFrame => throw new InvalidOperationException("Task wait queried descriptor frame.");
            public bool PollMotionCompletion(bool release) => throw new InvalidOperationException("Task wait released an animation.");
            public bool HasMotionReached(uint value) => throw new InvalidOperationException("Task wait queried elapsed time.");
        }
        public static void RunFromCommandLine()
        {
            VerifyMotionWaitReturns();
            var holder = new GameObject("Native motion waits QA"); holder.SetActive(false);
            try
            {
                var host = holder.AddComponent<LovePlusDemoBootstrap>();
                var avatar = holder.AddComponent<LovePlusCharacterAvatarController>();
                using var session = new LovePlusExternalModelCommandSession(holder.transform, avatar);
                var sink = holder.AddComponent<UnityScenarioPresentationSink>();
                Set(host, "scenarioSessionActive", true); Set(host, "scenarioFashionSession", session);
                Set(session, "active", true);
                var owner = new LovePlusNativeMotionOwnerState(3, _ => 10, 2);
                Set(session, "bodyOwner", owner);
                var poll = (Func<ScenarioAsyncTicket, bool>)Delegate.CreateDelegate(typeof(Func<ScenarioAsyncTicket, bool>), host,
                    typeof(LovePlusDemoBootstrap).GetMethod("IsScenarioMotionWaitComplete", Private));
                sink.MotionCompletionResolver = poll;
                var commands = LovePlusNativeCommands.CreateDefault(sink);
                var runtime = new ScenarioRuntime(new ScenarioGameState(), commands);
                runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(50, 545)));
                Require(!sink.IsComplete(runtime.PendingTicket), "External task wait completed before a model manager existed.");
                Set(session, "appearancePendingCount", 1);
                Require(!sink.IsComplete(runtime.PendingTicket), "External task wait ignored pending appearance loading.");
                runtime.ReportExternalFailure(new OperationCanceledException("Isolated task loading fixture retired"));
                Set(session, "appearancePendingCount", 0);
                runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(751)));
                Require(!sink.IsComplete(runtime.PendingTicket), "Native751 accepted a motion which started before the wait.");
                runtime.ObserveNativeMotionStart(532);
                Require(sink.IsComplete(runtime.PendingTicket), "Native751 ignored a real start receipt while the motion was looping.");
                runtime.Resume(runtime.PendingTicket);
                owner = new LovePlusNativeMotionOwnerState(3, _ => 100, 2, 1);
                Set(session, "bodyOwner", owner); Set(session, "currentMotionElapsedSeconds", 100f);
                runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(752, 0)));
                Require(sink.IsComplete(runtime.PendingTicket), "Native752 zero elapsed threshold was treated as wait-for-motion-end.");
                runtime.Resume(runtime.PendingTicket);
                var fixture = JObject.Parse(File.ReadAllText("tools/data/motion_wait_native.json"));
                foreach (var row in fixture["elapsed"])
                {
                    Set(session, "active", (bool)row["present"]);
                    Set(session, "bodyOwner", new LovePlusNativeMotionOwnerState(3, _ => 100, 2,
                        BitConverter.Int32BitsToSingle(unchecked((int)(uint)row["frame_bits"]))));
                    runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(752, (uint)row["raw_milliseconds"])));
                    Require(runtime.PendingTicket?.MotionWaitKind == ScenarioMotionWaitKind.FrameElapsed &&
                        sink.IsComplete(runtime.PendingTicket) == (bool)row["complete"], "External native752 differs: " + row);
                    runtime.Resume(runtime.PendingTicket);
                }
                foreach (var arguments in new[] { new uint[0], new uint[] { 17, 19, 1000 } })
                {
                    runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(752, arguments)));
                    Require(runtime.PendingTicket?.Payload == uint.MaxValue, "Non-arity1 native752 overwrote its previous threshold.");
                    runtime.Resume(runtime.PendingTicket);
                }
                var unknown = new ScenarioRuntime(new ScenarioGameState(), commands);
                Require(unknown.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(752))) == ScenarioRuntimeStatus.Faulted &&
                    unknown.Error is NotSupportedException, "Unknown initial ScriptProcess threshold was fabricated.");
                CheckExternalReleaseTopology(holder, host, session, runtime, sink);
                Set(session, "active", true);
                Set(session, "bodyOwner", Owner(false));
                foreach (var row in fixture["started"])
                {
                    runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(751)));
                    if ((int)row["delayed"] == 0) runtime.ObserveNativeMotionStart(42);
                    Require(sink.IsComplete(runtime.PendingTicket) == (bool)row["complete"], "External native751 differs: " + row);
                    runtime.Resume(runtime.PendingTicket);
                }
                Set(session, "delayedMotion", null);
                Set(session, "appearancePendingCount", 1);
                runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(751)));
                Require(!sink.IsComplete(runtime.PendingTicket), "Async model loading falsely published a started motion.");
                Set(session, "appearancePendingCount", 0);
                Require(!sink.IsComplete(runtime.PendingTicket), "Completing a load falsely published a started motion.");
                runtime.ObserveNativeMotionStart(42);
                Require(sink.IsComplete(runtime.PendingTicket), "Started motion still waits for its loop to end.");
                runtime.Resume(runtime.PendingTicket);
                CheckEmbedded(holder, fixture);
                CheckScriptMotionStartAndForce(holder);
                Debug.Log("LOVEPLUS_MOTION_WAIT_OK actual native handlers/Bootstrap; 192 external, 96 embedded and 96 title frame cases; 96 external topology/8 embedded release cases; delayed-start, loading, exact arity and unknown threshold gates");
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); }
        }

        private static void VerifyMotionWaitReturns()
        {
            var fixture = JObject.Parse(File.ReadAllText("tools/data/motion_wait_native.json"));
            var runtime = new ScenarioRuntime(new ScenarioGameState(), LovePlusNativeCommands.CreateDefault(null));
            runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(752, 1000)));
            runtime.Resume(runtime.PendingTicket);
            foreach (var row in fixture["returns"])
            {
                var native = (int)row["native"];
                var arguments = row["arguments"].Values<uint>().ToArray();
                Require(runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(native, arguments))) ==
                    ScenarioRuntimeStatus.Suspended, "Native motion wait did not suspend: " + row);
                Require(runtime.Resume(runtime.PendingTicket, 999) == ScenarioRuntimeStatus.Completed,
                    "Native motion wait did not resume: " + row);
                var results = (System.Collections.Generic.Dictionary<int, uint>)typeof(ScenarioRuntime)
                    .GetField("operationResults", Private).GetValue(runtime);
                Require(results[0] == (uint)row["result"], "Motion wait resume changed the original ABI return: " + row);
            }
        }
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Private).SetValue(target, value);
        // These opcode fixtures exercise a real wrapper's lifetime contract
        // without loading a GLB. The caller unbinds this test wrapper before disposing the session.
        internal static LovePlusLoadedPerformanceModel ReleaseFixture(GameObject model)
        {
            var wrapper = (LovePlusLoadedPerformanceModel)FormatterServices.GetUninitializedObject(typeof(LovePlusLoadedPerformanceModel));
            Set(wrapper, "<Container>k__BackingField", model);
            return wrapper;
        }

        private static void CheckExternalReleaseTopology(GameObject holder, LovePlusDemoBootstrap host,
            LovePlusExternalModelCommandSession session, ScenarioRuntime runtime, UnityScenarioPresentationSink sink)
        {
            var rootlessActor = holder.AddComponent<LovePlusCharacterPresentationController>();
            var manager = new LovePlusNativeMotionManagerState();
            var emptyWrapper = ReleaseFixture(null);
            var fullWrapper = ReleaseFixture(holder);
            var queue = (LovePlusMotionPlaybackQueue)session.GetType().GetField("motionQueue", Private).GetValue(session);
            var command = NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(51));
            var missingLayers = new[] { "actor", "C2", "manager", "wrapper", "model", "nothing" };
            try
            {
                foreach (var missing in missingLayers)
                foreach (var pending in new[] { false, true })
                foreach (var queued in new[] { false, true })
                foreach (var descriptorActive in new[] { false, true })
                foreach (var phaseReady in new[] { false, true })
                {
                    Set(host, "characterPresentation", missing == "C2" ? rootlessActor : null);
                    Set(session, "active", missing != "actor" && missing != "C2");
                    Set(session, "motionManager", missing == "manager" ? null : manager);
                    Set(session, "loaded", missing == "wrapper" ? null : missing == "model" ? emptyWrapper : fullWrapper);
                    var owner = descriptorActive ? new LovePlusNativeMotionOwnerState(1, _ => 10) : null;
                    if (owner != null) typeof(LovePlusNativeMotionOwnerState).GetProperty("Ended").SetValue(owner, phaseReady);
                    Set(session, "bodyOwner", owner);
                    Set(session, "delayedMotion", pending ? new LovePlusMotionPlaybackRequest(1, new uint[] { 1 }) : null);
                    queue.Cancel();
                    if (queued) { queue.Request(1, new uint[] { 1 }, false); queue.Request(2, new uint[] { 2 }, true); }
                    runtime.Start(command);
                    var first = sink.IsComplete(runtime.PendingTicket);
                    var released = owner?.Release == true;
                    var second = sink.IsComplete(runtime.PendingTicket);
                    var absentActorController = missing == "actor" || missing == "C2";
                    var managerCanPoll = !pending && (missing == "nothing" || missing == "model");
                    var currentBodyActive = missing == "nothing" && descriptorActive;
                    Require(first == (absentActorController || (managerCanPoll && !queued && !currentBodyActive)) &&
                        released == (managerCanPoll && currentBodyActive) &&
                        second == (absentActorController || (managerCanPoll && !queued && (!currentBodyActive || phaseReady))),
                        $"Native51 first/release/second differed in original topology: {missing}, pending={pending}, queued={queued}, active={descriptorActive}, ready={phaseReady}");
                    runtime.Resume(runtime.PendingTicket);
                }
                // A preview can stop ticking. Native51 still asks the real body
                // to let the phase end while a non-motion appearance job is pending.
                var body = Owner(false);
                Set(session, "bodyOwner", body); Set(session, "delayedMotion", null); queue.Cancel();
                Set(session, "appearancePendingCount", 1); session.SetPlaybackPaused(true);
                Require(!session.PollNativeMotionRelease() && body.Release && !session.PollMotionCompletion(true),
                    "Native51 treated a paused preview or unrelated appearance work as an accepted pending start.");
            }
            finally
            {
                Set(host, "characterPresentation", null); Set(session, "loaded", null);
                Set(session, "appearancePendingCount", 0); Set(session, "delayedMotion", null);
                session.SetPlaybackPaused(false); queue.Cancel();
            }
        }

        private static LovePlusNativeMotionOwnerState Owner(bool complete)
        {
            var value = new LovePlusNativeMotionOwnerState(complete ? 0 : 3, _ => 10, complete ? 1 : 2, complete ? 10 : 0);
            if (complete) value.Tick(0);
            Require(value.Complete == complete, "Invalid body clock fixture.");
            return value;
        }

        private static void CheckEmbedded(GameObject holder, JObject fixture)
        {
            var host = holder.GetComponent<LovePlusDemoBootstrap>();
            var actor = holder.AddComponent<LovePlusCharacterPresentationController>();
            var embedded = new LovePlusEmbeddedMotionRuntime(holder, new System.Collections.Generic.Dictionary<string, int>());
            Set(actor, "embeddedMotion", embedded); Set(host, "characterPresentation", actor); Set(host, "scenarioSessionActive", false);
            var poll = (Func<ScenarioAsyncTicket, bool>)Delegate.CreateDelegate(typeof(Func<ScenarioAsyncTicket, bool>), host,
                typeof(LovePlusDemoBootstrap).GetMethod("IsScenarioMotionWaitComplete", Private));
            foreach (var row in fixture["elapsed"].Where(value => (bool)value["present"]))
            {
                var owner = new LovePlusNativeMotionOwnerState(3, _ => 100, 2,
                    BitConverter.Int32BitsToSingle(unchecked((int)(uint)row["frame_bits"])));
                typeof(LovePlusEmbeddedMotionRuntime).GetProperty("Owner").SetValue(embedded, owner);
                var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Motion, (uint)row["raw_milliseconds"], motionWaitKind: ScenarioMotionWaitKind.FrameElapsed);
                Require(poll(ticket) == (bool)row["complete"], "Embedded native752 differs: " + row);
                var title = holder.GetComponent<LovePlusTitleGirlPlayback>() ?? holder.AddComponent<LovePlusTitleGirlPlayback>();
                Set(title, "character", actor);
                Require(title.IsComplete(ticket) == (bool)row["complete"], "Title native752 differs: " + row);
            }
            var queue = (LovePlusMotionPlaybackQueue)embedded.GetType().GetField("queue", Private).GetValue(embedded);
            foreach (var row in fixture["release"].Where(value => (bool)value["present"]))
            {
                var owner = Owner((bool)row["owner_complete"]);
                typeof(LovePlusEmbeddedMotionRuntime).GetProperty("Owner").SetValue(embedded, owner);
                queue.Cancel();
                if ((bool)row["queued"]) { queue.Request(1, new uint[] { 1 }, false); queue.Request(2, new uint[] { 2 }, true); }
                Set(embedded, "delayed", (bool)row["paused"] ? new LovePlusMotionPlaybackRequest(1, new uint[] { 1 }) : null);
                var released = owner.Release;
                var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Motion, motionWaitKind: ScenarioMotionWaitKind.Release);
                Require(poll(ticket) == (bool)row["complete"] && (!released && owner.Release) == (bool)row["release"], "Embedded native51 differs: " + row);
            }
            queue.Cancel();
            foreach (var row in fixture["started"])
            {
                Set(embedded, "delayed", (int)row["delayed"] == 0 ? null : new LovePlusMotionPlaybackRequest(1, new uint[] { 1 }));
                Require(poll(new ScenarioAsyncTicket(ScenarioTicketKind.Motion, motionWaitKind: ScenarioMotionWaitKind.Start)) == (bool)row["complete"], "Embedded751 differs.");
            }
            Set(embedded, "delayed", null);
            Set(embedded, "delayed", new LovePlusMotionPlaybackRequest(545, new uint[] { 3000, 0, 545 }));
            Require(!actor.IsMotionComplete && poll(new ScenarioAsyncTicket(ScenarioTicketKind.Motion, 545,
                motionWaitKind: ScenarioMotionWaitKind.ModelTask)), "Embedded model task waited for an unrelated delayed start/phase end.");
            Set(embedded, "delayed", null);
        }

        private static void CheckScriptMotionStartAndForce(GameObject holder)
        {
            const uint selector = 471; // Clock-seeded auto-idle target in force-queue evidence.
            using var body = new LovePlusEmbeddedMotionRuntime(holder,
                new System.Collections.Generic.Dictionary<string, int>()) { CharacterAxis = 0 };
            var sink = holder.AddComponent<UnityScenarioPresentationSink>();
            var state = new ScenarioGameState();
            var expectedRandom = new ScenarioGameState();
            var runtime = new ScenarioRuntime(state, LovePlusNativeCommands.CreateDefault(sink));
            var idle = new LovePlusNativeGazeState();
            body.ConfigureScriptIdle = (enabled, random, initializeInactive) =>
                idle.ConfigureIdle(enabled, random, initializeInactive);
            sink.NativeMainMotionRequested += (process, selected, args, force) =>
                body.Request(selected, false, args, scriptProcess: process, force: force);
            body.MotionStarted += _ => runtime.ObserveNativeMotionStart(body.Target.native_motion_list_index);
            Require(runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(50, selector),
                LoverDateScriptSmokeTest.Call(751, uint.MaxValue))) == ScenarioRuntimeStatus.Suspended,
                "Native50 did not publish a model task.");
            expectedRandom.NextRandomUnitFloat();
            Require(state.CaptureRandomState().SequenceEqual(expectedRandom.CaptureRandomState()) && idle.IdleEnabled,
                "Native50 did not prepare the gaze on its actual Process RNG.");
            body.Tick(0);
            var previous = body.Owner;
            Require(previous != null && !body.HasDelayedStart && runtime.PendingTicket?.MotionWaitKind == ScenarioMotionWaitKind.ModelTask,
                "A ready body waited for script continuation instead of starting.");
            runtime.Resume(runtime.PendingTicket);
            Require(runtime.PendingTicket?.MotionWaitKind == ScenarioMotionWaitKind.Start && !runtime.MotionStartPending,
                "Native751 lost the start of the immediately preceding model task.");
            Require(previous != null && ScenarioMotionWaitRules.IsComplete(runtime.PendingTicket, null) &&
                state.CaptureRandomState().SequenceEqual(expectedRandom.CaptureRandomState()),
                "Native751 did not receive the actual start, or the start drew RNG twice.");
            runtime.Resume(runtime.PendingTicket);
            // Reusing a selector must not replay the previous start receipt.
            runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(50, selector),
                LoverDateScriptSmokeTest.Call(751)));
            Require(!body.HasDelayedStart && state.CaptureRandomState().SequenceEqual(expectedRandom.CaptureRandomState()),
                "An ordinary same-MotionList request restarted or drew idle RNG.");
            runtime.Resume(runtime.PendingTicket);
            Require(runtime.MotionStartPending, "A deduplicated motion invented a start receipt.");
            runtime.ObserveNativeMotionStart(0);
            runtime.Resume(runtime.PendingTicket);
            Require(runtime.Start(NativeAsyncRegistrationSmokeTest.Program(
                LoverDateScriptSmokeTest.Call(942, 5, 200, 0xabcd01d7))) == ScenarioRuntimeStatus.Completed &&
                runtime.MotionTaskSelector == selector && body.HasDelayedStart && !idle.IdleEnabled,
                "Native942 did not normalize its selector or prepare an immediate-return forced request.");
            expectedRandom.NextRandomUnitFloat();
            Require(state.CaptureRandomState().SequenceEqual(expectedRandom.CaptureRandomState()),
                "Forced auto-idle target must prepare a random deadline even with the idle gates disabled.");
            body.Tick(.006f);
            Require(body.Owner != null && !ReferenceEquals(previous, body.Owner),
                "Native942 kept the same body resource instead of restarting.");
            runtime.Start(NativeAsyncRegistrationSmokeTest.Program(LoverDateScriptSmokeTest.Call(751, 123)));
            runtime.ObserveNativeMotionStart(1);
            Require(!ScenarioMotionWaitRules.IsComplete(runtime.PendingTicket, null), "Native751 accepted a wrong MotionList index.");
            runtime.ObserveNativeMotionStart(0);
            Require(ScenarioMotionWaitRules.IsComplete(runtime.PendingTicket, null), "Native751 missed its exact index-0 receipt.");
            runtime.Resume(runtime.PendingTicket);
        }
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
