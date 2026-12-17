using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LovePlus.Content
{
    [Serializable]
    public sealed class LovePlusUnityIndex
    {
        public string schema;
        public string target;
        public string unityVersion;
        public LovePlusUnityBundle[] bundles;
        public LovePlusUnityAsset[] assets;
    }

    [Serializable]
    public sealed class LovePlusUnityBundle
    {
        public string path;
        public long size;
        public string sha256;
    }

    [Serializable]
    public sealed class LovePlusUnityAsset
    {
        public string resource;
        public string bundle;
        public string address;
    }

    public sealed class LovePlusResourceRequest : CustomYieldInstruction
    {
        private readonly AsyncOperation operation;
        private readonly Task<Object> task;
        private readonly Func<Object> read;
        public bool isDone => task != null ? task.IsCompleted : (operation == null || operation.isDone);
        public Object asset => !isDone ? null : (task != null ? (task.IsCompletedSuccessfully ? task.Result : null) : read());
        public override bool keepWaiting => !isDone;
        public event Action<LovePlusResourceRequest> completed
        {
            add
            {
                if (isDone) value(this);
                else if (task != null) task.ContinueWith(_ => value(this), TaskScheduler.FromCurrentSynchronizationContext());
                else operation.completed += _ => value(this);
            }
            remove { }
        }

        internal LovePlusResourceRequest(AsyncOperation operation, Func<Object> read)
        {
            this.operation = operation;
            this.read = read;
        }

        internal LovePlusResourceRequest(Task<Object> task)
        {
            this.task = task;
        }
    }

    /// <summary>Resource IDs retain their existing meaning in Editor, loose folders, ROM direct stores and installed packs.</summary>
    public static class LovePlusResources
    {
        private static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>();
        private static readonly Dictionary<string, string> deferredBundlePaths = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly List<string> deferredRomGltfs = new List<string>();
        private static Dictionary<string, LovePlusUnityAsset> assets;
        private static LovePlusRomDirectStore romStore;
        private static LovePlusLooseExtraStore looseExtraStore;
#if UNITY_EDITOR
        private static LovePlusLooseExtraStore editorLooseExtraStore;
        private static bool editorLooseExtraAttempted;
        private static LovePlusRomDirectStore editorRomStore;
        private static bool editorRomStoreAttempted;

        private static LovePlusLooseExtraStore ActiveLooseExtraStore()
        {
            if (looseExtraStore != null) return looseExtraStore;
            if (MountedRoot != null) return null;
            if (!editorLooseExtraAttempted)
            {
                editorLooseExtraAttempted = true;
                var resourceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource"));
                editorLooseExtraStore = LovePlusLooseExtraStore.TryMount(resourceRoot);
            }
            return editorLooseExtraStore;
        }

        private static LovePlusRomDirectStore ActiveRomStore()
        {
            if (romStore != null) return romStore;
            if (MountedRoot != null) return null;
            if (!editorRomStoreAttempted)
            {
                editorRomStoreAttempted = true;
                var resourceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource"));
                editorRomStore = LovePlusRomDirectStore.TryMount(resourceRoot);
            }
            return editorRomStore;
        }
#else
        private static LovePlusLooseExtraStore ActiveLooseExtraStore() => looseExtraStore;
        private static LovePlusRomDirectStore ActiveRomStore() => romStore;
#endif

        private static bool IsDeferredBundle(string bundlePath)
        {
            if (string.IsNullOrEmpty(bundlePath)) return false;
            var lower = bundlePath.ToLowerInvariant();
            return lower.Contains("highdefinition_backgrounds") ||
                   lower.Contains("highdefinition_events") ||
                   lower.Contains("eventsprites") ||
                   lower.Contains("dream") ||
                   lower.Contains("gallery") ||
                   lower.Contains("daily") ||
                   lower.Contains("mail") ||
                   lower.Contains("travel") ||
                   lower.Contains("capsules") ||
                   lower.Contains("townmap") ||
                   lower.Contains("characters");
        }

        private static AssetBundle ResolveBundle(string bundleKey)
        {
            if (bundles.TryGetValue(bundleKey, out var loaded)) return loaded;
            if (deferredBundlePaths.TryGetValue(bundleKey, out var fullPath))
            {
                var mounted = AssetBundle.LoadFromFile(fullPath);
                if (mounted == null) throw new InvalidDataException("Cannot load deferred bundle: " + bundleKey);
                bundles[bundleKey] = mounted;
                deferredBundlePaths.Remove(bundleKey);
                return mounted;
            }
            throw new KeyNotFoundException("AssetBundle is not mounted: " + bundleKey);
        }

        /// <summary>
        /// Incrementally mounts deferred gameplay AssetBundles and warms remaining
        /// embedded ROM GLBs during post-Title idle frames without blocking startup.
        /// </summary>
        public static IEnumerator MountDeferredResourcesInBackground()
        {
            var bundleKeys = deferredBundlePaths.Keys.ToArray();
            for (var i = 0; i < bundleKeys.Length; i++)
            {
                var key = bundleKeys[i];
                if (bundles.ContainsKey(key) || !deferredBundlePaths.TryGetValue(key, out var fullPath))
                    continue;
                var request = AssetBundle.LoadFromFileAsync(fullPath);
                while (!request.isDone) yield return null;
                if (request.assetBundle != null)
                {
                    if (!bundles.ContainsKey(key))
                    {
                        bundles[key] = request.assetBundle;
                        deferredBundlePaths.Remove(key);
                    }
                    else
                    {
                        request.assetBundle.Unload(false);
                    }
                }
                yield return null;
            }
            if (romStore != null && deferredRomGltfs.Count > 0)
            {
                var gltfs = deferredRomGltfs.ToArray();
                deferredRomGltfs.Clear();
                for (var i = 0; i < gltfs.Length; i++)
                {
                    if (romStore == null) yield break;
                    var warm = romStore.LoadAsync<GameObject>(gltfs[i]);
                    if (warm != null && !warm.isDone) yield return warm;
                    yield return null;
                }
            }
        }
        private static readonly Dictionary<string, string> ShaderAliases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LovePlusDemo/TownMap/MapShader"] = "LovePlusDemo/Shaders/TownMap/MapShader",
            ["LovePlusDemo/TownMap/ObjectShader"] = "LovePlusDemo/Shaders/TownMap/ObjectShader",
            ["LovePlusDemo/LovePlusCapturedInterpolationProbe"] = "LovePlusDemo/Shaders/LovePlusCapturedInterpolationProbe",
            ["LovePlusDemo/LovePlusComposedDrawProbe"] = "LovePlusDemo/Shaders/LovePlusComposedDrawProbe",
            ["LovePlusDemo/LovePlusInterpolatedTextureProbe"] = "LovePlusDemo/Shaders/LovePlusInterpolatedTextureProbe",
        };
        public static string MountedRoot { get; private set; }
        public static string RomRoot { get; private set; }
        public static bool HasRomStore => romStore != null;
        public static bool HasLooseExtraStore => looseExtraStore != null;

        public static string ActiveRomDirectoryPath
        {
            get
            {
                if (!string.IsNullOrEmpty(RomRoot)) return RomRoot;
                if (!string.IsNullOrEmpty(MountedRoot)) return ResolveRomRoot(MountedRoot);
#if UNITY_EDITOR
                var editorResourceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource"));
                if (Directory.Exists(editorResourceRoot)) return ResolveRomRoot(editorResourceRoot);
#endif
                return null;
            }
        }

        public static bool TryReadRomOnlyBytes(string path, out byte[] bytes)
        {
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.TryReadBytes(path, out bytes))
                return true;
            bytes = null;
            return false;
        }

        public static string ResolveRomRoot(string root)
        {
            if (string.IsNullOrEmpty(root)) return root;
            var romDir = Path.Combine(root, "rom");
            if (Directory.Exists(romDir) &&
                (File.Exists(Path.Combine(romDir, "catalog.json")) ||
                 File.Exists(Path.Combine(romDir, "rom-index.json")) ||
                 Directory.Exists(Path.Combine(romDir, "images"))))
            {
                return romDir;
            }
            return root;
        }

        public static string ResolveUnityIndexPath(string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            var extraIndex = Path.Combine(root, "extra", "unity-index.json");
            if (File.Exists(extraIndex)) return extraIndex;
            var legacyIndex = Path.Combine(root, "unity-index.json");
            if (File.Exists(legacyIndex)) return legacyIndex;
            return null;
        }

        public static bool HasContentIndex(string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            return ResolveUnityIndexPath(root) != null ||
                   File.Exists(LovePlusOfflineContent.SafeCombine(root, LovePlusRomDirectStore.IndexRelativePath)) ||
                   LovePlusLooseExtraStore.HasLooseFiles(root);
        }

        public static IEnumerator Mount(string root) => Mount(root, null);

        public static IEnumerator Mount(string root, LovePlusOfflineContent.PreparedMount prepared)
        {
            root = Path.GetFullPath(root);
            if (MountedRoot == root)
            {
                prepared?.Dispose();
                yield break;
            }
            if (MountedRoot != null)
            {
                prepared?.Dispose();
                throw new InvalidOperationException("Restart before switching content versions; live instances may reference bundles.");
            }
            var timing = LovePlus.Models.LovePlusModelLoadTiming.Start();
            LovePlusUnityIndex index = null;
            LovePlusRomDirectStore mountedRom = null;
            LovePlusLooseExtraStore mountedLooseExtra = null;
            var alreadyVerifiedBundles = false;
            if (prepared != null)
            {
                index = prepared.UnityIndex;
                mountedRom = prepared.RomStore;
                mountedLooseExtra = prepared.LooseExtraStore;
                prepared.RomStore = null;
                prepared.LooseExtraStore = null;
                alreadyVerifiedBundles = true;
                if (index == null && mountedRom == null && mountedLooseExtra == null)
                    throw new FileNotFoundException("Unity resource index is missing.", Path.Combine(root, "extra", "unity-index.json"));
            }
            else
            {
                var indexPath = ResolveUnityIndexPath(root);
                var romIndexPath = LovePlusOfflineContent.SafeCombine(root, LovePlusRomDirectStore.IndexRelativePath);
                var hasUnityIndex = indexPath != null;
                var hasRomIndex = File.Exists(romIndexPath);
                mountedLooseExtra = LovePlusLooseExtraStore.TryMount(root);
                if (!hasUnityIndex && !hasRomIndex && mountedLooseExtra == null)
                    throw new FileNotFoundException("Unity resource index is missing.", Path.Combine(root, "extra", "unity-index.json"));
                if (hasUnityIndex)
                {
                    index = JsonConvert.DeserializeObject<LovePlusUnityIndex>(File.ReadAllText(indexPath));
                    LovePlusContentPlatform.ValidateIndex(index);
                }
                if (hasRomIndex)
                {
                    mountedRom = LovePlusRomDirectStore.TryMount(root);
                }
            }
            LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/mount-index");
            var loaded = new Dictionary<string, AssetBundle>();
            var success = false;
            var pending = new List<(string path, AssetBundleCreateRequest request)>();
            try
            {
                if (mountedRom != null && Application.isPlaying)
                {
                    deferredRomGltfs.Clear();
                    foreach (var glbResource in mountedRom.GltfResources)
                        deferredRomGltfs.Add(glbResource);
                }
                var lookup = new Dictionary<string, LovePlusUnityAsset>(StringComparer.Ordinal);
                var stagedDeferred = new Dictionary<string, string>(StringComparer.Ordinal);
                if (index != null)
                {
                    // Validate the whole batch before submitting native work. Mounting
                    // bundles does not publish/load their assets or execute gameplay.
                    var paths = new HashSet<string>(StringComparer.Ordinal);
                    var bootBundles = new List<LovePlusUnityBundle>(index.bundles.Length);
                    foreach (var record in index.bundles)
                    {
                        var path = LovePlusOfflineContent.SafeCombine(root, record.path);
                        if (!paths.Add(record.path)) throw new InvalidDataException("Duplicate bundle: " + record.path);
                        if (!alreadyVerifiedBundles && (!File.Exists(path) || new FileInfo(path).Length != record.size))
                            throw new InvalidDataException("Missing or incomplete bundle: " + record.path);
                        if (Application.isPlaying && IsDeferredBundle(record.path))
                            stagedDeferred.Add(record.path, path);
                        else
                            bootBundles.Add(record);
                    }
                    const int maximumPending = 4;
                    var nextRecord = 0;
                    while (nextRecord < bootBundles.Count || pending.Count > 0)
                    {
                        while (nextRecord < bootBundles.Count && pending.Count < maximumPending)
                        {
                            var record = bootBundles[nextRecord++];
                            pending.Add((record.path, AssetBundle.LoadFromFileAsync(
                                LovePlusOfflineContent.SafeCombine(root, record.path))));
                        }
                        var current = pending[0];
                        // Completed requests need no extra frame. Keep the bounded
                        // read window full without serial per-bundle frame waits.
                        if (!current.request.isDone) yield return current.request;
                        if (current.request.assetBundle == null)
                            throw new InvalidDataException("Cannot load bundle: " + current.path);
                        loaded.Add(current.path, current.request.assetBundle);
                        pending.RemoveAt(0);
                    }
                    LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/mount-bundles");
                    lookup = index.assets.ToDictionary(a => a.resource, StringComparer.Ordinal);
                    foreach (var asset in lookup.Values)
                        if (!loaded.ContainsKey(asset.bundle) && !stagedDeferred.ContainsKey(asset.bundle))
                            throw new InvalidDataException("Unknown asset bundle.");
                }
                foreach (var pair in loaded) bundles.Add(pair.Key, pair.Value);
                foreach (var pair in stagedDeferred) deferredBundlePaths[pair.Key] = pair.Value;
                assets = lookup;
                romStore = mountedRom;
                looseExtraStore = mountedLooseExtra;
                MountedRoot = root;
                RomRoot = ResolveRomRoot(root);
                Environment.SetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT", RomRoot);
                success = true;
                LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/mount-publish");
            }
            finally
            {
                if (!success)
                {
                    mountedLooseExtra?.Dispose();
                    mountedRom?.Dispose();
                    foreach (var bundle in loaded.Values) bundle.Unload(true);
                    // A scene can close while the native load is still in flight.
                    // The request cannot be cancelled, so release its eventual result.
                    foreach (var item in pending)
                    {
                        var abandoned = item.request;
                        if (abandoned.isDone) abandoned.assetBundle?.Unload(true);
                        else abandoned.completed += _ => abandoned.assetBundle?.Unload(true);
                    }
                }
            }
        }

        public static void TrimCaches()
        {
            looseExtraStore?.TrimCaches();
#if UNITY_EDITOR
            editorLooseExtraStore?.TrimCaches();
            editorRomStore?.TrimCaches();
#endif
            romStore?.TrimCaches();
        }

        public static void UnmountForTests()
        {
            looseExtraStore?.Dispose();
            looseExtraStore = null;
#if UNITY_EDITOR
            editorLooseExtraStore?.Dispose();
            editorLooseExtraStore = null;
            editorLooseExtraAttempted = false;
            editorRomStore?.Dispose();
            editorRomStore = null;
            editorRomStoreAttempted = false;
#endif
            romStore?.Dispose();
            romStore = null;
            foreach (var bundle in bundles.Values) bundle.Unload(true);
            bundles.Clear();
            deferredBundlePaths.Clear();
            deferredRomGltfs.Clear();
            assets = null;
            MountedRoot = null;
            RomRoot = null;
        }

        public static T Load<T>(string path) where T : Object
        {
            if (typeof(T) == typeof(Shader) && !string.IsNullOrEmpty(path) && ShaderAliases.TryGetValue(path, out var alias))
            {
                var aliased = LoadCore<T>(alias);
                if (aliased != null) return aliased;
            }
            return LoadCore<T>(path);
        }

        private static T LoadCore<T>(string path) where T : Object
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.Contains(path))
            {
                var looseAsset = loose.Load<T>(path);
                if (looseAsset != null) return looseAsset;
            }
            if (assets != null && assets.TryGetValue(path, out var entry))
                return ResolveBundle(entry.bundle).LoadAsset<T>(entry.address);
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.Contains(path))
            {
                var romAsset = activeRom.Load<T>(path);
                if (romAsset != null) return romAsset;
            }
#if UNITY_EDITOR
            var editorPath = EditorPath(path);
            if (editorPath != null) return UnityEditor.AssetDatabase.LoadAssetAtPath<T>(editorPath);
#endif
            return Resources.Load<T>(path);
        }

        public static bool CanOpenReadStream(string path) =>
            (ActiveLooseExtraStore()?.CanOpenReadStream(path) == true) ||
            (ActiveRomStore()?.CanOpenReadStream(path) == true);

        public static bool TryOpenReadStream(string path, out Stream stream)
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.TryOpenReadStream(path, out stream))
                return true;
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.TryOpenReadStream(path, out stream))
                return true;
            stream = null;
            return false;
        }

        // Scoped supplement for player-provided resources absent from the installed LPK.
        // Lookups are relative logical IDs. Nothing is extracted into the main store.
        public sealed class Supplement : IDisposable
        {
            private const int MaxEntryBytes = 16 * 1024 * 1024;
            private readonly System.IO.Compression.ZipArchive archive;

            public Supplement(string path)
            {
                archive = System.IO.Compression.ZipFile.OpenRead(path);
            }

            public byte[] LoadBytes(string path)
            {
                var entry = archive.GetEntry(path);
                if (entry == null) return null;
                if (entry.Length <= 0 || entry.Length > MaxEntryBytes)
                    throw new InvalidDataException("Invalid entry size for " + path);

                var bytes = new byte[(int)entry.Length];
                using (var stream = entry.Open())
                {
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int count = stream.Read(bytes, offset, bytes.Length - offset);
                        if (count == 0) throw new InvalidDataException("Incomplete entry " + path);
                        offset += count;
                    }
                    if (stream.ReadByte() != -1) throw new InvalidDataException("Invalid entry length for " + path);
                }

                return bytes;
            }

            public void Dispose() => archive.Dispose();
        }

        public static byte[] LoadBytes(string path) =>
            TryLoadBytes(path, out var bytes) ? bytes : null;

        public static bool TryLoadBytes(string path, out byte[] bytes)
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.TryReadBytes(path, out bytes))
                return true;
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.TryReadBytes(path, out bytes))
                return true;
            var textAsset = Load<TextAsset>(path);
            if (textAsset != null)
            {
                bytes = textAsset.bytes;
                return true;
            }
            bytes = null;
            return false;
        }

        public static T[] LoadAll<T>(string path) where T : Object
        {
            var loose = ActiveLooseExtraStore();
            var activeRom = ActiveRomStore();
            if (loose != null || assets != null || activeRom != null)
            {
                if (assets != null && assets.TryGetValue(path, out var entry))
                    return ResolveBundle(entry.bundle).LoadAssetWithSubAssets<T>(entry.address);
                var results = new List<T>();
                if (loose != null)
                    results.AddRange(loose.LoadAll<T>(path));
                if (assets != null)
                {
                    results.AddRange(assets.Values
                        .Where(a => a.resource.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal))
                        .SelectMany(a => ResolveBundle(a.bundle).LoadAssetWithSubAssets<T>(a.address)));
                }
                if (activeRom != null)
                    results.AddRange(activeRom.LoadAll<T>(path));
                results.AddRange(Resources.LoadAll<T>(path));
                return results.Distinct().ToArray();
            }
#if UNITY_EDITOR
            var editorPath = EditorPath(path);
            if (editorPath != null)
                return UnityEditor.AssetDatabase.LoadAllAssetsAtPath(editorPath).OfType<T>().ToArray();
            var folder = "Assets/LovePlusContent/" + path;
            if (Directory.Exists(folder))
                return UnityEditor.AssetDatabase.FindAssets("", new[] { folder })
                    .Select(UnityEditor.AssetDatabase.GUIDToAssetPath)
                    .Where(p => !Directory.Exists(p))
                    .SelectMany(UnityEditor.AssetDatabase.LoadAllAssetsAtPath).OfType<T>().ToArray();
#endif
            return Resources.LoadAll<T>(path);
        }

        public static LovePlusResourceRequest LoadAsync<T>(string path) where T : Object
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.Contains(path))
            {
                var looseRequest = loose.LoadAsync<T>(path);
                if (looseRequest != null) return looseRequest;
            }
            if (assets != null && assets.TryGetValue(path, out var entry))
            {
                var request = ResolveBundle(entry.bundle).LoadAssetAsync<T>(entry.address);
                return new LovePlusResourceRequest(request, () => request.asset);
            }
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.Contains(path))
            {
                var romRequest = activeRom.LoadAsync<T>(path);
                if (romRequest != null) return romRequest;
            }
#if UNITY_EDITOR
            var value = Load<T>(path);
            return new LovePlusResourceRequest(null, () => value);
#else
            var embedded = Resources.LoadAsync<T>(path);
            return new LovePlusResourceRequest(embedded, () => embedded.asset);
#endif
        }

        public static bool IsBundled(string path) => assets?.ContainsKey(path) == true;
        public static bool IsRomDirect(string path) => ActiveRomStore()?.Contains(path) == true;
        public static bool IsLooseExtra(string path) => ActiveLooseExtraStore()?.Contains(path) == true;
        public static IReadOnlyList<string> LooseFontResources() =>
            ActiveLooseExtraStore()?.GetFontResources() ?? Array.Empty<string>();
        public static bool IsExternalAvailable(string path) =>
            IsLooseExtra(path) || IsBundled(path) || IsRomDirect(path);

        public static string StreamingPath(string relative)
        {
            if (MountedRoot != null)
                return LovePlusOfflineContent.SafeCombine(RomRoot ?? MountedRoot,
                    (relative.StartsWith("LovePlusAudio/", StringComparison.Ordinal) ? "audio/streaming/" : "streaming/") + relative);
#if UNITY_EDITOR
            var editorSub = relative.StartsWith("LovePlusAudio/", StringComparison.Ordinal) ? "audio/streaming" : "streaming";
            var editorRomRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource/rom"));
            if (Directory.Exists(editorRomRoot))
                return Path.GetFullPath(Path.Combine(editorRomRoot, editorSub, relative));
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../resource", editorSub, relative));
#else
            return Application.streamingAssetsPath.TrimEnd('/', '\\') + "/" + relative;
#endif
        }

#if UNITY_EDITOR
        private static Dictionary<string, string> editorPaths;
        private static string EditorPath(string path)
        {
            if (editorPaths == null)
            {
                editorPaths = new Dictionary<string, string>(StringComparer.Ordinal);
                const string prefix = "Assets/LovePlusContent/";
                foreach (var candidate in UnityEditor.AssetDatabase.GetAllAssetPaths())
                {
                    if (!candidate.StartsWith(prefix, StringComparison.Ordinal) || Directory.Exists(candidate)) continue;
                    var relative = candidate.Substring(prefix.Length);
                    var key = relative.Substring(0, relative.Length - Path.GetExtension(relative).Length);
                    if (!editorPaths.ContainsKey(key)) editorPaths.Add(key, candidate);
                }
            }
            return editorPaths.TryGetValue(path, out var value) ? value : null;
        }
#endif
    }
}
