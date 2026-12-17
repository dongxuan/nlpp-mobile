using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDataManagementUi : MonoBehaviour
    {
        private const float MinimumProgressSeconds = .24f;
        private Font font;
        private Func<int, LovePlusSaveDocument> read;
        private Action<int> delete;
        private Action close;
        private readonly LovePlusSaveDocument[] documents = new LovePlusSaveDocument[LovePlusJsonSaveStore.StorySlotCount];
        private readonly LovePlusFileSelectSlotSummary[] summaries = new LovePlusFileSelectSlotSummary[LovePlusJsonSaveStore.StorySlotCount];
        private readonly LovePlusDataSlotSelection[] selections = new LovePlusDataSlotSelection[LovePlusJsonSaveStore.StorySlotCount];
        private RectTransform page, safeArea, bodyArea, motion, layout;
        private Vector2 lastFittedBodySize = new Vector2(-1, -1);
        private float lastFittedLayoutHeight = -1;
        private LovePlusFileSelectInformationPanel information;
        private LovePlusTexturedButton confirm;
        private GameObject confirmationRoot;
        private LovePlusInformationDialog confirmationDialog;
        private GameObject slotsProgressRoot;
        private Task<LovePlusFileSelectSlotSummary[]> preloadingSummariesTask;
        private bool preparedSlotsReady;
        private bool usingSummaries;
        private bool slotsBusy;
        private int slotsOperationVisit;
        private bool slotList;
        public Func<Action, bool> TryTitlePageTransition { get; set; }
        internal Func<int, Task> DeleteSlotAsync { get; set; }
        public RectTransform[] TitleMotionTargets => motion != null ? new[] { motion } : Array.Empty<RectTransform>();
        public int SelectedSlot { get; private set; } = -1;
        public bool ConfirmationVisible { get; private set; }
        public string LastError { get; private set; }
        public bool IsVisible => gameObject.activeSelf;

        public void Initialize(Font uiFont, Func<int, LovePlusSaveDocument> readSlot, Action<int> deleteSlot, Action onClose,
            LovePlusJsonSaveStore importStore = null, Func<int, string> slotName = null, Action<int> onImported = null)
        {
            font = uiFont;
            read = readSlot;
            delete = deleteSlot;
            close = onClose;
            this.importStore = importStore;
            this.slotName = slotName;
            this.onImported = onImported;
        }

        internal Action<uint> PlaySoundEffect { get; set; }

        public void ShowHome()
        {
            if (slotsBusy) return;
            if (IsVisible && page != null && TryTitlePageTransition?.Invoke(ShowHome) == true) return;
            slotsOperationVisit++;
            preparedSlotsReady = false;
            preloadingSummariesTask = null;
            gameObject.SetActive(true);
            slotList = ConfirmationVisible = false;
            ResetImport();
            ResetLocalTransfer();
            SelectedSlot = -1;
            LastError = null;
            Render();
        }

        private void OpenSlotsFromButton()
        {
            if (slotsBusy || importBusy) return;
            PlaySoundEffect?.Invoke(0x0100031au);
            if (!Application.isPlaying || importStore == null)
            {
                ShowSlots();
                return;
            }
            StartCoroutine(OpenSlotsWithProgressCoroutine());
        }

        private IEnumerator OpenSlotsWithProgressCoroutine()
        {
            var visit = ++slotsOperationVisit;
            slotsBusy = true;
            var startedAt = Time.realtimeSinceStartupAsDouble;
            ShowSlotsProgress("Load Progress", "游戏数据删除", "正在读取数据。");
            yield return null;
            var store = importStore;
            var loadTask = Task.Run(() => store.LoadFileSelectSummaries());
            while (!loadTask.IsCompleted || Time.realtimeSinceStartupAsDouble - startedAt < MinimumProgressSeconds)
                yield return null;
            if (this == null || visit != slotsOperationVisit || !gameObject.activeInHierarchy)
            {
                slotsBusy = false;
                yield break;
            }
            ClearSlotsProgress();
            slotsBusy = false;
            if (!loadTask.IsFaulted && !loadTask.IsCanceled && loadTask.Result != null)
            {
                ApplyLoadedSummaries(loadTask.Result);
                preparedSlotsReady = true;
            }
            ShowSlots();
        }

        public void ShowSlots()
        {
            if (slotsBusy) return;
            if (!preparedSlotsReady && importStore != null && Application.isPlaying && preloadingSummariesTask == null)
            {
                var store = importStore;
                preloadingSummariesTask = Task.Run(() => store.LoadFileSelectSummaries());
            }
            if (TryTitlePageTransition?.Invoke(ShowSlots) == true) return;
            slotList = true;
            ConfirmationVisible = false;
            SelectedSlot = -1;
            LastError = null;
            if (preparedSlotsReady)
            {
                preparedSlotsReady = false;
                preloadingSummariesTask = null;
            }
            else
            {
                Reload();
            }
            Render();
        }

        private bool HasSlotData(int slot) =>
            slot >= 0 && slot < documents.Length &&
            (usingSummaries ? summaries[slot]?.has_data == true : documents[slot] != null);

        public void SelectSlot(int slot)
        {
            if (slotsBusy || !slotList || ConfirmationVisible || !HasSlotData(slot)) return;
            PlaySoundEffect?.Invoke(0x0100031au);
            SelectedSlot = slot;
            LastError = null;
            ApplySelection();
        }

        public void AskDelete()
        {
            if (slotsBusy || !slotList || ConfirmationVisible || !HasSlotData(SelectedSlot)) return;
            ConfirmationVisible = true;
            confirmationRoot.SetActive(true);
            confirmationRoot.transform.SetAsLastSibling();
        }

        public void ConfirmDelete()
        {
            if (slotsBusy || !ConfirmationVisible || SelectedSlot < 0) return;
            PlaySoundEffect?.Invoke(0x0100031au);
            ConfirmationVisible = false;
            if (Application.isPlaying)
            {
                StartCoroutine(ConfirmDeleteWithProgressCoroutine(SelectedSlot));
                return;
            }
            // Consume the confirmation before storage, including repeated Yes.
            try
            {
                delete(SelectedSlot);
                SelectedSlot = -1;
                LastError = null;
                Reload();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                LastError = "删除失败，请重试。";
                Debug.LogWarning("LOVEPLUS_GAME_SAVE_DELETE_FAILED: " + exception.Message);
            }
            Render();
        }

        private IEnumerator ConfirmDeleteWithProgressCoroutine(int slotToDelete)
        {
            var visit = ++slotsOperationVisit;
            slotsBusy = true;
            if (confirm != null) confirm.interactable = false;
            if (confirmationRoot != null && confirmationDialog != null)
            {
                confirmationRoot.SetActive(true);
                confirmationRoot.transform.SetAsLastSibling();
                confirmationDialog.ShowLoading("正在删除数据。");
            }
            else
            {
                ShowSlotsProgress("Delete Progress", "游戏数据删除", "正在删除数据。");
            }
            var startedAt = Time.realtimeSinceStartupAsDouble;
            yield return null;

            Exception failure = null;
            Task deleteTask = null;
            if (DeleteSlotAsync != null)
            {
                try { deleteTask = DeleteSlotAsync(slotToDelete); }
                catch (Exception ex) { failure = ex; }
                if (deleteTask != null)
                {
                    while (!deleteTask.IsCompleted) yield return null;
                    if (deleteTask.IsFaulted) failure = deleteTask.Exception?.GetBaseException() ?? deleteTask.Exception;
                }
            }
            else
            {
                try { delete(slotToDelete); }
                catch (Exception ex) { failure = ex; }
            }

            Task<LovePlusFileSelectSlotSummary[]> reloadTask = null;
            if (failure == null && importStore != null)
            {
                var store = importStore;
                reloadTask = Task.Run(() => store.LoadFileSelectSummaries());
                while (!reloadTask.IsCompleted) yield return null;
            }
            while (Time.realtimeSinceStartupAsDouble - startedAt < MinimumProgressSeconds)
                yield return null;

            if (this == null || visit != slotsOperationVisit)
            {
                slotsBusy = false;
                yield break;
            }

            ClearSlotsProgress();
            slotsBusy = false;
            if (failure == null)
            {
                SelectedSlot = -1;
                LastError = null;
                if (reloadTask != null && !reloadTask.IsFaulted && !reloadTask.IsCanceled && reloadTask.Result != null)
                    ApplyLoadedSummaries(reloadTask.Result);
                else
                    Reload();
            }
            else if (failure is IOException || failure is UnauthorizedAccessException)
            {
                LastError = "删除失败，请重试。";
                Debug.LogWarning("LOVEPLUS_GAME_SAVE_DELETE_FAILED: " + failure.Message);
            }
            else
            {
                Debug.LogException(failure);
                LastError = "删除失败，请重试。";
            }
            Render();
        }

        public void Back()
        {
            if (slotsBusy) return;
            if (importPage)
            {
                BackFromImport();
                return;
            }
            if (localMode != LocalTransferMode.None)
            {
                BackFromLocalTransfer();
                return;
            }
            if (ConfirmationVisible)
            {
                ConfirmationVisible = false;
                confirmationRoot.SetActive(false);
            }
            else if (slotList) ShowHome();
            else
            {
                if (TryTitlePageTransition == null) Hide();
                close(); // The Title host owns the full outgoing animation.
            }
        }

        public void Hide()
        {
            slotsOperationVisit++;
            slotsBusy = false;
            preparedSlotsReady = false;
            preloadingSummariesTask = null;
            ClearSlotsProgress();
            ResetImport();
            ResetLocalTransfer();
            gameObject.SetActive(false);
        }

        private void ApplyLoadedSummaries(LovePlusFileSelectSlotSummary[] loaded)
        {
            usingSummaries = true;
            Array.Clear(documents, 0, documents.Length);
            for (var i = 0; i < summaries.Length; i++)
                summaries[i] = loaded != null && i < loaded.Length ? loaded[i] : null;
        }

        private void Reload()
        {
            var pending = preloadingSummariesTask;
            preloadingSummariesTask = null;
            if (pending != null)
            {
                try
                {
                    ApplyLoadedSummaries(pending.GetAwaiter().GetResult());
                    return;
                }
                catch
                {
                    // Fall through to synchronous store summary or document read.
                }
            }
            if (importStore != null)
            {
                ApplyLoadedSummaries(importStore.LoadFileSelectSummaries());
                return;
            }
            usingSummaries = false;
            Array.Clear(summaries, 0, summaries.Length);
            for (var i = 0; i < documents.Length; i++) documents[i] = read(i);
        }

        private void ShowSlotsProgress(string name, string title, string text)
        {
            ClearSlotsProgress();
            if (page == null) return;
            slotsProgressRoot = FullScreen(name, page).gameObject;
            slotsProgressRoot.AddComponent<Image>().color = new Color(0, 0, 0, .12f);
            var area = FullScreen("Progress Safe Area", slotsProgressRoot.transform);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            LovePlusInformationDialog.Create(area, font, "Progress Information Dialog", Vector2.zero, title)
                .ShowLoading(text);
        }

        private void ClearSlotsProgress()
        {
            if (slotsProgressRoot == null) return;
            LovePlusGalleryMenuStyle.Remove(slotsProgressRoot);
            slotsProgressRoot = null;
        }

        private void OnEnable() => Canvas.preWillRenderCanvases += FitBodyIfNeeded;
        private void OnDisable() => Canvas.preWillRenderCanvases -= FitBodyIfNeeded;
        private void OnRectTransformDimensionsChange() => FitBodyIfNeeded();

        private void Render()
        {
            importConfirmation = null;
            localDialogRoot = null;
            confirmationDialog = null;
            slotsProgressRoot = null;
            lastFittedBodySize = new Vector2(-1, -1);
            lastFittedLayoutHeight = -1;
            if (page != null) LovePlusGalleryMenuStyle.Remove(page.gameObject);
            page = FullScreen("Data Management Page", transform);
            page.gameObject.AddComponent<Image>().color = Color.clear;
            LovePlusTitleBar.CreateScreen(page, font, "Data Management Title Bar",
                importPage ? "3DS 存档导入" :
                localMode != LocalTransferMode.None ? LocalTransferTitle :
                slotList ? "游戏数据删除" : "数据管理");
            safeArea = FullScreen("Data Management Safe Area", page);
            safeArea.gameObject.AddComponent<LovePlusSafeArea>();
            bodyArea = FullScreen("Data Management Body Area", safeArea);
            bodyArea.offsetMin = new Vector2(0, 42);
            bodyArea.offsetMax = new Vector2(0, -44);
            // The outer transition never overwrites the safe-area fit scale.
            motion = FullScreen("Data Management Motion", bodyArea);
            layout = Rect("Data Management Layout", motion, Vector2.zero,
                new Vector2(220, importPage ? ImportPanelHeight :
                    localMode != LocalTransferMode.None ? LocalTransferLayoutHeight :
                    slotList ? 406 : HomeMenuHeight));
            if (importPage) RenderImport();
            else if (localMode != LocalTransferMode.None) RenderLocalTransfer();
            else if (slotList) RenderSlots();
            else RenderHome();
            var back = LovePlusTexturedButton.CreateArced(safeArea, font, "返回", "返回",
                Vector2.zero, true, Back);
            Anchor((RectTransform)back.transform, Vector2.zero);
            back.interactable = !importBusy && !slotsBusy && !localBusy;
            if (slotList)
            {
                confirm = LovePlusTexturedButton.CreateArced(safeArea, font, "确定", "确定",
                    Vector2.zero, false, AskDelete);
                Anchor((RectTransform)confirm.transform, new Vector2(1, 0));
                BuildConfirmation();
                ApplySelection();
            }
            FitBody();
        }

        private const float HomeMenuHeight = 306;

        private void RenderHome()
        {
            var game = Card("Game Data Delete", layout, new Vector2(0, 106), new Vector2(218, 94), true);
            Icon(game, LovePlusDataManagementIcon.Kind.GameDelete, new Vector2(0, 14), new Vector2(64, 48));
            Label(game, "Label", "游戏数据删除", new Vector2(0, -30), new Vector2(202, 24), 14);
            var gameButton = game.gameObject.AddComponent<Button>();
            gameButton.onClick.AddListener(OpenSlotsFromButton);
            LovePlusButtonPressSound.Bind(gameButton, () =>
            {
                if (!slotsBusy && !importBusy && !localBusy) PlaySoundEffect?.Invoke(0x01000319u);
            });

            var import = Card("3DS Save Import", layout, Vector2.zero, new Vector2(218, 94), importStore != null);
            Icon(import, LovePlusDataManagementIcon.Kind.Import3ds, new Vector2(0, 14), new Vector2(80, 48));
            Label(import, "Label", "3DS 存档导入", new Vector2(0, -30), new Vector2(202, 24), 14);
            var button = import.gameObject.AddComponent<Button>();
            button.interactable = importStore != null;
            button.onClick.AddListener(() =>
            {
                if (slotsBusy || importBusy || localBusy) return;
                PlaySoundEffect?.Invoke(0x0100031au);
                ShowImport();
            });
            LovePlusButtonPressSound.Bind(button, () =>
            {
                if (!slotsBusy && !importBusy && !localBusy) PlaySoundEffect?.Invoke(0x01000319u);
            });

            var local = Card("Local Save Transfer", layout, new Vector2(0, -106), new Vector2(218, 94), importStore != null);
            Icon(local, LovePlusDataManagementIcon.Kind.LocalTransfer, new Vector2(0, 14), new Vector2(80, 48));
            Label(local, "Label", "存档导入 / 导出", new Vector2(0, -30), new Vector2(202, 24), 14);
            var localButton = local.gameObject.AddComponent<Button>();
            localButton.interactable = importStore != null;
            localButton.onClick.AddListener(() =>
            {
                if (slotsBusy || importBusy || localBusy) return;
                PlaySoundEffect?.Invoke(0x0100031au);
                ShowLocalTransferMenu();
            });
            LovePlusButtonPressSound.Bind(localButton, () =>
            {
                if (!slotsBusy && !importBusy && !localBusy) PlaySoundEffect?.Invoke(0x01000319u);
            });
        }

        private void RenderSlots()
        {
            var paper = LovePlusWindowFrame.Create(layout, "Selected Save Information",
                LovePlusWindowStyle.TelephonePlus, new Vector2(0, 89), new Vector2(220, 206));
            information = paper.gameObject.AddComponent<LovePlusFileSelectInformationPanel>();
            information.Initialize(font);
            information.Clear();
            for (var i = 0; i < documents.Length; i++)
            {
                var index = i;
                var hasData = HasSlotData(i);
                var savedAtUtc = usingSummaries ? summaries[i]?.saved_at_utc : documents[i]?.saved_at_utc;
                var card = Card("Save Slot " + i, layout, new Vector2(i % 2 == 0 ? -55 : 55, -45 - i / 2 * 54),
                    new Vector2(105, 46), hasData);
                Icon(card, !hasData ? LovePlusDataManagementIcon.Kind.Empty : LovePlusDataManagementIcon.Kind.Saved,
                    new Vector2(-36, 0), new Vector2(26, 26));
                Label(card, "Slot Name", (i + 1).ToString("00") + (!hasData ? "  空闲" : "  存档"),
                    new Vector2(14, !hasData ? 0 : 9), new Vector2(65, 20), 12, TextAnchor.MiddleLeft);
                if (hasData)
                {
                    var date = DateTimeOffset.TryParse(savedAtUtc, out var savedAt)
                        ? savedAt.ToLocalTime().ToString("yyyy/M/d") : "—";
                    Label(card, "Save Date", date, new Vector2(14, -10), new Vector2(65, 18), 10, TextAnchor.MiddleLeft);
                }
                var border = Rect("Data Slot Selection Border", card, Vector2.zero, card.sizeDelta);
                var graphic = border.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                graphic.color = Color.clear;
                graphic.raycastTarget = false;
                selections[i] = border.gameObject.AddComponent<LovePlusDataSlotSelection>();
                var button = card.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.interactable = hasData;
                button.onClick.AddListener(() => SelectSlot(index));
                var press = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                press.callback.AddListener(data =>
                {
                    if (!slotsBusy && !ConfirmationVisible && button.IsActive() && button.IsInteractable() &&
                        data is PointerEventData pointer && pointer.button == PointerEventData.InputButton.Left)
                        PlaySoundEffect?.Invoke(0x01000319u);
                });
                card.gameObject.AddComponent<EventTrigger>().triggers.Add(press);
            }
            if (LastError != null)
                Label(layout, "Error", LastError, new Vector2(0, -190), new Vector2(216, 16), 10);
        }

        private void ApplySelection()
        {
            for (var i = 0; i < selections.Length; i++)
                if (selections[i] != null) selections[i].Selected = i == SelectedSlot;
            confirm.interactable = !slotsBusy && SelectedSlot >= 0;
            information.gameObject.SetActive(SelectedSlot >= 0);
            if (SelectedSlot >= 0)
            {
                if (usingSummaries)
                    information.ShowSummary(summaries[SelectedSlot], slotNumber: SelectedSlot + 1);
                else
                    information.ShowDocument(documents[SelectedSlot], slotNumber: SelectedSlot + 1);
            }
        }

        private void BuildConfirmation()
        {
            confirmationRoot = FullScreen("Delete Confirmation", page).gameObject;
            confirmationRoot.AddComponent<Image>().color = new Color(0, 0, 0, .12f);
            var area = FullScreen("Delete Confirmation Safe Area", confirmationRoot.transform);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            confirmationDialog = LovePlusInformationDialog.Create(area, font, "Delete Information Dialog", Vector2.zero, "W A R N I N G");
            confirmationDialog.ConfigureSysPopupSounds(PlaySoundEffect);
            confirmationDialog.ShowConfirmation("将删除游戏数据。\n删除的数据无法恢复。\n确定要删除吗？", ConfirmDelete, () =>
            {
                if (!ConfirmationVisible || slotsBusy) return;
                PlaySoundEffect?.Invoke(0x0100031au);
                Back();
            });
            foreach (var button in confirmationDialog.GetComponentsInChildren<LovePlusStandardButton>()) button.name = button.Label.text;
            confirmationRoot.SetActive(false);
        }

        private void FitBodyIfNeeded()
        {
            if (importPage) FitImportInstructions();
            if (layout == null || bodyArea == null) return;
            var size = bodyArea.rect.size;
            var layoutHeight = layout.sizeDelta.y;
            if (size == lastFittedBodySize && Mathf.Approximately(layoutHeight, lastFittedLayoutHeight)) return;
            FitBody();
        }

        private void FitBody()
        {
            FitImportInstructions();
            if (layout == null || bodyArea == null) return;
            var size = bodyArea.rect.size;
            lastFittedBodySize = size;
            lastFittedLayoutHeight = layout.sizeDelta.y;
            var scale = Mathf.Min(1, Mathf.Max(0, size.x - 12) / 220, Mathf.Max(0, size.y - 4) / lastFittedLayoutHeight);
            layout.localScale = Vector3.one * scale;
        }

        private static RectTransform Card(string name, Transform parent, Vector2 position, Vector2 size, bool enabled)
        {
            var card = Rect(name, parent, position, size);
            var face = card.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
            face.color = enabled ? Color.white : new Color32(237, 237, 237, 255);
            face.ConfigureBorder(5, 1, new Color32(196, 202, 203, 255), .3f);
            return card;
        }
        private Text Label(Transform parent, string name, string value, Vector2 position, Vector2 size, int pointSize,
            TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var label = Rect(name, parent, position, size).gameObject.AddComponent<Text>();
            LovePlusFonts.Bind(label, font); label.text = value; label.fontSize = pointSize;
            label.color = LovePlusTitleBar.TitleColor; label.alignment = alignment; label.raycastTarget = false;
            return label;
        }
        private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size) =>
            LovePlusGalleryMenuStyle.Rect(name, parent, position, size);
        private static RectTransform FullScreen(string name, Transform parent)
        {
            var rect = Rect(name, parent, Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }
        private static void Anchor(RectTransform rect, Vector2 corner)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = corner;
            rect.anchoredPosition = Vector2.zero;
        }
        private static void Icon(Transform parent, LovePlusDataManagementIcon.Kind kind, Vector2 position, Vector2 size, bool disabled = false)
        {
            var icon = Rect("Icon", parent, position, size).gameObject.AddComponent<LovePlusDataManagementIcon>();
            icon.Configure(kind, disabled); icon.raycastTarget = false;
        }
    }
}
