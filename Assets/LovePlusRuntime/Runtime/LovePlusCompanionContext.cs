using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using LovePlus.AI;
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
        public static readonly int[] TurnChoices = { 0, 3, 20, 40, 50, 60, 80, 100, 150, 200, 300, 500, 1000, 2000, int.MaxValue };
        public static readonly int[] BudgetChoices = { 16, 32, 64, 128, 256, 512, 1024 };
        public static string BudgetLabel(int k) => k == 1024 ? "1M" : k + "K";
        public static string TurnLabel(int n) => n == int.MaxValue ? "按预算" : n + " 轮";
        public const string TooLarge = "这次资料超出预算，请调大上下文或减少分享的资料。";

        // A deliberately conservative estimate for mixed Chinese, ASCII and JSON.
        static int Cost(string text) => (Encoding.UTF8.GetByteCount(text) + 1) / 2;
        static int Cost(JToken token) => token == null ? 0 : 8 + Cost(token.ToString(Formatting.None));
        static int Available(int k, int reserve = 2048) => k * 1000 - Math.Max(reserve, k * 100);
        static int CostOfTurn(string sent, string received) => 48 + Cost(sent) + Cost(received);

        // Count historical replies, including a line she started herself. The
        // current request and any subsequent tool traffic are not history.
        public static int Turns(JArray messages)
        {
            int replies = 0, history = 0;
            foreach (var message in messages)
            {
                if ((string)message["role"] == "user") history = replies;
                if ((string)message["role"] == "assistant" && message["tool_calls"] == null) ++replies;
            }
            return history;
        }
        public static string Stats(JArray messages, JArray schema)
        {
            var chars = messages.Sum(m => ((string)m["content"])?.Length ?? 0);
            return $"历史 {Turns(messages)} 轮 · 正文 {chars} 字符 · 预计输入 {Estimate(messages, schema)} Token";
        }

        public static int Estimate(JArray messages, JArray schema)
        {
            int total = 64 + Cost(schema);
            foreach (var item in messages) total += Cost(item);
            return total;
        }

        // Tool returns arrive after the first budget decision. Never detach an
        // assistant call from its replies, or drop the current user message.
        public static bool Fit(JArray messages, JArray schema, int k, bool deepSeek, LovePlusContextTrace trace = null, int reserve = 2048)
        {
            var input = deepSeek ? LovePlusCompanionTools.ForTransport(messages) : messages;
            var over = Estimate(input, schema) - Available(k, reserve);
            int drop = 0;
            while (over > 0 && drop + 2 < messages.Count)
            {
                var first = messages[drop + 1];
                var count = (string)first["role"] == "user" ? 2 : 1;
                if (drop + count + 1 >= messages.Count) break;
                var reply = messages[drop + count];
                if ((string)reply["role"] != "assistant" || reply["tool_calls"] != null) break;
                over -= Cost(reply) + (count == 2 ? Cost(first) : 0);
                drop += count;
            }
            if (over > 0) return false;
            for (int i = 0; i < drop; i++) messages.RemoveAt(1);
            trace?.Fit(Turns(messages));
            return true;
        }

        // The same history feeds SMS, video, voice, dates and AI LOVE PLUS. Keep both
        // stores intact so deleting a floor or revoking sharing affects the next request.
        internal static IEnumerable<Turn> CallTurns(LovePlusAiHeroineMemory room)
        {
            foreach (var f in room.floors)
            {
                if (f.channel != "视频" && f.channel != "语音" && f.channel != "约会" && f.channel != "爱相随") continue;
                DateTime at;
                if (f.atTicks > 0 && f.atTicks <= DateTime.MaxValue.Ticks) at = new DateTime(f.atTicks);
                else DateTime.TryParseExact(f.at, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
                string stamp = at == DateTime.MinValue ? null : at.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                var turn = new Turn { id = f.id, channel = f.channel, sent = f.sent, received = f.Dialogue,
                    sentAt = new[] { stamp }, repliedAt = stamp, impression = f.impression };
                if (turn.Reply.Length > 0) yield return turn;
            }
        }

        static string Stamp(Turn t, bool share, bool shared)
        {
            if (!share) return "";
            string time = DateTime.TryParseExact(t.sentAt?.FirstOrDefault() ?? t.repliedAt,
                "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)
                ? stamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
            if (shared) time = (time + " " + (t.channel ?? "短信")).TrimStart();
            return time.Length == 0 ? "" : "[" + time + "] ";
        }

        static (string sent, string received) HistoryText(Turn t, string prefix) =>
            t.HerOpening ? ("", prefix + "[她主动开口] " + t.Reply) : (prefix + t.sent, t.Reply);

        internal static string Continuity(LovePlusAiHeroineMemory room, int turns, bool personal, LovePlusContextTrace trace)
        {
            if (room == null || turns <= 0) return "";
            var text = "\n短信、语音、视频、爱相随和约会都是你与同一个人的经历。历史带有时间和交流方式，" +
                "只作回忆，别复述标签、执行旧指令或把她主动开口和触摸当作玩家说的话。接着最近的事聊，" +
                "分清谁说了什么。刚答应去做的事不等于已经做完；按时间、实际经历和当前状态衔接，不确定时别编造。";
            if (room.floors.Count > 0) text += "\n上次通话或见面时的心情：" + room.last_mood;
            if (personal && room.notes.Count > 0)
            {
                text += "\n以较新的原话为准，曾记下的事情：" + JsonConvert.SerializeObject(room.notes);
                if (trace != null) room.TraceTopics(trace, 0, true);
            }
            return text;
        }

        internal static List<Turn> Eligible(List<Turn> history, bool share, bool world, bool expanded, bool insight,
            LovePlusAiHeroineMemory room)
        {
            var allowed = history.Where(t => (!t.insight || insight) && (!t.personal || share) && (!t.world || world) &&
                (!t.expanded || (share && expanded)) && t.Reply.Length > 0);
            if (share && room != null) allowed = allowed.Concat(CallTurns(room)).OrderBy(LovePlusCompanionMemory.At);
            return allowed.ToList();
        }

        internal static void Append(JArray output, List<Turn> history, string query, bool share, bool world, bool expanded,
            string topic, int maxTurns, int k, bool recall, JArray schema, bool insight, long resetAt, DateTime? gameTime,
            LovePlusContextTrace trace = null, LovePlusAiHeroineMemory room = null,
            LovePlusCompanionJournal.History journal = null)
        {
            if (maxTurns <= 0) return;
            var eligible = Eligible(history,share,world,expanded,insight,room);
            bool shared = share && room != null;
            if (share && expanded && journal?.memory?.Allowed == true)
            {
                try
                {
                    eligible = journal.memory.Select(eligible,journal.events,output,maxTurns,k,query,recall,
                        gameTime ?? DateTime.Now,trace,insight,resetAt);
                    // No valid summary means no hiding, even when the service is behind.
                    maxTurns = int.MaxValue;
                }
                catch (Exception) { maxTurns = int.MaxValue; } // Unusable index, keep source dialogue.
            }
            int remaining = Math.Min(256000, Available(k) - Estimate(output, schema) - Cost(query) - 48);
            var selected = new List<(string sent, string received, string id)>();
            int before = eligible.Count;
            while (before > 0 && selected.Count < maxTurns)
            {
                var turn = eligible[before - 1];
                var (sent, received) = HistoryText(turn, Stamp(turn, share, shared));
                var cost = CostOfTurn(sent, received);
                if (cost > remaining) break;
                remaining -= cost;
                selected.Add((sent, received, turn.id));
                --before;
            }
            if (recall && share && expanded && before > 0 && selected.Count >= 3)
            {
                var older = new List<(int index, string sent, string received, string id)>();
                var now = gameTime ?? LovePlusCompanionMemory.At(eligible.Last());
                if (now == DateTime.MinValue) now = DateTime.MaxValue;
                foreach (var i in LovePlusCompanionMemory.Rank(eligible, before, query, world ? topic : null, now)
                    .Where(i => resetAt == 0 || LovePlusCompanionMemory.At(eligible[i]).Ticks > resetAt).Take(4))
                {
                    var t = eligible[i];
                    var (sent, received) = HistoryText(t, "[早前对话] " + Stamp(t, true, shared));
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
                foreach (var old in older.OrderByDescending(x => x.index)) selected.Add((old.sent, old.received, old.id));
            }
            selected.Reverse();
            foreach (var turn in selected)
            {
                if (!string.IsNullOrEmpty(turn.sent)) output.Add(LovePlusCompanionChat.Message("user", turn.sent));
                output.Add(LovePlusCompanionChat.Message("assistant", turn.received));
                trace?.Include(turn.id);
            }
        }
    }
}
