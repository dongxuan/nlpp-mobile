using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LovePlus.Content;
using LovePlus.Scenario;
using LovePlus.UiAnimation;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>
    /// Friend mailbox presentation. Original layouts supply geometry/textures;
    /// the existing native-derived services exclusively own gameplay effects.
    /// On the single portrait display the original upper-screen letter is a
    /// detail page, with Back restoring the lower-screen inbox.
    /// </summary>
    public sealed partial class LovePlusFriendMailUi : MonoBehaviour
    {
        public enum Page { Menu, Inbox, Letter, Contacts, Compose, Reply, RingtoneCategories, Ringtones }
        [Serializable] private sealed class LayoutEntry
        {
            public string name;
            public LovePlusUiLayoutDocument layout;
        }
        [Serializable] private sealed class Stationery
        {
            public int girl;
            public int style;
            public string background;
            public string decoration;
        }
        [Serializable] private sealed class Catalog
        {
            public LayoutEntry[] layouts;
            public Stationery[] styles;
            public float sortGapFactor;
            public string undatedLabel;
            public string sendFooterTexture;
        }
        private const string ResourceRoot = "LovePlusDemo/UI/Mail/";
        private const uint SendMailSoundEffect = 0x0100032bu;
        private static readonly Color Ink = new Color(0.25f, 0.26f, 0.27f);
        private static readonly string[] Names = { "高岭 爱花", "小早川 凛子", "姊崎 宁宁" };
        private LovePlusPersistentSession session;
        private Font font;
        private Action<string> persist;
        private Action exit;
        private Action dayEndExitOverride;
        private Action<uint> playUiSound;
        private static Catalog sharedCatalog;
        private LovePlusFriendMailTextCatalog textCatalog;
        private LovePlusFriendMailNativeCatalog nativeCatalog;
        private Catalog catalog;
        private RectTransform pageRoot;
        private RectTransform overlay;
        private string selectedMailId;
        private int selectedGirl;
        private int selectedPhrase = -1;
        private int emojiPreview = -1;
        private readonly Dictionary<int, int> emojis = new Dictionary<int, int>();
        private Action pendingOperation;
        private int sortMode;
        private LovePlusFriendMailDirection boxDirection = LovePlusFriendMailDirection.Incoming;
        private Func<LovePlusFriendMail, LovePlusPhotoAlbumEntry> resolvePhotoAttachment;
        private Texture2D attachmentPreviewTexture;
        private readonly List<RawImage> unreadBadges = new List<RawImage>();
        private float unreadBlinkTime;
        public Page CurrentPage { get; private set; }
        public int SelectedPhrase => selectedPhrase;
        public bool HasConfirmation => pendingOperation != null;
        private LovePlusFriendModeCommunications Box => session.Progression.FriendMode.Communications;
        private LovePlusFriendMail Letter => Box.Mail.FirstOrDefault(value => value.Id == selectedMailId);

        public void Initialize(LovePlusPersistentSession owner, Font uiFont,
            Action<string> save, Action returnToRoom, Action<uint> playSound = null)
        {
            session = owner;
            font = uiFont;
            persist = save;
            exit = returnToRoom;
            playUiSound = playSound;
            textCatalog = LovePlusFriendMailTextCatalog.LoadFromResources();
            nativeCatalog = LovePlusFriendMailNativeCatalog.LoadFromResources();
            if (sharedCatalog == null)
            {
                var source = LovePlus.Content.LovePlusResources.Load<TextAsset>(ResourceRoot + "layouts");
                if (source == null) throw new InvalidOperationException("Original mail UI catalog is missing");
                sharedCatalog = JsonUtility.FromJson<Catalog>(source.text);
            }
            catalog = sharedCatalog;
        }

        internal Action CompanionMail;
        internal bool CompanionUnread;
        internal string CompanionCallingName(int girl) => CallingName(girl);

        public void BindSession(LovePlusPersistentSession owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (ReferenceEquals(session, owner)) return;
            CompanionMail = null;
            ClearOverlay();
            pendingOperation = null;
            dayEndExitOverride = null;
            selectedMailId = null;
            selectedPhrase = -1;
            emojis.Clear();
            boxDirection = LovePlusFriendMailDirection.Incoming;
            ringtoneHasSelection = false;
            if (ringtoneConfirm != null) ringtoneConfirm.SetActive(false);
            ringtoneHighlights.Clear();
            session = owner;
        }

        public void ConfigureAttachments(Func<LovePlusFriendMail, LovePlusPhotoAlbumEntry> resolver) =>
            resolvePhotoAttachment = resolver;

        public void RefreshLiveMailView()
        {
            if (isActiveAndEnabled && overlay == null && (CurrentPage == Page.Menu || CurrentPage == Page.Inbox))
                Render();
        }

        public void ShowMenu()
        {
            boxDirection = LovePlusFriendMailDirection.Incoming;
            selectedMailId = null;
            selectedPhrase = -1;
            emojis.Clear();
            Show(Page.Menu);
        }

        public void ShowFromRoom()
        {
            dayEndExitOverride = null;
            sortMode = 0;
            boxDirection = LovePlusFriendMailDirection.Incoming;
            if (Box.UnreadCount > 0) ShowInbox();
            else ShowMenu();
        }

        // Retail 0x004b1a2c -> 0x004c92c0 (+0x98 != 0): auto-open Mail Home for Friend day-end mail.
        public void ShowDayEndReceivedMail(string mailId, Action onExit)
        {
            dayEndExitOverride = onExit;
            sortMode = 0;
            boxDirection = LovePlusFriendMailDirection.Incoming;
            if (!string.IsNullOrEmpty(mailId) && Box.Mail.Any(m => m.Id == mailId))
                SelectMail(mailId);
            else
                ShowInbox();
        }

        private void InvokeExit()
        {
            var onExit = dayEndExitOverride;
            dayEndExitOverride = null;
            (onExit ?? exit)?.Invoke();
        }

        public void ShowInbox()
        {
            selectedMailId = null;
            Show(Page.Inbox);
        }
        public void ShowContacts()
        {
            if (IsLover)
            {
                try { if (beginLoverCompose == null || beginLoverCompose()) ShowLoverCompose(); }
                catch (Exception error) when(error is InvalidOperationException || error is NotSupportedException)
                { Information(error.Message,null); }
                return;
            }
            if (!LovePlusFriendModeMailReplyResolver.CanStartProactive(session.Progression, session.ScenarioState))
            {
                Information(LovePlusFriendModeMailReplyResolver.ProactiveLimitNotice, null);
                return;
            }
            selectedPhrase = -1; emojis.Clear(); Show(Page.Contacts);
        }

        public void SelectMail(string id)
        {
            var mail = Box.Mail.FirstOrDefault(value => value.Id == id);
            if (mail == null) return;
            selectedMailId = mail.Id;
            if (mail.Direction == LovePlusFriendMailDirection.Outgoing)
            {
                Show(Page.Letter);
                return;
            }
            if (IsLover)
            {
                if (openLoverLetter != null && openLoverLetter(mail)) return;
                var wasRead = mail.IsRead;
                var firstContactRead = !wasRead && mail.NativeMailId == 0x707;
                if (!wasRead) Box.MarkRead(mail.Id);
                Show(Page.Letter);
                if (firstContactRead)
                    Information("（跟别的女生发太多邮件……是不是不太好啊……）\n（想太多了吧。只是回个邮件而已，应该没关系吧）", null); // p079 object 3
                if (!wasRead) PersistAfterRender("lover-mail-opened");
                return;
            }
            var openedQuestMail = LovePlusFriendQuestMailResolver.OpenMail(session.Progression, session.ScenarioState, id);
            Show(Page.Letter);
            if (openedQuestMail)
                PersistAfterRender("friend-mail-opened");
        }

        private void PersistAfterRender(string reason)
        {
            if (persist == null) return;
            if (Application.isPlaying && isActiveAndEnabled)
                StartCoroutine(PersistNextFrame(reason));
            else
                persist(reason);
        }

        private System.Collections.IEnumerator PersistNextFrame(string reason)
        {
            yield return null;
            persist?.Invoke(reason);
        }

        public void SelectContact(int girl)
        {
            if (!LovePlusFriendContactMailResolver.MailGirlSelectors(session.Progression).Contains(girl)) return;
            selectedGirl = girl;
            selectedPhrase = -1;
            emojis.Clear();
            Show(Page.Compose);
        }

        public void BeginReply()
        {
            if (Letter == null || ReplyOptionsFor(Letter).Count == 0) return;
            selectedGirl = Letter.GirlSelector;
            selectedPhrase = -1;
            emojis.Clear();
            Show(Page.Reply);
        }

        private IReadOnlyList<int> Options => CurrentPage == Page.Compose
            ? IsLover ? LovePlusLoverMailComposeTransaction.Options(composeCategory, session.Progression, session.ScenarioState, session.SkipHome?.Appointments) : LovePlusFriendModeMailReplyResolver.ProactiveOptions(LovePlusFriendModeMailReplyResolver.FriendComposeCategory)
            : ReplyOptionsFor(Letter);

        public void SelectPhrase(int index)
        {
            if (CurrentPage != Page.Compose && CurrentPage != Page.Reply) return;
            if (index < 0 || index >= Options.Count) return;
            selectedPhrase = index;
            Render(); // Selection is deliberately effect-free (2727e4).
        }

        public void RequestSend()
        {
            if ((CurrentPage != Page.Compose && CurrentPage != Page.Reply) ||
                selectedPhrase < 0 || selectedPhrase >= Options.Count) return;
            if (!Box.CanStore(LovePlusFriendMailDirection.Outgoing))
            {
                Information("发件记录已满，无法发送。", null);
                return;
            }
            var id = Options[selectedPhrase];
            var girl = selectedGirl;
            var incoming = CurrentPage == Page.Reply ? selectedMailId : null;
            var emoji = emojis.TryGetValue(selectedPhrase, out var value) ? value : -1;
            var owner = session;
            var page = pageRoot;
            var category = composeCategory;
            Information("将发送邮件。确定吗？", () =>
            {
                if (!isActiveAndEnabled || !ReferenceEquals(session,owner) || pageRoot != page ||
                    composeCategory != category || (incoming != null && selectedMailId != incoming)) return;
                // Recheck in the authoritative resolver at commit time. An expired
                // reply or missing contact is not silently sent as a proactive mail.
                if (incoming == null && IsLover)
                {
                    if (sendLoverMail == null) throw new InvalidOperationException("恋人邮件尚未连接。");
                    sendLoverMail(composeCategory, id, emoji);
                    playUiSound?.Invoke(SendMailSoundEffect);
                    ShowMenu(); return;
                }
                if (incoming != null && IsLover && sendLoverReply != null)
                {
                    if (sendLoverReply(incoming,id,emoji))
                    {
                        playUiSound?.Invoke(SendMailSoundEffect);
                        ShowInbox();
                    }
                    return;
                }
                if (incoming == null)
                    LovePlusFriendModeMailReplyResolver.SendProactive(session.Progression,
                        girl, id, session.ScenarioState, originalLocalClock: session.ObservedLocalNow, emojiIndex: emoji);
                else
                    LovePlusFriendModeMailReplyResolver.Send(session.Progression,
                        incoming, id, session.ScenarioState, originalLocalClock: session.ObservedLocalNow, emojiIndex: emoji);
                playUiSound?.Invoke(SendMailSoundEffect);
                persist?.Invoke(incoming == null ? "friend-mail-proactive-sent" : "friend-mail-reply-sent");
                // 2737c4: reply state 9 returns to inbox state 8;
                // proactive compose exits to its menu instead.
                if (incoming == null) ShowMenu();
                else ShowInbox();
            }, useNativeButtonSound: true);
        }

        public void ConfirmOperation(bool accept)
        {
            var action = pendingOperation;
            pendingOperation = null; // Clear first: a second tap cannot send twice.
            ClearOverlay();
            if (!accept || action == null) return;
            try { action(); }
            catch (Exception error) when (error is InvalidOperationException || error is NotSupportedException)
            { Information(error.Message, null); }
        }

        public void Back()
        {
            if (LovePlusMenuSlide.IsPlaying(pageRoot)) return;
            if (overlay != null) { pendingOperation = null; ClearOverlay(); return; }
            switch (CurrentPage)
            {
                case Page.Menu: LovePlusMenuSlide.Play<LovePlusIconMenuItem>(pageRoot, InvokeExit); break;
                case Page.RingtoneCategories: ShowMenu(); break;
                case Page.Ringtones: ShowRingtoneCategories(); break;
                case Page.Inbox:
                    if (dayEndExitOverride != null) InvokeExit();
                    else ShowMenu();
                    break;
                case Page.Contacts: ShowMenu(); break;
                case Page.Letter: ShowInbox(); break;
                case Page.Compose: if (IsLover) ShowMenu(); else ShowContacts(); break;
                case Page.Reply: Show(Page.Letter); break;
            }
        }

        private void Show(Page page)
        {
            pendingOperation = null;
            ClearOverlay();
            CurrentPage = page;
            gameObject.SetActive(true);
            Render();
        }

        private void Render()
        {
            if (pageRoot != null) Remove(pageRoot.gameObject);
            unreadBadges.Clear();
            unreadBlinkTime = 0f;
            pageRoot = Rect("Mail " + CurrentPage, transform, Vector2.zero, new Vector2(240, 320));
            pageRoot.anchorMin = Vector2.zero;
            pageRoot.anchorMax = Vector2.one;
            pageRoot.sizeDelta = Vector2.zero;
            // Header chrome overlays the shared room; the caption is live, screen-centered text.
            Solid(pageRoot, "Header White", new Vector2(0, 150), new Vector2(240, 20), Color.white);
            Texture(pageRoot, "Header Pattern", "LovePlusDemo/UI/Myroom/", "common_BG_top240_00", new Vector2(0, 150), new Vector2(240, 20));
            LovePlusMyroomHeaderLayout.StyleCaption(Label(pageRoot, "邮 件", new Vector2(0, 149), new Vector2(150, 22), 14, TextAnchor.MiddleCenter));
            foreach (RectTransform child in pageRoot)
            {
                child.anchorMin = child.anchorMax = new Vector2(0.5f, 1f);
                child.anchoredPosition -= new Vector2(0, 160);
            }
            Texture(pageRoot, "Header Icon", "LovePlusDemo/UI/Myroom/", "main_icon_mail_RGBA4_NEW", Vector2.zero, LovePlusMyroomHeaderLayout.MailIconSize);
            var headerIcon = (RectTransform)pageRoot.Find("Header Icon");
            LovePlusMyroomHeaderLayout.PlaceIcon(headerIcon, LovePlusMyroomHeaderLayout.MailIconSize);
            Footer("返回", false, Back);
            switch (CurrentPage)
            {
                case Page.Menu:
                {
                    const float rowSpacing = LovePlusTelephoneMenuFrame.DefaultHeight;
                    var companion = IsLover && CompanionMail != null;
                    var writeY = IsLover ? (companion ? rowSpacing / 2 : 0) : 30 - rowSpacing / 2;
                    var inbox = MenuButton("Pts_MailBtn00", writeY + rowSpacing, ShowInbox);
                    if (Box.UnreadCount > 0)
                    {
                        var icon = inbox.IconTransform;
                        var badge = AddUnreadBadge(icon.parent, icon.anchoredPosition + new Vector2(0, 15));
                        badge.rectTransform.anchorMin = icon.anchorMin;
                        badge.rectTransform.anchorMax = icon.anchorMax;
                        badge.rectTransform.anchoredPosition = icon.anchoredPosition + new Vector2(0, 15);
                    }
                    MenuButton("Pts_MailBtn01", writeY, ShowContacts);
                    if (IsLover)
                    {
                        if (companion)
                            MenuButton("Companion Mail", writeY - 2 * rowSpacing, CompanionMail);
                        var ringtoneBtn = MenuButton("Pts_MailBtn03", writeY - rowSpacing, ShowRingtoneCategories);
                        if (HasNewRingtone())
                        {
                            var icon = ringtoneBtn.IconTransform;
                            var badge = AddUnreadBadge(icon.parent, icon.anchoredPosition + new Vector2(0, 15));
                            badge.rectTransform.anchorMin = icon.anchorMin;
                            badge.rectTransform.anchorMax = icon.anchorMax;
                            badge.rectTransform.anchoredPosition = icon.anchoredPosition + new Vector2(0, 15);
                        }
                    }
                    break;
                }
                case Page.RingtoneCategories: BuildRingtoneCategories(); break;
                case Page.Ringtones: BuildRingtones(); break;
                case Page.Inbox: BuildInbox(); break;
                case Page.Letter: BuildLetter(); break;
                case Page.Contacts: BuildContacts(); break;
                case Page.Compose: case Page.Reply: BuildOptions(); break;
            }
            pageRoot.Find("Header White").SetAsLastSibling();
            pageRoot.Find("Header Pattern").SetAsLastSibling();
            pageRoot.Find("Text").SetAsLastSibling();
            headerIcon.SetAsLastSibling();
        }

        private void BuildInbox()
        {
            var frame = LovePlusWindowFrame.Create(pageRoot, "Pts_Tel_Win04", LovePlusWindowStyle.TelephoneGray,
                Vector2.zero).rectTransform;
            frame.anchorMin = new Vector2(.5f, 0);
            frame.anchorMax = new Vector2(.5f, 1);
            frame.offsetMin = new Vector2(-104, 35);
            frame.offsetMax = new Vector2(112, -57);

            const float sortScale = .8f;
            var sort = Part(pageRoot, "Pts_BtnSort1", Vector2.zero);
            sort.anchorMin = sort.anchorMax = new Vector2(.5f, 1);
            sort.anchoredPosition = new Vector2(112 - 26 * sortScale, -41);
            sort.localScale = Vector3.one * sortScale;
            BindPressSound(Hit(sort, new Vector2(52, 34), ShowSort));

            boxDirection = LovePlusFriendMailDirection.Incoming;

            var viewport = Rect("Inbox Viewport", frame, Vector2.zero, Vector2.zero);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(5, 7);
            viewport.offsetMax = new Vector2(-11, -5);
            viewport.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, .01f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var records = Box.NativeOrder(boxDirection).ToArray();
            var order = LovePlusFriendMailListOrder.Build(records.Select(SenderSelector).ToArray(),
                records.Select(value => value.IsProtected).ToArray(), catalog.sortGapFactor);
            var mails = order[sortMode].Select(index => records[index]).ToArray();
            var content = Rect("Inbox Content", viewport, Vector2.zero, new Vector2(200, mails.Length * 46));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0.5f, 1);
            scroll.content = content;
            for (var i = 0; i < mails.Length; i++)
            {
                var mail = mails[i];
                var row = Rect("Mail " + mail.Id, content, new Vector2(0, -23 - i * 46), new Vector2(200, 46));
                row.anchorMin = row.anchorMax = new Vector2(0.5f, 1);
                Texture(row, "Base", ResourceRoot, "Mail_Fol01_Off", Vector2.zero, row.sizeDelta);
                // Original Pts_Sel_Fol01.bclyt only switches between closed Mail_Fol01_Icon (24x18, unread)
                // and open Mail_Fol01_Icon3 (22x26, read); both have matching 4x HD textures.
                var isUnreadIncoming = mail.Direction == LovePlusFriendMailDirection.Incoming && !mail.IsRead;
                Texture(row, "Read Status", ResourceRoot, isUnreadIncoming ? "Mail_Fol01_Icon" : "Mail_Fol01_Icon3",
                    new Vector2(-77, 0), isUnreadIncoming ? new Vector2(24, 18) : new Vector2(22, 26));
                if (mail.Direction == LovePlusFriendMailDirection.Incoming && !mail.IsRead)
                    AddUnreadBadge(row, new Vector2(-77, 14));
                if (mail.IsProtected) Texture(row, "Lock", ResourceRoot, "Mail_Fol01_Lock", new Vector2(-77, 0), new Vector2(24, 26));
                if (mail.Direction == LovePlusFriendMailDirection.Incoming && HasAttachment(mail))
                    Texture(row, "Clip", ResourceRoot, "MailClip01", new Vector2(86, 10), new Vector2(14, 14));
                // Clip the text region, not just the outer list: the white row
                // ends before the list viewport and the grey scrollbar gutter.
                var textClip = Rect("Text Clip", row, new Vector2(13, 0), new Vector2(144, 38));
                textClip.gameObject.AddComponent<RectMask2D>();
                var headerText = mail.Direction == LovePlusFriendMailDirection.Outgoing
                    ? "致 " + Names[mail.GirlSelector]
                    : textCatalog.Resolve(0x5000, SenderSelector(mail));
                var sender = Label(textClip, headerText, new Vector2(0, 9), new Vector2(144, 20), 11);
                sender.horizontalOverflow = HorizontalWrapMode.Overflow;
                var summaryText = Body(mail).Replace('\n', ' ');
                var summary = Label(textClip, summaryText, new Vector2(0, -7), new Vector2(144, 20), 10);
                summary.horizontalOverflow = HorizontalWrapMode.Overflow;
                FitSingleLineWithEllipsis(summary, summaryText, 144f);
                var button = Hit(row, row.sizeDelta, () =>
                {
                    playUiSound?.Invoke(0x0100031au);
                    SelectMail(mail.Id);
                });
                BindPressSound(button);
            }
            if (mails.Length == 0) Label(viewport, boxDirection == LovePlusFriendMailDirection.Incoming ? "没有收到的邮件" : "没有发送的邮件",
                Vector2.zero, new Vector2(185, 32), 12, TextAnchor.MiddleCenter);
            // Original list has a narrow light-grey thumb in its right grey
            // gutter. Bind a real Scrollbar so touch dragging and list swipes
            // update each other; do not draw a static decorative thumb.
            var track = Rect("Inbox Scrollbar", frame, Vector2.zero, Vector2.zero);
            track.anchorMin = Vector2.right;
            track.anchorMax = Vector2.one;
            track.offsetMin = new Vector2(-10, 7);
            track.offsetMax = new Vector2(-6, -5);
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.color = new Color32(125, 125, 125, 255);
            var sliding = Rect("Sliding Area", track, Vector2.zero, Vector2.zero);
            sliding.anchorMin = Vector2.zero;
            sliding.anchorMax = Vector2.one;
            var handle = Rect("Handle", sliding, Vector2.zero, Vector2.zero);
            var handleImage = handle.gameObject.AddComponent<Image>();
            handleImage.color = new Color32(204, 204, 204, 255);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.transition = Selectable.Transition.None;
            scrollbar.value = 1;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scroll.verticalNormalizedPosition = 1;
            track.gameObject.SetActive(content.rect.height > viewport.rect.height);
        }

        private void BuildLetter()
        {
            var mail = Letter;
            if (mail == null) { ShowInbox(); return; }
            // Fit the toolbar and paper above the screen-anchored navigation.
            var letterRoot = Rect("Letter Layout", pageRoot, new Vector2(0, 10), new Vector2(240, 328));
            var scale = Mathf.Min(1, Mathf.Max(1, pageRoot.rect.height - 60) / 328);
            letterRoot.localScale = new Vector3(scale, scale, 1);
            letterRoot.anchoredPosition = new Vector2(0, 10 * scale);
            var paper = Part(letterRoot, "Pts_MailBal01", new Vector2(0, -8), name => !name.StartsWith("Tex_"));
            // Exported by executing 2abd94 for every style byte and girl. This
            // is NOT a style-to-filename identity mapping (e.g. style 4 uses
            // base 1/2/3 and decoration 0/1/2 according to the sender).
            var desiredStyle = mail.Direction == LovePlusFriendMailDirection.Outgoing ? 0 : (mail.NativeBodyStyle & 255);
            var stationery = catalog.styles.FirstOrDefault(value => value.girl == mail.GirlSelector && value.style == desiredStyle)
                ?? catalog.styles.First(value => value.girl == mail.GirlSelector && value.style == 0);
            foreach (var image in paper.GetComponentsInChildren<LovePlusHighDefinitionUiRawImage>(true))
            {
                var resource = image.name == "Pic_Baloon_Base" ? stationery.background :
                    image.name == "Pic_Deco_U" ? stationery.decoration : null;
                if (resource == null) continue;
                image.gameObject.SetActive(resource.Length > 0);
                if (resource.Length > 0) image.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + resource);
            }
            Label(letterRoot, FormatMailDate(mail), new Vector2(-43, 99), new Vector2(96, 22), 12);
            if (mail.Direction == LovePlusFriendMailDirection.Outgoing && mail.NativeEmojiIndex is int sentEmoji)
                Texture(letterRoot, "Sent Emoji", ResourceRoot, $"emoji_{sentEmoji + 1:00}", new Vector2(76, 99), new Vector2(20, 20));
            var viewport = Rect("Letter Viewport", letterRoot, new Vector2(0, -8), new Vector2(180, 182));
            Solid(viewport, "Touch", Vector2.zero, viewport.sizeDelta, new Color(1, 1, 1, 0.001f));
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var body = Label(viewport, Body(mail), Vector2.zero, new Vector2(180, 182), 12, TextAnchor.UpperLeft);
            body.name = "Mail Body";
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.rectTransform.anchorMin = body.rectTransform.anchorMax = body.rectTransform.pivot = new Vector2(0.5f, 1);
            body.rectTransform.sizeDelta = new Vector2(180, Mathf.Max(182, body.preferredHeight));
            scroll.content = body.rectTransform;
            BuildLetterToolbar(letterRoot, mail);
            if (mail.Direction == LovePlusFriendMailDirection.Incoming && ReplyOptionsFor(mail).Count > 0)
                Footer("回复", true, BeginReply, "Reply Button");
        }

        private void BuildLetterToolbar(RectTransform parent, LovePlusFriendMail mail)
        {
            var isProtected = mail.IsProtected;
            var lockRoot = ToolbarButton("Lock", 27.5f, isProtected ? new Color32(119, 255, 255, 255) :
                new Color32(119, 119, 119, 255), ToggleProtection, out _);
            var lockIcon = Rect("Lock Icon", lockRoot, Vector2.zero, new Vector2(14, 17))
                .gameObject.AddComponent<LovePlusTravelLockGraphic>();
            lockIcon.color = new Color32(119, 119, 119, 255);
            lockIcon.raycastTarget = false;

            var deleteRoot = ToolbarButton("Delete", 81.5f, new Color32(119, 119, 119, 255),
                RequestDelete, out var delete);
            var deleteIcon = Rect("Delete Icon", deleteRoot, Vector2.zero, new Vector2(14, 17));
            var gray = new Color32(109, 109, 109, 255);
            Rounded(deleteIcon, "Handle", new Vector2(0, 6.25f), new Vector2(6.5f, 4.5f), 1.25f, gray);
            Rounded(deleteIcon, "Handle Opening", new Vector2(0, 6.25f), new Vector2(3.9f, 2f), .4f, Color.white);
            Rounded(deleteIcon, "Lid", new Vector2(0, 4.5f), new Vector2(14, 2.3f), .65f, gray);
            Rounded(deleteIcon, "Bin", new Vector2(0, -3f), new Vector2(11.5f, 11f), 1.25f, gray);
            for (var i = -1; i <= 1; i++)
                Rounded(deleteIcon, "Slot", new Vector2(i * 3.15f, -3f), new Vector2(1.15f, 8.5f), .55f, Color.white);
            // A protected physical mail slot disables deletion (2710e4).
            delete.interactable = !isProtected;
            if (isProtected) deleteRoot.gameObject.AddComponent<CanvasGroup>().alpha = .4f;

            var nextLeftX = -26.5f;
            var peer = FindThreadPeer(mail);
            if (peer != null)
            {
                var threadRoot = ToolbarButton("Thread", nextLeftX, new Color32(119, 119, 119, 255),
                    () => SelectMail(peer.Id), out _);
                Label(threadRoot, mail.Direction == LovePlusFriendMailDirection.Incoming ? "回信" : "原信",
                    Vector2.zero, threadRoot.sizeDelta, 11, TextAnchor.MiddleCenter);
                nextLeftX -= 54f;
            }
            var attachment = ResolveAttachment(mail);
            if (attachment != null)
            {
                var attachRoot = ToolbarButton("Attach", nextLeftX, new Color32(92, 188, 198, 255),
                    () => ShowAttachmentOverlay(attachment), out _);
                Label(attachRoot, "附件", Vector2.zero, attachRoot.sizeDelta, 11, TextAnchor.MiddleCenter);
            }

            RectTransform ToolbarButton(string name, float x, Color border, Action action, out Button button)
            {
                var root = Rect("Pts_Btn" + name, parent, new Vector2(x, 137), new Vector2(52, 34));
                Rounded(root, "Pic_Btn" + name, Vector2.zero, root.sizeDelta, 7, border);
                Rounded(root, "Face", Vector2.zero, new Vector2(48, 30), 5, Color.white);
                button = Hit(root, root.sizeDelta, () => ActivateLetterAction(action));
                BindPressSound(button);
                return root;
            }
        }

        private void ActivateLetterAction(Action action)
        {
            playUiSound?.Invoke(0x0100031au);
            action();
        }

        internal static void PositionDebugToggle(RectTransform toggle, bool mailVisible)
        {
            // Only the mailbox uses the title's right corner. Other gameplay
            // screens keep their existing debug-button position.
            toggle.anchorMin = toggle.anchorMax = new Vector2(.5f, mailVisible ? 1 : .5f);
            toggle.anchoredPosition = mailVisible ? new Vector2(92, -10) : new Vector2(92, 140);
        }

        private void BuildContacts()
        {
            var contacts = LovePlusFriendContactMailResolver.MailGirlSelectors(session.Progression);
            var selected = -1;
            var confirm = Footer("确定", true, () => SelectContact(contacts[selected]));
            confirm.interactable = selected >= 0;
            var rows = new List<LovePlusIconMenuItem>(contacts.Count);
            var avatarNames = new[] { "FaceIcon_M01", "FaceIcon_R01", "FaceIcon_N01" };
            // Visible bounds on each 34×36 source avatar, in bottom-left origin.
            var avatarBounds = new[] { new Rect(2, 1, 30, 33), new Rect(0, 4, 33, 28), new Rect(3, 3, 28, 29) };
            for (var i = 0; i < contacts.Count; i++)
            {
                var index = i;
                var girl = contacts[i];
                var y = (contacts.Count - 1) * 28 - i * 56;
                var bounds = avatarBounds[girl];
                var item = LovePlusIconMenuItem.CreateTelephone(pageRoot, font, "Mail Contact " + girl, Names[girl],
                    LovePlusResources.Load<Texture2D>(ResourceRoot + avatarNames[girl]), new Vector2(0, y), () =>
                    {
                        if (selected >= 0) rows[selected].SetSelected(false);
                        selected = index;
                        rows[selected].SetSelected(true);
                        confirm.interactable = true;
                    }, iconUvRect: new Rect(bounds.x / 34, bounds.y / 36, bounds.width / 34, bounds.height / 36));
                item.SetIconScale(1.1f);
                item.SetSelected(i == selected);
                BindPressSound(item);
                rows.Add(item);
            }
        }

        private void BuildOptions()
        {
            if (IsLover && CurrentPage == Page.Compose) BuildLoverComposeOptions();
            else BuildMailOptions();
            Footer("确定", true, RequestSend, "发送").interactable = selectedPhrase >= 0;
        }

        private void BuildMailOptions()
        {
            var panel = LovePlusWindowFrame.Create(pageRoot, "Compose Panel", LovePlusWindowStyle.TelephoneGlass,
                Vector2.zero, new Vector2(224, 224));
            const float topPadding = 12;
            const float rowHeight = LovePlusMailMenuFrame.ReferenceHeight;
            const float rowGap = 2;
            var options = Options;
            Transform rowParent = panel.transform;
            if (options.Count > 5)
            {
                var viewport = Rect("Options Viewport", panel.transform, Vector2.zero, new Vector2(212, 204));
                Solid(viewport, "Touch", Vector2.zero, viewport.sizeDelta, new Color(1, 1, 1, .01f));
                viewport.gameObject.AddComponent<RectMask2D>();
                var scroll = viewport.gameObject.AddComponent<ScrollRect>();
                scroll.viewport = viewport;
                scroll.horizontal = false;
                scroll.movementType = ScrollRect.MovementType.Clamped;
                var totalHeight = topPadding * 2 + options.Count * (rowHeight + rowGap);
                var content = Rect("Options Content", viewport, Vector2.zero, new Vector2(212, Mathf.Max(204, totalHeight)));
                content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
                scroll.content = content;
                scroll.verticalNormalizedPosition = 1;
                rowParent = content;
            }
            for (var i = 0; i < options.Count; i++)
            {
                var index = i;
                var row = LovePlusOptionMenuItem.CreateMail(rowParent, font, "Pts_Mail_Btn02",
                    PhraseLabel(options[i]), Vector2.zero, () => ActivatePhrase(index));
                var rect = (RectTransform)row.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
                rect.anchoredPosition = new Vector2(0, -topPadding - rowHeight / 2 - i * (rowHeight + rowGap));
                row.Selected = i == selectedPhrase;
                // Keep the existing text width and reserve the emoji slot without shifting labels on selection.
                var label = row.Label.rectTransform;
                label.offsetMin = new Vector2(11, label.offsetMin.y);
                label.offsetMax = new Vector2(-43, label.offsetMax.y);
                if (row.Selected) AddOptionEmoji(label.parent, index);
            }
            if (IsLover && CurrentPage == Page.Reply) BuildComposePoints();
        }

        private string PhraseLabel(int nativeId) =>
            textCatalog.ResolveMailDisplay(
                textCatalog.ResolveOutgoing(selectedGirl, nativeId),
                selectedGirl,
                CallingName(selectedGirl),
                IsLover && selectedGirl == session.Progression.LoverMode.GirlId,
                session.StoryMode.Profile,
                session.ScenarioState,
                session.Progression.LoverMode);

        private void ActivatePhrase(int index)
        {
            if (selectedPhrase != index) playUiSound?.Invoke(0x01000319u);
            SelectPhrase(index);
        }

        private void AddOptionEmoji(Transform row, int index)
        {
            var emoji = Rect("Emoji Button", row, new Vector2(76, 1), new Vector2(34, 34));
            Texture(emoji, "Base", ResourceRoot, "Mail_Btn03_Off", Vector2.zero, emoji.sizeDelta);
            var number = emojis.TryGetValue(index, out var value) ? value + 1 : 0;
            Texture(emoji, "Emoji", ResourceRoot, $"emoji_{number:00}", Vector2.zero, new Vector2(24, 24));
            Hit(emoji, emoji.sizeDelta, () => ActivateLetterAction(() => OpenEmoji(index)));
        }

        public void OpenEmoji(int phrase)
        {
            if (phrase != selectedPhrase || phrase < 0) return;
            if (emojis.Remove(phrase)) { Render(); return; }
            ClearOverlay();
            emojiPreview = -1;
            overlay = CreateOverlay("Emoji Overlay", new Color(1, 1, 1, 0.2f), () =>
            {
                playUiSound?.Invoke(0x0100031bu);
                ClearOverlay();
            });
            var panel = Part(overlay, "Pts_Popup_Emoji", Vector2.zero);
            for (var i = 0; i < LovePlusFriendMailCallbackState.EmojiCount; i++)
            {
                var emoji = i;
                var item = Rect("Emoji " + i, panel, new Vector2(-80 + (i % 6) * 32, 29 - (i / 6) * 32), new Vector2(30, 30));
                Texture(item, "Icon", ResourceRoot, $"emoji_{i + 1:00}", Vector2.zero, new Vector2(26, 26));
                Hit(item, item.sizeDelta, () =>
                {
                    playUiSound?.Invoke(emojiPreview == emoji ? 0x0100031au : 0x01000319u);
                    SelectEmoji(emoji);
                });
            }
        }

        public void SelectEmoji(int index)
        {
            if (overlay == null || selectedPhrase < 0 || index < 0 || index >= LovePlusFriendMailCallbackState.EmojiCount) return;
            if (emojiPreview != index)
            {
                emojiPreview = index;
                var previous = overlay.Find("Emoji Preview");
                if (previous != null) Remove(previous.gameObject);
                // 2eabec binds Emoji_Name_%02d (index + 1) on the original
                // cursor layout. Its label position/size comes from BCLYT.
                var cursor = Part(overlay, "Pts_Emoji_Cursor",
                    new Vector2(-80 + index % 6 * 32, 29 - index / 6 * 32));
                cursor.name = "Emoji Preview";
                var hint = cursor.GetComponentsInChildren<LovePlusHighDefinitionUiRawImage>(true)
                    .First(value => value.name == "Pic_Emoji_Name");
                hint.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + $"Emoji_Name_{index + 1:00}");
                return;
            }
            emojis[selectedPhrase] = index;
            ClearOverlay();
            Render();
        }

        private void ToggleProtection()
        {
            var mail = Letter;
            if (mail == null) return;
            if (mail.IsLegacyRetained)
            {
                Information("这封旧版邮件被兼容保留。允许邮箱满时回收它吗？", () =>
                {
                    Box.ReleaseLegacyRetention(mail.Id);
                    persist?.Invoke("friend-mail-legacy-retention-released");
                    Render();
                });
                return;
            }
            if (!Box.SetProtected(mail.Id, !mail.IsProtected))
            {
                Information("已达到邮件保护数量上限。", null);
                return;
            }
            persist?.Invoke("friend-mail-protection-changed");
            Render();
        }

        private void RequestDelete()
        {
            var id = selectedMailId;
            if (Letter == null || Letter.IsProtected) return;
            Information("将删除邮件。确定吗？", () =>
            {
                var mail = Box.Mail.FirstOrDefault(value => value.Id == id);
                if (mail == null || mail.IsProtected) return;
                Box.Delete(id);
                persist?.Invoke("friend-mail-deleted");
                ShowInbox();
            }, useNativeButtonSound: true);
        }

        private void ShowSort()
        {
            ClearOverlay();
            overlay = CreateOverlay("Sort Overlay", new Color(1, 1, 1, 0.3f));
            var dialog = LovePlusInformationDialog.Create(overlay, font, "Sort", Vector2.zero, "排序方式");
            var choices = Part(dialog.transform, "Pts_Popup_Sort", new Vector2(0, 9),
                name => name != "Pic_PopTxt04" && name != "Pic_PopTxt05");
            var pendingSort = sortMode;
            var panes = choices.GetComponentsInChildren<RectTransform>(true);
            var selection = panes.First(value => value.name == "Pic_Box03_On");
            // BCLYT starts this pane hidden; the active sort selection enables
            // it at runtime (also visible in the original mailbox capture).
            selection.gameObject.SetActive(true);
            var rows = Enumerable.Range(1, 3).Select(index =>
                panes.First(value => value.name == $"Bod_{index:00}")).ToArray();
            var labels = new[] { "时间戳", "对方", "锁定" };
            selection.anchoredPosition = new Vector2(selection.anchoredPosition.x, rows[pendingSort].anchoredPosition.y);
            for (var i = 0; i < rows.Length; i++)
            {
                var index = i;
                var row = rows[i];
                Label(row, labels[i], Vector2.zero, row.sizeDelta, 12, TextAnchor.MiddleCenter);
                BindPressSound(Hit(row, row.sizeDelta, () =>
                {
                    playUiSound?.Invoke(0x0100031au);
                    pendingSort = index;
                    selection.anchoredPosition = new Vector2(selection.anchoredPosition.x, row.anchoredPosition.y);
                }));
            }
            dialog.ShowConfirmation(string.Empty,
                () => { sortMode = pendingSort; ClearOverlay(); Render(); },
                ClearOverlay, confirmLabel: "确定", cancelLabel: "取消");
            BindPressSound(dialog.ConfirmButton);
            BindPressSound(dialog.CancelButton);
        }

        private void Information(string message, Action action, bool useNativeButtonSound = false)
        {
            ClearOverlay();
            pendingOperation = action;
            overlay = CreateOverlay("Mail Confirmation", new Color(1, 1, 1, 0.3f));
            var owner = overlay;
            var dialog = LovePlusInformationDialog.Create(owner, font, "Mail Information", Vector2.zero);
            if (useNativeButtonSound) dialog.ConfigureSysPopupSounds(playUiSound);
            if (action == null) dialog.ShowAcknowledgement(message, () => Decide(true), "确定");
            else dialog.ShowConfirmation(message, () => Decide(true), () => Decide(false));

            void Decide(bool accepted)
            {
                if (overlay == owner && owner.gameObject.activeInHierarchy) ConfirmOperation(accepted);
            }
        }

        private static void FitSingleLineWithEllipsis(Text label, string fullText, float maxWidth)
        {
            if (label == null || string.IsNullOrEmpty(fullText) || label.preferredWidth <= maxWidth)
                return;
            var low = 0;
            var high = fullText.Length;
            var best = "…";
            while (low <= high)
            {
                var mid = (low + high) / 2;
                if (mid > 0 && mid < fullText.Length && char.IsHighSurrogate(fullText[mid - 1]))
                    mid--;
                var candidate = fullText.Substring(0, mid).TrimEnd() + "…";
                label.text = candidate;
                if (label.preferredWidth <= maxWidth)
                {
                    best = candidate;
                    low = (mid < fullText.Length && char.IsHighSurrogate(fullText[mid])) ? mid + 2 : mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }
            label.text = best;
        }

        private string Body(LovePlusFriendMail mail)
        {
            if (mail.NativeMailId <= 0) return "此旧版邮件未保存正文编号。";
            var body = mail.Direction == LovePlusFriendMailDirection.Outgoing
                ? textCatalog.ResolveOutgoing(mail.GirlSelector, mail.NativeMailId)
                : LovePlusGeneratedMailReceiver.IsGenerated(mail.NativeMailId)
                    ? mail.RebuildGeneratedBody() : textCatalog.ResolveIncoming(mail.GirlSelector, mail.NativeMailId);
            return textCatalog.ResolveMailDisplay(
                body,
                mail.GirlSelector,
                CallingName(mail.GirlSelector, mail),
                IsLoverAtReceipt(mail),
                session.StoryMode.Profile,
                session.ScenarioState,
                session.Progression.LoverMode,
                mail);
        }

        private bool IsLoverAtReceipt(LovePlusFriendMail mail)
        {
            if (mail == null) return IsLover && selectedGirl == session.Progression.LoverMode.GirlId;
            if (mail.NativeLoverAtReceipt.HasValue) return mail.NativeLoverAtReceipt.Value;
            if (LovePlusOriginal3dsSaveImporter.TryReadOriginalMailMetadata(session.ScenarioState, mail, out var meta))
                return meta.LoverAtReceipt;
            return IsLover && mail.GirlSelector == session.Progression.LoverMode.GirlId;
        }

        private string FormatMailDate(LovePlusFriendMail mail)
        {
            if (mail.HasNativeTimestamp)
                return $"{mail.NativeMonth.Value:D2}/{mail.NativeDay.Value:D2} {mail.NativeHour.Value:D2}:{mail.NativeMinute.Value:D2}";
            if (LovePlusOriginal3dsSaveImporter.TryReadOriginalMailMetadata(session.ScenarioState, mail, out var meta) &&
                meta.Month is >= 1 and <= 12 && meta.Day is >= 1 and <= 31 && meta.Hour <= 23 && meta.Minute <= 59)
                return $"{meta.Month:D2}/{meta.Day:D2} {meta.Hour:D2}:{meta.Minute:D2}";
            return catalog.undatedLabel;
        }

        private LovePlusFriendMail FindThreadPeer(LovePlusFriendMail mail)
        {
            if (mail == null) return null;
            if (mail.Direction == LovePlusFriendMailDirection.Incoming)
                return Box.Mail.FirstOrDefault(other =>
                    other.Direction == LovePlusFriendMailDirection.Outgoing &&
                    other.ParentSequence != 0 && other.ParentSequence == mail.NativeSequence &&
                    other.GirlSelector == mail.GirlSelector);
            if (mail.ParentSequence == 0) return null;
            return Box.Mail.FirstOrDefault(other =>
                other.Direction == LovePlusFriendMailDirection.Incoming &&
                other.NativeSequence == mail.ParentSequence &&
                other.GirlSelector == mail.GirlSelector);
        }

        private bool HasAttachment(LovePlusFriendMail mail)
        {
            if (mail == null || mail.Direction != LovePlusFriendMailDirection.Incoming) return false;
            if (mail.NativeHasAttachment) return true;
            return LovePlusOriginal3dsSaveImporter.TryReadOriginalMailMetadata(session.ScenarioState, mail, out var meta) &&
                (meta.Flags & 0x20) != 0;
        }

        private LovePlusPhotoAlbumEntry ResolveAttachment(LovePlusFriendMail mail) =>
            HasAttachment(mail) ? resolvePhotoAttachment?.Invoke(mail) : null;

        private void ShowAttachmentOverlay(LovePlusPhotoAlbumEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.ImagePath) || !File.Exists(entry.ImagePath))
            {
                Information("未找到该邮件的照片附件文件。", null);
                return;
            }
            ClearOverlay();
            var bytes = File.ReadAllBytes(entry.ImagePath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(bytes))
            {
                if (Application.isPlaying) Destroy(tex); else DestroyImmediate(tex);
                Information("无法读取该照片附件。", null);
                return;
            }
            attachmentPreviewTexture = tex;
            overlay = CreateOverlay("Attachment Overlay", new Color(0, 0, 0, 0.72f), () =>
            {
                playUiSound?.Invoke(0x0100031bu);
                ClearOverlay();
            });
            var frame = Rect("Attachment Frame", overlay, new Vector2(0, 8), new Vector2(216, 260));
            Rounded(frame, "Border", Vector2.zero, frame.sizeDelta, 8, Color.white);
            Rounded(frame, "Bg", Vector2.zero, new Vector2(210, 254), 6, new Color32(28, 30, 34, 255));
            var maxW = 196f;
            var maxH = 216f;
            var aspect = tex.height > 0 ? (float)tex.width / tex.height : 1f;
            var drawW = maxW;
            var drawH = drawW / Mathf.Max(0.1f, aspect);
            if (drawH > maxH) { drawH = maxH; drawW = drawH * aspect; }
            var photoRect = Rect("Attachment Photo", frame, new Vector2(0, 8), new Vector2(drawW, drawH));
            var raw = photoRect.gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.raycastTarget = false;
            var close = LovePlusTexturedButton.CreateArced(overlay, font, "关闭附件", "关闭", Vector2.zero,
                arcOnRight: true, onClick: () => { playUiSound?.Invoke(0x0100031bu); ClearOverlay(); });
            BindPressSound(close);
            var closeRect = (RectTransform)close.transform;
            closeRect.anchorMin = closeRect.anchorMax = closeRect.pivot = new Vector2(0, 0);
            closeRect.anchoredPosition = Vector2.zero;
        }

        private int SenderSelector(LovePlusFriendMail mail) =>
            mail.Direction == LovePlusFriendMailDirection.Outgoing
                ? mail.GirlSelector
                : mail.NativeMailId > 0
                    ? nativeCatalog.Condition(mail.NativeMailId).SenderSelector(mail.GirlSelector)
                    : mail.GirlSelector; // Legacy records without an original ID retain their saved label.

        private string CallingName(int girl, LovePlusFriendMail mail = null)
        {
            var profile = session.StoryMode.Profile;
            var kind = mail?.NativePlayerNameType ?? 0;
            var code = mail?.NativePlayerNameCode ?? Math.Max(0, profile.FamilyNameReadingCode);
            if (mail == null && IsLover && girl == session.Progression.LoverMode.GirlId &&
                LovePlusLoverPlayerNameSession.TryReadCurrent(session.ScenarioState, out var currentKind, out var currentCode))
            {
                kind = currentKind;
                code = currentCode;
            }
            return textCatalog.ResolvePlayerCallingName(profile.FamilyName, profile.GivenName,
                profile.FamilyNameReading, profile.GivenNameReading, girl, kind, code);
        }

        private void ClearOverlay()
        {
            if (overlay != null) Remove(overlay.gameObject);
            overlay = null;
            if (attachmentPreviewTexture != null)
            {
                if (Application.isPlaying) Destroy(attachmentPreviewTexture);
                else DestroyImmediate(attachmentPreviewTexture);
                attachmentPreviewTexture = null;
            }
        }

        private void OnDestroy()
        {
            if (attachmentPreviewTexture != null)
            {
                if (Application.isPlaying) Destroy(attachmentPreviewTexture);
                else DestroyImmediate(attachmentPreviewTexture);
                attachmentPreviewTexture = null;
            }
        }
        private RectTransform CreateOverlay(string name, Color color, Action outside = null)
        {
            var root = Rect(name, transform, Vector2.zero, Vector2.zero);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            var blocker = Rect("Modal Input Blocker", root, Vector2.zero, Vector2.zero);
            blocker.anchorMin = Vector2.zero;
            blocker.anchorMax = Vector2.one;
            var image = blocker.gameObject.AddComponent<Image>();
            image.color = color;
            // Cover the entire phone, not only the native 240x320 center.
            // A modal must also block the long-screen footer beneath it.
            if (outside != null)
            {
                var button = blocker.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.onClick.AddListener(() => outside());
            }
            return root;
        }
        private static void Remove(GameObject value) { value.SetActive(false); if (Application.isPlaying) Destroy(value); else DestroyImmediate(value); }
        private LovePlusIconMenuItem MenuButton(string layout, float y, Action action)
        {
            var suffix = layout == "Pts_MailBtn00" ? "jyusin" : layout == "Pts_MailBtn03" ? "chak" : "shinki";
            var item = LovePlusIconMenuItem.CreateTelephone(pageRoot, font, layout,
                layout == "Companion Mail" ? (CompanionUnread ? "L TALK · 新" : "L TALK") : suffix == "jyusin" ? "收件箱" : suffix == "chak" ? "铃声设定" : "写邮件",
                LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + "mail_icon_" + suffix + "_RGBA4"),
                new Vector2(0, y), () =>
                {
                    if (LovePlusMenuSlide.IsPlaying(pageRoot)) return;
                    playUiSound?.Invoke(0x0100031au);
                    if (suffix == "chak" || layout == "Companion Mail") action();
                    else LovePlusMenuSlide.Play<LovePlusIconMenuItem>(pageRoot, action);
                });
            BindPressSound(item);
            item.Label.fontSize = item.Label.resizeTextMaxSize = 14;
            item.SetIconScale(.85f);
            // The write-mail glyph reads high inside the badge.
            if (suffix == "shinki")
                item.IconTransform.anchoredPosition += new Vector2(-.5f, -2f);
            return item;
        }
        private void BindPressSound(Button button) =>
            LovePlusButtonPressSound.Bind(button, () => playUiSound?.Invoke(0x01000319u));
        private Button Footer(string label, bool right, Action action, string name = null)
        {
            var button = LovePlusTexturedButton.CreateArced(pageRoot, font, name ?? label,
                label, Vector2.zero, arcOnRight: !right, onClick: () =>
                {
                    playUiSound?.Invoke(right ? 0x0100031au : 0x0100031bu);
                    action();
                });
            BindPressSound(button);
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(right ? 1 : 0, 0);
            rect.anchoredPosition = Vector2.zero;
            return button;
        }

        private RectTransform Part(Transform parent, string name, Vector2 position, Func<string, bool> include = null)
        {
            var layout = catalog.layouts.First(value => value.name == name).layout;
            var root = Rect(name, parent, position, new Vector2(layout.canvas_width, layout.canvas_height));
            var panes = new Dictionary<string, RectTransform>();
            foreach (var pane in layout.panes)
            {
                var owner = panes.TryGetValue(pane.parent ?? string.Empty, out var found) ? found : root;
                var rect = Rect(pane.name, owner, new Vector2(pane.x, pane.y), new Vector2(pane.width, pane.height));
                rect.localEulerAngles = new Vector3(0, 0, pane.rotation_z);
                rect.localScale = new Vector3(pane.scale_x, pane.scale_y, 1);
                panes[pane.name] = rect;
                rect.gameObject.SetActive(pane.visible && pane.alpha > 0 && (include == null || include(pane.name)));
                if (pane.type != "pic1" || string.IsNullOrEmpty(pane.default_texture)) continue;
                var image = rect.gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
                image.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(ResourceRoot + Path.GetFileNameWithoutExtension(pane.default_texture));
                image.color = new Color(pane.color_r / 255f, pane.color_g / 255f, pane.color_b / 255f, pane.alpha / 255f);
                image.raycastTarget = false;
            }
            return root;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var result = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            result.SetParent(parent, false);
            result.anchoredPosition = position;
            result.sizeDelta = size;
            return result;
        }
        private RawImage AddUnreadBadge(Transform parent, Vector2 position)
        {
            var badge = Texture(parent, "NEW", "LovePlusDemo/UI/Myroom/", "common_icon_new_RGBA4",
                position, new Vector2(26, 12));
            unreadBadges.Add(badge);
            return badge;
        }

        private void Update()
        {
            if (unreadBadges.Count == 0) return;
            const float period = 1.6f;
            unreadBlinkTime = (unreadBlinkTime + Time.unscaledDeltaTime) % period;
            var alpha = .7f + .3f * Mathf.Cos(2f * Mathf.PI * unreadBlinkTime / period);
            foreach (var badge in unreadBadges) badge.color = new Color(1f, 1f, 1f, alpha);
        }

        private static RawImage Texture(Transform parent, string name, string prefix, string resource, Vector2 position, Vector2 size)
        {
            var image = Rect(name, parent, position, size).gameObject.AddComponent<LovePlusHighDefinitionUiRawImage>();
            image.texture = LovePlus.Content.LovePlusResources.Load<Texture2D>(prefix + resource);
            image.raycastTarget = false;
            if (image.texture == null) image.gameObject.SetActive(false);
            return image;
        }
        private static void Solid(Transform parent, string name, Vector2 position, Vector2 size, Color color)
        {
            Rect(name, parent, position, size).gameObject.AddComponent<Image>().color = color;
        }
        private Text Label(Transform parent, string value, Vector2 position, Vector2 size, int fontSize, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var text = Rect("Text", parent, position, size).gameObject.AddComponent<Text>();
            text.text = value;
            LovePlusFonts.Bind(text, font);
            text.fontSize = fontSize;
            text.color = Ink;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }
        private static Button Hit(RectTransform parent, Vector2 size, Action action)
        {
            var rect = Rect("Touch", parent, Vector2.zero, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(1, 1, 1, 0.001f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() =>
            {
                if (button.IsActive() && button.IsInteractable()) action();
            });
            return button;
        }
    }
}
