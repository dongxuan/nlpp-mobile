using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.Content;
using LovePlus.Models;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusRinkoFaceOverlaySmokeTest
    {
        public static void RunFromCommandLine()
        {
            EnsureContentRootMounted();
            VerifyLegacyLa8FaceColAutoHeal();
            VerifyBaseColorTextureLookup();
            VerifyStandaloneRinkoFaceOverlaySelection();
            VerifyLiveLabAndCompanionFaceOverlayConstants();
            Debug.Log("LOVEPLUS_RINKO_FACE_OVERLAY_SMOKE_OK");
        }

        private static void EnsureContentRootMounted()
        {
            if (LovePlusResources.MountedRoot != null)
                return;
            var contentRoot = Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
            if (string.IsNullOrWhiteSpace(contentRoot))
            {
                var candidate = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "resource"));
                if (Directory.Exists(candidate))
                    contentRoot = candidate;
            }
            if (!string.IsNullOrWhiteSpace(contentRoot) && Directory.Exists(contentRoot))
            {
                var mount = LovePlusResources.Mount(contentRoot);
                while (mount.MoveNext()) { }
            }
        }

        private static void VerifyLegacyLa8FaceColAutoHeal()
        {
            var sampling = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            var created = new List<Texture2D> { sampling };
            try
            {
                // 1. Legacy LA8-swapped r_face_col (mip 0 + mip 1):
                //    Swapped [A=254, L=31] -> RGBA [254, 254, 254, 31] must heal to [31, 31, 31, 254].
                var legacyMip0 = EncodePatternPng(4, 4, (x, y) =>
                    (x + y) % 2 == 0
                        ? new Color32(254, 254, 254, 31)
                        : new Color32(0, 0, 0, 31));
                var legacyMip1 = EncodePatternPng(2, 2, (x, y) =>
                    x == 0
                        ? new Color32(254, 254, 254, 31)
                        : new Color32(0, 0, 0, 31));
                var healedRinko = LovePlusOriginalTexture.Create(
                    "r_face_col",
                    new[] { legacyMip0, legacyMip1 },
                    sampling);
                created.Add(healedRinko);
                Need(healedRinko.mipmapCount == 2, "Healed r_face_col must preserve 2 mip levels.");
                var healedPixels0 = healedRinko.GetPixels32(0);
                var healedPixels1 = healedRinko.GetPixels32(1);
                NeedColor(healedPixels0[0], new Color32(31, 31, 31, 254), "Legacy r_face_col mip0[0] did not heal");
                NeedColor(healedPixels0[1], new Color32(31, 31, 31, 0), "Legacy r_face_col mip0[1] did not heal");
                NeedColor(healedPixels1[0], new Color32(31, 31, 31, 254), "Legacy r_face_col mip1[0] did not heal");
                NeedColor(healedPixels1[1], new Color32(31, 31, 31, 0), "Legacy r_face_col mip1[1] did not heal");

                // 2. Legacy LA8-swapped n_face_col_2 (Nene L=44) & m_face_col (Manaka L=31).
                var legacyNene = EncodePatternPng(2, 2, (x, y) =>
                    x == 0
                        ? new Color32(255, 255, 255, 44)
                        : new Color32(0, 0, 0, 44));
                var healedNene = LovePlusOriginalTexture.Create("Textures__n_face_col_2", new[] { legacyNene }, sampling);
                created.Add(healedNene);
                NeedColor(healedNene.GetPixels32(0)[0], new Color32(44, 44, 44, 255), "Legacy n_face_col_2 did not heal");

                var manakaPixels = new[]
                {
                    new Color32(254, 254, 254, 31),
                    new Color32(0, 0, 0, 31)
                };
                Need(LovePlusOriginalTexture.TryHealLegacyLa8FaceColPixels("Package_00236/Textures__m_face_col.png", manakaPixels),
                    "Legacy m_face_col should trigger auto-heal.");
                NeedColor(manakaPixels[0], new Color32(31, 31, 31, 254), "Legacy m_face_col pixel 0 did not heal");

                // 3. Clean 1.0.0 / 1.1.0 r_face_col (minA=0, maxA=255, RGB=31) must remain completely untouched.
                var cleanMip0 = EncodePatternPng(4, 4, (x, y) =>
                    (x + y) % 2 == 0
                        ? new Color32(31, 31, 31, 255)
                        : new Color32(31, 31, 31, 0));
                var cleanRinko = LovePlusOriginalTexture.Create("Textures__r_face_col", new[] { cleanMip0 }, sampling);
                created.Add(cleanRinko);
                var cleanPixels = cleanRinko.GetPixels32(0);
                NeedColor(cleanPixels[0], new Color32(31, 31, 31, 255), "Clean r_face_col[0] must stay untouched");
                NeedColor(cleanPixels[1], new Color32(31, 31, 31, 0), "Clean r_face_col[1] must stay untouched");

                var cleanCheck = new[]
                {
                    new Color32(31, 31, 31, 254),
                    new Color32(31, 31, 31, 0)
                };
                Need(!LovePlusOriginalTexture.TryHealLegacyLa8FaceColPixels("Textures__r_face_col", cleanCheck),
                    "Clean r_face_col must not trigger auto-heal.");

                // 4. Unrelated texture names must never be touched even if channels match.
                var unrelated = new[]
                {
                    new Color32(254, 254, 254, 31),
                    new Color32(0, 0, 0, 31)
                };
                Need(!LovePlusOriginalTexture.TryHealLegacyLa8FaceColPixels("Textures__r_face_01", unrelated),
                    "Non-face_col texture must not trigger auto-heal.");
                NeedColor(unrelated[0], new Color32(254, 254, 254, 31), "Unrelated texture pixel was mutated");
            }
            finally
            {
                foreach (var texture in created)
                {
                    if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                }
            }
        }

        private static void VerifyBaseColorTextureLookup()
        {
            var shader = Shader.Find("glTF/PbrMetallicRoughness");
            if (shader == null)
            {
                Debug.Log("LOVEPLUS_RINKO_SMOKE_SKIP_GLTF_SHADER: glTF/PbrMetallicRoughness not loaded");
                return;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                name = "Textures__r_face_col"
            };
            var material = new Material(shader);
            try
            {
                Need(material.HasProperty("baseColorTexture"),
                    "glTF/PbrMetallicRoughness shader expected to expose baseColorTexture.");
                material.SetTexture("baseColorTexture", texture);

                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
                var bootstrapMethod = typeof(LovePlusDemoBootstrap).GetMethod("FindOriginalTexture", flags);
                var debugMethod = typeof(LovePlusLoadedDebugModel).GetMethod("FindTexture", flags);
                var perfMethod = typeof(LovePlusLoadedPerformanceModel).GetMethod("FindTexture", flags);
                Need(bootstrapMethod != null && debugMethod != null && perfMethod != null,
                    "Expected FindOriginalTexture / FindTexture methods to exist.");

                Need(ReferenceEquals(bootstrapMethod.Invoke(null, new object[] { material }), texture),
                    "LovePlusDemoBootstrap.FindOriginalTexture missed baseColorTexture.");
                Need(ReferenceEquals(debugMethod.Invoke(null, new object[] { material }), texture),
                    "LovePlusLoadedDebugModel.FindTexture missed baseColorTexture.");
                Need(ReferenceEquals(perfMethod.Invoke(null, new object[] { material }), texture),
                    "LovePlusLoadedPerformanceModel.FindTexture missed baseColorTexture.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void VerifyStandaloneRinkoFaceOverlaySelection()
        {
            Need(LovePlusDemoBootstrap.IsOriginalFaceOverlayTextureName("Textures__r_face_col"),
                "IsOriginalFaceOverlayTextureName must match Textures__r_face_col.");
            Need(LovePlusDemoBootstrap.IsOriginalFaceOverlayTextureName("r_face_col"),
                "IsOriginalFaceOverlayTextureName must match unprefixed r_face_col.");
            Need(LovePlusDemoBootstrap.IsOriginalFaceOverlayTextureName("m_face_col"),
                "IsOriginalFaceOverlayTextureName must match unprefixed m_face_col.");
            Need(LovePlusDemoBootstrap.IsOriginalFaceOverlayTextureName("n_face_col_2"),
                "IsOriginalFaceOverlayTextureName must match unprefixed n_face_col_2.");
            Need(!LovePlusDemoBootstrap.IsOriginalFaceOverlayTextureName("Textures__r_face_01"),
                "IsOriginalFaceOverlayTextureName must reject r_face_01.");

            var overlayShader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitFaceOverlay");
            Need(overlayShader != null, "CharacterUnlitFaceOverlay shader is missing.");

            var rFaceCol = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "Textures__r_face_col" };
            var hairTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "Textures__r_00_200_ha1" };
            var overlayMaterial = new Material(overlayShader) { name = "material_3_mat [original face overlay]" };
            try
            {
                // Standalone Package_01511/r_face has material_3_mat (no "face::" prefix) and FaceOverlayTexture == null.
                Need(LovePlusLoadedDebugModel.ShouldUseFaceOverlayShader(
                        "Package_01511/r_face",
                        "material_3_mat",
                        rFaceCol,
                        null,
                        out var requireArchive) && requireArchive,
                    "Standalone Package_01511/r_face material_3_mat must select CharacterUnlitFaceOverlay with archive requirement.");

                // Merged face::material_3_mat with explicit FaceOverlayTexture still works without forcing archive tag.
                Need(LovePlusLoadedDebugModel.ShouldUseFaceOverlayShader(
                        "rinko_default",
                        "face::material_3_mat",
                        rFaceCol,
                        rFaceCol,
                        out var mergedRequireArchive) && !mergedRequireArchive,
                    "Merged face::material_3_mat with FaceOverlayTexture must select CharacterUnlitFaceOverlay.");

                // Non-face models must never be misclassified as face overlay.
                Need(!LovePlusLoadedDebugModel.ShouldUseFaceOverlayShader(
                        "Package_01563/r_00_200",
                        "material_3_mat",
                        hairTex,
                        null,
                        out _),
                    "Non-face model material_3_mat must not select CharacterUnlitFaceOverlay.");

                LovePlusDemoBootstrap.ConfigureOriginalFaceOverlayMaterial(
                    overlayMaterial,
                    rFaceCol,
                    null,
                    'r',
                    requireOriginalTextureArchive: true);
                Need(overlayMaterial.shader.name == "LovePlus/Character Unlit Face Overlay",
                    "Standalone material_3_mat must bind LovePlus/Character Unlit Face Overlay.");
                Need(overlayMaterial.GetTag("LovePlusOriginalTextureArchiveRequired", false, "") == "1",
                    "Standalone face overlay without detail texture must set LovePlusOriginalTextureArchiveRequired.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlayMaterial);
                UnityEngine.Object.DestroyImmediate(rFaceCol);
                UnityEngine.Object.DestroyImmediate(hairTex);
            }
        }

        private static void VerifyLiveLabAndCompanionFaceOverlayConstants()
        {
            var baseShader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlit");
            var overlayShader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitFaceOverlay");
            var hairShader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitHair");
            Need(baseShader != null && overlayShader != null && hairShader != null,
                "CharacterUnlit / FaceOverlay / Hair shaders are required.");

            var root = new GameObject("Rinko Face Overlay Constants Test");
            var faceMask = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "Textures__r_face_col" };
            var faceSkin = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "Textures__r_face_01" };
            var hairTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "Textures__r_00_200_ha1" };
            var faceOverlayMat = new Material(overlayShader) { name = "face::material_3_mat", mainTexture = faceMask };
            var faceSkinMat = new Material(baseShader) { name = "face::material_1_mat", mainTexture = faceSkin };
            var hairMat = new Material(hairShader) { name = "hair::material_0_mat", mainTexture = hairTex };
            try
            {
                var identity = root.AddComponent<LovePlusModelIdentity>();
                identity.InitializeDocument(new JObject
                {
                    ["extras"] = new JObject
                    {
                        ["components"] = new JArray
                        {
                            new JObject
                            {
                                ["role"] = "face",
                                ["sourceBone"] = "Package_01511/r_face.bin"
                            },
                            new JObject
                            {
                                ["role"] = "hair",
                                ["sourceBone"] = "Package_01563/r_00_200.bin"
                            }
                        }
                    }
                });

                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { faceOverlayMat, faceSkinMat, hairMat };
                LovePlusNativeMaterialState.Configure(root, storyGirl: 1);

                Need(faceOverlayMat.GetFloat("_LovePlusFastTev") == 16f,
                    "face::material_3 must match the expression program, never the hair program.");
                Need(hairMat.GetFloat("_LovePlusFastTev") == 5f,
                    "hair::material_0 expected to have _LovePlusFastTev == 5.");

                var expectedHair = new Color32(38, 38, 51, 255);
                var expectedSuntan0 = new Color32(255, 229, 191, 255);

                // 1. LiveLab preview tint application (Rinko default + custom dye).
                var defaultHairMethod = typeof(LovePlusDemoBootstrap).GetMethod(
                    "DefaultOriginalHairColor",
                    BindingFlags.NonPublic | BindingFlags.Static);
                Need(defaultHairMethod != null, "DefaultOriginalHairColor method not found.");
                var rinkoDefaultHair = (Color)defaultHairMethod.Invoke(null, new object[] { 'r' });
                LovePlusGameSettingsOverlay.ApplyLabPreviewMaterialState(
                    renderer.sharedMaterials,
                    rinkoDefaultHair);
                VerifyMaterialConstants(faceOverlayMat, faceSkinMat, hairMat, expectedHair, expectedSuntan0, "LiveLab default");

                var dyedHair = new Color32(106, 58, 30, 255);
                LovePlusGameSettingsOverlay.ApplyLabPreviewMaterialState(
                    renderer.sharedMaterials,
                    dyedHair);
                VerifyMaterialConstants(faceOverlayMat, faceSkinMat, hairMat, dyedHair, expectedSuntan0, "LiveLab dyed");

                // 2. Reset to black/white placeholders, then verify ArcadeCompanion (TwinCompanion.cs).
                faceOverlayMat.SetColor("_FaceConstant1", Color.black);
                faceOverlayMat.SetColor("_FaceConstant0", Color.white);
                faceOverlayMat.SetColor("_NativeConstant0", Color.white);
                LovePlusNativeMaterialState.ApplyConstant1(faceOverlayMat, Color.black);
                faceSkinMat.SetColor("_NativeConstant0", Color.white);
                faceSkinMat.color = Color.white;
                hairMat.SetColor("_HairColor", Color.black);
                LovePlusNativeMaterialState.ApplyConstant1(hairMat, Color.black);

                var companionType = typeof(LovePlusDemoBootstrap).Assembly.GetType("LovePlus.Demo.Bee.ArcadeCompanion");
                var companionApply = companionType?.GetMethod(
                    "ApplyPartnerMaterialState",
                    BindingFlags.NonPublic | BindingFlags.Static);
                Need(companionApply != null, "ArcadeCompanion.ApplyPartnerMaterialState method not found.");
                companionApply.Invoke(null, new object[] { root, 1 });
                VerifyMaterialConstants(faceOverlayMat, faceSkinMat, hairMat, expectedHair, expectedSuntan0, "TwinCompanion");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(faceOverlayMat);
                UnityEngine.Object.DestroyImmediate(faceSkinMat);
                UnityEngine.Object.DestroyImmediate(hairMat);
                UnityEngine.Object.DestroyImmediate(faceMask);
                UnityEngine.Object.DestroyImmediate(faceSkin);
                UnityEngine.Object.DestroyImmediate(hairTex);
            }
        }

        private static void VerifyMaterialConstants(
            Material faceOverlayMat,
            Material faceSkinMat,
            Material hairMat,
            Color32 expectedHair,
            Color32 expectedSuntan0,
            string context)
        {
            var faceConstants = faceOverlayMat.GetVectorArray("_NativeTevConstants");
            NeedColor((Color32)(Color)faceConstants[1], expectedHair, $"{context}: face::material_3 Constant 1");
            NeedColor((Color32)faceOverlayMat.GetColor("_FaceConstant1"), expectedHair, $"{context}: face::material_3 _FaceConstant1");
            NeedColor((Color32)faceOverlayMat.GetColor("_FaceConstant0"), expectedSuntan0, $"{context}: face::material_3 _FaceConstant0");
            NeedColor((Color32)faceOverlayMat.GetColor("_NativeConstant0"), expectedSuntan0, $"{context}: face::material_3 _NativeConstant0");

            NeedColor((Color32)faceSkinMat.GetColor("_NativeConstant0"), expectedSuntan0, $"{context}: face::material_1 _NativeConstant0");
            NeedColor((Color32)faceSkinMat.color, expectedSuntan0, $"{context}: face::material_1 _Color");

            var hairConstants = hairMat.GetVectorArray("_NativeTevConstants");
            NeedColor((Color32)(Color)hairConstants[1], expectedHair, $"{context}: hair::material_0 Constant 1");
            NeedColor((Color32)hairMat.GetColor("_HairColor"), expectedHair, $"{context}: hair::material_0 _HairColor");
        }

        private static byte[] EncodePatternPng(int width, int height, Func<int, int, Color32> pixelAt)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                var pixels = new Color32[width * height];
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    pixels[y * width + x] = pixelAt(x, y);
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                return texture.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void NeedColor(Color32 actual, Color32 expected, string label)
        {
            if (Math.Abs(actual.r - expected.r) > 1 ||
                Math.Abs(actual.g - expected.g) > 1 ||
                Math.Abs(actual.b - expected.b) > 1 ||
                Math.Abs(actual.a - expected.a) > 1)
            {
                throw new InvalidOperationException(
                    $"{label}: expected RGBA({expected.r},{expected.g},{expected.b},{expected.a}), " +
                    $"got RGBA({actual.r},{actual.g},{actual.b},{actual.a})");
            }
        }
    }
}
