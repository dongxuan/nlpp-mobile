using System;
using LovePlus.Content;
using LovePlus.Models;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusCharacterAlphaCoverageSmokeTest
    {
        public static void Validate()
        {
            var shader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitHair");
            if (shader == null) throw new InvalidOperationException("Missing hair shader.");
            var material = new Material(shader);
            Texture2D opaque = null, badMip = null, badBase = null, unknown = null;
            try
            {
                const string hair = "Package_00239/m_00_000";
                material.SetOverrideTag("LovePlusSourceModel", hair);
                material.SetOverrideTag("LovePlusSourceMaterial", "0");
                LovePlusNativeMaterialState.ConfigureComplexProgram(material, hair, 0);
                material.SetInt("_NativeSamplerCount", 2);
                Expect(false, "legacy cutoff");
                material.SetFloat("_NativeAlphaTest", 0);
                Expect(true, "disabled");
                material.SetFloat("_NativeAlphaTest", 2);
                Expect(false, "unknown enable");
                material.SetFloat("_NativeAlphaTest", 1);
                material.SetFloat("_NativeAlphaFunction", 1);
                Expect(true, "always");
                material.SetFloat("_NativeAlphaFunction", 0);
                Expect(false, "never");
                material.SetFloat("_NativeAlphaFunction", 6);
                material.SetFloat("_NativeAlphaReference", 127);
                Expect(false, "no source");

                // Same names and dimensions, different contents. A single
                // non-opaque texel in any level must prevent certification.
                opaque = Chain(255, 255);
                badMip = Chain(255, 254);
                badBase = Chain(0, 255);
                unknown = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                unknown.Apply(false, true);
                material.EnableKeyword("_NATIVE_HW_SAMPLER");
                material.SetTexture("_NativeTex1", badBase);
                Bind(opaque);
                Expect(true, "opaque hair with transparent specular map");
                material.SetTexture("_MainTex", badBase);
                Expect(false, "changed alias");
                material.SetTexture("_MainTex", opaque);
                material.SetTexture("_NativeTex0", badMip);
                Expect(false, "changed TEXU 0");
                Bind(badMip);
                Expect(false, "non-opaque mip");
                Bind(badBase);
                Expect(false, "non-opaque base");
                Bind(unknown);
                Expect(false, "unverified unreadable texture");
                Bind(opaque);
                material.SetFloat("_NativeAlphaReference", 255);
                Expect(false, "greater than 255");
                material.SetFloat("_NativeAlphaReference", 127);
                material.DisableKeyword("_NATIVE_HW_SAMPLER");
                Expect(false, "software sampler");
                material.EnableKeyword("_NATIVE_HW_SAMPLER");
                material.SetInt("_NativeSamplerCount", 1);
                Expect(false, "stale sampler count");
                material.SetInt("_NativeSamplerCount", 2);
                material.SetInt("_NativeTevCount", 4);
                Expect(false, "wrong stage count");
                material.SetInt("_NativeTevCount", 5);
                material.SetFloat("_LovePlusFastTev", 6);
                Expect(false, "different TEV");
                material.SetFloat("_LovePlusFastTev", 5);
                Expect(true, "restored");
                opaque.IncrementUpdateCount();
                Expect(false, "changed texture content");
                Debug.Log("LOVEPLUS_CHARACTER_ALPHA_COVERAGE_OK");
            }
            finally
            {
                Object.DestroyImmediate(material);
                if (opaque != null) Object.DestroyImmediate(opaque);
                if (badMip != null) Object.DestroyImmediate(badMip);
                if (badBase != null) Object.DestroyImmediate(badBase);
                if (unknown != null) Object.DestroyImmediate(unknown);
            }

            void Bind(Texture2D texture)
            {
                material.SetTexture("_NativeTex0", texture);
                material.SetTexture("_MainTex", texture);
            }

            void Expect(bool expected, string label)
            {
                var options = LovePlusCharacterMaterialVariant.Evaluate(material);
                if (((options & LovePlusCharacterMaterialVariant.Options.Unclipped) != 0) != expected)
                    throw new InvalidOperationException("Unexpected alpha decision for " + label);
            }
        }

        private static Texture2D Chain(byte top, byte mip) =>
            LovePlusOriginalTexture.Create("fixture", new[] { Level(2, top), Level(1, mip) }, Texture2D.whiteTexture);

        private static byte[] Level(int size, byte alpha)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(0, 0, 0, 255);
                pixels[pixels.Length - 1].a = alpha;
                texture.SetPixels32(pixels);
                texture.Apply(false);
                return texture.EncodeToPNG();
            }
            finally { Object.DestroyImmediate(texture); }
        }
    }
}
