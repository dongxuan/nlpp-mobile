using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using LovePlus.Models;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Independent SDCharacter host for Home2259b0; never changes the story actor.</summary>
    public sealed class LovePlusHomeSdPresenter : MonoBehaviour
    {
        [Serializable] private sealed class Document
        {
            public string schema;
            public float framesPerSecond, blinkMinimumMilliseconds, blinkRandomMilliseconds;
            public LovePlusSdResultModel[] models;
            public LovePlusSdResultSelection[] states;
        }
        //28 is isolated from Title/photography29 and result SD30.
        private const int Layer = 28;
        private Document document;
        private RawImage image;
        private RenderTexture target;
        private GameObject stage, model;
        private Camera camera;
        private GltfImport importer;
        private Animation animation;
        private readonly List<Material> faces = new List<Material>();
        private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
        private CancellationTokenSource cancellation;
        private Coroutine pendingActivation;
        private TimeBudgetPerFrameDeferAgent deferAgent;
        private int loadedModelSelector = -1;
        public int ModelImportCount { get; private set; }
        private Func<LovePlusHomeSdRules.Selection> select;
        private Func<DateTime> clock;
        private Func<bool> appointmentToday;
        private Func<bool> deferActivation;
        private Action<uint> playSound;
        private Func<float> randomUnit;
        private LovePlusHomeSdRules.Selection selection;
        private LovePlusSdResultSelection state;
        private int girl, phase, nextFace, nextSound;
        private float elapsed, hold, blinkAt, blinkEnd;
        private int lastRenderedFrame = int.MinValue;
        private Texture2D lastFaceBaseTexture, lastFaceDetailTexture;
        private LovePlusSdFaceKey face;
        private Bounds framingBounds;
        private bool hasFramingBounds;
        public bool IsReady => model != null && animation != null && phase != 4;
        public int ModelSelector => selection.Model;
        public int MotionState => state?.state ?? -1;
        public string LoadError { get; private set; }

        public void Configure(int heroine, Func<LovePlusHomeSdRules.Selection> selectionProvider,
            Func<DateTime> clockProvider, Func<bool> hasAppointmentToday, Func<float> random,
            Action<uint> sound, Func<bool> shouldDeferActivation = null)
        {
            girl = heroine; select = selectionProvider; clock = clockProvider;
            appointmentToday = hasAppointmentToday; playSound = sound; randomUnit = random;
            deferActivation = shouldDeferActivation;
            image = GetComponent<RawImage>(); image.raycastTarget = false;
            image.enabled = false;
            ScheduleActivation();
        }

        public void RestartForRoomEntry()
        {
            if (select == null) return;
            ScheduleActivation();
        }

        private void ClearTarget()
        {
            if (target == null || !target.IsCreated()) return;
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.clear);
            RenderTexture.active = previous;
        }

        private void ScheduleActivation()
        {
            if (!isActiveAndEnabled) return;
            if (pendingActivation != null) StopCoroutine(pendingActivation);
            phase = 4;
            if (image != null) image.enabled = false;
            ClearTarget();
            if (stage != null) stage.SetActive(false);
            pendingActivation = StartCoroutine(ActivateAfterFirstPaint());
        }

        private IEnumerator ActivateAfterFirstPaint()
        {
            // Give the room enough breathing room to finish layout, paint and
            // accept quick menu taps before importing or activating the SD stage.
            yield return null;
            var delay = model == null ? .45f : .22f;
            var deadline = Time.realtimeSinceStartupAsDouble + delay;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (!isActiveAndEnabled) { pendingActivation = null; yield break; }
                yield return null;
            }
            while (isActiveAndEnabled && deferActivation?.Invoke() == true)
                yield return null;
            pendingActivation = null;
            if (isActiveAndEnabled) _ = LoadAsync();
        }

        private void CreateStage()
        {
            ResizeTarget();
            stage = new GameObject("Home SD Offscreen Stage"); stage.SetActive(false);
            var cameraObject = new GameObject("Camera"); cameraObject.transform.SetParent(stage.transform, false);
            camera = cameraObject.AddComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear; camera.orthographic = true; camera.nearClipPlane = .01f;
            camera.farClipPlane = 100; camera.cullingMask = 1 << Layer; camera.targetTexture = target;
            camera.allowMSAA = true; camera.allowHDR = false;
            // Drive rendering explicitly at the SD clip's native 30 fps cadence instead of every 60/120 Hz frame.
            camera.enabled = false;
            foreach (var other in Camera.allCameras) if (other != camera) other.cullingMask &= ~(1 << Layer);
        }
        private async Task LoadAsync()
        {
            cancellation?.Cancel(); cancellation?.Dispose(); cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            phase = 4;
            if (image != null) image.enabled = false;
            ClearTarget();
            if (stage != null) stage.SetActive(false);
            GltfImport pending = null; GameObject container = null;
            try
            {
                if (document == null)
                {
                    var builtIn = LovePlusResources.Load<TextAsset>("LovePlusDemo/UI/HomeSd/home_sd_contract");
                    string json;
                    if (builtIn != null)
                    {
                        json = builtIn.text;
                    }
                    else
                    {
                        var contractPath = PathFor("home_sd_contract.json");
                        json = await Task.Run(() => File.ReadAllText(contractPath), token);
                        token.ThrowIfCancellationRequested();
                    }
                    document = JsonUtility.FromJson<Document>(json);
                    if (document?.schema != "loveplus-home-sd-v1" || document.models?.Length != 34 || document.states?.Length != 48)
                        throw new InvalidDataException("Original Home SD content is incomplete.");
                }
                if (stage == null) CreateStage();
                else ResizeTarget();
                selection = select();
                if (model != null && animation != null && loadedModelSelector == selection.Model)
                {
                    ActivateSelection();
                    return;
                }
                var selected = document.models.Single(row => row.selector == selection.Model);
                if (deferAgent == null)
                {
                    deferAgent = gameObject.AddComponent<TimeBudgetPerFrameDeferAgent>();
                    deferAgent.SetFrameBudget(.15f);
                }
                pending = new GltfImport(deferAgent: deferAgent, materialGenerator: new LovePlusModelMaterialGenerator());
                ModelImportCount++;
                var modelPath = PathFor(selected.model);
                var facePathsToPreload = CollectUnloadedFaceTexturePaths();
                var (bytes, preloadedFaceBytes) = await Task.Run(() =>
                {
                    var modelBytes = File.ReadAllBytes(modelPath);
                    var faceMap = new Dictionary<string, byte[]>(facePathsToPreload.Count, StringComparer.Ordinal);
                    foreach (var relativePath in facePathsToPreload)
                    {
                        token.ThrowIfCancellationRequested();
                        faceMap[relativePath] = File.ReadAllBytes(PathFor(relativePath));
                    }
                    return (modelBytes, faceMap);
                }, token);
                token.ThrowIfCancellationRequested();
                await UploadPreloadedFaceTexturesAsync(preloadedFaceBytes, token);
                if (!await pending.LoadGltfBinary(bytes, null, new ImportSettings
                    { AnimationMethod = AnimationMethod.Legacy, GenerateMipMaps = true,
                      AnisotropicFilterLevel = 4, NodeNameMethod = NameImportMethod.Original }, token))
                    throw new InvalidDataException("Unable to read original Home SD model.");
                token.ThrowIfCancellationRequested();
                container = new GameObject("SD Character"); container.SetActive(false);
                container.transform.SetParent(stage.transform, false);
                if (!await pending.InstantiateMainSceneAsync(new GameObjectInstantiator(pending, container.transform,
                    settings: new InstantiationSettings { Layer = Layer, SkinUpdateWhenOffscreen = true,
                        SceneObjectCreation = SceneObjectCreation.Always }), token))
                    throw new InvalidDataException("Unable to instantiate original Home SD model.");
                token.ThrowIfCancellationRequested();
                DestroyModel(); model = container; importer = pending; container = null; pending = null;
                foreach (var transform in model.GetComponentsInChildren<Transform>(true)) transform.gameObject.layer = Layer;
                ApplyMaterials(); animation = model.GetComponentInChildren<Animation>(true);
                if (animation == null) throw new InvalidDataException("Home SD model has no original motion clips.");
                loadedModelSelector = selection.Model;
                ActivateSelection();
                Debug.Log($"LOVEPLUS_HOME_SD_READY: girl={girl}, selector={selection.Model}, entry={selection.EntryState}");
            }
            catch (OperationCanceledException) { }
            catch (Exception exception)
            {
                if (!token.IsCancellationRequested)
                { LoadError = exception.Message; Debug.LogWarning("LOVEPLUS_HOME_SD_FAILED: " + exception); }
            }
            finally { if (container != null) Destroy(container); pending?.Dispose(); }
        }
        private void ActivateSelection()
        {
            model.SetActive(true);
            stage.SetActive(isActiveAndEnabled);
            // Reset the entry/idle choice using current rules without importing
            // an unchanged model again on every submenu return.
            if (!hasFramingBounds)
            {
                var idle = document.states.Single(row => row.heroine == girl && row.state == selection.IdleState);
                animation.GetClip(idle.motion).SampleAnimation(animation.gameObject, 0);
                CaptureFramingBounds();
            }
            Frame();
            lastRenderedFrame = int.MinValue;
            lastFaceBaseTexture = null;
            lastFaceDetailTexture = null;
            ClearTarget();
            phase = 0; PlayState(selection.EntryState);
            image.enabled = true;
            LoadError = null;
        }

        private void ApplyMaterials()
        {
            faces.Clear();
            var basic = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlit");
            var facial = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/SdFaceComposite");
            if (basic == null || facial == null) throw new InvalidDataException("Home SD shaders unavailable.");
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                foreach (var material in renderer.materials)
                {
                    var texture = material.mainTexture;
                    var isFace = texture != null && texture.name.IndexOf("face00", StringComparison.OrdinalIgnoreCase) >= 0;
                    material.shader = isFace ? facial : basic;
                    if (material.HasProperty("_Color")) material.color = Color.white;
                    if (isFace) faces.Add(material);
                    else { material.mainTexture = texture; material.SetColor("_FragmentPrimary", Color.white); material.SetColor("_FragmentSecondary", Color.clear); }
                }
        }
        private void PlayState(int value)
        {
            state = document.states.Single(row => row.heroine == girl && row.state == value);
            if (animation[state.motion] == null) throw new InvalidDataException("Home SD clip is missing: " + state.motion);
            animation.Stop();
            foreach (AnimationState clip in animation) { clip.speed = 0; clip.wrapMode = WrapMode.ClampForever; }
            animation.Play(state.motion); elapsed = 0; nextFace = nextSound = 0; face = null;
            Sample();
        }
        private int framingRevision;
        private void Update()
        {
            if (!IsReady || stage == null) return;
            if (framingRevision != LovePlusCharacterFraming.Revision)
            {
                Frame();
                lastRenderedFrame = int.MinValue;
            }
            elapsed += Time.unscaledDeltaTime;
            if (phase == 3)
            {
                if (elapsed > 60) { phase = 4; _ = LoadAsync(); }
                return;
            }
            if (phase == 4) return;
            Sample();
            if (phase == 0 && (state.loop || elapsed * LovePlusHomeSdTiming.FramesPerSecond >= state.durationFrames))
            {
                phase = 1; hold = appointmentToday() ? 15 : 30;
                PlayState(selection.IdleState);
            }
            else if (phase == 1 && elapsed > hold)
            {
                if (clock().Hour < 8) HideForInterval();
                else { phase = 2; PlayState(clock().Hour >= 21 ? 3 : 2); }
            }
            else if (phase == 2 && elapsed * LovePlusHomeSdTiming.FramesPerSecond >= state.durationFrames) HideForInterval();
        }
        private void HideForInterval()
        { phase = 3; elapsed = 0; stage.SetActive(false); image.enabled = false; }
        private void Sample()
        {
            var frame = LovePlusHomeSdTiming.FrameAt(elapsed, state.durationFrames, state.loop);
            var quantizedFrame = Mathf.FloorToInt(frame);
            var frameAdvanced = quantizedFrame != lastRenderedFrame;
            var faceChanged = false;
            while (nextFace < state.faces.Length && state.faces[nextFace].frame <= frame)
            { face = state.faces[nextFace++]; NextBlink(); faceChanged = true; }
            if (face != null)
            {
                if (elapsed > blinkEnd) NextBlink();
                var baseTex = Texture(face.baseTexture);
                var detailTex = Texture(elapsed >= blinkAt ? face.closedTexture : face.openTexture);
                if (faceChanged || !ReferenceEquals(baseTex, lastFaceBaseTexture) || !ReferenceEquals(detailTex, lastFaceDetailTexture))
                {
                    lastFaceBaseTexture = baseTex;
                    lastFaceDetailTexture = detailTex;
                    faceChanged = true;
                    foreach (var material in faces)
                    {
                        material.SetTexture("_BaseTex", baseTex);
                        material.SetTexture("_DetailTex", detailTex);
                    }
                }
            }
            while (nextSound < state.sounds.Length && state.sounds[nextSound].frame <= frame)
                playSound?.Invoke(state.sounds[nextSound++].selector);
            if (!frameAdvanced && !faceChanged) return;
            lastRenderedFrame = quantizedFrame;
            var clip = animation[state.motion];
            clip.time = LovePlusHomeSdTiming.ClipSeconds(frame, state.durationFrames, clip.length);
            animation.Sample();
            if (camera != null && stage != null && stage.activeInHierarchy)
                camera.Render();
        }
        private void NextBlink()
        {
            blinkAt = elapsed + (document.blinkMinimumMilliseconds + randomUnit() * document.blinkRandomMilliseconds) / 1000;
            blinkEnd = blinkAt + 3 / 60f;
        }
        private List<string> CollectUnloadedFaceTexturePaths()
        {
            var pendingPaths = new HashSet<string>(StringComparer.Ordinal);
            if (document?.states != null)
            {
                foreach (var row in document.states)
                {
                    if (row == null || row.heroine != girl || row.faces == null) continue;
                    foreach (var item in row.faces)
                    {
                        if (item == null) continue;
                        if (!string.IsNullOrEmpty(item.baseTexture) && !textures.ContainsKey(item.baseTexture))
                            pendingPaths.Add(item.baseTexture);
                        if (!string.IsNullOrEmpty(item.openTexture) && !textures.ContainsKey(item.openTexture))
                            pendingPaths.Add(item.openTexture);
                        if (!string.IsNullOrEmpty(item.closedTexture) && !textures.ContainsKey(item.closedTexture))
                            pendingPaths.Add(item.closedTexture);
                    }
                }
            }
            return pendingPaths.ToList();
        }

        private async Task UploadPreloadedFaceTexturesAsync(Dictionary<string, byte[]> preloaded, CancellationToken token)
        {
            if (preloaded == null || preloaded.Count == 0) return;
            var decodedThisFrame = 0;
            foreach (var pair in preloaded)
            {
                token.ThrowIfCancellationRequested();
                if (textures.ContainsKey(pair.Key) || pair.Value == null) continue;
                var result = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!result.LoadImage(pair.Value, true)) { Destroy(result); throw new InvalidDataException(pair.Key); }
                result.wrapMode = TextureWrapMode.Clamp;
                textures.Add(pair.Key, result);
                if (++decodedThisFrame >= 2)
                {
                    decodedThisFrame = 0;
                    await Task.Yield();
                }
            }
        }

        private Texture2D Texture(string path)
        {
            if (textures.TryGetValue(path, out var result)) return result;
            result = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!result.LoadImage(File.ReadAllBytes(PathFor(path)), true)) { Destroy(result); throw new InvalidDataException(path); }
            result.wrapMode = TextureWrapMode.Clamp; textures.Add(path, result); return result;
        }
        private void CaptureFramingBounds()
        {
            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            framingBounds = bounds;
            hasFramingBounds = true;
        }
        private void Frame()
        {
            if (camera == null || !hasFramingBounds) return;
            var bounds = framingBounds;
            camera.aspect = (float)target.width / target.height;
            var size = Mathf.Max(.1f, bounds.size.y * .56f,
                bounds.size.x / (2 * camera.aspect) * 1.1f);
            var center = new Vector3(bounds.center.x, bounds.center.y,
                bounds.max.z + Mathf.Max(.1f, Mathf.Max(bounds.size.x, bounds.size.y)) * 2.2f);
            camera.transform.rotation = Quaternion.Euler(0, 180, 0);
            framingRevision = LovePlusCharacterFraming.Revision;
            LovePlusCharacterFraming.Orthographic(camera, size, center);
        }
        private void OnRectTransformDimensionsChange()
        {
            if (image == null || target == null || !isActiveAndEnabled || phase == 4) return;
            ResizeTarget();
            Frame();
            lastRenderedFrame = int.MinValue;
            if (camera != null && stage != null && stage.activeInHierarchy && IsReady)
                camera.Render();
        }
        private void ResizeTarget()
        {
            var rect = ((RectTransform)transform).rect;
            var logicalWidth = rect.width > 1f ? rect.width : 240f;
            var logicalHeight = rect.height > 1f ? rect.height : 120f;
            var canvasScale = image != null && image.canvas != null && image.canvas.scaleFactor > 0f
                ? image.canvas.scaleFactor
                : 2.5f;
            // Match physical screen pixel density (with 1.25x supersampling) and clamp
            // uniformly so aspect ratio stays 1:1 with the UI rect and avoids stretching.
            var pixelScale = Mathf.Max(canvasScale, 2.5f) * 1.25f;
            var rawWidth = logicalWidth * pixelScale;
            var rawHeight = logicalHeight * pixelScale;
            var maxSide = Mathf.Min(1024, SystemInfo.maxTextureSize);
            var longest = Mathf.Max(rawWidth, rawHeight);
            if (longest > maxSide)
            {
                var shrink = maxSide / longest;
                rawWidth *= shrink;
                rawHeight *= shrink;
            }
            var width = Mathf.Clamp(Mathf.CeilToInt(rawWidth), 64, maxSide);
            var height = Mathf.Clamp(Mathf.CeilToInt(rawHeight), 64, maxSide);
            var msaa = ResolveMsaaSamples();
            if (target != null && target.width == width && target.height == height && target.antiAliasing == msaa) return;
            var previous = target;
            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "Home SD",
                antiAliasing = msaa,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            target.Create(); image.texture = target;
            if (camera != null) camera.targetTexture = target;
            if (previous != null) { previous.Release(); Destroy(previous); }
        }

        private static int ResolveMsaaSamples()
        {
            var descriptor = new RenderTextureDescriptor(64, 64, RenderTextureFormat.ARGB32, 24) { msaaSamples = 4 };
            var supported = SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor);
            if (supported >= 4) return 4;
            if (supported >= 2) return 2;
            return 1;
        }
        private void OnEnable() { if (select != null) ScheduleActivation(); }
        private void OnDisable()
        {
            if (pendingActivation != null) StopCoroutine(pendingActivation);
            pendingActivation = null;
            cancellation?.Cancel();
            phase = 4;
            if (image != null) image.enabled = false;
            ClearTarget();
            if (stage != null) stage.SetActive(false);
        }
        private void DestroyModel()
        {
            if (model != null)
            {
                foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                    foreach (var material in renderer.materials) Destroy(material);
                Destroy(model);
            }
            model = null; animation = null; loadedModelSelector = -1; importer?.Dispose(); importer = null; faces.Clear(); hasFramingBounds = false;
        }
        private void OnDestroy()
        {
            cancellation?.Cancel(); cancellation?.Dispose(); DestroyModel();
            foreach (var texture in textures.Values) Destroy(texture);
            if (camera != null) camera.targetTexture = null;
            if (stage != null) Destroy(stage);
            if (target != null) { target.Release(); Destroy(target); }
        }
        private static string PathFor(string path)
        {
#if UNITY_EDITOR
            var local = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "resource/models/home-sd/native", path));
            if (File.Exists(local)) return local;
            var romLocal = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "resource/rom/ui/home-sd/native", path));
            if (File.Exists(romLocal)) return romLocal;
#endif
            var romRoot = LovePlusResources.RomRoot;
            if (!string.IsNullOrEmpty(romRoot))
            {
                var romCandidate = Path.Combine(romRoot, "ui/home-sd/native", path);
                if (File.Exists(romCandidate)) return romCandidate;
            }
            return Path.Combine(LovePlusExternalContentRoot.DefaultPath, "ui/home-sd/native", path);
        }
    }
}
