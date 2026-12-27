using System;
using System.Linq;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo
{
    // The title borrows credentials only, never the relationship memory.
    internal sealed class LovePlusAiRoomLink
    {
        internal LovePlusAiSettings Settings;
        internal LovePlusAiMemoryStore Memory;
        internal string[] PhoneContext;
        internal LovePlusContextTrace SmsContext;
        LovePlusCompanionOptions options;
        internal LovePlusCompanionOptions.Profile Profile;
        Lazy<Journal.History> sms;
        internal Func<LovePlusCompanionWorld> World;
        internal LovePlusCompanionMind Mind { get; private set; }
        internal string Impression(LovePlusAiReply reply) => Mind == null ? "off" : reply.impression;

        // Use native facial selectors only as a fallback for an unadorned beat.
        // A new reaction or an explicit request always wins over residual mood.
        internal string Tone(LovePlusAiReply reply, string line)
        {
            if (Mind == null || reply.ExplicitExpression || reply.ExplicitMotion ||
                (reply.motion != null && reply.motion != "idle" && reply.motion != "stand") ||
                (reply.expression != null && reply.expression != "neutral" && reply.expression != "face_000"))
                return null;
            if (string.IsNullOrEmpty(reply.mood))
                reply.mood = Mind.PerformanceHint(line, reply.impression);
            return reply.mood;
        }

        internal void Soften(LovePlusAiReply reply, string line)
        {
            var tone = Tone(reply, line);
            uint face = tone switch
            {
                LovePlusAiMoodState.Sulky => 2,
                LovePlusAiMoodState.Worried => 21,
                LovePlusAiMoodState.Affectionate or LovePlusAiMoodState.Happy => 5,
                LovePlusAiMoodState.Shy => 10,
                _ => 0
            };
            if (face != 0) reply.expression = LovePlusAiPerformanceCatalog.FaceId(face);
        }
        Journal.Pending pending;
        int owner;

        // Defer reading sealed pages until a real conversation (rather than a
        // menu availability check). One session shares one live call archive.
        internal JArray Messages(string prompt, string line, DateTime now, LovePlusContextTrace trace) =>
            BuildMessages(prompt, line, now, trace, forDirector: false);

        internal JArray BuildMessages(string prompt, string line, DateTime now, LovePlusContextTrace trace, bool forDirector)
        {
            var history = sms.Value;
            if (history.roomId != Id || !Allowed(options, history, owner)) throw new InvalidOperationException();
            history.allowSelf = options.CanReflect(history);
            var room = Memory.ForGirl(owner);
            history.memory = LovePlusMemoryAccess.Open(options, Memory.FilePath);
            string topic = null;
            Mind = null;
            if (World != null && (options.World || options.Personal))
            {
                var facts = new LovePlusCompanionTools(World(), history, pending, line, options.World,
                    options.Personal, options.Turns, options.Recall, trace, room);
                prompt += "\n" + facts.MeetingContext();
                if (facts.ReadImpressions)
                {
                    Mind = facts.Mind;
                    if (!forDirector) prompt += "\n" + LovePlusCompanionImpression.Rule;
                }
                topic = facts.Topic;
            }
            var messages = new JArray(LovePlusCompanionChat.Message("system",
                prompt + LovePlusCompanionContext.Continuity(room, options.Turns, options.Personal, trace)));
            LovePlusCompanionContext.Append(messages, history.turns, line, true, options.World,
                options.Personal, topic, options.Turns, options.BudgetK, options.Recall, null,
                options.World && options.Personal && history.life.autonomy, history.life.resetAt, now, trace, room, history);
            // AI LOVE PLUS adds its action protocol later, on each request attempt.
            if (!forDirector) Profile.ApplyPrompt(messages, trace);
            messages.Add(LovePlusCompanionChat.Message("user", line));
            if (!LovePlusCompanionContext.Fit(messages, null, options.BudgetK, false, trace))
                throw new InvalidOperationException(LovePlusCompanionContext.TooLarge);
            if (trace?.prepare != null)
            {
                var run = trace.prepare;
                trace.prepare = async token => {
                    await run(token);
                    if (!LovePlusCompanionContext.Fit(messages, null, options.BudgetK, false, trace))
                        throw new InvalidOperationException(LovePlusCompanionContext.TooLarge);
                };
            }
            return messages;
        }

        internal static LovePlusAiMemoryStore CallArchive(LovePlusCompanionOptions options, Journal journal,
            string slot, int girl, Journal.History history)
        {
            if (!Allowed(options, history, girl)) return null;
            return new LovePlusAiMemoryStore(journal.RoomFile(slot, girl, history.roomId));
        }

        static bool Allowed(LovePlusCompanionOptions options, Journal.History history, int girl) =>
            options != null &&
            history != null && history.girl == girl && Guid.TryParseExact(history.roomId, "N", out _) &&
            options.SharedRoom(history.roomId);

        internal string Id;
        internal bool HasDateOpening;
        internal Action<string> ForgetPrivate;

        internal (string id, string line) DateOpening(DateTime now)
        {
            if (!options.ReflectionRooms.Contains(Id) || !options.DateChats.Contains(Id) ||
                options.Turns <= 0 || Memory.SaveFailed) return default;
            var history = sms.Value;
            if (history.roomId != Id || !Allowed(options, history, owner) || !options.CanReflect(history) ||
                history.life.self?.items.Any(i => i.opener != null && i.Visible(now)) != true) return default;
            history.allowSelf = true;
            var data = new LovePlusCompanionWorld { girl = owner, now = now, allowDateOpening = true };
            return new LovePlusCompanionMind(data, history, options.Turns, options.Recall, Memory.ForGirl(owner)).DateOpening();
        }

        // Called only after a live date exposes an enabled meal or extra stop. Read
        // full, authorized sources lazily and never start a model request here.
        internal (LovePlusDateMeal meal, int? stop, string approach) DateWish(DateTime now, int month, bool dining,
            LovePlusCompanionWorld.Place[] stops)
        {
            if (!options.ReflectionRooms.Contains(Id) || !options.DateChats.Contains(Id)) return default;
            var history = sms.Value;
            if (history.roomId != Id || !Allowed(options, history, owner) || !options.CanReflect(history) ||
                history.life.self?.items.Any(i => (dining && i.meal != null ||
                    stops.Length > 0 && i.nextSpot.HasValue) && i.Visible(now)) != true || Memory.SaveFailed)
                return default;
            history.allowSelf = true;
            var data = new LovePlusCompanionWorld { girl = owner, now = now };
            data.places.AddRange(stops);
            if (dining && history.life.self.items.Any(i => i.meal != null && i.Visible(now)))
                data.mealTopics = LovePlusDemoBootstrap.MealTopics(month);
            return new LovePlusCompanionMind(data, history, options.Turns, options.Recall, Memory.ForGirl(owner)).DateWish();
        }

        internal static LovePlusAiSettings TitleModel(LovePlusCompanionOptions options, Journal journal,
            string slot, string key, int lover, int girl)
        {
            if (options == null || !options.ProfileFor(slot + "/" + girl).enabled ||
                options.RoomModels.Count == 0 || journal == null || key == null ||
                lover != girl || (uint)girl >= LovePlusProgressionState.GirlCount ||
                !LovePlusJsonSaveStore.IsStorySlot(slot)) return null;
            var id = journal.ReadForRoom(slot, girl, key).roomId;
            return id != null && options.RoomModels.Contains(id) ? Model(options) : null;
        }

        static LovePlusAiSettings Model(LovePlusCompanionOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.Key) || string.IsNullOrWhiteSpace(options.Model) ||
                !LovePlusCompanionChat.TryEndpoint(options.Url, out var endpoint)) return null;
            const string suffix = "/chat/completions";
            var settings = new LovePlusAiSettings();
            settings.chat.base_url = endpoint.AbsoluteUri.Substring(0, endpoint.AbsoluteUri.Length - suffix.Length);
            settings.chat.model = options.Model.Trim();
            settings.chat.api_key = options.Key;
            settings.Validate();

            return settings;
        }

        internal static LovePlusAiRoomLink Open(LovePlusCompanionOptions options, Journal journal,
            string slot, string key, int lover, int girl, Journal.Pending pending)
        {
            if (options == null || !options.Enabled || journal == null || key == null ||
                !LovePlusJsonSaveStore.IsStorySlot(slot) || lover != girl || (uint)girl >= LovePlusProgressionState.GirlCount) return null;
            var history = journal.ReadForRoom(slot, girl, key);
            if (!Allowed(options, history, girl)) return null;
            pending?.MergeInto(history);

            var settings = Model(options);
            if (settings == null) return null;
            var facts = history.events.AsEnumerable().Reverse().Take(8).Reverse().Select(e => "经历：" + e).ToList();
            if (options.Personal)
                facts.AddRange(history.life.notes.Where(n => n.Dated && !n.done).Select(n => "记事本：" + n.Display));
            return new LovePlusAiRoomLink {
                ForgetPrivate = id => journal.ForgetCall(slot, girl, history.roomId, id, pending),
                Id = history.roomId, Settings = settings, options = options, owner = girl, pending = pending ?? new Journal.Pending(),
                HasDateOpening = history.life.self?.items.Any(i => i.opener != null) == true,
                Profile = options.ProfileFor(slot + "/" + girl),
                sms = new Lazy<Journal.History>(() => {
                    var all = journal.Read(slot, girl, key);
                    pending?.MergeInto(all);
                    return all;
                }),
                Memory = new LovePlusAiMemoryStore(journal.RoomFile(slot, girl, history.roomId)),
                PhoneContext = facts.ToArray(), SmsContext = history.context
            };
        }

        internal static LovePlusAiHeroineMemory ForPhone(LovePlusCompanionOptions options, Journal journal,
            string slot, int girl, Journal.History history)
        {
            if (history == null || options == null || journal == null || history.girl != girl) return null;
            history.memory = null;
            history.allowSelf = options.CanReflect(history);
            if (options.Turns <= 0 || !options.Enabled || !options.Record || !options.Share) return null;
            if (Guid.TryParseExact(history.roomId, "N", out _))
                history.memory = LovePlusMemoryAccess.Open(options, journal.RoomFile(slot, girl, history.roomId));
            if (!Allowed(options, history, girl)) return null;
            return CallArchive(options, journal, slot, girl, history)?.ForGirl(girl);
        }
    }
}
