using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace LovePlus.Scenario
{
    [Serializable]
    public sealed class LovePlusSaveDocument
    {
        public const string Schema = "loveplus-save-v3";
        public const string PreviousSchema = "loveplus-save-v2";
        public const string LegacySchema = "loveplus-save-v1";

        [JsonProperty(Required = Required.Always)] public string schema = Schema;
        [JsonProperty(Required = Required.Always)] public int format_version = 3;
        [JsonProperty(Required = Required.Always)] public long revision;
        public string saved_at_utc;
        // Process-only identity of the exact selected JSON, including .bak fallback.
        [JsonIgnore] internal string localContentId;
        public LovePlusProgressionSnapshot progression;
        public ScenarioGameStateSnapshot scenario_state;
        public LovePlusStoryModeSnapshot story_mode;
        //Section22 is shared by both play modes and is not a checkpoint game root.
        public LovePlusGuideSnapshot guide;
        // Older slots can acknowledge this prompt while their original Guide remains unknown.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool legacy_appointment_help_seen;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public LovePlusStorySessionRecovery story_session_recovery;
        // Optional restart boundary for a Friend scheduled script. The nested
        // document never contains another checkpoint; older v3 saves omit it.
        public LovePlusSaveDocument scheduled_event_checkpoint;
    }

    public sealed class LovePlusLoadedSave
    {
        internal LovePlusLoadedSave(
            long revision,
            string savedAtUtc,
            LovePlusProgressionState progression,
            ScenarioGameState scenarioState,
            LovePlusStoryModeState storyMode,
            LovePlusGuideState guide = null)
        {
            Revision = revision;
            SavedAtUtc = savedAtUtc;
            Progression = progression;
            ScenarioState = scenarioState;
            StoryMode = storyMode;
            Guide = guide;
        }

        public long Revision { get; }
        public string SavedAtUtc { get; }
        public LovePlusProgressionState Progression { get; }
        public ScenarioGameState ScenarioState { get; }
        public LovePlusStoryModeState StoryMode { get; }
        public LovePlusGuideState Guide { get; }
    }

    public static class LovePlusSaveCodec
    {
        public static LovePlusSaveDocument Capture(
            LovePlusProgressionState progression,
            ScenarioGameState scenarioState,
            long revision,
            DateTimeOffset? savedAt = null,
            LovePlusStoryModeState storyMode = null,
            LovePlusGuideState guide = null)
        {
            if (progression == null)
            {
                throw new ArgumentNullException(nameof(progression));
            }
            if (scenarioState == null)
            {
                throw new ArgumentNullException(nameof(scenarioState));
            }
            if (revision < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(revision));
            }

            return new LovePlusSaveDocument
            {
                revision = revision,
                saved_at_utc = (savedAt ?? DateTimeOffset.UtcNow)
                    .ToUniversalTime()
                    .ToString("O"),
                progression = progression.CaptureSnapshot(),
                scenario_state = scenarioState.CaptureSnapshot(),
                guide = guide?.Capture(),
                story_mode = (storyMode ?? LovePlusStoryModeState.MigrateFromV1(progression))
                    .CaptureSnapshot()
            };
        }

        public static string Serialize(LovePlusSaveDocument document)
        {
            ValidateDocument(document);
            return JsonConvert.SerializeObject(document, Formatting.Indented) + "\n";
        }

        public static LovePlusSaveDocument Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("LovePlus save JSON is empty.", nameof(json));
            }

            LovePlusSaveDocument document;
            try
            {
                document = JsonConvert.DeserializeObject<LovePlusSaveDocument>(json);
            }
            catch (JsonException exception)
            {
                throw new FormatException("LovePlus save JSON is malformed.", exception);
            }
            ValidateDocument(document);
            return document;
        }

        public static LovePlusLoadedSave Restore(LovePlusSaveDocument document)
        {
            var validated = ValidateAndBuild(document);
            if (document.scheduled_event_checkpoint != null)
            {
                // All save consumers (including gallery scans) must see committed
                // pre-script state while a restart checkpoint is pending.
                return new LovePlusLoadedSave(
                    document.revision,
                    document.saved_at_utc,
                    validated.Checkpoint.Progression,
                    validated.Checkpoint.ScenarioState,
                    validated.Checkpoint.StoryMode,
                    validated.Guide);
            }
            LovePlusFriendQuestState.MigrateLegacyDatesAndSeen(validated.ScenarioState);
            return new LovePlusLoadedSave(
                document.revision,
                document.saved_at_utc,
                validated.Progression,
                validated.ScenarioState,
                validated.StoryMode,
                validated.Guide);
        }

        //15f128 builds FileSelect information from the normal Profile/Clock,
        //even when the last selected runtime roots belonged to Retrospect.
        public static LovePlusLoadedSave RestoreFileSelectInformation(LovePlusSaveDocument document) =>
            LovePlusRetrospectState.SelectBank(Restore(document), false, document?.scheduled_event_checkpoint != null);

        internal static void RestoreSinglePass(LovePlusSaveDocument document,
            out LovePlusLoadedSave raw, out LovePlusLoadedSave information)
        {
            raw = Restore(document);
            information = LovePlusRetrospectState.SelectBank(raw, false, document?.scheduled_event_checkpoint != null);
        }

        internal static LovePlusLoadedSave DeserializeAndRestore(string json, out LovePlusSaveDocument document)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("LovePlus save JSON is empty.", nameof(json));
            }
            try
            {
                document = JsonConvert.DeserializeObject<LovePlusSaveDocument>(json);
            }
            catch (JsonException exception)
            {
                throw new FormatException("LovePlus save JSON is malformed.", exception);
            }
            return Restore(document);
        }

        private readonly struct ValidatedSaveState
        {
            public readonly LovePlusProgressionState Progression;
            public readonly ScenarioGameState ScenarioState;
            public readonly LovePlusStoryModeState StoryMode;
            public readonly LovePlusGuideState Guide;
            public readonly LovePlusLoadedSave Checkpoint;

            public ValidatedSaveState(
                LovePlusProgressionState progression,
                ScenarioGameState scenarioState,
                LovePlusStoryModeState storyMode,
                LovePlusGuideState guide,
                LovePlusLoadedSave checkpoint)
            {
                Progression = progression;
                ScenarioState = scenarioState;
                StoryMode = storyMode;
                Guide = guide;
                Checkpoint = checkpoint;
            }
        }

        private static void ValidateDocument(LovePlusSaveDocument document) => ValidateAndBuild(document);

        private static ValidatedSaveState ValidateAndBuild(LovePlusSaveDocument document)
        {
            if (document == null ||
                !(IsV1(document) || IsV2(document) || IsCurrent(document)))
            {
                throw new FormatException(
                    $"Unsupported LovePlus save schema/version: {document?.schema ?? "<missing>"}/{document?.format_version ?? 0}.");
            }
            if (document.revision < 0 ||
                !DateTimeOffset.TryParse(document.saved_at_utc, out _) ||
                document.progression == null || document.scenario_state == null)
            {
                throw new FormatException("LovePlus save metadata or state payload is incomplete.");
            }
            var guide = LovePlusGuideState.Restore(document.guide); //Validate before any save is published.

            LovePlusLoadedSave checkpointBoundary = null;
            if (document.scheduled_event_checkpoint != null)
            {
                var checkpoint = document.scheduled_event_checkpoint;
                if (checkpoint.scheduled_event_checkpoint != null)
                    throw new FormatException("Scheduled event checkpoints cannot be nested.");
                var boundary = Restore(checkpoint);
                if (!boundary.Progression.IsAtEventBoundary ||
                    boundary.StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                    (boundary.Progression.LoverMode.Availability != LovePlusLoverStateAvailability.NotStarted && !boundary.Progression.IsRetrospectActive &&
                     (!boundary.Progression.LoverMode.IsActive ||
                      (boundary.Progression.LoverMode.CurrentSleep?.Pending?.NeedsScript != true &&
                       !LovePlusStoryModeSession.IsLoverHomeInterruptEvent(boundary.StoryMode.PendingFollowupEvent) &&
                       !LovePlusStoryModeSession.IsLoverHomeSecondaryEvent(boundary.StoryMode.PendingFollowupEvent) &&
                       !LovePlusStoryModeSession.IsLoverActionBoundary(boundary.StoryMode)))))
                    throw new FormatException("Scheduled checkpoint is not a supported script boundary.");
                checkpointBoundary = boundary;
            }

            // Constructing the states performs complete range, duplicate, and shape validation.
            var progression = LovePlusProgressionState.FromSnapshot(document.progression);
            var scenario = ScenarioGameState.FromSnapshot(document.scenario_state);
            if (progression.IsRetrospectActive &&
                (progression.LoverMode.NativeMode != 3 || !progression.FriendMode.Communications.IsRetrospectBank ||
                 !new LovePlusRetrospectProgress(scenario).TryRead(out var replayActive, out _) || replayActive == 0))
                throw new FormatException("Retrospect active roots do not match their saved independent owners.");
            if (!progression.IsRetrospectActive && progression.FriendMode.Communications.IsRetrospectBank)
                throw new FormatException("Alternate mailbox has no active Retrospect owner.");
            if (progression.LoverMode.NativeMode == 3 && progression.LoverMode.CurrentSleep != null &&
                (progression.Retrospect == null || progression.IsRetrospectActive && !progression.LoverMode.CurrentSleep.IsComplete))
                throw new FormatException("Saved sleep does not belong to the selected normal replay bank.");
            if (IsCurrent(document) &&
                document.progression.calendar.original_date_schema !=
                    LovePlusOriginalCalendarDate.SnapshotSchema)
            {
                throw new FormatException(
                    "LovePlus save v3 is missing its original calendar date.");
            }
            LovePlusStoryModeState story;
            if (IsV1(document))
            {
                story = LovePlusStoryModeState.MigrateFromV1(progression);
            }
            else
            {
                story = LovePlusStoryModeState.FromSnapshot(document.story_mode);
                var sleep = progression.LoverMode.CurrentSleep;
                var loverDay = story.LoverCurrentDay;
                if (loverDay != null)
                {
                    if (!progression.LoverMode.HasNativeRecord)
                        throw new FormatException("Lover current-day owner has no relationship record.");
                    if (sleep != null && !sleep.IsComplete && sleep.Date.Date != loverDay.Date)
                        throw new FormatException("Pending Lover sleep differs from the RTC day owner.");
                }
                if (story.Phase == LovePlusStoryModePhase.LoverHome &&
                    !progression.LoverMode.IsActive)
                    throw new FormatException("Lover home has no active relationship owner.");
                var pending = sleep?.Pending;
                var storyEvent = story.PendingFollowupEvent;
                if (progression.LoverMode.IsActive && story.CurrentDaySchedule == null &&
                    storyEvent?.Type == 2 &&
                    (storyEvent.Subtype == 3 || storyEvent.Subtype == 4 || storyEvent.Subtype == 0x23) &&
                    pending?.NeedsScript != true)
                    throw new FormatException("Saved Lover sleep event has no matching sleep owner.");
                if (pending?.NeedsScript == true)
                {
                    var ev = story.PendingFollowupEvent;
                    if ((story.Phase != LovePlusStoryModePhase.ExecutingScenario && story.Phase != LovePlusStoryModePhase.Faulted) ||
                        ev == null || ev.Type != 2 || ev.Subtype != pending.EventSubtype || ev.Token != pending.Token ||
                        story.CurrentDaySchedule != null)
                        throw new FormatException("Saved Lover sleep dispatch does not match its story boundary.");
                }
            }
            return new ValidatedSaveState(progression, scenario, story, guide, checkpointBoundary);
        }

        private static bool IsCurrent(LovePlusSaveDocument document) =>
            document != null &&
            document.schema == LovePlusSaveDocument.Schema &&
            document.format_version == 3;

        private static bool IsV2(LovePlusSaveDocument document) =>
            document != null &&
            document.schema == LovePlusSaveDocument.PreviousSchema &&
            document.format_version == 2;

        private static bool IsV1(LovePlusSaveDocument document) =>
            document != null && document.schema == LovePlusSaveDocument.LegacySchema &&
            document.format_version == 1;
    }

    [Serializable]
    public sealed class LovePlusFileSelectSlotSummary
    {
        public string slot;
        public string source_extension;
        public long file_length;
        public long last_write_utc_ticks;
        public bool has_data;
        public long revision;
        public string saved_at_utc;
        public bool has_lover_portrait;
        public int lover_girl_id = -1;
        public bool retrospect_locked;
        public bool info_has_lover;
        public string family_name;
        public string given_name;
        public string family_name_reading;
        public string given_name_reading;
        public string handle_name;
        public int birth_month;
        public int birth_day;
        public int blood_type;
        public string birthplace;
        public string days_text;
        public int rank;

        public LovePlusFileSelectSlotSummary Clone() => (LovePlusFileSelectSlotSummary)MemberwiseClone();

        public static LovePlusFileSelectSlotSummary Empty(string slot) => new LovePlusFileSelectSlotSummary
        {
            slot = slot,
            source_extension = string.Empty,
            has_data = false,
            lover_girl_id = -1
        };

        public static LovePlusFileSelectSlotSummary FromLoaded(
            string slot,
            string sourceExtension,
            long fileLength,
            long lastWriteUtcTicks,
            LovePlusSaveDocument document,
            LovePlusLoadedSave raw,
            LovePlusLoadedSave information)
        {
            if (document == null || raw == null || information == null)
                return Empty(slot);
            var rawLover = raw.Progression.LoverMode;
            var portraitGirl = rawLover != null && rawLover.HasNativeRecord &&
                (rawLover.NativeMode == 2 || rawLover.NativeMode == 3) &&
                rawLover.GirlId >= 0 && rawLover.GirlId < 3
                ? rawLover.GirlId
                : -1;
            var profile = information.StoryMode.Profile;
            var infoLover = information.Progression.LoverMode;
            var infoHasLover = infoLover.HasNativeRecord && infoLover.GirlId >= 0 && infoLover.GirlId < 3;
            var statistics = new LovePlusLoverStatisticsState(information.ScenarioState);
            var friendProgressDay = new LovePlusProgressDayCounterState(information.ScenarioState)
                .ReadForFriend(information.Progression) ?? checked((uint)Math.Max(1,
                    information.Progression.IsRetrospectActive
                        ? information.Progression.Calendar.Day
                        : LovePlusFriendModeNativeRules.FriendProgressDayCounter(information.Progression.Calendar.Day)));
            var days = infoHasLover
                ? (statistics.TryReadClockTotal(0x10, out var nativeDays) ? nativeDays.ToString() : "—")
                : Math.Max(1u, friendProgressDay).ToString();
            var rank = infoHasLover && infoLover.Friendship.HasValue
                ? LovePlusPlayerActiveState.RelationshipLevel((uint)infoLover.Friendship.Value)
                : 0;
            return new LovePlusFileSelectSlotSummary
            {
                slot = slot,
                source_extension = sourceExtension ?? string.Empty,
                file_length = fileLength,
                last_write_utc_ticks = lastWriteUtcTicks,
                has_data = true,
                revision = document.revision,
                saved_at_utc = document.saved_at_utc,
                has_lover_portrait = portraitGirl >= 0,
                lover_girl_id = portraitGirl,
                retrospect_locked = raw.ScenarioState.ReadU8Flag(0x0400083b) != 0,
                info_has_lover = infoHasLover,
                family_name = profile.FamilyName ?? string.Empty,
                given_name = profile.GivenName ?? string.Empty,
                family_name_reading = profile.FamilyNameReading ?? string.Empty,
                given_name_reading = profile.GivenNameReading ?? string.Empty,
                handle_name = profile.HandleName ?? string.Empty,
                birth_month = profile.BirthMonth,
                birth_day = profile.BirthDay,
                blood_type = (int)profile.BloodType,
                birthplace = profile.Birthplace ?? string.Empty,
                days_text = days,
                rank = rank
            };
        }
    }

    [Serializable]
    internal sealed class LovePlusFileSelectSummaryCacheDocument
    {
        public const string Schema = "loveplus-save-select-cache-v1";
        public string schema = Schema;
        public LovePlusFileSelectSlotSummary[] slots = Array.Empty<LovePlusFileSelectSlotSummary>();
    }

    /// <summary>
    /// Two-generation JSON save store. The primary file is written through a temporary
    /// file and the previous valid primary is retained as .bak. If a mobile platform is
    /// terminated during the final copy, Load falls back to the validated backup.
    /// Mid-scenario continuation is intentionally outside Save v3.
    /// </summary>
    public sealed partial class LovePlusJsonSaveStore
    {
        public const int StorySlotCount = 6;
        private const string SummaryCacheFileName = "save-select-cache.json";
        private readonly string rootDirectory;
        public string LocalRoot => rootDirectory;
        internal Action<LovePlusPersistentSession, string, bool> SessionBoundary;
        internal Action<string> SlotReplaced;

        internal void NotifyReplacement(string slot)
        {
            if (IsStorySlot(slot)) SlotReplaced?.Invoke(slot);
        }

        private static string ContentId(string json)
        {
            // An unavailable optional identity must never prevent saving or loading.
            try { return LovePlusCompanionJournal.Fingerprint(json); }
            catch (Exception) { return null; }
        }
        private readonly object summaryCacheLock = new object();
        private Dictionary<string, LovePlusFileSelectSlotSummary> memorySummaryCache;

        public LovePlusJsonSaveStore(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Save directory is empty.", nameof(rootDirectory));
            }
            this.rootDirectory = Path.GetFullPath(rootDirectory);
        }

        public void Save(string slot, LovePlusSaveDocument document, bool updateTitleSelection = true) =>
            SaveCore(slot, document, updateTitleSelection, rotateBackup: true);

        private void SaveCore(string slot, LovePlusSaveDocument document, bool updateTitleSelection, bool rotateBackup)
        {
            ValidateSlot(slot);
            var json = LovePlusSaveCodec.Serialize(document);
            document.localContentId = SessionBoundary == null ? null : ContentId(json);
            Directory.CreateDirectory(rootDirectory);

            var primary = PathFor(slot, ".json");
            var backup = PathFor(slot, ".bak");
            var temporary = PathFor(slot, ".tmp");
            //Mono may interpret File.Copy's directory destination as a child
            //path. A save pathname must be a file, never a successful subcopy.
            if (Directory.Exists(primary) || Directory.Exists(backup) || Directory.Exists(temporary))
                throw new IOException("A save file path is occupied by a directory.");
            var rememberTitle = updateTitleSelection && IsStorySlot(slot);
            var publicationPaths = rememberTitle ? new[] { primary, backup, TitleSelectionPath, TitleSelectionPath + ".bak" } : null;
            if (rememberTitle) CheckTitleSelectionPaths();
            var before = publicationPaths?.Select(path => File.Exists(path) ? File.ReadAllBytes(path) : null).ToArray();
            try
            {
                using (var stream = new FileStream(
                    temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(
                    stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(primary))
                {
                    // Only rotate a primary that still validates. A corrupt primary must not
                    // overwrite the last recoverable backup.
                    if (rotateBackup && TryRead(primary, out _))
                    {
                        File.Copy(primary, backup, overwrite: true);
                    }
                }
                if (File.Exists(primary)) File.Replace(temporary, primary, null);
                else File.Move(temporary, primary);
                if (rememberTitle) WriteTitleSelection(slot);
                TryUpdateFileSelectSummaryAfterWrite(slot, document);
            }
            catch
            {
                if (publicationPaths != null)
                    for (var index = 0; index < publicationPaths.Length; index++)
                        if (before[index] == null) { if (File.Exists(publicationPaths[index])) File.Delete(publicationPaths[index]); }
                        else File.WriteAllBytes(publicationPaths[index], before[index]);
                throw;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        public bool SlotHasFiles(string slot)
        {
            ValidateSlot(slot);
            return SaveFilesOccupied(slot) || PathOccupied(Original3dsImportDirectory(slot)) || PathOccupied(SlotPhotoDirectory(slot));
        }

        private bool SaveFilesOccupied(string slot) => PathOccupied(PathFor(slot, ".json")) ||
            PathOccupied(PathFor(slot, ".bak")) || PathOccupied(PathFor(slot, ".tmp"));

        public string Original3dsImportDirectory(string slot)
        { ValidateSlot(slot); return Path.Combine(rootDirectory, slot + ".3ds"); }

        public string SlotPhotoDirectory(string slot)
        { ValidateSlot(slot); return Path.Combine(rootDirectory, "photographs", slot); }

        /// <summary>Publishes an imported document without rotating or replacing an existing slot.</summary>
        public bool TryImportEmptySlot(string slot, LovePlusSaveDocument document) =>
            TryImportEmptySlot(slot, document, null);

        internal bool TryImportEmptySlot(string slot, LovePlusSaveDocument document, Action<string> stagePersonalData)
        {
            if (SlotHasFiles(slot)) return false;
            var json = LovePlusSaveCodec.Serialize(document);
            Directory.CreateDirectory(rootDirectory);
            var primary = PathFor(slot, ".json");
            var staging = Path.Combine(rootDirectory, ".import-" + Guid.NewGuid().ToString("N"));
            var assetsStaging = staging + ".assets";
            var assets = Original3dsImportDirectory(slot);
            var ownsAssets = false;
            var published = false;
            try
            {
                if (stagePersonalData != null)
                {
                    Directory.CreateDirectory(assetsStaging);
                    stagePersonalData(assetsStaging);
                }
                using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
                if (SlotHasFiles(slot)) return false;
                if (stagePersonalData != null)
                {
                    // A process interrupted between the two publication renames
                    // can finish from this validated document on the next load.
                    File.Copy(staging, Path.Combine(assetsStaging, "save.pending.json"));
                    try { Directory.Move(assetsStaging, assets); ownsAssets = true; }
                    catch (IOException) when (SlotHasFiles(slot)) { return false; }
                }
                if (SaveFilesOccupied(slot)) return false;
                try { File.Move(staging, primary); }
                catch (IOException) when (SaveFilesOccupied(slot)) { return false; }
                published = true;
                NotifyReplacement(slot);
                TryUpdateFileSelectSummaryAfterWrite(slot, document);
                return true;
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
                if (Directory.Exists(assetsStaging)) Directory.Delete(assetsStaging, true);
                if (ownsAssets && !published) Directory.Delete(assets, true);
            }
        }

        private static bool PathOccupied(string path) => File.Exists(path) || Directory.Exists(path);

        public LovePlusSaveDocument Load(string slot)
        {
            ValidateSlot(slot);
            RecoverInterruptedImport(slot);
            var primary = PathFor(slot, ".json");
            if (TryRead(primary, out var document))
            {
                return document;
            }

            var backup = PathFor(slot, ".bak");
            if (TryRead(backup, out document))
            {
                return document;
            }

            throw new FileNotFoundException(
                $"No valid LovePlus save exists for slot {slot}.", primary);
        }

        public bool TryLoad(string slot, out LovePlusSaveDocument document) =>
            TryLoadCore(slot, out document, SessionBoundary != null);

        // Title settings can grant access before companionship is enabled. Identify the
        // exact on-disk save without changing the normal session's load/save callbacks.
        internal bool TryLoadForCompanion(string slot, out LovePlusSaveDocument document) =>
            TryLoadCore(slot, out document, true);

        private bool TryLoadCore(string slot, out LovePlusSaveDocument document, bool identify)
        {
            ValidateSlot(slot);
            RecoverInterruptedImport(slot);
            var primary = PathFor(slot, ".json");
            if (TryRead(primary, out document, identify))
            {
                return true;
            }
            return TryRead(PathFor(slot, ".bak"), out document, identify);
        }

        public void Delete(string slot)
        {
            ValidateSlot(slot);
            foreach (var extension in new[] { ".bak", ".tmp", ".json" })
            {
                var path = PathFor(slot, extension);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            var imported = Original3dsImportDirectory(slot);
            if (Directory.Exists(imported)) Directory.Delete(imported, true);
            var slotPhotos = SlotPhotoDirectory(slot);
            if (Directory.Exists(slotPhotos)) Directory.Delete(slotPhotos, true);
            InvalidateFileSelectSummary(slot);
            NotifyReplacement(slot);
        }

        private string SummaryCachePath => Path.Combine(rootDirectory, SummaryCacheFileName);

        public LovePlusFileSelectSlotSummary[] LoadFileSelectSummaries()
        {
            var results = new LovePlusFileSelectSlotSummary[StorySlotCount];
            var dirty = false;
            lock (summaryCacheLock)
            {
                EnsureSummaryCacheLoadedLocked();
                for (var index = 0; index < StorySlotCount; index++)
                {
                    var slot = $"save{index + 1:00}";
                    var summary = ResolveFileSelectSummaryLocked(slot, out var updated);
                    results[index] = summary.Clone();
                    dirty |= updated;
                }
                if (dirty) WriteSummaryCacheLocked();
            }
            return results;
        }

        public LovePlusFileSelectSlotSummary LoadFileSelectSummary(string slot)
        {
            ValidateSlot(slot);
            lock (summaryCacheLock)
            {
                EnsureSummaryCacheLoadedLocked();
                var summary = ResolveFileSelectSummaryLocked(slot, out var updated);
                if (updated) WriteSummaryCacheLocked();
                return summary.Clone();
            }
        }

        private void TryUpdateFileSelectSummaryAfterWrite(string slot, LovePlusSaveDocument document)
        {
            if (!IsStorySlot(slot) || document == null) return;
            try
            {
                var primary = PathFor(slot, ".json");
                if (!File.Exists(primary)) return;
                var info = new FileInfo(primary);
                LovePlusSaveCodec.RestoreSinglePass(document, out var raw, out var displayInfo);
                var summary = LovePlusFileSelectSlotSummary.FromLoaded(
                    slot, ".json", info.Length, info.LastWriteTimeUtc.Ticks, document, raw, displayInfo);
                lock (summaryCacheLock)
                {
                    EnsureSummaryCacheLoadedLocked();
                    memorySummaryCache[slot] = summary;
                    WriteSummaryCacheLocked();
                }
            }
            catch
            {
                InvalidateFileSelectSummary(slot);
            }
        }

        internal void InvalidateFileSelectSummary(string slot)
        {
            if (!IsStorySlot(slot)) return;
            lock (summaryCacheLock)
            {
                if (memorySummaryCache == null) EnsureSummaryCacheLoadedLocked();
                if (memorySummaryCache.Remove(slot)) WriteSummaryCacheLocked();
            }
        }

        private void EnsureSummaryCacheLoadedLocked()
        {
            if (memorySummaryCache != null) return;
            memorySummaryCache = new Dictionary<string, LovePlusFileSelectSlotSummary>(StringComparer.Ordinal);
            var path = SummaryCachePath;
            if (!File.Exists(path)) return;
            try
            {
                var parsed = JsonConvert.DeserializeObject<LovePlusFileSelectSummaryCacheDocument>(
                    File.ReadAllText(path, Encoding.UTF8));
                if (parsed?.schema != LovePlusFileSelectSummaryCacheDocument.Schema || parsed.slots == null) return;
                foreach (var entry in parsed.slots)
                {
                    if (entry != null && !string.IsNullOrEmpty(entry.slot) && IsStorySlot(entry.slot))
                        memorySummaryCache[entry.slot] = entry;
                }
            }
            catch
            {
                // Derived cache corruption is non-fatal; rebuild from primary saves.
                memorySummaryCache.Clear();
            }
        }

        private void WriteSummaryCacheLocked()
        {
            try
            {
                if (!Directory.Exists(rootDirectory)) return;
                var cacheDoc = new LovePlusFileSelectSummaryCacheDocument
                {
                    slots = memorySummaryCache.Values.OrderBy(item => item.slot, StringComparer.Ordinal).ToArray()
                };
                var json = JsonConvert.SerializeObject(cacheDoc, Formatting.None);
                var target = SummaryCachePath;
                var temp = target + ".tmp";
                File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Copy(temp, target, overwrite: true);
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch
            {
                // Derived summary cache is best-effort only.
            }
        }

        private LovePlusFileSelectSlotSummary ResolveFileSelectSummaryLocked(string slot, out bool updated)
        {
            updated = false;
            RecoverInterruptedImport(slot);
            var primary = PathFor(slot, ".json");
            var backup = PathFor(slot, ".bak");
            var hasPrimary = File.Exists(primary);
            var hasBackup = File.Exists(backup);
            if (!hasPrimary && !hasBackup)
            {
                if (memorySummaryCache.TryGetValue(slot, out var existingEmpty) &&
                    !existingEmpty.has_data && string.IsNullOrEmpty(existingEmpty.source_extension))
                {
                    return existingEmpty;
                }
                var empty = LovePlusFileSelectSlotSummary.Empty(slot);
                memorySummaryCache[slot] = empty;
                updated = true;
                return empty;
            }

            if (hasPrimary && TryMatchCachedSummaryLocked(slot, ".json", primary, out var primaryHit))
                return primaryHit;
            if (!hasPrimary && hasBackup && TryMatchCachedSummaryLocked(slot, ".bak", backup, out var backupHit))
                return backupHit;

            if (hasPrimary && TryReadAndBuildSummary(slot, ".json", primary, out var rebuiltPrimary))
            {
                memorySummaryCache[slot] = rebuiltPrimary;
                updated = true;
                return rebuiltPrimary;
            }
            if (hasBackup && TryMatchCachedSummaryLocked(slot, ".bak", backup, out var fallbackHit))
                return fallbackHit;
            if (hasBackup && TryReadAndBuildSummary(slot, ".bak", backup, out var rebuiltBackup))
            {
                memorySummaryCache[slot] = rebuiltBackup;
                updated = true;
                return rebuiltBackup;
            }
            var unavailable = LovePlusFileSelectSlotSummary.Empty(slot);
            memorySummaryCache[slot] = unavailable;
            updated = true;
            return unavailable;
        }

        private bool TryMatchCachedSummaryLocked(string slot, string extension, string path,
            out LovePlusFileSelectSlotSummary summary)
        {
            summary = null;
            if (!memorySummaryCache.TryGetValue(slot, out var cached) || cached == null || !cached.has_data)
                return false;
            var info = new FileInfo(path);
            if (cached.source_extension != extension ||
                cached.file_length != info.Length ||
                cached.last_write_utc_ticks != info.LastWriteTimeUtc.Ticks)
                return false;
            summary = cached;
            return true;
        }

        private static bool TryReadAndBuildSummary(string slot, string extension, string path,
            out LovePlusFileSelectSlotSummary summary)
        {
            summary = null;
            try
            {
                var info = new FileInfo(path);
                var raw = LovePlusSaveCodec.DeserializeAndRestore(
                    File.ReadAllText(path, Encoding.UTF8), out var document);
                var displayInfo = LovePlusRetrospectState.SelectBank(raw, false);
                summary = LovePlusFileSelectSlotSummary.FromLoaded(
                    slot, extension, info.Length, info.LastWriteTimeUtc.Ticks, document, raw, displayInfo);
                return true;
            }
            catch (Exception exception) when (
                exception is IOException || exception is UnauthorizedAccessException ||
                exception is FormatException || exception is ArgumentException)
            {
                return false;
            }
        }

        private void RecoverInterruptedImport(string slot)
        {
            var pending = Path.Combine(Original3dsImportDirectory(slot), "save.pending.json");
            if (SaveFilesOccupied(slot) || !TryRead(pending, out _)) return;
            try { File.Move(pending, PathFor(slot, ".json")); }
            catch (IOException) when (SaveFilesOccupied(slot)) { } // A competing publisher owns the slot.
        }

        private bool TryRead(string path, out LovePlusSaveDocument document, bool identify = false)
        {
            document = null;
            if (!File.Exists(path))
            {
                return false;
            }
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                document = LovePlusSaveCodec.Deserialize(json);
                if (identify) document.localContentId = ContentId(json);
                return true;
            }
            catch (Exception exception) when (
                exception is IOException || exception is UnauthorizedAccessException ||
                exception is FormatException || exception is ArgumentException)
            {
                return false;
            }
        }

        private string PathFor(string slot, string extension) =>
            Path.Combine(rootDirectory, slot + extension);

        private static void ValidateSlot(string slot)
        {
            if (string.IsNullOrWhiteSpace(slot) || slot.Length > 32)
            {
                throw new ArgumentException("Save slot must contain 1..32 safe characters.", nameof(slot));
            }
            foreach (var character in slot)
            {
                if (!(char.IsLetterOrDigit(character) || character == '-' || character == '_'))
                {
                    throw new ArgumentException(
                        "Save slot may contain only letters, digits, '-' and '_'.",
                        nameof(slot));
                }
            }
        }
    }

    /// <summary>
    /// Owns the one persistent progression/game-state pair used by a mobile
    /// player. Save writes are allowed only at event boundaries; revision is
    /// monotonic across loads and backup recovery.
    /// </summary>
    public sealed partial class LovePlusPersistentSession
    {
        private readonly LovePlusJsonSaveStore store;
        private readonly string slot;
        private readonly Func<DateTime> localNowProvider;
        public DateTime ObservedLocalNow => localNowProvider();
        private readonly ScenarioRandomStream processRandom;
        private readonly LovePlusPersistentSession skipSlotOwner;
        private LovePlusGuideState guide;
        private bool saveDeleted;
        private bool legacyAppointmentHelpSeen;
        private LovePlusSaveDocument scheduledEventCheckpoint;
        private Func<LovePlusSaveDocument> skipHomeSave;
        public LovePlusSkipSession SkipHome { get; private set; }
        private LovePlusProgressionState skipBoundProgression;
        private ScenarioGameState skipBoundState;
        private LovePlusStoryModeState skipBoundStory;

        private LovePlusPersistentSession(LovePlusPersistentSession source)
        {
            store = source.store; slot = source.slot; localNowProvider = source.localNowProvider;
            processRandom = null; // Existing isolated Skip RNG, no new player/owner initialization.
            skipSlotOwner = source.SlotOwner;
        }

        public LovePlusPersistentSession CreateSkipHomeView(LovePlusSkipSession skip, Func<LovePlusSaveDocument> save)
        {
            var view = new LovePlusPersistentSession(this);
            view.Revision = Revision; view.SavedAtUtc = SavedAtUtc; view.HasLoadedSave = HasLoadedSave;
            view.skipHomeSave = save ?? throw new ArgumentNullException(nameof(save));
            view.BindSkipHome(skip);
            return view;
        }

        public void BindSkipHome(LovePlusSkipSession skip)
        {
            if (skipHomeSave == null || skip == null) throw new InvalidOperationException("Not a Skip Home view.");
            // A common child may replace roots on commit or checkpoint rollback.
            // Conversely, DatePlay can publish new roots to Skip itself. Compare
            // with the last binding so neither direction overwrites the winner.
            if (ReferenceEquals(SkipHome, skip) && skip.IsAtHomeBoundary &&
                (!ReferenceEquals(Progression, skipBoundProgression) ||
                 !ReferenceEquals(ScenarioState, skipBoundState) || !ReferenceEquals(StoryMode, skipBoundStory)))
                skip.AdoptHomeState(Progression, ScenarioState, StoryMode);
            SkipHome = skip;
            Progression = skip.Progression; ScenarioState = skip.State; StoryMode = skip.Story;
            skipBoundProgression = Progression; skipBoundState = ScenarioState; skipBoundStory = StoryMode;
        }

        public LovePlusSaveDocument SaveSkipBoundary(LovePlusSkipSession skip, LovePlusSaveDocument baseline,
            LovePlusCapsuleHomeGallery gallery = null)
        {
            if (!skip.IsAtHomeBoundary || Progression.ActiveEventId != "lover-skip")
                throw new InvalidOperationException("Skip saving requires an idle original Home boundary.");
            try
            {
                PublishIsolatedLoverResult("lover-skip", skip.Progression, skip.State, baseline, skip.Story);
                ScenarioState.WriteNativeValue(0x534b4950, skip.OriginalMode);
                return gallery == null ? Save() : SaveHomeCommon(gallery);
            }
            catch
            {
                var restored = LovePlusSaveCodec.Restore(baseline);
                Progression = restored.Progression; ScenarioState = restored.ScenarioState; StoryMode = restored.StoryMode;
                BindProcessRandom(restoreSnapshotState: true);
                if (Progression.IsAtEventBoundary) Progression.BeginEvent("lover-skip");
                throw;
            }
        }

        public LovePlusPersistentSession(
            LovePlusJsonSaveStore store,
            string slot = "autosave",
            Func<DateTime> localNowProvider = null,
            ScenarioRandomStream processRandom = null)
            : this(store, slot, localNowProvider, processRandom, startNewGame: true)
        {
        }

        private LovePlusPersistentSession(LovePlusJsonSaveStore store, string slot, Func<DateTime> localNowProvider,
            ScenarioRandomStream processRandom, bool startNewGame)
        {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            if (string.IsNullOrWhiteSpace(slot))
            {
                throw new ArgumentException("Persistent session slot is empty.", nameof(slot));
            }
            this.slot = slot;
            this.localNowProvider = localNowProvider ?? (() => DateTime.Now);
            this.processRandom = processRandom;
            if (startNewGame) StartNewGame(deleteExistingSave: false);
        }

        internal static LovePlusPersistentSession CreateImportStage(LovePlusJsonSaveStore store,
            LovePlusPlayerProfile profile, DateTime opening)
        {
            var stage = new LovePlusPersistentSession(store, "autosave", () => opening, null, startNewGame: false);
            stage.StartNewGameCore(profile, deleteExistingSave: false, loadSharedSettings: false);
            return stage;
        }

        public LovePlusProgressionState Progression { get; private set; }
        public ScenarioGameState ScenarioState { get; private set; }
        public LovePlusStoryModeState StoryMode { get; private set; }
        // Shared slot metadata belongs to the persistent owner even in Skip.
        private LovePlusPersistentSession SlotOwner => skipSlotOwner ?? this;
        public LovePlusGuideState Guide
        {
            get => SlotOwner.guide;
            private set => SlotOwner.guide = value;
        }
        public bool HasSeenAppointmentChangeHelp => SlotOwner.legacyAppointmentHelpSeen ||
            Guide?.HasSeenHelp(LovePlusGuideState.AppointmentChangeHelpIndex) == true;
        public long Revision { get; private set; }
        public string SavedAtUtc { get; private set; }
        public bool HasLoadedSave { get; private set; }
        public string SlotName => slot;
        internal string LocalContentId { get; private set; }
        public bool HasScheduledEventCheckpoint => scheduledEventCheckpoint != null;
        public bool CanSave => pendingHomeSave == null && !saveDeleted && Progression != null && Progression.IsAtEventBoundary;
        public LovePlusSharedBandSettingsSnapshot CaptureCommonBandSettings() => store.LoadSharedBandSettings();

        public bool TryLoad()
        {
            if (!store.TryLoad(slot, out var document))
            {
                return false;
            }
            // A pending script resumes from its pre-script boundary, even if
            // an error path saved partially written state after AbortEvent.
            var loaded = LovePlusSaveCodec.Restore(document);
            scheduledEventCheckpoint = document.scheduled_event_checkpoint;
            Guide = loaded.Guide;
            SlotOwner.legacyAppointmentHelpSeen = document.legacy_appointment_help_seen;
            Progression = loaded.Progression;
            ScenarioState = loaded.ScenarioState;
            ScenarioState.RestoreSharedBandSettings(store.LoadSharedBandSettings());
            BindProcessRandom(restoreSnapshotState: scheduledEventCheckpoint != null ||
                loaded.StoryMode.Phase == LovePlusStoryModePhase.Faulted);
            StoryMode = loaded.StoryMode;
            RecordCommittedSave(document, loading: true);
            saveDeleted = false;
            PendingPasswordRewardNotifications = LovePlusPasswordReceiptKind.None;
            ApplyPasswordRewards();
            return true;
        }

        /// <summary>Discard the loaded state and block autosaves until a new game is explicitly started.</summary>
        public void DeleteSave()
        {
            store.Delete(slot);
            ResetInMemoryAfterDeletedSaveFiles();
        }

        public void ResetInMemoryAfterDeletedSaveFiles()
        {
            StartNewGame(deleteExistingSave: false);
            saveDeleted = true;
        }

        public void StartNewGame(bool deleteExistingSave = true)
        {
            StartNewGameCore(null, deleteExistingSave);
        }

        private void StartNewGameCore(LovePlusPlayerProfile profile, bool deleteExistingSave, bool loadSharedSettings = true)
        {
            PendingPasswordRewardNotifications = LovePlusPasswordReceiptKind.None;
            if (deleteExistingSave)
            {
                store.Delete(slot);
            }
            var observedNow = localNowProvider();
            var initialDate = LovePlusOriginalCalendarDateSeed.ForDeviceLocalDate(
                observedNow);
            Guide = LovePlusGuideState.CreateNew();
            SlotOwner.legacyAppointmentHelpSeen = false;
            SlotOwner.storySessionRecovery = null;
            Progression = new LovePlusProgressionState(originalDate: initialDate, observedDate: observedNow);
            Progression.OpeningProfile.SetInitialSeason(initialDate.SeasonIndex);
            ScenarioState = new ScenarioGameState();
            new LovePlusProgressDayCounterState(ScenarioState).ResetForMode();
            LovePlusSharedMapState.InitializeNewPlayer(ScenarioState);
            LovePlusDownloadedSpotEventState.InitializeNewPlayer(ScenarioState);
            LovePlusRenewalKissStatistics.InitializeNewPlayer(ScenarioState);
            LovePlusLoverHerNameSession.InitializeNewPlayer(ScenarioState);
            LovePlusLoverCouponInventory.InitializeNewPlayer(ScenarioState);
            LovePlusLoverSharedStock.InitializeNewPlayer(ScenarioState);
            LovePlusLoverPledgeState.InitializeNewPlayer(ScenarioState);
            LovePlusCameraWork.InitializeNewPlayer(ScenarioState);
            LovePlusLocalWebReadState.InitializeNewPlayer(ScenarioState);

            new LovePlusPlayerEventCounterState(ScenarioState).InitializeNewPlayer();
            new LovePlusPlayerEventCounterState(ScenarioState).InitializeNewSharedFlags();
            BindProcessRandom();
            new LovePlusPlayerAbilityState(ScenarioState).InitializeNewGame();
            new LovePlusLoverStatisticsState(ScenarioState).InitializeNewSave();
            new LovePlusLoverClockRecoveryState(ScenarioState).InitializeNewSave();
            new LovePlusLoverScriptDateHistory(ScenarioState).InitializeNewSave();
            new LovePlusLoverFashionHistory(ScenarioState).InitializeNewSave();
            new LovePlusLoverQuizHistory(ScenarioState).InitializeNewSave();
            new LovePlusLoverBeachHistory(ScenarioState).InitializeNewSave();
            new LovePlusQuestOutcomeHistory(ScenarioState).InitializeNewSave();
            LovePlusLoverDateMailRequests.InitializeNewSave(ScenarioState);
            new LovePlusLoverMailDateEffects(ScenarioState).InitializeNewSave();
            LovePlusLoverResultMailDelivery.InitializeNewSave(ScenarioState);
            new LovePlusLoverGiftHistory(ScenarioState).InitializeNewSave();
            new LovePlusLoverReceivedGiftState(ScenarioState).InitializeNewSave();
            new LovePlusLoverSpecialItemState(ScenarioState).InitializeNewSave();
            LovePlusLoverDateArchiveStore.InitializeNewSave(ScenarioState);
            new LovePlusLoverDateArchiveHistory(ScenarioState).InitializeNewSave();
            new LovePlusLoverDateParentReturn(ScenarioState).InitializeNewSave();
            LovePlusLplusHomeSession.InitializeNewSave(ScenarioState);
            new LovePlusRetrospectProgress(ScenarioState).InitializeNewSave();
            StoryMode = new LovePlusStoryModeState(profile);
            LovePlusLoverPlayerNameSession.InitializeNewPlayer(ScenarioState, StoryMode.Profile);
            if (loadSharedSettings)
                ScenarioState.RestoreSharedBandSettings(store.LoadSharedBandSettings(allowNativeConstructor: true));
            ScenarioState.WriteU8Flag(LovePlusLoverScriptTextCommands.BandFlag, 0);
            Revision = 0;
            scheduledEventCheckpoint = null;
            SavedAtUtc = null;
            HasLoadedSave = false;
            LocalContentId = null;
            saveDeleted = false;
        }

        public void StartNewGame(
            LovePlusPlayerProfile profile,
            bool deleteExistingSave = true)
        {
            StartNewGame(profile, localNowProvider(), deleteExistingSave);
        }

        public void StartNewGame(
            LovePlusPlayerProfile profile,
            DateTime localDate,
            bool deleteExistingSave = true)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }
            var initialDate = LovePlusOriginalCalendarDateSeed.ForDeviceLocalDate(localDate);
            StartNewGameCore(profile, deleteExistingSave);
            Progression = new LovePlusProgressionState(
                originalDate: initialDate,
                observedDate: localDate);
            Progression.OpeningProfile.SetInitialSeason(initialDate.SeasonIndex);
            StoryMode.SetProfile(profile);
        }

        public LovePlusSaveDocument Save(DateTimeOffset? savedAt = null) => SaveCore(savedAt, null);

        public LovePlusSaveDocument SaveTitleState() => SaveCore(null, null, updateTitleSelection: false);

        public void MarkTutorialSeen(int index)
        {
            // Older Unity saves can have no Guide section. Start recording
            // when a tutorial is actually shown in that slot.
            Guide ??= LovePlusGuideState.CreateNew();
            Guide.MarkTutorialSeen(index);
        }

        public void MarkHelpSeen(int index)
        {
            Guide ??= LovePlusGuideState.CreateNew();
            Guide.MarkHelpSeen(index);
        }

        public void MarkAppointmentChangeHelpSeen()
        {
            if (Guide == null) SlotOwner.legacyAppointmentHelpSeen = true;
            else Guide.MarkHelpSeen(LovePlusGuideState.AppointmentChangeHelpIndex);
        }

        private LovePlusSaveDocument CaptureSlotSave(LovePlusProgressionState progression, ScenarioGameState state,
            long revision, DateTimeOffset? savedAt = null, LovePlusStoryModeState storyMode = null,
            bool updateGameplaySaveTime = true)
        {
            var timestamp = savedAt ?? DateTimeOffset.UtcNow;
            var document = LovePlusSaveCodec.Capture(progression, state, revision, timestamp, storyMode, Guide);
            document.legacy_appointment_help_seen = SlotOwner.legacyAppointmentHelpSeen;
            var recovery = SlotOwner.storySessionRecovery;
            if (recovery != null)
            {
                int? nativeGirl = recovery.NativeGirl;
                if (progression.LoverMode.IsActive && progression.LoverMode.GirlId is >= 0 and < 3)
                {
                    nativeGirl = progression.LoverMode.GirlId;
                }
                else if (progression.FriendMode.IsActive && !progression.IsRetrospectActive)
                {
                    var activeFriendGirl = LovePlusFriendModeNativeRules.ResolveSavedFriendGirl(progression, state);
                    if (activeFriendGirl >= 0) nativeGirl = activeFriendGirl;
                    else if (!nativeGirl.HasValue && progression.OpeningProfile.Character is >= 0 and < 3)
                        nativeGirl = progression.OpeningProfile.Character;
                }
                recovery = updateGameplaySaveTime
                    ? recovery.Saved(timestamp, recovery.Unfinished, nativeGirl)
                    : recovery.WithNativeGirl(nativeGirl);
            }
            document.story_session_recovery = recovery;
            return document;
        }

        public LovePlusSaveDocument SaveHomeCommon(LovePlusCapsuleHomeGallery gallery, DateTimeOffset? savedAt = null)
        {
            if (gallery == null) throw new ArgumentNullException(nameof(gallery));
            return SaveCore(savedAt, gallery);
        }

        private LovePlusSaveDocument SaveCore(DateTimeOffset? savedAt, LovePlusCapsuleHomeGallery gallery, bool updateTitleSelection = true)
        {
            if (skipHomeSave != null)
            {
                if (!CanSave) throw new InvalidOperationException("Finish the Skip activity before saving.");
                var result = skipHomeSave();
                RecordCommittedSave(result);
                return result;
            }
            if (!CanSave)
            {
                throw new InvalidOperationException(
                    "LovePlus persistent session can only save at an event boundary.");
            }
            ApplyPasswordRewards();
            var nextRevision = checked(Revision + 1);
            // Persist committed roots in the outer document too. Readers that
            // inspect snapshots directly (or an older build) must never see a
            // partially executed script as completed progress.
            var boundary = scheduledEventCheckpoint == null
                ? null : LovePlusSaveCodec.Restore(scheduledEventCheckpoint);
            var document = CaptureSlotSave(
                boundary?.Progression ?? Progression,
                boundary?.ScenarioState ?? ScenarioState,
                nextRevision, savedAt, boundary?.StoryMode ?? StoryMode, updateGameplaySaveTime: updateTitleSelection);
            document.scheduled_event_checkpoint = scheduledEventCheckpoint;
            var selectedState = boundary?.ScenarioState ?? ScenarioState;
            if (gallery == null) store.SaveWithSharedBandSettings(slot, document, selectedState.SharedBandSettings, updateTitleSelection);
            else store.SaveWithCapsuleHomeGallery(slot, document, selectedState.SharedBandSettings, gallery.FreezeForCommonSave(), updateTitleSelection);
            if (scheduledEventCheckpoint?.scenario_state?.shared_band_settings != null)
                scheduledEventCheckpoint.scenario_state.shared_band_settings.pending_write = false;
            RecordCommittedSave(document);
            return document;
        }

        private void RecordCommittedSave(LovePlusSaveDocument document, bool loading = false)
        {
            Revision = document.revision;
            SavedAtUtc = document.saved_at_utc;
            HasLoadedSave = true;
            SlotOwner.storySessionRecovery = document.story_session_recovery;
            var previous = LocalContentId;
            LocalContentId = document.localContentId;
            store.SessionBoundary?.Invoke(this, previous, loading);
        }

        /// <summary>
        /// Login is a host boundary, not a script effect. Preserve only this
        /// metadata when a pending script crosses a real-world date on load.
        /// Never recapture all live state into an existing script checkpoint.
        /// </summary>
        public bool ObserveLoginDate(DateTime date)
        {
            if (!Progression.IsAtEventBoundary)
                throw new InvalidOperationException("Cannot observe a login date while a script is active.");
            var counter = Progression.LoginDayCounter;
            if (!counter.IsAvailable || counter.LastObservedDate == date.Date) return false;
            if (!counter.TryObserveDate(date)) return false;
            if (scheduledEventCheckpoint != null)
                scheduledEventCheckpoint.progression.login_day_counter = counter.Capture();
            return true;
        }

        /// <summary>
        /// Capture after the scheduler chooses token/grade, before any script
        /// command. This is Unity failure recovery, not a new native query.
        /// The live checkpoint supports rollback without saving to disk.
        /// Existing files can still carry a saved checkpoint for restart.
        /// </summary>
        public void BeginScheduledEventCheckpoint()
        {
            if (!Progression.IsAtEventBoundary ||
                StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                (Progression.LoverMode.Availability != LovePlusLoverStateAvailability.NotStarted && !Progression.IsRetrospectActive))
                throw new InvalidOperationException("No Friend scheduled-script boundary is available.");
            if (scheduledEventCheckpoint != null) return;
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
        }

        /// <summary>Preserve the selected Lover sleep script and every mutable
        /// owner before entering the VM. Restart replays this same selection.</summary>
        public void BeginLplusHomeCheckpoint()
        {
            if (!Progression.IsAtEventBoundary || !Progression.LoverMode.IsActive ||
                scheduledEventCheckpoint != null)
                throw new InvalidOperationException("L+ mode requires an idle Lover event boundary.");
            // L+ is an in-memory task. Keep its Home roots for cancellation.
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
            Progression.BeginEvent("lplus-home");
        }

        public void BeginLoverSleepCheckpoint()
        {
            if (!Progression.IsAtEventBoundary || !Progression.LoverMode.IsActive ||
                StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                Progression.LoverMode.CurrentSleep?.Pending?.NeedsScript != true)
                throw new InvalidOperationException("No Lover sleep script boundary is available.");
            if (scheduledEventCheckpoint != null) return;
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
        }

        public void BeginLoverActionCheckpoint()
        {
            if (!Progression.IsAtEventBoundary || !Progression.LoverMode.IsActive ||
                StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                !LovePlusStoryModeSession.IsLoverActionBoundary(StoryMode))
                throw new InvalidOperationException("No original Lover action boundary is available.");
            if (scheduledEventCheckpoint != null) return;
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
        }

        public void BeginLoverHomeSecondaryCheckpoint()
        {
            if (!Progression.IsAtEventBoundary || !Progression.LoverMode.IsActive ||
                StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                !LovePlusStoryModeSession.IsLoverHomeSecondaryEvent(StoryMode.PendingFollowupEvent))
                throw new InvalidOperationException("No original Lover Home secondary boundary is available.");
            if (scheduledEventCheckpoint != null) return;
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
        }

        public void BeginLoverInterruptCheckpoint()
        {
            if (!Progression.IsAtEventBoundary || !Progression.LoverMode.IsActive ||
                StoryMode.Phase != LovePlusStoryModePhase.ExecutingScenario ||
                !LovePlusStoryModeSession.IsLoverHomeInterruptEvent(StoryMode.PendingFollowupEvent))
                throw new InvalidOperationException("No original Lover RTC interrupt boundary is available.");
            if (scheduledEventCheckpoint != null) return;
            scheduledEventCheckpoint = LovePlusSaveCodec.Capture(
                Progression, ScenarioState, Revision, storyMode: StoryMode);
        }

        /// <summary>
        /// Restore all persistent roots together. Callers must recreate objects
        /// bound to Progression/ScenarioState/StoryMode after a true result.
        /// Presentation/audio resources are stopped separately by the host.
        /// </summary>
        public bool RollbackScheduledEventCheckpoint()
        {
            if (scheduledEventCheckpoint == null) return false;
            var restored = LovePlusSaveCodec.Restore(scheduledEventCheckpoint);
            Progression = restored.Progression;
            ScenarioState = restored.ScenarioState;
            ScenarioState.RestoreSharedBandSettings(store.LoadSharedBandSettings());
            BindProcessRandom(restoreSnapshotState: true);
            StoryMode = restored.StoryMode;
            scheduledEventCheckpoint = null;
            return true;
        }

        public void CommitScheduledEventCheckpoint()
        {
            if (!Progression.IsAtEventBoundary)
                throw new InvalidOperationException("Cannot commit a scheduled script while its VM is active.");
            scheduledEventCheckpoint = null;
        }

        //DatePlay owns isolated roots throughout all stage VMs and return
        //cleanup. Publish the validated result together, then let the caller
        //save/retry without running the date or consuming its RNG a second time.
        public void PublishCompletedLoverDate(LovePlusLoverDateSession date, LovePlusSaveDocument baseline)
        {
            if (date == null || baseline == null || !date.ReturnCompleted ||
                !date.AtReturnBoundary || scheduledEventCheckpoint != null ||
                Progression.ActiveEventId != "lover-date" || ReferenceEquals(date.State, ScenarioState) ||
                ReferenceEquals(date.Progression, Progression))
                throw new InvalidOperationException("Only the completed isolated live date may publish at its owning event boundary.");
            var completedStory = LovePlusStoryModeState.FromSnapshot(baseline.story_mode);
            var completedDay = completedStory.LoverCurrentDay;
            if (completedDay?.Plan != null && date.Entry != null && !date.Entry.IsSkip &&
                completedDay.Date == date.Entry.ScheduledAt.Date)
            {
                if (date.Progression?.LoverMode?.Appointments != null &&
                    date.Progression.LoverMode.Appointments.TryGetExecutedMainDateAction(
                        completedDay.Date, out var executedSlot, out var executedCategory))
                {
                    completedDay.Plan.RecordExecutedDateAction(executedSlot, executedCategory);
                }
                else
                {
                    var dateSlot = LovePlusLoverScheduleDirectory.SlotAt(date.Entry.ScheduledAt);
                    if (dateSlot < 0 || dateSlot >= 4)
                        dateSlot = LovePlusLoverScheduleDirectory.SlotAt(date.Entry.ExecutedAt);
                    var fallbackCategory = date.Entry.DateType == 1 ? (byte)0x19 : (byte)0x18;
                    if (dateSlot >= 0 && dateSlot < 4)
                    {
                        completedDay.Plan.RecordExecutedDateAction(dateSlot, fallbackCategory);
                    }
                    else
                    {
                        for (var slot = 0; slot < 4; slot++)
                        {
                            var row = completedDay.Plan.Record(slot);
                            if (row.Category == 24 || row.Category == 25)
                            {
                                completedDay.Plan.RecordExecutedDateAction(slot, row.Category);
                                break;
                            }
                        }
                    }
                }
                completedStory.CommitLoverDay(completedDay);
            }
            var completedDiary = date.Archive?.CompletedDiary;
            if (completedDiary != null) completedStory.CommitLoverDiary(completedDiary);
            PublishIsolatedLoverResult("lover-date", date.Progression, date.State, baseline, completedStory);
        }

        public void PublishCompletedCallingDate(LovePlusLoverCallingDateSession date, LovePlusSaveDocument baseline)
        {
            if (date == null || baseline == null || !date.ReturnCompleted || scheduledEventCheckpoint != null ||
                Progression.ActiveEventId != "lover-calling-date" || ReferenceEquals(date.State, ScenarioState) ||
                ReferenceEquals(date.Progression, Progression))
                throw new InvalidOperationException("Only the completed isolated calling date may publish.");
            PublishIsolatedLoverResult("lover-calling-date", date.Progression, date.State, baseline);
        }

        public void PublishCompletedMeetingMailReply(LovePlusLoverMeetingMailReplyTransaction transaction,
            LovePlusSaveDocument baseline)
        {
            if (transaction == null || baseline == null || !transaction.IsCompleted || scheduledEventCheckpoint != null ||
                Progression.ActiveEventId != "lover-meeting-mail-reply" || ReferenceEquals(transaction.State, ScenarioState) ||
                ReferenceEquals(transaction.Progression, Progression))
                throw new InvalidOperationException("Only the completed isolated meeting mail reply may publish.");
            PublishIsolatedLoverResult("lover-meeting-mail-reply", transaction.Progression, transaction.State, baseline);
        }

        public void PublishCompletedSkip(LovePlusSkipSession session, LovePlusSaveDocument baseline)
        {
            if (session == null || baseline == null || !session.ReturnCompleted || scheduledEventCheckpoint != null ||
                Progression.ActiveEventId != "lover-skip" || ReferenceEquals(session.State, ScenarioState) ||
                ReferenceEquals(session.Progression, Progression))
                throw new InvalidOperationException("Only the completed isolated Skip day may publish.");
            PublishIsolatedLoverResult("lover-skip", session.Progression, session.State, baseline, session.Story);
        }

        private sealed class SnapshotFingerprintWriter : System.IO.TextWriter
        {
            private const ulong OffsetBasis1 = 14695981039346656037UL;
            private const ulong Prime1 = 1099511628211UL;
            private const ulong OffsetBasis2 = 0x9e3779b97f4a7c15UL;
            private const ulong Prime2 = 0xbf58476d1ce4e5b9UL;
            private ulong h1 = OffsetBasis1;
            private ulong h2 = OffsetBasis2;
            private long length;

            public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
            public (ulong Low, ulong High, long Length) Digest => (h1, h2, length);

            public override void Write(char value)
            {
                h1 = (h1 ^ value) * Prime1;
                h2 = (h2 ^ ((ulong)value + 0x9e3779b9UL)) * Prime2;
                length++;
            }

            public override void Write(string value)
            {
                if (string.IsNullOrEmpty(value)) return;
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    h1 = (h1 ^ c) * Prime1;
                    h2 = (h2 ^ ((ulong)c + 0x9e3779b9UL)) * Prime2;
                }
                length += value.Length;
            }

            public override void Write(char[] buffer, int index, int count)
            {
                var end = index + count;
                for (var i = index; i < end; i++)
                {
                    var c = buffer[i];
                    h1 = (h1 ^ c) * Prime1;
                    h2 = (h2 ^ ((ulong)c + 0x9e3779b9UL)) * Prime2;
                }
                length += count;
            }
        }

        internal static (ulong Low, ulong High, long Length) ComputeSnapshotFingerprint(object value)
        {
            using var writer = new SnapshotFingerprintWriter();
            using var json = new JsonTextWriter(writer) { Formatting = Formatting.None };
            JsonSerializer.CreateDefault().Serialize(json, value);
            json.Flush();
            return writer.Digest;
        }

        private (ulong Low, ulong High, long Length) ComputeLiveScenarioFingerprint(ScenarioGameStateSnapshot snapshot)
        {
            if (processRandom == null || snapshot == null) return ComputeSnapshotFingerprint(snapshot);
            // The live slot shares the process-wide RNG stream with presentation
            // systems (blink/gaze/motion). Exclude ephemeral RNG words while still
            // validating every persisted ScenarioGameState owner.
            return ComputeSnapshotFingerprint(new ScenarioGameStateSnapshot
            {
                globals = snapshot.globals,
                bit_flags = snapshot.bit_flags,
                u8_flags = snapshot.u8_flags,
                native_values = snapshot.native_values,
                encounter_log = snapshot.encounter_log,
                saved_appearance = snapshot.saved_appearance,
                native_weather = snapshot.native_weather,
                lplus_shared = snapshot.lplus_shared,
                shared_band_settings = snapshot.shared_band_settings
            });
        }

        private void PublishIsolatedLoverResult(string eventId, LovePlusProgressionState progression,
            ScenarioGameState state, LovePlusSaveDocument baseline, LovePlusStoryModeState completedStory = null,
            bool alreadyIsolated = false)
        {
            LovePlusProgressionState nextProgression;
            ScenarioGameState nextState;
            LovePlusStoryModeState nextStory;
            if (alreadyIsolated && completedStory == null)
            {
                nextProgression = progression;
                nextState = state;
                nextStory = StoryMode;
            }
            else
            {
                var completed = LovePlusSaveCodec.Restore(LovePlusSaveCodec.Capture(
                    progression, state, Revision, storyMode: completedStory ?? StoryMode));
                nextProgression = completed.Progression;
                nextState = completed.ScenarioState;
                nextStory = completed.StoryMode;
            }
            //Snapshots deliberately exclude active VM continuation. Temporarily
            //close only our event marker to compare the complete original roots.
            Progression.CompleteActiveEvent(false);
            try
            {
                var changedOwner = baseline.revision != Revision ? "revision" :
                    ComputeSnapshotFingerprint(Progression.CaptureSnapshot()) != ComputeSnapshotFingerprint(baseline.progression) ? "progression" :
                    ComputeLiveScenarioFingerprint(ScenarioState.CaptureSnapshot()) != ComputeLiveScenarioFingerprint(baseline.scenario_state) ? "scenario" :
                    ComputeSnapshotFingerprint(StoryMode.CaptureSnapshot()) != ComputeSnapshotFingerprint(baseline.story_mode) ? "story" : null;
                if (changedOwner != null)
                    throw new InvalidOperationException("Live save owner changed during isolated " + eventId + ": " + changedOwner + ".");
            }
            catch
            {
                Progression.BeginEvent(eventId);
                throw;
            }
            Progression = nextProgression;
            ScenarioState = nextState;
            StoryMode = nextStory;
            BindProcessRandom(restoreSnapshotState: true);
        }

        private void BindProcessRandom(bool restoreSnapshotState = false)
        {
            // Native slot codecs do not own the process RNG. Snapshot RNG is
            // authoritative only for explicit checkpoint/fault recovery.
            // A null stream keeps isolated tools and deterministic replays local.
            if (processRandom != null)
                ScenarioState.BindRandomStream(processRandom, restoreSnapshotState);
        }

        public void BeginEvent(string eventId) => Progression.BeginEvent(eventId);

        public void CompleteEvent(bool recordCompletion = false) =>
            Progression.CompleteActiveEvent(recordCompletion);

        public void AbortEvent()
        {
            if (!Progression.IsAtEventBoundary)
            {
                Progression.AbortActiveEvent();
            }
        }
    }
}
