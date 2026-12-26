using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Content;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusTownMapPresentation
    {
        [Serializable] private sealed class Route { public int kind; public float[][] positions; public int[] metadata; }
        [Serializable] private sealed class CarStart { public int route, segment; public float[] position, velocity, acceleration; }
        [Serializable] private sealed class RouteMap { public int area; public Route[] groups; public CarStart[] starts; }
        [Serializable] private sealed class MovingCatalog { public RouteMap[] routes; }
        [Serializable] private sealed class MovingRules { public float[] crowdTimeFactors, carTimeFactors; public int[][] crowdCounts, carCounts; }
        private sealed class MovingObject
        {
            public GameObject Object;
            public Route Route;
            public int Segment, Direction = 1;
            public Vector3 Velocity;
            public float Alpha = 1;
            public bool FadingIn;
            public Renderer[] Renderers;
            public LovePlusTownMapCarMotion Car;
        }
        private readonly List<MovingObject> movingObjects = new List<MovingObject>();
        // marker_car's windshield and front bumper face local +X. LookRotation aims +Z.
        private static readonly Quaternion CarMeshToForward = Quaternion.FromToRotation(Vector3.right, Vector3.forward);
        private ScenarioGameState presentationRandom;
        private float motionTime;
        private MaterialPropertyBlock objectProperties;

        public void LoadMovingObjects(int area, DateTime date)
        {
            objectProperties ??= new MaterialPropertyBlock();
            var source = LovePlusResources.Load<TextAsset>("LovePlusDemo/TownMap/motion");
            if (source == null) throw new InvalidOperationException("地图动态资源尚未同步。");
            var map = JsonConvert.DeserializeObject<MovingCatalog>(source.text).routes.Single(value => value.area == area);
            var rules = JsonConvert.DeserializeObject<MovingRules>(LovePlusResources.Load<TextAsset>("LovePlusDemo/UI/TownMap/presentation").text);
            var band = new[] { 5, 8, 12, 15, 18, 21 }.Count(hour => date.Hour >= hour);
            var cars = map.groups.Where(value => value.kind == 1 && value.positions.Length > 1).ToArray();
            var people = map.groups.Where(value => value.kind == 3 && value.positions.Length > 1).ToArray();
            presentationRandom = new ScenarioGameState(); presentationRandom.BindRandomStream(ScenarioRandomStream.FromLocalClock(date));
            GameObject Template(string name)
            {
                var result = new GameObject("Original " + name); result.transform.SetParent(scene.transform, false); result.layer = 31;
                var path = "LovePlusDemo/TownMap/Objects/" + name + "/";
                var data = JsonConvert.DeserializeObject<Geometry>(LovePlusResources.Load<TextAsset>(path + "geometry").text);
                foreach (var part in data.meshes) CreateMapSurface(part, path, result.transform, true, out _);
                result.SetActive(false); return result;
            }
            var car = Template("marker_car"); var man = Template("marker_man"); var woman = Template("marker_woman");
            var carCount = Mathf.Min(map.starts.Length, (int)(rules.carCounts[area][2] * rules.carTimeFactors[band]));
            var peopleCount = Mathf.Min(people.Length * 2, (int)(rules.crowdCounts[area][2] * rules.crowdTimeFactors[band]));
            //5905c4 swaps route/phase identities five times using a map-local RNG.
            for (var index = 0; index < 5 && map.starts.Length >= 20; index++)
            {
                var a = (int)presentationRandom.NextRandom(10); var b = 10 + (int)presentationRandom.NextRandom(10);
                var temporary = map.starts[a]; map.starts[a] = map.starts[b]; map.starts[b] = temporary;
            }
            MovingObject Add(GameObject template, Route route)
            {
                var instance = Instantiate(template, scene.transform); instance.SetActive(true);
                // Keep small moving markers legible at the full-district scale.
                instance.transform.localScale = Vector3.one * (template == car ? 1.62f : 1.86f);
                var value = new MovingObject { Object = instance, Route = route, Renderers = instance.GetComponentsInChildren<Renderer>() };
                movingObjects.Add(value); return value;
            }
            for (var index = 0; index < carCount; index++)
            {
                var start = map.starts[index]; var route = cars[start.route]; var value = Add(car, route);
                value.Car = new LovePlusTownMapCarMotion(route.positions, route.metadata, start.segment, start.position, start.velocity, start.acceleration);
                ApplyCarPose(value);
                var texturePath = "LovePlusDemo/TownMap/Objects/marker_car/Textures__marker_car_t0" + (index % 5 + 1);
                var texture = LovePlusResources.Load<Texture2D>(texturePath);
                if (texture == null) throw new InvalidOperationException("地图贴图未以二维纹理导入：" + texturePath);
                objectProperties.Clear(); objectProperties.SetTexture("_MainTex", texture);
                foreach (var renderer in value.Renderers) renderer.SetPropertyBlock(objectProperties);
                SetObjectAlpha(value, 0);
            }
            for (var index = 0; index < peopleCount; index++)
            {
                var value = Add(index % 2 == 0 ? man : woman, people[index / 2]);
                value.Direction = index % 2 == 0 ? 1 : -1;
                var points = value.Route.positions;
                value.Segment = points.Length == 2 ? (value.Direction > 0 ? 0 : 1) : 1 + (int)presentationRandom.NextRandom((uint)(points.Length - 2));
                var fraction = (1 + presentationRandom.NextRandom(9)) * .1f;
                value.Object.transform.localPosition = Vector3.Lerp(Point(points[value.Segment]), Point(points[value.Segment + value.Direction]), fraction);
                TurnPerson(value);
                SetObjectAlpha(value, value.Alpha);
            }
            RefreshMaterials();
        }

        private static Vector3 Point(float[] value) => new Vector3(value[0], value[1], -value[2]);
        private static void ApplyCarPose(MovingObject value)
        {
            var root = value.Object.transform;
            root.localPosition = Point(value.Car.Position);
            var travel = Point(value.Car.Velocity);
            if (travel.sqrMagnitude > .001f)
                root.localRotation = Quaternion.LookRotation(travel) * CarMeshToForward;
        }

        private void TurnPerson(MovingObject value)
        {
            var next = value.Segment + value.Direction;
            var forward = (Point(value.Route.positions[next]) - value.Object.transform.localPosition).normalized;
            value.Velocity = forward * (1 + presentationRandom.NextRandom(4));
            if (forward.sqrMagnitude > .001f) value.Object.transform.localRotation = Quaternion.LookRotation(forward);
        }
        private void SetObjectAlpha(MovingObject value, float alpha)
        {
            if (value.Renderers == null) return;
            objectProperties ??= new MaterialPropertyBlock();
            var tint = new Color(atmosphereTint.r, atmosphereTint.g, atmosphereTint.b, alpha);
            foreach (var renderer in value.Renderers)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(objectProperties);
                objectProperties.SetColor("_Tint", tint);
                renderer.SetPropertyBlock(objectProperties);
            }
        }
        private void RefreshMovingObjectTints()
        {
            foreach (var value in movingObjects)
                SetObjectAlpha(value, value.Car != null ? value.Car.Alpha : value.Alpha);
        }
        private void Update()
        {
            if (movingObjects.Count == 0) return;
            motionTime += Time.unscaledDeltaTime;
            while (motionTime >= 1f / 60)
            {
                motionTime -= 1f / 60;
                foreach (var value in movingObjects) TickMovingObject(value);
            }
        }
        private void TickMovingObject(MovingObject value)
        {
            if (value.Car != null)
            {
                if (value.Car.Tick()) value.Car.Restart();
                ApplyCarPose(value);
                SetObjectAlpha(value, value.Car.Alpha); return;
            }
            var route = value.Route;
            value.Object.transform.localPosition += value.Velocity;
            if (value.FadingIn) { value.Alpha = Mathf.Min(1, value.Alpha + 1f / 30); value.FadingIn = value.Alpha < 1; }
            else if (value.Direction > 0 ? value.Segment >= route.positions.Length - 2 : value.Segment < 2)
                value.Alpha = Mathf.Max(0, value.Alpha - 1f / 30);
            SetObjectAlpha(value, value.Alpha);
            var next = value.Segment + value.Direction;
            if (Vector3.SqrMagnitude(value.Object.transform.localPosition - Point(route.positions[value.Segment])) <
                Vector3.SqrMagnitude(Point(route.positions[next]) - Point(route.positions[value.Segment]))) return;
            value.Segment = next;
            if (next == 0 || next == route.positions.Length - 1)
            {
                value.Segment = value.Direction > 0 ? 0 : route.positions.Length - 1;
                value.Object.transform.localPosition = Point(route.positions[value.Segment]); value.Alpha = 0; value.FadingIn = true;
            }
            TurnPerson(value);
        }
    }
}
