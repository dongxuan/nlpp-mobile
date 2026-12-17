using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Content;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Original inventory row states and the single-screen detail overlay. Gameplay stays with the host.</summary>
    public sealed class LovePlusInventoryPanelUi : MonoBehaviour
    {
        private const string Art = "LovePlusDemo/UI/Item/";
        private readonly List<GameObject> highlights = new List<GameObject>();
        private GameObject overlay;
        private RectTransform detailShade;
        private RectTransform detailViewport;
        private Texture2D picture;
        private CancellationTokenSource loading;
        private Action onClosed;
        private Font font;
        private RectTransform listContent;
        private Text listMessage;
        private CanvasGroup scrollIndicator;
        private Scrollbar listScrollbar;
        private float scrollIndicatorUntil;
        private int rowCount;
        private LovePlusInventoryFoodPreview foodPreview;
        private ScrollRect listScroll;
        public Color PanelColor { get; set; } = new Color32(239, 216, 175, 255);
        public bool HasDetail => overlay != null;

        public void InitializeList(Font uiFont, RectTransform frame)
        {
            font = uiFont;
            var viewport = Rect("Inventory Scroll Viewport", frame, Vector2.zero, Vector2.zero);
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(5, 6); viewport.offsetMax = new Vector2(-7, -39);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            listContent = Rect("Inventory Scroll Content", viewport, Vector2.zero, Vector2.zero);
            listContent.anchorMin = new Vector2(0, 1); listContent.anchorMax = Vector2.one; listContent.pivot = new Vector2(.5f, 1);
            listContent.sizeDelta = Vector2.zero;
            listScroll = viewport.gameObject.AddComponent<ScrollRect>(); listScroll.viewport = viewport; listScroll.content = listContent;
            listScroll.horizontal = false; listScroll.vertical = true; listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 24;
            var track = Rect("Inventory Scrollbar", frame, Vector2.zero, Vector2.zero);
            track.anchorMin = Vector2.right; track.anchorMax = Vector2.one;
            track.offsetMin = new Vector2(-9, 6); track.offsetMax = new Vector2(-3, -39);
            track.gameObject.AddComponent<Image>().color = Color.clear;
            scrollIndicator = track.gameObject.AddComponent<CanvasGroup>();
            scrollIndicator.alpha = 0;
            scrollIndicator.blocksRaycasts = false;
            var handle = Rect("Handle", track, Vector2.zero, Vector2.zero);
            handle.anchorMin = Vector2.zero; handle.anchorMax = Vector2.one;
            handle.offsetMin = Vector2.zero; handle.offsetMax = Vector2.zero;
            var thumb = handle.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            thumb.Configure(2);
            thumb.color = new Color32(92, 102, 104, 210);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = thumb;
            scrollbar.value = 1;
            scrollbar.transition = Selectable.Transition.None;
            // Keep one owner for thumb geometry. ScrollRect rewrites the bound thumb size
            // during layout, which would fight the minimum size on long inventories.
            listScrollbar = scrollbar;
            scrollbar.onValueChanged.AddListener(value => listScroll.verticalNormalizedPosition = value);
            var lastPosition = listContent.anchoredPosition.y;
            listScroll.onValueChanged.AddListener(_ =>
            {
                var position = listContent.anchoredPosition.y;
                if (Mathf.Approximately(position, lastPosition)) return;
                lastPosition = position;
                scrollIndicatorUntil = Time.unscaledTime + .65f;
            });
            listMessage = Text(viewport, "Inventory Empty Message", "", Vector2.zero, new Vector2(198, 64), 12, TextAnchor.MiddleCenter);
            listMessage.gameObject.SetActive(false);
        }
        public void SetListMessage(int count, string emptyMessage, int missing = 0)
        {
            listMessage.text = count == 0 ? emptyMessage : $"此存档缺少 {missing} 项物品记录。";
            listMessage.gameObject.SetActive(count == 0 || missing > 0);
            if (missing <= 0 || count == 0) return;
            // A partial archive still needs a visible warning above the known rows.
            listMessage.rectTransform.anchorMin = listMessage.rectTransform.anchorMax = new Vector2(.5f, 1);
            listMessage.rectTransform.SetParent(listScroll.viewport.parent, false);
            listMessage.rectTransform.anchoredPosition = new Vector2(0, -48);
            listMessage.rectTransform.sizeDelta = new Vector2(198, 18);
            listScroll.viewport.offsetMax += new Vector2(0, -20);
            ((RectTransform)listScrollbar.transform).offsetMax += new Vector2(0, -20);
        }

        private void LateUpdate()
        {
            if (scrollIndicator == null) return;
            var trackHeight = ((RectTransform)listScrollbar.transform).rect.height;
            var contentHeight = listContent.rect.height;
            var canScroll = trackHeight > 0 && contentHeight > listScroll.viewport.rect.height;
            if (canScroll)
            {
                listScrollbar.size = Mathf.Clamp01(Mathf.Max(30f / trackHeight, listScroll.viewport.rect.height / contentHeight));
                listScrollbar.SetValueWithoutNotify(listScroll.verticalNormalizedPosition);
            }
            var alpha = canScroll && overlay == null
                ? Mathf.Clamp01((scrollIndicatorUntil - Time.unscaledTime) / .2f)
                : 0f;
            scrollIndicator.alpha = alpha;
            scrollIndicator.blocksRaycasts = alpha > 0;
        }

        public Button AddRow(Font uiFont, string label, Vector2 position, bool isNew, Action open)
        {
            font = uiFont;
            var row = Rect(label, listContent != null ? listContent : transform, position, new Vector2(200, 32));
            if (listContent != null)
            {
                row.anchorMin = new Vector2(0, 1); row.anchorMax = Vector2.one; row.pivot = new Vector2(.5f, .5f);
                row.anchoredPosition = new Vector2(0, -16 - rowCount++ * 34); row.sizeDelta = new Vector2(-4, 32);
                listContent.sizeDelta = new Vector2(0, rowCount * 34);
            }
            var face = Texture(row, "Item Base", "ItemBtn01_Off", Vector2.zero, row.sizeDelta);
            var selected = Texture(row, "Item Selection", "ItemBtn01_On", Vector2.zero, row.sizeDelta);
            selected.gameObject.SetActive(false); highlights.Add(selected.gameObject);
            var title = Text(row, "Label", label, new Vector2(0, 1), new Vector2(172, 26), 12, TextAnchor.MiddleCenter);
            title.resizeTextForBestFit = true; title.resizeTextMinSize = 8; title.resizeTextMaxSize = 12;
            var badge = Text(row, "Item New", "NEW", new Vector2(-82, 0), new Vector2(32, 18), 11, TextAnchor.MiddleCenter);
            badge.fontStyle = FontStyle.Bold;
            badge.color = new Color32(226, 108, 117, 255);
            badge.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = badge.gameObject.AddComponent<Outline>();
            outline.effectColor = Color.white;
            outline.effectDistance = new Vector2(.65f, -.65f);
            badge.gameObject.SetActive(isNew);
            var hit = Rect("Button", row, Vector2.zero, row.sizeDelta);
            var target = hit.gameObject.AddComponent<Image>(); target.color = Color.clear;
            var button = hit.gameObject.AddComponent<Button>(); button.targetGraphic = face;
            if (listContent != null)
            {
                foreach (var child in new[] { face.rectTransform, selected.rectTransform, title.rectTransform, hit })
                { child.anchorMin = new Vector2(0, .5f); child.anchorMax = new Vector2(1, .5f); child.sizeDelta = new Vector2(child == title.rectTransform ? -76 : 0, child.sizeDelta.y); }
                var badgeRect = badge.rectTransform;
                badgeRect.anchorMin = badgeRect.anchorMax = new Vector2(0, .5f);
                badgeRect.anchoredPosition = new Vector2(19, 0);
            }
            var colors = button.colors; colors.pressedColor = new Color(.82f, .96f, .96f); button.colors = colors;
            button.onClick.AddListener(() =>
            {
                if (overlay != null) return;
                foreach (var highlight in highlights) if (highlight != null) highlight.SetActive(false);
                selected.gameObject.SetActive(true);
                open?.Invoke();
                badge.gameObject.SetActive(false);
            });
            return button;
        }

        public RectTransform ShowDetail(Font uiFont, string name, string description, string footer,
            string artworkKey, Action closed = null, bool hasFoodPreview = false, Action confirmed = null)
        {
            CloseDetail(); font = uiFont; onClosed = closed;
            if (listScroll != null) { listScroll.StopMovement(); listScroll.enabled = false; }
            overlay = Rect("Inventory Detail Overlay", transform, Vector2.zero, Vector2.zero).gameObject;
            var overlayRect = (RectTransform)overlay.transform;
            overlayRect.anchorMin = Vector2.zero; overlayRect.anchorMax = Vector2.one; overlayRect.sizeDelta = Vector2.zero;
            var shadeRect = Rect("Full Screen Shade", overlayRect, Vector2.zero, Vector2.zero);
            shadeRect.anchorMin = Vector2.zero; shadeRect.anchorMax = Vector2.one;
            detailShade = shadeRect;
            detailViewport = LovePlusSafeArea.ContentCanvasFor(transform)?.transform as RectTransform;
            Canvas.ForceUpdateCanvases();
            FitDetailShade();
            var shade = shadeRect.gameObject.AddComponent<Image>();
            shade.color = new Color(.20f, .20f, .20f, .65f);
            var dismiss = shadeRect.gameObject.AddComponent<Button>(); dismiss.transition = Selectable.Transition.None;
            dismiss.onClick.AddListener(CloseDetail);
            var panel = Rect("Inventory Detail", overlayRect, Vector2.zero, new Vector2(240, 232));
            panel.localScale = Vector3.one * .94f;
            var blocker = panel.gameObject.AddComponent<Image>(); blocker.color = Color.clear;
            panel.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;
            Texture(panel, "Detail Frame", "ItemPanel01_base", Vector2.zero, panel.sizeDelta).color = PanelColor;
            Texture(panel, "Detail White", "ItemPanel01", Vector2.zero, panel.sizeDelta).color = new Color(1, 1, 1, 230f / 255);
            var image = Rect("Detail Picture", panel, new Vector2(0, 55), new Vector2(98, 86)).gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
            image.raycastTarget = false; image.PreserveMappedAspect = true; image.gameObject.SetActive(false);
            var hasArtwork = !string.IsNullOrEmpty(artworkKey) || hasFoodPreview;
            var bodyHeight = hasArtwork ? 76f : 156f;
            var viewport = Rect("Description Viewport", panel, new Vector2(0, hasArtwork ? -27 : 5), new Vector2(192, bodyHeight));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Rect("Detail Text Content", viewport, Vector2.zero, new Vector2(192, bodyHeight));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
            var nameText = Text(content, "Name", name, new Vector2(0, -9), new Vector2(192, 18), 12, TextAnchor.UpperLeft);
            if (confirmed != null) nameText.alignment = TextAnchor.MiddleCenter;
            nameText.rectTransform.anchorMin = nameText.rectTransform.anchorMax = new Vector2(.5f, 1);
            var descriptionText = Text(content, "Description", description, Vector2.zero, new Vector2(192, bodyHeight - 21), 11, TextAnchor.UpperLeft);
            if (confirmed != null) descriptionText.alignment = TextAnchor.UpperCenter;
            descriptionText.rectTransform.anchorMin = descriptionText.rectTransform.anchorMax = descriptionText.rectTransform.pivot = new Vector2(.5f, 1);
            descriptionText.rectTransform.anchoredPosition = new Vector2(0, -21);
            var descriptionHeight = Mathf.Max(bodyHeight - 21, descriptionText.preferredHeight);
            descriptionText.rectTransform.sizeDelta = new Vector2(192, descriptionHeight);
            content.sizeDelta = new Vector2(192, 21 + descriptionHeight);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            var touch = viewport.gameObject.AddComponent<Image>(); touch.color = Color.clear;
            scroll.content = content; scroll.viewport = viewport; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var footerText = Text(panel, "Detail", footer, new Vector2(0, -91), new Vector2(200, 32), 11, TextAnchor.MiddleCenter);
            footerText.resizeTextForBestFit = true; footerText.resizeTextMinSize = 8; footerText.resizeTextMaxSize = 11;
            footerText.gameObject.SetActive(!string.IsNullOrEmpty(footer));
            if (confirmed == null)
                LovePlusMyroomListStyle.TextButton(panel, font, "Close Detail", "关闭", new Vector2(0, -129),
                    new Vector2(72, 24), CloseDetail);
            else
            {
                var owner = overlay;
                var back = LovePlusTexturedButton.CreateArced(overlayRect, font, "Gift Detail Back", "返回",
                    Vector2.zero, arcOnRight: true, onClick: () => { if (ReferenceEquals(overlay, owner)) CloseDetail(); });
                var backRect = (RectTransform)back.transform;
                backRect.anchorMin = backRect.anchorMax = backRect.pivot = Vector2.zero;
                var choose = LovePlusTexturedButton.CreateArced(overlayRect, font, "Gift Detail Confirm", "确定",
                    Vector2.zero, arcOnRight: false, onClick: () =>
                    { if (ReferenceEquals(overlay, owner) && owner.activeInHierarchy) confirmed(); });
                var chooseRect = (RectTransform)choose.transform;
                chooseRect.anchorMin = chooseRect.anchorMax = chooseRect.pivot = new Vector2(1, 0);
            }
            if (!string.IsNullOrEmpty(artworkKey))
            {
                loading = new CancellationTokenSource();
                LoadPicture(image, artworkKey, loading.Token);
            }
            return panel;
        }

        public void ShowFoodPreview(LovePlus.Scenario.LovePlusLoverItemInventory inventory, uint girl, uint food,
            LovePlus.Content.LovePlusContentScanResult scan, GLTFast.IDeferAgent defer)
        {
            var panel = overlay.transform.Find("Inventory Detail");
            var area = Rect("Food Model Preview", panel, new Vector2(0, 52), new Vector2(200, 92));
            foodPreview = area.gameObject.AddComponent<LovePlusInventoryFoodPreview>();
            foodPreview.Initialize(inventory, girl, food, scan, defer, font);
        }

        private void OnRectTransformDimensionsChange() => FitDetailShade();

        private void FitDetailShade()
        {
            if (detailShade == null || detailViewport == null || overlay == null) return;
            var rect = (RectTransform)overlay.transform;
            var min = rect.InverseTransformPoint(detailViewport.TransformPoint(detailViewport.rect.min));
            var max = rect.InverseTransformPoint(detailViewport.TransformPoint(detailViewport.rect.max));
            detailShade.offsetMin = (Vector2)min - rect.rect.min;
            detailShade.offsetMax = (Vector2)max - rect.rect.max;
        }

        public void CloseDetail()
        {
            if (foodPreview != null) { foodPreview.Dispose(); foodPreview = null; }
            loading?.Cancel(); loading?.Dispose(); loading = null;
            if (overlay != null)
            {
                detailShade = detailViewport = null;
                overlay.SetActive(false); Remove(overlay); overlay = null;
                var callback = onClosed; onClosed = null; callback?.Invoke();
            }
            if (listScroll != null) listScroll.enabled = true;
            if (picture != null) { LovePlusHighDefinitionUi.UnregisterExternalSource(picture); Remove(picture); picture = null; }
        }

        private async void LoadPicture(LovePlusHighDefinitionUiRawImage image, string key, CancellationToken token)
        {
            try
            {
                var root = LovePlusResources.RomRoot ?? LovePlusExternalContentRoot.DefaultPath;
                var bytes = await Task.Run(() => ReadPicture(root, key), token);
                token.ThrowIfCancellationRequested();
                if (image == null || overlay == null) return;
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(bytes, true)) { Remove(texture); throw new InvalidDataException("Invalid inventory image: " + key); }
                texture.name = "LovePlusDemo/UI/InventoryArtwork/" + key;
                texture.wrapMode = TextureWrapMode.Clamp; texture.filterMode = FilterMode.Bilinear;
                picture = texture; LovePlusHighDefinitionUi.RegisterExternalSource(texture, texture.name); image.texture = texture; image.gameObject.SetActive(true);
            }
            catch (OperationCanceledException) { }
            catch (Exception exception)
            {
                if (!token.IsCancellationRequested && overlay != null)
                {
                    Debug.LogError("LOVEPLUS_INVENTORY_PICTURE_MISSING: " + key + ": " + exception.Message);
                    Text(overlay.transform.Find("Inventory Detail"), "Picture Error", "物品图片暂不可用", new Vector2(0, 40), new Vector2(190, 24), 10, TextAnchor.MiddleCenter);
                }
            }
        }

        [Serializable] private sealed class ImageEntry { public string id, pack; public long offset; public int length; }
        [Serializable] private sealed class ImageIndex { public ImageEntry[] entries; }
        private static readonly object IndexLock = new object();
        private static string indexRoot;
        private static Dictionary<string, ImageEntry> imageEntries;
        internal static byte[] ReadPicture(string root, string key)
        {
            root = LovePlusResources.ResolveRomRoot(root);
            ImageEntry entry;
            lock (IndexLock)
            {
                if (imageEntries == null || root != indexRoot)
                {
                    var index = JsonConvert.DeserializeObject<ImageIndex>(File.ReadAllText(Path.Combine(root, "images/all/index.json")));
                    imageEntries = index.entries.ToDictionary(value => value.id, StringComparer.Ordinal); indexRoot = root;
                }
                if (!imageEntries.TryGetValue(key, out entry)) throw new FileNotFoundException("Original image is absent from installed content", key);
            }
            if (Path.GetFileName(entry.pack) != entry.pack || entry.offset < 0 || entry.length <= 0 || entry.length > 16 * 1024 * 1024)
                throw new InvalidDataException("Invalid packed inventory image entry");
            using var stream = File.OpenRead(Path.Combine(root, "images/all", entry.pack));
            stream.Position = entry.offset;
            var result = new byte[entry.length]; var read = 0;
            while (read < result.Length)
            {
                var count = stream.Read(result, read, result.Length - read);
                if (count == 0) throw new EndOfStreamException();
                read += count;
            }
            return result;
        }

        private Text Text(Transform parent, string name, string value, Vector2 position, Vector2 size, int fontSize, TextAnchor anchor)
        {
            var text = Rect(name, parent, position, size).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.text = value; text.fontSize = fontSize; text.color = new Color32(52, 52, 52, 255); text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Truncate; text.raycastTarget = false;
            return text;
        }
        private static LovePlusHighDefinitionUiRawImage Texture(Transform parent, string name, string resource, Vector2 position, Vector2 size)
        {
            var image = Rect(name, parent, position, size).gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
            image.texture = LovePlusResources.Load<Texture2D>(Art + resource); image.raycastTarget = false;
            return image;
        }
        private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); rect.anchoredPosition = position; rect.sizeDelta = size;
            return rect;
        }
        private static void Remove(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
        private void OnDisable() => CloseDetail();
        private void OnDestroy() => CloseDetail();
    }
}
