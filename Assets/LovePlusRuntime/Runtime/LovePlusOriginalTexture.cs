using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace LovePlus.Models
{
    /// <summary>Upload decoded original TEXI levels without regenerating their texels.</summary>
    public static class LovePlusOriginalTexture
    {
        public static int Replace(IReadOnlyList<(Material Material, string Property, Texture Texture)> bindings,
            string name, byte[][] levels, IList<Texture2D> ownedTextures)
        {
            if (bindings.Count == 0) return 0;
            // Unity stores sampler state on Texture. The source TEXI may be
            // shared by units with different TEXU states; never let whichever
            // material happens to enumerate first choose every unit's filter.
            foreach (var group in bindings.GroupBy(binding => (binding.Texture.filterMode,
                binding.Texture.wrapModeU, binding.Texture.wrapModeV, binding.Texture.anisoLevel)))
            {
                var texture = Create(name, levels, group.First().Texture);
                ownedTextures.Add(texture);
                foreach (var binding in group)
                {
                    binding.Material.SetTexture(binding.Property, texture);
                    LovePlusNativeMaterialState.RefreshReplacementSampler(binding.Material, binding.Property, texture);
                }
            }
            return bindings.Count;
        }

        public static Texture2D Create(string name, IReadOnlyList<byte[]> pngLevels, Texture samplingSource)
        {
            if (samplingSource == null) throw new ArgumentNullException(nameof(samplingSource));
            if (pngLevels == null || pngLevels.Count == 0) throw new InvalidDataException("Missing original texture levels");
            var decoded = new List<Texture2D>();
            Texture2D result = null;
            try
            {
                for (var index = 0; index < pngLevels.Count; index++)
                {
                    var level = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                    decoded.Add(level);
                    if (!level.LoadImage(pngLevels[index], false))
                        throw new InvalidDataException($"Invalid original PNG: {name}, mip={index}");
                    if (index > 0 && (level.width != Math.Max(1, decoded[index - 1].width / 2) ||
                        level.height != Math.Max(1, decoded[index - 1].height / 2)))
                        throw new InvalidDataException($"Discontinuous original mip chain: {name}, mip={index}");
                }
                result = new Texture2D(decoded[0].width, decoded[0].height, TextureFormat.RGBA32, decoded.Count, false)
                {
                    name = "Textures__" + LovePlusFashionTextureLibrary.NormalizeName(name),
                    filterMode = samplingSource.filterMode,
                    wrapModeU = samplingSource.wrapModeU,
                    wrapModeV = samplingSource.wrapModeV,
                    anisoLevel = samplingSource.anisoLevel
                };
                Upload(result, name, decoded, false);
                return result;
            }
            catch
            {
                if (result != null) DestroyOwned(result);
                throw;
            }
            finally
            {
                foreach (var level in decoded) DestroyOwned(level);
            }
        }

        private sealed class UploadProof
        {
            public uint Version;
        }

        private static readonly ConditionalWeakTable<Texture2D, UploadProof> Opaque = new();
        internal static bool IsOpaque(Texture2D texture) => texture != null &&
            Opaque.TryGetValue(texture, out var proof) && texture.updateCount == proof.Version;

        // Inspect the same bytes that go to SetPixels32, before mobile releases
        // the CPU copy. No GPU readback or first-draw scan is needed.
        internal static void Upload(Texture2D texture, string name, IReadOnlyList<Texture2D> levels, bool makeNoLongerReadable)
        {
            Opaque.Remove(texture);
            bool opaque = texture.format == TextureFormat.RGBA32 && levels.Count > 0 && levels.Count == texture.mipmapCount;
            int width = texture.width, height = texture.height;
            for (int mip = 0; mip < levels.Count; mip++)
            {
                var level = levels[mip];
                var pixels = level.GetPixels32();
                if (TryHealLegacyLa8FaceColPixels(name, pixels))
                    Debug.LogWarning($"LOVEPLUS_LEGACY_LA8_FACE_COL_HEALED: texture={name}, mip={mip}");
                texture.SetPixels32(pixels, mip);
                if (!opaque) continue;
                if (level.width != width || level.height != height || pixels.Length != width * height)
                {
                    opaque = false;
                    continue;
                }
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].a == 255) continue;
                    opaque = false;
                    break;
                }
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            texture.Apply(false, makeNoLongerReadable);
            if (opaque) Opaque.Add(texture, new UploadProof { Version = texture.updateCount });
        }

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }

        internal static bool IsLegacyLa8FaceColTextureName(string name)
        {
            var normalized = LovePlusFashionTextureLibrary.NormalizeName(name);
            return string.Equals(normalized, "m_face_col", StringComparison.Ordinal) ||
                string.Equals(normalized, "r_face_col", StringComparison.Ordinal) ||
                string.Equals(normalized, "n_face_col_2", StringComparison.Ordinal);
        }

        // Legacy pre-1.0.0 BCLIM LA8 extraction swapped L and A bytes on face_col masks
        // ([A=254, L=31] -> RGBA [254, 254, 254, 31], saturating TEV stage 0 to 1.0).
        // Clean 1.0.0/1.1.0 textures have minA=0, maxA=255 and maxR=31/44, so they pass untouched.
        public static bool TryHealLegacyLa8FaceColPixels(string textureName, Color32[] pixels)
        {
            if (pixels == null || pixels.Length == 0 || !IsLegacyLa8FaceColTextureName(textureName))
                return false;
            byte minA = 255, maxA = 0, maxR = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                if (p.a < minA) minA = p.a;
                if (p.a > maxA) maxA = p.a;
                if (p.r > maxR) maxR = p.r;
            }
            if (minA != maxA || (minA != 31 && minA != 44) || maxR < 250)
                return false;
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                pixels[i] = new Color32(p.a, p.a, p.a, p.r);
            }
            return true;
        }
    }
}
