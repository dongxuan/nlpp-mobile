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
        readonly LovePlusDateReview dateReview;
        readonly List<string> events;
        public readonly List<Journal.Turn> turns;
        public readonly LovePlusCompanionLook look = new LovePlusCompanionLook();
        public readonly List<string> thoughts = new List<string>();
        internal readonly List<LovePlusCompanionSelf.Item> inner;
        readonly AI.LovePlusAiHeroineMemory callRoom;
        internal string Expression(string query) => LovePlusCompanionSelf.ForDialogue(
            inner.Where(i => i.opener == null && (i.meal == null || !SetAside(i.meal)) &&
                (i.nextSpot == null || NextStop(i.nextSpot.Value) != null)), world, query);
        public double joy, energy, confidence, concern, familyConcern, anticipation, shy, missing;
        readonly int variant;
        bool apologized;
        int disappointments;
        string worrySource, familySource;
        public bool Hesitant => confidence < -.34;
        public bool Repeated => disappointments > 1 && Hesitant;
        public bool ApologyHeard => apologized && confidence < -.12;
        public bool Concerned => Math.Max(concern, familyConcern) > .35;
        public string PerformanceHint(string line, string impression)
        {
            var response = LovePlusCompanionImpression.Resolve(line, impression);
            if (response.Contains("worry") && !response.Contains("better") ||
                response.Contains("family") && !response.Contains("family_ok"))
                return AI.LovePlusAiMoodState.Worried;
            if (response.Contains("hurt") || response.Contains("missed")) return AI.LovePlusAiMoodState.Sulky;
            if (response.Contains("warm")) return world.girl == 0 ? AI.LovePlusAiMoodState.Shy : AI.LovePlusAiMoodState.Affectionate;
            if (response != "none") return null;
            if (Concerned) return AI.LovePlusAiMoodState.Worried;
            if (Hesitant && !ApologyHeard) return AI.LovePlusAiMoodState.Sulky;
            if (shy > .55) return AI.LovePlusAiMoodState.Shy;
            return joy > .35 ? AI.LovePlusAiMoodState.Affectionate : null;
        }
        public bool WantsQuiet => quiet;
        public float ReplyTempo => Concerned ? .86f :
            Hesitant ? (world.girl == 1 ? 1.35f : 1.16f) :
            joy > .3 || anticipation > .4 ? (variant == 0 ? .84f : .92f) : 1f;
        internal string Attitude => WantsQuiet ? "上次他说想独处。他若又来找你，就听他此刻想说的。" :
            Concerned ? "挂心时可以先回短短一句，别连发追问。" :
            Hesitant ? (Repeated ? "心里还有反复落空的顾虑。" : "") +
                (ApologyHeard ? "听到了他的歉意，也可以慢慢释怀。" : "") +
                "这时话可以少些。再谈邀约时可先商量可行的时间，按自己的意愿答应或婉拒，别擅改原有预约。" :
            ApologyHeard ? "已经听到了歉意，仍可保留一点自己的感受。" : null;
        public string mood, habit, topic, reason, lastCause;
        public int usualHour = -1;
        Journal.Turn due, latest;
        string trigger;
        bool quiet, game, outing, postponed;
        int preferredHour = -1;
        string gameSource, outingSource;
        public string WaitingFor => due == null ? null : trigger;
        public string Preferences => preferredHour == -1 ? null : preferredHour == 8 ? "早上" : preferredHour == 12 ? "午休" : "晚上";
        static bool Has(string text, params string[] words) => words.Any(text.Contains);
        static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        public LovePlusCompanionMind(World data, Journal.History history, int limit, bool recall, AI.LovePlusAiHeroineMemory room = null)
        {
            world = data;
            callRoom = room;
            now = data.now;
            life = history.life;
            inner = limit > 0 && world.girl == history.girl
                ? LovePlusCompanionReflection.VisibleItems(history, room, now).ToList()
                : new List<LovePlusCompanionSelf.Item>();
            variant = LovePlusCompanionPersona.ActiveType(world.girl, world.characterType) is int active
                ? LovePlusFriendMailNativeCatalog.CharacterTypeClass(world.girl, active) : -1;
            events = history.events;
            dateReview = LovePlusDateReview.From(events, now).FirstOrDefault(v => v.At.Ticks > life.resetAt);
            lastDate = dateReview?.At ?? DateTime.MinValue;
            var eligible = history.turns.Where(t => t.expanded && t.world);
            if (room != null && limit > 0)
                eligible = eligible.Concat(LovePlusCompanionContext.CallTurns(room).Where(t => !t.HerOpening)).OrderBy(Memory.At);
            turns = eligible.Reverse().Where(t => life.autonomy && t.impression != "off" &&
                Memory.At(t).Ticks > life.resetAt && Memory.At(t) <= now && t.Reply.Length > 0)
                .Take(limit <= 0 ? 0 : recall && limit >= 3 ? 512 : Math.Min(limit, 64)).Reverse().ToList();
            var hours = new int[24];
            var recent = new List<Journal.Turn>();
            bool appliedDate = lastDate == DateTime.MinValue || limit <= 0 || !life.autonomy;
            var seen = new HashSet<string>();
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
                // Replay only authorized sources. Nothing survives deleting the
                // original turn, moving the game clock back or changing slots.
                if (!appliedDate && at >= lastDate) { FollowThrough(); appliedDate = true; }
                if (age < 168 && (string.IsNullOrEmpty(t.id) || seen.Add(t.id))) Feel(t, age);
                if (age <= 24 * 14 && at > lastDate) Consider(t);
                if (age <= 24 * 30 && Has(t.sent, "以后", "平时", "尽量", "最好", "改到") &&
                    Has(t.sent, "聊", "联系", "消息", "找我", "发短信"))
                    preferredHour = Has(t.sent, "随时", "什么时候都行") ? -1 :
                        Has(t.sent, "别", "不要", "不用") ? preferredHour :
                        Has(t.sent, "早上", "上午") ? 8 : Has(t.sent, "中午", "午休") ? 12 :
                        Has(t.sent, "晚上", "晚间") ? 19 : preferredHour;
                latest = t;
            }
            if (!appliedDate) FollowThrough();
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
                quiet = age < 24 && WantsSpace(latest.sent);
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
            anticipation = Math.Min(1, anticipation);
            shy = Math.Min(1, shy);
            missing = Math.Min(1, missing);
            var feeling = new List<string>();
            if (concern > .35) feeling.Add("有点担心他");
            if (familyConcern > .35) feeling.Add("牵挂他提过的亲友");
            if (ApologyHeard) feeling.Add("听进了道歉，仍有点在意");
            else if (Hesitant) feeling.Add("有些介意，想听听他的想法");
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

        void FollowThrough()
        {
            if (confidence >= 0) return;
            confidence *= .32;
            if (joy < 0) joy *= .5;
            lastCause = "后来有了实际行动";
        }

        void Feel(Journal.Turn turn, double hours)
        {
            // A slight outlasts a blush. Current personality shapes how she
            // feels about the same past event today, never the original save.
            var brief = Math.Exp(-hours / 12);
            var lingering = Math.Exp(-hours / (world.girl == 1 ? 64 : 54));
            var care = Math.Min(1, Math.Exp(-hours / 30) * (world.girl == 2 ? 1.2 : .95));
            var reading = LovePlusCompanionImpression.Resolve(turn.sent, turn.impression);
            foreach (var tag in reading.Split(','))
            {
                switch (tag)
                {
                    case "missed":
                    case "hurt":
                        var loss = (world.girl == 1 ? .58 : world.girl == 0 ? .51 : .43) *
                            (variant == 0 ? .88 : variant == 3 ? 1.06 : 1);
                        confidence = Math.Max(-1.2, confidence - loss * lingering);
                        if (tag == "missed") disappointments++;
                        apologized = false;
                        anticipation = 0;
                        joy -= brief * .7;
                        energy -= brief * (world.girl == 1 ? .8 : .55);
                        lastCause = tag == "missed" ? "听到他提起失约" : "听到让人在意的话";
                        break;
                    case "sorry":
                        // Repeating an apology for the same incident is not
                        // evidence of multiple independent acts of repair.
                        if (apologized || confidence >= 0) break;
                        apologized = true;
                        confidence *= disappointments > 1 ? .84 : .66;
                        if (joy < 0) joy *= .6;
                        lastCause = "听到了道歉";
                        break;
                    case "kept": FollowThrough(); break;
                    case "worry":
                        concern = care; worrySource = turn.id; lastCause = "担心他的状态"; break;
                    case "family":
                        familyConcern = care; familySource = turn.id; lastCause = "他提过亲友不舒服"; break;
                    case "better": concern = 0; lastCause = "知道他好些了"; break;
                    case "family_ok": familyConcern = 0; lastCause = "得知亲友好转"; break;
                    case "warm":
                        joy += brief; shy += brief * (world.girl == 0 ? .8 : .65);
                        energy += brief * .5; lastCause = "听到了亲昵的话"; break;
                    case "looking": anticipation += brief; lastCause = "聊起了见面"; break;
                }
            }
        }

        string gift;
        void Consider(Journal.Turn turn)
        {
            var s = turn.sent;
            if (Has(s, "随你穿", "穿什么都行", "你自己搭配", "不用特意打扮"))
            { look.style = look.accessory = -1; look.hair = 0; }
            if (Has(s, "不玩了", "不想玩", "下次再玩")) game = false;
            bool later = Has(s, "不去了", "先不约", "不出门", "改天吧", "先别约", "不想出门", "不想约会");
            if (later) { outing = false; postponed = true; }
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
            {
                outing = !later && !no && !Has(s, "取消", "去过");
                postponed = !outing;
                outingSource = turn.id;
            }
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

        static bool WantsSpace(string text)
        {
            if (Has(text, "别打扰", "不要联系", "先别发")) return true;
            if (Has(text, "不想一个人", "不想静静", "不想独处", "别让我一个人", "不要让我一个人")) return false;
            return Has(text, "想静静", "让我静静", "让我一个人待", "想一个人待", "想一个人呆", "想一个人静", "想独处");
        }

        static bool InClass(int id) => id == 29 || id == 30 || id == 32 || id == 33 || id == 34 || id == 36 || id == 37;

        public static bool CanReflect(int label, DateTime now) => label >= 0 && label != 25 &&
            !InClass(label) && (label < 38 || label > 40) && now.Hour >= 7 && now.Hour < 23;

        bool SetAside(string meal) =>
            turns.Any(t => (now - Memory.At(t)).TotalDays < 14 && LovePlusDateMeal.Declines(t.sent, meal)) ||
            LovePlusDateMeal.RecentlyProposed(events, meal, now, life.resetAt);

        World.Place NextStop(int spot)
        {
            var place = world.places.FirstOrDefault(p => p.spot == spot && LovePlusDateStops.CanWishFor(p));
            if (place == null || LovePlusDateStops.RecentlyProposed(events, place.name, now, life.resetAt) ||
                turns.Any(t => (now - Memory.At(t)).TotalDays < 14 && LovePlusDateStops.Declines(t.sent, place.name))) return null;
            return place;
        }

        // Only one wish per opening. An unavailable preference cannot prevent
        // an older, still-relevant one from being considered.
        internal (LovePlusDateMeal meal, int? stop, string approach) DateWish()
        {
            if (quiet || Hesitant || postponed || Concerned) return default;
            foreach (var item in inner.Where(x => x.Visible(now) && x.kind == "wish")
                .OrderByDescending(x => x.changed)
                .ThenByDescending(x => x.nextSpot is int id && world.places.Any(p => p.spot == id && p.favorite)))
            {
                if (item.nextSpot is int spot && NextStop(spot) != null) return (null, spot, item.approach);
                if (item.meal != null && world.mealTopics.Contains(item.meal) && !SetAside(item.meal))
                    return (LovePlusDateMeal.PersonalChoice(item.meal), null, null);
            }
            return default;
        }

        internal bool AlreadySpoken(string id) =>
            callRoom?.floors.Any(f => f.HerOpening && f.id == id) == true;

        internal (string id, string line) DateOpening()
        {
            if (!world.allowDateOpening || callRoom == null || quiet || Hesitant || postponed || Concerned) return default;
            var spoken = callRoom.floors.Where(f => f.HerOpening).ToList();
            if (spoken.Any(f => f.atTicks >= now.Date.Ticks && f.atTicks > life.resetAt)) return default;
            foreach (var item in inner.Where(i => i.opener != null && i.Visible(now) && i.Valid()).OrderByDescending(i => i.changed))
            {
                if (spoken.Any(f => f.id == item.id || f.received == item.opener && f.atTicks > life.resetAt &&
                    now.Ticks - f.atTicks < TimeSpan.TicksPerDay * 14)) continue;
                if (turns.Any(t => Memory.At(t).Ticks >= item.changed &&
                    (t.Reply.Contains(item.opener) ||
                     Has(t.sent, "不想聊", "不想说", "别问", "别再提", "别提了", "换个话题")))) continue;
                return (item.id, item.opener);
            }
            return default;
        }

        bool TryInvite(out string source, out string text)
        {
            source = text = null;
            if (postponed || Hesitant || !string.IsNullOrEmpty(world.booking)) return false;
            foreach (var wish in inner.Where(i => i.Visible(now) && i.spot >= 0 && i.kind == "wish" &&
                i.invited == 0).OrderByDescending(i => i.changed))
            {
                var offer = LovePlusCompanionSelf.Destination(world, wish.spot);
                if (offer == null) continue;
                var name = world.places.First(p => p.spot == wish.spot).name;
                text = world.girl switch
                {
                    0 => "那个……这次让我来选地方，好吗？我想和你去" + name + "。",
                    1 => name + "，有兴趣吗？……我是说，一起去。",
                    _ => "我倒是有个想去的地方呢。哪天陪我去" + name + "，好不好？"
                };
                source = "self." + wish.id;
                wish.invited = now.Ticks;
                life.self.revision++;
                return true;
            }
            return false;
        }

        // Only called in the foreground. Deterministic scores and persisted stamps
        // make re-entering home idempotent. No RNG draws or background HTTP.
        public bool Visit(Func<DateTime, int> activity, bool pendingReply)
        {
            if (!life.autonomy) return false;
            bool Wait(string why) { reason = why; return false; }
            var label = activity(now);
            if (pendingReply || life.unread && (life.greetingDay == world.Date || life.letters.Count > 0 && life.greeting.Length == 0)) return Wait("先等已有的消息");
            if (quiet) return Wait("他想静一静");
            if (!CanReflect(label,now)) return Wait("现在不方便用手机");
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
                var when = trigger == "明早" ? "早呀。" : trigger == "晚上" ? "晚上好。" : "";
                text = when + (world.girl switch
                {
                    0 => "说好再找你的。现在可以接着聊了吗？",
                    1 => "我回来啦。说好要接着聊的，记得吧？",
                    _ => "说好再来找你，这会儿终于可以慢慢聊了。"
                });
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
                var interest = Math.Min(3, world.intimacy / 5) + world.feelingLevel + (variant == 0 ? 1 : variant == 3 ? -1 : 0) +
                    (usualHour == now.Hour ? 2 : 0) + Math.Min(1, missing) + Math.Min(1, joy) + Math.Min(0, confidence);
                if (plan != null && !recentDate)
                {
                    text = world.PlanMessage(plan.note.target.Substring(5).Replace("-", "月") + "日");
                    reason = "有可以安排的约定";
                    plan.note.reminded = true;
                }
                else if (concern > .4 && !life.letters.Any(l => l.source == worrySource))
                {
                    source = worrySource;
                    text = world.girl switch
                    {
                        0 => "你之前说的话，我还记着。你现在好些了吗？",
                        1 => "现在呢？我是问你有没有好点。",
                        _ => "还惦记着你呢。有什么想让我帮忙的吗？"
                    };
                    reason = "惦记他的状态";
                }
                else if (familyConcern > .4 && !life.letters.Any(l => l.source == familySource))
                {
                    source = familySource;
                    text = world.girl switch
                    {
                        0 => "你之前说有人身体不舒服。后来好些了吗？",
                        1 => "上次你说的那个人，后来怎么样了？有空再回就行。",
                        _ => "还惦记着你说的那件事呢。后来有好消息吗？"
                    };
                    reason = "牵挂他的亲友";
                }
                else if (recentDate)
                {
                    text = dateReview.Message(world, life, out source) ?? (world.girl switch
                    {
                        0 => "今天一起出门的时候，时间好像过得特别快呢。",
                        1 => "今天最好玩的是哪一段？看看咱俩想的是不是一样的。",
                        _ => "你到家了吗？我还想跟你多待一会儿呢。"
                    });
                    reason = "刚结束约会";
                }
                else if (TryInvite(out var wishSource, out var invitation))
                {
                    source = wishSource;
                    text = invitation;
                    reason = "想亲自挑个地方";
                    route = "date";
                }
                else if (interest < 3) return Wait("还没遇到特别想分享的事");
                else if (world.days.FirstOrDefault()?.appointment != null && world.bookedTime > now)
                { text = world.AppointmentMessage(); reason = "今天有约会"; }
                else if (weather) { text = world.WeatherMessage(); reason = "天气有变化"; }
                else if (Hesitant && (Repeated || world.girl == 1 || since < 12))
                    return Wait("想先缓一缓，再聊新的打算");
                else if (game && world.games && !life.letters.Any(l => l.source == gameSource))
                {
                    source = gameSource; route = "game"; reason = "想一起玩游戏";
                    text = world.girl switch
                    {
                        0 => "想跟你认真比一场。现在有时间玩一局吗？",
                        1 => "来一局？先说好，不许让着我。",
                        _ => "我今天有点贪玩呢。陪我玩一局好不好？"
                    };
                }
                else if (outing && !life.letters.Any(l => l.source == outingSource) &&
                    world.Ideas("约会").Any(i => i.route == "date"))
                {
                    source = outingSource; route = "date"; reason = "想邀他出门";
                    text = world.girl switch
                    {
                        0 => "哪天一起走走好吗？不用特地去哪儿，我就是想跟你一起走一段。",
                        1 => "找天出去逛逛？去哪儿可以慢慢想，先把你约出来。",
                        _ => "下次有空的时候，带我去个你喜欢的地方吧。我有点好奇呢。"
                    };
                }
                else if (finished && interest >= 4)
                {
                    text = (previous == 40 ? "打工结束了" : previous == 38 ? "社团活动结束了" :
                        previous == 39 ? "委员会的事情忙完了" : "下课啦") + (world.girl switch
                        {
                            0 => "。好想跟你一起歇一会儿呀。",
                            1 => "。你呢，还忙着？",
                            _ => "。我想偷会儿懒，你陪我聊两句吧。"
                        });
                    reason = "刚刚空下来";
                }
                else if (interest >= 5 && life.reading.LastOrDefault() is string article &&
                    article.StartsWith(world.Date + " ", StringComparison.Ordinal) && Life.Interests(world.girl).Any(article.Contains))
                { text = world.ArticleMessage(article.Substring(11)); reason = "看到了感兴趣的新闻"; }
                else if (interest >= 5 && since > 18 && since <= 168 && latest != null && gap > 36 && !life.letters.Any(l => l.source == latest.id))
                {
                    reason = "有一阵没聊了";
                    text = world.girl switch
                    {
                        0 => "本来想找件有趣的事再发给你。可是现在就有点想你了。",
                        1 => "在干嘛？就……突然想找你聊聊。",
                        _ => "今天想让你陪我说说话。等你有空的时候就好。"
                    };
                }
                else return Wait("暂时没有新话题");
            }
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
