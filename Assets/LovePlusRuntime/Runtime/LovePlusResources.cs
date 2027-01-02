using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LovePlus.Diagnostics;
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
    public static partial class LovePlusResources
    {
        private static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>();
        private static readonly Dictionary<string, string> deferredBundlePaths = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly List<string> deferredRomGltfs = new List<string>();
        private static Dictionary<string, LovePlusUnityAsset> assets;
        private static LovePlusRomDirectStore romStore;
        private static LovePlusLooseExtraStore looseExtraStore;
        private static LovePlusRomRawTailStore rawTailStore;
        private static bool rawTailStoreAttempted;
#if UNITY_EDITOR
        private static LovePlusLooseExtraStore editorLooseExtraStore;
        private static bool editorLooseExtraAttempted;
        private static LovePlusRomDirectStore editorRomStore;
        private static bool editorRomStoreAttempted;
        private static LovePlusRomRawTailStore editorRawTailStore;
        private static bool editorRawTailStoreAttempted;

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

        private static LovePlusRomRawTailStore ActiveRawTailStore()
        {
            if (rawTailStore != null) return rawTailStore;
            if (MountedRoot != null)
            {
                if (!rawTailStoreAttempted)
                {
                    rawTailStoreAttempted = true;
                    rawTailStore = LovePlusRomRawTailStore.TryMount(MountedRoot);
                }
                return rawTailStore;
            }
            if (!editorRawTailStoreAttempted)
            {
                editorRawTailStoreAttempted = true;
                var resourceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../resource"));
                editorRawTailStore = LovePlusRomRawTailStore.TryMount(resourceRoot);
            }
            return editorRawTailStore;
        }
#else
        private static LovePlusLooseExtraStore ActiveLooseExtraStore() => looseExtraStore;
        private static LovePlusRomDirectStore ActiveRomStore() => romStore;
        private static LovePlusRomRawTailStore ActiveRawTailStore()
        {
            if (rawTailStore != null) return rawTailStore;
            if (MountedRoot != null && !rawTailStoreAttempted)
            {
                rawTailStoreAttempted = true;
                rawTailStore = LovePlusRomRawTailStore.TryMount(MountedRoot);
            }
            return rawTailStore;
        }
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
        // Mounts change on the main thread. Background readers may observe invalidation.
        private static volatile int mountGeneration;
        public static int MountGeneration => mountGeneration;
        public static event Action Unmounted;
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

        public static bool HasRawRomArchive => ActiveRawTailStore() != null;

        public static bool HasRawRomAsset(string key) =>
            ActiveRawTailStore()?.Contains(key) == true;

        public static bool TryReadRawRomBytes(string key, out byte[] bytes)
        {
            var tail = ActiveRawTailStore();
            if (tail != null && tail.TryReadBytes(key, out bytes))
                return true;
            bytes = null;
            return false;
        }

        public static byte[] ReadRawRomBytes(string key) =>
            TryReadRawRomBytes(key, out var bytes) ? bytes : null;

        public static IReadOnlyList<string> ListRawRomKeys(string prefix = null) =>
            ActiveRawTailStore()?.ListKeys(prefix) ?? Array.Empty<string>();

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
            LovePlusRomDirectStore.CaptureTemporaryCachePathSafe();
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
                mountGeneration++;
                Environment.SetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT", RomRoot);
                success = true;
                LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/mount-publish");
                LovePlusDiagnosticLogger.Info(
                    "RES",
                    $"资源库挂载完成: generation={MountGeneration} | hasRom={romStore != null} | hasLooseExtra={looseExtraStore != null} | bootBundles={bundles.Count} | deferredBundles={deferredBundlePaths.Count} | deferredGltfs={deferredRomGltfs.Count}");
            }
            finally
            {
                if (!success)
                {
                    LovePlusDiagnosticLogger.Error("RES", $"资源库挂载失败: root={root}");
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
            rawTailStore?.TrimCaches();
#if UNITY_EDITOR
            editorLooseExtraStore?.TrimCaches();
            editorRomStore?.TrimCaches();
            editorRawTailStore?.TrimCaches();
#endif
            romStore?.TrimCaches();
        }

        /// <summary>
        /// Releases all mounted content stores, AssetBundles, and scenario caches prior to a
        /// full startup-scene reload (e.g. right after applying an in-app resource patch).
        /// </summary>
        public static void UnmountForReload()
        {
            LovePlusDiagnosticLogger.Info("RES", "执行 UnmountForReload (释放已挂载资源准备重载)");
            var previousRoot = MountedRoot;
            UnmountForTests();
            LovePlusRomDirectStore.InvalidateFastMountSnapshots(previousRoot);
            LovePlus.Models.LovePlusEmbeddedNativeMaterials.ClearPreparedTextures();
            LovePlus.Models.LovePlusFashionTextureLibrary.ClearSharedCache();
            LovePlus.Models.LovePlusModelDebugLibrary.ClearSharedCache();
            string fallbackSbinirRoot = null;
            try { fallbackSbinirRoot = Path.Combine(UnityEngine.Application.temporaryCachePath, "loveplus-sbinir-v1"); }
            catch { }
            LovePlus.Scenario.LovePlusScenarioContentCache.ClearBinaryDiskCache(fallbackSbinirRoot);
        }

        public static void UnmountForTests()
        {
            looseExtraStore?.Dispose();
            looseExtraStore = null;
            rawTailStore?.Dispose();
            rawTailStore = null;
            rawTailStoreAttempted = false;
#if UNITY_EDITOR
            editorLooseExtraStore?.Dispose();
            editorLooseExtraStore = null;
            editorLooseExtraAttempted = false;
            editorRomStore?.Dispose();
            editorRomStore = null;
            editorRomStoreAttempted = false;
            editorRawTailStore?.Dispose();
            editorRawTailStore = null;
            editorRawTailStoreAttempted = false;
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
            mountGeneration++;
            var handlers = Unmounted;
            if (handlers != null)
            {
                foreach (var handler in handlers.GetInvocationList())
                {
                    try { ((Action)handler)(); }
                    catch (Exception ex) { Debug.LogWarning("LOVEPLUS_RESOURCE_UNMOUNT_HANDLER: " + ex.Message); }
                }
            }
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

        public static bool PrepareReadStream(string path)
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.CanOpenReadStream(path))
                return true;
            var activeRom = ActiveRomStore();
            return activeRom != null && activeRom.PrepareReadStream(path);
        }

        public static bool InvalidateReadStreamCache(string path)
        {
            var activeRom = ActiveRomStore();
            return activeRom != null && activeRom.InvalidateReadStreamCache(path);
        }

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
        public static bool IsDirectBytes(string path) => IsLooseExtra(path) || IsRomDirect(path);

        public static bool TryGetCachedRomAudioClip(string path, out AudioClip clip)
        {
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.TryGetCachedAudioClip(path, out clip))
                return true;
            clip = null;
            return false;
        }

        public static void RegisterCachedRomAudioClip(string path, AudioClip clip) =>
            ActiveRomStore()?.RegisterCachedAudioClip(path, clip);

        public static void InvalidateRuntimeAudioCaches()
        {
            romStore?.InvalidateAudioCache();
#if UNITY_EDITOR
            editorRomStore?.InvalidateAudioCache();
#endif
        }

        public static Task<(string Name, LovePlusVorbisDecoder.NativeDecodedPcm Pcm)> DecodeRomVorbisToNativePcmAsync(
            string path,
            Action<IntPtr, int> postProcessNativePcm = null)
        {
            var activeRom = ActiveRomStore();
            return activeRom != null
                ? activeRom.DecodeVorbisEntryToNativePcmAsync(path, postProcessNativePcm)
                : Task.FromResult<(string, LovePlusVorbisDecoder.NativeDecodedPcm)>((null, null));
        }

        // Capture on the main thread in Load<TextAsset> order. The worker reads only
        // immutable paths/pack metadata. Callers must check MountGeneration again
        // before publishing decoded data and fall back to Load on failure.
        internal static bool TryCaptureDirectTextReader(string path, out Func<string> reader)
        {
            reader = null;
            if (string.IsNullOrEmpty(path)) return false;
            var generation = MountGeneration;
            var read = ActiveLooseExtraStore()?.CaptureTextReader(path);
            if (read == null && !IsBundled(path))
                read = ActiveRomStore()?.CaptureTextReader(path);
            if (read == null) return false;

            reader = () =>
            {
                if (generation != MountGeneration) return null;
                try
                {
                    var text = read();
                    return generation == MountGeneration ? text : null;
                }
                catch (IOException) when (generation != MountGeneration)
                {
                    // A patch may replace a file while the old read is in flight.
                    return null;
                }
            };
            return true;
        }

        // Thread-safe raw file/pack byte read that never touches UnityEngine.Object APIs,
        // allowing startup catalog preparation to run off the Unity main thread.
        public static bool TryReadDirectBytes(string path, out byte[] bytes)
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null && loose.TryReadBytes(path, out bytes))
                return true;
            var activeRom = ActiveRomStore();
            if (activeRom != null && activeRom.TryReadBytes(path, out bytes))
                return true;
            bytes = null;
            return false;
        }
        public static IReadOnlyList<string> LooseFontResources() =>
            ActiveLooseExtraStore()?.GetFontResources() ?? Array.Empty<string>();

        public static System.Threading.Tasks.Task PrefetchLooseTextureBytesAsync(params string[] prefixes) =>
            ActiveLooseExtraStore()?.PrefetchTextureBytesAsync(prefixes, null) ?? System.Threading.Tasks.Task.CompletedTask;

        public static System.Threading.Tasks.Task PrefetchLooseTextureBytesAsync(
            IReadOnlyList<string> prefixes,
            Func<string, bool> include) =>
            ActiveLooseExtraStore()?.PrefetchTextureBytesAsync(prefixes, include) ?? System.Threading.Tasks.Task.CompletedTask;

        public static void ClearPrefetchedLooseTextureBytes() =>
            ActiveLooseExtraStore()?.ClearPrefetchedBytes();

        public static bool TryGetLooseExtraDiagnostics(out LovePlusLooseExtraStore.DiagnosticsSnapshot snapshot)
        {
            var loose = ActiveLooseExtraStore();
            if (loose != null)
            {
                snapshot = loose.GetDiagnosticsSnapshot();
                return true;
            }
            snapshot = default;
            return false;
        }

        // Incrementally pre-decodes loose HD direct-redraw sprites across frames so
        // creating UI screens never bursts dozens of PNG + mipmap decodes in one frame.
        public static System.Collections.IEnumerator PrewarmLooseSpritesCoroutine(
            string prefix,
            System.Diagnostics.Stopwatch budget,
            long maxFrameMs = 10,
            Func<long> dynamicBudgetMs = null) =>
            PrewarmLooseSpritesCoroutine(prefix, budget, maxFrameMs, dynamicBudgetMs, null);

        public static System.Collections.IEnumerator PrewarmLooseSpritesCoroutine(
            string prefix,
            System.Diagnostics.Stopwatch budget,
            long maxFrameMs,
            Func<long> dynamicBudgetMs,
            Func<string, bool> include)
        {
            var loose = ActiveLooseExtraStore();
            if (loose == null || string.IsNullOrEmpty(prefix)) yield break;
            var resources = loose.GetTextureResourcesWithPrefix(prefix);
            for (var i = 0; i < resources.Count; i++)
            {
                var id = resources[i];
                if (include != null && !include(id))
                {
                    loose.NotePrewarmCandidate(included: false);
                    continue;
                }
                loose.NotePrewarmCandidate(included: true);
                var limitMs = dynamicBudgetMs?.Invoke() ?? maxFrameMs;
                if (budget != null && budget.ElapsedMilliseconds >= limitMs)
                {
                    yield return null;
                    budget.Restart();
                }
                Load<Sprite>(id);
            }
        }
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
