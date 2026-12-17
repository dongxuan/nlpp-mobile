using System;
using System.IO;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusBackgroundPresentationController
    {
        public const string SecondaryPatternPath = "LovePlusDemo/SceneEffects/Scr_Pettern";
        public const string SecondaryGroundPath = "LovePlusDemo/SceneEffects/BG_Grd_Parts_00";
        private RectTransform secondaryViewport;
        private CanvasGroup secondaryCanvasGroup;
        private RawImage secondaryPattern;
        private RawImage secondaryGround;
        private float secondaryHeight;
        private Func<bool> secondarySceneActive;
        private RectTransform secondaryTopHudAnchor;
        private RectTransform secondaryBottomHudAnchor;
        private Texture2D ownedSecondaryTexture;
        private short displayedSecondarySelector = -1;

        public void BindSecondaryBackgroundHudAnchors(RectTransform topBar, RectTransform bottomBar)
        {
            secondaryTopHudAnchor = topBar;
            secondaryBottomHudAnchor = bottomBar;
            RefreshSecondaryBackground();
        }

        public void BindSecondaryBackground(RectTransform safeArea, Func<bool> sceneActive, float height)
        {
            if (safeArea == null) throw new ArgumentNullException(nameof(safeArea));
            if (secondaryViewport != null) throw new InvalidOperationException("Secondary background already bound.");
            secondarySceneActive = sceneActive ?? throw new ArgumentNullException(nameof(sceneActive));
            secondaryHeight = height;
            var companion = new GameObject("Scenario Companion Background", typeof(RectTransform),
                typeof(RectMask2D), typeof(CanvasGroup));
            secondaryCanvasGroup = companion.GetComponent<CanvasGroup>();
            secondaryCanvasGroup.alpha = .25f;
            secondaryViewport = (RectTransform)companion.transform;
            secondaryViewport.SetParent(safeArea, false);
            secondaryViewport.SetAsFirstSibling();
            secondaryPattern = CreateCompanionImage("Background plane", secondaryViewport);
            secondaryGround = CreateCompanionImage("Ground layer", secondaryViewport);
            RefreshSecondaryBackground();
        }

        private static RawImage CreateCompanionImage(string label, RectTransform parent)
        {
            var child = new GameObject(label, typeof(RectTransform), typeof(RawImage));
            var image = child.GetComponent<RawImage>();
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            image.raycastTarget = false;
            return image;
        }

        public void AdvanceSecondaryBackground(ulong elapsedNanoseconds)
        {
            if (secondaryViewport == null) return;
            SecondaryBackground.AdvancePresentation(elapsedNanoseconds, true);
            RefreshSecondaryBackground();
        }

        private void RefreshSecondaryBackground()
        {
            if (secondaryViewport == null) return;
            var kind = SecondaryBackground.PresentedKind;
            var selector = SecondaryBackground.PresentedSelector;
            if (displayedSecondarySelector != selector)
            {
                displayedSecondarySelector = selector;
                RefreshSecondaryAssets(kind, selector);
            }

            // Use the existing HUD edges as mobile destinations for the two
            // logical surfaces. Align to the actual full-screen HUD bars (or root
            // canvas edges on notched/home-indicator devices) so safe-area insets
            // never float the companion strip above the bottom status bar or below
            // the top bar.
            var useTopEdge = SecondaryBackground.LowerLcdRequested;
            var top = useTopEdge ? 1f : 0f;
            secondaryViewport.anchorMin = new Vector2(0f, top);
            secondaryViewport.anchorMax = new Vector2(1f, top);
            secondaryViewport.pivot = new Vector2(.5f, top);
            var edgeOffsetY = ResolveSecondaryHudEdgeOffsetY(useTopEdge);
            secondaryViewport.anchoredPosition = new Vector2(0f, edgeOffsetY);
            secondaryViewport.sizeDelta = new Vector2(0f, secondaryHeight);
            // Solid fills belong to the separate original LCD. On a single
            // screen only companion artwork can overlay the full-bleed scene.
            var hasArtwork = kind is LovePlusSecondaryBackgroundKind.ScrollingPattern or
                LovePlusSecondaryBackgroundKind.NativeBackground;
            var visible = hasArtwork && isActiveAndEnabled && backgroundVisible && secondarySceneActive() &&
                secondaryPattern.texture != null;
            if (secondaryViewport.gameObject.activeSelf != visible)
                secondaryViewport.gameObject.SetActive(visible);
            if (!visible) return;

            var tiled = kind == LovePlusSecondaryBackgroundKind.ScrollingPattern;
            var shake = SecondaryBackgroundVibrationOffset;
            var logicalWidth = secondaryViewport.rect.width + 6f;
            var minimumHeight = secondaryHeight + 4f;
            var patternHeight = tiled ? logicalWidth * LovePlusSecondaryBackgroundState.PatternHeight /
                LovePlusSecondaryBackgroundState.PatternWidth : minimumHeight;
            SetCompanionPlaneGeometry(secondaryPattern, shake, Mathf.Max(minimumHeight, patternHeight));
            // This adapter uses the portrait actor (+60=1), whose native
            // ground quad is 1024×244. The two quads share the same scale.
            SetCompanionPlaneGeometry(secondaryGround, shake, Mathf.Max(minimumHeight, logicalWidth * 244f / 1024f));
            secondaryPattern.uvRect = tiled
                ? new Rect(SecondaryBackground.PatternX / LovePlusSecondaryBackgroundState.PatternPeriod,
                    SecondaryBackground.PatternY / LovePlusSecondaryBackgroundState.PatternPeriod,
                    LovePlusSecondaryBackgroundState.PatternWidth / LovePlusSecondaryBackgroundState.PatternPeriod,
                    LovePlusSecondaryBackgroundState.PatternHeight / LovePlusSecondaryBackgroundState.PatternPeriod)
                : new Rect(0f, 0f, 1f, 1f);
        }

        private static void SetCompanionPlaneGeometry(RawImage image, Vector2 offset, float height)
        {
            var rect = image.rectTransform;
            rect.anchorMin = new Vector2(0f, .5f);
            rect.anchorMax = new Vector2(1f, .5f);
            rect.sizeDelta = new Vector2(6f, height);
            rect.anchoredPosition = offset;
        }

        private void RefreshSecondaryAssets(LovePlusSecondaryBackgroundKind kind, short selector)
        {
            ReleaseSecondaryTexture();
            secondaryGround.texture = null;
            secondaryGround.enabled = false;
            secondaryPattern.color = Color.white;
            secondaryPattern.texture = null;
            if (secondaryCanvasGroup != null) secondaryCanvasGroup.alpha = .25f;
            switch (kind)
            {
                case LovePlusSecondaryBackgroundKind.ScrollingPattern:
                    var patternTexture = LovePlusResources.Load<Texture2D>(SecondaryPatternPath);
                    secondaryPattern.texture = patternTexture;
                    secondaryGround.texture = LovePlusResources.Load<Texture2D>(SecondaryGroundPath);
                    // Authentic PICA200 LA8 Scr_Pettern already carries ~5% alpha (A=0..13/255);
                    // avoid multiplying it down to ~1.3% while keeping the ground shading at ~6% effective alpha.
                    var authenticTranslucentLa8 = patternTexture != null && patternTexture.isReadable &&
                        patternTexture.GetPixel(0, 0).a < .5f;
                    if (authenticTranslucentLa8 && secondaryCanvasGroup != null)
                        secondaryCanvasGroup.alpha = .85f;
                    // On the compact companion strip, retain the original light/depth
                    // gradient as shading without obscuring its moving texture.
                    secondaryGround.color = new Color(.5f, 1f, 1f, authenticTranslucentLa8 ? .07f : .24f);
                    secondaryGround.enabled = secondaryGround.texture != null;
                    break;
                case LovePlusSecondaryBackgroundKind.NativeBackground:
                    secondaryPattern.texture = LoadSecondaryImage(selector);
                    break;
            }
        }

        private Texture2D LoadSecondaryImage(short selector)
        {
            if (!database.TryResolve((uint)selector, 0u, out var resolved) ||
                resolved.Resource.status != "static_jpeg") return null;
            var resource = resolved.Resource;
            var imported = LovePlusResources.Load<Sprite>(resource.unity_resource_path);
            if (imported != null) return imported.texture;
            if (externalContent == null || !externalContent.TryGetVerifiedImagePath(resource.image_resource_id, out var path))
                return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(File.ReadAllBytes(path), true))
            {
                DestroySecondaryObject(texture);
                return null;
            }
            texture.wrapMode = TextureWrapMode.Clamp;
            ownedSecondaryTexture = texture;
            return texture;
        }

        private void ReleaseSecondaryTexture()
        {
            if (ownedSecondaryTexture == null) return;
            DestroySecondaryObject(ownedSecondaryTexture);
            ownedSecondaryTexture = null;
        }

        private float ResolveSecondaryHudEdgeOffsetY(bool useTopEdge)
        {
            var parent = secondaryViewport?.parent as RectTransform;
            if (parent == null) return 0f;
            var hudAnchor = useTopEdge ? secondaryTopHudAnchor : secondaryBottomHudAnchor;
            if (hudAnchor != null)
            {
                var barEdgeLocal = new Vector3(0f, useTopEdge ? hudAnchor.rect.yMax : hudAnchor.rect.yMin, 0f);
                var inParent = parent.InverseTransformPoint(hudAnchor.TransformPoint(barEdgeLocal));
                var parentEdgeY = useTopEdge ? parent.rect.yMax : parent.rect.yMin;
                return inParent.y - parentEdgeY;
            }
            var rootCanvas = LovePlusSafeArea.ContentCanvasFor(secondaryViewport);
            var canvasRect = rootCanvas != null ? rootCanvas.transform as RectTransform : null;
            if (canvasRect == null || canvasRect == parent) return 0f;
            var canvasEdgeLocal = new Vector3(0f, useTopEdge ? canvasRect.rect.yMax : canvasRect.rect.yMin, 0f);
            var canvasEdgeInParent = parent.InverseTransformPoint(canvasRect.TransformPoint(canvasEdgeLocal));
            var safeEdgeY = useTopEdge ? parent.rect.yMax : parent.rect.yMin;
            return canvasEdgeInParent.y - safeEdgeY;
        }

        private void DestroySecondaryBackground()
        {
            ReleaseSecondaryTexture();
            if (secondaryViewport != null) DestroySecondaryObject(secondaryViewport.gameObject);
            secondaryViewport = null;
            secondarySceneActive = null;
        }

        private static void DestroySecondaryObject(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
