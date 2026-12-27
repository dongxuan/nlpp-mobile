using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;
using Context = LovePlus.Scenario.LovePlusCompanionContext;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;

namespace LovePlus.Demo
{
    internal sealed partial class LovePlusCompanionOptions
    {
        const string Prefix = "Companion.v1.";
        public bool Record, Online, Share, World, Personal, Greet;
        // Keep the preferred query mode independent of the grants needed to use it.
        public bool Tools = true;
        public int ReplyPace = 1;
        // Only explicitly enabled slot / character pairs may send with these settings.
        public readonly HashSet<string> Senders = new();
        public readonly HashSet<string> RoomLinks = new();
        public readonly HashSet<string> AiLplus = new();
        public readonly HashSet<string> AlpAuto = new();
        public readonly HashSet<string> AlpSpeech = new();
        public readonly HashSet<string> IncomingCalls = new();
        internal readonly HashSet<string> ReflectionRooms = new();
        internal readonly HashSet<string> ReflectionMobile = new();

        internal bool CanReflect(LovePlus.Scenario.LovePlusCompanionJournal.History data) =>
            Enabled && Record && Share && Personal && World && Online && Turns > 0 &&
            data?.life?.autonomy == true && Guid.TryParseExact(data.roomId, "N", out _) && ReflectionRooms.Contains(data.roomId) &&
            MemoryEndpoint(ReflectionModelIndex) != null;
        public readonly HashSet<string> RoomModels = new();

        static void LoadRoomIds(string name, HashSet<string> rooms)
        {
            foreach (var id in PlayerPrefs.GetString(Prefix + name, "").Split('|'))
                if (Guid.TryParseExact(id, "N", out _)) rooms.Add(id);
        }

        internal void ClearRoomGrants()
        {
            RoomLinks.Clear();
            VoiceCalls.Clear();
            DateChats.Clear();
            AiLplus.Clear();
            AlpAuto.Clear();
            AlpSpeech.Clear();
            IncomingCalls.Clear();
            ReflectionRooms.Clear();
            ReflectionMobile.Clear();
            RoomModels.Clear();
        }
        public int Turns = Context.DefaultTurns, BudgetK = Context.DefaultK;
        public bool Recall = true;
        public string Url, Model, Effort = "";
        public string ListDiagnostic;
        ChatApi.ModelCache modelCache;
        public ChatApi.ModelCache ModelCache => modelCache ??= new ChatApi.ModelCache(Application.isPlaying
            ? System.IO.Path.Combine(Application.temporaryCachePath, "companion-models-v1.json") : null);
        // Plaintext is only held in memory.
        [NonSerialized] public string Key = "";

        public static LovePlusCompanionOptions Load()
        {
            var options = new LovePlusCompanionOptions
            {
                ReplyPace = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "replyPace", 1), 0, 2),
                Turns = PlayerPrefs.GetInt(Prefix + "turns", Context.DefaultTurns),
                BudgetK = PlayerPrefs.GetInt(Prefix + "budgetK", Context.DefaultK),
                Recall = PlayerPrefs.GetInt(Prefix + "recall", 1) == 1,
                RememberKey = PlayerPrefs.GetInt(Prefix + "remember", 1) == 1,
                HasSavedKey = PlayerPrefs.GetInt(Prefix + "credential") == 1,
                Record = PlayerPrefs.GetInt(Prefix + "record") == 1,
                Online = PlayerPrefs.GetInt(Prefix + "online") == 1,
                Share = PlayerPrefs.GetInt(Prefix + "share") == 1,
                World = PlayerPrefs.GetInt(Prefix + "world") == 1,
                Personal = PlayerPrefs.GetInt(Prefix + "personal") == 1,
                Tools = PlayerPrefs.GetInt(Prefix + "tools", 1) == 1,
                Greet = PlayerPrefs.GetInt(Prefix + "greet") == 1,
                Url = PlayerPrefs.GetString(Prefix + "url", ""),
                Effort = PlayerPrefs.GetString(Prefix + "effort", ""),
                Model = PlayerPrefs.GetString(Prefix + "model", "")
            };
            if (!Context.TurnChoices.Contains(options.Turns)) options.Turns = Context.DefaultTurns;
            if (!Context.BudgetChoices.Contains(options.BudgetK)) options.BudgetK = Context.DefaultK;
            foreach (var sender in PlayerPrefs.GetString(Prefix + "senders", "").Split('|'))
                if (sender.Length > 0) options.Senders.Add(sender);
            LoadRoomIds("callsAndMeetings", options.RoomLinks);
            LoadRoomIds("aiLplus", options.AiLplus);
            LoadRoomIds("alpAuto", options.AlpAuto);
            LoadRoomIds("alpSpeech", options.AlpSpeech);
            LoadRoomIds("incomingCalls", options.IncomingCalls);
            LoadRoomIds("reflectionRooms", options.ReflectionRooms);
            LoadRoomIds("reflectionMobile", options.ReflectionMobile);
            LoadRoomIds("roomModels", options.RoomModels);
            // Before the split, a call grant covered video and voice. Both
            // in-person scenes were covered by the same AI LOVE PLUS grant.
            if (PlayerPrefs.HasKey(Prefix + "dateChats"))
            {
                LoadRoomIds("dateChats", options.DateChats);
                LoadRoomIds("voiceCalls", options.VoiceCalls);
            }
            else
            {
                options.AiLplus.IntersectWith(options.RoomLinks);
                options.IncomingCalls.IntersectWith(options.RoomLinks);
                options.DateChats.UnionWith(options.AiLplus);
                options.VoiceCalls.UnionWith(options.RoomLinks);
            }

            options.AlpAuto.IntersectWith(options.AiLplus);
            options.AlpSpeech.IntersectWith(options.AiLplus);
            options.LoadProfiles();
            options.RestoreCredential();
            return options;
        }

        public void Save()
        {
            PlayerPrefs.SetString(Prefix + "senders", string.Join("|", Senders));
            PlayerPrefs.SetString(Prefix + "dateChats", string.Join("|", DateChats));
            PlayerPrefs.SetString(Prefix + "voiceCalls", string.Join("|", VoiceCalls));
            SaveProfiles();
            PlayerPrefs.SetString(Prefix + "callsAndMeetings", string.Join("|", RoomLinks));
            PlayerPrefs.SetString(Prefix + "aiLplus", string.Join("|", AiLplus));
            PlayerPrefs.SetString(Prefix + "alpAuto", string.Join("|", AlpAuto));
            PlayerPrefs.SetString(Prefix + "alpSpeech", string.Join("|", AlpSpeech));
            PlayerPrefs.SetString(Prefix + "incomingCalls", string.Join("|", IncomingCalls));
            PlayerPrefs.SetString(Prefix + "reflectionRooms", string.Join("|", ReflectionRooms));
            PlayerPrefs.SetString(Prefix + "reflectionMobile", string.Join("|", ReflectionMobile));
            PlayerPrefs.SetString(Prefix + "roomModels", string.Join("|", RoomModels));
            PlayerPrefs.SetInt(Prefix + "remember", RememberKey ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "credential", HasSavedKey ? 1 : 0);
            PlayerPrefs.SetString(Prefix + "url", Url);
            PlayerPrefs.SetString(Prefix + "effort", Effort);
            PlayerPrefs.SetString(Prefix + "model", Model);
            PlayerPrefs.Save();
        }
    }

    public sealed partial class LovePlusCompanionPanel : MonoBehaviour
    {
        static readonly Color Ink = new Color32(43, 69, 78, 255);
        static readonly Color Muted = new Color32(78, 105, 114, 255);
        static readonly Color Accent = new Color32(16, 112, 116, 255);
        static readonly Color Tint = new Color32(219, 244, 241, 255);
        static readonly Color Paper = new Color32(244, 249, 249, 255);
        static readonly Color Rose = new Color32(166, 58, 84, 255);
        const float Width = 240, Inner = 220;
        RectTransform safe, frame, body;
        ScrollRect scroll;
        Font font;
        Text header, status;
        Button left, right;
        InputField url, model, secret, draft, search;
        Action<string> finishPicking;
        string[] models;
        bool usingCachedModels;
        float requestStarted;
        int elapsedSeconds;
        bool listing;
        string networkPhase;
        LovePlusCompanionOptions options;
        Action close, apply, clear;
        Func<bool> current;
        bool record, online, share, storageError, rememberKey;
        string person, nickname, context, slot, key;
        int editTurns, editBudget;
        bool editRecall;
        string editUrl, editModel, editKey, editEffort, draftEffort;
        int girl;
        Journal journal;
        Journal.History history;
        Journal.Pending pending;
        bool Temporary => key == null || storageError || pending.Any;
        float y;
        JArray preview;
        string message, requestId, forgetting;
        Task<ChatApi.Result> task;
        CancellationTokenSource cancellation;
        enum Page { AutomaticMemory, LongMemory, MemoryRecall, MemoryParams, MemoryDebug, MemoryDetail, MemoryModels, MemoryModelConnection, MemoryProviders, MemoryProviderEdit, MemoryProviderDelete, Speech, ClearSpeech, Preferences, Help, ConfirmData, SettingsSlot, Mind, ResetMind, ConfirmDetails, PrivateDetails, RequestDetails, ContextSettings, History, CallHistory, ForgetTurn, Desktop, Talk, Diagnostics, AddNote, Failure, Options, Connection, Models, Clear, Conversation, Preview, Memories, Forget, Notebook, EditNote, RemoveNote, Sources, Invitation, Call, PersonaTest }
        Page page;

        internal static LovePlusCompanionPanel Create(Transform parent, Font font,
            LovePlusCompanionOptions options, Action close)
        {
            var root = Rect(parent, "AI Companion");
            Fill(root);
            root.gameObject.AddComponent<Image>().color = Paper;
            LovePlusUiOverlayLayer.Apply(root.gameObject);
            var panel = root.gameObject.AddComponent<LovePlusCompanionPanel>();
            panel.font = font;
            panel.options = options;
            panel.close = close;
            panel.Build(root);
            return panel;
        }

        static RectTransform Rect(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Fill(RectTransform r, float margin = 0)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(margin, 0);
            r.offsetMax = new Vector2(-margin, 0);
        }

        static RectTransform Box(Transform parent, string name, float x, float top, float width, float height, Color color, bool bottom = false)
        {
            var r = Rect(parent, name);
            r.anchorMin = r.anchorMax = r.pivot = bottom ? Vector2.zero : Vector2.up;
            r.anchoredPosition = new Vector2(x, bottom ? top : -top);
            r.sizeDelta = new Vector2(width, height);
            if (color.a > 0) r.gameObject.AddComponent<Image>().color = color;
            return r;
        }

        Text Label(Transform parent, string value, int size, Color color, TextAnchor alignment, float margin = 0)
        {
            var r = Rect(parent, "Text");
            Fill(r, margin);
            var t = r.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.supportRichText = false;
            t.alignment = alignment;
            t.raycastTarget = false;
            t.text = value;
            return t;
        }

        Button ButtonAt(Transform parent, string name, float x, float top, float width, float height,
            Action action, bool primary = false, bool bottom = false)
        {
            var r = Box(parent, name, x, top, width, height, primary ? Accent : Color.white, bottom);
            var b = r.gameObject.AddComponent<Button>();
            b.targetGraphic = r.GetComponent<Image>();
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            Label(r, name, 11, primary ? Color.white : Ink, TextAnchor.MiddleCenter);
            b.onClick.AddListener(() => action());
            return b;
        }

        InputField Field(RectTransform parent, string name, string value, int limit, bool password = false)
        {
            var f = parent.gameObject.AddComponent<InputField>();
            f.targetGraphic = parent.GetComponent<Image>();
            f.textComponent = Label(parent, "", 11, Ink, TextAnchor.MiddleLeft, 6);
            f.placeholder = Label(parent, name, 10, Muted, TextAnchor.MiddleLeft, 6);
            f.characterLimit = limit;
            f.contentType = password ? InputField.ContentType.Password : InputField.ContentType.Standard;
            f.text = value;
            return f;
        }

        void Build(RectTransform root)
        {
            safe = Rect(root, "Safe");
            Fill(safe);
            if (!root.GetComponentInParent<LovePlusSafeArea>())
                safe.gameObject.AddComponent<LovePlusSafeArea>().IgnoreBottomInset = false;
            frame = Rect(safe, "Content");
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, 1);
            Fit();
            header = Label(Box(frame, "Heading", 0, 0, Width, 34, Color.white), "", 14, Ink, TextAnchor.MiddleCenter);
            Box(frame, "Rule", 0, 34, Width, 1, Tint);
            var area = Rect(frame, "Scroll");
            Fill(area, 10);
            area.offsetMax = new Vector2(-10, -41);
            area.gameObject.AddComponent<Image>().color = Color.clear;
            area.gameObject.AddComponent<RectMask2D>();
            scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.viewport = area;
            body = Box(area, "Rows", 0, 0, Inner, 1, Color.clear);
            scroll.content = body;
            status = Label(Box(frame, "Status", 10, 44, Inner, 30, Color.clear, true),
                "", 9, Muted, TextAnchor.MiddleCenter);
            draft = Field(Box(frame, "Message", 10, 77, Inner, 38, Color.white, true), "写一条短信…", "", 500);
            draft.lineType = InputField.LineType.MultiLineNewline;
            search = Field(Box(frame, "Search", 10, 41, Inner, 31, Color.white),
                "搜索模型名或服务商…", "", 300);
            search.onValueChanged.AddListener(_ => ShowMatches());
            left = ButtonAt(frame, "返回", 10, 7, 82, 34, Back, bottom: true);
            right = ButtonAt(frame, "确定", 98, 7, 132, 34, Submit, true, true);
        }

        void Fit()
        {
            var scale = Mathf.Max(.01f, safe.rect.width / Width);
            var keyboard = TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0;
            var height = safe.rect.height / scale;
            if (page == Page.Talk)
            {
                FitTalk(scale, keyboard);
                return;
            }
            bool editingPrompt = page == Page.Preferences && section == Section.Prompt && promptEditor != null;
            if (editingPrompt) keyboard = KeyboardTop(keyboard, promptEditor);
            if (keyboard > 0 && Screen.height > 0)
                height = Mathf.Max(170, height * (1 - keyboard / Screen.height));
            if (editingPrompt) FitPromptEditor(height);
            if (!Mathf.Approximately(frame.localScale.x, scale)) frame.localScale = Vector3.one * scale;
            var size = new Vector2(Width, height);
            if (frame.sizeDelta != size) frame.sizeDelta = size;
        }

        void Begin(Page next, string title, string button, string info = "")
        {
            if (page == Page.PersonaTest && next != Page.PersonaTest) StopPersonaTest();
            if (promptEditor != null) { promptEditor = null; ReleaseKeyboard(); }
            if (page == Page.AutomaticMemory) autoIndex = null;
            page = next;
            if (phone != null) PhonePage(next);
            header.text = title;
            status.text = info;
            right.gameObject.SetActive(button != null);
            right.GetComponentInChildren<Text>(true).text = button ?? "";
            left.GetComponentInChildren<Text>(true).text = "返回";
            var compose = page == Page.Conversation && options.Online;
            draft.gameObject.SetActive(compose);
            search.gameObject.SetActive(page == Page.Models);
            scroll.viewport.offsetMax = new Vector2(-10, page == Page.Models ? -78 : -41);
            scroll.viewport.offsetMin = new Vector2(10, compose ? 121 : 78);
            ClearRows();
        }

        void ClearRows()
        {
            for (int i = body.childCount - 1; i >= 0; --i)
            {
                var child = body.GetChild(i).gameObject;
                child.SetActive(false);
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
            scroll.StopMovement();
            body.anchoredPosition = Vector2.zero;
            y = 0;
        }

        void Row(string text, Color color, int size = 10, Color? background = null)
        {
            var row = Box(body, "Line", 0, y, Inner, 20, background ?? Color.clear);
            var label = Label(row, text, size, color, TextAnchor.MiddleLeft, 6);
            var h = Mathf.Ceil(label.preferredHeight) + 10;
            row.sizeDelta = new Vector2(Inner, h);
            y += h + 4;
            body.sizeDelta = new Vector2(Inner, y);
        }

        void Link(string name, Action action)
        {
            ButtonAt(body, name, 0, y, Inner, 31, action);
            y += 36;
            body.sizeDelta = new Vector2(Inner, y);
        }

        RectTransform SettingLine(string id)
        {
            var line = Box(body, id, 0, y, Inner, 31, Color.clear);
            y += 36;
            body.sizeDelta = new Vector2(Inner, y);
            return line;
        }

        string movingSwitch;
        void Switch(string title, bool active, Action update)
        {
            LovePlusSettingRow.Switch(SettingLine("Setting"), font, title, 0, 0, Inner, active, () =>
            {
                var position = body.anchoredPosition;
                movingSwitch = title;
                try { update(); }
                finally { movingSwitch = null; }
                position.y = Mathf.Clamp(position.y, 0, Mathf.Max(0, y - scroll.viewport.rect.height));
                body.anchoredPosition = position;
            }, animate: movingSwitch == title);
        }

        int editPace;
        LovePlusCompanionOptions.Profile original;
        bool enabledForSlot, voiceCall, dateChat, ignoreSchedule, draftRemember;
        bool reflectForSlot, reflectMobile;
        bool SettingsChanged => original != null && (editPace != original.pace || ConnectionOrSharingChanged ||
            editPrompt != (original.promptText ?? "") || editPromptFirst != original.promptFirst);
        bool ConnectionOrSharingChanged =>
            enabledForSlot != original.enabled || ignoreSchedule != original.ignoreSchedule ||
            reflectForSlot != RoomGranted(options.ReflectionRooms) || reflectMobile != RoomGranted(options.ReflectionMobile) ||
            voiceCall != RoomGranted(options.VoiceCalls) || dateChat != RoomGranted(options.DateChats) ||
            linkRoom != RoomLinked || aiLplus != RoomGranted(options.AiLplus) ||
            alpAuto != RoomGranted(options.AlpAuto) || alpSpeech != RoomGranted(options.AlpSpeech) ||
            incomingCalls != RoomGranted(options.IncomingCalls) || roomModel != RoomGranted(options.RoomModels) ||
            record != original.record || online != original.online || directSend != SendAuthorized ||
            share != original.share || personal != original.personal || shareWorld != original.world ||
            greet != original.greet || useTools != original.tools || editRecall != original.recall ||
            editTurns != original.turns || editBudget != original.budget || editEffort != options.Effort ||
            editUrl != options.Url || editModel != options.Model || editKey != options.Key ||
            rememberKey != options.RememberKey;

        string settingsSender;
        LovePlusPhoneConversation diagnosticSource;
        bool HasSlotSettings => settingsSender != null;
        bool SendAuthorized => HasSlotSettings && options.Senders.Contains(settingsSender);
        bool directSend, linkRoom, aiLplus, alpAuto, alpSpeech, incomingCalls, roomModel;

        internal void ChooseSettingsSlot(List<string> labels, Action<int> select, Func<bool> valid)
        {
            current = valid;
            Begin(Page.SettingsSlot, "AI 陪伴", null);
            Row("请选择恋人存档。模型与密钥本机共用，相处方式分档设置。", Ink, 11);
            for (var i = 0; i < labels.Count; ++i)
            {
                var index = i;
                Link(labels[i], () => select(index));
            }
        }

        internal void GameSettings(string name, Func<bool> valid, Journal store, string saveSlot, int heroine,
            string identity, Journal.Pending staged, bool error, LovePlusPhoneConversation diagnostics,
            Action save, Action erase)
        {
            BindHistory(name, valid, store, saveSlot, heroine, identity, staged, error);
            settingsSender = saveSlot == null ? null : saveSlot + "/" + heroine;
            diagnosticSource = diagnostics?.Sender == settingsSender ? diagnostics : null;
            Settings(save, erase, storageError);
        }

        bool RoomLinked => RoomGranted(options.RoomLinks);
        bool RoomGranted(HashSet<string> rooms) =>
            HasSlotSettings && history?.roomId != null && rooms.Contains(history.roomId);
        internal void Settings(Action apply, Action clear, bool error)
        {
            this.apply = apply;
            this.clear = clear;
            storageError = error;
            original = options.ProfileFor(settingsSender);
            editPrompt = original.promptText ?? "";
            editPromptFirst = original.promptFirst;
            enabledForSlot = original.enabled;
            ignoreSchedule = original.ignoreSchedule;
            editPace = original.pace;
            editTurns = original.turns;
            editBudget = original.budget;
            editRecall = original.recall;
            editUrl = options.Url;
            editModel = options.Model;
            editKey = options.Key;
            editEffort = options.Effort;
            rememberKey = options.RememberKey;
            record = original.record;
            online = original.online;
            directSend = SendAuthorized;
            linkRoom = RoomLinked;
            voiceCall = RoomGranted(options.VoiceCalls);
            dateChat = RoomGranted(options.DateChats);
            aiLplus = RoomGranted(options.AiLplus);
            alpAuto = RoomGranted(options.AlpAuto);
            alpSpeech = RoomGranted(options.AlpSpeech);
            incomingCalls = RoomGranted(options.IncomingCalls);
            reflectForSlot = RoomGranted(options.ReflectionRooms);
            reflectMobile = RoomGranted(options.ReflectionMobile);
            roomModel = RoomGranted(options.RoomModels);
            share = original.share;
            shareWorld = original.world; personal = original.personal;
            useTools = original.tools; greet = original.greet;
            Options();
        }

        InputField SettingField(string caption, string example, string value, bool password = false, bool paste = false)
        {
            Row(caption, Accent);
            var f = Field(Box(body, caption, 0, y, paste ? Inner - 48 : Inner, 31, Color.white),
                example, value, password ? 1024 : 300, password);
            if (paste)
                ButtonAt(body, "粘贴", Inner - 44, y, 44, 31, () =>
                {
                    if (task != null) return;
                    var text = GUIUtility.systemCopyBuffer?.Trim();
                    if (string.IsNullOrEmpty(text)) { status.text = "剪贴板没有文字。"; return; }
                    if (text.Length > f.characterLimit || text.Any(char.IsControl))
                    { status.text = "内容过长或含有换行，请重新复制。"; return; }
                    if (page != Page.Speech && !password && !ChatApi.TryEndpoint(text, out _))
                    { status.text = "请复制完整的 HTTPS 接口地址。"; return; }
                    f.text = text;
                    status.text = page == Page.Speech || page == Page.MemoryProviderEdit ? "已粘贴，请核对配置。" : password ? "密钥已粘贴，可拉取模型。" : "地址已粘贴。";
                });
            y += 35;
            body.sizeDelta = new Vector2(Inner, y);
            return f;
        }

        void Connection()
        {
            draftRemember = rememberKey;
            draftEffort = editEffort;
            ConnectionForm(editUrl, editKey, editModel);
        }

        ChatApi.ModelInfo Capabilities(string address, string credential, string id)
        {
            var details = options.ModelCache.Find(address, credential)?.Details;
            return details != null && details.TryGetValue(id?.Trim() ?? "", out var info) ? info : null;
        }

        void ConnectionForm(string address, string keyValue, string selection)
        {
            Begin(Page.Connection, "模型与连接", "应用连接设置", "测试仅发送「请回复 OK」，可能产生费用。");
            if (options.CanRemember)
                Switch("在本机记住密钥", draftRemember, () =>
                {
                    draftRemember = !draftRemember;
                    ConnectionForm(url.text, secret.text, model.text);
                    status.text = draftRemember ? "密钥加密保存在本机。仅在导出时主动勾选，才会加密迁移。" : "保存后移除本机密钥，下次启动需重新输入。";
                });
            url = SettingField("接口地址 · 通常填到 /v1", "https://example.com/v1", address, paste: true);
            secret = SettingField(options.CanRemember && draftRemember ? "API Key · 保存在本机" : "API Key · 仅本次运行有效",
                "粘贴服务商密钥", keyValue, true, true);
            model = SettingField("对话模型", "点下方拉取模型，也可手动填写", selection);
            ButtonAt(body, "拉取模型", 0, y, 108, 31, FetchModels, true);
            ButtonAt(body, "测试连接", 112, y, 108, 31, () =>
            {
                if (task == null && ValidConfig(true))
                    Send(url.text, model.text, secret.text, new JArray(ChatApi.Message("user", "请回复 OK")));
            });
            y += 36;
            Row("思考强度", Ink, 11);
            var effortLine = SettingLine("Effort");
            string[] displayed = null;
            void ShowEffort()
            {
                bool deep = ChatApi.DeepSeek(url.text);
                var levels = deep ? new[] { "", "low", "high", "max" } : new[] { "", "low", "medium", "high" };
                var supported = Capabilities(url.text, secret.text, model.text)?.Efforts;
                if (supported != null) levels = levels.Where(v => v == "" || supported.Contains(v)).ToArray();
                if (displayed != null && displayed.SequenceEqual(levels)) return;
                displayed = levels;
                for (int i = effortLine.childCount - 1; i >= 0; --i)
                {
                    var old = effortLine.GetChild(i).gameObject;
                    old.SetActive(false);
                    if (Application.isPlaying) Destroy(old);
                    else DestroyImmediate(old);
                }
                string Title(string value) => value switch
                {
                    "low" => "低", "medium" => "中", "high" => "高", "max" => "最高", _ => "默认"
                };
                int index = Array.IndexOf(levels, draftEffort);
                if (index < 0) draftEffort = "";
                LovePlusSettingRow[] choices = null;
                choices = LovePlusSettingRow.Group(effortLine, font, "思考强度", levels.Select(Title).ToArray(),
                    0, 0, Inner, Math.Max(0, index), i =>
                    {
                        draftEffort = levels[i];
                        LovePlusSettingRow.Select(choices, i);
                        status.text = "尚未保存。应用连接设置后，请保存并返回。";
                    });
            }
            ShowEffort();
            Row("更高档位可能更慢、更贵。模型不支持时请选择「默认」。", Muted);
            var previewBox = Box(body, "Endpoint", 0, y, Inner, 30, Tint);
            var endpoint = Label(previewBox, "", 9, Ink, TextAnchor.MiddleLeft, 6);
            void ShowEndpoint()
            {
                endpoint.text = ChatApi.TryEndpoint(url.text, out var target) ? "对话请求\n" + target.AbsoluteUri :
                    "请填服务商提供的 HTTPS 地址，保留版本路径。";
                int capacity = Capabilities(url.text, secret.text, model.text)?.ContextWindow ?? 0;
                if (capacity > 0) endpoint.text += $"\n模型上下文上限 {capacity:N0} Token";
                var height = Mathf.Ceil(endpoint.preferredHeight) + 10;
                previewBox.sizeDelta = new Vector2(Inner, height);
                body.sizeDelta = new Vector2(Inner, y + height);
            }
            ShowEndpoint();
            url.onValueChanged.AddListener(_ =>
            {
                Interrupt();
                secret.SetTextWithoutNotify("");
                model.SetTextWithoutNotify("");
                draftEffort = "";
                ShowEffort();
                ShowEndpoint();
                status.text = "地址已更改，请重新填入密钥。";
            });
            secret.onValueChanged.AddListener(_ => { Interrupt(); ShowEffort(); ShowEndpoint(); status.text = "填好密钥后可拉取模型。"; });
            model.onValueChanged.AddListener(_ => { Interrupt(); ShowEffort(); ShowEndpoint(); status.text = "测试连接可能产生费用。"; });
        }

        void FetchModels()
        {
            if (task != null || !ValidConfig(true, false)) return;
            cancellation = new CancellationTokenSource();
            options.ListDiagnostic = "正在拉取模型。";
            task = ChatApi.ListModelsAsync(url.text, secret.text, cancellation.Token, progress: ShowProgress);
            StartWaiting(true);
        }

        void FinishListing(ChatApi.Result result)
        {
            options.ListDiagnostic = result.ListDiagnostic ?? result.Error;
            usingCachedModels = false;
            if (result.Models != null)
            {
                options.ModelCache.Remember(url.text, secret.text, result);
                PickModel(result.Models);
                return;
            }
            var cached = result.Transient ? options.ModelCache.Find(url.text, secret.text) : null;
            if (cached == null) { status.text = result.Error; return; }
            options.ListDiagnostic += "\n已显示上次成功获取的模型。";
            usingCachedModels = true;
            PickModel(cached.Models);
        }

        void PickModel(string[] ids)
        {
            var address = url.text;
            var keyValue = secret.text;
            var selection = model.text;
            finishPicking = choice =>
            {
                finishPicking = null;
                models = null;
                ConnectionForm(address, keyValue, choice ?? selection);
                if (choice != null) status.text = "已选择模型。测试连接可能产生费用。";
            };
            models = ids;
            Begin(Page.Models, usingCachedModels ? "模型列表 · 缓存" : "选择对话模型", null);
            search.SetTextWithoutNotify("");
            ShowMatches();
        }

        void ShowMatches()
        {
            if (page != Page.Models) return;
            ClearRows();
            var query = search.text.Trim();
            var matches = models.Where(id => id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            status.text = usingCachedModels ? $"拉取失败，显示上次列表 · {matches.Length} 个" :
                $"共 {matches.Length} 个 · 请选择{(memoryModelIndex >= 0 ? MemoryModelTitles[memoryModelIndex] + "使用的模型" : "支持文字对话的模型")}";
            if (matches.Length == 0) Row("没找到匹配的模型，换个关键词试试。", Muted);
            else AddMatches(matches, 0);
        }

        // Bound the number of UI objects created per keystroke on large gateways.
        void AddMatches(string[] matches, int start)
        {
            var end = Math.Min(start + 20, matches.Length);
            for (var i = start; i < end; i++)
            {
                var id = matches[i];
                var button = ButtonAt(body, "Model", 0, y, Inner, 31, () => finishPicking(id));
                var label = button.GetComponentInChildren<Text>();
                Fill(label.rectTransform, 6);
                label.text = id;
                label.alignment = TextAnchor.MiddleLeft;
                var height = Mathf.Max(31, Mathf.Ceil(label.preferredHeight) + 10);
                ((RectTransform)button.transform).sizeDelta = new Vector2(Inner, height);
                y += height + 5;
            }
            body.sizeDelta = new Vector2(Inner, y);
            if (end == matches.Length) return;
            Button more = null;
            more = ButtonAt(body, "显示更多", 0, y, Inner, 31, () =>
            {
                var last = more.gameObject;
                last.SetActive(false);
                if (Application.isPlaying) Destroy(last);
                else DestroyImmediate(last);
                AddMatches(matches, end);
            });
            body.sizeDelta = new Vector2(Inner, y + 31);
        }

        bool ValidConfig(bool requireKey, bool requireModel = true)
        {
            if (!ChatApi.TryEndpoint(url.text, out _)) status.text = "请填写 HTTPS 接口地址，通常填到 /v1。";
            else if (requireKey && string.IsNullOrWhiteSpace(secret.text)) status.text = "请先粘贴 API Key。";
            else if (requireModel && string.IsNullOrWhiteSpace(model.text)) status.text = "请拉取并选择模型，或手动填写。";
            else return true;
            return false;
        }

        void BindHistory(string name, Func<bool> current,
            Journal journal, string slot, int girl, string key, Journal.Pending pending, bool storageError)
        {
            this.person = name;
            this.current = current;
            this.journal = journal;
            this.slot = slot;
            this.girl = girl;
            this.key = key;
            this.pending = pending;
            this.storageError = storageError;
            try { history = key == null || storageError ? new Journal.History() : journal.Read(slot, girl, key); }
            catch (Exception) { history = new Journal.History(); this.storageError = true; }
            pending.MergeInto(history);
        }

        internal void Chat(string name, string nickname, string context, Func<bool> current,
            Journal journal, string slot, int girl, string key, Journal.Pending pending, bool storageError)
        {
            this.nickname = nickname;
            this.context = context;
            BindHistory(name, current, journal, slot, girl, key, pending, storageError);
            if (phone != null) { StartPhone(); return; }
            MarkGreetingRead();
            if (options.Online) Conversation();
            else Memories();
        }

        void Memories() => MemoryPage(0);

        void MemoryPage(int index)
        {
            Begin(Page.Memories, person + " · 共同经历", null, storageError ? "本地记录读取失败，暂时仅显示临时记忆。" :
                "临时经历会随游戏保存。未保存就读档或退出会丢失。");
            if (phone == null || options.Record) Link("我们的约定与笔记", Notebook);
            else Row("在主页「选项 → AI 陪伴」开启本地经历记录后，就能使用记事本。", Muted);
            PageLinks(index, history.events.Count, 20, MemoryPage);
            if (history.events.Count == 0) Row("还没有记录。实时模式下完成约会或见面后，就能在这里看到。", Muted, 11);
            else foreach (var item in history.events.AsEnumerable().Reverse().Skip(index * 20).Take(20))
            {
                var temporary = pending.Contains(item);
                Row((temporary ? "临时 · " : "") + item, Ink, 11, temporary ? Tint : Color.white);
                Link("忘记这条", () =>
                {
                    forgetting = item;
                    Begin(Page.Forget, "忘记经历", "确认忘记");
                    Row(item, Ink, 11, Color.white);
                    Row((temporary ? "这条临时经历将被丢弃。" : "本档及其回退副本将删除这条经历。") +
                        "短信里提过的内容仍会保留，仍可能随历史对话发送。", Rose, 11);
                });
            }
        }

        void Conversation(string info = null)
        {
            var hint = string.IsNullOrEmpty(options.Key) ? "请先在 AI 陪伴设置中填写密钥。" :
                storageError ? "存储异常，新短信仅在本次游玩可见。" :
                Temporary ? "临时短信 · 随游戏保存，读档会丢弃未保存内容。" : "独立对话，不消耗行动点。";
            Begin(Page.Conversation, person + " · AI 短信", "预览短信", info ?? hint);

            if (history.turns.Count == 0) Row("这里是 AI 对话。消息由所选服务生成，不会替你执行游戏操作。", Muted);
            if (history.turns.Count > 0) Link("查看聊天记录", () => HistoryPage(0));
            foreach (var turn in history.turns.Skip(Math.Max(0, history.turns.Count - 30)))
            {
                Row("我    " + turn.sent, Ink, 11, Tint);
                if (turn.Reply.Length > 0) Row(person + "    " + turn.Reply.Replace("【称呼】", nickname), Ink, 11, Color.white);
            }
            ConversationLinks();
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 0;
        }

        void SetRoomGrant(HashSet<string> rooms, bool enabled)
        {
            if (enabled) rooms.Add(history.roomId);
            else rooms.Remove(history.roomId);
        }

        void ApplySendSettings()
        {
            if (HasSlotSettings && history?.roomId != null)
            {
                SetRoomGrant(options.RoomLinks, linkRoom);
                SetRoomGrant(options.AiLplus, aiLplus);
                SetRoomGrant(options.AlpAuto, aiLplus && alpAuto);
                SetRoomGrant(options.AlpSpeech, aiLplus && alpSpeech);
                SetRoomGrant(options.DateChats, dateChat);
                SetRoomGrant(options.VoiceCalls, voiceCall);
                SetRoomGrant(options.IncomingCalls, incomingCalls);
                SetRoomGrant(options.ReflectionRooms, reflectForSlot);
                SetRoomGrant(options.ReflectionMobile, reflectForSlot && reflectMobile);
                SetRoomGrant(options.RoomModels, roomModel);
            }
            if (HasSlotSettings)
            {
                if (directSend) options.Senders.Add(settingsSender);
                else options.Senders.Remove(settingsSender);
            }
        }

        void Submit()
        {
            if (task != null) { Interrupt(); return; }
            switch (page)
            {
                case Page.History: if (phone != null) OpenAutomatic(); break;
                case Page.MemoryModelConnection: SaveMemoryModelConnection(); break;
                case Page.MemoryProviderEdit: SaveMemoryProvider(); break;
                case Page.MemoryProviderDelete: RemoveMemoryProvider(); break;
                case Page.Speech: SaveSpeech(); break;
                case Page.ClearSpeech: ClearSpeech(); break;
                case Page.ResetMind: ChangeMind(true); break;
                case Page.ForgetTurn: DeleteTurn(); break;
                case Page.Notebook: AddNote(); break;
                case Page.Failure:
                    if (!phone.Ready || !phone.Authorized) status.text = SetupHint;
                    else { phone.Retry(Time.realtimeSinceStartup); Talk(); }
                    break;
                case Page.Options:
                    SavePreferences();
                    break;
                case Page.ConfirmData:
                    ApplyDataAction();
                    break;
                case Page.Connection:
                    if (!ValidConfig(false)) return;
                    bool changed = editUrl != url.text.Trim() || editModel != model.text.Trim() || editKey != secret.text.Trim();
                    if (changed)
                        reflectForSlot = reflectMobile = directSend = linkRoom = voiceCall = dateChat = aiLplus = alpAuto = alpSpeech = incomingCalls = roomModel = false;
                    editUrl = url.text.Trim();
                    editModel = model.text.Trim();
                    editKey = secret.text.Trim();
                    editEffort = draftEffort;
                    rememberKey = draftRemember;
                    Options();
                    status.text = changed ? "连接已变更，各档需重新授权发送、通话、见面与自主思考。" : "已应用，请保存并返回。";
                    break;
                case Page.Forget:
                    if (!current()) { close = null; Close(); return; }
                    try
                    {
                        if (pending.Contains(forgetting)) pending.Forget(forgetting);
                        else journal.ForgetEvent(slot, girl, key, forgetting);
                        history.events.RemoveAll(e => e == forgetting);
                        LovePlusDateReview.Forget(history.life, forgetting);
                        forgetting = null;
                        Memories();
                        status.text = "已忘记这条经历。";
                    }
                    catch (Exception) { status.text = "删除失败，请检查存储权限。"; }
                    break;
                case Page.Clear:
                    try { clear(); storageError = false; if (HasSlotSettings) { Close(); return; } Options(); status.text = "已清空本地 AI 记录。"; }
                    catch (Exception) { status.text = "清除失败，请检查存储权限。"; }
                    break;
                case Page.Conversation:
                    if (!current()) { close = null; Close(); return; }
                    if (string.IsNullOrWhiteSpace(draft.text)) { status.text = "请先写好短信。"; return; }
                    if (string.IsNullOrWhiteSpace(options.Key)) { status.text = "请先配置连接和密钥。"; return; }
                    message = draft.text.Trim();
                    PreparePreview();
                    break;
                case Page.EditNote: SaveNote(); break;
                case Page.RemoveNote: RemoveNote(); break;
                case Page.Invitation: ConfirmInvitation(); break;
                case Page.Preview:
                    if (!current()) { close = null; Close(); return; }
                    if (!Fresh()) { Expire(); return; }
                    requestId = Guid.NewGuid().ToString("N");
                    Send(options.Url, options.Model, options.Key, preview);
                    break;
            }
        }

        void Send(string address, string modelId, string apiKey, JArray messages)
        {
            cancellation = new CancellationTokenSource();
            task = ChatApi.SendAsync(address, modelId, apiKey, messages, cancellation.Token, progress: ShowProgress,
                tools: page == Page.Preview && !following ? schemas : null,
                effort: page == Page.Connection ? draftEffort : options.Effort);
            StartWaiting(false);
        }

        void ShowProgress(string phase)
        {
            networkPhase = phase;
            elapsedSeconds = -1;
        }

        void StartWaiting(bool fetching)
        {
            listing = fetching;
            requestStarted = Time.realtimeSinceStartup;
            elapsedSeconds = -1;
            right.GetComponentInChildren<Text>().text = "取消请求";
            WaitStatus();
        }

        int RequestTimeout => listing ? ChatApi.ListTimeoutSeconds :
            page == Page.MemoryModelConnection ? ChatApi.MemoryTimeoutSeconds : ChatApi.ChatTimeoutSeconds;

        void WaitStatus()
        {
            var seconds = (int)(Time.realtimeSinceStartup - requestStarted);
            if (seconds == elapsedSeconds) return;
            elapsedSeconds = seconds;
            var phase = networkPhase ?? (listing ? "正在拉取模型" : "正在等待回复");
            status.text = $"{phase}… {seconds} / {RequestTimeout} 秒";
        }

        void Update()
        {
            Fit();
            if (current != null && !current()) { close = null; Close(); return; }
            if (ShowingDetails && !DebugVisible) LeaveDetails();
            if (page == Page.PersonaTest && !DebugVisible) Options();
            if (page == Page.AutomaticMemory) UpdateAutomatic();
            if (phone != null) { PhoneUpdate(); if (closing) return; }
            if (task == null) return;
            if (page == Page.Preview && !Fresh()) { Release(true); Expire(); return; }
            if (!task.IsCompleted)
            {
                WaitStatus();
                // Bound the UI wait even if the platform fails to deliver a completion callback.
                if (elapsedSeconds > RequestTimeout + 2)
                {
                    var stalledPhase = networkPhase;
                    Release(true);
                    if (MemoryConnectionPage) status.text = listing ? "拉取模型超时，可手动填写模型。" : "测试超时，未自动重发。";
                    else if (listing) FinishListing(new ChatApi.Result { Error = "模型列表未返回，已停止等待。",
                        ListDiagnostic = $"应用等待超时 · {stalledPhase ?? "模型列表"} · {elapsedSeconds} 秒", Transient = true });
                    else status.text = "应用未收到请求结果，已停止等待。未自动重发。";
                }
                return;
            }
            var result = task.Status == TaskStatus.RanToCompletion ? task.Result :
                new ChatApi.Result { Error = "请求失败，请重试。" };
            Release(false);
            if (MemoryConnectionPage)
            {
                if (listing) FinishMemoryModelListing(result);
                else FinishMemoryTest(result);
                return;
            }
            var usage = result.Usage;
            if (page == Page.Connection)
            {
                if (listing || result.Models != null) FinishListing(result);
                else status.text = result.Error ?? ("连接成功 · " + usage);
                return;
            }
            if (!Fresh()) { Expire(); return; }
            if (result.Error != null) { status.text = result.Error + (schemas != null ? " 可返回改用本机查询。" : ""); return; }
            if (result.Calls != null) { ReviewTools(result.Calls, usage); return; }
            if (!LovePlusCompanionImpression.TrySms(result.Text, out var sms, out var signal))
            { status.text = "没有收到可读的短信。"; return; }
            var turn = new Journal.Turn { id = requestId, sent = message, received = sms, trace = previewTrace,
                repliedAt = LovePlusPhoneConversation.Stamp(Now),
                impression = planner?.ReadImpressions == true ? signal : "off",
                personal = options.Share && options.Record, world = options.World, expanded = Private, insight = planner?.Insight == true };
            string info = following ? "两次请求 · " + firstUsage + " + " + usage : "本次 " + usage;
            offeredNote = null;
            choices = planner?.Ideas;
            offered = planner?.Suggestion;
            offeredText = message;
            sentPlan = planner;
            sentStamp = previewStamp;
            // An answer or a later follow-up can quote unsaved events. Never
            // append these turns to the save that predates the date.
            if (Temporary)
            {
                pending.Stage(turn);
                info += storageError ? " · 存储异常，仅本次可见" : " · 临时短信，随游戏保存";
            }
            else
            {
                try { journal.AddTurn(slot, girl, key, turn); }
                catch (Exception) { info = "回复未保存，请检查存储空间。"; }
            }
            history.Append(turn);
            draft.text = "";
            Conversation(info);
        }

        void Release(bool cancel)
        {
            if (task == null) return;
            task = null;
            networkPhase = null;
            if (cancel)
            {
                if (listing && !MemoryConnectionPage) options.ListDiagnostic = "已取消拉取模型。";
                cancellation.Cancel();
            }
            cancellation.Dispose();
            cancellation = null;
            right.GetComponentInChildren<Text>().text = page switch
            {
                Page.Connection => "应用连接设置",
                Page.MemoryModelConnection => "保存连接",
                Page.MemoryProviderEdit => "保存服务商",
                _ => "发送给模型"
            };
            if (MemoryConnectionPage) LockMemoryModelFields(false);
        }

        public void Interrupt()
        {
            if (page == Page.PersonaTest) { Options(); return; }
            recallWork?.Cancel();
            sendPressed = false;
            if (ShowingDetails) LeaveDetails();
            if (page == Page.Preview && preview != null) ShowPreview();
            if (task == null) return;
            Release(true);
            status.text = "已取消，未自动重发。";
        }

        public void Back()
        {
            if (page == Page.PersonaTest) { Options(); return; }
            if (task != null) { Interrupt(); return; }
            if (closing) return;
            if (page == Page.AutomaticMemory)
            {
                if (automaticReturn == Page.History) HistoryPage(historyPage);
                else if (automaticReturn == Page.MemoryRecall) RecallPage();
                else LongMemorySettings();
                return;
            }
            if (page == Page.MemoryRecall)
            {
                StopRecall();
                if (recallFromMemory) LongMemorySettings(); else Preferences(Section.Memory);
                return;
            }
            if (page == Page.LongMemory) { Preferences(Section.Memory); return; }
            if (page == Page.MemoryParams) { LongMemorySettings(); return; }
            if (page == Page.MemoryDebug) { MindPage(); return; }
            if (page == Page.MemoryDetail) { MemoryDebug(memoryPage); return; }
            if (page == Page.MemoryModelConnection) { MemoryModels(); return; }
            if (page == Page.MemoryModels) { if (memoryFromOptions) Options(); else LongMemorySettings(); return; }
            if (page == Page.MemoryProviders) { MemoryModels(); return; }
            if (page == Page.MemoryProviderEdit) { LeaveMemoryProvider(); return; }
            if (page == Page.MemoryProviderDelete) { MemoryProviderForm(options.FindMemoryProvider(editProviderId)); return; }
            if (page == Page.Speech) { LeaveSpeech(); return; }
            if (page == Page.ClearSpeech) { SpeechForm(); return; }
            if (page == Page.Mind) { Close(); return; }
            if (ShowingDetails) { LeaveDetails(); return; }
            if (page == Page.ResetMind) { MindPage(); return; }
            if (page == Page.Preferences) { Options(); return; }
            if (page == Page.ConfirmData || page == Page.Clear) { Preferences(Section.Data); return; }
            if (page == Page.Help || page == Page.ContextSettings) { Preferences(section); return; }
            if (page == Page.Diagnostics) { MindPage(); return; }
            if (page == Page.ForgetTurn || page == Page.CallHistory) { HistoryPage(historyPage); return; }
            if (page == Page.History) { if (phone != null) Talk(); else Conversation(); return; }
            if (phone != null)
            {
                switch (page)
                {
                    case Page.EditNote when editingPromiseDraft: editingPromiseDraft = false; Talk(); return;
                    case Page.Desktop: Fold(); return;
                    case Page.Talk: case Page.Memories: case Page.Call: Desktop(); return;
                    case Page.Failure: case Page.Invitation: Talk(); return;
                    case Page.Notebook: Desktop(); return;
                }
            }
            if (page == Page.EditNote || page == Page.RemoveNote || page == Page.AddNote) Notebook();
            else if (page == Page.Notebook && !options.Online) Memories();
            else if (page == Page.Sources || page == Page.Invitation || page == Page.Notebook) Conversation();
            else if (page == Page.Models) finishPicking(null);
            else if (page == Page.Forget) { forgetting = null; Memories(); }
            else if (page == Page.Connection) Options();
            else if (page == Page.Preview || (page == Page.Memories && options.Online)) Conversation();
            else Close();
        }

        void Close()
        {
            var callback = close;
            close = null;
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
            callback?.Invoke();
        }

        void OnDisable()
        {
            StopPersonaTest();
            StopRecall();
            StopSpeechPreview();
            ReleaseKeyboard();
            Release(true);
            if (Application.isPlaying && gameObject.activeSelf) Destroy(gameObject);
        }
    }
}
