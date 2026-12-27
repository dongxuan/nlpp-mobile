using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Self = LovePlus.Scenario.LovePlusCompanionSelf;
using World = LovePlus.Scenario.LovePlusCompanionWorld;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusContinuousSelfSmoke
    {
        const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly Type ReflectionType = typeof(Self).Assembly.GetType("LovePlus.Scenario.LovePlusCompanionReflection", true);
        static readonly FieldInfo AllowedField = typeof(Journal.History).GetField("allowSelf", Inside);
        static readonly FieldInfo DueField = ReflectionType.GetField("Due", Inside);
        static readonly MethodInfo RunMethod = ReflectionType.GetMethod("RunAsync", Inside);
        static readonly MethodInfo ForgetCallMethod = typeof(Journal).GetMethod("ForgetCall", Inside);
        static readonly DateTime Start = new DateTime(2026, 4, 1, 14, 0, 0);

        static void Check(bool ok, string stage)
        {
            if (!ok) throw new InvalidOperationException("continuous self regression: " + stage);
        }

        static void Reject<T>(Action action, string stage) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("continuous self expected failure: " + stage);
        }

        static object Reflection(Journal.History history, DateTime at, LovePlusAiHeroineMemory room = null, bool allow = true)
        {
            AllowedField.SetValue(history, allow);
            var world = new World { girl = history.girl, now = at, weather = "晴", reserve = true };
            return ReflectWorld(history, world, room);
        }

        static object ReflectWorld(Journal.History history, World world, LovePlusAiHeroineMemory room = null, bool recall = false)
        {
            return Activator.CreateInstance(ReflectionType, Inside, null,
                new object[] { world, history, room, 8, recall }, CultureInfo.InvariantCulture);
        }

        static bool Due(object reflection) => (bool)DueField.GetValue(reflection);

        static Self Think(object reflection, Func<JObject, JObject> respond, CancellationToken token = default)
        {
            var endpoint = new LovePlusMemoryEndpoint
            {
                Url = "https://fixture.invalid/v1", Key = "self-smoke-fixture", Model = "reflection-fixture",
                TestTransport = (path, body, _) =>
                {
                    Check(path == "/chat/completions" && (string)body["model"] == "reflection-fixture",
                        "reflection used its configured chat endpoint");
                    var request = JObject.Parse((string)body["messages"][1]["content"]);
                    string content = respond(request).ToString(Formatting.None);
                    return Task.FromResult(new JObject
                    {
                        ["choices"] = new JArray(new JObject { ["message"] = new JObject { ["content"] = content } })
                    });
                }
            };
            return ((Task<Self>)RunMethod.Invoke(reflection, new object[] { endpoint, token })).GetAwaiter().GetResult();
        }

        static JObject Changes(params JObject[] operations) => new JObject { ["changes"] = new JArray(operations) };
        static JObject Add(string kind, string text, params string[] refs) => new JObject
        {
            ["op"] = "add", ["kind"] = kind, ["need"] = "choice", ["phase"] = "open",
            ["meaning"] = text, ["motive"] = "想试着自己做决定", ["refs"] = new JArray(refs)
        };

        static Journal.Turn Turn(string id, string text, DateTime at) => new Journal.Turn
        {
            id = id, sent = text, received = "我记得这次聊过的事。",
            repliedAt = at.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            expanded = true, world = true
        };

        static void TimeAndDifferentPasts()
        {
            var pasts = new[] { "练网球时自己选了训练内容", "借书时独自选了推理小说", "烘焙时自己选了新配方" };
            var meanings = new[] { "我越来越敢调整自己的训练", "独自选故事也让我自在", "我发现自己喜欢修改配方" };
            for (int girl = 0; girl < pasts.Length; girl++)
            {
                var history = new Journal.History { girl = girl };
                history.Append(Turn("first", pasts[girl], Start.AddMinutes(-2)));
                history.life.self = Think(Reflection(history, Start), request =>
                {
                    Check(((JArray)request["previous"]).Count == 0 &&
                        ((string)request["evidence"][0]["text"]).Contains(pasts[girl]), "initial evidence for heroine " + girl);
                    return Changes(Add("view", meanings[girl], "e1"), Add("wish", "也想独自挑下一次的活动", "e1"));
                });
                var original = history.life.self;
                foreach (int elapsed in new[] { 30, 90, 365 })
                {
                    var at = Start.AddDays(elapsed);
                    var reflection = Reflection(history, at);
                    Check(Due(reflection), "quiet window due after " + elapsed + " days");
                    history.life.self = Think(reflection, request =>
                    {
                        var previous = (JArray)request["previous"];
                        Check(previous.Count == 2 && (string)previous[0]["meaning"] == meanings[girl] &&
                            (string)previous[0]["phase"] == "open" && (string)previous[1]["phase"] == "rest" &&
                            ((JArray)request["evidence"]).Count == 0 && (bool)request["newEvidence"] == false,
                            "different past carried forward without invented activity at day " + elapsed);
                        return Changes();
                    });
                    Check(history.life.self.Valid() && history.life.self.last == at.Ticks &&
                        history.life.self.items.Select(item => item.id).SequenceEqual(original.items.Select(item => item.id)) &&
                        history.life.self.items.All(item => item.changed == Start.Ticks),
                        "NOOP preserves items and their original timestamps");
                    Check(!Due(Reflection(history, at.AddHours(1))), "no repeat without new evidence");
                }
            }
            Debug.Log("CONTINUOUS_SELF_TIME_OK heroines=3 days=30,90,365");
        }

        static void UpdateAndFailures()
        {
            var history = new Journal.History { girl = 0 };
            history.Append(Turn("early", "上次临时改了计划。", Start.AddMinutes(-1)));
            history.life.self = Think(Reflection(history, Start), _ =>
                Changes(Add("view", "想给自己留决定的时间", "e1"), Add("wish", "想听一场演奏", "today")));
            var original = history.life.self;
            var at = Start.AddDays(1);
            history.Append(Turn("new", "这次你可以自己定时间。", at.AddMinutes(-1)));
            var replacement = Add("view", "我可以商量时间，也可以自己作决定", "p1", "e1");
            replacement["op"] = "update";
            replacement["id"] = "p1";
            var retire = new JObject { ["op"] = "retire", ["id"] = "p2", ["refs"] = new JArray("e1") };

            var snapshot = JsonConvert.SerializeObject(original);
            Reject<FormatException>(() => Think(Reflection(history, at), _ =>
                Changes(replacement, Add("wish", "不能使用这个虚构来源", "e999"))), "unknown evidence");
            var unsafeFields = Add("wish", "想周末再聊", "e1");
            unsafeFields["booked"] = true;
            Reject<FormatException>(() => Think(Reflection(history, at), _ => Changes(unsafeFields)),
                "unrecognized side effect is rejected");
            Reject<IOException>(() => Think(Reflection(history, at), _ => throw new IOException("offline fixture")),
                "offline request");
            using (var cancel = new CancellationTokenSource())
                Reject<OperationCanceledException>(() => Think(Reflection(history, at), _ =>
                {
                    cancel.Cancel();
                    return Changes(replacement);
                }, cancel.Token), "request cancelled before commit");
            Check(JsonConvert.SerializeObject(history.life.self) == snapshot, "failure leaves the complete original snapshot intact");

            var unsupported = Add("wish", "想去未知地点看看", "today");
            unsupported["spot"] = 99999;
            history.life.self = Think(Reflection(history, at), _ => Changes(replacement, retire, unsupported));
            var revised = history.life.self.items[0];
            Check(history.life.self.items.Count == 2 && revised.id == original.items[0].id && revised.since == Start.Ticks &&
                revised.changed == at.Ticks && revised.sources.Length == 2 && original.items.Count == 2 &&
                original.items[0].changed == Start.Ticks, "targeted update and retire preserve provenance and do not mutate the prior");
            Check(history.life.self.items[1].phase == "hold" && history.life.self.items[1].spot == -1,
                "unknown location is held and cannot be invited");
            Check(!Due(Reflection(history, at.AddHours(1))) && !Due(Reflection(history, at.AddDays(1), allow: false)),
                "unchanged evidence and withdrawn consent suppress calls");
            Check(!Due(Reflection(history, at.AddMinutes(-1))), "an earlier game clock cannot update future self state");
            var quietRevision = Add("view", "只凭旧话改写长期理解", "p1");
            quietRevision["op"] = "update";
            quietRevision["id"] = "p1";
            var quietFollowUp = Think(Reflection(history, at.AddDays(1)), _ => Changes(quietRevision));
            Check(quietFollowUp.items[0].meaning == revised.meaning && quietFollowUp.items[0].changed == at.Ticks,
                "a quiet window cannot update a long-term view from old evidence alone");

            var quiet = new Journal.History { girl = 1 };
            var noEvidence = Think(Reflection(quiet, at), request =>
            {
                Check(((JArray)request["evidence"]).Count == 0, "empty history supplies no event evidence");
                return Changes(Add("view", "我有了一个新理解", "today"),
                    Add("feeling", "他大概不想见我了", "today"));
            });
            Check(noEvidence.items.Count == 0, "calendar evidence alone cannot create feelings about him or a long-term view");
            Debug.Log("CONTINUOUS_SELF_VALIDATION_OK update retire noop hold offline cancel consent");
        }

        static void SharedMindAndInvitations()
        {
            var history = new Journal.History { girl = 0, roomId = Guid.NewGuid().ToString("N") };
            AllowedField.SetValue(history, true);
            var world = new World { girl = 0, now = Start, reserve = true, weather = "晴" };
            world.places.Add(new World.Place { spot = 101, name = "水族馆", accessible = true });
            world.places.Add(new World.Place { spot = 102, name = "书店", accessible = false });
            world.days.Add(new World.Day { date = Start.Date.AddDays(1), bands = 60 });
            history.Append(Turn("shared", "下次想去哪儿？", Start.AddHours(-3)));
            var destination = Add("wish", "想去水族馆看看", "e1");
            destination["spot"] = 101;
            var hidden = Add("wish", "想亲自安排一次出游", "e1");
            hidden["phase"] = "hold";
            hidden["motive"] = "想悄悄准备一个惊喜";
            history.life.self = Think(ReflectWorld(history, world), input =>
            {
                Check(((JArray)input["places"]).Count == 1 && (int)input["places"][0]["spot"] == 101,
                    "only legal location and time options are available");
                return Changes(destination, hidden);
            });
            var nextWorld = new World { girl = 0, now = Start.AddDays(1) };
            var stamp = ReflectionType.GetField("Stamp", Inside);
            string Snapshot() => (string)stamp.GetValue(ReflectWorld(history,nextWorld));
            var before = Snapshot();
            nextWorld.booking = "刚确认了另一场";
            Check(before != null && before != Snapshot(), "a changed live reservation invalidates a late result");
            nextWorld.booking = null;
            Check(before == Snapshot(), "unchanged inputs can commit");
            string originalRoom = history.roomId;
            history.roomId = Guid.NewGuid().ToString("N");
            Check(before != Snapshot(), "a reimported room invalidates a late result");
            history.roomId = originalRoom;
            string Context(bool meeting, int limit = 8)
            {
                var tools = new LovePlusCompanionTools(world, history, new Journal.Pending(), "我们聊聊吧", true, true, limit);
                return meeting ? (string)typeof(LovePlusCompanionTools).GetMethod("MeetingContext", Inside).Invoke(tools,null)
                    : tools.Context(true);
            }
            foreach (bool meeting in new[] { false,true })
            {
                var prompt = Context(meeting);
                Check(prompt.Contains("想去水族馆看看") && !prompt.Contains("想亲自安排一次出游") &&
                    !prompt.Contains("想悄悄准备一个惊喜") && !Context(meeting,0).Contains("想去水族馆看看"),
                    "SMS and meetings use only open content and obey zero history");
            }
            AllowedField.SetValue(history,false);
            Check(!Context(false).Contains("想去水族馆看看") && !Due(ReflectWorld(history,world)), "no use without consent");
            AllowedField.SetValue(history,true);
            world.girl = 1;
            Check(!Context(true).Contains("想去水族馆看看"), "no cross-heroine exposure");
            world.girl = 0;
            var copy = JsonConvert.DeserializeObject<Journal.History>(JsonConvert.SerializeObject(history));
            Check(!(bool)AllowedField.GetValue(copy), "device consent is not saved with the story");
            AllowedField.SetValue(copy,true);
            copy.Append(Turn("postpone", "先不约，改天吧。", Start.AddHours(-2)));
            bool Asked(Journal.History h)
            {
                new LovePlusCompanionMind(world, h, 8, false).Visit(_ => 0, false);
                return h.life.letters.Any(x => x.source?.StartsWith("self.", StringComparison.Ordinal) == true);
            }
            Check(!Asked(copy), "a request to postpone blocks persistent invitations");
            world.booking = "他先约好了水族馆";
            Check(!Asked(history) && history.life.self.items[0].invited == 0 &&
                history.life.self.items[1].phase == "hold", "his booking does not fulfil her initiative");
            world.now = Start.AddDays(1);
            history.events.Add("2026-04-02 12:00 一起去了水族馆");
            history.life.self = Think(ReflectWorld(history,world), input =>
            {
                Check(((JArray)input["places"]).Count == 0 && (string)input["previous"][1]["phase"] == "hold",
                    "current booking and private motive survive a new request");
                return Changes(new JObject { ["op"]="retire", ["id"]="p1", ["refs"]=new JArray("e1") });
            });
            Check(history.life.self.items.Single().meaning == "想亲自安排一次出游",
                "visiting the aquarium leaves the separate wish alone");
            world.booking = null;
            world.now = world.now.AddDays(1);
            world.days.Add(new World.Day { date = world.now.Date.AddDays(1), bands = 60 });
            history.Append(Turn("choice", "这次让你挑吧。", world.now.AddHours(-2)));
            var open = Add("wish","这次想选水族馆","e1");
            open["op"]="update"; open["id"]="p1"; open["spot"]=101;
            history.life.self = Think(ReflectWorld(history,world), _ => Changes(open));
            world.places[0].accessible = false;
            var closed = JsonConvert.DeserializeObject<Journal.History>(JsonConvert.SerializeObject(history));
            AllowedField.SetValue(closed,true);
            Check(!Asked(closed) && closed.life.self.items.Single().invited == 0,
                "a closed venue cannot be proposed even after a valid earlier decision");
            world.places[0].accessible = true;
            Check(Asked(history) && history.life.invitation == "date" &&
                history.life.letters.Last().text.Contains("水族馆") && history.life.notes.Count == 0 &&
                world.booking == null && history.life.self.items.Single().invited == world.now.Ticks,
                "she can propose a real option without writing a booking");
            history.life.unread = false;
            world.now = world.now.AddDays(1);
            world.days.Add(new World.Day { date = world.now.Date.AddDays(1), bands = 60 });
            Asked(history);
            Check(history.life.letters.Count(x => x.source?.StartsWith("self.", StringComparison.Ordinal) == true) == 1,
                "a proposal is not sent twice");
            history.life.ForgetSource("shared");
            Check(history.life.self.items.Count == 0 && history.life.letters.All(x =>
                x.source?.StartsWith("self.",StringComparison.Ordinal) != true), "deletion follows the updated invitation");
            Debug.Log("CONTINUOUS_SELF_SHARED_OK privacy consent initiation booking cancellation closure");
        }

        static void DateMealInitiative()
        {
            var history = new Journal.History { girl = 0 };
            AllowedField.SetValue(history, true);
            history.Append(Turn("meal-source", "刚才聊到常去的餐厅。", Start.AddMinutes(-1)));
            var world = new World { girl = 0, now = Start, mealTopics = new[] { "汉堡", "拉面" } };

            JObject Wish(string topic)
            {
                var op = Add("wish", "今天也想选自己爱吃的东西", "e1");
                op["meal"] = topic;
                return op;
            }

            Self ReflectMeal(JObject op) => Think(ReflectWorld(history, world), _ => Changes(op));
            var invalid = Wish("汉堡");
            invalid["spot"] = 101;
            Reject<FormatException>(() => ReflectMeal(invalid), "meal and destination cannot share one operation");
            invalid = Wish("汉堡");
            invalid["kind"] = "feeling";
            Reject<FormatException>(() => ReflectMeal(invalid), "meal actions belong to wishes");
            invalid = Wish("汉堡");
            invalid["phase"] = "hold";
            Reject<FormatException>(() => ReflectMeal(invalid), "private wishes cannot carry active meal actions");
            invalid = Wish("汉堡");
            invalid["meal"] = 123;
            Reject<FormatException>(() => ReflectMeal(invalid), "meal action requires a string");

            var unsupported = ReflectMeal(Wish("不存在的菜"));
            Check(unsupported.Valid() && unsupported.items.Single().phase == "hold" &&
                unsupported.items.Single().meal == null, "unsupported meal becomes a private wish without an action");
            var stamp = ReflectionType.GetField("Stamp", Inside);
            string Snapshot() => (string)stamp.GetValue(ReflectWorld(history, world));
            var before = Snapshot();
            world.mealTopics = new[] { "拉面" };
            var unavailable = ReflectMeal(Wish("汉堡")).items.Single();
            Check(before != null && before != Snapshot() && unavailable.phase == "hold" && unavailable.meal == null,
                "a known topic missing from current options cannot activate and invalidates an old request");
            world.mealTopics = new[] { "汉堡", "拉面" };
            history.life.self = Think(ReflectWorld(history, world), input =>
            {
                Check(input["mealTopics"] is JArray topics &&
                    topics.Values<string>().SequenceEqual(new[] { "汉堡", "拉面" }), "reflection receives allowed meal topics");
                return Changes(Wish("汉堡"));
            });
            var item = history.life.self.items.Single();
            Check(history.life.self.Valid() && item.phase == "open" && item.meal == "汉堡" &&
                item.spot == -1 && item.sources.Length == 1, "valid thought preserves the meal action and its evidence");

            LovePlusDateMeal Offer(int limit = 8) => new LovePlusCompanionMind(world, history, limit, false).DateWish().meal;
            Check(Offer() != null && Offer(0) == null, "open meal wish requires an enabled history budget");
            AllowedField.SetValue(history, false);
            Check(Offer() == null, "withdrawing reflection consent prevents the proposal");
            AllowedField.SetValue(history, true);
            history.life.autonomy = false;
            Check(Offer() == null, "turning off private plans prevents the proposal");
            history.life.autonomy = true;
            world.girl = 1;
            Check(Offer() == null, "another heroine cannot use the wish");
            world.girl = 0;
            world.mealTopics = new[] { "拉面" };
            Check(Offer() == null, "the proposal rechecks the current meal topics");
            world.mealTopics = new[] { "汉堡", "拉面" };
            world.now = Start.AddDays(14);
            Check(Offer() == null, "dormant wishes cannot be proposed");
            world.now = Start;

            var meal = Offer();
            Check(meal?.Topic == "汉堡" && !meal.HasPromise && meal.ProposalFact == null && meal.OrderFact == null,
                "a meal candidate is neither a promise nor a recorded proposal or order");
            var invitation = meal.Ask((uint)world.girl);
            Check(invitation != null && invitation.Contains("汉堡") && !invitation.Contains("说好") &&
                !invitation.Contains(item.motive) && meal.ProposalFact != null && meal.Ask((uint)world.girl) == null,
                "show the private wish once as her own invitation without exposing her motive");
            meal.Defer();
            Check(meal.Conversation != null && meal.OrderFact == null, "deferring records no order");

            var cancelled = Offer();
            cancelled.Ask((uint)world.girl);
            cancelled.ChooseMeal();
            var browsing = cancelled.Conversation;
            cancelled.MenuCancelled();
            Check(cancelled.Conversation != browsing && cancelled.OrderFact == null,
                "closing the menu is distinct from browsing and records no order");

            var ordered = Offer();
            ordered.Ask((uint)world.girl);
            ordered.ChooseMeal();
            ordered.Purchased("拉面");
            Check(ordered.OrderFact?.Contains("拉面") == true && !ordered.OrderFact.Contains("汉堡") &&
                ordered.Conversation?.Contains("拉面") == true && !ordered.HasPromise,
                "the actual order can differ from the wish and creates no promise");

            string FactAt(DateTime when) => when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                " " + meal.ProposalFact;
            history.events.Add(FactAt(Start.AddDays(-13)));
            Check(Offer() == null && new LovePlusCompanionMind(world, history, 8, false).Expression("餐厅") == null,
                "a recent recorded proposal suppresses the same topic in conversation and later dates");
            history.events.Clear();
            history.events.Add(FactAt(Start.AddDays(-15)));
            Check(Offer() != null, "an older proposal does not suppress a fresh wish");
            var discussed = Offer();
            discussed.Ask(0);
            discussed.ChooseMeal();
            discussed.Purchased("芝士汉堡");
            string date = Start.ToString("yyyy-MM-dd HH:mm ", CultureInfo.InvariantCulture);
            string completed = date + "和你约会去过快餐店";
            string proposal = date + discussed.ProposalFact;
            string order = date + discussed.OrderFact;
            string After(params string[] facts) => LovePlusDateReview.From(facts, Start).SingleOrDefault()
                ?.Message(world, history.life, out _);
            var reply = After(completed, proposal, order);
            Check(reply?.Contains("我说想吃汉堡") == true && reply.Contains("芝士汉堡"),
                "follow-up recalls her choice and the actual dish");
            Check(!After(completed, proposal).Contains("汉堡") && After(proposal, order) == null &&
                !After(completed, order).Contains("我说想吃") && !After(completed, proposal, date + ordered.OrderFact).Contains("汉堡") &&
                !After(completed, date + meal.ProposalFact, order).Contains("我说想吃"),
                "missing, different and postponed choices do not prove a fulfilled wish");
            Check(LovePlusDateMeal.Declines("其实我不喜欢汉堡。", "汉堡") &&
                !LovePlusDateMeal.Declines("今天不吃汉堡肉咖喱。", "汉堡") &&
                !LovePlusDateMeal.Declines("在汉堡店门口集合吧。", "汉堡"),
                "a different dish or a meeting place is not a personal refusal");
            history.Append(Turn("no-burger", "今天不想吃汉堡。", Start));
            Check(Offer() == null, "respect a recent refusal");
            history.Remove("no-burger");
            history.turns.Clear();
            Check(Offer() == null, "a wish cannot be proposed if its evidence has disappeared");
            Debug.Log("CONTINUOUS_SELF_MEAL_OK reflection consent availability receipts cooldown");
        }

        static void DateStopInitiative()
        {
            var history = new Journal.History { girl = 0 };
            AllowedField.SetValue(history, true);
            history.Append(Turn("stop-source", "刚才聊到电影院新上映的电影。", Start.AddMinutes(-2)));
            var world = new World { girl = 0, now = Start, booking = "今天约好了去公园", mealTopics = new[] { "汉堡" } };
            var cinema = new World.Place { spot = 101, name = "电影院", accessible = true };
            world.places.Add(cinema);
            world.places.Add(new World.Place { spot = 102, name = "书店" });
            world.places.Add(new World.Place { spot = 103, name = "水族馆", accessible = true, avoid = true });
            world.places.Add(new World.Place { spot = 104, name = "快餐店", accessible = true, meal = true });

            JObject Stop(int spot)
            {
                var op = Add("wish", "想自己选这次约会的下一站", "e1");
                op["nextSpot"] = spot;
                return op;
            }

            Self ReflectStop(JObject op) => Think(ReflectWorld(history, world), _ => Changes(op));
            var invalid = Stop(101);
            invalid["spot"] = 101;
            Reject<FormatException>(() => ReflectStop(invalid), "a next stop and booking destination cannot share an operation");
            invalid = Stop(101);
            invalid["meal"] = "汉堡";
            Reject<FormatException>(() => ReflectStop(invalid), "a next stop and meal cannot share an operation");
            invalid = Stop(101);
            invalid["approach"] = "run_script";
            Reject<FormatException>(() => ReflectStop(invalid), "no arbitrary director commands");
            invalid = Add("wish", "别的事", "e1");
            invalid["approach"] = "shy";
            Reject<FormatException>(() => ReflectStop(invalid), "a cue needs its own destination");
            foreach (int spot in new[] { 102, 103, 104, 999 })
            {
                var item = ReflectStop(Stop(spot)).items.Single();
                Check(item.phase == "hold" && item.nextSpot == null, "an unavailable next stop becomes a private wish");
            }

            var meal = Add("wish", "今天想吃汉堡", "e1");
            meal["meal"] = "汉堡";
            history.life.self = Think(ReflectWorld(history, world), input =>
            {
                Check(input["nextStops"] is JArray stops && stops.Count == 1 &&
                    (int)stops[0]["spot"] == 101 && (string)stops[0]["name"] == "电影院",
                    "reflection receives only eligible next stops during an existing booking");
                var wish = Stop(101);
                wish["approach"] = "shy";
                return Changes(wish, meal);
            });
            var stopWish = history.life.self.items.Single(x => x.nextSpot.HasValue);
            var mealWish = history.life.self.items.Single(x => x.meal != null);
            Check(history.life.self.Valid() && stopWish.phase == "open" && stopWish.nextSpot == 101 &&
                stopWish.spot == -1 && stopWish.meal == null && stopWish.sources.Length == 1,
                "a next-stop wish preserves its action and evidence");

            (LovePlusDateMeal meal, int? stop, string approach) Offer(int limit = 8) =>
                new LovePlusCompanionMind(world, history, limit, false).DateWish();
            stopWish.since = mealWish.since = Start.AddSeconds(-2).Ticks;
            stopWish.changed = Start.AddSeconds(-1).Ticks;
            var offer = Offer();
            Check(offer.meal?.Topic == "汉堡" && offer.stop == null, "the newer meal is the only proposal");
            mealWish.changed = Start.AddSeconds(-2).Ticks;
            offer = Offer();
            Check(offer.stop == 101 && offer.approach == "shy" && offer.meal == null && Offer(0).stop == null,
                "the newer next stop is the only proposal and requires an enabled history budget");
            AllowedField.SetValue(history, false);
            Check(Offer().stop == null, "withdrawing reflection consent prevents the next-stop proposal");
            AllowedField.SetValue(history, true);
            cinema.accessible = false;
            Check(Offer().stop == null && Offer().meal?.Topic == "汉堡", "a closed next stop falls back to an eligible meal");
            cinema.accessible = true;
            history.events.Add(Start.AddDays(-1).ToString("yyyy-MM-dd HH:mm ", CultureInfo.InvariantCulture) +
                "约会时她提议下一站去「电影院」，他说想再逛逛");
            Check(Offer().stop == null, "a recent proposal suppresses another proposal to the same next stop");
            history.events.Clear();
            history.Append(Turn("no-cinema", "今天不想去电影院。", Start));
            Check(Offer().stop == null, "a recent refusal suppresses the next-stop proposal");
            history.Remove("no-cinema");
            Check(Offer().stop == 101, "clearing the refusal restores the eligible next stop");
            history.turns.Clear();
            Check(Offer().stop == null, "a next-stop wish requires surviving evidence");
            Debug.Log("CONTINUOUS_SELF_STOP_OK reflection consent availability priority cooldown");
        }

        static void DateOpeningInitiative()
        {
            const string line = "上次你说要学做面，后来怎么样了？";
            var history = new Journal.History { girl = 0 };
            AllowedField.SetValue(history, true);
            history.Append(Turn("opening-source", "我打算学做面。", Start.AddDays(-1)));
            var world = new World { girl = 0, now = Start, booking = "今天约好了去公园", allowDateOpening = true };
            var room = new LovePlusAiHeroineMemory();

            JObject Opening(string opener = line, string source = "e1")
            {
                var op = Add("wish", "想问问他学做面的进展", source);
                op["opener"] = opener;
                return op;
            }

            Self ReflectOpening(JObject op) => Think(ReflectWorld(history, world, room), input =>
            {
                Check((bool?)input["allowDateOpening"] == true, "reflection sees permission for a date opening");
                return Changes(op);
            });
            Reject<FormatException>(() => ReflectOpening(Opening(source: "today")), "a date opening requires real evidence");
            foreach (string invalid in new[] { new string('问', 33), "你必须现在去做面。", "（拉住你的手）后来怎么样了？", "想试着自己做决定" })
                Reject<FormatException>(() => ReflectOpening(Opening(invalid)), "an invalid date opening is rejected");
            foreach (var conflicting in new JObject { ["meal"] = "汉堡", ["spot"] = 101, ["nextSpot"] = 101 })
            {
                var op = Opening();
                op[conflicting.Key] = conflicting.Value;
                Reject<FormatException>(() => ReflectOpening(op), "a date opening cannot share another action");
            }

            history.life.self = ReflectOpening(Opening());
            var wish = history.life.self.items.Single();
            Check(history.life.self.Valid() && wish.phase == "open" && wish.opener == line && wish.sources.Length == 1,
                "the model's date opening keeps its line and evidence");

            (string id, string line) Offer(int limit = 8) =>
                new LovePlusCompanionMind(world, history, limit, false, room).DateOpening();
            var opening = Offer();
            Check(opening.id == wish.id && opening.line == line, "an eligible date can open with the model's line");
            Check(Offer(0).id == null, "a date opening requires an enabled history budget");
            Check(new LovePlusCompanionMind(world, history, 8, false).DateOpening().id == null,
                "a date opening requires its memory room");
            AllowedField.SetValue(history, false);
            Check(Offer().id == null, "withdrawing reflection consent suppresses a date opening");
            AllowedField.SetValue(history, true);
            world.allowDateOpening = false;
            Check(Offer().id == null, "the current scene must allow a date opening");
            world.allowDateOpening = true;
            world.girl = 1;
            Check(Offer().id == null, "a date opening belongs to the current heroine");
            world.girl = history.girl;
            wish.phase = "hold";
            Check(Offer().id == null, "a private wish cannot open the date");
            wish.phase = "open";

            var intervening = Turn("newer", "这件事不想聊了，换个话题吧。", Start.AddMinutes(1));
            history.Append(intervening);
            world.now = Start.AddMinutes(2);
            Check(Offer().id == null, "respect a later request not to ask");
            intervening.sent = "你好";
            intervening.received = line;
            Check(Offer().id == null, "she already asked the same question by SMS");
            history.turns.Remove(intervening);
            world.now = Start;
            Check(new LovePlusCompanionMind(world, history, 8, false, room).Expression("做面") == null,
                "the pending opener is not dialogue");
            var receipt = new LovePlusAiFloor
            {
                id = opening.id, channel = "约会", sent = "", received = opening.line,
                at = Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), atTicks = Start.Ticks
            };
            world.now = Start.AddDays(1);
            Check(Offer().id == wish.id, "an unused date opening can carry into the next day");
            room.floors.Add(receipt);
            Check(new LovePlusCompanionMind(world, history, 8, false, room).AlreadySpoken(wish.id),
                "a delivered opening is visible as spoken in the debug view");
            Check(Offer().id == null, "a previously delivered date opening cannot repeat the next day");
            world.now = Start;
            receipt.id = "another-opening";
            Check(Offer().id == null, "another opening on the same day suppresses this opening");
            room.floors.Clear();
            Check(Offer().id == wish.id, "the date opening is available without a matching receipt");
            history.turns.Clear();
            Check(Offer().id == null, "a date opening requires surviving evidence");
            Debug.Log("CONTINUOUS_SELF_OPENING_OK reflection evidence consent receipts");
        }

        static void YearOfQuietDays()
        {
            var history = new Journal.History { girl = 0 };
            history.Append(Turn("memory", "上次和你挑了本小说。", Start.AddHours(-1)));
            history.life.self = Think(Reflection(history,Start), _ => Changes(Add("view","我还是喜欢自己挑书","e1")));
            int associations = 0;
            for (int i = 1; i <= 365; i++)
            {
                var world = new World { girl=0, now=Start.AddDays(i) };
                history.life.self = Think(ReflectWorld(history,world,recall:true), input =>
                {
                    Check(!(bool)input["newEvidence"], "a disappearing or recalled source is not new");
                    if (i > 14 && ((JArray)input["evidence"]).Count > 0)
                    {
                        associations++;
                        Check(!(bool)input["evidence"][0]["fresh"], "a memory is not a fresh interaction");
                        return Changes(Add("feeling", "旧话不能累积新担忧", "e1"));
                    }
                    return Changes();
                });
                Check(history.life.self.items.Count == 1 && history.life.self.items[0].changed == Start.Ticks,
                    "no unsupported emotional accumulation on day " + i);
            }
            Check(associations > 0 && associations < 100, "occasional memory resurfacing only");
            Debug.Log("CONTINUOUS_SELF_DAILY_OK days=365");
        }

        static void Persistence(string root)
        {
            const string slot = "save01";
            const int girl = 2;
            string first = Journal.Fingerprint("first game save"), second = Journal.Fingerprint("second game save");
            var journal = new Journal(root);
            string room = journal.EnsureRoomId(slot, girl, first);
            var calls = new LovePlusAiMemoryStore(journal.RoomFile(slot, girl, room));
            calls.RecordTurn(girl, "电话里一起聊了做点心。", "我想修改自己的配方。", null, null,
                channel: "视频", at: Start.AddMinutes(-2));
            var archive = calls.ForGirl(girl);
            string callId = archive.floors.Single().id;
            string story = Start.AddMinutes(-3).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " 角色整理了自己的笔记。";
            var pending = new Journal.Pending();
            pending.Stage(story);
            pending.Stage(Turn("sms", "下次想请你自己选时间。", Start.AddMinutes(-1)));
            journal.Advance(slot, girl, first, first, pending);
            var history = journal.Read(slot, girl, first);
            history.life.self = Think(Reflection(history, Start, archive), request =>
            {
                Check(((JArray)request["evidence"]).Select(e => (string)e["channel"])
                    .SequenceEqual(new[] { "短信", "视频", "游戏记录" }), "fixture sources ordered by actual time");
                return Changes(Add("view", "短信让我更愿意自己选时间", "e1"),
                    Add("view", "视频里认识到我喜欢调整配方", "e2"),
                    Add("view", "做完记录之后我更想保留自己的笔记", "e3"));
            });
            journal.SaveLife(slot, girl, first, history.life);
            journal.Advance(slot, girl, first, second, null);
            var reopened = new Journal(root);
            var saved = reopened.Read(slot, girl, second);
            Check(saved.life.self.items.Count == 3 && reopened.Read(slot, girl, first).life.self.items.Count == 3 &&
                saved.life.self.items.Select(x => x.id).SequenceEqual(history.life.self.items.Select(x => x.id)),
                "real journal save and gameplay rollback carry state");

            reopened.BackupSlot(slot, girl, second);
            saved.life.ResetMind(Start.AddHours(1));
            reopened.SaveLife(slot, girl, second, saved.life);
            reopened.RestoreSlot(slot, girl, second);
            saved = reopened.Read(slot, girl, second);
            Check(saved.life.self.items.Count == 3 && saved.roomId != room && saved.life.resetAt == 0,
                "manual backup restores state in a fresh room");
            var restoredStore = new LovePlusAiMemoryStore(reopened.RoomFile(slot, girl, saved.roomId));
            Check(restoredStore.ForGirl(girl).floors.Single().id == callId, "manual backup restores call provenance");

            reopened.ForgetTurn(slot, girl, second, "sms");
            reopened.ForgetEvent(slot, girl, second, story);
            Check(reopened.Read(slot, girl, first).life.self.items.Single().sources.Single().StartsWith("c.", StringComparison.Ordinal) &&
                reopened.Read(slot, girl, second).life.self.items.Count == 1,
                "SMS and event deletion removes only dependent items in current and rollback snapshots");
            Check(restoredStore.DeleteFloor(girl, callId), "delete call in restored archive");
            ForgetCallMethod.Invoke(reopened, new object[] { slot, girl, saved.roomId, callId, null });
            Check(reopened.Read(slot, girl, second).life.self.items.Count == 0 &&
                reopened.Read(slot, girl, first).life.self.items.Count == 1,
                "call deletion removes its derived item within that room");
            Check(calls.DeleteFloor(girl, callId), "delete original call archive");
            ForgetCallMethod.Invoke(reopened, new object[] { slot, girl, room, callId, null });
            Check(reopened.Read(slot, girl, first).life.self.items.Count == 0, "original room deletion removes old derived item");

            const string resetSlot = "save02";
            journal.AddTurn(resetSlot, girl, first, Turn("before-reset", "这句话发生在重置以前。", Start.AddMinutes(-1)));
            var reset = journal.Read(resetSlot, girl, first);
            reset.life.self = Think(Reflection(reset, Start), _ => Changes(Add("view", "有依据的旧理解", "e1")));
            reset.life.ResetMind(Start.AddMinutes(1));
            journal.SaveLife(resetSlot, girl, first, reset.life);
            reset = reopened.Read(resetSlot, girl, first);
            Check(reset.life.self == null && reset.life.resetAt == Start.AddMinutes(1).Ticks,
                "reset marker persists with a cleared self");
            var after = Think(Reflection(reset, Start.AddHours(1)), request =>
            {
                Check(((JArray)request["previous"]).Count == 0 && ((JArray)request["evidence"]).Count == 0,
                    "pre-reset material is excluded from the next request");
                return Changes();
            });
            Check(after.items.Count == 0, "reset is not undone by a quiet window");

            const string stateOnlySlot = "save03";
            var lifeOnly = new Journal.Pending();
            lifeOnly.StageLife(new LovePlusCompanionLife { self = after });
            journal.Advance(stateOnlySlot, girl, null, first, lifeOnly);
            Check(reopened.Read(stateOnlySlot, girl, first).life.self.last == after.last,
                "advance saves a pending self even without other journal data");
            Debug.Log("CONTINUOUS_SELF_PERSISTENCE_OK save rollback backup sms game call reset");
        }

        public static void Run()
        {
            var root = Path.GetFullPath(Path.Combine("Builds", "tmp", "continuous-self-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            try
            {
                TimeAndDifferentPasts();
                UpdateAndFailures();
                SharedMindAndInvitations();
                DateMealInitiative();
                DateStopInitiative();
                DateOpeningInitiative();
                YearOfQuietDays();
                Persistence(root);
                Debug.Log("CONTINUOUS_SELF_SMOKE_OK");
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
