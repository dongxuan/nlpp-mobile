using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LovePlus.Content;
using LovePlus.UiAnimation;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Reusable original NCommon/Gallery menu parts, in native 240-wide units.</summary>
    public sealed class LovePlusGalleryMenuStyle
    {
        public const string ResourceRoot = "LovePlusDemo/UI/Gallery/";
        [Serializable] private sealed class LayoutEntry
        {
            public string name;
            public LovePlusUiLayoutDocument layout;
        }
        [Serializable] private sealed class LayoutCatalog { public LayoutEntry[] layouts; }
        private readonly Font font;
        private readonly LayoutCatalog catalog;
        private LovePlusBclanDocument girlPress;
        private LovePlusBclanDocument girlHold;
        private LovePlusBclanDocument girlRelease;
        private LovePlusBclanDocument girlExit;
        private LovePlusBclanDocument menuPress;
        private LovePlusBclanDocument menuHold;
        private LovePlusBclanDocument menuRelease;
        private LovePlusBclanDocument menuExit;
        private LovePlusBclanDocument menuEnter;
        private LovePlusUiPaneData[] listCursorPanes;
        private LovePlusBclanDocument listCursorSelected;
        private LovePlusBclanDocument listCursorIdle;

        public LovePlusGalleryMenuStyle(Font font)
        {
            this.font = font;
            var source = LovePlus.Content.LovePlusResources.Load<TextAsset>(ResourceRoot + "layouts");
            if (source == null) throw new InvalidOperationException("Original gallery layouts are missing.");
            catalog = JsonUtility.FromJson<LayoutCatalog>(source.text);
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        public static RawImage Texture(Transform parent, string name, string resource,
            Vector2 position, Vector2 size)
        {
            var image = Rect(name, parent, position, size).gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
            image.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + resource);
            if (image.texture == null) throw new InvalidOperationException("Missing original gallery texture: " + resource);
            image.raycastTarget = false;
            return image;
        }

        public Text Label(Transform parent, string name, string value, Vector2 position,
            Vector2 size, int fontSize, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var text = Rect(name, parent, position, size).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.text = value;
            text.fontSize = fontSize;
            text.color = new Color32(50, 52, 52, 255);
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }

        public static Button Hit(RectTransform parent, Vector2 size, Action action)
        {
            var image = Rect("Touch", parent, Vector2.zero, size).gameObject.AddComponent<Image>();
            image.color = new Color(1, 1, 1, .001f);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => action());
            return button;
        }

        public Button MenuButton(Transform parent, string label, float y, Action action)
        {
            menuPress ??= LoadMenuAct("02");
            menuHold ??= LoadMenuAct("03");
            var root = Rect(label, parent, new Vector2(0, y), new Vector2(218, 44));
            var visual = Rect("Nul_Btn_Set", root, Vector2.zero, root.sizeDelta);
            Texture(visual, "Menu Base", "Com_M_Sel_Btn_Efe03", Vector2.zero, root.sizeDelta);
            var resource = label switch
            {
                "事件画廊" => "02_01_00", "回忆画廊" => "02_01_01",
                "插画画廊" => "02_02_00",
                "迷你剧画廊" => "02_01_04",
                "梦境画廊" => "02_02_01", "特别画廊" => "02_02_02", _ => null
            };
            if (resource == null) Label(visual, "Label", label, new Vector2(0, 1), new Vector2(195, 30), 17);
            else Texture(visual, "Label", "Com_M_Sel_Btn_Text" + resource, new Vector2(0, 1), new Vector2(164, 32));
            var highlight = Texture(visual, "common_flameON_R", "common_flameON_RGBA4",
                new Vector2(1, -2), new Vector2(212, 38));
            highlight.gameObject.SetActive(false);
            var button = Hit(root, root.sizeDelta, action);
            button.gameObject.AddComponent<LovePlusGalleryButtonVisual>()
                .Initialize(button, visual, highlight.rectTransform, menuPress, menuHold);
            return button;
        }

        internal int PrepareMenuAct(LovePlusGalleryButtonVisual visual, bool entering, bool selected)
        {
            var act = entering ? (menuEnter ??= LoadMenuAct("11")) : (menuExit ??= LoadMenuAct("10"));
            if (selected) visual.PrepareMenuAct(menuRelease ??= LoadMenuAct("09"));
            visual.PrepareMenuAct(act);
            return act.sections.pai1.frame_size - 1;
        }

        private static LovePlusBclanDocument LoadMenuAct(string index) =>
            LoadGalleryAct("Pts_Com_Btn_M_Sel_Tag_Act" + index + ".bclan");

        public Button GirlButton(Transform parent, int girl, float y, Action action)
        {
            girlPress ??= LoadGirlAct("02");
            girlHold ??= LoadGirlAct("03");
            var root = Rect("Gallery Girl " + girl, parent, new Vector2(0, y), new Vector2(224, 58));
            var visual = Rect("Nul_M_Sel_Btn", root, Vector2.zero, root.sizeDelta);
            Texture(visual, "Girl Base", "Gal_Btn_Off", Vector2.zero, root.sizeDelta);
            Texture(visual, "Girl Icon", "Gallery_icon_" + new[] { "m", "r", "n" }[girl],
                new Vector2(-76, 5), new Vector2(34, 36));
            Texture(visual, "Girl Name", "Gal_girl_select" + new[] { "M", "R", "N" }[girl],
                new Vector2(21, 2), new Vector2(108, 16));
            var line = Texture(visual, "Tel_Btn01_Line_0", "Tel_Btn01_Line", new Vector2(-3, 4), new Vector2(214, 50));
            line.gameObject.SetActive(false);
            var button = Hit(root, root.sizeDelta, action);
            button.gameObject.AddComponent<LovePlusGalleryButtonVisual>()
                .Initialize(button, visual, line.rectTransform, girlPress, girlHold);
            return button;
        }

        internal LovePlusGalleryButtonVisual PlayGirlConfirmation(Button button)
        {
            girlRelease ??= LoadGirlAct("06");
            girlExit ??= LoadGirlAct("08");
            var visual = button.GetComponent<LovePlusGalleryButtonVisual>();
            visual.PlayConfirmation(girlRelease, girlExit);
            return visual;
        }

        private static LovePlusBclanDocument LoadGirlAct(string index) =>
            LoadGalleryAct("Pts_Gal_girl_select_Tag_Act" + index + ".bclan");

        private static LovePlusBclanDocument LoadGalleryAct(string name)
        {
            var asset = LovePlusResources.Load<TextAsset>(ResourceRoot + name);
            var document = asset == null ? null : JsonConvert.DeserializeObject<LovePlusBclanDocument>(asset.text);
            if (document?.sections?.pai1 == null || document.sections.pai1.frame_size <= 0)
                throw new InvalidOperationException("Missing original Gallery act " + name);
            return document;
        }

        public static RawImage NativeTexture(Transform parent, string name, string resource, Vector2 position)
        {
            var texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + resource);
            if (texture == null) throw new InvalidOperationException("Missing gallery texture: " + resource);
            return Texture(parent, name, resource, position, new Vector2(texture.width, texture.height));
        }

        public Button Footer(Transform parent, bool confirm, Action action)
        {
            var root = Rect(confirm ? "Gallery OK" : "Gallery Back", parent,
                new Vector2(confirm ? -19 : 19, 20) + FooterSafeOffset(parent, confirm), new Vector2(64, 64));
            root.anchorMin = root.anchorMax = new Vector2(confirm ? 1 : 0, 0);
            var image = Rect("Original Button", root, Vector2.zero, root.sizeDelta).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            var resource = ResourceRoot + (confirm ? "Com_btn_o01_b" : "Com_btn_m01_b");
            var button = Hit(root, new Vector2(36, 36), action);
            button.gameObject.AddComponent<LovePlusPressedSpriteVisual>().Initialize(image, resource, resource + "ON");
            return button;
        }

        private static Vector2 FooterSafeOffset(Transform parent, bool right)
        {
            var canvas = parent.GetComponentInParent<Canvas>();
            if (canvas == null || canvas.renderMode == RenderMode.WorldSpace) return Vector2.zero;
            var scale = Mathf.Max(.001f, canvas.scaleFactor);
            return new Vector2(right ? Screen.safeArea.xMax - Screen.width : Screen.safeArea.xMin,
                0f) / scale;
        }

        public Button OptionsFooter(Transform parent, Action action)
        {
            var root = Rect("Gallery Options", parent, new Vector2(-24, 20) + FooterSafeOffset(parent, true), new Vector2(44, 36));
            root.anchorMin = root.anchorMax = new Vector2(1, 0);
            ListPanel(root, Vector2.zero, root.sizeDelta);
            Label(root, "Options Label", "选项", Vector2.zero, root.sizeDelta, 12);
            return Hit(root, root.sizeDelta, action);
        }

        public Button TextFooter(Transform parent, string label, Action action)
        {
            var root = Rect(label, parent, new Vector2(-24, 20) + FooterSafeOffset(parent, true), new Vector2(44, 36));
            root.anchorMin = root.anchorMax = new Vector2(1, 0);
            ListPanel(root, Vector2.zero, root.sizeDelta);
            Label(root, "Label", label, Vector2.zero, root.sizeDelta, 12);
            return Hit(root, root.sizeDelta, action);
        }

        public void TextHeader(Transform parent, string title)
        {
            LovePlusTitleBar.Create(parent, font, "Page Header", title);
        }

        public RectTransform Header(Transform parent, string title, bool screen = false)
        {
            // Standalone gallery transitions animate their own header position.
            var bar = screen
                ? LovePlusTitleBar.CreateScreen(parent, font, "Gallery Header", title)
                : LovePlusTitleBar.Create(parent, font, "Gallery Header", title);
            return (RectTransform)bar.transform;
        }

        /// <summary>Fixed-width borders and corners, regenerated at the panel's actual height.</summary>
        public static RectTransform ListPanel(Transform parent, Vector2 position, Vector2 size)
        {
            var root = Rect("List Frame", parent, position, size);
            Layer("Shadow", new Vector2(0, -1), Vector2.zero, 8, new Color32(100, 100, 100, 65));
            Layer("Border", Vector2.zero, Vector2.zero, 8, new Color32(166, 168, 168, 255));
            Layer("Inner Edge", Vector2.zero, new Vector2(-5, -5), 5.5f, new Color32(228, 229, 229, 255));
            Layer("Surface", Vector2.zero, new Vector2(-7, -7), 4.5f, Color.white);
            return root;

            void Layer(string name, Vector2 offset, Vector2 inset, float radius, Color color)
            {
                var layer = Rect(name, root, offset, inset);
                layer.anchorMin = Vector2.zero;
                layer.anchorMax = Vector2.one;
                layer.gameObject.AddComponent<CanvasRenderer>();
                var graphic = layer.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                graphic.Configure(radius);
                graphic.color = color;
                graphic.raycastTarget = false;
            }
        }

        public static RectTransform Thumbnail(Transform parent, string name, Vector2 position,
            string resourcePath, out GameObject selection)
        {
            var frame = Rect(name, parent, position, new Vector2(56, 56));
            var shadow = Texture(frame, "Shadow", "Tm_M_Base_S", new Vector2(2, -4), new Vector2(64, 64));
            shadow.color = new Color32(255, 255, 255, 128);
            Texture(frame, "Frame", "Tm_M_Base", Vector2.zero, frame.sizeDelta);
            var thumbnail = Rect("Dream Thumbnail", frame, Vector2.zero, new Vector2(50, 50))
                .gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
            var cropPath = ResourceRoot + "Thumbnails/" + resourcePath.Substring(ResourceRoot.Length);
            thumbnail.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(cropPath) ?? LovePlus.Content.LovePlusResources.Load<Texture2D>(resourcePath);
            if (thumbnail.texture == null) throw new InvalidOperationException("Missing original gallery thumbnail: " + resourcePath);
            thumbnail.raycastTarget = false;
            var highlight = Texture(frame, "Selection", "Thumbnail_flare00_obj", Vector2.zero, new Vector2(96, 96));
            highlight.color = new Color32(113, 255, 255, 255);
            selection = highlight.gameObject;
            return frame;
        }

        public static Button PageArrow(Transform parent, bool next, Action action)
        {
            var root = Rect(next ? "Gallery Next Page" : "Gallery Previous Page", parent,
                new Vector2(next ? 102 : -102, 8), new Vector2(32, 48));
            var image = Rect("Arrow", root, Vector2.zero, new Vector2(28, 28)).gameObject.AddComponent<LovePlusGalleryArrowGraphic>();
            image.Configure(next);
            image.raycastTarget = false;
            return Hit(root, root.sizeDelta, action);
        }

        public static void PageCounter(Transform parent, int current, int total)
        {
            var digits = new[] { current / 10, current % 10, 10, total / 10, total % 10 };
            var root = Rect("Gallery Page Counter", parent, new Vector2(0, -92), new Vector2(50, 24));
            for (var i = 0; i < digits.Length; i++)
                Texture(root, "Digit " + i, "Gallery_PageCount" + digits[i].ToString("00"),
                    new Vector2(-16 + i * 8, 0), new Vector2(24, 24));
        }

        public RectTransform ListRow(Transform parent, int index)
        {
            var row = Rect("Gallery Entry " + index, parent, new Vector2(0, -16 - index * 32), new Vector2(200, 32));
            row.anchorMin = row.anchorMax = new Vector2(.5f, 1);
            return row;
        }

        internal LovePlusBclanPanePlayer ListCursor(RectTransform row)
        {
            listCursorPanes ??= catalog.layouts.First(value => value.name == "Pts_Gal_list_Csr01")
                .layout.panes.Where(pane => pane.type == "pic1").ToArray();
            var cursor = new LovePlusBclanPanePlayer();
            foreach (var pane in listCursorPanes)
            {
                var rect = Rect(pane.name, row, new Vector2(pane.x, pane.y), new Vector2(pane.width, pane.height));
                rect.gameObject.SetActive(pane.visible && pane.alpha > 0);
                var image = LayoutPicture(rect, pane);
                cursor.RegisterPane(pane.name, rect, image);
                cursor.RegisterTexture(pane.default_texture, image.sprite);
            }
            SetListCursor(cursor, selected: false);
            return cursor;
        }

        internal void SetListCursor(LovePlusBclanPanePlayer cursor, bool selected)
        {
            // Both two-frame acts hold the same pose throughout their playable range.
            var act = selected
                ? (listCursorSelected ??= LoadGalleryAct("Pts_Gal_list_Csr01_Tag_Act00.bclan"))
                : (listCursorIdle ??= LoadGalleryAct("Pts_Gal_list_Csr01_Tag_Act01.bclan"));
            cursor.Prepare(act);
        }

        public RectTransform Part(Transform parent, string name, Vector2 position,
            Func<string, bool> include = null)
        {
            var layout = catalog.layouts.First(value => value.name == name).layout;
            var root = Rect(name, parent, position, new Vector2(layout.canvas_width, layout.canvas_height));
            var panes = new Dictionary<string, RectTransform>();
            foreach (var pane in layout.panes)
            {
                var owner = panes.TryGetValue(pane.parent ?? "", out var found) ? found : root;
                var rect = Rect(pane.name, owner, new Vector2(pane.x, pane.y), new Vector2(pane.width, pane.height));
                rect.localEulerAngles = new Vector3(0, 0, pane.rotation_z);
                rect.localScale = new Vector3(pane.scale_x, pane.scale_y, 1);
                panes[pane.name] = rect;
                rect.gameObject.SetActive(pane.visible && pane.alpha > 0 && (include == null || include(pane.name)));
                if (pane.type != "pic1" || string.IsNullOrEmpty(pane.default_texture)) continue;
                LayoutPicture(rect, pane);
            }
            return root;
        }

        private static Image LayoutPicture(RectTransform rect, LovePlusUiPaneData pane)
        {
            var image = rect.gameObject.AddComponent<LovePlusVertexColorImage>();
            image.sprite = LovePlusResources.Load<Sprite>(ResourceRoot + Path.GetFileNameWithoutExtension(pane.default_texture));
            if (image.sprite == null) throw new InvalidOperationException("Missing gallery layout texture: " + pane.default_texture);
            image.color = new Color(1, 1, 1, pane.alpha / 255f);
            image.SetVertexColors(
                new Color32((byte)pane.color_r, (byte)pane.color_g, (byte)pane.color_b, (byte)pane.color_a),
                new Color32((byte)pane.color_tr_r, (byte)pane.color_tr_g, (byte)pane.color_tr_b, (byte)pane.color_tr_a),
                new Color32((byte)pane.color_bl_r, (byte)pane.color_bl_g, (byte)pane.color_bl_b, (byte)pane.color_bl_a),
                new Color32((byte)pane.color_br_r, (byte)pane.color_br_g, (byte)pane.color_br_b, (byte)pane.color_br_a));
            image.raycastTarget = false;
            return image;
        }

        public static void Remove(GameObject value)
        {
            value.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
