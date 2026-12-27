using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using LovePlus.Scenario;
using LovePlus.Scenario.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    //Actual Date map buttons and ScriptProcess with controlled clock/history
    //and background readiness. RunWithHost needs the initialized production
    //scene and real map resources; it never installs an inactive fake host.
    public static class LovePlusDateMapWaitSmokeTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static int checks;
        public static int CheckCount => checks;
        public static int CaseCount { get; private set; }
        public static Action<string> Capture { get; set; }

        private static IEnumerator standalone;
        private static LovePlusDemoBootstrap standaloneHost;
        private static string previousRoot, failure;
        private static double standaloneDeadline;
        private static bool stopping;
        private static int lastFrame;
        private static GameObject inputCamera;
        private static RenderTexture inputTarget;
        private static bool oldOptionsEnabled;
        private static EnterPlayModeOptions oldOptions;

        public static void RunFromCommandLine()
        {
            if (EditorApplication.isPlaying)
                throw new InvalidOperationException("Date map wait is asynchronous; an existing Play Mode runner must drive RunWithHost(host) once per frame.");
            previousRoot = Environment.GetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT");
            var output = Path.GetFullPath("Builds/tmp/date-map-wait-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(output);
            Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", Path.Combine(output, "saves"));
            oldOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            oldOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSceneManager.OpenScene("Assets/LovePlusDemo/Scenes/LovePlusDemo.unity");
            standalone = null; standaloneHost = null; failure = null; stopping = false; lastFrame = -1;
            standaloneDeadline = EditorApplication.timeSinceStartup + 600;
            EditorApplication.playModeStateChanged += OnStandaloneState;
            EditorApplication.isPlaying = true;
        }

        private static void OnStandaloneState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode) EditorApplication.update += StandaloneTick;
            if (state != PlayModeStateChange.EnteredEditMode || !stopping) return;
            EditorApplication.update -= StandaloneTick;
            EditorApplication.playModeStateChanged -= OnStandaloneState;
            (standalone as IDisposable)?.Dispose();
            Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", previousRoot);
            EditorSettings.enterPlayModeOptionsEnabled = oldOptionsEnabled;
            EditorSettings.enterPlayModeOptions = oldOptions;
            if (inputCamera != null) UnityEngine.Object.DestroyImmediate(inputCamera);
            if (inputTarget != null) { inputTarget.Release(); UnityEngine.Object.DestroyImmediate(inputTarget); }
            EditorApplication.Exit(failure == null ? 0 : 1);
        }

        private static void StandaloneTick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > standaloneDeadline) throw new TimeoutException("Date map wait scene timed out.");
                if (lastFrame == Time.frameCount) return;
                lastFrame = Time.frameCount;
                standaloneHost ??= UnityEngine.Object.FindObjectOfType<LovePlusDemoBootstrap>();
                // Only wait for startup once. The map transition can legitimately
                // show a loading overlay while the active case needs to advance.
                if (standalone == null)
                {
                    if (standaloneHost == null || !Get<bool>(standaloneHost, "demoInitialized") ||
                        Get<LovePlusStartupSequenceController>(standaloneHost, "startupSequence").Phase != LovePlusStartupPhase.Hidden) return;
                    inputTarget = new RenderTexture(720, 1592, 24);
                    inputCamera = new GameObject("Date map wait input camera", typeof(Camera));
                    var camera = inputCamera.GetComponent<Camera>(); camera.enabled = false;
                    camera.targetTexture = inputTarget; camera.transform.position = new Vector3(0, 0, -10);
                    var canvas = Get<Canvas>(standaloneHost, "canvas");
                    canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
                    standalone = RunWithHost(standaloneHost);
                }
                if (standalone.MoveNext()) return;
                stopping = true; EditorApplication.isPlaying = false;
            }
            catch (Exception error)
            {
                failure = error.ToString(); Debug.LogError(failure);
                (standalone as IDisposable)?.Dispose(); standalone = null;
                stopping = true; EditorApplication.isPlaying = false;
            }
        }

        // The iterator yields only null, so an Editor harness may simply call
        //MoveNext once per frame. It does not exit the Editor or own its scene.
        public static IEnumerator RunWithHost(LovePlusDemoBootstrap host)
        {
            if (!Application.isPlaying || host == null || !Get<bool>(host, "demoInitialized"))
                throw new InvalidOperationException("Date map wait requires a fully initialized production Play Mode host.");
            checks = CaseCount = 0;
            Call(host, "StopOriginalScenario", true);
            Call(host, "SetPrimaryPanelsInactive");
            var sink = Get<UnityScenarioPresentationSink>(host, "scenarioPresentation");
            var originalDriver = Get<ScenarioRuntimeDriver>(host, "scenarioDriver");
            // The real map reads the host's VM. Give this controlled native
            //wait fixture its own driver so Bootstrap's ordinary END listener
            //does not interpret a test program as a completed story route.
            var fixtureDriverObject = new GameObject("Date map wait controlled VM", typeof(ScenarioRuntimeDriver));
            fixtureDriverObject.transform.SetParent(host.transform, false);
            var driver = fixtureDriverObject.GetComponent<ScenarioRuntimeDriver>();
            Set(host, "scenarioDriver", driver);
            var background = Get<LovePlusBackgroundPresentationController>(host, "backgroundPresentation");
            var dynamicBackground = Get<LovePlusDynamicBackgroundPresentationController>(background, "dynamicPresentation");
            var barrier = (ScenarioAllPresentationBarrier)typeof(LovePlusDemoBootstrap)
                .GetProperty("AllPresentationBarrier", Private).GetValue(host);
            var oldLoading = Get<bool>(dynamicBackground, "loading");
            var previousWords = Get<LovePlusLoverDateTextScope>(host, "loverDateText");
            var previousMenu = Get<LovePlusLoverFreeTimePanel>(host, "loverDateFreeTimePanel");
            using var free = new LovePlusLoverFreeTimePanel(Get<RectTransform>(host, "safeAreaRoot"), Get<Font>(host, "uiFont"), _ => "fixture")
                { Meal = LovePlusDateMeal.Find(new[] { "约好一起吃汉堡" }) };
            free.Stops = new LovePlusDateStops(new[] { "看电影" }, new[] {
                new LovePlusCompanionWorld.Place { name = "电影院", spot = 3 } }, true);
            Set(host, "loverDateFreeTimePanel", free);
            try
            {
                var profile = new LovePlusDialogueProfile("試験", "太郎", "太郎", "太郎", "私", "愛花", "愛花", "寧々", "凛子");
                using var words = new LovePlusLoverDateTextScope(new LovePlusDialogueTextResolver(profile),
                    LovePlusFriendMailTextCatalog.LoadFromResources());
                Set(host, "loverDateText", words);
                var probe = Environment.GetEnvironmentVariable("LOVEPLUS_DATE_MAP_WAIT_PROBE");
                if (probe == "full" || probe == "early")
                {
                    var sequence = Check(host, sink, driver, dynamicBackground, barrier, 6, probe == "full" ? 64 : 1, true, null);
                    try { while (sequence.MoveNext()) yield return null; }
                    finally { (sequence as IDisposable)?.Dispose(); }
                    CaseCount++;
                }
                else if (probe is "visual" or "quest")
                {
                    var modes = probe == "quest" ? new[] { 8, 9, 4, 5, 6 } : new[] { 4, 5, 6 };
                    foreach (var mode in modes)
                    {
                        var sequence = Check(host, sink, driver, dynamicBackground, barrier, mode, 0, true, null);
                        try { while (sequence.MoveNext()) yield return null; }
                        finally { (sequence as IDisposable)?.Dispose(); }
                        CaseCount++;
                    }
                }
                else
                {
                    foreach (var mode in new[] { 4, 5, 6 })
                    {
                        foreach (var prefix in new[] { 0, 1, 63, 64 })
                        foreach (var inputFirst in new[] { false, true })
                        {
                            var sequence = Check(host, sink, driver, dynamicBackground, barrier, mode, prefix, inputFirst, null);
                            try { while (sequence.MoveNext()) yield return null; }
                            finally { (sequence as IDisposable)?.Dispose(); }
                            CaseCount++;
                        }
                        foreach (var fault in new[] { false, true })
                        foreach (var inputFirst in new[] { false, true })
                        {
                            var sequence = Check(host, sink, driver, dynamicBackground, barrier, mode, 64, inputFirst, fault);
                            try { while (sequence.MoveNext()) yield return null; }
                            finally { (sequence as IDisposable)?.Dispose(); }
                            CaseCount++;
                        }
                    }
                }
            }
            finally
            {
                if (driver.Runtime?.Status is ScenarioRuntimeStatus.Running or ScenarioRuntimeStatus.Suspended)
                    driver.Runtime.ReportExternalFailure(new OperationCanceledException("Date map wait fixture retired"));
                Call(host, "HideLoverDateMenu");
                Set(dynamicBackground, "loading", oldLoading);
                Set(host, "loverDateText", previousWords);
                Set(host, "loverDateFreeTimePanel", previousMenu);
                Set(host, "scenarioDriver", originalDriver);
                UnityEngine.Object.Destroy(fixtureDriverObject);
            }
            Debug.Log("LOVEPLUS_DATE_MAP_WAIT_OK: cases=" + CaseCount + " checks=" + checks +
                "; actual map/area/place/Yes pointer input and VM, retained bank, staged result and retired callbacks");
        }

        private static IEnumerator Check(LovePlusDemoBootstrap host, UnityScenarioPresentationSink sink, ScenarioRuntimeDriver driver,
            LovePlusDynamicBackgroundPresentationController background, ScenarioAllPresentationBarrier barrier,
            int mode, int prefix, bool inputFirst, bool? fault)
        {
            var clock = new DateTime(2026, 6, 7, 12, 0, 0);
            var appointments = new LovePlusLoverAppointmentState();
            appointments.BeginDraft(0); appointments.SelectDate(clock); appointments.SelectSpot(201); appointments.CommitDraft(false);
            var entry = LovePlusLoverDateEntryContext.FromMainDateTask(appointments, clock);
            var game = new ScenarioGameState(); game.WriteGlobal(1, 77);
            for (var i = 0; i < 112; i++) game.WriteNativeValue(0xa5f60100u + (uint)i, 1u | (10u << 8));
            var commands = LovePlusNativeCommands.CreateDefault(sink,
                createAllWaitTicket: () => (ScenarioAsyncTicket)Call(host, "CreateScenarioAllWaitTicket"));
            var checkpoint = new ScenarioAsyncTicket(ScenarioTicketKind.Platform, label: "Map fixture checkpoint");
            commands.Register(2000, _ => ScenarioCommandResult.Suspended(checkpoint));
            driver.Initialize(game, commands);
            var runtime = driver.Runtime;
            var quest = mode is 8 or 9;
            using var stage = quest ? null : new LovePlusLoverDateStageContext(new LovePlusLoverDateScriptState(), entry);
            LovePlusLoverDateRainyMapSelection menu = null;
            if (quest)
            {
                runtime.LoverScriptProcess = new LovePlusLoverScriptProcessState();
                runtime.BindScriptClock(clock);
                LovePlusLoverDateRainyMapSelection.ConfigureQuest(commands, runtime, 0, task =>
                {
                    menu = task;
                    Call(host, "ShowLoverDateDestinationMap", task);
                }, null);
            }
            else
            {
                stage.Bind(runtime);
                stage.BindProcess(commands, new LovePlusLoverScriptProcessState());
                stage.BindRainyMap(commands, runtime, null, task => Call(host, "ShowLoverDateRainyMap", task, 0));
                menu = stage.RainyMap;
            }
            runtime.ScriptWeather = 0;
            uint arity = uint.MaxValue, read = 0;
            runtime.NativeCommandExecuted += (context, result) =>
            {
                if (context.Operation.function_id == 124) arity = result.ReturnValue;
                if (context.Operation.function_id == 818) read = result.ReturnValue;
            };
            var full = prefix == LovePlusNativeAsyncRegistration.Capacity;
            var mapArguments = mode == 5 ? new[] { 201u, 5u } : new[] { (uint)mode };
            var formal = quest ? QuestMapScriptOperations() : null;
            if (quest) game.WriteGlobal(34, 77);
            var operations = Enumerable.Range(0, prefix).Select(_ => LoverDateScriptSmokeTest.Call(55, 0)).ToList();
            if (quest)
            {
                operations.Add(new ScenarioOperation
                {
                    op = "slot_write", domain = "local", slot = 0,
                    value = new ScenarioExpression { kind = "constant", value = (uint)mode }
                });
                formal[1].arguments.Single().value.source_offset = operations.Count;
                operations.Add(formal[0]);
            }
            operations.Add(quest ? formal[1] : LoverDateScriptSmokeTest.Call(124, mapArguments));
            operations.Add(quest ? formal[2] : LoverDateScriptSmokeTest.Call(1));
            if (full) { operations.Add(LoverDateScriptSmokeTest.Call(1)); operations.Add(LoverDateScriptSmokeTest.Call(2000)); }
            if (quest)
            {
                formal[4].value.source_offset = operations.Count;
                operations.AddRange(formal.Skip(3));
            }
            else operations.Add(LoverDateScriptSmokeTest.Call(818));
            Set(background, "loading", true);
            Need(driver.StartScenario(NativeAsyncRegistrationSmokeTest.Program(operations.ToArray())) == ScenarioRuntimeStatus.Suspended,
                "Map failed to enter its real wait: " + runtime.Error);
            var wait = runtime.PendingTicket;
            var selected = menu.Candidates[0].Spot;
            var area = menu.Candidates[0].Area;
            var name = $"mode{mode}-prefix{prefix}-input{inputFirst}-fault{fault}";
            var expectedArea = mode == 5 ? area : -1;
            var ready = AwaitMap(host, expectedArea);
            try { while (ready.MoveNext()) yield return null; }
            finally { (ready as IDisposable)?.Dispose(); }
            if (prefix == 0 && inputFirst) Capture?.Invoke(name + "-opened");
            if (expectedArea < 0)
            {
                var overview = Get<GameObject>(host, "loverDateMenu");
                var zone = Find(overview, "Town Map Area 0");
                var marked = zone != null && zone.transform.Find("Destination lead") != null;
                Need(marked == (!quest && menu.Candidates.Any(c => c.Spot == 3)), "destination area pin");
                var openArea = Click(host, "Town Map Area " + area);
                try { while (openArea.MoveNext()) yield return null; }
                finally { (openArea as IDisposable)?.Dispose(); }
                ready = AwaitMap(host, area);
                try { while (ready.MoveNext()) yield return null; }
                finally { (ready as IDisposable)?.Dispose(); }
            }
            var page = Get<GameObject>(host, "loverDateMenu");
            var button = Find(page, (quest ? "Quest Map Choice " : "Date Map Choice ") + selected);
            Need(button != null, "Actual region omitted the original destination " + selected);
            var pins = page.GetComponentsInChildren<Text>(true).Where(t => t.name == "Destination lead").ToArray();
            Need(mode is 4 or 6 && area == 0 && menu.Candidates.Any(c => c.Spot == 3)
                ? pins.Length == 1 && pins[0].text == "约定" && !pins[0].raycastTarget &&
                    pins[0].GetComponentInParent<Button>().name == "Date Map Choice 3" : pins.Length == 0, "destination pin scope");
            var hints = page.GetComponentsInChildren<Text>(true).Where(t => t.name == "Restaurant lead").ToArray();
            Need(mode == 5 ? hints.Length == 1 && !hints[0].raycastTarget &&
                hints[0].GetComponentInParent<Button>().transform.Find("Label").GetComponent<Text>().text.Contains("快餐")
                : hints.Length == 0, "meal suggestion on wrong map or place");
            Action choose = button.onClick.Invoke;
            Need(menu.IsPending && barrier.OwnsScopedWait(runtime, wait) && page.activeSelf,
                "Map failed to open its actual input page.");
            Need(runtime.RegisteredAsyncCommands.Count == Math.Min(64, prefix + 1) &&
                runtime.RegisteredAsyncCommands.Last() == (full ? 55u : 124u), "124 replaced the retained bank.");
            Need(game.ReadGlobal(1) == 77 && menu.NativeSelectedMap == uint.MaxValue, "124 open published a result.");
            if (quest)
                Need(game.ReadGlobal(34) == 77 && (mode == 9
                    ? menu.Candidates.Select(row => row.Spot).SequenceEqual(new[] { 302, 602 })
                    : menu.Candidates.Count == 52 && menu.Candidates.Any(row => row.Spot == 501)),
                    "Quest map candidates or unpublished script global differ.");
            IEnumerator Choose()
            {
                var press = Click(host, button.name);
                try { while (press.MoveNext()) yield return null; }
                finally { (press as IDisposable)?.Dispose(); }
                Need(menu.IsPending && menu.NativeSelectedMap == uint.MaxValue && game.ReadGlobal(1) == 77,
                    "Place preview completed or published124 before confirmation.");
                if (prefix == 0 && inputFirst) Capture?.Invoke(name + "-place-preview");
                press = Click(host, button.name);
                try { while (press.MoveNext()) yield return null; }
                finally { (press as IDisposable)?.Dispose(); }
                Need(Get<GameObject>(host, "townMapOverlay")?.GetComponentInChildren<LovePlusInformationDialog>() != null,
                    "Second place click did not show the common confirmation dialog.");
                if (prefix == 0 && inputFirst) Capture?.Invoke(name + "-confirmation");
                press = Click(host, "Information Confirm");
                try { while (press.MoveNext()) yield return null; }
                finally { (press as IDisposable)?.Dispose(); }
                Need(!menu.IsPending && (page == null || !page.activeSelf), "Actual map button rejected input at bank prefix " + prefix);
                Need(game.ReadGlobal(1) == 77 && menu.NativeSelectedMap == uint.MaxValue,
                    "Actual map button published the Process result before a retained 124 poll.");
                var staged = menu.CaptureSnapshot();
                Need(staged.awaiting_publication && !staged.pending && staged.uncommitted_map == selected,
                    "Map did not preserve the confirmed choice while waiting to publish it.");
                choose();
                Need(!menu.IsPending && game.ReadGlobal(1) == 77, "Retired map button published again.");
            }
            if (inputFirst)
            {
                var confirm = Choose();
                try { while (confirm.MoveNext()) yield return null; }
                finally { (confirm as IDisposable)?.Dispose(); }
            }
            if (fault == true)
            {
                runtime.ReportExternalFailure(new OperationCanceledException("Map owner retired fixture"));
                Need(runtime.Status == ScenarioRuntimeStatus.Faulted, "Map fault did not retire its script.");
            }
            else
            {
                if (full && prefix > 0) Need(!barrier.IsComplete(wait), "Map skipped a busy background.");
                void ObserveRetirement()
                {
                    Need(!barrier.IsComplete(wait) && menu.NativeSelectedMap == (uint)selected && game.ReadGlobal(1) == 0,
                        "Original map retirement must publish once but still return busy.");
                }
                if (!full && inputFirst)
                {
                    ObserveRetirement();
                    if (prefix > 0) Need(!barrier.IsComplete(wait), "Map retirement skipped a busy background.");
                }
                Set(background, "loading", false);
                if (full)
                {
                    Need(barrier.IsComplete(wait) && driver.ResumePending(999) == ScenarioRuntimeStatus.Suspended &&
                        ReferenceEquals(runtime.PendingTicket, checkpoint), "Unretained map blocked the old or empty wait.");
                    Need(menu.NativeSelectedMap == uint.MaxValue && game.ReadGlobal(1) == 77, "Unretained map published after old wait.");
                    if (!inputFirst && fault == null)
                    {
                        var confirm = Choose();
                        try { while (confirm.MoveNext()) yield return null; }
                        finally { (confirm as IDisposable)?.Dispose(); }
                    }
                    Need(driver.ResumePending(999) == ScenarioRuntimeStatus.Completed && read == uint.MaxValue && game.ReadGlobal(1) == 77,
                        "An unretained map leaked into the later query or END.");
                }
                else
                {
                    if (!inputFirst)
                    {
                        Need(!barrier.IsComplete(wait), "Background completion bypassed the map.");
                        var confirm = Choose();
                        try { while (confirm.MoveNext()) yield return null; }
                        finally { (confirm as IDisposable)?.Dispose(); }
                        ObserveRetirement();
                    }
                    Need(barrier.IsComplete(wait) && menu.NativeSelectedMap == (uint)selected && game.ReadGlobal(1) == 0 &&
                        driver.ResumePending(999) == ScenarioRuntimeStatus.Completed && read == (uint)selected,
                        "Retained 124 did not publish the actual button selection before continuation.");
                }
            }
            Need(arity == (uint)mapArguments.Length, "124 did not preserve opcode87 arity.");
            if (quest) Need(game.ReadGlobal(34) == (uint)selected, "p971 did not receive the map result.");
            choose();
            Need((page == null || !page.activeSelf) && !menu.IsPending && game.ReadGlobal(1) == (full ? 77u : 0u),
                "Retired stage retained its map UI, input or unpublished result.");
        }

        private static ScenarioOperation[] QuestMapScriptOperations()
        {
            using var input = File.OpenRead("build/LovePlusContent/v1/scenarios/script/p971.scenario.json.gz");
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            var obj = ScenarioIrDocument.FromJson(reader.ReadToEnd()).RequireObject(25);
            var block = obj.blocks.Single(row => row.operations.Any(op => op.function_id == 818));
            var start = Array.FindIndex(block.operations, op => op.function_id == 124);
            Need(start > 0 && block.operations[start - 1].op == "slot_snapshot" &&
                block.operations.Skip(start).Take(3).Select(op => op.function_id)
                .SequenceEqual(new long[] { 124, 1, 818 }) &&
                block.operations[start + 3].domain == "global" && block.operations[start + 3].slot == 34,
                "Formal p971 map call sequence changed.");
            return block.operations.Skip(start - 1).Take(5).ToArray();
        }

        private static IEnumerator AwaitMap(LovePlusDemoBootstrap host, int area)
        {
            var until = Time.realtimeSinceStartup + 20;
            while (true)
            {
                var page = Get<GameObject>(host, "loverDateMenu");
                var transition = Get<LovePlusScreenTransition>(host, "townMapTransition");
                var presentation = Get<LovePlusTownMapPresentation>(host, "townMapPresentation");
                if (page != null && page.activeInHierarchy && presentation?.IsReady == true &&
                    Get<int>(host, "townMapSelectedArea") == area && transition?.IsRunning != true)
                {
                    Need(!page.GetComponentsInChildren<Text>().Any(t => t.name == "Error"),
                        "The actual map resource/presentation failed.");
                    yield return null;
                    yield break;
                }
                if (Time.realtimeSinceStartup > until) throw new TimeoutException("Actual map did not become ready in area " + area);
                yield return null;
            }
        }

        private static Button Find(GameObject page, string name) => page == null ? null :
            page.GetComponentsInChildren<Button>().SingleOrDefault(value => value.name == name && value.gameObject.activeInHierarchy);

        private static IEnumerator Click(LovePlusDemoBootstrap host, string name)
        {
            var until = Time.realtimeSinceStartup + 20;
            string lastHit = null;
            while (true)
            {
                var page = Get<GameObject>(host, "loverDateMenu");
                var button = Find(page, name);
                if (button != null && button.IsInteractable() && TryPointerClick(button, out lastHit))
                {
                    yield return null;
                    yield break;
                }
                if (Time.realtimeSinceStartup > until)
                    throw new TimeoutException("Actual map pointer did not hit " + name + "; top hit=" + lastHit);
                yield return null;
            }
        }

        private static bool TryPointerClick(Button button, out string lastHit)
        {
            lastHit = null;
            if (EventSystem.current == null) throw new InvalidOperationException("The production EventSystem is absent.");
            var rect = (RectTransform)button.transform;
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            Canvas.ForceUpdateCanvases();
            // A screenshot pass may restore layers/depths. Rebuild the real
            //portrait input camera before GraphicRaycaster tests the button.
            canvas.worldCamera?.Render();
            foreach (var uv in new[] { new Vector2(.5f, .5f), new Vector2(.25f, .5f),
                new Vector2(.75f, .5f), new Vector2(.5f, .25f), new Vector2(.5f, .75f) })
            {
                var local = rect.rect.min + Vector2.Scale(rect.rect.size, uv);
                var pointer = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, rect.TransformPoint(local))
                };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, hits);
                lastHit = hits.Count == 0 ? "none" : hits[0].gameObject.name;
                if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<Button>() != button) continue;
                pointer.pointerCurrentRaycast = hits[0];
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
                return true;
            }
            return false;
        }

        private static void Need(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
        private static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, Private).GetValue(owner);
        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Private).SetValue(owner, value);
        private static object Call(object owner, string method, params object[] args)
        {
            var target = owner.GetType().GetMethod(method, Private);
            var parameters = target.GetParameters().Select((p, index) => index < args.Length ? args[index] : p.DefaultValue).ToArray();
            return target.Invoke(owner, parameters);
        }
    }
}
