using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using LovePlus.AI;
using LovePlus.Scenario;
using System.Text;

namespace LovePlus.Demo
{
    public sealed class LovePlusAiPanel : IDisposable
    {
        private readonly Font font;
        private readonly LovePlusTitleBar title;
        private readonly Text date, transcript, status, subtitleText;
        private readonly ScrollRect scroll, subtitleScroll;
        private readonly RectTransform history, composer, subtitleBar;
        private readonly CanvasGroup chromeGroup, historyGroup, subtitleGroup;
        private readonly LovePlusTexturedButton send, back, settings, historyToggle, immersionBtn, voiceHoldBtn;
        private readonly List<string> lines = new List<string>();
        private readonly Action submit, cancel;
        private Action onInputFocused;
        private GameObject modal;
        private RectTransform modalFrame;
        private float modalHeight, keyboardLift;
        private Vector2 subtitleLayoutSize;
        private float subtitleLayoutLift = -1;
        private Text logText;
        private Func<string> logSource;
        private bool busy, ready, disposed, historyExpanded, immersionHidden, voiceHolding;
        public InputField Input { get; }
        public GameObject Root { get; }
        public bool Busy => busy;
        public bool HasModal => modal != null;
        public bool IsImmersionHidden => immersionHidden;
        public string Transcript => transcript.text;
        public string Status => status.text;

        public LovePlusAiPanel(RectTransform parent, Transform titleParent, Font font,
            Action submit, Action cancel, Action exit, Action configure,
            Action voiceHoldStart = null, Action voiceHoldRelease = null, Action inputFocused = null)
        {
            this.font = font; this.submit = submit; this.cancel = cancel; this.onInputFocused = inputFocused;
            var root = Rect(parent, "AI Page"); Stretch(root, Vector2.zero, Vector2.zero); Root = root.gameObject;
            var chromeRoot = Rect(root, "AI Chrome Layer"); Stretch(chromeRoot, Vector2.zero, Vector2.zero);
            chromeGroup = chromeRoot.gameObject.AddComponent<CanvasGroup>();

            title = LovePlusTitleBar.Create(titleParent ?? root, font, "AI Title Bar", "AI");
            title.ShowShadow = false; title.ThinShadowPixels = 2;
            title.Label.rectTransform.anchoredPosition = new Vector2(74, 0);
            title.Label.rectTransform.sizeDelta = new Vector2(80, 27); title.Label.alignment = TextAnchor.MiddleRight;
            date = Label(title.transform, "AI Date", 11);
            date.rectTransform.anchoredPosition = new Vector2(-37, 0); date.rectTransform.sizeDelta = new Vector2(156, 27);
            date.alignment = TextAnchor.MiddleLeft;

            back = LovePlusTexturedButton.Create(chromeRoot, font, "AI Back", "返回", Vector2.zero, new Vector2(42, 24), exit, fontSize: 10);
            Anchor((RectTransform)back.transform, new Vector2(0, 1), new Vector2(27, -43));
            immersionBtn = LovePlusTexturedButton.Create(chromeRoot, font, "AI Immersion", "沉浸", Vector2.zero, new Vector2(38, 24),
                () => SetImmersionHidden(true), fontSize: 10);
            Anchor((RectTransform)immersionBtn.transform, new Vector2(0, 1), new Vector2(71, -43));

            settings = LovePlusTexturedButton.Create(chromeRoot, font, "AI Settings", "配置", Vector2.zero, new Vector2(42, 24), configure, fontSize: 10);
            Anchor((RectTransform)settings.transform, Vector2.one, new Vector2(-27, -43));
            historyToggle = LovePlusTexturedButton.Create(chromeRoot, font, "AI History Toggle", "记录", Vector2.zero, new Vector2(38, 24),
                () =>
                {
                    if (archive != null) ShowArchive(0);
                    else SetHistoryExpanded(!historyExpanded);
                }, fontSize: 10);
            Anchor((RectTransform)historyToggle.transform, Vector2.one, new Vector2(-71, -43));

            status = Label(chromeRoot, "AI Status", 8);
            Anchor(status.rectTransform, new Vector2(.5f, 1), new Vector2(0, -62));
            status.rectTransform.sizeDelta = new Vector2(226, 16); status.alignment = TextAnchor.MiddleCenter; Outline(status);

            // Clean LovePlus-style single-speaker subtitle card (shown by default when history drawer is collapsed).
            subtitleBar = Rect(chromeRoot, "AI Subtitle Bar");
            subtitleGroup = subtitleBar.gameObject.AddComponent<CanvasGroup>();
            var subBg = subtitleBar.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            subBg.ConfigureBorder(5, 1, new Color32(169, 213, 214, 235));
            subBg.color = new Color(1f, 1f, 1f, 0.86f);
            subBg.raycastTarget = true;
            var subBtn = subtitleBar.gameObject.AddComponent<Button>();
            subBtn.targetGraphic = subBg;
            subBtn.transition = Selectable.Transition.None;
            subBtn.onClick.AddListener(() => SetHistoryExpanded(true));
            var subtitleViewport = Rect(subtitleBar, "AI Subtitle Viewport");
            Stretch(subtitleViewport, new Vector2(8, 4), new Vector2(-8, -4));
            subtitleViewport.gameObject.AddComponent<Image>().color = Color.clear;
            subtitleViewport.gameObject.AddComponent<RectMask2D>();
            subtitleText = Label(subtitleViewport, "AI Subtitle Text", 10);
            subtitleText.rectTransform.anchorMin = new Vector2(0, 1);
            subtitleText.rectTransform.anchorMax = Vector2.one;
            subtitleText.rectTransform.pivot = new Vector2(.5f, 1);
            subtitleText.rectTransform.anchoredPosition = Vector2.zero;
            subtitleText.rectTransform.sizeDelta = Vector2.zero;
            subtitleText.alignment = TextAnchor.MiddleLeft;
            subtitleText.lineSpacing = 1.10f;
            subtitleText.verticalOverflow = VerticalWrapMode.Overflow;
            // Keep the drag handler on the viewport so a drag cancels the parent button's click.
            subtitleScroll = subtitleViewport.gameObject.AddComponent<ScrollRect>();
            subtitleScroll.viewport = subtitleViewport;
            subtitleScroll.content = subtitleText.rectTransform;
            subtitleScroll.horizontal = false;
            subtitleScroll.vertical = false;
            subtitleScroll.movementType = ScrollRect.MovementType.Clamped;
            subtitleScroll.scrollSensitivity = 12;
            var track = Rect(subtitleBar, "AI Subtitle Scrollbar");
            track.anchorMin = Vector2.right;
            track.anchorMax = Vector2.one;
            track.offsetMin = new Vector2(-5, 5);
            track.offsetMax = new Vector2(-3, -5);
            var thumb = Rect(track, "Thumb");
            Stretch(thumb, Vector2.zero, Vector2.zero);
            var tint = thumb.gameObject.AddComponent<Image>();
            tint.color = new Color32(45, 127, 133, 190);
            tint.raycastTarget = false;
            var indicator = track.gameObject.AddComponent<Scrollbar>();
            indicator.transition = Selectable.Transition.None;
            indicator.navigation = new Navigation { mode = Navigation.Mode.None };
            indicator.direction = Scrollbar.Direction.BottomToTop;
            indicator.handleRect = thumb;
            subtitleScroll.verticalScrollbar = indicator;

            // Full scrollable transcript drawer (kept active in hierarchy via CanvasGroup for smoke-test compatibility).
            history = Rect(chromeRoot, "AI Conversation");
            historyGroup = history.gameObject.AddComponent<CanvasGroup>();
            var histBg = history.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            histBg.ConfigureBorder(5, 1, new Color32(169, 213, 214, 220));
            histBg.color = new Color(1f, 1f, 1f, 0.88f);
            var viewport = Rect(history, "AI Conversation Viewport"); Stretch(viewport, new Vector2(6, 4), new Vector2(-6, -4));
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            transcript = Label(viewport, "AI Transcript", 9); Outline(transcript);
            transcript.alignment = TextAnchor.UpperLeft; transcript.verticalOverflow = VerticalWrapMode.Overflow;
            transcript.lineSpacing = 1.08f;
            transcript.rectTransform.anchorMin = new Vector2(0, 1); transcript.rectTransform.anchorMax = Vector2.one;
            transcript.rectTransform.pivot = new Vector2(.5f, 1); transcript.rectTransform.sizeDelta = Vector2.zero;
            transcript.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll = history.gameObject.AddComponent<ScrollRect>(); scroll.viewport = viewport; scroll.content = transcript.rectTransform;
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;

            composer = Rect(chromeRoot, "AI Composer");
            voiceHoldBtn = LovePlusTexturedButton.Create(composer, font, "AI Voice Hold", "语音", Vector2.zero, new Vector2(42, 30), null, fontSize: 10);
            var voiceRect = (RectTransform)voiceHoldBtn.transform;
            Anchor(voiceRect, new Vector2(0, .5f), Vector2.zero); voiceRect.pivot = new Vector2(0, .5f);
            var holdTrigger = voiceHoldBtn.gameObject.AddComponent<LovePlusAiHoldButtonTrigger>();
            holdTrigger.Pressed = () =>
            {
                if (disposed || !ready || busy) return;
                voiceHolding = true;
                RefreshSend();
                voiceHoldStart?.Invoke();
            };
            holdTrigger.Released = () =>
            {
                if (!voiceHolding) return;
                voiceHolding = false;
                RefreshSend();
                if (!disposed) voiceHoldRelease?.Invoke();
            };

            var input = Rect(composer, "AI Text Input"); Stretch(input, new Vector2(46, 0), new Vector2(-52, 0));
            var border = input.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            border.ConfigureBorder(4, 1, new Color32(169, 213, 214, 255)); border.color = new Color(1, 1, 1, .94f);
            input.gameObject.AddComponent<RectMask2D>();
            Input = input.gameObject.AddComponent<InputField>(); Input.targetGraphic = border; Input.transition = Selectable.Transition.None;
            Input.textComponent = Label(input, "AI Input Text", 11);
            Stretch(Input.textComponent.rectTransform, new Vector2(6, 3), new Vector2(-6, -3));
            Input.textComponent.alignment = TextAnchor.MiddleLeft;
            var placeholder = Label(input, "AI Placeholder", 10); Stretch(placeholder.rectTransform, new Vector2(6, 3), new Vector2(-6, -3));
            placeholder.text = "想和她说些什么？"; placeholder.color = new Color(.4f, .45f, .45f); placeholder.alignment = TextAnchor.MiddleLeft;
            Input.placeholder = placeholder; Input.characterLimit = LovePlusAiConversation.InputLimit; Input.lineType = InputField.LineType.MultiLineNewline;
            Input.selectionColor = new Color(.25f, .9f, .95f, .3f); Input.onValueChanged.AddListener(_ => RefreshSend());
            send = LovePlusTexturedButton.Create(composer, font, "AI Send", "发送", Vector2.zero, new Vector2(48, 30), () =>
            { if (!disposed) { if (busy) this.cancel(); else if (!string.IsNullOrWhiteSpace(Input.text)) this.submit(); } }, fontSize: 11);
            var sendRect = (RectTransform)send.transform; Anchor(sendRect, new Vector2(1, .5f), Vector2.zero); sendRect.pivot = new Vector2(1, .5f);
            SetHistoryExpanded(false);
            SetBottom(0); RefreshSend();
        }
        private string channel;
        private LovePlusAiMemoryStore archive;
        private LovePlusContextTrace smsContext;
        private int archiveGirl;
        private Action<string> forget;

        internal void BindArchive(LovePlusAiMemoryStore store, int girl, LovePlusContextTrace sms, Action<string> onForget)
        {
            archive = store;
            archiveGirl = girl;
            forget = onForget;
            smsContext = sms;
            historyToggle.Label.text = "记录";
        }

        private void ShowArchive(int page)
        {
            const int size = 4;
            var mem = archive.ForGirl(archiveGirl);
            int count = mem.floors.Count;
            int pages = Math.Max(1, (count + size - 1) / size);
            page = Mathf.Clamp(page, 0, pages - 1);
            var caption = channel == null ? "通信记录" : "通话与见面";
            var text = new StringBuilder();
            if (archive.SaveFailed) text.AppendLine("本机读写失败，记录可能不完整。");
            text.AppendLine("按最近一次成功回复标记上下文。");
            if (count == 0) text.AppendLine(mem.recent_topics.Count == 0 ?
                "还没有完成的对话。" : "旧版只保留了片段，没有完整对话。");
            for (int i = count - 1 - page * size; i >= Math.Max(0, count - (page + 1) * size); i--)
            {
                var floor = mem.floors[i];
                text.AppendLine().AppendLine($"第 {floor.number} 轮 · {floor.channel} · {floor.at}" +
                    (floor.HerOpening ? " · 她先开口" : ""))
                    .AppendLine(LovePlusContextTrace.Label(mem.context, floor.id));
                var reference = LovePlusContextTrace.OtherChannel(smsContext, floor.id, "短信");
                if (reference != null) text.AppendLine(reference);
                if (!floor.HerOpening) text.AppendLine("我　" + floor.sent);
                text.AppendLine(LovePlusAiContext.Names[archiveGirl] + "　" + floor.Dialogue);
            }
            var frame = ScrollDialog($"{caption}  {page + 1}/{pages}", text.ToString());
            logText.fontSize = 10;
            logText.lineSpacing = 1.14f;
            if (count > 0 && ready && !busy)
                LovePlusTexturedButton.Create(frame, font, "Manage Floors", "管理",
                    new Vector2(104, 147), new Vector2(42, 23), () => ManageFloors(page, size), fontSize: 10);
            void Nav(string id, string name, int x, Action onClick) =>
                LovePlusTexturedButton.Create(frame, font, id, name, new Vector2(x, -149), new Vector2(58, 25), onClick, fontSize: 10);
            if (page > 0) Nav("Newer Floors", "较新", -93, () => ShowArchive(page - 1));
            Nav("AI Current Chat", historyExpanded ? "看字幕" : "本次", -31,
                () => { CloseModal(); SetHistoryExpanded(!historyExpanded); });
            Nav("AI Modal Close", "关闭", 31, CloseModal);
            if (page + 1 < pages) Nav("Older Floors", "更早", 93, () => ShowArchive(page + 1));
        }

        private void ManageFloors(int page, int size)
        {
            var choices = new List<(string, Action)>();
            var floors = archive.ForGirl(archiveGirl).floors;
            for (int i = floors.Count - 1 - page * size; i >= Math.Max(0, floors.Count - (page + 1) * size); i--)
            {
                var floor = floors[i];
                choices.Add(($"删除第 {floor.number} 轮 · {floor.at}", () =>
                    ShowOptions($"删除第 {floor.number} 轮及关联笔记？", new (string, Action)[]
                    {
                        ("取消", () => ShowArchive(page)),
                        ("确认删除，无法恢复", () =>
                        {
                            if (busy || !ready) return;
                            if (!archive.DeleteFloor(archiveGirl, floor.id))
                            { SetStatus("未能删除，请检查本机存储。"); return; }
                            forget?.Invoke(floor.id);
                            lines.Clear();
                            transcript.text = subtitleText.text = "";
                            ShowArchive(page);
                        })
                    }, () => ShowArchive(page))));
            }
            ShowOptions("管理本页对话", choices, () => ShowArchive(page));
        }

        internal void SetChannel(string caption, bool hangUp, bool canSpeak, Action minimize = null)
        {
            channel = caption;
            subtitleBar.gameObject.SetActive(false);
            if (hangUp && minimize == null)
            {
                LovePlusUiOverlayLayer.Apply(title.gameObject);
                title.GetComponent<Canvas>().sortingOrder = Root.GetComponent<Canvas>().sortingOrder + 1;
            }
            back.Label.text = hangUp ? "挂断" : "返回";
            settings.gameObject.SetActive(false);
            immersionBtn.gameObject.SetActive(minimize != null);
            if (minimize != null)
            {
                immersionBtn.Label.text = "小窗";
                immersionBtn.onClick.RemoveAllListeners();
                immersionBtn.onClick.AddListener(() => minimize());
            }
            Anchor((RectTransform)historyToggle.transform, Vector2.one, new Vector2(-27, -43));
            voiceHoldBtn.gameObject.SetActive(canSpeak);
            if (!canSpeak) ((RectTransform)Input.transform).offsetMin = Vector2.zero;
        }

        public void SetStatus(string value) { if (!disposed && status != null) status.text = value; }
        internal void SetCompanionControl(string label, Action action)
        {
            immersionBtn.gameObject.SetActive(true);
            immersionBtn.Label.text = label;
            immersionBtn.onClick.RemoveAllListeners();
            immersionBtn.onClick.AddListener(() => action());
        }

        public void SetReady(bool value) { if (disposed) return; ready = value; RefreshSend(); }
        public void SetBusy(bool value) { if (disposed) return; busy = value; RefreshSend(); }
        public void SetHistoryExpanded(bool expanded)
        {
            if (disposed) return;
            historyExpanded = expanded;
            if (historyGroup != null)
            {
                historyGroup.alpha = expanded ? 1f : 0f;
                historyGroup.blocksRaycasts = expanded;
                historyGroup.interactable = expanded;
            }
            if (subtitleGroup != null)
            {
                subtitleGroup.alpha = expanded ? 0f : 1f;
                subtitleGroup.blocksRaycasts = !expanded;
                subtitleGroup.interactable = !expanded;
            }
            if (historyToggle != null)
                historyToggle.Label.text = expanded && archive == null ? "字幕" : "记录";
        }

        public void SetImmersionHidden(bool hidden)
        {
            if (disposed) return;
            if (hidden) { CloseModal(); Input.DeactivateInputField(); }
            immersionHidden = hidden;
            if (chromeGroup != null)
            {
                chromeGroup.alpha = hidden ? 0f : 1f;
                chromeGroup.blocksRaycasts = !hidden;
                chromeGroup.interactable = !hidden;
            }
        }

        private void RefreshSend()
        {
            if (send == null) return;
            send.Label.text = busy ? "停止" : "发送"; send.interactable = busy || ready && !string.IsNullOrWhiteSpace(Input.text);
            Input.interactable = ready && !busy && !voiceHolding;
            if (voiceHoldBtn != null)
            {
                voiceHoldBtn.Label.text = voiceHolding ? "松开" : "语音";
                voiceHoldBtn.interactable = ready && !busy;
            }
        }
        public void ResetConversation(string greeting)
        {
            lines.Clear(); Input.text = string.Empty;
            SetSubtitle(null, greeting);
            Append(null, greeting);
        }
        public void SetSubtitle(string speaker, string cleanText)
        {
            if (disposed || subtitleText == null || string.IsNullOrWhiteSpace(cleanText)) return;
            if (channel != null) subtitleBar.gameObject.SetActive(true);
            const string offlineNotice = "\n（当前为离线演示模式，配置在线服务后可开启自由对话与日语语音）";
            var dialogue = cleanText.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (dialogue.EndsWith(offlineNotice, StringComparison.Ordinal))
                dialogue = dialogue.Substring(0, dialogue.Length - offlineNotice.Length).TrimEnd();
            var shortName = speaker == "高岭爱花" ? "爱花" : speaker == "小早川凛子" ? "凛子" : speaker == "姊崎宁宁" ? "宁宁" : speaker;
            subtitleText.text = string.IsNullOrEmpty(shortName) ? dialogue : shortName + "：" + dialogue;
            subtitleScroll.StopMovement();
            subtitleText.rectTransform.anchoredPosition = Vector2.zero;
            subtitleLayoutLift = -1;
            FitSubtitle();
        }
        public void Append(string speaker, string value, string cleanSubtitleOverride = null)
        {
            if (disposed) return;
            lines.Add((string.IsNullOrEmpty(speaker) ? "" : speaker + "：") + value);
            if (lines.Count > 26) lines.RemoveAt(0);
            transcript.text = string.Join("\n", lines);
            if (cleanSubtitleOverride != null)
                SetSubtitle(speaker, cleanSubtitleOverride);
            else if (speaker != "系统")
                SetSubtitle(speaker, StripLeadingStageAnnotation(value));
            LayoutRebuilder.ForceRebuildLayoutImmediate(transcript.rectTransform);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 0;
            LayoutRebuilder.ForceRebuildLayoutImmediate(transcript.rectTransform);
            scroll.verticalNormalizedPosition = 0;
        }
        private static string StripLeadingStageAnnotation(string text)
        {
            if (string.IsNullOrEmpty(text) || text[0] != '（') return text;
            var close = text.IndexOf('）');
            return close > 0 && close + 1 < text.Length && text.Substring(0, close).Contains(" · ")
                ? text.Substring(close + 1).TrimStart()
                : text;
        }
        public LovePlusAiTouchSurface AttachTouchSurface(Func<Vector2, byte> regionResolver,
            Action<LovePlusAiTouchKind, byte> handler, Action backgroundTapHandler = null) =>
            disposed ? null : LovePlusAiTouchSurface.Attach(Root.transform, regionResolver, handler, backgroundTapHandler);

        public void ShowOptions(string caption, IReadOnlyList<(string label, Action select)> choices, Action returnTo = null,
            int page = 0, Func<string, IReadOnlyList<(string label, Action select)>> lookup = null, string query = "")
        {
            var singlePageNine = lookup == null && choices.Count == 9 && page == 0;
            var singlePageEight = lookup == null && choices.Count == 8 && page == 0;
            var singlePageSeven = lookup == null && choices.Count == 7 && page == 0;
            var pageSize = singlePageNine ? 9 : singlePageEight ? 8 : singlePageSeven ? 7 : 6;
            var modalH = lookup != null ? 330 : singlePageNine ? 370 : singlePageEight ? 344 : singlePageSeven ? 318 : 285;
            var frame = OpenModal(caption, modalH);
            if (lookup != null)
            {
                var search = Rect(frame, "AI Performance Search");
                search.anchoredPosition = new Vector2(-26, 113);
                search.sizeDelta = new Vector2(176, 24);
                var background = search.gameObject.AddComponent<Image>();
                background.color = new Color(1, 1, 1, .92f);
                var field = search.gameObject.AddComponent<InputField>();
                field.targetGraphic = background;
                field.textComponent = Label(search, "AI Search Text", 11);
                field.textComponent.alignment = TextAnchor.MiddleLeft;
                Stretch(field.textComponent.rectTransform, new Vector2(5, 0), new Vector2(-5, 0));
                var placeholder = Label(search, "AI Search Hint", 10);
                placeholder.text = "搜索名称或编号";
                placeholder.color = new Color(.4f, .45f, .45f);
                placeholder.alignment = TextAnchor.MiddleLeft;
                Stretch(placeholder.rectTransform, new Vector2(5, 0), new Vector2(-5, 0));
                field.placeholder = placeholder;
                field.characterLimit = 48;
                field.text = query;
                void Filter()
                {
                    var value = field.text.Trim();
                    ShowOptions(caption, lookup(value), returnTo, lookup: lookup, query: value);
                }
                LovePlusTexturedButton.Create(frame, font, "AI Search Apply", "搜索",
                    new Vector2(91, 113), new Vector2(47, 24), Filter, fontSize: 10);
            }
            var count = Mathf.Min(pageSize, choices.Count - page * pageSize);
            var startY = singlePageNine ? 122f : singlePageEight ? 109f : singlePageSeven ? 96f : 82f;
            var stepY = singlePageNine ? 26.5f : singlePageEight ? 27.5f : singlePageSeven ? 28f : 29f;
            var btnH = singlePageNine ? 23.5f : (singlePageEight || singlePageSeven) ? 24f : 25f;
            for (var i = 0; i < count; i++)
            {
                var choice = choices[page * pageSize + i];
                LovePlusTexturedButton.Create(frame, font, "AI Option " + (page * pageSize + i), choice.label,
                    new Vector2(0, startY - i * stepY), new Vector2(228, btnH), () => { CloseModal(); choice.select?.Invoke(); }, fontSize: 11);
            }
            if (choices.Count == 0) ModalLabel(frame, "当前没有可用项目", new Vector2(0, 40), new Vector2(220, 40), 11);
            if (choices.Count > pageSize)
            {
                var prev = LovePlusTexturedButton.Create(frame, font, "AI Previous", "上一页", new Vector2(-80, -103), new Vector2(64, 24),
                    () => ShowOptions(caption, choices, returnTo, page - 1, lookup, query), fontSize: 10); prev.interactable = page > 0;
                ModalLabel(frame, (page + 1) + "/" + ((choices.Count + pageSize - 1) / pageSize), new Vector2(0, -103), new Vector2(60, 20), 10);
                var next = LovePlusTexturedButton.Create(frame, font, "AI Next", "下一页", new Vector2(80, -103), new Vector2(64, 24),
                    () => ShowOptions(caption, choices, returnTo, page + 1, lookup, query), fontSize: 10); next.interactable = (page + 1) * pageSize < choices.Count;
            }
            LovePlusTexturedButton.Create(frame, font, "AI Modal Close", returnTo == null ? "关闭" : "返回",
                new Vector2(0, singlePageNine ? -162 : singlePageEight ? -149 : singlePageSeven ? -136 : -125), new Vector2(84, 25),
                () => { CloseModal(); returnTo?.Invoke(); }, fontSize: 11);
        }
        private RectTransform ScrollDialog(string caption, string content)
        {
            var frame = OpenModal(caption, 340);
            var area = Rect(frame, "AI Log Scroll"); Stretch(area, new Vector2(14, 45), new Vector2(-14, -37));
            area.gameObject.AddComponent<Image>().color = Color.clear; area.gameObject.AddComponent<RectMask2D>();
            logText = Label(area, "AI Log Details", 9); logText.alignment = TextAnchor.UpperLeft;
            logText.rectTransform.anchorMin = new Vector2(0, 1); logText.rectTransform.anchorMax = Vector2.one;
            logText.rectTransform.pivot = new Vector2(.5f, 1); logText.rectTransform.sizeDelta = Vector2.zero;
            logText.verticalOverflow = VerticalWrapMode.Overflow; logText.text = content;
            logText.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var view = area.gameObject.AddComponent<ScrollRect>(); view.viewport = area; view.content = logText.rectTransform; view.horizontal = false;
            view.movementType = ScrollRect.MovementType.Clamped;
            return frame;
        }
        public void ShowLog(Func<string> source, Action returnTo)
        {
            var frame = ScrollDialog("会话日志", source());
            logSource = source;
            LovePlusTexturedButton.Create(frame, font, "AI Modal Close", "返回", new Vector2(0, -149), new Vector2(84, 25),
                () => { CloseModal(); returnTo(); }, fontSize: 11);
        }
        public Font Font => font;
        public RectTransform OpenCustomModal(string caption, float height) => OpenModal(caption, height);

        private RectTransform OpenModal(string caption, float height)
        {
            CloseModal(); Input.DeactivateInputField();
            var blocker = Rect(Root.transform, "AI Modal"); Stretch(blocker, Vector2.zero, Vector2.zero); modal = blocker.gameObject;
            blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .18f);
            var frame = LovePlusWindowFrame.Create(blocker, "AI Telephone Dialog", LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(268, height)).rectTransform;
            modalFrame = frame; modalHeight = height; FitModal();
            ModalLabel(frame, caption, new Vector2(0, height / 2 - 23), new Vector2(236, 25), 13);
            return frame;
        }
        private void ModalLabel(Transform parent, string text, Vector2 position, Vector2 size, int fontSize)
        { var label = Label(parent, "AI Modal Label", fontSize); label.text = text; label.alignment = TextAnchor.MiddleCenter; label.rectTransform.anchoredPosition = position; label.rectTransform.sizeDelta = size; }
        private void FitModal()
        {
            if (modalFrame == null) return;
            var rootRect = (RectTransform)Root.transform;
            var canvas = rootRect.GetComponentInParent<Canvas>()?.rootCanvas;
            var kbHeight = TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0f;
            var kbUnits = canvas != null && kbHeight > 0f ? kbHeight / Mathf.Max(.01f, canvas.scaleFactor) : 0f;
            var available = rootRect.rect.size - new Vector2(16, 70 + kbUnits * 0.55f);
            var scale = Mathf.Clamp(Mathf.Min(1, available.x / 268, available.y / modalHeight), .1f, 1);
            modalFrame.localScale = Vector3.one * scale;
            modalFrame.anchoredPosition = kbUnits > 0f ? new Vector2(0f, Mathf.Min(90f, kbUnits * 0.28f)) : Vector2.zero;
        }
        public void CloseModal()
        {
            if (modal == null) return;
            modal.SetActive(false); UnityEngine.Object.Destroy(modal); modal = null; modalFrame = null; logText = null; logSource = null;
        }
        private void SetBottom(float lift)
        {
            keyboardLift = lift;
            composer.anchorMin = history.anchorMin = subtitleBar.anchorMin = Vector2.zero;
            composer.anchorMax = history.anchorMax = subtitleBar.anchorMax = new Vector2(1, 0);
            composer.offsetMin = new Vector2(8, 7 + lift); composer.offsetMax = new Vector2(-8, 39 + lift);
            FitSubtitle();
            history.offsetMin = new Vector2(8, 43 + lift); history.offsetMax = new Vector2(-8, 128 + lift);
        }
        private void FitSubtitle()
        {
            var size = ((RectTransform)Root.transform).rect.size;
            if (subtitleLayoutSize == size && Mathf.Approximately(subtitleLayoutLift, keyboardLift)) return;
            subtitleLayoutSize = size;
            subtitleLayoutLift = keyboardLift;
            const float minimumHeight = 40;
            const float verticalPadding = 8;
            const float topClearance = 74;
            var bottom = 43 + keyboardLift;
            var availableHeight = Mathf.Max(0, size.y - bottom - topClearance);
            // Preserve the actor's face in portrait even when several paragraphs arrive together.
            var maximumHeight = Mathf.Min(96, Mathf.Min(availableHeight, Mathf.Max(minimumHeight, availableHeight * .5f)));
            subtitleBar.offsetMin = new Vector2(8, bottom);
            // Set the width before asking Unity to measure the wrapped text.
            subtitleBar.offsetMax = new Vector2(-8, subtitleBar.offsetMax.y);
            var textHeight = subtitleScroll.viewport.rect.width > 0 ? Mathf.Ceil(subtitleText.preferredHeight) : 0;
            var height = Mathf.Min(Mathf.Max(minimumHeight, textHeight + verticalPadding), maximumHeight);
            var lines = subtitleText.cachedTextGeneratorForLayout.lineCount;
            if (lines > 1 && textHeight + verticalPadding > height)
            {
                var lineHeight = textHeight / lines;
                var wholeLines = Mathf.Floor((height - verticalPadding) / lineHeight);
                if (wholeLines >= 1) height = Mathf.Ceil(wholeLines * lineHeight) + verticalPadding;
            }
            subtitleBar.offsetMax = new Vector2(-8, bottom + height);
            var viewportHeight = Mathf.Max(0, height - verticalPadding);
            var scrollable = textHeight > viewportHeight;
            subtitleScroll.vertical = scrollable;
            subtitleScroll.verticalScrollbar.gameObject.SetActive(scrollable);
            subtitleText.alignment = scrollable ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            subtitleText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(textHeight, viewportHeight));
            if (!scrollable)
            {
                subtitleScroll.StopMovement();
                subtitleText.rectTransform.anchoredPosition = Vector2.zero;
            }
        }
        private bool wasInputFocused;
        public void Tick(DateTime now, int girl, string scheduleTag = null)
        {
            if (disposed) return;
            if (Input.isFocused && !wasInputFocused) onInputFocused?.Invoke();
            wasInputFocused = Input.isFocused;
            title.Label.text = (channel ?? "AI") + " · " + new[] { "爱花", "凛子", "宁宁" }[girl];
            var compactTag = string.IsNullOrEmpty(scheduleTag) ? null :
                scheduleTag.Length <= 6 ? scheduleTag : scheduleTag.Substring(0, 5) + "…";
            date.text = string.IsNullOrEmpty(compactTag)
                ? now.ToString("MM/dd HH:mm")
                : now.ToString("MM/dd HH:mm") + " · " + compactTag;
            var rect = (RectTransform)Root.transform; var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var safeBottom = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(new Vector3(0, rect.rect.yMin, 0))).y;
            var keyboard = TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0;
            SetBottom(modal == null && keyboard > 0 ? Mathf.Max(0, keyboard - safeBottom) / Mathf.Max(.01f, canvas.scaleFactor) : 0);
            FitModal();
            if (logText != null && logSource != null) { var text = logSource(); if (logText.text != text) logText.text = text; }
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true; CloseModal(); Input.DeactivateInputField();
            Input.onValueChanged.RemoveAllListeners(); send.onClick.RemoveAllListeners(); back.onClick.RemoveAllListeners(); settings.onClick.RemoveAllListeners();
            Root.SetActive(false); title.gameObject.SetActive(false); UnityEngine.Object.Destroy(Root); UnityEngine.Object.Destroy(title.gameObject);
        }
        private static void Outline(Text text)
        { var outline = text.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(1, 1, 1, .8f); outline.effectDistance = new Vector2(.45f, -.45f); }
        private static void Anchor(RectTransform rect, Vector2 anchor, Vector2 position)
        { rect.anchorMin = rect.anchorMax = anchor; rect.anchoredPosition = position; }
        private static RectTransform Rect(Transform parent, string name)
        { var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false); return rect; }
        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
        { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = min; rect.offsetMax = max; }
        private Text Label(Transform parent, string name, int size)
        {
            var text = Rect(parent, name).gameObject.AddComponent<Text>(); LovePlusFonts.Bind(text, font);
            text.fontSize = size; text.color = LovePlusTitleBar.TitleColor; text.supportRichText = false; text.raycastTarget = false; return text;
        }
    }
}
