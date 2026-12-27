using System;
using System.Collections.Generic;
using LovePlus.AI;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        // Exists only while the date free-time menu is borrowed. No autonomous turns,
        // wardrobe changes, camera moves, or commands sent to the date VM.
        sealed class DateDialogue
        {
            internal readonly LovePlusAiMoodState Mood = new();
            internal LovePlusDialogueMotions Menu;
            internal LovePlusExternalModelCommandSession Actor;
            internal Func<bool> SameActor, SameShot;
            internal uint Anchor;
            internal string Next;
            internal bool LipSync;
            internal uint? FaceBefore, FaceApplied;
            internal float Until;
            internal bool Performing;
        }

        DateDialogue dateDialogue;

        // Consume a single, preplanned cue only during the original outdoor menu.
        // The invitation and both answers stay usable even if no shot is available.
        System.Collections.IEnumerator PlayInvitationBeat(Func<bool> current)
        {
            var panel = loverDateFreeTimePanel;
            var menu = panel.Root;
            var owner = loverDateSession;
            var actor = scenarioFashionSession;
            var cue = panel.Approach;
            var girl = owner.Progression.LoverMode.GirlId;
            bool Eligible() => current() && panel == loverDateFreeTimePanel && panel.Root == menu &&
                panel.CanPlayInvitationBeat && actor != null && actor == scenarioFashionSession;
            float deadline = Time.unscaledTime + 1.5f;
            do
            {
                yield return null;
                if (!Eligible() || Time.unscaledTime > deadline) yield break;
            } while (!DateShotVisible || !actor.DateBodyReady(girl));

            var generation = actor.LifetimeGeneration;
            var visual = actor.ActiveVisual;
            var motion = actor.MotionOwner;
            var anchor = actor.CurrentMotionSelector;
            var shot = cameraPresentation.CurrentSelector;
            var before = actor.ActivePresentation?.CurrentFaceSelector;
            bool SameActor() => actor == scenarioFashionSession && actor.IsActive && !actor.IsAppearanceLoading &&
                actor.SelectedGirl == girl && actor.LifetimeGeneration == generation && actor.ActiveVisual == visual;
            bool SameShot() => Eligible() && SameActor() && DateShotVisible && cameraPresentation.CurrentSelector == shot &&
                actor.DateBodyReady(girl) && actor.MotionOwner == motion && actor.CurrentMotionSelector == anchor;
            if (!before.HasValue || actor.DateLookTarget.HasValue || !SameShot() ||
                !LovePlusAiPerformanceCatalog.TryFace(cue == "shy" ? "shy" : "smile", out var face) ||
                !actor.CanApplyFace(face, girl) || !actor.CanApplyFace(before.Value, girl)) yield break;
            bool looking = cue == "bright";
            void Restore()
            {
                actor.EndDatePerformance -= panel.FinishInvitationBeat;
                if (!SameActor()) return;
                if (actor.DateLookTarget == looking) actor.DateLook(null);
                if (actor.ActivePresentation?.CurrentFaceSelector == face && actor.CanApplyFace(before.Value, girl))
                    OptionalFact(() => actor.SetDateFace(before.Value, 1f, 330));
            }
            try
            {
                panel.StartInvitationBeat(Restore);
                actor.EndDatePerformance += panel.FinishInvitationBeat;
                actor.DateLook(looking);
                OptionalFact(() => actor.SetDateFace(face, cue == "quiet" ? .52f : .95f, cue == "bright" ? 280 : 450));
                float start = Time.unscaledTime;
                while (SameShot() && actor.ActivePresentation?.CurrentFaceSelector == face && actor.DateLookTarget == looking)
                {
                    var elapsed = Time.unscaledTime - start;
                    if (elapsed >= (cue == "bright" ? 1.65f : 2.35f)) break;
                    if (!looking && elapsed >= (cue == "shy" ? 1.05f : .65f))
                    {
                        looking = true;
                        actor.DateLook(true);
                    }
                    yield return null;
                }
            }
            finally
            {
                if (panel.Root == menu) panel.FinishInvitationBeat();
            }
        }

        bool DateShotVisible => storyPhotographyDriver == null && cameraPresentation != null &&
            !cameraPresentation.IsTransitioning && screenPresentation != null && !screenPresentation.IsFading &&
            screenPresentation.OverlayAlpha <= 0f && eventSpritePresentation?.IsVisible != true &&
            eventSpritePresentation?.IsLoading != true && eventBackgroundSpritePresentation?.IsVisible != true &&
            backgroundPresentation?.IsLoading != true;

        LovePlusAiPerformanceCatalog DateCatalog()
        {
            try
            {
                if (aiPerformance == null)
                {
                    var file = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiPerformanceCatalog");
                    if (file != null) aiPerformance = LovePlusAiPerformanceCatalog.Load(file.text);
                }
                return aiPerformance;
            }
            catch (Exception e)
            {
                AlpDiagnostic("DATE_CATALOG_SKIP " + e.GetType().Name);
                return null;
            }
        }

        void BeginDateDialogue(ILovePlusAiChat service)
        {
            var d = dateDialogue = new DateDialogue();
            d.Mood.ApplyTurn(meetingLink.Memory.ForGirl(meetingGirl).last_mood, .38f, "neutral", "idle", Time.unscaledTime);
            meetingConversation.MotionMenu = line =>
            {
                try { return DateMenu(d, line); }
                catch (Exception e)
                {
                    RecoverDatePerformance(e);
                    d.Menu = null;
                    d.SameActor = d.SameShot = null;
                    return new Dictionary<uint, string>();
                }
            };
            if (companionOptions.Tools)
            {
                var tools = new LovePlusVideoMotionTools(meetingLink.Settings.chat, companionOptions.BudgetK);
                meetingConversation.RoomReply = (messages, trace, token) =>
                    tools.Reply(messages, trace, d.Menu, service, token);
            }
        }

        Dictionary<uint, string> DateMenu(DateDialogue d, string line)
        {
            StopDatePerformance();
            d.Menu = null;
            d.SameActor = d.SameShot = null;
            var actor = d.Actor = scenarioFashionSession;
            int girl = meetingGirl;
            if (!DateShotVisible || actor == null || !actor.DateBodyReady(girl))
                return new Dictionary<uint, string>();
            var visual = actor.ActiveVisual;
            var generation = actor.LifetimeGeneration;
            var variant = actor.MotionVariantFor(girl);
            var owner = actor.MotionOwner;
            var shot = cameraPresentation.CurrentSelector;
            d.Anchor = actor.CurrentMotionSelector;
            d.SameActor = () => d == dateDialogue && scenarioFashionSession == actor && actor.IsActive &&
                actor.LifetimeGeneration == generation && actor.SelectedGirl == girl &&
                !actor.IsAppearanceLoading && actor.HasVisiblePublishedAppearance &&
                actor.ActiveVisual == visual && actor.MotionVariantFor(girl) == variant;
            d.SameShot = () => d.SameActor() && DateShotVisible && cameraPresentation.CurrentSelector == shot &&
                actor.DateBodyReady(girl) && actor.MotionOwner == owner && actor.CurrentMotionSelector == d.Anchor;
            d.Menu = new LovePlusDialogueMotions(girl, variant, d.Anchor, d.Mood.RecentMotions,
                id => actor.DateClipAvailable(id, girl));
            return d.Menu.OfferTurn(line, d.Mood.Mood);
        }

        bool StartDateBeat(DateDialogue d, string name)
        {
            if (string.IsNullOrEmpty(name) || name == "idle" || d.SameShot?.Invoke() != true ||
                !LovePlusAiPerformanceCatalog.TryMotion(name, out var id) ||
                !d.Menu.Allows(id, d.Actor.MotionVariantFor(meetingGirl), d.Actor.CurrentMotionSelector) ||
                !d.Actor.StartDateMotion(id, meetingGirl)) return false;
            d.Mood.RecordMotion(name);
            AlpDiagnostic($"DATE_BEAT anchor={d.Anchor} motion={id}");
            return true;
        }

        void PlayDatePerformance(LovePlusAiReply reply)
        {
            var d = dateDialogue;
            if (d == null) return;
            d.Mood.ApplyTurn(reply.mood, reply.mood_intensity, reply.expression, "idle", Time.unscaledTime);
            if (d.SameShot?.Invoke() != true)
            {
                AlpDiagnostic("DATE_TEXT_ONLY shot_unavailable");
                return;
            }
            d.Performing = true;
            d.Until = Time.unscaledTime + 2.6f;
            var actor = d.Actor;
            actor.EndDatePerformance += StopDatePerformance;
            d.FaceBefore = actor.ActivePresentation?.CurrentFaceSelector;
            if (d.FaceBefore.HasValue && LovePlusAiPerformanceCatalog.TryFace(reply.expression, out var id) &&
                actor.CanApplyFace(id, meetingGirl))
            {
                actor.SetDateFace(id, d.Mood.ScaleTurnFaceStrength(id, reply.ExplicitExpression), 380);
                d.FaceApplied = id;
            }
            if (reply.gaze != null) actor.DateLook(reply.gaze == "player");
            if (StartDateBeat(d, reply.motion)) d.Next = reply.secondary_motion;
            else if (reply.motion == "idle") StartDateBeat(d, reply.secondary_motion);
            AlpDiagnostic($"DATE_RESPONSE pool={d.Menu.Count} offered={d.Menu.Offered.Count} face={d.FaceApplied} gaze={reply.gaze ?? "keep"}");
        }

        void TickDatePerformance()
        {
            var d = dateDialogue;
            if (d?.Performing != true) return;
            if (!d.SameShot()) { StopDatePerformance(); return; }
            if (d.Actor.DateMotionSelector.HasValue) return;
            var next = d.Next;
            d.Next = null;
            if (StartDateBeat(d, next)) return;
            if (Time.unscaledTime >= d.Until && meetingSpeaker?.IsPlaying != true && dateSpeechRequest == null && meetingRequest == null)
                StopDatePerformance();
        }

        void RecoverDatePerformance(Exception error)
        {
            MeetingFailure("performance", error);
            try { StopDatePerformance(); }
            catch (Exception e) { MeetingFailure("restore", e); }
        }

        void StopDatePerformance()
        {
            var d = dateDialogue;
            if (d?.Performing != true) return;
            d.Performing = false;
            d.Next = null;
            d.Actor.EndDatePerformance -= StopDatePerformance;
            d.Actor.StopDateMotion();
            d.Actor.DateLook(null);
            if (d.SameActor())
            {
                if (d.LipSync) d.Actor.DateMouth(null);
                if (d.FaceApplied.HasValue && d.FaceBefore.HasValue &&
                    d.Actor.ActivePresentation?.CurrentFaceSelector == d.FaceApplied &&
                    d.Actor.CanApplyFace(d.FaceBefore.Value, meetingGirl))
                    d.Actor.SetDateFace(d.FaceBefore.Value, 1f, 360);
            }
            d.FaceBefore = d.FaceApplied = null;
            d.LipSync = false;
        }
    }
}
