using System;
using System.Collections.Generic;
using System.IO;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusExternalModelCommandSession
    {
        // Never submit a temporary gesture to the VM's playback queue. Even a non-queued
        // PlayMotion can consume a script wait, replace its owner and drop its successors.
        DateMotion dateMotion;
        internal uint? DateMotionSelector => dateMotion?.Selector;
        internal float DateMotionElapsed => dateMotion?.Elapsed ?? 0;
        internal bool DateBodyReady(int girl) =>
            SelectedGirl == girl && IsActive && HasVisiblePublishedAppearance && IsModelTaskReady &&
            !playbackPaused && !HasQueuedMotion && !IsMotionStartPending && !returningToStandby &&
            loaded.Asset.Character.story_girl_axis == girl && motionQueue.HasCurrent &&
            motionQueue.Current == boundMotion && motionPlayer != null && bodyOwner != null && !bodyOwner.Blending;

        bool TryDatePhases(uint id, int girl, out PackedMotionPhase[] phases)
        {
            phases = null;
            if (!DateBodyReady(girl) || !performanceLibrary.Presentation.TryGetMotionTarget(id,
                loaded.Asset.Character.character_axis, MotionVariantFor(girl), out var target) ||
                !TryBuildPackedMotionPhases(target, out phases)) return false;
            int frames = 0;
            foreach (var phase in phases) frames += phase.Primary.duration_frames;
            float duration = frames / LovePlusAnimationRuntimePlayer.SourceFramesPerSecond;
            return duration >= .65f && duration <= 8.5f;
        }

        internal bool DateClipAvailable(uint id, int girl) => TryDatePhases(id, girl, out _);

        internal void SetDateFace(uint id, float strength, float blendMilliseconds) =>
            ApplyFaceApplication(new LovePlusFaceApplication(id, strength, blendMilliseconds));

        internal event Action EndDatePerformance;
        internal void DateLook(bool? player) => gazeState.DialogueLook = player;
        internal bool? DateLookTarget => gazeState.DialogueLook;
        internal void DateMouth(int? mouth) => loaded?.Presentation.SetMouthOpenType(mouth ?? mouthOpenType);

        internal void StopDateMotion()
        {
            dateMotion?.Dispose();
            dateMotion = null;
        }

        internal bool StartDateMotion(uint id, int girl)
        {
            if (dateMotion != null || !TryDatePhases(id, girl, out var phases)) return false;
            var clip = new DateMotion(this, id);
            try
            {
                clip.Bind(phases);
                if (clip.Duration >= .65f && clip.Duration <= 8.5f)
                {
                    dateMotion = clip;
                    return true;
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException ||
                e is InvalidOperationException || e is ArgumentException)
            {
                Debug.LogWarning("Date gesture unavailable: " + e.GetType().Name);
            }
            clip.Dispose();
            return false;
        }

        // Script time, its phase and the release bits continue as usual. Mix a single
        // pass of the native phases over that live pose, before region masks and physics.
        sealed class DateMotion : IDisposable
        {
            readonly LovePlusExternalModelCommandSession session;
            readonly LovePlusNativeMotionOwnerState owner;
            readonly GameObject actor;
            readonly LovePlusNativePoseBlend pose;
            readonly List<LovePlusAnimationRuntimePlayer> players = new();
            internal readonly uint Selector;
            internal float Elapsed, Duration;
            bool sampled;

            internal DateMotion(LovePlusExternalModelCommandSession session, uint id)
            {
                this.session = session;
                owner = session.bodyOwner;
                Selector = id;
                actor = session.ActiveVisual;
                pose = new LovePlusNativePoseBlend(actor);
            }

            internal void Bind(PackedMotionPhase[] phases)
            {
                // Binding itself samples frame zero on the reference skeleton.
                pose.CapturePrevious();
                try
                {
                    foreach (var phase in phases)
                    {
                        var p = session.CreateRegionMotionPlayer(phase.Primary.id);
                        players.Add(p);
                        Duration += p.DurationSeconds;
                    }
                }
                finally { pose.Apply(0); }
            }

            internal void Restore()
            {
                if (sampled && actor != null && session.ActiveVisual == actor && session.bodyOwner == owner)
                    pose.Apply(0);
                sampled = false;
            }

            internal bool Sample(float dt)
            {
                if (session.bodyOwner != owner || session.ActiveVisual != actor || actor == null) return false;
                Elapsed += Mathf.Max(0, dt);
                if (Elapsed >= Duration) return false;
                float t = Elapsed;
                foreach (var p in players)
                {
                    if (t >= p.DurationSeconds) { t -= p.DurationSeconds; continue; }
                    pose.CapturePrevious();
                    sampled = true;
                    p.SeekNormalized(t / p.DurationSeconds);
                    float fade = Mathf.Min(.45f, Duration * .28f);
                    pose.Apply(Mathf.SmoothStep(0, 1, Mathf.Min(Elapsed, Duration - Elapsed) / fade));
                    break;
                }
                return true;
            }

            public void Dispose()
            {
                Restore();
                foreach (var p in players) p.Dispose(false);
                players.Clear();
            }
        }
    }
}
