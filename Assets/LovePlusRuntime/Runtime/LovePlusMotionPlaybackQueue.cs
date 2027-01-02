using System;
using System.Collections.Generic;
using System.Linq;

namespace LovePlus.Scenario
{
    /// <summary>
    /// Tracks the current motion and the presentation owner's five successor slots.
    /// </summary>
    public sealed class LovePlusMotionPlaybackQueue
    {
        private readonly Queue<LovePlusMotionPlaybackRequest> pending =
            new Queue<LovePlusMotionPlaybackRequest>();
        private LovePlusMotionPlaybackRequest current;

        public bool HasCurrent => current != null;
        public LovePlusMotionPlaybackRequest Current => current;
        public bool HasQueued => pending.Count > 0;
        public int PendingCount => pending.Count;
        public LovePlusMotionPlaybackRequest Next => pending.Count == 0 ? null : pending.Peek();
        public bool IsComplete => current == null && pending.Count == 0;
        public uint CurrentSelector => current?.Selector ?? 0u;
        public uint QueuedSelector => pending.Count == 0
            ? 0u
            : pending.Peek().Selector;

        public LovePlusMotionPlaybackRequest Request(
            uint selector,
            IReadOnlyList<uint> arguments,
            bool queued, bool appendToQueue = false, ScenarioRuntime scriptProcess = null)
        {
            var request = new LovePlusMotionPlaybackRequest(selector, arguments, queued, appendToQueue, scriptProcess);
            if (queued && (!appendToQueue || current != null || pending.Count != 0))
            {
                // 0x1fc760 replaces the successor slots even when the model
                // has no current motion. The owner update consumes them.
                if (!appendToQueue) pending.Clear();
                if (pending.Count < 5) pending.Enqueue(request);
                return null;
            }

            if (!queued)
            {
                pending.Clear();
            }
            current = request;
            return request;
        }

        public LovePlusMotionPlaybackRequest CompleteCurrent()
        {
            // 0x1fe394 skips queue consumption when 0x730e44 returns -1.
            if (current == null) return null;
            current = pending.Count == 0 ? null : pending.Dequeue();
            return current;
        }

        public void Cancel()
        {
            current = null;
            pending.Clear();
        }
    }

    public sealed class LovePlusMotionPlaybackRequest
    {
        public LovePlusMotionPlaybackRequest(
            uint selector,
            IReadOnlyList<uint> arguments,
            bool queued = false, bool appendToQueue = false, ScenarioRuntime scriptProcess = null)
        {
            Selector = selector;
            Arguments = arguments?.ToArray() ?? new[] { selector };
            if (Arguments.Count == 0 ||
                Arguments[Arguments.Count - 1] != selector)
            {
                throw new ArgumentException(
                    "Motion ABI arguments must end with the motion selector.",
                    nameof(arguments));
            }
            IsQueued = queued;
            AppendToQueue = appendToQueue;
            ScriptProcess = scriptProcess;
            scriptVersion = scriptProcess?.MotionRequestVersion ?? 0;
            int ArgumentFromTop(int offset, int fallback) => Arguments.Count > offset
                ? unchecked((int)Arguments[Arguments.Count - 1 - offset]) : fallback;
            // Script IR reverses business arguments. The two opcodes have
            // DIFFERENT optional parameter positions (0x3f7ae0 / 0x3f7bf4).
            var blend = ArgumentFromTop(queued ? 2 : 1, 1000);
            BlendMilliseconds = LovePlusNativeMotionTiming.ResolveBlend(selector, blend);
            StartDelayMilliseconds = queued ? 0 : ArgumentFromTop(2, 0);
            InterruptAfterMilliseconds = queued && appendToQueue ? ArgumentFromTop(3, -1) : 0;
            var wait = ArgumentFromTop(1, 500);
            PostTransitionWaitMilliseconds = queued ? (wait < 0 ? 500 : wait) : 500;
        }

        public uint Selector { get; }
        public IReadOnlyList<uint> Arguments { get; }
        public bool IsQueued { get; }
        public bool AppendToQueue { get; }
        public int InterruptAfterMilliseconds { get; }
        public int BlendMilliseconds { get; }
        public int StartDelayMilliseconds { get; }
        public int PostTransitionWaitMilliseconds { get; }
        public ScenarioRuntime ScriptProcess { get; }

        private readonly uint scriptVersion;

        internal void RecordStart(int motionListIndex)
        {
            if (!IsQueued) ScriptProcess?.RecordModelTaskStart(scriptVersion, motionListIndex);
        }
    }
}
