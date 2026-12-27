using System;
using System.Linq;
using System.Reflection;
using LovePlus.Scenario;
using LovePlus.Scenario.Editor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    //Actual Bootstrap input and VM predicates with explicit wallet/clock and
    //no live Date/Travel transaction. Full graphical routes are separate.
    public static class LovePlusFoodMenuWaitSmokeTest
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static int checks;

        public static void RunFromCommandLine()
        {
            checks = 0;
            var holder = new GameObject("Food ordering wait host"); holder.SetActive(false);
            var ui = new GameObject("Food ordering UI", typeof(RectTransform), typeof(Canvas));
            try
            {
                var host = holder.AddComponent<LovePlusDemoBootstrap>();
                var sink = holder.AddComponent<UnityScenarioPresentationSink>();
                var driver = holder.AddComponent<ScenarioRuntimeDriver>();
                var background = holder.AddComponent<LovePlusBackgroundPresentationController>();
                var dynamicBackground = holder.AddComponent<LovePlusDynamicBackgroundPresentationController>();
                //Explicit idle global presentation; retained55 uses its real
                //separate dynamic background. Empty legacy all-wait may query
                //the global barrier, but must not consume the ordering child.
                var barrier = new ScenarioAllPresentationBarrier(() => false);
                Set(host, "scenarioPresentation", sink); Set(host, "scenarioDriver", driver);
                Set(host, "backgroundPresentation", background); Set(background, "dynamicPresentation", dynamicBackground);
                Set(host, "allPresentationBarrier", barrier); Set(host, "safeAreaRoot", ui.GetComponent<RectTransform>());
                Set(host, "uiFont", Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
                foreach (var travel in new[] { false, true })
                {
                    foreach (var prefix in new[] { 0, 1, 63, 64 })
                    foreach (var inputFirst in new[] { false, true })
                        Check(host, sink, driver, dynamicBackground, barrier, travel, prefix, inputFirst, null);
                    foreach (var fault in new[] { false, true })
                    foreach (var inputFirst in new[] { false, true })
                        Check(host, sink, driver, dynamicBackground, barrier, travel, 64, inputFirst, fault);
                    CheckLateEnd(host, sink, driver, dynamicBackground, travel);
                }
                Check(host, sink, driver, dynamicBackground, barrier, false, 0, false, null, cancel: true);
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); UnityEngine.Object.DestroyImmediate(ui); }
            Debug.Log("LOVEPLUS_FOOD_MENU_WAIT_OK: 27 actual Date/Travel menu host/UI cases, checks=" + checks +
                ";0/1/63/64 bank, input before/after old wait retirement, payment once, delayed KVS, " +
                "empty all-wait, later816, ready/unready END/fault, late old-VM END and stale input; no complete transaction or rendered-frame claim.");
        }

        private static void Check(LovePlusDemoBootstrap host, UnityScenarioPresentationSink sink, ScenarioRuntimeDriver driver,
            LovePlusDynamicBackgroundPresentationController background, ScenarioAllPresentationBarrier barrier,
            bool travel, int prefix, bool inputFirst, bool? retirement, bool cancel = false)
        {
            var meal = cancel ? LovePlusDateMeal.PersonalChoice("汉堡") : LovePlusDateMeal.Find(new[] { "一起吃饭" }, true);
            if (cancel) { meal.Ask(0); meal.ChooseMeal(); }
            using var free = new LovePlusLoverFreeTimePanel(Get<RectTransform>(host, "safeAreaRoot"),
                Get<Font>(host, "uiFont"), _ => "fixture") { Meal = meal };
            Set(host, "loverDateFreeTimePanel", free);
            var field = travel ? "travelFoodMenuPanel" : "loverDateFoodMenuPanel";
            var show = travel ? "ShowTravelFoodMenu" : "ShowLoverDateFoodMenu";
            var mode = typeof(LovePlusDemoBootstrap).GetField("activePlayMode", Fields);
            mode.SetValue(host, Enum.Parse(mode.FieldType, travel ? "LoverTravel" : "LoverDate"));
            var game = new ScenarioGameState();
            LovePlusLoverCouponInventory.InitializeNewPlayer(game);
            var wallet = new LovePlusLoverWallet(); wallet.Add(100);
            var initialBalance = wallet.balance;
            var shown = 0;
            using var menu = new LovePlusLoverFoodMenuSession(game, wallet, new DateTime(2026, 10, 15, 12, 0, 0), null,
                value => { shown++; Call(host, show, value); });
            var commands = LovePlusNativeCommands.CreateDefault(sink,
                createAllWaitTicket: () => (ScenarioAsyncTicket)Call(host, "CreateScenarioAllWaitTicket"));
            var checkpoint = new ScenarioAsyncTicket(ScenarioTicketKind.Platform, label: "Ordering fixture checkpoint");
            commands.Register(2000, _ => ScenarioCommandResult.Suspended(checkpoint));
            menu.Configure(commands, owner => (ScenarioAsyncTicket)typeof(LovePlusDemoBootstrap)
                .GetMethod("CreateScenarioAllWaitTicketCore", Fields).Invoke(host, new object[] { owner }));
            driver.Initialize(game, commands);
            var operations = Enumerable.Range(0, prefix).Select(_ => LoverDateScriptSmokeTest.Call(55, 0))
                .Append(LoverDateScriptSmokeTest.Call(816, 1, 5)).ToList();
            if (prefix == 64 && retirement == null)
            {
                operations.Add(LoverDateScriptSmokeTest.Call(1));
                operations.Add(LoverDateScriptSmokeTest.Call(2000));
                operations.Add(LoverDateScriptSmokeTest.Call(816));
            }
            operations.Add(LoverDateScriptSmokeTest.Call(563, LovePlusLoverFoodMenuSession.ResultHash));
            var program = NativeAsyncRegistrationSmokeTest.Program(operations.ToArray());
            var result = new ScenarioExpression { kind = "operation_result", operation = "call_native",
                source_offset = operations.Last().source_offsets[0] };
            program.blocks[0].state_out.accumulator = result; program.blocks[0].terminator.value = result;
            Set(background, "loading", true);
            Need(driver.StartScenario(program) == ScenarioRuntimeStatus.Suspended, "Ordering failed to suspend: " + driver.Runtime.Error);
            var runtime = driver.Runtime; var wait = runtime.PendingTicket;
            var panel = Get<LovePlusLoverFoodMenuPanel>(host, field);
            Need(panel != null && menu.PendingTicket != null && shown == 1 && barrier.OwnsScopedWait(runtime, wait),
                "Ordering did not open its real panel/shared wait.");
            Need(runtime.RegisteredAsyncCommands.Count == Math.Min(64, prefix + 1) &&
                runtime.RegisteredAsyncCommands.Last() == (prefix == 64 ? 55u : 816u), "Ordering changed its retained bank.");
            var food = menu.Candidates.Take(4).First(f => menu.Price(f) > 0 && menu.CanPurchase(f));
            if (cancel)
            {
                Button(panel, "Food Menu Item " + food).onClick.Invoke();
                var confirm = Button(panel, "Food Confirm").onClick;
                Need(!meal.Conversation.Contains("离开") && meal.OrderFact == null, "a preview is not a cancellation");
                Button(panel, "Food Cancel").onClick.Invoke();
                confirm.Invoke();
                Need(menu.PendingTicket == null && wallet.balance == initialBalance && meal.OrderFact == null &&
                    meal.ProposalFact.Contains("离开") && meal.Conversation.Contains("没有点单"), "cancel changed the actual purchase");
                Need(barrier.IsComplete(wait) && driver.ResumePending(999) == ScenarioRuntimeStatus.Completed &&
                    menu.SelectedFood == 0 && runtime.ReturnValue == 0, "cancelled menu did not publish the empty result");
                return;
            }
            Action stale = null;
            void Choose()
            {
                Button(panel, "Food Menu Item " + food).onClick.Invoke();
                stale = Button(panel, "Food Confirm").onClick.Invoke;
                Need(meal.OrderFact == null, "food preview produced an order");
                stale();
                Need(travel ? meal.OrderFact == null :
                    meal.OrderFact == "约会时点了" + LovePlusFriendMailTextCatalog.LoadFromResources().Resolve(0x6300, food),
                    "paid order was lost or crossed into travel");
                Need(menu.PendingTicket == null && wallet.balance == initialBalance - menu.Price(food),
                    "Actual menu rejected a valid order or charged incorrectly (prefix=" + prefix + ").");
                Need(menu.SelectedFood == 0, "Menu input published Process KVS before actual816 poll.");
                stale(); Need(wallet.balance == initialBalance - menu.Price(food), "Stale confirmation charged twice.");
            }
            if (inputFirst) Choose();
            if (prefix > 0) Need(!barrier.IsComplete(wait), "Ordering skipped the busy background.");
            Set(background, "loading", false);
            if (retirement.HasValue)
            {
                if (!inputFirst)
                {
                    Button(panel, "Food Menu Item " + food).onClick.Invoke();
                    stale = Button(panel, "Food Confirm").onClick.Invoke;
                }
                if (retirement.Value) runtime.ReportExternalFailure(new OperationCanceledException("Ordering fault fixture"));
                else Need(driver.ResumePending(999) == ScenarioRuntimeStatus.Completed, "Full-bank END failed.");
                stale();
                Need(wallet.balance == initialBalance - (inputFirst ? menu.Price(food) : 0) &&
                    menu.PendingTicket == null && menu.SelectedFood == 0,
                    "Retired process accepted or retained ordering input.");
                Need(panel.Root == null || !panel.Root.activeSelf, "Retired process retained its visible ordering panel.");
                return;
            }
            if (prefix == 64)
            {
                Need(barrier.IsComplete(wait), "Unregistered food menu blocked the retained bank.");
                Need(driver.ResumePending(999) == ScenarioRuntimeStatus.Suspended && ReferenceEquals(runtime.PendingTicket, checkpoint),
                    "Empty all-wait consumed or waited for an unregistered food menu: " + runtime.Error);
                Need(menu.SelectedFood == 0, "Unregistered order was published.");
                if (!inputFirst) Choose();
                Need(driver.ResumePending() == ScenarioRuntimeStatus.Completed, "Later zero-argument816 failed: " + runtime.Error);
            }
            else
            {
                if (!inputFirst)
                {
                    Need(!barrier.IsComplete(wait), "Unconfirmed order was skipped.");
                    Choose();
                }
                Need(barrier.IsComplete(wait), "Ready order did not complete the actual wait.");
                Need(driver.ResumePending(999) == ScenarioRuntimeStatus.Completed, "Ordering continuation failed: " + runtime.Error);
            }
            Need(menu.SelectedFood == food && runtime.ReturnValue == (uint)food && shown == 1 &&
                wallet.balance == initialBalance - menu.Price(food), "Original ordering result/payment was not preserved.");
            Need(runtime.RegisteredAsyncCommands.Count == 0 && Get<LovePlusLoverFoodMenuPanel>(host, field) == null,
                "Ordering retained its bank or visible panel.");
            stale(); Need(wallet.balance == initialBalance - menu.Price(food), "Old input charged after END.");
        }

        private static void CheckLateEnd(LovePlusDemoBootstrap host, UnityScenarioPresentationSink sink,
            ScenarioRuntimeDriver driver, LovePlusDynamicBackgroundPresentationController background, bool travel)
        {
            var field = travel ? "travelFoodMenuPanel" : "loverDateFoodMenuPanel";
            var show = travel ? "ShowTravelFoodMenu" : "ShowLoverDateFoodMenu";
            (LovePlusLoverFoodMenuSession Menu, ScenarioRuntime Runtime, LovePlusLoverFoodMenuPanel Panel) Start(ScenarioRuntimeDriver owner)
            {
                var game = new ScenarioGameState(); LovePlusLoverCouponInventory.InitializeNewPlayer(game);
                var commands = LovePlusNativeCommands.CreateDefault(sink);
                var menu = new LovePlusLoverFoodMenuSession(game, new LovePlusLoverWallet(), new DateTime(2026, 10, 15),
                    null, value => Call(host, show, value));
                menu.Configure(commands, owner => (ScenarioAsyncTicket)typeof(LovePlusDemoBootstrap)
                    .GetMethod("CreateScenarioAllWaitTicketCore", Fields).Invoke(host, new object[] { owner }));
                owner.Initialize(game, commands);
                var operations = Enumerable.Range(0, 64).Select(_ => LoverDateScriptSmokeTest.Call(55, 0))
                    .Append(LoverDateScriptSmokeTest.Call(816, 1, 5)).ToArray();
                Set(background, "loading", true);
                Need(owner.StartScenario(NativeAsyncRegistrationSmokeTest.Program(operations)) == ScenarioRuntimeStatus.Suspended,
                    "Old/new ordering owner did not suspend.");
                return (menu, owner.Runtime, Get<LovePlusLoverFoodMenuPanel>(host, field));
            }
            var old = Start(driver);
            var newDriver = driver.gameObject.AddComponent<ScenarioRuntimeDriver>();
            Set(host, "scenarioDriver", newDriver);
            var next = Start(newDriver);
            try
            {
                //Explicit old transport delivery; never use it to complete a
                //current production wait or claim natural root overlap.
                Need(old.Runtime.Resume(old.Runtime.PendingTicket, 999) == ScenarioRuntimeStatus.Completed,
                    "Old ordering runtime did not reach END.");
                Need(old.Menu.PendingTicket == null && next.Menu.PendingTicket != null &&
                    ReferenceEquals(Get<LovePlusLoverFoodMenuPanel>(host, field), next.Panel) &&
                    next.Panel.Root != null && next.Panel.Root.activeSelf,
                    "Old VM END retired the new ordering task/panel.");
            }
            finally
            {
                next.Runtime.ReportExternalFailure(new OperationCanceledException("Ordering late-END fixture cleanup"));
                old.Menu.Dispose(); next.Menu.Dispose();
                Set(host, "scenarioDriver", driver);
                UnityEngine.Object.DestroyImmediate(newDriver);
            }
        }

        private static Button Button(LovePlusLoverFoodMenuPanel panel, string name) =>
            panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == name);
        private static void Need(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
        private static T Get<T>(object owner, string name) => (T)owner.GetType().GetField(name, Fields).GetValue(owner);
        private static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Fields).SetValue(owner, value);
        private static object Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, Fields).Invoke(owner, args);
    }
}
