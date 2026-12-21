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
        LovePlusAiServices meetingServices;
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
            if (menu == null || FormalLink(date ? companionOptions.DateChats : companionOptions.AiLplus) == null) return;
            var owner = persistentSession;
            var dateOwner = loverDateSession;
            var lplusOwner = lplusHomeSession;
            bool Current() => owner == persistentSession && menu != null && menu.activeInHierarchy &&
                skipSession == null && !applicationPaused &&
                (date ? dateOwner != null && dateOwner == loverDateSession && loverDateFreeTimePanel?.Root == menu :
                lplusOwner != null && lplusOwner == lplusHomeSession && lplusOwner.CanExit);
            var button = LovePlusTexturedButton.Create(menu.transform, uiFont, "Chat during free time",
                "聊一聊", Vector2.zero, new Vector2(52, 23), () =>
                {
                    if (!Current() || meetingPanel != null) return;
                    if (!date) alpOffered = true;
                    var link = FormalLink(date ? companionOptions.DateChats : companionOptions.AiLplus);
                    if (link == null || BeginMeeting(link, date ? "约会" : "爱相随", Current) != null) return;
                    if (!menu.TryGetComponent(out hiddenMenu)) hiddenMenu = menu.AddComponent<CanvasGroup>();
                    previousMenuAlpha = hiddenMenu.alpha;
                    hiddenMenu.alpha = 0;
                    if (!date && lplusHomePanel.TitleBar.gameObject.activeSelf)
                    {
                        hiddenLplusTitle = lplusHomePanel.TitleBar.gameObject;
                        hiddenLplusTitle.SetActive(false);
                    }
                }, fontSize: 10);
            var r = (RectTransform)button.transform;
            r.anchorMin = r.anchorMax = new Vector2(.5f, date ? 1 : 0);
            r.anchoredPosition = new Vector2(0, date ? -43 : 19);
            if (!date)
            {
                lplusChatButton = button.gameObject;
                lplusChatButton.SetActive(false);
            }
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
                if (channel == "约会")
                {
                    try
                    {
                        var tts = LovePlusSpeechProfile.ForScene(meetingGirl, "约会");
                        if (tts != null) link.Settings.speech = tts;
                    }
                    catch (Exception) { /* Preserve text if the audio profile is unavailable. */ }
                }
                meetingServices = new LovePlusAiServices(link.Settings);
                var context = new LovePlusAiContext(meetingGirl, lover.CharacterType, "恋人",
                    owner.StoryMode.Profile?.GivenName, stateProvider: CaptureMeetingState);
                meetingConversation = new LovePlusAiConversation(context, meetingServices);
                meetingConversation.TraceSources = trace => link.TraceSources(meetingGirl, trace);
                meetingPanel = new LovePlusAiPanel((RectTransform)safeAreaRoot, canvas.transform, uiFont,
                    () => _ = TalkInPerson(false), CancelMeetingTurn, EndMeeting, null, HoldCallMic, ReleaseCallMic);
                var root = meetingPanel.Root;
                var blocker = root.AddComponent<Image>();
                blocker.color = voice ? new Color32(230, 245, 244, 255) : Color.clear;
                LovePlusUiOverlayLayer.Apply(root);
                root.GetComponent<Canvas>().sortingOrder += 3;
                meetingPanel.SetChannel(channel, voice, voice);
                meetingPanel.BindArchive(link.Memory, meetingGirl, link.SmsContext, id =>
                {
                    meetingConversation?.ForgetFloor(id);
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
                    if (channel == "约会" && link.Settings.HasSpeech(meetingGirl))
                    {
                        var audio = new GameObject("Date speech");
                        audio.transform.SetParent(root.transform, false);
                        meetingSpeaker = audio.AddComponent<LovePlusAiAudioPlayer>();
                        meetingSpeaker.Initialize(dialogueAudioSource, mouth =>
                        {
                            if (meetingLink == link && MeetingValid && scenarioFashionSession?.IsActive == true)
                                scenarioFashionSession.SetMouthOpenType(mouth);
                        });
                    }
                    priorFace = scenarioFashionSession.ActivePresentation?.CurrentFaceSelector;
                    if (lplusHomeSession != null) scenarioFashionSession.SetEyesTowardCamera(true, 360);
                }
                meetingPanel.SetReady(true);
                meetingPanel.SetStatus(voice ? "语音已接通 · 按住语音说话" : "和" + CompanionName(meetingGirl) + "聊聊吧");
                if (channel == "爱相随") EnterAlp();
                return null;
            }
            catch (Exception)
            {
                EndMeeting();
                return "暂时无法接通，请稍后再试。";
            }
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
            }
            else if (voice || lplusHomeSession != null)
                OptionalFact(() => activity = LovePlusFriendMailTextCatalog.TryLoadFromResources()
                    ?.Resolve(0x4000, voice ? PhoneActivity(LoverLocalNow) : lplusHomeSession.Current.ActivityLabel));
            return new LovePlusAiTurnState
            {
                Interaction = voice ? "你正在和男朋友打语音电话，双方都看不到对方。" :
                    date ? "你和男朋友正在约会，在空闲时面对面聊天。不要替他决定下一站。" :
                    "你和男朋友正待在一起，面对面说话。留意你手头正在做的事。",
                Mood = mem.last_mood,
                CurrentLocation = voice ? "语音通话" : date ? "约会途中" : "两人独处",
                CurrentOutfit = null, CurrentHairstyle = null, CurrentHairColor = null,
                DailyActivity = activity,
                RecentTopics = meetingLink.Topics(meetingGirl),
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
            bool published = false;
            panel.SetBusy(true);
            meetingSpeaker?.Stop();
            try
            {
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
                panel.Append("你", line);
                panel.SetStatus("……");
                var reply = await meetingConversation.SendAsync(line, LoverLocalNow);
                if (!Current()) return;
                panel.Append(CompanionName(meetingGirl), reply.text);
                published = true;
                meetingLink.Memory.RecordTurn(meetingGirl, line, reply.text, reply.memory_note, reply.mood,
                    meetingConversation.LastTrace, meetingChannel, at: LoverLocalNow);
                if (priorFace.HasValue && LovePlusAiPerformanceCatalog.TryFace(reply.expression, out var face) &&
                    scenarioFashionSession.CanApplyFace(face, meetingGirl))
                    scenarioFashionSession.ApplyFaceWithBlend(face, .72f, 400f);
                if (meetingSpeaker != null && !string.IsNullOrWhiteSpace(reply.text_ja))
                {
                    panel.SetStatus("正在准备语音……");
                    var speech = await meetingServices.SynthesizeAsync(meetingGirl, reply.text_ja, request.Token);
                    if (!Current()) return;
                    meetingSpeaker.Play(speech, reply.text_ja);
                }
                panel.SetStatus(meetingChannel == "语音" ? "语音通话中" : "");
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (!Current()) return;
                if (!published && !transcribe) panel.Input.text = line;
                panel.SetStatus(published ? "文字已保留，语音或表情暂不可用。" : "暂时没能回应，可以再试一次或返回。");
            }
            finally
            {
                if (meetingRequest == request) { meetingRequest = null; panel.SetBusy(false); }
            }
        }

        void CancelMeetingTurn()
        {
            StopAlpAction();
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
            meetingMic?.Dispose(); meetingMic = null;
            meetingConversation?.Dispose(); meetingConversation = null;
            meetingSpeaker = null; meetingServices = null;
            meetingLink = null; meetingCurrent = null;
            meetingPanel?.Dispose(); meetingPanel = null;
            if (hiddenMenu != null) hiddenMenu.alpha = previousMenuAlpha;
            hiddenMenu = null;
            if (hiddenLplusTitle != null) hiddenLplusTitle.SetActive(true);
            hiddenLplusTitle = null;
            if (meetingChannel != null && meetingChannel != "语音" && scenarioFashionSession?.IsActive == true)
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
            if (meetingChannel != "语音" && scenarioFashionSession?.IsActive == true)
                scenarioFashionSession.Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f));
            if (alp != null) TickAlp();
            meetingPanel?.Tick(LoverLocalNow, meetingGirl);
            return true;
        }
    }
}
