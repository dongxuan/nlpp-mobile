using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusGameSettingsOverlay
    {
        private GameObject quickEntry, quickPage;
        private LovePlusJsonSaveStore quickStore;
        private LovePlusScheduleContent quickContent;
        private Action<int> quickRefresh;
        private RectTransform quickPanel;
        private Text quickInfo;
        private LovePlusTexturedButton quickSource, quickCreate;
        private readonly LovePlusTexturedButton[] quickChoices = new LovePlusTexturedButton[3];
        private readonly string[] quickNames = { "高岭爱花", "小早川凛子", "姊崎宁宁" };
        private readonly List<(int slot, LovePlusPlayerProfile profile)> quickProfiles = new List<(int, LovePlusPlayerProfile)>();
        private readonly List<int> quickSlots = new List<int>();
        private int quickIndex;
        private bool quickConfirm;

        public void ConfigureQuickStart(LovePlusJsonSaveStore store, LovePlusScheduleContent content, Action<int> refresh)
        {
            quickStore = store;
            quickContent = content;
            quickRefresh = refresh;
            quickProfiles.Clear();
            quickEntry.SetActive(store != null && content != null);
            LayoutDebugMenuEntries();
        }

        private static string QuickSlot(int index) => $"save{index+1:00}";

        private void OpenQuickStart()
        {
            if (quickStore == null || quickContent == null) return;
            quickProfiles.Clear();
            quickSlots.Clear();
            for (int i = 0; i < LovePlusJsonSaveStore.StorySlotCount; i++)
            {
                string slot = QuickSlot(i);
                if (!quickStore.SlotHasFiles(slot)) { quickSlots.Add(i); continue; }
                try
                {
                    if (!quickStore.TryLoad(slot, out var doc)) continue;
                    var profile = LovePlusSaveCodec.Restore(doc).StoryMode.Profile;
                    if (profile != null) quickProfiles.Add((i, profile));
                }
                catch (Exception ex) { Debug.LogWarning($"Skipped profile {i+1}: {ex.GetType().Name}"); }
            }
            if (quickSlots.Count == 0) { ShowDebugMessage("没有空闲槽位，未修改存档。"); return; }
            if (quickProfiles.Count == 0) { ShowDebugMessage("请先在正常游戏中建立玩家资料并存档。"); return; }
            if (quickPage == null) BuildQuickPage();
            quickIndex = 0;
            quickConfirm = false;
            foreach (var choice in quickChoices) choice.Selected = false;
            RefreshQuickStart();
            ShowSubpage(quickPage);
        }

        private void BuildQuickPage()
        {
            quickPage = CreateRectObject("Quick Lover Page", overlayRoot.transform);
            Stretch((RectTransform)quickPage.transform);
            var area = (RectTransform)CreateRectObject("Quick Safe Area", quickPage.transform).transform;
            Stretch(area);
            area.gameObject.AddComponent<LovePlusSafeArea>();
            quickPanel = LovePlusWindowFrame.Create(area, "Quick Panel", LovePlusWindowStyle.TelephonePlus,
                Vector2.zero, new Vector2(226, 364)).rectTransform;
            Text Line(string id, string text, int y, int size, int height = 22) =>
                SettingsLabel(quickPanel, id, text, size, new Vector2(0,y), new Vector2(202,height), TextAnchor.MiddleCenter);
            Line("Quick Title", "快速创建恋人存档", 155, 15);
            Line("Quick Hint", "沿用玩家资料 · 点击切换来源", 129, 10);
            quickSource = LovePlusTexturedButton.Create(quickPanel, font, "Quick Source", "",
                new Vector2(0,103), new Vector2(196,28), () =>
                {
                    quickIndex = (quickIndex+1) % quickProfiles.Count;
                    RefreshQuickStart();
                }, fontSize: 11);
            Line("Quick Caption", "选择恋人（可多选）", 68, 11);
            for (int i = 0; i < quickChoices.Length; i++)
            {
                int girl = i;
                quickChoices[i] = LovePlusTexturedButton.Create(quickPanel, font, "Quick Girl " + i, quickNames[i],
                    new Vector2(0,39-i*34), new Vector2(196,28), () =>
                    {
                        quickChoices[girl].Selected = !quickChoices[girl].Selected;
                        RefreshQuickStart();
                    }, fontSize: 12);
            }
            quickInfo = Line("Quick Info", "", -72, 11, 44);
            Line("Quick Date", "今天开始交往 · 仅写入空槽", -111, 10);
            LovePlusTexturedButton.Create(quickPanel, font, "Quick Back", "返回",
                new Vector2(-53,-146), new Vector2(87,28), BackQuick, fontSize: 11);
            quickCreate = LovePlusTexturedButton.Create(quickPanel, font, "Quick Create", "下一步",
                new Vector2(48,-146), new Vector2(101,28), CreateQuick, fontSize: 11);
            quickPage.SetActive(false);
        }

        private void BackQuick()
        {
            if (!quickConfirm) { ShowSubpage(debugMenuRoot); return; }
            quickConfirm = false;
            RefreshQuickStart();
        }

        private void RefreshQuickStart()
        {
            var source = quickProfiles[quickIndex];
            quickSource.Label.text = $"存档 {source.slot+1:00}  {source.profile.DisplayName}";
            quickSource.interactable = !quickConfirm && quickProfiles.Count > 1;
            int count = 0;
            for (int i = 0; i < quickChoices.Length; i++)
            {
                var choice = quickChoices[i];
                choice.interactable = !quickConfirm;
                choice.Label.text = quickNames[i];
                if (!choice.Selected) continue;
                if (count < quickSlots.Count) choice.Label.text += $"   →  {quickSlots[count]+1:00}";
                else choice.Label.text += "   空槽不足";
                count++;
            }
            quickInfo.text = quickConfirm ? "请核对上方角色和槽位\n确认后将分别保存新进度" :
                count > quickSlots.Count ? "空槽不足，请减少选择" :
                $"已选 {count} 人，剩余空槽 {quickSlots.Count-count} 个\n不继承道具和剧情进度";
            quickCreate.interactable = count > 0 && count <= quickSlots.Count;
            quickCreate.Label.text = quickConfirm ? "确认创建" : "下一步";
            FitSettingsPanel(quickPanel,(RectTransform)quickPanel.parent);
        }

        private void CreateQuick()
        {
            if (currentSubpage != quickPage || !quickCreate.interactable) return;
            if (!quickConfirm) { quickConfirm = true; RefreshQuickStart(); return; }
            quickCreate.interactable = false;
            var done = new List<string>();
            try
            {
                var now = DateTime.Now;
                var docs = new List<LovePlusSaveDocument>();
                for (int i = 0; i < quickChoices.Length; i++)
                    if (quickChoices[i].Selected)
                        docs.Add(LovePlusStoryModeSession.PrepareQuickStart(quickProfiles[quickIndex].profile,
                            i, now, quickContent, Application.temporaryCachePath));
                if (quickSlots.Take(docs.Count).Any(i => quickStore.SlotHasFiles(QuickSlot(i))))
                    throw new InvalidOperationException("Slot changed");
                for (int i = 0; i < docs.Count; i++)
                {
                    int slot = quickSlots[i];
                    if (!quickStore.TryImportEmptySlot(QuickSlot(slot), docs[i]))
                        throw new InvalidOperationException("Slot occupied");
                    done.Add((slot+1).ToString("00"));
                    quickRefresh?.Invoke(slot);
                }
                ShowDebugMessage("已创建存档 " + string.Join("、", done) + "\n请从标题页读取新存档。");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                ShowDebugMessage((done.Count == 0 ? "创建失败" : "仅创建了 " + string.Join("、",done)) +
                    "，请检查槽位及可用空间。");
            }
        }
    }
}
