using System;
using System.Linq;
using System.Threading;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using Api = LovePlus.Scenario.LovePlusCompanionChat;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        CancellationTokenSource personaRequest;
        static readonly string[] Samples =
        {
            "我今天第一次自己修收音机，修得乱七八糟，等修好了再给你听。",
            "我妈发烧了，不过我没事。刚才在陪她。",
            "对不起，这两次我都没去。下回你还愿意跟我见面吗？"
        };

        void StopPersonaTest()
        {
            var previous = personaRequest;
            personaRequest = null;
            previous?.Cancel();
        }

        void PersonaTestMenu()
        {
            if (!DebugVisible || !HasConnection) { status.text = "请先配置对话模型。"; return; }
            Begin(Page.PersonaTest, "人格试读", null, "仅供调试 · 返回即停止，不写入聊天或存档。");
            Row(editModel, Accent, 11);
            Row("选一题即可试读。会向当前对话模型依次发送三份内置人设和虚构对话，消耗 API 额度。不会发送存档、真实聊天或补充提示词。", Ink);
            for (int i = 0; i < Samples.Length; i++)
            {
                int index = i;
                Row(Samples[i], Ink, 11, Tint);
                Link(new[] { "日常分享", "谁生病了", "连续两次失约后道歉" }[i] + " · 试读", () => RunPersonaTest(index));
            }
        }

        // Always use fresh synthetic data. In particular, never load a real
        // room, profile, recall index, save slot, game clock or player name.
        static JArray SampleRequest(int who, int sample)
        {
            var at = new DateTime(2026, 12, 20, 17, 0, 0);
            var simulated = new Journal.History { girl = who };
            var world = new LovePlusCompanionWorld { girl = who, characterType = who == 2 ? 2 : 3, now = at };
            var room = new LovePlus.AI.LovePlusAiHeroineMemory();
            if (sample == 2)
            {
                simulated.Append(new Journal.Turn { id = "sms", sent = "我今晚又没赶上，放了你鸽子。",
                    received = "我知道了。", repliedAt = "2026-12-19 19:00:00.000",
                    personal = true, world = true, expanded = true, impression = "missed" });
                room.floors.Add(new LovePlus.AI.LovePlusAiFloor { id = "video", channel = "视频",
                    sent = "今天是我失约了。", received = "嗯。", atTicks = at.AddDays(-2).Ticks, impression = "missed" });
            }
            var plan = new LovePlusCompanionTools(world, simulated, new Journal.Pending(), Samples[sample],
                true, true, 20, false, room: room);
            return Api.Compose(who, "", Samples[sample], simulated, true, true, true, world.characterType,
                turns: 20, extra: plan.Context(false), gameTime: at, room: room, structuredSms: plan.ReadImpressions);
        }

        async void RunPersonaTest(int index)
        {
            if (personaRequest != null || page != Page.PersonaTest || !DebugVisible || !HasConnection) return;
            using var source = personaRequest = new CancellationTokenSource();
            bool Active() => this != null && source == personaRequest && !source.IsCancellationRequested &&
                DebugVisible && page == Page.PersonaTest && current?.Invoke() != false;
            try
            {
                var order = Enumerable.Range(0, 3).OrderBy(_ => Guid.NewGuid()).ToArray();
                var replies = new string[3];
                var reveal = new string[3];
                void Show(bool showNames)
                {
                    Begin(Page.PersonaTest, "匿名试读", null, "本次试读不会加入记忆。");
                    Row(Samples[index], Accent, 11, Tint);
                    for (int i = 0; i < replies.Length; i++)
                        Row("甲乙丙"[i] + "　" + (showNames ? reveal[i] + "\n" : "") + replies[i], Ink, 11);
                    if (!showNames) Link("揭晓角色与判断", () => Show(true));
                    Link("返回选题", PersonaTestMenu);
                }
                Begin(Page.PersonaTest, "匿名试读", null, "返回即停止");
                Row(Samples[index], Accent, 11, Tint);
                for (int i = 0; i < 3; i++)
                {
                    if (!Active()) return;
                    status.text = $"正在试读 {i + 1} / 3 · 返回即停止";
                    var result = await Api.SendAsync(editUrl, editModel, editKey, SampleRequest(order[i], index),
                        source.Token, effort: editEffort);
                    if (!Active()) return;
                    if (result.Error != null || !LovePlusCompanionImpression.TrySms(result.Text, out var body, out var tag))
                    {
                        status.text = result.Error ?? "未收到可读的试读内容。";
                        Link("返回选题", PersonaTestMenu);
                        return;
                    }
                    var name = LovePlus.AI.LovePlusAiContext.Names[order[i]];
                    replies[i] = body.Replace("【称呼】", "你").Replace(name, "我")
                        .Replace("爱花", "我").Replace("凛子", "我").Replace("宁宁", "我");
                    reveal[i] = name + " · " + (tag == null ? "本机判断" : "模型判断") + " · " +
                        LovePlusCompanionImpression.Resolve(Samples[index], tag);
                }
                Show(false);
            }
            catch (Exception)
            {
                if (Active()) { status.text = "试读中断，未自动重发。"; Link("返回选题", PersonaTestMenu); }
            }
            finally { if (personaRequest == source) personaRequest = null; }
        }
    }
}
