using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using LovePlus.AI;

namespace LovePlus.Demo
{
    public sealed class LovePlusAiPanel : IDisposable
    {
        private readonly Font font;
        private readonly LovePlusTitleBar title;
        private readonly Text date, transcript, status, subtitleText;
        private readonly ScrollRect scroll;
        private readonly RectTransform history, composer, subtitleBar;
        private readonly CanvasGroup chromeGroup, historyGroup, subtitleGroup;
        private readonly LovePlusTexturedButton send, back, settings, historyToggle, immersionBtn, voiceHoldBtn;
        private readonly List<string> lines = new List<string>();
        private readonly Action submit, cancel;
        private Action onInputFocused;
        private GameObject modal;
        private RectTransform modalFrame;
        private float modalHeight;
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
                () => SetHistoryExpanded(!historyExpanded), fontSize: 10);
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
            subtitleText = Label(subtitleBar, "AI Subtitle Text", 10);
            Stretch(subtitleText.rectTransform, new Vector2(8, 4), new Vector2(-8, -4));
            subtitleText.alignment = TextAnchor.MiddleLeft;
            subtitleText.lineSpacing = 1.10f;
            subtitleText.verticalOverflow = VerticalWrapMode.Truncate;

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
        public void SetStatus(string value) { if (!disposed) status.text = value; }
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
                historyToggle.Label.text = expanded ? "字幕" : "记录";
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
            // Strip offline notice parenthetical tail on the compact subtitle bar so dialogue stays clean.
            var mainLine = cleanText.Split('\n')[0].Trim();
            var shortName = speaker == "高岭爱花" ? "爱花" : speaker == "小早川凛子" ? "凛子" : speaker == "姊崎宁宁" ? "宁宁" : speaker;
            subtitleText.text = string.IsNullOrEmpty(shortName) ? mainLine : shortName + "：" + mainLine;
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
        public void ShowLog(Func<string> source, Action returnTo)
        {
            var frame = OpenModal("会话日志", 340); logSource = source;
            var area = Rect(frame, "AI Log Scroll"); Stretch(area, new Vector2(14, 45), new Vector2(-14, -37));
            area.gameObject.AddComponent<Image>().color = Color.clear; area.gameObject.AddComponent<RectMask2D>();
            logText = Label(area, "AI Log Details", 9); logText.alignment = TextAnchor.UpperLeft;
            logText.rectTransform.anchorMin = new Vector2(0, 1); logText.rectTransform.anchorMax = Vector2.one;
            logText.rectTransform.pivot = new Vector2(.5f, 1); logText.rectTransform.sizeDelta = Vector2.zero;
            logText.verticalOverflow = VerticalWrapMode.Overflow; logText.text = source();
            logText.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var view = area.gameObject.AddComponent<ScrollRect>(); view.viewport = area; view.content = logText.rectTransform; view.horizontal = false;
            view.movementType = ScrollRect.MovementType.Clamped;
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
            composer.anchorMin = history.anchorMin = subtitleBar.anchorMin = Vector2.zero;
            composer.anchorMax = history.anchorMax = subtitleBar.anchorMax = new Vector2(1, 0);
            composer.offsetMin = new Vector2(8, 7 + lift); composer.offsetMax = new Vector2(-8, 39 + lift);
            subtitleBar.offsetMin = new Vector2(8, 43 + lift); subtitleBar.offsetMax = new Vector2(-8, 83 + lift);
            history.offsetMin = new Vector2(8, 43 + lift); history.offsetMax = new Vector2(-8, 128 + lift);
        }
        private bool wasInputFocused;
        public void Tick(DateTime now, int girl, string scheduleTag = null)
        {
            if (disposed) return;
            if (Input.isFocused && !wasInputFocused) onInputFocused?.Invoke();
            wasInputFocused = Input.isFocused;
            title.Label.text = "AI · " + new[] { "爱花", "凛子", "宁宁" }[girl];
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
