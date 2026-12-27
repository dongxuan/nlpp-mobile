using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Content;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        [Serializable] private sealed class TownMapLayout { public TownMapLayoutMap[] maps; }
        [Serializable] private sealed class TownMapLayoutMap { public int number; public TownMapLayoutGroup[] groups; }
        [Serializable] private sealed class TownMapLayoutGroup { public int kind; public float[][] positions; }
        private sealed class TownMapMarker
        {
            public RectTransform Rect;
            // Immutable original MLB anchor: label decluttering only moves Rect.
            public float[] Position;
            public LovePlusLoverTownMap.Entry Row;
            public bool Visible = true;
        }
        private readonly List<TownMapMarker> townMapMarkers = new List<TownMapMarker>();
        private TownMapLayout townMapLayout;
        private LovePlusTownMapPresentation townMapPresentation;
        private LovePlusTownMapView townMapView;
        private GameObject townMapOverlay;
        private LovePlusLoverTownMap.Entry townMapSelection;
        private int townMapSelectedArea = -1;
        private int townMapLastClickedArea = -2;
        private float townMapLastClickTime;
        private int townMapFilter;
        // Original TRB0300[7] / area5 is school, reached by story rather than normal town browsing.
        private static readonly int[] TownMapBrowsableAreas = { 0, 1, 2, 3, 4, 6 };
        private LovePlusScreenTransition townMapTransition;

        private void ShowLoverTownMapMenu()
        {
            HideLoverTownMap();
            loverTownMapRoot = CreateLoverRoomPage("Town Map Menu", "地图");
            AddTownMapMenuRow("Town Map Browse", "城市一览", 0, 2, ShowLoverTownMapAreas);
            AddTownMapMenuRow("Town Map Voice", "城市语音设置", 1, 2, ShowLoverTownVoice);
            AddTownMapReturn("返回", () =>
            {
                if (loverTownMapRoot != null && LovePlusMenuSlide.IsPlaying(loverTownMapRoot.transform)) return;
                PlayUiSoundEffect(0x0100031bu);
                LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverTownMapRoot.transform, () =>
                {
                    loverTownMap = null;
                    ReturnToLoverHome();
                });
            }, playPress: true);
        }

        private void AddTownMapMenuRow(string name, string label, int index, int total, Action select)
        {
            var button = LovePlusOptionMenuItem.CreatePatterned(loverTownMapRoot.transform, uiFont, name, label,
                LovePlusOptionMenuItem.PatternedRowPosition(index, total), () =>
                {
                    if (loverTownMapRoot != null && LovePlusMenuSlide.IsPlaying(loverTownMapRoot.transform)) return;
                    PlayUiSoundEffect(0x0100031au);
                    LovePlusMenuSlide.Play<LovePlusOptionMenuItem>((RectTransform)loverTownMapRoot.transform, select);
                });
            BindRoomSubmenuPressSound(button);
        }

        // Native 0x49 TownMapReputation (offline local ranking + daily programmes).
        private void ShowLoverTownMapReputation()
        {
            HideLoverTownMap();
            loverTownMapRoot = CreateLoverRoomPage("Town Map Reputation", "人气地点");
            var today = storyModeSession?.LoverCurrentDay?.Date ?? LoverLocalNow.Date;
            var entries = TownMapBrowsableAreas
                .SelectMany(area => loverTownMap.OpenArea(area))
                .Where(row => row.IsKnown)
                .OrderByDescending(row => row.Level)
                .ThenBy(row => row.Area)
                .ThenBy(row => row.Spot)
                .Take(6)
                .ToArray();
            AddText("Reputation Subtitle", loverTownMapRoot.transform,
                entries.Length == 0 ? "尚未发现任何约会地点。\n多和女友外出即可积累地点熟悉度。" : "当前熟悉度最高的约会地点：",
                11, Ink, new Vector2(0, 146), new Vector2(232, 34), TextAnchor.MiddleCenter);
            for (var i = 0; i < entries.Length; i++)
            {
                var row = entries[i];
                var label = $"Lv.{row.Level}  {loverTownMapText.Resolve(0x301, row.NameIndex)}";
                CreateSizedTextButton(loverTownMapRoot.transform, label,
                    new Vector2(0, 102 - i * 38), new Vector2(226, 32), 11,
                    () => ShowLoverTownMapDetail(row, 0), buttonOwnsVisuals: true).name = "Town Reputation Spot " + row.Spot;
            }
            AddTownMapReturn("返回", ShowLoverTownMapMenu, playPress: true);
            FitCollectionPage(loverTownMapRoot);
        }

        // Native 0x4f TownGuideHome (offline local guide: weekly programmes & area discovery summary).
        private void ShowLoverTownGuide()
        {
            HideLoverTownMap();
            loverTownMapRoot = CreateLoverRoomPage("Town Guide Home", "城镇指南");
            var now = storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
            var cinema = LovePlusLoverSpotProgrammes.Category(now, 2);
            var show = LovePlusLoverSpotProgrammes.Category(now, 0);
            var gallery = LovePlusLoverSpotProgrammes.Category(now, 1);
            var lines = new List<string>
            {
                $"【十羽野市本周节目】({now:yyyy年M月d日})",
                $"・电影院档期：第 {cinema + 1} 期节目上映中",
                $"・活动舞台演出：第 {show + 1} 期公演中",
                $"・美术馆特展：第 {gallery + 1} 期展览中",
                "",
                "【各区域探索进度】"
            };
            foreach (var area in TownMapBrowsableAreas)
            {
                var rows = loverTownMap.OpenArea(area);
                var known = rows.Count(r => r.IsKnown);
                var lv2 = rows.Count(r => r.IsKnown && r.Level >= 2);
                lines.Add($"・{loverTownMapText.Resolve(0x300, area + 2)}：已发现 {known}/{rows.Count}（Lv.2+：{lv2}）");
            }
            var body = AddText("Town Guide Body", loverTownMapRoot.transform, string.Join("\n", lines),
                10, Ink, new Vector2(0, 10), new Vector2(232, 260), TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            AddTownMapReturn("返回", ShowLoverTownMapMenu, playPress: true);
            FitCollectionPage(loverTownMapRoot);
        }
        private void ShowLoverTownMapAreas() => ShowLoverTownMapViewport(-1);

        private void ShowLoverTownMapViewport(int area)
        {
            townMapTransition = canvas.GetComponent<LovePlusScreenTransition>() ?? canvas.gameObject.AddComponent<LovePlusScreenTransition>();
            var picker = CurrentTownMapPicker;
            townMapTransition.Play(() =>
            {
                if (ReferenceEquals(picker, CurrentTownMapPicker) && (picker == null || picker.IsCurrent()))
                    BuildLoverTownMapViewport(area);
            });
        }

        private void BuildLoverTownMapViewport(int area)
        {
            HideLoverTownMap();
            var picker = CurrentTownMapPicker;
            if (picker?.ScriptMapMode == 5 && area != picker.InitialArea)
                throw new InvalidOperationException("Meal destination must remain in its original region.");
            if (picker != null && picker.Invitation == null && !picker.ScriptMapMode.HasValue)
                loverScheduleRoot?.SetActive(false);
            townMapSelectedArea = area; townMapSelection = null;
            townMapLastClickedArea = -2;
            // Script maps retain their current scenario backdrop and frozen screen.
            var page = loverTownMapRoot = picker?.ScriptMapMode.HasValue == true
                ? CreateSolidPanel(picker.ScriptMapMode is 8 or 9 ? "Quest Destination" : "Date Destination",
                    canvas.transform, Color.black)
                : CreateLoverRoomPage(picker?.Invitation != null ? "Lover Invitation Map" :
                    picker != null ? "Lover Outing Map" : area < 0 ? "Lover Town Map" : "Town Map Region", null, canvas.transform);
            if (picker?.ScriptMapMode.HasValue == true)
                loverDateMenu = page;
            if (picker?.ScriptMapMode.HasValue == true || picker?.Invitation != null)
                LovePlusUiOverlayLayer.Apply(page, canvas);
            bool OwnsMapPage() => page != null && page.activeInHierarchy && ReferenceEquals(page, loverTownMapRoot) &&
                (picker == null || IsCurrentTownMapPicker(picker, page));
            var reviewedSpot = picker?.ReviewedSpot;
            townMapView = page.AddComponent<LovePlusTownMapView>();
            townMapView.Build(uiFont, () =>
            {
                if (!OwnsMapPage()) return;
                if (picker != null)
                {
                    if (picker.ScriptMapMode.HasValue)
                    {
                        if (picker.ScriptMapMode != 5 && area >= 0)
                        {
                            PlayUiSoundEffect(0x0100031au);
                            ShowLoverTownMapAreas();
                        }
                        return;
                    }
                    PlayUiSoundEffect(0x0100031au);
                    if (area < 0 || reviewedSpot.HasValue || picker.InitialArea >= 0) picker.Cancel();
                    else ShowLoverTownMapAreas();
                    return;
                }
                PlayUiSoundEffect(0x0100031au);
                if (area < 0) ShowLoverTownMapMenu(); else ShowLoverTownMapAreas();
            }, reviewedSpot.HasValue ? (Action)(() =>
            {
                if (!OwnsMapPage()) return;
                PlayUiSoundEffect(0x0100031au);
                picker.Cancel();
            }) : null);
            if (picker?.ScriptMapMode.HasValue == true)
            {
                //3e9fe8 sets+69=1.58f708 suppresses the overview exit;
                //58f6e8 also suppresses region-back for mode5's fixed+6a.
                townMapView.transform.Find("Map Safe Controls/Town Map Back").gameObject
                    .SetActive(picker.ScriptMapMode != 5 && area >= 0);
            }
            townMapView.BlankClicked += () =>
            {
                if (!OwnsMapPage()) return;
                townMapLastClickedArea = -2; townMapSelection = null; townMapSelectedArea = area;
                townMapSpeechUi?.Collapse();
            };
            townMapView.LayoutChanged += RefreshTownMapMarkerPositions;
            townMapPresentation = townMapView.Presentation;
            townMapPresentation.SetUseHighDefinitionBackgrounds(gameSettings?.UseHighDefinitionBackgrounds ?? true);
            townMapPresentation.GestureStarted += () => townMapLastClickedArea = -2;
            try
            {
                townMapLayout ??= JsonConvert.DeserializeObject<TownMapLayout>(LovePlusResources.Load<TextAsset>("LovePlusDemo/TownMap/layout").text);
                Canvas.ForceUpdateCanvases();
                var surface = townMapView.Surface;
                // Original Home4d8588→70d52c selects season, never hour-of-day.
                var date = picker?.Time ?? persistentSession.StoryMode.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
                townMapPresentation.Load(area + 1, LovePlusFriendModeHomeRoomResolver.SeasonIndexForMonth(date.Month));
                var overviewOvercast = false;
                if (area < 0)
                {
                    if (picker?.ScriptMapMode.HasValue == true)
                        overviewOvercast = picker.ScriptMapWeather.Value != 0;
                    else if (picker?.Invitation != null)
                        overviewOvercast = (reviewedSpot.HasValue || picker.Invitation.IsMeeting) && picker.State.NativeWeather.weather != 0;
                    else
                    {
                        var lover = persistentSession.Progression.LoverMode;
                        var cal = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                            persistentSession.Progression.ProfileConfessionDate ?? lover.RelationshipStartedDate, lover.GirlId);
                        if (LovePlusLoverWeatherResolver.TryResolve(date, cal.ForcedSunny(date), out var ovWeather, out _))
                            overviewOvercast = ovWeather.Weather != 0;
                    }
                }
                townMapPresentation.ApplyAtmosphere(date, overviewOvercast);
                var map = townMapLayout.maps.Single(value => value.number == area + 1);
                var positions = map.groups.First(value => value.kind == 0).positions;
                if (area < 0)
                {
                    var areas = picker == null ? TownMapBrowsableAreas :
                        Enumerable.Range(0, positions.Length).Where(index => picker.HasArea(index) &&
                            (picker.Invitation?.IsMeeting != true || index != 5)).ToArray();
                    foreach (var index in areas)
                    {
                        var selected = index;
                        var button = CreateTownMapLabel(surface, loverTownMapText.Resolve(0x300, index + 2),
                            picker == null && loverTownMap.AreaHasNewPlaces(index), true,
                            () =>
                            {
                                if (!OwnsMapPage()) return;
                                PlayUiSoundEffect(0x0100031au);
                                SelectTownMapArea(selected);
                            });
                        button.name = "Town Map Area " + index;
                        if (picker?.AreaPin(index) is string marker)
                            LovePlusPromiseMarkers.MarkDestination(button, uiFont, marker);
                        townMapMarkers.Add(CreateTownMapMarker(button, positions[index]));
                    }
                    if (picker != null && !reviewedSpot.HasValue && areas.Length == 0)
                        LovePlusInformationDialog.Create(page.transform, uiFont, "No Outing Destinations", Vector2.zero)
                            .ShowMessage("当前时段没有可选择的地点。");
                }
                else
                {
                    foreach (var row in TownMapRows(area))
                    {
                        if (row.NativeIndex < 0 || row.NativeIndex >= positions.Length) throw new FormatException("地图地点坐标不完整。");
                        var selected = row;
                        int? cost = reviewedSpot.HasValue || picker?.HideCosts == true || picker?.Invitation?.IsSkip == true ? null : picker?.Prices[row.Spot];
                        var button = townMapView.CreateLabel(surface, loverTownMapText.Resolve(0x301, row.NameIndex),
                            picker == null && row.IsNew, false, () =>
                            {
                                if (!OwnsMapPage()) return;
                                PlayUiSoundEffect(0x0100031au);
                                SelectTownMapPlace(selected);
                            }, (int)row.LabelKind, cost);
                        button.name = (picker?.ScriptMapMode is 8 or 9 ? "Quest Map Choice " :
                            picker?.ScriptMapMode.HasValue == true ? "Date Map Choice " :
                            picker?.Invitation != null ? "Telephone Place " : picker != null ? "Lover Outing Choice " : "Town Map Marker ") + row.Spot;
                        if (picker?.MealSuggestions?.Contains(row.Spot) == true)
                            LovePlusPromiseMarkers.MarkRestaurant(button, uiFont);
                        else if (picker?.Pins != null && picker.Pins.TryGetValue(row.Spot, out var marker))
                            LovePlusPromiseMarkers.MarkDestination(button, uiFont, marker);
                        townMapMarkers.Add(CreateTownMapMarker(button, positions[row.NativeIndex], row));
                    }
                    foreach (var neighbour in LovePlusLoverTownMap.NeighbouringAreas(area))
                    {
                        if (picker?.ScriptMapMode == 5) continue;
                        var destination = neighbour.Destination;
                        if (picker != null && !picker.HasArea(destination)) continue;
                        var button = townMapView.CreateNeighbourLabel(surface, loverTownMapText.Resolve(0x300, destination + 2),
                            neighbour.Direction, () =>
                            {
                                if (!OwnsMapPage()) return;
                                PlayUiSoundEffect(0x0100031au);
                                ShowLoverTownMapViewport(destination);
                            });
                        townMapMarkers.Add(CreateTownMapMarker(button, new[] { neighbour.X, neighbour.Y, neighbour.Z }));
                    }
                    if (!reviewedSpot.HasValue)
                    {
                        townMapView.BuildRegionControls(townMapFilter, () => { if (OwnsMapPage()) ToggleTownMapPlaceList(); },
                            picker?.Invitation == null && picker?.ScriptMapMode.HasValue != true ? CycleTownMapFilter : (Action)null);
                        // 5893dc permits the otherwise hidden school/centre link only
                        // when mode7 has selectable places in both areas.
                        if (picker?.Invitation?.IsMeeting == true && picker.HasArea(0) && picker.HasArea(5) &&
                            (area == 0 || area == 5))
                        {
                            var destination = area == 0 ? 5 : 0;
                            townMapView.CreateAreaShortcut(loverTownMapText.Resolve(0x300, destination + 2),
                                destination, () => { if (OwnsMapPage()) ShowLoverTownMapViewport(destination); });
                        }
                    }
                }
                townMapPresentation.ViewChanged += RefreshTownMapMarkerPositions;
                if (area >= 0)
                {
                    var observedAt = picker?.Time ?? storyModeSession.LoverCurrentDay?.ObservedAt ?? DateTime.Now;
                    townMapPresentation.LoadMovingObjects(area, observedAt);
                    if (picker?.ScriptMapMode.HasValue == true)
                    {
                        townMapView.CreateRegionalWeather(observedAt, checked((int)picker.ScriptMapWeather.Value),
                            (int)picker.State.NativeWeather.wind);
                    }
                    else if (picker?.Invitation == null) LoadTownMapSpeech(observedAt);
                    else
                    {
                        // 3ea190 sets the ordinary selection map to clear weather.
                        var weather = picker.State.NativeWeather;
                        var useSceneWeather = reviewedSpot.HasValue || picker.Invitation.IsMeeting;
                        townMapView.CreateRegionalWeather(observedAt, useSceneWeather ? (int)weather.weather : 0,
                            useSceneWeather ? (int)weather.wind : 0);
                    }
                }
                RefreshTownMapMarkerPositions();
                if (reviewedSpot >= 0)
                    SelectTownMapPlace(townMapMarkers.Single(marker => marker.Row?.Spot == reviewedSpot.Value).Row);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                AddText("Error", loverTownMapRoot.transform, "地图无法显示：" + error.Message, 12, Color.white,
                    Vector2.zero, new Vector2(240, 120), TextAnchor.MiddleCenter).raycastTarget = false;
            }
        }

        private LovePlusLoverTownMap.Entry[] TownMapRows(int area) => loverTownMap.OpenArea(area)
            .Where(row => CurrentTownMapPicker == null || CurrentTownMapPicker.Prices.ContainsKey(row.Spot)).ToArray();

        private void SelectTownMapArea(int area)
        {
            if (CurrentTownMapPicker != null)
            {
                ShowLoverTownMapViewport(area);
                return;
            }
            townMapSelectedArea = area;
            if (townMapLastClickedArea == area && Time.unscaledTime - townMapLastClickTime < .5f)
            { townMapLastClickedArea = -2; ShowLoverTownMapViewport(area); return; }
            townMapLastClickedArea = area; townMapLastClickTime = Time.unscaledTime;
            ShowTownMapInformation();
        }

        private void RefreshTownMapMarkerPositions()
        {
            if (townMapPresentation == null || !townMapPresentation.IsReady) return;
            LayoutTownMapMarkers();
            if (CurrentTownMapPicker != null) return;
            foreach (var marker in townMapMarkers)
                if (marker.Rect.gameObject.activeSelf && marker.Row != null)
                    loverTownMap.ReadPresentedRow(marker.Row);
        }
        private void CloseTownMapDialog()
        {
            if (townMapOverlay != null) { townMapOverlay.SetActive(false); Destroy(townMapOverlay); townMapOverlay = null; }
        }
        private void ShowTownMapInformation()
        {
            var area = townMapSelection?.Area ?? townMapSelectedArea;
            if (area < 0) return;
            if (townMapSelection != null)
            {
                var row = townMapSelection;
                var picker = CurrentTownMapPicker;
                var date = picker?.Time ?? storyModeSession.LoverCurrentDay?.ObservedAt ?? DateTime.Now;
                var descriptions = LovePlusTownMapInfo.Texts(row.Spot, date).Select(id => loverTownMapText.Resolve(0x302, id));
                var invitation = picker?.Invitation;
                var hasDateDetails = invitation != null && !invitation.IsMeeting && !picker.ReviewedSpot.HasValue;
                townMapView.ShowPlaceInformation(loverTownMapText.Resolve(0x301, row.NameIndex),
                    hasDateDetails ? Array.Empty<string>() : descriptions.ToArray(),
                    row.HasHistory ? row.Level : (int?)null,
                    row.HasHistory ? LovePlusTownMapPresentationRules.ProgressPercent(picker?.State ?? persistentSession.ScenarioState, row.Spot) : 0,
                    invitation == null && picker?.ScriptMapMode.HasValue != true ? LovePlusTownMapPresentationRules.HomeAttributes(row.Spot) : null,
                    hasDateDetails ? LovePlusLoverAppointmentCatalog.Find(row.Spot).AbilityAxisAt(date) : -1,
                    hasDateDetails && invitation.MapPreviewHasSpecialMood(row.Spot));
                return;
            }
            var title = loverTownMapText.Resolve(0x300, area + 2);
            var names = TownMapRows(area).Select(row => loverTownMapText.Resolve(0x301, row.NameIndex)).ToArray();
            townMapView.ShowInformation(title, names);
        }

        private void SelectTownMapPlace(LovePlusLoverTownMap.Entry row)
        {
            var picker = CurrentTownMapPicker;
            if (picker != null && townMapSelection?.Spot == row.Spot)
            {
                if (!picker.ReviewedSpot.HasValue) ShowTownMapPickerConfirmation();
                return;
            }
            townMapSpeechUi?.Collapse();
            var marker = townMapMarkers.First(value => value.Row?.Spot == row.Spot);
            townMapSelection = row;
            townMapView.Highlight(marker.Rect.GetComponent<Button>());
            townMapPresentation.Focus(marker.Position);
            ShowTownMapInformation();
        }

        private void ToggleTownMapPlaceList()
        {
            PlayUiSoundEffect(0x0100031au);
            if (townMapView.HasPlaceList) { townMapView.ClosePlaceList(); return; }
            var page = loverTownMapRoot;
            var rows = TownMapRows(townMapSelectedArea);
            var suggestions = CurrentTownMapPicker?.MealSuggestions;
            var pins = CurrentTownMapPicker?.Pins;
            townMapView.ShowPlaceList(rows.Select(row => loverTownMapText.Resolve(0x301, row.NameIndex) +
                (suggestions?.Contains(row.Spot) == true ? " · 可看看" :
                    pins != null && pins.TryGetValue(row.Spot, out var pin) ? " · " + pin : "")).ToArray(), index =>
            {
                if (!ReferenceEquals(page, loverTownMapRoot) || !page.activeInHierarchy) return;
                PlayUiSoundEffect(0x0100031au);
                if (townMapSelection?.Spot != rows[index].Spot)
                    PlayUiSoundEffect(0x0100031au);
                SelectTownMapPlace(rows[index]);
            }, indices =>
            {
                if (!ReferenceEquals(page, loverTownMapRoot) || CurrentTownMapPicker != null) return;
                foreach (var index in indices) loverTownMap.ReadPresentedRow(rows[index]);
            });
        }
        private void CycleTownMapFilter()
        {
            PlayUiSoundEffect(0x0100031au);
            townMapFilter = (townMapFilter + 1) % 4;
            townMapView.SetSpeechFilter(townMapFilter);
            RefreshTownMapSpeech();
        }
        

    }
}
