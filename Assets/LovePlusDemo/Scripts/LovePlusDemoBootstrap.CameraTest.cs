using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private static readonly ulong[] CameraTestClassroomRoutes =
        {
            0x1400610000000000ul, 0x0b00610000000000ul, 0x0100610000000000ul
        };

        private LovePlusPersistentSession myroomDebugOriginalSession;
        private DemoPlayMode myroomDebugOriginalMode;
        private LovePlusRenewalSkinshipStage? myroomDebugInteraction;
        private GameObject myroomDebugInteractionExit;
        private GameObject myroomDebugFinishTouch;
        private GameObject myroomDebugFinishRomantic;
        private GameObject myroomDebugFinishFullRomantic;
        private GameObject myroomDebugRetry;
        private LovePlusBackgroundResolution myroomDebugBackground;
        private ScenarioRuntimeDriver myroomDebugTransitionDriver;
        private bool myroomDebugTransitionRunning;
        private bool myroomDebugDialoguePaused;
        private Button myroomHitAreaToggle;
        private RawImage myroomHitArea;
        private Texture2D myroomHitAreaTexture;
        private byte[] myroomHitRegions;
        private readonly byte[] myroomHitGain = new byte[25];
        private Color32[] myroomHitPixels;
        private float myroomHitAreaRefreshAt;
        private LovePlusRenewalCollisionResolver myroomHitAreaResolver;
        private bool myroomShowHitArea;
        private LovePlusRenewalPersonEyes myroomDebugOriginalEyes;
        private LovePlusRenewalVoiceCatalog myroomDebugOriginalVoices;
        private int? cameraTestBatteryRaw;
        private int? cameraTestNoticeLevel;
        private bool IsMyroomDebugTest => myroomDebugOriginalSession != null;
        private bool IsCameraTest => IsMyroomDebugTest && !myroomDebugInteraction.HasValue;

        private void GrantCameraTestAccessories()
        {
            settingsOverlay.HideImmediately();
            try
            {
                var count = persistentSession.GrantCameraTestAccessories(LoverLocalNow);
                ShowGameDebugMessage(count > 0 ? $"已补齐 {count} 件相机配件。请到「我的相机」装备。" :
                    "此存档的相机配件已齐全。");
            }
            catch (Exception error)
            {
                ShowGameDebugMessage("未能补齐相机配件：" + error.Message);
            }
        }

        private void StartCameraTest() => StartMyroomDebugTest(null);
        private void StartInteractionTest(int girl) => StartMyroomDebugTest(girl);

        private void StartMyroomDebugTest(int? interactionGirl)
        {
            if (IsMyroomDebugTest) return;
            var interaction = interactionGirl.HasValue;
            settingsOverlay.HideImmediately();
            try
            {
                var testStore = new LovePlusJsonSaveStore(Path.Combine(Application.temporaryCachePath,
                    "LovePlusMyroomDebug", Guid.NewGuid().ToString("N")));
                var original = persistentSession;
                var test = original.CreateMyroomDebugTestCopy(testStore, interactionGirl);
                if (!interaction && original.GrantCameraTestAccessories(LoverLocalNow) != 0)
                    test = original.CreateMyroomDebugTestCopy(testStore);
                myroomDebugOriginalSession = original;
                myroomDebugOriginalMode = activePlayMode;
                myroomDebugInteraction = interaction ? LovePlusRenewalSkinshipStage.Touch : (LovePlusRenewalSkinshipStage?)null;
                if (interaction)
                {
                    // The original low-feeling Touch budget can make 100 points unreachable.
                    test.Progression.LoverMode.ApplyClockFeeling(255);
                    myroomDebugOriginalEyes = loverRenewalEyes;
                    myroomDebugOriginalVoices = loverRenewalVoices;
                    loverRenewalEyes = new LovePlusRenewalPersonEyes();
                    loverRenewalVoices = new LovePlusRenewalVoiceCatalog(
                        myroomDebugOriginalVoices?.RandomState ?? LovePlusRenewalVoiceCatalog.OriginalInitialRandomState);
                }
                persistentSession = test;
                RecreateStoryModeSession();
                var date = storyModeSession.LoverCurrentDay.Date.AddHours(10);
                var route = CameraTestClassroomRoutes[test.Progression.LoverMode.GirlId];
                LovePlusFriendTimeFlags.SetClockFrozen(test.ScenarioState, false);
                var planner = new LovePlusLoverSchedulePlanningSession(test.Progression, test.ScenarioState,
                    storyModeSession.LoverCurrentDay, (_, __) => new IReadOnlyList<LovePlusLoverScheduleCandidate>[]
                    {
                        new[] { new LovePlusLoverScheduleCandidate(12) }, new[] { new LovePlusLoverScheduleCandidate(0) },
                        new[] { new LovePlusLoverScheduleCandidate(0) }, new[] { new LovePlusLoverScheduleCandidate(0) }
                    });
                if (!planner.TryCommit(null, null, out _) ||
                    !storyModeSession.TryBeginDueLoverAction(date,
                        (_, __, ___, time) => new LovePlusLoverScheduleEvent(3, 1, route, time),
                        out var selected, out _) || selected == null)
                    throw new InvalidOperationException("无法准备测试教室剧情。");
                StartScheduledStoryEvent(selected);
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_MYROOM_DEBUG_TEST_START_FAILED: " + error);
                if (!FinishMyroomDebugTest(error.Message)) ShowGameDebugMessage("测试未能开始：" + error.Message);
            }
        }

        private void UpdateMyroomInteractionTest()
        {
            if (!myroomDebugInteraction.HasValue || myroomDebugRetry != null || myroomDebugTransitionRunning) return;
            try
            {
                if (myroomDebugInteractionExit != null)
                {
                    if (!(loverRenewalHost?.NativeResult > 0)) return;
                    if (myroomDebugInteraction == LovePlusRenewalSkinshipStage.Touch)
                    {
                        RetireMyroomStageButton(ref myroomDebugFinishTouch);
                        if (loverRenewalHost.NativeResult != 2)
                        {
                            if (loverRenewalHost.TouchScore < LovePlusRenewalParameters.At(0x208))
                                PlayLoverRenewalSound(0x010003c7);
                            ShowMyroomInteractionRetry("轻触得分不足。要再试一次吗？", RestartMyroomInteractionRound);
                            return;
                        }
                        loverRenewalHost.FinishTouchPresentation();
                        StartMyroomRenewalTransition(LovePlusRenewalSkinshipStage.Romantic);
                    }
                    else if (myroomDebugInteraction == LovePlusRenewalSkinshipStage.Romantic)
                    {
                        // The ordinary Romantic completion has already published its hearts and gauge to this host.
                        RetireMyroomRomanticButton();
                        if (loverRenewalHost.Hearts == 0)
                        {
                            ShowMyroomInteractionRetry("浪漫时间没有获得接吻次数。要再试一次吗？", RestartMyroomInteractionRound);
                            return;
                        }
                        StartMyroomRenewalTransition(LovePlusRenewalSkinshipStage.Kiss);
                    }
                    else ShowMyroomInteractionRetry("接吻时间结束。要再试一次吗？", RestartMyroomInteractionRound);
                    return;
                }
                if (loverRenewalHost == null || scenarioDriver?.Runtime != loverRenewalParent ||
                    loverRenewalParent.PendingTicket?.Kind != ScenarioTicketKind.Dialogue ||
                    !dialogueRoot.activeInHierarchy || !dialogueAdvanceButton.interactable ||
                    !scenarioFashionSession.HasVisiblePublishedAppearance || scenarioFashionSession.IsAppearanceLoading ||
                    cameraPresentation.IsTransitioning || backgroundPresentation.IsLoading || startupSequence.IsLoading) return;
                scenarioDriver.SetPaused(true);
                if (!dialoguePresenter.IsScenarioPaused)
                {
                    dialoguePresenter.SetScenarioPaused(true);
                    myroomDebugDialoguePaused = true;
                }
                scenarioPresentation.StopVoiceSequence();
                myroomDebugBackground = backgroundPresentation.Current;
                loverRenewalHost.RequestStage(LovePlusRenewalSkinshipStage.Touch);
                var exit = CreateSizedTextButton(safeAreaRoot, "结束测试", Vector2.zero,
                    new Vector2(69, 25), 11, () => FinishMyroomDebugTest(), buttonOwnsVisuals: true);
                myroomDebugInteractionExit = exit.gameObject;
                var rect = (RectTransform)exit.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.right;
                rect.anchoredPosition = new Vector2(-6, 6);
                rect.SetAsLastSibling();
                CreateMyroomHitArea();
                ShowMyroomTouchButton();
            }
            catch (Exception error) { OnScenarioFaulted(error); }
        }

        private void RestartMyroomInteractionRound()
        {
            try
            {
                screenPresentation.ResetAtPortableBoundary();
                if (myroomDebugBackground != null && backgroundPresentation.Current != myroomDebugBackground)
                    backgroundPresentation.SetBackground(myroomDebugBackground.RequestedSelector, myroomDebugBackground.OptionMask);
                loverRenewalHost.Lover.ApplyClockFeeling(255);
                loverRenewalHost.CaptureRomanticResult(0, 0);
                loverRenewalHost.CaptureTouchResult(new LovePlusRenewalTouchState());
                myroomDebugInteraction = LovePlusRenewalSkinshipStage.Touch;
                loverRenewalHost.RequestStage(LovePlusRenewalSkinshipStage.Touch);
                ShowMyroomTouchButton();
            }
            catch (Exception error) { OnScenarioFaulted(error); }
        }

        private void StartMyroomRenewalTransition(LovePlusRenewalSkinshipStage stage)
        {
            myroomDebugTransitionRunning = true;
            StartCoroutine(GuardRenewalInterlude(RunMyroomRenewalTransition(stage, loverRenewalGeneration)));
        }

        private IEnumerator RunMyroomRenewalTransition(LovePlusRenewalSkinshipStage stage, int generation)
        {
            // The classroom parent is paused on a dialogue ticket. Run the
            // original 912 presentation blocks in a child VM on the private save.
            const ulong firstOrdinaryRenewalRoute = 0x03900001010000ul;
            var heroinePrefix = CameraTestClassroomRoutes[loverRenewalHost.Lover.GirlId] & 0xff00000000000000ul;
            var scan = scriptBankScan;
            var catalog = scriptBankCatalog;
            var load = Task.Run(() => LovePlusScenarioPlayerLoader.LoadRoute(scan, catalog,
                heroinePrefix | firstOrdinaryRenewalRoute));
            while (!load.IsCompleted) yield return null;
            if (generation != loverRenewalGeneration) yield break;
            var loaded = load.GetAwaiter().GetResult();
            var transition = SliceMyroomRenewalTransition(loaded.ScenarioObject, stage);
            var prepare = scenarioFashionSession.PrepareScenarioMotionsAsync(transition);
            while (!prepare.IsCompleted) yield return null;
            if (generation != loverRenewalGeneration) yield break;
            prepare.GetAwaiter().GetResult();
            var barrier = CreatePresentationBarrier(true);
            var commands = LovePlusNativeCommands.CreateDefault(scenarioPresentation, null, cameraPresentation,
                backgroundPresentation, fashionPresentation, audioPresentation, touchPresentation, screenPresentation,
                loaded.Presentations, eventSpritePresentation, () => barrier.CreateWaitTicket(),
                eventBackgroundSpritePresentation, this);
            ConfigureRenewalInterludes(commands, debugTransition: true);
            var child = myroomDebugTransitionDriver = gameObject.AddComponent<ScenarioRuntimeDriver>();
            child.Initialize(loverRenewalParent.GameState, commands,
                new SceneDataPresentationDispatchHandler(loaded.Presentations, scenarioPresentation),
                loaded.Scripts, new ScenarioTicketCompletionSet(barrier, scenarioPresentation, audioPresentation,
                    backgroundPresentation, screenPresentation));
            child.SetPaused(loverRenewalPaused);
            child.Faulted += FailLoverRenewal;
            child.StartScenario(transition);
            while (child != null && child.Runtime.Status == ScenarioRuntimeStatus.Suspended) yield return null;
            if (generation != loverRenewalGeneration) yield break;
            if (child.Runtime.Status != ScenarioRuntimeStatus.Completed)
                throw new InvalidOperationException("The original renewal presentation did not complete.");
            RetireMyroomRenewalTransition();
            myroomDebugInteraction = stage;
            loverRenewalHost.RequestStage(stage);
            if (stage == LovePlusRenewalSkinshipStage.Romantic) ShowMyroomRomanticButton();
        }

        private static ScenarioObjectIr SliceMyroomRenewalTransition(ScenarioObjectIr source, LovePlusRenewalSkinshipStage stage)
        {
            var romantic = stage == LovePlusRenewalSkinshipStage.Romantic;
            var phaseStart = romantic ? 1136 : 1138;
            var end = source.blocks.Single(block => block.operations.Any(operation => operation.function_id == phaseStart));
            var cut = Array.FindIndex(end.operations, operation => operation.function_id == phaseStart);
            var prefix = end.operations.Take(cut).ToArray();
            if (!prefix.Any(operation => operation.function_id == (romantic ? 1153 : 1155)))
                throw new FormatException("The original renewal presentation no longer precedes its stage.");
            var terminal = new ScenarioBasicBlock
            {
                label = end.label, offset = end.offset, operations = prefix,
                state_out = new ScenarioBlockState
                {
                    accumulator = new ScenarioExpression { kind = "constant", value = 0 },
                    condition_flag = new ScenarioExpression { kind = "constant", value = 0 }
                },
                terminator = new ScenarioTerminator { op = "end_stream" }
            };
            var start = romantic
                ? source.blocks.Single(block => block.operations.LastOrDefault()?.function_id == 82)
                : source.blocks.Single(block => block.operations.Select(operation => operation.function_id)
                    .SequenceEqual(new long[] { 1154, 1 }));
            // 912's normal route asks for consent between these two blocks.
            // The debug “进入接吻” button has already supplied that choice.
            var blocks = romantic
                ? new[] { new ScenarioBasicBlock
                    {
                        label = start.label, offset = start.offset, state_out = start.state_out, terminator = start.terminator,
                        operations = start.operations.SkipWhile(operation => operation.function_id != 14).ToArray()
                    } }.Concat(source.blocks.Where(block => block.offset > start.offset && block.offset < end.offset))
                : new[] { new ScenarioBasicBlock
                    {
                        label = start.label, offset = start.offset, state_out = start.state_out, operations = start.operations,
                        terminator = new ScenarioTerminator { op = "jump", target = end.label }
                    } };
            return new ScenarioObjectIr
            {
                index = source.index, route = source.route, local_storage_size = source.local_storage_size,
                auxiliary_descriptors = source.auxiliary_descriptors, local_descriptors = source.local_descriptors,
                entry_points = new[] { new ScenarioEntryPoint { selector = 0, target = start.label, code_offset = start.offset } },
                blocks = blocks.Append(terminal).ToArray()
            };
        }

        private void RetireMyroomRenewalTransition()
        {
            myroomDebugTransitionRunning = false;
            if (myroomDebugTransitionDriver == null) return;
            myroomDebugTransitionDriver.Faulted -= FailLoverRenewal;
            myroomDebugTransitionDriver.enabled = false;
            Destroy(myroomDebugTransitionDriver);
            myroomDebugTransitionDriver = null;
        }

        private void ShowMyroomInteractionRetry(string message, Action retry)
        {
            if (myroomDebugRetry != null) return;
            var modal = myroomDebugRetry = CreateRectObject("Interaction Retry", safeAreaRoot);
            Stretch((RectTransform)modal.transform);
            modal.AddComponent<Image>().color = new Color(0, 0, 0, .38f);
            var panel = CreateRectObject("Retry Panel", modal.transform);
            ((RectTransform)panel.transform).sizeDelta = new Vector2(218, 106);
            panel.AddComponent<Image>().color = new Color(.97f, .95f, .96f);
            var textObject = CreateRectObject("Retry Message", panel.transform);
            var textRect = (RectTransform)textObject.transform;
            textRect.sizeDelta = new Vector2(198, 50);
            textRect.anchoredPosition = new Vector2(0, 18);
            var text = textObject.AddComponent<Text>();
            LovePlusFonts.Bind(text, uiFont);
            text.alignment = TextAnchor.MiddleCenter;
            text.fontSize = 13;
            text.color = new Color(.24f, .18f, .23f);
            text.text = message;
            text.raycastTarget = false;
            CreateSizedTextButton(panel.transform, "再试一次", new Vector2(-51, -28), new Vector2(84, 26), 12,
                () => { RetireMyroomInteractionRetry(); retry(); }, buttonOwnsVisuals: true);
            CreateSizedTextButton(panel.transform, "结束测试", new Vector2(51, -28), new Vector2(84, 26), 12,
                () => FinishMyroomDebugTest(), buttonOwnsVisuals: true);
        }

        private void RetireMyroomInteractionRetry()
        {
            if (myroomDebugRetry == null) return;
            myroomDebugRetry.SetActive(false);
            Destroy(myroomDebugRetry);
            myroomDebugRetry = null;
        }

        private void CreateMyroomHitArea()
        {
            var overlay = CreateRectObject("Debug Interaction Hit Areas", canvas.transform);
            overlay.transform.SetSiblingIndex(safeAreaRoot.GetSiblingIndex());
            myroomHitArea = overlay.AddComponent<RawImage>();
            myroomHitArea.raycastTarget = false;
            myroomHitArea.enabled = false;
            myroomShowHitArea = true;
            myroomHitAreaToggle = CreateSizedTextButton(safeAreaRoot, "得分区：开", Vector2.zero,
                new Vector2(69, 25), 11, () =>
                {
                    myroomShowHitArea = !myroomShowHitArea;
                    myroomHitAreaToggle.GetComponentInChildren<Text>().text = myroomShowHitArea ? "得分区：开" : "得分区：关";
                    myroomHitArea.enabled = false;
                    myroomHitAreaResolver = null;
                }, buttonOwnsVisuals: true);
            var rect = (RectTransform)myroomHitAreaToggle.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0);
            rect.anchoredPosition = new Vector2(0, 6);
        }

        private void LateUpdate()
        {
            SyncTravelDreamChromeVisibility();
            if (dialogueRoot != null && dialogueRoot.activeInHierarchy)
                RefreshSkinshipHudChromeVisibility();
            RefreshGallerySkipButton();
            UpdateOrdinaryDialogueEyes();
            if (myroomHitArea == null) return;
            // Key off the active stage, not the requested stage during handoff.
            var stage = loverRenewalTouch != null ? LovePlusRenewalSkinshipStage.Touch :
                loverRenewalRomantic != null ? LovePlusRenewalSkinshipStage.Romantic : LovePlusRenewalSkinshipStage.Kiss;
            if (!myroomShowHitArea || !myroomDebugInteraction.HasValue || loverRenewalPaused || loverRenewalVoiceLoading ||
                loverRenewalInput?.Active != true || loverRenewalInputOwner == null ||
                EnsureLoverRenewalCollisionResolver() == null || worldCamera == null)
            {
                myroomHitArea.enabled = false;
                myroomHitAreaResolver = null;
                return;
            }
            var viewport = worldCamera.pixelRect;
            if (viewport.width <= 0 || viewport.height <= 0) return;
            if (ReferenceEquals(myroomHitAreaResolver, loverRenewalCollision) &&
                Time.unscaledTime < myroomHitAreaRefreshAt) return;
            myroomHitAreaResolver = loverRenewalCollision;
            myroomHitAreaRefreshAt = Time.unscaledTime + .08f;
            var scale = 192f / Mathf.Max(viewport.width, viewport.height);
            var width = Mathf.Max(1, Mathf.RoundToInt(viewport.width * scale));
            var height = Mathf.Max(1, Mathf.RoundToInt(viewport.height * scale));
            if (myroomHitAreaTexture == null || myroomHitAreaTexture.width != width || myroomHitAreaTexture.height != height)
            {
                if (myroomHitAreaTexture != null) Destroy(myroomHitAreaTexture);
                myroomHitAreaTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                    { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                myroomHitArea.texture = myroomHitAreaTexture;
                myroomHitPixels = new Color32[width * height];
                myroomHitRegions = new byte[width * height];
            }
            var rect = myroomHitArea.rectTransform;
            // The parent is the portrait canvas, so physical screen anchors
            // would apply the fold offset twice.
            var parent = (RectTransform)rect.parent;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, viewport.min, null, out var min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, viewport.max, null, out var max);
            rect.anchorMin = Rect.PointToNormalized(parent.rect, min);
            rect.anchorMax = Rect.PointToNormalized(parent.rect, max);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            // Resolve every enabled shape first: a nearer non-scoring shape
            // still blocks the farther scoring one exactly as live input does.
            loverRenewalCollision.SampleDebugRegions(worldCamera, stage, width, height, myroomHitRegions);
            var voiceBusy = stage == LovePlusRenewalSkinshipStage.Touch && LoverRenewalVoiceBusy;
            for (byte region = 1; region < myroomHitGain.Length; region++)
                myroomHitGain[region] = stage switch
                {
                    LovePlusRenewalSkinshipStage.Touch => !voiceBusy &&
                        loverRenewalTouch.WouldGainScore(region, loverRenewalHost.PersonEyes) ? (byte)1 : (byte)0,
                    LovePlusRenewalSkinshipStage.Romantic => loverRenewalRomantic.StrokeGainPreview(region, Time.unscaledDeltaTime),
                    _ => ReferenceEquals(loverRenewalParent.CurrentScenarioObject, loverRenewalKissScene) &&
                        loverRenewalKiss.CanStartScoringGesture(region) ? (byte)1 : (byte)0
                };
            for (var i = 0; i < myroomHitRegions.Length; i++)
            {
                var region = myroomHitRegions[i];
                var gain = myroomHitGain[region];
                var edge = gain != 0 &&
                    ((i % width > 0 && myroomHitRegions[i - 1] != region) ||
                     (i % width < width - 1 && myroomHitRegions[i + 1] != region) ||
                     (i >= width && myroomHitRegions[i - width] != region) ||
                     (i + width < myroomHitRegions.Length && myroomHitRegions[i + width] != region));
                myroomHitPixels[i] = new Color32(255, 25, 45,
                    (byte)(gain == 0 ? 0 : gain == 2 ? (edge ? 156 : 118) : (edge ? 118 : 73)));
            }
            myroomHitAreaTexture.SetPixels32(myroomHitPixels);
            myroomHitAreaTexture.Apply(false);
            myroomHitArea.enabled = true;
        }

        private void RetireMyroomHitArea()
        {
            if (myroomHitAreaToggle != null)
            {
                myroomHitAreaToggle.gameObject.SetActive(false);
                Destroy(myroomHitAreaToggle.gameObject);
            }
            if (myroomHitArea != null)
            {
                myroomHitArea.enabled = false;
                Destroy(myroomHitArea.gameObject);
            }
            if (myroomHitAreaTexture != null) Destroy(myroomHitAreaTexture);
            myroomHitAreaToggle = null;
            myroomHitArea = null;
            myroomHitAreaTexture = null;
            myroomHitAreaResolver = null;
            myroomHitPixels = null;
            myroomHitRegions = null;
        }

        private void ShowMyroomTouchButton()
        {
            myroomDebugFinishTouch = CreateMyroomStageButton("满心进阶段2", () =>
            {
                if (myroomDebugRetry != null || loverRenewalTouch?.TryFinishPracticeRound() != true) return;
                loverRenewalFeedback.ShowFullPracticeHeart();
                RetireMyroomStageButton(ref myroomDebugFinishTouch);
            }, 10);
        }

        private void ShowMyroomRomanticButton()
        {
            myroomDebugFinishRomantic = CreateMyroomStageButton("进入接吻", () =>
            {
                if (loverRenewalRomantic is LovePlusRenewalOrdinaryRomanticSession romantic && romantic.NativeState == 1)
                {
                    romantic.FinishPracticeRound();
                    RetireMyroomRomanticButton();
                }
            });
            myroomDebugFinishFullRomantic = CreateMyroomStageButton("满吻进阶段3", () =>
            {
                if (myroomDebugRetry != null ||
                    !(loverRenewalRomantic is LovePlusRenewalOrdinaryRomanticSession romantic) ||
                    !romantic.TryFinishFullPracticeRound()) return;
                RetireMyroomRomanticButton();
            }, 10, 35);
        }

        private GameObject CreateMyroomStageButton(string caption, Action onClick, int fontSize = 11, float bottom = 6)
        {
            var next = CreateSizedTextButton(safeAreaRoot, caption, Vector2.zero, new Vector2(69, 25), fontSize,
                onClick, buttonOwnsVisuals: true);
            var rect = (RectTransform)next.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(6, bottom);
            return next.gameObject;
        }

        private static void RetireMyroomStageButton(ref GameObject button)
        {
            if (button == null) return;
            button.SetActive(false);
            Destroy(button);
            button = null;
        }

        private void RetireMyroomRomanticButton()
        {
            RetireMyroomStageButton(ref myroomDebugFinishRomantic);
            RetireMyroomStageButton(ref myroomDebugFinishFullRomantic);
        }

        private bool FinishMyroomDebugTest(string error = null)
        {
            if (!IsMyroomDebugTest) return false;
            var original = myroomDebugOriginalSession;
            var wasInteraction = myroomDebugInteraction.HasValue;
            myroomDebugBackground = null;
            RetireMyroomInteractionRetry();
            RetireMyroomHitArea();
            RetireMyroomStageButton(ref myroomDebugFinishTouch);
            RetireMyroomRomanticButton();
            if (myroomDebugInteractionExit != null)
            {
                myroomDebugInteractionExit.SetActive(false);
                Destroy(myroomDebugInteractionExit);
                myroomDebugInteractionExit = null;
            }
            try { StopOriginalScenario(); }
            finally
            {
                persistentSession = original;
                activePlayMode = myroomDebugOriginalMode;
                myroomDebugOriginalSession = null;
                myroomDebugInteraction = null;
                if (myroomDebugDialoguePaused)
                {
                    myroomDebugDialoguePaused = false;
                    dialoguePresenter?.SetScenarioPaused(false);
                }
                cameraTestBatteryRaw = cameraTestNoticeLevel = null;
                if (wasInteraction)
                {
                    loverRenewalEyes = myroomDebugOriginalEyes;
                    loverRenewalVoices = myroomDebugOriginalVoices;
                    myroomDebugOriginalEyes = null;
                    myroomDebugOriginalVoices = null;
                }
                RecreateStoryModeSession();
                activeOpeningProfile = original.Progression.OpeningProfile;
                RefreshDialogueTextResolver();
            }
            characterRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            if (gameDebugHost == LovePlusGameSettingsHost.Title) ReturnToGameDebugMenu();
            else ShowLoverSettingsMenu(false);
            if (!string.IsNullOrEmpty(error))
                ShowGameDebugMessage("测试已结束：" + error);
            else if (wasInteraction && gameDebugHost == LovePlusGameSettingsHost.Myroom) ShowLoverRoomDebugMenu();
            return true;
        }
    }
}
