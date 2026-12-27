using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.AI
{
    [UnityEngine.Scripting.Preserve]
    public sealed class LovePlusAiFloor
    {
        public string id, channel, at, sent, received;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string impression;
        // Keep the minute label for the archive, plus the game clock for merging with SMS.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public long atTicks;
        [JsonIgnore] public string Dialogue => channel == "视频" ? LovePlusCallText.Spoken(received) : received;
        [JsonIgnore] public bool HerOpening => channel == "约会" && sent == "";
        public int number;
    }

    [UnityEngine.Scripting.Preserve]
    [JsonObject(MemberSerialization.OptOut)]
    public sealed class LovePlusAiHeroineMemory
    {
        public int visit_count;
        public string last_visit_utc;
        public string last_mood = LovePlusAiMoodState.Calm;
        public int? saved_hair_family;
        public int? saved_hair_style;
        public byte? saved_hair_color;
        public string last_outfit_label;
        public string last_appearance;
        public List<string> notes = new List<string>();
        public List<string> recent_topics = new List<string>();
        public List<LovePlusAiFloor> floors = new List<LovePlusAiFloor>();
        public LovePlusContextTrace context;
        public int lastFloor;
        public Dictionary<string, string> topicSources = new Dictionary<string, string>();
        public Dictionary<string, string> noteSources = new Dictionary<string, string>();

        public void TraceTopics(LovePlusContextTrace trace, int limit, bool includeNotes)
        {
            for (int i = Math.Max(0, recent_topics.Count - limit); i < recent_topics.Count; i++)
                if (topicSources.TryGetValue(recent_topics[i], out var id)) trace.Quote(id);
            if (includeNotes)
                foreach (var note in notes)
                    if (noteSources.TryGetValue(note, out var source))
                    {
                        var floor = floors.FindLast(f => f.id == source);
                        if (floor != null) trace.Digest(source, $"第 {floor.number} 轮记忆笔记");
                    }
        }
    }

    [UnityEngine.Scripting.Preserve]
    [JsonObject(MemberSerialization.OptOut)]
    public sealed class LovePlusAiMemoryDocument
    {
        public string schema = "loveplus-ai-memory-v1";
        public LovePlusAiHeroineMemory[] heroines =
        {
            new LovePlusAiHeroineMemory(),
            new LovePlusAiHeroineMemory(),
            new LovePlusAiHeroineMemory()
        };
    }

    /// <summary>
    /// Isolated per-heroine persistent memory for the AI Girlfriend Demo.
    /// Stored strictly outside LovePlusSaves/save01..save06 so original game saves remain untouched.
    /// </summary>
    public sealed class LovePlusAiMemoryStore
    {
        public const int MaxNotes = 16;
        public const int MaxRecentTopics = 4;

        private readonly string filePath;
        private LovePlusAiMemoryDocument document;
        private readonly bool unreadable;
        public bool SaveFailed { get; private set; }

        public string FilePath => filePath;

        public LovePlusAiMemoryStore(string explicitPath = null)
        {
            filePath = !string.IsNullOrWhiteSpace(explicitPath) ? explicitPath : ResolveDefaultPath();
            document = LoadOrCreate(filePath, out unreadable);
            SaveFailed = unreadable;
        }

        public static string ResolveDefaultPath()
        {
            var envSaveRoot = Environment.GetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT");
            if (!string.IsNullOrWhiteSpace(envSaveRoot))
            {
                var fullRoot = Path.GetFullPath(envSaveRoot);
                var parent = Path.GetDirectoryName(fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return Path.Combine(string.IsNullOrEmpty(parent) ? fullRoot : parent, "ai-girlfriend-memory.json");
            }
            return Path.Combine(Application.persistentDataPath, "ai-girlfriend-memory.json");
        }

        public LovePlusAiHeroineMemory ForGirl(int girl)
        {
            if (girl < 0 || girl > 2) throw new ArgumentOutOfRangeException(nameof(girl));
            EnsureValidDocument();
            return document.heroines[girl];
        }

        public LovePlusAiHeroineMemory RecordVisit(int girl, DateTime utcNow)
        {
            var mem = ForGirl(girl);
            mem.visit_count = Math.Max(0, mem.visit_count) + 1;
            if (string.IsNullOrEmpty(mem.last_visit_utc))
                mem.last_visit_utc = utcNow.ToUniversalTime().ToString("O");
            Save();
            return mem;
        }

        public void TouchLastVisitTimestamp(int girl, DateTime utcNow, string currentMood = null)
        {
            var mem = ForGirl(girl);
            mem.last_visit_utc = utcNow.ToUniversalTime().ToString("O");
            if (!string.IsNullOrEmpty(currentMood))
                mem.last_mood = LovePlusAiMoodState.NormalizeMood(currentMood);
            Save();
        }

        // An opener is an utterance, not a model request. Keep the last actual
        // context trace, mood and notes. Reopening the same wish cannot duplicate it.
        internal bool RecordDateOpening(int girl, string id, string line, DateTime at)
        {
            if (SaveFailed || !Guid.TryParseExact(id, "N", out _) || !LovePlusCompanionSelf.SpokenLine(line)) return false;
            var mem = ForGirl(girl);
            if (mem.floors.Any(f => f.id == id)) return false;
            var floor = new LovePlusAiFloor {
                id = id, number = ++mem.lastFloor, channel = "约会", sent = "", received = line,
                atTicks = at.Ticks, at = at.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            };
            mem.floors.Add(floor);
            Save();
            if (!SaveFailed) return true;
            mem.floors.Remove(floor);
            mem.lastFloor--;
            return false;
        }

        public void RecordTurn(int girl, string userInput, string replyText, string memoryNote, string mood,
            LovePlusContextTrace trace = null, string channel = "通信", string displayed = null, DateTime? at = null,
            string impression = null)
        {
            var mem = ForGirl(girl);
            var id = trace?.current ?? Guid.NewGuid().ToString("N");
            trace?.Complete(id, mem.context);
            mem.context = trace;
            var when = at ?? DateTime.Now;
            mem.floors.Add(new LovePlusAiFloor {
                id = id, number = ++mem.lastFloor, channel = channel,
                impression = channel == "通信" ? null : impression == "off" ? "off" : LovePlusCompanionImpression.Validate(impression),
                atTicks = when.Ticks, at = when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), sent = displayed ?? userInput, received = replyText
            });
            mem.last_visit_utc = DateTime.UtcNow.ToString("O");
            if (!string.IsNullOrEmpty(mood))
                mem.last_mood = LovePlusAiMoodState.NormalizeMood(mood);

            var candidateNote = SanitizeNote(memoryNote) ?? TryExtractHeuristicNote(userInput);
            if (!string.IsNullOrEmpty(candidateNote))
            {
                AddNoteInternal(mem, candidateNote);
                mem.noteSources[candidateNote] = id;
            }

            // Only the standalone title room uses compact topics. Linked conversations
            // always retrieve original floors, including ones written by older versions.
            if (channel == "通信") RememberTopic(mem, id, userInput, replyText);
            Save();
        }

        static void RememberTopic(LovePlusAiHeroineMemory mem, string id, string userInput, string replyText)
        {
            var cleanUser = TrimCompact(userInput, 36);
            var cleanReply = TrimCompact(replyText, 42);
            if (!string.IsNullOrWhiteSpace(userInput) && !string.IsNullOrEmpty(cleanUser) &&
                !userInput.StartsWith("（动作互动：", StringComparison.Ordinal) &&
                !cleanUser.StartsWith("（动作互动：", StringComparison.Ordinal))
            {
                var topic = "玩家：「" + cleanUser + "」→ 她：「" + cleanReply + "」";
                mem.recent_topics.RemoveAll(t => string.Equals(t, topic, StringComparison.Ordinal));
                mem.recent_topics.Add(topic);
                mem.topicSources[topic] = id;
                while (mem.recent_topics.Count > MaxRecentTopics)
                {
                    mem.topicSources.Remove(mem.recent_topics[0]);
                    mem.recent_topics.RemoveAt(0);
                }
            }
        }

        public bool DeleteFloor(int girl, string id)
        {
            if (unreadable || string.IsNullOrEmpty(id)) return false;
            var mem = ForGirl(girl);
            bool removedLatest = mem.floors.LastOrDefault(f => !f.HerOpening)?.id == id;
            if (mem.floors.RemoveAll(f => f.id == id) == 0) return false;
            if (removedLatest) mem.last_mood = LovePlusAiMoodState.Calm;
            LovePlus.Scenario.LovePlusLongMemory.ForgetSource(FilePath + ".memory","t." + id);
            mem.context?.Forget(id);
            void RemoveSource(List<string> values, Dictionary<string, string> sources)
            {
                foreach (var key in new List<string>(sources.Keys))
                    if (sources[key] == id) { values.Remove(key); sources.Remove(key); }
            }
            RemoveSource(mem.recent_topics, mem.topicSources);
            RemoveSource(mem.notes, mem.noteSources);
            Save();
            if (!SaveFailed) return true;
            document = LoadOrCreate(filePath, out _);
            return false;
        }

        public void AppendAfterText(int girl, string id, string text)
        {
            var list = ForGirl(girl).floors;
            if (list.Count == 0 || list[list.Count - 1].id != id) return;
            list[list.Count - 1].received += "\n" + text;
            Save();
        }

        public void UpdateAppearanceMemory(int girl, (int family, int style)? hairOverride, byte? hairColorOverride, string outfitLabel,
            string appearance = null)
        {
            var mem = ForGirl(girl);
            mem.saved_hair_family = hairOverride?.family;
            mem.saved_hair_style = hairOverride?.style;
            mem.saved_hair_color = hairColorOverride;
            mem.last_appearance = TrimCompact(appearance, 100);
            if (!string.IsNullOrWhiteSpace(outfitLabel))
                mem.last_outfit_label = TrimCompact(outfitLabel, 40);
            Save();
        }

        public bool AddNote(int girl, string note)
        {
            var clean = SanitizeNote(note);
            if (string.IsNullOrEmpty(clean)) return false;
            var mem = ForGirl(girl);
            AddNoteInternal(mem, clean);
            Save();
            return true;
        }

        public void ClearGirl(int girl)
        {
            if (girl < 0 || girl > 2) throw new ArgumentOutOfRangeException(nameof(girl));
            EnsureValidDocument();
            document.heroines[girl] = new LovePlusAiHeroineMemory
            {
                visit_count = 1,
                last_visit_utc = DateTime.UtcNow.ToString("O")
            };
            Save();
        }

        public void Save()
        {
            if (unreadable) return;
            try
            {
                EnsureValidDocument();
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = filePath + ".tmp";
                using (var output = File.CreateText(tmp))
                    JsonSerializer.CreateDefault().Serialize(output, document);
                if (File.Exists(filePath)) File.Replace(tmp, filePath, null);
                else File.Move(tmp, filePath);
                SaveFailed = false;
            }
            catch (Exception error)
            {
                SaveFailed = true;
                Debug.LogWarning("AI memory save skipped: " + error.GetType().Name);
            }
        }

        private static void AddNoteInternal(LovePlusAiHeroineMemory mem, string clean)
        {
            mem.notes ??= new List<string>();
            mem.notes.RemoveAll(existing =>
                string.Equals(existing, clean, StringComparison.OrdinalIgnoreCase) ||
                existing.Contains(clean) && existing.Length <= clean.Length + 4);
            mem.notes.Add(clean);
            while (mem.notes.Count > MaxNotes)
                mem.notes.RemoveAt(0);
            foreach (var key in new List<string>(mem.noteSources.Keys))
                if (!mem.notes.Contains(key)) mem.noteSources.Remove(key);
        }

        public static string SanitizeNote(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Replace("\r", "").Replace("\n", " ").Trim();
            if (s.Length < 2 || string.Equals(s, "null", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "无", StringComparison.Ordinal))
                return null;
            return s.Length <= 80 ? s : s.Substring(0, 80);
        }

        public static string TryExtractHeuristicNote(string userInput)
        {
            if (string.IsNullOrWhiteSpace(userInput)) return null;
            var text = userInput.Trim();
            if (text.Contains("?") || text.Contains("？") || text.StartsWith("（动作互动：", StringComparison.Ordinal))
                return null;
            var match = Regex.Match(text,
                @"(?:请记住|你要记住|记住哦|我最喜欢|我喜欢吃|我不喜欢|我养了[^，。！？]{1,20}|起名叫[^，。！？]{1,12}|我叫[^，。！？]{1,10}|叫我[^，。！？]{1,10}|我的生日是[^，。！？]{1,16})([^。！？]{0,24})",
                RegexOptions.CultureInvariant);
            if (!match.Success) return null;
            return SanitizeNote("玩家曾提到：" + TrimCompact(text, 60));
        }

        private static string TrimCompact(string s, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var clean = s.Replace("\r", "").Replace("\n", " ").Trim();
            return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen) + "…";
        }

        private void EnsureValidDocument()
        {
            document ??= new LovePlusAiMemoryDocument();
            document.schema = "loveplus-ai-memory-v1";
            if (document.heroines == null || document.heroines.Length != 3)
            {
                var next = new LovePlusAiHeroineMemory[3];
                for (var i = 0; i < 3; i++)
                    next[i] = document.heroines != null && i < document.heroines.Length && document.heroines[i] != null
                        ? document.heroines[i]
                        : new LovePlusAiHeroineMemory();
                document.heroines = next;
            }
            for (var i = 0; i < 3; i++)
            {
                document.heroines[i] ??= new LovePlusAiHeroineMemory();
                document.heroines[i].notes ??= new List<string>();
                document.heroines[i].recent_topics ??= new List<string>();
                document.heroines[i].floors ??= new List<LovePlusAiFloor>();
                document.heroines[i].topicSources ??= new Dictionary<string, string>();
                document.heroines[i].noteSources ??= new Dictionary<string, string>();
            }
        }

        private static LovePlusAiMemoryDocument LoadOrCreate(string path, out bool unreadable)
        {
            unreadable = false;
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var parsed = JsonConvert.DeserializeObject<LovePlusAiMemoryDocument>(File.ReadAllText(path));
                    if (parsed?.heroines?.Length == 3) return parsed;
                    unreadable = true;
                }
            }
            catch
            {
                // Never overwrite a file we failed to load with an empty conversation.
                unreadable = true;
            }
            return new LovePlusAiMemoryDocument();
        }
    }
}
