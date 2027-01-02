using System;
using System.Collections.Generic;
using System.IO;
using LovePlus.Models;
using UnityEngine;
using Pose = LovePlus.Models.LovePlusAnimationRuntimePlayer.SampledBonePose;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusAnimationSamplingSmokeTest
    {
        public static void RunFromCommandLine()
        {
            var payload = BuildMotion();
            var old = LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting;
            try
            {
                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = true;
                Check(payload);
                var native = LovePlusNativeAnimationBridge.IsNativeBinaryLoaded;
                if (native)
                {
                    LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = false;
                    using var handle = LovePlusNativeAnimationBridge.TryParseMot(payload);
                    var bindings = new LovePlusNativeAnimationBridge.NativeBoundTrack[3];
                    for (var i = 0; i < bindings.Length; i++) bindings[i].TrackIndex = i;
                    var poses = new LovePlusNativeAnimationBridge.NativeUnityPose[bindings.Length];
                    if (!LovePlusNativeAnimationBridge.TrySampleMotBatch(handle, 8.5f, bindings, bindings.Length, poses) ||
                        Mathf.Abs(poses[0].Py - .49125f) > 1e-6f)
                        throw new InvalidOperationException("Native sampling failed for the MOT fixture.");
                    Check(payload);
                }
                Debug.Log($"LOVEPLUS_ANIMATION_SAMPLING_OK managed=True native={native}");
            }
            finally { LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = old; }
        }

        private static void Check(byte[] payload)
        {
            var root = new GameObject("Motion test");
            Transform Bone(string name)
            {
                var bone = new GameObject(name).transform;
                bone.SetParent(root.transform, false);
                return bone;
            }
            try
            {
                var target = Bone("moving");
                var reference = Bone("reference");
                var single = Bone("single");
                var control = Bone("separate setters");
                reference.localPosition = Vector3.one;
                using var player = LovePlusAnimationRuntimePlayer.Create(
                    new LovePlusAnimationPackEntry { format = "MOT" }, payload);
                player.Bind(new Dictionary<int, Transform> { [1] = target, [2] = reference, [3] = single });
                var samples = new Dictionary<Transform, Pose>();
                var blend = new LovePlusNativePoseBlend(new[] { target });
                // A rejected sample must neither read a negative index nor carry
                // the last key forward. Following finite seeks must still work.
                player.SamplePose(float.NaN, samples);
                if (!samples[target].Position.Equals(Vector3.zero) ||
                    !samples[reference].Position.Equals(Vector3.one) || !samples[single].Position.Equals(Vector3.zero))
                    throw new InvalidOperationException("Invalid MOT frame did not retain the reference pose.");
                // One timeline has a repeated key at 5. The second half starts at the last such key.
                foreach (var (frame, key, y) in new[]
                {
                    (-1f, 0f, 0f), (1f, 0f, 0f), (3f, .5f, 9.5f), (5f, 2f, 40f),
                    (8.5f, 2.5f, 49.125f), (17f, 3f, 60f), (5f, 2f, 40f), (3f, .5f, 9.5f)
                })
                {
                    var previous = Pose.Read(target);
                    blend.CapturePrevious();
                    samples.Clear();
                    player.SamplePose(frame, samples);
                    var pose = samples[target];
                    if (samples.Count != 3 || !previous.Position.Equals(target.localPosition) ||
                        !samples[reference].Position.Equals(Vector3.one) || samples[single].Position.x != -.5f ||
                        !pose.Position.Equals(new Vector3(-(100f + key * 4f), y, 0) * .01f) ||
                        !pose.Scale.Equals(new Vector3(1, 1 + key * .25f, 1)) ||
                        Mathf.Abs(pose.Rotation.x - Mathf.Sin(key * .125f)) > 1e-6f)
                        throw new InvalidOperationException($"Incorrect MOT sample at {frame}.");

                    // Compare each combined transform update to the original individual setters.
                    player.SampleFrame(frame);
                    Compare(pose);
                    var expected = Pose.Blend(previous, Pose.Read(target), .375f);
                    blend.Apply(.375f);
                    Compare(expected);
                    pose.Apply(target);
                    Compare(pose);
                }
                // Use a non-power-of-two interval and fractional playback steps. Compare
                // the managed Hermite channel to the previous scalar arithmetic directly.
                if (LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting)
                {
                    for (var frame = 5.125f; frame < 12f; frame += .625f)
                    {
                        var u = (frame - 5) / 7;
                        var u2 = u * u;
                        var u3 = u2 * u;
                        var y = (2f * u3 - 3f * u2 + 1f) * 40f + (u3 - 2f * u2 + u) * 7f +
                            (-2f * u3 + 3f * u2) * 60f + (u3 - u2) * 7f * 2f;
                        // The original player stores the raw scalar in a Vector3 before
                        // converting units. Match both float stores on Mono.
                        var expected = new Vector3(0f, y, 0f) * .01f;
                        samples.Clear();
                        player.SamplePose(frame, samples);
                        var actual = samples[target].Position.y;
                        if (actual != expected.y)
                            throw new InvalidOperationException(
                                $"MOT interpolation drifted at {frame}. Expected {expected.y:R}, got {actual:R}.");
                    }
                }
                player.Restore();
                Compare(new Pose { Rotation = Quaternion.identity, Scale = Vector3.one });

                void Compare(Pose expected)
                {
                    control.localPosition = expected.Position;
                    control.localRotation = expected.Rotation;
                    control.localScale = expected.Scale;
                    if (!target.localPosition.Equals(control.localPosition) ||
                        !target.localRotation.Equals(control.localRotation) ||
                        !target.localScale.Equals(control.localScale))
                        throw new InvalidOperationException("Local transform update changed the sampled pose.");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static byte[] BuildMotion()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x20544f4d); // MOT
            writer.Write(1); writer.Write(3); writer.Write(232); writer.Write(16);
            writer.Write(132); writer.Write(180); // Hermite and linear tables
            writer.Write(40); writer.Write(116); writer.Write(120); // Track starts
            writer.Write((ushort)4); writer.Write((ushort)0x1a2); // Tx, Ty, Rx, Sy
            foreach (ushort key in new ushort[] { 1, 5, 5, 12 }) writer.Write(key);
            for (uint i = 0; i < 4; i++)
            {
                writer.Write(0x80000000u + i * 3); writer.Write(i);
                writer.Write(0x80000001u + i * 3); writer.Write(0x80000002u + i * 3);
            }
            writer.Write((ushort)0); writer.Write((ushort)0x100); // Empty, retain reference
            writer.Write((ushort)1); writer.Write((ushort)0x100);
            writer.Write((ushort)5); writer.Write((ushort)0xa0a0); writer.Write(0x8000000cu);
            for (var i = 0; i < 4; i++)
            {
                writer.Write(20f * i); writer.Write(2f); writer.Write(1f);
            }
            for (var i = 0; i < 4; i++)
            {
                writer.Write(100f + i * 4f); writer.Write(i * .25f); writer.Write(1f + i * .25f);
            }
            writer.Write(50f);
            writer.Write(1); writer.Write(2); writer.Write(3);
            return stream.ToArray();
        }
    }
}
