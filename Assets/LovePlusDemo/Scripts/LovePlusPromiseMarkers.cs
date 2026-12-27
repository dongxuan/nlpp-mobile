using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using static LovePlus.Demo.LovePlusOriginalLayoutUi;
using static LovePlus.Demo.LovePlusMyroomListStyle;

namespace LovePlus.Demo
{
    // Local reminders. No appointment, day slot, meal entitlement or outcome is created here.
    internal static class LovePlusPromiseMarkers
    {
        internal const float Height = 24f;
        static readonly Color Rose = new Color32(192, 50, 94, 255);
        static readonly Color Blush = new Color32(255, 232, 239, 255);

        internal static ILookup<DateTime, string> Confirmed(LovePlusCompanionLife life)
        {
            if (life == null) return null;
            var pairs = new List<(DateTime day, string text)>();
            foreach (var note in life.notes)
                if (note?.Dated == true && !string.IsNullOrWhiteSpace(note.text) && !note.done && !note.tentative &&
                    LovePlusCompanionLife.Note.ParseDay(note.target, out var day))
                    pairs.Add((day, note.text));
            return pairs.Count == 0 ? null : pairs.ToLookup(pair => pair.day, pair => pair.text);
        }

        internal static string MealLabel(IEnumerable<string> promises) => LovePlusDateMeal.Find(promises)?.Label;

        static Text Caption(Transform parent, Font font, string name, string value,
            Vector2 position, Vector2 size, int fontSize, Color color)
        {
            var label = Rect(name, parent, position, size).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font);
            label.supportRichText = false;
            label.text = value;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = fontSize;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 7;
            label.resizeTextMaxSize = fontSize;
            label.color = color;
            label.raycastTarget = false;
            return label;
        }

        internal static void MarkDay(Transform parent, Font font, Vector2 center)
        {
            var at = center + new Vector2(-11, 9);
            Rounded(parent, "Promise dot", at, new Vector2(11, 11), 5.5f, Rose);
            Caption(parent, font, "Promise mark", "约", at, new Vector2(11, 11), 8, Color.white);
        }

        internal static Action MarkChoice(LovePlusChoiceButton button, Font font, string label, bool stop)
        {
            // Parent under the moving visual, clear of both the title and number.
            var parent = button.Label.transform.parent;
            var badge = Rect("Choice hint", parent, new Vector2(40, 0), new Vector2(69, 17));
            Rounded(badge, stop ? "Destination promise" : "Meal promise", Vector2.zero, badge.sizeDelta, 8.5f, Blush);
            Caption(badge, font, stop ? "Destination promise text" : "Meal promise text", label, Vector2.zero, new Vector2(65, 16), 10, Rose);
            return () => badge.gameObject.SetActive(false);
        }

        internal static void MarkRestaurant(Button button, Font font) => MarkDestination(button, font, "可看看");

        internal static void MarkDestination(Button button, Font font, string marker)
        {
            var at = new Vector2(-31, 0);
            var title = (RectTransform)button.transform.Find("Label");
            title.anchoredPosition = new Vector2(13, 0);
            title.sizeDelta = new Vector2(55, title.sizeDelta.y);
            title.GetComponent<Text>().horizontalOverflow = HorizontalWrapMode.Wrap;
            Rounded(button.transform, "Restaurant tag", at, new Vector2(26, 12), 6, Rose);
            Caption(button.transform, font, marker == "可看看" ? "Restaurant lead" : "Destination lead", marker, at, new Vector2(25, 12), 7, Color.white);
        }

        internal static GameObject ConversationCard(RectTransform sheet, Font font, string speaker, string prompt,
            Action defer, Action reply, Action accept = null)
        {
            bool opening = reply != null;
            // Keep two full lines for longer questions. Short openings leave
            // more of the seated close-up visible on a 240-unit-wide screen.
            bool compact = opening && prompt.Length <= 18;
            float height = compact ? 44 : 58, controlsY = height / 2 - 14;
            var card = Rect(opening ? "Date opening" : "Meal invitation", sheet,
                new Vector2(0, height / 2 + 7), new Vector2(232, height));
            card.anchorMin = card.anchorMax = new Vector2(.5f, 1);
            Rounded(card, "Border", Vector2.zero, card.sizeDelta, 10, Blush);
            Rounded(card, "Paper", Vector2.zero, card.sizeDelta - Vector2.one * 3, 9, Color.white);
            Rounded(card, "Name plate", new Vector2(-86, controlsY), new Vector2(40, 16), 8, Rose);
            Caption(card, font, opening ? "Opening speaker" : "Meal speaker", speaker, new Vector2(-86, controlsY), new Vector2(36, 15), 10, Color.white);
            var line = Caption(card, font, opening ? "Opening line" : "Meal question", prompt,
                new Vector2(0, -10), new Vector2(210, compact ? 18 : 32), 11, Ink);
            line.resizeTextForBestFit = false;
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.alignment = TextAnchor.MiddleLeft;
            if (opening || accept != null)
            {
                var now = Rect(opening ? "Reply now" : "Accept stop", card, new Vector2(12, controlsY), new Vector2(62, 26));
                Rounded(now, "Pill", Vector2.zero, new Vector2(56, 18), 9, Rose);
                Caption(now, font, "Reply label", opening ? "接话" : "好啊", Vector2.zero, new Vector2(52, 17), 10, Color.white);
                Hit(now, () => { if (card != null && card.gameObject.activeInHierarchy) (reply ?? accept)(); });
            }
            var later = Rect(opening ? "Reply later" : "Meal later", card, new Vector2(79, controlsY), new Vector2(66, 26));
            Rounded(later, "Pill", Vector2.zero, new Vector2(59, 18), 9, Blush);
            Caption(later, font, "Later label", opening ? "等会儿" : "再逛逛", Vector2.zero, new Vector2(54, 17), 10, Rose);
            Hit(later, () =>
            {
                if (card == null || !card.gameObject.activeInHierarchy) return;
                defer();
                card.gameObject.SetActive(false);
            });
            return card.gameObject;
        }

        internal static GameObject SkipInvitationBeat(Transform card, Font font, Action skip)
        {
            var button = Rect("Skip invitation beat", card, new Vector2(-42, 15), new Vector2(40, 26));
            Caption(button, font, "Skip label", "跳过", Vector2.zero, new Vector2(36, 17), 9, Ink);
            Hit(button, skip);
            return button.gameObject;
        }

        internal static RectTransform Banner(Transform parent, Transform modalParent, Font font,
            DateTime day, IEnumerable<string> promises, bool today)
        {
            var lines = promises?.ToArray();
            if (lines == null || lines.Length == 0) return null;
            var bar = Rect("Promise banner", parent, Vector2.zero, new Vector2(224, Height));
            Rounded(bar, "Paper", Vector2.zero, bar.sizeDelta, 9, Blush);
            Rounded(bar, "Tag", new Vector2(-85, 0), new Vector2(48, 18), 7, Rose);
            Caption(bar, font, "Promise heading", today ? "今日约定" : "约定", new Vector2(-85, 0),
                new Vector2(46, 18), 10, Color.white);
            var preview = string.Join(" · ", lines);
            var elements = StringInfo.ParseCombiningCharacters(preview);
            if (elements.Length > 16) preview = preview.Substring(0, elements[15]).TrimEnd(' ', '·') + "…";
            var summary = Caption(bar, font, "Promise preview", preview,
                new Vector2(14, 0), new Vector2(136, 17), 10, Ink);
            summary.alignment = TextAnchor.MiddleLeft;
            Caption(bar, font, "Promise count", lines.Length > 1 ? lines.Length + "条" : "详情",
                new Vector2(96, 0), new Vector2(28, 18), 9, Rose);
            Hit(bar, () =>
            {
                var layer = LovePlusInformationDialog.CreateModalLayer(modalParent, "Promise details");
                var dialog = LovePlusInformationDialog.Create(layer, font, "Our promises", Vector2.zero,
                    day.ToString("M月d日") + " · 我们的约定");
                dialog.ShowAcknowledgement(string.Join("\n\n", lines), () =>
                {
                    layer.gameObject.SetActive(false);
                    DisposeObject(layer.gameObject);
                }, "关闭");
            });
            return bar;
        }
    }
}
