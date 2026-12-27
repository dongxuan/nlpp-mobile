using System;
using System.IO;
using System.Linq;
using System.Reflection;
using LovePlus.AI;
using LovePlus.Scenario;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
        private static LovePlusDemoBootstrap host;
        private static string output, oldRoot, oldConfig, baseline, uiFailure;
        private static bool oldStartup, oldOptionsEnabled, uiStopping;
        private static EnterPlayModeOptions oldOptions;
        private static double uiDeadline, nextStage;
        private static int uiStage, heroine, lastFrame;
        private static bool liveText;
        private static double sentAt, firstReplySeconds, secondReplySeconds;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void RunUiFromCommandLine()
        { liveText = false; speechRunMode = 0; BeginUi(); }
        public static void RunLiveTextFromCommandLine()
        { liveText = true; speechRunMode = 0; BeginUi(); }
        private static void BeginUi()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("AI room UI proof requires graphics.");
            output = Path.GetFullPath("Builds/tmp/ai-demo/" + (speechRunMode == 3 ? "recorded-speech-" : speechRunMode == 1 ? "speech-fixture-" : speechRunMode == 2 ? "live-speech-" : liveText ? "live-text-" : "ui-") + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(output);
            oldRoot = Environment.GetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT");
            oldConfig = Environment.GetEnvironmentVariable("LOVEPLUS_AI_CONFIG");
            if (!liveText)
            {
                var config = Path.Combine(output, "config.local.json"); File.WriteAllText(config, "{\"mode\":\"offline\"}");
                Environment.SetEnvironmentVariable("LOVEPLUS_AI_CONFIG", config);
            }
            else
            {
                var settings = LovePlusAiSettings.Load();
                Need(settings.mode == "live" && (speechRunMode == 2 ? settings.speech.enabled : !settings.speech.enabled), "Live proof has incompatible speech settings.");
                if (speechRunMode == 2)
                {
                    speechGirls = Enumerable.Range(0, 3).Where(settings.HasSpeech).ToArray();
                    Need(speechGirls.Length > 0, "Live speech proof requires at least one configured voice.");
                }
            }
            Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", Path.Combine(output, "saves"));
            oldStartup = LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests;
            // Production startup must yield to asynchronous catalog preparation.
            LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests = false;
            oldOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled; oldOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true; EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSceneManager.OpenScene("Assets/LovePlusDemo/Scenes/LovePlusDemo.unity");
            speechStage = speechVoiceIndex = 0; speechResults.Clear();
            host = null; controlGirl = -1; controlsStage = 0; uiStage = heroine = 0; lastFrame = -1; uiFailure = null; uiStopping = false;
            Application.logMessageReceived += UiLog;
            EditorApplication.playModeStateChanged += UiState;
            EditorApplication.LockReloadAssemblies(); AssetDatabase.DisallowAutoRefresh(); EditorApplication.isPlaying = true;
        }
        private static void UiLog(string message, string trace, LogType kind)
        { if (kind == LogType.Exception || kind == LogType.Error) uiFailure ??= message; }
        private static T Get<T>(string name) => (T)typeof(LovePlusDemoBootstrap).GetField(name, Private).GetValue(host);
        private static void Invoke(string method, params object[] arguments) => typeof(LovePlusDemoBootstrap).GetMethod(method, Private).Invoke(host, arguments);
        private static string SourceState()
        {
            var session = Get<LovePlusPersistentSession>("persistentSession");
            var save = LovePlusSaveCodec.Capture(session.Progression, session.ScenarioState, session.Revision,
                storyMode: session.StoryMode, guide: session.Guide);
            return JsonConvert.SerializeObject(new { save.progression, save.scenario_state, save.story_mode });
        }
        private static void UiState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            { uiDeadline = EditorApplication.timeSinceStartup + 480; EditorApplication.update += UiTick; }
            if (state != PlayModeStateChange.EnteredEditMode || !uiStopping) return;
            Application.logMessageReceived -= UiLog; EditorApplication.playModeStateChanged -= UiState;
            EditorApplication.UnlockReloadAssemblies(); AssetDatabase.AllowAutoRefresh();
            // Existing chrome smoke tests assert immediate destruction and are EditMode fixtures.
            if (uiFailure == null && !liveText && speechRunMode == 0 &&
                File.Exists("docs/learning/assets/lplus-status-icons-redraw-20261119-v2/approved-icons.json"))
            {
                try { LovePlusLplusAuxiliaryUiSmokeTest.RunChromeFromCommandLine(); }
                catch (Exception error) { uiFailure = error.ToString(); }
            }
            if (uiFailure == null && speechRunMode == 3)
            {
                try { LovePlusNativeLipSyncSmokeTest.RunFromCommandLine(); }
                catch (Exception error) { uiFailure = error.ToString(); }
            }
            Environment.SetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT", oldRoot);
            Environment.SetEnvironmentVariable("LOVEPLUS_AI_CONFIG", oldConfig);
            LovePlusDemoBootstrap.SkipStartupSequenceForSmokeTests = oldStartup;
            EditorSettings.enterPlayModeOptionsEnabled = oldOptionsEnabled; EditorSettings.enterPlayModeOptions = oldOptions;
            File.WriteAllText(Path.Combine(output, "report.json"), JsonConvert.SerializeObject(new {
                passed = uiFailure == null, failure = uiFailure, uiStage, heroine, controlsStage, controlGirl, liveText, speechRunMode, speechResults, liveTurns = speechRunMode == 2 ? speechResults.Count : speechRunMode == 1 ? 0 : liveText ? 3 : 0, firstReplySeconds, secondReplySeconds,
                closeUpMotions = closeUpResults,
                scope = uiStage >= 100 ? "Offline call, isolated slot, mini window, hangup and L+ idle chat." :
                    speechRunMode == 3 ? "Isolated replay of three previously synthesized Japanese WAVs: production AI player/actors, close/reopen during audio, cancellation, source isolation and Title return. No new cloud calls or phone proof." :
                    speechRunMode == 1 ? "Isolated PCM playback fixture: actual sample rate/channels, playback cursor, mouth motion, stop/cancel and source isolation. No real cloned voice/provider proof." :
                    speechRunMode == 2 ? "Title AI entry, configured cloned voices, real chat-to-speech playback, mouth motion, WAV exports, stop/cancel, source isolation and Title return. No phone or subjective voice-quality proof." : liveText ? "Title Communication entry, 3 live text turns, context recall and explicit smile application, sanitized in-memory diagnostics, source isolation and Title return. No speech/phone proof." :
                    "Title Communication entry, 3 heroines, current-lover fixture, offline input/reply, compact UI, manual preview, dialogue gesture in close framing, blush and motion returning to standby, clothes select/restore, log UI, cancel, source isolation and Title return. No live API/phone proof."
            }, Formatting.Indented));
            Debug.Log((uiFailure == null ? "LOVEPLUS_AI_UI_OK: " : "LOVEPLUS_AI_UI_FAILED: " + uiFailure + " ") + output);
            EditorApplication.Exit(uiFailure == null ? 0 : 1);
        }
        private static void UiTick()
        {
            if (lastFrame == Time.frameCount) return; lastFrame = Time.frameCount;
            try
            {
                if (uiFailure != null) throw new Exception(uiFailure);
                Need(EditorApplication.timeSinceStartup < uiDeadline, "AI UI deadline exceeded at stage " + uiStage);
                if (host == null) host = UnityEngine.Object.FindObjectOfType<LovePlusDemoBootstrap>();
                if (host == null || !Get<bool>("demoInitialized")) return;
                var panel = Get<LovePlusAiPanel>("aiPanel");
                if (panel != null) Need(!panel.Status.Contains("失败"), panel.Status);
                if (uiStage >= 100) { TickFormalCall(panel); return; }
                if (uiStage == 0)
                {
                    Invoke("ShowTitleMenu"); uiStage = 5; return;
                }
                if (uiStage == 5)
                {
                    var title = Get<LovePlusTitlePresentationController>("titlePresentation");
                    if (title.UsesOriginalUiTransitions && !title.OriginalMenuReady) return;
                    if (!liveText && speechRunMode == 0 && Environment.GetCommandLineArgs().Contains("-formalCallSmoke"))
                    { uiStage = 100; return; }
                    baseline = SourceState();
                    if (speechRunMode > 0)
                    {
                        speechOriginalLip = host.GetComponent<LovePlusVoiceLipSync>();
                        speechOriginalEnabled = speechOriginalLip != null && speechOriginalLip.enabled;
                    }
                    title.OnMenuButton(4);
                    uiStage = 1; return;
                }
                if (uiStage == 1 && speechRunMode > 0)
                {
                    TickSpeech(panel); return;
                }
                if (uiStage == 1)
                {
                    if (panel == null || !Get<bool>("aiReady") || Get<LovePlusScreenTransition>("aiTransition").IsRunning) return;
                    Need(Get<LovePlusLplusHomeSession>("lplusHomeSession") == null, "AI created an original L+ owner.");
                    Need(Get<LovePlusExternalModelCommandSession>("scenarioFashionSession").HasVisiblePublishedAppearance, "Missing visible actor.");
                    Need(Get<LovePlusBackgroundPresentationController>("backgroundPresentation").HasPublishedBackground, "Missing room background.");
                    Need(liveText ? panel.Status.Contains("仅文字") : panel.Status.Contains("离线演示"), "Provider mode not disclosed.");
                    Need(SourceState() == baseline, "Entering AI mutated the source slot.");
                    if (!liveText && !TickControls(panel)) return;
                    if (auditCloseUpMotions && !TickCloseUpMotions()) return;
                    if (!liveText && heroine == 0) CheckSubtitles(panel, "title");
                    Capture("girl-" + heroine + "-ready", 720, 1280);
                    panel.Input.text = liveText ? "今天有点累，刚给小猫起名叫糯米。请记住它的名字。" : "我很喜欢你";
                    sentAt = EditorApplication.timeSinceStartup;
                    panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                    uiStage = 2; return;
                }
                if (uiStage == 2)
                {
                    if (panel.Busy) return;
                    Need(Get<LovePlusAiConversation>("aiConversation").HistoryCount == 2 && (liveText || panel.Transcript.Contains("不好意思")), "Input/reply did not complete.");
                    if (!liveText)
                    {
                        Click(panel, "AI History Toggle");
                        var archive = panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text;
                        Need(archive.Contains("第 1 楼 · 通信") && archive.Contains("离线演示") &&
                            archive.Contains("我很喜欢你"), "isolated title archive");
                        Click(panel, "AI Modal Close");
                        var cleanSub = panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Subtitle Text").text;
                        Need(cleanSub.Contains("不好意思") && !cleanSub.Contains(" · "),
                            "Clean subtitle bar leaked internal expression/motion debug tags: " + cleanSub);
                    }
                    if (liveText) Capture("girl-" + heroine + "-reply", 720, 1600);
                    Need(SourceState() == baseline, "AI reply mutated the source slot.");
                    if (liveText)
                    {
                        firstReplySeconds = EditorApplication.timeSinceStartup - sentAt;
                        panel.Input.text = "我刚才给小猫起的名字是什么？请用一句话告诉我。";
                        sentAt = EditorApplication.timeSinceStartup;
                        panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                        uiStage = 8; return;
                    }
                    var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    if (models.IsMotionStartPending) return;
                    var camera = Get<LovePlusCameraPresentationController>("cameraPresentation");
                    Need(!(bool)camera.GetType().GetField("aiActionFraming", Private).GetValue(camera),
                        "An upper-body reply pulled the camera back.");
                    Need(models.CurrentMotionSelector == 46, "The ordinary reply did not play the expanded gesture.");
                    if (models.ActivePresentation.CurrentFaceSelector != 12) return;
                    Need(models.ActivePresentation.GazeState.FaceColor.Target > .5f, "The expanded expression did not start a blush.");
                    Capture("girl-" + heroine + "-reply", 720, 1600);
                    nextStage = EditorApplication.timeSinceStartup + 6; uiStage = 11; return;
                }
                if (uiStage == 11)
                {
                    var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    var cheek = models.ActivePresentation.GazeState.FaceColor;
                    var settled = models.CurrentMotionSelector == LovePlusAiPerformanceCatalog.Idle &&
                        models.ActivePresentation.CurrentFaceSelector == 0 &&
                        Mathf.Abs(cheek.Target - controlNeutralCheek) < .01f &&
                        Mathf.Abs(cheek.Current - controlNeutralCheek) < .01f;
                    if (!settled && EditorApplication.timeSinceStartup < nextStage) return;
                    Need(settled, $"The conversation gesture or cheek colour persisted in standby: " +
                        $"motion {models.CurrentMotionSelector}, face {models.ActivePresentation.CurrentFaceSelector}, " +
                        $"cheeks {cheek.Current:F2} to {cheek.Target:F2} (neutral {controlNeutralCheek:F2}).");
                    Capture("girl-" + heroine + "-recovered", 720, 1600);
                    if (++heroine < 3) { Invoke("NextAiGirl"); uiStage = 1; return; }
                    panel.Input.text = "喜欢你";
                    panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                    Invoke("CancelAiTurn"); nextStage = EditorApplication.timeSinceStartup + .7; uiStage = 3; return;
                }
                if (uiStage == 3)
                {
                    if (EditorApplication.timeSinceStartup < nextStage) return;
                    Need(!panel.Busy && Get<LovePlusAiConversation>("aiConversation").HistoryCount == 2, "Stopped reply entered history.");
                    panel.Input.text = "穿冬季校服再扎个马尾";
                    panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                    uiStage = 12; return;
                }
                if (uiStage == 12)
                {
                    if (panel.Busy || Get<LovePlusScreenTransition>("aiTransition")?.IsRunning == true) return;
                    var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    Need(Get<LovePlusAiConversation>("aiConversation").HistoryCount == 4 &&
                        panel.Transcript.Contains("已换上") &&
                        models.CurrentVariantId.StartsWith("fsp:nene:0xf2:v0:hair-0x", StringComparison.Ordinal),
                        "Chat-driven outfit and hairstyle showcase failed: " + models.CurrentVariantId);
                    Need(SourceState() == baseline, "Chat-driven wardrobe mutated the source slot.");
                    Capture("chat-wardrobe-showcase", 720, 1600);
                    panel.Input.text = "我们一起去学校天台看看吧";
                    panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                    uiStage = 13; return;
                }
                if (uiStage == 13)
                {
                    if (panel.Busy || Get<LovePlusScreenTransition>("aiTransition")?.IsRunning == true) return;
                    Need(Get<string>("aiSceneId") == "rooftop" &&
                        panel.Transcript.Contains("已来到 学校天台") &&
                        Get<LovePlusBackgroundPresentationController>("backgroundPresentation").HasPublishedBackground,
                        "Chat-driven multi-location scene transition failed.");
                    Need(SourceState() == baseline, "Chat-driven scene transition mutated the source slot.");
                    Capture("chat-scene-rooftop", 720, 1600);
                    Invoke("ExitAiGirlfriend"); uiStage = 4; return;
                }
                if (uiStage == 4)
                {
                    Need(panel == null && Get<LovePlusLplusHomeSession>("lplusHomeSession") == null, "Page retained an owner.");
                    Need(SourceState() == baseline, "AI exit mutated the source slot.");
                    Need(Get<LovePlusTitlePresentationController>("titlePresentation").Phase != LovePlusTitlePhase.Hidden, "Title did not return.");
                    // Explicit completed-relationship fixture, in the already isolated save root.
                    var session = Get<LovePlusPersistentSession>("persistentSession");
                    session.StoryMode.BeginOpening(); session.StoryMode.CompleteOpening();
                    session.Progression.OpeningProfile.SetCharacter(2);
                    session.Progression.FriendMode.Complete(2);
                    session.Progression.LoverMode.CompleteConfession(2, session.Progression.Relationship(2), session.Progression.Calendar.OriginalDate);
                    session.StoryMode.CompleteFriendMode();
                    LovePlusLoverActivityStatistics.InitializeNewRelationship(session.ScenarioState);
                    LovePlusRenewalRomanticStatistics.InitializeNewRelationship(session.ScenarioState, 2);
                    new LovePlusStoryModeSession(session.Progression, session.ScenarioState, session.StoryMode,
                        LovePlusStoryModeDemoContent.Create()).InitializeLoverHome(observedTime: DateTime.Now);
                    baseline = SourceState();
                    Invoke("DispatchTitleSelection", new LovePlusTitleDispatch(4, 9, false)); uiStage = 6; return;
                }
                if (uiStage == 6)
                {
                    if (panel == null || !Get<bool>("aiReady") || Get<LovePlusScreenTransition>("aiTransition").IsRunning) return;
                    Need(Get<int>("aiGirl") == 2 && Get<LovePlusAiConversation>("aiConversation").Context.Relationship == "当前存档的恋人",
                        "AI did not select the current lover.");
                    Capture("current-lover-room", 720, 1600);
                    Need(SourceState() == baseline, "Current-lover outfit preparation mutated the source.");
                    Invoke("ExitAiGirlfriend"); uiStage = 7; return;
                }
                if (uiStage == 7)
                {
                    Need(panel == null && SourceState() == baseline, "Current-lover exit mutated the source.");
                    LovePlusLplusLifetimeSmokeTest.RunFromCommandLine();
                    uiStopping = true; EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
                }
                if (uiStage == 8)
                {
                    if (panel.Busy) return;
                    secondReplySeconds = EditorApplication.timeSinceStartup - sentAt;
                    Need(Get<LovePlusAiConversation>("aiConversation").HistoryCount == 4, "Second live turn did not complete.");
                    var lastReply = panel.Transcript.Split(new[] { LovePlusAiContext.Names[0] + "：" }, StringSplitOptions.None).Last();
                    Need(lastReply.Contains("糯米"), "Configured model did not recall the previous turn's explicit fact.");
                    Capture("live-two-turn-context", 720, 1600);
                    Need(SourceState() == baseline, "Live conversation mutated the source slot.");
                    panel.Input.text = "对着我笑一笑";
                    panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == "AI Send").onClick.Invoke();
                    uiStage = 10; return;
                }
                if (uiStage == 10)
                {
                    if (panel.Busy) return;
                    var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
                    Need(Get<LovePlusAiConversation>("aiConversation").HistoryCount == 6 &&
                        models.ActivePresentation.CurrentFaceSelector == 1 && panel.Transcript.Contains("（微笑 ·"), "Explicit smile did not appear on the model and transcript.");
                    var diagnostic = Get<LovePlusAiDiagnostics>("aiDiagnostics").Text;
                    Need(diagnostic.Contains("模型响应") && diagnostic.Contains("回复执行") &&
                        !diagnostic.Contains(Get<LovePlusAiSettings>("aiSettings").chat.api_key), "Live diagnostics missing or unredacted.");
                    Capture("live-explicit-smile", 720, 1600);
                    Click(panel, "AI Settings"); Click(panel, "AI Option 5"); Capture("live-diagnostics", 720, 1600); panel.CloseModal();
                    Need(SourceState() == baseline, "Live smile changed the source slot.");
                    Invoke("ExitAiGirlfriend"); uiStage = 9; return;
                }
                if (uiStage == 9)
                {
                    Need(panel == null && SourceState() == baseline, "Live exit retained state.");
                    if (speechRunMode > 0)
                        Need(host.GetComponent<LovePlusVoiceLipSync>() == speechOriginalLip &&
                            (speechOriginalLip == null || speechOriginalLip.enabled == speechOriginalEnabled), "AI exit did not restore the original mouth owner.");
                    uiStopping = true; EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
                }
            }
            catch (Exception error)
            {
                uiFailure = error.ToString(); uiStopping = true;
                EditorApplication.update -= UiTick; EditorApplication.isPlaying = false;
            }
        }
        private static void Capture(string name, int width, int height, Action reflow = null)
        {
            LovePlusScenarioCapture.Capture(host, output, name, width, height, reflow: () =>
            {
                if (Get<LovePlusAiPanel>("aiPanel") != null) Invoke("TickAiGirlfriend");
                // The capture switches from the batch window to portrait between Update ticks.
                reflow?.Invoke();
                var companion = Get<LovePlusCompanionPanel>("companionPanel");
                if (companion != null)
                {
                    companion.GetType().GetMethod("Fit", Private).Invoke(companion, null);
                    Canvas.ForceUpdateCanvases();
                }
            });
            // This page is opaque. Native material passes use target alpha as working data;
            // exports must preserve displayed RGB rather than composite that alpha as transparency.
            var path = Path.Combine(output, name + ".png");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try {
                texture.LoadImage(File.ReadAllBytes(path)); var pixels = texture.GetPixels32();
                for (var i = 0; i < pixels.Length; i++) pixels[i].a = 255;
                texture.SetPixels32(pixels); texture.Apply(); File.WriteAllBytes(path, texture.EncodeToPNG());
            } finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
