using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using LovePlus.Models;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LovePlus.Content
{
    [Serializable]
    public sealed class LovePlusRomIndex
    {
        public const string Schema = "loveplus-rom-index-v1";
        public string schema;
        public LovePlusRomPack[] packs = Array.Empty<LovePlusRomPack>();
        public LovePlusRomEntry[] entries = Array.Empty<LovePlusRomEntry>();
    }

    [Serializable]
    public sealed class LovePlusRomPack
    {
        public string path;
        public long size;
        public string sha256;
    }

    [Serializable]
    public sealed class LovePlusRomEntry
    {
        public string resource;
        public string path;
        public string pack;
        public long offset;
        public long length;
        public string compression;
        public long uncompressedLength;
        public string kind;
        public string format;
        public string filterMode;
        public string wrapMode;
        public float pixelsPerUnit;
    }

    /// <summary>Read-only runtime loader for original 3DS ROM assets stored outside Unity AssetBundles
    /// (loose files under MountedRoot/rom/ or packed inside read-only .lpar shards).</summary>
    public sealed class LovePlusRomDirectStore : IDisposable
    {
        public const string IndexRelativePath = "rom/rom-index.json";

        private const int MaxTextureCacheEntries = 256;
        private const long MaxTextureCacheBytes = 48L * 1024L * 1024L;
        private const int MaxAudioCacheEntries = 32;
        private const int MaxTextCacheEntries = 32;
        private const long MaxRawBytesCacheBytes = 16L * 1024L * 1024L;
        private const int StreamDecompressBufferBytes = 64 * 1024;
        private const string StreamCacheFolderName = "loveplus-rom-stream-cache";

        private static string cachedTemporaryCachePath;
        public static string StreamCacheRootOverrideForTests;

        private readonly string root;
        private readonly Dictionary<string, LovePlusRomEntry> entries;
        private readonly Dictionary<string, string> packPaths;
        private readonly Dictionary<string, string> packFingerprints;
        private readonly object streamCacheLock = new object();
        private readonly Dictionary<string, byte[]> rawBytesCache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly LinkedList<string> rawBytesLru = new LinkedList<string>();
        private readonly Dictionary<string, LinkedListNode<string>> rawBytesLruNodes = new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
        private long cachedRawBytes;
        private readonly Dictionary<string, Texture2D> textureCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly LinkedList<string> textureLru = new LinkedList<string>();
        private readonly Dictionary<string, (LinkedListNode<string> Node, long Bytes)> textureLruNodes =
            new Dictionary<string, (LinkedListNode<string>, long)>(StringComparer.Ordinal);
        private long cachedTextureBytes;
        private readonly Dictionary<string, Sprite> spriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, TextAsset> textCache = new Dictionary<string, TextAsset>(StringComparer.Ordinal);
        private readonly LinkedList<string> textLru = new LinkedList<string>();
        private readonly Dictionary<string, LinkedListNode<string>> textLruNodes = new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, AudioClip> audioCache = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private readonly LinkedList<string> audioLru = new LinkedList<string>();
        private readonly Dictionary<string, LinkedListNode<string>> audioLruNodes = new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
        private int audioCacheGeneration;
        private readonly Dictionary<string, GameObject> prefabCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, AnimationClip[]> animationClipCache = new Dictionary<string, AnimationClip[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, Task<Object>> inFlightPrefabs = new Dictionary<string, Task<Object>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Task<Object>> inFlightAudio = new Dictionary<string, Task<Object>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Task<byte[]>> inFlightBytes = new Dictionary<string, Task<byte[]>>(StringComparer.Ordinal);
        private readonly List<GltfImport> gltfImporters = new List<GltfImport>();
        private GameObject prefabContainer;
        private bool disposed;

        private LovePlusRomDirectStore(
            string root,
            Dictionary<string, LovePlusRomEntry> entries,
            Dictionary<string, string> packPaths,
            Dictionary<string, string> packFingerprints)
        {
            this.root = root;
            this.entries = entries;
            this.packPaths = packPaths;
            this.packFingerprints = packFingerprints;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void CaptureTemporaryCachePathSafe()
        {
            if (!string.IsNullOrEmpty(cachedTemporaryCachePath)) return;
            try
            {
                var path = Application.temporaryCachePath;
                if (!string.IsNullOrWhiteSpace(path))
                    cachedTemporaryCachePath = path;
            }
            catch
            {
                // Ignored when invoked from a worker thread before main-thread init.
            }
        }

        internal static string ResolveFastMountCacheFilePath(string prefix, string normalizedTargetRoot)
        {
            var baseCache = !string.IsNullOrWhiteSpace(StreamCacheRootOverrideForTests)
                ? StreamCacheRootOverrideForTests
                : cachedTemporaryCachePath;
            if (string.IsNullOrWhiteSpace(baseCache) || string.IsNullOrWhiteSpace(normalizedTargetRoot))
                return null;
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalizedTargetRoot));
            var sb = new StringBuilder(32);
            for (var i = 0; i < 16; i++)
                sb.Append(hash[i].ToString("x2"));
            return Path.Combine(baseCache, "loveplus-fast-mount-v1", prefix + "-" + sb + ".bin");
        }

        public static void InvalidateFastMountSnapshots(string targetRoot)
        {
            if (string.IsNullOrWhiteSpace(targetRoot)) return;
            CaptureTemporaryCachePathSafe();
            string fullRoot;
            try { fullRoot = Path.GetFullPath(targetRoot); }
            catch { return; }

            var candidateRoots = new[] { fullRoot, Path.Combine(fullRoot, "rom") };
            var prefixes = new[] { "rom-scan", "rom-index", "loose-extra" };
            foreach (var candidate in candidateRoots)
            {
                foreach (var prefix in prefixes)
                {
                    var cacheFile = ResolveFastMountCacheFilePath(prefix, candidate);
                    if (!string.IsNullOrEmpty(cacheFile) && File.Exists(cacheFile))
                    {
                        try { File.Delete(cacheFile); } catch { }
                    }
                }
            }
        }

        public int EntryCount => entries.Count;

        public IEnumerable<string> GltfResources =>
            entries.Values.Where(e => e.kind == "gltf").Select(e => e.resource);

        public bool Contains(string resource) =>
            !string.IsNullOrEmpty(resource) && entries.ContainsKey(resource);

        internal Func<string> CaptureTextReader(string resource)
        {
            if (disposed || !entries.TryGetValue(resource, out var entry) || entry.kind != "text")
                return null;
            // ReadEntryBytes only uses immutable mount metadata and opens its own streams.
            return () => Encoding.UTF8.GetString(ReadEntryBytes(entry));
        }

        public static void ValidateIndexFiles(string root)
        {
            using var validated = TryMount(root);
            if (validated == null)
                throw new InvalidDataException("ROM direct resource index is missing: " + IndexRelativePath);
        }

        public static LovePlusRomDirectStore TryMount(string root) =>
            TryMount(root, allowStartupSnapshotCache: false);

        public static LovePlusRomDirectStore TryMount(string root, bool allowStartupSnapshotCache)
        {
            var indexPath = LovePlusOfflineContent.SafeCombine(root, IndexRelativePath);
            var indexInfo = new FileInfo(indexPath);
            if (!indexInfo.Exists) return null;
            CaptureTemporaryCachePathSafe();
            var normalizedRoot = Path.GetFullPath(root);
            var snapshotPath = allowStartupSnapshotCache
                ? ResolveFastMountCacheFilePath("rom-index", normalizedRoot)
                : null;
            if (snapshotPath != null &&
                TryReadRomMountSnapshot(snapshotPath, normalizedRoot, indexInfo.Length, indexInfo.LastWriteTimeUtc.Ticks, out var cachedMount))
            {
                return cachedMount;
            }

            var index = JsonConvert.DeserializeObject<LovePlusRomIndex>(File.ReadAllText(indexPath, Encoding.UTF8));
            if (index == null || index.schema != LovePlusRomIndex.Schema || index.entries == null)
                throw new InvalidDataException("ROM direct resource index is missing or incompatible.");
            var packs = new Dictionary<string, string>(StringComparer.Ordinal);
            var packSizes = new Dictionary<string, long>(StringComparer.Ordinal);
            var packMtimes = new Dictionary<string, long>(StringComparer.Ordinal);
            var fingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pack in index.packs ?? Array.Empty<LovePlusRomPack>())
            {
                if (pack == null || string.IsNullOrWhiteSpace(pack.path))
                    throw new InvalidDataException("ROM index contains an empty pack path.");
                if (packs.ContainsKey(pack.path))
                    throw new InvalidDataException("Duplicate ROM pack: " + pack.path);
                var full = LovePlusOfflineContent.SafeCombine(root, pack.path);
                var packInfo = new FileInfo(full);
                if (!packInfo.Exists || packInfo.Length != pack.size)
                    throw new InvalidDataException("Missing or incomplete ROM pack: " + pack.path);
                var mtimeTicks = packInfo.LastWriteTimeUtc.Ticks;
                packs.Add(pack.path, full);
                packSizes.Add(pack.path, pack.size);
                packMtimes.Add(pack.path, mtimeTicks);
                fingerprints.Add(pack.path, !string.IsNullOrWhiteSpace(pack.sha256)
                    ? pack.sha256
                    : $"{pack.size}:{mtimeTicks}");
            }
            var looseDirs = allowStartupSnapshotCache ? new HashSet<string>(StringComparer.Ordinal) : null;
            var lookup = new Dictionary<string, LovePlusRomEntry>(index.entries.Length, StringComparer.Ordinal);
            foreach (var entry in index.entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.resource))
                    throw new InvalidDataException("ROM index contains an invalid entry.");
                if (lookup.ContainsKey(entry.resource))
                    throw new InvalidDataException("Duplicate ROM logical resource ID: " + entry.resource);
                var hasLoose = !string.IsNullOrWhiteSpace(entry.path);
                var hasPack = !string.IsNullOrWhiteSpace(entry.pack);
                if (hasLoose == hasPack)
                    throw new InvalidDataException("ROM entry must specify either path or pack: " + entry.resource);
                if (hasPack)
                {
                    if (!packSizes.TryGetValue(entry.pack, out var packLength))
                        throw new InvalidDataException("ROM entry references unknown pack: " + entry.pack);
                    if (entry.offset < 0 || entry.length < 0 || entry.offset > packLength || entry.length > packLength - entry.offset)
                        throw new InvalidDataException("ROM packed entry range is invalid: " + entry.resource);
                }
                else
                {
                    var fullLoose = LovePlusOfflineContent.SafeCombine(root, entry.path);
                    if (!File.Exists(fullLoose))
                        throw new InvalidDataException("Missing loose ROM resource: " + entry.path);
                    var dir = Path.GetDirectoryName(fullLoose);
                    if (!string.IsNullOrEmpty(dir))
                        looseDirs?.Add(dir);
                }
                if (!string.IsNullOrEmpty(entry.compression) &&
                    entry.compression != "none" && entry.compression != "deflate" && entry.compression != "gzip")
                    throw new InvalidDataException("Unsupported ROM entry compression: " + entry.compression);
                lookup.Add(entry.resource, entry);
            }
            if (snapshotPath != null)
            {
                TryWriteRomMountSnapshot(
                    snapshotPath,
                    indexInfo.Length,
                    indexInfo.LastWriteTimeUtc.Ticks,
                    index.packs ?? Array.Empty<LovePlusRomPack>(),
                    packMtimes,
                    looseDirs,
                    index.entries);
            }
            return new LovePlusRomDirectStore(root, lookup, packs, fingerprints);
        }

        private const uint RomMountSnapshotMagic = 0x314D524Cu; // "LRM1"

        private static bool TryReadRomMountSnapshot(
            string snapshotPath,
            string root,
            long expectedIndexLength,
            long expectedIndexMtimeTicks,
            out LovePlusRomDirectStore store)
        {
            store = null;
            try
            {
                if (!File.Exists(snapshotPath)) return false;
                using var fs = new FileStream(snapshotPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                using var br = new BinaryReader(fs, Encoding.UTF8);
                if (br.ReadUInt32() != RomMountSnapshotMagic) return false;
                if (br.ReadInt64() != expectedIndexLength || br.ReadInt64() != expectedIndexMtimeTicks)
                    return false;

                var packCount = br.ReadInt32();
                if (packCount < 0 || packCount > 4096) return false;
                var packs = new Dictionary<string, string>(packCount, StringComparer.Ordinal);
                var fingerprints = new Dictionary<string, string>(packCount, StringComparer.Ordinal);
                for (var i = 0; i < packCount; i++)
                {
                    var relPath = br.ReadString();
                    var expectedSize = br.ReadInt64();
                    var expectedMtime = br.ReadInt64();
                    var sha256 = br.ReadString();
                    var full = LovePlusOfflineContent.SafeCombine(root, relPath);
                    var info = new FileInfo(full);
                    if (!info.Exists || info.Length != expectedSize || info.LastWriteTimeUtc.Ticks != expectedMtime)
                        return false;
                    packs.Add(relPath, full);
                    fingerprints.Add(relPath, !string.IsNullOrEmpty(sha256) ? sha256 : $"{expectedSize}:{expectedMtime}");
                }

                var looseDirCount = br.ReadInt32();
                if (looseDirCount < 0 || looseDirCount > 65536) return false;
                for (var i = 0; i < looseDirCount; i++)
                {
                    var dirPath = br.ReadString();
                    var expectedDirMtime = br.ReadInt64();
                    if (!Directory.Exists(dirPath) || Directory.GetLastWriteTimeUtc(dirPath).Ticks != expectedDirMtime)
                        return false;
                }

                var entryCount = br.ReadInt32();
                if (entryCount < 0 || entryCount > 2_000_000) return false;
                var lookup = new Dictionary<string, LovePlusRomEntry>(entryCount, StringComparer.Ordinal);
                for (var i = 0; i < entryCount; i++)
                {
                    var e = new LovePlusRomEntry
                    {
                        resource = br.ReadString(),
                        kind = EmptyToNull(br.ReadString()),
                        path = EmptyToNull(br.ReadString()),
                        pack = EmptyToNull(br.ReadString()),
                        offset = br.ReadInt64(),
                        length = br.ReadInt64(),
                        compression = EmptyToNull(br.ReadString()),
                        uncompressedLength = br.ReadInt64(),
                        format = EmptyToNull(br.ReadString()),
                        filterMode = EmptyToNull(br.ReadString()),
                        wrapMode = EmptyToNull(br.ReadString()),
                        pixelsPerUnit = br.ReadSingle(),
                    };
                    lookup[e.resource] = e;
                }
                store = new LovePlusRomDirectStore(root, lookup, packs, fingerprints);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string EmptyToNull(string s) => string.IsNullOrEmpty(s) ? null : s;

        private static void TryWriteRomMountSnapshot(
            string snapshotPath,
            long indexLength,
            long indexMtimeTicks,
            LovePlusRomPack[] packs,
            Dictionary<string, long> packMtimes,
            HashSet<string> looseDirs,
            LovePlusRomEntry[] entries)
        {
            try
            {
                var dir = Path.GetDirectoryName(snapshotPath);
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                var tmpPath = snapshotPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var sortedDirs = looseDirs != null ? new List<string>(looseDirs) : new List<string>();
                sortedDirs.Sort(StringComparer.Ordinal);
                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8))
                {
                    bw.Write(RomMountSnapshotMagic);
                    bw.Write(indexLength);
                    bw.Write(indexMtimeTicks);
                    bw.Write(packs.Length);
                    for (var i = 0; i < packs.Length; i++)
                    {
                        var p = packs[i];
                        bw.Write(p.path ?? string.Empty);
                        bw.Write(p.size);
                        bw.Write(packMtimes.TryGetValue(p.path, out var mt) ? mt : 0L);
                        bw.Write(p.sha256 ?? string.Empty);
                    }
                    bw.Write(sortedDirs.Count);
                    for (var i = 0; i < sortedDirs.Count; i++)
                    {
                        var d = sortedDirs[i];
                        bw.Write(d);
                        bw.Write(Directory.Exists(d) ? Directory.GetLastWriteTimeUtc(d).Ticks : 0L);
                    }
                    bw.Write(entries.Length);
                    for (var i = 0; i < entries.Length; i++)
                    {
                        var e = entries[i];
                        bw.Write(e.resource ?? string.Empty);
                        bw.Write(e.kind ?? string.Empty);
                        bw.Write(e.path ?? string.Empty);
                        bw.Write(e.pack ?? string.Empty);
                        bw.Write(e.offset);
                        bw.Write(e.length);
                        bw.Write(e.compression ?? string.Empty);
                        bw.Write(e.uncompressedLength);
                        bw.Write(e.format ?? string.Empty);
                        bw.Write(e.filterMode ?? string.Empty);
                        bw.Write(e.wrapMode ?? string.Empty);
                        bw.Write(e.pixelsPerUnit);
                    }
                }
                if (File.Exists(snapshotPath)) File.Delete(snapshotPath);
                File.Move(tmpPath, snapshotPath);
            }
            catch
            {
            }
        }

        public bool CanOpenReadStream(string resource)
        {
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return false;
            return string.IsNullOrEmpty(entry.compression) ||
                   entry.compression == "none" ||
                   entry.compression == "deflate" ||
                   entry.compression == "gzip";
        }

        /// <summary>
        /// Ensures a seekable read stream can be opened immediately (for compressed entries,
        /// materializes the decompressed cache file on disk using a small streaming buffer).
        /// Safe to call from a background thread after main-thread initialization.
        /// </summary>
        public bool PrepareReadStream(string resource)
        {
            if (!TryOpenReadStream(resource, out var stream))
                return false;
            stream.Dispose();
            return true;
        }

        /// <summary>
        /// Deletes the on-disk stream cache file for a compressed entry so the next open
        /// re-decompresses cleanly from the authoritative ROM pack.
        /// </summary>
        public bool InvalidateReadStreamCache(string resource)
        {
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return false;
            if (string.IsNullOrEmpty(entry.compression) || entry.compression == "none")
                return false;
            lock (streamCacheLock)
            {
                var cacheDir = ResolveStreamCacheDirectory();
                if (string.IsNullOrEmpty(cacheDir)) return false;
                var cachePath = BuildStreamCachePath(cacheDir, entry, out _);
                if (!File.Exists(cachePath)) return false;
                try
                {
                    File.Delete(cachePath);
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Opens a bounded seekable read-only FileStream directly over an uncompressed ROM entry
        /// (loose or packed inside .lpar), or streams a compressed entry to an on-disk cache file
        /// with a 64 KiB buffer so multi-hundred-megabyte archives (e.g. NativeMotions) never spike
        /// the managed heap or trigger iOS/Android OOMs.
        /// </summary>
        public bool TryOpenReadStream(string resource, out Stream stream)
        {
            stream = null;
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return false;
            if (string.IsNullOrEmpty(entry.compression) || entry.compression == "none")
            {
                stream = OpenRawEntryStream(entry);
                return true;
            }
            if (!TryMaterializeCompressedStreamCache(entry, out var cachePath))
                return false;
            try
            {
                stream = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[LovePlusRomDirectStore] Failed to open cached stream for {entry.resource}: {error.Message}");
                return false;
            }
        }

        private Stream OpenRawEntryStream(LovePlusRomEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.pack))
            {
                var fullPack = packPaths[entry.pack];
                var file = new FileStream(fullPack, FileMode.Open, FileAccess.Read, FileShare.Read);
                return new BoundedReadOnlyStream(file, entry.offset, entry.length);
            }
            var fullPath = LovePlusOfflineContent.SafeCombine(root, entry.path);
            return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        private bool TryMaterializeCompressedStreamCache(LovePlusRomEntry entry, out string cachePath)
        {
            cachePath = null;
            lock (streamCacheLock)
            {
                if (disposed) return false;
                var cacheDir = ResolveStreamCacheDirectory();
                if (string.IsNullOrEmpty(cacheDir)) return false;
                cachePath = BuildStreamCachePath(cacheDir, entry, out var resourcePrefix);
                if (IsValidStreamCacheFile(cachePath, entry))
                    return true;

                string tempPath = null;
                try
                {
                    Directory.CreateDirectory(cacheDir);
                    tempPath = Path.Combine(cacheDir, $"{resourcePrefix}_{Guid.NewGuid():N}.tmp");
                    long totalWritten = 0;
                    using (var rawStream = OpenRawEntryStream(entry))
                    using (var decompressor = CreateDecompressionStream(rawStream, entry.compression))
                    using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, StreamDecompressBufferBytes))
                    {
                        var buffer = new byte[StreamDecompressBufferBytes];
                        int read;
                        while ((read = decompressor.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            output.Write(buffer, 0, read);
                            totalWritten += read;
                        }
                        output.Flush();
                    }

                    if (totalWritten <= 0 || (entry.uncompressedLength > 0 && totalWritten != entry.uncompressedLength))
                        throw new InvalidDataException(
                            $"Streamed cache length mismatch for {entry.resource}: {totalWritten} != {entry.uncompressedLength}");

                    CommitStreamCacheFile(tempPath, cachePath, entry);
                    tempPath = null;
                    PruneStaleStreamCacheFiles(cacheDir, resourcePrefix, cachePath);
                    return true;
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"[LovePlusRomDirectStore] Streaming cache fallback for {entry.resource}: {error.Message}");
                    cachePath = null;
                    return false;
                }
                finally
                {
                    if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
                    {
                        try { File.Delete(tempPath); } catch { }
                    }
                }
            }
        }

        private static void CommitStreamCacheFile(string tempPath, string cachePath, LovePlusRomEntry entry)
        {
            if (File.Exists(cachePath))
            {
                if (IsValidStreamCacheFile(cachePath, entry))
                {
                    File.Delete(tempPath);
                    return;
                }
                try { File.Delete(cachePath); } catch { }
            }
            try
            {
                File.Move(tempPath, cachePath);
            }
            catch (IOException) when (IsValidStreamCacheFile(cachePath, entry))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }

        private static void PruneStaleStreamCacheFiles(string cacheDir, string resourcePrefix, string activePath)
        {
            try
            {
                var fullActive = Path.GetFullPath(activePath);
                foreach (var file in Directory.GetFiles(cacheDir, resourcePrefix + "_*"))
                {
                    if (string.Equals(Path.GetFullPath(file), fullActive, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try { File.Delete(file); } catch { }
                }
            }
            catch
            {
                // Best-effort stale cache cleanup.
            }
        }

        private static bool IsValidStreamCacheFile(string cachePath, LovePlusRomEntry entry)
        {
            if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath))
                return false;
            try
            {
                var length = new FileInfo(cachePath).Length;
                return entry.uncompressedLength > 0 ? length == entry.uncompressedLength : length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveStreamCacheDirectory()
        {
            if (!string.IsNullOrWhiteSpace(StreamCacheRootOverrideForTests))
                return StreamCacheRootOverrideForTests;
            if (!string.IsNullOrWhiteSpace(cachedTemporaryCachePath))
                return Path.Combine(cachedTemporaryCachePath, StreamCacheFolderName);
            try
            {
                var tempRoot = Path.GetTempPath();
                if (!string.IsNullOrWhiteSpace(tempRoot))
                    return Path.Combine(tempRoot, StreamCacheFolderName);
            }
            catch
            {
                // Ignore temp path lookup failures.
            }
            return null;
        }

        private string BuildStreamCachePath(string cacheDir, LovePlusRomEntry entry, out string resourcePrefix)
        {
            resourcePrefix = ComputeShortSha256Hex(entry.resource, 12);
            string sourceFingerprint;
            if (!string.IsNullOrEmpty(entry.pack) && packFingerprints.TryGetValue(entry.pack, out var packFp))
            {
                sourceFingerprint = $"pack|{entry.pack}|{packFp}|{entry.offset}|{entry.length}|{entry.compression}|{entry.uncompressedLength}";
            }
            else
            {
                var fullPath = LovePlusOfflineContent.SafeCombine(root, entry.path);
                var info = new FileInfo(fullPath);
                sourceFingerprint = $"loose|{entry.path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{entry.compression}|{entry.uncompressedLength}";
            }
            var contentTag = ComputeShortSha256Hex(sourceFingerprint, 16);
            return Path.Combine(cacheDir, $"{resourcePrefix}_{contentTag}.bin");
        }

        private static string ComputeShortSha256Hex(string input, int hexChars)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(input ?? string.Empty));
            var take = Math.Min(hexChars, hash.Length * 2);
            var sb = new StringBuilder(take);
            for (var i = 0; i < hash.Length && sb.Length < take; i++)
                sb.Append(hash[i].ToString("x2"));
            return sb.Length > take ? sb.ToString(0, take) : sb.ToString();
        }

        private sealed class BoundedReadOnlyStream : Stream
        {
            private readonly Stream inner;
            private readonly long start;
            private readonly long length;
            private long position;

            public BoundedReadOnlyStream(Stream inner, long start, long length)
            {
                this.inner = inner;
                this.start = start;
                this.length = length;
                this.inner.Seek(start, SeekOrigin.Begin);
            }

            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => length;
            public override long Position
            {
                get => position;
                set => Seek(value, SeekOrigin.Begin);
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var remaining = length - position;
                if (remaining <= 0) return 0;
                var toRead = (int)Math.Min(count, remaining);
                var read = inner.Read(buffer, offset, toRead);
                position += read;
                return read;
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                long target;
                switch (origin)
                {
                    case SeekOrigin.Begin: target = offset; break;
                    case SeekOrigin.Current: target = position + offset; break;
                    case SeekOrigin.End: target = length + offset; break;
                    default: throw new ArgumentOutOfRangeException(nameof(origin));
                }
                if (target < 0 || target > length) throw new IOException("Seek out of bounded ROM entry range.");
                inner.Seek(start + target, SeekOrigin.Begin);
                position = target;
                return position;
            }

            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing) inner.Dispose();
                base.Dispose(disposing);
            }
        }

        public bool TryReadBytes(string resource, out byte[] bytes)
        {
            bytes = null;
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return false;
            lock (rawBytesCache)
            {
                if (rawBytesCache.TryGetValue(resource, out var cached))
                {
                    TouchLru(rawBytesLru, rawBytesLruNodes, resource);
                    bytes = cached;
                    return true;
                }
            }
            bytes = ReadEntryBytes(entry);
            // Cache binary tables that callers re-read frequently; skip caching huge textures/audio bytes.
            if (entry.kind == "bytes" && bytes.Length <= 4 * 1024 * 1024)
            {
                lock (rawBytesCache)
                {
                    if (!rawBytesCache.ContainsKey(resource))
                    {
                        rawBytesCache[resource] = bytes;
                        rawBytesLruNodes[resource] = rawBytesLru.AddFirst(resource);
                        cachedRawBytes += bytes.Length;
                        while (cachedRawBytes > MaxRawBytesCacheBytes && rawBytesLru.Last != null)
                        {
                            var victim = rawBytesLru.Last.Value;
                            rawBytesLru.RemoveLast();
                            rawBytesLruNodes.Remove(victim);
                            if (rawBytesCache.TryGetValue(victim, out var old))
                            {
                                cachedRawBytes -= old.Length;
                                rawBytesCache.Remove(victim);
                            }
                        }
                    }
                }
            }
            return true;
        }

        public T Load<T>(string resource) where T : Object
        {
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return null;
            return LoadEntry<T>(entry);
        }

        public T[] LoadAll<T>(string prefix) where T : Object
        {
            if (disposed || string.IsNullOrEmpty(prefix)) return Array.Empty<T>();
            if (entries.TryGetValue(prefix, out var exact))
            {
                if (typeof(T) == typeof(AnimationClip) && exact.kind == "gltf")
                {
                    return animationClipCache.TryGetValue(prefix, out var clips) && clips != null
                        ? clips.OfType<T>().ToArray()
                        : Array.Empty<T>();
                }
                var value = LoadEntry<T>(exact);
                return value != null ? new[] { value } : Array.Empty<T>();
            }
            var dirPrefix = prefix.TrimEnd('/') + "/";
            var results = new List<T>();
            foreach (var pair in entries)
            {
                if (!pair.Key.StartsWith(dirPrefix, StringComparison.Ordinal)) continue;
                var value = LoadEntry<T>(pair.Value);
                if (value != null) results.Add(value);
            }
            return results.ToArray();
        }

        public LovePlusResourceRequest LoadAsync<T>(string resource) where T : Object
        {
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry))
                return null;
            if (typeof(T) == typeof(GameObject) && entry.kind == "gltf")
            {
                if (prefabCache.TryGetValue(entry.resource, out var existing) && existing != null)
                    return new LovePlusResourceRequest(null, () => existing);
                if (!inFlightPrefabs.TryGetValue(entry.resource, out var task))
                {
                    task = LoadGameObjectAsync(entry);
                    inFlightPrefabs[entry.resource] = task;
                }
                return new LovePlusResourceRequest(task);
            }
            if ((typeof(T) == typeof(AudioClip) || typeof(T) == typeof(Object)) && entry.kind == "audio")
            {
                if (audioCache.TryGetValue(entry.resource, out var existingClip) && existingClip != null)
                {
                    TouchLru(audioLru, audioLruNodes, entry.resource);
                    return new LovePlusResourceRequest(null, () => existingClip);
                }
                if (!inFlightAudio.TryGetValue(entry.resource, out var audioTask))
                {
                    audioTask = LoadAudioClipAsync(entry);
                    inFlightAudio[entry.resource] = audioTask;
                }
                return new LovePlusResourceRequest(audioTask);
            }
            if (TryGetCachedEntry<T>(entry, out var cachedImmediate))
                return new LovePlusResourceRequest(null, () => cachedImmediate);
            if (!Application.isPlaying)
            {
                var loaded = LoadEntry<T>(entry);
                return new LovePlusResourceRequest(null, () => loaded);
            }
            return new LovePlusResourceRequest(LoadEntryFromBackgroundBytesAsync<T>(entry));
        }

        private bool TryGetCachedEntry<T>(LovePlusRomEntry entry, out T cached) where T : Object
        {
            cached = null;
            var type = typeof(T);
            if ((type == typeof(Texture2D) || type == typeof(Texture) || (type == typeof(Object) && entry.kind == "texture")) &&
                textureCache.TryGetValue(entry.resource, out var tex) && tex != null)
            {
                if (textureLruNodes.TryGetValue(entry.resource, out var existing))
                {
                    textureLru.Remove(existing.Node);
                    textureLru.AddFirst(existing.Node);
                }
                cached = tex as T;
                return cached != null;
            }
            if (type == typeof(Sprite) && spriteCache.TryGetValue(entry.resource, out var spr) && spr != null)
            {
                if (textureLruNodes.TryGetValue(entry.resource, out var existing))
                {
                    textureLru.Remove(existing.Node);
                    textureLru.AddFirst(existing.Node);
                }
                cached = spr as T;
                return cached != null;
            }
            if ((type == typeof(TextAsset) || (type == typeof(Object) && entry.kind != "texture" && entry.kind != "audio" && entry.kind != "gltf")) &&
                textCache.TryGetValue(entry.resource, out var txt) && txt != null)
            {
                TouchLru(textLru, textLruNodes, entry.resource);
                cached = txt as T;
                return cached != null;
            }
            return false;
        }

        private async Task<Object> LoadEntryFromBackgroundBytesAsync<T>(LovePlusRomEntry entry) where T : Object
        {
            if (disposed) return null;
            if (TryGetCachedEntry<T>(entry, out var cached))
                return cached;

            var type = typeof(T);
            var canDecodeFromBytes =
                type == typeof(Texture2D) ||
                type == typeof(Texture) ||
                type == typeof(Sprite) ||
                type == typeof(TextAsset) ||
                (type == typeof(Object) && entry.kind != "audio" && entry.kind != "gltf");
            if (!canDecodeFromBytes)
                return LoadEntry<T>(entry);

            if (!inFlightBytes.TryGetValue(entry.resource, out var byteTask))
            {
                byteTask = Task.Run(() => ReadEntryBytes(entry));
                inFlightBytes[entry.resource] = byteTask;
            }

            byte[] bytes;
            try
            {
                bytes = await byteTask;
            }
            finally
            {
                if (inFlightBytes.TryGetValue(entry.resource, out var current) && ReferenceEquals(current, byteTask))
                    inFlightBytes.Remove(entry.resource);
            }

            if (disposed || bytes == null) return null;
            if (TryGetCachedEntry<T>(entry, out cached))
                return cached;

            if (type == typeof(Texture2D) || type == typeof(Texture) || (type == typeof(Object) && entry.kind == "texture"))
                return DecodeTexture2DFromBytes(entry, bytes);
            if (type == typeof(Sprite))
            {
                var texture = DecodeTexture2DFromBytes(entry, bytes);
                return texture != null ? CreateAndCacheSprite(entry, texture) : null;
            }
            if (type == typeof(TextAsset) || type == typeof(Object))
                return DecodeTextAssetFromBytes(entry, bytes);
            return LoadEntry<T>(entry);
        }

        private T LoadEntry<T>(LovePlusRomEntry entry) where T : Object
        {
            var type = typeof(T);
            if (type == typeof(Texture2D) || type == typeof(Texture))
                return LoadTexture2D(entry) as T;
            if (type == typeof(Sprite))
                return LoadSprite(entry) as T;
            if (type == typeof(TextAsset))
                return LoadTextAsset(entry) as T;
            if (type == typeof(AudioClip))
                return LoadAudioClip(entry) as T;
            if (type == typeof(GameObject))
                return LoadGameObjectSync(entry) as T;
            if (type == typeof(Object))
            {
                switch (entry.kind)
                {
                    case "texture": return LoadTexture2D(entry) as T;
                    case "audio": return LoadAudioClip(entry) as T;
                    case "gltf": return LoadGameObjectSync(entry) as T;
                    default: return LoadTextAsset(entry) as T;
                }
            }
            return null;
        }

        private Texture2D LoadTexture2D(LovePlusRomEntry entry)
        {
            if (textureCache.TryGetValue(entry.resource, out var cached) && cached != null)
            {
                if (textureLruNodes.TryGetValue(entry.resource, out var existing))
                {
                    textureLru.Remove(existing.Node);
                    textureLru.AddFirst(existing.Node);
                }
                return cached;
            }
            var bytes = ReadEntryBytes(entry);
            return DecodeTexture2DFromBytes(entry, bytes);
        }

        private Texture2D DecodeTexture2DFromBytes(LovePlusRomEntry entry, byte[] bytes)
        {
            if (textureCache.TryGetValue(entry.resource, out var already) && already != null)
            {
                if (textureLruNodes.TryGetValue(entry.resource, out var existing))
                {
                    textureLru.Remove(existing.Node);
                    textureLru.AddFirst(existing.Node);
                }
                return already;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                name = AssetName(entry.resource),
                filterMode = string.Equals(entry.filterMode, "point", StringComparison.OrdinalIgnoreCase)
                    ? FilterMode.Point : FilterMode.Bilinear,
                wrapMode = string.Equals(entry.wrapMode, "repeat", StringComparison.OrdinalIgnoreCase)
                    ? TextureWrapMode.Repeat : TextureWrapMode.Clamp
            };
            if (!texture.LoadImage(bytes, markNonReadable: false))
            {
                DestroyOwned(texture);
                throw new InvalidDataException("Failed to decode ROM image: " + entry.resource);
            }
            CacheTexture(entry.resource, texture);
            return texture;
        }

        private void CacheTexture(string resource, Texture2D texture)
        {
            var estBytes = Math.Max(4096L, 8L * texture.width * texture.height);
            if (textureLruNodes.TryGetValue(resource, out var previous))
            {
                textureLru.Remove(previous.Node);
                cachedTextureBytes -= previous.Bytes;
            }
            var node = textureLru.AddFirst(resource);
            textureLruNodes[resource] = (node, estBytes);
            textureCache[resource] = texture;
            cachedTextureBytes += estBytes;
            // Drop evicted references without destroying live UI textures;
            // Unity's Resources.UnloadUnusedAssets reclaims truly unreferenced ones.
            while ((textureCache.Count > MaxTextureCacheEntries || cachedTextureBytes > MaxTextureCacheBytes) &&
                   textureLru.Last != null && textureLru.Count > 1)
            {
                var victim = textureLru.Last.Value;
                textureLru.RemoveLast();
                if (textureLruNodes.TryGetValue(victim, out var victimInfo))
                {
                    cachedTextureBytes -= victimInfo.Bytes;
                    textureLruNodes.Remove(victim);
                }
                textureCache.Remove(victim);
                spriteCache.Remove(victim);
            }
        }

        private Sprite LoadSprite(LovePlusRomEntry entry)
        {
            if (spriteCache.TryGetValue(entry.resource, out var cached) && cached != null)
            {
                if (textureLruNodes.TryGetValue(entry.resource, out var existing))
                {
                    textureLru.Remove(existing.Node);
                    textureLru.AddFirst(existing.Node);
                }
                return cached;
            }
            var texture = LoadTexture2D(entry);
            return texture != null ? CreateAndCacheSprite(entry, texture) : null;
        }

        private Sprite CreateAndCacheSprite(LovePlusRomEntry entry, Texture2D texture)
        {
            if (spriteCache.TryGetValue(entry.resource, out var already) && already != null)
                return already;
            var ppu = entry.pixelsPerUnit > 0f ? entry.pixelsPerUnit : 100f;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), ppu);
            sprite.name = texture.name;
            spriteCache[entry.resource] = sprite;
            return sprite;
        }

        private TextAsset LoadTextAsset(LovePlusRomEntry entry)
        {
            if (textCache.TryGetValue(entry.resource, out var cached) && cached != null)
            {
                TouchLru(textLru, textLruNodes, entry.resource);
                return cached;
            }
            var bytes = ReadEntryBytes(entry);
            return DecodeTextAssetFromBytes(entry, bytes);
        }

        private TextAsset DecodeTextAssetFromBytes(LovePlusRomEntry entry, byte[] bytes)
        {
            if (textCache.TryGetValue(entry.resource, out var already) && already != null)
            {
                TouchLru(textLru, textLruNodes, entry.resource);
                return already;
            }
            var text = entry.kind == "bytes"
                ? string.Empty
                : Encoding.UTF8.GetString(bytes);
            var asset = new TextAsset(text) { name = AssetName(entry.resource) };
            textCache[entry.resource] = asset;
            TouchLru(textLru, textLruNodes, entry.resource);
            while (textCache.Count > MaxTextCacheEntries && textLru.Last != null)
            {
                var victim = textLru.Last.Value;
                textLru.RemoveLast();
                textLruNodes.Remove(victim);
                textCache.Remove(victim);
            }
            return asset;
        }

        public bool TryGetCachedAudioClip(string resource, out AudioClip clip)
        {
            clip = null;
            if (disposed || string.IsNullOrEmpty(resource))
                return false;
            if (audioCache.TryGetValue(resource, out var cached) && cached != null)
            {
                TouchLru(audioLru, audioLruNodes, resource);
                clip = cached;
                return true;
            }
            return false;
        }

        public void RegisterCachedAudioClip(string resource, AudioClip clip)
        {
            if (disposed || string.IsNullOrEmpty(resource) || clip == null || !entries.ContainsKey(resource))
                return;
            CacheAudioClip(resource, clip);
        }

        public Task<(string Name, LovePlusVorbisDecoder.NativeDecodedPcm Pcm)> DecodeVorbisEntryToNativePcmAsync(
            string resource,
            Action<IntPtr, int> postProcessNativePcm = null)
        {
            if (disposed || string.IsNullOrEmpty(resource) || !entries.TryGetValue(resource, out var entry) || entry.kind != "audio")
                return Task.FromResult<(string, LovePlusVorbisDecoder.NativeDecodedPcm)>((null, null));
            return Task.Run(() =>
            {
                var bytes = ReadEntryBytes(entry);
                if (!IsVorbisPayload(entry, bytes))
                    return ((string)null, (LovePlusVorbisDecoder.NativeDecodedPcm)null);
                var name = AssetName(entry.resource);
                var nativePcm = LovePlusVorbisDecoder.DecodeToNativePcm(bytes);
                try
                {
                    postProcessNativePcm?.Invoke(nativePcm.Buffer, nativePcm.SampleCount);
                    return (name, nativePcm);
                }
                catch
                {
                    nativePcm.Dispose();
                    throw;
                }
            });
        }

        private static bool IsVorbisPayload(LovePlusRomEntry entry, byte[] bytes) =>
            string.Equals(entry.format, "ogg", StringComparison.OrdinalIgnoreCase) ||
            (bytes != null && bytes.Length >= 4 &&
             bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S');

        private AudioClip LoadAudioClip(LovePlusRomEntry entry)
        {
            if (audioCache.TryGetValue(entry.resource, out var cached) && cached != null)
            {
                TouchLru(audioLru, audioLruNodes, entry.resource);
                return cached;
            }
            var bytes = ReadEntryBytes(entry);
            var name = AssetName(entry.resource);
            AudioClip clip;
            if (IsVorbisPayload(entry, bytes))
            {
                using var nativePcm = LovePlusVorbisDecoder.DecodeToNativePcm(bytes);
                clip = LovePlusVorbisDecoder.CreateClip(name, nativePcm);
            }
            else
            {
                var pcm = DecodePcm16WaveToPcm(bytes, name);
                clip = LovePlusVorbisDecoder.CreateClip(name, pcm);
            }
            CacheAudioClip(entry.resource, clip);
            return clip;
        }

        private async Task<Object> LoadAudioClipAsync(LovePlusRomEntry entry)
        {
            try
            {
                if (audioCache.TryGetValue(entry.resource, out var cached) && cached != null)
                {
                    TouchLru(audioLru, audioLruNodes, entry.resource);
                    return cached;
                }
                var (name, nativeVorbis, wavePcm) = await Task.Run(() =>
                {
                    var bytes = ReadEntryBytes(entry);
                    var clipName = AssetName(entry.resource);
                    if (IsVorbisPayload(entry, bytes))
                        return (clipName, LovePlusVorbisDecoder.DecodeToNativePcm(bytes), default(LovePlusVorbisDecoder.DecodedPcm));
                    return (clipName, (LovePlusVorbisDecoder.NativeDecodedPcm)null, DecodePcm16WaveToPcm(bytes, clipName));
                });
                using (nativeVorbis)
                {
                    if (disposed) return null;
                    if (audioCache.TryGetValue(entry.resource, out cached) && cached != null)
                    {
                        TouchLru(audioLru, audioLruNodes, entry.resource);
                        return cached;
                    }
                    var clip = nativeVorbis != null
                        ? LovePlusVorbisDecoder.CreateClip(name, nativeVorbis)
                        : LovePlusVorbisDecoder.CreateClip(name, wavePcm);
                    CacheAudioClip(entry.resource, clip);
                    return clip;
                }
            }
            finally
            {
                inFlightAudio.Remove(entry.resource);
            }
        }

        private void CacheAudioClip(string resource, AudioClip clip)
        {
            audioCache[resource] = clip;
            TouchLru(audioLru, audioLruNodes, resource);
            while (audioCache.Count > MaxAudioCacheEntries && audioLru.Last != null)
            {
                var victim = audioLru.Last.Value;
                audioLru.RemoveLast();
                audioLruNodes.Remove(victim);
                audioCache.Remove(victim);
            }
        }

        private static void TouchLru(LinkedList<string> list, Dictionary<string, LinkedListNode<string>> nodes, string key)
        {
            if (nodes.TryGetValue(key, out var existing))
            {
                list.Remove(existing);
                list.AddFirst(existing);
            }
            else
            {
                nodes[key] = list.AddFirst(key);
            }
        }

        /// <summary>
        /// Invalidates cached runtime-created AudioClips after an OS audio device/route reset
        /// (e.g. Android AudioSettings.OnAudioConfigurationChanged), where Unity recreates the
        /// underlying FMOD system and zero-fills AudioClip.Create(..., stream: false) buffers.
        /// </summary>
        public void InvalidateAudioCache()
        {
            if (disposed) return;
            audioCacheGeneration++;
            audioCache.Clear();
            audioLru.Clear();
            audioLruNodes.Clear();
            inFlightAudio.Clear();
        }

        /// <summary>
        /// Releases transient cache pins so Resources.UnloadUnusedAssets can reclaim unreferenced
        /// ROM textures, sprites, text and audio while preserving active UI objects and warmed GLBs.
        /// </summary>
        public void TrimCaches()
        {
            if (disposed) return;
            spriteCache.Clear();
            textureCache.Clear();
            textureLru.Clear();
            textureLruNodes.Clear();
            cachedTextureBytes = 0;
            audioCacheGeneration++;
            audioCache.Clear();
            audioLru.Clear();
            audioLruNodes.Clear();
            inFlightAudio.Clear();
            textCache.Clear();
            textLru.Clear();
            textLruNodes.Clear();
            lock (rawBytesCache)
            {
                rawBytesCache.Clear();
                rawBytesLru.Clear();
                rawBytesLruNodes.Clear();
                cachedRawBytes = 0;
            }
        }

        private GameObject LoadGameObjectSync(LovePlusRomEntry entry)
        {
            if (prefabCache.TryGetValue(entry.resource, out var cached) && cached != null)
                return cached;
            if (inFlightPrefabs.TryGetValue(entry.resource, out var task) && task.IsCompletedSuccessfully)
                return task.Result as GameObject;
            // glTFast requires Unity frame continuations and cannot safely block the main thread.
            // Callers loading ROM GLBs must warm them via LovePlusResources.LoadAsync<GameObject>.
            throw new InvalidOperationException(
                "ROM GLB is not yet warmed; call LovePlusResources.LoadAsync<GameObject> first: " + entry.resource);
        }

        private async Task<Object> LoadGameObjectAsync(LovePlusRomEntry entry)
        {
            try
            {
                if (prefabCache.TryGetValue(entry.resource, out var cached) && cached != null)
                    return cached;
                var bytes = await Task.Run(() => ReadEntryBytes(entry));
                if (disposed) return null;
                LovePlusModelSkinning.PrepareImport();
                var deferAgent = Application.isPlaying ? null : new UninterruptedDeferAgent();
                var importer = new GltfImport(
                    deferAgent: deferAgent,
                    materialGenerator: new LovePlusModelMaterialGenerator());
                var settings = new ImportSettings
                {
                    GenerateMipMaps = false,
                    AnisotropicFilterLevel = 1,
                    NodeNameMethod = NameImportMethod.OriginalUnique,
                    AnimationMethod = AnimationMethod.Legacy
                };
                var loaded = await importer.LoadGltfBinary(bytes, null, settings, CancellationToken.None);
                if (!loaded || disposed)
                {
                    importer.Dispose();
                    if (disposed) return null;
                    throw new InvalidDataException("glTFast could not decode ROM model: " + entry.resource);
                }
                var template = CreateTemplateObject(AssetName(entry.resource));
                var instantiated = await importer.InstantiateMainSceneAsync(template.transform);
                if (!instantiated || disposed)
                {
                    DestroyOwned(template);
                    importer.Dispose();
                    if (disposed) return null;
                    throw new InvalidDataException("glTFast could not instantiate ROM model: " + entry.resource);
                }
                // Unity Player runtime forbids AnimationClip.SetCurve on non-Legacy clips, and
                // LovePlusCharacterPresentationController.InitializeEmbedded plays Legacy Animation
                // on the GameObject that owns Animator. Co-locate Animator with glTFast's Animation.
                var animHost = template.GetComponentInChildren<Animation>(true)?.gameObject ?? template;
                if (animHost.GetComponent<Animator>() == null)
                    animHost.AddComponent<Animator>();
                animationClipCache[entry.resource] = importer.GetAnimationClips() ?? Array.Empty<AnimationClip>();
                gltfImporters.Add(importer);
                prefabCache[entry.resource] = template;
                return template;
            }
            finally
            {
                inFlightPrefabs.Remove(entry.resource);
            }
        }

        private GameObject CreateTemplateObject(string name)
        {
            if (prefabContainer == null)
            {
                prefabContainer = new GameObject("LovePlusRomPrefabTemplates");
                prefabContainer.SetActive(false);
                if (Application.isPlaying) Object.DontDestroyOnLoad(prefabContainer);
                else prefabContainer.hideFlags = HideFlags.HideAndDontSave;
            }
            var template = new GameObject(name);
            template.transform.SetParent(prefabContainer.transform, false);
            return template;
        }

        private byte[] ReadEntryBytes(LovePlusRomEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.compression) && entry.compression != "none")
            {
                using (var rawStream = OpenRawEntryStream(entry))
                {
                    return DecompressStream(rawStream, entry.compression, entry.uncompressedLength, entry.resource);
                }
            }
            if (!string.IsNullOrEmpty(entry.pack))
            {
                var fullPack = packPaths[entry.pack];
                var raw = new byte[checked((int)entry.length)];
                using (var stream = new FileStream(fullPack, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    stream.Seek(entry.offset, SeekOrigin.Begin);
                    var cursor = 0;
                    while (cursor < raw.Length)
                    {
                        var read = stream.Read(raw, cursor, raw.Length - cursor);
                        if (read <= 0) throw new EndOfStreamException("ROM packed entry ended early: " + entry.resource);
                        cursor += read;
                    }
                }
                return raw;
            }
            return File.ReadAllBytes(LovePlusOfflineContent.SafeCombine(root, entry.path));
        }

        public static byte[] Decompress(byte[] raw, string compression, long expectedLength, string label)
        {
            using (var input = new MemoryStream(raw, false))
            {
                return DecompressStream(input, compression, expectedLength, label);
            }
        }

        private static Stream CreateDecompressionStream(Stream compressedInput, string compression) =>
            compression == "gzip"
                ? (Stream)new GZipStream(compressedInput, CompressionMode.Decompress, leaveOpen: true)
                : new DeflateStream(compressedInput, CompressionMode.Decompress, leaveOpen: true);

        private static byte[] DecompressStream(Stream compressedInput, string compression, long expectedLength, string label)
        {
            using (var decompressor = CreateDecompressionStream(compressedInput, compression))
            {
                if (expectedLength > 0 && expectedLength <= int.MaxValue)
                {
                    var expected = checked((int)expectedLength);
                    var result = new byte[expected];
                    var offset = 0;
                    while (offset < expected)
                    {
                        var read = decompressor.Read(result, offset, expected - offset);
                        if (read <= 0)
                            throw new InvalidDataException($"Decompressed length mismatch for {label}: {offset} != {expectedLength}");
                        offset += read;
                    }
                    var probe = new byte[1];
                    if (decompressor.Read(probe, 0, 1) > 0)
                        throw new InvalidDataException($"Decompressed length mismatch for {label}: >{expectedLength} != {expectedLength}");
                    return result;
                }

                using (var output = new MemoryStream())
                {
                    decompressor.CopyTo(output);
                    return output.ToArray();
                }
            }
        }

        private static LovePlusVorbisDecoder.DecodedPcm DecodePcm16WaveToPcm(byte[] bytes, string clipName)
        {
            if (bytes.Length < 44 || !HasTag(bytes, 0, "RIFF") || !HasTag(bytes, 8, "WAVE"))
                throw new FormatException("ROM audio is not a RIFF/WAVE file: " + clipName);
            var channels = 0;
            var sampleRate = 0;
            var bitsPerSample = 0;
            var audioFormat = 0;
            var dataOffset = -1;
            var dataLength = 0;
            var cursor = 12;
            while (cursor + 8 <= bytes.Length)
            {
                var chunkLength = BitConverter.ToInt32(bytes, cursor + 4);
                if (chunkLength < 0 || cursor + 8L + chunkLength > bytes.Length)
                    throw new FormatException("WAV chunk is truncated: " + clipName);
                if (HasTag(bytes, cursor, "fmt "))
                {
                    if (chunkLength < 16) throw new FormatException("WAV fmt chunk too short: " + clipName);
                    audioFormat = BitConverter.ToUInt16(bytes, cursor + 8);
                    channels = BitConverter.ToUInt16(bytes, cursor + 10);
                    sampleRate = BitConverter.ToInt32(bytes, cursor + 12);
                    bitsPerSample = BitConverter.ToUInt16(bytes, cursor + 22);
                }
                else if (HasTag(bytes, cursor, "data"))
                {
                    dataOffset = cursor + 8;
                    dataLength = chunkLength;
                }
                cursor += 8 + chunkLength + (chunkLength & 1);
            }
            if (audioFormat != 1 || (channels != 1 && channels != 2) || sampleRate <= 0 ||
                bitsPerSample != 16 || dataOffset < 0 || dataLength <= 0 || dataLength % (channels * 2) != 0)
                throw new FormatException("Only mono/stereo PCM16 WAV is supported: " + clipName);
            var samples = new float[dataLength / 2];
            for (var i = 0; i < samples.Length; i++)
            {
                var offset = dataOffset + i * 2;
                var sample = (short)(bytes[offset] | (bytes[offset + 1] << 8));
                samples[i] = sample / 32768f;
            }
            return new LovePlusVorbisDecoder.DecodedPcm(samples, samples.Length / channels, channels, sampleRate);
        }

        private static bool HasTag(byte[] bytes, int offset, string tag) =>
            offset >= 0 && offset + 4 <= bytes.Length &&
            bytes[offset] == tag[0] && bytes[offset + 1] == tag[1] &&
            bytes[offset + 2] == tag[2] && bytes[offset + 3] == tag[3];

        private static string AssetName(string resource)
        {
            var slash = resource.LastIndexOf('/');
            return slash >= 0 ? resource.Substring(slash + 1) : resource;
        }

        private static void DestroyOwned(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var sprite in spriteCache.Values) DestroyOwned(sprite);
            spriteCache.Clear();
            foreach (var texture in textureCache.Values) DestroyOwned(texture);
            textureCache.Clear();
            textureLru.Clear();
            textureLruNodes.Clear();
            cachedTextureBytes = 0;
            foreach (var clip in audioCache.Values) DestroyOwned(clip);
            audioCache.Clear();
            audioLru.Clear();
            audioLruNodes.Clear();
            textCache.Clear();
            textLru.Clear();
            textLruNodes.Clear();
            prefabCache.Clear();
            animationClipCache.Clear();
            inFlightPrefabs.Clear();
            inFlightAudio.Clear();
            DestroyOwned(prefabContainer);
            prefabContainer = null;
            foreach (var importer in gltfImporters) importer?.Dispose();
            gltfImporters.Clear();
            lock (rawBytesCache)
            {
                rawBytesCache.Clear();
                rawBytesLru.Clear();
                rawBytesLruNodes.Clear();
                cachedRawBytes = 0;
            }
        }
    }
}
