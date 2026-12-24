using System;
using System.Collections;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    /// <summary>Applies recovered Package 04059 camera presets in original-character space.</summary>
    public sealed partial class LovePlusCameraPresentationController : MonoBehaviour, IScenarioCameraSink, IScenarioCameraSelectorSource
    {
        private const float OriginalTopScreenAspect = 400f / 240f;
        // The original character view is the rotated 240x320 lower screen.
        // Preserve that aperture when adapting its camera to a narrower phone.
        public const float OriginalCharacterScreenAspect = 240f / 320f;
        public const float PortableCharacterFramingScale = 0.8f;
        // Shift-only seated table framing keeps 1.00x PortableVerticalFieldOfView and shifts
        // the camera upward so the tabletop stays compact (<=20% height) with its front edge below bottom.
        public const float SeatedTableMaxRearViewportY = 0.20f;
        public const float SeatedTableFrontBottomMargin = 0.01f;
        // Phone composition policy: leave the full lunchbox clear of the
        // unchanged dialogue/nameplate, measured at the camera look-at plane.
        public const float LunchBoxUpwardViewportFraction = .04f;
        public const float PresentBoxUpwardViewportFraction = .04f;
        public const float PresentBoxApertureScale = 1.12f;
        private const int OriginalAngleTurnUnits = 0x10000;
        public const uint OriginalPanDurationMilliseconds = LovePlusCameraPanCurve.DurationMilliseconds;
        public const float OriginalPanLookAtOffsetCentimeters = LovePlusCameraPanCurve.LookAtCentimeters;
        public const float PortableShakeDurationSeconds = 0.48f;
        public const float PortableShakeHorizontalViewportAmplitude = 0.018f;
        public const float PortableShakeVerticalViewportAmplitude = 0.008f;
        public const uint OriginalDefaultMoveDurationMilliseconds = 4000;
        private Camera worldCamera;
        private Transform originalCharacterRoot;
        private LovePlusCameraPresetDocument database;
        private int characterAxis;
        private Coroutine transition;
        private bool transitionIsScriptTask;
        private Vector3 currentLookAtWorld;
        private bool hasCurrentLookAt;
        private OriginalCameraPose currentPose;
        private OriginalCameraPose presetPose;
        private Func<bool> streetFramingRequired;
        private Func<Vector3?> streetFramingSubject;
        private bool appliedStreetFraming;
        private bool hasCurrentPose;
        private bool hasCurrentSelector;
        private Func<bool> characterPresentationReady;
        private Func<bool> nativeXReflectionRequired;
        private Func<bool> storyFramingRequired;
        private bool appliedStoryFraming;
        private Func<bool> tableDialogueFramingRequired;
        private bool appliedTableDialogueFraming;
        private Func<bool> seatedTableFramingRequired;
        private Func<(Vector3 RearEdge, Vector3 FrontEdge, float SideOffset)> seatedTableTarget;
        private (Vector3 RearEdge, Vector3 FrontEdge, float SideOffset) appliedSeatedTableTarget;
        private bool appliedSeatedTableFraming;
        internal bool RequiresSeatedTableFraming => RequiresStoryFraming && worldCamera.aspect < OriginalCharacterScreenAspect &&
            seatedTableFramingRequired?.Invoke() == true;
        private float appliedAspect;
        private bool appliedNativeReflection;
        private bool fullActivityFraming;
        private bool RequiresStoryFraming => !EffectiveFullActivityFraming && storyFramingRequired?.Invoke() == true;
        internal bool UsesPortraitStoryFraming => RequiresStoryFraming && worldCamera.aspect < OriginalCharacterScreenAspect;
        private bool RequiresTableDialogueFraming => RequiresStoryFraming &&
            worldCamera.aspect < OriginalCharacterScreenAspect && tableDialogueFramingRequired?.Invoke() == true;

        private struct OriginalCameraPose
        {
            public Vector3 PositionCentimeters;
            public Vector3 LookAtCentimeters;
            public int YawTurnUnits;
            public int RollTurnUnits;
            public float FieldOfViewDegrees;
        }

        public uint CurrentSelector { get; private set; }
        public string CurrentAsset { get; private set; }
        public float OriginalFieldOfViewDegrees => currentPose.FieldOfViewDegrees;
        /// <summary>
        /// Effective camera-to-lookAt subject distance in original centimeters, normalized to
        /// the standard 20° vertical lens so narrow telephoto presets (e.g. 3.1° zoom) are not
        /// misclassified as wide/far character shots.
        /// </summary>
        public float EffectiveSubjectDistanceCentimeters
        {
            get
            {
                if (!hasCurrentPose || currentPose.FieldOfViewDegrees <= 0.1f) return 0f;
                var distance = Vector3.Distance(currentPose.PositionCentimeters, currentPose.LookAtCentimeters);
                const float referenceTanHalfFov = 0.17632698f; // tan(10 deg)
                var currentTanHalfFov = Mathf.Tan(currentPose.FieldOfViewDegrees * 0.5f * Mathf.Deg2Rad);
                return distance * (currentTanHalfFov / referenceTanHalfFov);
            }
        }
        public bool IsTransitioning => transition != null || nativeEffect != CameraEffect.None;
        public bool IsScriptTransitioning => (transition != null && transitionIsScriptTask) || nativeEffect != CameraEffect.None;
        public bool IsScriptCameraTaskBusy => worldCamera == null || database == null || IsScriptTransitioning;
        public Vector2 CurrentViewportEffectOffset { get; private set; }
        public event Action<Vector2> ViewportEffectOffsetChanged;
        public event Action<uint> SelectorChanged;
        public int CharacterAxis
        {
            get => characterAxis;
            set
            {
                if (value < 0 || value > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                if (characterAxis != value)
                {
                    // The original owns one camera instance per character axis.
                    // Unity reuses one instance, so changing that axis must force
                    // the current selector to resolve its other character row.
                    hasCurrentSelector = false;
                }
                characterAxis = value;
            }
        }

        public void Initialize(
            Camera camera,
            Transform coordinateRoot,
            LovePlusCameraPresetDocument cameraDatabase,
            int activeCharacterAxis)
        {
            worldCamera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
            originalCharacterRoot = coordinateRoot != null
                ? coordinateRoot
                : throw new ArgumentNullException(nameof(coordinateRoot));
            database = cameraDatabase ?? throw new ArgumentNullException(nameof(cameraDatabase));
            if (activeCharacterAxis < 0 || activeCharacterAxis > 2)
            {
                throw new ArgumentOutOfRangeException(nameof(activeCharacterAxis));
            }
            CharacterAxis = activeCharacterAxis;
            LovePlusNativeLighting.BindCameraCoordinateRoot(worldCamera, originalCharacterRoot);
            var clipContext = worldCamera.GetComponent<LovePlusCharacterClipContext>() ??
                worldCamera.gameObject.AddComponent<LovePlusCharacterClipContext>();
            clipContext.Initialize(originalCharacterRoot, () => unchecked((short)CurrentSelector));
            InitializeNativeManagerClipState(clipContext);
        }

        public void SetCamera(uint selector) => Apply(selector, 0);
        // Original photography 3ef470/3ef4bc calls 22d7a4 directly,
        // without the script 3eb220 background-mode side effect.
        public event Action<uint> DirectSelectorChanged;
        public void SetPhotographyCamera(uint selector) => Apply(selector, 0, false);
        public void RestoreInteractionCamera(uint selector, uint durationMilliseconds) => Apply(selector, durationMilliseconds, false);

        // Recompute the existing original pose when a device/window or an
        // explicit render target changes aspect. Selector identity is unchanged.
        public void RefreshViewport()
        {
            if (worldCamera != null && hasCurrentPose) RenderPose(currentPose);
        }

        // Explicit diagnostic override. Production activities own individual
        // leases so one activity's teardown cannot reset another one's framing.
        public void SetFullActivityFraming(bool enabled)
        {
            if(fullActivityFraming==enabled)return;
            var previous = EffectiveActivityFraming;
            fullActivityFraming=enabled;
            if (previous != EffectiveActivityFraming) RefreshViewport();
        }

        public static float FullActivityVerticalFieldOfView(float originalVerticalFieldOfView, float runtimeAspect)
        {
            if(originalVerticalFieldOfView<=0 || originalVerticalFieldOfView>=180 || runtimeAspect<=0)
                throw new ArgumentOutOfRangeException();
            return 2f*Mathf.Atan(Mathf.Tan(originalVerticalFieldOfView*Mathf.Deg2Rad*.5f)*
                OriginalTopScreenAspect/runtimeAspect)*Mathf.Rad2Deg;
        }

        private void LateUpdate()
        {
            AdvancePhotographyZoom();
            AdvancePhotographyPose();
            AdvanceNativeEffect();
            if (worldCamera != null && hasCurrentPose)
            {
                var seatedFraming = RequiresSeatedTableFraming;
                var seatedTarget = seatedFraming && seatedTableTarget != null ? seatedTableTarget() : default;
                var table = GetPortraitLplusTable();
                var previousLean = lplusLeanWeight;
                lplusLeanWeight = Mathf.MoveTowards(lplusLeanWeight, table.Leaning ? 1f : 0f, Time.unscaledDeltaTime);
                if (!Mathf.Approximately(appliedAspect, worldCamera.aspect) ||
                    appliedNativeReflection != PhotographyReflectsNativeX ||
                    appliedStreetFraming != (streetFramingRequired?.Invoke() == true) ||
                    appliedTableDialogueFraming != RequiresTableDialogueFraming ||
                    appliedSeatedTableFraming != seatedFraming ||
                    (!appliedLplusTable.Equals(table) || previousLean != lplusLeanWeight) ||
                    (seatedFraming && !appliedSeatedTableTarget.Equals(seatedTarget)))
                {
                    RefreshViewport();
                }
            }
            ApplyNativeGyroInput();
        }

        public void ConfigureCharacterPresentationReadiness(Func<bool> readiness) =>
            characterPresentationReady = readiness;

        public void ConfigureNativeXReflection(Func<bool> requirement) =>
            nativeXReflectionRequired = requirement;

        public void ConfigureStreetFraming(Func<bool> requirement, Func<Vector3?> subject)
        {
            streetFramingRequired = requirement;
            streetFramingSubject = subject;
        }

        public void ConfigureStoryFraming(Func<bool> requirement)
        {
            storyFramingRequired = requirement;
            hasCurrentSelector = false;
        }

        internal void ConfigureTableDialogueFraming(Func<bool> requirement) => tableDialogueFramingRequired = requirement;

        public void ConfigureSeatedTableFraming(
            Func<bool> requirement,
            Func<(Vector3 RearEdge, Vector3 FrontEdge, float SideOffset)> target)
        {
            seatedTableFramingRequired = requirement;
            seatedTableTarget = target;
        }

        public static bool CharacterPresentationReadyForCameraMove(
            bool sessionActive,
            bool characterVisible,
            bool appearanceLoading,
            bool hasVisiblePublishedAppearance) =>
            !sessionActive ||
            !characterVisible ||
            (!appearanceLoading && hasVisiblePublishedAppearance);

        public void MoveCamera(uint selector, uint durationMilliseconds) =>
            Apply(selector, durationMilliseconds);

        public void MoveInteractionCamera(uint selector, uint durationMilliseconds) =>
            Apply(selector, durationMilliseconds, applyBackgroundMode: true, isScriptTask: false);

        public void PlayPortableShake()
        {
            ShakeCamera();
        }

        public void ShakeCamera()
        {
            RequireInitialized();
            if (transition != null)
            {
                StopCoroutine(transition);
            }
            ClearNativeEffect();
            transitionIsScriptTask = true;
            transition = StartCoroutine(PortableShake());
            Debug.Log(
                "LOVEPLUS_ANDROID_ADAPTATION: camShake => damped viewport shake", this);
        }

        public static float PortableVerticalFieldOfView(
            float originalVerticalFieldOfView,
            float runtimeAspect)
        {
            if (originalVerticalFieldOfView <= 0f ||
                originalVerticalFieldOfView >= 180f)
            {
                throw new ArgumentOutOfRangeException(nameof(originalVerticalFieldOfView));
            }
            if (runtimeAspect <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(runtimeAspect));
            }
            // Keep the original lower-screen composition, opening the vertical
            // field only enough to retain its 240-pixel width on narrower phones.
            var framingAspect = Mathf.Clamp(runtimeAspect,
                OriginalCharacterScreenAspect, OriginalTopScreenAspect);
            var halfVerticalRadians = originalVerticalFieldOfView * Mathf.Deg2Rad * 0.5f;
            var halfHorizontalRadians = Mathf.Atan(
                Mathf.Tan(halfVerticalRadians) * framingAspect);
            return Mathf.Clamp(
                2f * Mathf.Atan(
                    Mathf.Tan(halfHorizontalRadians) /
                    runtimeAspect /
                    PortableCharacterFramingScale) *
                    Mathf.Rad2Deg,
                1f,
                179f);
        }

        /// <summary>
        /// Projects the original rotated 3DS lower-screen character aperture (240x320, 3:4)
        /// onto the active camera's pixelRect using the ratio between the authored vertical
        /// FOV and the runtime camera's applied vertical FOV, so virtual 240x320 touch deltas
        /// stay isotropic and 1:1 with the rendered heroine on tall portrait screens.
        /// </summary>
        public Rect ProjectedOriginalCharacterViewport()
        {
            RequireInitialized();
            var originalFov = hasCurrentPose
                ? Mathf.Clamp(currentPose.FieldOfViewDegrees * PhotographyZoomScale, 1f, 179f)
                : 0f;
            return ProjectedOriginalCharacterViewport(
                worldCamera.pixelRect,
                originalFov,
                worldCamera.fieldOfView,
                worldCamera.aspect);
        }

        public static Rect ProjectedOriginalCharacterViewport(
            Rect cameraPixelRect,
            float originalVerticalFieldOfViewDegrees,
            float activeVerticalFieldOfViewDegrees,
            float cameraAspect = 0f)
        {
            if (cameraPixelRect.width <= 0f || cameraPixelRect.height <= 0f)
            {
                return cameraPixelRect;
            }
            var effectiveAspect = cameraAspect > 0f
                ? cameraAspect
                : cameraPixelRect.width / cameraPixelRect.height;
            float width;
            float height;
            if (originalVerticalFieldOfViewDegrees > 0f &&
                originalVerticalFieldOfViewDegrees < 180f &&
                activeVerticalFieldOfViewDegrees > 0f &&
                activeVerticalFieldOfViewDegrees < 180f &&
                effectiveAspect > 0f)
            {
                var originalHalfTan = Mathf.Tan(originalVerticalFieldOfViewDegrees * 0.5f * Mathf.Deg2Rad);
                var activeHalfTan = Mathf.Tan(activeVerticalFieldOfViewDegrees * 0.5f * Mathf.Deg2Rad);
                height = cameraPixelRect.height * (originalHalfTan / activeHalfTan);
                width = cameraPixelRect.width *
                    (OriginalCharacterScreenAspect * originalHalfTan / (effectiveAspect * activeHalfTan));
            }
            else
            {
                width = Mathf.Min(
                    cameraPixelRect.width,
                    cameraPixelRect.height * OriginalCharacterScreenAspect) *
                    PortableCharacterFramingScale;
                height = width / OriginalCharacterScreenAspect;
            }
            var center = cameraPixelRect.center;
            return new Rect(
                center.x - width * 0.5f,
                center.y - height * 0.5f,
                Mathf.Max(1f, width),
                Mathf.Max(1f, height));
        }

        public static Vector2 PortableShakeViewportOffset(float elapsedSeconds)
        {
            if (elapsedSeconds <= 0f || elapsedSeconds >= PortableShakeDurationSeconds)
            {
                return Vector2.zero;
            }
            var amount = elapsedSeconds / PortableShakeDurationSeconds;
            var decay = (1f - amount) * (1f - amount);
            return new Vector2(
                Mathf.Sin(amount * Mathf.PI * 10f) *
                    PortableShakeHorizontalViewportAmplitude * decay,
                Mathf.Sin(amount * Mathf.PI * 14f) *
                    PortableShakeVerticalViewportAmplitude * decay);
        }

        private IEnumerator PortableShake()
        {
            var initialPosition = worldCamera.transform.position;
            var initialRotation = worldCamera.transform.rotation;
            var initialFieldOfView = worldCamera.fieldOfView;
            var initialLookAt = hasCurrentLookAt
                ? currentLookAtWorld
                : initialPosition + initialRotation * Vector3.forward;
            var lookAtDistance = Mathf.Max(
                0.5f,
                Vector3.Dot(
                    initialLookAt - initialPosition,
                    initialRotation * Vector3.forward));
            var halfHeight = lookAtDistance * Mathf.Tan(
                initialFieldOfView * Mathf.Deg2Rad * 0.5f);
            var halfWidth = halfHeight * worldCamera.aspect;
            var elapsed = 0f;
            while (elapsed < PortableShakeDurationSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                var viewportOffset = PortableShakeViewportOffset(elapsed);
                var cameraOffset =
                    initialRotation * Vector3.right *
                        (-viewportOffset.x * halfWidth * 2f) +
                    initialRotation * Vector3.up *
                        (-viewportOffset.y * halfHeight * 2f);
                worldCamera.transform.SetPositionAndRotation(
                    initialPosition + cameraOffset,
                    initialRotation);
                SetViewportEffectOffset(viewportOffset);
                yield return null;
            }
            worldCamera.transform.SetPositionAndRotation(initialPosition, initialRotation);
            worldCamera.fieldOfView = initialFieldOfView;
            currentLookAtWorld = initialLookAt;
            hasCurrentLookAt = true;
            SetViewportEffectOffset(Vector2.zero);
            transition = null;
            transitionIsScriptTask = false;
        }

        public static float OriginalPanEnvelope(float elapsedSeconds) =>
            LovePlusCameraPanCurve.Sample((long)(elapsedSeconds * 1000000000d));

        public static float OriginalMoveEnvelope(float normalizedTime)
        {
            if (normalizedTime <= 0f)
            {
                return 0f;
            }
            if (normalizedTime >= 1f)
            {
                return 1f;
            }
            return Mathf.Sin(normalizedTime * Mathf.PI * 0.5f);
        }

        public static int OriginalDegreesToTurnUnits(float degrees) =>
            (int)(degrees * OriginalAngleTurnUnits / 360f);

        public static float OriginalTurnUnitsToDegrees(int turnUnits) =>
            turnUnits * (360f / OriginalAngleTurnUnits);

        private void Apply(uint selector, uint durationMilliseconds, bool applyBackgroundMode = true, bool isScriptTask = true)
        {
            RequireInitialized();
            if (applyBackgroundMode) SelectorChanged?.Invoke(selector);
            else DirectSelectorChanged?.Invoke(selector);
            if (nativeEffect == CameraEffect.None && hasCurrentSelector && CurrentSelector == selector && appliedStoryFraming == RequiresStoryFraming &&
                Mathf.Approximately(appliedAspect, worldCamera.aspect))
            {
                return;
            }
            var lookupRow = ResolveNativeCameraOrientationRow(selector, characterAxis);
            if (!database.TryGet(selector, lookupRow, out var preset))
            {
                throw new InvalidOperationException(
                    $"LovePlus camera data lacks selector-zero fallback for character axis {lookupRow}.");
            }
            var requestedSelector = selector;
            ClearNativeEffect();
            var resolvedSelector = preset.selector;
            var targetPose = presetPose = OriginalPose(preset);
            GetWorldPosePoints(targetPose, out var position, out var target);
            if (transition != null)
            {
                StopCoroutine(transition);
                transition = null;
                transitionIsScriptTask = false;
            }
            SetViewportEffectOffset(Vector2.zero);
            CurrentSelector = requestedSelector;
            CurrentAsset = preset.asset;
            hasCurrentSelector = true;
            if (durationMilliseconds == 0 || !hasCurrentPose)
            {
                currentPose = targetPose;
                hasCurrentPose = true;
                RenderPose(currentPose);
            }
            else
            {
                transitionIsScriptTask = isScriptTask;
                transition = StartCoroutine(InterpolatePose(
                    currentPose, targetPose, durationMilliseconds / 1000f));
            }
            Debug.Log(
                $"LOVEPLUS_CAMERA_APPLIED: requested={requestedSelector}, resolved={resolvedSelector}, " +
                $"characterAxis={characterAxis}, durationMs={durationMilliseconds}, asset={preset.asset}, " +
                $"position={position}, target={target}, originalFov={targetPose.FieldOfViewDegrees}, " +
                $"yaw={OriginalTurnUnitsToDegrees(targetPose.YawTurnUnits)}, " +
                $"roll={OriginalTurnUnitsToDegrees(targetPose.RollTurnUnits)}, " +
                $"runtimeAspect={worldCamera.aspect}, portableFov=" +
                $"{PortableVerticalFieldOfView(targetPose.FieldOfViewDegrees, worldCamera.aspect)}", this);
        }

        private IEnumerator InterpolatePose(
            OriginalCameraPose startPose,
            OriginalCameraPose targetPose,
            float durationSeconds)
        {
            if (characterPresentationReady != null)
            {
                while (!characterPresentationReady())
                {
                    yield return null;
                }
                // Preserve the starting camera pose for one rendered frame
                // after the completed character assembly becomes visible.
                yield return null;
            }

            var yawDelta = ShortestTurnDelta(
                startPose.YawTurnUnits, targetPose.YawTurnUnits);
            var elapsed = 0f;
            while (elapsed < durationSeconds)
            {
                elapsed += Time.deltaTime;
                if (elapsed >= durationSeconds)
                {
                    break;
                }
                var amount = OriginalMoveEnvelope(elapsed / durationSeconds);
                currentPose = new OriginalCameraPose
                {
                    PositionCentimeters = Vector3.LerpUnclamped(
                        startPose.PositionCentimeters,
                        targetPose.PositionCentimeters,
                        amount),
                    LookAtCentimeters = Vector3.LerpUnclamped(
                        startPose.LookAtCentimeters,
                        targetPose.LookAtCentimeters,
                        amount),
                    YawTurnUnits = WrapTurnUnits(
                        (int)(startPose.YawTurnUnits + yawDelta * amount)),
                    // The original constructor writes this fixed-angle field
                    // directly; its timed updater does not interpolate it.
                    RollTurnUnits = targetPose.RollTurnUnits,
                    FieldOfViewDegrees = Mathf.LerpUnclamped(
                        startPose.FieldOfViewDegrees,
                        targetPose.FieldOfViewDegrees,
                        amount)
                };
                RenderPose(currentPose);
                yield return null;
            }
            currentPose = targetPose;
            RenderPose(currentPose);
            transition = null;
            transitionIsScriptTask = false;
        }

        private void RenderPose(OriginalCameraPose pose)
        {
            GetWorldPosePoints(pose, out var position, out var lookAt);
            ApplyLegacyInteractionDistance(ref position, lookAt);
            appliedStreetFraming = streetFramingRequired?.Invoke() == true;
            if (appliedStreetFraming)
                FrameOneSidedStreet(ref position, ref lookAt, pose.FieldOfViewDegrees);
            var rotation = Quaternion.LookRotation(
                lookAt - position, PhotographyUpDirection());
            var rollDegrees = OriginalTurnUnitsToDegrees(pose.RollTurnUnits);
            if (pose.RollTurnUnits != 0)
            {
                // The original builds the fixed-angle view matrix after its
                // look-at matrix. Unity stores the inverse camera transform.
                rotation *= Quaternion.AngleAxis(-rollDegrees, Vector3.forward);
            }
            var originalFieldOfView = Mathf.Clamp(pose.FieldOfViewDegrees*PhotographyZoomScale, 1f, 179f);
            var framing = EffectiveActivityFraming;
            // L+ activity/conversation uses the same portrait character
            // aperture as ordinary dialogue, without its story-only translation.
            // Reserve the landscape aperture for explicitly wide presentations.
            var fieldOfView = framing == ActivityFramingMode.FullActivity || framing == ActivityFramingMode.LunchBox ||
                framing == ActivityFramingMode.LplusLunchBox
                ? FullActivityVerticalFieldOfView(originalFieldOfView, worldCamera.aspect)
                : PortableVerticalFieldOfView(originalFieldOfView, worldCamera.aspect);
            appliedTableDialogueFraming = RequiresTableDialogueFraming;
            if (appliedTableDialogueFraming)
            {
                // Keep the near edge of the table below the portrait viewport
                // while retaining more shoulder room than the original aperture.
                var originalHalfAngle = originalFieldOfView * Mathf.Deg2Rad * .5f;
                fieldOfView = Mathf.Min(fieldOfView, 2f * Mathf.Atan(1.35f * Mathf.Tan(originalHalfAngle)) * Mathf.Rad2Deg);
            }
            appliedSeatedTableFraming = RequiresSeatedTableFraming;
            var seatedTarget = appliedSeatedTableFraming && seatedTableTarget != null ? seatedTableTarget() : default;
            appliedSeatedTableTarget = seatedTarget;
            // Leave room for the animated box and both hands on a narrow phone.
            if (framing == ActivityFramingMode.PresentBox && worldCamera.aspect < 1f)
                fieldOfView = 2f * Mathf.Atan(PresentBoxApertureScale * Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
            // The tabletop sits near the side of the original view. Reserve
            // extra aperture on portrait displays while both L+ and its meal own it.
            if (framing == ActivityFramingMode.LplusLunchBox && worldCamera.aspect < 1f)
                fieldOfView = 2f * Mathf.Atan(1.3f * Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
            appliedAspect = worldCamera.aspect;
            appliedNativeReflection = PhotographyReflectsNativeX;
            appliedStoryFraming = RequiresStoryFraming;
            if (appliedStoryFraming)
            {
                // Raise the view by the character-specific fraction at the look-at
                // plane. This shifts each character without resizing her or changing
                // the native animation/camera data. Start from the native pose
                // every time so transitions never accumulate the adjustment.
                var viewHeight = 2f * Vector3.Distance(position, lookAt) *
                    Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad);
                // Camera axes differ from story-girl axes: resolve each heroine explicitly.
                var neneAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl(2);
                var rinkoAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl(1);
                var downwardFraction = characterAxis == neneAxis ? 0f :
                    characterAxis == rinkoAxis ? .08f : .12f;
                var offset = rotation * Vector3.up * (viewHeight * downwardFraction);
                position += offset;
                lookAt += offset;
            }
            else if (framing == ActivityFramingMode.LunchBox || framing == ActivityFramingMode.PresentBox)
            {
                // Keep the original preset and model pose. Moving the camera
                // and target down shifts the displayed scene up; recompute
                // from the raw pose so repeated refreshes never accumulate it.
                var viewHeight = 2f * Vector3.Distance(position, lookAt) *
                    Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad);
                var fraction = framing == ActivityFramingMode.PresentBox ? PresentBoxUpwardViewportFraction : LunchBoxUpwardViewportFraction;
                var offset = rotation * Vector3.down * (viewHeight * fraction);
                position += offset;
                lookAt += offset;
            }
            if (appliedSeatedTableFraming && seatedTableTarget != null)
            {
                ApplyShiftOnlySeatedTableFraming(ref position, ref lookAt, rotation, fieldOfView, seatedTarget);
            }
            FrameLplusTable(ref position, ref lookAt, rotation, ref fieldOfView);
            SetWorldPose(position, lookAt, fieldOfView, rotation * storyPhotographyRotation);
        }

        private void ApplyShiftOnlySeatedTableFraming(
            ref Vector3 position,
            ref Vector3 lookAt,
            Quaternion rotation,
            float fieldOfView,
            (Vector3 RearEdge, Vector3 FrontEdge, float SideOffset) target)
        {
            var forward = rotation * Vector3.forward;
            var up = rotation * Vector3.up;
            var halfTan = Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad);
            var shiftUp = 0f;

            // 1. Cap tabletop height at SeatedTableMaxRearViewportY (20%) so tall portrait
            //    screens never show an oversized tabletop slab.
            var toRear = target.RearEdge - position;
            var rearDepth = Vector3.Dot(toRear, forward);
            if (rearDepth > 0.01f)
            {
                var targetRearNormalized = -1f + 2f * SeatedTableMaxRearViewportY;
                var rearDeficit = Vector3.Dot(toRear, up) - targetRearNormalized * rearDepth * halfTan;
                if (rearDeficit > shiftUp) shiftUp = rearDeficit;
            }

            // 2. Also keep the conservative front edge below the bottom (-1% margin)
            //    purely via vertical translation without changing FOV (1.00x character size).
            var toFront = target.FrontEdge - position;
            var frontDepth = Vector3.Dot(toFront, forward);
            if (frontDepth > 0.01f)
            {
                var targetFrontNormalized = -(1f + 2f * SeatedTableFrontBottomMargin);
                var frontDeficit = Vector3.Dot(toFront, up) - targetFrontNormalized * frontDepth * halfTan;
                if (frontDeficit > shiftUp) shiftUp = frontDeficit;
            }

            if (shiftUp > 0f)
            {
                var shiftOffset = up * shiftUp;
                position += shiftOffset;
                lookAt += shiftOffset;
            }

            if (target.SideOffset != 0f && rearDepth > 0.01f)
            {
                var sideShift = (rotation * Vector3.right) * (target.SideOffset * rearDepth * halfTan * worldCamera.aspect);
                position += sideShift;
                lookAt += sideShift;
            }
        }

        private void FrameOneSidedStreet(ref Vector3 position, ref Vector3 lookAt, float nativeFov)
        {
            // Orbit around the existing look-at so the whole view faces
            // the built side of the street and the subject stays framed.
            var verticalFov = PortableVerticalFieldOfView(nativeFov, worldCamera.aspect);
            var halfWidth = Mathf.Atan(Mathf.Tan(verticalFov * Mathf.Deg2Rad * .5f) * worldCamera.aspect);
            var offset = originalCharacterRoot.InverseTransformVector(position - lookAt);
            // In the scene root's rotated basis, the front preset is on +Z
            // and the established side shot has its eye on -X.
            var heading = Mathf.Atan2(-offset.x, offset.z) * Mathf.Rad2Deg;
            var minimumHeading = halfWidth * Mathf.Rad2Deg + 6f;
            if (heading >= minimumHeading) return;
            var yaw = Quaternion.AngleAxis(heading - minimumHeading, Vector3.up);
            var reframedEye = lookAt + originalCharacterRoot.TransformVector(yaw * offset);
            if (streetFramingSubject?.Invoke() is Vector3 subject)
            {
                // The animated head can sit in front of the native look-at.
                // Keep its horizontal projection when orbiting the camera.
                var up = PhotographyUpDirection();
                var oldForward = (lookAt - position).normalized;
                var oldRight = Vector3.Cross(up, oldForward).normalized;
                var forward = (lookAt - reframedEye).normalized;
                var right = Vector3.Cross(up, forward).normalized;
                var oldDepth = Vector3.Dot(subject - position, oldForward);
                var depth = Vector3.Dot(subject - reframedEye, forward);
                if (oldDepth > 0f && depth > 0f)
                {
                    var oldHorizontal = Vector3.Dot(subject - position, oldRight) / oldDepth;
                    var shift = right * (Vector3.Dot(subject - reframedEye, right) - oldHorizontal * depth);
                    reframedEye += shift;
                    lookAt += shift;
                }
            }
            position = reframedEye;
        }

        private void GetWorldPosePoints(
            OriginalCameraPose pose,
            out Vector3 position,
            out Vector3 lookAt)
        {
            // The original renderer rotates both raw CDB vectors around the
            // active character origin by the negative fixed yaw. glTFast then
            // reflects the imported character's native X axis, so camera points
            // must receive the same handedness conversion after native yaw.
            var yaw = Quaternion.AngleAxis(
                -OriginalTurnUnitsToDegrees(pose.YawTurnUnits),
                Vector3.up);
            var reflectNativeX = PhotographyReflectsNativeX;
            //162934 rotates around the loaded actor translation supplied by22d4f0.
            var origin = photographyFraming == null ? Vector3.zero : photographyRotationOrigin;
            var nativePosition = origin + yaw * (pose.PositionCentimeters / 100f - origin);
            var nativeLookAt = origin + yaw * (pose.LookAtCentimeters / 100f - origin);
            position = originalCharacterRoot.TransformPoint(
                reflectNativeX ? NativePointToUnity(nativePosition) : nativePosition);
            lookAt = originalCharacterRoot.TransformPoint(
                reflectNativeX ? NativePointToUnity(nativeLookAt) : nativeLookAt);
        }

        private static Vector3 NativePointToUnity(Vector3 point) =>
            new Vector3(-point.x, point.y, point.z);

        private void SetWorldPose(
            Vector3 position,
            Vector3 lookAt,
            float fieldOfView,
            Quaternion rotation)
        {
            worldCamera.orthographic = false;
            LovePlusCharacterFraming.Perspective(ref position, ref lookAt, rotation, ref fieldOfView);
            worldCamera.transform.SetPositionAndRotation(position, rotation);
            worldCamera.fieldOfView = fieldOfView;
            currentLookAtWorld = lookAt;
            hasCurrentLookAt = true;
        }

        private void SetViewportEffectOffset(Vector2 offset)
        {
            CurrentViewportEffectOffset = offset;
            ViewportEffectOffsetChanged?.Invoke(offset);
        }

        private static OriginalCameraPose OriginalPose(LovePlusCameraPresetData preset) =>
            new OriginalCameraPose
            {
                PositionCentimeters = ToOriginalCentimeters(preset.position_original_cm),
                LookAtCentimeters = ToOriginalCentimeters(preset.look_at_original_cm),
                YawTurnUnits = WrapTurnUnits(
                    OriginalDegreesToTurnUnits(preset.orientation_angle_a_degrees)),
                RollTurnUnits = WrapTurnUnits(
                    OriginalDegreesToTurnUnits(preset.orientation_angle_b_degrees)),
                // ARM VCVT at 0x0021d590 truncates this CDB scalar to s32 and
                // converts it back to f32 before the camera receives it.
                FieldOfViewDegrees = (int)preset.field_of_view_degrees
            };

        private static int ShortestTurnDelta(int start, int target)
        {
            var delta = target - start;
            if (delta > OriginalAngleTurnUnits / 2)
            {
                delta -= OriginalAngleTurnUnits;
            }
            else if (delta < -OriginalAngleTurnUnits / 2)
            {
                delta += OriginalAngleTurnUnits;
            }
            return delta;
        }

        private static int WrapTurnUnits(int value)
        {
            value %= OriginalAngleTurnUnits;
            return value < 0 ? value + OriginalAngleTurnUnits : value;
        }

        private void RequireInitialized()
        {
            if (database == null || worldCamera == null || originalCharacterRoot == null)
            {
                throw new InvalidOperationException("LovePlus camera controller is not initialized.");
            }
        }

        private static int ResolveNativeCameraOrientationRow(uint selector, int characterAxis)
        {
            // Verified from code.bin (0x001643cc -> 0x0021d494, 0x00166714, 0x0022ea9c):
            // Column 1 of the 0x00892A08 camera table (0/1/2) is 3DS hold orientation
            // [camera+0x241] (0 = vertical portrait, 1 = horizontal landscape,
            // 2 = opposite-hand portrait), not heroine identity (selectors already encode
            // tkn/kby/ang). For travel selectors 422..451 (notably 426..429, 436..439,
            // 446..449), only portrait row 0 was authored with the real yaw/framing while
            // rows 1/2 remained default yaw=0 stubs. Resolve row 0 for portrait travel
            // cameras while preserving existing lookup for 0..250 calibrated StoryFraming.
            return selector >= 422u && selector <= 451u ? 0 : characterAxis;
        }

        private static Vector3 ToOriginalCentimeters(float[] values) =>
            new Vector3(values[0], values[1], values[2]);
    }
}
