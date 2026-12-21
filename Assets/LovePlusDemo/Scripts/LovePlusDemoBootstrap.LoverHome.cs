using System;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private GameObject loverHomeRoot;
        private Text loverHomeStatus;
        private Text loverHomeDate;
        private Button loverSleepButton;
        private bool loverSleepDispatching;
        private LovePlusScreenTransition roomSleepTransition;
        private bool loverAppointmentAutoDispatching, loverAppointmentAutoAttempted, loverAppointmentAutoSuppressed;

        private void HideLoverHome()
        {
            HideLoverPasswordRewardNotice();
            if (loverHomeRoot != null) loverHomeRoot.SetActive(false);
        }

        private static readonly Unity.Profiling.ProfilerMarker LoverHomeShowMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Home.Show");
        private void ShowLoverHome() => ShowLoverHomeCore(suppressAutoDispatch: false);

        private void ShowLoverHomeCore(bool suppressAutoDispatch)
        {
            using var profile = LoverHomeShowMarker.Auto();
            if (dateTravelDebugOriginal != null && !dateTravelDebugStarting)
            {
                FinishDateTravelDebugTest();
                return;
            }
            if (IsSkipHome) { RenderSkipDay(); return; }
            if (!loverAppointmentAutoDispatching) loverAppointmentAutoAttempted = loverAppointmentAutoSuppressed;
            loverAppointmentAutoSuppressed = false;
            if (persistentSession.ScenarioState.ReadU8Flag(0x0400083b) != 0) { StartLoverTravel(); return; }
            storyModeSession.EnterLoverHome();
            ActivateCompanion(persistentSession);
            ObserveAudioHomeMap();
            HomeProcessPersonEyesOwner();
            var homePresentation = EnsureHomeScenePresentation();
            fashionPresentation?.SelectScriptItemMaskOwner(homePresentation.FashionManagerOwner);
            SetPrimaryPanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            if (loverHomeRoot == null) CreateLoverOriginalHome();
            EnsureLoverRoomShell();
            roomMenuTransition.Reset();
            loverHomeRoot.SetActive(true);
            string clockFailure = null;
            try { ObserveLoverHomeClock(); }
            catch (Exception exception) { clockFailure = exception.Message; }
            loverHomeNativeActionsAvailable = clockFailure == null;
            if (storyModeSession.LoverCurrentDay?.ObservedAt is DateTime observedAt)
            {
                audioPresentation?.PlayHomeMusic(LovePlusLoverHomeBgmResolver.ResolveSelector(observedAt));
                if (loverHomeNativeActionsAvailable) RefreshLoverHomeClockDeliveries(observedAt, deliverMail: true);
            }
            RefreshLoverHomeCurrentAction(storyModeSession.LoverCurrentDay?.ObservedAt ?? DateTime.Now);
            RefreshLoverHomePresentation();
            itemSpritePresenter?.SetSurfaceVisible(true);
            loverSleepButton.interactable = loverHomeNativeActionsAvailable;
            // The schedule is independent of the asynchronously imported SD.
            // Background diagnostics must never cover this card with raw errors.
            if (clockFailure != null) Debug.LogWarning("LOVEPLUS_HOME_CLOCK_PENDING: " + clockFailure);
            EnsureLoverHomeSd();
            if (!suppressAutoDispatch) ContinueLoverHome(clockFailure);
            if (!suppressAutoDispatch && clockFailure == null) CompanionDaily();
        }

        private void RefreshLoverHomeClockDeliveries(DateTime now, bool deliverMail)
        {
            // Let the delivery owner retire yesterday's queue before the
            // appointment check submits a fresh result.
            try
            {
                if (deliverMail) PollLoverResultMail(now);
                if (!profilePreviewOnly) SettleLoverHomeExpiredAppointment(now);
            }
            catch (Exception exception) { Debug.LogWarning("LOVEPLUS_HOME_DELIVERY_PENDING: " + exception); }
        }

        private void ContinueLoverHome(string clockFailure)
        {
            if (profilePreviewOnly) return;
            var sleep = persistentSession.Progression.LoverMode.CurrentSleep;
            if (TryShowLoverPasswordRewardNotice()) return;
            // Pending scripts are resumed by the normal story host.
            void ContinueHome()
            {
                if (sleep != null && !sleep.IsComplete && sleep.Pending == null)
                    StartLoverHomeSleep();
                else if (clockFailure == null)
                {
                    if (!TryDispatchLoverAutomaticAppointment() && !TryDispatchLoverHomeInterrupt()) DispatchLoverDueAction();
                }
            }
            if (!ShowQuestRewardNotice(loverHomeRoot, ContinueHome)) ContinueHome();
        }

        private void ReturnFromUnfinishedAppointment()
        {
            //The mobile Back action discards its private transaction. Keep this
            //Home visit usable; opening and returning from a page retries the
            //original pending appointment without altering its timestamp/status.
            loverAppointmentAutoSuppressed = true;
            ShowLoverHome();
        }

        private bool TryDispatchLoverAutomaticAppointment()
        {
            if (skipSession != null) return false;
            //4da218 runs only while the Home task is idle. A failed start may
            //reopen Home; guard that nested entry without consuming the record.
            if (loverAppointmentAutoDispatching || loverAppointmentAutoAttempted || applicationPaused || profilePreviewOnly ||
                scenarioSessionActive || startupSequence?.IsLoading == true || roomMenuTransition.IsPlaying ||
                loverSaveDialog?.IsVisible == true || settingsOverlay?.IsVisible == true ||
                loverHomeRoot?.activeInHierarchy != true || !loverHomeNativeActionsAvailable ||
                loverDateSession != null || callingDateSession != null ||
                IsLoverIncomingTelephoneRinging ||
                loverIncomingTelephoneTransaction != null || loverTelephoneTransaction != null ||
                loverInvitationTransaction != null || loverCancellationTransaction != null ||
                persistentSession.Progression.LoverMode.IsActive != true ||
                !LovePlusLoverDateDispatch.ShouldAutoRequestAppointment(
                    persistentSession.Progression.LoverMode.Appointments, LoverLocalNow)) return false;
            loverAppointmentAutoAttempted = true;
            loverAppointmentAutoDispatching = true;
            try { StartLoverDate(); }
            finally { loverAppointmentAutoDispatching = false; }
            return true;
        }

        private void PlayRoomSleepTransition(GameObject room, Action sleep)
        {
            if (roomSleepTransition?.IsRunning == true) return;
            // The room owns the menus and HUD. Its shared backdrop is a sibling.
            // The presentation only runs for a visible room in Play Mode.
            if (!Application.isPlaying || room?.activeInHierarchy != true) { sleep(); return; }
            roomSleepTransition = canvas.GetComponent<LovePlusScreenTransition>() ??
                canvas.gameObject.AddComponent<LovePlusScreenTransition>();
            if (roomSleepTransition.IsRunning) return;
            var owner = persistentSession;
            var story = storyModeSession;
            room.SetActive(false);
            roomSleepTransition.PlaySleep(() =>
            {
                if (room == null || !ReferenceEquals(persistentSession, owner) ||
                    !ReferenceEquals(storyModeSession, story)) return;
                // Restore the room behind the cover so a failure or a night with
                // no story can reveal the original room with its feedback.
                room.SetActive(true);
                roomMenuTransition.Reset();
                sleep();
            }, () => startupSequence?.IsLoading != true);
        }

        private void PlayLoverSleepFromCompact() =>
            PlayRoomMenuExit(() => PlayRoomSleepTransition(loverHomeRoot, StartLoverHomeSleep));

        private void StartLoverHomeSleep()
        {
            if (loverSleepDispatching) return;
            loverSleepDispatching = true;
            try
            {
                var previous = persistentSession.Progression.LoverMode.CurrentSleep;
                ObserveLoverHomeClock();
                var date = previous != null && !previous.IsComplete ? previous.Date :
                    storyModeSession.LoverCurrentDay.ObservedAt.Value;
                if (!TryCreateLoverSleepResolver(date, out var resolve, out var reason))
                {
                    loverHomeStatus.text = "暂时无法开始睡前剧情：" + reason;
                    return;
                }
                var selected = storyModeSession.BeginOrContinueLoverSleep(date, resolve);
                if (selected != null) StartScheduledStoryEvent(selected);
                else
                {
                    RefreshLoverHomeSecondary(date, minuteRefresh: true);
                    RefreshLoverHomeNativeAvailability(date);
                    RefreshRoomBackground();
                    loverHomeStatus.text = "今晚的睡前剧情已结束。\n\n日期随设备时间更新，可在日程中安排行动。";
                }
            }
            catch (Exception exception)
            {
                loverHomeStatus.text = "睡前剧情尚未开始，进度已保留。\n" + exception.Message;
                Debug.LogWarning("LOVEPLUS_LOVER_SLEEP_RETRY: " + exception.Message);
            }
            finally { loverSleepDispatching = false; }
        }
    }
}
