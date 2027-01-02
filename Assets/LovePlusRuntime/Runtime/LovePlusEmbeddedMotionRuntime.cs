using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LovePlus.Models;
using UnityEngine;

namespace LovePlus.Scenario
{
    // Embedded GLB supplies geometry/reference bones. Original MOT data supplies
    // the exact same clocks and samples as the external renderer. Imported GLB
    // clip lengths and Unity's independent animation clock are not authoritative.
    public sealed class LovePlusEmbeddedMotionRuntime : IDisposable, IScenarioMotionTaskWaitOwner
    {
        private struct Pose
        {
            public Transform Bone;
            public Vector3 Position, Scale;
            public Quaternion Rotation;
            public static Pose Read(Transform bone) => new Pose
            { Bone = bone, Position = bone.localPosition, Scale = bone.localScale, Rotation = bone.localRotation };
            public void Apply()
            { Bone.localPosition = Position; Bone.localRotation = Rotation; Bone.localScale = Scale; }
        }
        private GameObject root;
        private IReadOnlyDictionary<int, Transform> bones;
        private Pose[] reference;
        private readonly LovePlusMotionPlaybackQueue queue = new LovePlusMotionPlaybackQueue();
        private LovePlusNativeMotionManagerState manager = new LovePlusNativeMotionManagerState();
        private TextAsset archiveAsset;
        private ZipArchive archive;
        private Dictionary<string, string> facialEntryFullNames;
        private readonly Dictionary<string, LovePlusAnimationRuntimePlayer> facialPlayers =
            new Dictionary<string, LovePlusAnimationRuntimePlayer>(StringComparer.Ordinal);
        private LovePlusAnimationRuntimePlayer player, previous;
        private LovePlusNativePoseBlend blend;
        private LovePlusMotionTargetData target;
        private LovePlusMotionPlaybackRequest delayed;
        private float delay;
        private int generation, phase;
        private bool returningToStandby;
        public bool ConsumeQueuedFaceOnStart { get; private set; }
        public bool ReturningToStandbyOnStart { get; private set; }
        public LovePlusNativeMotionOwnerState Owner { get; private set; }
        public LovePlusNativeMotionRegionPlayer Regions { get; } = new LovePlusNativeMotionRegionPlayer();
        public int CharacterAxis { get; set; }
        public int ModelVariantAxis { get; set; }
        public bool AutoReturn { get => manager.AutoReturn; set => manager.AutoReturn = value; }
        public uint Selector => queue.CurrentSelector;
        public bool HasQueued => queue.HasQueued;
        public uint QueuedSelector => queue.QueuedSelector;
        public bool Complete => delayed == null && !queue.HasQueued && (Owner?.Complete ?? true);
        public bool NaturallyComplete => delayed == null && !queue.HasQueued && (Owner?.NaturallyComplete ?? true);
        public bool PollMotionCompletion(bool requestRelease)
        {
            if (delayed != null) return false;
            if (Owner?.Complete ?? true) return !queue.HasQueued;
            if (requestRelease) Owner.ReleasePhase();
            return false;
        }
        public bool PollNativeMotionRelease()
        {
            if (manager == null || delayed != null) return false;
            // This runtime owns the wrapper for its entire lifetime. If its
            // Unity model goes away, 730cf4 is ready but the queue still gates 1fca4c.
            return root == null ? !queue.HasQueued : PollMotionCompletion(true);
        }
        public LovePlusMotionTargetData Target => target;
        public uint CurrentNativeBodyResource =>
            Owner != null && target?.phase_groups != null &&
            Owner.Phase >= 1 && Owner.Phase <= target.phase_groups.Length
                ? target.phase_groups[Owner.Phase - 1].native_resource
                : 0u;
        public float CurrentBodyFrame => Owner?.Frame ?? 0f;
        // Rebind and MOT creation are synchronous. Delay and phase clocks are
        // separate: a delayed request may pass state7 before its first frame.
        public bool IsModelTaskReady => root != null;
        public bool IsCurrentMotionResource(short selector) => LovePlusNativeMotionCatalog.IsCurrentResource(target, selector);
        public bool IsMotionResourceReady(short selector) => IsCurrentMotionResource(selector) && player != null;
        public string ClipName => player?.Entry.name ?? string.Empty;
        public float DurationSeconds => player?.DurationSeconds ?? 0;
        public float ElapsedSeconds { get; private set; }
        public bool HasDelayedStart => delayed != null;
        public float DelayRemainingMilliseconds => delayed == null ? 0 : delay;
        public event Action<uint> MotionStarted;
        public event Action<bool> QueuedFacePrepared;
        public event Action<bool> IdleChanged;
        public Action<bool, Func<float>, bool> ConfigureScriptIdle { private get; set; }
        public Action<ScenarioGameState> BindScriptProcessRandom { private get; set; }
        public event Action<bool> FrameEnded;

        public LovePlusEmbeddedMotionRuntime(GameObject root, IReadOnlyDictionary<string, int> identities)
        {
            Rebind(root, identities);
        }

        public void Rebind(GameObject root, IReadOnlyDictionary<string, int> identities)
        {
            ReleaseFacialPlayers();
            var oldPrimary = player?.Entry.id;
            var oldPrevious = previous?.Entry.id;
            player?.Dispose(false);
            previous?.Dispose(false);
            player = previous = null;
            this.root = root;
            bones = root.GetComponentsInChildren<Transform>(true)
                .Where(bone => identities.ContainsKey(bone.name)).GroupBy(bone => identities[bone.name])
                .ToDictionary(group => group.Key, group => group.First());
            reference = bones.Values.Select(Pose.Read).ToArray();
            Regions.RebindVisual(root, Create, nativeSkirt: true);
            if (oldPrimary != null) player = Create(oldPrimary);
            if (oldPrevious != null)
            {
                previous = Create(oldPrevious);
                var correctArm = blend?.CorrectsLeftArm == true;
                blend = new LovePlusNativePoseBlend(root);
                blend.RestoreArmTransition(previous, player, correctArm);
            }
            if (Owner != null)
            {
                Sample();
                blend?.ApplyArmTransition();
            }
        }

        private void RestoreReference()
        {
            foreach (var pose in reference) pose.Apply();
        }

        private LovePlusAnimationRuntimePlayer Create(string key)
        {
            EnsureArchive();
            var entry = archive.GetEntry(key.Substring(4)) ?? throw new InvalidDataException("No original embedded MOT: " + key);
            byte[] bytes;
            using (var input = entry.Open())
            using (var output = new MemoryStream()) { input.CopyTo(output); bytes = output.ToArray(); }
            var result = LovePlusAnimationRuntimePlayer.Create(new LovePlusAnimationPackEntry
            { id = key, name = Path.GetFileNameWithoutExtension(entry.Name), format = "MOT", status = "valid" }, bytes);
            var live = bones.Values.Select(Pose.Read).ToArray();
            try { RestoreReference(); result.Bind(bones); }
            finally { foreach (var pose in live) pose.Apply(); }
            return result;
        }

        private void EnsureArchive()
        {
            if (archive != null) return;

            const string motionArchiveResource = "LovePlusDemo/Characters/NativeMotions";
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (!LovePlus.Content.LovePlusResources.TryOpenReadStream(motionArchiveResource, out var stream))
                    break;
                try
                {
                    archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
                    return;
                }
                catch (Exception error)
                {
                    stream.Dispose();
                    if (attempt == 0 && LovePlus.Content.LovePlusResources.InvalidateReadStreamCache(motionArchiveResource))
                    {
                        Debug.LogWarning($"[LovePlusEmbeddedMotionRuntime] Corrupted motion stream cache invalidated; retrying: {error.Message}");
                        continue;
                    }
                    Debug.LogWarning($"[LovePlusEmbeddedMotionRuntime] Failed to open streamed motion archive; falling back to memory load: {error.Message}");
                    break;
                }
            }

            var raw = LovePlus.Content.LovePlusResources.LoadBytes(motionArchiveResource);
            if (raw == null) throw new InvalidDataException("Embedded original MOT archive is missing.");
            archive = new ZipArchive(new MemoryStream(raw, false), ZipArchiveMode.Read);
        }

        // Packaged Mecanim clips have no Legacy curves in a Player. Toggling
        // AnimationClip.legacy after loading cannot recover those curves.
        // Facial MOTs are static poses and already ship in this actor's archive.
        public void SampleFacialPose(string clipName)
        {
            if (!facialPlayers.TryGetValue(clipName, out var facial))
            {
                EnsureArchive();
                var name = clipName + ".mot";
                var fullName = ResolveFacialEntryFullName(name) ??
                    throw new InvalidDataException("No original embedded facial MOT: " + clipName);
                facial = Create("mot:" + fullName);
                facialPlayers.Add(clipName, facial);
            }
            facial.SampleFrame(0);
        }

        private string ResolveFacialEntryFullName(string fileName)
        {
            if (facialEntryFullNames != null)
                return facialEntryFullNames.TryGetValue(fileName, out var cached) ? cached : null;
            var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
            var duplicates = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (lookup.ContainsKey(entry.Name))
                    duplicates.Add(entry.Name);
                else
                    lookup[entry.Name] = entry.FullName;
            }
            foreach (var dup in duplicates)
                lookup.Remove(dup);
            facialEntryFullNames = lookup;
            return lookup.TryGetValue(fileName, out var fullName) ? fullName : null;
        }

        private void ReleaseFacialPlayers()
        {
            foreach (var player in facialPlayers.Values) player.Dispose(false);
            facialPlayers.Clear();
        }

        public void ResetPlayback()
        {
            queue.Cancel();
            delayed = null;
            Owner = null;
            blend = null;
            target = null;
            returningToStandby = false;
            manager = new LovePlusNativeMotionManagerState();
            DisposePlayer(ref previous);
            DisposePlayer(ref player);
            RestoreReference();
            ElapsedSeconds = 0;
        }

        public void Request(uint selector, bool queued, IReadOnlyList<uint> arguments, bool appendToQueue = false,
            ScenarioRuntime scriptProcess = null, bool force = false)
        {
            if (!queued) returningToStandby = false;
            manager.AutoReturn = true;
            var mapped = LovePlusNativeMotionCatalog.Target(selector, CharacterAxis, ModelVariantAxis);
            if (mapped == null && scriptProcess != null) return;
            if (mapped == null) throw new ArgumentOutOfRangeException(nameof(selector));
            if (queued && (!appendToQueue || !queue.HasQueued))
                manager.Queue(new LovePlusMotionPlaybackRequest(selector, arguments, true, appendToQueue).PostTransitionWaitMilliseconds);
            var request = queue.Request(selector, arguments, queued, appendToQueue, scriptProcess);
            if (request != null) Schedule(request, force);
        }

        public bool PlayClip(string name, bool loop)
        {
            var key = LovePlusNativeSkirtState.AnimationNamed(name);
            if (key == null) return false;
            var resource = LovePlusNativeSkirtState.ResourceId(key);
            var mapped = new LovePlusMotionTargetData
            {
                native_motion_list_index = -1, property_raw_u16 = loop ? 1 : 0,
                phase_groups = new[] { new LovePlusMotionPhaseGroupData
                { native_resource = resource, native_duration = LovePlusNativeSkirtState.Duration(resource) } }
            };
            manager.AutoReturn = false;
            Start(queue.Request(0, new uint[] { 0, 0 }, false), mapped);
            return true;
        }

        private void Schedule(LovePlusMotionPlaybackRequest request, bool force = false)
        {
            var mapped = LovePlusNativeMotionCatalog.Target(request.Selector, CharacterAxis, ModelVariantAxis);
            delayed = null;
            if (request.IsQueued || returningToStandby) QueuedFacePrepared?.Invoke(returningToStandby);
            if (!force && Owner != null && mapped.native_motion_list_index == target.native_motion_list_index) return;
            if (request.ScriptProcess != null)
            {
                var gameState = request.ScriptProcess.GameState;
                manager.BindProcessRandom(bound => (int)gameState.NextRandom((uint)bound));
                BindScriptProcessRandom?.Invoke(gameState);
                manager.Select(request.Selector, mapped.native_auto_idle, force);
                ConfigureScriptIdle?.Invoke(mapped.native_auto_idle && !force,
                    gameState.NextRandomUnitFloat, mapped.native_auto_idle && force);
            }
            // 0x1fd7c8 sets +28 even for a zero deadline. Starting here would
            // make later face commands in the same VM batch take the wrong path.
            delayed = request;
            delay = Math.Max(0, request.StartDelayMilliseconds);
        }

        private void Start(LovePlusMotionPlaybackRequest request, LovePlusMotionTargetData mapped = null)
        {
            target = mapped ?? LovePlusNativeMotionCatalog.Target(request.Selector, CharacterAxis, ModelVariantAxis);
            DisposePlayer(ref previous);
            previous = request.BlendMilliseconds > 0 ? player : null;
            if (previous == null) DisposePlayer(ref player);
            player = null;
            Owner = new LovePlusNativeMotionOwnerState(target.property_raw_u16,
                index => target.phase_groups[index - 1].native_duration);
            Owner.DescriptorRebuilt += () => Regions.NotifyAutomaticBody(
                LovePlusNativeSkirtState.Animation(target.phase_groups[Owner.Phase - 1].native_resource),
                LovePlusNativeAutoUpperPolicy.InternalBlendMilliseconds, frame: Owner.Frame);
            if (previous != null)
            {
                Owner.BeginBlend(request.BlendMilliseconds, previous.DurationFrames, previous.CurrentFrame);
                blend = new LovePlusNativePoseBlend(root);
            }
            else blend = null;
            phase = 0;
            generation++;
            BindPhase();
            blend?.PrepareArmTransition(previous, player, Owner.PreviousFrame, Regions.States[0].Selector);
            Regions.NotifyAutomaticBody(player.Entry.id, request.BlendMilliseconds,
                previous?.Entry.id, Owner.Frame, Owner.PreviousFrame);
            if (request.ScriptProcess == null)
            {
                manager.Select(request.Selector, target.native_auto_idle);
                IdleChanged?.Invoke(target.native_auto_idle);
            }
            if (request.IsQueued) manager.StartedQueued(queue.Next?.PostTransitionWaitMilliseconds ?? request.PostTransitionWaitMilliseconds);
            ElapsedSeconds = 0;
            Sample();
            ConsumeQueuedFaceOnStart = request.IsQueued || returningToStandby;
            ReturningToStandbyOnStart = returningToStandby;
            returningToStandby = false;
            request.RecordStart(target.native_motion_list_index);
            MotionStarted?.Invoke(request.Selector);
        }

        private void BindPhase()
        {
            DisposePlayer(ref player);
            phase = Owner.Phase;
            player = Create(LovePlusNativeSkirtState.Animation(target.phase_groups[phase - 1].native_resource));
        }

        public void Tick(float seconds)
        {
            seconds = Math.Max(0, seconds);
            if (delayed?.ScriptProcess?.Status == ScenarioRuntimeStatus.Faulted) delayed = null;
            if (delayed != null)
            {
                delay -= seconds * 1000;
                if (delay <= 0 && IsModelTaskReady && Owner?.Blending != true && !Regions.IsTransitioning)
                {
                    var request = delayed;
                    delayed = null;
                    Start(request);
                }
            }
            Regions.RestoreBasePose();
            if (Owner != null)
            {
                ElapsedSeconds += seconds;
                if (manager.Tick((int)(seconds * 1000), Owner, delayed != null, queue.Next?.InterruptAfterMilliseconds ?? 0))
                {
                    if (queue.HasQueued) Schedule(queue.CompleteCurrent());
                    else if (manager.AutoReturn)
                    {
                        var standby = manager.StandbySelector;
                        manager.ReturnToStandby();
                        returningToStandby = true;
                        Schedule(queue.Request(standby, new uint[] { 1000, standby }, false));
                    }
                }
                var revision = Owner.Revision;
                Owner.Tick(LovePlusNativeMotionTiming.ClampAnimationStep(seconds) * 1000);
                if (revision != Owner.Revision) generation++;
                if (phase != Owner.Phase) BindPhase();
                Sample();
            }
            Regions.Tick(seconds, player?.Entry.id, Owner?.Frame ?? 0, Owner?.Blending == true,
                previous?.Entry.id, Owner?.PreviousFrame ?? 0, Owner?.PreviousWeight ?? 0, generation, true);
            blend?.ApplyArmTransition();
            root.GetComponent<LovePlusNativePhysicsController>()?.SetPartAnimationDriven(2, Regions.SkirtAnimationDriven);
            FrameEnded?.Invoke(delayed != null);
        }

        public void RequestRegion(ScenarioMotionRegion region, IReadOnlyList<uint> arguments) =>
            Regions.RequestRegion(region, arguments, player?.Entry.id, Owner?.Frame ?? 0);

        private void Sample()
        {
            if (!Owner.HasPrevious) { DisposePlayer(ref previous); blend = null; }
            if (previous != null)
            {
                RestoreReference();
                previous.SampleFrame(Owner.PreviousFrame);
                blend.CapturePrevious();
                RestoreReference();
            }
            player.SampleFrame(Owner.Frame);
            blend?.Apply(1f - Owner.PreviousWeight);
        }

        // Debug transport only; not a script command or a second animation clock.
        public void SeekNormalized(float normalized)
        {
            if (Owner == null || player == null) return;
            Regions.RestoreBasePose();
            Owner.Frame = Mathf.Clamp01(normalized) * player.DurationFrames;
            Owner.Flags = 2;
            generation++;
            Sample();
            Regions.Tick(0, player.Entry.id, Owner.Frame, Owner.Blending, previous?.Entry.id,
                Owner.PreviousFrame, Owner.PreviousWeight, generation, true);
            blend?.ApplyArmTransition();
        }

        private void DisposePlayer(ref LovePlusAnimationRuntimePlayer value)
        {
            if (value == null) return;
            Regions.ReleaseResourceGroup(LovePlusNativeSkirtState.ResourceId(value.Entry.id) & 0xffff0000u);
            value.Dispose(false);
            value = null;
        }

        public void Dispose()
        {
            ReleaseFacialPlayers();
            Regions.Dispose();
            DisposePlayer(ref player);
            DisposePlayer(ref previous);
            archive?.Dispose();
            archive = null;
            facialEntryFullNames = null;
            if (archiveAsset != null) Resources.UnloadAsset(archiveAsset);
            archiveAsset = null;
        }
    }
}
