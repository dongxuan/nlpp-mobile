using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    public enum ScenarioRuntimeStatus
    {
        Idle,
        Ready,
        Running,
        DebugPaused,
        Suspended,
        Completed,
        Faulted
    }

    public interface IScenarioDispatchHandler
    {
        ScenarioCommandResult Execute(ScenarioRuntime runtime, ScenarioOperation operation);
    }

    public sealed class ScenarioRuntime
    {
        private const int OriginalMaximumTokenCallDepth = 255;
        private readonly NativeCommandRegistry commands;
        private readonly IScenarioDispatchHandler dispatchHandler;
        private readonly IScenarioScriptResolver scriptResolver;
        private readonly ScenarioExecutionSlots slots;
        private readonly Stack<ScenarioCallFrame> callStack = new Stack<ScenarioCallFrame>();
        private readonly ScenarioLocalContext[] localContexts =
            new ScenarioLocalContext[ScenarioLocalContextLimits.LoadedObjectCount];
        private ScenarioLocalContext localContext;
        private readonly Dictionary<string, ScenarioBasicBlock> blocks =
            new Dictionary<string, ScenarioBasicBlock>(StringComparer.Ordinal);
        private readonly Dictionary<int, uint> operationResults = new Dictionary<int, uint>();
        private readonly Dictionary<int, uint> slotSnapshots = new Dictionary<int, uint>();
        private readonly List<uint> registeredAsyncCommands = new List<uint>();
        private readonly IReadOnlyList<uint> registeredAsyncView;
        private bool preserveAsyncCommandsOnResume;

        private ScenarioObjectIr scenarioObject;
        private int currentEntrySelector = -1;
        private ScenarioBasicBlock currentBlock;
        private int operationIndex;
        private uint accumulator;
        private uint conditionFlag;
        private uint blockInputAccumulator;
        private uint blockInputConditionFlag;
        private int pendingResultSourceOffset;
        private uint pendingNativeReturnValue;
        private bool pendingPreserveNativeReturnValue;
        private Exception pendingDebugException;
        private ScenarioOperation currentDebugOperation;
        private ScenarioTerminator currentDebugTerminator;

        public ScenarioRuntime(
            ScenarioGameState gameState,
            NativeCommandRegistry commands,
            IScenarioDispatchHandler dispatchHandler = null,
            IScenarioScriptResolver scriptResolver = null)
        {
            GameState = gameState ?? throw new ArgumentNullException(nameof(gameState));
            this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
            this.dispatchHandler = dispatchHandler;
            this.scriptResolver = scriptResolver;
            slots = new ScenarioExecutionSlots(GameState);
            Debugger = new ScenarioRuntimeDebugger();
            registeredAsyncView = registeredAsyncCommands.AsReadOnly();
        }

        public ScenarioGameState GameState { get; }
        internal bool HasScriptCallback => scriptResolver != null;
        internal LovePlusMiniGameScriptProcess MiniGameScriptProcess { get; set; }
        // ScriptProcess +0x248 (native 304/305/306). This is transient query
        // state, shared by nested scripts, not the currently rendered girl.
        public ulong CommandTalkScriptToken { get; set; }
        //Ordinary RTM query caches share this VM and its nested calls. They
        //are not a DatePlay owner or persistent player native-value keys.
        public LovePlusLoverOrdinaryEventSession LoverOrdinaryEvents { get; internal set; }
        public ScenarioUniqueRandom UniqueRandom => LovePlusUniqueRandomCommands.ForProcess(this);
        //All producers and waiters in the same native ScriptProcess share its
        //sixteen transient slots, including successive Date stage VMs.
        public LovePlusProcessKvs ProcessKvs => LovePlusProcessKvsCommands.ForProcess(this);
        //The scene host supplies its actual script clock and player birthday.
        //No wall-clock/default birthday fallback is valid for native747.
        public Func<ScenarioUniqueRandom.Seed> UniqueRandomSeed { get; set; }

        public void BindScriptInputs(DateTime clock, LovePlusPlayerProfile profile, byte? weekday = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            //Capture values once at scene entry. Delayed/nested commands must
            //not observe another selected save or a later wall-clock reading.
            var seed = new ScenarioUniqueRandom.Seed(clock, profile.BirthMonth, profile.BirthDay);
            UniqueRandomSeed = () => seed;
            BindScriptClock(clock, weekday);
        }
        // ScriptProcess +26a belongs to the typed owner when one is bound.
        private short selectedScriptMap = -1;
        internal short SelectedScriptMap
        {
            get => (LoverScriptProcess ?? LoverDateStageContext?.Process)?.SelectedScriptMap ?? selectedScriptMap;
            set
            {
                var process = LoverScriptProcess ?? LoverDateStageContext?.Process;
                if (process == null) selectedScriptMap = value;
                else process.SelectedScriptMap = value;
            }
        }
        // ScriptProcess +50 is captured with the scene, shared by nested calls.
        public DateTime? ScriptInputClock { get; private set; }
        public byte? ScriptInputWeekday { get; private set; }
        //602494 reads the current device RTC, independently of ScriptProcess+50.
        //Hosts may supply the same live clock they use for polling; never bind
        //this to a captured event, replay or scene-entry date.
        public Func<DateTime> RealTimeClock { get; set; } = () => DateTime.Now;
        public void BindScriptClock(DateTime clock, byte? weekday = null)
        {
            ScriptInputClock = clock;
            ScriptInputWeekday = weekday ?? (byte)clock.DayOfWeek;
            ScriptClockHour = (byte)clock.Hour;
        }
        // Bound by the ScriptProcess owner before Start; nested scripts retain
        // the same input record. Isolated/replay hosts must not query live state.
        public Func<ulong> CommandTalkSearch { get; set; }
        // Null for unbound/isolated hosts; nested scripts share this original
        // ScriptProcess input snapshot. Background starts at -1 per process.
        public LovePlusFriendSpotVisitContext SpotVisitContext { get; set; }
        public LovePlusItemSpriteProcess ItemSpriteProcess { get; set; }
        public LovePlusLoverSkinshipHost LoverSkinshipHost { get; set; }
        // Original request0x74 carries the host's calendar date; gallery and
        // standalone VMs without that owner leave it explicitly unavailable.
        public DateTime? QuestCompletionDate { get; set; }
        public int? LoverHistoryGirl { get; set; }
        public DateTime? LoverHistoryDate { get; set; }
        public int ScriptBackground { get; set; } = -1;
        // Strict reconstruction checks must not count guessed portable state writes as implementation.
        public bool RejectGenericPortableCommands { get; set; }
        public LovePlusLoverDateStageContext LoverDateStageContext { get; set; }
        internal LovePlusLoverAppointmentState ScriptAppointments { get; set; }
        public LovePlusLoverScriptProcessState LoverScriptProcess { get; set; }
        public LovePlusTravelDreamSession TravelDream { get; internal set; }
        public LovePlusFoodInputSession FoodInput { get; internal set; }
        public LovePlusLegacySkinshipResources LegacySkinshipResources { get; internal set; }
        public LovePlusLoverScriptTextCommands ScriptTextCommands { get; set; }
        public LovePlusScriptCallingNameVoice CallingNameVoice { get; internal set; }
        //ScriptProcess+57; null when the launching host supplied no clock.
        public byte? ScriptClockHour { get; set; }
        // ScriptProcess+5c is a full word captured when the stage starts.
        // A later global weather change does not implicitly rewrite this copy.
        public uint? ScriptWeather { get; set; }
        public ScenarioRuntimeStatus Status { get; private set; } = ScenarioRuntimeStatus.Idle;
        public ScenarioAsyncTicket PendingTicket { get; private set; }
        // Original VM+1c28 / byte count+1daa. This is an ordered registration
        // list, including duplicates and successful no-op commands, not a
        // query of whether any rendered subsystem currently looks busy.
        public IReadOnlyList<uint> RegisteredAsyncCommands => registeredAsyncView;
        // ScriptProcess+29c is written only by arity1 native752. Keep a known
        // value across nested/root calls in this VM owner. A fresh unbound
        // process does not invent its unaudited constructor value.
        public uint? MotionWaitThresholdMilliseconds { get; internal set; }
        // ScriptProcess constructor/cleanup +27c, cleared by state7 completion.
        public short MotionTaskSelector { get; internal set; } = -1;
        // ScriptProcess+306/+2a4. Only a matching 0x7c start message clears it.
        public bool MotionStartPending { get; private set; }
        private int motionStartFilter;
        // A ready actor can start while 50 still holds its model ticket. Only
        // that request can leave a receipt for 751 in the resumed VM slice.
        internal uint MotionRequestVersion { get; private set; }
        private int? modelTaskStart;

        internal void BeginMotionRequest()
        {
            MotionRequestVersion++;
            modelTaskStart = null;
        }

        internal void RecordModelTaskStart(uint version, int index)
        {
            if (version == MotionRequestVersion && index >= 0 &&
                PendingTicket?.MotionWaitKind == ScenarioMotionWaitKind.ModelTask)
                modelTaskStart = index;
        }

        internal void ArmMotionStart(int raw)
        {
            motionStartFilter = raw < 0 ? -1 : 0;
            MotionStartPending = true;
            if (modelTaskStart is int index) ObserveNativeMotionStart(index);
            modelTaskStart = null;
        }

        public void ObserveNativeMotionStart(int motionListIndex)
        {
            if (MotionStartPending && (motionStartFilter == -1 || motionStartFilter == motionListIndex))
                MotionStartPending = false;
        }
        // ScriptProcess+28c is distinct from the current actor's mouth writer.
        private uint standaloneLipSyncMode;
        public uint ScriptLipSyncMode =>
            LovePlusScriptProcessCommands.GetProcess(this)?.LipSyncMode ?? standaloneLipSyncMode;

        internal void SetScriptLipSyncMode(LovePlusLoverScriptProcessState process, uint mode)
        {
            if (process != null) process.LipSyncMode = mode;
            else standaloneLipSyncMode = mode;
        }
        public uint ReturnValue { get; private set; }
        public Exception Error { get; private set; }
        public int ExecutedSteps { get; private set; }
        public int ObjectIndex => scenarioObject?.index ?? -1;
        public int CurrentEntrySelector => currentEntrySelector;
        public ScenarioObjectIr CurrentScenarioObject => scenarioObject;
        public string CurrentBlockLabel => currentBlock?.label;
        public int CurrentBlockOffset => currentBlock?.offset ?? -1;
        public int TokenCallDepth => callStack.Count;

        public IReadOnlyList<(ScenarioObjectIr Object, int EntrySelector)> CaptureCallChain()
        {
            var chain = new List<(ScenarioObjectIr Object, int EntrySelector)>(callStack.Count + 1);
            foreach (var frame in callStack.Reverse())
                if (frame.ScenarioObject != null) chain.Add((frame.ScenarioObject, frame.EntrySelector));
            if (scenarioObject != null) chain.Add((scenarioObject, currentEntrySelector));
            return chain;
        }
        public ScenarioRuntimeDebugger Debugger { get; }
        public ScenarioDebugPause CurrentDebugPause { get; private set; }
        public ScenarioOperation CurrentDebugOperation => currentDebugOperation;

        public bool IsExecutingRoute(ulong route)
        {
            if (Status is ScenarioRuntimeStatus.Idle or ScenarioRuntimeStatus.Completed or ScenarioRuntimeStatus.Faulted)
                return false;
            if (scenarioObject?.route?.Key == route) return true;
            foreach (var frame in callStack)
                if (frame.ScenarioObject?.route?.Key == route) return true;
            return false;
        }

        public event Action<ScenarioObjectIr, int, IReadOnlyList<uint>> ExecutionStarted;
        public event Action<ScenarioOperation> OperationExecuting;
        public event Action<ScenarioOperation> OperationExecuted;
        public event Action<ScenarioOperation, Exception> OperationFailed;
        public event Action<ScenarioTerminator> TerminatorExecuting;
        public event Action<ScenarioTerminator> TerminatorExecuted;
        public event Action<ScenarioTerminator, Exception> TerminatorFailed;
        public event Action<ScenarioOperation> OperationSkipped;
        public event Action<ScenarioDebugPause> ExecutionDebugPaused;
        public event Action<NativeCommandContext> NativeCommandStarted;
        public event Action<NativeCommandContext, ScenarioCommandResult> NativeCommandExecuted;
        public event Action<NativeCommandContext, Exception> NativeCommandFailed;
        public event Action<ScenarioOperation, ScenarioObjectIr> ScriptCallStarted;
        public event Action<ScenarioObjectIr, uint> ScriptCallReturned;
        public event Action<ScenarioAsyncTicket, uint> ExecutionResumed;
        // State owners finalize before host completion observers publish/save the result.
        public event Action<uint, int> ExecutionFinalizing;
        public event Action<uint, int> ExecutionCompleted;
        public event Action<Exception> ExecutionFaulted;

        public ScenarioRuntimeStatus Start(
            ScenarioObjectIr value,
            int entrySelector = 0,
            IReadOnlyList<uint> arguments = null,
            int stepBudget = 100000)
        {
            if (Status == ScenarioRuntimeStatus.Running ||
                Status == ScenarioRuntimeStatus.DebugPaused ||
                Status == ScenarioRuntimeStatus.Suspended)
            {
                throw new InvalidOperationException("Cannot replace an active ScenarioRuntime execution.");
            }

            BeginMotionRequest();
            LovePlusProcessPersonEyesCommands.BeginRoot(this);
            slots.Reset(arguments);
            CallingNameVoice?.ResetProcess();
            callStack.Clear();
            registeredAsyncCommands.Clear();
            preserveAsyncCommandsOnResume = false;
            CommandTalkScriptToken = 0;
            operationResults.Clear();
            slotSnapshots.Clear();
            accumulator = 0;
            conditionFlag = 0;
            ReturnValue = 0;
            Error = null;
            pendingDebugException = null;
            currentDebugOperation = null;
            currentDebugTerminator = null;
            CurrentDebugPause = null;
            Debugger.ResetExecution();
            PendingTicket = null;
            pendingResultSourceOffset = -1;
            pendingNativeReturnValue = 0;
            pendingPreserveNativeReturnValue = false;
            ExecutedSteps = 0;
            for (var index = 0; index < localContexts.Length; index++)
                localContexts[index] = new ScenarioLocalContext();
            localContext = localContexts[0];
            localContext.Bind(value);
            slots.BindLocals(localContext);
            SelectObject(value ?? throw new ArgumentNullException(nameof(value)), entrySelector);
            LovePlusProcessSelectionLogCommands.ResetRoot(this);
            LovePlusProcessRichTextCommands.BeginAdmittedRoot(this);
            LovePlusCallingNameCommands.BeginAdmittedRoot(this);
            LovePlusProcessPersonEyesCommands.ResolveRoot(this);
            LovePlusScriptRandomCommands.ResetForAdmittedRoot(this);
            LovePlusAudioProcessCommands.BeginAdmittedRoot(this);
            // The new attempt must report its own admission failure even if the previous root faulted.
            Status = ScenarioRuntimeStatus.Ready;
            try
            {
                standaloneLipSyncMode = 0;
                LovePlusScriptProcessCommands.BeginAdmittedRoot(this);
                LovePlusScenarioTouchCommands.BeginAdmittedRoot(this);
            }
            catch (Exception exception)
            {
                return ReportExternalFailure(exception);
            }
            ExecutionStarted?.Invoke(
                scenarioObject,
                entrySelector,
                arguments ?? Array.Empty<uint>());
            return Run(stepBudget);
        }

        public ScenarioRuntimeStatus Run(int stepBudget = 100000)
        {
            if (stepBudget <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stepBudget));
            }
            if (Status != ScenarioRuntimeStatus.Ready && Status != ScenarioRuntimeStatus.Running)
            {
                return Status;
            }

            Status = ScenarioRuntimeStatus.Running;
            var startingStepCount = ExecutedSteps;
            try
            {
                while (Status == ScenarioRuntimeStatus.Running)
                {
                    if (ExecutedSteps - startingStepCount >= stepBudget)
                    {
                        throw new InvalidOperationException(
                            $"Scenario step budget {stepBudget} was exhausted at {CurrentBlockLabel}.");
                    }

                    var operations = currentBlock.operations ?? Array.Empty<ScenarioOperation>();
                    if (operationIndex < operations.Length)
                    {
                        var operation = operations[operationIndex];
                        ScenarioDebugLocation location = null;
                        if (Debugger.HasActiveBeforeChecks)
                        {
                            location = CreateDebugLocation(operation);
                            if (TryPauseBefore(location, operation, null))
                            {
                                break;
                            }
                        }
                        else
                        {
                            Debugger.NoteEntryObserved();
                        }
                        operationIndex++;
                        OperationExecuting?.Invoke(operation);
                        if (Status == ScenarioRuntimeStatus.Faulted) break;
                        try
                        {
                            ExecuteOperation(operation);
                        }
                        catch (Exception exception)
                        {
                            OperationFailed?.Invoke(operation, exception);
                            if (Debugger.PauseOnError &&
                                TryPauseOnError(location ?? CreateDebugLocation(operation), operation, null, exception))
                            {
                                break;
                            }
                            throw;
                        }
                        OperationExecuted?.Invoke(operation);
                        ExecutedSteps++;
                        continue;
                    }

                    var terminator = currentBlock.terminator;
                    ScenarioDebugLocation terminatorLocation = null;
                    if (Debugger.HasActiveBeforeChecks)
                    {
                        terminatorLocation = CreateDebugLocation(terminator);
                        if (TryPauseBefore(terminatorLocation, null, terminator))
                        {
                            break;
                        }
                    }
                    else
                    {
                        Debugger.NoteEntryObserved();
                    }
                    TerminatorExecuting?.Invoke(terminator);
                    if (Status == ScenarioRuntimeStatus.Faulted) break;
                    try
                    {
                        ExecuteTerminator(terminator);
                    }
                    catch (Exception exception)
                    {
                        TerminatorFailed?.Invoke(terminator, exception);
                        if (Debugger.PauseOnError &&
                            TryPauseOnError(
                                terminatorLocation ?? CreateDebugLocation(terminator), null, terminator, exception))
                        {
                            break;
                        }
                        throw;
                    }
                    TerminatorExecuted?.Invoke(terminator);
                    ExecutedSteps++;
                }
            }
            catch (Exception exception)
            {
                ReportExternalFailure(exception);
            }

            return Status;
        }

        // Presentation and input owners can fail while the VM is suspended or
        // inside a synchronous command callback. Invalidate its ticket before
        // the host rolls back those owners, and retain the first failure.
        public ScenarioRuntimeStatus ReportExternalFailure(Exception exception)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));
            if (Status == ScenarioRuntimeStatus.Faulted) return Status;
            Status = ScenarioRuntimeStatus.Faulted;
            PendingTicket = null;
            registeredAsyncCommands.Clear();
            preserveAsyncCommandsOnResume = false;
            pendingResultSourceOffset = -1;
            pendingNativeReturnValue = 0;
            pendingPreserveNativeReturnValue = false;
            MotionTaskSelector = -1;
            MotionStartPending = false;
            Error = Error ?? exception;
            pendingDebugException = null;
            CurrentDebugPause = null;
            currentDebugOperation = null;
            currentDebugTerminator = null;
            LovePlusCallingNameCommands.EndRoot(this);
            LovePlusFashionFeedbackCheckCommands.AbortRoot(this);
            LovePlusPhotoExhibitionTask.Retire(this);
            ExecutionFaulted?.Invoke(Error);
            return Status;
        }

        public ScenarioRuntimeStatus ResumeDebug(
            ScenarioDebugRunMode mode = ScenarioDebugRunMode.Continue,
            int stepBudget = 100000)
        {
            if (Status != ScenarioRuntimeStatus.DebugPaused || CurrentDebugPause == null)
            {
                throw new InvalidOperationException("ScenarioRuntime is not debug-paused.");
            }
            if (pendingDebugException != null)
            {
                var exception = pendingDebugException;
                pendingDebugException = null;
                CurrentDebugPause = null;
                currentDebugOperation = null;
                currentDebugTerminator = null;
                Status = ScenarioRuntimeStatus.Faulted;
                PendingTicket = null;
                Error = exception;
                LovePlusCallingNameCommands.EndRoot(this);
                LovePlusFashionFeedbackCheckCommands.AbortRoot(this);
                ExecutionFaulted?.Invoke(exception);
                return Status;
            }

            Debugger.ResumeFrom(CurrentDebugPause.location, mode);
            CurrentDebugPause = null;
            currentDebugOperation = null;
            currentDebugTerminator = null;
            Status = ScenarioRuntimeStatus.Ready;
            return Run(stepBudget);
        }

        public ScenarioRuntimeStatus SkipCurrentDebugOperation(
            uint returnValue = 0,
            int stepBudget = 100000)
        {
            if (Status != ScenarioRuntimeStatus.DebugPaused ||
                CurrentDebugPause == null || currentDebugOperation == null ||
                currentDebugTerminator != null || pendingDebugException != null)
            {
                throw new InvalidOperationException(
                    "Only a debug-paused operation may be skipped.");
            }

            var operation = currentDebugOperation;
            operationIndex++;
            AcceptOperationResult(operation, ScenarioCommandResult.Completed(returnValue));
            ExecutedSteps++;
            OperationSkipped?.Invoke(operation);
            Debugger.ResumeAfterSkip();
            CurrentDebugPause = null;
            currentDebugOperation = null;
            Status = ScenarioRuntimeStatus.Ready;
            return Run(stepBudget);
        }

        public ScenarioRuntimeDebugSnapshot CaptureDebugSnapshot()
        {
            var arguments = slots.CaptureArguments();
            var locals = slots.CaptureLocals();
            return new ScenarioRuntimeDebugSnapshot
            {
                status = Status.ToString().ToLowerInvariant(),
                pause = CurrentDebugPause,
                location = CurrentDebugPause?.location ?? PeekDebugLocation(),
                accumulator = accumulator,
                condition = conditionFlag,
                arguments = arguments.OrderBy(pair => pair.Key)
                    .Select(pair => Slot("argument", pair.Key, pair.Value)).ToArray(),
                locals = locals.OrderBy(pair => pair.Key)
                    .Select(pair => Slot("local", pair.Key, pair.Value)).ToArray(),
                globals = GameState.SnapshotGlobals()
                    .Select((value, slot) => Slot("global", slot, value)).ToArray(),
                callStack = callStack.Select(frame => new ScenarioDebugCallFrameSnapshot
                {
                    objectIndex = frame.ScenarioObject?.index ?? -1,
                    block = frame.BlockLabel,
                    nextOperationIndex = frame.OperationIndex,
                    dispatchSourceOffset = frame.DispatchSourceOffset,
                    condition = frame.ConditionFlag
                }).ToArray(),
                pendingTicket = PendingTicket?.ToString(),
                error = (pendingDebugException ?? Error)?.Message,
                executedSteps = ExecutedSteps
            };
        }

        public ScenarioRuntimeStatus Resume(
            ScenarioAsyncTicket ticket,
            uint returnValue = 0,
            int stepBudget = 100000)
        {
            if (PendingTicket?.Kind == ScenarioTicketKind.MiniGameScriptCall)
                throw new InvalidOperationException("A minigame script must be resumed by its response owner.");
            return ResumeTicket(ticket, returnValue, stepBudget);
        }

        private ScenarioRuntimeStatus ResumeTicket(ScenarioAsyncTicket ticket, uint returnValue, int stepBudget)
        {
            if (Status != ScenarioRuntimeStatus.Suspended || PendingTicket == null)
            {
                throw new InvalidOperationException("ScenarioRuntime is not suspended.");
            }
            if (!ReferenceEquals(ticket, PendingTicket) && ticket?.Id != PendingTicket.Id)
            {
                throw new InvalidOperationException(
                    $"Cannot resume {PendingTicket} with unrelated ticket {ticket?.ToString() ?? "<null>"}.");
            }

            var resumedTicket = PendingTicket;
            ApplyResumeValueBinding(resumedTicket, returnValue);
            ExecutionResumed?.Invoke(resumedTicket, returnValue);
            if (Status == ScenarioRuntimeStatus.Faulted) return Status;
            var operationResult = pendingPreserveNativeReturnValue ||
                resumedTicket.ResumeValueBinding == ScenarioResumeValueBinding.ArgumentSlot0
                ? pendingNativeReturnValue : returnValue;
            operationResults[pendingResultSourceOffset] = operationResult;
            accumulator = operationResult;
            PendingTicket = null;
            pendingResultSourceOffset = -1;
            pendingNativeReturnValue = 0;
            pendingPreserveNativeReturnValue = false;
            if (resumedTicket.Kind == ScenarioTicketKind.Motion && resumedTicket.MotionWaitKind == ScenarioMotionWaitKind.ModelTask)
                MotionTaskSelector = -1;
            //Original menu completion3e9af0 forces Process state3 even when
            //an earlier screen predicate is busy (Quiz and electronics).
            BeginNativeAsyncSlice();
            Status = ScenarioRuntimeStatus.Ready;
            return Run(stepBudget);
        }

        //3f46f8 enters the ordinary touch script from a suspended dialogue.
        //Keep the same call frame and local context so RETURN resumes its caller.
        public ScenarioRuntimeStatus ResumeDialogueWithScriptCall(ScenarioAsyncTicket ticket, ulong token,
            int stepBudget = 100000)
        {
            if (Status != ScenarioRuntimeStatus.Suspended || ticket == null ||
                !ReferenceEquals(ticket, PendingTicket) || ticket.Kind != ScenarioTicketKind.Dialogue)
                throw new InvalidOperationException("Only the current dialogue can accept an interaction script.");
            return ResumeWithScriptCall(ticket, token, stepBudget, null);
        }

        internal ScenarioRuntimeStatus ResumeMiniGameWithScriptCall(ScenarioAsyncTicket ticket, ulong token)
        {
            if (Status != ScenarioRuntimeStatus.Suspended || ticket == null ||
                !ReferenceEquals(ticket, PendingTicket) || ticket.Kind != ScenarioTicketKind.MiniGameScriptCall)
                throw new InvalidOperationException("Only the current minigame wait can accept a response script.");
            return token == 0
                ? ResumeTicket(ticket, pendingNativeReturnValue, 100000)
                : ResumeWithScriptCall(ticket, token, 100000, pendingNativeReturnValue);
        }

        private ScenarioRuntimeStatus ResumeWithScriptCall(ScenarioAsyncTicket ticket, ulong token, int stepBudget,
            uint? nativeResult)
        {
            var operation = TokenCall(token, pendingResultSourceOffset);
            //Resolve first so an unavailable route leaves the waiting operation intact.
            var target = ValidateTokenCall(operation);
            ResolveLocalContext(target);
            operationResults[pendingResultSourceOffset] = nativeResult ?? 0;
            accumulator = nativeResult ?? 0;
            PendingTicket = null;
            pendingResultSourceOffset = -1;
            pendingNativeReturnValue = 0;
            pendingPreserveNativeReturnValue = false;
            Status = ScenarioRuntimeStatus.Ready;
            try
            {
                ExecutionResumed?.Invoke(ticket, nativeResult ?? 0);
                if (Status == ScenarioRuntimeStatus.Faulted) return Status;
                EnterTokenCall(operation, target, nativeResult);
                BeginNativeAsyncSlice();
            }
            catch (Exception exception)
            {
                return ReportExternalFailure(exception);
            }
            return Run(stepBudget);
        }

        private void ApplyResumeValueBinding(ScenarioAsyncTicket ticket, uint returnValue)
        {
            if (ticket.Kind == ScenarioTicketKind.Choice)
            {
                if (!ticket.HasValidChoiceCount)
                {
                    throw new InvalidOperationException(
                        "Choice result has an invalid candidate count for " + ticket.ChoiceListKind + ".");
                }
                var maximum = ticket.ChoiceResultEncoding ==
                    ScenarioChoiceResultEncoding.ZeroBased
                    ? ticket.Payload - 1u
                    : ticket.Payload;
                var minimum = ticket.ChoiceResultEncoding ==
                    ScenarioChoiceResultEncoding.ZeroBased ? 0u : 1u;
                if (returnValue < minimum || returnValue > maximum)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(returnValue),
                        returnValue,
                        $"Choice selection must use the {ticket.ChoiceResultEncoding} range " +
                        $"{minimum}..{maximum}.");
                }
            }

            switch (ticket.ResumeValueBinding)
            {
                case ScenarioResumeValueBinding.OperationResult:
                    return;
                case ScenarioResumeValueBinding.ArgumentSlot0AndOperationResult:
                case ScenarioResumeValueBinding.ArgumentSlot0:
                    if (ticket.Kind != ScenarioTicketKind.Choice)
                    {
                        throw new InvalidOperationException(
                            "Argument[0] result binding requires a choice ticket.");
                    }
                    slots.WriteArgumentFromHost(0, returnValue);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(ticket.ResumeValueBinding), ticket.ResumeValueBinding, null);
            }
        }

        private bool TryPauseBefore(
            ScenarioDebugLocation location,
            ScenarioOperation operation,
            ScenarioTerminator terminator)
        {
            if (!Debugger.TryPauseBefore(location, out var reason))
            {
                return false;
            }
            PauseDebug(reason, location, operation, terminator, null);
            return true;
        }

        private bool TryPauseOnError(
            ScenarioDebugLocation location,
            ScenarioOperation operation,
            ScenarioTerminator terminator,
            Exception exception)
        {
            if (Status == ScenarioRuntimeStatus.Faulted || !Debugger.PauseOnError)
            {
                return false;
            }
            pendingDebugException = exception;
            Error = exception;
            PauseDebug(
                ScenarioDebugPauseReason.ErrorBreakpoint,
                location,
                operation,
                terminator,
                exception);
            return true;
        }

        private void PauseDebug(
            ScenarioDebugPauseReason reason,
            ScenarioDebugLocation location,
            ScenarioOperation operation,
            ScenarioTerminator terminator,
            Exception exception)
        {
            currentDebugOperation = operation;
            currentDebugTerminator = terminator;
            CurrentDebugPause = new ScenarioDebugPause
            {
                reason = reason,
                location = location,
                message = exception?.Message ?? reason.ToString(),
                exceptionType = exception?.GetType().FullName
            };
            Status = ScenarioRuntimeStatus.DebugPaused;
            ExecutionDebugPaused?.Invoke(CurrentDebugPause);
        }

        private ScenarioDebugLocation PeekDebugLocation()
        {
            if (currentBlock == null)
            {
                return null;
            }
            var operations = currentBlock.operations ?? Array.Empty<ScenarioOperation>();
            return operationIndex < operations.Length
                ? CreateDebugLocation(operations[operationIndex])
                : CreateDebugLocation(currentBlock.terminator);
        }

        private ScenarioDebugLocation CreateDebugLocation(ScenarioOperation operation)
        {
            var sourceOffsets = operation?.source_offsets ?? Array.Empty<int>();
            return new ScenarioDebugLocation
            {
                objectIndex = ObjectIndex,
                block = CurrentBlockLabel,
                sourceOffset = sourceOffsets.Length > 0 ? sourceOffsets[0] : CurrentBlockOffset,
                sourceOffsets = (int[])sourceOffsets.Clone(),
                operation = operation?.op ?? "missing_operation",
                functionId = operation?.function_id ?? 0,
                function = operation?.function ?? operation?.op,
                token = operation?.token_hex,
                tokenDepth = TokenCallDepth,
                step = ExecutedSteps
            };
        }

        private ScenarioDebugLocation CreateDebugLocation(ScenarioTerminator terminator) =>
            new ScenarioDebugLocation
            {
                objectIndex = ObjectIndex,
                block = CurrentBlockLabel,
                sourceOffset = CurrentBlockOffset,
                sourceOffsets = CurrentBlockOffset < 0
                    ? Array.Empty<int>()
                    : new[] { CurrentBlockOffset },
                operation = "terminator_" + (terminator?.op ?? "missing"),
                function = terminator?.op,
                isTerminator = true,
                tokenDepth = TokenCallDepth,
                step = ExecutedSteps
            };

        private static ScenarioDebugSlotValue Slot(
            string domain,
            int slot,
            uint value) => new ScenarioDebugSlotValue
            {
                domain = domain,
                slot = slot,
                value = value
            };

        private void ExecuteOperation(ScenarioOperation operation)
        {
            if (operation == null)
            {
                throw new FormatException($"Null operation in {CurrentBlockLabel}.");
            }

            switch (operation.op)
            {
                case "slot_snapshot":
                {
                    var sourceOffset = RequireOperationSourceOffset(operation);
                    accumulator = slots.Read(operation.domain, operation.slot);
                    slotSnapshots[sourceOffset] = accumulator;
                    break;
                }
                case "slot_write":
                    slots.Write(operation.domain, operation.slot, Evaluate(operation.value));
                    break;
                case "drop_stack":
                    break;
                case "call_native":
                    ExecuteNative(operation);
                    break;
                case "dispatch_id":
                case "dispatch_id_group":
                    ExecuteDispatch(operation);
                    break;
                case "dispatch_token64":
                    ExecuteTokenCall(operation);
                    break;
                case "raw_instruction":
                    throw new NotSupportedException("Scenario IR contains an unrecovered raw instruction.");
                default:
                    throw new NotSupportedException($"Unsupported Scenario IR operation: {operation.op}");
            }
        }

        private void ExecuteNative(ScenarioOperation operation)
        {
            var values = new uint[operation.arguments?.Length ?? 0];
            for (var index = 0; index < values.Length; index++)
            {
                values[index] = Evaluate(operation.arguments[index].value);
            }
            if (values.Length != operation.argument_count)
            {
                throw new FormatException(
                    $"Native call {operation.function_id} declares {operation.argument_count} arguments, parsed {values.Length}.");
            }

            var context = new NativeCommandContext(this, operation, values);
            NativeCommandStarted?.Invoke(context);
            if (Status == ScenarioRuntimeStatus.Faulted) return;
            ScenarioCommandResult result;
            try
            {
                result = commands.Execute(context);
                if (Status == ScenarioRuntimeStatus.Faulted) return;
                var registeredNative = unchecked((uint)operation.function_id);
                if ((context.RegistersSceneAsyncCommand || LovePlusNativeAsyncRegistration.IsRegistered(registeredNative) ||
                    (registeredNative == 558 && MiniGameScriptProcess != null)) &&
                    registeredAsyncCommands.Count < LovePlusNativeAsyncRegistration.Capacity)
                    registeredAsyncCommands.Add(registeredNative);
                if (context.CompleteAfterAsyncRegistration != null)
                    result = context.CompleteAfterAsyncRegistration();
            }
            catch (Exception exception)
            {
                NativeCommandFailed?.Invoke(context, exception);
                throw;
            }
            if (Status == ScenarioRuntimeStatus.Faulted) return;
            var native = unchecked((uint)operation.function_id);
            NativeCommandExecuted?.Invoke(context, result);
            if (Status == ScenarioRuntimeStatus.Faulted) return;
            if (result.Ticket?.Kind == ScenarioTicketKind.EndScriptProcess)
            {
                callStack.Clear();
                registeredAsyncCommands.Clear();
                preserveAsyncCommandsOnResume = false;
                CompleteExecution(result.ReturnValue);
                return;
            }
            if (native == 1 || result.CompletesNativeAsyncSlice || (result.IsSuspended &&
                (native == 20 || native == 21 || native == 31 || native == 50 || native == 51 ||
                 context.CompleteAfterAsyncRegistration != null)))
            {
                // 3f46f8 selects a specialized wait after a blocking native or
                // cmdAllWait, not only after native1. Other portable ticket
                // kinds do not establish that original scene result3. Only
                // these four states preserve a multi-command list for one VM
                // continuation (+304); the generic state6 does not.
                var last = registeredAsyncCommands.Count == 0 ? 0u :
                    registeredAsyncCommands[registeredAsyncCommands.Count - 1];
                preserveAsyncCommandsOnResume = result.Ticket?.Kind != ScenarioTicketKind.Choice &&
                    registeredAsyncCommands.Count > 1 &&
                    (last == 20 || last == 21 || last == 50 || last == 51);
                // The portable host can elide an already-completed all-wait
                // or audited native wait. Still cross its VM slice boundary;
                // custom immediate handlers do not imply such a boundary.
                if ((native == 1 || result.CompletesNativeAsyncSlice) && !result.IsSuspended) BeginNativeAsyncSlice();
            }
            AcceptOperationResult(operation, result);
        }

        private void BeginNativeAsyncSlice()
        {
            // 3ea3ac -> 6eff90. Debug pauses and nested calls are within the
            // same slice and must not reset this scene-owned VM list.
            if (!preserveAsyncCommandsOnResume) registeredAsyncCommands.Clear();
            preserveAsyncCommandsOnResume = false;
        }

        private void ExecuteDispatch(ScenarioOperation operation)
        {
            if (dispatchHandler == null)
            {
                throw new NotSupportedException(
                    $"{operation.op} reached without a registered IScenarioDispatchHandler.");
            }

            AcceptOperationResult(operation, dispatchHandler.Execute(this, operation));
        }

        private void ExecuteTokenCall(ScenarioOperation operation) => EnterTokenCall(operation, ValidateTokenCall(operation));

        private ScenarioObjectIr ValidateTokenCall(ScenarioOperation operation)
        {
            if (scriptResolver == null)
            {
                throw new NotSupportedException(
                    $"DISPATCH_TOKEN64 {operation.token_hex ?? "<missing>"} reached without an IScenarioScriptResolver.");
            }
            if (callStack.Count >= OriginalMaximumTokenCallDepth)
            {
                throw new InvalidOperationException(
                    $"DISPATCH_TOKEN64 exceeded the original {OriginalMaximumTokenCallDepth}-frame call depth.");
            }
            if ((operation.target_route_low & 0xffffu) != 0 ||
                operation.entry_selector < 0 || operation.entry_selector > ushort.MaxValue)
            {
                throw new FormatException(
                    $"DISPATCH_TOKEN64 {operation.token_hex ?? "<missing>"} has invalid route fields.");
            }

            var expectedToken = ((ulong)operation.target_route_high << 32) |
                operation.target_route_low | (uint)operation.entry_selector;
            var normalizedToken = operation.token_hex?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true
                ? operation.token_hex.Substring(2)
                : operation.token_hex;
            if (string.IsNullOrEmpty(normalizedToken) ||
                !ulong.TryParse(normalizedToken, NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out var parsedToken) ||
                parsedToken != expectedToken)
            {
                throw new FormatException(
                    $"DISPATCH_TOKEN64 operand fields disagree with {operation.token_hex ?? "<missing>"}.");
            }
            if (!scriptResolver.TryResolve(
                    operation.target_route_high,
                    operation.target_route_low,
                    out var target) || target == null)
            {
                throw new FormatException(
                    $"DISPATCH_TOKEN64 {operation.token_hex} has no loaded SBN2 route target.");
            }
            target.RequireEntryBySelector(operation.entry_selector);
            return target;
        }

        private void EnterTokenCall(ScenarioOperation operation, ScenarioObjectIr target,
            uint? nativeReturnValue = null)
        {
            var targetLocals = ResolveLocalContext(target);

            callStack.Push(new ScenarioCallFrame
            {
                ScenarioObject = scenarioObject,
                EntrySelector = currentEntrySelector,
                BlockLabel = currentBlock.label,
                OperationIndex = operationIndex,
                ConditionFlag = conditionFlag,
                BlockInputAccumulator = blockInputAccumulator,
                BlockInputConditionFlag = blockInputConditionFlag,
                OperationResults = new Dictionary<int, uint>(operationResults),
                SlotSnapshots = new Dictionary<int, uint>(slotSnapshots),
                LocalContext = localContext,
                DispatchSourceOffset = RequireOperationSourceOffset(operation),
                NativeReturnValue = nativeReturnValue
            });

            operationResults.Clear();
            slotSnapshots.Clear();
            localContext = targetLocals;
            slots.BindLocals(localContext);
            SelectObject(target, operation.entry_selector);
            ScriptCallStarted?.Invoke(operation, target);
        }

        private void AcceptOperationResult(ScenarioOperation operation, ScenarioCommandResult result)
        {
            if (Status == ScenarioRuntimeStatus.Faulted) return;
            var sourceOffset = RequireOperationSourceOffset(operation);
            if (result.IsSuspended)
            {
                // A later suspension, even with the same selector, starts a new wait.
                modelTaskStart = null;
                PendingTicket = result.Ticket;
                pendingResultSourceOffset = sourceOffset;
                pendingNativeReturnValue = result.ReturnValue;
                pendingPreserveNativeReturnValue = result.PreserveNativeReturnValue;
                Status = ScenarioRuntimeStatus.Suspended;
                return;
            }

            operationResults[sourceOffset] = result.ReturnValue;
            accumulator = result.ReturnValue;
            if (result.ScriptCallToken != 0)
            {
                // 3fa2e4 -> 3ea7d4 -> derived receiver 3e85b4 -> 6ef3c4.
                // Reuse the VM frame, selector validation and return path;
                // never invoke the callee as a separate top-level scenario.
                var call = TokenCall(result.ScriptCallToken, sourceOffset);
                EnterTokenCall(call, ValidateTokenCall(call),
                    result.PreserveNativeReturnValue ? result.ReturnValue : (uint?)null);
            }
        }

        private static ScenarioOperation TokenCall(ulong token, int sourceOffset) => new ScenarioOperation
        {
            op = "dispatch_token64",
            token_hex = "0x" + token.ToString("x16", CultureInfo.InvariantCulture),
            target_route_high = (uint)(token >> 32),
            target_route_low = (uint)(token & 0xffff0000ul),
            entry_selector = (int)(token & 0xfffful),
            source_offsets = new[] { sourceOffset }
        };

        private void ExecuteTerminator(ScenarioTerminator terminator)
        {
            // Evaluate both outgoing expressions against the same immutable block
            // inputs and operation results before selecting the successor block.
            var outgoingAccumulator = Evaluate(currentBlock.state_out.accumulator);
            var outgoingConditionFlag = Evaluate(currentBlock.state_out.condition_flag) == 0 ? 0u : 1u;
            accumulator = outgoingAccumulator;
            conditionFlag = outgoingConditionFlag;

            switch (terminator.op)
            {
                case "jump":
                case "fallthrough":
                    SelectBlock(terminator.target);
                    break;
                case "jump_if":
                {
                    var branchCondition = Evaluate(terminator.condition) == 0 ? 0u : 1u;
                    if (branchCondition != conditionFlag)
                    {
                        throw new FormatException(
                            $"Block {CurrentBlockLabel} terminator condition disagrees with state_out.condition_flag.");
                    }
                    var takeTarget = (terminator.sense == "true") == (branchCondition != 0);
                    SelectBlock(takeTarget ? terminator.target : terminator.fallthrough);
                    break;
                }
                case "return":
                {
                    var value = Evaluate(terminator.value);
                    if (callStack.Count > 0)
                    {
                        ReturnFromTokenCall(value);
                        break;
                    }
                    CompleteExecution(value);
                    break;
                }
                case "end_stream":
                    if (callStack.Count > 0)
                    {
                        throw new FormatException(
                            $"Token target object {scenarioObject.index} reached END_STREAM without RETURN.");
                    }
                    CompleteExecution(accumulator);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported Scenario IR terminator: {terminator.op}");
            }
        }

        private void CompleteExecution(uint value)
        {
            ReturnValue = value;
            Status = ScenarioRuntimeStatus.Completed;
            MotionStartPending = false;
            LovePlusCallingNameCommands.EndRoot(this);
            LovePlusFashionFeedbackCheckCommands.EndRoot(this);
            LovePlusPhotoExhibitionTask.Retire(this);
            ExecutionFinalizing?.Invoke(ReturnValue, ExecutedSteps + 1);
            ExecutionCompleted?.Invoke(ReturnValue, ExecutedSteps + 1);
        }

        private void SelectBlock(string label)
        {
            if (string.IsNullOrEmpty(label) || !blocks.TryGetValue(label, out currentBlock))
            {
                throw new FormatException($"Scenario object {scenarioObject?.index} targets missing block {label ?? "<null>"}.");
            }

            operationIndex = 0;
            blockInputAccumulator = accumulator;
            blockInputConditionFlag = conditionFlag;
        }

        private void SelectObject(ScenarioObjectIr value, int entrySelector)
        {
            scenarioObject = value ?? throw new ArgumentNullException(nameof(value));
            var entry = scenarioObject.RequireEntryBySelector(entrySelector);
            currentEntrySelector = entrySelector;
            blocks.Clear();
            foreach (var block in scenarioObject.blocks ?? Array.Empty<ScenarioBasicBlock>())
            {
                if (block == null || string.IsNullOrEmpty(block.label) ||
                    block.state_out == null || block.state_out.accumulator == null ||
                    block.state_out.condition_flag == null || block.terminator == null)
                {
                    throw new FormatException(
                        $"Scenario object {scenarioObject.index} has an incomplete basic block.");
                }
                if (blocks.ContainsKey(block.label))
                {
                    throw new FormatException(
                        $"Scenario object {scenarioObject.index} repeats block {block.label}.");
                }
                blocks.Add(block.label, block);
            }
            SelectBlock(entry.target);
        }

        private void ReturnFromTokenCall(uint value)
        {
            var returnedObject = scenarioObject;
            var frame = callStack.Pop();
            scenarioObject = frame.ScenarioObject;
            currentEntrySelector = frame.EntrySelector;
            blocks.Clear();
            foreach (var block in scenarioObject.blocks ?? Array.Empty<ScenarioBasicBlock>())
            {
                blocks.Add(block.label, block);
            }
            if (!blocks.TryGetValue(frame.BlockLabel, out currentBlock))
            {
                throw new FormatException(
                    $"Token caller object {scenarioObject.index} lost block {frame.BlockLabel}.");
            }
            operationIndex = frame.OperationIndex;
            accumulator = frame.NativeReturnValue ?? value;
            conditionFlag = frame.ConditionFlag;
            blockInputAccumulator = frame.BlockInputAccumulator;
            blockInputConditionFlag = frame.BlockInputConditionFlag;
            operationResults.Clear();
            foreach (var pair in frame.OperationResults)
            {
                operationResults.Add(pair.Key, pair.Value);
            }
            operationResults[frame.DispatchSourceOffset] = frame.NativeReturnValue ?? value;
            slotSnapshots.Clear();
            foreach (var pair in frame.SlotSnapshots)
            {
                slotSnapshots.Add(pair.Key, pair.Value);
            }
            localContext = frame.LocalContext;
            slots.BindLocals(localContext);
            slots.WriteArgumentFromHost(1, value);
            ScriptCallReturned?.Invoke(returnedObject, value);
        }

        private sealed class ScenarioCallFrame
        {
            public ScenarioObjectIr ScenarioObject;
            public int EntrySelector;
            public string BlockLabel;
            public int OperationIndex;
            public uint ConditionFlag;
            public uint BlockInputAccumulator;
            public uint BlockInputConditionFlag;
            public Dictionary<int, uint> OperationResults;
            public Dictionary<int, uint> SlotSnapshots;
            public ScenarioLocalContext LocalContext;
            public int DispatchSourceOffset;
            public uint? NativeReturnValue;
        }

        private ScenarioLocalContext ResolveLocalContext(ScenarioObjectIr target)
        {
            // 6ef414..6ef550 first reuses a loaded route (selector excluded).
            foreach (var context in localContexts)
            {
                if (context.Object == target || (context.Object?.route != null && target.route != null &&
                    context.Object.route.Key == target.route.Key)) return context;
            }
            // 6ef644..6ef704 replaces the first non-active, non-ancestor slot.
            // Slot zero is the root object and is never a replacement victim.
            for (var index = 1; index < localContexts.Length; index++)
            {
                var context = localContexts[index];
                if (context == localContext || callStack.Any(frame => frame.LocalContext == context)) continue;
                context.Bind(target);
                return context;
            }
            throw new InvalidOperationException("Original script object context capacity exhausted.");
        }

        private uint Evaluate(ScenarioExpression expression)
        {
            if (expression == null)
            {
                throw new FormatException($"Missing expression in {CurrentBlockLabel}.");
            }

            switch (expression.kind)
            {
                case "constant":
                    if (expression.has_int_value)
                        return unchecked((uint)expression.int_value);
                    if (expression.value == null || expression.value.Type == JTokenType.Object ||
                        expression.value.Type == JTokenType.Array)
                    {
                        throw new FormatException("Scenario constant expression has no scalar value.");
                    }
                    return unchecked((uint)expression.value.Value<long>());
                case "block_input":
                    return expression.name == "accumulator"
                        ? blockInputAccumulator
                        : expression.name == "condition_flag"
                            ? blockInputConditionFlag
                            : throw new NotSupportedException($"Unsupported block input: {expression.name}");
                case "slot_read":
                    if (slotSnapshots.TryGetValue(expression.source_offset, out var snapshot))
                    {
                        return snapshot;
                    }
                    throw new FormatException(
                        $"Slot read at 0x{expression.source_offset:x} was evaluated before its ordered snapshot.");
                case "operation_result":
                    if (operationResults.TryGetValue(expression.source_offset, out var result))
                    {
                        return result;
                    }
                    throw new FormatException(
                        $"Expression references unavailable {expression.operation} result at 0x{expression.source_offset:x}.");
                case "truthy":
                {
                    var nested = expression.operand ?? expression.left ?? expression.nested_value;
                    if (nested == null && expression.value?.Type == JTokenType.Object)
                    {
                        nested = expression.value.ToObject<ScenarioExpression>();
                    }
                    return Evaluate(nested) == 0 ? 0u : 1u;
                }
                case "unary":
                    return EvaluateUnary(expression.@operator, Evaluate(expression.operand));
                case "binary":
                    return EvaluateBinary(expression.@operator, Evaluate(expression.left), Evaluate(expression.right));
                default:
                    throw new NotSupportedException($"Unsupported Scenario IR expression kind: {expression.kind}");
            }
        }

        private static uint EvaluateUnary(string operation, uint operand)
        {
            switch (operation)
            {
                case "bool": return operand == 0 ? 0u : 1u;
                case "negate": return unchecked(0u - operand);
                default: throw new NotSupportedException($"Unsupported unary operator: {operation}");
            }
        }

        private static uint EvaluateBinary(string operation, uint left, uint right)
        {
            switch (operation)
            {
                case "add": return unchecked(left + right);
                case "subtract": return unchecked(left - right);
                case "multiply": return unchecked(left * right);
                case "divide": return right == 0 ? 0u : left / right;
                case "bit_and": return left & right;
                case "bit_or": return left | right;
                case "equal": return left == right ? 1u : 0u;
                case "not_equal": return left != right ? 1u : 0u;
                case "greater_or_equal_unsigned": return left >= right ? 1u : 0u;
                case "greater_than_unsigned": return left > right ? 1u : 0u;
                case "less_or_equal_unsigned": return left <= right ? 1u : 0u;
                case "less_than_unsigned": return left < right ? 1u : 0u;
                default: throw new NotSupportedException($"Unsupported binary operator: {operation}");
            }
        }

        private static int RequireOperationSourceOffset(ScenarioOperation operation)
        {
            if (operation.source_offsets == null || operation.source_offsets.Length == 0)
            {
                throw new FormatException(
                    $"Operation {operation.op} has no source offset for operation_result binding.");
            }
            return operation.source_offsets[0];
        }
    }
}
