using System;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private GameObject loverMailRoot;
        private int loverMailPage;
        private const int LoverMailPageSize = 4;
        private float nextLoverMailPoll;
        private ScenarioGameState loverMailBoundState;
        private LovePlusFriendMailNativeCatalog loverMailNativeCatalog;
        private System.Collections.Generic.IReadOnlyList<LovePlusPhotoAlbumEntry> loverMailPhotoAttachmentCache;

        private void BindLoverMailState()
        {
            var current = persistentSession?.ScenarioState;
            if (ReferenceEquals(current, loverMailBoundState)) return;
            loverMailBoundState = current;
            nextLoverMailPoll = 0;
        }

        private void UpdateLoverResultMail()
        {
            if (skipSession != null) { if (IsSkipHome) UpdateSkipHomeMail(); return; }
            BindLoverMailState();
            if (applicationPaused || profilePreviewOnly || scenarioSessionActive || loverDateSession != null || callingDateSession != null ||
                loverTravelSession != null || loverTravelTransitioning ||
                loverIncomingTelephoneTransaction != null || IsLoverIncomingTelephoneRinging ||
                loverHomeRoot == null || !loverHomeRoot.activeInHierarchy ||
                persistentSession?.Progression.LoverMode.IsActive != true ||
                startupSequence?.IsLoading == true || Time.unscaledTime < nextLoverMailPoll) return;
            nextLoverMailPoll = Time.unscaledTime + 1;
            try
            {
                var count = PollLoverResultMail(LoverLocalNow);
                if (count > 0) RefreshLoverHomeNewMarkers();
            }
            catch (Exception exception)
            {
                nextLoverMailPoll = Time.unscaledTime + 60;
                Debug.LogWarning("LOVEPLUS_LOVER_MAIL_POLL_PENDING: " + exception);
            }
        }

        private void HideLoverMail()
        {
            loverMailPhotoAttachmentCache = null;
            if (loverMailRoot != null) loverMailRoot.SetActive(false);
            if (loverNativeMailRoot != null) loverNativeMailRoot.SetActive(false);
        }

        //Called by the idle Home host after its clock/calendar has been observed.
        private int PollLoverResultMail(DateTime now)
        {
            if (skipSession != null) return 0;
            BindLoverMailState();
            var calendar = QueryLoverMailCalendar(now, out var holiday, out var busy);
            loverMailNativeCatalog ??= LovePlusFriendMailNativeCatalog.LoadFromResources();
            var receiver = new LovePlusLoverResultMailDelivery(persistentSession.ScenarioState, persistentSession.Progression, loverMailNativeCatalog);
            var day = storyModeSession?.LoverCurrentDay;
            var result = receiver.Poll(now, holiday, busy, calendar, day?.Date == now.Date ? day.Plan : null);
            if ((receiver.LastPollChangedDelivery || result.Count > 0) && !profilePreviewOnly)
                TryPersistBrowsingMutation("lover-mail-poll");
            if (result.Count > 0)
            {
                // 280190 publishes the last receipt category; 287cec plays once
                // per delivery pulse, rather than once for every stored letter.
                PlayLoverReceivedMailRingtone(result[result.Count-1]);
                if (loverNativeMailRoot != null && loverNativeMailRoot.activeInHierarchy)
                    loverNativeMailUi?.RefreshLiveMailView();
            }
            return result.Count;
        }

        private void PlayLoverReceivedMailRingtone(LovePlusFriendMail mail)
        {
            loverMailNativeCatalog ??= LovePlusFriendMailNativeCatalog.LoadFromResources();
            var tones=new LovePlusMailRingtoneState(persistentSession.ScenarioState);
            var girl=persistentSession.Progression.LoverMode.GirlId;
            if(skipSession==null)tones.RefreshUnlocks(girl); //Skip already refreshed within its journaled pulse.
            var sender=loverMailNativeCatalog.Condition(mail.NativeMailId).SenderSelector(mail.GirlSelector);
            var category=LovePlusMailRingtoneState.NotificationCategory(sender,girl);
            if(tones.TryReadSelectedNativeCategory(category,out var tone))PlayLoverMailRingtone(tone);
            else Debug.LogWarning("Lover mail received with an unavailable saved ringtone preference; the receipt is preserved.");
        }

        private LovePlusLoverCalendar QueryLoverMailCalendar(DateTime now, out bool holiday, out bool busy)
        {
            var lover = persistentSession.Progression.LoverMode;
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                persistentSession.Progression.ProfileConfessionDate, lover.GirlId);
            bool Query(int id)
            {
                if (!calendar.TryIsDay(now, id, out var value))
                    throw new InvalidOperationException("缺少当日邮件日历规则。");
                return value;
            }
            //27dfb0 Sunday shortcut; Today::Rtm vtable+c uses3ca580.
            holiday = now.DayOfWeek == DayOfWeek.Sunday ||
                new[] { 115,121,127,111 }.Any(Query);
            var schoolTrip = new[] { 0x01000012u,0x02000012u,0x03000012u }
                .Any(id => persistentSession.ScenarioState.ReadBitFlag(id) != 0);
            //280190 passes literal1 to5d533c (its shared outgoingCall gate).
            busy = LovePlusLoverTelephoneRules.IsCalendarBusy(
                LovePlusLoverTelephoneRules.TimeBandForHour(now.Hour), Query, true, schoolTrip);
            return calendar;
        }

        private LovePlusFriendMailUi loverNativeMailUi;
        private GameObject loverNativeMailRoot;

        private void ShowLoverNativeMail()
        {
            if (IsSkipHome) LovePlusFriendTimeFlags.SetClockFrozen(skipSession.State,true); //4bf098 task42
            HideLoverHome();
            SetPrimaryPanelsInactive();
            HideLoverMail();
            if (loverNativeMailRoot == null)
            {
                loverNativeMailRoot = CreateRectObject("Lover Native Mail UI", canvas.transform);
                Stretch((RectTransform)loverNativeMailRoot.transform);
                loverNativeMailUi = loverNativeMailRoot.AddComponent<LovePlusFriendMailUi>();
                loverNativeMailUi.Initialize(persistentSession, uiFont, TryPersistBrowsingMutation, () =>
                {
                    loverNativeMailRoot.SetActive(false);
                    ReturnToLoverHome();
                }, PlayUiSoundEffect);
                loverNativeMailUi.ConfigureLover(PlayLoverMailRingtone, null, SendLoverNativeCompose,
                    LoverNativeReplyOptions, SendLoverNativeReply, BeginLoverNativeCompose);
                loverNativeMailUi.ConfigureAttachments(ResolveLoverMailPhotoAttachment);
            }
            EnsureLoverRoomShell();
            loverNativeMailUi.BindSession(persistentSession);
            loverNativeMailRoot.SetActive(true);
            loverNativeMailUi.CompanionMail = null;
            if (companionOptions != null && (companionOptions.Online || companionOptions.Record) && CanUseCompanion(persistentSession))
            {
                CompanionDaily();
                loverNativeMailUi.CompanionUnread = PhoneUnread;
                loverNativeMailUi.CompanionMail = OpenCompanionMail;
            }
            loverNativeMailUi.ShowFromRoom();
        }

        private void SendLoverNativeCompose(int category, int mailId, int emoji)
        {
            var baseline = LovePlusSaveCodec.Capture(persistentSession.Progression, persistentSession.ScenarioState,
                persistentSession.Revision, storyMode: persistentSession.StoryMode);
            persistentSession.BeginEvent("lover-mail-compose");
            try
            {
                var transaction = new LovePlusLoverMailComposeTransaction(baseline, IsSkipHome ? skipSession : null);
                var now = LoverLocalNow;
                bool holiday, busy;
                if (IsSkipHome) { holiday = skipSession.Plan.Weekday == 0; busy = false; }
                else QueryLoverMailCalendar(now, out holiday, out busy);
                transaction.Send(category, mailId, emoji, now, holiday, busy);
                persistentSession.PublishCompletedLoverMailCompose(transaction, baseline);
                if (IsSkipHome) persistentSession.BindSkipHome(skipSession);
                RecreateStoryModeSession(); RefreshDialogueTextResolver(); BindLoverMailState();
                loverNativeMailUi.BindSession(persistentSession);
            }
            catch
            {
                if (persistentSession.Progression.ActiveEventId == "lover-mail-compose") persistentSession.Progression.CompleteActiveEvent(false);
                throw;
            }
        }

        private LovePlusPhotoAlbumEntry ResolveLoverMailPhotoAttachment(LovePlusFriendMail mail)
        {
            if (mail == null || mail.Direction != LovePlusFriendMailDirection.Incoming) return null;
            var hasFlag = mail.NativeHasAttachment;
            LovePlusOriginal3dsSaveImporter.OriginalMailMetadata meta = default;
            var hasMeta = persistentSession?.ScenarioState != null &&
                LovePlusOriginal3dsSaveImporter.TryReadOriginalMailMetadata(persistentSession.ScenarioState, mail, out meta);
            if (!hasFlag && (!hasMeta || (meta.Flags & 0x20) == 0)) return null;
            var entries = loverMailPhotoAttachmentCache;
            if (entries == null)
            {
                var all = PhotoAlbum?.Read();
                entries = all == null || all.Count == 0
                    ? Array.Empty<LovePlusPhotoAlbumEntry>()
                    : all.Where(e => e.IsAvailable && e.Record?.source == "3ds-photo-mail").ToArray();
                loverMailPhotoAttachmentCache = entries;
            }
            if (entries.Count == 0) return null;

            LovePlusPhotoAlbumEntry bySlot = entries.FirstOrDefault(e =>
                e.IsAvailable && e.Record?.source == "3ds-photo-mail" && e.Record.mail_slot_index == mail.NativeSlotIndex);
            if (bySlot != null) return bySlot;

            var month = mail.HasNativeTimestamp ? mail.NativeMonth.Value : (hasMeta ? meta.Month : (byte)0);
            var day = mail.HasNativeTimestamp ? mail.NativeDay.Value : (hasMeta ? meta.Day : (byte)0);
            var hour = mail.HasNativeTimestamp ? mail.NativeHour.Value : (hasMeta ? meta.Hour : (byte)0);
            var minute = mail.HasNativeTimestamp ? mail.NativeMinute.Value : (hasMeta ? meta.Minute : (byte)0);
            var dateTitle = month is >= 1 and <= 12 && day is >= 1 and <= 31 && hour <= 23 && minute <= 59
                ? $"照片邮件 {month:D2}/{day:D2} {hour:D2}:{minute:D2}" : null;
            var slotTitle = "照片邮件 " + (mail.NativeSlotIndex + 1).ToString("D3");
            return entries.FirstOrDefault(e =>
                e.IsAvailable && e.Record?.source == "3ds-photo-mail" &&
                (e.Record.girl < 0 || e.Record.girl == mail.GirlSelector) &&
                ((dateTitle != null && e.Record.title == dateTitle) || e.Record.title == slotTitle));
        }

        private void PlayLoverMailRingtone(int tone)
        {
            var voice = LovePlusMailRingtoneState.Voice(persistentSession.Progression.LoverMode.GirlId, tone);
            if (voice != 0) scenarioPresentation.PlayVoice(voice);
            else audioPresentation.Play(ScenarioAudioBus.SoundEffect, LovePlusMailRingtoneState.DefaultSound,
                new[] { 0u, LovePlusMailRingtoneState.DefaultSound });
        }

        private void ShowLoverMail()
        {
            HideLoverHome();
            SetPrimaryPanelsInactive();
            if (loverMailRoot != null) Destroy(loverMailRoot);
            loverMailRoot = CreateLoverRoomPage("Lover Mail", "邮件");
            AddText("Title", loverMailRoot.transform, "约会来信", 18, Ink,
                new Vector2(0,185), new Vector2(220,34), TextAnchor.MiddleCenter);
            var effects = new LovePlusLoverMailDateEffects(persistentSession.ScenarioState);
            var entries = persistentSession.Progression.FriendMode.Communications.Mail
                .Where(mail => LovePlusLoverMailInbox.IsVisible(mail, effects))
                .OrderByDescending(mail => mail.NativeSequence).ThenBy(mail => mail.NativeSlotIndex).ToArray();
            var pages = Math.Max(1, (entries.Length + LoverMailPageSize - 1) / LoverMailPageSize);
            loverMailPage = Math.Max(0, Math.Min(loverMailPage, pages - 1));
            AddText("Count", loverMailRoot.transform, $"{entries.Count(mail => !mail.IsRead)} 封未读 · {loverMailPage + 1} / {pages}",
                12, Ink, new Vector2(0,150), new Vector2(220,30), TextAnchor.MiddleCenter);
            if (entries.Length == 0)
                AddText("Empty", loverMailRoot.transform, "还没有约会来信。", 13, Ink,
                    new Vector2(0,40), new Vector2(220,90), TextAnchor.MiddleCenter);
            var text = LovePlusFriendMailTextCatalog.LoadFromResources();
            for (var i = 0; i < LoverMailPageSize && loverMailPage * LoverMailPageSize + i < entries.Length; i++)
            {
                var mail = entries[loverMailPage * LoverMailPageSize + i];
                var preview = ResolveLoverResultMailBody(mail, text).Split('\n')[0];
                CreateSizedTextButton(loverMailRoot.transform, (mail.IsRead ? "" : "● ") + preview,
                    new Vector2(0,100-i*50), new Vector2(230,42), 11, () => ShowLoverLetter(mail.Id));
            }
            CreateSizedTextButton(loverMailRoot.transform, "上一页", new Vector2(-60,-110), new Vector2(110,32), 12,
                () => { loverMailPage--; ShowLoverMail(); }).interactable = loverMailPage > 0;
            CreateSizedTextButton(loverMailRoot.transform, "下一页", new Vector2(60,-110), new Vector2(110,32), 12,
                () => { loverMailPage++; ShowLoverMail(); }).interactable = loverMailPage + 1 < pages;
            CreateTextButton(loverMailRoot.transform, "返回", new Vector2(0,-160), () => { HideLoverMail(); ShowLoverHome(); });
        }

        private string ResolveLoverResultMailBody(LovePlusFriendMail mail, LovePlusFriendMailTextCatalog catalog)
        {
            var body = catalog.ResolveIncoming(mail.GirlSelector, mail.NativeMailId);
            if (mail.GirlSelector == 1)
                body = body.Replace(catalog.Resolve(0x0200,0x27), catalog.Resolve(0x020c,1));
            //Presentation uses the known profile name until the native saved
            //calling-name owner is restored. No fabricated native name code.
            return body.Replace(catalog.Resolve(0x0200,4), persistentSession.StoryMode.Profile.GivenName);
        }

        private void ShowLoverLetter(string id)
        {
            ShowLoverNativeMail();
            loverNativeMailUi.SelectMail(id);
        }
    }
}
