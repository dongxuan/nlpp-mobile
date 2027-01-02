using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace LovePlus.Demo
{
    /// <summary>
    /// Applies recovered script selectors to imported original MOT clips.  It
    /// starts at phase group one, advances through the portable phase sequence,
    /// evaluates suffix-matched skirt tracks in parallel with the body, and
    /// holds the terminal pose until another script motion arrives.
    /// </summary>
    public sealed class LovePlusCharacterPresentationController : MonoBehaviour, IScenarioMotionWaitOwner,
        IScenarioMotionTaskWaitOwner, IScenarioNativeMotionReleaseOwner
    {
        private LovePlus.Models.LovePlusNativeHeadManm embeddedHeadManm;
        internal LovePlus.Models.LovePlusNativeHeadManm HeadMaterialAnimation =>
            embeddedHeadManm != null ? embeddedHeadManm : GetComponent<LovePlus.Models.LovePlusNativeHeadManm>();
        private LovePlus.Models.LovePlusNativeFaceColorController embeddedFaceColor;
        private sealed class ClipLayer
        {
            public AnimationMixerPlayable Mixer;
            public readonly Dictionary<string, int> IndexByName =
                new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly List<AnimationClipPlayable> Playables =
                new List<AnimationClipPlayable>();
            public readonly List<AnimationState> States = new List<AnimationState>();
            public readonly List<AnimationClip> Clips = new List<AnimationClip>();
            public int SelectedIndex = -1;
        }

        private sealed class PendingMotionRequest
        {
            public LovePlusMotionTargetData Target;
            public uint Selector;
            public uint[] Arguments = Array.Empty<uint>();
        }

        private readonly struct LegacyFaceBindPose
        {
            public LegacyFaceBindPose(Transform transform)
            {
                Transform = transform;
                LocalPosition = transform.localPosition;
                LocalRotation = transform.localRotation;
                LocalScale = transform.localScale;
            }

            public Transform Transform { get; }
            public Vector3 LocalPosition { get; }
            public Quaternion LocalRotation { get; }
            public Vector3 LocalScale { get; }
        }

        [SerializeField, Range(0, 2)] private int motionCharacterAxis;
        [SerializeField, Range(0, 2)] private int motionModelVariantAxis;
        [SerializeField, Range(0, 5)] private int mouthOpenType;

        private readonly ClipLayer body = new ClipLayer();
        private readonly ClipLayer skirt = new ClipLayer();
        private readonly ClipLayer brow = new ClipLayer();
        private readonly ClipLayer eye = new ClipLayer();
        private readonly ClipLayer mouth = new ClipLayer();
        private readonly List<LegacyFaceBindPose> legacyFaceBindPoses =
            new List<LegacyFaceBindPose>();
        private LegacyFaceBindPose[] faceBlendBase = Array.Empty<LegacyFaceBindPose>();
        private LovePlus.Models.LovePlusNativePoseBlend facePoseBlend;
        private PlayableGraph graph;
        private AnimationLayerMixerPlayable layers;
        private Animation legacyAnimation;
        private LovePlusPresentationDocument database;
        private Vector3 basePosition;
        private Quaternion baseRotation;
        private LovePlusMotionTargetData currentMotionTarget;
        private int currentMotionSequenceIndex = -1;
        private readonly Queue<PendingMotionRequest> pendingMotions =
            new Queue<PendingMotionRequest>();
        private LovePlusNativeFaceCommandState faceCommands = new LovePlusNativeFaceCommandState();
        public LovePlusNativeFaceCommandState FaceCommands => faceCommands;
        private uint currentMotionSelector;
        private uint[] currentMotionArguments = Array.Empty<uint>();
        private uint currentFaceSelector;
        private readonly SortedSet<uint> requestedMotionSelectors = new SortedSet<uint>();
        private int motionRequestCount;
        private int missingMotionClipCount;
        private int faceRequestCount;
        private int missingFaceClipCount;
        private bool bodyMotionHeldAtEnd;
        private double heldBodyPlaybackTime;
        private LovePlusCharacterFaceAssetsData currentFaceAssets;
        private string currentBrowClip;
        private string currentEyePrimaryClip;
        private string currentEyeSecondaryClip;
        private int currentEyePrimaryIndex = -1;
        private int currentEyeSecondaryIndex = -1;
        private float currentEyeClosedWeight;
        private int blinkCount;
        private float playbackSpeed = 1f;
        private bool playbackPaused;
        private bool debugLoopMotion;
        private bool importedBodyLooping;
        private bool externalBodyDriven;
        private LovePlusEmbeddedMotionRuntime embeddedMotion;
        private Func<string, bool> externalFacialPoseSampler;
        internal void SetExternalFacialPoseSampler(Func<string, bool> sampler) =>
            externalFacialPoseSampler = sampler;
        private readonly Dictionary<int, (uint StoryGirl, uint[] Items)> automaticFashionItems =
            new Dictionary<int, (uint StoryGirl, uint[] Items)>();
        private LovePlusEmbeddedMotionRuntime automaticFashionOwner;
        private uint[] appliedAutomaticItems;
        private readonly List<AnimationClip> embeddedLegacyClips = new List<AnimationClip>();
        public LovePlusEmbeddedMotionRuntime EmbeddedMotion => embeddedMotion;
        internal void RetireItemPoses()
        {
            automaticFashionItems.Remove(motionCharacterAxis);
            appliedAutomaticItems = null;
            embeddedMotion?.Regions.RetireItemPoses();
        }

        public void SetAutomaticFashionItems(uint storyGirl, IEnumerable<uint> orderedItems)
        {
            automaticFashionItems[LovePlusCharacterAxes.PresentationAxisFromStoryGirl(storyGirl)] =
                (storyGirl, orderedItems.ToArray());
            ApplyAutomaticFashionItems();
        }

        private void ApplyAutomaticFashionItems()
        {
            if (embeddedMotion == null || embeddedMotion.CharacterAxis != motionCharacterAxis ||
                !automaticFashionItems.TryGetValue(motionCharacterAxis, out var selected)) return;
            if (ReferenceEquals(automaticFashionOwner, embeddedMotion) &&
                ReferenceEquals(appliedAutomaticItems, selected.Items)) return;
            embeddedMotion.Regions.RetireItemPoses();
            embeddedMotion.Regions.ApplyFashionItems((int)selected.StoryGirl,
                LovePlus.Models.LovePlusNativeAssemblyPolicy.FilterItems(selected.Items));
            automaticFashionOwner = embeddedMotion;
            appliedAutomaticItems = selected.Items;
        }
        private uint[] upperMotionControl = Array.Empty<uint>();
        private uint[] lowerMotionControl = Array.Empty<uint>();
        private bool faceTowardCamera;
        private bool eyesTowardCamera;
        private int eyeDirection = -1;
        public LovePlus.Models.LovePlusNativeGazeState GazeState { get; private set; } = new LovePlus.Models.LovePlusNativeGazeState();
        private LovePlus.Models.LovePlusNativeGazeState subscribedGazeState;
        private int lastLegacyAnimationSampledFrame = -1;
        public void UseGazeState(LovePlus.Models.LovePlusNativeGazeState state)
        {
            if (subscribedGazeState != null) subscribedGazeState.BlinkSampled -= ApplyNativeBlinkPose;
            // 0x5b8c10 applies facial MOT, blink profile and eye-direction pair
            // as one face request. A newly supplied owner must receive the face
            // already applied by SetDatabase; a retained owner keeps its clocks.
            if (state != null && !state.HasFace && database != null)
                state.SetFace(currentFaceSelector);
            GazeState = state;
            if (state != null && currentFaceAssets != null)
            {
                if (state.Brow.Selected == null) state.Brow.Request(currentFaceAssets.brow, 0);
                if (state.Mouth.Selected == null)
                {
                    state.Mouth.ReturnResource = currentFaceAssets.mouth_open_type_0_to_5[0];
                    state.Mouth.Request(state.Mouth.ReturnResource, 0, 10000);
                }
            }
            subscribedGazeState = state;
            if (state != null) state.BlinkSampled += ApplyNativeBlinkPose;
            GetComponent<LovePlus.Models.LovePlusNativeGazeController>()?.UseState(state);
            GetComponent<LovePlus.Models.LovePlusNativeFaceColorController>()?.UseState(state);
            embeddedFaceColor?.UseState(state);
            if (state != null) ApplyNativeBlinkPose();
        }

        public int MotionCharacterAxis
        {
            get => motionCharacterAxis;
            set
            {
                if (value < 0 || value > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                motionCharacterAxis = value;
            }
        }

        public int MotionModelVariantAxis
        {
            get => motionModelVariantAxis;
            set
            {
                if (value < 0 || value > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                motionModelVariantAxis = value;
                if (embeddedMotion != null) embeddedMotion.ModelVariantAxis = value;
            }
        }

        public int MouthOpenType => mouthOpenType;
        public uint CurrentMotionSelector => embeddedMotion?.Selector ?? currentMotionSelector;
        public IReadOnlyList<uint> CurrentMotionArguments => currentMotionArguments;
        public int CurrentMotionPhaseGroup => embeddedMotion?.Owner?.Phase ?? (currentMotionTarget == null ||
            currentMotionSequenceIndex < 0
                ? 0
                : currentMotionTarget.portable_distinct_phase_sequence[
                    currentMotionSequenceIndex]);
        public uint CurrentFaceSelector => currentFaceSelector;
        public int MotionRequestCount => motionRequestCount;
        public int MissingMotionClipCount => missingMotionClipCount;
        public int FaceRequestCount => faceRequestCount;
        public int MissingFaceClipCount => missingFaceClipCount;
        public bool IsBodyMotionHeldAtEnd => embeddedMotion?.Owner != null ?
            embeddedMotion.Owner.Ended && embeddedMotion.Owner.Release : bodyMotionHeldAtEnd;
        public double CurrentBodyPlaybackTime
        {
            get
            {
                if (embeddedMotion?.Owner != null) return embeddedMotion.Owner.Frame / 30d;
                if (body.SelectedIndex < 0)
                {
                    return 0d;
                }
                return legacyAnimation != null
                    ? body.States[body.SelectedIndex].time
                    : body.Playables[body.SelectedIndex].GetTime();
            }
        }
        public string CurrentBrowClip => currentBrowClip;
        public string CurrentEyePrimaryClip => currentEyePrimaryClip;
        public string CurrentEyeSecondaryClip => currentEyeSecondaryClip;
        public int BlinkCount => blinkCount;
        public float PlaybackSpeed => playbackSpeed;
        public bool PlaybackPaused => playbackPaused;
        public bool DebugLoopMotion => debugLoopMotion;
        public bool ExternalBodyDriven
        {
            get => externalBodyDriven;
            set => externalBodyDriven = value;
        }
        public bool HasQueuedMotion => embeddedMotion?.HasQueued ?? (pendingMotions.Count > 0);
        public uint QueuedMotionSelector => embeddedMotion?.QueuedSelector ?? (pendingMotions.Count == 0
            ? 0u
            : pendingMotions.Peek().Selector);
        public bool IsMotionComplete => embeddedMotion?.Complete ??
            (pendingMotions.Count == 0 && (currentMotionTarget == null || bodyMotionHeldAtEnd));
        public bool IsMotionNaturallyComplete => embeddedMotion?.NaturallyComplete ?? IsMotionComplete;
        public bool IsMotionStartPending => embeddedMotion?.HasDelayedStart == true;
        public event Action<int> NativeBodyMotionStarted;
        public bool IsModelTaskReady => embeddedMotion?.IsModelTaskReady ?? true;
        public bool HasBoundPresentationModel => embeddedMotion != null || legacyAnimation != null || graph.IsValid();
        public bool IsCurrentMotionResource(short selector) => embeddedMotion?.IsCurrentMotionResource(selector) ??
            LovePlusNativeMotionCatalog.IsCurrentResource(currentMotionTarget, selector);
        public bool IsMotionResourceReady(short selector) => embeddedMotion?.IsMotionResourceReady(selector) ??
            (IsCurrentMotionResource(selector) && body.SelectedIndex >= 0);
        float IScenarioMotionWaitOwner.MotionFrame => embeddedMotion?.Owner?.Frame ?? (float)(CurrentBodyPlaybackTime * 30d);
        public bool PollMotionCompletion(bool requestRelease) => !playbackPaused &&
            (embeddedMotion?.PollMotionCompletion(requestRelease) ?? IsMotionComplete);
        public bool PollNativeMotionRelease() => embeddedMotion?.PollNativeMotionRelease() ??
            (!HasBoundPresentationModel || IsMotionComplete);
        public IReadOnlyList<uint> UpperMotionControl => upperMotionControl;
        public IReadOnlyList<uint> LowerMotionControl => lowerMotionControl;
        public bool FaceTowardCamera => faceTowardCamera;
        public bool EyesTowardCamera => eyesTowardCamera;
        public uint FaceTowardCameraDelayMilliseconds { get; private set; }
        public uint EyesTowardCameraDelayMilliseconds { get; private set; }
        public int EyeDirection => eyeDirection;
        public string CurrentBodyClipName => embeddedMotion?.ClipName ?? (body.SelectedIndex < 0
            ? string.Empty
            : body.Clips[body.SelectedIndex].name);
        public float CurrentBodyDuration => embeddedMotion?.DurationSeconds ?? (body.SelectedIndex < 0
            ? 0f
            : body.Clips[body.SelectedIndex].length);
        public string CurrentSkirtClip => embeddedMotion != null ?
            System.IO.Path.GetFileNameWithoutExtension(embeddedMotion.Regions.SkirtDescriptor?.First.Resource) :
            skirt.SelectedIndex < 0 ? null : skirt.Clips[skirt.SelectedIndex].name;
        public float CurrentBodyNormalizedTime => CurrentBodyDuration <= 0f
            ? 0f
            : Mathf.Clamp01((float)(CurrentBodyPlaybackTime / CurrentBodyDuration));
        public IReadOnlyList<string> ImportedBodyClipNames =>
            body.Clips.Select(value => value.name).ToArray();
        public IReadOnlyCollection<uint> RequestedMotionSelectors => requestedMotionSelectors;

        public void Initialize(Animator animator, IEnumerable<AnimationClip> animationClips)
        {
            if (animator == null)
            {
                throw new ArgumentNullException(nameof(animator));
            }
            if (animationClips == null)
            {
                throw new ArgumentNullException(nameof(animationClips));
            }
            if (graph.IsValid())
            {
                graph.Destroy();
            }
            legacyAnimation = null;
            ResetPresentationState();
            var clips = animationClips.Where(value => value != null).ToArray();
            graph = PlayableGraph.Create("LovePlus recovered character presentation");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            layers = AnimationLayerMixerPlayable.Create(graph, 5);
            BuildLayer(body, clips.Where(value =>
                !IsFacialClip(value.name) && !IsSkirtClip(value.name)));
            BuildLayer(skirt, clips.Where(value => IsSkirtClip(value.name)));
            BuildLayer(brow, clips.Where(value => value.name.Contains("__brow__")));
            BuildLayer(eye, clips.Where(value => value.name.Contains("__eye__")));
            BuildLayer(mouth, clips.Where(value => value.name.Contains("__mouth__")));

            ConnectLayer(body, 0);
            ConnectLayer(skirt, 1);
            ConnectLayer(brow, 2);
            ConnectLayer(eye, 3);
            ConnectLayer(mouth, 4);
            layers.SetInputWeight(0, 1f);
            layers.SetInputWeight(1, 0f);
            layers.SetInputWeight(2, 0f);
            layers.SetInputWeight(3, 0f);
            layers.SetInputWeight(4, 0f);

            var output = AnimationPlayableOutput.Create(graph, "LovePlus character", animator);
            output.SetSourcePlayable(layers);
            // Importing/changing clothes is not a motion command. Keep the
            // authored pose until a script or an explicit preview selects a clip.
            graph.Play();
        }

        public void InitializeEmbedded(GameObject visual, Animator animator, IEnumerable<AnimationClip> animationClips,
            IReadOnlyDictionary<string, int> identities)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.InitializeEmbedded").Auto();
            var retained = embeddedMotion != null && embeddedMotion.CharacterAxis == motionCharacterAxis ? embeddedMotion : null;
            var gaze = retained != null ? GazeState : null;
            var retainedFaceCommands = faceCommands;
            if (retained == null) embeddedMotion?.Dispose();
            var face = currentFaceSelector;
            foreach (var clip in embeddedLegacyClips) DestroyEmbeddedClip(clip);
            embeddedLegacyClips.Clear();
            foreach (var clip in animationClips)
            {
                var clone = Instantiate(clip);
                clone.name = clip.name;
                clone.legacy = true;
                embeddedLegacyClips.Add(clone);
            }
            animator.enabled = false;
            var animation = animator.GetComponent<Animation>();
            if (animation == null) animation = animator.gameObject.AddComponent<Animation>();
            Initialize(animation, embeddedLegacyClips);
            embeddedFaceColor?.Release();
            embeddedFaceColor = visual.GetComponent<LovePlus.Models.LovePlusNativeFaceColorController>();
            embeddedHeadManm = visual.GetComponent<LovePlus.Models.LovePlusNativeHeadManm>();
            embeddedMotion = retained ?? new LovePlusEmbeddedMotionRuntime(visual, identities);
            if (retained != null) retained.Rebind(visual, identities);
            embeddedMotion.CharacterAxis = motionCharacterAxis;
            embeddedMotion.ModelVariantAxis = motionModelVariantAxis;
            ApplyAutomaticFashionItems();
            embeddedMotion.MotionStarted -= ApplyQueuedFaceAtMotionStart;
            embeddedMotion.MotionStarted += ApplyQueuedFaceAtMotionStart;
            embeddedMotion.MotionStarted -= PublishEmbeddedMotionStart;
            embeddedMotion.MotionStarted += PublishEmbeddedMotionStart;
            embeddedMotion.QueuedFacePrepared -= PrepareQueuedFace;
            embeddedMotion.QueuedFacePrepared += PrepareQueuedFace;
            embeddedMotion.IdleChanged -= ConfigureIdleGaze;
            embeddedMotion.IdleChanged += ConfigureIdleGaze;
            embeddedMotion.ConfigureScriptIdle = (enabled, random, initializeInactive) =>
                GazeState.ConfigureIdle(enabled, random, initializeInactive);
            embeddedMotion.BindScriptProcessRandom = gameState =>
                GazeState?.BindProcessRandom(gameState.NextRandomUnitFloat, bound => (int)gameState.NextRandom((uint)bound));
            if (gaze != null) GazeState = gaze;
            UseGazeState(GazeState);
            if (retained != null)
            {
                faceCommands = retainedFaceCommands;
            }
            if (database != null) ApplyFace(retained != null ? face : 0, false, false,
                retained != null ? faceCommands.Current?.Strength : null,
                retained != null ? faceCommands.Current?.BlendMilliseconds : null,
                preserveFaceState: retained != null);
        }

        public void Initialize(Animation animation, IEnumerable<AnimationClip> animationClips)
        {
            if (animation == null)
            {
                throw new ArgumentNullException(nameof(animation));
            }
            if (animationClips == null)
            {
                throw new ArgumentNullException(nameof(animationClips));
            }
            if (graph.IsValid())
            {
                graph.Destroy();
            }
            legacyAnimation = animation;
            legacyAnimation.playAutomatically = false;
            legacyAnimation.Stop();
            foreach (AnimationState state in legacyAnimation)
            {
                state.enabled = false;
                state.weight = 0f;
            }
            ResetPresentationState();
            CaptureLegacyFaceBindPoses();
            var clips = animationClips.Where(value => value != null).ToArray();
            BuildLegacyLayer(body, clips.Where(value =>
                !IsFacialClip(value.name) && !IsSkirtClip(value.name)));
            BuildLegacyLayer(skirt, clips.Where(value => IsSkirtClip(value.name)));
            BuildLegacyLayer(brow, clips.Where(value => value.name.Contains("__brow__")));
            BuildLegacyLayer(eye, clips.Where(value => value.name.Contains("__eye__")));
            BuildLegacyLayer(mouth, clips.Where(value => value.name.Contains("__mouth__")));
            SampleLegacyAnimation();
        }

        private void ResetPresentationState()
        {
            basePosition = transform.localPosition;
            baseRotation = transform.localRotation;
            requestedMotionSelectors.Clear();
            motionRequestCount = 0;
            missingMotionClipCount = 0;
            faceRequestCount = 0;
            missingFaceClipCount = 0;
            bodyMotionHeldAtEnd = false;
            heldBodyPlaybackTime = 0d;
            currentFaceAssets = null;
            currentBrowClip = null;
            currentEyePrimaryClip = null;
            currentEyeSecondaryClip = null;
            currentEyePrimaryIndex = -1;
            currentEyeSecondaryIndex = -1;
            currentEyeClosedWeight = 0f;
            blinkCount = 0;
            playbackSpeed = 1f;
            playbackPaused = false;
            debugLoopMotion = false;
            importedBodyLooping = false;
            externalBodyDriven = false;
            pendingMotions.Clear();
            faceCommands = new LovePlusNativeFaceCommandState();
            currentMotionArguments = Array.Empty<uint>();
            upperMotionControl = Array.Empty<uint>();
            lowerMotionControl = Array.Empty<uint>();
            faceTowardCamera = false;
            eyesTowardCamera = false;
            eyeDirection = -1;
            GazeState = new LovePlus.Models.LovePlusNativeGazeState();
            legacyFaceBindPoses.Clear();
        }

        public void SetDatabase(LovePlusPresentationDocument presentationDatabase)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.SetDatabase").Auto();
            database = presentationDatabase ?? throw new ArgumentNullException(nameof(presentationDatabase));
            UseGazeState(GazeState);
            ApplyFace(0, false, true);
        }

        public void CancelNativePlayback()
        {
            SetPlaybackPaused(true);
            embeddedMotion?.ResetPlayback();
            pendingMotions.Clear();
            faceCommands = new LovePlusNativeFaceCommandState();
        }

        public void ClearBodyMotion()
        {
            embeddedMotion?.ResetPlayback();
            currentMotionTarget = null;
            currentMotionSequenceIndex = -1;
            pendingMotions.Clear();
            bodyMotionHeldAtEnd = false;
            importedBodyLooping = false;
            if (legacyAnimation != null)
            {
                for (var index = 0; index < body.States.Count; index++)
                {
                    var state = body.States[index];
                    state.enabled = false;
                    state.weight = 0f;
                }
            }
            else if (graph.IsValid())
            {
                for (var index = 0; index < body.Playables.Count; index++)
                {
                    body.Mixer.SetInputWeight(index, 0f);
                }
                layers.SetInputWeight(0, 0f);
            }
            body.SelectedIndex = -1;
        }

        public void RequestMotion(uint selector, bool queued)
        {
            RequestMotion(selector, queued, new[] { selector });
        }

        public void RequestMotion(uint selector, bool queued, IReadOnlyList<uint> arguments) =>
            RequestMotionCore(selector, queued, arguments, false);

        public void EnqueueMotion(uint selector, IReadOnlyList<uint> arguments) =>
            RequestMotionCore(selector, true, arguments, true);

        public void RequestScriptMotion(ScenarioRuntime process, uint selector, IReadOnlyList<uint> arguments, bool force) =>
            RequestMotionCore(selector, false, arguments, false, process, force);

        private void RequestMotionCore(uint selector, bool queued, IReadOnlyList<uint> arguments, bool appendToQueue,
            ScenarioRuntime scriptProcess = null, bool force = false)
        {
            var rawArguments = arguments == null
                ? new[] { selector }
                : arguments.ToArray();
            if (rawArguments.Length == 0 || rawArguments[rawArguments.Length - 1] != selector)
            {
                throw new ArgumentException(
                    "Motion ABI arguments must end with the motion selector.",
                    nameof(arguments));
            }
            if (embeddedMotion != null)
            {
                embeddedMotion.CharacterAxis = motionCharacterAxis;
                embeddedMotion.ModelVariantAxis = motionModelVariantAxis;
                embeddedMotion.Request(selector, queued, rawArguments, appendToQueue, scriptProcess, force);
                currentMotionArguments = rawArguments;
                motionRequestCount++;
                requestedMotionSelectors.Add(selector);
                return;
            }
            if (appendToQueue)
                throw new InvalidOperationException("The legacy animator has no original five-slot motion queue.");
            if (database == null)
            {
                Debug.LogWarning($"LOVEPLUS_MOTION_NOT_READY: selector={selector}", this);
                return;
            }
            if (!database.TryGetMotionTarget(
                    selector,
                    motionCharacterAxis,
                    motionModelVariantAxis,
                    out var target))
            {
                Debug.LogWarning(
                    $"LOVEPLUS_MOTION_OUT_OF_RANGE: selector={selector}, " +
                    $"characterAxis={motionCharacterAxis}, modelVariantAxis={motionModelVariantAxis}",
                    this);
                return;
            }

            if (target.phase_groups.Length == 0 ||
                target.portable_distinct_phase_sequence.Length == 0)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_MOTION_SPECIAL_TABLE_UNSUPPORTED: selector={selector}, " +
                    $"characterAxis={motionCharacterAxis}, modelVariantAxis={motionModelVariantAxis}, " +
                    $"package={target.package_id:D5}, status={target.grouping_status}", this);
                return;
            }
            var firstPhase = target.phase_groups[
                target.portable_distinct_phase_sequence[0] - 1];
            motionRequestCount++;
            requestedMotionSelectors.Add(selector);
            if (!body.IndexByName.ContainsKey(firstPhase.primary))
            {
                missingMotionClipCount++;
                Debug.Log(
                    $"LOVEPLUS_MOTION_RESOLVED_NOT_IMPORTED: selector={selector}, " +
                    $"characterAxis={motionCharacterAxis}, modelVariantAxis={motionModelVariantAxis}, " +
                    $"package={target.package_id:D5}, clip={firstPhase.primary}", this);
                return;
            }
            if (queued)
            {
                // Original nextMotion overwrites the single script-owned slot.
                pendingMotions.Clear();
                pendingMotions.Enqueue(new PendingMotionRequest
                {
                    Target = target,
                    Selector = selector,
                    Arguments = rawArguments
                });
                Debug.Log(
                    $"LOVEPLUS_MOTION_QUEUED: selector={selector}, characterAxis={motionCharacterAxis}, " +
                    $"modelVariantAxis={motionModelVariantAxis}, package={target.package_id:D5}, " +
                    $"firstClip={firstPhase.primary}, queueDepth={pendingMotions.Count}", this);
                return;
            }
            pendingMotions.Clear();
            StartMotion(target, selector, rawArguments, "LOVEPLUS_MOTION_APPLIED");
        }

        public void RequestFace(uint selector, bool queued) => RequestFace(new LovePlusFaceCommand(selector, queued));

        public void RequestFace(LovePlusFaceCommand command)
        {
            var application = faceCommands.Request(command, database != null, embeddedMotion?.HasDelayedStart == true);
            if (application.HasValue) ApplyNativeFace(application.Value);
            else if (command.Queued && command.Selector < 64)
            { faceRequestCount++; Debug.Log($"LOVEPLUS_FACE_QUEUED: selector={command.Selector}", this); }
        }

        public void ApplyNativeFace(LovePlusFaceApplication application) =>
            ApplyFace(application.Selector, false, true, application.Strength, application.BlendMilliseconds);

        public void RestoreNativeFace(LovePlusFaceApplication application) =>
            ApplyFace(application.Selector, false, false, application.Strength, application.BlendMilliseconds,
                preserveFaceState: true);

        public void ApplyQueuedFaceAtMotionStart(uint motionSelector)
        {
            // Embedded owners copy the queued face at schedule time, not when
            // resources become ready. Legacy preview has no separate scheduler.
            var consumeQueued = embeddedMotion == null;
            uint? face = null;
            if (embeddedMotion?.Target != null && embeddedMotion.Target.native_motion_list_index >= 0)
                face = LovePlusNativeMotionCatalog.StartFace(embeddedMotion.Target, face);
            var application = faceCommands.StartMotion(face, consumeQueued, embeddedMotion?.ReturningToStandbyOnStart == true);
            if (!application.HasValue) return;
            ApplyNativeFace(application.Value);
            Debug.Log($"LOVEPLUS_FACE_QUEUE_APPLIED: selector={application.Value.Selector}, motionSelector={motionSelector}", this);
        }

        private void PrepareQueuedFace(bool returningToStandby) => faceCommands.PrepareMotion(returningToStandby);

        private void PublishEmbeddedMotionStart(uint _) => PublishMotionStart(embeddedMotion?.Target);

        private void PublishMotionStart(LovePlusMotionTargetData target)
        {
            if (target != null && target.native_motion_list_index >= 0)
                NativeBodyMotionStarted?.Invoke(target.native_motion_list_index);
        }

        public int AddAnimationClips(IEnumerable<AnimationClip> animationClips)
        {
            if (animationClips == null)
            {
                throw new ArgumentNullException(nameof(animationClips));
            }
            var added = 0;
            foreach (var clip in animationClips.Where(value => value != null)
                         .OrderBy(value => value.name, StringComparer.Ordinal))
            {
                var layer = IsSkirtClip(clip.name)
                    ? skirt
                    : clip.name.Contains("__brow__")
                        ? brow
                        : clip.name.Contains("__eye__")
                            ? eye
                            : clip.name.Contains("__mouth__")
                                ? mouth
                                : body;
                if (layer.IndexByName.ContainsKey(clip.name))
                {
                    continue;
                }
                AddClip(layer, clip);
                added++;
            }
            if (added > 0)
            {
                Debug.Log($"LOVEPLUS_CHARACTER_CLIPS_ADDED: count={added}", this);
            }
            return added;
        }

        public bool HasMotionReached(uint elapsedMilliseconds)
        {
            if (embeddedMotion != null)
                return embeddedMotion.Complete || embeddedMotion.ElapsedSeconds * 1000f >= elapsedMilliseconds;
            if (currentMotionTarget == null)
            {
                return true;
            }
            return IsMotionComplete ||
                CurrentBodyPlaybackTime * 1000d >= elapsedMilliseconds;
        }

        public void SetMotionRegionControl(
            ScenarioMotionRegion region,
            IReadOnlyList<uint> arguments)
        {
            var values = arguments == null ? Array.Empty<uint>() : arguments.ToArray();
            if (values.Length < 1 || values.Length > 3)
            {
                throw new ArgumentException(
                    "Original motion region control accepts one to three arguments.",
                    nameof(arguments));
            }
            if (region == ScenarioMotionRegion.Upper)
            {
                upperMotionControl = values;
            }
            else
            {
                lowerMotionControl = values;
            }
            MotionRegionControlRequested?.Invoke(region, values);
            embeddedMotion?.RequestRegion(region, values);
            Debug.Log(
                $"LOVEPLUS_MOTION_REGION_CONTROL: region={region}, " +
                $"arguments=[{string.Join(",", values)}]",
                this);
        }

        public event Action<ScenarioMotionRegion, IReadOnlyList<uint>> MotionRegionControlRequested;

        public void SetFaceTowardCamera(bool enabled, uint transitionMilliseconds)
        {
            faceTowardCamera = enabled;
            FaceTowardCameraDelayMilliseconds = transitionMilliseconds;
            GazeState.SetHead(enabled, transitionMilliseconds);
            Debug.Log(
                $"LOVEPLUS_FACE_TOWARD_CAMERA: enabled={enabled}, " +
                $"transitionMs={transitionMilliseconds}",
                this);
        }

        public void SetEyesTowardCamera(bool enabled, uint delayMilliseconds = 0)
        {
            eyesTowardCamera = enabled;
            EyesTowardCameraDelayMilliseconds = delayMilliseconds;
            GazeState.SetEyes(enabled, delayMilliseconds);
            Debug.Log($"LOVEPLUS_EYES_TOWARD_CAMERA: enabled={enabled}", this);
        }

        public void SetEyeDirection(int direction)
        {
            eyeDirection = direction;
            GazeState.SetDirection(direction);
            Debug.Log($"LOVEPLUS_EYE_DIRECTION: selector={direction}", this);
        }

        public void SetMouthOpenType(int openType)
        {
            if (openType < 0 || openType > 5)
            {
                throw new ArgumentOutOfRangeException(nameof(openType));
            }
            mouthOpenType = openType;
            if (database != null)
            {
                var faceAssets = currentFaceAssets;
                if (faceAssets == null && database.TryGetFace(0, out var defaultFace))
                {
                    // 0x2200d4..0x2200f8: when FaceOwner+0x18 is -1 (before any
                    // setFace, e.g. L+ entry greeting voice), fall back to face 0.
                    var girl = LovePlusCharacterAxes.CharacterNameFromPresentationAxis(motionCharacterAxis);
                    defaultFace.assets_by_character.TryGetValue(girl, out faceAssets);
                }
                if (faceAssets != null)
                {
                    var mouthClip = faceAssets.mouth_open_type_0_to_5[mouthOpenType];
                    // 0x1fe740 loads the voice mouth duration/hold from
                    // 0x8915d8 + 0x20; repeated resource requests do not restart.
                    RequestMouthResource(mouthClip, 100, 30000);
                }
            }
        }

        public void SetScriptMouthOpenType(int openType, int transitionMilliseconds, int holdMilliseconds)
        {
            if (database == null || currentFaceAssets == null) return;
            var mouths = currentFaceAssets.mouth_open_type_0_to_5;
            string resource;
            if ((uint)openType < (uint)mouths.Length)
                resource = mouths[openType];
            else
            {
                // 251ef4 returns raw resource index 0 for an invalid type,
                // independent of this face's own closed-mouth group.
                if (!database.TryGetFace(0, out var defaultFace)) return;
                var girl = LovePlusCharacterAxes.CharacterNameFromPresentationAxis(motionCharacterAxis);
                resource = defaultFace.assets_by_character[girl].mouth_open_type_0_to_5[0];
            }
            RequestMouthResource(resource, transitionMilliseconds, holdMilliseconds);
        }

        public void SetScriptEyeDirection(int direction)
        {
            if (currentFaceAssets != null) SetEyeDirection(direction);
        }

        private void RequestMouthResource(string resource, float transitionMilliseconds, float holdMilliseconds)
        {
            if (!GazeState.Mouth.Request(resource, transitionMilliseconds, holdMilliseconds)) return;
            if (!SelectClip(mouth, resource, 4, false))
            {
                Debug.LogWarning(
                    $"LOVEPLUS_MOUTH_CLIP_NOT_IMPORTED: selector={currentFaceSelector}, clip={resource}", this);
                return;
            }
            ApplyFaceBlendWeights(mouth, GazeState.Mouth);
            SampleLegacyAnimation();
        }

        public bool HasImportedBodyClip(string clipName) =>
            !string.IsNullOrEmpty(clipName) && body.IndexByName.ContainsKey(clipName);

        public bool PlayImportedBodyClip(string clipName, bool loop)
        {
            if (embeddedMotion != null) return embeddedMotion.PlayClip(clipName, loop);
            if (!SelectClip(body, clipName, 0, true))
            {
                return false;
            }
            currentMotionTarget = null;
            currentMotionSequenceIndex = -1;
            pendingMotions.Clear();
            bodyMotionHeldAtEnd = false;
            importedBodyLooping = loop;
            ApplyPlaybackSpeeds();
            SampleLegacyAnimation();
            return true;
        }

        public bool HasImportedFacePreset(uint selector)
        {
            if (database == null || !database.TryGetFace(selector, out var preset))
            {
                return false;
            }
            var character = LovePlusCharacterAxes.CharacterNameFromPresentationAxis(
                motionCharacterAxis);
            return preset.assets_by_character.TryGetValue(character, out var assets) &&
                assets != null &&
                brow.IndexByName.ContainsKey(assets.brow) &&
                assets.eye_pose_pair != null &&
                assets.eye_pose_pair.All(value => eye.IndexByName.ContainsKey(value)) &&
                assets.mouth_open_type_0_to_5 != null &&
                assets.mouth_open_type_0_to_5.All(
                    value => mouth.IndexByName.ContainsKey(value));
        }

        public void SetPlaybackSpeed(float value)
        {
            playbackSpeed = Mathf.Clamp(value, 0.1f, 4f);
            ApplyPlaybackSpeeds();
        }

        public void SetPlaybackPaused(bool paused)
        {
            playbackPaused = paused;
            ApplyPlaybackSpeeds();
        }

        public void SetDebugLoopMotion(bool enabled)
        {
            debugLoopMotion = enabled;
            if (enabled && bodyMotionHeldAtEnd && currentMotionTarget != null)
            {
                StartMotion(
                    currentMotionTarget,
                    currentMotionSelector,
                    currentMotionArguments,
                    "LOVEPLUS_MOTION_DEBUG_LOOP_RESTARTED");
            }
        }

        public void SeekBodyNormalized(float normalizedTime)
        {
            if (embeddedMotion != null) { embeddedMotion.SeekNormalized(normalizedTime); return; }
            if (body.SelectedIndex < 0)
            {
                return;
            }
            var normalized = Mathf.Clamp01(normalizedTime);
            var bodyClip = body.Clips[body.SelectedIndex];
            SetLayerTime(body, bodyClip.length * normalized);
            if (skirt.SelectedIndex >= 0)
            {
                var skirtClip = skirt.Clips[skirt.SelectedIndex];
                SetLayerTime(skirt, skirtClip.length * normalized);
            }
            bodyMotionHeldAtEnd = normalized >= 1f;
            heldBodyPlaybackTime = bodyClip.length * normalized;
            ApplyPlaybackSpeeds();
            SampleLegacyAnimation();
        }

        private void ConfigureIdleGaze(bool enabled) => GazeState.ConfigureIdle(enabled);
        private void ApplyFace(uint selector, bool queued, bool writeLog,
            float? strength = null, float? blendMilliseconds = null, bool preserveFaceState = false)
        {
            if (database == null)
            {
                Debug.LogWarning($"LOVEPLUS_FACE_NOT_READY: selector={selector}", this);
                return;
            }
            if (!database.TryGetFace(selector, out var preset))
            {
                // This matches the recovered original controller's >=64 guard.
                Debug.Log($"LOVEPLUS_FACE_IGNORED_BY_ORIGINAL_RANGE: selector={selector}", this);
                return;
            }
            // 0x5b8c10 writes owner +795 independently of the facial MOT
            // loader's return value. A GLB missing a facial clip must not
            // suppress the separately bound material animation.
            HeadMaterialAnimation?.SetFace(selector);
            if (writeLog)
            {
                faceRequestCount++;
            }
            var character = LovePlusCharacterAxes.CharacterNameFromPresentationAxis(
                motionCharacterAxis);
            if (!preset.assets_by_character.TryGetValue(character, out var assets))
            {
                throw new FormatException(
                    $"Face preset {selector} has no {character} asset mapping.");
            }

            var missing = new List<string>();
            if (!SelectClip(brow, assets.brow, 2, false))
            {
                missing.Add(assets.brow);
            }
            if (assets.eye_pose_pair.Any(value => !eye.IndexByName.ContainsKey(value)))
            {
                missing.AddRange(assets.eye_pose_pair.Where(value =>
                    !eye.IndexByName.ContainsKey(value)));
            }
            // Composite face request 0x2243b4 always selects the closed mouth
            // via 0x251fcc. A subsequent voice event can open it independently.
            var mouthClip = assets.mouth_open_type_0_to_5[0];
            if (!SelectClip(mouth, mouthClip, 4, false))
            {
                missing.Add(mouthClip);
            }
            if (missing.Count > 0)
            {
                missingFaceClipCount++;
                Debug.LogWarning(
                    $"LOVEPLUS_FACE_CLIPS_NOT_IMPORTED: selector={selector}, clips=[{string.Join(",", missing)}]", this);
                return;
            }

            currentFaceSelector = selector;
            if (!preserveFaceState)
            {
                GazeState.SetFaceResources(assets.brow, mouthClip, blendMilliseconds ?? 500f);
                GazeState.SetFace(selector, strength, blendMilliseconds);
            }
            currentFaceAssets = assets;
            currentBrowClip = assets.brow;
            ApplyNativeBlinkPose();
            SampleLegacyAnimation();
            if (writeLog)
            {
                Debug.Log(
                    $"LOVEPLUS_FACE_APPLIED: selector={selector}, character={character}, " +
                    $"next={queued}, brow={assets.brow}, " +
                    $"eyePrimary={assets.eye_pose_pair[0]}, eyeSecondary={assets.eye_pose_pair[1]}, " +
                    $"mouth={mouthClip}", this);
            }
        }

        public void TickNativePresentation(float seconds) => TickNativePresentation(seconds, seconds);

        private void TickNativePresentation(float motionSeconds, float ownerSeconds)
        {
            if (!externalBodyDriven)
            {
                var application = faceCommands.Tick((int)(Math.Max(0, ownerSeconds) * 1000f),
                    database != null, embeddedMotion?.HasDelayedStart == true);
                if (application.HasValue) ApplyNativeFace(application.Value);
            }
            if (!playbackPaused)
            {
                embeddedMotion?.Tick(motionSeconds);
                if (embeddedMotion != null)
                    GazeState?.Blink.ApplyBodyMotionClosedEyeWindow(
                        embeddedMotion.CurrentNativeBodyResource, embeddedMotion.CurrentBodyFrame);
            }
        }

        private void Update()
        {
            var clampedDt = Mathf.Min(Time.unscaledDeltaTime, 1f / 15f);
            TickNativePresentation(clampedDt * playbackSpeed, clampedDt);
            if (embeddedMotion != null)
            {
                UpdateBlink(clampedDt);
                SampleLegacyAnimation();
                return;
            }
            if (externalBodyDriven)
            {
                UpdateBlink(clampedDt);
                // The external actor owner controls its model transform separately
                // from body and face bone animation (original 5b8798 / 1fc510).
                return;
            }
            AdvanceLegacyAnimation(Time.deltaTime);
            if (bodyMotionHeldAtEnd && pendingMotions.Count > 0)
            {
                StartNextQueuedMotion("LOVEPLUS_MOTION_QUEUE_APPLIED_AFTER_HOLD");
            }
            else if ((graph.IsValid() || legacyAnimation != null) && body.SelectedIndex >= 0 &&
                     !bodyMotionHeldAtEnd)
            {
                var clip = body.Clips[body.SelectedIndex];
                if (clip.length > 0f && CurrentBodyPlaybackTime >= clip.length)
                {
                    if (importedBodyLooping)
                    {
                        SetLayerTime(body, 0d);
                        bodyMotionHeldAtEnd = false;
                    }
                    else if (currentMotionTarget != null &&
                        currentMotionSequenceIndex + 1 <
                            currentMotionTarget.portable_distinct_phase_sequence.Length)
                    {
                        currentMotionSequenceIndex++;
                        ApplyCurrentMotionPhase();
                        Debug.Log(
                            $"LOVEPLUS_MOTION_PHASE_ADVANCED: selector={currentMotionSelector}, " +
                            $"phaseGroup={CurrentMotionPhaseGroup}", this);
                    }
                    else if (pendingMotions.Count > 0)
                    {
                        StartNextQueuedMotion("LOVEPLUS_MOTION_QUEUE_APPLIED");
                    }
                    else if (debugLoopMotion && currentMotionTarget != null)
                    {
                        StartMotion(
                            currentMotionTarget,
                            currentMotionSelector,
                            currentMotionArguments,
                            "LOVEPLUS_MOTION_DEBUG_LOOP_RESTARTED");
                    }
                    else
                    {
                        HoldCurrentMotionAtEnd();
                    }
                }
            }

            UpdateBlink(Time.unscaledDeltaTime);
            SampleLegacyAnimation();

            // Body/root motion comes from the original MOT channels. The old
            // preview-only sine sway was unrelated to any native animation.
            transform.localPosition = basePosition;
            transform.localRotation = baseRotation;
        }

        private void LateUpdate()
        {
            // The external owner writes body MOT channels during Update.
            // When an active LovePlusNativeGazeController drives GazeState at order 9000,
            // its AdvanceBlink -> BlinkSampled callback already composes facial layers once
            // with up-to-date weights right before head/eye solving, avoiding double sampling.
            if (!externalBodyDriven) return;
            var driver = GazeState?.ActiveDriver;
            var drivenByActiveGaze = driver != null &&
                driver.isActiveAndEnabled &&
                driver.IsBound &&
                ReferenceEquals(driver.State, GazeState);
            if (!drivenByActiveGaze && lastLegacyAnimationSampledFrame != Time.frameCount)
                SampleLegacyAnimation();
        }

        private void StartMotion(
            LovePlusMotionTargetData target,
            uint selector,
            IReadOnlyList<uint> arguments,
            string logMarker)
        {
            importedBodyLooping = false;
            currentMotionTarget = target;
            currentMotionSelector = selector;
            currentMotionArguments = arguments?.ToArray() ?? new[] { selector };
            currentMotionSequenceIndex = 0;
            bodyMotionHeldAtEnd = false;
            heldBodyPlaybackTime = 0d;
            ApplyCurrentMotionPhase();
            ApplyQueuedFaceAtMotionStart(selector);
            ApplyPlaybackSpeeds();
            SampleLegacyAnimation();
            PublishMotionStart(target);
            var phase = target.phase_groups[CurrentMotionPhaseGroup - 1];
            Debug.Log(
                $"{logMarker}: selector={selector}, characterAxis={motionCharacterAxis}, " +
                $"modelVariantAxis={motionModelVariantAxis}, package={target.package_id:D5}, " +
                $"propertyRaw={target.property_raw_u16}, optionRaw={target.option_raw_u16}, " +
                $"arguments=[{string.Join(",", currentMotionArguments)}], " +
                $"phaseGroup={phase.phase_group}, clip={phase.primary}, " +
                $"aux=[{string.Join(",", phase.auxiliaries)}]", this);
        }

        private void StartNextQueuedMotion(string logMarker)
        {
            var pending = pendingMotions.Dequeue();
            StartMotion(
                pending.Target,
                pending.Selector,
                pending.Arguments,
                logMarker);
        }

        private void ApplyCurrentMotionPhase()
        {
            var phaseGroup = currentMotionTarget.portable_distinct_phase_sequence[
                currentMotionSequenceIndex];
            var phase = currentMotionTarget.phase_groups[phaseGroup - 1];
            if (!SelectClip(body, phase.primary, 0, true))
            {
                missingMotionClipCount++;
                Debug.LogWarning(
                    $"LOVEPLUS_MOTION_PHASE_NOT_IMPORTED: selector={currentMotionSelector}, " +
                    $"phaseGroup={phaseGroup}, clip={phase.primary}", this);
            }

            var skirtClip = phase.auxiliaries.FirstOrDefault(IsSkirtClip);
            if (skirtClip == null)
            {
                DisableLayer(skirt, 1);
            }
            else if (!SelectClip(skirt, skirtClip, 1, true))
            {
                missingMotionClipCount++;
                DisableLayer(skirt, 1);
                Debug.LogWarning(
                    $"LOVEPLUS_MOTION_AUX_NOT_IMPORTED: selector={currentMotionSelector}, " +
                    $"phaseGroup={phaseGroup}, clip={skirtClip}", this);
            }
            if (phase.auxiliaries.Count(value => !IsSkirtClip(value)) > 0 ||
                phase.auxiliaries.Count(IsSkirtClip) > 1)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_MOTION_AUX_LAYER_UNSUPPORTED: selector={currentMotionSelector}, " +
                    $"phaseGroup={phaseGroup}, aux=[{string.Join(",", phase.auxiliaries)}]", this);
            }
        }

        private void HoldCurrentMotionAtEnd()
        {
            var bodyClip = body.Clips[body.SelectedIndex];
            heldBodyPlaybackTime = bodyClip.length;
            SetLayerTime(body, heldBodyPlaybackTime);
            if (legacyAnimation == null)
            {
                var bodyPlayable = body.Playables[body.SelectedIndex];
                bodyPlayable.SetSpeed(0d);
                bodyPlayable.SetDone(false);
            }
            HoldSelectedLayerAtEnd(skirt);
            bodyMotionHeldAtEnd = true;
            SampleLegacyAnimation();
            Debug.Log(
                $"LOVEPLUS_MOTION_HELD_AT_END: selector={currentMotionSelector}, " +
                $"phaseGroup={CurrentMotionPhaseGroup}, clip={bodyClip.name}, " +
                $"time={heldBodyPlaybackTime:0.000000}", this);
        }

        private void HoldSelectedLayerAtEnd(ClipLayer layer)
        {
            if (layer.SelectedIndex < 0)
            {
                return;
            }
            SetLayerTime(layer, layer.Clips[layer.SelectedIndex].length);
            if (legacyAnimation == null)
            {
                var playable = layer.Playables[layer.SelectedIndex];
                playable.SetSpeed(0d);
                playable.SetDone(false);
            }
        }

        private void DisableLayer(ClipLayer layer, int layerIndex)
        {
            if (layer.SelectedIndex >= 0)
            {
                if (legacyAnimation != null)
                {
                    var state = layer.States[layer.SelectedIndex];
                    state.enabled = false;
                    state.weight = 0f;
                }
                else
                {
                    layer.Mixer.SetInputWeight(layer.SelectedIndex, 0f);
                }
            }
            layer.SelectedIndex = -1;
            if (legacyAnimation == null)
            {
                layers.SetInputWeight(layerIndex, 0f);
            }
        }

        private void BuildLayer(ClipLayer layer, IEnumerable<AnimationClip> clips)
        {
            layer.IndexByName.Clear();
            layer.Playables.Clear();
            layer.States.Clear();
            layer.Clips.Clear();
            layer.SelectedIndex = -1;
            var values = clips.OrderBy(value => value.name, StringComparer.Ordinal).ToArray();
            layer.Mixer = AnimationMixerPlayable.Create(graph, values.Length);
            for (var index = 0; index < values.Length; index++)
            {
                var clip = values[index];
                if (layer.IndexByName.ContainsKey(clip.name))
                {
                    throw new InvalidOperationException($"Animation clip name is duplicated: {clip.name}");
                }
                layer.IndexByName.Add(clip.name, index);
                var playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetApplyFootIK(false);
                if (clip.length <= 0f || IsFacialClip(clip.name))
                {
                    playable.SetTime(0d);
                    playable.SetSpeed(0d);
                    playable.SetDone(false);
                }
                graph.Connect(playable, 0, layer.Mixer, index);
                layer.Mixer.SetInputWeight(index, 0f);
                layer.Playables.Add(playable);
                layer.Clips.Add(clip);
            }
        }

        private void AddClip(ClipLayer layer, AnimationClip clip)
        {
            var index = layer.Clips.Count;
            layer.IndexByName.Add(clip.name, index);
            layer.Clips.Add(clip);
            if (legacyAnimation != null)
            {
                var state = legacyAnimation[clip.name];
                if (state == null)
                {
                    legacyAnimation.AddClip(clip, clip.name);
                    state = legacyAnimation[clip.name];
                }
                state.layer = 0;
                state.blendMode = AnimationBlendMode.Blend;
                state.wrapMode = WrapMode.ClampForever;
                state.enabled = false;
                state.weight = 0f;
                state.speed = 0f;
                state.time = 0f;
                layer.States.Add(state);
                return;
            }

            layer.Mixer.SetInputCount(index + 1);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            if (clip.length <= 0f || IsFacialClip(clip.name))
            {
                playable.SetTime(0d);
                playable.SetSpeed(0d);
                playable.SetDone(false);
            }
            graph.Connect(playable, 0, layer.Mixer, index);
            layer.Mixer.SetInputWeight(index, 0f);
            layer.Playables.Add(playable);
        }

        private void BuildLegacyLayer(
            ClipLayer layer,
            IEnumerable<AnimationClip> clips)
        {
            layer.IndexByName.Clear();
            layer.Playables.Clear();
            layer.States.Clear();
            layer.Clips.Clear();
            layer.SelectedIndex = -1;
            var values = clips.OrderBy(value => value.name, StringComparer.Ordinal).ToArray();
            for (var index = 0; index < values.Length; index++)
            {
                var clip = values[index];
                if (layer.IndexByName.ContainsKey(clip.name))
                {
                    throw new InvalidOperationException($"Animation clip name is duplicated: {clip.name}");
                }
                var state = legacyAnimation[clip.name];
                if (state == null)
                {
                    legacyAnimation.AddClip(clip, clip.name);
                    state = legacyAnimation[clip.name];
                }
                state.layer = 0;
                state.blendMode = AnimationBlendMode.Blend;
                state.wrapMode = WrapMode.ClampForever;
                state.enabled = false;
                state.weight = 0f;
                state.speed = 0f;
                state.time = 0f;
                layer.IndexByName.Add(clip.name, index);
                layer.States.Add(state);
                layer.Clips.Add(clip);
            }
        }

        private void ConnectLayer(ClipLayer layer, int layerIndex)
        {
            graph.Connect(layer.Mixer, 0, layers, layerIndex);
        }

        private bool SelectClip(ClipLayer layer, string clipName, int layerIndex, bool restart)
        {
            if (!layer.IndexByName.TryGetValue(clipName, out var selected))
            {
                return false;
            }
            if (legacyAnimation != null)
            {
                for (var index = 0; index < layer.States.Count; index++)
                {
                    var state = layer.States[index];
                    state.enabled = index == selected;
                    state.weight = index == selected ? 1f : 0f;
                }
            }
            else
            {
                for (var index = 0; index < layer.Playables.Count; index++)
                {
                    layer.Mixer.SetInputWeight(index, index == selected ? 1f : 0f);
                }
                layers.SetInputWeight(layerIndex, 1f);
            }
            layer.SelectedIndex = selected;
            if (restart)
            {
                if (legacyAnimation != null)
                {
                    layer.States[selected].time = 0f;
                }
                else
                {
                    layer.Playables[selected].SetTime(0d);
                    layer.Playables[selected].SetSpeed(
                        ReferenceEquals(layer, body) || ReferenceEquals(layer, skirt)
                            ? playbackPaused ? 0d : playbackSpeed
                            : 1d);
                    layer.Playables[selected].SetDone(false);
                }
            }
            return true;
        }

        private void ApplyPlaybackSpeeds()
        {
            ApplyLayerSpeed(body);
            ApplyLayerSpeed(skirt);
        }

        private void ApplyLayerSpeed(ClipLayer layer)
        {
            if (layer.SelectedIndex < 0)
            {
                return;
            }
            if (legacyAnimation != null)
            {
                layer.States[layer.SelectedIndex].speed = 0f;
                return;
            }
            layer.Playables[layer.SelectedIndex].SetSpeed(
                playbackPaused || bodyMotionHeldAtEnd ? 0d : playbackSpeed);
        }

        private bool SelectEyePair(string primaryClip, string secondaryClip)
        {
            if (!eye.IndexByName.TryGetValue(primaryClip, out var primary) ||
                !eye.IndexByName.TryGetValue(secondaryClip, out var secondary))
            {
                return false;
            }

            currentEyePrimaryClip = primaryClip;
            currentEyeSecondaryClip = secondaryClip;
            currentEyePrimaryIndex = primary;
            currentEyeSecondaryIndex = secondary;
            eye.SelectedIndex = primary;
            if (legacyAnimation == null)
            {
                layers.SetInputWeight(3, 1f);
            }
            ApplyEyeClosedWeight(0f);
            return true;
        }

        private void UpdateBlink(float deltaSeconds)
        {
            // A bound native gaze pass advances blink before head/eye solving.
            // Standalone presentation previews use the same controller here.
            if (GazeState.HasPoseDriver) return;
            GazeState.AdvanceIdle(Math.Max(0, deltaSeconds) * 1000);
            GazeState.AdvanceDelays(Math.Max(0, deltaSeconds) * 1000);
            GazeState.AdvanceBlink(LovePlusNativeMotionTiming.ClampAnimationStep(deltaSeconds) * 1000);
        }

        private void ApplyNativeBlinkPose()
        {
            var blink = GazeState.Blink;
            var appliedEye = false;
            if (database != null && blink.ActiveFace.HasValue && database.TryGetFace(blink.ActiveFace.Value, out var preset))
            {
                var character = LovePlusCharacterAxes.CharacterNameFromPresentationAxis(motionCharacterAxis);
                var pair = preset.assets_by_character[character].eye_pose_pair;
                if (currentEyePrimaryClip == pair[0] && currentEyeSecondaryClip == pair[1] ||
                    SelectEyePair(pair[0], pair[1]))
                {
                    ApplyEyeClosedWeight(blink.Weight);
                    blinkCount = blink.CompletedCount;
                    appliedEye = true;
                }
            }
            if (!appliedEye && !externalBodyDriven && GazeState.Brow.Source == null && GazeState.Mouth.Source == null) return;
            ApplyFaceBlendWeights(brow, GazeState.Brow);
            ApplyFaceBlendWeights(mouth, GazeState.Mouth);
            SampleLegacyAnimation();
        }

        private void ApplyEyeClosedWeight(float closedWeight)
        {
            if (legacyAnimation != null)
            {
                currentEyeClosedWeight = Mathf.Clamp01(closedWeight);
                return;
            }
            for (var index = 0; index < eye.Playables.Count; index++)
            {
                eye.Mixer.SetInputWeight(index, 0f);
            }
            if (currentEyePrimaryIndex == currentEyeSecondaryIndex)
            {
                eye.Mixer.SetInputWeight(currentEyePrimaryIndex, 1f);
                return;
            }
            eye.Mixer.SetInputWeight(currentEyePrimaryIndex, 1f - closedWeight);
            eye.Mixer.SetInputWeight(currentEyeSecondaryIndex, closedWeight);
        }

        private void AdvanceLegacyAnimation(float deltaSeconds)
        {
            if (legacyAnimation == null || playbackPaused || bodyMotionHeldAtEnd)
            {
                return;
            }
            AdvanceLegacyLayer(body, deltaSeconds);
            AdvanceLegacyLayer(skirt, deltaSeconds);
        }

        private void AdvanceLegacyLayer(ClipLayer layer, float deltaSeconds)
        {
            if (layer.SelectedIndex < 0)
            {
                return;
            }
            var state = layer.States[layer.SelectedIndex];
            state.time = Mathf.Min(state.length, state.time + deltaSeconds * playbackSpeed);
        }

        private void SetLayerTime(ClipLayer layer, double time)
        {
            if (legacyAnimation != null)
            {
                layer.States[layer.SelectedIndex].time = (float)time;
            }
            else
            {
                layer.Playables[layer.SelectedIndex].SetTime(time);
            }
        }

        // Sample the existing owners before an appearance becomes visible;
        // do not start an idle or advance their clocks.
        public void SamplePresentationPose() => SampleLegacyAnimation();

        private void SampleLegacyAnimation()
        {
            if (legacyAnimation == null)
            {
                return;
            }
            lastLegacyAnimationSampledFrame = Time.frameCount;
            ClearSelectedLegacyState(body);
            ClearSelectedLegacyState(skirt);
            ClearSelectedLegacyState(brow);
            ClearSelectedLegacyState(eye);
            ClearSelectedLegacyState(mouth);
            if (!externalBodyDriven)
            {
                SampleLegacyLayer(body);
                SampleLegacyLayer(skirt);
            }
            RestoreLegacyFaceBindPoses();
            SampleLegacyFaceBlend(brow, GazeState.Brow);
            SampleLegacyEyePair();
            SampleLegacyFaceBlend(mouth, GazeState.Mouth);
        }

        private static void ClearSelectedLegacyState(ClipLayer layer)
        {
            if (layer.SelectedIndex < 0 || layer.SelectedIndex >= layer.States.Count)
            {
                return;
            }
            var state = layer.States[layer.SelectedIndex];
            if (state == null) return;
            state.enabled = false;
            state.weight = 0f;
        }

        internal void CaptureLegacyFaceBindPoses()
        {
            legacyFaceBindPoses.Clear();
            foreach (var value in legacyAnimation.GetComponentsInChildren<Transform>(true))
            {
                if (IsLegacyFaceBone(value.name))
                {
                    legacyFaceBindPoses.Add(new LegacyFaceBindPose(value));
                }
            }
            faceBlendBase = new LegacyFaceBindPose[legacyFaceBindPoses.Count];
            facePoseBlend = new LovePlus.Models.LovePlusNativePoseBlend(legacyFaceBindPoses.Select(pose => pose.Transform));
        }

        private void ApplyFaceBlendWeights(ClipLayer layer, LovePlus.Models.LovePlusNativeFaceBlendState blend)
        {
            if (legacyAnimation != null || !layer.Mixer.IsValid() || blend.Source == null) return;
            for (var index = 0; index < layer.Playables.Count; index++) layer.Mixer.SetInputWeight(index, 0);
            if (layer.IndexByName.TryGetValue(blend.Source, out var first))
                layer.Mixer.SetInputWeight(first, blend.Destination == null ? 1 : 1 - blend.Weight);
            if (blend.Destination != null && layer.IndexByName.TryGetValue(blend.Destination, out var second))
                layer.Mixer.SetInputWeight(second, blend.Weight);
        }

        private void SampleLegacyFaceBlend(ClipLayer layer, LovePlus.Models.LovePlusNativeFaceBlendState blend)
        {
            if (blend.Source == null || !layer.IndexByName.TryGetValue(blend.Source, out var first))
            { SampleLegacyLayer(layer); return; }
            if (blend.Destination == null || blend.Weight <= 0 ||
                !layer.IndexByName.TryGetValue(blend.Destination, out var second))
            { SampleLegacyState(layer.States[first]); return; }
            if (blend.Weight >= 1 || first == second)
            { SampleLegacyState(layer.States[second]); return; }
            for (var index = 0; index < faceBlendBase.Length; index++)
                faceBlendBase[index] = new LegacyFaceBindPose(legacyFaceBindPoses[index].Transform);
            SampleLegacyState(layer.States[first]);
            facePoseBlend.CapturePrevious();
            foreach (var pose in faceBlendBase)
            {
                pose.Transform.localPosition = pose.LocalPosition;
                pose.Transform.localRotation = pose.LocalRotation;
                pose.Transform.localScale = pose.LocalScale;
            }
            SampleLegacyState(layer.States[second]);
            facePoseBlend.Apply(blend.Weight);
        }

        private void RestoreLegacyFaceBindPoses()
        {
            // Legacy Animation only writes channels present in the sampled clip.
            // Reset the recovered face rig so a larger blink/expression clip cannot
            // leave channels behind when the next clip controls a smaller subset.
            foreach (var pose in legacyFaceBindPoses)
            {
                pose.Transform.localPosition = pose.LocalPosition;
                pose.Transform.localRotation = pose.LocalRotation;
                pose.Transform.localScale = pose.LocalScale;
            }
        }

        private static bool IsLegacyFaceBone(string name)
        {
            if (string.IsNullOrEmpty(name) ||
                !name.StartsWith("bone_", StringComparison.Ordinal) ||
                !int.TryParse(name.Substring(5), out var slot))
            {
                return false;
            }
            return (slot >= 80 && slot <= 101) ||
                (slot >= 103 && slot <= 115) ||
                (slot >= 154 && slot <= 170) ||
                (slot >= 174 && slot <= 181);
        }

        private void SampleLegacyLayer(ClipLayer layer)
        {
            if (layer.SelectedIndex < 0)
            {
                return;
            }
            SampleLegacyState(layer.States[layer.SelectedIndex]);
        }

        private void SampleLegacyState(AnimationState state)
        {
            if (embeddedMotion != null && IsFacialClip(state.clip.name))
            {
                embeddedMotion.SampleFacialPose(state.clip.name);
                return;
            }
            if (externalFacialPoseSampler != null && IsFacialClip(state.clip.name) &&
                externalFacialPoseSampler(state.clip.name))
            {
                return;
            }
            state.enabled = true;
            state.weight = 1f;
            legacyAnimation.Sample();
            state.enabled = false;
            state.weight = 0f;
        }

        private void SampleLegacyEyePair()
        {
            if (currentEyePrimaryIndex < 0 || currentEyeSecondaryIndex < 0)
            {
                SampleLegacyLayer(eye);
                return;
            }
            var primary = eye.States[currentEyePrimaryIndex];
            primary.time = 0f;
            if (currentEyePrimaryIndex == currentEyeSecondaryIndex || currentEyeClosedWeight <= 0f)
            {
                SampleLegacyState(primary);
                return;
            }
            var secondary = eye.States[currentEyeSecondaryIndex];
            secondary.time = 0f;
            if (currentEyeClosedWeight >= 1f)
            {
                SampleLegacyState(secondary);
                return;
            }
            // Original 0x6a17b0 fills omitted tracks (such as eye_00 rotations)
            // from the controller BONE reference before interpolating. Blending
            // both Legacy AnimationStates in one Sample() normalizes partial
            // rotation channels to weight 1.0 and turns blinking into a snap.
            for (var index = 0; index < faceBlendBase.Length; index++)
                faceBlendBase[index] = new LegacyFaceBindPose(legacyFaceBindPoses[index].Transform);
            SampleLegacyState(primary);
            facePoseBlend.CapturePrevious();
            foreach (var pose in faceBlendBase)
            {
                pose.Transform.localPosition = pose.LocalPosition;
                pose.Transform.localRotation = pose.LocalRotation;
                pose.Transform.localScale = pose.LocalScale;
            }
            SampleLegacyState(secondary);
            facePoseBlend.Apply(currentEyeClosedWeight);
        }

        private static bool IsFacialClip(string name) =>
            name.Contains("__brow__") || name.Contains("__eye__") || name.Contains("__mouth__");

        private static bool IsSkirtClip(string name) => name.EndsWith("_skirt", StringComparison.Ordinal);

        private void OnDestroy()
        {
            ReleaseResources();
        }

        // A queued replacement may never become active. Unity does not call
        // OnDestroy in that case, so the owning loader must release explicitly.
        public void ReleaseResources()
        {
            GetComponent<LovePlus.Models.LovePlusNativeFaceColorController>()?.Release();
            embeddedFaceColor?.Release();
            if (subscribedGazeState != null) subscribedGazeState.BlinkSampled -= ApplyNativeBlinkPose;
            subscribedGazeState = null;
            lastLegacyAnimationSampledFrame = -1;
            embeddedMotion?.Dispose();
            embeddedMotion = null;
            externalFacialPoseSampler = null;
            foreach (var clip in embeddedLegacyClips) DestroyEmbeddedClip(clip);
            embeddedLegacyClips.Clear();
            facePoseBlend = null;
            faceBlendBase = Array.Empty<LegacyFaceBindPose>();
            legacyFaceBindPoses.Clear();
            if (graph.IsValid())
            {
                graph.Destroy();
            }
        }

        private static void DestroyEmbeddedClip(AnimationClip clip)
        {
            if (clip == null) return;
            if (Application.isPlaying) Destroy(clip); else DestroyImmediate(clip);
        }
    }
}
