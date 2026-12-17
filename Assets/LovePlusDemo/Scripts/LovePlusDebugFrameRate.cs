using System;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    internal sealed class LovePlusDebugFrameRate : MonoBehaviour
    {
        private const double SampleWindowSeconds = 1.0;
        private Text label;
        internal Func<Vector2Int> WorldSize;
        internal Func<int> WorldSamples, RequestedSamples;
        private int displayedRequest;
        private int displayedSamples, displayedTest;
        private Vector2Int displayedSize;
        private double previousFrameTime;
        private double elapsedSeconds;
        private double slowestFrameSeconds;
        private int frameCount;
        private int displayedFps = -1;
        private int displayedSlowestMilliseconds = -1;

        internal void ReserveFooter(bool visible)
        {
            ((RectTransform)transform).anchoredPosition = new Vector2(-4f, visible ? 34f : 3f);
        }

        internal static LovePlusDebugFrameRate Attach(RectTransform safeArea, bool initiallyVisible = true)
        {
            // A separate canvas keeps text changes out of the game UI's batches.
            var root = new GameObject("Debug Frame Rate", typeof(RectTransform), typeof(Canvas));
            var rect = (RectTransform)root.transform;
            rect.SetParent(safeArea, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-4f, 3f);
            rect.sizeDelta = new Vector2(198f, 12f);

            var canvas = root.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = short.MaxValue;

            var node = new GameObject("FPS Label", typeof(RectTransform), typeof(Text));
            var labelRect = (RectTransform)node.transform;
            labelRect.SetParent(rect, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;

            var label = node.GetComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 7;
            label.alignment = TextAnchor.LowerRight;
            label.color = Color.white;
            label.raycastTarget = false;
            label.text = "-- FPS";
            var outline = node.AddComponent<Outline>();
            outline.effectColor = Color.black;
            outline.effectDistance = new Vector2(0.6f, -0.6f);

            var overlay = root.AddComponent<LovePlusDebugFrameRate>();
            overlay.label = label;
            root.SetActive(initiallyVisible);
            if (initiallyVisible)
                Debug.Log("LOVEPLUS_FPS_OVERLAY_READY");
            return overlay;
        }

        private void OnEnable() => RestartSampling();

        private void OnApplicationPause(bool paused) => RestartSampling();

        private void RestartSampling()
        {
            previousFrameTime = Time.realtimeSinceStartupAsDouble;
            ResetWindow();
        }

        private void LateUpdate()
        {
            var now = Time.realtimeSinceStartupAsDouble;
            SampleFrame(now - previousFrameTime);
            previousFrameTime = now;
        }

        private void SampleFrame(double seconds)
        {
            if (seconds <= 0) return;
            frameCount++;
            elapsedSeconds += seconds;
            slowestFrameSeconds = Math.Max(slowestFrameSeconds, seconds);
            if (elapsedSeconds < SampleWindowSeconds) return;

            var fps = Mathf.RoundToInt((float)(frameCount / elapsedSeconds));
            var slowestMilliseconds = Mathf.RoundToInt((float)(slowestFrameSeconds * 1000));
            var size = WorldSize?.Invoke() ?? Vector2Int.zero;
            int requested = RequestedSamples?.Invoke() ?? 1;
            int samples = WorldSamples?.Invoke() ?? 1;
            int test = (int)Shader.GetGlobalFloat("_LovePlusDiagnostic");
            if (requested != displayedRequest || test != displayedTest || samples != displayedSamples || fps != displayedFps || slowestMilliseconds != displayedSlowestMilliseconds || size != displayedSize)
            {
                displayedTest = test;
                displayedRequest = requested;
                displayedSamples = samples;
                displayedSize = size;
                var dimensions = size == Vector2Int.zero
                    ? (requested > 1 ? " | " + LovePlusWorldResolution.SampleLabel(requested, samples) : "")
                    : $" | 3D {size.x}x{size.y} {LovePlusWorldResolution.SampleLabel(requested, samples)}";
                var prefix = test > 0 ? $"[T{test}] " : "";
                label.text = $"{prefix}{fps} FPS | max {slowestMilliseconds} ms{dimensions}";
                displayedFps = fps;
                displayedSlowestMilliseconds = slowestMilliseconds;
            }
            ResetWindow();
        }

        private void ResetWindow()
        {
            frameCount = 0;
            elapsedSeconds = 0;
            slowestFrameSeconds = 0;
        }
    }
}
