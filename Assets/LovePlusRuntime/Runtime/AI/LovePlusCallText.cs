using System.Text;
using System.Text.RegularExpressions;

namespace LovePlus.AI
{
    public static class LovePlusCallText
    {
        // Match cue labels and common stage directions at the start of a parenthetical.
        // Unrecognized parentheticals may be part of the spoken sentence.
        private static readonly Regex ActionCue = new Regex(
            @"^\s*(?:(?:动作|表情|语气|神态|舞台说明)\s*[：:]|" +
            @"(?:(?:她|我|轻轻(?:地)?|悄悄(?:地)?|慢慢(?:地)?|微微(?:地)?|稍微|害羞地|开心地|温柔地|不好意思地|有些害羞地|突然|然后)\s*)*" +
            @"(?:(?:微笑|浅笑|偷笑|轻笑|苦笑|抿嘴|噘嘴|撅嘴|点头|摇头|眨眼|脸红|叹气|吸气|" +
            @"挥手|摆手|歪头|比心|吐舌|低头|抬头|转身|凑近|靠近|沉默|停顿|笑)" +
            @"(?:了一下|了|一下|不语|着说|着)?(?=\s|[，,。！？!?；;、…（(]|$)|" +
            @"捂住脸|捂着脸|捂脸|捧着脸|捂嘴|捂着嘴|拍了拍|揉了揉|挠了挠|眨了眨眼|挥了挥手|" +
            @"歪了歪头|点了点头|摇了摇头|笑了笑|叹了口气|脸颊泛红|脸颊微红|红着脸|嘴角微微上扬|" +
            @"笑着挥手|笑着挥了挥手|微笑着看|看着你|看着镜头|低下头|抬起头|移开视线|看向镜头|伸出手|抬起手|深吸一口气|压低声音|轻声说|小声说|用\S{1,12}的语气))",
            RegexOptions.CultureInvariant);

        public static string Spoken(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;

            StringBuilder spoken = null;
            var depth = 0;
            var opening = 0;
            var copiedThrough = 0;
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (ch == '(' || ch == '（')
                {
                    if (depth == 0) opening = i;
                    depth++;
                }
                else if ((ch == ')' || ch == '）') && depth > 0)
                {
                    depth--;
                    if (depth != 0 || !ActionCue.IsMatch(line.Substring(opening + 1, i - opening - 1)))
                        continue;

                    spoken ??= new StringBuilder(line.Length);
                    spoken.Append(line, copiedThrough, opening - copiedThrough);
                    copiedThrough = i + 1;
                }
            }

            if (spoken == null) return line;
            return spoken.Append(line, copiedThrough, line.Length - copiedThrough).ToString();
        }
    }
}
