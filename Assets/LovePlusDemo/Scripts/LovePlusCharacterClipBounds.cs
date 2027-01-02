using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using LovePlus.Models;
using UnityEngine;

namespace LovePlus.Demo
{
    // A positive result permits skipping the character depth clip for this draw.
    // Unrecognized geometry and incomplete binding transactions keep the shader test.
    internal sealed class LovePlusCharacterClipBounds
    {
        private const float PaddingCm = 1f;

        private struct BoneBox
        {
            public int Index;
            public Bounds Box;
        }

        private sealed class Binding
        {
            public Mesh Mesh;
            public Transform Root;
            public LovePlusNativeBoneMatrices Owner;
            public Transform[] Bones;
            public BoneBox[] Boxes;
        }

        // Only native expanded meshes have immutable geometry and bind poses.
        // Weak keys let their existing eviction policy control this cache too.
        private static readonly ConditionalWeakTable<Mesh, BoneBox[]> Geometry =
            new ConditionalWeakTable<Mesh, BoneBox[]>();
        private readonly Dictionary<SkinnedMeshRenderer, Binding> bindings =
            new Dictionary<SkinnedMeshRenderer, Binding>();
        private readonly List<Vector3> positions = new List<Vector3>();
        private readonly List<Matrix4x4> bindposes = new List<Matrix4x4>();
        private BoneBox[] scratch = Array.Empty<BoneBox>();

        public void Clear() => bindings.Clear();

        public bool Contains(Renderer renderer, Vector4 range, Vector4 plane)
        {
            if (range.z == 0f) return true;
            if (renderer == null || range.z != 1f || !(range.x > float.NegativeInfinity &&
                range.y < float.PositiveInfinity && range.y > range.x + 2f * PaddingCm) ||
                !(plane.x * plane.x + plane.y * plane.y + plane.z * plane.z > 0f))
                return false;

            if (renderer is MeshRenderer rigid)
            {
                if (rigid.isPartOfStaticBatch || rigid.additionalVertexStreams != null ||
                    !rigid.TryGetComponent<MeshFilter>(out var filter)) return false;
                var mesh = filter.sharedMesh;
                return mesh != null && mesh.vertexCount > 0 && mesh.blendShapeCount == 0 &&
                    Inside(mesh.bounds, rigid.localToWorldMatrix, range, plane);
            }

            if (!(renderer is SkinnedMeshRenderer skin) || skin.TryGetComponent<Cloth>(out _)) return false;
            var expanded = skin.sharedMesh;
            if (expanded == null || !expanded.isReadable || expanded.blendShapeCount != 0) return false;
            if (!bindings.TryGetValue(skin, out var binding))
                bindings.Add(skin, binding = new Binding());

            // Clothing and hair can live outside the skeleton's hierarchy.
            var root = skin.rootBone;
            Transform[] actual = null;
            if (binding.Root != root || binding.Mesh != expanded)
            {
                binding.Root = root;
                binding.Mesh = expanded;
                actual = skin.bones;
                binding.Owner = FindOwner(skin, root, actual);
                binding.Bones = null;
            }
            if (binding.Owner == null) return false;
            var bones = binding.Owner.BoundBones(skin);
            if (bones == null) return false;
            if (!ReferenceEquals(binding.Bones, bones))
            {
                // Unity's bones getter allocates. Check the actual slot order only
                // on publication/rebind, never during steady-state animation.
                binding.Bones = bones;
                binding.Boxes = Matches(actual ?? skin.bones, bones) ? GetBoxes(expanded) : Array.Empty<BoneBox>();
            }

            foreach (var item in binding.Boxes)
            {
                if ((uint)item.Index >= (uint)bones.Length) return false;
                var bone = bones[item.Index];
                if (bone == null || !Inside(item.Box, bone.localToWorldMatrix, range, plane)) return false;
            }
            return binding.Boxes.Length != 0;
        }

        private static LovePlusNativeBoneMatrices FindOwner(SkinnedMeshRenderer skin, Transform root, Transform[] actual)
        {
            var owner = root != null ? root.GetComponentInParent<LovePlusNativeBoneMatrices>(true) : null;
            if (owner == null) owner = skin.GetComponentInParent<LovePlusNativeBoneMatrices>(true);
            if (owner != null && owner.BoundBones(skin) != null) return owner;
            // Some attachments omit rootBone and unused slots can point back
            // to the source hierarchy. Only accept an owner of this renderer.
            foreach (var bone in actual)
            {
                if (bone == null) continue;
                var candidate = bone.GetComponentInParent<LovePlusNativeBoneMatrices>(true);
                if (candidate != null && candidate.BoundBones(skin) != null) return candidate;
            }
            return owner;
        }

        private static bool Matches(Transform[] actual, Transform[] expected)
        {
            if (actual.Length != expected.Length) return false;
            for (var i = 0; i < actual.Length; i++)
                if (actual[i] != expected[i]) return false;
            return true;
        }

        private BoneBox[] GetBoxes(Mesh mesh)
        {
            if (Geometry.TryGetValue(mesh, out var boxes)) return boxes;
            boxes = Build(mesh);
            Geometry.Add(mesh, boxes);
            return boxes;
        }

        private BoneBox[] Build(Mesh mesh)
        {
            // Linear blend skinning is a convex combination of the transformed
            // positions. Cover every nonzero influence, even a tiny secondary one.
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            if (counts.Length != mesh.vertexCount || weights.Length == 0) return Array.Empty<BoneBox>();
            mesh.GetBindposes(bindposes);
            mesh.GetVertices(positions);
            if (scratch.Length < bindposes.Count) scratch = new BoneBox[bindposes.Count];
            for (var i = 0; i < bindposes.Count; i++) scratch[i].Index = -1;
            var cursor = 0;
            var active = 0;
            for (var i = 0; i < counts.Length; i++)
            {
                var count = counts[i];
                if (count == 0 || count > 4 || cursor + count > weights.Length) return Array.Empty<BoneBox>();
                var sum = 0f;
                for (var j = 0; j < count; j++)
                {
                    var influence = weights[cursor++];
                    var index = influence.boneIndex;
                    if (!(influence.weight > 0f) || (uint)index >= (uint)bindposes.Count)
                        return Array.Empty<BoneBox>();
                    sum += influence.weight;
                    var point = bindposes[index].MultiplyPoint3x4(positions[i]);
                    if (!(point.sqrMagnitude < float.PositiveInfinity)) return Array.Empty<BoneBox>();
                    ref var item = ref scratch[index];
                    if (item.Index < 0)
                    {
                        item.Index = index;
                        item.Box = new Bounds(point, Vector3.zero);
                        active++;
                    }
                    else item.Box.Encapsulate(point);
                }
                if (Mathf.Abs(sum - 1f) > 1e-5f) return Array.Empty<BoneBox>();
            }
            if (cursor != weights.Length) return Array.Empty<BoneBox>();
            var boxes = new BoneBox[active];
            var slot = 0;
            for (var i = 0; i < bindposes.Count; i++)
                if (scratch[i].Index >= 0) boxes[slot++] = scratch[i];
            return boxes;
        }

        private static bool Inside(Bounds box, Matrix4x4 world, Vector4 range, Vector4 plane)
        {
            // Pull the centimetre plane back into box space. This preserves
            // nonuniform scale, reflections and the affine skin proxies' shear.
            var local = world.transpose * plane;
            var center = box.center;
            var extent = box.extents;
            var depth = local.x * center.x + local.y * center.y + local.z * center.z + local.w;
            var radius = Mathf.Abs(local.x) * extent.x + Mathf.Abs(local.y) * extent.y +
                Mathf.Abs(local.z) * extent.z;
            return radius >= 0f && depth - radius > range.x + PaddingCm && depth + radius < range.y - PaddingCm;
        }
    }
}
