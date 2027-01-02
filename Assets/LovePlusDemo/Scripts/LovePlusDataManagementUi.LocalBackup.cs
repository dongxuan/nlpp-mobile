using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDataManagementUi
    {
        private enum LocalTransferMode
        {
            None,
            Menu,
            Import,
            Export,
            Backup
        }

        private const float LocalImportPanelHeight = 336f;
        private LocalTransferMode localMode;
        private bool localBusy;
        private int localVisit;

        // Local Import state
        private LovePlusLocalBackup.ArchiveSummary localArchive;
        private string localImportZipPath;
        private int localImportSource = -1;
        private int localImportTarget = -1;
        private string localImportStatus;
        private Text localImportStatusLabel;
        private GameObject localDialogRoot;

        // Local Export (multi-select) state
        private readonly bool[] localExportSelected = new bool[LovePlusJsonSaveStore.StorySlotCount];
        private readonly LovePlusDataSlotSelection[] localExportSelections = new LovePlusDataSlotSelection[LovePlusJsonSaveStore.StorySlotCount];
        private int localExportFocusedSlot = -1;
        private LovePlusFileSelectInformationPanel localExportInfo;
        private LovePlusTexturedButton localExportConfirmButton;
        private LovePlusTexturedButton localExportSelectAllButton;
        private Text localExportCountLabel;
        private string pendingExportTempDir;
        private string pendingExportSlotsLabel;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void lp_save_export(string receiver, string sourcePath);
#endif

        private string LocalTransferTitle =>
            localMode == LocalTransferMode.Backup ? "启动备份" :
            localMode == LocalTransferMode.Import ? "导入存档" :
            localMode == LocalTransferMode.Export ? "导出存档" : "存档导入 / 导出";

        private float LocalTransferLayoutHeight =>
            localMode == LocalTransferMode.Import ? LocalImportPanelHeight :
            localMode == LocalTransferMode.Export ? 406f :
#if UNITY_ANDROID && !UNITY_EDITOR
            localMode == LocalTransferMode.Backup ? 300f : 200f;
#else
            160f;
#endif

        public void ShowLocalTransferMenu()
        {
            if (importStore == null || localBusy || slotsBusy || importBusy) return;
            if (localMode == LocalTransferMode.Menu) return;
            if (TryTitlePageTransition?.Invoke(ShowLocalTransferMenu) == true) return;
            ReleaseLocalImportZip();
            CleanupPendingExportTemp();
            importPage = false;
            slotList = false;
            localMode = LocalTransferMode.Menu;
            localBusy = false;
            localDialogRoot = null;
            Render();
        }

        public void ShowLocalImport()
        {
            if (importStore == null || localBusy || slotsBusy || importBusy) return;
            if (localMode == LocalTransferMode.Import) return;
            if (TryTitlePageTransition?.Invoke(ShowLocalImport) == true) return;
            ReleaseLocalImportZip();
            localArchive = null;
            localImportSource = -1;
            localImportTarget = -1;
            localImportStatus = null;
            localImportStatusLabel = null;
            localDialogRoot = null;
            localMode = LocalTransferMode.Import;
            Render();
        }

        public void ShowLocalExport()
        {
            if (importStore == null || localBusy || slotsBusy || importBusy) return;
            if (localMode == LocalTransferMode.Export) return;
            if (TryTitlePageTransition?.Invoke(ShowLocalExport) == true) return;
            Array.Clear(localExportSelected, 0, localExportSelected.Length);
            localExportFocusedSlot = -1;
            localDialogRoot = null;
            localMode = LocalTransferMode.Export;
            Reload();
            Render();
        }

        private void ResetLocalTransfer()
        {
            localVisit++;
            localMode = LocalTransferMode.None;
            localBusy = false;
            localArchive = null;
            localImportSource = -1;
            localImportTarget = -1;
            localImportStatus = null;
            localImportStatusLabel = null;
            localDialogRoot = null;
            Array.Clear(localExportSelected, 0, localExportSelected.Length);
            localExportFocusedSlot = -1;
            ReleaseLocalImportZip();
            CleanupPendingExportTemp();
        }

        private void OnDestroy()
        {
            ReleaseLocalImportZip();
            CleanupPendingExportTemp();
            ReleaseResourcePatchFile();
        }

        private void ReleaseLocalImportZip()
        {
            var old = localImportZipPath;
            localImportZipPath = null;
            if (!string.IsNullOrEmpty(old)) DeletePickerCopy(old);
        }

        private void CleanupPendingExportTemp()
        {
            var dir = pendingExportTempDir;
            pendingExportTempDir = null;
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_LOCAL_EXPORT_CACHE: " + error.Message);
            }
        }

        private void BackFromLocalTransfer()
        {
            if (localBusy) return;
            if (localDialogRoot != null)
            {
                DismissLocalDialog();
                return;
            }
            if (localMode != LocalTransferMode.Menu)
            {
                PlaySoundEffect?.Invoke(0x0100031bu);
                ShowLocalTransferMenu();
                return;
            }
            ShowHome();
        }

        private void DismissLocalDialog()
        {
            if (localDialogRoot == null) return;
            LovePlusGalleryMenuStyle.Remove(localDialogRoot);
            localDialogRoot = null;
        }

        private LovePlusInformationDialog CreateLocalDialog(string name, string title)
        {
            DismissLocalDialog();
            localDialogRoot = FullScreen(name, page).gameObject;
            localDialogRoot.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.14f);
            var area = FullScreen("Local Transfer Dialog Safe Area", localDialogRoot.transform);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            var dialog = LovePlusInformationDialog.Create(area, font, "Local Transfer Information Dialog", Vector2.zero, title);
            dialog.ConfigureSysPopupSounds(PlaySoundEffect);
            return dialog;
        }

        private void ShowLocalAcknowledge(string title, string message, Action afterOk = null)
        {
            CreateLocalDialog("Local Transfer Result", title).ShowAcknowledgement(message, () =>
            {
                DismissLocalDialog();
                afterOk?.Invoke();
            }, "确定");
        }

        private void RenderLocalTransfer()
        {
            switch (localMode)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                case LocalTransferMode.Backup:
                    RenderStartupBackup();
                    break;
#endif
                case LocalTransferMode.Menu:
                    RenderLocalMenu();
                    break;
                case LocalTransferMode.Import:
                    RenderLocalImport();
                    break;
                case LocalTransferMode.Export:
                    RenderLocalExport();
                    break;
            }
        }

        private void RenderLocalMenu()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const float offset = 28f;
            LovePlusOptionMenuItem.Create(layout, font, "Startup Backup", "启动备份",
                new Vector2(0, -56), () => { localMode = LocalTransferMode.Backup; Render(); },
                alignment: TextAnchor.MiddleCenter);
#else
            const float offset = 0f;
#endif
            var importItem = LovePlusOptionMenuItem.Create(layout, font, "Local Save Import Menu", "导入存档",
                new Vector2(0f, 28f + offset), () =>
                {
                    if (localBusy) return;
                    PlaySoundEffect?.Invoke(0x0100031au);
                    ShowLocalImport();
                }, alignment: TextAnchor.MiddleCenter);
            importItem.interactable = !localBusy && importStore != null;

            var exportItem = LovePlusOptionMenuItem.Create(layout, font, "Local Save Export Menu", "导出存档",
                new Vector2(0f, -28f + offset), () =>
                {
                    if (localBusy) return;
                    PlaySoundEffect?.Invoke(0x0100031au);
                    ShowLocalExport();
                }, alignment: TextAnchor.MiddleCenter);
            exportItem.interactable = !localBusy && importStore != null;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        internal const string BackupBridge = "dev.loveplus.content.StartupBackup";

        private void RenderStartupBackup()
        {
            using var bridge = new AndroidJavaClass(BackupBridge);
            var enabled = bridge.CallStatic<bool>("enabled");
            var limit = bridge.CallStatic<int>("limit");
            var folder = bridge.CallStatic<string>("folder");
            var last = bridge.CallStatic<string>("lastBackup");
            void Row(string name, string title, int y, string action)
            {
                LovePlusOptionMenuItem.Create(layout, font, name, title, new Vector2(0, y), () =>
                {
                    PlaySoundEffect?.Invoke(0x0100031au);
                    using var picker = new AndroidJavaClass(BackupBridge);
                    picker.CallStatic(action, gameObject.name);
                }, alignment: TextAnchor.MiddleCenter);
            }
            Row("Toggle Backup", "启动时自动备份　" + (enabled ? "已开启" : "已关闭"), 116, "toggle");
            Row("Backup Directory", folder.Length == 0 ? "选择文件夹并开启" : "更改备份文件夹", 62, "choose");
            if (folder.Length > 34) folder = "…" + folder.Substring(folder.Length - 33);
            Label(layout, "Backup Folder", folder.Length == 0 ? "尚未选择文件夹" : folder,
                new Vector2(0, 19), new Vector2(216, 36), 11).supportRichText = false;
            Row("Backup Limit", "最多保留　" + (limit == 0 ? "不限" : limit + " 份"), -26, "cycleLimit");
            Label(layout, "Backup Time", "上次备份　" + last, new Vector2(0, -72), new Vector2(220, 24), 11);
            Label(layout, "Backup Hint", "下次启动时备份全部存档，内容相同则跳过。\n可通过「导入存档」恢复。",
                new Vector2(0, -116), new Vector2(220, 44), 10);
        }

        [UnityEngine.Scripting.Preserve]
        public void OnBackupSettingsChanged(string error)
        {
            if (localMode != LocalTransferMode.Backup) return;
            Render();
            if (!string.IsNullOrEmpty(error)) ShowLocalAcknowledge("启动备份", error);
        }
#endif

        private void RenderLocalImport()
        {
            var paper = LovePlusWindowFrame.Create(layout, "Local Import Panel", LovePlusWindowStyle.TelephonePlus,
                Vector2.zero, new Vector2(220f, LocalImportPanelHeight));
            var body = paper.transform;

            Label(body, "Local Source Heading", "备份存档", new Vector2(-42f, 142f), new Vector2(106f, 24f), 12);
            LovePlusTexturedButton.Create(body, font, "Choose Local Save Zip", "选择存档ZIP",
                new Vector2(62f, 142f), new Vector2(78f, 27f), ChooseLocalImportZip, fontSize: 10).interactable = !localBusy;

            for (var i = 0; i < LovePlusJsonSaveStore.StorySlotCount; i++)
            {
                var slot = i;
                var info = localArchive?.Slots != null && i < localArchive.Slots.Length ? localArchive.Slots[i] : null;
                var hasData = info?.HasData == true;
                var subLabel = localArchive == null ? "—" : hasData ? info.ModeLabel : "空";
                ImportChoice(body, "Backup Slot " + i, "存档 " + (i + 1).ToString("00") + "\n" + subLabel,
                    new Vector2((i % 3 - 1) * 68f, 101f - i / 3 * 40f),
                    !localBusy && hasData,
                    localImportSource == i && hasData,
                    () =>
                    {
                        PlaySoundEffect?.Invoke(0x01000319u);
                        localImportSource = slot;
                        localImportStatus = null;
                        Render();
                    });
            }

            var arrow = Rect("Local Import Direction", body, new Vector2(0f, 25f), new Vector2(26f, 26f));
            arrow.gameObject.AddComponent<LovePlusTransferArrowGraphic>().raycastTarget = false;

            Label(body, "Local Destination Heading", "当前存档", new Vector2(0f, -3f), new Vector2(194f, 22f), 12);
            for (var i = 0; i < LovePlusJsonSaveStore.StorySlotCount; i++)
            {
                var slot = i;
                var occupied = importStore.SlotHasFiles(slotName(i));
                ImportChoice(body, "Local Destination Slot " + i,
                    "存档 " + (i + 1).ToString("00") + (occupied ? "\n已占用" : "\n空闲"),
                    new Vector2((i % 3 - 1) * 68f, -38f - i / 3 * 40f),
                    !localBusy && localArchive != null,
                    localImportTarget == i && localArchive != null,
                    () =>
                    {
                        PlaySoundEffect?.Invoke(0x01000319u);
                        localImportTarget = slot;
                        localImportStatus = null;
                        Render();
                    });
            }

            localImportStatusLabel = Label(body, "Local Import Status",
                localImportStatus ?? DefaultLocalImportStatus(),
                new Vector2(0f, -130f), new Vector2(196f, 38f), 10);

            var confirmButton = LovePlusTexturedButton.CreateArced(safeArea, font, "Local Import Save", "导入",
                Vector2.zero, false, AskLocalImport);
            Anchor((RectTransform)confirmButton.transform, new Vector2(1f, 0f));
            confirmButton.interactable = !localBusy && localArchive != null &&
                localImportSource >= 0 && localImportTarget >= 0 &&
                localArchive.Slots[localImportSource].HasData;
        }

        private string DefaultLocalImportStatus()
        {
            if (localArchive == null)
                return "请选择导出的本地存档 ZIP。\n可将存档导入到任意当前存档卡槽。";
            if (localImportSource < 0)
                return "请选择上方备份中的源存档位。";
            if (localImportTarget < 0)
                return "请选择下方要导入到的当前存档位。";
            var occupied = importStore.SlotHasFiles(slotName(localImportTarget));
            return "备份存档 " + (localImportSource + 1).ToString("00") + " → 当前存档 " + (localImportTarget + 1).ToString("00") +
                   (occupied ? "\n（目标卡槽已占用，导入将覆盖原存档）" : "\n（目标卡槽空闲）");
        }

        private void ChooseLocalImportZip()
        {
            if (localBusy) return;
            localBusy = true;
            localImportStatus = "正在等待文件选择…";
            Render();
            try
            {
#if UNITY_EDITOR
                OnLocalImportZipSelected(UnityEditor.EditorUtility.OpenFilePanel("选择本地存档 ZIP", "", "zip"));
#elif UNITY_ANDROID
                using (var picker = new AndroidJavaClass("dev.loveplus.content.ContentPicker"))
                    picker.CallStatic("chooseSave", gameObject.name, ImportCache);
#elif UNITY_IOS
                lp_save_choose(gameObject.name, ImportCache);
#else
                OnLocalImportZipError("当前平台暂不支持文件选择器。");
#endif
            }
            catch (Exception exception)
            {
                LocalImportFailed(exception);
            }
        }

        internal async void OnLocalImportZipSelected(string path)
        {
            if (localMode != LocalTransferMode.Import || !localBusy || !isActiveAndEnabled)
            {
                DeletePickerCopy(path);
                return;
            }
            if (string.IsNullOrEmpty(path))
            {
                localBusy = false;
                localImportStatus = null;
                Render();
                return;
            }

            var visit = localVisit;
            localImportStatus = "正在校验本地存档包…";
            if (localImportStatusLabel != null) localImportStatusLabel.text = localImportStatus;
            try
            {
                var summary = await Task.Run(() => LovePlusLocalBackup.InspectArchive(path));
                if (this == null || visit != localVisit || localMode != LocalTransferMode.Import)
                {
                    DeletePickerCopy(path);
                    return;
                }
                ReleaseLocalImportZip();
                localImportZipPath = path;
                UseLocalImportArchive(summary, path);
            }
            catch (Exception exception)
            {
                DeletePickerCopy(path);
                if (this != null && visit == localVisit && localMode == LocalTransferMode.Import)
                    LocalImportFailed(exception);
            }
        }

        internal void UseLocalImportArchive(LovePlusLocalBackup.ArchiveSummary archive, string zipPath)
        {
            localArchive = archive;
            localImportZipPath = zipPath;
            localBusy = false;
            localImportSource = -1;
            localImportTarget = -1;
            for (var i = 0; i < archive.Slots.Length; i++)
            {
                if (archive.Slots[i].HasData)
                {
                    localImportSource = i;
                    break;
                }
            }
            localImportStatus = null;
            Render();
        }

        private void OnLocalImportZipError(string error)
        {
            if (localMode != LocalTransferMode.Import || !localBusy) return;
            localBusy = false;
            localImportStatus = string.IsNullOrEmpty(error) ? "无法从设备读取存档 ZIP。" : error;
            Render();
        }

        private void OnLocalImportCopyProgress(string value)
        {
            if (localMode == LocalTransferMode.Import && localBusy && int.TryParse(value, out var mib))
            {
                localImportStatus = "正在读取文件… " + mib + " MiB";
                if (localImportStatusLabel != null) localImportStatusLabel.text = localImportStatus;
            }
        }

        private void AskLocalImport()
        {
            if (localBusy || localDialogRoot != null || localArchive == null ||
                localImportSource < 0 || localImportTarget < 0 || string.IsNullOrEmpty(localImportZipPath))
                return;

            var srcText = (localImportSource + 1).ToString("00");
            var dstText = (localImportTarget + 1).ToString("00");
            var occupied = importStore.SlotHasFiles(slotName(localImportTarget));
            var dialog = CreateLocalDialog("Local Import Confirmation", occupied ? "W A R N I N G" : "I N F O R M A T I O N");
            var prompt = occupied
                ? $"本游戏的存档 {dstText} 已占用。\n导入备份存档 {srcText} 后将覆盖原存档且无法恢复。\n确定要覆盖导入吗？"
                : $"将备份中的存档 {srcText} 导入\n本游戏的存档 {dstText}。\n确定要导入吗？";
            dialog.ShowConfirmation(prompt, ConfirmLocalImport, DismissLocalDialog);
        }

        internal async void ConfirmLocalImport()
        {
            if (localBusy || localArchive == null || localImportSource < 0 || localImportTarget < 0 ||
                string.IsNullOrEmpty(localImportZipPath))
                return;

            DismissLocalDialog();
            var zipPath = localImportZipPath;
            var source = localImportSource;
            var target = localImportTarget;
            var store = importStore;
            var visit = localVisit;

            localBusy = true;
            localImportStatus = "正在导入存档…";
            Render();
            CreateLocalDialog("Local Import Progress", "I N F O R M A T I O N").ShowLoading("正在导入存档，请稍候…");

            try
            {
                await Task.Run(() => LovePlusLocalBackup.ImportSlot(zipPath, source, store, target, allowOverwrite: true));
            }
            catch (Exception exception)
            {
                if (this != null && visit == localVisit)
                    LocalImportFailed(exception);
                return;
            }

            if (this == null) return;
            onImported?.Invoke(target);
            if (visit != localVisit || localMode != LocalTransferMode.Import) return;

            DismissLocalDialog();
            localBusy = false;
            localImportTarget = -1;
            localImportStatus = $"已将备份存档 {source + 1:00} 导入到当前存档 {target + 1:00}。";
            Reload();
            Render();
            ShowLocalAcknowledge("I N F O R M A T I O N", localImportStatus);
        }

        private void LocalImportFailed(Exception exception)
        {
            Debug.LogWarning("LOVEPLUS_LOCAL_IMPORT_FAILED: " + exception);
            DismissLocalDialog();
            localBusy = false;
            localImportStatus = exception is InvalidDataException && exception.Message.Length <= 100
                ? exception.Message
                : "无法导入存档。请检查 ZIP 文件完整性与设备可用空间。";
            Render();
            ShowLocalAcknowledge("W A R N I N G", localImportStatus);
        }

        private void RenderLocalExport()
        {
            var paper = LovePlusWindowFrame.Create(layout, "Export Save Information",
                LovePlusWindowStyle.TelephonePlus, new Vector2(0f, 89f), new Vector2(220f, 206f));
            localExportInfo = paper.gameObject.AddComponent<LovePlusFileSelectInformationPanel>();
            localExportInfo.Initialize(font);
            localExportInfo.Clear();

            var occupiedSlots = 0;
            for (var i = 0; i < documents.Length; i++)
            {
                var index = i;
                var hasData = HasSlotData(i);
                if (hasData) occupiedSlots++;
                else localExportSelected[i] = false;

                var savedAtUtc = usingSummaries ? summaries[i]?.saved_at_utc : documents[i]?.saved_at_utc;
                var card = Card("Export Slot " + i, layout, new Vector2(i % 2 == 0 ? -55f : 55f, -45f - i / 2 * 54f),
                    new Vector2(105f, 46f), hasData);
                Icon(card, !hasData ? LovePlusDataManagementIcon.Kind.Empty : LovePlusDataManagementIcon.Kind.Saved,
                    new Vector2(-36f, 0f), new Vector2(26f, 26f));
                Label(card, "Slot Name", (i + 1).ToString("00") + (!hasData ? "  空闲" : "  存档"),
                    new Vector2(14f, !hasData ? 0f : 9f), new Vector2(65f, 20f), 12, TextAnchor.MiddleLeft);
                if (hasData)
                {
                    var date = DateTimeOffset.TryParse(savedAtUtc, out var savedAt)
                        ? savedAt.ToLocalTime().ToString("yyyy/M/d") : "—";
                    Label(card, "Save Date", date, new Vector2(14f, -10f), new Vector2(65f, 18f), 10, TextAnchor.MiddleLeft);
                }
                var border = Rect("Data Slot Selection Border", card, Vector2.zero, card.sizeDelta);
                var graphic = border.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                graphic.color = Color.clear;
                graphic.raycastTarget = false;
                localExportSelections[i] = border.gameObject.AddComponent<LovePlusDataSlotSelection>();

                var button = card.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.interactable = !localBusy && hasData;
                button.onClick.AddListener(() => ToggleLocalExportSlot(index));
                var press = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                press.callback.AddListener(data =>
                {
                    if (!localBusy && button.IsActive() && button.IsInteractable() &&
                        data is PointerEventData pointer && pointer.button == PointerEventData.InputButton.Left)
                        PlaySoundEffect?.Invoke(0x01000319u);
                });
                card.gameObject.AddComponent<EventTrigger>().triggers.Add(press);
            }

            localExportCountLabel = Label(layout, "Export Selection Summary", string.Empty,
                new Vector2(-34f, -189f), new Vector2(140f, 22f), 10, TextAnchor.MiddleLeft);
            localExportSelectAllButton = LovePlusTexturedButton.Create(layout, font, "Export Toggle All", "全选",
                new Vector2(74f, -189f), new Vector2(64f, 22f), ToggleAllLocalExportSlots, fontSize: 10);
            localExportSelectAllButton.interactable = !localBusy && occupiedSlots > 0;

            localExportConfirmButton = LovePlusTexturedButton.CreateArced(safeArea, font, "Confirm Local Export", "确定",
                Vector2.zero, false, StartLocalExport);
            Anchor((RectTransform)localExportConfirmButton.transform, new Vector2(1f, 0f));
            ApplyLocalExportSelection();
        }

        public void ToggleLocalExportSlot(int slot)
        {
            if (localBusy || localMode != LocalTransferMode.Export || !HasSlotData(slot)) return;
            PlaySoundEffect?.Invoke(0x0100031au);
            localExportSelected[slot] = !localExportSelected[slot];
            if (localExportSelected[slot])
            {
                localExportFocusedSlot = slot;
            }
            else if (localExportFocusedSlot == slot)
            {
                localExportFocusedSlot = -1;
                for (var i = 0; i < localExportSelected.Length; i++)
                {
                    if (localExportSelected[i] && HasSlotData(i))
                    {
                        localExportFocusedSlot = i;
                        break;
                    }
                }
            }
            ApplyLocalExportSelection();
        }

        private void ToggleAllLocalExportSlots()
        {
            if (localBusy || localMode != LocalTransferMode.Export) return;
            var allSelected = true;
            var firstOccupied = -1;
            for (var i = 0; i < documents.Length; i++)
            {
                if (!HasSlotData(i)) continue;
                if (firstOccupied < 0) firstOccupied = i;
                if (!localExportSelected[i]) allSelected = false;
            }
            if (firstOccupied < 0) return;
            PlaySoundEffect?.Invoke(0x0100031au);
            var targetValue = !allSelected;
            for (var i = 0; i < documents.Length; i++)
                localExportSelected[i] = targetValue && HasSlotData(i);
            localExportFocusedSlot = targetValue ? firstOccupied : -1;
            ApplyLocalExportSelection();
        }

        private void ApplyLocalExportSelection()
        {
            var selectedCount = 0;
            var occupiedCount = 0;
            for (var i = 0; i < localExportSelections.Length; i++)
            {
                var hasData = HasSlotData(i);
                if (hasData) occupiedCount++;
                var isSelected = hasData && localExportSelected[i];
                if (isSelected) selectedCount++;
                if (localExportSelections[i] != null)
                    localExportSelections[i].Selected = isSelected;
            }

            if (localExportFocusedSlot >= 0 && (!HasSlotData(localExportFocusedSlot) || !localExportSelected[localExportFocusedSlot]))
            {
                localExportFocusedSlot = -1;
                for (var i = 0; i < localExportSelected.Length; i++)
                {
                    if (localExportSelected[i] && HasSlotData(i))
                    {
                        localExportFocusedSlot = i;
                        break;
                    }
                }
            }

            if (localExportConfirmButton != null)
                localExportConfirmButton.interactable = !localBusy && selectedCount > 0;
            if (localExportCountLabel != null)
            {
                localExportCountLabel.text = occupiedCount == 0
                    ? "当前暂无可导出的存档"
                    : selectedCount == 0
                        ? "请点选要导出的存档（可多选）"
                        : $"已选择 {selectedCount} 个存档";
            }
            if (localExportSelectAllButton != null)
            {
                localExportSelectAllButton.interactable = !localBusy && occupiedCount > 0;
                localExportSelectAllButton.Label.text = occupiedCount > 0 && selectedCount == occupiedCount ? "取消全选" : "全选";
            }
            if (localExportInfo != null)
            {
                localExportInfo.gameObject.SetActive(localExportFocusedSlot >= 0);
                if (localExportFocusedSlot >= 0)
                {
                    if (usingSummaries)
                        localExportInfo.ShowSummary(summaries[localExportFocusedSlot], slotNumber: localExportFocusedSlot + 1);
                    else
                        localExportInfo.ShowDocument(documents[localExportFocusedSlot], slotNumber: localExportFocusedSlot + 1);
                }
            }
        }

        private async void StartLocalExport()
        {
            if (localBusy || localMode != LocalTransferMode.Export || importStore == null) return;
            var selectedSlots = new List<int>();
            for (var i = 0; i < localExportSelected.Length; i++)
                if (localExportSelected[i] && HasSlotData(i))
                    selectedSlots.Add(i);
            if (selectedSlots.Count == 0) return;

            PlaySoundEffect?.Invoke(0x01000317u);
            CleanupPendingExportTemp();

            var visit = localVisit;
            var root = importStore.LocalRoot;
            var exportFileName = "NLPP-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip";
            var tempDir = Path.Combine(ImportCache, "export-" + Guid.NewGuid().ToString("N"));
            var tempZipPath = Path.Combine(tempDir, exportFileName);
            pendingExportTempDir = tempDir;

            localBusy = true;
            Render();
            CreateLocalDialog("Local Export Progress", "I N F O R M A T I O N").ShowLoading("正在打包所选存档，请稍候…");

            try
            {
                Directory.CreateDirectory(tempDir);
                LovePlusPhotoAlbum.WaitPendingSaves();
                var slotsLabel = await Task.Run(() => LovePlusLocalBackup.ExportSlots(root, tempZipPath, selectedSlots));
                if (this == null || visit != localVisit || localMode != LocalTransferMode.Export)
                {
                    CleanupPendingExportTemp();
                    return;
                }
                pendingExportSlotsLabel = slotsLabel;

#if UNITY_EDITOR
                var savePath = UnityEditor.EditorUtility.SaveFilePanel("导出本地存档 ZIP", "", exportFileName, "zip");
                if (string.IsNullOrEmpty(savePath))
                {
                    OnSaveExported("");
                }
                else
                {
                    File.Copy(tempZipPath, savePath, overwrite: true);
                    OnSaveExported("ok");
                }
#elif UNITY_ANDROID
                using (var picker = new AndroidJavaClass("dev.loveplus.content.LocalSavePicker"))
                    picker.CallStatic("exportZip", gameObject.name, tempZipPath, exportFileName);
#elif UNITY_IOS
                lp_save_export(gameObject.name, tempZipPath);
#else
                OnSaveExportError("当前平台暂不支持文件导出。");
#endif
            }
            catch (Exception exception)
            {
                Debug.LogWarning("LOVEPLUS_LOCAL_EXPORT_FAILED: " + exception);
                CleanupPendingExportTemp();
                if (this == null || visit != localVisit) return;
                DismissLocalDialog();
                localBusy = false;
                Render();
                var message = exception is InvalidDataException && exception.Message.Length <= 100
                    ? exception.Message
                    : "打包存档失败，请检查设备剩余空间后重试。";
                ShowLocalAcknowledge("W A R N I N G", message);
            }
        }

        [UnityEngine.Scripting.Preserve]
        public void OnSaveExported(string status)
        {
            CleanupPendingExportTemp();
            if (localMode != LocalTransferMode.Export || !localBusy) return;
            DismissLocalDialog();
            localBusy = false;
            Render();
            if (!string.IsNullOrEmpty(status))
            {
                ShowLocalAcknowledge("I N F O R M A T I O N", $"已导出存档：{pendingExportSlotsLabel}。");
            }
        }

        [UnityEngine.Scripting.Preserve]
        public void OnSaveExportError(string error)
        {
            CleanupPendingExportTemp();
            if (localMode != LocalTransferMode.Export || !localBusy) return;
            DismissLocalDialog();
            localBusy = false;
            Render();
            ShowLocalAcknowledge("W A R N I N G", string.IsNullOrEmpty(error) ? "导出存档失败，请检查存储空间与权限。" : error);
        }
    }
}
