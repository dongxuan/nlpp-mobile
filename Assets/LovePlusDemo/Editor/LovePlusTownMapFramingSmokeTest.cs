using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using LovePlus.Content;
using Newtonsoft.Json;
using UnityEngine;
using MapView = LovePlus.Demo.LovePlusTownMapPresentation;

namespace LovePlus.Demo.Editor
{
    // Synthetic data only. No installed content or graphics device is required.
    public static class LovePlusTownMapFramingSmokeTest
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type Map = typeof(LovePlusTownMapPresentation);

        public static void RunFromCommandLine()
        {
            var a = new Vector3(-2600, 0, -3000);
            var b = new Vector3(2600, 0, -3000);
            var c = new Vector3(2600, 20, 3000);
            var d = new Vector3(-2600, 40, 3000);
            var e = new Vector3(0, 15, -1300);
            var f = new Vector3(0, 30, 1800);
            var surfaces = new[]
            {
                new[] { a, b, c, c, d, a },
                new[] { c, b, a, e, f, b, e, e, f, a + Vector3.up * .000001f, b, c }
            };
            var parts = surfaces.Select(vertices => new MapView.Part { positions = vertices }).ToArray();
            var topology = Task.Run(() => new MapView.RegionTopology(parts)).GetAwaiter().GetResult();
            if (topology.Points.Length != 7 || topology.Edges.Length != 10)
                throw new InvalidOperationException("Inexact vertex or edge merge.");
            CompareOutlines(topology, surfaces);
            CompareFraming(topology, parts);
            CheckPreparation();
            Debug.Log("LOVEPLUS_TOWN_MAP_FRAMING_OK");
        }

        private static void CheckPreparation()
        {
            var root = Path.Combine(Path.GetTempPath(), "loveplus-map-" + Guid.NewGuid().ToString("N"));
            var previousRoot = Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
            var settings = JsonConvert.DefaultSettings;
            if (LovePlusResources.MountedRoot != null)
                throw new InvalidOperationException("Run the synthetic map test in a fresh editor.");
            void Write(int map, int season, string json)
            {
                var path = Path.Combine(root, "extra", "LovePlusDemo", "TownMap", $"map_{map:00}_{season:00}");
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, "geometry.json"), json);
            }
            void Drain(System.Collections.IEnumerator routine)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (routine.MoveNext())
                {
                    if (timer.Elapsed.TotalSeconds > 15) throw new TimeoutException("Map preparation timed out.");
                    System.Threading.Thread.Sleep(1);
                }
            }
            const string valid = "{\"meshes\":[{\"vertices\":[[1,2,3],[4,5,6],[7,8,9]],\"uv\":[[0,0],[1,0],[0,1]]}]}";
            var replacement = valid.Replace("[1,2,3]", "[1,2,30]");
            try
            {
                JsonConvert.DefaultSettings = null;
                Write(0, 0, "{\"meshes\":[{\"vertices\":[[0,0,0],[1,0,0],[1,0,1],[1,0,1],[0,0,1],[0,0,0]]," +
                    "\"uv\":[[0,0],[1,0],[1,1],[1,1],[0,1],[0,0]]}]}");
                Write(1, 0, valid);
                Write(1, 1, replacement);
                Write(2, 0, "{");
                Drain(LovePlusResources.Mount(root));
                var prepared = new MapView.PreparedMaps(0);
                prepared.Prioritize(1);
                Drain(prepared.Warm());

                // Change the synthetic files to distinguish a prewarmed hit from
                // a fallback. The failed page should be read again on demand.
                Write(1, 0, replacement);
                Write(2, 0, valid);
                var overview = MapView.ResolveGeometry(0, 0, prepared);
                if (overview.topology != null || overview.meshes[0].vertices?[2][2] != 1 ||
                    overview.meshes[0].uv?[2][1] != 1 || overview.meshes[0].positions[2].z != -1)
                    throw new InvalidOperationException("Lost source coordinates for overview UV mapping.");
                var a = MapView.ResolveGeometry(1, 0, prepared);
                var part = a.meshes.Single();
                if (!ReferenceEquals(a, MapView.ResolveGeometry(1, 0, prepared)) || a.topology.Points.Length != 3 ||
                    !part.positions[0].Equals(new Vector3(1, 2, -3)) || !part.coordinates[2].Equals(Vector2.up) ||
                    !part.triangles.SequenceEqual(new[] { 2, 1, 0 }))
                    throw new InvalidOperationException("Prepared geometry was lost or converted incorrectly.");
                var b = MapView.ResolveGeometry(2, 0, prepared);
                if (!ReferenceEquals(b, MapView.ResolveGeometry(2, 0, prepared)) ||
                    MapView.ResolveGeometry(1, 1, prepared).meshes[0].positions[0].z != -30)
                    throw new InvalidOperationException("Failed page or season mismatch did not fall back.");
                JsonConvert.DefaultSettings = () => new JsonSerializerSettings();
                if (MapView.ResolveGeometry(1, 0, prepared).meshes[0].positions[0].z != -30)
                    throw new InvalidOperationException("Custom JSON settings must bypass the cache.");
                JsonConvert.DefaultSettings = null;

                LovePlusResources.UnmountForTests();
                Drain(LovePlusResources.Mount(root));
                if (prepared.Current(0) || MapView.ResolveGeometry(1, 0, prepared).meshes[0].positions[0].z != -30)
                    throw new InvalidOperationException("Same-root remount reused stale geometry.");
            }
            finally
            {
                JsonConvert.DefaultSettings = settings;
                LovePlusResources.UnmountForTests();
                Environment.SetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT", previousRoot);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static object Read(object owner, string name) =>
            owner.GetType().GetField(name, Instance | BindingFlags.Public).GetValue(owner);

        private static void CompareOutlines(object topology, Vector3[][] surfaces)
        {
            var type = Map.GetNestedType("TerrainOutline", BindingFlags.NonPublic);
            var outline = Activator.CreateInstance(type, new[] { topology });
            var measure = type.GetMethod("Measure");
            var rotation = Quaternion.Inverse(Quaternion.Euler(69, 0, 0));
            for (var step = 0; step <= 10; step++)
            {
                var position = new Vector3(step * 4, 3200, -1350 + step * 90);
                measure.Invoke(outline, new object[] { rotation, position });
                var bottom = Enumerable.Repeat(float.PositiveInfinity, 801).ToArray();
                var top = Enumerable.Repeat(float.NegativeInfinity, 801).ToArray();
                // Original triangle soup sampler. Include reversed shared edges,
                // vertical edges, repeated triangles and a degenerate triangle.
                Vector2 Project(Vector3 vertex)
                {
                    var p = rotation * (vertex - position);
                    return new Vector2(p.x, p.y) / p.z;
                }
                void Edge(Vector2 a, Vector2 b)
                {
                    if (a.x > b.x) (a, b) = (b, a);
                    const float pitch = .0015f;
                    var first = Mathf.Max(0, 400 + Mathf.CeilToInt(a.x / pitch));
                    var last = Mathf.Min(800, 400 + Mathf.FloorToInt(b.x / pitch));
                    if (last < first || b.x <= a.x) return;
                    var slope = (b.y - a.y) / (b.x - a.x);
                    for (var i = first; i <= last; i++)
                    {
                        var y = a.y + ((i - 400) * pitch - a.x) * slope;
                        bottom[i] = Mathf.Min(bottom[i], y);
                        top[i] = Mathf.Max(top[i], y);
                    }
                }
                foreach (var vertices in surfaces)
                    for (var i = 0; i < vertices.Length; i += 3)
                    {
                        var a = Project(vertices[i]);
                        var b = Project(vertices[i + 1]);
                        var c = Project(vertices[i + 2]);
                        Edge(a, b); Edge(b, c); Edge(c, a);
                    }
                if (!bottom.SequenceEqual((float[])Read(outline, "bottom")) || !top.SequenceEqual((float[])Read(outline, "top")))
                    throw new InvalidOperationException($"Projected terrain outline differs at step {step}.");
            }
        }

        private static void CompareFraming(MapView.RegionTopology topology, MapView.Part[] parts)
        {
            var root = new GameObject("Town map framing test", typeof(RectTransform));
            root.SetActive(false);
            try
            {
                var map = root.AddComponent<LovePlusTownMapPresentation>();
                var camera = root.AddComponent<Camera>();
                camera.transform.localRotation = Quaternion.Euler(69, 0, 0);
                camera.fieldOfView = 46.5f;
                camera.nearClipPlane = 100;
                camera.farClipPlane = 20000;
                void Set(string name, object value) => Map.GetField(name, Instance).SetValue(map, value);
                Set("cameraOwner", camera);
                Set("mapBounds", new Bounds(Vector3.zero, new Vector3(5200, 80, 6000)));
                var fit = Map.GetMethod("SetFitLimits", Instance);
                object[] Run(MapView.RegionTopology region)
                {
                    Set("topology", region);
                    camera.transform.localPosition = Vector3.zero;
                    camera.ResetProjectionMatrix();
                    fit.Invoke(map, null);
                    return new object[] { camera.transform.localPosition, camera.projectionMatrix,
                        Read(map, "travel"), Read(map, "home"), Read(map, "homeHeight"), Read(map, "centre") };
                }
                var anchors = new[] { new Vector3(-1150, 0, 0), new Vector3(950, 25, 1250) };
                Set("landmarks", anchors);
                object previous = null;
                void Check()
                {
                    var expected = Run(new MapView.RegionTopology(parts));
                    var first = Run(topology);
                    var cached = topology.LastFit;
                    if (cached == null || ReferenceEquals(previous, cached) || !expected.SequenceEqual(first) ||
                        !expected.SequenceEqual(Run(topology)) || !ReferenceEquals(cached, topology.LastFit))
                        throw new InvalidOperationException("Regional fit changed or cache identity was incorrect.");
                    previous = cached;
                }
                for (var area = 0; area < 7; area++)
                {
                    Set("loadedAreaIndex", area);
                    foreach (var aspect in new[] { 1080f / 2460, 9f / 16, 1f, 16f / 9 })
                    {
                        camera.aspect = aspect;
                        Check();
                    }
                }
                anchors[0].x += 15;
                Check();
                camera.transform.localRotation = Quaternion.Euler(68, 0, 0);
                Check();
                Set("landmarks", Array.Empty<Vector3>());
                Check();
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
