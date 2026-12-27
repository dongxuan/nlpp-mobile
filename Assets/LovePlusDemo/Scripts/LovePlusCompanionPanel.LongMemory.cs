using System;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using Memory = LovePlus.Scenario.LovePlusLongMemory;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        Memory OpenIndex(bool create)
        {
            if (journal == null || storageError || key == null || current?.Invoke() != true) return null;
            if (create && history.roomId == null) history.roomId = journal.EnsureRoomId(slot,girl,key);
            return history.roomId == null ? null : new Memory(Memory.Location(journal,slot,girl,history.roomId),
                LovePlusMemoryAccess.Endpoints(options));
        }

        Memory.View ReadIndex(Memory index)
        {
            var profile = options.ProfileFor(slot + "/" + girl);
            bool linked = RoomGrantedForMemory(history.roomId);
            var calls = linked ? new LovePlus.AI.LovePlusAiMemoryStore(journal.RoomFile(slot,girl,history.roomId)).ForGirl(girl) : null;
            return LovePlusMemoryAccess.Inspect(index,history,calls,profile.world,profile.personal);
        }

        bool RoomGrantedForMemory(string roomId) => options.RoomLinks.Contains(roomId) || options.AiLplus.Contains(roomId) ||
            options.VoiceCalls.Contains(roomId) || options.DateChats.Contains(roomId);

        void LongMemorySettings()
        {
            Begin(Page.LongMemory,"长期记忆",null,"此页单独保存，按当前存档和恋人生效。");
            Link("记忆模型连接", () => OpenMemoryModels(false));
            if (!CanEditSlot) { Row("先保存恋人存档。",Muted); return; }
            try
            {
                MenuItem("向量召回", "进度与补齐", () => OpenRecall(true));
                var index=OpenIndex(false);
                var c=index?.Config ?? new Memory.Settings();
                bool ready=options.MemoryEndpoint(0)?.Ready == true;
                var profile=options.ProfileFor(settingsSender);
                bool granted=profile.enabled && profile.record && profile.share && profile.personal && profile.turns>0;
                Row(!c.Enabled ? "长期记忆已关闭" : !index.Allowed ? "模型连接已更改，需重新授权" :
                    !granted ? "受分享设置限制，已暂停" : c.Paused ? "已暂停整理与联网检索" : "长期记忆已开启",Accent,12,Tint);
                if (!granted) Row("请先保存「本地经历记录」「发送角色状态与经历」「分享日程与记事本」，并将历史轮数设为非零。",Muted);
                if (!ready) Row("请先选择剧情总结模型。其余三个模型均可选。",Muted);
                MenuItem("后台自动整理",AutoLabel(index),OpenAutomatic);
                Row("授权后可在实时模式分批补齐已保存的聊天和经历。模型会收到相应原文、摘要或检索词，可能计费。标题通信除外。",Ink);
                var endpoints=LovePlusMemoryAccess.Endpoints(options);
                for (int i=0; i<endpoints.Length; ++i)
                    if (endpoints[i]?.Ready == true)
                        Row(MemoryModelTitles[i]+" · "+new Uri(endpoints[i].Url).Host+"\n"+endpoints[i].Model,Muted);
                if (index != null)
                {
                    if (index.Damaged) Row("记忆索引无法读取，整理已暂停。旧文件保留，聊天继续使用原文。",Rose);
                    var view=ReadIndex(index);
                    int batches=index.Waiting(view, Now);
                    Row("已整理 "+view.Cards.Count+" 份 · 待整理 "+view.Pending().Count()+" 条记录\n当前可生成 "+batches+
                        " 份摘要。每份另按配置提取锚点和向量，阶段总结会增加用量。",Ink);
                    if (index.Path==LovePlusMemoryAccess.LastPath && LovePlusMemoryAccess.LastError!=null)
                        Row(LovePlusMemoryAccess.LastError,Rose);
                }
                else Row("现有 "+history.turns.Count+" 轮短信，预计首批约 "+history.turns.Count/c.Interval+" 份摘要。",Muted);
                void Save(Action<Memory.Settings> update)
                {
                    try
                    {
                        var latest=OpenIndex(true);
                        if (latest==null) return;
                        update(latest.Config);
                        latest.SaveSettings();
                        LovePlusMemoryAccess.Changed(latest.Path);
                        LongMemorySettings();
                    }
                    catch (Exception) { status.text="设置未保存，请检查存储和参数。"; }
                }
                if (ready && granted && index?.Allowed!=true)
                    Link("同意发送并开启整理",()=>Save(s=>{
                        s.Enabled=true; s.Paused=false; s.Permission=Memory.Grant(endpoints);
                    }));
                if (c.Enabled)
                {
                    Link(c.Paused ? "继续整理与检索" : "暂停整理与联网检索",()=>Save(s=>s.Paused=!s.Paused));
                    if (index.EnabledForAuto(0)) Link("下次也整理不足一组的记录",()=>Save(s=>s.Flush=true));
                    Link("关闭长期记忆并保留资料",()=>Save(s=>{s.Enabled=false; s.Permission=null;}));
                }
                Link("总结与召回参数",()=>MemoryParameters(c));
                Switch("空闲时想起往事",c.Reflect,()=>Save(s=>s.Reflect=!s.Reflect));
                Row("需开启旧对话回忆、世界资料和她的自主活动。每日最多一次，可能因天气或纪念日想起往事。她可以只放在心里。",Muted);
                Switch("按天分组",c.SplitDays,()=>Save(s=>s.SplitDays=!s.SplitDays));
                Switch("召回时回看原文",c.RecallOriginal,()=>Save(s=>s.RecallOriginal=!s.RecallOriginal));
                Row("保留正文轮数在「共享上下文」调整。已整理的旧段落才会隐藏，原文一直留在本机。模型临时不可用时沿用本地检索。",Muted);
            }
            catch (Exception) { Row("无法读取索引，原始记录仍保留。",Rose); }
        }

        void MemoryParameters(Memory.Settings s)
        {
            Begin(Page.MemoryParams,"总结与召回",null);
            InputField Number(string name,int value)
            {
                var field=SettingField(name,"请输入整数",value.ToString());
                field.contentType=InputField.ContentType.IntegerNumber;
                return field;
            }
            var batch=Number("每份情景摘要的轮数（2–200）",s.Interval);
            var group=Number("每份阶段摘要的情景数（2–30）",s.Group);
            var length=Number("情景目标字数（100–2000）",s.Length);
            var stage=Number("阶段目标字数（200–4000）",s.StageLength);
            var count=Number("候选数量（1–100）",s.Candidates);
            var keep=Number("重排后最多采用（1–20）",s.Picks);
            var deadline=Number("向量与重排合计超时（秒，1–60）",s.RecallSeconds);
            Link("保存参数",()=>{
                try
                {
                    var m=OpenIndex(true);
                    var c=m.Config;
                    c.Interval=int.Parse(batch.text); c.Group=int.Parse(group.text);
                    c.Length=int.Parse(length.text); c.StageLength=int.Parse(stage.text);
                    c.Candidates=int.Parse(count.text); c.Picks=int.Parse(keep.text); c.RecallSeconds=int.Parse(deadline.text);
                    m.SaveSettings();
                    LongMemorySettings();
                }
                catch (Exception) { status.text="请检查数值范围，采用数不能大于候选数。"; }
            });
        }

        bool CanInspectMemory => DebugVisible && current?.Invoke()==true && !storageError && key!=null;
        int memoryPage;
        void MemoryDebug(int pageNumber)
        {
            if (!CanInspectMemory) return;
            Begin(Page.MemoryDebug,"记忆管理",null,"调试专用。修改仅影响摘要与派生索引。");
            try
            {
                var index=OpenIndex(false);
                if (index == null) { Row("尚未开启长期记忆。",Muted); return; }
                var view=ReadIndex(index);
                var calls=LovePlusAiRoomLink.CallArchive(options,journal,slot,girl,history)?.ForGirl(girl);
                var thought=index.Thought(view,Now,history.life.resetAt);
                if (thought!=null && history.life.autonomy && options.World && options.Recall)
                    Row("今天想到的事 · "+index.Cue+" · "+thought.Label+"\n"+thought.Text,Ink);
                if (history.context?.lookup!=null) Row("最近短信\n"+history.context.lookup,Muted);
                if (calls?.context?.lookup!=null) Row("最近通话与见面\n"+calls.context.lookup,Muted);
                memoryPage=Math.Min(pageNumber,Math.Max(0,(view.Cards.Count-1)/8));
                Row(view.Cards.Count+" 份有效摘要 · "+view.Pending().Count()+" 条待整理",Accent);
                PageLinks(memoryPage,view.Cards.Count,8,MemoryDebug);
                foreach (var card in view.Cards.OrderByDescending(c=>c.Number).Skip(memoryPage*8).Take(8))
                {
                    Link(card.Label+"  "+card.Day+(card.Locked?" · 锁定":""),()=>MemoryDetail(index,view,card));
                    Row(card.Facts,Ink);
                }
            }
            catch(Exception) { Row("索引暂不可用。",Rose); }
        }

        void MemoryDetail(Memory index, Memory.View view, Memory.Card card, int sourcePage = 0)
        {
            if (!CanInspectMemory) return;
            Begin(Page.MemoryDetail,card.Label,null,"编辑后，旧向量和关联阶段摘要会失效。");
            Row(card.Text,Ink);
            Row("锚点  "+string.Join("、",card.Tags)+"\n重要性 "+card.Importance+" · 情绪 "+card.Emotion+
                " · 向量 "+(card.Vector?.Length ?? 0)+" 维",Muted);
            void Change(Action apply)
            {
                if (!CanInspectMemory) return;
                try { apply(); MemoryDebug(memoryPage); }
                catch (Exception) { status.text="保存失败，请重新打开后检查。"; }
            }
            Link(card.Locked ? "解除锁定" : "锁定这份摘要",
                ()=>Change(()=>index.Edit(card,card.Facts,card.Feeling,card.Plans,!card.Locked)));
            if (!card.Locked)
            {
                InputField Edit(string label,string value,int limit)
                {
                    Row(label,Accent);
                    var field=Field(Box(body,label,0,y,Inner,72,Color.white),label,value,limit);
                    field.lineType=InputField.LineType.MultiLineNewline;
                    y+=77;
                    return field;
                }
                var facts=Edit("事件摘要",card.Facts,4000);
                var feeling=Edit("主观感受",card.Feeling,2000);
                var plans=Edit("未完成的打算",card.Plans,2000);
                Link("保存摘要修改",()=>Change(()=>index.Edit(card,facts.text,feeling.text,plans.text,false)));
                Link("标错并重新整理",()=>Change(()=>index.Forget(card)));
            }
            Row("关联原文",Accent);
            PageLinks(sourcePage,card.Sources.Length,8,n=>MemoryDetail(index,view,card,n));
            foreach (var row in view.Original(card).Skip(sourcePage*8).Take(8))
                Row(row.Date+"  "+row.Text,Ink,10,Tint);
        }
    }
}
