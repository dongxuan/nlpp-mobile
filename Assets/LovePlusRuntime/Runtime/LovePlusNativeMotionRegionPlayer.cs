using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;

namespace LovePlus.Models
{
    public sealed class LovePlusNativeMotionRegionPlayer : IDisposable
    {
        private sealed class Resource
        {
            public uint resource;
            public string animation;
            public int duration;
        }

        private sealed class Document
        {
            public string schema;
            public Resource[][] regions;
        }

        private struct Pose
        {
            public Vector3 Position, Scale;
            public Quaternion Rotation;
            public static Pose Read(Transform bone) => new Pose
            {
                Position = bone.localPosition, Rotation = bone.localRotation, Scale = bone.localScale
            };
            public void Apply(Transform bone)
            {
                bone.localPosition = Position;
                bone.localRotation = Rotation;
                bone.localScale = Scale;
            }
            public static Pose Blend(Pose first, Pose second, float weight) => new Pose
            {
                Position = Vector3.LerpUnclamped(first.Position, second.Position, weight),
                Scale = Vector3.LerpUnclamped(first.Scale, second.Scale, weight),
                Rotation = LovePlusNativePoseBlend.Rotation(first.Rotation, second.Rotation, weight)
            };
        }

        private sealed class Request
        {
            public int Selector;
            public float Blend;
            public int Delay;
        }

        private static Document data;
        private readonly Request[] requests = new Request[2];
        private readonly Dictionary<string, LovePlusAnimationRuntimePlayer> players =
            new Dictionary<string, LovePlusAnimationRuntimePlayer>(StringComparer.Ordinal);
        private readonly Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose> basePose =
            new Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose>();
        private readonly Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose> firstPose =
            new Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose>();
        private readonly Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose> secondPose =
            new Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose>();
        private readonly Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose> referencePose =
            new Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose>();
        private readonly HashSet<string> usedResourcesScratch = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> stalePlayerKeysScratch = new List<string>(8);
        private readonly LovePlusNativeMotionRegionState.Descriptor skirtBodyDescriptorScratch =
            new LovePlusNativeMotionRegionState.Descriptor
            {
                First = new LovePlusNativeMotionRegionState.Clock(),
                Second = new LovePlusNativeMotionRegionState.Clock(),
            };
        private GameObject root;
        private Func<string, LovePlusAnimationRuntimePlayer> factory;
        private LovePlusNativeSkirtState skirt;
        public LovePlusNativeAutoUpperState AutomaticUpper { get; }
        public LovePlusNativeMotionRegionState[] States { get; }
        public bool IsTransitioning => States[0].Transitioning || States[1].Transitioning;
        // A delayed 595 already owns the next lower selection.
        public LovePlusNativeMotionRegionState SkinshipLowerMotion =>
            root != null && root.activeInHierarchy && factory != null && requests[1] == null ? States[1] : null;
        public bool HasPendingRequest => requests[0] != null || requests[1] != null;
        public bool SkirtAnimationDriven => skirt?.AnimationDriven == true;
        public LovePlusNativeMotionRegionState.Descriptor SkirtDescriptor => skirt?.Descriptor;
        public LovePlusNativeMotionRegionState.Descriptor HandDescriptor { get; private set; }

        public LovePlusNativeMotionRegionPlayer()
        {
            if (data == null)
            {
                var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusDemo/NativeMotionRegions");
                data = asset == null ? null : JsonConvert.DeserializeObject<Document>(asset.text);
                if (data?.schema != "loveplus-native-motion-regions-v1" || data.regions?.Length != 2)
                    throw new InvalidDataException("Original motion-region resource table is missing.");
            }
            States = data.regions.Select(region => new LovePlusNativeMotionRegionState(
                region.Select(row => row?.animation).ToArray(), key => GetPlayer(key).DurationFrames)).ToArray();
            AutomaticUpper = new LovePlusNativeAutoUpperState(key => GetPlayer(key).DurationFrames,
                LovePlusNativeAutoUpperPolicy.Excludes);
        }

        // 34 -> 3ec0a0 -> 230e94 -> 1fc468 retires the displayed actor.
        // A cached Unity model can survive that boundary, its item MOTs cannot.
        public void RetireItemPoses()
        {
            RestoreBasePose();
            AutomaticUpper.Reset();
            HandDescriptor = null;
        }

        public void ApplyFashionItems(int storyGirlAxis, IEnumerable<uint> orderedItems)
        {
            var selection = LovePlusNativeAutoUpperPolicy.SelectLayers(storyGirlAxis, orderedItems);
            // 0x5bec74 skips the request entirely for selector zero.
            if (selection.Upper != 0) AutomaticUpper.Select(data.regions[0][selection.Upper].animation);
            // 0x221050 creates a single frame-zero descriptor at owner+0x94.
            // It is not advanced by 0x223098 or cleared by 0x2237b0.
            if (selection.Hand != null)
                HandDescriptor = new LovePlusNativeMotionRegionState.Descriptor
                {
                    First = new LovePlusNativeMotionRegionState.Clock { Resource = selection.Hand, Flags = 2 },
                    Second = new LovePlusNativeMotionRegionState.Clock()
                };
        }

        public void NotifyAutomaticBody(string resource, float blendMilliseconds, string previous = null,
            float frame = 0, float previousFrame = 0) =>
            AutomaticUpper.ChangeBody(resource, blendMilliseconds, previous, frame, previousFrame);

        public void Bind(GameObject root, Func<string, LovePlusAnimationRuntimePlayer> factory, bool nativeSkirt = false)
        {
            States[1].EndSkinship();
            RebindVisual(root, factory, nativeSkirt);
        }

        // A replacement visual for the same actor keeps the lower task and its saved selector.
        internal void RebindVisual(GameObject root, Func<string, LovePlusAnimationRuntimePlayer> factory, bool nativeSkirt)
        {
            DetachVisual();
            this.root = root;
            this.factory = factory;
            if (nativeSkirt && skirt == null) skirt = new LovePlusNativeSkirtState();
        }

        public void RequestRegion(ScenarioMotionRegion region, IReadOnlyList<uint> arguments,
            string baseResource = null, float baseFrame = 0)
        {
            if (arguments == null || arguments.Count == 0) return;
            var index = region == ScenarioMotionRegion.Upper ? 0 : 1;
            int Argument(int offset, int fallback) => arguments.Count > offset ?
                unchecked((int)arguments[arguments.Count - 1 - offset]) : fallback;
            var selector = Argument(0, 0);
            var blend = Argument(1, 1000);
            if (blend < 0) blend = 1000;
            var delay = Argument(2, 0);
            if (delay > 0)
            {
                requests[index] = new Request { Selector = selector, Blend = blend, Delay = delay };
                return;
            }

            // 1fd054 / 1fcfe8 clear the delay flag and call the bound region
            // setter immediately. A model arriving later cannot receive it.
            requests[index] = null;
            if (root != null) SelectRegion(index, selector, blend, baseResource, baseFrame);
        }

        private void SelectRegion(int index, int selector, float blend, string baseResource, float baseFrame)
        {
            if ((uint)selector < data.regions[index].Length)
                States[index].Select(selector, blend, baseResource, baseFrame);
            else if (index == 1)
                // 2212cc writes the lower selector/duration even when the
                // unsigned table check prevents allocation of a new resource.
                States[index].RecordLowerSelectorWithoutResource(selector, blend);
        }

        // Called before body MOT sampling. Physics restores its own changes
        // earlier in the frame; this restores only bones changed by regions.
        public void RestoreBasePose()
        {
            foreach (var pair in basePose)
                if (pair.Key != null) pair.Value.Apply(pair.Key);
            basePose.Clear();
        }

        public void Tick(float deltaSeconds, string baseResource, float baseFrame, bool bodyBlending,
            string outgoingResource = null, float outgoingFrame = 0, float bodyWeight = 0,
            int bodyRevision = 0, bool synchronizeSkirt = true)
        {
            if (root == null || factory == null) return;
            var milliseconds = LovePlusNativeMotionTiming.ClampAnimationStep(deltaSeconds) * 1000f;
            for (var index = 0; index < States.Length; index++)
            {
                var request = requests[index];
                if (request != null)
                {
                    // 1fe648 / 1fe684 use raw, whole elapsed milliseconds,
                    // independently of the capped animation step.
                    request.Delay -= (int)(Math.Max(0f, deltaSeconds) * 1000f);
                    if (request.Delay <= 0)
                    {
                        SelectRegion(index, request.Selector, request.Blend, baseResource, baseFrame);
                        requests[index] = null;
                    }
                }
                States[index].Tick(milliseconds, baseResource, baseFrame, bodyBlending);
            }
            if (skirt != null)
            {
                var firstClock = skirtBodyDescriptorScratch.First;
                firstClock.Resource = baseResource;
                firstClock.Frame = baseFrame;
                firstClock.Flags = 2;
                var secondClock = skirtBodyDescriptorScratch.Second;
                secondClock.Resource = outgoingResource;
                secondClock.Frame = outgoingFrame;
                secondClock.Flags = 2;
                skirtBodyDescriptorScratch.Weight = bodyWeight;
                skirt.Tick(States[1], skirtBodyDescriptorScratch, bodyRevision, synchronizeSkirt);
            }
            AutomaticUpper.Tick(milliseconds);
            Render();
            if (players.Count > 0)
            {
                usedResourcesScratch.Clear();
                for (var s = 0; s < States.Length; s++)
                {
                    var descriptors = States[s].Descriptors;
                    for (var d = 0; d < descriptors.Length; d++)
                        AddDescriptorResources(descriptors[d]);
                }
                AddDescriptorResources(skirt?.Descriptor);
                AddDescriptorResources(AutomaticUpper.Descriptor);
                AddDescriptorResources(HandDescriptor);

                stalePlayerKeysScratch.Clear();
                foreach (var key in players.Keys)
                {
                    if (!usedResourcesScratch.Contains(key))
                        stalePlayerKeysScratch.Add(key);
                }
                for (var i = 0; i < stalePlayerKeysScratch.Count; i++)
                {
                    var key = stalePlayerKeysScratch[i];
                    players[key].Dispose(false);
                    players.Remove(key);
                    if (skirt != null)
                        ReleaseResourceGroup(LovePlusNativeSkirtState.ResourceId(key) & 0xffff0000u);
                }
                stalePlayerKeysScratch.Clear();
                usedResourcesScratch.Clear();
            }
        }

        private void AddDescriptorResources(LovePlusNativeMotionRegionState.Descriptor descriptor)
        {
            if (descriptor == null) return;
            if (descriptor.First.Resource != null) usedResourcesScratch.Add(descriptor.First.Resource);
            if (descriptor.Second.Resource != null) usedResourcesScratch.Add(descriptor.Second.Resource);
        }

        public void ReleaseResourceGroup(uint group)
        {
            foreach (var state in States) state.ReleaseResourceGroup(group, LovePlusNativeSkirtState.ResourceId);
            AutomaticUpper.ReleaseResourceGroup(group, LovePlusNativeSkirtState.ResourceId);
        }

        private void Render()
        {
            RenderDescriptor(skirt?.Descriptor, false, true);
            foreach (var state in States)
            {
                for (var index = 0; index < state.Descriptors.Length; index++)
                {
                    RenderDescriptor(state.Descriptors[index], index < 2);
                }
            }
            RenderDescriptor(AutomaticUpper.Descriptor, false);
            RenderDescriptor(HandDescriptor, false);
        }

        private void RenderDescriptor(LovePlusNativeMotionRegionState.Descriptor descriptor,
            bool forceIntersection, bool skirtDescriptor = false)
        {
            if (descriptor == null) return;
            ReadPose(descriptor.First, firstPose);
            ReadPose(descriptor.Second, secondPose);
            // 0x221be4 uses union for the skirt fallback (not the main
            // region rule). Missing inputs sample the model reference pose.
            var intersection = forceIntersection || (descriptor.Second.Resource != null &&
                !(skirtDescriptor && LovePlusNativeSkirtState.IsFallback(descriptor.Second.Resource)));
            foreach (var pair in firstPose)
            {
                var hasSecond = secondPose.TryGetValue(pair.Key, out var second);
                if (intersection && !hasSecond) continue;
                if (!basePose.ContainsKey(pair.Key))
                    basePose.Add(pair.Key, LovePlusAnimationRuntimePlayer.SampledBonePose.Read(pair.Key));
                LovePlusAnimationRuntimePlayer.SampledBonePose
                    .Blend(pair.Value, hasSecond ? second : referencePose[pair.Key], descriptor.Weight)
                    .Apply(pair.Key);
            }
            if (intersection) return;
            foreach (var pair in secondPose)
            {
                if (firstPose.ContainsKey(pair.Key)) continue;
                if (!basePose.ContainsKey(pair.Key))
                    basePose.Add(pair.Key, LovePlusAnimationRuntimePlayer.SampledBonePose.Read(pair.Key));
                LovePlusAnimationRuntimePlayer.SampledBonePose
                    .Blend(referencePose[pair.Key], pair.Value, descriptor.Weight)
                    .Apply(pair.Key);
            }
        }

        private void ReadPose(LovePlusNativeMotionRegionState.Clock clock,
            Dictionary<Transform, LovePlusAnimationRuntimePlayer.SampledBonePose> output)
        {
            output.Clear();
            if (clock.Resource == null) return;
            GetPlayer(clock.Resource).SamplePose(clock.Frame, output);
        }

        private LovePlusAnimationRuntimePlayer GetPlayer(string key)
        {
            if (players.TryGetValue(key, out var player)) return player;
            // Binding must read the model's reference pose, but must not leave
            // that reference pose in the currently displayed body animation.
            var live = root.GetComponentsInChildren<Transform>(true)
                .Where(bone => bone.name.StartsWith("bone_", StringComparison.Ordinal))
                .ToDictionary(bone => bone, Pose.Read);
            try
            {
                player = factory(key);
                player.ReadReferencePose((bone, position, rotation, scale) => referencePose[bone] =
                    new LovePlusAnimationRuntimePlayer.SampledBonePose
                    {
                        Position = position,
                        Rotation = rotation,
                        Scale = scale
                    });
                players.Add(key, player);
                return player;
            }
            finally
            {
                foreach (var pair in live) pair.Value.Apply(pair.Key);
            }
        }

        public void Unbind()
        {
            States[1].EndSkinship();
            DetachVisual();
        }

        internal void DetachVisual()
        {
            InvalidateControllerBindings();
            root = null;
            factory = null;
        }

        public void InvalidateControllerBindings()
        {
            RestoreBasePose();
            foreach (var player in players.Values) player.Dispose(false);
            players.Clear();
            referencePose.Clear();
        }

        public void Dispose() => Unbind();
    }
}
