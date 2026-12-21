using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private static readonly string[] AiTtsAuditionLinesJa =
        {
            "おかえりなさい。今日も一緒にゆっくり話そうね。",
            "おかえり。べ、別に待ってたわけじゃないんだからね。",
            "おかえり。今日はどうだった？少し休んでね。"
        };

        private bool aiTtsDraftInitialized;
        private bool aiTtsDraftEnabled;
        private string aiTtsDraftEndpoint = string.Empty;
        private string aiTtsDraftModel = LovePlusOpenAiSpeech.DefaultModel;
        private string aiTtsDraftTypedKey = string.Empty;
        private bool aiTtsDraftClearKey;
        private int aiTtsDraftGirl;
        private readonly string[] aiTtsDraftReferenceIds = { string.Empty, string.Empty, string.Empty };
        private Dictionary<string, List<LovePlusTtsReferenceEntry>> aiTtsCachedReferences;
        private string aiTtsLastFeedback = "填写 HTTPS 语音服务地址与密钥后，可测试连接、切换参考音色并直接试听。";
        private CancellationTokenSource aiTtsPreviewCts;
        private bool aiTtsBusy;

        private string AiTtsMenuBadge
        {
            get
            {
                if (aiSettings?.speech?.enabled != true) return "未启用";
                return aiSettings.speech.protocol == "openai-speech" ? "日语三角色" : aiSettings.speech.protocol;
            }
        }

        private void ResetAiTtsDraftFromSettings()
        {
            var sp = aiSettings?.speech;
            var isOpenAiSpeech = string.Equals(sp?.protocol, "openai-speech", StringComparison.Ordinal);
            aiTtsDraftEnabled = sp != null && sp.enabled;
            aiTtsDraftEndpoint = isOpenAiSpeech && !string.IsNullOrWhiteSpace(sp.endpoint) ? sp.endpoint : string.Empty;
            aiTtsDraftModel = isOpenAiSpeech && !string.IsNullOrWhiteSpace(sp.model)
                ? sp.model
                : LovePlusOpenAiSpeech.DefaultModel;
            aiTtsDraftTypedKey = string.Empty;
            aiTtsDraftClearKey = false;
            aiTtsDraftGirl = Mathf.Clamp(aiGirl, 0, 2);
            for (var i = 0; i < 3; i++)
            {
                aiTtsDraftReferenceIds[i] = isOpenAiSpeech && sp?.reference_ids != null && i < sp.reference_ids.Length
                    ? (sp.reference_ids[i]?.Trim() ?? string.Empty)
                    : string.Empty;
            }
            aiTtsLastFeedback = HasSavedOpenAiSpeechKeyForEndpoint(aiTtsDraftEndpoint)
                ? "已读取本地语音配置（已存密钥受保护隐藏，留空不覆盖）。可测试连接或试听。"
                : "填写 HTTPS 语音地址与密钥（不含 Bearer），可测试连接、试听并保存。";
            aiTtsDraftInitialized = true;
        }

        private void CancelAiTtsPreviewRequest()
        {
            var old = aiTtsPreviewCts;
            aiTtsPreviewCts = null;
            old?.Cancel();
            aiTtsBusy = false;
        }

        private void StopAiTtsSettingsState()
        {
            CancelAiTtsPreviewRequest();
            aiTtsDraftInitialized = false;
            aiTtsDraftTypedKey = string.Empty;
            aiTtsDraftClearKey = false;
            aiTtsCachedReferences = null;
        }

        private bool HasSavedOpenAiSpeechKeyForEndpoint(string candidateEndpoint)
        {
            if (aiTtsDraftClearKey) return false;
            var sp = aiSettings?.speech;
            if (sp == null || !string.Equals(sp.protocol, "openai-speech", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(sp.api_key) || string.IsNullOrWhiteSpace(sp.endpoint))
                return false;
            if (string.IsNullOrWhiteSpace(candidateEndpoint))
                return true;
            try
            {
                var a = new Uri(sp.endpoint.Trim());
                var b = new Uri(LovePlusOpenAiSpeech.NormalizeEndpoint(candidateEndpoint));
                return string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(a.Authority, b.Authority, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private string ResolveDraftEffectiveApiKey(string normalizedEndpoint)
        {
            var typed = LovePlusOpenAiSpeech.NormalizeApiKey(aiTtsDraftTypedKey);
            if (!string.IsNullOrEmpty(typed)) return typed;
            if (HasSavedOpenAiSpeechKeyForEndpoint(normalizedEndpoint))
                return LovePlusOpenAiSpeech.NormalizeApiKey(aiSettings.speech.api_key);
            return string.Empty;
        }

        private void OpenAiTtsSettingsFromMenu()
        {
            if (!CanConfigureAi()) return;
            ResetAiTtsDraftFromSettings();
            ShowAiTtsSettingsModal();
        }

        private void ShowAiTtsSettingsModal()
        {
            if (aiPanel == null) return;
            if (!aiTtsDraftInitialized) ResetAiTtsDraftFromSettings();

            var frame = aiPanel.OpenCustomModal("语音服务设置（三角色日语 TTS）", 386f);
            var font = aiPanel.Font;

            // Row 1 (y = +142): Enable switch + Clear key button
            LovePlusTexturedButton enableBtn = null;
            LovePlusTexturedButton clearKeyBtn = null;
            InputField endpointField = null;
            InputField modelField = null;
            InputField keyField = null;
            Text keyPlaceholder = null;
            var girlBtns = new LovePlusTexturedButton[3];
            LovePlusTexturedButton refBtn = null;
            Text feedbackText = null;
            LovePlusTexturedButton testBtn = null;
            LovePlusTexturedButton auditionBtn = null;
            LovePlusTexturedButton saveBtn = null;

            void CaptureFieldValues()
            {
                if (endpointField != null) aiTtsDraftEndpoint = endpointField.text.Trim();
                if (modelField != null) aiTtsDraftModel = modelField.text.Trim();
                if (keyField != null && !string.IsNullOrWhiteSpace(keyField.text))
                {
                    aiTtsDraftTypedKey = keyField.text.Trim();
                    aiTtsDraftClearKey = false;
                }
            }

            string FormatCurrentReferenceButtonLabel()
            {
                var refId = aiTtsDraftReferenceIds[aiTtsDraftGirl];
                if (string.IsNullOrWhiteSpace(refId))
                    return "参考音色：默认（按角色自动选取）";
                var voice = LovePlusOpenAiSpeech.DefaultVoiceIds[aiTtsDraftGirl];
                if (aiTtsCachedReferences != null && aiTtsCachedReferences.TryGetValue(voice, out var list))
                {
                    var hit = list.FirstOrDefault(r => string.Equals(r.Id, refId, StringComparison.Ordinal));
                    if (hit != null)
                        return "参考音色：#" + hit.Id + "（" + hit.Seconds.ToString("F1") + "s）" + ShortMenuValue(hit.Text, 6);
                }
                return "参考音色：#" + refId;
            }

            void RefreshUiState()
            {
                if (enableBtn != null)
                    enableBtn.Label.text = aiTtsDraftEnabled ? "语音合成：已启用" : "语音合成：已关闭";
                var hasStored = HasSavedOpenAiSpeechKeyForEndpoint(endpointField != null ? endpointField.text : aiTtsDraftEndpoint);
                if (keyPlaceholder != null)
                {
                    keyPlaceholder.text = aiTtsDraftClearKey
                        ? "已清除旧密钥，请粘贴新密钥"
                        : hasStored
                            ? "已保存密钥（留空保持不变）"
                            : "粘贴语音 API 密钥（不含 Bearer）";
                }
                if (clearKeyBtn != null)
                    clearKeyBtn.interactable = !aiTtsBusy && (hasStored || !string.IsNullOrEmpty(aiTtsDraftTypedKey));
                for (var g = 0; g < 3; g++)
                {
                    if (girlBtns[g] == null) continue;
                    var shortGirl = new[] { "爱花", "凛子", "宁宁" }[g];
                    girlBtns[g].Label.text = g == aiTtsDraftGirl
                        ? "● " + shortGirl + " (当前)"
                        : shortGirl + " " + LovePlusOpenAiSpeech.DefaultVoiceIds[g];
                    girlBtns[g].interactable = true;
                }
                if (refBtn != null)
                {
                    refBtn.Label.text = FormatCurrentReferenceButtonLabel();
                    refBtn.interactable = !aiTtsBusy;
                }
                if (feedbackText != null)
                    feedbackText.text = aiTtsLastFeedback;
                if (testBtn != null) testBtn.interactable = !aiTtsBusy;
                if (auditionBtn != null) auditionBtn.interactable = !aiTtsBusy;
                if (saveBtn != null) saveBtn.interactable = !aiTtsBusy;
                if (endpointField != null) endpointField.interactable = !aiTtsBusy;
                if (modelField != null) modelField.interactable = !aiTtsBusy;
                if (keyField != null) keyField.interactable = !aiTtsBusy;
            }

            enableBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Toggle",
                aiTtsDraftEnabled ? "语音合成：已启用" : "语音合成：已关闭",
                new Vector2(-43, 141), new Vector2(138, 24), () =>
                {
                    if (aiTtsBusy) return;
                    CaptureFieldValues();
                    aiTtsDraftEnabled = !aiTtsDraftEnabled;
                    RefreshUiState();
                }, fontSize: 10);

            clearKeyBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Clear Key", "清除密钥",
                new Vector2(73, 141), new Vector2(82, 24), () =>
                {
                    if (aiTtsBusy) return;
                    aiTtsDraftTypedKey = string.Empty;
                    aiTtsDraftClearKey = true;
                    if (keyField != null) keyField.text = string.Empty;
                    aiTtsLastFeedback = "已标记清除密钥；请粘贴新密钥或关闭语音后保存。";
                    RefreshUiState();
                }, fontSize: 10);

            // Row 2..4: Endpoint, Model, Password API Key
            endpointField = CreateTtsFormInputRow(frame, font, "地址", "AI TTS Endpoint", 112f,
                aiTtsDraftEndpoint, "https://域名 或 http://局域网IP:9880", password: false, maxChars: 220, out _);
            endpointField.onEndEdit.AddListener(_ =>
            {
                CaptureFieldValues();
                if (!string.IsNullOrWhiteSpace(aiTtsDraftEndpoint))
                {
                    try
                    {
                        var norm = LovePlusOpenAiSpeech.NormalizeEndpoint(aiTtsDraftEndpoint);
                        aiTtsDraftEndpoint = norm;
                        endpointField.text = norm;
                    }
                    catch { }
                }
                RefreshUiState();
            });

            modelField = CreateTtsFormInputRow(frame, font, "模型", "AI TTS Model", 83f,
                string.IsNullOrWhiteSpace(aiTtsDraftModel) ? LovePlusOpenAiSpeech.DefaultModel : aiTtsDraftModel,
                LovePlusOpenAiSpeech.DefaultModel, password: false, maxChars: 96, out _);

            keyField = CreateTtsFormInputRow(frame, font, "密钥", "AI TTS Key", 54f,
                aiTtsDraftTypedKey, "粘贴语音 API 密钥（不含 Bearer）", password: true, maxChars: 256, out keyPlaceholder);
            keyField.onValueChanged.AddListener(val =>
            {
                if (!string.IsNullOrWhiteSpace(val)) aiTtsDraftClearKey = false;
            });

            // Row 5 (y = +23): 3 Heroine Voice Selector Tabs
            for (var i = 0; i < 3; i++)
            {
                var idx = i;
                girlBtns[i] = LovePlusTexturedButton.Create(frame, font, "AI TTS Girl " + idx, "",
                    new Vector2(-76f + idx * 76f, 23f), new Vector2(72, 23), () =>
                    {
                        if (aiTtsDraftGirl == idx) return;
                        CaptureFieldValues();
                        CancelAiTtsPreviewRequest();
                        aiAudio?.Stop();
                        aiTtsDraftGirl = idx;
                        // Ensure cached reference validation cleans any invalid ID when switching heroine.
                        SanitizeDraftReferenceForGirl(idx);
                        RefreshUiState();
                    }, fontSize: 9);
            }

            // Row 6 (y = -5): Reference Audio Selector Button
            refBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Reference", "",
                new Vector2(0, -5f), new Vector2(224, 23), () =>
                {
                    if (aiTtsBusy) return;
                    CaptureFieldValues();
                    _ = OpenAiTtsReferencePickerAsync(RefreshUiState);
                }, fontSize: 10);

            // Status / Diagnostic Box (y = -49)
            var statusCard = new GameObject("AI TTS Status Box", typeof(RectTransform), typeof(LovePlusRoundedRectGraphic))
                .GetComponent<RectTransform>();
            statusCard.SetParent(frame, false);
            statusCard.anchoredPosition = new Vector2(0, -49f);
            statusCard.sizeDelta = new Vector2(224, 52);
            var cardGraphic = statusCard.GetComponent<LovePlusRoundedRectGraphic>();
            cardGraphic.ConfigureBorder(4, 1, new Color32(169, 213, 214, 220));
            cardGraphic.color = new Color(1f, 1f, 1f, 0.88f);
            feedbackText = CreateTtsModalLabel(statusCard, font, "AI TTS Feedback", 9, TextAnchor.MiddleLeft);
            feedbackText.rectTransform.anchorMin = Vector2.zero;
            feedbackText.rectTransform.anchorMax = Vector2.one;
            feedbackText.rectTransform.offsetMin = new Vector2(7, 4);
            feedbackText.rectTransform.offsetMax = new Vector2(-7, -4);
            feedbackText.lineSpacing = 1.08f;

            // Row 7 (y = -97): Test Connection & Audition Voice
            testBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Test", "测试连接",
                new Vector2(-58, -97f), new Vector2(108, 25), () =>
                {
                    if (aiTtsBusy) return;
                    CaptureFieldValues();
                    _ = RunAiTtsConnectionTestAsync(endpointField, RefreshUiState);
                }, fontSize: 11);

            auditionBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Audition", "试听语音",
                new Vector2(58, -97f), new Vector2(108, 25), () =>
                {
                    if (aiTtsBusy) return;
                    CaptureFieldValues();
                    _ = RunAiTtsAuditionAsync(endpointField, RefreshUiState);
                }, fontSize: 11);

            // Row 8 (y = -130): Save & Apply
            saveBtn = LovePlusTexturedButton.Create(frame, font, "AI TTS Save", "保存并生效",
                new Vector2(0, -130f), new Vector2(224, 26), () =>
                {
                    if (aiTtsBusy) return;
                    CaptureFieldValues();
                    if (string.IsNullOrWhiteSpace(aiTtsDraftEndpoint) && !aiTtsDraftEnabled)
                    {
                        SaveAiTtsDraftToDisk(RefreshUiState);
                        return;
                    }
                    // Auto-enable when user explicitly fills endpoint & key and taps Save!
                    if (!aiTtsDraftEnabled && !string.IsNullOrWhiteSpace(aiTtsDraftEndpoint) &&
                        !string.IsNullOrWhiteSpace(aiTtsDraftTypedKey))
                    {
                        aiTtsDraftEnabled = true;
                    }
                    SaveAiTtsDraftToDisk(RefreshUiState);
                }, fontSize: 11);

            // Row 9 (y = -163): Return
            LovePlusTexturedButton.Create(frame, font, "AI Modal Close", "返回",
                new Vector2(0, -163f), new Vector2(96, 24), () =>
                {
                    CaptureFieldValues();
                    CancelAiTtsPreviewRequest();
                    aiPanel.CloseModal();
                    ShowAiConfiguration();
                }, fontSize: 11);

            RefreshUiState();
        }

        private void SanitizeDraftReferenceForGirl(int girl)
        {
            if (girl < 0 || girl > 2 || aiTtsCachedReferences == null) return;
            var currentRef = aiTtsDraftReferenceIds[girl];
            if (string.IsNullOrEmpty(currentRef)) return;
            var voice = LovePlusOpenAiSpeech.DefaultVoiceIds[girl];
            if (aiTtsCachedReferences.TryGetValue(voice, out var list) &&
                !list.Any(r => string.Equals(r.Id, currentRef, StringComparison.Ordinal)))
            {
                aiTtsDraftReferenceIds[girl] = string.Empty;
            }
        }

        private void RegisterDraftKeyRedaction(string cleanKey)
        {
            if (string.IsNullOrEmpty(cleanKey)) return;
            aiDiagnostics = new LovePlusAiDiagnostics(
                aiSettings?.chat?.api_key,
                aiSettings?.speech?.api_key,
                cleanKey,
                aiSettings?.speech?.secret_id,
                aiSettings?.speech?.secret_key,
                aiSettings?.speech?.session_token);
        }

        private async Task RunAiTtsConnectionTestAsync(InputField endpointField, Action refreshUi)
        {
            string endpoint;
            try
            {
                if (string.IsNullOrWhiteSpace(aiTtsDraftEndpoint))
                    throw new LovePlusAiServiceException("请先填写语音服务的 HTTPS 地址。");
                endpoint = LovePlusOpenAiSpeech.NormalizeEndpoint(aiTtsDraftEndpoint);
                aiTtsDraftEndpoint = endpoint;
                if (endpointField != null) endpointField.text = endpoint;
            }
            catch (Exception e)
            {
                aiTtsLastFeedback = e.Message;
                refreshUi?.Invoke();
                return;
            }

            var key = string.Empty;
            try { key = ResolveDraftEffectiveApiKey(endpoint); }
            catch (Exception e) { aiTtsLastFeedback = e.Message; refreshUi?.Invoke(); return; }
            RegisterDraftKeyRedaction(key);

            CancelAiTtsPreviewRequest();
            var cts = aiTtsPreviewCts = new CancellationTokenSource();
            aiTtsBusy = true;
            aiTtsLastFeedback = "正在检测 /health 服务连通性……";
            refreshUi?.Invoke();

            try
            {
                var health = await LovePlusOpenAiSpeech.CheckHealthAsync(endpoint, cts.Token);
                if (!ReferenceEquals(aiTtsPreviewCts, cts)) return;
                if (!health.IsReady)
                {
                    aiTtsLastFeedback = "网关已响应，但状态为 " + (string.IsNullOrEmpty(health.Status) ? "未就绪" : health.Status) + "，请检查 Mac 端模型服务。";
                    return;
                }

                var isPrivate = LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(new Uri(endpoint));
                if (string.IsNullOrEmpty(key) && !isPrivate)
                {
                    aiTtsLastFeedback = "网关可达（ready，队列 " + health.Pending + "）。请粘贴语音 API 密钥以校验音色与试听。";
                    return;
                }

                aiTtsLastFeedback = "网关就绪（队列 " + health.Pending + "），正在验证密钥与三角色音色……";
                refreshUi?.Invoke();

                var model = string.IsNullOrWhiteSpace(aiTtsDraftModel) ? LovePlusOpenAiSpeech.DefaultModel : aiTtsDraftModel;
                var voices = await LovePlusOpenAiSpeech.CheckVoicesAsync(endpoint, key, model, cts.Token);
                if (!ReferenceEquals(aiTtsPreviewCts, cts)) return;

                var refs = await LovePlusOpenAiSpeech.FetchReferencesAsync(endpoint, key, cts.Token);
                if (!ReferenceEquals(aiTtsPreviewCts, cts)) return;

                aiTtsCachedReferences = refs;
                for (var g = 0; g < 3; g++) SanitizeDraftReferenceForGirl(g);

                var voiceKey = LovePlusOpenAiSpeech.DefaultVoiceIds[aiTtsDraftGirl];
                var refCount = refs.TryGetValue(voiceKey, out var list) ? list.Count : 0;
                var modelHint = voices.HasTargetModel ? "目标模型已就绪" : "未列出指定模型（将按服务端回退）";
                var voiceHint = voices.HasAllHeroineVoices ? "三角色音色齐全" : "部分角色音色未就绪";
                aiTtsLastFeedback = "连接成功：" + modelHint + " · " + voiceHint + "（队列 " + health.Pending + "，当前角色参考 " + refCount + " 条）";
                aiDiagnostics?.Add("语音连接测试通过", new { pending = health.Pending, has_model = voices.HasTargetModel, has_3_voices = voices.HasAllHeroineVoices, ref_count = refCount });
            }
            catch (OperationCanceledException) { }
            catch (LovePlusAiServiceException e)
            {
                aiTtsLastFeedback = e.Message;
                aiDiagnostics?.Add("语音连接测试失败", new { reason = e.Message });
            }
            catch
            {
                aiTtsLastFeedback = "连接测试未完成，请检查 Tailscale 网络与服务地址。";
            }
            finally
            {
                if (ReferenceEquals(aiTtsPreviewCts, cts))
                {
                    aiTtsPreviewCts = null;
                    aiTtsBusy = false;
                    refreshUi?.Invoke();
                }
                cts.Dispose();
            }
        }

        private async Task RunAiTtsAuditionAsync(InputField endpointField, Action refreshUi)
        {
            string endpoint;
            try
            {
                if (string.IsNullOrWhiteSpace(aiTtsDraftEndpoint))
                    throw new LovePlusAiServiceException("请先填写语音服务的 HTTPS 地址。");
                endpoint = LovePlusOpenAiSpeech.NormalizeEndpoint(aiTtsDraftEndpoint);
                aiTtsDraftEndpoint = endpoint;
                if (endpointField != null) endpointField.text = endpoint;
            }
            catch (Exception e)
            {
                aiTtsLastFeedback = e.Message;
                refreshUi?.Invoke();
                return;
            }

            string key;
            try { key = ResolveDraftEffectiveApiKey(endpoint); }
            catch (Exception e) { aiTtsLastFeedback = e.Message; refreshUi?.Invoke(); return; }
            if (string.IsNullOrEmpty(key) && !LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(new Uri(endpoint)))
            {
                aiTtsLastFeedback = "试听前请先粘贴语音服务的 API 密钥。";
                refreshUi?.Invoke();
                return;
            }
            RegisterDraftKeyRedaction(key);

            var previewGirl = Mathf.Clamp(aiTtsDraftGirl, 0, 2);
            var previewSettings = new LovePlusAiSpeechSettings
            {
                enabled = true,
                protocol = "openai-speech",
                endpoint = endpoint,
                model = string.IsNullOrWhiteSpace(aiTtsDraftModel) ? LovePlusOpenAiSpeech.DefaultModel : aiTtsDraftModel.Trim(),
                api_key = key,
                timeout_seconds = 120,
                voice_ids = (string[])LovePlusOpenAiSpeech.DefaultVoiceIds.Clone(),
                reference_ids = (string[])aiTtsDraftReferenceIds.Clone()
            };

            CancelAiTtsPreviewRequest();
            aiAudio?.Stop();
            var cts = aiTtsPreviewCts = new CancellationTokenSource();
            var generation = aiGeneration;
            aiTtsBusy = true;
            var girlName = new[] { "爱花", "凛子", "宁宁" }[previewGirl];
            aiTtsLastFeedback = "正在请求合成 " + girlName + " 的日语试听语音……";
            refreshUi?.Invoke();

            try
            {
                var client = new LovePlusOpenAiSpeech(previewSettings, aiDiagnostics);
                var sampleJa = AiTtsAuditionLinesJa[previewGirl];
                var result = await client.SynthesizeWithMetadataAsync(previewGirl, sampleJa, cts.Token);
                if (!IsCurrentAi(generation) || !ReferenceEquals(aiTtsPreviewCts, cts)) return;

                var sameRoomGirl = previewGirl == aiGirl;
                if (sameRoomGirl)
                    SetAiExpression("face_005", "语音试听", result.Audio.Duration + 0.4, 0.68f, 320f, useAfterglow: true);
                aiAudio?.Play(result.Audio, sameRoomGirl ? sampleJa : null, enableMouth: sameRoomGirl);

                var cacheInfo = string.IsNullOrEmpty(result.CacheStatus) ? "" : " · 缓存:" + result.CacheStatus;
                aiTtsLastFeedback = "试听成功（" + girlName + " · " + result.Audio.Duration.ToString("F1") + "s · " +
                                    result.ElapsedMilliseconds + "ms" + cacheInfo + "）。满意请点「保存并生效」。";
                aiDiagnostics?.Add("语音试听成功", new
                {
                    girl = previewGirl,
                    duration = Math.Round(result.Audio.Duration, 2),
                    elapsed_ms = result.ElapsedMilliseconds,
                    cache = result.CacheStatus
                });
            }
            catch (OperationCanceledException) { }
            catch (LovePlusAiServiceException e)
            {
                aiTtsLastFeedback = e.Message;
                aiDiagnostics?.Add("语音试听失败", new { girl = previewGirl, reason = e.Message });
            }
            catch
            {
                aiTtsLastFeedback = "试听合成未完成，请检查网络、模型名或参考音色 ID。";
            }
            finally
            {
                if (ReferenceEquals(aiTtsPreviewCts, cts))
                {
                    aiTtsPreviewCts = null;
                    aiTtsBusy = false;
                    refreshUi?.Invoke();
                }
                cts.Dispose();
            }
        }

        private async Task OpenAiTtsReferencePickerAsync(Action refreshUi)
        {
            var girl = Mathf.Clamp(aiTtsDraftGirl, 0, 2);
            var voice = LovePlusOpenAiSpeech.DefaultVoiceIds[girl];
            var girlName = new[] { "爱花", "凛子", "宁宁" }[girl];

            if ((aiTtsCachedReferences == null || !aiTtsCachedReferences.ContainsKey(voice)) &&
                !string.IsNullOrWhiteSpace(aiTtsDraftEndpoint))
            {
                try
                {
                    var endpoint = LovePlusOpenAiSpeech.NormalizeEndpoint(aiTtsDraftEndpoint);
                    var key = ResolveDraftEffectiveApiKey(endpoint);
                    if (!string.IsNullOrEmpty(key) || LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(new Uri(endpoint)))
                    {
                        RegisterDraftKeyRedaction(key);
                        CancelAiTtsPreviewRequest();
                        var cts = aiTtsPreviewCts = new CancellationTokenSource();
                        aiTtsBusy = true;
                        aiTtsLastFeedback = "正在拉取 " + girlName + " 的可用参考音频列表……";
                        refreshUi?.Invoke();
                        try
                        {
                            aiTtsCachedReferences = await LovePlusOpenAiSpeech.FetchReferencesAsync(endpoint, key, cts.Token);
                        }
                        finally
                        {
                            if (ReferenceEquals(aiTtsPreviewCts, cts)) { aiTtsPreviewCts = null; aiTtsBusy = false; }
                            cts.Dispose();
                        }
                    }
                }
                catch (LovePlusAiServiceException e)
                {
                    aiTtsLastFeedback = e.Message;
                    refreshUi?.Invoke();
                    return;
                }
                catch
                {
                    aiTtsLastFeedback = "未能读取 /references 列表，请先测试连接。";
                    refreshUi?.Invoke();
                    return;
                }
            }

            var entries = aiTtsCachedReferences != null && aiTtsCachedReferences.TryGetValue(voice, out var list)
                ? list
                : new List<LovePlusTtsReferenceEntry>();

            IReadOnlyList<(string label, Action select)> Search(string query)
            {
                var choices = new List<(string, Action)>();
                var isDefault = string.IsNullOrEmpty(aiTtsDraftReferenceIds[girl]);
                if (string.IsNullOrEmpty(query) || "默认自动选取".Contains(query))
                {
                    choices.Add(("默认参考音频（服务端自动选取）" + (isDefault ? " · 当前" : ""), () =>
                    {
                        aiTtsDraftReferenceIds[girl] = string.Empty;
                        aiTtsLastFeedback = girlName + " 已设为服务端默认参考音色。";
                        ShowAiTtsSettingsModal();
                    }));
                }
                foreach (var item in entries)
                {
                    var entry = item;
                    var summary = "#" + entry.Id + "（" + entry.Seconds.ToString("F1") + "s）" + ShortMenuValue(entry.Text, 9);
                    if (query.Length > 0 &&
                        entry.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        entry.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var current = string.Equals(aiTtsDraftReferenceIds[girl], entry.Id, StringComparison.Ordinal);
                    choices.Add((summary + (current ? " · 当前" : ""), () =>
                    {
                        aiTtsDraftReferenceIds[girl] = entry.Id;
                        aiTtsLastFeedback = "已选择 " + girlName + " 参考音频 #" + entry.Id + "，可点击「试听语音」确认效果。";
                        ShowAiTtsSettingsModal();
                    }));
                }
                return choices;
            }

            aiPanel.ShowOptions(girlName + " 参考音色 · " + entries.Count + " 条",
                Search(string.Empty), ShowAiTtsSettingsModal,
                lookup: entries.Count > 5 ? (Func<string, IReadOnlyList<(string, Action)>>)Search : null);
        }

        private void SaveAiTtsDraftToDisk(Action refreshUi)
        {
            try
            {
                var draft = new LovePlusOpenAiSpeechDraft
                {
                    Enabled = aiTtsDraftEnabled,
                    Endpoint = aiTtsDraftEndpoint,
                    Model = string.IsNullOrWhiteSpace(aiTtsDraftModel) ? LovePlusOpenAiSpeech.DefaultModel : aiTtsDraftModel,
                    NewApiKey = aiTtsDraftTypedKey,
                    ClearSavedApiKey = aiTtsDraftClearKey,
                    ReferenceIds = (string[])aiTtsDraftReferenceIds.Clone(),
                    TimeoutSeconds = 120
                };

                var reloaded = LovePlusAiSettings.SaveOpenAiSpeechConfig(draft);
                aiSettings = reloaded;
                aiDiagnostics = new LovePlusAiDiagnostics(
                    aiSettings.chat?.api_key,
                    aiSettings.speech?.api_key,
                    aiSettings.speech?.secret_id,
                    aiSettings.speech?.secret_key,
                    aiSettings.speech?.session_token);
                aiServices = new LovePlusAiServices(aiSettings, aiDiagnostics);

                // Rebuild conversation binding seamlessly if room is already initialized, preserving full isolation.
                if (aiConversation != null)
                {
                    var ctx = aiConversation.Context;
                    aiConversation.Dispose();
                    aiConversation = new LovePlusAiConversation(ctx,
                        aiSettings.mode == "offline" ? (ILovePlusAiChat)new LovePlusAiOfflineChat() : aiServices);
                }

                aiTtsDraftTypedKey = string.Empty;
                aiTtsDraftClearKey = false;
                if (!string.IsNullOrWhiteSpace(aiSettings.speech?.endpoint))
                    aiTtsDraftEndpoint = aiSettings.speech.endpoint;
                aiPanel?.SetStatus(AiReadyStatus);
                aiTtsLastFeedback = aiSettings.mode == "offline"
                    ? "语音配置已保存！（当前未配置聊天模型，支持随时独立试听；配置聊天模型后自动开启语音对话）"
                    : (aiSettings.speech.enabled ? "已保存并立即生效！现在发消息即可听到三角色日语语音。" : "已保存（语音合成当前已关闭）。");
                aiDiagnostics?.Add("保存语音设置", new
                {
                    enabled = aiSettings.speech.enabled,
                    protocol = aiSettings.speech.protocol,
                    model = aiSettings.speech.model,
                    mode = aiSettings.mode
                });
                refreshUi?.Invoke();
            }
            catch (LovePlusAiServiceException e)
            {
                aiTtsLastFeedback = e.Message;
                refreshUi?.Invoke();
            }
            catch
            {
                aiTtsLastFeedback = "保存本地配置文件失败，请检查存储空间或配置格式。";
                refreshUi?.Invoke();
            }
        }

        private static InputField CreateTtsFormInputRow(RectTransform parent, Font font, string labelText, string fieldName,
            float y, string initialValue, string placeholderText, bool password, int maxChars, out Text placeholderOut)
        {
            var lbl = CreateTtsModalLabel(parent, font, fieldName + " Label", 10, TextAnchor.MiddleLeft);
            lbl.text = labelText;
            lbl.rectTransform.anchoredPosition = new Vector2(-97f, y);
            lbl.rectTransform.sizeDelta = new Vector2(30f, 22f);

            var box = new GameObject(fieldName, typeof(RectTransform), typeof(LovePlusRoundedRectGraphic), typeof(RectMask2D))
                .GetComponent<RectTransform>();
            box.SetParent(parent, false);
            box.anchoredPosition = new Vector2(15f, y);
            box.sizeDelta = new Vector2(194f, 23f);
            var bg = box.GetComponent<LovePlusRoundedRectGraphic>();
            bg.ConfigureBorder(3, 1, new Color32(169, 213, 214, 255));
            bg.color = new Color(1f, 1f, 1f, 0.95f);

            var input = box.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.transition = Selectable.Transition.None;

            var textComp = CreateTtsModalLabel(box, font, fieldName + " Text", 10, TextAnchor.MiddleLeft);
            textComp.rectTransform.anchorMin = Vector2.zero;
            textComp.rectTransform.anchorMax = Vector2.one;
            textComp.rectTransform.offsetMin = new Vector2(5, 1);
            textComp.rectTransform.offsetMax = new Vector2(-5, -1);
            textComp.horizontalOverflow = HorizontalWrapMode.Overflow;
            input.textComponent = textComp;

            var ph = CreateTtsModalLabel(box, font, fieldName + " Hint", 9, TextAnchor.MiddleLeft);
            ph.rectTransform.anchorMin = Vector2.zero;
            ph.rectTransform.anchorMax = Vector2.one;
            ph.rectTransform.offsetMin = new Vector2(5, 1);
            ph.rectTransform.offsetMax = new Vector2(-5, -1);
            ph.text = placeholderText;
            ph.color = new Color(0.42f, 0.47f, 0.47f);
            input.placeholder = ph;
            placeholderOut = ph;

            input.characterLimit = maxChars;
            input.lineType = InputField.LineType.SingleLine;
            if (password)
                input.contentType = InputField.ContentType.Password;
            input.selectionColor = new Color(0.25f, 0.9f, 0.95f, 0.3f);
            input.text = initialValue ?? string.Empty;
            return input;
        }

        private static Text CreateTtsModalLabel(Transform parent, Font font, string name, int size, TextAnchor align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            LovePlusFonts.Bind(text, font);
            text.fontSize = size;
            text.color = LovePlusTitleBar.TitleColor;
            text.alignment = align;
            text.supportRichText = false;
            text.raycastTarget = false;
            return text;
        }
    }
}
