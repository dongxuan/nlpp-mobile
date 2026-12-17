using System;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Task6c visible status, original first-entry guide and exit input.
    /// This panel never completes audio, scripts, appearance loads or activity.</summary>
    public sealed class LovePlusLplusHomePanel : IDisposable
    {
        private sealed class GuideWait : LovePlusLplusHomeSession.IDialog
        { public bool Complete { get; set; } public int Result { get; set; } }
        private readonly Font font;
        private readonly Func<int, int, string> originalText;
        private readonly Action exit;
        private readonly Text activity;
        private readonly Text date;
        private readonly Func<bool> hasMail, hasCall;
        private readonly LovePlusLplusHud hud;
        private readonly LovePlusLplusKeywordBubbles keywords;
        internal bool HasReplyBubbles => keywords.HasVisibleChoices;
        private readonly Button exitButton;
        private readonly Button toolsButton;
        private GameObject guideRoot;
        private GuideWait pendingGuide;
        private bool disposed;
        public GameObject Root { get; }
        public LovePlusTitleBar TitleBar { get; }

        public LovePlusLplusHomePanel(Transform parent, Font font, Func<int, int, string> originalText, Action exit,
            Action settings = null, Action tools = null, Transform titleParent = null,
            Func<bool> hasMail = null, Func<bool> hasCall = null)
        {
            this.font = font ?? throw new ArgumentNullException(nameof(font));
            this.originalText = originalText ?? throw new ArgumentNullException(nameof(originalText));
            this.exit = exit ?? throw new ArgumentNullException(nameof(exit));
            this.hasMail = hasMail; this.hasCall = hasCall;
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            Root = Rect("Lplus Home", parent, Vector2.zero, Vector2.zero);
            var rect = (RectTransform)Root.transform; rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            TitleBar = LovePlusTitleBar.CreateScreen(titleParent ?? Root.transform, font, "Lplus Title Bar", "");
            TitleBar.ShowShadow = false;
            TitleBar.ThinShadowPixels = 2;
            activity = TitleBar.Label; activity.name = "Lplus Activity";
            activity.rectTransform.anchoredPosition = new Vector2(74,0);
            activity.rectTransform.sizeDelta = new Vector2(80,27);
            activity.alignment = TextAnchor.MiddleRight;
            date = Label("Lplus Date", TitleBar.transform, "", new Vector2(-43,0), new Vector2(144,27), 11);
            date.color = LovePlusTitleBar.TitleColor; date.alignment = TextAnchor.MiddleLeft;
            date.horizontalOverflow = HorizontalWrapMode.Overflow;
            hud = new LovePlusLplusHud(TitleBar.transform, font);
            var bubbles = Rect("Lplus Keywords", Root.transform, Vector2.zero, Vector2.zero);
            var bubbleRect = (RectTransform)bubbles.transform;
            bubbleRect.anchorMin = Vector2.zero; bubbleRect.anchorMax = Vector2.one;
            bubbleRect.offsetMin = bubbleRect.offsetMax = Vector2.zero;
            keywords = bubbles.AddComponent<LovePlusLplusKeywordBubbles>(); keywords.Initialize(font);
            exitButton = Footer("Lplus Exit", "结束对话", false, () =>
            { if(!disposed && exitButton.interactable && pendingGuide==null) this.exit(); });
            if (tools != null)
                toolsButton = Footer("Lplus Tools", "菜单", true, () =>
                { if (!disposed && toolsButton.interactable && pendingGuide == null) tools(); });
        }
        public void Refresh(LovePlusLplusHomeSession session)
        {
            if(disposed) return;
            if(session==null)throw new ArgumentNullException(nameof(session));
            // Tick retires TimeTools before the host commits the completed
            // task. Never query those owners during the final UI refresh.
            if (session.Complete)
            {
                TitleBar.gameObject.SetActive(false); Root.SetActive(false);
                return;
            }
            var status = session.ScriptState.Status;
            if (session.Current.Clock != default)
                date.text = session.Current.Clock.ToString("MM/dd", System.Globalization.CultureInfo.InvariantCulture) +
                    "（" + "日一二三四五六"[(int)session.Current.Clock.DayOfWeek] + "） " +
                    session.Current.Clock.ToString("tt hh:mm", System.Globalization.CultureInfo.InvariantCulture);
            hud.Refresh(hasMail?.Invoke() == true, hasCall?.Invoke() == true,
                session.TimeTools?.AlarmEnabled == true, session.TimeTools?.TimerEnabled == true,
                session.TimeTools?.RemainingMilliseconds ?? 0);
            //The view exists before task initialization/appearance completes.
            //Keep that unpublished label hidden until its actual producer runs.
            activity.enabled = status.IsKnown;
            if (status.IsKnown)
                activity.text = status.TextItem.HasValue ? originalText(0x4000,status.TextItem.Value) : string.Empty;
            var modal = pendingGuide != null || session.NativeState == 17;
            var showActions = !modal && (session.CanExit || session.CanEndConversation || session.CanOpenTools);
            var showWords = !modal && session.Conversation != null && session.Shared.ReadBits(0x30, 0x1000000) == 0 &&
                session.NativeState is 9 or 13 or 15;
            keywords.Refresh(session, showWords);
            exitButton.interactable = (session.CanExit || session.CanEndConversation) && pendingGuide==null;
            ((LovePlusTexturedButton)exitButton).Label.text = session.CanEndConversation && session.NativeState == 13 &&
                session.Conversation.KeywordMode != 0 ? "返回" : "结束对话";
            exitButton.gameObject.SetActive(showActions);
            if (toolsButton != null) toolsButton.interactable = session.CanOpenTools && pendingGuide == null;
            if (toolsButton != null) toolsButton.gameObject.SetActive(showActions);
        }
        public LovePlusLplusHomeSession.IWait ShowSettings(LovePlusLplusSettings settings, Action applied)
        {
            if (disposed || pendingGuide != null) throw new InvalidOperationException("L+ settings owner is unavailable.");
            pendingGuide = new GuideWait(); var captured = pendingGuide;
            var enabled = settings.EffectsEnabled;
            guideRoot = Rect("Lplus Settings Panel", Root.transform, Vector2.zero, Vector2.zero);
            LovePlusUiOverlayLayer.Apply(guideRoot);
            var blocker = (RectTransform)guideRoot.transform;
            blocker.anchorMin = Vector2.zero;
            blocker.anchorMax = Vector2.one;
            guideRoot.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.42f);
            var frame = LovePlusWindowFrame.Create(blocker, "Lplus Settings Window",
                LovePlusWindowStyle.TelephonePlus, Vector2.zero, new Vector2(224f, 198f));
            frame.raycastTarget = true;
            var title = Label("Settings Title", frame.transform, originalText(0x9600, 0),
                new Vector2(0f, 70f), new Vector2(196f, 24f), 13);
            title.fontStyle = FontStyle.Bold;
            LovePlusTexturedButton toggle = null;
            void RefreshToggle() => toggle.Label.text = originalText(0x9600, 6) + (enabled ? "：开" : "：关");
            toggle = LovePlusTexturedButton.Create(frame.transform, font, "Lplus Settings Toggle", "",
                new Vector2(0f, 22f), new Vector2(184f, 30f), () =>
                {
                    if (!ReferenceEquals(pendingGuide, captured)) return;
                    enabled = !enabled;
                    RefreshToggle();
                }, fontSize: 11);
            RefreshToggle();
            LovePlusStandardButton.Create(frame.transform, font, "Lplus Settings Apply", "确定",
                new Vector2(-48f, -56f), new Vector2(86f, 32f), () =>
                {
                    if (!ReferenceEquals(pendingGuide, captured)) return;
                    settings.SetEffectsEnabled(enabled);
                    applied();
                    CloseGuide(captured, 0);
                });
            LovePlusStandardButton.Create(frame.transform, font, "Lplus Settings Cancel", "取消",
                new Vector2(48f, -56f), new Vector2(86f, 32f), () => CloseGuide(captured, 2));
            exitButton.interactable = false;
            return captured;
        }

        public LovePlusLplusHomeSession.IDialog ShowGuide(int id, int buttonKind)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusLplusHomePanel));
            if (pendingGuide != null) throw new InvalidOperationException("Previous L+ guide is still visible.");
            if (id < 1 || id > 6) throw new ArgumentOutOfRangeException(nameof(id));
            if (buttonKind != (id == 1 ? 8 : id == 6 ? 1 : 6))
                throw new ArgumentOutOfRangeException(nameof(buttonKind));

            var subtitle = originalText(0x11, 0);
            var body = originalText(0x11, id);
            var captured = pendingGuide = new GuideWait();
            guideRoot = Rect("Lplus Guide Input Blocker", Root.transform, Vector2.zero, Vector2.zero);
            LovePlusUiOverlayLayer.Apply(guideRoot);
            var blocker = (RectTransform)guideRoot.transform;
            blocker.anchorMin = Vector2.zero;
            blocker.anchorMax = Vector2.one;
            guideRoot.AddComponent<Image>().color = Color.clear;
            var dialog = LovePlusInformationDialog.Create(blocker, font, "Lplus Original Guide " + id,
                Vector2.zero, "T U T O R I A L", subtitle);
            dialog.ConfirmButton.name = "Lplus Guide Continue";
            dialog.CancelButton.name = "Lplus Guide Skip";
            if (buttonKind == 8)
                dialog.ShowConfirmation(body, () => CloseGuide(captured, 1), () => CloseGuide(captured, 2));
            else
                dialog.ShowAcknowledgement(body, () => CloseGuide(captured, 1), buttonKind == 6 ? "下一步" : "O K");
            exitButton.interactable = false;
            return captured;
        }
        public LovePlusLplusHomeSession.IDialog ShowNotification(int id)
        {
            if (disposed || pendingGuide != null) throw new InvalidOperationException("L+ notification owner is unavailable.");
            pendingGuide = new GuideWait(); var captured = pendingGuide;
            guideRoot = Rect("Lplus Original Notification " + id, Root.transform, Vector2.zero, Vector2.zero);
            LovePlusUiOverlayLayer.Apply(guideRoot);
            var blocker = (RectTransform)guideRoot.transform;
            blocker.anchorMin = Vector2.zero;
            blocker.anchorMax = Vector2.one;
            guideRoot.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.42f);
            var dialog = LovePlusInformationDialog.Create(blocker, font, "Lplus Original Notification Dialog " + id,
                Vector2.zero, "I N F O R M A T I O N", null);
            dialog.ConfirmButton.name = "Lplus Notification Continue";
            dialog.ShowAcknowledgement(originalText(0x23, id), () => CloseGuide(captured, 0), "继续");
            exitButton.interactable = false;
            return captured;
        }

        private void CloseGuide(GuideWait captured,int result)
        {
            if(disposed||!ReferenceEquals(pendingGuide,captured)||captured.Complete)return;
            guideRoot.SetActive(false);Destroy(guideRoot);guideRoot=null;pendingGuide=null;
            captured.Result=result;captured.Complete=true;
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            //Closing the task is cancellation, not a successful guide response.
            pendingGuide=null;
            TitleBar.gameObject.SetActive(false);Destroy(TitleBar.gameObject);
            Root.SetActive(false);Destroy(Root);
        }
        private Button Footer(string name, string caption, bool right, Action action)
        {
            var button=LovePlusTexturedButton.CreateArced(Root.transform,font,name,caption,Vector2.zero,!right,action);
            var rect=(RectTransform)button.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(right?1:0,0);
            rect.anchoredPosition=Vector2.zero;
            return button;
        }
        private Text Label(string name,Transform parent,string value,Vector2 position,Vector2 size,int fontSize)
        {
            var node=Rect(name,parent,position,size);var text=node.AddComponent<Text>();
            LovePlusFonts.Bind(text, font);text.fontSize=fontSize;text.text=value;text.color=new Color(.2f,.16f,.12f);
            text.alignment=TextAnchor.MiddleCenter;text.raycastTarget=false;text.supportRichText=false;
            text.resizeTextForBestFit=true;text.resizeTextMinSize=10;text.resizeTextMaxSize=fontSize;
            return text;
        }
        private Button AddButton(string name,Transform parent,string caption,Vector2 position,Vector2 size,Action action)
        {
            var node=Rect(name,parent,position,size);var image=node.AddComponent<Image>();image.color=new Color(.96f,.87f,.73f);
            var button=node.AddComponent<Button>();button.targetGraphic=image;
            Label("Label",node.transform,caption,Vector2.zero,size,12);
            button.onClick.AddListener(()=>{if(!disposed&&node.activeInHierarchy&&button.interactable)action();});return button;
        }
        private static GameObject Rect(string name,Transform parent,Vector2 position,Vector2 size)
        {
            var node=new GameObject(name,typeof(RectTransform));node.transform.SetParent(parent,false);var rect=(RectTransform)node.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=position;rect.sizeDelta=size;return node;
        }
        private static void Destroy(GameObject target)
        { if(Application.isPlaying)UnityEngine.Object.Destroy(target);else UnityEngine.Object.DestroyImmediate(target); }
    }
}
