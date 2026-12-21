using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.AI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
        private static int controlGirl = -1, controlsStage;
        private static double controlsWait;
        private static float controlNeutralCheek;
        private static bool auditCloseUpMotions, closeUpReturning;
        private static int closeUpGirl, closeUpIndex;
        private static uint[] closeUpSelectors;
        private static double closeUpDeadline;
        private static float closeUpPlayed;
        private static readonly List<object> closeUpResults = new List<object>();
        private static void Click(LovePlusAiPanel panel, string name) =>
            panel.Root.GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();
        private static bool TickControls(LovePlusAiPanel panel)
        {
            var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            if (controlGirl != heroine) { controlGirl = heroine; controlsStage = 0; }
            if (EditorApplication.timeSinceStartup < controlsWait) return false;
            if (controlsStage == 0)
            {
                controlNeutralCheek = models.ActivePresentation.GazeState.FaceColor.Target;
                Need(panel.Root.GetComponentsInChildren<LovePlusWindowFrame>().Length == 0, "Chat has an opaque frame.");
                Need(panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Transcript").fontSize == 9, "Chat font is not compact.");
                Capture("controls-" + heroine + "-neutral", 720, 1600);
                Click(panel, "AI Settings"); Capture("controls-" + heroine + "-settings", 720, 1600);
                Click(panel, "AI Option 1"); Click(panel, "AI Option 1");
                controlsWait = EditorApplication.timeSinceStartup + .6; controlsStage = 1; return false;
            }
            if (controlsStage == 1)
            {
                Need(models.ActivePresentation.CurrentFaceSelector == 1, "Manual smile did not reach the visible model.");
                Capture("controls-" + heroine + "-smile", 720, 1600);
                // Controlled regression fixture: emulate a native motion replacing the face.
                models.ApplyFace(0, false); controlsStage = 2; return false;
            }
            if (controlsStage == 2)
            {
                Need(models.ActivePresentation.CurrentFaceSelector == 1, "Motion replacement lost the AI face.");
                Click(panel, "AI Settings"); Click(panel, "AI Option 1"); Click(panel, "AI Option 2");
                controlsWait = EditorApplication.timeSinceStartup + .6; controlsStage = 3; return false;
            }
            if (controlsStage == 3)
            {
                Need(models.ActivePresentation.CurrentFaceSelector == 10, "Manual shy did not reach the visible model.");
                Capture("controls-" + heroine + "-shy", 720, 1600);
                Click(panel, "AI Settings"); Click(panel, "AI Option 2"); Click(panel, "AI Option 1");
                controlsWait = EditorApplication.timeSinceStartup + .7; controlsStage = 4; return false;
            }
            if (controlsStage == 4)
            {
                if (models.IsMotionStartPending) return false;
                Need(models.CurrentMotionSelector == 0x212, "Standing motion did not start.");
                Capture("controls-" + heroine + "-stand", 720, 1600);
                Click(panel, "AI Settings"); Click(panel, "AI Option 3");
                Capture("controls-" + heroine + "-clothes-picker", 720, 1600);
                Click(panel, "AI Option 1"); controlsStage = 5; return false;
            }
            if (controlsStage == 5)
            {
                if (!Get<bool>("aiReady")) return false;
                Need(!panel.Status.Contains("失败"), "Clothes selection failed.");
                Need(models.CurrentVariantId.StartsWith("fsp:"), "Clothes did not change.");
                Need(Get<LovePlusAiConversation>("aiConversation").HistoryCount == 0, "Manual controls changed the conversation history.");
                Capture("controls-" + heroine + "-changed-clothes", 720, 1600);
                Click(panel, "AI Settings"); Click(panel, "AI Option 3"); Click(panel, "AI Option 0");
                controlsStage = 6; return false;
            }
            if (controlsStage == 6)
            {
                if (!Get<bool>("aiReady")) return false;
                Need(!panel.Status.Contains("失败"), "Restoring the original outfit failed.");
                Need(SourceState() == baseline, "Manual controls mutated the source slot.");
                // Verify hairstyle picker and restoration.
                Click(panel, "AI Settings"); Click(panel, "AI Option 4");
                Click(panel, "AI Option 0"); Click(panel, "AI Option 2");
                controlsStage = 7; return false;
            }
            if (controlsStage == 7)
            {
                if (!Get<bool>("aiReady")) return false;
                Need(!panel.Status.Contains("失败"), "Hairstyle selection failed.");
                Need(models.CurrentVariantId.Contains(":hair-0x"), "Hairstyle did not change on visible actor.");
                Capture("controls-" + heroine + "-changed-hair", 720, 1600);
                Click(panel, "AI Settings"); Click(panel, "AI Option 4"); Click(panel, "AI Option 3");
                controlsStage = 8; return false;
            }
            if (controlsStage == 8)
            {
                if (!Get<bool>("aiReady")) return false;
                Need(!panel.Status.Contains("失败"), "Restoring the original hairstyle failed.");
                Need(SourceState() == baseline, "Hairstyle controls mutated the source slot.");
                Click(panel, "AI Settings"); Click(panel, "AI Option 5");
                Need(panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text.Contains("表情控制"), "No actual control diagnostics.");
                Capture("controls-" + heroine + "-log", 720, 1600); panel.CloseModal();
                // Verify 7th option (L+ Routine & Memory) and non-conversation showcase action upper-body lock.
                Click(panel, "AI Settings"); Click(panel, "AI Option 6"); Click(panel, "AI Option 1");
                Need(panel.Root.GetComponentsInChildren<Text>().Single(t => t.name == "AI Log Details").text.Contains("当前 L+ 作息"),
                    "L+ routine and memory inspector did not render.");
                panel.CloseModal();
                // Verify 9th option (In-app 3-heroine Japanese TTS Studio settings modal).
                Click(panel, "AI Settings"); Click(panel, "AI Option 8");
                var keyField = panel.Root.GetComponentsInChildren<InputField>().Single(f => f.name == "AI TTS Key");
                var modelField = panel.Root.GetComponentsInChildren<InputField>().Single(f => f.name == "AI TTS Model");
                Need(keyField.contentType == InputField.ContentType.Password &&
                    modelField.text == LovePlusOpenAiSpeech.DefaultModel,
                    "In-app TTS settings modal did not mask key input or prefill default GPT-SoVITS model.");
                Capture("controls-" + heroine + "-tts-settings", 720, 1600);
                panel.CloseModal();
                Invoke("PlayAiMotion", "motion_0594", true, (uint?)420u);
                var camera = Get<LovePlusCameraPresentationController>("cameraPresentation");
                Need(!(bool)camera.GetType().GetField("aiActionFraming", Private).GetValue(camera),
                    "Showcase action pulled the camera out of upper-body close-up framing.");
                Invoke("PlayAiMotion", "idle", true, (uint?)480u); controlsStage = 9;
            }
            return controlsStage == 9;
        }

        public static void RunCloseUpMotionsFromCommandLine()
        {
            auditCloseUpMotions = true;
            closeUpGirl = -1;
            closeUpResults.Clear();
            RunUiFromCommandLine();
        }

        private static bool TickCloseUpMotions()
        {
            var catalog = Get<LovePlusAiPerformanceCatalog>("aiPerformance");
            if (closeUpGirl != heroine)
            {
                closeUpGirl = heroine;
                closeUpSelectors = catalog.GetSelectableMotions(heroine);
                closeUpIndex = 0;
                closeUpDeadline = 0;
            }
            if (closeUpIndex >= closeUpSelectors.Length) return true;
            var models = Get<LovePlusExternalModelCommandSession>("scenarioFashionSession");
            var selector = closeUpSelectors[closeUpIndex];
            var duration = catalog.Motion(heroine, selector).seconds;
            var now = EditorApplication.timeSinceStartup;
            if (closeUpDeadline == 0)
            {
                if (models.IsMotionStartPending || models.MotionOwner?.Blending == true) return false;
                var motion = LovePlusAiPerformanceCatalog.MotionId(selector);
                Invoke("PlayAiMotion", motion, true, (uint?)480u);
                Need(Get<string>("aiMotion") == motion, $"Girl {heroine} could not start close-up motion {selector}.");
                closeUpDeadline = now + duration + 3;
                closeUpReturning = false;
                closeUpPlayed = 0;
            }
            var camera = Get<LovePlusCameraPresentationController>("cameraPresentation");
            Need(!(bool)camera.GetType().GetField("aiActionFraming", Private).GetValue(camera),
                $"Girl {heroine} switched to a wide shot for close-up motion {selector}.");
            Need(now < closeUpDeadline, $"Girl {heroine} did not return smoothly from close-up motion {selector}.");
            if (models.IsMotionStartPending) return false;
            if (models.CurrentMotionSelector == selector)
                closeUpPlayed = Mathf.Max(closeUpPlayed, models.MotionElapsedSeconds);
            if (models.CurrentMotionSelector != LovePlusAiPerformanceCatalog.Idle || closeUpPlayed <= .15f) return false;
            if (models.MotionOwner?.Blending == true)
            {
                closeUpReturning = true;
                return false;
            }
            Need(closeUpReturning, $"Girl {heroine} snapped from close-up motion {selector} back to idle.");
            closeUpResults.Add(new { girl = heroine, selector, seconds = closeUpPlayed, blendedToStandby = true });
            closeUpIndex++;
            closeUpDeadline = 0;
            return false;
        }
    }
}
