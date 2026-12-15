using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Owns a Dream VM and all its presentation work. It has no persistent
    /// session or save-store reference; the only writable gallery callback is
    /// invoked once a prepared scene has successfully started.
    /// </summary>
    public sealed class LovePlusDreamGalleryPlayback : MonoBehaviour
    {
        private RectTransform frame;
        private LovePlusDreamPresentation view;
        private LovePlusDreamSession session;
        private UnityScenarioPresentationSink dialogue;
        private LovePlusNativeLipSyncTrack voiceMouthTrack;
        private UnityScenarioAudioSink audio;
        private UnityScenarioScreenSink screen;
        private ScenarioRuntimeDriver driver;
        private ScenarioAllPresentationBarrier commonBarrier;
        private AudioSource voice;
        private Text subtitle;
        private LovePlusDreamDialogueUi gameDialogue;
        private RectTransform stage;
        private readonly List<string> hints = new List<string>();
        private bool hintDialoguePending;
        private float hintIdleSeconds;
        private string selectedHint;
        private float safeBottom;
        private Sprite hintSprite;
        private Button advance;
        private Button retryText;
        private Font font;
        private LovePlusDialogueTextResolver textResolver;
        private LovePlusLoverDateTextScope nameText;
        private LovePlusScriptCallingNameVoice nameVoice;
        private ulong dreamToken;
        private bool waitingForText, applicationPaused, pointerHeld;
        private int pointerId;
        private IDisposable gyroLease;
        private bool gyroAcquired, skipNextAdvance;
        private Text gestureStatus;
        private GameObject gestureControls;
        private bool hintAvoidsBottomTarget;
        private int presentedSpeechAttempt = -1;
        private int submittedSpeechAttempt = -1;
        private bool finishRequested;
        private string failure;
        private Action<string> closed;
        private readonly Dictionary<long, ScenarioAsyncTicket> combinedWaits = new Dictionary<long, ScenarioAsyncTicket>();

        public bool IsPlaying { get; private set; }
        public bool IsNaturalSleep { get; private set; }
        public bool IsWaitingForText => waitingForText;
        public LovePlusDreamPlaybackOutcome Outcome { get; private set; }
        public bool CompletedNormally => Outcome == LovePlusDreamPlaybackOutcome.Completed;
        public LovePlusDreamSession Session => session;
        public ScenarioRuntime Runtime => driver?.Runtime;
        public LovePlusDreamPresentation Presentation => view;
        public static bool Supports(LovePlusDreamGalleryEntry entry) =>
            entry != null && LovePlusDreamSession.SupportsToken(entry.Token);

        public void Play(LovePlusDreamGalleryEntry entry, LovePlusLoadedScenario loaded,
            Font uiFont, LovePlusAudioDocument audioDocument, Func<uint, AudioClip> voiceResolver,
            LovePlusGameSettingsState settings, Action started, Action<string> onClosed,
            ScenarioGameState state = null, bool naturalSleep = false,
            LovePlusDialogueTextResolver dialogueTextResolver = null,
            LovePlusPlayerProfile callingProfile = null, uint? callingProfileGirl = null, bool forceCallingKind = false)
        {
            if (IsPlaying) throw new InvalidOperationException("A dream is already playing.");
            if (!Supports(entry)) throw new NotSupportedException("此梦境尚未接入播放。");
            if (loaded == null || loaded.ScenarioObject.route.Key != (entry.Token & ~0xffffUL))
                throw new ArgumentException("Dream script does not match the selected gallery entry.");
            if (naturalSleep && (state == null || callingProfile == null))
                throw new ArgumentException("Natural dream playback requires its isolated state and actual sleeping Profile.");
            var playingState = state ?? LovePlusDreamGalleryReplayContext.CreateState(entry);
            var playingNames = LovePlusDreamGalleryReplayContext.CreateNameState(naturalSleep ? state : null);
            var namesText = LovePlusFriendMailTextCatalog.LoadFromResources();
            var namesProfile = callingProfile ?? new LovePlusPlayerProfile(
                namesText.Resolve(0x718a, 2), namesText.Resolve(0x718a, 3),
                namesText.Resolve(0x718a, 4), namesText.Resolve(0x718a, 5), 1, 1);
            var namesGirl = naturalSleep ? callingProfileGirl : uint.MaxValue;
            // Resolve every authored voice before clearing NEW or entering playback.
            // A partial content install must fail preparation, not play silently.
            var preparedVoices = new Dictionary<uint, AudioClip>();
            var records = loaded.SceneData?.RequireObject(loaded.ScenarioObject.index).records
                ?? throw new InvalidOperationException("Dream dialogue data is missing.");
            var prepareIds = new HashSet<uint>();
            foreach (var cue in records.Where(record => record != null).SelectMany(SceneDataPresentationBinding.CreateVoiceCues))
            {
                if (!LovePlusNativeNameVoice.IsReserved(cue.VoiceId)) { prepareIds.Add(cue.VoiceId); continue; }
                //Validate the actual initial reader. Native104 may later select
                //another known code, so prepare its possible physical clips too.
                LovePlusScriptCallingNameVoice.ResolveCurrent(cue.VoiceId, playingNames, namesProfile, namesGirl,
                    forcedKind: forceCallingKind ? 0u : (uint?)null);
                for (var kind = 0; kind < 5; kind++)
                    if (LovePlusLoverPlayerNameSession.TryReadPronunciation(playingNames, kind, out var code) &&
                        LovePlusNativeNameVoice.Lookup(code, (int)(cue.VoiceId & 3)) is uint resolved)
                        prepareIds.Add(resolved);
            }
            var fallbackVoiceResolver = voiceResolver;
            foreach (var id in prepareIds)
            {
                var clip = fallbackVoiceResolver?.Invoke(id) ?? LovePlus.Content.LovePlusResources.Load<AudioClip>($"LovePlusDemo/Audio/voice_{id:D6}");
                if (clip == null) throw new InvalidOperationException($"Dream voice {id:D6} is unavailable.");
                preparedVoices.Add(id, clip);
            }
            voiceResolver = id => preparedVoices.TryGetValue(id, out var clip)
                ? clip
                : fallbackVoiceResolver?.Invoke(id) ?? LovePlus.Content.LovePlusResources.Load<AudioClip>($"LovePlusDemo/Audio/voice_{id:D6}");
            IsNaturalSleep = naturalSleep;
            Outcome = LovePlusDreamPlaybackOutcome.Cancelled;
            dreamToken = entry.Token;
            font = uiFont;
            textResolver = naturalSleep && dialogueTextResolver != null ? dialogueTextResolver :
                new LovePlusDialogueTextResolver(new LovePlusDialogueProfile(namesProfile.FamilyName, namesProfile.GivenName,
                    namesProfile.GivenName, namesProfile.GivenName, namesText.Resolve(0x201, 0),
                    namesText.Resolve((ushort)(0x202 + entry.Girl), 0), namesText.Resolve(0x202, 0),
                    namesText.Resolve(0x204, 0), namesText.Resolve(0x203, 0)));
            closed = onClosed;
            presentedSpeechAttempt = submittedSpeechAttempt = -1;
            IsPlaying = true;
            try
            {
                voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.volume = settings?.VoiceVolume ?? 1;
                BuildUi(entry);
                audio = gameObject.AddComponent<UnityScenarioAudioSink>();
                audio.Initialize(audioDocument, voice);
                view.SoundEffectRequested += audio.PlayFrameSynchronizedEffect;
                audio.SetUserVolume(ScenarioAudioBus.BackgroundMusic, settings?.BgmVolume ?? 1);
                audio.SetUserVolume(ScenarioAudioBus.SoundEffect, settings?.SoundEffectVolume ?? 1);
                audio.SetUserVolume(ScenarioAudioBus.Environment, settings?.SoundEffectVolume ?? 1);
                dialogue = gameObject.AddComponent<UnityScenarioPresentationSink>();
                dialogue.VoiceStarted += id => voiceMouthTrack = LovePlusNativeLipSyncData.Find(id);
                dialogue.Initialize(voice, null, null, null, null);
                dialogue.VoiceResolver = voiceResolver;
                dialogue.DialogueRequested += ShowDialogue;
                dialogue.ChoicesRequested += ShowChoices;
                screen = gameObject.AddComponent<UnityScenarioScreenSink>();
                // Graphics belong to their nearest Canvas. This nested Canvas
                // needs its own raycaster for dialogue and choice buttons.
                var sessionCanvas = gameObject.AddComponent<Canvas>();
                gameObject.AddComponent<GraphicRaycaster>();
                screen.Initialize(sessionCanvas);
                session = new LovePlusDreamSession(entry.Token, view, isScreenFading: () => screen.IsFading);
                session.EdgeTouchPadding = 10f;
                session.HintsCleared += ClearHints;
                commonBarrier = new ScenarioAllPresentationBarrier(
                    () => screen.IsFading, () => dialogue.IsVoiceSequencePlaying, () => audio.IsFading);
                var commands = LovePlusNativeCommands.CreateDefault(dialogue, audio: audio,
                    screen: screen, sceneDataCatalog: loaded.Presentations,
                    createAllWaitTicket: CreateAllWait);
                LovePlusDreamGalleryReplayContext.ConfigureCommands(commands, session);
                loaded.Presentations?.ResetPresentationCursors();
                driver = gameObject.AddComponent<ScenarioRuntimeDriver>();
                driver.Initialize(playingState, commands,
                    loaded.Presentations == null ? null :
                        new SceneDataPresentationDispatchHandler(loaded.Presentations, dialogue),
                    loaded.Scripts, new ScenarioTicketCompletionSet(new Completion(this), audio));
                if (naturalSleep && LovePlusFriendTimeFlags.TryReadClock(playingState, out var clockDay, out var clockHour, out var clockMode))
                {
                    LovePlusSharedFlagCommands.Bind(driver.Runtime, new LovePlusSharedFlagCommands.Inputs
                    {
                        ProcessPresent = true,
                        Replay = 0,
                        BitOwnerPresent = true,
                        U8OwnerPresent = true,
                        TimeOwnerPresent = true,
                        PlayerPresent = true,
                        BitState = playingState,
                        U8State = playingState,
                        TimeState = playingState,
                        ContextMode = clockMode,
                        PlayerDayCounter = () => clockDay,
                        CapturedHour = () => clockHour
                    });
                }
                nameText = new LovePlusLoverDateTextScope(textResolver, namesText);
                LovePlusLoverScriptNameText.InitializeProfileText(playingState, namesProfile.FamilyName, namesProfile.GivenName,
                    true, true, namesText, nameText.SetNativeSlot, nameText.SetNativeSlotUnavailable);
                var nameRuntime = driver.Runtime;
                nameVoice = new LovePlusScriptCallingNameVoice(nameRuntime, namesProfile, namesGirl,
                    forceCallingKind, 0, namesText, nameText.SetNativeSlot,
                    () => IsPlaying && ReferenceEquals(driver?.Runtime, nameRuntime), nameState: playingNames);
                dialogue.SpecialVoiceResolver = nameVoice.Resolve;
                driver.Completed += _ =>
                {
                    Outcome = LovePlusDreamPlaybackOutcome.Completed;
                    finishRequested = true;
                };
                driver.Faulted += exception =>
                {
                    Outcome = LovePlusDreamPlaybackOutcome.Faulted;
                    failure = exception?.ToString() ?? "Dream execution failed.";
                    finishRequested = true;
                };
                var status = driver.StartScenario(loaded.ScenarioObject, entry.EntrySelector);
                if (status == ScenarioRuntimeStatus.Faulted)
                    throw new InvalidOperationException("Dream failed to start.", driver.Runtime.Error);
                started?.Invoke();
            }
            catch
            {
                StopWithoutCallback();
                throw;
            }
        }

        private ScenarioAsyncTicket CreateAllWait()
        {
            var ticket = session.CreateAllWaitTicket();
            combinedWaits.Add(ticket.Id, commonBarrier.CreateWaitTicket());
            return ticket;
        }

        private sealed class Completion : IScenarioTicketCompletionSource
        {
            private readonly LovePlusDreamGalleryPlayback owner;
            public Completion(LovePlusDreamGalleryPlayback owner) { this.owner = owner; }
            public bool IsComplete(ScenarioAsyncTicket ticket)
            {
                if (owner.combinedWaits.TryGetValue(ticket.Id, out var common))
                {
                    if (common != null && !owner.commonBarrier.IsComplete(common)) return false;
                    owner.combinedWaits[ticket.Id] = null;
                    if (!owner.session.IsComplete(ticket)) return false;
                    owner.combinedWaits.Remove(ticket.Id);
                    return true;
                }
                return owner.session.IsComplete(ticket);
            }
        }

        private void BuildUi(LovePlusDreamGalleryEntry entry)
        {
            var backdrop = gameObject.AddComponent<Image>();
            backdrop.color = Color.white;
            frame = Rect("Dream Frame", transform, new Vector2(400, 800), Vector2.zero);
            stage = Rect("Dream Stage", frame, frame.sizeDelta, Vector2.zero);
            Fit();
            // Both Dream Gallery and natural Friend/Lover sleep dreams share the same
            // landscape presentation, landscape subtitles, and rotated HINT layout.
            view = LovePlusDreamPresentation.Create(stage, entry.Token, landscape: true);
            view.FillViewport = true;
            retryText = Button("Dream Retry Reply", "重新回答", frame, new Vector2(88, 32),
                Vector2.zero, () => session.RequestTextInputAgain());
            retryText.gameObject.SetActive(false);
            var bootstrap = FindObjectOfType<LovePlusDemoBootstrap>();
            if (bootstrap == null) throw new InvalidOperationException("Dream playback requires the initialized game UI.");
            gameDialogue = bootstrap.CreateDreamDialogueUi(frame, voice, font, textResolver, subtitles: true);
            subtitle = gameDialogue.LineText;
            advance = gameDialogue.AdvanceButton;
            advance.name = "Dream Dialogue";
            gestureControls = Rect("Dream Gesture Hint", frame, new Vector2(248, 84), Vector2.zero).gameObject;
            var texture = LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Dream/ManakaWedding/Hint_Window/Hint_Win01");
            if (texture == null) throw new InvalidOperationException("Original dream HINT artwork is missing.");
            hintSprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * .5f);
            var gestureBackground = gestureControls.AddComponent<Image>();
            gestureBackground.sprite = hintSprite;
            gestureBackground.raycastTarget = false;
            gestureStatus = Label("Dream Gesture Status", "", gestureControls.transform,
                new Vector2(222, 52), new Vector2(0, -9), 14);
            gestureStatus.alignment = TextAnchor.MiddleCenter;
            gestureStatus.color = new Color(.18f, .22f, .22f);
            gestureControls.SetActive(false);
            Fit();
        }

        private void ShowDialogue(SceneDialogueLine line)
        {
            if (line.Speaker?.Trim() is "ＨＩＮＴ" or "HINT" or "提示")
            {
                hints.Add(NormalizeHintForMobile(textResolver.Resolve(line.Text, false).Text));
                hintDialoguePending = true;
                return;
            }
            gameDialogue.ShowLine(line, AdvanceDialogue);
            gestureControls.SetActive(false);
        }

        private static string NormalizeHintForMobile(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var result = text
                .Replace("任天堂3DS主机", "手机")
                .Replace("3DS主机", "手机")
                .Replace("3DS", "手机");
            if (result.Contains("对着麦克风"))
            {
                if (result.Contains("吹气"))
                    result = result.Replace("对着麦克风吹气", "点击「吹气」按钮");
                else if (result.Contains("打喷嚏"))
                    result = result.Replace("对着麦克风打喷嚏", "点击对应按钮打喷嚏");
                else
                    result = result
                        .Replace("对着麦克风喊出", "点击选择")
                        .Replace("对着麦克风说出", "点击选择")
                        .Replace("对着麦克风大喊", "点击选择")
                        .Replace("对着麦克风进行", "点击选择")
                        .Replace("对着麦克风模仿", "点击选择模仿")
                        .Replace("对着麦克风说", "点击选择")
                        .Replace("对着麦克风", "点击选项");
            }
            return result;
        }

        private void ClearHints()
        {
            hints.Clear();
            selectedHint = null;
            hintIdleSeconds = 0;
            gestureControls.SetActive(false);
        }

        private void PresentTextInput()
        {
            gameDialogue.Hide();
            var inputSession = session;
            var speechAttempt = inputSession.SpeechAttempt;
            var textAttempt = inputSession.TextInputAttempt;
            var prompt = LovePlusDreamTextInput.GetPrompt(inputSession);
            if (prompt == null)
                throw new InvalidOperationException("Missing text input profile for " + dreamToken.ToString("x16"));
            // Deduplicate identical localized labels (e.g., original katakana/hiragana pronunciation aliases
            // that map to the same Chinese line and script outcome) so the touch choice list stays clean.
            var uniqueReplies = new List<LovePlusDreamTextReply>(prompt.Replies.Count);
            var seenLabels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reply in prompt.Replies)
                if (seenLabels.Add(reply.Label)) uniqueReplies.Add(reply);
            var labels = uniqueReplies.Select(reply => reply.Label).ToList();
            if (prompt.Kind == LovePlusDreamTextInputKind.Speech) labels.Add(prompt.NoAnswerLabel);
            gameDialogue.ShowChoices(labels, index =>
            {
                if (!IsPlaying || !waitingForText || !ReferenceEquals(session, inputSession) ||
                    !inputSession.SpeechListening || inputSession.SpeechAttempt != speechAttempt ||
                    inputSession.TextInputAttempt != textAttempt) return;
                if (index < uniqueReplies.Count)
                {
                    var reply = uniqueReplies[index];
                    if (prompt.Kind == LovePlusDreamTextInputKind.Microphone)
                        inputSession.SubmitMicrophoneLevel(reply.MicrophoneLevel);
                    else inputSession.SubmitSpeechResult(reply.DictionaryIndex);
                }
                CompleteTextInput();
            });
            waitingForText = true;
            gestureControls.SetActive(false);
            driver.SetPaused(true);
        }

        private void CompleteTextInput()
        {
            submittedSpeechAttempt = session.SpeechAttempt;
            waitingForText = false;
            gameDialogue.Hide();
            driver.SetPaused(applicationPaused);
        }

        public void SubmitSpeechResult(int dictionaryIndex)
        {
            if (!IsPlaying || !session.SpeechListening || submittedSpeechAttempt == session.SpeechAttempt) return;
            session.SubmitSpeechResult(dictionaryIndex);
            CompleteTextInput();
        }

        public void AdvanceDialogue()
        {
            if (!IsPlaying || applicationPaused || waitingForText ||
                Runtime?.PendingTicket?.Kind != ScenarioTicketKind.Dialogue) return;
            dialogue.StopVoiceSequence();
            gameDialogue.Hide();
            driver.ResumePending();
        }

        private void ShowChoices(IReadOnlyList<SceneChoiceCandidate> candidates)
        {
            gestureControls.SetActive(false);
            gameDialogue.ShowChoices(candidates, index =>
            {
                if (!IsPlaying || applicationPaused || Runtime?.PendingTicket?.Kind != ScenarioTicketKind.Choice) return;
                driver.ResumePending(Runtime.PendingTicket.EncodeChoiceIndex(index));
            });
        }

        private void Update()
        {
            if (!IsPlaying) return;
            if (finishRequested) { Finish(); return; }
            if (applicationPaused) return;
            if (hintDialoguePending && Runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue)
            {
                hintDialoguePending = false;
                driver.ResumePending();
            }
            Fit();
            var delta = skipNextAdvance ? 0 : Time.unscaledDeltaTime;
            skipNextAdvance = false;
            if (!waitingForText)
            {
                SampleMotion();
                session.Advance(delta);
            }
            var voice = dialogue.ActiveVoiceSource;
            var speaking = voice != null && voice.isPlaying;
            var shape = speaking && voiceMouthTrack != null && voice.clip != null
                ? voiceMouthTrack.MouthAt((int)((long)voice.timeSamples * 1000 / voice.clip.frequency)) : -1;
            session.SetVoicePlaying(speaking, shape);
            var hasFocusBounds = session.TryGetActiveInteractionBounds(
                out var focusMinX, out var focusMaxX, out var focusMinY, out var focusMaxY);
            view.SetInteractionFocusBounds(hasFocusBounds, focusMinX, focusMaxX, focusMinY, focusMaxY);
            view.Advance(delta);
            UpdateHintAvoidance(hasFocusBounds, focusMinX, focusMaxX, focusMinY, focusMaxY);
            if ((session.SpeechResultRequested || session.MicrophoneInputRequested) &&
                presentedSpeechAttempt != session.TextInputAttempt)
            {
                presentedSpeechAttempt = session.TextInputAttempt;
                PresentTextInput();
            }
            advance.interactable = !waitingForText && !hintDialoguePending && Runtime?.PendingTicket?.Kind == ScenarioTicketKind.Dialogue;
            retryText.gameObject.SetActive(!waitingForText && session.CanRetryTextInput &&
                Runtime?.PendingTicket?.Kind != ScenarioTicketKind.Dialogue);
            if (waitingForText) return;
            UpdateInput();
        }

        private void UpdateInput()
        {
            gestureStatus.text = view.NativeBeardRequested ? "按住胡须，向外轻拉" :
                view.NativeSwipeRequested ? "按住画面，快速划过" :
                session.HeartInputRequested ? "点击图中的部位，完成心跳挑战" :
                session.WipeEnabled ? "按住画面中的部位，来回涂抹" :
                session.AccelerationAcceptsTouch ? "轻轻摇动手机，或触碰她" :
                session.AccelerationEnabled ? "轻轻摇动手机" :
                session.ShakeEnabled ? "轻轻转动手机" :
                session.TouchEnabled ? "触碰画面，与她互动" : "";
            hintIdleSeconds += Time.unscaledDeltaTime;
            if (selectedHint == null && hints.Count > 0 && hintIdleSeconds > 1f)
                selectedHint = hints[UnityEngine.Random.Range(0, hints.Count)];
            if (hints.Count > 0)
            {
                var displayHint = selectedHint ?? string.Empty;
                // In wipe/scratch-only stages (e.g. dream:0:1 tanning oil), the original script
                // reuses a tap-phrased HINT ("触摸女朋友的后背") even though dragging is required.
                if (session.WipeEnabled && !session.TouchEnabled &&
                    displayHint.Contains("触摸") && !displayHint.Contains("滑动") &&
                    !displayHint.Contains("涂") && !displayHint.Contains("擦"))
                {
                    displayHint = displayHint.Contains("后背")
                        ? "在女朋友的后背上轻轻滑动"
                        : displayHint.Replace("触摸", "按住并滑动");
                }
                gestureStatus.text = displayHint;
            }
            gestureControls.SetActive(gestureStatus.text.Length > 0 && !gameDialogue.IsVisible &&
                Runtime?.PendingTicket?.Kind != ScenarioTicketKind.Choice);
            if (Input.touchCount > 0)
            {
                var ownedTouchMissing = pointerHeld && pointerId >= 0;
                for (var index = 0; index < Input.touchCount; index++)
                {
                    var touch = Input.GetTouch(index);
                    if (pointerHeld && touch.fingerId != pointerId) continue;
                    ownedTouchMissing = false;
                    if (touch.phase == TouchPhase.Began)
                        BeginPointer(touch.position, touch.fingerId);
                    else if (pointerHeld && touch.phase == TouchPhase.Canceled)
                        CancelPointer();
                    else if (pointerHeld && touch.phase == TouchPhase.Ended)
                        EndPointer(touch.position);
                    else if (pointerHeld) MovePointer(touch.position);
                }
                if (ownedTouchMissing) CancelPointer();
            }
            else if (pointerHeld && pointerId >= 0) CancelPointer();
            else if (Input.GetMouseButtonDown(0)) BeginPointer(Input.mousePosition, -1);
            else if (Input.GetMouseButtonUp(0)) EndPointer(Input.mousePosition);
            else if (pointerHeld && Input.GetMouseButton(0)) MovePointer(Input.mousePosition);
        }

        private void SampleMotion()
        {
            if (session.ShakeEnabled && SystemInfo.supportsGyroscope)
            {
                if (!gyroAcquired)
                {
                    gyroLease = UnityScenarioGyroInputSource.AcquireHardware();
                    gyroAcquired = true;
                }
                var attitude = Input.gyro.attitude;
                if (Quaternion.Dot(attitude, attitude) > 0)
                {
                    var angles = attitude.eulerAngles;
                    session.SubmitOrientation(angles.x / 360f, angles.z / 360f);
                }
            }
            else if (gyroAcquired)
            {
                gyroLease?.Dispose();
                gyroLease = null;
                gyroAcquired = false;
            }
            if (!session.AccelerationEnabled) return;
            var acceleration = Input.acceleration;
            session.SubmitAcceleration(acceleration.x, acceleration.y, acceleration.z);
        }

        private static bool PointerOverButton(Vector2 position, int pointerId)
        {
            if (EventSystem.current == null) return false;
            var data = new PointerEventData(EventSystem.current) { position = position, pointerId = pointerId };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            return hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() != null;
        }

        private void BeginPointer(Vector2 position, int pointerId)
        {
            if (pointerHeld || PointerOverButton(position, pointerId) || !view.TryScreenToNative(position, out var native)) return;
            if (session.HeartInputRequested && view.TryGetHeartPart(native, out var part))
                session.SubmitHeartPart(part);
            hintIdleSeconds = 0;
            pointerHeld = true;
            this.pointerId = pointerId;
            session.SubmitPointerBegin(native.x, native.y);
        }

        private void MovePointer(Vector2 position)
        {
            if (view.TryScreenToNative(position, out var native))
            {
                session.SubmitPointerMove(native.x, native.y);
            }
            else CancelPointer();
        }

        private void EndPointer(Vector2 position)
        {
            if (!pointerHeld) return;
            if (!view.TryScreenToNative(position, out var native))
            {
                CancelPointer();
                return;
            }
            pointerHeld = false;
            session.SubmitPointerEnd(native.x, native.y);
        }

        private void CancelPointer()
        {
            pointerHeld = false;
            session.ResetPointerState();
        }

        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            gameDialogue?.SetPaused(paused);
            if (!IsPlaying || session == null) return;
            pointerHeld = false;
            session.ResetTransientInput();
            driver.SetPaused(paused || waitingForText);
            skipNextAdvance = !paused;
            dialogue.SetVoiceSequencePaused(paused);
            foreach (var source in GetComponents<AudioSource>())
            {
                if (source == voice) continue;
                if (paused) source.Pause(); else source.UnPause();
            }
        }

        public void Cancel() { if (IsPlaying) finishRequested = true; }

        public void StopWithoutCallback()
        {
            closed = null;
            Finish();
        }

        private void Finish()
        {
            if (!IsPlaying) return;
            IsPlaying = false;
            if (driver != null) driver.enabled = false;
            gyroLease?.Dispose(); gyroLease = null; gyroAcquired = false;
            pointerHeld = waitingForText = false;
            dialogue?.StopVoiceSequence();
            voiceMouthTrack = null;
            if (ReferenceEquals(dialogue?.SpecialVoiceResolver?.Target, nameVoice)) dialogue.SpecialVoiceResolver = null;
            nameVoice?.Dispose(); nameVoice = null;
            nameText?.Dispose(); nameText = null;
            audio?.ResetAtPortableBoundary();
            gameDialogue?.Dispose();
            gameDialogue = null;
            if (hintSprite != null) Destroy(hintSprite);
            session?.Dispose();
            view?.Dispose();
            screen?.ResetAtPortableBoundary();
            combinedWaits.Clear();
            var callback = closed;
            closed = null;
            gameObject.SetActive(false);
            callback?.Invoke(failure);
        }

        private void OnDisable() { if (IsPlaying) Finish(); }
        private void OnDestroy() { if (IsPlaying) StopWithoutCallback(); }

        private void Fit()
        {
            var bounds = ((RectTransform)transform).rect;
            if (bounds.width <= 0 || bounds.height <= 0) return;
            // The app stays in portrait coordinates. Holding the right edge down
            // cancels this rotation for both the native artwork and input UI.
            var turn = bounds.width < bounds.height;
            var width = turn ? bounds.height : bounds.width;
            var height = turn ? bounds.width : bounds.height;
            var scale = height / 320f;
            frame.localEulerAngles = new Vector3(0, 0, turn ? 90 : 0);
            frame.localScale = Vector3.one * scale;
            frame.sizeDelta = new Vector2(width / scale, height / scale);
            if (stage != null) stage.sizeDelta = frame.sizeDelta;
            view?.RefreshViewport();
            var safe = LovePlusSafeArea.ContentSafeArea;
            var x = bounds.width / (scale * Mathf.Max(1, Screen.width));
            var y = bounds.height / (scale * Mathf.Max(1, Screen.height));
            safeBottom = turn ? (Screen.width - safe.xMax) * x : safe.yMin * y;
            var safeTop = turn ? safe.xMin * x : (Screen.height - safe.yMax) * y;
            var safeLeft = turn ? safe.yMin * y : safe.xMin * x;
            var safeRight = turn ? (Screen.height - safe.yMax) * y : (Screen.width - safe.xMax) * x;
            var safeCenter = (safeLeft - safeRight) * .5f;
            if (retryText != null) ((RectTransform)retryText.transform).anchoredPosition =
                new Vector2(frame.rect.width * .5f - safeRight - 54, frame.rect.height * .5f - safeTop - 24);
            gameDialogue?.Fit(frame.rect.width - safeLeft - safeRight, safeBottom, safeCenter);
            if (gestureControls != null)
            {
                var hintRect = (RectTransform)gestureControls.transform;
                var yPos = hintAvoidsBottomTarget
                    ? frame.rect.height * .5f - safeTop - hintRect.rect.height * .5f - 8
                    : -frame.rect.height * .5f + safeBottom + hintRect.rect.height * .5f + 8;
                hintRect.anchoredPosition = new Vector2(safeCenter, yPos);
            }
        }

        private void UpdateHintAvoidance(bool hasFocusBounds, float minX, float maxX, float minY, float maxY)
        {
            var shouldAvoid = false;
            if (hasFocusBounds && gestureControls != null && frame != null && view != null)
            {
                var hintRect = (RectTransform)gestureControls.transform;
                var viewScale = Mathf.Max(frame.rect.width / 640f, frame.rect.height / 320f);
                var offset = view.CurrentSceneOffset;
                var targetMinX = (minX + offset.x) * viewScale;
                var targetMaxX = (maxX + offset.x) * viewScale;
                var targetMinY = (minY + offset.y) * viewScale;
                var targetMaxY = (maxY + offset.y) * viewScale;
                var bottomHintBottom = -frame.rect.height * .5f + safeBottom + 8f;
                var bottomHintTop = bottomHintBottom + hintRect.rect.height;
                var hintHalfW = hintRect.rect.width * .5f;
                var overlapsBottom = targetMaxY >= bottomHintBottom - 8f && targetMinY <= bottomHintTop + 8f &&
                    targetMaxX >= -hintHalfW - 12f && targetMinX <= hintHalfW + 12f;
                var topHintTop = frame.rect.height * .5f - 8f;
                var topHintBottom = topHintTop - hintRect.rect.height;
                var overlapsTop = targetMaxY >= topHintBottom - 8f && targetMinY <= topHintTop + 8f &&
                    targetMaxX >= -hintHalfW - 12f && targetMinX <= hintHalfW + 12f;
                shouldAvoid = overlapsBottom && !overlapsTop;
            }
            if (shouldAvoid != hintAvoidsBottomTarget)
            {
                hintAvoidsBottomTarget = shouldAvoid;
                Fit();
            }
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 size, Vector2 position)
        {
            var value = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            value.SetParent(parent, false);
            value.anchorMin = value.anchorMax = value.pivot = Vector2.one * .5f;
            value.sizeDelta = size;
            value.anchoredPosition = position;
            return value;
        }

        private Text Label(string name, string text, Transform parent, Vector2 size, Vector2 position, int fontSize)
        {
            var label = Rect(name, parent, size, position).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font);
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }

        private Button Button(string name, string text, Transform parent, Vector2 size, Vector2 position, Action action)
        {
            var button = Rect(name, parent, size, position).gameObject.AddComponent<Button>();
            var background = button.gameObject.AddComponent<Image>();
            background.color = new Color(.32f, .20f, .27f, .98f);
            button.targetGraphic = background;
            var caption = Label(name + " Label", text, button.transform, size, Vector2.zero, 14);
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 10;
            caption.resizeTextMaxSize = 14;
            button.onClick.AddListener(() => action());
            return button;
        }
    }
}
