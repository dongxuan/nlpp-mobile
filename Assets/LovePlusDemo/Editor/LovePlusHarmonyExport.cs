using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LovePlus.Demo.Editor
{
    // Patch only the generated DevEco entry module. Fail loudly on an unknown engine template.
    public static class LovePlusHarmonyExport
    {
        public static void Install(string project, string host)
        {
            var root = Path.Combine(project, "entry/src/main/ets");
            var candidates = Directory.GetFiles(root, "*.ets", SearchOption.AllDirectories)
                .Where(path => {
                    var text = File.ReadAllText(path);
                    return Regex.IsMatch(text, @"extends\s+UIAbility\s*\{") && text.Contains("TuanjiePlayer");
                }).ToArray();
            if (candidates.Length != 1)
                throw new InvalidDataException("Expected one Tuanjie entry UIAbility.");
            var pathName = candidates[0];
            var source = File.ReadAllText(pathName);
            const string marker = "import { LovePlusHost } from './LovePlusHost';";
            if (!source.Contains(marker))
            {
                var create = Regex.Match(source, @"onWindowStageCreate\s*\(\s*(\w+)\s*:[^)]*\)\s*(?::\s*void\s*)?\{");
                var destroy = Regex.Match(source, @"onWindowStageDestroy\s*\(\s*\)\s*(?::\s*void\s*)?\{");
                var ability = Regex.Match(source, @"extends\s+UIAbility\s*\{");
                if (!ability.Success || !create.Success || !destroy.Success ||
                    ability.Index >= create.Index || create.Index >= destroy.Index)
                    throw new InvalidDataException("Unsupported UIAbility lifecycle template.");
                source = source.Insert(destroy.Index + destroy.Length, "\n    this.nlppHost.detach();")
                    .Insert(create.Index + create.Length, "\n    this.nlppHost.attach(this.context, " + create.Groups[1].Value + ");")
                    .Insert(ability.Index + ability.Length, "\n  private nlppHost: LovePlusHost = new LovePlusHost();");
                source = marker + "\n" + source;
            }
            File.Copy(host, Path.Combine(Path.GetDirectoryName(pathName), "LovePlusHost.ets"), true);
            File.WriteAllText(pathName, source, new UTF8Encoding(false));
        }
    }
}
