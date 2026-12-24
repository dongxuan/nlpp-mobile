using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Schema;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using Animation = UnityEngine.Animation;
using Camera = UnityEngine.Camera;
using Image = UnityEngine.UI.Image;
using Material = UnityEngine.Material;

namespace LovePlus.Demo
{
    /// <summary>
    /// Recreates the staged CmdJudge/Estimate presentation used after an
    /// ordinary Friend Mode action. Resource/UI readiness commits phase 8;
    /// SD and ability playback start afterwards, as in native 4e35bc.
    /// </summary>
    public sealed class LovePlusNormalActionResultPresenter : MonoBehaviour
    {
        private const string ExternalRelativeRoot = "ui/story-result";
        private const int SdRenderLayer = 30;
        private const float SdReferenceViewportSize = 156f;
        private const float SdViewportInset = 8f;
        private const float SdVerticalMotionRoom = 1.44f;
        // These thresholds are extracted from Estimate's clock literals.
        private float EvaluationRevealTime => nativeSelection.evaluationSoundFrame / NativeDocument.framesPerSecond;
        private float MeterRevealTime => NativeDocument.meterStartMilliseconds / 1000f;
        private const int HeartsPerChangedAbility = 4;
        private const uint MeterAudioSelector = 0x01000332;
        private static readonly Dictionary<int, Sprite> EvaluationSprites =
            new Dictionary<int, Sprite>();
        private static readonly Dictionary<string, Sprite> EffectSprites =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private GameObject screenRoot;
        private CanvasGroup screenCanvas;
        private Image evaluationImage;
        private RectTransform evaluationRect;
        private Text evaluationFallbackText;
        private readonly Image[] abilityFills =
            new Image[LovePlusPlayerAbilityState.AbilityCount];
        private readonly Text[] abilityValues =
            new Text[LovePlusPlayerAbilityState.AbilityCount];
        private Text pointText;
        private bool continueConsumed;
        // Explicit mobile-flow override requested by the user, not a code.bin literal.
        private const float AutoContinueDelay = 1f;
        // User-requested mobile feedback, not recovered native animation timing.
        private const float BadgePulseSeconds = .6f;
        private const float MeterFlashHertz = 3f;
        private float completionHoldSeconds;
        private RawImage sdImage;
        private RectTransform sdImageRect;
        private Image stageBackground;
        private readonly RectTransform[] abilityRows =
            new RectTransform[LovePlusPlayerAbilityState.AbilityCount];
        private readonly Image[] abilityIcons =
            new Image[LovePlusPlayerAbilityState.AbilityCount];
        private readonly Text[] abilityChanges =
            new Text[LovePlusPlayerAbilityState.AbilityCount];
        private const int MeterHeartCount = 6;
        private readonly Image[,] meterHearts = new Image[4, MeterHeartCount];
        private readonly Graphic[] abilityBadges = new Graphic[4];
        private readonly RectTransform[] badgeRoots = new RectTransform[4];
        private readonly Image[] abilityDeltaFills = new Image[4];
        private readonly Image[] directionLabels = new Image[4];
        private Sprite upLabelSprite;
        private Sprite downLabelSprite;
        private readonly Image[,] directionArrows = new Image[4, 3];
        private readonly LovePlusBclanPanePlayer[] directionPlayers = new LovePlusBclanPanePlayer[4];
        private readonly List<Sprite> ownedUiSprites = new List<Sprite>();
        private Material heartTintMaterial;
        private Material inactiveIconMaterial;
        private bool debugValuesVisible;
        private Vector2 SdPosition => sdImageRect.anchoredPosition;
        // Reference-derived presentation palette, NOT decoded code.bin constants.
        // Azahar 2026-09-07 14.41.16, horizontal interior scans at y=86/158/230/302.
        private static readonly Color[] MeterColors =
        {
            new Color32(88, 203, 196, 255), new Color32(118, 191, 111, 255),
            new Color32(242, 178, 67, 255), new Color32(159, 123, 179, 255)
        };
        private static readonly Color[] MeterUpColors =
        {
            new Color32(176, 244, 234, 255), new Color32(174, 217, 151, 255),
            new Color32(248, 220, 136, 255), new Color32(187, 164, 201, 255)
        };
        private static readonly Color[] MeterDownColors =
        {
            new Color32(53, 146, 139, 255), new Color32(90, 147, 85, 255),
            // No sensitivity-DOWN reference was supplied: provisional dark tone.
            new Color32(174, 136, 61, 255), new Color32(117, 89, 132, 255)
        };
        private static readonly string[] AbilityIconMaskNames =
        {
            "stat_icon_undo_1",
            "stat_icon_chishiki_1",
            "stat_icon_kansei_1",
            "stat_icon_miryoku_1",
        };
        private static readonly Color32[] AbilityBadgeActiveColors =
        {
            new Color32(50, 183, 183, 255),
            new Color32(97, 166, 3, 255),
            new Color32(195, 152, 0, 255),
            new Color32(178, 73, 178, 255),
        };
        private static readonly Color32 AbilityBadgeInactiveColor = new Color32(128, 128, 128, 255);

        private static Sprite LoadAbilityMaskSprite(int index)
        {
            var maskName = AbilityIconMaskNames[index];
            return LovePlus.Content.LovePlusResources.Load<Sprite>(
                       "LovePlusDemo/HighDefinition/UI/Schedule/AbilityIcons/" + maskName) ??
                   LovePlus.Content.LovePlusResources.Load<Sprite>(
                       "LovePlusDemo/UI/Schedule/" + maskName);
        }
        private readonly List<Image> heartParticles = new List<Image>();
        private readonly List<Image> reactionParticles = new List<Image>();
        private Action continueAction;
        private Func<LovePlusNormalActionResult> settleAction;
        private Func<bool> canAnimateSummary;
        private bool presentationStarted;
        private bool resourcesPrepared;
        private string sdLoadError;
        private IDisposable loadingHold;
        public LovePlusStartupSequenceController LoadingScreen { private get; set; }
        public event Action<string> PreparationFailed;
        private UnityScenarioAudioSink audio;
        private Coroutine presentationCoroutine;
        private LovePlusNormalActionResult currentResult;
        private int currentHeroine = -1;
        private bool presentationComplete;
        private bool evaluationSoundPlayed;
        private bool estimateSoundPlayed;
        private bool meterSoundPlayed;

        private GameObject sdWorldRoot;
        private GameObject sdModelRoot;
        private Camera sdCamera;
        private RenderTexture sdRenderTexture;
        private float sdReferenceOrthographicSize;
        private Vector3 sdReferenceCenter;
        private GltfImport sdImporter;
        private Animation sdAnimation;
        private string sdActionClip;
        private CancellationTokenSource sdLoadCancellation;
        private string pendingSdModel;
        private int loadedHeroine = -1;
        private static LovePlusSdResultDocument nativeDocument;
        private LovePlusSdResultSelection nativeSelection;
        private string selectedSdModel;
        private string loadedSdModel;
        private float nativeElapsedSeconds;
        private int nextSdSound;
        private int nextSdFace;
        private LovePlusSdFaceKey activeSdFace;
        private readonly List<Material> sdFaceMaterials = new List<Material>();
        private static readonly Dictionary<string, Texture2D> NativeTextures = new Dictionary<string, Texture2D>();
        private float nextBlinkTime;
        private float blinkEndTime;

        private static LovePlusSdResultDocument NativeDocument => nativeDocument ??
            (nativeDocument = LovePlusSdResultDocument.FromJson(LoadNativeContractJson()));

        private static string LoadNativeContractJson()
        {
            var builtIn = LovePlus.Content.LovePlusResources.Load<TextAsset>(
                "LovePlusDemo/UI/StoryResult/sd_result_contract");
            if (builtIn != null && !string.IsNullOrEmpty(builtIn.text))
            {
                return builtIn.text;
            }
            return File.ReadAllText(ResolveNativePath("sd_result_contract.json"));
        }

        public bool PresentationComplete => presentationComplete;
        public bool IsReadyToReveal => presentationStarted;
        public float CurrentNativeFrame => nativeElapsedSeconds * NativeDocument.framesPerSecond;
        public float NativeDurationFrames => nativeSelection?.durationFrames ?? 0f;
        public float NativeFinishSeconds => NativeDocument.finishMilliseconds / 1000f;

        // The caller may hide diagnostics in a development build, but cannot
        // enable numerical diagnostics in a non-development player.
        public void SetDebugValuesVisible(bool visible)
        {
            debugValuesVisible = Debug.isDebugBuild && visible;
            for (var index = 0; index < abilityValues.Length; index++)
            {
                abilityValues[index].gameObject.SetActive(debugValuesVisible);
                abilityChanges[index].gameObject.SetActive(debugValuesVisible);
                if (!debugValuesVisible)
                {
                    abilityValues[index].text = string.Empty;
                    abilityChanges[index].text = string.Empty;
                }
            }
            pointText.gameObject.SetActive(debugValuesVisible);
            if (!debugValuesVisible) pointText.text = string.Empty;
        }

        public void Initialize(
            GameObject resultScreenRoot,
            Image gradeImage,
            Text gradeFallback,
            IReadOnlyList<Image> meterFills,
            IReadOnlyList<Text> meterValues,
            Text points,
            RawImage sdCharacterImage,
            Action onContinue)
        {
            screenRoot = resultScreenRoot ??
                throw new ArgumentNullException(nameof(resultScreenRoot));
            evaluationImage = gradeImage ?? throw new ArgumentNullException(nameof(gradeImage));
            evaluationRect = (RectTransform)gradeImage.transform;
            evaluationFallbackText = gradeFallback ??
                throw new ArgumentNullException(nameof(gradeFallback));
            pointText = points ?? throw new ArgumentNullException(nameof(points));
            sdImage = sdCharacterImage ??
                throw new ArgumentNullException(nameof(sdCharacterImage));
            sdImageRect = (RectTransform)sdCharacterImage.transform;
            continueAction = onContinue ?? throw new ArgumentNullException(nameof(onContinue));
            if (meterFills == null || meterValues == null ||
                meterFills.Count != abilityFills.Length ||
                meterValues.Count != abilityValues.Length)
            {
                throw new ArgumentException("Four ability-meter bindings are required.");
            }
            for (var index = 0; index < abilityFills.Length; index++)
            {
                abilityFills[index] = meterFills[index] ??
                    throw new ArgumentException("Ability fill cannot be null.");
                abilityValues[index] = meterValues[index] ??
                    throw new ArgumentException("Ability value cannot be null.");
            }

            // '??' would keep the editor's missing-component stub, so use the
            // Unity-aware null check before adding the CanvasGroup.
            screenCanvas = screenRoot.GetComponent<CanvasGroup>();
            if (screenCanvas == null)
            {
                screenCanvas = screenRoot.AddComponent<CanvasGroup>();
            }
            ConfigureOriginalDualScreenLayout();
            // Keep one full-screen raycast surface; visual children never intercept a tap.
            foreach (var graphic in screenRoot.GetComponentsInChildren<Graphic>(true))
                graphic.raycastTarget = graphic.gameObject == screenRoot;
            CreateSdStage();
        }

        public void ShowActionPreview()
        {
            presentationComplete = false;
            screenCanvas.alpha = 1f;
            foreach (var row in abilityRows) row.gameObject.SetActive(false);
            sdImage.gameObject.SetActive(false);
            stageBackground.gameObject.SetActive(false);
            pointText.gameObject.SetActive(false);
            evaluationImage.gameObject.SetActive(false);
            evaluationFallbackText.gameObject.SetActive(false);
        }

        public void Present(
            LovePlusNormalActionResult result,
            UnityScenarioAudioSink audioSink,
            int heroineIndex,
            int originalMonth,
            Func<LovePlusNormalActionResult> onReadyToSettle = null,
            Func<bool> summaryRevealStarted = null)
        {
            currentResult = result ?? throw new ArgumentNullException(nameof(result));
            if (result.NeedsSettlement && onReadyToSettle == null)
                throw new ArgumentNullException(nameof(onReadyToSettle));
            settleAction = onReadyToSettle;
            canAnimateSummary = summaryRevealStarted;
            if (heroineIndex < 0 || heroineIndex >= LovePlusProgressionState.GirlCount)
            {
                throw new ArgumentOutOfRangeException(nameof(heroineIndex));
            }
            audio = audioSink;
            currentHeroine = heroineIndex;
            nativeSelection = NativeDocument.Select(heroineIndex, result.Grade);
            selectedSdModel = NativeDocument.SelectModel(heroineIndex, originalMonth).model;
            if (presentationCoroutine != null)
            {
                StopCoroutine(presentationCoroutine);
            }
            loadingHold?.Dispose();
            loadingHold = LoadingScreen?.HoldLoading();
            presentationStarted = false;
            resourcesPrepared = false;
            sdLoadError = null;
            presentationCoroutine = StartCoroutine(PlayPresentation());
        }

        public void StopPresentation()
        {
            loadingHold?.Dispose();
            loadingHold = null;
            StopMeterAudio();
            if (presentationCoroutine != null)
            {
                StopCoroutine(presentationCoroutine);
                presentationCoroutine = null;
                // A hidden prewarm can span the schedule and the action scene.
                CancelSdLoad();
            }
            presentationStarted = false;
            if (sdWorldRoot != null)
            {
                sdWorldRoot.SetActive(false);
            }
            ResetEffectParticles();
        }

        internal void PrepareSdModel(int heroine, int originalMonth)
        {
            if (presentationCoroutine != null || presentationStarted) return;
            try
            {
                EnsureSdModel(heroine, NativeDocument.SelectModel(heroine, originalMonth).model);
            }
            catch (Exception exception)
            {
                // Speculation is optional. Present retries with the actual result.
                Debug.LogWarning($"LOVEPLUS_STORY_RESULT_PREWARM_FAILED: {exception.Message}");
            }
        }

        internal void ReleasePreparedSdModel()
        {
            if (presentationCoroutine != null || presentationStarted) return;
            CancelSdLoad();
            DestroyLoadedSdModel();
        }

        public static int HeroineIndexForAction(
            string actionId,
            LovePlusProgressionState progression,
            ScenarioGameState scenarioState) => SelectFriendHeroine(progression, scenarioState);

        internal static int SelectFriendHeroine(
            LovePlusProgressionState progression, ScenarioGameState scenarioState)
        {
            if (progression == null)
            {
                throw new ArgumentNullException(nameof(progression));
            }
            // 0x0040ef18 compares the signed fields at heroine record +0x5c
            // and then +0x48. The latter is the bounded Feeling field proven
            // by FUN_00726a30, not a second host-only candidate score.
            if (scenarioState == null)
            {
                throw new ArgumentNullException(nameof(scenarioState));
            }
            var selected = -1;
            var selectedScore = 0;
            var selectedFeeling = 0;
            for (var heroine = 0; heroine < LovePlusProgressionState.GirlCount; heroine++)
            {
                if (!LovePlusFriendModeNativeRules.IsEncounterHeroineAvailable(
                        checked((uint)heroine), scenarioState))
                {
                    continue;
                }
                var relationship = progression.Relationship(checked((uint)heroine));
                if (relationship.NativeCandidateScore > selectedScore ||
                    relationship.NativeCandidateScore == selectedScore &&
                    relationship.Feeling > selectedFeeling)
                {
                    selected = heroine;
                    selectedScore = relationship.NativeCandidateScore;
                    selectedFeeling = relationship.Feeling;
                }
            }
            if (selected >= 0)
            {
                return selected;
            }
            var opening = progression.OpeningProfile.Character;
            return opening >= 0 && opening < LovePlusProgressionState.GirlCount
                ? opening
                : 0;
        }

        // Exact FUN_00200e78 Category 0x02 tables from code.bin @ 0x00790c76 and 0x00890e68.
        private static readonly short[] Category02DirectBackgrounds =
        {
            489, -1, -1, -1, -1, -1, -1, 2, 25, 23, 489, 19, 225, 228, 229, 15, 17, 8, 238, 54,
            61, 56, 70, 63, 258, 259, 264, 271, 75, 85, 91, 94, 87, 287, 288, 289, 290, 285, 98, 100,
            101, 105, 108, 116, 110, 326, 330, 324, 121, 123, 125, 127, 132, 348, 358, 371, 409, 412, 425, 427,
            439, 435, 437, 139, 157, 155, 154, 145, 159, 393
        };

        private static readonly short[][] Category02ExtraBackgrounds =
        {
            new short[] { -1, -1, 5, 243, 245, 248, 244, 246, 247, 249 },     // variant 1 @ 0x790d12
            new short[] { -1, -1, 447, 446, 449, 451, 448, 431, 450, 452 },   // variant 2 @ 0x790d26
            new short[] { -1, -1, 268, 48, 50, 275, 260, 273, 274, 276 },     // variant 3 @ 0x790d3a
            new short[] { -1, -1, 294, 293, 296, 73, 295, 297, 298, 299 },    // variant 4 @ 0x790d4e
            new short[] { -1, -1, 334, 333, 337, 339, 336, 338, 328, 340 },   // variant 5 @ 0x790d62
            new short[] { -1, -1, 373, 372, 375, 378, 374, 376, 377, 369 }    // variant 6 @ 0x790d76
        };

        public static int BackgroundSelectorForAction(string actionId)
        {
            switch (CategoryForActionId(actionId))
            {
                case 0x00:
                case 0x01:
                case 0x03:
                case 0x04:
                case 0x05:
                case 0x06:
                case 0x14:
                case 0x16:
                case 0x17:
                case 0x23:
                case 0x24:
                case 0x25:
                case 0x26:
                case 0x27:
                case 0x28:
                    return 489;
                case 0x02:
                    return ResolveCategory02Background(actionId);
                case 0x07:
                case 0x08:
                case 0x09:
                case 0x0a:
                case 0x13:
                case 0x21:
                    return 142;
                case 0x0b:
                    return 158;
                case 0x0c:
                case 0x0f:
                    return 151;
                case 0x0d:
                case 0x10:
                case 0x15:
                    return 145;
                case 0x0e:
                case 0x11:
                    return 9;
                case 0x12:
                    return 175;
                case 0x18:
                case 0x19:
                case 0x1a:
                case 0x1b:
                case 0x1c:
                case 0x1d:
                case 0x1e:
                case 0x1f:
                case 0x22:
                    return 668;
                case 0x20:
                    return 174;
                default:
                    return -1;
            }
        }

        private static int ResolveCategory02Background(string actionId)
        {
            const string prefix = "original-02-";
            if (string.IsNullOrEmpty(actionId) || !actionId.StartsWith(prefix, StringComparison.Ordinal))
                return -1;
            var parts = actionId.Substring(prefix.Length).Split('-');
            if (parts.Length != 2 ||
                !int.TryParse(parts[0], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var variant) ||
                !int.TryParse(parts[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var extra))
            {
                return -1;
            }
            if (variant >= 1 && variant <= 6)
            {
                var sub = Category02ExtraBackgrounds[variant - 1];
                return extra >= 0 && extra < sub.Length ? sub[extra] : -1;
            }
            return variant >= 0 && variant < Category02DirectBackgrounds.Length
                ? Category02DirectBackgrounds[variant]
                : -1;
        }

        public static string EvaluationTextureForGrade(int grade)
        {
            RequireGrade(grade);
            return Path.GetFileName(NativeDocument.Select(0, grade).evaluationSource)
                .Replace("Textures__AcInfo_03_", string.Empty);
        }

        public static uint EvaluationAudioForGrade(int grade)
        {
            RequireGrade(grade);
            return NativeDocument.Select(0, grade).evaluationSound;
        }

        private void ResetPresentation()
        {
            StopMeterAudio();
            presentationComplete = false;
            evaluationSoundPlayed = false;
            meterSoundPlayed = false;
            estimateSoundPlayed = false;
            nativeElapsedSeconds = 0f;
            presentationStarted = false;
            screenCanvas.alpha = 0f;
            foreach (var row in abilityRows) row.gameObject.SetActive(true);
            sdImage.gameObject.SetActive(true);
            stageBackground.gameObject.SetActive(true);
            evaluationImage.gameObject.SetActive(false);
            evaluationFallbackText.gameObject.SetActive(false);
            evaluationRect.localScale = Vector3.zero;
            continueConsumed = false;
            completionHoldSeconds = 0f;
            pointText.text = string.Empty;
            sdImage.color = new Color(1f, 1f, 1f, 0f);
            sdImageRect.anchoredPosition = SdPosition;
            SetDebugValuesVisible(debugValuesVisible);

            ConfigureStageBackground();

            ResetAbilityFeedback();
            ResetEffectParticles();
            EnsureSdModel(currentHeroine, selectedSdModel);
            // Native frame cues start only after resource readiness/settlement.
        }

        private void ResetAbilityFeedback()
        {
            for (var index = 0; index < abilityFills.Length; index++)
            {
                var before = Math.Max(
                    0,
                    currentResult.ResultingAbilities[index] -
                    currentResult.AbilityDeltas[index]);
                SetFill(abilityFills[index], LovePlusAbilityDisplay.GetBarFill(before));
                abilityValues[index].text = debugValuesVisible ? FormatAbilityValue(before) : string.Empty;
                SetMeterHearts(index, before);
                var delta = currentResult.AbilityDeltas[index];
                abilityIcons[index].sprite = LoadAbilityMaskSprite(index);
                abilityIcons[index].color = delta == 0 ? AbilityBadgeInactiveColor : AbilityBadgeActiveColors[index];
                abilityIcons[index].material = null;
                abilityBadges[index].color = Color.white;
                abilityIcons[index].rectTransform.localScale = Vector3.one;
                badgeRoots[index].localScale = Vector3.one;
                badgeRoots[index].localRotation = Quaternion.identity;
                SetDeltaInterval(index, LovePlusAbilityDisplay.GetBarFill(before), LovePlusAbilityDisplay.GetBarFill(before));
                abilityChanges[index].text = debugValuesVisible && delta != 0 ? Signed(delta) : string.Empty;
                directionLabels[index].gameObject.SetActive(delta != 0);
                directionLabels[index].sprite = delta > 0 ? upLabelSprite : downLabelSprite;
                var labelWidth = delta > 0 ? 16f : 31f;
                directionLabels[index].rectTransform.sizeDelta = new Vector2(labelWidth, 6f);
                directionLabels[index].rectTransform.anchoredPosition = new Vector2(70f - labelWidth * .5f, 23f);
                directionPlayers[index] = new LovePlusBclanPanePlayer();
                for (var arrow = 0; arrow < 3; arrow++)
                {
                    directionArrows[index, arrow].gameObject.SetActive(delta != 0);
                    directionArrows[index, arrow].sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(
                        "LovePlusDemo/UI/Schedule/Scd_Status_Arrow_" + (delta > 0 ? "U" : "D"));
                    directionArrows[index, arrow].rectTransform.anchoredPosition = new Vector2(75f + arrow * 8f, 4f);
                    directionPlayers[index].RegisterPane($"Pic_Arrow{arrow + 1:00}",
                        directionArrows[index, arrow].rectTransform, directionArrows[index, arrow]);
                }
                if (delta != 0 && !directionPlayers[index].Play(LovePlusBclanPanePlayer.LoadAct(
                        "Package_05245/ScdStatus/anim", "ui/schedule/animations",
                        "Pts_Status_" + (delta > 0 ? "Up" : "Down") + "_Tag_Act01.bclan.json"), true))
                    throw new InvalidDataException("Original status arrow animation is missing.");
                abilityChanges[index].color = delta >= 0
                    ? new Color(0.24f, 0.58f, 0.30f)
                    : new Color(0.35f, 0.45f, 0.68f);
            }
        }

        private bool TryBeginPresentation()
        {
            if (presentationStarted) return true;
            if (loadedHeroine != currentHeroine || loadedSdModel != selectedSdModel ||
                sdModelRoot == null || !screenRoot.activeInHierarchy || !resourcesPrepared)
                return false;
            if (sdFaceMaterials.Count == 0) ApplySdMaterials(currentHeroine, sdModelRoot);
            sdWorldRoot.SetActive(true);
            RestartSdAnimation();
            if (currentResult.NeedsSettlement)
            {
                currentResult = settleAction();
                if (currentResult == null || currentResult.NeedsSettlement)
                    throw new InvalidOperationException("Estimate settlement did not commit its result.");
                ResetAbilityFeedback();
            }
            presentationStarted = true;
            return true;
        }

        private IEnumerator PlayPresentation()
        {
            // Reset immediately so a cached result cannot flash the previous result.
            // Slow imports retain the loading hold; cached reuse needs no white page.
            try { ResetPresentation(); }
            catch (Exception exception) { FailPreparation(exception.Message); yield break; }
            var resources = new Queue<Action>();
            resources.Enqueue(() =>
            {
                if (LoadEvaluationSprite(currentResult.Grade) == null)
                    throw new InvalidDataException("Original evaluation image is unavailable.");
            });
            var paths = nativeSelection.faces.SelectMany(face => new[]
                { face.baseTexture, face.openTexture, face.closedTexture }).Distinct();
            foreach (var path in paths) resources.Enqueue(() => LoadNativeTexture(path));
            foreach (var effect in new[] { "sd_heart.png", "sd_kira.png",
                currentResult.Grade == 0 ? "sd_01.png" : "sd_ase.png" })
                resources.Enqueue(() =>
                {
                    if (LoadEffectSprite(effect) == null)
                        throw new InvalidDataException("Result effect is unavailable: " + effect);
                });
            var budget = System.Diagnostics.Stopwatch.StartNew();
            while (resources.Count > 0)
            {
                try { resources.Dequeue()(); }
                catch (Exception exception) { FailPreparation(exception.Message); yield break; }
                if (budget.Elapsed.TotalMilliseconds >= 3)
                {
                    yield return null;
                    budget.Restart();
                }
            }
            resourcesPrepared = true;
            var elapsed = 0f;
            while (!continueConsumed)
            {
                // Original Estimate waits for model/effect readiness before
                // starting. Disk/GLB load time must not consume the action.
                if (sdLoadError != null) { FailPreparation(sdLoadError); yield break; }
                bool ready;
                try { ready = TryBeginPresentation(); }
                catch (Exception exception) { FailPreparation(exception.Message); yield break; }
                if (!ready)
                {
                    yield return null;
                    continue;
                }
                loadingHold?.Dispose();
                loadingHold = null;
                if (canAnimateSummary?.Invoke() == false)
                {
                    LayoutSdStage();
                    UpdateSdAnimation();
                    AnimateSdReaction(0f);
                    screenCanvas.alpha = 1f;
                    yield return null;
                    continue;
                }
                LayoutSdStage();
                var deltaSeconds = Mathf.Min(Time.unscaledDeltaTime,
                    NativeDocument.maxDeltaMilliseconds / 1000f);
                AdvanceDirectionIndicators(deltaSeconds);
                if (presentationComplete)
                {
                    AnimateAbilityFeedback(Mathf.Max(0f, nativeElapsedSeconds - MeterRevealTime) + completionHoldSeconds);
                    if (AdvanceCompletionHold(Time.unscaledDeltaTime)) yield break;
                    yield return null;
                    continue;
                }
                elapsed += deltaSeconds;
                nativeElapsedSeconds = elapsed;
                // EstimateScheduleEffect 4e3a54 -> 234938 runs once after 500 ms.
                if (!estimateSoundPlayed && elapsed > 0.5f)
                {
                    estimateSoundPlayed = true;
                    var grade = currentResult.Grade;
                    PlayAudio(grade >= 0 && grade < 4 ? 0x01000366u - (uint)grade : 0x01000362u);
                }
                UpdateSdAnimation();
                screenCanvas.alpha = canAnimateSummary == null ? Mathf.Clamp01(elapsed / 0.18f) : 1f;

                if (elapsed >= EvaluationRevealTime)
                {
                    RevealEvaluation(elapsed - EvaluationRevealTime);
                }
                if (elapsed > MeterRevealTime)
                {
                    RevealMeters(elapsed - MeterRevealTime);
                }
                AnimateSdReaction(elapsed);
                AnimateResultEffects(elapsed);

                // 4e3a54 exits after its own timer, not the character MOT length.
                if (elapsed > NativeFinishSeconds)
                {
                    CompletePresentation();
                }
                yield return null;
            }
            presentationCoroutine = null;
        }

        private void FailPreparation(string message)
        {
            loadingHold?.Dispose();
            loadingHold = null;
            CancelSdLoad();
            presentationCoroutine = null;
            Debug.LogError("LOVEPLUS_STORY_RESULT_PREPARATION_FAILED: " + message);
            PreparationFailed?.Invoke("日程结果资源读取失败，请检查资源包后重试。");
        }

        private void AdvanceDirectionIndicators(float deltaSeconds)
        {
            foreach (var player in directionPlayers) player?.Advance(deltaSeconds);
        }

        private bool AdvanceCompletionHold(float deltaSeconds)
        {
            if (!presentationComplete || continueConsumed) return false;
            completionHoldSeconds += Mathf.Max(0f, deltaSeconds);
            if (completionHoldSeconds + .000001f < AutoContinueDelay) return false;
            continueConsumed = true;
            presentationCoroutine = null;
            // Last operation: the callback may synchronously present the next result.
            continueAction();
            return true;
        }

        private void RevealEvaluation(float elapsed)
        {
            if (!evaluationImage.gameObject.activeSelf &&
                !evaluationFallbackText.gameObject.activeSelf)
            {
                var sprite = LoadEvaluationSprite(currentResult.Grade);
                evaluationImage.sprite = sprite;
                evaluationImage.gameObject.SetActive(sprite != null);
                evaluationFallbackText.text = "原版评价资源缺失";
                evaluationFallbackText.gameObject.SetActive(sprite == null);
            }
            var frames = nativeSelection.evaluationFrames;
            if (frames == null || frames.Length == 0)
                throw new InvalidDataException("Original evaluation bone frames are missing; rebuild native content.");
            var frame = frames[Mathf.Clamp(Mathf.FloorToInt(CurrentNativeFrame), 0, frames.Length - 1)];
            // glTFast reflects X and the SD camera looks from +Z. Project with
            // that same camera instead of guessing a screen side from the grade.
            var point = sdModelRoot.transform.TransformPoint(new Vector3(
                -frame.position[0], frame.position[1], frame.position[2]));
            var viewport = sdCamera.WorldToViewportPoint(point);
            evaluationRect.anchoredPosition = sdImageRect.anchoredPosition +
                new Vector2((viewport.x - .5f) * sdImageRect.rect.width,
                    (viewport.y - .5f) * sdImageRect.rect.height);
            evaluationRect.localScale = Vector3.one * frame.scale;
            evaluationFallbackText.rectTransform.anchoredPosition = evaluationRect.anchoredPosition;
            evaluationFallbackText.rectTransform.localScale = evaluationRect.localScale;
        }

        private void RevealMeters(float elapsed, bool emitAudio = true)
        {
            if (emitAudio && !meterSoundPlayed && currentResult.AbilityDeltas.Any(delta => delta != 0))
            {
                meterSoundPlayed = true;
                PlayAudio(MeterAudioSelector);
            }
            for (var index = 0; index < abilityFills.Length; index++)
            {
                var before = Math.Max(
                    0,
                    currentResult.ResultingAbilities[index] -
                    currentResult.AbilityDeltas[index]);
                var local = Mathf.Clamp01((elapsed - index * 0.12f) / 0.52f);
                local = local * local * (3f - 2f * local);
                var displayed = Mathf.RoundToInt(Mathf.Lerp(
                    before,
                    currentResult.ResultingAbilities[index],
                    local));
                var displayedFill = LovePlusAbilityDisplay.GetBarFill(displayed);
                var beforeFill = LovePlusAbilityDisplay.GetBarFill(before);
                // After crossing a heart boundary, draw only the interval in
                // the currently displayed segment, never a reversed gain.
                if (LovePlusAbilityDisplay.GetHeartCount(displayed) != LovePlusAbilityDisplay.GetHeartCount(before))
                {
                    beforeFill = displayed > before ? 0f : 1f;
                }
                SetFill(abilityFills[index], Mathf.Min(beforeFill, displayedFill));
                SetDeltaInterval(index, beforeFill, displayedFill);
                abilityValues[index].text = debugValuesVisible ? FormatAbilityValue(displayed) : string.Empty;
                SetMeterHearts(index, displayed);
            }
            AnimateAbilityFeedback(elapsed);
        }

        private void AnimateAbilityFeedback(float elapsed)
        {
            elapsed = Mathf.Max(0f, elapsed);
            var pulse = (1f - Mathf.Cos(elapsed * Mathf.PI * 2f / BadgePulseSeconds)) * .5f;
            var flash = (1f - Mathf.Cos(elapsed * Mathf.PI * 2f * MeterFlashHertz)) * .5f;
            for (var index = 0; index < abilityFills.Length; index++)
            {
                var delta = currentResult.AbilityDeltas[index];
                if (delta > 0)
                {
                    badgeRoots[index].localScale = Vector3.one * (1f + pulse * .3f);
                    badgeRoots[index].localRotation = Quaternion.identity;
                    abilityFills[index].color = Color.Lerp(MeterColors[index], Color.white, flash * .65f);
                    abilityDeltaFills[index].color = Color.Lerp(MeterUpColors[index], Color.white, flash * .8f);
                }
                else if (delta < 0)
                {
                    var pop = Mathf.Clamp01((elapsed - index * 0.12f) / 0.22f);
                    var overshoot = Mathf.Sin(pop * Mathf.PI) * 0.28f;
                    badgeRoots[index].localScale =
                        Vector3.one * (1f + overshoot);
                    badgeRoots[index].localRotation = Quaternion.Euler(0f, 0f,
                        Mathf.Sin(pop * Mathf.PI * 4f) * (1f - pop) * 9f);
                    var brightness = -flash * (40f / 255f);
                    abilityFills[index].color = OffsetBrightness(MeterColors[index], brightness);
                    abilityDeltaFills[index].color = OffsetBrightness(MeterDownColors[index], brightness);
                }
                else
                {
                    badgeRoots[index].localScale = Vector3.one;
                    badgeRoots[index].localRotation = Quaternion.identity;
                    abilityFills[index].color = MeterColors[index];
                }
            }
        }

        private void AnimateResultEffects(float elapsed)
        {
            var heartSprite = LoadEffectSprite("sd_heart.png");
            var sparkleSprite = LoadEffectSprite("sd_kira.png");
            var badSprite = LoadEffectSprite(
                currentResult.Grade == 0 ? "sd_01.png" : "sd_ase.png");
            var particleIndex = 0;
            for (var ability = 0; ability < abilityRows.Length; ability++)
            {
                if (currentResult.AbilityDeltas[ability] <= 0)
                {
                    continue;
                }
                for (var item = 0; item < HeartsPerChangedAbility; item++)
                {
                    if (particleIndex >= heartParticles.Count)
                    {
                        break;
                    }
                    var image = heartParticles[particleIndex++];
                    image.sprite = heartSprite;
                    var local = Mathf.Clamp01(
                        (elapsed - NativeDocument.heartStartMilliseconds / 1000f -
                            ability * 0.12f - item * 0.08f) / 0.72f);
                    var active = heartSprite != null && local > 0f && local < 1f;
                    image.gameObject.SetActive(active);
                    if (!active)
                    {
                        continue;
                    }
                    var start = SdPosition + new Vector2(item * 5f, item * 3f);
                    var target = (Vector2)screenRoot.transform.InverseTransformPoint(
                        abilityRows[ability].TransformPoint(new Vector3(12f, -8f, 0f)));
                    var control = new Vector2(
                        Mathf.Lerp(start.x, target.x, 0.45f) + (item - 1.5f) * 9f,
                        Mathf.Max(start.y, target.y) + 42f + item * 4f);
                    var inverse = 1f - local;
                    image.rectTransform.anchoredPosition =
                        inverse * inverse * start +
                        2f * inverse * local * control +
                        local * local * target;
                    image.rectTransform.localScale = Vector3.one *
                        (0.72f + Mathf.Sin(local * Mathf.PI) * 0.58f);
                    image.color = new Color(1f, 1f, 1f, Mathf.Sin(local * Mathf.PI));
                }
            }
            while (particleIndex < heartParticles.Count)
            {
                heartParticles[particleIndex++].gameObject.SetActive(false);
            }

            for (var index = 0; index < reactionParticles.Count; index++)
            {
                var image = reactionParticles[index];
                var positive = currentResult.Grade >= 2;
                image.sprite = positive ? sparkleSprite : badSprite;
                var start = EvaluationRevealTime + 0.12f + index * 0.16f;
                var local = Mathf.Clamp01((elapsed - start) / 0.86f);
                var active = image.sprite != null && local > 0f && local < 1f;
                image.gameObject.SetActive(active);
                if (!active)
                {
                    continue;
                }
                var angle = (index * 137.5f + local * 34f) * Mathf.Deg2Rad;
                var radius = positive ? 34f + index * 5f : 24f + index * 4f;
                image.rectTransform.anchoredPosition = new Vector2(
                    SdPosition.x + Mathf.Cos(angle) * radius,
                    SdPosition.y + Mathf.Sin(angle) * radius + local * 18f);
                image.rectTransform.localScale = Vector3.one *
                    (0.55f + Mathf.Sin(local * Mathf.PI) * 0.65f);
                image.color = new Color(1f, 1f, 1f, Mathf.Sin(local * Mathf.PI));
            }
        }

        private void AnimateSdReaction(float elapsed)
        {
            if (loadedHeroine < 0 || sdModelRoot == null)
            {
                return;
            }
            sdImage.color = Color.white;
            // Motion is entirely in the source MOT. Do not add screen-space
            // shake/bounce, or reframe the camera every frame (cancels motion).
            sdImageRect.anchoredPosition = SdPosition;
        }

        private void CompletePresentation()
        {
            if (presentationComplete)
            {
                return;
            }
            presentationComplete = true;
            completionHoldSeconds = 0f;
            screenCanvas.alpha = 1f;
            RevealEvaluation(1f);
            RevealMeters(10f, false);
            AnimateAbilityFeedback(Mathf.Max(0f, nativeElapsedSeconds - MeterRevealTime));
            StopMeterAudio();
            pointText.text = debugValuesVisible ?
                $"行动点 {Signed(currentResult.ActionPoint)}　" +
                $"疲劳 {Signed(currentResult.FatiguePoint)}" : string.Empty;
            ResetEffectParticles();
        }

        private void ConfigureOriginalDualScreenLayout()
        {
            var opaqueRoot = screenRoot.GetComponent<Image>();
            if (opaqueRoot != null)
            {
                opaqueRoot.color = Color.clear;
            }

            screenRoot.transform.Find("Top Pattern")?.gameObject.SetActive(false);
            screenRoot.transform.Find("Result Frame")?.gameObject.SetActive(false);
            screenRoot.transform.Find("Result Divider")?.gameObject.SetActive(false);

            stageBackground = CreateUiImage(
                "Original Scene Background", new Vector2(0f, -72f), new Vector2(240f, 176f));
            stageBackground.type = Image.Type.Simple;
            stageBackground.preserveAspect = false;
            stageBackground.transform.SetSiblingIndex(2);

            for (var index = 0; index < abilityRows.Length; index++)
            {
                var row = (RectTransform)abilityFills[index].transform.parent.parent;
                abilityRows[index] = row;
                row.anchorMin = row.anchorMax = new Vector2(0.5f, 1f);
                // Full visual bounds: badge top +35, plate bottom -28. Gap = 8.
                row.anchoredPosition = new Vector2(0f, -39f - index * 71f);
                row.sizeDelta = new Vector2(222f, 56f);
                BuildMeterPlate(row, index);

                var chamber = row.Find("Heart Chamber").GetComponent<Graphic>();
                var titleBottom = chamber.rectTransform.anchoredPosition.y + chamber.rectTransform.rect.height * .5f;
                var titleTop = row.rect.height * .5f;
                var label = row.Find("Label").GetComponent<Text>();
                label.rectTransform.anchoredPosition = new Vector2(-58f, (titleTop + titleBottom) * .5f);
                label.rectTransform.sizeDelta = new Vector2(38f, titleTop - titleBottom);
                label.alignment = TextAnchor.MiddleLeft;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                label.fontSize = 10;
                label.fontStyle = FontStyle.Normal;
                label.color = new Color32(91, 91, 91, 255);
                // Synthetic Bold is too heavy at this size. A sub-pixel,
                // same-colour stroke gives the requested slight weight increase.
                var titleWeight = label.gameObject.AddComponent<Outline>();
                titleWeight.effectColor = label.color;
                titleWeight.effectDistance = new Vector2(.12f, .12f);
                label.transform.SetAsLastSibling();
                var track = (RectTransform)abilityFills[index].transform.parent;
                // Left edge -37 -> -39, right edge remains 101. Top 19 -> 17.
                track.anchoredPosition = new Vector2(31f, 13f);
                track.sizeDelta = new Vector2(140f, 8f);
                track.GetComponent<Image>().color = chamber.color;
                var inset = new GameObject("Meter Content Inset", typeof(RectTransform)).GetComponent<RectTransform>();
                inset.SetParent(track, false);
                inset.anchorMin = Vector2.zero;
                inset.anchorMax = Vector2.one;
                inset.offsetMin = Vector2.one * 2f;
                inset.offsetMax = -Vector2.one * 2f;
                abilityFills[index].transform.SetParent(inset, false);
                abilityFills[index].color = MeterColors[index];
                track.SetAsLastSibling();
                abilityDeltaFills[index] = CreateUiImage("Ability Delta Fill", Vector2.zero, Vector2.zero, inset);
                abilityValues[index].rectTransform.anchoredPosition = new Vector2(82f, -22f);
                abilityValues[index].rectTransform.sizeDelta = new Vector2(45f, 9f);
                abilityValues[index].color = Color.white;
                abilityValues[index].fontSize = 5;
                abilityValues[index].alignment = TextAnchor.MiddleRight;
                abilityValues[index].transform.SetAsLastSibling();

                abilityIcons[index] = CreateUiImage(
                    $"Ability Icon {index}", Vector2.zero, new Vector2(27f, 27f), badgeRoots[index]);
                abilityIcons[index].sprite = LoadAbilityMaskSprite(index);
                abilityIcons[index].color = AbilityBadgeInactiveColor;
                abilityIcons[index].preserveAspect = true;
                abilityChanges[index] = CreateUiText(
                    $"Ability Change {index}", row,
                    new Vector2(15f, -21f), new Vector2(70f, 9f), 5);
            }

            LayoutSdStage();
            evaluationRect.sizeDelta = new Vector2(43f, 43f);
            evaluationFallbackText.rectTransform.anchoredPosition = evaluationRect.anchoredPosition;
            evaluationFallbackText.rectTransform.sizeDelta = evaluationRect.sizeDelta;
            pointText.rectTransform.anchorMin = pointText.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            pointText.rectTransform.anchoredPosition = new Vector2(-62f, 14f);
            pointText.rectTransform.sizeDelta = new Vector2(112f, 16f);

            for (var index = 0; index < LovePlusPlayerAbilityState.AbilityCount *
                 HeartsPerChangedAbility; index++)
            {
                var heart = CreateUiImage(
                    $"Flying Heart {index:00}", Vector2.zero, new Vector2(15f, 15f));
                heart.gameObject.SetActive(false);
                heartParticles.Add(heart);
            }
            for (var index = 0; index < 5; index++)
            {
                var reaction = CreateUiImage(
                    $"SD Reaction Effect {index:00}", Vector2.zero, new Vector2(18f, 18f));
                reaction.gameObject.SetActive(false);
                reactionParticles.Add(reaction);
            }
        }

        private void BuildMeterPlate(RectTransform row, int index)
        {
            const string root = "LovePlusDemo/UI/Schedule/";
            var plate = new GameObject("Scalable Status Plate", typeof(RectTransform), typeof(LovePlusResultPlateGraphic));
            var plateRect = (RectTransform)plate.transform;
            plateRect.SetParent(row, false);
            plateRect.anchorMin = Vector2.zero;
            plateRect.anchorMax = Vector2.one;
            plateRect.offsetMin = plateRect.offsetMax = Vector2.zero;
            plate.GetComponent<LovePlusResultPlateGraphic>().raycastTarget = false;
            plate.transform.SetAsFirstSibling();
            CreateRounded("Heart Chamber", row, new Vector2(0f, -9f), new Vector2(202f, 32f),
                new Color32(77, 77, 77, 255), 1f);
            if (heartTintMaterial == null)
            {
                heartTintMaterial = new Material(Shader.Find("LovePlus/UI Alpha Tint"));
                inactiveIconMaterial = new Material(Shader.Find("LovePlus/UI Grayscale"));
                // Crop transparent padding only. The letters and their colors
                // are the original sprites, not substitute Unity text.
                upLabelSprite = CropOriginalLabel(root + "Scd_Status_Up", new Rect(2f, 5f, 16f, 6f));
                downLabelSprite = CropOriginalLabel(root + "Scd_Status_Down", new Rect(0f, 5f, 31f, 6f));
            }
            var sprite = LovePlus.Content.LovePlusResources.Load<Sprite>(root + "Scd_Status_Heart_Mv");
            for (var heart = 0; heart < MeterHeartCount; heart++)
            {
                var image = CreateUiImage($"Meter Heart {heart}",
                    new Vector2(-78f + heart * 31f, -9f), new Vector2(25f, 22f), row);
                image.sprite = sprite;
                image.material = heartTintMaterial;
                meterHearts[index, heart] = image;
            }
            var badge = new GameObject("Animated Attribute Badge", typeof(RectTransform));
            badgeRoots[index] = (RectTransform)badge.transform;
            badgeRoots[index].SetParent(row, false);
            badgeRoots[index].anchoredPosition = new Vector2(-94f, 21f);
            badgeRoots[index].sizeDelta = new Vector2(28f, 28f);
            abilityBadges[index] = CreateRounded("Attribute Badge", row,
                Vector2.zero, new Vector2(28f, 28f), MeterColors[index], 14f);
            abilityBadges[index].transform.SetParent(badge.transform, false);
            CreateRounded("Glyph Backing", badge.transform, Vector2.zero, new Vector2(22f, 22f), Color.white, 11f);
            directionLabels[index] = CreateUiImage("Direction Label", new Vector2(54f, 23f), new Vector2(38f, 19f), row);
            var outline = directionLabels[index].gameObject.AddComponent<Outline>();
            outline.effectColor = new Color32(55, 55, 55, 255);
            outline.effectDistance = new Vector2(.5f, -.5f);
            var arrowRoot = new GameObject("Original Arrow Panes", typeof(RectTransform)).GetComponent<RectTransform>();
            arrowRoot.SetParent(row, false);
            arrowRoot.anchoredPosition = new Vector2(0f, 19f);
            arrowRoot.sizeDelta = row.sizeDelta;
            for (var arrow = 0; arrow < 3; arrow++)
            {
                directionArrows[index, arrow] = CreateUiImage($"Direction Arrow {arrow}",
                    new Vector2(75f + arrow * 8f, 4f), new Vector2(16f, 16f), arrowRoot);
            }
        }

        private void LayoutSdStage()
        {
            var screen = ((RectTransform)screenRoot.transform).rect;
            var last = abilityRows[abilityRows.Length - 1];
            var top = -last.anchoredPosition.y + last.rect.height * .5f + SdViewportInset;
            var available = Mathf.Max(1f, screen.height - top - SdViewportInset);
            sdImageRect.sizeDelta = new Vector2(Mathf.Max(1f, screen.width - 2f * SdViewportInset), available);
            sdImageRect.anchoredPosition = new Vector2(0f, screen.height * .5f - top - available * .5f);
            UpdateSdCameraProjection();
        }

        private int framingRevision;
        private void UpdateSdCameraProjection()
        {
            if (sdCamera == null || sdReferenceOrthographicSize <= 0f) return;
            var viewport = sdImageRect.rect.size;
            // Use the compositing rectangle's aspect so the wider RawImage
            // adds visible world space without stretching the doll. On short
            // screens leave extra room for the tallest pose of the jump.
            sdCamera.aspect = viewport.x / viewport.y;
            var referenceSize = Mathf.Min(SdReferenceViewportSize, viewport.y / SdVerticalMotionRoom);
            framingRevision = LovePlusCharacterFraming.Revision;
            LovePlusCharacterFraming.Orthographic(sdCamera,
                sdReferenceOrthographicSize * (viewport.y / referenceSize), sdReferenceCenter);
        }

        private Graphic CreateRounded(string name, Transform parent, Vector2 position, Vector2 size, Color color, float radius)
        {
            // Unlike Image, a custom MaskableGraphic does not automatically
            // require a CanvasRenderer. Without it the geometry is invisible.
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(LovePlusRoundedRectGraphic));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var graphic = go.GetComponent<LovePlusRoundedRectGraphic>();
            graphic.Configure(radius);
            graphic.color = color;
            graphic.raycastTarget = false;
            return graphic;
        }

        private Sprite CropOriginalLabel(string path, Rect bounds)
        {
            var source = LovePlus.Content.LovePlusResources.Load<Sprite>(path);
            bounds.position += source.rect.position;
            var sprite = Sprite.Create(source.texture, bounds, new Vector2(.5f, .5f), 100f);
            ownedUiSprites.Add(sprite);
            return sprite;
        }

        private void SetMeterHearts(int ability, float value)
        {
            var filled = LovePlusAbilityDisplay.GetHeartCount(value);
            for (var heart = 0; heart < MeterHeartCount; heart++)
            {
                meterHearts[ability, heart].color = heart < filled
                    ? new Color32(231, 107, 99, 255) : new Color32(137, 140, 141, 255);
            }
        }

        private Image CreateUiImage(
            string objectName,
            Vector2 position,
            Vector2 size,
            Transform parent = null)
        {
            var instance = new GameObject(objectName, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)instance.transform;
            rect.SetParent(parent == null ? screenRoot.transform : parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = instance.GetComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        private Text CreateUiText(
            string objectName,
            Transform parent,
            Vector2 position,
            Vector2 size,
            int fontSize)
        {
            var instance = new GameObject(objectName, typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)instance.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var text = instance.GetComponent<Text>();
            LovePlusFonts.Bind(text);
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleRight;
            text.raycastTarget = false;
            return text;
        }

        private void ConfigureStageBackground()
        {
            // The world background controller owns the code.bin selector and
            // its seasonal image. This lower-screen layer only keeps the UI
            // ordering; an opaque fallback here previously hid that scene.
            stageBackground.sprite = null;
            stageBackground.color = Color.clear;
        }

        private void ResetEffectParticles()
        {
            foreach (var image in heartParticles.Concat(reactionParticles))
            {
                image.gameObject.SetActive(false);
            }
        }

        private void SetDeltaInterval(int index, float before, float after)
        {
            var rect = abilityDeltaFills[index].rectTransform;
            rect.anchorMin = new Vector2(Mathf.Clamp01(Mathf.Min(before, after)), 0f);
            rect.anchorMax = new Vector2(Mathf.Clamp01(Mathf.Max(before, after)), 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static Color OffsetBrightness(Color color, float amount) => new Color(
            Mathf.Clamp01(color.r + amount), Mathf.Clamp01(color.g + amount),
            Mathf.Clamp01(color.b + amount), 1f);

        private void PlayAudio(uint selector)
        {
            if (audio == null)
            {
                return;
            }
            try
            {
                audio.PlayFrameSynchronizedEffect(selector);
            }
            catch (InvalidOperationException exception)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_STORY_RESULT_AUDIO_UNAVAILABLE: " +
                    $"selector=0x{selector:x8}, error={exception.Message}");
            }
        }

        private void StopMeterAudio()
        {
            if (audio != null && meterSoundPlayed)
            {
                // Original ability-display teardown, FUN_001747bc.
                audio.Stop(ScenarioAudioBus.SoundEffect, new uint[] { 200, MeterAudioSelector });
            }
        }

        private Sprite LoadEvaluationSprite(int grade)
        {
            RequireGrade(grade);
            var key = currentHeroine * 5 + grade;
            if (EvaluationSprites.TryGetValue(key, out var cached))
            {
                return cached;
            }
            var path = ResolveNativePath(nativeSelection.evaluationTexture);
            if (!File.Exists(path))
            {
                Debug.LogWarning(
                    $"LOVEPLUS_STORY_RESULT_EVALUATION_UNAVAILABLE: grade={grade}, path={path}");
                return null;
            }
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    name = Path.GetFileNameWithoutExtension(path),
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                if (!texture.LoadImage(File.ReadAllBytes(path), true))
                {
                    Destroy(texture);
                    return null;
                }
                var sprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    texture.width);
                EvaluationSprites.Add(key, sprite);
                return sprite;
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is ArgumentException)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_STORY_RESULT_EVALUATION_UNAVAILABLE: " +
                    $"grade={grade}, error={exception.Message}");
                return null;
            }
        }

        private static Sprite LoadEffectSprite(string fileName)
        {
            if (EffectSprites.TryGetValue(fileName, out var cached))
            {
                return cached;
            }
            var path = ResolveEffectPath(fileName);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    name = Path.GetFileNameWithoutExtension(path),
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                if (!texture.LoadImage(File.ReadAllBytes(path), true))
                {
                    Destroy(texture);
                    return null;
                }
                var sprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    texture.width);
                EffectSprites.Add(fileName, sprite);
                return sprite;
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is ArgumentException)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_STORY_RESULT_EFFECT_UNAVAILABLE: " +
                    $"effect={fileName}, error={exception.Message}");
                return null;
            }
        }

        private void CreateSdStage()
        {
            sdRenderTexture = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32)
            {
                name = "Story Result SD",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            sdRenderTexture.Create();
            sdImage.texture = sdRenderTexture;

            sdWorldRoot = new GameObject("Story Result SD Stage");
            sdWorldRoot.SetActive(false);
            var cameraObject = new GameObject("Camera");
            cameraObject.transform.SetParent(sdWorldRoot.transform, false);
            sdCamera = cameraObject.AddComponent<Camera>();
            sdCamera.clearFlags = CameraClearFlags.SolidColor;
            sdCamera.backgroundColor = Color.clear;
            sdCamera.orthographic = true;
            sdCamera.nearClipPlane = 0.01f;
            sdCamera.farClipPlane = 100f;
            sdCamera.cullingMask = 1 << SdRenderLayer;
            sdCamera.targetTexture = sdRenderTexture;
            // Layer 30 is an off-screen-only stage. The demo world camera uses
            // an all-layers mask by default, so explicitly keep the SD model
            // out of the scene behind its RawImage composite.
            foreach (var camera in Camera.allCameras)
            {
                if (camera != sdCamera)
                {
                    camera.cullingMask &= ~(1 << SdRenderLayer);
                }
            }

            var lightObject = new GameObject("Light");
            lightObject.layer = SdRenderLayer;
            lightObject.transform.SetParent(sdWorldRoot.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(35f, -25f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.98f, 0.94f);
            light.intensity = 1.05f;
            light.cullingMask = 1 << SdRenderLayer;
        }

        private void EnsureSdModel(int heroine, string modelName)
        {
            if ((heroine == loadedHeroine && modelName == loadedSdModel && sdModelRoot != null) ||
                modelName == pendingSdModel) return;

            CancelSdLoad();
            DestroyLoadedSdModel();
            sdLoadError = null;
            pendingSdModel = modelName;
            sdLoadCancellation = new CancellationTokenSource();
            _ = LoadSdModelAsync(heroine, modelName, sdLoadCancellation.Token);
        }

        private async Task LoadSdModelAsync(int heroine, string modelName, CancellationToken cancellationToken)
        {
            GltfImport importer = null;
            GameObject container = null;
            try
            {
                var path = ResolveNativePath(modelName);
                importer = new GltfImport(materialGenerator: new LovePlusModelMaterialGenerator());
                var bytes = await Task.Run(() => File.ReadAllBytes(path), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var settings = new ImportSettings
                {
                    AnimationMethod = AnimationMethod.Legacy,
                    GenerateMipMaps = false,
                    AnisotropicFilterLevel = 1,
                    NodeNameMethod = NameImportMethod.Original
                };
                if (!await importer.LoadGltfBinary(
                        bytes,
                        null,
                        settings,
                        cancellationToken))
                {
                    throw new InvalidDataException("glTFast could not decode the SD model.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                container = new GameObject("SD Character");
                container.SetActive(false);
                container.transform.SetParent(sdWorldRoot.transform, false);
                var instantiator = new GameObjectInstantiator(
                    importer,
                    container.transform,
                    settings: new InstantiationSettings
                    {
                        Layer = SdRenderLayer,
                        SkinUpdateWhenOffscreen = true,
                        SceneObjectCreation = SceneObjectCreation.Always
                    });
                if (!await importer.InstantiateMainSceneAsync(instantiator, cancellationToken))
                {
                    throw new InvalidDataException("glTFast could not instantiate the SD model.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                // Result MOTs start facing +Z. The old +90 correction only
                // compensated for the wrongly selected sd_act_200/201/202
                // entrance motions (their hips carry a ~90-degree yaw).
                // glTFast reflects X, not Z; no extra yaw belongs here.
                container.transform.localRotation = Quaternion.identity;
                SetLayerRecursively(container, SdRenderLayer);
                container.SetActive(true);
                sdImporter = importer;
                sdModelRoot = container;
                loadedHeroine = heroine;
                loadedSdModel = modelName;
                importer = null;
                container = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (!cancellationToken.IsCancellationRequested) sdLoadError = exception.Message;
                Debug.LogWarning(
                    $"LOVEPLUS_STORY_RESULT_SD_UNAVAILABLE: heroine={heroine}, " +
                    $"error={exception.Message}");
            }
            finally
            {
                if (container != null) Destroy(container);
                importer?.Dispose();
                if (!cancellationToken.IsCancellationRequested)
                {
                    pendingSdModel = null;
                    sdLoadCancellation.Dispose();
                    sdLoadCancellation = null;
                }
            }
        }

        private void RestartSdAnimation()
        {
            sdAnimation = sdModelRoot?.GetComponentInChildren<Animation>(true);
            sdActionClip = null;
            if (sdAnimation == null)
                throw new InvalidDataException("The original SD model has no result animation.");
            var states = sdAnimation.Cast<AnimationState>().ToArray();
            sdActionClip = nativeSelection.motion;
            if (!states.Any(state => state.name == sdActionClip))
            {
                throw new InvalidDataException($"Original SD result motion is missing: {sdActionClip}. Rebuild content.");
            }
            foreach (var state in states)
            {
                state.wrapMode = WrapMode.ClampForever;
                state.speed = 0f;
            }
            // Native result states 5..9 are one-shot, not action -> idle-loop.
            // Sample from the shared result clock so face keys and audio cues
            // cannot drift from the skeleton or fire while assets load.
            nextSdFace = 0;
            nextSdSound = 0;
            activeSdFace = null;
            evaluationSoundPlayed = false;
            sdAnimation.Play(sdActionClip);
            sdAnimation[sdActionClip].time = 0f;
            sdAnimation.Sample();
            FrameSdModel();
            Debug.Log($"LOVEPLUS_STORY_RESULT_SD_READY: heroine={loadedHeroine}, model={loadedSdModel}, motion={sdActionClip}");
        }

        private void UpdateSdAnimation()
        {
            if (framingRevision != LovePlusCharacterFraming.Revision) UpdateSdCameraProjection();
            if (sdAnimation == null || sdWorldRoot == null || !sdWorldRoot.activeInHierarchy)
            {
                return;
            }
            var frame = nativeElapsedSeconds * NativeDocument.framesPerSecond;
            sdAnimation[sdActionClip].time = Mathf.Min(frame, nativeSelection.durationFrames) /
                NativeDocument.framesPerSecond;
            sdAnimation.Sample();
            while (nextSdFace < nativeSelection.faces.Length &&
                nativeSelection.faces[nextSdFace].frame <= frame)
            {
                activeSdFace = nativeSelection.faces[nextSdFace++];
                ScheduleNextBlink();
            }
            if (activeSdFace != null)
            {
                if (nativeElapsedSeconds >= blinkEndTime && blinkEndTime > 0f)
                {
                    ScheduleNextBlink();
                }
                var closed = nativeElapsedSeconds >= nextBlinkTime;
                foreach (var material in sdFaceMaterials)
                {
                    material.SetTexture("_BaseTex", LoadNativeTexture(activeSdFace.baseTexture));
                    material.SetTexture("_DetailTex", LoadNativeTexture(closed
                        ? activeSdFace.closedTexture : activeSdFace.openTexture));
                }
            }
            while (nextSdSound < nativeSelection.sounds.Length &&
                nativeSelection.sounds[nextSdSound].frame <= frame)
            {
                PlayAudio(nativeSelection.sounds[nextSdSound++].selector);
            }
            if (!evaluationSoundPlayed && frame >= nativeSelection.evaluationSoundFrame)
            {
                evaluationSoundPlayed = true;
                PlayAudio(nativeSelection.evaluationSound);
            }
        }

        private void ScheduleNextBlink()
        {
            nextBlinkTime = nativeElapsedSeconds + (NativeDocument.blinkMinimumMilliseconds +
                UnityEngine.Random.value * NativeDocument.blinkRandomMilliseconds) / 1000f;
            // FUN_00181230 sets countdown=2, then reopens when old countdown<1.
            // Unity renders at a different rate, so use three native ticks.
            blinkEndTime = nextBlinkTime + 3f / NativeDocument.framesPerSecond;
        }

        private static Texture2D LoadNativeTexture(string relativePath)
        {
            if (NativeTextures.TryGetValue(relativePath, out var texture))
            {
                return texture;
            }
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var path = ResolveNativePath(relativePath);
            if (!texture.LoadImage(File.ReadAllBytes(path), true))
            {
                Destroy(texture);
                throw new InvalidDataException($"Invalid original SD texture: {path}");
            }
            texture.name = relativePath;
            texture.wrapMode = TextureWrapMode.Clamp;
            NativeTextures.Add(relativePath, texture);
            return texture;
        }

        private void ApplySdMaterials(int heroine, GameObject container)
        {
            var baseShader = LovePlus.Content.LovePlusResources.Load<Shader>(
                "LovePlusDemo/Shaders/CharacterUnlit");
            var faceShader = LovePlus.Content.LovePlusResources.Load<Shader>(
                "LovePlusDemo/Shaders/SdFaceComposite");
            if (baseShader == null || faceShader == null)
            {
                throw new InvalidDataException(
                    "The original-style SD character shaders are unavailable.");
            }
            var composite = LoadNativeTexture(nativeSelection.faces[0].baseTexture);

            var faceMaterialCount = 0;
            sdFaceMaterials.Clear();
            foreach (var renderer in container.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.materials)
                {
                    var texture = material.mainTexture;
                    var isFace = texture != null &&
                        texture.name.IndexOf(
                            "face00", StringComparison.OrdinalIgnoreCase) >= 0;
                    material.shader = isFace ? faceShader : baseShader;
                    if (material.HasProperty("_Color"))
                    {
                        material.color = Color.white;
                    }
                    if (isFace)
                    {
                        material.SetTexture("_BaseTex", composite);
                        material.SetTexture("_DetailTex", texture);
                        sdFaceMaterials.Add(material);
                        faceMaterialCount++;
                    }
                    else
                    {
                        material.mainTexture = texture;
                        material.SetColor("_FragmentPrimary", Color.white);
                        material.SetColor("_FragmentSecondary", Color.clear);
                    }
                }
            }
            if (faceMaterialCount == 0)
            {
                throw new InvalidDataException(
                    $"The SD model for heroine {heroine} has no face-detail material.");
            }
        }

        private void FrameSdModel()
        {
            var renderers = sdModelRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }
            var bounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }
            var size = Mathf.Max(0.1f, Mathf.Max(bounds.size.x, bounds.size.y));
            sdReferenceOrthographicSize = Mathf.Max(0.1f, bounds.size.y * 0.68f);
            sdReferenceCenter = new Vector3(
                bounds.center.x,
                bounds.center.y,
                bounds.max.z + size * 2.2f);
            sdCamera.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            UpdateSdCameraProjection();
        }

        private void CancelSdLoad()
        {
            if (sdLoadCancellation == null)
            {
                return;
            }
            sdLoadCancellation.Cancel();
            sdLoadCancellation.Dispose();
            sdLoadCancellation = null;
            pendingSdModel = null;
        }

        private void DestroyLoadedSdModel()
        {
            if (sdModelRoot != null)
            {
                Destroy(sdModelRoot);
                sdModelRoot = null;
            }
            if (sdImporter != null)
            {
                sdImporter.Dispose();
                sdImporter = null;
            }
            sdAnimation = null;
            sdFaceMaterials.Clear();
            loadedHeroine = -1;
        }

        private void OnDisable()
        {
            if (sdWorldRoot != null)
            {
                sdWorldRoot.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            loadingHold?.Dispose();
            loadingHold = null;
            foreach (var sprite in ownedUiSprites) Destroy(sprite);
            if (heartTintMaterial != null) Destroy(heartTintMaterial);
            if (inactiveIconMaterial != null) Destroy(inactiveIconMaterial);
            CancelSdLoad();
            DestroyLoadedSdModel();
            if (sdRenderTexture != null)
            {
                sdRenderTexture.Release();
                Destroy(sdRenderTexture);
            }
            if (sdWorldRoot != null)
            {
                Destroy(sdWorldRoot);
            }
        }

        private static void SetFill(Image image, float amount)
        {
            var rect = (RectTransform)image.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(Mathf.Clamp01(amount), 1f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static string FormatAbilityValue(int value)
        {
            var absolute = Math.Abs((long)value);
            return absolute >= 1000
                ? $"{value / 1000f:0.#}K"
                : value.ToString();
        }

        private static string Signed(int value) =>
            (value >= 0 ? "+" : string.Empty) + value;

        private static byte CategoryForActionId(string actionId)
        {
            const string prefix = "original-";
            if (string.IsNullOrWhiteSpace(actionId) ||
                !actionId.StartsWith(prefix, StringComparison.Ordinal) ||
                !byte.TryParse(
                    actionId.Substring(prefix.Length),
                    System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var category))
            {
                return 0x02;
            }
            return category;
        }

        private static void RequireGrade(int grade)
        {
            if (grade < 0 || grade >= LovePlusScheduleSlot.UnresolvedGrade)
            {
                throw new ArgumentOutOfRangeException(nameof(grade));
            }
        }

        private static string ResolveNativePath(string relativePath)
        {
#if UNITY_EDITOR
            var romPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "resource", "rom", ExternalRelativeRoot, "native", relativePath));
            if (File.Exists(romPath)) return romPath;
            var externalPath = Path.Combine(
                LovePlusExternalContentRoot.DefaultPath, ExternalRelativeRoot, "native", relativePath);
            if (File.Exists(externalPath)) return externalPath;
            var legacyPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "resource", "models", "story-results", "native", relativePath));
            return File.Exists(legacyPath) ? legacyPath : romPath;
#else
            return Path.Combine(
                LovePlusExternalContentRoot.DefaultPath, ExternalRelativeRoot, "native", relativePath);
#endif
        }

        private static string ResolveEffectPath(string fileName)
        {
#if UNITY_EDITOR
            var romPath = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                "resource",
                "rom",
                ExternalRelativeRoot,
                "effects",
                fileName));
            if (File.Exists(romPath)) return romPath;
            var externalPath = Path.Combine(
                LovePlusExternalContentRoot.DefaultPath,
                ExternalRelativeRoot,
                "effects",
                fileName);
            if (File.Exists(externalPath)) return externalPath;
            var legacyPath = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                "resource",
                "textures",
                "converted",
                "partition0",
                "romfs",
                "Image",
                "Package_04172",
                "CmdJudge",
                "timg",
                fileName));
            return File.Exists(legacyPath) ? legacyPath : romPath;
#else
            return Path.Combine(
                LovePlusExternalContentRoot.DefaultPath,
                ExternalRelativeRoot,
                "effects",
                fileName);
#endif
        }

        private static void SetLayerRecursively(GameObject value, int layer)
        {
            value.layer = layer;
            foreach (Transform child in value.transform)
            {
                SetLayerRecursively(child.gameObject, layer);
            }
        }
    }
}
