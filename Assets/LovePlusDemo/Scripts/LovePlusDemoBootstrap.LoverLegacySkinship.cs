using System;
using System.Collections;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private CanvasGroup legacyKissHudStatus;
        private bool legacyKissHudHidden;
        private bool postFadeDialogueOverlayActive;
        private ScenarioRuntime legacyKissHudOwner;
        private LovePlusLoverSkinshipControlOwner legacyKissDrawControl;

        private Transform ScenarioFadeOverlayCeiling =>
            eventGallerySkipButton != null ? eventGallerySkipButton.transform.parent : null;

        private bool IsStaticOpaqueScenarioCover =>
            screenPresentation != null && !screenPresentation.IsFading && screenPresentation.OverlayAlpha >= 0.99f;

        private void SetPostFadeDialogueOverlayActive(bool active)
        {
            if (active)
            {
                postFadeDialogueOverlayActive = true;
                RefreshSkinshipHudChromeVisibility();
                screenPresentation?.PlaceBefore(dialogueRoot != null ? dialogueRoot.transform : null);
                return;
            }
            var changed = postFadeDialogueOverlayActive;
            postFadeDialogueOverlayActive = false;
            screenPresentation?.PlaceBefore(ScenarioFadeOverlayCeiling);
            if (changed) RefreshSkinshipHudChromeVisibility();
        }

        private void BindLegacyKissDrawPresentation(LovePlusLoverSkinshipControlOwner control, LovePlusRenewalResourceAssets assets)
        {
            control.BindLegacyKissDrawPresentation((runtime, _, mode) =>
            {
                SetLegacyKissHudMode(runtime, control, mode);
                if (ReferenceEquals(legacyDateRuntime, runtime)) legacyDatePresentation?.SetInteractionDrawMode(mode);
                if (ReferenceEquals(scheduledLegacyRuntime, runtime)) scheduledLegacyPresentation?.SetInteractionDrawMode(mode);
            }, () => assets.CreateWhiteout(ShowLegacyKissWhiteout));
        }

        private void SetLegacyKissHudMode(ScenarioRuntime runtime, LovePlusLoverSkinshipControlOwner control, byte mode)
        {
            if (!ReferenceEquals(runtime, scenarioDriver?.Runtime)) return;
            if (mode < 2)
            {
                if (ReferenceEquals(legacyKissHudOwner, runtime)) SetLegacyKissHudVisible(true);
                return;
            }

            if (!ReferenceEquals(legacyKissHudOwner, runtime))
            {
                ReleaseLegacyKissHud(legacyKissHudOwner);
                legacyKissHudOwner = runtime;
                legacyKissDrawControl = control;
                runtime.ExecutionFinalizing += (_, _) => ReleaseLegacyKissHud(runtime);
                runtime.ExecutionFaulted += _ => ReleaseLegacyKissHud(runtime);
            }
            SetLegacyKissHudVisible(false);
        }

        private void ReleaseLegacyKissHud(ScenarioRuntime runtime)
        {
            if (runtime == null || !ReferenceEquals(legacyKissHudOwner, runtime)) return;
            legacyKissHudOwner = null;
            legacyKissDrawControl?.ReleaseLegacyKissDrawEffects();
            legacyKissDrawControl = null;
            SetLegacyKissHudVisible(true);
        }

        private void SetLegacyKissHudVisible(bool visible)
        {
            legacyKissHudHidden = !visible;
            RefreshSkinshipHudChromeVisibility();
        }

        private bool scenarioChromeBeatRevealed;
        private bool scenarioHandshakeHoldActive;
        private uint? scenarioHandshakeHoldBackgroundId;

        private void ResetScenarioChromeBeat()
        {
            scenarioChromeBeatRevealed = false;
            scenarioHandshakeHoldActive = false;
            scenarioHandshakeHoldBackgroundId = null;
        }

        private void ObserveScenarioTouchCompletedForChrome(uint status)
        {
            if (status == 2u)
            {
                scenarioHandshakeHoldActive = true;
                scenarioHandshakeHoldBackgroundId = backgroundPresentation?.Current?.Resource.background_id;
                RefreshSkinshipHudChromeVisibility();
            }
        }

        private bool IsInteractiveLoverIdleHub =>
            ordinaryTouchEntryTicket == null &&
            ordinaryDialogueEntry?.CanDisplayIndicator == true &&
            ReferenceEquals(scenarioDriver?.Runtime, loverRenewalParent) &&
            !loverRenewalPaused &&
            storyPhotographyDriver == null &&
            loverRenewalInputOwner == null;

        private bool StaffRollHidesChrome =>
            capsuleStaffRoll?.IsDisplaying == true ||
            scenarioStaffRoll?.IsDisplaying == true ||
            loverTravelPreface?.IsDisplaying == true ||
            loverTravelCredits?.IsDisplaying == true;

        private bool GiftPresentationHidesChrome =>
            (IsExternalFashionSurfaceActive() && scenarioFashionSession != null &&
             (scenarioFashionSession.IsPresentBoxVisible(0) ||
              scenarioFashionSession.IsPresentBoxVisible(1) ||
              scenarioFashionSession.IsPresentBoxVisible(2))) ||
            itemSpritePresenter?.IsPresenting == true ||
            callingDateGiftUi != null ||
            loverDateSelection != null;

        private bool WalkingOrHandshakeHidesChrome =>
            dynamicBackgroundPresentation?.IsMovingScene == true ||
            touchPresentation?.IsHandshakeVisibleFor(scenarioDriver?.Runtime) == true ||
            touchPresentation?.HasPendingTouch == true ||
            scenarioHandshakeHoldActive;

        private bool ScenarioShowcaseOrCgActive =>
            screenPresentation?.ShowsCostumeSkip == true ||
            backgroundPresentation?.IsBackgroundFading == true ||
            (backgroundPresentation != null && backgroundPresentation.BackgroundFadeAmount > 0.01f) ||
            (backgroundPresentation?.Current?.Resource.background_id is 11104u or 11105u) ||
            (!string.IsNullOrEmpty(cameraPresentation?.CurrentAsset) &&
             cameraPresentation.CurrentAsset.IndexOf("fashion_start", System.StringComparison.Ordinal) >= 0) ||
            StaffRollHidesChrome ||
            GiftPresentationHidesChrome ||
            WalkingOrHandshakeHidesChrome;

        private bool ScenarioShowcaseOrCgHidesChrome =>
            TravelDreamHidesChrome ||
            StaffRollHidesChrome ||
            GiftPresentationHidesChrome ||
            WalkingOrHandshakeHidesChrome ||
            eventSpritePresentation?.IsVisible == true ||
            eventBackgroundSpritePresentation?.IsVisible == true ||
            scheduledPhotographView?.activeInHierarchy == true ||
            ScenarioShowcaseOrCgActive ||
            (scenarioPresentation != null && !scenarioPresentation.IsNativeMessageVisible) ||
            dialoguePresenter?.IsWindowCollapsed == true;

        private void RefreshSkinshipHudChromeVisibility()
        {
            if (scenarioHandshakeHoldActive)
            {
                var currentBg = backgroundPresentation?.Current?.Resource.background_id;
                if ((screenPresentation != null && screenPresentation.OverlayAlpha >= 0.85f) ||
                    (scenarioHandshakeHoldBackgroundId.HasValue && currentBg.HasValue &&
                     currentBg.Value != scenarioHandshakeHoldBackgroundId.Value))
                {
                    scenarioHandshakeHoldActive = false;
                    scenarioHandshakeHoldBackgroundId = null;
                }
            }

            if ((screenPresentation != null && screenPresentation.OverlayAlpha >= 0.85f) ||
                ScenarioShowcaseOrCgActive)
                scenarioChromeBeatRevealed = false;

            var suppressChrome = legacyKissHudHidden || postFadeDialogueOverlayActive ||
                (loverRenewalFeedback != null && loverRenewalFeedback.HasVisibleHud) ||
                (loverPhotographyRoot != null && loverPhotographyRoot.activeInHierarchy) ||
                ScenarioShowcaseOrCgHidesChrome;

            if (!suppressChrome &&
                (screenPresentation == null || screenPresentation.OverlayAlpha < 0.85f) &&
                ((dialoguePresenter != null &&
                  ((dialoguePresenter.HasScenarioLine && dialoguePresenter.IsScenarioWindowVisible) ||
                   dialoguePresenter.HasActiveOptions)) ||
                 IsInteractiveLoverIdleHub))
            {
                scenarioChromeBeatRevealed = true;
            }

            var hasScenarioSurface = scenarioChromeBeatRevealed || IsInteractiveLoverIdleHub;
            var hasTelephonePopup = activePlayMode == DemoPlayMode.LoverTelephone &&
                loverInvitationSelectorTicket != null && loverTownMapRoot == null;
            ApplyVisibility(scenarioTopBarGroup, !suppressChrome && (hasScenarioSurface || hasTelephonePopup));
            ApplyVisibility(legacyKissHudStatus, !suppressChrome && hasScenarioSurface);

            void ApplyVisibility(CanvasGroup layer, bool visible)
            {
                if (layer == null) return;
                var alpha = visible ? 1f : 0f;
                if (Mathf.Approximately(layer.alpha, alpha) &&
                    layer.blocksRaycasts == visible &&
                    layer.interactable == visible)
                    return;
                layer.alpha = alpha;
                layer.blocksRaycasts = visible;
                layer.interactable = visible;
            }
        }

        private Action ShowLegacyKissWhiteout(Texture2D texture)
        {
            if (canvas == null) return null;
            var item = new GameObject("Legacy Kiss Whiteout", typeof(RectTransform), typeof(RawImage));
            item.transform.SetParent(canvas.transform, false);
            Stretch((RectTransform)item.transform);
            var image = item.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            return () =>
            {
                if (item == null) return;
                item.SetActive(false);
                Destroy(item);
            };
        }

        private LegacySkinshipPresentation legacyDatePresentation;
        private LovePlusLegacySkinshipSession legacyDateSkinship;
        private ScenarioRuntime legacyDateRuntime;
        private Coroutine legacyDateTick;

        private void ConfigureLegacyDateSkinship(NativeCommandRegistry commands)
        {
            if (legacyDateSkinship == null)
            {
                var session = renewalDateOwner;
                legacyDatePresentation = new LegacySkinshipPresentation(this, () => legacyDateSkinship,
                    session.Progression.LoverMode.GirlId, renewalDateLegacy, renewalDateInteraction.Control, renewalDateResources,
                    () => LovePlusRenewalVoiceConditions.Capture(session.Date.CurrentBackground, LovePlusRenewalDateContext.Clock(session),
                        fashionPresentation.CaptureVisibleCoordinateAppearance((uint)session.Progression.LoverMode.GirlId)));
                legacyDateSkinship = new LovePlusLegacySkinshipSession(session.Progression.LoverMode,
                    renewalDateLegacy, renewalDateInteraction.Control.LegacyPoints, legacyDatePresentation,
                    bound => session.State.NextRandom(bound), () => session.Date.CheckDateEffect(24),
                    () => session.Evaluation.Points, (flag, value) => session.State.WriteBitFlag(flag, value ? 1u : 0u),
                    () => renewalDateInteraction.Control.Resources.Ssb, renewalDateInteraction.Control.OrdinaryReaction);
                legacyDateSkinship.BindKissOwner(session.State, legacyDatePresentation,
                    () => renewalDateInteraction.Control.KissEventKind, kind => renewalDateInteraction.Control.SetKissEventKind(kind),
                    () => renewalDateInteraction.Control.CapturedBackground44,
                    () => new LovePlusLoverScriptDateHistory(session.State).Record(session.CurrentStage.Clock),
                    () => new LovePlusLoverDateArchiveHistory(session.State).Append(1, session.CurrentStage.Clock, false),
                    () =>
                    {
                        var ability = new LovePlusPlayerAbilityState(session.State); var sum = 0;
                        for (var axis = 0; axis < 4; axis++) sum += LovePlusLoverDatePowerRules.Grade(ability.Get(axis));
                        return (legacyDateSkinship.State.ReserveBoost50 || legacyDateSkinship.PleasureBoost51) && sum > 19 &&
                            legacyDateSkinship.RefrainCount > 0 && session.Evaluation.Grade > 3;
                    }, () => session.Progression.PlayerActive.RecordDailyEvent(0));
                legacyDateSkinship.BindRegisteredWaits();
                legacyDateSkinship.ResultReady += (ticket, result) =>
                {
                    if (ReferenceEquals(legacyDateRuntime, scenarioDriver?.Runtime) && ReferenceEquals(legacyDateRuntime.PendingTicket, ticket))
                        scenarioDriver.ResumePending(result);
                };
                legacyDateSkinship.WaitStarted += _ =>
                {
                    if (legacyDateTick == null) legacyDateTick = StartCoroutine(TickLegacyDateSkinship());
                };
                legacyDateSkinship.LingeringDialogueReenableRequested += () =>
                    HandleLingeringDialogueReenable(legacyDateRuntime);
            }
            legacyDateRuntime = scenarioDriver.Runtime;
            legacyDateSkinship.Configure(commands, legacyDateRuntime);
            legacyDateSkinship.ConfigureKiss(commands);
        }
        private IEnumerator TickLegacyDateSkinship()
        {
            while (legacyDateSkinship != null && ReferenceEquals(legacyDateRuntime, scenarioDriver?.Runtime))
            {
                yield return null;
                legacyDatePresentation.Advance(Time.unscaledDeltaTime);
                if (loverRenewalPaused) continue;
                try { legacyDateSkinship.Tick(Time.unscaledDeltaTime); }
                catch (Exception error) { FailLoverRenewal(error); yield break; }
                if (!legacyDateSkinship.Active) break;
            }
            legacyDateTick = null;
        }
        private void DisposeLegacyDateSkinship()
        {
            if (legacyDateTick != null) StopCoroutine(legacyDateTick);
            legacyDateTick = null;
            legacyDateSkinship?.Dispose(); legacyDateSkinship = null;
            legacyDatePresentation?.Dispose(); legacyDatePresentation = null; legacyDateRuntime = null;
        }

        private LegacySkinshipPresentation scheduledLegacyPresentation;
        private ScenarioRuntime scheduledLegacyRuntime;
        private Coroutine scheduledLegacyTick;

        private void ConfigureScheduledLegacySkinship(NativeCommandRegistry commands,
            LovePlusLoverScheduledSkinshipSession owner, Func<uint> conditions)
        {
            var runtime = scenarioDriver.Runtime;
            scheduledLegacyPresentation = new LegacySkinshipPresentation(this, () => owner.Legacy,
                ScheduledLoverProgression.LoverMode.GirlId, scheduledLegacy, owner.Control, scheduledRenewalResources, conditions);
            var legacy = owner.BindLegacy(commands, scheduledLegacy, scheduledLegacyPresentation);
            legacy.BindRegisteredWaits();
            scheduledLegacyRuntime = runtime;
            legacy.ResultReady += (ticket, result) =>
            {
                if (ReferenceEquals(scheduledInteraction, owner) && ReferenceEquals(scenarioDriver?.Runtime, runtime) &&
                    ReferenceEquals(runtime.PendingTicket, ticket)) scenarioDriver.ResumePending(result);
            };
            legacy.WaitStarted += _ =>
            {
                if (scheduledLegacyTick == null)
                    scheduledLegacyTick = StartCoroutine(TickScheduledLegacySkinship(owner, runtime, scheduledLegacyPresentation));
            };
            legacy.LingeringDialogueReenableRequested += () =>
                HandleLingeringDialogueReenable(runtime);
        }

        private IEnumerator TickScheduledLegacySkinship(LovePlusLoverScheduledSkinshipSession owner,
            ScenarioRuntime runtime, LegacySkinshipPresentation presentation)
        {
            while (ReferenceEquals(scheduledInteraction, owner) && ReferenceEquals(scenarioDriver?.Runtime, runtime))
            {
                yield return null;
                // The scene can be replaced while this coroutine is suspended.
                if (!ReferenceEquals(scheduledInteraction, owner) || !ReferenceEquals(scenarioDriver?.Runtime, runtime)) break;
                presentation.Advance(Time.unscaledDeltaTime);
                if (loverRenewalPaused) continue;
                try { owner.Legacy.Tick(Time.unscaledDeltaTime); }
                catch (Exception error) { FailLoverRenewal(error); yield break; }
                if (!owner.Legacy.Active) break;
            }
            if (ReferenceEquals(scheduledInteraction, owner) && ReferenceEquals(scenarioDriver?.Runtime, runtime))
                scheduledLegacyTick = null;
        }

        private void DisposeScheduledLegacyPresentation()
        {
            if (scheduledLegacyTick != null) StopCoroutine(scheduledLegacyTick);
            scheduledLegacyTick = null;
            scheduledLegacyPresentation?.Dispose(); scheduledLegacyPresentation = null;
            scheduledLegacyRuntime = null;
        }

        private LegacySkinshipPresentation travelLegacyPresentation;
        private ScenarioRuntime travelLegacyRuntime;
        private Coroutine travelLegacyTick;

        private void ConfigureTravelLegacySkinship(NativeCommandRegistry commands,
            LovePlusLoverTravelSession session, LovePlusLoverSkinshipControlOwner control, DateTime clock, Func<uint> conditions)
        {
            var runtime = scenarioDriver.Runtime;
            var lover = session.Progression.LoverMode;
            var state = session.State;
            travelLegacyPresentation = new LegacySkinshipPresentation(this, () => travelLegacySession,
                lover.GirlId, travelLegacy, control, travelRenewalResources, conditions);
            travelLegacySession = new LovePlusLegacySkinshipSession(lover, travelLegacy, control.LegacyPoints,
                travelLegacyPresentation, n => state.NextRandom(n), () => false, () => null,
                (flag, value) => state.WriteBitFlag(flag, value ? 1u : 0u),
                () => control.Resources.Ssb, control.OrdinaryReaction);
            travelLegacySession.BindKissOwner(state, travelLegacyPresentation, () => control.KissEventKind,
                kind => control.SetKissEventKind(kind), () => control.CapturedBackground44,
                () => new LovePlusLoverScriptDateHistory(state).Record(clock),
                () => new LovePlusLoverDateArchiveHistory(state).Append(1,
                    LovePlusLoverDateStageRules.Clock.FromDateTime(clock), false),
                () => LovePlusLegacyKissPlayerState.QualifiesScheduledForever(state),
                () => { if (!session.IsReplay) session.Progression.PlayerActive?.RecordDailyEvent(0); });
            travelLegacySession.Configure(commands, runtime);
            travelLegacySession.ConfigureKiss(commands);
            travelLegacySession.BindRegisteredWaits();
            travelLegacyRuntime = runtime;
            var ownerSession = travelLegacySession;
            travelLegacySession.ResultReady += (ticket, result) =>
            {
                if (ReferenceEquals(travelLegacySession, ownerSession) && ReferenceEquals(scenarioDriver?.Runtime, runtime) &&
                    ReferenceEquals(runtime.PendingTicket, ticket)) scenarioDriver.ResumePending(result);
            };
            travelLegacySession.WaitStarted += _ =>
            {
                if (travelLegacyTick == null)
                    travelLegacyTick = StartCoroutine(TickTravelLegacySkinship(ownerSession, runtime, travelLegacyPresentation));
            };
            travelLegacySession.LingeringDialogueReenableRequested += () =>
                HandleLingeringDialogueReenable(runtime);
        }

        private void HandleLingeringDialogueReenable(ScenarioRuntime runtime)
        {
            if (runtime == null || !ReferenceEquals(scenarioDriver?.Runtime, runtime)) return;
            if (loverRenewalHost != null && !loverRenewalHost.Tutorial && loverRenewalHost.InterruptEnabled)
                SetOrdinaryDialogueInput(true);
        }

        private IEnumerator TickTravelLegacySkinship(LovePlusLegacySkinshipSession owner,
            ScenarioRuntime runtime, LegacySkinshipPresentation presentation)
        {
            while (ReferenceEquals(travelLegacySession, owner) && ReferenceEquals(scenarioDriver?.Runtime, runtime))
            {
                yield return null;
                if (!ReferenceEquals(travelLegacySession, owner) || !ReferenceEquals(scenarioDriver?.Runtime, runtime)) break;
                presentation.Advance(Time.unscaledDeltaTime);
                if (loverRenewalPaused) continue;
                try { owner.Tick(Time.unscaledDeltaTime); }
                catch (Exception error) { FailLoverRenewal(error); yield break; }
                if (!owner.Active) break;
            }
            if (ReferenceEquals(travelLegacySession, owner) && ReferenceEquals(scenarioDriver?.Runtime, runtime))
                travelLegacyTick = null;
        }

        private void DisposeTravelLegacyPresentation()
        {
            if (travelLegacyTick != null) StopCoroutine(travelLegacyTick);
            travelLegacyTick = null;
            travelLegacyPresentation?.Dispose(); travelLegacyPresentation = null;
            travelLegacyRuntime = null;
        }

        private LovePlusRenewalResourceAssets GetLegacyCountWindowResources(ScenarioRuntime runtime)
        {
            if (runtime == null) return null;
            if (ReferenceEquals(legacyDateRuntime, runtime)) return renewalDateResources;
            if (ReferenceEquals(travelLegacyRuntime, runtime)) return travelRenewalResources;
            return ReferenceEquals(scheduledLegacyRuntime, runtime) ? scheduledRenewalResources : null;
        }

        private LovePlusLegacySkinshipSession GetRegisteredLegacySkinship(ScenarioRuntime runtime)
        {
            if (runtime == null || !ReferenceEquals(scenarioDriver?.Runtime, runtime)) return null;
            if (ReferenceEquals(legacyDateRuntime, runtime)) return legacyDateSkinship;
            if (ReferenceEquals(travelLegacyRuntime, runtime)) return travelLegacySession;
            return ReferenceEquals(scheduledLegacyRuntime, runtime) ? scheduledInteraction?.Legacy : null;
        }

        private sealed partial class LegacySkinshipPresentation : LovePlusLegacySkinshipSession.IKissHost,
            LovePlusLegacySkinshipSession.IHoldKissHost, LovePlusLegacySkinshipSession.ICountWindowHost,
            LovePlusLegacySkinshipSession.ICountWindowReveal, LovePlusLegacySkinshipSession.IModelPresence,
            LovePlusLegacySkinshipSession.IManagerReadiness, LovePlusLegacySkinshipSession.IFacePresetSource,
            IScenarioSkinshipLowerMotionSource, IDisposable
        {
            private readonly LovePlusDemoBootstrap demo;
            private readonly Func<LovePlusLegacySkinshipSession> currentSession;
            private readonly int girl;
            private readonly LovePlusLegacySkinshipResources legacyResources;
            private readonly LovePlusLoverSkinshipControlOwner control;
            private readonly LovePlusRenewalResourceAssets resourceAssets;
            private readonly Func<uint> conditions;
            private UnityRenewalSkinshipInput input;
            public UnityRenewalSkinshipInput Input => input;
            private LovePlusRenewalCollisionResolver collision;
            private Transform collisionRoot;
            private Texture2D[] effects;
            private LovePlusLegacyKissCountPresenter countWindow;
            private double milliseconds;
            public Models.LovePlusNativeMotionRegionState ResolveSkinshipLowerMotion(uint storyGirl) =>
                demo.scenarioPresentation?.ResolveSkinshipLowerMotion(storyGirl);
            public bool LegacyManagerReady => control.Resources != null && demo.loverRenewalParent != null &&
                ReferenceEquals(demo.scenarioDriver?.Runtime, demo.loverRenewalParent);
            public void RevealLegacyCountWindow() => countWindow?.Reveal();
            public float CameraDistanceCentimeters { get => demo.cameraPresentation.LegacyInteractionDistanceCentimeters; set => demo.cameraPresentation.LegacyInteractionDistanceCentimeters = value; }
            public void ShowLegacyCountWindow(bool firstScreen, Func<int> points)
            {
                resourceAssets.LoadLegacyCountWindowGroups();
                if(countWindow!=null) { countWindow.gameObject.SetActive(false); UnityEngine.Object.Destroy(countWindow.gameObject); }
                var item=new GameObject("Original KissCountWindowProcess",typeof(RectTransform),typeof(LovePlusLegacyKissCountPresenter));
                countWindow=item.GetComponent<LovePlusLegacyKissCountPresenter>();
                try{countWindow.Initialize(demo.canvas,firstScreen,points,()=>demo.loverRenewalPaused);}
                catch{UnityEngine.Object.Destroy(item);countWindow=null;throw;}
            }
            public void ReleaseLegacyStatusPresentation()
            {
                if (countWindow != null)
                {
                    countWindow.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(countWindow.gameObject);
                }
                countWindow=null;
                //579440: release TaskBB and its groups, independently of FF1/FEE.
                resourceAssets.ReleaseLegacyCountWindowGroups();
            }
            public void PlayKissMotion(int selector) => Model.PlayMotion((uint)selector, false, new uint[] { 10, 1000, (uint)selector });
            public void PlayHeldKissMotion() => Model.PlayMotion(465, false, new uint[] { 10, 500, 465 });
            public void PlayHeldKissVoice(uint selector)
            {
                if (demo.scenarioPresentation.VoiceResolver?.Invoke(selector) == null)
                    throw new InvalidOperationException("Original D6 held voice is unavailable: " + selector);
                demo.scenarioPresentation.PlayVoice(selector);
            }
            public void PlayHeldKissEffect(uint selector) => demo.audioPresentation.Play(ScenarioAudioBus.SoundEffect, selector, new[] { 0u, selector });
            public void ReleaseCameraDistance() => demo.cameraPresentation.ClearLegacyInteractionDistance();
            public void PresentKissFeedback(int classification, int attempt, int target) { UpdateFeedback(classification, attempt, target); }
            public void SetInteractionDrawMode(byte mode)
            {
                drawMode = mode;
                if (feedback != null) feedback.SetActive(ShowsLegacyFeedback && input?.Active == true);
            }
            private static readonly string[] EffectNames = { "efsp_002", "efsp_003", "efsp_025", "efsp_020", "efsp_023", "efsp_001", "efsp_021", "efsp_022", "heart_success01" };
            public LegacySkinshipPresentation(LovePlusDemoBootstrap demo, Func<LovePlusLegacySkinshipSession> currentSession,
                int girl, LovePlusLegacySkinshipResources legacyResources, LovePlusLoverSkinshipControlOwner control,
                LovePlusRenewalResourceAssets resourceAssets, Func<uint> conditions)
            {
                this.demo = demo; this.currentSession = currentSession; this.girl = girl;
                this.legacyResources = legacyResources; this.control = control;
                this.resourceAssets = resourceAssets ?? throw new ArgumentNullException(nameof(resourceAssets));
                this.conditions = conditions;
            }
            public void Advance(float seconds)
            {
                if (pointerPaused != demo.loverRenewalPaused)
                {
                    pointerPaused = demo.loverRenewalPaused; input?.SetPaused(pointerPaused);
                    if (pointerPaused) currentSession()?.CancelPointerGesture();
                }
                if (demo.loverRenewalPaused) return;
                milliseconds += seconds * 1000;
                RefreshFeedback();
            }
            public long Milliseconds => (long)milliseconds;
            private LovePlusExternalModelCommandSession Model => demo.scenarioFashionSession?.IsActive == true ? demo.scenarioFashionSession :
                throw new NotSupportedException("Legacy D5 requires its actual external original model owner.");
            public bool Ready
            {
                get
                {
                    if (demo.scenarioFashionSession?.IsActive != true || demo.scenarioFashionSession.IsAppearanceLoading || demo.scenarioFashionSession.ActiveVisual == null) return false;
                    if (effects == null)
                    {
                        effects = new Texture2D[EffectNames.Length];
                        for (var i = 0; i < effects.Length; i++) effects[i] = LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/LegacyInteraction/" + EffectNames[i]) ??
                            throw new InvalidOperationException("Original legacy interaction texture is missing: " + EffectNames[i]);
                    }
                    return legacyResources.Ready && control.ResourcesReady;
                }
            }
            public bool HasNativeFirstModel => demo.scenarioFashionSession?.IsActive == true && demo.scenarioFashionSession.ActiveVisual != null;
            public long FaceSampleMilliseconds => (long)(Time.realtimeSinceStartupAsDouble * 1000);
            public int? AppliedFacePresetColourMode
            {
                get
                {
                    var actor = HasNativeFirstModel ? Model.ActivePresentation : null;
                    return actor != null && demo.presentationDatabase != null &&
                        demo.presentationDatabase.TryGetFace(actor.CurrentFaceSelector, out var preset)
                        ? preset.blink_profile_raw : (int?)null;
                }
            }
            public bool IsFirstMotionPlaying => Model.MotionManager?.AutoIdle == true;
            public bool IsSecondMotionPlaying
            {
                get
                {
                    var owner = Model.MotionOwner;
                    return owner != null && !owner.Blending && !owner.HasPrevious && owner.Phase != 0 &&
                        (owner.PropertyRaw == 1 || owner.PropertyRaw == 4 || owner.PropertyRaw == 2 && owner.Phase == 2);
                }
            }
            public bool PollMotionCompletion() => Model.PollMotionCompletion(true);
            public bool IsVoicePlaying => demo.scenarioPresentation.IsVoiceSequencePlaying;
            private uint Conditions => conditions();
            public int EnvironmentClass => (Conditions & 1) != 0 ? 1 : (Conditions & 2) != 0 ? 2 : 0;
            public bool HasFirstItem => (Conditions & 8) != 0;
            public bool HasSecondItem => (Conditions & 16) != 0;
            public void BeginInput(Func<int, bool> enabledRegion, Action<bool, bool, int, float, float> sample)
            {
                if (input?.Active == true || demo.loverRenewalInput?.Active == true) throw new InvalidOperationException("The pointer is owned by another interaction.");
                collision = null; collisionRoot = null;
                ShowFeedback();
                if (input == null) input = demo.gameObject.AddComponent<UnityRenewalSkinshipInput>();
                input.Begin(position =>
                {
                    var session = currentSession();
                    // Script33 can replace the actor after phase19 while the task still exists.
                    // No hit-test belongs to a non-input phase; acquire the new skeleton only
                    // after its real appearance owner has finished loading.
                    if (session == null || !session.AcceptsPointer || !Ready) return 0;
                    var root = Model.ActiveVisual.transform;
                    if (collision == null || collisionRoot != root || !collision.IsSkeletonAlive)
                    {
                        collisionRoot = root;
                        collision = new LovePlusRenewalCollisionResolver(root, demo.originalCharacterCoordinateRoot,
                            girl);
                    }
                    return collision.Resolve(demo.worldCamera.ScreenPointToRay(position), enabledRegion);
                }, _ =>
                {
                    if (demo.loverRenewalPaused) return;
                    try { sample(input.Pressed, input.Held, input.Region, input.Position.x * 240 / Screen.width, (Screen.height - input.Position.y) * 320 / Screen.height); }
                    catch (Exception error) { demo.FailLoverRenewal(error); }
                }, () => demo.FailLoverRenewal(new OperationCanceledException("Legacy interaction pointer was cancelled.")));
            }
            public void EndInput() { input?.End(); collision = null; collisionRoot = null; HideFeedback(); }
            public void PlayMotion(int selector, int delayMilliseconds, bool queued)
            {
                if (queued) demo.scenarioPresentation.EnqueueMotionCommand((uint)selector, new uint[] { 0, 1000, unchecked((uint)delayMilliseconds), (uint)selector });
                else demo.scenarioPresentation.PlayMotionCommand((uint)selector, false, new uint[] { 0, 1000, (uint)selector });
            }
            public void Dispose() { ReleaseLegacyStatusPresentation(); EndInput(); if (input != null) UnityEngine.Object.Destroy(input); input = null; effects = null; DisposeFeedback(); }
        }
    }
}
