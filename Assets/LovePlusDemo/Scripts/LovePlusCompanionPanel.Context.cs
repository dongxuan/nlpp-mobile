using System;
using System.Linq;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEngine;
using Life = LovePlus.Scenario.LovePlusCompanionLife;
using World = LovePlus.Scenario.LovePlusCompanionWorld;
using Context = LovePlus.Scenario.LovePlusCompanionContext;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        int historyPage;
        Journal.Turn deleteCandidate;

        void ContextSettings()
        {
            Begin(Page.ContextSettings, "共享上下文", null, SettingsChanged ? "有未保存的修改。返回设置后保存生效。" : "当前设置已保存。");
            void Selector(string title, int[] values, int current, Func<int, string> format, Action<int> change)
            {
                Row(title, Ink, 11);
                var rows = new LovePlusSettingRow[values.Length];
                RectTransform line = null;
                for (int i = 0; i < values.Length; ++i)
                {
                    int index = i;
                    int column = i % 4;
                    int count = Math.Min(4, values.Length - i + column);
                    if (column == 0) line = SettingLine(title);
                    float step = (Inner + 3) / count;
                    rows[i] = LovePlusSettingRow.Choice(line, font, title + " " + i, format(values[i]),
                        (column - (count - 1) / 2f) * step, 0, step - 3, values[i] == current, () =>
                        {
                            change(values[index]);
                            LovePlusSettingRow.Select(rows, index);
                            status.text = SettingsChanged ? "有未保存的修改。返回设置后保存生效。" : "当前设置已保存。";
                        });
                }
            }
            Selector("历史轮数", Context.TurnChoices, editTurns, n => n == int.MaxValue ? "按预算" : n.ToString(), n => editTurns = n);
            Row("你连发的一组消息和她的回复算一轮，回复分成多个气泡也算同一轮。约会时她主动说的开场白单独算一轮。短信、语音、视频、AI 爱相随和约会共享已授权的历史，合计计算轮数。0 轮关闭对话历史，「按预算」不按轮数隐藏。开启长期记忆时，先总结再隐藏，正文上限 256K，实际还受总预算限制。", Muted);
            Selector("上下文预算", Context.BudgetChoices, editBudget, Context.BudgetLabel, k => editBudget = k);
            int capacity = Capabilities(editUrl, editKey, editModel)?.ContextWindow ?? 0;
            if (capacity > 0) Row($"模型上下文上限 {capacity:N0} Token，包含输入和回复。", Accent);
            Row("每次请求优先保留角色、当前消息和工具结果，再从近到远带上整轮对话。按 Token 估算，预留回复空间。调大可能更慢、更贵，请留意模型上限。", Muted);
            Switch("查找相关旧对话", editRecall, () => { editRecall = !editRecall; ContextSettings(); });
            Row("允许分享日程与记事本并设置至少 3 轮时，可在限额内用最多 4 轮更早的相关原话替换较远的对话。本机按话题、关键词和时间筛选。私人计划开启时，还可从近 512 轮获准对话推算习惯、查找相关原话。无需额外向量服务。", Muted);
            Link("恢复默认值", () => { editTurns = Context.DefaultTurns; editBudget = Context.DefaultK; editRecall = true; ContextSettings(); });
        }

        void PageLinks(int index, int total, int size, Action<int> show)
        {
            if (total <= size) return;
            Row($"第 {index + 1} / {(total - 1) / size + 1} 页", Accent);
            if (index > 0) Link("上一页", () => show(index - 1));
            if ((index + 1) * size < total) Link("下一页", () => show(index + 1));
        }

        void CallsPage(LovePlusAiMemoryStore store, int index)
        {
            const int size = 8;
            var mem = store.ForGirl(girl);
            Begin(Page.CallHistory, "通话与见面", null, "按最近一次通话或见面回复标记上下文。");
            if (store.SaveFailed) Row("未能读取本机记录。", Rose);
            PageLinks(index, mem.floors.Count, size, i => CallsPage(store, i));
            foreach (var floor in mem.floors.AsEnumerable().Reverse().Skip(index * size).Take(size))
            {
                Row($"第 {floor.number} 轮 · {floor.channel} · {floor.at}" + (floor.HerOpening ? " · 她先开口" : ""), Accent);
                Row(LovePlusContextTrace.Label(mem.context, floor.id), Muted);
                var reference = LovePlusContextTrace.OtherChannel(history.context, floor.id, "短信");
                if (reference != null) Row(reference, Muted);
                if (!floor.HerOpening) Row("我　" + floor.sent, Ink, 11, Tint);
                Row(person + "　" + floor.Dialogue, Ink, 11, Color.white);
                Link("删除第 " + floor.number + " 轮", () =>
                {
                    if (phone?.Outbox.Count > 0) { status.text = "请先处理待发送的消息。"; return; }
                    Begin(Page.CallHistory, "删除第 " + floor.number + " 轮？", null);
                    Row("同时移除这轮留下的话题和笔记。已经发给模型的内容无法撤回。", Rose);
                    Link("确认删除", () =>
                    {
                        if (!current() || phone?.Outbox.Count > 0) { HistoryPage(historyPage); return; }
                        if (!store.DeleteFloor(girl, floor.id)) { status.text = "删除失败，请检查本机存储。"; return; }
                        try
                        {
                            history.life.self?.Forget(LovePlusCompanionSelf.Source("c", floor.id), history.life);
                            journal.ForgetCall(slot, girl, history.roomId, floor.id, pending);
                        }
                        catch (Exception) { storageError = true; status.text = "通话已删除，私人记录清理未完成。"; return; }
                        phone?.Revoke();
                        HistoryPage(historyPage);
                    });
                    Link("取消", () => CallsPage(store, index));
                });
            }
        }

        void HistoryPage(int index)
        {
            static string MinuteStamp(string at) => at?.Length >= 16 ? at.Substring(0, 16) : at;
            const int size = 15;
            int count = history.turns.Count;
            historyPage = Math.Min(index, Math.Max(0, count - 1) / size);
            deleteCandidate = null;
            bool progress = phone != null && history.roomId != null && journal != null &&
                Guid.TryParseExact(history.roomId,"N",out _) &&
                System.IO.File.Exists(LovePlusLongMemory.Location(journal,slot,girl,history.roomId)+".settings");
            Begin(Page.History, "聊天记录", progress ? "整理进度" : null, $"短信共 {count} 轮 · 最新在前");
            LovePlusAiMemoryStore calls = null;
            try { calls = LovePlusAiRoomLink.CallArchive(options, journal, slot, girl, history); }
            catch (Exception) { Row("暂时无法读取通话记录。", Rose); }
            var memory = calls?.ForGirl(girl);
            if (memory?.floors.Count > 0 || calls?.SaveFailed == true) Link("通话与见面记录", () => CallsPage(calls, 0));
            if (count > 0) Row(history.context == null ? "旧版没有记录发送范围。下次收到回复后可查看。" :
                "标记对应最近一次成功的短信回复。每轮包含你发的一组消息和她的回复。", Muted);
            if (!options.Record) Row("在主页「选项 → AI 陪伴」开启「本地经历记录」后，就能从聊天记约定。", Muted);
            if (count == 0) Row("等她回复第一条消息后，就能在这里查看。", Muted);
            PageLinks(historyPage, count, size, HistoryPage);
            int number = count - historyPage * size;
            foreach (var t in history.turns.AsEnumerable().Reverse().Skip(historyPage * size).Take(size))
            {
                var label = LovePlusContextTrace.Label(history.context, t.id);
                Row($"第 {(t.floor > 0 ? t.floor : number)} 轮 · {label}",
                    label == "未进入上下文" ? Rose : Accent);
                number--;
                if (pending.ContainsTurn(t.id)) Row("暂存中 · 保存游戏后写入记录", Rose);
                var reference = LovePlusContextTrace.OtherChannel(memory?.context, t.id, "通话或见面");
                if (reference != null) Row(reference, Muted);
                if (options.Record)
                {
                    Label(Box(body, "Sender", 4, y, 122, 29, Color.clear), "我  " + MinuteStamp(t.sentAt?.FirstOrDefault()),
                        9, Muted, TextAnchor.MiddleLeft);
                    Label(Round(body, "从这轮记约定", 128, y, 92, 29, Accent, 12, () =>
                    {
                        var stamp = t.sentAt?.FirstOrDefault() ?? t.repliedAt;
                        string Day(string text, string at) => at?.Length >= 10 && Life.Note.ParseDay(at.Substring(0, 10), out var day)
                            ? World.SuggestedDay(text, day) : "";
                        var herDay = Day(t.Reply, t.repliedAt ?? stamp);
                        var mine = Day(t.sent, stamp);
                        var useReply = herDay != "" && mine == "";
                        EditNote(Life.Promise, useReply ? t.Reply : t.sent,
                            target: useReply ? herDay : mine, discussing: true);
                        status.text = "请把短信改成双方商量的内容，核对日期和进展。";
                    }), "从这轮记约定", 10, Color.white, TextAnchor.MiddleCenter);
                    y += 33;
                }
                else Row("我  " + MinuteStamp(t.sentAt?.FirstOrDefault()), Accent);
                Row(t.sent, Ink, 11, Tint);
                if (!string.IsNullOrEmpty(t.acknowledgement)) Row(t.acknowledgement, Ink, 11, Color.white);
                Row(person + "  " + MinuteStamp(t.repliedAt), Accent);
                var reply = t.Reply.Length > 0 ? t.Reply.Replace("【称呼】", nickname) : "（这条旧回复无法显示）";
                Row(reply, Ink, 11, Color.white);
                Link("删除这轮", () =>
                {
                    deleteCandidate = t;
                    Begin(Page.ForgetTurn, "删除这轮短信", "确认删除");
                    Row(t.sent, Ink, 11, Tint);
                    Row(reply, Ink, 11, Color.white);
                    Row("会从本档和回退副本中删除这轮对话。记事本、共同经历、其他短信和服务商已收到的内容不受影响。", Rose);
                });
            }
        }

        void DeleteTurn()
        {
            if (!current()) { close = null; Close(); return; }
            if (phone?.Outbox.Count > 0) { status.text = "请先处理待发送的消息。"; return; }
            try
            {
                string id = deleteCandidate.id;
                if (key != null) journal.ForgetTurn(slot, girl, key, id);
                pending.ForgetTurn(id);
                history.Remove(id);
                sentPlan = planner = null;
                offered = null;
                preview = null;
                phone?.Revoke();
            }
            catch (Exception) { status.text = "删除失败，请检查本机存储。"; return; }
            HistoryPage(historyPage);
        }
    }
}
