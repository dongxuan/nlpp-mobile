using System;
using System.Collections;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private Button storyPhotographyButton;
        private ScenarioRuntime storyCameraLastDialogueRuntime;
        private float storyCameraInterLineHoldUntil;
        private const float StoryOverlayInterLineHoldSeconds = 0.55f;
        private ScenarioRuntimeDriver storyPhotographyDriver;
        private ScenarioAsyncTicket storyPhotographyDialogue;
        private LovePlusPhotographySession storyPhotographyOwner;
        private Coroutine storyPhotographyTransition;
        private CanvasGroup storyPhotographyCanvas;
        private Button storyPhotographyShutter;
        private int storyPhotographyAlbumCount;
        private Image storyPhotographyFlash;
        private Coroutine storyPhotographyCapture;
        private GameObject storyPhotographyHiddenExit;
        private bool storyHardwarePressed;
        private float storyHardwareSeconds;
        private bool storyGyroAcquired;
        private IDisposable storyGyroLease;
        private Vector3? storyGyroGravityOrigin;
        private Vector3 storyGyroPreviousGravity;
        private bool storyGyroMovementObserved;
        private Vector3 storyPhotographyTilt;
        private float storyPhotographyHeading;
        private RectTransform storyCameraMovedExit;
        private Vector2 storyCameraExitOriginalPosition;
        private LovePlusPhotographySession storyCameraExitOwner;
        private readonly Vector3[] storyCameraExitCorners = new Vector3[4];
        private readonly Vector3[] storyCameraEntryCorners = new Vector3[4];

        private LovePlusPhotographySession ActiveStoryCamera => activePlayMode switch
        {
            DemoPlayMode.LoverDate => loverDateSession?.StoryCamera,
            DemoPlayMode.LoverTravel => loverTravelSession?.Photography,
            DemoPlayMode.CallingDate => callingDateSession?.Photography,
            _ => IsScheduledLoverScene ? scheduledInteraction?.Photography : null
        };

        private LovePlusPhotographySession ReadNativeGyroCamera(ScenarioRuntime runtime)
        {
            if(!ReferenceEquals(runtime,scenarioDriver?.Runtime))
                throw new InvalidOperationException("An old script cannot access the current gyro camera owner.");
            //The scene setup binds CameraUI before its VM begins. Queries only observe it.
            return ActiveStoryCamera;
        }

        internal bool IsScenarioBackdropOpenForOverlayIcons()
        {
            if (scenarioTopBarGroup != null &&
                (!scenarioTopBarGroup.isActiveAndEnabled || scenarioTopBarGroup.alpha <= 0.01f))
                return false;
            if (screenPresentation != null && screenPresentation.ShowsCostumeSkip)
                return false;
            if (backgroundPresentation != null &&
                (backgroundPresentation.IsBackgroundFading ||
                 backgroundPresentation.BackgroundFadeAmount > 0.01f ||
                 backgroundPresentation.Current?.Resource.background_id is 11104u or 11105u))
                return false;
            var camAsset = cameraPresentation?.CurrentAsset;
            if (!string.IsNullOrEmpty(camAsset) &&
                camAsset.IndexOf("fashion_start", StringComparison.Ordinal) >= 0)
                return false;
            return true;
        }

        private bool CanDisplayStoryPhotographyScene()
        {
            var runtime = scenarioDriver?.Runtime;
            var route = runtime?.CurrentScenarioObject?.route;
            var chromeVisible = !legacyKissHudHidden &&
                !(loverRenewalFeedback != null && loverRenewalFeedback.HasVisibleHud) &&
                IsScenarioBackdropOpenForOverlayIcons();
            return ordinaryTouchEntryTicket == null && ActiveStoryCamera?.CanOpenStoryView == true &&
                route != null && LovePlusOrdinaryInterruptRules.AllowsStoryCamera(route.Key) &&
                loverPhotography == null && !loverRenewalPaused && chromeVisible &&
                characterRoot != null && characterRoot.activeInHierarchy &&
                scenarioFashionSession?.HasVisiblePublishedAppearance == true && !scenarioFashionSession.IsAppearanceLoading &&
                eventSpritePresentation?.IsVisible != true && eventSpritePresentation?.IsLoading != true &&
                eventBackgroundSpritePresentation?.IsVisible != true &&
                scheduledPhotographView?.activeInHierarchy != true &&
                backgroundPresentation?.IsLoading != true &&
                !startupSequence.IsLoading && IsStoryPhotographyInputAvailable();
        }

        private bool CanOfferStoryPhotography(bool requireInput = true)
        {
            var runtime = scenarioDriver?.Runtime;
            return CanDisplayStoryPhotographyScene() &&
                runtime?.Status == ScenarioRuntimeStatus.Suspended && runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue &&
                dialogueRoot.activeInHierarchy && (!requireInput || dialogueAdvanceButton.interactable) &&
                !ReferenceEquals(runtime.PendingTicket, loverAllowanceNoticeTicket) &&
                !cameraPresentation.IsTransitioning;
        }

        private bool IsStoryPhotographyInputAvailable() =>
            !loverRenewalPaused && screenPresentation != null && !screenPresentation.IsFading &&
            screenPresentation.OverlayAlpha <= 0f && screenPresentation.AllowsStoryCamera &&
            LovePlusScreenTransition.ExistingForCanvas(canvas)?.IsRunning != true;

        private bool CanUseStoryShutter() => storyPhotographyCapture == null && storyPhotographyCanvas != null && storyPhotographyCanvas.blocksRaycasts &&
            IsStoryPhotographyInputAvailable();

        private bool CanUsePhotographyControls() => loverPhotography?.IsStoryView == true
            ? CanUseStoryShutter()
            : loverPhotography != null && CaptureLoverPhotographyValidity()() && loverPhotography.IsReady &&
                !loverPhotography.IsFinished && loverPhotographyDone != null &&
                loverPhotographyRoot?.activeInHierarchy == true &&
                (loverPhotographyFeedback == null || !loverPhotographyFeedback.Suspended);

        private void UpdateStoryPhotography()
        {
            var inputCamera = ActiveStoryCamera;
            inputCamera?.AdvanceNativeGyroIdle();
            var inputOwner=inputCamera?.NativeGyroOwner??UnityScenarioGyroInputSource.ExistingCameraUiOwner;
            UnityScenarioGyroInputSource.NativeState.ObservePresentation(inputOwner,inputOwner?.Mode);
            if (storyPhotographyDriver != null)
            {
                if (!OwnsStoryPhotographyDialogue())
                {
                    CloseStoryPhotography(false);
                    return;
                }
                if (storyPhotographyOwner.IsReady && storyPhotographyCapture == null)
                {
                    UpdateStoryPhotographyDirection();
                    RefreshStoryPhotographyHud();
                    UpdateStoryHardwareShutter();
                }
                return;
            }

            if (loverPhotography != null && !loverPhotography.IsStoryView && loverPhotography.IsReady &&
                loverPhotographyRoot?.activeInHierarchy == true)
            {
                RefreshStoryPhotographyHud();
                RefreshStoryPhotographyFilm(loverPhotography);
                UpdatePhotographyHardwareShutter(loverPhotography);
            }

            if (IsMyroomDebugTest && !IsCameraTest) return;
            var runtime = scenarioDriver?.Runtime;
            var canDisplayScene = CanDisplayStoryPhotographyScene();
            var onDialogue = CanOfferStoryPhotography(requireInput: false);
            var hasPhotographableDialogue = canDisplayScene &&
                runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue &&
                dialogueRoot != null && dialogueRoot.activeInHierarchy &&
                !ReferenceEquals(runtime.PendingTicket, loverAllowanceNoticeTicket);
            if (hasPhotographableDialogue)
            {
                storyCameraLastDialogueRuntime = runtime;
                storyCameraInterLineHoldUntil = Time.unscaledTime + StoryOverlayInterLineHoldSeconds;
            }
            else if (!canDisplayScene || dialogueRoot == null || !dialogueRoot.activeInHierarchy ||
                     !ReferenceEquals(runtime, storyCameraLastDialogueRuntime) ||
                     Time.unscaledTime > storyCameraInterLineHoldUntil)
            {
                storyCameraLastDialogueRuntime = null;
                storyCameraInterLineHoldUntil = 0f;
            }
            // Consecutive lines may briefly wait on TalkWindow fade-out (150ms), a short
            // timeWait, or helper sub-route dispatch while dialogueRoot stays active.
            // Hold the camera icon steady across brief inter-line transitions (<=0.55s),
            // but hide immediately on bgFadeOut/studio plates, fashion_start pans, choices,
            // 2D CGs, fades, or multi-second non-dialogue cutscenes.
            var visible = onDialogue || canDisplayScene && runtime != null &&
                dialogueRoot != null && dialogueRoot.activeInHierarchy &&
                ReferenceEquals(runtime, storyCameraLastDialogueRuntime) &&
                Time.unscaledTime <= storyCameraInterLineHoldUntil &&
                runtime.Status is ScenarioRuntimeStatus.Running or ScenarioRuntimeStatus.Suspended &&
                runtime.PendingTicket?.Kind != ScenarioTicketKind.Choice;
            if (visible && storyPhotographyButton == null)
            {
                storyPhotographyButton = CreateStoryCameraButton(dialogueRoot.transform.parent, "Story Photography Open", true,
                    "Open", "OpenPressed", "相机", OpenStoryPhotography);
                storyPhotographyButton.transform.SetSiblingIndex(dialogueRoot.transform.GetSiblingIndex() + 1);
            }
            if (storyPhotographyButton != null && storyPhotographyButton.gameObject.activeSelf != visible)
                storyPhotographyButton.gameObject.SetActive(visible);
            if (storyPhotographyButton != null)
                storyPhotographyButton.targetGraphic.raycastTarget = onDialogue && dialogueAdvanceButton.interactable &&
                    ordinaryTouchEntryTicket == null;
            if (IsCameraTest && onDialogue)
            {
                OpenStoryPhotography();
                return;
            }
            KeepStoryCameraExitReachable(visible);
        }

        // Preserve existing positions unless the actual visible camera overlaps
        // the exit. Borrow the mirrored side for this same photography owner;
        // keep it stable between dialogues and restore on scene/owner retirement.
        private void KeepStoryCameraExitReachable(bool cameraVisible)
        {
            var exitRoot = activePlayMode switch
            {
                DemoPlayMode.LoverDate => loverDateExit,
                DemoPlayMode.LoverTravel => loverTravelExit,
                DemoPlayMode.CallingDate => callingDateExit,
                _ => null
            };
            var exit = exitRoot?.GetComponentInChildren<Button>()?.transform.parent as RectTransform;
            var owner = ActiveStoryCamera;
            if (storyCameraMovedExit != null && ReferenceEquals(exit, storyCameraMovedExit) && ReferenceEquals(owner, storyCameraExitOwner))
                return;
            if (storyCameraMovedExit != null) storyCameraMovedExit.anchoredPosition = storyCameraExitOriginalPosition;
            storyCameraMovedExit = null; storyCameraExitOwner = null;
            if (!cameraVisible || exit == null || owner == null || storyPhotographyButton == null) return;
            exit.GetWorldCorners(storyCameraExitCorners);
            ((RectTransform)storyPhotographyButton.transform).GetWorldCorners(storyCameraEntryCorners);
            bool Overlap(Vector3[] a, Vector3[] b) => a[0].x < b[2].x && a[2].x > b[0].x &&
                a[0].y < b[2].y && a[2].y > b[0].y;
            if (!Overlap(storyCameraExitCorners, storyCameraEntryCorners)) return;
            storyCameraMovedExit = exit; storyCameraExitOwner = owner;
            storyCameraExitOriginalPosition = exit.anchoredPosition;
            exit.anchoredPosition = new Vector2(exit.anchoredPosition.x > 0 ? -exit.anchoredPosition.x :
                exit.anchoredPosition.x - exit.rect.width - 8, exit.anchoredPosition.y);
        }

        private Button CreateStoryCameraButton(Transform parent, string name, bool right, string asset, string pressedAsset, string label, Action click, string disabledAsset = null)
            => LovePlusStoryCameraButton.Create(parent, uiFont, name, right, asset, pressedAsset, label, click,
                disabledAsset, ScenarioTopBarHeight);

        private bool OwnsStoryPhotographyDialogue() =>
            storyPhotographyDriver != null && ReferenceEquals(storyPhotographyDriver, scenarioDriver) &&
            ReferenceEquals(storyPhotographyDialogue, scenarioDriver.Runtime.PendingTicket) &&
            scenarioDriver.Runtime.Status == ScenarioRuntimeStatus.Suspended;

        private void OpenStoryPhotography()
        {
            if (!CanOfferStoryPhotography()) return;
            ClearStoryPhotographyThumbnail();
            var owner = ActiveStoryCamera;
            try
            {
                owner.OpenStoryView(scenarioFashionSession.SelectedGirl);
                storyPhotographyOwner = owner;
                storyPhotographyDriver = scenarioDriver;
                storyPhotographyDialogue = scenarioDriver.Runtime.PendingTicket;
                storyPhotographyAlbumCount = PhotoAlbum.CountEntries();
                owner.StorageUnavailable = storyPhotographyAlbumCount >= 200;
                PrepareLoverPhotography(owner);
                storyPhotographyButton.gameObject.SetActive(false);
                dialoguePresenter.SetScenarioPaused(true);
                scenarioPresentation.SetVoiceSequencePaused(true);
                ordinaryDialogueInput?.SetPaused(true);
                storyPhotographyDriver.SetPaused(true);
                dialogueRoot.SetActive(false);
                var activityExit = activePlayMode switch
                {
                    DemoPlayMode.LoverDate => loverDateExit,
                    DemoPlayMode.LoverTravel => loverTravelExit,
                    DemoPlayMode.CallingDate => callingDateExit,
                    _ => null
                };
                if (activityExit != null && activityExit.activeSelf)
                {
                    storyPhotographyHiddenExit = activityExit;
                    activityExit.SetActive(false);
                }
                loverPhotographyDone = RequestCloseStoryPhotography;
                loverPhotographyRoot.SetActive(true);
                storyPhotographyTransition = StartCoroutine(PrepareStoryPhotography(owner));
            }
            catch (Exception error)
            {
                FailStoryPhotography(error);
            }
        }

        private IEnumerator PrepareStoryPhotography(LovePlusPhotographySession owner)
        {
            // Wait for the existing camera/renderer readiness path without
            // replacing the original dialogue ticket with a photography ticket.
            yield return null;
            while (OwnsStoryPhotographyDialogue())
            {
                bool prepared;
                try
                {
                    prepared = TryPrepareLoverPhotographyPresentation(owner);
                    if (prepared)
                    {
                        ConfigureStoryViewControls(owner);
                        storyPhotographyCanvas = loverPhotographyRoot.AddComponent<CanvasGroup>();
                        storyPhotographyCanvas.alpha = 1f;
                        storyPhotographyCanvas.blocksRaycasts = true;
                        storyPhotographyShutter.interactable = true;
                        audioPresentation?.PlayFrameSynchronizedEffect(0x0100031a);
                    }
                }
                catch (Exception error)
                {
                    storyPhotographyTransition = null;
                    FailStoryPhotography(error);
                    yield break;
                }
                if (prepared)
                {
                    storyPhotographyTransition = null;
                    yield break;
                }
                yield return null;
            }
            storyPhotographyTransition = null;
        }

        private void RequestCloseStoryPhotography()
        {
            //GlobalCamera+40 masks user Return, including Escape and the
            //long-shutter shortcut. Programmatic/scene retirement uses Close.
            if (storyPhotographyOwner?.ExitControlRestricted == true) return;
            if (storyPhotographyCapture != null) return;
            if (FinishMyroomDebugTest()) return;
            if (storyPhotographyCanvas != null)
                audioPresentation?.PlayFrameSynchronizedEffect(0x0100031b);
            CloseStoryPhotography(true);
        }

        private void ConfigureStoryViewControls(LovePlusPhotographySession owner)
        {
            ConfigureStoryPhotographyHud(owner);

            if (SystemInfo.supportsGyroscope)
            {
                storyGyroLease ??= UnityScenarioGyroInputSource.AcquireHardware();
                storyGyroAcquired = true;
            }
        }

        private void PlayStoryPhotographyShutterFeedback()
        {
            audioPresentation?.PlayFrameSynchronizedEffect(0x010005f4);
            if (storyPhotographyFlash != null)
            {
                storyPhotographyFlash.CrossFadeAlpha(.85f, 0, true);
                storyPhotographyFlash.CrossFadeAlpha(0, .16f, true);
            }
        }

        private void UpdateStoryHardwareShutter() => UpdatePhotographyHardwareShutter(storyPhotographyOwner);

        private void UpdatePhotographyHardwareShutter(LovePlusPhotographySession owner)
        {
            var held = Input.GetKey(KeyCode.R) || Input.GetKey(KeyCode.JoystickButton5);
            if (!ReferenceEquals(owner, loverPhotography) || !CanUsePhotographyControls())
            {
                storyHardwarePressed = false;
                storyHardwareSeconds = 0;
                return;
            }
            if (held)
            {
                if (Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.JoystickButton5)) storyHardwarePressed = true;
                storyHardwareSeconds += (int)(Time.unscaledDeltaTime * 1000) * .001f;
                if (LovePlusPhotographySession.IsLongShutterHold(storyHardwareSeconds)) FinishLoverPhotography();
                return;
            }
            var shoot = storyHardwarePressed && LovePlusPhotographySession.IsShortShutterRelease(storyHardwareSeconds);
            storyHardwarePressed = false;
            storyHardwareSeconds = 0;
            if (shoot) CaptureLoverPhotograph();
        }

        private void BeginStoryShutter(LovePlusPhotographySession owner)
        {
            if (!CanUseStoryShutter()) return;
            owner.AcceptPhotographyShutter();
            if (owner.Remaining == 0 || owner.StorageUnavailable && !owner.HasEventPhotographView)
            {
                loverPhotographyStatus.text = "当前无法继续拍摄。";
                audioPresentation?.PlayFrameSynchronizedEffect(0x0100031d);
                return;
            }
            storyPhotographyCanvas.interactable = false;
            storyPhotographyCapture = StartCoroutine(CommitStoryShutter(owner));
        }

        private IEnumerator CommitStoryShutter(LovePlusPhotographySession owner)
        {
            yield return null;
            if (owner.PrepareMatchedStoryFrame) yield return null;
            if (!OwnsStoryPhotographyDialogue()) yield break;
            byte[] rawPixels;
            GraphicsFormat rawFormat;
            bool alphaAlreadyOpaque;
            Texture2D thumbnailTexture = null;
            int width, height;
            int? location;
            bool eventPhoto;
            try
            {
                rawPixels = CaptureLoverPhotographRaw(out width, out height, out rawFormat,
                    retainPreviewTexture: true, out thumbnailTexture,
                    deferOpaqueAlphaFixup: true, out alphaAlreadyOpaque);
                if (!OwnsStoryPhotographyDialogue())
                {
                    if (thumbnailTexture != null) Destroy(thumbnailTexture);
                    yield break;
                }
                eventPhoto = owner.HasEventPhotographView;
                location = eventPhoto ? null : owner.ReserveStoryPhotograph();
            }
            catch (Exception error)
            {
                if (thumbnailTexture != null) Destroy(thumbnailTexture);
                storyPhotographyCapture = null;
                FailStoryPhotography(error);
                yield break;
            }
            if (!eventPhoto) RefreshStoryPhotographyFilm(owner);
            PlayStoryPhotographyShutterFeedback();
            ShowStoryPhotographyThumbnail(thumbnailTexture);
            if (eventPhoto)
            {
                var encodeTask = Task.Run(() =>
                    EncodeCapturedPhotographPng(rawPixels, rawFormat, width, height, alphaAlreadyOpaque));
                var eventFlashStarted = Time.realtimeSinceStartupAsDouble;
                while (!encodeTask.IsCompleted) yield return null;
                if (!OwnsStoryPhotographyDialogue()) yield break;
                if (encodeTask.IsFaulted)
                {
                    storyPhotographyCapture = null;
                    FailStoryPhotography(encodeTask.Exception?.GetBaseException() ?? encodeTask.Exception);
                    yield break;
                }
                owner.CaptureEventPhotograph(encodeTask.Result);
                RefreshStoryPhotographyFilm(owner);
                var remainingWait = .5 - (Time.realtimeSinceStartupAsDouble - eventFlashStarted);
                if (remainingWait > 0) yield return new WaitForSecondsRealtime((float)remainingWait);
                if (!OwnsStoryPhotographyDialogue()) yield break;
                storyPhotographyCapture = null;
                CloseStoryPhotography(true);
                yield break;
            }
            // Start PNG encoding and atomic album write off-thread immediately while the flash plays.
            var flashStarted = Time.realtimeSinceStartupAsDouble;
            var album = PhotoAlbum;
            var clock = LoverLocalNow;
            var girl = owner.Girl;
            var filter = owner.CapturedFilterItem;
            var save = album.EnqueueSave(
                () => EncodeCapturedPhotographPng(rawPixels, rawFormat, width, height, alphaAlreadyOpaque),
                clock, girl, width, height, "original-story-camera", filter, location);
            while (!save.IsCompleted) yield return null;
            var remainingFlash = .18 - (Time.realtimeSinceStartupAsDouble - flashStarted);
            if (remainingFlash > 0) yield return new WaitForSecondsRealtime((float)remainingFlash);
            if (!OwnsStoryPhotographyDialogue()) yield break;
            if (!save.IsFaulted && !save.IsCanceled)
            {
                owner.CompleteStoryPhotograph();
                owner.StorageUnavailable = ++storyPhotographyAlbumCount >= 200;
                RefreshStoryPhotographyFilm(owner);
                loverPhotographyStatus.text = "照片已保存。";
            }
            else
            {
                ClearStoryPhotographyThumbnail();
                var saveError = save.Exception?.GetBaseException().Message ?? "存储失败";
                loverPhotographyStatus.text = "拍摄未完成：" + saveError;
            }
            storyPhotographyCapture = null;
            storyPhotographyCanvas.interactable = true;
        }

        private void UpdateStoryPhotographyDirection()
        {
            if (storyGyroAcquired)
                ApplyStoryPhotographyDirection(Input.gyro.gravity, Input.gyro.rotationRateUnbiased, Time.unscaledDeltaTime);
        }

        private void ApplyStoryPhotographyDirection(Vector3 gravity, Vector3 angularRate, float elapsed)
        {
            if (gravity.sqrMagnitude <= .0001f || elapsed <= 0) return;
            // Relative gravity preserves the opening pose without introducing
            // compass heading drift when the phone returns to that inclination.
            gravity.z = -gravity.z;
            gravity.Normalize();
            if (!storyGyroGravityOrigin.HasValue)
            {
                storyGyroGravityOrigin = storyGyroPreviousGravity = gravity;
                storyFocusGravityAnchor = gravity;
                return;
            }

            var tilt = StoryGravityDegrees(gravity, storyGyroGravityOrigin.Value);
            if (tilt.sqrMagnitude < .09f) tilt = Vector3.zero;
            if (!storyGyroMovementObserved && tilt.sqrMagnitude >= 9f)
            {
                storyGyroMovementObserved = true;
                Debug.Log("LOVEPLUS_STORY_CAMERA_GYROSCOPE: relative tilt applied");
            }
            var verticalFov = worldCamera.fieldOfView;
            var horizontalFov = Camera.VerticalToHorizontalFieldOfView(verticalFov, worldCamera.aspect);
            var pitchLimit = Mathf.Min(2.2f, verticalFov * .065f);
            var yawLimit = Mathf.Min(3.2f, horizontalFov * .12f);
            // Gravity cannot see turns around its own axis. An upright phone
            // gets a brief horizontal response from the gyro without retaining
            // absolute heading or introducing roll when it rests on a desk.
            var upright = Mathf.InverseLerp(.55f, .9f, Mathf.Abs(gravity.y));
            var rate = new Vector3(angularRate.x, angularRate.y, -angularRate.z);
            var headingRate = Vector3.Dot(rate, gravity) * gravity.y * upright;
            storyPhotographyHeading = Mathf.Clamp(storyPhotographyHeading * Mathf.Exp(-3f * elapsed) +
                headingRate * Mathf.Rad2Deg * .16f * elapsed, -yawLimit, yawLimit);
            if (Mathf.Abs(storyPhotographyHeading) < .01f) storyPhotographyHeading = 0;
            var target = new Vector3(Mathf.Clamp(tilt.x * .095f, -pitchLimit, pitchLimit),
                Mathf.Clamp(tilt.y * .19f + storyPhotographyHeading, -yawLimit, yawLimit),
                Mathf.Clamp(tilt.z * .10f, -1.5f, 1.5f));
            storyPhotographyTilt = Vector3.Lerp(storyPhotographyTilt, target, 1f - Mathf.Exp(-13f * elapsed));
            if ((storyPhotographyTilt - target).sqrMagnitude < .0001f) storyPhotographyTilt = target;
            var direction = Quaternion.Euler(storyPhotographyTilt);
            cameraPresentation.SetStoryPhotographyRotation(direction);
            backgroundPresentation.SetStoryPhotographyBackdrop(direction);

            var gravityStep = Vector3.Angle(storyGyroPreviousGravity, gravity);
            var moving = gravityStep >= Mathf.Max(.38f, 16f * elapsed) || angularRate.sqrMagnitude >= .04f;
            UpdateStoryPhotographyFocus(gravity, angularRate, moving, elapsed);
            storyGyroPreviousGravity = gravity;
        }

        private static Vector3 StoryGravityDegrees(Vector3 gravity, Vector3 reference)
        {
            Quaternion.FromToRotation(gravity, reference).ToAngleAxis(out var angle, out var axis);
            return axis * Mathf.DeltaAngle(0, angle);
        }

        private void FailStoryPhotography(Exception error)
        {
            Debug.LogWarning("LOVEPLUS_STORY_PHOTOGRAPHY_FAILED: " + error.Message);
            if (FinishMyroomDebugTest(error.Message)) return;
            CloseStoryPhotography(true);
        }

        private void CloseStoryPhotography(bool restoreDialogue)
        {
            var driver = storyPhotographyDriver;
            var restore = restoreDialogue && OwnsStoryPhotographyDialogue();
            var owner = storyPhotographyOwner;
            if (!restore) ClearStoryPhotographyThumbnail();
            storyPhotographyDriver = null;
            storyPhotographyDialogue = null;
            storyPhotographyOwner = null;
            if (storyPhotographyTransition != null)
            {
                StopCoroutine(storyPhotographyTransition);
                storyPhotographyTransition = null;
            }
            storyPhotographyCanvas = null;
            if (restore && storyPhotographyHiddenExit != null) storyPhotographyHiddenExit.SetActive(true);
            storyPhotographyHiddenExit = null;
            if (storyPhotographyCapture != null)
            {
                StopCoroutine(storyPhotographyCapture);
                storyPhotographyCapture = null;
            }
            storyHardwarePressed = false;
            storyHardwareSeconds = 0;
            storyPhotographyShutter = null;
            storyPhotographyFlash = null;
            storyGyroLease?.Dispose(); storyGyroLease = null;
            storyGyroAcquired = false;
            storyGyroGravityOrigin = null;
            storyGyroMovementObserved = false;
            storyPhotographyTilt = Vector3.zero;
            storyPhotographyHeading = 0;
            ClearStoryPhotographyHud();
            if (owner != null)
            {
                owner.CloseStoryView();
                if (ReferenceEquals(loverPhotography, owner)) StopLoverPhotography();
                if (cameraPresentation != null) cameraPresentation.SetStoryPhotographyRotation(Quaternion.identity);
                backgroundPresentation?.SetStoryPhotographyBackdrop(Quaternion.identity);
            }
            if (driver != null && ReferenceEquals(driver, scenarioDriver))
            {
                dialoguePresenter.SetScenarioPaused(false);
                scenarioPresentation.SetVoiceSequencePaused(loverRenewalPaused);
                ordinaryDialogueInput?.SetPaused(loverRenewalPaused);
                driver.SetPaused(false);
                if (restore) dialogueRoot.SetActive(true);
            }
        }

        private void RetireStoryPhotography()
        {
            storyCameraLastDialogueRuntime = null;
            CloseStoryPhotography(false);
            if (storyPhotographyButton != null)
            {
                storyPhotographyButton.gameObject.SetActive(false);
                Destroy(storyPhotographyButton.gameObject);
                storyPhotographyButton = null;
            }
        }
    }
}
