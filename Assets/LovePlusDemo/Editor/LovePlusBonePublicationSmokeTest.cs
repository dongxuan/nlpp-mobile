using System;
using LovePlus.Models;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    // No model files required. Exercise the same matrix and proxy paths as live playback.
    public static class LovePlusBonePublicationSmokeTest
    {
        public static void RunFromCommandLine()
        {
            var host = new GameObject("Bone publication");
            try
            {
                var owner = LovePlusNativeBoneMatrices.Bind(host);
                VerifyBranches(owner);
                VerifyProxy(owner);
                VerifyFactors();
                Debug.Log("LOVEPLUS_BONE_PUBLICATION_OK");
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }

        private static Transform Child(Transform parent, float x)
        {
            var node = new GameObject("Bone").transform;
            node.SetParent(parent, false);
            node.localPosition = new Vector3(x, .03f, -.2f);
            node.localRotation = Quaternion.Euler(2, 17, -11);
            return node;
        }

        private static void Exact(Matrix4x4 expected, Matrix4x4 actual)
        {
            if (!expected.Equals(actual))
                throw new InvalidOperationException($"Bone world differs: {expected} versus {actual}");
        }

        private static void VerifyBranches(LovePlusNativeBoneMatrices owner)
        {
            var parent = Child(owner.transform, 1);
            var earlier = Child(parent, 2);
            var leaf = Child(earlier, 3);
            var selected = Child(parent, 4);
            var eye = Child(selected, 5);
            var later = Child(parent, 6);
            var oldLeaf = owner.Local(parent) * owner.Local(earlier) * owner.Local(leaf);
            var updated = Matrix4x4.Translate(Vector3.one * 9);
            // No world lookup before the write. The earlier branch must be frozen lazily.
            owner.SetPhysicsParent(selected, updated);
            Exact(oldLeaf, owner.World(leaf));
            Exact(updated * owner.Local(selected), owner.World(selected));
            Exact(updated * owner.Local(later), owner.World(later));
            var eyeWorld = owner.World(selected) * owner.Local(eye);
            owner.SetWorld(selected, Matrix4x4.identity, false);
            Exact(eyeWorld, owner.World(eye));

            // A newly attached sibling and a change of order take effect immediately.
            var added = Child(parent, 7);
            earlier.SetAsLastSibling();
            owner.SetPhysicsParent(selected, Matrix4x4.identity);
            Exact(owner.Local(added), owner.World(added));
            Exact(owner.Local(earlier) * owner.Local(leaf), owner.World(leaf));
            owner.SetWorld(owner.transform, updated, true);
            Exact(owner.Local(parent), owner.World(parent));
            owner.ResetPose();
            added.localPosition = Vector3.up;
            Exact(owner.Local(parent) * owner.Local(added), owner.World(added));
        }

        private static void VerifyProxy(LovePlusNativeBoneMatrices owner)
        {
            var bone = Child(owner.transform, 8);
            var renderer = owner.gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.bones = new[] { bone };
            var world = Matrix4x4.identity;
            world.m01 = .25f;
            owner.SetWorld(bone, world, false);
            owner.Publish();
            var proxy = renderer.bones[0];
            if (proxy == bone) throw new InvalidOperationException("Missing affine proxy.");
            Near(LovePlusNativeBoneMatrices.Unity(world), proxy.localToWorldMatrix);
            // A smaller delta than the proxy update threshold still belongs to the skin.
            world.m03 = .0001f;
            owner.SetWorld(bone, world, false);
            var current = LovePlusNativeBoneMatrices.Unity(world);
            Exact(current, owner.SkinWorld(proxy));
            owner.Publish();
            Exact(current, owner.SkinWorld(proxy));
            owner.ReleaseSkinning();
            if (renderer.bones[0] != bone) throw new InvalidOperationException("Original bone not restored.");
            // ReleaseSkinning resets the procedural pose. The new binding starts from the bone.
            owner.Publish();
            Near(bone.localToWorldMatrix, renderer.bones[0].localToWorldMatrix);
            owner.SetWorld(bone, world, false);
            owner.Publish();
            Near(current, renderer.bones[0].localToWorldMatrix);
        }

        private static void VerifyFactors()
        {
            var random = new System.Random(419);
            for (var sample = 0; sample < 256; sample++)
            {
                var input = Matrix4x4.identity;
                for (var r = 0; r < 3; r++)
                    for (var c = 0; c < 4; c++) input[r, c] = (float)(random.NextDouble() * 4 - 2);
                if (sample == 0) input = Matrix4x4.Scale(new Vector3(0, 2, 0));
                if (sample == 1) input = Matrix4x4.Scale(new Vector3(-2, .5f, 1));
                LovePlusNativeBoneMatrices.Factor(input, out var p, out var l, out var s, out var rgt);
                Near(input, Matrix4x4.TRS(p, l, s) * Matrix4x4.Rotate(rgt));
            }
        }

        private static void Near(Matrix4x4 expected, Matrix4x4 actual)
        {
            for (var i = 0; i < 16; i++)
                if (!float.IsFinite(actual[i]) || Mathf.Abs(actual[i] - expected[i]) > .00003f)
                    throw new InvalidOperationException($"Affine proxy differs: {expected} versus {actual}");
        }
    }
}
