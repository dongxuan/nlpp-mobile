using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Content;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Original map meshes/coordinates, with screen-sized rendering and shared gesture/HD support.</summary>
    public sealed partial class LovePlusTownMapPresentation : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IEndDragHandler, IDragHandler, IScrollHandler, IPointerClickHandler
    {
        [Serializable] internal sealed class Geometry
        {
            public Part[] meshes;
            [JsonIgnore] public RegionTopology topology;
        }
        [Serializable] internal sealed class NativeMaterialInfo { public int index; public int[][] comb; }
        [Serializable] internal sealed class Part
        {
            public string texture;
            public string lightmap;
            public int[] lightmap_channels;
            public NativeMaterialInfo native_material;
            public float[][] vertices;
            public float[][] uv;
            [JsonIgnore] public Vector3[] positions;
            [JsonIgnore] public Vector2[] coordinates;
            [JsonIgnore] public int[] triangles;
        }
        private readonly struct LightmapBinding
        {
            public readonly int SlotIndex;
            public readonly bool UsesRed;
            public readonly bool UsesGreen;
            public LightmapBinding(int slotIndex, bool usesRed, bool usesGreen)
            { SlotIndex = slotIndex; UsesRed = usesRed; UsesGreen = usesGreen; }
        }
        // Native 0x8a7644 book-mode camera table (7 areas: R_out, zOutMin, zOutMax, panInMinX, panInMinZ, panInMaxX, panInMaxZ)
        // paired with 0x74f9b8 69-deg book-mode pitch and rotated 320x240 frustum.
        private readonly struct NativeAreaCameraSpec
        {
            public readonly float Distance, ZOutMin, ZOutMax, PanMinX, PanMinZ, PanMaxX, PanMaxZ;
            public NativeAreaCameraSpec(float distance, float zOutMin, float zOutMax,
                float panMinX, float panMinZ, float panMaxX, float panMaxZ)
            {
                Distance = distance; ZOutMin = zOutMin; ZOutMax = zOutMax;
                PanMinX = panMinX; PanMinZ = panMinZ; PanMaxX = panMaxX; PanMaxZ = panMaxZ;
            }
        }
        private const float RegionalPitchDegrees = 69f;
        private const float RegionalVerticalFovDegrees = 46.5f;
        private const float RegionalEdgeMargin = 25f;
        private static readonly NativeAreaCameraSpec[] NativeAreaCameras =
        {
            new NativeAreaCameraSpec(3605f, -150f,   0f, -791f, -1175f, 790f, 1400f),
            new NativeAreaCameraSpec(3946f,  -50f, 235f, -933f, -1320f, 923f, 1400f),
            new NativeAreaCameraSpec(3577f, -256f, 472f, -795f, -1344f, 795f, 1250f),
            new NativeAreaCameraSpec(3582f, -316f, 467f, -784f, -1400f, 813f, 1350f),
            new NativeAreaCameraSpec(3782f, -280f, 330f, -848f, -1270f, 775f, 1500f),
            new NativeAreaCameraSpec(3752f,   48f,  48f, -892f, -1220f, 925f, 1490f),
            new NativeAreaCameraSpec(3592f, -210f, 460f, -820f, -1248f, 832f, 1520f),
        };
        private GameObject scene;
        private Camera cameraOwner;
        private RenderTexture target;
        private Bounds mapBounds;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private readonly Dictionary<Material, Texture> originals = new Dictionary<Material, Texture>();
        private readonly Dictionary<Material, LightmapBinding> lightmaps = new Dictionary<Material, LightmapBinding>();
        private readonly Dictionary<int, Vector2> pointers = new Dictionary<int, Vector2>();
        private float overviewSize;
        private int loadedAreaIndex = -1;
        private bool isOverview;
        private bool useHighDefinitionBackgrounds = true;
        private Color atmosphereTint = Color.white;
        private Part overviewUvPlane;
        private RawImage portraitImage;
        private Texture2D portraitTexture;
        private bool gesture;
        private bool mapRenderDirty = true;
        private float suppressClickUntil;
        private Coroutine focusMotion;
        private float lastBlankTap = -10;
        public event Action ViewChanged;
        public event Action BlankClicked;
        public event Action GestureStarted;
        public bool IsReady => cameraOwner != null;
        public bool IsFocusing => focusMotion != null;
        public bool CanActivate => !gesture && pointers.Count < 2 && Time.unscaledTime >= suppressClickUntil;

        private void RequestMapRender()
        {
            mapRenderDirty = true;
            if (cameraOwner != null && portraitTexture == null)
                cameraOwner.enabled = true;
        }

        private void OnGraphicsQualityChanged()
        {
            if (cameraOwner == null) return;
            if (ResizeTarget())
            {
                SetFitLimits();
            }
            RequestMapRender();
        }

        public void ApplyAtmosphere(DateTime clock, bool rainy = false)
        {
            if (cameraOwner == null) return;
            // LovePlusTownMapPresentationRules.Lighting(clock) returns the 7-band seasonal index 0..6 directly
            // (0=00..05 midnight, 1=dawn, 2=morning, 3=noon, 4=sunset/dusk, 5=18..20 early night, 6=21..23 late night),
            // paired with 0x594418 / 0x008dafdc 9-band lighting (7=day overcast/precip, 8=night overcast/precip).
            var band = LovePlusTownMapPresentationRules.Lighting(clock);
            var isNight = band == 0 || band >= 5;
            Color tint;
            if (rainy)
            {
                tint = isNight
                    ? new Color(0.24f, 0.26f, 0.36f, 1f)
                    : new Color(0.68f, 0.75f, 0.82f, 1f);
            }
            else
            {
                switch (band)
                {
                    case 0: tint = new Color(0.24f, 0.24f, 0.36f, 1f); break;
                    case 1: tint = new Color(0.82f, 0.78f, 0.88f, 1f); break;
                    case 2: tint = new Color(0.96f, 0.98f, 1.00f, 1f); break;
                    case 4: tint = new Color(1.00f, 0.68f, 0.46f, 1f); break;
                    case 5: tint = new Color(0.34f, 0.38f, 0.54f, 1f); break;
                    case 6: tint = new Color(0.28f, 0.30f, 0.44f, 1f); break;
                    default: tint = Color.white; break;
                }
            }
            atmosphereTint = tint;
            foreach (var material in originals.Keys)
            {
                if (material == null) continue;
                if (material.HasProperty("_Color"))
                    material.color = tint;
                if (material.HasProperty("_LightMapWeights"))
                {
                    if (lightmaps.TryGetValue(material, out var lm))
                    {
                        // 0x584428: R channel lights streetlights throughout night (band 0, 5, 6);
                        // G channel lights shop/home windows during early evening/night (band 5: 18:00..20:59).
                        var redWeight = lm.UsesRed && isNight ? 1.15f : 0f;
                        var greenWeight = lm.UsesGreen && lm.SlotIndex > 0 && band == 5 ? 1.15f : 0f;
                        material.SetVector("_LightMapWeights", new Vector4(redWeight, greenWeight, 0f, 0f));
                    }
                    else
                    {
                        material.SetVector("_LightMapWeights", Vector4.zero);
                    }
                }
            }
            if (portraitImage != null) portraitImage.color = tint;
            RefreshMovingObjectTints();
            RequestMapRender();
        }

        public void SetUseHighDefinitionBackgrounds(bool enabled)
        {
            if (useHighDefinitionBackgrounds == enabled) return;
            useHighDefinitionBackgrounds = enabled;
            RefreshMaterials();
        }

        public void Load(int map, int variant, IEnumerable<float[]> anchors = null) =>
            Load(map, variant, anchors, null);

        internal void Load(int map, int variant, IEnumerable<float[]> anchors, PreparedMaps prepared)
        {
            var path = MapPath(map, variant);
            var geometry = ResolveGeometry(map, variant, prepared);
            topology = geometry.topology;
            isOverview = map == 0;
            loadedAreaIndex = isOverview ? -1 : Mathf.Clamp(map - 1, 0, NativeAreaCameras.Length - 1);
            landmarks = anchors?.Select(Point).ToArray() ?? Array.Empty<Vector3>();
            overviewUvPlane = isOverview ? geometry.meshes.LastOrDefault(part => part.vertices?.Length == 6 && part.uv?.Length == 6) : null;
            scene = new GameObject("Original Town Map Scene"); scene.transform.position = new Vector3(20000, 0, 0);
            var hasBounds = false;
            foreach (var part in geometry.meshes)
            {
                CreateMapSurface(part, path, scene.transform, false, out var bounds);
                if (hasBounds) mapBounds.Encapsulate(bounds); else { mapBounds = bounds; hasBounds = true; }
            }
            var cameraObject = new GameObject("Town Map Camera"); cameraObject.transform.SetParent(scene.transform, false);
            cameraOwner = cameraObject.AddComponent<Camera>(); cameraOwner.cullingMask = 1 << 31;
            cameraOwner.allowHDR = false;
            cameraOwner.clearFlags = CameraClearFlags.SolidColor; cameraOwner.backgroundColor = Color.black;
            if (isOverview)
            {
                cameraOwner.orthographic = true;
                cameraOwner.nearClipPlane = 1; cameraOwner.farClipPlane = 20000;
                cameraOwner.transform.localRotation = Quaternion.Euler(58, 0, 0);
                cameraOwner.transform.localPosition = mapBounds.center - cameraOwner.transform.forward * 6000;
            }
            else
            {
                // 0x594bb0 / 0x74f9b8: district maps use a perspective camera (near=100, far=20000, pitch=69 deg).
                cameraOwner.orthographic = false;
                cameraOwner.fieldOfView = RegionalVerticalFovDegrees;
                cameraOwner.nearClipPlane = 100f; cameraOwner.farClipPlane = 20000f;
                cameraOwner.transform.localRotation = Quaternion.Euler(RegionalPitchDegrees, 0f, 0f);
            }
            ResizeTarget();
            SetFitLimits();
            RefreshMaterials();
        }

        private GameObject CreateMapSurface(Part part, string path, Transform parent, bool moving, out Bounds bounds)
        {
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = "Original Map Mesh" };
            if (part.positions == null) PrepareSurface(part);
            mesh.vertices = part.positions; mesh.uv = part.coordinates; mesh.triangles = part.triangles;
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); owned.Add(mesh);
            bounds = mesh.bounds;
            var child = new GameObject("Map Surface"); child.transform.SetParent(parent, false); child.layer = 31;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/TownMap/" + (moving ? "ObjectShader" : "MapShader")) ?? Shader.Find("LovePlus/TownMap")); owned.Add(material);
            if (!string.IsNullOrEmpty(part.texture))
            {
                var texture = LovePlusResources.Load<Texture2D>(path + part.texture);
                originals.Add(material, texture); material.mainTexture = texture;
                if (!moving && material.HasProperty("_LightMap"))
                {
                    var lmName = !string.IsNullOrEmpty(part.lightmap) ? part.lightmap : part.texture + "_l";
                    var lmTex = LovePlusResources.Load<Texture2D>(path + lmName);
                    if (lmTex != null)
                    {
                        material.SetTexture("_LightMap", lmTex);
                        var slotIdx = part.native_material?.index ?? 0;
                        var usesRed = true;
                        var usesGreen = slotIdx > 0 && !isOverview;
                        if (part.lightmap_channels is { Length: >= 2 })
                        {
                            usesRed = part.lightmap_channels[0] != 0;
                            usesGreen = part.lightmap_channels[1] != 0;
                        }
                        else if (part.native_material?.comb is { Length: > 1 } comb)
                        {
                            usesRed = false; usesGreen = false;
                            for (var s = 1; s < comb.Length; s++)
                            {
                                var row = comb[s];
                                if (row == null || row.Length < 9) continue;
                                for (var k = 0; k < 3; k++)
                                {
                                    if (row[3 + k] != 5) continue;
                                    if (row[6 + k] == 4) usesRed = true;
                                    else if (row[6 + k] == 8) usesGreen = true;
                                }
                            }
                        }
                        lightmaps[material] = new LightmapBinding(slotIdx, usesRed, usesGreen);
                    }
                }
            }
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
            return child;
        }

        private bool ResizeTarget()
        {
            if (cameraOwner == null) return false;
            var rect = ((RectTransform)transform).rect;
            var canvas = GetComponentInParent<Canvas>();
            var pixels = rect.size * (canvas == null ? 1 : canvas.scaleFactor);
            var scale = Mathf.Min(Mathf.Max(1, 256 / Mathf.Max(1, Mathf.Min(pixels.x, pixels.y))),
                2560 / Mathf.Max(1, Mathf.Max(pixels.x, pixels.y)));
            var qualityScale = LovePlusWorldResolution.CurrentResolutionPercent / 100f;
            var width = Mathf.Max(256, Mathf.RoundToInt(pixels.x * scale * qualityScale));
            var height = Mathf.Max(256, Mathf.RoundToInt(pixels.y * scale * qualityScale));
            var probeDesc = new RenderTextureDescriptor(width, height, RenderTextureFormat.Default, 24);
            var msaa = LovePlusWorldResolution.SupportedSamples(probeDesc, LovePlusWorldResolution.CurrentWorldSamples);
            if (target != null && target.width == width && target.height == height && target.antiAliasing == msaa) return false;
            cameraOwner.targetTexture = null;
            if (target != null) { target.Release(); Destroy(target); }
            target = new RenderTexture(width, height, 24)
            {
                name = "Full Screen Town Map",
                antiAliasing = msaa,
                filterMode = FilterMode.Bilinear
            };
            target.Create();
            cameraOwner.allowMSAA = msaa > 1;
            cameraOwner.targetTexture = target;
            cameraOwner.aspect = (float)width / height;
            GetComponent<RawImage>().texture = target;
            RequestMapRender();
            return true;
        }

        private void SetFitLimits()
        {
            if (cameraOwner == null) return;
            if (isOverview)
            {
                var up = cameraOwner.transform.up;
                var extents = mapBounds.extents;
                overviewSize = Mathf.Abs(up.x) * extents.x + Mathf.Abs(up.y) * extents.y + Mathf.Abs(up.z) * extents.z;
                // Frame the flat base plate rather than empty space above its tallest roof.
                if (overviewUvPlane != null)
                {
                    var plate = overviewUvPlane.positions;
                    var z = (plate.Max(v => v.z) - plate.Min(v => v.z)) * .5f;
                    var x = (plate.Max(v => v.x) - plate.Min(v => v.x)) * .5f;
                    var centre = (plate.Aggregate(Vector3.Min) + plate.Aggregate(Vector3.Max)) * .5f;
                    cameraOwner.transform.localPosition = centre - cameraOwner.transform.forward * 6000;
                    overviewSize = Mathf.Min(Mathf.Abs(up.z) * z, x / cameraOwner.aspect);
                }
                cameraOwner.orthographicSize = overviewSize;
                return;
            }
            FitRegion(NativeAreaCameras[loadedAreaIndex]);
        }

        private void ComputeRegionalDistanceLimits(NativeAreaCameraSpec spec, out float maxSafeR)
        {
            var pitch = RegionalPitchDegrees * Mathf.Deg2Rad;
            var sinP = Mathf.Sin(pitch);
            var cosP = Mathf.Cos(pitch);
            var tanV = Mathf.Tan(cameraOwner.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var tanH = tanV * Mathf.Max(0.35f, cameraOwner.aspect);
            var kTop = sinP / Mathf.Max(0.05f, sinP - tanV * cosP);
            var kBot = sinP / (sinP + tanV * cosP);
            var hwPerR = kTop * tanH;
            var dzNorthPerR = -cosP + kTop * (cosP + tanV * sinP);
            var dzSouthPerR = -cosP + kBot * (cosP - tanV * sinP);
            var availHalfW = Mathf.Max(100f, mapBounds.size.x * 0.5f - RegionalEdgeMargin);
            var availDepth = Mathf.Max(200f, mapBounds.size.z - 2f * RegionalEdgeMargin);
            var maxRx = availHalfW / Mathf.Max(0.01f, hwPerR);
            var maxRz = availDepth / Mathf.Max(0.01f, dzNorthPerR - dzSouthPerR);
            maxSafeR = Mathf.Min(spec.Distance, maxRx, maxRz);
        }

        private Vector3 ClampRegionalTarget(Vector3 localTarget, float distance, NativeAreaCameraSpec spec)
        {
            var pitch = RegionalPitchDegrees * Mathf.Deg2Rad;
            var sinP = Mathf.Sin(pitch);
            var cosP = Mathf.Cos(pitch);
            var tanV = Mathf.Tan(cameraOwner.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var tanH = tanV * Mathf.Max(0.35f, cameraOwner.aspect);
            var kTop = sinP / Mathf.Max(0.05f, sinP - tanV * cosP);
            var kBot = sinP / (sinP + tanV * cosP);
            var halfWTop = distance * kTop * tanH;
            var dzNorth = distance * (-cosP + kTop * (cosP + tanV * sinP));
            var dzSouth = distance * (-cosP + kBot * (cosP - tanV * sinP));

            var meshMinX = mapBounds.min.x + RegionalEdgeMargin + halfWTop;
            var meshMaxX = mapBounds.max.x - RegionalEdgeMargin - halfWTop;
            if (meshMinX > meshMaxX) meshMinX = meshMaxX = mapBounds.center.x;

            var meshMinZ = mapBounds.min.z + RegionalEdgeMargin - dzSouth;
            var meshMaxZ = mapBounds.max.z - RegionalEdgeMargin - dzNorth;
            if (meshMinZ > meshMaxZ) meshMinZ = meshMaxZ = mapBounds.center.z;

            // Unity local Z is negated 3DS Z (-PanMaxZ .. -PanMinZ), intersected with 4-corner mesh interior bounds.
            var minX = Mathf.Max(meshMinX, spec.PanMinX);
            var maxX = Mathf.Min(meshMaxX, spec.PanMaxX);
            if (minX > maxX) { minX = meshMinX; maxX = meshMaxX; }

            var minZ = Mathf.Max(meshMinZ, -spec.PanMaxZ);
            var maxZ = Mathf.Min(meshMaxZ, -spec.PanMinZ);
            if (minZ > maxZ) { minZ = meshMinZ; maxZ = meshMaxZ; }

            return new Vector3(
                Mathf.Clamp(localTarget.x, minX, maxX),
                0f,
                Mathf.Clamp(localTarget.z, minZ, maxZ));
        }

        private void RefreshMaterials()
        {
            Texture2D portrait = null;
            foreach (var pair in originals)
            {
                if (pair.Key == null || pair.Value == null) continue;
                var entry = useHighDefinitionBackgrounds ? LovePlusHighDefinitionUi.Resolve(pair.Value) : null;
                // A portrait overview is a UI surface, not a texture stretched over the old square mesh.
                if (isOverview && overviewUvPlane != null && entry?.Texture != null && entry.Texture.height > entry.Texture.width * 1.7f)
                {
                    portrait = entry.Texture;
                    entry = null;
                }
                pair.Key.mainTexture = entry?.Texture ?? pair.Value;
                // Use the shared mapping for UV content bounds as well as pixels.
                pair.Key.mainTextureScale = entry == null ? Vector2.one : new Vector2(
                    entry.targetBounds.width / entry.sourceBounds.width, entry.targetBounds.height / entry.sourceBounds.height);
                pair.Key.mainTextureOffset = entry == null ? Vector2.zero : entry.targetBounds.min - Vector2.Scale(entry.sourceBounds.min, pair.Key.mainTextureScale);
            }
            var changed = portraitTexture != portrait;
            portraitTexture = portrait;
            UpdatePortraitSurface();
            if (changed) ViewChanged?.Invoke();
        }

        private void UpdatePortraitSurface()
        {
            if (cameraOwner == null) return;
            var raw = GetComponent<RawImage>();
            var active = portraitTexture != null;
            if (active)
            {
                cameraOwner.enabled = false;
                mapRenderDirty = false;
            }
            else
            {
                RequestMapRender();
            }
            raw.color = active ? Color.black : Color.white;
            if (!active)
            {
                raw.texture = target;
                if (portraitImage != null) portraitImage.gameObject.SetActive(false);
                return;
            }
            if (portraitImage == null)
            {
                var rect = new GameObject("Portrait Seasonal Map", typeof(RectTransform)).GetComponent<RectTransform>();
                rect.SetParent(transform, false); rect.SetAsFirstSibling();
                portraitImage = rect.gameObject.AddComponent<RawImage>(); portraitImage.raycastTarget = false;
            }
            portraitImage.gameObject.SetActive(true); portraitImage.texture = portraitTexture; portraitImage.color = atmosphereTint;
            var size = ((RectTransform)transform).rect.size;
            var scale = Mathf.Max(size.x / portraitTexture.width, size.y / portraitTexture.height);
            portraitImage.rectTransform.sizeDelta = new Vector2(portraitTexture.width, portraitTexture.height) * scale;
            portraitImage.rectTransform.anchoredPosition = Vector2.zero;
        }

        private Vector2 OverviewUv(float[] original)
        {
            // Original overview bottom plate provides the affine XZ-to-UV mapping; native anchors stay intact.
            var a = overviewUvPlane.vertices[0]; var b = overviewUvPlane.vertices[1]; var c = overviewUvPlane.vertices[2];
            var ab = new Vector2(b[0] - a[0], b[2] - a[2]);
            var ac = new Vector2(c[0] - a[0], c[2] - a[2]);
            var point = new Vector2(original[0] - a[0], original[2] - a[2]);
            var det = ab.x * ac.y - ab.y * ac.x;
            if (Mathf.Abs(det) < .001f) throw new InvalidOperationException("总览底板UV坐标退化。");
            var u = (point.x * ac.y - point.y * ac.x) / det;
            var v = (ab.x * point.y - ab.y * point.x) / det;
            Vector2 Uv(int index) => new Vector2(overviewUvPlane.uv[index][0], overviewUvPlane.uv[index][1]);
            return Uv(0) + u * (Uv(1) - Uv(0)) + v * (Uv(2) - Uv(0));
        }

        public Vector2 Project(float[] original)
        {
            if (portraitTexture != null)
            {
                var uv = OverviewUv(original);
                var rect = portraitImage.rectTransform;
                return new Vector2((uv.x - .5f) * rect.sizeDelta.x, (uv.y - .5f) * rect.sizeDelta.y);
            }
            var point = scene.transform.position + new Vector3(original[0], original[1], -original[2]);
            var viewport = cameraOwner.WorldToViewportPoint(point);
            var size = ((RectTransform)transform).rect.size;
            return new Vector2((viewport.x - .5f) * size.x, (viewport.y - .5f) * size.y);
        }

        private void ChangeView(float factor, Vector2 before, Vector2 after)
        {
            if (cameraOwner == null || isOverview) return;
            StopFocus();
            var size = ((RectTransform)transform).rect.size;
            var scale = new Vector2(2 * cameraOwner.aspect / size.x, 2 / size.y);
            var height = Mathf.Clamp(halfHeight * factor, homeHeight / MaxZoom, homeHeight);
            SetCrop(centre + Vector2.Scale(before * halfHeight - after * height, scale), height);
            ViewChanged?.Invoke();
        }

        public void Zoom(float factor) => ChangeView(factor, Vector2.zero, Vector2.zero);

        public void Focus(float[] original)
        {
            if (isOverview || cameraOwner == null) return;
            lastBlankTap = -10;
            StopFocus();
            var local = cameraOwner.transform.InverseTransformPoint(scene.transform.position + Point(original));
            focusMotion = StartCoroutine(MoveTo(ProjectSlope(local), homeHeight * .52f));
        }

        public void ResetFocus()
        {
            if (isOverview || cameraOwner == null) return;
            StopFocus();
            focusMotion = StartCoroutine(MoveTo(home, homeHeight));
        }

        private IEnumerator MoveTo(Vector2 destination, float height)
        {
            var start = centre;
            var startHeight = halfHeight;
            var elapsed = 0f;
            while (elapsed < .25f)
            {
                elapsed += Time.unscaledDeltaTime;
                var t = Mathf.SmoothStep(0, 1, elapsed / .25f);
                SetCrop(Vector2.Lerp(start, destination, t), Mathf.Lerp(startHeight, height, t));
                ViewChanged?.Invoke();
                yield return null;
            }
            focusMotion = null;
        }

        private void StopFocus()
        {
            if (focusMotion == null) return;
            StopCoroutine(focusMotion); focusMotion = null;
        }
        public void OnScroll(PointerEventData data)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,
                data.position, data.enterEventCamera, out var cursor))
                ChangeView(Mathf.Pow(.88f, data.scrollDelta.y), cursor, cursor);
        }
        public void OnPointerDown(PointerEventData data)
        {
            pointers[data.pointerId] = data.position;
            if (pointers.Count >= 2) StartGesture();
        }
        public void OnPointerUp(PointerEventData data)
        {
            pointers.Remove(data.pointerId);
            if (pointers.Count == 0)
            {
                if (gesture) suppressClickUntil = Time.unscaledTime + .2f;
                gesture = false;
            }
        }
        private void StartGesture()
        {
            if (!gesture) { lastBlankTap = -10; GestureStarted?.Invoke(); }
            gesture = true;
        }
        public void OnBeginDrag(PointerEventData data)
        {
            // Keep the stream on the viewport even if its originating bubble
            // expires or a projected label leaves the screen while panning.
            data.pointerDrag = gameObject;
            StartGesture();
        }
        public void OnEndDrag(PointerEventData data)
        {
            pointers.Remove(data.pointerId);
            if (pointers.Count == 0) gesture = false;
            suppressClickUntil = Time.unscaledTime + .2f;
        }
        public void OnDrag(PointerEventData data)
        {
            StartGesture();
            var previous = pointers.TryGetValue(data.pointerId, out var value) ? value : data.position - data.delta;
            pointers[data.pointerId] = data.position;
            if (isOverview || cameraOwner == null || pointers.Count > 2) return;
            var current = data.position;
            var factor = 1f;
            if (pointers.Count == 2)
            {
                foreach (var other in pointers)
                {
                    if (other.Key == data.pointerId) continue;
                    var oldSpan = Vector2.Distance(other.Value, previous);
                    var newSpan = Vector2.Distance(other.Value, current);
                    if (oldSpan < 2 || newSpan < 2) return;
                    factor = oldSpan / newSpan;
                    previous = (previous + other.Value) * .5f;
                    current = (current + other.Value) * .5f;
                }
            }
            else if (Input.touchCount > 1) return;
            else if (Mathf.Approximately(halfHeight, homeHeight)) factor = .87f;
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, previous,
                    data.pressEventCamera, out var before) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, current,
                    data.pressEventCamera, out var after)) return;
            ChangeView(factor, before, after);
        }
        public void OnPointerClick(PointerEventData data)
        {
            if (!CanActivate) return;
            BlankClicked?.Invoke();
            if (Time.unscaledTime - lastBlankTap < .45f) { lastBlankTap = -10; ResetFocus(); }
            else lastBlankTap = Time.unscaledTime;
        }
        private void OnEnable()
        {
            LovePlusHighDefinitionUi.Changed += RefreshMaterials;
            LovePlusWorldResolution.GraphicsScaleChanged += OnGraphicsQualityChanged;
            if (scene != null) scene.SetActive(true);
            if (cameraOwner != null && target == null) ResizeTarget();
            RefreshMaterials();
        }
        private void OnDisable()
        {
            StopFocus();
            LovePlusHighDefinitionUi.Changed -= RefreshMaterials;
            LovePlusWorldResolution.GraphicsScaleChanged -= OnGraphicsQualityChanged;
            pointers.Clear(); gesture = false;
            if (cameraOwner != null) cameraOwner.targetTexture = null;
            var raw = GetComponent<RawImage>();
            if (raw != null) raw.texture = null;
            if (target != null)
            {
                target.Release();
                if (Application.isPlaying) Destroy(target);
                else DestroyImmediate(target);
                target = null;
            }
            if (scene != null) scene.SetActive(false);
        }
        private void OnRectTransformDimensionsChange()
        {
            if (cameraOwner == null) return;
            if (ResizeTarget())
            {
                StopFocus();
                SetFitLimits();
            }
            UpdatePortraitSurface();
            ViewChanged?.Invoke();
        }
        private void OnDestroy()
        {
            if (cameraOwner != null) cameraOwner.targetTexture = null;
            if (scene != null) Destroy(scene);
            if (target != null) { target.Release(); Destroy(target); }
            foreach (var value in owned) if (value != null) Destroy(value);
        }
    }
}
