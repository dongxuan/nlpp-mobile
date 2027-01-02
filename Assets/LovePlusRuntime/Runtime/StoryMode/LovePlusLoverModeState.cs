using System;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;

namespace LovePlus.Scenario
{
    public enum LovePlusLoverStateAvailability
    {
        NotStarted = 0,
        Available = 1,
        LegacyUnavailable = 2
    }

    /// <summary>Only fields copied by 26b7f0/26abd0; null means the source did not preserve them.</summary>
    [Serializable]
    public sealed class LovePlusLoverTransitionSource
    {
        public int? character_type;
        public int? axis_1c;
        public int? axis_28;
        public byte? change_byte;
        public int? pending_type;
        public byte? byte_40;
        public byte? byte_50;
        public LovePlusNativePersonalityState native_personality;

        public static LovePlusLoverTransitionSource FromFriend(LovePlusRelationshipState friend)
        {
            if (friend == null) throw new ArgumentNullException(nameof(friend));
            // Friend Feeling, Tokimeki and +a0 change-state are NOT these fields.
            return new LovePlusLoverTransitionSource
            {
                character_type = friend.CharacterType, native_personality = friend.NativePersonality?.Copy(),
                axis_1c = friend.NativePersonality?.first, axis_28 = friend.NativePersonality?.second,
                change_byte = friend.NativePersonality?.change, pending_type = friend.NativePersonality?.pending,
                byte_40 = friend.NativeRelationship40
            };
        }

        internal LovePlusLoverTransitionSource Copy()
        {
            var result = (LovePlusLoverTransitionSource)MemberwiseClone();
            result.native_personality = native_personality?.Copy();
            return result;
        }
    }

    [Serializable]
    public sealed class LovePlusLoverModeSnapshot
    {
        public const int CurrentSchema = 1;
        [JsonProperty(Required = Required.Always)] public int schema = CurrentSchema;
        [JsonProperty(Required = Required.Always)] public int availability;
        [JsonProperty(Required = Required.Always)] public int native_mode;
        [JsonProperty(Required = Required.Always)] public int girl_id = -1;
        public string relationship_started_date;
        public string last_update_date;
        public LovePlusLoverTransitionSource shared;
        public int? feeling;
        public int? feeling_previous;
        public int? friendship;
        public int? friendship_previous;
        public int? elapsed_counter;
        public byte[] counters;
        public LovePlusLoverSleepSnapshot sleep;
        public LovePlusLoverAppearanceState appearance;
        public LovePlusLoverFashionRelationship fashion_relationship;
        public LovePlusLoverRelationshipDaily daily_relationship;
        public LovePlusLoverItemInventory inventory;
        public LovePlusLoverWallet wallet;
        public LovePlusLoverAppointmentSnapshot appointments;
    }

    /// <summary>
    /// Independent native owner+1f8 record, initialized by 268e74. This is not a
    /// complete Lover schedule. Optional copied fields remain unavailable when
    /// the older Friend state never stored their native source values.
    /// </summary>
    public sealed partial class LovePlusLoverModeState
    {
        public const int CounterCount = 0x57;
        private LovePlusLoverTransitionSource shared;
        private byte[] counters;

        public LovePlusLoverStateAvailability Availability { get; private set; }
        public bool HasNativeRecord => Availability == LovePlusLoverStateAvailability.Available;
        public int NativeMode { get; private set; }
        public int GirlId { get; private set; } = -1;
        private bool normalBankDuringReplay;
        //Native mode3 retains the partner while FileSelect can select either
        //bank. Progression supplies that context; it is not another save field.
        internal void SetNormalBankDuringReplay(bool selected) => normalBankDuringReplay = selected;
        /// <summary>004a33d8 -> 00268ddc: entering Normal Lover Mode restores retained mode3 to mode2.</summary>
        internal void RestoreNormalModeFromReplay()
        {
            if (HasNativeRecord && NativeMode == 3)
            {
                NativeMode = 2;
                normalBankDuringReplay = false;
            }
        }
        /// <summary>004a3d34: entering or resuming Retrospect Mode sets mode2 to mode3 without resetting Lover data.</summary>
        internal void EnterReplayMode()
        {
            if (HasNativeRecord && NativeMode == 2)
            {
                NativeMode = 3;
                normalBankDuringReplay = false;
            }
        }
        public bool IsActive => HasNativeRecord && (NativeMode == 2 || NativeMode == 3 && normalBankDuringReplay);

        internal LovePlusLoverModeState CopyForTransaction()
        {
            var copy = FromSnapshot(CaptureSnapshot());
            //Appointment+94 is a live RAM latch, not part of the save codec.
            copy.Appointments = Appointments?.CopyForTransaction();
            copy.SetNormalBankDuringReplay(normalBankDuringReplay);
            return copy;
        }
        public DateTime? RelationshipStartedDate { get; private set; }
        // Date through which ONLY ApplyKnownDateAdvance's audited subset ran.
        public DateTime? LastUpdateDate { get; private set; }
        public int? CharacterType => HasNativeRecord ? shared.character_type : null;

        public void SetDebugCharacterType(int value)
        {
            RequireRecord();
            if (value < 0 || value > 3) throw new ArgumentOutOfRangeException(nameof(value));
            shared.character_type = value;
        }
        public int? SharedAxis1C => shared?.axis_1c;
        public int? SharedAxis28 => shared?.axis_28;
        public byte? CharacterTypeChangeByte => shared?.change_byte;
        public int? PendingCharacterType => shared?.pending_type;
        public byte? SharedByte40 => shared?.byte_40;
        public byte? RecordByte50 => shared?.byte_50;
        public int? Feeling { get; private set; }
        public int? PreviousFeeling { get; private set; }
        public int? Friendship { get; private set; }
        public int? PreviousFriendship { get; private set; }
        public ushort? DaysSinceCounterReset { get; private set; }
        public LovePlusLoverSleepSession CurrentSleep { get; private set; }
        public LovePlusLoverAppearanceState Appearance { get; private set; }
        public LovePlusLoverFashionRelationship FashionRelationship { get; private set; }
        public LovePlusLoverRelationshipDaily DailyRelationship { get; private set; }
        public LovePlusLoverItemInventory Inventory { get; private set; }
        public LovePlusLoverWallet Wallet { get; private set; }

        internal void CommitWallet(LovePlusLoverWallet wallet)
        {
            if (!IsActive || Wallet == null || wallet == null)
                throw new InvalidOperationException("Original wallet owner is unavailable.");
            wallet.Validate();
            Wallet = wallet.Copy();
        }

        internal void CommitPasswordRewards(LovePlusLoverItemInventory inventory, LovePlusLoverWallet wallet)
        {
            RequireRecord();
            if (!IsActive) throw new InvalidOperationException("Password receipts require the normal Lover owner.");
            inventory?.ValidateSavedShape();
            wallet?.Validate();
            if (inventory != null) Inventory = inventory.Copy();
            if (wallet != null) Wallet = wallet.Copy();
        }
        public LovePlusLoverAppointmentState Appointments { get; private set; }

        internal void ApplyPreparedDateAppearance(LovePlusLoverDateCoordinate.PreparedOutfit prepared)
        {
            if (!IsActive || prepared?.Owner == null || prepared.Relationship == null)
                throw new InvalidOperationException("A complete ordinary date outfit and active Lover are required.");
            Appearance = prepared.Owner.Copy();
            FashionRelationship = prepared.Relationship.Copy();
        }

        public void CommitAppointments(LovePlusLoverAppointmentState appointments)
        {
            if (appointments == null) throw new ArgumentNullException(nameof(appointments));
            Appointments = appointments.CopyForTransaction();
        }

        internal void CommitQuizActivity(LovePlusLoverModeState prepared)
        {
            RequireRecord();
            if (!IsActive || prepared == null || !prepared.IsActive || prepared.GirlId != GirlId)
                throw new InvalidOperationException("Quiz result requires its matching active relationship.");
            var appearance = prepared.Appearance?.Copy();
            Appearance = appearance;
            Feeling = prepared.Feeling; PreviousFeeling = prepared.PreviousFeeling;
            Friendship = prepared.Friendship; PreviousFriendship = prepared.PreviousFriendship;
        }

        public void CommitShopPurchase(LovePlusLoverItemInventory inventory, LovePlusLoverWallet wallet)
        {
            RequireRecord();
            if (!IsActive || Inventory == null || Wallet == null)
                throw new InvalidOperationException("Shop requires known active inventory and wallet owners.");
            if (inventory == null || wallet == null) throw new ArgumentNullException();
            inventory.ValidateSavedShape();
            wallet.Validate();
            Inventory = inventory.Copy();
            Wallet = wallet.Copy();
        }

        public LovePlusLoverSleepSession BeginSleep(DateTime date)
        {
            RequireRecord();
            if (!IsActive) throw new InvalidOperationException("Sleep requires active Lover state.");
            if (CurrentSleep != null && !CurrentSleep.IsComplete)
            {
                if (CurrentSleep.Date != date || CurrentSleep.GirlId != GirlId)
                    throw new InvalidOperationException("Finish the saved Lover sleep before changing its date or girl.");
                return CurrentSleep;
            }
            CurrentSleep = LovePlusLoverSleepSession.Create(date, GirlId);
            return CurrentSleep;
        }

        /// <summary>Commit only after a successful confession event completes. -1 is the native rejection.</summary>
        public bool CompleteConfession(int girl, LovePlusRelationshipState friend,
            LovePlusOriginalCalendarDate date, LovePlusLoverTransitionSource nativeSource = null)
        {
            if (girl == -1) return false;
            if (girl < 0 || girl >= 3) throw new ArgumentOutOfRangeException(nameof(girl));
            if (friend == null || friend.GirlSelector != (uint)girl)
                throw new ArgumentException("Confession source must be the selected Friend record.", nameof(friend));
            if (date == null) throw new ArgumentNullException(nameof(date));
            if (Availability != LovePlusLoverStateAvailability.NotStarted)
                throw new InvalidOperationException("Lover initialization cannot reset an existing or unavailable legacy history.");
            var source = nativeSource ?? LovePlusLoverTransitionSource.FromFriend(friend);
            ValidateSource(source);
            shared = CopyShared(source);
            // 26abd0 independently writes +50; 26b7f0 does not copy it.
            shared.byte_50 = NormalizeByte50(girl, source.byte_50);
            counters = new byte[CounterCount]; // Original 269d94, not inferred play history.
            Appearance = LovePlusLoverAppearanceState.CreateNew(); // Original 2693c0 constructor.
            FashionRelationship = LovePlusLoverFashionRelationship.CreateNew(); // 2693c0/26bb48, separate Lover owner.
            DailyRelationship = LovePlusLoverRelationshipDaily.CreateNew(); // 2693c0+428/+434/+440.
            Inventory = LovePlusLoverItemInventory.CreateNew(); // Original 48c090 inventory constructor.
            Wallet = LovePlusLoverWallet.CreateNew(); // Original 35969c constructor.
            Appointments = new LovePlusLoverAppointmentState(); // Original 5d5250/5d42d0 constructor.
            Feeling = 128; // 26a8f4 resets; Friend +48 is deliberately not copied.
            Friendship = 0; // 26bb48 resets; Friend +5c is deliberately not copied.
            DaysSinceCounterReset = 0;
            GirlId = girl;
            NativeMode = 2;
            Availability = LovePlusLoverStateAvailability.Available;
            RelationshipStartedDate = AsDate(date);
            LastUpdateDate = RelationshipStartedDate;
            return true;
        }

        /// <summary>2691ec retains Lover state while the caller resets its separate Friend records.</summary>
        public void SuspendForFriendReplay()
        {
            RequireRecord();
            if (!IsActive) throw new InvalidOperationException("Only active Lover state can enter native mode 3.");
            CurrentSleep = null;
            NativeMode = 3;
            normalBankDuringReplay = false;
        }

        /// <summary>268e74 mode3; returns whether the current character type changed.</summary>
        public bool ResumeFromFriend(LovePlusLoverTransitionSource source, bool copyShared) =>
            ResumeFromFriend(GirlId, source, copyShared);

        public bool ResumeFromFriend(int girl, LovePlusLoverTransitionSource source, bool copyShared)
        {
            if (girl < 0 || girl >= 3) throw new ArgumentOutOfRangeException(nameof(girl));
            RequireRecord();
            if (NativeMode != 3) throw new InvalidOperationException("Lover resume requires native mode 3.");
            if (copyShared) ValidateSource(source);
            if (copyShared && !shared.character_type.HasValue)
                throw new NotSupportedException("Previous Lover personality is unavailable for the original change comparison.");
            var changed = copyShared && shared.character_type != source.character_type;
            if (copyShared)
            {
                var byte50 = shared.byte_50;
                shared = CopyShared(source);
                shared.byte_50 = byte50; // Mode3 does not call 26abd0.
                GirlId = girl; // 26b7f0 copies shared+2c as well.
            }
            NativeMode = 2;
            return changed;
        }

        public bool TryReadCounter(uint index, out byte value)
        {
            value = 0;
            if (!HasNativeRecord || index >= CounterCount) return false;
            value = counters[index];
            return true;
        }

        /// <summary>269c60: native ushort addition then clamp at 250, including unsigned underflow.</summary>
        public void AddInteractionCounter(uint index, short delta)
        {
            RequireRecord();
            if (index >= CounterCount) return;
            counters[index] = (byte)Math.Min(250, (int)unchecked((ushort)(counters[index] + delta)));
        }

        /// <summary>26c0b4 ->78a500: signed bounded owner+58, value+5c.</summary>
        public void AddFriendshipDelta(int delta)
        {
            RequireRecord();
            if (!IsActive || !Friendship.HasValue) throw new InvalidOperationException("Native friendship owner is unavailable.");
            AddNativeFriendshipDelta(delta);
        }

        //268f5c admits the retained record in mode3 as well. This scalar write
        //does not activate the relationship or change its lifecycle.
        internal void AddNativeFriendshipDelta(int delta)
        {
            RequireRecord();
            if ((NativeMode != 2 && NativeMode != 3) || !Friendship.HasValue)
                throw new InvalidOperationException("Native friendship record is unavailable.");
            PreviousFriendship = Friendship;
            Friendship = Math.Max(0, Math.Min(0x183b2, unchecked(Friendship.Value + delta)));
        }

        public void ApplyClockFeeling(int feeling)
        {
            RequireRecord();
            if (!IsActive || feeling < 0 || feeling > 255) throw new ArgumentOutOfRangeException(nameof(feeling));
            Feeling = feeling;
            // The clock settlement currently publishes its final scalar only;
            // do not invent the previous value of an unobserved internal write.
            PreviousFeeling = null;
        }

        internal void ApplyMailPulse(LovePlusLoverModeState prepared)
        {
            if (prepared == null || !IsActive || prepared.GirlId != GirlId)
                throw new InvalidOperationException("Mail pulse belongs to another relationship.");
            Feeling = prepared.Feeling; PreviousFeeling = prepared.PreviousFeeling;
            if (Appearance != null && prepared.Appearance != null)
                Appearance.flags_20c = prepared.Appearance.flags_20c;
            if (FashionRelationship?.flags_84 != null && prepared.FashionRelationship?.flags_84 != null)
                Array.Copy(prepared.FashionRelationship.flags_84,FashionRelationship.flags_84,
                    FashionRelationship.flags_84.Length);
        }

        // TripHome 4c3174 case 8 -> 7268c4/268f5c -> 26ab98. The raw
        // setter copies +48 to +4a even when the current value is already 255.
        internal void ApplyTravelScriptFeeling()
        {
            if (!HasNativeRecord || (NativeMode != 2 && NativeMode != 3) ||
                (uint)GirlId >= LovePlusProgressionState.GirlCount || !Feeling.HasValue) return;
            PreviousFeeling = Feeling;
            Feeling = 255;
        }

        public void ApplyDateFeelingLevel(uint level)
        {
            RequireRecord();
            if (!IsActive || !Feeling.HasValue || !shared.character_type.HasValue)
                throw new InvalidOperationException("Date feeling needs the active Lover feeling and personality records.");
            var next = LovePlusGirlFeelingRules.ValueForLevel(shared.character_type.Value, level, 0, 255);
            PreviousFeeling = Feeling;
            Feeling = next;
        }

        //26aaf8 adds in signed16 before78a678 clamps, including overflow.
        public void ApplyDateFeelingDelta(int delta)
        {
            RequireRecord();
            if (!IsActive || !Feeling.HasValue) throw new InvalidOperationException("Date feeling needs the active Lover record.");
            AddNativeFeelingDelta(delta);
        }

        internal void AddNativeFeelingDelta(int delta)
        {
            RequireRecord();
            if ((NativeMode != 2 && NativeMode != 3) || !Feeling.HasValue)
                throw new InvalidOperationException("Native Lover feeling record is unavailable.");
            var next = unchecked((short)(Feeling.Value + delta));
            PreviousFeeling = Feeling;
            Feeling = Math.Max(0, Math.Min(255, (int)next));
        }

        internal void CommitParameterFieldsFrom(LovePlusLoverModeState other)
        {
            if (other == null || other.NativeMode != NativeMode || other.GirlId != GirlId ||
                other.HasNativeRecord != HasNativeRecord)
                throw new InvalidOperationException("Parameter transaction changed its Lover identity.");
            if (!HasNativeRecord) return;
            //Clone and validate before publishing any scalar. Only the fields
            //written by this command group are copied to the actual record.
            var prepared = other.CopyForTransaction();
            var axes = LovePlusRelationshipParameterCommands.CopyParameterAxes(shared?.native_personality,
                prepared.shared?.native_personality);
            Feeling = prepared.Feeling; PreviousFeeling = prepared.PreviousFeeling;
            Friendship = prepared.Friendship; PreviousFriendship = prepared.PreviousFriendship;
            shared.native_personality = axes;
            if (axes != null) SyncPersonality(axes);
        }

        // The RTC owner is independent of Friend's accelerated calendar.
        // Caller commits this once with its saved old/new clock boundary.
        public void AdvanceRtcDays(DateTime from, DateTime to, bool advanceAppearance = true, int? effectiveDays = null)
        {
            RequireRecord();
            var days = effectiveDays ?? (to.Date - from.Date).Days;
            if (!IsActive || days < 0) throw new ArgumentOutOfRangeException(nameof(to));
            if (days == 0) return;
            if (!DaysSinceCounterReset.HasValue)
                throw new NotSupportedException("Original Lover elapsed counter is unavailable.");
            DaysSinceCounterReset = (ushort)Math.Min(65530,
                (int)unchecked((ushort)(DaysSinceCounterReset.Value + days)));
            shared.byte_40 = 0;
            if (advanceAppearance) Appearance?.AdvanceDays(days, true, from.Month != to.Month || from.Year != to.Year);
        }

        public void ResetElapsedCounter()
        {
            RequireRecord();
            DaysSinceCounterReset = 0; // 269c9c.
        }

        /// <summary>
        /// Audited subset of 4d10b8: Lover+40=0 and nested+54 virtual1c (2699f4).
        /// Other date owners must be advanced by the caller in the same transaction.
        /// Same-day calls are idempotent; backwards dates require the unported native branch.
        /// </summary>
        public int ApplyKnownDateAdvance(LovePlusOriginalCalendarDate date)
        {
            RequireRecord();
            if (!IsActive) throw new InvalidOperationException("Date update requires active Lover state.");
            var target = AsDate(date);
            var elapsed = checked((int)(target - LastUpdateDate.Value).TotalDays);
            if (elapsed < 0) throw new InvalidOperationException("Native backwards-date handling is not available.");
            if (elapsed == 0) return 0;
            if (!DaysSinceCounterReset.HasValue)
                throw new NotSupportedException("Original Lover elapsed counter is unavailable.");
            DaysSinceCounterReset = (ushort)Math.Min(65530,
                (int)unchecked((ushort)(DaysSinceCounterReset.Value + elapsed)));
            shared.byte_40 = 0;
            // 4d10b8 sets this boundary on any month/year change, including
            // months within the same season; it is not a season-index test.
            Appearance?.AdvanceDays(elapsed, true,
                LastUpdateDate.Value.Month != target.Month || LastUpdateDate.Value.Year != target.Year);
            LastUpdateDate = target;
            return elapsed;
        }

        public LovePlusLoverModeSnapshot CaptureSnapshot() => new LovePlusLoverModeSnapshot
        {
            availability = (int)Availability, native_mode = NativeMode, girl_id = GirlId,
            relationship_started_date = FormatDate(RelationshipStartedDate), last_update_date = FormatDate(LastUpdateDate),
            shared = shared?.Copy(), feeling = HasNativeRecord ? Feeling : 0, feeling_previous = PreviousFeeling,
            friendship = HasNativeRecord ? Friendship : 0,
            friendship_previous = PreviousFriendship,
            elapsed_counter = HasNativeRecord ? DaysSinceCounterReset : 0,
            counters = counters == null ? null : (byte[])counters.Clone(),
            sleep = CurrentSleep?.CreateSnapshot(), appearance = Appearance?.Copy(), inventory = Inventory?.Copy(), wallet = Wallet?.Copy(),
            appointments = Appointments?.CaptureSnapshot(), fashion_relationship = FashionRelationship?.Copy(),
            daily_relationship = DailyRelationship?.Copy()
        };

        public static LovePlusLoverModeState FromSnapshot(LovePlusLoverModeSnapshot snapshot, int legacyGirl = -1)
        {
            if (legacyGirl < -1 || legacyGirl >= 3) throw new FormatException("Invalid legacy lover girl.");
            if (snapshot == null)
                return new LovePlusLoverModeState
                {
                    Availability = legacyGirl < 0 ? LovePlusLoverStateAvailability.NotStarted : LovePlusLoverStateAvailability.LegacyUnavailable,
                    GirlId = legacyGirl
                };
            if (snapshot.schema != LovePlusLoverModeSnapshot.CurrentSchema || snapshot.availability < 0 || snapshot.availability > 2)
                throw new FormatException("Unsupported Lover state schema or availability.");
            var result = new LovePlusLoverModeState
            {
                Availability = (LovePlusLoverStateAvailability)snapshot.availability,
                NativeMode = snapshot.native_mode, GirlId = snapshot.girl_id
            };
            if (!result.HasNativeRecord)
            {
                if (snapshot.native_mode != 0 || snapshot.shared != null || snapshot.counters != null || snapshot.sleep != null || snapshot.appearance != null || snapshot.fashion_relationship != null || snapshot.inventory != null || snapshot.wallet != null || snapshot.appointments != null ||
                    snapshot.relationship_started_date != null || snapshot.last_update_date != null ||
                    snapshot.feeling.GetValueOrDefault() != 0 || snapshot.feeling_previous != null || snapshot.friendship.GetValueOrDefault() != 0 || snapshot.friendship_previous != null || snapshot.elapsed_counter.GetValueOrDefault() != 0 ||
                    (result.Availability == LovePlusLoverStateAvailability.NotStarted ? snapshot.girl_id != -1 : snapshot.girl_id < 0 || snapshot.girl_id >= 3))
                    throw new FormatException("Unavailable Lover history cannot contain invented native state.");
                return result;
            }
            if (snapshot.girl_id < 0 || snapshot.girl_id >= 3 || snapshot.native_mode != 2 && snapshot.native_mode != 3 ||
                snapshot.counters == null || snapshot.counters.Length != CounterCount || snapshot.counters.Any(value => value > 250) ||
                snapshot.feeling < 0 || snapshot.feeling > 255 || snapshot.feeling_previous < 0 || snapshot.feeling_previous > 255 || snapshot.friendship < 0 || snapshot.friendship > 0x183b2 || snapshot.friendship_previous < 0 || snapshot.friendship_previous > 0x183b2 ||
                snapshot.elapsed_counter < 0 || snapshot.elapsed_counter > 65530)
                throw new FormatException("Invalid native Lover record.");
            try { ValidateSource(snapshot.shared, requireCharacterType: false); }
            catch (ArgumentException exception) { throw new FormatException("Invalid Lover shared record.", exception); }
            result.RelationshipStartedDate = ParseDate(snapshot.relationship_started_date);
            result.LastUpdateDate = ParseDate(snapshot.last_update_date);
            if (result.LastUpdateDate.Value < result.RelationshipStartedDate.Value)
                throw new FormatException("Lover update date precedes relationship start.");
            result.shared = snapshot.shared.Copy();
            result.Feeling = snapshot.feeling;
            result.PreviousFeeling = snapshot.feeling_previous;
            result.Friendship = snapshot.friendship;
            result.PreviousFriendship = snapshot.friendship_previous;
            result.DaysSinceCounterReset = snapshot.elapsed_counter.HasValue ? (ushort?)snapshot.elapsed_counter.Value : null;
            result.counters = (byte[])snapshot.counters.Clone();
            snapshot.wallet?.Validate();
            result.Wallet = snapshot.wallet?.Copy();
            result.Appointments = LovePlusLoverAppointmentState.Restore(snapshot.appointments);
            snapshot.inventory?.ValidateSavedShape();
            result.Inventory = snapshot.inventory?.Copy();
            result.Appearance = snapshot.appearance?.Copy(); // Missing legacy history stays unavailable.
            result.FashionRelationship = snapshot.fashion_relationship?.Copy();
            result.DailyRelationship = snapshot.daily_relationship?.Copy();
            if (snapshot.sleep != null)
            {
                result.CurrentSleep = LovePlusLoverSleepSession.Restore(snapshot.sleep);
                if (result.CurrentSleep.GirlId != result.GirlId || (result.NativeMode != 2 && result.NativeMode != 3))
                    throw new FormatException("Saved Lover sleep requires its active matching relationship.");
            }
            return result;
        }

        private static LovePlusLoverTransitionSource CopyShared(LovePlusLoverTransitionSource source)
        {
            var result = source.Copy();
            if (result.axis_1c.HasValue) result.axis_1c = Math.Max(0, Math.Min(255, result.axis_1c.Value));
            if (result.axis_28.HasValue) result.axis_28 = Math.Max(0, Math.Min(255, result.axis_28.Value));
            return result;
        }

        public void SetCallingName(byte name)
        { RequireRecord(); shared.byte_50 = NormalizeByte50(GirlId, name); }

        private static byte? NormalizeByte50(int girl, byte? value) =>
            value.HasValue ? (byte?)(value.Value >= (girl == 2 ? 49 : 45) ? 0 : value.Value) : null;

        private static void ValidateSource(LovePlusLoverTransitionSource source, bool requireCharacterType = true)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (requireCharacterType && !source.character_type.HasValue ||
                source.character_type < 0 || source.character_type > 3 ||
                source.pending_type.HasValue && (source.pending_type < 0 || source.pending_type > 3) ||
                source.axis_1c.HasValue && (source.axis_1c < 0 || source.axis_1c > 255) ||
                source.axis_28.HasValue && (source.axis_28 < 0 || source.axis_28 > 255))
                throw new ArgumentOutOfRangeException(nameof(source));
        }

        private void RequireRecord()
        {
            if (!HasNativeRecord) throw new InvalidOperationException("Native Lover state is unavailable.");
        }

        private static DateTime AsDate(LovePlusOriginalCalendarDate date) => date == null
            ? throw new ArgumentNullException(nameof(date)) : new DateTime(date.Year, date.Month, date.Day);
        private static string FormatDate(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static DateTime ParseDate(string value)
        {
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new FormatException("Lover date must be an explicit calendar date.");
            return date;
        }
    }
}
