using System;
using System.Globalization;
using LovePlus.Models;
using UnityEngine;
using Object = UnityEngine.Object;
using Variant = LovePlus.Models.LovePlusCharacterMaterialVariant;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusCharacterClipScopeSmokeTest
    {
        private const string Fast = "_LovePlusFastCharacters";
        private const string Diagnostic = "_LovePlusDiagnostic";

        public static void RunFromCommandLine()
        {
            var savedFast = Shader.GetGlobalFloat(Fast);
            var savedDiagnostic = Shader.GetGlobalFloat(Diagnostic);
            try
            {
                Shader.SetGlobalFloat(Fast, 1);
                Shader.SetGlobalFloat(Diagnostic, 0);
                LovePlusCharacterClipBoundsSmokeTest.RunFromCommandLine();
                LovePlusCharacterAlphaCoverageSmokeTest.Validate();
                VerifyScope();
                LovePlusCharacterTevParitySmokeTest.Run();
                Debug.Log("LOVEPLUS_CHARACTER_CLIP_SCOPE_OK");
            }
            finally
            {
                Shader.SetGlobalFloat(Fast, savedFast);
                Shader.SetGlobalFloat(Diagnostic, savedDiagnostic);
            }
        }

        internal static void Bind(Material material, string model, int slot, int samplers)
        {
            material.SetOverrideTag("LovePlusSourceModel", model);
            material.SetOverrideTag("LovePlusSourceMaterial", slot.ToString(CultureInfo.InvariantCulture));
            LovePlusNativeMaterialState.ConfigureComplexProgram(material, model, slot);
            material.SetInt("_NativeSamplerCount", samplers);
        }

        private static void VerifyScope()
        {
            var scope = new LovePlusCharacterClipScope();
            var material = new Material(Shader.Find("LovePlus/Character Unlit Cutout"));
            var first = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var second = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var a = first.GetComponent<Renderer>();
            var b = second.GetComponent<Renderer>();
            a.sharedMaterial = b.sharedMaterial = material;
            var band = new Vector4(50, 150, 1, 0);
            var plane = new Vector4(0, 0, 100, 100);
            second.transform.position = Vector3.forward;
            try
            {
                material.SetFloat("_NativeAlphaTest", 0);
                Single(null, "material without a source");
                Bind(material, "Package_00313/m_01_000", 4, 1);
                material.SetTexture("_NativeTex0", Texture2D.whiteTexture);
                scope.Begin(true);
                scope.Consider(material, a, band, plane);
                scope.Consider(material, b, band, plane);
                scope.Apply();
                Check(Variant.Detail, "shared material intersects plane");
                foreach (bool before in new[] { true, false })
                {
                    scope.Begin(true);
                    if (before) scope.Exclude(material);
                    scope.Consider(material, a, band, plane);
                    if (!before) scope.Exclude(material);
                    scope.Apply();
                    Check(null, "shared with scene or food");
                }
                Single(Variant.Both, "inside");
                var depth = LovePlusPhotographyMaterialCopy.Clone(material,
                    Shader.Find(material.shader.name + " Photography Depth"));
                try
                {
                    if (depth.IsKeywordEnabled(Variant.Both) || depth.IsKeywordEnabled(Variant.Unclipped) ||
                        depth.IsKeywordEnabled(Variant.Detail))
                        throw new InvalidOperationException("Depth copy inherited a color variant.");
                }
                finally { Object.DestroyImmediate(depth); }
                scope.Restore();
                Check(null, "post render");
                Single(null, "special projection or secondary camera", false);
                Shader.SetGlobalFloat(Diagnostic, 2);
                Single(null, "diagnostic");
                Shader.SetGlobalFloat(Diagnostic, 0);
                Shader.SetGlobalFloat(Fast, 0);
                Single(null, "character option disabled");
                Shader.SetGlobalFloat(Fast, 1);
                material.SetFloat("_NativeAlphaTest", -1);
                Single(Variant.Detail, "legacy cutoff preserved");
                material.SetFloat("_NativeAlphaTest", 0);
                material.SetFloat("_LovePlusFastTev", 14);
                Single(null, "stale program");
                Bind(material, "Package_00236/m_face", 3, 2);
                material.SetTexture("_NativeTex1", null);
                Single(Variant.Unclipped, "incomplete expression program");
                material.SetTexture("_NativeTex1", Texture2D.blackTexture);
                Single(Variant.Both, "complete expression program");
                Bind(material, "Package_02424/i_obj_011_00", 0, 1);
                Single(null, "independent prop");
                Bind(material, "Package_00239/m_00_000", 0, 2);
                Single(Variant.Unclipped, "embedded hair");
                scope.Clear();
                Check(null, "clear");
            }
            finally
            {
                scope.Clear();
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
                Object.DestroyImmediate(material);
            }

            void Check(string expected, string reason)
            {
                if (material.IsKeywordEnabled(Variant.Unclipped) != (expected == Variant.Unclipped) ||
                    material.IsKeywordEnabled(Variant.Detail) != (expected == Variant.Detail) ||
                    material.IsKeywordEnabled(Variant.Both) != (expected == Variant.Both))
                    throw new InvalidOperationException("Unexpected character variant for " + reason);
            }

            void Single(string expected, string reason, bool ordinary = true)
            {
                scope.Begin(ordinary);
                scope.Consider(material, a, band, plane);
                scope.Apply();
                Check(expected, reason);
                scope.Restore();
            }
        }
    }
}
