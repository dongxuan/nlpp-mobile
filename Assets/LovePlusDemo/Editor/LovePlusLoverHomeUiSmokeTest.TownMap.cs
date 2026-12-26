using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusLoverHomeUiSmokeTest
    {
        private static bool testTownMap;
        private static bool testTownMapPartialHistory;
        private static int townMapStage;
        private static bool townMapLoadedAfterConfession;
        private static double townMapReadyAt;
        private static ScenarioGameState townMapExpected;
        private static string townMapProgression;
        private static byte[] townMapSavedBytes;
        private static readonly HashSet<int> townMapDisplayed = new HashSet<int>();

        public static void RunMapV12FromCommandLine() => RunTownMapFromCommandLine();
        public static void RunTownMapFromCommandLine()
        {
            Run(false); testTownMap = true; townMapStage = 0; townMapDisplayed.Clear();
            townMapLoadedAfterConfession = false; townMapReadyAt = 0;
        }
        public static void RunTownMapPartialHistoryFromCommandLine()
        {
            LovePlus.Scenario.Editor.LoverTownMapSmokeTest.RunFromCommandLine();
            RunTownMapFromCommandLine(); testTownMapPartialHistory = true;
        }
        private static void TickTownMapV12(LovePlusPersistentSession persistent)
        {
            if (UnityEditor.EditorApplication.timeSinceStartup < townMapReadyAt) return;
            if (stage >= 130) { TickTownMap(persistent); return; }
            var home = Get<GameObject>("loverHomeRoot");
            if (home == null || !home.activeInHierarchy)
            {
                if (AdvanceHomeEntryScenario()) return;
                if (!townMapLoadedAfterConfession && !Get<bool>("titleLoading") && Get<GameObject>("titleRoot").activeInHierarchy)
                {
                    townMapLoadedAfterConfession = true;
                    Call("StartOrContinueStory", true, true);
                }
                return;
            }
            var control = home.GetComponentsInChildren<LovePlusMyroomButtonAnimator>().Single(value => value.name == "Room Icon btn06");
            // The room entrance can span many Editor updates before input is enabled.
            townMapReadyAt = UnityEditor.EditorApplication.timeSinceStartup + .12;
            if (!ClickVersion12Native(control)) return;
            stage = 130;
            townMapReadyAt = UnityEditor.EditorApplication.timeSinceStartup + 1.2;
        }
        private static bool AdvanceHomeEntryScenario()
        {
            var runtime = Get<ScenarioRuntimeDriver>("scenarioDriver")?.Runtime;
            if (runtime == null) return false;
            Require(runtime.Status != ScenarioRuntimeStatus.Faulted, "Home entry scenario fault: " + runtime.Error);
            if (runtime.Status == ScenarioRuntimeStatus.Completed || runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue)
                Call("OnScenarioAdvance");
            else if (runtime.PendingTicket?.Kind == ScenarioTicketKind.Choice)
            {
                var button = Get<Canvas>("canvas").GetComponentsInChildren<Button>()
                    .FirstOrDefault(candidate => candidate.name == "Scenario Choice 1" && candidate.IsInteractable());
                if (button != null) TryClick(button);
            }
            return true;
        }
        private static void InitializeTownMapFixture(LovePlusPersistentSession persistent)
        {
            foreach (var spot in new[] { 1, 7 })
            {
                var index = LovePlusFriendSpotHistoryTable.SpotIndices[spot];
                persistent.ScenarioState.WriteNativeValue(0xa5f60100u + (uint)index,
                    LovePlusFriendSpotHistory.ReadRecord(persistent.ScenarioState, index) | 8u);
            }
            if (testTownMapPartialHistory)
            {
                var snapshot = persistent.ScenarioState.CaptureSnapshot();
                var missing = 0xa5f60100u + (uint)LovePlusFriendSpotHistoryTable.SpotIndices[7];
                snapshot.native_values = snapshot.native_values.Where(row => row.id != missing).ToArray();
                persistent.ScenarioState.RestoreSnapshot(snapshot);
            }
        }
        private static void VerifyTownMapCarHeadings(LovePlusTownMapPresentation map, Transform scene)
        {
            var actors = (System.Collections.IEnumerable)typeof(LovePlusTownMapPresentation)
                .GetField("movingObjects", Private).GetValue(map);
            foreach (var actor in actors)
            {
                var car = (LovePlusTownMapCarMotion)actor.GetType().GetField("Car").GetValue(actor);
                if (car == null) continue;
                var v = car.Velocity;
                var travel = new Vector3(v[0], v[1], -v[2]);
                if (travel.sqrMagnitude <= .001f) continue;
                var instance = (GameObject)actor.GetType().GetField("Object").GetValue(actor);
                // Test the model's nose (+X), including any child transform, against the route.
                var nose = instance.GetComponentInChildren<MeshFilter>().transform.right;
                Require(Vector3.Dot(nose, scene.TransformDirection(travel.normalized)) > .9999f,
                    "Town map car is moving sideways or backwards on segment " + car.Segment);
            }
        }
        internal static void VerifyTownMapRender(GameObject panel)
        {
            var map = panel.GetComponentInChildren<LovePlusTownMapPresentation>();
            Require(map != null && map.IsReady, "Original3D map did not initialize.");
            var camera = (Camera)typeof(LovePlusTownMapPresentation).GetField("cameraOwner", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(map);
            var scene = (GameObject)typeof(LovePlusTownMapPresentation).GetField("scene", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(map);
            Require(scene.GetComponentsInChildren<MeshFilter>().Sum(value => value.sharedMesh.vertexCount) > 100,
                "Map is not displaying original geometry.");
            VerifyTownMapCarHeadings(map, scene.transform);
            camera.Render();
            var target = camera.targetTexture; var old = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                Require(image.GetPixels32().Distinct().Take(16).Count() >= 16, "Map render is empty or a flat placeholder.");
            }
            finally { RenderTexture.active = old; UnityEngine.Object.DestroyImmediate(image); }
        }
        private static void VerifyPortraitMap(LovePlusTownMapView view)
        {
            var surface = view.Surface;
            Require(surface.rect.size == ((RectTransform)view.transform).rect.size &&
                surface.Find("Regional Weather Foreground") is RectTransform weather && weather.rect.size == surface.rect.size,
                "Regional map and weather must fill the entire page.");
            var map = view.Presentation;
            var camera = (Camera)typeof(LovePlusTownMapPresentation).GetField("cameraOwner", Private).GetValue(map);
            var original = camera.projectionMatrix;
            var canvas = surface.GetComponentInParent<Canvas>().rootCanvas;
            var ray = new RaycastResult { module = canvas.GetComponent<GraphicRaycaster>() };
            var middle = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, surface.position);
            var left = new PointerEventData(EventSystem.current) { pointerId = 0, position = middle - Vector2.right * 32 };
            var right = new PointerEventData(EventSystem.current) { pointerId = 1, position = middle + Vector2.right * 32 };
            left.pointerPressRaycast = right.pointerPressRaycast = ray;
            map.OnPointerDown(left);
            map.OnPointerDown(right);
            right.position += Vector2.right * 32;
            map.OnBeginDrag(right);
            map.OnDrag(right);
            var zoomed = camera.projectionMatrix;
            Require(Mathf.Abs(zoomed.m00 / original.m00 - 1.5f) < .001f && !map.CanActivate,
                "A pinch must change magnification without selecting a place.");
            map.OnPointerUp(right);
            map.OnEndDrag(right);
            left.position += new Vector2(25, 30);
            map.OnBeginDrag(left);
            map.OnDrag(left);
            map.OnPointerUp(left);
            map.OnEndDrag(left);
            Require(camera.projectionMatrix != zoomed && !map.CanActivate, "Drag after pinch lost its remaining pointer.");
            VerifyTownMapRender(view.gameObject);
            map.ResetFocus();
        }

        private static void TickTownMap(LovePlusPersistentSession persistent)
        {
            if (Get<LovePlusScreenTransition>("townMapTransition")?.IsRunning == true) return;
            if (townMapStage == 15)
            {
                if (Get<GameObject>("loverHomeRoot")?.activeInHierarchy != true) return;
                var folder = Path.Combine(output, "saves");
                Require(File.ReadAllBytes(Path.Combine(folder, persistent.SlotName + ".json")).SequenceEqual(townMapSavedBytes),
                    "Town map browsing wrote the slot before manual save.");
                Call("SaveFromUi");
                var saved = new LovePlusJsonSaveStore(folder).Load(persistent.SlotName);
                var reloaded = LovePlusSaveCodec.Restore(saved).ScenarioState;
                foreach (var index in LovePlusFriendSpotHistoryTable.SpotIndices.Where(index => index >= 0).Distinct())
                {
                    var expected = LovePlusFriendSpotHistory.TryReadRecord(townMapExpected, index, out var before);
                    var actual = LovePlusFriendSpotHistory.TryReadRecord(reloaded, index, out var after);
                    Require(expected == actual && (!expected || before == after), "Map history changed on save/reload at " + index);
                }
                Capture("town-map-home-return");
                Debug.Log("LOVEPLUS_TOWN_MAP_GRAPHICS_OK: full viewport, drag and pinch, actual double-click, 4 filters, place list and anchored information, voice UI; only visible NEW flags persisted.");
                if (testTownMapPartialHistory) Debug.Log("LOVEPLUS_TOWN_MAP_PARTIAL_GRAPHICS_OK: missing spot7 remains absent across browsing, save/reload and Home return.");
                Finish(); return;
            }
            var panel = Get<GameObject>("loverTownMapRoot");
            if (panel != null && LovePlusMenuSlide.IsPlaying(panel.transform)) return;
            var map = panel?.GetComponent<LovePlusTownMapView>();
            if (map != null && typeof(LovePlusTownMapView).GetField("filterChange", Private).GetValue(map) != null) return;
            Require(panel != null && panel.activeInHierarchy, "Town map is not visible.");
            foreach (var button in panel.GetComponentsInChildren<Button>())
                foreach (var prefix in new[] { "Town Map Marker ", "Town Map Place " })
                    if (button.name.StartsWith(prefix) && int.TryParse(button.name.Substring(prefix.Length), out var spot)) townMapDisplayed.Add(spot);
            bool ClickNamed(string name)
            {
                var button = panel.GetComponentsInChildren<Button>().SingleOrDefault(value => value.name == name);
                Require(button != null && button.IsInteractable(), "Missing map button: " + name);
                return TryClick(button);
            }
            switch (townMapStage)
            {
                case 0:
                    townMapSavedBytes = File.ReadAllBytes(Path.Combine(output, "saves", persistent.SlotName + ".json"));
                    townMapExpected = ScenarioGameState.FromSnapshot(persistent.ScenarioState.CaptureSnapshot());
                    townMapProgression = JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(persistent.Progression,
                        persistent.ScenarioState, 1, DateTimeOffset.UtcNow, persistent.StoryMode).progression);
                    Capture("town-map-menu");
                    if (!ClickNamed("Town Map Browse")) return;
                    break;
                case 1:
                    VerifyTownMapRender(panel); VerifyTownMapLabels(panel); Capture("town-map-original-overview");
                    if (!ClickNamed("Town Map Area 0") || !ClickNamed("Town Map Area 0")) return;
                    break;
                case 2:
                    Require(panel.name == "Town Map Region", "Double-click did not enter region.");
                    VerifyTownMapRender(panel); VerifyTownMapLabels(panel); Capture("town-map-original-region");
                    VerifyPortraitMap(map);
                    if (!ClickNamed("Town Map Filter")) return; //ALL=>NPC
                    break;
                case 3:
                    Require(Get<int>("townMapFilter") == 1, "NPC filter order differs.");
                    if (!ClickNamed("Town Map Filter")) return; //NPC=>OFF
                    break;
                case 4:
                    Require(Get<int>("townMapFilter") == 2 && !panel.GetComponentsInChildren<Button>().Any(value => value.name.StartsWith("Town Map NPC ")),
                        "OFF did not remove speech bubbles.");
                    Require(panel.GetComponentsInChildren<Button>().Any(value => value.name.StartsWith("Town Map Marker ")),
                        "OFF incorrectly removed locations.");
                    VerifyTownMapLabels(panel); Capture("town-map-filter-off");
                    if (!ClickNamed("Town Map Filter")) return;
                    break;
                case 5:
                    Require(Get<int>("townMapFilter") == 3 && panel.GetComponentsInChildren<Button>().Count(value => value.name.StartsWith("Town Map NPC ")) <= 1,
                        "AUTO must show at most one speech bubble.");
                    VerifyTownMapLabels(panel);
                    if (!ClickNamed("Town Map Filter")) return;
                    break;
                case 6:
                    if (!ClickNamed("Town Map List")) return;
                    break;
                case 7:
                    Capture("town-map-place-list");
                    if (!ClickNamed("Town Map Place List Overlay")) return;
                    break;
                case 8:
                    if (!ClickNamed("Town Map List")) return;
                    break;
                case 9:
                    if (!ClickNamed("Town Map Place Row 0")) return;
                    break;
                case 10:
                    var mapView = panel.GetComponent<LovePlusTownMapView>();
                    Require(!mapView.HasPlaceList && mapView.HasInformation, "List selection did not open its information card.");
                    Require(panel.GetComponentsInChildren<Text>().Any(value => value.name == "Information Title" &&
                        !string.IsNullOrWhiteSpace(value.text)), "Place information has no title.");
                    Capture("town-map-information");
                    if (!ClickNamed("Town Map Back")) return;
                    break;
                case 11:
                    if (!ClickNamed("Town Map Back")) return;
                    break;
                case 12:
                    if (!ClickNamed("Town Map Voice")) return;
                    break;
                case 13:
                    Require(panel.GetComponentInChildren<InputField>() != null, "City voice UI missing message field.");
                    Capture("town-map-city-voice");
                    if (!ClickNamed("Town Voice Back")) return;
                    break;
                default:
                    foreach (var spot in townMapDisplayed)
                        if (LovePlusFriendSpotHistory.TryReadRecord(townMapExpected, LovePlusFriendSpotHistoryTable.SpotIndices[spot], out _))
                            LovePlusFriendSpotHistory.ClearNewMarker(townMapExpected, spot);
                    Require(JsonConvert.SerializeObject(townMapExpected.CaptureSnapshot()) == JsonConvert.SerializeObject(persistent.ScenarioState.CaptureSnapshot()),
                        "Map browsing changed state beyond displayed NEW flags.");
                    Require(townMapProgression == JsonConvert.SerializeObject(LovePlusSaveCodec.Capture(persistent.Progression,
                        persistent.ScenarioState, 1, DateTimeOffset.UtcNow, persistent.StoryMode).progression), "Map changed progression or appointments.");
                    if (!ClickNamed("Town Map Back")) return;
                    break;
            }
            townMapStage++;
            townMapReadyAt = UnityEditor.EditorApplication.timeSinceStartup + .35;
        }
    }
}
