using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public enum LovePlusStartupPhase
    {
        Hidden,
        Konami,
        Production,
        PatchNotice,
        Loading
    }

    [DisallowMultipleComponent]
    public sealed class LovePlusStartupSequenceController : MonoBehaviour
    {
        public const float KonamiDuration = 1.9f;
        public const float ProductionDuration = 1.9f;
        public const float PatchNoticeDuration = 2.2f;
        // Cached transitions should not replace the scene with a one-frame white page.
        public const float TransitionLoadingDelay = 0.25f;
        public const int LoadingFrameCount = 8;
        public const float LoadingFramesPerSecond = 5f;

        private const float LogoFadeDuration = 0.55f;
        private const float LogoHoldDuration = 0.8f;
        private const float PatchNoticeHoldDuration = 1.1f;
        private const float MinimumGameplayLoadingHoldSeconds = 0.45f;
        private const float GameplayLoadingFadeOutSeconds = 0.40f;

        private const string KonamiResource =
            "LovePlusDemo/UI/Startup/KONAMI_CI_240X400";
        private const string ProductionResource =
            "LovePlusDemo/UI/Startup/ProductionLogo_240X320";
        private const string CesaResource =
            "LovePlusDemo/UI/Startup/CESA_240X400";
        private const string CesaHighDefinitionResource =
            "LovePlusDemo/HighDefinition/UI/Startup/CESA_240X400";
        private const string CesaImagePackEntryId =
            "Package_00089/CESA_240X400.png";
        internal const string RetailJapaneseCesaPngSha256 =
            "fbed94c2425dc730058a98cc76e493ececddd83b04fcccad1f43c30b3f4768c4";
        internal const string RetailJapaneseCesaCropRgbaSha256 =
            "d3dfee547c7a21f9424ab6cf17078334aff980749524ba575a8fd860f7ae699d";
        private const string LoadingResource =
            "LovePlusDemo/UI/Startup/loadingicon_00";

        [Serializable]
        private sealed class PackedImageIndexEntry
        {
            public string id;
            public string pack;
            public long offset;
            public int length;
            public string sha256;
        }

        private GameObject root;
        private CanvasGroup canvasGroup;
        private Image background;
        private RawImage logo;
        private RawImage loadingHeart;
        private Texture2D konamiTexture;
        private Texture2D productionTexture;
        private Texture2D ownedPatchCesaTexture;
        private bool patchCesaResolved;
        private string patchCesaResolvedRomDir;
        private Texture2D loadingTexture;
        private int loadingFrameIndex = -1;
        private float loadingStartedAt;
        private float loadingRequestedAt;
        private int loadingHolds;
        private bool loadingRequested;
        private bool showingDelayedLoading;
        private bool smoothDismissActive;
        private Func<bool> hasScenarioFade;

        public void BindScenarioFade(Func<bool> isVisibleOrAnimating)
        {
            hasScenarioFade = isVisibleOrAnimating;
        }

        private sealed class LoadingHold : IDisposable
        {
            private LovePlusStartupSequenceController owner;
            public LoadingHold(LovePlusStartupSequenceController owner) { this.owner = owner; }
            public void Dispose()
            {
                if (owner == null) return;
                var previous = owner;
                owner = null;
                previous.loadingHolds--;
                if (!previous.loadingRequested && previous.loadingHolds == 0)
                    previous.HideLoading();
            }
        }

        // Independent operations can overlap (script, model, result, save).
        // Completing one operation must not dismiss another operation's loading page.
        public IDisposable HoldLoading()
        {
            if (root == null)
                throw new InvalidOperationException("Startup sequence is not initialized.");
            if (!IsLoading) loadingRequestedAt = Time.realtimeSinceStartup;
            loadingHolds++;
            if (Phase == LovePlusStartupPhase.Hidden)
                ShowTransparentLoadingBlocker();
            return new LoadingHold(this);
        }

        private void ShowTransparentLoadingBlocker()
        {
            if (smoothDismissActive)
            {
                StopAllCoroutines();
                smoothDismissActive = false;
            }
            if (canvasGroup != null) canvasGroup.alpha = 1f;
            root.SetActive(true);
            root.transform.SetAsLastSibling();
            background.color = Color.clear;
            background.raycastTarget = true;
            logo.gameObject.SetActive(false);
            loadingHeart.gameObject.SetActive(false);
            Phase = LovePlusStartupPhase.Hidden;
            showingDelayedLoading = false;
        }

        // Explicit player actions such as confirming a save need visible
        // feedback before synchronous restoration can occupy the main thread.
        // Keep the same independent ownership as ordinary delayed holds.
        public IDisposable HoldVisibleLoading(bool showHeart = true)
        {
            var hold = HoldLoading();
            DisplayLoading(Color.white, showHeart);
            return hold;
        }

        public LovePlusStartupPhase Phase { get; private set; } =
            LovePlusStartupPhase.Hidden;
        public int LoadingFrameIndex => loadingFrameIndex;
        public int LoadingPresentationCount { get; private set; }
        public bool IsLoading => loadingRequested || loadingHolds > 0;
        public bool UsesOriginalResources =>
            konamiTexture != null && productionTexture != null && loadingTexture != null;
        public bool HasLocalizedPatchNotice
        {
            get
            {
                EnsurePatchNoticeTexture();
                return ownedPatchCesaTexture != null;
            }
        }

        public void Initialize(Transform canvasRoot)
        {
            if (canvasRoot == null)
            {
                throw new ArgumentNullException(nameof(canvasRoot));
            }

            root = CreateRectObject("Startup Sequence", canvasRoot);
            Stretch((RectTransform)root.transform);
            canvasGroup = root.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 1f;
            background = root.AddComponent<Image>();
            background.color = Color.white;
            background.raycastTarget = true;

            var logoObject = CreateRectObject("Startup Logo", root.transform);
            logo = logoObject.AddComponent<RawImage>();
            logo.raycastTarget = false;

            var heartObject = CreateRectObject("Original Loading Heart", root.transform);
            var heartRect = (RectTransform)heartObject.transform;
            heartRect.anchorMin = new Vector2(1f, 0f);
            heartRect.anchorMax = new Vector2(1f, 0f);
            heartRect.pivot = new Vector2(1f, 0f);
            heartRect.anchoredPosition = new Vector2(-8f, 8f);
            heartRect.sizeDelta = new Vector2(32f, 32f);
            loadingHeart = heartObject.AddComponent<RawImage>();
            loadingHeart.raycastTarget = false;
            loadingHeart.gameObject.SetActive(false);

            EnsureStartupTextures();
            root.SetActive(false);
        }

        private void EnsureStartupTextures()
        {
            if (konamiTexture == null) konamiTexture = LoadTexture(KonamiResource);
            if (productionTexture == null) productionTexture = LoadTexture(ProductionResource);
            if (loadingTexture == null)
            {
                loadingTexture = LoadTexture(LoadingResource);
                if (loadingHeart != null && loadingTexture != null)
                    loadingHeart.texture = loadingTexture;
            }
        }

        public void ShowLoading()
        {
            ShowLoading(Color.white);
        }

        public void ShowLoading(Color backgroundColor)
        {
            loadingRequested = true;
            DisplayLoading(backgroundColor);
        }

        private void DisplayLoading(Color backgroundColor, bool showHeart = true, bool delayed = false)
        {
            if (root == null)
            {
                throw new InvalidOperationException("Startup sequence is not initialized.");
            }
            showingDelayedLoading = delayed;
            if (Phase == LovePlusStartupPhase.Loading) return;
            StopAllCoroutines();
            smoothDismissActive = false;
            if (canvasGroup != null) canvasGroup.alpha = 1f;
            root.SetActive(true);
            root.transform.SetAsLastSibling();
            background.color = backgroundColor;
            background.raycastTarget = true;
            logo.gameObject.SetActive(false);
            EnsureStartupTextures();
            loadingHeart.gameObject.SetActive(showHeart && loadingTexture != null);
            Phase = LovePlusStartupPhase.Loading;
            LoadingPresentationCount++;
            loadingStartedAt = Time.realtimeSinceStartup;
            loadingFrameIndex = -1;
            if (loadingTexture != null) SetLoadingFrame(0);
        }

        public void HideLoading()
        {
            loadingRequested = false;
            if (loadingHolds > 0) return;
            if (root == null || Phase == LovePlusStartupPhase.Konami ||
                Phase == LovePlusStartupPhase.Production ||
                Phase == LovePlusStartupPhase.PatchNotice)
            {
                return;
            }

            var wasVisibleGameplayLoading = Application.isPlaying && !Application.isBatchMode &&
                Phase == LovePlusStartupPhase.Loading && LoadingPresentationCount > 1;
            StopAllCoroutines();
            smoothDismissActive = false;
            Phase = LovePlusStartupPhase.Hidden;
            if (wasVisibleGameplayLoading)
            {
                smoothDismissActive = true;
                StartCoroutine(SmoothDismissLoadingCoroutine(loadingStartedAt));
                return;
            }

            if (canvasGroup != null) canvasGroup.alpha = 1f;
            background.raycastTarget = true;
            logo.gameObject.SetActive(false);
            loadingHeart.gameObject.SetActive(false);
            root.SetActive(false);
        }

        private IEnumerator SmoothDismissLoadingCoroutine(float startedAt)
        {
            while (!IsLoading && smoothDismissActive &&
                   Time.realtimeSinceStartup - startedAt < MinimumGameplayLoadingHoldSeconds)
            {
                var elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - startedAt);
                SetLoadingFrame(Mathf.FloorToInt(elapsed * LoadingFramesPerSecond));
                yield return null;
            }
            if (!IsLoading && smoothDismissActive)
            {
                yield return new WaitForEndOfFrame();
                yield return null;
                yield return new WaitForEndOfFrame();
                yield return null;
                yield return null;
            }
            if (IsLoading || !smoothDismissActive) yield break;
            background.raycastTarget = false;
            var fadeElapsed = 0f;
            while (!IsLoading && smoothDismissActive && fadeElapsed < GameplayLoadingFadeOutSeconds)
            {
                fadeElapsed += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
                var t = Mathf.Clamp01(fadeElapsed / GameplayLoadingFadeOutSeconds);
                if (canvasGroup != null)
                    canvasGroup.alpha = 1f - (0.5f - Mathf.Cos(t * Mathf.PI) * 0.5f);
                yield return null;
            }
            if (IsLoading || !smoothDismissActive) yield break;
            smoothDismissActive = false;
            if (canvasGroup != null) canvasGroup.alpha = 1f;
            background.raycastTarget = true;
            logo.gameObject.SetActive(false);
            loadingHeart.gameObject.SetActive(false);
            root.SetActive(false);
        }

        public void PlayCopyrightPages(Action onComplete)
        {
            if (root == null)
            {
                throw new InvalidOperationException("Startup sequence is not initialized.");
            }
            StopAllCoroutines();
            smoothDismissActive = false;
            if (canvasGroup != null) canvasGroup.alpha = 1f;
            background.raycastTarget = true;
            root.SetActive(true);
            root.transform.SetAsLastSibling();
            StartCoroutine(PlayCopyrightPagesCoroutine(onComplete));
        }

        private void UpdateLoadingPresentation(float now)
        {
            // The script keeps its own fade on screen during resource waits.
            // Keep blocking input while the automatic loading page is deferred.
            if (IsLoading && hasScenarioFade?.Invoke() == true)
            {
                if (showingDelayedLoading && Phase == LovePlusStartupPhase.Loading)
                    ShowTransparentLoadingBlocker();
                if (Phase == LovePlusStartupPhase.Hidden) return;
            }
            if (IsLoading && Phase == LovePlusStartupPhase.Hidden &&
                now - loadingRequestedAt >= TransitionLoadingDelay)
                DisplayLoading(Color.white, delayed: true);
            if (Phase != LovePlusStartupPhase.Loading)
            {
                return;
            }
            var elapsed = Mathf.Max(0f, now - loadingStartedAt);
            SetLoadingFrame(Mathf.FloorToInt(elapsed * LoadingFramesPerSecond));
        }

        private void LateUpdate()
        {
            UpdateLoadingPresentation(Time.realtimeSinceStartup);
            if ((Phase != LovePlusStartupPhase.Hidden || IsLoading || smoothDismissActive) && root != null)
            {
                root.transform.SetAsLastSibling();
            }
        }

        private IEnumerator PlayCopyrightPagesCoroutine(Action onComplete)
        {
            loadingRequested = false;
            EnsureStartupTextures();
#if (UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
            // Original copyright splash textures live inside rom/packs/*.lpar;
            // wait briefly for ROM mount so they render instead of skipping.
            if (konamiTexture == null && productionTexture == null &&
                string.IsNullOrEmpty(LovePlus.Content.LovePlusResources.MountedRoot))
            {
                var deadline = Time.realtimeSinceStartup + 3f;
                while (string.IsNullOrEmpty(LovePlus.Content.LovePlusResources.MountedRoot) &&
                       Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                EnsureStartupTextures();
            }
#endif

            background.color = Color.white;
            loadingHeart.gameObject.SetActive(false);

            if (konamiTexture != null)
            {
                Phase = LovePlusStartupPhase.Konami;
                SetLogo(konamiTexture, KonamiResource, 240f, 400f);
                yield return PlayLogoPageCoroutine();
            }

            if (productionTexture != null)
            {
                Phase = LovePlusStartupPhase.Production;
                SetLogo(productionTexture, ProductionResource, 240f, 320f);
                yield return PlayLogoPageCoroutine();
            }

            EnsurePatchNoticeTexture();
            if (ownedPatchCesaTexture != null)
            {
                Phase = LovePlusStartupPhase.PatchNotice;
                SetPatchNoticeLogo(ownedPatchCesaTexture);
                yield return PlayLogoPageCoroutine(PatchNoticeHoldDuration);
            }

            logo.gameObject.SetActive(false);
            root.SetActive(false);
            Phase = LovePlusStartupPhase.Hidden;
            onComplete?.Invoke();
        }

        private IEnumerator PlayLogoPageCoroutine(float holdSeconds = LogoHoldDuration)
        {
            yield return FadeLogoCoroutine(0f, 1f);
            yield return new WaitForSecondsRealtime(holdSeconds);
            yield return FadeLogoCoroutine(1f, 0f);
        }

        private IEnumerator FadeLogoCoroutine(float from, float to)
        {
            var startedAt = Time.realtimeSinceStartup;
            while (true)
            {
                var progress = Mathf.Clamp01(
                    (Time.realtimeSinceStartup - startedAt) / LogoFadeDuration);
                SetLogoAlpha(Mathf.Lerp(from, to, progress));
                if (progress >= 1f)
                {
                    yield break;
                }
                yield return null;
            }
        }

        private void SetLogoAlpha(float alpha)
        {
            var color = logo.color;
            color.a = alpha;
            logo.color = color;
        }

        private void SetLogo(Texture2D texture, string resource, float width, float height)
        {
            var rect = (RectTransform)logo.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            logo.texture = texture;
            // The recovered TEXI PNG keeps its 3DS power-of-two padding. Sample
            // the centres of the first/last authored texels instead of their
            // boundary with transparent padding; bilinear filtering at that
            // boundary produced the thin gray line seen on Android.
            var authored = new Rect(
                0.5f / texture.width,
                (texture.height - height + 0.5f) / texture.height,
                (width - 1f) / texture.width,
                (height - 1f) / texture.height);
            logo.uvRect = authored;
            var replacement = LovePlusHighDefinitionUi.ResolveEmbedded(resource);
            if (replacement?.Texture != null)
            {
                var source = replacement.sourceBounds;
                var target = replacement.targetBounds;
                var center = new Vector2(source.x + source.width / 2, source.y + source.height / 2);
                rect.anchoredPosition = new Vector2(width * ((center.x - authored.x) / authored.width - .5f),
                    height * ((center.y - authored.y) / authored.height - .5f));
                rect.sizeDelta = new Vector2(width * source.width / authored.width, height * source.height / authored.height);
                logo.texture = replacement.Texture;
                logo.uvRect = new Rect(target.x, target.y, target.width, target.height);
            }
            SetLogoAlpha(0f);
            logo.gameObject.SetActive(true);
        }

        private void OnDestroy()
        {
            if (ownedPatchCesaTexture != null)
            {
                Destroy(ownedPatchCesaTexture);
                ownedPatchCesaTexture = null;
            }
        }

        private void EnsurePatchNoticeTexture()
        {
            var romDir = LovePlus.Content.LovePlusResources.ActiveRomDirectoryPath;
            if (patchCesaResolved && string.Equals(patchCesaResolvedRomDir, romDir, StringComparison.Ordinal))
                return;
            patchCesaResolved = true;
            patchCesaResolvedRomDir = romDir;
            if (ownedPatchCesaTexture != null)
            {
                Destroy(ownedPatchCesaTexture);
                ownedPatchCesaTexture = null;
            }
            if (!TryReadRomPatchCesaBytes(romDir, out var pngBytes) || pngBytes == null || pngBytes.Length == 0)
                return;
            if (!TryDecodePatchedCesaTexture(pngBytes, out var decoded))
                return;
            ownedPatchCesaTexture = decoded;
        }

        internal static bool TryDecodePatchedCesaTexture(byte[] romPngBytes, out Texture2D texture)
        {
            texture = null;
            if (romPngBytes == null || romPngBytes.Length < 24)
                return false;
            var fileHash = ComputeSha256Hex(romPngBytes);
            if (string.Equals(fileHash, RetailJapaneseCesaPngSha256, StringComparison.OrdinalIgnoreCase))
                return false;
            var candidate = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            candidate.wrapMode = TextureWrapMode.Clamp;
            if (!candidate.LoadImage(romPngBytes, markNonReadable: false))
            {
                Destroy(candidate);
                return false;
            }
            if (candidate.width >= 240 && candidate.height >= 400)
            {
                var cropHash = ComputeTopLeftCropRgbaSha256Hex(candidate, 240, 400);
                if (string.Equals(cropHash, RetailJapaneseCesaCropRgbaSha256, StringComparison.OrdinalIgnoreCase))
                {
                    Destroy(candidate);
                    return false;
                }
            }
            candidate.name = "CESA_240X400";
            candidate.Apply(false, makeNoLongerReadable: true);
            texture = candidate;
            return true;
        }

        private static bool TryReadRomPatchCesaBytes(string romDir, out byte[] pngBytes)
        {
            if (LovePlus.Content.LovePlusResources.TryReadRomOnlyBytes(CesaResource, out pngBytes) &&
                pngBytes != null && pngBytes.Length > 0)
            {
                return true;
            }
            pngBytes = null;
            if (string.IsNullOrEmpty(romDir)) return false;
            var indexPath = Path.Combine(romDir, "images/all/index.json");
            if (!File.Exists(indexPath)) return false;
            try
            {
                if (!TryFindPackedImageEntry(indexPath, CesaImagePackEntryId, out var entry) || entry == null)
                    return false;
                if (!string.IsNullOrEmpty(entry.sha256) &&
                    string.Equals(entry.sha256, RetailJapaneseCesaPngSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (string.IsNullOrEmpty(entry.pack) || Path.GetFileName(entry.pack) != entry.pack ||
                    entry.offset < 0 || entry.length <= 0 || entry.length > 16 * 1024 * 1024)
                {
                    return false;
                }
                var packPath = Path.Combine(romDir, "images/all", entry.pack);
                if (!File.Exists(packPath)) return false;
                using var stream = File.OpenRead(packPath);
                if (entry.offset + entry.length > stream.Length) return false;
                stream.Position = entry.offset;
                var buffer = new byte[entry.length];
                var totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    var count = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                    if (count <= 0) return false;
                    totalRead += count;
                }
                pngBytes = buffer;
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_STARTUP_CESA_READ_SKIPPED: " + error.Message);
                return false;
            }
        }

        private static bool TryFindPackedImageEntry(string indexPath, string entryId, out PackedImageIndexEntry entry)
        {
            entry = null;
            var needle = Encoding.UTF8.GetBytes("\"" + entryId + "\"");
            const int chunkSize = 65536;
            const int overlap = 512;
            var buffer = new byte[chunkSize + overlap];
            var carry = 0;
            long carryFileOffset = 0;
            using var stream = File.OpenRead(indexPath);
            while (true)
            {
                var read = stream.Read(buffer, carry, chunkSize);
                if (read <= 0) return false;
                var total = carry + read;
                var matchIndex = IndexOfBytes(buffer, total, needle);
                if (matchIndex >= 0)
                {
                    var absoluteMatch = carryFileOffset + matchIndex;
                    var sliceStart = Math.Max(0L, absoluteMatch - 96L);
                    var sliceLen = (int)Math.Min(640L, stream.Length - sliceStart);
                    stream.Position = sliceStart;
                    var sliceBytes = new byte[sliceLen];
                    var got = 0;
                    while (got < sliceLen)
                    {
                        var r = stream.Read(sliceBytes, got, sliceLen - got);
                        if (r <= 0) break;
                        got += r;
                    }
                    var text = Encoding.UTF8.GetString(sliceBytes, 0, got);
                    var idPos = text.IndexOf("\"" + entryId + "\"", StringComparison.Ordinal);
                    if (idPos < 0) return false;
                    var openBrace = text.LastIndexOf('{', idPos);
                    var closeBrace = text.IndexOf('}', idPos);
                    if (openBrace < 0 || closeBrace <= openBrace) return false;
                    var jsonObject = text.Substring(openBrace, closeBrace - openBrace + 1);
                    var parsed = JsonUtility.FromJson<PackedImageIndexEntry>(jsonObject);
                    if (parsed != null && string.Equals(parsed.id, entryId, StringComparison.Ordinal))
                    {
                        entry = parsed;
                        return true;
                    }
                    return false;
                }
                if (read < chunkSize) return false;
                var keep = Math.Min(overlap, total);
                Buffer.BlockCopy(buffer, total - keep, buffer, 0, keep);
                carryFileOffset += total - keep;
                carry = keep;
            }
        }

        private static int IndexOfBytes(byte[] haystack, int haystackLength, byte[] needle)
        {
            var limit = haystackLength - needle.Length;
            var first = needle[0];
            for (var i = 0; i <= limit; i++)
            {
                if (haystack[i] != first) continue;
                var matched = true;
                for (var j = 1; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched) return i;
            }
            return -1;
        }

        private static string ComputeSha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var digest = sha.ComputeHash(bytes);
            var sb = new StringBuilder(digest.Length * 2);
            for (var i = 0; i < digest.Length; i++)
                sb.Append(digest[i].ToString("x2"));
            return sb.ToString();
        }

        private static string ComputeTopLeftCropRgbaSha256Hex(Texture2D texture, int cropWidth, int cropHeight)
        {
            var pixels = texture.GetPixels32();
            var texW = texture.width;
            var texH = texture.height;
            var startY = texH - cropHeight;
            var buffer = new byte[cropWidth * cropHeight * 4];
            var dst = 0;
            for (var y = startY; y < texH; y++)
            {
                var rowOffset = y * texW;
                for (var x = 0; x < cropWidth; x++)
                {
                    var c = pixels[rowOffset + x];
                    buffer[dst++] = c.r;
                    buffer[dst++] = c.g;
                    buffer[dst++] = c.b;
                    buffer[dst++] = c.a;
                }
            }
            return ComputeSha256Hex(buffer);
        }

        internal static void ComputePatchNoticeFraming(
            int texWidth,
            int texHeight,
            out Vector2 sizeDelta,
            out Rect uvRect)
        {
            const float logicalWidth = 240f;
            const float logicalHeight = 400f;
            // 3DS power-of-two padded layout (256x512, 512x1024, 1024x2048) stores
            // the authored 240x400 frame in the top-left (240/256) x (400/512) region.
            if (texWidth > 0 && texHeight > 0 &&
                Mathf.Abs((float)texWidth / texHeight - 0.5f) <= 0.02f)
            {
                var authoredW = texWidth * (240f / 256f);
                var authoredH = texHeight * (400f / 512f);
                sizeDelta = new Vector2(logicalWidth, logicalHeight);
                uvRect = new Rect(
                    0.5f / texWidth,
                    (texHeight - authoredH + 0.5f) / texHeight,
                    Mathf.Max(1f, authoredW - 1f) / texWidth,
                    Mathf.Max(1f, authoredH - 1f) / texHeight);
                return;
            }
            // Direct unpadded HD redraw (e.g. 240x400, 480x800, 960x1600): sample full texture
            // with half-texel inset and preserve aspect inside 240x400.
            var safeW = Mathf.Max(2, texWidth);
            var safeH = Mathf.Max(2, texHeight);
            var aspect = (float)safeW / safeH;
            var targetAspect = logicalWidth / logicalHeight;
            if (Mathf.Abs(aspect - targetAspect) <= 0.02f)
            {
                sizeDelta = new Vector2(logicalWidth, logicalHeight);
            }
            else if (aspect > targetAspect)
            {
                sizeDelta = new Vector2(logicalWidth, logicalWidth / aspect);
            }
            else
            {
                sizeDelta = new Vector2(logicalHeight * aspect, logicalHeight);
            }
            uvRect = new Rect(
                0.5f / safeW,
                0.5f / safeH,
                (safeW - 1f) / safeW,
                (safeH - 1f) / safeH);
        }

        private void SetPatchNoticeLogo(Texture2D romPatchTexture)
        {
            var catalogEntry = LovePlusHighDefinitionUi.ResolveEmbedded(CesaResource);
            if (catalogEntry?.Texture != null)
            {
                SetLogo(romPatchTexture, CesaResource, 240f, 400f);
                return;
            }
            var extraHdTexture = LovePlusHighDefinitionUi.Enabled ? LoadTexture(CesaHighDefinitionResource) : null;
            var displayTexture = extraHdTexture != null ? extraHdTexture : romPatchTexture;
            var rect = (RectTransform)logo.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            ComputePatchNoticeFraming(displayTexture.width, displayTexture.height, out var sizeDelta, out var uvRect);
            rect.sizeDelta = sizeDelta;
            logo.texture = displayTexture;
            logo.uvRect = uvRect;
            SetLogoAlpha(0f);
            logo.gameObject.SetActive(true);
        }

        private void SetLoadingFrame(int index)
        {
            if (loadingTexture == null)
            {
                EnsureStartupTextures();
                if (loadingTexture == null) return;
                if (loadingHeart != null && Phase == LovePlusStartupPhase.Loading)
                    loadingHeart.gameObject.SetActive(true);
            }
            index %= LoadingFrameCount;
            if (loadingFrameIndex == index)
            {
                return;
            }
            loadingFrameIndex = index;
            var framePixelWidth = loadingTexture.width / (float)LoadingFrameCount;
            // Sample texel centres inside each recovered 32x32 frame. This
            // avoids borrowing pixels from the neighbouring colour state when
            // Android scales the original low-resolution sprite strip.
            loadingHeart.uvRect = new Rect(
                (index * framePixelWidth + 0.5f) / loadingTexture.width,
                0.5f / loadingTexture.height,
                (framePixelWidth - 1f) / loadingTexture.width,
                (loadingTexture.height - 1f) / loadingTexture.height);
        }

        private static Texture2D LoadTexture(string resourcePath)
        {
            var texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(resourcePath);
            if (texture != null) return texture;
            var sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(resourcePath);
            return sprite != null ? sprite.texture : null;
        }

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return result;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
