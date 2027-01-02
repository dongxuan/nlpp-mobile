using System;
using System.Collections.Generic;
using UnityEngine;

namespace LovePlus.Demo
{
    // The native program's arrays and sampler/lighting uniforms are populated
    // at runtime, outside ShaderLab Properties. Preserve that live program when
    // switching to the otherwise identical explicit-depth fragment variant.
    public static class LovePlusPhotographyMaterialCopy
    {
        private static readonly string[] Arrays =
        {
            "_NativeTevOperations", "_NativeTevRgbSources", "_NativeTevAlphaSources",
            "_NativeTevRgbOperands", "_NativeTevAlphaOperands", "_NativeTevConstants",
            "_NativeManmUvRows", "_NativeLightingLutParameters", "_NativeLightDiffuse",
            "_NativeLightAmbient", "_NativeLightSpecular0", "_NativeLightSpecular1", "_NativeLightDirection"
        };
        private static readonly string[] Vectors =
        {
            "_NativeTevBuffer", "_NativeSampler0", "_NativeSampler1", "_NativeSampler2",
            "_NativeTextureSize0", "_NativeTextureSize1", "_NativeTextureSize2",
            "_NativeManmUvEnabled", "_NativeLightingAmbient", "_NativeLightingFlags"
        };
        private static readonly string[] Scalars =
        {
            "_NativeSamplerBias0", "_NativeSamplerBias1", "_NativeSamplerBias2", "_LovePlusFastTev"
        };

        private static readonly int[] ArrayIds = BuildIds(Arrays);
        private static readonly int[] VectorIds = BuildIds(Vectors);
        private static readonly int[] ScalarIds = BuildIds(Scalars);
        private static readonly int SamplerCountId = Shader.PropertyToID("_NativeSamplerCount");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int NativeTex0Id = Shader.PropertyToID("_NativeTex0");
        private static readonly int NativeTex1Id = Shader.PropertyToID("_NativeTex1");
        private static readonly int NativeTex2Id = Shader.PropertyToID("_NativeTex2");
        private static readonly int NativeSampler0Id = Shader.PropertyToID("_NativeSampler0");
        private static readonly int NativeSampler1Id = Shader.PropertyToID("_NativeSampler1");
        private static readonly int NativeSampler2Id = Shader.PropertyToID("_NativeSampler2");
        private static readonly int NativeTextureSize0Id = Shader.PropertyToID("_NativeTextureSize0");
        private static readonly int NativeTextureSize1Id = Shader.PropertyToID("_NativeTextureSize1");
        private static readonly int NativeTextureSize2Id = Shader.PropertyToID("_NativeTextureSize2");
        private static readonly int NativeSamplerBias0Id = Shader.PropertyToID("_NativeSamplerBias0");
        private static readonly int NativeSamplerBias1Id = Shader.PropertyToID("_NativeSamplerBias1");
        private static readonly int NativeSamplerBias2Id = Shader.PropertyToID("_NativeSamplerBias2");
        private static readonly int NativeAlphaTestId = Shader.PropertyToID("_NativeAlphaTest");
        private static readonly int NativeTevCountId = Shader.PropertyToID("_NativeTevCount");
        private static readonly int NativeTevConstantsId = Shader.PropertyToID("_NativeTevConstants");
        private static readonly int NativeConstant0Id = Shader.PropertyToID("_NativeConstant0");
        private static readonly int NativeManmUvEnabledId = Shader.PropertyToID("_NativeManmUvEnabled");
        private static readonly int NativeManmUvRowsId = Shader.PropertyToID("_NativeManmUvRows");
        private static readonly int NativeLightingId = Shader.PropertyToID("_NativeLighting");
        private static readonly int NativeLightingFlagsId = Shader.PropertyToID("_NativeLightingFlags");
        private static readonly int NativeLightDirectionId = Shader.PropertyToID("_NativeLightDirection");
        private static readonly int BackgroundPixelOffsetId = Shader.PropertyToID("_BackgroundPixelOffset");
        private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
        private static readonly int NativeCharacterClipRangeId = Shader.PropertyToID("_NativeCharacterClipRange");
        private static readonly int NativeCharacterClipPlaneId = Shader.PropertyToID("_NativeCharacterClipPlane");

        [ThreadStatic]
        private static List<Vector4> scratchArrayValues;

        private static int[] BuildIds(string[] names)
        {
            var ids = new int[names.Length];
            for (var i = 0; i < names.Length; i++) ids[i] = Shader.PropertyToID(names[i]);
            return ids;
        }

        public static Material Clone(Material source, Shader variant)
        {
            if (source == null || variant == null) throw new ArgumentNullException();
            var result = new Material(source);
            Copy(source, result, variant);
            return result;
        }
        public static void Copy(Material source, Material result, Shader variant)
        {
            if (source == null || result == null || variant == null) throw new ArgumentNullException();
            result.CopyPropertiesFromMaterial(source);
            // The camera's temporary color variant must never suppress a depth discard.
            LovePlus.Models.LovePlusCharacterMaterialVariant.ClearColorVariant(result);
            if (result.shader != variant) result.shader = variant;
            var scratch = scratchArrayValues ?? (scratchArrayValues = new List<Vector4>(16));
            for (var i = 0; i < ArrayIds.Length; i++)
            {
                var id = ArrayIds[i];
                scratch.Clear();
                source.GetVectorArray(id, scratch);
                if (scratch.Count != 0) result.SetVectorArray(id, scratch);
            }
            for (var i = 0; i < VectorIds.Length; i++)
            {
                var id = VectorIds[i];
                result.SetVector(id, source.HasVector(id) ? source.GetVector(id) : Vector4.zero);
            }
            for (var i = 0; i < ScalarIds.Length; i++)
            {
                var id = ScalarIds[i];
                result.SetFloat(id, source.HasFloat(id) ? source.GetFloat(id) : 0f);
            }
            result.SetInt(SamplerCountId, source.HasInt(SamplerCountId) ? source.GetInt(SamplerCountId) : 0);
            // Bone rows and _NativeVertexPath are renderer-owned PropertyBlock
            // state. DrawRenderer keeps that block; never replace it here.
        }

        /// <summary>
        /// Fast per-frame sync for regular gameplay character depth-only outline materials
        /// after an initial full <see cref="Copy"/> on the active publication generation.
        /// Syncs only properties capable of changing clip/discard or vertex placement mid-pose.
        /// </summary>
        public static void SyncOutlineDepthDynamicState(Material source, Material result)
        {
            if (source == null || result == null) throw new ArgumentNullException();
            if (source.HasVector(NativeCharacterClipRangeId))
                result.SetVector(NativeCharacterClipRangeId, source.GetVector(NativeCharacterClipRangeId));
            if (source.HasVector(NativeCharacterClipPlaneId))
                result.SetVector(NativeCharacterClipPlaneId, source.GetVector(NativeCharacterClipPlaneId));
            if (source.HasVector(BackgroundPixelOffsetId))
                result.SetVector(BackgroundPixelOffsetId, source.GetVector(BackgroundPixelOffsetId));

            var alphaTest = source.HasFloat(NativeAlphaTestId) ? source.GetFloat(NativeAlphaTestId) : -1f;
            // Opaque submeshes (_NativeAlphaTest == 0) never execute alpha discard, so textures,
            // TEV constants, MANM UVs, and Fresnel LUT lighting cannot alter SV_Depth.
            if (alphaTest == 0f)
                return;

            if (source.HasFloat(CutoffId))
                result.SetFloat(CutoffId, source.GetFloat(CutoffId));

            var texturesChanged = false;
            var mainTex = source.HasTexture(MainTexId) ? source.GetTexture(MainTexId) : null;
            if (result.HasTexture(MainTexId) && result.GetTexture(MainTexId) != mainTex)
            {
                result.SetTexture(MainTexId, mainTex);
                texturesChanged = true;
            }
            if (SyncTextureSlot(source, result, NativeTex0Id)) texturesChanged = true;
            if (SyncTextureSlot(source, result, NativeTex1Id)) texturesChanged = true;
            if (SyncTextureSlot(source, result, NativeTex2Id)) texturesChanged = true;
            if (texturesChanged)
            {
                if (source.HasInt(SamplerCountId)) result.SetInt(SamplerCountId, source.GetInt(SamplerCountId));
                SyncVectorIfPresent(source, result, NativeSampler0Id);
                SyncVectorIfPresent(source, result, NativeSampler1Id);
                SyncVectorIfPresent(source, result, NativeSampler2Id);
                SyncVectorIfPresent(source, result, NativeTextureSize0Id);
                SyncVectorIfPresent(source, result, NativeTextureSize1Id);
                SyncVectorIfPresent(source, result, NativeTextureSize2Id);
                SyncFloatIfPresent(source, result, NativeSamplerBias0Id);
                SyncFloatIfPresent(source, result, NativeSamplerBias1Id);
                SyncFloatIfPresent(source, result, NativeSamplerBias2Id);
            }

            var scratch = scratchArrayValues ?? (scratchArrayValues = new List<Vector4>(16));
            if (source.HasVector(NativeManmUvEnabledId))
            {
                var manmEnabled = source.GetVector(NativeManmUvEnabledId);
                result.SetVector(NativeManmUvEnabledId, manmEnabled);
                if (manmEnabled.x != 0f || manmEnabled.y != 0f || manmEnabled.z != 0f)
                {
                    scratch.Clear();
                    source.GetVectorArray(NativeManmUvRowsId, scratch);
                    if (scratch.Count != 0) result.SetVectorArray(NativeManmUvRowsId, scratch);
                }
            }

            var tevCount = source.HasInt(NativeTevCountId) ? source.GetInt(NativeTevCountId) : 0;
            if (tevCount > 0)
            {
                if (source.HasColor(NativeConstant0Id))
                    result.SetColor(NativeConstant0Id, source.GetColor(NativeConstant0Id));
                scratch.Clear();
                source.GetVectorArray(NativeTevConstantsId, scratch);
                if (scratch.Count != 0) result.SetVectorArray(NativeTevConstantsId, scratch);
            }

            var lighting = source.HasFloat(NativeLightingId) ? source.GetFloat(NativeLightingId) : 0f;
            if (lighting != 0f && source.HasVector(NativeLightingFlagsId))
            {
                var flags = source.GetVector(NativeLightingFlagsId);
                if (flags.x != 0f || flags.y != 0f)
                {
                    scratch.Clear();
                    source.GetVectorArray(NativeLightDirectionId, scratch);
                    if (scratch.Count != 0) result.SetVectorArray(NativeLightDirectionId, scratch);
                }
            }
        }

        private static bool SyncTextureSlot(Material source, Material result, int propertyId)
        {
            if (!source.HasTexture(propertyId) || !result.HasTexture(propertyId)) return false;
            var tex = source.GetTexture(propertyId);
            if (result.GetTexture(propertyId) == tex) return false;
            result.SetTexture(propertyId, tex);
            return true;
        }

        private static void SyncVectorIfPresent(Material source, Material result, int propertyId)
        {
            if (source.HasVector(propertyId)) result.SetVector(propertyId, source.GetVector(propertyId));
        }

        private static void SyncFloatIfPresent(Material source, Material result, int propertyId)
        {
            if (source.HasFloat(propertyId)) result.SetFloat(propertyId, source.GetFloat(propertyId));
        }
    }
}
