using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private sealed class LoverTownMapPicker
        {
            public readonly DateTime Time;
            public readonly ScenarioGameState State;
            public readonly Dictionary<int, int> Prices;
            public readonly Func<bool> IsCurrent;
            public readonly Action Cancel;
            public readonly Action<int> Confirm;
            public readonly LovePlusLoverInvitationTransaction Invitation;
            public readonly int? ReviewedSpot;
            public readonly int InitialArea;
            public readonly uint? ScriptMapMode;
            public readonly uint? ScriptMapWeather;
            public bool HideCosts;
            public HashSet<int> MealSuggestions;
            public Dictionary<int, string> Pins;
            public string AreaPin(int area) => Pins?.Where(p => p.Key / 100 == area).Select(p => p.Value).FirstOrDefault();

            public LoverTownMapPicker(DateTime time, ScenarioGameState state, Dictionary<int, int> prices,
                Func<bool> isCurrent, Action cancel, Action<int> confirm, LovePlusLoverInvitationTransaction invitation = null,
                int? reviewedSpot = null, uint? scriptMapMode = null, int scriptInitialArea = -1, uint? scriptMapWeather = null)
            {
                Time = time;
                State = state;
                Prices = prices;
                IsCurrent = isCurrent;
                Cancel = cancel;
                Confirm = confirm;
                Invitation = invitation;
                ReviewedSpot = reviewedSpot;
                ScriptMapMode = scriptMapMode;
                ScriptMapWeather = scriptMapWeather;
                // 58f590 starts mode7 inside its sole selectable region.
                var areas = prices.Keys.Select(spot => spot / 100).Distinct().ToArray();
                InitialArea = scriptMapMode.HasValue ? scriptInitialArea :
                    invitation?.IsMeeting == true && areas.Length == 1 ? areas[0] : -1;
            }

            public bool HasArea(int area) => Prices.Keys.Any(spot => spot / 100 == area);
        }

        private LoverTownMapPicker loverOutingPicker;
        private LoverTownMapPicker loverInvitationMapPicker;
        private LoverTownMapPicker CurrentTownMapPicker => scriptDestinationPicker ?? loverInvitationMapPicker ?? loverOutingPicker;

        private void RenderLoverOutingMap(int slot)
        {
            var planner = loverPlanningSession;
            var day = storyModeSession.LoverCurrentDay;
            if (planner == null || planner.IsCommitted || loverOutingPicker != null ||
                loverScheduleRoot == null || !loverScheduleRoot.activeInHierarchy ||
                planner.IsSlotLocked(slot) || planner.Selection(slot).Category != 2) return;
            PlayUiSoundEffect(0x0100031au);
            var rows = planner.Candidates[slot];
            var candidate = Enumerable.Range(0, rows.Count).First(i => rows[i].Category == 2);
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                persistentSession.Progression.ProfileConfessionDate, persistentSession.Progression.LoverMode.GirlId);
            var state = planner.CreateOutingMapPreview();
            var places = LovePlusLoverOutingMap.Candidates(state, day.Date, slot, calendar).ToDictionary(choice => choice.Spot);
            loverOutingPicker = new LoverTownMapPicker(LovePlusLoverScheduleDirectory.SlotTime(day.Date, slot), state,
                places.ToDictionary(pair => pair.Key, pair => pair.Value.Cost),
                () => ReferenceEquals(planner, loverPlanningSession) && !planner.IsCommitted,
                ReturnFromLoverOutingMap, spot =>
                {
                    if (planner.Selection(slot).Category != 2 ||
                        planner.IsSlotLocked(slot)) return;
                    var place = places[spot];
                    planner.Select(slot, candidate, place.Variant, place.Extra);
                    ReturnFromLoverOutingMap();
                });
            loverTownMap = new LovePlusLoverTownMap(state);
            loverTownMapText = LovePlusFriendMailTextCatalog.LoadFromResources();
            loverPlanCostBadges[slot].Show(null);
            var previous = LovePlusLoverOutingMap.Find(planner.Selection(slot));
            ShowLoverTownMapViewport(previous != null && places.ContainsKey(previous.Spot)
                ? previous.Spot / 100 : -1);
        }

        private void ShowLoverInvitationMap(LovePlusLoverInvitationTransaction transaction, Func<bool> ownsPage,
            Action<Action> finish, bool review)
        {
            DateTime date;
            if (review)
            {
                if (!transaction.Appointments.Draft.TryReadNativeDate(out var proposedDate))
                    throw new NotSupportedException("The proposal map has no observed appointment date.");
                date = proposedDate.Date.AddHours(12); //3e9fe8 mode10 uses the draft at noon.
            }
            else date = transaction.MapPreviewTime;
            int? reviewedSpot = review ? transaction.Appointments.Draft.Spot : (int?)null;
            var state = transaction.CreateMapPreview();
            var prices = review ? new Dictionary<int, int>() : transaction.IsMeeting
                ? transaction.MeetingPlaces.ToDictionary(row => row.Spot, row => row.Cost)
                : LovePlusLoverAppointmentCatalog.Entries
                    .Where(row => LovePlusFriendSpotHistory.ReadLevel(state, row.Spot) > 0)
                    .ToDictionary(row => row.Spot, row => row.Cost);
            if (reviewedSpot >= 0) prices.Add(reviewedSpot.Value, 0);
            Action close = review ? () => finish(() => { }) : () => finish(transaction.CancelSelection);
            loverInvitationMapPicker = new LoverTownMapPicker(date, state, prices, ownsPage,
                close, spot => finish(() => transaction.SelectSpot(spot)), transaction, reviewedSpot);
            loverTownMap = new LovePlusLoverTownMap(state);
            loverTownMapText = LovePlusFriendMailTextCatalog.LoadFromResources();
            if (!review && !transaction.IsSkip && !transaction.IsMeeting)
                OptionalFact(() =>
                {
                    var notes = ReadCompanionPromises()?[date.Date];
                    if (notes != null)
                        loverInvitationMapPicker.Pins = DateStops(notes, state, persistentSession.Progression.LoverMode.GirlId,
                            null, false)?.Pins(prices.Keys);
                });
            var area = reviewedSpot >= 0 ? reviewedSpot.Value / 100 : loverInvitationMapPicker.InitialArea;
            var suggestion = CompanionProposalFor(transaction);
            if (!review && suggestion != null && date.Date == suggestion.when.Date &&
                prices.ContainsKey(suggestion.spot)) area = LovePlusLoverAppointmentCatalog.Find(suggestion.spot).Area;
            // A replacement selector can borrow the running cover. Its old
            // transition callback no longer owns the map and must do nothing.
            if (townMapTransition?.IsRunning == true) BuildLoverTownMapViewport(area);
            else ShowLoverTownMapViewport(area);
        }

        private void StopLoverInvitationMap()
        {
            if (loverInvitationMapPicker == null) return;
            loverInvitationMapPicker = null;
            HideLoverTownMap();
            loverTownMap = null;
        }

        private void StopLoverOutingMap()
        {
            if (loverOutingPicker == null) return;
            loverOutingPicker = null;
            HideLoverTownMap();
            loverTownMap = null;
        }

        private bool IsCurrentTownMapPicker(LoverTownMapPicker picker, GameObject page) =>
            picker != null && ReferenceEquals(picker, CurrentTownMapPicker) && picker.IsCurrent() &&
            page != null && page.activeInHierarchy && ReferenceEquals(page, loverTownMapRoot);

        private void ReturnFromLoverOutingMap()
        {
            StopLoverOutingMap();
            if (IsSkipHome) { RenderSkipSchedule(); return; }
            EnsureLoverRoomShell("日程");
            RenderLoverOriginalSchedule();
        }

        private void ShowTownMapPickerConfirmation()
        {
            var picker = CurrentTownMapPicker;
            var page = loverTownMapRoot;
            if (!IsCurrentTownMapPicker(picker, page) || townMapOverlay != null || townMapSelection == null ||
                !picker.Prices.ContainsKey(townMapSelection.Spot)) return;
            var spot = townMapSelection.Spot;
            var name = picker.ScriptMapMode is 8 or 9 ? "Quest Place Confirmation" :
                picker.ScriptMapMode.HasValue ? "Date Place Confirmation" :
                picker.Invitation == null ? "Outing Confirmation" : "Telephone Place Confirmation";
            var overlay = townMapOverlay = CreateSolidPanel(name + " Overlay", page.transform, new Color(0f, 0f, 0f, .2f));
            overlay.AddComponent<LovePlusSafeArea>();
            var dialog = LovePlusInformationDialog.Create(overlay.transform, uiFont, name, Vector2.zero);
            bool IsCurrent() => IsCurrentTownMapPicker(picker, page) && ReferenceEquals(townMapOverlay, overlay);
            dialog.ShowConfirmation(loverTownMapText.Resolve(0x1901, 0x15b), () =>
            {
                if (!IsCurrent()) return;
                PlayUiSoundEffect(0x0100031au);
                picker.Confirm(spot);
            }, () =>
            {
                if (!IsCurrent()) return;
                PlayUiSoundEffect(0x0100031au);
                CloseTownMapDialog();
            });
            BindRoomSubmenuPressSound(dialog.ConfirmButton);
            BindRoomSubmenuPressSound(dialog.CancelButton);
        }
    }
}
