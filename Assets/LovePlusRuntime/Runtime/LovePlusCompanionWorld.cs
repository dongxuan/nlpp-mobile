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
            internal readonly List<string> programmes = new();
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
        internal string[] mealTopics = Array.Empty<string>();
        internal bool allowDateOpening;
        public readonly List<string> news = new List<string>();
        public readonly List<string> records = new List<string>();
        public readonly List<string> stories = new List<string>();
        public string Date => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        public string Time => now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        internal string PlanMessage(string day)
        {
            bool outgoing = LovePlusCompanionPersona.ActiveType(girl, characterType) == 0;
            return girl switch
            {
                0 => day + (outgoing ? "一起出门的时间，我们现在就挑一个吧！" : "一起出门的事……你几点方便呀？"),
                1 => day + (outgoing ? "要见面呢。快说，几点碰头？" : "见面的时间还没定吧？几点碰头？"),
                _ => day + (outgoing ? "要见面，我已经在期待了。想几点见呀？" : "见面的事，你几点最方便？")
            };
        }

        internal string AppointmentMessage() => girl switch
        {
            0 => "想到今天的安排，就有点坐不住了。",
            1 => "今天的安排，我比自己想的还期待呢。",
            _ => "想到今天的安排就开心。你也在期待吗？"
        };

        internal string WeatherMessage() => (girl, weather) switch
        {
            (0, "雨") => "下雨了。我还挺喜欢听雨的。你那里呢？",
            (1, "雨") => "外面在下雨。你带伞了没？",
            (_, "雨") => "外面在下雨。要出门的话，记得带伞呀。",
            (0, "雪") => "下雪了。要是能和你一起看就好了。",
            (1, "雪") => "下雪了。你那边也看得到吗？",
            _ => "外面下雪了。要出去看的话，多穿一件哦。"
        };

        internal string ArticleMessage(string title) => girl switch
        {
            0 => "在 TOWANO.NET 看到「" + title + "」，想听听你怎么看。",
            1 => "TOWANO.NET 上有条「" + title + "」。光看标题，你会点进去吗？",
            _ => "我刚才还在想，要是两个人一起看「" + title + "」就好了。你看过这条新闻吗？"
        };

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
                topic = PlanMessage(day);
            }
            else if (!string.IsNullOrEmpty(days.FirstOrDefault()?.appointment)) topic = AppointmentMessage();
            else if (weather == "雨" || weather == "雪") topic = WeatherMessage();
            else if (article != null) topic = ArticleMessage(article.Substring(11));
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
            if (text.Contains("平安夜") || text.Contains("圣诞夜")) return days.Where(d => d.date.Month == 12 && d.date.Day == 24);
            if (text.Contains("圣诞节") || text.Contains("圣诞当天")) return days.Where(d => d.date.Month == 12 && d.date.Day == 25);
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

        internal string Activities(string query, string keyword, string date = null)
        {
            var selected = (date == null ? Relevant(query) : days.Where(d => Iso(d.date) == date)).ToList();
            if (selected.Count == 0) return "这个日期没有可核实的日历或节目表，别拿别的日期替代。";
            var term = string.IsNullOrWhiteSpace(keyword) ? LovePlusDateStops.Activity(query) : keyword.Trim();
            bool Match(string value) => !string.IsNullOrEmpty(value) && (string.IsNullOrEmpty(term) ||
                value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            var schedule = selected.SelectMany(d => d.programmes.Where(Match).Select(p => Iso(d.date) + " " + p));
            var calendar = selected.Where(d => Match(d.calendar)).Select(d => Iso(d.date) + " " + d.calendar);
            var lines = schedule.Concat(calendar).Take(26).ToArray();
            var newsMatches = stories.Where(Match).Take(3).ToArray();
            var range = Iso(selected[0].date) + (selected.Count > 1 ? "至" + Iso(selected.Last().date) : "");
            return range + " 日历与已公布节目" + (string.IsNullOrEmpty(term) ? "" : "（" + term + "）") +
                (lines.Length == 0 ? "未查到相符安排，不能确认举办。" : "\n" + string.Join("\n", lines)) +
                (newsMatches.Length == 0 ? "" : "\n当期报道和预告，须另核对日期与地点，不能直接当作当天安排\n" + string.Join("\n", newsMatches));
        }

        public string Topic(string text) => places.Select(p => p.name)
            .Where(n => !string.IsNullOrEmpty(n) && n.Length >= 2 && LovePlusDateStops.Mentions(text, n))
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
            bool Match(Place p) => LovePlusDateStops.Mentions(query, p.name) || (!string.IsNullOrEmpty(p.area) && query.Contains(p.area)) ||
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
                // A seasonal wish alone cannot nominate an arbitrary venue.
                var activityOnly = topic == null && meals.Length == 0 && LovePlusDateStops.Activity(text) != null;
                var candidates = activityOnly ? Enumerable.Empty<Day>() :
                    target == null ? Relevant(text) : days.Where(d => Iso(d.date) == target);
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
