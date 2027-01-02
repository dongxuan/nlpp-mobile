using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Models
{
    public static partial class LovePlusNativeMaterialState
    {
        private sealed class ComplexTexture
        {
            public string name;
            public string path;
            public string[] mips;
            public int wrap_u;
            public int wrap_v;
            public int min_filter;
            public int mag_filter;
            public uint lod_bias_raw, min_lod_raw;
            public NativeSampler native_sampler;
        }

        private sealed class NativeSampler
        {
            public int min_filter, mag_filter, min_lod, max_lod;
            public float lod_bias;
        }

        private sealed class ComplexProgram
        {
            public int[][] stages;
            public int[][] constants;
            public int[] buffer;
            public ComplexTexture[] textures;
        }

        private static Vector4 NativeColor(int[] bytes) =>
            new Vector4(bytes[0], bytes[1], bytes[2], bytes[3]) / 255f;

        // Formula IDs are shared with NativeTev.cginc. Match all 19 fields of every stage,
        // including swizzles, scales and delayed buffer writes. Constants stay dynamic.
        private static readonly (int id, bool environment, int textures, int[][] stages)[] FastTevPrograms =
        {
            (1, false, 1, new[] // Lit texture
            {
                new[] { 8, 0, 0, 1, 3, 2, 0, 0, 2, 0, 0, 0, 3, 3, 14, 0, 0, 0, 0 },
            }),
            (2, false, 1, new[] // Tinted clothing
            {
                new[] { 1, 0, 0, 3, 1, 1, 0, 0, 2, 0, 0, 0, 14, 14, 14, 0, 0, 0, 0 },
                new[] { 1, 0, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
                new[] { 2, 0, 0, 15, 2, 1, 0, 2, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
            }),
            (3, true, 1, new[] // Tinted background
            {
                new[] { 1, 0, 0, 1, 3, 14, 0, 0, 0, 1, 0, 0, 0, 3, 14, 0, 0, 0, 0 },
                new[] { 1, 0, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
            }),
            (4, true, 1, new[] // Background
            {
                new[] { 1, 0, 0, 1, 3, 14, 0, 0, 0, 1, 0, 0, 0, 3, 14, 0, 0, 0, 0 },
            }),
            (5, false, 2, new[] // Hair with a specular map
            {
                new[] { 0, 2, 0, 3, 1, 14, 0, 0, 0, 0, 0, 0, 3, 3, 14, 0, 0, 0, 1 },
                new[] { 1, 1, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 1 },
                new[] { 1, 0, 0, 15, 1, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 1 },
                new[] { 8, 0, 0, 4, 2, 15, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
                new[] { 2, 0, 0, 15, 2, 14, 0, 2, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
            }),
            (14, false, 1, new[] // Tint slot 2 after specular
            {
                new[] { 8, 0, 0, 1, 3, 2, 0, 0, 2, 0, 0, 0, 3, 3, 14, 0, 0, 0, 0 },
                new[] { 1, 0, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 2 },
            }),
            (15, false, 1, new[] // Tint slot 5 with vertex alpha
            {
                new[] { 1, 0, 0, 1, 3, 14, 0, 0, 0, 1, 0, 0, 0, 3, 14, 0, 0, 0, 0 },
                new[] { 1, 0, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 5 },
            }),
            (16, false, 2, new[] // Face detail over a delayed, scaled tint
            {
                new[] { 0, 2, 0, 3, 1, 1, 0, 0, 2, 0, 0, 0, 3, 14, 14, 0, 0, 0, 0 },
                new[] { 1, 1, 0, 15, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 1 },
                new[] { 1, 0, 1, 4, 14, 14, 0, 0, 0, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
                new[] { 4, 0, 0, 15, 13, 4, 0, 0, 2, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
                new[] { 8, 0, 0, 15, 1, 2, 0, 0, 2, 0, 0, 0, 15, 1, 14, 0, 0, 0, 0 },
            }),
            (17, false, 1, new[] // Character modulation with vertex alpha (same stages as background 4)
            {
                new[] { 1, 0, 0, 1, 3, 14, 0, 0, 0, 1, 0, 0, 0, 3, 14, 0, 0, 0, 0 },
            }),
        };

        private static int MatchFastTev(ComplexProgram program, bool environment)
        {
            foreach (var rule in FastTevPrograms)
            {
                if (rule.environment != environment || rule.textures != program.textures.Length ||
                    rule.stages.Length != program.stages.Length) continue;
                int j = 0;
                while (j < rule.stages.Length && rule.stages[j].SequenceEqual(program.stages[j])) j++;
                if (j == rule.stages.Length) return rule.id;
            }
            return 0;
        }

        public static void ConfigureComplexProgram(Material material, string model, int slot)
        {
            LovePlusCharacterMaterialVariant.Unbind(material);
            var slotKey = slot.ToString(CultureInfo.InvariantCulture);
            if (!Database.complex_programs.TryGetValue(model, out var slots) ||
                !slots.TryGetValue(slotKey, out var program)) return;
            ConfigureComplexProgram(material, program);
            if (material.HasProperty("_DiagnosticRole"))
            {
                string texture = program.textures.Length == 0 ? "" : program.textures[0].name ?? "";
                int role = material.name.StartsWith("hair::", StringComparison.Ordinal) ? 3 :
                    texture.EndsWith("_eye", StringComparison.Ordinal) ? 1 :
                    texture.EndsWith("_face_col", StringComparison.Ordinal) ||
                    texture.EndsWith("_face_col_2", StringComparison.Ordinal) ? 2 : 0;
                material.SetFloat("_DiagnosticRole", role);
            }
            if (material.HasProperty("_LovePlusFastTev"))
            {
                var environment = model.IndexOf("/bg", StringComparison.Ordinal) >= 0;
                var formula = MatchFastTev(program, environment);
                material.SetFloat("_LovePlusFastTev", formula);
                if (!environment && !IsIndependentAccessoryModel(model) &&
                    material.GetTag("LovePlusSourceModel", false) == model &&
                    material.GetTag("LovePlusSourceMaterial", false) == slotKey)
                    LovePlusCharacterMaterialVariant.Bind(material, formula, program.stages.Length, program.textures.Length);
            }
            material.SetOverrideTag("LovePlusComplexModel", model);
            material.SetOverrideTag("LovePlusComplexSlot", slotKey);
        }

        private static void ConfigureComplexProgram(Material material, ComplexProgram program)
        {
            if (!material.HasProperty("_NativeTevCount"))
                throw new InvalidDataException("Complex TEV requires a native material shader: " + material.name);
            if (program.stages.Length > 6 || program.textures.Length > 3)
                throw new InvalidDataException("Native TEV exceeds PICA capacity: " + material.name);
            var operations = new Vector4[6];
            var rgbSources = new Vector4[6];
            var alphaSources = new Vector4[6];
            var rgbOperands = new Vector4[6];
            var alphaOperands = new Vector4[6];
            for (var index = 0; index < program.stages.Length; index++)
            {
                var row = program.stages[index];
                operations[index] = new Vector4(row[0], row[9], Scale(row[1]), Scale(row[10]));
                rgbSources[index] = new Vector4(row[3], row[4], row[5], row[18]);
                alphaSources[index] = new Vector4(row[12], row[13], row[14], row[18]);
                rgbOperands[index] = new Vector4(row[6], row[7], row[8], row[2]);
                alphaOperands[index] = new Vector4(row[15], row[16], row[17], row[11]);
            }
            material.SetInt("_NativeTevCount", program.stages.Length);
            if (program.stages.Length <= 2)
            {
                material.EnableKeyword("_NATIVE_TEV_2");
                material.DisableKeyword("_NATIVE_TEV_3");
            }
            else if (program.stages.Length == 3)
            {
                material.DisableKeyword("_NATIVE_TEV_2");
                material.EnableKeyword("_NATIVE_TEV_3");
            }
            else
            {
                material.DisableKeyword("_NATIVE_TEV_2");
                material.DisableKeyword("_NATIVE_TEV_3");
            }
            material.SetVectorArray("_NativeTevOperations", operations);
            material.SetVectorArray("_NativeTevRgbSources", rgbSources);
            material.SetVectorArray("_NativeTevAlphaSources", alphaSources);
            material.SetVectorArray("_NativeTevRgbOperands", rgbOperands);
            material.SetVectorArray("_NativeTevAlphaOperands", alphaOperands);
            material.SetVectorArray("_NativeTevConstants", program.constants.Select(NativeColor).ToArray());
            material.SetColor("_NativeConstant0", NativeColor(program.constants[0]));
            if (material.HasProperty("_HairColor")) material.SetColor("_HairColor", NativeColor(program.constants[1]));
            if (material.HasProperty("_FaceConstant0")) material.SetColor("_FaceConstant0", NativeColor(program.constants[0]));
            if (material.HasProperty("_FaceConstant1")) material.SetColor("_FaceConstant1", NativeColor(program.constants[1]));
            material.SetVector("_NativeTevBuffer", NativeColor(program.buffer));
        }

        private static int Scale(int raw) => raw < 3 ? 1 << raw : 1;

        private static bool UseHardwareSampler => Application.isMobilePlatform && !Application.isEditor;
        private static bool preferSimplifiedHardwareMipFilter;

        public static bool PreferSimplifiedHardwareMipFilter => preferSimplifiedHardwareMipFilter;

        public static void SetSimplifiedHardwareMipFilter(bool enabled)
        {
            if (preferSimplifiedHardwareMipFilter == enabled)
                return;
            preferSimplifiedHardwareMipFilter = enabled;
            if (UseHardwareSampler)
                LovePlusOriginalTextureCache.SetSimplifiedMipFilterAll(enabled);
        }

        private static FilterMode ResolveCanonicalHardwareFilterMode(int minFilter, int magFilter, int mipCount)
        {
            if (mipCount > 1 && (minFilter == 2 || minFilter == 5)) return FilterMode.Trilinear;
            if (magFilter != 0 || minFilter >= 3) return FilterMode.Bilinear;
            return FilterMode.Point;
        }

        private static FilterMode ResolveHardwareFilterMode(int minFilter, int magFilter, int mipCount)
        {
            var canonical = ResolveCanonicalHardwareFilterMode(minFilter, magFilter, mipCount);
            if (canonical == FilterMode.Trilinear && preferSimplifiedHardwareMipFilter)
                return FilterMode.Bilinear;
            return canonical;
        }

        public static void BindComplexTextures(Material material, Func<string, string, string[], Texture2D> load)
        {
            var model = material.GetTag("LovePlusComplexModel", false, "");
            if (model.Length == 0) throw new InvalidDataException("Embedded material has no native source: " + material.name);
            var program = Database.complex_programs[model][material.GetTag("LovePlusComplexSlot", false)];
            var useHardware = UseHardwareSampler;
            for (var unit = 0; unit < program.textures.Length; unit++)
            {
                var source = program.textures[unit];
                var texture = load(source.path, source.name, source.mips);
                var sampler = source.native_sampler;
                if (useHardware && texture != null)
                {
                    texture.filterMode = ResolveHardwareFilterMode(sampler.min_filter, sampler.mag_filter, texture.mipmapCount);
                    texture.mipMapBias = texture.mipmapCount > 1 ? sampler.lod_bias : 0f;
                }
                material.SetTexture(unit == 0 ? "_MainTex" : "_NativeTex" + unit, texture);
                if (unit == 0) material.SetTexture("_NativeTex0", texture);
                material.SetVector("_NativeSampler" + unit, new Vector4(sampler.min_filter, sampler.mag_filter, sampler.min_lod, sampler.max_lod));
                material.SetFloat("_NativeSamplerBias" + unit, sampler.lod_bias);
                material.SetVector("_NativeTextureSize" + unit, new Vector4(texture.width, texture.height, 0, 0));
            }
            material.SetInt("_NativeSamplerCount", program.textures.Length);
            if (useHardware && program.textures.Length > 0)
                material.EnableKeyword("_NATIVE_HW_SAMPLER");
            else
                material.DisableKeyword("_NATIVE_HW_SAMPLER");
        }

        public static void ApplyConstant1(Material material, Color color)
        {
            if (material.GetTag("LovePlusComplexModel", false, "").Length == 0) return;
            var constants = material.GetVectorArray("_NativeTevConstants");
            constants[1] = color;
            material.SetVectorArray("_NativeTevConstants", constants);
        }

        // 0x5bc07c -> 0x6b4900(0xb) -> 0x6b5810: write hair ColorKind RGBA to TEV Constant 5.
        public static void ApplyConstant5(Material material, byte colorKind)
        {
            if (material.GetTag("LovePlusComplexModel", false, "").Length == 0) return;
            var constants = material.GetVectorArray("_NativeTevConstants");
            if (constants == null || constants.Length < 6) return;
            constants[5] = Constant5(colorKind);
            material.SetVectorArray("_NativeTevConstants", constants);
        }

        public static void RefreshReplacementSampler(Material material, string property, Texture2D texture)
        {
            var model = material.GetTag("LovePlusComplexModel", false, "");
            if (model.Length == 0) return;
            var unit = property == "_MainTex" || property == "_NativeTex0" ? 0 :
                property == "_NativeTex1" ? 1 : property == "_NativeTex2" ? 2 : -1;
            var program = Database.complex_programs[model][material.GetTag("LovePlusComplexSlot", false)];

            if (unit < 0 || unit >= program.textures.Length) return;
            var source = program.textures[unit];
            // ARM 0x68fbe0 -> 0x11e520. A replacement swaps TEXI, not TEXU:
            // preserve the original unit's filter bits, recompute for its new
            // level count. In particular single-level TEXI disables mip filtering.
            var minimum = texture.mipmapCount == 1 ? (source.min_filter == 3 ? 3 : 0) :
                // 0x6a3ea8 initializes mip interpolation to linear; TEXU
                // raw 0/3 leave it intact in 0x68fc0c / 0x68fc38.
                new[] { 2, 1, 2, 5, 1, 2 }[source.min_filter];
            var bias = texture.mipmapCount == 1 ? 0f : Math.Min(source.lod_bias_raw, 15f + 255f / 256f);
            material.SetVector("_NativeSampler" + unit,
                new Vector4(minimum, source.mag_filter, texture.mipmapCount == 1 ? 0 : source.min_lod_raw & 15,
                    texture.mipmapCount - 1));
            material.SetFloat("_NativeSamplerBias" + unit, bias);
            material.SetVector("_NativeTextureSize" + unit,
                new Vector4(texture.width, texture.height, 0, 0));
            if (UseHardwareSampler)
            {
                texture.filterMode = ResolveHardwareFilterMode(minimum, source.mag_filter, texture.mipmapCount);
                texture.mipMapBias = bias;
            }
        }

        private const string OriginalTextureArchiveRequired = "LovePlusOriginalTextureArchiveRequired";

        public static bool AllSlotsUseComplexTextures(string model, IEnumerable<int> materialSlots)
        {
            if (string.IsNullOrEmpty(model) || materialSlots == null) return false;
            if (!Database.complex_programs.TryGetValue(model, out var programs) || programs == null || programs.Count == 0)
                return false;
            var anySlot = false;
            foreach (var slot in materialSlots)
            {
                anySlot = true;
                if (!programs.TryGetValue(slot.ToString(), out var program) ||
                    program?.textures == null || program.textures.Length == 0)
                {
                    return false;
                }
            }
            return anySlot;
        }

        public static void RequireOriginalTextureArchive(Material material)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            material.SetOverrideTag(OriginalTextureArchiveRequired, "1");
        }

        // This is a publication boundary, not a missing-texture fallback. A
        // marked external hair cannot use the imported GLB or embedded preview
        // layers in place of any original TEXU/mip declared by its source SMAT.
        public static void ValidateOriginalTextureArchive(GameObject root)
        {
            foreach (var material in root.GetComponentsInChildren<Renderer>(true)
                         .SelectMany(renderer => renderer.sharedMaterials).Where(value => value != null).Distinct())
            {
                if (material.GetTag(OriginalTextureArchiveRequired, false, "") != "1") continue;
                var model = material.GetTag("LovePlusComplexModel", false, "");
                var slot = material.GetTag("LovePlusComplexSlot", false, "");
                if (!Database.complex_programs.TryGetValue(model, out var slots) || !slots.TryGetValue(slot, out var program) ||
                    program.textures.Length == 0 || material.GetInt("_NativeSamplerCount") != program.textures.Length)
                    throw new InvalidDataException("External hair has no complete original texture program: " + material.name);
                for (var unit = 0; unit < program.textures.Length; unit++)
                {
                    var texture = material.GetTexture("_NativeTex" + unit) as Texture2D;
                    var source = program.textures[unit];
                    if (texture == null || texture.name != source.name || texture.mipmapCount != source.mips.Length + 1)
                        throw new InvalidDataException("External hair original texture/mips are not ready: " + source.path);
                }
            }
        }

        public static async Task LoadComplexTexturesAsync(GameObject root, IList<Texture2D> ownedTextures,
            CancellationToken cancellationToken, LovePlusFashionTextureLibrary library = null,
            IDeferAgent deferAgent = null, LovePlusOriginalTextureCache textureCache = null,
            IList<IDisposable> textureLeases = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bindings = new List<(Material material, ComplexProgram program)>();
            var sources = new List<ComplexTexture>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (var material in root.GetComponentsInChildren<Renderer>(true)
                         .SelectMany(renderer => renderer.sharedMaterials).Where(value => value != null).Distinct())
            {
                var model = material.GetTag("LovePlusComplexModel", false, "");
                if (model.Length == 0) continue;
                var program = Database.complex_programs[model][material.GetTag("LovePlusComplexSlot", false)];

                bindings.Add((material, program));
                foreach (var source in program.textures)
                {
                    if ((uint)source.wrap_u > 3 || (uint)source.wrap_v > 3 || source.native_sampler == null)
                        throw new InvalidDataException("Unsupported native complex sampler: " + source.path);
                    // Same first-source/path cache rule as the original loader.
                    if (seen.Add(source.path)) sources.Add(source);
                }
            }
            if (sources.Count > 0 && library == null)
            {
                var contentRoot = LovePlusExternalContentRoot.DefaultPath;
                library = await Task.Run(() => LovePlusFashionTextureLibrary.AcquireShared(contentRoot), cancellationToken);
            }
            if (textureCache != null)
            {
                if (textureLeases == null) throw new ArgumentNullException(nameof(textureLeases));
                foreach (var source in sources)
                {
                    var lease = await AcquireOriginalTextureAsync(source, library, textureCache, deferAgent, cancellationToken);
                    textureLeases.Add(lease);
                    cache.Add(source.path, lease.Texture);
                }
            }
            else await LovePlusOrderedReadAhead.RunAsync(sources,
                source => ReadOriginalMipChain(library, source, cancellationToken),
                async (source, mipBytes) =>
                {
                    // Pre-read at most one future chain. Decode/upload remain
                    // ordered on Unity's owner thread under the SAME glTF budget.
                    if (deferAgent != null) await deferAgent.BreakPoint();
                    else await Task.Yield();
                    cancellationToken.ThrowIfCancellationRequested();
                    cache.Add(source.path, DecodeOriginalMipChain(source, mipBytes, ownedTextures, cancellationToken));
                }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var useHardware = UseHardwareSampler;
            foreach (var (material, program) in bindings)
            {
                for (var unit = 0; unit < program.textures.Length; unit++)
                {
                    var source = program.textures[unit];
                    var texture = cache[source.path];
                    material.SetTexture(unit == 0 ? "_MainTex" : "_NativeTex" + unit, texture);
                    if (unit == 0) material.SetTexture("_NativeTex0", texture);
                    var sampler = source.native_sampler;
                    material.SetVector("_NativeSampler" + unit, new Vector4(
                        sampler.min_filter, sampler.mag_filter, sampler.min_lod, sampler.max_lod));
                    material.SetFloat("_NativeSamplerBias" + unit, sampler.lod_bias);
                    material.SetVector("_NativeTextureSize" + unit,
                        new Vector4(texture.width, texture.height, 0, 0));
                }
                material.SetInt("_NativeSamplerCount", program.textures.Length);
                if (useHardware && program.textures.Length > 0)
                    material.EnableKeyword("_NATIVE_HW_SAMPLER");
                else
                    material.DisableKeyword("_NATIVE_HW_SAMPLER");
            }
            ValidateOriginalTextureArchive(root);
        }

        private static Task<LovePlusOriginalTextureCache.Lease> AcquireOriginalTextureAsync(
            ComplexTexture source, LovePlusFashionTextureLibrary library,
            LovePlusOriginalTextureCache cache, IDeferAgent deferAgent, CancellationToken token)
        {
            var paths = new[] { source.path }.Concat(source.mips);
            var cacheKey = library.MipChainIdentity(source.name, paths);
            if (UseHardwareSampler && source.native_sampler != null)
            {
                var hwFilter = ResolveCanonicalHardwareFilterMode(
                    source.native_sampler.min_filter, source.native_sampler.mag_filter, source.mips.Length + 1);
                cacheKey = $"{cacheKey}|hw={(int)hwFilter}:{source.native_sampler.lod_bias:F4}";
            }
            return cache.AcquireAsync(cacheKey, async () =>
            {
                var bytes = await Task.Run(() => ReadOriginalMipChain(library, source, CancellationToken.None));
                if (deferAgent != null) await deferAgent.BreakPoint();
                else await Task.Yield();
                var owned = new List<Texture2D>();
                try { return DecodeOriginalMipChain(source, bytes, owned, CancellationToken.None); }
                catch
                {
                    foreach (var texture in owned)
                        if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                        else UnityEngine.Object.DestroyImmediate(texture);
                    throw;
                }
            }, token);
        }

        public static async Task PrepareOriginalTexturesAsync(Newtonsoft.Json.Linq.JObject identity,
            LovePlusFashionTextureLibrary library, LovePlusOriginalTextureCache cache, IDeferAgent deferAgent,
            CancellationToken token)
        {
            var extra = identity["extras"];
            var models = (extra?["components"] ?? new Newtonsoft.Json.Linq.JArray())
                .Select(value => ComponentId((string)value["sourceBone"]))
                .Append(ComponentId((string)extra?["sourceBone"])).Where(value => value != null).Distinct();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models)
                if (Database.complex_programs.TryGetValue(model, out var programs))
                    foreach (var source in programs.Values.SelectMany(value => value.textures))
                        if (seen.Add(source.path))
                            using (await AcquireOriginalTextureAsync(source, library, cache, deferAgent, token)) { }
        }

        private static byte[][] ReadOriginalMipChain(LovePlusFashionTextureLibrary library,
            ComplexTexture source, CancellationToken cancellationToken)
        {
            // 0x11e520 uses TEXI's actual level count even for TEXU min=0/3.
            var paths = new[] { source.path }.Concat(source.mips).ToArray();
            // Read and verify the whole mip chain in one worker operation,
            // rather than one main-thread continuation for every tiny mip.
            return paths.Select(path =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return library.Read(new LovePlusFashionTextureOverrideData { name = source.name, path = path });
            }).ToArray();
        }

        public static TextureWrapMode ToUnityWrapMode(int nativeWrap) => nativeWrap switch
        {
            0 or 1 => TextureWrapMode.Clamp,
            3 => TextureWrapMode.Mirror,
            _ => TextureWrapMode.Repeat
        };

        private static Texture2D DecodeOriginalMipChain(ComplexTexture source, byte[][] mipBytes,
            IList<Texture2D> ownedTextures, CancellationToken cancellationToken)
        {
            var paths = new[] { source.path }.Concat(source.mips).ToArray();
            var decoded = new List<Texture2D>();
            try
            {
                for (var mip = 0; mip < paths.Length; mip++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var level = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                    decoded.Add(level);
                    if (!level.LoadImage(mipBytes[mip], false)) throw new InvalidDataException("Invalid native mip: " + paths[mip]);
                }
                var useHardware = UseHardwareSampler && source.native_sampler != null;
                // Upload with canonical filterMode so LovePlusOriginalTextureCache can identify
                // Trilinear-capable mip chains and dynamically toggle Bilinear when NearestMip is enabled.
                var filterMode = useHardware
                    ? ResolveCanonicalHardwareFilterMode(source.native_sampler.min_filter, source.native_sampler.mag_filter, decoded.Count)
                    : FilterMode.Point;
                var texture = new Texture2D(decoded[0].width, decoded[0].height, TextureFormat.RGBA32, decoded.Count, false)
                {
                    name = source.name, filterMode = filterMode,
                    mipMapBias = useHardware && decoded.Count > 1 ? source.native_sampler.lod_bias : 0f,
                    wrapModeU = ToUnityWrapMode(source.wrap_u),
                    wrapModeV = ToUnityWrapMode(source.wrap_v),
                    // This owner releases textures explicitly. During a frame
                    // budget yield the TEXU bindings are not published yet,
                    // and Unity does not trace this async method's local cache.
                    hideFlags = HideFlags.DontUnloadUnusedAsset
                };
                ownedTextures.Add(texture);
                // Retain original mip texels. Mobile can release its CPU copy after upload.
                LovePlusOriginalTexture.Upload(texture, source.name, decoded, !Application.isEditor);
                return texture;
            }
            finally
            {
                foreach (var level in decoded)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(level);
                    else UnityEngine.Object.DestroyImmediate(level);
                }
            }
        }
    }
}
