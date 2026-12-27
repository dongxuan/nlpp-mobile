using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Note = LovePlus.Scenario.LovePlusCompanionLife.Note;

namespace LovePlus.Scenario
{
    public sealed partial class LovePlusCompanionWorld
    {
        // Only the player's intention persists. Rebuild progress after a reload,
        // reschedule, cancellation or real date, without writing game state.
        public sealed class Plan
        {
            public Note note;
            public string status, visit;
            public List<Idea> choices = new List<Idea>();
            internal string outstanding, eventInfo;
            internal bool backgroundOnly;
            internal string Details => note.text +
                (visit == null ? "" : (backgroundOnly ? "\n另有约会记录 · " : "\n实际记录 · ") + visit) +
                (outstanding == null ? "" : "\n尚待确认 · " + outstanding) +
                (eventInfo == null ? "" : "\n" + eventInfo);
            public string Display => note.target + " · " + status + "\n" + Details;
        }

        static string Iso(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // A convenience for the editable date field only. Never retarget a
        // confirmed plan on the next day or silently change an invalid date.
        public static string SuggestedDay(string text, DateTime today)
        {
            var iso = Regex.Match(text, @"(?<![0-9])[0-9]{4}-[0-9]{2}-[0-9]{2}");
            if (iso.Success) return iso.Value;
            var m = Regex.Match(text, @"(?<![0-9])(?:([0-9]{4})年)?(?:([0-9]{1,2})月)?([0-9]{1,2})[号日]");
            if (m.Success)
            {
                var year = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : today.Year;
                var month = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : today.Month;
                var day = int.Parse(m.Groups[3].Value);
                if (!m.Groups[2].Success && day < today.Day && today.Year < 9999)
                {
                    var next = today.AddMonths(1);
                    month = next.Month;
                    year = next.Year;
                }
                else if (!m.Groups[1].Success && month < today.Month) year++;
                return FormattableString.Invariant($"{year:D4}-{month:D2}-{day:D2}");
            }
            if (text.Contains("后天")) return Iso(today.AddDays(2));
            if (text.Contains("明天") || text.Contains("明晚") || text.Contains("明早")) return Iso(today.AddDays(1));
            if (text.Contains("今天") || text.Contains("今晚")) return Iso(today);
            return "";
        }

        static TimeSpan? PreferredTime(string text)
        {
            var time = Regex.Match(text, @"(?<![0-9])([01]?[0-9]|2[0-3])[:：]([0-5][0-9])(?![0-9])");
            int hour, minute = 0;
            if (time.Success)
            {
                hour = int.Parse(time.Groups[1].Value);
                minute = int.Parse(time.Groups[2].Value);
            }
            else
            {
                var spoken = Regex.Match(text, @"(?:上午|下午|早上|晚上|中午|傍晚|明晚|今晚)\s*([01]?[0-9]|2[0-3]|十一|十二|[一二两三四五六七八九十])点(半|[0-5]?[0-9]分?)?(?!心)");
                if (!spoken.Success) return null;
                var part = spoken.Groups[1].Value.Replace('两', '二');
                if (!int.TryParse(part, out hour))
                    hour = part == "十一" ? 11 : part == "十二" ? 12 : "〇一二三四五六七八九十".IndexOf(part[0]);
                var minutes = spoken.Groups[2].Value.TrimEnd('分');
                if (minutes.Length > 0) minute = minutes == "半" ? 30 : int.Parse(minutes);
            }
            if (hour < 12 && new[] { "下午", "晚上", "傍晚", "明晚", "今晚" }.Any(text.Contains)) hour += 12;
            return new TimeSpan(hour, minute, 0);
        }

        static int PreferredBands(string text)
        {
            var time = PreferredTime(text);
            if (time.HasValue) return 1 << LovePlusLoverTelephoneRules.TimeBandForHour(time.Value.Hours);
            if (text.Contains("上午") || text.Contains("早上") || text.Contains("明早")) return 4;
            if (text.Contains("下午")) return 24;
            if (text.Contains("晚上") || text.Contains("傍晚") || text.Contains("明晚") || text.Contains("今晚")) return 32;
            return 60;
        }

        string Destination(string text) => places.Where(p => !p.meal && !string.IsNullOrEmpty(p.name) &&
            LovePlusDateStops.Mentions(text, p.name)).OrderByDescending(p => p.name.Length).Select(p => p.name).FirstOrDefault();

        public IEnumerable<Place> Meals(string text)
        {
            var meals = places.Where(p => p.meal).ToList();
            var named = meals.Where(p => text.Contains(p.name) || (text.Length > 0 && p.Display.Contains(text))).ToList();
            if (named.Count != 0) return named;
            var areas = places.Where(p => text.Contains(p.name) || (!string.IsNullOrEmpty(p.area) && text.Contains(p.area)))
                .Select(p => p.area).ToList();
            if (areas.Count > 0) return meals.Where(p => areas.Contains(p.area));
            if (new[] { "肯德基", "汉堡", "炸鸡", "快餐" }.Any(text.Contains))
                return meals.Where(p => p.Display.Contains("快餐") || p.Display.Contains("汉堡"));
            return Array.Empty<Place>();
        }

        public IEnumerable<Plan> PlansFor(LovePlusCompanionLife life, IEnumerable<string> events)
        {
            var notes = life.notes.Where(n => n.Dated).OrderBy(n => n.done)
                .ThenBy(n => string.CompareOrdinal(n.target, Date) < 0).ThenBy(n => n.target, StringComparer.Ordinal);
            var reviews = LovePlusDateReview.From(events, now).ToLookup(r => r.Target);
            var sharedDays = new HashSet<string>(notes.GroupBy(n => n.target).Where(g => g.Count() > 1).Select(g => g.Key));
            foreach (var n in notes)
            {
                var plan = new Plan { note = n };
                var slot = days.FirstOrDefault(d => Iso(d.date) == n.target);
                var visits = reviews[n.target];
                if (n.done) plan.status = "已手动完成";
                else if (n.tentative) plan.status = "商量中";
                else if (bookedTime.HasValue && Iso(bookedTime.Value) == n.target)
                {
                    var spot = Destination(n.text);
                    var time = PreferredTime(n.text);
                    var matches = (spot == null || places.Any(p => p.name == spot && p.spot == bookedSpot)) &&
                        (!time.HasValue || time == bookedTime.Value.TimeOfDay) &&
                        (PreferredBands(n.text) & (1 << LovePlusLoverTelephoneRules.TimeBandForHour(bookedTime.Value.Hour))) != 0;
                    plan.status = (matches ? "当天已预约 " : "当天预约与计划有出入 ") + booking;
                }
                else if (visits.Any())
                {
                    var visit = visits.FirstOrDefault(v => v.Evidence(n.text) != null) ?? visits.First();
                    plan.visit = visit.Evidence(n.text);
                    plan.outstanding = visit.OpenQuestion(n.text, this);
                    plan.status = plan.visit == null ? "约会过，这件事待确认" :
                        plan.outstanding == null ? "有相关记录，待回顾" : "有部分记录";
                    if (plan.visit == null && !sharedDays.Contains(n.target))
                    {
                        plan.backgroundOnly = true;
                        plan.visit = visit.Entry;
                    }
                }
                else if (string.CompareOrdinal(n.target, Date) < 0) plan.status = "日期已过，待回顾";
                else if (!string.IsNullOrEmpty(slot?.appointment)) plan.status = "当天另有安排 " + slot.appointment;
                else if (!string.IsNullOrEmpty(booking)) plan.status = "等已有约会结束";
                else if (slot == null) plan.status = "临近再查日程";
                else if (!reserve || !slot.bands.HasValue) plan.status = "暂时无法确认时段";
                else
                {
                    plan.choices = Ideas(n.text, n.target);
                    plan.status = plan.choices.Count > 0 ? "可以商量预约" : "暂无合适时段或地点";
                }
                if (!n.done && !n.tentative && slot != null && !visits.Any() &&
                    LovePlusDateStops.Activity(n.text) is string activity && activity != "看电影")
                {
                    var programme = slot.programmes.FirstOrDefault(title => title.Contains(activity));
                    plan.eventInfo = programme != null ? "当天节目表 · " + programme :
                        slot.calendar?.Contains(activity) == true ? "当日日历 · " + activity :
                        "还没在当天日历或节目表里查到「" + activity + "」";
                }
                yield return plan;
            }
        }
    }
}
