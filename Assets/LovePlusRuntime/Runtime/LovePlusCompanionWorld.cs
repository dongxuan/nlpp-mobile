using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LovePlus.Scenario
{
    // Projection for a single RT request. No save/session references cross into the model layer.
    public sealed partial class LovePlusCompanionWorld
    {
        public sealed class Day
        {
            public DateTime date;
            public string calendar, forecast, appointment;
            public byte? bands;
            public bool parkOpen;
            public string Display => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                " 周" + "日一二三四五六"[(int)date.DayOfWeek] + " " + calendar + " " + forecast +
                (string.IsNullOrEmpty(appointment) ? "" : " 已安排 " + appointment) +
                (bands == null ? "" : bands == 0 ? " 无普通预约时段" : " 可商量 " +
                    string.Join("/", Enumerable.Range(2, 4).Where(i => (bands.Value & 1 << i) != 0)
                        .Select(i => LovePlusLoverAppointmentTime.BandStartHours[i] + "时")));
        }

        public sealed class Place
        {
            public string name, area, info;
            public int spot;
            public bool accessible, avoid, favorite, meal;
            public string Display => area + " · " + name + (string.IsNullOrEmpty(info) ? "" : "（" + info + "）");
        }

        public sealed class Idea
        {
            public string id, label, route;
            public int spot;
            public DateTime when;
            public bool Same(Idea other) => other != null && route == other.route && spot == other.spot &&
                when == other.when && label == other.label;
        }

        public DateTime now;
        public int girl;
        public int? characterType;
        public int intimacy, feelingLevel = 2;
        public string outfit;
        public readonly Dictionary<int, string> belongings = new Dictionary<int, string>();
        public readonly List<string> gifts = new List<string>();
        public readonly List<string> presents = new List<string>();
        public bool reserve, meet, games;
        public string weather, mood, booking, availableGames;
        public DateTime? bookedTime;
        public int bookedSpot;
        public readonly List<Day> days = new List<Day>();
        public readonly List<Place> places = new List<Place>();
        public readonly List<string> news = new List<string>();
        public readonly List<string> records = new List<string>();
        public readonly List<string> stories = new List<string>();
        public string Date => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        public string Time => now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        public void Daily(LovePlusCompanionLife life, bool greet, IEnumerable<string> events = null)
        {
            var article = life.Browse(girl, Date, news);
            if (!greet || life.greetingDay == Date) return;
            string topic = null;
            var next = PlansFor(life, events ?? Array.Empty<string>()).FirstOrDefault(p => !p.note.reminded && p.choices.Count > 0);
            if (next != null)
            {
                next.note.reminded = true;
                var when = next.choices[0].when;
                var day = when.Date == now.Date ? "今天" : when.Date == now.Date.AddDays(1) ? "明天" : $"{when.Month}月{when.Day}日";
                topic = girl == 1 ? day + "要见面的事，还记得吧？几点碰头呀？" :
                    girl == 2 ? day + "见面的事，我们来定个时间吧？" : day + "一起出门的事……你几点方便呀？";
            }
            else if (!string.IsNullOrEmpty(days.FirstOrDefault()?.appointment)) topic = "还记得我们今天的安排吧？有点期待呢。";
            else if (weather == "雨") topic = "外面在下雨，出门记得带伞哦。";
            else if (weather == "雪") topic = "下雪了！你那边也看得到吗？";
            else if (article != null) topic = "刚在 TOWANO.NET 看到「" + article.Substring(11) + "」，你感兴趣吗？";
            else if (life.notes.Any(n => n.kind == LovePlusCompanionLife.Promise && !n.Dated && !n.done && !n.tentative))
                topic = "我们之前说好的事，什么时候一起去做呀？";
            life.Greet(girl, Date, topic);
        }

        public IEnumerable<Day> Relevant(string text)
        {
            var iso = Regex.Match(text, @"(?<![0-9])[0-9]{4}-[0-9]{2}-[0-9]{2}(?![0-9])");
            if (iso.Success) return days.Where(d => d.date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == iso.Value);
            var date = Regex.Match(text, @"(?<![0-9])(?:([0-9]{4})年)?(?:([0-9]{1,2})月)?([0-9]{1,2})[号日]");
            if (date.Success)
                return days.Where(d => d.date.Day == int.Parse(date.Groups[3].Value) &&
                    (!date.Groups[2].Success || d.date.Month == int.Parse(date.Groups[2].Value)) &&
                    (!date.Groups[1].Success || d.date.Year == int.Parse(date.Groups[1].Value)));
            if (text.Contains("后天")) return days.Skip(2).Take(1);
            if (text.Contains("明天") || text.Contains("明晚") || text.Contains("明早")) return days.Skip(1).Take(1);
            if (text.Contains("今天") || text.Contains("今晚") || text.Contains("现在")) return days.Take(1);
            if (text.Contains("周末")) return days.Where(d => d.date.DayOfWeek == DayOfWeek.Saturday ||
                d.date.DayOfWeek == DayOfWeek.Sunday).Take(2);
            var weekday = Regex.Match(text, "(下)?(?:周|星期|礼拜)([一二三四五六日天])");
            if (!weekday.Success) return days;
            var wanted = "日一二三四五六".IndexOf(weekday.Groups[2].Value.Replace('天', '日'));
            var monday = now.Date.AddDays(7 - ((int)now.DayOfWeek + 6) % 7);
            return days.Where(d => (int)d.date.DayOfWeek == wanted && (!weekday.Groups[1].Success || d.date >= monday)).Take(1);
        }

        public string Topic(string text) => places.Select(p => p.name)
            .Where(n => !string.IsNullOrEmpty(n) && n.Length >= 2 && text.Contains(n))
            .OrderByDescending(n => n.Length).FirstOrDefault();

        public string Plans()
        {
            var items = days.Where(d => !string.IsNullOrWhiteSpace(d.appointment))
                .Select(d => {
                    var date = d.date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var detail = d.appointment.Trim();
                    return detail.StartsWith(date, StringComparison.Ordinal) ? detail : date + " " + detail;
                }).ToList();
            if (!string.IsNullOrWhiteSpace(booking) && !items.Any(t => t.Contains(booking))) items.Insert(0, booking);
            return items.Count == 0 ? "目前没有查到正式安排" : string.Join("；", items);
        }

        public IEnumerable<Place> Search(string query, bool exact, Day day)
        {
            var likes = LovePlusCompanionLife.Interests(girl);
            var rain = day?.forecast?.Contains("雨") == true || day?.forecast?.Contains("雪") == true;
            bool Match(Place p) => query.Contains(p.name) || (!string.IsNullOrEmpty(p.area) && query.Contains(p.area)) ||
                (query.Length > 0 && p.Display.Contains(query));
            return places.Where(p => !exact || Match(p))
                .OrderByDescending(Match).ThenBy(p => p.avoid)
                .ThenBy(p => rain && LovePlusLoverDateDestinationRules.NeedsChangeWithoutMapOverrides(
                    2, p.spot, day.date.Month, 12, () => true))
                .ThenByDescending(p => p.favorite).ThenByDescending(p => likes.Any(p.name.Contains))
                .ThenByDescending(p => stories.Any(s => s.Contains(p.name)));
        }

        // Only make tentative suggestions. Never roll for her response or touch a draft.
        public List<Idea> Ideas(string text, string target = null)
        {
            var choices = new List<Idea>();
            if (reserve && string.IsNullOrEmpty(booking))
            {
                var topic = Destination(text);
                var mask = PreferredBands(text);
                var exact = PreferredTime(text);
                var meals = Meals(text).ToArray();
                var candidates = target == null ? Relevant(text) : days.Where(d => Iso(d.date) == target);
                foreach (var d in candidates.Where(d => d.date.Date >= now.Date && d.bands > 0 && string.IsNullOrEmpty(d.appointment)))
                {
                    foreach (var place in Search(text, false, d).Where(p => p.accessible && !p.avoid &&
                        (topic == null || p.name == topic)).OrderByDescending(p => meals.Any(m => m.area == p.area)))
                    {
                        var band = LovePlusLoverAppointmentTime.FirstLegalBand(now, d.date, (byte)(d.bands.Value & mask), place.spot, d.parkOpen);
                        if (band > 5) continue;
                        var time = d.date.Date.Add(exact ?? TimeSpan.FromHours(LovePlusLoverAppointmentTime.BandStartHours[band]));
                        if (time <= now || time.TimeOfDay > TimeSpan.FromHours(20) || time.Minute % 10 != 0 ||
                            LovePlusLoverAppointmentTime.CheckTime(now, time, d.bands.Value, place.spot, d.parkOpen) != 0) continue;
                        choices.Add(new Idea { id = "D" + (choices.Count + 1), route = "date", when = time,
                            spot = place.spot, label = time.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) + " · " + place.name });
                        if (choices.Count >= 3) break;
                    }
                    if (choices.Count >= 3) break;
                }
            }
            if (target != null) return choices;
            if (meet) choices.Add(new Idea { id = "M", route = "meet", label = "现在约她出来" });
            if (games) choices.Add(new Idea { id = "G", route = "game", label = "一起玩小游戏" });
            return choices;
        }
    }
}
