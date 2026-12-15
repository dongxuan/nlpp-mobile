using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Full-canvas white or black transition. Cover, prepare while opaque, then Reveal.
    /// Attach to the persistent root Canvas, not the page being replaced.</summary>
    public sealed class LovePlusScreenTransition : MonoBehaviour
    {
        public enum TransitionPhase { Idle, Covering, Covered, Revealing }
        public enum TransitionColor { White, Black }
        public const float DefaultFadeSeconds = 1f;
        public const float DefaultWhiteHoldSeconds = .5f;
        private Image cover;
        private Coroutine sequence;
        private float coveredAt;
        private Color coverColor;
        public TransitionColor CurrentColor { get; private set; }
        public bool IsRunning => cover != null;
        public bool IsAnimating => Phase == TransitionPhase.Covering || Phase == TransitionPhase.Revealing;
        public bool IsCovered => Phase == TransitionPhase.Covered;
        public float Opacity => cover == null ? 0 : cover.color.a;
        public Image Surface => cover;
        public TransitionPhase Phase { get; private set; }
        public bool IsSleepTransition { get; private set; }

        // Full-screen fades belong to the device root, including its margins.
        // A non-creating lookup must observe the same cover as ForCanvas.
        internal static LovePlusScreenTransition ExistingForCanvas(Canvas canvas) =>
            canvas != null ? canvas.rootCanvas.GetComponent<LovePlusScreenTransition>() : null;

        public static LovePlusScreenTransition ForCanvas(Canvas canvas)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            var root = canvas.rootCanvas.gameObject;
            return root.GetComponent<LovePlusScreenTransition>() ?? root.AddComponent<LovePlusScreenTransition>();
        }

        /// <summary>Fade to the selected color and hold indefinitely. Wait for IsCovered before replacing a page.</summary>
        public void Cover(float seconds = DefaultFadeSeconds, TransitionColor color = TransitionColor.White)
        {
            ValidateDuration(seconds);
            if (IsCovered)
            {
                if (color != CurrentColor) throw new InvalidOperationException("Finish or cancel the current transition before changing color.");
                return;
            }
            RequireIdleAnimation();
            CreateCover(color); Phase = TransitionPhase.Covering;
            sequence = StartCoroutine(CoverRoutine(seconds));
        }

        /// <summary>Call only when the target is ready. Hold is measured since full coverage,
        /// so slow loading does not add another mandatory delay.</summary>
        public void Reveal(float seconds = DefaultFadeSeconds, float minimumWhiteSeconds = DefaultWhiteHoldSeconds)
        {
            ValidateDuration(seconds); ValidateDuration(minimumWhiteSeconds);
            if (!IsCovered) throw new InvalidOperationException("Cover and wait for IsCovered before Reveal.");
            Phase = TransitionPhase.Revealing;
            sequence = StartCoroutine(RevealRoutine(seconds, minimumWhiteSeconds));
        }

        /// <summary>Caller-controlled completion after IsCovered. Reveal without an
        /// additional minimum hold; seconds controls the final fade. Cancel aborts immediately.</summary>
        public void Finish(float seconds = DefaultFadeSeconds) => Reveal(seconds, 0);

        internal void SetCoveredColor(TransitionColor color)
        {
            if (!IsCovered) throw new InvalidOperationException("Only a fully covered screen can change colors.");
            CurrentColor = color;
            coverColor = color == TransitionColor.White ? Color.white : Color.black;
            SetOpacity(1f);
        }

        /// <summary>Compatibility shortcut for synchronous page changes, retaining its quick timing.</summary>
        public void Play(Action change, Action<Exception> failed = null, TransitionColor color = TransitionColor.White)
        {
            if (IsRunning) return;
            CreateCover(color); Phase = TransitionPhase.Covering;
            sequence = StartCoroutine(Run(change, failed));
        }

        /// <summary>Room sleep compatibility: black out, settle the day while opaque,
        /// wait at least .75 seconds and for the destination's actual readiness.</summary>
        public void PlaySleep(Action change, Func<bool> ready)
        {
            if (IsRunning) return;
            IsSleepTransition = true;
            CreateCover(TransitionColor.Black);
            cover.gameObject.name = "Sleep Screen Transition";
            Phase = TransitionPhase.Covering;
            sequence = StartCoroutine(Run(change, null, true, ready));
        }

        private void CreateCover(TransitionColor color)
        {
            if (cover != null) return;
            coverColor = color switch
            {
                TransitionColor.White => Color.white,
                TransitionColor.Black => Color.black,
                _ => throw new ArgumentOutOfRangeException(nameof(color))
            };
            CurrentColor = color;
            var node = new GameObject(color + " Screen Transition", typeof(RectTransform), typeof(CanvasRenderer));
            var rect = (RectTransform)node.transform; rect.SetParent(transform, false);
            node.layer = gameObject.layer;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            cover = node.AddComponent<Image>(); SetOpacity(0); cover.raycastTarget = true;
            var canvas = node.AddComponent<Canvas>(); canvas.overrideSorting = true; canvas.sortingOrder = 32760;
            node.AddComponent<GraphicRaycaster>();
        }

        private IEnumerator CoverRoutine(float seconds)
        {
            if (seconds > 0f) yield return Fade(0, 1, seconds);
            else SetOpacity(1f);
            coveredAt = Time.realtimeSinceStartup;
            // Includes an opaque rendered frame before main-thread loading can block.
            yield return EndOfRenderedFrame();
            yield return null;
            Phase = TransitionPhase.Covered; sequence = null;
        }

        private IEnumerator RevealRoutine(float seconds, float minimumWhiteSeconds)
        {
            try
            {
                // The destination's layout/camera must render underneath full coverage first.
                yield return EndOfRenderedFrame();
                yield return null;
                while (Time.realtimeSinceStartup - coveredAt < minimumWhiteSeconds) yield return null;
                yield return Fade(1, 0, seconds);
            }
            finally { Clear(); }
        }

        private IEnumerator Run(Action change, Action<Exception> failed, bool sleeping = false, Func<bool> ready = null)
        {
            try
            {
                yield return Fade(0, 1, sleeping ? .50f : .16f, true);
                var revealAt = Time.realtimeSinceStartupAsDouble + (sleeping ? .75 : 0);
                yield return EndOfRenderedFrame(); yield return null;
                Phase = TransitionPhase.Covered;
                Exception error = null;
                try { change?.Invoke(); }
                catch (Exception exception) { error = exception; }
                if (error != null) { Debug.LogException(error); failed?.Invoke(error); }
                while (Time.realtimeSinceStartupAsDouble < revealAt || ready?.Invoke() == false)
                    yield return null;
                yield return EndOfRenderedFrame();
                Phase = TransitionPhase.Revealing;
                yield return Fade(1, 0, sleeping ? .42f : .22f, true);
            }
            finally { Clear(); }
        }

        private static YieldInstruction EndOfRenderedFrame()
        {
#if UNITY_EDITOR
            // Batch Editor Play Mode does not resume WaitForEndOfFrame.
            if (Application.isBatchMode) return null;
#endif
            return new WaitForEndOfFrame();
        }

        private IEnumerator Fade(float from, float to, float seconds, bool smooth = false)
        {
            var start = Time.realtimeSinceStartupAsDouble;
            for (var elapsed = 0f; elapsed < seconds; elapsed = (float)(Time.realtimeSinceStartupAsDouble - start))
            {
                if (cover == null) yield break;
                var t = Mathf.Clamp01(elapsed / seconds);
                SetOpacity(Mathf.Lerp(from, to, smooth ? Mathf.SmoothStep(0, 1, t) : t));
                yield return null;
            }
            SetOpacity(to);
        }

        private void SetOpacity(float alpha)
        {
            if (cover == null) return;
            var tint = coverColor; tint.a = alpha; cover.color = tint;
        }

        private void RequireIdleAnimation()
        {
            if (IsAnimating) throw new InvalidOperationException("A screen transition phase is already running.");
        }
        private static void ValidateDuration(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
        }
        /// <summary>Abort on navigation/owner retirement. Never leaves an invisible input blocker.</summary>
        public void Cancel()
        {
            if (sequence != null) StopCoroutine(sequence);
            Clear();
        }
        private void Clear()
        {
            if (cover != null) { cover.gameObject.SetActive(false); Destroy(cover.gameObject); cover = null; }
            sequence = null; Phase = TransitionPhase.Idle;
            IsSleepTransition = false;
        }
        private void OnDisable() => Cancel();
    }
}
