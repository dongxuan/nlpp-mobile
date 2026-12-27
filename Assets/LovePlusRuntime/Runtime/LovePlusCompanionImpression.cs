using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    // No generated free text, arbitrary score or side effect is accepted here.
    // A missing field on old turns is distinct from a model finding no event.
    public static class LovePlusCompanionImpression
    {
        public const string Rule =
            "在本轮最终回复对象中另填 impression 字符串，仅根据他这一次新说的内容，按发生顺序用英文逗号分隔至多三项。" +
            "worry 他本人不适，family 亲友不适，better 他本人好转，family_ok 亲友好转，missed 他确实新失约，" +
            "hurt 他明确疏远或说了伤人的话，sorry 他为伤害道歉，kept 他已履行此前承诺，warm 他表达亲近或关心，looking 两人期待见面。" +
            "否定、引用、假设、玩笑、仅仅承诺、复述旧事、他人遭遇和无法确认的事都不算相应事件。其余填 none。" +
            "他提到亲友生病时要分清谁不舒服。不要把字段写进台词或笔记。";

        public const string SmsRule = "\n需要工具时照常调用。" + Rule +
            "\n最终回复必须是 JSON，两个字段都要保留。格式为 {\"sms\":\"给他的短信正文\",\"impression\":\"none\"}，按本轮实际情况填写。" +
            "多条短信在 sms 内用 \\n 分隔。即使历史消息只有正文，这次也必须返回完整对象。";

        public const string SmsHeader = "[L TALK · 本轮短信原文如下。最终回复只用 JSON，必须同时填 sms 和 impression，判断时不重复计入旧事。]\n";

        static readonly HashSet<string> Known = new(StringComparer.Ordinal)
            { "worry", "family", "better", "family_ok", "missed", "hurt", "sorry", "kept", "warm", "looking" };

        public static string Validate(string value)
        {
            if (value == "none" || value == null) return value;
            if (value.Length > 48) return null;
            var parts = value.Split(',');
            if (parts.Length > 3) return null;
            var events = new List<string>(3);
            foreach (var part in parts)
            {
                var tag = part.Trim();
                if (!Known.Contains(tag)) return null;
                if (!events.Contains(tag)) events.Add(tag);
            }
            return string.Join(",", events);
        }

        public static string Read(JToken field) =>
            field?.Type == JTokenType.String ? Validate((string)field) : null;

        // Keep ordinary plain-text providers usable. Broken envelopes must not leak
        // into the UI, voice, notes, or the next request's conversation history.
        public static bool TrySms(string raw, out string text, out string impression)
        {
            text = impression = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var body = raw.Trim();
            if (body.StartsWith("```", StringComparison.Ordinal))
            {
                body = body.Trim('`').Trim();
                if (body.StartsWith("json", StringComparison.OrdinalIgnoreCase)) body = body.Substring(4).Trim();
            }
            if (body.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    var obj = JObject.Parse(body);
                    if (obj["sms"]?.Type != JTokenType.String) return false;
                    impression = Read(obj["impression"]);
                    body = ((string)obj["sms"]).Trim();
                }
                catch (Newtonsoft.Json.JsonException) { return false; }
            }
            if (body.Length > 2000 || body.StartsWith("{", StringComparison.Ordinal) ||
                body.IndexOf("impression", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (body.Contains(":") || body.Contains("：") || body.Contains("=")) || body.Contains("\"sms\"")) return false;
            text = LovePlusCompanionChat.SmsText(body);
            return !string.IsNullOrWhiteSpace(text);
        }

        // Old archives and endpoints which reply in plain text get a deliberately
        // conservative reading. Scope subjects and negation to individual clauses.
        static bool Has(string s, params string[] words) => words.Any(s.Contains);
        static readonly char[] Breaks = "，,。！!？?；;\n".ToCharArray();
        static readonly char[] SentenceEnds = "。！!？?；;\n".ToCharArray();
        static readonly char[] Commas = "，,".ToCharArray();

        // Preserve a statement before a follow-up question, while keeping
        // hypothetical or quoted clauses in the same sentence out of memory.
        static IEnumerable<string> Statements(string sent)
        {
            if (Has(sent, "“", "「", "‘", "\"")) yield break;
            int start = 0;
            while (start < sent.Length)
            {
                int end = sent.IndexOfAny(SentenceEnds, start);
                if (end < 0) end = sent.Length;
                var sentence = sent.Substring(start, end - start).Trim();
                bool question = end < sent.Length && (sent[end] == '?' || sent[end] == '？');
                start = end + 1;
                if (question || Has(sentence, "如果", "假如", "要是", "万一", "开玩笑", "比如", "他说", "她说")) continue;
                foreach (var clause in sentence.Split(Commas, StringSplitOptions.RemoveEmptyEntries))
                    yield return clause.Trim();
            }
        }
        static bool Other(string s) => Has(s, "妈妈", "爸爸", "我妈", "我爸", "父母", "家人", "姐姐", "妹妹",
            "哥哥", "弟弟", "同学", "同事", "朋友", "奶奶", "爷爷", "我姐", "我妹", "我哥", "我弟", "我家人");
        static bool Symptom(string s) => Has(s, "生病", "发烧", "发热", "不舒服", "好累", "失眠", "头疼", "头痛", "感冒");
        static bool Denied(string s) => Has(s, "没发", "没有发", "不发", "不会发", "没生", "没有生", "没感冒",
            "没有感冒", "没什么不舒服", "没有不舒服", "不头疼", "没头疼", "没有头疼", "没失眠", "不是我", "没觉得");

        public static string Resolve(string sent, string value)
        {
            if (value == "off" || value == "none" || string.IsNullOrWhiteSpace(sent) ||
                sent.StartsWith("（", StringComparison.Ordinal) || sent.StartsWith("【环境事件", StringComparison.Ordinal)) return "none";
            var model = Validate(value);
            var result = new List<string>(3);
            void Add(string kind)
            {
                if (result.Count < 3 && !result.Contains(kind)) result.Add(kind);
            }
            if (model != null)
            {
                // An explicit contradiction in the same message beats a bad label.
                foreach (var kind in model.Split(','))
                {
                    if ((kind == "worry" || kind == "family") && Symptom(sent))
                    {
                        var symptoms = sent.Split(Breaks).Where(s => Symptom(s) && !Denied(s) &&
                            !Has(s, "如果", "要是", "假如", "万一", "开玩笑")).ToArray();
                        if (symptoms.Length == 0) continue;
                        if (symptoms.All(Other)) { Add("family"); continue; }
                        if (symptoms.All(s => !Other(s) && s.Contains("我"))) { Add("worry"); continue; }
                    }
                    if (kind == "missed" && Has(sent, "没失约", "没有失约", "如果", "假如", "要是")) continue;
                    Add(kind);
                }
            }
            else
            {
                foreach (var s in Statements(sent))
                {
                    bool other = Other(s);
                    if (Has(s, "好多了", "已经没事", "不疼了", "退烧了", "康复了", "不发烧了")) Add(other ? "family_ok" : "better");
                    else if (Symptom(s) && !Denied(s) && !Has(s, "你发", "你生病", "你是不是", "你不舒服", "你头疼", "你感冒") &&
                        (other || s.Contains("我") || !Has(s, "你", "他", "她", "它") && s.Length <= 8)) Add(other ? "family" : "worry");
                    if (other || Has(s, "不是我", "没有失约", "没失约", "没放", "没有放", "别说", "才怪")) continue;
                    if (Has(s, "我失约", "我又失约", "放了你鸽子", "我放鸽子", "放你鸽子")) Add("missed");
                    else if (Has(s, "不想见你", "取消约会", "别理我", "讨厌你", "不想你", "不喜欢你", "不爱你")) Add("hurt");
                    else if (Has(s, "想你", "喜欢你", "好可爱", "爱你", "抱抱")) Add("warm");
                    else if (Has(s, "约好了", "明天见", "期待见")) Add("looking");
                    if (Has(s, "对不起", "抱歉", "误会了")) Add("sorry");
                }
            }
            return result.Count == 0 ? "none" : string.Join(",", result);
        }
    }
}
