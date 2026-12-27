using System;
using System.Linq;
using LovePlus.Scenario;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusDateCinemaSmoke
    {
        public static void Run()
        {
            var day = new DateTime(2026, 12, 23);
            var date = new LovePlusLoverDateScriptState();
            Check(LovePlusDateCinema.Preference(date, day, 0, 3, out var film) == 2 && film == 10201,
                "Find a liked film before cinema has prepared the menu.");
            Check(LovePlusDateCinema.Preference(date, day, 1, 1) == 1,
                "An acceptable film ranks above a disliked film.");

            var input = new LovePlusLoverDateSpotSelection.Input(
                2026, 12, 23, 18, false, false, 0, 0, 0, 0, 0);
            var programme = date.PrepareSpotSelection(3, input, null);
            Check(programme.LabelMaps.SequenceEqual(new short[] { 10201, 10204 }), "Execution-week films.");
            date.SelectSpot(1);
            date.CountTheater();
            var before = date.CaptureSnapshot();

            Check(LovePlusDateCinema.Preference(date, day, 0, 3, out film) == 0 && film == -1,
                "The only remaining film is disliked.");
            Check(LovePlusDateCinema.Preference(date, day, 0, 2) == 2,
                "A different personality likes the remaining film.");
            var after = date.CaptureSnapshot();
            Check(after.spot_selection.count == before.spot_selection.count &&
                after.spot_selection.parent_map == before.spot_selection.parent_map &&
                after.spot_selection.used.SequenceEqual(before.spot_selection.used) &&
                after.spot_selection.submaps.SequenceEqual(before.spot_selection.submaps) &&
                after.spot_selection.keys.SequenceEqual(before.spot_selection.keys) &&
                after.remembered_map == before.remembered_map &&
                after.cinema_selection_447 == before.cinema_selection_447 &&
                after.theater_count_3fc == before.theater_count_3fc &&
                after.random_cache.SequenceEqual(before.random_cache),
                "Preview preserves the original DatePlay selection, count and random cache.");

            date.SelectOtherMovie(day);
            Check(LovePlusDateCinema.Preference(date, day, 0, 2) == 0,
                "Both programme slots are used even with a visit remaining.");
            date = new LovePlusLoverDateScriptState();
            date.CountTheater();
            Check(LovePlusDateCinema.Preference(date, day, 0, 2) == 2,
                "A visit remains even when no film choice has been recorded.");
            date.CountTheater();
            Check(LovePlusDateCinema.Preference(date, day, 0, 2) == 0,
                "The visit cap applies even with both programme slots unused.");

            Check(LovePlusDateCinema.Preference(date, day, -1, 0) == -1 &&
                LovePlusDateCinema.Preference(date, day, 3, 0) == -1 &&
                LovePlusDateCinema.Preference(date, day, 0, 1) == -1 &&
                LovePlusDateCinema.Preference(date, day, 0, 4) == -1 &&
                LovePlusDateCinema.Preference(date, day, 0, null) == -1 &&
                LovePlusDateCinema.Preference(date, default, 0, 0) == -1 &&
                LovePlusDateCinema.Preference(null, day, 0, 0) == -1,
                "Invalid input leaves preference unknown.");

            var legacy = new LovePlusLoverDateScriptState().CaptureSnapshot();
            legacy.theater_count_3fc = null;
            Check(LovePlusDateCinema.Preference(LovePlusLoverDateScriptState.Restore(legacy), day, 0, 0) == -1,
                "Older dates can lack the theater count.");
            legacy.theater_count_3fc = 0;
            legacy.spot_selection = null;
            Check(LovePlusDateCinema.Preference(LovePlusLoverDateScriptState.Restore(legacy), day, 0, 0) == -1,
                "Older dates can lack the programme selection state.");
            UnityEngine.Debug.Log("DATE_CINEMA_SMOKE_OK");
        }

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }
    }
}
