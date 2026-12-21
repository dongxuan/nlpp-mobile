using System;
using System.IO;
using Newtonsoft.Json;

namespace LovePlus.Scenario
{
    public enum LovePlusStoryRecoveryPrompt
    {
        None, FirstReminder, RepeatReminder, Apology, RepeatApology
    }

    // Slot metadata lives outside gameplay checkpoints. Browsing a slot does
    // not start a session, and replaying a checkpoint does not rewind a review.
    public sealed class LovePlusStorySessionRecovery
    {
        internal const byte FriendReminder = 1;
        internal const byte RelationshipReminder = 2;
        internal const byte RelationshipRepeat = 4;
        internal const byte RelationshipApology = 8;
        internal const byte RelationshipRepeatApology = 16;

        [JsonConstructor]
        internal LovePlusStorySessionRecovery(bool unfinished, uint interruptionCount,
            byte history, DateTimeOffset lastGameplaySaveUtc, int? nativeGirl = null)
        {
            if (history > 31) throw new FormatException("Invalid story recovery history.");
            Unfinished = unfinished;
            InterruptionCount = interruptionCount;
            History = history;
            LastGameplaySaveUtc = lastGameplaySaveUtc.ToUniversalTime();
            NativeGirl = nativeGirl;
        }

        [JsonProperty("unfinished", Required = Required.Always)] public bool Unfinished { get; }
        [JsonProperty("interruptionCount", Required = Required.Always)] public uint InterruptionCount { get; }
        [JsonProperty("history", Required = Required.Always)] public byte History { get; }
        [JsonProperty("lastGameplaySaveUtc", Required = Required.Always)] public DateTimeOffset LastGameplaySaveUtc { get; }
        [JsonProperty("nativeGirl", NullValueHandling = NullValueHandling.Ignore)] public int? NativeGirl { get; }

        internal static LovePlusStorySessionRecovery Start(DateTimeOffset now) => new(true, 0, 0, now);

        public static uint FriendFirstReminderFlag(int girl) => girl switch
        {
            0 => 0x9400085fu,
            1 => 0x8b000851u,
            2 => 0x81000851u,
            _ => throw new ArgumentOutOfRangeException(nameof(girl))
        };

        public static readonly uint[] AllPenaltySeenFlags =
        {
            0x9400085fu, 0x8b000851u, 0x81000851u,
            0x9400178eu, 0x9400178fu, 0x94001790u, 0x94001791u, 0x94001792u, 0x94001793u,
            0x94001794u, 0x94001795u, 0x94001796u, 0x940017afu, 0x940017b0u, 0x940017b1u,
            0x8b00177du, 0x8b00177eu, 0x8b00177fu, 0x8b001780u, 0x8b001781u, 0x8b001782u,
            0x8b001783u, 0x8b001784u, 0x8b001785u, 0x8b00179eu, 0x8b00179fu, 0x8b0017a0u,
            0x8100177fu, 0x81001780u, 0x81001781u, 0x81001782u, 0x81001783u, 0x81001784u,
            0x81001785u, 0x81001786u, 0x81001787u, 0x810017a0u, 0x810017a1u, 0x810017a2u
        };

        internal LovePlusStorySessionRecovery Saved(DateTimeOffset now, bool unfinished, int? nativeGirl = null) =>
            new(unfinished, InterruptionCount, History, now, nativeGirl ?? NativeGirl);

        internal LovePlusStorySessionRecovery WithNativeGirl(int? nativeGirl) =>
            nativeGirl == NativeGirl ? this : new(Unfinished, InterruptionCount, History, LastGameplaySaveUtc, nativeGirl);

        internal bool IsSameAs(LovePlusStorySessionRecovery other) =>
            other != null && Unfinished == other.Unfinished && InterruptionCount == other.InterruptionCount &&
            History == other.History && LastGameplaySaveUtc == other.LastGameplaySaveUtc && NativeGirl == other.NativeGirl;

        internal (LovePlusStoryRecoveryPrompt prompt, LovePlusStorySessionRecovery next) Review(
            DateTimeOffset now, bool friend, bool hasSceneGirl, bool? friendReminderSeenOverride = null,
            int? resolvedNativeGirl = null)
        {
            var nextGirl = resolvedNativeGirl ?? NativeGirl;
            if (now - LastGameplaySaveUtc >= TimeSpan.FromDays(30))
                return (LovePlusStoryRecoveryPrompt.None, new(true, 0, History, LastGameplaySaveUtc, nextGirl));
            if (!Unfinished)
                return (LovePlusStoryRecoveryPrompt.None, Saved(LastGameplaySaveUtc, unfinished: true, nextGirl));
            if (!hasSceneGirl)
                return (LovePlusStoryRecoveryPrompt.None, new(true, InterruptionCount, History, LastGameplaySaveUtc, nextGirl));

            var prompt = SelectPrompt(friend, friendReminderSeenOverride);
            var history = prompt switch
            {
                LovePlusStoryRecoveryPrompt.FirstReminder => friend ? FriendReminder : RelationshipReminder,
                LovePlusStoryRecoveryPrompt.RepeatReminder => RelationshipRepeat,
                LovePlusStoryRecoveryPrompt.Apology => friend ? (byte)0 : RelationshipApology,
                LovePlusStoryRecoveryPrompt.RepeatApology => RelationshipRepeatApology,
                _ => (byte)0
            };
            var count = InterruptionCount >= 15 ? 5u : InterruptionCount + 1;
            return (prompt, new(true, count, (byte)(History | history), LastGameplaySaveUtc, nextGirl));
        }

        internal static ulong ResolveSceneToken(LovePlusStoryRecoveryPrompt prompt, bool friend, int girl, int personality)
        {
            if (prompt == LovePlusStoryRecoveryPrompt.None || girl is < 0 or >= 3) return 0;
            var bank = girl == 0 ? 0x14039d0000000000ul : girl == 1 ? 0x0b039d0000000000ul : 0x01039d0000000000ul;
            if (friend) return bank | 0x00000003e8040000ul |
                (prompt == LovePlusStoryRecoveryPrompt.FirstReminder ? 2ul : 3ul);

            // STAT selectors 59–61 map Relationship+30 to one of three bank objects.
            var route = personality switch { 0 => 3, 1 => girl == 0 ? 1 : 2, 2 => girl == 0 ? 2 : 1, _ => 1 };
            var entry = prompt switch
            {
                LovePlusStoryRecoveryPrompt.FirstReminder => 2,
                LovePlusStoryRecoveryPrompt.RepeatReminder => 3,
                LovePlusStoryRecoveryPrompt.Apology => 4,
                LovePlusStoryRecoveryPrompt.RepeatApology => 5,
                _ => throw new ArgumentOutOfRangeException(nameof(prompt))
            };
            return bank | ((ulong)route << 16) | (uint)entry;
        }

        private LovePlusStoryRecoveryPrompt SelectPrompt(bool friend, bool? friendReminderSeenOverride = null)
        {
            bool Seen(byte mask) => (History & mask) != 0;
            if (friend)
            {
                var friendSeen = friendReminderSeenOverride ?? Seen(FriendReminder);
                if (InterruptionCount == 0 && !friendSeen) return LovePlusStoryRecoveryPrompt.FirstReminder;
                return InterruptionCount > 0 && friendSeen
                    ? LovePlusStoryRecoveryPrompt.Apology : LovePlusStoryRecoveryPrompt.None;
            }
            return InterruptionCount switch
            {
                0 when !Seen(RelationshipReminder) => LovePlusStoryRecoveryPrompt.FirstReminder,
                1 when Seen(RelationshipReminder) && !Seen(RelationshipRepeat) => LovePlusStoryRecoveryPrompt.RepeatReminder,
                2 when Seen(RelationshipRepeat) && !Seen(RelationshipApology) => LovePlusStoryRecoveryPrompt.Apology,
                >= 3 and <= 8 or >= 10 and <= 13 => LovePlusStoryRecoveryPrompt.RepeatReminder,
                9 when Seen(RelationshipApology | RelationshipRepeatApology) => LovePlusStoryRecoveryPrompt.RepeatApology,
                >= 14 => LovePlusStoryRecoveryPrompt.Apology,
                _ => LovePlusStoryRecoveryPrompt.None
            };
        }
    }

    public sealed partial class LovePlusPersistentSession
    {
        private LovePlusStorySessionRecovery storySessionRecovery;

        public sealed class StorySessionReview
        {
            internal StorySessionReview(LovePlusPersistentSession owner, LovePlusStorySessionRecovery before,
                long revision, LovePlusStoryRecoveryPrompt prompt, LovePlusStorySessionRecovery next,
                ulong sceneToken, int sceneGirl, bool isFriend)
            {
                Owner = owner; Before = before; Revision = revision; Prompt = prompt; Next = next;
                SceneToken = sceneToken; SceneGirl = sceneGirl; IsFriend = isFriend;
            }

            internal LovePlusPersistentSession Owner { get; }
            internal LovePlusStorySessionRecovery Before { get; }
            internal long Revision { get; }
            internal LovePlusStorySessionRecovery Next { get; }
            internal bool IsFriend { get; }
            public LovePlusStoryRecoveryPrompt Prompt { get; }
            public ulong SceneToken { get; }
            public int SceneGirl { get; }
        }

        public void StartNewStorySession(DateTimeOffset now)
        {
            if (HasLoadedSave || storySessionRecovery != null || skipHomeSave != null)
                throw new InvalidOperationException("A new story session requires a new slot.");
            storySessionRecovery = LovePlusStorySessionRecovery.Start(now);
        }

        public StorySessionReview ReviewStorySession(DateTimeOffset now, bool friend)
        {
            if (!HasLoadedSave || !CanSave || skipHomeSave != null)
                throw new InvalidOperationException("Story recovery requires a loaded title slot.");
            var current = storySessionRecovery ?? new LovePlusStorySessionRecovery(
                false, 0, 0, DateTimeOffset.Parse(SavedAtUtc, System.Globalization.CultureInfo.InvariantCulture));
            var lover = Progression.LoverMode;
            int girl;
            if (friend)
            {
                var activeFriendGirl = LovePlusFriendModeNativeRules.ResolveSavedFriendGirl(Progression, ScenarioState);
                girl = activeFriendGirl >= 0 ? activeFriendGirl : (current.NativeGirl ?? Progression.OpeningProfile.Character);
            }
            else
            {
                girl = current.NativeGirl ?? lover.GirlId;
            }
            var valid = girl is >= 0 and < 3 && (friend || lover.GirlId == girl);
            bool? friendSeenOverride = null;
            if (friend && valid)
            {
                var bitSeen = ScenarioState.ReadBitFlag(LovePlusStorySessionRecovery.FriendFirstReminderFlag(girl)) != 0;
                var legacyHistoryMatchesGirl = ((current.History & LovePlusStorySessionRecovery.FriendReminder) != 0) &&
                    (!current.NativeGirl.HasValue || current.NativeGirl.Value == girl);
                friendSeenOverride = bitSeen || legacyHistoryMatchesGirl;
            }
            var (prompt, next) = current.Review(now, friend, valid, friendSeenOverride,
                valid ? girl : current.NativeGirl);
            var token = LovePlusStorySessionRecovery.ResolveSceneToken(prompt, friend, girl, lover.CharacterType ?? 0);
            return new StorySessionReview(this, storySessionRecovery, Revision, prompt, next, token, girl, friend);
        }

        public void ContinueStorySession(StorySessionReview review)
        {
            if (review == null || review.Owner != this || !ReferenceEquals(review.Before, storySessionRecovery) ||
                review.Revision != Revision || !CanSave)
                throw new InvalidOperationException("The selected story session changed before entry.");
            uint? setBitFlag = null;
            if (review.IsFriend && review.Prompt == LovePlusStoryRecoveryPrompt.FirstReminder &&
                review.SceneGirl is >= 0 and < 3)
            {
                setBitFlag = LovePlusStorySessionRecovery.FriendFirstReminderFlag(review.SceneGirl);
            }
            var updated = store.WriteStorySessionRecovery(slot, Revision, review.Before, review.Next, setBitFlag, ScenarioState);
            if (setBitFlag.HasValue) ScenarioState.WriteBitFlag(setBitFlag.Value, 1);
            storySessionRecovery = review.Next;
            LocalContentId = updated;
        }

        public LovePlusSaveDocument SaveAndEndStorySession(Func<LovePlusSaveDocument> save)
        {
            var owner = SlotOwner;
            var before = owner.storySessionRecovery;
            var ending = before?.Saved(before.LastGameplaySaveUtc, unfinished: false);
            owner.storySessionRecovery = ending;
            try { return save(); }
            catch
            {
                if (ReferenceEquals(owner.storySessionRecovery, ending))
                    owner.storySessionRecovery = before;
                throw;
            }
        }
    }

    public sealed partial class LovePlusJsonSaveStore
    {
        // Entry rewrites the primary without rotating the backup or committing
        // any live gameplay. Carry only the exact disk snapshot across it.
        internal Action<string, int, string, string> RecoveryRewritten;

        internal string WriteStorySessionRecovery(string slot, long revision,
            LovePlusStorySessionRecovery before, LovePlusStorySessionRecovery recovery,
            uint? friendReminderBitFlag = null, ScenarioGameState liveState = null)
        {
            if (!IsStorySlot(slot)) throw new InvalidOperationException("Story recovery requires a story slot.");
            if (!TryLoad(slot, out var document)) throw new FileNotFoundException("Story slot is unavailable.");
            var previous = document.localContentId;
            if (document.revision != revision ||
                !(before?.IsSameAs(document.story_session_recovery) ?? document.story_session_recovery == null))
                throw new IOException("The selected story slot changed before entry.");
            document.story_session_recovery = recovery;
            if (friendReminderBitFlag.HasValue || liveState != null)
            {
                var diskState = ScenarioGameState.FromSnapshot(document.scenario_state);
                if (friendReminderBitFlag.HasValue) diskState.WriteBitFlag(friendReminderBitFlag.Value, 1);
                if (liveState != null)
                {
                    foreach (var flag in LovePlusStorySessionRecovery.AllPenaltySeenFlags)
                        if (liveState.ReadBitFlag(flag) != 0) diskState.WriteBitFlag(flag, 1);
                }
                document.scenario_state = diskState.CaptureSnapshot();
            }
            // Only metadata changed. Keep the preceding gameplay backup and
            // the last-saved title selection exactly where they were.
            SaveCore(slot, document, updateTitleSelection: false, rotateBackup: false);
            var next = document.localContentId;
            if (previous != null && next != null && previous != next && recovery.NativeGirl is int girl)
                RecoveryRewritten?.Invoke(slot, girl, previous, next);
            return next;
        }
    }
}
