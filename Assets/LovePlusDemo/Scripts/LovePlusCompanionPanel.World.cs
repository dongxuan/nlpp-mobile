using System;
using System.Linq;
using System.Globalization;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using UnityEngine.UI;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Life = LovePlus.Scenario.LovePlusCompanionLife;
using World = LovePlus.Scenario.LovePlusCompanionWorld;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        internal string PhoneNotice;
        bool shareWorld, personal, useTools, greet, following, localOnly;
        Func<DateTime> clock;
        Func<bool, World> snapshot;
        Action<World.Idea> navigate;
        Life.Note revising, offeredNote;
        InputField targetField;
        bool tentative;
        System.Collections.Generic.IReadOnlyList<World.Idea> choices;
        JArray schemas;
        string firstUsage, previewStamp, sentStamp, offeredText, noteKind;
        LovePlusCompanionTools planner, sentPlan;
        World.Idea offered;
        Life.Note editing;
        InputField noteField;
        DateTime Now => clock?.Invoke() ?? DateTime.Now;
        string Today => Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool Private => options.Record && options.Share && options.Personal;

        internal void BindWorld(Func<DateTime> time, Func<bool, World> read, Action<World.Idea> go)
        {
            clock = time;
            snapshot = read;
            navigate = go;
        }

        // An answer to a personal or world-aware turn can quote those details.
        // A later, narrower grant must not silently replay the earlier exchange.
        string Stamp()
        {
            var t = Now;
            return string.Join("|", t.Date.Ticks, LovePlusLoverTelephoneRules.TimeBandForHour(t.Hour),
                t.Hour == 20 && t.Minute > 50, options.Url, options.Model, options.Effort, options.Record,
                options.Share, options.World, options.Personal, options.Tools, options.Online, history?.life.autonomy, options.Recall, options.Turns);
        }

        bool Fresh() => previewStamp == Stamp() && current();
        void Expire()
        {
            preview = schemas = null;
            planner = null;
            following = false;
            Conversation("游戏时间或授权已变化，请重新预览。");
        }

        World ReadWorld()
        {
            try { return snapshot?.Invoke(true) ?? new World { girl = girl, now = Now }; }
            catch (Exception) { return new World { girl = girl, now = Now }; }
        }

        LovePlusContextTrace previewTrace;

        void PreparePreview()
        {
            previewTrace = new LovePlusContextTrace();
            previewStamp = Stamp();
            following = false;
            schemas = null;
            firstUsage = null;
            var data = options.World || options.Share ? ReadWorld() : new World { girl = girl, now = Now };
            var expanded = options.World || Private;
            var share = options.Record && options.Share;
            var state = string.IsNullOrEmpty(context) ? data.Time + " " + data.mood : context;
            LovePlus.AI.LovePlusAiHeroineMemory room = null;
            if (share)
            {
                try { room = LovePlusAiRoomLink.ForPhone(options, journal, slot, girl, history); }
                catch (Exception) { /* The SMS journal can still be used independently. */ }
            }
            planner = new LovePlusCompanionTools(data, history, pending, message, options.World, Private, options.Turns, options.Recall, previewTrace, room);
            if (options.Tools && expanded && !localOnly) schemas = planner.Schema();
            preview = ChatApi.Compose(girl, state, message, history, share, options.World, Private, data.characterType, planner.Topic,
                options.Turns, options.BudgetK, options.Recall, planner.Context(schemas != null), schemas, data.now, previewTrace, room,
                structuredSms: planner.ReadImpressions);
            options.ProfileFor(slot + "/" + girl).ApplyPrompt(preview, previewTrace);
            if (!LovePlusCompanionContext.Fit(preview, schemas, options.BudgetK, ChatApi.DeepSeek(options.Url), previewTrace))
            { status.text = LovePlusCompanionContext.TooLarge; return; }
            ShowPreview();
        }

        void ShowPreview(int index = 0, bool reveal = false)
        {
            Begin(Page.Preview, following ? "确认查询结果" : "确认发送", following ? "确认并继续" : "发送给模型",
                following ? "已用 " + firstUsage + "。继续会再次请求并可能收费。" :
                Temporary ? "短信暂存，读档无法撤回已发送的信息。可能收费。" : "返回可修改。请求可能产生费用。");
            Row(options.Url + "\n" + options.Model, Accent);
            if (!reveal)
            {
                Row(message, Ink, 11, Tint);
                Row(LovePlusCompanionContext.Stats(preview, following ? null : schemas), Accent);
                Row("完整请求含角色设定和已授权的上下文，可能提前透露她的打算。", Muted);
                if (following) Row("这次还会发送查询结果。可展开核对后再决定是否继续。", Accent);
                else if (schemas != null) Row("本次允许模型请求查询，发送查询结果前会再次确认。", Accent);
                Link("展开本次外发详情（含剧透）", () => ShowPreview(0, true));
                return;
            }
            Link("收起外发详情", () => ShowPreview());
            if (following)
            {
                Row("这次会连同上次的对话一起发送。新增内容如下。", Muted);
                foreach (var part in preview.Where(p => (string)p["role"] == "tool"))
                    Row((string)part["content"], Ink, 11, Tint);
            }
            if (schemas != null && !following)
                Row("允许查询\n" + string.Join("\n", schemas.Select(t => (string)t["function"]["description"])), Muted);
            foreach (var trace in planner.Trace) Row(trace, Muted, 9);
            Row(LovePlusCompanionContext.Stats(preview, following ? null : schemas), Accent);
            PageLinks(index, preview.Count, 30, i => ShowPreview(i, true));
            foreach (var part in preview.Skip(index * 30).Take(30))
            {
                var role = (string)part["role"];
                if (role == "tool" || part["tool_calls"] != null)
                {
                    Row(part.ToString(Newtonsoft.Json.Formatting.None), Muted, 9);
                    continue;
                }
                Row(role == "system" ? "角色与上下文" : role == "user" ? "我" : person, Accent);
                Row((string)part["content"], Ink, 11, UnityEngine.Color.white);
            }
        }

        void ReviewTools(JObject calls, string usage)
        {
            if (following || schemas == null || !planner.TryFollowUp(preview, calls, out var next))
            {
                status.text = "工具调用无效或超出权限，未继续。返回可改用本机查询。";
                return;
            }
            if (!LovePlusCompanionContext.Fit(next, null, options.BudgetK, ChatApi.DeepSeek(options.Url), previewTrace))
            { status.text = LovePlusCompanionContext.TooLarge; return; }
            firstUsage = usage;
            following = true;
            preview = next;
            ShowPreview();
        }

        bool editingPromiseDraft;

        void ShowPromiseDraft()
        {
            var value = sentPlan?.PromiseDraft;
            if (!Private || string.IsNullOrEmpty(value) || sentStamp != Stamp()) return;
            Row("想和你记下这件事\n" + value, Ink, 11, Tint);
            Link("确认口头约定", () =>
            {
                if (!current() || !Private || sentStamp != Stamp()) return;
                EditNote(Life.Promise, value, target: sentPlan.PromiseDay);
                editingPromiseDraft = true;
                status.text = "可修改。点「记住」才存入记事本，不改变正式预约。";
            });
        }

        void ConversationLinks()
        {
            if (PhoneNotice != null) Row(PhoneNotice, Accent, 11, Tint);
            if (options.Record && options.Greet && history.life.greetingDay == Today)
                Row(person + " · 今日来信\n" + LatestGreeting, Accent, 11, Tint);
            if (offered != null && sentStamp == Stamp() && navigate != null)
                Link("商量一下 · " + offered.label, Invitation);
            ShowPromiseDraft();
            if (options.Record)
            {
                Link("我们的约定与笔记", Notebook);
                Link("查看共同经历", Memories);
            }
            if (sentPlan != null && sentPlan.Trace.Count > 0)
                Link("上次查询记录", () =>
                {
                    Begin(Page.Sources, "查询记录", null);
                    foreach (var item in sentPlan.Trace) Row(item, Ink, 10, Tint);
                });
            if (options.Tools && (options.World || Private))
                Link(localOnly ? "本次用本机查询 · 点此恢复工具" : "工具不兼容？改用本机查询", () =>
                {
                    localOnly = !localOnly;
                    Conversation();
                });
        }

        bool StoreLife()
        {
            if (!current() || !options.Record || !history.life.Valid()) return false;
            if (Temporary) pending.StageLife(history.life);
            else
            {
                try { journal.SaveLife(slot, girl, key, history.life); }
                catch (Exception) { storageError = true; pending.StageLife(history.life); return false; }
            }
            return true;
        }

        void MarkGreetingRead()
        {
            if (!options.Record || !options.Greet || !history.life.HasUnread(Today)) return;
            history.life.unread = false;
            StoreLife();
        }

        bool MindEnabled => history.life.autonomy && Private && options.World;
        string LatestGreeting => history.life.greeting.Length > 0 ? history.life.greeting :
            history.life.letters.LastOrDefault()?.text;

        Action mindChanged;

        // Debug settings must not start a conversation or mark any letters read.
        internal void MindSettings(string name, Func<bool> current, Journal journal, string slot, int girl,
            string key, Journal.Pending pending, Action changed)
        {
            mindChanged = changed;
            BindHistory(name, current, journal, slot, girl, key, pending, false);
            MindPage();
        }

        void ChangeMind(bool reset)
        {
            if (!current() || !options.Record || storageError) return;
            if (reset) history.life.ResetMind(Now);
            else history.life.autonomy = !history.life.autonomy;
            if (!history.life.autonomy && history.life.greeting.Length == 0) history.life.unread = false;
            history.life.invitation = null;
            var ok = StoreLife();
            mindChanged?.Invoke();
            MindPage();
            if (!ok) status.text = "未写入磁盘，请检查存储空间。";
        }

        string MindStatus()
        {
            if (!history.life.autonomy) return "已关闭。已有记录保留，暂停推算私人计划。";
            if (!Private || !options.World)
            {
                var missing = new System.Collections.Generic.List<string>();
                if (!options.Share) missing.Add("发送角色状态与经历");
                if (!options.Personal) missing.Add("分享日程与记事本");
                if (!options.World) missing.Add("分享游戏世界");
                return "已开，尚未生效。请在主页「选项 → AI 陪伴」开启「" + string.Join("」「", missing) + "」。";
            }
            return options.Greet ? "已生效，允许主动来信。" : "已生效，聊天时参考。主动来信已关。";
        }

        void MindPage()
        {
            fromDiagnostics = false;
            Begin(Page.Mind, "相处习惯", null, "仅对当前存档里的" + person + "生效。开关立即生效。");
            if (storageError) { status.text = "本地记录读写失败，请检查存储空间。"; return; }
            Switch("私人计划与相处习惯", history.life.autonomy, () => ChangeMind(false));
            Row(MindStatus(), MindEnabled ? Accent : Muted, 11, Tint);
            if (DebugVisible)
            {
                Link("查看相处数据", PrivateDetails);
                Link("记忆管理", () => MemoryDebug(0));
                Link("开发者诊断", Diagnostics);
            }
            Row("开启后，她会参考已授权的对话、物品和收礼记录。聊天时，相关资料、情绪和想法可随消息发给你选的模型。查找旧对话时，私人计划可参考近 512 轮获准对话。", Ink);
            Row("普通约会会参考穿搭心愿。礼物只记想法，邀约由你确认。主动短信由本机生成。另开「自主思考」后，她在自宅空闲时可联网整理想法。", Muted);
            if (!history.life.autonomy && history.life.self == null && history.life.letters.Count == 0 && history.turns.Count == 0) return;
            if (options.Turns == 0) Row("历史轮数为零，暂停从聊天推算心愿和习惯。", Muted);
            Link("重置私人计划与相处习惯", () =>
            {
                Begin(Page.ResetMind, "重置相处习惯", "确认重置");
                Row("将清除她在这里记下的心愿、私人想法、待办、主动来信和习惯，之后从新短信重新积累。旧短信仍在近期聊天中，想彻底移除某轮请到聊天记录删除。", Rose);
                Row("不会删除手写笔记、游戏经历、礼物或正式约会。", Ink);
            });
        }

        void ReflectionDetails(World world, LovePlusCompanionMind mind)
        {
            if (!DebugVisible || !options.CanReflect(history)) return;
            var state = history.life.self;
            Row("自主思考 · 仅供调试", Accent);
            if (state == null || state.last == 0)
            {
                Row("暂无记录。联网后在实时自宅停留，等她有空且有新经历，或午后有空时再看。", Muted);
                return;
            }
            if (state.last > world.now.Ticks)
            {
                Row("游戏时间早于上次思考，暂停使用。", Muted);
                return;
            }
            Row("最近一次 · " + new DateTime(state.last).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                "　版本 " + state.revision + "　可用 " + mind.inner.Count + " 项", Muted, 10);
            foreach (var item in mind.inner.OrderByDescending(i => i.changed))
            {
                string stage = item.StateAt(world.now) switch { "open" => "可谈起", "hold" => "留在心里", _ => "暂时放下" };
                string kind = item.kind == "wish" ? "心愿" : item.kind == "view" ? "自我理解" : "感受";
                string need = item.need switch {
                    "choice" => "自主", "closeness" => "亲近", "growth" => "成长", "curiosity" => "好奇",
                    "rest" => "休息", "security" => "安心", _ => "表达"
                };
                string invitation = item.meal != null ?
                    (LovePlusDateMeal.RecentlyProposed(history.events, item.meal, world.now, history.life.resetAt)
                        ? " · 近期提过，不再催" : " · 约会时想吃" + item.meal) :
                    item.invited > 0 ? " · 已提议" : item.spot < 0 ? "" :
                    LovePlusCompanionSelf.Destination(world, item.spot) != null ? " · 可商量" : " · 目前不能约";
                if (item.opener != null) invitation = mind.AlreadySpoken(item.id)
                    ? " · 已经当面说过" : " · 想当面说「" + item.opener + "」";
                if (item.nextSpot is int spot)
                {
                    var place = world.places.FirstOrDefault(p => p.spot == spot && LovePlusDateStops.CanWishFor(p));
                    invitation = place == null ? " · 下一站暂不可选" :
                        LovePlusDateStops.RecentlyProposed(history.events, place.name, world.now, history.life.resetAt)
                            ? " · 近期提过，不再催" : " · 下一站想去" + place.name;
                }
                Row(kind + " · " + stage + invitation + "\n" + item.meaning + "\n" + need + " · " + item.motive +
                    "\n更新于 " + new DateTime(item.changed).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) +
                    "　依据 " + item.sources.Length + " 条", Ink, 11, Tint);
            }
        }

        void PrivateDetails()
        {
            if (!DebugVisible || !options.Record || !current() || storageError) return;
            Begin(Page.PrivateDetails, person + " · 相处数据", null, "仅供调试，退出本页后重新隐藏。");
            Row(MindStatus(), MindEnabled ? Accent : Muted, 11, Tint);
            var data = ReadWorld();
            if (MindEnabled)
            {
                var mind = new LovePlusCompanionMind(data, history, options.Turns, options.Recall,
                    LovePlusAiRoomLink.ForPhone(options, journal, slot, girl, history));
                ReflectionDetails(data, mind);
                Row("主动联系偏好 · " + (mind.Preferences ?? "暂无指定时段"), Accent);
                if (mind.habit != null) Row(mind.habit, Ink);
                Row("本次参考 " + mind.turns.Count + " 轮对话", Muted, 10);
                if (mind.turns.Count == 0)
                    Row(options.Turns == 0 ? "历史轮数已设为零。" : "只统计重置后允许分享日程与游戏世界、且收到回复的对话。", Muted, 10);
                Row("悄悄记下的事", Accent);
                if (mind.thoughts.Count == 0) Row("暂时还没有想好的事。", Muted);
                foreach (var thought in mind.thoughts) Row(thought, Ink, 11, Tint);
                Row("此刻 · " + mind.mood + (mind.lastCause == null ? "" : "\n最近的缘由 · " + mind.lastCause), Ink, 11, Tint);
                Row("情绪估计值 · 仅用于陪伴，不改变游戏好感度", Muted, 10);
                Row($"开心 {mind.joy:F2}　精力 {mind.energy:F2}　安心 {mind.confidence:F2}\n" +
                    $"担心他 {mind.concern:F2}　牵挂亲友 {mind.familyConcern:F2}\n害羞 {mind.shy:F2}　期待 {mind.anticipation:F2}　想念 {mind.missing:F2}", Ink, 10, Tint);
                if (!string.IsNullOrEmpty(mind.topic)) Row("最近聊到 · " + mind.topic, Accent);
                if (history.life.reason != null) Row("最近主动联系 · " + history.life.reason, Muted);
                foreach (var letter in history.life.letters.AsEnumerable().Reverse())
                    Row(letter.at.Substring(0, 16) + "\n" + letter.text, Ink, 11, Tint);
                if (options.Recall && options.Turns >= 3 && mind.turns.Count > 0)
                {
                    Row("聊天回顾 · 最近五天有记录的日子", Accent);
                    foreach (var story in LovePlusCompanionMemory.Digest(mind.turns)) Row(story, Ink, 11, Tint);
                }
            }
            Row("角色与近况", Accent);
            Row(LovePlusCompanionPersona.Voice(girl), Accent, 11, Tint);
            var style = LovePlusCompanionPersona.Style(girl, data.characterType);
            if (style != null) Row("目前性格 · " + style, Ink);
            if (!string.IsNullOrEmpty(data.mood)) Row(data.mood, Ink);
            if (history.life.reading.Count > 0)
            {
                Row("她读过的 TOWANO.NET", Accent, 12);
                foreach (var item in history.life.reading.AsEnumerable().Reverse()) Row(item, Ink, 10, Tint);
            }
            if (!MindEnabled) return;
            if (!string.IsNullOrEmpty(data.outfit)) Row("她的造型记录\n" + data.outfit, Ink);
            if (data.gifts.Count > 0) Row("最近收到的礼物\n" + string.Join("\n", data.gifts.Take(6)), Ink);
            if (data.belongings.Count > 0) Row("她拥有的物品\n" + string.Join("、", data.belongings.Values.Take(18)), Ink);
        }

        void Notebook()
        {
            Begin(Page.Notebook, "我们的约定", "＋ 新建", Temporary ? "临时记录会随游戏保存，读档会丢弃未保存的内容。" :
                "正式约会需要在电话里确认。修改笔记不会取消预约。");
            var data = ReadWorld();
            if (!string.IsNullOrEmpty(data.booking)) NoteCard("电话预约", data.booking, true);
            if (!options.Online && options.Greet && history.life.greetingDay == Today)
                NoteCard("今日来信", LatestGreeting, false);
            var plans = data.PlansFor(history.life, history.events).ToList();
            if (plans.Count > 0) Row("见面计划", Accent, 12);
            foreach (var plan in plans)
            {
                var title = plan.note.target + "   ·   " + plan.status;
                NoteCard(title, plan.Details, false);
                if (Private && options.World && navigate != null && plan.choices.Count > 0)
                    Link("商量一下 · " + plan.choices[0].label, () => ChoosePlan(plan));
                NoteActions(plan.note);
            }
            if (plans.Count > 0 && (!Private || !options.World))
                Row("想核对游戏日程，请在主页「选项 → AI 陪伴」开启角色经历、日程与记事本和游戏世界分享。", Muted);
            var notes = history.life.notes.AsEnumerable().Reverse().Where(n => !n.Dated).ToList();
            if (notes.Count > 0) Row("随手记", Accent, 12);
            foreach (var n in notes)
            {
                NoteCard(n.date + "   ·   " + n.kind + (n.done ? "   已完成" : n.tentative ? "   商量中" : ""), n.text, false);
                NoteActions(n);
            }
            if (plans.Count == 0 && notes.Count == 0)
                NoteCard("一起想做的事", "点「新建」写个计划。\n也可以从聊天记录里选一轮记成约定。", false);
        }

        void NoteCard(string title, string text, bool booked)
        {
            var card = Round(body, "Note", 0, y, Inner, 50, booked ? Tint : UnityEngine.Color.white, 10);
            var heading = Box(card, "Title", 10, 6, Inner - 20, 17, UnityEngine.Color.clear);
            var caption = Label(heading, title, 10, Accent, UnityEngine.TextAnchor.MiddleLeft);
            var titleHeight = UnityEngine.Mathf.Max(17, UnityEngine.Mathf.Ceil(caption.preferredHeight));
            heading.sizeDelta = new UnityEngine.Vector2(Inner - 20, titleHeight);
            var content = Box(card, "Content", 10, 8 + titleHeight, Inner - 20, 20, UnityEngine.Color.clear);
            var message = Label(content, text, 11, Ink, UnityEngine.TextAnchor.MiddleLeft);
            var height = UnityEngine.Mathf.Max(17, UnityEngine.Mathf.Ceil(message.preferredHeight));
            content.sizeDelta = new UnityEngine.Vector2(Inner - 20, height);
            card.sizeDelta = new UnityEngine.Vector2(Inner, height + titleHeight + 17);
            y += height + titleHeight + 21;
            body.sizeDelta = new UnityEngine.Vector2(Inner, y);
        }

        void AddNote()
        {
            Begin(Page.AddNote, "新建", null, "只在本机记下，是否分享给她由主页「选项 → AI 陪伴」决定。");
            void Choice(string kind, string description)
            {
                Link("记一条" + kind, () => EditNote(kind, "", discussing: kind == Life.Promise));
                Row(description, Muted);
            }
            Choice(Life.Promise, "一起想做的事，可以填日期，也可以先留着商量。");
            Choice(Life.Preference, "喜欢或不喜欢什么，比如「我更喜欢无糖咖啡」。");
            Choice(Life.Memory, "想留住的一段经历，或某天聊过的一句话。");
            Choice(Life.Game, "一起玩过的游戏和有趣的瞬间。");
            if (history.turns.Count > 0)
                Link("用我上次发的短信写一条记忆", () => EditNote(Life.Memory, history.turns.Last().sent));
        }

        void NoteActions(Life.Note n)
        {
            bool promise = n.kind == Life.Promise;
            int count = !promise ? 1 : n.done ? 2 : 3;
            float width = (Inner - (count - 1) * 4) / count;
            float x = 0;
            void ActionButton(string name, string caption, Action onClick)
            {
                Label(Round(body, name, x, y, width, 28, Tint, 9, onClick),
                    caption, 10, Accent, UnityEngine.TextAnchor.MiddleCenter);
                x += width + 4;
            }
            if (promise && !n.done)
                ActionButton("修改约定或日期", "修改", () => EditNote(n.kind, n.text, n));
            if (promise) ActionButton("完成状态", n.done ? "改回未完成" : "标为完成", () =>
            {
                n.done = !n.done;
                var ok = StoreLife();
                Notebook();
                if (!ok) status.text = "未写入磁盘，请检查存储空间。";
            });
            ActionButton("忘记这条笔记", "删除", () =>
            {
                editing = n;
                Begin(Page.RemoveNote, "忘记笔记", "确认忘记");
                Row(n.Display, Ink);
                Row("会同时删除本档旧副本里的这条笔记。已发短信仍会保留。", Rose);
            });
            y += 40;
            body.sizeDelta = new UnityEngine.Vector2(Inner, y);
        }

        void EditNote(string kind, string value, Life.Note original = null, string target = null, bool discussing = false)
        {
            revising = original;
            tentative = original?.tentative ?? discussing;
            targetField = null;
            editingPromiseDraft = false;
            noteKind = kind;
            Begin(Page.EditNote, "记一条" + kind, "记住", "最多 120 字。请写清楚是谁的喜好或约定。");
            noteField = SettingField(kind, kind == Life.Promise ? "比如 15:00 一起去电影院" : "比如 我不喜欢人多的地方", "");
            noteField.characterLimit = 120;
            noteField.lineType = UnityEngine.UI.InputField.LineType.MultiLineNewline;
            noteField.GetComponent<UnityEngine.RectTransform>().sizeDelta = new UnityEngine.Vector2(Inner, 112);
            y += 81;
            noteField.text = string.Join(" ", value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (kind == Life.Promise)
            {
                var day = original != null ? original.target : target ?? World.SuggestedDay(value, Now.Date);
                targetField = SettingField("见面日期 · 留空只记一件事", "年-月-日，如 " + Today, day ?? "");
                targetField.characterLimit = 10;
                LovePlusSettingRow[] modes = null;
                modes = LovePlusSettingRow.Group(SettingLine("Promise"), font, "约定进展",
                    new[] { "还在商量", "说好了" }, 0, 0, Inner, tentative ? 0 : 1, index =>
                    {
                        tentative = index == 0;
                        LovePlusSettingRow.Select(modes, index);
                    });
                Row("选「说好了」并填好日期，就会标在日历和当天日程上。用餐约定也会在「去吃点东西」旁提醒。正式预约仍需电话确认。", Muted);
            }
            Row(Private ? "发送时可能附上这条记录，可在诊断里核对。" : "目前只在本机保留。", Muted);
        }

        void SaveNote()
        {
            if (!current()) return;
            var target = targetField == null ? "" : targetField.text.Trim();
            if (target.Length > 0 && !Life.Note.ParseDay(target, out _))
            { status.text = "请填写有效日期，如 " + Today; return; }
            if (!history.life.Remember(noteKind, noteField.text.Replace('\n', ' '), Today,
                target.Length == 0 ? null : target, tentative, revising))
            { status.text = "请检查是否为空、重复或已满 32 条。"; return; }
            var ok = StoreLife();
            if (editingPromiseDraft)
            {
                editingPromiseDraft = false;
                if (phone != null && phone.Suggestion == sentPlan) phone.Suggestion = null;
                sentPlan = null;
                if (phone != null) Talk(); else Conversation();
            }
            else Notebook();
            if (!ok) status.text = "未写入磁盘，请检查存储空间。";
        }

        void RemoveNote()
        {
            if (!current()) return;
            try
            {
                if (key != null) journal.ForgetNote(slot, girl, key, editing);
                LovePlusDateReview.ForgetWish(history.life, editing);
                history.life.notes.Remove(editing);
                editing = null;
                Notebook();
            }
            catch (Exception) { status.text = "删除失败，请检查存储权限。"; }
        }

        void ChoosePlan(World.Plan plan)
        {
            offeredNote = plan.note;
            choices = plan.choices;
            offered = choices[0];
            sentStamp = Stamp();
            Invitation();
        }

        void Invitation()
        {
            Begin(Page.Invitation, "一起商量", "去游戏里确认");
            Row(offered.label, Accent, 13, Tint);
            if (offeredNote != null)
            {
                Row("我们的约定 · " + offeredNote.text, Ink);
                var data = ReadWorld();
                var place = data.places.FirstOrDefault(p => p.spot == offered.spot);
                if (place != null)
                {
                    var food = data.places.Where(p => p.meal && p.area == place.area).Select(p => p.name);
                    if (food.Any()) Row("当地用餐候选 · " + string.Join("、", food) + "。见面后才知道能不能去。", Muted);
                }
            }
            Row(offered.route == "game" ? "将打开原来的小游戏列表。能否一起玩取决于游戏本身。" :
                "将进入游戏电话流程，可能消耗行动点。请在电话里确认日期、地点和时间，以实际预约结果为准。", Ink, 11);
            if (choices.Count > 1)
                Link("换一个", () =>
                {
                    var index = choices.ToList().IndexOf(offered);
                    offered = choices[(index + 1) % choices.Count];
                    Invitation();
                });
            Link("暂时不去", () =>
            {
                offered = null;
                if (offeredNote != null) { offeredNote = null; Notebook(); }
                else if (phone != null) { phone.Suggestion = null; Talk(); }
                else Conversation();
            });
        }

        bool OfferStillValid()
        {
            var data = ReadWorld();
            if (offeredNote == null) return data.Ideas(offeredText).Any(offered.Same);
            return data.PlansFor(history.life, history.events).Any(p => p.note == offeredNote && p.choices.Any(offered.Same));
        }

        void ConfirmInvitation()
        {
            if (offered == null || navigate == null || !current() || sentStamp != Stamp() ||
                !Private || !options.World || !OfferStillValid())
            {
                offered = null;
                if (phone != null) { phone.Suggestion = null; PhoneNotice = "日程或条件已变，建议已失效。"; Talk(); }
                else Conversation("日程或条件已变，建议已失效。");
                return;
            }
            var selected = offered;
            if (phone != null) phone.Suggestion = null;
            var go = navigate;
            offered = null;
            close = null;
            Close();
            go(selected);
        }
    }
}
