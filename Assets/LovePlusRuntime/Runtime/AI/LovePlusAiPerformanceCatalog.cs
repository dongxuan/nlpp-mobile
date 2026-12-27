using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace LovePlus.AI
{
    [UnityEngine.Scripting.Preserve]
    public sealed class LovePlusAiPerformanceCatalog
    {
        public const int FaceCount = 64;
        public const int MotionCount = 1370;
        public const uint Idle = 0x27a;
        public const uint Stand = 0x212;

        // The reviewed clips keep the moment readable in the conversation shot
        // on all three heroines. Source references are in the AI demo notes.
        private static readonly (uint Selector, string Use)[] ConversationMotions = {
            (70, "抬手到肩边示意。用于问好、轻快地接话或道别。"),
            (700, "轻低头再抬起。用于认同、听懂、轻声安慰或表示感谢。"),
            (48, "抬手到脸侧并歪头。用于好奇、追问、认真想听下文。"),
            (23, "垂眼低头再歪头。用于斟酌、回想或有一点为难。"),
            (46, "手靠近脸边、偏头。用于被夸后的羞涩或亲近的玩笑。"),
            (941, "抬手到肩侧后轻轻向外一让。用于礼貌问好或向熟人问候。"),
            (291, "轻轻抬一只手，随后放下。用于女主真的要道别、说晚安。"),
            (6, "双手收拢到脸侧、歪头。用于听到具体细节后真心赞叹对方懂得多。"),
            (25, "略抬肩和双手，随即放松。用于带笑反问或说一件无伤大雅的趣事。"),
            (50, "双手收在身前，低头再抬起。用于被逗乐、低头忍笑。"),
            (694, "单手朝前轻送再放下。用于说明自己只是开玩笑，缓和刚才的逗趣。"),
            (277, "手抬到耳旁短暂停住。用于语气亲近地提醒对方别忘了一件事。"),
            (293, "抬一只手到头侧，微微侧倾。用于带歉意地婉拒或提议改天。"),
            (310, "双手在身前稍稍摊开。用于解释自己的考虑，或给不强硬的补充说明。"),
            (746, "两手迅速抬到肩旁再放下。用于刚被误会、连忙澄清，幅度比平常解释更大。"),
            (407, "微垂眼，低头后抬起。用于对方失望时放软语气，真诚说出让对方宽心的话。"),
            (428, "短暂向旁边转头，再看回来。只用于她留意到谈话里确有的附近动静。"),
            (519, "手抵近下巴后放下。用于听到意外的细节，略作思考再接话。"),
            (690, "低头把手带到脸侧，随后收回。用于认真道谢或因别人的支持而感动。"),
            (1083, "歪头后轻轻点一下，手臂略松开。用于听懂对方的理由后，对其认真或执着表示认可。"),
            (1324, "抱臂俯身打量，再站直。用于仔细评价对方刚展示的事物，或认真琢磨一个细节。"),
            (45, "双手抬到脸侧并歪头。用于开心欣喜、充满期待地回应。"),
            (51, "双臂轻摆并歪头。用于心情雀跃、轻快撒娇或俏皮互动。"),
            (65, "双手轻抬再放下并歪头。用于温柔请求、展示新装扮或期待对方评价。"),
            (688, "双臂轻摆并抬头。用于元气满满地鼓励对方或精神振奋地答应。"),
            (702, "侧身抱臂并低头再抬起。用于假装生气、轻微闹别扭或表达一点小委屈。"),
        };

        // Expressive upper-body response actions available when the player asks her to perform an action or pose.
        // Every clip here keeps head and shoulders cleanly framed in the locked L+ upper-body conversation camera.
        private static readonly (uint Selector, string Use)[] ShowcaseActionMotions = {
            (594, "双手抬到脸侧。用于玩家要她捧脸、捂脸害羞。"),
            (751, "双手轻抬并左右转头。用于玩家要她摇摇头或左右看看。"),
            (275, "双手合到下巴前再放下。用于玩家要她双手合十拜托或撒娇。"),
            (307, "单手抬到额前再放下。用于玩家要她敬个礼、扶额或眺望。"),
            (231, "双手轻抬并轻轻侧身回正。用于玩家要她侧转展示上半身效果。"),
            (641, "抱臂站立并侧头轻晃。用于玩家要她抱起手臂思考。"),
        };

        public static readonly uint[] ThinkingMotionSelectors = { 48, 519, 23 };
        public static readonly uint[] WardrobeShowcaseSelectors = { 65, 46, 51, 6 };

        public static uint[] GetAmbientIdleSelectors(string mood)
        {
            switch (mood)
            {
                case LovePlusAiMoodState.Happy:
                case LovePlusAiMoodState.Playful:
                    return new uint[] { 51, 25, 700 };
                case LovePlusAiMoodState.Affectionate:
                case LovePlusAiMoodState.Shy:
                    return new uint[] { 46, 700, 50 };
                case LovePlusAiMoodState.Worried:
                    return new uint[] { 407, 23, 700 };
                case LovePlusAiMoodState.Sulky:
                    return new uint[] { 702, 23 };
                default:
                    return new uint[] { 48, 700, 428 };
            }
        }

        [UnityEngine.Scripting.Preserve]
        [JsonObject(MemberSerialization.OptOut)]
        public sealed class Choice
        {
            public string label;
            public string state;
            public bool tentative;
            public string[] tags;
            public int canonical;
            public string use;
            public string boundary;
            public float seconds;

            public bool CanSuggest => state != "excluded" && state != "revise";
            public bool Matches(string query) => label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (tags ?? Array.Empty<string>()).Any(tag => tag.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // JSON fields are read by Json.NET in the IL2CPP player.
        [JsonProperty] private string schema;
        [JsonProperty] private Choice[][] faces;
        [JsonProperty] private Choice[][] motions;

        public static LovePlusAiPerformanceCatalog Load(string json)
        {
            var catalog = JsonConvert.DeserializeObject<LovePlusAiPerformanceCatalog>(json);
            if (catalog?.schema != "loveplus-ai-performance-catalog-v1" ||
                !Valid(catalog.faces, FaceCount) || !Valid(catalog.motions, MotionCount))
                throw new FormatException("AI 表现目录不完整。");
            for (var id = 0; id < FaceCount; id++)
                foreach (var choice in catalog.faces[id])
                    if (choice.canonical < 0 || choice.canonical > id || string.IsNullOrWhiteSpace(choice.use))
                        throw new FormatException("AI 表情选用说明无效。");
            foreach (var row in catalog.motions)
                foreach (var choice in row)
                    if (!(choice.seconds > 0 && choice.seconds <= 35))
                        throw new FormatException("AI 动作时长无效。");
            return catalog;
        }

        private static bool Valid(Choice[][] rows, int length) =>
            rows?.Length == length && rows.All(row => row?.Length == 3 &&
                row.All(choice => choice != null && !string.IsNullOrWhiteSpace(choice.label)));

        public Choice Face(int girl, uint id) => faces[id][girl];
        public Choice Motion(int girl, uint id) => motions[id][girl];
        public static string FaceId(uint id) => "face_" + id.ToString("D3", CultureInfo.InvariantCulture);
        public static string MotionId(uint id) => "motion_" + id.ToString("D4", CultureInfo.InvariantCulture);

        private static bool ReadId(string value, string prefix, int count, out uint id)
        {
            id = 0;
            return value != null && value.StartsWith(prefix, StringComparison.Ordinal) &&
                uint.TryParse(value.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
                id < count;
        }

        public static bool TryFace(string value, out uint id)
        {
            switch (value)
            {
                case "neutral": id = 0; return true;
                case "smile": id = 1; return true;
                case "shy": id = 10; return true;
                default: return ReadId(value, "face_", FaceCount, out id);
            }
        }

        public static bool TryMotion(string value, out uint id)
        {
            switch (value)
            {
                case "idle": id = Idle; return true;
                case "stand": id = Stand; return true;
                default: return ReadId(value, "motion_", MotionCount, out id);
            }
        }

        public static string RequestedId(string input, bool face)
        {
            var prefix = face ? "face_" : "motion_";
            var kind = face ? "表情" : "动作";
            var match = Regex.Match(input.Trim(), @"^(?:请\s*)?(?:(?:切换到?|播放|做|试试|换成)\s*)?(?:" +
                kind + @"\s*(?:第\s*)?([0-9]+)\s*号?|" + prefix + @"([0-9]+))[。！!？?]?$",
                RegexOptions.CultureInvariant);
            var number = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            return uint.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
                id < (face ? FaceCount : MotionCount) ? (face ? FaceId(id) : MotionId(id)) : null;
        }

        public static bool IsConversationMotion(uint id) => ConversationMotions.Any(motion => motion.Selector == id);

        public uint[] GetConversationMotions(int girl) => ConversationMotions
            .Where(motion => Motion(girl, motion.Selector).CanSuggest)
            .Select(motion => motion.Selector).ToArray();

        public uint[] GetShowcaseMotions(int girl) => ShowcaseActionMotions
            .Where(motion => Motion(girl, motion.Selector).CanSuggest)
            .Select(motion => motion.Selector).ToArray();

        public uint[] GetSelectableMotions(int girl) => GetConversationMotions(girl)
            .Concat(GetShowcaseMotions(girl)).Distinct().ToArray();

        public string Prompt(int girl, IReadOnlyCollection<uint> motionCandidates, string requestedFace, string requestedMotion,
            IReadOnlyList<string> recentMotions = null, IReadOnlyDictionary<uint, string> motionLabels = null)
        {
            var text = new StringBuilder(
                "\n先结合她当前的心情连续性与玩家的话写出回复，再选择她此刻的心情 mood（calm/happy/affectionate/shy/playful/curious/worried/sulky）、" +
                "情绪浓度 mood_intensity（0.2~1.0 数值）、表情 expression 和主动作 motion。" +
                (motionLabels != null ? "有第二个动作时填写 secondary_motion，没有就填 null。\n" :
                    "若台词较长且后半句有语气转折，可选填 secondary_motion（另一动作编号或 null）。\n") +
                "日常开心或温和接话可用 face_005 浅笑；轻松调侃可用 face_022；安抚关切可用 face_021；认真疑问可用 face_040；小委屈或不满可用 face_002；" +
                "被当面夸得不好意思可用 face_012 或 face_010。语气平静时用 face_000。别因为玩家提到一种情绪就机械模仿玩家的情绪。\n" +
                "近景动作：按她这句在做什么来选，比如赞叹、解释、婉拒、打趣、开心、闹小别扭或道别。平静倾听时用 idle。避免连续重复最近刚做过的动作。\n");
            if (recentMotions != null && recentMotions.Count > 0)
                text.Append("最近已使用过的动作（尽量换用其他动作或 idle）：").Append(string.Join(", ", recentMotions)).Append('\n');
            if (motionLabels != null)
            {
                text.Append("当前姿势可用的原生动作，按意图选用。如果愿意回应他先做甲、再做乙的请求，哪怕只说一个字，" +
                    "也要按顺序把两个不同动作分别填入 motion 和 secondary_motion。缺少合适动作时可查询候选或只做能做的部分，" +
                    "不要声称做出无法展示的动作。\n");
                foreach (var pair in motionLabels)
                    text.Append(MotionId(pair.Key)).Append(' ').Append(pair.Value).Append('\n');
            }
            else foreach (var motion in ConversationMotions)
                if (motionCandidates.Contains(motion.Selector))
                    text.Append(MotionId(motion.Selector)).Append(' ').Append(motion.Use).Append('\n');
            if (motionLabels == null && ShowcaseActionMotions.Any(motion => motionCandidates.Contains(motion.Selector)))
            {
                text.Append("特色上半身动作（玩家主动要求做动作/摆姿势时优先选用，全程保持上半身特写）：\n");
                foreach (var motion in ShowcaseActionMotions)
                    if (motionCandidates.Contains(motion.Selector))
                        text.Append(MotionId(motion.Selector)).Append(' ').Append(motion.Use).Append('\n');
            }
            text.Append("表情候选：\n");
            var groups = new HashSet<int>();
            for (var id = 0; id < FaceCount; id++)
            {
                var choice = faces[id][girl];
                if (!choice.CanSuggest || !groups.Add(choice.canonical)) continue;
                // Number references in the notes are original face selectors.
                text.Append(FaceId((uint)id)).Append(' ').Append(choice.label).Append(' ').Append(choice.use)
                    .Append(' ').Append(choice.boundary).Append('\n');
            }
            if (TryFace(requestedFace, out var face))
                text.Append("识别到明确表情请求：").Append(requestedFace).Append(' ').Append(Face(girl, face).label).Append('\n');
            if (TryMotion(requestedMotion, out var requestedSelector))
                text.Append("识别到明确动作请求：").Append(requestedMotion).Append(' ').Append(Motion(girl, requestedSelector).label).Append('\n');
            text.Append("expression 和 motion 必须填写候选 ID；表情用 face_ 加三位数字，动作使用列出的编号或 idle。台词不要带表情或动作说明。");
            return text.ToString();
        }
    }
}
