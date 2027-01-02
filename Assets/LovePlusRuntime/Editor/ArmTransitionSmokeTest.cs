using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using LovePlus.Models;
using UnityEngine;

namespace LovePlus.Scenario.Editor
{
    public static class ArmTransitionSmokeTest
    {
        public static void RunFromCommandLine() => Debug.Log("ARM_TRANSITION_PASS checks=" + Verify());

        public static int Verify()
        {
            var checks = 0;
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException(message);
                checks++;
            }

            var bones = new Dictionary<int, Transform>();
            try
            {
                foreach (var id in new[] { 23, 28, 35, 40 })
                    bones[id] = new GameObject("bone_" + id).transform;

                // Both arms cross. Only the left can be enabled for a stable selector.
                using var old = Clip(bones, -90, 90, 1);
                using var next = Clip(bones, -90, 90, 30);
                // The trailing key beyond the clip duration makes sampling F30 fail.
                using var shortClip = Clip(bones, -90, 45, 9, duration: 9);
                using var missing = Clip(bones, -90, 90, 30, elbowId: 99);
                using var first = Clip(bones, -90, 90, 30, armFirst: true);
                using var farOld = Clip(bones, -30, -30, 30);
                using var farNext = Clip(bones, 30, 30, 30);
                var blend = new LovePlusNativePoseBlend(bones.Values);
                old.SampleFrame(.95f);
                next.SampleFrame(0);
                var before = bones[23].localRotation;
                for (var selector = 0; selector <= 15; selector++)
                {
                    blend.PrepareArmTransition(old, next, old.CurrentFrame, selector);
                    Check(blend.CorrectsLeftArm == (selector == 0 || selector == 1 || selector == 2 ||
                        selector == 5 || selector == 15), "Upper selector " + selector);
                }
                Check(old.CurrentFrame == .95f && next.CurrentFrame == 0 &&
                    Same(before, bones[23].localRotation), "Probe moved a player or bone");
                blend.PrepareArmTransition(old, shortClip, .95f, 0);
                Check(blend.CorrectsLeftArm, "Short clip must use its final frame");
                blend.PrepareArmTransition(old, next, 1, 0);
                Check(!blend.CorrectsLeftArm, "Same side of shoulder");
                blend.PrepareArmTransition(farOld, farNext, 0, 0);
                Check(!blend.CorrectsLeftArm, "Elbows too far from the torso");
                blend.PrepareArmTransition(old, missing, 0, 0);
                Check(!blend.CorrectsLeftArm, "Missing elbow track");
                blend.PrepareArmTransition(first, next, 0, 0);
                Check(!blend.CorrectsLeftArm, "Track zero");

                blend.PrepareArmTransition(old, next, .95f, 0);
                var rebound = new LovePlusNativePoseBlend(bones.Values);
                rebound.RestoreArmTransition(old, next, blend.CorrectsLeftArm);
                foreach (var weight in new[] { 0f, .2f, .5f, 1f })
                {
                    foreach (var bone in bones.Values) bone.localRotation = AroundY(80);
                    rebound.CapturePrevious();
                    rebound.Apply(weight);
                    // An upper layer may have overwritten the elbow after body blending.
                    bones[28].localRotation = AroundY(-60);
                    bones[28].localPosition = Vector3.one;
                    rebound.ApplyArmTransition();
                    var strength = Mathf.Sin(Mathf.PI * weight);
                    Check(Same(bones[23].localRotation, AroundY(80 * (1 - .15f * strength))), "Arm strength");
                    Check(Same(bones[28].localRotation, AroundY(-60 * (1 - .45f * strength))), "Elbow strength");
                    Check(Same(bones[35].localRotation, AroundY(80)) && Same(bones[40].localRotation, AroundY(80)),
                        "Right side changed");
                    Check(bones[28].localPosition == Vector3.one && bones[28].localScale == Vector3.one,
                        "Non-rotation changed");
                }
                return checks;
            }
            finally
            {
                foreach (var bone in bones.Values) UnityEngine.Object.DestroyImmediate(bone.gameObject);
            }
        }

        private static bool Same(Quaternion a, Quaternion b) => Mathf.Abs(Quaternion.Dot(a, b)) > .999999f;

        private static Quaternion AroundY(float degrees)
        {
            var angle = degrees * Mathf.Deg2Rad * .5f;
            return new Quaternion(0, Mathf.Sin(angle), 0, Mathf.Cos(angle));
        }

        // Synthetic linear Y tracks. The first ID is intentionally unbound.
        private static LovePlusAnimationRuntimePlayer Clip(Dictionary<int, Transform> bones,
            float start, float middle, ushort key, int duration = 60, int elbowId = 28, bool armFirst = false)
        {
            var ids = new[] { armFirst ? 23 : 0, armFirst ? 0 : 23, elbowId, 35, 40 };
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            const int trackBytes = 24;
            var tracks = 28 + 4 * ids.Length;
            var linear = tracks + trackBytes * ids.Length;
            w.Write(0x20544f4d); w.Write(0); w.Write(ids.Length); w.Write(linear + 16);
            w.Write(duration); w.Write(0); w.Write(linear);
            for (var i = 0; i < ids.Length; i++) w.Write(tracks + trackBytes * i);
            foreach (var id in ids)
            {
                w.Write((ushort)3); w.Write((ushort)0x10);
                w.Write((ushort)0); w.Write(key); w.Write((ushort)60);
                w.Write((ushort)0xa0a0); // Native MOT padding for an odd number of keys.
                var index = id == 35 ? 0x80000002u : 0x80000000u;
                w.Write(index); w.Write(index + 1); w.Write(index);
            }
            foreach (var angle in new[] { start, middle, -start, -middle }) w.Write(angle * Mathf.Deg2Rad);
            foreach (var id in ids) w.Write(id);
            var player = LovePlusAnimationRuntimePlayer.Create(new LovePlusAnimationPackEntry { format = "MOT" },
                stream.ToArray());
            if (LovePlusNativeAnimationBridge.IsActive)
            {
                // Match the Player fast path. Editor clips normally retain their managed curves,
                // which can mask a probe that never samples the native track.
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var clip = (LovePlusMotClip)typeof(LovePlusAnimationRuntimePlayer).GetField("mot", flags).GetValue(player);
                if (!clip.HasNativeHandle)
                    throw new InvalidOperationException("Arm fixture fell back to managed MOT parsing.");
                var clipTracks = (Array)typeof(LovePlusMotClip).GetProperty("Tracks", flags).GetValue(clip);
                foreach (var track in clipTracks)
                    track.GetType().GetField("Channels").SetValue(track, Array.Empty<int>());
            }
            player.Bind(bones);
            player.Restore();
            return player;
        }
    }
}
