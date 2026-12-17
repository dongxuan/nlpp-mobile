using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private const uint StoryRecoveryTransitionMilliseconds = 1000;
        private const string StoryRecoveryResponseTicket = "reset-penalty:response";

        private IEnumerator PlayStoryRecovery(LovePlusPersistentSession.StorySessionReview review,
            Action<bool> finish)
        {
            LovePlusLoadedScenario loaded = null;
            Exception failure = null;
            Task<LovePlusLoadedScenario> load = null;
            var entered = false;
            var completed = false;
            try
            {
                BeginScriptBankPreparation();
                while (!scriptBankPreparation.IsCompleted) yield return null;
                if (EnsureScriptBankCatalogLoaded())
                {
                    var scan = scriptBankScan;
                    var catalog = scriptBankCatalog;
                    load = Task.Run(() =>
                    {
                        var scene = LovePlusScenarioPlayerLoader.LoadRoute(scan, catalog, review.SceneToken);
                        LovePlusScenarioPlayerLoader.PrepareStaticDependencies(scene, scan, catalog,
                            (ushort)review.SceneToken);
                        return scene;
                    });
                    while (!load.IsCompleted) yield return null;
                    try { loaded = load.GetAwaiter().GetResult(); }
                    catch (Exception error) { failure = error; }
                }

                // Title preview can belong to another slot. Warm the selected girl's GLB
                // before hiding FileSelect, since ConfigureOpeningCharacter loads synchronously.
                if (loaded != null && review.SceneGirl >= 0 && review.SceneGirl < OpeningCharacterResources.Length)
                {
                    var request = LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(
                        OpeningCharacterResources[review.SceneGirl]);
                    while (!request.isDone) yield return null;
                    if (request.asset == null)
                    {
                        failure = new InvalidOperationException("Recovery character could not be loaded.");
                        loaded = null;
                    }
                }

                if (loaded != null)
                {
                    // The title holds the load while the scenario catalog is prepared. Cover the
                    // world before exposing the new host. The script owns the subsequent reveal.
                    screenPresentation.Fade(true, 1, 1);
                    entered = true;
                    Task motions = null;
                    try
                    {
                        SetPrimaryPanelsInactive();
                        saveSelectForegroundRoot.SetActive(false);
                        fullBleedBackdrop.SetActive(false);
                        activePlayMode = DemoPlayMode.StoryRecovery;
                        RefreshScenarioChromeVisibility();
                        activeScenarioState = ScenarioGameState.FromSnapshot(
                            persistentSession.ScenarioState.CaptureSnapshot());
                        activeOpeningProfile = new LovePlusOpeningProfileState();
                        var firstPerson = persistentSession.Progression.OpeningProfile.FirstPersonStyle;
                        if (firstPerson is 0 or 1) activeOpeningProfile.SetFirstPersonStyle((uint)firstPerson);
                        RefreshDialogueTextResolver();
                        ConfigureStoryFashionContext();
                        fashionPresentation.ResetAllCharacters();
                        ConfigureOpeningCharacter(review.SceneGirl);
                        backgroundPresentation.ConfigureRuntimeContext(
                            LovePlusDemoStoryFlow.OpeningBackgroundContextMask(ResolveScenarioSeason()));
                        backgroundPresentation.SetBackground(11105, 0);
                        backgroundPresentation.SetSecondaryBackground(11105);
                        backgroundPresentation.SetBackgroundVisible(true);
                        scenarioSessionActive = true;
                        scenarioRuntimeCompleted = false;
                        scenarioAdvanceRequested = false;
                        motions = scenarioFashionSession.PrepareScenarioMotionsAsync(loaded.ScenarioObject);
                    }
                    catch (Exception error) { failure = error; }

                    if (motions != null)
                    {
                        while (!motions.IsCompleted) yield return null;
                        try
                        {
                            motions.GetAwaiter().GetResult();
                            var commands = CreateScriptBankScenarioCommands(loaded.Presentations, loaded.Entry.script, false);
                            ConfigureStoryRecoveryResponses(commands);

                            var driver = gameObject.AddComponent<ScenarioRuntimeDriver>();
                            scenarioDriver = driver;
                            driver.Initialize(activeScenarioState, commands,
                                new SceneDataPresentationDispatchHandler(loaded.Presentations, scenarioPresentation),
                                loaded.Scripts, new ScenarioTicketCompletionSet(scenarioPresentation, audioPresentation,
                                    touchPresentation, backgroundPresentation, eventSpritePresentation, screenPresentation,
                                    AllPresentationBarrier));
                            driver.Suspended += ticket =>
                            {
                                if (ticket.Label != StoryRecoveryResponseTicket) return;
                                try
                                {
                                    PresentStoryRecoveryResponse(ticket.Payload, value =>
                                    {
                                        if (!ReferenceEquals(scenarioDriver, driver) ||
                                            !ReferenceEquals(driver.Runtime.PendingTicket, ticket)) return;
                                        try { driver.ResumePending(value); }
                                        catch (Exception error) { failure = error; }
                                    });
                                }
                                catch (Exception error) { failure = error; }
                            };
                            driver.Completed += _ => completed = true;
                            driver.Faulted += error => failure = error;
                            saveSlotLoadingHold?.Dispose();
                            saveSlotLoadingHold = null;
                            Debug.Log($"LOVEPLUS_STORY_RECOVERY_SCENE: girl={review.SceneGirl}, token=0x{review.SceneToken:x16}");
                            driver.StartScenario(loaded.ScenarioObject, (ushort)review.SceneToken);
                        }
                        catch (Exception error) { failure = error; }
                        while (!completed && failure == null) yield return null;
                        if (completed)
                        {
                            foreach (var flag in LovePlusStorySessionRecovery.AllPenaltySeenFlags)
                            {
                                if (activeScenarioState.ReadBitFlag(flag) != 0)
                                    persistentSession.ScenarioState.WriteBitFlag(flag, 1);
                            }
                            screenPresentation.Fade(true, 1, StoryRecoveryTransitionMilliseconds);
                            while (screenPresentation.IsFading) yield return null;
                        }
                    }
                }
            }
            finally
            {
                if (entered)
                {
                    dialoguePresenter.HideScenarioContent();
                    StopOriginalScenario(preserveScheduledExecution: true);
                    activePlayMode = DemoPlayMode.Story;
                    RefreshScenarioChromeVisibility();
                }
            }
            if (!completed)
            {
                RestoreStoryRecoveryFileSelect();
                ShowStoryRecoveryLoadError("暂时无法播放这段剧情。请检查游戏资源后重试。", failure);
            }
            finish(completed);
        }

        private static void ConfigureStoryRecoveryResponses(NativeCommandRegistry commands)
        {
            var group = 0u;
            commands.Register(651, context =>
            {
                group = context.RequireArgument(1);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(656, _ => ScenarioCommandResult.Suspended(
                new ScenarioAsyncTicket(ScenarioTicketKind.Platform, group, StoryRecoveryResponseTicket)), replace: true);
        }

        private void PresentStoryRecoveryResponse(uint group, Action<uint> finish)
        {
            // The original result recorder uses 1 for the requested words and 0xff for
            // no recognition. Returning either result lets the script own the reaction.
            var reply = group switch
            {
                5 or 6 => "道歉",
                7 => "我最喜欢你",
                8 => "再次表达喜欢",
                _ => throw new ArgumentOutOfRangeException(nameof(group))
            };
            dialoguePresenter.ShowTextChoices(new[] { reply, "暂不回答" },
                index => finish(index == 0 ? 1u : 0xffu), keepDialogueVisible: true);
        }

        private void RestoreStoryRecoveryFileSelect()
        {
            if (saveSelectRoot.activeSelf) return;
            EnsureTitleStoryBackground();
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            saveSelectForegroundRoot.SetActive(true);
            saveSelectRoot.SetActive(true);
            saveSelectTransition.Open();
            RefreshSaveSelect();
            saveSelectNativeUi.Reset(SelectedSaveHasLover(), selectedSaveRetrospect);
        }

        private void ShowStoryRecoveryLoadError(string message, Exception exception)
        {
            saveInformationPanel.Clear();
            saveSlotInformationText.gameObject.SetActive(true);
            saveSlotInformationText.text = message;
            Debug.LogWarning("LOVEPLUS_STORY_RECOVERY_ENTRY_FAILED: " + (exception?.ToString() ?? message));
        }

        private bool TryContinueStorySession(LovePlusPersistentSession.StorySessionReview review)
        {
            try
            {
                persistentSession.ContinueStorySession(review);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is FormatException || exception is InvalidOperationException)
            {
                RestoreStoryRecoveryFileSelect();
                ShowStoryRecoveryLoadError("暂时无法继续此存档。请重试。", exception);
                return false;
            }
        }
    }
}
