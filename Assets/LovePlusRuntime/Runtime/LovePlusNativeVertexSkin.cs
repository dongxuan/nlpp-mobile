using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LovePlus.Models
{
    // Unity skinning normalizes its NORMAL stream. The original SHBIN instead
    // applies the same palette rows to position and normal, with no intermediate
    // normalization. Keep a second, unmodified normal/weight stream for it.
    public sealed class LovePlusNativeVertexSkin : IDisposable
    {
        public const int PaletteCapacity = 64;
        private const int MaxCachedEntries = 64;
        private const long MaxCachedBytes = 32L * 1024L * 1024L;
        private static readonly int EnabledId = Shader.PropertyToID("_NativeVertexPath");
        private static readonly int RowsId = Shader.PropertyToID("_NativeVertexBoneRows");
        private static readonly Vector4[] ReservedRows = new Vector4[PaletteCapacity * 3];

        private sealed class CachedExpandedMesh
        {
            public Mesh SourceMesh;
            public Matrix4x4[] Bindposes;
            public int BindposesHash;
            public Mesh Expanded;
            public int[] Palette;
            public long EstimatedBytes;
            public long LastUsed;
            public int ActiveUsers;
            public bool Retired;
        }

        private static readonly List<CachedExpandedMesh> ExpandedEntries = new List<CachedExpandedMesh>();
        private static long cacheClock;

        public static int CachedEntryCount
        {
            get
            {
                PruneDeadEntries();
                return ExpandedEntries.Count;
            }
        }

        public static long CachedBytes
        {
            get
            {
                PruneDeadEntries();
                long total = 0;
                for (var i = 0; i < ExpandedEntries.Count; i++) total += ExpandedEntries[i].EstimatedBytes;
                return total;
            }
        }

        public static void ClearCache()
        {
            for (var i = ExpandedEntries.Count - 1; i >= 0; i--)
            {
                var entry = ExpandedEntries[i];
                entry.Retired = true;
                ExpandedEntries.RemoveAt(i);
                if (entry.ActiveUsers <= 0) DestroyMesh(entry.Expanded);
            }
        }

        private static void PruneDeadEntries()
        {
            for (var i = ExpandedEntries.Count - 1; i >= 0; i--)
            {
                var entry = ExpandedEntries[i];
                if (entry.ActiveUsers <= 0 && (entry.SourceMesh == null || entry.Expanded == null))
                {
                    entry.Retired = true;
                    ExpandedEntries.RemoveAt(i);
                    DestroyMesh(entry.Expanded);
                }
            }
        }

        private static void TrimCache()
        {
            PruneDeadEntries();
            long totalBytes = 0;
            for (var i = 0; i < ExpandedEntries.Count; i++) totalBytes += ExpandedEntries[i].EstimatedBytes;
            while (ExpandedEntries.Count > MaxCachedEntries || totalBytes > MaxCachedBytes)
            {
                var victimIndex = -1;
                var oldestUse = long.MaxValue;
                for (var i = 0; i < ExpandedEntries.Count; i++)
                {
                    var candidate = ExpandedEntries[i];
                    if (candidate.ActiveUsers <= 0 && candidate.LastUsed < oldestUse)
                    {
                        oldestUse = candidate.LastUsed;
                        victimIndex = i;
                    }
                }
                if (victimIndex < 0) break;
                var victim = ExpandedEntries[victimIndex];
                victim.Retired = true;
                ExpandedEntries.RemoveAt(victimIndex);
                totalBytes -= victim.EstimatedBytes;
                DestroyMesh(victim.Expanded);
            }
        }

        private static int HashBindposes(Matrix4x4[] values)
        {
            if (values == null) return 0;
            unchecked
            {
                var hash = values.Length * 397;
                for (var i = 0; i < values.Length; i++)
                {
                    var m = values[i];
                    hash = (hash * 31) ^ m.m00.GetHashCode();
                    hash = (hash * 31) ^ m.m03.GetHashCode();
                    hash = (hash * 31) ^ m.m11.GetHashCode();
                    hash = (hash * 31) ^ m.m13.GetHashCode();
                    hash = (hash * 31) ^ m.m22.GetHashCode();
                    hash = (hash * 31) ^ m.m23.GetHashCode();
                }
                return hash;
            }
        }

        private static bool BindposesEqual(Matrix4x4[] left, Matrix4x4[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        private static void DestroyMesh(Mesh mesh)
        {
            if (mesh == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
            else UnityEngine.Object.DestroyImmediate(mesh);
        }

        private readonly SkinnedMeshRenderer renderer;
        private readonly Mesh original;
        private readonly Mesh expanded;
        private readonly CachedExpandedMesh cachedEntry;
        private readonly int[] palette;
        private readonly Matrix4x4[] bindposes;
        private Vector4[] rows;
        private Vector4[] lastUploadedRows;
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private Transform[] bones;
        private readonly LovePlusNativePresentationSpace presentationSpace;
        private bool hasUploadedRows;
        private bool disposed;
        public int VertexCount => expanded.vertexCount;
        public int BoneCount => palette.Length;
        public bool IsBound => renderer != null && renderer.sharedMesh == expanded;

        public LovePlusNativeVertexSkin(SkinnedMeshRenderer renderer)
        {
            var timing = LovePlusModelLoadTiming.Start();
            this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            presentationSpace = renderer.GetComponentInParent<LovePlusNativePresentationSpace>(true);
            original = renderer.sharedMesh;
            if (original == null || !original.isReadable || original.blendShapeCount != 0)
                throw new InvalidOperationException("Original lighting requires a readable, non-morph character mesh");
            bindposes = original.bindposes;
            bones = renderer.bones;

            PruneDeadEntries();
            var skinMesh = renderer.GetComponent<LovePlusControllerSkinMesh>();
            var cacheSourceMesh = skinMesh != null && skinMesh.OwnsMesh(original) && skinMesh.SourceMesh != null
                ? skinMesh.SourceMesh
                : original;
            var bindposesHash = HashBindposes(bindposes);

            CachedExpandedMesh cached = null;
            CachedExpandedMesh anyTopologyTemplate = null;
            for (var i = 0; i < ExpandedEntries.Count; i++)
            {
                var candidate = ExpandedEntries[i];
                if (candidate.Retired || candidate.SourceMesh != cacheSourceMesh || candidate.Expanded == null)
                    continue;
                if (candidate.BindposesHash == bindposesHash &&
                    BindposesEqual(candidate.Bindposes, bindposes))
                {
                    cached = candidate;
                    break;
                }
                anyTopologyTemplate ??= candidate;
            }

            if (cached != null)
            {
                ValidatePaletteBounds(cached.Palette, bones, bindposes);
                cachedEntry = cached;
                cachedEntry.ActiveUsers++;
                cachedEntry.LastUsed = ++cacheClock;
                expanded = cachedEntry.Expanded;
                palette = cachedEntry.Palette;
                BindExpandedMesh();
                LovePlusModelLoadTiming.Mark(timing, "native-vertex/cache-hit");
                return;
            }

            // All unindexed geometry streams (positions, normals, weights, colors, UV0..UV6,
            // submesh indices, and palette remap) depend ONLY on cacheSourceMesh, never on bindposes.
            // On hairstyle/controller swaps where only bindposes change, clone the already-expanded
            // mesh natively without re-running CPU triangle unindexing or aliasing distinct bindposes.
            if (anyTopologyTemplate != null)
            {
                ValidatePaletteBounds(anyTopologyTemplate.Palette, bones, bindposes);
                expanded = UnityEngine.Object.Instantiate(anyTopologyTemplate.Expanded);
                expanded.name = original.name + " (native lighting)";
                expanded.bindposes = bindposes;
                palette = anyTopologyTemplate.Palette;
                cachedEntry = new CachedExpandedMesh
                {
                    SourceMesh = cacheSourceMesh,
                    Bindposes = bindposes,
                    BindposesHash = bindposesHash,
                    Expanded = expanded,
                    Palette = palette,
                    EstimatedBytes = anyTopologyTemplate.EstimatedBytes,
                    LastUsed = ++cacheClock,
                    ActiveUsers = 1
                };
                ExpandedEntries.Add(cachedEntry);
                TrimCache();
                BindExpandedMesh();
                LovePlusModelLoadTiming.Mark(timing, "native-vertex/topology-clone-hit");
                return;
            }

            var normals = original.normals;
            var weights = original.boneWeights;
            if (normals.Length != original.vertexCount || weights.Length != original.vertexCount)
                throw new InvalidOperationException("Original lighting requires complete normal and skin streams");
            var maxBoneSlot = Math.Max(bones.Length, bindposes.Length);
            var usedFlags = new bool[maxBoneSlot];
            var usedCount = 0;
            for (var v = 0; v < weights.Length; v++)
            {
                var weight = weights[v];
                if (weight.weight0 != 0f)
                {
                    if ((uint)weight.boneIndex0 >= (uint)maxBoneSlot)
                        throw new InvalidOperationException("Original lighting palette references an unbound bone");
                    if (!usedFlags[weight.boneIndex0]) { usedFlags[weight.boneIndex0] = true; usedCount++; }
                }
                if (weight.weight1 != 0f)
                {
                    if ((uint)weight.boneIndex1 >= (uint)maxBoneSlot)
                        throw new InvalidOperationException("Original lighting palette references an unbound bone");
                    if (!usedFlags[weight.boneIndex1]) { usedFlags[weight.boneIndex1] = true; usedCount++; }
                }
                if (weight.weight2 != 0f)
                {
                    if ((uint)weight.boneIndex2 >= (uint)maxBoneSlot)
                        throw new InvalidOperationException("Original lighting palette references an unbound bone");
                    if (!usedFlags[weight.boneIndex2]) { usedFlags[weight.boneIndex2] = true; usedCount++; }
                }
                if (weight.weight3 != 0f)
                {
                    if ((uint)weight.boneIndex3 >= (uint)maxBoneSlot)
                        throw new InvalidOperationException("Original lighting palette references an unbound bone");
                    if (!usedFlags[weight.boneIndex3]) { usedFlags[weight.boneIndex3] = true; usedCount++; }
                }
            }
            if (usedCount == 0 || usedCount > PaletteCapacity)
                throw new InvalidOperationException("Original lighting palette exceeds the supported draw capacity");
            palette = new int[usedCount];
            var remap = new int[maxBoneSlot];
            var cursor = 0;
            for (var b = 0; b < maxBoneSlot; b++)
            {
                if (!usedFlags[b]) continue;
                if (b >= bones.Length || b >= bindposes.Length || bones[b] == null)
                    throw new InvalidOperationException("Original lighting palette references an unbound bone");
                palette[cursor] = b;
                remap[b] = cursor;
                cursor++;
            }
            var corners = new List<int>();
            var submeshes = new List<int[]>();
            for (var submesh = 0; submesh < original.subMeshCount; submesh++)
            {
                if (original.GetTopology(submesh) != MeshTopology.Triangles)
                    throw new InvalidOperationException("Original quaternion interpolation requires triangles");
                var indices = original.GetIndices(submesh);
                if (indices.Length % 3 != 0) throw new InvalidOperationException("Incomplete original triangle");
                var target = new int[indices.Length];
                for (var i = 0; i < indices.Length; i++) target[i] = corners.Count + i;
                corners.AddRange(indices);
                submeshes.Add(target);
            }
            // glTFast flips only corners 1/2 for handedness. Corner 0 remains
            // the original IDX first vertex; it controls PICA's sign rule.
            var sourcePositions = original.vertices;
            var sourceColors = original.colors;
            var sourceUv = original.uv;
            if (sourceUv.Length != original.vertexCount)
                throw new InvalidOperationException("Original lighting requires complete texture coordinates");
            var positions = new Vector3[corners.Count];
            var copiedNormals = new Vector3[corners.Count];
            var copiedWeights = new BoneWeight[corners.Count];
            var colors = new Color[corners.Count];
            var uv = new Vector2[corners.Count];
            var rawNormals = new Vector3[corners.Count];
            var rawIndices = new Vector4[corners.Count];
            var rawWeights = new Vector4[corners.Count];
            var firstNormals = new Vector3[corners.Count];
            var firstIndices = new Vector4[corners.Count];
            var firstWeights = new Vector4[corners.Count];
            Vector4 Indices(BoneWeight w) => new Vector4(
                w.weight0 != 0 ? remap[w.boneIndex0] : 0, w.weight1 != 0 ? remap[w.boneIndex1] : 0,
                w.weight2 != 0 ? remap[w.boneIndex2] : 0, w.weight3 != 0 ? remap[w.boneIndex3] : 0);
            for (var i = 0; i < corners.Count; i++)
            {
                var index = corners[i];
                var first = corners[i - i % 3];
                positions[i] = sourcePositions[index];
                copiedNormals[i] = rawNormals[i] = normals[index];
                copiedWeights[i] = weights[index];
                colors[i] = sourceColors.Length == original.vertexCount ? sourceColors[index] : Color.white;
                uv[i] = sourceUv[index];
                rawIndices[i] = Indices(weights[index]);
                rawWeights[i] = Weights(weights[index]);
                firstNormals[i] = normals[first];
                firstIndices[i] = Indices(weights[first]);
                firstWeights[i] = Weights(weights[first]);
            }
            expanded = new Mesh { name = original.name + " (native lighting)",
                indexFormat = corners.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            expanded.vertices = positions;
            expanded.normals = copiedNormals;
            expanded.colors = colors;
            expanded.uv = uv;
            expanded.boneWeights = copiedWeights;
            expanded.bindposes = bindposes;
            expanded.SetUVs(1, rawNormals);
            expanded.SetUVs(2, rawIndices);
            expanded.SetUVs(3, rawWeights);
            expanded.SetUVs(4, firstNormals);
            expanded.SetUVs(5, firstIndices);
            expanded.SetUVs(6, firstWeights);
            expanded.subMeshCount = submeshes.Count;
            for (var i = 0; i < submeshes.Count; i++) expanded.SetIndices(submeshes[i], MeshTopology.Triangles, i, false);
            expanded.bounds = original.bounds;
            cachedEntry = new CachedExpandedMesh
            {
                SourceMesh = cacheSourceMesh,
                Bindposes = bindposes,
                BindposesHash = bindposesHash,
                Expanded = expanded,
                Palette = palette,
                EstimatedBytes = corners.Count * 352L,
                LastUsed = ++cacheClock,
                ActiveUsers = 1
            };
            ExpandedEntries.Add(cachedEntry);
            TrimCache();
            BindExpandedMesh();
            LovePlusModelLoadTiming.Mark(timing, "native-vertex/prepare");
        }

        private void BindExpandedMesh()
        {
            // Both normal streams use compact palette indices, including index
            // zero for unused influences. No shader reads beyond this prefix.
            rows = new Vector4[palette.Length * 3];
            lastUploadedRows = new Vector4[rows.Length];
            renderer.sharedMesh = expanded;
        }

        public void Rebind()
        {
            bones = renderer.bones;
            hasUploadedRows = false;
        }

        // Scoped to one owner's current publication. Attached renderers can
        // use a different presentation space, even within the same character.
        internal struct OwnerSpaceCache
        {
            private LovePlusNativePresentationSpace space;
            private Matrix4x4 world;
            private bool valid;

            public Matrix4x4 Resolve(LovePlusNativeBoneMatrices matrices, LovePlusNativePresentationSpace current)
            {
                if (!valid || !ReferenceEquals(space, current))
                {
                    var root = matrices.transform;
                    world = current == null ? root.localToWorldMatrix : current.LightingWorld(root);
                    space = current;
                    valid = true;
                }
                return world;
            }
        }

        public void Publish(LovePlusNativeBoneMatrices matrices = null)
        {
            var space = new OwnerSpaceCache();
            Publish(matrices, ref space, false);
        }

        internal void Publish(LovePlusNativeBoneMatrices matrices, ref OwnerSpaceCache space,
            bool usePublishedBones = true)
        {
            if (renderer == null) return;
            var hasOwner = matrices != null;
            var ownerWorld = hasOwner ? space.Resolve(matrices, presentationSpace) : Matrix4x4.identity;
            var changed = !hasUploadedRows;
            for (var i = 0; i < palette.Length; i++)
            {
                var index = palette[i];
                var bone = bones[index];
                Matrix4x4 world;
                if (!hasOwner)
                    world = presentationSpace == null ? bone.localToWorldMatrix : presentationSpace.LightingWorld(bone);
                else if (usePublishedBones)
                    world = matrices.PublishedSkinWorld(bone, ownerWorld, presentationSpace);
                else
                    world = matrices.SkinWorld(bone, ownerWorld, presentationSpace);
                var matrix = world * bindposes[index];
                var baseRow = i * 3;
                for (var r = 0; r < 3; r++)
                {
                    var row = matrix.GetRow(r);
                    rows[baseRow + r] = row;
                    if (!changed && row != lastUploadedRows[baseRow + r])
                        changed = true;
                }
            }
            if (!changed)
                return;
            renderer.GetPropertyBlock(properties);
            properties.SetFloat(EnabledId, 1);
            // Unity caps later writes at the first array length on this block.
            // Reserve all slots before sending the active prefix on a fresh binding.
            if (!hasUploadedRows && rows.Length < ReservedRows.Length)
                properties.SetVectorArray(RowsId, ReservedRows);
            properties.SetVectorArray(RowsId, rows);
            renderer.SetPropertyBlock(properties);
            // Compare against the last committed block, even after unchanged frames.
            (rows, lastUploadedRows) = (lastUploadedRows, rows);
            hasUploadedRows = true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (renderer != null)
            {
                if (renderer.sharedMesh == expanded) renderer.sharedMesh = original;
                renderer.GetPropertyBlock(properties);
                properties.SetFloat(EnabledId, 0);
                renderer.SetPropertyBlock(properties);
            }
            if (cachedEntry != null)
            {
                cachedEntry.ActiveUsers = Math.Max(0, cachedEntry.ActiveUsers - 1);
                if (cachedEntry.ActiveUsers == 0 && (cachedEntry.Retired || cachedEntry.SourceMesh == null))
                {
                    cachedEntry.Retired = true;
                    ExpandedEntries.Remove(cachedEntry);
                    DestroyMesh(cachedEntry.Expanded);
                }
                TrimCache();
            }
        }

        private static void ValidatePaletteBounds(int[] candidatePalette, Transform[] candidateBones, Matrix4x4[] candidateBindposes)
        {
            for (var i = 0; i < candidatePalette.Length; i++)
            {
                var boneIndex = candidatePalette[i];
                if (boneIndex >= candidateBones.Length || boneIndex >= candidateBindposes.Length || candidateBones[boneIndex] == null)
                    throw new InvalidOperationException("Original lighting palette references an unbound bone");
            }
        }

        private static Vector4 Weights(BoneWeight w) => new Vector4(w.weight0, w.weight1, w.weight2, w.weight3);
        private static float Weight(BoneWeight w, int i) => i == 0 ? w.weight0 : i == 1 ? w.weight1 : i == 2 ? w.weight2 : w.weight3;
        private static int Index(BoneWeight w, int i) => i == 0 ? w.boneIndex0 : i == 1 ? w.boneIndex1 : i == 2 ? w.boneIndex2 : w.boneIndex3;
    }
}
