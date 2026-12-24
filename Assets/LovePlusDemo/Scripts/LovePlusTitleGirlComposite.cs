using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Composites the live TitleGirl between the logo and touch UI.</summary>
    public sealed class LovePlusTitleGirlComposite : MonoBehaviour
    {
        // Separate from the story-result SD stage (30) and render probes (31).
        private const int RenderLayer = 29;
        private readonly Dictionary<GameObject, int> originalLayers =
            new Dictionary<GameObject, int>();
        private static readonly string[] CoverageProperties =
        {
            "_PortraitCoverage", "_NativeColorMask", "_NativeSrcBlendAlpha",
            "_NativeDstBlendAlpha", "_NativeBlendOpAlpha"
        };
        private readonly Dictionary<Material, float[]> originalCoverage =
            new Dictionary<Material, float[]>();
        private RawImage image;
        private Camera portraitCamera;
        private RenderTexture target;
        private Camera framingCamera;
        private float nativeFieldOfView;
        private System.Action<Camera> cameraBindingObserver;
        public Camera PortraitCamera => portraitCamera;
        public void SetCameraBindingObserver(System.Action<Camera> observer) => cameraBindingObserver = observer;
        public void SetFramingCamera(Camera camera, float nativeFieldOfView)
        {
            framingCamera = camera;
            this.nativeFieldOfView = nativeFieldOfView;
        }
        private void LateUpdate()
        {
            if (portraitCamera == null || framingCamera == null) return;
            RefreshViewport();
            portraitCamera.transform.SetPositionAndRotation(framingCamera.transform.position, framingCamera.transform.rotation);
            portraitCamera.orthographic = framingCamera.orthographic;
            portraitCamera.nearClipPlane = framingCamera.nearClipPlane;
            portraitCamera.farClipPlane = framingCamera.farClipPlane;
        }

        public void RefreshViewport()
        {
            if (portraitCamera == null || image == null) return;
            var rect = image.rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f) return;
            const int renderWidth = 720;
            var renderHeight = Mathf.Clamp(Mathf.RoundToInt(renderWidth * rect.height / rect.width),
                1, SystemInfo.maxTextureSize);
            if (target == null || target.width != renderWidth || target.height != renderHeight)
            {
                var previous = target;
                target = new RenderTexture(renderWidth, renderHeight, 24, RenderTextureFormat.ARGB32)
                {
                    name = "TitleGirl Transparent Portrait",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                target.Create();
                portraitCamera.targetTexture = target;
                image.texture = target;
                if (previous != null)
                {
                    previous.Release();
                    Destroy(previous);
                }
            }
            // Narrow phones retain the horizontal framing and open vertically.
            // On a wider portrait/tablet keep at least the original rotated
            // Girl screen's240x400 vertical aperture, so merging into the
            // Title screen does not crop the head at the top of a240x320 view.
            portraitCamera.aspect = target.width / (float)target.height;
            if (nativeFieldOfView > 0f)
                // The framing camera already supplies the adjusted position.
                portraitCamera.fieldOfView = LovePlusCharacterFraming.FieldOfView(
                    LovePlusCameraPresentationController.PortableVerticalFieldOfView(
                        nativeFieldOfView, Mathf.Min(portraitCamera.aspect, 240f / 400f)));
        }

        public void Initialize(RawImage portraitImage)
        {
            image = portraitImage;
            image.enabled = false;
        }

        public void Bind(GameObject character)
        {
            ReleaseCharacter();
            if (character == null)
            {
                return;
            }
            if (portraitCamera == null)
            {
                var cameraObject = new GameObject("TitleGirl Camera", typeof(Camera));
                // Keep world-space camera transforms independent of Canvas scale.
                portraitCamera = cameraObject.GetComponent<Camera>();
                portraitCamera.enabled = false;
                portraitCamera.clearFlags = CameraClearFlags.SolidColor;
                portraitCamera.backgroundColor = Color.clear;
                portraitCamera.cullingMask = 1 << RenderLayer;
                portraitCamera.allowHDR = false;
            }
            RefreshViewport();
            foreach (var child in character.GetComponentsInChildren<Transform>(true))
            {
                originalLayers.Add(child.gameObject, child.gameObject.layer);
                child.gameObject.layer = RenderLayer;
            }
            foreach (var renderer in character.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var source in renderer.sharedMaterials)
                {
                    if (source == null || originalCoverage.ContainsKey(source) ||
                        !source.HasProperty("_PortraitCoverage"))
                    {
                        continue;
                    }
                    var colorMask = source.HasProperty("_NativeColorMask")
                        ? (int)source.GetFloat("_NativeColorMask")
                        : (int)UnityEngine.Rendering.ColorWriteMask.All;
                    if ((colorMask & (int)(UnityEngine.Rendering.ColorWriteMask.Red |
                                           UnityEngine.Rendering.ColorWriteMask.Green |
                                           UnityEngine.Rendering.ColorWriteMask.Blue)) == 0)
                    {
                        continue;
                    }
                    var srcBlend = source.HasProperty("_NativeSrcBlend")
                        ? (UnityEngine.Rendering.BlendMode)(int)source.GetFloat("_NativeSrcBlend")
                        : UnityEngine.Rendering.BlendMode.One;
                    var dstBlend = source.HasProperty("_NativeDstBlend")
                        ? (UnityEngine.Rendering.BlendMode)(int)source.GetFloat("_NativeDstBlend")
                        : UnityEngine.Rendering.BlendMode.Zero;
                    var isOpaqueOverwrite = srcBlend == UnityEngine.Rendering.BlendMode.One &&
                                            dstBlend == UnityEngine.Rendering.BlendMode.Zero;
                    var isAlphaBlended = srcBlend == UnityEngine.Rendering.BlendMode.SrcAlpha &&
                                         (dstBlend == UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha ||
                                          dstBlend == UnityEngine.Rendering.BlendMode.One);
                    if (!isOpaqueOverwrite && !isAlphaBlended)
                    {
                        continue;
                    }
                    // These are avatar-owned runtime materials. Preserve their
                    // native uniform arrays and live controller bindings; only
                    // override offscreen RT alpha coverage temporarily, restoring it on release.
                    // Opaque/cutout Blend One Zero materials always write full coverage for
                    // surviving pixels (NativeAlphaTest discards cutout pixels earlier).
                    // Alpha-blended overlays (glasses, translucent accessories, lashes) write
                    // Porter-Duff OVER alpha so regions outside the opaque silhouette remain visible.
                    var original = new float[CoverageProperties.Length];
                    for (var index = 0; index < original.Length; index++)
                    {
                        original[index] = source.GetFloat(CoverageProperties[index]);
                    }
                    originalCoverage.Add(source, original);
                    source.SetFloat("_NativeColorMask",
                        colorMask | (int)UnityEngine.Rendering.ColorWriteMask.Alpha);
                    source.SetFloat("_NativeBlendOpAlpha", (float)UnityEngine.Rendering.BlendOp.Add);
                    if (isOpaqueOverwrite)
                    {
                        source.SetFloat("_PortraitCoverage", 1f);
                        source.SetFloat("_NativeSrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                        source.SetFloat("_NativeDstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.Zero);
                    }
                    else
                    {
                        source.SetFloat("_PortraitCoverage", 0f);
                        source.SetFloat("_NativeSrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                        source.SetFloat("_NativeDstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    }
                }
            }
            cameraBindingObserver?.Invoke(portraitCamera);
        }

        public void SetVisible(bool visible)
        {
            visible &= originalLayers.Count > 0;
            if (image != null)
            {
                image.enabled = visible;
            }
            if (portraitCamera != null)
            {
                portraitCamera.enabled = visible;
            }
        }

        public void ReleaseCharacter()
        {
            SetVisible(false);
            cameraBindingObserver?.Invoke(null);
            foreach (var pair in originalLayers)
            {
                if (pair.Key != null)
                {
                    pair.Key.layer = pair.Value;
                }
            }
            originalLayers.Clear();
            foreach (var pair in originalCoverage)
            {
                if (pair.Key != null)
                {
                    for (var index = 0; index < CoverageProperties.Length; index++)
                    {
                        pair.Key.SetFloat(CoverageProperties[index], pair.Value[index]);
                    }
                }
            }
            originalCoverage.Clear();
        }

        private void OnDisable() => ReleaseCharacter();

        private void OnDestroy()
        {
            ReleaseCharacter();
            if (portraitCamera != null)
            {
                portraitCamera.targetTexture = null;
                Destroy(portraitCamera.gameObject);
            }
            if (target != null)
            {
                target.Release();
                Destroy(target);
            }
        }
    }
}
