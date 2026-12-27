using System;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        const string RemotePresence = "这是从她那边传来画面的单向视频通话。你看不见他，也不能触碰他。只按他的话回应，不猜他的表情。";
        LovePlusPersistentSession videoOwner;
        bool videoIncoming;
        DateTime nextCallCheck;
        float hangupAt;
        string waitingCall, offeredToday;
        DateTime returnCallUntil;
        GameObject incomingVideo;
        float ringUntil;

        // These are L+ timetable labels, not movement selectors or wall-clock guesses.
        internal static string CallUnavailable(int label) => label switch
        {
            < 0 => "暂时联系不上她，稍后再试吧。",
            25 or 46 => "暂时无人接听。",
            29 or 30 or 32 or 33 or 34 or 36 or 37 => "她在上课，下课再打吧。",
            38 or 39 => "她正在参加活动，稍后再打吧。",
            40 => "她在打工，等休息时再联系吧。",
            _ => null
        };

        internal static string CallScene(int label) => label switch
        {
            31 or 35 => "classroom",
            28 or 41 or LovePlusLpmStatusTextCatalog.GoingOutItem or 50 => LovePlusAiSceneCatalog.VideoOutdoors.Id,
            _ => "her_room"
        };

        bool IsOutdoorVideoCall => aiRoomLink != null && aiSceneId == LovePlusAiSceneCatalog.VideoOutdoors.Id;

        LovePlusAiRoomLink FormalLink(System.Collections.Generic.HashSet<string> grants)
        {
            var owner = persistentSession;
            if (companionOptions == null || companionStorageError || owner?.HasLoadedSave != true ||
                skipSession != null || applicationPaused || profilePreviewOnly || IsMyroomDebugTest ||
                dateTravelDebugOriginal != null || owner.Progression.IsRetrospectActive ||
                !owner.Progression.LoverMode.IsActive || (!companionOptions.Enabled || grants.Count == 0)) return null;
            var girl = owner.Progression.LoverMode.GirlId;
            try
            {
                var link = LovePlusAiRoomLink.Open(companionOptions, companionJournal, owner.SlotName,
                    owner.LocalContentId, girl, girl, pendingOwner == owner && pendingGirl == girl ? pendingMemory : null);
                if (link == null || !grants.Contains(link.Id)) return null;
                link.World = () => ReadCompanionWorld(true);
                return link;
            }
            catch (Exception) { return null; }
        }

        static bool CanUseCallMic(LovePlusAiSettings settings) =>
            settings.speech.enabled && !string.IsNullOrWhiteSpace(settings.speech.Recognition.secret_id) &&
            !string.IsNullOrWhiteSpace(settings.speech.Recognition.secret_key);

        bool AtCallHome => CanUseCompanion(persistentSession) && !roomMenuTransition.IsPlaying &&
            // A native event can restore the home buttons before the shared canvas has faded back in.
            // Starting another Cover during that reveal would leave the video waiting for a black frame.
            !(canvas != null && canvas.TryGetComponent<LovePlusScreenTransition>(out var fade) && fade.IsRunning) &&
            loverHomeRoot?.activeInHierarchy == true && aiPanel == null && meetingPanel == null &&
            !IsLoverIncomingTelephoneRinging && loverIncomingTelephoneTransaction == null &&
            loverTelephoneTransaction == null && loverInvitationTransaction == null && loverCancellationTransaction == null &&
            loverSaveDialog?.IsVisible != true && settingsOverlay?.IsVisible != true && loverDateSession == null &&
            callingDateSession == null && roomSleepTransition?.IsRunning != true;

        string PlaceCompanionCall(bool video, bool incoming = false, bool withSpeech = false)
        {
            if (!AtCallHome) return "回到自宅后再打吧。";
            if (phone?.Outbox.Count > 0 && phone.Error == null && !phone.Waiting) return "还有短信正在发送，请稍等。";
            var link = FormalLink(video ? companionOptions.RoomLinks : companionOptions.VoiceCalls);
            if (link == null) return "请先保存游戏，在主页「选项 → AI 陪伴」配置「语音与视频通话」和经历分享。";
            if (incoming && !companionOptions.IncomingCalls.Contains(link.Id)) return "来电已关闭。";
            if (withSpeech && !companionOptions.VoiceCalls.Contains(link.Id)) return "请先开启语音通话。";
            var now = LoverLocalNow;
            if (LovePlusLoverDateDispatch.ShouldAutoRequestAppointment(persistentSession.Progression.LoverMode.Appointments, now))
                return "到约会时间了，先去见她吧。";
            var activity = PhoneActivity(now);
            var unavailable = CallUnavailable(activity);
            if (unavailable != null)
            {
                if (companionOptions.IncomingCalls.Contains(link.Id))
                {
                    waitingCall = link.Id;
                    returnCallUntil = now.AddHours(4);
                }
                return unavailable;
            }
            var girl = persistentSession.Progression.LoverMode.GirlId;
            // Only an explicit voice call sends audio to the separately configured speech service.
            if (!video || withSpeech)
            {
                try
                {
                    var voice = LovePlusSpeechProfile.ForScene(girl, "通话");
                    if (voice == null) return "请在「语音服务」配置并开启她的配音。也可以用视频打字聊天。";
                    link.Settings.speech = voice;
                    if (!CanUseCallMic(link.Settings))
                        return "语音通话还需要腾讯云语音识别。也可以用视频打字聊天。";
                }
                catch (Exception) { return "无法读取语音设置。"; }
            }
            waitingCall = null;
            nextCallCheck = now;
            hangupAt = 0;
            if (!video)
                return BeginMeeting(link, "语音", () => persistentSession == pendingOwner &&
                    loverHomeRoot?.activeInHierarchy == true && CanUseCompanion(persistentSession));
            videoIncoming = incoming;
            videoOwner = persistentSession;
            try { StartAiPresentation(link, CallScene(activity)); }
            catch (Exception)
            {
                if (aiPanel != null) ExitAiGirlfriend();
                else { aiRoomLink = null; videoOwner = null; activePlayMode = DemoPlayMode.Story; ShowLoverHome(); }
                return "通话未能接通。";
            }
            return null;
        }

        bool CallDueToEnd()
        {
            if (hangupAt > 0) return Time.unscaledTime >= hangupAt;
            var now = LoverLocalNow;
            if (now.Date == nextCallCheck.Date && now.Hour == nextCallCheck.Hour && now.Minute == nextCallCheck.Minute) return false;
            nextCallCheck = now;
            var label = PhoneActivity(now);
            if (CallUnavailable(label) == null &&
                !LovePlusLoverDateDispatch.ShouldAutoRequestAppointment(persistentSession.Progression.LoverMode.Appointments, now))
                return false;
            hangupAt = Time.unscaledTime + 3f;
            var line = label switch
            {
                29 or 30 or 32 or 33 or 34 or 36 or 37 => "要上课了，等下课再聊哦！",
                40 => "到打工时间了。晚点再说哦。",
                25 => "我先去睡啦。晚安……",
                _ => "我得先走啦，一会儿再联系！"
            };
            if (aiRoomLink != null)
            {
                CloseCallWindow();
                CancelAiTurn();
                aiReady = false;
            }
            else CancelMeetingTurn();
            var panel = aiRoomLink == null ? meetingPanel : aiPanel;
            panel.SetReady(false);
            panel.SetHistoryExpanded(false);
            panel.SetSubtitle(CompanionName(persistentSession.Progression.LoverMode.GirlId), line);
            panel.SetStatus("即将挂断");
            return false;
        }

        bool TickVideoBoundary()
        {
            if (videoOwner != persistentSession || applicationPaused || skipSession != null ||
                !companionOptions.RoomLinks.Contains(aiRoomLink.Id) || CallDueToEnd())
            {
                ExitAiGirlfriend();
                return true;
            }
            return hangupAt > 0;
        }

        void DismissVideoInvite()
        {
            if (incomingVideo == null) return;
            incomingVideo.SetActive(false);
            Destroy(incomingVideo);
            incomingVideo = null;
        }

        // No model polling. A missed call or the existing initiative system can offer a video call.
        bool TickVideoInvite()
        {
            if (incomingVideo != null)
            {
                if (!AtCallHome || companionPanel != null || Time.unscaledTime >= ringUntil || LovePlusNavigationInput.BackPressed)
                    DismissVideoInvite();
                return true;
            }
            if (waitingCall == null || companionPanel != null || !AtCallHome ||
                phone?.Outbox.Count > 0 || Time.unscaledTime < ringUntil) return false;
            ringUntil = Time.unscaledTime + 12;
            var now = LoverLocalNow;
            if (now > returnCallUntil || now < returnCallUntil.AddHours(-4) ||
                !companionOptions.IncomingCalls.Contains(waitingCall))
            { waitingCall = null; return false; }
            if (now.Hour < 7 || now.Hour >= 22 || CallUnavailable(PhoneActivity(now)) != null ||
                LovePlusLoverDateDispatch.ShouldAutoRequestAppointment(persistentSession.Progression.LoverMode.Appointments, now)) return false;
            var link = FormalLink(companionOptions.RoomLinks);
            var requested = waitingCall;
            var tag = requested + now.ToString("yyyyMMdd");
            waitingCall = null;
            if (link == null || requested != link.Id || tag == offeredToday) return false;
            offeredToday = tag;
            ringUntil = Time.unscaledTime + 24;
            incomingVideo = new GameObject("Incoming video", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)incomingVideo.transform;
            rect.SetParent(safeAreaRoot, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.sizeDelta = Vector2.zero;
            incomingVideo.GetComponent<Image>().color = new Color(.05f, .15f, .21f, .68f);
            LovePlusUiOverlayLayer.Apply(incomingVideo);
            var caption = new GameObject("Caller", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            caption.transform.SetParent(rect, false);
            LovePlusFonts.Bind(caption, uiFont); caption.alignment = TextAnchor.MiddleCenter;
            caption.rectTransform.sizeDelta = new Vector2(230, 48);
            caption.rectTransform.anchoredPosition = new Vector2(0, 28);
            caption.fontSize = 13;
            caption.text = CompanionName(persistentSession.Progression.LoverMode.GirlId) + " 邀请你视频通话";
            LovePlusTexturedButton.Create(rect, uiFont, "Decline", "拒绝", new Vector2(-51,-18),
                new Vector2(87, 32), DismissVideoInvite, fontSize: 12);
            LovePlusTexturedButton.Create(rect, uiFont, "Answer", "接听", new Vector2(51,-18),
                new Vector2(87, 32), () => { DismissVideoInvite(); PlaceCompanionCall(true, true); }, fontSize: 12);
            return true;
        }
    }
}
