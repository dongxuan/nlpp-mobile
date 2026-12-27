using System;
using System.Linq;
using System.Threading.Tasks;
using LovePlus.Scenario;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusLoverFoodMenuPanel loverDateFoodMenuPanel;
        private LovePlusLoverFoodPresenter loverDateFoodPresenter;
        private LovePlusLoverFoodManagerState subscribedFoodManager;

        private object ActiveLoverFoodOwner => activePlayMode == DemoPlayMode.LplusHome ? (object)lplusPendingScript :
            activePlayMode == DemoPlayMode.CallingDate ? (object)callingDateSession :
            activePlayMode == DemoPlayMode.LoverArchiveReplay && loverArchiveEvent != null ? (object)loverArchiveEvent :
            loverQuizActivity != null ? (object)loverQuizActivity :
            activePlayMode == DemoPlayMode.LoverDate ? loverDateSession : (object)scheduledInteraction;
        private void AbortActiveLoverFood(string detail)
        {
            if (activePlayMode == DemoPlayMode.LplusHome) lplusScriptRuntime?.ReportExternalFailure(new InvalidOperationException(detail));
            else if (activePlayMode == DemoPlayMode.CallingDate) AbortCallingDate(detail);
            else if (activePlayMode == DemoPlayMode.LoverArchiveReplay || loverQuizActivity != null) ShowScenarioFailure(detail);
            else AbortLoverDate(detail);
        }

        private async void PresentLoverDateFood(LovePlusLoverFoodManagerState value, bool initialize)
        {
            var owner = ActiveLoverFoodOwner;
            var runtime = scenarioDriver.Runtime;
            var ticket = value.PendingTicket;
            try
            {
                if (!ReferenceEquals(subscribedFoodManager, value))
                {
                    subscribedFoodManager = value;
                    value.TemporaryRequested += () => PresentLoverTemporaryFood(value);
                }
                if (loverDateFoodPresenter == null)
                    loverDateFoodPresenter = new LovePlusLoverFoodPresenter(originalCharacterCoordinateRoot,
                        startupContentScan?.Status == TaskStatus.RanToCompletion ? startupContentScan.Result : null, importBudget,
                        () => cameraPresentation.AcquireFullActivityFraming(
                            activePlayMode == DemoPlayMode.LplusHome
                                ? LovePlusCameraPresentationController.FullActivityFramingSource.LplusLunchBoxPresentation
                                : LovePlusCameraPresentationController.FullActivityFramingSource.LunchBoxPresentation));
                loverDateFoodPresenter.BindCharacter(() => scenarioFashionSession?.ActiveVisual);
                if (initialize) await loverDateFoodPresenter.InitializeAsync(value, ticket);
                else await loverDateFoodPresenter.ShowFoodsetAsync(value, ticket);
                if (ReferenceEquals(owner, ActiveLoverFoodOwner) && ReferenceEquals(runtime, scenarioDriver?.Runtime) &&
                    ReferenceEquals(runtime.PendingTicket, ticket)) scenarioDriver.ResumePending(value.ResumeValue);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (ReferenceEquals(owner, ActiveLoverFoodOwner) && ReferenceEquals(runtime, scenarioDriver?.Runtime))
                    AbortActiveLoverFood(error.ToString());
            }
        }

        private async void PresentLoverTemporaryFood(LovePlusLoverFoodManagerState value)
        {
            var owner = ActiveLoverFoodOwner;
            var runtime = scenarioDriver.Runtime;
            var ticket = value.PendingTicket;
            try
            {
                if (loverDateFoodPresenter == null) throw new InvalidOperationException("Original food resources have not initialized.");
                await loverDateFoodPresenter.ShowTemporaryAsync(value, ticket, () => scenarioFashionSession?.ActiveVisual);
                if (ReferenceEquals(owner, ActiveLoverFoodOwner) && ReferenceEquals(runtime, scenarioDriver?.Runtime) &&
                    ReferenceEquals(runtime.PendingTicket, ticket)) scenarioDriver.ResumePending();
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (ReferenceEquals(owner, ActiveLoverFoodOwner) && ReferenceEquals(runtime, scenarioDriver?.Runtime)) AbortActiveLoverFood(error.ToString());
            }
        }

        private void ShowLoverDateFoodMenu(LovePlusLoverFoodMenuSession menu)
        {
            loverDateFoodMenuPanel?.Dispose();
            var owner = loverDateSession;
            loverDateFoodMenuPanel = CreateLoverFoodMenuPanel(menu, () => ReferenceEquals(loverDateSession, owner),
                panel => { if (ReferenceEquals(loverDateFoodMenuPanel, panel)) loverDateFoodMenuPanel = null; },
                loverDateFreeTimePanel?.Meal);
            loverDateExit?.transform.SetAsLastSibling();
        }

        private LovePlusLoverFoodMenuPanel CreateLoverFoodMenuPanel(LovePlusLoverFoodMenuSession menu,
            Func<bool> currentOwner, Action<LovePlusLoverFoodMenuPanel> retired, LovePlusDateMeal meal = null)
        {
            var runtime = scenarioDriver.Runtime;
            var ticket = menu.PendingTicket;
            var text = LovePlusFriendMailTextCatalog.LoadFromResources();
            LovePlusLoverFoodMenuPanel panel = null;
            bool Current() => currentOwner() && ReferenceEquals(scenarioDriver?.Runtime, runtime) && menu.OwnsProcess(runtime);
            void Retire() { panel?.Dispose(); retired(panel); }
            panel = new LovePlusLoverFoodMenuPanel(safeAreaRoot, uiFont, menu.Candidates,
                food => text.Resolve(0x6300, food), food => menu.Price(food),
                food => Current() && menu.CanPurchase(food), food =>
                {
                    if (!Current() || !menu.TryComplete(ticket, food)) return false;
                    if (meal != null) OptionalFact(() => meal.Purchased(CompanionText(text.Resolve(0x6300, food), 40)));
                    Retire();
                    return true;
                }, () => menu.Balance, food => text.Resolve(0x6301, food), menu.Category, cancel: () =>
                {
                    if (!Current() || !menu.TryCancel(ticket)) return;
                    meal?.MenuCancelled();
                    Retire();
                }, highlight: name => meal?.Highlight(name) == true, suggestion: meal?.Personal == true);
            LovePlusUiOverlayLayer.BindScreenFade(panel.Root,
                () => screenPresentation != null ? screenPresentation.OverlayAlpha : 0f);
            runtime.ExecutionCompleted += (_, steps) => Retire();
            runtime.ExecutionFaulted += error => Retire();
            return panel;
        }
    }
}
