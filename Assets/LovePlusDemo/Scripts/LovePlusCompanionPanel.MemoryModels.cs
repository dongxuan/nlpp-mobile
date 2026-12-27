using System;
using System.Linq;
using System.Threading;
using MemoryProvider = LovePlus.Demo.LovePlusCompanionOptions.MemoryProvider;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;
using MemoryModelMode = LovePlus.Demo.LovePlusCompanionOptions.MemoryModelMode;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        static readonly string[] MemoryModelTitles = LovePlusCompanionOptions.MemoryModelTitles;
        static readonly string[] MemoryModelPurposes =
        {
            "将需要总结的对话发给此服务，生成剧情总结。",
            "把剧情摘要发给此服务，由它提取记忆锚点。",
            "将记忆文本和检索词发给此服务，生成向量。",
            "将检索词和候选记忆发给此服务，重新排序。",
            "启用本档自主思考后，才会向此服务发送近期已授权的经历、内在状态和世界资料，可能产生费用。"
        };

        const string MemoryTestHint = "测试只发固定样例，不读取聊天，可能计费。";
        bool MemoryConnectionPage => page == Page.MemoryModelConnection || page == Page.MemoryProviderEdit;
        // Results last only for this settings session and the exact connection that was tested.
        readonly string[] memoryTestsPassed = new string[MemoryModelTitles.Length];
        string pendingMemoryTest;
        static string MemoryTestId(LovePlusMemoryEndpoint endpoint) => LovePlusCompanionJournal.Fingerprint(
            endpoint.Url + "\n" + endpoint.Model + "\n" + endpoint.Key);

        bool memoryFromOptions;
        int memoryModelIndex = -1, memoryReuseIndex = -1;
        string memoryProviderId, editProviderId;
        MemoryModelMode memoryModelMode;
        LovePlusMemoryEndpoint memoryModelDraft;
        InputField memoryUrl, memoryKey, memoryModel, providerName;

        void OpenMemoryModels(bool fromOptions)
        {
            memoryFromOptions = fromOptions;
            MemoryModels();
        }

        void MemoryModels()
        {
            memoryModelIndex = memoryReuseIndex = -1;
            memoryProviderId = editProviderId = null;
            memoryModelDraft = null;
            providerName = memoryUrl = memoryKey = memoryModel = null;
            Begin(Page.MemoryModels, "记忆模型与服务商", null, "长期记忆与自主思考各需在本档授权。");
            var providers = options.MemoryProviders;
            if (providers == null)
            {
                Row("无法读取已保存的连接，请稍后重试。", Rose);
                return;
            }
            MenuItem("服务商管理", providers.Count == 0 ? "去添加" : providers.Count + " 家", MemoryProviders);
            Row("地址和密钥只需填一次。下面各项可共用服务商，分别选择模型。", Muted);
            for (var i = 0; i < MemoryModelTitles.Length; i++)
            {
                var index = i;
                var endpoint = options.MemoryEndpoint(index);
                var mode = options.MemoryConnectionMode(index);
                bool passed = endpoint != null && memoryTestsPassed[index] == MemoryTestId(endpoint);
                string state = passed ? "测试通过" : endpoint != null ? "已配置" :
                    mode == MemoryModelMode.Disabled ? "未启用" : "配置未就绪";
                var source = mode == MemoryModelMode.Provider ? options.FindMemoryProvider(options.MemoryProviderId(index))?.Name :
                    mode == MemoryModelMode.Independent ? "独立连接" : "正文连接";
                MenuItem(MemoryModelTitles[index], state, () =>
                {
                    memoryModelIndex = index;
                    memoryModelMode = mode;
                    memoryProviderId = mode == MemoryModelMode.Provider ? options.MemoryProviderId(index) : null;
                    memoryModelDraft = options.MemoryConnectionDraft(index);
                    MemoryModelForm();
                }, endpoint != null, detail: endpoint != null ? source + " · " + endpoint.Model : "");
            }
        }

        string MemoryProviderUsers(string id) => string.Join("、", MemoryModelTitles.Where((_, i) =>
            options.MemoryProviderId(i) == id));

        void MemoryProviders()
        {
            editProviderId = null;
            providerName = memoryUrl = memoryKey = null;
            Begin(Page.MemoryProviders, "服务商管理", null);
            Link("添加服务商", () => MemoryProviderForm(null));
            Row("修改地址或密钥后，所有复用它的记忆模型都会一起更新。", Muted);
            foreach (var provider in options.MemoryProviders)
            {
                var users = MemoryProviderUsers(provider.Id);
                Link(provider.Name, () => MemoryProviderForm(provider));
                Row(new Uri(provider.Url).Host + "\n" + (users.Length == 0 ? "暂未使用" : users), Muted);
            }
        }

        void MemoryProviderForm(MemoryProvider provider)
        {
            if (task != null) return;
            editProviderId = provider?.Id;
            Begin(Page.MemoryProviderEdit, provider == null ? "添加服务商" : "编辑服务商", "保存服务商");
            providerName = SettingField("服务商名称", "例如 硅基流动", provider?.Name ?? "");
            providerName.characterLimit = 14;
            MemoryAddressFields(provider?.Url ?? "", provider?.Key ?? "");
            Link("检查模型列表", () => StartMemoryListing(memoryUrl.text.Trim(), memoryKey.text.Trim()));
            Row("这里只检查列表。保存后可在每项用途里测试具体模型。", Muted);
            if (provider == null) return;
            var users = MemoryProviderUsers(provider.Id);
            if (users.Length != 0)
                Row(users + "正在使用此连接。删除前请先换连接或停用这些功能。", Muted);
            else
                Link("删除服务商", () =>
                {
                    if (task != null) return;
                    Begin(Page.MemoryProviderDelete, "删除服务商", "确认删除");
                    Row("将从本机删除「" + provider.Name + "」的地址和密钥。", Rose);
                });
        }

        void LeaveMemoryProvider()
        {
            providerName = memoryUrl = memoryKey = null;
            editProviderId = null;
            if (memoryModelIndex >= 0) MemoryModelForm();
            else MemoryProviders();
        }

        // The connection editor saves immediately, outside the per-slot settings draft.
        // No other room should silently follow a change of reflection service.
        void CheckReflectionService(string previous)
        {
            if (previous == options.MemoryEndpoint(LovePlusCompanionOptions.ReflectionModelIndex)?.Fingerprint) return;
            reflectForSlot = reflectMobile = false;
            if (options.ReflectionRooms.Count == 0 && options.ReflectionMobile.Count == 0) return;
            options.ReflectionRooms.Clear();
            options.ReflectionMobile.Clear();
            if (Application.isPlaying) options.Save();
            status.text = "自主思考的服务已变更。请在「世界与日常生活」按档重新开启自主思考。";
        }

        void SaveMemoryProvider()
        {
            var name = providerName.text.Trim();
            var address = memoryUrl.text.Trim();
            var key = memoryKey.text.Trim();
            if (string.IsNullOrEmpty(name) || name.Any(char.IsControl))
            {
                status.text = "请为服务商起一个名字。";
                return;
            }
            if (options.MemoryProviders.Any(p => p.Id != editProviderId &&
                string.Equals(name, p.Name, StringComparison.OrdinalIgnoreCase)))
            {
                status.text = "服务商名称已存在，请换一个名字。";
                return;
            }
            if (!ValidMemoryConnection(address, key)) return;
            var provider = new MemoryProvider
            {
                Id = editProviderId ?? Guid.NewGuid().ToString("N"), Name = name, Url = address, Key = key
            };
            string previous = options.MemoryEndpoint(LovePlusCompanionOptions.ReflectionModelIndex)?.Fingerprint;
            if (!options.SaveMemoryProvider(provider))
            {
                status.text = "保存失败，原连接未更改。";
                return;
            }
            if (memoryModelIndex >= 0)
            {
                memoryModelMode = MemoryModelMode.Provider;
                memoryProviderId = provider.Id;
                memoryReuseIndex = -1;
            }
            LeaveMemoryProvider();
            CheckReflectionService(previous);
        }

        void RemoveMemoryProvider()
        {
            if (options.DeleteMemoryProvider(editProviderId)) MemoryProviders();
            else status.text = "删除失败，请检查是否仍有模型在使用。";
        }

        void MemoryAddressFields(string url, string key)
        {
            memoryUrl = SettingField("接口地址 · HTTPS", "https://example.com/v1", url, paste: true);
            memoryKey = SettingField(options.CanRememberMemoryKeys ? "API Key · 加密保存在本机" : "API Key · 仅本次运行有效",
                "粘贴服务商密钥", key, true, true);
            memoryKey.onValueChanged.AddListener(_ => ClearMemoryFeedback());
            var previousAddress = memoryUrl.text;
            memoryUrl.onValueChanged.AddListener(address =>
            {
                if (ChatApi.TryEndpoint(previousAddress, out var previous) &&
                    (!ChatApi.TryEndpoint(address, out var next) || previous != next))
                    memoryKey.SetTextWithoutNotify("");
                previousAddress = address;
                ClearMemoryFeedback();
            });
        }

        void ClearMemoryFeedback()
        {
            if (task != null) Interrupt();
            status.text = page == Page.MemoryModelConnection ? MemoryTestHint : "";
        }

        void MemoryModelForm()
        {
            Begin(Page.MemoryModelConnection, MemoryModelTitles[memoryModelIndex], "保存连接");
            memoryUrl = memoryKey = memoryModel = null;
            Row(MemoryModelPurposes[memoryModelIndex], Muted);
            GroupTitle("连接来源");
            foreach (var p in options.MemoryProviders)
                MemoryModeChoice("复用 · " + p.Name, MemoryModelMode.Provider, p.Id);
            for (int i = 0; i < MemoryModelTitles.Length; i++)
                if (i != memoryModelIndex && options.MemoryConnectionMode(i) == MemoryModelMode.Independent &&
                    options.MemoryEndpoint(i) != null)
                    MemoryModeChoice("复用" + MemoryModelTitles[i] + "的连接", MemoryModelMode.Provider, null, i);
            MemoryModeChoice("复用正文地址和密钥，另选模型", MemoryModelMode.ConversationConnection);
            if (LovePlusCompanionOptions.CanReuseConversationModel(memoryModelIndex))
                MemoryModeChoice("与正文连接和模型完全相同", MemoryModelMode.ConversationModel);
            MenuItem("添加服务商", "新连接", () =>
            {
                if (task != null) return;
                ReadMemoryModelDraft();
                MemoryProviderForm(null);
            });
            MemoryModeChoice("独立连接", MemoryModelMode.Independent);
            MemoryModeChoice("不使用", MemoryModelMode.Disabled);

            if (memoryModelMode == MemoryModelMode.Independent)
                MemoryAddressFields(memoryModelDraft.Url, memoryModelDraft.Key);
            if (memoryModelMode == MemoryModelMode.Provider || memoryModelMode == MemoryModelMode.ConversationConnection)
            {
                var resolved = SelectedMemoryConnection();
                if (ChatApi.TryEndpoint(resolved?.Url, out var address))
                    Row("将连接 " + address.Host, Accent);
                else Row("连接不可用，请重新选择。", Rose);
                if (memoryReuseIndex >= 0)
                    Row("保存后，两项将共用一个服务商，可在「服务商管理」中修改。", Muted);
            }
            if (memoryModelMode == MemoryModelMode.Disabled) return;
            status.text = MemoryTestHint;
            if (memoryModelMode == MemoryModelMode.ConversationModel)
            {
                Row("正文模型 · " + (string.IsNullOrWhiteSpace(options.Model) ? "尚未保存" : options.Model), Accent);
                Link("测试模型", TestMemoryModel);
                return;
            }
            memoryModel = Field(Box(body, "模型", 0, y, Inner, 31, Color.white),
                "拉取或填写模型", memoryModelDraft.Model, 300);
            memoryModel.onValueChanged.AddListener(_ => ClearMemoryFeedback());
            y += 35;
            ButtonAt(body, "拉取模型", 0, y, 108, 31, FetchMemoryModels);
            ButtonAt(body, "测试模型", 112, y, 108, 31, TestMemoryModel, true);
            y += 35;
            body.sizeDelta = new Vector2(Inner, y);
        }

        void MemoryModeChoice(string title, MemoryModelMode choice, string id = null, int reuse = -1)
        {
            var selected = memoryModelMode == choice && memoryProviderId == id && memoryReuseIndex == reuse;
            var label = (selected ? "● " : "○ ") + title;
            var row = Round(body, label, 0, y, Inner, 28, selected ? Tint : Color.white, 7, () =>
            {
                if (task != null || selected) return;
                ReadMemoryModelDraft();
                memoryModelMode = choice;
                memoryProviderId = id;
                memoryReuseIndex = reuse;
                MemoryModelForm();
            });
            Label(Box(row, "Choice", 9, 0, Inner - 14, 28, Color.clear), label, 11, selected ? Accent : Ink, TextAnchor.MiddleLeft);
            y += 31;
            body.sizeDelta = new Vector2(Inner, y);
        }

        LovePlusMemoryEndpoint SelectedMemoryConnection() =>
            options.ResolveMemoryConnection(memoryModelMode, memoryModelDraft, memoryProviderId, memoryReuseIndex);

        void ReadMemoryModelDraft()
        {
            if (memoryModel != null) memoryModelDraft.Model = memoryModel.text.Trim();
            if (memoryUrl != null) memoryModelDraft.Url = memoryUrl.text.Trim();
            if (memoryKey != null) memoryModelDraft.Key = memoryKey.text.Trim();
        }

        void SaveMemoryModelConnection()
        {
            ReadMemoryModelDraft();
            if (memoryModelMode == MemoryModelMode.Independent &&
                !ValidMemoryConnection(memoryModelDraft.Url, memoryModelDraft.Key)) return;
            if (memoryModel != null && string.IsNullOrWhiteSpace(memoryModelDraft.Model))
            {
                status.text = "请填写模型或从模型列表选择。";
                return;
            }
            if (memoryModelMode == MemoryModelMode.Provider && SelectedMemoryConnection()?.Ready != true)
            {
                status.text = "服务商连接不可用，请检查配置。";
                return;
            }
            string previous = options.MemoryEndpoint(LovePlusCompanionOptions.ReflectionModelIndex)?.Fingerprint;
            if (!options.SaveMemoryConnection(memoryModelIndex, memoryModelMode, memoryModelDraft, memoryProviderId, memoryReuseIndex))
            {
                status.text = "安全存储更新失败，请重试。";
                return;
            }
            MemoryModels();
            CheckReflectionService(previous);
        }

        bool ValidMemoryConnection(string address, string key)
        {
            if (!ChatApi.TryEndpoint(address, out _))
                status.text = "请填写 HTTPS 接口地址，通常填到 /v1。";
            else if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl))
                status.text = "请先填写 API Key。";
            else return true;
            return false;
        }

        void TestMemoryModel()
        {
            if (task != null || memoryModelMode == MemoryModelMode.Disabled) return;
            ReadMemoryModelDraft();
            var endpoint = SelectedMemoryConnection();
            if (!ValidMemoryConnection(endpoint?.Url, endpoint?.Key))
            {
                if (memoryModelMode == MemoryModelMode.ConversationConnection || memoryModelMode == MemoryModelMode.ConversationModel)
                    status.text = "请先保存正文连接和 API Key。";
                return;
            }
            if (!endpoint.Ready)
            {
                status.text = memoryModelMode == MemoryModelMode.ConversationModel ? "请先保存正文模型。" : "请先拉取或填写模型。";
                return;
            }
            pendingMemoryTest = MemoryTestId(endpoint);
            memoryTestsPassed[memoryModelIndex] = null;
            cancellation = new CancellationTokenSource();
            task = LovePlusLongMemory.TestModelAsync(memoryModelIndex, endpoint, cancellation.Token);
            LockMemoryModelFields(true);
            ShowProgress("正在测试" + MemoryModelTitles[memoryModelIndex]);
            StartWaiting(false);
        }

        void FinishMemoryTest(ChatApi.Result result)
        {
            if (result.Error != null || string.IsNullOrEmpty(result.Text))
            {
                status.text = result.Error ?? "测试未返回结果。";
                return;
            }
            var endpoint = SelectedMemoryConnection();
            if (endpoint?.Ready != true || pendingMemoryTest != MemoryTestId(endpoint))
            {
                status.text = "连接已更改，请重新测试。";
                return;
            }
            memoryTestsPassed[memoryModelIndex] = pendingMemoryTest;
            var seconds = Time.realtimeSinceStartup - requestStarted;
            status.text = $"测试通过 · {seconds:0.0} 秒\n{result.Text}";
        }

        void FetchMemoryModels()
        {
            if (task != null) return;
            ReadMemoryModelDraft();
            var resolved = SelectedMemoryConnection();
            StartMemoryListing(resolved?.Url, resolved?.Key);
        }

        void StartMemoryListing(string address, string key)
        {
            if (task != null) return;
            if (!ValidMemoryConnection(address, key))
            {
                if (page == Page.MemoryModelConnection && memoryModelMode == MemoryModelMode.ConversationConnection)
                    status.text = "请先保存正文的连接地址和 API Key。";
                return;
            }

            cancellation = new CancellationTokenSource();
            task = ChatApi.ListModelsAsync(address, key, cancellation.Token, progress: ShowProgress);
            LockMemoryModelFields(true);
            StartWaiting(true);
        }

        void LockMemoryModelFields(bool locked)
        {
            if (providerName != null) providerName.interactable = !locked;
            if (memoryUrl != null) memoryUrl.interactable = !locked;
            if (memoryKey != null) memoryKey.interactable = !locked;
            if (memoryModel != null) memoryModel.interactable = !locked;
        }

        void FinishMemoryModelListing(ChatApi.Result result)
        {
            if (result.Models == null)
            {
                status.text = result.Error ?? "无法获取模型列表，仍可手动填写模型。";
                return;
            }
            if (page == Page.MemoryProviderEdit)
            {
                status.text = $"已获取 {result.Models.Length} 个模型。具体模型需单独测试。";
                return;
            }

            finishPicking = choice =>
            {
                finishPicking = null;
                models = null;
                if (choice != null) memoryModelDraft.Model = choice;
                MemoryModelForm();
            };
            models = result.Models;
            usingCachedModels = false;
            Begin(Page.Models, "选择" + MemoryModelTitles[memoryModelIndex] + "模型", null);
            search.SetTextWithoutNotify("");
            ShowMatches();
        }
    }
}
