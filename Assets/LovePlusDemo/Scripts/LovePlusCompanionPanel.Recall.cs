using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using Memory = LovePlus.Scenario.LovePlusLongMemory;
using Repair = LovePlus.Scenario.LovePlusLongMemory.Repair;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Room = LovePlus.AI.LovePlusAiHeroineMemory;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        bool recallFromMemory;
        CancellationTokenSource recallWork;

        void OpenRecall(bool fromMemory)
        {
            recallFromMemory = fromMemory;
            RecallPage();
        }

        Page automaticReturn;
        int autoVersion;
        float nextAutoUpdate, retryRefresh;
        Memory autoIndex;
        string autoHint;

        string AutoLabel(Memory index)
        {
            if (index?.Config.Enabled != true) return "未授权";
            if (!index.Allowed) return "需重新授权";
            if (index.Config.ManualOnly) return "已关";
            if (!index.Automatic) return "已暂停";
            return index.Path == LovePlusMemoryAccess.RunningPath ? "整理中" : "已开";
        }

        void OpenAutomatic()
        {
            automaticReturn = page;
            AutomaticPage();
        }

        void AutomaticPage()
        {
            Begin(Page.AutomaticMemory,"后台自动整理",null);
            autoIndex = null;
            try
            {
                var m = OpenIndex(false);
                if (m == null || m.Damaged)
                {
                    Row(m == null ? "请先在「长期记忆」授权本档。" : "索引无法读取，已保留原文。",Muted);
                    return;
                }
                var c=m.Config;
                var profile=options.ProfileFor(slot+"/"+girl);
                var (saved,room) = RecallSources();
                var view=LovePlusMemoryAccess.Inspect(m,saved,room,profile.world,profile.personal);
                var block = RecallBlock(m);
                void Option(string title,bool value,Action<Memory.Settings> change)
                {
                    Switch(title,value,()=>{
                        try
                        {
                            var latest=OpenIndex(false);
                            if (latest==null || latest.Path!=m.Path || latest.Damaged) throw new InvalidOperationException();
                            change(latest.Config);
                            latest.SaveSettings();
                            LovePlusMemoryAccess.Changed(m.Path);
                            AutomaticPage();
                        }
                        catch(Exception) { autoIndex=null; status.text="设置未保存，请检查本机存储。"; }
                    });
                }
                // This preference never grants permission. It can be turned off even while consent is suspended.
                Option("后台自动整理",!c.ManualOnly,x=>x.ManualOnly=!x.ManualOnly);
                if (block!=null) Row(block,Muted,10,Tint);
                else if (c.ManualOnly) Row("已关闭自动任务。仍可手动补齐，聊天时继续召回已有记忆。",Muted);
                else Row("实时模式下逐项整理，发消息时优先回复。可随时关闭，已保存的进度会保留。",Muted);
                RecallCounts(m,view,options.MemoryEndpoint(1)?.Ready==true,options.MemoryEndpoint(2)?.Ready==true);
                if (m.LastCompleted is DateTime at) Row("上次完成  " + at.ToString("MM-dd HH:mm:ss"),Accent);
                var utc=DateTime.UtcNow;
                retryRefresh=float.PositiveInfinity;
                for (int i=0;i<3;i++)
                {
                    int wait=m.RetrySeconds(i,utc);
                    if (block==null && wait>0 && m.EnabledForAuto(i))
                    {
                        retryRefresh=Mathf.Min(retryRefresh,Time.realtimeSinceStartup+wait);
                        Row(MemoryModelTitles[i]+"暂未完成，"+DateTime.Now.AddSeconds(wait).ToString("HH:mm:ss")+" 后重试。",Rose);
                    }
                }
                int rows=view.Pending().Count();
                bool waiting = block==null && m.EnabledForAuto(0) && rows>0 && m.Waiting(view,Now)==0;
                if (waiting) Row($"还有 {rows} 条未成组。凑满 {c.Interval} 条或次日再整理。",Muted);
                else if (rows>0 && (block!=null || !m.EnabledForAuto(0)))
                    Row($"还有 {rows} 条原文保存在本机。",Muted);
                autoHint=block!=null ? "当前暂停，检查授权和连接。" : c.ManualOnly ? "自动整理已关闭" :
                    !m.NeedsWork(view,Now) ? (waiting ? "正在等待下一组" : "暂无可自动处理的任务") :
                    phone==null ? "进入实时模式后继续检查" : "等待下一次检查";
                if (phone==null)
                {
                    GroupTitle("自动补齐范围");
                    Option("剧情总结",!c.SkipSummaries,x=>x.SkipSummaries=!x.SkipSummaries);
                    Option("记忆锚点",!c.SkipAnchors,x=>x.SkipAnchors=!x.SkipAnchors);
                    Option("向量",!c.SkipVectors,x=>x.SkipVectors=!x.SkipVectors);
                    Row("仅调用已配置并获授权的模型。重排在聊天检索时运行。",Muted);
                    GroupTitle("网络与切换应用");
                    Option("仅 Wi-Fi 自动整理",c.WifiOnly,x=>x.WifiOnly=!x.WifiOnly);
                    Option("切出后完成当前请求",c.FinishOnPause,x=>x.FinishOnPause=!x.FinishOnPause);
                    Row("切出游戏后不发起新请求。开启后会尽量收完已发送的请求，回到游戏再接着做。系统结束应用时未保存的项需重试，可能再次计费。",Muted);
                    Row("网络恢复后自动检查。失败的服务单独重试，最长间隔半小时。聊天和手动补齐不受这里的 Wi-Fi 设置限制。",Muted);
                }
                else Row("可在主页「游戏设置 → AI 陪伴 → 记忆与经历 → 长期记忆」调整网络和整理范围。",Muted);
                autoIndex=m;
                autoVersion=LovePlusMemoryAccess.Version;
                nextAutoUpdate=0;
                UpdateAutomatic();
            }
            catch (Exception) { Row("无法读取整理进度，原始记录仍保留。",Rose); }
        }

        void UpdateAutomatic()
        {
            if (autoIndex==null || Time.realtimeSinceStartup < nextAutoUpdate) return;
            nextAutoUpdate=Time.realtimeSinceStartup+1;
            if (autoVersion!=LovePlusMemoryAccess.Version || Time.realtimeSinceStartup>=retryRefresh)
            {
                var pos=body.anchoredPosition;
                AutomaticPage();
                pos.y=Mathf.Clamp(pos.y,0,Mathf.Max(0,y-scroll.viewport.rect.height));
                body.anchoredPosition=pos;
                return;
            }
            if (autoIndex.Path==LovePlusMemoryAccess.RunningPath)
                status.text="正在处理"+LovePlusMemoryAccess.Activity+" · "+(int)(Time.realtimeSinceStartup-LovePlusMemoryAccess.Started)+" 秒";
            else if (autoIndex.Automatic && !LovePlusMemoryAccess.Connected(autoIndex.Config))
                status.text=autoIndex.Config.WifiOnly ? "等待 Wi-Fi 连接" : "等待网络恢复";
            else status.text=autoHint;
        }

        void StopRecall()
        {
            var work = recallWork;
            recallWork = null;
            work?.Cancel();
        }

        // Keep pending, unsaved experiences out of manual jobs, just as in the idle worker.
        (Journal.History saved, Room room) RecallSources()
        {
            var saved = journal.Read(slot,girl,key);
            if (saved.roomId != history.roomId) throw new InvalidOperationException();
            var store = RoomGrantedForMemory(saved.roomId) ?
                new LovePlus.AI.LovePlusAiMemoryStore(journal.RoomFile(slot,girl,saved.roomId)) : null;
            if (store?.SaveFailed == true) throw new InvalidOperationException();
            return (saved,store?.ForGirl(girl));
        }

        string RecallBlock(Memory memory)
        {
            var p = options.ProfileFor(settingsSender ?? slot+"/"+girl);
            if (SettingsChanged) return "请先在「AI 陪伴」保存设置。";
            if (!p.enabled || !p.record || !p.share || !p.personal || p.turns <= 0)
                return "请先开启陪伴、经历记录和分享权限，保留至少一轮原文。";
            if (memory?.Damaged == true) return "索引读取失败，已保留文件和原始记录。";
            if (memory?.Config.Enabled != true) return "请到「长期记忆」配置总结模型并授权。";
            if (!memory.Allowed) return "模型已更改，请到「长期记忆」重新授权。";
            if (memory.Config.Paused) return "已暂停，请到「长期记忆」继续整理与检索。";
            if (!memory.CanSummarize) return "请先连接剧情总结模型。";
            return null;
        }

        void RecallMeter(string title, int done, int total, string hint = null)
        {
            var card = Round(body,title,0,y,Inner,33,Color.white,7);
            Label(Box(card,"Title",9,1,90,22,Color.clear),title,11,Ink,TextAnchor.MiddleLeft);
            Label(Box(card,"Count",95,1,116,22,Color.clear),hint ?? (done + " / " + total),
                10,hint != null || total == 0 ? Muted : Accent,TextAnchor.MiddleRight);
            const float width = Inner - 18;
            Round(card,"Track",9,23,width,4,Paper,2);
            if (done > 0 && total > 0)
                Round(card,"Done",9,23,Mathf.Max(4,width * done / total),4,Accent,2);
            y += 36;
            body.sizeDelta = new Vector2(Inner,y);
        }

        void RecallCounts(Memory index, Memory.View view, bool anchors, bool vectors)
        {
            int all = view.Ordered.Count, n = view.Cards.Count;
            RecallMeter("原文已整理",all-view.Pending().Count(),all);
            RecallMeter("记忆锚点",view.Cards.Count(index.HasAnchors),n,anchors ? null : "未配置");
            RecallMeter("可用向量",view.Cards.Count(index.HasVector),n,vectors ? null : "未配置");
        }

        void RecallReceipt(string channel, LovePlusContextTrace t, int number)
        {
            if (t?.current == null) return;
            string head = channel + (number > 0 ? " · 第 " + number + " 轮" : "");
            if (t.offline)
            {
                Row(head + "\n离线演示，未发送。",Muted);
                return;
            }
            if (t.injected == null)
            {
                Row(head + "\n这次没有详细的注入记录。",Muted);
                return;
            }
            string detail = t.injected.Length > 0
                ? "近期带入 " + t.memoryRecent + " 份 · 另召回 " + (t.injected.Length-t.memoryRecent) + " 份\n" +
                    "已发送 " + t.injected.Length + " 份摘要，附 " + t.memoryQuotes + " 轮原话\n" + string.Join("、",t.injected)
                : "未注入摘要 · " + t.memoryReason;
            Row(head + "\n" + t.memoryRoute + " · 检索候选 " + t.memoryCandidates + " 份\n" + detail,Ink,10,Color.white);
        }

        void RecallPage(string notice = null, bool failed = false, bool confirm = false)
        {
            Begin(Page.MemoryRecall,"向量召回",null,"每份单独保存。退出或断网后可继续补齐。");
            try
            {
                var index = OpenIndex(false);
                var block = RecallBlock(index);
                if (notice != null) Row(notice,failed ? Rose : Accent,10,Tint);
                if (block != null) Row(block,Muted,10,Color.white);
                if (index == null || index.Damaged)
                {
                    if (index == null)
                    {
                        GroupTitle("整理进度");
                        RecallMeter("原文已整理",0,0,"等待授权");
                        RecallMeter("记忆锚点",0,0,"等待摘要");
                        RecallMeter("可用向量",0,0,"等待摘要");
                        Row("整理后可以在这里补齐缺漏，检查哪些记忆随对话发给了模型。",Muted);
                    }
                    MenuItem("长期记忆","设置",LongMemorySettings);
                    return;
                }
                var p = options.ProfileFor(settingsSender);
                var (saved,room) = RecallSources();
                var view = LovePlusMemoryAccess.Inspect(index,saved,room,p.world,p.personal);
                int n = view.Cards.Count, first = view.Cards.Count(c=>c.Level == 1);
                bool anchors = options.MemoryEndpoint(1)?.Ready == true, vectors = options.MemoryEndpoint(2)?.Ready == true;
                int missingTags = anchors ? n-view.Cards.Count(index.HasAnchors) : 0;
                int missingVectors = vectors ? n-view.Cards.Count(index.HasVector) : 0;
                int pending = index.Waiting(view,Now,true);
                if (confirm && block == null && vectors && n > 0)
                {
                    Row("重建当前 " + n + " 份摘要的向量？将重新调用向量模型，可能计费。原文、摘要和锚点保留。中断后可用「补齐向量」继续。",Ink);
                    Link("确认重建",()=>RunRecall(Repair.Vectors,true));
                    Link("取消",()=>RecallPage());
                    return;
                }
                GroupTitle("整理进度     情景 " + first + " 份  ·  阶段 " + (n-first) + " 份");
                RecallCounts(index,view,anchors,vectors);
                MenuItem("后台自动整理",AutoLabel(index),OpenAutomatic);
                if (block != null) MenuItem("长期记忆","模型与权限",LongMemorySettings);
                if (notice == null && index.Path == LovePlusMemoryAccess.LastPath && LovePlusMemoryAccess.LastError != null)
                    Row(LovePlusMemoryAccess.LastError,Rose);
                if (block == null)
                {
                    if (pending + missingTags + missingVectors > 0)
                    {
                        MenuItem("补齐全部缺漏","按需调用",()=>RunRecall(Repair.All),true);
                        if (pending > 0)
                        {
                            int rows = view.Pending().Count();
                            MenuItem("补齐摘要",rows > 0 ? "待整理 " + rows + " 条" : "阶段摘要",()=>RunRecall(Repair.Summaries));
                        }
                        if (missingTags > 0) MenuItem("补齐锚点","缺 " + missingTags + " 份",()=>RunRecall(Repair.Anchors));
                        if (missingVectors > 0) MenuItem("补齐向量","缺 " + missingVectors + " 份",()=>RunRecall(Repair.Vectors));
                        Row("只处理已授权的记录，末尾不足一组也会整理。调用模型可能计费。",Muted);
                    }
                    else Row(view.Ordered.Count == 0 ? "还没有可整理的记录。" : "已配置的项目均已补齐。",Accent,10,Tint);
                }
                GroupTitle("记忆注入  ·  最近的对话");
                if (saved.context?.current == null && room?.context?.current == null) Row("暂无请求记录。",Muted);
                RecallReceipt("短信",saved.context,saved.turns.LastOrDefault(t=>t.id == saved.context?.current)?.floor ?? 0);
                var floor = room?.floors.LastOrDefault(t=>t.id == room.context?.current);
                RecallReceipt(floor?.channel ?? "通话与见面",room?.context,floor?.number ?? 0);
                Row("近期原文和摘要不会重复发送。最多直接带入两份较近的情景摘要，其他回忆按需选取，一起写入系统消息。",Muted);
                GroupTitle("检索设置");
                if (!p.recall) Row("「共享上下文」里的「查找相关旧对话」已关闭，当前不会按话题检索。",Rose);
                Row("近期原文 · " + LovePlusCompanionContext.TurnLabel(p.turns) +
                    "\n候选上限 " + index.Config.Candidates + " 份 · 最多选用 " + index.Config.Picks + " 份",Ink);
                Row("向量" + (vectors ? "已配置" : "未配置") + " · 重排" +
                    (options.MemoryEndpoint(3)?.Ready == true ? "已配置" : "未配置") +
                    "\n联网检索上限 " + index.Config.RecallSeconds + " 秒。失败时保留本地结果。重排只在检索时运行。",Muted);
                if (block == null) MenuItem("长期记忆","模型与参数",LongMemorySettings);
                if (block == null && vectors && n > 0 && missingVectors < n)
                    MenuItem("重建全部向量","可能计费",()=>RecallPage(confirm:true),danger:true);
            }
            catch (Exception) { Row("无法读取本档记录，已停止整理。请检查存储。",Rose); }
        }

        async void RunRecall(Repair mode, bool rebuild = false)
        {
            if (recallWork != null || page != Page.MemoryRecall) return;
            using var work = recallWork = new CancellationTokenSource();
            int count = 0;
            Memory index = null;
            bool failed = false;
            string result;
            try
            {
                index = OpenIndex(false);
                if (RecallBlock(index) != null) throw new InvalidOperationException();
                var (saved,room) = RecallSources();
                var p = options.ProfileFor(settingsSender);
                bool Active() => this != null && recallWork == work && page == Page.MemoryRecall && !work.IsCancellationRequested;
                bool Current() => Active() && current?.Invoke() == true &&
                    journal.ReadForRoom(slot,girl,key).roomId == saved.roomId;
                if (!Current()) throw new OperationCanceledException();
                if (rebuild) index.StartVectorRebuild();
                var now = Now;
                bool anchors = options.MemoryEndpoint(1)?.Ready == true, vectors = options.MemoryEndpoint(2)?.Ready == true;
                var view = LovePlusMemoryAccess.Inspect(index,saved,room,p.world,p.personal);
                while (Current())
                {
                    Begin(Page.MemoryRecall,"正在补齐",null,"停止后，已完成的部分会保留。");
                    RecallCounts(index,view,anchors,vectors);
                    var step = index.Step(view,girl,now,Current,work.Token,mode:mode);
                    Row("正在处理" + MemoryModelTitles[index.ActiveService] + " · 本次已保存 " + count + " 项",Accent);
                    Link("停止补齐",()=>work.Cancel());
                    if (!await step) break;
                    count++;
                    if (index.ActiveService == 0) view = LovePlusMemoryAccess.Inspect(index,saved,room,p.world,p.personal);
                    await Task.Yield();
                }
                if (!Current()) throw new OperationCanceledException();
                LovePlusMemoryAccess.LastPath = index.Path;
                LovePlusMemoryAccess.LastError = null;
                result = "本次已补齐 " + count + " 项。";
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested)
            {
                result = "已停止，本次已保存 " + count + " 项。";
            }
            catch (Exception error)
            {
                failed = true;
                result = (index == null ? "读取记录" : MemoryModelTitles[index.ActiveService]) +
                    "未完成，已保存 " + count + " 项。\n" +
                    (error is LovePlusCompanionChat.MemoryServiceError service ? service.Message :
                        error is FormatException ? "模型返回的格式无效，请检查所选模型。" : "请检查连接和存储后继续补齐。");
            }
            if (recallWork != work) return;
            recallWork = null;
            if (this != null && page == Page.MemoryRecall && current?.Invoke() == true) RecallPage(result,failed);
        }
    }
}
