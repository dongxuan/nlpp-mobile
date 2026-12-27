using System;
using System.Collections.Generic;
using System.Linq;

namespace LovePlus.Scenario
{
    // One instance per playable date. Nothing in this object can reserve a slot,
    // submit a script choice, spend money or mark the original promise complete.
    internal sealed class LovePlusDateMeal
    {
        // A personal preference can only name a dish. A confirmed plan may
        // also name a restaurant or a time of day.
        static readonly string[] Topics = { "汉堡肉", "汉堡排", "汉堡", "炸鸡", "披萨", "寿司", "拉面", "烤肉", "火锅",
            "牛肉面", "咖喱", "炒饭", "蛋包饭", "意面", "甜点", "蛋糕", "冰淇淋" };
        static readonly string[] Food = { "汉堡肉", "汉堡排", "汉堡", "肯德基", "炸鸡", "快餐", "披萨", "寿司", "拉面", "烤肉", "火锅",
            "牛肉面", "咖喱", "炒饭", "蛋包饭", "意面", "甜点", "蛋糕", "冰淇淋", "下午茶",
            "早餐", "早饭", "午餐", "午饭", "晚餐", "晚饭", "夜宵" };
        static readonly string[] Dining = { "吃饭", "吃点东西", "吃东西", "吃顿饭", "用餐", "聚餐", "餐厅", "饭店", "餐馆", "一起吃", "去吃", "下馆子" };
        static readonly string[] Exclusions = { "不吃", "不去", "不想吃", "不要吃", "别吃", "别去", "取消", "改天", "没约",
            "不在", "不要去", "不想去", "不再吃", "不再去", "门口集合", "门口见", "门口等",
            "饭后", "吃完饭后", "吃完饭再", "打工", "不约" };
        static readonly char[] Separators = { '，', ',', '。', '！', '？', '、', '；', ';' };

        readonly string clause;
        readonly string food;
        readonly bool autonomous;
        string invitation;
        bool later;
        bool choseMeal, menuCancelled;
        readonly List<string> ordered = new();

        LovePlusDateMeal(string clause, string food, bool autonomous)
        {
            this.clause = clause;
            this.food = food;
            this.autonomous = autonomous;
        }

        // Non-promised orders still belong to this date. They must not create a reminder.
        internal static LovePlusDateMeal Recorder() => new LovePlusDateMeal(null, null, false);
        internal bool CanSuggest => !HasPromise && !Personal && !later && !choseMeal && ordered.Count == 0;
        internal string Topic => food;
        internal bool HasPromise => clause != null;
        internal bool Personal => !HasPromise && food != null;
        internal string Label => Personal ? "她想吃 · " + food : food == null ? "用餐约定" : "约定 · " + food;
        internal static bool IsTopic(string topic) => Array.IndexOf(Topics, topic) >= 0;

        // Only a topic backed by this season's game text can become her own
        // suggestion. No free-form model text, shop names or order IDs go to the UI.
        internal static string[] SeasonalTopics(int month, Func<int, string> name)
        {
            var names = LovePlusLoverFoodMenuCatalog.SeasonalDishes(month).Select(name)
                .Where(n => !string.IsNullOrWhiteSpace(n)).ToArray();
            return Topics.Where(topic => names.Any(n => Dish(topic, n))).ToArray();
        }

        internal static LovePlusDateMeal PersonalChoice(string topic) =>
            IsTopic(topic) ? new LovePlusDateMeal(null, topic, true) : null;

        internal const string ProposalPrefix = "约会时她提议找找「";
        const string Later = "，他说想再逛逛";
        static string Proposal(string topic) => ProposalPrefix + topic + "」";
        internal static LovePlusDateMeal ProposedDish(string fact)
        {
            if (!fact.StartsWith(ProposalPrefix, StringComparison.Ordinal) || fact.Contains(Later)) return null;
            var end = fact.IndexOf('」', ProposalPrefix.Length);
            return end < 0 ? null : PersonalChoice(fact.Substring(ProposalPrefix.Length, end - ProposalPrefix.Length));
        }
        internal static bool RecentlyProposed(IEnumerable<string> events, string topic, DateTime now, long resetAt) =>
            LovePlusDateReview.RecentFact(events, Proposal(topic), now, resetAt);

        // A meeting at a restaurant entrance is not a meal promise, but it
        // isn't a refusal either. Only suppress a wish on a negative reply.
        static readonly string[] Refusals = { "不吃", "不想吃", "不要吃", "不再吃", "别吃", "不爱吃", "不喜欢",
            "不能吃", "吃不了", "讨厌", "过敏", "别再提", "不想去", "不要去", "不去", "取消", "改天" };
        internal static bool Declines(string line, string topic) => !string.IsNullOrEmpty(line) &&
            line.Split(Separators).Any(s => (Dish(topic, s) || s.Contains("吃饭") || s.Contains("吃东西")) &&
                Refusals.Any(s.Contains));

        internal static LovePlusDateMeal Find(IEnumerable<string> promises, bool autonomous = false)
        {
            if (promises == null) return null;
            string generic = null;
            foreach (var text in promises)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                foreach (var part in text.Split(Separators))
                {
                    if (Exclusions.Any(part.Contains)) continue;
                    var food = Food.FirstOrDefault(part.Contains);
                    if (food != null) return new LovePlusDateMeal(part, food, autonomous);
                    if (generic == null && Dining.Any(part.Contains)) generic = part;
                }
            }
            return generic == null ? null : new LovePlusDateMeal(generic, null, autonomous);
        }

        // At free time the native script has not published a district or a
        // restaurant list yet. Ask about looking, never promise availability.
        internal string Ask(uint girl)
        {
            if (!autonomous || later || invitation != null || choseMeal || ordered.Count != 0) return null;
            if (Personal)
            {
                invitation = girl switch
                {
                    0 => $"那个……今天让我选一次好吗？我有点想吃{food}。一起去找找？",
                    1 => $"突然有点想吃{food}了。……陪我去找找呗？",
                    2 => $"今天我有点馋{food}呢。要不要陪我去看看哪里有？",
                    _ => null
                };
                return invitation;
            }
            var meal = food ?? "那顿饭";
            invitation = girl switch
            {
                0 => $"那个……还记得说好的{meal}吗？要不要一起去看看？",
                1 => $"喂，说好的{meal}，你没忘吧？走，去找找？",
                2 => $"我可一直惦记着说好的{meal}呢。现在去看看，好吗？",
                _ => null
            };
            return invitation;
        }

        internal void Defer() => later = true;
        internal void ChooseMeal() { choseMeal = true; menuCancelled = false; }
        internal void MenuCancelled() => menuCancelled = true;

        // Only the menu's successful purchase callback is evidence of ordering.
        internal void Purchased(string dish)
        {
            if (!string.IsNullOrWhiteSpace(dish) && !ordered.Contains(dish)) ordered.Add(dish);
        }

        internal const string OrderPrefix = "约会时点了";
        internal string OrderFact => ordered.Count == 0 ? null : OrderPrefix + string.Join("、", ordered);
        // Never duplicate the purchase in a second record. Removing the
        // actual order must also remove any later inference about its contents.
        internal string ProposalFact => !Personal || invitation == null ? null : Proposal(food) +
            (later ? Later : "") + (choseMeal ? "，他选了去吃点东西" : "") +
            (menuCancelled && ordered.Count == 0 ? "，离开了点餐菜单，未点单" : "");
        internal string Conversation
        {
            get
            {
                if (OrderFact != null) return (ProposalFact == null ? "" : ProposalFact + "。") +
                    OrderFact + "。只知道点单，不知道谁吃了、味道如何。";
                if (invitation == null) return null;
                var answer = menuCancelled ? "他离开了点餐菜单，没有点单。别猜原因，也别催。" :
                    choseMeal ? "他选了去吃点东西，尚无点单记录。" :
                    later ? "他说想再逛逛，别再催他。" : "他还没在菜单上选，听听他的想法。";
                return "这次约会你提过「" + invitation + "」" + answer;
            }
        }

        // A restaurant is only a lead. Use the longest district name because
        // 十羽野 is also contained in 新十羽野 and 十羽野坂上.
        internal HashSet<int> SuggestedSpots(IEnumerable<LovePlusLoverTownMap.Entry> candidates,
            Func<int, string> districtName, Func<int, string> placeName)
        {
            if (!HasPromise && (!Personal || invitation == null || later)) return new HashSet<int>();
            var specified = !HasPromise ? null : Enumerable.Range(0, 7).Select(districtName)
                .Where(n => !string.IsNullOrEmpty(n) && clause.Contains(n))
                .OrderByDescending(n => n.Length).FirstOrDefault();
            var named = new HashSet<int>();
            var matches = new HashSet<int>();
            foreach (var row in candidates)
            {
                if (specified != null && specified != districtName(row.Area)) continue;
                var place = placeName(row.NameIndex);
                if (string.IsNullOrEmpty(place)) continue;
                if (HasPromise && place.Length >= 2 && place != "餐厅" && place != "餐馆" &&
                    clause.IndexOf(place, StringComparison.OrdinalIgnoreCase) >= 0)
                    named.Add(row.Spot);
                else if (Suggests(place)) matches.Add(row.Spot);
            }
            return named.Count > 0 ? named : matches;
        }

        bool Suggests(string place)
        {
            return food switch
            {
                "汉堡" or "炸鸡" or "快餐" or "肯德基" => place.Contains("快餐") || place.Contains("汉堡"),
                "甜点" => place.Contains("甜品") || place.Contains("甜点"),
                "披萨" or "意面" => place.Contains("意大利"),
                _ => food != null && place.Contains(food)
            };
        }

        internal bool Highlight(string name) => (!Personal || invitation != null && !later) && MatchesDish(name);
        internal bool MatchesDish(string name) => Dish(food, name);

        static bool Dish(string food, string name)
        {
            if (food == null || string.IsNullOrWhiteSpace(name) || !name.Contains(food)) return false;
            // The winter catalogue also contains hamburger steak dishes.
            return food != "汉堡" || (!name.Contains("汉堡肉") && !name.Contains("汉堡排"));
        }
    }
}
