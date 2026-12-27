using System;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        // Free-time overlays borrow the live actor. Never activate a new scene, finish a
        // date ticket, advance the script VM or replace the original body animation.
        LovePlusAiPanel meetingPanel;
        LovePlusAiConversation meetingConversation;
        ILovePlusAiSpeech meetingSpeech;
        CancellationTokenSource dateSpeechRequest;
        LovePlusAiRoomLink meetingLink;
        LovePlusAiAudioPlayer meetingSpeaker;
        LovePlusAiVoiceInput meetingMic;
        CancellationTokenSource meetingRequest;
        Func<bool> meetingCurrent;
        string meetingChannel;
        int meetingGirl;
        uint? priorFace;
        GameObject lplusChatButton;
        CanvasGroup hiddenMenu;
        GameObject hiddenLplusTitle;
        float previousMenuAlpha;

        void OfferMeeting(GameObject menu, bool date)
        {
            if (menu == null || companionOptions == null) return;
            var dateLink = FormalLink(date ? companionOptions.DateChats : companionOptions.AiLplus);
            if (dateLink == null) return;
            var owner = persistentSession;
            var dateOwner = loverDateSession;
            var stage = dateOwner?.CurrentStage;
            var girlAtOffer = owner.Progression.LoverMode.GirlId;
            bool MayAccept() => Current() && meetingPanel == null && aiPanel == null && stage != null &&
                dateOwner.CurrentStage == stage && dateOwner.Date.Stage == 14 &&
                !dateOwner.Date.IsReplay && !dateOwner.Entry.IsSkip && MindAllowed &&
                owner.Progression.LoverMode.GirlId == girlAtOffer && dateOwner.Progression.LoverMode.GirlId == girlAtOffer &&
                companionOptions.DateChats.Contains(dateLink.Id) && companionOptions.ReflectionRooms.Contains(dateLink.Id);
            var lplusOwner = lplusHomeSession;
            if (date && loverDateFreeTimePanel?.Root == menu && MindAllowed)
                loverDateFreeTimePanel.OfferDateSuggestion(CompanionName(owner.Progression.LoverMode.GirlId), (dining, stops) =>
                {
                    if (dateOwner?.CurrentStage == null || dateOwner.Date.IsReplay || dateOwner.Entry.IsSkip ||
                        owner != persistentSession || dateOwner != loverDateSession ||
                        dateOwner.Progression.LoverMode.GirlId != owner.Progression.LoverMode.GirlId) return default;
                    try { return dateLink.DateWish(LoverLocalNow, dateOwner.CurrentStage.Clock.month, dining, stops); }
                    catch (Exception) { return default; } // An unavailable journal must never block the original menu.
                }, MayAccept);
            bool Current() => owner == persistentSession && menu != null && menu.activeInHierarchy &&
                skipSession == null && !applicationPaused &&
                (date ? dateOwner != null && dateOwner == loverDateSession && loverDateFreeTimePanel?.Root == menu :
                lplusOwner != null && lplusOwner == lplusHomeSession && lplusOwner.CanExit);
            LovePlusTexturedButton button = null;
            bool chatted = false;
            if (date && loverDateFreeTimePanel?.CanPlayInvitationBeat == true)
                StartCoroutine(PlayInvitationBeat(() => !chatted && MayAccept()));
            void Chat()
            {
                if (!Current() || meetingPanel != null) return;
                if (date) loverDateFreeTimePanel?.FinishInvitationBeat();
                if (!date) alpOffered = true;
                var link = FormalLink(date ? companionOptions.DateChats : companionOptions.AiLplus);
                if (link == null || link.Id != dateLink.Id || BeginMeeting(link, date ? "约会" : "爱相随", Current) != null)
                {
                    if (date) button.Label.text = "重试聊天";
                    return;
                }
                chatted = true;
                if (date)
                {
                    button.Label.text = "聊一聊";
                    if (loverDateFreeTimePanel.OpeningId is string id)
                    {
                        var floor = link.Memory.ForGirl(meetingGirl).floors.Find(f => f.HerOpening && f.id == id);
                        if (floor != null)
                        {
                            meetingPanel.SetStatus("");
                            meetingPanel.Append(CompanionName(meetingGirl), floor.Dialogue);
                        }
                        loverDateFreeTimePanel.DismissOpening();
                    }
                }
                if (!menu.TryGetComponent(out hiddenMenu)) hiddenMenu = menu.AddComponent<CanvasGroup>();
                previousMenuAlpha = hiddenMenu.alpha;
                hiddenMenu.alpha = 0;
                if (!date && lplusHomePanel.TitleBar.gameObject.activeSelf)
                {
                    hiddenLplusTitle = lplusHomePanel.TitleBar.gameObject;
                    hiddenLplusTitle.SetActive(false);
                }
            }
            button = LovePlusTexturedButton.Create(menu.transform, uiFont, "Chat during free time",
                "聊一聊", Vector2.zero, new Vector2(52, 23), Chat, fontSize: 10);
            var r = (RectTransform)button.transform;
            r.anchorMin = r.anchorMax = new Vector2(.5f, date ? 1 : 0);
            r.anchoredPosition = new Vector2(0, date ? -43 : 19);
            if (!date)
            {
                lplusChatButton = button.gameObject;
                lplusChatButton.SetActive(false);
            }
            else if (MindAllowed && dateLink.HasDateOpening && companionOptions.ReflectionRooms.Contains(dateLink.Id))
                StartCoroutine(WaitForDateOpening(dateLink.Id, () => !chatted && Current(), Chat));
        }

        // A brief pause at a real choice, never while a camera, transition,
        // manual conversation or the next script command owns the screen.
        System.Collections.IEnumerator WaitForDateOpening(string room, Func<bool> current, Action reply)
        {
            var panel = loverDateFreeTimePanel;
            float since = Time.unscaledTime, stable = since;
            do
            {
                yield return null;
                if (!current() || !MindAllowed || meetingPanel != null || aiPanel != null ||
                    panel != loverDateFreeTimePanel || !panel.CanOfferDateOpening ||
                    loverDateSession.CurrentStage == null || loverDateSession.Date.IsReplay || loverDateSession.Entry.IsSkip ||
                    Time.unscaledTime - since > 8f) yield break;
                if (!DateShotVisible) stable = Time.unscaledTime;
            } while (Time.unscaledTime - stable < 1.6f);

            // Reopen after the pause to honor changes to grants, evidence and
            // the shared archive. No network request until the player replies.
            OptionalFact(() =>
            {
                var link = FormalLink(companionOptions.DateChats);
                if (link == null || link.Id != room) return;
                var now = LoverLocalNow;
                var (id, line) = link.DateOpening(now);
                if (id == null) return;
                var girl = persistentSession.Progression.LoverMode.GirlId;
                panel.OfferDateOpening(CompanionName(girl), id, line,
                    () => link.Memory.RecordDateOpening(girl, id, line, now), reply);
            });
        }

        string BeginMeeting(LovePlusAiRoomLink link, string channel, Func<bool> current)
        {
            if (meetingPanel != null || aiPanel != null || !current()) return "现在不方便接听。";
            var voice = channel == "语音";
            try
            {
                meetingChannel = channel;
                meetingLink = link;
                var owner = persistentSession;
                var lover = owner.Progression.LoverMode;
                meetingGirl = lover.GirlId;
                meetingCurrent = () => current() && owner == persistentSession && lover.GirlId == meetingGirl &&
                    companionOptions.SharedRoom(link.Id) &&
                    (voice ? companionOptions.VoiceCalls : channel == "约会" ? companionOptions.DateChats :
                        companionOptions.AiLplus).Contains(link.Id);
                LovePlusAiServices services = null;
                if (channel == "约会")
                {
                    try
                    {
                        var tts = LovePlusSpeechProfile.ForScene(meetingGirl, "约会");
                        if (tts != null)
                        {
                            link.Settings.speech = tts;
                            services = new LovePlusAiServices(link.Settings);
                        }
                    }
                    catch (Exception e)
                    {
                        MeetingFailure("voice_profile", e);
                        link.Settings.speech = new LovePlusAiSpeechSettings();
                    }
                }
                services ??= new LovePlusAiServices(link.Settings);
                meetingSpeech = services;
                var context = new LovePlusAiContext(meetingGirl, lover.CharacterType, "恋人",
                    owner.StoryMode.Profile?.GivenName, channel == "约会" ? DateCatalog() : null,
                    stateProvider: CaptureMeetingState);
                meetingConversation = new LovePlusAiConversation(context, services);
                meetingConversation.SharedMessages = link.Messages;
                if (channel == "约会" && context.Performance != null) BeginDateDialogue(services);
                meetingPanel = new LovePlusAiPanel((RectTransform)safeAreaRoot, canvas.transform, uiFont,
                    () => _ = TalkInPerson(false), CancelMeetingTurn, EndMeeting, null, HoldCallMic, ReleaseCallMic);
                var root = meetingPanel.Root;
                var blocker = root.AddComponent<Image>();
                blocker.color = voice ? new Color32(230, 245, 244, 255) : Color.clear;
                LovePlusUiOverlayLayer.Apply(root);
                root.GetComponent<Canvas>().sortingOrder += 3;
                meetingPanel.SetChannel(channel, voice, voice);
                if (channel == "约会") meetingPanel.Tick(LoverLocalNow, meetingGirl);
                meetingPanel.BindArchive(link.Memory, meetingGirl, link.SmsContext, id =>
                {
                    meetingConversation?.ForgetFloor(id);
                    try { link.ForgetPrivate?.Invoke(id); }
                    catch (Exception) { companionStorageError = true; }
                    if (alp != null) alp.Plan = "";
                });
                if (voice)
                {
                    meetingPanel.ResetConversation("接通了，按住「语音」说话吧。");
                    var audio = new GameObject("Phone audio");
                    audio.transform.SetParent(root.transform, false);
                    meetingSpeaker = audio.AddComponent<LovePlusAiAudioPlayer>();
                    meetingSpeaker.Initialize(dialogueAudioSource, null);
                    meetingMic = new LovePlusAiVoiceInput();
                    meetingPanel.SetHistoryExpanded(true);
                }
                else if (scenarioFashionSession?.IsActive == true)
                {
                    if (channel == "约会" && dialogueAudioSource != null && link.Settings.HasSpeech(meetingGirl))
                    {
                        try { InitDateSpeaker(root, link); }
                        catch (Exception e) { MeetingFailure("voice_setup", e); }
                    }
                    priorFace = scenarioFashionSession.ActivePresentation?.CurrentFaceSelector;
                    if (channel == "爱相随" && lplusHomeSession != null) scenarioFashionSession.SetEyesTowardCamera(true, 360);
                }
                meetingPanel.SetReady(true);
                meetingPanel.SetStatus(voice ? "语音已接通 · 按住语音说话" : "和" + CompanionName(meetingGirl) + "聊聊吧");
                if (channel == "爱相随") EnterAlp();
                return null;
            }
            catch (Exception e)
            {
                MeetingFailure("open", e);
                EndMeeting();
                return "暂时无法接通，请稍后再试。";
            }
        }

        void InitDateSpeaker(GameObject root, LovePlusAiRoomLink link)
        {
            var audio = new GameObject("Date speech");
            audio.transform.SetParent(root.transform, false);
            var speaker = audio.AddComponent<LovePlusAiAudioPlayer>();
            speaker.Initialize(dialogueAudioSource, mouth =>
            {
                var d = dateDialogue;
                if (meetingLink != link || !MeetingValid || d?.Performing != true || !d.SameShot()) return;
                if (speaker.IsPlaying)
                {
                    d.LipSync = true;
                    d.Actor.DateMouth(mouth);
                }
                else if (d.LipSync)
                {
                    d.Actor.DateMouth(null);
                    d.LipSync = false;
                }
            });
            meetingSpeaker = speaker;
        }

        LovePlusAiTurnState CaptureMeetingState()
        {
            var mem = meetingLink.Memory.ForGirl(meetingGirl);
            var voice = meetingChannel == "语音";
            var date = meetingChannel == "约会";
            string activity = null;
            if (date)
            {
                OptionalFact(() =>
                {
                    var visits = loverDateSession.Date.CaptureLocationVisits().CaptureSnapshot();
                    var text = LovePlusFriendMailTextCatalog.TryLoadFromResources();
                    if (visits.count <= 0 || text == null) return;
                    string Resolve(int id) => LovePlusLoverDateTextScope.TryMapResource(id, out var category, out var index)
                        ? text.Resolve(category, index) : null;
                    var last = visits.count - 1;
                    var place = Resolve(visits.submaps[last]) ?? Resolve(visits.roots[last]);
                    if (!string.IsNullOrWhiteSpace(place)) activity = "本次约会最近到过的地方：" + place;
                });
                if (MindAllowed && loverDateFreeTimePanel?.Meal?.Conversation is string meal)
                    activity = string.IsNullOrEmpty(activity) ? meal : activity + "。" + meal;
                if (MindAllowed && loverDateFreeTimePanel?.Stops?.Conversation is string stop)
                    activity = string.IsNullOrEmpty(activity) ? stop : activity + "。" + stop;
            }
            else if (voice || lplusHomeSession != null)
                OptionalFact(() => activity = LovePlusFriendMailTextCatalog.TryLoadFromResources()
                    ?.Resolve(0x4000, voice ? PhoneActivity(LoverLocalNow) : lplusHomeSession.Current.ActivityLabel));
            return new LovePlusAiTurnState
            {
                Bond = CurrentBond(meetingGirl),
                VoiceOnly = voice,
                DateInPerson = date && dateDialogue != null,
                RecentMotions = dateDialogue?.Mood.RecentMotions ?? Array.Empty<string>(),
                MoodIntensity = dateDialogue?.Mood.Intensity ?? .35f,
                Interaction = voice ? "你正在和男朋友打语音电话，双方都看不到对方。" :
                    date ? "你和男朋友正在约会，在空闲时面对面聊天。刚去过的地方可以聊，没去的地方只作提议。不要替他决定下一站。" :
                    "你和男朋友正待在一起，面对面说话。留意你手头正在做的事。",
                Mood = mem.last_mood,
                CurrentLocation = voice ? "语音通话" : date ? "约会途中" : "两人独处",
                CurrentOutfit = null, CurrentHairstyle = null, CurrentHairColor = null,
                DailyActivity = activity,
                PhoneContext = meetingLink.PhoneContext
            };
        }

        bool MeetingValid => meetingPanel != null && meetingCurrent?.Invoke() == true;

        void HoldCallMic()
        {
            if (!MeetingValid || meetingMic == null || meetingPanel.Busy) return;
            meetingMic.TryStartRecording(out var message);
            meetingPanel.SetStatus(message);
        }

        void ReleaseCallMic()
        {
            if (MeetingValid && meetingMic?.IsRecording == true) _ = TalkInPerson(true);
        }

        async Task TalkInPerson(bool transcribe)
        {
            if (!MeetingValid || meetingPanel.Busy || meetingRequest != null) return;
            if (alp != null) { await AlpTurn(null); return; }
            var panel = meetingPanel;
            var line = panel.Input.text.Trim();
            if (!transcribe && line.Length == 0) return;
            using var request = meetingRequest = new CancellationTokenSource();
            bool Current() => request == meetingRequest && MeetingValid && !request.IsCancellationRequested;
            var stage = transcribe ? "transcribe" : "reply";
            panel.SetBusy(true);
            try
            {
                CancelDateSpeech();
                meetingSpeaker?.Stop();
                if (transcribe)
                {
                    var audio = meetingMic.StopAndClassify();
                    if (audio.Kind != LovePlusAiVoiceCaptureOutcomeKind.SpeechRecorded)
                    { panel.SetStatus("没有听清，请再说一次。"); return; }
                    panel.SetStatus("正在听你说话……");
                    line = await LovePlusAiVoiceInput.TranscribeAsync(meetingLink.Settings, audio.Samples,
                        audio.SampleRate, null, request.Token);
                    if (!Current()) return;
                    if (string.IsNullOrWhiteSpace(line)) { panel.SetStatus("没有听清，请再说一次。"); return; }
                }
                else panel.Input.text = "";
                stage = "reply";
                panel.SetSubtitle("你", line);
                panel.SetStatus("……");
                var reply = await meetingConversation.SendAsync(line, LoverLocalNow);
                if (!Current()) return;
                // Only completed turns belong in the transcript. A retry must not duplicate the question.
                panel.Append("你", line);
                panel.Append(CompanionName(meetingGirl), reply.text);
                bool saved = RecordMeetingReply(line, reply);
                if (meetingChannel == "约会")
                {
                    try { PlayDatePerformance(reply); }
                    catch (Exception e) { RecoverDatePerformance(e); }
                }
                var status = !saved ? "回复已显示，记录未保存。" : meetingChannel == "语音" ? "语音通话中" : "";
                panel.SetStatus(status);
                if (meetingSpeaker == null || string.IsNullOrWhiteSpace(reply.text_ja)) return;
                if (meetingChannel == "约会")
                {
                    // The player can send the next line even while the optional voice is still loading.
                    _ = SpeakOnDate(reply.text_ja, saved);
                    return;
                }
                stage = "speech";
                panel.SetStatus("正在准备语音……");
                var speech = await meetingSpeech.SynthesizeAsync(meetingGirl, reply.text_ja, request.Token);
                if (!Current()) return;
                meetingSpeaker.Play(speech, reply.text_ja);
                panel.SetStatus(status);
            }
            catch (Exception e)
            {
                if (!Current()) return;
                MeetingFailure(stage, e);
                if (stage == "speech") panel.SetStatus("这句没能播放语音，可以继续聊。");
                else if (stage == "transcribe") panel.SetStatus("没能听清，请再说一次。");
                else
                {
                    if (!transcribe) panel.Input.text = line;
                    panel.SetStatus(e is LovePlusAiServiceException service ? service.StatusCode switch
                    {
                        401 or 403 => "请检查游戏设置里的模型密钥和权限。",
                        429 => "请求太频繁或额度不足，请稍后再试。",
                        null => "回复格式有误，请再试一次。",
                        0 or 408 or 504 => "网络连接失败或超时，请稍后再试。",
                        _ => "服务暂时没能回应，请稍后再试。"
                    } : "没收到回复，请再试一次。");
                }
            }
            finally
            {
                if (meetingRequest == request) { meetingRequest = null; panel.SetBusy(false); }
            }
        }

        bool RecordMeetingReply(string line, LovePlusAiReply reply)
        {
            if (meetingChannel == "约会")
            {
                try { meetingLink.Soften(reply, line); }
                catch (Exception e) { MeetingFailure("tone", e); }
            }
            bool saved = false;
            try
            {
                meetingLink.Memory.RecordTurn(meetingGirl, line, reply.text, reply.memory_note, reply.mood,
                    meetingConversation.LastTrace, meetingChannel, at: LoverLocalNow, impression: meetingLink.Impression(reply));
                saved = !meetingLink.Memory.SaveFailed;
                if (!saved) AlpDiagnostic("MEETING_FAILED stage=save type=WriteFailed");
            }
            catch (Exception e) { MeetingFailure("save", e); }
            return saved;
        }

        void MeetingFailure(string stage, Exception e)
        {
            var code = (e as LovePlusAiServiceException)?.StatusCode;
            AlpDiagnostic($"MEETING_FAILED channel={meetingChannel} stage={stage} type={e.GetType().Name} http={code}");
        }

        async Task SpeakOnDate(string japanese, bool saved)
        {
            using var request = dateSpeechRequest = new CancellationTokenSource();
            bool Current() => dateSpeechRequest == request && MeetingValid && !request.IsCancellationRequested;
            try
            {
                var speech = await meetingSpeech.SynthesizeAsync(meetingGirl, japanese, request.Token);
                if (Current()) meetingSpeaker.Play(speech, japanese);
            }
            catch (Exception e)
            {
                if (!Current()) return;
                MeetingFailure("speech", e);
                if (saved) meetingPanel.SetStatus("这句没能播放语音，可以继续聊。");
            }
            finally { if (dateSpeechRequest == request) dateSpeechRequest = null; }
        }

        void CancelDateSpeech()
        {
            var old = dateSpeechRequest;
            dateSpeechRequest = null;
            old?.Cancel();
        }

        void CancelMeetingTurn()
        {
            CancelDateSpeech();
            StopAlpAction();
            StopDatePerformance();
            var old = meetingRequest;
            meetingRequest = null;
            old?.Cancel();
            meetingConversation?.Cancel();
            meetingSpeaker?.Stop();
            meetingPanel?.SetBusy(false);
            meetingPanel?.SetStatus("已停止");
        }

        void EndMeeting()
        {
            CancelMeetingTurn();
            alp?.Gesture.Dispose();
            alp = null;
            dateDialogue = null;
            meetingMic?.Dispose(); meetingMic = null;
            meetingConversation?.Dispose(); meetingConversation = null;
            meetingSpeaker = null; meetingSpeech = null;
            meetingLink = null; meetingCurrent = null;
            meetingPanel?.Dispose(); meetingPanel = null;
            if (hiddenMenu != null) hiddenMenu.alpha = previousMenuAlpha;
            hiddenMenu = null;
            if (hiddenLplusTitle != null) hiddenLplusTitle.SetActive(true);
            hiddenLplusTitle = null;
            if (meetingChannel == "爱相随" && scenarioFashionSession?.IsActive == true)
            {
                if (priorFace.HasValue && scenarioFashionSession.CanApplyFace(priorFace.Value, meetingGirl))
                    scenarioFashionSession.ApplyFaceWithBlend(priorFace.Value, 1, 360);
                if (lplusHomeSession != null) scenarioFashionSession.SetEyesTowardCamera(false, 360);
            }
            priorFace = null; meetingChannel = null;
        }

        bool TickMeeting()
        {
            if (meetingPanel == null) return false;
            if (!MeetingValid || LovePlusNavigationInput.BackPressed || meetingChannel == "语音" && CallDueToEnd())
            { EndMeeting(); return true; }
            if (dateDialogue != null)
            {
                try { TickDatePerformance(); }
                catch (Exception e) { RecoverDatePerformance(e); }
            }
            if (meetingChannel != "语音" && scenarioFashionSession?.IsActive == true)
                scenarioFashionSession.Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f));
            if (alp != null) TickAlp();
            meetingPanel?.Tick(LoverLocalNow, meetingGirl);
            return true;
        }
    }
}
