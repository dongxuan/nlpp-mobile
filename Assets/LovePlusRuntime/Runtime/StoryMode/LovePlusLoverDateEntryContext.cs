using System;

namespace LovePlus.Scenario
{
    /// <summary>The appointment/time portion of task76's live subtype1 setup
    /// (4b3ea0..4b4cf8). This consumes an admitted event; it does not decide when
    /// a date is due, allocate DatePlay, or consume the appointment.</summary>
    public sealed class LovePlusLoverDateEntryContext
    {
        private LovePlusLoverDateEntryContext(int slot, int type, LovePlusLoverAppointmentRecord record, DateTime executedAt,
            byte? skipWeekday = null)
        {
            SourceSlot = slot; DateType = type; MainMap = record.Spot;
            ScheduledAt = record.Date.Value; ExecutedAt = executedAt;
            SkipWeekday = skipWeekday;
        }
        private LovePlusLoverDateEntryContext(int type, short mainMap, DateTime executedAt,
            byte scheduledHour, byte scheduledMinute)
        {
            SourceSlot = -1; DateType = type; MainMap = mainMap; ExecutedAt = executedAt;
            ScheduledAt = new DateTime(executedAt.Year, executedAt.Month, executedAt.Day,
                scheduledHour, scheduledMinute, 0, executedAt.Kind);
        }
        // Transient, supplied only by the live RT phone owner.
        [Newtonsoft.Json.JsonIgnore] public LovePlusCompanionLook CompanionLook { get; set; }
        public int SourceSlot { get; }
        public int DateType { get; }
        public int MainMap { get; }
        public DateTime ScheduledAt { get; }
        public DateTime ExecutedAt { get; }
        public byte? SkipWeekday { get; }
        public bool IsSkip => SkipWeekday.HasValue;
        //3afc1c's ability/spot requirement clock; not ScriptProcess+50's clock.
        public DateTime RequirementClock => new DateTime(ExecutedAt.Year, ExecutedAt.Month, ExecutedAt.Day,
            ScheduledAt.Hour, ScheduledAt.Minute, ExecutedAt.Second, ExecutedAt.Millisecond, ExecutedAt.Kind);

        /// <summary>Recorded context only. No appointment is selected or consumed.</summary>
        public static LovePlusLoverDateEntryContext FromArchive(int dateType, short mainMap,
            DateTime executedAt, byte scheduledHour, byte scheduledMinute)
        {
            if (dateType < 0 || dateType > 3 || scheduledHour >= 24 || scheduledMinute >= 60)
                throw new ArgumentOutOfRangeException(nameof(dateType), "Invalid recorded ordinary Date context.");
            return new LovePlusLoverDateEntryContext(dateType, mainMap, executedAt, scheduledHour, scheduledMinute);
        }

        public static LovePlusLoverDateEntryContext FromMainDateTask(LovePlusLoverAppointmentState appointments, DateTime executedAt)
        {
            if (appointments == null) throw new ArgumentNullException(nameof(appointments));
            // This task's re-selection differs from the earlier user request24:
            // slot1 wins when both are active. There is no second slot0 status gate.
            var alternate = appointments.Record(1);
            var slot = alternate.IsActive ? 1 : 0;
            var selected = slot == 1 ? alternate : appointments.Record(0);
            if (!selected.Date.HasValue)
                throw new InvalidOperationException("Admitted DatePlay event has no original appointment date.");
            var type = slot == 1 ? 3 : 0;
            if ((selected.Flags & 1) != 0)
            {
                //54b930 action band2 covers15..17, not the telephone clock band2.
                var hour = selected.Date.Value.Hour;
                type = hour >= 15 && hour < 18 ? 1 : 2;
            }
            return new LovePlusLoverDateEntryContext(slot, type, selected, executedAt);
        }

        internal static LovePlusLoverDateEntryContext FromSkipDateTask(LovePlusLoverAppointmentState appointments,
            byte weekday)
        {
            var draft = appointments.Draft;
            if (!draft.IsActive || !draft.Date.HasValue)
                throw new InvalidOperationException("Admitted Skip DatePlay needs its active draft clock.");
            //4bec38 copies the draft into both clocks. Weekday is the
            //simulated plan value, independent of the date in the draft.
            var clock = draft.Date.Value;
            var type = weekday == 0 ? 0 : LovePlusLoverTelephoneRules.TimeBandForHour(clock.Hour) == 4 ? 1 : 2;
            return new LovePlusLoverDateEntryContext(-1, type, draft, clock, weekday);
        }
    }
}
