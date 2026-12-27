using System;
using UnityEngine;
using UnityEngine.UI;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;
using Context = LovePlus.Scenario.LovePlusCompanionContext;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        enum Section { Presets, Messages, Calls, LovePlus, Date, Memory, World, Data, Title, Prompt }
        Section section;
        string editPrompt;
        bool editPromptFirst;
        InputField promptEditor;
        enum DataAction { Backup, Restore, ClearSlot }
        DataAction dataAction;
        bool HasConnection => !string.IsNullOrWhiteSpace(editKey) && !string.IsNullOrWhiteSpace(editModel) &&
            ChatApi.TryEndpoint(editUrl, out _);
        bool CanEditSlot => HasSlotSettings && key != null && !storageError;
        bool SharingReady => record && share;
        string DraftHint => SettingsChanged ? "有未保存的修改，回到「AI 陪伴」保存生效。" : "当前设置已保存。";
        string SceneState(bool selected, bool mode = false)
        {
            if (!CanEditSlot) return storageError ? "读取失败" : "需恋人档";
            if (!selected) return mode ? "原版" : "已关闭";
            if (!enabledForSlot) return "已暂停";
            if (!HasConnection) return "缺少模型";
            if (!SharingReady) return "需分享经历";
            return mode ? "AI 增强" : "已开启";
        }

        // Each line is one touch target. Status chips report the current selection.
        void MenuItem(string title, string value, Action action, bool active = false, bool danger = false, string detail = null)
        {
            var row = Round(body, title, 0, y, Inner, 28, Color.white, 7, action);
            var color = danger ? Rose : active ? Accent : Muted;
            Label(Box(row, "Title", 9, 0, 114, 28, Color.clear), title, 11, danger ? Rose : Ink, TextAnchor.MiddleLeft);
            if (value.Length > 0)
            {
                var chip = Round(row, "State", 124, 5, 75, 18, active ? Tint : Paper, 8);
                Label(chip, value, 9, color, TextAnchor.MiddleCenter);
            }
            var arrow = Box(row, "Open", 206, 14, 0, 0, Color.clear);
            foreach (int sign in new[] { -1, 1 })
            {
                var line = Round(arrow, "Chevron", -2, sign * 1.6f, 6, 1.4f, color, .7f);
                line.pivot = new Vector2(.5f, .5f);
                line.localRotation = Quaternion.Euler(0, 0, sign * 45);
            }
            if (detail != null)
            {
                row.name = title + " · " + value;
                if (detail.Length > 0)
                {
                    var line = Box(row, "Detail", 9, 26, Inner - 18, 16, Color.clear);
                    var text = Label(line, detail, 9, Muted, TextAnchor.UpperLeft);
                    line.sizeDelta = new Vector2(Inner - 18, Mathf.Ceil(text.preferredHeight) + 1);
                    row.sizeDelta = new Vector2(Inner, line.sizeDelta.y + 33);
                }
            }
            y += row.sizeDelta.y + 3;
            body.sizeDelta = new Vector2(Inner, y);
        }

        void GroupTitle(string title)
        {
            Label(Box(body, "Section", 4, y, Inner - 8, 19, Color.clear), title, 9, Accent, TextAnchor.MiddleLeft);
            y += 19;
        }

        void Options()
        {
            Begin(Page.Options, "AI 陪伴", "保存并返回", storageError ? "读取失败，请检查本机存储。" :
                SettingsChanged ? "有未保存的修改。点「保存并返回」生效。" :
                HasSlotSettings ? "仅调整本档。模型与密钥在本机共用。" : "保存恋人存档后可开启相处功能。");
            var head = Round(body, "Profile", 0, 0, Inner, 31, Tint, 9, Connection);
            Label(Box(head, "Owner", 9, 0, 118, 31, Color.clear),
                HasSlotSettings ? "存档 " + slot.Substring(4) + " · " + person : "尚无恋人存档", 11, Ink, TextAnchor.MiddleLeft);
            Label(Box(head, "Model", 125, 0, 86, 31, Color.clear),
                HasConnection ? "模型已配置  ＞" : "去配置模型  ＞", 9, HasConnection ? Accent : Rose, TextAnchor.MiddleRight);
            y = 35;
            if (options.UnlockFailed && string.IsNullOrEmpty(editKey)) Row("无法读取已保存的密钥，请点上方重新填写。", Rose);
            if (CanEditSlot) Switch("本档 AI 陪伴", enabledForSlot, () => { enabledForSlot = !enabledForSlot; Options(); });
            MenuItem("体验预设", CanEditSlot ? PresetName : "需恋人档", () => Preferences(Section.Presets), enabledForSlot);
            bool hasPrompt = !string.IsNullOrWhiteSpace(editPrompt);
            MenuItem("补充提示词", !CanEditSlot ? "需恋人档" : !hasPrompt ? "未填写" :
                editPromptFirst ? "提示词前" : "提示词后", () => Preferences(Section.Prompt), hasPrompt && CanEditSlot);
            GroupTitle("和她相处");
            string sms = !CanEditSlot ? "需恋人档" : !online ? "已关闭" : !enabledForSlot ? "已暂停" :
                !HasConnection ? "缺少模型" : directSend ? "已开启" : "待授权";
            MenuItem("短信聊天", sms, () => Preferences(Section.Messages), sms == "已开启");
            string calls = SceneState(linkRoom || voiceCall);
            MenuItem("语音与视频通话", calls, () => Preferences(Section.Calls), calls == "已开启");
            MenuItem("LOVE PLUS", SceneState(aiLplus, true), () => Preferences(Section.LovePlus), SceneState(aiLplus, true) == "AI 增强");
            MenuItem("约会互动", SceneState(dateChat, true), () => Preferences(Section.Date), SceneState(dateChat, true) == "AI 增强");
            GroupTitle("她的世界");
            MenuItem("记忆与经历", !CanEditSlot ? "需恋人档" : !record ? "已关闭" : !enabledForSlot ? "已暂停" :
                share ? "允许分享" : "仅本机", () => Preferences(Section.Memory), enabledForSlot && record);
            MenuItem("记忆模型与服务商", "本机共用", () => OpenMemoryModels(true));
            MenuItem("世界与日常生活", !CanEditSlot ? "需恋人档" : !shareWorld ? "未分享" : !enabledForSlot ? "已暂停" :
                "允许分享", () => Preferences(Section.World), shareWorld && enabledForSlot);
            GroupTitle("系统设置");
            MenuItem("模型与连接", HasConnection ? "已配置" : "去配置", Connection, HasConnection);
            MenuItem("语音服务", "未测试", OpenSpeech);
            MenuItem("标题通信", roomModel && enabledForSlot ? "共用模型" : "独立", () => Preferences(Section.Title));
            MenuItem("数据管理", "", () => Preferences(Section.Data));
            if (DebugVisible) MenuItem("人格试读", "调试", PersonaTestMenu);
        }

        string PresetName
        {
            get
            {
                if (!enabledForSlot) return "原作体验";
                if (online && directSend && record && share && shareWorld && greet && !ignoreSchedule && editPace == 1)
                {
                    if (!linkRoom && !voiceCall && !aiLplus && !alpAuto && !alpSpeech && !dateChat && !personal) return "日常陪伴";
                    if (linkRoom && incomingCalls && aiLplus && alpAuto && !alpSpeech && dateChat && personal && !voiceCall) return "沉浸陪伴";
                }
                return "自定义";
            }
        }

        void Preset(bool immersive)
        {
            enabledForSlot = online = directSend = record = share = shareWorld = greet = true;
            linkRoom = incomingCalls = dateChat = aiLplus = alpAuto = personal = immersive;
            alpSpeech = false;
            ignoreSchedule = voiceCall = false;
            editPace = 1;
            Options();
        }

        void Choice(string title, string detail, bool chosen, Action select)
        {
            var card = Round(body, title, 0, y, Inner, 60, chosen ? Tint : Color.white, 10, select);
            var ring = Round(card, "Radio", 9, 10, 12, 12, chosen ? Accent : Muted, 6);
            Round(ring, "Inner", 1, 1, 10, 10, Color.white, 5);
            if (chosen) Round(ring, "Dot", 3, 3, 6, 6, Accent, 3);
            Label(Box(card, "Title", 27, 4, 185, 23, Color.clear), title, 11, chosen ? Accent : Ink, TextAnchor.MiddleLeft);
            var explanation = Box(card, "Explanation", 27, 27, 182, 25, Color.clear);
            var label = Label(explanation, detail, 9, Muted, TextAnchor.UpperLeft);
            float h = Mathf.Ceil(label.preferredHeight);
            explanation.sizeDelta = new Vector2(182, h + 1);
            card.sizeDelta = new Vector2(Inner, h + 37);
            y += card.sizeDelta.y + 6;
            body.sizeDelta = new Vector2(Inner, y);
        }

        void Help(string title, string message)
        {
            MenuItem(title, "说明", () =>
            {
                Begin(Page.Help, title, null);
                Row(message, Ink, 11, Color.white);
            });
        }

        void Selector(string title, string[] choices, int selected, Action<int> change)
        {
            Row(title, Ink, 11);
            LovePlusSettingRow[] rows = null;
            rows = LovePlusSettingRow.Group(SettingLine(title), font, title, choices, 0, 0, Inner,
                selected, index => { change(index); LovePlusSettingRow.Select(rows, index); status.text = page == Page.Speech ? "本页单独保存。返回将放弃本页修改。" : DraftHint; });
        }

        void PromptSettings()
        {
            const int limit = 8192;
            var box = Box(body, "补充提示词", 0, y, Inner, 160, Color.white);
            var editor = promptEditor = Field(box, "输入多行文字，留空使用原提示词", "", limit);
            editor.lineType = InputField.LineType.MultiLineNewline;
            editor.shouldHideMobileInput = true;
            editor.textComponent.alignment = TextAnchor.UpperLeft;
            ((Text)editor.placeholder).alignment = TextAnchor.UpperLeft;
            foreach (var label in new[] { editor.textComponent, editor.placeholder })
            {
                label.rectTransform.offsetMax = new Vector2(-7, -6);
                label.rectTransform.offsetMin = new Vector2(7, 6);
            }
            editor.SetTextWithoutNotify(editPrompt);
            y += box.sizeDelta.y + 4;
            var count = Label(Box(body, "Length", 0, y, Inner, 15, Color.clear), "", 9, Muted, TextAnchor.MiddleRight);
            void Changed(string value)
            {
                if (RevertingDraft(editor)) return;
                editPrompt = value;
                count.text = value.Length + " / " + limit;
                status.text = DraftHint;
            }
            editor.onValueChanged.AddListener(Changed);
            editor.onEndEdit.AddListener(_ => {
                if (editor.text != editPrompt) editor.SetTextWithoutNotify(editPrompt);
            });
            Changed(editPrompt);
            y += 15;
            Selector("插入位置", new[] { "提示词前", "提示词后" }, editPromptFirst ? 0 : 1,
                index => editPromptFirst = index == 0);
            Row("仅用于本档与" + person + "的 AI 对话，随请求发给所选模型。请勿填写密钥。", Muted);
            Fit();
        }

        void FitPromptEditor(float height)
        {
            // Leave room for the position selector and footer. On short screens the page can scroll.
            var box = (RectTransform)promptEditor.transform;
            float delta = Mathf.Max(64, Mathf.Floor(height - 123 - (y - box.sizeDelta.y))) - box.sizeDelta.y;
            if (Mathf.Abs(delta) < .5f) return;
            box.sizeDelta += Vector2.up * delta;
            for (int i = box.GetSiblingIndex() + 1; i < body.childCount; ++i)
                ((RectTransform)body.GetChild(i)).anchoredPosition += Vector2.down * delta;
            y += delta;
            body.sizeDelta = new Vector2(Inner, y);
        }

        void Preferences(Section next)
        {
            section = next;
            string title = next switch
            {
                Section.Presets => "体验预设", Section.Messages => "短信聊天", Section.Calls => "语音与视频通话",
                Section.LovePlus => "LOVE PLUS", Section.Date => "约会互动", Section.Memory => "记忆与经历",
                Section.World => "世界与日常生活", Section.Title => "标题通信", Section.Prompt => "补充提示词", _ => "数据管理"
            };
            Begin(Page.Preferences, title, null, DraftHint);
            void Refresh() => Preferences(next);
            if (next == Section.Data) { DataSettings(); return; }
            if (!CanEditSlot)
            {
                Row(storageError ? "本档记录暂时无法读取，请检查本机存储。" : "先保存一个恋人存档，就能为她单独设置。", Muted);
                MenuItem("模型与连接", "本机共用", Connection);
                return;
            }
            if (next == Section.Prompt) { PromptSettings(); return; }
            if (!enabledForSlot && next != Section.Presets)
                MenuItem("本档陪伴已暂停", "点此恢复", () => { enabledForSlot = true; Refresh(); });
            if (!HasConnection && next != Section.Memory)
                MenuItem("尚未配置模型", "去配置", Connection);
            switch (next)
            {
                case Section.Presets:
                    string preset = PresetName;
                    Choice("原作体验", "暂停本档的陪伴功能。保留密钥、记录和之前的选择。", preset == "原作体验",
                        () => { enabledForSlot = false; Options(); });
                    Choice("日常陪伴", "开启短信直接发送、自然回复和主动来信。允许模型参考角色状态、经历和游戏世界。", preset == "日常陪伴", () => Preset(false));
                    Choice("沉浸陪伴", "在日常陪伴上加入视频通话、主动来电、AI 爱相随、空闲时的自主陪伴和约会聊天。另分享日程、记事本和获准的私人计划。", preset == "沉浸陪伴", () => Preset(true));
                    Choice("自定义", "保留已有功能，逐项调整后自动显示对应预设。", preset == "自定义", () => { enabledForSlot = true; Options(); });
                    Row("两套陪伴预设都不开启麦克风或日语配音。对话会将消息、角色资料和获准历史发给所选服务，可能产生费用。", Muted);
                    break;
                case Section.Messages:
                    Switch("L TALK", online, () => { online = !online; Refresh(); });
                    Switch("直接发送", directSend, () => { directSend = !directSend; Refresh(); });
                    if (!online) Row("L TALK 已关，短信与主动来信暂停。", Rose);
                    else if (!directSend) Row("直接发送已关。开启后才能把短信发给模型。", Rose);
                    Row("发送短信、角色设定和获准历史给所选模型。收起手机后仍可联网，可能收费。", Muted);
                    Switch("她的主动短信", greet, () => { greet = !greet; Refresh(); });
                    Switch("遵循作息", !ignoreSchedule, () => { ignoreSchedule = !ignoreSchedule; Refresh(); });
                    Selector("回复节奏", new[] { "即时", "自然", "慢聊" }, editPace, value => editPace = value);
                    MenuItem("共享上下文", Context.TurnLabel(editTurns) + " / " + Context.BudgetLabel(editBudget), ContextSettings);
                    Help("她什么时候回信？", "开启作息后，上课时她可能先回一句，下课再认真聊。即时省去模拟打字的等待，自然会考虑忙闲和消息长度，慢聊会多等一会儿。主动来信需要本地经历记录，在实时模式下由本机生成。");
                    if (greet && !record) MenuItem("主动来信需记录经历", "去设置", () => Preferences(Section.Memory));
                    break;
                case Section.Calls:
                    Switch("视频通话", linkRoom, () => { linkRoom = !linkRoom; Refresh(); });
                    Switch("语音通话", voiceCall, () => { voiceCall = !voiceCall; Refresh(); });
                    Switch("允许她来电", incomingCalls, () => { incomingCalls = !incomingCalls; Refresh(); });
                    if (incomingCalls && !linkRoom) Row("视频通话已关，来电暂停。", Rose);
                    Row("视频显示游戏角色，可以打字，不调用你的摄像头。主动来电需要开启视频通话。", Muted);
                    Help("语音需要什么？", "请在「AI 陪伴 → 语音服务」配置语音识别和日语配音。未测试，效果未知。按住说话会将录音交给腾讯云识别，日语台词会发给配音服务。");
                    break;
                case Section.LovePlus:
                case Section.Date:
                    bool date = next == Section.Date;
                    bool selected = date ? dateChat : aiLplus;
                    void Mode(bool ai)
                    {
                        if (date) dateChat = ai;
                        else
                        {
                            aiLplus = ai;
                            if (!ai) alpAuto = alpSpeech = false;
                        }
                        Refresh();
                    }
                    Choice(date ? "原版约会" : "原版 LOVE PLUS", "保留原作的对话和互动。", !selected, () => Mode(false));
                    Choice(date ? "AI 增强约会" : "AI LOVE PLUS",
                        date ? "自由活动时可点「聊一聊」。允许分享记事本和私人计划时，她也能提起说好的用餐约定。" :
                            "进入爱相随后，空闲时可点「聊一聊」。她会按当前姿势做动作，也能回应轻触。", selected, () => Mode(true));
                    if (!date && selected)
                    {
                        Switch("自主陪伴", alpAuto, () => { alpAuto = !alpAuto; Refresh(); });
                        Row("爱相随空闲时自动进入陪伴。她可以主动搭话，也可以安静陪着你。", Muted);
                        Row("游戏在前台时可能多次联网并产生费用。仍可点「聊一聊」手动聊天，点「返回」可回到原作。", Muted);
                        Switch("日语配音", alpSpeech, () => { alpSpeech = !alpSpeech; Refresh(); });
                        Row("在「AI 陪伴 → 语音服务」配置配音。未测试，效果未知。只发送日语台词，不启用麦克风。", Muted);
                    }
                    Row("爱相随和约会可分别设置。聊天使用你选的模型，会发送近期短信与共同经历。", Muted);
                    break;
                case Section.Memory:
                    MenuItem("长期记忆", "总结与召回", LongMemorySettings);
                    if (CanEditSlot) MenuItem("向量召回", "进度与补齐", () => OpenRecall(false));
                    MenuItem("共享上下文", Context.TurnLabel(editTurns) + " / " + Context.BudgetLabel(editBudget), ContextSettings);
                    Switch("本地经历记录", record, () => { record = !record; Refresh(); });
                    Row("在本机记下约会和见面。游戏保存前的临时经历，重新读档会丢失。", Muted);
                    Switch("发送角色状态与经历", share, () => { share = !share; Refresh(); });
                    Row("允许发送性格、心情、作息和相关经历。开启通话或见面后，短信和这些场景会按轮数和上下文预算共享对话原文。标题画面的通信独立。", Muted);
                    Switch("分享日程与记事本", personal, () => { personal = !personal; Refresh(); });
                    Row("包括约会、偏好、口头约定和游玩摘要。另开启游戏世界后，可参考获准的相处习惯、造型和礼物。", Muted);
                    if (!record && share) Row("经历记录已关，分享已暂停。", Rose);
                    else if (!share && personal) Row("分享日程需要先允许发送角色状态与经历。", Rose);
                    break;
                case Section.World:
                    GroupTitle("她独处的时候");
                    Switch("自主思考", reflectForSlot, () =>
                    {
                        reflectForSlot = !reflectForSlot;
                        Refresh();
                    });
                    Row("实时自宅空闲时，她会接着上次的想法考虑近况。将近期获准的对话、经历、私人想法和游戏资料发给自主思考模型，可能计费。允许说出口的部分也会用于聊天。关闭主动短信仍可思考。", Muted);
                    if (reflectForSlot)
                    {
                        Switch("允许自主思考使用移动数据", reflectMobile, () => { reflectMobile = !reflectMobile; Refresh(); });
                        var endpoint = options.MemoryEndpoint(LovePlusCompanionOptions.ReflectionModelIndex);
                        if (endpoint == null) Row("待配置。请到「记忆模型与服务商」设置自主思考模型。", Rose);
                        else Row("思考模型 · " + endpoint.Model + (reflectMobile ? " · 允许流量" : " · 仅 Wi-Fi") +
                            "\n" + new Uri(endpoint.Url).Host, Accent);
                        bool reflectionSharingReady = online && record && share && personal && shareWorld && enabledForSlot &&
                            editTurns > 0 && history.life?.autonomy == true;
                        if (!reflectionSharingReady)
                            Row("尚未生效。需要本档开启陪伴、联网、经历记录与分享、日程、游戏世界、私人计划，历史轮数大于零。", Rose);
                    }
                    GroupTitle("她能了解的世界");
                    Switch("分享游戏世界", shareWorld, () => { shareWorld = !shareWorld; Refresh(); });
                    Row("她可以了解日期、天气、节日、地图和游戏内新闻。她读新闻不会改变你的未读标记。", Muted);
                    Selector("查询方式", new[] { "本机查询", "模型选工具" }, useTools ? 1 : 0, n => useTools = n == 1);
                    Help("她能查什么？", "本机查询由游戏挑选资料。模型选工具时，她能主动查天气、场所和获准的日程，也可以提出约定。可能多请求一次并产生费用。日程与记事本的权限在「记忆与经历」里。");
                    MenuItem("记忆与经历", "分享范围", () => Preferences(Section.Memory));
                    break;
                case Section.Title:
                    Switch("标题通信使用此模型", roomModel, () => { roomModel = !roomModel; Refresh(); });
                    Row("标题画面的「通信」拥有独立记忆。只借用模型连接，不带入恋人短信和约会记录。已有独立配置时优先使用它。", Muted);
                    break;
            }
            if (!SharingReady && (next == Section.Calls || next == Section.LovePlus || next == Section.Date))
                MenuItem("需记录并分享经历", "去设置", () => Preferences(Section.Memory));
        }

        void DataSettings()
        {
            if (CanEditSlot)
            {
                GroupTitle("存档 " + slot.Substring(4) + " · " + person);
                Row("聊天 " + history.turns.Count + " 轮     共同经历 " + history.events.Count + " 条", Ink, 11, Tint);
                Row("在小手机的「L TALK → 记录」里可以逐轮删除短信。「共同回忆」里可以管理经历。", Muted);
                MenuItem("备份本档 AI 记录", "仅本机", () => ConfirmData(DataAction.Backup));
                bool found = journal.HasBackup(slot, girl, key);
                MenuItem("恢复本档 AI 记录", found ? "有备份" : "无备份", () =>
                {
                    if (found) ConfirmData(DataAction.Restore);
                    else status.text = "当前游戏存档版本没有本机备份。";
                });
                Row("备份仅供当前存档版本恢复。游戏再次保存后，旧版本备份不再适用。卸载或清除应用数据会一并删除。", Muted);
                MenuItem("清空本档 AI 记录", "", () => ConfirmData(DataAction.ClearSlot), danger: true);
            }
            GroupTitle("所有存档");
            MenuItem("清空全部 AI 记录", "", () =>
            {
                if (SettingsChanged) { status.text = "请先保存或放弃设置修改。"; return; }
                Begin(Page.Clear, "清空全部 AI 记录", "确认全部清空");
                Row("删除所有存档的短信、记事本、阅读记录、经历、通话与见面记录及本机副本。无法撤销。", Rose, 12);
                Row("不涉及原生存档、独立通信房间、连接设置及服务商已经收到的内容。", Muted);
            }, danger: true);
        }

        void ConfirmData(DataAction action)
        {
            if (SettingsChanged) { status.text = "请先保存或放弃设置修改。"; return; }
            dataAction = action;
            Begin(Page.ConfirmData, "存档 " + slot.Substring(4) + " · " + person, action switch
            {
                DataAction.Backup => "确认备份", DataAction.Restore => "确认恢复", _ => "确认清空本档"
            });
            Row(action switch
            {
                DataAction.Backup => "备份当前已写入的聊天、记事本、经历与通话记录。将覆盖这个版本的旧备份，不包含密钥和临时经历。",
                DataAction.Restore => "用本机备份替换当前 AI 记录。备份后新增的记录会丢失。请重新授权短信发送、通话和见面。",
                _ => "删除本档的所有 AI 记录及回退副本，保留手动备份。已删除的内容无法直接撤销。"
            }, action == DataAction.Backup ? Ink : Rose, 11);
            Row("不修改原生游戏进度。", Muted);
        }

        internal Action<string> AfterDataChange;
        void ApplyDataAction()
        {
            if (!CanEditSlot || !current()) { Close(); return; }
            try
            {
                if (dataAction == DataAction.Backup)
                {
                    journal.BackupSlot(slot, girl, key);
                    Preferences(Section.Data);
                    status.text = "已备份到本机。";
                    return;
                }
                if (dataAction == DataAction.Restore) journal.RestoreSlot(slot, girl, key);
                else journal.ClearSlot(slot);
                options.Senders.Remove(settingsSender);
                linkRoom = voiceCall = aiLplus = alpAuto = alpSpeech = dateChat = incomingCalls = roomModel = directSend = false;
                reflectForSlot = reflectMobile = false;
                ApplySendSettings();
                options.Save();
                AfterDataChange?.Invoke(slot);
                Close();
            }
            catch (System.IO.FileNotFoundException) { status.text = "没有找到可用的本档记录或备份。"; }
            catch (Exception) { status.text = "操作未完成，请检查备份和存储空间。"; }
        }

        void SavePreferences()
        {
            if (current != null && !current()) { Close(); return; }
            if (!SettingsChanged) { Close(); return; }
            bool rebind = ConnectionOrSharingChanged || !options.HasProfiles;
            bool connectionChanged = options.Key != editKey || options.Url != editUrl || options.Model != editModel;
            bool hasRoom = linkRoom || voiceCall || aiLplus || dateChat || roomModel;
            if (CanEditSlot && enabledForSlot && (hasRoom || online && directSend) && !HasConnection)
            {
                status.text = "请先在「模型与连接」填好服务、密钥和模型。";
                return;
            }
            if (CanEditSlot && (hasRoom || reflectForSlot) && history.roomId == null)
            {
                try { history.roomId = journal.EnsureRoomId(slot, girl, key); }
                catch (Exception) { status.text = "无法保存本档授权，请检查本机存储。"; return; }
            }
            if (options.UnlockFailed && rememberKey && string.IsNullOrEmpty(editKey) && connectionChanged)
            {
                status.text = "无法读取旧密钥。请重新填写或关闭记住密钥。";
                return;
            }
            if ((connectionChanged || rememberKey != options.RememberKey) &&
                !options.TrySaveCredential(rememberKey, editUrl, editKey))
            {
                status.text = "密钥保存失败，请检查本机安全存储。";
                return;
            }
            if (connectionChanged)
            {
                // A previously granted room must not automatically follow a new main model.
                if (RoomGranted(options.ReflectionRooms)) reflectForSlot = reflectMobile = false;
                options.ClearRoomGrants();
                options.Senders.Clear();
            }
            if (CanEditSlot)
            {
                ApplySendSettings();
                options.SetProfile(new LovePlusCompanionOptions.Profile
                {
                    sender = settingsSender, enabled = enabledForSlot, online = online, record = record, share = share,
                    personal = personal, world = shareWorld, tools = useTools, greet = greet, ignoreSchedule = ignoreSchedule,
                    promptText = string.IsNullOrWhiteSpace(editPrompt) ? "" : editPrompt, promptFirst = editPromptFirst,
                    turns = editTurns, budget = editBudget, recall = editRecall, pace = editPace
                });
            }
            options.Url = editUrl; options.Model = editModel; options.Effort = editEffort;
            options.Save();
            if (rebind) apply();
            Close();
        }
    }
}
