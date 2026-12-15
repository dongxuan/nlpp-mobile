using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public enum LovePlusMyroomSaveDialogStage
    {
        Hidden,
        SaveConfirmation,
        ReturnConfirmation,
        Saving,
        Confirmation
    }

    /// <summary>
    /// Keeps the original Myroom save/return state machine while delegating
    /// window, text, actions and loading visuals to the common information dialog.
    /// </summary>
    public sealed class LovePlusMyroomSaveDialog : MonoBehaviour
    {
        private const float MinimumSavingSeconds = 0.85f;

        private GameObject root;
        private GameObject buttonsRoot;
        private Text message;
        private LovePlusInformationDialog dialogWindow;
        private Text informationTitle;
        private Font dialogFont;
        private Button noButton, yesButton;
        private GameObject customContent;
        private Func<bool> save;
        private Func<bool> saveAndReturn;
        internal Func<bool, Task<bool>> SaveWhileShowingProgress { private get; set; }
        private Action returnToTitle;
        private Action confirmed, cancelled;
        private Action<uint> playSound;
        private bool playDecisionPressSound;
        private GameObject[] hostObjects = Array.Empty<GameObject>();
        private bool[] hostActiveStates = Array.Empty<bool>();
        private bool hostsCaptured;
        private Coroutine savingCoroutine;
        private Transform pageOwner;
        private Canvas saveTransitionCanvas;

        public LovePlusMyroomSaveDialogStage Stage { get; private set; } =
            LovePlusMyroomSaveDialogStage.Hidden;

        public bool IsVisible => root != null && root.activeSelf;

        public event Action Closed;

        internal void UseWhiteSaveTransition(Canvas canvas) => saveTransitionCanvas = canvas;
        internal void UseSaveAndReturn(Func<bool> action) => saveAndReturn = action;

        public void Initialize(
            Transform parent,
            Font font,
            Func<bool> saveAction,
            Action returnToTitleAction,
            Action<uint> playOriginalSound,
            params GameObject[] hosts)
        {
            if (parent == null)
            {
                throw new ArgumentNullException(nameof(parent));
            }

            save = saveAction ?? throw new ArgumentNullException(nameof(saveAction));
            returnToTitle = returnToTitleAction;
            playSound = playOriginalSound;
            hostObjects = hosts ?? Array.Empty<GameObject>();
            hostActiveStates = new bool[hostObjects.Length];

            pageOwner = parent;
            var hostCanvas = LovePlusSafeArea.ContentCanvasFor(parent);
            root = CreateRectObject("Myroom Save Dialog", hostCanvas != null ? hostCanvas.transform : parent);
            Stretch((RectTransform)root.transform);
            var blocker = root.AddComponent<Image>();
            blocker.color = Color.clear;
            blocker.raycastTarget = true;

            dialogWindow = LovePlusInformationDialog.Create(root.transform, font,
                "Myroom Save Window", Vector2.zero);
            informationTitle = dialogWindow.TitleLabel;
            informationTitle.name = "Myroom Save Information Title";
            message = dialogWindow.MessageLabel;
            message.name = "Myroom Save Message";
            dialogFont = font;
            noButton = dialogWindow.CancelButton;
            yesButton = dialogWindow.ConfirmButton;
            noButton.name = "Myroom Save No Button";
            yesButton.name = "Myroom Save Yes Button";
            dialogWindow.LoadingIndicator.name = "Myroom Save Indicator";
            buttonsRoot = CreateRectObject("Myroom Save Buttons", dialogWindow.transform);
            SetRect((RectTransform)buttonsRoot.transform, Vector2.zero, LovePlusInformationDialog.ReferenceSize);
            noButton.transform.SetParent(buttonsRoot.transform, false);
            yesButton.transform.SetParent(buttonsRoot.transform, false);
            InstallPressSound(noButton);
            InstallPressSound(yesButton);
            root.SetActive(false);
        }

        public void Show()
        {
            if (root == null || IsVisible)
            {
                return;
            }

            for (var index = 0; index < hostObjects.Length; index++)
            {
                var host = hostObjects[index];
                hostActiveStates[index] = host != null && host.activeSelf;
                host?.SetActive(false);
            }
            hostsCaptured = true;
            ResetPresentation();
            root.transform.SetAsLastSibling();
            root.SetActive(true);
            ShowSaveConfirmation();
        }

        public void HideImmediately()
        {
            var wasVisible = IsVisible;
            if (savingCoroutine != null)
            {
                StopCoroutine(savingCoroutine);
                savingCoroutine = null;
            }
            if (root != null)
            {
                root.SetActive(false);
            }
            RestoreHosts();
            confirmed = cancelled = null;
            ClearContent();
            Stage = LovePlusMyroomSaveDialogStage.Hidden;
            if (wasVisible) Closed?.Invoke();
        }

        /// <summary>Reuse the original INFORMATION frame for a host-owned decision.</summary>
        public void ShowConfirmation(string text, Action onConfirmed, Action onCancelled = null)
        {
            if (root == null || IsVisible) return;
            Show();
            Stage = LovePlusMyroomSaveDialogStage.Confirmation;
            dialogWindow.ShowConfirmation(text, OnYes, OnNo);
            confirmed = onConfirmed;
            cancelled = onCancelled;
        }

        /// <summary>Shared yes/no variant; the caller owns every business effect.</summary>
        public void ShowDecision(string text, Action onConfirmed, bool warning = false, Action onCancelled = null)
        {
            if (root == null || IsVisible) return;
            ShowConfirmation(text, onConfirmed, onCancelled);
            if (!IsVisible) return;
            informationTitle.text = warning ? "W A R N I N G" : "I N F O R M A T I O N";
            message.fontStyle = FontStyle.Normal;
            root.GetComponent<Image>().color = new Color(0, 0, 0, .25f);
        }

        public void ShowMessage(string text, Action dismissed = null)
        {
            if (root == null || IsVisible) return;
            ShowDecision(text, dismissed);
            dialogWindow.ShowAcknowledgement(text, OnYes);
        }

        public void ShowSelection(string[] labels, int initial, Action<int> applied, Action onCancelled = null,
            Action<int> choicePressed = null)
        {
            if (root == null || IsVisible) return;
            if (labels == null || labels.Length == 0)
                throw new ArgumentException("The selection popup requires at least one choice.", nameof(labels));
            var selected = Mathf.Clamp(initial, 0, labels.Length - 1);
            ShowDecision(string.Empty, () => applied?.Invoke(selected), onCancelled: onCancelled);
            playDecisionPressSound = false;
            message.gameObject.SetActive(false);
            var height = 90 + labels.Length * 27;
            dialogWindow.rectTransform.sizeDelta = new Vector2(228, height);
            informationTitle.rectTransform.anchoredPosition = new Vector2(0, height / 2f - 17);
            buttonsRoot.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -height / 2f + 25 + 69);
            dialogWindow.CancelButton.Label.text = "取消";
            dialogWindow.ConfirmButton.Label.text = "确定";
            customContent = CreateRectObject("Shared Popup Choices", dialogWindow.transform);
            var choices = new LovePlusOptionMenuItem[labels.Length];
            for (var index = 0; index < labels.Length; index++)
            {
                var choice = index;
                var button = LovePlusOptionMenuItem.Create(customContent.transform, dialogFont, "Popup Choice " + index,
                    labels[index], new Vector2(0, height / 2f - 39 - index * 27), () =>
                    {
                        choices[selected].Selected = false;
                        selected = choice;
                        choices[selected].Selected = true;
                    }, 184, TextAnchor.MiddleCenter, 25);
                button.Label.fontSize = 12;
                choices[index] = button;
                button.Selected = index == selected;
                if (choicePressed != null)
                {
                    var press = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                    press.callback.AddListener(data =>
                    {
                        if (button.IsActive() && button.IsInteractable() &&
                            data is PointerEventData pointer && pointer.button == PointerEventData.InputButton.Left)
                            choicePressed(choice);
                    });
                    button.gameObject.AddComponent<EventTrigger>().triggers.Add(press);
                }
            }
        }

        public Transform ShowContent(string title, Vector2 size)
        {
            if (root == null || IsVisible) throw new InvalidOperationException("Close the current popup before opening content.");
            ShowDecision(string.Empty, null);
            informationTitle.text = title;
            message.gameObject.SetActive(false); buttonsRoot.SetActive(false);
            dialogWindow.rectTransform.sizeDelta = size + new Vector2(12, 40);
            informationTitle.rectTransform.anchoredPosition = new Vector2(0, size.y / 2f + 3);
            customContent = CreateRectObject("Shared Popup Content", dialogWindow.transform);
            SetRect((RectTransform)customContent.transform, new Vector2(0, -10), size);
            return customContent.transform;
        }

        public void ShowProgress(string text)
        {
            if (root == null || IsVisible) return;
            ShowDecision(text, null);
            dialogWindow.ShowLoading(text);
            Stage = LovePlusMyroomSaveDialogStage.Saving;
        }

        /// <summary>4b095c -> SaveDuring (task 0x37) -> Title (task 5): executes the
        /// ending save immediately, presents the original saving progress dialog,
        /// and transitions to Title without a Yes/No confirmation prompt.</summary>
        public bool BeginAutoSaveAndReturn(Func<bool> writeSave, Action onFailed = null)
        {
            if (root == null) throw new InvalidOperationException("SaveDuring dialog is not initialized.");
            if (writeSave == null) throw new ArgumentNullException(nameof(writeSave));
            HideImmediately();
            if (!writeSave())
            {
                onFailed?.Invoke();
                return false;
            }
            for (var index = 0; index < hostObjects.Length; index++)
            {
                var host = hostObjects[index];
                hostActiveStates[index] = host != null && host.activeSelf;
                host?.SetActive(false);
            }
            hostsCaptured = true;
            ResetPresentation();
            root.transform.SetAsLastSibling();
            root.SetActive(true);
            Stage = LovePlusMyroomSaveDialogStage.Saving;
            dialogWindow.ShowLoading("正在保存数据。");
            if (!Application.isPlaying)
            {
                CompleteSaving(true, returnAfterSave: true);
                return true;
            }
            savingCoroutine = StartCoroutine(FinishAutoSaveAfterProgressFrames());
            return true;
        }

        private IEnumerator FinishAutoSaveAfterProgressFrames()
        {
            var visibleSince = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - visibleSince < MinimumSavingSeconds)
                yield return null;
            savingCoroutine = null;
            CompleteSaving(true, returnAfterSave: true);
        }

        public void SetMessage(string text) { if (message != null) message.text = text; }

        private void LateUpdate()
        {
            if (IsVisible && (pageOwner == null || !pageOwner.gameObject.activeInHierarchy)) HideImmediately();
        }

        private void OnDisable() => HideImmediately();

        private void OnDestroy()
        {
            HideImmediately();
            if (root == null) return;
            if (Application.isPlaying) Destroy(root); else DestroyImmediate(root);
            root = null;
        }

        private void ResetPresentation()
        {
            ClearContent();
            playDecisionPressSound = true;
            root.GetComponent<Image>().color = new Color(0, 0, 0, .25f);
            dialogWindow.rectTransform.sizeDelta = LovePlusInformationDialog.ReferenceSize;
            informationTitle.text = "I N F O R M A T I O N";
            informationTitle.rectTransform.anchoredPosition = new Vector2(0, 84);
            message.gameObject.SetActive(true);
            message.fontStyle = FontStyle.Normal;
            buttonsRoot.SetActive(true);
            buttonsRoot.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
            dialogWindow.ShowMessage(string.Empty);
        }

        private void ClearContent()
        {
            if (customContent == null) return;
            customContent.SetActive(false);
            if (Application.isPlaying) Destroy(customContent); else DestroyImmediate(customContent);
            customContent = null;
        }

        private void ShowSaveConfirmation()
        {
            Stage = LovePlusMyroomSaveDialogStage.SaveConfirmation;
            dialogWindow.ShowConfirmation("要保存存档吗？", OnYes, OnNo);
        }

        private void ShowReturnConfirmation()
        {
            Stage = LovePlusMyroomSaveDialogStage.ReturnConfirmation;
            dialogWindow.ShowConfirmation("保存完成后\n要返回标题画面吗？", OnYes, OnNo);
        }

        private void OnNo()
        {
            PlayDecisionAccepted();
            if (Stage == LovePlusMyroomSaveDialogStage.Confirmation)
            {
                var callback = cancelled;
                HideImmediately();
                callback?.Invoke();
                return;
            }
            if (Stage == LovePlusMyroomSaveDialogStage.SaveConfirmation)
            {
                HideImmediately();
                return;
            }
            if (Stage == LovePlusMyroomSaveDialogStage.ReturnConfirmation)
            {
                BeginSaving(returnAfterSave: false);
            }
        }

        private void OnYes()
        {
            PlayDecisionAccepted();
            if (Stage == LovePlusMyroomSaveDialogStage.Confirmation)
            {
                var callback = confirmed;
                HideImmediately();
                callback?.Invoke();
                return;
            }
            if (Stage == LovePlusMyroomSaveDialogStage.SaveConfirmation)
            {
                ShowReturnConfirmation();
                return;
            }
            if (Stage == LovePlusMyroomSaveDialogStage.ReturnConfirmation)
            {
                BeginSaving(returnAfterSave: true);
            }
        }

        private void PlayDecisionAccepted()
        {
            // The SysPopup release path calls 2c7f68 -> vtable +a8 -> 6c7c04.
            if (IsVisible && Stage is (LovePlusMyroomSaveDialogStage.SaveConfirmation or
                LovePlusMyroomSaveDialogStage.ReturnConfirmation or LovePlusMyroomSaveDialogStage.Confirmation))
                playSound?.Invoke(0x0100031au);
        }

        private void BeginSaving(bool returnAfterSave)
        {
            Stage = LovePlusMyroomSaveDialogStage.Saving;
            dialogWindow.ShowLoading("正在保存数据。");

            if (!Application.isPlaying)
            {
                CompleteSaving(WriteSave(returnAfterSave), returnAfterSave);
                return;
            }
            savingCoroutine = StartCoroutine(SaveAfterProgressFrame(returnAfterSave));
        }

        private IEnumerator SaveAfterProgressFrame(bool returnAfterSave)
        {
            var visibleSince = Time.realtimeSinceStartupAsDouble;
            // Cross a render boundary before the save's snapshot and disk transaction.
            yield return null;
            yield return null;
            Task<bool> pending = null;
            var succeeded = false;
            try
            {
                pending = SaveWhileShowingProgress?.Invoke(returnAfterSave);
                if (pending == null) succeeded = WriteSave(returnAfterSave);
            }
            catch (Exception error)
            {
                Debug.LogError("LOVEPLUS_SAVE_DIALOG_ERROR: " + error);
                pending = null;
                succeeded = false;
            }
            while (pending?.IsCompleted == false || Time.realtimeSinceStartupAsDouble - visibleSince < MinimumSavingSeconds)
                yield return null;
            if (pending != null)
            {
                try { succeeded = pending.GetAwaiter().GetResult(); }
                catch (Exception error)
                {
                    Debug.LogError("LOVEPLUS_SAVE_DIALOG_ASYNC_ERROR: " + error);
                    succeeded = false;
                }
            }
            savingCoroutine = null;
            CompleteSaving(succeeded, returnAfterSave);
        }

        private bool WriteSave(bool returnAfterSave) =>
            (returnAfterSave ? saveAndReturn ?? save : save)();

        private void CompleteSaving(bool succeeded, bool returnAfterSave)
        {
            void CloseAfterSave()
            {
                if (Stage != LovePlusMyroomSaveDialogStage.Saving) return;
                HideImmediately();
                if (succeeded && returnAfterSave) returnToTitle?.Invoke();
            }

            if (succeeded && Application.isPlaying && saveTransitionCanvas != null)
            {
                var transition = LovePlusScreenTransition.ForCanvas(saveTransitionCanvas);
                if (!transition.IsRunning)
                {
                    transition.Play(CloseAfterSave);
                    return;
                }
            }
            CloseAfterSave();
        }

        private void RestoreHosts()
        {
            if (!hostsCaptured)
            {
                return;
            }
            for (var index = 0; index < hostObjects.Length; index++)
            {
                if (hostObjects[index] != null)
                {
                    hostObjects[index].SetActive(hostActiveStates[index]);
                }
            }
            hostsCaptured = false;
        }

        private void InstallPressSound(Button button)
        {
            // SysPopup 2c7e34 -> 2d8ef4/3266dc: Yes and No both play
            // CURSOL on press. 2c7c34 only accepts the release; the Save
            // owner supplies no extra confirmation/cancellation sound.
            var press = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            press.callback.AddListener(data =>
            {
                if (playDecisionPressSound && button.IsActive() && button.IsInteractable() &&
                    (!(data is PointerEventData pointer) || pointer.button == PointerEventData.InputButton.Left))
                    playSound?.Invoke(0x01000319u);
            });
            button.gameObject.AddComponent<EventTrigger>().triggers.Add(press);
        }

        private static Text AddText(
            string name,
            Transform parent,
            string value,
            Font font,
            int fontSize,
            Color color,
            Vector2 position,
            Vector2 size)
        {
            var result = CreateRectObject(name, parent).AddComponent<Text>();
            LovePlusFonts.Bind(result, font);
            result.fontSize = fontSize;
            result.color = color;
            result.alignment = TextAnchor.MiddleCenter;
            result.horizontalOverflow = HorizontalWrapMode.Wrap;
            result.verticalOverflow = VerticalWrapMode.Overflow;
            result.text = value;
            result.raycastTarget = false;
            SetRect(result.rectTransform, position, size);
            return result;
        }

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return result;
        }

        private static void SetRect(
            RectTransform rect,
            Vector2 position,
            Vector2 size)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
