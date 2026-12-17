using System;
using LovePlus.Content;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Original gallery plate shared by pages with live text or a texture heading.</summary>
    public sealed class LovePlusTitleBar : MonoBehaviour
    {
        public const string PlateResource = "LovePlusDemo/UI/Gallery/Com_M_Sel_Plate_V_Base";
        public const string HighDefinitionPlateResource = "LovePlusDemo/UI/TitleBarRedraw/Com_M_Sel_Plate_V_Base";
        public const int DefaultFontSize = 12;
        public static readonly Color32 TitleColor = new Color32(50, 52, 52, 255);
        public static readonly Vector2 ReferenceSize = new Vector2(240, 28);
        private static Texture2D highDefinitionPlate;
        private bool showShadow = true;
        private float thinShadowPixels;
        private RectTransform thinShadow;
        private readonly Image[] thinShadowRows = new Image[2];

        /// <summary>Optional light lower shadow in physical pixels, when ShowShadow is false. Default 0.</summary>
        public float ThinShadowPixels
        {
            get => thinShadowPixels;
            set
            {
                if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                thinShadowPixels = value;
                RefreshThinShadow();
            }
        }

        /// <summary>Show the original lower shadow; defaults to true.</summary>
        public bool ShowShadow
        {
            get => showShadow;
            set
            {
                if (showShadow == value) return;
                showShadow = value;
                if (Plate == null) return;
                // Crop the embedded plate to its unchanged 240x27 face.
                // Keep text, decorations and the face at their original positions.
                Plate.uvRect = value ? new Rect(0, 0, 1, 1) :
                    new Rect(6f / 252, 12f / 39, 240f / 252, 27f / 39);
                Plate.rectTransform.sizeDelta = value ? new Vector2(252,39) : new Vector2(240,27);
                Plate.rectTransform.anchoredPosition = new Vector2(0,value ? -6 : 0);
                RefreshThinShadow();
            }
        }

        private void OnEnable() => Canvas.willRenderCanvases += RefreshThinShadow;
        private void OnDisable() => Canvas.willRenderCanvases -= RefreshThinShadow;

        private void RefreshThinShadow()
        {
            if (showShadow || thinShadowPixels == 0 || Plate == null)
            {
                if (thinShadow != null) thinShadow.gameObject.SetActive(false);
                return;
            }
            if (thinShadow == null)
            {
                thinShadow = NewRect(transform, "Thin Bottom Shadow", new Vector2(0,-13.5f), Vector2.zero);
                thinShadow.pivot = new Vector2(.5f,1);
                for (var row = 0; row < thinShadowRows.Length; row++)
                {
                    var rect = NewRect(thinShadow,"Shadow Row " + row,Vector2.zero,Vector2.zero);
                    rect.anchorMin = new Vector2(0,1); rect.anchorMax = Vector2.one; rect.pivot = new Vector2(.5f,1);
                    var image = rect.gameObject.AddComponent<Image>(); image.raycastTarget = false;
                    image.color = new Color32(0,0,0,(byte)(row == 0 ? 36 : 14)); thinShadowRows[row] = image;
                }
            }
            thinShadow.gameObject.SetActive(true);
            var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
            var pixelsPerUnit = canvas == null ? 1 :
                canvas.transform.InverseTransformVector(transform.TransformVector(Vector3.up)).magnitude * canvas.scaleFactor;
            if (pixelsPerUnit < .0001f) return;
            var height = thinShadowPixels / pixelsPerUnit;
            thinShadow.sizeDelta = new Vector2(240,height);
            for (var row = 0; row < thinShadowRows.Length; row++)
            {
                var rect = thinShadowRows[row].rectTransform;
                rect.anchoredPosition = new Vector2(0,-height * row / 2);
                rect.sizeDelta = new Vector2(0,height / 2);
            }
        }

        public Text Label { get; private set; }
        public LovePlusHighDefinitionUiRawImage TitleImage { get; private set; }
        public LovePlusHighDefinitionUiRawImage Plate { get; private set; }

        // Only full-screen pages use this. Embedded previews and animated headers
        // retain their own anchors. Extend the plate, never scale its lettering.
        private RectTransform screenParent, topFill;
        private bool parentIsSafe;
        private Rect previousSafe;
        private Vector2 previousSize;
        private Vector2Int previousScreen;

        public static LovePlusTitleBar CreateScreen(Transform parent, Font font, string name, string title)
        {
            var bar = Create(parent, font, name, title);
            bar.screenParent = (RectTransform)parent;
            bar.parentIsSafe = parent.GetComponentInParent<LovePlusSafeArea>(true) != null;
            bar.RefreshScreenInsets();
            return bar;
        }

        private void LateUpdate()
        {
            if (screenParent != null) RefreshScreenInsets();
        }

        private void RefreshScreenInsets()
        {
            var size = screenParent.rect.size;
            var screen = new Vector2Int(Screen.width, Screen.height);
            var safe = Screen.safeArea;
            if (size == previousSize && screen == previousScreen && safe == previousSafe) return;
            previousSize = size;
            previousScreen = screen;
            previousSafe = safe;
            ApplyScreenInsets(safe, screen.x, screen.y);
        }

        private void ApplyScreenInsets(Rect safe, int width, int height)
        {
            LovePlusSafeArea.CalculateAnchors(safe, width, height, out var min, out var max);
            var bar = (RectTransform)transform;
            var size = screenParent.rect.size;
            if (size.x <= 0 || size.y <= 0) return;
            // Avoid applying the same inset twice if the host is already inside a safe root.
            float top = (1f - max.y) * size.y;
            if (parentIsSafe) top /= max.y - min.y;
            bar.anchoredPosition = new Vector2(0, -13 - (parentIsSafe ? 0 : top));
            if (top < .001f)
            {
                if (topFill != null) topFill.gameObject.SetActive(false);
                return;
            }
            if (topFill == null)
            {
                topFill = NewRect(bar, "Title Safe Extension", Vector2.zero, Vector2.zero);
                topFill.pivot = new Vector2(.5f, 0);
                topFill.SetAsFirstSibling();
                var fill = topFill.gameObject.AddComponent<Image>();
                fill.color = Color.white;
                fill.raycastTarget = false;
                LovePlusMyroomHeaderLayout.DecorateInset(topFill);
            }
            topFill.gameObject.SetActive(true);
            topFill.anchoredPosition = new Vector2(0, 12);
            topFill.sizeDelta = new Vector2(Mathf.Max(240, size.x), top + 2);
        }

        public static LovePlusTitleBar Create(Transform parent, Font font, string name, string title,
            float topInset = 13)
        {
            var bar = Build(parent, name, topInset);
            // The white face is centered on the root; the plate's lower shadow is excluded.
            var label = NewRect(bar.transform, "Heading", Vector2.zero, new Vector2(180, 27))
                .gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font);
            label.text = title;
            label.fontSize = DefaultFontSize;
            label.color = TitleColor;
            label.alignment = TextAnchor.MiddleCenter;
            label.alignByGeometry = true;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = DefaultFontSize;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            bar.Label = label;
            return bar;
        }

        public static LovePlusTitleBar CreateWithTexture(Transform parent, string name, string titleResource,
            float topInset = 13)
        {
            // Resolve before creating any hierarchy so a missing heading leaves no partial bar.
            var texture = LoadTexture(titleResource);
            var bar = Build(parent, name, topInset);
            bar.TitleImage = AddTexture(bar.transform, "Heading", texture,
                new Vector2(0, 1), new Vector2(144, 28));
            return bar;
        }

        private static LovePlusTitleBar Build(Transform parent, string name, float topInset)
        {
            var texture = LoadTexture(PlateResource);
            if (highDefinitionPlate == null)
                highDefinitionPlate = LovePlusResources.Load<Texture2D>(HighDefinitionPlateResource);
            if (highDefinitionPlate != null)
                LovePlusHighDefinitionUi.RegisterEmbeddedReplacement(texture, highDefinitionPlate);
            var rect = NewRect(parent, name, new Vector2(0, -topInset), ReferenceSize);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            var bar = rect.gameObject.AddComponent<LovePlusTitleBar>();
            bar.Plate = AddTexture(rect, "Plate", texture, new Vector2(0, -6), new Vector2(252, 39));
            return bar;
        }

        private static Texture2D LoadTexture(string resource)
        {
            var texture = LovePlusResources.Load<Texture2D>(resource);
            if (texture == null) throw new InvalidOperationException("Missing title bar texture: " + resource);
            return texture;
        }

        private static LovePlusHighDefinitionUiRawImage AddTexture(Transform parent, string name,
            Texture texture, Vector2 position, Vector2 size)
        {
            var image = NewRect(parent, name, position, size).gameObject
                .AddComponent<LovePlusHighDefinitionUiRawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform NewRect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }
    }
}
