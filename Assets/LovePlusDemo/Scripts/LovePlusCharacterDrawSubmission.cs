using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LovePlus.Models;
using UnityEngine;
using UnityEngine.Rendering;

namespace LovePlus.Demo
{
    // A deliberately scoped port: one character and its attached owners in
    // one ordinary character-camera pass. Not a global scene/pass emulator.
    // Native STAT remains unchanged; the common Unity queue only prevents
    // Unity's opaque/alpha classification from reordering native submissions.
    public sealed partial class LovePlusCharacterDrawSubmission : IDisposable
    {
        private Camera camera;
        private Camera secondaryCamera;
        private Camera activeRenderCamera;
        private bool cameraCallbacksSubscribed;
        private LovePlusExternalModelCommandSession.DrawOwner[] owners =
            Array.Empty<LovePlusExternalModelCommandSession.DrawOwner>();
        private Renderer[][] draws = Array.Empty<Renderer[]>();
        private readonly Dictionary<Renderer, int> savedOrders = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, int> savedLayers = new Dictionary<Renderer, int>();
        private readonly Dictionary<Material, int> savedQueues = new Dictionary<Material, int>();
        private readonly Dictionary<Material, (Vector4 range, Vector4 plane)> savedClips =
            new Dictionary<Material, (Vector4, Vector4)>();
        private readonly LovePlusCharacterClipScope actorClip = new();
        private Transform clipReference;
        private LovePlusNativeBoneMatrices clipMatrices;
        private Vector2? savedCameraRange;
        private int[] lightingOrder = Array.Empty<int>();
        private CommandBuffer depthBoundary;
        private bool depthBoundaryAttached;
        public readonly struct FoodDrawGroup
        {
            public readonly Vector3 WorldPosition;
            public readonly IReadOnlyList<Renderer> Renderers;

            public FoodDrawGroup(Vector3 worldPosition, IReadOnlyList<Renderer> renderers)
            {
                WorldPosition = worldPosition;
                Renderers = renderers;
            }
        }

        private readonly List<SceneSurface> floorShadowSurfaces = new List<SceneSurface>();
        private readonly List<SceneSurface> sceneSurfaces = new List<SceneSurface>();
        private readonly List<FoodSourceRegistration> foodSources = new List<FoodSourceRegistration>();
        private readonly List<FoodDrawGroup> foodGroupsBuffer = new List<FoodDrawGroup>(8);

        public IDisposable RegisterFloorShadowSurface(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var surface = new SceneSurface(this, floorShadowSurfaces, root.GetComponentsInChildren<Renderer>(true));
            floorShadowSurfaces.Add(surface);
            return surface;
        }

        // L+ and static background 3D tables share the character pass's depth.
        // The model owner releases this registration on replacement/exit; an
        // appearance republish retains it.
        public IDisposable RegisterSceneSurface(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var surface = new SceneSurface(this, sceneSurfaces, root.GetComponentsInChildren<Renderer>(true));
            sceneSurfaces.Add(surface);
            InvalidateRegularOutlineMaterialSync();
            return surface;
        }

        public IDisposable RegisterFoodSource(Action<List<FoodDrawGroup>> collector)
        {
            if (collector == null) throw new ArgumentNullException(nameof(collector));
            var registration = new FoodSourceRegistration(this, collector);
            foodSources.Add(registration);
            return registration;
        }

        private sealed class SceneSurface : IDisposable
        {
            private LovePlusCharacterDrawSubmission owner;
            private List<SceneSurface> list;
            public readonly Renderer[] Renderers;
            public SceneSurface(LovePlusCharacterDrawSubmission owner, List<SceneSurface> list, Renderer[] renderers)
            { this.owner = owner; this.list = list; Renderers = renderers; }
            public void Dispose() { list?.Remove(this); list = null; owner = null; }
        }

        private sealed class FoodSourceRegistration : IDisposable
        {
            private LovePlusCharacterDrawSubmission owner;
            public readonly Action<List<FoodDrawGroup>> Collector;
            public FoodSourceRegistration(LovePlusCharacterDrawSubmission owner, Action<List<FoodDrawGroup>> collector)
            { this.owner = owner; Collector = collector; }
            public void Dispose() { owner?.foodSources.Remove(this); owner = null; }
        }
        public int[] LastOwnerOrder { get; private set; } = Array.Empty<int>();
        public int PreparedDrawCount { get; private set; }

        public void BindCamera(Camera value)
        {
            Restore();
            camera = value;
            SyncCameraCallbacks();
        }

        public void BindSecondaryCamera(Camera value)
        {
            if (activeRenderCamera != null && activeRenderCamera == secondaryCamera) Restore();
            secondaryCamera = value;
            SyncCameraCallbacks();
        }

        private void SyncCameraCallbacks()
        {
            var shouldSubscribe = camera != null || secondaryCamera != null;
            if (shouldSubscribe == cameraCallbacksSubscribed) return;
            if (shouldSubscribe)
            {
                Camera.onPreCull += BeforeCamera;
                Camera.onPostRender += AfterCamera;
            }
            else
            {
                Camera.onPreCull -= BeforeCamera;
                Camera.onPostRender -= AfterCamera;
            }
            cameraCallbacksSubscribed = shouldSubscribe;
        }

        public void Publish(IReadOnlyList<LovePlusExternalModelCommandSession.DrawOwner> publication)
        {
            var next = publication.ToArray();
            var prepared = new Renderer[next.Length][];
            var seen = new HashSet<Renderer>();
            for (var index = 0; index < next.Length; index++)
            {
                var owner = next[index];
                if (owner.Transform == null || owner.Parent < -1 || owner.Parent >= index)
                    throw new InvalidDataException("Invalid character draw owner tree.");
                var identities = new Dictionary<(string model, int mesh, int slot), Renderer>();
                foreach (var renderer in owner.Renderers)
                {
                    if (renderer == null || !seen.Add(renderer) || renderer.sharedMaterials.Length != 1 ||
                        !LovePlusLoadedDebugModel.TryParseSourcePrimitiveIndex(renderer.name, out var mesh))
                        throw new InvalidDataException("Character submission requires unique source primitive renderers.");
                    var material = renderer.sharedMaterial;
                    if (material == null || !int.TryParse(material.GetTag("LovePlusSourceMaterial", false),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot))
                        throw new InvalidDataException("Character submission material identity is missing.");
                    identities.Add((material.GetTag("LovePlusSourceModel", false), mesh, slot), renderer);
                }
                var order = LovePlusNativeLighting.ResolveCompositeDrawOrder(owner.Models);
                prepared[index] = order.Select(draw => identities.TryGetValue((draw.Model, draw.Mesh, draw.MaterialSlot), out var renderer)
                    ? renderer : throw new InvalidDataException("Native character draw has no published renderer.")).ToArray();
                if (prepared[index].Length != identities.Count || prepared[index].Distinct().Count() != identities.Count)
                    throw new InvalidDataException("Native registration instances do not match published character draws.");
            }
            Restore();
            actorClip.Clear();
            owners = next;
            draws = prepared;
            lightingOrder = Array.Empty<int>();
            clipReference = null;
            clipMatrices = null;
            InvalidateRegularOutlineMaterialSync();
        }

        private static readonly int[] SingleOwnerOrder = { 0 };

        public static int[] ResolveOwnerOrder(IReadOnlyList<LovePlusExternalModelCommandSession.DrawOwner> owners,
            Vector3 cameraPosition)
        {
            var count = owners.Count;
            if (count == 0) return Array.Empty<int>();
            if (count == 1 && owners[0].Parent < 0) return SingleOwnerOrder;
            var inputs = new LovePlusNativeSceneQueue.Owner[count];
            var rootCount = 0;
            for (var index = 0; index < count; index++)
            {
                var owner = owners[index];
                inputs[index] = new LovePlusNativeSceneQueue.Owner
                {
                    Parent = owner.Parent, CameraPriority = true,
                    WorldPosition = owner.Transform.position
                };
                if (owner.Parent < 0) rootCount++;
            }
            // Ordinary character camera (0x741684). An orthographic debug
            // projection does not turn the character into a native UI owner.
            var roots = new LovePlusNativeSceneQueue.Visit[rootCount];
            var write = 0;
            for (var index = 0; index < count; index++)
            {
                if (owners[index].Parent < 0)
                    roots[write++] = new LovePlusNativeSceneQueue.Visit(0, index);
            }
            var sorted = LovePlusNativeSceneQueue.Evaluate(inputs, roots, cameraPosition, false).Sorted;
            var validCount = 0;
            for (var index = 0; index < sorted.Length; index++)
                if (sorted[index] >= 0) validCount++;
            var result = new int[validCount];
            write = 0;
            for (var index = 0; index < sorted.Length; index++)
                if (sorted[index] >= 0) result[write++] = sorted[index];
            return result;
        }

        private static bool OrderEquals(int[] left, int[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }

        private static bool HasVisibleCharacterDraw(Renderer[][] groups, int cullingMask)
        {
            for (var g = 0; g < groups.Length; g++)
            {
                var group = groups[g];
                for (var r = 0; r < group.Length; r++)
                {
                    var renderer = group[r];
                    if (renderer != null && (cullingMask & (1 << renderer.gameObject.layer)) != 0)
                        return true;
                }
            }
            return false;
        }

        private void BeforeCamera(Camera current)
        {
            if (current != camera && current != secondaryCamera) return;
            if (owners.Length == 0 && floorShadowSurfaces.Count == 0 &&
                sceneSurfaces.Count == 0 && foodSources.Count == 0)
                return;
            Restore();
            activeRenderCamera = current;
            var order = owners.Length > 0
                ? ResolveOwnerOrder(owners, current.transform.position)
                : Array.Empty<int>();
            try
            {
                var clipRange = Vector4.zero;
                var clipPlane = Vector4.zero;
                var context = owners.Length > 0 ? current.GetComponent<LovePlusCharacterClipContext>() : null;
                if (context != null && context.Applies(current, owners[0].Transform))
                {
                    Vector3? referenceWorld = null;
                    if (context.RequiresModelReference && clipReference == null)
                    {
                        var identity = owners[0].Transform.GetComponent<LovePlusModelIdentity>();
                        if (identity == null || !identity.BoneTransforms().TryGetValue(
                            LovePlusNativeCharacterCamera.ReferenceBoneId, out clipReference))
                            throw new InvalidDataException("Character camera lacks its original reference BONE identity.");
                        clipMatrices = LovePlusNativeBoneMatrices.Bind(owners[0].Transform.gameObject);
                    }
                    if (context.RequiresModelReference)
                    {
                        var world = owners[0].Transform.localToWorldMatrix *
                            LovePlusNativeBoneMatrices.Unity(clipMatrices.World(clipReference));
                        referenceWorld = world.GetColumn(3);
                    }
                    context.Evaluate(current, referenceWorld, out clipRange, out clipPlane);
                    // Only enlarge the broad raster envelope if needed. The
                    // narrower native range belongs to characters, not scenery.
                    var unitsPerMeter = new Vector3(clipPlane.x, clipPlane.y, clipPlane.z).magnitude;
                    savedCameraRange = new Vector2(current.nearClipPlane, current.farClipPlane);
                    current.nearClipPlane = Mathf.Min(current.nearClipPlane, clipRange.x / unitsPerMeter);
                    current.farClipPlane = Mathf.Max(current.farClipPlane, clipRange.y / unitsPerMeter);
                }
                if (owners.Length > 0 && !OrderEquals(order, lightingOrder))
                {
                    var history = new Dictionary<int, int>();
                    var pendingLighting = new List<(Material material, LovePlusNativeLighting.InheritedBinding binding)>();
                    var seenMaterials = new HashSet<Material>();
                    foreach (var owner in order)
                    foreach (var binding in LovePlusNativeLighting.ResolveInheritedComposite(owners[owner].Models, history))
                    {
                        var slotString = binding.Slot.ToString(CultureInfo.InvariantCulture);
                        seenMaterials.Clear();
                        var ownerDraws = draws[owner];
                        for (var r = 0; r < ownerDraws.Length; r++)
                        {
                            var material = ownerDraws[r].sharedMaterial;
                            if (material == null || !seenMaterials.Add(material)) continue;
                            if (material.GetTag("LovePlusSourceModel", false) == binding.Model &&
                                material.GetTag("LovePlusSourceMaterial", false) == slotString)
                                pendingLighting.Add((material, binding));
                        }
                    }
                    foreach (var item in pendingLighting) LovePlusNativeLighting.ConfigureInherited(item.material, item.binding);
                    lightingOrder = order;
                    InvalidateRegularOutlineMaterialSync();
                }
                actorClip.Begin(current == camera && !suppressRegularOutline &&
                    (context == null || !context.SpecialPhotographyProjection));
                var sequence = 1;
                SubmitSurfaceList(floorShadowSurfaces, current.cullingMask, ref sequence);
                SubmitSurfaceList(sceneSurfaces, current.cullingMask, ref sequence);
                var firstCharacterSequence = sequence;
                foreach (var owner in order)
                foreach (var renderer in draws[owner])
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                        (current.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                    savedOrders.Add(renderer, renderer.sortingOrder);
                    savedLayers.Add(renderer, renderer.sortingLayerID);
                    renderer.sortingLayerID = 0;
                    renderer.sortingOrder = sequence++;
                    var material = renderer.sharedMaterial;
                    actorClip.Consider(material, renderer, clipRange, clipPlane);
                    if (!savedQueues.ContainsKey(material))
                    {
                        savedQueues.Add(material, material.renderQueue);
                        savedClips.Add(material, (material.GetVector("_NativeCharacterClipRange"),
                            material.GetVector("_NativeCharacterClipPlane")));
                        material.SetVector("_NativeCharacterClipRange", clipRange);
                        material.SetVector("_NativeCharacterClipPlane", clipPlane);
                    }
                    material.renderQueue = (int)RenderQueue.Transparent;
                }
                var characterDrawCount = sequence - firstCharacterSequence;
                SubmitFoodSources(current, clipRange, clipPlane, ref sequence);
                LastOwnerOrder = order;
                PreparedDrawCount = characterDrawCount;
                if (HasVisibleCharacterDraw(draws, current.cullingMask) || sequence > 1)
                {
                    //6a70cc scene9 flags+40 ->690938(...,2): retain scene8
                    //color, clear its depth before character/food submissions.
                    //Registered L+ and static 3D tables are submitted after this
                    //boundary so their depth occludes the seated character while
                    //food draws back-to-front after character/table color & depth.
                    if (depthBoundary == null)
                    {
                        depthBoundary = new CommandBuffer { name = "Original character scene9 depth boundary" };
                        depthBoundary.ClearRenderTarget(true, false, Color.clear, 1);
                    }
                    current.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, depthBoundary);
                    depthBoundaryAttached = true;
                    AttachRegularOutlineIfReady(current, order, characterDrawCount, clipRange, clipPlane);
                    actorClip.Apply();
                }
            }
            catch { Restore(); throw; }
        }

        private void SubmitSurfaceList(List<SceneSurface> surfaces, int cullingMask, ref int sequence)
        {
            for (var s = 0; s < surfaces.Count; s++)
            {
                var renderers = surfaces[s].Renderers;
                for (var r = 0; r < renderers.Length; r++)
                {
                    var renderer = renderers[r];
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                        (cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                        savedOrders.ContainsKey(renderer)) continue;
                    savedOrders.Add(renderer, renderer.sortingOrder);
                    savedLayers.Add(renderer, renderer.sortingLayerID);
                    renderer.sortingLayerID = 0;
                    renderer.sortingOrder = sequence++;
                    foreach (var material in renderer.sharedMaterials)
                    {
                        if (material == null) continue;
                        actorClip.Exclude(material);
                        if (!savedQueues.ContainsKey(material)) savedQueues.Add(material, material.renderQueue);
                        material.renderQueue = (int)RenderQueue.Transparent;
                    }
                }
            }
        }

        private void SubmitFoodSources(Camera current, Vector4 clipRange, Vector4 clipPlane, ref int sequence)
        {
            if (foodSources.Count == 0) return;
            foodGroupsBuffer.Clear();
            for (var i = 0; i < foodSources.Count; i++)
                foodSources[i].Collector(foodGroupsBuffer);
            if (foodGroupsBuffer.Count == 0) return;

            var cameraPos = current.transform.position;
            int[] groupOrder;
            if (foodGroupsBuffer.Count == 1)
            {
                groupOrder = SingleOwnerOrder;
            }
            else
            {
                var priorities = new float[foodGroupsBuffer.Count];
                for (var i = 0; i < foodGroupsBuffer.Count; i++)
                {
                    var delta = foodGroupsBuffer[i].WorldPosition - cameraPos;
                    var distSq = (delta.x * delta.x + delta.y * delta.y) + delta.z * delta.z;
                    priorities[i] = float.IsNaN(distSq) || float.IsInfinity(distSq) ? 0f : -distSq;
                }
                groupOrder = LovePlusNativeSceneSort.Order(priorities);
            }

            var cullingMask = current.cullingMask;
            var hasClip = clipRange.z != 0f || clipRange.y > clipRange.x;
            for (var g = 0; g < groupOrder.Length; g++)
            {
                var renderers = foodGroupsBuffer[groupOrder[g]].Renderers;
                if (renderers == null || renderers.Count == 0) continue;
                // Pass 0: opaque/depth-writing food parts; Pass 1: translucent soup/glass/glaze parts.
                for (var pass = 0; pass < 2; pass++)
                {
                    var expectOpaque = pass == 0;
                    for (var r = 0; r < renderers.Count; r++)
                    {
                        var renderer = renderers[r];
                        if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                            (cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                            savedOrders.ContainsKey(renderer)) continue;
                        var primaryMat = renderer.sharedMaterial;
                        var isOpaque = primaryMat == null || !primaryMat.HasProperty("_NativeZWrite") ||
                                       primaryMat.GetFloat("_NativeZWrite") > 0.5f;
                        if (isOpaque != expectOpaque) continue;
                        savedOrders.Add(renderer, renderer.sortingOrder);
                        savedLayers.Add(renderer, renderer.sortingLayerID);
                        renderer.sortingLayerID = 0;
                        renderer.sortingOrder = sequence++;
                        foreach (var material in renderer.sharedMaterials)
                        {
                            if (material == null) continue;
                            actorClip.Exclude(material);
                            if (!savedQueues.ContainsKey(material))
                            {
                                savedQueues.Add(material, material.renderQueue);
                                if (hasClip && material.HasProperty("_NativeCharacterClipRange"))
                                {
                                    savedClips.Add(material, (material.GetVector("_NativeCharacterClipRange"),
                                        material.GetVector("_NativeCharacterClipPlane")));
                                    material.SetVector("_NativeCharacterClipRange", clipRange);
                                    material.SetVector("_NativeCharacterClipPlane", clipPlane);
                                }
                            }
                            material.renderQueue = (int)RenderQueue.Transparent;
                        }
                    }
                }
            }
            foodGroupsBuffer.Clear();
        }

        private void AfterCamera(Camera current)
        {
            if (current != null && current == activeRenderCamera) Restore();
        }

        private void Restore()
        {
            actorClip.Restore();
            var targetCamera = activeRenderCamera ?? camera;
            DetachRegularOutline(targetCamera);
            if (depthBoundaryAttached && targetCamera != null)
                targetCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, depthBoundary);
            depthBoundaryAttached = false;
            foreach (var pair in savedOrders) if (pair.Key != null) pair.Key.sortingOrder = pair.Value;
            foreach (var pair in savedLayers) if (pair.Key != null) pair.Key.sortingLayerID = pair.Value;
            foreach (var pair in savedQueues) if (pair.Key != null) pair.Key.renderQueue = pair.Value;
            foreach (var pair in savedClips) if (pair.Key != null)
            {
                pair.Key.SetVector("_NativeCharacterClipRange", pair.Value.range);
                pair.Key.SetVector("_NativeCharacterClipPlane", pair.Value.plane);
            }
            if (targetCamera != null && savedCameraRange.HasValue)
            {
                targetCamera.nearClipPlane = savedCameraRange.Value.x;
                targetCamera.farClipPlane = savedCameraRange.Value.y;
            }
            savedCameraRange = null;
            activeRenderCamera = null;
            savedClips.Clear();
            savedOrders.Clear(); savedLayers.Clear(); savedQueues.Clear();
        }

        public void Clear()
        {
            Restore();
            actorClip.Clear();
            owners = Array.Empty<LovePlusExternalModelCommandSession.DrawOwner>();
            draws = Array.Empty<Renderer[]>();
            LastOwnerOrder = Array.Empty<int>();
            PreparedDrawCount = 0;
            lightingOrder = Array.Empty<int>();
            clipReference = null;
            clipMatrices = null;
            InvalidateRegularOutlineMaterialSync();
        }

        public void Dispose()
        {
            BindSecondaryCamera(null);
            BindCamera(null);
            Clear();
            foreach (var surface in floorShadowSurfaces.ToArray()) surface.Dispose();
            foreach (var surface in sceneSurfaces.ToArray()) surface.Dispose();
            foreach (var food in foodSources.ToArray()) food.Dispose();
            ReleaseRegularOutlineResources();
            depthBoundary?.Release(); depthBoundary = null;
        }
    }
}
