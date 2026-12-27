using System;
using System.Collections.Generic;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        LovePlusCompanionPanel companionPanel;
        LovePlusCompanionOptions companionOptions;
        LovePlusCompanionJournal companionJournal;
        LovePlusPersistentSession pendingOwner;
        int pendingGirl;
        LovePlusCompanionJournal.Pending pendingMemory;
        volatile bool companionStorageError;

        void ConfigureCompanion(bool restored)
        {
            companionOptions = LovePlusCompanionOptions.Load();
            companionJournal = new LovePlusCompanionJournal(Application.persistentDataPath);
            saveStore.SlotReplaced = DetachCompanion;
            if (restored)
                for (int i = 1; i <= LovePlusJsonSaveStore.StorySlotCount; i++) DetachCompanion($"save{i:00}");
            BindCompanion();
        }

        void DetachCompanion(string slot)
        {
            // Import may run on a worker. Never call Unity APIs here.
            try { companionJournal.Detach(slot); }
            catch (Exception) { companionStorageError = true; }
        }

        void ActivateCompanion(LovePlusPersistentSession owner)
        {
            var lover = owner?.Progression?.LoverMode;
            companionOptions?.Activate(lover?.IsActive == true ? owner.SlotName + "/" + lover.GirlId : null);
        }

        void BindCompanion()
        {
            StopMemoryWork();
            ActivateCompanion(persistentSession);
            phone?.Revoke();
            waitingCall = null;
            DismissVideoInvite();
            companionDailyKey = null;
            companionUnread &= companionOptions.Record && companionOptions.Greet;
            saveStore.SessionBoundary = null;
            saveStore.RecoveryRewritten = null;
            if (companionOptions.HasProfiles || companionOptions.Record || companionOptions.Online)
            {
                saveStore.SessionBoundary = CompanionBoundary;
                saveStore.RecoveryRewritten = CarryCompanionHistory;
            }
            if (!companionOptions.Record) pendingMemory?.ClearEvents();
            if (saveStore.SessionBoundary == null) DiscardCompanionMemory();
        }

        void CarryCompanionHistory(string slot, int girl, string previous, string next)
        {
            if (companionStorageError || (uint)girl >= LovePlusProgressionState.GirlCount) return;
            try { companionJournal.CopySnapshot(slot, girl, previous, next); }
            catch (Exception) { companionStorageError = true; }
        }

        void DiscardCompanionMemory()
        {
            StopReflection();
            waitingCall = null;
            DismissVideoInvite();
            phone?.Interrupt("已切换存档。");
            phone = null;
            savedPhoneUnread = false;
            companionInvitation = null;
            companionProposal = null;
            companionResult = null;
            companionDailyKey = null;
            companionUnread = false;
            pendingOwner = null;
            pendingMemory = null;
        }

        LovePlusCompanionJournal.Pending PendingFor(LovePlusPersistentSession owner, int girl)
        {
            if (pendingOwner != owner || pendingGirl != girl)
            {
                if (pendingOwner != null) DiscardCompanionMemory();
                pendingOwner = owner;
                pendingGirl = girl;
                pendingMemory = new LovePlusCompanionJournal.Pending();
            }
            return pendingMemory;
        }

        bool CanUseCompanion(LovePlusPersistentSession owner)
        {
            var lover = owner?.Progression?.LoverMode;
            return companionOptions?.Enabled == true && owner != null && owner == persistentSession && skipSession == null &&
                !profilePreviewOnly && !IsMyroomDebugTest && dateTravelDebugOriginal == null &&
                owner.CanSave && !owner.HasScheduledEventCheckpoint && !owner.Progression.IsRetrospectActive &&
                owner.StoryMode?.Phase == LovePlusStoryModePhase.LoverHome && lover?.IsActive == true &&
                (uint)lover.GirlId < LovePlusProgressionState.GirlCount &&
                !scenarioSessionActive && !applicationPaused;
        }

        // Stage 11 records the destination actually visited, which can differ from
        // the appointment (e.g. rain). Don't infer visits from the booking or stats.
        string CompanionDateSummary(LovePlusLoverDateSession session)
        {
            const string summary = "和你完成了一次约会";
            if (companionOptions?.Record != true || session.Entry.IsSkip || !session.ReturnCompleted ||
                session.Date.IsReplay || IsMyroomDebugTest || dateTravelDebugOriginal != null) return null;
            try
            {
                var visits = session.Date.CaptureLocationVisits().CaptureSnapshot();
                var text = LovePlusFriendMailTextCatalog.LoadFromResources();
                return DescribeVisits(visits, map => LovePlusLoverDateTextScope.TryMapResource(map, out var category, out var index)
                    ? text.Resolve(category, index) : null);
            }
            catch (Exception) { return summary; }
        }

        static string DescribeVisits(LovePlusLoverDateLocationVisits.Snapshot visits, Func<int, string> resolve)
        {
            var places = new List<string>();
            for (var i = 0; i < visits.count && i < visits.submaps.Length; ++i)
            {
                var name = resolve(visits.submaps[i])?.Trim();
                if (string.IsNullOrWhiteSpace(name)) name = resolve(visits.roots[i])?.Trim();
                if (string.IsNullOrWhiteSpace(name) || name.Length > 40 || name.Contains("\n") || places.Contains(name)) continue;
                places.Add(name);
            }
            return places.Count == 0 ? "和你完成了一次约会" : "和你约会去过" + string.Join("、", places);
        }

        void StageCompanionDate(LovePlusPersistentSession owner, DateTime when, string label)
        {
            if (label == null || owner != persistentSession || companionOptions?.Record != true || companionStorageError || skipSession != null ||
                IsMyroomDebugTest || dateTravelDebugOriginal != null || profilePreviewOnly ||
                persistentSession?.Progression.LoverMode.IsActive != true ||
                persistentSession.Progression.IsRetrospectActive || persistentSession.HasScheduledEventCheckpoint) return;
            var girl = persistentSession.Progression.LoverMode.GirlId;
            var entry = when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " " + label;
            PendingFor(owner, girl).Stage(entry);
            companionDailyKey = null;
        }

        void CompanionBoundary(LovePlusPersistentSession owner, string previous, bool loading)
        {
            if (loading)
            {
                StopReflection();
                if (owner == pendingOwner || owner == persistentSession) DiscardCompanionMemory();
                if (owner == persistentSession) ActivateCompanion(owner);
                return;
            }
            // The SKIP view reports its parent's save a second time. Only the
            // parent can commit RT events collected before switching modes.
            if (owner.SkipHome != null || companionStorageError || owner.LocalContentId == null ||
                owner.LocalContentId == previous) return;
            var lover = owner.Progression.LoverMode;
            var commit = owner == pendingOwner && !owner.HasScheduledEventCheckpoint &&
                !owner.Progression.IsRetrospectActive;
            try
            {
                if (!lover.IsActive || (uint)lover.GirlId >= LovePlusProgressionState.GirlCount ||
                    !LovePlusJsonSaveStore.IsStorySlot(owner.SlotName)) return;
                // Checkpoint saves can carry prior history forward, but their
                // snapshot cannot confirm new events in the live session.
                var confirmed = commit && pendingGirl == lover.GirlId ? pendingMemory : null;
                companionJournal.Advance(owner.SlotName, lover.GirlId, previous, owner.LocalContentId, confirmed);
                if (commit)
                {
                    // A successful save advances the same live relationship.
                    // Keep its outbox, but never carry a staged event twice.
                    if (phone == null || pendingGirl != lover.GirlId) DiscardCompanionMemory();
                    else
                    {
                        phone.Pending = pendingMemory = new LovePlusCompanionJournal.Pending();
                        companionDailyKey = null;
                    }
                }
            }
            catch (Exception) { companionStorageError = true; }
        }

        LovePlusPhoneConversation phone;
        GameObject phoneBadge;
        bool savedPhoneUnread;
        bool PhoneUnread => companionUnread || savedPhoneUnread || phone?.Unread == true;

        int PhoneActivity(DateTime at)
        {
            var owner = persistentSession;
            var lover = owner.Progression.LoverMode;
            int label = -1;
            OptionalFact(() =>
            {
                var calendar = new LovePlusLoverCalendar(owner.StoryMode.Profile,
                    owner.Progression.ProfileConfessionDate ?? lover.RelationshipStartedDate, lover.GirlId);
                label = MakeTimetable(at, calendar).LabelAt(at);
            });
            if (label >= 0) return label;
            // A partial LPK may lack the calendar supplement. Use the portable
            // school predicate, but never guess a weather-sensitive activity.
            int Consensus(int dayKind)
            {
                int Read(uint weather) => new LovePlusLplusTimetable(lover.GirlId, at, dayKind,
                    _ => weather).LabelAt(at);
                int dry = Read(0);
                return dry == Read(2) ? dry : -1;
            }
            if (LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(at))
            {
                int vacation = Consensus(2);
                return vacation == Consensus(3) ? vacation : -1;
            }
            return Consensus(at.DayOfWeek == DayOfWeek.Sunday ? 3 : at.DayOfWeek == DayOfWeek.Saturday ? 1 : 0);
        }

        void TickPhone()
        {
            if (phoneBadge != null && phoneBadge.activeSelf != PhoneUnread) phoneBadge.SetActive(PhoneUnread);
            if (phone == null || phone.Outbox.Count == 0)
            {
                if (Time.realtimeSinceStartup >= nextMindCheck && companionPanel == null && MindAllowed &&
                    companionOptions.Greet && (mindActive || companionDailyKey == null) &&
                    loverHomeRoot != null && loverHomeRoot.activeInHierarchy && CanUseCompanion(persistentSession) &&
                    !IsLoverIncomingTelephoneRinging && loverIncomingTelephoneTransaction == null &&
                    loverTelephoneTransaction == null && loverInvitationTransaction == null &&
                    loverSaveDialog?.IsVisible != true && settingsOverlay?.IsVisible != true && loverDateSession == null)
                {
                    nextMindCheck = Time.realtimeSinceStartup + 15;
                    CompanionDaily();
                }
                return;
            }
            if (pendingOwner != persistentSession || pendingGirl != pendingOwner?.Progression.LoverMode.GirlId)
            {
                phone.Interrupt("已经离开当前存档。");
                return;
            }
            if (!CanUseCompanion(pendingOwner) || IsLoverIncomingTelephoneRinging ||
                loverIncomingTelephoneTransaction != null || loverTelephoneTransaction != null ||
                loverInvitationTransaction != null || loverSaveDialog?.IsVisible == true ||
                settingsOverlay?.IsVisible == true || loverDateSession != null ||
                loverHomeRoot == null || (!loverHomeRoot.activeInHierarchy &&
                    (loverNativeMailRoot == null || !loverNativeMailRoot.activeInHierarchy)))
            {
                if (applicationPaused || skipSession != null) phone.Interrupt("已离开实时模式，未自动重发。");
                return;
            }
            phone.Tick(LoverLocalNow, Time.realtimeSinceStartup);
        }

        void CommitPhoneTurn(LovePlusCompanionJournal.Turn turn)
        {
            companionDailyKey = null;
            var id = pendingOwner.LocalContentId;
            if (id == null || companionStorageError || pendingMemory.Any || phone.StorageError)
                pendingMemory.Stage(turn);
            else companionJournal.AddTurn(pendingOwner.SlotName, pendingGirl, id, turn);
        }

        static string CompanionName(int girl) => new[] { "爱花", "凛子", "宁宁" }[girl];

        bool CanOpenCompanionMindDebug => gameDebugHost == LovePlusGameSettingsHost.Myroom &&
            !loverSettingsFromSkip && IsDebugModeEnabled && companionOptions != null &&
            travelDreamDebugOriginal == null && CanUseCompanion(persistentSession);

        void OpenCompanionMindDebug()
        {
            if (companionPanel != null || !CanOpenCompanionMindDebug) return;
            if (!companionOptions.Record || companionStorageError || phone?.Outbox.Count > 0)
            {
                settingsOverlay?.ShowDebugMessage(!companionOptions.Record ? "请先在主页「选项 → AI 陪伴」开启本地经历记录。" :
                    companionStorageError ? "本地记录读写失败，请检查存储空间。" : "请先处理待发送的短信。");
                return;
            }

            var owner = persistentSession;
            var lover = owner.Progression.LoverMode;
            var girl = lover.GirlId;
            var key = owner.LocalContentId;
            var pending = PendingFor(owner, girl);
            bool Current() => CanOpenCompanionMindDebug && owner == persistentSession &&
                ReferenceEquals(pending, pendingMemory) && owner.LocalContentId == key &&
                ReferenceEquals(owner.Progression.LoverMode, lover) && lover.GirlId == girl;

            companionPanel = LovePlusCompanionPanel.Create(canvas.transform, uiFont, companionOptions, null);
            companionPanel.CanDebug = () => CanOpenCompanionMindDebug;
            companionPanel.BindWorld(() => LoverLocalNow, ReadCompanionWorld, null);
            companionPanel.BindDiagnostics(phone);
            companionPanel.MindSettings(CompanionName(girl), Current, companionJournal, owner.SlotName,
                girl, key, pending, () =>
                {
                    phone?.Revoke();
                    companionDailyKey = null;
                });
        }

        // Opening game preferences must not visit the phone, read mail or start a chat.
        void OpenCompanionSettings()
        {
            if (companionPanel != null || companionOptions == null || titleOptionsMenu == null ||
                !titleOptionsMenu.activeInHierarchy || saveStore == null || skipSession != null) return;
            var store = saveStore;
            bool Current() => titleOptionsMenu != null && titleOptionsMenu.activeInHierarchy && store == saveStore;
            var panel = companionPanel = LovePlusCompanionPanel.Create(canvas.transform, uiFont, companionOptions, null);
            panel.CanDebug = () => IsDebugModeEnabled;
            panel.AfterDataChange = changedSlot =>
            {
                if (pendingOwner?.SlotName == changedSlot) DiscardCompanionMemory();
                BindCompanion();
            };
            // Title can have an empty preview or a different slot loaded. Never switch the live session
            // or touch its message queue just to edit a saved relationship's grants.
            var choices = new List<(string slot, int girl, string label)>();
            try
            {
                foreach (var entry in store.LoadFileSelectSummaries())
                {
                    if (!entry.has_data || !entry.has_lover_portrait || entry.retrospect_locked ||
                        (uint)entry.lover_girl_id >= LovePlusProgressionState.GirlCount) continue;
                    choices.Add((entry.slot, entry.lover_girl_id, "存档 " + entry.slot.Substring(4) +
                        " · " + CompanionName(entry.lover_girl_id)));
                }
            }
            catch (Exception) { GlobalSettings(true); return; }

            void GlobalSettings(bool error) => panel.GameSettings(null, Current, companionJournal, null, -1, null,
                new LovePlusCompanionJournal.Pending(), error, null, BindCompanion, ClearCompanionData);
            void Select(int index)
            {
                if (!Current()) return;
                var (slot, girl, _) = choices[index];
                string key;
                try
                {
                    if (!store.TryLoadForCompanion(slot, out var document) || document.localContentId == null)
                    { GlobalSettings(true); return; }
                    var data = LovePlusSaveCodec.Restore(document).Progression;
                    if (!data.LoverMode.IsActive || data.IsRetrospectActive || data.LoverMode.GirlId != girl)
                    { GlobalSettings(true); return; }
                    key = document.localContentId;
                }
                catch (Exception) { GlobalSettings(true); return; }
                var owner = persistentSession;
                var same = owner?.SlotName == slot && owner.LocalContentId == key &&
                    owner.Progression.LoverMode.GirlId == girl;
                if (same) panel.BindWorld(() => LoverLocalNow, ReadCompanionWorld, null);
                var live = same && pendingOwner == owner && pendingGirl == girl;
                panel.GameSettings(CompanionName(girl), Current, companionJournal, slot, girl, key,
                    live && pendingMemory != null ? pendingMemory : new LovePlusCompanionJournal.Pending(),
                    companionStorageError, live ? phone : null, BindCompanion, ClearCompanionData);
            }

            if (choices.Count == 0) GlobalSettings(companionStorageError);
            else if (choices.Count == 1) Select(0);
            else panel.ChooseSettingsSlot(choices.ConvertAll(choice => choice.label), Select, Current);
        }

        void ClearCompanionData()
        {
            StopMemoryWork();
            companionJournal.ClearAll();
            companionOptions.ClearRoomGrants();
            companionOptions.Senders.Clear();
            companionOptions.Save();
            DiscardCompanionMemory();
            companionStorageError = false;
        }

        void OpenCompanionMail() => OpenPhone(true);

        void OpenPhone(bool fromMail)
        {
            var owner = persistentSession;
            if (companionPanel != null || companionOptions == null || !CanUseCompanion(owner) ||
                roomMenuTransition.IsPlaying || IsLoverIncomingTelephoneRinging || loverSaveDialog?.IsVisible == true) return;
            CompanionDaily();
            var lover = owner.Progression.LoverMode;
            var girl = lover.GirlId;
            var key = owner.LocalContentId;
            string name = CompanionName(girl);
            string nickname = null;
            OptionalFact(() =>
            {
                var profile = owner.StoryMode.Profile;
                if (!LovePlusLoverPlayerNameSession.TryReadCurrent(owner.ScenarioState, out var kind, out var code))
                { kind = 0; code = Math.Max(0, profile.FamilyNameReadingCode); }
                nickname = LovePlusFriendMailTextCatalog.TryLoadFromResources()?.ResolvePlayerCallingName(
                    profile.FamilyName, profile.GivenName, profile.FamilyNameReading, profile.GivenNameReading, girl, kind, code);
            });
            var pending = PendingFor(owner, girl);
            phone ??= new LovePlusPhoneConversation(companionOptions, () => ReadCompanionWorld(true),
                PhoneActivity, CommitPhoneTurn);
            phone.RoomContext = () => LovePlusAiRoomLink.ForPhone(companionOptions, companionJournal,
                owner.SlotName, girl, phone.History);
            bool Current() => ReferenceEquals(pending, pendingMemory) && CanUseCompanion(owner) &&
                owner.LocalContentId == key && ReferenceEquals(owner.Progression.LoverMode, lover) && lover.GirlId == girl &&
                (!fromMail || (loverNativeMailRoot != null && loverNativeMailRoot.activeInHierarchy));
            companionPanel = LovePlusCompanionPanel.Create(fromMail ? loverNativeMailRoot.transform : canvas.transform,
                uiFont, companionOptions, () =>
                {
                    if (!fromMail || loverNativeMailUi == null) return;
                    loverNativeMailUi.CompanionUnread = PhoneUnread;
                    loverNativeMailUi.ShowMenu();
                });
            companionDailyKey = null;
            companionPanel.CanDebug = () => IsDebugModeEnabled;
            companionPanel.BindWorld(() => LoverLocalNow, ReadCompanionWorld, OpenCompanionAction);
            companionPanel.PhoneNotice = companionResult;
            if (!fromMail) companionPanel.PlaceCall = (video, speech) =>
                Current() ? PlaceCompanionCall(video, withSpeech: speech) : "当前已离开自宅。";
            companionPanel.BindPhone(phone, fromMail, () =>
            {
                savedPhoneUnread = companionUnread = false;
                companionResult = null;
            });
            companionPanel.Chat(name, string.IsNullOrWhiteSpace(nickname) ? "你" : nickname, "", Current,
                companionJournal, owner.SlotName, girl, key, pending, companionStorageError);
        }
    }
}
