using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using LovePlus.Content;
using LovePlus.Scenario;
using LovePlus.UiAnimation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        // SelectDate/MeetingTime queue Help(1,3/4) on their first ready update.
        private const int AppointmentDateHelp = 42;
        private const int AppointmentTimeHelp = 43;

        private LovePlusLoverTelephoneTransaction loverTelephoneTransaction;
        private LovePlusLoverInvitationTransaction loverInvitationTransaction;
        private LovePlusLoverCancellationTransaction loverCancellationTransaction;
        private GameObject loverTelephoneRoot;
        private LovePlusTitleBar loverTelephoneTitleBar;
        private LovePlusFirstTutorialDialog telephoneTutorial;
        private Text loverTelephoneStatus;
        private DateTime loverTelephoneDate;
        private ScenarioRuntime loverTelephoneSpecialDayRuntime;
        private Coroutine loverTelephoneHistoryMotion;
        private LovePlusLoverDateTextScope loverTelephoneText;
        private LovePlusLoverPlayerNameSession loverTelephoneVoiceNames;
        private ScenarioRuntime loverTelephoneTextRuntime;
        private ScenarioAsyncTicket loverInvitationSelectorTicket;
        private ScenarioAsyncTicket loverInvitationRetiringMapTicket;
        private Action<NativeCommandContext, ScenarioCommandResult> loverTelephoneTextObserver;

        [Serializable] private sealed class TelephoneIconGeometry { public TelephoneIconGeometryEntry[] entries; }
        [Serializable] private sealed class TelephoneIconGeometryEntry { public string name; public LovePlusHighDefinitionUi.UvBounds uvBounds; }
        private TelephoneIconGeometry telephoneIconGeometry;

        private Rect TelephoneIconUv(string name)
        {
            if (telephoneIconGeometry == null)
            {
                var json = LovePlusResources.Load<TextAsset>("LovePlusDemo/UI/Telephone/icons");
                if (json == null) throw new InvalidOperationException("电话图标布局资源尚未就绪。");
                telephoneIconGeometry = JsonUtility.FromJson<TelephoneIconGeometry>(json.text);
            }
            var bounds = telephoneIconGeometry.entries.Single(entry => entry.name == name).uvBounds;
            return new Rect(bounds.x, bounds.y, bounds.width, bounds.height);
        }

        private void ShowLoverTelephone() => ShowTelephoneMenu(false);

        private void ShowTelephoneMenu(bool fromSkip, bool startupTutorials = false)
        {
            var skip = fromSkip ? skipSession : null;
            if (fromSkip)
            {
                if (skip == null) return;
                skipRoot.SetActive(false);
            }
            else HideLoverHome();
            StopLoverTelephoneUi();
            loverTelephoneRoot = CreateLoverRoomPage("Lover Telephone", "电话");
            var menu = loverTelephoneRoot;
            bool IsCurrentMenu() => menu != null && menu.activeInHierarchy && ReferenceEquals(loverTelephoneRoot, menu) &&
                !LovePlusMenuSlide.IsPlaying(menu.transform) &&
                telephoneTutorial?.IsVisible != true && (!fromSkip || ReferenceEquals(skipSession, skip));
            loverTelephoneStatus = AddText("Status", loverTelephoneRoot.transform, "", 12, Ink,
                new Vector2(0, -155), new Vector2(215, 50), TextAnchor.MiddleCenter);
            var entries = LovePlusLoverTelephoneMenu.Read(CreateLoverTelephoneMenuInput(skip));
            var visible = entries.Where(entry => entry.AvailabilityKnown).ToArray();
            if (visible.Length == 0)
                loverTelephoneStatus.text = "当前时段无法拨打电话。";
            foreach (var missing in entries.Where(entry => !entry.AvailabilityKnown))
                Debug.LogWarning("LOVEPLUS_TELEPHONE_MENU_OWNER_MISSING: " + missing.Action);
            const float rowSpacing = 60;
            for (var index = 0; index < visible.Length; index++)
            {
                var entry = visible[index];
                var icon = entry.IconName.Replace("_RGBA4", "");
                var item = LovePlusIconMenuItem.CreateTelephone(loverTelephoneRoot.transform, uiFont,
                    "Telephone " + entry.Action, LoverTelephoneMenuLabel(entry.Action),
                    LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/Telephone/" + icon),
                    new Vector2(0, (visible.Length - 1) * rowSpacing / 2 - index * rowSpacing),
                    () => { if (IsCurrentMenu()) DispatchLoverTelephoneMenu(entry.Action, skip); }, iconUvRect: TelephoneIconUv(icon));
                item.Label.fontSize = item.Label.resizeTextMaxSize = 14;
                item.SetIconScale(.85f);
                BindRoomSubmenuPressSound(item);
            }
            CreateTelephoneFooterButton(loverTelephoneRoot.transform, "Back Button", false, IsCurrentMenu, () =>
            {
                LovePlusMenuSlide.Play<LovePlusIconMenuItem>((RectTransform)loverTelephoneRoot.transform, () =>
                {
                    StopLoverTelephoneUi();
                    if (fromSkip) RenderSkipDay();
                    else ReturnToLoverHome();
                });
            });
            if (startupTutorials)
            {
                var guideSlot = fromSkip ? skipReturnSession ?? persistentSession : persistentSession;
                telephoneTutorial = LovePlusFirstTutorialDialog.ShowTelephone(menu.transform, uiFont, guideSlot,
                    visible.Any(entry => entry.Action == LovePlusLoverTelephoneMenuAction.ExtraDate), PlayUiSoundEffect);
            }
        }

        private LovePlusLoverTelephoneMenuInput CreateLoverTelephoneMenuInput(LovePlusSkipSession skip)
        {
            //4c04f4 wires the Skip appointment and schedule owners into C3.
            //Its +90 stays empty, so 5d7fcc supplies no call-history row.
            if (skip != null) return new LovePlusLoverTelephoneMenuInput
            {
                Now = skip.ActionClock, Appointments = skip.Appointments,
                IsSkipMode = true, HasCallHistory = false
            };
            var lover = persistentSession.Progression.LoverMode;
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                persistentSession.Progression.ProfileConfessionDate, lover.GirlId);
            return LovePlusLoverTelephoneMenuOwners.Read(persistentSession.ScenarioState, lover,
                persistentSession.StoryMode.LoverCurrentDay, calendar, LoverLocalNow, isSkipMode: false);
        }

        private static string LoverTelephoneMenuLabel(LovePlusLoverTelephoneMenuAction action)
        {
            switch (action)
            {
                case LovePlusLoverTelephoneMenuAction.CallHistory: return "来电记录";
                case LovePlusLoverTelephoneMenuAction.ReserveDate: return "约会预定";
                case LovePlusLoverTelephoneMenuAction.ExtraDate: return "额外的约会";
                case LovePlusLoverTelephoneMenuAction.InviteOut: return "约她出来";
                case LovePlusLoverTelephoneMenuAction.CancelDate: return "取消约会";
                case LovePlusLoverTelephoneMenuAction.ChangeDate: return "变更约会时间";
                case LovePlusLoverTelephoneMenuAction.ChangeTravel: return "变更旅行日期";
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        private void DispatchLoverTelephoneMenu(LovePlusLoverTelephoneMenuAction action, LovePlusSkipSession skip)
        {
            // Recheck the actual clock and owners at click time; a stale row
            // cannot start an invitation after its original availability expires.
            if (!LovePlusLoverTelephoneMenu.Read(CreateLoverTelephoneMenuInput(skip))
                .Any(entry => entry.Action == action && entry.AvailabilityKnown))
            {
                ShowTelephoneMenu(skip != null);
                return;
            }
            PlayUiSoundEffect(0x0100031au);
            switch (action)
            {
                case LovePlusLoverTelephoneMenuAction.CallHistory: ShowLoverCallHistory(); break;
                case LovePlusLoverTelephoneMenuAction.ReserveDate:
                    if (skip == null) StartLoverInvitation();
                    else StartSkipInvitation();
                    break;
                case LovePlusLoverTelephoneMenuAction.InviteOut: StartLoverInvitation(false, true); break;
                case LovePlusLoverTelephoneMenuAction.ExtraDate: StartLoverInvitation(false, false, true); break;
                case LovePlusLoverTelephoneMenuAction.ChangeTravel: StartLoverInvitation(false, travelReschedule: true); break;
                case LovePlusLoverTelephoneMenuAction.ChangeDate: BeginLoverRescheduleFromMenu(); break;
                case LovePlusLoverTelephoneMenuAction.CancelDate: BeginLoverCancelFromMenu(skip); break;
                default:
                    loverTelephoneStatus.text = LoverTelephoneMenuLabel(action) + "的原版流程尚未恢复。";
                    Debug.LogWarning("LOVEPLUS_TELEPHONE_MENU_FLOW_UNRESTORED: " + action);
                    break;
            }
        }

        private void ShowLoverCallHistory()
        {
            StopLoverTelephoneUi();
            var page = loverTelephoneRoot = CreateLoverRoomPage("Lover Call History", "电话");
            var input = page.AddComponent<CanvasGroup>();
            bool IsCurrentPage() => page != null && page.activeInHierarchy &&
                ReferenceEquals(loverTelephoneRoot, page) && input.interactable;
            var record = new LovePlusLoverDateParentReturn(persistentSession.ScenarioState);
            var epoch = new DateTime(2000, 1, 1);
            DateTime? receivedAt = null;
            if (record.TryReadRecentCall(out var priority, out var clock) && priority != 0 &&
                clock <= (ulong)((DateTime.MaxValue.Ticks - epoch.Ticks) / TimeSpan.TicksPerMillisecond))
            {
                receivedAt = epoch.AddTicks((long)clock * TimeSpan.TicksPerMillisecond);
            }
            CreateLoverAnswerphonePanel(page.transform, receivedAt, () =>
            {
                if (!IsCurrentPage()) return;
                PlayUiSoundEffect(0x0100031au);
                BeginLoverTelephoneHistoryMotion(page, LovePlusLoverTelephoneHistoryMotionKind.Play, StartLoverAnswerphone);
            });
            CreateTelephoneFooterButton(page.transform, "Back Button", false, IsCurrentPage,
                () => BeginLoverTelephoneHistoryMotion(page,
                    LovePlusLoverTelephoneHistoryMotionKind.Return, ShowLoverTelephone));
            BeginLoverTelephoneHistoryMotion(page, LovePlusLoverTelephoneHistoryMotionKind.Enter, null);
        }

        private void BeginLoverTelephoneHistoryMotion(GameObject page,
            LovePlusLoverTelephoneHistoryMotionKind kind, Action completed)
        {
            if (loverTelephoneHistoryMotion != null || page == null || !ReferenceEquals(loverTelephoneRoot, page)) return;
            var input = page.GetComponent<CanvasGroup>();
            input.interactable = false;
            input.blocksRaycasts = true;
            loverTelephoneHistoryMotion = StartCoroutine(PlayLoverTelephoneHistoryMotion(page, input, kind, completed));
        }

        private IEnumerator PlayLoverTelephoneHistoryMotion(GameObject page, CanvasGroup input,
            LovePlusLoverTelephoneHistoryMotionKind kind, Action completed)
        {
            var rect = (RectTransform)page.transform;
            var restingPosition = rect.anchoredPosition;
            var restingScale = rect.localScale;
            var started = Time.unscaledTimeAsDouble;
            while (page != null && page.activeInHierarchy && ReferenceEquals(loverTelephoneRoot, page))
            {
                var elapsed = Math.Min(LovePlusLoverTelephoneHistoryMotion.DurationFrames,
                    Math.Max(0, (Time.unscaledTimeAsDouble - started) * LovePlusLoverTelephoneHistoryMotion.FramesPerSecond));
                var sample = LovePlusLoverTelephoneHistoryMotion.Read(kind, (uint)elapsed);
                rect.anchoredPosition = restingPosition + new Vector2(sample.X, 0);
                rect.localScale = restingScale * sample.Scale;
                input.alpha = sample.Alpha / 255f;
                if (sample.Complete)
                {
                    loverTelephoneHistoryMotion = null;
                    input.interactable = kind == LovePlusLoverTelephoneHistoryMotionKind.Enter;
                    completed?.Invoke();
                    yield break;
                }
                yield return null;
            }
        }

        private LovePlusWindowFrame CreateLoverAnswerphonePanel(Transform page, DateTime? received, Action play)
        {
            var frame = LovePlusWindowFrame.Create(page, "Answerphone Panel", LovePlusWindowStyle.TelephonePlus,
                Vector2.zero);
            var title = AddText("Title", frame.transform, "最新的来电", 14, Ink,
                new Vector2(0, 49), new Vector2(192, 25), TextAnchor.MiddleCenter);
            title.raycastTarget = false;
            if (received.HasValue) ShowLoverAnswerphoneClock(frame.transform, received.Value);
            CreateLoverAnswerphonePlayButton(frame.transform, play);
            // Failure feedback stays outside the compact window, clear of the
            // title, date and button. An unknown clock remains undisplayed.
            loverTelephoneStatus = AddText("Status", page, "", 10, Ink,
                new Vector2(0, -98), new Vector2(220, 36), TextAnchor.MiddleCenter);
            loverTelephoneStatus.raycastTarget = false;
            return frame;
        }

        private void ShowLoverAnswerphoneClock(Transform panel, DateTime received)
        {
            // Preserve the original telephone clock's 12 -> 00 mapping.
            var receivedText = string.Format(CultureInfo.InvariantCulture, "{0:MM月dd日}  {1} {2:00}:{3:00}",
                received, received.Hour < 12 ? "AM" : "PM", received.Hour % 12, received.Minute);
            var clock = AddText("Received At", panel, receivedText, 14, Ink,
                new Vector2(0, 3), new Vector2(200, 28), TextAnchor.MiddleCenter);
            clock.raycastTarget = false;
        }

        private void CreateLoverAnswerphonePlayButton(Transform panel, Action play)
        {
            var button = LovePlusTexturedButton.Create(panel, uiFont, "播放留言", "播放电话留言",
                new Vector2(0, -45), new Vector2(152, 30), play,
                padding: new RectOffset(26, 6, 0, 0), fontSize: 12);
            // Compose the icon at this page's call site; keep the shared button
            // and its normal/pressed/disabled behavior unchanged.
            var icon = CreateRectObject("Play Icon", button.Label.transform.parent).AddComponent<LovePlusPlayTriangleGraphic>();
            SetRect(icon.rectTransform, new Vector2(-49, 0), new Vector2(11, 13));
            icon.color = new Color32(85, 92, 91, 255);
            icon.raycastTarget = false;
        }

        private void StartLoverAnswerphone()
        {
            try
            {
                ObserveLoverHomeClock();
                loverTelephoneDate = storyModeSession.LoverCurrentDay?.ObservedAt ??
                    throw new InvalidOperationException("恋人时钟记录缺失。");
                var transaction = LovePlusLoverTelephoneTransaction.CreateAnswerphone(persistentSession.ScenarioState,
                    persistentSession.Progression.LoverMode, loverTelephoneDate);
                loverTelephoneTransaction = transaction;
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("电话剧情资源尚未就绪。");
                var loaded = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, transaction.Token);
                var scene = new LovePlusDemoSceneDefinition("lover-answerphone", "lover-answerphone",
                    loaded.Entry.sceneId, loaded.ScenarioObject.index, loaded.Entry.script + ".scenario.json.gz",
                    "电话", "来电记录", presentsChoice: false, startsWithCharacter: false,
                    includedInStoryRoute: false, visibleInSceneSelect: false, openingCharacter: -1);
                StopLoverTelephoneUi();
                StartScene(scene, DemoPlayMode.LoverTelephone, 0, "lover-answerphone", loaded);
            }
            catch (Exception exception)
            {
                if (loverTelephoneTransaction?.IsAnswerphone == true)
                    FinishStoppedAnswerphone(loverTelephoneTransaction);
                else ShowLoverAnswerphoneFailure();
                Debug.LogWarning("LOVEPLUS_LOVER_ANSWERPHONE_START_FAILED: " + exception);
            }
        }

        private void ShowLoverAnswerphoneFailure()
        {
            ShowLoverCallHistory();
            loverTelephoneStatus.text = "暂时无法播放留言，请重试。";
        }

        private void FinishStoppedAnswerphone(LovePlusLoverTelephoneTransaction transaction)
        {
            try { transaction.CompleteStoppedAnswerphone(); }
            catch (InvalidOperationException error)
            {
                loverTelephoneTransaction = null;
                ShowLoverAnswerphoneFailure();
                Debug.LogWarning("LOVEPLUS_LOVER_ANSWERPHONE_RETIRE_FAILED: " + error.Message);
                return;
            }
            loverTelephoneTransaction = transaction;
            FinishLoverTelephone();
        }

        private void StartLoverTelephoneConversation()
        {
            try
            {
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("电话剧情资源尚未就绪。");
                ObserveLoverHomeClock();
                var lover = persistentSession.Progression.LoverMode;
                loverTelephoneDate = storyModeSession.LoverCurrentDay?.ObservedAt ??
                    throw new InvalidOperationException("恋人时钟记录缺失。");
                var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                    persistentSession.Progression.ProfileConfessionDate, lover.GirlId);
                var band = LovePlusLoverTelephoneRules.TimeBandForHour(loverTelephoneDate.Hour);
                var state = persistentSession.ScenarioState;
                var schoolGate = state.ReadBitFlag(0x01000012) != 0 || state.ReadBitFlag(0x02000012) != 0 || state.ReadBitFlag(0x03000012) != 0;
                var busy = LovePlusLoverTelephoneRules.IsCalendarBusy(band, query =>
                {
                    if (!calendar.TryIsDay(loverTelephoneDate, query, out var value))
                        throw new InvalidOperationException("当天电话日历条件尚未就绪。");
                    return value;
                }, true, schoolGate);
                loverInvitationTransaction = null;
                loverCancellationTransaction = null;
                loverTelephoneTransaction = new LovePlusLoverTelephoneTransaction(state, lover, loverTelephoneDate, busy);
                var loaded = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, loverTelephoneTransaction.Token);
                var scene = new LovePlusDemoSceneDefinition("lover-telephone", "lover-telephone",
                    loaded.Entry.sceneId, loaded.ScenarioObject.index, loaded.Entry.script + ".scenario.json.gz",
                    "电话", "通话", presentsChoice: false, startsWithCharacter: false,
                    includedInStoryRoute: false, visibleInSceneSelect: false, openingCharacter: -1);
                StartScene(scene, DemoPlayMode.LoverTelephone, 0, "lover-telephone", loaded);
            }
            catch (Exception exception)
            {
                loverTelephoneTransaction = null;
                loverInvitationTransaction = null;
                ShowLoverTelephone();
                loverTelephoneStatus.text = "暂时无法拨打：" + exception.Message;
                Debug.LogWarning("LOVEPLUS_LOVER_TELEPHONE_START_FAILED: " + exception);
            }
        }

        private ScenarioGameState CreateLoverTelephoneScenarioState() => loverIncomingTelephoneTransaction?.State ?? loverCancellationTransaction?.State ?? loverInvitationTransaction?.State ?? loverTelephoneTransaction?.State ??
            throw new InvalidOperationException("Missing Lover telephone transaction.");

        private bool IsSkipTelephone => loverInvitationTransaction?.IsSkip == true || loverCancellationTransaction?.IsSkip == true;

        private void ConfigureLoverTelephoneRuntime(NativeCommandRegistry commands)
        {
            if (activePlayMode != DemoPlayMode.LoverTelephone || loverIncomingTelephoneTransaction == null && loverTelephoneTransaction == null && loverInvitationTransaction == null && loverCancellationTransaction == null) return;
            DisposeLoverTelephoneScriptBindings();
            var skip = IsSkipTelephone ? skipSession : null;
            var progression = skip?.Progression ?? persistentSession.Progression;
            var profile = (skip?.Story ?? persistentSession.StoryMode).Profile;
            //The device RTC remains live. Editor/development acceptance can
            //supply its explicit RTC fixture through the same Home clock.
            scenarioDriver.Runtime.RealTimeClock = () => LoverLocalNow;
            //All call kinds create ScriptProcess and run3f144c, including
            //conversations without appointment selectors. Read this VM's clone.
            loverTelephoneText = CreateLoverHomeTextScope();
            BindLoverCallingNameText(loverTelephoneText, scenarioDriver.Runtime.GameState,
                progression.LoverMode, profile);
            loverTelephoneText.SetStageClock(LovePlusLoverDateStageRules.Clock.FromDateTime(loverTelephoneDate));
            BindSceneCallingNameVoice(ref loverTelephoneVoiceNames, loverTelephoneText, scenarioDriver.Runtime.GameState,
                progression.LoverMode, profile);
            var visit = new LovePlusFriendSpotVisitContext(new LovePlusOriginalCalendarDate(
                loverTelephoneDate.Year, loverTelephoneDate.Month, loverTelephoneDate.Day,
                LovePlusOriginalCalendarDateSeed.Id), mode: skip == null ? (byte)1 : (byte)0, lover: progression.LoverMode,
                nativeDateContextPresent: false);
            if (loverIncomingTelephoneTransaction != null)
                loverIncomingTelephoneTransaction.Configure(commands, scenarioDriver.Runtime, visit);
            else if (loverCancellationTransaction != null)
                loverCancellationTransaction.Configure(commands, scenarioDriver.Runtime, visit);
            else if (loverInvitationTransaction != null)
            {
                loverInvitationTransaction.Configure(commands, scenarioDriver.Runtime, visit,
                    ShowLoverInvitationSelector, CreateScenarioAllWaitTicket);
                var appointmentCalendar = new LovePlusLoverCalendar(profile,
                    progression.ProfileConfessionDate, progression.LoverMode.GirlId);
                var appointmentRuntime = scenarioDriver.Runtime;
                loverInvitationTransaction.BindRealtimeClock(() => appointmentRuntime.RealTimeClock());
                loverInvitationTransaction.BindTimeSelectorContext(
                    () => appointmentRuntime.LoverScriptProcess?.ContextClockMode ?? visit.Mode,
                    appointmentCalendar.IsSchoolHoliday);
                loverInvitationTransaction.BindForecastCalendar(appointmentCalendar.ForcedSunny);
                RefreshLoverInvitationText();
                var transaction = loverInvitationTransaction;
                var text = loverTelephoneText;
                var runtime = scenarioDriver.Runtime;
                loverTelephoneTextRuntime = runtime;
                loverTelephoneTextObserver = (context, result) =>
                {
                    if (!ReferenceEquals(context?.Runtime, runtime) || !ReferenceEquals(scenarioDriver?.Runtime, runtime) ||
                        !ReferenceEquals(loverInvitationTransaction, transaction) ||
                        !ReferenceEquals(loverTelephoneText, text) || text.IsDisposed) return;
                    if (context.Operation.function_id == 120) RefreshLoverInvitationText(120);
                };
                runtime.NativeCommandExecuted += loverTelephoneTextObserver;
            }
            else loverTelephoneTransaction.Configure(commands, scenarioDriver.Runtime, visit);
            var boundRuntime = scenarioDriver.Runtime;
            var boundIncoming = loverIncomingTelephoneTransaction;
            var boundTelephone = loverTelephoneTransaction;
            var boundInvitation = loverInvitationTransaction;
            var boundCancellation = loverCancellationTransaction;
            Action validateTelephone = () =>
            {
                if (activePlayMode != DemoPlayMode.LoverTelephone || !ReferenceEquals(scenarioDriver?.Runtime, boundRuntime) ||
                    !ReferenceEquals(loverIncomingTelephoneTransaction, boundIncoming) ||
                    !ReferenceEquals(loverTelephoneTransaction, boundTelephone) ||
                    !ReferenceEquals(loverInvitationTransaction, boundInvitation) ||
                    !ReferenceEquals(loverCancellationTransaction, boundCancellation))
                    throw new InvalidOperationException("Telephone query belongs to a retired scene.");
            };
            LovePlusTelephoneSpecialDayCommands.BindHostValidation(boundRuntime, validateTelephone);
            LovePlusTelephoneQueryCommands.BindHostValidation(boundRuntime, validateTelephone);
            if (boundInvitation != null || boundIncoming != null)
                LovePlusTelephoneAppointmentCommands.BindHostValidation(boundRuntime, validateTelephone);
            LovePlusTelephoneQueryCommands.BindCalendar(boundRuntime, new LovePlusLoverCalendar(profile,
                progression.ProfileConfessionDate, progression.LoverMode.GirlId));
            loverTelephoneSpecialDayRuntime = boundRuntime;
        }

        private bool TryCompleteLoverTelephone(uint returnValue)
        {
            if (activePlayMode != DemoPlayMode.LoverTelephone || loverIncomingTelephoneTransaction == null && loverTelephoneTransaction == null && loverInvitationTransaction == null && loverCancellationTransaction == null) return false;
            var parameterRuntime = scenarioDriver.Runtime;
            var parameterOwner = CurrentRelationshipParameterOwner();
            ValidateRelationshipParameterCommit(parameterRuntime, parameterOwner);
            if (loverIncomingTelephoneTransaction != null) loverIncomingTelephoneTransaction.Commit(scenarioDriver.Runtime);
            else if (loverCancellationTransaction != null) loverCancellationTransaction.Commit(scenarioDriver.Runtime);
            else if (loverInvitationTransaction != null) loverInvitationTransaction.Commit(scenarioDriver.Runtime);
            else loverTelephoneTransaction.Commit(scenarioDriver.Runtime);
            CommitRelationshipParameters(parameterRuntime, parameterOwner);
            persistentSession.CompleteEvent();
            if (IsSkipTelephone)
            {
                var message = loverCancellationTransaction?.Cancelled == true ? "约会已取消。" :
                    skipSession.Appointments.HasDate ? "约会已预约。" : "通话已结束。";
                loverInvitationTransaction = null;
                loverCancellationTransaction = null;
                StopOriginalScenarioCore(false, true);
                RenderSkipDay(message);
                return true;
            }
            CompanionPhoneResult(true);
            DisposeLoverTelephoneScriptBindings();
            scenarioRuntimeCompleted = true;
            scenarioRunSucceeded = true;
            FinishLoverTelephone();
            return true;
        }

        private void FinishLoverTelephone()
        {
            var playbackStopped = loverTelephoneTransaction?.AnswerphonePlaybackStopped == true;
            loverIncomingTelephoneTransaction = null;
            loverTelephoneTransaction = null;
            loverInvitationTransaction = null;
            loverCancellationTransaction = null;
            StopOriginalScenario();
            ShowLoverHome();
            if (playbackStopped) loverHomeStatus.text = "留言播放已中断。";
        }

        private bool AbortLoverTelephone(string detail)
        {
            if (activePlayMode != DemoPlayMode.LoverTelephone) return false;
            CompanionPhoneResult(false);
            var wasSkip = IsSkipTelephone;
            var answerphone = loverTelephoneTransaction?.IsAnswerphone == true ? loverTelephoneTransaction : null;
            if (loverIncomingTelephoneTransaction != null || loverInvitationTransaction?.IncomingType == 1 || loverInvitationTransaction?.IncomingType == 2)
                LovePlusLoverTelephoneManagerSession.For(persistentSession.ScenarioState)
                    .DismissDateFollowup(persistentSession.ScenarioState, LoverLocalNow);
            loverIncomingTelephoneTransaction = null;
            loverTelephoneTransaction = null;
            loverInvitationTransaction = null;
            loverCancellationTransaction = null;
            StopOriginalScenarioCore(false, wasSkip);
            if (wasSkip) RenderSkipDay("这次通话未能完成，请重试。");
            else if (answerphone != null) FinishStoppedAnswerphone(answerphone);
            else
            {
                ShowLoverHome();
                loverHomeStatus.text = "这次通话未能完成，请重试。";
            }
            Debug.LogError("LOVEPLUS_LOVER_TELEPHONE_FAILED: " + detail);
            return true;
        }

        private void BeginLoverCancelFromMenu(LovePlusSkipSession skip)
        {
            var session = persistentSession;
            var state = session.ScenarioState;
            var fromSkip = skip != null;
            StopLoverTelephoneUi();
            var confirmPage = loverTelephoneRoot = CreateLoverRoomPage("Cancel Appointment Confirm", "电话");
            LovePlusInformationDialog.Create(confirmPage.transform, uiFont, "Cancel Appointment Confirm", Vector2.zero, "取消约会")
                .ShowConfirmation("要打电话取消这次约会吗？", () =>
                {
                    if (confirmPage == null || !confirmPage.activeInHierarchy || !ReferenceEquals(loverTelephoneRoot, confirmPage) ||
                        !ReferenceEquals(persistentSession, session) || !ReferenceEquals(session.ScenarioState, state) ||
                        fromSkip && !ReferenceEquals(skipSession, skip)) return;
                    StopLoverTelephoneUi();
                    StartLoverCancellation(fromSkip);
                }, () =>
                {
                    if (confirmPage == null || !confirmPage.activeInHierarchy || !ReferenceEquals(loverTelephoneRoot, confirmPage) ||
                        !ReferenceEquals(persistentSession, session) || !ReferenceEquals(session.ScenarioState, state) ||
                        fromSkip && !ReferenceEquals(skipSession, skip)) return;
                    ShowTelephoneMenu(fromSkip);
                });
        }

        private void BeginLoverRescheduleFromMenu()
        {
            // 4ad23c selection 4 (ChangeDate) queues Help category4/item2 (TextResource 1902/71).
            var session = persistentSession;
            var state = session.ScenarioState;
            if (session.HasSeenAppointmentChangeHelp)
            {
                StartLoverReschedule();
                return;
            }
            var message = LovePlusFriendMailTextCatalog.LoadFromResources()
                .Resolve(0x1902, LovePlusGuideState.AppointmentChangeHelpIndex);
            session.MarkAppointmentChangeHelpSeen();
            StopLoverTelephoneUi();
            var page = loverTelephoneRoot = CreateLoverRoomPage("Reschedule Appointment Help", "电话");
            LovePlusInformationDialog.Create(page.transform, uiFont, "Appointment Change Help", Vector2.zero, "H E L P")
                .ShowAcknowledgement(message, () =>
                {
                    if (page == null || !page.activeInHierarchy || !ReferenceEquals(loverTelephoneRoot, page) ||
                        !ReferenceEquals(persistentSession, session) || !ReferenceEquals(session.ScenarioState, state)) return;
                    StartLoverReschedule();
                });
        }

        private void StartLoverCancellation(bool fromSkip)
        {
            try
            {
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("电话剧情资源尚未就绪。");
                loverIncomingTelephoneTransaction = null;
                loverTelephoneTransaction = null;
                loverInvitationTransaction = null;
                if (fromSkip)
                {
                    loverTelephoneDate = skipSession.ActionClock;
                    loverCancellationTransaction = skipSession.BeginDateCancellation();
                }
                else
                    BeginRealtimeDateCancellation();
                var loaded = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, loverCancellationTransaction.Token);
                var scene = new LovePlusDemoSceneDefinition("lover-cancellation", "lover-cancellation",
                    loaded.Entry.sceneId, loaded.ScenarioObject.index, loaded.Entry.script + ".scenario.json.gz",
                    "电话", "取消约会", presentsChoice: false, startsWithCharacter: false,
                    includedInStoryRoute: false, visibleInSceneSelect: false, openingCharacter: -1);
                StartScene(scene, DemoPlayMode.LoverTelephone, 0, "lover-cancellation", loaded);
            }
            catch (Exception exception)
            {
                loverCancellationTransaction = null;
                if (fromSkip)
                {
                    StopOriginalScenarioCore(false, true);
                    RenderSkipDay("暂时无法取消约会，请重试。");
                }
                else
                {
                    StopOriginalScenarioCore(false, false);
                    ShowLoverTelephone();
                    loverTelephoneStatus.text = "暂时无法取消约会：" + exception.Message;
                }
                Debug.LogWarning("LOVEPLUS_LOVER_CANCELLATION_START_FAILED: " + exception);
            }
        }

        private void BeginRealtimeDateCancellation()
        {
            ObserveLoverHomeClock();
            loverTelephoneDate = storyModeSession.LoverCurrentDay?.ObservedAt ??
                throw new InvalidOperationException("恋人时钟记录缺失。");
            var progression = persistentSession.Progression;
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                progression.ProfileConfessionDate, progression.LoverMode.GirlId);
            var state = persistentSession.ScenarioState;
            var schoolGate = state.ReadBitFlag(0x01000012) != 0 || state.ReadBitFlag(0x02000012) != 0 || state.ReadBitFlag(0x03000012) != 0;
            var busy = LovePlusLoverTelephoneRules.IsCalendarBusy(
                LovePlusLoverTelephoneRules.TimeBandForHour(loverTelephoneDate.Hour), query =>
                {
                    if (!calendar.TryIsDay(loverTelephoneDate, query, out var result))
                        throw new InvalidOperationException("当天电话日历条件尚未就绪。");
                    return result;
                }, true, schoolGate);
            loverCancellationTransaction = new LovePlusLoverCancellationTransaction(state, progression, loverTelephoneDate, busy);
        }

        private void StartLoverInvitation() => StartLoverInvitation(false);
        private void StartLoverReschedule() => StartLoverInvitation(true);
        private void StartLoverInvitation(bool reschedule, bool outgoingMeeting = false, bool extraDate = false, bool travelReschedule = false)
        {
            try
            {
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("电话剧情资源尚未就绪。");
                ObserveLoverHomeClock();
                var progression = persistentSession.Progression;
                loverTelephoneDate = storyModeSession.LoverCurrentDay?.ObservedAt ??
                    throw new InvalidOperationException("恋人时钟记录缺失。");
                var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                    progression.ProfileConfessionDate, progression.LoverMode.GirlId);
                Func<DateTime, int, bool> query = (date, id) =>
                {
                    if (!calendar.TryIsDay(date, id, out var answer))
                        throw new InvalidOperationException("约会日历条件尚未就绪。");
                    return answer;
                };
                loverTelephoneTransaction = null;
                loverCancellationTransaction = null;
                loverInvitationTransaction = new LovePlusLoverInvitationTransaction(persistentSession.ScenarioState,
                    progression, loverTelephoneDate, query,
                    date => query(date, 115) || query(date, 117) || query(date, 121), reschedule, outgoingMeeting: outgoingMeeting, extraDate: extraDate, travelReschedule: travelReschedule, travelCalendar: calendar);
                StartLoverInvitationScene();
            }
            catch (Exception exception)
            {
                loverInvitationTransaction = null;
                StopOriginalScenarioCore(false, false);
                ShowLoverTelephone();
                loverTelephoneStatus.text = "暂时无法邀请：" + exception.Message;
                Debug.LogWarning("LOVEPLUS_LOVER_INVITATION_START_FAILED: " + exception);
            }
        }

        private void StartLoverInvitationScene()
        {
            var loaded = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, loverInvitationTransaction.Token);
            var scene = new LovePlusDemoSceneDefinition("lover-invitation", "lover-invitation",
                loaded.Entry.sceneId, loaded.ScenarioObject.index, loaded.Entry.script + ".scenario.json.gz",
                "电话", "约会邀请", presentsChoice: false, startsWithCharacter: false,
                includedInStoryRoute: false, visibleInSceneSelect: false, openingCharacter: -1);
            if (loverInvitationTransaction.IsSkip) skipRoot.SetActive(false);
            StartScene(scene, DemoPlayMode.LoverTelephone, 0, "lover-invitation", loaded);
        }

        private ScenarioCommandResult ShowLoverInvitationSelector(uint id)
        {
            if (loverInvitationSelectorTicket != null)
            {
                if (loverInvitationSelectorTicket.Payload == id)
                {
                    if (id == 126) return ScenarioCommandResult.Suspended(loverInvitationSelectorTicket);
                    if (id == 898) return ScenarioCommandResult.Completed();
                }
                throw new InvalidOperationException("An invitation selector is already open.");
            }
            if ((id is 126 or 898) && loverInvitationTransaction.HasOpenSelectorPresentation(id))
                return ScenarioCommandResult.Completed();
            var ticket = new ScenarioAsyncTicket(ScenarioTicketKind.Platform, id, "Original invitation selector");
            loverInvitationTransaction.BeginSelectorPresentation(id, scenarioDriver.Runtime);
            loverInvitationSelectorTicket = ticket;
            ShowLoverInvitationPage(id, ticket, 0);
            // 3f5330 blocks directly for 126. The other launchers register
            // their work and leave suspension to the script's cmdAllWait.
            return id == 126 ? ScenarioCommandResult.Suspended(ticket) : ScenarioCommandResult.Completed();
        }

        private void ShowLoverInvitationPage(uint id, ScenarioAsyncTicket ticket, int page)
        {
            var transaction = loverInvitationTransaction ??
                throw new InvalidOperationException("Invitation selector has no active transaction.");
            var runtime = loverTelephoneTextRuntime;
            StopLoverTelephoneUi();
            loverTelephoneRoot = CreateLoverRoomPage("Invitation Selector", null);
            if (id != 124 && id != 125)
                LovePlusUiOverlayLayer.Apply(loverTelephoneRoot, canvas);
            else if (loverTelephoneRoot.TryGetComponent<Image>(out var selectorBacking))
                selectorBacking.raycastTarget = false;
            var selectorPage = loverTelephoneRoot;
            RectTransform selectorHelp = null;
            bool OwnsPage() => selectorPage != null && selectorPage.activeInHierarchy &&
                ReferenceEquals(loverTelephoneRoot, selectorPage) && ReferenceEquals(loverInvitationTransaction, transaction) &&
                ReferenceEquals(loverInvitationSelectorTicket, ticket) && ReferenceEquals(scenarioDriver?.Runtime, runtime);
            bool AcceptsInput() => OwnsPage() && (selectorHelp == null || !selectorHelp.gameObject.activeInHierarchy);
            Action<Action> finish = mutation =>
            {
                try
                {
                    if (!OwnsPage() || runtime?.Status != ScenarioRuntimeStatus.Suspended) return;
                    var resumePlatformWait = runtime.PendingTicket == ticket;
                    mutation();
                    if (id is 122 or 124 or 125 or 126)
                        transaction.CompleteSelectorPresentation(id, runtime);

                    if (id == 125) loverInvitationRetiringMapTicket = ticket;
                    loverInvitationSelectorTicket = null;
                    StopLoverTelephoneUi();
                    if (resumePlatformWait)
                    {
                        if ((id is 122 or 124 or 125 or 126) && transaction.PollSelectorPresentation(id, runtime))
                            RefreshLoverInvitationText(id);
                        scenarioDriver.ResumePending();
                    }
                }
                catch (Exception exception) { AbortLoverTelephone(exception.ToString()); }
            };
            if (id == 122)
            {
                if (transaction.IsSkip) StartCoroutine(SelectSkipAppointmentDate());
                else
                {
                    ShowLoverInvitationCalendar(selectorPage, transaction, AcceptsInput, finish);
                    // 49fb70 excludes the travel draft (kind 3).
                    if (transaction.Appointments.DraftKind != 3) ShowSelectorHelp(AppointmentDateHelp);
                }
                return;
            }
            void ShowSelectorHelp(int index)
            {
                var slot = transaction.IsSkip ? skipReturnSession ?? persistentSession : persistentSession;
                selectorHelp = TryShowGuideHelp(selectorPage, slot, index, "Appointment Help");
            }
            IEnumerator SelectSkipAppointmentDate()
            {
                // Skip has already captured the original telephone date. Its
                // today/weekend choice is in the retail script, not a calendar.
                while (OwnsPage() && runtime.Status != ScenarioRuntimeStatus.Suspended) yield return null;
                if (OwnsPage()) finish(() => transaction.SelectDate(transaction.Appointments.Draft.Date.Value.Date));
            }
            if (id == 124 || id == 125)
            {
                ShowLoverInvitationMap(transaction, OwnsPage, finish, review: id == 125);
                return;
            }
            if (id == 126)
            {
                ShowLoverInvitationTime(selectorPage, transaction, OwnsPage, AcceptsInput, finish);
                ShowSelectorHelp(AppointmentTimeHelp);
                return;
            }
            var labels = new System.Collections.Generic.List<string>();
            var actions = new System.Collections.Generic.List<Action>();
            var text = LovePlusFriendMailTextCatalog.LoadFromResources();
            foreach (var ticketIndex in transaction.ExtraTickets)
            {
                var captured = ticketIndex;
                labels.Add(text.Resolve(0x400, ticketIndex));
                actions.Add(() => transaction.SubmitExtraTicket(captured, runtime));
            }
            const int size = 5;
            var lastPage = Math.Max(0, (labels.Count - 1) / size);
            page = Math.Max(0, Math.Min(page, lastPage));
            loverTelephoneTitleBar = LovePlusTitleBar.Create(canvas.transform, uiFont, "Extra Date Ticket Title Bar", "约会票据");
            LovePlusUiOverlayLayer.Apply(loverTelephoneTitleBar.gameObject, canvas);
            CreateSelectionRows(selectorPage, labels.Count, choice => labels[choice - 1], page, size,
                null, "Extra Date Ticket ", choice => { if (AcceptsInput()) finish(actions[choice - 1]); },
                page > 0 ? () => { if (OwnsPage()) ShowLoverInvitationPage(id, ticket, page - 1); } : null,
                page < lastPage ? () => { if (OwnsPage()) ShowLoverInvitationPage(id, ticket, page + 1); } : null,
                footerHeight: 40, style: LovePlusChoiceStyle.Compact, compactRightPagination: true);
            var cancel = LovePlusTexturedButton.CreateArced(selectorPage.transform, uiFont, "Cancel Extra Date Ticket", "取消",
                Vector2.zero, arcOnRight: true, () =>
                {
                    if (!AcceptsInput()) return;
                    PlayUiSoundEffect(0x0100031bu);
                    finish(() => transaction.SubmitExtraTicket(null, runtime));
                });
            var cancelRect = (RectTransform)cancel.transform;
            cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = Vector2.zero;
        }

        // MeetingTime Pts_ClkBtn01/02 Act00 share this horizontal track.
        // Their authored -90/+90 degree parents turn it into opposite vertical motion.
        private static readonly LovePlusBclanChannel TelephoneTimeArrowTranslation = new LovePlusBclanChannel
        {
            curve_name = "Hermite",
            keyframes = new[]
            {
                new LovePlusBclanKeyframe { frame = 0, value = 0, slope = -.3f },
                new LovePlusBclanKeyframe { frame = 20, value = -6 },
                new LovePlusBclanKeyframe { frame = 38, value = -6 },
                new LovePlusBclanKeyframe { frame = 38, value = 2, slope = 4f / 9 },
                new LovePlusBclanKeyframe { frame = 38, value = 2, slope = -2f / 7 },
                new LovePlusBclanKeyframe { frame = 45, value = 0 }
            }
        };

        private void ShowLoverInvitationTime(GameObject page, LovePlusLoverInvitationTransaction transaction,
            Func<bool> ownsPage, Func<bool> acceptsInput, Action<Action> finish)
        {
            var frame = LovePlusWindowFrame.Create(page.transform, "Telephone Time Window", LovePlusWindowStyle.TelephonePlus,
                new Vector2(0, -10), new Vector2(200, 148));
            // 29a750 tests the live Home owner, then reads the shared appointment draft.
            var date = transaction.IsSkip ? null : transaction.Appointments.Draft.Date;
            var centerY = date.HasValue ? -16 : 0;
            var clock = AddText("Selected Time", frame.transform, "", 21, Ink,
                new Vector2(0, centerY), new Vector2(148, 32), TextAnchor.MiddleCenter);
            clock.raycastTarget = false;

            // Native3f0b0c seeds the current time or noon, and 29ac58
            // clamps each ten-minute step to the configured interval.
            var first = transaction.MinimumSelectableTime;
            var last = transaction.MaximumSelectableTime;
            var selected = transaction.InitialSelectableTime;
            var suggestion = CompanionProposalFor(transaction);
            if (suggestion != null && date?.Date == suggestion.when.Date &&
                transaction.Appointments.Draft.Spot == suggestion.spot)
            {
                var proposed = selected.Date.Add(suggestion.when.TimeOfDay);
                if (proposed >= first && proposed <= last && proposed.Minute % 10 == 0) selected = proposed;
            }
            int? heldPointer = null;
            Button heldArrow = null;
            Coroutine repeat = null;
            var spacing = date.HasValue ? 32 : 34;
            var up = CreateTimeArrow("Later Time", centerY + spacing, 90);
            var down = CreateTimeArrow("Earlier Time", centerY - spacing, -90);
            BindTimeArrow(up.button, 10, 0x0100032du);
            BindTimeArrow(down.button, -10, 0x0100032eu);
            if (date is DateTime appointment)
            {
                var banner = LovePlusOriginalLayoutUi.Rect("Appointment Date Banner", frame.transform,
                    new Vector2(0, 55), new Vector2(168, 24));
                var background = banner.gameObject.AddComponent<LovePlusRoundedRectGraphic>();
                background.Configure(4);
                background.color = new Color32(100, 100, 103, 255);
                background.raycastTarget = false;
                var weekday = "日一二三四五六"[(int)appointment.DayOfWeek];
                AddText("Appointment Date", banner, $"预定日 {appointment.Month}月{appointment.Day}日（{weekday}）",
                    15, Color.white, Vector2.zero, new Vector2(162, 24), TextAnchor.MiddleCenter).raycastTarget = false;
            }
            CreateTelephoneFooterButton(page.transform, "Back Button", false, acceptsInput, () => finish(transaction.CancelSelection));
            var confirm = CreateTelephoneFooterButton(page.transform, "Confirm Time", true, acceptsInput,
                () => finish(() => transaction.SelectTime(selected.Hour, selected.Minute)));
            confirm.interactable = first <= last;
            RefreshTime();
            StartCoroutine(AnimateArrows());

            (Button button, CanvasGroup artwork) CreateTimeArrow(string name, float y, float rotation)
            {
                var button = AddTransparentButton(name, frame.transform, new Vector2(0, y), new Vector2(40, 32));
                var art = LovePlusOriginalLayoutUi.Rect("Arrow", button.transform, Vector2.zero, new Vector2(27, 27));
                art.localEulerAngles = new Vector3(0, 0, rotation);
                var graphic = art.gameObject.AddComponent<LovePlusGalleryArrowGraphic>();
                graphic.Configure(true);
                graphic.raycastTarget = false;
                button.targetGraphic = graphic;
                return (button, art.gameObject.AddComponent<CanvasGroup>());
            }

            IEnumerator AnimateArrows()
            {
                var hint = new LovePlusUiAnimationClock(45, true);
                hint.Restart();
                while (ownsPage())
                {
                    var tick = hint.Frame;
                    var translation = LovePlusUiAnimationEvaluator.Evaluate(TelephoneTimeArrowTranslation, tick);
                    // Act00 eases from 255 to 0 (slopes -17 and 0) over
                    // frames 15–30, then fades in linearly over frames 38–45.
                    var fade = Mathf.Clamp01((30 - tick) / 15);
                    var alpha = fade * fade * (2 - fade) + Mathf.Clamp01((tick - 38) / 7);
                    Apply(up, -translation, alpha);
                    Apply(down, translation, alpha);
                    yield return null;
                    hint.Advance(Time.unscaledDeltaTime);
                }

                void Apply((Button button, CanvasGroup artwork) arrow, float y, float alpha)
                {
                    ((RectTransform)arrow.artwork.transform).anchoredPosition = arrow.button.interactable
                        ? new Vector2(0, y) : Vector2.zero;
                    arrow.artwork.alpha = arrow.button.interactable ? alpha : 1;
                }
            }

            void BindTimeArrow(Button button, int minutes, uint selector)
            {
                BindButtonPointer(button, EventTriggerType.PointerDown, data =>
                {
                    if (heldPointer.HasValue || data is not PointerEventData pointer ||
                        pointer.button != PointerEventData.InputButton.Left || !CanStep()) return;
                    heldPointer = pointer.pointerId;
                    heldArrow = button;
                    Move(minutes, selector);
                    repeat = StartCoroutine(Repeat());
                });
                BindButtonPointer(button, EventTriggerType.PointerUp, Release);
                BindButtonPointer(button, EventTriggerType.PointerExit, Release);
                BindButtonPointer(button, EventTriggerType.Submit, _ =>
                {
                    if (CanStep()) Move(minutes, selector);
                });
                bool CanStep() => acceptsInput() && button.IsActive() && button.IsInteractable();

                void Release(BaseEventData data)
                {
                    if (heldArrow != button || data is not PointerEventData pointer || heldPointer != pointer.pointerId ||
                        pointer.button != PointerEventData.InputButton.Left) return;
                    heldPointer = null;
                    heldArrow = null;
                    if (repeat != null) StopCoroutine(repeat);
                    repeat = null;
                }

                IEnumerator Repeat()
                {
                    // 29a6ac uses the two-tick UI update during the call.
                    const float ticksPerSecond = 120;
                    yield return new WaitForSecondsRealtime(50 / ticksPerSecond);
                    while (heldPointer.HasValue && CanStep())
                    {
                        Move(minutes, selector);
                        yield return new WaitForSecondsRealtime(10 / ticksPerSecond);
                    }
                    heldPointer = null;
                    heldArrow = null;
                    repeat = null;
                }
            }

            void Move(int minutes, uint selector)
            {
                var next = selected.AddMinutes(minutes);
                if (next < first || next > last) return;
                selected = next;
                PlayUiSoundEffect(selector);
                RefreshTime();
            }

            void RefreshTime()
            {
                clock.text = first <= last
                    ? string.Format(CultureInfo.InvariantCulture, "{0} {1:D2}:{2:D2}", selected.Hour < 12 ? "AM" : "PM", selected.Hour % 12, selected.Minute)
                    : "—";
                up.button.interactable = selected < last;
                down.button.interactable = selected > first;
            }
        }

        private Button CreateTelephoneFooterButton(Transform parent, string name, bool confirm,
            Func<bool> ownsPage, Action accepted) => CreateScheduleFooterButton(parent, name, confirm, () =>
        {
            if (!ownsPage()) return;
            PlayUiSoundEffect(confirm ? 0x0100031au : 0x0100031bu);
            accepted();
        });

        private void ShowLoverInvitationCalendar(GameObject page, LovePlusLoverInvitationTransaction transaction,
            Func<bool> ownsPage, Action<Action> finish)
        {
            var lover = persistentSession.Progression.LoverMode;
            var anniversary = persistentSession.Progression.ProfileConfessionDate ?? lover.RelationshipStartedDate;
            var calendar = new LovePlusLoverCalendar(persistentSession.StoryMode.Profile, anniversary, lover.GirlId);
            var presentation = new LovePlusLoverCalendarPresentation(calendar, anniversary, lover.GirlId,
                transaction.Appointments, null, null);
            var initial = transaction.Appointments.Draft.Date?.Date ?? transaction.Now.Date;
            var suggestion = CompanionProposalFor(transaction);
            if (suggestion != null && suggestion.when.Date >= transaction.Now.Date &&
                transaction.BandsFor(suggestion.when.Date) != 0) initial = suggestion.when.Date;
            CreateAppointmentCalendar(page, transaction.Now, initial,
                presentation, date => date >= transaction.Now.Date && transaction.BandsFor(date) != 0,
                ownsPage, date => finish(() => transaction.SelectDate(date)), () => finish(transaction.CancelSelection));
        }

        private void RefreshLoverInvitationText(uint completedSelector = 0)
        {
            var draft = loverInvitationTransaction?.Appointments.Draft;
            if (draft == null || loverTelephoneText == null) return;
            if (completedSelector == 898)
            {
                if (loverInvitationTransaction.ExtraTicketIndex.HasValue && loverInvitationTransaction.State.ReadGlobal(1) == 0)
                    loverTelephoneText.SetExtraDateTicket(loverInvitationTransaction.ExtraTicketIndex.Value, draft.Spot);
                return;
            }
            if (completedSelector == 120)
            {
                loverTelephoneText.SetAppointmentProposal(draft.Spot);
                return;
            }
            if (completedSelector is 124 or 125)
            {
                if (draft.Spot > 0) loverTelephoneText.SetAppointmentMap(draft.Spot);
                return;
            }
            if (completedSelector is 122 or 126)
            {
                if (!draft.TryReadNativeDate(out var selected))
                    throw new NotSupportedException("The completed appointment selector has no observed draft date.");
                if (completedSelector == 122) loverTelephoneText.SetAppointmentDate(selected);
                else loverTelephoneText.SetAppointmentTime(selected.Hour, selected.Minute);
                return;
            }
            if (draft.Spot > 0) loverTelephoneText.SetAppointmentMap(draft.Spot);
            if (draft.Date.HasValue)
            {
                loverTelephoneText.SetAppointmentDate(draft.Date.Value);
                loverTelephoneText.SetAppointmentTime(draft.Date.Value.Hour, draft.Date.Value.Minute);
            }
        }

        private void DisposeLoverTelephoneScriptBindings()
        {
            LovePlusTelephoneSpecialDayCommands.Retire(loverTelephoneSpecialDayRuntime);
            LovePlusTelephoneQueryCommands.Retire(loverTelephoneSpecialDayRuntime);
            LovePlusTelephoneAppointmentCommands.Retire(loverTelephoneSpecialDayRuntime);
            loverTelephoneSpecialDayRuntime = null;
            loverInvitationSelectorTicket = null;
            loverInvitationRetiringMapTicket = null;
            if (loverTelephoneTextRuntime != null && loverTelephoneTextObserver != null)
                loverTelephoneTextRuntime.NativeCommandExecuted -= loverTelephoneTextObserver;
            loverTelephoneTextRuntime = null; loverTelephoneTextObserver = null;
            ReleaseSceneCallingNameVoice(ref loverTelephoneVoiceNames);
            loverTelephoneText?.Dispose(); loverTelephoneText = null;
        }

        private void StopLoverTelephoneUi()
        {
            //Selectors hide/recreate their page while this VM is live.
            //Bindings end at the script boundary, not at the page boundary.
            StopLoverInvitationMap();
            telephoneTutorial?.Dispose();
            telephoneTutorial = null;
            if (loverTelephoneHistoryMotion != null) StopCoroutine(loverTelephoneHistoryMotion);
            loverTelephoneHistoryMotion = null;
            if (loverTelephoneTitleBar != null)
            {
                loverTelephoneTitleBar.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(loverTelephoneTitleBar.gameObject);
                else DestroyImmediate(loverTelephoneTitleBar.gameObject);
                loverTelephoneTitleBar = null;
            }
            if (loverTelephoneRoot == null) return;
            loverTelephoneRoot.SetActive(false);
            if (Application.isPlaying) Destroy(loverTelephoneRoot);
            else DestroyImmediate(loverTelephoneRoot);
            loverTelephoneRoot = null;
        }
    }
}
