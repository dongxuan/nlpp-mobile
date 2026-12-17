using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    // Shared forward navigation for menus whose header and footer stay put.
    public sealed class LovePlusMenuSlide : MonoBehaviour
    {
        private const float Duration = .24f;
        private RectTransform[] rows;
        private Vector2[] origins;
        private RectTransform inputBlocker;
        private Coroutine animation;

        public static bool IsPlaying(Transform page) =>
            page != null && page.TryGetComponent<LovePlusMenuSlide>(out var slide) && slide.animation != null;

        public static void Play<T>(RectTransform page, Action openDestination) where T : Button
        {
            if (IsPlaying(page)) return;
            if (!Application.isPlaying || !page.gameObject.activeInHierarchy)
            {
                openDestination();
                return;
            }

            var slide = page.GetComponent<LovePlusMenuSlide>() ?? page.gameObject.AddComponent<LovePlusMenuSlide>();
            slide.rows = page.GetComponentsInChildren<T>().Select(button => (RectTransform)button.transform).ToArray();
            slide.origins = slide.rows.Select(row => row.anchoredPosition).ToArray();
            slide.inputBlocker ??= LovePlusInformationDialog.CreateModalLayer(page, "Menu Slide Input Blocker");
            slide.inputBlocker.SetAsLastSibling();
            slide.inputBlocker.gameObject.SetActive(true);
            slide.animation = slide.StartCoroutine(slide.MoveRows(page.rect.height, openDestination));
        }

        private IEnumerator MoveRows(float distance, Action openDestination)
        {
            var startedAt = Time.realtimeSinceStartup;
            yield return null;
            for (var elapsed = Time.realtimeSinceStartup - startedAt; elapsed < Duration;
                elapsed = Time.realtimeSinceStartup - startedAt)
            {
                var offset = Vector2.up * (distance * Mathf.SmoothStep(0, 1, elapsed / Duration));
                for (var index = 0; index < rows.Length; index++)
                    rows[index].anchoredPosition = origins[index] + offset;
                yield return null;
            }
            for (var index = 0; index < rows.Length; index++)
                if (rows[index] != null) rows[index].anchoredPosition = origins[index] + Vector2.up * distance;
            openDestination();
            var hostCanvas = GetComponentInParent<Canvas>();
            var screenTransition = LovePlusScreenTransition.ExistingForCanvas(hostCanvas);
            while (isActiveAndEnabled && screenTransition != null && screenTransition.IsRunning)
                yield return null;
            Restore();
        }

        private void OnDisable()
        {
            if (animation == null) return;
            StopCoroutine(animation);
            Restore();
        }

        private void Restore()
        {
            if (rows != null && origins != null)
            {
                var count = Math.Min(rows.Length, origins.Length);
                for (var index = 0; index < count; index++)
                    if (rows[index] != null) rows[index].anchoredPosition = origins[index];
            }
            if (inputBlocker != null) inputBlocker.gameObject.SetActive(false);
            animation = null;
            rows = null;
            origins = null;
        }
    }
}
