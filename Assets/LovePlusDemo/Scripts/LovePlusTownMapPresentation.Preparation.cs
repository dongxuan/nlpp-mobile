using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using LovePlus.Content;
using Newtonsoft.Json;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusTownMapPresentation
    {
        private static string MapPath(int map, int variant) =>
            "LovePlusDemo/TownMap/map_" + map.ToString("00") + "_" + variant.ToString("00") + "/";

        // Share only managed geometry. Meshes, materials, gestures and moving
        // objects still belong to a single presentation on the main thread.
        private static void PrepareSurface(Part part, bool overview = false)
        {
            var count = part.vertices.Length;
            var vertices = new Vector3[count];
            var uv = new Vector2[count];
            var indices = new int[count];
            for (var i = 0; i < count; i++)
            {
                vertices[i] = Point(part.vertices[i]);
                uv[i] = new Vector2(part.uv[i][0], part.uv[i][1]);
                indices[i] = i - i % 3 + (2 - i % 3);
            }
            part.positions = vertices;
            part.coordinates = uv;
            part.triangles = indices;
            // OverviewUv still needs the original plate in source coordinates.
            if (!overview || count != 6 || part.uv.Length != 6)
            {
                part.vertices = null;
                part.uv = null;
            }
        }

        private static Geometry Decode(string json, int map, bool worker = false)
        {
            Geometry data;
            if (worker)
            {
                // Never invoke a custom settings provider installed after dispatch.
                using var input = new StringReader(json);
                using var reader = new JsonTextReader(input);
                var serializer = new JsonSerializer { CheckAdditionalContent = true };
                data = serializer.Deserialize<Geometry>(reader);
            }
            else data = JsonConvert.DeserializeObject<Geometry>(json);
            foreach (var part in data.meshes) PrepareSurface(part, map == 0);
            if (map != 0) data.topology = new RegionTopology(data.meshes);
            return data;
        }

        internal static Geometry ResolveGeometry(int map, int variant, PreparedMaps prepared)
        {
            if (prepared != null && prepared.Current(variant) && (uint)map <= NativeAreaCameras.Length)
                return prepared.Resolve(map);
            return Decode(LoadGeometryAsset(map, variant).text, map);
        }

        private static TextAsset LoadGeometryAsset(int map, int variant)
        {
            var source = LovePlusResources.Load<TextAsset>(MapPath(map, variant) + "geometry");
            if (source == null) throw new InvalidOperationException("地图资源尚未同步。");
            return source;
        }

        // One season per owner, including the overview. Only the main thread
        // publishes work. A late task cannot write to a new season or mount.
        internal sealed class PreparedMaps
        {
            private readonly int generation = LovePlusResources.MountGeneration;
            private readonly int season;
            private readonly Geometry[] pages = new Geometry[NativeAreaCameras.Length + 1];
            private readonly TextAsset[] sources = new TextAsset[NativeAreaCameras.Length + 1];
            private readonly bool[] attempted = new bool[NativeAreaCameras.Length + 1];
            private int preferred;

            internal PreparedMaps(int season) => this.season = season;

            internal bool Current(int variant) => season == variant &&
                generation == LovePlusResources.MountGeneration && JsonConvert.DefaultSettings == null;

            internal void Prioritize(int map) => preferred = map;

            private int Next()
            {
                if ((uint)preferred < pages.Length && !attempted[preferred]) return preferred;
                for (var i = 0; i < pages.Length; i++)
                    if (!attempted[i]) return i;
                return -1;
            }

            internal IEnumerator Warm()
            {
                // Yield before resolving the first path during scene changes.
                yield return null;
                while (Current(season))
                {
                    int map = Next();
                    if (map < 0) yield break;
                    attempted[map] = true;
                    var path = MapPath(map, season) + "geometry";
                    if (!LovePlusResources.TryCaptureDirectTextReader(path, out var read)) continue;

                    // At most one transient JSON document per owner. Never wait
                    // for a pending task on the foreground load path.
                    var work = Task.Run(() =>
                    {
                        try
                        {
                            var text = read();
                            return string.IsNullOrEmpty(text) ? null : Decode(text, map, worker: true);
                        }
                        catch (Exception)
                        {
                            // A real request still uses Load and its error reporting.
                            return null;
                        }
                    });
                    while (!work.IsCompleted) yield return null;
                    if (!Current(season)) yield break;
                    if (work.Status == TaskStatus.RanToCompletion && work.Result != null)
                    {
                        // Keep a foreground winner and its fit, even after the
                        // corresponding TextAsset is evicted from the store.
                        pages[map] ??= work.Result;
                        sources[map] = null;
                    }
                    yield return null;
                }
            }

            internal Geometry Resolve(int map)
            {
                var data = pages[map];
                var source = sources[map];
                if (data != null && ReferenceEquals(source, null)) return data;
                // Bundle and editor fallbacks must also match the live asset identity.
                var asset = LoadGeometryAsset(map, season);
                if (data != null && ReferenceEquals(source, asset)) return data;
                data = Decode(asset.text, map);
                attempted[map] = true;
                sources[map] = asset;
                pages[map] = data;
                return data;
            }
        }
    }
}
