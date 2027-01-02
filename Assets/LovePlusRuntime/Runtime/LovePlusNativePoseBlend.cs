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
                bones[i].GetLocalPositionAndRotation(out positions[i], out rotations[i]);
                scales[i] = bones[i].localScale;
            }
        }

        public void Apply(float currentWeight)
        {
            for (var i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                bone.GetLocalPositionAndRotation(out var position, out var rotation);
                bone.SetLocalPositionAndRotation(
                    Vector3.LerpUnclamped(positions[i], position, currentWeight),
                    Rotation(rotations[i], rotation, currentWeight));
                bone.localScale = Vector3.LerpUnclamped(scales[i], bone.localScale, currentWeight);
            }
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
