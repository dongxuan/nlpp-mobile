using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Life = LovePlus.Scenario.LovePlusCompanionLife;
using World = LovePlus.Scenario.LovePlusCompanionWorld;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Memory = LovePlus.Scenario.LovePlusCompanionMemory;

namespace LovePlus.Scenario
{
    // A soft preference for an ordinary date. No inventory or original requests
    // are created by the phone. The original selectors still choose legal items.
    public sealed class LovePlusCompanionLook
    {
        public int style = -1, hair, accessory = -1;
        public static readonly string[] Styles = { "清纯", "可爱", "清爽利落" };
        public string Describe(World world)
        {
            var values = new List<string>();
            if (style >= 0) values.Add(Styles[style] + "的衣服");
            if (hair != 0) values.Add(hair == 1 ? "把头发扎起来" : "把头发放下来");
            if (world.belongings.TryGetValue(accessory, out var name)) values.Add(name);
            return string.Join("、", values);
        }
    }

    public sealed class LovePlusCompanionMind
    {
        readonly World world;
        readonly Life life;
        readonly DateTime now;
        readonly DateTime lastDate;
        readonly List<string> events;
        public readonly List<Journal.Turn> turns;
        public readonly LovePlusCompanionLook look = new LovePlusCompanionLook();
        public readonly List<string> thoughts = new List<string>();
        public double joy, energy, confidence, concern, anticipation, shy, missing;
        public string mood, habit, topic, reason, lastCause;
        public int usualHour = -1;
        Journal.Turn due, latest;
        string trigger;
        bool quiet, game, outing;
        int preferredHour = -1;
        string gameSource, outingSource;
        public string WaitingFor => due == null ? null : trigger;
        public string Preferences => preferredHour == -1 ? null : preferredHour == 8 ? "早上" : preferredHour == 12 ? "午休" : "晚上";
        static bool Has(string text, params string[] words) => words.Any(text.Contains);
        static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        static DateTime EventAt(string e) => e.Length >= 16 && DateTime.TryParseExact(e.Substring(0, 16),
            "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : DateTime.MinValue;

        public LovePlusCompanionMind(World data, Journal.History history, int limit, bool recall)
        {
            world = data;
            now = data.now;
            life = history.life;
            events = history.events;
            lastDate = events.Where(e => Has(e, "和你约会去过", "和你完成了一次约会")).Select(EventAt)
                .Where(t => t <= now && t.Ticks > life.resetAt).DefaultIfEmpty().Max();
            turns = history.turns.AsEnumerable().Reverse().Where(t => t.expanded && t.world &&
                Memory.At(t).Ticks > life.resetAt && Memory.At(t) <= now && t.Reply.Length > 0)
                .Take(limit <= 0 ? 0 : recall && limit >= 3 ? 512 : Math.Min(limit, 64)).Reverse().ToList();
            var hours = new int[24];
            var recent = new List<Journal.Turn>();
            foreach (var t in turns)
            {
                var at = Memory.At(t);
                var age = (now - at).TotalHours;
                if (age <= 24 * 30)
                {
                    recent.Add(t);
                    if (DateTime.TryParse(t.sentAt?.FirstOrDefault(), CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var sent)) hours[sent.Hour]++;
                }
                if (age <= 72) Feel(t.sent, Math.Exp(-age / 14));
                if (age <= 24 * 14 && at > lastDate) Consider(t);
                if (age <= 24 * 30 && Has(t.sent, "以后", "平时", "尽量", "最好", "改到") &&
                    Has(t.sent, "聊", "联系", "消息", "找我", "发短信"))
                    preferredHour = Has(t.sent, "随时", "什么时候都行") ? -1 :
                        Has(t.sent, "别", "不要", "不用") ? preferredHour :
                        Has(t.sent, "早上", "上午") ? 8 : Has(t.sent, "中午", "午休") ? 12 :
                        Has(t.sent, "晚上", "晚间") ? 19 : preferredHour;
                latest = t;
            }
            if (hours.Max() >= 3)
            {
                usualHour = Array.IndexOf(hours, hours.Max());
                habit = $"近一个月常在{usualHour}点左右联系，每次约{(int)recent.Average(t => t.sent.Length)}字";
                var common = recent.SelectMany(t => Memory.Anchors(t.sent)).GroupBy(k => k)
                    .Where(g => g.Count() >= 2).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (common != null) habit += "，聊得较多的是" + common.Key;
            }
            if (preferredHour >= 0) habit = "他希望" + Preferences + "再联系，优先尊重他的话";
            if (latest != null)
            {
                var age = (now - Memory.At(latest)).TotalHours;
                missing = (age > 168 ? 0 : Math.Min(1, age / 48)) * (.5 + Math.Min(1, world.intimacy / 15.0));
                if (age <= 24) topic = string.Join("、", Memory.Anchors(latest.sent));
                quiet = age < 24 && Has(latest.sent, "别打扰", "不要联系", "想静静", "先别发", "让我静静");
                // A subsequent acknowledgement ("好呀") must not cancel a
                // promise made earlier. A later real conversation can fulfill it.
                foreach (var t in recent.AsEnumerable().Reverse())
                {
                    if (t.id == life.answered || Memory.At(t) <= new DateTime(life.lastContact) ||
                        Has(t.sent, "不用回", "不用联系", "取消", "不聊了", "改天聊", "先别发")) break;
                    FindTask(t);
                    if (due != null)
                    {
                        if (t != latest && (Memory.At(latest) - Memory.At(t)).TotalMinutes >= 15 &&
                            (trigger == "晚上" ? Memory.At(latest).Hour >= 18 :
                            trigger == "明早" ? Memory.At(latest).Date > Memory.At(t).Date :
                            Memory.At(latest).Date == Memory.At(t).Date && latest.activity == "课间")) due = null;
                        break;
                    }
                }
            }
            // Bound every axis regardless of message frequency.
            joy = Math.Max(-1, Math.Min(1, joy));
            energy = Math.Max(-1, Math.Min(1, energy));
            confidence = Math.Max(-1, Math.Min(1, confidence));
            if (world.bookedTime > now && world.bookedTime <= now.AddDays(2)) anticipation += .7;
            var feeling = new List<string>();
            if (concern > .35) feeling.Add("有点担心他");
            if (confidence < -.35) feeling.Add("有些介意，想听听他的想法");
            if (joy > .3) feeling.Add("心里暖暖的");
            if (shy > .35) feeling.Add("有点害羞");
            if (missing > .65) feeling.Add("有点想他");
            if (anticipation > .4) feeling.Add("期待下次见面");
            if (energy < -.45) feeling.Add("想安静一会儿");
            mood = feeling.Count == 0 ? "平静" : string.Join("，", feeling.Take(3));
            var outfit = look.Describe(world);
            if (outfit != "") thoughts.Add("下次普通约会想试试" + outfit + "，还得看当天能不能搭配");
            if (gift != null) thoughts.Add("想为他准备" + gift + "，只是心愿，还没有购买或送出");
            if (game) thoughts.Add("想找个空闲时间和他玩一局");
            if (outing) thoughts.Add("想约他一起出门");
            if (due != null) thoughts.Add("答应过" + trigger + "联系他");
        }

        void Feel(string text, double weight)
        {
            if (Has(text, "别生气", "对不起", "抱歉", "误会了"))
            {
                confidence *= .25; joy += .4 * weight; lastCause = "解释或道歉";
            }
            else if (Has(text, "放鸽子", "不想见", "取消约会", "别理我", "讨厌你"))
            {
                anticipation = 0;
                joy -= weight; confidence -= weight; energy -= .6 * weight; lastCause = "争执或取消计划";
            }
            else if (Has(text, "不想你", "不喜欢你", "不爱你")) { confidence -= .6 * weight; lastCause = "听到让人在意的话"; }
            else if (Has(text, "想你", "喜欢你", "好可爱", "爱你", "抱抱"))
            {
                joy += weight; shy += weight * .65; energy += .5 * weight; lastCause = "听到了亲昵的话";
            }
            else if (Has(text, "好多了", "已经没事", "不疼了")) { concern *= .15; lastCause = "知道他好些了"; }
            else if (Has(text, "生病", "发烧", "不舒服", "好累", "失眠", "头疼")) { concern += weight; lastCause = "担心他的状态"; }
            else if (Has(text, "约好了", "期待", "明天见")) { anticipation += weight; lastCause = "聊起了见面"; }
        }

        string gift;
        void Consider(Journal.Turn turn)
        {
            var s = turn.sent;
            if (Has(s, "随你穿", "穿什么都行", "你自己搭配", "不用特意打扮"))
            { look.style = look.accessory = -1; look.hair = 0; }
            if (Has(s, "不玩了", "不想玩", "下次再玩")) game = false;
            if (Has(s, "不去了", "先不约", "不出门", "改天吧")) outing = false;
            bool no = Has(s, "不要", "别再", "不用", "不想", "别穿", "别戴", "别扎", "不喜欢", "算了", "别送");
            if (Has(s, "穿", "打扮", "穿搭") && !Has(s, "我穿", "我自己穿"))
            {
                var style = Has(s, "清纯") ? 0 : Has(s, "可爱") ? 1 : Has(s, "清爽", "利落") ? 2 : -1;
                if (no || style >= 0) look.style = no ? -1 : style;
            }
            if (Has(s, "马尾", "扎发", "扎起来", "扎头发", "放下头发", "披发", "披着", "披下来", "头发放下"))
                look.hair = no ? 0 : Has(s, "放下", "披") ? 2 : 1;
            if (Has(s, "戴", "佩戴"))
            {
                var found = world.belongings.Where(pair => s.Contains(pair.Value)).OrderByDescending(pair => pair.Value.Length).ToList();
                if (no) look.accessory = -1;
                else if (found.Count > 0) look.accessory = found[0].Key;
            }
            if (Has(s, "别送", "不要礼物", "不用送", "不喜欢")) gift = null;
            else if (!no && Has(s, "我想要", "我喜欢", "送我", "我的生日"))
            {
                var name = world.presents.Where(s.Contains).OrderByDescending(n => n.Length).FirstOrDefault();
                if (name != null) gift = name;
                else if (Has(s, "礼物", "我的生日")) gift = "一份合他心意的礼物";
            }
            if (Has(s, "一起玩", "玩游戏", "下棋", "五子棋", "再来一局"))
            { game = !no && !Has(s, "不玩", "玩过", "刚玩"); gameSource = turn.id; }
            if (Has(s, "想出去玩", "想约会", "想见面", "一起去", "去约会"))
            { outing = !no && !Has(s, "取消", "去过"); outingSource = turn.id; }
        }

        void FindTask(Journal.Turn candidate)
        {
            if (string.IsNullOrEmpty(candidate.id) || candidate.id.Length > 64) return;
            string reply = candidate.Reply;
            if (Has(reply, "没法", "不能", "别", "不方便", "不一定", "再说", "你联系我", "你给我发")) return;
            if (Has(reply, "下课", "放学", "训练结束", "社团结束", "打工结束", "下班", "晚上", "明早") &&
                Has(reply, "再聊", "找你", "联系你", "给你发", "再回你", "跟你聊", "再说吧", "再告诉你"))
            {
                trigger = new[] { "明早", "晚上", "放学", "下课", "训练结束", "社团结束", "打工结束", "下班" }.First(reply.Contains);
                var at = Memory.At(candidate);
                var day = at.Date.AddDays(trigger == "明早" || reply.Contains("明天") ? 1 : 0);
                if (now.Date <= day && (now - at).TotalHours < 40) due = candidate;
            }
        }

        bool Ready(Func<DateTime, int> activity)
        {
            if (due == null) return false;
            var at = Memory.At(due);
            if ((now - at).TotalMinutes < 5) return false;
            var day = at.Date.AddDays(trigger == "明早" || due.Reply.Contains("明天") ? 1 : 0);
            if (now.Date != day) return false;
            if (trigger == "晚上") return now.Hour >= 18;
            if (trigger == "明早") return now.Hour >= 7 && now.Hour < 12;
            int group = trigger == "下班" || trigger == "打工结束" ? 40 :
                trigger == "社团结束" || trigger == "训练结束" ? 38 : 30;
            if (trigger == "放学" && now.Hour < 15) return false;
            for (var cursor = day > at ? day.AddHours(6) : at; cursor < now; cursor = cursor.AddMinutes(15))
            {
                int id = activity(cursor);
                if (group == 30 ? InClass(id) : id == group) return true;
            }
            return false;
        }

        static bool InClass(int id) => id == 29 || id == 30 || id == 32 || id == 33 || id == 34 || id == 36 || id == 37;

        // Only called in the foreground. Deterministic scores and persisted stamps
        // make re-entering home idempotent. No RNG draws or background HTTP.
        public bool Visit(Func<DateTime, int> activity, bool pendingReply)
        {
            if (!life.autonomy) return false;
            bool Wait(string why) { reason = why; return false; }
            var label = activity(now);
            if (pendingReply || life.unread && (life.greetingDay == world.Date || life.letters.Count > 0 && life.greeting.Length == 0)) return Wait("先等已有的消息");
            if (quiet) return Wait("他想静一静");
            if (label < 0 || label == 25 || InClass(label) || label >= 38 && label <= 40 ||
                now.Hour < 7 || now.Hour >= 23) return Wait("现在不方便用手机");
            if (life.lastContact > now.Ticks) return Wait("等待时间同步");
            bool task = Ready(activity);
            var since = latest == null ? 999 : (now - Memory.At(latest)).TotalHours;
            var gap = (now - new DateTime(life.lastContact)).TotalHours;
            if (gap < .25 || since < .08 || !task && (since < 1 || gap < 4)) return Wait("刚联系过，先不打扰");
            if (!task && life.greetingDay == world.Date) return Wait("今天已经主动聊过了");
            var source = latest?.id?.Length <= 64 ? latest.id : null;
            if (!task && preferredHour >= 0 && (now.Hour < preferredHour || now.Hour > preferredHour + 2))
                return Wait("尊重他希望" + Preferences + "联系的习惯");
            string text, route = null;
            if (task)
            {
                text = trigger == "晚上" ? "说好晚上找你的，现在有空吗？" :
                    trigger == "明早" ? "早呀，昨天说好要来找你的。" : "刚才说好再来找你的。现在可以接着聊了。";
                source = due.id;
                life.answered = due.id;
                reason = "履行" + trigger + "联系的承诺";
            }
            else
            {
                var plan = world.PlansFor(life, events).FirstOrDefault(p => !p.note.reminded && p.choices.Count > 0);
                var weather = world.weather != life.lastWeather && (world.weather == "雨" || world.weather == "雪");
                var recentDate = (now - lastDate).TotalHours < 5 && lastDate.Ticks > life.lastContact;
                var previous = activity(now.AddMinutes(-15));
                bool finished = previous == 38 || previous == 40 || previous == 39 || InClass(previous);
                var type = world.characterType.HasValue ?
                    LovePlusFriendMailNativeCatalog.CharacterTypeClass(world.girl, world.characterType.Value) : -1;
                var interest = Math.Min(3, world.intimacy / 5) + world.feelingLevel + (type == 0 ? 1 : type == 3 ? -1 : 0) +
                    (usualHour == now.Hour ? 2 : 0) + Math.Min(1, missing) + Math.Min(1, joy) + Math.Min(0, confidence);
                if (plan != null)
                {
                    text = plan.note.target.Substring(5).Replace("-", "月") + "日见面的事，我们来定个时间好吗？";
                    reason = "有可以安排的约定";
                    plan.note.reminded = true;
                }
                else if (concern > .4) { text = "有点惦记你……现在好些了吗？"; reason = "惦记他的状态"; }
                else if (recentDate) { text = "今天一起出门的事，我还在回想呢。你到家了吗？"; reason = "刚结束约会"; }
                else if (interest < 3) return Wait("还没遇到特别想分享的事");
                else if (world.days.FirstOrDefault()?.appointment != null && world.bookedTime > now)
                { text = "今天要见面的事，我有点期待呢。"; reason = "今天有约会"; }
                else if (weather) { text = world.weather == "雪" ? "下雪了！你也看到了吗？" : "外面下雨了，出门记得带伞哦。"; reason = "天气有变化"; }
                else if (game && world.games && !life.letters.Any(l => l.source == gameSource))
                { source = gameSource; text = "想跟你玩一局，现在有空吗？"; route = "game"; reason = "想一起玩游戏"; }
                else if (outing && !life.letters.Any(l => l.source == outingSource) &&
                    world.Ideas("约会").Any(i => i.route == "date"))
                { source = outingSource; text = "有点想见你了……一起挑个日子出去走走吗？"; route = "date"; reason = "想邀他出门"; }
                else if (finished && interest >= 4)
                {
                    text = (previous == 40 ? "打工结束了" : previous == 38 ? "社团活动结束了" :
                        previous == 39 ? "委员会的事情忙完了" : "下课啦") + "，你在做什么呀？";
                    reason = "刚刚空下来";
                }
                else if (interest >= 5 && life.reading.LastOrDefault() is string article &&
                    article.StartsWith(world.Date + " ", StringComparison.Ordinal) && Life.Interests(world.girl).Any(article.Contains))
                { text = "刚看到「" + article.Substring(11) + "」，你看过吗？"; reason = "看到了感兴趣的新闻"; }
                else if (interest >= 5 && since > 18 && since <= 168 && latest != null && gap > 36 && !life.letters.Any(l => l.source == latest.id))
                { text = world.girl == 1 ? "在干嘛？就……突然想找你聊聊。" : "突然有点想你了。现在方便聊聊吗？"; reason = "有一阵没聊了"; }
                else return Wait("暂时没有新话题");
            }
            text = (world.girl == 0 ? "那个，" : world.girl == 1 ? "喂，" : "呐，") + text;
            life.letters.Add(new Life.Letter { at = Stamp(now), text = text, source = source?.Length <= 64 ? source : null });
            if (life.letters.Count > 8) life.letters.RemoveAt(0);
            life.greetingDay = world.Date;
            life.greeting = "";
            life.lastContact = now.Ticks;
            life.lastWeather = world.weather;
            life.invitation = route;
            life.reason = reason;
            life.unread = true;
            return true;
        }
    }
}
