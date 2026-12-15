using System;
using System.Collections;
using System.Collections.Generic;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private UnityRenewalSkinshipInput ordinaryDialogueInput;
        private LovePlusOrdinaryDialogueEntry ordinaryDialogueEntry;
        private ScenarioAsyncTicket ordinaryTouchEntryTicket;
        private LovePlusOrdinaryScenePresentationState ordinaryScenePresentation;

        private void ConfigureOrdinarySceneBackup(NativeCommandRegistry commands)
        {
            // Bind a replacement VM to the existing DatePlay studio owner.
            // A hidden character still owns its requested camera and motion.
            LovePlusOrdinarySceneCommands.Bind(commands, ordinaryScenePresentation,
                (camera, duration) => cameraPresentation.RestoreInteractionCamera(camera, duration),
                motion => scenarioFashionSession.PlayMotion(motion, false, new uint[] { 0, 1000, motion }),
                scenarioPresentation.DialogueCache, scenarioPresentation, backgroundPresentation);
        }

        // Extra pointer feedback is presentation-only and must not advance the script RNG.
        private readonly ScenarioGameState ordinaryTouchEffectRandom = new ScenarioGameState(1);
        private uint ordinaryPreviousReaction;
        private bool ordinaryEyesSelected;
        private float ordinaryEyesInterLineHoldUntil;
        private GameObject ordinaryDialogueEyesRoot;
        private LovePlusPersonEyesIndicator ordinaryDialogueEyes;
        private readonly List<RaycastResult> ordinaryUiHits = new List<RaycastResult>();
        private readonly List<Graphic> ordinaryEyesAlignmentGraphics = new List<Graphic>();
        private readonly Vector3[] ordinaryEyesAlignmentCorners = new Vector3[4];

        private bool OrdinaryDialogueEligible => ordinaryDialogueEntry?.CanEnter == true &&
            ReferenceEquals(scenarioDriver?.Runtime, loverRenewalParent) && !loverRenewalPaused &&
            storyPhotographyDriver == null &&
            scenarioFashionSession?.HasVisiblePublishedAppearance == true &&
            !scenarioFashionSession.IsAppearanceLoading && loverRenewalInputOwner == null;

        private bool OrdinaryDialogueEyesVisible => ordinaryTouchEntryTicket == null &&
            ordinaryDialogueEntry?.CanDisplayIndicator == true &&
            ReferenceEquals(scenarioDriver?.Runtime, loverRenewalParent) && !loverRenewalPaused &&
            storyPhotographyDriver == null &&
            characterRoot != null && characterRoot.activeInHierarchy &&
            scenarioFashionSession?.HasVisiblePublishedAppearance == true &&
            !scenarioFashionSession.IsAppearanceLoading && loverRenewalInputOwner == null &&
            eventSpritePresentation?.IsVisible != true && eventSpritePresentation?.IsLoading != true &&
            eventBackgroundSpritePresentation?.IsVisible != true &&
            backgroundPresentation?.IsLoading != true &&
            !startupSequence.IsLoading && IsScenarioBackdropOpenForOverlayIcons() &&
            screenPresentation != null && !screenPresentation.IsFading && screenPresentation.OverlayAlpha <= 0f;

        private void SetOrdinaryDialogueInput(bool enabled)
        {
            ordinaryDialogueInput?.End();
            ordinaryDialogueEntry = null;
            ordinaryTouchEntryTicket = null;
            if (!enabled || loverRenewalParent == null)
            {
                HideOrdinaryDialogueEyes();
                return;
            }
            var isDate = renewalDateInteraction != null && ReferenceEquals(renewalDateOwner, loverDateSession) &&
                ReferenceEquals(loverRenewalHost, renewalDateHost);
            var isScheduled = scheduledInteraction != null && ReferenceEquals(loverRenewalHost, scheduledInteraction.Host);
            var isTravel = travelSkinshipHost != null && travelSkinshipControl != null &&
                loverTravelSession != null && !loverTravelSession.IsReplay &&
                ReferenceEquals(loverRenewalHost, travelSkinshipHost);
            if (!isDate && !isScheduled && !isTravel)
            {
                HideOrdinaryDialogueEyes();
                return;
            }
            ordinaryDialogueEntry = new LovePlusOrdinaryDialogueEntry(loverRenewalParent,
                isDate ? renewalDateOwner.Progression.LoverMode : isScheduled ? ScheduledLoverProgression.LoverMode : loverTravelSession.Progression.LoverMode,
                isDate ? renewalDateInteraction.Control : isScheduled ? scheduledInteraction.Control : travelSkinshipControl,
                isDate ? renewalDateInteraction.Process : isScheduled ? scheduledInteraction.Process : loverTravelSession.Process,
                isDate ? renewalDateLegacy : isScheduled ? scheduledLegacy : travelLegacy,
                (long)(Time.realtimeSinceStartupAsDouble * 1000), ordinaryPreviousReaction,
                isDate ? renewalDateOwner : null);
            ordinaryEyesSelected = false;
            if (ordinaryDialogueInput == null) ordinaryDialogueInput = CreateInteractionInput();
            ordinaryDialogueInput.Begin(position =>
            {
                if (!OrdinaryDialogueEligible) return 0;
                // Menus/buttons must retain their UI ownership even when the
                // animated character is visible behind them.
                ordinaryUiHits.Clear();
                if (EventSystem.current != null)
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, ordinaryUiHits);
                foreach (var hit in ordinaryUiHits)
                    if (hit.gameObject.GetComponentInParent<Selectable>() != null) return 0;
                var region = ResolveScenarioTouchRegion(position);
                return region < 24 ? region : (byte)0;
            }, _ => PumpOrdinaryDialogueInput(), () => { });
            ordinaryDialogueInput.SetPaused(loverRenewalPaused);
            if (OrdinaryDialogueEligible)
                PumpOrdinaryDialogueInput();
            else
                HideOrdinaryDialogueEyes();
        }

        private void UpdateOrdinaryDialogueEyes()
        {
            var chromeVisible = !legacyKissHudHidden &&
                !(loverRenewalFeedback != null && loverRenewalFeedback.HasVisibleHud);
            var onDialogueTicket = scenarioDriver?.Runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                scenarioDriver.Runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue;
            if (onDialogueTicket || dialoguePresenter?.HasScenarioLine == true)
                ordinaryEyesInterLineHoldUntil = Time.unscaledTime + StoryOverlayInterLineHoldSeconds;
            if (!ordinaryEyesSelected || ordinaryDialogueInput?.Active != true || !OrdinaryDialogueEyesVisible ||
                !chromeVisible || dialogueRoot == null || !dialogueRoot.activeInHierarchy ||
                (!onDialogueTicket && Time.unscaledTime > ordinaryEyesInterLineHoldUntil))
            {
                HideOrdinaryDialogueEyes();
                return;
            }

            var processEyes = LovePlusProcessPersonEyesCommands.ForProcess(loverRenewalParent);
            if (processEyes != null)
                loverRenewalHost.PersonEyes = unchecked((int)processEyes.Value);

            if (ordinaryDialogueEyesRoot == null)
            {
                ordinaryDialogueEyesRoot = CreateRectObject("Dialogue Person Eyes", dialogueRoot.transform);
                var rect = (RectTransform)ordinaryDialogueEyesRoot.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
                rect.anchoredPosition = new Vector2(6, -ScenarioTopBarHeight - 36);
                var layout = LovePlusRenewalFeedbackUi.CreateRetailLayout(ordinaryDialogueEyesRoot);
                ordinaryDialogueEyes = new LovePlusPersonEyesIndicator(layout, rect);
                ordinaryDialogueEyesRoot.GetComponentsInChildren(true, ordinaryEyesAlignmentGraphics);
            }
            ordinaryDialogueEyesRoot.SetActive(true);
            ordinaryDialogueEyes.Present(loverRenewalHost.PersonEyes, loverRenewalEyes.EnvironmentClass);
            AlignOrdinaryDialogueEyesWithCamera();
        }

        private void AlignOrdinaryDialogueEyesWithCamera()
        {
            var target = storyPhotographyButton?.targetGraphic;
            if (target == null || !target.isActiveAndEnabled) return;
            var root = (RectTransform)ordinaryDialogueEyesRoot.transform;
            var reference = root.parent;
            var bottom = float.PositiveInfinity;
            var top = float.NegativeInfinity;
            foreach (var graphic in ordinaryEyesAlignmentGraphics)
            {
                if (graphic == null || !graphic.isActiveAndEnabled || graphic.color.a <= .001f) continue;
                // Retail parts have transparent 320x240/240x400 canvases. The
                // visible pictures are top-origin 60x44/40x44 panes at .55
                // scale, so their actual center differs from the part origin.
                graphic.rectTransform.GetWorldCorners(ordinaryEyesAlignmentCorners);
                foreach (var corner in ordinaryEyesAlignmentCorners)
                {
                    var y = reference.InverseTransformPoint(corner).y;
                    bottom = Mathf.Min(bottom, y);
                    top = Mathf.Max(top, y);
                }
            }
            if (float.IsPositiveInfinity(bottom)) return;
            var targetCenter = reference.InverseTransformPoint(
                target.rectTransform.TransformPoint(target.rectTransform.rect.center)).y;
            var offset = targetCenter - (bottom + top) * .5f;
            if (Mathf.Abs(offset) > .001f)
                root.anchoredPosition += new Vector2(0, offset);
        }

        private void HideOrdinaryDialogueEyes()
        {
            if (ordinaryDialogueEyesRoot != null && ordinaryDialogueEyesRoot.activeSelf)
            {
                ordinaryDialogueEyesRoot.SetActive(false);
                ordinaryDialogueEyes.Reset();
            }
        }

        private void PumpOrdinaryDialogueInput()
        {
            if (!OrdinaryDialogueEligible) return;
            try
            {
                if (!ordinaryEyesSelected)
                {
                    loverRenewalEyes.SelectOrdinary(loverRenewalHost.CaptureOrdinaryContext().PersonEyeLevel, loverRenewalVoices);
                    ordinaryEyesSelected = true;
                }
                //3f08b0 consumes the same Process cache as native961;
                //sampling another global eye value here bypasses its tick.
                loverRenewalHost.PersonEyes = unchecked((int)(LovePlusProcessPersonEyesCommands.ForProcess(loverRenewalParent) ??
                    throw new InvalidOperationException("Dialogue input has no actual Process person-eye owner.")).Value);
                var input = ordinaryDialogueInput;
                if (!input.Pressed || input.Region == 0) return;
                //6bccd4 rotates the centred320x240 HID axes into portrait:
                //the signed native Y uses the long320-pixel axis.
                var rect = worldCamera.pixelRect;
                var nativeY = (short)((input.Position.y - rect.y) * 320f / rect.height - 160);
                var isDate = renewalDateInteraction != null && renewalDateOwner != null &&
                    ReferenceEquals(loverRenewalHost, renewalDateHost);
                var isTravel = !isDate && travelSkinshipHost != null && travelSkinshipOwner != null &&
                    ReferenceEquals(loverRenewalHost, travelSkinshipHost);
                if (!isDate && !isTravel && scheduledInteraction == null) return;
                var date = isDate ? renewalDateOwner : null;
                var lover = isDate ? date.Progression.LoverMode :
                    isTravel ? travelSkinshipOwner.Progression.LoverMode : ScheduledLoverProgression.LoverMode;
                var process = isDate ? renewalDateInteraction.Process :
                    isTravel ? travelSkinshipOwner.Process : scheduledInteraction.Process;
                var clock = isDate ? LovePlusRenewalDateContext.Clock(date) :
                    isTravel ? loverTravelScriptClock : scheduledInteraction.Clock;
                var background = isDate ? date.Date.CurrentBackground : backgroundPresentation.CurrentScriptBackground;
                var visible = fashionPresentation.CaptureVisibleCoordinateAppearance((uint)lover.GirlId);
                var conditions = LovePlusRenewalVoiceConditions.Capture(background, clock, visible);
                var context = ordinaryDialogueEntry.CreateJudgeContext(() => (long)(Time.realtimeSinceStartupAsDouble * 1000));
                context.IsFirstMotionPlaying = () => scenarioFashionSession.MotionManager?.AutoIdle == true;
                context.IsSecondMotionPlaying = () =>
                {
                    var owner = scenarioFashionSession.MotionOwner;
                    return owner != null && !owner.Blending && !owner.HasPrevious && owner.Phase != 0 &&
                        (owner.PropertyRaw == 1 || owner.PropertyRaw == 4 || owner.PropertyRaw == 2 && owner.Phase == 2);
                };
                context.IsModelMotionPlaying = () => scenarioFashionSession.PollMotionCompletion(true);
                context.IsVoicePlaying = () => scenarioPresentation.IsVoiceSequencePlaying;
                var ticket = loverRenewalParent.PendingTicket;
                var enter = ordinaryDialogueEntry.TryPrepareTap(input.Region, nativeY, context, conditions,
                    () => LovePlusScriptUmbrella.IsAllowed(loverRenewalParent.ScriptWeather ??
                        throw new InvalidOperationException("Missing ScriptProcess weather."), process.UmbrellaMode,
                        isDate ? (byte?)((date.Date.UmbrellaFlags & 2) != 0 ? 1 : 0) : null, false, background,
                        visible.Cloth[0], LovePlusFashionDisplayCommands.ReadSpecialItemMask(loverRenewalParent,
                            (uint)lover.GirlId)), out var route);
                if (ordinaryDialogueEntry.FaceStrengthSamplingRequested.HasValue)
                    GetRegisteredLegacySkinship(loverRenewalParent)?.SetOrdinaryFaceStrengthSampling(
                        ordinaryDialogueEntry.FaceStrengthSamplingRequested.Value);
                CaptureOrdinaryStarPointer(input.Position);
                ordinaryStarPresenter?.Present(ordinaryTouchEffectRandom, enter ? (short)3 : (short)1, false,
                    ordinaryStarX, ordinaryStarY);
                ordinaryPreviousReaction = ordinaryDialogueEntry.PreviousReaction;
                if (!enter) return;
                input.End();
                ordinaryTouchEntryTicket = ticket;
                dialoguePresenter.StopScenarioVoice();
                scenarioPresentation.StopVoiceSequence();
                StartCoroutine(EnterOrdinarySkinshipAfterFeedback(loverRenewalParent, ticket, route));
            }
            catch (Exception exception) { FailLoverRenewal(exception); }
        }

        private IEnumerator EnterOrdinarySkinshipAfterFeedback(ScenarioRuntime runtime, ScenarioAsyncTicket ticket, ulong route)
        {
            // Alpha rises through the first quarter-second of the existing effect.
            yield return new WaitForSecondsRealtime(.25f);
            if (!ReferenceEquals(ordinaryTouchEntryTicket, ticket)) yield break;
            ordinaryTouchEntryTicket = null;
            if (!ReferenceEquals(scenarioDriver?.Runtime, runtime) || !ReferenceEquals(runtime.PendingTicket, ticket))
                yield break;
            try
            {
                HideScenarioDialogue();
                scenarioDriver.ResumeDialogueWithScriptCall(ticket, route);
            }
            catch (Exception exception) { FailLoverRenewal(exception); }
        }
    }
}
