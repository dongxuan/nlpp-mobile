using System;

namespace LovePlus.Models
{
    // Script-owner delayed writes (0x231650/0x231664, 0x1fe59c).
    // Separate from bones so replacement models retain direction history.
    public sealed class LovePlusNativeGazeState
    {
        private LovePlusNativeGazeSolver solver;
        private LovePlusNativeBlinkState blink;
        public LovePlusNativeBlinkState Blink => blink ?? (blink = new LovePlusNativeBlinkState());
        public bool HasPoseDriver { get; set; }
        public event Action BlinkSampled;
        private LovePlusNativeFaceColorState faceColor;
        public LovePlusNativeFaceColorState FaceColor => faceColor ?? (faceColor = new LovePlusNativeFaceColorState());
        public event Action FaceColorSampled;
        public LovePlusNativeFaceBlendState Brow { get; } = new LovePlusNativeFaceBlendState();
        public LovePlusNativeFaceBlendState Mouth { get; } = new LovePlusNativeFaceBlendState();
        private Func<float> processRandomUnit;
        private Func<int, int> processRandomInteger;
        public Func<float> ProcessRandomUnit => processRandomUnit;
        public void BindProcessRandom(Func<float> unitFloat, Func<int, int> integer)
        {
            processRandomUnit = unitFloat;
            processRandomInteger = integer;
        }
        public void AdvanceBlink(float milliseconds)
        {
            Blink.Tick(milliseconds, processRandomInteger);
            FaceColor.Tick(milliseconds);
            Brow.Tick(milliseconds);
            Mouth.Tick(milliseconds);
            BlinkSampled?.Invoke();
            FaceColorSampled?.Invoke();
        }
        public LovePlusNativeGazeSolver Solver => solver ?? (solver = new LovePlusNativeGazeSolver());
        public bool HeadEnabled { get; private set; }
        public bool EyesTargetAvailable { get; private set; }
        public int BaseEyeMode = 9, BaseEyeVariant;
        public int OverrideEyeMode = -1, OverrideEyeVariant = -1;
        private bool requestedHead, requestedEyes;
        private uint headDelay, eyesDelay;
        private uint faceSelector = uint.MaxValue;
        public bool HasFace => faceSelector < 64;
        public bool IdleEnabled { get; private set; }
        // 0x1fcb14 writes the manager gate; 0x1fd6ec latches it only when
        // a new compatible motion starts. Existing idle state is unchanged.
        public bool IdleAllowed { get; private set; } = true;
        public uint FaceChannelMask { get; private set; }
        public void SetIdleAllowed(bool enabled) => IdleAllowed = enabled;
        public void SetFaceChannelMask(uint mask) => FaceChannelMask = mask;
        public int IdleRemaining { get; private set; }
        public (int, int) IdlePair { get; private set; } = (9, 0);

        public void ConfigureIdle(bool enabled, Func<float> randomUnit = null,
            bool initializeInactive = false)
        {
            IdleEnabled = enabled && IdleAllowed;
            if (!enabled && !initializeInactive) return;
            IdlePair = (9, 0);
            var timing = LovePlusNativeGazeSolver.IdleEyeTiming;
            IdleRemaining = (int)(timing[0] + timing[1] * (randomUnit ?? processRandomUnit ??
                (() => LovePlus.Scenario.LovePlusNativePresentationRandom.NextFloat()))());
        }

        // 0x1fda48: the target pointer deliberately survives eyes-off. The
        // target-present comparison sign-extends the LOW word of the face pair;
        // the target-absent branch compares both words and halves the new timer.
        public void AdvanceIdle(float milliseconds, Func<float> randomUnit = null, Func<int, int> randomInteger = null)
        {
            if (!IdleEnabled) return;
            if (IdleRemaining > 0) IdleRemaining = (int)(IdleRemaining - Math.Max(0, milliseconds));
            if (IdleRemaining > 0) return;
            var desired = LovePlusNativeGazeSolver.FacePair(faceSelector);
            var comparison = EyesTargetAvailable ? (desired.Item1, desired.Item1 >> 31) : desired;
            var away = IdlePair == comparison;
            if (away)
                IdlePair = EyesTargetAvailable ? (LovePlusNativeGazeSolver.IdleTargetMode, 0) :
                    ((int)(randomInteger ?? processRandomInteger ?? LovePlus.Scenario.LovePlusNativePresentationRandom.Next)(2), 0);
            else IdlePair = comparison;
            var timing = LovePlusNativeGazeSolver.IdleEyeTiming;
            var offset = away ? 2 : 0;
            IdleRemaining = (int)(timing[offset] + timing[offset + 1] * (randomUnit ?? processRandomUnit ??
                (() => LovePlus.Scenario.LovePlusNativePresentationRandom.NextFloat()))());
            if (!EyesTargetAvailable) IdleRemaining = (int)(IdleRemaining * .5f);
            (BaseEyeMode, BaseEyeVariant) = IdlePair;
            Solver.EyeSnapAfterBlend = true;
            Blink.Requested = true;
        }

        // Override only the solver input. Script timers and direction updates keep
        // running, and clearing the look reveals their current values immediately.
        internal bool? DialogueLook;
        internal bool LookAtCamera => DialogueLook ?? HeadEnabled;
        internal bool LookTargetAvailable => DialogueLook ?? EyesTargetAvailable;
        internal (int, int) LookMode => DialogueLook == true ? (18, 0) :
            DialogueLook == false ? (BaseEyeMode, BaseEyeVariant) : EyeMode;

        public void SetHead(bool enabled, uint delay)
        {
            requestedHead = enabled;
            headDelay = delay;
            if (delay == 0) HeadEnabled = enabled;
        }
        public void SetEyes(bool enabled, uint delay)
        {
            requestedEyes = enabled;
            eyesDelay = delay;
            if (delay == 0) ApplyEyes();
        }
        private void ApplyEyes()
        {
            if (requestedEyes) EyesTargetAvailable = true;
            OverrideEyeMode = requestedEyes ? 18 : -1;
            OverrideEyeVariant = requestedEyes ? 0 : -1;
            Solver.EyeSnapAfterBlend = false;
        }
        public void SetDirection(int direction)
        {
            OverrideEyeMode = direction;
            OverrideEyeVariant = direction < 0 ? -1 : 0;
            Solver.EyeSnapAfterBlend = false;
        }
        public void SetFaceResources(string browResource, string mouthResource, float blendMilliseconds)
        {
            // Native 0x2243b4. Explicit voice mouth requests call the mouth
            // owner directly and intentionally bypass this composite gate.
            if ((FaceChannelMask & 2) == 0) Brow.Request(browResource, blendMilliseconds);
            // The face descriptor (+18/+1c) still changes when the mouth
            // channel is masked; 0x224164 uses that descriptor when its hold
            // expires, so retain the new return resource without requesting it.
            Mouth.ReturnResource = mouthResource;
            if ((FaceChannelMask & 4) == 0)
                Mouth.Request(mouthResource, blendMilliseconds, 10000);
        }

        public void SetFace(uint selector, float? strength = null, float? blendMilliseconds = null)
        {
            faceSelector = selector;
            if ((FaceChannelMask & 1) == 0) Blink.SetFace(selector);
            FaceColor.SetFace(selector, strength, blendMilliseconds);
            (BaseEyeMode, BaseEyeVariant) = LovePlusNativeGazeSolver.FacePair(selector);
            Solver.EyeSnapAfterBlend = false;
        }
        public void AdvanceDelays(float milliseconds)
        {
            if (!float.IsFinite(milliseconds) || milliseconds < 1f) return;
            // 1fe59c converts each actor update to whole milliseconds before subtraction.
            var elapsed = (uint)Math.Min((double)milliseconds, uint.MaxValue);
            if (AdvanceDelay(ref headDelay, elapsed)) HeadEnabled = requestedHead;
            if (AdvanceDelay(ref eyesDelay, elapsed)) ApplyEyes();
        }

        private static bool AdvanceDelay(ref uint delay, uint elapsed)
        {
            if (delay == 0) return false;
            delay = elapsed >= delay ? 0 : delay - elapsed;
            return delay == 0;
        }
        public (int, int) EyeMode => OverrideEyeMode == -1 && OverrideEyeVariant == -1 ?
            (BaseEyeMode, BaseEyeVariant) : (OverrideEyeMode, OverrideEyeVariant);
    }
}
