using System;
using System.Collections;
using System.Threading.Tasks;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private UnityRenewalSkinshipInput loverRenewalInput;
        private LovePlusRenewalCollisionResolver loverRenewalCollision;
        private Transform loverRenewalCollisionRoot;
        private int loverRenewalCollisionGirl = -1;
        private LovePlusLoverSkinshipHost loverRenewalHost;
        private ScenarioRuntime loverRenewalParent;
        private ScenarioRuntimeDriver loverRenewalVoiceDriver;
        private LovePlusRenewalPersonEyes loverRenewalEyes = new LovePlusRenewalPersonEyes();
        private LovePlusRenewalVoiceCatalog loverRenewalVoices;
        private LovePlusRenewalTouchOwner loverRenewalTouch;
        private LovePlusRenewalTutorialRomanticSession loverRenewalRomantic;
        private LovePlusRenewalTutorialKissSession loverRenewalKiss;
        private string loverRenewalInputOwner;
        private int loverRenewalGeneration;
        private bool loverRenewalVoiceLoading;
        private bool loverRenewalPaused;
        private uint? loverRenewalPendingResult;
        private Text loverRenewalSubtitle;
        private LovePlusRenewalFeedbackUi loverRenewalFeedback;
        private LovePlusRenewalTutorialUi loverRenewalTutorialUi;
        private ScenarioObjectIr loverRenewalKissScene;
        private LovePlusNativeHeadManm loverRenewalKissHeadMaterial;
        private uint? loverRenewalPracticeCamera;
        private static readonly uint[] RenewalKissCameras = { 17, 102, 184, 18, 103, 185, 63, 146, 230 };

        private void ShowLoverRenewalFeedback()
        {
            if (loverRenewalFeedback == null)
            {
                var root = new GameObject("Original renewal feedback", typeof(RectTransform));
                root.transform.SetParent(safeAreaRoot, false);
                loverRenewalFeedback = root.AddComponent<LovePlusRenewalFeedbackUi>();
                loverRenewalFeedback.Initialize(loverRenewalVoices, PlayLoverRenewalSound);
            }
            loverRenewalFeedback.gameObject.SetActive(loverRenewalHost.NativeFeedbackVisible != false);
            if (loverRenewalHost.NativeFeedbackVisible == false)
            {
                RefreshSkinshipHudChromeVisibility();
                return;
            }
            if (loverRenewalTutorialUi != null) loverRenewalTutorialUi.transform.SetAsLastSibling();
            loverRenewalFeedback.Present(loverRenewalHost.PersonEyes, loverRenewalEyes.EnvironmentClass,
                loverRenewalTouch, loverRenewalRomantic, loverRenewalKiss);
            RefreshSkinshipHudChromeVisibility();
        }

        // Call after attaching the transaction's host to the parent runtime and
        // before starting p091. Subscenes never create another persistent event.
        private void BindLoverRenewalSkinship(ScenarioRuntime runtime, LovePlusLoverSkinshipHost host)
        {
            DisposeLoverRenewalSkinship();
            loverRenewalParent = runtime ?? throw new ArgumentNullException(nameof(runtime));
            loverRenewalHost = host ?? throw new ArgumentNullException(nameof(host));
            runtime.LoverSkinshipHost = host;
            host.NativeFeedbackVisibilityChanged += OnNativeRenewalFeedbackVisibility;
            host.NativeHeartBowlVisibilityChanged += OnNativeRenewalHeartBowlVisibility;
            if (loverRenewalVoices == null)
                loverRenewalVoices = new LovePlusRenewalVoiceCatalog(LovePlusRenewalVoiceCatalog.OriginalInitialRandomState);
            host.ConfigureRenewalPresentation(BeginLoverRenewalStage);
            host.ResultReady += ResumeLoverRenewalParent;
            host.TutorialChanged += OnLoverRenewalTutorialChanged;
            host.InterruptChanged += OnLoverRenewalInterruptChanged;
            host.ShortKissModelResetRequested += EndRenewalKissModelPresentation;
            PublishProcessRenewalEyes(host);
        }

        private bool renewalKissModelActive;

        private bool InCameraInteraction()
        {
            var runtime = scenarioDriver?.Runtime;
            return legacyKissHudHidden || GetRegisteredLegacySkinship(runtime)?.Active == true ||
                (loverRenewalHost != null && (loverRenewalInputOwner != null || renewalKissModelActive ||
                    renewalInterludeCommand != 0 ||
                    (loverRenewalHost.ProgressRequested && loverRenewalHost.NativeResult == 0)));
        }

        private bool cameraGestureHeld;

        private void UpdateCameraGesture()
        {
            bool held = UnityRenewalSkinshipInput.ThreeFingersHeld();
            if (held == cameraGestureHeld) return;
            cameraGestureHeld = held;
            if (!held || gameSettings == null) return;
#if UNITY_ANDROID || UNITY_EDITOR
            // The preview owns its pending switches until the player leaves it.
            if (settingsOverlay != null && settingsOverlay.HandlePreviewCameraGesture()) return;
#endif
            if (gameSettings.ResetCameraByGesture()) LovePlusGameSettingsStore.Save(gameSettings);
        }

        private void RefreshCharacterFraming()
        {
            if (gameSettings == null) return;
            if (LovePlusCharacterFraming.Configure(gameSettings,
                gameSettings.OriginalCameraForInteraction && InCameraInteraction()) &&
                worldCamera != null && !worldCamera.orthographic)
                cameraPresentation?.RefreshViewport();
        }

        private void BeginRenewalKissModelPresentation()
        {
            renewalKissModelActive = true;
            if (IsExternalFashionSurfaceActive())
                scenarioFashionSession.BeginRenewalKissPresentation(loverRenewalHost.ShortKiss.Enabled);
            else
            {
                var gaze = characterPresentation.GazeState;
                if (loverRenewalHost.ShortKiss.Enabled) gaze.FaceColor.LockStrength(1f, 1000f);
                gaze.SetFaceChannelMask(1);
                gaze.SetIdleAllowed(false);
            }
        }

        private void EndRenewalKissModelPresentation()
        {
            renewalKissModelActive = false;
            if (loverRenewalKissHeadMaterial != null)
                loverRenewalKissHeadMaterial.SetKissPlaybackOverride(null);
            loverRenewalKissHeadMaterial = null;
            if (IsExternalFashionSurfaceActive())
            {
                scenarioFashionSession.SetKissHeadMaterialOverride(null);
                scenarioFashionSession.EndRenewalKissPresentation();
            }
            else if (characterPresentation != null)
            {
                characterPresentation.GazeState.SetFaceChannelMask(0);
                characterPresentation.GazeState.SetIdleAllowed(true);
            }
        }

        private void UpdateRenewalKissHeadMaterial()
        {
            var overrideEnabled = loverRenewalKiss.Cue != 3;
            if (IsExternalFashionSurfaceActive())
            {
                if (loverRenewalKissHeadMaterial != null)
                {
                    loverRenewalKissHeadMaterial.SetKissPlaybackOverride(null);
                    loverRenewalKissHeadMaterial = null;
                }
                scenarioFashionSession.SetKissHeadMaterialOverride(overrideEnabled);
                return;
            }
            var material = characterPresentation.HeadMaterialAnimation;
            if (loverRenewalKissHeadMaterial != material && loverRenewalKissHeadMaterial != null)
                loverRenewalKissHeadMaterial.SetKissPlaybackOverride(null);
            loverRenewalKissHeadMaterial = material;
            if (material != null) material.SetKissPlaybackOverride(overrideEnabled);
        }

        private void HoldRenewalShortKissModelPresentation()
        {
            if (IsExternalFashionSurfaceActive()) scenarioFashionSession.HoldRenewalShortKissPresentation();
            else
            {
                var gaze = characterPresentation.GazeState;
                gaze.SetIdleAllowed(false);
                gaze.SetFaceChannelMask(15);
                gaze.Blink.SetPair(6);
            }
            scenarioPresentation.PlayMotionCommand(502, false, new uint[] { 0, 1000, 502 });
        }

        private void OnLoverRenewalTutorialChanged(bool enabled)
        {
            if (loverRenewalTutorialUi != null) Destroy(loverRenewalTutorialUi.gameObject);
            loverRenewalTutorialUi = null;
            if (!enabled) return;
            loverRenewalEyes.SelectTutorial();
            var root = new GameObject("Original renewal tutorial arrows", typeof(RectTransform));
            root.transform.SetParent(safeAreaRoot != null ? safeAreaRoot : canvas.transform, false);
            loverRenewalTutorialUi = root.AddComponent<LovePlusRenewalTutorialUi>();
            loverRenewalTutorialUi.Presented += OnLoverRenewalTutorialArrow;
            loverRenewalTutorialUi.Initialize(loverRenewalHost.TutorialUi, canvas, ResolveRenewalTutorialTargetBounds);
            loverRenewalTutorialUi.Paused = loverRenewalPaused;
        }

        private Rect? ResolveRenewalTutorialTargetBounds(int group)
        {
            var uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (group == 1)
            {
                if (loverRenewalFeedback != null && loverRenewalFeedback.TryGetPersonEyesScreenBounds(uiCamera, out var eyesBounds))
                    return eyesBounds;
                return ScenarioInteractionHintEyesBounds();
            }
            if (group == 0)
            {
                var hintImage = scenarioTouchHint != null && scenarioTouchHint.IsSkinshipVisible
                    ? scenarioTouchHint.SkinshipImage
                    : scenarioTouchHint != null && scenarioTouchHint.IsVisible ? scenarioTouchHint.HandshakeImage : null;
                if (hintImage != null && hintImage.gameObject.activeInHierarchy)
                {
                    var corners = new Vector3[4];
                    hintImage.rectTransform.GetWorldCorners(corners);
                    var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                    var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                    for (var i = 0; i < corners.Length; i++)
                    {
                        var point = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[i]);
                        min = Vector2.Min(min, point);
                        max = Vector2.Max(max, point);
                    }
                    return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                }
                if (loverRenewalFeedback != null && loverRenewalFeedback.TryGetPersonEyesScreenBounds(uiCamera, out var fallbackEyes))
                    return fallbackEyes;
            }
            return null;
        }

        private void OnLoverRenewalTutorialArrow(int group, bool visible)
        {
            if (group != 1) return;
            // The completed touch phase normally hides portrait feedback.
            // Keep the attention gauge visible while p091 explains it, so the
            // original group1 arrow points at the actual on-screen gauge.
            if (visible)
            {
                ShowLoverRenewalFeedback();
                loverRenewalFeedback?.ShowTutorialAttentionHud(loverRenewalHost.PersonEyes, loverRenewalEyes.EnvironmentClass);
                if (loverRenewalTutorialUi != null) loverRenewalTutorialUi.transform.SetAsLastSibling();
            }
            else if (loverRenewalInputOwner == null && loverRenewalFeedback != null)
            {
                loverRenewalFeedback.gameObject.SetActive(false);
            }
            RefreshSkinshipHudChromeVisibility();
        }

        private void OnNativeRenewalFeedbackVisibility(bool visible)
        {
            loverRenewalFeedback?.ResetStage();
            if (visible) ShowLoverRenewalFeedback();
            else if (loverRenewalFeedback != null)
            {
                loverRenewalFeedback.gameObject.SetActive(false);
            }
            RefreshSkinshipHudChromeVisibility();
        }

        private void OnNativeRenewalHeartBowlVisibility(bool visible)
        {
            ShowLoverRenewalFeedback();
            loverRenewalFeedback.SetNativeHeartBowlVisible(visible);
            RefreshSkinshipHudChromeVisibility();
        }

        private void OnLoverRenewalInterruptChanged(bool enabled)
        {
            if (!loverRenewalHost.Tutorial)
            {
                SetOrdinaryDialogueInput(enabled);
                return;
            }
            if (!enabled)
            {
                if (loverRenewalInputOwner == null)
                {
                    loverRenewalInput?.End();
                    ClearLoverRenewalCollisionResolver();
                }
                if (loverRenewalInputOwner == null && loverRenewalFeedback != null)
                    loverRenewalFeedback.gameObject.SetActive(false);
                return;
            }
            EnsureLoverRenewalCollisionResolver(requireImmediate: true);
            if (loverRenewalInput == null) loverRenewalInput = gameObject.AddComponent<UnityRenewalSkinshipInput>();
            ShowLoverRenewalFeedback();
            loverRenewalInput.Begin(position => ResolveLoverRenewalCollisionRegion(position,
                LovePlusRenewalSkinshipStage.Touch), _ =>
            {
                try
                {
                    if (loverRenewalPaused) return;
                    EnsureLoverRenewalCollisionResolver();
                    loverRenewalHost.PersonEyes = loverRenewalEyes.Read(Time.realtimeSinceStartupAsDouble);
                    loverRenewalFeedback.Present(loverRenewalHost.PersonEyes, loverRenewalEyes.EnvironmentClass, null, null, null);
                    var ticket = loverRenewalParent.PendingTicket;
                    if (loverRenewalHost.TryAcceptTutorialInterrupt(loverRenewalInput.Pressed, loverRenewalInput.Region,
                        ticket?.Kind == ScenarioTicketKind.Dialogue, loverRenewalCollision != null))
                        scenarioDriver.ResumePending(0);
                }
                catch (Exception exception) { FailLoverRenewal(exception); }
            }, () => FailLoverRenewal(new OperationCanceledException("Tutorial interruption pointer was cancelled.")));
            loverRenewalInput.SetPaused(loverRenewalPaused);
        }

        private void ClearLoverRenewalCollisionResolver()
        {
            loverRenewalCollision = null;
            loverRenewalCollisionRoot = null;
            loverRenewalCollisionGirl = -1;
        }

        private LovePlusRenewalCollisionResolver EnsureLoverRenewalCollisionResolver(bool requireImmediate = false)
        {
            if (loverRenewalHost == null || worldCamera == null || originalCharacterCoordinateRoot == null)
            {
                ClearLoverRenewalCollisionResolver();
                if (requireImmediate)
                    throw new InvalidOperationException("Renewal requires the active heroine and camera.");
                return null;
            }
            var external = IsExternalFashionSurfaceActive();
            var visual = external ? scenarioFashionSession.ActiveVisual : characterAvatar?.ActiveVisual;
            if (visual == null)
            {
                ClearLoverRenewalCollisionResolver();
                if (requireImmediate)
                    throw new InvalidOperationException("Renewal requires the active heroine and camera.");
                return null;
            }
            var root = visual.transform;
            var girl = loverRenewalHost.GirlId;
            if (loverRenewalCollision == null ||
                loverRenewalCollisionRoot != root ||
                loverRenewalCollisionGirl != girl ||
                !loverRenewalCollision.IsSkeletonAlive)
            {
                if (!requireImmediate)
                {
                    var identity = root.GetComponent<LovePlusModelIdentity>();
                    if (identity == null || identity.BoneIds == null)
                    {
                        ClearLoverRenewalCollisionResolver();
                        return null;
                    }
                }
                loverRenewalCollision = new LovePlusRenewalCollisionResolver(root, originalCharacterCoordinateRoot, girl);
                loverRenewalCollisionRoot = root;
                loverRenewalCollisionGirl = girl;
            }
            return loverRenewalCollision;
        }

        private byte ResolveLoverRenewalCollisionRegion(Vector2 position, LovePlusRenewalSkinshipStage stage)
        {
            var resolver = EnsureLoverRenewalCollisionResolver();
            return resolver == null || worldCamera == null
                ? (byte)0
                : resolver.Resolve(worldCamera.ScreenPointToRay(position), stage);
        }

        private void ScheduleNativeKissProgress(LovePlusRenewalSkinshipRequest request)
        {
            if (loverRenewalInputOwner != null) RetireRenewalStageInput();
            if (renewalInterludeCommand != 0)
            {
                renewalInterludeRevision++;
                renewalInterludeCommand = 0;
            }
            StartCoroutine(BeginNativeKissWhenReady(request, loverRenewalHost, loverRenewalGeneration));
        }

        private void RetireRenewalStageInput()
        {
            loverRenewalKiss?.CancelContact();
            if (loverRenewalKiss != null) EndRenewalKissModelPresentation();
            loverRenewalInput?.End();
            loverRenewalInputOwner = null;
            loverRenewalPendingResult = null;
            ClearLoverRenewalCollisionResolver();
        }

        private int PrepareNativeRenewalTouch() => loverRenewalHost.PrepareNativeTouch(scriptGlobalInputs);

        private IEnumerator BeginNativeKissWhenReady(LovePlusRenewalSkinshipRequest request,
            LovePlusLoverSkinshipHost host, int generation)
        {
            while (generation == loverRenewalGeneration && host.OwnsProgress(request.Id))
            {
                yield return null;
                if (generation != loverRenewalGeneration || !host.OwnsProgress(request.Id)) yield break;
                var external = IsExternalFashionSurfaceActive();
                var visual = external ? scenarioFashionSession.ActiveVisual : characterAvatar?.ActiveVisual;
                if (loverRenewalPaused || visual == null || (external && scenarioFashionSession.IsAppearanceLoading) || worldCamera == null) continue;
                try { BeginLoverRenewalStage(request); }
                catch (Exception error) { FailLoverRenewal(error); }
                yield break;
            }
        }

        private void BeginLoverRenewalStage(LovePlusRenewalSkinshipRequest request)
        {
            //A real new stage takes over the same graphics with its own entry
            //acts. Retire the tutorial-only display override without a sound.
            loverRenewalFeedback?.ReleaseNativeHeartBowlVisibility();
            ordinaryDialogueInput?.End();
            var tutorial = loverRenewalHost.Tutorial;
            var ordinary = tutorial ? null : loverRenewalHost.CaptureOrdinaryContext();
            if (!tutorial && request.Stage == LovePlusRenewalSkinshipStage.Touch)
            {
                loverRenewalEyes.SelectOrdinary(ordinary.PersonEyeLevel, loverRenewalVoices);
                loverRenewalHost.CaptureOrdinaryEnvironment(loverRenewalEyes.EnvironmentClass);
            }
            if (loverRenewalInputOwner != null) throw new InvalidOperationException("Another interaction owns the pointer.");
            var girl = loverRenewalHost.GirlId;
            var character = loverRenewalHost.CharacterType;
            var contexts = new[] { 3, -1, 2, 1, 3, 2, -1, 1, 3, 2, 1, -1 };
            loverRenewalTouch = null;
            loverRenewalRomantic = null;
            loverRenewalKiss = null;
            loverRenewalPendingResult = null;
            EnsureLoverRenewalCollisionResolver(requireImmediate: true);
            loverRenewalInputOwner = request.Id;
            loverRenewalHost.EnterProgress(request.Id);
            Action accepted = () => loverRenewalHost.RecordAcceptedInput(request.Id);
            Action<uint> finished = result => loverRenewalPendingResult = result;
            switch (request.Stage)
            {
                case LovePlusRenewalSkinshipStage.Touch:
                    loverRenewalFeedback?.ClearNativeTransition();
                    StopRenewalRomanticHeartbeat();
                    if (myroomDebugInteraction.HasValue)
                    {
                        if (loverRenewalPracticeCamera.HasValue)
                            cameraPresentation.MoveCamera(loverRenewalPracticeCamera.Value, 0);
                        else loverRenewalPracticeCamera = cameraPresentation.CurrentSelector;
                    }
                    loverRenewalTouch = loverRenewalHost.CreateTouchOwner(loverRenewalVoices, ordinary?.ConditionFlags ?? 0);
                    loverRenewalTouch.VoiceRequested += QueueLoverRenewalVoice;
                    loverRenewalTouch.ResponseTimerStarted += SetRenewalResponseTimer;
                    loverRenewalTouch.SoundRequested += PlayLoverRenewalSound;
                    loverRenewalTouch.AcceptedInput += accepted;
                    loverRenewalTouch.AcceptedInput += () =>
                        loverRenewalFeedback.AnimateInitialTouch(loverRenewalInput.Position, loverRenewalTouch.Snapshot);
                    if (!tutorial) loverRenewalTouch.FeelingChanged += delta => loverRenewalHost.ApplyFeelingDelta(request.Id, delta);
                    loverRenewalTouch.Completed += result =>
                    { loverRenewalHost.CaptureTouchResult(loverRenewalTouch.Snapshot); finished(result); };
                    break;
                case LovePlusRenewalSkinshipStage.Romantic:
                    var carriedHearts = loverRenewalHost.TakeRomanticEntryHearts();
                    loverRenewalRomantic = tutorial
                        ? new LovePlusRenewalTutorialRomanticSession(girl, carriedHearts,
                            contexts[girl * 4 + character], loverRenewalVoices, LovePlusRenewalRomanticTuning.MobileEasy)
                        : new LovePlusRenewalOrdinaryRomanticSession(girl, carriedHearts,
                            contexts[girl * 4 + character], loverRenewalVoices, LovePlusRenewalRomanticTuning.MobileEasy);
                    loverRenewalRomantic.VoiceRequested += QueueLoverRenewalVoice;
                    loverRenewalRomantic.ResponseTimerStarted += SetRenewalResponseTimer;
                    loverRenewalRomantic.SoundRequested += PlayLoverRenewalSound;
                    loverRenewalRomantic.HeartChanged += (slot, gained) => loverRenewalFeedback.AnimateRomanticHeart(slot, gained);
                    loverRenewalRomantic.StrokeMoved += () => loverRenewalFeedback.PlayStroke(loverRenewalInput.Position);
                    loverRenewalRomantic.TouchEffectRequested += (effect, count) =>
                        loverRenewalFeedback.PlayRomanticTouchEffect(loverRenewalInput.Position, effect, count);
                    loverRenewalRomantic.TimeBonusRequested += seconds => loverRenewalFeedback.ShowTimeBonus(seconds);
                    loverRenewalRomantic.AcceptedInput += accepted;
                    if (!tutorial) loverRenewalRomantic.FeelingChanged += delta => loverRenewalHost.ApplyFeelingDelta(request.Id, delta);
                    loverRenewalRomantic.Finished += result =>
                    { loverRenewalHost.CaptureRomanticResult(loverRenewalRomantic.Kisses, loverRenewalRomantic.Gauge); finished(result); };
                    break;
                case LovePlusRenewalSkinshipStage.Kiss:
                    loverRenewalKissScene = loverRenewalParent.CurrentScenarioObject;
                    loverRenewalKiss = tutorial ? new LovePlusRenewalTutorialKissSession(girl, loverRenewalVoices)
                        : new LovePlusRenewalOrdinaryKissSession(girl, loverRenewalHost.Hearts, loverRenewalHost.OrdinaryEnvironmentClass,
                            loverRenewalHost.TouchScore, loverRenewalHost.RomanticGauge, ordinary, loverRenewalVoices,
                            loverRenewalHost.ShortKiss.Enabled, loverRenewalHost.ShortKiss.SceneKind);
                    loverRenewalKiss.CameraRequested += (mode, seconds) =>
                    {
                        //56e79c uses the explicit1161 camera heroine only in
                        //short mode. The actual speaking/collision girl is unchanged.
                        var cameraGirl = loverRenewalHost.ShortKiss.Enabled && loverRenewalHost.ShortKiss.CameraGirl != -1
                            ? loverRenewalHost.ShortKiss.CameraGirl : girl;
                        if (cameraGirl < 0 || cameraGirl > 2)
                            throw new InvalidOperationException("Original short kiss requested an invalid camera heroine.");
                        cameraPresentation.MoveInteractionCamera(RenewalKissCameras[mode * 3 + cameraGirl], (uint)(seconds * 1000));
                    };
                    loverRenewalKiss.VoiceRequested += token => QueueLoverRenewalVoice(token, fadeCurrent: true);
                    loverRenewalKiss.ResponseTimerStarted += SetRenewalResponseTimer;
                    loverRenewalKiss.MotionRequested += selector =>
                        scenarioPresentation.PlayMotionCommand(selector, false, new uint[] { 10, 1000, selector });
                    loverRenewalKiss.ContactMotionRequested += () =>
                        scenarioPresentation.PlayMotionCommand(502, false, new uint[] { 0, 1000, 502 });
                    loverRenewalKiss.ContactVoiceRequested += scenarioPresentation.PlayVoice;
                    loverRenewalKiss.EyelidsRequested += closed =>
                    {
                        if (IsExternalFashionSurfaceActive()) scenarioFashionSession.SetRenewalKissEyelids(closed);
                        else characterPresentation.GazeState.Blink.SetPair(closed ? 6 : 0);
                    };
                    loverRenewalKiss.HeartChargeChanged += (slot, charged) => loverRenewalFeedback.AnimateKissCharge(slot, charged);
                    loverRenewalKiss.HeartSpent += (slot, feedback) => loverRenewalFeedback.AnimateKissResult(slot, feedback);
                    loverRenewalKiss.RoundHeartsChanged += (budget, refilling) => loverRenewalFeedback.AnimateKissRound(budget, refilling);
                    loverRenewalKiss.TouchEffectRequested += effect => loverRenewalFeedback.PlayKissTouchEffect(loverRenewalInput.Position, effect);
                    loverRenewalKiss.TouchChargeEnded += loverRenewalFeedback.ClearKissChargeEffect;
                    loverRenewalKiss.SoundRequested += PlayLoverRenewalSound;
                    loverRenewalKiss.AcceptedInput += accepted;
                    loverRenewalKiss.FriendshipChanged += delta => loverRenewalHost.AddKissFriendship(request.Id, delta);
                    loverRenewalKiss.SessionStarted += () => loverRenewalHost.RecordKissStarted(request.Id);
                    loverRenewalKiss.SessionStarted += BeginRenewalKissModelPresentation;
                    loverRenewalKiss.PresentationEndRequested += EndRenewalKissModelPresentation;
                    loverRenewalKiss.ShortPresentationHoldRequested += HoldRenewalShortKissModelPresentation;
                    loverRenewalKiss.Finished += result =>
                    {
                        loverRenewalHost.RecordKissAttempts(request.Id, loverRenewalKiss.AttemptCount);
                        if (!tutorial) loverRenewalHost.RecordKissChainResult(request.Id, loverRenewalKiss.ChainCount,
                            loverRenewalKiss.HighestMode, loverRenewalKiss.AttemptCount);
                        finished(result);
                    };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(request));
            }
            dialogueRoot.SetActive(false);
            if (request.Stage != LovePlusRenewalSkinshipStage.Touch || loverRenewalFeedback?.NativeTouchEntrancePending != true)
                loverRenewalFeedback?.ResetStage();
            ShowLoverRenewalFeedback();
            if (request.Stage == LovePlusRenewalSkinshipStage.Romantic)
            {
                loverRenewalFeedback.PlayNativeTransition(4);
                StartRenewalRomanticHeartbeat();
            }
            if (loverRenewalInput == null) loverRenewalInput = gameObject.AddComponent<UnityRenewalSkinshipInput>();
            loverRenewalInput.Begin(position => ResolveLoverRenewalCollisionRegion(position, request.Stage),
                PumpLoverRenewalStage, () => FailLoverRenewal(new OperationCanceledException("The active renewal pointer was cancelled.")),
                () => loverRenewalKiss?.CancelContact());
            loverRenewalInput.SetPaused(loverRenewalPaused);
        }

        private bool LoverRenewalVoiceSceneBusy => loverRenewalVoiceLoading ||
            (loverRenewalVoiceDriver?.Runtime != null &&
             (loverRenewalVoiceDriver.Runtime.Status == ScenarioRuntimeStatus.Running ||
              loverRenewalVoiceDriver.Runtime.Status == ScenarioRuntimeStatus.Suspended));
        private bool LoverRenewalVoiceBusy => LoverRenewalVoiceSceneBusy || scenarioPresentation.IsVoiceSequencePlaying;

        private void PumpLoverRenewalStage(LovePlusRenewalKissInput input)
        {
            try
            {
                if (loverRenewalPaused || loverRenewalVoiceLoading && loverRenewalRomantic == null) return;
                var seconds = Time.unscaledDeltaTime;
                var voiceBusy = LoverRenewalVoiceBusy;
                //5780ec waits for the two interaction layouts created by
                //576c10, not the heroine's looping body animation.
                EnsureLoverRenewalCollisionResolver();
                var animationReady = loverRenewalCollision != null && loverRenewalInput.Active;
                var personEyes = loverRenewalEyes.Read(Time.realtimeSinceStartupAsDouble);
                loverRenewalHost.PersonEyes = personEyes;
                if (loverRenewalTouch != null)
                {
                    loverRenewalTouch.Step(seconds, loverRenewalInput.Pressed, loverRenewalInput.Region,
                        personEyes, !voiceBusy, animationReady, voiceBusy);
                    loverRenewalHost.TutorialTouchResult = loverRenewalTouch.Snapshot.TutorialResult;
                }
                else if (loverRenewalRomantic != null)
                {
                    var romanticViewport = cameraPresentation != null
                        ? cameraPresentation.ProjectedOriginalCharacterViewport()
                        : worldCamera.pixelRect;
                    loverRenewalRomantic.Step(seconds, loverRenewalInput.Held, loverRenewalInput.Region,
                        loverRenewalInput.RomanticMovementSquared(romanticViewport), !voiceBusy, voiceBusy);
                }
                else if (loverRenewalKiss != null)
                {
                    animationReady = animationReady && (loverRenewalKiss.NativeState switch
                    {
                        0x15 => loverRenewalFeedback.KissTransitionReady,
                        0x16 => loverRenewalFeedback.FinishNativeKissEntrance(),
                        _ => true
                    });
                    loverRenewalKiss.Step(seconds, input,
                        ReferenceEquals(loverRenewalParent.CurrentScenarioObject, loverRenewalKissScene),
                        animationReady,
                        voiceBusy);
                    if (!loverRenewalKiss.Completed) UpdateRenewalKissHeadMaterial();
                    loverRenewalHost.TutorialKissResult = loverRenewalKiss.TutorialResult;
                }
                var visibleResult = loverRenewalTouch?.Result ?? loverRenewalRomantic?.Result ?? loverRenewalKiss?.Result ?? 0;
                if (visibleResult != 0)
                    loverRenewalHost.PublishNativeStageResult(loverRenewalInputOwner, visibleResult);
                loverRenewalFeedback.Present(personEyes, loverRenewalEyes.EnvironmentClass,
                    loverRenewalTouch, loverRenewalRomantic, loverRenewalKiss);
                if (loverRenewalPendingResult.HasValue && !LoverRenewalVoiceBusy)
                {
                    var id = loverRenewalInputOwner;
                    var result = loverRenewalPendingResult.Value;
                    var nativeStage = loverRenewalHost.IsNativeStage(id);
                    if (!nativeStage && loverRenewalTouch != null && result == 2 && !loverRenewalFeedback.PlayTouchHandoff()) return;
                    loverRenewalPendingResult = null;
                    loverRenewalInput.End();
                    loverRenewalInputOwner = null;
                    ClearLoverRenewalCollisionResolver();
                    if (loverRenewalSubtitle != null) loverRenewalSubtitle.gameObject.SetActive(false);
                    if (!nativeStage && loverRenewalRomantic != null) StopRenewalRomanticHeartbeat();
                    if (loverRenewalKiss != null) loverRenewalFeedback.HideStageHud();
                    else if (!nativeStage) loverRenewalFeedback.gameObject.SetActive(false);
                    RefreshSkinshipHudChromeVisibility();
                    if (loverRenewalKiss != null)
                        loverRenewalHost.CompleteKissProgress(id, loverRenewalKiss);
                    else if (myroomDebugInteraction == LovePlusRenewalSkinshipStage.Touch && loverRenewalTouch?.FilledForPractice == true)
                        loverRenewalHost.CompletePracticeTouchProgress(id, loverRenewalTouch);
                    else if (myroomDebugInteraction == LovePlusRenewalSkinshipStage.Romantic &&
                             loverRenewalRomantic is LovePlusRenewalOrdinaryRomanticSession { FilledForPractice: true } practice)
                        loverRenewalHost.CompletePracticeRomanticProgress(id, practice);
                    else if (loverRenewalRomantic != null)
                        loverRenewalHost.CompleteRomanticProgress(id, loverRenewalRomantic);
                    else loverRenewalHost.CompleteProgress(id, result);
                }
            }
            catch (Exception exception) { FailLoverRenewal(exception); }
        }

        private void PlayLoverRenewalSound(uint selector) =>
            audioPresentation.PlayFrameSynchronizedEffect(selector);

        private void ResumeLoverRenewalParent(ScenarioAsyncTicket ticket, uint result)
        {
            if (ticket == null) return;
            if (scenarioDriver?.Runtime != loverRenewalParent || loverRenewalParent.PendingTicket != ticket)
                throw new InvalidOperationException("Renewal completion does not own the parent scenario ticket.");
            scenarioDriver.ResumePending(result);
        }

        private void QueueLoverRenewalVoice(ulong token) => QueueLoverRenewalVoice(token, fadeCurrent: false);

        private int renewalVoiceRevision;

        private void QueueLoverRenewalVoice(ulong token, bool fadeCurrent, bool replaceScene = false)
        {
            if (!replaceScene && LoverRenewalVoiceSceneBusy || !fadeCurrent && scenarioPresentation.IsVoiceSequencePlaying)
                throw new InvalidOperationException("Renewal tried to replace a live voice subscene.");
            if (replaceScene && loverRenewalVoiceDriver != null)
            {
                loverRenewalVoiceDriver.SetPaused(true);
                loverRenewalVoiceDriver.Faulted -= FailLoverRenewal;
                Destroy(loverRenewalVoiceDriver);
                loverRenewalVoiceDriver = null;
            }
            // 56b268 requests a 200 ms release, then dispatches the result scene
            // in the same update. The shared native voice queue owns the fade.
            if (fadeCurrent && scenarioPresentation.IsVoiceSequencePlaying)
                scenarioPresentation.VoicePlayback.StopAll(200);
            loverRenewalVoiceLoading = true;
            StartCoroutine(LoadLoverRenewalVoice(token, loverRenewalGeneration, ++renewalVoiceRevision));
        }

        private IEnumerator LoadLoverRenewalVoice(ulong token, int generation, int revision)
        {
            var loading = Task.Run(() => LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, token));
            while (!loading.IsCompleted) yield return null;
            if (generation != loverRenewalGeneration || revision != renewalVoiceRevision) yield break;
            if (loading.IsFaulted || loading.IsCanceled)
            { FailLoverRenewal((Exception)loading.Exception ?? new InvalidOperationException("Renewal scene loading was cancelled.")); yield break; }
            var loaded = loading.Result;
            var preparing = scenarioFashionSession.PrepareScenarioMotionsAsync(loaded.ScenarioObject);
            while (!preparing.IsCompleted) yield return null;
            if (generation != loverRenewalGeneration || revision != renewalVoiceRevision) yield break;
            if (preparing.IsFaulted || preparing.IsCanceled)
            { FailLoverRenewal((Exception)preparing.Exception ?? new InvalidOperationException("Renewal motion loading was cancelled.")); yield break; }
            try
            {
                if (loverRenewalVoiceDriver != null) Destroy(loverRenewalVoiceDriver);
                var sink = new LovePlusRenewalScenePresentation(scenarioPresentation,
                    () => scenarioPresentation.IsVoiceSequencePlaying, id =>
                    {
                        if (scenarioPresentation.VoiceResolver?.Invoke(id) == null &&
                            LovePlusResources.Load<AudioClip>($"LovePlusDemo/Audio/voice_{id:D6}") == null)
                            throw new InvalidOperationException($"Original renewal voice {id:D6} is missing.");
                    }, ShowLoverRenewalDialogue);
                var commands = LovePlusNativeCommands.CreateDefault(sink, null, cameraPresentation, backgroundPresentation,
                    fashionPresentation, audioPresentation, touchPresentation, screenPresentation, loaded.Presentations,
                    eventSpritePresentation, () => RenewalVoicePresentationBarrier.CreateWaitTicket(), eventBackgroundSpritePresentation, this);
                RegisterDemoSeasonCommand(commands);
                var voiceParent = loverRenewalParent;
                //231 is a Process+288 query in the later dispatcher; retain
                //the parent scene's observed situation for this voice process.
                commands.Register(231, context =>
                {
                    if (!ReferenceEquals(loverRenewalParent, voiceParent) ||
                        !ReferenceEquals(context.Runtime, loverRenewalVoiceDriver?.Runtime))
                        throw new InvalidOperationException("The renewal voice process no longer owns its situation source.");
                    return ScenarioCommandResult.Completed(voiceParent.LoverScriptProcess?.Situation == 1 ? 1u : 0u);
                }, replace: true);
                commands.Register(250, _ => ScenarioCommandResult.Completed(0), replace: true);
                loverRenewalVoiceDriver = gameObject.AddComponent<ScenarioRuntimeDriver>();
                loverRenewalVoiceDriver.Initialize(loverRenewalParent.GameState, commands,
                    new SceneDataPresentationDispatchHandler(loaded.Presentations, sink), loaded.Scripts,
                    new ScenarioTicketCompletionSet(sink, scenarioPresentation, audioPresentation,
                        backgroundPresentation, eventSpritePresentation, RenewalVoicePresentationBarrier));
                loverRenewalVoiceDriver.Runtime.LoverSkinshipHost = loverRenewalHost;
                loverRenewalVoiceDriver.Faulted += FailLoverRenewal;
                loverRenewalVoiceDriver.SetPaused(loverRenewalPaused);
                loverRenewalVoiceLoading = false;
                loverRenewalVoiceDriver.StartScenario(loaded.ScenarioObject, (int)(token & 0xffff));
            }
            catch (Exception exception) { FailLoverRenewal(exception); }
        }

        private void ShowLoverRenewalDialogue(SceneDialogueLine line)
        {
            if (loverRenewalSubtitle == null)
            {
                var root = Instantiate(dialogueLineText.gameObject, safeAreaRoot);
                root.name = "RenewalVoiceSubtitle";
                loverRenewalSubtitle = root.GetComponent<Text>();
                loverRenewalSubtitle.raycastTarget = false;
                loverRenewalSubtitle.alignment = TextAnchor.LowerCenter;
                loverRenewalSubtitle.color = Color.white;
                var outline = root.GetComponent<Outline>() ?? root.AddComponent<Outline>();
                outline.effectDistance = new Vector2(1f, -1f);
                foreach (var shadow in root.GetComponents<Shadow>())
                    if (shadow != outline) shadow.enabled = false;
            }
            var rect = loverRenewalSubtitle.rectTransform;
            var bottom = myroomDebugFinishFullRomantic != null ? 67f : myroomDebugInteraction.HasValue ? 38f : 14f;
            rect.anchorMin = new Vector2(0, 0);
            rect.anchorMax = new Vector2(1, 0);
            rect.offsetMin = new Vector2(12, bottom);
            rect.offsetMax = new Vector2(-12, bottom + 74);
            loverRenewalSubtitle.GetComponent<Outline>().effectColor = SaveDonutAccent(loverRenewalHost.GirlId);
            loverRenewalSubtitle.text = line.Text;
            loverRenewalSubtitle.gameObject.SetActive(true);
        }

        private void SetLoverRenewalPaused(bool paused)
        {
            if (paused != loverRenewalPaused)
            {
                var now = Time.realtimeSinceStartupAsDouble;
                if (paused) renewalResponsePausedAt = now;
                else renewalResponseDeadline += now - renewalResponsePausedAt;
            }
            loverRenewalPaused = paused;
            if (loverRenewalTutorialUi != null) loverRenewalTutorialUi.Paused = paused;
            if (loverRenewalFeedback != null) loverRenewalFeedback.Paused = paused;
            loverRenewalInput?.SetPaused(paused);
            ordinaryDialogueInput?.SetPaused(paused || storyPhotographyDriver != null);
            loverRenewalVoiceDriver?.SetPaused(paused);
            myroomDebugTransitionDriver?.SetPaused(paused);
            if (loverRenewalHost != null) scenarioPresentation?.SetVoiceSequencePaused(paused || storyPhotographyDriver != null);
        }

        private void FailLoverRenewal(Exception exception)
        {
            DisposeLoverRenewalSkinship();
            OnScenarioFaulted(exception);
        }

        private void DisposeLoverRenewalSkinship()
        {
            publishedProcessRenewalEyes = null;
            if (loverRenewalHost != null) loverRenewalHost.NativeFeedbackVisibilityChanged -= OnNativeRenewalFeedbackVisibility;
            if (loverRenewalHost != null) loverRenewalHost.NativeHeartBowlVisibilityChanged -= OnNativeRenewalHeartBowlVisibility;
            if (loverRenewalParent != null) scenarioPresentation?.ReleaseNativeMessageVisibility(loverRenewalParent);
            ReleaseLegacyKissHud(loverRenewalParent);
            RetireMyroomRenewalTransition();
            loverRenewalPracticeCamera = null;
            DisposeOrdinaryStarEffects();
            SetOrdinaryDialogueInput(false);
            // Original Process exit retires its Quiz child before releasing
            // the parent. Normal scheduled END also uses this path, without a
            // subsequent StopOriginalScenario to clean up the child for us.
            if (scheduledInteraction != null) StopLoverQuizUi();
            DisposeScheduledTravelInvitation();
            scheduledInteraction?.Dispose(); scheduledInteraction = null;
            friendDeclarationControl?.Dispose(); friendDeclarationControl = null;
            friendDeclarationResources?.Dispose(); friendDeclarationResources = null;
            DisposeScheduledFoodPresentation();
            DisposeScheduledLegacyPresentation();
            scheduledLegacy?.Dispose(); scheduledLegacy=null;
            scheduledRenewalResources?.Dispose(); scheduledRenewalResources = null;
            DisposeTravelSkinshipResources();
            if (scenarioPresentation != null && ReferenceEquals(scenarioPresentation.DialogueCache, scheduledDialogueCache))
                scenarioPresentation.DialogueCache = null;
            scheduledDialogueCache = null;
            scheduledItemText?.Dispose(); scheduledItemText = null;
            ReleaseSceneCallingNameVoice(ref scheduledVoiceNames);
            loverRenewalGeneration++;
            StopRenewalRomanticHeartbeat();
            renewalInterludeCommand = 0;
            renewalResponseDeadline = double.NegativeInfinity;
            loverRenewalInput?.End();
            if (loverRenewalHost != null)
            {
                loverRenewalHost.ShortKissModelResetRequested -= EndRenewalKissModelPresentation;
                EndRenewalKissModelPresentation();
                loverRenewalHost.ResultReady -= ResumeLoverRenewalParent;
                loverRenewalHost.TutorialChanged -= OnLoverRenewalTutorialChanged;
                loverRenewalHost.InterruptChanged -= OnLoverRenewalInterruptChanged;
            }
            if (loverRenewalVoiceDriver != null)
            {
                loverRenewalVoiceDriver.Faulted -= FailLoverRenewal;
                Destroy(loverRenewalVoiceDriver);
                scenarioPresentation?.StopVoiceSequence();
            }
            if (loverRenewalSubtitle != null) Destroy(loverRenewalSubtitle.gameObject);
            if (loverRenewalFeedback != null) Destroy(loverRenewalFeedback.gameObject);
            loverRenewalHost?.TutorialUi?.Dispose();
            if (loverRenewalTutorialUi != null) Destroy(loverRenewalTutorialUi.gameObject);
            loverRenewalTutorialUi = null;
            loverRenewalFeedback = null;
            loverRenewalSubtitle = null;
            loverRenewalVoiceDriver = null;
            loverRenewalVoiceLoading = false;
            loverRenewalHost = null;
            loverRenewalParent = null;
            loverRenewalInputOwner = null;
            ClearLoverRenewalCollisionResolver();
            loverRenewalTouch = null;
            loverRenewalRomantic = null;
            loverRenewalKiss = null;
            loverRenewalKissScene = null;
            loverRenewalPendingResult = null;
            RefreshSkinshipHudChromeVisibility();
        }
    }
}
