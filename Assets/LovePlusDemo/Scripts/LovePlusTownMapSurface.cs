using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    // Reveal the native animated sky behind the street without moving the
    // projection, labels or hit targets. The overview stays fully opaque.
    public sealed class LovePlusTownMapSurface : RawImage
    {
        public const float SkyHeight = 52f;
        private bool showSky;

        public void ShowSky()
        {
            showSky = true;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            if (!showSky) { base.OnPopulateMesh(mesh); return; }
            var rect = GetPixelAdjustedRect();
            mesh.Clear();
            void Row(float y, float alpha)
            {
                var v = (y - rect.yMin) / rect.height;
                var tint = color;
                tint.a *= alpha;
                var i = mesh.currentVertCount;
                mesh.AddVert(new Vector2(rect.xMin, y), tint, new Vector2(0, v));
                mesh.AddVert(new Vector2(rect.xMax, y), tint, new Vector2(1, v));
                if (i == 0) return;
                mesh.AddTriangle(i - 2, i, i + 1);
                mesh.AddTriangle(i - 2, i + 1, i - 1);
            }
            var height = Mathf.Min(SkyHeight, rect.height);
            Row(rect.yMin, 1);
            Row(rect.yMax - height, 1);
            Row(rect.yMax - height * .65f, .85f);
            Row(rect.yMax - height * .30f, .32f);
            Row(rect.yMax, .04f);
        }
    }
}
