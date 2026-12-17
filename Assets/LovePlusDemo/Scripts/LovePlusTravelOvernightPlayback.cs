using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>The live travel hotel room and its private child script player.</summary>
    public sealed class LovePlusTravelOvernightPlayback : MonoBehaviour, ILovePlusTravelOvernightPresentation,
        IPointerDownHandler, IPointerUpHandler, IDragHandler, IInitializePotentialDragHandler
    {
        internal const string ResourceRoot = "LovePlusDemo/UI/Overnight/";
        private const string Eyes = "0x5c7dc0", Mouth = "0x5c8064", Brow = "0x5c69d4", Cheek = "0x5c7f30";
        private const float ArtWidth = 534f;
        private const float ArtHeight = 1077f;
        private const float ScenarioDialogueBottomOffset = 40f; // ScenarioStatusBarHeight (32) + ScenarioDialogueBottomPadding (8)
        private float currentScale = 1f;
        private bool initialPanApplied;

        [Serializable] private sealed class Art
        {
            public string schema;
            public int[][] distanceSlots;
            public float[][] distanceScales;
            public FaceType[] faceTypes;
            public CollisionSet[] collisions;
            public VoiceSet[] voices;
        }
        [Serializable] private sealed class FaceType
        { public int phase, selector, eyebrow, eye, mouth, cheek; }
        [Serializable] private sealed class CollisionSet
        { public int girl; public Region[] regions; }
        [Serializable] private sealed class Region
        { public int part, x, y, width, height; }
        [Serializable] private sealed class VoiceSet
        { public int girl; public VoiceRow[] rows; }
        [Serializable] private sealed class VoiceRow
        { public ushort id; public byte phase, regions, rating, gesture, layout; }

        private readonly List<Sprite> ownedSprites = new List<Sprite>();
        private readonly LovePlusOvernightTouchInput touch = new LovePlusOvernightTouchInput();
        private readonly Image[] hearts = new Image[12];
        private readonly LovePlusTravelDreamFaceState.Mouth[] mouths = new LovePlusTravelDreamFaceState.Mouth[6];
        private LovePlusLoverTravelSession travel;
        private LovePlusLoverTravelOvernight room;
        private LovePlusTravelDreamLayerGraph graph;
        private LovePlusTravelDreamFaceState face;
        private Art art;
        private Region[] touchRegions;
        private RectTransform frame;
        private LovePlusTexturedButton wake;
        private LovePlusTexturedButton exitReplayButton;
        private RectTransform heartsRoot;
        private Image touchEffect;
        private Sprite positiveTouch, repeatedTouch;
        private Vector2 effectOrigin;
        private float effectAge, effectDirection;
        private LovePlusDreamDialogueUi talkWindow;
        private UnityScenarioAudioSink audio;
        private UnityScenarioScreenSink screen, roomShade;
        private UnityScenarioPresentationSink dialogue;
        private ScenarioRuntimeDriver driver;
        private LovePlusTravelOvernightCommands overnightCommands;
        private LovePlusScriptCallingNameVoice nameVoice;
        private LovePlusLoverDateTextScope nameText;
        private AudioSource voice;
        private LovePlusNativeLipSyncTrack lipSync;
        private readonly float[] voiceSamples = new float[1024];
        private Func<ulong, LovePlusLoadedScenario> loadRoute;
        private Func<DateTime> now;
        private Action onWake;
        private Action<string> onFault;
        private Action<ulong, DateTime> onRecorded;
        private ulong token;
        private DateTime scriptStarted;
        private uint scriptStatus = 3, voiceId;
        private int slot, girl, hair, eye, mouth, brow, pointerId, pointerStartedFrame;
        private Camera pointerCamera;
        private Vector2 pointerPosition, pointerPrevious;
        private bool cheek, pointerHeld, childFinished, waking, stopped, paused;
        private float faceTime, viewPan, viewFit;
        private long lastQueuePollSecond = long.MinValue;
        private bool eventDue;
        private string failure;
        internal bool IsPlaying => !stopped && room != null;
        internal ScenarioRuntime ActiveRuntime => driver?.Runtime;
        internal bool ReplayDialogueVisible => IsPlaying && talkWindow?.IsVisible == true;
        internal bool ReplayOpeningReady => IsPlaying && screen != null && !screen.IsFading && !roomShade.IsFading;

        internal void Play(LovePlusDemoBootstrap bootstrap, LovePlusLoverTravelSession owner,
            Func<DateTime> clock, Func<ulong, LovePlusLoadedScenario> routes, Func<uint, AudioClip> voiceResolver,
            LovePlusAudioDocument audioDocument, LovePlusGameSettingsState settings,
            LovePlusDialogueTextResolver textResolver, Action<ulong, DateTime> record, Action wakeCompleted, Action<string> failed)
        {
            travel = owner;
            now = clock;
            loadRoute = routes;
            onRecorded = record;
            onWake = wakeCompleted;
            onFault = failed;
            girl = (int)owner.Progression.LoverMode.GirlId;
            hair = owner.OvernightHairSlot;
            var manifest = LovePlusResources.Load<TextAsset>(ResourceRoot + "presentation");
            art = manifest == null ? null : JsonConvert.DeserializeObject<Art>(manifest.text);
            if (art?.schema != "loveplus-overnight-presentation-v1")
                throw new InvalidDataException("Original travel overnight presentation is unavailable.");
            touchRegions = art.collisions.Single(row => row.girl == girl).regions;
            var voices = art.voices.Single(row => row.girl == girl).rows
                .Select(row => new LovePlusLoverTravelOvernight.VoiceRow(row.id, row.phase, row.regions,
                    row.rating, row.gesture, row.layout)).ToArray();
            room = owner.OpenOvernight(voices);
            LovePlusLoverTravelOvernight.ScenarioCue? replayCue = owner.IsReplay
                ? room.BeginReplay(owner.ReplayToken, now()) : null;
            var opening = replayCue?.Token ?? room.Begin(now());

            var canvas = gameObject.AddComponent<Canvas>();
            gameObject.AddComponent<GraphicRaycaster>();
            gameObject.AddComponent<Image>().color = Color.black;
            frame = NewRect("Travel Overnight Room", transform);
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            frame.offsetMin = frame.offsetMax = Vector2.zero;
            frame.gameObject.AddComponent<RectMask2D>();
            var stage = NewRect("Travel Overnight Art", frame);
            stage.anchorMin = Vector2.zero;
            stage.anchorMax = Vector2.one;
            stage.offsetMin = stage.offsetMax = Vector2.zero;
            graph = new LovePlusTravelDreamLayerGraph(stage, girl * 3 + owner.Kind, 0,
                ResourceRoot + "presentation", art.schema);
            roomShade = stage.gameObject.AddComponent<UnityScenarioScreenSink>();
            roomShade.Initialize(stage.gameObject.AddComponent<Canvas>());
            face = new LovePlusTravelDreamFaceState(owner.State.NextRandom);
            for (var i = 0; i < mouths.Length; i++) mouths[i] = new LovePlusTravelDreamFaceState.Mouth();
            ApplyRoomPose();
            SetFaceType(0);
            BuildControls(bootstrap);

            voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.volume = settings?.VoiceVolume ?? 1f;
            audio = gameObject.AddComponent<UnityScenarioAudioSink>();
            audio.Initialize(audioDocument, voice);
            audio.SetUserVolume(ScenarioAudioBus.BackgroundMusic, settings?.BgmVolume ?? 1f);
            audio.SetUserVolume(ScenarioAudioBus.SoundEffect, settings?.SoundEffectVolume ?? 1f);
            audio.SetUserVolume(ScenarioAudioBus.Environment, settings?.SoundEffectVolume ?? 1f);
            talkWindow = bootstrap.CreateDreamDialogueUi(frame, voice, resolver: textResolver);
            nameText = new LovePlusLoverDateTextScope(textResolver, LovePlusFriendMailTextCatalog.LoadFromResources());
            dialogue = gameObject.AddComponent<UnityScenarioPresentationSink>();
            dialogue.Initialize(voice, null, null, null, null);
            dialogue.VoiceResolver = id => voiceResolver?.Invoke(id) ??
                LovePlusResources.Load<AudioClip>($"LovePlusDemo/Audio/voice_{id:D6}");
            dialogue.VoiceStarted += id => lipSync = LovePlusNativeLipSyncData.Find(id);
            dialogue.DialogueRequested += ShowLine;
            screen = gameObject.AddComponent<UnityScenarioScreenSink>();
            screen.Initialize(canvas);
            driver = gameObject.AddComponent<ScenarioRuntimeDriver>();
            driver.Completed += _ => childFinished = true;
            driver.Faulted += error => failure = error.ToString();
            Fit();
            screen.Fade(true, 1, 1);
            screen.Fade(false, 1, LovePlusTravelOvernightCommands.FadeDurationMilliseconds);
            UpdateOverlayControlVisibility();
            if (opening != 0)
                StartScript(opening, replayCue?.Status ?? 6u, replayCue.HasValue ? replayCue.Value.VoiceId : room.FutonDistance);
        }

        private void BuildControls(LovePlusDemoBootstrap bootstrap)
        {
            wake = LovePlusTexturedButton.Create(frame, bootstrap.UiFont,
                "Travel Wake Up", "起床", Vector2.zero, new Vector2(50, 20),
                () => BeginWake(playerPressed: true), fontSize: 9);
            var wakeRect = (RectTransform)wake.transform;
            wakeRect.anchorMin = wakeRect.anchorMax = new Vector2(1, 1);
            wakeRect.pivot = new Vector2(1, 1);
            if (travel.IsReplay)
            {
                wake.gameObject.SetActive(false);
                if (!travel.IsGalleryReplay)
                {
                    exitReplayButton = LovePlusTexturedButton.Create(frame, bootstrap.UiFont,
                        "Travel Overnight Exit Replay", "退出回放", Vector2.zero, new Vector2(64, 20),
                        () => { if (IsPlaying) onWake?.Invoke(); }, fontSize: 9);
                    var exitRect = (RectTransform)exitReplayButton.transform;
                    exitRect.anchorMin = exitRect.anchorMax = new Vector2(1, 1);
                    exitRect.pivot = new Vector2(1, 1);
                }
            }
            heartsRoot = NewRect("Travel Overnight Hearts", frame);
            var heart = LoadSprite("heartbig_red");
            for (var i = 0; i < hearts.Length; i++)
            {
                var graphic = NewRect("Travel Heart", heartsRoot).gameObject.AddComponent<Image>();
                graphic.sprite = heart;
                graphic.preserveAspect = true;
                graphic.raycastTarget = false;
                hearts[i] = graphic;
            }
            touchEffect = NewRect("Travel Overnight Touch Feedback", frame).gameObject.AddComponent<Image>();
            touchEffect.preserveAspect = true;
            touchEffect.raycastTarget = false;
            touchEffect.enabled = false;
            positiveTouch = heart;
            repeatedTouch = LoadSprite("heartbig_blue");
        }

        private void Fit()
        {
            var rect = frame.rect;
            viewFit = Mathf.Min(rect.width / 400f, rect.height / 720f);
            var desiredScale = viewFit * art.distanceScales[room.LayoutSlot][0] *
                (girl == 2 && room.LayoutSlot == 0 ? .9f : 1f);
            // Cover the viewport cleanly on tall phones so top/bottom black bars never appear.
            var coverScale = rect.width > 1f && rect.height > 1f
                ? Mathf.Max(rect.width / ArtWidth, rect.height / ArtHeight)
                : 0f;
            currentScale = Mathf.Max(desiredScale, coverScale);
            if (!initialPanApplied && rect.height > 1f)
            {
                initialPanApplied = true;
                viewPan = 0f;
            }
            ClampViewPan(rect.height);
            graph.Root.localEulerAngles = new Vector3(0f, 0f, 90f);
            graph.Root.localScale = Vector3.one * currentScale;
            graph.Root.anchoredPosition = new Vector2(0f, viewPan * viewFit);
            var canvas = frame.GetComponentInParent<Canvas>().rootCanvas;
            var canvasRect = (RectTransform)canvas.transform;
            var safe = LovePlusSafeArea.ContentSafeArea;
            var top = (Screen.height > 0 ? (Screen.height - safe.yMax) * canvasRect.rect.height / Screen.height : 0);
            var bottom = (Screen.height > 0 ? safe.yMin * canvasRect.rect.height / Screen.height : 0);
            var left = (Screen.width > 0 ? safe.xMin * canvasRect.rect.width / Screen.width : 0);
            var right = (Screen.width > 0 ? (Screen.width - safe.xMax) * canvasRect.rect.width / Screen.width : 0);
            var wakeRect = (RectTransform)wake.transform;
            var controlScale = Mathf.Min(rect.width - left - right, 540) / 240f;
            wakeRect.localScale = Vector3.one * controlScale;
            wakeRect.anchoredPosition = new Vector2(-right - 6 * controlScale, -top - 6 * controlScale);
            if (exitReplayButton != null)
            {
                var exitRect = (RectTransform)exitReplayButton.transform;
                exitRect.localScale = Vector3.one * controlScale;
                exitRect.anchoredPosition = new Vector2(-right - 6 * controlScale, -top - 6 * controlScale);
                exitReplayButton.transform.SetAsLastSibling();
            }
            heartsRoot.anchorMin = heartsRoot.anchorMax = Vector2.one;
            heartsRoot.anchoredPosition = new Vector2(-right - 14 * controlScale, -top - 34 * controlScale);
            for (var i = 0; i < hearts.Length; i++)
            {
                hearts[i].rectTransform.sizeDelta = new Vector2(13, 13) * controlScale;
                hearts[i].rectTransform.anchoredPosition = new Vector2(-(i % 6) * 14, -(i / 6) * 14) * controlScale;
                hearts[i].enabled = i < room.Hearts;
            }
            var dialogueWidth = rect.width - left - right;
            var dialogueScale = Mathf.Max(.01f, dialogueWidth / 240f);
            talkWindow.Fit(dialogueWidth, bottom + ScenarioDialogueBottomOffset * dialogueScale);
        }

        private void UpdateOverlayControlVisibility()
        {
            var obscured = waking
                || (screen != null && (screen.IsFading || screen.OverlayAlpha > 0.01f))
                || (roomShade != null && (roomShade.IsFading || roomShade.OverlayAlpha > 0.01f));
            if (wake != null)
            {
                var showWake = travel != null && !travel.IsReplay && !obscured;
                if (wake.gameObject.activeSelf != showWake)
                    wake.gameObject.SetActive(showWake);
            }
            if (heartsRoot != null)
            {
                var showHearts = !obscured;
                if (heartsRoot.gameObject.activeSelf != showHearts)
                    heartsRoot.gameObject.SetActive(showHearts);
            }
        }

        private void StartScript(ulong next, uint status, uint id)
        {
            RetireTouch();
            var loaded = loadRoute(next);
            var route = loaded.Presentations ??
                throw new InvalidDataException($"Travel overnight dialogue is unavailable for {next:x16}.");
            loaded.SceneData.RequireObject(loaded.ScenarioObject.index);
            route.ResetPresentationCursors();
            overnightCommands?.Dispose();
            nameVoice?.Dispose();
            scriptStatus = status;
            voiceId = id;
            token = next;
            scriptStarted = now();
            childFinished = false;
            var barrier = new ScenarioAllPresentationBarrier(
                () => screen.IsFading || roomShade.IsFading, () => dialogue.IsVoiceSequencePlaying, () => audio.IsFading);
            // Script fadeout/fadein commands shade the overnight room stage beneath
            // the dialogue window (matching dual-screen separation), while `screen`
            // remains reserved for full-room entry and wake transitions.
            var commands = LovePlusNativeCommands.CreateDefault(dialogue, audio: audio, screen: roomShade,
                sceneDataCatalog: route, createAllWaitTicket: barrier.CreateWaitTicket);
            overnightCommands = new LovePlusTravelOvernightCommands(this, barrier, (_, id) =>
                id is 6 or 7 && roomShade.IsFading);
            overnightCommands.Configure(commands);
            commands.CompatibilityFallbackApplied += (_, operation) =>
                throw new NotSupportedException("Travel overnight has no host for opcode " + operation.FunctionId);
            driver.Initialize(travel.State, commands, new SceneDataPresentationDispatchHandler(route, dialogue), loaded.Scripts,
                new ScenarioTicketCompletionSet(overnightCommands, barrier, audio, dialogue, roomShade, screen));
            driver.Runtime.RejectGenericPortableCommands = true;
            var profile = travel.IsReplay ? travel.ReplayProfile : travel.Story.Profile;
            driver.Runtime.BindScriptInputs(scriptStarted, profile);
            var names = LovePlusFriendMailTextCatalog.LoadFromResources();
            LovePlusLoverScriptNameText.Initialize(travel.State, travel.Progression.LoverMode, profile,
                names, nameText.SetNativeSlot, nameText.SetNativeSlotUnavailable, newScope: true);
            var vm = driver.Runtime;
            nameVoice = new LovePlusScriptCallingNameVoice(vm, profile, (uint)girl, false, 0, names,
                nameText.SetNativeSlot, () => IsPlaying && !waking && ReferenceEquals(driver?.Runtime, vm));
            dialogue.SpecialVoiceResolver = nameVoice.Resolve;
            StartMouth();
            driver.StartScenario(loaded.ScenarioObject, (int)(next & 0xffff));
        }

        private void ShowLine(SceneDialogueLine line)
        {
            var runtime = driver.Runtime;
            talkWindow.ShowLine(line, () =>
            {
                if (!IsPlaying || waking || !ReferenceEquals(driver.Runtime, runtime) ||
                    runtime.PendingTicket?.Kind != ScenarioTicketKind.Dialogue) return;
                talkWindow.Hide();
                try { driver.ResumePending(); }
                catch (Exception error) { failure = error.ToString(); }
            });
        }

        private void Update()
        {
            if (!IsPlaying || paused) return;
            try
            {
                if (failure != null) { var error = failure; failure = null; onFault?.Invoke(error); return; }
                UpdateOverlayControlVisibility();
                if (waking)
                {
                    if (!screen.IsFading) onWake?.Invoke();
                    return;
                }
                Fit();
                var delta = Time.unscaledDeltaTime;
                graph.Advance(delta);
                AdvanceTouchEffect(delta);
                faceTime = Mathf.Min(faceTime + delta, .25f);
                while (faceTime >= 1f / 60f)
                {
                    TickFace();
                    faceTime -= 1f / 60f;
                }
                wake.interactable = AcceptsWake();
                if (childFinished)
                {
                    if (travel.IsReplay) { onWake?.Invoke(); return; }
                    var completedAt = now();
                    childFinished = false;
                    var completed = token;
                    token = 0;
                    scriptStatus = 3;
                    StopMouth();
                    talkWindow.Hide();
                    onRecorded?.Invoke(completed, scriptStarted);
                    SetFade(brighten: true);
                    if (room.CompleteReaction(completed, completedAt)) ApplyPhaseDefault();
                    else room.ObserveChildCompleted(completedAt);
                }
                if (travel.IsReplay || token != 0 || IsCommandBusy(0)) return;
                var clock = now();
                var day = travel.OvernightDay(clock);
                var second = clock.Ticks / TimeSpan.TicksPerSecond;
                if (lastQueuePollSecond != second)
                {
                    lastQueuePollSecond = second;
                    eventDue = travel.OvernightEventIsDue(clock);
                }
                if (LovePlusLoverTravelOvernight.ShouldWake(day, clock.Hour) || eventDue)
                { BeginWake(); return; }
                var next = room.TrySelectReaction();
                if (next != 0) { StartScript(next, 2, room.ScenarioValue); return; }
                if (TickTouch(clock, delta)) return;
                var phase = room.Phase;
                var cue = room.AdvanceClock(clock);
                if (phase != room.Phase) ApplyPhaseDefault();
                if (cue.Token != 0) StartScript(cue.Token, cue.Status, cue.VoiceId);
            }
            catch (Exception error) { onFault?.Invoke(error.ToString()); }
        }

        private void TickFace()
        {
            var playing = voice.isPlaying;
            var peak = 0f;
            if (playing)
            {
                voice.GetOutputData(voiceSamples, 0);
                // Match original 6d959c 560-sample window and undo user voice volume scaling.
                for (var i = voiceSamples.Length - 560; i < voiceSamples.Length; i++)
                    peak = Mathf.Max(peak, Mathf.Abs(voiceSamples[i]));
                if (voice.volume > .001f) peak /= voice.volume;
            }
            var phoneme = playing && lipSync != null ? lipSync.MouthAt((int)(voice.time * 1000)) : -1;
            for (var i = 0; i < mouths.Length; i++)
            {
                var pose = i;
                face.TickEye(i, graph.HasFinished(Eyes, i), act => graph.Play(Eyes, pose, act, true),
                    act => graph.Enqueue(Eyes, pose, act), () => graph.Restart(Eyes, pose));
                face.TickMouth(mouths[i], graph.CurrentAct(Mouth, i), i == slot,
                    playing, 4, peak, phoneme, act => graph.Play(Mouth, pose, act, true),
                    frameIndex => graph.FreezeFrame(Mouth, pose, frameIndex));
                graph.SetVisible("other", i, i == slot && graph.CurrentAct(Eyes, i) == 0 && graph.HasFinished(Eyes, i));
            }
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (travel?.IsReplay == true) return;
            if (!AcceptsWake() || pointerHeld) return;
            pointerId = data.pointerId;
            pointerHeld = true;
            pointerStartedFrame = Time.frameCount;
            pointerCamera = data.pressEventCamera;
            pointerPosition = pointerPrevious = data.position;
            var part = HitRegion(data.position, pointerCamera, out var point);
            touch.Begin(room.CanTouch ? part : -1, point.x, point.y);
            if (!touch.IsOnRegion) return;
            room.ObserveInput(now());
            audio.PlayFrameSynchronizedEffect(0x01000347);
        }

        public void OnInitializePotentialDrag(PointerEventData data)
        {
            if (pointerHeld && pointerId == data.pointerId) data.useDragThreshold = false;
        }

        public void OnDrag(PointerEventData data)
        {
            if (travel?.IsReplay == true) return;
            if (pointerHeld && data.pointerId == pointerId) pointerPosition = data.position;
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (!pointerHeld || pointerId != data.pointerId) return;
            var reaction = AcceptsWake() && room.CanTouch ? touch.Release() : null;
            var position = pointerPrevious;
            var camera = pointerCamera;
            RetireTouch();
            if (!reaction.HasValue) return;
            try
            {
                PresentTouchReaction(reaction.Value, position, camera, now());
            }
            catch (Exception error) { failure = error.ToString(); }
        }

        private bool TickTouch(DateTime clock, float delta)
        {
            if (!pointerHeld || Time.frameCount == pointerStartedFrame) return false;
            if (touch.IsPanning)
            {
                if (viewFit > 0f &&
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(frame, pointerPosition, pointerCamera, out var local) &&
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(frame, pointerPrevious, pointerCamera, out var previous))
                    MoveView((local.y - previous.y) / viewFit);
                pointerPrevious = pointerPosition;
                return false;
            }

            var part = HitRegion(pointerPosition, pointerCamera, out var point);
            var reaction = touch.Sample(part, point.x, point.y, delta, out var scrubSound);
            pointerPrevious = pointerPosition;
            room.ObserveInput(clock);
            if (scrubSound) audio.PlayFrameSynchronizedEffect(0x0100034e);
            if (!reaction.HasValue) return false;
            PresentTouchReaction(reaction.Value, pointerPosition, pointerCamera, clock);
            return true;
        }

        private int HitRegion(Vector2 position, Camera camera, out Vector2Int touchPoint)
        {
            touchPoint = default;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(graph.Root, position, camera, out var point))
                return -1;
            // Collision shapes are in upright touch space. The BCLYT is sideways.
            var x = Mathf.RoundToInt(-point.y);
            var y = Mathf.RoundToInt(point.x);
            touchPoint = new Vector2Int(x, y);
            return Array.Find(touchRegions, hit =>
                Mathf.Abs(x - hit.x) <= hit.width * .5f && Mathf.Abs(y - hit.y) <= hit.height * .5f)?.part ?? -1;
        }

        private void RetireTouch()
        {
            pointerHeld = false;
            pointerCamera = null;
            touch.Reset();
        }

        private void PresentTouchReaction(LovePlusOvernightTouchInput.Reaction reaction, Vector2 position, Camera camera, DateTime clock)
        {
            var feedback = room.ApplyTouch(reaction.Region, reaction.Gesture, clock);
            audio.PlayFrameSynchronizedEffect(feedback.SoundEffect);
            ShowTouchEffect(position, camera, feedback);
            StartScript(feedback.Token, feedback.ScenarioStatus, feedback.VoiceId);
        }

        private void MoveView(float delta)
        {
            viewPan += delta;
            ClampViewPan(frame != null ? frame.rect.height : 0f);
        }

        private void ClampViewPan(float viewportHeight)
        {
            if (viewportHeight <= 1f || viewFit <= 0.0001f || currentScale <= 0.0001f)
            {
                viewPan = Mathf.Clamp(viewPan, -220f, 22f);
                return;
            }
            var maxPanPixels = Mathf.Max(0f, ArtHeight * 0.5f * currentScale - viewportHeight * 0.5f);
            var maxPanUnits = maxPanPixels / viewFit;
            viewPan = Mathf.Clamp(viewPan, -maxPanUnits, maxPanUnits);
        }

        private void ShowTouchEffect(Vector2 position, Camera camera, LovePlusLoverTravelOvernight.TouchFeedback feedback)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(frame, position, camera, out effectOrigin);
            touchEffect.rectTransform.sizeDelta = Vector2.one * frame.rect.width * .085f;
            touchEffect.sprite = feedback.Rating == LovePlusLoverTravelOvernight.TouchRating.Repeated
                ? repeatedTouch : positiveTouch;
            touchEffect.enabled = true;
            effectAge = 0f;
            effectDirection = feedback.SwayRight ? 1f : -1f;
            AdvanceTouchEffect(0f);
        }

        private void AdvanceTouchEffect(float delta)
        {
            if (!touchEffect.enabled) return;
            effectAge += delta;
            var t = Mathf.Clamp01(effectAge / .65f);
            var width = frame.rect.width;
            touchEffect.rectTransform.anchoredPosition = effectOrigin +
                new Vector2(Mathf.Sin(t * Mathf.PI) * width * .035f * effectDirection, t * width * .12f);
            touchEffect.color = new Color(1f, 1f, 1f, 1f - t);
            touchEffect.enabled = t < 1f;
        }

        private bool AcceptsWake() => IsPlaying && !paused && !waking && token == 0 && !IsCommandBusy(0);
        private void BeginWake(bool playerPressed = false)
        {
            if (!AcceptsWake()) return;
            waking = true;
            RetireTouch();
            if (playerPressed) audio.PlayFrameSynchronizedEffect(0x0100031a);
            wake.interactable = false;
            UpdateOverlayControlVisibility();
            screen.Fade(true, 1, LovePlusTravelOvernightCommands.FadeDurationMilliseconds);
        }

        private int FacePhase => room.Phase == 1 || room.Phase == 5 ? 1 :
            room.Phase is 2 or 3 or 6 ? 2 : 0;

        private void ApplyRoomPose()
        {
            slot = art.distanceSlots[room.LayoutSlot][hair];
            MoveView(0f);
            graph.Play("bg", 0, slot, true);
            for (var i = 0; i < mouths.Length; i++)
            {
                graph.Play(Brow, i, 0, true);
                graph.Play(Eyes, i, 0, true);
                graph.Play(Mouth, i, 1, true);
                graph.SetVisible(Cheek, i, false);
                graph.SetVisible("other", i, false);
            }
        }

        private void ApplyPhaseDefault()
        {
            ApplyRoomPose();
            SetFaceType(0);
        }

        public void SetEyes(uint selector)
        {
            eye = FacePhase == 0 ? (int)selector : FacePhase + 4;
            if (eye >= 0 && eye * 3 + 2 < graph.ActCount(Eyes, slot))
                LovePlusTravelDreamFaceState.QueueEye(face.Eyes[slot], graph.CurrentAct(Eyes, slot), eye);
        }

        public void SetMouth(uint selector)
        {
            if (selector >= graph.ActCount(Mouth, slot) / 2) return;
            mouth = (int)selector;
            graph.Play(Mouth, slot, mouth * 2 + 1, true);
        }

        public void SetEyebrow(uint selector)
        {
            if (selector >= graph.ActCount(Brow, slot)) return;
            brow = (int)selector;
            graph.Play(Brow, slot, brow, true);
        }

        public void SetCheek(bool enabled)
        {
            cheek = enabled;
            graph.SetVisible(Cheek, slot, enabled);
        }

        public void SetFaceType(uint selector)
        {
            var expression = Array.Find(art.faceTypes, entry => entry.phase == FacePhase && entry.selector == selector)
                ?? Array.Find(art.faceTypes, entry => entry.phase == 0 && entry.selector == 0);
            SetEyebrow((uint)expression.eyebrow);
            SetEyes((uint)expression.eye);
            SetMouth((uint)expression.mouth);
            SetCheek(expression.cheek != 0);
        }

        public void ChangeScene(uint selector)
        {
            RetireTouch();
            var mouthEnabled = mouths[slot].Enabled;
            room.ChangePhase((int)selector, now());
            ApplyRoomPose();
            mouths[slot].Enabled = mouthEnabled;
            SetEyebrow((uint)brow);
            SetEyes((uint)eye);
            SetMouth((uint)mouth);
            SetCheek(cheek);
            if (roomShade != null && (roomShade.IsFading || roomShade.OverlayAlpha > 0f))
                SetFade(brighten: true);
        }

        public void SetFade(bool brighten)
        {
            if (roomShade.IsFading || !Mathf.Approximately(roomShade.OverlayAlpha, brighten ? 0f : 1f))
                roomShade.Fade(!brighten, brighten ? 12u : 1u, LovePlusTravelOvernightCommands.FadeDurationMilliseconds);
        }
        public void StartMouth() => mouths[slot].Enabled = true;
        public void StopMouth() { foreach (var state in mouths) state.Enabled = false; }
        public uint ReadAndResetScenarioStatus() { var result = scriptStatus; scriptStatus = 3; return result; }
        public uint ReadVoiceId() => voiceId;
        public bool IsCommandBusy(uint commandId) => screen.IsFading || roomShade.IsFading;

        internal static void SetSleepButtonArt(Button button)
        {
            var owner = button.gameObject.AddComponent<LovePlusOvernightButtonArt>();
            owner.Bind(button);
        }

        private Sprite LoadSprite(string name)
        {
            var sprite = CreateMenuSprite(name);
            ownedSprites.Add(sprite);
            return sprite;
        }

        internal static Sprite CreateMenuSprite(string name)
        {
            var texture = LovePlusResources.Load<Texture2D>(ResourceRoot + "Menu/" + name);
            if (texture == null) throw new InvalidDataException("Original travel overnight artwork is missing: " + name);
            var rect = OriginalMenuRect(name, texture.width, texture.height);
            return Sprite.Create(texture, rect, Vector2.one * .5f, 1f);
        }

        private static Rect OriginalMenuRect(string name, int width, int height)
        {
            // Original Package_05416 TEXI assets pad to power-of-two dimensions;
            // crop to their authored (ow, oh) top-left sub-rectangle.
            int ow = width, oh = height;
            if (name == "wakeup_00" || name == "wakeup_01") { ow = 86; oh = 26; }
            else if (name == "heartbig_red" || name == "heartbig_blue") { ow = 34; oh = 34; }
            else if (name == "heartsmall_red" || name == "heartsmall_blue") { ow = 24; oh = 24; }
            else if (name == "ef_00") { ow = 34; oh = 42; }
            ow = Mathf.Min(ow, width);
            oh = Mathf.Min(oh, height);
            return new Rect(0, height - oh, ow, oh);
        }

        private static RectTransform NewRect(string label, Transform parent)
        {
            var rect = new GameObject(label, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            RetireTouch();
            driver?.SetPaused(value);
            talkWindow?.SetPaused(value);
            if (voice != null) { if (value) voice.Pause(); else voice.UnPause(); }
        }

        internal void Stop()
        {
            if (stopped) return;
            stopped = true;
            RetireTouch();
            onWake = null;
            onFault = null;
            onRecorded = null;
            gameObject.SetActive(false);
            overnightCommands?.Dispose();
            nameVoice?.Dispose();
            nameText?.Dispose();
            talkWindow?.Dispose();
            graph?.Dispose();
            foreach (var sprite in ownedSprites) Destroy(sprite);
            ownedSprites.Clear();
        }

        private void OnDestroy() => Stop();
    }
}
