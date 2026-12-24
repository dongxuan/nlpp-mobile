using System;
using UnityEngine;

namespace LovePlus.Scenario
{
    /// <summary>
    /// Single-pointer Android/mouse adapter for the original renewal input
    /// machine. Hit resolution is supplied by the current animated character
    /// presentation. No fallback face rectangles or automatic success path.
    /// </summary>
    public sealed class UnityRenewalSkinshipInput : MonoBehaviour
    {
        internal static bool CameraGestureEnabled { get; set; }
        internal static bool CameraGestureActive => CameraGestureEnabled && ThreeFingersHeld();

        internal static bool ThreeFingersHeld()
        {
            int count = Input.touchCount;
            if (count < 3) return false;
            int held = 0;
            for (int i = 0; i < count; i++)
            {
                var phase = Input.GetTouch(i).phase;
                if (phase != TouchPhase.Ended && phase != TouchPhase.Canceled && ++held >= 3)
                    return true;
            }
            return false;
        }

        private Func<Vector2, byte> hitRegion;
        private Action<LovePlusRenewalKissInput> sample;
        private Action cancelled;
        private Action contactInterrupted;
        private readonly LovePlusRenewalKissInput input = new LovePlusRenewalKissInput();
        private int fingerId = -1;
        private bool active;
        private bool paused;
        private bool mouseHeld;
        private bool resumeRequiresRelease;
        private Vector2 lastPosition;
        private readonly System.Collections.Generic.List<RomanticSample> romanticHistory =
            new System.Collections.Generic.List<RomanticSample>(8);
        private float romanticClock;
        private bool previouslyHeld;

        private readonly struct RomanticSample
        {
            public readonly float Time;
            public readonly Vector2 Position;
            public RomanticSample(float time, Vector2 position) { Time = time; Position = position; }
        }
        public bool Held { get; private set; }
        public bool Pressed { get; private set; }
        public byte Region { get; private set; }
        public Vector2 Position { get; private set; }
        public Vector2 Delta { get; private set; }

        public bool Active => active;
#if UNITY_EDITOR
        private bool editorSamples;
        // Editor QA supplies screen coordinates to the same hit resolver and
        // input machine. It cannot publish stage results or bypass pause.
        public void SetEditorSamples(bool enabled) => editorSamples = enabled;
        public byte ResolveEditorRegion(Vector2 screenPosition) => active && hitRegion != null ? hitRegion(screenPosition) : (byte)0;
        public void FeedEditorSample(bool held, bool released, Vector2 screenPosition)
        {
            if (!editorSamples) throw new InvalidOperationException("Editor input ownership has not been selected.");
            if (!active || paused) return;
            if (resumeRequiresRelease)
            {
                if (!held && !released) resumeRequiresRelease = false;
                return;
            }
            Pump(held, released, screenPosition);
        }
#endif

        public void Begin(Func<Vector2, byte> resolveHitRegion,
            Action<LovePlusRenewalKissInput> onSample, Action onCancelled, Action onContactInterrupted = null)
        {
            if (active) throw new InvalidOperationException("An interaction input owner is already active.");
            hitRegion = resolveHitRegion ?? throw new ArgumentNullException(nameof(resolveHitRegion));
            sample = onSample ?? throw new ArgumentNullException(nameof(onSample));
            cancelled = onCancelled ?? throw new ArgumentNullException(nameof(onCancelled));
            contactInterrupted = onContactInterrupted;
            input.Reset();
            romanticHistory.Clear();
            romanticClock = 0f;
            fingerId = -1;
            mouseHeld = false;
            paused = false;
            resumeRequiresRelease = Input.touchCount > 0 || Input.GetMouseButton(0);
            previouslyHeld = false;
            active = true;
        }

        public void SetPaused(bool value)
        {
            paused = value;
            if (value)
            {
                // An OS interruption is not a release/kiss. A fresh touch is
                // required on return, so its duration cannot include background time.
                input.Reset();
                fingerId = -1;
                mouseHeld = false;
                previouslyHeld = false;
                resumeRequiresRelease = true;
                if (active) contactInterrupted?.Invoke();
            }
        }

        public void End()
        {
            active = false;
            input.Reset();
            hitRegion = null;
            sample = null;
            cancelled = null;
            contactInterrupted = null;
            fingerId = -1;
            mouseHeld = false;
        }

        private void Update()
        {
#if UNITY_EDITOR
            if (editorSamples) return;
#endif
            if (!active || paused) return;
            if (resumeRequiresRelease)
            {
                if (Input.touchCount == 0 && !Input.GetMouseButton(0)) resumeRequiresRelease = false;
                return;
            }
            // Do not translate a camera gesture into a kiss on release.
            if (CameraGestureActive)
            {
                ResetContact();
                return;
            }
            if (Input.touchCount > 0)
            {
                for (var index = 0; index < Input.touchCount; index++)
                {
                    var touch = Input.GetTouch(index);
                    if (fingerId < 0 && touch.phase == TouchPhase.Began) fingerId = touch.fingerId;
                    if (touch.fingerId != fingerId) continue;
                    if (touch.phase == TouchPhase.Canceled)
                    {
                        ResetContact();
                        return;
                    }
                    lastPosition = touch.position;
                    var released = touch.phase == TouchPhase.Ended;
                    Pump(!released, released, lastPosition);
                    if (released) fingerId = -1;
                    return;
                }
                // Ignore other fingers without converting them into a release.
                return;
            }
            if (fingerId >= 0)
            {
                ResetContact();
                return;
            }
            if (Input.GetMouseButtonDown(0)) mouseHeld = true;
            if (mouseHeld)
            {
                lastPosition = Input.mousePosition;
                var released = Input.GetMouseButtonUp(0);
                Pump(!released, released, lastPosition);
                if (released) mouseHeld = false;
            }
            else Pump(false, false, lastPosition);
        }

        private void Pump(bool held, bool released, Vector2 position)
        {
            Held = held;
            Pressed = held && !previouslyHeld;
            Delta = previouslyHeld && held ? position - Position : Vector2.zero;
            Position = position;
            Region = held || released ? hitRegion(position) : (byte)0;
            previouslyHeld = held;
            input.Step(held, released, Region, Time.unscaledDeltaTime);
            sample(input);
        }

        public float RomanticMovementSquared(Rect viewport) =>
            RomanticMovementSquared(viewport, Time.unscaledDeltaTime);

        public float RomanticMovementSquared(Rect viewport, float deltaSeconds)
        {
            const float NativeFrameSeconds = 1f / 30f;
            var dt = Mathf.Clamp(deltaSeconds, 0f, 0.25f);
            romanticClock += dt;
            if (!Held || Pressed)
            {
                romanticHistory.Clear();
                if (Held) romanticHistory.Add(new RomanticSample(romanticClock, Position));
                return 0f;
            }
            if (romanticHistory.Count == 0)
            {
                romanticHistory.Add(new RomanticSample(romanticClock, Position));
                return 0f;
            }
            romanticHistory.Add(new RomanticSample(romanticClock, Position));
            // Keep the newest anchor at or just outside one 30 Hz 3DS frame window
            // so 60/90/120 Hz touch sampling matches native 56ff70 >= 4 px^2/frame.
            while (romanticHistory.Count > 2 && romanticClock - romanticHistory[1].Time >= NativeFrameSeconds)
                romanticHistory.RemoveAt(0);
            var anchor = romanticHistory[0];
            var span = romanticClock - anchor.Time;
            var scaleX = 240f / Mathf.Max(viewport.width, 1f);
            var scaleY = -320f / Mathf.Max(viewport.height, 1f);
            var pathLength = 0f;
            for (var i = 1; i < romanticHistory.Count; i++)
            {
                var step = romanticHistory[i].Position - romanticHistory[i - 1].Position;
                pathLength += new Vector2(step.x * scaleX, step.y * scaleY).magnitude;
            }
            if (span > 1e-4f && span < NativeFrameSeconds)
                pathLength *= NativeFrameSeconds / span;
            return pathLength * pathLength;
        }

        private void Cancel()
        {
            var callback = cancelled;
            End();
            callback?.Invoke();
        }

        private void ResetContact()
        {
            // Android can cancel or lose a finger without ending the scene.
            // Discard that gesture without synthesizing a release/kiss. Keep
            // the input owner alive and require a neutral frame before retry.
            input.Reset();
            romanticHistory.Clear();
            romanticClock = 0f;
            fingerId = -1;
            mouseHeld = false;
            previouslyHeld = false;
            Held = false;
            Pressed = false;
            Region = 0;
            Delta = Vector2.zero;
            resumeRequiresRelease = true;
            contactInterrupted?.Invoke();
        }

        // Application quit (including leaving Editor Play mode) tears down
        // the entire scene. End the lease before OnDisable: cancellation there
        // would otherwise ask its gameplay host to recreate an already dying UI.
        // Disabling this component during ordinary play still invokes Cancel.
        private void OnApplicationQuit() => End();
        private void OnApplicationPause(bool value) => SetPaused(value);
        private void OnDisable() { if (active) Cancel(); }
    }
}
