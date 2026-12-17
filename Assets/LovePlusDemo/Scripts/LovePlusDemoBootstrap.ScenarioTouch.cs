using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private LovePlusRenewalCollisionResolver scenarioTouchCollision;
        private Transform scenarioTouchRoot;
        private int scenarioTouchGirl = -1;
        private LovePlusScenarioTouchHint scenarioTouchHint;

        private void ConfigureScenarioTouchInput()
        {
            var root = new GameObject("Scenario touch HUD", typeof(RectTransform), typeof(LovePlusScenarioTouchHint));
            var rect = (RectTransform)root.transform;
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            scenarioTouchHint = root.GetComponent<LovePlusScenarioTouchHint>();
            scenarioTouchHint.Initialize(canvas, ScenarioInteractionHintViewport,
                ScenarioInteractionHintEyesBounds, CanPresentScenarioInteractionHints,
                ScenarioInteractionHintFallbackY, currentHandshake:()=>
                    touchPresentation?.IsHandshakeVisibleFor(scenarioDriver?.Runtime)==true,
                currentSkinship:ShowScenarioSkinshipHint);
            touchPresentation.HandshakeVisibilityChanged += scenarioTouchHint.SetVisible;
#if UNITY_OPENHARMONY && !UNITY_EDITOR
            touchPresentation.AcceptsPointer = LovePlusHarmonyDisplay.ContainsScreenPoint;
#endif
            touchPresentation.ConfigureProcessInput(IsScenarioTouchBlocked,
                () => characterPresentation != null || scenarioFashionSession != null,
                () => scenarioSessionActive && !loverRenewalPaused,
                selector => audioPresentation.Play(ScenarioAudioBus.SoundEffect, selector, new[] { 0u, selector }));
        }

        private bool IsScenarioTouchBlocked() => loverRenewalPaused ||
            UnityScenarioGyroInputSource.ExistingCameraUiOwner?.OriginalControlCategory >= 4;

        private byte ResolveScenarioTouchRegion(Vector2 position)
        {
            var model = scenarioFashionSession;
            if (model == null || !model.HasVisiblePublishedAppearance || model.IsAppearanceLoading ||
                worldCamera == null || originalCharacterCoordinateRoot == null)
            {
                scenarioTouchCollision = null; scenarioTouchRoot = null;
                return 0;
            }
            var root = model.ActiveVisual.transform;
            if (scenarioTouchCollision == null || scenarioTouchRoot != root || scenarioTouchGirl != model.SelectedGirl ||
                !scenarioTouchCollision.IsSkeletonAlive)
            {
                scenarioTouchRoot = root;
                scenarioTouchGirl = model.SelectedGirl;
                scenarioTouchCollision = new LovePlusRenewalCollisionResolver(root,
                    originalCharacterCoordinateRoot, scenarioTouchGirl);
            }
            // 23144c -> 1fcec0 enables every original shape for this query.
            // The touch/romantic/kiss stage masks do not apply to native212.
            return scenarioTouchCollision.Resolve(worldCamera.ScreenPointToRay(position), _ => true);
        }
    }
}
