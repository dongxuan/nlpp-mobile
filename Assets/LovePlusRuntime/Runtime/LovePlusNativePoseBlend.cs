using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace LovePlus.Models
{
    // 0x6a17b0 composes translation/scale with 0x69cb54 and rotation with
    // 0x69b0e0 -> 0x632a58. It does not interpolate Euler angles.
    public sealed class LovePlusNativePoseBlend
    {
        private readonly Transform[] bones;
        private readonly Vector3[] positions;
        private readonly Vector3[] scales;
        private readonly Quaternion[] rotations;
        private Transform leftArm, leftElbow;
        private float currentWeight;
        // The previous Unity object may already be destroyed when rebinding.
        public bool CorrectsLeftArm => !ReferenceEquals(leftArm, null);
        private static readonly float ParallelThreshold = BitConverter.ToSingle(BitConverter.GetBytes(0x3f7fff59), 0);

        public LovePlusNativePoseBlend(GameObject root) : this(root.GetComponentsInChildren<Transform>(true)
            .Where(value => value.name.StartsWith("bone_", StringComparison.Ordinal))) { }

        public LovePlusNativePoseBlend(IEnumerable<Transform> targets)
        {
            bones = targets.ToArray();
            positions = new Vector3[bones.Length];
            scales = new Vector3[bones.Length];
            rotations = new Quaternion[bones.Length];
        }

        public void CapturePrevious()
        {
            for (var i = 0; i < bones.Length; i++)
            {
                positions[i] = bones[i].localPosition;
                scales[i] = bones[i].localScale;
                rotations[i] = bones[i].localRotation;
            }
        }

        public void Apply(float currentWeight)
        {
            this.currentWeight = currentWeight;
            for (var i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                bone.localPosition = Vector3.LerpUnclamped(positions[i], bone.localPosition, currentWeight);
                bone.localScale = Vector3.LerpUnclamped(scales[i], bone.localScale, currentWeight);
                bone.localRotation = Rotation(rotations[i], bone.localRotation, currentWeight);
            }
        }

        public void PrepareArmTransition(LovePlusAnimationRuntimePlayer previous,
            LovePlusAnimationRuntimePlayer current, float previousFrame, int upperSelector)
        {
            // The two native selector reads are stable during synchronous binding.
            // The right side additionally needs selector 12, excluded by this gate.
            leftArm = leftElbow = null;
            if (upperSelector != 0 && upperSelector != 1 && upperSelector != 2 &&
                upperSelector != 5 && upperSelector != 15) return;
            BindArm(previous, current, Mathf.Floor(previousFrame));
        }

        // A controller replacement keeps the original decision. Re-evaluating at
        // the advanced clock could toggle the correction in the middle of a blend.
        public void RestoreArmTransition(LovePlusAnimationRuntimePlayer previous,
            LovePlusAnimationRuntimePlayer current, bool enabled)
        {
            leftArm = leftElbow = null;
            if (enabled) BindArm(previous, current, null);
        }

        private void BindArm(LovePlusAnimationRuntimePlayer previous,
            LovePlusAnimationRuntimePlayer current, float? previousFrame)
        {
            if (previous == null || current == null) return;
            var lookAhead = Mathf.Min(30, current.DurationFrames);
            if (!previous.TrySampleTransitionJoint(23, previousFrame ?? 0, out var arm, out var from) ||
                !previous.TrySampleTransitionJoint(28, previousFrame ?? 0, out var elbow, out _) ||
                !current.TrySampleTransitionJoint(23, lookAhead, out var nextArm, out var to) ||
                !current.TrySampleTransitionJoint(28, lookAhead, out var nextElbow, out _) ||
                arm != nextArm || elbow != nextElbow || arm == elbow) return;
            if (previousFrame.HasValue)
            {
                // Shoulder-local centimetres, mirrored X in Unity. The fixed
                // lever is independent of the model's scale and wrist motion.
                var lever = new Vector3(-23.2f, 0f, -1.45906f);
                var a = from * lever;
                var b = to * lever;
                if (!(7.99163f - Mathf.Max(a.x, b.x) < 15f &&
                    ((a.z > 0f && b.z < -5f) || (b.z > 0f && a.z < -5f)))) return;
            }
            leftArm = arm;
            leftElbow = elbow;
        }

        // Run once after the regional layers have evaluated their local poses.
        public void ApplyArmTransition()
        {
            if (leftArm == null || leftElbow == null || currentWeight <= 0f || currentWeight >= 1f) return;
            var strength = Mathf.Sin(Mathf.PI * currentWeight);
            leftElbow.localRotation = Rotation(Quaternion.identity, leftElbow.localRotation, 1f - .45f * strength);
            leftArm.localRotation = Rotation(Quaternion.identity, leftArm.localRotation, 1f - .15f * strength);
        }

        public static Quaternion Rotation(Quaternion first, Quaternion second, float weight)
        {
            var dot = Quaternion.Dot(first, second);
            var sign = dot < 0f ? -1f : 1f;
            dot *= sign;
            var a = 1f - weight;
            var b = weight * sign;
            // Literal bit pattern in 0x632a58; avoid Unity's different
            // near-parallel shortcut and implicit normalization.
            if (dot < ParallelThreshold)
            {
                var angle = Mathf.Acos(dot);
                var sine = Mathf.Sin(angle);
                a = Mathf.Sin((1f - weight) * angle) / sine;
                b = Mathf.Sin(weight * angle) / sine * sign;
            }
            return new Quaternion(a * first.x + b * second.x, a * first.y + b * second.y,
                a * first.z + b * second.z, a * first.w + b * second.w);
        }
    }
}
