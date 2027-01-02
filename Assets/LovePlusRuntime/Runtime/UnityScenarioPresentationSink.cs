using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Scenario
{
    /// <summary>
    /// Unity view adapter. Dialogue and choices can be bound directly to uGUI;
    /// recovered animation/face selectors and unresolved background selectors
    /// are exposed as events so the presentation layer remains replaceable.
    /// </summary>
    public sealed partial class UnityScenarioPresentationSink : MonoBehaviour,
        IScenarioPresentationSink,
        IScenarioDialogueVisibilityTracker,
        IScenarioVoiceSequenceSink,
        IScenarioNativeVoiceSink,
        IScenarioNativeMainMotionSink,
        IScenarioCharacterPresentationSink,
        IScenarioSkinshipLowerMotionSource,
        IScenarioFacePresentationSink,
        IScenarioMotionQueuePresentationSink,
        IScenarioFaceColorSink,
        IScenarioMessageAutoSink,
        IScenarioFaceWindowSink,
        IScenarioMessageVisibilitySink,
        IScenarioGyroInputProvider,
        IScenarioDialogueCacheSink,
        IScenarioTicketCompletionSource
    {
        [Header("Voice")]
        [SerializeField] private AudioSource voiceSource;
        [SerializeField] private string voiceResourcesPrefix = "LovePlusRuntime/Voice/voice_";

        [Header("Dialogue")]
        [SerializeField] private GameObject dialogueRoot;
        [SerializeField] private Text speakerText;
        [SerializeField] private Text dialogueText;
        private string visibleDialogueRecordId;

        [Header("Choices")]
        [SerializeField] private RectTransform choiceRoot;
        [SerializeField] private Button choiceButtonPrefab;

        public event Action<uint> VoiceRequested;
        public event Action<uint> VoiceStarted;
        public event Action<uint, bool> MotionRequested;
        public event Action<uint, bool, IReadOnlyList<uint>> MotionCommandRequested;
        public event Action<ScenarioRuntime, uint, IReadOnlyList<uint>, bool> NativeMainMotionRequested;
        public event Action<uint, IReadOnlyList<uint>> MotionQueueRequested;
        public void EnqueueMotionCommand(uint selector, IReadOnlyList<uint> arguments) =>
            MotionQueueRequested?.Invoke(selector, arguments);
        public event Action<uint, bool> FaceRequested;
        public event Action<LovePlusFaceCommand> FaceCommandRequested;
        public event Action FaceColorUnlockRequested;
        public void UnlockFaceColor() => FaceColorUnlockRequested?.Invoke();
        public event Action<bool, IReadOnlyList<uint>> CharacterVisibleRequested;
        public event Action<ScenarioMotionRegion, IReadOnlyList<uint>>
            MotionRegionControlRequested;
        public Func<uint, Models.LovePlusNativeMotionRegionState> SkinshipLowerMotionResolver { get; set; }
        public Models.LovePlusNativeMotionRegionState ResolveSkinshipLowerMotion(uint storyGirl) =>
            SkinshipLowerMotionResolver?.Invoke(storyGirl);
        public event Action<bool, uint> FaceTowardCameraRequested;
        public event Action<bool, uint> EyesTowardCameraRequested;
        public event Action<int> EyeDirectionRequested;
        public event Action<IReadOnlyList<uint>> MouthConfigurationRequested;
        public event Action<uint> BackgroundRequested;
        public event Action<SceneDialogueLine> DialogueRequested;
        public event Action<bool> ForceAutoMessageChanged;
        public event Action<ScenarioRuntime, ScenarioGameState, uint> FaceWindowRequested;

        public void SetFaceWindow(ScenarioRuntime runtime, ScenarioGameState state, uint selector) =>
            FaceWindowRequested?.Invoke(runtime, state, selector);
        private sealed class NativeGyroBinding
        {
            public LovePlusPhotographySession Camera;
            public LovePlusNativeCameraUiInputOwner CameraUi;
            public IScenarioGyroInputSource Input;
            public bool Alive=true;
        }
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScenarioRuntime, NativeGyroBinding> nativeGyroInputs =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ScenarioRuntime, NativeGyroBinding>();
        public Func<ScenarioRuntime,LovePlusPhotographySession> NativeGyroPresentationOwner { get; set; }
        public IScenarioGyroInputSource GetGyroInputSource(ScenarioRuntime owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if(owner.Status==ScenarioRuntimeStatus.Completed||owner.Status==ScenarioRuntimeStatus.Faulted)
                throw new InvalidOperationException("The gyro script input owner has retired.");
            LovePlusPhotographySession camera=null;
            if(NativeGyroPresentationOwner!=null)
            {
                //The host validates VM identity before this can mutate the
                //global CameraUI/input pairing. A stale VM cannot reset it.
                camera=NativeGyroPresentationOwner(owner);
            }
            var cameraUi=camera?.NativeGyroOwner??UnityScenarioGyroInputSource.ExistingCameraUiOwner;
            UnityScenarioGyroInputSource.NativeState.ObservePresentation(cameraUi,cameraUi?.Mode);
            if(nativeGyroInputs.TryGetValue(owner,out var previous)&&
                (!ReferenceEquals(previous.Camera,camera)||!ReferenceEquals(previous.CameraUi,cameraUi)))
            {previous.Alive=false;nativeGyroInputs.Remove(owner);}
            return nativeGyroInputs.GetValue(owner, runtime =>
            {
                var input = UnityScenarioGyroInputSource.NativeState;
                var binding=new NativeGyroBinding{Camera=camera,CameraUi=cameraUi};
                runtime.ExecutionStarted += (_, __, ___) => {binding.Alive=false;nativeGyroInputs.Remove(runtime);};
                runtime.ExecutionFinalizing += (_, __) => binding.Alive = false;
                runtime.ExecutionFaulted += _ => binding.Alive = false;
                //The request bytes belong to CameraUI across stage VMs.
                //Without that UI, the native InputManager outlives individual
                //VM END as well. Interaction host teardown does not own these requests.
                object scope = (object)cameraUi ?? UnityScenarioGyroInputSource.Instance;
                binding.Input=input.ForScope(scope,()=>binding.Alive &&
                    (NativeGyroPresentationOwner==null||ReferenceEquals(NativeGyroPresentationOwner(runtime),camera))&&
                    ReferenceEquals(camera?.NativeGyroOwner??UnityScenarioGyroInputSource.ExistingCameraUiOwner,cameraUi));
                return binding;
            }).Input;
        }
        private sealed class MessageVisibilityGroup
        {
            public CanvasGroup Group;
            private bool hidden;
            private float alpha;
            private bool interactable, blocksRaycasts;

            public void SetVisible(bool visible)
            {
                if (Group == null) return;
                if (!visible && !hidden)
                {
                    alpha = Group.alpha;
                    interactable = Group.interactable;
                    blocksRaycasts = Group.blocksRaycasts;
                }
                if (visible && hidden)
                {
                    Group.alpha = alpha;
                    Group.interactable = interactable;
                    Group.blocksRaycasts = blocksRaycasts;
                }
                if (!visible)
                {
                    Group.alpha = 0f;
                    Group.interactable = Group.blocksRaycasts = false;
                }
                hidden = !visible;
            }
        }
        private readonly List<MessageVisibilityGroup> nativeMessageGroups = new List<MessageVisibilityGroup>();
        private bool nativeMessageRootsConfigured;
        private ScenarioRuntime nativeMessageOwner;
        private bool nativeMessageVisible = true;
        public bool IsNativeMessageVisible => nativeMessageVisible;

        //The dialogue screen also contains independent clock/status/camera
        //controls. Native1075 owns only its configured message surfaces.
        public void ConfigureMessageVisibilityRoots(params GameObject[] roots)
        {
            if (roots == null) throw new ArgumentNullException(nameof(roots));
            foreach (var group in nativeMessageGroups)
            {
                group.SetVisible(true);
            }
            nativeMessageGroups.Clear();
            nativeMessageRootsConfigured = true;
            var bound = new HashSet<GameObject>();
            foreach (var root in roots)
                if (root != null && bound.Add(root))
                    nativeMessageGroups.Add(MessageGroup(root));
            ApplyNativeMessageVisibility();
        }

        private static MessageVisibilityGroup MessageGroup(GameObject root)
        {
            var existing = root.GetComponent<CanvasGroup>();
            return new MessageVisibilityGroup
            {
                Group = existing != null ? existing : root.AddComponent<CanvasGroup>()
            };
        }
        public void SetNativeMessageVisibility(ScenarioRuntime owner, byte visible)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (!ReferenceEquals(nativeMessageOwner, owner))
            {
                nativeMessageOwner = owner;
                owner.ExecutionFinalizing += (_, __) => ReleaseNativeMessageVisibility(owner);
                owner.ExecutionFaulted += _ => ReleaseNativeMessageVisibility(owner);
            }
            nativeMessageVisible = visible != 0;
            ApplyNativeMessageVisibility();
        }
        public void ReleaseNativeMessageVisibility(ScenarioRuntime owner)
        {
            if (!ReferenceEquals(nativeMessageOwner, owner)) return;
            nativeMessageOwner = null;
            nativeMessageVisible = true;
            ApplyNativeMessageVisibility();
        }
        private void ApplyNativeMessageVisibility()
        {
            //Fallback for the minimal standalone adapter without a full HUD.
            if (!nativeMessageRootsConfigured && nativeMessageGroups.Count == 0 && dialogueRoot != null)
                nativeMessageGroups.Add(MessageGroup(dialogueRoot));
            foreach (var group in nativeMessageGroups)
                group.SetVisible(nativeMessageVisible);
        }
        public bool ForceAutoMessage { get; private set; }
        public void SetForceAutoMessage(bool enabled)
        {
            if (ForceAutoMessage == enabled) return;
            ForceAutoMessage = enabled;
            ForceAutoMessageChanged?.Invoke(enabled);
        }
        public event Action<IReadOnlyList<SceneChoiceCandidate>> ChoicesRequested;
        public event Action<int, SceneChoiceCandidate> ChoiceSelected;

        public Func<uint, AudioClip> VoiceResolver { get; set; }
        public LovePlusOrdinaryDialogueCache DialogueCache { get; set; }
        public void CacheDispatchedDialogue(SceneDialogueLine line) => DialogueCache?.Capture(line);
        public Func<ScenarioAsyncTicket, bool> MotionCompletionResolver { get; set; }

        public void Initialize(
            AudioSource audioSource,
            GameObject root,
            Text speaker,
            Text dialogue,
            RectTransform choices,
            Button choicePrefab = null,
            string resourcesVoicePrefix = "LovePlusRuntime/Voice/voice_")
        {
            voiceSource = audioSource;
            SpecialVoiceResolver = null;
            voicePlayback = UnityScenarioVoicePlayback.GetOrCreate(audioSource);
            dialogueRoot = root;
            speakerText = speaker;
            dialogueText = dialogue;
            choiceRoot = choices;
            choiceButtonPrefab = choicePrefab;
            voiceResourcesPrefix = resourcesVoicePrefix;
        }

        public void PlayMotion(uint motionSelector, bool queued) =>
            MotionRequested?.Invoke(motionSelector, queued);

        public void PlayMotionCommand(
            uint motionSelector,
            bool queued,
            IReadOnlyList<uint> arguments)
        {
            MotionCommandRequested?.Invoke(
                motionSelector,
                queued,
                arguments ?? Array.Empty<uint>());
        }

        public void RequestNativeMainMotion(ScenarioRuntime process, uint selector, IReadOnlyList<uint> arguments, bool force)
        {
            var receive = NativeMainMotionRequested;
            if (receive != null) receive(process, selector, arguments, force);
            else PlayMotionCommand(selector, false, arguments);
        }

        public void SetCharacterVisible(bool visible, IReadOnlyList<uint> arguments) =>
            CharacterVisibleRequested?.Invoke(
                visible, arguments ?? Array.Empty<uint>());

        public void SetMotionRegionControl(
            ScenarioMotionRegion region,
            IReadOnlyList<uint> arguments) =>
            MotionRegionControlRequested?.Invoke(
                region, arguments ?? Array.Empty<uint>());

        public void SetFaceTowardCamera(bool enabled, uint transitionMilliseconds) =>
            FaceTowardCameraRequested?.Invoke(enabled, transitionMilliseconds);

        public void SetEyesTowardCamera(bool enabled, uint delayMilliseconds = 0) =>
            EyesTowardCameraRequested?.Invoke(enabled, delayMilliseconds);

        public void SetEyeDirection(int direction) =>
            EyeDirectionRequested?.Invoke(direction);

        public void ConfigureMouth(IReadOnlyList<uint> arguments) =>
            MouthConfigurationRequested?.Invoke(arguments ?? Array.Empty<uint>());

        public bool IsComplete(ScenarioAsyncTicket ticket) => ticket != null &&
            (ticket.Kind == ScenarioTicketKind.Audio && ticket.Payload == (uint)ScenarioAudioWaitKind.Voice
                ? voicePlayback?.IsComplete(ticket) == true
                : ticket.Kind == ScenarioTicketKind.Motion && MotionCompletionResolver != null && MotionCompletionResolver(ticket));

        public void SetFace(uint faceSelector, bool queued) =>
            SetFaceCommand(new LovePlusFaceCommand(faceSelector, queued));

        public void SetFaceCommand(LovePlusFaceCommand command)
        {
            FaceCommandRequested?.Invoke(command);
            FaceRequested?.Invoke(command.Selector, command.Queued);
        }

        public void SetBackground(uint backgroundSelector) =>
            BackgroundRequested?.Invoke(backgroundSelector);

        public bool IsRecordCurrentlyVisible(string recordId) =>
            !string.IsNullOrEmpty(recordId) &&
            string.Equals(visibleDialogueRecordId, recordId, StringComparison.Ordinal) &&
            (dialogueRoot == null || dialogueRoot.activeInHierarchy);

        public void ShowDialogue(SceneDialogueLine line)
        {
            visibleDialogueRecordId = line?.RecordId;
            if (dialogueRoot != null)
            {
                dialogueRoot.SetActive(true);
            }
            if (speakerText != null)
            {
                speakerText.text = line.Speaker;
            }
            if (dialogueText != null)
            {
                dialogueText.text = line.Text;
            }
            // A subscriber may apply profile substitutions or richer layout;
            // invoke it after this minimal fallback so its output is not overwritten.
            DialogueRequested?.Invoke(line);
        }

        public void HideDialogue()
        {
            visibleDialogueRecordId = null;
            if (dialogueRoot != null)
            {
                dialogueRoot.SetActive(false);
            }
        }

        public void ShowChoiceCandidates(IReadOnlyList<SceneChoiceCandidate> choices)
        {
            visibleDialogueRecordId = null;
            DialogueCache?.CancelReplayWait();
            if (dialogueRoot != null)
            {
                dialogueRoot.SetActive(true);
            }
            ClearChoiceButtons();
            ChoicesRequested?.Invoke(choices);
            if (choiceRoot == null || choiceButtonPrefab == null)
            {
                return;
            }

            for (var index = 0; index < choices.Count; index++)
            {
                var capturedIndex = index;
                var candidate = choices[index];
                var button = Instantiate(choiceButtonPrefab, choiceRoot);
                button.name = $"Scenario Choice {index + 1}";
                var label = button.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.text = candidate.Text;
                }
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => ChoiceSelected?.Invoke(capturedIndex, candidate));
            }
        }

        public void ClearChoiceButtons()
        {
            if (choiceRoot == null)
            {
                return;
            }

            for (var index = choiceRoot.childCount - 1; index >= 0; index--)
            {
                Destroy(choiceRoot.GetChild(index).gameObject);
            }
        }
    }
}
