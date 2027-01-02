using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    public enum NativeCommandImplementationStatus
    {
        Verified,
        Portable,
        DevelopmentFallback,
        Unimplemented,
        Faulted
    }

    public enum ScenarioTicketKind
    {
        Timer,
        Motion,
        Dialogue,
        Choice,
        AllPresentation,
        Platform,
        Audio,
        Touch,
        EndScriptProcess,
        MiniGameScriptCall
    }

    public enum ScenarioResumeValueBinding
    {
        OperationResult,
        ArgumentSlot0AndOperationResult,
        ArgumentSlot0
    }

    public enum ScenarioMotionWaitKind
    {
        Legacy,
        Release,
        Start,
        FrameElapsed,
        ModelTask
    }

    public enum ScenarioChoiceListKind
    {
        SceneData,
        NativeMenu
    }

    public enum ScenarioChoiceResultEncoding
    {
        OneBased,
        ZeroBased
    }

    public sealed class ScenarioAsyncTicket
    {
        private static long nextId;

        public ScenarioAsyncTicket(
            ScenarioTicketKind kind,
            uint payload = 0,
            string label = null,
            ScenarioResumeValueBinding resumeValueBinding = ScenarioResumeValueBinding.OperationResult,
            ScenarioChoiceResultEncoding choiceResultEncoding =
                ScenarioChoiceResultEncoding.OneBased,
            ScenarioChoiceListKind choiceListKind = ScenarioChoiceListKind.SceneData,
            ScenarioMotionWaitKind motionWaitKind = ScenarioMotionWaitKind.Legacy,
            ScenarioRuntime motionStartProcess = null)
        {
            if (!Enum.IsDefined(typeof(ScenarioMotionWaitKind), motionWaitKind) ||
                (kind != ScenarioTicketKind.Motion && motionWaitKind != ScenarioMotionWaitKind.Legacy))
                throw new ArgumentException("Only motion tickets may select a motion wait predicate.", nameof(motionWaitKind));
            if (motionStartProcess != null && motionWaitKind != ScenarioMotionWaitKind.Start)
                throw new ArgumentException("Only a start wait can observe the Process motion receipt.", nameof(motionStartProcess));
            if (kind != ScenarioTicketKind.Choice && choiceListKind != ScenarioChoiceListKind.SceneData)
                throw new ArgumentException("Only a choice ticket may describe a native menu.", nameof(choiceListKind));
            if ((resumeValueBinding == ScenarioResumeValueBinding.ArgumentSlot0AndOperationResult ||
                resumeValueBinding == ScenarioResumeValueBinding.ArgumentSlot0) &&
                kind != ScenarioTicketKind.Choice)
            {
                throw new ArgumentException(
                    "Only a choice ticket may bind its resume value to argument[0].",
                    nameof(resumeValueBinding));
            }
            if (kind != ScenarioTicketKind.Choice &&
                choiceResultEncoding != ScenarioChoiceResultEncoding.OneBased)
            {
                throw new ArgumentException(
                    "Only a choice ticket may use a non-default result encoding.",
                    nameof(choiceResultEncoding));
            }
            if ((resumeValueBinding == ScenarioResumeValueBinding.ArgumentSlot0AndOperationResult ||
                resumeValueBinding == ScenarioResumeValueBinding.ArgumentSlot0) &&
                choiceResultEncoding != ScenarioChoiceResultEncoding.OneBased)
            {
                throw new ArgumentException(
                    "Original argument[0] choice writeback must remain one-based.",
                    nameof(choiceResultEncoding));
            }

            Id = Interlocked.Increment(ref nextId);
            Kind = kind;
            Payload = payload;
            Label = label ?? kind.ToString();
            ResumeValueBinding = resumeValueBinding;
            ChoiceResultEncoding = choiceResultEncoding;
            ChoiceListKind = choiceListKind;
            MotionWaitKind = motionWaitKind;
            MotionStartProcess = motionStartProcess;
        }

        public long Id { get; }
        public ScenarioTicketKind Kind { get; }
        public uint Payload { get; }
        public string Label { get; }
        public ScenarioResumeValueBinding ResumeValueBinding { get; }
        public ScenarioChoiceResultEncoding ChoiceResultEncoding { get; }
        public ScenarioChoiceListKind ChoiceListKind { get; }
        public ScenarioMotionWaitKind MotionWaitKind { get; }
        internal ScenarioRuntime MotionStartProcess { get; }
        internal bool HasValidChoiceCount => ChoiceListKind == ScenarioChoiceListKind.NativeMenu
            ? Payload >= 1 && Payload <= int.MaxValue : Payload >= 2 && Payload <= 6;

        public uint EncodeChoiceIndex(int zeroBasedIndex)
        {
            if (Kind != ScenarioTicketKind.Choice || !HasValidChoiceCount ||
                zeroBasedIndex < 0 || zeroBasedIndex >= Payload)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(zeroBasedIndex),
                    zeroBasedIndex,
                    "Choice index is outside this ticket's candidate list.");
            }
            return ChoiceResultEncoding == ScenarioChoiceResultEncoding.ZeroBased
                ? checked((uint)zeroBasedIndex)
                : checked((uint)zeroBasedIndex + 1u);
        }

        public override string ToString()
        {
            var payload = Kind == ScenarioTicketKind.Choice
                ? $"{Payload},{ChoiceResultEncoding}"
                : Payload.ToString();
            return ResumeValueBinding == ScenarioResumeValueBinding.OperationResult
                ? $"{Kind}#{Id}({payload})"
                : $"{Kind}#{Id}({payload})->argument[0]";
        }
    }

    public readonly struct ScenarioCommandResult
    {
        private ScenarioCommandResult(uint returnValue, ScenarioAsyncTicket ticket, ulong scriptCallToken = 0,
            bool preserveNativeReturnValue = false, bool completesNativeAsyncSlice = false)
        {
            ReturnValue = returnValue;
            Ticket = ticket;
            ScriptCallToken = scriptCallToken;
            PreserveNativeReturnValue = preserveNativeReturnValue;
            CompletesNativeAsyncSlice = completesNativeAsyncSlice;
        }

        public uint ReturnValue { get; }
        public ScenarioAsyncTicket Ticket { get; }
        public ulong ScriptCallToken { get; }
        internal bool PreserveNativeReturnValue { get; }
        internal bool CompletesNativeAsyncSlice { get; }
        public bool IsSuspended => Ticket != null;

        public static ScenarioCommandResult Completed(uint returnValue = 0) =>
            new ScenarioCommandResult(returnValue, null);

        // An audited blocking native may have an already-completed owner.
        // Eliding its ticket still crosses the original VM slice boundary.
        internal static ScenarioCommandResult CompletedNativeWait(uint returnValue) =>
            new ScenarioCommandResult(returnValue, null, completesNativeAsyncSlice: true);

        // ScriptProcess 3ea7d4 delegates to the same nested token VM as
        // opcode 0x16. Zero is its explicit no-call path, not a missing route.
        public static ScenarioCommandResult CallingScript(ulong token) =>
            new ScenarioCommandResult(0, null, token);

        //An explicit native result belongs to opcode87's caller accumulator.
        //The nested RETURN still supplies argument1 independently. Keep the
        //historical one-argument contract until each native is audited.
        public static ScenarioCommandResult CallingScript(ulong token, uint returnValue) =>
            new ScenarioCommandResult(returnValue, null, token, true);

        public static ScenarioCommandResult Suspended(ScenarioAsyncTicket ticket, uint returnValue = 0,
            bool preserveNativeReturnValue = false)
        {
            if (ticket == null)
            {
                throw new ArgumentNullException(nameof(ticket));
            }

            return new ScenarioCommandResult(returnValue, ticket, preserveNativeReturnValue: preserveNativeReturnValue);
        }
    }

    public sealed class NativeCommandContext
    {
        internal NativeCommandContext(
            ScenarioRuntime runtime,
            ScenarioOperation operation,
            IReadOnlyList<uint> arguments)
        {
            Runtime = runtime;
            Operation = operation;
            Arguments = arguments;
        }

        public ScenarioRuntime Runtime { get; }
        public ScenarioGameState GameState => Runtime.GameState;
        public ScenarioOperation Operation { get; }
        public IReadOnlyList<uint> Arguments { get; }
        public NativeCommandCompatibilityFallback CompatibilityFallback { get; internal set; }
        internal bool RegistersSceneAsyncCommand { get; set; }
        internal Func<ScenarioCommandResult> CompleteAfterAsyncRegistration { get; set; }
        internal uint? WaitTimeMillisecondsOverride { get; set; }

        public uint RequireArgument(int index)
        {
            if (index < 0 || index >= Arguments.Count)
            {
                throw new FormatException(
                    $"Native command {Operation.function ?? Operation.function_id.ToString(CultureInfo.InvariantCulture)} " +
                    $"requires argument {index}, but received {Arguments.Count} argument(s).");
            }

            return Arguments[index];
        }

        public uint RequireLastArgument()
        {
            return RequireArgument(Arguments.Count - 1);
        }
    }

    public delegate ScenarioCommandResult NativeCommandHandler(NativeCommandContext context);

    public sealed class NativeCommandCompatibilityFallback
    {
        internal NativeCommandCompatibilityFallback(uint functionId, string reason)
        {
            FunctionId = functionId;
            Reason = reason;
        }

        public uint FunctionId { get; }
        public string Reason { get; }
        public string Action => "record_and_noop";
    }

    public sealed class NativeCommandRegistry
    {
        private readonly Dictionary<uint, NativeCommandHandler> handlers =
            new Dictionary<uint, NativeCommandHandler>();
        private readonly Dictionary<uint, NativeCommandImplementationStatus> implementationStatuses =
            new Dictionary<uint, NativeCommandImplementationStatus>();
        private readonly Dictionary<uint, NativeCommandCompatibilityFallback> developmentNoOps =
            new Dictionary<uint, NativeCommandCompatibilityFallback>();

        public NativeCommandRegistry(bool enableDevelopmentFallbacks = false)
        {
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            if (enableDevelopmentFallbacks)
            {
                throw new InvalidOperationException(
                    "Native command compatibility fallbacks are forbidden in non-development players.");
            }
#endif
            DevelopmentFallbacksEnabled = enableDevelopmentFallbacks;
        }

        public bool DevelopmentFallbacksEnabled { get; }
        public int DevelopmentNoOpCount => developmentNoOps.Count;
        public event Action<NativeCommandContext, NativeCommandCompatibilityFallback>
            CompatibilityFallbackApplied;

        public bool TryGetHandler(uint functionId, out NativeCommandHandler handler) =>
            handlers.TryGetValue(functionId, out handler);

        //Install exactly the collected handler set, preserving its audited
        //status. Scene adapters use this before archive wrappers are installed.
        internal void CopyHandlersTo(NativeCommandRegistry target, Action<NativeCommandContext> validate)
        {
            if (target == null || validate == null) throw new ArgumentNullException();
            if (ReferenceEquals(target, this)) throw new InvalidOperationException("A native registry cannot copy into itself.");
            foreach (var entry in handlers)
            {
                var handler = entry.Value;
                target.Register(entry.Key, c => { validate(c); return handler(c); },
                    GetImplementationStatus(entry.Key), replace: true);
            }
        }

        public NativeCommandRegistry Register(
            uint functionId,
            NativeCommandHandler handler,
            bool replace = false) =>
            Register(
                functionId,
                handler,
                NativeCommandImplementationStatus.Verified,
                replace);

        public NativeCommandRegistry Register(
            uint functionId,
            NativeCommandHandler handler,
            NativeCommandImplementationStatus implementationStatus,
            bool replace = false)
        {
            if (functionId == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(functionId));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }
            if (implementationStatus != NativeCommandImplementationStatus.Verified &&
                implementationStatus != NativeCommandImplementationStatus.Portable)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(implementationStatus),
                    implementationStatus,
                    "Registered handlers must be verified or portable.");
            }

            if (!replace && handlers.ContainsKey(functionId))
            {
                throw new InvalidOperationException($"Native command {functionId} is already registered.");
            }

            handlers[functionId] = handler;
            implementationStatuses[functionId] = implementationStatus;
            return this;
        }

        public bool IsRegistered(uint functionId) => handlers.ContainsKey(functionId);

        public NativeCommandImplementationStatus GetImplementationStatus(uint functionId)
        {
            NativeCommandImplementationStatus status;
            if (implementationStatuses.TryGetValue(functionId, out status))
            {
                return status;
            }
            return DevelopmentFallbacksEnabled && developmentNoOps.ContainsKey(functionId)
                ? NativeCommandImplementationStatus.DevelopmentFallback
                : NativeCommandImplementationStatus.Unimplemented;
        }

        public bool IsDevelopmentNoOpRegistered(uint functionId) =>
            developmentNoOps.ContainsKey(functionId);

        public NativeCommandRegistry RegisterDevelopmentNoOp(
            uint functionId,
            string reason,
            bool replace = false)
        {
            if (functionId == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(functionId));
            }
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new ArgumentException(
                    "A compatibility fallback must document why skipping is safe in development.",
                    nameof(reason));
            }
            if (!replace && developmentNoOps.ContainsKey(functionId))
            {
                throw new InvalidOperationException(
                    $"Native command {functionId} already has a development fallback.");
            }

            developmentNoOps[functionId] =
                new NativeCommandCompatibilityFallback(functionId, reason);
            return this;
        }

        public NativeCommandRegistry ApplyDevelopmentCompatibilityPolicy(string json)
        {
            if (!DevelopmentFallbacksEnabled)
            {
                throw new InvalidOperationException(
                    "Compatibility policy loading requires a development-enabled registry.");
            }
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("Compatibility policy JSON is empty.", nameof(json));
            }

            var document = JObject.Parse(json);
            if (document.Value<string>("schema") != "loveplus-native-command-compatibility-v1")
            {
                throw new FormatException("Unsupported Native Command compatibility policy schema.");
            }
            if (!(document["rules"] is JArray rules))
            {
                throw new FormatException("Native Command compatibility policy has no rules array.");
            }

            var pending = new List<NativeCommandCompatibilityFallback>();
            var policyIds = new HashSet<uint>();
            foreach (var token in rules)
            {
                if (!(token is JObject rule))
                {
                    throw new FormatException("Native Command compatibility rule must be an object.");
                }

                var functionIdValue = rule.Value<long?>("function_id");
                if (!functionIdValue.HasValue || functionIdValue.Value < 1 || functionIdValue.Value > 1181)
                {
                    throw new FormatException("Native Command compatibility rule has an invalid function ID.");
                }
                var functionId = checked((uint)functionIdValue.Value);
                if (!policyIds.Add(functionId))
                {
                    throw new FormatException(
                        $"Native Command compatibility policy repeats function {functionId}.");
                }
                if (rule.Value<string>("release_action_when_unimplemented") != "strict_error")
                {
                    throw new FormatException(
                        $"Native Command {functionId} compatibility rule weakens the release gate.");
                }

                var developmentAction =
                    rule.Value<string>("development_action_when_unimplemented");
                if (developmentAction == "strict_error")
                {
                    continue;
                }
                if (developmentAction != "record_and_noop" ||
                    rule.Value<string>("strategy") != "presentation_degrade_in_development")
                {
                    throw new FormatException(
                        $"Native Command {functionId} has an unsupported development compatibility action.");
                }
                var reason = rule.Value<string>("reason");
                if (string.IsNullOrWhiteSpace(reason))
                {
                    throw new FormatException(
                        $"Native Command {functionId} development fallback has no reason.");
                }
                if (developmentNoOps.ContainsKey(functionId))
                {
                    throw new InvalidOperationException(
                        $"Native command {functionId} already has a development fallback.");
                }
                pending.Add(new NativeCommandCompatibilityFallback(functionId, reason));
            }

            foreach (var fallback in pending)
            {
                developmentNoOps.Add(fallback.FunctionId, fallback);
            }
            return this;
        }

        public ScenarioCommandResult Execute(NativeCommandContext context)
        {
            var functionId = checked((uint)context.Operation.function_id);
            context.CompatibilityFallback = null;
            if (handlers.TryGetValue(functionId, out var handler))
            {
                return handler(context);
            }

            if (DevelopmentFallbacksEnabled &&
                developmentNoOps.TryGetValue(functionId, out var fallback))
            {
                context.CompatibilityFallback = fallback;
                CompatibilityFallbackApplied?.Invoke(context, fallback);
                return ScenarioCommandResult.Completed();
            }

            var fallbackNote = developmentNoOps.ContainsKey(functionId)
                ? " A development-only record_and_noop fallback exists but is disabled for this registry."
                : string.Empty;
            throw new NotSupportedException(
                $"Native command {functionId} ({context.Operation.function ?? "unknown"}) is not registered." +
                fallbackNote);
        }
    }

    public interface IScenarioPresentationSink
    {
        void PlayVoice(uint voiceId);
        void PlayMotion(uint motionSelector, bool queued);
        void SetFace(uint faceSelector, bool queued);
        void SetBackground(uint backgroundSelector);
        void ShowDialogue(SceneDialogueLine line);
        void ShowChoiceCandidates(IReadOnlyList<SceneChoiceCandidate> choices);
    }

    public enum ScenarioMotionRegion
    {
        Upper,
        Lower
    }

    public interface IScenarioMessageAutoSink
    {
        void SetForceAutoMessage(bool enabled);
    }

    public interface IScenarioFaceWindowSink
    {
        void SetFaceWindow(ScenarioRuntime runtime, ScenarioGameState state, uint selector);
    }

    public interface IScenarioFacePresentationSink
    {
        void SetFaceCommand(LovePlusFaceCommand command);
    }

    public interface IScenarioFaceColorSink
    {
        void UnlockFaceColor();
    }

    /// <summary>
    /// Optional exact character-control surface. Older hosts can keep using
    /// IScenarioPresentationSink while Unity preserves the recovered raw ABI.
    /// </summary>
    public interface IScenarioMotionQueuePresentationSink
    {
        void EnqueueMotionCommand(uint motionSelector, IReadOnlyList<uint> arguments);
    }

    public interface IScenarioNativeMainMotionSink
    {
        void RequestNativeMainMotion(ScenarioRuntime process, uint selector, IReadOnlyList<uint> arguments, bool force);
    }

    public interface IScenarioCharacterPresentationSink
    {
        void SetCharacterVisible(bool visible, IReadOnlyList<uint> arguments);
        void PlayMotionCommand(
            uint motionSelector,
            bool queued,
            IReadOnlyList<uint> arguments);
        void SetMotionRegionControl(
            ScenarioMotionRegion region,
            IReadOnlyList<uint> arguments);
        void SetFaceTowardCamera(bool enabled, uint transitionMilliseconds);
        void SetEyesTowardCamera(bool enabled, uint delayMilliseconds = 0);
        void SetEyeDirection(int direction);
        void ConfigureMouth(IReadOnlyList<uint> arguments);
    }

    /// <summary>
    /// Native voice ABI and its live queue wait owner.
    /// </summary>
    public interface IScenarioNativeVoiceSink
    {
        void PlayVoiceCommand(uint selector, IReadOnlyList<uint> arguments);
        ScenarioAsyncTicket CreateVoiceWaitTicket();
    }

    /// <summary>SceneData-owned voice tuples, in their original order.</summary>
    public interface IScenarioVoiceSequenceSink
    {
        void PlayVoiceSequence(IReadOnlyList<SceneVoiceCue> cues);
        void StopVoiceSequence();
    }

    public enum ScenarioAudioBus
    {
        BackgroundMusic,
        SoundEffect,
        Environment
    }

    public enum ScenarioAudioWaitKind
    {
        Voice,
        SoundEffect
    }

    /// <summary>Live BGM target read by native1066, independent of save data.</summary>
    public interface IScenarioBackgroundMusicState
    {
        uint CurrentBackgroundMusicVolume { get; }
    }

    /// <summary>Native audio output with encoded SDNM selectors and original argument stacks.</summary>
    public interface IScenarioAudioSink
    {
        void Play(ScenarioAudioBus bus, uint selector, IReadOnlyList<uint> arguments);
        void Stop(ScenarioAudioBus bus, IReadOnlyList<uint> arguments);
        void SetVolume(ScenarioAudioBus bus, IReadOnlyList<uint> arguments);
        void StartFootsteps(IReadOnlyList<uint> arguments);
        void StopFootsteps(IReadOnlyList<uint> arguments);
        void SetGirlBgm(IReadOnlyList<uint> arguments);
        void SetSpotBgm();
        // 3611cc: ordinary event BGM keeps the same active track; the
        // independent path first fades BGM then uses a separate sound handle.
        void PlayEventMusic(uint selector, bool independent, uint transitionMilliseconds);
        void SetLipSync(bool enabled);
        ScenarioAsyncTicket CreateWaitTicket(ScenarioAudioWaitKind kind);
    }

    public interface IScenarioTicketCompletionSource
    {
        bool IsComplete(ScenarioAsyncTicket ticket);
    }

    public interface IScenarioTouchSink
    {
        void SetTouchIcon(uint iconSelector);
        ScenarioAsyncTicket CreateTouchWaitTicket(uint timeoutMilliseconds);
        uint GetLastTouchStatus();
    }

    public interface IScenarioScreenSink
    {
        void Fade(bool fadeOut, uint mode, uint durationMilliseconds);
        void PushSubMenu(uint menuType);
        uint? PopSubMenu();
    }

    public interface IScenarioNormalizedSubMenuSink
    {
        void NormalizeSubMenu(uint menuType);
    }

    /// <summary>
    /// Receives the resolved TextResource item selected for the LovePlus Mode
    /// info-plate status. The host owns localization and text presentation.
    /// </summary>
    public interface IScenarioLpmStatusSink
    {
        void SetLpmStatusTextItem(int textItem);
    }

    public sealed class ScenarioTicketCompletionSet : IScenarioTicketCompletionSource
    {
        private readonly IScenarioTicketCompletionSource[] sources;

        public ScenarioTicketCompletionSet(params IScenarioTicketCompletionSource[] completionSources)
        {
            sources = completionSources == null
                ? Array.Empty<IScenarioTicketCompletionSource>()
                : Array.FindAll(completionSources, value => value != null);
        }

        public bool IsComplete(ScenarioAsyncTicket ticket)
        {
            foreach (var source in sources)
            {
                if (source.IsComplete(ticket))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public static class LovePlusNativeCommands
    {
        public static NativeCommandRegistry CreateDefault(
            IScenarioPresentationSink presentation,
            SceneDataPresentationBinding sceneData = null,
            IScenarioCameraSink camera = null,
            IScenarioBackgroundSink background = null,
            IScenarioFashionSink fashion = null,
            IScenarioAudioSink audio = null,
            IScenarioTouchSink touch = null,
            IScenarioScreenSink screen = null,
            SceneDataPresentationCatalog sceneDataCatalog = null,
            IScenarioEventSpriteSink eventSprite = null,
            Func<ScenarioAsyncTicket> createAllWaitTicket = null,
            IScenarioEventBackgroundSpriteSink eventBackgroundSprite = null,
            IScenarioLpmStatusSink lpmStatus = null,
            Func<ScenarioAsyncTicket> createRegisteredMotionWaitTicket = null,
            Func<ScenarioAsyncTicket, ScenarioAsyncTicket> createRegisteredTouchWaitTicket = null,
            Func<uint, ScenarioAsyncTicket> createRegisteredTimerWaitTicket = null,
            IScenarioCharacterItemVisibilitySink characterItems = null,
            LovePlusScriptGlobalInputs scriptGlobals = null)
        {
            var registry = new NativeCommandRegistry();
            ScenarioAsyncTicket CreateRegisteredWait(NativeCommandContext context)
            {
                // Original case3 dispatches on the final registration. A full
                // list retains its old last entry (404518).
                if (createAllWaitTicket != null) return createAllWaitTicket();
                ScenarioRegisteredAllWait.TryCreate(context.Runtime.RegisteredAsyncCommands, audio,
                    out var ticket, context.Runtime.MotionTaskSelector);
                return ticket;
            }

            for (uint id = 533; id <= 557; id++)
            {
                var native = id;
                registry.Register(native, context =>
                {
                    var result = LovePlusFoodInputSession.ExecuteDefault(context,
                        effect => audio?.Play(ScenarioAudioBus.SoundEffect, effect, new[] { effect }));
                    if (LovePlusFoodInputSession.UsesRegisteredWait(native))
                    {
                        context.CompleteAfterAsyncRegistration = () =>
                        {
                            var ticket = CreateRegisteredWait(context);
                            var registered = context.Runtime.RegisteredAsyncCommands;
                            if (ticket == null && createAllWaitTicket == null && registered.Count == 1 && registered[0] == 555)
                                ticket = context.Runtime.FoodInput?.CreateDeadlineWaitTicket();
                            return CompleteOrSuspendNativeWait(context, ticket);
                        };
                    }
                    return ScenarioCommandResult.Completed(result);
                });
            }

            LovePlusLoverDateScriptState.ConfigureGlobalHungerCommands(registry, scriptGlobals);
            registry.Register(1160, context => LovePlusBackgroundOffsetState.Execute(context,
                TryGetObservedScriptProcess(context, out _) ? background as IScenarioBackgroundOffsetSink : null));
            // Verified dispatch 0x3fa680 -> 0x3eeaf0 -> 0x5b102c. The getter
            // reads the same owner +0x60; invalid setters preserve that state.
            registry.Register(1113, context =>
            {
                var count = (uint)context.Arguments.Count;
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                var selector = count != 0 ? context.RequireLastArgument() : uint.MaxValue;
                if (process != null && selector <= 2)
                    process.SetSceneWind(selector, background as IScenarioEnvironmentSink);
                return ScenarioCommandResult.Completed(count);
            });
            registry.Register(587, context =>
            {
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                return ScenarioCommandResult.Completed(process == null ? 0u :
                    process.SceneWind ?? context.GameState.NativeWeather.wind);
            });
            var characterPresentation = presentation as IScenarioCharacterPresentationSink;

            registry.Register(5, context =>
            {
                var duration = context.WaitTimeMillisecondsOverride ?? LastOrDefault(context);
                var registered = context.Runtime.RegisteredAsyncCommands.Count;
                if (registered == LovePlusNativeAsyncRegistration.Capacity ||
                    (registered > 0 && createRegisteredTimerWaitTicket != null))
                {
                    // When the list is full, the retained registrations still
                    // select the wait. A new timer cannot displace their last entry.
                    context.CompleteAfterAsyncRegistration = () =>
                        CompleteOrSuspendNativeWait(context, createRegisteredTimerWaitTicket != null
                            ? createRegisteredTimerWaitTicket(duration) : CreateRegisteredWait(context));
                    return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                }
                return ScenarioCommandResult.Suspended(
                    new ScenarioAsyncTicket(ScenarioTicketKind.Timer, duration, "waitTime"),
                    (uint)context.Arguments.Count, preserveNativeReturnValue: true);
            });

            registry.Register(8, context =>
            {
                if (context.Arguments.Count == 0) return ScenarioCommandResult.Completed();
                var voiceId = context.RequireLastArgument();
                var activeSceneData = sceneDataCatalog == null
                    ? sceneData
                    : sceneDataCatalog.RequirePresentationBinding(
                        context.Runtime.CurrentScenarioObject);
                activeSceneData?.PresentDialogueForVoice(voiceId, presentation);
                if (presentation is IScenarioNativeVoiceSink nativeVoice) nativeVoice.PlayVoiceCommand(voiceId, context.Arguments);
                else presentation?.PlayVoice(voiceId);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });

            registry.Register(6, context =>
            {
                ReadFadeArguments(context, 0u, false, out var mode, out var duration);
                screen?.Fade(true, mode, duration);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(7, context =>
            {
                ReadFadeArguments(context, 12u, false, out var mode, out var duration);
                screen?.Fade(false, mode, duration);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(66, context => FadeScriptBackground(context, background, true));
            registry.Register(67, context => FadeScriptBackground(context, background, false));
            registry.Register(64, context =>
            {
                // Original handler 0x003f836c ignores the argument stack and
                // forwards a fixed false flag to background owner +0x10c.
                if (TryGetObservedScriptProcess(context, out _))
                    (background as IScenarioBackgroundMotionSink)?.SetBackgroundMovement(false);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(1171, context =>
            {
                // 0x3f8398 -> 0x3f2fbc -> 0x1d0094. Missing input is a
                // no-op; preserve signed requests, including native reset -1.
                if (context.Arguments.Count > 0 && TryGetObservedScriptProcess(context, out _))
                    (background as IScenarioBackgroundSpeedSink)?.SetBackgroundSpeed(
                        unchecked((int)context.RequireLastArgument()));
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(65, context =>
            {
                // Original handler 0x003f8384 also ignores all arguments and
                // forwards a fixed true flag.
                if (TryGetObservedScriptProcess(context, out _))
                    (background as IScenarioBackgroundMotionSink)?.SetBackgroundMovement(true);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(68, context =>
            {
                // 0x003f8478 treats an absent argument as a successful no-op.
                // Otherwise only the final VM argument's low byte is consumed.
                if (context.Arguments.Count > 0 && TryGetObservedScriptProcess(context, out _))
                    (background as IScenarioBackgroundMotionSink)?.SetBackgroundVibration(
                        context.RequireLastArgument() & 0xFFu);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            var secondaryBackground = background as IScenarioSecondaryBackgroundSink;
            registry.Register(1111, context =>
            {
                if (context.Arguments.Count > 0 && TryGetObservedScriptProcess(context, out _))
                    secondaryBackground?.SetSecondaryBackground(context.RequireLastArgument());
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(517, context =>
            {
                var observed = LovePlusCameraPresentationCommands.Read(context.Runtime);
                if (observed?.ProcessPresent == true && observed.Studio != null)
                    secondaryBackground?.SetBackgroundLowerLcdRequested(false);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(518, context =>
            {
                var observed = LovePlusCameraPresentationCommands.Read(context.Runtime);
                return LovePlusOrdinarySceneCommands.ExecuteDrawLowerLcd(context,
                    observed?.ProcessPresent == true ? observed.Studio : null, secondaryBackground);
            });
            registry.Register(1176, context =>
            {
                if (TryGetObservedScriptProcess(context, out _))
                    (background as IScenarioMovingBackgroundOffsetSink)?.ResetMovingBackgroundOffset();
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(69, context => LovePlusEventSpriteCommands.Execute(context, eventSprite, background));
            registry.Register(70, context => LovePlusEventSpriteCommands.Execute(context, eventSprite, background));
            registry.Register(1148, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));

            registry.Register(9, context =>
            {
                LovePlusAudioProcessCommands.PlayBackgroundMusic(context, audio);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(10, context =>
            {
                if (context.Arguments.Count > 0)
                    audio?.Play(ScenarioAudioBus.SoundEffect, context.RequireLastArgument(), context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(11, context =>
            {
                if (context.Arguments.Count > 0)
                    audio?.Play(ScenarioAudioBus.Environment, context.RequireLastArgument(), context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(12, context =>
            {
                audio?.Stop(ScenarioAudioBus.BackgroundMusic, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(13, context =>
            {
                if (context.Arguments.Count > 0) audio?.Stop(ScenarioAudioBus.SoundEffect, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(14, context =>
            {
                audio?.Stop(ScenarioAudioBus.Environment, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(15, context =>
            {
                audio?.SetVolume(ScenarioAudioBus.BackgroundMusic, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(16, context =>
            {
                if (context.Arguments.Count > 0) audio?.SetVolume(ScenarioAudioBus.SoundEffect, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(17, context =>
            {
                audio?.SetVolume(ScenarioAudioBus.Environment, context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(18, context =>
            {
                if (context.Arguments.Count > 0) audio?.StartFootsteps(context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(19, context =>
            {
                audio?.StopFootsteps(context.Arguments);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(20, context =>
            {
                var ticket = context.Runtime.RegisteredAsyncCommands.Count == LovePlusNativeAsyncRegistration.Capacity
                    ? CreateRegisteredWait(context)
                    : audio?.CreateWaitTicket(ScenarioAudioWaitKind.Voice) ?? (presentation as IScenarioNativeVoiceSink)?.CreateVoiceWaitTicket();
                return CompleteOrSuspendNativeWait(context, ticket);
            });
            registry.Register(21, context =>
            {
                var ticket = context.Runtime.RegisteredAsyncCommands.Count == LovePlusNativeAsyncRegistration.Capacity
                    ? CreateRegisteredWait(context)
                    : audio?.CreateWaitTicket(ScenarioAudioWaitKind.SoundEffect);
                return CompleteOrSuspendNativeWait(context, ticket);
            });
            // Retail3f5694 jumps through table3f569c[22] to default40238c.
            // sdBgmSetMode leaves opcode87's arity unchanged without reading an audio owner.
            registry.Register(22, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(23, context =>
            {
                LovePlusAudioProcessCommands.SetGirlBgm(context, audio);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(24, context =>
            {
                LovePlusAudioProcessCommands.SetSpotBgm(context, audio);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(25, context =>
            {
                // 0x3e9294 retains modes 0..2; only 0 enables the mouth writer
                // (0x231460 -> 0x1fcf3c). Missing argument defaults to zero.
                var mode = context.Arguments.Count == 0 ? 0u : context.RequireLastArgument();
                if (mode < 3 && TryGetObservedScriptProcess(context, out var process))
                {
                    context.Runtime.SetScriptLipSyncMode(process, mode);
                    audio?.SetLipSync(mode == 0);
                }
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });

            ScenarioCommandResult SelectScriptCamera(NativeCommandContext context, bool moving)
            {
                var count = context.Arguments.Count;
                var result = ScenarioCommandResult.Completed((uint)count);
                if (count == 0 || !TryGetObservedScriptProcess(context, out var process))
                    return result;
                var cameraInputs = LovePlusCameraPresentationCommands.Read(context.Runtime);
                if (cameraInputs?.ProcessPresent == false) return result;
                var selector = LovePlusCameraPresentationCommands.ResolveSelector(
                    unchecked((short)context.RequireLastArgument()), process?.UmbrellaMode ?? 1, cameraInputs);
                if (cameraInputs?.Studio is { } studio) studio.CameraSelector = selector;
                var raw = unchecked((uint)selector);
                if (moving)
                {
                    var duration = count > 1 ? unchecked((int)context.RequireArgument(count - 2)) : -1;
                    camera?.MoveCamera(raw, duration < 0 ? 4000u : (uint)duration);
                }
                else camera?.SetCamera(raw);
                process?.SetSceneCameraSelector(camera == null ? (int?)null : selector);
                return result;
            }
            registry.Register(26, context => SelectScriptCamera(context, moving: false));
            registry.Register(27, context => SelectScriptCamera(context, moving: true));

            registry.Register(30, context =>
            {
                if (TryGetObservedScriptProcess(context, out _) &&
                    LovePlusCameraPresentationCommands.Read(context.Runtime)?.ProcessPresent != false)
                {
                    if (camera is IScenarioCameraShakeSink native)
                        native.ShakeCamera(LovePlusCameraShakeParameters.Decode(context.Arguments));
                    else camera?.ShakeCamera();
                }
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });

            registry.Register(1039, context =>
            {
                var inputs = LovePlusCameraPresentationCommands.Read(context.Runtime);
                if (inputs?.ProcessPresent == false || !TryGetObservedScriptProcess(context, out _))
                    return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                return ScenarioCommandResult.Completed(inputs?.Studio is { } studio
                    ? unchecked((uint)studio.CameraSelector) : uint.MaxValue);
            });

            // Retail showCalender123 goes directly to the same default40238c:
            // retain opcode87 arity, without a calendar owner or a UI wait.
            registry.Register(123, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));

            // Shipped3f55cc routes these DateEdit IDs directly to40238c.
            // Opcode87 retains the arity accumulator;3f5330 never waits.
            // No DateEdit owner or synthetic persistent setting is involved.
            foreach (var functionId in new uint[] { 677, 680, 681, 688, 690, 692, 758, 759,
                760, 761, 877, 878, 1020, 1047, 1073, 1074 })
                registry.Register(functionId, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));

            registry.Register(31, context =>
            {
                // Original ARM handler 0x003f6f64 defaults an omitted value to
                // zero and zero-extends the final VM argument's low 16 bits.
                var delayMilliseconds = context.Arguments.Count == 0
                    ? 0u
                    : context.RequireLastArgument() & 0xFFFFu;
                if (TryGetObservedScriptProcess(context, out _) &&
                    LovePlusCameraPresentationCommands.Read(context.Runtime)?.ProcessPresent != false)
                    camera?.PanCamera(delayMilliseconds);
                context.CompleteAfterAsyncRegistration = () =>
                    CompleteOrSuspendNativeWait(context, CreateRegisteredWait(context));
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });

            foreach (var native in new uint[] { 498, 499, 500, 501, 502, 1121, 1122, 1127, 1128, 1130, 1131, 1133 })
                registry.Register(native, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));

            foreach (var native in new uint[] { 1123, 1124, 1129, 1132 })
            {
                registry.Register(native, context =>
                {
                    // Even when the child is absent, the other registered tasks still participate.
                    context.CompleteAfterAsyncRegistration = () =>
                        CompleteOrSuspendNativeWait(context, CreateRegisteredWait(context));
                    return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                });
            }

            uint standaloneStudioGirl = uint.MaxValue;
            registry.Register(33, context =>
            {
                var count = (uint)context.Arguments.Count;
                if (count != 0 && context.RequireLastArgument() < LovePlusCharacterAxes.CharacterCount &&
                    TryGetObservedScriptProcess(context, out var process))
                {
                    // 3ebb1c selects the current Studio character before issuing
                    // appearance work. Scene83 runs before the wait is polled.
                    var girl = context.RequireLastArgument();
                    if (process != null) process.StudioGirl = girl;
                    else standaloneStudioGirl = girl;
                    context.Runtime.SetScriptLipSyncMode(process, 0);
                    audio?.SetLipSync(true);
                    fashion?.Commit(girl);
                    characterPresentation?.SetCharacterVisible(true, context.Arguments);
                    // A repeated on has to request the new resources before
                    // the scoped wait's first readiness check.
                    context.Runtime.LegacySkinshipResources?.ShowScriptCharacter((int)girl);
                    // Preview tools also call this handler directly outside VM execution.
                    if (process?.Replay == 0 && context.Runtime.Status == ScenarioRuntimeStatus.Running)
                        LovePlusLoverStatisticsState.RecordScriptAppearance(context.Runtime);
                }
                context.CompleteAfterAsyncRegistration = () =>
                    CompleteOrSuspendNativeWait(context, CreateRegisteredWait(context));
                return ScenarioCommandResult.Completed(count);
            });
            registry.Register(34, context =>
            {
                if (TryGetObservedScriptProcess(context, out var process))
                {
                    // 3ec0a0 strips present-box items 0/1/2 from the displayed
                    // girl's Fashion owner (0x41aafc) before clearing StudioGirl,
                    // while preserving the requested camera axis.
                    var studioGirl = process != null ? process.StudioGirl : standaloneStudioGirl;
                    if (studioGirl < LovePlusCharacterAxes.CharacterCount)
                        (fashion as IScenarioFashionOffCleanupSink)?.ClearPresentBoxItemsOnOff(studioGirl);
                    if (process != null) process.StudioGirl = uint.MaxValue;
                    else standaloneStudioGirl = uint.MaxValue;
                    context.Runtime.SetScriptLipSyncMode(process, 1);
                    audio?.SetLipSync(false);
                    characterPresentation?.SetCharacterVisible(false, context.Arguments);
                    context.Runtime.LegacySkinshipResources?.HideCharacter();
                }
                context.CompleteAfterAsyncRegistration = () =>
                    CompleteOrSuspendNativeWait(context, CreateRegisteredWait(context));
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            // The verified function-35 jump-table entry is the shared zero-result
            // handler; it does not mutate the fashion owner.
            registry.Register(35, _ => ScenarioCommandResult.Completed());
            registry.Register(36, context =>
            {
                var count = context.Arguments.Count;
                if (count >= 2 && fashion != null && TryGetObservedScriptProcess(context, out _) &&
                    context.RequireLastArgument() < 3)
                {
                    var selector = unchecked((short)context.RequireArgument(count - 2));
                    var variant = count >= 3 ? unchecked((byte)context.RequireArgument(count - 3)) : 0u;
                    fashion.SetCloth(unchecked((uint)selector), variant, context.RequireLastArgument());
                }
                return ScenarioCommandResult.Completed((uint)count);
            });
            registry.Register(37, context => LovePlusFashionDisplayCommands.ExecuteEquipment(context, fashion));
            registry.Register(38, context => LovePlusFashionDisplayCommands.ExecuteEquipment(context, fashion));
            registry.Register(39, context =>
            {
                if (context.Arguments.Count >= 1)
                {
                    fashion?.ClearItems(context.RequireLastArgument());
                }
                return ScenarioCommandResult.Completed(1);
            });
            registry.Register(40, context =>
            {
                var count = (uint)context.Arguments.Count;
                var completed = ScenarioCommandResult.Completed(count);
                if (count == 0 || fashion == null || !TryGetObservedScriptProcess(context, out _)) return completed;
                // Native parameters are copied in reverse VM push order:
                // [field2, field1, girl] -> owner(field1, field2).
                uint? fieldOne = context.Arguments.Count >= 2
                    ? context.RequireArgument(context.Arguments.Count - 2)
                    : (uint?)null;
                uint? fieldTwo = context.Arguments.Count >= 3
                    ? context.RequireArgument(context.Arguments.Count - 3)
                    : (uint?)null;
                var girl = context.RequireLastArgument();
                if (girl >= LovePlusCharacterAxes.CharacterCount) return completed;
                var saved = count < 3 ? ReadFashionRelationshipAppearance(context, fashion, girl) : null;
                fashion.SetHair(
                    LovePlusSavedAppearance.ResolveHairArgument(fieldOne, saved?.hair_field02),
                    LovePlusSavedAppearance.ResolveHairArgument(fieldTwo, saved?.hair_field04), girl);
                return completed;
            });
            registry.Register(1055, context =>
            {
                //3f7ab4: no arguments leave the accumulator untouched;
                //otherwise reverse-stack argument0 selects the Fashion owner.
                var arity = (uint)context.Arguments.Count;
                var completed = ScenarioCommandResult.Completed(arity);
                if (arity == 0 || !TryGetObservedScriptProcess(context, out _)) return completed;
                var girl = context.RequireLastArgument();
                if (girl >= LovePlusCharacterAxes.CharacterCount) return completed;
                if (!(fashion is IScenarioDramaHairSink dramaHair))
                    throw new NotSupportedException("Drama hair requires the actual Fashion presentation owner.");
                dramaHair.SetDramaHair(girl);
                return completed;
            });
            registry.Register(41, context =>
            {
                if (context.Arguments.Count >= 4)
                {
                    fashion?.SetHairColor(
                        context.RequireArgument(context.Arguments.Count - 2),
                        context.RequireArgument(context.Arguments.Count - 3),
                        context.RequireArgument(context.Arguments.Count - 4),
                        context.RequireLastArgument());
                }
                return ScenarioCommandResult.Completed(1);
            });
            registry.Register(42, context =>
            {
                var count = (uint)context.Arguments.Count;
                var completed = ScenarioCommandResult.Completed(count);
                if (count < 2 || fashion == null || !TryGetObservedScriptProcess(context, out _)) return completed;
                var girl = context.RequireLastArgument();
                if (girl >= LovePlusCharacterAxes.CharacterCount) return completed;
                var modeArgument = context.RequireArgument(context.Arguments.Count - 2);
                LovePlusSavedAppearance.Resolve(
                    modeArgument,
                    context.Arguments.Count >= 3
                        ? context.RequireArgument(context.Arguments.Count - 3)
                        : (uint?)null,
                    unchecked((sbyte)modeArgument) == -1 ? ReadFashionRelationshipAppearance(context, fashion, girl) : null,
                    out var mode, out var strength);
                fashion.SetSuntan(unchecked((uint)mode), strength, girl);
                return completed;
            });
            registry.Register(43, context => LovePlusFashionDisplayCommands.ExecuteCoordinate(context, fashion));
            registry.Register(44, context =>
            {
                if (context.Arguments.Count >= 2)
                {
                    fashion?.SetLockMode(
                        context.RequireArgument(context.Arguments.Count - 2),
                        context.RequireLastArgument());
                }
                return ScenarioCommandResult.Completed(1);
            });
            registry.Register(45, context => LovePlusFashionDisplayCommands.ExecuteEquipment(context, fashion));
            registry.Register(46, context => LovePlusFashionDisplayCommands.ExecuteEquipment(context, fashion));
            registry.Register(47, context =>
            {
                if (context.Arguments.Count >= 2)
                {
                    fashion?.SetOuterEquip(
                        context.RequireArgument(context.Arguments.Count - 2),
                        context.RequireLastArgument());
                }
                return ScenarioCommandResult.Completed(1);
            });
            registry.Register(48, context => LovePlusPresentBoxRules.Execute(context, fashion));
            registry.Register(49, context => LovePlusPresentBoxRules.Execute(context, fashion));
            registry.Register(952, LovePlusFashionDisplayCommands.ExecuteItemMask);
            registry.Register(1175, LovePlusFashionDisplayCommands.ExecuteItemMask);

            registry.Register(50, context =>
            {
                // 3f7ae0/3f4e68: zero arguments retain +27c; selector is S16.
                RequestNativeMainMotion(context, presentation, force: false);
                var ticket = context.Runtime.RegisteredAsyncCommands.Count == LovePlusNativeAsyncRegistration.Capacity
                    ? CreateRegisteredWait(context)
                    : new ScenarioAsyncTicket(ScenarioTicketKind.Motion, unchecked((ushort)context.Runtime.MotionTaskSelector),
                        "motionTask", motionWaitKind: ScenarioMotionWaitKind.ModelTask);
                return CompleteOrSuspendNativeWait(context, ticket);
            });

            registry.Register(51, context =>
            {
                var ticket = context.Runtime.RegisteredAsyncCommands.Count == LovePlusNativeAsyncRegistration.Capacity
                    ? CreateRegisteredWait(context)
                    : new ScenarioAsyncTicket(ScenarioTicketKind.Motion, label: "motionWait", motionWaitKind: ScenarioMotionWaitKind.Release);
                return CompleteOrSuspendNativeWait(context, ticket);
            });

            registry.Register(52, context =>
            {
                var count = (uint)context.Arguments.Count;
                if (count != 0 && TryGetObservedScriptProcess(context, out _))
                {
                    var arguments = LastMotionArguments(context.Arguments, 3, signedSelector: true);
                    var selector = arguments[arguments.Count - 1];
                    if (characterPresentation != null)
                        characterPresentation.PlayMotionCommand(selector, true, arguments);
                    else presentation?.PlayMotion(selector, true);
                }
                return ScenarioCommandResult.Completed(count);
            });

            // 1fcdac appends to the first unused slot; 1fc760 replaces the queue.
            registry.Register(592, context =>
            {
                var result = ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                if (context.Arguments.Count == 0 || !TryGetObservedScriptProcess(context, out _))
                    return result;
                if (presentation is IScenarioMotionQueuePresentationSink queue)
                {
                    var arguments = LastMotionArguments(context.Arguments, 4, signedSelector: true);
                    queue.EnqueueMotionCommand(arguments[arguments.Count - 1], arguments);
                }
                else if (presentation != null)
                    throw new NotSupportedException("The presentation owner has no original motion queue.");
                return result;
            });

            registry.Register(594, context => SetScriptMotionRegion(context, characterPresentation, ScenarioMotionRegion.Upper));
            registry.Register(595, context => SetScriptMotionRegion(context, characterPresentation, ScenarioMotionRegion.Lower));

            registry.Register(53, context => DispatchScriptFace(context, presentation, queued: false));

            // 0x3f7ca0 preserves a separate queued strength, including its
            // negative-to-50 normalization (unlike immediate setFace).
            registry.Register(54, context => DispatchScriptFace(context, presentation, queued: true));
            registry.Register(55, context =>
            {
                var count = context.Arguments.Count;
                if (count == 0 || !TryGetObservedScriptProcess(context, out var scriptProcess))
                    return ScenarioCommandResult.Completed((uint)count);
                var selector = unchecked((uint)(int)LovePlusScriptBackgroundNameCommands.NormalizeSelector(
                    unchecked((short)context.RequireLastArgument()), scriptProcess?.LaunchResourceSelector));
                var optionMask0 = context.Arguments.Count >= 2
                    ? context.RequireArgument(context.Arguments.Count - 2)
                    : 0u;
                var optionMask1 = context.Arguments.Count >= 3
                    ? context.RequireArgument(context.Arguments.Count - 3)
                    : 0u;
                presentation?.SetBackground(selector);
                (background as IScenarioEnvironmentSink)?.SetScriptWeather(
                    context.Runtime.ScriptWeather ?? context.GameState.NativeWeather.weather);
                background?.SetBackground(selector, optionMask0, optionMask1);
                var resolvedBgForPeriod = background is IScenarioOriginalBackgroundIdentitySource periodOriginal
                    ? periodOriginal.CurrentRawBackground
                    : background is IScenarioBackgroundIdentitySource periodIdentity
                        ? periodIdentity.CurrentScriptBackground
                        : -1;
                var resolvedTimeBand = background is IScenarioBackgroundTimeBandSource timeBandSource
                    ? timeBandSource.CurrentBackgroundTimeBand
                    : null;
                LovePlusFriendSpotVisitCommands.ObserveBackgroundPeriodLook(
                    context.Runtime, selector, optionMask0, optionMask1, resolvedBgForPeriod, resolvedTimeBand);
                if (background is IScenarioOriginalBackgroundIdentitySource originalIdentity)
                    LovePlusReviewedStateQueryCommands.ObserveBackground(context.Runtime,
                        originalIdentity.CurrentRawBackground, originalIdentity.CurrentBackgroundOverride);
                else LovePlusReviewedStateQueryCommands.MarkBackgroundUnknown(context.Runtime);
                scriptProcess?.SetBackgroundFlags(optionMask0, optionMask1);
                if (background is IScenarioBackgroundIdentitySource identity)
                {
                    context.Runtime.ScriptBackground = identity.CurrentScriptBackground;
                    if (context.Runtime.LoverHistoryGirl.HasValue && context.Runtime.LoverHistoryDate.HasValue)
                        new LovePlusLoverGlobalEventHistory(context.GameState).RecordBackgroundVisit(
                            context.Runtime.LoverHistoryGirl.Value, identity.CurrentScriptBackground,
                            context.Runtime.LoverHistoryDate.Value);
                    context.Runtime.LoverDateStageContext?.SetResolvedBackground(identity.CurrentScriptBackground);
                    if (background is IScenarioBackgroundSituationSource situationSource)
                        scriptProcess?.SetBackground(
                            situationSource.CurrentSituationBackground, identity.CurrentScriptBackground);
                    else scriptProcess?.ClearConsumedOnBackgroundChange();
                    if (context.Runtime.SpotVisitContext != null)
                        context.Runtime.SpotVisitContext.CurrentBackground = identity.CurrentScriptBackground;
                }
                else scriptProcess?.ClearConsumedOnBackgroundChange();
                if (background is IScenarioOriginalBackgroundIdentitySource eyesBackground)
                    LovePlusProcessPersonEyesCommands.BackgroundChanged(context.Runtime,
                        eyesBackground.CurrentBackgroundOverride);
                else if (LovePlusProcessPersonEyesCommands.ForProcess(context.Runtime) != null)
                    throw new NotSupportedException("Person eyes requires this Process's original background override.");
                //3eab44's final3eb1b4..3eb1e8. Replay and an absent
                //Process+b4 retain E9's key; ordinary play reselects the image
                //using35ed94 ->3624a0, independently of BGParam season/time.
                if (scriptProcess?.Replay == 0 &&
                    background is IScenarioBackgroundImageVariantSink imageVariant &&
                    background is IScenarioOriginalBackgroundIdentitySource imageIdentity &&
                    LovePlusReviewedStateQueryCommands.TryGetInputs(context.Runtime, out var imageInput) &&
                    imageInput.PlayerPresent)
                {
                    var root = LovePlusRenewalEnvironment.ProcessPersonEyesRoot(imageIdentity.CurrentBackgroundOverride);
                    var category = imageInput.BackgroundImageCategory == null ? 3 : imageInput.BackgroundImageCategory(root);
                    if (category.HasValue)
                        imageVariant.ConfigureImageVariantKey(category.Value < 3 ? 0u : category.Value == 3 ? 1u : 2u);
                }
                return ScenarioCommandResult.Completed((uint)count);
            });

            registry.Register(76, context =>
            {
                // The original handler silently returns when fewer than two values
                // were copied from the VM stack. With extra values, it reads only
                // the final two pushes: [value, flag_id].
                if (context.Arguments.Count >= 2)
                {
                    context.GameState.WriteBitFlag(
                        context.RequireLastArgument(),
                        context.RequireArgument(context.Arguments.Count - 2));
                }
                return ScenarioCommandResult.Completed();
            });
            registry.Register(77, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadBitFlag(context.RequireArgument(0))));

            registry.Register(78, LovePlusByteFlagCommands.Set);
            registry.Register(79, LovePlusByteFlagCommands.Read);

            registry.Register(211, context =>
                ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(212, context =>
            {
                var arity = (uint)context.Arguments.Count;
                if (touch == null && LovePlusScriptProcessCommands.GetProcess(context.Runtime) != null)
                    throw new NotSupportedException("This ScriptProcess requires its actual touch input owner for native212.");
                var timeout = context.Arguments.Count == 0 ? 1000u : context.RequireLastArgument();
                var ticket = touch is IScenarioProcessTouchSink processTouch
                    ? processTouch.CreateTouchWaitTicket(context.Runtime, timeout)
                    : touch?.CreateTouchWaitTicket(timeout);
                if (ticket == null && createAllWaitTicket != null)
                {
                    context.CompleteAfterAsyncRegistration = () =>
                        CompleteOrSuspendNativeWait(context, createAllWaitTicket());
                    return ScenarioCommandResult.Completed(arity);
                }
                if (ticket != null && createRegisteredTouchWaitTicket != null)
                {
                    context.CompleteAfterAsyncRegistration = () =>
                        CompleteOrSuspendNativeWait(context, createRegisteredTouchWaitTicket(ticket));
                    return ScenarioCommandResult.Completed(arity);
                }
                return ticket == null
                    ? ScenarioCommandResult.Completed(arity)
                    : ScenarioCommandResult.Suspended(ticket, arity, preserveNativeReturnValue: true);
            });
            registry.Register(213, context =>
            {
                if (touch is IScenarioProcessTouchSink || LovePlusScriptProcessCommands.GetProcess(context.Runtime) != null)
                    return ScenarioCommandResult.Completed(LovePlusScenarioTouchCommands.Read(context.Runtime));
                return ScenarioCommandResult.Completed(touch?.GetLastTouchStatus() ?? 5);
            });
            registry.Register(1015, context =>
            {
                var count = (uint)context.Arguments.Count;
                if (count != 0) screen?.PushSubMenu(unchecked((byte)context.RequireLastArgument()));
                return ScenarioCommandResult.Completed(count);
            });
            registry.Register(1016, context =>
            {
                screen?.PopSubMenu();
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(390, context => LovePlusCosplayTimerSession.SetSkipIcon(context, screen));

            RegisterScriptBankPortableCommands(
                registry, presentation, camera, audio, touch, screen, createAllWaitTicket,
                lpmStatus, createRegisteredMotionWaitTicket);
            LovePlusMovieEventCommand.Configure(registry, eventBackgroundSprite, audio, scriptGlobals);

            LovePlusReviewedStateQueryCommands.Configure(registry, camera);
            LovePlusCameraPresentationCommands.ConfigureDefault(registry, camera);
            LovePlusPresentationControlCommands.ConfigureDefault(registry);
            LovePlusScriptRandomCommands.ConfigureDefault(registry);
            LovePlusUniqueRandomCommands.ConfigureDefault(registry);
            LovePlusSharedFlagCommands.ConfigureDefault(registry);
            LovePlusProcessKvsCommands.ConfigureDefault(registry);
            LovePlusFoodTableOffsetCommands.ConfigureDefault(registry);
            LovePlusReviewedInteractionCommands.ConfigureDefault(registry, presentation);
            LovePlusKissSpotKindCommands.ConfigureDefault(registry, background);
            LovePlusRetailGenericNoopCommands.Configure(registry);
            LovePlusRelationshipStateWriteCommands.ConfigureDefault(registry);
            LovePlusRelationshipParameterCommands.ConfigureDefault(registry);
            LovePlusFriendStateCommands.ConfigureDefault(registry);
            LovePlusQuestCommands.ConfigureDefault(registry);
            LovePlusStoryTalkCommands.ConfigureDefault(registry);
            registry.Register(671, LovePlusPlayerRhythmCommands.Execute, replace: true);
            LovePlusRewardItemCommands.ConfigureDefault(registry);
            LovePlusGiftInventoryCommands.ConfigureDefault(registry);
            LovePlusFoodProgressionCommands.ConfigureDefault(registry);
            LovePlusFoodSelectionCommands.ConfigureDefault(registry);
            LovePlusLoverObentoCommands.ConfigureDefault(registry);
            LovePlusFoodDrawCommands.ConfigureDefault(registry);
            LovePlusLoverFoodTextCommands.ConfigureDefault(registry);
            LovePlusItemSpriteCommands.ConfigureDefault995(registry);
            LovePlusNewYearCountdownCommands.ConfigureDefault(registry);
            LovePlusTelephoneSpecialDayCommands.ConfigureDefault(registry);
            LovePlusTelephoneQueryCommands.ConfigureDefault(registry);
            LovePlusTelephoneAppointmentCommands.ConfigureDefault(registry);
            //The default boundary has no borrowed Appointment or selector
            //task. Real telephone, scheduled and Date hosts replace these
            //handlers; absent owners preserve the retail dispatcher argc.
            foreach (var id in new uint[] { 119, 120, 122, 124, 125, 126, 127 })
                registry.Register(id, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count), replace: true);
            LovePlusCallingDateCommands.ConfigureDefault(registry);
            LovePlusQuizCommands.ConfigureDefault(registry, presentation);
            LovePlusTravelPreparationCommands.ConfigureDefault(registry);
            LovePlusMemorialPresentCommands.ConfigureDefault(registry);
            LovePlusShoppingSwimwearCommands.ConfigureAbsent(registry);
            LovePlusFashionSeasonCommands.ConfigureDefault(registry);
            LovePlusFashionAccessoryCommands.ConfigureDefault(registry);
            LovePlusCinemaDateCommands.ConfigureDefault(registry);
            LovePlusSkipLocationChoice.ConfigureVenueQueries(registry, scriptGlobals);
            LovePlusLoverRelationshipAbilityQueries.ConfigureDefault(registry);
            LovePlusLoverRtcEventCommands.ConfigureDefault(registry);
            LovePlusLoverDateFailureCommands.ConfigureDefault(registry);
            LovePlusFreeTimeAcknowledgementCommands.ConfigureDefault(registry);
            LovePlusScriptProcessCommands.ConfigureDefault(registry);
            LovePlusLoverShopSession.RegisterQueries(registry);
            foreach (var id in new uint[] { 1063, 1064 })
                registry.Register(id, c => LovePlusLoverScriptProcessState.ExecutePresentSlot(c,
                    LovePlusScriptProcessCommands.GetProcess(c.Runtime)), replace: true);
            registry.Register(898, c => ScenarioCommandResult.Completed((uint)c.Arguments.Count), replace: true);
            registry.Register(968, LovePlusLoverGiftSession.ExecuteSelectionWithoutPresenter, replace: true);
            registry.Register(1019, LovePlusLoverWallet.ExecuteAllowance, replace: true);
            registry.Register(1022, c => ScenarioCommandResult.Completed((uint)c.Arguments.Count), replace: true);
            registry.Register(1119, LovePlusTravelTicketValidity.ExecuteBound, replace: true);
            LovePlusGirlsRoomQueryCommands.ConfigureDefault(registry);
            LovePlusFashionDisplayCommands.ConfigureDefault(registry);
            LovePlusExamCorrectCommands.ConfigureDefault(registry);
            LovePlusReplaySelectSkipCommands.ConfigureDefault(registry);
            LovePlusLplusScriptState.ConfigureAbsent(registry);
            LovePlusLplusTableCommands.ConfigureDefault(registry);
            LovePlusLoverDateFlowCommands.ConfigureDefault(registry);
            LovePlusLoverDateStateCommands.ConfigureDefault(registry, scriptGlobals);
            LovePlusLoverDateSpotLevel.Configure(registry);
            LovePlusMiniGameControllerState.Configure(registry);
            LovePlusCharacterItemVisibilityCommands.Configure(registry, characterItems);
            LovePlusTravelSpriteCommands.Configure(registry, eventSprite, background);

            return registry;
        }

        private const uint NativeStateSituation = 0x53495455u;
        private const uint NativeStateLoverGirlId = 0x4749524Cu;
        private const uint NativeStateSchoolHoliday = 0x484F4C49u;

        private static ScenarioCommandResult CompleteOrSuspendNativeWait(NativeCommandContext context, ScenarioAsyncTicket ticket)
        {
            var arity = (uint)context.Arguments.Count;
            return ticket == null
                ? ScenarioCommandResult.CompletedNativeWait(arity)
                : ScenarioCommandResult.Suspended(ticket, arity, preserveNativeReturnValue: true);
        }

        private static void RequestNativeMainMotion(
            NativeCommandContext context, IScenarioPresentationSink presentation, bool force)
        {
            var count = context.Arguments.Count;
            if (count == 0 || !TryGetObservedScriptProcess(context, out _)) return;
            var selector = unchecked((short)context.RequireLastArgument());
            context.Runtime.MotionTaskSelector = selector;
            if (LovePlusCameraPresentationCommands.Read(context.Runtime)?.Studio is { } studio)
                studio.MotionSelector = selector;
            var arguments = new uint[count];
            for (var index = 0; index < count - 1; index++) arguments[index] = context.Arguments[index];
            arguments[count - 1] = unchecked((uint)selector);
            if (presentation is IScenarioNativeMainMotionSink native)
                native.RequestNativeMainMotion(context.Runtime, arguments[count - 1], arguments, force);
            else if (presentation is IScenarioCharacterPresentationSink character)
                character.PlayMotionCommand(arguments[count - 1], false, arguments);
            else presentation?.PlayMotion(arguments[count - 1], false);
        }

        private static void RegisterScriptBankPortableCommands(
            NativeCommandRegistry registry,
            IScenarioPresentationSink presentation,
            IScenarioCameraSink camera,
            IScenarioAudioSink audio,
            IScenarioTouchSink touch,
            IScenarioScreenSink screen,
            Func<ScenarioAsyncTicket> createAllWaitTicket,
            IScenarioLpmStatusSink lpmStatus,
            Func<ScenarioAsyncTicket> createRegisteredMotionWaitTicket)
        {
            var characterPresentation = presentation as IScenarioCharacterPresentationSink;
            ScenarioCommandResult CompleteAbsentRegisteredWait(NativeCommandContext context)
            {
                context.CompleteAfterAsyncRegistration = () =>
                    CompleteOrSuspendNativeWait(context, createAllWaitTicket?.Invoke());
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }
            bool DeferMixedMotionWait(NativeCommandContext context)
            {
                if (createRegisteredMotionWaitTicket == null || context.Runtime.RegisteredAsyncCommands.Count == 0)
                    return false;
                context.CompleteAfterAsyncRegistration = () =>
                    CompleteOrSuspendNativeWait(context, createRegisteredMotionWaitTicket());
                return true;
            }
            RegisterPortable(registry, 1, context =>
            {
                var ticket = createAllWaitTicket?.Invoke();
                if (createAllWaitTicket == null)
                    LovePlusFoodDrawCommands.TryCreateRegisteredLoadWait(context.Runtime, out ticket);
                return CompleteOrSuspendNativeWait(context, ticket);
            });
            RegisterPortable(registry, 3, LovePlusScriptProcessCommands.ExecuteModeQuery);
            RegisterPortable(registry, 4, LovePlusScriptProcessCommands.ExecuteModeQuery);
            //The user also excluded the name/alternate-input companions669/957.
            foreach (var native in new uint[] { 627, 628, 630, 631, 632, 649, 650, 651, 652, 654, 655, 656, 658, 659, 669, 957 })
                RegisterPortable(registry, native, SkipRecognition);
            RegisterPortable(registry, 48, context =>
            {
                WriteLastArgument(context, 48);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 49, context =>
            {
                WriteLastArgument(context, 49);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 75, LovePlusFriendSpotVisitCommands.Write);
            registry.Register(80, LovePlusByteFlagCommands.Add);
            RegisterPortable(registry, 84, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 85, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 87, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 90, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 96, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 133, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            RegisterPortable(registry, 138, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 152, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            RegisterPortable(registry, 198, context => LovePlusLightweightQueryCommands.Execute(context, 198));
            RegisterPortable(registry, 238, _ => ScenarioCommandResult.Completed());
            registry.Register(259, context => LovePlusLoverScriptProcessState.ExecuteLegacyKissDrawMode(
                context, presentation as IScenarioMessageVisibilitySink));
            RegisterPortable(registry, 295, context =>
            {
                AddFirstArgumentByLastSelector(context, 295);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 382, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeStateSchoolHoliday)));
            RegisterPortable(registry, 426, context =>
            {
                WriteLastArgument(context, 426);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 427, context =>
            {
                WriteLastArgument(context, 427);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 434, context =>
            {
                WriteLastArgument(context, 434);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 435, context =>
            {
                WriteLastArgument(context, 435);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 436, context =>
            {
                WriteLastArgument(context, 436);
                return ScenarioCommandResult.Completed();
            });
            // A Dream VM installs its own handlers. A normal script using
            // these IDs retains the argument count without touching global input or audio.
            foreach (var native in new uint[] { 439, 440, 441, 442, 443, 444, 445, 446, 447, 448, 449, 450,
                451, 452, 453, 454, 455, 456, 457, 458, 459, 460, 461, 462, 463, 464, 465, 466, 469, 470, 471, 472, 473 })
                RegisterPortable(registry, native, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 519, context =>
            {
                //3f71e8 ->3ef508 ->23c7e4. Optional TalkWindow+dc1;
                // no replay gate, no persistent gameplay/native-key write.
                if (context.Arguments.Count > 0)
                    (presentation as IScenarioMessageAutoSink)?.SetForceAutoMessage(context.RequireLastArgument() != 0);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 572, context =>
            {
                WriteLastArgument(context, 572);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 583, context =>
            {
                if (context.Arguments.Count > 0)
                    WriteLastArgument(context, 583);
                // Native 0x3f73a8: argc == 0 stores r7 (0) as arg0 to clear TalkWindow FaceWindow.
                var selector = context.Arguments.Count == 0 ? 0u : context.RequireLastArgument();
                (presentation as IScenarioFaceWindowSink)?.SetFaceWindow(
                    context.Runtime, context.GameState, selector);
                return ScenarioCommandResult.Completed();
            });
            registry.Register(584, context => SetScriptCameraGaze(context, characterPresentation, head: true));
            registry.Register(585, context => SetScriptCameraGaze(context, characterPresentation, head: false));
            registry.Register(596, context => DispatchScriptFace(context, presentation, queued: true, append: true));
            registry.Register(610, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(619, context =>
            {
                var count = context.Arguments.Count;
                if (count != 0 && TryGetObservedScriptProcess(context, out _))
                    characterPresentation?.SetEyeDirection(unchecked((int)context.RequireLastArgument()));
                return ScenarioCommandResult.Completed((uint)count);
            });
            RegisterPortable(registry, 623, context =>
            {
                WriteLastArgument(context, 623);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 624, context =>
            {
                WriteLastArgument(context, 624);
                return ScenarioCommandResult.Completed();
            });
            registry.Register(626, context =>
            {
                var count = context.Arguments.Count;
                if (count == 3 && TryGetObservedScriptProcess(context, out _))
                    characterPresentation?.ConfigureMouth(context.Arguments);
                return ScenarioCommandResult.Completed((uint)count);
            });
            registry.Register(648, context =>
            {
                // 3f087c writes only the actor's mouth enable byte. In
                // particular, it leaves the ScriptProcess mode intact.
                if (context.Arguments.Count > 0 && TryGetObservedScriptProcess(context, out _))
                    audio?.SetLipSync(context.RequireLastArgument() != 0);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 676, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(676))));
            RegisterPortable(registry, 751, context =>
            {
                if (TryGetObservedScriptProcess(context, out _))
                    context.Runtime.ArmMotionStart(context.Arguments.Count == 0
                        ? -1 : unchecked((int)context.RequireLastArgument()));
                if (DeferMixedMotionWait(context)) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                return CompleteOrSuspendNativeWait(context, new ScenarioAsyncTicket(
                    ScenarioTicketKind.Motion, label: "waitToPlayMotion", motionWaitKind: ScenarioMotionWaitKind.Start,
                    motionStartProcess: context.Runtime));
            });
            RegisterPortable(registry, 752, context =>
            {
                var hasProcess = TryGetObservedScriptProcess(context, out _);
                if (hasProcess && context.Arguments.Count == 1)
                    context.Runtime.MotionWaitThresholdMilliseconds = context.Arguments[0];
                if (DeferMixedMotionWait(context)) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                if (!hasProcess) return CompleteOrSuspendNativeWait(context, null);
                var threshold = context.Runtime.MotionWaitThresholdMilliseconds ??
                    throw new NotSupportedException("Original ScriptProcess+29c motion wait threshold is unavailable.");
                return ScenarioCommandResult.Suspended(
                    new ScenarioAsyncTicket(ScenarioTicketKind.Motion, threshold, "waitMotionElapsedTime",
                        motionWaitKind: ScenarioMotionWaitKind.FrameElapsed),
                    (uint)context.Arguments.Count, preserveNativeReturnValue: true);
            });
            RegisterPortable(registry, 942, context =>
            {
                RequestNativeMainMotion(context, presentation, force: true);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 29, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(28))));
            // 3b0380: absent DatePlay owner returns zero without consuming RNG.
            // A date transaction replaces this with its indexed byte-cache owner.
            registry.Register(139, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 894, context =>
            {
                RequireArity(context, 3, "itemChangeState");
                context.GameState.WriteNativeValue(
                    NativeCompositeKey(894, context.RequireArgument(0), context.RequireArgument(1)),
                    context.RequireArgument(2));
                return ScenarioCommandResult.Completed();
            });
            registry.Register(837, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 562, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(562, context.RequireLastArgument()), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 97, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 101, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 852, context =>
            {
                WriteArgumentTuple(context, 852);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 86, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 611, context =>
            {
                RequireArity(context, 2, "foodFoodset2Foodelement");
                var value = context.GameState.ReadNativeValue(
                    NativeCompositeKey(611, context.RequireArgument(0), context.RequireArgument(1)),
                    context.RequireLastArgument());
                return ScenarioCommandResult.Completed(value);
            });
            RegisterPortable(registry, 100, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 297, context =>
            {
                AddFirstArgumentByLastSelector(context, 297);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 92, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 91, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 703, context =>
            {
                WriteArgumentTuple(context, 703);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 324, LovePlusFriendSpotVisitCommands.CheckLevel);
            registry.Register(484, context =>
            {
                //No global L+ task in the isolated factory. The actual task
                //installs its shared InfoPlate owner before starting its VM.
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(181, LovePlusLoverDateWeatherContext.ExecuteWeatherChange);
            RegisterPortable(registry, 564, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(564), 1);
                context.GameState.WriteNativeValue(NativeKey(564, 1), LastOrDefault(context));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 119, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(119), LastOrDefault(context));
                context.GameState.WriteNativeValue(NativeKey(119, 1), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 124, context =>
            {
                var selectedMap = LastOrDefault(context);
                if (selectedMap is 8 or 9)
                    return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                WriteArgumentTuple(context, 124);
                return ScenarioCommandResult.Completed(selectedMap);
            });
            RegisterPortable(registry, 563, context =>
            {
                var key = context.RequireLastArgument();
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(562, key),
                    context.GameState.ReadNativeValue(NativeKey(563, key))));
            });
            RegisterPortable(registry, 293, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(293, context.RequireLastArgument()))));
            registry.Register(157, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 565, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(564), 0);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 857, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 1009, context =>
            {
                RequireArity(context, 2, "itemGetEvent");
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeCompositeKey(894, context.RequireArgument(0), context.RequireArgument(1)),
                    context.GameState.ReadNativeValue(
                        NativeCompositeKey(1009, context.RequireArgument(0), context.RequireArgument(1)))));
            });
            RegisterPortable(registry, 930, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(930, context.RequireLastArgument()))));
            RegisterPortable(registry, 716, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(716))));
            RegisterPortable(registry, 352, context =>
            {
                WriteArgumentTuple(context, 352);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 741, context =>
            {
                SetFirstArgumentByLastSelector(context, 741);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 143, context =>
                ScenarioCommandResult.Completed(uint.MaxValue)); //3ae3b4: absent Date
            RegisterPortable(registry, 287, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(287))));
            RegisterPortable(registry, 298, context =>
            {
                context.GameState.AddNativeValue(NativeKey(298), context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 351, context =>
            {
                WriteArgumentTuple(context, 351);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 81, context =>
            {
                if (context.Arguments.Count >= 2)
                    LovePlusFriendTimeFlags.Add(context.GameState,
                        context.RequireLastArgument(), context.RequireArgument(context.Arguments.Count - 2));
                return ScenarioCommandResult.Completed();
            });
            registry.Register(838, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 919, context =>
            {
                RequireArity(context, 2, "foodGetHerCookingFoodsetByGenre");
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeCompositeKey(919, context.RequireArgument(0), context.RequireArgument(1))));
            });
            RegisterPortable(registry, 89, LovePlusRelationshipParameterCommands.Execute);
            registry.Register(876, LovePlusLoverScriptProcessState.ExecuteKissResourceCommand);
            RegisterPortable(registry, 59, context => ScenarioCommandResult.Completed(
                context.Arguments.Count == 0 ? uint.MaxValue : unchecked((uint)LovePlusMapAreaRules.Area(context.RequireLastArgument()))));
            RegisterPortable(registry, 1075, context =>
            {
                WriteLastArgument(context, 1075);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 171, context => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 601, context =>
                LovePlusScriptProcessCommands.GetProcess(context.Runtime)?.SetUmbrellaMode(context) ??
                    ScenarioCommandResult.Completed((uint)context.Arguments.Count));

            RegisterPortable(registry, 1027, LovePlusLoverDateArchiveCapture.CompleteAbsentCommand);
            RegisterPortable(registry, 1030, LovePlusLoverDateArchiveCapture.CompleteAbsentCommand);
            RegisterPortable(registry, 320, _ => ScenarioCommandResult.Completed(ushort.MaxValue)); // absent outing inventory owner
            RegisterPortable(registry, 225, context =>
            {
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true
                    ? unchecked((uint)(process.InteractionLegacyState?.CachedReaction ?? 0))
                    : (uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 180, context =>
                ScenarioCommandResult.Completed(context.GameState.NativeWeather.DateWeather));
            RegisterPortable(registry, 312, context =>
            {
                WriteLastArgument(context, 312);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 602, context =>
            {
                WriteLastArgument(context, 602);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 483, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(483))));
            RegisterPortable(registry, 1028, context => ScenarioCommandResult.Completed(unchecked((uint)
                (context.Runtime.LoverDateStageContext?.DateOwner.GetArchiveFlag(LastOrDefault(context)) ?? 0))));
            RegisterPortable(registry, 1029, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 1056, context =>
            {
                // Shares 519's 3ef508 -> 23c7e4 TalkWindow owner.
                if (context.Arguments.Count > 0)
                    (presentation as IScenarioMessageAutoSink)?.SetForceAutoMessage(context.RequireLastArgument() != 0);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 58, context => ScenarioCommandResult.Completed(context.Arguments.Count == 0
                ? uint.MaxValue : unchecked((uint)LovePlusMapBackgroundRules.MainMap(context.RequireLastArgument()))));
            // Retail 3f5b5c -> 402394: these five travel commands are handled
            // without reading arguments or owners. This also applies outside
            // a TravelSession; do not invent scores or portable native state.
            foreach (var native in new uint[] { 417, 418, 419, 420, 424 })
                registry.Register(native, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 107, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(107))));
            RegisterPortable(registry, 132, context =>
                ScenarioCommandResult.Completed(context.Runtime.LoverDateStageContext?.Warmth ?? 0u));
            RegisterPortable(registry, 349, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(348), 0);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 348, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(348), LastOrDefault(context, 1));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 883, context =>
            {
                WriteArgumentTuple(context, 883);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 815, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(815))));
            RegisterPortable(registry, 918, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(918, context.RequireLastArgument()))));
            RegisterPortable(registry, 165, context => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 573, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(573, context.RequireLastArgument()), 1)));
            RegisterPortable(registry, 879, LovePlusLoverFoodSession.Execute);
            //3f55cc/native1000 initializes464, including absent ScriptProcess.
            //A present process binds its original replay/date gates separately.
            RegisterPortable(registry, 1000, context => ScenarioCommandResult.Completed(464));
            RegisterPortable(registry, 1094, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(1094))));
            RegisterPortable(registry, 115, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(115, LastOrDefault(context)))));
            RegisterPortable(registry, 57, context => ScenarioCommandResult.Completed(context.Arguments.Count == 0
                ? uint.MaxValue : unchecked((uint)LovePlusMapBackgroundRules.Background(context.RequireLastArgument()))));
            RegisterPortable(registry, 1043, context => ScenarioCommandResult.Completed(
                LovePlusScriptProcessCommands.GetProcess(context.Runtime)?.InteractionLegacyState != null ? 1u : 0u));
            RegisterPortable(registry, 122, context =>
            {
                WriteArgumentTuple(context, 122);
                return ScenarioCommandResult.Completed(LastOrDefault(context));
            });
            RegisterPortable(registry, 386, context =>
            {
                var day = context.RequireLastArgument();
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(386, day),
                    context.GameState.ReadNativeValue(NativeKey(425, day))));
            });
            RegisterPortable(registry, 423, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(423, context.RequireLastArgument()),
                    context.GameState.ReadNativeValue(NativeKey(421, 1)))));
            RegisterPortable(registry, 477, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(477), 1)));
            RegisterPortable(registry, 923, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(923, context.RequireLastArgument()))));
            RegisterPortable(registry, 127, context =>
            {
                context.GameState.IncrementNativeValue(NativeKey(127));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 134, context =>
                ScenarioCommandResult.Completed(0)); // absent DatePlay owner
            RegisterPortable(registry, 345, context =>
            {
                RequireArity(context, 2, "getPresentReaction");
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeCompositeKey(345, context.RequireArgument(0), context.RequireArgument(1))));
            });
            RegisterPortable(registry, 571, context =>
            {
                RequireArity(context, 2, "foodRequestGetEatableFoodKind");
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeCompositeKey(571, context.RequireArgument(0), context.RequireArgument(1)),
                    context.RequireArgument(0)));
            });
            RegisterPortable(registry, 858, context => ScenarioCommandResult.Completed(context.Arguments.Count == 0
                ? 0u : LovePlusLoverDateWalkRules.BackgroundFlag858(context.RequireLastArgument())));
            registry.Register(875, LovePlusLoverScriptProcessState.ExecuteKissResourceCommand);
            RegisterPortable(registry, 1095, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(1094), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1096, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(1094), 0);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 755, context =>
            {
                WriteArgumentTuple(context, 755);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1141, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(1141), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 234, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(234))));
            RegisterPortable(registry, 327, context =>
            {
                context.GameState.IncrementNativeValue(NativeKey(327));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 83, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 88, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 1021, context =>
            {
                if (context.Arguments.Count >= 4)
                    throw new NotSupportedException("Tutorial popup requires the actual slot Guide and view owner.");
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            registry.Register(1161, LovePlusLoverSkinshipHost.ExecuteShortKissWithoutController);
            RegisterPortable(registry, 114, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(114))));
            RegisterPortable(registry, 126, context =>
            {
                WriteArgumentTuple(context, 126);
                return ScenarioCommandResult.Completed(LastOrDefault(context));
            });
            RegisterPortable(registry, 140, context => ScenarioCommandResult.Completed(1)); //3abf18: absent Date
            RegisterPortable(registry, 146, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            RegisterPortable(registry, 186, LovePlusFashionFeedbackPreferenceCommands.Execute);
            RegisterPortable(registry, 190, LovePlusFashionFeedbackPreferenceCommands.Execute);
            RegisterPortable(registry, 192, LovePlusFashionFeedbackPreferenceCommands.Execute);
            RegisterPortable(registry, 346, context =>
            {
                WriteArgumentTuple(context, 346);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 787, context =>
            {
                LovePlusLoverQuizRuntime.Session(context.Runtime).SetCategory(context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 845, context =>
                ScenarioCommandResult.Completed(LovePlusLoverQuizRuntime.Session(context.Runtime).CanRetry ? 1u : 0u));
            RegisterPortable(registry, 846, context =>
            {
                LovePlusLoverQuizRuntime.Session(context.Runtime).Retry();
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1067, context => LovePlusLightweightQueryCommands.Execute(context, 1067));
            registry.Register(1162, context =>
            {
                // 402478 -> 1fcb38. Unlock the current model's target without restarting its transition.
                (presentation as IScenarioFaceColorSink)?.UnlockFaceColor();
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 63, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(63))));
            RegisterPortable(registry, 756, context =>
            {
                WriteArgumentTuple(context, 756);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 422, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(421, 1), 0);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1142, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(1141), 0);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 218, context => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 326, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(326))));
            RegisterPortable(registry, 421, context =>
            {
                WriteArgumentTuple(context, 421);
                context.GameState.WriteNativeValue(NativeKey(421, 1), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 730, context =>
            {
                AddFirstArgumentByLastSelector(context, 730);
                return ScenarioCommandResult.Completed();
            });
            // 402d28: absent legacy interaction owner has no points to write.
            // Both statements retain the original call-frame arity accumulator.
            RegisterPortable(registry, 963, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 62, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(62))));
            RegisterPortable(registry, 347, LovePlusHairLengthRequestCommands.Execute);
            RegisterPortable(registry, 612, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(612, context.RequireLastArgument()))));
            RegisterPortable(registry, 818, LovePlusLoverDateRainyMapSelection.ReadProcessResult);
            // 3f8104/3f8124 read ScriptProcess+260/+264, or return zero
            // when the process is absent. These are not player save values.
            registry.Register(1087, context => ScenarioCommandResult.Completed(
                (context.Runtime.LoverScriptProcess ?? context.Runtime.LoverDateStageContext?.Process)
                    ?.BackgroundPeriodFlags ?? 0u));
            registry.Register(1088, context => ScenarioCommandResult.Completed(
                (context.Runtime.LoverScriptProcess ?? context.Runtime.LoverDateStageContext?.Process)
                    ?.BackgroundSeasonFlags ?? 0u));
            RegisterPortable(registry, 188, LovePlusFashionFeedbackPreferenceCommands.Execute);
            RegisterPortable(registry, 350, context =>
                //3fbd3c checks only the unsigned item ID range, not inventory.
                ScenarioCommandResult.Completed(context.Arguments.Count > 0 && context.RequireLastArgument() <= 512 ? 1u : 0u));
            RegisterPortable(registry, 748, context => ScenarioCommandResult.Completed(
                context.Runtime.UniqueRandom.Next(unchecked((byte)LastOrDefault(context)))));
            RegisterPortable(registry, 1066, context =>
                ScenarioCommandResult.Completed((audio as IScenarioBackgroundMusicState)?.CurrentBackgroundMusicVolume ?? 0u));
            RegisterPortable(registry, 106, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(106))));
            RegisterPortable(registry, 117, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(117))));
            RegisterPortable(registry, 168, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(168))));
            RegisterPortable(registry, 174, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 193, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 194, LovePlusFashionFeedbackPreferenceCommands.Execute);
            RegisterPortable(registry, 223, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(223))));
            RegisterPortable(registry, 262, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(262))));
            RegisterPortable(registry, 697, context =>
            {
                WriteLastArgument(context, 697);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 700, context =>
            {
                WriteArgumentTuple(context, 700);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 829, LovePlusLoverDateMediaCommands.WithoutInventory);
            RegisterPortable(registry, 885, context =>
            {
                WriteArgumentTuple(context, 885);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1065, context =>
            {
                SetFirstArgumentByLastSelector(context, 1065);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1164, context =>
                LovePlusScriptProcessCommands.GetProcess(context.Runtime)?.SetRepeatInterrupt(context) ??
                    ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(1140, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            foreach (var native in new uint[] { 1134, 1135, 1136, 1137, 1138, 1139, 1143,
                1151, 1152, 1153, 1154, 1155, 1156, 1157, 1158, 1159, 1177 })
                registry.Register(native, ExecuteRenewalStageCommand);
            registry.Register(301, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 1112, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 123, context =>
            {
                context.GameState.IncrementNativeValue(NativeKey(123));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 231, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(231))));
            RegisterPortable(registry, 334, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 335, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 336, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 481, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(481))));
            // Retail preserves arity for both tutorial markers. The next SOB2
            // jump, rather than the native command, returns to the previous step.
            registry.Register(508, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(514, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 690, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(690))));
            RegisterPortable(registry, 1099, context =>
            {
                context.GameState.AddNativeValue(NativeKey(1099), context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 32, context =>
            {
                WriteLastArgument(context, 32);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 747, context =>
            {
                var seed = context.Runtime.UniqueRandomSeed ??
                    throw new NotSupportedException("Unique random initialization requires its script clock and player birthday.");
                context.Runtime.UniqueRandom.Initialize(unchecked((byte)LastOrDefault(context)), seed());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 99, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(99))));
            RegisterPortable(registry, 116, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(116))));
            RegisterPortable(registry, 120, context =>
            {
                context.GameState.IncrementNativeValue(NativeKey(120));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 125, context =>
            {
                context.GameState.IncrementNativeValue(NativeKey(125));
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 147, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count)); // absent DatePlay owner
            // Original150 jumps directly to the common dispatcher return.
            // It does not store a date result or write a portable native key.
            registry.Register(150, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 170, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 173, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 175, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            RegisterPortable(registry, 184, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 205, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 224, context =>
            {
                WriteLastArgument(context, 224);
                context.GameState.WriteNativeValue(NativeKey(223), context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 226, LovePlusLoverDateUmbrellaQuery.ExecuteDefault);
            RegisterPortable(registry, 237, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeStateSituation)));
            RegisterPortable(registry, 310, context =>
            {
                context.GameState.AddNativeValue(NativeKey(310), context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 395, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(395, context.RequireLastArgument()))));

            RegisterPortable(registry, 613, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(613, context.RequireLastArgument()))));
            RegisterPortable(registry, 671, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(671, context.RequireLastArgument()))));
            RegisterPortable(registry, 695, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 762, context =>
            {
                WriteArgumentTuple(context, 762);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 774, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(774, context.RequireLastArgument()), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 831, LovePlusLoverDateMediaCommands.ReadBoundMovieTaste);
            // DatePlay installs its real umbrella owner.3ad7b8 is a no-op
            // without that owner; a generic native-value flag is not its state.
            RegisterPortable(registry, 867, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 920, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(920, context.RequireLastArgument()))));
            RegisterPortable(registry, 924, context =>
            {
                RequireArity(context, 2, "foodGetObentoResult");
                return ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeCompositeKey(924, context.RequireArgument(0), context.RequireArgument(1))));
            });
            RegisterPortable(registry, 973, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 974, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 1093, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(1093))));
            RegisterPortable(registry, 1173, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(NativeKey(1173))));
            RegisterPortable(registry, 625, context =>
            {
                WriteLastArgument(context, 625);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 199, context => LovePlusLightweightQueryCommands.Execute(context, 199));
            RegisterPortable(registry, 701, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(701, context.RequireLastArgument()))));
            RegisterPortable(registry, 704, context =>
            {
                WriteArgumentTuple(context, 704);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 728, context =>
                ScenarioCommandResult.Completed(context.GameState.ReadNativeValue(
                    NativeKey(774, context.RequireLastArgument()))));
            RegisterPortable(registry, 949, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 950, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 991, context =>
            {
                context.GameState.WriteNativeValue(NativeKey(991), 1);
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 947, LovePlusPhotographySession.ExecuteWithoutCamera);
            registry.Register(104, LovePlusScriptCallingNameVoice.ExecuteSetKind);
            registry.Register(105, LovePlusScriptCallingNameVoice.ExecuteGetKind);
            RegisterPortable(registry, 485, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 490, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 901, context => ExecuteGenericPortableCommand(context));
            //Original release code.bin native2/isSDK_FINALROM is constant1,
            //independent of arity, ScriptProcess presence or replay state.
            registry.Register(2, context => ScenarioCommandResult.Completed(1));
            RegisterPortable(registry, 169, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 300, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 727, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 913, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 943, LovePlusLoverAppearanceRequests.ExecuteRequest);
            registry.Register(1114, context => ScenarioCommandResult.Completed(
                context.Arguments.Count != 0 && LovePlusMapBackgroundRules.IsMovementOr3DBackground(context.RequireLastArgument()) ? 1u : 0u));
            // Absent-appointment fallback only. Bound hosts install the actual
            // Process+88 rules through LovePlusTravelAppointmentCommands.
            registry.Register(1149, context => ScenarioCommandResult.Completed(0));
            registry.Register(1150, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 491, context => ExecuteGenericPortableCommand(context));
            //3f81b0→35f030: last pushed signed-short spot, absent args=-1.
            //No ScriptProcess-presence or replay guard; this is not native59.
            RegisterPortable(registry, 1085, context => ScenarioCommandResult.Completed(context.Arguments.Count == 0
                ? uint.MaxValue : unchecked((uint)LovePlusSpotAreaRules.Area(context.RequireLastArgument()))));
            RegisterPortable(registry, 60, context => ScenarioCommandResult.Completed(context.Arguments.Count == 0
                ? 0u : unchecked((uint)LovePlusSpotAreaRules.StationBackground(context.RequireLastArgument()))));
            RegisterPortable(registry, 94, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 95, LovePlusRelationshipParameterCommands.Execute);
            RegisterPortable(registry, 110, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 142, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            registry.Register(144, LovePlusLoverDateEventCommands.ExecuteWithoutDateResolver);
            registry.Register(149, LovePlusLoverDateRelationshipContext.ExecuteNextSpotTaste);
            RegisterPortable(registry, 161, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 166, context => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 167, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 182, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 189, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 191, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 195, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 235, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 272, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 296, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 328, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 331, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 332, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 333, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 337, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 512, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 588, LovePlusFriendSpotVisitCommands.Read);
            RegisterPortable(registry, 600, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 604, context => ExecuteGenericPortableCommand(context));
            // 3fef08 -> 3fc058 literal-zero dispatch.
            RegisterPortable(registry, 638, _ => ScenarioCommandResult.Completed(0u));
            RegisterPortable(registry, 729, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 796, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 805, c => ScenarioCommandResult.Completed((uint)c.Arguments.Count));
            RegisterPortable(registry, 806, LovePlusLoverDateMediaCommands.WithoutInventory);
            RegisterPortable(registry, 817, context => ScenarioCommandResult.Completed(uint.MaxValue)); // absent DatePlay owner
            RegisterPortable(registry, 819, _ => ScenarioCommandResult.Completed(1));
            RegisterPortable(registry, 830, LovePlusLoverDateMediaCommands.WithoutInventory);
            RegisterPortable(registry, 832, LovePlusLoverDateMediaCommands.ReadGenre);
            RegisterPortable(registry, 833, LovePlusLoverDateMediaCommands.ReadCdTaste);
            RegisterPortable(registry, 849, context =>
            {
                context.Runtime.UniqueRandom.Clear();
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 859, LovePlusSpotMoodCommands.Execute);
            RegisterPortable(registry, 862, context => ExecuteGenericPortableCommand(context));
            registry.Register(868, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 870, LovePlusLoverFoodMenuCatalog.ExecuteQuery);
            RegisterPortable(registry, 871, LovePlusLoverFoodMenuCatalog.ExecuteQuery);
            RegisterPortable(registry, 880, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 903, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 907, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 916, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 917, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 928, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 959, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 960, LovePlusCallingNameCommands.Execute);
            RegisterPortable(registry, 964, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 967, LovePlusItemNameTextCommands.Execute);
            RegisterPortable(registry, 972, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 989, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1005, context => ScenarioCommandResult.Completed(3)); // absent DatePlay owner
            RegisterPortable(registry, 1059, LovePlusPhotographySession.ExecuteWithoutCamera);
            registry.Register(1076, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 1090, context =>
                ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 1100, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1101, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1109, LovePlusPhotographySession.ExecuteWithoutCamera);
            registry.Register(1120, LovePlusLoverDateAvailability.ExecuteSwimming);
            //The primary table retains arity; the process post-handler at
            //402ce8 owns +315. A Date recording owner replaces this binding.
            RegisterPortable(registry, 1165, LovePlusProcessSelectionLogCommands.ExecuteToggle);
            RegisterPortable(registry, 1178, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 399, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 753, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 754, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 294, context => ExecuteGenericPortableCommand(context));
            registry.Register(402, context => ScenarioCommandResult.Completed(
                LovePlusReviewedStateQueryCommands.TryGetInputs(context.Runtime, out var input) && input.ProcessPresent
                    ? input.CourtRtcDays?.Invoke() ?? 0u : 0u));
            RegisterPortable(registry, 511, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 629, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 646, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 702, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 719, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 751, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 767, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 926, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1024, context => ScenarioCommandResult.Completed(
                context.Runtime.LoverDateStageContext?.DateOwner.ReadLoadedRecordCount() ?? 0u));
            RegisterPortable(registry, 1042, _ => ScenarioCommandResult.Completed());
            RegisterPortable(registry, 1058, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1070, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1071, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1103, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 1104, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 160, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 162, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 219, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 233, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 432, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 433, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 506, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 513, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 661, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 689, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 715, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 739, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 776, context => ExecuteGenericPortableCommand(context));
            registry.Register(781, LovePlusFriendStateCommands.ReadAppliedPlayerType);
            RegisterPortable(registry, 932, LovePlusHairLengthRequestCommands.Execute);
            registry.Register(951, context =>
            {
                var input = LovePlusCameraPresentationCommands.Read(context.Runtime);
                if (context.Arguments.Count != 0 && input?.ProcessPresent == true)
                    input.Studio?.Change3DMode(context.RequireLastArgument() != 0);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 1098, context => ExecuteGenericPortableCommand(context));
            registry.Register(783, LovePlusLoverQuizRuntime.InitializeCommand);
            RegisterPortable(registry, 784, context => ScenarioCommandResult.Suspended(
                LovePlusLoverQuizRuntime.Session(context.Runtime).Show(context.GameState, presentation),
                (uint)context.Arguments.Count));
            RegisterPortable(registry, 785, context => ScenarioCommandResult.Completed(
                LovePlusLoverQuizRuntime.Session(context.Runtime).CheckAnswer(context.RequireLastArgument())));
            RegisterPortable(registry, 786, context => ScenarioCommandResult.Completed(
                LovePlusLoverQuizRuntime.Session(context.Runtime).Correct));
            RegisterPortable(registry, 872, LovePlusLoverFoodMenuCatalog.ExecuteQuery);
            RegisterPortable(registry, 1105, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 1115, context => ScenarioCommandResult.Completed(
                context.Arguments.Count != 0 && LovePlusMapBackgroundRules.IsValidSpot(context.RequireLastArgument()) ? 1u : 0u));
            RegisterPortable(registry, 1179, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 61, context => ScenarioCommandResult.Completed(467)); // absent DatePlay owner
            RegisterPortable(registry, 111, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 112, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 118, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 121, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 141, LovePlusLoverDateFlowCommands.ExecuteAbsent);
            RegisterPortable(registry, 148, context => ExecuteGenericPortableCommand(context));
            registry.Register(177, context => ScenarioCommandResult.Completed()); // absent Date owner
            registry.Register(178, context => ScenarioCommandResult.Completed()); // absent Date owner
            RegisterPortable(registry, 179, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 183, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 185, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 187, LovePlusFashionFeedbackCheckCommands.Execute);
            RegisterPortable(registry, 196, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 197, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 220, context => ExecuteGenericPortableCommand(context));
            registry.Register(228, context => LovePlusLegacySkinshipResources.ExecuteReadyQuery(context,
                LovePlusScriptProcessCommands.GetProcess(context.Runtime)));
            foreach (var native in LovePlusLoverScriptProcessState.KissStateCommands)
                registry.Register(native, LovePlusLoverScriptProcessState.ExecuteKissStateCommand);
            RegisterPortable(registry, 282, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 329, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 330, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 416, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 438, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 505, context => ExecuteGenericPortableCommand(context));
            registry.Register(516, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 570, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 597, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 603, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 605, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 606, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 609, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 664, context => ScenarioCommandResult.Completed(
                context.Arguments.Count >= 1 && LovePlusFriendTimeFlags.IsEnabled(
                    context.GameState, context.RequireArgument(0)) ? 1u : 0u));
            RegisterPortable(registry, 677, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 705, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 709, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 722, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 732, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 736, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 740, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 771, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 795, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 802, c =>
                LovePlusLoverRoomEventCommands.Execute(c, LovePlusScriptProcessCommands.GetProcess(c.Runtime)));
            RegisterPortable(registry, 803, c =>
                LovePlusLoverRoomEventCommands.Execute(c, LovePlusScriptProcessCommands.GetProcess(c.Runtime)));
            RegisterPortable(registry, 807, c => ScenarioCommandResult.Completed((uint)c.Arguments.Count));
            RegisterPortable(registry, 808, LovePlusLoverDateMediaCommands.WithoutInventory);
            RegisterPortable(registry, 814, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 822, LovePlusLoverStatisticsState.ExecuteUnboundPlayerRoomCommand);
            RegisterPortable(registry, 823, LovePlusLoverStatisticsState.ExecuteUnboundPlayerRoomCommand);
            RegisterPortable(registry, 824, context => LovePlusLightweightQueryCommands.Execute(context, 824));
            RegisterPortable(registry, 844, context => ScenarioCommandResult.Completed(
                LovePlusLoverQuizRuntime.Session(context.Runtime).IsFinished ? 1u : 0u));
            RegisterPortable(registry, 848, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 860, _ => ScenarioCommandResult.Completed(1));
            RegisterPortable(registry, 861, c => ScenarioCommandResult.Completed((uint)c.Arguments.Count));
            RegisterPortable(registry, 863, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 878, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 884, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 890, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 893, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 921, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 939, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 955, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 956, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 958, context => LovePlusLightweightQueryCommands.Execute(context, 958));
            RegisterPortable(registry, 961, LovePlusProcessPersonEyesCommands.Execute);
            // 3f9488/3f2ae0: absent ScriptProcess/Player owner returns zero.
            // Live scene owners bind their actual four ability records.
            RegisterPortable(registry, 962, context => LovePlusLightweightQueryCommands.Execute(context, 962));
            LovePlusLoverDateArchiveCapture.ConfigureSnapshotQueries(registry, false, 0, null);
            LovePlusLoverDateArchiveCapture.ConfigureEventPersonalityQuery(registry, false, 0, 0);
            RegisterPortable(registry, 999, context => ScenarioCommandResult.Completed(513)); //No Date owner.
            RegisterPortable(registry, 1006, context => ScenarioCommandResult.Completed()); // absent DatePlay owner
            RegisterPortable(registry, 1007, context => ScenarioCommandResult.Completed(1)); // absent DatePlay owner
            RegisterPortable(registry, 1008, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1020, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1068, context => ScenarioCommandResult.Completed(
                LovePlusLoverDateLunchBoxMap.Background(LastOrDefault(context, 0)) >= 0 ? 1u : 0u));
            RegisterPortable(registry, 1069, context => LovePlusLightweightQueryCommands.Execute(context, 1069));
            RegisterPortable(registry, 1081, context =>
            {
                // 3f55cc -> 4998d8. The second original write addresses
                // scene+70+8c; it is not aliased to an unrelated portable key.
                new LovePlusLoverStatisticsState(context.GameState).TryRecordCallingDate();
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 1089, context => ScenarioCommandResult.Completed(
                unchecked((uint)LovePlusLoverDateLunchBoxMap.Background(LastOrDefault(context, 0)))));
            RegisterPortable(registry, 1091, context => LovePlusLightweightQueryCommands.Execute(context, 1091));
            RegisterPortable(registry, 1106, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 1107, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 1116, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1118, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1163, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count)); //Absent process/manager.
            LovePlusLoverDateBitFlag.Configure(registry);
            RegisterPortable(registry, 742, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 743, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 827, context => ExecuteGenericPortableCommand(context));
            //5a1a8c leaves the accumulator alone when Process+184 is absent.
            registry.Register(1125, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            registry.Register(1126, context =>
            {
                var arity = (uint)context.Arguments.Count;
                context.CompleteAfterAsyncRegistration = () => LovePlusTravelDreamSession.PollGameOnNextFrame(arity);
                return ScenarioCommandResult.Completed(arity);
            });
            RegisterPortable(registry, 321, LovePlusFriendSpotVisitCommands.SetSelectedSpot);
            RegisterPortable(registry, 322, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 489, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 828, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 886, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1108, LovePlusPhotographySession.ExecuteWithoutCamera);
            //Release opcode87 reaches the shared dispatch tail. The actual kiss statistics have other consumers.
            registry.Register(406, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 407, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 408, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 415, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 430, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 482, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 492, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 504, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 509, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 640, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 641, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 647, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 667, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 707, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 731, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 733, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 768, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 769, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 772, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 777, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 789, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 793, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 826, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 834, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 902, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 906, LovePlusPhotographySession.ExecuteWithoutCamera);
            RegisterPortable(registry, 935, LovePlusLoverAccessoryConversation.WithoutTopic);
            RegisterPortable(registry, 937, LovePlusLoverAccessoryConversation.WithoutTopic);
            RegisterPortable(registry, 953, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1004, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1025, context => ScenarioCommandResult.Completed(
                context.Runtime.LoverDateStageContext?.DateOwner.ReadRecordedBackground(LastOrDefault(context)) ?? 489u));
            RegisterPortable(registry, 1026, LovePlusLoverDateArchiveCapture.CompleteAbsentCommand);
            RegisterPortable(registry, 1074, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1086, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1117, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1160, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1168, context => ScenarioCommandResult.Completed(
                LovePlusRenewalTutorialUiState.ExecuteVisibility(context.Arguments,
                    HasRenewalInteractionManager(context.Runtime), context.Runtime.LoverSkinshipHost?.TutorialUi)));
            RegisterPortable(registry, 474, context =>
            {
                var arity = (uint)context.Arguments.Count;
                var hasScreenTask = false;
                if (LovePlusScriptProcessCommands.GetProcess(context.Runtime) != null)
                {
                    hasScreenTask = (screen as IScenarioMiniDreamScreenSink)?.BeginMiniDream(context.Runtime) == true;
                    (presentation as IScenarioMessageAutoSink)?.SetForceAutoMessage(true);
                }
                context.CompleteAfterAsyncRegistration = () =>
                {
                    var wait = hasScreenTask ? createAllWaitTicket?.Invoke() : null;
                    return ScenarioCommandResult.Suspended(wait ??
                        new ScenarioAsyncTicket(ScenarioTicketKind.Timer, label: "miniDreamStart:frame"),
                        arity, preserveNativeReturnValue: true);
                };
                return ScenarioCommandResult.Completed(arity);
            });
            registry.Register(475, LovePlusMiniDreamCommands.Call);
            RegisterPortable(registry, 476, context =>
            {
                if (LovePlusScriptProcessCommands.GetProcess(context.Runtime) != null)
                {
                    (presentation as IScenarioMessageAutoSink)?.SetForceAutoMessage(false);
                    (screen as IScenarioMiniDreamScreenSink)?.EndMiniDream(context.Runtime);
                }
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            });
            RegisterPortable(registry, 660, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 764, LovePlusLoverScriptTextCommands.ExecuteBound);
            registry.Register(103, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 108, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 163, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 164, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 299, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 303, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 364, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 369, CompleteAbsentRegisteredWait);
            RegisterPortable(registry, 370, LovePlusCosplayTimerSession.ReadAbsentTimer);
            RegisterPortable(registry, 378, context => ScenarioCommandResult.Completed(context.GameState.NextRandom(3)));
            //Retail3fc058 is the literal-zero dispatch, not an appointment counter.
            registry.Register(393, context => ScenarioCommandResult.Completed(0));
            RegisterPortable(registry, 409, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 429, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 431, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 437, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 493, LovePlusLoverAppearanceRequests.ReadFashionType);
            RegisterPortable(registry, 496, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 507, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 510, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 515, context => ExecuteGenericPortableCommand(context));
            registry.Register(558, LovePlusMiniGameScriptProcess.Execute);
            RegisterPortable(registry, 566, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 567, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 568, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 582, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 633, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 635, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 639, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 642, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 643, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 644, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 645, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 672, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 673, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 674, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 675, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 680, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 681, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 682, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 688, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 691, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 692, context => ExecuteGenericPortableCommand(context));
            // 3fedf0 reads ScriptRecognitionVoice+a4; in [tka]922 the first valid dictionary entry maps to word index 0.
            RegisterPortable(registry, 699, context => ScenarioCommandResult.Completed(
                IsFriendVoiceEncounter922(context.Runtime) ? 0u : (uint)context.Arguments.Count));
            RegisterPortable(registry, 708, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 711, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 713, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 714, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 717, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 718, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 720, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 721, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 723, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 724, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 725, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 726, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 734, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 735, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 737, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 738, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 744, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 745, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 758, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 759, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 760, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 761, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 766, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 773, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 775, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 778, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 780, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 790, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 791, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 792, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 794, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 800, LovePlusLoverFoodTextCommands.Execute);
            RegisterPortable(registry, 809, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 810, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 811, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 812, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 813, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 816, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 835, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 856, context => ExecuteGenericPortableCommand(context));
            registry.Register(869, _ => ScenarioCommandResult.Completed(0));
            RegisterPortable(registry, 877, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 933, LovePlusLoverAccessoryConversation.WithoutTopic);
            RegisterPortable(registry, 934, CompleteAbsentRegisteredWait);
            RegisterPortable(registry, 938, LovePlusLoverAccessoryConversation.WithoutTopic);
            RegisterPortable(registry, 944, LovePlusLoverAppearanceRequests.ExecuteRequest);
            RegisterPortable(registry, 945, LovePlusLoverAppearanceRequests.ExecuteRequest);
            RegisterPortable(registry, 946, LovePlusLoverAppearanceRequests.ExecuteRequest);
            RegisterPortable(registry, 990, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 997, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1012, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1013, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1014, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1036, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1047, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1072, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1073, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1102, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1147, context => ExecuteGenericPortableCommand(context));
            registry.Register(1180, LovePlusFriendSpotVisitCommands.ClearBackgroundPeriodLook);
            RegisterPortable(registry, 102, LovePlusLoverScriptTextCommands.ExecuteBound);
            RegisterPortable(registry, 765, LovePlusLoverScriptTextCommands.ExecuteBound);
            RegisterPortable(registry, 788, context =>
            {
                LovePlusLoverQuizRuntime.Session(context.Runtime).SetCategoryFromWeek(context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 908, context => ExecuteGenericPortableCommand(context));
            registry.Register(1061, context =>
            {
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                //Original4005d8 checks Process, then the actual App submenu.
                //No arity gate, persistence or asynchronous wait is involved.
                if (process != null && screen != null)
                {
                    var submenu = screen as IScenarioNormalizedSubMenuSink ??
                        throw new NotSupportedException("The current screen has no original submenu normalization consumer.");
                    submenu.NormalizeSubMenu(process.Replay == 0 ? 1u : 4u);
                }
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }, replace: true);
            RegisterPortable(registry, 1170, context => ReadRenewalTutorialResult(context, kiss: true));
            RegisterPortable(registry, 1181, context =>
            {
                // Original dispatch 0x003f8ecc requires >1 arguments, even
                // though the staged scripts call clearTimeFlag with only one.
                if (context.Arguments.Count >= 2)
                    LovePlusFriendTimeFlags.Clear(context.GameState, context.RequireLastArgument());
                return ScenarioCommandResult.Completed();
            });
            RegisterPortable(registry, 135, context => ExecuteGenericPortableCommand(context));
            registry.Register(292, context =>
            {
                LovePlusRelationshipParameterCommands.TryGetConfigurationInputs(context.Runtime, out var input);
                return ScenarioCommandResult.Completed(LovePlusOpeningProfileState.SelectOpeningCharacter(context.GameState, input?.Lover));
            });
            RegisterPortable(registry, 569, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 887, context => ExecuteGenericPortableCommand(context));
            //Retail888 only registers its later BookMonth completion check.
            //It neither creates the child nor writes a portable argument tuple.
            RegisterPortable(registry, 888, context => ScenarioCommandResult.Completed((uint)context.Arguments.Count));
            RegisterPortable(registry, 889, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 899, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 922, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 929, context => ExecuteGenericPortableCommand(context));
            registry.Register(931, LovePlusPhotoExhibitionTask.ExecuteStart);
            RegisterPortable(registry, 936, context => ExecuteGenericPortableCommand(context));
            registry.Register(940, LovePlusPhotoExhibitionTask.ExecuteEnd);
            RegisterPortable(registry, 941, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 998, context => ScenarioCommandResult.Completed()); //No Date owner.
            RegisterPortable(registry, 1038, LovePlusProcessRichTextCommands.Execute);
            RegisterPortable(registry, 1054, LovePlusProcessSelectionLogCommands.ExecuteRead);
            RegisterPortable(registry, 1083, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1084, context => ExecuteGenericPortableCommand(context));
            RegisterPortable(registry, 1166, context =>
            {
                return ExecuteRenewalTutorialLifecycle(context, true);
            });
            RegisterPortable(registry, 1167, context =>
            {
                return ExecuteRenewalTutorialLifecycle(context, false);
            });
            RegisterPortable(registry, 1169, context => ReadRenewalTutorialResult(context, kiss: false));
            RegisterPortable(registry, 1172, context =>
            {
                var count = (uint)context.Arguments.Count;
                if (count == 0 || !HasRenewalInteractionManager(context.Runtime))
                    return ScenarioCommandResult.Completed(count);
                var host = context.Runtime.LoverSkinshipHost;
                if (host == null)
                    throw new NotSupportedException("Native1172 needs its actual feedback presentation owner.");
                return ScenarioCommandResult.Completed(host.SetNativeHeartBowlVisibility(
                    context.RequireLastArgument() != 0));
            });
        }

        private static ScenarioCommandResult ExecuteRenewalStageCommand(NativeCommandContext context)
        {
            var host = context.Runtime.LoverSkinshipHost;
            if (host != null && !host.OwnsNativeKissCommands(context.Runtime)) host = null;
            var absent = HasRenewalInteractionManager(context.Runtime) ? 0u : (uint)context.Arguments.Count;
            var command = (uint)context.Operation.function_id;
            var resultLabel = command switch
            {
                1135 => "renewalTouchSkinshipResult",
                1137 => "renewalRomanticTimeResult",
                1139 => "renewalKissResult",
                _ => null
            };
            if (resultLabel != null)
            {
                // opcode87 samples the common byte, then yields to the VM's next slice.
                return ScenarioCommandResult.Suspended(
                    new ScenarioAsyncTicket(ScenarioTicketKind.Timer, label: resultLabel),
                    host?.NativeStageResult ?? absent, preserveNativeReturnValue: true);
            }
            if (host == null) return ScenarioCommandResult.Completed(absent);
            switch (command)
            {
                case 1134: host.RequestNativeStage(LovePlusRenewalSkinshipStage.Touch); break;
                case 1136: host.RequestNativeStage(LovePlusRenewalSkinshipStage.Romantic); break;
                case 1138: host.RequestNativeStage(LovePlusRenewalSkinshipStage.Kiss); break;
                case 1143: host.RequestNativeValueReset(); break;
                case 1159: host.SetTotalWithoutKiss(); break;
                default: host.RequestNativeKissInterlude(command); break;
            }
            return ScenarioCommandResult.Completed(1);
        }

        private static bool HasRenewalInteractionManager(ScenarioRuntime runtime)
        {
            // A bound Renewal host implies its enclosing scene and manager.
            // Otherwise retain the independent legacy manager's presence.
            return runtime.LoverSkinshipHost != null ||
                (runtime.LoverScriptProcess ?? runtime.LoverDateStageContext?.Process)?.HasInteractionOwner == true;
        }

        private static ScenarioCommandResult ExecuteRenewalTutorialLifecycle(NativeCommandContext context, bool enabled)
        {
            // 402d28 -> 57a7e8/57a6e4 preserves argc with no scene/manager,
            // returns zero without Renewal, and one after the lifecycle call.
            if (!HasRenewalInteractionManager(context.Runtime))
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            var host = context.Runtime.LoverSkinshipHost;
            if (host == null) return ScenarioCommandResult.Completed(0);
            host.SetTutorial(enabled);
            return ScenarioCommandResult.Completed(1);
        }

        private static ScenarioCommandResult ReadRenewalTutorialResult(NativeCommandContext context, bool kiss)
        {
            // 57aa7c/57a868 read separate 32-bit results from the live Renewal child.
            var host = context.Runtime.LoverSkinshipHost;
            if (host != null)
            {
                var result = kiss ? host.TutorialKissResult : host.TutorialTouchResult;
                return ScenarioCommandResult.Completed(unchecked((uint)result));
            }

            // The dispatcher preserves argc before reaching the interaction manager.
            return ScenarioCommandResult.Completed(HasRenewalInteractionManager(context.Runtime)
                ? 0u : (uint)context.Arguments.Count);
        }

        private static bool IsFriendFaceEncounter921(ScenarioRuntime runtime)
        {
            var route = runtime?.CurrentScenarioObject?.route?.Key ?? 0ul;
            var bank = route >> 56;
            return (bank == 0x14ul || bank == 0x0bul || bank == 0x01ul) && ((route >> 40) & 0xfffful) == 921ul;
        }

        private static bool IsFriendVoiceEncounter922(ScenarioRuntime runtime)
        {
            var route = runtime?.CurrentScenarioObject?.route?.Key ?? 0ul;
            var bank = route >> 56;
            return (bank == 0x14ul || bank == 0x0bul || bank == 0x01ul) && ((route >> 40) & 0xfffful) == 922ul;
        }

        private static ScenarioCommandResult SkipRecognition(NativeCommandContext context)
        {
            var native = context.Operation.function_id;
            var route = context.Runtime.CurrentScenarioObject?.route?.Key ?? 0ul;
            var arity = (uint)context.Arguments.Count;
            if (native == 632 && IsFriendFaceEncounter921(context.Runtime))
            {
                UnityEngine.Debug.Log($"LOVEPLUS_FRIEND_ENCOUNTER_FACE_RECOGNIZED: id=632 route={route:X16} object={context.Runtime.ObjectIndex}");
                return ScenarioCommandResult.Completed(1u);
            }
            if (IsFriendVoiceEncounter922(context.Runtime))
            {
                if (native == 656)
                {
                    UnityEngine.Debug.Log($"LOVEPLUS_FRIEND_ENCOUNTER_VOICE_RECOGNIZED: id=656 route={route:X16} object={context.Runtime.ObjectIndex}");
                    return ScenarioCommandResult.Completed(1u);
                }
                if (native == 669)
                {
                    if (context.Arguments.Count >= 2 && context.Arguments[1] < 3u)
                    {
                        LovePlusLoverHerNameSession.TryWriteFriendEncounterName(
                            context.GameState, (int)context.Arguments[1], unchecked((byte)(context.Arguments[0] & 0xffu)));
                    }
                    UnityEngine.Debug.Log($"LOVEPLUS_FRIEND_ENCOUNTER_SECOND_NAME: id=669 argc={arity} route={route:X16}");
                    return ScenarioCommandResult.Completed(arity);
                }
            }
            UnityEngine.Debug.Log($"LOVEPLUS_NATIVE_RECOGNITION_SKIPPED: id={native} name={context.Operation.function} " +
                $"argc={arity} route={route:X16} object={context.Runtime.ObjectIndex}");

            // The original absent-owner path preserves arity. Voice result zero
            // is a valid word index, so use the original timeout result instead.
            return ScenarioCommandResult.Completed(native == 656 ? 0xffu : arity);
        }

        private static ScenarioCommandResult ExecuteGenericPortableCommand(
            NativeCommandContext context)
        {
            var functionId = checked((uint)context.Operation.function_id);
            if (context.Runtime != null && context.Runtime.RejectGenericPortableCommands)
                throw new NotSupportedException("Generic portable command is not an original implementation: " + functionId);
            var name = context.Operation.function ?? string.Empty;
            WriteArgumentTuple(context, functionId);

            if (name.StartsWith("add", StringComparison.Ordinal) ||
                name.Contains("Add", StringComparison.Ordinal) ||
                name.Contains("Incriment", StringComparison.Ordinal) ||
                name.Contains("Increment", StringComparison.Ordinal))
            {
                if (context.Arguments.Count >= 2)
                {
                    AddFirstArgumentByLastSelector(context, functionId);
                }
                else
                {
                    context.GameState.AddNativeValue(NativeKey(functionId), LastOrDefault(context, 1u));
                }

                return ScenarioCommandResult.Completed();
            }

            if (name.StartsWith("set", StringComparison.Ordinal) ||
                name.Contains("Set", StringComparison.Ordinal) ||
                name.StartsWith("change", StringComparison.Ordinal) ||
                name.Contains("Change", StringComparison.Ordinal) ||
                name.StartsWith("start", StringComparison.Ordinal) ||
                name.Contains("Start", StringComparison.Ordinal) ||
                name.StartsWith("init", StringComparison.Ordinal) ||
                name.Contains("Init", StringComparison.Ordinal) ||
                name.StartsWith("create", StringComparison.Ordinal) ||
                name.Contains("Create", StringComparison.Ordinal) ||
                name.StartsWith("lock", StringComparison.Ordinal) ||
                name.Contains("Lock", StringComparison.Ordinal) ||
                name.EndsWith("On", StringComparison.Ordinal))
            {
                if (context.Arguments.Count >= 2)
                {
                    SetFirstArgumentByLastSelector(context, functionId);
                }
                else
                {
                    context.GameState.WriteNativeValue(NativeKey(functionId), LastOrDefault(context, 1u));
                }

                return ScenarioCommandResult.Completed();
            }

            if (name.StartsWith("end", StringComparison.Ordinal) ||
                name.Contains("End", StringComparison.Ordinal) ||
                name.StartsWith("term", StringComparison.Ordinal) ||
                name.Contains("Term", StringComparison.Ordinal) ||
                name.StartsWith("stop", StringComparison.Ordinal) ||
                name.Contains("Stop", StringComparison.Ordinal) ||
                name.StartsWith("destroy", StringComparison.Ordinal) ||
                name.Contains("Destroy", StringComparison.Ordinal) ||
                name.EndsWith("Off", StringComparison.Ordinal) ||
                name.Contains("Off", StringComparison.Ordinal) ||
                name.StartsWith("clear", StringComparison.Ordinal) ||
                name.Contains("Clear", StringComparison.Ordinal) ||
                name.StartsWith("unlock", StringComparison.Ordinal) ||
                name.Contains("Unlock", StringComparison.Ordinal))
            {
                context.GameState.WriteNativeValue(NativeKey(functionId), 0);
                return ScenarioCommandResult.Completed();
            }

            if (name.StartsWith("wait", StringComparison.Ordinal) ||
                name.Contains("Wait", StringComparison.Ordinal))
            {
                return ScenarioCommandResult.Completed();
            }

            var selector = LastOrDefault(context);
            return ScenarioCommandResult.Completed(
                context.GameState.ReadNativeValue(
                    NativeKey(functionId, selector),
                    context.GameState.ReadNativeValue(NativeKey(functionId))));
        }


        private static void RegisterPortable(
            NativeCommandRegistry registry,
            uint functionId,
            NativeCommandHandler handler)
        {
            if (!registry.IsRegistered(functionId))
            {
                registry.Register(functionId, handler, NativeCommandImplementationStatus.Portable);
            }
        }

        private static uint LastOrDefault(NativeCommandContext context, uint defaultValue = 0u) =>
            context.Arguments.Count == 0 ? defaultValue : context.RequireLastArgument();

        private static ScenarioCommandResult SetScriptCameraGaze(NativeCommandContext context,
            IScenarioCharacterPresentationSink presentation, bool head)
        {
            var count = context.Arguments.Count;
            if (count != 0 && presentation != null && TryGetObservedScriptProcess(context, out _))
            {
                var enabled = context.RequireLastArgument() == 1;
                var delay = count >= 2 ? (uint)Math.Max(0, unchecked((int)context.Arguments[count - 2])) : 0u;
                if (head) presentation.SetFaceTowardCamera(enabled, delay);
                else presentation.SetEyesTowardCamera(enabled, delay);
            }
            return ScenarioCommandResult.Completed((uint)count);
        }

        private static ScenarioCommandResult DispatchScriptFace(NativeCommandContext context,
            IScenarioPresentationSink presentation, bool queued, bool append = false)
        {
            var count = context.Arguments.Count;
            var result = ScenarioCommandResult.Completed((uint)count);
            if (count == 0 || !TryGetObservedScriptProcess(context, out var process)) return result;
            var selector = context.RequireLastArgument();
            if (selector >= 64) return result;
            if (presentation is IScenarioFacePresentationSink face)
            {
                float? gauge = null;
                if (!queued && process?.HasInteractionOwner == true &&
                    LovePlusCameraPresentationCommands.Read(context.Runtime)?.Studio?.HasBackup == true)
                    gauge = process.InteractionLegacyState?.FaceStrengthGauge ?? 0f;
                face.SetFaceCommand(new LovePlusFaceCommand(selector, queued, context.Arguments, append, gauge));
            }
            else if (!append) presentation?.SetFace(selector, queued);
            else if (presentation != null)
                throw new NotSupportedException("The presentation owner has no original expression queue.");
            return result;
        }

        private static LovePlusSavedAppearance ReadFashionRelationshipAppearance(
            NativeCommandContext context, IScenarioFashionSink fashion, uint girl) =>
            fashion is IScenarioFashionRelationshipSink relationship
                ? relationship.ReadScriptRelationshipAppearance(girl) : context.GameState.ReadSavedAppearance(girl);

        private static bool TryGetObservedScriptProcess(
            NativeCommandContext context, out LovePlusLoverScriptProcessState process)
        {
            var observed = LovePlusReviewedStateQueryCommands.TryGetInputs(context.Runtime, out var inputs);
            process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
            // A standalone presentation adapter has no observed Process slot.
            return process != null || !observed || inputs.ProcessPresent;
        }

        private static IReadOnlyList<uint> LastMotionArguments(IReadOnlyList<uint> arguments, int limit, bool signedSelector)
        {
            var selector = arguments[arguments.Count - 1];
            if (signedSelector) selector = unchecked((uint)(int)(short)selector);
            if (arguments.Count <= limit && arguments[arguments.Count - 1] == selector)
                return arguments;
            var tail = new uint[Math.Min(arguments.Count, limit)];
            var start = arguments.Count - tail.Length;
            for (var i = 0; i < tail.Length - 1; i++) tail[i] = arguments[start + i];
            tail[tail.Length - 1] = selector;
            return tail;
        }

        private static ScenarioCommandResult SetScriptMotionRegion(NativeCommandContext context,
            IScenarioCharacterPresentationSink presentation, ScenarioMotionRegion region)
        {
            if (context.Arguments.Count != 0 && TryGetObservedScriptProcess(context, out _))
                presentation?.SetMotionRegionControl(region, LastMotionArguments(context.Arguments, 3, signedSelector: false));
            return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
        }

        private static ScenarioCommandResult FadeScriptBackground(
            NativeCommandContext context, IScenarioBackgroundSink background, bool fadeOut)
        {
            var result = ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            if (!TryGetObservedScriptProcess(context, out var process)) return result;
            ReadFadeArguments(context, 0u, true, out var mode, out var duration);
            if (fadeOut) process?.SelectBackgroundFadeTarget(mode);
            if (process != null && background is IScenarioProcessBackgroundFadeSink processFade)
                processFade.FadeBackground(fadeOut, mode, duration, process.BackgroundFadeTargetState);
            else (background as IScenarioBackgroundFadeSink)?.FadeBackground(fadeOut, mode, duration);
            return result;
        }

        private static void ReadFadeArguments(
            NativeCommandContext context,
            uint defaultMode,
            bool clampBackgroundMode,
            out uint mode,
            out uint durationMilliseconds)
        {
            mode = context.Arguments.Count >= 2
                ? context.RequireArgument(context.Arguments.Count - 2)
                : defaultMode;
            durationMilliseconds = context.Arguments.Count == 0
                ? 500u
                : context.RequireLastArgument();

            if (unchecked((int)durationMilliseconds) < 0)
            {
                durationMilliseconds = 500u;
            }
            else if (durationMilliseconds == 0)
            {
                durationMilliseconds = 1u;
            }

            // The background fade owners normalize their 13-value mode domain
            // before choosing a transition. The full-screen fade owner instead
            // retains high values for its alternate target profile.
            if (clampBackgroundMode && mode >= 13u)
            {
                mode = 0u;
            }
        }

        private static void WriteLastArgument(NativeCommandContext context, uint functionId)
        {
            context.GameState.WriteNativeValue(
                NativeKey(functionId),
                LastOrDefault(context));
        }

        private static void WriteArgumentTuple(NativeCommandContext context, uint functionId)
        {
            context.GameState.WriteNativeValue(NativeKey(functionId, 0xFFFFu),
                checked((uint)context.Arguments.Count));
            for (var index = 0; index < context.Arguments.Count; index++)
            {
                context.GameState.WriteNativeValue(
                    NativeCompositeKey(functionId, checked((uint)index), 0),
                    context.RequireArgument(index));
            }
        }

        private static void SetFirstArgumentByLastSelector(
            NativeCommandContext context,
            uint functionId)
        {
            RequireArityAtLeast(context, 1, functionId);
            var selector = context.RequireLastArgument();
            var value = context.RequireArgument(0);
            context.GameState.WriteNativeValue(NativeKey(functionId, selector), value);
        }

        private static void AddFirstArgumentByLastSelector(
            NativeCommandContext context,
            uint functionId)
        {
            RequireArityAtLeast(context, 1, functionId);

            var selector = context.RequireLastArgument();
            var delta = context.RequireArgument(0);
            context.GameState.AddNativeValue(NativeKey(functionId, selector), delta);
        }

        private static uint NativeKey(uint functionId, uint selector = 0u) =>
            unchecked(0xA5000000u + functionId * 65537u + selector);

        private static uint NativeCompositeKey(uint functionId, uint selector, uint subselector) =>
            unchecked(NativeKey(functionId, selector) * 16777619u + subselector);

        private static void RequireArityAtLeast(
            NativeCommandContext context,
            int minimum,
            uint functionId)
        {
            if (context.Arguments.Count < minimum)
            {
                throw new FormatException(
                    $"{context.Operation.function ?? functionId.ToString(CultureInfo.InvariantCulture)} requires at least {minimum} argument(s), received {context.Arguments.Count}.");
            }
        }

        private static void RequireFashionArity(
            NativeCommandContext context, int expected, string name)
        {
            if (context.Arguments.Count != expected)
            {
                throw new FormatException(
                    $"{name} requires {expected} arguments, received {context.Arguments.Count}.");
            }
        }

        private static void RequireArity(NativeCommandContext context, int expected, string name)
        {
            if (context.Arguments.Count != expected)
            {
                throw new FormatException(
                    $"{name} requires {expected} arguments, received {context.Arguments.Count}.");
            }
        }
    }
}
