using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace LovePlus.Models
{
    /// <summary>Warm only encountered native shaders with their real vertex declaration.</summary>
    public static class LovePlusNativeShaderPreparation
    {
        private static readonly Dictionary<Shader, HashSet<string>> Warmed = new Dictionary<Shader, HashSet<string>>();
        private static readonly HashSet<string> OffscreenWarmedPipelines = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Material> WarmupDepthScratchMaterials =
            new Dictionary<string, Material>(StringComparer.Ordinal);
        private static RenderTexture warmupTarget;
        private static CommandBuffer warmupCommandBuffer;
        private static Shader cachedCutoutDepthShader;
        private static Shader cachedEyeDepthShader;
        private static Shader cachedHairDepthShader;
        private static Shader cachedFaceOverlayDepthShader;
        private static bool outlineUtilityShadersWarmed;
        private static readonly Matrix4x4 WarmupView = Matrix4x4.TRS(new Vector3(0f, 0f, -2f), Quaternion.identity, Vector3.one).inverse;
        private static readonly Matrix4x4 WarmupProjection = Matrix4x4.Perspective(45f, 1f, 0.1f, 10f);

        private static bool TryResolveCompanionDepthShader(Shader source, out Shader depthShader)
        {
            depthShader = null;
            if (source == null) return false;
            switch (source.name)
            {
                case "LovePlus/Character Unlit Cutout":
                    cachedCutoutDepthShader ??= LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitPhotographyDepth");
                    depthShader = cachedCutoutDepthShader;
                    break;
                case "LovePlus/Character Unlit Eye":
                    cachedEyeDepthShader ??= LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitEyePhotographyDepth");
                    depthShader = cachedEyeDepthShader;
                    break;
                case "LovePlus/Character Unlit Hair":
                    cachedHairDepthShader ??= LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitHairPhotographyDepth");
                    depthShader = cachedHairDepthShader;
                    break;
                case "LovePlus/Character Unlit Face Overlay":
                    cachedFaceOverlayDepthShader ??= LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlitFaceOverlayPhotographyDepth");
                    depthShader = cachedFaceOverlayDepthShader;
                    break;
                default:
                    return false;
            }
            return depthShader != null && depthShader.isSupported;
        }

        private static async Task<bool> WarmSingleShaderVariantAsync(
            Shader shader,
            VertexAttributeDescriptor[] declaration,
            string layout,
            string[] keywords,
            string keySuffix,
            CancellationToken token)
        {
            if (shader == null || !shader.isSupported) return false;
            var key = layout + "|" + keySuffix;
            if (!Warmed.TryGetValue(shader, out var entries)) Warmed.Add(shader, entries = new HashSet<string>(StringComparer.Ordinal));
            if (entries.Contains(key)) return false;
            // Yield between driver compilations; a single driver call
            // is synchronous and cannot be made preemptible here.
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            var collection = new ShaderVariantCollection();
            try
            {
                collection.Add(new ShaderVariantCollection.ShaderVariant(shader, PassType.Normal, keywords));
                var timing = LovePlusModelLoadTiming.Start();
                ShaderWarmup.WarmupShaderFromCollection(collection, shader,
                    new ShaderWarmupSetup { vdecl = declaration });
                LovePlusModelLoadTiming.Mark(timing, "native-shader/prepare/" + shader.name);
                entries.Add(key);
                return true;
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(collection);
                else UnityEngine.Object.DestroyImmediate(collection);
            }
        }

        private static Mesh ResolveMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            return renderer != null ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }

        // Camera overrides apply only to the visible color draw. Keep the
        // original keyword set for the fallback pass and its depth companion.
        private static string[] BaseKeywords(Material material)
        {
            var keys = material.shaderKeywords;
            if (Array.IndexOf(keys, LovePlusCharacterMaterialVariant.Unclipped) < 0 &&
                Array.IndexOf(keys, LovePlusCharacterMaterialVariant.Detail) < 0 &&
                Array.IndexOf(keys, LovePlusCharacterMaterialVariant.Both) < 0) return keys;
            return keys.Where(k => k != LovePlusCharacterMaterialVariant.Unclipped &&
                k != LovePlusCharacterMaterialVariant.Detail && k != LovePlusCharacterMaterialVariant.Both).ToArray();
        }

        public static Task<bool> PrepareAsync(IEnumerable<SkinnedMeshRenderer> renderers, CancellationToken token) =>
            PrepareAsync((IEnumerable<Renderer>)renderers, token);

        public static async Task<bool> PrepareAsync(IEnumerable<Renderer> renderers, CancellationToken token)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || renderers == null) return false;
            var warmed = false;
            foreach (var renderer in renderers)
            {
                token.ThrowIfCancellationRequested();
                if (renderer == null || !renderer.enabled) continue;
                var mesh = ResolveMesh(renderer);
                if (mesh == null) continue;
                var declaration = mesh.GetVertexAttributes();
                var layout = string.Join(";", declaration.Select(attribute =>
                    $"{attribute.attribute}:{attribute.format}:{attribute.dimension}:{attribute.stream}"));
                foreach (var material in renderer.sharedMaterials)
                {
                    token.ThrowIfCancellationRequested();
                    var shader = material == null ? null : material.shader;
                    if (shader == null || !shader.name.StartsWith("LovePlus/Character Unlit", StringComparison.Ordinal)) continue;
                    var keywords = BaseKeywords(material).Concat(new[] { "FOG_LINEAR", "FOG_EXP", "FOG_EXP2" }
                        .Where(Shader.IsKeywordEnabled)).Distinct().OrderBy(value => value, StringComparer.Ordinal).ToArray();
                    var keySuffix = string.Join(";", keywords);
                    if (await WarmSingleShaderVariantAsync(shader, declaration, layout, keywords, keySuffix, token))
                        warmed = true;
                    if (LovePlusCharacterMaterialVariant.Enabled && material != null)
                    {
                        var options = LovePlusCharacterMaterialVariant.Evaluate(material);
                        var variant = LovePlusCharacterMaterialVariant.Keyword(options);
                        if (variant != null)
                        {
                            var color = keywords.Append(variant).ToArray();
                            if (await WarmSingleShaderVariantAsync(shader, declaration, layout, color,
                                string.Join(";", color), token)) warmed = true;
                        }
                    }
                    if (TryResolveCompanionDepthShader(shader, out var depthShader) &&
                        await WarmSingleShaderVariantAsync(depthShader, declaration, layout, keywords, keySuffix, token))
                    {
                        warmed = true;
                    }
                }
            }
            if (!outlineUtilityShadersWarmed)
            {
                outlineUtilityShadersWarmed = true;
                var quadDecl = new[]
                {
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, 0),
                };
                foreach (var utilPath in new[]
                         {
                             "LovePlusDemo/Shaders/PhotographyDepthAttachmentCopy",
                             "LovePlusDemo/Shaders/PhotographyNativeOutline",
                         })
                {
                    var utilShader = LovePlus.Content.LovePlusResources.Load<Shader>(utilPath);
                    if (utilShader != null &&
                        await WarmSingleShaderVariantAsync(utilShader, quadDecl, "quad", Array.Empty<string>(), string.Empty, token))
                    {
                        warmed = true;
                    }
                }
            }
            WarmupOffscreenRender(renderers);
            return warmed;
        }

        /// <summary>
        /// Draws each newly-seen mesh/material combination once into a tiny offscreen
        /// RenderTexture using its finalized keywords and render queue so VBO/IBO upload
        /// and Vulkan/GLES PSO compilation happen before the object becomes visible.
        /// </summary>
        public static void WarmupOffscreenRender(IEnumerable<Renderer> renderers)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || renderers == null) return;
            var pendingDraws = new List<(Mesh mesh, Material material, int submesh)>();
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled) continue;
                var mesh = ResolveMesh(renderer);
                if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0) continue;
                var materials = renderer.sharedMaterials;
                if (materials == null || materials.Length == 0) continue;
                var layoutKey = $"{mesh.vertexAttributeCount}:{(int)mesh.indexFormat}";
                for (var submesh = 0; submesh < materials.Length && submesh < mesh.subMeshCount; submesh++)
                {
                    var material = materials[submesh];
                    if (material == null || material.shader == null) continue;
                    var keywords = BaseKeywords(material);
                    var keywordKey = keywords != null && keywords.Length > 0
                        ? string.Join(";", keywords.OrderBy(value => value, StringComparer.Ordinal))
                        : string.Empty;
                    // GPU PSO state depends on vertex layout + shader + renderQueue + keywords,
                    // never on per-outfit Mesh instance IDs.
                    var pipelineKey = $"{layoutKey}:{material.shader.GetInstanceID()}:{material.renderQueue}:{keywordKey}";
                    if (OffscreenWarmedPipelines.Add(pipelineKey))
                    {
                        pendingDraws.Add((mesh, material, submesh));
                    }
                    if (TryResolveCompanionDepthShader(material.shader, out var depthShader))
                    {
                        var depthPipelineKey = $"{layoutKey}:{depthShader.GetInstanceID()}:{(int)RenderQueue.Transparent}:{keywordKey}";
                        if (OffscreenWarmedPipelines.Add(depthPipelineKey))
                        {
                            var scratchKey = $"{depthShader.GetInstanceID()}:{keywordKey}";
                            if (!WarmupDepthScratchMaterials.TryGetValue(scratchKey, out var depthScratch) || depthScratch == null)
                            {
                                depthScratch = new Material(depthShader)
                                {
                                    name = "LovePlus Depth Shader Warmup Scratch",
                                    hideFlags = HideFlags.HideAndDontSave,
                                    renderQueue = (int)RenderQueue.Transparent,
                                    shaderKeywords = keywords ?? Array.Empty<string>(),
                                };
                                WarmupDepthScratchMaterials[scratchKey] = depthScratch;
                            }
                            pendingDraws.Add((mesh, depthScratch, submesh));
                        }
                    }
                }
            }
            if (pendingDraws.Count == 0) return;

            var timing = LovePlusModelLoadTiming.Start();
            if (warmupTarget == null || !warmupTarget.IsCreated())
            {
                // Match 24-bit depth+stencil and Default color format used by live worldCamera /
                // LovePlusWorldResolution so Vulkan RenderPass PSO keys match actual rendering.
                warmupTarget = new RenderTexture(4, 4, 24, RenderTextureFormat.Default)
                {
                    name = "LovePlus Shader Warmup RT",
                    hideFlags = HideFlags.HideAndDontSave
                };
                warmupTarget.Create();
            }
            warmupCommandBuffer ??= new CommandBuffer { name = "LovePlus Offscreen Shader Warmup" };
            warmupCommandBuffer.Clear();
            warmupCommandBuffer.SetRenderTarget(warmupTarget);
            warmupCommandBuffer.ClearRenderTarget(true, true, Color.clear);
            warmupCommandBuffer.SetViewProjectionMatrices(WarmupView, WarmupProjection);
            for (var i = 0; i < pendingDraws.Count; i++)
            {
                var draw = pendingDraws[i];
                warmupCommandBuffer.DrawMesh(draw.mesh, Matrix4x4.identity, draw.material, draw.submesh, 0);
            }
            Graphics.ExecuteCommandBuffer(warmupCommandBuffer);
            warmupCommandBuffer.Clear();
            LovePlusModelLoadTiming.Mark(timing, $"native-shader/offscreen-warmup/{pendingDraws.Count}");
        }

        public static void ClearWarmupResources()
        {
            if (warmupCommandBuffer != null)
            {
                warmupCommandBuffer.Dispose();
                warmupCommandBuffer = null;
            }
            foreach (var mat in WarmupDepthScratchMaterials.Values)
            {
                if (mat == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(mat);
                else UnityEngine.Object.DestroyImmediate(mat);
            }
            WarmupDepthScratchMaterials.Clear();
            if (warmupTarget != null)
            {
                warmupTarget.Release();
                if (Application.isPlaying) UnityEngine.Object.Destroy(warmupTarget);
                else UnityEngine.Object.DestroyImmediate(warmupTarget);
                warmupTarget = null;
            }
        }
    }
}
