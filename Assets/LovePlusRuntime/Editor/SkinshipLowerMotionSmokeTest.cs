#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using LovePlus.Models;
using UnityEngine;
using static LovePlus.Scenario.Editor.LoverDateScriptSmokeTest;

namespace LovePlus.Scenario.Editor
{
    public static class SkinshipLowerMotionSmokeTest
    {
        private sealed class Sink : IScenarioPresentationSink, IScenarioSkinshipLowerMotionSource
        {
            public LovePlusNativeMotionRegionState SkinshipLowerMotion { get; set; }
            public LovePlusNativeMotionRegionState ResolveSkinshipLowerMotion(uint storyGirl) => SkinshipLowerMotion;
            public void PlayVoice(uint id) { }
            public void PlayMotion(uint id, bool queued) { }
            public void SetFace(uint id, bool queued) { }
            public void SetBackground(uint id) { }
            public void ShowDialogue(SceneDialogueLine line) { }
            public void ShowChoiceCandidates(IReadOnlyList<SceneChoiceCandidate> choices) { }
        }

        public static void RunFromCommandLine()
        {
            CheckMode(1);
            CheckMode(2);
            Debug.Log("LOVEPLUS_SKINSHIP_LOWER_MOTION_OK");
        }

        private static void CheckMode(byte mode)
        {
            void Require(bool condition, string reason)
            {
                if (!condition) throw new InvalidOperationException("Contact mode " + mode + " " + reason);
            }

            var sink = new Sink();
            var commands = LovePlusNativeCommands.CreateDefault(sink);
            var vm = new ScenarioRuntime(new ScenarioGameState(), commands) { RejectGenericPortableCommands = true };
            var progression = new LovePlusProgressionState();
            progression.LoverMode.CompleteConfession(1, progression.Relationship(1), progression.Calendar.OriginalDate);
            using var control = new LovePlusLoverSkinshipControlOwner(progression.LoverMode, null, _ => { });
            var process = new LovePlusLoverScriptProcessState(interaction: control);
            vm.LoverScriptProcess = process;
            process.Configure(commands);
            var lower = new LovePlusNativeMotionRegionState(
                new[] { null, "seatA", "seatB", "walk", "manual" }, key => key == "walk" ? 45 : 100);
            void Tick(float ms, bool bodyBusy = false) => lower.Tick(ms, "gesture", 12, bodyBusy);
            void Begin() => Execute(vm, Call(862, 0, 1));
            void End() => Execute(vm, Call(864));

            lower.Select(4, 0, "gesture", 12);
            Tick(0);
            control.OrdinaryReaction.Mode = mode;
            process.SetSituation(2);
            Begin(); // No actor yet.
            sink.SkinshipLowerMotion = lower;
            process.ResolveSituation(-1, null);
            Begin();
            process.ResolveSituation(1, 7);
            Execute(vm, Call(862, 0, 2)); // Another girl.
            control.OrdinaryReaction.Mode = 0;
            Begin();
            control.OrdinaryReaction.Mode = mode;
            Execute(vm, Call(863));
            Require(lower.Selector == 4, "changed an unrelated dialogue, absent model or unresolved scene");

            control.OrdinaryReaction.Success = 1;
            Begin();
            Require(Execute(vm, Call(235)) == 0 && Execute(vm, Call(219)) == 9 &&
                Execute(vm, Call(865)) == (mode == 1 ? 8u : 35u) && Execute(vm, Call(863)) == 1,
                "lost the fallback controller state or result while acquiring the lower track");
            Tick(25, true);
            Require(lower.Selector == 1 && lower.Pending && !lower.Transitioning, "did not wait for the main blend");
            Tick(500);
            Require(lower.Transitioning && lower.Descriptors[2].First.Resource == "seatA" &&
                lower.Descriptors[2].Second.Resource == "manual" && lower.Descriptors[2].Weight == .5f,
                "did not blend from the previous selection over one second");
            Tick(500);
            process.SetSceneCameraSelector(13);
            Tick(1000);
            Require(lower.Selector == 2 && lower.Descriptors[2].First.Resource == "seatB", "missed second seat");
            process.ResolveSituation(11078, null);
            Tick(1000);
            Tick(100);
            var walking = lower.Descriptors[2];
            var frame = walking.First.Frame;
            Begin();
            Execute(vm, Call(863));
            Tick(100);
            Require(lower.Selector == 3 && ReferenceEquals(walking, lower.Descriptors[2]) &&
                walking.First.Frame > frame && !lower.Pending, "restarted a walking cycle");
            Execute(vm, Call(214, 0));
            Tick(1000);
            Require(lower.Selector == 0 && lower.Descriptors[2] == null, "did not clear standing overlay");
            End();
            Tick(1000);
            Require(lower.Selector == 4 && lower.Descriptors[2].First.Resource == "manual", "lost manual selector");

            // A costume swap replaces the visual while the script still owns the same actor.
            var original = new GameObject("Original appearance");
            var replacement = new GameObject("Replacement appearance");
            try
            {
                var ids = new Dictionary<string, int>();
                using var body = new LovePlusEmbeddedMotionRuntime(original, ids);
                var track = body.Regions.SkinshipLowerMotion;
                sink.SkinshipLowerMotion = track;
                track.Select(3, 0, null, 0);
                process.ResolveSituation(1, 7);
                Begin();
                Require(track.Selector == 1, "did not enter the first seat before changing clothes");
                body.Rebind(replacement, ids);
                Require(ReferenceEquals(body.Regions.SkinshipLowerMotion, track) && track.Selector == 1,
                    "appearance change retired the active lower task");
                process.SetSceneCameraSelector(13);
                Execute(vm, Call(863));
                Require(track.Selector == 2, "could not change seats after replacing the visual");
                End();
                Require(track.Selector == 3, "appearance change lost the original lower selector");

                Begin();
                track.Select(1, 0, null, 0);
                body.Rebind(original, ids);
                End();
                Require(track.Selector == 1, "appearance change undid an explicit lower selection");

                Begin();
                Require(track.Selector == 2, "did not reacquire the lower track");
                body.Regions.Unbind();
                Require(body.Regions.SkinshipLowerMotion == null && track.Selector == 1,
                    "full unbind kept the interaction alive");
                End();
            }
            finally
            {
                sink.SkinshipLowerMotion = lower;
                UnityEngine.Object.DestroyImmediate(replacement);
                UnityEngine.Object.DestroyImmediate(original);
            }

            process.SetSituation(2);
            Begin();
            Tick(200);
            lower.Select(3, 0, "gesture", 12); // A new immediate 595 supersedes the task.
            process.SetSituation(3);
            End();
            Tick(800);
            Tick(0);
            Require(lower.Selector == 3 && !lower.Transitioning && !lower.Pending &&
                lower.Descriptors[2].First.Resource == "walk", "overwrote manual control or blocked the next gesture");
            Begin();
            lower.Select(2, 1000, "gesture", 12);
            End();
            Require(lower.Selector == 2, "undid explicit re-selection of the automatic pose");
            Tick(1000);
            process.SetSituation(1);
            Begin();
            Require(lower.Selector == 3, "did not re-enter after the previous task");
            control.Dispose();
            Require(lower.Selector == 2, "scene disposal lost the original lower track");
        }
    }
}
#endif
