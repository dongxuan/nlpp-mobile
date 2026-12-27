using System;
using System.Collections;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusLoverCallingDateSession callingDateSession;
        private LovePlusSaveDocument callingDateBaseline;
        private LovePlusLoverFreeTimeSession callingDateFreeTime;
        private LovePlusLoverFreeTimePanel callingDatePanel;
        private LovePlusLoverDateTextScope callingDateText;
        private LovePlusLoverPlayerNameSession callingDateVoiceNames;
        private LovePlusCoordinateAppearance callingDateCasual;
        private LovePlusLoverFoodManagerState callingDateFoodManager;
        private LovePlusProcessKvsWait callingDateFoodKvs;
        private GameObject callingDateExit, callingDateGiftPanel;
        private bool callingDateAdvancing;

        private void StartCallingDate(DateTime observed)
        {
            if (callingDateSession != null) return;
            callingDateBaseline = LovePlusSaveCodec.Capture(persistentSession.Progression,
                persistentSession.ScenarioState, persistentSession.Revision, storyMode: persistentSession.StoryMode);
            var transaction = LovePlusSaveCodec.Restore(callingDateBaseline);
            callingDateSession = new LovePlusLoverCallingDateSession(transaction.ScenarioState, transaction.Progression, observed);
            callingDateSession.ConfigureConditions(transaction.StoryMode.Profile, transaction.StoryMode.LoverCurrentDay);
            callingDatePanel = new LovePlusLoverFreeTimePanel(safeAreaRoot, uiFont, ResolveLoverDateMenuText);
            callingDateFreeTime = new LovePlusLoverFreeTimeSession((owner, generation) =>
            {
                callingDatePanel.Show(owner, generation);
                callingDateExit?.transform.SetAsLastSibling();
            }, callingDatePanel.Close);
            callingDateFreeTime.BindPresentationUpdates();
            callingDateFreeTime.BindCameraPreparation(() =>
                callingDateSession?.Photography?.PrepareForFreeTime() != false);
            var route = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, callingDateSession.Token);
            var scene = new LovePlusDemoSceneDefinition("lover-calling-date", "lover-calling-date", route.Entry.sceneId,
                route.ScenarioObject.index, route.Entry.script + ".scenario.json.gz", "见面", "见面",
                presentsChoice: false, startsWithCharacter: false, includedInStoryRoute: false,
                visibleInSceneSelect: false, openingCharacter: -1);
            StartScene(scene, DemoPlayMode.CallingDate, 0, "lover-calling-date", route);
        }

        private void ConfigureCallingDateRuntime(NativeCommandRegistry commands)
        {
            if (activePlayMode != DemoPlayMode.CallingDate || callingDateSession == null) return;
            var session = callingDateSession;
            var nameProfile = session.Profile ?? throw new InvalidOperationException("Calling-date profile owner is unavailable.");
            var runtime = scenarioDriver.Runtime;
            session.Configure(commands, runtime);
            ConfigureHomeSceneBackup(commands);
            commands.Register(43, context =>
            {
                var completed = ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                if (!LovePlusFashionDisplayCommands.TryReadCoordinate(context, out var kind, out var girl) || girl >= 3)
                    return completed;
                if (!ReferenceEquals(runtime, context.Runtime) || !ReferenceEquals(callingDateSession, session) ||
                    !ReferenceEquals(runtime.LoverScriptProcess, session.ScriptProcess))
                    throw new InvalidOperationException("Meeting coordinate requires the actual Process.");
                if (girl != session.Progression.LoverMode.GirlId)
                    throw new NotSupportedException("Meeting clothing requires the active Lover owner.");
                if (fashionPresentation.IsCoordinateLocked(girl)) return completed;
                var clock = runtime.ScriptInputClock ??
                    throw new InvalidOperationException("Meeting coordinate requires the actual Process clock.");
                var lover = session.Progression.LoverMode; var appearance = lover.Appearance.Copy();
                var relation = lover.FashionRelationship.Copy();
                var prepared = LovePlusLoverMeetingCoordinate.Prepare(girl, kind, clock,
                    LovePlusReviewedStateQueryCommands.EffectiveBackground(runtime),
                    lover.CharacterType.Value, lover.Feeling.Value, appearance, relation,
                    item => lover.Inventory.TryReadSecondaryOwned(item, out var owned) ? owned :
                        throw new NotSupportedException("Meeting clothing inventory is unavailable."),
                    lover.Inventory.ReadDateAccessoryOwnership, session.State.NextRandom,
                    fashionPresentation.CaptureEquipment(girl), unchecked((short)new LovePlusPlayerAbilityState(session.State).Get(3)),
                    session.State, LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(clock), callingDateCasual);
                lover.ApplyPreparedDateAppearance(new LovePlusLoverDateCoordinate.PreparedOutfit { Owner = appearance, Relationship = relation });
                callingDateCasual = prepared.Casual;
                fashionPresentation.ApplyMeetingOutfit(girl, prepared);
                return completed;
            }, replace: true);
            ScenarioCommandResult ShowGift(LovePlusLoverCallingDateSession owner, bool registered) => registered
                ? OpenLoverGiftSelection(owner.State, owner.Progression.LoverMode.Inventory,
                    () => ReferenceEquals(callingDateSession, owner), (current, submit) =>
                        ShowCallingDateGifts(owner, current, () => { }, submit))
                : OpenLoverSelectionWait(968, false, "calling-date-gift", () => ReferenceEquals(callingDateSession, owner),
                    (current, completed) => ShowCallingDateGifts(owner, current, completed));
            session.ConfigureGiftSelection(commands, owner => ShowGift(owner, false), owner => ShowGift(owner, true));
            // Task74 preserves the separate native Date singleton. The normal
            // absent-owner route returns0; an unimplemented coexistence must
            // not silently replace its actual hunger with0.
            callingDateFreeTime.BindProcess(session.ScriptProcess);
            callingDateFreeTime.ConfigureCallingDate(commands, () => scriptGlobalInputs.DatePresent == false
                ? (short)0 : throw new NotSupportedException("Calling Date cannot read the existing or unknown global Date hunger owner."));
            callingDateText = CreateLoverHomeTextScope();
            BindLoverCallingNameText(callingDateText, session.State, session.Progression.LoverMode, nameProfile);
            BindSceneCallingNameVoice(ref callingDateVoiceNames, callingDateText, session.State, session.Progression.LoverMode, nameProfile);
            callingDateText.SetAppointmentMap(session.Appointment.Spot);
            callingDateText.SetStageClock(LovePlusLoverDateStageRules.Clock.FromDateTime(session.ExecutionClock));
            LovePlusLoverItemSession.Register(commands);
            LovePlusLoverItemSession.AttachForDate(runtime, session.Progression.LoverMode.Inventory,
                LovePlusLoverDateStageRules.Clock.FromDateTime(session.ExecutionClock));
            LovePlusLoverFoodTextCommands.Configure(commands, callingDateText.SetNativeSlot, runtime: runtime);
            LovePlusLoverFoodSession.Register(commands);
            var foodSession = new LovePlusLoverFoodSession(session.ExecutionClock,
                storyModeSession.LoverCurrentDay.ElapsedDays, () => runtime.ScriptBackground);
            foodSession.BindCookingOwners(() => (uint)session.Progression.LoverMode.GirlId,
                session.Progression.LoverMode.Inventory);
            LovePlusLoverFoodSession.Attach(runtime, foodSession);
            callingDateFoodManager = new LovePlusLoverFoodManagerState(session.Progression.LoverMode.Inventory,
                (uint)session.Progression.LoverMode.GirlId,
                manager => PresentLoverDateFood(manager, true), manager => PresentLoverDateFood(manager, false),
                () => { }, includeMenuResultKey: true, recipeMenuBank: EnsureLoverHomeRecipeMenu());
            callingDateFoodManager.Configure(commands, runtime);
            LovePlusFoodDrawCommands.BindProcessOwners(runtime, session.Progression.LoverMode, runtime.GameState);
            callingDateFoodManager.BindRecipeMenuTextSlots(callingDateText.SetNativeSlot);
            callingDateFoodManager.BindRegisteredLoadWait(CreateRegisteredFoodLoadWait);
            callingDateFoodKvs = LovePlusProcessKvsCommands.WaitForProcess(runtime);
            callingDateFoodKvs.Configure(commands, runtime);
            callingDateFoodKvs.BindRegisteredWait(CreateRegisteredFoodKvsWait);
            commands.CompatibilityFallbackApplied += (_, fallback) =>
                throw new NotSupportedException("见面仍缺少原指令的宿主：" + fallback.FunctionId);
        }

        private bool TryCompleteCallingDate()
        {
            if (activePlayMode != DemoPlayMode.CallingDate || callingDateSession == null) return false;
            if (!callingDateAdvancing)
            {
                callingDateAdvancing = true;
                StartCoroutine(CompleteCallingDate());
            }
            return true;
        }

        private GiftSelectionBinding callingDateGiftBinding;

        private LovePlusGiftSelectionPanel callingDateGiftUi;

        private void ShowCallingDateGifts(LovePlusLoverCallingDateSession owner,
            Func<bool> current, Action completed, Action<int?> submit = null)
        {
            HideCallingDateGifts();
            callingDateGiftBinding = submit != null ? loverGiftSelection : null;
            LovePlusGiftSelectionPanel panel = null;
            panel = new LovePlusGiftSelectionPanel(safeAreaRoot, uiFont, owner.GiftCandidates(),
                owner.Progression.LoverMode.Inventory,
                () => ReferenceEquals(callingDateGiftUi, panel) && current(), item =>
                {
                    if (!ReferenceEquals(callingDateGiftUi, panel) || !current()) return;
                    if (submit != null) submit(item); else owner.SelectGift(item);
                    HideCallingDateGifts();
                    completed();
                });
            callingDateGiftUi = panel;
            callingDateGiftPanel = panel.Root;
        }

        private void HideCallingDateGifts()
        {
            callingDateGiftBinding = null;
            var panel = callingDateGiftUi;
            callingDateGiftUi = null;
            callingDateGiftPanel = null;
            panel?.Dispose();
        }

        private IEnumerator CompleteCallingDate()
        {
            var owner = callingDateSession; var runtime = scenarioDriver.Runtime;
            yield return null;
            if (!ReferenceEquals(owner, callingDateSession) || !ReferenceEquals(runtime, scenarioDriver?.Runtime)) yield break;
            try
            {
                owner.CompleteReturn(LoverLocalNow);
                persistentSession.PublishCompletedCallingDate(owner, callingDateBaseline);
                RecreateStoryModeSession();
                scenarioRuntimeCompleted = scenarioRunSucceeded = true;
                StopOriginalScenario();
                var dateOwner = persistentSession;
                ShowLoverHome();
                StageCompanionDate(dateOwner, owner.ExecutionClock, "和你完成了一次见面");
            }
            catch (Exception error) { AbortCallingDate(error.ToString()); }
            finally { callingDateAdvancing = false; }
        }

        private bool AbortCallingDate(string detail)
        {
            if (activePlayMode != DemoPlayMode.CallingDate || callingDateSession == null) return false;
            StopOriginalScenario(); ReturnFromUnfinishedAppointment();
            loverHomeStatus.text = "见面尚未完成，预约和见面前的进度已保留。";
            Debug.LogError("LOVEPLUS_CALLING_DATE_FAILED: " + detail);
            return true;
        }

        private void StopCallingDateSession()
        {
            callingDateSession?.Photography?.RetireNativeGyroOwner();
            HideCallingDateGifts();
            callingDateFoodKvs?.Dispose(); callingDateFoodKvs = null;
            if (ReferenceEquals(subscribedFoodManager, callingDateFoodManager) && callingDateFoodManager != null)
            {
                loverDateFoodPresenter?.Dispose(); loverDateFoodPresenter = null;
                subscribedFoodManager = null;
            }
            callingDateFoodManager?.Dispose(); callingDateFoodManager = null;
            callingDateFreeTime?.Dispose(); callingDateFreeTime = null;
            callingDatePanel?.Dispose(); callingDatePanel = null;
            callingDateText?.Dispose(); callingDateText = null;
            ReleaseSceneCallingNameVoice(ref callingDateVoiceNames);
            callingDateSession?.Dispose();
            callingDateSession = null; callingDateCasual = null; callingDateBaseline = null; callingDateAdvancing = false;
            if (callingDateExit != null) { callingDateExit.SetActive(false); Destroy(callingDateExit); callingDateExit = null; }
        }
    }
}
