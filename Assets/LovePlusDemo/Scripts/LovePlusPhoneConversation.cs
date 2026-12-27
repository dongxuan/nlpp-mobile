using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using Api = LovePlus.Scenario.LovePlusCompanionChat;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using World = LovePlus.Scenario.LovePlusCompanionWorld;

namespace LovePlus.Demo
{
    // Driven by the RT room, never by the lifetime of a view or by a worker callback.
    internal sealed class LovePlusPhoneConversation
    {
        internal sealed class Line
        {
            public string Text, Time;
        }

        readonly LovePlusCompanionOptions options;
        readonly Func<World> snapshot;
        readonly Func<DateTime, int> activity;
        readonly Action<Journal.Turn> save;
        internal readonly List<Line> Outbox = new List<Line>();
        internal Journal.History History;
        internal Func<LovePlus.AI.LovePlusAiHeroineMemory> RoomContext;
        internal Journal.Pending Pending;
        internal string Draft, Error, Diagnostic, LastRequest;
        internal string Sender;
        internal bool Authorized => Sender != null && options.Senders.Contains(Sender);
        internal bool Unread, Waiting, StorageError;
        internal int Version, ReadCount, Girl;
        internal string ReadAt, Acknowledgement, AckAt;
        internal LovePlusCompanionTools Suggestion;
        internal string OfferedText;
        internal DateTime OfferedAt;
        internal Func<JArray, JArray, CancellationToken, Task<Api.Result>> Transport;
        // Keep timing on the RT session. Closing the panel must not reveal later bubbles.
        readonly Random random = new Random();
        internal readonly List<Line> Incoming = new List<Line>();
        internal bool Typing;
        string[] reply;
        string impression;
        float due, first, started, readStarted, bubbleDue, typingAt;
        float lastDelivery = float.NegativeInfinity;
        float glanceAt;
        int pace, nextPace;
        float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);
        bool ActiveChat(float time) => time - lastDelivery < 90f;

        float Glance(DateTime now, float time, int pace)
        {
            if (pace == 0) return 0;
            int label = activity(now);
            float seconds = label switch
            {
                38 or 39 or 40 => Range(12, 30),
                29 or 30 or 32 or 33 or 34 or 36 or 37 => Range(5, 11),
                _ when ActiveChat(time) => Range(1, 3.5f),
                31 or 35 => Range(2, 5),
                _ => Range(3, 8)
            };
            return seconds * (pace == 2 ? 2f : 1f);
        }

        // Reading, deciding and typing overlap with inference (including any tool calls).
        void ScheduleBubble(float time)
        {
            int index = Incoming.Count;
            var text = reply[index];
            float firstDelay = 0, typing = 0;
            if (pace == 0)
                firstDelay = index == 0 ? 0 : Math.Min(1.4f, Math.Max(.55f, .42f + text.Length * .025f));
            else
            {
                float factor = (pace == 2 ? 1.8f : 1f) * (plan?.Mind?.ReplyTempo ?? 1f);
                if (index == 0)
                {
                    int length = Outbox.Take(count).Sum(line => line.Text.Length);
                    float reading = Math.Min(9, length / Range(8, 14));
                    firstDelay = (reading + (ActiveChat(time) ? Range(.5f, 1.6f) : Range(1, 3))) * factor;
                }
                else firstDelay = Range(.5f, 1.6f) * factor;
                // A few characters per second, with a ceiling for unusually long model outputs.
                typing = Math.Min(13f, .65f + text.Length / Range(3.6f, 5.8f)) * factor;
            }
            float from = index == 0 ? readStarted : time;
            bubbleDue = Math.Max(time, from + firstDelay + typing);
            typingAt = bubbleDue - Math.Min(typing, 4f);
            Typing = false;
        }

        void Deliver(DateTime now, float time)
        {
            if (time < bubbleDue)
            {
                Typing = time >= typingAt;
                return;
            }
            Typing = false;
            lastDelivery = time;
            Incoming.Add(new Line { Time = Stamp(now), Text = reply[Incoming.Count] });
            Unread = true;
            if (Incoming.Count < reply.Length)
            {
                ScheduleBubble(time);
                Version++;
                return;
            }
            Commit(now);
        }
        DateTime checkedMinute;
        int count, initialActivity, dispatchActivity;
        bool follow;
        CancellationTokenSource cancel;
        Task<Api.Result> request;
        JArray messages, tools;
        LovePlusContextTrace contextTrace;
        string usage;
        int? firstTotal;
        LovePlusCompanionTools plan;

        internal LovePlusPhoneConversation(LovePlusCompanionOptions config, Func<World> read,
            Func<DateTime, int> label, Action<Journal.Turn> commit)
        {
            options = config;
            snapshot = read;
            activity = label;
            save = commit;
            Transport = (body, schema, token) => Api.SendAsync(options.Url, options.Model,
                options.Key, body, token, tools: schema, effort: options.Effort);
        }

        internal static string Stamp(DateTime now) => now.ToString("yyyy-MM-dd HH:mm:ss.fff",
            System.Globalization.CultureInfo.InvariantCulture);
        internal bool Ready => options.Enabled && options.Online && !string.IsNullOrWhiteSpace(options.Key) &&
            !string.IsNullOrWhiteSpace(options.Url) && !string.IsNullOrWhiteSpace(options.Model);

        internal bool Enqueue(string text, DateTime now, float time)
        {
            if (!Ready || !Authorized || string.IsNullOrWhiteSpace(text) || text.Length > 500 ||
                Outbox.Count >= 48 || Error != null) return false;
            if (Outbox.Count == count)
            {
                first = time;
                nextPace = options.ReplyPace;
                glanceAt = time + Glance(now, time, nextPace);
            }
            Outbox.Add(new Line { Text = text, Time = Stamp(now) });
            due = Math.Max(glanceAt, Math.Min(first + 8, time + 2));
            Version++;
            return true;
        }

        internal void Interrupt(string reason)
        {
            if (request == null) return;
            cancel.Cancel();
            Fail(reason);
        }

        internal void Revoke()
        {
            LastRequest = Diagnostic = null;
            Suggestion = null;
            if (Outbox.Count > 0)
            {
                cancel?.Cancel();
                Fail("设置已更改，请确认后重发。");
            }
        }

        internal void Retry(float time)
        {
            if (Error == null || !Authorized || !Ready) return;
            Error = null;
            due = time;
            checkedMinute = default;
            Version++;
        }

        internal void DropBatch()
        {
            if (Error == null) return;
            Outbox.RemoveRange(0, Math.Max(1, count));
            count = ReadCount = 0;
            ReadAt = Acknowledgement = null;
            Error = null;
            Waiting = false;
            checkedMinute = default;
            Version++;
        }

        void Release()
        {
            request = null;
            cancel?.Dispose();
            cancel = null;
        }

        void Fail(string reason)
        {
            Release();
            Waiting = Typing = false;
            Incoming.Clear();
            reply = null;
            Error = Diagnostic = reason;
            Version++;
        }

        static string Activity(int id) => id switch
        {
            25 => "就寝", 29 => "班会", 30 or 32 or 33 or 34 or 36 or 37 => "上课",
            31 => "课间", 35 => "午休", 38 => "社团活动", 39 => "委员会活动", 40 => "打工",
            _ => ""
        };

        internal void Tick(DateTime now, float time)
        {
            if (Outbox.Count == 0 || Error != null || !Authorized || !Ready) return;
            try
            {
                if (reply != null)
                {
                    Deliver(now, time);
                    return;
                }
                if (request != null)
                {
                    if (request.IsCompleted) Complete(now, time);
                    else if (time - started > Api.ChatTimeoutSeconds + 2) Interrupt("等待超时，未自动重发。");
                    return;
                }
                if (time < due) return;
                var minute = now.Date.AddHours(now.Hour).AddMinutes(now.Minute);
                if (Waiting && minute == checkedMinute) return;
                checkedMinute = minute;
                var label = activity(now);
                bool inClass = !options.IgnoreSchedule && (Activity(label) == "上课" || label == 29);
                bool busy = !options.IgnoreSchedule && (label == 25 || inClass);
                if (count == 0) initialActivity = label;
                // Acknowledging a batch locks its read boundary. Later lines can still
                // join it at recess until the request itself has been dispatched.
                int length = 0;
                count = 0;
                foreach (var item in Outbox)
                {
                    length += item.Text.Length + (count > 0 ? 1 : 0);
                    if (count == 12 || length > 500) break;
                    count++;
                }
                if (busy)
                {
                    if (inClass && Acknowledgement == null)
                    {
                        ReadCount = count;
                        ReadAt = AckAt = Stamp(now);
                        bool alternate = (now.Day + now.Hour) % 2 == 0;
                        Acknowledgement = Girl switch
                        {
                            1 => alternate ? "嘘，上课呢。下课再聊！" : "等凛子下课啦。",
                            2 => alternate ? "还在上课哦，等我一下～" : "等一下哦，下课我再回你。",
                            _ => alternate ? "现在还在上课，等下课再聊好吗？" : "我看到啦。下课再回你哦。"
                        };
                        Unread = true;
                    }
                    Waiting = true;
                    Version++;
                    return;
                }
                Waiting = false;
                if (ReadCount != count) ReadAt = Stamp(now);
                ReadCount = count;
                dispatchActivity = label;
                readStarted = time;
                pace = nextPace;
                follow = false;
                var text = string.Join("\n", Outbox.Take(count).Select(l => l.Text));
                var share = options.Record && options.Share;
                var personal = share && options.Personal;
                var data = options.World || share ? snapshot() : new World { now = now, girl = Girl };
                Pending.MergeInto(History);
                contextTrace = new LovePlusContextTrace();
                LovePlus.AI.LovePlusAiHeroineMemory room = null;
                if (share && !StorageError && RoomContext != null)
                {
                    try { room = RoomContext(); }
                    catch (Exception) { /* An unavailable room must not block SMS delivery. */ }
                }
                plan = new LovePlusCompanionTools(data, History, Pending, text, options.World, personal, options.Turns, options.Recall, contextTrace, room);
                tools = options.Tools && (options.World || personal) ? plan.Schema() : null;
                var prompt = plan.Context(tools != null);
                if (share)
                {
                    prompt += "\n这轮消息的发送时间：" + string.Join("、", Outbox.Take(count).Select(l => l.Time.Substring(0, 16)));
                    if (Activity(label) != "") prompt += "\n此刻的作息：" + Activity(label);
                    if (initialActivity != label && Activity(initialActivity) != "")
                        prompt += "\n收到第一条消息时的作息：" + Activity(initialActivity);
                    if (Acknowledgement != null) prompt += "\n你在" + AckAt.Substring(0, 16) + "已回过「" + Acknowledgement + "」，现在接着聊。";
                }
                messages = Api.Compose(Girl, data.Time + " " + data.mood, text, History, share, options.World, personal,
                    data.characterType, plan.Topic, options.Turns, options.BudgetK, options.Recall, prompt, tools, data.now, contextTrace, room,
                    structuredSms: plan.ReadImpressions);
                options.ProfileFor(Sender).ApplyPrompt(messages, contextTrace);
                usage = "";
                firstTotal = null;
                LastRequest = null;
                Suggestion = null;
                Start(time);
            }
            catch (Exception) { Fail("消息未能送达，请检查连接设置。"); }
        }

        void Start(float time)
        {
            var schema = follow ? null : tools;
            if (!LovePlusCompanionContext.Fit(messages, schema, options.BudgetK, Api.DeepSeek(options.Url), contextTrace))
            { Fail(LovePlusCompanionContext.TooLarge); return; }
            started = time;
            cancel = new CancellationTokenSource();
            request = Dispatch(schema, cancel.Token);
            Version++;
        }

        async Task<Api.Result> Dispatch(JArray schema, CancellationToken token)
        {
            if (!follow && contextTrace.prepare != null)
            {
                await contextTrace.Prepare(token);
                if (!LovePlusCompanionContext.Fit(messages, schema, options.BudgetK, Api.DeepSeek(options.Url), contextTrace))
                    return new Api.Result { Error = LovePlusCompanionContext.TooLarge };
            }
            var body = Api.Payload(options.Url, options.Model, messages, schema, options.Effort);
            LastRequest += body.ToString() + "\n";
            usage += (follow ? "\n查询后 " : "首次 ") + LovePlusCompanionContext.Stats(messages, schema);
            Diagnostic = usage + "\n正在等待回复";
            return await Transport(messages, schema, token);
        }

        void Complete(DateTime now, float time)
        {
            var result = request.Status == TaskStatus.RanToCompletion ? request.Result : null;
            Release();
            if (result == null || result.Error != null) { Fail(result?.Error ?? "连接中断。"); return; }
            usage += "\n" + result.Usage;
            if (!follow) firstTotal = result.Tokens;
            else if (firstTotal.HasValue && result.Tokens.HasValue)
                usage += "\n两次合计 " + (firstTotal.Value + result.Tokens.Value) + " Token";
            if (result.Calls != null)
            {
                if (now.Date != checkedMinute.Date || activity(now) != dispatchActivity)
                { Fail("作息已经变化，未继续查询。"); return; }
                if (follow || tools == null || !plan.TryFollowUp(messages, result.Calls, out var next))
                { Fail("查询未获授权或接口不支持，请检查查询方式。"); return; }
                follow = true;
                messages = next;
                Start(time);
                return;
            }
            if (!LovePlusCompanionImpression.TrySms(result.Text, out var body, out var signal))
            { Fail("没有收到可读的短信。"); return; }
            impression = plan.ReadImpressions ? signal : "off";
            reply = body.Split(new[] { '\n' }, 3, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
            Diagnostic = usage + "\n已收到回复";
            ScheduleBubble(time);
            Deliver(now, time);
        }

        void Commit(DateTime now)
        {
            var batch = Outbox.Take(count).ToArray();
            var turn = new Journal.Turn
            {
                id = Guid.NewGuid().ToString("N"), parts = batch.Select(l => l.Text).ToArray(),
                sentAt = batch.Select(l => l.Time).ToArray(), readAt = ReadAt, repliedAt = Incoming[0].Time,
                bubbleAt = Incoming.Count > 1 ? Incoming.Select(l => l.Time).ToArray() : null,
                sent = string.Join("\n", batch.Select(l => l.Text)), received = string.Join("\n", reply),
                activity = Activity(initialActivity), acknowledgement = Acknowledgement, ackAt = AckAt,
                personal = options.Record && options.Share, world = options.World,
                insight = plan.Insight, expanded = options.Record && options.Share && options.Personal,
                impression = impression,
                trace = contextTrace
            };
            try { save(turn); }
            catch (Exception) { Pending.Stage(turn); StorageError = true; }
            History.Append(turn);
            Diagnostic = "本地 " + History.turns.Count + " 轮 · 预算 " + LovePlusCompanionContext.BudgetLabel(options.BudgetK) + "\n" + usage;
            if (plan.Trace.Count > 0) Diagnostic += "\n" + string.Join("\n", plan.Trace);
            Suggestion = plan.Suggestion != null || plan.PromiseDraft != null ? plan : null;
            OfferedText = turn.sent;
            OfferedAt = now;
            Unread = true;
            Outbox.RemoveRange(0, count);
            Incoming.Clear();
            reply = null;
            if (Outbox.Count > 0 && nextPace != 0) due = Math.Max(due, lastDelivery + Range(1, 3));
            count = ReadCount = 0;
            Acknowledgement = ReadAt = null;
            Version++;
        }
    }
}
