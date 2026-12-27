using System;
using System.Linq;
using System.Globalization;
using LovePlus.Scenario;
using World = LovePlus.Scenario.LovePlusCompanionWorld;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        static string CompanionText(string value, int limit)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var clean = string.Join(" ", value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (clean.Length <= limit) return clean;
            return clean.Substring(0, char.IsHighSurrogate(clean[limit - 1]) ? limit - 1 : limit) + "…";
        }

        // Partial LPKs and legacy saves can lack individual owners. Missing facts
        // stay unknown. Never present the WEB page, start a transaction or roll RNG.
        static void OptionalFact(Action read)
        {
            try { read(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NotSupportedException || ex is FormatException ||
                ex is ArgumentException || ex is System.IO.IOException || ex is System.IO.InvalidDataException ||
                ex is System.Collections.Generic.KeyNotFoundException) { }
        }

        LovePlusCompanionPersona.Bond CurrentBond(int girl)
        {
            var lover = persistentSession?.Progression.LoverMode;
            if (companionOptions?.Record != true || !companionOptions.Share ||
                lover == null || !lover.IsActive || lover.GirlId != girl) return default;
            return new LovePlusCompanionPersona.Bond(girl, lover.CharacterType, lover.Feeling, lover.Friendship);
        }

        World ReadCompanionWorld(bool full)
        {
            var owner = persistentSession;
            var lover = owner.Progression.LoverMode;
            var state = owner.ScenarioState;
            var now = LoverLocalNow;
            var result = new World { now = now, girl = lover.GirlId };
            var anniversary = owner.Progression.ProfileConfessionDate ?? lover.RelationshipStartedDate;
            LovePlusLoverCalendar calendar = null;
            OptionalFact(() => calendar = new LovePlusLoverCalendar(owner.StoryMode.Profile, anniversary, lover.GirlId));
            var presentation = calendar == null ? null :
                new LovePlusLoverCalendarPresentation(calendar, anniversary, lover.GirlId, lover.Appointments);
            LovePlusFriendMailTextCatalog text = null;
            OptionalFact(() => text = LovePlusFriendMailTextCatalog.TryLoadFromResources());
            var personal = full && companionOptions.Record && companionOptions.Share && companionOptions.Personal;
            var relation = full && companionOptions.Record && companionOptions.Share;
            if (personal && companionOptions.World)
                OptionalFact(() => ReadPersonalThings(result, lover, text));
            if (relation)
            {
                var bond = CurrentBond(lover.GirlId);
                result.characterType = bond.Type;
                result.feelingLevel = bond.Feeling ?? result.feelingLevel;
                result.intimacy = bond.Familiarity ?? result.intimacy;
                result.mood = bond.Tone;
            }
            OptionalFact(() =>
            {
                if (LovePlusLoverWeatherResolver.TryResolve(now, calendar?.ForcedSunny(now.Date), out var current, out _) &&
                    current.selected < 4) result.weather = new[] { "晴", "阴", "雨", "雪" }[current.selected];
            });
            var published = new System.Collections.Generic.Dictionary<int,string>();
            if (text != null)
            {
                OptionalFact(() =>
                {
                    foreach (var article in LovePlusLocalWebPages.News(now.Date).Concat(LovePlusLocalWebPages.Programmes(now.Date))
                        .OrderByDescending(a => a.Hot).Take(32))
                    {
                        OptionalFact(() =>
                        {
                            var title = CompanionText(article.Title(text), 72);
                            if (title == "") return;
                            if (full && article.ProgrammeKey >= 0) published[article.ProgrammeKey] = title;
                            if (result.news.Contains(title)) return;
                            result.news.Add(title);
                            if (full) result.stories.Add((article.Kind == 3 ? "报道 " : "节目介绍 ") +
                                title + " · " + CompanionText(article.Body(text), 320));
                        });
                    }
                });
                if (full)
                {
                    var map = new LovePlusLoverTownMap(state);
                    for (int area = 0; area < 7; area++)
                        OptionalFact(() =>
                        {
                            var meals = Array.Empty<int>();
                            if (personal) OptionalFact(() => meals = LovePlusLoverDateRainyMapSelection
                                .BuildMealCandidates(state, area).Select(c => c.Spot).ToArray());
                            foreach (var entry in map.OpenArea(area))
                                OptionalFact(() =>
                                {
                                    var name = CompanionText(text.Resolve(0x301, entry.NameIndex), 36);
                                    if (name == "") return;
                                    var p = new World.Place { spot = entry.Spot, name = name, meal = meals.Contains(entry.Spot),
                                        area = CompanionText(text.Resolve(0x300, entry.Area + 2), 20),
                                        accessible = personal && entry.Level > 0 &&
                                            LovePlusLoverAppointmentCatalog.Entries.Any(r => r.Spot == entry.Spot),
                                        avoid = lover.CharacterType is int t &&
                                            !LovePlusLoverDateDestinationRules.LikesSpotWithoutMapOverrides(entry.Spot, (uint)lover.GirlId, t) };
                                    if (lover.CharacterType is int kind && (uint)kind < 4)
                                    {
                                        var catalog = LovePlusLoverAppointmentCatalog.Entries.FirstOrDefault(r => r.Spot == entry.Spot);
                                        p.favorite = catalog?.Preference(lover.GirlId, kind) == 2;
                                    }
                                    result.places.Add(p);
                                    p.info = CompanionText(string.Join(" ", LovePlusTownMapInfo.Texts(entry.Spot, now.Date)
                                        .Take(2).Select(i => text.Resolve(0x302, i))), 70);
                                });
                        });
                }
            }
            var main = lover.Appointments.MainDate;
            if (main?.Date is DateTime date)
            {
                var spot = result.places.FirstOrDefault(p => p.spot == main.Spot);
                result.bookedTime = date;
                result.bookedSpot = main.Spot;
                result.booking = date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " " + spot?.name;
            }
            for (int i = 0; i < (full ? 8 : 1); i++)
            {
                var day = now.Date.AddDays(i);
                var row = new World.Day { date = day };
                result.days.Add(row);
                if (personal || !full)
                {
                    if (main?.Date?.Date == day) row.appointment = result.booking;
                    foreach (int index in new[] { 2, 3 })
                    {
                        var record = lover.Appointments.Record(index);
                        if (record?.IsActive == true && record.Date?.Date == day)
                            row.appointment += (index == 2 ? " 见面 " : " 旅行 ") + record.Date.Value.ToString("HH:mm");
                    }
                }
                if (!full) continue;
                // Intersect with material already published today. Never read
                // future news into a call or take the preview date for a showing.
                if (published.Count != 0) OptionalFact(() =>
                {
                    foreach (var a in LovePlusLocalWebPages.Programmes(day))
                        if (a.OnSchedule && published.TryGetValue(a.ProgrammeKey, out var title) && !row.programmes.Contains(title))
                            row.programmes.Add(title);
                });
                OptionalFact(() =>
                {
                    var holiday = LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(day);
                    if (calendar != null)
                        row.parkOpen = new[] { 115, 117, 121 }.Any(q => calendar.TryIsDay(day, q, out var yes) && yes);
                    row.calendar = holiday || day.DayOfWeek == DayOfWeek.Sunday ? "学校休息" : "上课日";
                    if (presentation == null) return;
                    foreach (var e in presentation.Resolve(day).Events)
                    {
                        if (e.EventId >= 55 || (!personal && (e.EventId <= 3 || e.EventId == 26 ||
                            e.EventId == 39 || e.EventId == 46))) continue;
                        row.calendar += " " + (e.EventId == 3 ? "对方生日" : e.Label);
                    }
                });
                if (text != null)
                    OptionalFact(() => row.forecast = "预报 " + CompanionText(text.Resolve(0x8700,
                        LovePlusLoverWeatherResolver.LocalWebSummary(day, calendar?.ForcedSunny(day))), 40));
                if (personal && calendar != null && string.IsNullOrEmpty(result.booking) && string.IsNullOrEmpty(row.appointment))
                    OptionalFact(() =>
                    {
                        var school = state.ReadBitFlag(0x01000012) != 0 || state.ReadBitFlag(0x02000012) != 0 ||
                            state.ReadBitFlag(0x03000012) != 0;
                        row.bands = LovePlusLoverAppointmentTime.PermittedBands(now, day,
                            LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(day), state.ReadBitFlag(0x0400063c) != 0,
                            lover.Appointments.Record(2), band => LovePlusLoverTelephoneRules.IsCalendarBusy(band,
                                q => calendar.TryIsDay(day, q, out var answer) ? answer : throw new NotSupportedException(), false, school));
                    });
            }
            if (personal)
            {
                OptionalFact(() =>
                {
                    var entries = LovePlusLoverTelephoneMenu.Read(CreateLoverTelephoneMenuInput(null));
                    result.reserve = entries.Any(e => e.AvailabilityKnown && e.Action == LovePlusLoverTelephoneMenuAction.ReserveDate);
                    result.meet = entries.Any(e => e.AvailabilityKnown && e.Action == LovePlusLoverTelephoneMenuAction.InviteOut);
                });
                OptionalFact(() =>
                {
                    var games = LovePlusLoverMiniGameMenu.Read(state, out _);
                    result.availableGames = string.Join("、", games.Select(i => new[] { "对战方块", "兵蜂", "功夫" }[i]));
                    result.games = games.Count > 0;
#if LOVEPLUS_CASUAL_GAMES
                    result.availableGames += "、五子棋";
                    var journal = owner.Progression.CaptureSnapshot().casual_games?[lover.GirlId];
                    if (journal?.memories == true)
                        foreach (var entry in journal.History().Where(e => e.HasSummary && e.Time.Length >= 10).Take(3))
                            result.records.Add(CompanionText(entry.Time + " 五子棋（对方玩家视角）" + entry.Outcome + " " + entry.Details, 96));
#endif
                });
            }
            return result;
        }

        static void ReadPersonalThings(World world, LovePlusLoverModeState lover, LovePlusFriendMailTextCatalog text)
        {
            if (text != null && lover.Inventory != null)
            {
                for (int i = 0; i < 513; i++)
                {
                    var owns = lover.Inventory.TryReadSecondaryOwned(i, out var value) && value;
                    DateTime? given = null;
                    try { lover.Inventory.TryReadGivenDate(i, out given); }
                    catch (FormatException) { /* damaged date is not proof of a gift */ }
                    if (!owns && !given.HasValue) continue;
                    var name = CompanionText(text.Resolve(0x404, i), 40);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (owns) world.belongings[i] = name;
                    if (given.HasValue && given.Value.Date <= world.now.Date)
                        world.gifts.Add(given.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + name);
                }
                world.gifts.Sort((a,b) => string.CompareOrdinal(b, a));
                for (int i = 0; i < 60; i++)
                {
                    var item = CompanionText(text.Resolve(0x40a, i), 40);
                    if (item.Length > 1) world.presents.Add(item);
                }
            }
            var a = lover.Appearance;
            if (a == null) return;
            var facts = new System.Collections.Generic.List<string>();
            if (a.hair_210 >= 0 && a.hair_210 < 3)
            {
                var kind = LovePlusLoverDateHair.Arrangement(world.girl, a.hair_210, a.hair_212);
                facts.Add(new[] { "短发", "中长发", "长发" }[a.hair_210] + (kind == 1 ? "，扎起" : kind == 2 ? "，放下" : ""));
            }
            if (a.style_263 is sbyte style && style >= 0 && style < 3)
                facts.Add("平常偏好" + LovePlusCompanionLook.Styles[style] + "风格");
            void Describe(LovePlusCoordinateAppearance outfit, string label)
            {
                if (outfit?.IsValid != true) return;
                var body = LovePlusLoverDateAccessories.GetBody((uint)world.girl, outfit.Cloth[0]);
                if (body != null && body.style >= 0 && body.style < 3)
                    facts.Add(label + "衣着风格 " + LovePlusCompanionLook.Styles[body.style]);
                foreach (int selector in outfit.Items.Concat(outfit.GeneratedItems).Where(i => i >= 0).Distinct())
                {
                    var item = LovePlusLoverDateAccessories.GetItem(selector);
                    if (item != null && (item.flags & 3) == 0 && world.belongings.TryGetValue(item.owned, out var name))
                        facts.Add(label + "饰品 " + name);
                }
            }
            world.outfit = string.Join("，", facts);
            OptionalFact(() => Describe(a.casual_descriptor_0c, "便装记录"));
            OptionalFact(() => Describe(a.date_descriptor_48, "约会记录"));
            world.outfit = string.Join("，", facts);
        }

        // Read-only UI in the active RT save. A date runs outside LoverHome, so
        // don't use phone availability, mutate PendingFor or request online data.
        ILookup<DateTime, string> ReadCompanionPromises() => LovePlusPromiseMarkers.Confirmed(ReadCompanionNotebook());

        LovePlusCompanionLife ReadCompanionNotebook()
        {
            var owner = persistentSession;
            var lover = owner?.Progression?.LoverMode;
            if (companionOptions?.Enabled != true || !companionOptions.Record || companionStorageError ||
                lover?.IsActive != true || owner.Progression.IsRetrospectActive || owner.SkipHome != null ||
                skipSession != null || profilePreviewOnly || IsMyroomDebugTest || dateTravelDebugOriginal != null)
                return null;
            var girl = lover.GirlId;
            var life = pendingOwner == owner && pendingGirl == girl ? pendingMemory?.StagedLife : null;
            if (life == null && owner.LocalContentId != null && companionJournal != null)
            {
                try { life = companionJournal.ReadNotebook(owner.SlotName, girl, owner.LocalContentId); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException ||
                    ex is UnauthorizedAccessException || ex is Newtonsoft.Json.JsonException || ex is ArgumentException)
                {
                    // A missing or unreadable optional notebook must not block a date.
                    return null;
                }
            }
            return life;
        }

        bool MindAllowed => companionOptions != null && companionOptions.Record && companionOptions.Share &&
            companionOptions.Personal && companionOptions.World;

        LovePlusCompanionLook CompanionDateLook()
        {
            var owner = persistentSession;
            if (!MindAllowed || companionStorageError || !CanUseCompanion(owner)) return null;
            try
            {
                int girl = owner.Progression.LoverMode.GirlId;
                var history = owner.LocalContentId == null ? new LovePlusCompanionJournal.History() :
                    companionJournal.Read(owner.SlotName, girl, owner.LocalContentId);
                PendingFor(owner, girl).MergeInto(history);
                if (!history.life.autonomy) return null;
                var data = new World { girl = girl, now = LoverLocalNow };
                OptionalFact(() => ReadPersonalThings(data, owner.Progression.LoverMode,
                    LovePlusFriendMailTextCatalog.TryLoadFromResources()));
                return new LovePlusCompanionMind(data, history, companionOptions.Turns, companionOptions.Recall,
                    LovePlusAiRoomLink.ForPhone(companionOptions, companionJournal, owner.SlotName, girl, history)).look;
            }
            catch (Exception) { return null; } // A damaged phone journal cannot block a native date.
        }

        bool mindActive;
        float nextMindCheck;
        // The local daily note is produced on RT home entry, even without opening WEB or AI mail.
        string companionDailyKey;
        bool companionUnread;
        void CompanionDaily()
        {
            if (companionOptions == null || (!companionOptions.Record && !companionOptions.Online) ||
                companionStorageError || !CanUseCompanion(persistentSession)) return;
            try
            {
                var owner = persistentSession;
                int girl = owner.Progression.LoverMode.GirlId;
                var pending = PendingFor(owner, girl);
                var key = owner.LocalContentId;
                var tag = owner.SlotName + "/" + key + "/" + girl + "/" + LoverLocalNow.Date.Ticks + "/" + companionOptions.Greet;
                var interval = "/" + (LoverLocalNow.Ticks / TimeSpan.TicksPerMinute / 5);
                if (tag + (mindActive ? interval : "") == companionDailyKey) return;
                var history = key == null ? new LovePlusCompanionJournal.History() : companionJournal.Read(owner.SlotName, girl, key);
                pending.MergeInto(history);
                savedPhoneUnread = history.turns.Any(t => t.repliedAt != null && t.seenAt == null);
                if (!companionOptions.Record) { companionDailyKey = tag; return; }
                var life = history.life;
                var last = life.reading.LastOrDefault();
                var old = life.greetingDay;
                var followPlans = companionOptions.Greet && companionOptions.World && companionOptions.Share &&
                    companionOptions.Personal && life.notes.Any(n => n.Dated && !n.done && !n.tentative);
                mindActive = MindAllowed && life.autonomy && companionOptions.Greet;
                var world = ReadCompanionWorld(followPlans || mindActive);
                world.Daily(life, companionOptions.Greet && !mindActive, history.events);
                var sent = mindActive && new LovePlusCompanionMind(world, history, companionOptions.Turns, companionOptions.Recall,
                    LovePlusAiRoomLink.ForPhone(companionOptions, companionJournal, owner.SlotName, girl, history))
                    .Visit(PhoneActivity, savedPhoneUnread || phone?.Unread == true || phone?.Outbox.Count > 0);
                if (sent && history.roomId != null && companionOptions.IncomingCalls.Contains(history.roomId))
                {
                    waitingCall = history.roomId;
                    returnCallUntil = LoverLocalNow.AddMinutes(10);
                }
                if (sent || last != life.reading.LastOrDefault() || old != life.greetingDay)
                {
                    if (pending.Any || key == null) pending.StageLife(life);
                    else companionJournal.SaveLife(owner.SlotName, girl, key, life);
                }
                companionUnread = companionOptions.Greet && life.HasUnread(world.Date);
                companionDailyKey = tag + (mindActive ? interval : "");
            }
            catch (Exception) { companionUnread = false; }
        }

        // Only a matched telephone transaction can report its own outcome.
        LovePlusLoverInvitationTransaction companionInvitation;
        World.Idea companionProposal;
        World.Idea CompanionProposalFor(LovePlusLoverInvitationTransaction tx)
        {
            if (tx == null || tx != companionInvitation || tx.IsSkip || tx.IsMeeting ||
                companionProposal?.route != "date") return null;
            return companionProposal;
        }
        string companionResult;
        void CompanionPhoneResult(bool committed)
        {
            if (companionInvitation == null || !ReferenceEquals(companionInvitation, loverInvitationTransaction)) return;
            var isMeeting = companionInvitation.IsMeeting;
            companionInvitation = null;
            companionProposal = null;
            companionDailyKey = null;
            var appointments = persistentSession.Progression.LoverMode.Appointments;
            var accepted = isMeeting ? appointments.Record(2) : appointments.MainDate;
            companionResult = committed && accepted?.IsActive == true && accepted.Date.HasValue
                ? "游戏已确认" + (isMeeting ? "见面 " : "约会 ") + accepted.Date.Value.ToString("MM/dd HH:mm")
                : committed ? "这次通话没有生成预约。" : "电话流程中断，没有确认预约。";
        }

        void OpenCompanionAction(World.Idea idea)
        {
            var route = idea.route;
            HideLoverMail();
            if (route == "game") { ShowLoverMinigames(); return; }
            ShowLoverTelephone();
            DispatchLoverTelephoneMenu(route == "date" ? LovePlusLoverTelephoneMenuAction.ReserveDate :
                LovePlusLoverTelephoneMenuAction.InviteOut, null);
            companionInvitation = loverInvitationTransaction;
            companionProposal = companionInvitation == null ? null : idea;
            if (companionInvitation == null) companionResult = "电话未接通，请检查时段和游戏资源。";
        }
    }
}
