using System;
using System.Collections.Generic;

namespace LovePlus.Scenario
{
    // Local receipts only. Neither the floor IDs nor these labels belong in a model request.
    [UnityEngine.Scripting.Preserve]
    public sealed class LovePlusContextTrace
    {
        public string current;
        public bool offline;
        public HashSet<string> firstOnly = new HashSet<string>();
        private bool fitted;
        public List<string> ordered = new List<string>();
        public HashSet<string> extracts = new HashSet<string>();
        public HashSet<string> quotes = new HashSet<string>();
        public Dictionary<string, string> summaries = new Dictionary<string, string>();
        // Membership survives the next request even when the digest is no longer included.
        public Dictionary<string, string> archived = new Dictionary<string, string>();

        public void Include(string id, bool excerpt = false)
        {
            ordered.Add(id);
            if (excerpt && !string.IsNullOrEmpty(id)) extracts.Add(id);
        }

        public void Fit(int remainingPairs)
        {
            bool followUp = fitted;
            fitted = true;
            int drop = ordered.Count - Math.Max(0, remainingPairs);
            if (drop <= 0) return;
            for (int i = 0; i < drop; i++)
            {
                if (followUp) firstOnly.Add(ordered[i]);
                else extracts.Remove(ordered[i]);
            }
            ordered.RemoveRange(0, drop);
        }

        public void Quote(string id)
        {
            if (!string.IsNullOrEmpty(id)) quotes.Add(id);
        }

        public void Digest(string id, string label)
        {
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(label)) summaries[id] = label;
        }

        public void Complete(string id, LovePlusContextTrace previous)
        {
            current = id;
            if (previous != null && previous != this)
                foreach (var pair in previous.archived) archived[pair.Key] = pair.Value;
            foreach (var pair in summaries) archived[pair.Key] = pair.Value;
        }

        public void Forget(string id)
        {
            if (current == id) current = null;
            ordered.RemoveAll(x => x == id);
            extracts.Remove(id);
            firstOnly.Remove(id);
            quotes.Remove(id);
            summaries.Remove(id);
            archived.Remove(id);
        }

        public static string Label(LovePlusContextTrace trace, string id)
        {
            if (trace == null || string.IsNullOrEmpty(id)) return "上下文未知";
            if (trace.offline) return "离线演示 · 未发送";
            if (id == trace.current) return "本楼提问已传 · 回复未回传";
            if (trace.firstOnly.Contains(id))
            {
                var first = trace.extracts.Contains(id) ? "摘录仅首次请求已传" : "原文仅首次请求已传";
                if (trace.quotes.Contains(id)) first += " · 续传摘录";
                return trace.summaries.TryGetValue(id, out var name) ? first + " · " + name :
                    trace.archived.TryGetValue(id, out name) ? first + " · 曾归入" + name : first;
            }
            var full = trace.ordered.Contains(id) && !trace.extracts.Contains(id);
            var quote = trace.extracts.Contains(id) || trace.quotes.Contains(id);
            var summary = trace.summaries.TryGetValue(id, out var label);
            var status = full ? "原文已传" : quote ? (summary ? "已传摘录" : "只传摘录") :
                summary ? "只传摘要" : "未进入上下文";
            if (summary) return status + " · " + label;
            return trace.archived.TryGetValue(id, out label) ? status + " · 曾归入" + label : status;
        }
    }
}
