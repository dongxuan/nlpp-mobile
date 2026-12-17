using System;
using UnityEngine;
using UnityEngine.EventSystems;
namespace LovePlus.Demo
{
    public sealed class LovePlusPhotographyViewDrag : MonoBehaviour, IDragHandler
    {
        public Action<Vector2> Drag;
        public void OnDrag(PointerEventData data)
        {
            var content = LovePlusSafeArea.ContentCanvasFor(transform);
            if (content == null) return;
            var width = ((RectTransform)content.transform).rect.width * content.rootCanvas.scaleFactor;
            if (width > 0) Drag?.Invoke(data.delta / width);
        }
    }
}
