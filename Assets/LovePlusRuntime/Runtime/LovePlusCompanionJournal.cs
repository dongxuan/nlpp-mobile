using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace LovePlus.Scenario
{
    // Private companion data is outside LovePlusSaves. A snapshot follows only a
    // successful save of its owning session. Loading a .bak selects its own history.
    public sealed class LovePlusCompanionJournal
    {
        public sealed class Turn
        {
            public string id, sent, received;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string impression;
            public int floor;
            [JsonIgnore] public LovePlusContextTrace trace;
            // Set only on transient views of call floors. Never copied into SMS pages.
            [JsonIgnore] internal string channel;
            [JsonIgnore] internal bool HerOpening => channel == "约会" && sent == "";
            // Older snapshots may contain leaked tool markup. Preserve the original
            // snapshot and page hashes, but never display or replay the markup.
            [JsonIgnore] public string Reply => LovePlusCompanionChat.SmsText(received);
            public bool world, personal, expanded, insight;
            // Optional. Old turns only have sent/received and remain readable.
            public string[] parts, sentAt;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string[] bubbleAt;
            public string readAt, repliedAt, seenAt;
            public string activity, acknowledgement, ackAt;
        }

        public sealed class History
        {
            [JsonIgnore] internal LovePlusLongMemory memory;
            // Device permission is re-evaluated on every request, never restored from a backup.
            [JsonIgnore] internal bool allowSelf;
            public int schema = 1;
            // Only populated on disk. A public Read returns a flat list.
            [JsonProperty] internal List<string> pages;
            public LovePlusCompanionLife life = new LovePlusCompanionLife();
            public string key;
            public int girl;
            // Random local lineage shared by successive saves, never by a replacement slot.
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string roomId;
            public List<Turn> turns = new List<Turn>();
            public int lastFloor;
            public LovePlusContextTrace context;

            // Old snapshots did not have floor numbers. Allocate lazily, before removal
            // or append, without rewriting sealed pages on an ordinary read.
            public void Append(Turn turn)
            {
                lastFloor = Math.Max(lastFloor, (pages?.Count ?? 0) * BlockSize + turns.Count);
                if (turn.floor == 0) turn.floor = lastFloor + 1;
                lastFloor = Math.Max(lastFloor, turn.floor);
                turn.trace?.Complete(turn.id, context);
                context = turn.trace;
                turns.Add(turn);
            }

            public bool Remove(string id)
            {
                if (!turns.Any(t => t.id == id)) return false;
                lastFloor = Math.Max(lastFloor, turns.Count);
                for (int i = 0; i < turns.Count; i++)
                    if (turns[i].floor == 0) turns[i].floor = i + 1;
                turns.RemoveAll(t => t.id == id);
                life.ForgetSource(id);
                context?.Forget(id);
                return true;
            }
            public List<string> events = new List<string>();
        }

        // Owned by one live story session. No file or player preference until
        // the game commits a snapshot containing these events.
        public sealed class Pending
        {
            readonly List<string> events = new List<string>();
            readonly List<Turn> turns = new List<Turn>();
            LovePlusCompanionLife life;
            internal LovePlusCompanionLife StagedLife => life;
            public void StageLife(LovePlusCompanionLife value) => life = value;
            internal bool HasTurns => turns.Count > 0;
            public bool Any => life != null || events.Count > 0 || HasTurns;

            public void Stage(string entry)
            {
                if (events.Contains(entry)) return;
                events.Add(entry);
            }

            public void Stage(Turn turn)
            {
                if (turns.Any(t => t.id == turn.id)) return;
                turns.Add(turn);
            }

            public bool Contains(string entry) => events.Contains(entry);
            public bool ContainsTurn(string id) => turns.Any(t => t.id == id);
            public void Forget(string entry)
            {
                if (events.Remove(entry)) LovePlusDateReview.Forget(life, entry);
            }
            public void ForgetTurn(string id)
            {
                turns.RemoveAll(t => t.id == id);
                foreach (var t in turns) t.trace?.Forget(id);
                life?.ForgetSource(id);
            }
            public void ClearEvents()
            {
                foreach (var entry in events) LovePlusDateReview.Forget(life, entry);
                events.Clear();
            }

            public void MergeInto(History history)
            {
                if (life != null) history.life = life;
                if (events.Count > 0)
                {
                    var known = new HashSet<string>(history.events);
                    foreach (var entry in events)
                        if (known.Add(entry)) history.events.Add(entry);
                }
                if (turns.Count > 0)
                {
                    var ids = new HashSet<string>(history.turns.Select(t => t.id));
                    foreach (var turn in turns)
                        if (ids.Add(turn.id)) history.Append(turn);
                }
            }
        }

        [UnityEngine.Scripting.Preserve]
        sealed class SlotBackup
        {
            public int version;
            public string slot, tail, calls;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string memories;
            public List<string> pages;
        }

        const int BlockSize = 128;
        // Immutable pages can be shared by the primary and rollback snapshots.
        // Only the small, mutable tail is rewritten for each new reply.
        readonly Dictionary<string, HashSet<string>> pageIds = new Dictionary<string, HashSet<string>>();
        readonly string root;
        public LovePlusCompanionJournal(string path) =>
            root = Path.Combine(Path.GetFullPath(path), "LovePlusCompanion", "v1");

        static string Slot(string slot)
        {
            if (LovePlusJsonSaveStore.IsStorySlot(slot)) return slot;
            throw new ArgumentException("Invalid companion slot.");
        }

        public static string Fingerprint(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        }

        string FileFor(string slot, int girl, string key)
        {
            if ((uint)girl >= LovePlusProgressionState.GirlCount || key == null ||
                key.Length != 64 || !key.All(Uri.IsHexDigit)) throw new ArgumentException("Invalid companion identity.");
            return Path.Combine(root, Slot(slot), girl + "-" + key + ".json");
        }

        static bool ValidTurn(Turn t) => t != null && t.sent != null && t.received != null && !string.IsNullOrEmpty(t.id) &&
            t.sent.Length <= 500 && t.received.Length <= 2000 &&
            (t.parts == null || (t.parts.Length <= 12 && t.sentAt != null &&
                t.parts.Length == t.sentAt.Length && string.Join("\n", t.parts) == t.sent));

        History ReadTail(string slot, int girl, string key)
        {
            var path = FileFor(slot, girl, key);
            if (!File.Exists(path)) return new History { key = key, girl = girl };
            using var reader = File.OpenText(path);
            return ReadTailContents(reader, girl, key);
        }

        static History ReadTailContents(TextReader reader, int girl, string key)
        {
            using var json = new JsonTextReader(reader) { DateParseHandling = DateParseHandling.None, MaxDepth = 12 };
            var data = JsonSerializer.CreateDefault().Deserialize<History>(json);
            if (data == null || (data.schema != 1 && data.schema != 2) || data.life == null || !data.life.Valid() ||
                data.girl != girl || data.key != key || data.turns == null || data.events == null ||
                data.turns.Any(t => !ValidTurn(t)) || data.events.Any(e => e == null || e.Length > 256) ||
                (data.pages != null && (data.schema != 2 || data.pages.Any(id => id?.Length != 64 || !id.All(Uri.IsHexDigit)) ||
                    data.pages.Distinct().Count() != data.pages.Count))) throw new InvalidDataException();
            return data;
        }

        string PagePath(string slot, int girl, string id) => Path.Combine(root, Slot(slot), girl + "-" + id + ".page");

        List<Turn> ReadPage(string path, string id)
        {
            var contents = File.ReadAllText(path, Encoding.UTF8);
            var turns = ReadPageContents(contents, id);
            pageIds[path] = new HashSet<string>(turns.Select(t => t.id));
            return turns;
        }

        static List<Turn> ReadPageContents(string contents, string id)
        {
            if (contents == null || Fingerprint(contents) != id) throw new InvalidDataException();
            var turns = JsonConvert.DeserializeObject<List<Turn>>(contents);
            if (turns == null || turns.Count != BlockSize || turns.Any(t => !ValidTurn(t))) throw new InvalidDataException();
            return turns;
        }

        // Schedule decorations need the notebook, never archived chat pages.
        internal LovePlusCompanionLife ReadNotebook(string slot, int girl, string key) =>
            ReadTail(slot, girl, key).life;

        public History Read(string slot, int girl, string key)
        {
            var data = ReadTail(slot, girl, key);
            if (data.pages == null || data.pages.Count == 0) return data;
            var all = new List<Turn>();
            foreach (var id in data.pages) all.AddRange(ReadPage(PagePath(slot, girl, id), id));
            all.AddRange(data.turns);
            data.turns = all;
            data.pages = null;
            return data;
        }

        // For room identity checks and the six-message mini-window only.
        // The shared conversation uses Read() so all archived pages are eligible.
        internal History ReadForRoom(string slot, int girl, string key)
        {
            var data = ReadTail(slot, girl, key);
            if (data.roomId != null && data.turns.Count < 6 && data.pages?.Count > 0)
            {
                var id = data.pages[data.pages.Count - 1];
                data.turns.InsertRange(0, ReadPage(PagePath(slot, girl, id), id));
            }
            return data;
        }

        public string EnsureRoomId(string slot, int girl, string key)
        {
            var data = ReadTail(slot, girl, key);
            if (!Guid.TryParseExact(data.roomId, "N", out _))
            {
                data.roomId = Guid.NewGuid().ToString("N");
                Write(slot, data);
            }
            return data.roomId;
        }

        public string RoomFile(string slot, int girl, string roomId)
        {
            if ((uint)girl >= LovePlusProgressionState.GirlCount ||
                !Guid.TryParseExact(roomId, "N", out _)) throw new ArgumentException("Invalid room identity.");
            // Keep 1107 title conversations out of the formal relationship.
            return Path.Combine(root, Slot(slot), "calls-" + girl + "-" + roomId + ".json");
        }

        internal static void AtomicWrite(string path, string contents)
        {
            var tmp = path + ".tmp";
            try
            {
                File.WriteAllText(tmp, contents, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        void Write(string slot, History data)
        {
            var path = FileFor(slot, data.girl, data.key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            data.schema = 2;
            int start = 0;
            while (data.turns.Count - start > BlockSize)
            {
                var page = data.turns.GetRange(start, BlockSize);
                var contents = JsonConvert.SerializeObject(page);
                var id = Fingerprint(contents);
                var file = PagePath(slot, data.girl, id);
                if (!File.Exists(file)) AtomicWrite(file, contents);
                pageIds[file] = new HashSet<string>(page.Select(t => t.id));
                (data.pages ??= new List<string>()).Add(id);
                start += BlockSize;
            }
            if (start > 0) data.turns.RemoveRange(0, start);
            AtomicWrite(path, JsonConvert.SerializeObject(data));
        }

        // Never remove blocks still referenced by a rollback snapshot.
        void PrunePages(string slot, int girl)
        {
            var dir = Path.Combine(root, Slot(slot));
            var referenced = new HashSet<string>();
            foreach (var file in Directory.GetFiles(dir, girl + "-*.json"))
            {
                var pages = ReadTail(slot, girl, Path.GetFileNameWithoutExtension(file).Substring(2)).pages;
                if (pages != null) referenced.UnionWith(pages);
            }
            foreach (var file in Directory.GetFiles(dir, girl + "-*.page"))
                if (!referenced.Contains(Path.GetFileNameWithoutExtension(file).Substring(2)))
                {
                    pageIds.Remove(file);
                    File.Delete(file);
                }
        }

        public void ForgetTurn(string slot, int girl, string key, string id)
        {
            var current = FileFor(slot, girl, key);
            var dir = Path.GetDirectoryName(current);
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, girl + "-*.json").OrderBy(file => file == current))
            {
                var data = Read(slot, girl, Path.GetFileNameWithoutExtension(file).Substring(2));
                if (!data.Remove(id)) continue;
                Write(slot, data);
                if (data.roomId != null) LovePlusLongMemory.ForgetSource(RoomFile(slot,girl,data.roomId)+".memory", "t."+id);
            }
            PrunePages(slot, girl);
        }

        internal void ForgetCall(string slot, int girl, string room, string id, Pending pending)
        {
            var source = LovePlusCompanionSelf.Source("c", id);
            var live = pending?.StagedLife;
            live?.self?.Forget(source, live);
            var directory = Path.GetDirectoryName(RoomFile(slot, girl, room));
            if (!Directory.Exists(directory)) return;
            foreach (var path in Directory.GetFiles(directory, girl + "-*.json"))
            {
                var data = ReadTail(slot, girl, Path.GetFileNameWithoutExtension(path).Substring(2));
                if (data.roomId == room && data.life.self?.Forget(source, data.life) == true)
                    Write(slot, data);
            }
        }

        public void SaveLife(string slot, int girl, string key, LovePlusCompanionLife life)
        {
            if (!life.Valid()) throw new InvalidDataException();
            var snapshot = ReadTail(slot, girl, key);
            snapshot.life = life;
            Write(slot, snapshot);
        }

        public void ForgetNote(string slot, int girl, string key, LovePlusCompanionLife.Note note)
        {
            var current = FileFor(slot, girl, key);
            var dir = Path.GetDirectoryName(current);
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, girl + "-*.json").OrderBy(file => file == current))
            {
                var data = Read(slot, girl, Path.GetFileNameWithoutExtension(file).Substring(2));
                if (data.life.notes.RemoveAll(n => note.id != null && n.id != null ? note.id == n.id :
                    n.kind == note.kind && n.text == note.text && n.date == note.date && n.target == note.target) > 0)
                {
                    LovePlusDateReview.ForgetWish(data.life, note);
                    Write(slot, data);
                }
            }
        }

        public void MarkSeen(string slot, int girl, string key, string[] ids, string at)
        {
            var data = ReadTail(slot, girl, key);
            var archived = data.pages?.Count > 0 && ids.Except(data.turns.Select(t => t.id)).Any();
            if (archived) data = Read(slot, girl, key);
            var dirty = false;
            foreach (var turn in data.turns)
                if (turn.repliedAt != null && turn.seenAt == null && ids.Contains(turn.id))
                {
                    turn.seenAt = at;
                    dirty = true;
                }
            if (dirty)
            {
                Write(slot, data);
                if (archived) PrunePages(slot, girl);
            }
        }

        public bool AddTurn(string slot, int girl, string key, Turn turn)
        {
            if (!ValidTurn(turn) || string.IsNullOrWhiteSpace(turn.id) || string.IsNullOrWhiteSpace(turn.sent) ||
                string.IsNullOrWhiteSpace(turn.received) || turn.sent.Length > 500 || turn.received.Length > 2000)
                throw new ArgumentException("Invalid companion turn.");
            var data = ReadTail(slot, girl, key);
            if (data.turns.Any(t => t.id == turn.id)) return false;
            if (data.pages != null)
                foreach (var id in data.pages)
                {
                    var path = PagePath(slot, girl, id);
                    if (!pageIds.ContainsKey(path)) ReadPage(path, id);
                    if (pageIds[path].Contains(turn.id)) return false;
                }
            data.Append(turn);
            Write(slot, data);
            return true;
        }

        // Recovery metadata changes do not rotate .bak. Keep both existing
        // snapshots until the next gameplay save and share immutable pages.
        public void CopySnapshot(string slot, int girl, string previous, string next)
        {
            if (previous == next || !File.Exists(FileFor(slot, girl, previous))) return;
            var data = ReadTail(slot, girl, previous);
            data.key = next;
            Write(slot, data);
        }

        public void Advance(string slot, int girl, string previous, string next, Pending pending)
        {
            if (next == previous && pending?.Any != true) return;
            // Ordinary saves can share the immutable pages. Only staged turns
            // need full history to deduplicate across the previous snapshot.
            var data = previous == null ? new History { girl = girl } :
                pending?.HasTurns == true ? Read(slot, girl, previous) : ReadTail(slot, girl, previous);
            data.key = next;
            pending?.MergeInto(data);
            if (data.roomId == null && data.events.Count == 0 && data.turns.Count == 0 && !(data.pages?.Count > 0) && data.life.notes.Count == 0 &&
                data.life.reading.Count == 0 && data.life.greetingDay == "" && data.life.autonomy &&
                data.life.resetAt == 0 && data.life.letters.Count == 0 && data.life.self == null) return;
            Write(slot, data);
            if (next == previous) return;
            // A normal save rotates the previous valid primary into .bak.
            var current = FileFor(slot, girl, next);
            var backup = previous == null ? null : FileFor(slot, girl, previous);
            foreach (var path in Directory.GetFiles(Path.GetDirectoryName(current), girl + "-*.json"))
                if (path != current && path != backup) File.Delete(path);
            PrunePages(slot, girl);
        }

        // Also forget in the .bak snapshot, so a later rollback cannot silently revive it.
        public void ForgetEvent(string slot, int girl, string key, string entry)
        {
            var current = FileFor(slot, girl, key);
            if (!ReadTail(slot, girl, key).events.Contains(entry)) return;
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(current), girl + "-*.json")
                .OrderBy(file => file == current))
            {
                var snapshot = ReadTail(slot, girl, Path.GetFileNameWithoutExtension(file).Substring(2));
                if (snapshot.events.RemoveAll(item => item == entry) == 0) continue;
                LovePlusDateReview.Forget(snapshot.life, entry);
                Write(slot, snapshot);
                if (snapshot.roomId != null) LovePlusLongMemory.ForgetSource(RoomFile(slot,girl,snapshot.roomId)+".memory", "e."+Fingerprint(entry));
            }
        }

        string BackupDirectory(string slot) => Path.Combine(root, "backups", Slot(slot));

        string BackupFile(string slot, int girl, string key) =>
            Path.Combine(BackupDirectory(slot), Path.GetFileName(FileFor(slot, girl, key)));

        public bool HasBackup(string slot, int girl, string key) => File.Exists(BackupFile(slot, girl, key));

        public void BackupSlot(string slot, int girl, string key)
        {
            var path = BackupFile(slot, girl, key);
            var backup = CaptureSnapshot(slot, girl, key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicWrite(path, backup);
        }

        internal string SnapshotForTransfer(string slot, int girl, string key) =>
            File.Exists(FileFor(slot, girl, key)) ? CaptureSnapshot(slot, girl, key) : null;

        string CaptureSnapshot(string slot, int girl, string key)
        {
            var tail = File.ReadAllText(FileFor(slot, girl, key), Encoding.UTF8);
            using var reader = new StringReader(tail);
            var history = ReadTailContents(reader, girl, key);
            var backup = new SlotBackup { version = 1, slot = slot, tail = tail, pages = new List<string>() };
            if (history.pages != null)
                foreach (var id in history.pages)
                {
                    var page = File.ReadAllText(PagePath(slot, girl, id), Encoding.UTF8);
                    ReadPageContents(page, id);
                    backup.pages.Add(page);
                }
            if (history.roomId != null)
            {
                var calls = RoomFile(slot, girl, history.roomId);
                if (File.Exists(calls)) backup.calls = File.ReadAllText(calls, Encoding.UTF8);
                // Include the derived index, but not the device-specific .memory.settings file.
                // Never copy service connections, consent or pending background work.
                if (File.Exists(calls + ".memory")) backup.memories = File.ReadAllText(calls + ".memory", Encoding.UTF8);
            }
            return JsonConvert.SerializeObject(backup);
        }

        public void RestoreSlot(string slot, int girl, string key)
        {
            RestoreSnapshot(File.ReadAllText(BackupFile(slot, girl, key), Encoding.UTF8), slot, girl, key, slot, key);
        }

        // A ZIP import can change both the slot number and the JSON representation of the save.
        // Validate the source identity before assigning the destination identity and a fresh room.
        internal void RestoreSnapshot(string contents, string source, int girl, string sourceKey, string slot, string key)
        {
            var path = FileFor(slot, girl, key);
            var backup = JsonConvert.DeserializeObject<SlotBackup>(contents, new JsonSerializerSettings { MaxDepth = 8 });
            if (backup == null || backup.version != 1 || backup.slot != source || backup.tail == null || backup.pages == null)
                throw new InvalidDataException();
            using var reader = new StringReader(backup.tail);
            var history = ReadTailContents(reader, girl, sourceKey);
            history.key = key;
            if (backup.pages.Count != (history.pages?.Count ?? 0) ||
                (history.roomId != null && !Guid.TryParseExact(history.roomId, "N", out _)) ||
                ((backup.calls != null || backup.memories != null) && history.roomId == null)) throw new InvalidDataException();
            for (int i = 0; i < backup.pages.Count; i++) ReadPageContents(backup.pages[i], history.pages[i]);

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            for (int i = 0; i < backup.pages.Count; i++)
            {
                var id = history.pages[i];
                var page = PagePath(slot, girl, id);
                if (!File.Exists(page)) AtomicWrite(page, backup.pages[i]);
                else ReadPage(page, id);
            }

            // A separate room keeps calls used by older save snapshots intact until
            // the active tail is committed in one atomic write.
            string restoredCalls = null;
            try
            {
                if (history.roomId != null)
                {
                    history.roomId = Guid.NewGuid().ToString("N");
                    restoredCalls = RoomFile(slot, girl, history.roomId);
                    if (backup.calls != null) AtomicWrite(restoredCalls, backup.calls);
                    if (backup.memories != null) AtomicWrite(restoredCalls + ".memory", backup.memories);
                    if (backup.calls != null && new LovePlus.AI.LovePlusAiMemoryStore(restoredCalls).SaveFailed ||
                        backup.memories != null && new LovePlusLongMemory(restoredCalls + ".memory",
                            Array.Empty<LovePlusMemoryEndpoint>()).Damaged)
                        throw new InvalidDataException("通话记录或长期记忆已损坏。");
                }
                AtomicWrite(path, JsonConvert.SerializeObject(history));
            }
            catch
            {
                if (restoredCalls != null && File.Exists(restoredCalls + ".memory")) File.Delete(restoredCalls + ".memory");
                if (restoredCalls != null && File.Exists(restoredCalls)) File.Delete(restoredCalls);
                throw;
            }
            pageIds.Clear();
        }

        public void Clear(string slot) => ClearSlot(slot);

        public void ClearSlot(string slot)
        {
            var path = Path.Combine(root, Slot(slot));
            pageIds.Clear();
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }

        // Preserve old records privately when a game import replaces the slot.
        // They must never reattach automatically, even on an identical import.
        public void Detach(string slot)
        {
            var path = Path.Combine(root, Slot(slot));
            pageIds.Clear();
            var detached = ".old-" + Guid.NewGuid().ToString("N");
            var backups = BackupDirectory(slot);
            if (Directory.Exists(backups)) Directory.Move(backups, backups + detached);
            if (Directory.Exists(path)) Directory.Move(path, path + detached);
        }

        public void ClearAll()
        {
            pageIds.Clear();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
