using System;

namespace LovePlus.Scenario
{
    // Full-body descriptor owner: 0x224894, 0x7255e4, 0x725510.
    // Independent of renderer / GLB clip lengths / companion animation clocks.
    public sealed class LovePlusNativeMotionOwnerState
    {
        private readonly Func<int, int> duration;
        public int PropertyRaw { get; }
        public int Phase { get; private set; }
        public float Frame;
        public uint Flags = 2;
        public float PreviousFrame;
        public uint PreviousFlags = 2;
        private int previousDuration;
        public bool HasPrevious { get; private set; }
        public bool Blending { get; private set; }
        public float BlendDuration { get; private set; }
        public float BlendElapsed { get; private set; }
        public float PreviousWeight { get; private set; }
        public bool Release { get; private set; }
        public bool Ended { get; private set; }
        public int Revision { get; private set; }
        // 0x224a1c / 0x224c60: emitted at the native descriptor boundary,
        // before/after clock stepping respectively, not once at end of frame.
        public event Action DescriptorRebuilt;
        public int Count => PropertyRaw >= 2 && PropertyRaw <= 4 ? PropertyRaw : 1;
        public int Kind => Phase < 1 || Phase > Count ? 0 :
            PropertyRaw == 1 || (PropertyRaw == 2 && Phase == 2) ? 2 :
            ((PropertyRaw == 3 || PropertyRaw == 4) && Phase == 2) ||
            (PropertyRaw == 4 && Phase == 4) ? 1 : 0;
        public bool Complete => !Blending && !HasPrevious &&
            (Count == 4 ? Phase == 1 && Ended : Phase == Count && Ended && Release);

        // Complete is the script's hand-off point. Entering the last phase can
        // carry the preceding phase's end bit, even at frame zero of the tail.
        // A looping hold or a four-phase cycle needs an explicit exit policy.
        public bool HasNaturalEnd => Count == 3 || (Count == 1 && PropertyRaw != 1);
        public bool NaturallyComplete => HasNaturalEnd && Complete && Frame >= duration(Phase);

        public LovePlusNativeMotionOwnerState(int propertyRaw, Func<int, int> duration,
            int phase = 1, float frame = 0)
        {
            PropertyRaw = propertyRaw;
            this.duration = duration ?? throw new ArgumentNullException(nameof(duration));
            Phase = phase;
            Frame = frame;
            Release = Kind == 0;
        }

        public void BeginBlend(float milliseconds, int oldDuration, float oldFrame)
        {
            if (milliseconds <= 0) return;
            BlendDuration = milliseconds;
            BlendElapsed = 0;
            previousDuration = oldDuration;
            PreviousFrame = Math.Min(oldDuration, Math.Max(0, (float)Math.Floor(oldFrame)));
            HasPrevious = Blending = true;
            PreviousWeight = 1;
        }

        public void ReleasePhase() => Release = true;

        public void Tick(float milliseconds)
        {
            var delta = milliseconds * 30f * .001f;
            if (Blending)
            {
                BlendElapsed += milliseconds;
                if (BlendElapsed >= BlendDuration)
                {
                    BlendElapsed = BlendDuration;
                    Blending = HasPrevious = false;
                    Frame = Math.Min(duration(Phase), Math.Max(0, (float)Math.Floor(Frame)));
                    Flags = 2;
                    PreviousFrame = 0;
                    PreviousFlags = 2;
                    PreviousWeight = 0;
                    Release = Kind == 0;
                    Revision++;
                    DescriptorRebuilt?.Invoke();
                }
                else PreviousWeight = 1f - BlendElapsed / BlendDuration;
            }
            var mode = !Blending && (Kind == 2 || (Kind == 1 && !Release)) ? 1 : 2;
            var before = (float)Math.Floor(Frame);
            Ended = LovePlusNativeMotionTiming.StepClock(ref Frame, duration(Phase), 1, delta, ref Flags, mode);
            if (HasPrevious)
                LovePlusNativeMotionTiming.StepClock(ref PreviousFrame, previousDuration, 1, delta, ref PreviousFlags, mode);
            if (!Ended || Blending || !Release || Phase < 1 || Phase > Count || Count == 1 ||
                ((Count == 2 || Count == 3) && Phase == Count)) return;
            // Mono may keep an intermediate in double precision. ARM rounds
            // VADD.F32 before VSUB.F32; at an exact boundary this controls
            // whether the new descriptor is stepped at all (and its end bit).
            var sum = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(before + delta));
            var remainder = sum - (float)Math.Floor(Frame);
            Phase = Phase == Count ? 1 : Phase + 1;
            Frame = 0;
            Flags = 2;
            if (remainder > 0)
                LovePlusNativeMotionTiming.StepClock(ref Frame, duration(Phase), 1, remainder, ref Flags, 0);
            Release = Kind == 0;
            Revision++;
            DescriptorRebuilt?.Invoke();
        }
    }
}
