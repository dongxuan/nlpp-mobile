using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private readonly struct AiWardrobePlan
        {
            public readonly bool ChangeOutfit;
            public readonly uint? TargetClothSelector;
            public readonly string TargetClothLabel;
            public readonly bool ChangeHair;
            public readonly (int family, int style)? TargetHair;
            public readonly string TargetHairLabel;
            public readonly bool ChangeHairColor;
            public readonly byte? TargetHairColorKind;
            public readonly string TargetHairColorLabel;

            public bool HasChanges => ChangeOutfit || ChangeHair || ChangeHairColor;

            public AiWardrobePlan(bool changeOutfit, uint? clothSelector, string clothLabel,
                bool changeHair, (int family, int style)? hair, string hairLabel,
                bool changeHairColor, byte? colorKind, string colorLabel)
            {
                ChangeOutfit = changeOutfit; TargetClothSelector = clothSelector; TargetClothLabel = clothLabel;
                ChangeHair = changeHair; TargetHair = hair; TargetHairLabel = hairLabel;
                ChangeHairColor = changeHairColor; TargetHairColorKind = colorKind; TargetHairColorLabel = colorLabel;
            }
        }

        private LovePlusAiDiagnostics aiDiagnostics;
        private readonly LovePlusAiMoodState aiMood = new LovePlusAiMoodState();
        private uint? aiFace;
        private float aiFaceStrength = 0.50f, aiFaceBlendMs = 420f;
        private bool aiFaceInAfterglow;
        private string aiExpression = "neutral", aiMotion = "idle";
        private LovePlusCommittedFashionState aiOriginalOutfit;
        private LovePlusFashionAppearanceState aiOriginalAppearance;
        private uint? aiClothOverride;
        private (int family, int style)? aiHairOverride;
        private byte? aiHairColorOverride;
        private LovePlusAiPerformanceCatalog aiPerformance;
        private LovePlusAiWardrobeCatalog aiWardrobe;
        private float aiMotionDuration;
        private double aiMotionExpires, aiFaceExpires;
        private double aiNextAmbientAt, aiGazeResetAt;
        private int aiAmbientSeed;

        private void ResetAiPerformanceState()
        {
            aiMood.Reset();
            aiFace = null;
            aiFaceStrength = 0.50f;
            aiFaceBlendMs = 420f;
            aiFaceInAfterglow = false;
            aiExpression = "neutral";
            aiMotion = "idle";
            aiMotionDuration = 0;
            aiMotionExpires = 0;
            aiFaceExpires = 0;
            aiNextAmbientAt = 0;
            aiGazeResetAt = 0;
        }

        private string AiExpressionName(string value) =>
            LovePlusAiPerformanceCatalog.TryFace(value, out var selector)
                ? aiPerformance?.Face(aiGirl, selector).label ?? "普通" : "普通";

        private string AiMotionName(string value) => value == "idle" ? "会话待机" : value == "stand" ? "站立待机" :
            LovePlusAiPerformanceCatalog.TryMotion(value, out var selector)
                ? aiPerformance?.Motion(aiGirl, selector).label ?? "动作" : "会话待机";

        private string CurrentAiOutfitLabel()
        {
            if (aiClothOverride.HasValue)
                return aiWardrobe?.FindOutfit(aiGirl, aiClothOverride.Value)?.label ?? ("衣服 0x" + aiClothOverride.Value.ToString("x"));
            if (aiRoutineClothSelector.HasValue)
            {
                var routineEntry = aiWardrobe?.FindOutfit(aiGirl, aiRoutineClothSelector.Value);
                if (routineEntry != null) return "作息（" + routineEntry.label + "）";
            }
            var initialSel = aiOriginalOutfit?.Resolution?.Selector;
            if (initialSel.HasValue)
            {
                var entry = aiWardrobe?.FindOutfit(aiGirl, initialSel.Value);
                if (entry != null) return "初始（" + entry.label + "）";
            }
            return "进入房间时的搭配";
        }

        private string CurrentAiHairLabel()
        {
            if (aiHairOverride.HasValue)
            {
                var (family, style) = aiHairOverride.Value;
                return aiWardrobe?.FindHairstyle(aiGirl, family, style)?.label ?? ("发型 " + family + "-" + style);
            }
            var initialHairSel = (aiOriginalAppearance?.HairResolution ?? aiOriginalOutfit?.HairResolution)?.Selector;
            if (initialHairSel.HasValue)
            {
                var entry = aiWardrobe?.FindHairstyleBySelector(aiGirl, initialHairSel.Value);
                if (entry != null) return "初始（" + entry.label + "）";
            }
            var defaultFamily = LovePlusLoverClothingSelection.DefaultHair((uint)aiGirl);
            var fallback = aiWardrobe?.FindHairstyle(aiGirl, defaultFamily, 0);
            return fallback != null ? "初始（" + fallback.label + "）" : "角色默认发型";
        }

        private string CurrentAiHairColorLabel()
        {
            if (aiHairColorOverride.HasValue)
                return aiWardrobe?.FindHairColor(aiHairColorOverride.Value)?.label ?? "自定义发色";
            var initialKind = aiOriginalAppearance?.ColorKind ?? 0;
            return aiWardrobe?.FindHairColor(initialKind)?.label ?? "自然原色";
        }

        private void ShowAiConfiguration()
        {
            if (aiPanel == null) return;
            var routineTag = aiRoutine != null ? aiRoutine.ActivityTitle : "日常";
            var options = new List<(string, Action)> {
                ("切换女友", ShowAiGirls),
                ("切换表情 · " + AiExpressionName(aiExpression), ShowAiFaces),
                ("切换动作 · " + AiMotionName(aiMotion), ShowAiMotions),
                ("切换衣服 · " + ShortMenuValue(CurrentAiOutfitLabel(), 9), ShowAiClothes),
                ("发型与发色 · " + ShortMenuValue(CurrentAiHairLabel(), 8), ShowAiHairMenu),
                ("日志信息（心情：" + aiMood.DisplayName + "）", () => aiPanel.ShowLog(() => aiDiagnostics?.Text ?? "暂无日志", ShowAiConfiguration)),
                ("作息与沉浸 · " + ShortMenuValue(routineTag, 7), ShowAiRoutineAndMemoryMenu),
                ("切换地点 · " + ShortMenuValue(CurrentAiSceneSpot.Title, 7), ShowAiScenesMenu),
                ("语音服务设置 · " + AiTtsMenuBadge, OpenAiTtsSettingsFromMenu)
            };
            aiPanel.ShowOptions("AI 配置", options);
        }

        private void ShowAiRoutineAndMemoryMenu()
        {
            if (!CanConfigureAi()) return;
            var mem = aiMemory?.ForGirl(aiGirl);
            var noteCount = mem?.notes?.Count ?? 0;
            var visitCount = mem?.visit_count ?? 1;
            var options = new List<(string, Action)>
            {
                ("切换时段情境 · " + LovePlusAiDailyRoutine.PresetShortName(aiTimePreset), ShowAiTimePresets),
                ("查看作息与女友记忆（" + noteCount + " 条 · 来访 " + visitCount + " 次）", () =>
                    aiPanel.ShowLog(FormatAiRoutineAndMemorySummary, ShowAiRoutineAndMemoryMenu)),
                ("专注陪伴与桌面时钟" + (aiFocusEndsAt > 0 ? " · " + CurrentAiTopScheduleBadge : ""), ShowAiFocusMenu),
                ("背景音乐 · " + (aiBgmEnabled ? "开启（语音自动压低）" : "已关闭"), () =>
                {
                    if (!CanConfigureAi()) return;
                    aiBgmEnabled = !aiBgmEnabled;
                    StartOrRefreshAiRoomBgm();
                    ShowAiRoutineAndMemoryMenu();
                }),
                ("陀螺仪微视角 · " + (aiGyroEnabled ? "开启" : "已关闭"), () =>
                {
                    if (!CanConfigureAi()) return;
                    aiGyroEnabled = !aiGyroEnabled;
                    if (aiGyroEnabled) StartAiGyroParallax(); else StopAiGyroParallax();
                    ShowAiRoutineAndMemoryMenu();
                }),
                ("镜头距离 · " + (aiWiderMidShot ? "适中半身（推荐）" : "标准近景"), () =>
                {
                    if (!CanConfigureAi()) return;
                    aiWiderMidShot = !aiWiderMidShot;
                    cameraPresentation.SetCamera(ResolveAiUpperBodyCameraSelector());
                    aiPanel.Append("系统", "（镜头距离已切换为：" + (aiWiderMidShot ? "适中半身" : "标准近景") + "）");
                }),
                ("按当前时段重新搭配作息服装", () =>
                {
                    if (!CanConfigureAi()) return;
                    _ = ChangeAiClothAsync(null);
                }),
                ("清空当前通信记录、记忆与发型偏好", () =>
                    aiPanel.ShowOptions("清空这位女友的通信数据？", new (string, Action)[]
                    {
                        ("取消，保留记录", ShowAiRoutineAndMemoryMenu),
                        ("确认清空，无法恢复", ClearAiRoom)
                    }, ShowAiRoutineAndMemoryMenu))
            };
            aiPanel.ShowOptions("L+ 作息与沉浸设置", options, ShowAiConfiguration);
        }

        private void ClearAiRoom()
        {
            if (!CanConfigureAi()) return;
            aiMemory.ClearGirl(aiGirl);
            if (aiMemory.SaveFailed) { aiPanel.SetStatus("清空失败，请检查本机存储。"); return; }
            aiConversation?.ClearHistory();
            aiPanel.ResetConversation("已清空通信记录。");
            aiDiagnostics?.Add("清空女友记忆", new { girl = aiGirl });
            if (aiHairOverride.HasValue || aiHairColorOverride.HasValue)
            {
                var resetHair = new AiWardrobePlan(false, null, null, true, null, "初始发型", true, null, "初始发色");
                _ = ApplyManualAiWardrobePlanAsync(resetHair);
            }
            aiPanel.Append("系统", "（已清空 " + LovePlusAiContext.Names[aiGirl] + " 的通信记录、记忆与发型偏好）");
        }

        private void ShowAiTimePresets()
        {
            if (!CanConfigureAi()) return;
            var choices = new List<(string, Action)>();
            foreach (var item in LovePlusAiDailyRoutine.Presets)
            {
                var preset = item.Preset;
                var current = aiTimePreset == preset;
                choices.Add((item.Title + (current ? " · 当前" : ""), () =>
                {
                    if (!CanConfigureAi() || aiTimePreset == preset) return;
                    CancelAiTurn();
                    aiTimePreset = preset;
                    _ = PrepareAiGirlAsync(++aiGeneration, countVisit: false);
                }));
            }
            aiPanel.ShowOptions("切换房间时间与 L+ 作息", choices, ShowAiRoutineAndMemoryMenu);
        }

        private string FormatAiRoutineAndMemorySummary()
        {
            var sb = new System.Text.StringBuilder();
            var girlName = LovePlusAiContext.Names[aiGirl];
            sb.Append("【").Append(girlName).Append(" · 当前 L+ 作息】\n");
            if (aiRoutine != null)
            {
                sb.Append("地点：").Append(CurrentAiSceneSpot.Title).Append('\n');
                sb.Append("时间：").Append(aiRoutine.EffectiveClock.ToString("yyyy-MM-dd HH:mm"))
                  .Append("（").Append(LovePlusAiDailyRoutine.PresetShortName(aiRoutine.Preset)).Append(" · ")
                  .Append(aiRoutine.DayKindLabel).Append(" · ").Append(aiRoutine.WeatherLabel).Append("）\n");
                sb.Append("日程状态：").Append(aiRoutine.ActivityTitle).Append('\n');
                sb.Append("情境说明：").Append(aiRoutine.ActivityNarrative).Append('\n');
                sb.Append("当前穿搭：").Append(CurrentAiOutfitLabel()).Append(" / ").Append(CurrentAiHairLabel()).Append("\n\n");
            }

            var mem = aiMemory?.ForGirl(aiGirl);
            sb.Append("【跨会话持久记忆（独立存储，不改动游戏存档）】\n");
            sb.Append("累计来访：").Append(mem?.visit_count ?? 1).Append(" 次\n");
            sb.Append("记住的发型偏好：").Append(aiHairOverride.HasValue ? CurrentAiHairLabel() : "跟随角色默认").Append('\n');
            if (mem?.notes != null && mem.notes.Count > 0)
            {
                sb.Append("\n她记住的要点：\n");
                for (var i = 0; i < mem.notes.Count; i++)
                    sb.Append(i + 1).Append(". ").Append(mem.notes[i]).Append('\n');
            }
            else
            {
                sb.Append("\n她记住的要点：暂无（在对话中告诉她你的喜好、宠物、昵称或约定后会自动记住）\n");
            }

            if (mem?.recent_topics != null && mem.recent_topics.Count > 0)
            {
                sb.Append("\n最近聊过的话题：\n");
                foreach (var topic in mem.recent_topics)
                    sb.Append("· ").Append(topic).Append('\n');
            }
            sb.Append("\n【互动与语音提示】\n· 轻点或轻抚头顶头发、脸颊、肩膀或手部会触发不同亲密反应，连续轻抚或连续戳脸还会触发递进反应。\n· 按住左下角【语音】说话松开发送，或对着麦克风轻轻吹一口气还原 3DS 吹气害羞反应。\n· 点击左上角【沉浸】可隐藏全部界面静静陪伴，轻触空白背景即可恢复。");
            return sb.ToString();
        }

        private static string ShortMenuValue(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= maxChars ? text : text.Substring(0, maxChars - 1) + "…";
        }

        private bool CanConfigureAi()
        {
            if (aiReady && aiPanel != null && !aiPanel.Busy) return true;
            aiPanel?.SetStatus("请先等待准备完成或停止当前回复"); return false;
        }

        private void ShowAiGirls()
        {
            if (!CanConfigureAi()) return;
            var choices = new List<(string, Action)>();
            for (var i = 0; i < 3; i++)
            {
                var girl = i;
                choices.Add((new[] { "爱花", "凛子", "宁宁" }[girl] + (girl == aiGirl ? " · 当前" : ""), () => {
                    if (girl == aiGirl || !CanConfigureAi()) return;
                    CancelAiTurn(); aiGirl = girl; _ = PrepareAiGirlAsync(++aiGeneration);
                }));
            }
            aiPanel.ShowOptions("切换女友 · 开始新对话", choices, ShowAiConfiguration);
        }

        private void ShowAiFaces() => ShowAiPerformanceChoices(true);
        private void ShowAiMotions() => ShowAiPerformanceChoices(false);

        private void ShowAiPerformanceChoices(bool face)
        {
            if (!CanConfigureAi()) return;
            var count = face ? LovePlusAiPerformanceCatalog.FaceCount : LovePlusAiPerformanceCatalog.MotionCount;
            var first = face ? new uint[] { 0, 1, 10 } : new[] { LovePlusAiPerformanceCatalog.Idle, LovePlusAiPerformanceCatalog.Stand };
            var order = first.Concat(Enumerable.Range(0, count).Select(index => (uint)index)).Distinct().ToArray();
            IReadOnlyList<(string label, Action select)> Search(string query)
            {
                var results = new List<(string, Action)>();
                foreach (var selector in order)
                {
                    var choice = face ? aiPerformance.Face(aiGirl, selector) : aiPerformance.Motion(aiGirl, selector);
                    var id = face ? LovePlusAiPerformanceCatalog.FaceId(selector) : LovePlusAiPerformanceCatalog.MotionId(selector);
                    var label = face ? choice.label :
                        selector == LovePlusAiPerformanceCatalog.Idle ? "会话待机" :
                        selector == LovePlusAiPerformanceCatalog.Stand ? "站立待机" : choice.label;
                    if (query.Length > 0 && !choice.Matches(query) && !label.Contains(query) &&
                        !id.EndsWith("_" + query.PadLeft(face ? 3 : 4, '0'), StringComparison.Ordinal) && id != query)
                        continue;
                    var heading = selector.ToString(face ? "D2" : "D4") + " · " + label;
                    results.Add((heading, () =>
                    {
                        if (!CanConfigureAi()) return;
                        var token = face ? id : selector == LovePlusAiPerformanceCatalog.Idle ? "idle" :
                            selector == LovePlusAiPerformanceCatalog.Stand ? "stand" : id;
                        if (face ? SetAiExpression(token, "手动配置", 3, 0.95f, 380f) : PlayAiMotion(token, true, 480u))
                            aiPanel.Append("系统", "（" + heading + "）");
                        else aiPanel.SetStatus("当前外观缺少这项表现资源");
                    }));
                }
                return results;
            }
            aiPanel.ShowOptions((face ? "切换表情" : "切换动作") + " · " + count,
                Search(string.Empty), ShowAiConfiguration, lookup: Search);
        }

        private List<uint> AiAvailableClothes()
        {
            var axis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)aiGirl);
            return fashionDatabase.characters.First(value => value.character_axis == axis).records
                .Where(value => value.family == "cloth" && value.variant == 0 && value.selector >= 0)
                .Select(value => (uint)value.selector).Distinct().OrderBy(value => value)
                .Where(value => scenarioFashionSession.CanLoadCloth(value, 0, aiGirl)).ToList();
        }

        private List<(int family, int style)> AiAvailableHairstyles()
        {
            var list = new List<(int family, int style)>();
            if (aiWardrobe == null) return list;
            foreach (var h in aiWardrobe.Hairstyles(aiGirl))
            {
                if (scenarioFashionSession.CanLoadHair((uint)h.style, (uint)h.family, aiGirl))
                    list.Add((h.family, h.style));
            }
            return list;
        }

        private void ShowAiClothes()
        {
            if (!CanConfigureAi()) return;
            var available = AiAvailableClothes();
            var availableSet = new HashSet<uint>(available);

            IReadOnlyList<(string label, Action select)> Search(string query)
            {
                var choices = new List<(string, Action)>();
                if (string.IsNullOrEmpty(query) || "恢复进入房间时的搭配".Contains(query))
                    choices.Add(("恢复进入房间时的搭配", () => _ = ChangeAiClothAsync(null)));

                for (var i = 0; i < available.Count; i++)
                {
                    var selector = available[i];
                    var entry = aiWardrobe?.FindOutfit(aiGirl, selector);
                    var title = entry != null
                        ? (i + 1).ToString("D3") + " · " + entry.label
                        : "衣服 " + (i + 1).ToString("D3");
                    if (query.Length > 0 && !(entry?.Matches(query) == true || title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                        continue;
                    var isCurrent = aiClothOverride == selector;
                    choices.Add((title + (isCurrent ? " · 当前" : ""), () => _ = ChangeAiClothAsync(selector)));
                }
                return choices;
            }

            aiDiagnostics?.Add("可用衣服", new { girl = aiGirl, count = availableSet.Count });
            aiPanel.ShowOptions("切换衣服 · " + available.Count + " 套", Search(string.Empty), ShowAiConfiguration, lookup: Search);
        }

        private void ShowAiHairMenu()
        {
            if (!CanConfigureAi()) return;
            var options = new List<(string, Action)>
            {
                ("选择发型 · " + ShortMenuValue(CurrentAiHairLabel(), 9), ShowAiHairstyles),
                ("选择发色 · " + CurrentAiHairColorLabel(), ShowAiHairColors),
                ("随机换一套衣服＋发型", () =>
                {
                    if (!CanConfigureAi()) return;
                    var plan = ResolveAiWardrobePlan(new LovePlusAiWardrobeAction { outfit = "random", hair_style = "random" });
                    if (plan.HasChanges) _ = ApplyManualAiWardrobePlanAsync(plan);
                }),
                ("恢复进入房间时的发型与发色", () =>
                {
                    if (!CanConfigureAi()) return;
                    var plan = new AiWardrobePlan(false, null, null, true, null, "初始发型", true, null, "初始发色");
                    _ = ApplyManualAiWardrobePlanAsync(plan);
                })
            };
            aiPanel.ShowOptions("发型与发色", options, ShowAiConfiguration);
        }

        private void ShowAiHairstyles()
        {
            if (!CanConfigureAi() || aiWardrobe == null) return;
            var loadable = new HashSet<(int family, int style)>(AiAvailableHairstyles());
            var entries = aiWardrobe.Hairstyles(aiGirl).Where(h => loadable.Contains((h.family, h.style))).ToArray();

            IReadOnlyList<(string label, Action select)> Search(string query)
            {
                var choices = new List<(string, Action)>();
                if (string.IsNullOrEmpty(query) || "恢复默认发型".Contains(query))
                {
                    choices.Add(("恢复进入房间时的发型", () =>
                        _ = ApplyManualAiWardrobePlanAsync(new AiWardrobePlan(false, null, null, true, null, "初始发型", false, null, null))));
                }
                foreach (var h in entries)
                {
                    if (query.Length > 0 && !h.Matches(query)) continue;
                    var current = aiHairOverride.HasValue && aiHairOverride.Value.family == h.family && aiHairOverride.Value.style == h.style;
                    var item = h;
                    choices.Add((item.label + (current ? " · 当前" : ""), () =>
                        _ = ApplyManualAiWardrobePlanAsync(new AiWardrobePlan(false, null, null, true, (item.family, item.style), item.label, false, null, null))));
                }
                return choices;
            }

            aiPanel.ShowOptions("切换发型 · " + entries.Length + " 款", Search(string.Empty), ShowAiHairMenu, lookup: Search);
        }

        private void ShowAiHairColors()
        {
            if (!CanConfigureAi() || aiWardrobe == null) return;
            var choices = new List<(string, Action)>();
            foreach (var color in aiWardrobe.HairColors)
            {
                var item = color;
                var current = (aiHairColorOverride ?? (aiOriginalAppearance?.ColorKind ?? 0)) == item.kind;
                choices.Add((item.label + (current ? " · 当前" : ""), () =>
                    _ = ApplyManualAiWardrobePlanAsync(new AiWardrobePlan(false, null, null, false, null, null,
                        true, item.kind == 0 ? (byte?)null : item.kind, item.label))));
            }
            aiPanel.ShowOptions("切换发色 · " + choices.Count + " 种", choices, ShowAiHairMenu);
        }

        private async Task ChangeAiClothAsync(uint? selector)
        {
            if (!CanConfigureAi()) return;
            var label = selector.HasValue
                ? aiWardrobe?.FindOutfit(aiGirl, selector.Value)?.label ?? ("衣服 0x" + selector.Value.ToString("x"))
                : "初始搭配";
            var plan = selector.HasValue
                ? new AiWardrobePlan(true, selector.Value, label, false, null, null, false, null, null)
                : new AiWardrobePlan(true, null, label, true, null, "初始发型", true, null, "初始发色");
            await ApplyManualAiWardrobePlanAsync(plan, legacyClothLog: !selector.HasValue || !aiHairOverride.HasValue);
        }

        private async Task ApplyManualAiWardrobePlanAsync(AiWardrobePlan plan, bool legacyClothLog = false)
        {
            if (!CanConfigureAi()) return;
            var generation = ++aiGeneration;
            aiReady = false; aiPanel.SetReady(false);
            aiPanel.SetStatus(plan.ChangeOutfit ? "正在换衣服……" : "正在调整发型……");
            if (plan.ChangeOutfit)
                aiDiagnostics?.Add("换衣服开始", new { girl = aiGirl, selector = plan.TargetClothSelector, variant = 0 });
            try
            {
                var summary = await ApplyAiWardrobeCoreAsync(plan, generation, CancellationToken.None);
                if (!IsCurrentAi(generation)) return;
                if (plan.ChangeOutfit)
                    aiDiagnostics?.Add("换衣服完成", new { variant = scenarioFashionSession.CurrentVariantId, status = scenarioFashionSession.Status });
                aiPanel.Append("系统", legacyClothLog && plan.ChangeOutfit && !plan.ChangeHair ? "（已换衣服 · " + plan.TargetClothLabel + "）" : "（" + summary + "）");
                aiPanel.SetStatus(AiReadyStatus);
                ScheduleNextAiAmbientIdle(Time.realtimeSinceStartupAsDouble);
            }
            catch (Exception error)
            {
                if (!IsCurrentAi(generation)) return;
                aiDiagnostics?.Add("装扮切换失败", new { error = error.GetType().Name, status = scenarioFashionSession.Status });
                aiPanel.SetStatus("换衣服失败，可恢复原搭配或切换女友");
            }
            finally { if (IsCurrentAi(generation)) { aiReady = true; aiPanel.SetReady(true); } }
        }

        private AiWardrobePlan ResolveAiWardrobePlan(LovePlusAiWardrobeAction action)
        {
            if (action == null || !action.HasAnyChange || aiWardrobe == null) return default;
            var loadableClothes = AiAvailableClothes();
            var loadableHairs = AiAvailableHairstyles();
            int Pick(int count) => count <= 1 ? 0 : (++aiAmbientSeed * 7 + (int)(Time.realtimeSinceStartup * 13f)) % count;

            var changeOutfit = false;
            uint? clothSel = null;
            string clothLabel = null;
            var currentEffectiveCloth = aiClothOverride ?? aiRoutineClothSelector ?? aiOriginalOutfit?.Resolution?.Selector;
            if (!string.IsNullOrWhiteSpace(action.outfit))
            {
                var res = aiWardrobe.ResolveOutfit(aiGirl, action.outfit, loadableClothes, currentEffectiveCloth, Pick);
                if (res.Matched)
                {
                    changeOutfit = true;
                    clothSel = res.IsReset ? (uint?)null : res.Selected.selector;
                    clothLabel = res.IsReset ? "初始搭配" : res.Selected.label;
                }
            }

            var changeHair = false;
            (int family, int style)? hairTarget = null;
            string hairLabel = null;
            if (!string.IsNullOrWhiteSpace(action.hair_length) || !string.IsNullOrWhiteSpace(action.hair_style))
            {
                var defaultFamily = LovePlusLoverClothingSelection.DefaultHair((uint)aiGirl);
                var res = aiWardrobe.ResolveHair(aiGirl, action.hair_length, action.hair_style, loadableHairs,
                    (aiHairOverride?.family, aiHairOverride?.style), defaultFamily, Pick);
                if (res.Matched)
                {
                    changeHair = true;
                    hairTarget = res.IsReset ? ((int, int)?)null : (res.Selected.family, res.Selected.style);
                    hairLabel = res.IsReset ? "初始发型" : res.Selected.label;
                }
            }

            var changeColor = false;
            byte? colorTarget = null;
            string colorLabel = null;
            if (!string.IsNullOrWhiteSpace(action.hair_color))
            {
                var res = aiWardrobe.ResolveHairColor(action.hair_color);
                if (res.Matched)
                {
                    changeColor = true;
                    colorTarget = res.IsReset ? (byte?)null : res.Selected.kind;
                    colorLabel = res.Selected.label;
                }
            }

            return new AiWardrobePlan(changeOutfit, clothSel, clothLabel, changeHair, hairTarget, hairLabel, changeColor, colorTarget, colorLabel);
        }

        private async Task<string> ApplyAiWardrobePlanWithTransitionAsync(AiWardrobePlan plan, int generation, CancellationToken token)
        {
            if (!plan.HasChanges) return null;
            aiPanel?.SetStatus(plan.ChangeOutfit ? "正在换衣服……" : "正在换发型……");
            aiTransition ??= LovePlusScreenTransition.ForCanvas(canvas);
            aiTransition.Cover(.22f);
            try
            {
                while (IsCurrentAi(generation) && !aiTransition.IsCovered)
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Yield();
                }
                token.ThrowIfCancellationRequested();
                return await ApplyAiWardrobeCoreAsync(plan, generation, token);
            }
            finally
            {
                if (IsCurrentAi(generation)) aiTransition?.Finish(.22f);
            }
        }

        private async Task<string> ApplyAiWardrobeCoreAsync(AiWardrobePlan plan, int generation, CancellationToken token)
        {
            var previousHairWasCustom = aiHairOverride.HasValue || aiHairColorOverride.HasValue;
            if (plan.ChangeOutfit) aiClothOverride = plan.TargetClothSelector;
            if (plan.ChangeHair) aiHairOverride = plan.TargetHair;
            if (plan.ChangeHairColor) aiHairColorOverride = plan.TargetHairColorKind;

            // Reload clothes if outfit changed OR if resetting hair back to baseline when initial appearance had null HairResolution.
            var resettingToNullInitialHair = plan.ChangeHair && !aiHairOverride.HasValue &&
                                             previousHairWasCustom && aiOriginalAppearance?.HairResolution == null;
            var needClothReload = plan.ChangeOutfit || resettingToNullInitialHair;

            if (needClothReload)
            {
                if (aiClothOverride.HasValue)
                    await ApplyAiStandaloneClothAsync(aiClothOverride.Value);
                else if (aiRoutineClothSelector.HasValue)
                    await ApplyAiStandaloneClothAsync(aiRoutineClothSelector.Value);
                else
                    await scenarioFashionSession.ApplyFashionStateAsync(aiOriginalOutfit);
            }
            if (!IsCurrentAi(generation) || token.IsCancellationRequested) return null;

            var appearanceToApply = BuildEffectiveAiAppearanceState();
            if (needClothReload || plan.ChangeHair || plan.ChangeHairColor)
                await scenarioFashionSession.ApplyAppearanceStateAsync(appearanceToApply);
            if (!IsCurrentAi(generation) || token.IsCancellationRequested) return null;

            PlayAiMotion(aiMotion, true, 320u);
            scenarioFashionSession.SetVisible(true);
            var deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (IsCurrentAi(generation) && (scenarioFashionSession.IsAppearanceLoading ||
                   scenarioFashionSession.IsMotionStartPending || !scenarioFashionSession.HasVisiblePublishedAppearance))
            {
                token.ThrowIfCancellationRequested();
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new InvalidOperationException("换装等待超时");
                await Task.Yield();
            }
            if (!IsCurrentAi(generation) || token.IsCancellationRequested) return null;

            if (aiClothOverride.HasValue)
            {
                var expectedPrefix = $"fsp:{new[] { "manaka", "rinko", "nene" }[aiGirl]}:0x{aiClothOverride.Value:x}:v0";
                if (scenarioFashionSession.CurrentVariantId == null ||
                    !scenarioFashionSession.CurrentVariantId.StartsWith(expectedPrefix, StringComparison.Ordinal))
                    throw new InvalidOperationException("衣服没有成功发布");
            }
            if (aiFace.HasValue) ApplyAiFace();

            var parts = new List<string>(3);
            if (plan.ChangeOutfit) parts.Add("衣服：" + plan.TargetClothLabel);
            if (plan.ChangeHair) parts.Add("发型：" + plan.TargetHairLabel);
            if (plan.ChangeHairColor) parts.Add("发色：" + plan.TargetHairColorLabel);
            var summary = "已换上 " + string.Join("，", parts);
            aiMemory?.UpdateAppearanceMemory(aiGirl, aiHairOverride, aiHairColorOverride, CurrentAiOutfitLabel(),
                CurrentAiOutfitLabel() + " / " + CurrentAiHairLabel() + " / " + CurrentAiHairColorLabel());
            aiDiagnostics?.Add("装扮更新", new { summary, variant = scenarioFashionSession.CurrentVariantId });
            return summary;
        }

        private Task ApplyAiStandaloneClothAsync(uint selector)
        {
            // Direct outfits have no story item meshes. A previous date's glove
            // selector would otherwise suppress the base hands after the glove is gone.
            // ReplaceItems updates the renderer session only, without scheduling a reload.
            scenarioFashionSession.ReplaceItems(Array.Empty<uint>());
            return scenarioFashionSession.ApplyClothAsync(selector, 0);
        }

        private LovePlusFashionAppearanceState BuildEffectiveAiAppearanceState()
        {
            LovePlusFashionResolution hairRes = aiOriginalAppearance?.HairResolution ?? aiOriginalOutfit?.HairResolution;
            if (aiHairOverride.HasValue)
            {
                var (family, style) = aiHairOverride.Value;
                if (scenarioFashionSession.TryResolveLoadableHair((uint)style, (uint)family, aiGirl, out var resolved))
                    hairRes = resolved;
            }
            if (hairRes == null)
            {
                var defaultFamily = (uint)LovePlusLoverClothingSelection.DefaultHair((uint)aiGirl);
                if (scenarioFashionSession.TryResolveLoadableHair(0u, defaultFamily, aiGirl, out var fallback))
                    hairRes = fallback;
            }

            var baseColorKind = aiOriginalAppearance?.ColorKind ?? aiOriginalOutfit?.ColorKind ?? 0;
            byte colorKind = aiHairColorOverride ?? baseColorKind;
            uint[] rgb;
            var baseRgb = aiOriginalAppearance?.HairColor ?? aiOriginalOutfit?.HairColor;
            if (aiHairColorOverride.HasValue)
            {
                var bytes = LovePlusLoverClothingSelection.Decode(colorKind, (uint)aiGirl);
                rgb = new uint[] { bytes[0], bytes[1], bytes[2] };
            }
            else if (baseRgb != null && baseRgb.Count == 3)
            {
                rgb = new[] { baseRgb[0], baseRgb[1], baseRgb[2] };
            }
            else
            {
                var bytes = LovePlusLoverClothingSelection.Decode(0u, (uint)aiGirl);
                rgb = new uint[] { bytes[0], bytes[1], bytes[2] };
            }

            return new LovePlusFashionAppearanceState(
                (uint)aiGirl,
                hairRes,
                rgb,
                aiOriginalAppearance?.SuntanMode ?? aiOriginalOutfit?.SuntanMode ?? 0u,
                aiOriginalAppearance?.SuntanStrength ?? aiOriginalOutfit?.SuntanStrength,
                aiOriginalAppearance?.GeneratedItems ?? aiOriginalOutfit?.GeneratedItems,
                colorKind,
                aiOriginalAppearance?.HairVariant ?? aiOriginalOutfit?.HairVariant ?? 0u);
        }

        private bool PlayAiMotion(string motion, bool force = false, uint? blendMs = null)
        {
            if (!LovePlusAiPerformanceCatalog.TryMotion(motion, out var selector) ||
                !scenarioFashionSession.CanPlayMotion(selector, aiGirl))
            {
                aiDiagnostics?.Add("动作不可用", new { motion });
                return false;
            }
            var transient = selector != LovePlusAiPerformanceCatalog.Idle && selector != LovePlusAiPerformanceCatalog.Stand;
            var resolvedBlend = blendMs ?? (transient ? 480u : 680u);
            if (force || transient || aiMotion != motion || scenarioFashionSession.CurrentMotionSelector != selector)
                scenarioFashionSession.PlayMotion(selector, false, new[] { 0u, resolvedBlend, selector });
            aiMotion = motion;
            // Keep the AI conversation shot locked to upper-body close-up framing even during actions.
            cameraPresentation.SetAiActionFraming(false);
            aiMotionDuration = transient ? aiPerformance.Motion(aiGirl, selector).seconds : 0;
            if (transient && videoMotions?.Seconds(selector) > 0)
                aiMotionDuration = videoMotions.Seconds(selector);
            aiMotionExpires = 0;
            aiDiagnostics?.Add("动作控制", new { motion, selector, blend_ms = resolvedBlend, status = scenarioFashionSession.Status });
            return true;
        }

        private void TickAiAction()
        {
            if (!aiReady || aiMotionDuration <= 0 || scenarioFashionSession.IsMotionStartPending ||
                scenarioFashionSession.IsAppearanceLoading) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (aiMotionExpires == 0) aiMotionExpires = now + aiMotionDuration + .45;
            var owner = scenarioFashionSession.MotionOwner;
            if (owner != null && owner.Kind == 1 && owner.Ended && !owner.Blending)
                owner.ReleasePhase();
            if (now >= aiMotionExpires ||
                (scenarioFashionSession.MotionElapsedSeconds > .18f && scenarioFashionSession.IsMotionComplete))
            {
                var next = videoNextMotion;
                videoNextMotion = null;
                if (next != null && aiRoomLink != null && VideoMotionAllowed(next) && PlayAiMotion(next, blendMs: 540u))
                {
                    aiMood.RecordMotion(next);
                    AlpDiagnostic($"VIDEO_MOTION_SECOND action={next}");
                }
                else
                {
                    if (next != null) AlpDiagnostic("VIDEO_SECOND_SKIP unavailable");
                    PlayAiMotion("idle", blendMs: 680u);
                }
            }
        }

        private bool SetAiExpression(string expression, string source, double holdSeconds = 0,
            float strength = 0.85f, float blendMs = 420f, bool useAfterglow = false)
        {
            if (!LovePlusAiPerformanceCatalog.TryFace(expression, out var selector) ||
                !scenarioFashionSession.CanApplyFace(selector, aiGirl))
            {
                aiDiagnostics?.Add("表情不可用", new { source, expression });
                return false;
            }
            aiExpression = expression;
            aiFace = selector;
            aiFaceStrength = Mathf.Clamp(strength, 0.25f, 1f);
            aiFaceBlendMs = Mathf.Clamp(blendMs, 80f, 1000f);
            aiFaceInAfterglow = useAfterglow && selector != 0;
            aiFaceExpires = selector != 0 && holdSeconds > 0 ? Time.realtimeSinceStartupAsDouble + holdSeconds : 0;
            ApplyAiFace();
            aiDiagnostics?.Add("表情控制", new
            {
                source,
                expression,
                selector = aiFace,
                strength = Math.Round(aiFaceStrength, 2),
                blend_ms = Math.Round(aiFaceBlendMs),
                actual = scenarioFashionSession.ActivePresentation?.CurrentFaceSelector,
                status = scenarioFashionSession.Status
            });
            return true;
        }

        private void ApplyAiFace()
        {
            if (!aiFace.HasValue || !scenarioFashionSession.CanApplyFace(aiFace.Value, aiGirl)) return;
            scenarioFashionSession.ApplyFaceWithBlend(aiFace.Value, aiFaceStrength, aiFaceBlendMs);
        }

        private void TickAiFace()
        {
            if (!aiReady) return;
            var now = Time.realtimeSinceStartupAsDouble;
            var busyOrSpeaking = (aiPanel?.Busy == true) || (aiAudio?.IsPlaying == true);
            aiMood.TickDecay(now, busyOrSpeaking);

            if (aiFaceExpires > 0 && now >= aiFaceExpires)
            {
                aiFaceExpires = 0;
                if (aiFaceInAfterglow)
                {
                    aiFaceInAfterglow = false;
                    var baseline = aiMood.GetBaselineFace();
                    if (baseline.Selector != 0 && baseline.Selector != aiFace.GetValueOrDefault() &&
                        scenarioFashionSession.CanApplyFace(baseline.Selector, aiGirl))
                    {
                        // Smooth two-step emotional release: intense expression -> soft mood afterglow -> calm blink.
                        SetAiExpression(LovePlusAiPerformanceCatalog.FaceId(baseline.Selector),
                            "心情余韵", 1.35, baseline.Strength, baseline.BlendMilliseconds, useAfterglow: false);
                    }
                    else if (!SetAiExpression("neutral", "表情结束", 0, 0.50f, 580f))
                    {
                        aiFace = null;
                    }
                }
                else
                {
                    if (!SetAiExpression("neutral", "表情结束", 0, 0.50f, 580f))
                        aiFace = null;
                    if (aiPanel != null && !busyOrSpeaking)
                        aiPanel.SetStatus(AiReadyStatus);
                }
            }

            var presentation = scenarioFashionSession.ActivePresentation;
            if (aiFace.HasValue && presentation != null && !scenarioFashionSession.IsAppearanceLoading &&
                !scenarioFashionSession.IsMotionStartPending && presentation.CurrentFaceSelector != aiFace.Value)
            {
                var replaced = presentation.CurrentFaceSelector;
                ApplyAiFace();
                if (presentation.CurrentFaceSelector == aiFace.Value)
                    aiDiagnostics?.Add("待机动作后恢复表情", new { replaced, restored = aiFace.Value });
            }
        }

        private void ScheduleNextAiAmbientIdle(double now)
        {
            var jitter = 11.0 + ((++aiAmbientSeed * 37) % 60) * 0.1;
            aiNextAmbientAt = now + jitter;
        }

        private void RestoreCameraEyeGaze()
        {
            aiGazeResetAt = 0;
            var presentation = scenarioFashionSession?.ActivePresentation;
            if (presentation != null)
            {
                presentation.SetEyeDirection(0);
                presentation.SetEyesTowardCamera(true, 180);
            }
        }

        private void TickAiAmbientAutonomy()
        {
            if (!aiReady || aiPanel == null) return;
            var now = Time.realtimeSinceStartupAsDouble;

            if (aiGazeResetAt > 0 && now >= aiGazeResetAt)
                RestoreCameraEyeGaze();

            if (aiPanel.Busy || aiPanel.HasModal || (aiAudio?.IsPlaying == true) ||
                scenarioFashionSession.IsAppearanceLoading || scenarioFashionSession.IsMotionStartPending)
            {
                if (aiNextAmbientAt < now + 6.0) aiNextAmbientAt = now + 8.0;
                return;
            }

            // Do not interrupt an active turn gesture or while typing in the input box.
            if (aiMotion != "idle" || aiPanel.Input.isFocused) return;
            if (aiNextAmbientAt <= 0) { ScheduleNextAiAmbientIdle(now); return; }
            if (now < aiNextAmbientAt) return;

            ScheduleNextAiAmbientIdle(now);
            var step = ++aiAmbientSeed;
            var presentation = scenarioFashionSession.ActivePresentation;

            // Alternate between a gentle eye glance/mood smile and a subtle activity-or-mood body micro-gesture.
            if ((step & 1) == 1 && presentation != null)
            {
                var readingFocus = aiFocusEndsAt > 0 ||
                                   (aiRoutine?.ActivityId == 16 && (aiRoomLink != null || aiSceneId == LovePlusAiSceneCatalog.DefaultSceneId));
                var glanceDir = readingFocus ? 4 : ((step % 4) < 2 ? 1 : 2);
                presentation.SetEyesTowardCamera(false, 220);
                presentation.SetEyeDirection(glanceDir);
                aiInActivityGazePose = true;
                aiGazeResetAt = now + (readingFocus ? 4.2 : 1.7);
                var moodFace = aiMood.GetBaselineFace();
                if (moodFace.Selector != 0)
                    SetAiExpression(LovePlusAiPerformanceCatalog.FaceId(moodFace.Selector), "待机心情流露", 2.4, moodFace.Strength, 560f);
                return;
            }

            var pool = GetAiActivityAmbientSelectors();
            if (pool.Length == 0) return;
            var picked = pool[step % pool.Length];
            if (scenarioFashionSession.CanPlayMotion(picked, aiGirl))
            {
                PlayAiMotion(LovePlusAiPerformanceCatalog.MotionId(picked), blendMs: 740u);
                var moodFace = aiMood.GetBaselineFace();
                if (moodFace.Selector != 0)
                    SetAiExpression(LovePlusAiPerformanceCatalog.FaceId(moodFace.Selector), "待机自主表现", 2.6, moodFace.Strength, 560f);
            }
        }
    }
}
