using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusLplusHomeSession lplusHomeSession;
        private IDisposable lplusAppearanceMode;
        private LovePlusLplusHomePanel lplusHomePanel;
        private Coroutine lplusHomeCoroutine;
        private bool lplusHomeStopping;
        private bool lplusOwnsAudio, lplusPreviousSeMute, lplusPreviousEnvironmentMute;
        private LovePlusFriendConditionDatabase lplusConditions;
        private LovePlusLoverCalendar lplusCalendar;
        private LovePlusLplusObjectSelector.Selection lplusObjectSelection;
        private Coroutine lplusScriptCoroutine;
        private LovePlusLplusPresentation.Motion lplusActivityMotion;
        private double lplusMotionDeadline;
        private LovePlusLplusSceneObjectPresenter lplusSceneObjects;
        private IDisposable lplusActivityFraming;
        private LovePlusScreenTransition lplusTransition;
        private UnityEngine.UI.Image lplusReturnSurface;
        private Coroutine lplusEntryCoroutine, lplusReturnCoroutine;
        private bool lplusEntering, lplusEntryRevealed, lplusPreserveTransition, lplusOwnsTransition, lplusOwnsCheckpoint;
        private ScenarioObjectIr cachedTripDreamCheckObject;
        private bool cachedTripDreamCheckResult;

        private bool CurrentScenarioUsesTripDream
        {
            get
            {
                var obj = scenarioDriver?.Runtime?.CurrentScenarioObject;
                if (obj == null) return false;
                if (!ReferenceEquals(obj, cachedTripDreamCheckObject))
                {
                    cachedTripDreamCheckObject = obj;
                    cachedTripDreamCheckResult = ScenarioObjectContainsNativeFunction(obj, 1121L);
                }
                return cachedTripDreamCheckResult;
            }
        }

        private static bool ScenarioObjectContainsNativeFunction(ScenarioObjectIr obj, long functionId)
        {
            if (obj?.blocks == null) return false;
            for (var i = 0; i < obj.blocks.Length; i++)
            {
                var ops = obj.blocks[i]?.operations;
                if (ops == null) continue;
                for (var j = 0; j < ops.Length; j++)
                {
                    var op = ops[j];
                    if (op != null && op.function_id == functionId &&
                        string.Equals(op.op, "call_native", StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        private bool LplusOwnsChrome => activePlayMode == DemoPlayMode.LplusHome && lplusHomeSession != null;
        private bool TravelDreamHidesChrome =>
            travelDreamSession?.Created == true ||
            screenPresentation?.HasActiveMiniDream == true ||
            CurrentScenarioUsesTripDream;
        private void RefreshScenarioChromeVisibility()
        {
            foreach (var widgets in scenarioHudInstances)
            {
                var dialogueOnly = GalleryReplayOwnsDialogue || activePlayMode == DemoPlayMode.StoryRecovery || TravelDreamHidesChrome;
                var visible = !LplusOwnsChrome && aiPanel == null && !(dialogueOnly && widgets == dialogueHud);
                if (widgets.TopBarRoot != null)
                    widgets.TopBarRoot.SetActive(visible);
                if (widgets.StatusBarRoot != null)
                    widgets.StatusBarRoot.SetActive(visible);
            }
        }
#if UNITY_EDITOR
        private Func<DateTime> lplusEditorClock;
        private Func<Task, Task> lplusEditorScriptPreparation;
        private Action lplusEditorStopped;
        private Action lplusEditorHomeReady;
#endif
        private DateTime ReadLplusClock()
        {
#if UNITY_EDITOR
            if(lplusEditorClock!=null)return lplusEditorClock();
#endif
            return LoverLocalNow;
        }
        private sealed class LplusScriptWait : LovePlusLplusHomeSession.IWait
        {
            public bool Finished;
            public bool Loading = true;
            public Exception Failure;
            public Task TableLoad;
            public LovePlusLoverFoodManagerState FoodManager;
            public LovePlusFoodInputSession FoodInput;
            public LovePlusProcessKvsWait FoodKvs;
            public readonly LovePlusLplusHomeSession Owner;
            public readonly DateTime Clock;
            public readonly byte Mode;
            public LplusScriptWait(LovePlusLplusHomeSession owner, DateTime clock, byte mode)
            { Owner = owner; Clock = clock; Mode = mode; }
            public bool Complete { get { if (Failure != null) throw Failure; return Finished; } }
        }
        private sealed class LplusWait : LovePlusLplusHomeSession.IWait
        {
            private readonly Func<bool> complete;
            public LplusWait(Func<bool> complete) { this.complete = complete ?? throw new ArgumentNullException(nameof(complete)); }
            public bool Complete => complete();
        }
        private void StartLplusHome()
        {
            if(lplusHomeSession!=null || lplusEntering)return;
            lplusTransition=LovePlusScreenTransition.ForCanvas(canvas);
            if(lplusTransition.IsRunning)return;
            lplusEntering=true;lplusOwnsTransition=true;
            lplusEntryCoroutine=StartCoroutine(EnterLplusHomeCovered());
        }
        private IEnumerator EnterLplusHomeCovered()
        {
            lplusTransition.Cover();
            while(!lplusTransition.IsCovered)yield return null;
            lplusEntryCoroutine=null;lplusEntering=false;
            StartLplusHomeCovered();
        }
        private void StartLplusHomeCovered()
        {
            try
            {
                if(!EnsureScriptBankCatalogLoaded())throw new InvalidOperationException("交流剧情资源尚未就绪。");
                ObserveLoverHomeClock();
                var lover=persistentSession.Progression.LoverMode;
                if(!lover.IsActive)throw new InvalidOperationException("尚未进入恋人模式。");
                persistentSession.BeginLplusHomeCheckpoint();
                lplusOwnsCheckpoint=true;
                activePlayMode=DemoPlayMode.LplusHome;activeScenarioState=persistentSession.ScenarioState;
                activeOpeningProfile=persistentSession.Progression.OpeningProfile;
                LovePlusLplusHomeSession.InitializeFirstPortableEntry(activeScenarioState);
                PrepareLplusSharedUpgrade();
                new LovePlusLoverSpecialItemState(activeScenarioState).InitializePortableEnabledBank();
                lplusConditions=LovePlusFriendConditionDatabase.LoadFromResources();
                lplusCalendar=new LovePlusLoverCalendar(persistentSession.StoryMode.Profile,
                    persistentSession.Progression.ProfileConfessionDate,lover.GirlId);
                var texts=LovePlusFriendMailTextCatalog.LoadFromResources();
                lplusHomePanel=new LovePlusLplusHomePanel(safeAreaRoot,uiFont,(category,id)=>category==0x4000?texts.Resolve(0x4000,id):category==0x9600?texts.Resolve(0x9600,id):category==0x11?texts.Resolve(0x1900,LovePlusLplusPresentation.GuideTextIndex(category,id)):texts.Resolve(0x1901,LovePlusLplusPresentation.DialogTextIndex(category,id)),
                    ()=>{if(lplusHomeSession?.CanEndConversation==true)lplusHomeSession.RequestEndConversation();
                        else lplusHomeSession?.RequestExit();},null,()=>lplusHomeSession?.RequestTools(),canvas.transform,
                    ()=>persistentSession.Progression.FriendMode.Communications.UnreadCount>0,
                    ()=>IsLoverIncomingTelephoneRinging);
                lplusHomeSession=CreateLplusHomeSession();
                alpOffered = false;
                OfferMeeting(lplusHomePanel.Root, false);
                RefreshScenarioChromeVisibility();
                fashionPresentation.SelectScriptItemMaskOwner(EnsureHomeScenePresentation().FashionManagerOwner);
                BindLplusConversation(lplusHomeSession);
                lplusAppearanceMode = fashionPresentation.BeginActivityAppearanceMode((uint)lover.GirlId, 2);
                lplusPreviousSeMute=audioPresentation.IsModeMuted(ScenarioAudioBus.SoundEffect);
                lplusPreviousEnvironmentMute=audioPresentation.IsModeMuted(ScenarioAudioBus.Environment);
                lplusOwnsAudio=true;ApplyLplusAudioSettings();
                loverHomeRoot.SetActive(false);roomRoot.SetActive(false);characterRoot.SetActive(true);
                //L+ owns a 3D scene. The shared room-page background renders
                //above it; ShowLoverHome restores that environment on return.
                loverRoomShellRoot?.SetActive(false);
                //The common transition is already fully white before any actor
                //can publish. Its first Reveal follows PrepareAppearance's gate.
                lplusEntryRevealed=false;
                fullBleedBackdrop.SetActive(false);backgroundPresentation.SetBackgroundVisible(true);
                scenarioSessionActive=true;scenarioRuntimeCompleted=false;ConfigureStoryFashionContext();
                lplusHomeCoroutine=StartCoroutine(RunLplusHome());
            }
            catch(Exception error)
            {
                ReturnLplusHome("暂时无法进入 L+："+error.Message);
                Debug.LogWarning("LOVEPLUS_LPLUS_START_FAILED: "+error);
            }
        }

        private LovePlusLplusHomeSession CreateLplusHomeSession()
        {
            var lover = persistentSession.Progression.LoverMode;
            return new LovePlusLplusHomeSession(lover.GirlId, activeScenarioState, new LplusHost(this), ReadLplusClock,
                BuildLplusTimetable, QueryLplusVoices, bound => (int)activeScenarioState.NextRandom((uint)bound),
                SeedLplusRandom, () => ((uint)lover.CharacterType.Value, (short)lover.Feeling.Value),
                persistentSession.StoryMode.Profile);
        }
        private IEnumerator RunLplusHome()
        {
            var session=lplusHomeSession;
            while(ReferenceEquals(session,lplusHomeSession))
            {
                if (meetingPanel != null && meetingChannel == "爱相随") { yield return null; continue; }
                Exception failure=null;
                try
                {
                    session.Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f)); TickLplusActivityMotion(); lplusHomePanel.Refresh(session);
                    if (lplusChatButton != null) lplusChatButton.SetActive(session.CanExit && session.Current.Mode == 0 &&
                        lplusEntryRevealed && lplusPendingScript == null && lplusToolsPanel?.Root?.activeSelf != true);
                    if (!alpOffered && lplusChatButton != null && lplusChatButton.activeInHierarchy &&
                        scenarioFashionSession?.HasVisiblePublishedAppearance == true && !scenarioFashionSession.IsAppearanceLoading &&
                        !scenarioFashionSession.IsMotionStartPending && !applicationPaused && Application.isFocused)
                    {
                        alpOffered = true;
                        if (companionOptions.AlpAuto.Count > 0 && FormalLink(companionOptions.AlpAuto) != null)
                            lplusChatButton.GetComponent<LovePlusTexturedButton>().onClick.Invoke();
                    }
                    var idleInteractive = (session.CanTouchKeywords && lplusHomePanel.HasReplyBubbles) ||
                        ((session.CanExit || session.CanEndConversation || session.CanOpenTools) &&
                         scenarioDriver?.Runtime?.Status is not (ScenarioRuntimeStatus.Running or ScenarioRuntimeStatus.Suspended));
                    if (idleInteractive && dialogueRoot.activeSelf)
                        dialoguePresenter.HideScenarioContent();
                    lplusToolsPanel?.Refresh();
                }
                catch(Exception error){failure=error;}
                if(failure!=null)
                { Debug.LogError("LOVEPLUS_LPLUS_FAILED: "+failure);ReturnLplusHome("交流暂时中断："+failure.Message);yield break; }
                if(session.Complete)
                {
                    persistentSession.CompleteEvent(false);persistentSession.CommitScheduledEventCheckpoint();
                    lplusOwnsCheckpoint=false;
                    ReturnLplusHome(); yield break;
                }
                yield return null;
            }
        }
        private void StopLplusHome()
        {
            if(lplusHomeStopping)return;
            lplusHomeStopping=true;
            if (meetingChannel == "爱相随") EndMeeting();
            lplusChatButton = null;
            var framing=lplusActivityFraming;lplusActivityFraming=null;
            try
            {
                if(!lplusPreserveTransition && (lplusOwnsTransition || lplusEntryCoroutine!=null || lplusReturnCoroutine!=null))
                {
                    var ownsCover=lplusOwnsTransition || lplusEntryCoroutine!=null ||
                        (lplusReturnSurface!=null && ReferenceEquals(lplusTransition.Surface,lplusReturnSurface));
                    if(lplusEntryCoroutine!=null)StopCoroutine(lplusEntryCoroutine);
                    if(lplusReturnCoroutine!=null)StopCoroutine(lplusReturnCoroutine);
                    lplusEntryCoroutine=lplusReturnCoroutine=null;
                    if(ownsCover)lplusTransition?.Cancel();
                }
                lplusOwnsTransition=false;
                lplusEntering=false;lplusEntryRevealed=false;
                if(lplusHomeSession!=null)scenarioFashionSession?.SetAutomaticMotionReturn(true);
                if(lplusHomeCoroutine!=null){StopCoroutine(lplusHomeCoroutine);lplusHomeCoroutine=null;}
                if(lplusScriptCoroutine!=null){StopCoroutine(lplusScriptCoroutine);lplusScriptCoroutine=null;}
                RetireLplusScriptContext();
                if (lplusHomeSession != null) fashionPresentation.SelectScriptItemMaskOwner(null);
                fashionPresentation?.ClearLplusActivityProps();
                lplusHomeSession?.Dispose();lplusHomeSession=null;
                RefreshScenarioChromeVisibility();
                lplusProcessWeather=null;lplusReadingMonth=null;
                lplusAppearanceMode?.Dispose(); lplusAppearanceMode = null;
                lplusLegacy?.Dispose();lplusLegacy=null;
                if(lplusOwnsAudio)
                {
                    audioPresentation.SetModeMuted(ScenarioAudioBus.SoundEffect,lplusPreviousSeMute);
                    audioPresentation.SetModeMuted(ScenarioAudioBus.Environment,lplusPreviousEnvironmentMute);
                    lplusOwnsAudio=false;
                }
                lplusHomePanel?.Dispose();lplusHomePanel=null;
                lplusToolsPanel?.Dispose();lplusToolsPanel=null;
                lplusTableTask?.Dispose();lplusTableTask=null;
                ClearLplusCameraTableGate();
                lplusSceneObjects?.Dispose();lplusSceneObjects=null;
                framing?.Dispose();
                var rollbackLplusCheckpoint=lplusOwnsCheckpoint;
                lplusOwnsCheckpoint=false;
                if(rollbackLplusCheckpoint && persistentSession?.RollbackScheduledEventCheckpoint()==true)
                    RecreateStoryModeSession();
                if(activePlayMode==DemoPlayMode.LplusHome)
                    activePlayMode=DemoPlayMode.Story;
#if UNITY_EDITOR
                lplusEditorStopped?.Invoke();
#endif
            }
            finally
            {
                try{framing?.Dispose();}
                finally{lplusHomeStopping=false;}
            }
        }
        private void ReturnLplusHome(string status = null)
        {
            if(lplusReturnCoroutine==null)lplusReturnCoroutine=StartCoroutine(ReturnLplusHomeCovered(status));
        }
        private IEnumerator ReturnLplusHomeCovered(string status)
        {
            UnityEngine.UI.Image ownedSurface=null;
            try
            {
                while(lplusTransition.IsAnimating)yield return null;
                lplusTransition.Cover();
                while(!lplusTransition.IsCovered)yield return null;
                ownedSurface=lplusReturnSurface=lplusTransition.Surface;
                lplusPreserveTransition=true;
                try
                {
                    StopOriginalScenario();ShowLoverHome();
                    if(status!=null)loverHomeStatus.text=status;
#if UNITY_EDITOR
                    lplusEditorHomeReady?.Invoke();
#endif
                }
                finally{lplusPreserveTransition=false;}
                lplusTransition.Reveal();
                while(ReferenceEquals(lplusTransition.Surface,ownedSurface))yield return null;
            }
            finally
            {
                lplusPreserveTransition=false;
                if(ownedSurface!=null && ReferenceEquals(lplusTransition.Surface,ownedSurface))lplusTransition.Cancel();
                lplusReturnSurface=null;
                lplusReturnCoroutine=null;
            }
        }
        private void ApplyLplusAudioSettings()
        {
            var disabled=!lplusHomeSession.Settings.EffectsEnabled;
            audioPresentation.SetModeMuted(ScenarioAudioBus.SoundEffect,disabled || lplusPreviousSeMute);
            audioPresentation.SetModeMuted(ScenarioAudioBus.Environment,disabled || lplusPreviousEnvironmentMute);
        }
        private void ApplyLplusActivityMotion(LovePlusLplusPresentation.Motion motion, bool continuation = false)
        {
            lplusActivityMotion=motion;
            //1f48c8 starts without blending;1f4b58 uses1000ms for the next
            //descriptor. The script opcode's default1000 is not the first call.
            var selector=(uint)motion.NativeMotion;
            scenarioFashionSession.PlayMotion(selector,false,new[]{0u,continuation?1000u:0u,selector});
            var lover=persistentSession.Progression.LoverMode;
            var level=LovePlusFriendModeNativeRules.GirlFeelingFiveLevel((int)lover.CharacterType.Value,(int)lover.Feeling.Value);
            var face=LovePlusLplusPresentation.SelectFace(motion,level,bound=>(int)activeScenarioState.NextRandom((uint)bound));
            if(face.HasValue)scenarioFashionSession.ApplyFace(face.Value,false);
            lplusMotionDeadline=motion.DurationSeconds==0?double.PositiveInfinity:Time.realtimeSinceStartupAsDouble+motion.DurationSeconds;
        }

        private void TickLplusActivityMotion()
        {
            if(lplusHomeSession?.Current.Mode!=0||lplusActivityMotion==null||
                (lplusHomeSession.NativeState!=9&&lplusHomeSession.NativeState!=10))return;
            if(scenarioDriver?.Runtime?.Status==ScenarioRuntimeStatus.Running||scenarioDriver?.Runtime?.Status==ScenarioRuntimeStatus.Suspended)return;
            if(scenarioFashionSession.IsAppearanceLoading||scenarioFashionSession.IsMotionStartPending)return;
            if(double.IsPositiveInfinity(lplusMotionDeadline)?!scenarioFashionSession.PollMotionCompletion(true):
                Time.realtimeSinceStartupAsDouble<lplusMotionDeadline)return;
            ApplyLplusActivityMotion(LovePlusLplusPresentation.Advance(lplusActivityMotion,
                bound=>(int)activeScenarioState.NextRandom((uint)bound)),true);
        }

        private LovePlusLplusHomeSession.IWait BeginLplusScript(LovePlusLplusHomeSession.Context context, ulong token, DateTime clock)
        {
            if (lplusTableTask != null) lplusTableTask.Release();
            else { ClearLplusCameraTableGate(); lplusSceneObjects?.Clear(); } //1f6d1c before the independent object VM.
            if (lplusPendingScript != null) throw new InvalidOperationException("L+ script is already active.");
            var pending = new LplusScriptWait(lplusHomeSession, clock, context.Mode);
            lplusPendingScript = pending; lplusScriptClock = clock;
            var coroutine = StartCoroutine(LoadLplusScript(context, token, pending));
            //StartCoroutine may finish synchronously when resources are cached.
            //Do not publish a completed loader as the next script's busy owner.
            if (IsCurrentLplusScript(pending) && pending.Loading) lplusScriptCoroutine = coroutine;
            return pending;
        }

        private IEnumerator LoadLplusScript(LovePlusLplusHomeSession.Context context, ulong token, LplusScriptWait pending)
        {
            if (!IsCurrentLplusScript(pending)) yield break;
            LovePlusLoadedScenario loaded=null; Task preparation=null;
            try
            {
                fashionPresentation.SetLplusActivityProps((uint)context.Girl,null);
                loaded=LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan,scriptBankCatalog,token);
                preparation=scenarioFashionSession.PrepareScenarioMotionsAsync(loaded.ScenarioObject);
#if UNITY_EDITOR
                if (lplusEditorScriptPreparation != null) preparation = lplusEditorScriptPreparation(preparation) ??
                    throw new InvalidOperationException("L+ Editor preparation gate returned no task.");
#endif
            }
            catch(Exception error){pending.Failure=error;}
            if(pending.Failure!=null){FailLplusScript(pending,pending.Failure);yield break;}
            while(IsCurrentLplusScript(pending) && !preparation.IsCompleted)yield return null;
            if (!IsCurrentLplusScript(pending)) yield break;
            try
            {
                preparation.GetAwaiter().GetResult();
                loaded.Presentations?.ResetPresentationCursors();
                var commands=CreateScriptBankScenarioCommands(loaded.Presentations,loaded.Entry.script,false);
                if(scenarioDriver!=null)
                {UnsubscribeScenarioDebugTrace();UnsubscribeScenarioDriver(scenarioDriver);Destroy(scenarioDriver);}
                scenarioDriver=gameObject.AddComponent<ScenarioRuntimeDriver>();
                scenarioDriver.Initialize(activeScenarioState,commands,loaded.Presentations==null?null:
                    new SceneDataPresentationDispatchHandler(loaded.Presentations,scenarioPresentation),loaded.Scripts,
                    new ScenarioTicketCompletionSet(scenarioPresentation,audioPresentation,touchPresentation,
                        backgroundPresentation,eventSpritePresentation,screenPresentation,AllPresentationBarrier));
                ConfigureLoverShopRuntime(commands);ConfigureLoverItemRuntime(commands);ConfigurePlayerActiveRuntime(commands);
                ConfigureLoverFoodRuntime(commands);ConfigureLoverQuizRuntime(commands);ConfigureLoverTelephoneRuntime(commands);
                ConfigureLoverScriptHistory(commands);
                BindLplusLegacyResources(commands);
                commands.CompatibilityFallbackApplied+=(_,fallback)=>throw new NotSupportedException("L+ command requires original owner: "+fallback.FunctionId);
                var runtime = scenarioDriver.Runtime;
                LovePlusLoverDateMailRequests.ConfigureForGameState(commands, runtime);
                ConfigureTutorialPopup(commands);
                BindLplusScriptContext(pending, runtime);
                ConfigureLplusScriptTable(commands, pending, context.Girl);
                ConfigureReviewedStateQueryOwners(commands);
                ConfigureSceneScriptTextCommands(commands, borrowedHome: true);
                //Original interrupt table row38 in each heroine bank.
                if (pending.Mode == 1 && lplusObjectSelection?.Row == 38 && lplusObjectSelection.ScriptToken == token)
                    ConfigureLplusObento(commands, pending, runtime);
                scenarioDriver.Suspended+=OnScenarioSuspended;
                scenarioDriver.Completed+=_=>CompleteLplusScript(pending, runtime);
                scenarioDriver.Faulted+=error=>
                { if (ReferenceEquals(lplusScriptRuntime, runtime)) FailLplusScript(pending, error); };
                SubscribeScenarioDebugTrace(scenarioDriver,commands);
                selectedScriptBankLoaded=loaded;scenarioAdvanceRequested=false;lastScenarioChoice=0;
                scenarioDriver.StartScenario(loaded.ScenarioObject,0);
                if(pending.Failure==null && pending.Mode==1 && lplusObjectSelection?.ScriptToken==token)
                    LovePlusLplusHomeSession.RecordObjectStarted(activeScenarioState,pending.Clock);
            }
            catch(Exception error){FailLplusScript(pending,error);}
            pending.Loading = false;
            if (IsCurrentLplusScript(pending)) lplusScriptCoroutine = null;
        }

        private LovePlusLplusTimetable BuildLplusTimetable(DateTime at) => MakeTimetable(at, lplusCalendar);
        private LovePlusLplusTimetable MakeTimetable(DateTime at, LovePlusLoverCalendar calendar)
        {
            bool Day(int query)
            { if(!calendar.TryIsDay(at,query,out var value))throw new NotSupportedException("L+ calendar condition unavailable: "+query);return value; }
            var school=false;var day=storyModeSession?.LoverCurrentDay;
            if(day!=null && day.Date==at.Date)
                for(var slot=0;slot<4;slot++)school|=day.Category(slot)==12+persistentSession.Progression.LoverMode.GirlId;
            var kind=LovePlusLplusTimetable.ResolveDayKind(at,Day,school);
            return new LovePlusLplusTimetable(persistentSession.Progression.LoverMode.GirlId,at,kind,
                time=>
                { if(!LovePlusLoverWeatherResolver.TryResolve(time,Day(59),out var weather,out _))throw new NotSupportedException("L+ weather owner unavailable.");return weather.Weather; });
        }
        private IReadOnlyCollection<ushort> QueryLplusVoices(LovePlusLplusHomeSession.Context context)
        {
            var conditions=new LovePlusLplusVoiceConditionContext(activeScenarioState,persistentSession.Progression,
                persistentSession.StoryMode.Profile,storyModeSession.LoverCurrentDay,context.Clock,255,ReadLplusSharedLevel);
            return LovePlusLplusConditionQuery.QueryIds(lplusConditions,context.Girl,2,207,conditions.Evaluate);
        }
        private int ReadLplusSharedLevel() => LovePlusLplusHomeSession.ReadSharedLevel(activeScenarioState);
        private void SeedLplusRandom(uint seed) => activeScenarioState.ReseedRandom(seed);
        private sealed class LplusHost : LovePlusLplusHomeSession.IHost, LovePlusLplusHomeSession.ISettingsHost, LovePlusLplusHomeSession.IToolHost, LovePlusLplusHomeSession.IContextAppearanceHost, LovePlusLplusHomeSession.IRecognitionExcludedHost
        {
            private readonly LovePlusDemoBootstrap owner;
            private readonly LovePlusLplusAppearanceCache appearanceCache = new LovePlusLplusAppearanceCache();
            public LplusHost(LovePlusDemoBootstrap owner){this.owner=owner;}
            public void LogRecognitionSkipped(byte originalState) => Debug.Log(
                "LOVEPLUS_LPLUS_RECOGNITION_SKIPPED: state="+originalState+" face/voice recognition excluded by migration decision; no SDK, result or replay");
            public LovePlusLplusHomeSession.IToolWait ShowTools(LovePlusLplusSharedState shared, LovePlusLplusTimeTools tools) =>
                owner.ShowLplusTools(shared, tools);
            public LovePlusLplusHomeSession.IWait ShowSettings(LovePlusLplusSettings settings) =>
                owner.lplusHomePanel.ShowSettings(settings,owner.ApplyLplusAudioSettings);
            public LovePlusLplusHomeSession.IWait Initialize(LovePlusLplusHomeSession.Context context)
            {
                owner.actorShadowGirl = context.Girl;
                owner.fashionPresentation.ResetCharacter((uint)context.Girl);
                var axis=LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)context.Girl);
                owner.characterPresentation.MotionCharacterAxis=axis;
                owner.characterPresentation.MotionModelVariantAxis=0;
                owner.cameraPresentation.CharacterAxis=axis;
                var framing=owner.cameraPresentation.AcquireFullActivityFraming(
                    LovePlusCameraPresentationController.FullActivityFramingSource.LplusActivity);
                owner.lplusActivityFraming?.Dispose();
                owner.lplusActivityFraming=framing;
                owner.lplusSceneObjects=new LovePlusLplusSceneObjectPresenter(owner.originalCharacterCoordinateRoot,
                    owner.startupContentScan?.Status==TaskStatus.RanToCompletion?owner.startupContentScan.Result:null,owner.importBudget,
                    owner.scenarioFashionSession.RegisterCharacterSceneSurface);
                owner.ConfigureScenarioBackgroundOwner(owner.activeOpeningProfile,false);
                owner.backgroundPresentation.SetBackground(0x2b61,0);
                var task=owner.scenarioFashionSession.ActivateAsync(context.Girl);
                return TaskWait(task);
            }
            public LovePlusLplusHomeSession.IWait PrepareAppearance(LovePlusLplusHomeSession.Context context)
            {
                var objectWait=TaskWait(owner.PrepareLplusActivitySceneObjectAsync(context.Girl,context.Mode==0?context.Activity:(sbyte)0));
                //4a6590(mode0) and4a6924(mode2) both pass apply1;
                //only4a5d44(mode3) passes the actual1f4788 result.
                PrepareOutfit(context, forcePublication: LovePlusLplusAppearanceCache.ForceMainStatePublication(context.Mode));
                //1f48c8 restores the actual actor/C2 with Context+18 raw girl
                //before an object script can issue28, independently of33.
                owner.EnsureHomeScenePresentation().State.ObserveCharacterAxis((uint)context.Girl);
                //1f48c8 restores the actor with231438(...,0). A generic
                //standby motion would replace a sitting activity with standing.
                owner.scenarioFashionSession.SetAutomaticMotionReturn(false);
                var camera=LovePlusLplusPresentation.Camera(context.Girl,context.Activity,context.Mode);
                if(camera>=0)owner.cameraPresentation.SetCamera((uint)camera);
                if(context.Mode==0)
                    owner.ApplyLplusActivityMotion(LovePlusLplusPresentation.SelectMotion(context.Girl,context.Activity,
                        bound=>(int)owner.activeScenarioState.NextRandom((uint)bound)));
                else
                {owner.lplusActivityMotion=null;owner.scenarioFashionSession.PlayMotion(0x27a,false,new[]{0u,0u,0x27au});}
                //1f48c8 restores231664 after the selected activity motion;
                //object scripts may have left an eye-to-camera override active.
                owner.scenarioFashionSession.SetEyesTowardCamera(context.Mode==2||context.Mode==3,0);
                return new LplusWait(()=>!owner.scenarioFashionSession.IsAppearanceLoading && !owner.scenarioFashionSession.IsMotionStartPending &&
                    owner.scenarioFashionSession.HasVisiblePublishedAppearance && objectWait.Complete);
            }
            public LovePlusLplusHomeSession.IWait RefreshContextAppearance(LovePlusLplusHomeSession.Context context)
            {
                //1f4630 updates the coordinate only; it does not restart the
                //activity's camera, motion or independent table/model owner.
                PrepareOutfit(context, forcePublication: false);
                return new LplusWait(()=>!owner.scenarioFashionSession.IsAppearanceLoading &&
                    owner.scenarioFashionSession.HasVisiblePublishedAppearance);
            }
            private void PrepareOutfit(LovePlusLplusHomeSession.Context context, bool forcePublication)
            {
                //1f4788 uses the Girl task cache, not the current published
                //Actor descriptor (which a child script may have replaced).
                if(context.Mode==0 && context.AlternateOutfit &&
                    !LovePlusLplusBodyRules.ShouldKeepAlternateOutfit(appearanceCache.Body))
                    context.AlternateOutfit=false;
                owner.fashionPresentation.InitializeCharacter((uint)context.Girl);
                //1f3ad8 calls Today::Rtm vtable+0c ->3ca580: school
                //vacation115/121/127 or public holiday111 zeroes weekday+a2.
                var holiday=false;
                foreach(var query in new[]{115,121,127,111})
                {
                    if(!owner.lplusCalendar.TryIsDay(context.Clock,query,out var calendarHoliday))
                        throw new InvalidOperationException("L+ original holiday predicate is unavailable.");
                    holiday|=calendarHoliday;
                }
                var props=LovePlusLplusActivityProps.Resolve(context.Girl,context.Activity,context.Mode,
                    holiday?0:(int)context.Clock.DayOfWeek,context.Clock.Day,context.AlternateOutfit);
                var category=props.CoordinateContext;
                var tanOverride=owner.fashionPresentation.CaptureLplusSuntanOverride((uint)context.Girl);
                owner.fashionPresentation.SetLplusActivityProps((uint)context.Girl,null);
                if(context.AlternateOutfit && !owner.lplusHomeSession.ContextChangeRequested)
                {
                    //413150 restores the private cached coordinate, then
                    //422384 clears all seven manual slots before activity props.
                    owner.fashionPresentation.RestoreLplusCachedCoordinate((uint)context.Girl,appearanceCache.Capture());
                    owner.fashionPresentation.SetLplusActivityProps((uint)context.Girl,props);
                    PublishPreparedOutfit(context,forcePublication);
                    return;
                }
                if(category==10||category==15)
                {
                    var lover=owner.persistentSession.Progression.LoverMode;
                    var prepared=LovePlusLplusNightwear.Prepare((uint)context.Girl,category,context.Clock,lover,
                        item=>lover.Inventory.TryReadSecondaryOwned(item,out var owned)?owned:
                            throw new InvalidOperationException("Original sleep-clothing inventory is unavailable."),
                        lover.Inventory.ReadDateAccessoryOwnership,owner.activeScenarioState.NextRandom,
                        owner.fashionPresentation.CaptureEquipment((uint)context.Girl),
                        unchecked((short)new LovePlusPlayerAbilityState(owner.activeScenarioState).Get(3)),
                        owner.fashionPresentation.CaptureLplusCasual((uint)context.Girl),
                        activityMode: owner.fashionPresentation.ReadActivityAppearanceMode((uint)context.Girl),
                        suntanOverride:tanOverride.Mode,overrideStrength:tanOverride.Strength);
                    owner.fashionPresentation.ApplyLplusNightwear((uint)context.Girl,(uint)category,prepared);
                }
                else if(category==13)
                {
                    var lover=owner.persistentSession.Progression.LoverMode;
                    if(!lover.CharacterType.HasValue||!lover.Feeling.HasValue)
                        throw new InvalidOperationException("L+ alternate clothing requires the actual Lover relationship.");
                    var prepared=LovePlusLplusAlternateCoordinate.Prepare(new LovePlusLplusAlternateCoordinate.Inputs
                    {
                        Girl=(uint)context.Girl,Clock=context.Clock,
                        Personality=lover.CharacterType.Value,Feeling=lover.Feeling.Value,
                        Owner=lover.Appearance,Relationship=lover.FashionRelationship,
                        History=owner.fashionPresentation.CaptureLplusCoordinateHistory((uint)context.Girl),
                        OwnsItem=item=>lover.Inventory.TryReadSecondaryOwned(item,out var owned)?owned:
                            throw new InvalidOperationException("Original alternate-clothing inventory is unavailable."),
                        OwnsSpecialItem=lover.Inventory.ReadDateAccessoryOwnership,
                        NextRandom=owner.activeScenarioState.NextRandom,
                        ReadEventMask=()=>LovePlusLplusEventClothingMask.ReadFromPresentOwner((uint)context.Girl,
                            new LovePlusLoverSpecialItemState(owner.activeScenarioState)),
                        SpecialContentAvailable=owner.titleSystemState.SpecialClothesAvailable(context.Girl),
                        SpecialEvent=owner.activeScenarioState.ReadU8Flag(0x0400083b)!=0,
                        Equipment=owner.fashionPresentation.CaptureEquipment((uint)context.Girl),
                        Charm=unchecked((short)new LovePlusPlayerAbilityState(owner.activeScenarioState).Get(3)),
                        ActivityMode=owner.fashionPresentation.ReadActivityAppearanceMode((uint)context.Girl),
                        State=owner.activeScenarioState,
                        SuntanOverride=tanOverride.Mode,OverrideStrength=tanOverride.Strength
                    });
                    lover.ApplyPreparedDateAppearance(new LovePlusLoverDateCoordinate.PreparedOutfit
                        {Owner=prepared.Owner,Relationship=prepared.Relationship});
                    owner.fashionPresentation.ApplyLplusAlternateCoordinate((uint)context.Girl,prepared);
                }
                else if(category==2)
                    owner.fashionPresentation.PrepareActivityCasualOutfit((uint)context.Girl, context.Clock,
                        owner.persistentSession.Progression, owner.activeScenarioState);
                else if(category==0||category==1)
                {
                    //1f3664 passes419320 context0 with background175, and
                    //context1 with-1; neither is inferred from the room image.
                    var lover=owner.persistentSession.Progression.LoverMode;
                    if(!lover.CharacterType.HasValue||!lover.Feeling.HasValue)
                        throw new InvalidOperationException("L+ clothing requires the actual Lover relationship.");
                    var appearance=lover.Appearance.Copy();
                    var relationship=lover.FashionRelationship.Copy();
                    var prepared=LovePlusLoverMeetingCoordinate.Prepare((uint)context.Girl,category,context.Clock,
                        props.CoordinateBackground,lover.CharacterType.Value,lover.Feeling.Value,appearance,relationship,
                        item=>lover.Inventory.TryReadSecondaryOwned(item,out var owned)?owned:
                            throw new InvalidOperationException("Original L+ clothing inventory is unavailable."),
                        lover.Inventory.ReadDateAccessoryOwnership,owner.activeScenarioState.NextRandom,
                        owner.fashionPresentation.CaptureEquipment((uint)context.Girl),
                        unchecked((short)new LovePlusPlayerAbilityState(owner.activeScenarioState).Get(3)),
                        owner.activeScenarioState,LovePlusOriginalSchoolHolidayResolver.IsSchoolHoliday(context.Clock),
                        owner.fashionPresentation.CaptureLplusCasual((uint)context.Girl),
                        activityMode: owner.fashionPresentation.ReadActivityAppearanceMode((uint)context.Girl),
                        suntanOverride:tanOverride.Mode,overrideStrength:tanOverride.Strength);
                    lover.ApplyPreparedDateAppearance(new LovePlusLoverDateCoordinate.PreparedOutfit
                        {Owner=appearance,Relationship=relationship});
                    owner.fashionPresentation.ApplyMeetingOutfit((uint)context.Girl,prepared);
                }
                else owner.fashionPresentation.CoordinateLplusActivity((uint)context.Girl,props);
                //1f3664 clears79 after the actual coordinate producer, before
                //the candidate comparison/resource publication decision.
                owner.lplusHomeSession.AcknowledgeContextAppearancePrepared();
                owner.fashionPresentation.SetLplusActivityProps((uint)context.Girl,props);
                PublishPreparedOutfit(context,forcePublication);
            }
            private void PublishPreparedOutfit(LovePlusLplusHomeSession.Context context,bool forcePublication)
            {
                var candidate=owner.fashionPresentation.CaptureVisibleCoordinateAppearance((uint)context.Girl);
                var changed=appearanceCache.Accept(candidate);
                owner.fashionPresentation.CompleteLplusCachedAppearance((uint)context.Girl,
                    appearanceCache.Capture(),forcePublication||changed);
            }
            public LovePlusLplusHomeSession.IWait Fade(bool show)
            {
                if(show && !owner.lplusEntryRevealed)
                {
                    //Clear the scenario's own first-frame mask underneath white.
                    owner.screenPresentation.Fade(false,0,1);
                    owner.lplusEntryRevealed=true;
                    owner.lplusTransition.Reveal();
                    return new LplusWait(()=>!owner.lplusTransition.IsRunning);
                }
                if(!show && owner.lplusHomeSession.IsReturningHome)
                {
                    owner.lplusTransition.Cover();
                    return new LplusWait(()=>owner.lplusTransition.IsCovered);
                }
                owner.screenPresentation.Fade(!show,0,300);
                return new LplusWait(()=>!owner.screenPresentation.IsFading);
            }
            public LovePlusLplusHomeSession.IDialog ShowGuide(int id,int kind)=>owner.lplusHomePanel.ShowGuide(id,kind);
            public LovePlusLplusHomeSession.IWait ShowPendingNotifications(LovePlusLplusHomeSession.Context context)
            {
                var state=owner.activeScenarioState;var items=new LovePlusLoverSpecialItemState(state);
                var shared=owner.lplusHomeSession.Shared;
                shared.UpdateEnabledFeatures(id=>
                {
                    if(!items.TryEnabled(id,out var enabled))throw new NotSupportedException("Original L+ enabled feature bank unavailable.");
                    return enabled;
                });
                state.WriteNativeValue(LovePlusLplusHomeSession.NotificationFlagsKey,shared.ReadU8(0x58));
                LovePlusLplusHomeSession.IDialog dialog=null;var afterFirst=false;
                return new LplusWait(()=>
                {
                    if(dialog!=null && !dialog.Complete)return false;
                    if(afterFirst){afterFirst=false;dialog=owner.lplusHomePanel.ShowNotification(11);return false;}
                    if(shared.TryMarkNextFeatureNotification(out var bit))
                    {
                        state.WriteNativeValue(LovePlusLplusHomeSession.NotificationSeenKey,shared.ReadU8(0x59));
                        dialog=owner.lplusHomePanel.ShowNotification(bit==0?10:bit+3);afterFirst=bit==0;return false;
                    }
                    return true;
                });
            }
            public ulong SelectObjectScript(LovePlusLplusHomeSession.Context context)
            {
                var state=owner.activeScenarioState;var progression=owner.persistentSession.Progression;
                var conditions=new LovePlusLplusObjectConditionContext(state,progression,owner.persistentSession.StoryMode.Profile,
                    owner.storyModeSession.LoverCurrentDay,context.Clock,255,owner.ReadLplusSharedLevel,false);
                var eligible=LovePlusLplusConditionQuery.QueryIds(owner.lplusConditions,context.Girl,1,79,conditions.Evaluate);
                if(!owner.lplusCalendar.TryIsDay(context.Clock,111,out var holiday))throw new NotSupportedException("L+ holiday calendar unavailable.");
                var lover=progression.LoverMode;
                owner.lplusObjectSelection=LovePlusLplusObjectSelector.Select(context.Girl,context.Activity,context.Clock,context.Clock,
                    holiday,LovePlusFriendModeNativeRules.GirlFeelingFiveLevel((int)lover.CharacterType.Value,(int)lover.Feeling.Value),
                    LovePlusLplusHomeSession.LastObjectTime(state),eligible,
                    before=>LovePlusLplusObjectSelector.AppointmentTime(lover.Appointments,before),bound=>(int)state.NextRandom((uint)bound));
                owner.lplusHomeSession.ScriptState.SelectObject(owner.lplusObjectSelection?.ScriptToken ?? 0,
                    owner.lplusObjectSelection?.SegmentMinutes ?? 0);
                return owner.lplusObjectSelection?.ScriptToken??0;
            }
            public LovePlusLplusHomeSession.IWait Play(LovePlusLplusHomeSession.Context context,LovePlusLplusHomeSession.Playback content)
            {
                if(content.ScriptToken!=0)return owner.BeginLplusScript(context,content.ScriptToken,content.ScriptClock ??
                    throw new InvalidOperationException("L+ script selection clock is absent."));
                var sound=content.SoundId;
                if((sound & 0xff000000u)==0x10000000u)sound=unchecked(sound+0xf0014b83u);
                var started=false;
                void Started(uint value){if(value==sound)started=true;}
                owner.scenarioPresentation.VoiceStarted+=Started;
                try{owner.scenarioPresentation.PlayVoice(sound);}
                finally{owner.scenarioPresentation.VoiceStarted-=Started;}
                if(!started)throw new InvalidOperationException("Original L+ voice failed to start: "+sound);
                var ticket=owner.audioPresentation.CreateWaitTicket(ScenarioAudioWaitKind.Voice);var done=false;
                return new LplusWait(()=>done||(done=owner.audioPresentation.IsComplete(ticket)));
            }
            public void Release(LovePlusLplusHomeSession.Context context)
            {owner.RetireLplusScriptContext();owner.fashionPresentation?.SetLplusActivityProps((uint)context.Girl,null);owner.ClearLplusCameraTableGate();owner.lplusSceneObjects?.Dispose();owner.scenarioPresentation?.StopVoiceSequence();owner.screenPresentation?.ResetAtPortableBoundary();}
            private static LplusWait TaskWait(Task task)=>new LplusWait(()=>
            {if(task.IsFaulted)throw task.Exception;if(task.IsCanceled)throw new OperationCanceledException();return task.IsCompleted;});
        }
    }
}
