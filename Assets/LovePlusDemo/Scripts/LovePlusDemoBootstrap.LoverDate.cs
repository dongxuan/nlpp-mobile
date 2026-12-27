using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusLoverDateSession loverDateSession;
        private LovePlusSaveDocument loverDateBaseline;
        private LovePlusLoverFreeTimeSession loverDateFreeTime;
        private LovePlusLoverFreeTimePanel loverDateFreeTimePanel;
        private LovePlusLoverTelephoneManagerSession loverDateTelephoneHost;
        private LovePlusLoverDateParentReturn.TelephoneManager loverDateTelephone;
        private GameObject loverDateMenu;
        private GameObject loverDateExit;
        private uint loverDateTelephoneRevision;
        private bool loverDateAdvancing;
        private LovePlusLoverDateSession.ReturnResult loverDateReturn;
        private LovePlusLoverDiaryArchive loverDateEntryDiary;
        private LovePlusLoverDiaryContextSnapshot loverDateEntryContext;
        private ulong? loverDateSummaryClock, loverDateSummaryObservedClock;
        private DateTime? loverDeferredDateViewedDate;

        private void StartLoverDate()
        {
            if (loverDateSession != null) return;
            try
            {
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("约会剧情资源尚未就绪。");
                ObserveLoverHomeClock();
                var observed = storyModeSession.LoverCurrentDay?.ObservedAt ??
                    throw new InvalidOperationException("恋人时钟记录缺失。");
                var selected = LovePlusLoverDateDispatch.SelectRequestedAppointment(
                    persistentSession.Progression.LoverMode.Appointments, observed);
                if (selected == null) throw new InvalidOperationException("还没有约会预约，请先打电话邀请她。");
                if (selected.NativeExecutionTask == 0x74) { StartCallingDate(observed); return; }
                if (selected.NativeExecutionTask != 0x76)
                    throw new NotSupportedException("当前优先预约是电话见面，尚未接入这类赴约流程。");
                BeginRealtimeLoverDate(observed);
            }
            catch (Exception error)
            {
                StopCallingDateSession();
                StopLoverDateSession();
                ShowLoverHome();
                loverHomeStatus.text = "暂时无法赴约：" + error.Message;
                Debug.LogWarning("LOVEPLUS_LOVER_DATE_START_FAILED: " + error);
            }
        }

        private void StartDeferredLoverDate(DateTime date, ushort index)
        {
            if (loverDateSession != null) return;
            try
            {
                if (!persistentSession.CanSave || persistentSession.HasScheduledEventCheckpoint)
                    throw new InvalidOperationException("请先完成当前活动。");
                if (!EnsureScriptBankCatalogLoaded()) throw new InvalidOperationException("约会剧情资源尚未就绪。");
                ObserveLoverHomeClock();
                var observed = storyModeSession.LoverCurrentDay?.ObservedAt ??
                    throw new InvalidOperationException("恋人时钟记录缺失。");
                var selected = LovePlusLoverDiaryDay.Restore(SelectLoverDiaryArchiveDay(date));
                if (selected == null || !selected.TryGetArchiveOwners(out var summaries, out _, out var indices) ||
                    Array.IndexOf(indices, index) < 0 || !IsPendingLoverDate(summaries.Get(index)))
                    throw new InvalidOperationException("这项日记已没有待完成的约会。");
                var appointments = persistentSession.Progression.LoverMode.Appointments;
                if (!appointments.Record(0).IsActive && !appointments.Record(1).IsActive)
                    throw new InvalidOperationException("当前没有可用于补做的约会预约。");
                BeginRealtimeLoverDate(observed, date);
            }
            catch (Exception error)
            {
                if (loverDeferredDateViewedDate.HasValue) ReturnFromUnfinishedLoverDate("暂时无法补做约会：" + error.Message);
                else
                {
                    StopLoverDateSession();
                    if (loverDiaryStatus != null) loverDiaryStatus.text = "暂时无法补做约会：" + error.Message;
                }
                Debug.LogWarning("LOVEPLUS_LOVER_DEFERRED_DATE_START_FAILED: " + error);
            }
        }

        private void BeginRealtimeLoverDate(DateTime observed, DateTime? viewedDate = null)
        {
            loverDateBaseline = LovePlusSaveCodec.Capture(persistentSession.Progression,
                persistentSession.ScenarioState, persistentSession.Revision, storyMode: persistentSession.StoryMode);
            var transaction = LovePlusSaveCodec.Restore(loverDateBaseline);
            var entry = LovePlusLoverDateEntryContext.FromMainDateTask(transaction.Progression.LoverMode.Appointments, observed);
            var hasDailyArchive = transaction.StoryMode.LoverDiary?.Current != null &&
                transaction.StoryMode.LoverDiary.Current.Date == observed.Date &&
                transaction.StoryMode.LoverDiary.Current.TryGetArchiveOwners(out _, out _, out _);
            if ((!hasDailyArchive && (viewedDate.HasValue || !LovePlusLoverDateArchiveStore.TryRead(transaction.ScenarioState, out _))) ||
                !new LovePlusLoverDateArchiveHistory(transaction.ScenarioState).TryQualifications(observed, out _) ||
                LovePlusLoverDateMailRequests.FromGameState(transaction.ScenarioState) == null)
                throw new InvalidOperationException("此存档缺少原始约会记录，无法安全完成结算。");
            //Capture before preparation consumes ability or any stage VM
            //changes the player.731240's clock selection is slot0-first.
            if (hasDailyArchive)
            {
                loverDateEntryDiary = transaction.StoryMode.LoverDiary.Copy();
                loverDateEntryContext = LovePlusLoverDiaryContextSnapshot.Capture(transaction.StoryMode.Profile,
                    transaction.Progression, transaction.ScenarioState);
                loverDateSummaryClock = LovePlusLoverArchiveSummaryState.ReadRealtimeMainAppointmentClock(
                    transaction.Progression.LoverMode.Appointments);
                loverDateSummaryObservedClock = LovePlusLoverArchiveSummaryState.EncodeClock(
                    LovePlusLoverArchiveSummaryState.NormalizeObservedHour(observed));
            }
            var calendar = new LovePlusLoverCalendar(transaction.StoryMode.Profile,
                transaction.Progression.ProfileConfessionDate, transaction.Progression.LoverMode.GirlId);
            if (!viewedDate.HasValue && !entry.IsSkip) entry.CompanionLook = CompanionDateLook();
            loverDateSession = new LovePlusLoverDateSession(transaction.ScenarioState, transaction.Progression,
                transaction.StoryMode.Profile, entry, LovePlusFriendConditionDatabase.LoadFromResources(),
                LovePlusLoverDateMailRequests.FromGameState(transaction.ScenarioState),
                (spot, time) => LovePlusRenewalEnvironment.ResolveWithoutReputation(spot, time,
                    query => calendar.TryIsDay(time, query, out var value) ? value :
                        throw new InvalidOperationException("约会日历条件缺失。"),
                    LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(time)).SpecialSpot,
                recipeMenuBank: EnsureLoverHomeRecipeMenu());
            loverDateTelephoneHost = LovePlusLoverTelephoneManagerSession.For(persistentSession.ScenarioState);
            loverDateTelephone = loverDateTelephoneHost.Capture(observed);
            loverDateTelephoneRevision = loverDateTelephoneHost.Revision;
            if (viewedDate.HasValue)
            {
                //4b7d04..4b7d1c closes the incoming call before task76 starts.
                //Keep the result private alongside the rest of this Date until END.
                loverDateTelephone = new LovePlusLoverDateParentReturn(transaction.ScenarioState)
                    .CloseIncoming(loverDateTelephone);
                loverDeferredDateViewedDate = viewedDate;
                SetPrimaryPanelsInactive();
            }
            StartLoverDateScene();
        }

        private void ReturnFromUnfinishedLoverDate(string message)
        {
            var viewedDate = loverDeferredDateViewedDate;
            StopOriginalScenario();
            if (viewedDate.HasValue)
            {
                ShowLoverDiary(viewedDate.Value);
                loverDiaryStatus.text = message;
                return;
            }
            ReturnFromUnfinishedAppointment();
            loverHomeStatus.text = message;
        }

        private void StartLoverDateScene()
        {
            var dateOwner = loverDateSession;
            loverDateGlobalLease = scriptGlobalInputs.ObserveDateCreated(dateOwner, () => dateOwner.Date.Hunger, dateOwner.Date.AddHunger,
                        () => dateOwner.Date.CinemaSelection, new LovePlusLoverDateStateCommands.Inputs(
                            dateOwner.Date, dateOwner.Entry, dateOwner.Evaluation, dateOwner.State,
                            new LovePlusRelationshipParameterCommands.Inputs
                            {
                                Lover = dateOwner.Progression.LoverMode, Friends = dateOwner.Progression.Relationship
                            }));
            loverDateFreeTimePanel = new LovePlusLoverFreeTimePanel(safeAreaRoot, uiFont, ResolveLoverDateMenuText);
            // A deferred date can be played on a later day. Keep its original promises.
            if (!dateOwner.Entry.IsSkip && !dateOwner.Date.IsReplay &&
                dateOwner.Progression.LoverMode.GirlId == persistentSession?.Progression?.LoverMode?.GirlId)
            {
                var life = ReadCompanionNotebook();
                var notes = LovePlusPromiseMarkers.Confirmed(life)?[dateOwner.Entry.ScheduledAt.Date];
                var authorized = MindAllowed && life?.autonomy == true ? FormalLink(companionOptions.DateChats) : null;
                var proactive = authorized != null;
                var allowWishes = proactive && companionOptions.ReflectionRooms.Contains(authorized.Id);
                if (life != null) loverDateFreeTimePanel.Meal = LovePlusDateMeal.Find(notes, proactive) ?? LovePlusDateMeal.Recorder();
                if (notes != null || allowWishes) OptionalFact(() => loverDateFreeTimePanel.Stops = DateStops(notes, dateOwner.State,
                    dateOwner.Progression.LoverMode.GirlId, dateOwner.Progression.LoverMode.CharacterType, proactive, allowWishes));
            }
            loverDateFreeTime = new LovePlusLoverFreeTimeSession((owner, generation) =>
            {
                if (owner.Request.Mode == 4 && loverDateFreeTimePanel.Stops is LovePlusDateStops stops)
                {
                    stops.ClearPreview();
                    OptionalFact(() =>
                    {
                        if (dateOwner.CurrentStage == null || scenarioDriver?.Runtime?.ScriptWeather is not uint weather) return;
                        var clock = dateOwner.CurrentStage.Clock;
                        var visits = dateOwner.Date.CaptureLocationVisits().CaptureSnapshot();
                        var candidates = LovePlusLoverDateRainyMapSelection.BuildExtraCandidates(dateOwner.State,
                            clock, weather, dateOwner.Calendar, visits.roots[0], visits.roots[1]);
                        var lover = dateOwner.Progression.LoverMode;
                        var cinema = -1;
                        string film = null;
                        if (stops.CanAsk && candidates.Any(c => c.Spot == 3))
                            OptionalFact(() =>
                            {
                                cinema = LovePlusDateCinema.Preference(dateOwner.Date,
                                    dateOwner.Entry.ExecutedAt, lover.GirlId, lover.CharacterType, out var movie);
                                if (cinema == 2 && LovePlusLoverDateTextScope.TryMapResource(movie, out var group, out var index))
                                    film = LovePlusFriendMailTextCatalog.LoadFromResources().Resolve(group, index)?.Trim();
                            });
                        stops.Preview(visits.roots.Take(visits.count).Select(v => (int)v),
                            candidates.Select(c => c.Spot), weather, clock.hour, cinema, film);
                    });
                }
                loverDateFreeTimePanel.Show(owner, generation);
                if (!dateOwner.Entry.IsSkip && !dateOwner.Date.IsReplay)
                    OfferMeeting(loverDateFreeTimePanel.Root, true);
                storyPhotographyButton?.gameObject.SetActive(false);
                loverDateExit?.transform.SetAsLastSibling();
            }, generation =>
            {
                if (meetingChannel == "约会") EndMeeting();
                loverDateFreeTimePanel.Close(generation);
            });
            loverDateFreeTime.BindPresentationUpdates();
            loverDateFreeTime.BindCameraPreparation(() =>
                loverDateSession?.StoryCamera?.PrepareForFreeTime() != false);
            loverDateFreeTime.BindSpecialCameraPermission(() =>
                loverDateSession?.StoryCamera?.CanOfferFreeTimeSpecialAction == true);
            var route = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, loverDateSession.ResolveNextToken());
            if (loverDateSession.Entry.IsSkip) skipRoot.SetActive(false);
            StartScene(CreateLoverDateScene(route), DemoPlayMode.LoverDate, 0, "lover-date", route);
        }

        private static LovePlusDemoSceneDefinition CreateLoverDateScene(LovePlusLoadedScenario route) =>
            new LovePlusDemoSceneDefinition("lover-date", "lover-date", route.Entry.sceneId,
                route.ScenarioObject.index, route.Entry.script + ".scenario.json.gz", "约会", "约会",
                presentsChoice: false, startsWithCharacter: false, includedInStoryRoute: false,
                visibleInSceneSelect: false, openingCharacter: -1);

        private object LiveDateSpecialItemMaskManager() => loverDateSession.Entry.IsSkip ?
            (object)skipSession : EnsureHomeScenePresentation().FashionManagerOwner;

        private void ConfigureLoverDateRuntime(NativeCommandRegistry commands)
        {
            if (activePlayMode != DemoPlayMode.LoverDate || loverDateSession == null) return;
            var session = loverDateSession;
            var runtime = scenarioDriver.Runtime;
            var girl = (uint)session.Progression.LoverMode.GirlId;
            fashionPresentation.SelectScriptItemMaskOwner(LiveDateSpecialItemMaskManager());
            if (loverDateExit == null)
            {
                loverDateExit = new GameObject("Date Exit", typeof(RectTransform));
                loverDateExit.transform.SetParent(safeAreaRoot, false);
                var rect = (RectTransform)loverDateExit.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
                rect.sizeDelta = Vector2.zero;
                // Retain the overlay owner used while moving between menus,
                // but do not expose a debug exit during an original date.
            }
            //A live date must never publish guessed state from a generic placeholder.
            scenarioDriver.Runtime.RejectGenericPortableCommands = true;
            ConfigureLoverDateSkinshipRuntime(session, commands);
            BindLoverDateText();
            if (session.CompletedStages == 0 && session.Archive == null)
            {
                fashionPresentation.ApplyDateOutfit(girl, session.Outfit.Prepared);
                if (!session.Entry.IsSkip)
                    session.BeginArchive(fashionPresentation.CaptureDateEntryAppearance(girl,
                        session.Progression.LoverMode.Appearance).ToNativeDescriptor(), loverDateEntryDiary,
                        loverDateEntryContext, loverDateSummaryClock, loverDateSummaryObservedClock);
            }
            session.BindStage(commands, scenarioDriver.Runtime, ShowLoverDatePreparation,
                menu => ShowLoverDateRainyMap(menu, 0), SetLoverDateSpotLabels, loverDateFreeTime,
                renewalDateInteraction.Process, outfit => fashionPresentation.ApplyDateOutfit(girl, outfit),
                fashionPresentation.CaptureVisibleCoordinateAppearance,
                () => unchecked((uint)backgroundPresentation.NativeLightingEnvironment), ShowLoverAccessoryConversation,
                owner => ShowLoverCallingNameSelection(959, owner.Candidates.Count, owner.Label),
                (slot, value) => loverDateText.SetNativeSlot(slot, value),
                owner => ShowLoverCallingNameSelection(973, owner.Candidates.Count, owner.Label),
                session.Entry.IsSkip ? skipSession.Story.LoverCurrentDay : storyModeSession.LoverCurrentDay,
                ShowLoverDateFoodMenu,
                value => PresentLoverDateFood(value, true), value => PresentLoverDateFood(value, false),
                () => unchecked((ulong)(UnityEngine.Time.realtimeSinceStartupAsDouble * 1000000000.0)),
                selector => audioPresentation?.PlayFrameSynchronizedEffect(selector),
                photographyCamera: cameraPresentation.SetPhotographyCamera, preparePhotography: PrepareLoverPhotography,
                waitPhotography: WaitForLoverPhotography, closePhotography: StopLoverPhotography, waitPhotographyReady: WaitForLoverPhotographyReady,
                resetPhotographyBackground: backgroundPresentation.ResetPhotographyPositions, photographyStudio: ApplyLoverPhotographyStudio,
                showMediaSelection: (dvd, items) => ShowLoverCallingNameSelection(dvd ? 805u : 807u, items.Count,
                    choice => LovePlusFriendMailTextCatalog.LoadFromResources().Resolve(dvd ? (ushort)0x0207 : (ushort)0x0406, items[choice - 1]),
                    dvd ? "选择 DVD" : "选择 CD", "Date Media Choice ", ScenarioResumeValueBinding.ArgumentSlot0),
                playMediaMusic: selector => audioPresentation.PlayHomeMusic(selector),
                createFoodMenuWait: CreateScenarioAllWaitTicketCore,
                registeredGiftSelector: () => ShowLoverDateGiftSelection(true),
                registeredAbilitySelector: () => ShowLoverDateAbilitySelection(true),
                accessoryAppearance: CaptureInteractionQueryAppearance,
                createAccessoryWait: CreateScenarioAllWaitTicket, umbrellaBackground: CaptureUmbrellaQueryBackground,
                fashionLocked: fashionPresentation.IsCoordinateLocked);
            session.FoodManager?.BindRegisteredLoadWait(CreateRegisteredFoodLoadWait);
            session.FoodInput?.BindReadinessPhase(loverFoodReadinessPhase);
            session.FoodInput?.BindRegisteredWait(CreateRegisteredFoodInputWait);
            scenarioPresentation.SpecialVoiceResolver = session.PlayerNameConversation.ResolveNativeDateVoice;
            RefreshLoverDateStageText();
            LovePlusLoverItemSession.Register(commands);
            LovePlusLoverItemSession.AttachForDate(scenarioDriver.Runtime, session.Progression.LoverMode.Inventory,
                session.CurrentStage.Clock, session.Date.IsReplay);
            commands.CompatibilityFallbackApplied += (_, fallback) =>
                throw new NotSupportedException("约会仍缺少原指令的宿主：" + fallback.FunctionId);
        }

        private ScenarioCommandResult ShowLoverDatePreparation(uint id)
        {
            if (id == 968) return ShowLoverDateGiftSelection(false);
            if (id == 135) return ShowLoverDateAbilitySelection(false);
            throw new NotSupportedException("未知约会准备菜单：" + id);
        }

        private bool TryCompleteLoverDate()
        {
            if (activePlayMode != DemoPlayMode.LoverDate || loverDateSession == null) return false;
            if (!loverDateAdvancing)
            {
                loverDateAdvancing = true;
                StartCoroutine(AdvanceLoverDate());
            }
            return true;
        }

        private IEnumerator AdvanceLoverDate()
        {
            //RuntimeDriver broadcasts END before later runtime observers run.
            //Wait one frame so the Date session sees its own actual END too.
            var session = loverDateSession;
            var runtime = scenarioDriver.Runtime;
            yield return null;
            if (!ReferenceEquals(loverDateSession, session) || !ReferenceEquals(scenarioDriver?.Runtime, runtime)) yield break;
            try
            {
                session.CompleteStage(runtime);
                DisposeLoverRenewalSkinship();
                if (session.AtReturnBoundary)
                {
                    if (session.Entry.IsSkip)
                    {
                        var girl = (uint)session.Progression.LoverMode.GirlId;
                        var returned = skipSession.CompleteReservedDate(session, fashionPresentation.CaptureEquipment(girl));
                        fashionPresentation.ApplyCompletedDateOutfit(girl, returned.Outfit);
                        persistentSession.CompleteEvent();
                        FinishSkipDatePage("约会已完成。", continuePlan: true);
                        yield break;
                    }
                    loverDateReturn = session.CompleteReturn(session.Archive, loverDateTelephone,
                        fashionPresentation.CaptureEquipment((uint)session.Progression.LoverMode.GirlId));
                    fashionPresentation.ApplyCompletedDateOutfit((uint)session.Progression.LoverMode.GirlId, loverDateReturn.Outfit);
                    loverDateTelephoneHost.ValidateRevision(loverDateTelephoneRevision);
                    persistentSession.PublishCompletedLoverDate(session, loverDateBaseline);
                    loverDateTelephoneHost.ApplyReturnedManager(loverDateReturn.Telephone);
                    LovePlusLoverTelephoneManagerSession.For(persistentSession.ScenarioState).ApplyReturnedManager(loverDateReturn.Telephone);
                    RecreateStoryModeSession();
                    scenarioRuntimeCompleted = true;
                    scenarioRunSucceeded = true;
                    var hasReplay = loverDateReturn?.HasReplayDiary == true;
                    var companionDate = CompanionDateSummary(session);
                    var order = companionDate == null ? null : loverDateFreeTimePanel?.Meal?.OrderFact;
                    var proposal = companionDate == null ? null : loverDateFreeTimePanel?.Meal?.ProposalFact;
                    string nextStop = null;
                    if (companionDate != null && loverDateFreeTimePanel?.Stops is { Personal: true } stops)
                        OptionalFact(() => nextStop = stops.ProposalFact(session.Date.CaptureLocationVisits().CaptureSnapshot()));
                    StopOriginalScenario();
                    var dateOwner = persistentSession;
                    // Home evaluates proactive contact immediately. Publish all facts
                    // together before that check, keeping deferred dates on the right day.
                    string Dated(string label) => LovePlusDateReview.ForDay(label, session.Entry.ScheduledAt, session.Entry.ExecutedAt);
                    StageCompanionDate(dateOwner, session.Entry.ExecutedAt, Dated(companionDate));
                    StageCompanionDate(dateOwner, session.Entry.ExecutedAt, Dated(proposal));
                    StageCompanionDate(dateOwner, session.Entry.ExecutedAt, Dated(nextStop));
                    StageCompanionDate(dateOwner, session.Entry.ExecutedAt, Dated(order));
                    ShowLoverHome();
                    if (!hasReplay) loverHomeStatus.text = "约会已完成。今天的日记没有记录本次约会回放。";
                }
                else
                {
                    var route = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, session.ResolveNextToken());
                    selectedScene = CreateLoverDateScene(route);
                    preparedOriginalScenario = route;
                    activeScenarioEntrySelector = 0;
                    scenarioRuntimeCompleted = scenarioAdvanceRequested = scenarioRunSucceeded = false;
                    HideScenarioDialogue();
                    BeginScenarioLoadingPresentation();
                    scenarioLoadCoroutine = StartCoroutine(LoadAndRunOriginalScenario());
                }
            }
            catch (Exception error) { AbortLoverDate(error.ToString()); }
            finally { loverDateAdvancing = false; }
        }

        private bool AbortLoverDate(string detail)
        {
            if (activePlayMode != DemoPlayMode.LoverDate || loverDateSession == null) return false;
                if (loverDateSession.Entry.IsSkip)
            {
                var returned = loverDateSession.ReturnCompleted;
                FinishSkipDatePage(returned ? "约会已完成。" : "约会未完成，预约已保留。");
                Debug.LogError("LOVEPLUS_SKIP_DATE_FAILED: " + detail);
                return true;
            }
            ReturnFromUnfinishedLoverDate("约会尚未完成，预约和赴约前的进度已保留。");
            Debug.LogError("LOVEPLUS_LOVER_DATE_FAILED: " + detail);
            return true;
        }

        private void FinishSkipDatePage(string message, bool continuePlan = false)
        {
            if (!continuePlan) skipExecutingPlan = null;
            StopLoverDateSession();
            skipSession.CancelReservedDate();
            StopOriginalScenarioCore(false, true);
            ContinueSkipPlan(message);
        }

        private void StopLoverDateSession()
        {
            RetireLoverAbilitySelection();
            DisposeLoverDateSkinshipResources();
            loverDateFoodMenuPanel?.Dispose(); loverDateFoodMenuPanel = null;
            loverDateFoodPresenter?.Dispose(); loverDateFoodPresenter = null;
            subscribedFoodManager = null;
            if (loverFoodPointer != null) { Destroy(loverFoodPointer.gameObject); loverFoodPointer = null; }
            DisposeLoverDateText();
            loverDateSession?.Dispose(); loverDateSession = null;
            loverDateGlobalLease?.Dispose(); loverDateGlobalLease = null;
            loverDateFreeTime?.Dispose(); loverDateFreeTime = null;
            loverDateFreeTimePanel?.Dispose(); loverDateFreeTimePanel = null;
            loverDateBaseline = null; loverDateTelephoneHost = null; loverDateTelephone = null;
            loverDateReturn = null; loverDateAdvancing = false;
            loverDateEntryDiary = null; loverDateEntryContext = null;
            loverDateSummaryClock = loverDateSummaryObservedClock = null;
            loverDeferredDateViewedDate = null;
            if (loverDateExit != null) { loverDateExit.SetActive(false); Destroy(loverDateExit); loverDateExit = null; }
            renewalDateOwner = null; renewalDateHost = null; renewalDateInteraction = null;
            StopLoverDateSelectionUi(); HideLoverDateMenu();
        }

        private void HideLoverDateMenu()
        {
            StopLoverDateDestinationMap();
            var menu = loverDateMenu;
            if (menu == null) return;
            loverDateMenu = null;
            if (loverDateExit != null && loverDateExit.transform.parent == menu.transform)
                loverDateExit.transform.SetParent(safeAreaRoot, false);
            menu.SetActive(false);
            if (Application.isPlaying) Destroy(menu);
            else DestroyImmediate(menu);
        }

        private void ShowLoverDateRainyMap(LovePlusLoverDateRainyMapSelection menu, int page)
        {
            ShowLoverDateDestinationMap(menu);
        }

        private bool TryCompleteLoverDateRainyMap(ScenarioRuntime runtime, LovePlusLoverDateRainyMapSelection menu,
            ScenarioAsyncTicket ticket, int spot)
        {
            if (!ReferenceEquals(scenarioDriver?.Runtime, runtime) ||
                !menu.OwnsProcess(runtime) ||
                !menu.TryComplete(ticket, spot)) return false;
            if (!menu.IsQuestMap && menu.Mode == 4) loverDateFreeTimePanel?.Stops?.Select(spot);
            HideLoverDateMenu();
            return true;
        }
    }
}
