using System.Collections;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private static readonly string[] StoryFilterLabels =
        {
            "无相机滤镜",
            "柔焦 · 强", "柔焦 · 弱", "景深增强 · 强", "景深增强 · 弱", "HDR 增强 · 强", "HDR 增强 · 弱",
            "玩具相机 · 亮绿", "玩具相机 · 暗绿", "玩具相机 · 亮黄", "玩具相机 · 暗黄",
            "拍立得 · 标准", "拍立得 · 偏黄", "拍立得 · 偏蓝", "拍立得 · 偏红",
            "复古 · 浅棕", "复古 · 深棕", "复古 · 明亮黑白", "复古 · 暗调黑白"
        };
        private const float StoryZoomHandleTop = -46;
        private const float StoryZoomHandleBottom = -120;
        private enum StoryFocusPhase { Locked, Tracking, Confirming }

        private RectTransform storyPhotographyHeader;
        private Rect storyPhotographyHeaderSafeArea;
        private float storyPhotographyHeaderInset;
        private Text storyPhotographyFilm, storyPhotographyFilmCapacity;
        private Text storyPhotographyFilter;
        private Image storyFocusRing, storyFocusFrame, storyFocusPulse;
        private Sprite storyFocusRingGreen, storyFocusFrameGreen, storyFocusRingRed, storyFocusFrameRed;
        private Sprite storyFocusRingWhite, storyFocusFrameWhite;
        private Vector3 storyFocusGravityAnchor;
        private float storyFocusQuietSeconds;
        private float storyFocusConfirmSeconds;
        private StoryFocusPhase storyFocusPhase;
        private RawImage storyPhotographyThumbnail;
        private Texture2D storyPhotographyThumbnailTexture;
        private Coroutine storyPhotographyThumbnailRoutine;
        private Image storyZoomHandle, storyZoomBadge, storyZoomSound, storyBattery;
        private Sprite[] storyZoomBadges, storyZoomSounds, storyBatteryLevels;

        private static Sprite StoryHudSprite(string name) =>
            LovePlusResources.Load<Sprite>("LovePlusDemo/UI/StoryCamera/" + name);

        private static Sprite[] StoryHudFrames(string prefix, int start, int count)
        {
            var sprites = new Sprite[count];
            for (var i = 0; i < count; i++) sprites[i] = StoryHudSprite($"{prefix}{start + i:00}");
            return sprites;
        }

        private void ConfigureStoryPhotographyHud(LovePlusPhotographySession owner)
        {
            var root = loverPhotographyRoot.transform;
            var flash = CreateRectObject("Shutter Flash", root);
            flash.transform.SetAsFirstSibling();
            Stretch((RectTransform)flash.transform);
            storyPhotographyFlash = flash.AddComponent<Image>();
            storyPhotographyFlash.raycastTarget = false;
            storyPhotographyFlash.canvasRenderer.SetAlpha(0);

            var left = new Vector2(0, .75f);
            var middle = new Vector2(.5f, .5f);
            var bottom = new Vector2(.5f, 0);

            Image Icon(string name, string asset, Vector2 anchor, Vector2 position, Vector2 size)
            {
                var node = CreateRectObject(name, root);
                var image = node.AddComponent<Image>();
                image.sprite = StoryHudSprite(asset);
                image.raycastTarget = false;
                Place(image.rectTransform, anchor, position, size);
                return image;
            }
            static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
            {
                rect.anchorMin = rect.anchorMax = anchor;
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition = position;
                rect.sizeDelta = size;
            }
            Text Label(string name, string text, int size, Vector2 anchor, Vector2 position, Vector2 box,
                TextAnchor align)
            {
                var label = AddText(name, root, text, size, Color.white, Vector2.zero, box, align);
                Place(label.rectTransform, anchor, position, box);
                label.raycastTarget = false;
                var shadow = label.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0, 0, 0, .72f);
                shadow.effectDistance = new Vector2(.55f, -.65f);
                return label;
            }

            storyFocusRing = Icon("Focus ring", "Camera_Pnt02", middle, Vector2.zero, new Vector2(128, 128));
            storyFocusFrame = Icon("Focus frame", "Camera_Tgt01", middle, Vector2.zero, new Vector2(32, 32));
            storyFocusRingGreen = storyFocusRing.sprite;
            storyFocusFrameGreen = storyFocusFrame.sprite;
            storyFocusRingRed = StoryHudSprite("Camera_Pnt03");
            storyFocusFrameRed = StoryHudSprite("Camera_Tgt02");
            storyFocusRingWhite = StoryHudSprite("Camera_Pnt01");
            storyFocusFrameWhite = StoryHudSprite("Camera_Tgt00");
            storyFocusPulse = Icon("Focus locking ring", "Camera_Pnt02", middle, Vector2.zero, new Vector2(128, 128));
            storyFocusPulse.enabled = false;
            // The speaker's visible pixels start two units above the battery art.
            storyBattery = Icon("Camera battery", "denchi03", new Vector2(1, .75f),
                new Vector2(-16, 1), new Vector2(32, 32));
            storyZoomSound = Icon("Camera zoom sound", "silent00", left, new Vector2(17, 0), new Vector2(32, 32));
            Icon("Camera zoom plate", "zoom_Plate", left, new Vector2(17, -81), new Vector2(32, 224));
            Icon("Camera zoom track", "zoom_bar", left, new Vector2(17, -81), new Vector2(16, 128));
            storyZoomHandle = Icon("Camera zoom marker", "zoom_hundle", left, new Vector2(17, StoryZoomHandleBottom), new Vector2(16, 16));
            storyZoomBadge = Icon("Camera zoom magnification", "zoom01", left, new Vector2(17, -164), new Vector2(32, 32));
            storyZoomSounds = StoryHudFrames("silent", 0, 5);
            storyZoomBadges = StoryHudFrames("zoom", 1, 10);
            storyBatteryLevels = StoryHudFrames("denchi", 0, 4);
            if (IsCameraTest)
            {
                AddTestButton("电量：真机", -33, label =>
                {
                    cameraTestBatteryRaw = cameraTestBatteryRaw == 5 ? null : (cameraTestBatteryRaw ?? 1) + 1;
                    label.text = cameraTestBatteryRaw.HasValue
                        ? $"电量：{StoryCameraBatterySprite(cameraTestBatteryRaw.Value)} 格" : "电量：真机";
                    RefreshStoryPhotographyHud();
                });
                AddTestButton("声音：实测", -60, label =>
                {
                    cameraTestNoticeLevel = cameraTestNoticeLevel == 4 ? null : (cameraTestNoticeLevel ?? -1) + 1;
                    label.text = cameraTestNoticeLevel.HasValue
                        ? $"声音：{cameraTestNoticeLevel.Value} 级" : "声音：实测";
                    RefreshStoryPhotographyHud();
                });
            }
            AddZoomEndpoint("Photography Zoom In", "zoom_after", -1, -31);
            AddZoomEndpoint("Photography Zoom Out", "zoom_before", 1, -132);

            var railTouch = CreateRectObject("Camera zoom track touch", root);
            var railHit = railTouch.AddComponent<Image>();
            railHit.color = Color.clear;
            Place(railHit.rectTransform, left, new Vector2(17, -81), new Vector2(28, 78));
            railTouch.AddComponent<LovePlusPhotographyViewDrag>().Drag = GuardLoverPhotographyCallback<Vector2>(delta =>
            {
                if (CanUsePhotographyControls() && delta.y != 0f)
                    cameraPresentation.DragStoryPhotographyRail(delta.y * ((RectTransform)canvas.transform).rect.width /
                        (StoryZoomHandleTop - StoryZoomHandleBottom));
            });

            var bottomRight = new Vector2(1, .17f);
            storyPhotographyFilm = Label("Camera Film", "", 21, bottomRight,
                new Vector2(-49, 6), new Vector2(40, 34), TextAnchor.MiddleRight);
            storyPhotographyFilm.color = new Color32(255, 87, 81, 255);
            Label("Camera Film Slash", "/", 15, bottomRight,
                new Vector2(-24, 0), new Vector2(12, 30), TextAnchor.MiddleCenter);
            storyPhotographyFilmCapacity = Label("Camera Film Capacity", "", 15, bottomRight,
                new Vector2(-8, -6), new Vector2(22, 30), TextAnchor.MiddleLeft);
            storyPhotographyFilm.verticalOverflow = storyPhotographyFilmCapacity.verticalOverflow = VerticalWrapMode.Overflow;
            Place(loverPhotographyStatus.rectTransform, bottom, new Vector2(0, 42), new Vector2(180, 26));
            loverPhotographyStatus.color = Color.white;
            storyPhotographyFilter = Label("Camera Filters", "", 12, bottom, new Vector2(0, 15),
                new Vector2(145, 25), TextAnchor.MiddleCenter);
            // Scripted Task88 keeps its original equipment/filter owner.
            // Only the explicit dialogue view has the existing filter selector.
            if (owner.IsStoryView)
            {
                AddFilterArrow("‹", -83, -1);
                AddFilterArrow("›", 83, 1);
            }
            RefreshStoryPhotographyFilm(owner);
            RefreshStoryPhotographyFilter(owner);
            RefreshStoryPhotographyHud();

            void AddTestButton(string title, float y, System.Action<Text> clicked)
            {
                var size = new Vector2(74, 23);
                Text label = null;
                var button = CreateSizedTextButton(root, title, Vector2.zero, size, 10,
                    GuardLoverPhotographyAction(() => clicked(label)), buttonOwnsVisuals: true);
                label = button.transform.Find("Label").GetComponent<Text>();
                Place((RectTransform)button.transform, new Vector2(1, .75f), new Vector2(-41, y), size);
            }

            void AddZoomEndpoint(string name, string prefix, float axis, float y)
            {
                var image = Icon(name, prefix + "00", left, new Vector2(17, y), new Vector2(32, 23));
                image.preserveAspect = true;
                image.raycastTarget = true;
                var button = image.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.transition = Selectable.Transition.SpriteSwap;
                button.spriteState = new SpriteState { pressedSprite = StoryHudSprite(prefix + "01") };
                var pulse = GuardLoverPhotographyAction(() =>
                {
                    if (!CanUsePhotographyControls()) return;
                    if (cameraPresentation.HasPhotographyZoomLens) cameraPresentation.PulsePhotographyZoom(axis);
                    else cameraPresentation.PulsePhotographyDistance(axis);
                });
                button.onClick.AddListener(() => pulse());
                image.gameObject.AddComponent<LovePlusPhotographyHoldButton>().Pulse = pulse;
            }

            void AddFilterArrow(string arrow, float x, int direction)
            {
                var label = Label("Camera Filter " + (direction < 0 ? "Previous" : "Next"), arrow, 18,
                    bottom, new Vector2(x, 15), new Vector2(25, 29), TextAnchor.MiddleCenter);
                label.raycastTarget = true;
                var button = label.gameObject.AddComponent<Button>();
                button.targetGraphic = label;
                button.onClick.AddListener(() =>
                {
                    if (!CanUseStoryShutter() || !ReferenceEquals(storyPhotographyOwner, owner)) return;
                    owner.CycleStoryFilter(direction);
                    RefreshStoryPhotographyFilter(owner);
                });
            }
        }

        private void RefreshStoryPhotographyHud()
        {
            if (storyZoomHandle == null) return;
            PlaceStoryPhotographyHeader();
            var zoom = cameraPresentation.PhotographyMagnification;
            var zoomIndex = Mathf.Clamp(Mathf.FloorToInt(zoom), 1, 10);
            storyZoomBadge.sprite = storyZoomBadges[zoomIndex - 1];
            storyZoomSound.sprite = storyZoomSounds[Mathf.Clamp(cameraTestNoticeLevel ?? cameraPresentation.PhotographyNoticeLevel, 0, 4)];
            storyZoomHandle.rectTransform.anchoredPosition = new Vector2(17,
                Mathf.Lerp(StoryZoomHandleBottom, StoryZoomHandleTop, cameraPresentation.StoryPhotographyRailPosition));
            var battery = cameraTestBatteryRaw ?? StoryCameraDeviceBattery(SystemInfo.batteryLevel);
            storyBattery.enabled = battery >= 0;
            if (battery >= 0) storyBattery.sprite = storyBatteryLevels[StoryCameraBatterySprite(battery)];
        }

        // 60c2e4 reads a hardware level, while Android/iOS supply a percentage.
        private static int StoryCameraDeviceBattery(float fraction) =>
            fraction < 0 ? -1 : fraction <= .10f ? 2 : fraction <= .30f ? 3 : fraction <= .60f ? 4 : 5;

        // 17580c groups the six HID battery levels into four panes.
        private static int StoryCameraBatterySprite(int raw) => Mathf.Clamp(raw - 2, 0, 3);

        private void PlaceStoryPhotographyHeader()
        {
            // Corner buttons can share the height of the centered portrait cutout.
            // Keep the inset on displays whose cutout reaches either button.
            var scale = canvas.scaleFactor;
            var safe = LovePlusSafeArea.ContentSafeArea;
            var topInset = (Screen.height - safe.yMax) / scale;
            if (safe == storyPhotographyHeaderSafeArea && topInset == storyPhotographyHeaderInset) return;
            storyPhotographyHeaderSafeArea = safe;
            storyPhotographyHeaderInset = topInset;
            var useTopInset = false;
            if (topInset > 0)
            {
                const float buttonWidth = 46;
                foreach (var cutout in Screen.cutouts)
                {
                    if (cutout.yMax <= safe.yMax) continue;
                    if (cutout.xMin < safe.xMin + buttonWidth * scale || cutout.xMax > safe.xMax - buttonWidth * scale)
                    {
                        useTopInset = true;
                        break;
                    }
                }
            }
            storyPhotographyHeader.anchoredPosition = new Vector2(0, (useTopInset ? 0 : topInset) - 5);
        }

        private void RefreshStoryPhotographyFilm(LovePlusPhotographySession owner)
        {
            if (storyPhotographyFilm == null) return;
            storyPhotographyFilm.text = owner.Remaining.ToString();
            storyPhotographyFilmCapacity.text = owner.Capacity.ToString();
            var available = owner.Remaining > 0 && (!owner.StorageUnavailable || owner.HasEventPhotographView);
            var graphic = (Image)storyPhotographyShutter.targetGraphic;
            graphic.sprite = StoryHudSprite(available ? "Btn_R_a" : "Btn_R_c");
            var state = storyPhotographyShutter.spriteState;
            state.pressedSprite = StoryHudSprite(available ? "Btn_R_b" : "Btn_R_c");
            storyPhotographyShutter.spriteState = state;
        }

        private void RefreshStoryPhotographyFilter(LovePlusPhotographySession owner) =>
            storyPhotographyFilter.text = StoryFilterLabels[Mathf.Clamp(owner.CaptureFilterItem + 1, 0, StoryFilterLabels.Length - 1)];

        private void UpdateStoryPhotographyFocus(Vector3 gravity, Vector3 angularRate, bool moving, float elapsed)
        {
            if (storyFocusFrame == null) return;
            const float quietBeforeReturn = .05f;
            const float confirmDuration = .27f;
            const float pulseStartScale = 1.75f;
            var frame = storyFocusFrame.rectTransform;
            if (moving)
            {
                if (storyFocusPhase != StoryFocusPhase.Tracking || storyFocusQuietSeconds >= quietBeforeReturn)
                    storyFocusGravityAnchor = storyGyroPreviousGravity;
                storyFocusQuietSeconds = 0;
                var tilt = StoryGravityDegrees(gravity, storyFocusGravityAnchor);
                var offset = new Vector2(tilt.y - tilt.z * .5f, -tilt.x) +
                    5f * new Vector2(-angularRate.y - .4f * angularRate.z, angularRate.x);
                frame.anchoredPosition = Vector2.Lerp(frame.anchoredPosition, Vector2.ClampMagnitude(offset, 20f),
                    1f - Mathf.Exp(-18f * elapsed));
                SetStoryPhotographyFocusPhase(StoryFocusPhase.Tracking);
                return;
            }
            if (storyFocusPhase == StoryFocusPhase.Tracking)
            {
                storyFocusQuietSeconds += elapsed;
                if (storyFocusQuietSeconds < quietBeforeReturn) return;
                frame.anchoredPosition = Vector2.MoveTowards(frame.anchoredPosition, Vector2.zero, 130f * elapsed);
                if (frame.anchoredPosition != Vector2.zero) return;
                storyFocusConfirmSeconds = 0;
                storyFocusPulse.rectTransform.localScale = Vector3.one * pulseStartScale;
                SetStoryPhotographyFocusPhase(StoryFocusPhase.Confirming);
                return;
            }
            if (storyFocusPhase != StoryFocusPhase.Confirming) return;
            storyFocusConfirmSeconds += elapsed;
            var progress = Mathf.Clamp01(storyFocusConfirmSeconds / confirmDuration);
            storyFocusPulse.rectTransform.localScale = Vector3.one * Mathf.SmoothStep(pulseStartScale, 1f, progress);
            if (progress >= 1f) SetStoryPhotographyFocusPhase(StoryFocusPhase.Locked);
        }

        private void SetStoryPhotographyFocusPhase(StoryFocusPhase phase)
        {
            if (storyFocusPhase == phase) return;
            storyFocusPhase = phase;
            storyFocusRing.sprite = phase switch
            {
                StoryFocusPhase.Tracking => storyFocusRingRed,
                StoryFocusPhase.Confirming => storyFocusRingWhite,
                _ => storyFocusRingGreen
            };
            storyFocusFrame.sprite = phase switch
            {
                StoryFocusPhase.Tracking => storyFocusFrameRed,
                StoryFocusPhase.Confirming => storyFocusFrameWhite,
                _ => storyFocusFrameGreen
            };
            storyFocusPulse.enabled = phase == StoryFocusPhase.Confirming;
        }

        private void ShowStoryPhotographyThumbnail(Texture2D capturedTexture)
        {
            ClearStoryPhotographyThumbnail();
            if (capturedTexture == null) return;
            try
            {
                storyPhotographyThumbnailTexture = capturedTexture;
                var node = CreateRectObject("Story Photography Thumbnail", canvas.transform);
                storyPhotographyThumbnail = node.AddComponent<RawImage>();
                storyPhotographyThumbnail.texture = storyPhotographyThumbnailTexture;
                storyPhotographyThumbnail.raycastTarget = false;
                storyPhotographyThumbnail.enabled = false;
                storyPhotographyThumbnailRoutine = StartCoroutine(AnimateStoryPhotographyThumbnail());
            }
            catch (System.Exception error)
            {
                if (storyPhotographyThumbnailTexture == null && capturedTexture != null)
                    Destroy(capturedTexture);
                ClearStoryPhotographyThumbnail();
                Debug.LogWarning("LOVEPLUS_STORY_PHOTOGRAPHY_THUMBNAIL_FAILED: " + error.Message);
            }
        }

        private IEnumerator AnimateStoryPhotographyThumbnail()
        {
            // Let the shutter flash reveal the still before it shrinks.
            yield return new WaitForSecondsRealtime(.13f);
            var image = storyPhotographyThumbnail;
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            var viewport = ((RectTransform)canvas.transform).rect.size;
            var imageSize = new Vector2(image.texture.width, image.texture.height);
            var startSize = imageSize * Mathf.Min(viewport.x / imageSize.x, viewport.y / imageSize.y);
            var startPosition = (viewport - startSize) * .5f;
            var endSize = imageSize * Mathf.Min(54f / imageSize.x, 68f / imageSize.y);
            var endPosition = Vector2.Scale(safeAreaRoot.anchorMin, viewport) + new Vector2(9f, 10f);
            image.enabled = true;
            const float shrinkDuration = .32f;
            for (var elapsed = 0f; elapsed < shrinkDuration; elapsed += Time.unscaledDeltaTime)
            {
                var progress = Mathf.SmoothStep(0f, 1f, elapsed / shrinkDuration);
                rect.anchoredPosition = Vector2.Lerp(startPosition, endPosition, progress);
                rect.sizeDelta = Vector2.Lerp(startSize, endSize, progress);
                yield return null;
            }
            rect.anchoredPosition = endPosition;
            rect.sizeDelta = endSize;
            yield return new WaitForSecondsRealtime(2.5f);

            const float fadeDuration = .2f;
            for (var elapsed = 0f; elapsed < fadeDuration; elapsed += Time.unscaledDeltaTime)
            {
                image.color = new Color(1f, 1f, 1f, 1f - elapsed / fadeDuration);
                yield return null;
            }
            storyPhotographyThumbnailRoutine = null;
            ClearStoryPhotographyThumbnail();
        }

        private void ClearStoryPhotographyThumbnail()
        {
            if (storyPhotographyThumbnailRoutine != null) StopCoroutine(storyPhotographyThumbnailRoutine);
            storyPhotographyThumbnailRoutine = null;
            if (storyPhotographyThumbnail != null)
            {
                storyPhotographyThumbnail.enabled = false;
                Destroy(storyPhotographyThumbnail.gameObject);
            }
            if (storyPhotographyThumbnailTexture != null) Destroy(storyPhotographyThumbnailTexture);
            storyPhotographyThumbnail = null;
            storyPhotographyThumbnailTexture = null;
        }

        private void ClearStoryPhotographyHud()
        {
            storyPhotographyFlash = null;
            storyPhotographyHeader = null;
            storyPhotographyHeaderSafeArea = default;
            storyPhotographyFilm = storyPhotographyFilmCapacity = storyPhotographyFilter = null;
            storyFocusRing = storyFocusFrame = storyFocusPulse = null;
            storyFocusRingGreen = storyFocusFrameGreen = storyFocusRingRed = storyFocusFrameRed = null;
            storyFocusRingWhite = storyFocusFrameWhite = null;
            storyFocusPhase = StoryFocusPhase.Locked;
            storyFocusQuietSeconds = 0;
            storyZoomHandle = storyZoomBadge = storyZoomSound = storyBattery = null;
            storyZoomBadges = storyZoomSounds = storyBatteryLevels = null;
        }
    }
}
