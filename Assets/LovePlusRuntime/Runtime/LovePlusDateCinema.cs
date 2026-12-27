using System;

namespace LovePlus.Scenario
{
    internal static class LovePlusDateCinema
    {
        internal static int Preference(LovePlusLoverDateScriptState date, DateTime executedDay,
            int girl, int? character) => Preference(date, executedDay, girl, character, out _);

        internal static int Preference(LovePlusLoverDateScriptState date, DateTime executedDay,
            int girl, int? character, out int movie)
        {
            movie = -1;
            if (date == null || executedDay == default || (uint)girl >= 3 || !character.HasValue ||
                !LovePlusFriendModeNativeRules.IsCharacterTypeAllowed((uint)girl, character.Value))
                return -1;

            var snapshot = date.CaptureSnapshot();
            var theaterCount = snapshot.theater_count_3fc;
            if (!theaterCount.HasValue || theaterCount.Value < 0 || snapshot.spot_selection == null)
                return -1;
            if (theaterCount.Value >= 2)
                return 0;

            // Rebuild the execution week's list on a private owner, retaining the native used slots.
            var selection = new LovePlusLoverDateSpotSelection();
            selection.RestoreSnapshot(snapshot.spot_selection);
            selection.RebuildRemainingCinema(executedDay);
            var remaining = selection.CaptureSnapshot();
            var preference = 0;
            for (var i = 0; i < remaining.count; i++)
            {
                var taste = LovePlusLoverDateDestinationRules.NextSpotTaste(
                    (uint)remaining.submaps[i], (uint)girl, (uint)character.Value);
                if ((int)taste <= preference) continue;
                preference = (int)taste;
                movie = remaining.submaps[i];
            }
            return preference;
        }
    }
}
