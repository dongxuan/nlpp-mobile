using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using LovePlus.Models;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    // Real Home -> p900 -> date stage VMs -> return -> persistent save.
    // Only the initial completed-relationship/appointment is a fixture. No
    // stage selection, owner completion or result writes occur after entry.
    public static partial class LovePlusNaturalDateUiSmokeTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static LovePlus.Scenario.Editor.NativeNameVoiceSmokeTest.SceneNameBindingProbe phoneNameProbe;
        private static LovePlusLoverDateTextScope phoneTextScope;
        private static LovePlusDemoBootstrap demo;
        private static int fixtureGirl, fixtureSpot, fixtureFreeTimeMenu, fixtureDateType, fixtureFreeTimeMode, fixtureCharacterType, fixtureFeeling;
        private static int[] fixtureMedia;
        private const int FixtureGift = 464;
        private static bool requireRainyMap, rainyMapRead, rainyMapCommitted;
        private static int rainyMapChoice;
        private static readonly HashSet<ScenarioRuntime> observedRainyRuntimes = new HashSet<ScenarioRuntime>();
        private static readonly HashSet<uint> visibleMapModes = new HashSet<uint>();
        private static bool requestedMenuClicked, phoneAppointment, phoneAppointmentCompleted, telephoneOnly, phoneTimeArrowChecked;
        private static double phoneTimeHoldStarted;
        private static bool skipDateRoute, deferredDateRoute;
        private static DateTime deferredDate;
        private static ushort deferredDateIndex;
        private static string deferredDateSource;
        private static int deferredDateCurrentCount;
        private static bool skipCancellationHelpSeen, skipCancellationCompleted, skipCancellationDirect;
        private static bool requireSuccessfulKiss, successfulKissRecorded, successfulRenewalKiss;
        private static bool dialogueEyesOnly, dialogueEyesVerified;
        private static ushort initialKissTotal;
        private static readonly HashSet<ScenarioRuntime> observedKissRuntimes = new HashSet<ScenarioRuntime>();
        private static readonly List<object> kissEntryGates = new List<object>();
        private static readonly List<object> studioRestores = new List<object>();
        private static LovePlusOrdinaryScenePresentationState backedUpStudio;
        private static bool photographRoute, photographActionClicked, photographTaken, photographFinished;
        private static int photographActionStage;
        private static uint photographCountBefore;
        private static string photographPath;
        private static uint? fixtureSeed;
        private static string requiredFeeding;
        private static readonly int[] clickedGrades = new int[4];
        private static int[] fixtureGrades;
        private static DateTime invitationDate;
        private static DateTime fixtureAppointment, fixtureExecution;
        private static string output, previousRoot, failure, baselineLover, baselineState, diskBefore;
        private static bool previousStartup, previousOptionsEnabled, stopping, cancelled, calendarChecked;
        private static string calendarSnapshot;
        private static EnterPlayModeOptions previousOptions;
        private static System.Collections.IEnumerator freeTimeProof;
        private static int phase, lastFrame, abilityClicks, giftClicks, backgrounds, menus, pointerWaits;
        private static double deadline, nextUi, lastProgress;
        private static string lastStatus;
        private static LovePlusLoverDateSession activeDate;
        private static readonly List<object> stages = new List<object>();
        private static readonly List<object> completedKissStages = new List<object>();
        private static readonly List<object> meals = new List<object>();
        private static long foodPressedTicket;
        private static int foodPresses;
        private static int foodDragPhase, foodDrags;
        private static long foodDraggingTicket = -1;
        private static uint lastStage = uint.MaxValue;
        private static double stageEntered;
        private static readonly HashSet<string> dialogueCaptures = new HashSet<string>();
        private static GameObject portraitCameraHost;
        private static RenderTexture portraitTarget;
        // Physical pointer driver, shared algorithm with the ordinary stage
        // proof. It observes public gauge/cue and current animated collisions.
        private static int run = 2, lastKissState, regionIndex, nextRomanticLog, acceptedInputs, stageCount;
        private static int kissAttempts, kissChains, producedHearts;
        private static uint touchResult, romanticResult, kissResult;
        private static object currentOwner;
        private static bool held;
        private static double holdingSeconds, releaseSeconds, kissSeconds;
        private static float beforeGauge, beforeRemaining, probeGauge;
        private static Vector2 lastPoint;
        private static readonly Dictionary<byte, List<Vector2>> positions = new Dictionary<byte, List<Vector2>>();

        public static void RunTelephoneFromCommandLine()
        {
            telephoneOnly = true;
            RunFromCommandLine();
        }

        public static void RunFromCommandLine()
        {
            LovePlus.Scenario.Editor.ScenarioTouchSmokeTest.RunFromCommandLine();
            LovePlus.Scenario.Editor.LoverDateLunchBoxMapSmokeTest.RunFromCommandLine();
            LovePlus.Scenario.Editor.LoverFoodMenuSmokeTest.RunFromCommandLine();
            RunDateRoute(false);
        }

        public static void RunDialogueFromCommandLine() => RunDateRoute(true);

        static void RunDateRoute(bool dialogue)
        {
            LoverMonthlyAnniversaryUiSmokeTest.Reset();
            dateMotionProof = dialogue;
            checkStop = dialogue && Environment.GetCommandLineArgs().Contains("-dateStopSmoke");
            stopClicked = false;
            stopDeadline = 0;
            checkOpening = dialogue && Environment.GetCommandLineArgs().Contains("-dateOpeningSmoke");
            openingDeadline = 0;
            checkHomeChat = checkOpening || (dialogue && Environment.GetCommandLineArgs().Contains("-dateHomeChatSmoke"));
            homeChat = 0;
            dateBeat = 0;
            ResetObentoVisibility();
            ResetReportedDateUi();
            ResetPreparationUiProof();
            dialogueCaptures.Clear();
            foodPressedTicket = -1; foodPresses = 0;
            foodDraggingTicket = -1; foodDragPhase = foodDrags = 0;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("Natural date UI proof requires graphics; omit -nographics and -quit.");
            deferredDateRoute = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_DEFERRED") == "1";
            fixtureGirl = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_GIRL", 0, 0, 2);
            fixtureCharacterType = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_CHARACTER_TYPE", -1, -1, 3);
            fixtureFeeling = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_FEELING", 255, 0, 255);
            var gradesInput = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_GRADES");
            fixtureGrades = string.IsNullOrEmpty(gradesInput) ? null : gradesInput.Split(',').Select(value =>
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var grade) || grade < 0 || grade > 6)
                    throw new ArgumentException("LOVEPLUS_NATURAL_DATE_GRADES requires four grades0..6.");
                return grade;
            }).ToArray();
            Require(fixtureGrades == null || fixtureGrades.Length == 4, "Date preparation needs four actual ability choices.");
            Require(fixtureCharacterType < 0 || LovePlusFriendModeNativeRules.IsCharacterTypeAllowed((uint)fixtureGirl, fixtureCharacterType),
                "Requested personality is not an original legal type for this girl.");
            fixtureDateType = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_TYPE", 0, 0, 3);
            fixtureSpot = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_SPOT", 201, 0, ushort.MaxValue);
            fixtureFreeTimeMenu = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_FREE_TIME_MENU", -1, -1, 19);
            fixtureFreeTimeMode = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_FREE_TIME_MODE", -1, -1, 11);
            var mediaText = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_MEDIA");
            fixtureMedia = string.IsNullOrEmpty(mediaText) ? Array.Empty<int>() : mediaText.Split(',').Select(value =>
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var item) || item < 0 || item >= 36)
                    throw new ArgumentException("LOVEPLUS_NATURAL_DATE_MEDIA requires category1 IDs0..35 separated by commas.");
                return item;
            }).Distinct().ToArray();
            requestedMenuClicked = false;
            requireRainyMap = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_REQUIRE_RAINY_MAP") == "1";
            rainyMapChoice = -1;
            rainyMapRead = rainyMapCommitted = false;
            observedRainyRuntimes.Clear();
            visibleMapModes.Clear();
            requireSuccessfulKiss = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_REQUIRE_KISS") == "1";
            dialogueEyesOnly = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_DIALOGUE_EYES_ONLY") == "1";
            dialogueEyesVerified = false;
            successfulKissRecorded = successfulRenewalKiss = false; observedKissRuntimes.Clear(); kissEntryGates.Clear(); studioRestores.Clear(); backedUpStudio = null;
            ResetCacheConfirmationProof(); ResetDiaryCapacityProof();
            kissAttempts = kissChains = 0; completedKissStages.Clear();
            photographRoute = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_PHOTOGRAPHY") == "1";
            photographActionStage = ReadFixtureInteger("LOVEPLUS_NATURAL_DATE_PHOTOGRAPHY_STAGE", 14, 14, 27);
            if (photographActionStage != 14 && photographActionStage != 27)
                throw new ArgumentException("LOVEPLUS_NATURAL_DATE_PHOTOGRAPHY_STAGE requires 14 (outing) or 27 (home).");
            photographActionClicked = photographTaken = photographFinished = false;
            photographPath = null;
            fixtureSeed = null;
            var seedText = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_SEED");
            if (!string.IsNullOrEmpty(seedText))
            {
                if (!uint.TryParse(seedText, NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
                    throw new ArgumentException("LOVEPLUS_NATURAL_DATE_SEED requires an unsigned decimal seed.");
                fixtureSeed = seed;
            }
            requiredFeeding = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_FEEDING");
            if (!string.IsNullOrEmpty(requiredFeeding) && requiredFeeding != "her" && requiredFeeding != "me" &&
                requiredFeeding != "both" && requiredFeeding != "any")
                throw new ArgumentException("LOVEPLUS_NATURAL_DATE_FEEDING requires her, me, both or any.");
            ReadExtraPhoneInput();
            skipDateRoute = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_SKIP") == "1";
            ReadSkipMailInput();
            skipCancellationHelpSeen = skipCancellationCompleted = skipCancellationDirect = false;
            phoneAppointment = telephoneOnly || skipDateRoute || Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_FROM_PHONE") == "1" || IsExtraPhone;
            ReadContinuationInput();
            Require(!deferredDateRoute || (!phoneAppointment && continuationSave == null),
                "The diary Date proof prepares its own pending record and appointment.");
            Require(continuationSave == null || fixtureFeeling == 255,
                "A continued actual save cannot override its Feeling.");
            phoneNameProbe = null; phoneTextScope = null;
            if (phoneAppointment && fixtureDateType != 0)
                throw new ArgumentException("The phone appointment proof creates an ordinary date; special dates use their own fixture.");
            phoneAppointmentCompleted = phoneTimeArrowChecked = false;
            ResetAppointmentHelpProof();
            phoneTimeHoldStarted = 0;
            var dateInput = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_DATE");
            fixtureAppointment = dateMotionProof ? new DateTime(2026, 6, 14, 12, 0, 0) : DateTime.Now.Date.AddHours(12);
            if (!string.IsNullOrWhiteSpace(dateInput))
            {
                var formats = new[] { "yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss" };
                if (!DateTime.TryParseExact(dateInput, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out fixtureAppointment))
                    throw new ArgumentException("LOVEPLUS_NATURAL_DATE_DATE requires an ISO local date or date/time.");
                if (dateInput.Length == 10) fixtureAppointment = fixtureAppointment.AddHours(12);
            }
            if (fixtureDateType == 1) fixtureAppointment = fixtureAppointment.Date.AddHours(16);
            // Record1 is an evening appointment: the original Home owner
            // anchors it at18:00 and forbids the ordinary20-minute early window.
            if (fixtureDateType == 3) fixtureAppointment = fixtureAppointment.Date.AddHours(18);
            fixtureExecution = fixtureDateType == 3 ? fixtureAppointment : fixtureAppointment.AddMinutes(-10);
            ValidateSkipMailInput();
            output = Path.GetFullPath((dateMotionProof ? "Builds/tmp/date-talk/" : "build/natural-date-ui/") + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(output);
            previousRoot = Environment.GetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT");
            Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", Path.Combine(output, "saves"));
            previousStartup = LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests;
            LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests = false;
            previousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            previousOptions = EditorSettings.enterPlayModeOptions;
            EditorSceneManager.OpenScene("Assets/LovePlusDemo/Scenes/LovePlusDemo.unity");
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            phase = 0; lastFrame = -1; freeTimeProof = null; stopping = cancelled = calendarChecked = false; failure = null; demo = null;
            ResetHomeEvents();
            // Native room-event tracing uses a separate, optional extraction fixture.
            if (!dateMotionProof) ResetRoomEvents();
            stages.Clear(); meals.Clear(); positions.Clear(); currentOwner = null; held = false;
            abilityClicks = giftClicks = backgrounds = menus = pointerWaits = acceptedInputs = stageCount = 0;
            touchResult = romanticResult = kissResult = 0;
            AssetDatabase.DisallowAutoRefresh(); EditorApplication.LockReloadAssemblies();
            Application.logMessageReceived += OnLog;
            EditorApplication.playModeStateChanged += StateChanged;
            EditorApplication.isPlaying = true;
        }

        private static void StateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                deadline = EditorApplication.timeSinceStartup + 3600;
                lastProgress = EditorApplication.timeSinceStartup;
                EditorApplication.update += Tick;
            }
            else if (state == PlayModeStateChange.EnteredEditMode && stopping)
            {
                EditorApplication.playModeStateChanged -= StateChanged;
                Application.logMessageReceived -= OnLog;
                EditorApplication.UnlockReloadAssemblies(); AssetDatabase.AllowAutoRefresh();
                Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", previousRoot);
                LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests = previousStartup;
                EditorSettings.enterPlayModeOptionsEnabled = previousOptionsEnabled;
                EditorSettings.enterPlayModeOptions = previousOptions;
                RestoreNaturalDateQaEnvironment();
                LovePlusRecipeBankUiProbe.Flush(output);
                SaveReportedDateUiResult();
                File.WriteAllText(Path.Combine(output, "report.json"), JsonConvert.SerializeObject(new
                {
                    passed = failure == null, failure, phoneAppointment, phoneAppointmentCompleted, appointmentHelp = AppointmentHelpReport, skipDateRoute, skipCancellationHelpSeen, skipCancellationCompleted, skipCancellationDirect, extraDate = ExtraPhoneReport, fixtureGirl, fixtureCharacterType, fixtureFeeling, fixtureGrades, fixtureSpot, fixtureAppointment, fixtureExecution, fixtureDateType, fixtureFreeTimeMenu, fixtureFreeTimeMode, fixtureMedia, requestedMenuClicked, fixtureGift = FixtureGift, phase, cancelled, calendarChecked, abilityClicks, giftClicks,
                    requireSuccessfulKiss, successfulKissRecorded, successfulRenewalKiss, initialKissTotal, kissEntryGates, studioRestores, backgrounds, menus, pointerWaits, acceptedInputs, touchResult, romanticResult,
                    cacheConfirmationWaits, cacheConfirmationCount, qaProduct = naturalDateQaProduct,
                    projectSettingsRestored = naturalDateQaSettingsRestored,
                    kissResult, producedHearts, kissAttempts, kissChains, completedKissStages, stages, meals, foodPresses, foodDrags,
                    foodHerResults, foodMeResults,
                    legacyPointerSamples = LegacyInteractionUiDriver.PointerSamples,
                    legacyLastAcceptedPresses = LegacyInteractionUiDriver.AcceptedPresses,
                    legacyLastKissAttempts = LegacyInteractionUiDriver.ObservedKissAttempts,
                    legacyHeldSamples = LegacyInteractionUiDriver.HeldPointerSamples,
                    legacyHeldGestures = LegacyInteractionUiDriver.CompletedHeldGestures,
                    photographRoute, photographActionStage, photographActionClicked, photographTaken, photographFinished, photographPath, fixtureSeed, requiredFeeding,
                    monthlyAnniversary = LoverMonthlyAnniversaryUiSmokeTest.Report,
                    homeEvents = HomeEventReport,
                    skipMail = SkipMailReport,
                    requireRainyMap, rainyMapChoice, rainyMapRead, rainyMapCommitted, visibleMapModes,
                    roomEvents = roomEventCalls,
                    roomFoodCommands = roomFoodCommands,
                    feedingQueries,
                    dateEventGiftCommands = dateEventGiftCommands, diaryCapacity = DiaryCapacityReport,
                    deferredDiaryDate = deferredDateRoute ? deferredDate.ToString("yyyy-MM-dd") : null,
                    continuationSave, continuationSha256, continuedPhoneRejections, previousRinkoHairSelected, advancedObentoCommands,
                    advancedObentoExpectedMain, advancedObentoInitialRecords,
                    obentoVisibility = ObentoVisibilityReport,
                    scope = preparationUiOnly ? "Actual Home date entry, native135 ability input, pure preview/help/confirmation and following original968 gift UI only; no full-date or phone acceptance claim." :
                        (skipMailRoute ? "Explicit previously received RTM556 invitation fixture; actual visible shared-mail reply creates the Skip draft; " : phoneAppointment ? "Actual visible invitation creates appointment; " : "Explicit appointment fixture; ") +
                        (continuationSave == null ? "Completed relationship/Feeling" + fixtureFeeling + "/ability255 fixture; " : "Continued completed save, no Feeling/ability/inventory/RNG/qualification injection; ") +
                        (deferredDateRoute ? "explicit pending diary and incoming call; actual calendar and diary buttons, " : "actual date button, ") +
                        "original p900 and stage scripts, visible selection and physical model inputs, cancellation and complete-return save/reload."
                }, Formatting.Indented));
                Debug.Log((failure == null ? "LOVEPLUS_NATURAL_DATE_UI_OK: " : "LOVEPLUS_NATURAL_DATE_UI_FAILED: " + failure) + output);
                EditorApplication.Exit(failure == null ? 0 : 1);
            }
        }

        private static void Tick()
        {
            try
            {
                if (failure != null) throw new InvalidOperationException(failure);
                if (lastFrame == Time.frameCount) return;
                lastFrame = Time.frameCount;
                Require(EditorApplication.timeSinceStartup < deadline, "Natural date deadline exceeded: " + lastStatus);
                if (demo == null) demo = UnityEngine.Object.FindObjectOfType<LovePlusDemoBootstrap>();
                if (demo == null || !Get<bool>("demoInitialized")) return;
                LovePlusRecipeBankUiProbe.Observe(demo, output);
                var persistent = Get<LovePlusPersistentSession>("persistentSession");
                if (phase == 0)
                {
                    if (freeTimeProof == null) freeTimeProof = LovePlusFreeTimePanelSmokeTest.RunInPlayMode();
                    if (freeTimeProof.MoveNext()) return;
                    (freeTimeProof as IDisposable)?.Dispose(); freeTimeProof = null;
                    if (dateMotionProof)
                    {
                        persistent = new LovePlusPersistentSession(Get<LovePlusJsonSaveStore>("saveStore"),
                            "save03", localNowProvider: () => fixtureExecution);
                        Set("persistentSession", persistent);
                        Call("RecreateStoryModeSession");
                    }
                    Initialize(persistent); phase = skipDateRoute ? 24 : phoneAppointment ? 20 : 1; return;
                }
                var home = Get<GameObject>("loverHomeRoot");
                bool atHome = phase is 1 or 3 or 20 or 24 or 27 or 30;
                if ((atHome || phase == 4) && DriveHomeEvent()) return;
                // Original ringing stays on Home; leave it unanswered until
                // the manager's real timeout instead of clicking a fake popup.
                if (atHome && LovePlusLoverTelephoneManagerSession.For(persistent.ScenarioState).IsRinging) return;
                //The native room controls dispatch only after their collective
                //exit. Wait on that owner, rather than assuming click is entry.
                if (Get<LovePlusMyroomMenuTransition>("roomMenuTransition").IsPlaying) return;
                var roomHelp = Get<RectTransform>("roomHelp");
                if (roomHelp?.gameObject.activeInHierarchy == true)
                {
                    ClickVisibleChoice(roomHelp.GetComponentInChildren<LovePlusInformationDialog>().ConfirmButton);
                    return;
                }
                var menuTutorial = Get<Canvas>("canvas").GetComponentsInChildren<LovePlusInformationDialog>()
                    .FirstOrDefault(dialog => dialog.name.StartsWith("Tutorial Page ") &&
                        LovePlusLoverHomeUiSmokeTest.IsSchedulePhoneTutorial(dialog.transform));
                if (menuTutorial != null)
                {
                    ClickVisibleChoice(menuTutorial.ConfirmButton);
                    return;
                }
                if (phase >= 30 && phase <= 33) { DrivePhotoAlbum(); return; }
                if (phase >= 20 && phase <= 22) { DriveInvitation(persistent, home); return; }
                if (skipDateRoute && phase >= 24 && phase <= 27) { DriveSkipDateBoundary(persistent, home); return; }
                if (skipDateRoute && (phase is 28 or 29 or 34)) { DriveSkipCancellation(persistent); return; }
                if (phase is 10 or 11)
                {
                    Require(CalendarSnapshot(persistent) == calendarSnapshot, "Reading calendar/diary mutated saved progress.");
                    var root = Get<GameObject>("loverCalendarRoot");
                    Require(root != null && root.activeInHierarchy, "Calendar/diary navigation lost its visible panel.");
                    var calendar = root.GetComponentInChildren<LovePlusOriginalCalendarUi>();
                    var diary = root.GetComponentInChildren<LovePlusLoverDiaryView>();
                    Require(calendar != null && diary != null && diary.transform.Find("Diary slot 0") != null,
                        "The combined calendar did not show its diary cards.");
                    Capture("calendar-preflight-" + phase);
                    if (phase == 10)
                    {
                        var selected = calendar.SelectedDate;
                        var next = new DateTime(selected.Year, selected.Month, selected.Day == 1 ? 2 : 1);
                        var day = root.GetComponentsInChildren<Button>().Single(value =>
                            value.transform.parent.name == "Date " + next.ToString("yyyy-MM-dd"));
                        if (!ClickVisibleChoice(day)) return;
                        Require(calendar.SelectedDate == next && !ReferenceEquals(diary, root.GetComponentInChildren<LovePlusLoverDiaryView>()),
                            "Choosing another calendar day did not replace the embedded diary.");
                        phase = 11;
                    }
                    else
                    {
                        var back = root.GetComponentsInChildren<Button>().Single(value => value.name == "Back Button");
                        if (!ClickVisibleChoice(back)) return;
                        calendarChecked = true;
                        phase = 1;
                    }
                    return;
                }
                if (deferredDateRoute && (phase is 1 or 3))
                {
                    DriveDeferredDateEntry(persistent, home);
                    return;
                }
                var session = Get<LovePlusLoverDateSession>("loverDateSession");
                if (session != null && DriveFirstAbilityTutorial(persistent, session)) return;
                if (preparationUiOnly && session != null && DrivePreparationUiProof()) return;
                if (phase == 1 || phase == 3)
                {
                    if (skipDateRoute)
                    {
                        var skip = Get<LovePlusSkipSession>("skipSession");
                        Require(skip != null && skip.IsDateSlotLocked(skip.Plan.CurrentSlot), "Skip lost the booked action slot.");
                        if (ClickSkipDateButton("赴约")) phase = phase == 1 ? 2 : 4;
                        return;
                    }
                    if (home == null || !home.activeInHierarchy) return;
                    if (phase == 3 && IsExtraPhone) { VerifyExtraTicketHeld(persistent); extraTicketCancelVerified = true; }
                    if (phase == 1 && !calendarChecked && !preparationUiOnly)
                    {
                        calendarSnapshot = CalendarSnapshot(persistent);
                        if (LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Icon btn04")) phase = 10;
                        return;
                    }
                    Require(Get<int>("loverHomePrimaryChoice") == 4, "Real Home date action is unavailable for the appointment fixture.");
                    PrepareDiaryCapacityBeforeDateButton(persistent);
                    Capture(phase == 1 ? "home-before-cancel" : "home-before-full-date");
                    if (!LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Bar main_btn00")) return;
                    phase = preparationUiOnly ? 4 : phase == 1 ? 2 : 4;
                    return;
                }
                if (session == null)
                {
                    if (skipDateRoute && (Get<Image>("loverScheduleCover") != null ||
                        Get<GameObject>("normalResultRoot")?.activeInHierarchy == true)) return;
                    Require(activeDate != null, "Home date button did not create a DateSession. " + Get<Text>("loverHomeStatus")?.text);
                    if (phase == 2) throw new InvalidOperationException("Cancelled proof lost its date before clicking the visible exit.");
                    Require(activeDate.ReturnCompleted && activeDate.AtReturnBoundary, "Date returned Home before complete native return cleanup.");
                    if (skipDateRoute)
                    {
                        var skip = Get<LovePlusSkipSession>("skipSession");
                        Require(skip != null && skip.Appointments.Draft.Status == 6,
                            "Completed Skip Date lost its independent appointment.");
                        if (!skip.Plan.IsDayComplete)
                        {
                            Require(home?.activeInHierarchy != true,
                                "The confirmed plan stopped at Home after its DatePlay action.");
                            var nextRuntime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
                            if (nextRuntime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue)
                                Call("OnScenarioAdvance");
                            else if (nextRuntime?.PendingTicket?.Kind == ScenarioTicketKind.Choice)
                            {
                                var choice = Buttons().FirstOrDefault(value => value.name == "Scenario Choice 1");
                                if (choice != null) ClickVisibleChoice(choice);
                            }
                            return;
                        }
                        Require(skip.Plan.CurrentSlot == 4 && Enumerable.Range(0, 4).All(skip.Plan.Processed) &&
                            skip.Plan.Action(0).Category == 24 && activeDate.Archive == null && cancelled &&
                            abilityClicks >= 4 && !persistent.Progression.LoverMode.Appointments.HasDate &&
                            home?.activeInHierarchy == true,
                            "Skip Date return did not continue its confirmed plan or preserve its independent appointment.");
                        File.WriteAllText(Path.Combine(output, "skip-plan-date-result.json"), JsonConvert.SerializeObject(new
                        {
                            passed = true, currentSlot = skip.Plan.CurrentSlot,
                            completed = Enumerable.Range(0, 4).Select(skip.Plan.Processed).ToArray(),
                            appointmentStatus = skip.Appointments.Draft.Status,
                            cancelledAndReentered = cancelled, atSaveBoundary = persistent.CanSave
                        }, Formatting.Indented));
                        Capture("skip-date-return");
                        phase = 26; return;
                    }
                    Require(home != null && home.activeInHierarchy && persistent.CanSave, "Completed date did not return to visible Home/save boundary.");
                    Require(cancelled && (abilityClicks >= 4 || fixtureDateType == 3) && (continuationSave != null || giftClicks > 0) && activeDate.CompletedStages > 1,
                        "Natural date skipped required preparation/cancellation coverage.");
                    Require(backgrounds + menus > 0, "Natural route never presented an actual free-time input task.");
                    Require(fixtureFreeTimeMenu < 0 || requestedMenuClicked, "Requested actual free-time menu was never available on this route.");
                    var inventory = persistent.Progression.LoverMode.Inventory;
                    Require(continuationSave != null || inventory.TryReadSecondaryOwned(FixtureGift, out var given) && given &&
                        inventory.TryReadGivenDate(FixtureGift, out var givenAt) && givenAt.HasValue,
                        "Selected gift never reached the original sendPresent ownership/date boundary.");
                    if (requireRainyMap)
                        Require(rainyMapChoice >= 0 && rainyMapRead && rainyMapCommitted && activeDate.Date.Stage == 39,
                            "Rainy date did not complete the visible replacement, native818/840 and stage39.");
                    if (deferredDateRoute) VerifyDeferredDateReturn(persistent);
                    Require(!dateMotionProof || dateBeat == 3, "No two-beat date conversation on this route.");
                    Require(!checkHomeChat || homeChat == 2, "No home free-time chat on this route.");
                    Require(!checkStop || stopClicked, "No genuine next-stop answer on this route.");
                    VerifyReturnedDiaryCapacity(persistent);
                    var after = JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(persistent.Progression,
                        persistent.ScenarioState, persistent.Revision, DateTimeOffset.UnixEpoch, persistent.StoryMode));
                    File.WriteAllText(Path.Combine(output, "completed-before-reload.json"), after);
                    Require(persistent.TryLoad(), "Completed native date did not write a reloadable save.");
                    var disk = LovePlusSaveCodec.Capture(persistent.Progression,
                        persistent.ScenarioState, persistent.Revision, DateTimeOffset.UnixEpoch, persistent.StoryMode);
                    if (dateMotionProof && after != JsonConvert.SerializeObject(disk))
                        VerifyDateHomeWeather(disk, persistent);
                    Require(after == JsonConvert.SerializeObject(disk), "Natural date owner or archive values changed after disk reload.");
                    VerifyAdvancedObentoReturn(persistent);
                    VerifyExtraTicketReturn(persistent);
                    VerifyObentoVisibilityReturn();
                    if (deferredDateRoute) VerifyDeferredDateReturn(persistent);
                    VerifyReloadedDiaryCapacity(persistent);
                    LoverMonthlyAnniversaryUiSmokeTest.VerifyReturned(persistent.ScenarioState, persistent.Progression.LoverMode);
                    if (!string.IsNullOrEmpty(requiredFeeding))
                        Require(requiredFeeding == "her" ? foodPresses > 0 && foodHerResults > 0 :
                            requiredFeeding == "me" ? foodDrags > 0 && foodMeResults > 0 :
                            requiredFeeding == "both" ? foodPresses > 0 && foodHerResults > 0 && foodDrags > 0 && foodMeResults > 0 :
                            foodPresses > 0 && foodHerResults > 0 || foodDrags > 0 && foodMeResults > 0,
                            "Requested natural feeding was not triggered and completed by actual pointer input.");
                    // Renewal publishes attempt totals; the legacy D6 owner
                    // publishes the outcome bit. Do not require a legacy bit
                    // from Renewal's independent completion contract.
                    successfulKissRecorded = successfulRenewalKiss && kissAttempts > 0 &&
                        LovePlusRenewalKissStatistics.TryReadTotal(persistent.ScenarioState, out var finalKissTotal) &&
                        finalKissTotal >= initialKissTotal + kissAttempts ||
                        LegacyInteractionUiDriver.ObservedKissAttempts > 0 &&
                        (new LovePlusLoverKissOutcomeHistory(persistent.ScenarioState).KnownSuffix & 1) != 0;
                    if (requireSuccessfulKiss)
                        Require(successfulKissRecorded && (kissAttempts > 0 || LegacyInteractionUiDriver.ObservedKissAttempts > 0),
                            "Natural successful kiss not completed: actual attempts=" + kissAttempts +
                            ", legacy=" + LegacyInteractionUiDriver.ObservedKissAttempts + ", successHistory=" + successfulKissRecorded +
                            ". Inspect kissEntryGates; an ended zero-kiss branch is not success.");
                    if (Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_REQUIRE_CACHE_CONFIRMATION") == "1")
                        Require(cacheConfirmationCount > 0, "The requested route did not confirm any naturally restored cached dialogue.");
                    Capture("returned-and-reloaded");
                    if (photographRoute)
                    {
                        Require(photographActionClicked && photographTaken && photographFinished,
                            "Photography route did not complete its actual action, shutter and finish buttons.");
                        Require(new LovePlusCameraWork(persistent.ScenarioState).ReadOriginalField(0x34) == photographCountBefore + 1,
                            "Completed photograph count was lost or duplicated on date publication/reload.");
                        phase = 30; return;
                    }
                    Finish(); return;
                }
                if (!ReferenceEquals(activeDate, session))
                {
                    Require(session.Entry.ExecutedAt == (skipDateRoute ? fixtureAppointment : fixtureExecution),
                        "Date entry ignored its captured clock.");
                    if (deferredDateRoute)
                    {
                        var telephone = new LovePlusLoverDateParentReturn(session.State);
                        Require(!session.Entry.IsSkip && !session.Date.IsReplay && session.Entry.ScheduledAt == fixtureAppointment &&
                            telephone.TryReadRecentCall(out var priority, out _) && priority == 6 &&
                            telephone.TryReadFlag(41, out var dateFinished) && !dateFinished,
                            "Diary date did not close the call on its private state before finishing.");
                        deferredDateCurrentCount = persistent.StoryMode.LoverDiary.CaptureCurrentSnapshot().archive_summary_indices.Length;
                    }
                    VerifyExtraTicketEntry(session);
                    if (requireRainyMap)
                    {
                        var weather = session.State.NativeWeather.date.Weather;
                        Require(weather == 2u && LovePlusLoverDateDestinationRules.NeedsChangeWithoutMapOverrides(
                            weather, session.Date.MainMap, fixtureExecution.Month, fixtureAppointment.Hour, null),
                            "Fixture did not naturally select rain and an unsuitable original destination. Weather=" + weather);
                    }
                    activeDate = session; lastStage = uint.MaxValue;
                    Require(LovePlusRenewalKissStatistics.TryReadTotal(persistent.ScenarioState, out initialKissTotal),
                        "New-game fixture lacks its actual initial kiss statistics.");
                    Array.Clear(clickedGrades, 0, clickedGrades.Length);
                    baselineLover = JsonConvert.SerializeObject(persistent.Progression.LoverMode.CaptureSnapshot());
                    baselineState = JsonConvert.SerializeObject(persistent.ScenarioState.CaptureSnapshot());
                    diskBefore = ReadDisk();
                    File.WriteAllText(Path.Combine(output, "entry-" + phase + ".json"), JsonConvert.SerializeObject(Get<LovePlusSaveDocument>("loverDateBaseline"), Formatting.Indented));
                }
                ObserveDiaryCapacityDate(persistent, session);
                if (!session.ReturnCompleted)
                {
                    Require(JsonConvert.SerializeObject(persistent.Progression.LoverMode.CaptureSnapshot()) == baselineLover,
                        "In-progress date mutated the persistent Lover owner.");
                    Require(JsonConvert.SerializeObject(persistent.ScenarioState.CaptureSnapshot()) == baselineState,
                        "In-progress date mutated the persistent scenario owner.");
                    Require(ReadDisk() == diskBefore, "In-progress date changed its saved checkpoint.");
                }
                if (session.Date.Stage != lastStage)
                {
                    lastStage = session.Date.Stage; lastProgress = EditorApplication.timeSinceStartup;
                    stageEntered = lastProgress;
                    stages.Add(new { phase, stage = lastStage, completed = session.CompletedStages });
                    Debug.Log("LOVEPLUS_NATURAL_DATE_STAGE: phase=" + phase + " stage=" + lastStage);
                    Capture("phase-" + phase + "-date-stage-" + lastStage);
                }
                var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
                LoverMonthlyAnniversaryUiSmokeTest.Observe(runtime, session, phase, Capture);
                if (!dateMotionProof) ObserveRoomEvents(runtime, session);
                if (requireRainyMap && runtime != null && observedRainyRuntimes.Add(runtime))
                    runtime.NativeCommandExecuted += (context, result) =>
                    {
                        if (rainyMapChoice < 0) return;
                        if (context.Operation.function_id == 818 && result.ReturnValue == (uint)rainyMapChoice)
                            rainyMapRead = true;
                        if (context.Operation.function_id == 840 && context.Arguments.Count > 0 &&
                            context.RequireLastArgument() == (uint)rainyMapChoice && session.Date.MainMap == rainyMapChoice)
                            rainyMapCommitted = true;
                    };
                if (requireSuccessfulKiss && runtime != null && observedKissRuntimes.Add(runtime))
                    runtime.NativeCommandExecuted += (context, result) =>
                    {
                        var id = context.Operation.function_id;
                        var studio = Get<LovePlusOrdinaryScenePresentationState>("ordinaryScenePresentation");
                        if (id == 516)
                        {
                            Require(studio != null && studio.HasBackup, "Real516 did not capture its studio owner.");
                            backedUpStudio = studio;
                        }
                        if (id == 517 && ReferenceEquals(backedUpStudio, studio))
                        {
                            var cache = Get<UnityScenarioPresentationSink>("scenarioPresentation").DialogueCache;
                            Require(cache != null && cache.Enabled, "Real517 did not enable the scene dialogue cache.");
                            if (cache.Ready && LovePlusOrdinaryDialogueCache.ShouldReplay(context.Arguments))
                                Require(cache.ReplayCount > 0 && cache.ReplayWaitPending,
                                    "Real517 lost its cached dialogue replay or pending confirmation.");
                            Require(!studio.HasBackup && studio.CameraSelector == studio.SavedCameraSelector &&
                                studio.MotionSelector == unchecked((short)studio.SavedMotionSelector),
                                "Real517 did not consume and restore the original selectors.");
                            Require(Get<LovePlusCameraPresentationController>("cameraPresentation").CurrentSelector ==
                                unchecked((uint)studio.SavedCameraSelector), "Real517 did not reach the camera host.");
                            for (var index = 0; index < 4; index++)
                                Require(studio.GetMode(index) == studio.GetSavedMode(index) &&
                                    studio.GetFlag(index) == studio.GetSavedFlag(index), "Real517 lost a studio mode.");
                            studioRestores.Add(new { stage = session.Date.Stage, camera = studio.CameraSelector,
                                motion = studio.MotionSelector, duration = LovePlusOrdinaryScenePresentationState.RestoreDuration(context.Arguments),
                                dialogueRecord = cache.RecordId, dialogueReplays = cache.ReplayCount,
                                dialogueWaitPending = cache.ReplayWaitPending });
                            backedUpStudio = null;
                        }
                        if ((id == 241 || id == 796 || id == 228 || id == 242 || id == 243) && kissEntryGates.Count < 300)
                            kissEntryGates.Add(new { stage = session.Date.Stage, id,
                                arguments = context.Arguments.ToArray(), result = result.ReturnValue });
                        ObserveCacheConfirmation(context, result);
                    };
                CaptureCacheConfirmation(runtime);
                Require(runtime?.Status != ScenarioRuntimeStatus.Faulted, runtime?.Error?.ToString() ?? "Native date VM faulted.");
                if (ObserveObentoVisibility(runtime, session)) return;
                if (session.FoodMenu?.PendingTicket != null)
                    Require(runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                        runtime.RegisteredAsyncCommands.Contains(816u) &&
                        Get<ScenarioAllPresentationBarrier>("allPresentationBarrier").OwnsScopedWait(runtime, runtime.PendingTicket),
                        "Food menu is visible but native816 is no longer waiting for confirmation.");
                if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue &&
                    EditorApplication.timeSinceStartup - stageEntered > .5)
                {
                    var captureKey = "phase-" + phase + "-date-stage-" + lastStage + "-dialogue";
                    if (lastStage >= 7 && lastStage <= 9)
                    {
                        var diningBackground = Get<LovePlusBackgroundPresentationController>("backgroundPresentation");
                        Require(diningBackground != null && diningBackground.CurrentScriptBackground >= 0,
                            "Dining dialogue lost its original background; dining and main map owners must remain separate.");
                    }
                    if (dialogueCaptures.Add(captureKey)) Capture(captureKey);
                }
                var status = lastStage + ":" + runtime?.Status + ":" + runtime?.PendingTicket?.Kind + ":" + runtime?.PendingTicket?.Label;
                if (lastStatus != status) { lastStatus = status; lastProgress = EditorApplication.timeSinceStartup; }
                if (EditorApplication.timeSinceStartup - lastProgress >= 240)
                    throw new InvalidOperationException("Date made no observable progress: " + status +
                        ", route=" + runtime?.CurrentScenarioObject?.route?.Key.ToString("x16") +
                        ", block=" + runtime?.CurrentBlockLabel + ", ticket=" + runtime?.PendingTicket +
                        ", registered=[" + string.Join(",", runtime?.RegisteredAsyncCommands ?? Array.Empty<uint>()) + "]");
                if (phase == 2 && session.Preparation.AbilitySelected)
                {
                    Require(Get<GameObject>("loverDateExit")?.GetComponentsInChildren<Button>().Length == 0,
                        "The original date still exposes a debug cancellation button.");
                    Capture("prepared-before-host-cancel");
                    // Test host retirement/rollback without exposing a debug
                    // control that does not exist in the original date UI.
                    if (session.Entry.IsSkip) Call("FinishSkipDatePage", "QA host retirement", false);
                    else Call("ReturnFromUnfinishedLoverDate", "QA host retirement");
                    Require(Get<LovePlusLoverDateSession>("loverDateSession") == null && !session.ReturnCompleted,
                        "Visible cancellation retained or published the incomplete date.");
                    Require(JsonConvert.SerializeObject(persistent.Progression.LoverMode.CaptureSnapshot()) == baselineLover,
                        "Date cancellation changed Lover progress or its appointment.");
                    if (deferredDateRoute)
                    {
                        Require(Get<GameObject>("loverCalendarRoot")?.name == "Lover Diary Archives" &&
                            DeferredDateSource(persistent) == deferredDateSource &&
                            persistent.StoryMode.LoverDiary.CaptureCurrentSnapshot().archive_summary_indices.Length == deferredDateCurrentCount &&
                            LovePlusLoverTelephoneManagerSession.For(persistent.ScenarioState).IncomingKind == 24 &&
                            new LovePlusLoverDateParentReturn(persistent.ScenarioState).TryReadRecentCall(out var priority, out _) && priority == 0,
                            "Diary date cancellation changed the old entry or published the missed call.");
                    }
                    VerifyCancelledDiaryCapacity(persistent);
                    cancelled = true; activeDate = null; phase = 3; return;
                }
                if (LegacyInteractionUiDriver.TryDrive(demo))
                {
                    lastProgress = EditorApplication.timeSinceStartup;
                    if (LegacyInteractionUiDriver.AcceptedPresses > 0 && dialogueCaptures.Add("legacy-interaction-input"))
                        Capture("legacy-interaction-input");
                }
                if ((dialogueEyesOnly || requireSuccessfulKiss && !successfulRenewalKiss || NeedsNaturalFeeding) && DriveOrdinaryDialogue())
                { lastProgress = EditorApplication.timeSinceStartup; return; }
                var owner = Get<LovePlusLoverSkinshipHost>("loverRenewalHost");
                var input = Get<UnityRenewalSkinshipInput>("loverRenewalInput");
                ObserveInteractionProgress(runtime, owner, input);
                if (owner != null && input != null && input.Active)
                {
                    Require(!owner.Tutorial, "Natural date entered the first-time tutorial owner.");
                    // Select the same editor input ownership used by the ordinary
                    // interaction harness before feeding the first sample.
                    input.SetEditorSamples(true);
                    DriveInput(owner, input); lastProgress = EditorApplication.timeSinceStartup;
                }
                if (EditorApplication.timeSinceStartup < nextUi) return;
                nextUi = EditorApplication.timeSinceStartup + .15;
                //Registered555 uses the host's shared ticket, so the old
                //food-input label alone no longer identifies its live input.
                var foodWait = runtime?.PendingTicket;
                var ownsFoodWait = foodWait != null &&
                    (foodWait.Label?.StartsWith("food-input", StringComparison.Ordinal) == true ||
                     runtime.RegisteredAsyncCommands.Contains(555u) &&
                     Get<ScenarioAllPresentationBarrier>("allPresentationBarrier").OwnsScopedWait(runtime, foodWait));
                if (ownsFoodWait && session.FoodInput?.Input?.FromMe == true)
                {
                    var surface = Get<LovePlusFoodPointerSurface>("loverFoodPointer");
                    if (surface == null || !surface.gameObject.activeInHierarchy) return;
                    if (foodDraggingTicket != runtime.PendingTicket.Id)
                    { foodDraggingTicket = runtime.PendingTicket.Id; foodDragPhase = 0; }
                    if (foodDragPhase < 3)
                    {
                        var rect = (RectTransform)surface.transform;
                        var canvas = Get<Canvas>("canvas");
                        var local = rect.rect.center + (foodDragPhase == 0 ? Vector2.zero : new Vector2(rect.rect.width * .05f, 0));
                        var position = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, rect.TransformPoint(local));
                        var pointer = new PointerEventData(EventSystem.current) { position = position, button = PointerEventData.InputButton.Left };
                        if (foodDragPhase == 0)
                        {
                            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(pointer, hits);
                            Require(hits.Count > 0 && hits[0].gameObject == surface.gameObject, "Food drag surface is obstructed.");
                            ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                        }
                        else if (foodDragPhase == 1) ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.dragHandler);
                        else { ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.pointerUpHandler); foodDrags++; Capture("food-from-me-" + foodDrags); }
                        foodDragPhase++; return;
                    }
                }
                if (ownsFoodWait && session.FoodInput?.Input?.FromHer == true &&
                    foodPressedTicket != runtime.PendingTicket.Id)
                {
                    var surface = Get<LovePlusFoodPointerSurface>("loverFoodPointer");
                    if (surface == null || !surface.gameObject.activeInHierarchy) return;
                    var canvas = Get<Canvas>("canvas");
                    var position = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, surface.transform.position);
                    var pointer = new PointerEventData(EventSystem.current) { position = position, button = PointerEventData.InputButton.Left };
                    var hits = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(pointer, hits);
                    Require(hits.Count > 0 && hits[0].gameObject == surface.gameObject, "Food touch surface is obstructed.");
                    ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                    foodPressedTicket = runtime.PendingTicket.Id; foodPresses++;
                    Capture("food-from-her-" + foodPresses);
                    return;
                }
                if (photographRoute && DrivePhotograph()) return;
                if (ClickSelection()) return;
                var freeTime = Get<LovePlusLoverFreeTimePanel>("loverDateFreeTimePanel");
                if (freeTime?.Root?.activeInHierarchy == true)
                {
                    if (CheckDateDialogue(freeTime)) return;
                    // The driver can acknowledge this panel in its first
                    // visible tick. Capture its real Next action before that
                    // click, rather than relying on an earlier stage capture.
                    var freeTimeCapture = "free-time-next-stage-" + session.Date.Stage;
                    if (reportedDateUi && dialogueCaptures.Add(freeTimeCapture))
                    {
                        VerifyReportedDateVisibleUi();
                        Capture(freeTimeCapture);
                    }
                    if (photographRoute && !photographActionClicked && session.Date.Stage == photographActionStage &&
                        Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime")?.Request?.Mode == (photographActionStage == 14 ? 4 : 8))
                    {
                        var action = freeTime.Root.GetComponentsInChildren<Button>().FirstOrDefault(value =>
                            value.name == "Free Time Action" && value.IsInteractable());
                        if (action != null)
                        {
                            if (ClickVisibleChoice(action)) { photographActionClicked = true; menus++; }
                            return;
                        }
                    }
                    // Explicit route variation selects only a real enabled menu.
                    // Default route acknowledges normal background feedback.
                    var requested = fixtureFreeTimeMenu >= 0 && !requestedMenuClicked &&
                        (fixtureFreeTimeMode < 0 || Get<LovePlusLoverFreeTimeSession>("loverDateFreeTime")?.Request?.Mode == fixtureFreeTimeMode) ?
                        freeTime.Root.GetComponentsInChildren<Button>().FirstOrDefault(value =>
                            value.name == "Free Time Menu " + fixtureFreeTimeMenu && value.IsInteractable()) : null;
                    if (requested != null)
                    {
                        if (ClickVisibleChoice(requested)) { menus++; requestedMenuClicked = true; }
                        return;
                    }
                    var background = freeTime.Root.GetComponentsInChildren<Button>()
                        .FirstOrDefault(value => value.name == "Free Time Next" && value.IsInteractable());
                    if (background != null)
                    {
                        if (ClickVisibleChoice(background)) backgrounds++;
                    }
                    else
                    {
                        var menu = freeTime.Root.GetComponentsInChildren<Button>().FirstOrDefault(value => value.IsInteractable());
                        Require(menu != null, "Visible free-time task has no permitted user action.");
                        if (ClickVisibleChoice(menu)) menus++;
                    }
                    return;
                }
                var sceneTouch = Get<UnityScenarioTouchSink>("touchPresentation");
                if (runtime?.PendingTicket != null && (runtime.PendingTicket.Kind == ScenarioTicketKind.Touch ||
                    runtime.PendingTicket.Kind == ScenarioTicketKind.AllPresentation && sceneTouch?.HasPendingTouch == true) &&
                    !ReferenceEquals(runtime.PendingTicket, owner?.ResultTicket))
                {
                    if (ScenarioTouchUiDriver.TryPressBody(sceneTouch)) pointerWaits++;
                    return;
                }
                if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue) Call("OnScenarioAdvance");
                else if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Choice)
                {
                    // The two retail versions of Rinko's hairstyle question
                    // both take the lower-scoring branch on the second option.
                    var route = runtime.CurrentScenarioObject?.route?.Key;
                    var previousHair = preferPreviousRinkoHair && lastStage == 2 &&
                        (route == 0x0b005d0005010000UL || route == 0x0b00070005010000UL);
                    var name = previousHair ? "Scenario Choice 2" : "Scenario Choice 1";
                    var choice = Buttons().FirstOrDefault(value => value.name == name);
                    if (choice != null && ClickVisibleChoice(choice) && previousHair)
                        previousRinkoHairSelected = true;
                }
            }
            catch (Exception error)
            {
                if (failure == null) failure = error.ToString();
                // Persist the initiating error before exiting Play. Unity may
                // emit secondary shutdown errors while scene objects unload.
                File.WriteAllText(Path.Combine(output, "first-failure.txt"), failure);
                Debug.LogError("LOVEPLUS_NATURAL_DATE_FIRST_FAILURE: " + failure);
                Finish();
            }
        }

        private static bool DrivePhotograph()
        {
            var shutter = Buttons().FirstOrDefault(value => value.name == "Photography Shutter");
            if (shutter == null) return false;
            var owner = Get<LovePlusPhotographySession>("loverPhotography");
            Require(owner != null && owner.IsReady, "Visible shutter lacks its ready original photo task.");
            lastProgress = EditorApplication.timeSinceStartup;
            if (!photographTaken)
            {
                var actor = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession").ActiveVisual.transform;
                var camera = Get<Camera>("worldCamera");
                var handMeshLongestEdge = VerifyPhotographyHands(actor);
                float[] Position(Vector3 value) => new[] { value.x, value.y, value.z };
                float[] Rotation(Quaternion value) => new[] { value.x, value.y, value.z, value.w };
                File.WriteAllText(Path.Combine(output, "photography-native-pose.json"), JsonConvert.SerializeObject(new
                {
                    owner.Girl, owner.Pose, owner.Difficulty, owner.InitialMotion, owner.Framing, handMeshLongestEdge,
                    actorLocalPosition = Position(actor.localPosition), actorWorldPosition = Position(actor.position),
                    actorLocalRotation = Rotation(actor.localRotation), actorWorldRotation = Rotation(actor.rotation),
                    cameraPosition = Position(camera.transform.position), cameraRotation = Rotation(camera.transform.rotation),
                    camera.fieldOfView, camera.aspect
                }, Formatting.Indented));
                Capture("photography-before-shutter");
                var before = owner.CompletedPhotographs;
                if (!ClickVisibleChoice(shutter)) return true;
                Require(owner.CompletedPhotographs == before + 1, "Visible shutter failed to save its actual photograph.");
                var album = new LovePlusPhotoAlbum(Path.Combine(Get<string>("gallerySaveRoot"), "photographs"));
                var entries = album.Read();
                Require(entries.Count == 1 && entries[0].IsAvailable, "Shutter did not publish exactly one readable photo.");
                photographPath = entries[0].ImagePath;
                var pixels = new Texture2D(2, 2);
                try
                {
                    Require(pixels.LoadImage(File.ReadAllBytes(photographPath)), "Captured PNG cannot decode.");
                    var record = entries[0].Record;
                    Require(pixels.width == record.width && pixels.height == record.height && record.girl == fixtureGirl,
                        "Captured image dimensions or heroine metadata differ from actual task.");
                    Require(pixels.GetPixels32().Select(value => (value.r << 16) | (value.g << 8) | value.b).Distinct().Take(64).Count() == 64,
                        "Photograph is blank or missing rendered scene content.");
                }
                finally { UnityEngine.Object.Destroy(pixels); }
                photographTaken = true; Capture("photography-after-shutter"); return true;
            }
            if (!photographFinished)
            {
                var finish = Buttons().Single(value => value.name == "Photography Finish");
                if (ClickVisibleChoice(finish)) photographFinished = true;
            }
            return true;
        }

        private static float? VerifyPhotographyHands(Transform actor)
        {
            var hands = actor.GetComponentsInChildren<SkinnedMeshRenderer>()
                .FirstOrDefault(renderer => renderer.enabled &&
                    LovePlusModelDiagnosticsBuilder.RoleFor(renderer.transform) == "hands");
            if (hands == null) return null;

            var baked = new Mesh();
            try
            {
                hands.BakeMesh(baked);
                var vertices = baked.vertices;
                var longest = 0f;
                for (var submesh = 0; submesh < baked.subMeshCount; submesh++)
                {
                    var indices = baked.GetIndices(submesh);
                    for (var index = 0; index < indices.Length; index += 3)
                    for (var corner = 0; corner < 3; corner++)
                        longest = Mathf.Max(longest, Vector3.Distance(vertices[indices[index + corner]],
                            vertices[indices[index + (corner + 1) % 3]]));
                }
                Require(longest > 0f && longest < .10f,
                    $"The active photography hand mesh stretched to {longest:F4} m.");
                return longest;
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
        }

        private static void DrivePhotoAlbum()
        {
            if (EditorApplication.timeSinceStartup < nextUi) return;
            nextUi = EditorApplication.timeSinceStartup + .2;
            if (phase == 30)
            {
                var home = Get<GameObject>("loverHomeRoot");
                if (home == null || !home.activeInHierarchy) return;
                // The current original room UI has a dedicated album icon.
                // Consume real Home events first, then use its actual hit target.
                if (LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Icon btn10")) phase = 33;
                return;
            }
            var album = Get<GameObject>("loverInventoryRoot");
            Require(album != null && album.name == "Photo Album" && album.activeInHierarchy,
                "Actual inventory navigation did not open Photo Album.");
            Require(album.GetComponentsInChildren<RawImage>().Any(value => value.texture != null),
                "Album does not display its saved photograph after disk reload.");
            Capture("photo-album-after-return-reload"); Finish();
        }

        private static void Initialize(LovePlusPersistentSession persistent)
        {
            portraitTarget = new RenderTexture(720, 1592, 24);
            portraitCameraHost = new GameObject("Natural Date Portrait Input", typeof(Camera));
            var camera = portraitCameraHost.GetComponent<Camera>(); camera.enabled = false; camera.targetTexture = portraitTarget;
            camera.transform.position = new Vector3(0, 0, -10);
            var canvas = Get<Canvas>("canvas"); canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera; canvas.planeDistance = 1;
            Call("StopOriginalScenario", true);
            typeof(LovePlusDemoBootstrap).GetField("loverEditorClock", Private)
                .SetValue(demo, new Func<DateTime>(() => fixtureExecution));
            if (continuationSave != null)
            {
                InitializeContinuation(persistent);
                Call("StartOrContinueStory", true, true);
                return;
            }
            persistent.StartNewGame(); persistent.Progression.OpeningProfile.SetRoomStyle(1);
            photographCountBefore = new LovePlusCameraWork(persistent.ScenarioState).ReadOriginalField(0x34);
            persistent.StoryMode.BeginOpening(); persistent.StoryMode.CompleteOpening();
            if (fixtureCharacterType >= 0) persistent.Progression.Relationship((uint)fixtureGirl).SetCharacterType(fixtureCharacterType);
            persistent.Progression.FriendMode.Complete(fixtureGirl);
            persistent.Progression.LoverMode.CompleteConfession(fixtureGirl, persistent.Progression.Relationship((uint)fixtureGirl), persistent.Progression.Calendar.OriginalDate);
            // Same new-relationship owners as ScheduleRuntime confession
            //settlement. These start at zero; no successful input is seeded.
            LovePlusLoverActivityStatistics.InitializeNewRelationship(persistent.ScenarioState);
            LovePlusRenewalRomanticStatistics.InitializeNewRelationship(persistent.ScenarioState, fixtureGirl);
            persistent.StoryMode.CompleteFriendMode();
            if (checkStop)
            {
                // New relationships don't know the cinema. Seed only the disposable
                // pre-date map, through the same experience owner as a previous outing.
                LovePlusFriendSpotHistory.ApplyVisitExperience(persistent.ScenarioState, 3, 5, true);
                Require(LovePlusFriendSpotHistory.ReadLevel(persistent.ScenarioState, 3) > 0, "Unknown fixture cinema.");
            }
            persistent.ScenarioState.WriteBitFlag(LovePlusLoverHomeInterruptResolver.TutorialStartedFlag, 1); LovePlusLoverHomeInterruptResolver.MarkInitialFirstDateSeen(persistent.ScenarioState);
            new LovePlusStoryModeSession(persistent.Progression, persistent.ScenarioState, persistent.StoryMode,
                LovePlusStoryModeDemoContent.Create()).InitializeLoverHome(observedTime: fixtureExecution);
            persistent.Progression.LoverMode.ApplyClockFeeling(fixtureFeeling);
            // Explicit initial category1 ownership, saved before the date.
            // Player-room permissions still come from the original inventory
            // reader; all menu, DVD selection and playback inputs run normally.
            var mediaStock = new LovePlusLoverSharedStock(persistent.ScenarioState, persistent.Progression.LoverMode.Inventory);
            foreach (var media in fixtureMedia) mediaStock.Acquire(1, media, fixtureExecution);
            if (fixtureFreeTimeMenu >= 12 && fixtureFreeTimeMenu <= 17) persistent.Progression.LoverMode.AddFriendshipDelta(10000);
            if (fixtureFreeTimeMenu == 14) Array.Fill(persistent.Progression.LoverMode.Inventory.secondaryOwned, true);
            // Explicit legal owned-gift fixture; p900 itself decides whether
            // native997 opens the real968 selector. No gift is injected after entry.
            persistent.Progression.LoverMode.Inventory.RecordPurchase(FixtureGift,
                fixtureAppointment.Year, fixtureAppointment.Month, fixtureAppointment.Day);
            for (var axis = 0; axis < 4; axis++) new LovePlusPlayerAbilityState(persistent.ScenarioState).Set(axis, 255);
            var appointment = persistent.Progression.LoverMode.Appointments;
            if (!phoneAppointment)
            {
                appointment.BeginDraft(fixtureDateType == 3 ? 1 : 0); appointment.SelectDate(fixtureAppointment);
                appointment.SelectSpot((ushort)fixtureSpot); appointment.CommitDraft(fixtureDateType == 1 || fixtureDateType == 2);
            }
            if (deferredDateRoute)
            {
                deferredDate = fixtureExecution.Date.AddDays(-1);
                var diary = persistent.StoryMode.LoverDiary;
                var source = diary.GetOrCreate(deferredDate);
                var context = LovePlusLoverDiaryContextSnapshot.Capture(persistent.StoryMode.Profile,
                    persistent.Progression, persistent.ScenarioState);
                deferredDateIndex = source.RecordEvent(deferredDate.AddHours(12), 1, 0x1403bb0000000000UL,
                    context, persistent.StoryMode.LoverCurrentDay.Plan.CaptureSnapshot());
                Require(deferredDateIndex != ushort.MaxValue &&
                    diary.Current.TryGetArchiveOwners(out _, out _, out _), "Cannot prepare a separate pending Date input.");
                deferredDateSource = DeferredDateSource(persistent);
            }
            // A reproducible initial process stream, never an in-flight script
            // intervention. Home, preparation and all later VMs consume it normally.
            if (fixtureSeed.HasValue) persistent.ScenarioState.ReseedRandom(fixtureSeed.Value);
            var legacyGuide = Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_LEGACY_GUIDE") == "1";
            var document = LovePlusSaveCodec.Capture(persistent.Progression, persistent.ScenarioState, 1,
                DateTimeOffset.UtcNow, persistent.StoryMode, legacyGuide ? null : persistent.Guide);
            PrepareAppointmentHelpFixture(document);
            document.progression.profile_confession_date = DateTime.SpecifyKind(LoverMonthlyAnniversaryUiSmokeTest.ConfessionDate(fixtureExecution), DateTimeKind.Unspecified).ToString("O");
            new LovePlusJsonSaveStore(Path.Combine(output, "saves")).Save(persistent.SlotName, document);
            Require(persistent.TryLoad(), "Initial appointment fixture did not load.");
            ConfigureDateDialogue(persistent);
            Call("StartOrContinueStory", true, true);
        }

        private static string DeferredDateSource(LovePlusPersistentSession persistent)
            => JsonConvert.SerializeObject(persistent.StoryMode.LoverDiary.FindArchivedDay(deferredDate));

        private static void DriveDeferredDateEntry(LovePlusPersistentSession persistent, GameObject home)
        {
            var page = Get<GameObject>("loverCalendarRoot");
            if (page == null || !page.activeInHierarchy)
            {
                if (home?.activeInHierarchy == true) LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Icon btn04");
                return;
            }
            if (page.name == "Lover Calendar")
            {
                var calendar = page.GetComponentInChildren<LovePlusOriginalCalendarUi>();
                var button = calendar.SelectedDate != deferredDate
                    ? page.GetComponentsInChildren<Button>().Single(value =>
                        value.transform.parent.name == "Date " + deferredDate.ToString("yyyy-MM-dd"))
                    : page.GetComponentsInChildren<Button>().Single(value => value.transform.parent.name == "回放记录");
                ClickVisibleChoice(button);
                return;
            }
            Require(page.name == "Lover Diary Archives" && DeferredDateSource(persistent) == deferredDateSource,
                "Calendar lost the historical pending Date.");
            var entry = page.GetComponentsInChildren<Button>().Single(value => value.name == "Diary Archive " + deferredDateIndex);
            Require(entry.IsInteractable() && entry.transform.parent.GetComponentInChildren<Text>().text == "补做约会",
                "Diary did not offer the live action for its pending Date.");
            if (phase == 1)
            {
                //Explicit transient phone input, untouched by the original script driver.
                LovePlusLoverTelephoneManagerSession.For(persistent.ScenarioState).ApplyReturnedManager(
                    new LovePlusLoverDateParentReturn.TelephoneManager { state_44 = 2, incoming_47 = 24 });
                Capture("deferred-date-entry");
            }
            if (ClickVisibleChoice(entry)) phase = phase == 1 ? 2 : 4;
        }

        private static void VerifyDeferredDateReturn(LovePlusPersistentSession persistent)
        {
            var day = persistent.StoryMode.LoverDiary.Current;
            var telephone = new LovePlusLoverDateParentReturn(persistent.ScenarioState);
            Require(DeferredDateSource(persistent) == deferredDateSource && day.Date == fixtureExecution.Date,
                "Diary Date changed its source or archived to the historical date.");
            Require(day.TryGetArchiveOwners(out var summaries, out _, out var indices), "Current Diary is unavailable on return.");
            Require(indices.Length == deferredDateCurrentCount + 1 &&
                summaries.Get(indices.Last()).flags == 0x02000000u &&
                summaries.Get(indices.Last()).clock == LovePlusLoverArchiveSummaryState.EncodeClock(fixtureAppointment) &&
                persistent.Progression.LoverMode.Appointments.Record(0).Status == 6 &&
                telephone.TryReadRecentCall(out var priority, out _) && priority == 6 &&
                telephone.TryReadFlag(41, out var dateFinished) && dateFinished,
                "Diary Date did not settle the actual appointment and append one complete record.");
        }

        // Idle Home polls advance these two observation timestamps between its
        // completed autosave and the next rendered frame. They are not event
        // results. Keep every other field (RNG, fees, requests, appointment,
        // flags, relationship and revision) in the disk comparison.
        private static string WithoutObservedCommunicationClocks(string json)
        {
            var snapshot = Newtonsoft.Json.Linq.JObject.Parse(json);
            var values = (Newtonsoft.Json.Linq.JArray)snapshot["scenario_state"]["native_values"];
            foreach (var value in values.ToArray())
            {
                var id = (uint)value["id"];
                if (id == 0x4c4d0401 || id == 0x4c4d0402 || id == 0x4c500021 || id == 0x4c500022)
                    value.Remove();
            }
            return snapshot.ToString(Formatting.None);
        }

        private static void DriveInvitation(LovePlusPersistentSession persistent, GameObject home)
        {
            if (EditorApplication.timeSinceStartup < nextUi) return;
            nextUi = EditorApplication.timeSinceStartup + .15;
            if (phase == 20)
            {
                if (home == null || !home.activeInHierarchy) return;
                Require(!persistent.Progression.LoverMode.Appointments.HasDate, "Phone route began with a manufactured appointment.");
                if (LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Bar main_btn02")) phase = 21;
                return;
            }
            var panel = Get<GameObject>("loverTelephoneRoot");
            if (phase == 21)
            {
                Require(panel != null && panel.activeInHierarchy, "Telephone menu did not open.");
                var invite = panel.GetComponentsInChildren<Button>().Single(value => value.name == (IsExtraPhone ? "Telephone ExtraDate" : "Telephone ReserveDate"));
                if (ClickVisibleChoice(invite)) phase = 22;
                return;
            }
            var transaction = Get<LovePlusLoverInvitationTransaction>("loverInvitationTransaction");
            if (skipDateRoute && Get<GameObject>("skipRoot")?.activeInHierarchy == true && transaction == null)
            {
                var skip = Get<LovePlusSkipSession>("skipSession");
                File.WriteAllText(Path.Combine(output, "skip-phone-appointment-observed.json"), JsonConvert.SerializeObject(new
                {
                    fixtureAppointment, fixtureSpot, actualDate = skip.Appointments.Draft.Date,
                    actualSpot = skip.Appointments.Draft.Spot, skip.Plan.Ordinal, skip.Plan.Weekday, skip.Plan.CurrentSlot,
                    locked = Enumerable.Range(0, 4).Select(skip.IsDateSlotLocked).ToArray(),
                    rtmHasDate = persistent.Progression.LoverMode.Appointments.HasDate
                }, Formatting.Indented));
                Require(skip.Appointments.Draft.Date == fixtureAppointment && skip.Appointments.Draft.Spot == fixtureSpot &&
                    skip.IsDateSlotLocked(0) && !persistent.Progression.LoverMode.Appointments.HasDate,
                    "The visible Skip telephone did not create its own first-slot appointment: expected=" + fixtureAppointment +
                    "/" + fixtureSpot + ", actual=" + skip.Appointments.Draft.Date + "/" + skip.Appointments.Draft.Spot +
                    ", slot=" + skip.Plan.CurrentSlot + ", locked0=" + skip.IsDateSlotLocked(0));
                Require(phoneNameProbe != null, "Skip invitation did not bind its own name text/voice.");
                phoneNameProbe.VerifyReleased(Get<UnityScenarioPresentationSink>("scenarioPresentation"));
                phoneAppointmentCompleted = true;
                Capture("skip-invitation-completed");
                phoneNameProbe = null; phoneTextScope = null;
                if (telephoneOnly && skipCancellationDirect) Finish();
                else phase = skipCancellationCompleted && !telephoneOnly ? 1 : 28;
                return;
            }
            if (home != null && home.activeInHierarchy && transaction == null)
            {
                if (ContinueAfterRejectedInvitation(persistent)) return;
                var appointment = persistent.Progression.LoverMode.Appointments.Record(IsExtraPhone ? 1 : 0);
                Require(appointment.IsActive && appointment.Spot == fixtureSpot && appointment.Date == invitationDate.AddHours(IsExtraPhone ? 18 : 12),
                    "Original invitation did not produce the selected appointment: " + Get<Text>("loverHomeStatus")?.text);
                if (IsExtraPhone) VerifyExtraTicketHeld(persistent);
                var saved = CalendarSnapshot(persistent);
                File.WriteAllText(Path.Combine(output, "phone-before-reload.json"), saved);
                Require(phoneNameProbe != null, "Invitation did not bind its own name text/voice.");
                phoneNameProbe.VerifyReleased(Get<UnityScenarioPresentationSink>("scenarioPresentation"));
                Require(persistent.TryLoad(), "Phone-created appointment failed disk reload.");
                VerifyAppointmentHelpReadback(persistent);
                var reloaded = CalendarSnapshot(persistent);
                File.WriteAllText(Path.Combine(output, "phone-after-reload.json"), reloaded);
                Require(WithoutObservedCommunicationClocks(reloaded) == WithoutObservedCommunicationClocks(saved),
                    "Phone-created appointment or result changed during disk reload.");
                fixtureAppointment = appointment.Date.Value;
                if (IsExtraPhone) fixtureDateType = LovePlusLoverDateEntryContext.FromMainDateTask(persistent.Progression.LoverMode.Appointments, fixtureAppointment).DateType;
                fixtureExecution = fixtureAppointment.AddMinutes(continuedArrivalMinutes);
                Call("RecreateStoryModeSession");
                phoneAppointmentCompleted = true;
                Capture("phone-appointment-reloaded");
                if (telephoneOnly) Finish();
                else phase = 1;
                return;
            }
            Require(transaction != null, "Invitation failed before creating its transaction.");
            Require(!persistent.Progression.LoverMode.Appointments.HasDate,
                "Unfinished invitation published its appointment.");
            var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
            Require(runtime?.Status != ScenarioRuntimeStatus.Faulted, "Invitation VM failed: " + runtime?.Error);
            if (runtime != null)
            {
                var scope = Get<LovePlusLoverDateTextScope>("loverTelephoneText");
                if (phoneNameProbe == null)
                {
                    var skip = skipDateRoute ? Get<LovePlusSkipSession>("skipSession") : null;
                    phoneNameProbe = new LovePlus.Scenario.Editor.NativeNameVoiceSmokeTest.SceneNameBindingProbe(
                        Get<UnityScenarioPresentationSink>("scenarioPresentation"), Get<LovePlusDialogueTextResolver>("dialogueTextResolver"),
                        runtime.GameState, skip?.Progression.LoverMode ?? persistent.Progression.LoverMode,
                        skip?.Story.Profile ?? persistent.StoryMode.Profile, transaction.Now, false);
                    phoneTextScope = scope;
                }
                Require(scope != null && ReferenceEquals(scope, phoneTextScope), "Invitation selector retired/replaced its live text owner.");
            }
            var ticket = runtime?.PendingTicket;
            if (skipDateRoute && ticket?.Kind == ScenarioTicketKind.Choice)
                Capture("skip-telephone-choice-" + ticket.Id);
            var selector = Get<ScenarioAsyncTicket>("loverInvitationSelectorTicket");
            if (selector != null)
            {
                Require(Get<ScenarioAllPresentationBarrier>("allPresentationBarrier").OwnsScopedWait(runtime, ticket),
                    "The invitation selector lost its script wait.");
                if (DriveAppointmentHelp(persistent, panel, transaction, runtime, ticket, selector)) return;
                string label;
                if (selector.Payload == 898)
                {
                    Require(IsExtraPhone, "Ordinary phone route unexpectedly requested a ticket.");
                    label = LovePlusFriendMailTextCatalog.LoadFromResources().Resolve(0x400, extraPhoneTicket);
                }
                else if (selector.Payload == 122)
                {
                    if (skipDateRoute)
                    {
                        Require(panel.GetComponentsInChildren<Button>().All(value=>value.name!="Confirm Date"),
                            "Skip exposed a date calendar.");
                        return; // The Skip host resumes this native selector without date UI.
                    }
                    invitationDate = requestedInvitationDate ?? Enumerable.Range(2, 54).Select(offset => transaction.Now.Date.AddDays(offset))
                        .First(date => (transaction.BandsFor(date) & (1 << (IsExtraPhone ? 5 : 3))) != 0);
                    Require((transaction.BandsFor(invitationDate) & (1 << (IsExtraPhone ? 5 : 3))) != 0, "Requested date has no original invitation band.");
                    Require(Get<GameObject>("loverRoomShellRoot")?.activeInHierarchy == true &&
                        Get<Text>("scenarioCaptionText")?.text == "电话", "Appointment lost the real telephone room backdrop.");
                    var dayControl = LovePlusMyroomUiInput.AppointmentCalendarControl(panel, invitationDate);
                    if (dayControl.transform.parent.name == "Next month")
                    {
                        VerifyAppointmentMonthArrows(panel);
                        Capture("phone-appointment-calendar-before-flip");
                    }
                    if (dayControl.name == "Confirm Date") Capture("phone-appointment-calendar");
                    ClickVisibleChoice(dayControl);
                    return;
                }
                else if (selector.Payload == 124)
                {
                    var area = LovePlusLoverAppointmentCatalog.Find(fixtureSpot).Area;
                    var map = Get<GameObject>("loverTownMapRoot");
                    var mapControl = LovePlusMyroomUiInput.AppointmentMapControl(map, area, fixtureSpot);
                    if (mapControl == null) return;
                    if (mapControl.name == "Information Confirm")
                    {
                        var text = map.GetComponentsInChildren<Text>();
                        Require(skipDateRoute ? text.All(value => value.name != "Outing Active Cost") :
                            text.Any(value => value.name == "Outing Active Cost" &&
                                value.text == "-" + LovePlusLoverAppointmentCatalog.Find(fixtureSpot).Cost),
                            "The selected appointment place has the wrong Active price.");
                        Require(text.Any(value => value.name == "Mood Label") == transaction.MapPreviewHasSpecialMood(fixtureSpot),
                            "The selected appointment place has the wrong mood badge.");
                        CaptureInvitationMap(map, "phone-appointment-map-confirm");
                    }
                    else if (map.GetComponent<LovePlusTownMapView>().HasInformation)
                        CaptureInvitationMap(map, "phone-appointment-map");
                    ClickVisibleChoice(mapControl);
                    return;
                }
                else if (selector.Payload == 126)
                {
                    var target = skipDateRoute ? fixtureAppointment.TimeOfDay : TimeSpan.FromHours(IsExtraPhone ? 18 : 12);
                    var frame = panel.transform.Find("Telephone Time Window");
                    var banner = frame.Find("Appointment Date Banner");
                    Require((banner == null) == skipDateRoute, "The date banner did not follow the live appointment owner.");
                    if (banner != null)
                    {
                        var date = transaction.Appointments.Draft.Date.Value;
                        Require(banner.GetComponentInChildren<Text>().text ==
                            $"预定日 {date.Month}月{date.Day}日（{"日一二三四五六"[(int)date.DayOfWeek]}）",
                            "The banner did not show the draft date and weekday.");
                    }
                    if (!phoneTimeArrowChecked && !skipDateRoute && !IsExtraPhone)
                    {
                        var clock = (RectTransform)frame.Find("Selected Time");
                        var up = (RectTransform)frame.Find("Later Time");
                        var down = (RectTransform)frame.Find("Earlier Time");
                        if (phoneTimeHoldStarted > 0)
                        {
                            var elapsed = Time.realtimeSinceStartupAsDouble - phoneTimeHoldStarted;
                            if (elapsed < .7) return;
                            SetAppointmentArrowHeld(down, false);
                            var heldTime = LovePlusMyroomUiInput.ReadAppointmentTime(panel);
                            Require(heldTime <= TimeSpan.FromHours(11.5) &&
                                ReferenceEquals(runtime.PendingTicket, ticket),
                                "The real appointment arrow did not repeat before 0.7 seconds or prematurely published its ticket.");
                            Debug.Log($"LOVEPLUS_TELEPHONE_TIME_HOLD_OK held={elapsed:F3}s time={heldTime}");
                            Capture("phone-appointment-time");
                            phoneTimeArrowChecked = true;
                            return;
                        }
                        Require(clock.anchoredPosition.x == 0 && up.anchoredPosition.x == 0 &&
                            down.anchoredPosition.x == 0 && up.anchoredPosition.y > clock.anchoredPosition.y &&
                            (up.anchoredPosition.y + down.anchoredPosition.y) / 2 == clock.anchoredPosition.y,
                            "Time controls lost their centered alignment under the date banner.");
                        var upArtwork = (RectTransform)up.Find("Arrow");
                        var downArtwork = (RectTransform)down.Find("Arrow");
                        if (upArtwork.anchoredPosition.y <= 2 || upArtwork.GetComponent<CanvasGroup>().alpha < .8f)
                            return;
                        Require(upArtwork.anchoredPosition == -downArtwork.anchoredPosition,
                            "Time arrows did not move in opposite directions.");
                        var initial = LovePlusMyroomUiInput.ReadAppointmentTime(panel);
                        Require(initial == TimeSpan.FromHours(12), "Future time selection did not open at noon.");
                        var earlier = initial.Add(TimeSpan.FromMinutes(-10));
                        var before = transaction.Appointments.Draft.Date;
                        phoneTimeHoldStarted = Time.realtimeSinceStartupAsDouble;
                        SetAppointmentArrowHeld(down, true);
                        Require(LovePlusMyroomUiInput.ReadAppointmentTime(panel) == earlier &&
                            transaction.Appointments.Draft.Date == before && ReferenceEquals(runtime.PendingTicket, ticket),
                            "Time arrow changed the draft or published its ticket before confirmation.");
                        return;
                    }
                    ClickVisibleChoice(LovePlusMyroomUiInput.AppointmentTimeControl(panel, target));
                    return;
                }
                else if (selector.Payload == 125)
                {
                    var next = Get<GameObject>("loverTownMapRoot")?.GetComponentsInChildren<Button>()
                        .SingleOrDefault(button => button.name == "Continue Place");
                    if (next != null) ClickVisibleChoice(next);
                    return;
                }
                else throw new InvalidOperationException("Unexpected invitation selector: " + selector.Payload);
                Require(panel != null && panel.activeInHierarchy, "Invitation selector is hidden.");
                var buttons = panel.GetComponentsInChildren<Button>();
                var selected = buttons.FirstOrDefault(value => value.transform.parent.name == label ||
                    value is LovePlusChoiceButton choice && choice.Label.text == label);
                if (selected == null) selected = buttons.Single(value => value.name == "下一页" || value.transform.parent.name == "下一页");
                ClickVisibleChoice(selected);
            }
            else if (ticket?.Kind == ScenarioTicketKind.Dialogue || runtime?.Status == ScenarioRuntimeStatus.Completed)
            {
                if (ticket?.Kind == ScenarioTicketKind.Dialogue && dialogueCaptures.Add("phone-call-dialogue"))
                {
                    Require(Get<GameObject>("loverRoomShellRoot")?.activeInHierarchy == true &&
                        Get<Text>("scenarioCaptionText")?.text == "电话", "The call lost the telephone room presentation.");
                    Capture("phone-call-dialogue");
                }
                Call("OnScenarioAdvance");
            }
            else if (ticket?.Kind == ScenarioTicketKind.Choice)
            {
                var button = Buttons().FirstOrDefault(value => value.name == "Scenario Choice 1");
                if (button != null) ClickVisibleChoice(button);
            }
        }

        private static bool ClickSkipDateButton(string label)
        {
            var home = Get<GameObject>("loverHomeRoot");
            if (home?.activeInHierarchy == true)
            {
                if (label == "电话") return LovePlusMyroomUiInput.TryClick(Get<Canvas>("canvas"), "Room Bar main_btn02");
                if (label == "实时模式")
                { Call("ShowLoverSettingsMenu", true); Call("ConfirmLoverModeSwitch"); return true; }
                if (label == "赴约") Call("ShowSkipSchedule");
            }
            if (label == "赴约" && Get<GameObject>("loverScheduleRoot")?.activeInHierarchy == true)
                return ClickVisibleChoice(Get<Button>("loverPlanConfirm"));
            var page = Get<GameObject>("skipRoot");
            var button = page?.GetComponentsInChildren<Button>().FirstOrDefault(value =>
                value.IsInteractable() && value.transform.parent.name == label);
            return button != null && ClickVisibleChoice(button);
        }

        private static void VerifyAppointmentMonthArrows(GameObject panel)
        {
            var art = panel.GetComponentInChildren<LovePlusOriginalLayoutUi>();
            foreach (var pointsRight in new[] { false, true })
            {
                var name = pointsRight ? "Next month" : "Previous month";
                var button = art.GetComponentsInChildren<Button>(true).Single(value => value.transform.parent.name == name);
                var hit = (RectTransform)button.transform.parent;
                var part = (RectTransform)hit.Find(pointsRight ? "Pts_Calendar_Arrow_R" : "Pts_Calendar_Arrow_L");
                var graphic = part.GetComponentInChildren<LovePlusGalleryArrowGraphic>(true);
                Require(hit.anchoredPosition.x == (pointsRight ? 40 : -25) && graphic.PointsRight == pointsRight,
                    "Telephone calendar arrow is on the wrong side or points in the wrong direction.");
                var motion = (RectTransform)graphic.transform.parent;
                art.SamplePose(part, 0);
                var rest = motion.anchoredPosition;
                art.SamplePose(part, 15);
                Require(motion.anchoredPosition == rest + new Vector2(pointsRight ? 5 : -5, 0),
                    "Telephone calendar arrow did not move outward.");
                art.SamplePose(part, 30);
                Require(motion.anchoredPosition == rest && hit.anchoredPosition.x == (pointsRight ? 40 : -25),
                    "Telephone calendar arrow did not return to its resting position or moved its hit target.");
                art.Play(part, part.name + "_Tag_Act01");
            }
        }

        private static void DriveSkipDateBoundary(LovePlusPersistentSession persistent, GameObject home)
        {
            if (DriveSkipMailBoundary(persistent, home)) return;
            if (phase == 24)
            {
                if (home?.activeInHierarchy != true) return;
                Call("ShowLoverSkip");
                Require(Get<LovePlusSkipSession>("skipSession") != null, "The isolated Skip entry failed.");
                phase = 25; return;
            }
            if (phase == 25) { if (ClickSkipDateButton("电话")) phase = 21; return; }
            if (phase == 26) { if (ClickSkipDateButton("实时模式")) phase = 27; return; }
            if (Get<LovePlusSkipSession>("skipSession") != null)
            {
                var confirm = Buttons().FirstOrDefault(value => value.name == "Myroom Save Yes Button");
                if (confirm != null) ClickVisibleChoice(confirm);
                return;
            }
            if (home?.activeInHierarchy != true) return;
            Require(persistent.TryLoad() && !persistent.Progression.LoverMode.Appointments.HasDate &&
                new LovePlusLoverStatisticsState(persistent.ScenarioState).TryReadLatestDateResult(out _),
                "Skip Date did not publish exactly its completed result to the real-time save.");
            VerifySkipMailColdLoad(persistent);
            Capture("skip-reloaded");
            Finish();
        }

        private static void DriveSkipCancellation(LovePlusPersistentSession persistent)
        {
            var skip = Get<LovePlusSkipSession>("skipSession");
            Require(skip != null && !persistent.Progression.LoverMode.Appointments.HasDate,
                "The Skip cancellation borrowed the real-time appointment owner.");
            if (phase == 28)
            {
                Require(skip.IsDateSlotLocked(0), "The reservation did not survive the telephone return.");
                if (ClickSkipDateButton("电话")) phase = 29;
                return;
            }
            if (phase == 29)
            {
                var page = Get<GameObject>("loverTelephoneRoot");
                if (page?.name == "Lover Telephone")
                {
                    var cancel = page.GetComponentsInChildren<Button>()
                        .Single(value => value.name == "Telephone CancelDate");
                    ClickVisibleChoice(cancel);
                    return;
                }
                var dialog = page?.GetComponentInChildren<LovePlusInformationDialog>();
                Require(dialog != null && !persistent.HasSeenAppointmentChangeHelp &&
                    persistent.Guide?.HasSeenTutorial(LovePlusGuideState.AppointmentChangeHelpIndex) != true &&
                    Get<LovePlusLoverCancellationTransaction>("loverCancellationTransaction") == null,
                    "Cancellation did not open the confirmation dialog without consuming reschedule Help.");
                Capture("skip-appointment-cancel-confirm");
                if (!ClickVisibleChoice(dialog.ConfirmButton)) return;
                Require(Get<LovePlusLoverCancellationTransaction>("loverCancellationTransaction")?.IsSkip == true,
                    "Confirming cancellation did not dial the cancellation call.");
                if (skipCancellationHelpSeen) skipCancellationDirect = true;
                skipCancellationHelpSeen = true;
                phase = 34;
                return;
            }
            var call = Get<LovePlusLoverCancellationTransaction>("loverCancellationTransaction");
            if (call == null && Get<GameObject>("skipRoot")?.activeInHierarchy == true)
            {
                Require(!skip.Appointments.HasDate && !skip.IsDateSlotLocked(0) && skip.Plan.CurrentSlot == 0,
                    "The original cancellation did not unlock the reserved Skip slot.");
                skipCancellationCompleted = true;
                Capture("skip-appointment-cancelled");
                phase = 25;
                return;
            }
            var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
            Require(call?.IsSkip == true && skip.IsDateSlotLocked(0) && runtime?.Status != ScenarioRuntimeStatus.Faulted,
                "The Skip cancellation changed the booking before its script completed.");
            if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue) Call("OnScenarioAdvance");
            else if (runtime?.PendingTicket?.Kind == ScenarioTicketKind.Choice)
            {
                var button = Buttons().FirstOrDefault(value => value.name == "Scenario Choice 1");
                if (button != null) ClickVisibleChoice(button);
            }
        }

        private static int ReadFixtureInteger(string name, int fallback, int minimum, int maximum)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < minimum || number > maximum)
                throw new ArgumentOutOfRangeException(name, value, "Invalid explicit natural Date fixture input.");
            return number;
        }

        private static IEnumerable<Button> Buttons() => Get<Canvas>("canvas").GetComponentsInChildren<Button>()
            .Where(value => value.IsActive() && value.IsInteractable());
        private static string CalendarSnapshot(LovePlusPersistentSession persistent) =>
            JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(persistent.Progression,
                persistent.ScenarioState, persistent.Revision, DateTimeOffset.UnixEpoch, persistent.StoryMode));
        private static bool ClickSelection()
        {
            var buttons = Buttons().ToArray();
            var mealConfirm = buttons.FirstOrDefault(value => value.name == "Food Confirm");
            if (mealConfirm != null)
            {
                var menu = activeDate.FoodMenu;
                var mealRuntime = Get<ScenarioRuntimeDriver>("scenarioDriver").Runtime;
                var wait = mealRuntime.PendingTicket;
                var before = menu.Balance;
                var previousFood = menu.SelectedFood;
                var selected = mealConfirm.transform.parent.GetComponentsInChildren<LovePlusOptionMenuItem>()
                    .Single(value => value.Selected && value.name.StartsWith("Food Menu Item ", StringComparison.Ordinal));
                var food = int.Parse(selected.name.Substring("Food Menu Item ".Length), CultureInfo.InvariantCulture);
                var price = menu.Price(food);
                if (ClickVisibleChoice(mealConfirm))
                {
                    Require(menu.PendingTicket == null && ReferenceEquals(wait, mealRuntime.PendingTicket) &&
                        menu.SelectedFood == previousFood,
                        "Visible meal confirmation must finish only its input, without publishing the Process KVS.");
                    Require(menu.Balance == before - price, "Visible food task did not charge the selected original price.");
                    meals.Add(new { food, price, before, after = menu.Balance });
                }
                return true;
            }
            var meal = buttons.FirstOrDefault(value => value.name.StartsWith("Food Menu Item ", StringComparison.Ordinal));
            if (meal != null) { Capture("food-selection"); ClickVisibleChoice(meal); return true; }
            var mapArea = Get<GameObject>("loverDateMenu")?.GetComponentsInChildren<Button>()
                .FirstOrDefault(value => value.IsInteractable() && value.name.StartsWith("Town Map Area ", StringComparison.Ordinal));
            if (mapArea != null) { ClickVisibleChoice(mapArea); return true; }
            var map = buttons.FirstOrDefault(value => value.name.StartsWith("Date Map Choice ", StringComparison.Ordinal));
            if (checkStop && stopClicked)
                map = buttons.FirstOrDefault(b => b.name == "Date Map Choice 3" && b.IsInteractable()) ?? map;
            if (map != null)
            {
                var mapRuntime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
                var mapOwner = mapRuntime?.LoverDateStageContext?.RainyMap;
                if (mapOwner != null && !visibleMapModes.Contains(mapOwner.Mode))
                {
                    VerifyDateMapVisible(mapOwner.Mode);
                    visibleMapModes.Add(mapOwner.Mode);
                }
                var mapConfirm = Get<GameObject>("townMapOverlay")?.GetComponentsInChildren<Button>()
                    .FirstOrDefault(value => value.name == "Information Confirm");
                if (mapConfirm == null)
                {
                    ClickVisibleChoice(map);
                    return true;
                }
                if (requireRainyMap && mapOwner?.Mode == 6)
                {
                    var ticket = mapRuntime.PendingTicket;
                    var globalBefore = mapRuntime.GameState.ReadGlobal(1);
                    var selectedSpot = Get<LovePlusLoverTownMap.Entry>("townMapSelection").Spot;
                    Require(ticket != null && mapOwner.IsPending && mapOwner.NativeSelectedMap == uint.MaxValue,
                        "Rainy map opened without an active VM wait and unpublished result.");
                    Capture("rainy-map-selection");
                    if (!ClickVisibleChoice(mapConfirm)) return true;
                    rainyMapChoice = selectedSpot;
                    var staged = mapOwner.CaptureSnapshot();
                    Require(!mapOwner.IsPending && staged.awaiting_publication && staged.uncommitted_map == rainyMapChoice &&
                        mapOwner.NativeSelectedMap == uint.MaxValue && mapRuntime.GameState.ReadGlobal(1) == globalBefore &&
                        ReferenceEquals(ticket, mapRuntime.PendingTicket),
                        "Rainy map click must retain its choice without publishing or resuming the VM.");
                }
                else if (!ClickVisibleChoice(mapConfirm)) return true;
                if (mapOwner != null)
                {
                    var exit = Get<GameObject>("loverDateExit");
                    Require(Get<GameObject>("loverDateMenu") == null && exit != null &&
                        exit.transform.parent == Get<RectTransform>("safeAreaRoot"),
                        "Closing the map disturbed the scenario's exit owner.");
                }
                return true;
            }
            var accessory = buttons.FirstOrDefault(value => value.name.StartsWith("Date Accessory Choice ", StringComparison.Ordinal));
            if (accessory != null) { ClickVisibleChoice(accessory); return true; }
            var media = buttons.FirstOrDefault(value => value.name == "Date Media Choice 1");
            if (media != null) { Capture("media-selection"); ClickVisibleChoice(media); return true; }
            var callingName = buttons.FirstOrDefault(value => value.name == "Date Name Choice 2");
            if (callingName != null) { Capture("calling-name-selection"); ClickVisibleChoice(callingName); return true; }
            var topicGrades = new[] { new[] { 0, 0, 3, 3 }, new[] { 3, 0, 3, 0 }, new[] { 3, 3, 0, 0 },
                new[] { 0, 3, 0, 3 }, new[] { 0, 5, 5, 0 }, new[] { 0, 5, 0, 5 } };
            var targets = fixtureGrades ?? (fixtureDateType == 3 ? (fixtureFreeTimeMenu >= 12 && fixtureFreeTimeMenu <= 17
                ? topicGrades[fixtureFreeTimeMenu - 12] : new[] { 1, 0, 0, 0 }) : new[] { 6, 6, 6, 6 });
            for (var axis = 0; axis < 4; axis++)
            {
                if (clickedGrades[axis] >= targets[axis]) continue;
                var increase = buttons.FirstOrDefault(value => value.name == "Ability Heart " + axis + " " + (clickedGrades[axis] + 1));
                if (increase != null)
                {
                    if (ClickVisibleChoice(increase)) { abilityClicks++; clickedGrades[axis]++; }
                    return true;
                }
            }
            var confirm = buttons.FirstOrDefault(value => value.name == "Ability Confirm");
            if (confirm != null)
            {
                var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver").Runtime;
                var ticket = runtime.PendingTicket;
                Require(runtime.RegisteredAsyncCommands.Contains(135u) &&
                    Get<ScenarioAllPresentationBarrier>("allPresentationBarrier").OwnsScopedWait(runtime, ticket),
                    "Live ability selection did not wait on its native registration.");
                var preparation = Get<LovePlusLoverDateSession>("loverDateSession").Preparation;
                var before = JsonConvert.SerializeObject(runtime.GameState.CaptureSnapshot());
                if (ClickVisibleChoice(confirm))
                    Require(preparation.AbilitySelectionReady && !preparation.AbilitySelected &&
                        ReferenceEquals(runtime.PendingTicket, ticket) &&
                        JsonConvert.SerializeObject(runtime.GameState.CaptureSnapshot()) == before,
                        "Ability confirmation did not stage its input for the actual135 poll.");
                return true;
            }
            var gift = buttons.FirstOrDefault(value => value.name.StartsWith("Calling Date Gift ", StringComparison.Ordinal));
            // The shared inventory opens an item detail and hides the list footer.
            var giftConfirm = buttons.FirstOrDefault(value => value.name == "Gift Detail Confirm") ??
                buttons.FirstOrDefault(value => value.name == "Gift Confirm");
            if (gift != null && giftConfirm == null) { if (ClickVisibleChoice(gift)) giftClicks++; return true; }
            if (giftConfirm != null)
            {
                var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver").Runtime;
                var ticket = runtime.PendingTicket;
                Require(runtime.RegisteredAsyncCommands.Contains(968u) &&
                    Get<ScenarioAllPresentationBarrier>("allPresentationBarrier").OwnsScopedWait(runtime, ticket),
                    "Live gift selection did not wait on its native registration.");
                var binding = Get<object>("loverGiftSelection");
                var selection = (LovePlusLoverGiftSelection)binding.GetType().GetField("Selection").GetValue(binding);
                var before = JsonConvert.SerializeObject(runtime.GameState.CaptureSnapshot());
                if (ClickVisibleChoice(giftConfirm))
                    Require(selection.Active && selection.Ready && ReferenceEquals(runtime.PendingTicket, ticket) &&
                        JsonConvert.SerializeObject(runtime.GameState.CaptureSnapshot()) == before,
                        "Gift confirmation published before the actual968 poll.");
                return true;
            }
            var legacyGift = buttons.FirstOrDefault(value => value.name.StartsWith("Gift Item ", StringComparison.Ordinal));
            if (legacyGift != null) { if (ClickVisibleChoice(legacyGift)) giftClicks++; return true; }
            return false;
        }
        private static void VerifyDateMapVisible(uint mode)
        {
            var name = "date-map-visible-" + mode;
            var map = Get<GameObject>("loverDateMenu");
            // Capture changes the viewport and creates a new map render target.
            // Draw that target before sampling the actual composited map.
            Capture(name, () => LovePlusLoverHomeUiSmokeTest.VerifyTownMapRender(map));
            var pixels = new Texture2D(2, 2);
            try
            {
                Require(pixels.LoadImage(File.ReadAllBytes(Path.Combine(output, name + ".png"))),
                    "Date map capture could not be decoded.");
                // A label can remain bright when the map is black. Sample the
                // central map surface across buildings, roads and terrain.
                var visible = 0;
                for (var y = 5; y <= 15; y++)
                for (var x = 4; x <= 16; x++)
                {
                    var pixel = pixels.GetPixel(pixels.width * x / 20, pixels.height * y / 20);
                    if (Mathf.Min(pixel.r, pixel.g, pixel.b) > .6f) visible++;
                }
                Require(visible >= 28, $"Date map mode {mode} has too little visible terrain ({visible}/143 samples).");
                var exit = Get<GameObject>("loverDateExit");
                Require(exit != null && exit.transform.parent == Get<RectTransform>("safeAreaRoot") &&
                    exit.GetComponentsInChildren<Button>(true).Length == 0,
                    "Date map moved the empty exit owner or added a debug exit control.");
            }
            finally { UnityEngine.Object.DestroyImmediate(pixels); }
        }

        private static string ReadDisk() => string.Join("\n", Directory.GetFiles(Path.Combine(output, "saves"), "*.json")
            .OrderBy(value => value).Select(value => Path.GetFileName(value) + ":" + File.ReadAllText(value)));
        private static bool ClickAt(Button button, Vector2 normalized)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var point = rect.TransformPoint(new Vector2(Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, normalized.x),
                Mathf.Lerp(rect.rect.yMin, rect.rect.yMax, normalized.y)));
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, point) };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<Button>() != button) return false;
            pointer.pointerCurrentRaycast = hits[0];
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            return true;
        }
        private static bool NeedsNaturalFeeding => requiredFeeding == "her" ? foodPresses == 0 : requiredFeeding == "me" ? foodDrags == 0 :
            requiredFeeding == "both" ? foodPresses == 0 || foodDrags == 0 : requiredFeeding == "any" && foodPresses + foodDrags == 0;

        private static bool DriveOrdinaryDialogue()
        {
            var input = Get<UnityRenewalSkinshipInput>("ordinaryDialogueInput");
            if (input?.Active != true) return false;
            //A first tap in an earlier voiced line can select a kiss and change
            //later interaction eligibility. For a requested dining input, wait
            //for the real dining owner before touching; keep the result checks.
            if (NeedsNaturalFeeding)
            {
                var session = Get<LovePlusLoverDateSession>("loverDateSession");
                if (session == null || session.Date.Stage < 7 || session.Date.Stage > 9 ||
                    session.FoodManager == null || !session.FoodManager.FoodsetVisible || session.FoodManager.State != 4) return false;
            }
            input.SetEditorSamples(true);
            input.FeedEditorSample(false, false, Vector2.zero);
            var cache = Get<UnityScenarioPresentationSink>("scenarioPresentation")?.DialogueCache;
            // The cache-specific route must interrupt an actual voiced line.
            // Silent player lines intentionally clear the original cache; an
            // earlier physical tap is valid gameplay but cannot prove replay.
            if (Environment.GetEnvironmentVariable("LOVEPLUS_NATURAL_DATE_REQUIRE_CACHE_CONFIRMATION") == "1" &&
                (cache == null || !cache.Enabled || !cache.Ready)) return false;
            for (var y = Screen.height * .8f; y > Screen.height * .35f; y -= 12)
                for (var x = Screen.width * .4f; x < Screen.width * .7f; x += 12)
                {
                    var point = new Vector2(x, y);
                    var region = input.ResolveEditorRegion(point);
                    if (region == 0 || region >= 20) continue;
                    var host = Get<LovePlusLoverSkinshipHost>("loverRenewalHost");
                    if (dialogueEyesOnly && !dialogueEyesVerified)
                    {
                        if (reportedDateUi)
                        {
                            Call("UpdateStoryPhotography");
                            if (Get<Button>("storyPhotographyButton")?.gameObject.activeInHierarchy != true) return true;
                        }
                        VerifyOrdinaryDialogueEyes(host, input);
                        dialogueEyesVerified = true;
                        return true;
                    }
                    if (host.PersonEyes == 0)
                    {
                        Debug.Log("LOVEPLUS_ORDINARY_DIALOGUE_PRESS: region=" + region + " position=" + point + " cachedRecord=" + cache?.RecordId);
                        input.FeedEditorSample(true, false, point);
                        if (dialogueEyesOnly && !input.Active)
                        {
                            Call("UpdateOrdinaryDialogueEyes");
                            Require(!Get<GameObject>("ordinaryDialogueEyesRoot").activeSelf,
                                "The ordinary eye indicator survived the accepted dialogue interruption.");
                            Debug.Log("LOVEPLUS_ORDINARY_DIALOGUE_EYES_OK");
                            Finish();
                        }
                    }
                    return true;
                }
            return false;
        }

        private static void VerifyOrdinaryDialogueEyes(LovePlusLoverSkinshipHost host, UnityRenewalSkinshipInput input)
        {
            Call("UpdateOrdinaryDialogueEyes");
            var indicator = Get<GameObject>("ordinaryDialogueEyesRoot");
            Require(indicator != null && indicator.activeInHierarchy &&
                indicator.transform.parent == Get<GameObject>("dialogueRoot").transform &&
                indicator.GetComponentsInChildren<Image>().Length > 0 &&
                indicator.GetComponentsInChildren<Image>(true).All(image => !image.raycastTarget),
                "An eligible formal dialogue did not show its non-interactive eye and crowd layout.");
            Capture("ordinary-dialogue-eyes");
            var eyes = host.PersonEyes;
            try
            {
                host.PersonEyes = 4;
                Call("UpdateOrdinaryDialogueEyes");
                Require(indicator.activeInHierarchy, "Maximum attention hid the eligible dialogue indicator.");
                Capture("ordinary-dialogue-eyes-maximum");
                Call("SetLoverRenewalPaused", true);
                Call("UpdateOrdinaryDialogueEyes");
                Require(!indicator.activeSelf, "Paused dialogue kept the eye indicator visible.");
            }
            finally
            {
                host.PersonEyes = eyes;
                Call("SetLoverRenewalPaused", false);
                input.FeedEditorSample(false, false, Vector2.zero);
            }
        }

        private static void DriveInput(LovePlusLoverSkinshipHost host, UnityRenewalSkinshipInput input)
        {
            var touch = Get<LovePlusRenewalTouchOwner>("loverRenewalTouch");
            var romantic = Get<LovePlusRenewalTutorialRomanticSession>("loverRenewalRomantic");
            var kiss = Get<LovePlusRenewalTutorialKissSession>("loverRenewalKiss");
            var owner = (object)touch ?? romantic ?? (object)kiss;
            if (owner != currentOwner)
            {
                currentOwner = owner; lastKissState = -1; holdingSeconds = releaseSeconds = kissSeconds = 0; regionIndex = 0; held = false;
                positions.Clear(); probeGauge = beforeGauge = romantic?.Gauge ?? 0;
                beforeRemaining = romantic?.RemainingSeconds ?? 0; nextRomanticLog = 59;
                if (owner != null)
                {
                    stageCount++; Capture("stage-" + stageCount + "-" + host.Stage);
                    if (touch != null) touch.AcceptedInput += () =>
                    {
                        acceptedInputs++;
                        Debug.Log("LOVEPLUS_RENEWAL_UI_TOUCH: " + JsonConvert.SerializeObject(touch.Snapshot));
                    };
                    if (touch != null) touch.Completed += result => touchResult = result;
                    if (romantic != null)
                    {
                        romantic.AcceptedInput += () => acceptedInputs++;
                        romantic.Finished += result =>
                        {
                            romanticResult = result; producedHearts = romantic.Kisses;
                            Debug.Log("LOVEPLUS_RENEWAL_ORDINARY_ROMANTIC_FINISHED: result=" + result + " hearts=" + romantic.Kisses + " gauge=" + romantic.Gauge);
                        };
                    }
                    if (kiss != null)
                    {
                        kiss.AcceptedInput += () =>
                        {
                            acceptedInputs++;
                            Debug.Log("LOVEPLUS_RENEWAL_ORDINARY_KISS_INPUT: attempts=" + kiss.AttemptCount + " round=" + kiss.Rounds + " cue=" + kiss.Cue + " scoreBefore=" + kiss.Score);
                            Capture("kiss-" + kiss.AttemptCount);
                        };
                        kiss.Finished += result =>
                        {
                            kissResult = result; kissAttempts += kiss.AttemptCount; kissChains += kiss.ChainCount;
                            successfulRenewalKiss |= LovePlusRenewalUiInputDriver.HasSuccessfulKiss(kiss);
                            completedKissStages.Add(new { stage = lastStage, result, attempts = kiss.AttemptCount,
                                good = kiss.GoodCount, bad = kiss.BadCount, score = kiss.Score, feedback = kiss.Feedback,
                                success = LovePlusRenewalUiInputDriver.HasSuccessfulKiss(kiss),
                                chain = kiss.ChainCount, highestMode = kiss.HighestMode });
                        };
                    }
                }
                input.FeedEditorSample(false, false, lastPoint);
                return;
            }
            var seconds = Time.unscaledDeltaTime;
            var press = false;
            byte region = 1;
            if (Get<string>("loverRenewalInputOwner") == null)
                press = host.InterruptEnabled && host.PersonEyes < 4 && !held;
            else if (touch != null)
            {
                region = new byte[] { 1, 2, 3, 6, 9 }[touch.Snapshot.Attempts % 5];
                // Observe the live native person-eyes meter and wait for its
                // lowest value, as the tutorial instructs. The producer keeps
                // advancing normally; neither context nor score is rewritten.
                press = run != 1 && touch.AcceptsInput && host.PersonEyes == 0 && !held && !VoiceBusy();
            }
            else if (romantic != null)
            {
                // Voice resource loading pauses the production owner. Judge
                // only processed gameplay time, not unchanged editor frames.
                var processedSeconds = beforeRemaining - romantic.RemainingSeconds;
                if (held && processedSeconds > 0)
                {
                    holdingSeconds += processedSeconds;
                    if (holdingSeconds >= 4 || romantic.Gauge < beforeGauge ||
                        holdingSeconds >= 1 && romantic.Gauge - probeGauge < holdingSeconds * 2)
                    { regionIndex++; releaseSeconds = 0.9; holdingSeconds = 0; }
                }
                if (processedSeconds > 0)
                {
                    beforeGauge = romantic.Gauge;
                    beforeRemaining = romantic.RemainingSeconds;
                }
                if (romantic.RemainingSeconds < nextRomanticLog)
                {
                    Debug.Log("LOVEPLUS_RENEWAL_UI_ROMANTIC: region=" + romantic.HitRegion +
                        " gauge=" + romantic.Gauge + " remaining=" + romantic.RemainingSeconds +
                        " accepted=" + acceptedInputs);
                    nextRomanticLog -= 5;
                }
                region = new byte[] { 1, 2, 12, 9, 3, 6 }[regionIndex % 6];
                if (releaseSeconds > 0) releaseSeconds -= processedSeconds;
                else press = romantic.Kisses == 0;
                if (press && !held) { probeGauge = romantic.Gauge; holdingSeconds = 0; }
            }
            else if (kiss != null)
            {
                if (kiss.NativeState == 1 && lastKissState != 1) kissSeconds = 0;
                lastKissState = kiss.NativeState;
                if (kiss.AcceptingInput && !VoiceBusy()) kissSeconds += seconds;
                region = new byte[] { 1, 10, 11, 3, 3 }[kiss.Cue];
                press = kiss.AcceptingInput && kissSeconds >= (kiss.Cue == 4 ? 2.6 : 4.6) && (kiss.Cue == 4 || !held);
            }
            var point = lastPoint;
            if (press && !TryFindPoint(input, region, romantic != null && held, out point))
            {
                // A moving heroine can temporarily occlude a volume. Continue
                // feeding real time/release samples instead of inventing a hit.
                // Romantic can use another currently visible body region;
                // kiss alternatives are the original same-input-kind regions.
                if (romantic != null) regionIndex++;
                var alternative = kiss == null ? (byte)0 :
                    region == 1 ? (byte)2 : region == 10 ? (byte)12 : region == 11 ? (byte)13 : (byte)4;
                press = alternative != 0 && TryFindPoint(input, alternative, false, out point);
                if (!press) point = lastPoint;
            }
            input.FeedEditorSample(press, !press && held, point);
            held = press; lastPoint = point;
        }

        private static bool TryFindPoint(UnityRenewalSkinshipInput input, byte region, bool moving, out Vector2 result)
        {
            var camera = Get<Camera>("worldCamera");
            var rect = camera.pixelRect;
            // Keep several real screen hits, validating each against the
            // current animated model. Re-scanning the entire viewport every
            // alternating stroke can itself produce multi-second frame gaps.
            if (!positions.TryGetValue(region, out var cached))
                positions[region] = cached = new List<Vector2>();
            foreach (var point in cached)
                if ((!moving || NativeMovementSquared(point, rect) > 9) && input.ResolveEditorRegion(point) == region)
                { result = point; return true; }
            for (var y = rect.yMin + 4; y < rect.yMax; y += 8)
            for (var x = rect.xMin + 4; x < rect.xMax; x += 8)
            {
                var point = new Vector2(x, y);
                if (moving && NativeMovementSquared(point, rect) <= 9) continue;
                if (input.ResolveEditorRegion(point) != region) continue;
                if (cached.Count == 32) cached.RemoveAt(0);
                cached.Add(point); result = point; return true;
            }
            result = lastPoint;
            return false;
        }

        private static float NativeMovementSquared(Vector2 point, Rect rect)
        {
            var delta = point - lastPoint;
            return new Vector2(delta.x * 240f / rect.width, delta.y * 320f / rect.height).sqrMagnitude;
        }

        private static bool VoiceBusy() => (bool)typeof(LovePlusDemoBootstrap).GetProperty("LoverRenewalVoiceBusy", Private).GetValue(demo);
        private static T Get<T>(string name) => (T)typeof(LovePlusDemoBootstrap).GetField(name, Private).GetValue(demo);
        private static void Set(string name, object value) => typeof(LovePlusDemoBootstrap).GetField(name, Private).SetValue(demo, value);
        private static object Call(string name, params object[] args) => typeof(LovePlusDemoBootstrap).GetMethods(Private)
            .Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(demo, args);
        private static bool ClickVisibleChoice(Button button)
        {
            Canvas.ForceUpdateCanvases();
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var rect = (RectTransform)button.transform;
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
                button = PointerEventData.InputButton.Left
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<Button>() != button) return false;
            pointer.pointerCurrentRaycast = hits[0];
            if (button.name == "Later Time" || button.name == "Earlier Time")
            {
                SetAppointmentArrowHeld(rect, true);
                SetAppointmentArrowHeld(rect, false);
                return true;
            }
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            return true;
        }

        private static void SetAppointmentArrowHeld(RectTransform arrow, bool held)
        {
            var pointer = new PointerEventData(EventSystem.current) { pointerId = 1, button = PointerEventData.InputButton.Left };
            if (held) ExecuteEvents.Execute(arrow.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            else ExecuteEvents.Execute(arrow.gameObject, pointer, ExecuteEvents.pointerUpHandler);
        }

        private static void CaptureInvitationMap(GameObject map, string name) =>
            LovePlusScenarioCapture.Capture(demo, output, name, 720, 1280,
                verify: () => LovePlusLoverHomeUiSmokeTest.VerifyTownMapRender(map));

        private static void Capture(string name) => Capture(name, null);

        private static void Capture(string name, Action verify)
        {
            if (!reportedDateUi) { LovePlusScenarioCapture.Capture(demo, output, name, 720, 1280, verify: verify); return; }
            foreach (var height in new[] { 1280, 1592 })
                LovePlusScenarioCapture.Capture(demo, output, height == 1280 ? name : name + "-1592", 720, height,
                    verify: () => { verify?.Invoke(); VerifyReportedDateVisibleUi(); });
        }
        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert ||
                message.StartsWith("LOVEPLUS_LOVER_DATE_START_FAILED:", StringComparison.Ordinal))
                if (failure == null) failure = message + "\n" + stack;
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Finish()
        {
            if (stopping) return;
            stopping = true; EditorApplication.update -= Tick;
            (freeTimeProof as IDisposable)?.Dispose(); freeTimeProof = null;
            EditorApplication.isPlaying = false;
        }
    }
}
