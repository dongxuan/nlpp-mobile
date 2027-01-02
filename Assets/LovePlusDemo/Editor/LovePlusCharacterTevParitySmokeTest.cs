using System;
using System.Linq;
using LovePlus.Content;
using UnityEngine;
using Object = UnityEngine.Object;
using Variant = LovePlus.Models.LovePlusCharacterMaterialVariant;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusCharacterTevParitySmokeTest
    {
        private const int Size = 16;

        public static void Run()
        {
            foreach (var part in new[] { "", "Hair", "Eye", "FaceOverlay" })
            {
                string path = "LovePlusDemo/Shaders/CharacterUnlit" + part;
                var color = LovePlusResources.Load<Shader>(path);
                var depth = LovePlusResources.Load<Shader>(path + "PhotographyDepth");
                if (color == null || !color.isSupported || !color.keywordSpace.FindKeyword(Variant.Unclipped).isValid)
                    throw new InvalidOperationException("Missing color variant for " + path);
                if (depth == null || !depth.isSupported ||
                    !LovePlusCharacterDrawSubmission.TryGetDepthShader(color, out var companion) || companion != depth)
                    throw new InvalidOperationException("Missing depth companion for " + path);
                foreach (var key in new[] { Variant.Unclipped, Variant.Detail, Variant.Both })
                    if (depth.keywordSpace.FindKeyword(key).isValid)
                        throw new InvalidOperationException($"{depth.name} inherited the color keyword {key}.");
            }
            var shader = Shader.Find("LovePlus/Character Unlit Cutout");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("Character cutout shader unavailable.");
            var previous = RenderTexture.active;
            var scope = new LovePlusCharacterClipScope();
            var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var inputs = new Texture2D[2];
            var cutout = new Material(shader);
            var overlay = new Material(Shader.Find("LovePlus/Character Unlit Face Overlay"));
            var material = cutout;
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var filter = quad.GetComponent<MeshFilter>();
            var mesh = Object.Instantiate(filter.sharedMesh);
            var camera = new GameObject("TEV parity").AddComponent<Camera>();
            try
            {
                quad.layer = 31;
                filter.sharedMesh = mesh;
                mesh.colors32 = Enumerable.Repeat(new Color32(255, 255, 255, 191), mesh.vertexCount).ToArray();
                mesh.uv2 = mesh.uv.Select(uv => new Vector2(1 - uv.x, uv.y)).ToArray();
                camera.enabled = false;
                camera.cullingMask = 1 << quad.layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                camera.orthographic = true;
                camera.orthographicSize = .5f;
                camera.aspect = 1;
                camera.transform.position = new Vector3(0, 0, -2);
                camera.allowHDR = camera.allowMSAA = false;
                camera.targetTexture = target;
                for (int unit = 0; unit < inputs.Length; unit++)
                {
                    var texture = inputs[unit] = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
                    texture.filterMode = FilterMode.Point;
                    var pixels = new Color32[Size * Size];
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = new Color32((byte)((i * 17 + unit * 53) % 256), (byte)((i * 7 + unit * 97) % 256),
                            (byte)((i * 31 + unit * 19) % 256), (byte)((i * 11 + unit * 37) % 256));
                    texture.SetPixels32(pixels);
                    texture.Apply(false);
                }
                foreach (var actorMaterial in new[] { cutout, overlay })
                {
                    actorMaterial.SetFloat("_NativeAlphaFunction", 6); // Greater than the reference byte.
                    actorMaterial.SetFloat("_NativeAlphaReference", 96);
                    actorMaterial.SetFloat("_NativeZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                    actorMaterial.SetFloat("_NativeZWrite", 0);
                    actorMaterial.SetFloat("_LovePlusDiagnostic", 0);
                    actorMaterial.SetFloat("_LovePlusHairQuality", 0);
                    var prefix = actorMaterial == overlay ? "_FaceFragment" : "_Fragment";
                    actorMaterial.SetColor(prefix + "Primary", new Color(.67f, .41f, .82f, .53f));
                    actorMaterial.SetColor(prefix + "Secondary", new Color(.16f, .27f, .09f, .13f));
                    for (int unit = 0; unit < inputs.Length; unit++)
                    {
                        actorMaterial.SetTexture("_NativeTex" + unit, inputs[unit]);
                        actorMaterial.SetVector("_NativeTextureSize" + unit, new Vector4(Size, Size, 0, 0));
                    }
                }

                foreach (bool hardware in new[] { true, false })
                {
                    foreach (var actorMaterial in new[] { cutout, overlay })
                    {
                        if (hardware) actorMaterial.EnableKeyword("_NATIVE_HW_SAMPLER");
                        else actorMaterial.DisableKeyword("_NATIVE_HW_SAMPLER");
                    }
                    material = cutout;
                    quad.GetComponent<Renderer>().sharedMaterial = material;
                    Check(1, "Package_00313/m_01_000", 0, 1);
                    Check(2, "Package_00313/m_01_000", 4, 1);
                    Check(14, "Package_00718/m_04_000_00", 0, 1);
                    Check(15, "Package_00239/m_00_000", 1, 1);
                    Check(16, "Package_00236/m_face", 3, 2);
                    Check(17, "Package_00236/m_face", 0, 1);
                    material = overlay;
                    quad.GetComponent<Renderer>().sharedMaterial = material;
                    Check(16, "Package_01511/r_face", 3, 2);
                }
                Debug.Log("LOVEPLUS_CHARACTER_TEV_PARITY_OK");
            }
            finally
            {
                scope.Clear();
                Shader.SetGlobalFloat("_LovePlusFastCharacters", 1);
                camera.targetTexture = null;
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(quad);
                Object.DestroyImmediate(mesh);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(cutout);
                Object.DestroyImmediate(overlay);
                Object.DestroyImmediate(readback);
                foreach (var input in inputs) if (input != null) Object.DestroyImmediate(input);
            }

            void Check(int id, string model, int slot, int count)
            {
                LovePlusCharacterClipScopeSmokeTest.Bind(material, model, slot, count);
                if (material.GetFloat("_LovePlusFastTev") != id)
                    throw new InvalidOperationException($"Expected TEV {id} for {model}/{slot}.");
                if (material == cutout) material.SetInt("_NativeUvSetCount", count);
                foreach (bool alphaTest in new[] { false, true })
                foreach (float tint in new[] { .14f, .39f })
                {
                    material.SetFloat("_NativeAlphaTest", alphaTest ? 1 : 0);
                    var constants = material.GetVectorArray("_NativeTevConstants");
                    for (int i = 0; i < constants.Length; i++)
                        constants[i] = new Vector4(tint + .03f * i, .22f - .02f * i, .07f + .05f * i, .83f - tint);
                    material.SetVectorArray("_NativeTevConstants", constants);
                    material.SetVector("_NativeConstant0", constants[0]);
                    if (material == overlay)
                    {
                        material.SetVector("_FaceConstant0", constants[0]);
                        material.SetVector("_FaceConstant1", constants[1]);
                    }
                    // Compare against the full stage interpreter on the same mesh.
                    Shader.SetGlobalFloat("_LovePlusFastCharacters", 0);
                    var expected = Draw();
                    Shader.SetGlobalFloat("_LovePlusFastCharacters", 1);
                    scope.Begin(true);
                    scope.Consider(material, quad.GetComponent<Renderer>(), Vector4.zero, Vector4.zero);
                    scope.Apply();
                    if (!material.IsKeywordEnabled(alphaTest ? Variant.Detail : Variant.Both))
                        throw new InvalidOperationException($"TEV {id} missed color specialization.");
                    var actual = Draw();
                    scope.Restore();
                    // Formula 2 takes its alpha from the current constant, not the texture.
                    if (expected.Contains((Color32)Color.magenta) != (alphaTest && id != 2))
                        throw new InvalidOperationException($"TEV {id} unexpected coverage with alpha test {alphaTest}.");
                    if (expected.All(pixel => pixel.Equals(expected[0])))
                        throw new InvalidOperationException($"Uniform TEV {id} output.");
                    for (int i = 0; i < expected.Length; i++)
                        if (!expected[i].Equals(actual[i]))
                            throw new InvalidOperationException($"TEV {id} tint {tint} pixel {i}: {actual[i]} != {expected[i]}");
                }
            }

            Color32[] Draw()
            {
                camera.Render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                return readback.GetPixels32();
            }
        }
    }
}
