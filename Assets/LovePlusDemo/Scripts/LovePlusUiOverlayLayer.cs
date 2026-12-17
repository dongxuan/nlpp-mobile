using System;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public static class LovePlusUiOverlayLayer
    {
        // Safe-area children must render and receive input above the later HUD siblings.
        public static void Apply(GameObject root, Canvas owner = null)
        {
            owner ??= LovePlusSafeArea.ContentCanvasFor(root.transform.parent);
            if (!root.TryGetComponent<Canvas>(out var overlay))
                overlay = root.AddComponent<Canvas>();
            if (!root.TryGetComponent<GraphicRaycaster>(out _))
                root.AddComponent<GraphicRaycaster>();
            if (root.TryGetComponent<DeferredSorting>(out var deferred) || !overlay.isActiveAndEnabled)
            {
                if (deferred == null) deferred = root.AddComponent<DeferredSorting>();
                deferred.Bind(overlay, owner);
            }
            else SetOrder(overlay, owner);
        }

        private static void SetOrder(Canvas overlay, Canvas owner)
        {
            overlay.overrideSorting = true;
            overlay.sortingOrder = owner.sortingOrder + 1;
        }

        // An inactive Canvas silently drops overrideSorting before it has
        // registered its parent. Apply the order once the hierarchy is live.
        [ExecuteAlways]
        private sealed class DeferredSorting : MonoBehaviour
        {
            private Canvas overlay;
            private Canvas owner;

            public void Bind(Canvas target, Canvas source)
            {
                overlay = target;
                owner = source;
                if (isActiveAndEnabled) Refresh();
            }

            private void OnEnable() => Refresh();

            private void Refresh()
            {
                if (overlay != null && owner != null) SetOrder(overlay, owner);
            }
        }

        // Overlay canvases sit above the scenario screen-fade overlay; synchronize
        // their visibility with active screen fades so menus do not pop over black.
        public static void BindScreenFade(GameObject root, Func<float> getOverlayAlpha)
        {
            if (root == null || getOverlayAlpha == null) return;
            if (!root.TryGetComponent<ScreenFadeSynchronizer>(out var sync))
                sync = root.AddComponent<ScreenFadeSynchronizer>();
            sync.Bind(getOverlayAlpha);
        }

        private sealed class ScreenFadeSynchronizer : MonoBehaviour
        {
            private CanvasGroup group;
            private Func<float> overlayAlpha;

            public void Bind(Func<float> getOverlayAlpha)
            {
                overlayAlpha = getOverlayAlpha;
                if (!TryGetComponent(out group))
                    group = gameObject.AddComponent<CanvasGroup>();
                Refresh();
            }

            private void OnEnable() => Refresh();

            private void LateUpdate() => Refresh();

            private void Refresh()
            {
                if (group == null || overlayAlpha == null) return;
                var cover = Mathf.Clamp01(overlayAlpha());
                var visibleAlpha = 1f - cover;
                var interactive = cover < 0.15f;
                if (!Mathf.Approximately(group.alpha, visibleAlpha))
                    group.alpha = visibleAlpha;
                if (group.interactable != interactive)
                    group.interactable = interactive;
                if (!group.blocksRaycasts)
                    group.blocksRaycasts = true;
            }
        }
    }
}
