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
        // Insets have already been applied to the parent portrait canvas on HarmonyOS.
        // Other targets retain their screen-relative offsets.
#if UNITY_OPENHARMONY && !UNITY_EDITOR
        public static Rect ContentSafeArea => new Rect(0, 0, Screen.width, Screen.height);
        public static Rect LayoutBounds => LovePlusHarmonyDisplay.Viewport;
#else
        public static Rect ContentSafeArea => Screen.safeArea;
        public static Rect LayoutBounds => Screen.safeArea;
#endif

        // Gameplay, HUD and dialogs share the portrait surface, even when
        // their own page is inactive or has another independently sorted canvas.
        internal static Canvas ContentCanvasFor(Transform child)
        {
#if UNITY_OPENHARMONY
            var display = child.GetComponentInParent<LovePlusHarmonyDisplay>(true);
            if (display != null && display.ContentCanvas != null) return display.ContentCanvas;
#endif
            return child.GetComponentInParent<Canvas>(true)?.rootCanvas;
        }

        private RectTransform rectTransform;
        private Rect lastSafeArea = new Rect(-1f, -1f, -1f, -1f);
        private int lastWidth = -1;
        private int lastHeight = -1;
        private bool lastIgnoreBottomInset = true;

        /// <summary>
        /// Keep bottom bars and arced footer buttons flush with the bottom edge of the screen
        /// (including iOS Home Indicator devices), while still respecting top display cutouts.
        /// </summary>
        public bool IgnoreBottomInset { get; set; } = true;

        private void Awake()
        {
            rectTransform = (RectTransform)transform;
            ApplyIfChanged();
        }

        private void OnEnable() => ApplyIfChanged();

        private void Update() => ApplyIfChanged();

        private void ApplyIfChanged()
        {
            var safeArea = ContentSafeArea;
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
