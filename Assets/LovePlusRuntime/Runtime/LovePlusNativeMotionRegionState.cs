using System;
using LovePlus.Scenario;

namespace LovePlus.Models
{
    // 0x221480 / 0x221258 and 0x223098. Resource keys are LPAP identities,
    // not inferred bone regions or generated motion filenames.
    public sealed class LovePlusNativeMotionRegionState
    {
        public sealed class Clock
        {
            public string Resource;
            public float Frame;
            public uint Flags = 2;
        }

        public sealed class Descriptor
        {
            public Clock First;
            public Clock Second;
            public float Weight;
        }

        private readonly string[] resources;
        private readonly Func<string, int> duration;
        private string currentBody;
        private float currentFrame;
        private LovePlusSkinshipLowerMotion skinship;
        private float activeBlendMilliseconds;
        public int Selector { get; private set; }
        public float DurationMilliseconds { get; private set; }
        public float ElapsedMilliseconds { get; private set; }
        public bool Transitioning { get; private set; }
        public bool Pending { get; private set; }
        // Applied in this order by 0x221b3c. The first two bind only the
        // intersection of their tracks; the final descriptor does so when
        // it has a second resource (0x6a1524), otherwise its first tracks.
        public Descriptor[] Descriptors { get; } = new Descriptor[3];

        public LovePlusNativeMotionRegionState(string[] resources, Func<string, int> duration)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.duration = duration ?? throw new ArgumentNullException(nameof(duration));
        }

        private Descriptor Create(string first, string second = null, float firstFrame = 0, float secondFrame = 0)
        {
            float Frame(string resource, float frame) => resource == null ? 0 :
                Math.Min(duration(resource), Math.Max(0, (float)Math.Floor(frame)));
            return new Descriptor
            {
                First = new Clock { Resource = first, Frame = Frame(first, firstFrame) },
                Second = new Clock { Resource = second, Frame = Frame(second, secondFrame) }
            };
        }

        public void Select(int selector, float blendMilliseconds, string baseResource, float baseFrame)
        {
            if (selector < 0 || selector >= resources.Length)
                throw new ArgumentOutOfRangeException(nameof(selector), "No original region resource exists.");
            // An explicit selection owns the result, even if it repeats the
            // current automatic selector. The retiring task must not undo it.
            skinship = null;
            SelectCore(selector, blendMilliseconds, baseResource, baseFrame);
        }

        internal LovePlusSkinshipLowerMotion BeginSkinship(int situation)
        {
            if (skinship != null || (uint)Selector >= resources.Length || resources.Length < 4) return null;
            skinship = new LovePlusSkinshipLowerMotion(this, Selector);
            skinship.Refresh(situation);
            return skinship;
        }

        internal void SelectSkinship(LovePlusSkinshipLowerMotion owner, int selector, bool release)
        {
            if (!ReferenceEquals(owner, skinship)) return;
            if (release) skinship = null;
            SelectCore(selector, 1000, currentBody, currentFrame);
        }

        internal void EndSkinship() => skinship?.Dispose();

        private void SelectCore(int selector, float blendMilliseconds, string baseResource, float baseFrame)
        {
            if (selector == Selector) return;
            if (selector == 0)
            {
                var old = Descriptors[2]?.First.Resource;
                Descriptors[2] = blendMilliseconds > 0 && old != null ?
                    Create(baseResource, old, baseFrame) : null;
                Transitioning = Descriptors[2] != null;
                activeBlendMilliseconds = blendMilliseconds;
                if (Transitioning) Descriptors[2].Weight = 1;
                Descriptors[0] = Descriptors[1] = null;
                Pending = false;
                ElapsedMilliseconds = 0;
            }
            else Pending = true;
            Selector = selector;
            DurationMilliseconds = blendMilliseconds;
        }

        internal void RecordLowerSelectorWithoutResource(int selector, float blendMilliseconds)
        {
            skinship = null;
            if (selector == Selector) return;
            Selector = selector;
            DurationMilliseconds = blendMilliseconds;
            // No new MOT was allocated. Keep the existing descriptor and
            // never attempt to sample a malformed selector from the table.
            Pending = false;
        }

        public void Tick(float milliseconds, string baseResource, float baseFrame, bool bodyBlending)
        {
            currentBody = baseResource;
            currentFrame = baseFrame;
            if (Pending && !Transitioning && !bodyBlending)
            {
                var incoming = resources[Selector];
                if (DurationMilliseconds <= 0)
                {
                    Descriptors[2] = Create(incoming);
                    Descriptors[0] = Descriptors[1] = null;
                }
                else
                {
                    var previous = Descriptors[2]?.First;
                    var outgoing = previous?.Resource;
                    var oldFrame = previous?.Frame ?? 0;
                    Descriptors[2] = Create(incoming, outgoing ?? baseResource,
                        0, outgoing == null ? baseFrame : oldFrame);
                    if (outgoing != null)
                    {
                        Descriptors[0] = Create(baseResource, outgoing, baseFrame, oldFrame);
                        Descriptors[1] = Create(incoming, baseResource, 0, baseFrame);
                    }
                    else Descriptors[0] = Descriptors[1] = null;
                    Transitioning = true;
                    activeBlendMilliseconds = DurationMilliseconds;
                    ElapsedMilliseconds = 0;
                    foreach (var descriptor in Descriptors)
                        if (descriptor != null) descriptor.Weight = 1;
                }
                Pending = false;
            }
            var frames = milliseconds * 30f * .001f;
            if (Transitioning || Selector != 0) Advance(Descriptors[2], frames, 1);
            // A queued selection can have a different duration (including
            // zero). Finish the live blend on its own clock before starting it.
            var durationMs = Transitioning ? activeBlendMilliseconds : DurationMilliseconds;
            if (ElapsedMilliseconds >= durationMs) return;
            ElapsedMilliseconds += milliseconds;
            if (ElapsedMilliseconds >= durationMs)
            {
                if (Transitioning)
                {
                    var current = Descriptors[2]?.First;
                    Descriptors[2] = Selector == 0 ? null :
                        Create(current.Resource, null, current.Frame);
                    Transitioning = false;
                }
                Descriptors[0] = Descriptors[1] = null;
            }
            else
            {
                var weight = 1f - ElapsedMilliseconds / durationMs;
                if (Descriptors[2] != null) Descriptors[2].Weight = weight;
                for (var slot = 0; slot < 2; slot++)
                {
                    Advance(Descriptors[slot], frames, 0);
                    if (Descriptors[slot] != null) Descriptors[slot].Weight = weight;
                }
            }
        }

        public void ReleaseResourceGroup(uint group, Func<string, uint> resourceId)
        {
            // 0x2237f8 / 0x22386c / 0x2238bc really test CMN(group,0x10000)
            // and the resource's low bit. Do not replace this with a guessed
            // high-16 package comparison: valid group releases are no-ops here.
            if (group != 0xffff0000u) return;
            bool Selected(string key) => key != null && (resourceId(key) & 1u) != 0;
            if (Selected(Descriptors[0]?.First.Resource)) Descriptors[0] = Descriptors[1] = null;
            if (!Transitioning) return;
            var primary = Descriptors[2]?.First;
            if (Selected(primary?.Resource))
            {
                Transitioning = false;
                Descriptors[2] = null;
            }
            else if (Selected(Descriptors[2]?.Second.Resource))
            {
                Transitioning = false;
                Descriptors[2] = Create(primary.Resource, null, primary.Frame);
            }
        }

        private void Advance(Descriptor descriptor, float frames, int mode)
        {
            if (descriptor == null) return;
            void Step(Clock clock)
            {
                if (clock.Resource == null) { clock.Flags |= 2; return; }
                LovePlusNativeMotionTiming.StepClock(ref clock.Frame, duration(clock.Resource),
                    1, frames, ref clock.Flags, mode);
            }
            Step(descriptor.First);
            Step(descriptor.Second);
        }
    }
}
