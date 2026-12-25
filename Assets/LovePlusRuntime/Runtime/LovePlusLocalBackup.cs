using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    // Only the local save tree is transferred. PlayerPrefs, LPKs and credentials live elsewhere.
    public static class LovePlusLocalBackup
    {
        private const int MaxFiles = 16384;
        private const long MaxBytes = 1024L * 1024 * 1024;
        private const string Index = "nlpp-local-v1.txt";

        public sealed class ArchiveSlotInfo
        {
            public int SlotIndex { get; internal set; }
            public bool HasData { get; internal set; }
            public string ModeLabel { get; internal set; }
            public string SavedAtUtc { get; internal set; }
            public bool Has3dsMedia { get; internal set; }
            public bool HasPhotographs { get; internal set; }
        }

        public sealed class ArchiveSummary
        {
            public ArchiveSlotInfo[] Slots { get; internal set; }
            public int OccupiedCount { get; internal set; }
        }

        private static string Work(string root) => root + ".transfer";
        private static string Ready(string root) => root + ".ready";
        public static string Previous(string root) => root + ".previous";
        public static bool Pending(string root) => Directory.Exists(Ready(root));

        private static void Check(bool valid, string message = "存档格式、大小或完整性校验失败。")
        {
            if (!valid) throw new InvalidDataException(message);
        }

        private static string SlotKey(int zeroBasedIndex) =>
            "save" + (zeroBasedIndex + 1).ToString("00", CultureInfo.InvariantCulture);

        private static string PathKey(string key)
        {
            var parts = key.Split('/');
            Check(key.Length > 0 && key.Length <= 512 && parts.Length <= 16 &&
                !key.Any(c => char.IsControl(c) || c == '\\' || c == ':') &&
                parts.All(p => p.Length > 0 && p.Length <= 200 && p[0] != '.' && p.Trim() == p));
            Check(!key.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                !key.Equals("save-select-cache.json", StringComparison.OrdinalIgnoreCase));
            return key;
        }

        private static bool IsSafeArchiveDirectoryEntry(ZipArchiveEntry entry)
        {
            if (entry.Length != 0 || !entry.FullName.EndsWith("/", StringComparison.Ordinal))
                return false;
            if (entry.FullName == "saves/")
                return true;
            if (!entry.FullName.StartsWith("saves/", StringComparison.Ordinal))
                return false;
            var trimmed = entry.FullName.Substring(6, entry.FullName.Length - 7);
            if (trimmed.Length == 0) return true;
            PathKey(trimmed);
            return true;
        }

        private static bool IsIgnorableMetadataEntry(string fullName)
        {
            if (fullName.StartsWith("__MACOSX/", StringComparison.Ordinal))
                return true;
            var slash = fullName.LastIndexOf('/');
            var leaf = slash >= 0 ? fullName.Substring(slash + 1) : fullName;
            return leaf == ".DS_Store";
        }

        private static IEnumerable<string> Files(string root, string prefix = "")
        {
            var folder = Path.Combine(root, prefix);
            Check((File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0);
            foreach (string path in Directory.EnumerateFileSystemEntries(folder))
            {
                string name = Path.GetFileName(path);
                if (name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    || name == "save-select-cache.json") continue;
                string key = PathKey(prefix + name);
                var attr = File.GetAttributes(path);
                Check((attr & FileAttributes.ReparsePoint) == 0);
                if ((attr & FileAttributes.Directory) == 0) yield return key;
                else foreach (var child in Files(root, key + "/")) yield return child;
            }
        }

        private static string Copy(Stream input, Stream output, long size)
        {
            Check(size >= 0 && size <= MaxBytes);
            using var sha = SHA256.Create();
            var bytes = new byte[65536];
            int n;
            while ((n = input.Read(bytes, 0, bytes.Length)) > 0)
            {
                size -= n;
                Check(size >= 0);
                sha.TransformBlock(bytes, 0, n, bytes, 0);
                output.Write(bytes, 0, n);
            }
            Check(size == 0);
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToBase64String(sha.Hash);
        }

        private static string ReadEntryText(ZipArchiveEntry entry, int maxBytes)
        {
            Check(entry != null && entry.Length >= 0 && entry.Length <= maxBytes);
            using var stream = entry.Open();
            using var memory = new MemoryStream((int)entry.Length);
            Copy(stream, memory, entry.Length);
            return Encoding.UTF8.GetString(memory.ToArray());
        }

        private static Dictionary<string, string> ParseManifest(ZipArchive zip)
        {
            var index = zip.GetEntry(Index);
            if (index == null)
            {
                bool looksLike3ds = zip.Entries.Any(e =>
                {
                    var leaf = Path.GetFileName(e.FullName.Replace('\\', '/'));
                    return string.Equals(leaf, "Data", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(leaf, "GameData.dat", StringComparison.OrdinalIgnoreCase) ||
                           e.FullName.IndexOf("00001248", StringComparison.OrdinalIgnoreCase) >= 0;
                });
                throw new InvalidDataException(looksLike3ds
                    ? "这是 3DS 原始存档 ZIP，请使用「3DS 存档导入」。"
                    : "存档格式、大小或完整性校验失败。");
            }
            Check(index.Length <= 16 * 1024 * 1024);
            var manifestText = ReadEntryText(index, 16 * 1024 * 1024);
            var expected = new Dictionary<string, string>(StringComparer.Ordinal);
            using var reader = new StringReader(manifestText);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                Check(line.Length > 45 && line[44] == ' ' && expected.Count < MaxFiles);
                var key = PathKey(line.Substring(45));
                Check(!expected.ContainsKey(key));
                expected.Add(key, line.Substring(0, 44));
            }
            Check(expected.Count > 0);
            return expected;
        }

        private static Dictionary<string, ZipArchiveEntry> VerifyArchiveEntries(ZipArchive zip, Dictionary<string, string> expected)
        {
            Check(zip.Entries.Count > 1 && zip.Entries.Count <= MaxFiles + 256);
            var index = zip.GetEntry(Index);
            var verified = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            var seenCaseInsensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long remaining = MaxBytes;
            foreach (var entry in zip.Entries)
            {
                if (entry == index) continue;
                if (IsSafeArchiveDirectoryEntry(entry) || IsIgnorableMetadataEntry(entry.FullName)) continue;
                Check(entry.FullName.StartsWith("saves/", StringComparison.Ordinal));
                string key = PathKey(entry.FullName.Substring(6));
                Check(seenCaseInsensitive.Add(key) && entry.Length >= 0 && (remaining -= entry.Length) >= 0);
                Check(expected.TryGetValue(key, out var expectedHash));
                using (var stream = entry.Open())
                {
                    var actualHash = Copy(stream, Stream.Null, entry.Length);
                    Check(actualHash == expectedHash);
                }
                verified.Add(key, entry);
            }
            Check(verified.Count == expected.Count);
            return verified;
        }

        private static string Validate(string root)
        {
            var slots = new List<string>();
            for (int i = 1; i <= LovePlusJsonSaveStore.StorySlotCount; i++)
            {
                string slot = i.ToString("00", CultureInfo.InvariantCulture);
                string stem = Path.Combine(root, "save" + slot);
                string path = File.Exists(stem + ".json") ? stem + ".json" : stem + ".bak";
                if (!File.Exists(path)) continue;
                Check(new FileInfo(path).Length <= 64 * 1024 * 1024);
                LovePlusSaveCodec.Deserialize(File.ReadAllText(path));
                slots.Add(slot);
            }
            if (slots.Count == 0) throw new InvalidDataException("没有可用的游戏存档。");
            foreach (string path in Directory.EnumerateFiles(root, "*.json"))
            {
                Check(new FileInfo(path).Length <= 64 * 1024 * 1024);
                JToken.Parse(File.ReadAllText(path));
            }
            return string.Join("、", slots);
        }

        public static string Export(string root, string destination) => Export(root, destination, out _);

        // Hash the canonical manifest, independent of ZIP timestamps and directory enumeration order.
        public static string Export(string root, string destination, out string fingerprint)
        {
            if (!Directory.Exists(root)) throw new InvalidDataException("没有可用的游戏存档。");
            string slots = Validate(root);
            using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            var index = new StringBuilder();
            long remaining = MaxBytes;
            int count = 0;
            var destFull = Path.GetFullPath(destination);
            foreach (string key in Files(root).OrderBy(k => k, StringComparer.Ordinal))
            {
                var fullPath = Path.GetFullPath(Path.Combine(root, key));
                if (string.Equals(fullPath, destFull, StringComparison.Ordinal)) continue;
                using var input = File.OpenRead(fullPath);
                Check(++count <= MaxFiles && (remaining -= input.Length) >= 0);
                using var output = zip.CreateEntry("saves/" + key, CompressionLevel.Fastest).Open();
                index.Append(Copy(input, output, input.Length)).Append(' ').Append(key).Append('\n');
            }
            using var writer = new StreamWriter(zip.CreateEntry(Index).Open(), new UTF8Encoding(false));
            var manifest = index.ToString();
            writer.Write(manifest);
            using var sha = SHA256.Create();
            fingerprint = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(manifest)));
            return slots;
        }

        private static bool TryParseStorySlotPrefix(string key, out int slotIndex)
        {
            slotIndex = -1;
            if (key.StartsWith("photographs/save", StringComparison.Ordinal) && key.Length >= 19 && key[18] == '/')
            {
                if (int.TryParse(key.Substring(16, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var photoSlot) &&
                    photoSlot >= 1 && photoSlot <= LovePlusJsonSaveStore.StorySlotCount)
                {
                    slotIndex = photoSlot - 1;
                    return true;
                }
            }
            if (key.StartsWith("save", StringComparison.Ordinal) && key.Length >= 7)
            {
                var tail = key[6];
                if ((tail == '.' || tail == '/') &&
                    int.TryParse(key.Substring(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var rootSlot) &&
                    rootSlot >= 1 && rootSlot <= LovePlusJsonSaveStore.StorySlotCount)
                {
                    slotIndex = rootSlot - 1;
                    return true;
                }
            }
            return false;
        }

        public static string ExportSlots(string root, string destination, IReadOnlyCollection<int> selectedSlotIndices)
        {
            if (!Directory.Exists(root)) throw new InvalidDataException("没有可用的游戏存档。");
            if (selectedSlotIndices == null || selectedSlotIndices.Count == 0)
                throw new InvalidDataException("请至少选择一个要导出的存档。");

            var selectedSet = new HashSet<int>(selectedSlotIndices.Where(i => i >= 0 && i < LovePlusJsonSaveStore.StorySlotCount));
            if (selectedSet.Count == 0)
                throw new InvalidDataException("请至少选择一个要导出的存档。");

            var exportedLabels = new List<string>();
            var backupFallbacks = new Dictionary<string, string>(StringComparer.Ordinal);
            var includeLegacyRootPhotos = false;

            foreach (var slotIndex in selectedSet.OrderBy(i => i))
            {
                var slotName = SlotKey(slotIndex);
                var primary = Path.Combine(root, slotName + ".json");
                var backup = Path.Combine(root, slotName + ".bak");
                var chosenPath = File.Exists(primary) ? primary : backup;
                if (!File.Exists(chosenPath))
                    throw new InvalidDataException($"存档 {slotIndex + 1:00} 为空，无法导出。");
                Check(new FileInfo(chosenPath).Length <= 64 * 1024 * 1024);
                var doc = LovePlusSaveCodec.Deserialize(File.ReadAllText(chosenPath));
                var restored = LovePlusSaveCodec.Restore(doc);
                if (restored.Progression.LoverMode.IsActive && !Directory.Exists(Path.Combine(root, slotName + ".3ds")))
                    includeLegacyRootPhotos = true;
                if (!File.Exists(primary))
                    backupFallbacks[slotName + ".json"] = chosenPath;
                exportedLabels.Add((slotIndex + 1).ToString("00", CultureInfo.InvariantCulture));
            }

            if (File.Exists(destination)) File.Delete(destination);
            using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            var index = new StringBuilder();
            long remaining = MaxBytes;
            int count = 0;

            void WriteFileEntry(string archiveKey, string diskPath)
            {
                using var input = File.OpenRead(diskPath);
                Check(++count <= MaxFiles && (remaining -= input.Length) >= 0);
                using var output = zip.CreateEntry("saves/" + archiveKey, CompressionLevel.Fastest).Open();
                index.Append(Copy(input, output, input.Length)).Append(' ').Append(archiveKey).Append('\n');
            }

            foreach (var pair in backupFallbacks)
                WriteFileEntry(pair.Key, pair.Value);

            var destFull = Path.GetFullPath(destination);
            foreach (string key in Files(root))
            {
                if (backupFallbacks.ContainsKey(key)) continue;
                var fullPath = Path.GetFullPath(Path.Combine(root, key));
                if (string.Equals(fullPath, destFull, StringComparison.Ordinal) ||
                    key.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (TryParseStorySlotPrefix(key, out var ownerSlot))
                {
                    if (!selectedSet.Contains(ownerSlot)) continue;
                    WriteFileEntry(key, fullPath);
                    continue;
                }
                if (key.StartsWith("common-title-selection.", StringComparison.Ordinal))
                    continue;
                if (key.StartsWith("photographs/", StringComparison.Ordinal))
                {
                    if (!includeLegacyRootPhotos) continue;
                    WriteFileEntry(key, fullPath);
                    continue;
                }
                if (key.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    if (new FileInfo(fullPath).Length > 64 * 1024 * 1024) continue;
                    try { JToken.Parse(File.ReadAllText(fullPath)); }
                    catch { continue; }
                }
                WriteFileEntry(key, fullPath);
            }

            using var writer = new StreamWriter(zip.CreateEntry(Index).Open(), new UTF8Encoding(false));
            writer.Write(index.ToString());
            return string.Join("、", exportedLabels);
        }

        public static ArchiveSummary InspectArchive(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("未找到选择的存档 ZIP 文件。");
            using var file = File.OpenRead(zipPath);
            Check(file.Length <= MaxBytes + 32 * 1024 * 1024);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var expected = ParseManifest(zip);
            var verified = VerifyArchiveEntries(zip, expected);

            var slots = new ArchiveSlotInfo[LovePlusJsonSaveStore.StorySlotCount];
            var occupiedCount = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                var slotName = SlotKey(i);
                ZipArchiveEntry saveEntry = null;
                if (!verified.TryGetValue(slotName + ".json", out saveEntry))
                    verified.TryGetValue(slotName + ".bak", out saveEntry);

                if (saveEntry == null)
                {
                    slots[i] = new ArchiveSlotInfo { SlotIndex = i, HasData = false, ModeLabel = "空" };
                    continue;
                }

                var json = ReadEntryText(saveEntry, 64 * 1024 * 1024);
                var doc = LovePlusSaveCodec.Deserialize(json);
                var loaded = LovePlusSaveCodec.Restore(doc);
                var modeLabel = loaded.Progression.IsRetrospectActive
                    ? "回想"
                    : loaded.Progression.LoverMode.IsActive
                        ? "恋人"
                        : "朋友";
                var prefix3ds = slotName + ".3ds/";
                var prefixPhotos = "photographs/" + slotName + "/";
                slots[i] = new ArchiveSlotInfo
                {
                    SlotIndex = i,
                    HasData = true,
                    ModeLabel = modeLabel,
                    SavedAtUtc = doc.saved_at_utc,
                    Has3dsMedia = verified.Keys.Any(k => k.StartsWith(prefix3ds, StringComparison.Ordinal)),
                    HasPhotographs = verified.Keys.Any(k => k.StartsWith(prefixPhotos, StringComparison.Ordinal))
                };
                occupiedCount++;
            }

            if (occupiedCount == 0)
                throw new InvalidDataException("该 ZIP 包中没有可用的游戏存档。");

            return new ArchiveSummary
            {
                Slots = slots,
                OccupiedCount = occupiedCount
            };
        }

        public static void ImportSlot(string zipPath, int sourceSlotIndex, LovePlusJsonSaveStore targetStore,
            int targetSlotIndex, bool allowOverwrite = true)
        {
            if (targetStore == null) throw new ArgumentNullException(nameof(targetStore));
            if (sourceSlotIndex < 0 || sourceSlotIndex >= LovePlusJsonSaveStore.StorySlotCount)
                throw new ArgumentOutOfRangeException(nameof(sourceSlotIndex));
            if (targetSlotIndex < 0 || targetSlotIndex >= LovePlusJsonSaveStore.StorySlotCount)
                throw new ArgumentOutOfRangeException(nameof(targetSlotIndex));

            var root = targetStore.LocalRoot;
            Check(!Pending(root), "已有待生效的整包存档导入，请先重启游戏。");

            var srcSlot = SlotKey(sourceSlotIndex);
            var dstSlot = SlotKey(targetSlotIndex);
            if (!allowOverwrite && targetStore.SlotHasFiles(dstSlot))
                throw new InvalidDataException("目标存档位已占用。");

            Directory.CreateDirectory(root);
            var staging = Path.Combine(root, ".slot-import-" + Guid.NewGuid().ToString("N"));
            var stagedSave = Path.Combine(staging, "save.json");
            var staged3ds = Path.Combine(staging, "3ds");
            var stagedPhotos = Path.Combine(staging, "photos");
            var stagedLegacyPhotos = Path.Combine(staging, "legacy-photos");
            var rollback = Path.Combine(staging, "rollback");

            Directory.CreateDirectory(staging);
            try
            {
                LovePlusSaveDocument document;
                var has3ds = false;
                var hasPhotos = false;
                var hasLegacyPhotos = false;

                using (var file = File.OpenRead(zipPath))
                {
                    Check(file.Length <= MaxBytes + 32 * 1024 * 1024);
                    using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                    var expected = ParseManifest(zip);
                    var verified = VerifyArchiveEntries(zip, expected);

                    if (!verified.TryGetValue(srcSlot + ".json", out var saveEntry) &&
                        !verified.TryGetValue(srcSlot + ".bak", out saveEntry))
                    {
                        throw new InvalidDataException($"备份中的存档 {sourceSlotIndex + 1:00} 不存在。");
                    }

                    var rawJson = ReadEntryText(saveEntry, 64 * 1024 * 1024);
                    document = LovePlusSaveCodec.Deserialize(rawJson);
                    var canonicalJson = LovePlusSaveCodec.Serialize(document);
                    File.WriteAllText(stagedSave, canonicalJson, new UTF8Encoding(false));

                    var src3dsPrefix = srcSlot + ".3ds/";
                    var srcPhotoPrefix = "photographs/" + srcSlot + "/";
                    foreach (var pair in verified)
                    {
                        var key = pair.Key;
                        if (key.StartsWith(src3dsPrefix, StringComparison.Ordinal))
                        {
                            var rel = PathKey(key.Substring(src3dsPrefix.Length));
                            var outPath = Path.Combine(staged3ds, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                            using var inStream = pair.Value.Open();
                            using var outStream = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write);
                            Copy(inStream, outStream, pair.Value.Length);
                            has3ds = true;
                        }
                        else if (key.StartsWith(srcPhotoPrefix, StringComparison.Ordinal))
                        {
                            var rel = PathKey(key.Substring(srcPhotoPrefix.Length));
                            var outPath = Path.Combine(stagedPhotos, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                            using var inStream = pair.Value.Open();
                            using var outStream = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write);
                            Copy(inStream, outStream, pair.Value.Length);
                            hasPhotos = true;
                        }
                        else if (key.StartsWith("photographs/", StringComparison.Ordinal) &&
                                 !TryParseStorySlotPrefix(key, out _))
                        {
                            var rel = PathKey(key.Substring("photographs/".Length));
                            var outPath = Path.Combine(stagedLegacyPhotos, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                            using var inStream = pair.Value.Open();
                            using var outStream = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write);
                            Copy(inStream, outStream, pair.Value.Length);
                            hasLegacyPhotos = true;
                        }
                    }
                }

                if (!allowOverwrite && targetStore.SlotHasFiles(dstSlot))
                    throw new InvalidDataException("目标存档位已占用。");

                var dstJson = Path.Combine(root, dstSlot + ".json");
                var dstBak = Path.Combine(root, dstSlot + ".bak");
                var dstTmp = Path.Combine(root, dstSlot + ".tmp");
                var dst3ds = targetStore.Original3dsImportDirectory(dstSlot);
                var dstPhotos = targetStore.SlotPhotoDirectory(dstSlot);

                Directory.CreateDirectory(rollback);
                var rbJson = Path.Combine(rollback, "save.json");
                var rbBak = Path.Combine(rollback, "save.bak");
                var rb3ds = Path.Combine(rollback, "3ds");
                var rbPhotos = Path.Combine(rollback, "photos");

                var movedExisting = false;
                try
                {
                    if (File.Exists(dstTmp)) File.Delete(dstTmp);
                    if (File.Exists(dstJson)) { File.Move(dstJson, rbJson); movedExisting = true; }
                    if (File.Exists(dstBak)) { File.Move(dstBak, rbBak); movedExisting = true; }
                    if (Directory.Exists(dst3ds)) { Directory.Move(dst3ds, rb3ds); movedExisting = true; }
                    if (Directory.Exists(dstPhotos)) { Directory.Move(dstPhotos, rbPhotos); movedExisting = true; }

                    if (has3ds) Directory.Move(staged3ds, dst3ds);
                    if (hasPhotos)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dstPhotos));
                        Directory.Move(stagedPhotos, dstPhotos);
                    }
                    File.Move(stagedSave, dstJson);

                    if (hasLegacyPhotos && !has3ds)
                    {
                        var sharedPhotosRoot = Path.Combine(root, "photographs");
                        foreach (var rel in Files(stagedLegacyPhotos))
                        {
                            var targetLegacy = Path.Combine(sharedPhotosRoot, rel);
                            if (File.Exists(targetLegacy)) continue;
                            Directory.CreateDirectory(Path.GetDirectoryName(targetLegacy));
                            File.Copy(Path.Combine(stagedLegacyPhotos, rel), targetLegacy, overwrite: false);
                        }
                    }
                }
                catch
                {
                    try
                    {
                        if (File.Exists(dstJson)) File.Delete(dstJson);
                        if (File.Exists(dstBak)) File.Delete(dstBak);
                        if (Directory.Exists(dst3ds)) Directory.Delete(dst3ds, true);
                        if (Directory.Exists(dstPhotos)) Directory.Delete(dstPhotos, true);
                        if (movedExisting)
                        {
                            if (Directory.Exists(rb3ds)) Directory.Move(rb3ds, dst3ds);
                            if (Directory.Exists(rbPhotos))
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(dstPhotos));
                                Directory.Move(rbPhotos, dstPhotos);
                            }
                            if (File.Exists(rbBak)) File.Move(rbBak, dstBak);
                            if (File.Exists(rbJson)) File.Move(rbJson, dstJson);
                        }
                    }
                    catch
                    {
                        // Preserve rollback inside staging only if recovery itself throws; outer catch rethrows original error.
                    }
                    throw;
                }

                targetStore.InvalidateFileSelectSummary(dstSlot);
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    try { Directory.Delete(staging, true); }
                    catch { /* Best-effort temporary staging cleanup */ }
                }
            }
        }

        public static void Cancel(string root)
        {
            if (Directory.Exists(Work(root))) Directory.Delete(Work(root), true);
        }

        public static string Prepare(string root, string source)
        {
            Check(!Pending(root));
            Cancel(root);
            string work = Work(root);
            string data = Path.Combine(work, "data");
            Directory.CreateDirectory(data);
            try
            {
                using var file = File.OpenRead(source);
                Check(file.Length <= MaxBytes + 32 * 1024 * 1024);
                using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                Check(zip.Entries.Count > 1 && zip.Entries.Count <= MaxFiles + 256);
                var index = zip.GetEntry(Index);
                Check(index != null && index.Length <= 16 * 1024 * 1024);
                using (var input = index.Open())
                using (var output = File.Create(Path.Combine(work, Index)))
                    Copy(input, output, index.Length);
                var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long remaining = MaxBytes;
                foreach (var e in zip.Entries)
                {
                    if (e == index) continue;
                    if (IsSafeArchiveDirectoryEntry(e) || IsIgnorableMetadataEntry(e.FullName)) continue;
                    Check(e.FullName.StartsWith("saves/", StringComparison.Ordinal));
                    string key = PathKey(e.FullName.Substring(6));
                    Check(entries.Add(key) && e.Length >= 0 && (remaining -= e.Length) >= 0);
                    string target = Path.Combine(data, key);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using var input = e.Open();
                    using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                    Copy(input, output, e.Length);
                }
                return Verify(work);
            }
            catch { Cancel(root); throw; }
        }

        private static string Verify(string work)
        {
            string data = Path.Combine(work, "data");
            var expected = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(Path.Combine(work, Index)))
            {
                if (line.Length == 0) continue;
                Check(line.Length > 45 && line[44] == ' ' && expected.Count < MaxFiles);
                expected.Add(PathKey(line.Substring(45)), line.Substring(0, 44));
            }
            foreach (string key in Files(data))
            {
                using var input = File.OpenRead(Path.Combine(data, key));
                Check(expected.TryGetValue(key, out var hash) && Copy(input, Stream.Null, input.Length) == hash);
                expected.Remove(key);
            }
            Check(expected.Count == 0);
            return Validate(data);
        }

        // Confirm only stages the new tree. Swap on cold boot before constructing any live sessions.
        public static void Confirm(string root) => Directory.Move(Work(root), Ready(root));

        public static bool Activate(string root)
        {
            string ready = Ready(root);
            if (!Directory.Exists(ready)) return false;
            string data = Path.Combine(ready, "data");
            string old = Path.Combine(ready, "old");
            if (Directory.Exists(data))
            {
                try
                {
                    Verify(ready);
                    if (Directory.Exists(root)) Directory.Move(root, old);
                    Directory.Move(data, root);
                }
                catch
                {
                    if (!Directory.Exists(root) && Directory.Exists(old)) Directory.Move(old, root);
                    if (!Directory.Exists(old)) Directory.Delete(ready, true);
                    throw;
                }
            }
            // A crash after the second rename only leaves cleanup to finish.
            if (!Directory.Exists(root) && Directory.Exists(old))
            {
                Directory.Move(old, root);
                Directory.Delete(ready, true);
                throw new InvalidDataException("导入中断，已恢复原存档。");
            }
            if (Directory.Exists(old))
            {
                if (Directory.Exists(Previous(root))) Directory.Delete(Previous(root), true);
                Directory.Move(old, Previous(root));
            }
            Directory.Delete(ready, true);
            return true;
        }
    }
}
