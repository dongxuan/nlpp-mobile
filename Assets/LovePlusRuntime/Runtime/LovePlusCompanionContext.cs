using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Turn = LovePlus.Scenario.LovePlusCompanionJournal.Turn;

namespace LovePlus.Scenario
{
    // Chat-completions providers do not share a tokenizer. Budget the complete
    // input locally, leave headroom for replies and show provider usage separately.
    public static class LovePlusCompanionContext
    {
        public const int DefaultTurns = 200, DefaultK = 64;
        public static readonly int[] TurnChoices = { 0, 3, 50, 100, 200, 500, 1000, int.MaxValue };
        public static readonly int[] BudgetChoices = { 16, 32, 64, 128, 256, 512, 1024 };
        public static string BudgetLabel(int k) => k == 1024 ? "1M" : k + "K";
        public static string TurnLabel(int n) => n == int.MaxValue ? "按预算" : n + " 楼";
        public const string TooLarge = "这次资料超出预算，请调大上下文或减少分享的资料。";

        // A deliberately conservative estimate for mixed Chinese, ASCII and JSON.
        static int Cost(string text) => (Encoding.UTF8.GetByteCount(text) + 1) / 2;
        static int Cost(JToken token) => token == null ? 0 : 8 + Cost(token.ToString(Formatting.None));
        static int Available(int k) => k * 1000 - Math.Max(2048, k * 100);
        static int CostOfTurn(string sent, string received) => 48 + Cost(sent) + Cost(received);

        public static int Turns(JArray messages) => Math.Max(0, messages.Count(m => (string)m["role"] == "user") - 1);
        public static string Stats(JArray messages, JArray schema)
        {
            var chars = messages.Sum(m => ((string)m["content"])?.Length ?? 0);
            return $"历史 {Turns(messages)} 楼 · 正文 {chars} 字符 · 预计输入 {Estimate(messages, schema)} Token";
        }

        public static int Estimate(JArray messages, JArray schema)
        {
            int total = 64 + Cost(schema);
            foreach (var item in messages) total += Cost(item);
            return total;
        }

        // Tool returns arrive after the first budget decision. Never detach an
        // assistant call from its replies, or drop the current user message.
        public static bool Fit(JArray messages, JArray schema, int k, bool deepSeek, LovePlusContextTrace trace = null)
        {
            var input = deepSeek ? LovePlusCompanionTools.ForTransport(messages) : messages;
            var over = Estimate(input, schema) - Available(k);
            int drop = 0;
            while (over > 0 && drop + 3 < messages.Count && (string)messages[drop + 1]["role"] == "user" &&
                (string)messages[drop + 2]["role"] == "assistant" && messages[drop + 2]["tool_calls"] == null)
            {
                over -= Cost(messages[drop + 1]) + Cost(messages[drop + 2]);
                drop += 2;
            }
            if (over > 0) return false;
            for (int i = 0; i < drop; i++) messages.RemoveAt(1);
            trace?.Fit(Turns(messages));
            return true;
        }

        static string Stamp(Turn t, bool share)
        {
            var at = t.sentAt?.FirstOrDefault();
            return share && DateTime.TryParseExact(at, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var stamp) ? "[" + stamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "] " : "";
        }

        // Sparse character pairs work offline across Chinese and Latin text.
        // Match only authorized turns. Place and explicit date matches outrank
        // incidental word overlap. No index or inferred profile survives deletion.
        static HashSet<int> Pairs(string text)
        {
            var set = new HashSet<int>();
            AddPairs(set, text);
            return set;
        }

        static void AddPairs(HashSet<int> set, string text)
        {
            int prev = -1;
            foreach (var c in text)
            {
                if (!char.IsLetterOrDigit(c)) { prev = -1; continue; }
                int next = char.ToLowerInvariant(c);
                if (prev >= 0) set.Add((prev << 16) | next);
                prev = next;
            }
        }

        // Extract original sentences without inventing a summary or turning
        // the assistant's guesses into facts. Preserve separate speaker roles.
        static string Excerpt(string text, HashSet<int> query)
        {
            if (text.Length <= 160) return text;
            var lines = text.Split(new[] { '\n', '。', '！', '？' }, StringSplitOptions.RemoveEmptyEntries);
            var best = lines.OrderByDescending(s => Pairs(s).Count(query.Contains)).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(best)) best = text;
            if (best.Length <= 160) return best;
            int at = 0;
            for (int i = 1; i < best.Length; i++)
                if (query.Contains((char.ToLowerInvariant(best[i-1]) << 16) | char.ToLowerInvariant(best[i])))
                { at = Math.Max(0, Math.Min(i - 60, best.Length - 160)); break; }
            if (char.IsLowSurrogate(best[at])) at++;
            int length = Math.Min(160, best.Length - at);
            if (char.IsHighSurrogate(best[at + length - 1])) length--;
            return (at > 0 ? "…" : "") + best.Substring(at, length) + (at + length < best.Length ? "…" : "");
        }

        internal static void Append(JArray output, List<Turn> history, string query, bool share, bool world, bool expanded,
            string topic, int maxTurns, int k, bool recall, JArray schema, bool insight, long resetAt, DateTime? gameTime,
            LovePlusContextTrace trace = null)
        {
            if (maxTurns <= 0) return;
            var eligible = history.Where(t => (!t.insight || insight) && (!t.personal || share) && (!t.world || world) &&
                (!t.expanded || (share && expanded)) && t.Reply.Length > 0).ToList();
            int remaining = Available(k) - Estimate(output, schema) - Cost(query) - 48;
            var selected = new List<(string sent, string received, string id, bool excerpt)>();
            int before = eligible.Count;
            while (before > 0 && selected.Count < maxTurns)
            {
                var turn = eligible[before - 1];
                var sent = Stamp(turn, share) + turn.sent;
                var cost = CostOfTurn(sent, turn.Reply);
                if (cost > remaining) break;
                remaining -= cost;
                selected.Add((sent, turn.Reply, turn.id, false));
                --before;
            }
            if (recall && share && expanded && before > 0 && selected.Count >= 3)
            {
                var older = new List<(int index, string sent, string received, string id)>();
                var words = Pairs(query);
                var now = gameTime ?? LovePlusCompanionMemory.At(eligible.Last());
                if (now == DateTime.MinValue) now = DateTime.MaxValue;
                foreach (var i in LovePlusCompanionMemory.Rank(eligible, before, query, world ? topic : null, now)
                    .Where(i => resetAt == 0 || LovePlusCompanionMemory.At(eligible[i]).Ticks > resetAt).Take(4))
                {
                    var t = eligible[i];
                    var sent = "[早前对话摘录] " + Stamp(t, true) + Excerpt(t.sent, words);
                    var received = Excerpt(t.Reply, words);
                    int cost = CostOfTurn(sent, received);
                    if (selected.Count + older.Count >= maxTurns || remaining < cost)
                    {
                        if (selected.Count <= 2) break;
                        var last = selected[selected.Count - 1];
                        int freed = CostOfTurn(last.sent, last.received);
                        if (remaining + freed < cost) continue;
                        remaining += freed;
                        selected.RemoveAt(selected.Count - 1);
                    }
                    remaining -= cost;
                    older.Add((i, sent, received, t.id));
                }
                foreach (var old in older.OrderByDescending(x => x.index)) selected.Add((old.sent, old.received, old.id, true));
            }
            selected.Reverse();
            foreach (var turn in selected)
            {
                output.Add(LovePlusCompanionChat.Message("user", turn.sent));
                output.Add(LovePlusCompanionChat.Message("assistant", turn.received));
                trace?.Include(turn.id, turn.excerpt);
            }
        }
    }
}
