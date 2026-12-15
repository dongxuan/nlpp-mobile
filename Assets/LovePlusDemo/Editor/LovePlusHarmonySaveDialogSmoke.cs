#if UNITY_OPENHARMONY
using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using LovePlus.Scenario;

namespace LovePlus.Demo.Editor
{
    // Exercise the real modal and button callbacks without opening a player save.
    public static class LovePlusHarmonySaveDialogSmoke
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void CheckViewport(Canvas device, Canvas content, GameObject page)
        {
            page.SetActive(false);
            var menu = new GameObject("Menu", typeof(RectTransform));
            menu.transform.SetParent(page.transform, false);
            LovePlusUiOverlayLayer.Apply(menu);
            var layer = menu.GetComponent<Canvas>();
            for (int i = 0; i < 2; ++i)
            {
                page.SetActive(true);
                Check(layer.overrideSorting && layer.sortingOrder > content.sortingOrder &&
                    menu.GetComponent<GraphicRaycaster>() != null, "Inactive menu failed to rise above the HUD");
                if (i == 0) page.SetActive(false);
            }
            var transition = LovePlusScreenTransition.ForCanvas(content);
            Check(transition == LovePlusScreenTransition.ForCanvas(layer) &&
                transition == device.GetComponent<LovePlusScreenTransition>() &&
                device.GetComponentsInChildren<LovePlusScreenTransition>(true).Length == 1,
                "Nested canvases split the transition state");

            var drag = menu.AddComponent<LovePlusPhotographyViewDrag>();
            var panel = (RectTransform)content.transform;
            var received = Vector2.zero;
            drag.Drag = delta => received = delta;
            foreach (float fraction in new[] { 1f, .5f, .19f })
            {
                panel.anchorMin = Vector2.zero;
                panel.anchorMax = new Vector2(fraction, 1f);
                Canvas.ForceUpdateCanvases();
                float width = panel.rect.width * device.scaleFactor;
                Check(width > 0, "Missing portrait width");
                received = Vector2.zero;
                drag.OnDrag(new PointerEventData(null) { delta = new Vector2(width * .25f, 0) });
                Check(Mathf.Abs(received.x - .25f) < .001f, "Photo drag used device width");
            }

            var area = new Rect(100, 200, 240, 525);
            var inside = area.center;
            var outside = new Vector2(90, 300);
            var sink = page.AddComponent<UnityScenarioTouchSink>();
            sink.AcceptsPointer = area.Contains;
            sink.ConfigureProcessInput(() => false, () => false, () => true, null, () => 0);
            var wait = sink.CreateTouchWaitTicket(1000);
            sink.FeedEditorPointerBegan(outside);
            Check(!sink.IsComplete(wait), "Margin tap completed a touch wait");
            sink.FeedEditorPointerBegan(inside);
            Check(sink.IsComplete(wait) && sink.GetLastTouchStatus() == 3, "Valid background tap lost");

            int hits = 0, interruptions = 0;
            var input = page.AddComponent<UnityRenewalSkinshipInput>();
            input.SetEditorSamples(true);
            input.AcceptsPointer = area.Contains;
            input.Begin(p => { hits++; return 1; }, _ => { }, () => { }, () => interruptions++);
            input.FeedEditorSample(true, false, outside);
            input.FeedEditorSample(true, false, inside);
            input.FeedEditorSample(false, true, inside);
            Check(hits == 0 && !input.Held, "Drag from a margin claimed input");
            input.FeedEditorSample(true, false, inside);
            Check(hits == 1 && input.Pressed, "Valid touch rejected");
            input.FeedEditorSample(false, true, outside);
            Check(!input.Held && interruptions == 1 && hits == 1, "Outside release counted as a hit");
            input.FeedEditorSample(false, false, inside);
            input.FeedEditorSample(true, false, inside);
            Check(input.Pressed && hits == 2, "Input stuck after interruption");
            input.End();
        }

        public static void Run()
        {
            var device = new GameObject("Device", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            try
            {
                var root = device.GetComponent<Canvas>();
                root.renderMode = RenderMode.ScreenSpaceOverlay;
                root.sortingOrder = 10;
                var display = device.AddComponent<LovePlusHarmonyDisplay>();
                var content = display.Initialize(device.GetComponent<CanvasScaler>(), Color.white);
                Check(content.overrideSorting && content.sortingOrder > root.sortingOrder, "Missing sorted portrait canvas");
                var page = new GameObject("Page", typeof(RectTransform), typeof(Canvas));
                page.transform.SetParent(content.transform, false);
                var controls = new GameObject("Room controls", typeof(RectTransform));
                controls.transform.SetParent(page.transform, false);
                var dialog = device.AddComponent<LovePlusMyroomSaveDialog>();
                int writes = 0, returns = 0;
                page.SetActive(false);
                dialog.Initialize(page.transform, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),
                    () => { writes++; return true; }, () => returns++, null, controls);
                page.SetActive(true);
                var backdrop = new GameObject("Late backdrop", typeof(RectTransform), typeof(Image));
                backdrop.transform.SetParent(content.transform, false);
                dialog.Show();
                var popup = content.GetComponentInChildren<LovePlusInformationDialog>();
                Check(popup != null && popup.transform.parent.parent == content.transform,
                    "Confirmation is outside the playable canvas");
                Check(popup.transform.parent.GetSiblingIndex() > backdrop.transform.GetSiblingIndex() &&
                    popup.GetComponentInParent<GraphicRaycaster>() == content.GetComponent<GraphicRaycaster>() &&
                    content.GetComponent<GraphicRaycaster>() != null && !controls.activeSelf,
                    "Modal is behind the backdrop or unable to receive input");
                popup.CancelButton.onClick.Invoke();
                Check(controls.activeSelf && !dialog.IsVisible && writes == 0 && returns == 0, "Cancel did not restore room");
                dialog.Show();
                popup.ConfirmButton.onClick.Invoke();
                Check(dialog.Stage == LovePlusMyroomSaveDialogStage.ReturnConfirmation, "Second confirmation is missing");
                popup.CancelButton.onClick.Invoke();
                Check(controls.activeSelf && !dialog.IsVisible && writes == 1 && returns == 0, "Save and stay failed");
                dialog.Show();
                popup.ConfirmButton.onClick.Invoke();
                popup.ConfirmButton.onClick.Invoke();
                Check(controls.activeSelf && !dialog.IsVisible && writes == 2 && returns == 1, "Save and return failed");
                Debug.Log("LOVEPLUS_HARMONY_SAVE_DIALOG_OK");
                CheckViewport(root, content, page);
                Debug.Log("LOVEPLUS_HARMONY_VIEWPORT_OK");
            }
            finally { UnityEngine.Object.DestroyImmediate(device); }
        }
    }
}
#endif
