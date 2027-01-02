using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace LovePlus.Models
{
    // Each color draw can independently specialize its TEV program and omit
    // the two clip instructions. Geometry is checked by the submitting camera.
    internal static class LovePlusCharacterMaterialVariant
    {
        [Flags]
        internal enum Options { None = 0, Unclipped = 1, Detail = 2 }

        internal const string Unclipped = "_NATIVE_ACTOR_UNCLIPPED";
        internal const string Detail = "_NATIVE_ACTOR_DETAIL";
        internal const string Both = "_NATIVE_ACTOR_DETAIL_UNCLIPPED";

        private sealed class Binding
        {
            public Shader Shader;
            public int Formula, Stages, Samplers;
            public bool SupportsDetail, Hair;
        }

        private static readonly ConditionalWeakTable<Material, Binding> Bindings = new();
        private static readonly int AlphaTest = Shader.PropertyToID("_NativeAlphaTest");
        private static readonly int Function = Shader.PropertyToID("_NativeAlphaFunction");
        private static readonly int Reference = Shader.PropertyToID("_NativeAlphaReference");
        private static readonly int Formula = Shader.PropertyToID("_LovePlusFastTev");
        private static readonly int Stages = Shader.PropertyToID("_NativeTevCount");
        private static readonly int Samplers = Shader.PropertyToID("_NativeSamplerCount");
        private static readonly int Tex0 = Shader.PropertyToID("_NativeTex0");
        private static readonly int Tex1 = Shader.PropertyToID("_NativeTex1");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int Fast = Shader.PropertyToID("_LovePlusFastCharacters");
        private static readonly int Diagnostic = Shader.PropertyToID("_LovePlusDiagnostic");

        internal static bool Enabled => Shader.GetGlobalFloat(Fast) > 0 && Shader.GetGlobalFloat(Diagnostic) == 0;

        internal static void Unbind(Material material) => Bindings.Remove(material);

        // Only a source-identified color program can opt in. Material clones,
        // defaults, props and depth copies have no binding.
        internal static void Bind(Material material, int formula, int stages, int samplers)
        {
            var shader = material.shader;
            if (shader == null || !shader.keywordSpace.FindKeyword(Unclipped).isValid) return;
            var cutout = shader.name == "LovePlus/Character Unlit Cutout";
            Bindings.Add(material, new Binding
            {
                Shader = shader, Formula = formula, Stages = stages, Samplers = samplers,
                SupportsDetail = (cutout && formula is 1 or 2 or 14 or 15 or 16 or 17) ||
                    (shader.name == "LovePlus/Character Unlit Face Overlay" && formula == 16),
                Hair = formula == 5 && (cutout || shader.name == "LovePlus/Character Unlit Hair")
            });
        }

        internal static Options Evaluate(Material material)
        {
            if (!Bindings.TryGetValue(material, out var binding) || material.shader != binding.Shader ||
                material.GetFloat(Formula) != binding.Formula || material.GetInt(Stages) != binding.Stages ||
                material.GetInt(Samplers) != binding.Samplers || material.IsKeywordEnabled("_NATIVE_NO_CLIP") ||
                material.IsKeywordEnabled(Unclipped) || material.IsKeywordEnabled(Detail) ||
                material.IsKeywordEnabled(Both)) return Options.None;

            var options = AlphaAlwaysPasses(material, binding.Hair) ? Options.Unclipped : Options.None;
            if (binding.SupportsDetail && material.GetTexture(Tex0) != null &&
                (binding.Samplers == 1 || material.GetTexture(Tex1) != null))
                options |= Options.Detail;
            return options;
        }

        private static bool AlphaAlwaysPasses(Material material, bool hair)
        {
            float enabled = material.GetFloat(AlphaTest);
            if (enabled == 0) return true;
            if (enabled != 1) return false; // Includes legacy alpha cutoff.
            float function = material.GetFloat(Function);
            if (function == 1) return true;

            // Exactly matched hair program 5 forwards TEXU 0 alpha through all
            // five stages, including both accelerated hair quality settings.
            if (!hair || function != 6 || !material.IsKeywordEnabled("_NATIVE_HW_SAMPLER")) return false;
            float threshold = material.GetFloat(Reference);
            if (!(threshold >= 0 && threshold < 255) || threshold != (int)threshold) return false;
            var texture = material.GetTexture(Tex0) as Texture2D;
            return texture != null && material.GetTexture(MainTex) == texture && material.GetTexture(Tex1) != null &&
                LovePlusOriginalTexture.IsOpaque(texture);
        }

        internal static string Keyword(Options options) => options switch
        {
            Options.Unclipped => Unclipped,
            Options.Detail => Detail,
            Options.Unclipped | Options.Detail => Both,
            _ => null
        };

        internal static void ClearColorVariant(Material material)
        {
            material.DisableKeyword(Unclipped);
            material.DisableKeyword(Detail);
            material.DisableKeyword(Both);
        }
    }
}
