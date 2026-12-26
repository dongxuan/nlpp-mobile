using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private Button CreateTownMapLabel(Transform parent, string title, bool isNew, bool area, Action action, int placeKind = 0)
        {
            return townMapView.CreateLabel(parent, title, isNew, area, action, placeKind);
        }

        private TownMapMarker CreateTownMapMarker(Button button, float[] originalPosition, LovePlusLoverTownMap.Entry row = null)
        {
            return new TownMapMarker { Rect = (RectTransform)button.transform, Position = originalPosition, Row = row };
        }

        private void LayoutTownMapMarkers()
        {
            var viewport = ((RectTransform)townMapPresentation.transform).rect;
            var bounds = townMapView.MarkerBounds;
            var occupied = new List<Rect>(townMapView.ReservedAreas());
            // Only an open message can move place labels. Reserve its full text box
            // first so the reply stays readable at the edges and during a zoom.
            TownMapMarker open = null;
            foreach (var marker in townMapSpeechMarkers)
            {
                if (townMapSpeechUi == null || !townMapSpeechUi.TryExpandedBounds(marker.Rect, out var bubble)) continue;
                open = marker;
                var anchor = townMapPresentation.Project(marker.Position);
                var preferred = anchor + Vector2.up * (bubble.height * .5f + 2);
                var visible = marker.Visible && viewport.Contains(anchor);
                if (visible && LovePlusTownMapLabelLayout.TryPlace(preferred, bubble.size, bounds, occupied, out var placed))
                {
                    marker.Rect.anchoredPosition = placed - bubble.center;
                    occupied.Add(new Rect(placed - bubble.size * .5f, bubble.size));
                }
                marker.Rect.gameObject.SetActive(visible);
                break;
            }
            var selected = townMapSelection != null ? townMapView.SelectedLabel : null;
            // Keep the selected label available as the card's anchor while zooming, and place
            // directional neighbour area-jump arrows (Row == null) before ordinary spot pills
            // so edge indicators like 十羽野 stay at their authentic geographic edge.
            foreach (var marker in townMapMarkers
                .OrderByDescending(marker => marker.Rect == selected)
                .ThenByDescending(marker => marker.Row == null))
            {
                var anchor = townMapPresentation.Project(marker.Position);
                var visible = marker.Visible && viewport.Contains(anchor);
                marker.Rect.gameObject.SetActive(visible);
                if (!visible) continue;
                var size = marker.Rect.sizeDelta;
                var preferred = anchor + new Vector2(0, size.y / 2 + 2);
                if (!LovePlusTownMapLabelLayout.TryPlace(preferred, size, bounds, occupied, out var label))
                {
                    marker.Rect.gameObject.SetActive(false);
                    continue;
                }
                marker.Rect.anchoredPosition = label;
                occupied.Add(new Rect(label - size / 2, size));
            }
            foreach (var marker in townMapSpeechMarkers)
            {
                if (marker == open) continue;
                var anchor = townMapPresentation.Project(marker.Position);
                var visible = marker.Visible && viewport.Contains(anchor);
                marker.Rect.gameObject.SetActive(visible);
                if (!visible) continue;
                var size = marker.Rect.sizeDelta;
                var preferred = anchor + Vector2.up * (size.y * .5f + 2);
                if (!LovePlusTownMapLabelLayout.TryPlace(preferred, size, bounds, occupied, out var placed))
                    placed = preferred;
                marker.Rect.anchoredPosition = placed;
                occupied.Add(new Rect(placed - size * .5f, size));
            }
        }
    }
}
