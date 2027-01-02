using System;
using LovePlus.Models;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LovePlus.Runtime.Editor
{
    public static class LovePlusNativeVertexSkinCacheSmokeTest
    {
        public static void RunFromCommandLine()
        {
            LovePlusNativeVertexSkin.ClearCache();
            var root = new GameObject("NativeVertexSkinCacheSmoke");
            var boneObj = new GameObject("Bone0");
            boneObj.transform.SetParent(root.transform, false);
            var sourceMesh = CreateReadableSkinnedTriangle("source_part");
            try
            {
                var bindposes = new[] { Matrix4x4.Translate(new Vector3(0.1f, 0.2f, 0.3f)) };
                Mesh firstExpanded = null;

                // Simulate repeated character/outfit loads where LovePlusControllerSkinMesh
                // instantiates a fresh ownedMesh clone per renderer.
                for (var round = 0; round < 5; round++)
                {
                    var holder = new GameObject("Holder_" + round);
                    holder.transform.SetParent(root.transform, false);
                    var smr = holder.AddComponent<SkinnedMeshRenderer>();
                    smr.bones = new[] { boneObj.transform };
                    smr.rootBone = boneObj.transform;
                    smr.sharedMesh = sourceMesh;
                    LovePlusControllerSkinMesh.Bind(smr, bindposes);

                    using (var skin = new LovePlusNativeVertexSkin(smr))
                    {
                        if (firstExpanded == null) firstExpanded = smr.sharedMesh;
                        else if (!ReferenceEquals(smr.sharedMesh, firstExpanded))
                            throw new InvalidOperationException("Controller-cloned skin missed LovePlusNativeVertexSkin cache.");
                        if (LovePlusNativeVertexSkin.CachedEntryCount != 1)
                            throw new InvalidOperationException("Expected exactly 1 cached expanded mesh, found " + LovePlusNativeVertexSkin.CachedEntryCount);
                    }
                    Object.DestroyImmediate(holder);
                }

                // Different bindposes on the same source mesh must not alias stale matrices.
                var altBindposes = new[] { Matrix4x4.Translate(new Vector3(0.5f, 0.0f, 0.0f)) };
                var altHolder = new GameObject("Holder_Alt");
                altHolder.transform.SetParent(root.transform, false);
                var altSmr = altHolder.AddComponent<SkinnedMeshRenderer>();
                altSmr.bones = new[] { boneObj.transform };
                altSmr.rootBone = boneObj.transform;
                altSmr.sharedMesh = sourceMesh;
                LovePlusControllerSkinMesh.Bind(altSmr, altBindposes);
                using (var altSkin = new LovePlusNativeVertexSkin(altSmr))
                {
                    if (ReferenceEquals(altSmr.sharedMesh, firstExpanded))
                        throw new InvalidOperationException("Distinct bindposes aliased the same expanded mesh.");
                    if (LovePlusNativeVertexSkin.CachedEntryCount != 2)
                        throw new InvalidOperationException("Expected 2 cached expanded meshes for distinct bindposes.");
                }
                Object.DestroyImmediate(altHolder);

                // Destroying sourceMesh must allow dead entries to be pruned and destroyed.
                Object.DestroyImmediate(sourceMesh);
                sourceMesh = null;
                if (LovePlusNativeVertexSkin.CachedEntryCount != 0)
                    throw new InvalidOperationException("Dead sourceMesh entries were not pruned: " + LovePlusNativeVertexSkin.CachedEntryCount);
                if (firstExpanded != null)
                    throw new InvalidOperationException("Pruned expanded mesh was not destroyed.");

                // Exceeding cache capacity (64) must evict and destroy oldest unused entries.
                var extraSources = new Mesh[70];
                try
                {
                    for (var i = 0; i < extraSources.Length; i++)
                    {
                        extraSources[i] = CreateReadableSkinnedTriangle("extra_" + i);
                        var h = new GameObject("Extra_" + i);
                        h.transform.SetParent(root.transform, false);
                        var r = h.AddComponent<SkinnedMeshRenderer>();
                        r.bones = new[] { boneObj.transform };
                        r.rootBone = boneObj.transform;
                        r.sharedMesh = extraSources[i];
                        using (new LovePlusNativeVertexSkin(r)) { }
                        Object.DestroyImmediate(h);
                    }
                    if (LovePlusNativeVertexSkin.CachedEntryCount > 64)
                        throw new InvalidOperationException("Cache exceeded max capacity 64: " + LovePlusNativeVertexSkin.CachedEntryCount);
                }
                finally
                {
                    foreach (var m in extraSources)
                        if (m != null) Object.DestroyImmediate(m);
                }

                LovePlusNativeVertexSkin.ClearCache();
                if (LovePlusNativeVertexSkin.CachedEntryCount != 0 || LovePlusNativeVertexSkin.CachedBytes != 0)
                    throw new InvalidOperationException("ClearCache left entries behind.");

                VerifyPaletteTransfers(root.transform);
                VerifySharedWorld();
                Debug.Log("LOVEPLUS_NATIVE_VERTEX_SKIN_CACHE_OK");
            }
            finally
            {
                LovePlusNativeVertexSkin.ClearCache();
                if (sourceMesh != null) Object.DestroyImmediate(sourceMesh);
                Object.DestroyImmediate(root);
            }
        }

        private static void VerifyPaletteTransfers(Transform root)
        {
            var renderer = root.gameObject.AddComponent<SkinnedMeshRenderer>();
            var bones = new Transform[3];
            for (var i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject("Transfer bone " + i).transform;
                bones[i].SetParent(root, false);
                bones[i].localPosition = Vector3.right * (i + 1);
            }
            var small = CreateReadableSkinnedTriangle("Single bone");
            var large = CreateReadableSkinnedTriangle("Three bones");
            large.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity };
            var weights = large.boneWeights;
            weights[1].boneIndex0 = 1;
            weights[2].boneIndex0 = 2;
            large.boneWeights = weights;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_UnrelatedSkinFloat", 2);
            block.SetVector("_UnrelatedSkinProperty", Vector4.one);
            renderer.SetPropertyBlock(block);
            try
            {
                // Reuse the actual renderer property block across appearance changes.
                foreach (var mesh in new[] { small, large, small, large })
                {
                    renderer.bones = mesh == small ? new[] { bones[0] } : bones;
                    renderer.sharedMesh = mesh;
                    using (var skin = new LovePlusNativeVertexSkin(renderer))
                    {
                        void Check()
                        {
                            skin.Publish();
                            renderer.GetPropertyBlock(block);
                            var rows = block.GetVectorArray("_NativeVertexBoneRows");
                            if (rows == null || rows.Length < skin.BoneCount * 3 ||
                                rows.Length > LovePlusNativeVertexSkin.PaletteCapacity * 3 ||
                                block.GetFloat("_NativeVertexPath") != 1 || block.GetFloat("_UnrelatedSkinFloat") != 2 ||
                                !block.GetVector("_UnrelatedSkinProperty").Equals(Vector4.one))
                                throw new InvalidOperationException($"Skin property block mismatch: {skin.BoneCount} bones, {rows?.Length} rows.");
                            var current = renderer.bones;
                            for (var i = 0; i < current.Length; i++)
                            for (var row = 0; row < 3; row++)
                                if (!rows[i * 3 + row].Equals(current[i].localToWorldMatrix.GetRow(row)))
                                    throw new InvalidOperationException("Stale bone row after skin upload.");
                        }
                        Check();
                        Check();
                        bones[0].localPosition += Vector3.up;
                        Check();
                        if (mesh == large)
                        {
                            renderer.bones = new[] { bones[2], bones[0], bones[1] };
                            skin.Rebind();
                            Check();
                        }
                    }
                    renderer.GetPropertyBlock(block);
                    if (block.GetFloat("_NativeVertexPath") != 0 || block.GetFloat("_UnrelatedSkinFloat") != 2 ||
                        !block.GetVector("_UnrelatedSkinProperty").Equals(Vector4.one))
                        throw new InvalidOperationException("Skin disposal overwrote unrelated renderer properties.");
                    renderer.sharedMesh = null;
                }
                Debug.Log("LOVEPLUS_NATIVE_VERTEX_TRANSFERS_OK");
            }
            finally
            {
                Object.DestroyImmediate(renderer);
                Object.DestroyImmediate(small);
                Object.DestroyImmediate(large);
            }
        }

        // A transform delta smaller than Unity's proxy threshold can still
        // change a palette row visibly after multiplication by the bind pose.
        private static void VerifySharedWorld()
        {
            var shader = Shader.Find("LovePlus/Character Unlit Cutout");
            if (shader == null) throw new InvalidOperationException("Import the bootstrap character shaders before testing skin publication.");
            var root = new GameObject("Shared pose");
            var mesh = CreateReadableSkinnedTriangle("Shared skin");
            var material = new Material(shader);
            var bind = Matrix4x4.Scale(new Vector3(16, 1, 1));
            mesh.bindposes = new[] { bind };
            try
            {
                var owner = LovePlusNativeBoneMatrices.Bind(root);
                root.AddComponent<LovePlusNativePresentationSpace>();
                root.transform.localScale = Vector3.one * 2;
                var bone = new GameObject("Shared bone").transform;
                bone.SetParent(root.transform, false);
                // Two renderers share the owner's presentation space. An attachment
                // with its own adapter must not inherit the other views' scale removal.
                var views = new SkinnedMeshRenderer[3];
                for (var i = 0; i < views.Length; i++)
                {
                    var view = views[i] = new GameObject("View").AddComponent<SkinnedMeshRenderer>();
                    view.transform.SetParent(root.transform, false);
                    if (i == 2) view.gameObject.AddComponent<LovePlusNativePresentationSpace>();
                    view.bones = new[] { bone };
                    view.sharedMaterial = material;
                    view.sharedMesh = mesh;
                }
                owner.Publish();
                var world = Matrix4x4.identity;
                world.m00 += .000003f;
                owner.SetWorld(bone, world, false);
                var block = new MaterialPropertyBlock();
                foreach (var position in new[] { Vector3.zero, Vector3.right })
                {
                    root.transform.position = position;
                    owner.Publish();
                    foreach (var view in views)
                    {
                        var space = view.GetComponentInParent<LovePlusNativePresentationSpace>(true);
                        var expected = owner.SkinWorld(view.bones[0], space.LightingWorld(root.transform), space) * bind;
                        view.GetPropertyBlock(block);
                        var rows = block.GetVectorArray("_NativeVertexBoneRows");
                        if (rows == null || rows.Length < 3 || !rows[0].Equals(expected.GetRow(0)))
                            throw new InvalidOperationException("Shared skin used a stale proxy pose or incorrect presentation space.");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(mesh);
            }
        }

        private static Mesh CreateReadableSkinnedTriangle(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
