using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    /// <summary>
    /// Loads and assembles complete external character/model/animation packs.
    /// Both model-test surfaces and the normal Scenario presentation use this
    /// session. Once this session owns presentation, an unassembled embedded
    /// fallback must not stand in for the requested character.
    /// </summary>
    public sealed class LovePlusExternalModelCommandSession : IDisposable, IScenarioMotionWaitOwner, IScenarioMotionTaskWaitOwner,
        IScenarioCharacterItemVisibilitySink, IScenarioNativeMotionReleaseOwner
    {
        private static readonly Unity.Profiling.ProfilerMarker StatusMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.Status");
        private static readonly Unity.Profiling.ProfilerMarker RebindMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.RebindMotion");
        private static readonly Unity.Profiling.ProfilerMarker PublishMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.Publish");
        private static readonly Unity.Profiling.ProfilerMarker PhysicsKickoffMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.PhysicsKickoff");
        private static readonly Unity.Profiling.ProfilerMarker AutoUpperKickoffMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.AutoUpperKickoff");
        private sealed class PackedMotionPhase
        {
            public LovePlusAnimationPackEntry Primary;
            public LovePlusAnimationPackEntry[] Auxiliaries =
                Array.Empty<LovePlusAnimationPackEntry>();
        }

        private readonly Transform parent;
        private readonly Dictionary<string, (long Bytes, long Modified, IReadOnlyDictionary<string, int> Ids)>
            baselineBoneIdentities = new Dictionary<string, (long, long, IReadOnlyDictionary<string, int>)>(StringComparer.Ordinal);
        private readonly LovePlusCharacterAvatarController fallbackAvatar;
        private readonly HashSet<uint>[] equippedItems =
        {
            new HashSet<uint>(),
            new HashSet<uint>(),
            new HashSet<uint>()
        };
        private readonly uint[] mp3Equip = new uint[3];
        private readonly List<LovePlusLoadedDebugModel> fashionComponents =
            new List<LovePlusLoadedDebugModel>();
        private Func<ScenarioRuntime> currentItemCommandRuntime;

        public void BindCharacterItemCommandRuntime(Func<ScenarioRuntime> currentRuntime) =>
            currentItemCommandRuntime = currentRuntime ?? throw new ArgumentNullException(nameof(currentRuntime));

        private readonly Dictionary<(int Girl, short Selector), (bool Visible, long Sequence, int Lifetime)>
            pendingCharacterItemVisibility =
                new Dictionary<(int, short), (bool, long, int)>();

        public void SetCharacterItemVisible(NativeCommandContext context, short selector, bool value)
        {
            if (disposed || currentItemCommandRuntime == null ||
                !ReferenceEquals(currentItemCommandRuntime(), context.Runtime))
                throw new InvalidOperationException("The character item command belongs to a retired script VM.");
            if (!active || selectedGirl < 0 || selectedGirl >= 3 || selector < 0)
                return; //Original absent current Actor or attached controller.
            LovePlusLoadedDebugModel component = null;
            if (loaded != null && performanceLibrary != null &&
                performanceLibrary.Fashion.TryResolveItemVisual((uint)selectedGirl,
                    (uint)selector, out var visual) &&
                visual != null && !string.IsNullOrEmpty(visual.model_component))
            {
                var id = ModelIdFromComponentPath(visual.model_component);
                component = fashionComponents.FirstOrDefault(part => part?.Asset?.Entry?.id == id);
                if (component != null)
                {
                    foreach (var renderer in component.Renderers)
                        if (renderer != null) component.SetRendererVisible(renderer, value);
                    if (appearancePendingCount == 0)
                    {
                        pendingCharacterItemVisibility.Remove((selectedGirl, selector));
                        return;
                    }
                }
            }
            if (appearancePendingCount == 0) return; //Do not create an item merely to hide/show it.
            // 0x5b8a68 runs synchronously on 3DS right after on(girl) (e.g. a117/k117/t117).
            // Retain the visibility request only for the queued load sequence in flight.
            pendingCharacterItemVisibility[(selectedGirl, selector)] =
                (value, appearanceRequestSequence, lifetimeGeneration);
        }

        public void SetSpecialPhotographyPropsVisible(bool visible)
        {
            foreach (var pair in itemComponents)
            {
                if (pair.Key == null || !LovePlusNativeSpecialItem.Contains(pair.Value.Selector))
                    continue;
                foreach (var renderer in pair.Key.Renderers)
                    if (renderer != null) pair.Key.SetRendererVisible(renderer, visible);
            }
        }

        private void ApplyPendingCharacterItemVisibility()
        {
            if (pendingCharacterItemVisibility.Count == 0 || loaded == null || performanceLibrary == null ||
                selectedGirl < 0 || selectedGirl >= 3)
                return;
            var girl = checked((int)loaded.Asset.Character.story_girl_axis);
            foreach (var pair in pendingCharacterItemVisibility.ToArray())
            {
                if (pair.Key.Girl != girl) continue;
                var pending = pair.Value;
                if (pending.Lifetime != lifetimeGeneration || pending.Sequence < currentAppearanceSequence)
                    continue;
                if (!performanceLibrary.Fashion.TryResolveItemVisual((uint)girl, (uint)pair.Key.Selector, out var visual) ||
                    visual == null || string.IsNullOrEmpty(visual.model_component))
                    continue;
                var id = ModelIdFromComponentPath(visual.model_component);
                var component = fashionComponents.FirstOrDefault(part => part?.Asset?.Entry?.id == id);
                if (component == null) continue;
                pendingCharacterItemVisibility.Remove(pair.Key);
                foreach (var renderer in component.Renderers)
                    if (renderer != null) component.SetRendererVisible(renderer, pending.Visible);
            }
        }
        public event Action<bool> PresentBoxVisibilityChanged;
        private bool? pendingPresentBoxVisible;
        private long pendingPresentBoxSequence;
        private int pendingPresentBoxLifetime;

        internal void SetPresentBoxVisible(bool visible)
        {
            var box = CurrentPresentBox();
            if (box != null)
            {
                foreach (var renderer in box.Renderers)
                    if (renderer != null) box.SetRendererVisible(renderer, visible);
                if (appearancePendingCount == 0)
                {
                    pendingPresentBoxVisible = null;
                    PresentBoxVisibilityChanged?.Invoke(visible);
                    return;
                }
            }
            if (appearancePendingCount == 0) return;
            // 0x1fcf68 runs synchronously on 3DS right after on(girl), where the
            // box actor already exists. While Unity's async appearance load queued
            // by on(girl) is still in flight, retain the requested visibility for
            // that queued sequence only (never for future requests queued later).
            pendingPresentBoxVisible = visible;
            pendingPresentBoxSequence = appearanceRequestSequence;
            pendingPresentBoxLifetime = lifetimeGeneration;
            if (box != null) PresentBoxVisibilityChanged?.Invoke(visible);
        }

        private void ApplyPendingPresentBoxVisibility()
        {
            if (!pendingPresentBoxVisible.HasValue) return;
            if (pendingPresentBoxLifetime != lifetimeGeneration ||
                pendingPresentBoxSequence < currentAppearanceSequence)
                return;
            var box = CurrentPresentBox();
            if (box == null) return;
            var targetVisible = pendingPresentBoxVisible.Value;
            pendingPresentBoxVisible = null;
            foreach (var renderer in box.Renderers)
                if (renderer != null) box.SetRendererVisible(renderer, targetVisible);
        }

        internal bool IsPresentBoxVisible(uint girl) => girl == loaded?.Asset.Character.story_girl_axis &&
            CurrentPresentBox()?.Renderers.Any(renderer => renderer != null && renderer.enabled) == true;

        private LovePlusLoadedDebugModel CurrentPresentBox()
        {
            if (!active || loaded == null || performanceLibrary == null) return null;
            // 1fcf68 chooses the allocated Studio actor's own 0863000x child.
            // Fashion 0/1/2 share the same model and differ only in auxiliary skin.
            var girl = checked((uint)loaded.Asset.Character.story_girl_axis);
            if (!performanceLibrary.Fashion.TryResolveItemVisual(girl, 0, out var box)) return null;
            var modelId = ModelIdFromComponentPath(box.model_component);
            return itemComponents.FirstOrDefault(pair => pair.Value.Asset.Entry.id == modelId &&
                pair.Value.HostBoneSlot == box.portable_host_bone_slot).Key;
        }

        private sealed class ComponentRequest
        {
            public LovePlusModelDebugAsset Asset;
            public int HostBoneSlot = -1;
            public bool IsItem;
            public uint Selector;
            public int AuxiliaryPackage = -1;
        }

        // 0x5bb3ec..0x5bbb64 deduplicates attached resources by both resource
        // and logical node. A model file is not an attachment instance identity.
        private readonly Dictionary<LovePlusLoadedDebugModel, ComponentRequest> itemComponents =
            new Dictionary<LovePlusLoadedDebugModel, ComponentRequest>();
        private readonly Dictionary<LovePlusLoadedDebugModel, LovePlusAnimationRuntimePlayer> itemMotionPlayers =
            new Dictionary<LovePlusLoadedDebugModel, LovePlusAnimationRuntimePlayer>();
        private readonly HashSet<string> baseRolesHiddenByItems =
            new HashSet<string>(StringComparer.Ordinal);
        private LovePlusFashionResolution currentHairResolution;
        private int currentHairAuxiliaryPackage = -1;
        private uint currentHairVariant;
        private struct CachedMaterialState
        {
            public bool HasValue;
            public uint[] HairColor;
            public uint SuntanMode;
            public uint? SuntanStrength;
            public byte ColorKind;
        }
        private readonly CachedMaterialState[] materialStateByGirl = new CachedMaterialState[3];
        private readonly List<LovePlusAnimationRuntimePlayer> auxiliaryPlayers =
            new List<LovePlusAnimationRuntimePlayer>();
        private readonly LovePlusMotionPlaybackQueue motionQueue =
            new LovePlusMotionPlaybackQueue();

        private LovePlusPerformanceLibrary performanceLibrary;
        private readonly LovePlusPerformanceLibrary preparedPerformanceLibrary;
        private readonly LovePlusContentScanResult preparedStartupScan;
        private LovePlusAnimationPackLibrary animationLibrary;
        private LovePlusModelDebugLibrary modelLibrary;
        private LovePlusLoadedPerformanceModel loaded;
        private (string[] bodies, string[] lower)? publishedClothSources;
        private bool bodyReplacesHands;
        private LovePlusAnimationRuntimePlayer motionPlayer;
        private LovePlusNativeMotionRegionPlayer motionRegions;
        private LovePlusNativeGazeState gazeState = new LovePlusNativeGazeState();
        public void SetFaceTowardCamera(bool enabled, uint delay) => gazeState.SetHead(enabled, delay);
        public void SetEyesTowardCamera(bool enabled, uint delay) => gazeState.SetEyes(enabled, delay);
        public void SetEyeDirection(int direction) => gazeState.SetDirection(direction);
        public void UnlockFaceColor() => gazeState.FaceColor.UnlockStrength();
        internal void SetPhotoMailCheekBlush(float strength = 1f) => gazeState.FaceColor.LockStrength(strength, 1000f);

        internal bool PlayDirectPhotoMailMotion(int motionListIndex, int physicalPackage, string clipName, uint faceSelector = 18u)
        {
            ThrowIfDisposed();
            if (loaded == null || string.IsNullOrEmpty(clipName) || physicalPackage <= 0)
                return false;
            var primary = animationLibrary?.FindMotion(physicalPackage, clipName);
            if (!IsPlayable(primary))
                return false;
            if (motionManager == null) motionManager = new LovePlusNativeMotionManagerState();
            delayedMotion = null;
            motionDelayRemainingSeconds = 0f;
            motionNeedsRebind = false;
            appearanceAwaitingFirstMotion = false;
            foreach (var visual in publishedVisuals.Values)
                if (visual != null) visual.SetActive(true);

            var axis = loaded.Asset.Character.character_axis;
            var variant = selectedGirl >= 0 && selectedGirl < motionVariantByGirl.Length ? motionVariantByGirl[selectedGirl] : 0;
            var logicalPackage = physicalPackage + 8;
            var target = new LovePlusMotionTargetData
            {
                runtime_group = variant * LovePlusCharacterAxes.CharacterCount + Math.Max(0, selectedGirl),
                character_axis = axis,
                model_variant_axis = variant,
                package_id = physicalPackage,
                native_logical_package = logicalPackage,
                native_motion_list_index = motionListIndex,
                native_auto_idle = false,
                option_raw_u16 = (int)faceSelector,
                property_raw_u16 = 1,
                property_mode = 1,
                initial_phase_group = 1,
                phase_groups = new[]
                {
                    new LovePlusMotionPhaseGroupData
                    {
                        phase_group = 1,
                        raw_resource_group_id = 1,
                        primary_pack_descriptor_index_one_based = 1,
                        name_suffix = "10",
                        primary = clipName,
                        native_resource = ((uint)logicalPackage << 16) | 1u,
                        native_duration = Math.Max(1, primary.duration_frames),
                        auxiliaries = Array.Empty<string>(),
                        parallel_auxiliary_descriptor_indices_one_based = Array.Empty<int>()
                    }
                },
                portable_distinct_phase_sequence = new[] { 1 },
                portable_terminal_behavior = "hold_last_phase",
                grouping_status = "native_pack_descriptor_groups",
                unclassified_clips = Array.Empty<string>(),
                clips = new[] { clipName }
            };
            var req = new LovePlusMotionPlaybackRequest((uint)motionListIndex, new[] { (uint)motionListIndex }, false, false);
            StartMotionRequest(req, target);
            ApplyFace(faceSelector, false);
            return true;
        }

        // Original renewal 0x56b3c0 state0/state2 and short-kind3 tail.
        // Cheek strength remains locked until the explicit native1162 command.
        public void BeginRenewalKissPresentation(bool shortSession)
        {
            if (shortSession) gazeState.FaceColor.LockStrength(1f, 1000f);
            gazeState.SetFaceChannelMask(1);
            gazeState.SetIdleAllowed(false);
        }

        public void EndRenewalKissPresentation()
        {
            gazeState.SetFaceChannelMask(0);
            gazeState.SetIdleAllowed(true);
        }

        public void SetRenewalKissEyelids(bool closed)
        {
            gazeState.Blink.SetPair(closed ? 6 : 0);
        }

        public void HoldRenewalShortKissPresentation()
        {
            gazeState.SetIdleAllowed(false);
            gazeState.SetFaceChannelMask(15);
            gazeState.Blink.SetPair(6);
        }
        private CancellationTokenSource loadCancellation;
        private Task<bool> libraryInitialization;
        private readonly LovePlusPerformanceModelCache modelCache = new LovePlusPerformanceModelCache();
        private readonly LovePlusOriginalTextureCache originalTextureCache = new LovePlusOriginalTextureCache();
        private readonly LovePlusPerformanceModelCache componentCache = new LovePlusPerformanceModelCache(48, 16 * 1024 * 1024);
        private PackedMotionPhase[] packedMotionPhases =
            Array.Empty<PackedMotionPhase>();
        private int packedMotionPhaseIndex = -1;
        private int packedMotionGeneration;
        private bool packedMotionWrap;
        private bool packedMotionComplete;
        private LovePlusNativeMotionOwnerState bodyOwner;
        private LovePlusNativeMotionManagerState motionManager;
        private LovePlusMotionTargetData bodyTarget;
        private readonly int[] motionVariantByGirl = new int[3];
        public LovePlusNativeMotionOwnerState MotionOwner => bodyOwner;
        public LovePlusNativeMotionManagerState MotionManager => motionManager;
        private LovePlusNativeMotionOwnerState suspendedOwner;
        private string[] suspendedPreviousResources;
        private bool suspendedArmCorrection;
        private float currentMotionElapsedSeconds;
        private int loadGeneration;
        private int selectedGirl;
        private bool active;
        private bool visible = true;
        private bool disposed;
        private string currentVariantId = string.Empty;
        private string status = "外部资源尚未扫描";
        private string currentMotion = string.Empty;
        private int currentPresentBoxAuxiliaryPackage = -1;
        private int mouthOpenType;
        private readonly SemaphoreSlim appearanceGate = new SemaphoreSlim(1, 1);
        private int appearancePendingCount;
        private int lifetimeGeneration;
        private bool motionNeedsRebind;
        private LovePlusMotionPlaybackRequest suspendedMotion;
        private LovePlusMotionPlaybackRequest boundMotion;
        private LovePlusMotionPlaybackRequest delayedMotion;
        private float motionDelayRemainingSeconds;
        private LovePlusAnimationRuntimePlayer[] outgoingMotionPlayers;
        private LovePlusNativePoseBlend motionPoseBlend;
        private float motionBlendElapsedSeconds;
        private float motionBlendDurationSeconds;
        private string suspendedCharacter;
        private int suspendedPhase;
        private float suspendedElapsed;
        private float[] suspendedPhaseTimes;
        private bool applyQueuedFaceOnRebind;
        private LovePlusNativeFaceCommandState faceCommands = new LovePlusNativeFaceCommandState();
        public LovePlusNativeFaceCommandState FaceCommands => faceCommands;
        private bool returningToStandby;
        private LovePlusFashionTextureLibrary textureLibrary;
        private readonly Dictionary<IDisposable, GameObject> publishedVisuals = new Dictionary<IDisposable, GameObject>();
        public sealed class DrawOwner
        {
            public int Parent { get; internal set; }
            public int HostBoneSlot { get; internal set; }
            public Transform Transform { get; internal set; }
            public IReadOnlyList<string> Models { get; internal set; }
            public IReadOnlyList<Renderer> Renderers { get; internal set; }
        }

        private DrawOwner[] publishedDrawOwners = Array.Empty<DrawOwner>();
        public IReadOnlyList<DrawOwner> PublishedDrawOwners => publishedDrawOwners;
        private readonly LovePlusNativeCompositeMaterialBindings compositeMaterials = new LovePlusNativeCompositeMaterialBindings();
        private readonly LovePlusCharacterDrawSubmission characterDraws = new LovePlusCharacterDrawSubmission();
        public void BindCharacterCamera(Camera camera) => characterDraws.BindCamera(camera);
        public void BindSecondaryCharacterCamera(Camera camera) => characterDraws.BindSecondaryCamera(camera);
        public IDisposable RegisterCharacterFloorShadowSurface(GameObject root) => characterDraws.RegisterFloorShadowSurface(root);
        public IDisposable RegisterCharacterSceneSurface(GameObject root) => characterDraws.RegisterSceneSurface(root);
        public IDisposable RegisterCharacterFoodSource(Action<List<LovePlusCharacterDrawSubmission.FoodDrawGroup>> collector) =>
            characterDraws.RegisterFoodSource(collector);
        public void ConfigureCharacterOutline(bool enabled, Func<bool> suspended = null) =>
            characterDraws.ConfigureRegularOutline(enabled, suspended);
        public void SetCharacterOutlineEnabled(bool enabled) =>
            characterDraws.SetRegularOutlineEnabled(enabled);
        public IReadOnlyList<LovePlusPhotographySceneDepth.Draw> PhotographyDraws(out Vector4 range, out Vector4 plane,
            Transform auxiliaryTransform = null, IReadOnlyList<Renderer> auxiliaryDraws = null) =>
            characterDraws.PhotographyDraws(out range, out plane, auxiliaryTransform, auxiliaryDraws);
        private bool appearanceFailed;
        private bool appearanceAwaitingFirstMotion;
        private bool awaitingScriptFirstMotion;
        private bool HasPendingFirstPose =>
            bodyOwner == null &&
            string.IsNullOrEmpty(loaded?.Presentation.CurrentBodyClipName) &&
            (delayedMotion != null || awaitingScriptFirstMotion);
        private readonly List<string> appliedFashionTexturePaths = new List<string>();
        public IReadOnlyList<string> AppliedFashionTexturePaths => appliedFashionTexturePaths;

        public LovePlusExternalModelCommandSession(
            Transform modelParent,
            LovePlusCharacterAvatarController embeddedAvatar,
            LovePlusPerformanceLibrary preparedPerformance = null,
            LovePlusContentScanResult preparedStartupScan = null)
        {
            parent = modelParent ?? throw new ArgumentNullException(nameof(modelParent));
            fallbackAvatar = embeddedAvatar ??
                throw new ArgumentNullException(nameof(embeddedAvatar));
            preparedPerformanceLibrary = preparedPerformance;
            this.preparedStartupScan = preparedStartupScan;
        }

        public event Action Changed;
        public event Action<int> NativeBodyMotionStarted;

        public bool IsActive => active;
        public int LifetimeGeneration => lifetimeGeneration;
        public int SelectedStoryGirl => selectedGirl;

        //182 -> Studio B2 ->169310(part2). Keep the actual model lifetime;
        //a delayed load or another world actor must not receive this reset.
        public void ResetFashionFeedbackPhysics() =>
            loaded?.Container?.GetComponent<LovePlusNativePhysicsController>()?.ResetNativePart(2);
        public bool ExternalContentReady => performanceLibrary != null;
        public bool FullAnimationPackReady => animationLibrary != null;
        public bool FullModelStoreReady => modelLibrary != null;
        public int PreparedCatalogDocumentCount => preparedPerformanceLibrary == null || performanceLibrary == null ? 0 :
            (ReferenceEquals(performanceLibrary.Presentation, preparedPerformanceLibrary.Presentation) ? 1 : 0) +
            (ReferenceEquals(performanceLibrary.Fashion, preparedPerformanceLibrary.Fashion) ? 1 : 0);
        public bool HasLoadedExternalModel => loaded != null;
        public int SelectedGirl => selectedGirl;
        public bool IsAppearanceLoading => appearancePendingCount > 0 || loadCancellation != null ||
            (active && libraryInitialization != null && !libraryInitialization.IsCompleted);
        public bool HasVisiblePublishedAppearance =>
            active &&
            visible &&
            loaded?.Container != null &&
            publishedVisuals.ContainsKey(loaded) &&
            loaded.Container.activeInHierarchy;
        public bool IsMotionStartPending => delayedMotion != null;
        public bool IsModelTaskReady => loaded != null && !IsAppearanceLoading && !motionNeedsRebind;
        public bool IsCurrentMotionResource(short selector) => LovePlusNativeMotionCatalog.IsCurrentResource(bodyTarget, selector);
        // Active players retain decoded MOT data even if the preparation LRU
        // evicts it. Resource binding is synchronous; appearance tasks are not.
        public bool IsMotionResourceReady(short selector) => IsCurrentMotionResource(selector) && motionPlayer != null;
        bool IScenarioMotionWaitOwner.IsMotionStartPending => appearancePendingCount > 0 || delayedMotion != null;
        float IScenarioMotionWaitOwner.MotionFrame =>
            bodyOwner?.Frame ?? motionPlayer?.CurrentFrame ?? (float)((loaded?.Presentation.CurrentBodyPlaybackTime ?? 0d) * 30d);
        public GameObject ActiveVisual =>
            loaded?.Container != null ? loaded.Container : fallbackAvatar.ActiveVisual;
        public string Status => status;
        public string CurrentVariantId => currentVariantId;
        public string CurrentMotion => currentMotion;
        public uint CurrentMotionSelector => motionQueue.CurrentSelector;
        public float MotionElapsedSeconds => currentMotionElapsedSeconds;
        public float MotionPhaseFrame => motionPlayer?.CurrentFrame ?? 0f;
        public bool HasQueuedMotion => motionQueue.HasQueued;
        public uint QueuedMotionSelector => motionQueue.QueuedSelector;
        public bool IsMotionComplete => appearancePendingCount == 0 && delayedMotion == null && !motionQueue.HasQueued &&
            (bodyOwner?.Complete ?? motionQueue.IsComplete);
        public bool IsMotionNaturallyComplete => !IsAppearanceLoading && !motionNeedsRebind &&
            delayedMotion == null && !motionQueue.HasQueued && (bodyOwner?.NaturallyComplete ?? motionQueue.IsComplete);
        // 0x231438 -> 0x1fceb0 writes the actor manager's +0x1c6.
        // L+ owns activity continuation and disables the generic standby return.
        public void SetAutomaticMotionReturn(bool enabled)
        {
            if (motionManager == null) motionManager = new LovePlusNativeMotionManagerState();
            motionManager.AutoReturn = enabled;
        }

        // 0x7259e0 -> 0x1fca4c(..., 1) is a releasing poll, unlike the
        // observational IsMotionComplete property. L+ calls it when an
        // activity descriptor has no explicit duration (0x1f4b58).
        public bool PollMotionCompletion(bool requestRelease)
        {
            if (playbackPaused || appearancePendingCount > 0 || delayedMotion != null) return false;
            if (bodyOwner?.Complete ?? motionQueue.IsComplete) return !motionQueue.HasQueued;
            if (requestRelease) bodyOwner?.ReleasePhase();
            return false;
        }

        public bool PollNativeMotionRelease()
        {
            // 3ec80c / 7259e0 are ready without the process actor or C2.
            if (!active) return true;
            // 1fca4c requires the manager and its wrapper. +28 is a pending
            // start, distinct from a paused preview or rebinding the same body.
            if (motionManager == null || loaded == null || delayedMotion != null) return false;
            if (motionNeedsRebind && motionQueue.HasCurrent && !ReferenceEquals(motionQueue.Current, boundMotion))
                return false;
            // 730cf4 returns ready for an empty wrapper without releasing its old body.
            if (loaded.Container == null) return !motionQueue.HasQueued;
            if (bodyOwner?.Complete ?? (loaded.Presentation == null || loaded.Presentation.IsMotionComplete))
                return !motionQueue.HasQueued;
            bodyOwner?.ReleasePhase();
            return false;
        }

        public int CurrentPresentBoxAuxiliaryPackage =>
            currentPresentBoxAuxiliaryPackage;
        public bool IsBaseRoleVisible(string role) =>
            loaded != null && loaded.IsRoleVisible(role);

        public bool TryGetFashionComponentBounds(
            string assetId,
            out Bounds bounds)
        {
            var renderers = fashionComponents
                .Where(value => value?.Asset?.Entry?.id == assetId)
                .SelectMany(value => value.Renderers)
                .Where(value => value != null && value.enabled)
                .ToArray();
            return TryEncapsulateBounds(renderers, out bounds);
        }

        public bool TryGetFashionComponentHairColor(
            string assetId,
            out Color color)
        {
            var material = fashionComponents
                .Where(value => value?.Asset?.Entry?.id == assetId)
                .SelectMany(value => value.Renderers)
                .Where(value => value != null)
                .SelectMany(value => value.sharedMaterials)
                .FirstOrDefault(value =>
                    value != null && value.HasProperty("_HairColor"));
            if (material == null)
            {
                color = default;
                return false;
            }
            color = material.GetColor("_HairColor");
            return true;
        }

        public bool TryGetBaseRoleBounds(string role, out Bounds bounds)
        {
            var renderers = loaded?.Container
                .GetComponentsInChildren<Renderer>(true)
                .Where(value =>
                    value != null &&
                    value.enabled &&
                    LovePlusModelDiagnosticsBuilder.RoleFor(value.transform) == role)
                .ToArray() ?? Array.Empty<Renderer>();
            return TryEncapsulateBounds(renderers, out bounds);
        }
        public LovePlusCharacterPresentationController ActivePresentation =>
            loaded?.Presentation;
        public int FullModelCount => modelLibrary?.Document.previewable_count ?? 0;
        public int FullAnimationCount => animationLibrary?.Catalog.valid_count ?? 0;
        public IReadOnlyList<string> ActiveFashionComponentIds =>
            fashionComponents
                .Where(value => value?.Asset?.Entry != null)
                .Select(value => value.Asset.Entry.id)
                .ToArray();

        public async Task ActivateAsync(int storyGirl)
        {
            ThrowIfDisposed();
            active = true;
            visible = true;
            SetFallbackVisible(false);
            selectedGirl = storyGirl;
            var lifetime = lifetimeGeneration;
            if (!await EnsureLibrariesAsync() || !active || lifetime != lifetimeGeneration)
            {
                return;
            }
            await SelectGirlAsync(storyGirl);
        }

        private bool? kissHeadMaterialOverride;

        public void SetKissHeadMaterialOverride(bool? enabled)
        {
            kissHeadMaterialOverride = enabled;
            SyncHeadMaterialAnimations();
        }

        private void SyncHeadMaterialAnimations(uint? explicitFaceSelector = null)
        {
            var faceSelector = explicitFaceSelector
                ?? faceCommands.Current?.Selector
                ?? (loaded?.Presentation != null ? loaded.Presentation.CurrentFaceSelector : (uint?)null);
            void ApplyTo(GameObject container)
            {
                if (container == null) return;
                var manm = container.GetComponent<LovePlusNativeHeadManm>();
                if (manm == null) return;
                if (faceSelector.HasValue) manm.SetFace(faceSelector.Value);
                manm.SetKissPlaybackOverride(kissHeadMaterialOverride);
            }
            ApplyTo(loaded?.Container);
            foreach (var component in fashionComponents)
                ApplyTo(component?.Container);
        }

        public void Deactivate()
        {
            playbackPaused = false;
            visible = true;
            kissHeadMaterialOverride = null;
            currentPresentBoxAuxiliaryPackage = -1;
            gazeState = new LovePlusNativeGazeState();
            motionRegions?.Dispose();
            motionRegions = null;
            lifetimeGeneration++;
            pendingPresentBoxVisible = null;
            pendingCharacterItemVisibility.Clear();
            currentHairVariant = 0;
            Array.Clear(materialStateByGirl, 0, materialStateByGirl.Length);
            faceCommands = new LovePlusNativeFaceCommandState();
            returningToStandby = false;
            motionNeedsRebind = false;
            suspendedMotion = null;
            suspendedPhaseTimes = null;
            boundMotion = null;
            delayedMotion = null;
            appearanceAwaitingFirstMotion = false;
            awaitingScriptFirstMotion = false;
            CancelMotionTransition();
            active = false;
            CancelLoad();
            characterDraws.Clear();
            compositeMaterials.Clear();
            DisposeMotionPlayers();
            motionQueue.Cancel();
            bodyOwner = suspendedOwner = null;
            bodyTarget = null;
            motionManager = null;
            Array.Clear(motionVariantByGirl, 0, motionVariantByGirl.Length);
            ClearFashionComponents();
            UnloadModel();
            foreach (var owner in publishedVisuals.Keys.ToArray()) owner.Dispose();
            publishedVisuals.Clear();
            publishedDrawOwners = Array.Empty<DrawOwner>();
            SetFallbackVisible(!ExternalContentReady);
            currentVariantId = string.Empty;
            currentMotion = string.Empty;
            SetStatus(ExternalContentReady
                ? "外部资源已扫描，测试页关闭"
                : status);
        }

        public async Task SelectGirlAsync(int storyGirl)
        {
            ThrowIfDisposed();
            if (storyGirl < 0 || storyGirl >= equippedItems.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(storyGirl));
            }
            selectedGirl = storyGirl;
            if (active) SetFallbackVisible(false);
            if (!active || !await EnsureLibrariesAsync() || !active)
            {
                return;
            }
            var character = CharacterForStoryGirl(storyGirl);
            var baseline = performanceLibrary.VariantsFor(character.id)
                .First(value => value.selector < 0);
            await RunLoadOperationAsync(
                $"正在从手机存储加载 {character.display_name} 基准模型",
                async (generation, token) =>
                {
                    await LoadVariantCoreAsync(
                        character,
                        baseline,
                        false,
                        generation,
                        token);
                    currentMotion = string.Empty;
                    SetStatus(
                        $"外部模型已加载: {baseline.id}  " +
                        $"clips={loaded.AnimationClips.Length}");
                });
        }

        public async Task ApplyExplicitHairCommandAsync(
            int storyGirl,
            uint fieldOne,
            uint? fieldTwo = null)
        {
            ThrowIfDisposed();
            if (storyGirl < 0 || storyGirl >= equippedItems.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(storyGirl));
            }
            active = true;
            selectedGirl = storyGirl;
            await SelectGirlAsync(storyGirl);
            if (!active || performanceLibrary == null || loaded == null)
            {
                return;
            }
            if (!performanceLibrary.Fashion.TryGetFashionHairDefault(
                    checked((uint)storyGirl),
                    out var hairDefault))
            {
                SetStatus(
                    $"角色 {storyGirl} 缺少 Fashion hair lazy-default 字段",
                    true);
                return;
            }
            var resolvedFieldTwo = fieldTwo ??
                checked((uint)hairDefault.hair_lookup_field_04);
            var character = CharacterForStoryGirl(storyGirl);
            if (!performanceLibrary.Fashion.TryResolveHair(
                    character.character_axis,
                    fieldOne,
                    resolvedFieldTwo,
                    out var resolution))
            {
                SetStatus(
                    $"发型字段 ({fieldOne},{resolvedFieldTwo}) " +
                    $"在 {character.display_name} 轴上没有 FSP 记录",
                    true);
                return;
            }
            await ApplyHairAsync(resolution);
        }

        public async Task ApplyRoleDefaultDescriptorAsync(int storyGirl)
        {
            ThrowIfDisposed();
            if (storyGirl < 0 || storyGirl >= equippedItems.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(storyGirl));
            }
            active = true;
            selectedGirl = storyGirl;
            if (!await EnsureLibrariesAsync() || !active)
            {
                return;
            }
            var storyGirlAxis = checked((uint)storyGirl);
            if (!performanceLibrary.Fashion.TryGetRoleDefaultDescriptor(
                    storyGirlAxis,
                    out var descriptor) ||
                !performanceLibrary.Fashion.TryGetVisibleHairAssembly(
                    storyGirlAxis,
                    out var hairAssembly) ||
                !performanceLibrary.Fashion.TryGetResource(
                    checked((uint)descriptor.body_selector),
                    out var bodyResource) ||
                !performanceLibrary.Fashion.TryGetResource(
                    checked((uint)descriptor.leg_selector),
                    out var legResource) ||
                !performanceLibrary.Fashion.TryGetResource(
                    checked((uint)descriptor.hair_selector),
                    out var hairResource))
            {
                SetStatus(
                    $"角色 {storyGirl} 缺少 code.bin role descriptor 资源",
                    true);
                return;
            }
            if (modelLibrary == null)
            {
                SetStatus("code.bin role descriptor 的手机模型仓库不可用", true);
                return;
            }

            var character = CharacterForStoryGirl(storyGirl);
            var clothSources = NativeClothSources(new[] { bodyResource }, legResource, storyGirlAxis);
            var assets = ResolveComponentAssets(clothSources.bodies.Concat(clothSources.lower)
                .Concat(hairResource.model_components), character.id).ToArray();
            var fixedHairAssets = ResolveComponentAssets(
                    hairAssembly.model_components,
                    character.id)
                .Where(value => value.Entry.component_role == "face")
                .ToArray();
            var requiredRoles = new HashSet<string>(
                new[] { "clothing_body", "clothing_lower", "hair" },
                StringComparer.Ordinal);
            var resolvedRoles = new HashSet<string>(
                assets.Select(value => value.Entry.component_role),
                StringComparer.Ordinal);
            var resolvedHairCount = assets.Count(value =>
                value.Entry.component_role == "hair");
            if (!requiredRoles.IsSubsetOf(resolvedRoles) ||
                resolvedHairCount != 1 ||
                fixedHairAssets.Length != 1)
            {
                SetStatus(
                    "code.bin role descriptor 的 body/leg/selector hair " +
                    "外置组件不完整: " +
                    string.Join(",", requiredRoles.Except(resolvedRoles)) +
                    $" selectorHairCount={resolvedHairCount} " +
                    $"fixedHairCount={fixedHairAssets.Length}",
                    true);
                return;
            }

            var hairState = descriptor.hair_color_rgb
                .Select(value => checked((uint)value))
                .ToArray();
            await RunLoadOperationAsync(
                $"正在按原生 mesh ID 组装 code.bin role descriptor " +
                $"({assets.Length + fixedHairAssets.Length} 个组件)",
                async (generation, token) =>
                {
                    var baseline = performanceLibrary.VariantsFor(character.id)
                        .First(value => value.selector < 0);
                    await LoadVariantCoreAsync(
                        character,
                        baseline,
                        false,
                        generation,
                        token);
                    var pending = new List<LovePlusLoadedDebugModel>();
                    try
                    {
                        var claimedHairMeshIds = new HashSet<int>();
                        HideBaselineCloth();
                        LovePlusLogicalMeshAssociationResult
                            selectorHairAssociations = null;
                        foreach (var asset in assets)
                        {
                            token.ThrowIfCancellationRequested();
                            var component = await LovePlusLoadedDebugModel.LoadAsync(
                                asset,
                                parent,
                                parent.gameObject.layer,
                                token, textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                            pending.Add(component);
                            token.ThrowIfCancellationRequested();
                            BindExternalComponent(component);
                            component.ApplyReferencePose(false);
                            if (component.Asset.Entry.component_role == "hair")
                            {
                                selectorHairAssociations =
                                    component.RegisterLogicalMeshAssociations(
                                        claimedHairMeshIds);
                            }
                            HideBaseRolesFor(
                                component.Asset.Entry.component_role,
                                component.Asset.Entry.id);
                        }
                        var fixedHair = await LovePlusLoadedDebugModel.LoadAsync(
                            fixedHairAssets[0],
                            parent,
                            parent.gameObject.layer,
                            token, textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                        pending.Add(fixedHair);
                        token.ThrowIfCancellationRequested();
                        loaded.BindSkinnedComponent(fixedHair.Container);
                        fixedHair.ApplyReferencePose(false);
                        if (hairAssembly.fixed_role_auxiliary != null)
                            await ApplyNativeAuxiliaryAsync(fixedHair,
                                hairAssembly.fixed_role_auxiliary.physical_package, token);
                        var fixedHairAssociations =
                            fixedHair.RegisterLogicalMeshAssociations(
                                claimedHairMeshIds);
                        HideBaseRolesFor(
                            fixedHair.Asset.Entry.component_role,
                            fixedHair.Asset.Entry.id);
                        if (selectorHairAssociations == null)
                        {
                            throw new InvalidDataException(
                                "原生 slot0 发型没有可注册的 mesh");
                        }
                        //The common5bde04 publication uses the actual slot0
                        //BONE even on this default-descriptor route.
                        await ApplySlotZeroControllerAsync(pending.Single(component =>
                            component.Asset.Entry.component_role == "hair"), pending, token);
                        fashionComponents.AddRange(pending);
                        pending.Clear();
                        SyncHeadMaterialAnimations();
                        publishedClothSources = clothSources;
                        bodyReplacesHands = LovePlusNativeAssemblyPolicy.ReplacesHands(bodyResource.resource_id);
                        RecordAndApplyFashionMaterialState(selectedGirl, hairState, 0u, null, 0);
                        currentVariantId =
                            $"role-default:{character.id}:" +
                            $"{descriptor.body_selector}/" +
                            $"{descriptor.leg_selector}/" +
                            $"{descriptor.hair_selector}/" +
                            $"native-slot3-{hairAssembly.physical_package}";
                        SetStatus(
                            "code.bin role descriptor 已应用: " +
                            $"body={descriptor.body_selector} " +
                            $"leg={descriptor.leg_selector} " +
                            $"hair={descriptor.hair_selector}; " +
                            "原生 slot3=" +
                            $"{string.Join("/", hairAssembly.model_bases)} " +
                            $"重复 draw 保留且 association=0: " +
                            $"{string.Join(",", fixedHairAssociations.AssociationZeroIds)}; " +
                            $"新增注册=" +
                            $"{string.Join(",", fixedHairAssociations.RegisteredIds)}; " +
                            "原版默认 render state 尚未完全移植");
                    }
                    finally
                    {
                        foreach (var component in pending)
                        {
                            component.Dispose();
                        }
                    }
                });
        }

        public Task ApplyFashionStateAsync(LovePlusCommittedFashionState state)
        {
            // Script-owned selection changes synchronously, even when its
            // resources are prepared at the next update boundary.
            if (state != null)
                motionVariantByGirl[checked((int)state.StoryGirlAxis)] = LovePlusNativeMotionCatalog.VariantForClothing(state);
            return SerializeAppearanceAsync(() => ApplyFashionStateCoreAsync(state), state?.StoryGirlAxis, true);
        }

        private async Task ApplyFashionStateCoreAsync(
            LovePlusCommittedFashionState state)
        {
            ThrowIfDisposed();
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            active = true;
            selectedGirl = checked((int)state.StoryGirlAxis);
            motionVariantByGirl[selectedGirl] = LovePlusNativeMotionCatalog.VariantForClothing(state);
            var lifetime = lifetimeGeneration;
            if (!await EnsureLibrariesAsync() || !active || lifetime != lifetimeGeneration)
            {
                return;
            }
            ReplaceItems(state.ActiveItems);
            mp3Equip[selectedGirl] = state.Mp3Equip;
            var deferFinalizeToHair = WillRunHairLoadOperation(state.HairResolution);
            await ApplyCommittedFashionComponentsAsync(state, deferFinalizeToHair);
            if (lifetime != lifetimeGeneration || !active || loaded == null)
            {
                return;
            }
            await ApplyHairAsync(state.HairResolution, state.GeneratedItems);
            if (lifetime != lifetimeGeneration || !active || loaded == null)
            {
                return;
            }
            ApplyHairGrowth(state.HairVariant);
            motionRegions?.RetireItemPoses();
            motionRegions?.ApplyFashionItems((int)state.StoryGirlAxis,
                LovePlusNativeAssemblyPolicy.FilterItems(state.NativeActiveItemOrder));
            RecordAndApplyFashionMaterialState(
                selectedGirl,
                state.HairColor,
                state.SuntanMode,
                state.SuntanStrength,
                state.ColorKind);
            publishedClothSources = NativeClothSources(state);
            // 0x5bb5dc tests the base body, not the outer layer. The coat
            // branch bypasses that test; item replacements still apply.
            var hasCoat = state.ClothResolutions.Any(value => value.Record.family == "cloth" && value.Record.type == 3);
            var baseBody = state.ClothResolutions.LastOrDefault(value =>
                value.Record.family == "cloth" && value.Record.type != 2 && value.Record.type != 3);
            bodyReplacesHands = !hasCoat && baseBody != null &&
                LovePlusNativeAssemblyPolicy.ReplacesHands(baseBody.Resource.resource_id);
            var deferredEquipment = new List<string>();
            if (state.Mp3Equip != 0)
            {
                deferredEquipment.Add($"MP3={state.Mp3Equip}");
            }
            if (state.CoatEquip != 0)
            {
                deferredEquipment.Add($"coat={state.CoatEquip}");
            }
            if (state.OuterEquip != 0)
            {
                deferredEquipment.Add($"outer={state.OuterEquip}");
            }
            if (deferredEquipment.Count != 0)
            {
                SetStatus(
                    status + "  装备状态 " +
                    string.Join("/", deferredEquipment));
            }
        }

        private bool WillRunHairLoadOperation(LovePlusFashionResolution resolution)
        {
            if (performanceLibrary?.Fashion == null) return false;
            if (resolution == null)
            {
                return performanceLibrary.Fashion.TryGetVisibleHairAssembly(
                           checked((uint)selectedGirl), out var baselineAssembly) &&
                       baselineAssembly.fixed_role_auxiliary != null;
            }
            var character = CharacterForStoryGirl(selectedGirl);
            return ResolveHairAsset(resolution, character.id) != null &&
                   ResolveFixedHairAsset(checked((uint)selectedGirl), character.id) != null;
        }

        private async Task ApplyCommittedFashionComponentsAsync(
            LovePlusCommittedFashionState state,
            bool deferPostLoadFinalize = false)
        {
            if (performanceLibrary?.Fashion == null)
            {
                return;
            }
            var character = CharacterForStoryGirl(selectedGirl);
            var clothResolutions = state.ClothResolutions
                .Where(value => value != null)
                .ToArray();
            // External models use the native descriptor plan. A prebuilt selector
            // GLB may contain historical guessed geometry and is not authoritative.
            var assets = modelLibrary == null
                ? Array.Empty<ComponentRequest>()
                : ResolveNativeClothAssets(state, character.id)
                    .GroupBy(value => value.Entry.id, StringComparer.Ordinal)
                    .Select(value => value.First())
                    .Select(asset => new ComponentRequest
                    {
                        Asset = asset,
                        HostBoneSlot = ResolveCompositionHostBoneSlot(
                            clothResolutions.FirstOrDefault(value =>
                                value.DemoVariant?.external_component_ids?.Contains(
                                    asset.Entry.id, StringComparer.Ordinal) == true), asset)
                    })
                    .Concat(ResolveItemRequests(state.NativeActiveItemOrder,
                        checked((int)state.StoryGirlAxis)))
                    .ToArray();
            var unresolved = clothResolutions
                .Where(value =>
                    (modelLibrary == null ||
                     !ResolveClothAssets(value, character.id).Any()) &&
                    !(value.Resource.model_components.Length > 0 &&
                      value.Resource.model_components.All(path =>
                          LovePlusNativeLighting.IsEmptyCompositeModel(ModelIdFromComponentPath(path)))))
                .Select(value => $"0x{value.Selector:x}:v{value.Variant}")
                .ToArray();

            await RunLoadOperationAsync(
                $"正在按四槽状态组装衣装 ({assets.Length} 个组件)",
                async (generation, token) =>
                {
                    var baseline = performanceLibrary.VariantsFor(character.id)
                            .First(value => value.selector < 0);
                    await LoadVariantCoreAsync(
                        character,
                        baseline,
                        false,
                        generation,
                        token);
                    if (assets.Length == 0)
                    {
                        currentVariantId =
                            $"fsp:{character.id}:native-state-only";
                        SetStatus(
                            "衣装状态已保留，但原生描述符对应的外部模型不可用: " +
                            string.Join(",", unresolved),
                            true);
                        return;
                    }
                    var pending = new List<LovePlusLoadedDebugModel>();
                    try
                    {
                        HideBaselineCloth();
                        await LovePlusOrderedReadAhead.RunAsync(assets, request => request.Asset.ReadModelBytes(),
                            async (request, modelBytes) =>
                        {
                            var asset = request.Asset;
                            token.ThrowIfCancellationRequested();
                            var component = await LovePlusLoadedDebugModel.LoadAsync(
                                asset,
                                parent,
                                parent.gameObject.layer,
                                token, textureLibrary: textureLibrary, activateWhenReady: false,
                                preparedModelBytes: modelBytes, modelCache: componentCache, textureCache: originalTextureCache,
                                productionMode: true);
                            pending.Add(component);
                            if (generation != loadGeneration ||
                                token.IsCancellationRequested ||
                                !active || loaded == null)
                            {
                                throw new OperationCanceledException(token);
                            }
                            BindExternalComponent(component, request.HostBoneSlot);
                            component.ApplyReferencePose(false);
                            if (request.IsItem)
                            {
                                AttachItemMotion(component, request.Selector);
                                // 0x5bdfd8 (0x097f / 729) and 0x5be040 (0x1696 / 730) initialize
                                // special travel photography aura/veil props hidden ([slot+0xf0]=0).
                                if (LovePlusNativeSpecialItem.Contains(request.Selector))
                                    foreach (var renderer in component.Renderers)
                                        if (renderer != null) component.SetRendererVisible(renderer, false);
                            }
                            await ApplyFashionTexturesAsync(
                                component, clothResolutions, token);
                            if (request.IsItem && request.AuxiliaryPackage >= 0)
                            {
                                await ApplyNativeAuxiliaryAsync(component,
                                    request.AuxiliaryPackage, token);
                                if (LovePlusPresentBoxRules.IsBoxSelector(request.Selector))
                                    currentPresentBoxAuxiliaryPackage = request.AuxiliaryPackage;
                            }
                            HideBaseRolesFor(
                                component.Asset.Entry.component_role,
                                component.Asset.Entry.id,
                                request.IsItem);
                        }, token);
                        for (var index = 0; index < pending.Count; index++)
                            if (assets[index].IsItem) itemComponents.Add(pending[index], assets[index]);
                        fashionComponents.AddRange(pending);
                        pending.Clear();
                        ApplyPendingPresentBoxVisibility();
                        ApplyPendingCharacterItemVisibility();
                        currentVariantId =
                            $"fsp:{character.id}:0x{state.Resolution.Selector:x}:" +
                            $"v{state.Resolution.Variant}";
                        SetStatus(
                            "衣装已按原生四槽状态组装: " +
                            string.Join(
                                " + ",
                                assets.Select(value => value.Asset.Entry.id)) +
                            (unresolved.Length == 0
                                ? string.Empty
                                : "；原生资源不可用 " +
                                  string.Join(",", unresolved)),
                            unresolved.Length != 0);
                    }
                    finally
                    {
                        foreach (var component in pending)
                        {
                            component.Dispose();
                        }
                    }
                }, deferPostLoadFinalize);
        }

        private LovePlusPerformanceVisualVariantEntry FindPrebuiltClothVariant(
            LovePlusCommittedFashionState state,
            string characterId)
        {
            if (state?.Resolution?.DemoVariant == null ||
                state.Resolution.DemoVariant.external_component_ids == null ||
                state.Resolution.DemoVariant.external_component_ids.Length != 0 ||
                (modelLibrary != null &&
                 ResolveClothAssets(state.Resolution, characterId).Any()))
            {
                return null;
            }
            var activeItems = new HashSet<uint>(state.ActiveItems);
            return performanceLibrary.VariantsFor(characterId)
                .FirstOrDefault(value =>
                    value.selector == checked((int)state.Resolution.Selector) &&
                    value.variant == checked((int)state.Resolution.Variant) &&
                    (value.required_item_selectors ?? Array.Empty<int>())
                        .All(item => item >= 0 &&
                            activeItems.Contains(checked((uint)item))) &&
                    (value.required_mp3_equip < 0 ||
                     value.required_mp3_equip == checked((int)state.Mp3Equip)));
        }

        private async Task ApplyFashionTexturesAsync(
            LovePlusLoadedDebugModel component,
            IEnumerable<LovePlusFashionResolution> resolutions,
            CancellationToken token)
        {
            var selected = new Dictionary<string, LovePlusFashionTextureOverrideData>(StringComparer.Ordinal);
            var resolved = resolutions.ToArray();
            var activeLeg = resolved.FirstOrDefault(value => value.Record.family == "leg");
            foreach (var resolution in resolved)
            {
                // Main and linked resource establish the default appearance;
                // the explicit variant auxiliary package overrides that selection.
                var linkedLeg = activeLeg == null ||
                    (activeLeg.Selector == resolution.Record.linked_leg_selector && activeLeg.Variant == 0)
                    ? resolution.LinkedLegResource : null;
                foreach (var resource in new[]
                         { resolution.Resource, linkedLeg, resolution.VariantAuxResource })
                {
                    var nativeChanges = resource == null ? Array.Empty<LovePlusFashionTextureOverrideData>() :
                        LovePlusNativeMaterialState.TextureChanges(resource.physical_package);
                    foreach (var texture in nativeChanges.Count > 0 ? nativeChanges :
                             resource?.texture_overrides ?? Array.Empty<LovePlusFashionTextureOverrideData>())
                    {
                        if (component.HasTexture(texture)) selected[texture.name] = texture;
                    }
                }
            }
            if (selected.Count == 0) return;
            if (textureLibrary == null)
            {
                var root = LovePlusExternalContentRoot.DefaultPath;
                textureLibrary = await Task.Run(() => LovePlusFashionTextureLibrary.AcquireShared(root), token);
            }
            var overrides = selected.Values.ToArray();
            var mipChains = await Task.Run(() =>
            {
                var results = new byte[overrides.Length][][];
                for (var i = 0; i < overrides.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    results[i] = textureLibrary.ReadMipChain(overrides[i]);
                }
                return results;
            }, token);
            token.ThrowIfCancellationRequested();
            for (var i = 0; i < overrides.Length; i++)
            {
                var texture = overrides[i];
                if (component.ApplyNamedTextureOverride(texture, mipChains[i]) > 0)
                {
                    if (!appliedFashionTexturePaths.Contains(texture.path))
                        appliedFashionTexturePaths.Add(texture.path);
                }
            }
        }

        private async Task ApplyNativeAuxiliaryAsync(
            LovePlusLoadedDebugModel component, int physicalPackage, CancellationToken token)
        {
            await ApplyNativeAuxiliaryAsync(component.HasTexture,
                component.ApplyNamedTextureOverride, physicalPackage, token);
        }

        private async Task ApplyNativeAuxiliaryAsync(
            Func<LovePlusFashionTextureOverrideData, bool> hasTexture,
            Func<LovePlusFashionTextureOverrideData, byte[][], int> applyTexture,
            int physicalPackage, CancellationToken token)
        {
            var applicable = LovePlusNativeMaterialState.TextureChanges(physicalPackage)
                .Where(hasTexture)
                .ToArray();
            if (applicable.Length == 0) return;
            if (textureLibrary == null)
            {
                var root = LovePlusExternalContentRoot.DefaultPath;
                textureLibrary = await Task.Run(() => LovePlusFashionTextureLibrary.AcquireShared(root), token);
            }
            var mipChains = await Task.Run(() =>
            {
                var results = new byte[applicable.Length][][];
                for (var i = 0; i < applicable.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    results[i] = textureLibrary.ReadMipChain(applicable[i]);
                }
                return results;
            }, token);
            token.ThrowIfCancellationRequested();
            for (var i = 0; i < applicable.Length; i++)
            {
                var texture = applicable[i];
                if (applyTexture(texture, mipChains[i]) > 0 &&
                    !appliedFashionTexturePaths.Contains(texture.path))
                    appliedFashionTexturePaths.Add(texture.path);
            }
        }

        public Task ApplyAppearanceStateAsync(LovePlusFashionAppearanceState state) =>
            SerializeAppearanceAsync(() => ApplyAppearanceStateCoreAsync(state), state?.StoryGirlAxis);

        private async Task ApplyAppearanceStateCoreAsync(
            LovePlusFashionAppearanceState state)
        {
            ThrowIfDisposed();
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            var lifetime = lifetimeGeneration;
            var storyGirl = checked((int)state.StoryGirlAxis);
            var needsBaseline = !active || loaded == null ||
                loaded.Asset.Character.story_girl_axis != storyGirl;
            active = true;
            if (needsBaseline)
            {
                await SelectGirlAsync(storyGirl);
            }
            if (lifetime != lifetimeGeneration || !active || loaded == null)
            {
                return;
            }
            selectedGirl = storyGirl;
            await ApplyHairAsync(state.HairResolution, state.GeneratedItems);
            if (lifetime != lifetimeGeneration || !active || loaded == null)
            {
                return;
            }
            ApplyHairGrowth(state.HairVariant);
            RecordAndApplyFashionMaterialState(
                selectedGirl,
                state.HairColor,
                state.SuntanMode,
                state.SuntanStrength,
                state.ColorKind);
        }

        private void RecordAndApplyFashionMaterialState(
            int storyGirl,
            IReadOnlyList<uint> hairColor,
            uint suntanMode,
            uint? suntanStrength,
            byte colorKind)
        {
            if (storyGirl >= 0 && storyGirl < materialStateByGirl.Length &&
                hairColor != null && hairColor.Count == 3)
            {
                materialStateByGirl[storyGirl] = new CachedMaterialState
                {
                    HasValue = true,
                    HairColor = new[] { hairColor[0], hairColor[1], hairColor[2] },
                    SuntanMode = suntanMode,
                    SuntanStrength = suntanStrength,
                    ColorKind = colorKind
                };
            }
            if (loaded != null)
            {
                LovePlusDemoBootstrap.ApplyFashionMaterialState(
                    loaded.Container,
                    hairColor,
                    suntanMode,
                    suntanStrength,
                    colorKind);
            }
            foreach (var component in fashionComponents)
            {
                LovePlusDemoBootstrap.ApplyFashionMaterialState(
                    component.Container,
                    hairColor,
                    suntanMode,
                    suntanStrength,
                    colorKind);
            }
        }

        private void ReapplyCachedFashionMaterialState(int storyGirl, bool includeLoaded)
        {
            if (storyGirl < 0 || storyGirl >= materialStateByGirl.Length)
            {
                return;
            }
            var cached = materialStateByGirl[storyGirl];
            if (!cached.HasValue || cached.HairColor == null || cached.HairColor.Length != 3)
            {
                return;
            }
            if (includeLoaded && loaded != null)
            {
                LovePlusDemoBootstrap.ApplyFashionMaterialState(
                    loaded.Container,
                    cached.HairColor,
                    cached.SuntanMode,
                    cached.SuntanStrength,
                    cached.ColorKind);
            }
            foreach (var component in fashionComponents)
            {
                LovePlusDemoBootstrap.ApplyFashionMaterialState(
                    component.Container,
                    cached.HairColor,
                    cached.SuntanMode,
                    cached.SuntanStrength,
                    cached.ColorKind);
            }
        }

        public Task ApplyItemStateAsync(LovePlusFashionItemVisualState state) =>
            SerializeAppearanceAsync(() => ApplyItemStateCoreAsync(state), state?.StoryGirlAxis);

        private async Task ApplyItemStateCoreAsync(
            LovePlusFashionItemVisualState state)
        {
            ThrowIfDisposed();
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            active = true;
            selectedGirl = checked((int)state.StoryGirlAxis);
            ReplaceItems(state.ActiveItems);
            var switchedGirl = loaded == null || loaded.Asset.Character.story_girl_axis != selectedGirl;
            if (switchedGirl)
                await SelectGirlAsync(selectedGirl);
            if (!active || performanceLibrary == null ||
                modelLibrary == null || loaded == null)
            {
                return;
            }
            var assets = ResolveItemRequests(state.ActiveItems
                .Where(value => !state.HandledByClothSelectors.Contains(value)), selectedGirl).ToArray();
            motionRegions?.RetireItemPoses();
            motionRegions?.ApplyFashionItems((int)state.StoryGirlAxis,
                LovePlusNativeAssemblyPolicy.FilterItems(state.ActiveItems));
            await ApplyExternalComponentsAsync(
                assets,
                "正在从手机模型仓库应用 item",
                "item 已从手机模型仓库应用");
            if (!active || loaded == null)
            {
                return;
            }
            var reloadedHair = false;
            if (currentHairResolution != null)
            {
                var nextHairAux = LovePlusNativeHairAuxiliary.TryResolvePackage(
                    currentHairResolution.Selector, state.GeneratedItems, out var resolvedHairAux)
                    ? resolvedHairAux
                    : -1;
                if (nextHairAux != currentHairAuxiliaryPackage)
                {
                    await ApplyHairAsync(currentHairResolution, state.GeneratedItems);
                    reloadedHair = true;
                }
            }
            if (!active || loaded == null)
            {
                return;
            }
            ReapplyCachedFashionMaterialState(selectedGirl, includeLoaded: switchedGirl || reloadedHair);
        }

        private async Task ApplyHairAsync(
            LovePlusFashionResolution resolution,
            IEnumerable<uint> generatedItems = null)
        {
            if (resolution == null)
            {
                currentHairResolution = null;
                currentHairAuxiliaryPackage = -1;
                // Native slot 3 and its auxiliary are independent of the slot 0
                // hair selector. A retained baseline face needs tex_change too.
                if (loaded != null && performanceLibrary.Fashion.TryGetVisibleHairAssembly(
                        checked((uint)selectedGirl), out var baselineAssembly) &&
                    baselineAssembly.fixed_role_auxiliary != null)
                    await RunLoadOperationAsync("正在应用原生脸部辅助资源",
                        async (generation, token) => await ApplyNativeAuxiliaryAsync(
                            loaded.HasTexture, loaded.ApplyNamedTextureOverride,
                            baselineAssembly.fixed_role_auxiliary.physical_package, token));
                return;
            }
            var hairAuxiliaryPackage = LovePlusNativeHairAuxiliary.TryResolvePackage(
                resolution.Selector, generatedItems, out var resolvedHairAux)
                ? resolvedHairAux
                : -1;
            var character = CharacterForStoryGirl(selectedGirl);
            var asset = ResolveHairAsset(resolution, character.id);
            var fixedAsset = ResolveFixedHairAsset(
                checked((uint)selectedGirl),
                character.id);
            if (asset == null || fixedAsset == null)
            {
                SetStatus(
                    $"发型 0x{resolution.Selector:x} 已由 FSP 解析，" +
                    "但手机模型仓库中没有完整的 primary/fixed hair 组件",
                    true);
                return;
            }

            await RunLoadOperationAsync(
                $"正在加载发型 0x{resolution.Selector:x} ({asset.Entry.id})",
                async (generation, token) =>
                {
                    var primary = await LovePlusLoadedDebugModel.LoadAsync(
                        asset, parent, parent.gameObject.layer, token,
                        textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                    LovePlusLoadedDebugModel fixedHair = null;
                    try
                    {
                        fixedHair = await LovePlusLoadedDebugModel.LoadAsync(
                            fixedAsset, parent, parent.gameObject.layer, token,
                            textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                        if (generation != loadGeneration ||
                            token.IsCancellationRequested ||
                            !active ||
                            loaded == null)
                        {
                            throw new OperationCanceledException(token);
                        }
                        var claimedHairMeshIds = new HashSet<int>();
                        primary.ApplyReferencePose(false);
                        primary.RegisterLogicalMeshAssociations(
                            claimedHairMeshIds);
                        fixedHair.ApplyReferencePose(false);
                        await ApplyFashionTexturesAsync(primary, new[] { resolution }, token);
                        if (hairAuxiliaryPackage >= 0)
                            await ApplyNativeAuxiliaryAsync(primary, hairAuxiliaryPackage, token);
                        if (performanceLibrary.Fashion.TryGetVisibleHairAssembly(
                                checked((uint)selectedGirl), out var fixedAssembly) &&
                            fixedAssembly.fixed_role_auxiliary != null)
                            await ApplyNativeAuxiliaryAsync(fixedHair,
                                fixedAssembly.fixed_role_auxiliary.physical_package, token);
                        fixedHair.RegisterLogicalMeshAssociations(
                            claimedHairMeshIds);
                        await ApplySlotZeroControllerAsync(primary,
                            fashionComponents.Where(component =>
                                component.Asset.Entry.component_role != "hair" &&
                                component.Asset.Entry.component_role != "face" &&
                                (!itemComponents.TryGetValue(component, out var request) || request.HostBoneSlot < 0))
                            .Append(primary).Append(fixedHair), token);
                        RemoveFashionComponentsForRole("hair");
                        RemoveFashionComponentsForRole("face");
                        HideBaseRolesFor("hair");
                        HideBaseRolesFor("face");
                        fashionComponents.Add(primary);
                        fashionComponents.Add(fixedHair);
                        SyncHeadMaterialAnimations();
                        currentHairResolution = resolution;
                        currentHairAuxiliaryPackage = hairAuxiliaryPackage;
                        ApplyHairGrowth(currentHairVariant);
                        primary = null;
                        fixedHair = null;
                        currentVariantId +=
                            $":hair-0x{resolution.Selector:x}";
                        SetStatus(
                            $"发型已从手机模型仓库应用: " +
                            $"0x{resolution.Selector:x} {asset.Entry.id} + " +
                            fixedAsset.Entry.id);
                    }
                    finally
                    {
                        primary?.Dispose();
                        fixedHair?.Dispose();
                    }
                });
        }

        private void ApplyHairGrowth(uint hairVariant)
        {
            currentHairVariant = hairVariant;
            if (loaded?.Container == null) return;
            var matrices = LovePlusNativeBoneMatrices.Bind(loaded.Container);
            var physics = loaded.Container.GetComponent<LovePlusNativePhysicsController>();
            var factor = LovePlusNativeHairGrowth.GrowthFactor(hairVariant);
            if (factor <= 0f)
            {
                matrices.ClearHairGrowth();
                physics?.RefreshHairGrowthRestLengths();
                return;
            }
            var hairModelKey = fashionComponents.FirstOrDefault(component =>
                component?.Asset?.Entry?.component_role == "hair")?.Asset.Entry.id;
            if (string.IsNullOrEmpty(hairModelKey) && currentHairResolution?.Resource?.model_components?.Length > 0)
                hairModelKey = ModelIdFromComponentPath(currentHairResolution.Resource.model_components[0]);
            if (string.IsNullOrEmpty(hairModelKey))
                BaselineModelIdentities().TryGetValue("hair", out hairModelKey);
            if (!LovePlusNativeHairGrowth.TryGetEntries(hairModelKey, out var entries) || entries == null || entries.Length == 0)
            {
                matrices.ClearHairGrowth();
                physics?.RefreshHairGrowthRestLengths();
                return;
            }
            var hostBones = loaded.Container.GetComponent<LovePlusModelIdentity>()?.BoneTransforms();
            if (hostBones == null || hostBones.Count == 0)
            {
                matrices.ClearHairGrowth();
                physics?.RefreshHairGrowthRestLengths();
                return;
            }
            var offsets = new Dictionary<Transform, Vector3>(entries.Length);
            foreach (var entry in entries)
            {
                if (hostBones.TryGetValue(entry.BoneId, out var bone) && bone != null)
                    offsets[bone] = new Vector3(entry.X * factor, entry.Y * factor, entry.Z * factor);
            }
            matrices.SetHairGrowth(offsets);
            physics?.RefreshHairGrowthRestLengths();
        }

        private async Task ApplySlotZeroControllerAsync(LovePlusLoadedDebugModel primary,
            IEnumerable<LovePlusLoadedDebugModel> components, CancellationToken token)
        {
            BaselineModelIdentities().TryGetValue("hands", out var handId);
            var baselineHands = modelLibrary.Find(handId);
            using var handSource = baselineHands?.IsAvailable == true
                ? await componentCache.AcquireAsync(baselineHands, token)
                : null;
            token.ThrowIfCancellationRequested();
            SuspendControllerMotion(releaseRegionResources: false);
            motionRegions?.InvalidateControllerBindings();
            var containers = components.Select(component => component.Container).ToArray();
            loaded.SetSlotZeroController(primary, containers, handSource?.Identity);
            foreach (var container in containers)
                container.GetComponent<LovePlusNativeFaceColorController>()?.UseState(gazeState);
        }

        public static bool RequiresEmbeddedSlotComposition(
            LovePlusCommittedFashionState state) =>
            state != null &&
            state.HairResolution == null &&
            state.Resolution != null &&
            RequiresEmbeddedSlotComposition(state.Resolution);

        public static bool RequiresEmbeddedSlotComposition(
            LovePlusFashionResolution resolution) =>
            resolution?.DemoVariant?.external_component_ids != null &&
            resolution.DemoVariant.external_component_ids.Length > 0;

        public async Task ApplyClothAsync(
            uint selector,
            uint variant)
        {
            ThrowIfDisposed();
            if (!active || !await EnsureLibrariesAsync() || !active)
            {
                return;
            }
            var character = CharacterForStoryGirl(selectedGirl);
            if (!performanceLibrary.Fashion.TryResolveVisibleCloth(
                    character.character_axis,
                    selector,
                    variant,
                    out var resolution))
            {
                SetStatus(
                    $"衣装 0x{selector:x} 在 {character.display_name} 轴上没有 FSP 记录",
                    true);
                return;
            }

            var assets = modelLibrary == null
                ? Array.Empty<LovePlusModelDebugAsset>()
                : ResolveClothAssets(resolution, character.id).ToArray();
            if (assets.Length == 0)
            {
                SetStatus(
                    modelLibrary == null
                        ? $"衣装 0x{selector:x} 的手机模型仓库不可用"
                        : $"衣装 0x{selector:x} 有 FSP 记录，但未找到可验证的手机模型组件",
                    true);
                return;
            }

            await RunLoadOperationAsync(
                $"正在组装衣装 0x{selector:x} ({assets.Length} 个组件)",
                async (generation, token) =>
                {
                    var baseline = performanceLibrary.VariantsFor(character.id)
                        .First(value => value.selector < 0);
                    await LoadVariantCoreAsync(
                        character,
                        baseline,
                        false,
                        generation,
                        token);
                    var pending = new List<LovePlusLoadedDebugModel>();
                    try
                    {
                        // The direct model-test route uses the same descriptor
                        // capacity/default-lower rules as a committed outfit.
                        // A leg-only preview retains this loaded baseline body.
                        var baselineBody = BaselineModelIdentities()["body"];
                        var bodyResource = resolution.Record.family == "cloth"
                            ? resolution.Resource
                            : performanceLibrary.Fashion.resources.Single(value =>
                                value.model_components.Any(source => ModelIdFromComponentPath(source) == baselineBody));
                        var sources = NativeClothSources(new[] { bodyResource },
                            resolution.Record.family == "leg" ? resolution.Resource : resolution.LinkedLegResource,
                            checked((uint)selectedGirl));
                        assets = ResolveComponentAssets(sources.bodies.Concat(sources.lower), character.id).ToArray();
                        HideBaselineCloth();
                        foreach (var asset in assets)
                        {
                            token.ThrowIfCancellationRequested();
                            var component = await LovePlusLoadedDebugModel.LoadAsync(
                                asset,
                                parent,
                                parent.gameObject.layer,
                                token, textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                            pending.Add(component);
                            BindExternalComponent(
                                component,
                                ResolveCompositionHostBoneSlot(
                                    resolution,
                                    asset));
                            component.ApplyReferencePose(false);
                            await ApplyFashionTexturesAsync(component, new[] { resolution }, token);
                            HideBaseRolesFor(
                                component.Asset.Entry.component_role,
                                component.Asset.Entry.id);
                        }
                        fashionComponents.AddRange(pending);
                        pending.Clear();
                        publishedClothSources = sources;
                        bodyReplacesHands = resolution.Record.type != 3 &&
                            LovePlusNativeAssemblyPolicy.ReplacesHands(bodyResource.resource_id);
                        currentVariantId =
                            $"fsp:{character.id}:0x{selector:x}:v{variant}";
                        SetStatus(
                            $"衣装已从手机模型仓库组装: 0x{selector:x}  " +
                            string.Join(
                                " + ",
                                assets.Select(value => value.Entry.id)));
                    }
                    finally
                    {
                        foreach (var component in pending)
                        {
                            component.Dispose();
                        }
                    }
                });
        }

        public void ReplaceItems(IEnumerable<uint> selectors)
        {
            ThrowIfDisposed();
            var items = equippedItems[selectedGirl];
            items.Clear();
            foreach (var selector in selectors ?? Array.Empty<uint>())
            {
                items.Add(selector);
            }
            NotifyChanged();
        }

        public void AddItem(uint selector)
        {
            ThrowIfDisposed();
            equippedItems[selectedGirl].Add(selector);
            SetStatus($"item 0x{selector:x} 已加入角色装配状态");
            _ = ReloadAccessoryStateIfNeededAsync();
        }

        public void RemoveItem(uint selector)
        {
            ThrowIfDisposed();
            equippedItems[selectedGirl].Remove(selector);
            SetStatus($"item 0x{selector:x} 已从角色装配状态移除");
            _ = ReloadAccessoryStateIfNeededAsync();
        }

        public void ClearItems()
        {
            ThrowIfDisposed();
            equippedItems[selectedGirl].Clear();
            SetStatus("当前角色 item 装配状态已清空");
            _ = ReloadAccessoryStateIfNeededAsync();
        }

        public void SetMp3Equip(uint equip)
        {
            ThrowIfDisposed();
            mp3Equip[selectedGirl] = equip & 0xffu;
            SetStatus($"MP3 装配状态={mp3Equip[selectedGirl]}");
            _ = ReloadAccessoryStateIfNeededAsync();
        }

        public bool CanResolveItemAsset(uint selector, int storyGirl)
        {
            if (performanceLibrary == null || modelLibrary == null)
            {
                return false;
            }
            return TryGetItemRecord(selector, out var record) &&
                record != null &&
                ResolveItemAssets(selector, storyGirl).Any();
        }

        public string DescribeItem(uint selector, int storyGirl)
        {
            if (performanceLibrary == null)
            {
                return "外部资源尚未就绪";
            }
            if (!TryGetItemRecord(selector, out var record))
            {
                return "item FSP 记录缺失";
            }
            if (modelLibrary == null)
            {
                return "item FSP 有效 / 手机模型仓库不可用";
            }
            var assets = ResolveItemAssets(selector, storyGirl)
                .Take(4)
                .Select(value => value.Entry.id)
                .ToArray();
            return assets.Length == 0
                ? "item FSP 有效 / 当前角色无配件模型候选"
                : "手机配件候选 " + string.Join(" + ", assets);
        }

        public void SetVisible(bool value)
        {
            visible = value;
            foreach (var visual in publishedVisuals.Values)
                if (visual != null) visual.SetActive(value && !appearanceAwaitingFirstMotion);
            // An `on` request is not permission to render a partially imported
            // GLB (or briefly replace it with the embedded base avatar).
            SetFallbackVisible(value && !active);
            NotifyChanged();
        }

        /// <summary>
        /// Gates script `33 on` visibility (0x3ebb1c -> 0x230e24 -> 0x1fc33c, +0x1cf = 1):
        /// when no body pose is active (initial spawn or post-`off` re-entry), keep the model
        /// hidden until the following `50 motion` starts and samples its first frame.
        /// </summary>
        public void BeginScriptFirstMotionGate()
        {
            if (disposed) return;
            awaitingScriptFirstMotion = true;
            if (HasPendingFirstPose)
            {
                appearanceAwaitingFirstMotion = true;
                foreach (var visual in publishedVisuals.Values)
                    if (visual != null) visual.SetActive(false);
                if (loaded?.Container != null) loaded.Container.SetActive(false);
                foreach (var component in fashionComponents)
                    if (component?.Container != null) component.Container.SetActive(false);
            }
        }

        /// <summary>
        /// Retires the displayed script actor on `34 off` (0x3ec0a0 -> 0x230e94 -> 0x1fc468 -> 0x1fdd30).
        /// Preserves cached Unity models/components for fast re-entry while clearing the previous body
        /// motion, queued motions/faces, and item poses so the next `33 on` cannot flash the retired
        /// pose or bind pose before the next `50 motion` starts.
        /// </summary>
        public void RetireScriptActor()
        {
            if (disposed) return;
            awaitingScriptFirstMotion = true;
            appearanceAwaitingFirstMotion = true;
            visible = false;
            foreach (var visual in publishedVisuals.Values)
                if (visual != null) visual.SetActive(false);
            if (loaded?.Container != null) loaded.Container.SetActive(false);
            foreach (var component in fashionComponents)
                if (component?.Container != null) component.Container.SetActive(false);
            SetFallbackVisible(false);
            pendingPresentBoxVisible = null;
            currentPresentBoxAuxiliaryPackage = -1;
            PresentBoxVisibilityChanged?.Invoke(false);
            gazeState.Blink.HoldClosed = false;
            motionRegions?.RetireItemPoses();
            CancelMotionTransition();
            ResetPackedMotionPlayback(restorePresentation: true);
            loaded?.Presentation?.ClearBodyMotion();
            loaded?.Container?.GetComponent<LovePlusNativePhysicsController>()?.OnBodyMotionStarted(0);
            motionQueue.Cancel();
            delayedMotion = null;
            motionDelayRemainingSeconds = 0f;
            boundMotion = null;
            suspendedMotion = null;
            suspendedOwner = null;
            suspendedPhaseTimes = null;
            suspendedPreviousResources = null;
            suspendedCharacter = null;
            motionNeedsRebind = false;
            applyQueuedFaceOnRebind = false;
            returningToStandby = false;
            bodyOwner = null;
            bodyTarget = null;
            currentMotion = string.Empty;
            currentMotionElapsedSeconds = 0f;
            motionManager = new LovePlusNativeMotionManagerState();
            faceCommands = new LovePlusNativeFaceCommandState();
            NotifyChanged();
        }

        public void ApplyFace(uint selector, bool queued) => ApplyFace(new LovePlusFaceCommand(selector, queued));

        public void ApplyFace(LovePlusFaceCommand command)
        {
            ThrowIfDisposed();
            // A retained outgoing visual is not the pending native model owner.
            // Store commands until the replacement's owner can publish them.
            ApplyFaceApplication(faceCommands.Request(command, loaded != null && !IsAppearanceLoading,
                delayedMotion != null));
            if (command.Queued && command.Selector < 64) SetStatus($"表情已排队: {command.Selector}");
        }

        private void ApplyFaceApplication(LovePlusFaceApplication? application)
        {
            if (!application.HasValue || loaded == null) return;
            var selector = application.Value.Selector;
            var missingBefore = loaded.Presentation.MissingFaceClipCount;
            loaded.Presentation.ApplyNativeFace(application.Value);
            SyncHeadMaterialAnimations(selector);
            if (loaded.Presentation.MissingFaceClipCount > missingBefore)
            {
                SetStatus($"表情 {selector} 的映射存在，但当前模型缺少面部 MOT", true);
                return;
            }
            SetStatus($"表情已应用: {selector}");
        }

        public void PlayMotion(uint selector, bool queued) =>
            PlayMotion(selector, queued, new[] { selector });

        public void PlayMotion(uint selector, bool queued, IReadOnlyList<uint> arguments) =>
            PlayMotionCore(selector, queued, arguments, false);

        public void EnqueueMotion(uint selector, IReadOnlyList<uint> arguments) =>
            PlayMotionCore(selector, true, arguments, true);

        public void PlayScriptMotion(ScenarioRuntime process, uint selector, IReadOnlyList<uint> arguments, bool force) =>
            PlayMotionCore(selector, false, arguments, false, process, force);

        private void PlayMotionCore(uint selector, bool queued, IReadOnlyList<uint> arguments, bool appendToQueue,
            ScenarioRuntime scriptProcess = null, bool force = false)
        {
            ThrowIfDisposed();
            if (!queued) returningToStandby = false;
            if (motionManager == null) motionManager = new LovePlusNativeMotionManagerState();
            if (queued && (!appendToQueue || !motionQueue.HasQueued))
                motionManager.Queue(new LovePlusMotionPlaybackRequest(selector, arguments, true, appendToQueue).PostTransitionWaitMilliseconds);
            if (loaded == null || loadCancellation != null || appearancePendingCount > 0)
            {
                if (motionQueue.Request(selector, arguments, queued, appendToQueue, scriptProcess) != null)
                {
                    // The accepted request replaces the pending start too.
                    // Otherwise a script's delayed standing motion can fire
                    // after L+ has rebound its new sitting activity.
                    delayedMotion = null;
                    motionDelayRemainingSeconds = 0f;
                    motionNeedsRebind = true;
                    applyQueuedFaceOnRebind = true;
                }
                SetStatus($"动作 0x{selector:x} 等待外部模型加载");
                return;
            }
            if (!TryGetMotionTarget(selector, out var target))
            {
                SetStatus($"动作 0x{selector:x} 在当前角色轴上没有可播放映射", true);
                return;
            }
            var request = motionQueue.Request(selector, arguments, queued, appendToQueue, scriptProcess);
            if (request == null)
            {
                SetStatus(
                    $"动作已排队: 0x{selector:x} " +
                    $"after=0x{motionQueue.CurrentSelector:x}");
                return;
            }
            ScheduleMotionRequest(request, force);
        }

        public bool HasMotionReached(uint elapsedMilliseconds) =>
            IsMotionComplete || (delayedMotion == null &&
            currentMotionElapsedSeconds * 1000f >= elapsedMilliseconds);

        private void ScheduleMotionRequest(LovePlusMotionPlaybackRequest request, bool force = false)
        {
            delayedMotion = null;
            motionDelayRemainingSeconds = 0f;
            if (request.IsQueued || returningToStandby) faceCommands.PrepareMotion(returningToStandby);
            var hasTarget = TryGetMotionTarget(request.Selector, out var target);
            if (!force && bodyOwner != null && hasTarget &&
                target.native_motion_list_index == bodyTarget?.native_motion_list_index)
            {
                // 0x1fd6ec compares resolved MotionList indices, not selectors.
                boundMotion = request;
                return;
            }
            if (hasTarget && request.ScriptProcess != null)
            {
                var gameState = request.ScriptProcess.GameState;
                motionManager ??= new LovePlusNativeMotionManagerState();
                motionManager.BindProcessRandom(bound => (int)gameState.NextRandom((uint)bound));
                motionManager.Select(request.Selector, target.native_auto_idle, force);
                gazeState.BindProcessRandom(gameState.NextRandomUnitFloat, bound => (int)gameState.NextRandom((uint)bound));
                gazeState.ConfigureIdle(target.native_auto_idle && !force,
                    gameState.NextRandomUnitFloat, target.native_auto_idle && force);
            }
            // Even a zero deadline is pending until 0x1fdf0c's owner update.
            // Do not consume the next command's face parameters inside motion.
            delayedMotion = request;
            motionDelayRemainingSeconds = Mathf.Max(0, request.StartDelayMilliseconds) * .001f;
            if (HasPendingFirstPose)
            {
                // A first command has no previous animated pose to hold during
                // its deadline. Keep the prepared assembly hidden, not in bind pose.
                appearanceAwaitingFirstMotion = true;
                foreach (var visual in publishedVisuals.Values)
                    if (visual != null) visual.SetActive(false);
            }
        }

        public void SetMouthOpenType(int openType)
        {
            if (openType < 0 || openType > 5)
            {
                throw new ArgumentOutOfRangeException(nameof(openType));
            }
            mouthOpenType = openType;
            if (!IsAppearanceLoading) loaded?.Presentation.SetMouthOpenType(openType);
        }

        private void StartMotionRequest(
            LovePlusMotionPlaybackRequest request,
            LovePlusMotionTargetData target = null,
            bool applyQueuedFace = true,
            bool facePrepared = false)
        {
            if (loaded == null)
            {
                motionQueue.Cancel();
                return;
            }
            if (target == null && !TryGetMotionTarget(request.Selector, out target))
            {
                SetStatus(
                    $"动作 0x{request.Selector:x} 在当前角色轴上没有可播放映射",
                    true);
                StartNextQueuedMotionOrComplete();
                return;
            }
            var selector = request.Selector;
            boundMotion = request;
            currentMotionElapsedSeconds = 0f;
            if (!TryBuildPackedMotionPhases(target, out var phases))
            {
                if (TargetClips(target).All(loaded.HasClip))
                {
                    ResetPackedMotionPlayback(true);
                    loaded.Presentation.RequestMotion(
                        selector,
                        false,
                        request.Arguments);
                    loaded.Container.GetComponent<LovePlusNativePhysicsController>()?.OnBodyMotionStarted(request.BlendMilliseconds);
                    if (applyQueuedFace) CommitMotionFace(target, !facePrepared && request.IsQueued);
                    currentMotion =
                        $"0x{selector:x} GLB/{target.phase_groups[0].primary}";
                    SetStatus(
                        $"动作已播放: 0x{selector:x} source=GLB fallback " +
                        $"pkg={target.package_id:D5}");
                    return;
                }
                SetStatus(
                    $"动作 0x{selector:x} 有 MOT 映射，但完整 LPAP 条目不可用",
                    true);
                StartNextQueuedMotionOrComplete();
                return;
            }
            BeginMotionTransition(request.BlendMilliseconds);
            ResetPackedMotionPlayback(true, preserveTransition: true);
            packedMotionPhases = phases;
            bodyTarget = target;
            bodyOwner = new LovePlusNativeMotionOwnerState(target.property_raw_u16,
                phase => phases[phase - 1].Primary == null ? 0 : target.phase_groups[phase - 1].native_duration);
            bodyOwner.DescriptorRebuilt += () => motionRegions?.NotifyAutomaticBody(
                LovePlusNativeSkirtState.Animation(bodyTarget.phase_groups[bodyOwner.Phase - 1].native_resource),
                LovePlusNativeAutoUpperPolicy.InternalBlendMilliseconds, frame: bodyOwner.Frame);
            if (outgoingMotionPlayers != null)
                bodyOwner.BeginBlend(request.BlendMilliseconds, outgoingMotionPlayers[0].DurationFrames,
                    outgoingMotionPlayers[0].CurrentFrame);
            if (motionManager == null) motionManager = new LovePlusNativeMotionManagerState();
            if (request.ScriptProcess == null)
            {
                motionManager.Select(request.Selector, target.native_auto_idle);
                gazeState.ConfigureIdle(target.native_auto_idle);
            }
            if (request.IsQueued) motionManager.StartedQueued(motionQueue.Next?.PostTransitionWaitMilliseconds ?? request.PostTransitionWaitMilliseconds);
            packedMotionPhaseIndex = 0;
            packedMotionWrap =
                target.portable_terminal_behavior == "wrap_to_phase_1";
            packedMotionComplete = false;
            currentMotion =
                $"0x{selector:x} LPAP/{phases[0].Primary.name}";
            try
            {
                StartPackedMotionPhase();
                motionPoseBlend?.PrepareArmTransition(outgoingMotionPlayers[0], motionPlayer,
                    bodyOwner.PreviousFrame, motionRegions?.States[0].Selector ?? 0);
                motionRegions?.NotifyAutomaticBody(motionPlayer?.Entry.id, request.BlendMilliseconds,
                    outgoingMotionPlayers?.FirstOrDefault()?.Entry.id, bodyOwner.Frame, bodyOwner.PreviousFrame);
                motionPoseBlend?.Apply(0f);
                if (applyQueuedFace) CommitMotionFace(target, !facePrepared && (request.IsQueued || returningToStandby));
                returningToStandby = false;
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is InvalidDataException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                ResetPackedMotionPlayback(true);
                SetStatus(
                    $"动作 0x{selector:x} 的外部 MOT 无法绑定: {exception.Message}",
                    true);
                Debug.LogException(exception);
                StartNextQueuedMotionOrComplete();
                return;
            }
            loaded.Container.GetComponent<LovePlusNativePhysicsController>()?.OnBodyMotionStarted(
                outgoingMotionPlayers == null ? 0 : request.BlendMilliseconds);
            if (target.native_motion_list_index >= 0) PublishNativeMotionStart(target.native_motion_list_index);
            SetStatus(
                $"动作已播放: 0x{selector:x} source=LPAP/MOT " +
                $"pkg={target.package_id:D5} phases={phases.Length}");
        }

        public bool CanLoadCloth(uint selector, uint variant, int storyGirl)
        {
            if (performanceLibrary == null)
            {
                return false;
            }
            var character = CharacterForStoryGirl(storyGirl);
            if (performanceLibrary.Fashion.TryResolveVisibleCloth(
                    character.character_axis,
                    selector,
                    variant,
                    out var resolution) &&
                ((modelLibrary != null &&
                  ResolveClothAssets(resolution, character.id).Any()) ||
                 HasUnconditionalPrebuiltVariant(
                     resolution,
                     character.id)))
            {
                return true;
            }
            return false;
        }

        public string DescribeCloth(uint selector, uint variant, int storyGirl)
        {
            if (performanceLibrary == null)
            {
                return "外部资源尚未就绪";
            }
            var character = CharacterForStoryGirl(storyGirl);
            if (!performanceLibrary.Fashion.TryResolveVisibleCloth(
                    character.character_axis,
                    selector,
                    variant,
                    out var resolution))
            {
                return "当前角色轴无 FSP 记录";
            }
            var assets = modelLibrary == null
                ? Array.Empty<LovePlusModelDebugAsset>()
                : ResolveClothAssets(resolution, character.id).ToArray();
            if (assets.Length != 0)
            {
                return "手机模型组件 " +
                    string.Join(" + ", assets.Select(value => value.Entry.id));
            }
            if (HasUnconditionalPrebuiltVariant(resolution, character.id))
            {
                return "经验证的 selector/variant 预制模型";
            }
            return "FSP 记录有效 / 手机模型组件未验证";
        }

        private bool HasUnconditionalPrebuiltVariant(
            LovePlusFashionResolution resolution,
            string characterId) =>
            resolution?.DemoVariant != null &&
            (resolution.DemoVariant.external_component_ids == null ||
             resolution.DemoVariant.external_component_ids.Length == 0) &&
            performanceLibrary.VariantsFor(characterId).Any(value =>
                value.selector == checked((int)resolution.Selector) &&
                value.variant == checked((int)resolution.Variant) &&
                (value.required_item_selectors == null ||
                 value.required_item_selectors.Length == 0) &&
                value.required_mp3_equip < 0);

        public bool CanPlayMotion(uint selector, int storyGirl)
        {
            if (performanceLibrary == null)
            {
                return false;
            }
            var character = CharacterForStoryGirl(storyGirl);
            if (!performanceLibrary.Presentation.TryGetMotionTarget(
                    selector,
                    character.character_axis,
                    motionVariantByGirl[storyGirl],
                    out var target) ||
                target.phase_groups == null ||
                target.phase_groups.Length == 0)
            {
                return false;
            }
            if (loaded != null &&
                loaded.Asset.Character.id == character.id &&
                TargetClips(target).All(loaded.HasClip))
            {
                return true;
            }
            return TryBuildPackedMotionPhases(target, out _);
        }

        public bool CanApplyFace(uint selector, int storyGirl)
        {
            if (performanceLibrary == null ||
                !performanceLibrary.Presentation.TryGetFace(selector, out var preset))
            {
                return false;
            }
            var character = CharacterForStoryGirl(storyGirl);
            return preset.assets_by_character.ContainsKey(character.id) &&
                (loaded == null ||
                 loaded.Asset.Character.id != character.id ||
                 loaded.Presentation.HasImportedFacePreset(selector));
        }

        private bool playbackPaused;
        private readonly Queue<IDisposable> pendingDeferredDisposals = new Queue<IDisposable>();
        public void SetPlaybackPaused(bool paused) => playbackPaused = paused;

        private void DrainDeferredDisposals(int maxCount)
        {
            while (maxCount-- > 0 && pendingDeferredDisposals.Count > 0)
            {
                var victim = pendingDeferredDisposals.Dequeue();
                try { victim?.Dispose(); }
                catch (Exception ex) { Debug.LogWarning("Deferred visual disposal warning: " + ex.Message); }
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (deltaSeconds > 0f && pendingDeferredDisposals.Count > 0)
                DrainDeferredDisposals(2);
            if (playbackPaused) return;
            if (loadCancellation != null || appearancePendingCount > 0) return;
            ApplyFaceApplication(faceCommands.Tick((int)(Mathf.Max(0, deltaSeconds) * 1000f),
                loaded != null, delayedMotion != null));
            motionRegions?.RestoreBasePose();
            TickBody(deltaSeconds);
            if (bodyOwner != null && bodyTarget?.phase_groups != null &&
                bodyOwner.Phase >= 1 && bodyOwner.Phase <= bodyTarget.phase_groups.Length)
                gazeState.Blink.ApplyBodyMotionClosedEyeWindow(
                    bodyTarget.phase_groups[bodyOwner.Phase - 1].native_resource, bodyOwner.Frame);
            else
                gazeState.Blink.HoldClosed = false;
            var physics = loaded?.Container.GetComponent<LovePlusNativePhysicsController>();
            var previousBody = outgoingMotionPlayers?.FirstOrDefault();
            motionRegions?.Tick(deltaSeconds, motionPlayer?.Entry.id,
                motionPlayer?.CurrentFrame ?? 0, outgoingMotionPlayers != null,
                previousBody?.Entry.id, previousBody?.CurrentFrame ?? 0,
                previousBody == null ? 0 : 1f - Mathf.Clamp01(motionBlendElapsedSeconds / motionBlendDurationSeconds),
                packedMotionGeneration, physics != null && physics.HasPart(2));
            motionPoseBlend?.ApplyArmTransition();
            physics?.SetPartAnimationDriven(2, motionRegions?.SkirtAnimationDriven == true);
            if (appearanceAwaitingFirstMotion && !HasPendingFirstPose)
                PublishAppearance(samplePose: false);
        }

        public void SetMotionRegionControl(ScenarioMotionRegion region, IReadOnlyList<uint> arguments)
        {
            if (motionRegions == null) motionRegions = new LovePlusNativeMotionRegionPlayer();
            motionRegions.RequestRegion(region, arguments, motionPlayer?.Entry.id, bodyOwner?.Frame ?? 0);
        }

        public LovePlusNativeMotionRegionPlayer MotionRegions => motionRegions;

        private void TickBody(float deltaSeconds)
        {
            if (loadCancellation != null || appearancePendingCount > 0) return;
            if (delayedMotion?.ScriptProcess?.Status == ScenarioRuntimeStatus.Faulted) delayedMotion = null;
            // Pending-command deadlines use real elapsed time (0x1fdf0c),
            // whereas the model/transition clock is capped by 0x5bd7e8.
            var animationDelta = LovePlusNativeMotionTiming.ClampAnimationStep(deltaSeconds);
            foreach (var propPlayer in itemMotionPlayers.Values)
            {
                propPlayer.Tick(animationDelta);
            }
            if (delayedMotion != null)
            {
                motionDelayRemainingSeconds -= Mathf.Max(0f, deltaSeconds);
                if (motionDelayRemainingSeconds <= 0f && IsModelTaskReady &&
                    outgoingMotionPlayers == null && motionRegions?.IsTransitioning != true)
                {
                    var request = delayedMotion;
                    delayedMotion = null;
                    StartMotionRequest(request, facePrepared: true);
                }
            }
            if (motionQueue.HasCurrent)
            {
                currentMotionElapsedSeconds += Mathf.Max(0f, deltaSeconds);
            }
            if (motionPlayer == null)
            {
                if (motionQueue.HasCurrent &&
                    loaded?.Presentation != null &&
                    loaded.Presentation.IsMotionComplete && delayedMotion == null)
                {
                    StartNextQueuedMotionOrComplete();
                }
                return;
            }
            if (bodyOwner == null) return;
            if (motionManager.Tick((int)(Mathf.Max(0, deltaSeconds) * 1000f), bodyOwner, delayedMotion != null,
                motionQueue.Next?.InterruptAfterMilliseconds ?? 0))
            {
                if (motionQueue.HasQueued) StartNextQueuedMotionOrComplete();
                else if (motionManager.AutoReturn)
                {
                    var standby = motionManager.StandbySelector;
                    motionManager.ReturnToStandby();
                    returningToStandby = true;
                    var request = motionQueue.Request(standby, new uint[] { 1000, standby }, false);
                    ScheduleMotionRequest(request);
                }
            }
            var revision = bodyOwner.Revision;
            bodyOwner.Tick(animationDelta * 1000f);
            if (revision != bodyOwner.Revision) packedMotionGeneration++;
            if (packedMotionPhaseIndex != bodyOwner.Phase - 1)
            {
                packedMotionPhaseIndex = bodyOwner.Phase - 1;
                StartPackedMotionPhase();
            }
            SampleNativeBodyPose();
        }

        private void SampleNativeBodyPose()
        {
            if (bodyOwner == null || motionPlayer == null) return;
            if (!bodyOwner.HasPrevious && outgoingMotionPlayers != null) CancelMotionTransition();
            if (outgoingMotionPlayers != null)
            {
                loaded.RestoreReferencePose();
                outgoingMotionPlayers[0].SampleFrame(bodyOwner.PreviousFrame);
                motionPoseBlend.CapturePrevious();
                loaded.RestoreReferencePose();
            }
            motionPlayer.SampleFrame(bodyOwner.Frame);
            motionBlendElapsedSeconds = bodyOwner.BlendElapsed * .001f;
            motionBlendDurationSeconds = bodyOwner.BlendDuration * .001f;
            motionPoseBlend?.Apply(1f - bodyOwner.PreviousWeight);
        }

        private void StartNextQueuedMotionOrComplete()
        {
            var next = motionQueue.CompleteCurrent();
            if (next == null)
            {
                packedMotionComplete = true;
                NotifyChanged();
                return;
            }
            ScheduleMotionRequest(next);
        }

        private void CommitQueuedFace()
        {
            ApplyFaceApplication(faceCommands.StartMotion(null, true));
        }

        private void CommitMotionFace(LovePlusMotionTargetData target, bool consumeQueued)
        {
            ApplyFaceApplication(faceCommands.StartMotion(
                LovePlusNativeMotionCatalog.StartFace(target, null), consumeQueued, returningToStandby));
        }

        private long appearanceRequestSequence;
        private long currentAppearanceSequence;
        private readonly Dictionary<uint, long> latestCompleteAppearance = new Dictionary<uint, long>();

        private async Task SerializeAppearanceAsync(Func<Task> operation, uint? girl = null, bool completeSnapshot = false)
        {
            ThrowIfDisposed();
            active = true;
            SetFallbackVisible(false);
            if (girl.HasValue) selectedGirl = checked((int)girl.Value);
            var lifetime = lifetimeGeneration;
            var sequence = ++appearanceRequestSequence;
            if (completeSnapshot && girl.HasValue) latestCompleteAppearance[girl.Value] = sequence;
            appearancePendingCount++;
            await appearanceGate.WaitAsync();
            try
            {
                // VM commands commit immutable fashion snapshots in order.
                // Defer resource work to the owner update boundary so a later
                // complete snapshot can cover an older, never-published one.
                // Partial hair/item writes must never discard clothing state.
                await Task.Yield();
                if (disposed || lifetime != lifetimeGeneration) return;
                if (girl.HasValue && latestCompleteAppearance.TryGetValue(girl.Value, out var newest) && newest > sequence)
                    return;
                appearanceFailed = false;
                currentAppearanceSequence = sequence;
                await operation();
            }
            catch
            {
                if (lifetime == lifetimeGeneration) appearanceFailed = true;
                throw;
            }
            finally
            {
                if (currentAppearanceSequence == sequence) currentAppearanceSequence = 0;
                appearancePendingCount--;
                appearanceGate.Release();
                if (lifetime == lifetimeGeneration)
                {
                    if (appearancePendingCount == 0)
                    {
                        if (pendingPresentBoxVisible.HasValue &&
                            (pendingPresentBoxLifetime != lifetimeGeneration ||
                             pendingPresentBoxSequence <= sequence))
                            pendingPresentBoxVisible = null;
                        if (pendingCharacterItemVisibility.Count > 0)
                        {
                            foreach (var key in pendingCharacterItemVisibility
                                         .Where(pair => pair.Value.Lifetime != lifetimeGeneration ||
                                                        pair.Value.Sequence <= sequence)
                                         .Select(pair => pair.Key).ToArray())
                                pendingCharacterItemVisibility.Remove(key);
                        }
                    }
                    ResumeReboundMotion();
                    PublishAppearance();
                }
            }
        }

        private void PublishAppearance(bool samplePose = true)
        {
            if (!active || disposed || IsAppearanceLoading || appearanceFailed || loaded == null) return;
            using var profile = PublishMarker.Auto();
            var timing = LovePlusModelLoadTiming.Start();
            loaded.SetRoleVisible("hands", NativeHandsVisible());
            // Sampling zero elapsed time binds the requested pose without
            // inventing a default idle or consuming a motion wait interval.
            appearanceAwaitingFirstMotion = false;
            if (samplePose) Tick(0);
            if (HasPendingFirstPose)
            {
                appearanceAwaitingFirstMotion = true;
                foreach (var visual in publishedVisuals.Values)
                    if (visual != null) visual.SetActive(false);
                return;
            }
            awaitingScriptFirstMotion = false;
            loaded.Presentation.SamplePresentationPose();
            // Resource preparation uploaded a palette before the requested body
            // pose was bound. Publish the final zero-time procedural chain now;
            // visibility must not depend on another LateUpdate occurring first.
            var matrices = LovePlusNativeBoneMatrices.Bind(loaded.Container);
            matrices.ResetPose();
            var gaze = loaded.Container.GetComponent<LovePlusNativeGazeController>();
            gaze?.SampleHead(0);
            loaded.Container.GetComponent<LovePlusNativePhysicsController>()?.Sample(0);
            gaze?.SampleEyes(0);
            matrices.Publish();
            LovePlusModelLoadTiming.Mark(timing, "appearance/sample-pose");
            var current = new Dictionary<IDisposable, GameObject> { { loaded, loaded.Container } };
            foreach (var component in fashionComponents) current.Add(component, component.Container);
            // Resolve original composite history before revealing the completed
            // assembly. Unity's renderer/load order must not choose its LUTs.
            var drawOwners = BuildDrawOwners(current);
            foreach (var owner in drawOwners)
                LovePlusNativeLighting.ConfigureInheritedMaterials(owner.Models,
                    owner.Renderers.Select(renderer => compositeMaterials.SourceMaterial(renderer)));
            compositeMaterials.Apply(drawOwners.Select(owner =>
                new LovePlusNativeCompositeMaterialBindings.Composite(owner.Models, owner.Renderers)));
            characterDraws.Publish(drawOwners);
            LovePlusNativeShaderPreparation.WarmupOffscreenRender(drawOwners.SelectMany(owner => owner.Renderers));
            foreach (var pair in publishedVisuals)
            {
                if (current.ContainsKey(pair.Key)) continue;
                if (pair.Value != null) pair.Value.SetActive(false);
                if (Application.isPlaying)
                    pendingDeferredDisposals.Enqueue(pair.Key);
                else
                    pair.Key.Dispose();
            }
            publishedVisuals.Clear();
            foreach (var pair in current)
            {
                publishedVisuals.Add(pair.Key, pair.Value);
                pair.Value.SetActive(visible);
            }
            publishedDrawOwners = drawOwners;
            PresentBoxVisibilityChanged?.Invoke(IsPresentBoxVisible((uint)loaded.Asset.Character.story_girl_axis));
            SetFallbackVisible(false);
            LovePlusModelLoadTiming.Mark(timing, "appearance/publish-visuals");
        }

        private void RetireVisual(IDisposable owner)
        {
            if (owner is LovePlusLoadedDebugModel component)
            {
                itemComponents.Remove(component);
                if (itemMotionPlayers.TryGetValue(component, out var propPlayer))
                {
                    propPlayer.Dispose(false);
                    itemMotionPlayers.Remove(component);
                }
            }
            // Keep the last complete frame while its replacement is assembled.
            // Only published owners can be retained; abandoned candidates must
            // be released immediately even if another load is queued.
            if (active && IsAppearanceLoading && publishedVisuals.ContainsKey(owner)) return;
            publishedVisuals.Remove(owner);
            owner.Dispose();
        }

        private DrawOwner[] BuildDrawOwners(Dictionary<IDisposable, GameObject> current)
        {
            // 0x5bb3ec / 0x6a6414 / 0x6ae694: node-zero items join the
            // main composite; attached items each own a separate composite.
            var owners = new List<DrawOwner>
            {
                new DrawOwner { Parent = -1, HostBoneSlot = -1, Transform = loaded.Container.transform,
                    Models = Array.AsReadOnly(NativeLightingModelOrder()) }
            };
            var rootOwners = new Dictionary<Transform, int>();
            foreach (var old in publishedVisuals.Where(pair => !current.ContainsKey(pair.Key)))
                if (old.Value != null) rootOwners[old.Value.transform] = -1;
            foreach (var pair in current)
            {
                var index = 0;
                if (pair.Key is LovePlusLoadedDebugModel component &&
                    itemComponents.TryGetValue(component, out var request) && request.HostBoneSlot >= 0)
                {
                    index = owners.Count;
                    owners.Add(new DrawOwner { Parent = 0, HostBoneSlot = request.HostBoneSlot,
                        Transform = pair.Value.transform, Models = Array.AsReadOnly(new[] { component.Asset.Entry.id }) });
                }
                rootOwners[pair.Value.transform] = index;
            }
            var rendererOwners = Enumerable.Range(0, owners.Count).Select(_ => new HashSet<Renderer>()).ToArray();
            // Keep disabled item renderers in the native draw order so commands
            // 49 (present box) and 1065 (setCharacterItemVisible) can reveal the
            // same instance after a re-publication.
            var itemRenderers = new HashSet<Renderer>();
            foreach (var itemModel in itemComponents.Keys)
                if (itemModel != null)
                    foreach (var itemRenderer in itemModel.Renderers)
                        if (itemRenderer != null) itemRenderers.Add(itemRenderer);
            foreach (var root in current.Values)
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled && !itemRenderers.Contains(renderer)) continue;
                var transform = renderer.transform;
                // Publication roots are deliberately inactive while staging.
                // Ignore only that root's activation, not inactive descendants
                // (for example the loader's skeleton/bounds debug overlays).
                while (transform != null && !rootOwners.ContainsKey(transform))
                {
                    if (!transform.gameObject.activeSelf) { transform = null; break; }
                    transform = transform.parent;
                }
                if (transform != null && rootOwners[transform] >= 0)
                    rendererOwners[rootOwners[transform]].Add(renderer);
            }
            for (var i = 0; i < owners.Count; i++)
                owners[i].Renderers = Array.AsReadOnly(rendererOwners[i].ToArray());
            return owners.ToArray();
        }

        private void ResumeReboundMotion()
        {
            if (!active || disposed || appearanceFailed || appearancePendingCount != 0 ||
                loadCancellation != null || loaded == null || !motionNeedsRebind) return;
            using var profile = RebindMarker.Auto();
            motionNeedsRebind = false;
            var applyFace = applyQueuedFaceOnRebind;
            applyQueuedFaceOnRebind = false;
            if (motionQueue.Current != null)
            {
                var resume = suspendedMotion != null && ReferenceEquals(suspendedMotion, boundMotion) &&
                    (ReferenceEquals(suspendedMotion, motionQueue.Current) || ReferenceEquals(delayedMotion, motionQueue.Current)) &&
                    suspendedOwner != null && suspendedCharacter == loaded.Asset.Character.id && bodyTarget != null;
                if (resume && TryBuildPackedMotionPhases(bodyTarget, out var phases))
                {
                    // Rebind the descriptor, not merely its normalized position.
                    // Preserve both clocks, end/release bits and blend history.
                    // 0x1fd548 changes the lookup axis for FUTURE requests;
                    // 0x5b89c4 does not reselect the currently bound MotionList.
                    bodyOwner = suspendedOwner;
                    packedMotionPhases = phases;
                    packedMotionPhaseIndex = bodyOwner.Phase - 1;
                    StartPackedMotionPhase();
                    if (bodyOwner.HasPrevious && suspendedPreviousResources?.Length > 0)
                    {
                        outgoingMotionPlayers = suspendedPreviousResources.Select(CreateRegionMotionPlayer).ToArray();
                        motionPoseBlend = new LovePlusNativePoseBlend(loaded.Container);
                        motionPoseBlend.RestoreArmTransition(outgoingMotionPlayers[0], motionPlayer, suspendedArmCorrection);
                    }
                    SampleNativeBodyPose();
                    motionPoseBlend?.ApplyArmTransition();
                    currentMotionElapsedSeconds = suspendedElapsed;
                    if (applyFace) CommitQueuedFace();
                }
                else if (!ReferenceEquals(delayedMotion, motionQueue.Current))
                {
                    if (motionQueue.Current.ScriptProcess != null || motionQueue.Current.StartDelayMilliseconds > 0)
                        ScheduleMotionRequest(motionQueue.Current);
                    else StartMotionRequest(motionQueue.Current, applyQueuedFace: applyFace);
                }
                // An already scheduled first motion has no suspended owner.
                // Keep its deadline and prepared face; PublishAppearance's
                // update starts it once, rather than starting it twice here.
            }
            suspendedMotion = null;
            suspendedPhaseTimes = null;
            suspendedOwner = null;
            suspendedPreviousResources = null;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            DrainDeferredDisposals(int.MaxValue);
            characterDraws.Dispose();
            Deactivate();
            modelCache.Dispose();
            componentCache.Dispose();
            originalTextureCache.Dispose();
            baselineBoneIdentities.Clear();
            disposed = true;
        }

        public async Task PrepareResourcesAsync(int? onlyStoryGirlAxis = null)
        {
            var timing = LovePlusModelLoadTiming.Start();
            if (!await EnsureLibrariesAsync()) return;
            LovePlusModelLoadTiming.Mark(timing, "startup/character-libraries");
            var motions = PrepareMotionSelectorsAsync(new[] { LovePlusNativeMotionCatalog.NativeDefaults.standby_selector });
            // All jobs return to the Unity thread and share the existing frame
            // budget. Overlap file reads and decode jobs across the catalog's
            // baseline characters, without publishing instances or appearance.
            var candidates = onlyStoryGirlAxis.HasValue
                ? performanceLibrary.Characters.Where(c => c.story_girl_axis == onlyStoryGirlAxis.Value)
                : performanceLibrary.Characters;
            var characters = candidates.Select(PrepareCharacterResourcesAsync).ToArray();
            await Task.WhenAll(characters.Append(motions));
            LovePlusModelLoadTiming.Mark(timing, "startup/characters-and-standby");
        }

        private async Task PrepareCharacterResourcesAsync(LovePlusPerformanceCharacterEntry character)
        {
            if (disposed) return;
            var timing = LovePlusModelLoadTiming.Start();
            using (var lease = await modelCache.AcquireAsync(performanceLibrary.CreateAsset(character.id).ModelFile.FullPath,
                CancellationToken.None))
            {
                LovePlusModelLoadTiming.Mark(timing, "startup/" + character.id + "/model");
                // Both branches read the completed identity; neither publishes
                // appearance. Join both, including on failure, before releasing
                // the baseline lease that owns their shared input/defer agent.
                await Task.WhenAll(PrepareCharacterTexturesAsync(lease, character.id),
                    PrepareCharacterComponentsAsync(lease.Identity, character.id));
            }
        }

        private async Task PrepareCharacterTexturesAsync(LovePlusPerformanceModelCache.Lease lease, string characterId)
        {
            var timing = LovePlusModelLoadTiming.Start();
            await LovePlusNativeMaterialState.PrepareOriginalTexturesAsync(lease.Identity, textureLibrary,
                originalTextureCache, lease.Importer.DeferAgent, CancellationToken.None);
            LovePlusModelLoadTiming.Mark(timing, "startup/" + characterId + "/textures");
        }

        private async Task PrepareCharacterComponentsAsync(Newtonsoft.Json.Linq.JObject identity, string characterId)
        {
            var timing = LovePlusModelLoadTiming.Start();
            // Only immutable components referenced by the baseline. Keep one
            // component import per character in flight and the shared budget.
            foreach (var source in identity["extras"]?["components"] ?? new Newtonsoft.Json.Linq.JArray())
            {
                if (disposed) break;
                var component = modelLibrary?.Find(ModelIdFromComponentPath((string)source["sourceBone"]));
                if (component?.IsAvailable == true)
                    using (await componentCache.AcquireAsync(component, CancellationToken.None)) { }
            }
            LovePlusModelLoadTiming.Mark(timing, "startup/" + characterId + "/components");
        }

        public Task PrepareScenarioMotionsAsync(ScenarioObjectIr scenarioObject)
        {
            // Only literal selectors are predictable without executing gameplay.
            // Dynamic commands retain the regular lazy-load path.
            var selectors = (scenarioObject?.blocks ?? Array.Empty<ScenarioBasicBlock>())
                .SelectMany(block => block.operations ?? Array.Empty<ScenarioOperation>())
                .Where(operation => operation.function_id == 50 || operation.function_id == 52 || operation.function_id == 592)
                .Select(operation => operation.arguments?.LastOrDefault()?.value)
                .Where(value => value?.kind == "constant" && value.value?.Type == Newtonsoft.Json.Linq.JTokenType.Integer)
                .Select(value => unchecked((uint)(long)value.value)).Distinct().ToArray();
            return PrepareMotionSelectorsAsync(selectors);
        }

        internal Task PrepareMotionSelectorsAsync(IEnumerable<uint> selectors)
        {
            if (animationLibrary == null || performanceLibrary == null) return Task.CompletedTask;
            var entries = new List<LovePlusAnimationPackEntry>();
            foreach (var selector in selectors)
                for (var character = 0; character < 3; character++)
                    for (var variant = 0; variant < 3; variant++)
                        if (performanceLibrary.Presentation.TryGetMotionTarget(selector, character, variant, out var target) &&
                            TryBuildPackedMotionPhases(target, out var phases))
                            foreach (var phase in phases)
                            {
                                entries.Add(phase.Primary);
                                entries.AddRange(phase.Auxiliaries);
                            }
            return animationLibrary.PrepareAsync(entries);
        }

        public void ReleasePreparedResources()
        {
            modelCache.Clear();
            componentCache.Clear();
            originalTextureCache.Clear();
            animationLibrary?.ClearPreparedContent();
        }

        private async Task<bool> EnsureLibrariesAsync()
        {
            if (active) SetFallbackVisible(false);
            if (performanceLibrary != null)
            {
                return true;
            }
            if (libraryInitialization != null)
            {
                return await libraryInitialization;
            }
            libraryInitialization = InitializeLibrariesAsync();
            try
            {
                return await libraryInitialization;
            }
            finally
            {
                libraryInitialization = null;
            }
        }

        private async Task<bool> InitializeLibrariesAsync()
        {
            var timing = LovePlusModelLoadTiming.Start();
            SetStatus(
                "正在扫描 Demo 外部资源目录: " +
                LovePlusExternalContentRoot.DefaultPath);
            LovePlusContentScanResult scan;
            try
            {
                var root = LovePlusExternalContentRoot.DefaultPath;
                var startupScan = string.Equals(preparedStartupScan?.RootPath,
                    Path.GetFullPath(root), StringComparison.Ordinal) ? preparedStartupScan : null;
                scan = startupScan ?? await Task.Run(() =>
                    LovePlusExternalContentScanner.ScanPackagesFast(root, new[]
                    {
                        LovePlusPerformanceLibrary.PackageId, LovePlusModelDebugLibrary.PackageId
                    }));
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is InvalidDataException)
            {
                SetStatus("外部资源扫描失败: " + exception.Message, true);
                return false;
            }
            if (scan.Status != LovePlusContentScanStatus.Available)
            {
                SetStatus(
                    $"外部资源不可用 ({scan.Status}): " +
                    scan.CatalogError,
                    true);
                return false;
            }
            LovePlusModelLoadTiming.Mark(timing, "catalog/scan");
            // Catalog parsing and validation are pure file/data operations.
            // Construct them off-thread and publish the complete set together.
            var textureRoot = LovePlusExternalContentRoot.DefaultPath;
            var performanceTask = MeasureCatalogPreparationAsync(() =>
            {
                LovePlusPerformanceLibrary.TryCreate(scan, out var performance, out var performanceError, preparedPerformanceLibrary);
                return (performance, performanceError);
            }, "catalog/performance");
            var animationTask = MeasureCatalogPreparationAsync(() =>
            {
                LovePlusAnimationPackLibrary.TryCreate(scan, out var animations, out var animationError);
                return (animations, animationError);
            }, "catalog/animation");
            var modelTask = MeasureCatalogPreparationAsync(() =>
            {
                LovePlusModelDebugLibrary.TryAcquireShared(scan, out var models, out var modelError);
                return (models, modelError);
            }, "catalog/models");
            var textureTask = LovePlusCatalogPreparation.CompleteOptionalAsync(performanceTask,
                () => MeasureCatalogPreparationAsync(
                    () => LovePlusFashionTextureLibrary.AcquireShared(textureRoot), "catalog/images"),
                result => result.performance != null);
            Task physicsPreparation, upperPreparation;
            using (PhysicsKickoffMarker.Auto()) physicsPreparation = LovePlusNativePhysicsController.PrepareAsync();
            using (AutoUpperKickoffMarker.Auto()) upperPreparation = LovePlusNativeAutoUpperPolicy.PrepareAsync();
            await Task.WhenAll(performanceTask, animationTask, modelTask, textureTask,
                physicsPreparation, upperPreparation);
            var performanceResult = await performanceTask;
            var animationResult = await animationTask;
            var modelResult = await modelTask;
            var textures = await textureTask;
            var libraries = (performanceResult.performance, animationResult.animations, modelResult.models,
                textures, performanceResult.performanceError, animationResult.animationError, modelResult.modelError);
            LovePlusModelLoadTiming.Mark(timing, "catalog/libraries-and-physics");
            if (libraries.performance == null)
            {
                SetStatus(
                    "外部 performance-debug 包不可用: " +
                    libraries.performanceError,
                    true);
                return false;
            }
            performanceLibrary = libraries.performance;
            animationLibrary = libraries.animations;
            if (loaded != null && animationLibrary != null) loaded.BindFacialMotionLibrary(animationLibrary);
            modelLibrary = libraries.models;
            textureLibrary = libraries.textures;
            SetStatus(
                $"外部资源就绪: model={FullModelCount} MOT={FullAnimationCount}" +
                (animationLibrary == null ? "  LPAP: " + libraries.animationError : string.Empty) +
                (modelLibrary == null ? "  models: " + libraries.modelError : string.Empty));
            return true;
        }

        private static async Task<T> MeasureCatalogPreparationAsync<T>(Func<T> prepare, string phase)
        {
            var timing = LovePlusModelLoadTiming.Start();
            try
            {
                Task<T> pending;
                UnityEngine.Profiling.Profiler.BeginSample("LovePlus.Appearance.CatalogSchedule");
                try { pending = Task.Run(prepare); }
                finally { UnityEngine.Profiling.Profiler.EndSample(); }
                return await pending;
            }
            finally { LovePlusModelLoadTiming.Mark(timing, phase); }
        }

        private async Task RunLoadOperationAsync(
            string loadingStatus,
            Func<int, CancellationToken, Task> operation,
            bool deferPostLoadFinalize = false)
        {
            SetFallbackVisible(false);
            CancelLoad();
            var physics = loaded?.Container.GetComponent<LovePlusNativePhysicsController>();
            if (physics != null) physics.enabled = false;
            var cancellation = new CancellationTokenSource();
            loadCancellation = cancellation;
            var generation = ++loadGeneration;
            if (appearancePendingCount == 0) appearanceFailed = false;
            SetStatus(loadingStatus);
            try
            {
                await operation(generation, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (!deferPostLoadFinalize && loaded != null && generation == loadGeneration)
                    await LovePlusNativeBoneMatrices.Bind(loaded.Container).PrepareRenderersAsync(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is InvalidDataException ||
                exception is ArgumentException ||
                exception is InvalidOperationException)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    appearanceFailed = true;
                    SetStatus("外部模型操作失败: " + exception.Message, true);
                    Debug.LogException(exception);
                }
            }
            finally
            {
                if (ReferenceEquals(loadCancellation, cancellation))
                {
                    loadCancellation = null;
                    cancellation.Dispose();
                    if (!deferPostLoadFinalize || appearanceFailed)
                    {
                        ResumeReboundMotion();
                        if (loaded != null)
                            LovePlusNativePhysicsController.Configure(loaded.Container,
                                new[] { loaded.Container.GetComponent<LovePlusModelIdentity>() }.Concat(
                                    fashionComponents.Select(component => component.Container.GetComponent<LovePlusModelIdentity>())),
                                selectedGirl, new HashSet<string>(loaded.HiddenRoles, StringComparer.Ordinal));
                        PublishAppearance();
                    }
                }
            }
        }

        private async Task LoadVariantCoreAsync(
            LovePlusPerformanceCharacterEntry character,
            LovePlusPerformanceVisualVariantEntry variant,
            bool attachAccessory,
            int generation,
            CancellationToken token)
        {
            var asset = performanceLibrary.CreateAsset(character.id, variant.id);
            var result = await LovePlusLoadedPerformanceModel.LoadAsync(
                asset,
                performanceLibrary.Presentation,
                parent,
                parent.gameObject.layer,
                attachAccessory,
                token, textureLibrary: textureLibrary, activateWhenReady: false, modelCache: modelCache, textureCache: originalTextureCache, productionMode: true);
            if (generation != loadGeneration || token.IsCancellationRequested || !active)
            {
                result.Dispose();
                throw new OperationCanceledException(token);
            }
            try
            {
                //The baseline GLB is a geometry/animation container. Its
                //weighted merged reference is not the actual slot0 BONE.
                //Prepare on the still-hidden candidate, before retiring the
                //outgoing owner or rebinding its motion/region players.
                await PrepareBaselineControllerAsync(result, token);
                if (generation != loadGeneration || token.IsCancellationRequested || !active)
                    throw new OperationCanceledException(token);
            }
            catch
            {
                result.Dispose();
                throw;
            }
            Action restorePreviousPose = null;
            if (loaded != null && publishedVisuals.ContainsKey(loaded))
            {
                var transforms = loaded.Container.GetComponentsInChildren<Transform>(true);
                var pose = transforms.Select(bone => (bone.localPosition, bone.localRotation, bone.localScale)).ToArray();
                var skins = publishedVisuals.Values.Where(root => root != null)
                    .SelectMany(root => root.GetComponentsInChildren<SkinnedMeshRenderer>(true)).Distinct()
                    .ToDictionary(renderer => renderer, renderer => renderer.bones);
                foreach (var behaviour in loaded.Container.GetComponentsInChildren<Behaviour>(true)) behaviour.enabled = false;
                restorePreviousPose = () =>
                {
                    for (var index = 0; index < transforms.Length; index++)
                    {
                        if (transforms[index] == null) continue;
                        transforms[index].localPosition = pose[index].localPosition;
                        transforms[index].localRotation = pose[index].localRotation;
                        transforms[index].localScale = pose[index].localScale;
                    }
                    // OnDisable releases native skinning; the retained visual
                    // must keep the palette that produced its last full frame.
                    foreach (var pair in skins)
                        if (pair.Key != null) pair.Key.bones = pair.Value;
                };
            }
            SuspendControllerMotion();
            if (loaded != null && loaded.Asset.Character.id != result.Asset.Character.id)
            {
                motionRegions?.Dispose();
                motionRegions = null;
                gazeState = new LovePlusNativeGazeState();
                bodyOwner = null;
                bodyTarget = null;
                motionManager = null;
            }
            ClearFashionComponents();
            UnloadModel();
            restorePreviousPose?.Invoke();
            loaded = result;
            if (animationLibrary != null) loaded.BindFacialMotionLibrary(animationLibrary);
            motionManager ??= new LovePlusNativeMotionManagerState();
            publishedClothSources = null;
            bodyReplacesHands = LovePlusNativeAssemblyPolicy.ModelReplacesHands(BaselineModelIdentities()["body"]);
            if (motionRegions == null) motionRegions = new LovePlusNativeMotionRegionPlayer();
            motionRegions.RebindVisual(loaded.Container, CreateRegionMotionPlayer, nativeSkirt: true);
            var retainedFace = gazeState.HasFace;
            var retainedMouth = gazeState.Mouth.Selected != null;
            loaded.Presentation.UseGazeState(gazeState);
            loaded.Presentation.MotionRegionControlRequested += SetMotionRegionControl;
            loaded.Presentation.NativeBodyMotionStarted += PublishNativeMotionStart;
            if (faceCommands.Current.HasValue)
            {
                if (retainedFace) loaded.Presentation.RestoreNativeFace(faceCommands.Current.Value);
                else loaded.Presentation.ApplyNativeFace(faceCommands.Current.Value);
                SyncHeadMaterialAnimations(faceCommands.Current.Value.Selector);
            }
            if (!retainedMouth) loaded.Presentation.SetMouthOpenType(mouthOpenType);
            // Do not consume +d0 here: ResumeReboundMotion must still see a
            // face sent while loading. PublishAppearance ticks after that bind.
            currentVariantId = variant.id;
            SetFallbackVisible(false);
        }

        private async Task PrepareBaselineControllerAsync(LovePlusLoadedPerformanceModel candidate, CancellationToken token)
        {
            var timing = LovePlusModelLoadTiming.Start();
            var components = candidate.Container.GetComponent<LovePlusModelIdentity>()?.Document?["extras"]?["components"];
            if (components == null || modelLibrary == null)
                throw new InvalidDataException("Original baseline component identities are unavailable.");
            var identities = new Dictionary<string, IReadOnlyDictionary<string, int>>(StringComparer.Ordinal);
            LovePlusModelDebugAsset hair = null;
            foreach (var component in components)
            {
                var role = (string)component["role"];
                var id = ModelIdFromComponentPath((string)component["sourceBone"]);
                var asset = string.IsNullOrEmpty(id) ? null : modelLibrary.Find(id);
                if (string.IsNullOrEmpty(role) || asset?.IsAvailable != true || identities.ContainsKey(role))
                    throw new InvalidDataException("Missing or ambiguous baseline source component: " + role);
                if (role == "hair") hair = asset;
                var file = new FileInfo(asset.ModelFile.FullPath);
                var key = asset.ModelFile.FullPath + ":" + asset.Entry.store_offset + ":" + asset.Entry.store_length;
                if (!baselineBoneIdentities.TryGetValue(key, out var cached) ||
                    cached.Bytes != file.Length || cached.Modified != file.LastWriteTimeUtc.Ticks)
                {
                    var ids = await Task.Run(() => LovePlusModelIdentity.ReadBoneIds(asset.ReadIdentity()), token);
                    token.ThrowIfCancellationRequested();
                    cached = (file.Length, file.LastWriteTimeUtc.Ticks, ids);
                    baselineBoneIdentities[key] = cached;
                }
                identities.Add(role, cached.Ids);
            }
            if (hair == null) throw new InvalidDataException("The loaded baseline has no declared slot0 hair.");
            LovePlusModelLoadTiming.Mark(timing, "native-controller/baseline-identities");
            using var lease = await componentCache.AcquireAsync(hair, token);
            var source = LovePlusControllerReferenceSource.FromLease(hair.Entry.id, lease);
            token.ThrowIfCancellationRequested();
            LovePlusModelLoadTiming.Mark(timing, "native-controller/baseline-source");
            candidate.SetSlotZeroController(source, Array.Empty<GameObject>(), identities);
            LovePlusModelLoadTiming.Mark(timing, "native-controller/baseline-bind");
        }

        private void SuspendControllerMotion(bool releaseRegionResources = true)
        {
            if (motionPlayer != null && motionQueue.HasCurrent)
            {
                suspendedMotion = boundMotion;
                suspendedCharacter = loaded.Asset.Character.id;
                suspendedPhase = packedMotionPhaseIndex;
                suspendedElapsed = currentMotionElapsedSeconds;
                suspendedOwner = bodyOwner;
                suspendedPreviousResources = outgoingMotionPlayers?.Select(player => player.Entry.id).ToArray();
                suspendedArmCorrection = motionPoseBlend?.CorrectsLeftArm == true;
                suspendedPhaseTimes = new[] { motionPlayer.NormalizedTime }
                    .Concat(auxiliaryPlayers.Select(value => value.NormalizedTime)).ToArray();
            }
            CancelMotionTransition(releaseRegionResources);
            DisposeMotionPlayers(releaseRegionResources: releaseRegionResources);
            motionNeedsRebind = motionQueue.HasCurrent;
        }

        private async Task ReloadAccessoryStateIfNeededAsync()
        {
            if (loaded == null || performanceLibrary == null || !active)
            {
                return;
            }
            var variant = performanceLibrary.FindVariant(currentVariantId);
            if (variant == null ||
                string.IsNullOrEmpty(variant.accessory_file_id))
            {
                return;
            }
            var shouldAttach = ShouldAttachAccessory(variant);
            if (shouldAttach == loaded.AccessoryAttached)
            {
                return;
            }
            var character = CharacterForStoryGirl(selectedGirl);
            await RunLoadOperationAsync(
                $"正在刷新 {variant.id} 的 item 配件",
                async (generation, token) =>
                {
                    await LoadVariantCoreAsync(
                        character,
                        variant,
                        shouldAttach,
                        generation,
                        token);
                    SetStatus(
                        $"item 装配已刷新: {variant.id} accessory={shouldAttach}");
                });
        }


        private LovePlusPerformanceCharacterEntry CharacterForStoryGirl(int storyGirl) =>
            performanceLibrary.Characters.First(value =>
                value.story_girl_axis == storyGirl);

        private bool ShouldAttachAccessory(
            LovePlusPerformanceVisualVariantEntry variant)
        {
            return variant != null &&
                !string.IsNullOrEmpty(variant.accessory_file_id);
        }

        private IEnumerable<LovePlusModelDebugAsset> ResolveClothAssets(
            LovePlusFashionResolution resolution,
            string characterId)
        {
            var composedComponentIds =
                resolution?.DemoVariant?.external_component_ids ??
                Array.Empty<string>();
            if (composedComponentIds.Length != 0)
            {
                foreach (var componentId in composedComponentIds)
                {
                    var component = modelLibrary?.Find(componentId);
                    if (component == null || !component.IsAvailable ||
                        component.Entry.character != characterId)
                    {
                        throw new InvalidDataException(
                            "FSP portable composition component is unavailable: " +
                            componentId);
                    }
                    yield return component;
                }
                yield break;
            }

            var components = new[] { resolution.Resource, resolution.LinkedLegResource }
                .Where(value => value != null)
                .SelectMany(value => value.model_components?.Length > 0
                    ? value.model_components
                    : value.portable_model_components ?? Array.Empty<string>());
            foreach (var asset in ResolveComponentAssets(components, characterId))
            {
                yield return asset;
            }
        }

        private IEnumerable<LovePlusModelDebugAsset> ResolveNativeClothAssets(
            LovePlusCommittedFashionState state, string characterId)
        {
            var sources = NativeClothSources(state);
            return ResolveComponentAssets(sources.bodies.Concat(sources.lower), characterId);
        }

        private (string[] bodies, string[] lower) NativeClothSources(LovePlusCommittedFashionState state)
        {
            var resolutions = state.ClothResolutions.Where(value => value != null).ToArray();
            var coat = resolutions.LastOrDefault(value =>
                value.Record.family == "cloth" && value.Record.type == 3);
            var bodies = coat != null
                ? new[] { coat }
                : resolutions.Where(value => value.Record.family == "cloth")
                    // FSP types 0/1/4 all occupy the base-body slot; type 2
                    // is the following outer slot. Type numbers are not order.
                    .OrderBy(value => value.Record.type == 2 ? 1 : 0).ToArray();
            return NativeClothSources(bodies.Select(value => value.Resource).ToArray(),
                resolutions.LastOrDefault(value => value.Record.family == "leg")?.Resource, state.StoryGirlAxis);
        }

        private (string[] bodies, string[] lower) NativeClothSources(
            LovePlusFashionResourceData[] bodies, LovePlusFashionResourceData leg, uint storyGirlAxis)
        {
            var bodySources = bodies.SelectMany(value => value.model_components).ToArray();

            // Original 0x005bb4a0..0x005bb738: the outermost body controls
            // the remaining lower slots. Each leg ID's low16 is the number
            // of consecutive descriptors consumed backwards from that ID.
            var outermost = bodies.LastOrDefault();
            if (outermost == null) return (bodySources, Array.Empty<string>());
            var capacity = outermost.body_lower_slot_count;
            var defaults = performanceLibrary.Fashion.native_default_lower_components
                .FirstOrDefault(value => value.story_girl_axis == storyGirlAxis)
                ?.model_components;
            if (capacity < 0 || defaults == null || capacity > defaults.Length)
                throw new InvalidDataException("Native Fashion slot data is missing; rebuild the mapping contract.");
            var selected = leg?.lower_model_components ?? Array.Empty<string>();
            var lower = Enumerable.Range(0, capacity)
                .Select(index => index < selected.Length ? selected[index] : defaults[index]).ToArray();
            return (bodySources, lower);
        }

        private void HideBaselineCloth()
        {
            loaded.SetRoleVisible("body", false);
            for (var index = 0; index < 7; index++)
                loaded.SetRoleVisible($"lower_{index:00}", false);
        }

        private Dictionary<string, string> BaselineModelIdentities()
        {
            var components = loaded.Container.GetComponent<LovePlusModelIdentity>()?.Document?["extras"]?["components"];
            if (components == null) throw new InvalidDataException("Original composite source identities are missing.");
            return components.ToDictionary(value => (string)value["role"],
                value => ModelIdFromComponentPath((string)value["sourceBone"]), StringComparer.Ordinal);
        }

        public string[] NativeLightingModelOrder()
        {
            if (loaded == null) return Array.Empty<string>();
            var baseline = BaselineModelIdentities();
            string Head(string role) => fashionComponents.LastOrDefault(value =>
                value.Asset.Entry.component_role == role)?.Asset.Entry.id ?? baseline[role];
            var order = new List<string> { Head("hair") };
            string[] lower;
            if (publishedClothSources.HasValue)
            {
                var sources = publishedClothSources.Value;
                order.AddRange(sources.bodies.Select(ModelIdFromComponentPath));
                // Exported lower components run backwards from descriptor ID;
                // 0x5bddb0 submits the populated slots in ascending order.
                lower = sources.lower.Reverse().Select(ModelIdFromComponentPath).ToArray();
            }
            else
            {
                order.Add(baseline["body"]);
                lower = baseline.Where(pair => pair.Key.StartsWith("lower_", StringComparison.Ordinal))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray();
            }
            order.Add(Head("face"));
            if (NativeHandsVisible()) order.Add(baseline["hands"]);
            order.AddRange(lower);
            // 0x5bddb0 continues through c..f. Node-zero items are part of this
            // same composite, unlike independently attached child owners.
            order.AddRange(fashionComponents.Where(component =>
                    itemComponents.TryGetValue(component, out var request) && request.HostBoneSlot < 0)
                .Select(component => component.Asset.Entry.id));
            // This is one complete character owner, not global scene order.
            return order.ToArray();
        }

        private IEnumerable<LovePlusModelDebugAsset> ResolveResourceAssets(
            IEnumerable<LovePlusFashionResourceData> resources,
            string characterId)
        {
            if (modelLibrary == null)
            {
                yield break;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var resource in resources ??
                     Array.Empty<LovePlusFashionResourceData>())
            {
                foreach (var componentPath in
                         resource?.model_components ?? Array.Empty<string>())
                {
                    var id = ModelIdFromComponentPath(componentPath);
                    if (string.IsNullOrEmpty(id) || !ids.Add(id))
                    {
                        continue;
                    }
                    var asset = modelLibrary.Find(id);
                    if (asset != null &&
                        asset.IsAvailable &&
                        asset.Entry.character == characterId)
                    {
                        yield return asset;
                    }
                }
            }
        }

        private IEnumerable<LovePlusModelDebugAsset> ResolveComponentAssets(
            IEnumerable<string> componentPaths,
            string characterId)
        {
            if (modelLibrary == null)
            {
                yield break;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var componentPath in componentPaths ?? Array.Empty<string>())
            {
                var id = ModelIdFromComponentPath(componentPath);
                if (string.IsNullOrEmpty(id) || !ids.Add(id))
                {
                    continue;
                }
                var asset = modelLibrary.Find(id);
                if (asset != null &&
                    asset.IsAvailable &&
                    asset.Entry.character == characterId)
                {
                    yield return asset;
                }
            }
        }

        private LovePlusModelDebugAsset ResolveHairAsset(
            LovePlusFashionResolution resolution,
            string characterId)
        {
            if (modelLibrary == null || resolution?.Resource == null)
            {
                return null;
            }
            foreach (var componentPath in
                     resolution.Resource.model_components ??
                     Array.Empty<string>())
            {
                var id = ModelIdFromComponentPath(componentPath);
                var asset = modelLibrary.Find(id);
                if (asset != null &&
                    asset.IsAvailable &&
                    asset.Entry.character == characterId &&
                    asset.Entry.component_role == "hair")
                {
                    return asset;
                }
            }
            return null;
        }

        private LovePlusModelDebugAsset ResolveFixedHairAsset(
            uint storyGirl,
            string characterId)
        {
            if (modelLibrary == null || performanceLibrary?.Fashion == null ||
                !performanceLibrary.Fashion.TryGetVisibleHairAssembly(
                    storyGirl,
                    out var assembly))
            {
                return null;
            }
            return ResolveComponentAssets(
                    assembly.model_components,
                    characterId)
                .FirstOrDefault(value =>
                    value.Entry.component_role == "face");
        }

        private bool TryGetItemRecord(
            uint selector,
            out LovePlusFashionItemSelectorData record)
        {
            record = performanceLibrary?.Fashion.item_selectors?
                .FirstOrDefault(value => value.selector == selector);
            return record != null;
        }

        private IEnumerable<LovePlusModelDebugAsset> ResolveItemAssets(
            uint selector,
            int storyGirl)
        {
            if (modelLibrary == null || performanceLibrary?.Fashion == null ||
                !performanceLibrary.Fashion.TryResolveItemVisual(
                    checked((uint)storyGirl),
                    selector,
                    out var visual) ||
                visual.status != "resolved")
            {
                yield break;
            }
            var componentPath = string.IsNullOrWhiteSpace(
                    visual.portable_source_model_component)
                ? visual.model_component
                : visual.portable_source_model_component;
            var id = ModelIdFromComponentPath(componentPath);
            if (string.IsNullOrEmpty(id))
            {
                yield break;
            }
            var asset = modelLibrary.Find(id);
            if (asset == null || !asset.IsAvailable ||
                asset.Entry.component_role != visual.replacement_role)
            {
                yield break;
            }
            yield return asset;
        }

        private IEnumerable<ComponentRequest> ResolveItemRequests(IEnumerable<uint> selectors, int storyGirl)
        {
            var seen = new HashSet<(string model, int host)>();
            var mainCount = 0;
            var attachedCount = 0;
            var character = CharacterForStoryGirl(storyGirl);
            foreach (var selector in LovePlusNativeAssemblyPolicy.FilterItems(selectors))
            {
                foreach (var asset in ResolveItemAssets(selector, storyGirl))
                {
                    if (!string.IsNullOrEmpty(asset.Entry.character) &&
                        asset.Entry.character != character.id)
                    {
                        continue;
                    }
                    performanceLibrary.Fashion.TryResolveItemVisual((uint)storyGirl, selector, out var visual);
                    if (seen.Add((asset.Entry.id, visual.portable_host_bone_slot)))
                    {
                        // Original descriptor assembly: four composite item
                        // slots c..f and five independent child records. These
                        // limits are separate from the seven script item slots.
                        if (visual.portable_host_bone_slot >= 0)
                        {
                            if (attachedCount == 5) continue;
                            attachedCount++;
                        }
                        else
                        {
                            if (mainCount == 4) continue;
                            mainCount++;
                        }
                        yield return new ComponentRequest
                        {
                            Asset = asset,
                            HostBoneSlot = visual.portable_host_bone_slot,
                            IsItem = true,
                            Selector = selector,
                            AuxiliaryPackage = visual.present_box_aux_physical_package
                        };
                    }
                }
            }
        }

        private bool NativeHandsVisible()
        {
            if (bodyReplacesHands) return false;
            // 0x5bb944 / 0x5bbb1c run even after duplicate/capacity rejection.
            // Do not derive this from only the models that obtained a slot.
            foreach (var selector in LovePlusNativeAssemblyPolicy.FilterItems(equippedItems[selectedGirl]))
                if (performanceLibrary.Fashion.TryResolveItemVisual((uint)selectedGirl, selector, out var visual) &&
                    LovePlusNativeAssemblyPolicy.ModelReplacesHands(ModelIdFromComponentPath(visual.model_component)))
                    return false;
            return true;
        }


        private static int ResolveCompositionHostBoneSlot(
            LovePlusFashionResolution resolution,
            LovePlusModelDebugAsset asset)
        {
            var variant = resolution?.DemoVariant;
            if (variant == null || asset == null ||
                asset.Entry.component_role != "head_accessory" ||
                variant.accessory_host_bone_slot < 0 ||
                variant.external_component_ids == null ||
                !variant.external_component_ids.Contains(
                    asset.Entry.id,
                    StringComparer.Ordinal))
            {
                return -1;
            }
            return variant.accessory_host_bone_slot;
        }

        private int BindExternalComponent(
            LovePlusLoadedDebugModel component,
            int hostBoneSlot = -1)
        {
            component.Container.GetComponent<LovePlusNativeFaceColorController>()?.UseState(gazeState);
            if (hostBoneSlot >= 0)
            {
                loaded.AttachRigidComponent(
                    component.Container,
                    hostBoneSlot);
            }
            else
            {
                loaded.BindSkinnedComponent(component.Container);
            }
            return hostBoneSlot;
        }

        private static string ModelIdFromComponentPath(string componentPath)
        {
            if (string.IsNullOrWhiteSpace(componentPath))
            {
                return null;
            }
            var normalized = componentPath.Replace('\\', '/');
            var segments = normalized.Split('/');
            var package = segments.LastOrDefault(value =>
                value.StartsWith("Package_", StringComparison.Ordinal));
            var file = Path.GetFileNameWithoutExtension(normalized);
            return string.IsNullOrWhiteSpace(package) || string.IsNullOrWhiteSpace(file)
                ? null
                : package + "/" + file;
        }

        private void AttachItemMotion(LovePlusLoadedDebugModel component, uint selector)
        {
            if (component?.Container == null || (selector != 166u && selector != 167u && selector != 168u))
                return;
            // i_00010.mot is binary ("kind": "bytes" in rom-index.json), where
            // LovePlusRomDirectStore.LoadTextAsset returns an empty TextAsset.
            // Use LoadBytes so ROM direct store, loose store, and AssetBundles all work.
            var bytes = LovePlus.Content.LovePlusResources.LoadBytes("LovePlusDemo/Animations/i_00010");
            if (bytes == null || bytes.Length == 0)
                return;
            var bones = component.Container.GetComponent<LovePlusModelIdentity>()?.BoneTransforms();
            if (bones == null || bones.Count == 0)
                return;
            var package = selector == 166u ? "Package_02435" : selector == 167u ? "Package_02436" : "Package_02437";
            var entry = new LovePlusAnimationPackEntry
            {
                id = $"{package}/i_00010",
                name = "i_00010",
                format = "MOT",
                package = package
            };
            var player = LovePlusAnimationRuntimePlayer.Create(entry, bytes);
            player.Loop = true;
            player.Speed = 1f;
            player.Bind(bones);
            if (itemMotionPlayers.TryGetValue(component, out var previous))
                previous.Dispose(false);
            itemMotionPlayers[component] = player;
        }

        private void HideBaseRolesFor(
            string componentRole,
            string componentId = null,
            bool fromItem = false)
        {
            if (loaded == null)
            {
                return;
            }
            void Hide(string role)
            {
                loaded.SetRoleVisible(role, false);
                if (fromItem) baseRolesHiddenByItems.Add(role);
            }
            switch (componentRole)
            {
                case "clothing_body":
                case "clothing_upper":
                    Hide("body");
                    break;
                case "clothing_lower":
                    var indexedRole = IndexedLowerRole(componentId);
                    if (indexedRole != null)
                    {
                        Hide(indexedRole);
                        break;
                    }
                    foreach (var role in new[]
                             {
                                 "lower_00",
                                 "lower_01",
                                 "lower_02",
                                 "lower_03",
                                 "lower_04",
                                 "lower_05",
                                 "lower_06"
                             })
                    {
                        Hide(role);
                    }
                    break;
                case "hair":
                    Hide("hair");
                    break;
                case "face":
                    Hide("face");
                    break;
                case "neck_accessory":
                    Hide("neck_accessory");
                    break;
            }
        }

        private void RestoreBaseRolesNoLongerHiddenByItems()
        {
            if (loaded == null || baseRolesHiddenByItems.Count == 0) return;
            var covered = new HashSet<string>(StringComparer.Ordinal);
            if (publishedClothSources.HasValue)
            {
                covered.Add("body");
                for (var index = 0; index < 7; index++) covered.Add($"lower_{index:00}");
            }
            foreach (var component in fashionComponents)
            {
                var role = component?.Asset?.Entry?.component_role;
                if (string.IsNullOrEmpty(role)) continue;
                switch (role)
                {
                    case "clothing_body":
                    case "clothing_upper":
                        covered.Add("body");
                        break;
                    case "clothing_lower":
                        var indexed = IndexedLowerRole(component.Asset.Entry.id);
                        if (indexed != null) covered.Add(indexed);
                        else for (var index = 0; index < 7; index++) covered.Add($"lower_{index:00}");
                        break;
                    case "hair":
                    case "face":
                    case "neck_accessory":
                        covered.Add(role);
                        break;
                }
            }
            foreach (var role in baseRolesHiddenByItems.ToArray())
            {
                if (covered.Contains(role)) continue;
                loaded.SetRoleVisible(role, true);
                baseRolesHiddenByItems.Remove(role);
            }
        }

        private static string IndexedLowerRole(string componentId)
        {
            var file = Path.GetFileNameWithoutExtension(componentId);
            for (var index = 0; index <= 6; index++)
            {
                var role = $"lower_{index:00}";
                if (!string.IsNullOrWhiteSpace(file) &&
                    file.EndsWith($"_{index:00}", StringComparison.Ordinal))
                {
                    return role;
                }
            }
            return null;
        }

        private async Task ApplyExternalComponentsAsync(
            IReadOnlyList<ComponentRequest> assets,
            string loadingStatus,
            string completedStatus)
        {
            if (assets == null || loaded == null)
            {
                return;
            }
            await RunLoadOperationAsync(
                $"{loadingStatus} ({assets.Count} 个组件)",
                async (generation, token) =>
                {
                    var pending = new List<LovePlusLoadedDebugModel>();
                    var desired = new List<LovePlusLoadedDebugModel>();
                    try
                    {
                        foreach (var request in assets)
                        {
                            token.ThrowIfCancellationRequested();
                            var asset = request.Asset;
                            var existing = itemComponents.FirstOrDefault(pair =>
                                pair.Value.Asset.Entry.id == asset.Entry.id &&
                                pair.Value.HostBoneSlot == request.HostBoneSlot &&
                                pair.Value.AuxiliaryPackage == request.AuxiliaryPackage).Key;
                            if (existing != null)
                            {
                                desired.Add(existing);
                                continue;
                            }
                            var component = await LovePlusLoadedDebugModel.LoadAsync(
                                asset,
                                parent,
                                parent.gameObject.layer,
                                token, textureLibrary: textureLibrary, activateWhenReady: false, modelCache: componentCache, textureCache: originalTextureCache, productionMode: true);
                            pending.Add(component);
                            if (generation != loadGeneration ||
                                token.IsCancellationRequested ||
                                !active || loaded == null)
                            {
                                throw new OperationCanceledException(token);
                            }
                            BindExternalComponent(component, request.HostBoneSlot);
                            component.ApplyReferencePose(false);
                            if (request.IsItem)
                            {
                                AttachItemMotion(component, request.Selector);
                                // 0x5bdfd8 (0x097f / 729) and 0x5be040 (0x1696 / 730) initialize
                                // special travel photography aura/veil props hidden ([slot+0xf0]=0).
                                if (LovePlusNativeSpecialItem.Contains(request.Selector))
                                    foreach (var renderer in component.Renderers)
                                        if (renderer != null) component.SetRendererVisible(renderer, false);
                            }
                            if (request.AuxiliaryPackage >= 0)
                            {
                                await ApplyNativeAuxiliaryAsync(component, request.AuxiliaryPackage, token);
                            }
                            desired.Add(component);
                        }
                        // Reconcile only item-origin instances, not every model
                        // of their role. Keep the previous complete publication
                        // alive until the new transaction is ready to reveal.
                        foreach (var old in itemComponents.Keys.ToArray())
                        {
                            fashionComponents.Remove(old);
                            if (!desired.Contains(old)) RetireVisual(old);
                        }
                        currentPresentBoxAuxiliaryPackage = -1;
                        for (var index = 0; index < desired.Count; index++)
                        {
                            itemComponents[desired[index]] = assets[index];
                            HideBaseRolesFor(assets[index].Asset.Entry.component_role, assets[index].Asset.Entry.id, true);
                            if (assets[index].AuxiliaryPackage >= 0 &&
                                LovePlusPresentBoxRules.IsBoxSelector(assets[index].Selector))
                            {
                                currentPresentBoxAuxiliaryPackage = assets[index].AuxiliaryPackage;
                            }
                        }
                        fashionComponents.AddRange(desired);
                        RestoreBaseRolesNoLongerHiddenByItems();
                        pending.Clear();
                        ApplyPendingPresentBoxVisibility();
                        ApplyPendingCharacterItemVisibility();
                        var previousItems = currentVariantId.IndexOf(":items-", StringComparison.Ordinal);
                        if (previousItems >= 0) currentVariantId = currentVariantId.Substring(0, previousItems);
                        currentVariantId += ":items-" + string.Join(
                            "+",
                            assets.Select(value => value.Asset.Entry.id));
                        SetStatus(
                            completedStatus + ": " +
                            string.Join(
                                " + ",
                                assets.Select(value => value.Asset.Entry.id)));
                    }
                    finally
                    {
                        foreach (var component in pending)
                        {
                            component.Dispose();
                        }
                    }
                });
        }

        private bool TryGetMotionTarget(
            uint selector,
            out LovePlusMotionTargetData target)
        {
            target = null;
            if (loaded == null) return false;
            var axis = loaded.Asset.Character.character_axis;
            var variant = motionVariantByGirl[selectedGirl];
            if (performanceLibrary.Presentation.TryGetMotionTarget(selector, axis, variant, out target) &&
                target.phase_groups != null &&
                target.phase_groups.Length > 0 &&
                target.portable_distinct_phase_sequence != null &&
                target.portable_distinct_phase_sequence.Length > 0)
            {
                return true;
            }
            // 0x001fd6ec: unmapped motion selector falls back to MotionList[2].
            target = LovePlusNativeMotionCatalog.FallbackMotionList2(axis, variant);
            return target != null &&
                target.phase_groups != null &&
                target.phase_groups.Length > 0 &&
                target.portable_distinct_phase_sequence != null &&
                target.portable_distinct_phase_sequence.Length > 0;
        }

        private static IEnumerable<string> TargetClips(
            LovePlusMotionTargetData target)
        {
            foreach (var phaseIndex in target.portable_distinct_phase_sequence)
            {
                if (phaseIndex <= 0 || phaseIndex > target.phase_groups.Length)
                {
                    continue;
                }
                var phase = target.phase_groups[phaseIndex - 1];
                yield return phase.primary;
                foreach (var auxiliary in phase.auxiliaries ?? Array.Empty<string>())
                {
                    yield return auxiliary;
                }
            }
        }

        private bool TryBuildPackedMotionPhases(
            LovePlusMotionTargetData target,
            out PackedMotionPhase[] phases)
        {
            phases = Array.Empty<PackedMotionPhase>();
            if (animationLibrary == null ||
                target?.portable_distinct_phase_sequence == null)
            {
                return false;
            }
            var result = new List<PackedMotionPhase>();
            foreach (var phaseIndex in target.portable_distinct_phase_sequence)
            {
                if (phaseIndex <= 0 || phaseIndex > target.phase_groups.Length)
                {
                    return false;
                }
                var phase = target.phase_groups[phaseIndex - 1];
                var primary = animationLibrary.FindMotion(
                    target.package_id,
                    phase.primary);
                if (!IsPlayable(primary))
                {
                    return false;
                }
                var auxiliaries = (phase.auxiliaries ?? Array.Empty<string>())
                    .Select(value => animationLibrary.FindMotion(
                        target.package_id,
                        value))
                    .ToArray();
                if (auxiliaries.Any(value => !IsPlayable(value)))
                {
                    return false;
                }
                result.Add(new PackedMotionPhase
                {
                    Primary = primary,
                    Auxiliaries = auxiliaries
                });
            }
            phases = result.ToArray();
            return phases.Length > 0;
        }

        private static bool IsPlayable(LovePlusAnimationPackEntry entry) =>
            entry != null && entry.status == "valid" && entry.format == "MOT";

        private void StartPackedMotionPhase()
        {
            if (loaded == null ||
                packedMotionPhaseIndex < 0 ||
                packedMotionPhaseIndex >= packedMotionPhases.Length)
            {
                return;
            }
            var generation = packedMotionGeneration;
            DisposeMotionPlayers(restorePresentation: false);
            if (generation != packedMotionGeneration)
            {
                return;
            }
            var phase = packedMotionPhases[packedMotionPhaseIndex];
            loaded.Presentation.ExternalBodyDriven = true;
            foreach (var animation in
                     loaded.Container.GetComponentsInChildren<Animation>(true))
            {
                animation.Stop();
            }
            var character = loaded.Asset.Character.id;
            var bundle = animationLibrary.CharacterBundle(character);
            var skeletonFile = animationLibrary.CharacterSkeletonFile(character);
            if (bundle == null || skeletonFile == null ||
                skeletonFile.Status != LovePlusContentFileStatus.Available)
            {
                throw new InvalidDataException(
                    "当前角色的外部 BONE 骨架不可用。");
            }
            var skeleton = animationLibrary.PreparedSkeleton(character);
            var slotBoneIds = skeleton.Bones.Select(value => value.Id).ToArray();
            loaded.RestoreReferencePose();
            motionPlayer = animationLibrary.CreatePlayer(phase.Primary);
            void BindMotion(LovePlusAnimationRuntimePlayer player)
            {
                if (loaded.ActiveControllerBones != null) player.Bind(loaded.ActiveControllerBones);
                else player.Bind(loaded.Container, slotBoneIds, bundle.bone_id_aliases, skeleton);
            }
            BindMotion(motionPlayer);
            foreach (var entry in phase.Auxiliaries)
            {
                loaded.RestoreReferencePose();
                var player = animationLibrary.CreatePlayer(entry);
                BindMotion(player);
                auxiliaryPlayers.Add(player);
            }
            loaded.RestoreReferencePose();
            motionPlayer.Loop = false;
            motionPlayer.SeekNormalized(0f);
            foreach (var player in auxiliaryPlayers)
            {
                player.Loop = false;
                player.SeekNormalized(0f);
            }
            currentMotion =
                $"LPAP {phase.Primary.name} " +
                $"{packedMotionPhaseIndex + 1}/{packedMotionPhases.Length}";
            NotifyChanged();
        }

        private void BeginMotionTransition(int milliseconds)
        {
            CancelMotionTransition();
            if (milliseconds <= 0 || motionPlayer == null || loaded == null) return;
            outgoingMotionPlayers = new[] { motionPlayer }.Concat(auxiliaryPlayers).ToArray();
            loaded.RestoreReferencePose();
            foreach (var player in outgoingMotionPlayers) player.SampleCurrentPose();
            motionPoseBlend = new LovePlusNativePoseBlend(loaded.Container);
            motionPoseBlend.CapturePrevious();
            motionBlendElapsedSeconds = 0f;
            motionBlendDurationSeconds = milliseconds * .001f;
            motionPlayer = null;
            auxiliaryPlayers.Clear();
        }

        private void CancelMotionTransition(bool releaseRegionResources = true)
        {
            if (outgoingMotionPlayers != null)
                foreach (var player in outgoingMotionPlayers) DisposeNativeMotionPlayer(player, false, releaseRegionResources);
            outgoingMotionPlayers = null;
            motionPoseBlend = null;
        }

        private void ResetPackedMotionPlayback(bool restorePresentation, bool preserveTransition = false)
        {
            if (!preserveTransition) CancelMotionTransition();
            packedMotionGeneration++;
            packedMotionPhases = Array.Empty<PackedMotionPhase>();
            packedMotionPhaseIndex = -1;
            packedMotionWrap = false;
            packedMotionComplete = false;
            DisposeMotionPlayers(restorePresentation);
        }

        private void DisposeMotionPlayers(bool restorePresentation = true, bool releaseRegionResources = true)
        {
            foreach (var player in auxiliaryPlayers)
            {
                DisposeNativeMotionPlayer(player, true, releaseRegionResources);
            }
            auxiliaryPlayers.Clear();
            if (motionPlayer != null)
            {
                DisposeNativeMotionPlayer(motionPlayer, true, releaseRegionResources);
                motionPlayer = null;
            }
            if (restorePresentation && loaded != null)
            {
                loaded.Presentation.ExternalBodyDriven = false;
            }
        }

        private void DisposeNativeMotionPlayer(LovePlusAnimationRuntimePlayer player, bool restorePose, bool releaseRegionResources = true)
        {
            if (releaseRegionResources)
                motionRegions?.ReleaseResourceGroup(LovePlusNativeSkirtState.ResourceId(player.Entry.id) & 0xffff0000u);
            player.Dispose(restorePose);
        }

        private void ClearFashionComponents()
        {
            appliedFashionTexturePaths.Clear();
            foreach (var component in fashionComponents)
            {
                RetireVisual(component);
            }
            fashionComponents.Clear();
            foreach (var propPlayer in itemMotionPlayers.Values) propPlayer.Dispose(false);
            itemMotionPlayers.Clear();
            baseRolesHiddenByItems.Clear();
            currentHairResolution = null;
            currentHairAuxiliaryPackage = -1;
            currentPresentBoxAuxiliaryPackage = -1;
            PresentBoxVisibilityChanged?.Invoke(false);
        }

        private void RemoveFashionComponentsForRole(
            string componentRole,
            string componentId = null)
        {
            var indexedLowerRole = componentRole == "clothing_lower"
                ? IndexedLowerRole(componentId)
                : null;
            for (var index = fashionComponents.Count - 1;
                 index >= 0;
                 index--)
            {
                var component = fashionComponents[index];
                if (component?.Asset?.Entry?.component_role != componentRole ||
                    (indexedLowerRole != null &&
                     IndexedLowerRole(component.Asset.Entry.id) != indexedLowerRole))
                {
                    continue;
                }
                RetireVisual(component);
                fashionComponents.RemoveAt(index);
            }
        }

        private void UnloadModel()
        {
            if (loaded == null)
            {
                return;
            }
            // Clear and actor changes dispose the owner first. Only the visual is replaced here.
            motionRegions?.DetachVisual();
            loaded.Presentation.MotionRegionControlRequested -= SetMotionRegionControl;
            loaded.Presentation.NativeBodyMotionStarted -= PublishNativeMotionStart;
            RetireVisual(loaded);
            loaded = null;
        }

        private void PublishNativeMotionStart(int motionListIndex)
        {
            boundMotion?.RecordStart(motionListIndex);
            NativeBodyMotionStarted?.Invoke(motionListIndex);
        }

        private LovePlusAnimationRuntimePlayer CreateRegionMotionPlayer(string id)
        {
            var entry = animationLibrary?.Find(id);
            if (!IsPlayable(entry)) throw new InvalidDataException("Region MOT is unavailable: " + id);
            var character = loaded.Asset.Character.id;
            var bundle = animationLibrary.CharacterBundle(character);
            var file = animationLibrary.CharacterSkeletonFile(character);
            if (bundle == null || file == null || file.Status != LovePlusContentFileStatus.Available)
                throw new InvalidDataException("Region MOT reference skeleton is unavailable.");
            var skeleton = animationLibrary.PreparedSkeleton(character);
            loaded.RestoreReferencePose();
            var player = animationLibrary.CreatePlayer(entry);
            try
            {
                if (loaded.ActiveControllerBones != null) player.Bind(loaded.ActiveControllerBones);
                else player.Bind(loaded.Container, skeleton.Bones.Select(bone => bone.Id).ToArray(),
                    bundle.bone_id_aliases, skeleton);
                player.Loop = false;
                return player;
            }
            catch
            {
                player.Dispose(false);
                throw;
            }
        }

        private void CancelLoad()
        {
            loadGeneration++;
            if (loadCancellation == null)
            {
                return;
            }
            loadCancellation.Cancel();
            loadCancellation.Dispose();
            loadCancellation = null;
        }

        private void SetFallbackVisible(bool value)
        {
            fallbackAvatar.SetVisualVisible(value);
        }

        private static bool TryEncapsulateBounds(
            IReadOnlyList<Renderer> renderers,
            out Bounds bounds)
        {
            bounds = default;
            if (renderers == null || renderers.Count == 0)
            {
                return false;
            }
            bounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Count; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }
            return true;
        }

        private void SetStatus(string value, bool error = false)
        {
            using var profile = StatusMarker.Auto();
            status = (error ? "ERROR: " : string.Empty) + value;
            Debug.Log("LOVEPLUS_EXTERNAL_MODEL_COMMAND: " + status);
            NotifyChanged();
        }

        private void NotifyChanged() => Changed?.Invoke();

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(
                    nameof(LovePlusExternalModelCommandSession));
            }
        }
    }
}
