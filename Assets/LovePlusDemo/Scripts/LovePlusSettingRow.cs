using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    // Local controls for the extra settings. Values always come from the owner,
    // so displaying a saved value or refreshing a group never fires a change.
    internal sealed class LovePlusSettingRow
    {
        static readonly Color Ink = new Color32(39, 64, 73, 255);
        static readonly Color Teal = new Color32(11, 111, 109, 255);
        static readonly Color Pale = new Color32(222, 244, 240, 255);
        static readonly Color Gray = new Color32(102, 122, 130, 255);
        static readonly Color Line = new Color32(195, 213, 216, 255);
        internal readonly Button Button;
        readonly LovePlusRoundedRectGraphic surface;
        Action<bool, bool> display;
        bool? last;

        static RectTransform Rect(Transform parent, string id, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(id, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        static LovePlusRoundedRectGraphic Shape(RectTransform rect, float radius, Color color)
        {
            var shape = rect.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            shape.Configure(radius);
            shape.color = color;
            shape.raycastTarget = false;
            return shape;
        }

        static Text Caption(RectTransform root, Font font, string value, float x, float width, int size,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Rect(root, "Caption", x, 0, width, root.sizeDelta.y).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            label.supportRichText = false;
            label.fontSize = size;
            label.alignment = align;
            label.color = Ink;
            label.text = value;
            label.raycastTarget = false;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = size;
            return label;
        }

        LovePlusSettingRow(Transform parent, string id, float x, float y, float width, float height, Action click)
        {
            var root = Rect(parent, id, x, y, width, height);
            surface = Shape(root, 7, Color.white);
            surface.raycastTarget = true;
            Button = root.gameObject.AddComponent<Button>();
            Button.targetGraphic = surface;
            Button.onClick.AddListener(() => click());
        }

        internal void Set(bool value, bool animate = false)
        {
            if (last == value && animate) return;
            display(value, animate && last.HasValue);
            last = value;
        }

        internal static LovePlusSettingRow Switch(Transform parent, Font font, string title,
            float x, float y, float width, bool on, Action click, bool enabled = true, bool animate = false)
        {
            bool compact = width < 100;
            var row = new LovePlusSettingRow(parent, title, x, y, width, compact ? 27 : 31, click);
            var root = row.surface.rectTransform;
            if (!compact) Caption(root, font, title, -32, width - 82, 11);
            var status = Caption(root, font, "", width / 2 - (compact ? 47 : 57), 31, 10, TextAnchor.MiddleCenter);
            var track = Shape(Rect(root, "Track", width / 2 - (compact ? 17 : 23), 0, 28, 16), 8, Gray);
            var dot = Shape(Rect(track.transform, "Thumb", 0, 0, 12, 12), 6, Color.white).rectTransform;
            Coroutine slide = null;
            row.display = (active, move) =>
            {
                status.text = active ? "已开" : "已关";
                status.color = track.color = active ? Teal : Gray;
                float end = active ? 6 : -6;
                if (slide != null) row.Button.StopCoroutine(slide);
                if (move && Application.isPlaying && row.Button.isActiveAndEnabled)
                    slide = row.Button.StartCoroutine(Slide(dot, end));
                else dot.anchoredPosition = new Vector2(end, 0);
            };
            row.Button.interactable = enabled;
            if (!enabled) root.gameObject.AddComponent<CanvasGroup>().alpha = .52f;
            if (animate) row.Set(!on);
            row.Set(on, animate);
            return row;
        }

        static IEnumerator Slide(RectTransform dot, float end)
        {
            float start = dot.anchoredPosition.x;
            for (float t = 0; t < 1; t += Time.unscaledDeltaTime / .14f)
            {
                dot.anchoredPosition = new Vector2(Mathf.SmoothStep(start, end, t), 0);
                yield return null;
            }
            dot.anchoredPosition = new Vector2(end, 0);
        }

        internal static LovePlusSettingRow Choice(Transform parent, Font font, string id, string title,
            float x, float y, float width, bool selected, Action click, bool checkbox = false, float height = 31)
        {
            var row = new LovePlusSettingRow(parent, id, x, y, width, height, click);
            var root = row.surface.rectTransform;
            bool small = width < 70;
            float size = small ? 10 : 14;
            float radius = checkbox ? 3 : size / 2;
            var ring = Shape(Rect(root, "Indicator", (small ? 9 : 15) - width / 2, 0, size, size), radius, Color.white);
            var mark = Rect(ring.transform, "Selected", 0, 0, size, size);
            if (checkbox)
            {
                // Draw the tick even when the selected interface font lacks a check glyph.
                var a = Shape(Rect(mark, "Short", -3, -1, 5, 2), 1, Color.white);
                var b = Shape(Rect(mark, "Long", 1.5f, 0, 9, 2), 1, Color.white);
                a.transform.localRotation = Quaternion.Euler(0, 0, -45);
                b.transform.localRotation = Quaternion.Euler(0, 0, 48);
            }
            else Shape(Rect(mark, "Dot", 0, 0, size - 6, size - 6), radius, Teal);
            var text = Caption(root, font, title, small ? 7 : 11, width - (small ? 17 : 32), small ? 10 : 11);
            row.display = (value, _) =>
            {
                row.surface.color = value ? Pale : Color.white;
                row.surface.ConfigureBorder(7, 1, value ? Teal : Line);
                ring.ConfigureBorder(radius, 1, value ? Teal : Gray);
                ring.color = checkbox && value ? Teal : Color.white;
                mark.gameObject.SetActive(value);
                text.color = value ? Teal : Ink;
            };
            row.Set(selected);
            return row;
        }

        internal static LovePlusSettingRow[] Group(Transform parent, Font font, string id, string[] names,
            float x, float y, float width, int selected, Action<int> change, float height = 31)
        {
            var rows = new LovePlusSettingRow[names.Length];
            float step = (width + 3) / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                rows[i] = Choice(parent, font, id + " " + i, names[i], x + (i - (names.Length - 1) / 2f) * step,
                    y, step - 3, selected == i, () => change(index), height: height);
            }
            return rows;
        }

        internal static void Select(LovePlusSettingRow[] rows, int selected)
        {
            for (int i = 0; i < rows.Length; i++) rows[i].Set(i == selected);
        }

        internal static void Picker(Transform parent, Font font, string title, string value, float x, float y,
            float width, Action open, bool enabled)
        {
            var row = new LovePlusSettingRow(parent, title, x, y, width, 31, open);
            var root = row.surface.rectTransform;
            Caption(root, font, title, -width / 4 + 3, width / 2 - 12, 11);
            Caption(root, font, value, width / 4 - 9, width / 2 - 19, 11, TextAnchor.MiddleRight).color = Teal;
            Caption(root, font, "›", width / 2 - 10, 14, 15, TextAnchor.MiddleCenter).color = Teal;
            row.Button.interactable = enabled;
            if (!enabled) root.gameObject.AddComponent<CanvasGroup>().alpha = .52f;
        }
    }
}
