using System;
using System.Linq;
using System.Collections.Generic;
using LovePlus.Scenario;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LoverTownMapPicker scriptDestinationPicker;
        private LovePlusLoverDateRainyMapSelection scriptDestinationTask;
        private LovePlusLoverDateRainyMapSelection questDestinationMap;

        internal static LovePlusDateStops DateStops(IEnumerable<string> notes, ScenarioGameState state, int girl, int? kind,
            bool proactive, bool allowWishes = false)
        {
            var map = new LovePlusLoverTownMap(state);
            var names = LovePlusFriendMailTextCatalog.LoadFromResources();
            var places = new List<LovePlusCompanionWorld.Place>();
            foreach (var entry in LovePlusLoverAppointmentCatalog.Entries)
            {
                var spot = entry.Spot;
                var row = map.OpenArea(entry.Area).FirstOrDefault(r => r.Spot == spot);
                if (row == null) continue;
                var place = new LovePlusCompanionWorld.Place { spot = spot, accessible = row.Level > 0,
                    name = CompanionText(names.Resolve(0x301, row.NameIndex), 36) };
                if (proactive && kind is int type && (uint)type < 4)
                {
                    place.favorite = entry.Preference(girl, type) == 2;
                    place.avoid = !LovePlusLoverDateDestinationRules.LikesSpotWithoutMapOverrides(spot, (uint)girl, type);
                }
                places.Add(place);
            }
            var stops = new LovePlusDateStops(notes ?? Array.Empty<string>(), places, proactive);
            return stops.HasGoals || allowWishes ? stops : null;
        }

        private void ConfigureQuestDestinationMap(NativeCommandRegistry commands, ScenarioRuntime runtime,
            byte replay, Action validateOwner)
        {
            if (eventGalleryReplay || runtime.LoverDateStageContext != null ||
                !IsScheduledLoverScene && activePlayMode is not (DemoPlayMode.PostActionReaction or
                    DemoPlayMode.StoryOpening or DemoPlayMode.Skip)) return;
            LovePlusLoverDateRainyMapSelection.ConfigureQuest(commands, runtime, replay,
                ShowLoverDateDestinationMap, validateOwner);
        }

        private void ShowLoverDateDestinationMap(LovePlusLoverDateRainyMapSelection menu)
        {
            var runtime = scenarioDriver.Runtime;
            menu.BindRegisteredProcess(runtime);
            HideLoverDateMenu();
            if (CurrentTownMapPicker != null)
                throw new InvalidOperationException("Another task still owns the town map.");
            var ticket = menu.PendingTicket;
            if (ticket == null) throw new InvalidOperationException("Map input has already retired.");
            var clock = menu.MenuClock;
            var time = new DateTime(checked((int)clock.year), clock.month, clock.day, clock.hour, 0, 0);
            LoverTownMapPicker picker = null;
            bool Current() => ReferenceEquals(scriptDestinationPicker, picker) &&
                ReferenceEquals(scenarioDriver?.Runtime, runtime) && menu.OwnsProcess(runtime) &&
                ReferenceEquals(menu.PendingTicket, ticket);
            // These are the actual retained task's candidates, not a second
            // weather/history/opening query against the current Home state.
            picker = new LoverTownMapPicker(time, runtime.GameState,
                menu.Candidates.ToDictionary(row => row.Spot, _ => 0), Current,
                () => { }, spot =>
                {
                    if (Current()) TryCompleteLoverDateRainyMap(runtime, menu, ticket, spot);
                }, scriptMapMode: menu.Mode, scriptInitialArea: menu.Mode == 5 ? menu.Area : -1,
                scriptMapWeather: menu.MenuWeather)
            { HideCosts = true };
            scriptDestinationTask = menu;
            if (menu.IsQuestMap) questDestinationMap = menu;
            scriptDestinationPicker = picker;
            loverTownMap = new LovePlusLoverTownMap(runtime.GameState);
            loverTownMapText = LovePlusFriendMailTextCatalog.LoadFromResources();
            if (menu.Mode == 5 && loverDateFreeTimePanel?.Meal is LovePlusDateMeal meal)
                OptionalFact(() => picker.MealSuggestions = meal.SuggestedSpots(TownMapRows(menu.Area),
                    area => loverTownMapText.Resolve(0x300, area + 2),
                    index => loverTownMapText.Resolve(0x301, index)));
            if (!menu.IsQuestMap && menu.Mode is 4 or 6 && loverDateFreeTimePanel?.Stops is LovePlusDateStops stops)
                picker.Pins = stops.Pins(picker.Prices.Keys, menu.Mode == 4);
            void Retire()
            {
                // A late callback may only close its own map. Confirmation
                //does not dispose the task: retained124 publishes it later.
                if (ReferenceEquals(scriptDestinationPicker, picker)) StopLoverDateDestinationMap();
                if (ReferenceEquals(questDestinationMap, menu)) questDestinationMap = null;
            }
            runtime.ExecutionCompleted += (_, steps) => Retire();
            runtime.ExecutionFaulted += error => Retire();
            // The script can keep its screen faded while waiting for124.
            //Build this task's fullscreen surface immediately above that fade.
            BuildLoverTownMapViewport(picker.InitialArea);
            if (!menu.IsQuestMap && menu.Mode == 4 && Current()) loverDateFreeTimePanel?.Stops?.OpenMap(picker.Prices.Keys);
        }

        private void StopLoverDateDestinationMap()
        {
            if (scriptDestinationPicker == null) return;
            scriptDestinationPicker = null;
            scriptDestinationTask = null;
            if (ReferenceEquals(loverDateMenu, loverTownMapRoot)) loverDateMenu = null;
            HideLoverTownMap();
            loverTownMap = null;
        }

        private void RetireQuestDestinationMap()
        {
            var task = questDestinationMap;
            if (task == null) return;
            questDestinationMap = null;
            task.Dispose();
            if (ReferenceEquals(scriptDestinationTask, task)) StopLoverDateDestinationMap();
        }
    }
}
