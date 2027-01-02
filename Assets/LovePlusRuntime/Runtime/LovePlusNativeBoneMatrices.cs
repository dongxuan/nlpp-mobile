using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace LovePlus.Models
{
    // Native post-animation writes are affine matrices, not decomposed TRS.
    // Keep the animation hierarchy intact and give skinning an exact matrix
    // through two TRS factors (U * signed singular values * V-transpose).
    [DefaultExecutionOrder(12000)]
    public sealed class LovePlusNativeBoneMatrices : MonoBehaviour
    {
        private static readonly Matrix4x4 Coordinates = Matrix4x4.Scale(new Vector3(-100, 100, 100));
        private static readonly Matrix4x4 InverseCoordinates = Matrix4x4.Scale(new Vector3(-.01f, .01f, .01f));
        private readonly Dictionary<Transform, Matrix4x4> worlds = new Dictionary<Transform, Matrix4x4>();
        private readonly Dictionary<Transform, Matrix4x4> locals = new Dictionary<Transform, Matrix4x4>();
        private readonly Dictionary<Transform, Vector3> hairGrowthOffsets = new Dictionary<Transform, Vector3>();
        private readonly HashSet<Transform> nativeBones = new HashSet<Transform>();
        // A shared bone can appear in many renderer palettes. Keep the exact matrix
        // separate from the last matrix that passed Unity's approximate TRS update gate.
        private sealed class ProxyPose
        {
            public readonly Transform Proxy;
            public Matrix4x4 Current;
            public Matrix4x4? Applied;

            public ProxyPose(Transform proxy) => Proxy = proxy;
        }

        private readonly Dictionary<Transform, ProxyPose> proxies = new Dictionary<Transform, ProxyPose>();
        private readonly Dictionary<Transform, ProxyPose> skinPoses = new Dictionary<Transform, ProxyPose>();
        private readonly Dictionary<Transform, Transform> originals = new Dictionary<Transform, Transform>();
        private readonly HashSet<SkinnedMeshRenderer> attachedRenderers = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<SkinnedMeshRenderer> boundRenderers = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<SkinnedMeshRenderer> rendererSet = new HashSet<SkinnedMeshRenderer>();
        private readonly List<SkinnedMeshRenderer> rendererBuffer = new List<SkinnedMeshRenderer>();
        private readonly List<Transform> removedBones = new List<Transform>();
        private readonly Dictionary<SkinnedMeshRenderer, LovePlusNativeVertexSkin> vertexSkins =
            new Dictionary<SkinnedMeshRenderer, LovePlusNativeVertexSkin>();
        private readonly List<SkinnedMeshRenderer> removedSkins = new List<SkinnedMeshRenderer>();
        private Transform proxyRoot;
        private bool renderersDirty = true;

        public static LovePlusNativeBoneMatrices Bind(GameObject host) =>
            host.GetComponent<LovePlusNativeBoneMatrices>() ?? host.AddComponent<LovePlusNativeBoneMatrices>();

        public static Matrix4x4 Native(Matrix4x4 value) => Coordinates * value * InverseCoordinates;
        public static Matrix4x4 Unity(Matrix4x4 value) => InverseCoordinates * value * Coordinates;
        public Matrix4x4 SkinWorld(Transform bone) => SkinWorld(bone, transform.localToWorldMatrix, null);

        public Matrix4x4 SkinWorld(Transform bone, Matrix4x4 ownerWorld, LovePlusNativePresentationSpace presentationSpace)
        {
            if (originals.TryGetValue(bone, out var original))
                return ownerWorld * Unity(World(original));
            return presentationSpace == null ? bone.localToWorldMatrix : presentationSpace.LightingWorld(bone);
        }

        // Only valid during the vertex-skin loop after all proxies have been sampled.
        // Independent callers of SkinWorld can change the pose between publications.
        internal Matrix4x4 PublishedSkinWorld(Transform bone, Matrix4x4 ownerWorld,
            LovePlusNativePresentationSpace presentationSpace)
        {
            if (skinPoses.TryGetValue(bone, out var pose)) return ownerWorld * pose.Current;
            return presentationSpace == null ? bone.localToWorldMatrix : presentationSpace.LightingWorld(bone);
        }

        public void RegisterBones(IEnumerable<Transform> bones)
        {
            nativeBones.RemoveWhere(bone => bone == null);
            foreach (var bone in bones) nativeBones.Add(bone);
            worlds.Clear();
            renderersDirty = true;
        }

        public void RegisterRenderers(IEnumerable<SkinnedMeshRenderer> renderers)
        {
            foreach (var renderer in renderers)
                if (renderer != null)
                {
                    attachedRenderers.Add(renderer);
                    // The assembler may have replaced this renderer's palette.
                    boundRenderers.Remove(renderer);
                }
            renderersDirty = true;
        }

        private void OnTransformChildrenChanged() => renderersDirty = true;

        private HashSet<SkinnedMeshRenderer> SkinRenderers()
        {
            if (!renderersDirty)
            {
                var allAlive = true;
                foreach (var r in rendererSet)
                {
                    if (r == null) { allAlive = false; break; }
                }
                if (allAlive) return rendererSet;
            }
            attachedRenderers.RemoveWhere(renderer => renderer == null);
            boundRenderers.RemoveWhere(renderer => renderer == null);
            GetComponentsInChildren(true, rendererBuffer);
            rendererSet.Clear();
            foreach (var renderer in rendererBuffer) rendererSet.Add(renderer);
            foreach (var renderer in attachedRenderers) rendererSet.Add(renderer);
            renderersDirty = false;
            return rendererSet;
        }

        public Matrix4x4 Local(Transform bone)
        {
            if (locals.TryGetValue(bone, out var value)) return value;
            // 0x69ec94: rotation -> reference orientation (with 0x5ba92c hair-growth offset) ->
            // row scale -> translation. Unity's T*R*S cannot itself represent T*S*R.
            var local = Native(nativeBones.Contains(bone) ?
                Matrix4x4.Translate(bone.localPosition) * Matrix4x4.Scale(bone.localScale) * Matrix4x4.Rotate(bone.localRotation) :
                Matrix4x4.TRS(bone.localPosition, bone.localRotation, bone.localScale));
            return ApplyHairGrowth(bone, local);
        }

        // 0x5ba92c + 0x69eccc: apply precomputed R_ref^T * (translate - restPos) * t on the right
        // so animated local [S_anim * R_anim * R_ref | T_anim] receives T_anim + S_anim * R_anim * delta.
        public Matrix4x4 ApplyHairGrowth(Transform bone, Matrix4x4 nativeLocal)
        {
            if (bone != null && hairGrowthOffsets.TryGetValue(bone, out var growthDelta))
                return nativeLocal * Matrix4x4.Translate(growthDelta);
            return nativeLocal;
        }

        public void SetHairGrowth(IReadOnlyDictionary<Transform, Vector3> nativeRightOffsets)
        {
            hairGrowthOffsets.Clear();
            if (nativeRightOffsets != null)
                foreach (var pair in nativeRightOffsets)
                    if (pair.Key != null && pair.Value.sqrMagnitude > 1e-10f)
                        hairGrowthOffsets[pair.Key] = pair.Value;
            worlds.Clear();
        }

        public void ClearHairGrowth()
        {
            if (hairGrowthOffsets.Count == 0) return;
            hairGrowthOffsets.Clear();
            worlds.Clear();
        }
        public Matrix4x4 World(Transform bone)
        {
            if (bone == null || bone == transform) return Matrix4x4.identity;
            if (worlds.TryGetValue(bone, out var result)) return result;
            result = World(bone.parent) * Local(bone);
            worlds.Add(bone, result);
            return result;
        }

        // Called before animation, so prior-frame procedural output never
        // becomes an input pose. The original Transform values are untouched.
        public void ResetPose() { worlds.Clear(); locals.Clear(); }

        public void SetLocal(Transform bone, Matrix4x4 value)
        {
            locals[bone] = value;
            SetWorld(bone, World(bone.parent) * value, true);
        }

        public void SetWorld(Transform bone, Matrix4x4 value, bool rebuildChildren)
        {
            // 0x69d330 changes only a node, whereas 0x201d9c explicitly
            // rebuilds descendants and following siblings from their locals.
            var count = bone.childCount;
            if (!rebuildChildren)
                for (var index = 0; index < count; index++) Freeze(bone.GetChild(index));
            worlds[bone] = value;
            if (rebuildChildren)
                RebuildChildren(bone, value, 0, count, transform);
        }

        private void Freeze(Transform bone)
        {
            World(bone); // Cache every descendant before changing its ancestor.
            var count = bone.childCount;
            for (var index = 0; index < count; index++) Freeze(bone.GetChild(index));
        }

        private void RebuildChildren(Transform parent, Matrix4x4 parentWorld, int first, int count, Transform root)
        {
            if (parent == root) parentWorld = Matrix4x4.identity;
            for (var index = first; index < count; index++)
            {
                var bone = parent.GetChild(index);
                var world = parentWorld * Local(bone);
                worlds[bone] = world;
                var children = bone.childCount;
                if (children > 0) RebuildChildren(bone, world, 0, children, root);
            }
        }

        public void SetPhysicsParent(Transform child, Matrix4x4 value)
        {
            var parent = child.parent;
            // Only earlier siblings retain the old world pose. The selected branch
            // and all following siblings are immediately rebuilt from their locals.
            var first = child.GetSiblingIndex();
            for (var index = 0; index < first; index++) Freeze(parent.GetChild(index));
            worlds[parent] = value;
            RebuildChildren(parent, value, first, parent.childCount, transform);
        }

        public static Matrix4x4 SolveParentWorld(Matrix4x4 grandparentWorld,
            Matrix4x4 animatedParentLocal, Vector3 childLocalTranslation, Vector3 solverDirection)
        {
            return SolveParentWorld(grandparentWorld, animatedParentLocal,
                grandparentWorld * animatedParentLocal, childLocalTranslation, solverDirection);
        }

        public static Matrix4x4 SolveParentWorld(Matrix4x4 grandparentWorld,
            Matrix4x4 animatedParentLocal, Matrix4x4 currentParentWorld,
            Vector3 childLocalTranslation, Vector3 solverDirection)
        {
            var frame = currentParentWorld.inverse;
            for (var col = 0; col < 3; col++)
            {
                var length = ((Vector3)frame.GetColumn(col)).magnitude;
                for (var row = 0; row < 3; row++) frame[row, col] /= length;
            }
            var from = Snap(childLocalTranslation);
            var to = Snap(frame.MultiplyVector(solverDirection));
            var delta = from == Vector3.zero || to == Vector3.zero ? Quaternion.identity :
                LovePlusNativePhysicsController.FromTo(from, to);
            return grandparentWorld * animatedParentLocal * Matrix4x4.Rotate(delta);
        }

        private static Vector3 Snap(Vector3 value) => new Vector3(
            Mathf.Abs(value.x) < .01f ? 0 : value.x,
            Mathf.Abs(value.y) < .01f ? 0 : value.y,
            Mathf.Abs(value.z) < .01f ? 0 : value.z);

        public void Publish()
        {
            removedSkins.Clear();
            foreach (var pair in vertexSkins)
                if (!pair.Value.IsBound) removedSkins.Add(pair.Key);
            foreach (var renderer in removedSkins)
            {
                vertexSkins[renderer].Dispose();
                vertexSkins.Remove(renderer);
                boundRenderers.Remove(renderer);
                renderersDirty = true;
            }
            removedBones.Clear();
            foreach (var bone in proxies.Keys)
                if (bone == null) removedBones.Add(bone);
            foreach (var original in removedBones)
            {
                var proxy = proxies[original].Proxy;
                originals.Remove(proxy);
                skinPoses.Remove(proxy);
                proxies.Remove(original);
                if (proxy != null)
                {
                    if (Application.isPlaying) Destroy(proxy.parent.gameObject);
                    else DestroyImmediate(proxy.parent.gameObject);
                }
            }
            // Component ownership need not match the skeleton hierarchy. Every
            // skinned attachment uses the same final native palette, including
            // separate clothing/hair roots attached by the fashion assembler.
            var activeRenderers = SkinRenderers();
            if (boundRenderers.Count < activeRenderers.Count)
            {
                foreach (var renderer in activeRenderers)
                    BindRenderer(renderer);
            }
            foreach (var pair in proxies)
            {
                if (pair.Key == null) continue;
                var unityWorld = Unity(World(pair.Key));
                var pose = pair.Value;
                pose.Current = unityWorld;
                if (pose.Applied.HasValue && pose.Applied.Value == unityWorld) continue;
                Factor(unityWorld, out var position, out var left, out var scale, out var right);
                var first = pose.Proxy.parent;
                first.SetLocalPositionAndRotation(position, left);
                first.localScale = scale;
                pose.Proxy.localRotation = right;
                pose.Applied = unityWorld;
            }
            var space = new LovePlusNativeVertexSkin.OwnerSpaceCache();
            foreach (var skin in vertexSkins.Values) skin.Publish(this, ref space);
        }

        // The hidden appearance transaction prepares immutable vertex streams
        // before exposing renderers. No animation/physics clock is advanced.
        public async Task PrepareRenderersAsync(CancellationToken cancellationToken)
        {
            var renderers = new SkinnedMeshRenderer[SkinRenderers().Count];
            rendererSet.CopyTo(renderers);
            var budgetMs = 500d / (Application.targetFrameRate > 0 ? Application.targetFrameRate : 30);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var renderer in renderers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BindRenderer(renderer);
                if (clock.Elapsed.TotalMilliseconds >= budgetMs)
                {
                    await Task.Yield();
                    clock.Restart();
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            Publish();
            var warmed = await LovePlusNativeShaderPreparation.PrepareAsync(renderers, cancellationToken);
            // The last synchronous driver warmup has already spent this
            // frame's preparation budget. Its caller next binds physics and
            // publishes the appearance; do not stack that work onto the same
            // frame. No animation/physics clock or visibility changes here.
            cancellationToken.ThrowIfCancellationRequested();
            if (warmed) await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
        }

        private void BindRenderer(SkinnedMeshRenderer renderer)
        {
            if (renderer == null || boundRenderers.Contains(renderer)) return;
            if (proxyRoot == null)
            {
                proxyRoot = new GameObject("Native affine skin matrices").transform;
                proxyRoot.SetParent(transform, false);
            }
            var bones = renderer.bones;
            // glTFast can create the component before assigning its skin.
            // Only cache completed palettes, never the empty import stage.
            if (bones.Length == 0) return;
            var changed = false;
            for (var index = 0; index < bones.Length; index++)
            {
                var bone = bones[index];
                if (bone == null || originals.ContainsKey(bone) || !bone.IsChildOf(transform)) continue;
                if (!proxies.TryGetValue(bone, out var pose))
                {
                    var first = new GameObject("Affine left").transform;
                    first.SetParent(proxyRoot, false);
                    var proxy = new GameObject("Affine right").transform;
                    proxy.SetParent(first, false);
                    pose = new ProxyPose(proxy);
                    proxies.Add(bone, pose);
                    skinPoses.Add(proxy, pose);
                    originals.Add(proxy, bone);
                }
                bones[index] = pose.Proxy;
                changed = true;
            }
            if (changed) renderer.bones = bones;
            if (vertexSkins.TryGetValue(renderer, out var skin)) skin.Rebind();
            else if (UsesNativeVertexShader(renderer))
                vertexSkins.Add(renderer, new LovePlusNativeVertexSkin(renderer));
            boundRenderers.Add(renderer);
        }

        private static bool UsesNativeVertexShader(SkinnedMeshRenderer renderer)
        {
            foreach (var material in renderer.sharedMaterials)
                if (material != null && material.shader != null &&
                    material.shader.name.StartsWith("LovePlus/Character Unlit", StringComparison.Ordinal)) return true;
            return false;
        }

        private void LateUpdate() => Publish();

        // Jacobi diagonalization of A-transpose*A. V stays a proper rotation;
        // the sign of det(A) is carried by the last singular value, not lost
        // through Quaternion extraction. Zero singular axes use an orthogonal
        // completion so zero-scale animation remains representable.
        public static void Factor(Matrix4x4 matrix, out Vector3 position,
            out Quaternion left, out Vector3 scale, out Quaternion right)
        {
            position = matrix.GetColumn(3);
            var column0 = (Vector3)matrix.GetColumn(0);
            var column1 = (Vector3)matrix.GetColumn(1);
            var column2 = (Vector3)matrix.GetColumn(2);
            var length0 = column0.magnitude;
            var length1 = column1.magnitude;
            var length2 = column2.magnitude;
            // Most animation frames are ordinary TRS. Avoid an eigensolve
            // and allocations unless the full matrix actually contains shear.
            if (length0 > 1e-12f && length1 > 1e-12f && length2 > 1e-12f &&
                Mathf.Abs(Vector3.Dot(column0, column1)) < 1e-6f * length0 * length1 &&
                Mathf.Abs(Vector3.Dot(column0, column2)) < 1e-6f * length0 * length2 &&
                Mathf.Abs(Vector3.Dot(column1, column2)) < 1e-6f * length1 * length2)
            {
                left = Quaternion.LookRotation(column2 / length2, column1 / length1);
                scale = new Vector3(Vector3.Dot(Vector3.Cross(column1, column2), column0) < 0 ? -length0 : length0,
                    length1, length2);
                right = Quaternion.identity;
                return;
            }
            var a = new DoubleMatrix3();
            var v = new DoubleMatrix3();
            for (var i = 0; i < 3; i++)
            {
                v[i, i] = 1;
                for (var j = 0; j < 3; j++)
                    for (var k = 0; k < 3; k++) a[i, j] += (double)matrix[k, i] * matrix[k, j];
            }
            for (var sweep = 0; sweep < 16; sweep++)
            {
                var changed = false;
                for (var p = 0; p < 2; p++)
                    for (var q = p + 1; q < 3; q++)
                    {
                        if (Math.Abs(a[p, q]) <= 1e-14 * (Math.Abs(a[p, p]) + Math.Abs(a[q, q]))) continue;
                        changed = true;
                        var angle = .5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]);
                        var c = Math.Cos(angle);
                        var s = Math.Sin(angle);
                        for (var k = 0; k < 3; k++)
                        {
                            var x = a[k, p]; var y = a[k, q];
                            a[k, p] = c * x - s * y; a[k, q] = s * x + c * y;
                            x = v[k, p]; y = v[k, q];
                            v[k, p] = c * x - s * y; v[k, q] = s * x + c * y;
                        }
                        for (var k = 0; k < 3; k++)
                        {
                            var x = a[p, k]; var y = a[q, k];
                            a[p, k] = c * x - s * y; a[q, k] = s * x + c * y;
                        }
                    }
                // With no rotations the next sweep would see exactly the same entries.
                if (!changed) break;
            }
            // Sort largest first using proper (signed) axis swaps.
            for (var p = 0; p < 2; p++)
                for (var q = p + 1; q < 3; q++)
                    if (a[q, q] > a[p, p])
                    {
                        var d = a[p, p]; a[p, p] = a[q, q]; a[q, q] = d;
                        for (var k = 0; k < 3; k++)
                        { var x = v[k, p]; v[k, p] = v[k, q]; v[k, q] = -x; }
                    }
            var rotation = Matrix4x4.identity;
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++) rotation[i, j] = (float)v[i, j];
            var xAxis = matrix.MultiplyVector(rotation.GetColumn(0));
            var yAxis = matrix.MultiplyVector(rotation.GetColumn(1));
            var zAxis = matrix.MultiplyVector(rotation.GetColumn(2));
            var sx = xAxis.magnitude;
            var sy = yAxis.magnitude;
            xAxis = sx > 1e-12f ? xAxis / sx : Vector3.right;
            if (sy > 1e-12f) yAxis /= sy;
            else yAxis = Vector3.Cross(Mathf.Abs(xAxis.z) < .9f ? Vector3.forward : Vector3.up, xAxis).normalized;
            var third = Vector3.Cross(xAxis, yAxis).normalized;
            yAxis = Vector3.Cross(third, xAxis);
            scale = new Vector3(sx, sy, Vector3.Dot(third, zAxis));
            left = Quaternion.LookRotation(third, yAxis);
            right = rotation.transpose.rotation;
        }

        // Value-type scratch space keeps the double-precision eigensolve's
        // arithmetic intact without allocating two arrays per sheared bone.
        private struct DoubleMatrix3
        {
            private double m0, m1, m2, m3, m4, m5, m6, m7, m8;
            public double this[int row, int column]
            {
                get
                {
                    switch (row * 3 + column)
                    {
                        case 0: return m0;
                        case 1: return m1;
                        case 2: return m2;
                        case 3: return m3;
                        case 4: return m4;
                        case 5: return m5;
                        case 6: return m6;
                        case 7: return m7;
                        case 8: return m8;
                        default: throw new IndexOutOfRangeException();
                    }
                }
                set
                {
                    switch (row * 3 + column)
                    {
                        case 0: m0 = value; break;
                        case 1: m1 = value; break;
                        case 2: m2 = value; break;
                        case 3: m3 = value; break;
                        case 4: m4 = value; break;
                        case 5: m5 = value; break;
                        case 6: m6 = value; break;
                        case 7: m7 = value; break;
                        case 8: m8 = value; break;
                        default: throw new IndexOutOfRangeException();
                    }
                }
            }
        }

        public void ReleaseSkinning()
        {
            foreach (var skin in vertexSkins.Values) skin.Dispose();
            vertexSkins.Clear();
            foreach (var renderer in SkinRenderers())
            {
                var bones = renderer.bones;
                for (var i = 0; i < bones.Length; i++)
                    if (bones[i] != null && originals.TryGetValue(bones[i], out var original)) bones[i] = original;
                renderer.bones = bones;
            }
            ResetPose();
            foreach (var pose in proxies.Values) pose.Applied = null;
            boundRenderers.Clear();
            renderersDirty = true;
        }

        private void OnDestroy() => ReleaseSkinning();
    }
}
