using System;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Visible mode4 menu for an existing free-time task. Menu text
    /// comes from its resource owner. A permitted background click acknowledges
    /// the normal background outcome only; special actions require their owner.</summary>
    public sealed class LovePlusLoverFreeTimePanel : IDisposable
    {
        private readonly Transform parent;
        private readonly Font font;
        private readonly Func<int, string> menuText;
        private LovePlusLoverFreeTimeSession session;
        private int generation;
        private bool disposed;
        public GameObject Root { get; private set; }
        internal LovePlusDateMeal Meal { get; set; }
        internal LovePlusDateStops Stops { get; set; }
        RectTransform invitationSheet;
        LovePlusChoiceButton mealChoice, stopChoice;
        bool hasMeal, hasStop;
        bool openingSpoken;
        Action<bool> submitStop;
        GameObject invitation, skipBeat;
        Action finishBeat;
        internal string Approach { get; private set; }
        GameObject openingCard;
        internal string OpeningId { get; private set; }

        public LovePlusLoverFreeTimePanel(Transform parent, Font font, Func<int, string> menuText)
        {
            this.parent = parent != null ? parent : throw new ArgumentNullException(nameof(parent));
            this.font = font != null ? font : throw new ArgumentNullException(nameof(font));
            this.menuText = menuText ?? throw new ArgumentNullException(nameof(menuText));
        }

        // Supply Show/Close as the FreeTimeSession constructor callbacks.
        public void Show(LovePlusLoverFreeTimeSession owner, int currentGeneration)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusLoverFreeTimePanel));
            if (owner?.Request == null || owner.Generation != currentGeneration ||
                (owner.Request.Mode != 3 && owner.Request.Mode != 4 && owner.Request.Mode != 7 && owner.Request.Mode != 8 && owner.Request.Mode != 11))
                throw new InvalidOperationException("Free-time panel needs its active original task.");
            Hide(); session = owner; generation = currentGeneration;
            Root = new GameObject("Lover Free Time", typeof(RectTransform));
            Root.transform.SetParent(parent, false);
            Stretch((RectTransform)Root.transform);
            LovePlusUiOverlayLayer.Apply(Root);
            if (owner.Request.AllowsBackgroundInteraction)
            {
                // 3b5990 installs feedback13 for every free-time mode;
                // 456528 selects variant3 (Next), returning normal outcome0.
                var next = LovePlusTexturedButton.CreateArced(Root.transform, font, "Free Time Next", "下一步",
                    Vector2.zero, arcOnRight: false, onClick: () =>
                    {
                        if (!disposed && ReferenceEquals(session, owner) && generation == currentGeneration)
                            NotifyBackgroundFeedback(currentGeneration, false);
                    });
                var nextRect = (RectTransform)next.transform;
                nextRect.anchorMin = nextRect.anchorMax = nextRect.pivot = new Vector2(1, 0);
            }
            if (owner.Request.Mode == 11)
            {
                Root.transform.SetAsLastSibling();
                return;
            }
            if (owner.Request.VisibleMenuIds.Count > 0)
            {
                const float buttonWidth = 236f;
                const float buttonHeight = 35f;
                const float buttonGap = 9f;
                const float bottomMargin = 66f;
                var count = owner.Request.VisibleMenuIds.Count;
                var totalHeight = Mathf.Max(0f, count * (buttonHeight + buttonGap) - buttonGap);
                var sheet = new GameObject("Free Time Menu", typeof(RectTransform));
                sheet.transform.SetParent(Root.transform, false);
                var rect = (RectTransform)sheet.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0f);
                rect.pivot = new Vector2(.5f, 0f);
                var viewport = parent as RectTransform;
                var highestBottom = viewport != null && viewport.rect.height > 0f
                    ? Mathf.Max(48f, viewport.rect.height - totalHeight - 46f)
                    : bottomMargin;
                rect.anchoredPosition = new Vector2(0f, Mathf.Min(bottomMargin, highestBottom));
                rect.sizeDelta = new Vector2(buttonWidth, totalHeight);
                if (owner.Request.Mode is 4 or 7 or 8) invitationSheet = rect;
                var index = 0;
                foreach (var menu in owner.Request.VisibleMenuIds)
                {
                    var text = owner.Request.Mode == 8 ? "一起学习" : owner.Request.Mode == 7 ? (menu == 5 ? "一起玩游戏" : menu == 6 ? "一起看 DVD" : "一起听音乐") : menuText(menu);
                    if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Original free-time menu text is unavailable: " + menu);
                    var id = menu;
                    var button = LovePlusDialogueChoiceButton.Create(sheet.transform, font, "Free Time Menu " + id,
                        index, text, new Vector2(0f, -index * (buttonHeight + buttonGap) - buttonHeight * .5f),
                        new Vector2(buttonWidth, buttonHeight));
                    var buttonRect = (RectTransform)button.transform;
                    buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(.5f, 1f);
                    button.interactable = owner.Request.IsMenuEnabled(id);
                    // Player-room mode 7 reuses these IDs for DVDs and music.
                    var dining = owner.Request.Mode == 4 && (id == 6 || id == 7) && button.interactable ? Meal : null;
                    var stop = owner.Request.Mode == 4 && (id == 8 || id == 9) && button.interactable ? Stops : null;
                    if (dining != null)
                    {
                        hasMeal = true;
                        mealChoice = button.GetComponent<LovePlusChoiceButton>();
                    }
                    if (stop != null)
                    {
                        hasStop = true;
                        stopChoice = button.GetComponent<LovePlusChoiceButton>();
                    }
                    var label = dining?.HasPromise == true ? dining.Label : stop?.Label;
                    if (label != null)
                        LovePlusPromiseMarkers.MarkChoice(button.GetComponent<LovePlusChoiceButton>(), font, label, stop != null);
                    void Submit(bool accepted)
                    {
                        if (disposed || !ReferenceEquals(session, owner) || generation != currentGeneration ||
                            button == null || !button.isActiveAndEnabled || !button.IsInteractable()) return;
                        var recorder = Meal;
                        if (!owner.SubmitMenu(currentGeneration, id)) return;
                        // A wish may have replaced the recorder after the button was built.
                        if (dining != null) recorder?.ChooseMeal();
                        stop?.Choose(accepted);
                    }
                    if (stop != null) submitStop = Submit;
                    button.onClick.AddListener(() => Submit(false));
                    index++;
                }
            }
            if (owner.AllowsSpecialInteraction)
            {
                //453bcc SubMenuArrowButton has its own hit target. Native
                //4540d8 click4c ->4579f0 sets UI+90; normal background13 does
                //not set that latch. Keep this separate from the menu rows.
                LovePlusStoryCameraButton.Create(Root.transform, font, "Free Time Action", true,
                    "Open", "OpenPressed", "相机", () =>
                {
                    if (!disposed && ReferenceEquals(session, owner) && generation == currentGeneration)
                        NotifyBackgroundFeedback(currentGeneration, true);
                });
            }
            Root.transform.SetAsLastSibling();
        }

        bool HasSpace => !disposed && session?.Request != null && generation == session.Generation &&
            invitationSheet != null && invitation == null && openingCard == null &&
            (!(parent is RectTransform view) ||
                view.rect.height - invitationSheet.anchoredPosition.y - invitationSheet.sizeDelta.y >= 160f);

        bool CanSuggest => !openingSpoken && Meal?.HasPromise != true && Meal?.Personal != true &&
            Stops?.HasPending != true && Stops?.Personal != true;

        internal bool CanOfferDateOpening => CanSuggest && HasSpace && Root.activeInHierarchy;

        void PlaceConversationCard(GameObject card)
        {
            // The menu is bottom anchored. Keep this strip attached to the top
            // of the viewport even when the canvas changes aspect during a shot.
            var rect = (RectTransform)card.transform;
            rect.SetParent(Root.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            var camera = Root.transform.Find("Free Time Action") as RectTransform;
            float top = Mathf.Max(56f, camera == null ? 0 : -camera.anchoredPosition.y - camera.rect.yMin) + 5f;
            rect.anchoredPosition = new Vector2(0, -top - rect.sizeDelta.y * .5f);
        }

        internal bool OfferDateOpening(string speaker, string id, string line, Func<bool> save, Action reply)
        {
            if (!CanOfferDateOpening || string.IsNullOrEmpty(id) || !LovePlusCompanionSelf.SpokenLine(line)) return false;
            var current = generation;
            bool Active() => !disposed && generation == current && session?.Generation == current && OpeningId == id;
            var card = LovePlusPromiseMarkers.ConversationCard(invitationSheet, font, speaker, line,
                () => { if (Active()) DismissOpening(); }, () => { if (Active()) reply(); });
            // Never present a line the following conversation cannot remember.
            card.SetActive(false);
            PlaceConversationCard(card);
            if (!save()) return false;
            openingSpoken = true;
            OpeningId = id;
            openingCard = card;
            card.SetActive(true);
            return true;
        }

        internal void DismissOpening()
        {
            if (openingCard != null) openingCard.SetActive(false);
            openingCard = null;
            OpeningId = null;
        }

        // Only invoked after the active room has granted enhanced date conversation.
        internal delegate (LovePlusDateMeal meal, int? stop, string approach) Suggestion(bool dining, LovePlusCompanionWorld.Place[] stops);
        internal void OfferDateSuggestion(string speaker, Suggestion ownChoice = null, Func<bool> stillCurrent = null)
        {
            if (!HasSpace) return;
            var prompt = hasMeal ? Meal.Ask(session.Request.Girl) : null;
            bool mealPrompt = prompt != null;
            if (prompt == null && hasStop) prompt = Stops.Ask(session.Request.Girl);
            Action removeHint = null;
            if (prompt == null && ownChoice != null && CanSuggest)
            {
                var dining = hasMeal && Meal.CanSuggest;
                var places = hasStop && Stops.CanAsk ? Stops.Candidates : Array.Empty<LovePlusCompanionWorld.Place>();
                if (!dining && places.Length == 0) return;
                var choice = ownChoice(dining, places);
                if (places.Length != 0 && choice.stop is int spot)
                {
                    prompt = Stops.AskPersonal(session.Request.Girl, spot);
                    if (prompt != null)
                    {
                        if (LovePlusDateStops.CanStage(choice.approach)) Approach = choice.approach;
                        removeHint = LovePlusPromiseMarkers.MarkChoice(stopChoice, font, Stops.Label, true);
                    }
                }
                else if (dining && choice.meal?.Personal == true)
                {
                    prompt = choice.meal.Ask(session.Request.Girl);
                    if (prompt != null)
                    {
                        mealPrompt = true;
                        Meal = choice.meal;
                        removeHint = LovePlusPromiseMarkers.MarkChoice(mealChoice, font, Meal.Label, false);
                    }
                }
            }
            if (prompt == null) return;
            var current = generation;
            var submit = !mealPrompt && Stops.Personal ? submitStop : null;
            invitation = LovePlusPromiseMarkers.ConversationCard(invitationSheet, font, speaker, prompt, () =>
            {
                if (disposed || generation != current || invitationSheet == null) return;
                FinishInvitationBeat();
                removeHint?.Invoke();
                if (mealPrompt) Meal.Defer();
                else Stops.Defer();
            }, null, submit == null ? null : () =>
            {
                if (generation == current && (stillCurrent == null || stillCurrent())) submit(true);
            });
            PlaceConversationCard(invitation);
        }

        // The scene is optional. Its skip button never submits, cancels or delays the native choice.
        internal bool CanPlayInvitationBeat => Approach != null && invitation != null &&
            invitation.activeInHierarchy && !disposed && session?.Generation == generation;

        internal void StartInvitationBeat(Action restore)
        {
            if (!CanPlayInvitationBeat || finishBeat != null) return;
            finishBeat = restore;
            skipBeat = LovePlusPromiseMarkers.SkipInvitationBeat(invitation.transform, font, FinishInvitationBeat);
        }

        internal void FinishInvitationBeat()
        {
            var restore = finishBeat;
            finishBeat = null;
            Approach = null;
            if (skipBeat != null) skipBeat.SetActive(false);
            skipBeat = null;
            restore?.Invoke();
        }

        public void Close(int currentGeneration)
        {
            if (session == null || generation != currentGeneration) return;
            var owner = session;
            Hide();
            // The visible panel is already inactive before its wait ticket can
            // resume. End()/Dispose() cancellation does not manufacture ready.
            owner.CompleteClose(currentGeneration);
        }

        public bool NotifyBackgroundFeedback(int currentGeneration, bool specialAction)
        {
            if (disposed || session?.Request == null || generation != currentGeneration ||
                !session.Request.AllowsBackgroundInteraction) return false;
            return session.SubmitBackgroundFeedback(currentGeneration, specialAction);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private Text Label(Transform target, string value, int size, float height)
        {
            var node = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            node.transform.SetParent(target, false);
            node.GetComponent<LayoutElement>().preferredHeight = height;
            var text = node.GetComponent<Text>(); LovePlusFonts.Bind(text, font); text.text = value; text.fontSize = size;
            text.color = new Color(.23f, .18f, .19f); text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false; text.supportRichText = false;
            text.resizeTextForBestFit = true; text.resizeTextMinSize = 9; text.resizeTextMaxSize = size;
            return text;
        }

        private void Hide()
        {
            FinishInvitationBeat();
            invitation = null;
            submitStop = null;
            DismissOpening();
            invitationSheet = null;
            mealChoice = stopChoice = null;
            hasMeal = hasStop = false;
            if (Root == null) return;
            Root.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(Root);
            else UnityEngine.Object.DestroyImmediate(Root);
            Root = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            session?.End();
            Hide(); session = null;
        }
    }
}
