using System;
using System.Collections.Generic;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Full original month view, in stable 256-pixel logical coordinates.
    /// Calendar rules and photograph storage are supplied by the host.</summary>
    public sealed class LovePlusOriginalCalendarUi : MonoBehaviour
    {
        public const float Height = 278;
        // A day touch is distinct from month navigation changing the cursor.
        // Calendar3 accepts directly; telephone calendars keep their OK button.
        public event Action<DateTime> DateActivated;
        private sealed class Cell
        {
            public DateTime Date;
            public LovePlusLoverCalendarPresentation.Day Day;
            public RectTransform Icon;
            public int EventIndex;
        }

        private sealed class DateTouch : MonoBehaviour, IPointerDownHandler, IPointerEnterHandler, IPointerUpHandler
        {
            public LovePlusOriginalCalendarUi Owner;
            public Button Button;
            public DateTime Date;
            private int? pointerId;
            private bool changed;

            public void OnPointerDown(PointerEventData pointer)
            {
                if (!CanSelect(pointer) || pointerId.HasValue) return;
                pointerId = pointer.pointerId;
                changed = Owner.SelectDateFromInput(Date);
            }

            public void OnPointerEnter(PointerEventData pointer)
            {
                var pressed = pointer.pointerPress?.GetComponent<DateTouch>();
                if (pressed != null && pressed.Owner == Owner && pressed.pointerId == pointer.pointerId && CanSelect(pointer))
                    pressed.changed |= Owner.SelectDateFromInput(Date);
            }

            public void OnPointerUp(PointerEventData pointer)
            {
                if (pointer.button != PointerEventData.InputButton.Left || pointerId != pointer.pointerId) return;
                pointerId = null;
                var target = pointer.pointerCurrentRaycast.gameObject?.GetComponentInParent<DateTouch>();
                // Native 30d8d4 consumes the flag set by a changed date.
                if (changed && target != null && target.Owner == Owner && target.CanSelect(pointer))
                    Owner.PlayDateAccepted();
            }

            private void OnDisable() => pointerId = null;

            private bool CanSelect(PointerEventData pointer) =>
                pointer.button == PointerEventData.InputButton.Left && Button.IsActive() && Button.IsInteractable();
        }
        private readonly List<Cell> cells = new List<Cell>();
        private LovePlusOriginalLayoutUi art;
        private LovePlusLoverCalendarMonth month;
        private DateTime today;
        private Font font;
        private Func<DateTime, LovePlusLoverCalendarPresentation.Day> resolve;
        private Action<DateTime> selected;
        private Action photographs;
        private Action<uint> playSound;
        private Func<DateTime, bool> hasPhotographs;
        private RectTransform body;
        private RectTransform cursor;
        private Text eventText;
        private Button previous;
        private Button next;
        private Button photo;
        private bool restricted;
        private bool showTopPhotoButton = true;
        private double rotationTicks;
        public DateTime SelectedDate => month.SelectedDate;
        internal Func<DateTime, bool> HasPromise { get; set; }

        public void Initialize(Font uiFont, LovePlusLoverCalendarMonth navigation, DateTime observedDate,
            Func<DateTime, LovePlusLoverCalendarPresentation.Day> resolveDay, Action<DateTime> onSelected,
            Func<DateTime, bool> hasPhotos, Action showPhotos, bool restricted = false, Action<uint> playSound = null,
            bool showTopPhotoButton = true)
        {
            if (art != null) throw new InvalidOperationException("Calendar already initialized.");
            font = uiFont;
            month = navigation ?? throw new ArgumentNullException(nameof(navigation));
            today = observedDate.Date;
            resolve = resolveDay ?? throw new ArgumentNullException(nameof(resolveDay));
            selected = onSelected;
            this.restricted = restricted;
            this.showTopPhotoButton = showTopPhotoButton;
            this.playSound = playSound;
            photographs = showPhotos;
            hasPhotographs = hasPhotos;
            RebuildMonth();
        }

        private void RebuildMonth()
        {
            if (body != null)
            {
                body.gameObject.SetActive(false);
                LovePlusOriginalLayoutUi.DisposeObject(body.gameObject);
            }
            cells.Clear();
            rotationTicks = 0;
            // Preserve every native coordinate, adding room above the toolbar.
            body = LovePlusOriginalLayoutUi.Rect("Month", transform, new Vector2(0, -8), new Vector2(256, 270));
            body.anchorMin = body.anchorMax = new Vector2(.5f, 1);
            art = body.gameObject.AddComponent<LovePlusOriginalLayoutUi>();
            art.ResourceRoot = "LovePlusDemo/UI/Calendar/";
            // The original frame's high right shoulder shares space with the
            // controls. Left controls remain wholly above the lower header edge.
            var frame = art.Part("Pts_Calendar_M_Frame", body, new Vector2(0, -160), name => name != "Tex_Font" && name != "Pic_M_Frame01");
            var headerBlue = new Color32(189, 192, 220, 255);
            art.SetPaneRgb(frame, "Com_BG_White0_00", headerBlue);
            art.SetPaneRgb(frame, "Com_BG_White0_01", headerBlue);
            art.SetPaneRgb(frame, "Com_BG_White0_02", headerBlue);
            art.SetPaneRgb(frame, "Com_Win_White_00", headerBlue);
            // Split the original atlas into its 37 authored circles. This
            // permits one HD circle to be sampled at every original position,
            // avoiding generated-sheet spacing drift without editing originals.
            for (var i = 0; i < 37; i++)
                art.AtlasPicture("Day backing " + i, body, "Scd_Calendar_Frm01",
                    new Rect(2 + i % 7 * 34, 167 - i / 7 * 33, 32, 32), Center(i));
            eventText = Label("Selected event", frame, "", new Vector2(34, -83), new Vector2(150, 19), 12, TextAnchor.MiddleLeft);
            BoldPicture("Week header", body, "Scd_Calendar_Week01",
                new Vector2(0f, -54f), new Vector2(256f, 16f), 0.9f);
            BoldPicture("Month number", body, "Scd_Calendar_Month" + month.Month.Month.ToString("00"),
                new Vector2(month.Month.Month < 10 ? 89.5f : 96.5f, -29.2f), new Vector2(25.5f, 25.5f), 4.2f);
            var monthObj = BoldPicture("Month decoration", body, "Scd_Calendar_Obj01",
                new Vector2(120f, -44.3f), new Vector2(16f, 16f), 0f);
            monthObj.color = new Color(1f, 1f, 1f, 128f / 255f);
            var year = month.Month.Year.ToString("0000");
            for (var i = 0; i < year.Length; i++)
                BoldPicture("Year " + i, body, "Scd_Calendar_AD" + year[i],
                    new Vector2(85f + i * 8f, -44.3f), new Vector2(16f, 16f), 2.5f);
            var dates = month.Cells();
            for (var i = 0; i < dates.Count; i++)
            {
                if (!dates[i].HasValue) continue;
                var date = dates[i].Value;
                var center = Center(i);
                var day = resolve(date);
                if (day.Marks.ShowDiaryFrame)
                    art.Part("Pts_Calendar_RockFrame", body, center);
                if (day.Frame >= 0)
                {
                    var tint = art.Part("Pts_Calendar_D_Frame", body, center);
                    art.Pose(tint, "Pts_Calendar_D_Frame_Tag_Act" + day.Frame.ToString("00"));
                }
                if (date == today)
                    art.Picture("Today", body, "Scd_Calendar_DayCur", center, new Vector2(40, 40));
                if (day.Marks.BadgeVariant >= 0)
                {
                    var marker = art.Part("Pts_Calendar_RockObj", body, center + new Vector2(0, -12));
                    art.Pose(marker, "Pts_Calendar_RockObj_Tag_Act" + day.Marks.BadgeVariant.ToString("00"));
                }
                var number = art.Part("Pts_Calendar_Day", body, center + new Vector2(0, 10));
                art.Pose(number, "Pts_Calendar_Day_Tag_Act" + (date.Day - 1).ToString("00"));
                var cell = new Cell { Date = date, Day = day };
                cell.Icon = art.Picture("Event " + date.ToString("yyyy-MM-dd"), body,
                    IconName(day.Events.Count == 0 ? -1 : day.Events[0].IconIndex),
                    center + new Vector2(0, -6), new Vector2(24, 24));
                cell.Icon.gameObject.SetActive(day.Events.Count > 0 && day.Events[0].IconIndex >= 0);
                cells.Add(cell);
                var hit = LovePlusOriginalLayoutUi.Rect("Date " + date.ToString("yyyy-MM-dd"), body, center, new Vector2(34, 33));
                var button = LovePlusOriginalLayoutUi.Hit(hit, () =>
                {
                    if (SelectDateFromInput(date)) PlayDateAccepted();
                });
                if (playSound != null)
                {
                    var touch = button.gameObject.AddComponent<DateTouch>();
                    touch.Owner = this;
                    touch.Button = button;
                    touch.Date = date;
                }
            }
            cursor = art.Part("Pts_Calendar_SelCur", body, SelectedCenter());
            art.Play(cursor, "Pts_Calendar_SelCur_Tag_Act01");
            // The animated ring crosses the corner of the selected date.
            if (!restricted && HasPromise != null)
                for (var i = 0; i < dates.Count; i++)
                    if (dates[i].HasValue && HasPromise(dates[i].Value))
                        LovePlusPromiseMarkers.MarkDay(body, font, Center(i));
            if (restricted)
            {
                previous = CreateAppointmentMonthArrow(false, -25);
                next = CreateAppointmentMonthArrow(true, 40);
            }
            else
            {
                previous = ArtButton("Previous month", "Scd_Calendar_Arrow", new Vector2(-109, -12), new Vector2(24, 24), () => MoveMonth(-1));
                next = ArtButton("Next month", "Scd_Calendar_Arrow_R01", new Vector2(-25, -12), new Vector2(24, 24), () => MoveMonth(1));
                ArtButton("Today button", "Scd_Change_Btn03_Off", new Vector2(-67, -12), new Vector2(56, 28), () =>
                {
                    if (playSound != null && month.SelectedDate == today) return;
                    playSound?.Invoke(0x0100032du);
                    Today();
                });
                photo = showTopPhotoButton
                    ? ArtButton("Photographs", "Scd_Change_Btn06_Off", new Vector2(17, -12), new Vector2(42, 28), () =>
                    {
                        playSound?.Invoke(0x0100032du);
                        photographs?.Invoke();
                    })
                    : null;
            }
            BindPress(previous, () => playSound(0x01000319u));
            BindPress(next, () => playSound(0x01000319u));
            RefreshSelection();
        }

        private void BindPress(Button button, Action onPress)
        {
            if (playSound != null) LovePlusButtonPressSound.Bind(button, onPress);
        }

        private bool SelectDateFromInput(DateTime date)
        {
            if (this == null || !isActiveAndEnabled) return false;
            if (playSound != null && month.SelectedDate == date.Date)
            {
                DateActivated?.Invoke(date.Date);
                return false;
            }
            playSound?.Invoke(0x01000319u);
            SelectDate(date);
            DateActivated?.Invoke(date.Date);
            return true;
        }

        private void PlayDateAccepted() => playSound?.Invoke(0x0100031au);

        private Button CreateAppointmentMonthArrow(bool pointsRight, float x)
        {
            var side = pointsRight ? "R" : "L";
            var hit = LovePlusOriginalLayoutUi.Rect(pointsRight ? "Next month" : "Previous month",
                body, new Vector2(x, -12), new Vector2(34, 28));
            var partName = "Pts_Calendar_Arrow_" + side;
            var part = art.Part(partName, hit, Vector2.zero, pane => pane != "Pic_Arrow_" + side);
            var artwork = LovePlusOriginalLayoutUi.Rect("Artwork", art.Pane(part, "Nul_Arrow_" + side),
                Vector2.zero, new Vector2(22, 22));
            var graphic = artwork.gameObject.AddComponent<LovePlusGalleryArrowGraphic>();
            graphic.Configure(pointsRight);
            graphic.raycastTarget = false;
            art.Play(part, partName + "_Tag_Act01");
            var button = LovePlusOriginalLayoutUi.Hit(hit, () =>
            {
                if (this != null && isActiveAndEnabled) MoveMonth(pointsRight ? 1 : -1);
            });
            button.targetGraphic = graphic;
            return button;
        }

        private static string IconName(int icon) => icon < 0 ? "Scd_Calendar_icon00" : "Scd_Calendar_icon" + icon.ToString("00");
        private static Vector2 Center(int index) => new Vector2(-102 + index % 7 * 34, -77 - index / 7 * 33);
        private Vector2 SelectedCenter() => Center((int)month.Month.DayOfWeek + month.SelectedDate.Day - 1);

        public void SelectDate(DateTime date)
        {
            var oldMonth = month.Month;
            var oldDate = month.SelectedDate;
            month.SelectDate(date);
            if (month.Month != oldMonth) RebuildMonth();
            else
            {
                // Native30e338 resets the newly selected day's event index;
                // its icon catches up on the next shared rotation tick.
                if (oldDate != month.SelectedDate)
                {
                    var cell = cells.Find(value => value.Date == month.SelectedDate);
                    if (cell != null) cell.EventIndex = 0;
                }
                RefreshSelection();
            }
            selected?.Invoke(month.SelectedDate);
        }
        public void MoveMonth(int direction)
        {
            if (!month.MoveMonth(direction)) return;
            playSound?.Invoke(0x0100031au);
            RebuildMonth();
            selected?.Invoke(month.SelectedDate);
        }
        public void Today() => SelectDate(today);

        private void RefreshSelection()
        {
            cursor.anchoredPosition = SelectedCenter();
            previous.interactable = month.CanMovePrevious;
            next.interactable = month.CanMoveNext;
            if (restricted)
            {
                previous.transform.parent.gameObject.SetActive(month.CanMovePrevious);
                next.transform.parent.gameObject.SetActive(month.CanMoveNext);
            }
            else if (photo != null) photo.transform.parent.gameObject.SetActive(hasPhotographs?.Invoke(month.SelectedDate) == true);
            RefreshEventText();
        }
        private void RefreshEventText()
        {
            var cell = cells.Find(value => value.Date == month.SelectedDate);
            eventText.text = cell == null || cell.Day.Events.Count == 0 ? "" : cell.Day.Events[cell.EventIndex].Label;
        }
        // Original 30eba0 accumulates engine delta ticks then cycles every 60.
        // The host uses the existing UI animation clock's 60-tick second.
        public void AdvanceEventTicks(double ticks)
        {
            if (ticks < 0 || double.IsNaN(ticks) || double.IsInfinity(ticks)) throw new ArgumentOutOfRangeException(nameof(ticks));
            rotationTicks += ticks;
            if (rotationTicks < LovePlusLoverCalendarPresentation.RotationTicks) return;
            rotationTicks = 0; // Native resets the accumulator, discarding excess.
            const int steps = 1;
            foreach (var cell in cells)
            {
                var count = cell.Day.Events.Count;
                if (count <= 1) continue;
                cell.EventIndex = (int)((cell.EventIndex + steps) % count);
                var icon = cell.Day.Events[cell.EventIndex].IconIndex;
                cell.Icon.gameObject.SetActive(icon >= 0);
                if (icon >= 0) art.SetPicture(cell.Icon, IconName(icon));
            }
            RefreshEventText();
        }
        private void Update() { if (art != null) AdvanceEventTicks(Time.unscaledDeltaTime * 60d); }

        private Image BoldPicture(string name, Transform parent, string textureName, Vector2 position, Vector2 size, float hdDilateTexels)
        {
            var rect = LovePlusOriginalLayoutUi.Rect(name, parent, position, size);
            var image = rect.gameObject.AddComponent<BoldWhiteGlyphImage>();
            var tex = LovePlus.Content.LovePlusResources.Load<Texture2D>(art.ResourceRoot + textureName);
            if (tex != null)
                image.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), Vector2.one * .5f, 100f);
            image.raycastTarget = false;
            image.ConfigureHdDilation(hdDilateTexels);
            return image;
        }

        public Button ArtButton(string name, string texture, Vector2 center, Vector2 size, Action clicked)
        {
            var rect = LovePlusOriginalLayoutUi.Rect(name, body, center, size);
            var artwork = art.Picture("Artwork", rect, texture, Vector2.zero, size);
            // The original arrows are 29x28; keep circular art circular in
            // square touch targets. HD substitution retains this same aspect.
            artwork.GetComponent<Image>().preserveAspect = true;
            var button = LovePlusOriginalLayoutUi.Hit(rect, () => { if (this != null && isActiveAndEnabled) clicked(); });
            button.targetGraphic = artwork.GetComponent<Image>();
            return button;
        }
        private Text Label(string name, Transform parent, string text, Vector2 position, Vector2 size, int fontSize, TextAnchor anchor)
        {
            var rect = LovePlusOriginalLayoutUi.Rect(name, parent, position, size);
            var label = rect.gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font); label.text = text; label.fontSize = fontSize;
            label.color = new Color(.30f, .33f, .33f); label.alignment = anchor;
            label.raycastTarget = false; label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 8; label.resizeTextMaxSize = fontSize;
            return label;
        }

        private sealed class BoldWhiteGlyphImage : LovePlusHighDefinitionUiImage
        {
            private static readonly Dictionary<(int Id, int Millitexels), Texture2D> ProcessedCache =
                new Dictionary<(int, int), Texture2D>();

            private float dilateTexels;

            public void ConfigureHdDilation(float texels)
            {
                dilateTexels = Mathf.Max(0f, texels);
                SetAllDirty();
            }

            public override Texture mainTexture
            {
                get
                {
                    var resolved = base.mainTexture;
                    var original = sprite != null ? sprite.texture : null;
                    if (resolved == null || ReferenceEquals(resolved, original))
                        return resolved;
                    return GetOrBuildCleanBoldGlyph(resolved, dilateTexels);
                }
            }

            protected override void OnDestroy()
            {
                if (sprite != null)
                    LovePlusOriginalLayoutUi.DisposeObject(sprite);
                base.OnDestroy();
            }

            private static Texture2D GetOrBuildCleanBoldGlyph(Texture source, float radius)
            {
                var key = (source.GetInstanceID(), Mathf.RoundToInt(radius * 1000f));
                if (ProcessedCache.TryGetValue(key, out var cached) && cached != null)
                    return cached;

                var w = source.width;
                var h = source.height;
                var srcPixels = ReadPixelsSafe(source, w, h);
                var dstPixels = new Color32[w * h];
                var reach = Mathf.CeilToInt(radius + 0.5f);

                if (radius <= 0.01f)
                {
                    for (var i = 0; i < srcPixels.Length; i++)
                        dstPixels[i] = new Color32(255, 255, 255, srcPixels[i].a);
                }
                else
                {
                    // Precompute circular kernel weights once per texture
                    var offsets = new List<(int dx, int dy, float weight)>();
                    for (var dy = -reach; dy <= reach; dy++)
                    {
                        for (var dx = -reach; dx <= reach; dx++)
                        {
                            var dist = Mathf.Sqrt(dx * dx + dy * dy);
                            if (dist > radius + 0.5f) continue;
                            var weight = dist <= radius - 0.5f ? 1f : Mathf.Clamp01(radius + 0.5f - dist);
                            offsets.Add((dx, dy, weight));
                        }
                    }

                    for (var y = 0; y < h; y++)
                    {
                        var row = y * w;
                        for (var x = 0; x < w; x++)
                        {
                            var best = 0f;
                            for (var k = 0; k < offsets.Count; k++)
                            {
                                var (dx, dy, weight) = offsets[k];
                                var sx = x + dx;
                                var sy = y + dy;
                                if ((uint)sx >= (uint)w || (uint)sy >= (uint)h) continue;
                                var candidate = srcPixels[sy * w + sx].a * weight;
                                if (candidate > best)
                                {
                                    best = candidate;
                                    if (best >= 254.5f) break;
                                }
                            }
                            dstPixels[row + x] = new Color32(255, 255, 255,
                                (byte)Mathf.Clamp(Mathf.RoundToInt(best), 0, 255));
                        }
                    }
                }

                // Pure white RGB across all alpha=0 texels + mipmaps prevents Linear-space
                // dark bilinear fringes when downsampling 256x256 HD glyphs to mobile calendar size.
                var result = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true)
                {
                    name = source.name + "_BoldWhite",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear
                };
                result.SetPixels32(dstPixels);
                result.Apply(updateMipmaps: true, makeNoLongerReadable: true);
                ProcessedCache[key] = result;
                return result;
            }

            private static Color32[] ReadPixelsSafe(Texture source, int w, int h)
            {
                if (source is Texture2D tex2d && tex2d.isReadable)
                    return tex2d.GetPixels32();

                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active;
                var readable = new Texture2D(w, h, TextureFormat.RGBA32, false);
                try
                {
                    Graphics.Blit(source, rt);
                    RenderTexture.active = rt;
                    readable.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    readable.Apply();
                    return readable.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                    LovePlusOriginalLayoutUi.DisposeObject(readable);
                }
            }
        }
    }
}
