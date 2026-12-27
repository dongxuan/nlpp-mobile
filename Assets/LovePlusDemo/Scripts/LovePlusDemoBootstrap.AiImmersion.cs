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
        private string aiSceneId = LovePlusAiSceneCatalog.DefaultSceneId;
        private bool aiBgmEnabled = true;
        private uint? aiActiveBgmSelector;
        private float aiSavedUserBgmVolume = 1f;
        private float aiCurrentBgmDuckFactor = 0.55f;
        private bool aiOwnsBgmVolume;

        private bool aiGyroEnabled = true;
        private IDisposable aiGyroHardwareLease;
        private Quaternion? aiGyroRestAttitude;
        private Vector2 aiGyroSmoothedAngles;

        private LovePlusAiVoiceInput aiVoiceInput;
        private CancellationTokenSource aiVoiceTranscribeCts;

        private double aiFocusEndsAt;
        private int aiFocusTotalMinutes;

        private LovePlusAiTouchKind aiLastTouchKind;
        private double aiLastTouchAt;
        private int aiTouchStreak;
        private bool aiInActivityGazePose;

        private LovePlusAiSceneSpot CurrentAiSceneSpot => IsOutdoorVideoCall
            ? LovePlusAiSceneCatalog.VideoOutdoors : LovePlusAiSceneCatalog.FindById(aiSceneId);

        private string CurrentAiTopScheduleBadge
        {
            get
            {
                if (aiFocusEndsAt > 0)
                {
                    var rem = Math.Max(0, (int)Math.Ceiling(aiFocusEndsAt - Time.realtimeSinceStartupAsDouble));
                    return $"专注{rem / 60:D2}:{rem % 60:D2}";
                }
                if (aiSceneId != LovePlusAiSceneCatalog.DefaultSceneId)
                    return CurrentAiSceneSpot.Title;
                return aiRoutine?.ActivityTitle;
            }
        }

        // --- 1. Seasonal Room / Date BGM & Automatic Voice Ducking ---

        private uint ResolveDesiredAiBgmSelector(DateTime clock)
        {
            var season = LovePlusFriendModeHomeRoomResolver.SeasonIndexForMonth(Mathf.Clamp(clock.Month, 1, 12));
            var isNight = LovePlusFriendModeHomeRoomResolver.TimeIndexForSeasonalHour(season, clock.Hour) == 2;
            if (aiSceneId != LovePlusAiSceneCatalog.DefaultSceneId && CurrentAiSceneSpot.IsOutdoor)
                return isNight
                    ? LovePlusLoverHomeBgmResolver.SchoolHolidayNightSelector
                    : LovePlusLoverHomeBgmResolver.SchoolHolidayDaytimeSelector;

            return LovePlusLoverHomeBgmResolver.ResolveSelector(clock);
        }

        private void StartOrRefreshAiRoomBgm()
        {
            if (audioPresentation == null) return;
            if (!aiOwnsBgmVolume)
            {
                aiSavedUserBgmVolume = gameSettings?.BgmVolume ?? 1f;
                aiOwnsBgmVolume = true;
            }
            if (!aiBgmEnabled || aiRoutine == null)
            {
                if (aiActiveBgmSelector.HasValue)
                {
                    try { audioPresentation.Stop(ScenarioAudioBus.BackgroundMusic, new[] { 250u }); } catch { }
                    aiActiveBgmSelector = null;
                }
                return;
            }

            var desired = ResolveDesiredAiBgmSelector(aiRoutine.EffectiveClock);
            if (aiActiveBgmSelector == desired) return;
            aiActiveBgmSelector = desired;
            aiCurrentBgmDuckFactor = 0.52f;
            titlePresentation?.SetMusicVolume(0f);
            try
            {
                audioPresentation.SetUserVolume(ScenarioAudioBus.BackgroundMusic, aiSavedUserBgmVolume * aiCurrentBgmDuckFactor);
                audioPresentation.PlayHomeMusic(desired);
                aiDiagnostics?.Add("背景音乐切换", new { selector = "0x" + desired.ToString("x8"), scene = aiSceneId });
            }
            catch (Exception error)
            {
                aiDiagnostics?.Add("背景音乐跳过", new { reason = error.GetType().Name });
            }
        }

        private void TickAiRoomBgmDucking()
        {
            if (!aiOwnsBgmVolume || audioPresentation == null || !aiBgmEnabled || !aiActiveBgmSelector.HasValue) return;
            var duck = (aiAudio?.IsPlaying == true) || (aiVoiceInput?.IsRecording == true);
            var target = duck ? 0.14f : 0.52f;
            if (Mathf.Abs(aiCurrentBgmDuckFactor - target) < 0.004f) return;
            var speed = duck ? 2.6f : 0.85f;
            aiCurrentBgmDuckFactor = Mathf.MoveTowards(aiCurrentBgmDuckFactor, target, speed * Time.unscaledDeltaTime);
            audioPresentation.SetUserVolume(ScenarioAudioBus.BackgroundMusic, aiSavedUserBgmVolume * aiCurrentBgmDuckFactor);
        }

        private void StopAiRoomBgm()
        {
            if (audioPresentation != null)
            {
                if (aiActiveBgmSelector.HasValue)
                    try { audioPresentation.Stop(ScenarioAudioBus.BackgroundMusic, new[] { 220u }); } catch { }
                if (aiOwnsBgmVolume)
                    try { audioPresentation.SetUserVolume(ScenarioAudioBus.BackgroundMusic, aiSavedUserBgmVolume); } catch { }
            }
            titlePresentation?.SetMusicVolume(gameSettings?.BgmVolume ?? 1f);
            aiActiveBgmSelector = null;
            aiOwnsBgmVolume = false;
        }

        // --- 2. Multi-Location Date Scene Switching & PICA Scene Lighting ---

        private void ApplyAiBackgroundForCurrentScene(DateTime clock, uint weatherCode)
        {
            ConfigureScenarioBackgroundOwner(activeOpeningProfile, false, clock);
            var roomStyle = activeOpeningProfile.RoomStyle;
            backgroundPresentation.ConfigureRoomStyle(roomStyle >= 0 && roomStyle < 3 ? roomStyle : 0);
            backgroundPresentation.SetScriptWeather(weatherCode);

            var spot = CurrentAiSceneSpot;
            var selector = spot.ResolveSelector(aiGirl);
            var applied = false;
            // Daytime/sunset-only locations (e.g. school rooftop 159) fall back gracefully at night.
            foreach (var candidateOption in new[] { 0u, 0x20u, 0x10u })
            {
                try
                {
                    backgroundPresentation.SetBackground(selector, candidateOption);
                    applied = true;
                    break;
                }
                catch (InvalidOperationException)
                {
                    if (selector == 489u) throw;
                }
            }
            if (!applied)
                backgroundPresentation.SetBackground(489u, 0u);
            backgroundPresentation.SetBackgroundVisible(true);
            fullBleedBackdrop.SetActive(false);
        }

        private LovePlusAiWardrobeAction CoordinateOutfitForSceneTravel(LovePlusAiSceneSpot destination, LovePlusAiWardrobeAction modelWardrobe)
        {
            if (destination == null || (modelWardrobe != null && !string.IsNullOrWhiteSpace(modelWardrobe.outfit)))
                return modelWardrobe;
            if (destination.Id == "my_room" || destination.Id == "her_room")
                return modelWardrobe;

            // If she is currently wearing pajamas/nightwear and heading outside or to school, automatically coordinate proper attire.
            var activeSel = aiClothOverride ?? aiRoutineClothSelector ?? aiOriginalOutfit?.Resolution?.Selector;
            var activeOutfit = activeSel.HasValue ? aiWardrobe?.FindOutfit(aiGirl, activeSel.Value) : null;
            var wearingNightwear = activeOutfit?.category == "居家睡衣";
            var goingToSchool = destination.Id == "classroom" || destination.Id == "rooftop";
            var wearingUniform = activeOutfit?.category == "校服";

            string autoOutfit = null;
            if (goingToSchool && !wearingUniform)
                autoOutfit = "校服";
            else if (wearingNightwear)
                autoOutfit = destination.Id == "coast" && CurrentAiEffectiveClock.Month >= 6 && CurrentAiEffectiveClock.Month <= 9
                    ? "夏装"
                    : (destination.SuggestedOutfitHint ?? "日常私服");

            if (autoOutfit == null) return modelWardrobe;
            var next = modelWardrobe ?? new LovePlusAiWardrobeAction();
            next.outfit = autoOutfit;
            return next;
        }

        private async Task PerformAiSceneTravelAsync(string targetSceneId, AiWardrobePlan wardrobePlan, int generation, CancellationToken token)
        {
            var spot = LovePlusAiSceneCatalog.FindById(targetSceneId);
            var changingScene = !string.Equals(spot.Id, aiSceneId, StringComparison.OrdinalIgnoreCase);
            if (!changingScene && !wardrobePlan.HasChanges) return;

            aiPanel?.SetStatus(changingScene ? "正在前往 " + spot.Title + "……" : "正在换装……");
            aiTransition ??= LovePlusScreenTransition.ForCanvas(canvas);
            aiTransition.Cover(.24f);
            try
            {
                while (IsCurrentAi(generation) && !aiTransition.IsCovered)
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Yield();
                }
                token.ThrowIfCancellationRequested();

                if (changingScene)
                {
                    aiSceneId = spot.Id;
                    ApplyAiBackgroundForCurrentScene(CurrentAiEffectiveClock, aiRoutine?.WeatherCode ?? 0u);
                    StartOrRefreshAiRoomBgm();
                }

                string wardrobeSummary = null;
                if (wardrobePlan.HasChanges)
                    wardrobeSummary = await ApplyAiWardrobeCoreAsync(wardrobePlan, generation, token);

                var deadline = Time.realtimeSinceStartupAsDouble + 15.0;
                while (IsCurrentAi(generation) && (backgroundPresentation.IsLoading || !backgroundPresentation.HasPublishedBackground))
                {
                    token.ThrowIfCancellationRequested();
                    if (Time.realtimeSinceStartupAsDouble > deadline) break;
                    await Task.Yield();
                }

                if (IsCurrentAi(generation) && changingScene)
                {
                    var note = string.IsNullOrEmpty(wardrobeSummary)
                        ? "已来到 " + spot.Title
                        : "已来到 " + spot.Title + " · " + wardrobeSummary;
                    aiPanel?.Append("系统", "（" + note + "）");
                    aiDiagnostics?.Add("切换场景", new { scene = spot.Id, title = spot.Title, selector = spot.ResolveSelector(aiGirl) });
                }
            }
            finally
            {
                if (IsCurrentAi(generation)) aiTransition?.Finish(.24f);
            }
        }

        private void ShowAiScenesMenu()
        {
            if (!CanConfigureAi()) return;
            var choices = new List<(string, Action)>();
            foreach (var item in LovePlusAiSceneCatalog.All)
            {
                var spot = item;
                var current = string.Equals(aiSceneId, spot.Id, StringComparison.OrdinalIgnoreCase);
                choices.Add((spot.Title + (current ? " · 当前" : ""), () =>
                {
                    if (!CanConfigureAi() || string.Equals(aiSceneId, spot.Id, StringComparison.OrdinalIgnoreCase)) return;
                    var autoWardrobe = CoordinateOutfitForSceneTravel(spot, null);
                    var plan = ResolveAiWardrobePlan(autoWardrobe);
                    _ = SwitchAiSceneManualAsync(spot, plan);
                }));
            }
            aiPanel.ShowOptions("切换约会与聊天地点", choices, ShowAiConfiguration);
        }

        private async Task SwitchAiSceneManualAsync(LovePlusAiSceneSpot spot, AiWardrobePlan plan)
        {
            var generation = ++aiGeneration;
            aiReady = false; aiPanel.SetReady(false);
            try
            {
                await PerformAiSceneTravelAsync(spot.Id, plan, generation, CancellationToken.None);
                if (!IsCurrentAi(generation)) return;
                PlayAiMotion("motion_0070", force: true, blendMs: 460u);
                SetAiExpression("face_001", "切换地点", 2.4, 0.72f, 380f, useAfterglow: true);
                aiPanel.SetStatus(AiReadyStatus);
            }
            finally
            {
                if (IsCurrentAi(generation)) { aiReady = true; aiPanel.SetReady(true); }
            }
        }

        // --- 3. Focus Companion Timer (Pomodoro) ---

        private void StartAiFocusTimer(int minutes, bool silentAnnouncement = false)
        {
            minutes = Mathf.Clamp(minutes, 1, 180);
            aiFocusTotalMinutes = minutes;
            aiFocusEndsAt = Time.realtimeSinceStartupAsDouble + minutes * 60.0;
            aiDiagnostics?.Add("开启专注陪伴", new { minutes });
            if (!silentAnnouncement)
                aiPanel?.Append("系统", "（已开启 " + minutes + " 分钟专注陪伴计时）");
        }

        private void CancelAiFocusTimer()
        {
            if (aiFocusEndsAt <= 0) return;
            aiFocusEndsAt = 0;
            aiFocusTotalMinutes = 0;
            aiPanel?.Append("系统", "（已结束专注陪伴计时）");
        }

        private void TickAiFocusTimer()
        {
            if (!aiReady || aiFocusEndsAt <= 0 || aiPanel == null || aiPanel.Busy) return;
            if (Time.realtimeSinceStartupAsDouble < aiFocusEndsAt) return;
            var finishedMins = Math.Max(1, aiFocusTotalMinutes);
            aiFocusEndsAt = 0;
            aiFocusTotalMinutes = 0;
            if (aiPanel.IsImmersionHidden) aiPanel.SetImmersionHidden(false);
            _ = SendAiTurnAsync(
                "（动作互动：玩家刚才设定的 " + finishedMins + " 分钟专注陪伴计时已经到点完成啦，请温柔夸奖他刚才的专注，提醒他站起来活动一下肩膀、喝口水休息眼睛）",
                "（专注陪伴 " + finishedMins + " 分钟已完成）",
                isTouchTurn: true);
        }

        private void ShowAiFocusMenu()
        {
            if (!CanConfigureAi()) return;
            var options = new List<(string, Action)>
            {
                ("15 分钟轻度专注陪伴", () => StartFocusWithGreeting(15)),
                ("25 分钟番茄钟专注陪伴", () => StartFocusWithGreeting(25)),
                ("45 分钟深度专注陪伴", () => StartFocusWithGreeting(45)),
                ("进入纯观赏沉浸界面（轻触空白处恢复）", () => aiPanel?.SetImmersionHidden(true))
            };
            if (aiFocusEndsAt > 0)
                options.Insert(0, ("结束当前专注计时（" + CurrentAiTopScheduleBadge + "）", CancelAiFocusTimer));
            aiPanel.ShowOptions("专注陪伴与桌面时钟", options, ShowAiRoutineAndMemoryMenu);
        }

        private void StartFocusWithGreeting(int minutes)
        {
            if (!CanConfigureAi()) return;
            StartAiFocusTimer(minutes);
            SetAiExpression("face_005", "专注陪伴开始", 2.5, 0.65f, 400f);
            PlayAiMotion("motion_0700", blendMs: 480u);
            var line = aiGirl switch
            {
                0 => "好的，接下来的 " + minutes + " 分钟我就在旁边安安静静陪你学习工作，加油哦！",
                1 => "行吧，这 " + minutes + " 分钟我就在这儿看书陪你，不许偷懒哦。",
                _ => "好呀～这 " + minutes + " 分钟我会安静陪着你的，到时间了我再叫你休息。"
            };
            aiPanel.Append(LovePlusAiContext.Names[aiGirl], line, cleanSubtitleOverride: line);
        }

        // --- 4. Isolated Phone Gyroscope 3D Parallax & Eye Tracking ---

        private void StartAiGyroParallax()
        {
            StopAiGyroParallax();
            if (!aiGyroEnabled || !SystemInfo.supportsGyroscope) return;
            aiGyroHardwareLease = UnityScenarioGyroInputSource.AcquireHardware();
            aiGyroRestAttitude = null;
            aiGyroSmoothedAngles = Vector2.zero;
        }

        private void TickAiGyroParallax()
        {
            if (cameraPresentation == null) return;
            if (!aiReady || !aiGyroEnabled || !SystemInfo.supportsGyroscope || !Input.gyro.enabled ||
                aiTransition?.IsRunning == true)
            {
                cameraPresentation.SetAiGyroParallax(false);
                return;
            }

            var raw = Input.gyro.attitude;
            var sq = Quaternion.Dot(raw, raw);
            if (!(sq > 0f) || float.IsInfinity(sq)) return;
            var attitude = new Quaternion(raw.x, raw.y, -raw.z, -raw.w).normalized;
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            if (!aiGyroRestAttitude.HasValue)
            {
                aiGyroRestAttitude = attitude;
                return;
            }

            // Softly re-center rest baseline so posture changes never pin the camera off-center.
            aiGyroRestAttitude = Quaternion.Slerp(aiGyroRestAttitude.Value, attitude, dt * 0.42f);
            var rel = Quaternion.Inverse(aiGyroRestAttitude.Value) * attitude;
            var euler = rel.eulerAngles;
            var pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            var yaw = euler.y > 180f ? euler.y - 360f : euler.y;

            var targetAngles = new Vector2(
                Mathf.Clamp(-yaw * 0.32f, -4.0f, 4.0f),
                Mathf.Clamp(pitch * 0.25f, -2.5f, 2.5f));
            aiGyroSmoothedAngles = Vector2.Lerp(aiGyroSmoothedAngles, targetAngles, 1f - Mathf.Exp(-9f * dt));
            cameraPresentation.SetAiGyroParallax(true, aiGyroSmoothedAngles);
        }

        private void StopAiGyroParallax()
        {
            cameraPresentation?.SetAiGyroParallax(false);
            aiGyroHardwareLease?.Dispose();
            aiGyroHardwareLease = null;
            aiGyroRestAttitude = null;
            aiGyroSmoothedAngles = Vector2.zero;
        }

        // --- 5. Pipelined Sentence-Level First-Clause TTS (Max 2 In-Flight Requests) ---

        private const int MaxInFlightAiTtsRequests = 2;

        private Task<LovePlusAiSpeechAudio>[] StartPipelinedAiSpeechSynthesis(
            IReadOnlyList<string> chunks,
            string fullTextJa,
            SemaphoreSlim gate,
            CancellationToken token)
        {
            if (chunks == null || chunks.Count == 0) return Array.Empty<Task<LovePlusAiSpeechAudio>>();
            if (chunks.Count > 1 && !string.IsNullOrEmpty(fullTextJa))
            {
                using var sha = System.Security.Cryptography.SHA256.Create();
                var fullHash = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(fullTextJa)))
                    .Replace("-", "").ToLowerInvariant();
                aiDiagnostics?.Add("分句流水线语音合成", new { chunks = chunks.Count, max_inflight = MaxInFlightAiTtsRequests, text_sha256 = fullHash });
            }
            var tasks = new Task<LovePlusAiSpeechAudio>[chunks.Count];
            // Launch first sentence as primary, and pipeline subsequent sentences with at most 2 in-flight requests.
            tasks[0] = SynthesizeGatedAsync(aiGirl, chunks[0], gate, required: true, token);
            for (var i = 1; i < chunks.Count; i++)
                tasks[i] = SynthesizeGatedAsync(aiGirl, chunks[i], gate, required: false, token);
            return tasks;
        }

        private async Task<LovePlusAiSpeechAudio> SynthesizeGatedAsync(
            int girl,
            string textJa,
            SemaphoreSlim gate,
            bool required,
            CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                return required
                    ? await aiServices.SynthesizeAsync(girl, textJa, token)
                    : await TrySynthesizeOptionalAsync(girl, textJa, token);
            }
            finally
            {
                gate.Release();
            }
        }

        private async Task PlayPipelinedAiSpeechAsync(
            IReadOnlyList<string> chunks,
            LovePlusAiSpeechAudio firstClip,
            Task<LovePlusAiSpeechAudio>[] allTasks,
            LovePlusAiPanel panel,
            int generation,
            CancellationToken token,
            bool allowSecondaryBeat,
            string preferredSecondaryMotion)
        {
            var secondaryFired = !allowSecondaryBeat;
            for (var i = 0; i < chunks.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var clip = i == 0 ? firstClip : (i < allTasks.Length ? await allTasks[i] : null);
                if (!IsCurrentAi(generation)) return;
                if (clip == null) continue;

                // Fire secondary gesture naturally right at the 2nd sentence transition if available!
                if (i == 1 && !secondaryFired && aiMotion == "idle")
                {
                    secondaryFired = true;
                    var beat = ChooseSecondarySpeechBeat(preferredSecondaryMotion);
                    if (beat != null && PlayAiMotion(beat, blendMs: 520u))
                        aiMood.RecordMotion(beat);
                }

                await PlaySynchronizedAiSpeechAsync(
                    clip,
                    chunks[i],
                    panel,
                    generation,
                    token,
                    allowSecondaryBeat: !secondaryFired && chunks.Count == 1,
                    preferredSecondaryMotion: preferredSecondaryMotion);
                if (!IsCurrentAi(generation)) return;
            }
        }

        // --- 6. Push-to-Talk Voice Input & 3DS Microphone Blow Interaction ---

        private void OnAiVoiceHoldStart()
        {
            if (!aiReady || aiPanel == null || aiPanel.Busy) return;
            OnAiUserAttentionEngaged();
            aiVoiceInput ??= new LovePlusAiVoiceInput();
            if (aiVoiceInput.TryStartRecording(out var msg))
            {
                SetAiExpression("face_040", "聆听语音", 0, 0.45f, 320f);
                aiPanel.SetStatus(msg);
                aiDiagnostics?.Add("开始按住说话", new { girl = aiGirl });
            }
            else if (!string.IsNullOrEmpty(msg))
            {
                aiPanel.SetStatus(msg);
            }
        }

        private async void OnAiVoiceHoldRelease()
        {
            if (aiVoiceInput == null || !aiVoiceInput.IsRecording) return;
            var capture = aiVoiceInput.StopAndClassify();
            if (!aiReady || aiPanel == null || aiPanel.Busy) return;

            if (capture.Kind == LovePlusAiVoiceCaptureOutcomeKind.TooShort ||
                capture.Kind == LovePlusAiVoiceCaptureOutcomeKind.Unavailable ||
                capture.Kind == LovePlusAiVoiceCaptureOutcomeKind.None)
            {
                SetAiExpression("neutral", "结束聆听", 0, 0.50f, 380f);
                aiPanel.SetStatus(!string.IsNullOrEmpty(capture.Message) ? capture.Message : AiReadyStatus);
                return;
            }

            if (capture.Kind == LovePlusAiVoiceCaptureOutcomeKind.BlowDetected)
            {
                if (aiRoomLink != null) { aiPanel.SetStatus("没有听清，请再说一次"); return; }
                aiDiagnostics?.Add("麦克风吹气触发", new { duration = Math.Round(capture.DurationSeconds, 2) });
                SetAiExpression("face_039", "吹气害羞", 2.6, 0.92f, 240f, useAfterglow: true);
                if (!PlayAiMotion("motion_0594", blendMs: 360u))
                    PlayAiMotion("motion_0046", blendMs: 360u);
                await SendAiTurnAsync(
                    "（动作互动：玩家凑近麦克风对着你的耳边轻轻吹了一口气）",
                    "（对着她耳边轻轻吹了一口气）",
                    isTouchTurn: true);
                return;
            }

            // Speech recorded -> transcribe and dispatch turn.
            aiVoiceTranscribeCts?.Cancel();
            var cts = aiVoiceTranscribeCts = new CancellationTokenSource();
            var generation = aiGeneration;
            aiPanel.SetBusy(true);
            aiPanel.SetStatus("正在识别你的语音……");
            try
            {
                var recognized = await LovePlusAiVoiceInput.TranscribeAsync(
                    aiSettings, capture.Samples, capture.SampleRate, aiDiagnostics, cts.Token);
                if (!IsCurrentAi(generation) || !ReferenceEquals(aiVoiceTranscribeCts, cts)) return;
                aiPanel.SetBusy(false);
                if (string.IsNullOrWhiteSpace(recognized))
                {
                    SetAiExpression("face_040", "未听清语音", 1.8, 0.55f, 360f);
                    aiPanel.SetStatus("没有听清楚，请再按住说一次或对着麦克风吹气试试");
                    return;
                }
                await SendAiTurnAsync(recognized, "🎤 " + recognized, isTouchTurn: false);
            }
            catch (OperationCanceledException)
            {
                if (IsCurrentAi(generation) && ReferenceEquals(aiVoiceTranscribeCts, cts))
                    aiPanel.SetBusy(false);
            }
            catch (Exception error)
            {
                if (IsCurrentAi(generation) && ReferenceEquals(aiVoiceTranscribeCts, cts))
                {
                    aiPanel.SetBusy(false);
                    SetAiExpression("neutral", "语音识别中断", 0, 0.50f, 400f);
                    aiPanel.SetStatus(error is LovePlusAiServiceException ? error.Message : "语音识别未完成，可改用文字输入");
                }
            }
            finally
            {
                if (ReferenceEquals(aiVoiceTranscribeCts, cts)) aiVoiceTranscribeCts = null;
                cts.Dispose();
            }
        }

        // --- 7. L+ Activity Posture Engagement & Empty-Area Immersion Wakeup ---

        private void OnAiBackgroundTap()
        {
            if (aiPanel == null) return;
            if (aiPanel.IsImmersionHidden)
            {
                aiPanel.SetImmersionHidden(false);
                OnAiUserAttentionEngaged();
            }
        }

        private void OnAiUserAttentionEngaged()
        {
            if (!aiReady || scenarioFashionSession == null) return;
            if (aiInActivityGazePose)
            {
                aiInActivityGazePose = false;
                RestoreCameraEyeGaze();
                if (aiMotion == "idle" && (aiFace == null || aiFace == 0))
                    SetAiExpression("face_005", "抬头注视玩家", 1.8, 0.52f, 320f);
            }
            else
            {
                RestoreCameraEyeGaze();
            }
        }

        private uint[] GetAiActivityAmbientSelectors()
        {
            if (aiFocusEndsAt > 0)
                return new uint[] { 519, 23, 48 };
            if (aiRoutine != null && aiSceneId == LovePlusAiSceneCatalog.DefaultSceneId)
            {
                if (aiRoutine.ActivityId == 16) // 温习功课
                    return new uint[] { 519, 23, 1083 };
                if (aiRoutine.ActivityId == 1 || aiRoutine.ActivityId == 19 || aiRoutine.ActivityId == 20 || aiRoutine.ActivityId == 26)
                    return new uint[] { 700, 46, 23 };
            }
            return LovePlusAiPerformanceCatalog.GetAmbientIdleSelectors(aiMood.Mood);
        }
    }
}
