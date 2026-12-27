using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusAiPanel aiPanel;
        private LovePlusAiSettings aiSettings;
        private LovePlusAiSettings aiStandaloneSettings;
        private bool aiHasPrivateConfig;
        private LovePlusAiRoomLink aiRoomLink;
        private LovePlusDialogueMotions videoMotions;
        private string videoNextMotion;
        private LovePlusAiServices aiServices;
        private LovePlusAiConversation aiConversation;
        private LovePlusAiAudioPlayer aiAudio;
        private LovePlusAiMemoryStore aiMemory;
        private LovePlusAiRoutineSnapshot aiRoutine;
        private LovePlusAiTimePreset aiTimePreset;
        private uint? aiRoutineClothSelector;
        private int aiLastRoomTimeBucket = -1;
        private double aiNextRoutineCheckAt, aiNextTouchTurnAllowedAt;
        private LovePlusLoadedSave aiSnapshot;
        private IDisposable aiAppearanceMode;
        private bool aiWiderMidShot = true;
        private LovePlusScreenTransition aiTransition;
        private CancellationTokenSource aiTurn;
        private int aiGirl, aiGeneration;
        private bool aiReady, aiOldLipEnabled;
        private string aiStartupConfigWarning;
        private LovePlusVoiceLipSync aiOriginalLip;

        private DateTime CurrentAiEffectiveClock =>
            LovePlusAiDailyRoutine.ResolveEffectiveClock(LoverLocalNow, aiTimePreset);

        private string AiReadyStatus
        {
            get
            {
                var baseMode = aiSettings.mode == "offline" ? "离线演示 · 固定回复" :
                    aiRoomLink != null ? "视频通话中" :
                    aiSettings.HasSpeech(aiGirl) ? "AI 对话 · 文字与语音" : "AI 对话 · 仅文字";
                return aiMood != null && aiMood.Mood != LovePlusAiMoodState.Calm
                    ? baseMode + " · " + aiMood.DisplayName
                    : baseMode;
            }
        }

        private void StartAiGirlfriend() => StartAiPresentation(null);

        private void StartAiPresentation(LovePlusAiRoomLink video, string videoSceneId = null)
        {
            if (aiPanel != null) return;
            if (video == null) { ClearScreensForTitle(); titlePresentation.Hide(); }
            else
            {
                HideLoverHome();
                loverRoomShellRoot?.SetActive(false);
                itemSpritePresenter?.SetSurfaceVisible(false);
                fullBleedBackdrop.SetActive(false);
                fashionPresentation.SelectScriptItemMaskOwner(null);
            }
            aiRoomLink = video;
            activePlayMode = DemoPlayMode.AiGirlfriend;
            aiSnapshot = LovePlusSaveCodec.Restore(LovePlusSaveCodec.Capture(persistentSession.Progression,
                persistentSession.ScenarioState, persistentSession.Revision, storyMode: persistentSession.StoryMode,
                guide: persistentSession.Guide));
            activeScenarioState = aiSnapshot.ScenarioState;
            activeOpeningProfile = aiSnapshot.Progression.OpeningProfile;
            aiGirl = aiSnapshot.Progression.LoverMode.IsActive ? aiSnapshot.Progression.LoverMode.GirlId : 0;
            aiTimePreset = LovePlusAiTimePreset.RealTime;
            aiSceneId = LovePlusAiSceneCatalog.DefaultSceneId;
            aiFocusEndsAt = 0;
            aiFocusTotalMinutes = 0;
            aiTouchStreak = 0;
            aiLastTouchAt = 0;
            aiInActivityGazePose = false;
            aiPanel = new LovePlusAiPanel((RectTransform)safeAreaRoot, canvas.transform, uiFont,
                SendAiInput, CancelAiTurn, ExitAiGirlfriend, ShowAiConfiguration,
                OnAiVoiceHoldStart, OnAiVoiceHoldRelease, OnAiUserAttentionEngaged);
            if (video == null) aiPanel.AttachTouchSurface(ResolveScenarioTouchRegion, OnAiCharacterTouch, OnAiBackgroundTap);
            else
            {
                aiSceneId = videoSceneId;
                aiPanel.SetChannel("视频", true, CanUseCallMic(video.Settings), ToggleCallWindow);
            }
            aiPanel.SetReady(false);
            StartAiGyroParallax();
            aiOriginalLip = GetComponent<LovePlusVoiceLipSync>();
            aiOldLipEnabled = aiOriginalLip != null && aiOriginalLip.enabled;
            if (aiOriginalLip != null) aiOriginalLip.enabled = false;
            var audioRoot = new GameObject("AI Speech Playback"); audioRoot.transform.SetParent(transform, false);
            aiAudio = audioRoot.AddComponent<LovePlusAiAudioPlayer>();
            aiAudio.Initialize(dialogueAudioSource, value => {
                if (scenarioFashionSession?.IsActive == true) scenarioFashionSession.SetMouthOpenType(value);
            });
            RefreshScenarioChromeVisibility();
            aiHasPrivateConfig = false;
            aiStartupConfigWarning = null;
            aiStandaloneSettings = null;
            _ = PrepareAiGirlAsync(++aiGeneration);
        }

        private bool IsCurrentAi(int generation) => this != null && aiPanel != null && generation == aiGeneration;

        private void BindAiRoom()
        {
            aiMemory = aiRoomLink?.Memory ?? new LovePlusAiMemoryStore();
            BindAiRoomServices();
        }

        private void BindAiRoomServices()
        {
            string configReason = null;
            if (aiRoomLink == null && aiStandaloneSettings == null)
                aiStandaloneSettings = LovePlusAiSettings.LoadForRuntime(
                    out aiStartupConfigWarning, out configReason, out aiHasPrivateConfig);
            var lover = aiSnapshot.Progression.LoverMode;
            aiSettings = aiRoomLink?.Settings ?? aiStandaloneSettings;
            if (aiRoomLink == null && !aiHasPrivateConfig && lover.IsActive &&
                !companionStorageError && persistentSession.HasLoadedSave)
            {
                try
                {
                    var slot = persistentSession.SlotName;
                    var key = persistentSession.LocalContentId;
                    // This preview may have been loaded before the first model grant.
                    if (key == null && companionOptions?.RoomModels.Count > 0 &&
                        LovePlusJsonSaveStore.IsStorySlot(slot) && saveStore.TryLoadForCompanion(slot, out var saved) &&
                        saved.revision == persistentSession.Revision && saved.saved_at_utc == persistentSession.SavedAtUtc)
                        key = saved.localContentId;
                    aiSettings = LovePlusAiRoomLink.TitleModel(companionOptions, companionJournal,
                        slot, key, lover.GirlId, aiGirl) ?? aiSettings;
                }
                catch (Exception) { Debug.LogWarning("无法读取模型设置，本次使用离线房间。"); }
            }
            if (aiRoomLink == null && aiSettings.mode == "live")
            {
                try
                {
                    var voice = LovePlusSpeechProfile.ForScene(aiGirl, "标题");
                    if (voice != null)
                        aiSettings = new LovePlusAiSettings { mode = aiSettings.mode, chat = aiSettings.chat, speech = voice };
                }
                catch (Exception) { aiPanel.SetStatus("无法读取本机配音设置"); }
            }
            aiDiagnostics = aiRoomLink != null ? null : new LovePlusAiDiagnostics(aiSettings.chat.api_key, aiSettings.speech.api_key,
                aiSettings.speech.secret_id, aiSettings.speech.secret_key, aiSettings.speech.session_token);
            if (!string.IsNullOrEmpty(configReason))
            {
                aiDiagnostics?.Add("配置加载回退", new { reason = configReason, mode = aiSettings.mode });
                Debug.LogWarning("LOVEPLUS_AI_CONFIG_FALLBACK: " + configReason);
            }
            // Linked requests may include SMS excerpts. Keep them out of the room's diagnostic viewer.
            try { aiServices = new LovePlusAiServices(aiSettings, aiDiagnostics); }
            catch (Exception e) when (aiRoomLink == null)
            {
                aiSettings = new LovePlusAiSettings { mode = "offline" };
                aiStartupConfigWarning ??= "语音或模型服务协议未就绪，已回退离线模式（可在配置中修正）";
                aiDiagnostics?.Add("服务初始化回退", new { error = e.GetType().Name });
                aiServices = new LovePlusAiServices(aiSettings, aiDiagnostics);
            }
        }

        private uint ResolveAiUpperBodyCameraSelector() =>
            aiWiderMidShot
                ? new uint[] { 59u, 142u, 226u }[aiGirl]   // cam_*_normal_far_* (180cm relaxed upper-body)
                : new uint[] { 0u, 85u, 167u }[aiGirl];    // cam_*_normal_mid_* (150cm standard story mid-shot)

        private async Task PrepareAiGirlAsync(int generation, bool countVisit = true)
        {
            aiReady = false;
            ResetAiPerformanceState();
            cameraPresentation.SetAiActionFraming(false);
            aiOriginalOutfit = null; aiOriginalAppearance = null; aiRoutineClothSelector = null;
            aiClothOverride = null; aiHairOverride = null; aiHairColorOverride = null;
            aiPanel.CloseModal(); aiPanel.SetReady(false); aiPanel.SetStatus(aiRoomLink == null ? "正在准备房间与人物……" : "正在接通……");
            aiConversation?.Dispose(); aiConversation = null;
            BindAiRoom();
            aiPanel.BindArchive(aiMemory, aiGirl, aiRoomLink?.SmsContext, id =>
            {
                aiConversation?.ForgetFloor(id);
                try { aiRoomLink?.ForgetPrivate?.Invoke(id); }
                catch (Exception) { companionStorageError = true; }
            });
            aiAppearanceMode?.Dispose(); aiAppearanceMode = null;
            aiTransition = LovePlusScreenTransition.ForCanvas(canvas);
            aiTransition.Cover(.25f);
            try
            {
                while (IsCurrentAi(generation) && !aiTransition.IsCovered) await Task.Yield();
                if (!IsCurrentAi(generation)) return;
                EnsureAiCatalogsLoaded();
                aiRoutine = LovePlusAiDailyRoutine.Evaluate(aiGirl, LoverLocalNow, aiTimePreset);
                var heroineMemory = countVisit
                    ? aiMemory.RecordVisit(aiGirl, DateTime.UtcNow)
                    : aiMemory.ForGirl(aiGirl);

                characterRoot.SetActive(false); scenarioFashionSession.Deactivate();
                var warmRequest = LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(OpeningCharacterResources[aiGirl]);
                while (IsCurrentAi(generation) && !warmRequest.isDone) await Task.Yield();
                if (!IsCurrentAi(generation)) return;
                fashionPresentation.ResetCharacter((uint)aiGirl);
                ConfigureOpeningCharacter(aiGirl);
                aiAppearanceMode = fashionPresentation.BeginActivityAppearanceMode((uint)aiGirl, 2);
                ApplyAiBackgroundForCurrentScene(aiRoutine.EffectiveClock, aiRoutine.WeatherCode);
                aiLastRoomTimeBucket = aiRoutine.RoomTimeBucket;
                aiNextRoutineCheckAt = Time.realtimeSinceStartupAsDouble + 20.0;

                var selectedLover = aiSnapshot.Progression.LoverMode;
                fashionPresentation.SetCoordinateEnvironment(new LovePlusFashionCoordinateEnvironment {
                    CurrentState = () => aiSnapshot.ScenarioState,
                    CurrentDate = () => aiSnapshot.Progression.Calendar.OriginalDate,
                    CurrentHour = () => CurrentAiEffectiveClock.Hour,
                    NextRandom = aiSnapshot.ScenarioState.NextRandom,
                    CurrentCharacterType = girl => selectedLover.IsActive && selectedLover.GirlId == girl
                        ? selectedLover.CharacterType.Value : aiSnapshot.Progression.Relationship(girl).CharacterType,
                    CurrentRuntimeKind = girl => selectedLover.IsActive && selectedLover.GirlId == girl
                        ? LovePlusGirlFeelingRules.Level(selectedLover.CharacterType.Value, selectedLover.Feeling.Value)
                        : LovePlusGirlFeelingRules.Level(aiSnapshot.Progression.Relationship(girl).CharacterType,
                            aiSnapshot.Progression.Relationship(girl).Feeling),
                    CurrentBackground = () => checked((int)CurrentAiSceneSpot.ResolveSelector(aiGirl)),
                    CurrentResolvedBackground = () => backgroundPresentation.Current == null ? -1 :
                        checked((int)backgroundPresentation.Current.Resource.background_id),
                    CurrentLoverGirl = () => selectedLover.IsActive ? selectedLover.GirlId : -1,
                    CurrentLoverAppearance = girl => selectedLover.IsActive && selectedLover.GirlId == girl ? selectedLover.Appearance : null,
                    CurrentScriptUmbrellaMode = () => 0u
                });
                // All outfit preparation consumes only the detached snapshot's relationship and RNG.
                fashionPresentation.PrepareActivityCasualOutfit((uint)aiGirl, aiRoutine.EffectiveClock,
                    aiSnapshot.Progression, aiSnapshot.ScenarioState);
                LovePlusCommittedFashionState committed = null;
                LovePlusFashionAppearanceState appearance = null;
                void Cloth(LovePlusCommittedFashionState state) => committed = state;
                void Appearance(LovePlusFashionAppearanceState state) => appearance = state;
                fashionPresentation.FashionCommitted += Cloth; fashionPresentation.AppearanceChanged += Appearance;
                try { fashionPresentation.Commit((uint)aiGirl); }
                finally { fashionPresentation.FashionCommitted -= Cloth; fashionPresentation.AppearanceChanged -= Appearance; }
                if (committed == null) throw new InvalidOperationException("人物服装尚未就绪。");
                aiOriginalOutfit = committed; aiOriginalAppearance = appearance;
                scenarioSessionActive = true; characterRoot.SetActive(true);
                await scenarioFashionSession.ActivateAsync(aiGirl);
                if (!IsCurrentAi(generation)) return;

                aiRoutineClothSelector = LovePlusAiDailyRoutine.SelectRoutineClothSelector(
                    aiRoutine, aiWardrobe, AiAvailableClothes());
                if (heroineMemory != null && aiRoomLink == null)
                {
                    if (heroineMemory.saved_hair_family.HasValue && heroineMemory.saved_hair_style.HasValue &&
                        scenarioFashionSession.CanLoadHair(
                            (uint)heroineMemory.saved_hair_style.Value,
                            (uint)heroineMemory.saved_hair_family.Value,
                            aiGirl))
                    {
                        aiHairOverride = (heroineMemory.saved_hair_family.Value, heroineMemory.saved_hair_style.Value);
                    }
                    if (heroineMemory.saved_hair_color.HasValue)
                        aiHairColorOverride = heroineMemory.saved_hair_color.Value;
                }

                if (aiRoutineClothSelector.HasValue)
                    await ApplyAiStandaloneClothAsync(aiRoutineClothSelector.Value);
                else
                    await scenarioFashionSession.ApplyFashionStateAsync(committed);
                if (!IsCurrentAi(generation)) return;

                // Always apply the full native hair + fixed slot-3 face + material tint + PICA composite lighting publication.
                var initialAppearance = BuildEffectiveAiAppearanceState();
                await scenarioFashionSession.ApplyAppearanceStateAsync(initialAppearance);
                if (!IsCurrentAi(generation)) return;

                scenarioFashionSession.SetAutomaticMotionReturn(false);
                scenarioFashionSession.PlayMotion(0x27a, false, new[] { 0u, 0u, 0x27au });
                scenarioFashionSession.SetEyesTowardCamera(true, 0);
                scenarioFashionSession.SetVisible(true);
                cameraPresentation.SetCamera(ResolveAiUpperBodyCameraSelector());
                var deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (IsCurrentAi(generation) && (!scenarioFashionSession.HasVisiblePublishedAppearance || scenarioFashionSession.IsMotionStartPending ||
                    backgroundPresentation.IsLoading || !backgroundPresentation.HasPublishedBackground))
                {
                    if (Time.realtimeSinceStartupAsDouble > deadline) throw new InvalidOperationException("人物加载超时。");
                    await Task.Yield();
                }
                if (!IsCurrentAi(generation)) return;
                var lover = aiSnapshot.Progression.LoverMode;
                var sameLover = lover.IsActive && lover.GirlId == aiGirl;
                int? personality = sameLover ? lover.CharacterType : aiSnapshot.Progression.Relationship((uint)aiGirl).CharacterType;
                var context = new LovePlusAiContext(
                    aiGirl,
                    personality,
                    sameLover ? "当前存档的恋人" : "独立 AI 女友演示，不代表原存档关系变化",
                    aiSnapshot.StoryMode.Profile?.GivenName,
                    aiPerformance,
                    aiRoomLink == null ? aiWardrobe : null,
                    CaptureAiTurnState);
                aiConversation = new LovePlusAiConversation(context, aiSettings.mode == "offline"
                    ? (ILovePlusAiChat)new LovePlusAiOfflineChat() : aiServices);

                if (aiRoomLink != null)
                {
                    aiConversation.SharedMessages = aiRoomLink.Messages;
                    aiConversation.MotionMenu = line => {
                        videoMotions = new LovePlusDialogueMotions(aiGirl, scenarioFashionSession.MotionVariantFor(aiGirl),
                            null, aiMood.RecentMotions, id => scenarioFashionSession.CanPlayMotion(id, aiGirl));
                        if (!videoMotions.Available) return null;
                        return videoMotions.OfferTurn(line, aiMood.Mood);
                    };
                    if (companionOptions.Tools && aiSettings.mode != "offline")
                    {
                        var tools = new LovePlusVideoMotionTools(aiSettings.chat, companionOptions.BudgetK);
                        aiConversation.RoomReply = (messages, trace, token) =>
                            tools.Reply(messages, trace, videoMotions, aiServices, token);
                    }
                }
                else aiConversation.TraceSources = trace =>
                    aiMemory.ForGirl(aiGirl).TraceTopics(trace, LovePlusAiMemoryStore.MaxRecentTopics, true);
                var openingGreeting = LovePlusAiDailyRoutine.BuildOpeningGreeting(
                    aiRoutine, heroineMemory, aiSettings.mode == "offline");
                if (aiRoomLink != null)
                {
                    openingGreeting = videoIncoming ? "啊，接通了。刚才有点想见你……" :
                        new[] { "嗯，看得见我吗？", "喂～画面出来了吗？", "接到你的电话了呢，怎么啦？" }[aiGirl];
                    if (companionOptions.Turns > 0 && heroineMemory?.floors.Count > 0) aiRoutine.InitialMood = heroineMemory.last_mood;
                }
                aiPanel.ResetConversation(openingGreeting);
                aiMood.ApplyTurn(aiRoutine.InitialMood, aiRoutine.InitialMoodIntensity,
                    aiRoutine.WelcomeExpression, "idle", Time.realtimeSinceStartupAsDouble);
                aiReady = true; aiPanel.SetReady(true);
                if (!string.IsNullOrEmpty(aiStartupConfigWarning))
                {
                    aiPanel.SetStatus(aiStartupConfigWarning);
                    aiStartupConfigWarning = null;
                }
                else
                {
                    aiPanel.SetStatus(AiReadyStatus);
                }
                if (!SetAiExpression(aiRoutine.WelcomeExpression, "作息问候", 2.1, 0.58f, 340f, useAfterglow: false))
                    SetAiExpression("neutral", "房间准备", 0, 0.50f, 300f);
                StartOrRefreshAiRoomBgm();
                ScheduleNextAiAmbientIdle(Time.realtimeSinceStartupAsDouble);
                aiDiagnostics?.Add("房间就绪", new
                {
                    girl = aiGirl,
                    mode = aiSettings.mode,
                    preset = aiTimePreset.ToString(),
                    lplus_activity = aiRoutine.ActivityTitle,
                    outfit = CurrentAiOutfitLabel(),
                    hair = CurrentAiHairLabel(),
                    visits = heroineMemory?.visit_count ?? 1,
                    memories = heroineMemory?.notes?.Count ?? 0
                });
                Debug.Log("LOVEPLUS_AI_ROOM_READY: girl=" + aiGirl + ", offline=" + (aiSettings.mode == "offline") +
                    ", activity=" + aiRoutine.ActivityId);
            }
            catch (Exception error)
            {
                if (IsCurrentAi(generation))
                {
                    aiPanel.SetStatus(aiRoomLink == null ? "房间准备失败，可切换女友重试或返回" : "画面未能接通，请挂断后重试");
                    Debug.LogWarning("LOVEPLUS_AI_ROOM_FAILED: " + error.GetType().Name + ": " + error.Message);
                }
                // This path only prepares game resources; service exceptions are handled separately without logging.
            }
            finally { if (IsCurrentAi(generation)) aiTransition.Finish(.25f); }
        }

        private void EnsureAiCatalogsLoaded()
        {
            if (aiPerformance == null)
            {
                var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiPerformanceCatalog");
                if (asset == null) throw new InvalidOperationException("找不到 AI 表现目录。");
                aiPerformance = LovePlusAiPerformanceCatalog.Load(asset.text);
            }
            if (aiWardrobe == null)
            {
                var wardrobeAsset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusAiWardrobeCatalog");
                if (wardrobeAsset == null) throw new InvalidOperationException("找不到 AI 衣橱与发型目录。");
                aiWardrobe = LovePlusAiWardrobeCatalog.Load(wardrobeAsset.text);
            }
        }

        private LovePlusAiTurnState CaptureAiTurnState()
        {
            var mem = aiMemory?.ForGirl(aiGirl);
            var routineText = aiRoutine == null
                ? null
                : aiRoutine.PeriodLabel + " · " + aiRoutine.ActivityTitle + "（" + aiRoutine.DayKindLabel + " · " + aiRoutine.WeatherLabel + "）";
            return new LovePlusAiTurnState
            {
                Bond = aiRoomLink == null ? (LovePlusCompanionPersona.Bond?)null : CurrentBond(aiGirl),
                Interaction = aiRoomLink == null ? null : RemotePresence,
                Mood = aiMood.Mood,
                MoodIntensity = aiMood.Intensity,
                CurrentLocation = CurrentAiSceneSpot.Title,
                CurrentOutfit = CurrentAiOutfitLabel(),
                CurrentHairstyle = CurrentAiHairLabel(),
                CurrentHairColor = CurrentAiHairColorLabel(),
                DailyActivity = IsOutdoorVideoCall ? LovePlusAiSceneCatalog.VideoOutdoors.Title : routineText,
                DailyNarrative = IsOutdoorVideoCall ? "她正在外出，具体地点和目的地不明。" : aiRoutine?.ActivityNarrative,
                VisitCount = mem?.visit_count ?? 1,
                MemoryNotes = aiRoomLink == null && mem?.notes != null ? mem.notes.ToArray() : Array.Empty<string>(),
                RecentTopics = aiRoomLink == null ? mem?.recent_topics?.ToArray() : Array.Empty<string>(),
                PhoneContext = aiRoomLink?.PhoneContext,
                RecentMotions = aiMood.RecentMotions
            };
        }

        private void NextAiGirl()
        {
            if (aiRoomLink != null || aiPanel == null || aiSettings == null || (!aiReady && aiConversation == null && aiTransition?.IsRunning == true)) return;
            CancelAiTurn(); aiGirl = (aiGirl + 1) % 3;
            _ = PrepareAiGirlAsync(++aiGeneration);
        }

        private void SendAiInput()
        {
            if (!aiReady || aiConversation == null || aiPanel.Busy) return;
            var input = aiPanel.Input.text.Trim(); if (input.Length == 0) return;
            aiPanel.Input.text = string.Empty;
            _ = SendAiTurnAsync(input, input, isTouchTurn: false);
        }

        private async Task SendAiTurnAsync(string input, string displayUserLine, bool isTouchTurn)
        {
            if (!aiReady || aiConversation == null || aiPanel == null || aiPanel.Busy) return;
            var panel = aiPanel; var generation = aiGeneration;
            if (videoNextMotion != null) AlpDiagnostic("VIDEO_SECOND_CANCEL new_turn");
            videoNextMotion = null;
            var turn = aiTurn = new CancellationTokenSource();
            var replyPublished = false;
            var willSpeak = aiSettings.mode != "offline" && aiSettings.HasSpeech(aiGirl);
            panel.SetBusy(true); panel.Append("你", displayUserLine);
            panel.SetStatus(isTouchTurn ? "她感受到了你的轻触……" : "正在想怎么回答……");
            ScheduleNextAiAmbientIdle(Time.realtimeSinceStartupAsDouble + 20);

            using var thinkingCts = CancellationTokenSource.CreateLinkedTokenSource(turn.Token);
            if (!isTouchTurn)
                _ = TriggerThinkingPoseDelayedAsync(input, willSpeak, generation, thinkingCts.Token);

            try
            {
                var reply = await aiConversation.SendAsync(input, CurrentAiEffectiveClock);
                if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;

                var now = Time.realtimeSinceStartupAsDouble;
                if (!isTouchTurn) aiRoomLink?.Soften(reply, input);
                aiMood.ApplyTurn(reply.mood, reply.mood_intensity, reply.expression, reply.motion, now);
                var destinationSpot = !string.IsNullOrEmpty(reply.scene) ? LovePlusAiSceneCatalog.FindById(reply.scene) : null;
                var changingScene = destinationSpot != null && !string.Equals(destinationSpot.Id, aiSceneId, StringComparison.OrdinalIgnoreCase);
                var effectiveWardrobe = changingScene ? CoordinateOutfitForSceneTravel(destinationSpot, reply.wardrobe) : reply.wardrobe;
                var wardrobePlan = ResolveAiWardrobePlan(effectiveWardrobe);
                if (reply.focus_minutes.HasValue)
                    StartAiFocusTimer(reply.focus_minutes.Value);

                IReadOnlyList<string> speechChunks = Array.Empty<string>();
                Task<LovePlusAiSpeechAudio>[] speechTasks = Array.Empty<Task<LovePlusAiSpeechAudio>>();
                LovePlusAiSpeechAudio firstSpeech = null;
                Task<LovePlusAiSpeechAudio> afterSpeechTask = null;
                LovePlusAiServiceException speechError = null;
                using var ttsGate = new SemaphoreSlim(MaxInFlightAiTtsRequests, MaxInFlightAiTtsRequests);

                if (willSpeak)
                {
                    panel.SetStatus("正在准备语音……");
                    speechChunks = LovePlusAiLipSyncTrack.SplitJapaneseSentences(reply.text_ja);
                    speechTasks = StartPipelinedAiSpeechSynthesis(speechChunks, reply.text_ja, ttsGate, turn.Token);
                    // Queue follow-up showcase TTS behind the 2-in-flight semaphore so primary chunks always take priority!
                    if (wardrobePlan.HasChanges && !string.IsNullOrWhiteSpace(effectiveWardrobe?.after_text_ja))
                    {
                        var afterChunks = LovePlusAiLipSyncTrack.SplitJapaneseSentences(effectiveWardrobe.after_text_ja);
                        if (afterChunks.Count > 0)
                            afterSpeechTask = SynthesizeGatedAsync(aiGirl, afterChunks[0], ttsGate, required: false, turn.Token);
                    }

                    if (speechTasks.Length > 0)
                    {
                        try
                        {
                            firstSpeech = await speechTasks[0];
                        }
                        catch (LovePlusAiServiceException ttsError)
                        {
                            speechError = ttsError;
                        }
                    }
                    if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                }

                // Cancel thinking micro-pose right before synchronized performance starts.
                thinkingCts.Cancel();
                aiInActivityGazePose = false;
                RestoreCameraEyeGaze();

                if (aiRoomLink?.Mind != null && !isTouchTurn && !reply.ExplicitExpression &&
                    !reply.ExplicitMotion && reply.motion == "idle" &&
                    (aiMood.Mood == LovePlusAiMoodState.Shy || aiMood.Mood == LovePlusAiMoodState.Sulky) &&
                    scenarioFashionSession.ActivePresentation is { } gaze)
                {
                    gaze.SetEyesTowardCamera(false, 180);
                    gaze.SetEyeDirection(4);
                    aiGazeResetAt = Time.realtimeSinceStartupAsDouble + (aiMood.Mood == LovePlusAiMoodState.Shy ? .68 : .98);
                }

                // Synchronize text, expression, gesture, and voice onset on the exact same frame.
                bool permitted = aiRoomLink == null || VideoMotionAllowed(reply.motion);
                var motionAvailable = permitted && PlayAiMotion(reply.motion, blendMs: 480u);
                if (aiRoomLink != null)
                {
                    // The body owns the sequence. Speech may finish first, span multiple
                    // chunks or be unavailable. None of those should skip/replay beat two.
                    if (reply.secondary_motion != null && VideoMotionAllowed(reply.secondary_motion))
                    {
                        if (motionAvailable && aiMotionDuration > 0)
                            videoNextMotion = reply.secondary_motion;
                        else if (reply.motion == "idle" && PlayAiMotion(reply.secondary_motion, blendMs: 520u))
                        {
                            motionAvailable = true;
                            aiMood.RecordMotion(reply.secondary_motion);
                        }
                    }
                    AlpDiagnostic($"VIDEO_MOTION pool={videoMotions?.Count} offered={videoMotions?.Offered.Count} " +
                        $"action={reply.motion} applied={motionAvailable} second={reply.SecondaryStatus} queued={videoNextMotion ?? "none"}");
                }
                if (!motionAvailable) PlayAiMotion("idle", blendMs: 560u);
                var faceStrength = aiMood.ScaleTurnFaceStrength(
                    LovePlusAiPerformanceCatalog.TryFace(reply.expression, out var parsedFace) ? parsedFace : 0u,
                    reply.ExplicitExpression);
                var faceHold = firstSpeech != null
                    ? double.PositiveInfinity
                    : Mathf.Clamp(1.45f + reply.text.Length * .04f, 1.9f, 3.2f);
                var faceAvailable = SetAiExpression(
                    reply.expression,
                    reply.ExplicitExpression ? "明确表情请求" : "模型选择",
                    faceHold,
                    faceStrength,
                    420f,
                    useAfterglow: true);
                if (!faceAvailable) SetAiExpression("neutral", "资源回退", 0, 0.50f, 450f);

                var renderedExpression = aiExpression;
                aiDiagnostics?.Add("回复执行", new
                {
                    mood = aiMood.Mood,
                    mood_intensity = Math.Round(aiMood.Intensity, 2),
                    model_expression = reply.ModelExpression,
                    expression = reply.expression,
                    model_motion = reply.ModelMotion,
                    motion = reply.motion,
                    secondary_motion = reply.secondary_motion,
                    applied_expression = renderedExpression,
                    applied_motion = aiMotion,
                    explicit_expression = reply.ExplicitExpression,
                    explicit_motion = reply.ExplicitMotion,
                    scene = changingScene ? destinationSpot.Id : null,
                    focus_minutes = reply.focus_minutes,
                    has_wardrobe = wardrobePlan.HasChanges,
                    memory_note = reply.memory_note
                });

                if (!motionAvailable && reply.ExplicitMotion || !faceAvailable && reply.ExplicitExpression)
                    panel.Append("系统", "（当前外观缺少请求的表现资源）");

                var dialogue = aiRoomLink == null ? reply.text : LovePlusCallText.Spoken(reply.text).Trim();
                var display = aiRoomLink == null
                    ? "（" + AiExpressionName(aiExpression) + " · " + AiMotionName(aiMotion) + "）" + dialogue : dialogue;
                if (dialogue.Length > 0)
                    panel.Append(LovePlusAiContext.Names[aiGirl], display, cleanSubtitleOverride: dialogue);
                aiMemory.RecordTurn(aiGirl, input, dialogue, reply.memory_note, aiMood.Mood,
                    aiConversation.LastTrace, aiRoomLink == null ? "通信" : "视频", displayUserLine, CurrentAiEffectiveClock,
                    isTouchTurn ? "none" : aiRoomLink?.Impression(reply));
                replyPublished = true;

                if (firstSpeech != null)
                {
                    await PlayPipelinedAiSpeechAsync(
                        speechChunks,
                        firstSpeech,
                        speechTasks,
                        panel,
                        generation,
                        turn.Token,
                        allowSecondaryBeat: aiRoomLink == null && !wardrobePlan.HasChanges && !changingScene,
                        preferredSecondaryMotion: reply.secondary_motion);
                    if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                }
                else if (wardrobePlan.HasChanges || changingScene)
                {
                    // Brief reading pause in text-only/offline mode before fading into the scene/outfit transition.
                    await DelaySecondsCancelableAsync(0.45f, generation, turn.Token);
                    if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                }

                if (changingScene)
                {
                    await PerformAiSceneTravelAsync(destinationSpot.Id, wardrobePlan, generation, turn.Token);
                    if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                    if (wardrobePlan.HasChanges && !string.IsNullOrWhiteSpace(effectiveWardrobe?.after_text_zh))
                    {
                        await PresentWardrobeAftermathAsync(effectiveWardrobe, null, afterSpeechTask, panel, generation, turn.Token);
                        if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                    }
                    else
                    {
                        PlayAiMotion("motion_0070", force: true, blendMs: 460u);
                        SetAiExpression("face_001", "到达地点", 2.3, 0.72f, 380f, useAfterglow: true);
                    }
                }
                else if (wardrobePlan.HasChanges)
                {
                    await PerformWardrobeShowcaseTurnAsync(effectiveWardrobe, wardrobePlan, afterSpeechTask, panel, generation, turn.Token);
                    if (!IsCurrentAi(generation) || !ReferenceEquals(aiTurn, turn)) return;
                }
                else if (!string.IsNullOrWhiteSpace(reply.wardrobe?.outfit) ||
                         !string.IsNullOrWhiteSpace(reply.wardrobe?.hair_style) ||
                         !string.IsNullOrWhiteSpace(reply.wardrobe?.hair_length) ||
                         !string.IsNullOrWhiteSpace(reply.wardrobe?.hair_color))
                {
                    panel.Append("系统", "（没有找到匹配的装扮资源，保持当前装扮）");
                }

                if (IsCurrentAi(generation))
                    panel.SetStatus(speechError != null ? speechError.Message : AiReadyStatus);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (IsCurrentAi(generation) && ReferenceEquals(aiTurn, turn))
                {
                    panel.SetStatus(error is LovePlusAiServiceException ? error.Message : "回复未完成，可重新发送；已有文字已保留");
                    // Keep the input available for explicit retry, without replaying any game operation.
                    if (!isTouchTurn && !replyPublished && string.IsNullOrEmpty(panel.Input.text)) panel.Input.text = input;
                }
            }
            finally
            {
                thinkingCts.Cancel();
                if (IsCurrentAi(generation) && ReferenceEquals(aiTurn, turn))
                {
                    if (double.IsPositiveInfinity(aiFaceExpires))
                        aiFaceExpires = Time.realtimeSinceStartupAsDouble + .85;
                    ScheduleNextAiAmbientIdle(Time.realtimeSinceStartupAsDouble);
                    aiTurn = null; panel.SetBusy(false);
                }
                turn.Dispose();
            }
        }

        private async Task TriggerThinkingPoseDelayedAsync(string input, bool willSpeak, int generation, CancellationToken token)
        {
            try
            {
                await DelaySecondsCancelableAsync(0.28f, generation, token);
                if (!IsCurrentAi(generation) || token.IsCancellationRequested) return;
                var curious = input.Contains("?") || input.Contains("？") || input.Contains("吗") || input.Contains("为什么");
                SetAiExpression(curious ? "face_040" : "face_005", "倾听思考", 0, 0.45f, 460f);
                if (willSpeak && aiMotion == "idle")
                {
                    var pick = curious ? 48u : 519u;
                    if (scenarioFashionSession.CanPlayMotion(pick, aiGirl))
                        PlayAiMotion(LovePlusAiPerformanceCatalog.MotionId(pick), blendMs: 540u);
                }
            }
            catch (OperationCanceledException) { }
        }

        private async Task<LovePlusAiSpeechAudio> TrySynthesizeOptionalAsync(int girl, string textJa, CancellationToken token)
        {
            try { return await aiServices.SynthesizeAsync(girl, textJa, token); }
            catch { return null; }
        }

        private async Task PlaySynchronizedAiSpeechAsync(LovePlusAiSpeechAudio pcm, string spokenTextJa, LovePlusAiPanel panel,
            int generation, CancellationToken token, bool allowSecondaryBeat, string preferredSecondaryMotion)
        {
            if (aiFace.GetValueOrDefault() != 0)
                aiFaceExpires = double.PositiveInfinity;
            aiAudio.Play(pcm, spokenTextJa);
            panel.SetStatus("正在说话……");
            aiDiagnostics?.Add("语音播放开始", new { girl = aiGirl, samples = pcm.Samples.Length, sample_rate = pcm.SampleRate, channels = pcm.Channels, duration = Math.Round(pcm.Duration, 2) });

            var startedAt = Time.realtimeSinceStartupAsDouble;
            var secondaryFired = !allowSecondaryBeat || pcm.Duration < 4.6f;

            while (IsCurrentAi(generation) && aiAudio.IsPlaying)
            {
                token.ThrowIfCancellationRequested();
                if (!secondaryFired && aiMotion == "idle")
                {
                    var elapsed = Time.realtimeSinceStartupAsDouble - startedAt;
                    var remaining = pcm.Duration - elapsed;
                    if (elapsed >= 1.6 && remaining >= 1.7)
                    {
                        secondaryFired = true;
                        var beat = ChooseSecondarySpeechBeat(preferredSecondaryMotion);
                        if (beat != null && PlayAiMotion(beat, blendMs: 540u))
                            aiMood.RecordMotion(beat);
                    }
                }
                await Task.Yield();
            }

            if (IsCurrentAi(generation))
            {
                aiAudio.Stop();
                aiDiagnostics?.Add("语音播放结束", new { girl = aiGirl });
            }
        }

        private string ChooseSecondarySpeechBeat(string preferred)
        {
            if (!string.IsNullOrEmpty(preferred) && preferred != "idle" &&
                LovePlusAiPerformanceCatalog.TryMotion(preferred, out var pSel) &&
                scenarioFashionSession.CanPlayMotion(pSel, aiGirl))
                return preferred;

            var candidates = aiMood.Mood switch
            {
                LovePlusAiMoodState.Happy => new uint[] { 700, 25, 51 },
                LovePlusAiMoodState.Playful => new uint[] { 25, 694, 51 },
                LovePlusAiMoodState.Shy => new uint[] { 46, 700, 50 },
                LovePlusAiMoodState.Affectionate => new uint[] { 700, 690, 46 },
                LovePlusAiMoodState.Worried => new uint[] { 407, 700, 310 },
                LovePlusAiMoodState.Sulky => new uint[] { 23, 702 },
                _ => new uint[] { 310, 700, 48 }
            };
            foreach (var sel in candidates)
            {
                var id = LovePlusAiPerformanceCatalog.MotionId(sel);
                if (!aiMood.RecentMotions.Contains(id) && scenarioFashionSession.CanPlayMotion(sel, aiGirl))
                    return id;
            }
            return null;
        }

        private async Task PerformWardrobeShowcaseTurnAsync(LovePlusAiWardrobeAction action, AiWardrobePlan plan,
            Task<LovePlusAiSpeechAudio> afterSpeechTask, LovePlusAiPanel panel, int generation, CancellationToken token)
        {
            var appliedSummary = await ApplyAiWardrobePlanWithTransitionAsync(plan, generation, token);
            if (!IsCurrentAi(generation) || token.IsCancellationRequested || string.IsNullOrEmpty(appliedSummary))
                return;
            await PresentWardrobeAftermathAsync(action, appliedSummary, afterSpeechTask, panel, generation, token);
        }

        private async Task PresentWardrobeAftermathAsync(LovePlusAiWardrobeAction action, string appliedSummary,
            Task<LovePlusAiSpeechAudio> afterSpeechTask, LovePlusAiPanel panel, int generation, CancellationToken token)
        {
            var afterMotion = !string.IsNullOrEmpty(action?.after_motion) ? action.after_motion : "motion_0065";
            if (!PlayAiMotion(afterMotion, force: true, blendMs: 460u))
                PlayAiMotion("motion_0070", force: true, blendMs: 460u);

            var afterFace = !string.IsNullOrEmpty(action?.after_expression) ? action.after_expression : "face_005";
            var afterStrength = aiMood.ScaleTurnFaceStrength(
                LovePlusAiPerformanceCatalog.TryFace(afterFace, out var af) ? af : 5u, false);

            LovePlusAiSpeechAudio afterSpeech = null;
            if (afterSpeechTask != null)
            {
                panel.SetStatus("正在准备语音……");
                afterSpeech = await afterSpeechTask;
                if (!IsCurrentAi(generation) || token.IsCancellationRequested) return;
            }

            var afterText = !string.IsNullOrWhiteSpace(action?.after_text_zh)
                ? action.after_text_zh
                : "换好啦……你觉得这身装扮合适吗？";
            var hold = afterSpeech != null ? double.PositiveInfinity : 2.3;
            if (!SetAiExpression(afterFace, "换装展示", hold, afterStrength, 420f, useAfterglow: true))
                SetAiExpression("face_005", "换装展示", hold, 0.65f, 420f, useAfterglow: true);

            if (!string.IsNullOrEmpty(appliedSummary))
                panel.Append("系统", "（" + appliedSummary + "）");
            panel.Append(LovePlusAiContext.Names[aiGirl],
                "（" + AiExpressionName(aiExpression) + " · " + AiMotionName(aiMotion) + "）" + afterText,
                cleanSubtitleOverride: afterText);
            if (aiConversation?.LastTrace != null)
                aiMemory.AppendAfterText(aiGirl, aiConversation.LastTrace.current, afterText);

            if (afterSpeech != null)
                await PlaySynchronizedAiSpeechAsync(afterSpeech, action?.after_text_ja, panel, generation, token,
                    allowSecondaryBeat: false, preferredSecondaryMotion: null);
        }

        private async Task DelaySecondsCancelableAsync(float seconds, int generation, CancellationToken token)
        {
            var until = Time.realtimeSinceStartupAsDouble + seconds;
            while (IsCurrentAi(generation) && Time.realtimeSinceStartupAsDouble < until)
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            token.ThrowIfCancellationRequested();
        }

        private bool VideoMotionAllowed(string motion) =>
            motion == "idle" || videoMotions?.Available != true ||
            LovePlusAiPerformanceCatalog.TryMotion(motion, out var id) &&
            videoMotions.Allows(id, scenarioFashionSession.MotionVariantFor(aiGirl), null);

        private void CancelAiTurn()
        {
            videoNextMotion = null;
            var retired = aiTurn; aiTurn = null; retired?.Cancel();
            CancelAiTtsPreviewRequest();
            aiVoiceTranscribeCts?.Cancel();
            if (aiVoiceInput?.IsRecording == true) aiVoiceInput.StopAndClassify();
            aiConversation?.Cancel(); aiAudio?.Stop();
            aiPanel?.SetBusy(false);
            if (aiReady)
            {
                aiInActivityGazePose = false;
                RestoreCameraEyeGaze();
                if (aiMotionDuration > 0) PlayAiMotion("idle", blendMs: 620u);
                if (aiFace.GetValueOrDefault() != 0) SetAiExpression("neutral", "停止回复", 0, 0.50f, 520f);
                ScheduleNextAiAmbientIdle(Time.realtimeSinceStartupAsDouble);
                aiPanel?.SetStatus("已停止 · 可以继续输入");
            }
        }

        private void OnAiCharacterTouch(LovePlusAiTouchKind kind, byte region)
        {
            if (!aiReady || aiPanel == null || aiPanel.HasModal || aiTransition?.IsRunning == true ||
                scenarioFashionSession == null || scenarioFashionSession.IsAppearanceLoading)
                return;

            var now = Time.realtimeSinceStartupAsDouble;
            var sameGroup = kind == aiLastTouchKind ||
                            ((kind == LovePlusAiTouchKind.HeadTap || kind == LovePlusAiTouchKind.HeadStroke) &&
                             (aiLastTouchKind == LovePlusAiTouchKind.HeadTap || aiLastTouchKind == LovePlusAiTouchKind.HeadStroke));
            aiTouchStreak = now - aiLastTouchAt <= 9.0 && sameGroup ? aiTouchStreak + 1 : 1;
            aiLastTouchKind = kind;
            aiLastTouchAt = now;
            aiInActivityGazePose = false;
            RestoreCameraEyeGaze();
            ScheduleNextAiAmbientIdle(now + 14.0);

            string touchFace;
            string touchMotion;
            string promptLine;
            string visibleLine;
            switch (kind)
            {
                case LovePlusAiTouchKind.HeadStroke:
                    touchFace = "face_045";
                    touchMotion = "motion_0050";
                    promptLine = aiTouchStreak >= 2
                        ? "（动作互动：玩家连续温柔地抚摸了你的头发好几次）"
                        : "（动作互动：玩家温柔地抚摸了你的头发）";
                    visibleLine = aiTouchStreak >= 2
                        ? "（连续温柔地抚摸了她的头发）"
                        : "（轻轻抚摸了她的头）";
                    break;
                case LovePlusAiTouchKind.HeadTap:
                    if (aiTouchStreak >= 2)
                    {
                        touchFace = "face_045";
                        touchMotion = "motion_0050";
                        promptLine = "（动作互动：玩家连续温柔地抚摸了你的头发好几次）";
                        visibleLine = "（又温柔地摸了摸她的头）";
                    }
                    else
                    {
                        touchFace = "face_010";
                        touchMotion = "motion_0046";
                        promptLine = "（动作互动：玩家轻轻摸了摸你的头）";
                        visibleLine = "（轻轻摸了摸她的头）";
                    }
                    break;
                case LovePlusAiTouchKind.FaceTouch:
                    if (aiTouchStreak >= 3)
                    {
                        touchFace = "face_039";
                        touchMotion = "motion_0702";
                        promptLine = "（动作互动：玩家连续戳了你的脸颊好几次，别老戳我脸啦）";
                        visibleLine = "（又戳了戳她的脸颊）";
                    }
                    else if (aiTouchStreak == 2)
                    {
                        touchFace = "face_028";
                        touchMotion = "motion_0594";
                        promptLine = "（动作互动：玩家又轻轻捏了捏你的脸颊）";
                        visibleLine = "（轻轻捏了捏她的脸颊）";
                    }
                    else
                    {
                        touchFace = "face_012";
                        touchMotion = "motion_0594";
                        promptLine = "（动作互动：玩家轻轻碰了碰你的脸颊）";
                        visibleLine = "（轻轻碰了碰她的脸颊）";
                    }
                    break;
                case LovePlusAiTouchKind.HandTouch:
                    touchFace = "face_010";
                    touchMotion = "motion_0065";
                    promptLine = "（动作互动：玩家轻轻牵起了你的手）";
                    visibleLine = "（轻轻牵了牵她的手）";
                    break;
                default:
                    touchFace = "face_005";
                    touchMotion = "motion_0048";
                    promptLine = "（动作互动：玩家轻轻拍了拍你的肩膀打招呼）";
                    visibleLine = "（轻轻拍了拍她的肩膀）";
                    break;
            }

            aiDiagnostics?.Add("触屏互动", new { kind = kind.ToString(), region, streak = aiTouchStreak });

            if (aiPanel.Busy || aiAudio?.IsPlaying == true)
            {
                SetAiExpression(touchFace, "触屏即时反馈", 1.8, 0.78f, 320f, useAfterglow: true);
                return;
            }

            SetAiExpression(touchFace, "触屏即时反馈", 2.4, 0.82f, 320f, useAfterglow: true);
            if (!PlayAiMotion(touchMotion, blendMs: 420u))
                PlayAiMotion("motion_0046", blendMs: 420u);

            if (now < aiNextTouchTurnAllowedAt) return;
            aiNextTouchTurnAllowedAt = now + 2.4;
            _ = SendAiTurnAsync(promptLine, visibleLine, isTouchTurn: true);
        }

        private void TickAiRoutineClock()
        {
            if (!aiReady || aiTimePreset != LovePlusAiTimePreset.RealTime) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (now < aiNextRoutineCheckAt) return;
            aiNextRoutineCheckAt = now + 20.0;
            aiRoutine = LovePlusAiDailyRoutine.Evaluate(aiGirl, LoverLocalNow, aiTimePreset);
            if (aiRoutine.RoomTimeBucket != aiLastRoomTimeBucket && aiPanel?.Busy != true && !backgroundPresentation.IsLoading)
            {
                aiLastRoomTimeBucket = aiRoutine.RoomTimeBucket;
                ApplyAiBackgroundForCurrentScene(aiRoutine.EffectiveClock, aiRoutine.WeatherCode);
                StartOrRefreshAiRoomBgm();
                aiDiagnostics?.Add("房间时段光照更新", new { period = aiRoutine.PeriodLabel, bucket = aiRoutine.RoomTimeBucket, scene = aiSceneId });
            }
        }

        private void TickAiGirlfriend()
        {
            if (aiRoomLink != null && TickVideoBoundary()) return;
            if (callWindow != null) FitCallPreview();
            RefreshAppearanceLoadingHold();
            if (scenarioFashionSession?.IsActive == true) scenarioFashionSession.Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f));
            TickAiAction();
            TickAiFace();
            TickAiAmbientAutonomy();
            TickAiRoutineClock();
            TickAiRoomBgmDucking();
            TickAiFocusTimer();
            TickAiGyroParallax();
            UpdateScenarioViewportLayout(); UpdateActorShadow();
            aiPanel.Tick(CurrentAiEffectiveClock, aiGirl, CurrentAiTopScheduleBadge);
            if (LovePlusNavigationInput.BackPressed)
            {
                if (callWindow != null) { ToggleCallWindow(); return; }
                if (aiPanel.IsImmersionHidden) aiPanel.SetImmersionHidden(false);
                else if (aiPanel.HasModal) { CancelAiTtsPreviewRequest(); aiPanel.CloseModal(); }
                else ExitAiGirlfriend();
            }
        }

        private void ExitAiGirlfriend()
        {
            if (aiRoomLink == null) { StopOriginalScenario(); ShowTitleMenu(); return; }
            StopAiGirlfriend();
            scenarioSessionActive = false;
            activePlayMode = DemoPlayMode.Story;
            scenarioFashionSession?.SetAutomaticMotionReturn(true);
            backgroundPresentation?.SetBackgroundVisible(false);
            ShowLoverHome();
        }

        private void StopAiGirlfriend()
        {
            if (aiPanel == null) return;
            CloseCallWindow();
            videoIncoming = false;
            videoOwner = null;
            ++aiGeneration; aiReady = false; CancelAiTurn();
            StopAiTtsSettingsState();
            StopAiRoomBgm();
            StopAiGyroParallax();
            aiVoiceTranscribeCts?.Cancel(); aiVoiceTranscribeCts = null;
            aiVoiceInput?.Dispose(); aiVoiceInput = null;
            aiFocusEndsAt = 0; aiFocusTotalMinutes = 0;
            aiTouchStreak = 0; aiLastTouchAt = 0; aiInActivityGazePose = false;
            aiSceneId = LovePlusAiSceneCatalog.DefaultSceneId;
            aiConversation?.Dispose(); aiConversation = null;
            aiAudio?.Stop(); if (aiAudio != null) Destroy(aiAudio.gameObject); aiAudio = null;
            aiAppearanceMode?.Dispose(); aiAppearanceMode = null;
            cameraPresentation.SetAiActionFraming(false);
            backgroundPresentation?.SetScriptWeather(4u);
            aiTransition?.Cancel(); aiTransition = null;
            aiPanel.Dispose(); aiPanel = null;
            if (aiOriginalLip != null) aiOriginalLip.enabled = aiOldLipEnabled;
            aiOriginalLip = null; aiSettings = null; aiServices = null; aiSnapshot = null;
            videoNextMotion = null; videoMotions = null;
            aiStandaloneSettings = null; aiRoomLink = null; aiStartupConfigWarning = null;
            aiDiagnostics = null; aiFace = null; aiOriginalOutfit = null; aiOriginalAppearance = null;
            aiClothOverride = null; aiHairOverride = null; aiHairColorOverride = null;
            aiRoutineClothSelector = null; aiRoutine = null; aiLastRoomTimeBucket = -1;
            aiTimePreset = LovePlusAiTimePreset.RealTime;
            aiMemory?.TouchLastVisitTimestamp(aiGirl, DateTime.UtcNow, aiMood.Mood);
            aiMemory = null;
            aiMood.Reset();
            activeScenarioState = null; activeOpeningProfile = persistentSession.Progression.OpeningProfile;
            ConfigureStoryFashionContext();
            RefreshScenarioChromeVisibility();
        }
    }
}
