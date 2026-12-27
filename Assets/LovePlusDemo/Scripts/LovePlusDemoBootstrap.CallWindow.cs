using System;
using System.Linq;
using LovePlus.Content;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        GameObject callWindow;
        RenderTexture callPreview;
        Material callPreviewMaterial;
        CommandBuffer callBlit;
        RawImage callImage;

        void FitCallPreview()
        {
            if (callImage == null) return;
            var frame = callImage.rectTransform.rect;
            var screen = ((RectTransform)canvas.transform).rect;
            if (screen.height <= 0 || frame.width <= 0) return;
            var ratio = screen.width / screen.height * frame.height / frame.width;
            if (ratio <= 0) return;
            var w = Mathf.Min(1, 1 / ratio);
            var h = Mathf.Min(1, ratio);
            callImage.uvRect = new Rect((1 - w) * .5f, (1 - h) * .62f, w, h);
        }

        // Keep the existing game camera, expressions, resolution settings and audio session.
        // The overlay only reads the local notebook. It cannot start another scene or send SMS.
        void ToggleCallWindow()
        {
            if (callWindow != null) { CloseCallWindow(); return; }
            if (!aiReady || aiRoomLink == null || worldCamera == null || aiVoiceInput?.IsRecording == true) return;
            try
            {
                var history = companionJournal.ReadForRoom(videoOwner.SlotName, aiGirl, videoOwner.LocalContentId);
                if (history.roomId != aiRoomLink.Id) return;
                if (pendingOwner == videoOwner && pendingGirl == aiGirl) pendingMemory?.MergeInto(history);
                var plans = history.life.notes.Where(n => n.Dated && !n.done).Select(n => n.Display).Take(12).ToArray();
                var messages = history.turns.Where(t => t.Reply.Length > 0).Reverse().Take(6).Reverse()
                    .Select(t => "你　" + t.sent + "\n" + CompanionName(aiGirl) + "　" + t.Reply).ToArray();
                var displayShader = LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/LiveLabDisplay");
                if (displayShader == null || !displayShader.isSupported)
                {
                    aiPanel.SetStatus("暂时无法打开小窗");
                    return;
                }
                // The camera's alpha carries native material data, so display only its RGB.
                callPreviewMaterial = new Material(displayShader);
                callPreview = new RenderTexture(256, Mathf.RoundToInt(256f * Screen.height / Mathf.Max(1, Screen.width)), 0);
                if (!callPreview.Create()) { CloseCallWindow(); return; }
                callBlit = new CommandBuffer { name = "Video call preview" };
                callBlit.Blit(BuiltinRenderTextureType.CameraTarget, callPreview);
                worldCamera.AddCommandBuffer(CameraEvent.AfterEverything, callBlit);

                callWindow = new GameObject("Call window", typeof(RectTransform), typeof(Image));
                var root = (RectTransform)callWindow.transform;
                root.SetParent(safeAreaRoot, false);
                root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.sizeDelta = Vector2.zero;
                callWindow.GetComponent<Image>().color = new Color32(239, 248, 248, 255);
                LovePlusUiOverlayLayer.Apply(callWindow);
                var preview = new GameObject("Video", typeof(RectTransform), typeof(RawImage), typeof(Button)).GetComponent<RawImage>();
                preview.texture = callPreview;
                preview.material = callPreviewMaterial;
                var rect = preview.rectTransform;
                rect.SetParent(root, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
                rect.anchoredPosition = new Vector2(-10, -10);
                rect.sizeDelta = new Vector2(76, 103);
                callImage = preview;
                FitCallPreview();
                preview.GetComponent<Button>().onClick.AddListener(CloseCallWindow);

                var viewport = new GameObject("Notebook", typeof(RectTransform), typeof(Image), typeof(RectMask2D),
                    typeof(ScrollRect)).GetComponent<ScrollRect>();
                viewport.transform.SetParent(root, false);
                var clip = (RectTransform)viewport.transform;
                clip.anchorMin = Vector2.zero; clip.anchorMax = Vector2.one;
                clip.offsetMin = new Vector2(14, 46); clip.offsetMax = new Vector2(-14, -126);
                viewport.GetComponent<Image>().color = Color.clear;
                viewport.horizontal = false; viewport.movementType = ScrollRect.MovementType.Clamped;
                var text = new GameObject("Entries", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                text.transform.SetParent(clip, false);
                LovePlusFonts.Bind(text, uiFont); text.fontSize = 11; text.lineSpacing = 1.18f;
                text.color = new Color32(40, 70, 78, 255); text.supportRichText = false;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                var content = text.rectTransform;
                content.anchorMin = new Vector2(0,1); content.anchorMax = Vector2.one;
                content.pivot = new Vector2(.5f,1); content.sizeDelta = Vector2.zero;
                viewport.content = content;
                content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                void Show(string[] items, string empty)
                {
                    text.text = items.Length == 0 ? empty : string.Join("\n\n", items);
                    Canvas.ForceUpdateCanvases();
                    viewport.StopMovement(); viewport.verticalNormalizedPosition = 1;
                }
                void Add(string label, int y, Action action)
                {
                    var b = LovePlusTexturedButton.Create(root, uiFont, label, label, Vector2.zero,
                        new Vector2(115, 32), action, fontSize: 11);
                    var t = (RectTransform)b.transform;
                    t.anchorMin = t.anchorMax = new Vector2(0, 1);
                    t.anchoredPosition = new Vector2(72, -y);
                }
                Add("我们的约定", 39, () => Show(plans, "暂时没有待办的约定。"));
                Add("最近的短信", 82, () => Show(messages, "暂时没有短信。"));
                var back = LovePlusTexturedButton.Create(root, uiFont, "Resume", "返回通话", Vector2.zero,
                    new Vector2(118, 30), CloseCallWindow, fontSize: 11);
                var button = (RectTransform)back.transform;
                button.anchorMin = button.anchorMax = new Vector2(.5f,0);
                button.anchoredPosition = new Vector2(0, 23);
                Show(plans, "暂时没有待办的约定。");
                aiPanel.Input.DeactivateInputField();
            }
            catch (Exception) { CloseCallWindow(); aiPanel.SetStatus("暂时无法打开小窗"); }
        }

        void CloseCallWindow()
        {
            callImage = null;
            if (callWindow != null) { callWindow.SetActive(false); Destroy(callWindow); callWindow = null; }
            if (callBlit != null)
            {
                if (worldCamera != null) worldCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, callBlit);
                callBlit.Release(); callBlit = null;
            }
            if (callPreview != null) { callPreview.Release(); Destroy(callPreview); callPreview = null; }
            if (callPreviewMaterial != null) { Destroy(callPreviewMaterial); callPreviewMaterial = null; }
        }
    }
}
