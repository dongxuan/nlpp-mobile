#if UNITY_OPENHARMONY
using System;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    [DefaultExecutionOrder(-1000)]
    public sealed class LovePlusHarmonyDisplay : MonoBehaviour
    {
        [Serializable]
        private sealed class Fold
        {
            public int width, height, left, top, right, bottom;
        }

        public static Rect Viewport { get; private set; } = new Rect(0, 0, 1, 1);
        // A root-level sibling cannot cover the independently sorted portrait canvas.
        public Canvas ContentCanvas { get; private set; }
        // Raw Unity input bypasses the raycast blockers on the margins.
        public static bool ContainsScreenPoint(Vector2 point) =>
            Screen.width > 0 && Screen.height > 0 &&
            Viewport.Contains(new Vector2(point.x / Screen.width, point.y / Screen.height));

        private CanvasScaler scaler;
        private RectTransform panel;
        private readonly RectTransform[] margins = new RectTransform[4];
        private int width, height;
        private Rect safe;
        private Fold fold;
        private OpenHarmonyJSObject bridge;

        public Canvas Initialize(CanvasScaler rootScaler, Color paper)
        {
            scaler = rootScaler;
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            for (int i = 0; i < margins.Length; ++i)
            {
                var image = new GameObject("Portrait Margin", typeof(Image)).GetComponent<Image>();
                image.color = paper;
                margins[i] = image.rectTransform;
                margins[i].SetParent(transform, false);
            }
            var child = new GameObject("Portrait Content", typeof(RectTransform), typeof(Canvas),
                typeof(GraphicRaycaster), typeof(RectMask2D));
            panel = (RectTransform)child.transform;
            panel.SetParent(transform, false);
            var canvas = ContentCanvas = child.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = GetComponent<Canvas>().sortingOrder + 1;
            Refresh();
#if !UNITY_EDITOR
            try
            {
                bridge = new OpenHarmonyJSObject("LovePlusBridge");
                RequestFold();
            }
            catch (Exception error) { Debug.LogWarning("OpenHarmony display: " + error.Message); }
#endif
            return canvas;
        }

        private void OnDestroy() => bridge?.Dispose();
        private void OnApplicationFocus(bool focused)
        {
            if (focused && bridge != null) RequestFold();
        }

        private void RequestFold() => bridge.Call("watch", gameObject.name);

        [UnityEngine.Scripting.Preserve]
        public void OnFoldChanged(string json)
        {
            fold = JsonUtility.FromJson<Fold>(json);
            Refresh();
        }

        private void Update()
        {
            if (Screen.width == width && Screen.height == height && Screen.safeArea == safe) return;
            Refresh();
            if (bridge != null) RequestFold();
        }

        private void Refresh()
        {
            width = Screen.width;
            height = Screen.height;
            safe = Screen.safeArea;
            if (width <= 0 || height <= 0) return;
            // Native crease coordinates are window-local with a top-left origin.
            // Ignore stale orientation data until the window and surface agree.
            Rect hinge = default;
            if (fold != null && fold.width > 0 && fold.height > 0 &&
                Mathf.Abs((float)width / height - (float)fold.width / fold.height) < 0.02f)
            {
                float sx = (float)width / fold.width, sy = (float)height / fold.height;
                hinge = Rect.MinMaxRect(fold.left * sx, height - fold.bottom * sy,
                    fold.right * sx, height - fold.top * sy);
            }
            var layout = LovePlusFoldLayout.Fit(width, height, safe.xMin, safe.yMin, safe.xMax,
                safe.yMax, hinge.xMin, hinge.yMin, hinge.xMax, hinge.yMax);
            if (layout.Scale <= 0) return;
            scaler.scaleFactor = layout.Scale;
            GetComponent<Canvas>().scaleFactor = layout.Scale;
            Viewport = new Rect(layout.X / width, layout.Y / height, layout.Width / width, layout.Height / height);
            var min = Viewport.min;
            var max = Viewport.max;
            Place(panel, min, max);
            Place(margins[0], Vector2.zero, new Vector2(min.x, 1));
            Place(margins[1], new Vector2(max.x, 0), Vector2.one);
            Place(margins[2], new Vector2(min.x, 0), new Vector2(max.x, min.y));
            Place(margins[3], new Vector2(min.x, max.y), new Vector2(max.x, 1));
        }

        private static void Place(RectTransform rect, Vector2 min, Vector2 max)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
#endif
