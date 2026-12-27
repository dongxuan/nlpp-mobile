using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Turn = LovePlus.Scenario.LovePlusCompanionJournal.Turn;

namespace LovePlus.Scenario
{
    // No secondary store. Rebuilding from authorized turns means forget/load/rollback
    // and permission changes apply equally to vectors, anchors and excerpts.
    public static class LovePlusCompanionMemory
    {
        static readonly string[][] Concepts = {
            new[] { "星空", "天象馆", "星星", "天文馆", "星座", "观星" },
            new[] { "动物园", "看动物", "熊猫", "山上动物园" },
            new[] { "水族馆", "海洋馆", "海豚", "看鱼" },
            new[] { "快餐", "肯德基", "汉堡", "炸鸡" },
            new[] { "甜品", "甜点", "蛋糕", "奶油", "布丁" },
            new[] { "面食", "打卤面", "面条", "拉面" },
            new[] { "圣诞", "平安夜" },
            new[] { "灯饰", "彩灯", "灯展", "点灯" },
            new[] { "发型", "扎发", "马尾", "披发", "扎起来", "披下来" },
            new[] { "穿搭", "衣服", "穿什么", "裙子", "打扮" },
            new[] { "礼物", "送你", "送我", "收到的", "贺礼" },
            new[] { "游戏", "五子棋", "下棋", "对战", "兵蜂", "功夫" },
            new[] { "读书", "图书馆", "书店", "小说" },
            new[] { "运动", "网球", "训练", "练球", "球拍" },
            new[] { "纪念日", "交往", "告白", "周年" },
            new[] { "生日", "生快", "庆生" }
        };

        public static IEnumerable<string> Anchors(string text) =>
            Concepts.Where(group => group.Any(text.Contains)).Select(group => group[0]);

        public static DateTime At(Turn turn) => DateTime.TryParseExact(turn.repliedAt ?? turn.sentAt?.FirstOrDefault(),
            "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : DateTime.MinValue;

        public static string Clip(string text, int length)
        {
            text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (text.Length <= length) return text;
            return text.Substring(0, char.IsHighSurrogate(text[length - 1]) ? length - 1 : length) + "…";
        }

        // Binary TF, inverse document frequency and a second, concept-level channel.
        static HashSet<int> Vector(string text)
        {
            var v = new HashSet<int>();
            for (int i = 1; i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i]))
                    v.Add((char.ToLowerInvariant(text[i - 1]) << 16) | char.ToLowerInvariant(text[i]));
            for (int i = 0; i < Concepts.Length; i++)
                if (Concepts[i].Any(text.Contains)) v.Add(i);
            return v;
        }

        static bool Temporary(string s) => s.Contains("今天") || s.Contains("这会") || s.Contains("暂时");
        static bool Durable(string s) => !Temporary(s) && (s.Contains("一直") || s.Contains("最喜欢") ||
            s.Contains("从来") || s.Contains("过敏") || s.Contains("以后") || s.Contains("改主意"));

        public static IEnumerable<int> Rank(List<Turn> turns, int before, string query, string topic, DateTime now)
        {
            if (before == 0) yield break;
            var request = Vector(query);
            if (request.Count == 0) yield break;
            var freq = request.ToDictionary(k => k, _ => 0);
            var hits = new List<(int index, int size, int[] common, double bonus)>();
            var corrected = new HashSet<string>();
            // Corrections in the recent window also supersede old candidates.
            // If a specific subject is found, do not pad the result with siblings
            // that only share the same general concept (e.g. cream vs cake).
            var specific = Concepts.SelectMany(g => g.Skip(1)).Where(query.Contains).ToArray();
            bool exact = false;
            for (int i = turns.Count - 1; i >= 0; i--)
            {
                var t = turns[i];
                var at = At(t);
                if (at > now) continue;
                var text = t.sent + "\n" + t.Reply;
                bool place = !string.IsNullOrEmpty(topic) && query.Contains(topic) && text.Contains(topic);
                bool date = at != DateTime.MinValue && query.Contains(at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                bool correction = !Temporary(t.sent) && (t.sent.Contains("现在喜欢") ||
                    t.sent.Contains("不再") || t.sent.Contains("改主意") || t.sent.Contains("现在不") ||
                    t.sent.Contains("以后不") || t.sent.Contains("说错了"));
                // Suppress superseded preferences on this exact subject, not every
                // memory under a broad anchor such as food or clothing.
                if (!date && corrected.Any(t.sent.Contains) &&
                    (Durable(t.sent) || t.sent.Contains("喜欢") || t.sent.Contains("不吃"))) continue;
                if (correction)
                    foreach (var group in Concepts)
                        foreach (var term in group)
                            if (t.sent.Contains(term)) corrected.Add(term);
                if (i >= before) continue;
                var v = Vector(text);
                int size = v.Count;
                v.IntersectWith(request);
                foreach (var n in v) freq[n]++;
                bool concept = v.Any(n => n >= 0 && n < Concepts.Length);
                if (!place && !date && !concept && v.Count < Math.Min(request.Count, 2)) continue;
                if (!date && Temporary(t.sent) && at != DateTime.MinValue && now.Date > at.Date &&
                    !query.Contains("那天") && !query.Contains("上次")) continue;
                if (specific.Any(text.Contains)) exact = true;
                hits.Add((i, size, v.ToArray(), (place ? 2 : 0) + (date ? 3 : 0) + (concept ? .35 : 0)));
            }
            double Weight(int k) => 1 + Math.Log((before + 1.0) / (freq[k] + 1.0));
            double norm = request.Sum(Weight);
            var shortlist = hits.Where(h => !exact || h.bonus >= 2 ||
                    specific.Any(turns[h.index].sent.Contains) || specific.Any(turns[h.index].Reply.Contains))
                .Select(h => (h.index, score: h.bonus +
                h.common.Sum(Weight) / Math.Sqrt(norm * (h.size - h.common.Length + h.common.Sum(Weight) + 1))))
                .Where(h => h.score >= .15).OrderByDescending(h => h.score).Take(24);
            double Rerank(int index, double score)
            {
                var t = turns[index];
                var at = At(t);
                var age = at == DateTime.MinValue ? (before - index) / 4.0 : (now - at).TotalDays;
                bool preference = Durable(t.sent);
                return score * (.42 + .58 * Math.Exp(-age / (preference ? 365 : 45))) +
                    (preference ? .16 : 0) + (t.sent.Contains(query) ? .4 : 0) + .1 / (before - index);
            }
            var seen = new HashSet<string>();
            foreach (var hit in shortlist.OrderByDescending(h => Rerank(h.index, h.score)))
                if (seen.Add(turns[hit.index].sent)) yield return hit.index;
        }

        // A dated, extractive story: no invented dialogue, no inference that a
        // suggestion was accepted or an outing took place.
        public static IEnumerable<string> Digest(IEnumerable<Turn> turns, LovePlusContextTrace trace = null)
        {
            foreach (var day in turns.GroupBy(t => At(t).Date).OrderByDescending(g => g.Key).Take(5))
            {
                var last = day.Last();
                var topics = day.Reverse().SelectMany(t => Anchors(t.sent)).Distinct().Take(4);
                if (trace != null)
                {
                    var label = day.Key == DateTime.MinValue ? "日期未知的摘要" :
                        day.Key.ToString("yyyy年M月d日", CultureInfo.InvariantCulture) + "摘要";
                    foreach (var turn in day) trace.Digest(turn.id, label);
                }
                yield return day.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " · " +
                    string.Join("、", topics) + " · " + day.Count() + " 轮\n对方「" +
                    Clip(last.sent, 55) + "」\n你「" + Clip(last.Reply, 55) + "」";
            }
        }
    }
}
