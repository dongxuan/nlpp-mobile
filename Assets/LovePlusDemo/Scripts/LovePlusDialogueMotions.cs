using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.AI;
using LovePlus.Content;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace LovePlus.Demo
{
    // One menu per turn. Never resolve a selector in a different actor/outfit slot.
    // Only measurements and labels are bundled. Clips come from the loaded game.
    internal sealed class LovePlusDialogueMotions
    {
#pragma warning disable 0649
        [Serializable]
        sealed class Row
        {
            public int group;
            public uint[][] slots;
            public string title, entryPose, exitPose, posture;
            public string[] tags, moods;
            public float travel, yaw, seconds;
            public float pitch = -1; // Peak downward angle over the whole clip, in degrees.
            public float[] head, faceYaw;
            public bool safe, @checked;
        }

        [Serializable]
        sealed class Index { public int version; public Row[] rows; }
#pragma warning restore 0649

        static Row[][] lookup;
        static Row[][] Load()
        {
            if (lookup != null) return lookup;
            var result = new Row[9][];
            for (int i = 0; i < 9; ++i) result[i] = new Row[LovePlusAiPerformanceCatalog.MotionCount];
            try
            {
                var file = LovePlusResources.Load<TextAsset>("LovePlusAiMotionHints");
                if (file == null) throw new FormatException();
                var data = JsonConvert.DeserializeObject<Index>(file.text);
                if (data?.version != 1 || data.rows == null) throw new FormatException();
                foreach (var row in data.rows)
                {
                    if (row.slots?.Length != 9 || row.head?.Length != 8 || row.faceYaw?.Length != 2 ||
                        row.tags == null ||
                        row.moods == null || string.IsNullOrEmpty(row.title)) throw new FormatException();
                    for (int slot = 0; slot < 9; ++slot)
                        foreach (var id in row.slots[slot])
                        {
                            if (id >= result[slot].Length || result[slot][id] != null) throw new FormatException();
                            result[slot][id] = row;
                        }
                }
                if (result.Any(slot => slot.Contains(null))) throw new FormatException();
                return lookup = result;
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is NullReferenceException)
            {
                Debug.LogWarning("原生动作索引不可用，保留基础动作。");
                return lookup = Array.Empty<Row[]>();
            }
        }

        readonly int slot, variant;
        readonly Row[] rows;
        readonly uint? anchor;
        readonly Func<uint, bool> playable;
        readonly HashSet<Row> recent = new();
        readonly List<Row> pool = new();
        readonly Dictionary<Row, uint> resolved = new();
        readonly HashSet<Row> missing = new();
        internal readonly Dictionary<uint, string> Offered = new();
        internal int Count => pool.Count;
        internal bool Available => rows != null;

        internal LovePlusDialogueMotions(int girl, int variant, uint? anchor,
            IEnumerable<string> recent, Func<uint, bool> canPlay)
        {
            this.variant = variant;
            this.anchor = anchor;
            playable = canPlay;
            slot = variant * 3 + girl;
            if ((uint)girl >= 3 || (uint)variant >= 3 || slot >= Load().Length) return;
            rows = lookup[slot];
            if (anchor.HasValue && anchor.Value >= rows.Length) return;
            foreach (var used in recent ?? Array.Empty<string>())
                if (LovePlusAiPerformanceCatalog.TryMotion(used, out var id) ||
                    LovePlusAlpDirector.BodyMotions.TryGetValue(used, out id)) this.recent.Add(rows[id]);
            foreach (var row in rows.Distinct())
                if (Fits(row, anchor)) pool.Add(row);
        }

        // A deep bow can turn the entire shot into hair with almost no head translation.
        // Supine clips use a different basis. Original activity playback is never filtered.
        static bool Framed(Row row) => row.pitch >= 0 && (row.entryPose == "lie" ||
            row.pitch <= 32f && (row.entryPose != "floor" || row.head[6] <= .14f));

        internal static bool Framed(int girl, int variant, uint id)
        {
            int slot = variant * 3 + girl;
            return (uint)girl < 3 && (uint)variant < 3 && slot < Load().Length &&
                id < lookup[slot].Length && Framed(lookup[slot][id]);
        }

        bool Fits(Row row, uint? current)
        {
            if (!row.safe || !Framed(row) || row.posture == "行走" || row.entryPose != row.exitPose ||
                row.seconds < .65f || row.seconds > 8f || row.travel > .21f ||
                row.head[6] > .28f || row.head[7] > .21f) return false;
            if (!current.HasValue)
                return row.posture == "站姿" && row.entryPose == "stand" && row.yaw < 48 &&
                    Math.Abs(row.head[0]) < .17f && Math.Abs(row.head[1] - 1.33f) < .18f &&
                    Math.Abs(row.head[2]) < .18f && row != rows[LovePlusAiPerformanceCatalog.Idle] &&
                    row != rows[LovePlusAiPerformanceCatalog.Stand];
            if (current.Value >= rows.Length) return false;
            var origin = rows[current.Value];
            if (current != anchor || origin == row || origin.entryPose != origin.exitPose || row.entryPose != origin.entryPose ||
                row.posture != origin.posture || Math.Abs(row.yaw - origin.yaw) > 28 || row.travel > .14f) return false;
            // A seated side shot can have the same body axis as a frontal pose but a
            // 58-degree head turn. Match both ends, leaving the actual gesture free.
            if (origin.entryPose != "lie")
                for (int k = 0; k < 2; k++)
                    if (Mathf.Abs(Mathf.DeltaAngle(origin.faceYaw[k], row.faceYaw[k])) > 28f) return false;
            // A chair, floor cushion and bed have different origins even when a label says "坐".
            for (int k = 0; k < 6; k++)
                if (Math.Abs(row.head[k] - origin.head[k]) > .13f) return false;
            return true;
        }

        static string Feeling(string mood) => mood switch
        {
            "happy" => "开心", "affectionate" => "喜欢", "playful" => "调皮",
            "shy" => "害羞", "curious" => "好奇", "sulky" => "生气",
            "worried" => "担心", _ => "平静"
        };

        int Rank(Row row, string query, string feeling)
        {
            int match = 0;
            foreach (var word in row.tags)
                if (word.Length > 1 && query.Contains(word)) match = Math.Max(match, 90 + word.Length * 10);
            foreach (var word in row.moods)
                if (query.Contains(word)) match = Math.Max(match, 46);
            for (int i = 1; i < query.Length; i++)
                if (row.title.Contains(query.Substring(i - 1, 2))) match += 12;
            return match + (row.@checked ? 8 : 0) + (row.moods.Contains(feeling) ? 11 : 0) +
                (row.seconds <= 4 ? 3 : 0) - (recent.Contains(row) ? 35 : 0);
        }

        // Reserve some of the initial menu for each clause. The model can still decline,
        // choose one gesture, or request better candidates. Never execute free text.
        internal Dictionary<uint, string> OfferTurn(string line, string mood)
        {
            string query = (line ?? "").Trim();
            if (query.Length > 100) query = query.Substring(0, 100);
            var parts = System.Text.RegularExpressions.Regex.Split(query,
                @"然后|接着|随后|之后再|再(?=把|用|做|将|双|两|举|抬|捧|叉|挥|放|抱|伸|摸|低|转)|\bthen\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (parts.Length == 2 && parts.All(p => !string.IsNullOrWhiteSpace(p)))
            {
                foreach (string part in parts) Offer(part, mood, 6);
            }
            Offer(query, mood, 18, fillMenu: true);
            return Offered;
        }

        internal Dictionary<uint, string> Offer(string query, string mood, int limit = 18, int offset = 0, bool fillMenu = false)
        {
            var result = new Dictionary<uint, string>();
            query = (query ?? "").Trim();
            if (query.Length > 100) query = query.Substring(0, 100);
            var requested = LovePlusAiPerformanceCatalog.RequestedId(query, false);
            bool exact = LovePlusAiPerformanceCatalog.TryMotion(requested, out var number);
            // Common phrasings that share no bigram with the original movement labels.
            var lower = query.ToLowerInvariant();
            if (lower.Contains("hands on") && lower.Contains("hips")) query += " 双手叉腰";
            if (lower.Contains("cheeks") && lower.Contains("cup")) query += " 双手捧脸";
            if (lower.Contains("raise") && lower.Contains("hand") && !lower.Contains("left") ||
                query.Contains("举手") || query.Contains("举起右手") || query.Contains("举高右手"))
                query += " 高举右手";
            var feeling = Feeling(mood);
            foreach (var row in pool.OrderByDescending(r => exact && r == rows[number] ? int.MaxValue :
                         Rank(r, query, feeling)).ThenBy(r => r.group).Skip(Math.Max(0, offset)))
            {
                if ((fillMenu ? Offered.Count : result.Count) >= limit) break;
                if (missing.Contains(row)) continue;
                if (!resolved.TryGetValue(row, out var id))
                {
                    var ids = row.slots[slot];
                    if (exact && row == rows[number] && playable(number)) id = number;
                    else
                    {
                        int index = Array.FindIndex(ids, x => playable(x));
                        if (index < 0) { missing.Add(row); continue; }
                        id = ids[index];
                    }
                    resolved.Add(row, id);
                }
                string label = row.title + "（" + row.seconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "秒）";
                result[id] = Offered[id] = label;
            }
            return result;
        }

        internal bool Allows(uint id, int currentVariant, uint? current) =>
            currentVariant == variant && current.HasValue == anchor.HasValue && Offered.ContainsKey(id) &&
            Fits(rows[id], current) && playable(id);
        internal float Seconds(uint id) => Offered.ContainsKey(id) ? rows[id].seconds : 0;

        internal string Inspect(string name)
        {
            if (!LovePlusAiPerformanceCatalog.TryMotion(name, out var id) || !Offered.ContainsKey(id)) return "";
            var row = rows[id];
            return name + " " + row.posture + " " + Offered[id] + " " + string.Join("、", row.tags);
        }

        internal static string Describe(Dictionary<uint, string> menu) =>
            string.Join("\n", menu.Select(kv => LovePlusAiPerformanceCatalog.MotionId(kv.Key) + " " + kv.Value));

        internal static JObject SearchParameters() => new()
        {
            ["query"] = new JObject { ["type"]="string", ["description"]="动作或情绪关键词，例如捧脸、低头、害羞" },
            ["offset"] = new JObject { ["type"]="integer", ["minimum"]=0, ["description"]="每页12组，首页0，下一页12" }
        };

        internal string Query(string name, string arguments)
        {
            try
            {
                var args = JObject.Parse(arguments ?? "{}");
                if (name == "inspect_motion") return Inspect((string)args["id"]) is { Length: > 0 } detail ?
                    detail : "只能查看本轮已推荐的动作。";
                if (name == "search_motions" || name == "search_actions")
                {
                    int offset = Math.Max(0, Math.Min(Count, (int?)args["offset"] ?? 0));
                    return Describe(Offer((string)args["query"], null, 12, offset));
                }
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is ArgumentException || e is OverflowException) {}
            return "请按工具说明查询。";
        }
    }
}
