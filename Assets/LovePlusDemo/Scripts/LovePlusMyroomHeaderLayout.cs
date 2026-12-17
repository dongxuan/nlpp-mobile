using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Shared portrait-header geometry in the existing 240px logical canvas.</summary>
    internal static class LovePlusMyroomHeaderLayout
    {
        internal const float Height = 22f;
        internal static readonly Vector2 MailIconSize = new Vector2(34, 27.2f);

        // Only the decorative background may extend above the safe edge.
        internal static void ExtendAbove(Transform header)
        {
            var strip = new GameObject("Header Safe Extension", typeof(RectTransform)).AddComponent<Image>();
            strip.raycastTarget = false;
            var rect = strip.rectTransform;
            rect.SetParent(header, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, 0);
            rect.sizeDelta = new Vector2(0, 240);
            rect.anchoredPosition = Vector2.zero;
            DecorateInset(rect, true);
        }

        internal static void DecorateInset(RectTransform strip, bool hasIcon = false)
        {
            var pattern = LovePlus.Content.LovePlusResources.Load<Texture2D>(
                "LovePlusDemo/UI/Myroom/common_BG_top240_00");
            if (pattern == null) return;
            // Mirror the heart and plus signs, leaving the central third clear.
            for (int side = hasIcon ? 1 : 0; side < 2; side++)
            {
                var art = new GameObject("Inset Pattern", typeof(RectTransform)).AddComponent<RawImage>();
                art.texture = pattern;
                art.raycastTarget = false;
                art.uvRect = side == 0 ? new Rect(1, 0, -1f/3, 1) : new Rect(2f/3, 0, 1f/3, 1);
                var rect = art.rectTransform;
                rect.SetParent(strip, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(side, 0);
                rect.sizeDelta = new Vector2(80, 20);
                rect.anchoredPosition = new Vector2(0, 2);
            }
        }

        internal static void StyleCaption(Text label)
        {
            label.alignment = TextAnchor.MiddleCenter;
            label.alignByGeometry = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
        }

        internal static Vector2 IconSize(string icon)
        {
            switch (icon)
            {
                case "scdule": case "tel": return new Vector2(32, 32);
                case "mail": return MailIconSize;
                case "option": return new Vector2(36, 36);
                // Enlarge both axes so the folded map retains its source ratio.
                case "map": return new Vector2(44, 44);
                default: return new Vector2(40, 40);
            }
        }

        internal static void PlaceIcon(RectTransform rect, Vector2 size, string icon = null)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(icon == "game" ? 0 : 2, icon == "web" ? 0 : -2);
            rect.sizeDelta = size;
            rect.GetComponentInParent<LovePlusSafeArea>(true)?.PinHeaderIcon(rect);
        }
    }
}
