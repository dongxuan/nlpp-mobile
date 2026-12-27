using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Context = LovePlus.Scenario.LovePlusCompanionContext;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        LovePlusPhoneConversation phone;
        bool direct, closing, sendPressed;
        Action seen;
        internal Func<bool, bool, string> PlaceCall;
        int renderedVersion;
        RectTransform desktop, talkTop, composeBar;
        InputField input;
        Text sendCaption;
        DateTime desktopMinute;
        float slideStart;
        Text talkTitle;
        Texture2D portrait;
        static readonly Color Coral = new Color32(240, 94, 126, 255);
        static readonly Color Mint = new Color32(177, 239, 223, 255);

        static RectTransform Round(Transform parent, string name, float x, float top, float w, float h,
            Color color, float radius, Action action = null, bool bottom = false)
        {
            var rect = Box(parent, name, x, top, w, h, Color.clear, bottom);
            var shape = rect.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            shape.color = color;
            shape.Configure(radius);
            shape.raycastTarget = action != null;
            if (action != null)
            {
                var button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = shape;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => action());
            }
            return rect;
        }

        internal static GameObject RoomIcon(Transform parent, Action open)
        {
            var tile = Round(parent, "TOWANO Phone", -6, 0, 35, 28, Color.white, 12, open);
            Round(tile, "Phone", 11, 3, 13, 22, Accent, 3);
            Round(tile, "Glass", 12.5f, 5, 10, 15, Mint, 1);
            Round(tile, "Home", 16.5f, 21, 2, 2, Color.white, 1);
            var badge = Round(tile, "Unread", 22, 1, 7, 7, Coral, 4).gameObject;
            badge.SetActive(false);
            return badge;
        }

        internal void BindPhone(LovePlusPhoneConversation session, bool fromMail, Action read)
        {
            phone = session;
            direct = fromMail;
            seen = read;
            slideStart = Time.unscaledTime;
            if (Application.isPlaying) frame.anchoredPosition = Vector2.down * safe.rect.height;
        }

        void StartPhone()
        {
            phone.History = history;
            phone.Pending = pending;
            phone.Girl = girl;
            phone.Sender = slot + "/" + girl;
            phone.StorageError |= storageError;
            phone.Unread |= history.turns.Any(t => t.repliedAt != null && t.seenAt == null);
            try
            {
                portrait = LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Mail/" +
                    new[] { "FaceIcon_M01", "FaceIcon_R01", "FaceIcon_N01" }[girl]);
            }
            catch (Exception) { portrait = null; }
            talkTop = Box(frame, "L TALK", 0, 0, Width, 35, Color.white);
            Label(Round(talkTop, "Desktop", 5, 3, 44, 29, Tint, 14, Desktop), "桌面", 10, Accent, TextAnchor.MiddleCenter);
            talkTitle = Label(talkTop, person, 13, Ink, TextAnchor.MiddleCenter);
            Label(Round(talkTop, "查看聊天记录", 150, 3, 38, 29, Tint, 14, () => HistoryPage(0)),
                "记录", 10, Accent, TextAnchor.MiddleCenter);
            Label(Round(talkTop, "Fold", 191, 3, 44, 29, Tint, 14, Fold), "收起", 10, Accent, TextAnchor.MiddleCenter);
            composeBar = Box(frame, "Composer", 0, 0, Width, 46, Color.white, true);
            var field = Round(composeBar, "Chat input", 6, 6, 174, 34, Paper, 12);
            field.GetComponent<LovePlusRoundedRectGraphic>().raycastTarget = true;
            input = Field(field, "发消息…", phone.Draft ?? "", 500);
            input.targetGraphic = field.GetComponent<LovePlusRoundedRectGraphic>();
            input.lineType = InputField.LineType.MultiLineNewline;
            // Keep the IME but use the chat composer instead of Unity's second edit bar.
            input.shouldHideMobileInput = true;
            input.onValueChanged.AddListener(value =>
            {
                if (RevertingDraft(input)) return;
                phone.Draft = value;
                ResizeComposer(value);
            });
            input.onEndEdit.AddListener(_ =>
            {
                if (input.text == (phone.Draft ?? "")) return;
                input.SetTextWithoutNotify(phone.Draft ?? "");
                ResizeComposer(input.text);
            });
            sendCaption = Label(Round(composeBar, "Send", 184, 6, 50, 34, Accent, 13, SendMessageLine),
                "发送", 11, Color.white, TextAnchor.MiddleCenter);
            // InputField may dismiss the IME on pointer down. Hold the button in
            // place until Unity has dispatched the release, including mouse input.
            var trigger = sendCaption.transform.parent.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            void Track(UnityEngine.EventSystems.EventTriggerType type, bool down)
            {
                var entry = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = type };
                entry.callback.AddListener(_ => sendPressed = down);
                trigger.triggers.Add(entry);
            }
            Track(UnityEngine.EventSystems.EventTriggerType.PointerDown, true);
            Track(UnityEngine.EventSystems.EventTriggerType.PointerUp, false);
            if (direct) Talk(); else Desktop();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject keyboardProbe;
        bool probeFailed;
#endif
        // uGUI copies the closing Android keyboard's text BEFORE it sets
        // wasCanceled, then emits the original text a second time.
        static bool RevertingDraft(InputField field) =>
            (field.wasCanceled && !field.isFocused) ||
            field.touchScreenKeyboard?.status is TouchScreenKeyboard.Status.Canceled or TouchScreenKeyboard.Status.LostFocus;

        void ReleaseKeyboard()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            keyboardProbe?.Dispose();
            keyboardProbe = null;
#endif
        }

        float KeyboardTop(float unityHeight, InputField field)
        {
            if (!field.isFocused)
            {
                ReleaseKeyboard();
                return 0;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!probeFailed)
            {
                try
                {
                    if (keyboardProbe == null)
                    {
                        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                        using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                        keyboardProbe = new AndroidJavaObject("dev.loveplus.content.CompanionKeyboard", activity);
                    }
                    var fraction = keyboardProbe.Call<float>("sample");
                    if (fraction >= 0) return fraction * Screen.height;
                }
                catch (AndroidJavaException)
                {
                    probeFailed = true;
                    ReleaseKeyboard();
                }
            }
#endif
            return unityHeight;
        }

        void FitTalk(float scale, float unityHeight)
        {
            // The game uses a screen-space overlay. Intersect with the actual
            // safe rect so neither the cutout nor the gesture inset is counted twice.
            var bottom = safe.TransformPoint(new Vector3(0, safe.rect.yMin)).y;
            var top = safe.TransformPoint(new Vector3(0, safe.rect.yMax)).y;
            var keyboard = KeyboardTop(unityHeight, input);
            // Deselect happens on pointer down, before the Send click on release.
            if (sendPressed || (!input.isFocused && Input.touchCount > 0)) return;
            LayoutTalk(scale, top, bottom, keyboard);
        }

        void LayoutTalk(float scale, float top, float bottom, float keyboard)
        {
            if (top <= bottom) return;
            var visible = Mathf.Clamp01((top - Mathf.Max(bottom, keyboard)) / (top - bottom));
            var height = safe.rect.height * visible;
            // Only shrink the whole panel if even the header and composer cannot fit.
            scale = Mathf.Min(scale, Mathf.Max(.01f, height / 150));
            var size = new Vector2(Width, height / scale);
            if (frame.sizeDelta == size && Mathf.Approximately(frame.localScale.x, scale)) return;
            bool atEnd = AtChatEnd();
            frame.localScale = Vector3.one * scale;
            frame.sizeDelta = size;
            if (atEnd) FollowChatEnd();
        }

        bool AtChatEnd() => body.rect.height - body.anchoredPosition.y <= scroll.viewport.rect.height + 2;

        void FollowChatEnd()
        {
            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 0;
        }

        void ResizeComposer(string value)
        {
            if (page != Page.Talk) return;
            var label = input.textComponent;
            var settings = label.GetGenerationSettings(new Vector2(label.rectTransform.rect.width, 0));
            var textHeight = label.cachedTextGeneratorForLayout.GetPreferredHeight(value, settings) / label.pixelsPerUnit;
            var h = Mathf.Clamp(Mathf.Ceil(textHeight) + 12, 34, 76);
            if (scroll.viewport.offsetMin.y == h + 16 && composeBar.sizeDelta.y == h + 12) return;
            bool atEnd = AtChatEnd();
            ((RectTransform)input.transform).sizeDelta = new Vector2(174, h);
            composeBar.sizeDelta = new Vector2(Width, h + 12);
            ((RectTransform)sendCaption.transform.parent).anchoredPosition = new Vector2(184, -(h - 34) / 2 - 6);
            scroll.viewport.offsetMin = new Vector2(10, h + 16);
            if (atEnd) FollowChatEnd();
        }

        void PhonePage(Page next)
        {
            if (next != Page.Talk) { sendPressed = false; ReleaseKeyboard(); }
            if (desktop != null) desktop.gameObject.SetActive(next == Page.Desktop);
            talkTop.gameObject.SetActive(next == Page.Talk);
            composeBar.gameObject.SetActive(next == Page.Talk);
            scroll.gameObject.SetActive(next != Page.Desktop);
            left.gameObject.SetActive(next != Page.Talk && next != Page.Desktop);
            status.transform.parent.gameObject.SetActive(next != Page.Talk && next != Page.Desktop);
        }

        void Fold()
        {
            if (closing) return;
            if (!Application.isPlaying) { Close(); return; }
            slideStart = Time.unscaledTime;
            closing = true;
            frame.gameObject.AddComponent<CanvasGroup>().interactable = false;
        }

        void PhoneUpdate()
        {
            float p = Mathf.Clamp01((Time.unscaledTime - slideStart) / .21f);
            var offset = Mathf.SmoothStep(0, 1, closing ? p : 1 - p);
            frame.anchoredPosition = Vector2.down * (safe.rect.height * offset);
            GetComponent<Image>().color = Color.Lerp(Paper, Color.clear, offset);
            if (closing) { if (p == 1) Close(); return; }
            if (page == Page.Desktop && (renderedVersion != phone.Version || desktopMinute != Minute(Now))) Desktop();
            if (page == Page.Talk)
            {
                if (renderedVersion != phone.Version) Timeline();
                else UpdateTyping();
            }
        }

        static DateTime Minute(DateTime now) => now.Date.AddHours(now.Hour).AddMinutes(now.Minute);

        void Desktop()
        {
            if (desktop != null)
            {
                desktop.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(desktop.gameObject); else DestroyImmediate(desktop.gameObject);
            }
            Begin(Page.Desktop, "", null);
            desktop = Rect(frame, "TOWANO");
            Fill(desktop);
            var now = Now;
            desktopMinute = Minute(now);
            renderedVersion = phone.Version;
            bool night = now.Hour < 6 || now.Hour >= 18;
            var sky = night ? new Color32(50, 65, 104, 255) : new Color32(194, 238, 243, 255);
            var lettering = night ? Color.white : Ink;
            desktop.gameObject.AddComponent<Image>().color = sky;
            Label(Box(desktop, "Brand", 0, 12, Width, 14, Color.clear), "T O W A N O", 9, lettering, TextAnchor.MiddleCenter);
            Label(Box(desktop, "Time", 0, 33, Width, 47, Color.clear),
                now.ToString("HH:mm"), 36, lettering, TextAnchor.MiddleCenter);
            Label(Box(desktop, "Day", 0, 79, Width, 18, Color.clear),
                now.ToString("M 月 d 日") + "    星期" + "日一二三四五六"[(int)now.DayOfWeek], 11, lettering, TextAnchor.MiddleCenter);
            // All wallpaper and icons are drawn locally in canvas units.
            var art = Rect(desktop, "Sky");
            Fill(art);
            art.offsetMin = new Vector2(0, 168);
            art.offsetMax = new Vector2(0, -101);
            art.gameObject.AddComponent<RectMask2D>();
            Round(art, "Sun", 160, 16, 43, 43, new Color32(255, 236, 162, 255), 22);
            if (night) Round(art, "Shadow", 150, 8, 39, 39, sky, 20);
            for (int i = 0; i < 9; i++)
            {
                int x = 10 + i * 89 % 218, top = 7 + i * 41 % 92;
                Round(art, "Cross", x, top, 7, 2, Color.white, 1);
                Round(art, "Cross", x + 2.5f, top - 2.5f, 2, 7, Color.white, 1);
            }
            var cloud = new Color(1, 1, 1, .86f);
            Round(art, "Cloud", 22, 26, 67, 12, cloud, 6);
            Round(art, "Cloud", 36, 13, 23, 23, Color.white, 12);
            Round(art, "Cloud", 50, 19, 19, 18, Color.white, 9);
            Round(art, "Hill", -85, -175, 305, 245, night ? new Color32(66, 95, 135, 255) : Mint, 121, bottom: true);
            Round(art, "Hill", 78, -145, 260, 232, night ? new Color32(78, 122, 153, 255) :
                new Color32(155, 220, 213, 255), 116, bottom: true);
            var unread = phone.Unread || (options.Greet && history.life.HasUnread(Today));
            string note = unread ? "收到了新消息" : phone.Error != null ? "有消息未送达" :
                phone.Outbox.Count > 0 ? "等她回消息" : "和她聊聊今天吧";
            var card = Round(desktop, "Contact", 14, 145, PlaceCall == null ? 212 : 159, 44, Color.white, 16, Talk, true);
            Avatar(card, 9, 7, 30);
            Label(Box(card, "Name", 46, 4, 108, 18, Color.clear), person, 12, Ink, TextAnchor.MiddleLeft);
            Label(Box(card, "Note", 46, 21, 108, 18, Color.clear), note, 10, Muted, TextAnchor.MiddleLeft);
            if (PlaceCall != null) Label(Round(desktop, "Call", 177, 145, 49, 44, Color.white, 16, CallPage, true),
                "视频", 11, Ink, TextAnchor.MiddleCenter);
            Round(desktop, "Dock", 14, 47, 212, 86, new Color(1, 1, 1, .85f), 20, bottom: true);
            var talk = App("L TALK", options.Record ? 28 : 57, Accent, Talk);
            Round(talk, "Bubble", 8, 9, 28, 21, Color.white, 9);
            Round(talk, "Tail", 12, 24, 6, 9, Color.white, 2);
            for (int i = 0; i < 3; i++) Round(talk, "Dot", 14 + i * 6, 18, 3, 3, Accent, 2);
            if (unread) Round(talk, "Badge", 35, -2, 11, 11, Coral, 6);
            var album = App("共同回忆", options.Record ? 98 : 139, Coral, Memories);
            Round(album, "Paper", 10, 8, 24, 28, Color.white, 4);
            Round(album, "Spine", 13, 8, 2, 28, new Color32(255, 199, 207, 255), 1);
            Round(album, "Heart", 18, 17, 8, 8, Coral, 4);
            Round(album, "Heart", 23, 17, 8, 8, Coral, 4);
            var tip = Round(album, "Heart", 20, 19, 9, 9, Coral, 1);
            tip.pivot = Vector2.one * .5f;
            tip.anchoredPosition = new Vector2(24.5f, -23);
            tip.localRotation = Quaternion.Euler(0, 0, 45);
            if (options.Record)
            {
                var calendar = App("约定", 168, new Color32(209, 122, 53, 255), Notebook);
                calendar.name = "Planner";
                Round(calendar, "Paper", 8, 9, 28, 28, Color.white, 5);
                var binding = new Color32(255, 225, 178, 255);
                Round(calendar, "Binding", 13, 6, 3, 8, binding, 2);
                Round(calendar, "Binding", 28, 6, 3, 8, binding, 2);
                Label(Box(calendar, "Date", 8, 13, 28, 22, Color.clear), now.Day.ToString(), 15,
                    new Color32(158, 78, 27, 255), TextAnchor.MiddleCenter);
            }
            Label(Round(desktop, "Fold", 77, 8, 86, 30, Color.white, 15, Fold, true),
                "收起", 11, Ink, TextAnchor.MiddleCenter);
        }

        void CallPage()
        {
            Begin(Page.Call, person + " · 通话", null);
            Row("在主页「游戏设置 → AI 陪伴 → 语音与视频通话」分别开启通话功能。", Muted);
            Row("视频使用游戏内角色画面，通话不会调用摄像头。启用语音需要独立语音配置。按住说话会把录音交给腾讯云识别，日语台词会发给配音服务。", Muted);
            Link("视频通话", () => StartPhoneCall(true));
            Link("视频通话 · 开启语音", () => StartPhoneCall(true, true));
            Link("语音通话", () => StartPhoneCall(false, true));
        }

        void StartPhoneCall(bool video, bool speech = false)
        {
            if (!current()) { Close(); return; }
            if (PlaceCall == null)
            {
                status.text = "当前无法发起通话。";
                return;
            }
            var error = PlaceCall(video, speech);
            if (error == null) Close();
            else status.text = error;
        }

        RectTransform App(string title, int x, Color color, Action open)
        {
            var tile = Round(desktop, title, x, 78, 44, 44, color, 13, open, true);
            Label(Box(tile, "Title", -4, 45, 52, 21, Color.clear), title, 10, Ink, TextAnchor.MiddleCenter);
            return tile;
        }

        void Avatar(Transform parent, float x, float top, float size)
        {
            var icon = Round(parent, "Avatar", x, top, size, size, Tint, size / 2);
            if (portrait == null) Label(icon, person.Substring(0, 1), 11, Accent, TextAnchor.MiddleCenter);
            else
            {
                var face = Box(icon, "Face", 1, 0, size - 2, size, Color.clear).gameObject.AddComponent<RawImage>();
                face.texture = portrait;
                face.raycastTarget = false;
            }
        }

        LovePlus.Scenario.LovePlusCompanionWorld.Plan upcoming;

        void Talk()
        {
            Begin(Page.Talk, person, null);
            ResizeComposer(input.text);
            MarkGreetingRead();
            upcoming = Private && options.World && history.life.notes.Any(n => n.Dated && !n.done && !n.tentative)
                ? ReadWorld().PlansFor(history.life, history.events).FirstOrDefault(p => p.choices.Count > 0)
                : null;
            Timeline();
        }

        void UpdateTyping()
        {
            string title = phone.Typing ? "正在输入…" : person;
            if (talkTitle.text == title) return;
            talkTitle.fontSize = phone.Typing ? 10 : 13;
            talkTitle.text = title;
        }

        void Timeline()
        {
            UpdateTyping();
            ClearRows();
            renderedVersion = phone.Version;
            sendCaption.text = phone.Error != null ? "查看" : "发送";
            var canSend = phone.Error != null || (phone.Ready && phone.Authorized);
            sendCaption.transform.parent.GetComponent<Button>().interactable = canSend;
            sendCaption.transform.parent.GetComponent<LovePlusRoundedRectGraphic>().color = canSend ? Accent : Muted;
            var lines = new List<(string at, int order, string text, bool mine, bool read)>();
            void Add(string at, string text, bool mine = false, bool read = true)
            {
                if (!string.IsNullOrWhiteSpace(text)) lines.Add((at ?? "", lines.Count, text, mine, read));
            }
            foreach (var turn in history.turns.Skip(Math.Max(0, history.turns.Count - 30)))
            {
                if (turn.parts == null) Add(null, turn.sent, true);
                else for (int i = 0; i < turn.parts.Length; i++) Add(turn.sentAt[i], turn.parts[i], true);
                Add(turn.ackAt, turn.acknowledgement);
                var reply = turn.Reply;
                if (reply.Length == 0) continue;
                if (turn.repliedAt == null) Add(null, reply);
                else
                {
                    var parts = reply.Split(new[] { '\n' }, 3, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                        Add(turn.bubbleAt?.Length == parts.Length ? turn.bubbleAt[i] : turn.repliedAt, parts[i].Trim());
                }
            }
            if (options.Greet && options.Record && history.life.greetingDay == Today)
                Add(Today, history.life.greeting);
            if (options.Greet && options.Record)
                foreach (var letter in history.life.letters) Add(letter.at, letter.text);
            for (int i = 0; i < phone.Outbox.Count; i++)
                Add(phone.Outbox[i].Time, phone.Outbox[i].Text, true, i < phone.ReadCount);
            Add(phone.AckAt, phone.Acknowledgement);
            foreach (var line in phone.Incoming) Add(line.Time, line.Text);
            string lastDate = null;
            foreach (var line in lines.OrderBy(l => l.at, StringComparer.Ordinal).ThenBy(l => l.order))
            {
                if (line.at.Length >= 10 && lastDate != line.at.Substring(0, 10))
                {
                    lastDate = line.at.Substring(0, 10);
                    Label(Box(body, "Date", 0, y, Inner, 20, Color.clear),
                        lastDate == Today ? "今天" : lastDate, 9, Muted, TextAnchor.MiddleCenter);
                    y += 24;
                }
                Bubble(line.text, line.mine, line.read, line.at.Length >= 16 ? line.at.Substring(11, 5) : "");
            }
            if (lines.Count == 0) Row("和" + person + "说点什么吧。", Muted);
            if (PhoneNotice != null) Row(PhoneNotice, Accent);
            if (phone.Error != null) Link(Unreadable ? "回复无法显示，点此查看" : "！  消息未送达，点此查看", Failure);
            if (phone.StorageError) Row("本地保存失败，消息暂时只在本次游戏中可见。", Rose);
            if (!phone.Ready || !phone.Authorized) Row(SetupHint, Muted);
            if (phone.Suggestion != null && phone.OfferedAt.Date == Now.Date &&
                Now >= phone.OfferedAt && (Now - phone.OfferedAt).TotalMinutes < 30)
            {
                sentPlan = phone.Suggestion;
                offeredNote = null;
                choices = sentPlan?.Ideas;
                offered = sentPlan?.Suggestion;
                offeredText = phone.OfferedText;
                sentStamp = Stamp();
                if (offered != null) Link("商量一下 · " + offered.label, Invitation);
                ShowPromiseDraft();
            }
            else if (MindEnabled && options.Greet && history.life.invitation != null &&
                history.life.greetingDay == Today && Now.Ticks >= history.life.lastContact &&
                Now.Ticks - history.life.lastContact <= TimeSpan.TicksPerHour * 4 && navigate != null)
            {
                var route = history.life.invitation;
                Link(route == "game" ? "一起玩一局" : "一起挑个日子", () =>
                {
                    offeredNote = null;
                    var live = ReadWorld();
                    var source = history.life.letters.LastOrDefault()?.source;
                    int? spot = null;
                    if (source?.StartsWith("self.", StringComparison.Ordinal) == true)
                    {
                        var wish = history.life.self?.items.FirstOrDefault(i => "self." + i.id == source);
                        if (!options.CanReflect(history) || wish == null || !wish.Visible(live.now) ||
                            Scenario.LovePlusCompanionSelf.Destination(live, wish.spot) == null)
                        { PhoneNotice = "这次提议已不适用，换个时间再商量吧。"; Talk(); return; }
                        spot = wish.spot;
                    }
                    offeredText = spot.HasValue ? live.places.First(p => p.spot == spot).name : "约会";
                    choices = live.Ideas(offeredText).Where(i => i.route == route && (!spot.HasValue || i.spot == spot)).ToList();
                    offered = choices.FirstOrDefault();
                    history.life.invitation = null;
                    StoreLife();
                    if (offered == null) { PhoneNotice = "现在没有合适的安排。"; Talk(); return; }
                    sentStamp = Stamp();
                    Invitation();
                });
            }
            else if (upcoming != null && Private && options.World && upcoming.choices[0].when > Now)
            {
                Row("我们说好的事 · " + upcoming.note.target + "\n" + upcoming.note.text, Ink, 11, Color.white);
                Link("商量一下 · " + upcoming.choices[0].label, () => ChoosePlan(upcoming));
            }
            body.sizeDelta = new Vector2(Inner, y);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 0;
            var unread = history.turns.Where(t => t.repliedAt != null && t.seenAt == null).ToArray();
            if (unread.Length != 0)
            {
                var at = LovePlusPhoneConversation.Stamp(Now);
                foreach (var turn in unread) turn.seenAt = at;
                if (key != null && !storageError)
                    try { journal.MarkSeen(slot, girl, key, unread.Select(t => t.id).ToArray(), at); }
                    catch (Exception) { phone.StorageError = true; }
            }
            phone.Unread = false;
            seen();
        }

        void Bubble(string text, bool mine, bool read, string at)
        {
            if (!mine) Avatar(body, 0, y, 24);
            var bubble = Round(body, mine ? "Outgoing" : "Incoming", 0, y, 156, 26,
                mine ? Mint : Color.white, 11);
            var label = Label(bubble, mine ? text : text.Replace("【称呼】", nickname), 11, Ink, TextAnchor.MiddleLeft, 8);
            var w = Mathf.Clamp(Mathf.Ceil(label.preferredWidth) + 18, 30, 156);
            bubble.sizeDelta = new Vector2(w, 26);
            var h = Mathf.Max(26, Mathf.Ceil(label.preferredHeight) + 13);
            var x = mine ? Inner - w : 28;
            bubble.sizeDelta = new Vector2(w, h);
            bubble.anchoredPosition = new Vector2(x, -y);
            var stamp = mine && at != "" ? (read ? "已读\n" : "") + at : at;
            Label(Box(body, "Stamp", mine ? x - 35 : x + w + 3, y + h - 24, 32, 24, Color.clear),
                stamp, 8, Muted, mine ? TextAnchor.LowerRight : TextAnchor.LowerLeft);
            y += h + 7;
        }

        string SetupHint => !phone.Ready
            ? "请到主页「选项 → AI 陪伴」配置模型并开启「短信聊天」。"
            : "请到主页「选项 → AI 陪伴」在「短信聊天」开启「直接发送」。";

        internal void BindDiagnostics(LovePlusPhoneConversation source) => diagnosticSource = source;
        internal Func<bool> CanDebug;
        bool DebugVisible => CanDebug?.Invoke() == true;
        bool ShowingDetails => page == Page.MemoryDebug || page == Page.MemoryDetail ||
            page == Page.PrivateDetails || page == Page.RequestDetails || page == Page.ConfirmDetails;

        void LeaveDetails()
        {
            if (!HasSlotSettings && !fromDiagnostics) MindPage();
            else Diagnostics();
        }

        bool fromDiagnostics;
        void Diagnostics()
        {
            fromDiagnostics = true;
            Begin(Page.Diagnostics, "L TALK · 诊断", null, "详细内容默认隐藏，仅供排查问题。");
            Row(diagnosticSource?.Diagnostic ?? "还没有发出请求。", Ink, 11);
            if (!DebugVisible) return;
            Row("最近一次拉取模型", Accent, 11);
            Row(options.ListDiagnostic ?? "还没有拉取模型。", Ink);
            if (diagnosticSource?.LastRequest != null) Link("上次外发正文", () => ConfirmDetails(false));
            if (options.Record) Link("角色诊断", () => ConfirmDetails(true));
        }

        void ConfirmDetails(bool character)
        {
            if (!DebugVisible) return;
            Begin(Page.ConfirmDetails, "可能含有剧透", null);
            Row(character ? "这里会显示她的性格、阅读记录和私下的打算，可能提前揭晓惊喜。" :
                "外发正文可能包含你们的聊天、角色设定和她还没告诉你的事。", Rose, 12);
            Row("如果只是想检查连接状态，返回上一页就好。退出详情后会重新隐藏。", Muted);
            Link("返回诊断", Diagnostics);
            Link("我知道了，仍要查看", () =>
            {
                if (page != Page.ConfirmDetails || !current()) return;
                if (character) PrivateDetails(); else DiagnosticPage(0);
            });
        }

        void DiagnosticPage(int index)
        {
            if (!DebugVisible || !current()) return;
            Begin(Page.RequestDetails, "L TALK · 外发正文", null, "退出本页后重新隐藏。");
            if (diagnosticSource?.LastRequest != null)
            {
                Row("上次外发正文", Accent, 11);
                const int size = 2400;
                var text = diagnosticSource.LastRequest;
                int Edge(int n) => n < text.Length && char.IsLowSurrogate(text[n]) ? n - 1 : Math.Min(n, text.Length);
                index = Math.Min(index, Math.Max(0, text.Length - 1) / size);
                PageLinks(index, text.Length, size, DiagnosticPage);
                for (int i = index * size; i < Math.Min((index + 1) * size, text.Length); i += 600)
                    Row(text.Substring(Edge(i), Edge(i + 600) - Edge(i)), Ink, 9, Color.white);
            }
        }

        void SendMessageLine()
        {
            if (phone.Error != null) { Failure(); return; }
            if (!phone.Ready || !phone.Authorized) return;
            if (string.IsNullOrWhiteSpace(input.text)) return;
            if (phone.Enqueue(input.text, Now, Time.realtimeSinceStartup))
            {
                phone.Draft = "";
                input.SetTextWithoutNotify("");
                ResizeComposer("");
                Timeline();
            }
            else if (phone.Outbox.Count >= 48) Row("还有很多消息等她看，稍后再发吧。", Muted);
        }

        bool Unreadable => phone.Error == LovePlus.Scenario.LovePlusCompanionChat.UnreadableReply;

        void Failure()
        {
            Begin(Page.Failure, Unreadable ? "回复无法显示" : "消息未送达", "重新发送", "未自动重发。再次发送可能重复计费。");
            Row(Unreadable ? phone.Error : "这几条暂时没能送到。可以检查连接，或稍后再试。", Ink, 11);
            Link("查看原因", () => status.text = phone.Error);
            Row("可在主页「选项 → AI 陪伴」检查连接。", Muted);
            Link("放弃这次发送", () => { phone.DropBatch(); Talk(); });
        }
    }
}
