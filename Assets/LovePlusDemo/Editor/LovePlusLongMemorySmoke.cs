using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Memory = LovePlus.Scenario.LovePlusLongMemory;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Trace = LovePlus.Scenario.LovePlusContextTrace;

namespace LovePlus.Demo.Editor
{
    internal static class LovePlusLongMemorySmoke
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Check(bool value, string what)
        {
            if (!value) throw new InvalidOperationException("memory regression: " + what);
        }

        static void CheckModelTests()
        {
            const string key = "model-probe-fixture-secret";
            const string raw = "model-probe-fixture-raw-response";
            JObject Chat(JObject content) => new JObject
            {
                ["choices"] = new JArray(new JObject
                {
                    ["message"] = new JObject { ["content"] = content.ToString(Formatting.None) }
                })
            };
            JObject Embedding(int x, int y) => new JObject
            {
                ["data"] = new JArray(new JObject { ["embedding"] = new JArray(x, y) })
            };
            JObject Rerank(int first, int second) => new JObject
            {
                ["results"] = new JArray(new JObject { ["index"] = first }, new JObject { ["index"] = second })
            };
            var valid = new[]
            {
                Chat(new JObject { ["facts"] = "一起做饭", ["feeling"] = "开心", ["plans"] = "下次还想做", ["emotion"] = 66 }),
                Chat(new JObject { ["tags"] = new JArray("料理", "晚餐") }),
                Embedding(3, 4),
                Rerank(1, 0),
                Chat(new JObject { ["changes"] = new JArray(new JObject {
                    ["op"]="add", ["kind"]="wish", ["need"]="curiosity", ["phase"]="open",
                    ["meaning"]="想听听小晴借的是哪两本书。", ["motive"]="也想找本书读", ["refs"]=new JArray("e1") }) })
            };
            var invalid = new[]
            {
                Chat(new JObject { ["feeling"] = raw, ["plans"] = "下次还想做", ["emotion"] = 66 }),
                Chat(new JObject { ["tags"] = new JArray() }),
                Embedding(0, 0),
                Rerank(2, 0),
                Chat(new JObject { ["thought"] = " " })
            };
            var paths = new[] { "/chat/completions", "/chat/completions", "/embeddings", "/rerank", "/chat/completions" };
            int requests = 0;
            string requestedPath = null;
            JObject requestedBody = null;
            JObject response = null;
            var endpoint = new LovePlusMemoryEndpoint
            {
                Url = "https://fixture.invalid/v1",
                Key = key,
                TestTransport = (path, body, token) =>
                {
                    requests++;
                    requestedPath = path;
                    requestedBody = body;
                    return Task.FromResult(response);
                }
            };
            LovePlusCompanionChat.Result Probe(int purpose, CancellationToken token = default) =>
                Memory.TestModelAsync(purpose, endpoint, token).GetAwaiter().GetResult();
            for (int purpose = 0; purpose < paths.Length; purpose++)
            {
                endpoint.Model = "probe-model-" + purpose;
                response = valid[purpose];
                int before = requests;
                var success = Probe(purpose);
                Check(!string.IsNullOrEmpty(success.Text) && string.IsNullOrEmpty(success.Error), "model probe success " + purpose);
                Check(requests == before + 1 && requestedPath == paths[purpose] &&
                    (string)requestedBody?["model"] == endpoint.Model, "model probe request " + purpose);
                if (purpose == 3)
                    Check(requestedBody["documents"] is JArray documents && documents.Count == 2, "model probe rerank documents");
                if (purpose == 4)
                    Check(requestedBody["messages"] is JArray messages && messages.Count == 2 &&
                        JObject.Parse((string)messages[1]["content"]) is JObject input &&
                        !input["previous"].Any() && input["evidence"].Count() == 1 &&
                        (string)input["evidence"][0]["text"] == "周六下午，小晴在图书馆借了两本书，打算周日去公园读书。",
                        "reflection model probe sends only the fixed sample");

                response = invalid[purpose];
                response["fixture"] = raw;
                var failure = Probe(purpose);
                Check(requests == before + 2 && !string.IsNullOrEmpty(failure.Error) &&
                    !failure.Error.Contains(key) && !failure.Error.Contains(raw), "model probe rejects invalid response " + purpose);
            }

            response = Rerank(0, 1);
            Check(!string.IsNullOrEmpty(Probe(3).Error), "warn when an irrelevant sample ranks first");
            response = Rerank(1, 1);
            Check(!string.IsNullOrEmpty(Probe(3).Error), "reject duplicate ranks");
            int completedRequests = requests;
            response = valid[0];
            try
            {
                Check(!string.IsNullOrEmpty(Probe(0, new CancellationToken(true)).Error), "model probe cancellation");
            }
            catch (OperationCanceledException) { }
            Check(requests == completedRequests, "cancelled model probe stays offline");

            endpoint.Key = null;
            Check(!string.IsNullOrEmpty(Probe(0).Error) && requests == completedRequests, "incomplete model probe stays offline");
        }

        internal static void Run(string root)
        {
            CheckModelTests();
            Debug.Log("LONG_MEMORY_MODEL_TESTS_OK");
            var journal = new Journal(root);
            const string slot="save06";
            var key=Journal.Fingerprint("memory-only");
            var room=journal.EnsureRoomId(slot,2,key);
            var time=new DateTime(2026,12,25,18,0,0);
            int generate=0, anchors=0, vector=0, rank=0;
            bool malformed=false, offline=false, noVector=false;
            LovePlusMemoryEndpoint Endpoint(int i) => new LovePlusMemoryEndpoint {
                Url="https://fixture.invalid/v1", Key="test-only-key", Model="model-"+i,
                TestTransport=(path,payload,token)=>{
                    Check((string)payload["model"]=="model-"+i,"wrong model");
                    JObject result;
                    if (i==2)
                    {
                        vector++;
                        if (noVector) throw new FormatException();
                        Check(path=="/embeddings","embedding endpoint");
                        result=new JObject { ["data"]=new JArray(new JObject { ["embedding"]=new JArray(3,4) }) };
                    }
                    else if (i==3)
                    {
                        rank++;
                        if (offline) throw new FormatException();
                        Check(path=="/rerank","rerank endpoint");
                        var order=Enumerable.Range(0,((JArray)payload["documents"]).Count).Reverse();
                        result=new JObject { ["results"]=new JArray(order.Select(id=>new JObject { ["index"]=id })) };
                    }
                    else
                    {
                        Check(path=="/chat/completions","chat endpoint");
                        string text;
                        if (i==1) { anchors++; text="{\"tags\":[\"打卤面\",\"料理\"]}"; }
                        else
                        {
                            generate++;
                            text=malformed ? "{}" : new JObject { ["facts"]="学做打卤面"+generate,
                                ["feeling"]="期待",["plans"]="下次想尝尝",["emotion"]=66 }.ToString();
                        }
                        result=new JObject { ["choices"]=new JArray(new JObject { ["message"]=new JObject { ["content"]=text } }) };
                    }
                    return Task.FromResult(result);
                }
            };
            var services=Enumerable.Range(0,4).Select(Endpoint).ToArray();
            var path=Memory.Location(journal,slot,2,room);
            Memory Open()=>new Memory(path,services);
            var index=Open();
            Check(!index.Allowed,"default consent");
            var c=index.Config;
            c.Enabled=true; c.Permission=Memory.Grant(services); c.Interval=2; c.Group=2;
            index.SaveSettings();
            for (int i=0;i<16;i++)
                journal.AddTurn(slot,2,key,new Journal.Turn { id="source"+i, sent="做打卤面的第"+i+"步",
                    sentAt=new[]{time.AddMinutes(i-20).ToString("yyyy-MM-dd HH:mm:ss.fff")}, received="原话"+i+"。" });
            var h=journal.Read(slot,2,key);
            var raw=JsonConvert.SerializeObject(h);
            Memory.View View()=>index.Inspect(h.turns,h.events);
            bool Step(bool live=true)=>index.Step(View(),2,time,()=>live,CancellationToken.None).GetAwaiter().GetResult();
            JArray Body(int keep, Trace tr,bool recall=true,string query="还记得打卤面吗")
            {
                typeof(Journal.History).GetField("memory",Private).SetValue(h,index);
                return LovePlusCompanionChat.Compose(2,"",query,h,true,true,true,turns:keep,budgetK:128,
                    recall:recall,gameTime:time,trace:tr);
            }
            void Prepare(Trace tr) => ((Task)typeof(Trace).GetMethod("Prepare",Private)
                .Invoke(tr,new object[]{CancellationToken.None})).GetAwaiter().GetResult();

            malformed=true;
            try { Step(); throw new Exception("empty summary accepted"); } catch(FormatException) { }
            Check(!Step(false) && !File.Exists(path) && LovePlusCompanionContext.Turns(Body(4,new Trace()))==16,"source fallback");
            malformed=false;
            int checks=0;
            Check(!index.Step(View(),2,time,()=>++checks==1,CancellationToken.None).GetAwaiter().GetResult() &&
                !File.Exists(path),"switched slot while generating");
            try
            {
                index.Step(View(),2,time,()=>true,new CancellationToken(true)).GetAwaiter().GetResult();
                throw new Exception("cancelled work accepted");
            }
            catch (OperationCanceledException) { }
            generate=0;
            Check(Step(),"save one"); index=Open();
            Check(View().Cards.Count==1 && LovePlusCompanionContext.Turns(Body(4,new Trace()))==14,"resume with uncovered turns");
            int operations=0;
            while (Step()) { Check(++operations < 50,"stalled queue"); index=Open(); }
            Check(generate==12 && anchors==12 && vector==12 && View().Cards.Count==12,"two levels and separate endpoints");
            var tr=new Trace();
            var body=Body(5,tr);
            Prepare(tr);
            Check(LovePlusCompanionContext.Turns(body)==6 && (string)body.Last["content"]=="还记得打卤面吗" &&
                body.ToString().Contains("原话15。") && tr.summaries.Count>0 &&
                tr.replayed.Count>0 && rank==1 && vector==13 && tr.lookup.Contains("已重排"),"rerank and boundary");
            tr=new Trace(); body=Body(4,tr,true,"烹饪方面还记得什么");
            Prepare(tr);
            Check(tr.lookup.Contains("向量与本地") && tr.summaries.Count > 4,"semantic recall without literal overlap");
            var payload=LovePlusCompanionChat.Payload("https://fixture.invalid/v1","model",body,null,null);
            var system=(string)payload["messages"][0]["content"];
            Check((string)payload["messages"][0]["role"]=="system" && system.Contains("学做打卤面") &&
                system.Contains("下次想尝尝") && !system.Contains("test-only-key") && tr.injected.Length>0 &&
                tr.memoryCandidates>0 && tr.memoryRoute.Contains("已重排") &&
                tr.injected.Length==system.Split(new[]{"学做打卤面"},StringSplitOptions.None).Length-1,
                "actual payload and final recall receipt");
            var protectedTrace=new Trace();
            Check(!Body(200,protectedTrace).ToString().Contains("下次想尝尝") &&
                protectedTrace.injected.Length==0 && protectedTrace.memoryReason.Contains("重叠"),"no duplicate summaries");
            noVector=true;
            tr=new Trace(); body=Body(4,tr); Prepare(tr);
            Check(tr.lookup.Contains("向量不可用") && tr.summaries.Count>0,"no vector fallback");
            noVector=false;
            offline=true;
            tr=new Trace(); body=Body(4,tr); Prepare(tr);
            Check(tr.lookup.Contains("沿用") && body.ToString().Contains("原话15。"),"rerank failure");
            Check(!Body(0,new Trace()).ToString().Contains("原话") &&
                LovePlusCompanionContext.Turns(Body(int.MaxValue,new Trace()))==16,"zero and unlimited");
            Check(!File.ReadAllText(path).Contains("test-only-key") && !File.ReadAllText(path).Contains("原话") &&
                raw==JsonConvert.SerializeObject(journal.Read(slot,2,key)),"durable source and secrets");
            var repairPath=path+".interrupted";
            Memory RepairOpen() => new Memory(repairPath,services);
            var repair=RepairOpen();
            Memory.View CurrentView() => repair.Inspect(h.turns,h.events);
            bool Fill(Memory.Repair mode) => repair.Step(CurrentView(),2,time,()=>true,CancellationToken.None,
                mode:mode).GetAwaiter().GetResult();
            Check(!Fill(Memory.Repair.All),"no repair without grant");
            repair.Config.Enabled=true; repair.Config.Interval=5; repair.Config.Permission=Memory.Grant(services);
            repair.SaveSettings();
            int before=generate;
            Check(!Fill(Memory.Repair.Vectors) && !Fill(Memory.Repair.Anchors) && generate==before,"isolated phases");
            for (int i=0;i<3;i++) Check(Fill(Memory.Repair.Automatic),"full batch");
            Check(repair.Waiting(CurrentView(),time)==0 && repair.Waiting(CurrentView(),time,true)==1 &&
                Fill(Memory.Repair.Summaries) && !Fill(Memory.Repair.Summaries) && generate==before+4 &&
                !repair.Config.Flush && CurrentView().Pending().Count()==0,"one-time partial batch");
            Check(Fill(Memory.Repair.Vectors) && Fill(Memory.Repair.Anchors) &&
                !CurrentView().Cards.Any(repair.HasVector),"new tags invalidate outdated input");
            Check(Fill(Memory.Repair.Vectors),"one saved vector");
            noVector=true;
            try { Fill(Memory.Repair.Vectors); throw new Exception("network failure ignored"); } catch (FormatException) { }
            noVector=false; repair=RepairOpen();
            int indexed=vector;
            Check(CurrentView().Cards.Count(repair.HasVector)==1 && CurrentView().Cards.Count(repair.HasAnchors)==1,
                "network failure retains progress on reload");
            for(int i=0;i<6;i++) Check(Fill(Memory.Repair.All),"finish missing records");
            Check(!Fill(Memory.Repair.All) && vector==indexed+3 && generate==before+4 &&
                CurrentView().Cards.All(repair.HasVector) && CurrentView().Cards.All(repair.HasAnchors),"no double billing");
            repair.StartVectorRebuild();
            Check(Fill(Memory.Repair.Vectors),"save first new vector");
            repair=RepairOpen();
            Check(CurrentView().Cards.Count(repair.HasVector)==1,"persisted rebuild cursor");
            int checksAfter=0;
            Check(!repair.Step(CurrentView(),2,time,()=>++checksAfter==1,CancellationToken.None,mode:Memory.Repair.Vectors)
                .GetAwaiter().GetResult() && CurrentView().Cards.Count(repair.HasVector)==1,"discard late response");
            for(int i=0;i<3;i++) Check(Fill(Memory.Repair.Vectors),"finish rebuild");
            Check(!Fill(Memory.Repair.All) && raw==JsonConvert.SerializeObject(journal.Read(slot,2,key)),
                "source unchanged after repair");
            Debug.Log("LONG_MEMORY_REPAIR_OK manual partial interruption reload rebuild payload");
            // The durable queue is reconstructed from the real history after every step.
            var autoPath=path+".auto";
            Memory Auto() => new Memory(autoPath,services);
            var auto=Auto();
            auto.Config.Enabled=true;
            auto.Config.Permission=Memory.Grant(services);
            auto.Config.Interval=7;
            auto.Config.ManualOnly=true;
            auto.SaveSettings();
            bool Next(DateTime at)
            {
                var next=Auto();
                return next.AutomaticStep(next.Inspect(h.turns,h.events),2,at,()=>true,CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            Check(!Next(time) && !File.Exists(autoPath),"automatic off");
            Check(auto.Step(auto.Inspect(h.turns,h.events),2,time,()=>true,CancellationToken.None,
                mode:Memory.Repair.Summaries).GetAwaiter().GetResult(),"manual repair remains enabled");
            auto.Config.ManualOnly=false;
            auto.Config.SkipAnchors=true;
            auto.Config.SkipVectors=true;
            auto.SaveSettings();
            Check(Next(time) && !Next(time) && Next(time.AddDays(1)) && !Next(time.AddDays(1)),
                "respect service switches and finish yesterday's partial batch");
            auto.Config.SkipAnchors=false; auto.Config.SkipVectors=false; auto.SaveSettings();
            Check(Next(time),"one independent anchor");
            noVector=true;
            try { Next(time); throw new Exception("automatic offline not detected"); } catch (FormatException) { }
            noVector=false;
            var requests=vector;
            Check(Auto().RetrySeconds(2,DateTime.UtcNow)>0 && Auto().RetrySeconds(2,DateTime.UtcNow.AddMinutes(1))==0 &&
                Next(time) && Next(time) && !Next(time) && vector==requests,"durable vector backoff lets anchors finish");
            auto=Auto();
            Check(auto.Step(auto.Inspect(h.turns,h.events),2,time,()=>true,CancellationToken.None,
                mode:Memory.Repair.Vectors).GetAwaiter().GetResult() && Auto().RetrySeconds(2,DateTime.UtcNow)==0,
                "manual retry clears cooldown");
            Check(Next(time) && Next(time) && !Next(time) && vector==requests+3 &&
                Auto().LastCompleted.HasValue,"complete only missing vectors");
            auto=Auto(); auto.Config.Paused=true; auto.SaveSettings();
            Check(!Auto().Automatic && !Next(time),"paused auto");
            auto.Config.Paused=false; auto.Config.Permission="revoked"; auto.SaveSettings();
            Check(!Auto().Automatic && !Next(time) && raw==JsonConvert.SerializeObject(journal.Read(slot,2,key)),
                "invalid grant and original records");
            Debug.Log("LONG_MEMORY_AUTOMATIC_OK switches manual overnight per-service retry reload original");
            var first=View().Cards.First(x=>x.Level==1);
            index.Edit(first,"下雪时编辑后的事实","主观感受","尚未兑现",true);
            index=Open();
            Check(View().Cards.Count==11 && View().Cards.First().Vector==null,"invalidate parent and vector");
            time=time.AddDays(1);
            Check(!index.Reflect(View(),time,"雪",0),"no automatic thought without permission");
            index.Config.Reflect=true; index.SaveSettings();
            Check(index.Reflect(View(),time,"雪",0) && !index.Reflect(View(),time,"雪",0) &&
                !LovePlusCompanionMind.CanReflect(30,time) && !LovePlusCompanionMind.CanReflect(1,time.Date),"private thought pacing");
            index=Open();
            Check(index.Thought(View(),time,0)?.Id == first.Id &&
                index.Thought(View(),time,time.Ticks)==null && index.Thought(View(),time.AddDays(1),0)==null &&
                Body(4,new Trace()).ToString().Contains("今天也下雪") &&
                !Body(4,new Trace(),false).ToString().Contains("今天也下雪"),"private thought persisted and scoped");
            journal.ForgetTurn(slot,2,key,"source0");
            h=journal.Read(slot,2,key); index=Open();
            Check(!File.ReadAllText(path).Contains("编辑后的事实") && View().Cards.Count==10 &&
                Body(3,new Trace()).ToString().Contains("原话1。"),"deleted source cannot return");
            Check(index.Thought(View(),time,0)==null,"removed source invalidates thought");
            var saved=File.ReadAllText(path);
            File.WriteAllText(path,"{");
            index=Open();
            Check(index.Damaged && !Step() && LovePlusCompanionContext.Turns(Body(3,new Trace()))==15 &&
                File.ReadAllText(path)=="{","unreadable index fallback");
            File.WriteAllText(path,saved);
            index=Open();
            index.Config.Paused=true; index.SaveSettings();
            tr=new Trace(); body=Body(4,tr); Prepare(tr);
            Check(!Step() && tr.lookup.StartsWith("本地"),"pause generation and retrieval service");
            journal.BackupSlot(slot,2,key);
            journal.RestoreSlot(slot,2,key);
            var restored = journal.Read(slot,2,key);
            var copy = new Memory(Memory.Location(journal,slot,2,restored.roomId),services);
            Check(restored.roomId != room && restored.turns.Count == 15 && !copy.Allowed &&
                copy.Inspect(restored.turns,restored.events).Cards.Count == 10,"local restore without old consent");
            // A single summary spans all formal entry points. Revoking access to the
            // call archive immediately excludes this mixed summary on the SMS side.
            var mixed=new Journal(Path.Combine(root,"mixed"));
            var linked=mixed.EnsureRoomId(slot,2,key);
            var calls=new LovePlus.AI.LovePlusAiMemoryStore(mixed.RoomFile(slot,2,linked));
            var shared=new Memory(Memory.Location(mixed,slot,2,linked),services);
            shared.Config.Enabled=true; shared.Config.Permission=Memory.Grant(services);
            shared.Config.Interval=5; shared.SaveSettings();
            void Sms(string id,int minute) => mixed.AddTurn(slot,2,key,new Journal.Turn {
                id=id, sent="短信"+id, received="答"+id,
                sentAt=new[]{time.AddMinutes(minute).ToString("yyyy-MM-dd HH:mm:ss.fff")} });
            Sms("one",0);
            int j=0;
            foreach (var channel in new[]{"视频","语音","约会","爱相随"})
                calls.RecordTurn(2,"那次下雪","还记得呢",null,"happy",channel:channel,at:time.AddMinutes(++j));
            Sms("six",5);
            var all=mixed.Read(slot,2,key);
            typeof(Journal.History).GetField("memory",Private).SetValue(all,shared);
            var active=calls.ForGirl(2);
            var eligible=(System.Collections.Generic.List<Journal.Turn>)typeof(LovePlusCompanionContext)
                .GetMethod("Eligible",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,new object[]{all.turns,true,true,true,true,active});
            Check(eligible.Count==6 && shared.Step(shared.Inspect(eligible,all.events),2,time.AddHours(1),
                ()=>true,CancellationToken.None).GetAwaiter().GetResult(),"shared batch");
            JArray Mixed(Trace receipt,bool allow) => LovePlusCompanionChat.Compose(2,"","然后呢",all,true,true,true,
                turns:1,budgetK:128,recall:false,gameTime:time.AddHours(1),trace:receipt,room:allow ? active : null);
            var complete=new Trace();
            Check(LovePlusCompanionContext.Turns(Mixed(complete,true))==1 && complete.summaries.Count==5 &&
                LovePlusCompanionContext.Turns(Mixed(new Trace(),false))==2 &&
                !Mixed(new Trace(),false).ToString().Contains("下次想尝尝"),"mixed summary consent");
            Check(calls.DeleteFloor(2,active.floors[0].id) && !File.ReadAllText(shared.Path).Contains("下次想尝尝"),
                "call deletion invalidates mixed summary");
            services[0].Url="https://other.invalid/v1";
            Check(!Open().Allowed,"new destination needs permission");
            Debug.Log("LONG_MEMORY_OK L0=16 L1=8 L2=4 consent fallback restart rerank deletion reflection backup mixed");
        }
    }
}
