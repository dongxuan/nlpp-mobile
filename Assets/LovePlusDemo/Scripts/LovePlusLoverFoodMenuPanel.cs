using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Meal input and read-only preview. The real meal task owns prices,
    /// funds, candidates, payment and its suspended completion ticket.</summary>
    public sealed class LovePlusLoverFoodMenuPanel : IDisposable
    {
        private static readonly Color Ink = new Color32(52, 52, 52, 255);
        // Opaque digit colour in the original Shop_Rich24_00 / Shop_Rich16_00 PNGs.
        private static readonly Color MoneyBlue = new Color32(51, 168, 218, 255);
        private const float MenuStep = 33;
        private readonly Font font;
        private readonly IReadOnlyList<int> candidates;
        private readonly Func<int, string> label, description;
        private readonly Func<int, int> price;
        private readonly Func<int, bool> enabled, choose;
        private readonly Func<string, bool> highlight;
        private readonly bool suggestion;
        private readonly Func<int> balance;
        private readonly Action cancel;
        private readonly List<LovePlusOptionMenuItem> rows = new List<LovePlusOptionMenuItem>();
        private LovePlusWindowFrame menuFrame, balanceFrame;
        private RectTransform detailFrame, headerClip;
        private LovePlusItemDetailCard detailCard;
        private Vector2 detailVisibleSize;
        private ScrollRect scroll;
        private Text balanceText;
        private LovePlusTexturedButton accept, cancelButton;
        private int? selected;
        private bool closed;
        public GameObject Root { get; }

        public LovePlusLoverFoodMenuPanel(Transform parent, Font font, IReadOnlyList<int> candidates,
            Func<int, string> label, Func<int, int> price, Func<int, bool> enabled,
            Func<int, bool> choose, Func<int> balance, Func<int, string> description = null, int category = 0,
            Action cancel = null, Func<string, bool> highlight = null, bool suggestion = false)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            this.font = font ?? throw new ArgumentNullException(nameof(font));
            this.candidates = candidates ?? throw new ArgumentNullException(nameof(candidates));
            this.label = label ?? throw new ArgumentNullException(nameof(label));
            this.price = price ?? throw new ArgumentNullException(nameof(price));
            this.description = description ?? (_ => string.Empty);
            this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
            this.choose = choose ?? throw new ArgumentNullException(nameof(choose));
            this.balance = balance ?? throw new ArgumentNullException(nameof(balance));
            this.cancel = cancel;
            this.highlight = highlight;
            this.suggestion = suggestion;
            Root = new GameObject("Lover Food Menu", typeof(RectTransform), typeof(Image));
            Root.transform.SetParent(parent, false);
            var root = (RectTransform)Root.transform;
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            Root.GetComponent<Image>().color = Color.clear;
            LovePlusUiOverlayLayer.Apply(Root);
            var skin = LovePlusFoodMenuUiAssets.Load(category);
            var art = LovePlusFoodHeaderArt.TryLoad(skin.TextureIndex, out var hdHeader)
                ? hdHeader
                : new LovePlusFoodHeaderArt.Header(skin.PanelTexture, skin.PanelVisibleUv, skin.TitleTexture, skin.TitleUv);
            (menuFrame, scroll) = LovePlusWindowFrame.CreateTelephoneDialog(Root.transform, font,
                "Food Menu Window", Vector2.zero, candidates.Count * MenuStep + 3, title: "菜单", size: new Vector2(232, 250));
            menuFrame.transform.Find("Dialog Title").gameObject.SetActive(false);
            headerClip = NewRect("Food Header Clip", menuFrame.transform);
            headerClip.anchorMin = new Vector2(0, 1); headerClip.anchorMax = Vector2.one;
            headerClip.offsetMin = new Vector2(4.75f, -38); headerClip.offsetMax = new Vector2(-5.5f, -3.75f);
            var maskShape = headerClip.gameObject.AddComponent<HeaderMask>();
            maskShape.raycastTarget = false;
            headerClip.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var header = HeaderImage("Food Menu Header", art.Panel, art.PanelUv, new Vector2(0, 34.25f));
            header.anchorMin = new Vector2(0, 1); header.anchorMax = Vector2.one;
            header.sizeDelta = new Vector2(0, 34.25f);
            header.gameObject.AddComponent<LovePlusTextureCover>().Configure(art.PanelUv);
            var titleAspect = art.Title.width * art.TitleUv.width / (art.Title.height * art.TitleUv.height);
            var titleWidth = Mathf.Min(100, 20 * titleAspect);
            HeaderImage("Food Menu Title", art.Title, art.TitleUv, new Vector2(titleWidth, titleWidth / titleAspect));
            for (var i = 0; i < candidates.Count; i++)
            {
                var food = candidates[i];
                var available = enabled(food);
                var row = LovePlusOptionMenuItem.CreateMail(scroll.content, font, "Food Menu Item " + food,
                    RowTitle(food, available), Vector2.zero, () => Select(food), width: 260, alignment: TextAnchor.MiddleCenter);
                row.transform.localScale = Vector3.one;
                var rect = (RectTransform)row.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1); rect.pivot = new Vector2(.5f, 1);
                rect.anchoredPosition = new Vector2(0, -1 - i * MenuStep);
                row.interactable = available; rows.Add(row);
            }
            balanceFrame = LovePlusWindowFrame.Create(Root.transform, "Food Balance Window",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(232, 28));
            var balanceCaption = Label(balanceFrame.transform, "Balance Caption", "持有金钱：", 12, Ink, new Vector2(-44, 0), new Vector2(100, 24));
            balanceCaption.alignment = TextAnchor.MiddleLeft;
            balanceText = Label(balanceFrame.transform, "Balance", balance().ToString(), 21, MoneyBlue, new Vector2(72, 0), new Vector2(62, 26));
            balanceText.alignment = TextAnchor.MiddleRight;
            detailCard = new LovePlusItemDetailCard(Root.transform, font, "Food", skin.DetailTexture, skin.DetailUv,
                skin.DetailVisibleBounds, skin.DetailOverlay, skin.DetailDivider, Ink);
            detailFrame = detailCard.Rect; detailVisibleSize = detailCard.VisibleSize;
            accept = LovePlusTexturedButton.CreateArced(Root.transform, font, "Food Confirm", "确定", Vector2.zero,
                arcOnRight: false, onClick: Confirm);
            var acceptRect = (RectTransform)accept.transform;
            acceptRect.anchorMin = acceptRect.anchorMax = acceptRect.pivot = new Vector2(1, 0);
            accept.interactable = false;
            if (this.cancel != null)
            {
                cancelButton = LovePlusTexturedButton.CreateArced(Root.transform, font, "Food Cancel", "取消", Vector2.zero,
                    arcOnRight: true, onClick: Cancel);
                var cancelRect = (RectTransform)cancelButton.transform;
                cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = Vector2.zero;
            }
            Root.AddComponent<LayoutObserver>().Changed = Layout;
            Layout(); Root.transform.SetAsLastSibling();
        }

        private RectTransform HeaderImage(string name, Texture texture, Rect uv, Vector2 size)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            image.transform.SetParent(headerClip, false);
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(.5f, 1);
            image.rectTransform.anchoredPosition = new Vector2(0, -17.125f);
            image.rectTransform.sizeDelta = size; image.texture = texture; image.uvRect = uv; image.raycastTarget = false;
            return image.rectTransform;
        }

        string RowTitle(int food, bool available)
        {
            var name = label(food);
            return available && highlight?.Invoke(name) == true ? (suggestion ? "【她想吃】" : "【约】") + name : name;
        }

        private void Select(int food)
        {
            if (closed || Root == null || !Root.activeInHierarchy || !enabled(food)) return;
            selected = food;
            for (var i = 0; i < rows.Count; i++) rows[i].Selected = candidates[i] == food;
            detailCard.Show(label(food), description(food), price(food));
            accept.interactable = true; Layout();
        }

        private void Cancel()
        {
            if (closed || cancel == null) return;
            cancel();
        }

        private void Confirm()
        {
            if (closed || !selected.HasValue || !enabled(selected.Value)) return;
            if (choose(selected.Value)) Dispose();
            else if (!closed)
            {
                balanceText.text = balance().ToString(); accept.interactable = enabled(selected.Value);
                for (var i = 0; i < rows.Count; i++)
                {
                    var available = enabled(candidates[i]);
                    rows[i].interactable = available;
                    if (highlight != null) rows[i].Label.text = RowTitle(candidates[i], available);
                }
            }
        }

        private void Layout()
        {
            if (closed || Root == null) return;
            var size = ((RectTransform)Root.transform).rect.size;
            var width = Mathf.Min(280, Mathf.Max(200, size.x - 12));
            Place(balanceFrame.rectTransform, -17, width, 30);
            const float detailTop = 40f, footer = 42f;
            var detailHeight = Mathf.Min(width * detailVisibleSize.y / detailVisibleSize.x,
                Mathf.Max(1, size.y - detailTop - footer - 100));
            Place(detailFrame, -detailTop - detailHeight / 2, width, detailHeight);
            var height = Mathf.Clamp(size.y - detailTop - detailHeight - 8 - footer, 92, 218);
            Place(menuFrame.rectTransform, -size.y + footer + height / 2, width, height);
            foreach (var row in rows) ((RectTransform)row.transform).sizeDelta = new Vector2(width - 40, 32);
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); return rect;
        }

        private static void Place(RectTransform rect, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, .5f); rect.anchoredPosition = new Vector2(0, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private Text Label(Transform parent, string name, string value, int size, Color color, Vector2 position, Vector2 dimensions)
        {
            var text = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.transform.SetParent(parent, false); text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = dimensions; LovePlusFonts.Bind(text, font);
            text.text = value; text.fontSize = size; text.color = color; text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false; text.supportRichText = false;
            text.resizeTextForBestFit = true; text.resizeTextMinSize = 9; text.resizeTextMaxSize = size;
            return text;
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            if (Root == null) return;
            Root.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(Root); else UnityEngine.Object.DestroyImmediate(Root);
        }

        private sealed class LayoutObserver : MonoBehaviour
        {
            public Action Changed;
            private Vector2 previous;
            private void OnRectTransformDimensionsChange() => Changed?.Invoke();
            private void LateUpdate()
            {
                var size = ((RectTransform)transform).rect.size;
                if (size == previous) return;
                previous = size; Changed?.Invoke();
            }
        }

        [RequireComponent(typeof(CanvasRenderer))]
        private sealed class HeaderMask : MaskableGraphic
        {
            protected override void OnPopulateMesh(VertexHelper mesh)
            {
                mesh.Clear();
                var rect = rectTransform.rect;
                // TelephoneDialog's outer radius is 10; subtract its face
                // insets per axis, as LovePlusWindowFrame.Contour does.
                // A second radius-10 mask leaves white crescents at both ends.
                var points = LovePlusRoundedRectGraphic.Points(rect,
                    new Vector2(5.25f, 6.25f), new Vector2(4.5f, 6.25f), Vector2.zero, Vector2.zero);
                mesh.AddVert(rect.center, color, Vector2.zero);
                foreach (var point in points) mesh.AddVert(point, color, Vector2.zero);
                for (var i = 0; i < points.Count; i++)
                    mesh.AddTriangle(0, i + 1, (i + 1) % points.Count + 1);
            }
        }
    }
}
