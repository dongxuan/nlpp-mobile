using System;
using System.Collections.Generic;
using LovePlus.Content;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Compact portrait placement of original renewal art. This reads native
    /// owner values only; it cannot consume input or publish a stage result.
    /// Authored feedback acts are positioned in the mobile portrait layout.
    /// </summary>
    public sealed class LovePlusRenewalFeedbackUi : MonoBehaviour
    {
        public const string ArtRoot = "LovePlusDemo/UI/RenewalArt/";
        private RectTransform touchHud, starsHud, heartHud, romanticHud;
        private LovePlusPersonEyesIndicator personEyes;
        private RectTransform heartLiquid, heartMask, heartFrame, clock, clockFill, clockTrack, clockFrame;
        private static readonly string[] ClockFillPanes = { "time_gauge_bar00", "time_gauge_ba_01", "time_gauge_pin_0" };
        private static readonly Color32 ClockMint = new Color32(146, 234, 206, 255);
        private static readonly Color32[] ClockGold = { new Color32(255, 153, 0, 255), new Color32(255, 204, 0, 255) };
        private static readonly Color32[] RomanticPink =
        {
            new Color32(242, 175, 175, 255), new Color32(247, 160, 166, 255), new Color32(252, 148, 155, 255),
            new Color32(254, 125, 133, 255), new Color32(255, 100, 110, 255)
        };
        private Color32 heartColor;
        private float romanticTickRemainder, romanticFill, romanticFillTarget, clockReserve, clockReserveTarget;
        private int clockPulse;
        private readonly RectTransform[] stars = new RectTransform[5];
        private readonly LovePlusBclanPanePlayer[] enteringStars = new LovePlusBclanPanePlayer[5];
        private int hudStage = -1, lastAttempts = -1;
        private bool clockFinal;
        private LovePlusBclanPanePlayer touchHandoff;
        private const float TouchTickSeconds = 1f / 30f;
        private const float TouchEffectScale = .62f;
        private const float ClockWidthScale = .85f;
        private const float ClockHeightScale = .67f;
        private static readonly int[] TouchRingCounts = { 8, 4, 4, 8 };
        private static readonly Color32 TouchGold = new Color32(255, 183, 76, 255);
        private static readonly Color32 TouchDrain = new Color32(180, 223, 250, 255);
        private float touchTickRemainder, touchFill, touchFillTarget, touchShakeDelay;
        private int touchShakeAct;
        private bool touchDraining;
        private LovePlusRenewalVoiceCatalog touchRandom;
        private Action<uint> playSound;
        private int lastRomanticKisses;
        private bool nativeTouchEntrance;
        private RectTransform kissFlash;
        private RectTransform leftTransition, rightTransition;
        private RectTransform nativeStarsPane, nativeClockPane, nativeGaugePane;
        private CanvasGroup nativeStarsAlpha, nativeClockAlpha, nativeGaugeAlpha;
        private CanvasGroup starsProjection, clockProjection, gaugeProjection;
        private static readonly Vector2 HeartHudRest = new Vector2(-24, 20);
        private int nativeTransitionSlot = -1;
        private bool nativeKissDecline;
        private RectTransform bubbles;
        private RectTransform bubbleRootPane;
        private LovePlusBclanPanePlayer leftTransitionPlayer, rightTransitionPlayer;
        private RawImage[] hearts;
        private Texture2D heartTexture;
        private LovePlusOriginalLayoutUi feedbackArt;
        private readonly RectTransform[] animatedHearts = new RectTransform[5];
        private readonly LovePlusBclanPanePlayer[] heartPlayers = new LovePlusBclanPanePlayer[5];
        private readonly int[] heartActs = new int[5];
        private const string KissChargeAct = "sk_pts_kiss_touch_tag_act_02";
        private readonly List<(RectTransform part, LovePlusBclanPanePlayer player, string layout, string act)> effects =
            new List<(RectTransform, LovePlusBclanPanePlayer, string, string)>();
        private sealed class RomanticParticle
        {
            public RectTransform Part;
            public Vector2 Velocity, Start, Control, End;
            public float AccelerationX;
            public int Age, FlightTicks;
        }
        private readonly List<RomanticParticle> romanticParticles = new List<RomanticParticle>();
        private static readonly Vector2[] RomanticTargets =
        {
            Vector2.zero, new Vector2(20, -40), new Vector2(20, 40), new Vector2(-50, 0)
        };
        private Vector2 romanticParticleOrigin;
        private int romanticParticleAct, romanticParticlesQueued;
        private sealed class TouchHeart
        {
            public RectTransform Part;
            public Vector2 Origin, Tangent;
            public float Angle;
            public int Tick, FlightStart;
            public bool Positive;
        }
        private readonly List<TouchHeart> touchHearts = new List<TouchHeart>();
        private static readonly Color32[] ResultColors =
        {
            new Color32(255, 41, 55, 255), new Color32(255, 100, 110, 255),
            new Color32(255, 155, 60, 255), new Color32(255, 41, 55, 255)
        };
        private RectTransform bonus;
        private RectTransform bonusDigits;
        private readonly RectTransform[] bonusNumbers = new RectTransform[3];
        private LovePlusBclanPanePlayer bonusPlayer;
        private LovePlusRenewalTutorialRomanticSession currentRomantic;
        private LovePlusRenewalTutorialKissSession currentKiss;
        private int kissEntryBudget;
        private bool? nativeHeartBowlVisible;
        public bool Paused { get; set; }
        internal bool NativeTouchEntrancePending => nativeTouchEntrance;
        public bool HasVisibleHud
        {
            get
            {
                if (!gameObject.activeInHierarchy) return false;
                if (nativeTouchEntrance) return true;
                if (touchHud != null && touchHud.gameObject.activeSelf) return true;
                if (heartHud != null && heartHud.gameObject.activeSelf) return true;
                if (romanticHud != null && romanticHud.gameObject.activeSelf) return true;
                if (hearts != null)
                {
                    for (var i = 0; i < hearts.Length; i++)
                        if (hearts[i] != null && hearts[i].gameObject.activeSelf) return true;
                }
                if (animatedHearts != null)
                {
                    for (var i = 0; i < animatedHearts.Length; i++)
                        if (animatedHearts[i] != null && animatedHearts[i].gameObject.activeSelf) return true;
                }
                return false;
            }
        }

        public void ShowTutorialAttentionHud(int eyes, int eyeEnvironment)
        {
            gameObject.SetActive(true);
            if (touchHud != null) touchHud.gameObject.SetActive(true);
            personEyes?.Present(eyes, eyeEnvironment);
        }

        public bool TryGetPersonEyesScreenBounds(Camera uiCamera, out UnityEngine.Rect screenBounds)
        {
            screenBounds = default;
            if (!gameObject.activeInHierarchy || touchHud == null || !touchHud.gameObject.activeInHierarchy || personEyes == null)
                return false;
            var corners = new Vector3[4];
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            Accumulate(personEyes.Eye);
            Accumulate(personEyes.Crowd);
            if (float.IsPositiveInfinity(min.x)) return false;
            screenBounds = UnityEngine.Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;

            void Accumulate(RectTransform root)
            {
                if (root == null || !root.gameObject.activeInHierarchy) return;
                foreach (var graphic in root.GetComponentsInChildren<Graphic>(false))
                {
                    if (graphic == null || !graphic.isActiveAndEnabled || graphic.color.a <= 0.001f) continue;
                    graphic.rectTransform.GetWorldCorners(corners);
                    for (var i = 0; i < corners.Length; i++)
                    {
                        var point = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[i]);
                        min = Vector2.Min(min, point);
                        max = Vector2.Max(max, point);
                    }
                }
            }
        }
        public bool KissTransitionReady
        {
            get
            {
                for (var i = 0; i < heartPlayers.Length; i++)
                    if (animatedHearts[i] != null && animatedHearts[i].gameObject.activeSelf &&
                        heartPlayers[i] != null && !heartPlayers[i].Finished) return false;
                return true;
            }
        }

        public void Initialize(LovePlusRenewalVoiceCatalog random, Action<uint> playSound)
        {
            touchRandom = random;
            this.playSound = playSound;
            var root = (RectTransform)transform;
            root.anchorMin = new Vector2(0, 1);
            root.anchorMax = Vector2.one;
            root.pivot = new Vector2(0.5f, 1);
            root.anchoredPosition = new Vector2(0, -8);
            root.sizeDelta = new Vector2(-18, 0);
            heartTexture = Load("kiss_h_icon_00");
            feedbackArt = CreateRetailLayout(gameObject);
            feedbackArt.enabled = false;
            InitializeRetailHud(root);
            hearts = new RawImage[5];
            for (var index = 0; index < hearts.Length; index++)
            {
                hearts[index] = Rect("Original heart " + index, root,
                    Vector2.zero, new Vector2(19, 16)).gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
                AnchorEdge(hearts[index].rectTransform, 1);
                hearts[index].texture = heartTexture; hearts[index].raycastTarget = false;
            }
        }

        internal static LovePlusOriginalLayoutUi CreateRetailLayout(GameObject owner)
        {
            var layout = owner.AddComponent<LovePlusOriginalLayoutUi>();
            layout.ConfigureResourceRoot("LovePlusDemo/UI/RenewalFeedback", useParentPaneAlpha: true,
                fallbackTextures: "LovePlusDemo/UI/Renewal/", overrideTextures: ArtRoot);
            return layout;
        }

        public void Present(int eyes, int eyeEnvironment, LovePlusRenewalTouchOwner touch,
            LovePlusRenewalTutorialRomanticSession romantic, LovePlusRenewalTutorialKissSession kiss)
        {
            if (currentRomantic != romantic || currentKiss != kiss)
            {
                ResetEffects();
                currentRomantic = romantic;
                currentKiss = kiss;
                if (kiss != null)
                    for (var i = 0; i < kiss.Budget; i++)
                        PlayHeart(i, 1);
                else if (romantic != null)
                    for (var i = 0; i < romantic.Kisses; i++)
                        PlayHeart(i, 0, 118);
            }
            var next = kiss != null ? 2 : romantic != null ? 1 : 0;
            PresentRetailHud(next, eyes, eyeEnvironment, touch, romantic, kiss);
            if (next == 0)
            {
                foreach (var heart in hearts) heart.gameObject.SetActive(false);
            }
            else if (next == 1)
            {
                for (var index = 0; index < hearts.Length; index++)
                {
                    hearts[index].gameObject.SetActive(index < romantic.Kisses);
                    hearts[index].color = Color.white;
                }
            }
            else
            {
                for (var index = 0; index < hearts.Length; index++)
                {
                    hearts[index].gameObject.SetActive(kiss.IsTutorial ? index == 2 : index < kiss.Budget);
                    hearts[index].color = new Color(1, 1, 1, kiss.IsTutorial ? (kiss.AttemptCount > 0 && kiss.Feedback == 0 ? 1f : 0.18f) : (index < kiss.RemainingHearts ? 1f : 0.18f));
                }
            }
            ApplyNativeHeartBowlVisibility();
        }

        private void InitializeRetailHud(RectTransform root)
        {
            touchHud = Rect("Retail Touch HUD", root, Vector2.zero, Vector2.zero);
            AnchorEdge(touchHud, 0);
            personEyes = new LovePlusPersonEyesIndicator(feedbackArt, touchHud);
            starsHud = Rect("Retail Touch stars", touchHud, Vector2.zero, Vector2.zero);
            starsProjection = starsHud.gameObject.AddComponent<CanvasGroup>();
            for (var i = 0; i < stars.Length; i++)
                stars[i] = Place("sk_pts_t_num", starsHud, new Vector2(64 + i * 20, 10), .69f);

            heartHud = Rect("Retail emotion gauge", root, HeartHudRest, Vector2.zero);
            AnchorEdge(heartHud, 1);
            gaugeProjection = heartHud.gameObject.AddComponent<CanvasGroup>();
            heartHud.localScale = Vector3.one * .25f;
            // Normalize the gauge parts to their authored 3DS Up origin (0.5, 1)
            // so both native-origin and legacy center-origin packs align the
            // outline, backing, stencil mask, and liquid fill pixel-for-pixel.
            static void NormalizeGaugeUpOrigin(LovePlus.UiAnimation.LovePlusUiPaneData pane, RectTransform rect)
            {
                rect.pivot = new Vector2(.5f, 1f);
                if (!string.IsNullOrEmpty(pane.parent))
                    rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
            }
            // The retail bitmap is an opaque surround. Use its inverse as
            // a UGUI stencil so the liquid never covers the heroine.
            heartMask = feedbackArt.Part("sk_pts_gauge_mask", heartHud, Vector2.zero,
                pane => pane is "RootPane" or "skinship_obj" or "mask00",
                (pane, rect) =>
                {
                    NormalizeGaugeUpOrigin(pane, rect);
                    if (pane.name == "mask00") rect.anchoredPosition = new Vector2(0, 130);
                });
            var mask = feedbackArt.Pane(heartMask, "mask00");
            feedbackArt.SetTexture(heartMask, "mask00", "HeartFillMask");
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            // The two backing halves follow the same native SRT as the stencil.
            var backing = (RectTransform)mask.parent;
            var left = feedbackArt.Picture("Heart backing left", backing, "skinship_obj_gauge02",
                Vector2.zero, new Vector2(84, 145));
            var right = feedbackArt.Picture("Heart backing right", backing, "skinship_obj_gauge02",
                Vector2.zero, left.sizeDelta);
            left.anchorMin = left.anchorMax = right.anchorMin = right.anchorMax = backing.pivot;
            left.anchoredPosition = new Vector2(-42, -133);
            right.anchoredPosition = new Vector2(42, -133);
            right.localScale = new Vector3(-1, 1, 1);
            mask.SetAsLastSibling();
            heartLiquid = feedbackArt.Part("sk_pts_gauge", mask, Vector2.zero,
                configure: (pane, rect) =>
                {
                    NormalizeGaugeUpOrigin(pane, rect);
                    if (pane.name == "skinship_obj_00_") rect.anchoredPosition = new Vector2(0, -14);
                });
            heartLiquid.anchorMin = heartLiquid.anchorMax = mask.pivot;
            feedbackArt.Play(heartLiquid, "sk_pts_gauge_tag_act_00");

            heartFrame = feedbackArt.Part("sk_pts_gauge_waku", heartHud, Vector2.zero,
                configure: NormalizeGaugeUpOrigin);
            feedbackArt.Pose(heartFrame, "sk_pts_gauge_waku_tag_act02");

            romanticHud = Rect("Retail Romantic HUD", root, Vector2.zero, Vector2.zero);
            AnchorEdge(romanticHud, 0);
            clockProjection = romanticHud.gameObject.AddComponent<CanvasGroup>();
            clock = Rect("Retail time gauge", romanticHud, new Vector2(7, -4), Vector2.zero);
            clock.localScale = new Vector3(ClockWidthScale, ClockHeightScale, 1);
            clockTrack = feedbackArt.Part("romantic_pts_f_gauge", clock, Vector2.zero,
                configure: (pane, rect) => { if (pane.name == "time_gauge_bg00") FitClockDial(rect); });
            clockFill = feedbackArt.Part("romantic_pts_time_gauge", clock, Vector2.zero,
                configure: (pane, rect) =>
                {
                    if (pane.name == "time_gauge_pin_0")
                        rect.localScale = new Vector3(1.2f * ClockHeightScale / ClockWidthScale, 1.2f, 1);
                });
            clockFrame = feedbackArt.Part("romantic_pts_time_01", clock, Vector2.zero,
                configure: (pane, rect) =>
                {
                    if (pane.name == "time_gauge_waku0") FitClockDial(rect);
                    if (pane.name is "kira_all" or "kira01_01")
                    {
                        // Preserve the authored rotation/scale on the child.
                        // The mobile fit keeps the ring inside the top margin.
                        var ring = Rect("Clock sparkle fit", rect.parent, rect.anchoredPosition, Vector2.zero);
                        FitClockDial(ring);
                        ring.localScale *= .55f;
                        rect.SetParent(ring, false);
                        rect.anchoredPosition = Vector2.zero;
                    }
                });
            feedbackArt.Pose(clockTrack, "romantic_pts_f_gauge_tag_act00");
            feedbackArt.Pose(clockFill, "romantic_pts_time_gauge_tag_act00");
            feedbackArt.Pose(clockFrame, "romantic_pts_time_01_tag_act00");
        }

        private static void FitClockDial(RectTransform rect)
        {
            // Stretch the long track around its join while keeping the dial round.
            var aspect = ClockHeightScale / ClockWidthScale;
            rect.anchoredPosition += new Vector2(16 * (1 - aspect), 0);
            rect.localScale = new Vector3(rect.localScale.x * aspect, rect.localScale.y, 1);
        }

        private RectTransform Place(string name, Transform parent, Vector2 position, float scale)
        {
            var part = feedbackArt.Part(name, parent, position);
            part.localScale = Vector3.one * scale;
            return part;
        }

        private void PresentRetailHud(int stage, int eyes, int eyeEnvironment, LovePlusRenewalTouchOwner touch,
            LovePlusRenewalTutorialRomanticSession romantic, LovePlusRenewalTutorialKissSession kiss)
        {
            if (hudStage != stage)
            {
                hudStage = stage;
                lastAttempts = -1;
                personEyes.Reset();
                clockFinal = false;
                touchHandoff = null;
                touchTickRemainder = touchFill = touchFillTarget = touchShakeDelay = 0;
                touchShakeAct = 0;
                touchDraining = false;
                romanticTickRemainder = romanticFill = romanticFillTarget = clockReserve = clockReserveTarget = 0;
                if (stage == 1) lastRomanticKisses = -1;
                clockPulse = 0;
                feedbackArt.Pose(heartMask, "sk_pts_gauge_mask_tag_act02");
                feedbackArt.Pose(heartFrame, "sk_pts_gauge_waku_tag_act02");
                SetHeartColor(stage == 0 ? TouchGold : RomanticPink[0]);
                if (stage == 0) SetHeartFill(0);
                for (var i = 0; i < hearts.Length; i++) PositionHeart(i, stage);
                touchHud.gameObject.SetActive(stage == 0 && touch != null);
                heartHud.gameObject.SetActive(stage != 2 && (touch != null || romantic != null));
                romanticHud.gameObject.SetActive(stage == 1);
                feedbackArt.Pose(clockFrame, "romantic_pts_time_01_tag_act00");
                feedbackArt.SamplePose(clockTrack, 0);
                SetClockFillColor(ClockMint);
                if (bubbles != null) bubbles.gameObject.SetActive(false);
            }
            if (stage == 0)
            {
                touchHud.gameObject.SetActive(touch != null || nativeTouchEntrance);
                heartHud.gameObject.SetActive(touch != null || nativeTouchEntrance);
                if (touch == null) return;
                nativeTouchEntrance = false;
                personEyes.Present(eyes, eyeEnvironment);
                var remaining = touch.RemainingAttempts;
                if (lastAttempts != remaining)
                {
                    if (lastAttempts < 0) StartTouchStars(remaining);
                    else
                    {
                        for (var i = remaining; i < lastAttempts; i++)
                        {
                            enteringStars[i] = null;
                            feedbackArt.Play(stars[i], "sk_pts_t_num_tag_act02");
                        }
                    }
                    lastAttempts = remaining;
                }
                touchFillTarget = Mathf.Clamp01(touch.Score / LovePlusRenewalParameters.At(0x208));
                var level = LovePlusRenewalTouchState.LevelForScore(touch.Score);
                touchShakeAct = level >= 3 ? level : 0;
            }
            else if (stage == 1)
            {
                var width = ((RectTransform)transform).rect.width;
                clock.localScale = new Vector3(Mathf.Clamp((width - 65) / 184, .4f, ClockWidthScale), ClockHeightScale, 1);
                romanticFillTarget = Mathf.Clamp01(romantic.Gauge / LovePlusRenewalParameters.At(0x238) - romantic.Kisses);
                if (lastRomanticKisses != romantic.Kisses)
                {
                    lastRomanticKisses = romantic.Kisses;
                    romanticFill = romanticFillTarget;
                    SetHeartFill(romanticFill);
                    SetHeartColor(RomanticPink[Mathf.Min(romantic.Kisses, RomanticPink.Length - 1)]);
                    for (var i = 0; i < hearts.Length; i++) PositionHeart(i, stage);
                }
                clockReserveTarget = Mathf.Clamp01(romantic.FinalSeconds / romantic.DurationSeconds);
                var progress = Mathf.Clamp01(1 - romantic.RemainingSeconds / romantic.DurationSeconds);
                feedbackArt.SamplePose(clockFill, Mathf.Min(100, Mathf.Floor(101 * progress)));
                var golden = !romantic.Completed && romantic.FinalPeriod;
                if (clockFinal != golden)
                {
                    clockFinal = golden;
                    feedbackArt.Play(clockFrame, clockFinal ? "romantic_pts_time_01_tag_act01" : "romantic_pts_time_01_tag_act00");
                    SetClockFillColor(clockFinal ? ClockGold[0] : ClockMint);
                    if (clockFinal)
                    {
                        if (bubbles == null)
                        {
                            bubbles = feedbackArt.Part("sk_pts_shabon", transform, Vector2.zero);
                            bubbleRootPane = feedbackArt.Pane(bubbles, "RootPane");
                            bubbles.SetAsFirstSibling();
                        }
                        bubbles.gameObject.SetActive(true);
                        feedbackArt.Play(bubbles, "sk_pts_shabon_tag_act00");
                        FitRomanticBubbles();
                    }
                    else if (bubbles != null) bubbles.gameObject.SetActive(false);
                }
            }
        }

        private void StartTouchStars(int remaining)
        {
            playSound(0x010003c6);
            for (var i = 0; i < stars.Length; i++)
            {
                enteringStars[i] = null;
                stars[i].gameObject.SetActive(i < remaining);
                if (i >= remaining) continue;
                enteringStars[i] = feedbackArt.Play(stars[i], "sk_pts_t_num_tag_act00");
                enteringStars[i].Sample(110 - 26 * i);
            }
        }

        internal void PlayNativeTouchEntrance(int budget, int score)
        {
            HideStageHud();
            ResetStage();
            hudStage = 0;
            nativeTouchEntrance = true;
            personEyes.Reset();
            touchHandoff = null;
            touchTickRemainder = touchShakeDelay = 0;
            touchShakeAct = 0;
            touchDraining = false;
            touchHud.gameObject.SetActive(true);
            heartHud.gameObject.SetActive(true);
            SetHeartColor(TouchGold);
            touchFill = touchFillTarget = Mathf.Clamp01(score / LovePlusRenewalParameters.At(0x208));
            SetHeartFill(touchFill);
            feedbackArt.Pose(heartMask, "sk_pts_gauge_mask_tag_act02");
            feedbackArt.Pose(heartFrame, "sk_pts_gauge_waku_tag_act02");
            StartTouchStars(budget);
            lastAttempts = budget;
        }

        internal void PlayNativeRomanticEntrance()
        {
            HideStageHud();
            romanticHud.gameObject.SetActive(true);
            feedbackArt.SamplePose(clockTrack, 0);
            feedbackArt.SamplePose(clockFill, 0);
            feedbackArt.Pose(clockFrame, "romantic_pts_time_01_tag_act00");
            SetClockFillColor(ClockMint);
            ApplyNativeTransitionHud();
        }

        internal void PlayNativeGaugeExit(int act)
        {
            feedbackArt.Play(heartMask, $"sk_pts_gauge_mask_tag_act{act:00}", playOnce: true).PlaybackSpeed = 1;
            feedbackArt.Play(heartFrame, $"sk_pts_gauge_waku_tag_act{act:00}", playOnce: true).PlaybackSpeed = 1;
        }

        internal void StopNativeTouchPulse() => touchShakeAct = 0;

        public void ResetStage()
        {
            nativeHeartBowlVisible = null;
            nativeTouchEntrance = false;
            hudStage = -1;
            ResetEffects();
        }

        // Native1172 addresses the already-created feedback graphics, even
        // before a touch/kiss session exists. Keep this presentation request
        // independent of earned hearts, stage results and voice RNG.
        public void SetNativeHeartBowlVisible(bool visible)
        {
            nativeHeartBowlVisible = visible;
            feedbackArt.Play(heartMask, "sk_pts_gauge_mask_tag_act04");
            feedbackArt.Play(heartFrame, "sk_pts_gauge_waku_tag_act04");
            if (visible)
            {
                ShowFullPracticeHeart();
                for (var i = 0; i < hearts.Length; i++) PlayHeartAt(i, 0);
            }
            else
            {
                for (var i = 0; i < 3; i++) PlayHeartAt(i, 6);
            }
            ApplyNativeHeartBowlVisibility();
            playSound(visible ? 0x010003c6u : 0x010003c7u);
        }

        public void ReleaseNativeHeartBowlVisibility()
        {
            if (!nativeHeartBowlVisible.HasValue) return;
            nativeHeartBowlVisible = null;
            ResetEffects();
            hudStage = -1;
        }

        private void ApplyNativeHeartBowlVisibility()
        {
            if (!nativeHeartBowlVisible.HasValue) return;
            var visible = nativeHeartBowlVisible.Value;
            heartHud.gameObject.SetActive(visible);
            if (visible) SetHeartFill(1);
            for (var i = 0; i < hearts.Length; i++)
            {
                hearts[i].gameObject.SetActive(visible);
                hearts[i].enabled = false;
                if (animatedHearts[i] != null) animatedHearts[i].gameObject.SetActive(visible);
                if (visible) PositionHeart(i, 1, 5);
            }
        }

        public bool PlayTouchHandoff()
        {
            if (touchHandoff == null)
            {
                feedbackArt.Play(heartMask, "sk_pts_gauge_mask_tag_act07");
                touchHandoff = feedbackArt.Play(heartFrame, "sk_pts_gauge_waku_tag_act07");
            }
            return touchHandoff.Finished;
        }

        private void SetHeartColor(Color32 color)
        {
            if (heartColor.Equals(color)) return;
            heartColor = color;
            feedbackArt.SetPaneRgb(heartLiquid, "skinship_obj_gau", color);
            feedbackArt.SetPaneRgb(heartLiquid, "skinship_obj_00_", color);
        }

        private void SetClockFillColor(Color32 color)
        {
            foreach (var pane in ClockFillPanes) feedbackArt.SetPaneRgb(clockFill, pane, color);
        }

        public void ShowFullPracticeHeart()
        {
            touchFill = touchFillTarget = 1;
            touchDraining = false;
            SetHeartColor(TouchGold);
            SetHeartFill(1);
        }

        private void SetHeartFill(float value)
        {
            heartLiquid.gameObject.SetActive(value > 0);
            // The inverse mask's hole spans native Y -194 to -338, measured
            // from the mask top. The wave travels from the tip to the lobes.
            heartLiquid.anchoredPosition = new Vector2(0, Mathf.Lerp(-338, -191, Mathf.Clamp01(value)));
        }

        public void AnimateInitialTouch(Vector2 position, LovePlusRenewalTouchState touch)
        {
            // 56d5e0 sends the reaction branch to 5781b4. Repeat-touch is
            // the milder feedback even though it terminates the round.
            var act = touch.State switch
            {
                10 => touch.Reaction switch { 0 => 0, 1 or 2 => 1, 3 => 2, _ => 3 },
                8 => 2,
                _ => 3
            };
            if (!TryEffectPoint(position, out var origin)) return;
            var count = TouchRingCounts[act];
            var positive = act <= 1;
            for (var i = 0; i < count; i++)
            {
                var heart = touchHearts.Find(item => !item.Part.gameObject.activeSelf);
                if (heart == null)
                {
                    if (touchHearts.Count >= 64) break;
                    heart = new TouchHeart { Part = Place("skinship_pts_cmn", transform, origin, TouchEffectScale) };
                    touchHearts.Add(heart);
                }
                heart.Origin = origin;
                heart.Angle = 2 * Mathf.PI * i / count;
                heart.Tick = 0;
                heart.Positive = positive;
                heart.Part.anchoredPosition = origin;
                heart.Part.gameObject.SetActive(true);
                feedbackArt.Play(heart.Part, positive ? "skinship_pts_cmn_tag_act04" : "skinship_pts_cmn_tag_act05")
                    .PlaybackSpeed = .5f;
            }
            PlayEffectAt(origin, "sk_pts_heart", $"sk_pts_heart_tag_act{act:00}", TouchEffectScale, .5f);
        }

        public void AnimateRomanticHeart(int slot, bool gained) =>
            PlayHeart(slot, gained ? 0 : 3, gained ? 118 : 0);

        public void AnimateKissCharge(int slot, bool charged) => PlayHeart(slot, charged ? 6 : 1);

        public void AnimateKissResult(int slot, int feedback)
        {
            if (slot < 0 || slot >= hearts.Length) return;
            PlayHeart(slot, 2);
            var index = currentKiss?.IsTutorial == true ? 2 : slot;
            feedbackArt.Pane(animatedHearts[index], "sk_heart_mark").GetComponent<Image>()
                .canvasRenderer.SetColor(ResultColors[feedback]);
        }

        public void PlayNativeTransition(int slot)
        {
            if (kissFlash == null)
            {
                kissFlash = Rect("Original interaction screen transition", transform, Vector2.zero, Vector2.zero);
                kissFlash.SetAsFirstSibling();
                leftTransition = feedbackArt.Part("skinship_mov_left", kissFlash, Vector2.zero,
                    name => name is "RootPane" or "sk_white_eff_l" or "sk_gauge_waku");
                rightTransition = feedbackArt.Part("skinship_mov_right", kissFlash, Vector2.zero,
                    name => name is "RootPane" or "sk_white_eff" or "sk_touch_num1" or "sk_f_gauge");
                // The left 3DS screen still participates in the native wait.
                // The portrait character viewport projects the right screen.
                leftTransition.gameObject.AddComponent<CanvasGroup>().alpha = 0;
                Place("kiss_pts_effect_l", feedbackArt.Pane(leftTransition, "sk_white_eff_l"), Vector2.zero, 1);
                Place("kiss_pts_effect", feedbackArt.Pane(rightTransition, "sk_white_eff"), Vector2.zero, 1);
                nativeStarsPane = feedbackArt.Pane(rightTransition, "sk_touch_num1");
                nativeClockPane = feedbackArt.Pane(rightTransition, "sk_f_gauge");
                nativeGaugePane = feedbackArt.Pane(leftTransition, "sk_gauge_waku");
                nativeStarsAlpha = nativeStarsPane.GetComponent<CanvasGroup>();
                nativeClockAlpha = nativeClockPane.GetComponent<CanvasGroup>();
                nativeGaugeAlpha = nativeGaugePane.GetComponent<CanvasGroup>();
                kissFlash.localEulerAngles = new Vector3(0, 0, 90);
            }
            nativeTransitionSlot = slot;
            kissFlash.gameObject.SetActive(true);
            FitNativeTransition();
            leftTransitionPlayer = feedbackArt.Play(leftTransition,
                feedbackArt.AnimationForSlot(leftTransition.name, slot), playOnce: true);
            rightTransitionPlayer = feedbackArt.Play(rightTransition,
                feedbackArt.AnimationForSlot(rightTransition.name, slot), playOnce: true);
            ApplyNativeTransitionHud();
        }

        private void ApplyNativeTransitionHud()
        {
            // Rotate the authored right-screen X offset into portrait Y. The
            // stars/clock keep their approved resting geometry on the phone.
            if (nativeTransitionSlot is 0 or 2)
                ProjectNativeHudPane(starsHud, starsProjection, nativeStarsPane, nativeStarsAlpha, 138);
            if (nativeTransitionSlot is 3 or 5 or 6)
                ProjectNativeHudPane(romanticHud, clockProjection, nativeClockPane, nativeClockAlpha, 135);
            if (nativeTransitionSlot is 0 or 2 or 5 or 6)
            {
                heartHud.anchoredPosition = HeartHudRest - Vector2.right * nativeGaugePane.anchoredPosition.y;
                gaugeProjection.alpha = nativeGaugePane.gameObject.activeSelf ? nativeGaugeAlpha.alpha : 0;
            }
        }

        private static void ProjectNativeHudPane(RectTransform target, CanvasGroup targetAlpha,
            RectTransform source, CanvasGroup sourceAlpha, float restingX)
        {
            target.anchoredPosition = Vector2.up * (source.anchoredPosition.x - restingX);
            targetAlpha.alpha = source.gameObject.activeSelf ? sourceAlpha.alpha : 0;
        }

        private void FitNativeTransition()
        {
            var viewport = (RectTransform)LovePlusSafeArea.ContentCanvasFor(transform).transform;
            kissFlash.anchoredPosition = transform.InverseTransformPoint(viewport.TransformPoint(viewport.rect.center));
            var authored = rightTransition.sizeDelta;
            kissFlash.localScale = new Vector3(viewport.rect.height / authored.x, viewport.rect.width / authored.y, 1);
        }

        internal bool NativeKissTransitionReady =>
            leftTransitionPlayer?.AtNativeFinalFrame == true && rightTransitionPlayer?.AtNativeFinalFrame == true;

        internal bool NativeKissLayoutReady => leftTransition != null && rightTransition != null && heartHud != null;

        public void ClearNativeTransition()
        {
            if (kissFlash != null) kissFlash.gameObject.SetActive(false);
            leftTransitionPlayer = rightTransitionPlayer = null;
            nativeTransitionSlot = -1;
            starsHud.anchoredPosition = romanticHud.anchoredPosition = Vector2.zero;
            heartHud.anchoredPosition = HeartHudRest;
            starsProjection.alpha = clockProjection.alpha = gaugeProjection.alpha = 1;
        }

        public void PlayNativeKissEntrance(int budget)
        {
            currentKiss = null;
            kissEntryBudget = budget;
            HideStageHud();
            ResetEffects();
            AnimateKissRound(budget, true);
        }

        public void PlayNativeKissDecline()
        {
            //55a0e8 selects layout animation ID 0; 55a504 polls ID 3.
            nativeKissDecline = true;
            for (var i = 0; i < hearts.Length; i++)
            {
                if (heartPlayers[i] != null && heartActs[i] == 0) PlayHeartAt(i, 3);
                else
                {
                    hearts[i].gameObject.SetActive(false);
                    if (animatedHearts[i] != null) animatedHearts[i].gameObject.SetActive(false);
                }
            }
            playSound(0x010003c9);
        }

        internal bool NativeKissDeclineReady
        {
            get
            {
                for (var i = 0; i < hearts.Length; i++)
                    if (heartActs[i] == 3 && heartPlayers[i] is { } player && !player.AtNativeFinalFrame) return false;
                return true;
            }
        }

        internal void AdvanceHiddenNativeInterlude()
        {
            var seconds = Time.unscaledDeltaTime;
            var hudHidden = !isActiveAndEnabled;
            if (hudHidden)
            {
                leftTransitionPlayer?.Advance(seconds);
                rightTransitionPlayer?.Advance(seconds);
                if (nativeTouchEntrance)
                {
                    foreach (var star in enteringStars) star?.Advance(seconds);
                    FinishStarEntrances();
                }
            }
            for (var i = 0; i < hearts.Length; i++)
                if (animatedHearts[i] != null &&
                    (hudHidden && animatedHearts[i].gameObject.activeSelf ||
                     nativeKissDecline && heartActs[i] == 3 && !animatedHearts[i].gameObject.activeInHierarchy))
                    heartPlayers[i]?.Advance(seconds);
        }

        public bool FinishNativeKissEntrance()
        {
            var ready = true;
            for (var i = 0; i < kissEntryBudget; i++)
            {
                if (heartPlayers[i] == null) continue;
                if (!heartPlayers[i].Finished)
                {
                    ready = false;
                    continue;
                }
                PlayHeart(i, 1);
                heartPlayers[i] = null;
                playSound(0x010003c8);
            }
            return ready;
        }

        public void HideStageHud()
        {
            nativeHeartBowlVisible = null;
            nativeTouchEntrance = false;
            nativeKissDecline = false;
            touchHud.gameObject.SetActive(false);
            romanticHud.gameObject.SetActive(false);
            heartHud.gameObject.SetActive(false);
            if (bubbles != null) bubbles.gameObject.SetActive(false);
            HideTimeBonus();
            ClearRomanticParticles();
            Array.Clear(heartPlayers, 0, heartPlayers.Length);
            for (var i = 0; i < hearts.Length; i++)
            {
                hearts[i].gameObject.SetActive(false);
                if (animatedHearts[i] != null) animatedHearts[i].gameObject.SetActive(false);
            }
        }

        public void AnimateKissRound(int budget, bool refilling)
        {
            if (refilling) kissEntryBudget = budget;
            for (var i = 0; i < hearts.Length; i++)
            {
                if (!refilling) PlayHeart(i, 5);
                else if (i < budget)
                {
                    PlayHeart(i, 0, 118 - 28 * i);
                    PositionHeart(i, 2);
                }
                else if (animatedHearts[i] != null) animatedHearts[i].gameObject.SetActive(false);
            }
        }

        private void PlayHeart(int slot, int act, int firstFrame = 0)
        {
            if (slot < 0 || slot >= hearts.Length) return;
            var index = currentKiss?.IsTutorial == true ? 2 : slot;
            PlayHeartAt(index, act, firstFrame);
        }

        private void PlayHeartAt(int index, int act, int firstFrame = 0)
        {
            var part = animatedHearts[index];
            if (part == null)
            {
                part = animatedHearts[index] = feedbackArt.Part("sk_pts_kiss_icon", transform,
                    hearts[index].rectTransform.anchoredPosition);
                AnchorEdge(part, 1);
                PositionHeart(index, currentKiss != null ? 2 : 1);
            }
            hearts[index].enabled = false;
            part.gameObject.SetActive(true);
            feedbackArt.Pane(part, "sk_kiss_mark").GetComponent<Image>().canvasRenderer.SetColor(new Color32(236, 63, 123, 255));
            feedbackArt.Pane(part, "sk_heart_mark").GetComponent<Image>().canvasRenderer.SetColor(Color.white);
            heartPlayers[index] = feedbackArt.Play(part, $"sk_pts_kiss_icon_tag_act{act:00}");
            heartActs[index] = act;
            if (firstFrame > 0) heartPlayers[index].Advance(firstFrame / 60f);
        }

        private void PositionHeart(int index, int stage, int? displayCount = null)
        {
            var kiss = stage == 2;
            var count = displayCount ?? (kiss ? currentKiss?.Budget ?? kissEntryBudget : currentRomantic?.Kisses ?? 0);
            const float lipSpacing = 22f;
            var romanticCenter = Mathf.Max(24, 12 + (count - 1) * lipSpacing * .5f);
            var position = kiss
                ? new Vector2(-17 - Mathf.Max(0, count - index - 1) * 34, -24)
                : new Vector2(-romanticCenter + (index - (count - 1) * .5f) * lipSpacing, -52);
            hearts[index].rectTransform.anchoredPosition = position;
            if (animatedHearts[index] == null) return;
            animatedHearts[index].anchoredPosition = position;
            animatedHearts[index].localScale = Vector3.one * (kiss ? .55f : .36f);
        }

        public void PlayStroke(Vector2 position) => PlayEffect(position, "romantic_pts_touch_eff",
            "romantic_pts_touch_eff_tag_act00");

        public void PlayKissTouchEffect(Vector2 position, int effect) =>
            PlayEffect(position, "sk_pts_kiss_touch", $"sk_pts_kiss_touch_tag_act_{effect:00}");

        public void ClearKissChargeEffect()
        {
            // 57811c retires the looping act02 without touching result effects.
            foreach (var effect in effects)
                if (effect.act == KissChargeAct) effect.part.gameObject.SetActive(false);
        }

        public void PlayRomanticTouchEffect(Vector2 position, int effect, int count)
        {
            if (!TryEffectPoint(position, out var point)) return;
            // 560958 makes one feedback particle. 5606fc replaces the
            // pending stream, which emits one per update through 5607c4.
            if (effect is 4 or 5)
            {
                romanticParticleOrigin = point;
                romanticParticleAct = effect - 3;
                romanticParticlesQueued = count;
            }
            else SpawnRomanticParticle(point, effect);
        }

        private void SpawnRomanticParticle(Vector2 origin, int act)
        {
            var particle = romanticParticles.Find(item => !item.Part.gameObject.activeSelf);
            if (particle == null)
            {
                if (romanticParticles.Count >= 64) return;
                particle = new RomanticParticle { Part = Place("skinship_pts_cmn", transform, origin, TouchEffectScale) };
                romanticParticles.Add(particle);
            }
            particle.Part.anchoredPosition = origin;
            particle.Age = 0;
            // 577c00 consumes the three velocity draws at allocation.
            particle.Velocity = new Vector2(10 + .6f * (touchRandom.NextRandom() % 10),
                15 + .4f * (touchRandom.NextRandom() % 10)) * TouchEffectScale;
            particle.AccelerationX = (-1 - .1f * (touchRandom.NextRandom() % 10)) * TouchEffectScale;
            particle.Part.gameObject.SetActive(true);
            feedbackArt.Play(particle.Part, $"skinship_pts_cmn_tag_act{act:00}").PlaybackSpeed = .5f;
        }

        private void AdvanceRomanticParticles()
        {
            var target = (Vector2)transform.InverseTransformPoint(heartHud.TransformPoint(new Vector3(0, -135)));
            foreach (var particle in romanticParticles)
            {
                if (!particle.Part.gameObject.activeSelf) continue;
                var age = ++particle.Age;
                if (age <= 6)
                {
                    particle.Velocity.x += particle.AccelerationX;
                    particle.Part.anchoredPosition += particle.Velocity;
                    if (age != 6) continue;
                    // 5779e0 starts quadratic flight on the sixth update.
                    particle.FlightTicks = 5 + (int)(touchRandom.NextRandom() % 5);
                    particle.Start = particle.Part.anchoredPosition;
                    particle.Control = particle.Start + particle.Velocity * 2;
                    particle.End = target + RomanticTargets[(int)(touchRandom.NextRandom() & 3)] * TouchEffectScale;
                    continue;
                }
                var t = (age - 6) / (float)(particle.FlightTicks - 1);
                particle.Part.anchoredPosition = Vector2.Lerp(Vector2.Lerp(particle.Start, particle.Control, t),
                    Vector2.Lerp(particle.Control, particle.End, t), t);
                if (age - 6 >= particle.FlightTicks) particle.Part.gameObject.SetActive(false);
            }
            if (romanticParticlesQueued == 0) return;
            romanticParticlesQueued--;
            SpawnRomanticParticle(romanticParticleOrigin, romanticParticleAct);
        }

        private void ClearRomanticParticles()
        {
            romanticParticlesQueued = 0;
            foreach (var particle in romanticParticles) particle.Part.gameObject.SetActive(false);
        }

        private bool TryEffectPoint(Vector2 screenPoint, out Vector2 point)
        {
            var canvas = GetComponentInParent<Canvas>();
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)transform, screenPoint, camera, out point);
        }

        private void PlayEffect(Vector2 screenPoint, string layout, string act)
        {
            if (TryEffectPoint(screenPoint, out var point))
                PlayEffectAt(point, layout, act, .8f, 1f);
        }

        private void PlayEffectAt(Vector2 point, string layout, string act, float scale, float speed)
        {
            var index = effects.FindIndex(value => value.layout == layout && !value.part.gameObject.activeSelf);
            if (index < 0 && effects.Count >= 64) return;
            var part = index < 0 ? feedbackArt.Part(layout, transform, point) : effects[index].part;
            part.anchoredPosition = point;
            part.localScale = Vector3.one * scale;
            part.gameObject.SetActive(true);
            var entry = (part, feedbackArt.Play(part, act), layout, act);
            entry.Item2.PlaybackSpeed = speed;
            if (index < 0) effects.Add(entry);
            else effects[index] = entry;
        }

        public void ShowTimeBonus(int seconds)
        {
            if (bonus == null)
            {
                // The right screen mounts the star below the bar end and the
                // three digits in a separate rotated native layout.
                bonus = feedbackArt.Part("romantic_pts_time_00", clock, new Vector2(176, -14));
                // The number panes settle at authored X=111 when visible.
                // Under the clock's rotation that puts the digits on the star.
                bonusDigits = feedbackArt.Part("sk_mov_right_bonus", clock, new Vector2(84, -125));
                bonusDigits.localEulerAngles = new Vector3(0, 0, 90);
                var mounts = new[] { "bonus_00_ani", "bonus_10_ani", "bonus_01_ani" };
                for (var i = 0; i < mounts.Length; i++)
                    bonusNumbers[i] = feedbackArt.Part("romantic_pts_bonus_num",
                        feedbackArt.Pane(bonusDigits, mounts[i]), Vector2.zero);
            }
            var magnitude = Mathf.Abs(Mathf.Clamp(seconds, -99, 99));
            var acts = new[] { seconds < 0 ? 10 : 11, magnitude / 10, magnitude % 10 };
            for (var i = 0; i < acts.Length; i++)
                feedbackArt.Pose(bonusNumbers[i], $"romantic_pts_bonus_num_tag_act{acts[i]:00}");
            bonus.gameObject.SetActive(true);
            bonusDigits.gameObject.SetActive(true);
            feedbackArt.Play(bonusDigits, "sk_mov_right_bonus_tag_act00");
            bonusPlayer = feedbackArt.Play(bonus, "romantic_pts_time_00_tag_act_00");
        }

        private void HideTimeBonus()
        {
            if (bonus == null) return;
            bonus.gameObject.SetActive(false);
            bonusDigits.gameObject.SetActive(false);
            bonusPlayer = null;
        }

        private void FitRomanticBubbles()
        {
            var viewport = (RectTransform)LovePlusSafeArea.ContentCanvasFor(transform).transform;
            bubbles.anchoredPosition = transform.InverseTransformPoint(viewport.TransformPoint(viewport.rect.center));
            var scale = viewport.rect.width / bubbles.sizeDelta.x;
            bubbles.localScale = Vector3.one * scale;
            // Spread only the centers on tall screens so the assembled
            // quadrants stay round and reach both ends of the viewport.
            var vertical = viewport.rect.height / (scale * bubbles.sizeDelta.y);
            foreach (RectTransform pane in bubbleRootPane)
            {
                var position = pane.anchoredPosition;
                pane.anchoredPosition = new Vector2(position.x, position.y * vertical);
            }
        }

        private void AdvanceRomanticHud(float seconds)
        {
            if (bonusPlayer?.Finished == true) HideTimeBonus();
            romanticTickRemainder += seconds;
            while (romanticTickRemainder >= TouchTickSeconds)
            {
                romanticTickRemainder -= TouchTickSeconds;
                var falling = romanticFill > romanticFillTarget;
                SetHeartColor(falling ? TouchDrain : RomanticPink[Mathf.Min(lastRomanticKisses, RomanticPink.Length - 1)]);
                if (romanticFill != romanticFillTarget)
                {
                    romanticFill = Mathf.MoveTowards(romanticFill, romanticFillTarget, .01f);
                    SetHeartFill(romanticFill);
                }
                // The actual bonus is applied on release. In portrait the
                // reserve animation waits until the visible star is absorbed.
                if (bonusPlayer == null && clockReserve != clockReserveTarget)
                {
                    clockReserve = Mathf.MoveTowards(clockReserve, clockReserveTarget, .01f);
                    feedbackArt.SamplePose(clockTrack, Mathf.Min(100, Mathf.Floor(101 * clockReserve)));
                }
                if (clockFinal) SetClockFillColor(ClockGold[++clockPulse & 1]);
                AdvanceRomanticParticles();
            }
        }

        private void Update()
        {
            if (Paused || feedbackArt == null) return;
            var seconds = Time.unscaledDeltaTime;
            feedbackArt.Advance(seconds);
            if (romanticHud.gameObject.activeSelf) AdvanceRomanticHud(seconds);
            if (bubbles != null && bubbles.gameObject.activeSelf) FitRomanticBubbles();
            var destination = (Vector2)transform.InverseTransformPoint(heartHud.TransformPoint(new Vector3(0, -135)));
            if (touchHud.gameObject.activeSelf)
            {
                FinishStarEntrances();
                AdvanceTouchFeedback(seconds, destination);
            }
            foreach (var effect in effects)
                if (effect.player.Finished) effect.part.gameObject.SetActive(false);
            if (kissFlash != null && kissFlash.gameObject.activeSelf)
            {
                FitNativeTransition();
                ApplyNativeTransitionHud();
            }
            ApplyNativeHeartBowlVisibility();
        }

        private void FinishStarEntrances()
        {
            for (var i = 0; i < enteringStars.Length; i++)
            {
                if (enteringStars[i]?.Finished != true) continue;
                enteringStars[i] = null;
                feedbackArt.Pose(stars[i], "sk_pts_t_num_tag_act01");
                playSound(0x010003c8);
            }
        }

        private void AdvanceTouchFeedback(float seconds, Vector2 destination)
        {
            // 575148 fires immediately at the first enabled tick, then every
            // 1.5 seconds. The same timer carries across the two score tiers.
            touchShakeDelay -= seconds;
            if (touchShakeDelay <= 0 && touchShakeAct != 0 && touchHandoff == null)
            {
                touchShakeDelay = 1.5f;
                feedbackArt.Play(heartMask, $"sk_pts_gauge_mask_tag_act{touchShakeAct:00}").PlaybackSpeed = .5f;
                feedbackArt.Play(heartFrame, $"sk_pts_gauge_waku_tag_act{touchShakeAct:00}").PlaybackSpeed = .5f;
                playSound(0x4100000b);
            }

            touchTickRemainder += seconds;
            while (touchTickRemainder >= TouchTickSeconds)
            {
                touchTickRemainder -= TouchTickSeconds;
                // 55ae10 approaches the requested fill by one percentage point
                // per native update and uses the drain palette while falling.
                var draining = touchFill > touchFillTarget;
                if (touchDraining != draining)
                {
                    touchDraining = draining;
                    SetHeartColor(draining ? TouchDrain : TouchGold);
                }
                if (touchFill != touchFillTarget)
                {
                    touchFill = Mathf.MoveTowards(touchFill, touchFillTarget, .01f);
                    SetHeartFill(touchFill);
                }
                foreach (var heart in touchHearts)
                    if (heart.Part.gameObject.activeSelf)
                        AdvanceTouchHeart(heart, heart.Positive ? destination : new Vector2(0, 8));
            }
        }

        private void AdvanceTouchHeart(TouchHeart heart, Vector2 destination)
        {
            // 57648c grows the ring for eleven ticks, then holds each
            // particle in orbit until its own draw allows it to depart.
            var tick = ++heart.Tick;
            if (tick <= 11 || tick <= heart.FlightStart)
            {
                heart.Angle += Mathf.PI * 2 / 15;
                var radius = 6 * Mathf.Min(tick, 11) * TouchEffectScale;
                heart.Part.anchoredPosition = heart.Origin + new Vector2(Mathf.Cos(heart.Angle), Mathf.Sin(heart.Angle)) * radius;
                if (tick == 11) heart.FlightStart = tick + 3 + (int)(touchRandom.NextRandom() % 5);
                if (tick == heart.FlightStart)
                {
                    heart.Origin = heart.Part.anchoredPosition;
                    heart.Tangent = heart.Origin + new Vector2(-Mathf.Sin(heart.Angle), Mathf.Cos(heart.Angle)) * radius;
                }
            }
            else
            {
                var t = (tick - heart.FlightStart) / 9f;
                heart.Part.anchoredPosition = Vector2.Lerp(Vector2.Lerp(heart.Origin, heart.Tangent, t),
                    Vector2.Lerp(heart.Tangent, destination, t), t);
                if (t >= 1f) heart.Part.gameObject.SetActive(false);
            }
        }

        private void ResetEffects()
        {
            nativeKissDecline = false;
            Array.Clear(heartPlayers, 0, heartPlayers.Length);
            foreach (var effect in effects) effect.part.gameObject.SetActive(false);
            ClearRomanticParticles();
            foreach (var heart in touchHearts) heart.Part.gameObject.SetActive(false);
            HideTimeBonus();
            for (var i = 0; i < hearts.Length; i++)
            {
                hearts[i].enabled = true;
                if (animatedHearts[i] != null) animatedHearts[i].gameObject.SetActive(false);
            }
        }

        private static Texture2D Load(string name) =>
            LovePlus.Content.LovePlusResources.Load<Texture2D>(ArtRoot + name)
            ?? LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Renewal/" + name)
            ?? LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/RenewalFeedback/" + name);

        private static void AnchorEdge(RectTransform rect, float edge) =>
            rect.anchorMin = rect.anchorMax = new Vector2(edge, .5f);

        private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var result = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            result.SetParent(parent, false); result.anchoredPosition = position; result.sizeDelta = size;
            return result;
        }
    }

    internal sealed class LovePlusPersonEyesIndicator
    {
        private static readonly int[] EyeActs = { 12, 9, 6, 3, 13 };
        private readonly LovePlusOriginalLayoutUi layout;
        private readonly RectTransform eye, crowd;
        private int lastEyes = -1, lastEnvironment = -1;
        internal RectTransform Eye => eye;
        internal RectTransform Crowd => crowd;

        public LovePlusPersonEyesIndicator(LovePlusOriginalLayoutUi layout, RectTransform parent)
        {
            this.layout = layout;
            eye = layout.Part("manl_pts_btn23_0", parent, new Vector2(15, 8));
            crowd = layout.Part("manl_pts_btn19_0", parent, new Vector2(41, 8));
            eye.localScale = crowd.localScale = Vector3.one * .55f;
        }

        public void Reset() => lastEyes = lastEnvironment = -1;

        public void Present(int eyes, int environment)
        {
            if (lastEyes == eyes && lastEnvironment == environment) return;
            lastEyes = eyes;
            lastEnvironment = environment;
            // ClockInfo 335888 / 335f30 select the palette independently
            // of the current attention. The visible stage and input share it.
            var eyesAct = environment * 14 + EyeActs[eyes];
            var crowdAct = environment * 5 + 4 - eyes;
            layout.Play(eye, $"manl_pts_btn23_0_tag_act{eyesAct:00}");
            layout.Play(crowd, $"manl_pts_btn19_0_tag_act{crowdAct:00}");
        }
    }
}
