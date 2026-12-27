using System;
using System.Collections.Generic;
using System.Linq;

namespace LovePlus.AI
{
    public sealed class LovePlusAiSceneSpot
    {
        public readonly string Id;
        public readonly string Title;
        public readonly uint Selector;
        public readonly bool PerHeroineRoom;
        public readonly bool IsOutdoor;
        public readonly string SuggestedOutfitHint;
        public readonly string[] Keywords;

        public LovePlusAiSceneSpot(string id, string title, uint selector, bool isOutdoor,
            string suggestedOutfitHint, string[] keywords, bool perHeroineRoom = false)
        {
            Id = id;
            Title = title;
            Selector = selector;
            IsOutdoor = isOutdoor;
            SuggestedOutfitHint = suggestedOutfitHint;
            Keywords = keywords ?? Array.Empty<string>();
            PerHeroineRoom = perHeroineRoom;
        }

        public uint ResolveSelector(int girl) =>
            PerHeroineRoom ? (uint)(483 + Math.Max(0, Math.Min(2, girl))) : Selector;

        public bool Matches(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return false;
            var q = query.Trim();
            if (string.Equals(Id, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Title, q, StringComparison.OrdinalIgnoreCase) ||
                Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return Keywords.Any(k => q.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     k.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    /// <summary>
    /// Verified original background selectors for multi-location AI dates and room visits,
    /// paired with native PICA scene lighting and context-aware outfit coordination hints.
    /// </summary>
    public static class LovePlusAiSceneCatalog
    {
        public const string DefaultSceneId = "my_room";

        // Selector 23 is a street backdrop used to depict an unspecified outing in video calls.
        public static readonly LovePlusAiSceneSpot VideoOutdoors =
            new LovePlusAiSceneSpot("video_outdoors", "外出中", 23, true, null, null);

        private static readonly LovePlusAiSceneSpot[] spots =
        {
            new LovePlusAiSceneSpot("my_room", "我的房间", 489, false, null,
                new[] { "我的房间", "回房间", "回家", "家里", "你家", "回屋" }),
            new LovePlusAiSceneSpot("her_room", "她的房间", 483, false, "日常私服",
                new[] { "你的房间", "她的房间", "去你房间", "去你家", "闺房" }, perHeroineRoom: true),
            new LovePlusAiSceneSpot("park", "喷泉公园", 2, true, "日常私服",
                new[] { "公园", "喷泉", "散步", "湖边步道" }),
            new LovePlusAiSceneSpot("coast", "海滨海岸", 123, true, "夏装",
                new[] { "海边", "沙滩", "海岸", "看海", "海风", "湖畔" }),
            new LovePlusAiSceneSpot("cafe", "街角咖啡馆", 98, true, "日常私服",
                new[] { "咖啡馆", "咖啡店", "喝咖啡", "下午茶", "甜品店" }),
            new LovePlusAiSceneSpot("cafe_booth", "餐厅卡座", 10, false, "日常私服",
                new[] { "餐厅", "家庭餐厅", "卡座", "吃点东西", "吃饭" }),
            new LovePlusAiSceneSpot("amusement_park", "摩天轮游乐园", 75, true, "日常私服",
                new[] { "游乐园", "摩天轮", "游乐场" }),
            new LovePlusAiSceneSpot("aquarium", "水族馆广场", 85, true, "日常私服",
                new[] { "水族馆", "海洋馆", "看鱼", "看海豚" }),
            new LovePlusAiSceneSpot("shrine", "樱花神社", 25, true, "日常私服",
                new[] { "神社", "参拜", "鸟居", "祈福", "抽签" }),
            new LovePlusAiSceneSpot("shopping_street", "商店街", 50, true, "日常私服",
                new[] { "商店街", "逛街", "买东西", "商业街" }),
            new LovePlusAiSceneSpot("art_museum", "美术馆花园", 125, true, "日常私服",
                new[] { "美术馆", "画展", "看展", "博物馆" }),
            new LovePlusAiSceneSpot("classroom", "学校教室", 142, false, "校服",
                new[] { "教室", "班级", "课桌", "回学校" }),
            new LovePlusAiSceneSpot("rooftop", "学校天台", 159, true, "校服",
                new[] { "天台", "屋顶", "楼顶" }),
        };

        public static IReadOnlyList<LovePlusAiSceneSpot> All => spots;

        public static LovePlusAiSceneSpot FindById(string id) =>
            string.IsNullOrWhiteSpace(id)
                ? spots[0]
                : spots.FirstOrDefault(s => string.Equals(s.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) ?? spots[0];

        public static LovePlusAiSceneSpot Resolve(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            var q = query.Trim();
            if (string.Equals(q, "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(q, "null", StringComparison.OrdinalIgnoreCase))
                return null;
            var exact = spots.FirstOrDefault(s =>
                string.Equals(s.Id, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.Title, q, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            return spots.FirstOrDefault(s => s.Matches(q));
        }

        public static LovePlusAiSceneSpot DetectSceneRequestFromInput(string userInput)
        {
            if (string.IsNullOrWhiteSpace(userInput)) return null;
            var text = userInput.Trim();
            if (text.Contains("不要去") || text.Contains("不去") || text.Contains("别去") || text.Contains("不想去"))
                return null;
            var hasTravelVerb = text.Contains("去") || text.Contains("到") || text.Contains("回") ||
                                text.Contains("走走") || text.Contains("逛") || text.Contains("看看") ||
                                text.Contains("坐坐") || text.Contains("约会") || text.Contains("换个地方") ||
                                text.Contains("场景");
            if (!hasTravelVerb) return null;
            foreach (var spot in spots)
            {
                foreach (var kw in spot.Keywords)
                {
                    if (text.Contains(kw)) return spot;
                }
            }
            return null;
        }

        public static string BuildPromptGuidance() =>
            "\n场景切换（可选字段 scene）：支持和玩家一起切换约会或聊天地点，可选 ID 为 " +
            string.Join("、", spots.Select(s => s.Id + "(" + s.Title + ")")) +
            "。仅当玩家明确提议去某处、换个地方走走或回房间时填写 scene；若当前穿着居家睡衣却要出门去室外/学校/咖啡馆，可同时在 wardrobe.outfit 中换上合适的“日常私服”“夏装”或“校服”。普通原地聊天不要填 scene。";
    }
}
