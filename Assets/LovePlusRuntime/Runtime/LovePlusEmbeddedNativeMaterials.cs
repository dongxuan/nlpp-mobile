using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LovePlus.Content;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace LovePlus.Models
{
    public sealed class LovePlusEmbeddedNativeMaterials : MonoBehaviour
    {
        private static JObject database;
        private static LovePlusOriginalTextureCache textureCache;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTextureCache()
        {
            textureCache?.Dispose();
            textureCache = null;
        }

        public static void ClearPreparedTextures() => textureCache?.Clear();
        public static async Task PrepareAsync()
        {
            if (database != null) return;
            var parsed = await LovePlusCatalogPreparation.ReadResourceAsync(
                "LovePlusDemo/Characters/NativeMaterials", JObject.Parse);
            if ((string)parsed["schema"] != "loveplus-embedded-native-materials-v1")
                throw new InvalidDataException("Invalid embedded native material archive.");
            var bytes = LovePlus.Content.LovePlusResources.LoadBytes("LovePlusDemo/NativeMaterialState");
            if (bytes == null) throw new InvalidDataException("Native material contract is missing.");
            await Task.Run(() => VerifyHash(bytes, (string)parsed["material_contract_sha256"]));
            database = parsed;
        }

        private readonly List<Material> materials = new List<Material>();
        private readonly List<LovePlusOriginalTextureCache.Lease> textures = new List<LovePlusOriginalTextureCache.Lease>();
        public int TextureCount => textures.Count;
        public int MaterialCount => materials.Count;

        private static JObject Database
        {
            get
            {
                if (database != null) return database;
                var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusDemo/Characters/NativeMaterials");
                if (asset == null) throw new InvalidDataException("Stage embedded native materials before loading character GLBs.");
                var parsed = JObject.Parse(asset.text);
                if ((string)parsed["schema"] != "loveplus-embedded-native-materials-v1")
                    throw new InvalidDataException("Invalid embedded native material archive.");
                var contractBytes = LovePlus.Content.LovePlusResources.LoadBytes("LovePlusDemo/NativeMaterialState");
                if (contractBytes == null) throw new InvalidDataException("Native material contract is missing.");
                VerifyHash(contractBytes, (string)parsed["material_contract_sha256"]);
                return database = parsed;
            }
        }

        public static bool TryBind(GameObject root, string resourcePath)
        {
            var entry = Database["identities"]?[resourcePath];
            if (entry == null) return false;
            var identity = root.GetComponent<LovePlusModelIdentity>() ?? root.AddComponent<LovePlusModelIdentity>();
            identity.InitializeDocument((JObject)entry["document"]);
            var owner = root.AddComponent<LovePlusEmbeddedNativeMaterials>();
            var shader = LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlit");
            if (shader == null) throw new InvalidDataException("Full native TEV shader is missing.");
            var converted = new Dictionary<Material, Material>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(source =>
                {
                    if (source == null) return null;
                    if (!converted.TryGetValue(source, out var material))
                    {
                        material = new Material(shader) { name=source.name, color=Color.white };
                        converted.Add(source, material);
                        owner.materials.Add(material);
                    }
                    return material;
                }).ToArray();
            }
            LovePlusNativeMaterialState.Configure(root, (int)entry["story_girl"]);
            var cache = new Dictionary<string, Texture2D>();
            Texture2D Load(string path, string name, string[] mipPaths)
            {
                if (cache.TryGetValue(path, out var cached)) return cached;
                textureCache ??= new LovePlusOriginalTextureCache(16 * 1024 * 1024);
                // This cache has synchronous upload factories only. Its shared
                // TEXI pixels never contain instance-owned palette/TEXU state.
                var key = string.Join("\n", new[] { path }.Concat(mipPaths));
                var lease = textureCache.AcquireAsync(key,
                    () => Task.FromResult(CreateTexture(path, name, mipPaths)),
                    System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                owner.textures.Add(lease);
                cache.Add(path, lease.Texture);
                return lease.Texture;
            }
            Texture2D CreateTexture(string path, string name, string[] mipPaths)
            {
                var levels = new List<Texture2D>();
                Texture2D texture = null;
                try
                {
                    foreach (var image in new[] { path }.Concat(mipPaths))
                    {
                        var source = Database["textures"]?[image];
                        if (source == null) throw new InvalidDataException("Embedded native texture missing: " + image);
                        var bytes = Convert.FromBase64String((string)source["data"]);
                        VerifyHash(bytes, (string)source["sha256"]);
                        var level = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                        levels.Add(level);
                        if (!level.LoadImage(bytes, false)) throw new InvalidDataException("Invalid original embedded PNG: " + image);
                    }
                    texture = new Texture2D(levels[0].width, levels[0].height, TextureFormat.RGBA32, levels.Count, false)
                    { name=name, filterMode=FilterMode.Point, wrapMode=TextureWrapMode.Repeat };
                    LovePlusOriginalTexture.Upload(texture, name, levels, false);
                    return texture;
                }
                catch
                {
                    if (texture != null) DestroyOwned(texture);
                    throw;
                }
                finally { foreach (var level in levels) DestroyOwned(level); }
            }
            foreach (var material in owner.materials) LovePlusNativeMaterialState.BindComplexTextures(material, Load);
            return true;
        }

        public static void VerifyHash(byte[] bytes, string expected)
        {
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""), expected,
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Embedded native material source hash differs; regenerate the staged archive.");
        }

        public void Release()
        {
            foreach (var material in materials) DestroyOwned(material);
            foreach (var texture in textures) texture.Dispose();
            materials.Clear();
            textures.Clear();
        }

        private void OnDestroy() => Release();

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
