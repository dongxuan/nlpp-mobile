using System.Collections.Generic;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusTownMapPresentation
    {
        // Work on the camera plane at unit depth. A crop changes the projection, not
        // the camera pose, so a finger stays on the same rooftop at every elevation.
        private readonly List<Vector3[]> terrain = new List<Vector3[]>();
        private Vector3[] landmarks;
        private Rect travel;
        private Vector2 home, centre;
        private float homeHeight, halfHeight;
        private const float MaxZoom = 3.25f;

        private void FitRegion(NativeAreaCameraSpec spec)
        {
            ComputeRegionalDistanceLimits(spec, out var radius);
            radius = Mathf.Max(800f, radius);
            var targetPoint = new Vector3((spec.PanMinX + spec.PanMaxX) * .25f, 0,
                -(spec.ZOutMin + spec.ZOutMax) * .5f);
            var origin = ClampRegionalTarget(targetPoint, radius, spec) - cameraOwner.transform.forward * radius;
            var rotation = Quaternion.Inverse(cameraOwner.transform.localRotation);
            var aspect = cameraOwner.aspect;
            var native = Mathf.Tan(RegionalVerticalFovDegrees * .5f * Mathf.Deg2Rad);
            var outline = new TerrainOutline();
            var bestMargin = float.NegativeInfinity;

            // Long screens may need to move the viewpoint north before widening
            // the frustum. Use all fixed anchors, independent of unlocks and filters.
            for (var step = 0; step <= 10; step++)
            {
                var position = origin + Vector3.forward * (step * .025f * radius);
                var lower = Vector2.positiveInfinity;
                var upper = Vector2.negativeInfinity;
                foreach (var point in landmarks)
                {
                    var uv = ProjectSlope(rotation * (point - position));
                    lower = Vector2.Min(lower, uv);
                    upper = Vector2.Max(upper, uv);
                }
                if (landmarks.Length == 0) lower = upper = Vector2.zero;
                var span = (upper - lower) * .5f;
                var x = (lower.x + upper.x) * .5f;
                var desired = Mathf.Max(native * 1.03f, Mathf.Max(span.x / (aspect * .976f), span.y / .90f));
                outline.Measure(terrain, rotation, position);
                var rect = outline.Interior(x, desired * aspect);
                var width = Mathf.Min(x - rect.xMin, rect.xMax - x);
                var h = Mathf.Min(desired, Mathf.Min(rect.height * .5f, width / aspect));
                if (h <= 0) continue;
                var y = Mathf.Clamp(Mathf.Max(upper.y - .90f * h, Mathf.Min(0, lower.y + .87f * h)),
                    rect.yMin + h, rect.yMax - h);
                var margin = .5f - Mathf.Max(span.x / aspect, Mathf.Max(upper.y - y, y - lower.y)) / (2 * h);
                if (margin <= bestMargin) continue;
                bestMargin = margin;
                cameraOwner.transform.localPosition = position;
                travel = rect;
                home = new Vector2(x, y);
                homeHeight = h;
                if (margin >= .011f) break;
            }
            if (bestMargin == float.NegativeInfinity)
                throw new System.InvalidOperationException("地图缺少连续的地面。");
            SetCrop(home, homeHeight);
        }

        private static Vector2 ProjectSlope(Vector3 local) => new Vector2(local.x, local.y) / local.z;

        private void SetCrop(Vector2 point, float height)
        {
            halfHeight = Mathf.Clamp(height, homeHeight / MaxZoom, homeHeight);
            var halfWidth = halfHeight * cameraOwner.aspect;
            centre = new Vector2(Mathf.Clamp(point.x, travel.xMin + halfWidth, travel.xMax - halfWidth),
                Mathf.Clamp(point.y, travel.yMin + halfHeight, travel.yMax - halfHeight));
            var near = cameraOwner.nearClipPlane;
            cameraOwner.projectionMatrix = Matrix4x4.Frustum((centre.x - halfWidth) * near, (centre.x + halfWidth) * near,
                (centre.y - halfHeight) * near, (centre.y + halfHeight) * near, near, cameraOwner.farClipPlane);
        }

        // The static district meshes have continuous ground but irregular outer edges.
        // Sample their projected triangle edges only on load/resize. A single inscribed
        // rectangle keeps the entire focus animation and every pan free of clear pixels.
        private sealed class TerrainOutline
        {
            private const int Middle = 400;
            private const float Pitch = .0015f;
            private const float Inset = .006f;
            // Roof overhangs can project beyond the ground along a vertical edge.
            private const int SideInset = 8;
            private readonly float[] bottom = new float[Middle * 2 + 1];
            private readonly float[] top = new float[Middle * 2 + 1];

            public void Measure(List<Vector3[]> surfaces, Quaternion rotation, Vector3 position)
            {
                for (var i = 0; i < top.Length; i++)
                {
                    top[i] = float.NegativeInfinity;
                    bottom[i] = float.PositiveInfinity;
                }
                foreach (var vertices in surfaces)
                {
                    for (var i = 0; i + 2 < vertices.Length; i += 3)
                    {
                        var a = ProjectSlope(rotation * (vertices[i] - position));
                        var b = ProjectSlope(rotation * (vertices[i + 1] - position));
                        var c = ProjectSlope(rotation * (vertices[i + 2] - position));
                        Edge(a, b); Edge(b, c); Edge(c, a);
                    }
                }
            }

            private void Edge(Vector2 a, Vector2 b)
            {
                if (a.x > b.x) (a, b) = (b, a);
                var first = Mathf.Max(0, Middle + Mathf.CeilToInt(a.x / Pitch));
                var last = Mathf.Min(top.Length - 1, Middle + Mathf.FloorToInt(b.x / Pitch));
                if (last < first || b.x <= a.x) return;
                var slope = (b.y - a.y) / (b.x - a.x);
                for (var i = first; i <= last; i++)
                {
                    var y = a.y + ((i - Middle) * Pitch - a.x) * slope;
                    bottom[i] = Mathf.Min(bottom[i], y);
                    top[i] = Mathf.Max(top[i], y);
                }
            }

            public Rect Interior(float x, float halfWidth)
            {
                var mid = Middle + Mathf.RoundToInt(x / Pitch);
                var limit = Mathf.Min(mid, top.Length - 1 - mid);
                var low = float.NegativeInfinity;
                var high = float.PositiveInfinity;
                var extent = 0;
                for (var i = 0; i <= limit; i++)
                {
                    var nextLow = Mathf.Max(low, Mathf.Max(bottom[mid - i], bottom[mid + i]) + Inset);
                    var nextHigh = Mathf.Min(high, Mathf.Min(top[mid - i], top[mid + i]) - Inset);
                    if (nextHigh - nextLow < .5f) break;
                    low = nextLow; high = nextHigh;
                    extent = i;
                    if ((extent - SideInset) * Pitch >= halfWidth) break;
                }
                if (extent <= SideInset) return default;
                var left = mid - extent;
                var right = mid + extent;
                bool Covers(int i) => bottom[i] + Inset <= low && top[i] - Inset >= high;
                while (left > 0 && Covers(left - 1)) left--;
                while (right + 1 < top.Length && Covers(right + 1)) right++;
                return Rect.MinMaxRect(x - (mid - left - SideInset) * Pitch, low,
                    x + (right - mid - SideInset) * Pitch, high);
            }
        }
    }
}
