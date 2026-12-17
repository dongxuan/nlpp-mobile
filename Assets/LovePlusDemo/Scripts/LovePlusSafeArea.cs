using UnityEngine;

namespace LovePlus.Demo
{
    /// <summary>
    /// Keeps interactive 3DS-layout UI inside Android display cutouts and
    /// gesture/navigation insets while leaving the canvas backdrop full bleed.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class LovePlusSafeArea : MonoBehaviour
    {
        private RectTransform rectTransform;
        private Rect lastSafeArea = new Rect(-1f, -1f, -1f, -1f);
        private int lastWidth = -1;
        private int lastHeight = -1;
        private bool lastIgnoreBottomInset = true;

        // Android navigation insets protect footer buttons. Backdrops live outside this root.
#if UNITY_ANDROID || UNITY_EDITOR
        public bool IgnoreBottomInset { get; set; }
#else
        public bool IgnoreBottomInset { get; set; } = true;
#endif

        private void Awake()
        {
            rectTransform = (RectTransform)transform;
            ApplyIfChanged();
        }

        private void OnEnable() => ApplyIfChanged();

        private RectTransform headerIcon;
        private Vector2 iconOrigin;
        private Vector2 lastParentSize;

        internal void PinHeaderIcon(RectTransform icon)
        {
            headerIcon = icon;
            iconOrigin = icon.anchoredPosition;
            RefreshIcon(Screen.width, Screen.height, Screen.cutouts);
        }

        // Only decorative icons may occupy the clear corner beside a camera.
        private void RefreshIcon(int width, int height, Rect[] cutouts)
        {
            if (!headerIcon || !(transform.parent is RectTransform parent)) return;
            var area = (RectTransform)transform;
            lastParentSize = parent.rect.size;
            if (lastParentSize.x <= 0 || lastParentSize.y <= 0) return;
            var offset = (1f - area.anchorMax.y) * lastParentSize.y;
            var left = area.anchorMin.x * width + iconOrigin.x * width / lastParentSize.x;
            var top = height + iconOrigin.y * height / lastParentSize.y;
            var bounds = Rect.MinMaxRect(left, top - headerIcon.rect.height * height / lastParentSize.y,
                left + headerIcon.rect.width * width / lastParentSize.x, top);
            if (cutouts != null)
                foreach (var cutout in cutouts)
                    if (bounds.Overlaps(cutout)) { offset = 0; break; }
            headerIcon.anchoredPosition = iconOrigin + Vector2.up * offset;
        }

        private void Update()
        {
            ApplyIfChanged();
            if (headerIcon && transform.parent is RectTransform parent && lastParentSize != parent.rect.size)
                RefreshIcon(Screen.width, Screen.height, Screen.cutouts);
        }

        private void ApplyIfChanged()
        {
            var safeArea = Screen.safeArea;
            if (safeArea == lastSafeArea && Screen.width == lastWidth &&
                Screen.height == lastHeight && IgnoreBottomInset == lastIgnoreBottomInset)
            {
                return;
            }
            lastSafeArea = safeArea;
            lastWidth = Screen.width;
            lastHeight = Screen.height;
            lastIgnoreBottomInset = IgnoreBottomInset;
            CalculateAnchors(safeArea, Screen.width, Screen.height, out var minimum, out var maximum);
            if (IgnoreBottomInset)
            {
                minimum.y = 0f;
            }
            rectTransform.anchorMin = minimum;
            rectTransform.anchorMax = maximum;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            if (headerIcon) RefreshIcon(lastWidth, lastHeight, Screen.cutouts);
        }

        public static void CalculateAnchors(
            Rect safeArea,
            int screenWidth,
            int screenHeight,
            out Vector2 minimum,
            out Vector2 maximum)
        {
            if (screenWidth <= 0 || screenHeight <= 0)
            {
                minimum = Vector2.zero;
                maximum = Vector2.one;
                return;
            }
            minimum = new Vector2(
                Mathf.Clamp01(safeArea.xMin / screenWidth),
                Mathf.Clamp01(safeArea.yMin / screenHeight));
            maximum = new Vector2(
                Mathf.Clamp01(safeArea.xMax / screenWidth),
                Mathf.Clamp01(safeArea.yMax / screenHeight));
            if (maximum.x <= minimum.x || maximum.y <= minimum.y)
            {
                minimum = Vector2.zero;
                maximum = Vector2.one;
            }
        }
    }
}
