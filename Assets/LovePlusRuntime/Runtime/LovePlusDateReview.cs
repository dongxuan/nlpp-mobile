using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Note = LovePlus.Scenario.LovePlusCompanionLife.Note;

namespace LovePlus.Scenario
{
    // Read-through projection over the same journal the phone already shares.
    // Never turn a booking, a map click or a missing record into an outcome.
    internal sealed class LovePlusDateReview
    {
        const string Visited = "和你约会去过";
        const string Finished = "和你完成了一次约会";
        const string Original = "（原约定日 ";
        const string Format = "yyyy-MM-dd HH:mm";
        internal DateTime At { get; private set; }
        internal string Target { get; private set; }
        internal string Entry { get; private set; }
        static string Source(DateTime at) => "date." + at.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        readonly List<string> places = new();
        readonly List<string> dishes = new();
        LovePlusDateMeal proposed;
        string suggestedVisit;

        internal static string ForDay(string label, DateTime scheduled, DateTime executed)
        {
            if (label == null || scheduled.Date == executed.Date) return label;
            return label + Original + scheduled.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "）";
        }

        static bool Read(string entry, out DateTime at, out string target, out string fact)
        {
            at = default;
            target = fact = null;
            if (entry == null || entry.Length <= 17 || entry[16] != ' ' ||
                !DateTime.TryParseExact(entry.Substring(0,16), Format, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out at)) return false;
            target = entry.Substring(0,10);
            fact = entry.Substring(17);
            var split = fact.LastIndexOf(Original, StringComparison.Ordinal);
            if (split >= 0)
            {
                if (!fact.EndsWith("）", StringComparison.Ordinal)) return false;
                target = fact.Substring(split + Original.Length).TrimEnd('）');
                if (!Note.ParseDay(target, out _)) return false;
                fact = fact.Substring(0, split);
            }
            return fact == Finished || fact.StartsWith(Visited, StringComparison.Ordinal) ||
                fact.StartsWith(LovePlusDateStops.ProposalPrefix, StringComparison.Ordinal) ||
                fact.StartsWith(LovePlusDateMeal.ProposalPrefix, StringComparison.Ordinal) ||
                fact.StartsWith(LovePlusDateMeal.OrderPrefix, StringComparison.Ordinal);
        }

        internal static bool RecentFact(IEnumerable<string> events, string prefix, DateTime now, long resetAt) =>
            events.Any(entry => entry != null && entry.Length >= 17 + prefix.Length &&
                string.CompareOrdinal(entry, 17, prefix, 0, prefix.Length) == 0 &&
                Read(entry, out var at, out _, out _) && at.Ticks > resetAt && at <= now && (now - at).TotalDays < 14);

        internal static void Forget(LovePlusCompanionLife life, string entry)
        {
            if (life == null || entry == null) return;
            life.self?.Forget(LovePlusCompanionSelf.Source("e", entry), life);
            if (!Read(entry, out var at, out _, out _)) return;
            var key = Source(at);
            foreach (var letter in life.letters.Where(l => l.source == key ||
                l.source?.StartsWith(key + ".", StringComparison.Ordinal) == true).ToArray())
                life.ForgetSource(letter.source);
        }

        internal static void ForgetWish(LovePlusCompanionLife life, Note note)
        {
            if (note?.id == null) return;
            foreach (var letter in life.letters.Where(l => l.source?.StartsWith("date.", StringComparison.Ordinal) == true &&
                l.source.EndsWith("." + note.id, StringComparison.Ordinal)).ToArray())
                life.ForgetSource(letter.source);
        }

        internal static IEnumerable<LovePlusDateReview> From(IEnumerable<string> events, DateTime through)
        {
            var groups = new Dictionary<(DateTime, string), LovePlusDateReview>();
            foreach (var entry in events)
            {
                if (!Read(entry, out var at, out var target, out var fact) || at > through) continue;
                if (!groups.TryGetValue((at, target), out var visit))
                    groups[(at, target)] = visit = new LovePlusDateReview { At = at, Target = target };
                if (fact.StartsWith(LovePlusDateMeal.OrderPrefix, StringComparison.Ordinal))
                    visit.dishes.AddRange(fact.Substring(LovePlusDateMeal.OrderPrefix.Length).Split('、'));
                else if (fact.StartsWith(LovePlusDateMeal.ProposalPrefix, StringComparison.Ordinal))
                    visit.proposed = LovePlusDateMeal.ProposedDish(fact);
                else if (fact.StartsWith(LovePlusDateStops.ProposalPrefix, StringComparison.Ordinal))
                    visit.suggestedVisit = LovePlusDateStops.VisitedSuggestion(fact);
                else
                {
                    visit.Entry = entry;
                    if (fact != Finished) visit.places.AddRange(fact.Substring(Visited.Length).Split('、'));
                }
            }
            return groups.Values.Where(x => x.Entry != null).OrderByDescending(x => x.At);
        }

        internal string Evidence(string text)
        {
            var meal = LovePlusDateMeal.Find(new[] { text });
            var dish = meal == null ? null : dishes.FirstOrDefault(meal.MatchesDish);
            var stops = places.Where(p => LovePlusDateStops.Mentions(text, p)).Distinct().ToArray();
            var parts = new List<string>();
            if (stops.Length > 0) parts.Add(Visited + string.Join("、", stops));
            if (dish != null) parts.Add(LovePlusDateMeal.OrderPrefix + dish);
            return parts.Count == 0 ? null : Entry.Substring(0,17) + string.Join("，", parts);
        }

        internal string OpenQuestion(string text, LovePlusCompanionWorld world)
        {
            // Being at the cinema doesn't tell us which movie we saw.
            var activity = LovePlusDateStops.Activity(text);
            if (activity != null) return activity;
            var meal = LovePlusDateMeal.Find(new[] { text });
            if (meal?.Topic != null && !dishes.Any(meal.MatchesDish)) return meal.Topic;
            return world.places.FirstOrDefault(p => !p.meal && LovePlusDateStops.Mentions(text, p.name) &&
                !places.Contains(p.name))?.name;
        }

        internal string Message(LovePlusCompanionWorld world, LovePlusCompanionLife life, out string source)
        {
            source = Source(At);
            var dish = dishes.FirstOrDefault(d => d.Length > 0 && d.Length <= 20);
            var stop = places.LastOrDefault(p => p.Length > 0 && p.Length <= 20);
            var pending = life.notes.Where(n => n.Dated && n.id != null && n.target == Target && !n.done && !n.tentative)
                .Select(n => (n.id, wish: OpenQuestion(n.text, world)))
                .FirstOrDefault(item => !string.IsNullOrEmpty(item.wish) && item.wish.Length <= 20);
            var wish = pending.wish;
            if (wish != null) source += "." + pending.id;
            var lead = dish != null ? $"想起刚才点的{dish}了。" :
                stop != null ? $"刚才一起去{stop}，时间过得好快呀。" : "";
            if (wish != null)
                return lead + (world.girl switch
                {
                    0 => $"还有件事……之前说的{wish}，你还惦记着吗？",
                    1 => $"对了，之前说的{wish}，你还感兴趣吗？",
                    _ => $"对了，之前聊的{wish}，你现在怎么想呀？"
                });
            if (suggestedVisit != null) return world.girl switch
            {
                0 => $"刚才在{suggestedVisit}的时候，我偷偷松了口气。原来亲自选地方也挺开心的呢。",
                1 => $"今天我挑的{suggestedVisit}，你觉得怎么样？……我想听实话。",
                _ => $"谢谢你陪我去{suggestedVisit}。下次你想去哪儿，也要告诉我哦。"
            };
            var picked = proposed == null ? null : dishes.FirstOrDefault(d => d.Length <= 20 && proposed.MatchesDish(d));
            if (picked != null) return world.girl switch
            {
                0 => $"刚才我说想吃{proposed.Topic}，后来真的点了{picked}……下次换我听你挑，好吗？",
                1 => $"我就说了句想吃{proposed.Topic}，结果真点了{picked}啊。……嘿嘿。",
                _ => $"还记得刚才点的{picked}吗？我本来还有点不好意思说想吃什么呢。"
            };
            if (dish != null) return world.girl switch
            {
                0 => $"刚才点的{dish}……下次你还会选它吗？",
                1 => $"刚点的{dish}，你给几分呀？",
                _ => $"我还在想刚才点的{dish}呢。下次想换个口味吗？"
            };
            if (stop == null) return null;
            return world.girl switch
            {
                0 => $"刚才一起去{stop}，你最喜欢哪一段呀？",
                1 => $"{stop}还想再去吗？我想先听你说。",
                _ => $"刚刚一起去{stop}了呢。今天玩得开心吗？"
            };
        }
    }
}
