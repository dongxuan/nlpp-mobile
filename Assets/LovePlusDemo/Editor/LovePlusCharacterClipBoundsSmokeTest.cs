using System;
using LovePlus.Models;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusCharacterClipBoundsSmokeTest
    {
        private static readonly Vector4 Plane = new Vector4(0, 0, 100, 100);
        private static readonly Vector4 Band = new Vector4(95, 105, 1, 0);

        public static void RunFromCommandLine()
        {
            var guard = new LovePlusCharacterClipBounds();
            var host = new GameObject("Clip bounds skeleton");
            var attachment = new GameObject("Detached clothing");
            var rigid = new GameObject("Rigid prop", typeof(MeshFilter), typeof(MeshRenderer));
            var mesh = Triangle();
            var material = new Material(Shader.Find("LovePlus/Character Unlit Cutout"));
            try
            {
                var prop = rigid.GetComponent<MeshRenderer>();
                var filter = rigid.GetComponent<MeshFilter>();
                Need(guard.Contains(null, Vector4.zero, Vector4.zero), "Disabled clip still needs bounds.");
                Need(!guard.Contains(prop, Band, Plane), "Missing mesh accepted.");
                filter.sharedMesh = mesh;
                Need(guard.Contains(prop, Band, Plane), "Interior rigid triangle clipped.");
                Need(!guard.Contains(prop, new Vector4(99, 110, 1, 0), Plane), "Near padding lost.");
                Need(!guard.Contains(prop, new Vector4(90, 101, 1, 0), Plane), "Far padding lost.");
                Need(!guard.Contains(prop, Band, new Vector4(0, 0, 100, float.NaN)), "Invalid plane accepted.");
                Need(!guard.Contains(prop, new Vector4(0, float.PositiveInfinity, 1, 0), Plane),
                    "Infinite range accepted.");
                var oblique = new Vector4(60, 0, 80, 100);
                Need(guard.Contains(prop, Band, oblique), "Oblique plane rejected an interior prop.");
                rigid.transform.localScale = new Vector3(-4, 1, 1);
                Need(!guard.Contains(prop, Band, oblique), "Reflected scaled extent ignored.");

                var first = Child(host, "Root");
                var second = Child(host, "Secondary");
                second.localPosition = .3f * Vector3.forward;
                var skin = attachment.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh;
                skin.sharedMaterial = material;
                skin.rootBone = first;
                var original = new[] { first, second };
                skin.bones = original;
                var matrices = LovePlusNativeBoneMatrices.Bind(host);
                var renderers = new[] { skin };
                Need(!guard.Contains(skin, Band, Plane), "Unregistered skin accepted.");
                matrices.RegisterRenderers(renderers);
                matrices.Publish();
                Need(guard.Contains(skin, Band, Plane), "Native skin, bind pose or detached owner missed.");
                skin.rootBone = null;
                Need(guard.Contains(skin, Band, Plane), "Detached owner missed without an explicit root.");

                second.localPosition += .1f * Vector3.forward;
                matrices.ResetPose();
                matrices.Publish();
                Need(!guard.Contains(skin, Band, Plane), "Secondary influence out of band was ignored.");
                second.localPosition = .3f * Vector3.forward;
                matrices.ResetPose();
                matrices.Publish();
                Need(guard.Contains(skin, Band, Plane), "Restored pose retained previous bounds.");

                var expanded = skin.sharedMesh;
                skin.bones = new[] { second, first };
                matrices.RegisterRenderers(renderers);
                Need(!guard.Contains(skin, Band, Plane), "Pending rebind reused the old palette.");
                matrices.Publish();
                Need(skin.sharedMesh == expanded && !guard.Contains(skin, Band, Plane),
                    "Same-mesh rebind ignored the new slot order.");
                skin.bones = original;
                matrices.RegisterRenderers(renderers);
                matrices.Publish();
                Need(guard.Contains(skin, Band, Plane), "Restored palette missed.");

                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 128; i++)
                    Need(guard.Contains(skin, Band, Plane), "Repeated draw changed the result.");
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Need(bytes == 0, "Warm skinned bounds allocated " + bytes + " bytes.");

                guard.Clear();
                skin.bones = new[] { second, first };
                Need(!guard.Contains(skin, Band, Plane), "Stale publisher palette accepted on attachment.");
                matrices.ReleaseSkinning();
                Need(!guard.Contains(skin, Band, Plane), "Released generator retained fast path.");
                var delta = new Vector3[3];
                mesh.AddBlendShapeFrame("Morph", 100f, delta, delta, delta);
                Need(!guard.Contains(prop, Band, Plane), "Morph mesh accepted.");
                Debug.Log("LovePlusCharacterClipBoundsSmokeTest_PASS");
            }
            finally
            {
                guard.Clear();
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(attachment);
                Object.DestroyImmediate(rigid);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(mesh);
            }
        }

        private static Mesh Triangle()
        {
            var weight = new BoneWeight { boneIndex0 = 0, boneIndex1 = 1, weight0 = .75f, weight1 = .25f };
            return new Mesh
            {
                vertices = new[] { Vector3.zero, .02f * Vector3.right, .02f * Vector3.up },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up },
                normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward },
                triangles = new[] { 0, 1, 2 },
                bindposes = new[] { Matrix4x4.identity, Matrix4x4.Translate(-.3f * Vector3.forward) },
                boneWeights = new[] { weight, weight, weight }
            };
        }

        private static Transform Child(GameObject host, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(host.transform, false);
            return child;
        }

        private static void Need(bool result, string message)
        {
            if (!result) throw new InvalidOperationException(message);
        }
    }
}
