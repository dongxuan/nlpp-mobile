using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using LovePlus.UiAnimation;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;
using Yarn.Unity;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap : MonoBehaviour, IScenarioLpmStatusSink
    {
        public static bool SkipStartupSequenceForSmokeTests { get; set; }

        private static ScenarioRandomStream processRandom;
        private static ScenarioRandomStream ProcessRandom
        {
            get
            {
                if (processRandom == null)
                {
                    processRandom = ScenarioRandomStream.FromLocalClock(DateTime.Now);
                    LovePlusNativePresentationRandom.BindProcessRandom(processRandom);
                }
                return processRandom;
            }
        }

        private static void SetProcessRandom(ScenarioRandomStream stream)
        {
            processRandom = stream;
            LovePlusNativePresentationRandom.BindProcessRandom(stream);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetProcessRandom()
        {
            // One stream for the player process, also when Editor domain reload
            // is disabled. File selection and new profiles must not reseed it.
            SetProcessRandom(null);
        }

        private enum DemoPlayMode
        {
            Story,
            StoryOpening,
            ScheduledEvent,
            PostActionReaction,
            SceneReplay,
            DailyActivity,
            ScriptBankReplay,
            FriendTelephone,
            LoverShop,
            LoverQuiz,
            LoverTelephone,
            LoverDate,
            LplusHome,
            CallingDate,
            DokodemoDate,
            Skip,
            LoverTravel,
            LoverArchiveReplay,
            LoverDeferredEvent,
            StoryRecovery
        }

        private enum ProfilePickerMode
        {
            None,
            FamilyReadingInitial,
            FamilyReading,
            GivenReadingInitial,
            GivenReading,
            BirthMonth,
            BirthDay,
            BloodType,
            BirthplaceRegion,
            Birthplace
        }

        private enum ProfileEntryStep
        {
            FamilyName,
            FamilyReading,
            GivenName,
            GivenReading,
            Birthday,
            BloodType,
            Birthplace,
            HandleName,
            Complete
        }

        /// <summary>
        /// A recovered room JPEG shown behind a screen. The source images are
        /// stored sideways, so the sprite is rotated and then scaled to cover
        /// the masked area beneath that screen's header.
        /// </summary>
        private sealed class RoomBackdrop
        {
            public RectTransform Clip;
            public RectTransform Rect;
            public Image Image;
        }

        private sealed class RoomMenuBar
        {
            public LovePlusMyroomButtonAnimator Animator;
            public LovePlusIconMenuItem SharedItem;
            public LovePlusHomeMenuNotification Notification;
            public bool Interactable
            {
                get => SharedItem != null ? SharedItem.interactable : Animator.Interactable;
                set
                {
                    Animator.Interactable = value;
                    if (SharedItem != null) SharedItem.interactable = value;
                }
            }
        }

        /// <summary>
        /// One built copy of the original top bar + status bar widgets. The
        /// dialogue screen and the Myroom screen each own an instance; every
        /// HUD refresh updates all instances so the two screens stay in sync.
        /// </summary>
        private sealed class ScenarioHudWidgets
        {
            public GameObject TopBarRoot;
            public GameObject StatusBarRoot;
            public bool UsesOriginalCalendarSeason;
            public LovePlusHudBadgeGraphic SeasonBadge;
            public LovePlusHudBadgeGraphic ModeBadge;
            public Text RealDateText;
            public Text RealTimeText;
            public Image TypePlateImage;
            public Image TypeIconImage;
            public Image FeelingPlateImage;
            public Image FeelingIconImage;
            public Image SpotIconImage;
        }

        private static readonly Color Ink = new Color(0.18f, 0.27f, 0.29f);
        private static readonly Color Mint = new Color(0.48f, 0.87f, 0.83f);
        private static readonly Color Paper = new Color(0.965f, 0.995f, 0.995f);
        private static readonly Color StatusPaperOverlay =
            new Color(0.965f, 0.995f, 0.995f, 0.20f);
        private static readonly Color StatusTextureOverlay =
            new Color(1f, 1f, 1f, 0.38f);
        private const float ScenarioReferenceWidth = 240f;
        private const float TitleBandYOffset = 35f;
        private const float TitleCopyrightCenterFromBottom = 17f;
        private const float TitleTouchCenterFromBottom = 90f;
        private const float TitleVerticalBarSourceLength = 256f;
        private const float ScenarioTopBarHeight = 40f;
        private const float ScenarioTopDateRowHeight = 20f;
        private const float ScenarioStatusBarHeight = 32f;
        private const float ScenarioDialogueBottomPadding = 8f;
        private const float ScenarioDialogueWindowHeight = 84f;
        // Package_05355 stores GPU-padded textures. The TEXI metadata's ow/oh
        // values are the drawable source rectangles: body cap 30x74, body
        // center 28x74, and each name transition 20x20. The original upper
        // display is 400 pixels wide; only horizontal geometry is adapted to
        // this demo's 240-unit Android canvas so the shallow original curves
        // do not become oversized on a portrait phone.
        private const float OriginalDialogueReferenceWidth = 400f;
        private const float DialogueHorizontalScale =
            ScenarioReferenceWidth / OriginalDialogueReferenceWidth;
        private const int DialogueBodyCapSourceWidth = 30;
        private const int DialogueBodyCenterSourceWidth = 28;
        private const int DialogueBodySourceHeight = 74;
        private const int DialogueNameSourceSize = 20;
        private const float DialogueBodyHeight = 72f;
        private const float DialogueBodyCenterWidth = 216f;
        private const float DialogueBodyCapWidth =
            DialogueBodyCapSourceWidth * DialogueHorizontalScale;
        private const float DialogueBodyCenterY = -6f;
        private const float DialogueNameHeight = 20f;
        private const float DialogueNameBodyOverlap = 4f;
        // The body arcs deliberately overdraw the viewport by one reference
        // unit; the name transition uses two after visual tuning. This clips
        // the original cyan outer band at the screen edge.
        private const float DialogueNameLeftSeamOffset = -2f;
        // A half-unit bleed on the white center and left transition covers the
        // sub-pixel cyan seam produced by a 240-wide canvas on non-integral
        // Android display scales.
        private const float DialogueNameSeamBleed = 0.5f;
        private const float DialogueNamePlateWidth = ScenarioReferenceWidth * 0.5f;
        private const float DialogueNameEdgeWidth =
            DialogueNameSourceSize * DialogueHorizontalScale;
        private const float DialogueNameCenterWidth =
            DialogueNamePlateWidth - DialogueNameEdgeWidth * 2f -
            DialogueNameLeftSeamOffset;
        private const float DialogueNameCenterY =
            DialogueBodyCenterY + DialogueBodyHeight * 0.5f +
            DialogueNameHeight * 0.5f - DialogueNameBodyOverlap;
        private const float DialogueNameChevronX = -20f;
        private const float DialogueNameChevronY = DialogueNameCenterY - 3.5f;
        private const float DialogueNameChevronTouchWidth = 18f;
        private const float DialogueSpeakerLeftPadding = 8f;
        private const float DialogueSpeakerRightX = DialogueNameChevronX - DialogueNameChevronTouchWidth * 0.5f;
        private const float DialogueSpeakerLeftX =
            -ScenarioReferenceWidth * 0.5f + DialogueSpeakerLeftPadding;
        private const float DialogueSpeakerWidth =
            DialogueSpeakerRightX - DialogueSpeakerLeftX;
        private const float DialogueSpeakerCenterX =
            (DialogueSpeakerLeftX + DialogueSpeakerRightX) * 0.5f;
        private const float DialogueSpeakerCenterY = 32f;
        private const float DialogueLineCenterX = 0f;
        private const float DialogueLineCenterY = 1f;
        private const float DialogueLineWidth = 224f;
        private const float DialogueLineTopPadding = 12f;
        private const float DialogueLineContentHeight = 48f;
        private const float DialogueLineViewportHeight = 56f;
        private const float DialogueAutoHeight = 16f;
        private const float DialogueAutoCenterY =
            DialogueNameCenterY + DialogueNameHeight * 0.5f -
            DialogueAutoHeight * 0.5f;
        private const float DialogueCollapsedBarHeight = 20f;
        private const float DialogueCollapsedTabWidth = 40f;
        private const float DialogueCollapsedLineHeight = 5f;
        private const float DialogueCollapsedTabY =
            DialogueCollapsedLineHeight - 4f;
        private const float DialogueCollapsedArrowY = DialogueCollapsedTabY - 3f;
        internal const float MyroomMainBarTopY = 88f;
        internal const float LoverHomeMainBarTopY = 75f;
        internal const float MyroomMainBarSpacing = 50f;
        internal const float MyroomMainBarHeight = 54f;
        internal const float MyroomMainBarCircleSize = 60f;
        internal const float MyroomMainBarTouchHeight = 42f;
        internal const float MyroomMainBarContentScale = 0.86f;
        private const float MyroomMainMenuExitSpeed = 1f;
        private const float MyroomIconGridHeight = 100f;
        private const float MyroomIconGridBottomPadding = 8f;
        private const float MyroomIconGridRowOffset = 24f;
        private const float MyroomIconButtonSize = 46f;
        private const float MyroomIconTouchSize = 48f;
        private const float ScheduleHeaderHeight = 22f;
        private const float ScheduleRowWidth = 224f;
        private const float ScheduleRowHeight = 60f;
        private const float ScheduleRowGap = 3f;
        private const string ScheduleArtworkRoot = "LovePlusDemo/UI/ScheduleRedraw/";
        private const float ScheduleFooterTabWidth = 72f;
        private const float ScheduleFooterTabHeight = 27f;
        private const float ScheduleFooterGlyphCoverWidth = 36f;
        private const float ScheduleFooterGlyphCoverHeight = 15f;
        private const int ScheduleFooterLabelFontSize = 10;
        private const float ScheduleFooterGlyphCenterX = 5.4f;
        private const float ScheduleFooterGlyphCenterY = 0.9f;
        private const string BaselineCharacterResource =
            "LovePlusDemo/Characters/manaka_presentation_animated";
        private const int ScriptBankMaxRows = 16;
        private const float ScriptBankMinimumRowHeight = 21f;
        private const float ScriptBankRowGap = 2f;
        private const int ScenarioDebugInstructionLimit = 1024;
        private const int ScenarioDebugResourceLimit = 256;
        private const double PortableAppearanceWaitBudgetSeconds = 12.0;
        internal static readonly string[] OpeningCharacterResources =
        {
            "LovePlusDemo/Characters/manaka_opening_presentation_animated",
            "LovePlusDemo/Characters/rinko_opening_presentation_animated",
            "LovePlusDemo/Characters/nene_opening_presentation_animated"
        };

        private Font uiFont;
        private Canvas canvas;
        private GameObject fullBleedBackdrop;
        private RectTransform safeAreaRoot;
        private RectTransform scenarioArtworkRoot;
        private GameObject titleRoot;
        private RectTransform titleBackgroundViewportRoot;
        private RectTransform titleViewportRoot;
        private RectTransform titleFullscreenVerticalBarRoot;
        private GameObject titleTouchRoot;
        private GameObject titleMenuRoot;
        private LovePlusTitlePresentationController titlePresentation;
        private LovePlusStartupSequenceController startupSequence;
        private readonly Dictionary<int, GameObject> titleBackgroundRoots =
            new Dictionary<int, GameObject>();
        private readonly Dictionary<int, LovePlusBclanPanePlayer> titleBackgroundPlayers =
            new Dictionary<int, LovePlusBclanPanePlayer>();
        private readonly Dictionary<int, LovePlusBclanDocument> titleBackgroundActs =
            new Dictionary<int, LovePlusBclanDocument>();
        private LovePlusTitlePresentationPack titlePresentationPack;
        private GameObject newGameRoot;
        private GameObject newGameWelcomeRoot;
        private GameObject saveSelectRoot;
        private GameObject saveSelectForegroundRoot;
        private LovePlusFileSelectInformationPanel saveInformationPanel;
        private LovePlusFileSelectNativeUi saveSelectNativeUi;
        private LovePlusFileSelectTransition saveSelectTransition;
        private GameObject overwriteConfirmRoot;
        private GameObject dailyRoot;
        private LovePlusFirstTutorialDialog friendScheduleTutorial;
        private GameObject normalResultRoot;
        private GameObject sceneSelectRoot;
        private GameObject scriptBankSelectRoot;
        private GameObject scriptBankDetailRoot;
        private bool sceneSelectScreenBuilt;
        private bool scriptBankSelectScreenBuilt;
        private bool scriptBankDetailScreenBuilt;
        private GameObject dialogueRoot;
        private CanvasGroup scenarioTopBarGroup;
        private GameObject[] dialogueMessageVisibilityRoots;
        private GameObject roomRoot;
        private GameObject roomContent;
        private GameObject roomTopBar;
        private GameObject roomStatusBar;
        private GameObject roomIconGrid;
        private LovePlusMyroomSaveDialog roomSaveDialog;
        private GameObject todoRoot;
        private LovePlusTodoUi todoUi;
        private LovePlusGameSettingsState gameSettings;
        private LovePlusGameSettingsOverlay settingsOverlay;
        private readonly List<RoomBackdrop> roomBackdrops = new List<RoomBackdrop>();
        private readonly LovePlusMyroomMenuTransition roomMenuTransition =
            new LovePlusMyroomMenuTransition();
        private RoomMenuBar roomPrimaryActionBar;
        private RoomMenuBar roomTelephoneBar;
        private RoomMenuBar roomMailBar;
        private Text roomHintText;
        private GameObject friendMailRoot;
        private LovePlusFriendMailUi friendMailUi;
        private LovePlusLpmStatusTextCatalog lpmStatusTextCatalog;
        private LovePlusBackgroundSceneNameCatalog backgroundSceneNameCatalog;
        private GameObject friendTelephoneRoot;
        private Text friendTelephoneStatusText;
        private readonly Button[] friendTelephoneButtons =
            new Button[LovePlusProgressionState.GirlCount];
        private string roomBackgroundResourcePath;
        private GameObject summaryRoot;
        private GameObject storyFailureOverlay;
        private GameObject characterRoot;
        private LovePlusModelInspectionPage modelInspectionPage;
        private LovePlusModelCommandTestPage modelCommandTestPage;
        private LovePlusInstructionDebugPage instructionDebugPage;
        private Text summaryText;
        private Text dailyDateText;
        private Text dailyStatsText;
        private Text titleSaveStatusText;
        private Text summarySaveStatusText;
        private Text summaryPrimaryLabel;
        private LovePlusMyroomSaveDialog endingSaveDialog;
        private Text newGameErrorText;
        private InputField familyNameInput;
        private InputField givenNameInput;
        private InputField handleNameInput;
        private Text familyReadingInput;
        private Text givenReadingInput;
        private Text birthMonthInput;
        private Text bloodTypeValueText;
        private Text birthplaceValueText;
        private GameObject profileFormRoot;
        private readonly RectTransform[] profileFieldItems = new RectTransform[8];
        private readonly Image[] profileFieldBands = new Image[8];
        private readonly Selectable[] profileFieldControls = new Selectable[8];
        private readonly RectTransform[] profileFieldValues = new RectTransform[8];
        private readonly Text[] profileFieldTexts = new Text[8];
        private Image profileCursorImage;
        private ProfileEntryStep profileEntryStep;
        private GameObject profilePickerRoot;
        private GameObject profilePickerDismissRoot;
        private Image profilePickerFrame;
        private RectTransform profilePickerOuterPaper;
        private RectTransform profilePickerInnerLine;
        private RectTransform profilePickerInnerPaper;
        private RectTransform profilePickerContentRoot;
        private ProfilePickerMode profilePickerMode;
        private string profileReadingQuery = string.Empty;
        private int profileReadingCandidatePage;
        private int selectedFamilyReadingCode = -1;
        private int selectedGivenReadingCode = -1;
        private int selectedBirthMonth = 1;
        private int selectedBirthDay = 1;
        private LovePlusBloodType selectedBloodType = LovePlusBloodType.A;
        private string selectedBirthplace = "東京都";
        private readonly Button[] storySlotButtons =
            new Button[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusScheduleArrowButton[] storySlotPreviousArrows =
            new LovePlusScheduleArrowButton[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusScheduleArrowButton[] storySlotNextArrows =
            new LovePlusScheduleArrowButton[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusStoryScheduleIconPlayer[] storySlotIconPlayers =
            new LovePlusStoryScheduleIconPlayer[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusStoryScheduleIconPlayer[] storySlotPreviousIconPlayers =
            new LovePlusStoryScheduleIconPlayer[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusStoryScheduleIconPlayer[] storySlotNextIconPlayers =
            new LovePlusStoryScheduleIconPlayer[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusStoryScheduleIconPlayer[] storySlotFarPreviousIcons =
            new LovePlusStoryScheduleIconPlayer[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusStoryScheduleIconPlayer[] storySlotFarNextIcons =
            new LovePlusStoryScheduleIconPlayer[LovePlusCalendarState.OriginalDayPartCount];
        private readonly LovePlusScheduleCarousel[] storySlotCarousels =
            new LovePlusScheduleCarousel[LovePlusCalendarState.OriginalDayPartCount];
        private ScheduleAbilityPanel friendScheduleAbilities;
        private Material scheduleAbilityAlphaTintMaterial;
        private Button storyScheduleConfirmButton;
        private LovePlusNormalActionResultPresenter normalResultPresenter;
        private LovePlusDialoguePresenter dialoguePresenter;
        private LovePlusFaceWindowPresenter faceWindowPresenter;
        private UnityScenarioPresentationSink scenarioPresentation;
        private LovePlusCharacterPresentationController characterPresentation;
        private LovePlusCharacterAvatarController characterAvatar;
        private LovePlusFashionPresentationController fashionPresentation;
        private LovePlusExternalModelCommandSession scenarioFashionSession;
        private LovePlusPresentationDocument presentationDatabase;
        private LovePlusPerformanceLibrary startupPerformanceLibrary;
        private Task backgroundResourcePreparation = Task.CompletedTask;
        private LovePlusFashionDocument fashionDatabase;
        private LovePlusCameraPresentationController cameraPresentation;
        private LovePlusDynamicBackgroundPresentationController dynamicBackgroundPresentation;
        private LovePlusBackgroundPresentationController backgroundPresentation;
        private LovePlusEventSpritePresentationController eventSpritePresentation;
        private LovePlusEventBackgroundSpritePresentationController
            eventBackgroundSpritePresentation;
        private UnityScenarioAudioSink audioPresentation;
        private UnityScenarioTouchSink touchPresentation;
        private UnityScenarioScreenSink screenPresentation;
        private ScenarioAllPresentationBarrier allPresentationBarrier;
        private Camera worldCamera;
        private Transform originalCharacterCoordinateRoot;
        private Transform scenarioActorRoot;
        private GameObject characterVisual;
        private ScenarioRuntimeDriver scenarioDriver;
        private AudioSource dialogueAudioSource;
        private LovePlusTitleVoiceOutputGain titleVoiceOutputGain;
        private Text dialogueSpeakerText;
        private Text dialogueLineText;
        private Text scenarioCaptionText;
        private Text scenarioModeText;
        private readonly List<ScenarioHudWidgets> scenarioHudInstances =
            new List<ScenarioHudWidgets>();
        private ScenarioHudWidgets dialogueHud;
        private RectTransform dialogueOptionsRoot;
        private Button dialogueAdvanceButton;
        private GameObject scenarioDebugToggleRoot;
        private GameObject scenarioDebugOverlayRoot;
        private GameObject scenarioDebugPanelRoot;
        private Text scenarioDebugSummaryText;
        private Text scenarioDebugSeasonText;
        private Text scenarioDebugTraceText;
        private RectTransform scenarioDebugTraceContent;
        private ScrollRect scenarioDebugTraceScroll;
        private readonly Button[] scenarioDebugSeasonButtons = new Button[5];
        private Coroutine scenarioLoadCoroutine;
        private IDisposable scenarioLoadingHold;
        private bool friendScheduleTransitionActive;
        private LovePlusNormalActionResult friendScheduleActionPreview;
        private string scenarioLoadError;
        private bool scenarioSessionActive;
        private bool scenarioRuntimeCompleted;
        private int scenarioDialoguePresentationGeneration;
        private Coroutine scenarioSilentAutoAdvanceCoroutine;
        private bool scenarioAdvanceRequested;
        private bool scenarioRunSucceeded;
        private bool isQuitting;
        private int lastScenarioChoice;
        private int scenarioFashionGeneration;
        private ScenarioRuntime debugTraceRuntime;
        private NativeCommandRegistry debugTraceCommands;
        private string debugScenarioScriptOwner;
        private string debugScenarioRootToken;
        private readonly Stack<string> debugScenarioTokenStack = new Stack<string>();
        private long debugChoiceTicketId = -1;
        private int debugChoiceIndex = -1;
        private uint debugChoiceValue;
        private string debugChoiceEncoding;
        private bool scenarioDebugPanelVisible;
        private int debugVerifiedCommandCount;
        private int debugPortableCommandCount;
        private int debugMissingCommandCount;
        private int debugFaultedCommandCount;
        private readonly List<string> debugInstructionEvents = new List<string>();
        private readonly List<string> debugResourceEvents = new List<string>();
        private readonly LovePlusScenarioSeasonControl scenarioSeasonControl =
            new LovePlusScenarioSeasonControl();
        private readonly LovePlusFriendModeDebugChangeTracker friendModeDebugTracker =
            new LovePlusFriendModeDebugChangeTracker();

        public LovePlusExternalModelCommandSession ExternalFashionSession =>
            scenarioFashionSession;
        private readonly LovePlusDemoStoryFlow storyFlow = LovePlusDemoStoryFlow.Default;
        private LovePlusDemoSceneDefinition selectedScene;
        private LovePlusContentScanResult scriptBankScan;
        private LovePlusScenarioPlayerCatalogDocument scriptBankCatalog;
        private IReadOnlyList<LovePlusScenarioPlayerCatalogEntry> scriptBankEntries =
            Array.Empty<LovePlusScenarioPlayerCatalogEntry>();
        private LovePlusScenarioPlayerCatalogEntry selectedScriptBankEntry;
        private LovePlusLoadedScenario selectedScriptBankLoaded;
        private LovePlusLoadedScenario preparedOriginalScenario;
        private int scriptBankPage;
        private int scriptBankActiveRowCount = 1;
        private float scriptBankLayoutHeight = -1f;
        private int scriptBankObjectIndex;
        private int scriptBankEntrySelector;
        private string scriptBankSearchQuery = string.Empty;
        private char scriptBankPrefixFilter;
        private InputField scriptBankSearchInput;
        private Button scriptBankSearchClearButton;
        private InputField scriptBankPageJumpInput;
        private InputField scriptBankObjectSearchInput;
        private Button scriptBankObjectSearchClearButton;
        private LovePlusTexturedButton scriptBankObjectJumpButton;
        private string scriptBankObjectSearchQuery = string.Empty;
        private Text scriptBankStatusText;
        private Text scriptBankPageText;
        private Text scriptBankEmptyText;
        private Text scriptBankDetailText;
        private Text scriptBankObjectCountText;
        private Text scriptBankObjectEmptyText;
        private LovePlusTitleBar scriptBankSelectTitleBar;
        private RectTransform scriptBankSelectFallbackTitleBar;
        private LovePlusWindowFrame scriptBankSelectWindow;
        private RectTransform scriptBankSelectDivider;
        private RectTransform scriptBankPaginationDivider;
        private LovePlusTitleBar scriptBankDetailTitleBar;
        private RectTransform scriptBankDetailFallbackTitleBar;
        private LovePlusWindowFrame scriptBankDetailWindow;
        private RectTransform scriptBankDetailDivider;
        private ScrollRect scriptBankObjectScroll;
        private RectTransform scriptBankObjectViewport;
        private RectTransform scriptBankObjectContent;
        private RectTransform scriptBankObjectScrollbar;
        private RectTransform scriptBankDetailBackControl;
        private RectTransform scriptBankDetailFileControl;
        private RectTransform scriptBankDetailCountControl;
        private RectTransform scriptBankDetailSearchControl;
        private RectTransform scriptBankDetailJumpControl;
        private int scriptBankExpandedObjectIndex = -1;
        private bool scriptBankResetObjectScroll;
        private float scriptBankDetailLayoutHeight = -1f;
        private Button scriptBankPreviousPageButton;
        private Button scriptBankNextPageButton;
        private RectTransform scriptBankBackControl;
        private RectTransform scriptBankSearchControl;
        private RectTransform scriptBankStatusControl;
        private RectTransform scriptBankPageControl;
        private RectTransform scriptBankPreviousPageControl;
        private RectTransform scriptBankNextPageControl;
        private RectTransform scriptBankJumpLabelControl;
        private RectTransform scriptBankJumpInputControl;
        private RectTransform scriptBankJumpButtonControl;
        private Coroutine scriptBankCatalogCoroutine;
        private readonly List<RectTransform> scriptBankFilterControls =
            new List<RectTransform>();
        private readonly List<LovePlusTexturedButton> scriptBankFilterButtons =
            new List<LovePlusTexturedButton>();
        private readonly List<char> scriptBankFilterValues = new List<char>();
        private readonly List<RectTransform> scriptBankRowRoots =
            new List<RectTransform>();
        private readonly List<Button> scriptBankRowButtons = new List<Button>();
        private readonly List<Text> scriptBankRowLabels = new List<Text>();
        private readonly List<Text> scriptBankRowMetaLabels = new List<Text>();
        private DemoPlayMode activePlayMode = DemoPlayMode.Story;
        private ScenarioGameState activeScenarioState;
        private LovePlusPersistentSession persistentSession;
        private LovePlusJsonSaveStore saveStore;
        private readonly LovePlusSaveDocument[] saveSlotDocuments =
            new LovePlusSaveDocument[LovePlusJsonSaveStore.StorySlotCount];
        private readonly RectTransform[] saveSlotCards = new RectTransform[LovePlusJsonSaveStore.StorySlotCount];
        private RectTransform saveSlotCarouselRoot;
        private readonly RectTransform[] saveSlotLabelOrbits = new RectTransform[LovePlusJsonSaveStore.StorySlotCount];
        private Coroutine saveSlotLoadCoroutine;
        private IDisposable saveSlotLoadingHold;
        private Text saveSlotInformationText;
        private int selectedSaveSlot;
        private int previousSaveSlot;
        private int saveSlotTransitionDirection;
        private float saveSlotTransition = 1f;
        private float saveSelectElapsed;
        private LovePlusScheduleContent storyModeContent;
        private LovePlusStoryScenarioRouteCatalog storyModeRoutes;
        private LovePlusStoryModeSession storyModeSession;
        private LovePlusDialogueTextResolver dialogueTextResolver;
        private LovePlusOpeningProfileState activeOpeningProfile;
        private string selectedActivity = "网球部";
        private int activeScenarioEntrySelector;
        private int pendingFriendTelephoneGirl = -1;
        private bool automatedPreviewFailed;
        private int lastScenarioViewportWidth = -1;
        private int lastScenarioViewportHeight = -1;
        private Rect lastScenarioViewportSafeArea = new Rect(-1f, -1f, -1f, -1f);
        private bool lastScenarioViewportDialogueActive;
        private string scenarioHudFallbackSceneName = "原始场景";
        private uint lastScenarioBackgroundId = uint.MaxValue;
        private bool hasScenarioStatusIndicatorState;
        private bool lastScenarioStatusIndicatorsVisible;
        private int lastRoomBackdropScreenWidth = -1;
        private int lastRoomBackdropScreenHeight = -1;
        private Rect lastRoomBackdropSafeArea = new Rect(-1f, -1f, -1f, -1f);
        private bool demoInitialized;
        private bool profilePreviewOnly;
        private bool applicationPaused;

        private LovePlusWorkBudgetDeferAgent importBudget;
        private int backgroundWarmupDepth;
        private LovePlusScreenTransition cachedCanvasTransition;
        private bool synchronousLoading;

        private double ResolveGltfFrameWorkBudgetSeconds()
        {
            if (synchronousLoading)
                return 1.0;
            if (screenPresentation != null && screenPresentation.OverlayAlpha >= 0.99f)
                return 0.032;
            if (canvas != null)
            {
                if (cachedCanvasTransition == null)
                    canvas.TryGetComponent(out cachedCanvasTransition);
                if (cachedCanvasTransition != null && cachedCanvasTransition.IsCovered)
                    return 0.032;
            }
            if (startupSequence != null && startupSequence.Phase == LovePlusStartupPhase.Loading)
                return 0.024;
            if (titleLoverAppearanceLoading)
                return 0.0085;
            if (backgroundWarmupDepth > 0)
                return 0.0025;
            return 0.0055;
        }
        private bool isolatedDeviceAcceptance;
        private bool titleLoading;
        private IDisposable appearanceLoadingHold;
        private Task<LovePlusContentScanResult> startupContentScan;
        private Task<(LovePlusContentScanResult scan, LovePlusScenarioPlayerCatalogDocument catalog,
            LovePlusBackgroundContentLibrary backgrounds, string backgroundError)> scriptBankPreparation;

        private void BeginScriptBankPreparation()
        {
            if (scriptBankPreparation != null) return;
            var root = LovePlusExternalContentRoot.DefaultPath;
            if (synchronousLoading)
            {
                var scan = LovePlusExternalContentScanner.ScanFast(root);
                startupContentScan ??= Task.FromResult(scan);
                if (scan.Status != LovePlusContentScanStatus.Available)
                {
                    scriptBankPreparation = Task.FromResult((scan, (LovePlusScenarioPlayerCatalogDocument)null,
                        (LovePlusBackgroundContentLibrary)null, scan.CatalogError));
                }
                else
                {
                    var catalog = LovePlusScenarioPlayerLoader.LoadCatalog(scan);
                    LovePlusBackgroundContentLibrary.TryCreate(scan, out var backgrounds, out var error);
                    scriptBankPreparation = Task.FromResult((scan, catalog, backgrounds, error));
                }
                return;
            }
            // One validated snapshot for this startup only. New debug sessions
            // still scan independently, so replaced external files remain visible.
            startupContentScan ??= Task.Run(() =>
            {
                var timing = LovePlusModelLoadTiming.Start();
                var scan = LovePlusExternalContentScanner.ScanFast(root);
                LovePlusModelLoadTiming.Mark(timing, "startup/content-scan");
                return scan;
            });
            scriptBankPreparation = Task.Run(async () =>
            {
                var scan = await startupContentScan;
                if (scan.Status != LovePlusContentScanStatus.Available)
                    return (scan, (LovePlusScenarioPlayerCatalogDocument)null,
                        (LovePlusBackgroundContentLibrary)null, scan.CatalogError);
                var catalog = LovePlusScenarioPlayerLoader.LoadCatalog(scan);
                LovePlusBackgroundContentLibrary.TryCreate(scan, out var backgrounds, out var error);
                return (scan, catalog, backgrounds, error);
            });
        }

        private IEnumerator RunLoadingTransition(IEnumerator operation)
        {
            Exception failure = null;
            var pending = new Stack<IEnumerator>();
            pending.Push(operation);
            using (startupSequence.HoldLoading())
            {
                try
                {
                    while (pending.Count > 0)
                    {
                        object current = null;
                        try
                        {
                            var next = pending.Peek();
                            if (!next.MoveNext())
                            {
                                (pending.Pop() as IDisposable)?.Dispose();
                                continue;
                            }
                            current = next.Current;
                        }
                        catch (Exception exception) { failure = exception; break; }
                        if (current is IEnumerator nested) pending.Push(nested);
                        else yield return current;
                    }
                }
                finally
                {
                    while (pending.Count > 0) (pending.Pop() as IDisposable)?.Dispose();
                }
            }
            if (failure != null)
            {
                titleLoading = false;
                EndScenarioLoadingPresentation();
                Debug.LogException(failure);
                ShowStoryModeFailure("资源读取失败，请检查资源包后重试。");
            }
        }

        private LovePlusStartupReadyGate startupReadyGate;

        private IEnumerator PrepareMobileContentDuringCopyright(LovePlusContentSetup setup)
        {
            // Present the first copyright frame before beginning resource work.
            yield return null;
            StartCopyrightSavePreviewPrefetch();
            StartCopyrightStoryContentPrefetch();
            setup.Begin(() =>
            {
                startupContentScan = Task.FromResult(setup.ValidatedScan);
                // Match the existing desktop copyright prefetch path. Only
                // resource requests/parsing start here; gameplay waits on the gate.
                BeginStartupPreparation();
                StartCopyrightVisualPrewarmIfNeeded();
                startupReadyGate.FinishContent();
            }, deferPresentation: true, onValidated: scan =>
            {
                startupContentScan = Task.FromResult(scan);
                // Pre-cache built-in pure-JSON engine tables on the Unity main
                // thread before the background worker constructs the library.
                LovePlusPerformanceLibrary.PreloadBuiltInCatalogs();
                LovePlusAudioContentLibrary.PreloadBuiltInCatalogs();
                LovePlusBackgroundContentLibrary.PreloadBuiltInCatalogs();
                // These file-only catalogs do not depend on mounted bundles.
                // Start background readers before the Unity mount I/O window.
                BeginScriptBankPreparation();
                StartCopyrightSharedCatalogsPrefetch(LovePlusExternalContentRoot.DefaultPath);
                externalPresentationLoad = Task.Run(() => LoadExternalPerformanceLibrary(scan));
                // Mount failure or scene disposal can leave this read unused.
                // Observe its fault without publishing or touching Unity objects.
                _ = externalPresentationLoad.ContinueWith(task => { _ = task.Exception; },
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            });
        }

        private IEnumerator BeginGameAfterLoadingFrame()
        {
            // Publish the white heart frame before synchronous game setup, so
            // a finished copyright logo cannot remain frozen during that work.
            yield return null;
            BeginGame();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private IEnumerator ConfirmGraphicsStartupAfterRenderedFrames()
        {
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            ConfirmGraphicsStartup();
        }

        private void ConfirmGraphicsStartup()
        {
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            activity?.Call("graphicsReady");
        }
#endif

        private void Awake()
        {
            InitializeRuntimeDiagnosticsOnAwake();
#if UNITY_ANDROID && !UNITY_EDITOR
            StartCoroutine(ConfirmGraphicsStartupAfterRenderedFrames());
#endif
            EnableStartupTiming();
#if (UNITY_ANDROID || UNITY_IOS || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
            QualitySettings.vSyncCount = 0;
            var startupTargetFps = PlayerPrefs.GetInt("LovePlus.Settings.TargetFps", LovePlusGameSettingsState.DefaultTargetFps);
            Application.targetFrameRate = startupTargetFps > 0 ? startupTargetFps : LovePlusGameSettingsState.DefaultTargetFps;
#if UNITY_ANDROID && !UNITY_EDITOR
            ApplyAndroidDisplayRefreshRate(Application.targetFrameRate);
#endif
            // Kick off the ~23 MB embedded fallback CJK font load and 11.2 MB
            // presentation/fashion dual-core JSON parse on Frame 0 so both finish
            // concurrently with content validation and the 3.0s copyright sequence.
            embeddedFallbackFontPreload ??= Resources.LoadAsync<Font>(LovePlusFonts.FallbackResource);
            LovePlusPerformanceLibrary.BeginPreloadBuiltInDocuments();
            CreateCanvas();
            startupSequence = gameObject.AddComponent<LovePlusStartupSequenceController>();
            startupSequence.Initialize(canvas.transform);
            var setup = gameObject.AddComponent<LovePlusContentSetup>();
            startupReadyGate = new LovePlusStartupReadyGate(
                () => StartCoroutine(BeginGameAfterLoadingFrame()));
            var copyrightTiming = LovePlusModelLoadTiming.Start();
            startupSequence.PlayCopyrightPages(() =>
            {
                LovePlusModelLoadTiming.Mark(copyrightTiming, "startup/copyright");
                startupSequence.ShowLoading();
                // Missing/invalid packs remain behind the original copyright pages.
                if (setup != null) setup.RevealPresentation();
                startupReadyGate.FinishCopyright();
            });
            StartCoroutine(PrepareMobileContentDuringCopyright(setup));
#else
            BeginGame();
#endif
        }

        private void BeginGame()
        {
            EnableStartupTiming();
            LovePlusScenarioPlayerLoader.ConfigureBinaryCacheRoot(
                Path.Combine(Application.temporaryCachePath, "loveplus-sbinir-v1"));
            Application.lowMemory += ReleasePreparedResources;
            LovePlusResources.Unmounted += ReleaseTownMaps;
            AudioListener.pause = false;
#if UNITY_EDITOR || UNITY_STANDALONE
            // Desktop smoke builds are often launched without becoming the focused
            // macOS application; mobile builds pause cleanly via OnApplicationPause.
            Application.runInBackground = true;
#else
            Application.runInBackground = false;
#endif
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            QualitySettings.vSyncCount = 0;
            var initialTargetFps = PlayerPrefs.GetInt("LovePlus.Settings.TargetFps", LovePlusGameSettingsState.DefaultTargetFps);
            Application.targetFrameRate = initialTargetFps > 0 ? initialTargetFps : LovePlusGameSettingsState.DefaultTargetFps;
#if UNITY_ANDROID && !UNITY_EDITOR
            ApplyAndroidDisplayRefreshRate(Application.targetFrameRate);
#endif
#else
            Application.targetFrameRate = LovePlusGameSettingsState.DefaultTargetFps;
#endif
            importBudget = gameObject.AddComponent<LovePlusWorkBudgetDeferAgent>();
            importBudget.BindBudgetResolver(ResolveGltfFrameWorkBudgetSeconds);
            GLTFast.GltfImport.SetDefaultDeferAgent(importBudget);
            profilePreviewOnly = IsAndroidProfilePreviewRequested();

            var copyrightAlreadyShown = startupSequence != null;
            if (!copyrightAlreadyShown)
            {
                CreateCanvas();
                startupSequence = gameObject.AddComponent<LovePlusStartupSequenceController>();
                startupSequence.Initialize(canvas.transform);
            }
            var arguments = Environment.GetCommandLineArgs();
            var skipStartup = SkipStartupSequenceForSmokeTests ||
                              Array.IndexOf(arguments, "-loveplusCharacterSmoke") >= 0 ||
                              Array.IndexOf(arguments, "-loveplusSmoke") >= 0 ||
                              Array.IndexOf(arguments, "-loveplusFriendTraceExport") >= 0;
            synchronousLoading = skipStartup;
            if (skipStartup)
            {
                var initialization = InitializeDemoCoroutine();
                while (initialization.MoveNext())
                {
                    // Editor smoke paths intentionally retain synchronous setup so
                    // their existing frame-zero contracts remain deterministic.
                }
                ShowTitle();
            }
            else if (copyrightAlreadyShown)
            {
                StartCoroutine(InitializeDemoAndShowTitle());
            }
            else
            {
                startupSequence.PlayCopyrightPages(
                    () => StartCoroutine(InitializeDemoAndShowTitle()));
                StartCoroutine(PrepareDuringCopyright());
            }
        }

        private IEnumerator InitializeDemoAndShowTitle()
        {
            // Copyright pages are the first game UI after Unity's own splash.
            // Keep one loading interval through initialization and title preparation.
            var loadingPhaseStartedAt = Time.realtimeSinceStartupAsDouble;
            var observedHeartFrames = 0;
            var lastHeartFrame = -1;
            void TrackHeartFrame()
            {
                if (startupSequence != null && startupSequence.Phase == LovePlusStartupPhase.Loading)
                {
                    var frame = startupSequence.LoadingFrameIndex;
                    if (frame >= 0 && frame != lastHeartFrame)
                    {
                        lastHeartFrame = frame;
                        observedHeartFrames++;
                    }
                }
            }

            startupSequence.ShowLoading();
            LovePlusStartupTimingHistory.NotePostCopyrightLoadingStarted(loadingPhaseStartedAt);
            TrackHeartFrame();
            yield return InitializeDemoCoroutine();
            TrackHeartFrame();
            if (TryExportAndroidFriendModeTrace()) yield break;
            if (TryStartAndroidProfilePreview()) yield break;
            if (TryStartAndroidPresentationProbe()) yield break;
            if (TryStartAndroidScenarioReplay()) yield break;
            if (!synchronousLoading && titlePresentation.VisitCount == 0)
            {
                titlePresentation.enabled = false;
                try
                {
                    // Reveal the Title cross/logo entrance as soon as its 2D UI and
                    // script selection are ready; the 3D heroine finishes loading
                    // off-screen during the ~2.5s logo intro and walks in from the side.
                    yield return PrepareTitle();
                }
                finally { titlePresentation.enabled = true; }
            }
            else
            {
                ShowTitle();
            }
            // Ensure the post-copyright loading heart renders at least two distinct frames (~0.22s)
            // when copyright preloading finishes everything instantaneously, avoiding a 1-frame white flash.
            while (!synchronousLoading &&
                   startupSequence != null &&
                   startupSequence.Phase == LovePlusStartupPhase.Loading &&
                   observedHeartFrames < 2 &&
                   Time.realtimeSinceStartupAsDouble - loadingPhaseStartedAt < 0.30)
            {
                yield return null;
                TrackHeartFrame();
            }
            startupSequence.HideLoading();
            LovePlusStartupTimingHistory.NoteTitleVisible(Time.realtimeSinceStartupAsDouble);
            titlePresentation?.EnsureBgmStarted();
            if (!synchronousLoading)
            {
                StartCoroutine(FinishDeferredTitleBgmLoopCoroutine());
                StartCoroutine(RunPostTitleBackgroundWarmup());
            }
        }

        private IEnumerator RunPostTitleBackgroundWarmup()
        {
            var postTitleUiBudget = System.Diagnostics.Stopwatch.StartNew();
            const int postTitleSliceMs = 5;

            // Phase 1 (runs immediately during Title's ~2.5s cross/logo intro before menu buttons appear):
            // build Title-adjacent screens (SaveSelect & Settings/Options) across frames so tapping Title
            // menu items is 100% instant without adding a millisecond to the pre-Title Loading screen.
            yield return null;
            if (!saveSelectScreenBuilt)
            {
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/FileSelect/", postTitleUiBudget, postTitleSliceMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/FileSelect", postTitleUiBudget, postTitleSliceMs);
                CreateSaveSelectScreen();
                yield return null;
            }
            if (!gameSettingsOverlayBuilt)
            {
                CreateGameSettingsOverlay();
                yield return null;
            }
            if (!newGameScreenBuilt)
            {
                CreateNewGameScreen();
                yield return null;
            }
            if (!overwriteConfirmScreenBuilt)
            {
                CreateOverwriteConfirmScreen();
                yield return null;
            }

            // Phase 2: keep glTFast bandwidth exclusive to the Title BG Girl until her
            // off-screen outfit load finishes and she starts walking in.
            while (titleLoverAppearanceLoading)
                yield return null;
            backgroundWarmupDepth++;
            try
            {
                yield return LovePlus.Content.LovePlusResources.MountDeferredResourcesInBackground();
                _ = LovePlus.Content.LovePlusResources.PrefetchLooseTextureBytesAsync(PostTitleLooseTexturePrewarmPrefixes);
                // Prewarm Title-reachable Gallery & shared Components HD UI + catalogs first (<=4ms/frame)
                // so entering Gallery and stepping into submenus never hitches on cold PNG decoding or JSON parsing.
                const int gentleSliceMs = 4;
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/Components/", postTitleUiBudget, gentleSliceMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/Components", postTitleUiBudget, gentleSliceMs);
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/Gallery/", postTitleUiBudget, gentleSliceMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/Gallery", postTitleUiBudget, gentleSliceMs);
                eventGalleryCatalog ??= LovePlusEventGalleryCatalog.LoadResource();
                yield return null;
                specialGalleryCatalog ??= LovePlusSpecialGalleryCatalog.LoadResource();
                dreamGalleryCatalog ??= LovePlusDreamGalleryCatalog.LoadResource();
                bonusCollectionCatalog ??= LovePlusBonusCollectionCatalog.CreateDefault();
                yield return null;
                capsuleCatalog ??= LovePlusCapsuleGalleryCatalog.LoadResource();
                yield return null;
                if (!dailyScreenBuilt)
                {
                    yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                        "LovePlusDemo/UI/Schedule", postTitleUiBudget, postTitleSliceMs);
                    CreateDailyScreen();
                    yield return null;
                }
                if (!normalResultScreenBuilt)
                {
                    CreateNormalResultScreen();
                    yield return null;
                }
                if (!roomScreenBuilt)
                {
                    yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                        "LovePlusDemo/UI/RoomIconRedraw", postTitleUiBudget, postTitleSliceMs);
                    yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                        "LovePlusDemo/UI/Myroom", postTitleUiBudget, postTitleSliceMs);
                    CreateRoomScreen();
                    yield return null;
                }
                if (!todoScreenBuilt)
                {
                    CreateTodoScreen();
                    yield return null;
                }
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/Mail/", postTitleUiBudget, gentleSliceMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/Mail", postTitleUiBudget, gentleSliceMs);
                loverMailNativeCatalog ??= LovePlusFriendMailNativeCatalog.LoadFromResources();
                yield return null;
                if (!friendCommunicationsScreensBuilt)
                {
                    CreateFriendCommunicationsScreens();
                    yield return null;
                }
                if (!summaryScreenBuilt)
                {
                    CreateSummaryScreen();
                    yield return null;
                }
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/TownMap/", postTitleUiBudget, postTitleSliceMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/TownMap", postTitleUiBudget, postTitleSliceMs);
                LovePlus.Content.LovePlusResources.ClearPrefetchedLooseTextureBytes();
            }
            finally
            {
                backgroundWarmupDepth = Mathf.Max(0, backgroundWarmupDepth - 1);
            }
            StartBackgroundCharacterPrewarm();
        }

        private bool TryExportAndroidFriendModeTrace()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Debug.isDebugBuild) return false;
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                if (!intent.Call<bool>(
                        "getBooleanExtra", "loveplus.friend_trace_export", false))
                {
                    return false;
                }
                intent.Call("removeExtra", "loveplus.friend_trace_export");
            }
            startupSequence.HideLoading();
            ShowTitle();
            var path = Path.Combine(
                Application.persistentDataPath,
                "FriendModeDebug",
                "friend-mode-device-current.json");
            if (!TryWriteFriendModeDebugSnapshot(path, out var error))
            {
                Debug.LogError("LOVEPLUS_FRIEND_TRACE_EXPORT_FAILED: " + error);
            }
            else
            {
                Debug.Log("LOVEPLUS_FRIEND_TRACE_EXPORT_OK: " + path);
            }
            return true;
#else
            return false;
#endif
        }

        private bool TryStartAndroidProfilePreview()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!profilePreviewOnly) return false;
            startupSequence.HideLoading();
            ShowNewGameSetup();
            Debug.Log("LOVEPLUS_PROFILE_PREVIEW_READY: save writes disabled");
            return true;
#else
            return false;
#endif
        }

        private bool TryStartAndroidScenarioReplay()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Reuse the real script-bank path for device regressions. Only an
            // explicitly isolated development session may take this shortcut.
            if (!Debug.isDebugBuild || !isolatedDeviceAcceptance) return false;
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                var script = intent.Call<string>("getStringExtra", "loveplus.scenario_replay");
                if (string.IsNullOrWhiteSpace(script)) return false;
                intent.Call("removeExtra", "loveplus.scenario_replay");
                selectedScriptBankEntry = scriptBankCatalog.RequireEntry("script/" + script);
                scriptBankObjectIndex = intent.Call<int>("getIntExtra", "loveplus.scenario_object", 0);
                scriptBankEntrySelector = intent.Call<int>("getIntExtra", "loveplus.scenario_entry", 0);
                intent.Call("removeExtra", "loveplus.scenario_object");
                intent.Call("removeExtra", "loveplus.scenario_entry");
            }
            StartScriptBankReplay();
            startupSequence.HideLoading();
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                if (intent.Call<bool>("getBooleanExtra", "loveplus.skirt_probe", false))
                {
                    intent.Call("removeExtra", "loveplus.skirt_probe");
                    var probe = gameObject.AddComponent<LovePlusStorySkirtProbe>();
                    StartCoroutine(probe.Run(this));
                }
            }
            return true;
#else
            return false;
#endif
        }

        private static bool IsAndroidProfilePreviewRequested()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Debug.isDebugBuild) return false;
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                var requested = intent.Call<bool>(
                    "getBooleanExtra", "loveplus.profile_preview", false);
                if (requested) intent.Call("removeExtra", "loveplus.profile_preview");
                return requested;
            }
#else
            return false;
#endif
        }

        private bool TryStartAndroidPresentationProbe()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Debug.isDebugBuild) return false;
            var recordLoadProfile = false;
            var verifyReleaseCycles = false;
            var verifyCapturedTexturesOnly = false;
            var verifyCombinations = false;
            var benchmarkScenarioJson = false;
            string informationalStackTrace = null;
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                if (!intent.Call<bool>("getBooleanExtra", "loveplus.presentation_probe", false))
                    return false;
                intent.Call("removeExtra", "loveplus.presentation_probe");
                recordLoadProfile = intent.Call<bool>("getBooleanExtra", "loveplus.presentation_profile", false);
                intent.Call("removeExtra", "loveplus.presentation_profile");
                verifyReleaseCycles = intent.Call<bool>("getBooleanExtra", "loveplus.presentation_release_probe", false);
                intent.Call("removeExtra", "loveplus.presentation_release_probe");
                verifyCapturedTexturesOnly = intent.Call<bool>("getBooleanExtra", "loveplus.presentation_texture_only", false);
                intent.Call("removeExtra", "loveplus.presentation_texture_only");
                verifyCombinations = intent.Call<bool>("getBooleanExtra", "loveplus.presentation_combinations", false);
                intent.Call("removeExtra", "loveplus.presentation_combinations");
                benchmarkScenarioJson = intent.Call<bool>("getBooleanExtra", "loveplus.scenario_json_benchmark", false);
                intent.Call("removeExtra", "loveplus.scenario_json_benchmark");
                informationalStackTrace = intent.Call<string>("getStringExtra", "loveplus.presentation_log_stack");
                intent.Call("removeExtra", "loveplus.presentation_log_stack");
            }
            startupSequence.HideLoading();
            ShowInstructionDebug();
            gameObject.AddComponent<LovePlusPresentationDeviceProbe>()
                .Run(instructionDebugPage, scenarioFashionSession, recordLoadProfile, verifyReleaseCycles,
                    informationalStackTrace, verifyCapturedTexturesOnly, verifyCombinations, benchmarkScenarioJson);
            return true;
#else
            return false;
#endif
        }

        private Task startupPreparation;
        private Task hdUiCatalogPreparation;
        private Task materialPreparation;
        private Task voicePreparation;
        private Task textPreparation;
        private Task sceneCatalogPreparation;
        private Task<LovePlusCameraPresetDocument> cameraPreparation;
        private Task<LovePlusBackgroundDocument> backgroundPreparation;
        private Task<LovePlusEventSpriteDocument> eventSpritePreparation;
        private Task<LovePlusAudioDocument> audioPreparation;
        private Task<LovePlusTitlePresentationPack> titlePackPreparation;
        private Task<LovePlusPresentationDocument> presentationLoad;
        private Task<LovePlusPerformanceLibrary> externalPresentationLoad;
        private Task titleNativePreparation;
        private Task copyrightSharedCatalogsPreparation;
        private Task copyrightNativeMotionsStreamPreparation;
        private Task<(LovePlusScheduleContent Content, LovePlusStoryScenarioRouteCatalog Routes)> copyrightStoryContentPreparation;
        private Task<(string, LovePlusSaveDocument, LovePlusLoadedSave)?> copyrightSavePreviewTask;
        private string copyrightSavePreviewRoot;
        private string copyrightSavePreviewCursor;
        private Coroutine copyrightVisualPrewarmCoroutine;
        private ResourceRequest embeddedFallbackFontPreload;
        private const string TitleBgmIntroResource = "LovePlusDemo/Audio/Title/STRM_BGM_NLPP_001_intro";
        private const string TitleBgmLoopResource = "LovePlusDemo/Audio/Title/STRM_BGM_NLPP_001_loop";
        private LovePlus.Content.LovePlusResourceRequest startupFontRequest;
        private LovePlus.Content.LovePlusResourceRequest startupCharacterRequest;
        private LovePlus.Content.LovePlusResourceRequest titleBgmIntroRequest;
        private LovePlus.Content.LovePlusResourceRequest titleBgmLoopRequest;
        private Task<(string Name, LovePlus.Content.LovePlusVorbisDecoder.NativeDecodedPcm Pcm)> titleBgmIntroNativeDecode;
        private Task<(string Name, LovePlus.Content.LovePlusVorbisDecoder.NativeDecodedPcm Pcm)> titleBgmLoopNativeDecode;
        private AudioClip preparedTitleBgmIntroClip;
        private AudioClip preparedTitleBgmLoopClip;
        private bool pendingTitleBgmDeviceResetReload;
        private bool titleBgmPrebakedOffThread;
        private readonly HashSet<string> prewarmedTitlePackSprites = new HashSet<string>(StringComparer.Ordinal);

        private static readonly string[] StartupLooseTexturePrewarmPrefixes =
        {
            "LovePlusDemo/HighDefinition/UI/Title/",
            "LovePlusDemo/UI/Title",
            "LovePlusDemo/UI/StoryFooterRedraw",
            "LovePlusDemo/UI/StoryWindowRedraw",
            "LovePlusDemo/HighDefinition/UI/FileSelect/",
            "LovePlusDemo/UI/FileSelect",
        };

        private static readonly string[] PostTitleLooseTexturePrewarmPrefixes =
        {
            "LovePlusDemo/HighDefinition/UI/Components/",
            "LovePlusDemo/UI/Components",
            "LovePlusDemo/HighDefinition/UI/Gallery/",
            "LovePlusDemo/UI/Gallery",
            "LovePlusDemo/UI/Schedule",
            "LovePlusDemo/UI/RoomIconRedraw",
            "LovePlusDemo/UI/Myroom",
            "LovePlusDemo/HighDefinition/UI/Mail/",
            "LovePlusDemo/UI/Mail",
            "LovePlusDemo/HighDefinition/UI/TownMap/",
            "LovePlusDemo/UI/TownMap",
        };

        private IEnumerator PrepareDuringCopyright()
        {
            // Submit read-only resource work after the first copyright frame.
            // The copyright controller alone owns page order and duration.
            yield return null;
            StartCopyrightSavePreviewPrefetch();
            StartCopyrightStoryContentPrefetch();
            BeginStartupPreparation();
            StartCopyrightVisualPrewarmIfNeeded();
        }

        private void StartCopyrightStoryContentPrefetch()
        {
            if (synchronousLoading || copyrightStoryContentPreparation != null)
                return;
            copyrightStoryContentPreparation = Task.Run(
                () => (LovePlusStoryModeDemoContent.Create(), LovePlusStoryModeDemoContent.CreateRouteCatalog()));
        }

        private void StartCopyrightSharedCatalogsPrefetch(string defaultTextureRoot)
        {
            if (synchronousLoading || copyrightSharedCatalogsPreparation != null)
                return;
            copyrightSharedCatalogsPreparation = Task.Run(async () =>
            {
                try
                {
                    var scan = startupContentScan != null
                        ? await startupContentScan
                        : LovePlusExternalContentScanner.ScanFast(defaultTextureRoot);
                    if (scan != null && scan.Status == LovePlusContentScanStatus.Available)
                    {
                        LovePlusModelDebugLibrary.TryAcquireShared(scan, out _, out _);
                        var texRoot = !string.IsNullOrEmpty(scan.RootPath) ? scan.RootPath : defaultTextureRoot;
                        LovePlusFashionTextureLibrary.AcquireShared(texRoot);
                    }
                }
                catch
                {
                }
            });
        }

        private void StartCopyrightSavePreviewPrefetch()
        {
            if (synchronousLoading || copyrightSavePreviewTask != null || Debug.isDebugBuild)
                return;
            try
            {
                var candidateRoot = Path.Combine(Application.persistentDataPath, "LovePlusSaves");
#if UNITY_EDITOR
                var editorSaveRoot = Environment.GetEnvironmentVariable("LOVEPLUS_DEMO_SAVE_ROOT");
                if (!string.IsNullOrWhiteSpace(editorSaveRoot))
                    candidateRoot = Path.GetFullPath(editorSaveRoot);
#endif
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                if (LovePlusLocalBackup.Pending(candidateRoot))
                    return;
#endif
                var cursor = SaveSlotName(ReadDefaultSaveSlot());
                var previewStore = new LovePlusJsonSaveStore(candidateRoot);
                copyrightSavePreviewRoot = candidateRoot;
                copyrightSavePreviewCursor = cursor;
                copyrightSavePreviewTask = Task.Run(() =>
                    previewStore.TryResolveAndRestoreTitlePreview(cursor, out var resolvedSlot, out var doc, out var loaded)
                        ? (resolvedSlot, doc, loaded)
                        : ((string, LovePlusSaveDocument, LovePlusLoadedSave)?)null);
            }
            catch
            {
                copyrightSavePreviewTask = null;
            }
        }

        private void StartCopyrightVisualPrewarmIfNeeded()
        {
            if (synchronousLoading || copyrightVisualPrewarmCoroutine != null || startupSequence == null)
                return;
            copyrightVisualPrewarmCoroutine = StartCoroutine(PrewarmVisualsDuringCopyrightCoroutine());
        }

        private long ResolveCopyrightPrewarmFrameBudgetMs()
        {
            if (startupSequence == null)
                return 8L;
            if (startupSequence.Phase == LovePlusStartupPhase.Loading)
                return 12L;
            return startupSequence.IsLogoHoldingStatic ? 11L : 5L;
        }

        private IEnumerator PrewarmVisualsDuringCopyrightCoroutine()
        {
            // Never touch main-thread UI/character assets until ROM/content mount has succeeded
            // and HD UI catalogs have finished background parsing.
            while (!demoInitialized &&
                   startupSequence != null &&
                   (startupSequence.Phase == LovePlusStartupPhase.Konami ||
                    startupSequence.Phase == LovePlusStartupPhase.Production ||
                    startupSequence.Phase == LovePlusStartupPhase.PatchNotice))
            {
                if (hdUiCatalogPreparation != null && hdUiCatalogPreparation.IsCompleted)
                    break;
                yield return null;
            }

            if (demoInitialized || startupSequence == null ||
                (startupSequence.Phase != LovePlusStartupPhase.Konami &&
                 startupSequence.Phase != LovePlusStartupPhase.Production &&
                 startupSequence.Phase != LovePlusStartupPhase.PatchNotice))
            {
                copyrightVisualPrewarmCoroutine = null;
                yield break;
            }

            // If background save preview already resolved the opening girl during Konami,
            // kick off her opening character AssetBundle/GLB request 4-5s early.
            var startedOpeningGirlLoad = false;
            void TryKickoffOpeningGirlLoad()
            {
                if (startedOpeningGirlLoad || copyrightSavePreviewTask == null || !copyrightSavePreviewTask.IsCompletedSuccessfully)
                    return;
                startedOpeningGirlLoad = true;
                var preview = copyrightSavePreviewTask.Result;
                if (preview.HasValue)
                {
                    var girl = preview.Value.Item3?.Progression?.OpeningProfile?.Character ?? -1;
                    if (girl >= 0 && girl < OpeningCharacterResources.Length)
                        LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(OpeningCharacterResources[girl]);
                }
            }

            TryKickoffOpeningGirlLoad();
            var budget = System.Diagnostics.Stopwatch.StartNew();
            Func<long> budgetResolver = ResolveCopyrightPrewarmFrameBudgetMs;

            bool StillInCopyright() =>
                !demoInitialized &&
                startupSequence != null &&
                (startupSequence.Phase == LovePlusStartupPhase.Konami ||
                 startupSequence.Phase == LovePlusStartupPhase.Production ||
                 startupSequence.Phase == LovePlusStartupPhase.PatchNotice);

            if (StillInCopyright())
            {
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/Title/", budget, 8, budgetResolver);
            }
            TryKickoffOpeningGirlLoad();
            if (StillInCopyright())
            {
                LovePlusTitleOrnamentArt.EnsureCatalogLoaded();
                LovePlusTitleMenuArt.EnsureCatalogLoaded();
                int? previewTitleVariant = null;
                if (TryResolvePreviewTitleBackgroundVariantDuringCopyright(out var resolvedPreviewVariant))
                    previewTitleVariant = resolvedPreviewVariant;
                LovePlusTitleOrnamentArt.TryBuildPrewarmFilter(previewTitleVariant, out var copyrightTitleFilter);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/Title", budget, 8, budgetResolver, copyrightTitleFilter);
            }
            TryKickoffOpeningGirlLoad();
            TryMaterializePreparedTitleBgmIntro();
            while (StillInCopyright() && titlePackPreparation != null && !titlePackPreparation.IsCompleted)
                yield return null;
            if (StillInCopyright() && titlePackPreparation?.IsCompletedSuccessfully == true)
            {
                var prewarmVariant = TryResolvePreviewTitleBackgroundVariantDuringCopyright(out var v) ? v : 7;
                yield return PrewarmTitlePackSpritesCoroutine(
                    titlePackPreparation.Result, prewarmVariant, budget, 8, budgetResolver, StillInCopyright);
            }
            TryMaterializePreparedTitleBgmIntro();
            TryKickoffOpeningGirlLoad();
            if (StillInCopyright())
            {
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/StoryFooterRedraw", budget, 8, budgetResolver);
            }
            if (StillInCopyright())
            {
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/StoryWindowRedraw", budget, 8, budgetResolver);
            }
            if (StillInCopyright())
            {
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/FileSelect/", budget, 8, budgetResolver);
            }
            if (StillInCopyright())
            {
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/FileSelect", budget, 8, budgetResolver);
            }
            TryKickoffOpeningGirlLoad();
            copyrightVisualPrewarmCoroutine = null;
        }

        private void BeginStartupPreparation()
        {
            if (startupPreparation != null) return;
            LovePlusPerformanceLibrary.BeginPreloadBuiltInDocuments();
            LovePlusAudioContentLibrary.PreloadBuiltInCatalogs();
            LovePlusBackgroundContentLibrary.PreloadBuiltInCatalogs();
            BeginScriptBankPreparation();
            externalPresentationLoad ??= synchronousLoading
                ? Task.FromResult(LoadExternalPerformanceLibrary(startupContentScan.GetAwaiter().GetResult()))
                : Task.Run(async () =>
                    LoadExternalPerformanceLibrary(await startupContentScan));
            textPreparation = synchronousLoading ? Task.CompletedTask : LovePlusCatalogPreparation.ReadResourceBytesAsync(
                "LovePlusDemo/Runtime/Mail/textresource_jpn",
                LovePlusFriendMailTextCatalog.PrepareResourceData);
            var voiceLoader = gameObject.AddComponent<LovePlusExternalScenarioVoiceLoader>();
            voicePreparation = voiceLoader.PrepareIndexAsync(synchronous: synchronousLoading);
            materialPreparation = synchronousLoading ? Task.CompletedTask : Task.WhenAll(
                LovePlusNativeMaterialState.PrepareAsync(), LovePlusEmbeddedNativeMaterials.PrepareAsync(),
                LovePlusNativeLighting.PrepareAsync(), LovePlusNativeGazeSolver.PrepareAsync(),
                LovePlusNativeMotionCatalog.PrepareAsync(), LovePlusNativeSkirtState.PrepareAsync(),
                LovePlusNativePhysicsController.PrepareAsync(), LovePlusNativeAutoUpperPolicy.PrepareAsync());
            cameraPreparation = PrepareCatalog("LovePlusDemo/Runtime/unity_camera_presets_v1", LovePlusCameraPresetDocument.FromJson);
            backgroundPreparation = PrepareCatalog("LovePlusDemo/Runtime/unity_backgrounds_v1", LovePlusBackgroundDocument.FromJson);
            eventSpritePreparation = PrepareCatalog("LovePlusDemo/Runtime/unity_event_sprites_v1", LovePlusEventSpriteDocument.FromJson);
            audioPreparation = PrepareCatalog("LovePlusDemo/Runtime/unity_audio_v1", LovePlusAudioDocument.FromJson);
            titleNativePreparation = PrepareCatalog("LovePlusDemo/TitleNative", LovePlusTitleNativeDocument.PrepareResourceData);
            titlePackPreparation = PrepareTitlePackAsync();
            // Prepare immutable native rules under the existing white loading
            // page. This does not select an outfit or consume story randomness.
            var coordinatePreparation = Task.WhenAll(
                PrepareCatalog("LovePlusDemo/NativeFriendCoordinate", LovePlusNativeFriendCoordinate.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeFriendPrelude", LovePlusNativeFriendPrelude.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeFriendCasual", LovePlusNativeCasualCoordinate.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeFriendLocation", LovePlusNativeLocationCoordinate.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeSpecialCoordinate", LovePlusNativeSpecialCoordinate.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeVisibleFashion", LovePlusVisibleFashion.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeUmbrella", LovePlusScriptUmbrella.PrepareResourceData),
                PrepareCatalog("LovePlusDemo/NativeCoordinateMetadata", LovePlusCoordinateAccessories.PrepareResourceData));
            sceneCatalogPreparation = Task.WhenAll(cameraPreparation, backgroundPreparation, eventSpritePreparation,
                audioPreparation, titleNativePreparation, coordinatePreparation);
            presentationLoad = synchronousLoading
                ? PrepareCatalog("LovePlusDemo/Runtime/unity_presentation_v3", LovePlusPresentationDocument.FromJson)
                : !LovePlus.Content.LovePlusResources.IsExternalAvailable("LovePlusDemo/Runtime/unity_presentation_v3")
                    ? Task.Run(async () =>
                    {
                        var library = await externalPresentationLoad;
                        var timing = LovePlusModelLoadTiming.Start();
                        var document = library.ReadBuiltInPresentationFast();
                        LovePlusModelLoadTiming.Mark(timing, ReferenceEquals(document, library.Presentation)
                            ? "startup/embedded-presentation-reused" : "startup/embedded-presentation-parsed");
                        return document;
                    })
                    : LovePlusCatalogPreparation.ReadResourceAfterAsync(
                        "LovePlusDemo/Runtime/unity_presentation_v3", externalPresentationLoad, (bytes, library) =>
                        {
                            var timing = LovePlusModelLoadTiming.Start();
                            var document = library.ReadPresentation(bytes);
                            LovePlusModelLoadTiming.Mark(timing, ReferenceEquals(document, library.Presentation)
                                ? "startup/embedded-presentation-reused" : "startup/embedded-presentation-parsed");
                            return document;
                        });
            if (!synchronousLoading)
            {
                startupSequence?.BeginBackgroundPatchNoticePrefetch();
                StartCopyrightSavePreviewPrefetch();
                StartCopyrightStoryContentPrefetch();
                LovePlusTitleOrnamentArt.TryBuildPrewarmFilter(variant: null, out var prefetchTitleFilter);
                _ = LovePlus.Content.LovePlusResources.PrefetchLooseTextureBytesAsync(
                    StartupLooseTexturePrewarmPrefixes,
                    prefetchTitleFilter);
                StartCopyrightSharedCatalogsPrefetch(LovePlusExternalContentRoot.DefaultPath);
                if (LovePlus.Content.LovePlusResources.CanOpenReadStream("LovePlusDemo/Characters/NativeMotions"))
                {
                    copyrightNativeMotionsStreamPreparation = Task.Run(() =>
                    {
                        try { LovePlus.Content.LovePlusResources.PrepareReadStream("LovePlusDemo/Characters/NativeMotions"); }
                        catch { }
                    });
                }
                hdUiCatalogPreparation = LovePlusHighDefinitionUi.PrepareCatalogsAsync();
                startupFontRequest = embeddedFallbackFontPreload != null &&
                                     !LovePlus.Content.LovePlusResources.IsExternalAvailable(LovePlusFonts.FallbackResource)
                    ? new LovePlus.Content.LovePlusResourceRequest(
                        embeddedFallbackFontPreload,
                        () => embeddedFallbackFontPreload.asset)
                    : LovePlus.Content.LovePlusResources.LoadAsync<Font>(LovePlusFonts.FallbackResource);
                titleBgmPrebakedOffThread = Application.isMobilePlatform && !Application.isEditor;
                var prebakeCallback = titleBgmPrebakedOffThread
                    ? (Action<IntPtr, int>)LovePlusBgmOutputGain.ProcessNativeSamplesInPlace
                    : null;
                if (LovePlus.Content.LovePlusResources.IsRomDirect(TitleBgmIntroResource))
                {
                    titleBgmIntroNativeDecode = LovePlus.Content.LovePlusResources.DecodeRomVorbisToNativePcmAsync(
                        TitleBgmIntroResource, prebakeCallback);
                }
                else
                {
                    titleBgmIntroRequest = LovePlus.Content.LovePlusResources.LoadAsync<AudioClip>(TitleBgmIntroResource);
                }
                if (LovePlus.Content.LovePlusResources.IsRomDirect(TitleBgmLoopResource))
                {
                    titleBgmLoopNativeDecode = LovePlus.Content.LovePlusResources.DecodeRomVorbisToNativePcmAsync(
                        TitleBgmLoopResource, prebakeCallback);
                }
                else
                {
                    titleBgmLoopRequest = LovePlus.Content.LovePlusResources.LoadAsync<AudioClip>(TitleBgmLoopResource);
                }
            }
            else
            {
                hdUiCatalogPreparation = Task.CompletedTask;
            }
            // Observe every task even if a required catalog fails before its consumer.
            startupPreparation = Task.WhenAll(textPreparation, voicePreparation, materialPreparation,
                sceneCatalogPreparation, titlePackPreparation, presentationLoad, externalPresentationLoad,
                scriptBankPreparation, hdUiCatalogPreparation);
        }

        private IEnumerator InitializeDemoCoroutine()
        {
            var timing = LovePlusModelLoadTiming.Start();
            // Render the loading heart after the copyright pages before setup begins.
            yield return null;
            BeginStartupPreparation();
            if (synchronousLoading) InitializePersistentSession();
            else yield return InitializePersistentSessionCoroutine();
            if (!synchronousLoading && persistentSession?.HasLoadedSave == true)
            {
                var openingGirl = persistentSession.Progression.OpeningProfile.Character;
                if (openingGirl >= 0 && openingGirl < OpeningCharacterResources.Length)
                    LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(OpeningCharacterResources[openingGirl]);
            }
            LovePlusModelLoadTiming.Mark(timing, "startup/persistent-session");
            const string fontResource = LovePlusFonts.FallbackResource;
            if (!synchronousLoading)
            {
                while (!startupFontRequest.isDone) yield return null;
            }
            uiFont = (startupFontRequest?.asset as Font) ?? LovePlus.Content.LovePlusResources.Load<Font>(fontResource);
            if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            LovePlusFonts.Configure(gameSettings, uiFont);
            uiFont = LovePlusFonts.Current(LovePlusFontRole.Interface) ?? uiFont;
            foreach (var text in GetComponentsInChildren<Text>(true)) LovePlusFonts.Bind(text, uiFont);
            LovePlusModelLoadTiming.Mark(timing, "startup/font");
            if (!synchronousLoading && copyrightStoryContentPreparation != null)
            {
                while (!copyrightStoryContentPreparation.IsCompleted) yield return null;
                var preparedStoryContent = copyrightStoryContentPreparation.GetAwaiter().GetResult();
                storyModeContent = preparedStoryContent.Content;
                storyModeRoutes = preparedStoryContent.Routes;
            }
            else
            {
                storyModeContent = LovePlusStoryModeDemoContent.Create();
                storyModeRoutes = LovePlusStoryModeDemoContent.CreateRouteCatalog();
            }
            RecreateStoryModeSession();
            selectedScene = storyFlow.Scenes[0];
            activeOpeningProfile = persistentSession.Progression.OpeningProfile;
            RefreshDialogueTextResolver();

            CreateEventSystem();
            while (!materialPreparation.IsCompleted) yield return null;
            materialPreparation.GetAwaiter().GetResult();
            if (!synchronousLoading)
            {
                while (!externalPresentationLoad.IsCompleted) yield return null;
                startupPerformanceLibrary = externalPresentationLoad.GetAwaiter().GetResult();
                CreateWorldRoots();
                EnsureScenarioFashionSession();
                if (startupPerformanceLibrary == null)
                {
                    // Fallback only when external models are unavailable.
                    startupCharacterRequest ??= LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(BaselineCharacterResource);
                    while (startupCharacterRequest != null && !startupCharacterRequest.isDone) yield return null;
                    SwitchCharacterVisual(BaselineCharacterResource);
                }
                LovePlusModelLoadTiming.Mark(timing, "startup/world-prerequisites");
            }
            else
            {
                while (!externalPresentationLoad.IsCompleted) yield return null;
                startupPerformanceLibrary = externalPresentationLoad.GetAwaiter().GetResult();
                LovePlusModelLoadTiming.Mark(timing, "startup/world-prerequisites");
                CreateWorldRoots();
                EnsureScenarioFashionSession();
                if (startupPerformanceLibrary == null && LovePlus.Content.LovePlusResources.MountedRoot == null)
                    SwitchCharacterVisual(BaselineCharacterResource);
            }
            LovePlusModelLoadTiming.Mark(timing, "startup/world-ready");
            if (hdUiCatalogPreparation != null)
            {
                while (!hdUiCatalogPreparation.IsCompleted) yield return null;
            }
            if (!synchronousLoading)
            {
                // Only await the short ~11s intro clip before showing Title; the ~115s loop
                // clip finishes off-thread decode + gain prebake and attaches seamlessly during intro.
                while ((titleBgmIntroNativeDecode != null && !titleBgmIntroNativeDecode.IsCompleted) ||
                       (titleBgmIntroRequest != null && !titleBgmIntroRequest.isDone))
                {
                    yield return null;
                }
                TryMaterializePreparedTitleBgmIntro();
            }
            while (!titlePackPreparation.IsCompleted) yield return null;
            titlePresentationPack = titlePackPreparation.GetAwaiter().GetResult();
            if (titleNativePreparation != null)
            {
                while (!titleNativePreparation.IsCompleted) yield return null;
            }
            // Pre-decode heavy HD UI PNGs across frames (<=18ms slice while covered by Loading)
            // before each screen so the 5 FPS loading heart stays smooth with half the yield overhead.
            var uiBudget = System.Diagnostics.Stopwatch.StartNew();
            const int loadingUiSliceBudgetMs = 18;
            bool ShouldYieldUiSlice()
            {
                if (synchronousLoading || uiBudget.ElapsedMilliseconds < loadingUiSliceBudgetMs)
                    return false;
                uiBudget.Restart();
                return true;
            }

            if (!synchronousLoading)
            {
                Func<string, bool> activeTitleOrnamentFilter = null;
                var resolvedTitleVariant = 7;
                if (TryResolveInitialTitleBackgroundVariantForPrewarm(titlePresentationPack, out var activeTitleVariant))
                {
                    resolvedTitleVariant = activeTitleVariant;
                    LovePlusTitleOrnamentArt.TryBuildPrewarmFilter(activeTitleVariant, out activeTitleOrnamentFilter);
                }
                yield return LovePlusHighDefinitionUi.PrewarmCatalogTexturesCoroutine(
                    "LovePlusDemo/HighDefinition/UI/Title/", uiBudget, loadingUiSliceBudgetMs);
                yield return LovePlus.Content.LovePlusResources.PrewarmLooseSpritesCoroutine(
                    "LovePlusDemo/UI/Title", uiBudget, loadingUiSliceBudgetMs, null, activeTitleOrnamentFilter);
                yield return PrewarmTitlePackSpritesCoroutine(
                    titlePresentationPack, resolvedTitleVariant, uiBudget, loadingUiSliceBudgetMs, null, null);
                if (ShouldYieldUiSlice()) yield return null;
            }
            CreateTitleScreen();
            if (ShouldYieldUiSlice()) yield return null;
            if (synchronousLoading)
            {
                CreateSaveSelectScreen();
                CreateNewGameScreen();
                CreateOverwriteConfirmScreen();
                CreateDailyScreen();
                CreateNormalResultScreen();
                CreateSceneSelectScreen();
                CreateScriptBankSelectScreen();
                CreateScriptBankDetailScreen();
            }
            else
            {
                EnsureDeferredGameplayScreenRoots();
                EnsureDeferredDebugScreenRoots();
            }
            LovePlusModelLoadTiming.Mark(timing, "startup/title-and-selection-ui");
            if (ShouldYieldUiSlice()) yield return null;
            if (textPreparation != null)
            {
                while (!textPreparation.IsCompleted) yield return null;
                textPreparation.GetAwaiter().GetResult();
            }
            CreateDialogueScreen();
            if (ShouldYieldUiSlice()) yield return null;
            if (synchronousLoading)
            {
                CreateRoomScreen();
                CreateTodoScreen();
                CreateFriendCommunicationsScreens();
                CreateSummaryScreen();
                CreateGameSettingsOverlay();
            }
            else
            {
                gameSettings ??= LovePlusGameSettingsStore.Load();
                ApplyGameSettings();
            }
            LovePlusModelLoadTiming.Mark(timing, "startup/gameplay-ui");
            while (!startupPreparation.IsCompleted)
            {
                yield return null;
            }
            startupPreparation.GetAwaiter().GetResult();
            // The external library has already parsed both documents for
            // startup fashion. Retain that verified work for later model on.
            startupPerformanceLibrary = externalPresentationLoad.GetAwaiter().GetResult();
            sceneCatalogPreparation.GetAwaiter().GetResult();
            var configure = ConfigureScenarioPresentationCoroutine(
                presentationLoad.GetAwaiter().GetResult(), startupPerformanceLibrary.Fashion,
                cameraPreparation.GetAwaiter().GetResult(), backgroundPreparation.GetAwaiter().GetResult(),
                eventSpritePreparation.GetAwaiter().GetResult(), audioPreparation.GetAwaiter().GetResult());
            while (configure.MoveNext())
            {
                if (!synchronousLoading) yield return configure.Current;
            }
            if (!synchronousLoading) yield return null;
            EnsureScriptBankCatalogLoaded();
            if (!synchronousLoading) yield return null;
            LovePlusModelLoadTiming.Mark(timing, "startup/catalogs-and-binding");
            if (synchronousLoading)
            {
                CreateModelInspectionPage();
                CreateModelCommandTestPage();
                CreateInstructionDebugPage();
                LovePlusModelLoadTiming.Mark(timing, "startup/debug-ui");
            }
            while (!backgroundResourcePreparation.IsCompleted) yield return null;
            backgroundResourcePreparation.GetAwaiter().GetResult();
            demoInitialized = true;
        }

        private bool backgroundCharacterPrewarmStarted;

        private void StartBackgroundCharacterPrewarm()
        {
            if (backgroundCharacterPrewarmStarted || scenarioFashionSession == null || startupPerformanceLibrary == null)
                return;
            backgroundCharacterPrewarmStarted = true;
            _ = PrepareBackgroundCharactersAsync();
        }

        private async Task PrepareBackgroundCharactersAsync()
        {
            try
            {
                // Let the Title Girl finish her off-screen outfit load uncontested
                // before prewarming baseline character resources in the background.
                while (titleLoverAppearanceLoading)
                    await Task.Yield();
                backgroundWarmupDepth++;
                try
                {
                    int? onlyLoverAxis = null;
                    if (persistentSession?.HasLoadedSave == true)
                    {
                        var loverGirl = persistentSession.Progression.FriendMode.LoverGirlId;
                        if (loverGirl >= 0 && loverGirl < OpeningCharacterResources.Length)
                            onlyLoverAxis = loverGirl;
                    }
                    await scenarioFashionSession.PrepareResourcesAsync(onlyLoverAxis);
                }
                finally
                {
                    backgroundWarmupDepth = Mathf.Max(0, backgroundWarmupDepth - 1);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("LOVEPLUS_BACKGROUND_PREWARM_DEFERRED: " + exception.Message);
            }
        }

        private void EnsureScenarioFashionSession()
        {
            if (scenarioFashionSession != null) return;
            // Move a published character as a unit, including clothing and held
            // items. The original coordinate root also owns the camera and furniture.
            scenarioActorRoot = new GameObject("Scenario actor placement").transform;
            scenarioActorRoot.SetParent(characterPresentation.transform, false);
            scenarioActorRoot.gameObject.layer = characterPresentation.gameObject.layer;
            scenarioFashionSession = new LovePlusExternalModelCommandSession(
                scenarioActorRoot, characterAvatar, startupPerformanceLibrary,
                startupContentScan?.Status == TaskStatus.RanToCompletion ? startupContentScan.Result : null);
            scenarioFashionSession.BindCharacterCamera(worldCamera);
            scenarioFashionSession.ConfigureCharacterOutline(
                gameSettings?.EnableCharacterOutline == true,
                () => loverPhotographyPreview != null ||
                      loverPhotography != null ||
                      storyPhotographyDriver != null ||
                      eventSpritePresentation?.IsVisible == true);
            scenarioFashionSession.BindCharacterItemCommandRuntime(() => scenarioDriver?.Runtime);
            scenarioFashionSession.PresentBoxVisibilityChanged += OnPresentBoxVisibilityChanged;
            scenarioFashionSession.NativeBodyMotionStarted += motion =>
                scenarioDriver?.Runtime?.ObserveNativeMotionStart(motion);
        }

        private void Start()
        {
            var arguments = Environment.GetCommandLineArgs();
            var friendTraceFlag = Array.IndexOf(arguments, "-loveplusFriendTraceExport");
            if (friendTraceFlag >= 0)
            {
                var outputPath = friendTraceFlag + 1 < arguments.Length
                    ? arguments[friendTraceFlag + 1]
                    : Path.Combine(
                        Application.persistentDataPath,
                        "FriendModeDebug",
                        "friend-mode-editor-current.json");
                if (!TryWriteFriendModeDebugSnapshot(outputPath, out var error))
                {
                    Debug.LogError("LOVEPLUS_FRIEND_TRACE_EXPORT_FAILED: " + error);
                    Application.Quit(1);
                }
                else
                {
                    Debug.Log("LOVEPLUS_FRIEND_TRACE_EXPORT_OK: " +
                              Path.GetFullPath(outputPath));
                    Application.Quit(0);
                }
                return;
            }
            var characterSmokeFlag = Array.IndexOf(arguments, "-loveplusCharacterSmoke");
            if (characterSmokeFlag >= 0)
            {
                var characterOutputDirectory = characterSmokeFlag + 1 < arguments.Length
                    ? arguments[characterSmokeFlag + 1]
                    : Path.Combine(Application.persistentDataPath, "CharacterScreenshots");
                Screen.SetResolution(360, 640, false);
                StartCoroutine(RunCharacterPreview(characterOutputDirectory));
                return;
            }
            var smokeFlag = Array.IndexOf(arguments, "-loveplusSmoke");
            if (smokeFlag < 0)
            {
                return;
            }

            var outputDirectory = smokeFlag + 1 < arguments.Length
                ? arguments[smokeFlag + 1]
                : Path.Combine(Application.persistentDataPath, "Screenshots");
            Screen.SetResolution(360, 640, false);
            StartCoroutine(RunAutomatedPreview(outputDirectory));
        }

        private IEnumerator RunCharacterPreview(string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            yield return new WaitForSecondsRealtime(1f);
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            summaryRoot.SetActive(false);
            fullBleedBackdrop.SetActive(false);
            dialogueRoot.SetActive(true);
            roomRoot.SetActive(false);
            dialogueSpeakerText.text = "模型检查";
            SetScenarioHud("p000 三角色轴", "MODEL");
            backgroundPresentation.SetBackground(55, 0);
            ResetPortableScreenBoundary("three-character-preview");
            var labels = new[] { "高岭爱花", "小早川凛子", "姊崎宁宁" };
            for (var character = 0; character < labels.Length; character++)
            {
                ConfigureOpeningCharacter(character);
                if (character == 2)
                {
                    // Exact script/a000 work-scene sequence used by the user's
                    // 3DS reference: cloth 252 is not final until item 8 is added.
                    fashionPresentation.SetCloth(252, 0, 2);
                    fashionPresentation.AddItem(8, 2);
                }
                characterRoot.SetActive(true);
                dialogueLineText.text = character == 2
                    ? $"{labels[character]} · Dixie's 原始制服组合"
                    : $"{labels[character]} · Android 基线模型";
                yield return new WaitForSecondsRealtime(0.75f);
                yield return StartCoroutine(CaptureScreenshotAndWait(
                    Path.Combine(outputDirectory, $"character-{character}.png")));
            }
            Debug.Log("LOVEPLUS_P000_THREE_CHARACTER_PREVIEW_COMPLETE");
            Application.Quit(0);
        }

        private static IEnumerator CaptureScreenshotAndWait(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            ScreenCapture.CaptureScreenshot(path, 2);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    // CaptureScreenshot finishes at the end of a rendered frame. Keep
                    // this presentation alive for one more frame before switching the
                    // preview model so the screenshot cannot inherit the next label.
                    yield return new WaitForEndOfFrame();
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.05f);
            }
            throw new IOException($"Timed out while writing screenshot: {path}");
        }

        private void RefreshAppearanceLoadingHold()
        {
            if (scenarioFashionSession?.IsAppearanceLoading == true && !titleLoverAppearanceLoading && !vrCameraActive ||
                backgroundPresentation?.IsLoading == true || eventSpritePresentation?.IsLoading == true)
                appearanceLoadingHold ??= startupSequence.HoldLoading();
            else
            {
                appearanceLoadingHold?.Dispose();
                appearanceLoadingHold = null;
            }
        }

        private void Update()
        {
            TickRuntimeDiagnostics();
            TickMicrophoneAndVoiceSubsystem();
            TickPendingLidWakeOutsideLplus();
            if (scenarioActorRoot != null)
            {
                var activeGirl = scenarioFashionSession?.IsActive == true
                    ? scenarioFashionSession.SelectedStoryGirl
                    : actorShadowGirl;
                var nativeHeight = LovePlusNativeSceneObjects.CharacterHeightOffsetMeters(activeGirl);
                var route = scenarioDriver?.Runtime?.CurrentScenarioObject?.route?.Key;
                var seatedFraming = cameraPresentation?.RequiresSeatedTableFraming == true;
                var routeHeight = seatedFraming ? route switch
                {
                    0x01003d007c000000UL or 0x01003d00dd000000UL => .020f, // a061 15, 39: support the elbows and forearm.
                    0x01003d00f0000000UL => .040f, // a061 object 42: clear the resting hand.
                    0x01007400d7000000UL => .042f, // a116 object 20: clear the wrist at the dining table.
                    // k103 object 106 and k125 object 11 use a shallower elbow adjustment.
                    0x0b006702bd030000UL or 0x0b007d00c9000000UL => -.025f,
                    // k055 20, k103 104, 105, 107–109, 111, 159, k116 18, k154 16.
                    0x0b00370016070000UL or 0x0b006702bd010000UL or 0x0b006702bd020000UL or
                    0x0b006702be010000UL or 0x0b006702be020000UL or 0x0b006702be030000UL or
                    0x0b006702bf020000UL or 0x0b0067044c000000UL or 0x0b007400b4000000UL or
                    0x0b009a0019000000UL => -.045f,
                    _ => 0f
                } : 0f;
                var height = routeHeight != 0f ? routeHeight : nativeHeight;
                var side = 0f;
                if (seatedFraming && cameraPresentation.CurrentSelector == 95u)
                {
                    var background = backgroundPresentation?.Current?.Resource.background_id;
                    if (background == 10765u && route != RinkoLibraryNapRoute && HasRinkoLibraryFraming(route ?? 0UL))
                    {
                        // Negative local X brings Rinko back toward the middle after panning toward the book.
                        side = -.085f;
                    }
                }
                if ((RinkoTableContactHeight(route ?? 0UL) ?? NeneMealContactHeight()) is float contactHeight)
                {
                    var targetHeight = contactHeight != 0f ? contactHeight : nativeHeight;
                    height = Mathf.MoveTowards(scenarioActorRoot.localPosition.y, targetHeight, .27f * Time.unscaledDeltaTime);
                }
                if (cameraPresentation?.HasPortraitLplusTable == true)
                {
                    var contact = (cameraPresentation.CurrentSelector, scenarioFashionSession?.CurrentMotionSelector) switch
                    {
                        (95u, 531u or 629u) => -.045f,
                        (95u, 534u or 555u) => -.040f,
                        (177u, 629u or 793u or 794u or 795u) => .046f,
                        _ => 0f
                    };
                    if (contact != 0f && !scenarioFashionSession.IsCurrentMotionResource((short)scenarioFashionSession.CurrentMotionSelector))
                        contact = 0f;
                    var targetHeight = contact != 0f ? contact : nativeHeight;
                    height = Mathf.MoveTowards(scenarioActorRoot.localPosition.y, targetHeight, .27f * Time.unscaledDeltaTime);
                }
                var placement = new Vector3(side, height, 0f);
                if (scenarioActorRoot.localPosition != placement) scenarioActorRoot.localPosition = placement;
            }
            standaloneLplusTable?.Tick();
            if (!demoInitialized)
            {
                return;
            }
            if (loverScriptStatus?.IsVisible == true)
            {
                if (LovePlusNavigationInput.BackPressed) loverScriptStatus.HideImmediately();
                return;
            }
            if (friendProgressPanel != null && friendProgressPanel.IsVisible)
            {
                if (LovePlusNavigationInput.BackPressed) friendProgressPanel.Hide();
                return;
            }
            UpdateDeviceRecoveryAcceptance();
            if (roomSleepTransition?.IsSleepTransition != true) UpdateLoverHomeClock();
            UpdateVrCamera();
            RefreshAppearanceLoadingHold();
            if (scenarioFashionSession?.IsActive == true)
            {
                scenarioFashionSession.Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f));
            }
            if (!loverRenewalPaused) GetRegisteredLegacySkinship(scenarioDriver?.Runtime)?.SampleFaceStrength();
            UpdateActorShadow();
            // Resource preparation now yields frames that did not exist during
            // synchronous loading. Keep those frames out of the gameplay clock.
            if (!startupSequence.IsLoading)
                PumpFriendPendingMail(Time.unscaledDeltaTime);
            UpdateScenarioViewportLayout();
            UpdateSaveSelectAnimation(Time.unscaledDeltaTime);
            UpdateProfileCursor();
            UpdateTitleFullscreenLayout();
            if (scriptBankSelectRoot != null &&
                scriptBankSelectRoot.activeInHierarchy &&
                Mathf.Abs(
                    ((RectTransform)scriptBankSelectRoot.transform).rect.height -
                    scriptBankLayoutHeight) > 0.5f)
            {
                RefreshScriptBankList();
            }
            if (scriptBankDetailRoot != null &&
                scriptBankDetailRoot.activeInHierarchy &&
                Mathf.Abs(
                    ((RectTransform)scriptBankDetailRoot.transform).rect.height -
                    scriptBankDetailLayoutHeight) > 0.5f)
            {
                RefreshScriptBankDetail();
            }
            RefreshScenarioLocationFromBackground();
            RefreshScenarioStatusVisibilityIfChanged();
            UpdateMyroomInteractionTest();
            if (dateTravelDebugExit != null) dateTravelDebugExit.transform.SetAsLastSibling();
            UpdateStoryPhotography();
            loverDateFreeTime?.AdvancePresentation();
            callingDateFreeTime?.AdvancePresentation();
            if ((roomRoot != null && roomRoot.activeInHierarchy) ||
                (dailyRoot != null && dailyRoot.activeInHierarchy) ||
                (loverRoomShellRoot != null && loverRoomShellRoot.activeInHierarchy))
            {
                if (Screen.width != lastRoomBackdropScreenWidth ||
                    Screen.height != lastRoomBackdropScreenHeight ||
                    Screen.safeArea != lastRoomBackdropSafeArea)
                {
                    ResizeRoomBackdrops();
                }
            }
            if (roomSleepTransition?.IsSleepTransition == true) return;
            if (capsulePlayback != null && LovePlusNavigationInput.GamepadStartPressed)
            {
                FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop);
                return;
            }
            if (startupSequence.IsLoading)
            {
                if (capsulePlayback != null && LovePlusNavigationInput.BackPressed)
                    FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop);
                return;
            }
            if (questRewardOverlay?.activeInHierarchy == true) return;
            if (loverPasswordNoticeRoot?.activeInHierarchy == true)
            {
                if (LovePlusNavigationInput.BackPressed) ConfirmLoverPasswordRewardNotice();
                return;
            }
            if (storyFailureOverlay?.activeInHierarchy == true)
            {
                if (LovePlusNavigationInput.BackPressed) ClearStoryFailureNotice();
                return;
            }
            TryDispatchLoverAutomaticAppointment();
            UpdateLoverIncomingTelephone();
            UpdateLoverResultMail();
            UpdateLoverFoodInput();
            UpdateTravelFoodInput();
            UpdateTravelHome();
            RefreshScenarioInteractionHints();
            UpdateArchiveFoodKvs();
            UpdateScheduledFoodKvs();
            UpdateLplusFoodKvs();
            if (!IsDreamGalleryPlaying && LovePlusNavigationInput.BackPressed)
            {
                if (titleSettingsTransitionBusy || eventGallerySkipInProgress || eventGalleryEntryCover != null ||
                    friendScheduleTransitionActive || LoverScheduleTransitionActive || loverScheduleResultContinue != null) return;
                if (weatherDebugPage != null && weatherDebugPage.activeInHierarchy)
                {
                    RetireWeatherDebugUi(ref weatherDebugPage);
                    ReturnToGameDebugMenu();
                    return;
                }
                if (dateTravelDebugPage != null && dateTravelDebugPage.activeInHierarchy)
                {
                    BackFromDateTravelDebugPage(dateTravelDebugPage);
                    return;
                }
                if (travelDreamDebugPage != null && travelDreamDebugPage.activeInHierarchy)
                {
                    BackFromTravelDreamDebugPage(travelDreamDebugPage);
                    return;
                }
                if (voiceBlowDebugPage != null && voiceBlowDebugPage.activeInHierarchy)
                {
                    BackFromVoiceBlowDebugPage(voiceBlowDebugPage);
                    return;
                }
                if (HandleVrCameraBackPressed()) return;
                if (storyPhotographyDriver != null)
                {
                    RequestCloseStoryPhotography();
                    return;
                }
                if (FinishWeatherDebugTest()) return;
                if (FinishDateTravelDebugTest()) return;
                if (FinishTravelDreamDebugTest()) return;
                if (FinishVoiceBlowDebugTest()) return;
                if (FinishMyroomDebugTest()) return;
                if (dataManagementUi != null && dataManagementUi.IsVisible)
                {
                    dataManagementUi.Back();
                    return;
                }
                if (eventGalleryUi != null && eventGalleryUi.IsVisible)
                {
                    eventGalleryUi.Back();
                    return;
                }
                if (eventGalleryReplay)
                {
                    ReturnToEventGallery();
                    return;
                }
                if (IsDeferredScene)
                {
                    CancelLoverDeferred(loverDeferred);
                    return;
                }
                if (capsulePlayback != null)
                {
                    FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop);
                    return;
                }
                if (settingsOverlay != null && settingsOverlay.IsVisible)
                {
                    settingsOverlay.Back();
                    return;
                }
                if (titleOptionsRoot != null && titleOptionsRoot.activeInHierarchy)
                {
                    BackFromTitleOptions();
                    return;
                }
                if (dialogueRoot != null &&
                    dialogueRoot.activeInHierarchy &&
                    activePlayMode == DemoPlayMode.ScriptBankReplay &&
                    !GalleryReplayOwnsDialogue &&
                    weatherDebugOriginal == null &&
                    selectedScriptBankEntry != null)
                {
                    SkipScriptBankReplay();
                    return;
                }
                if (scriptBankDetailRoot != null &&
                    scriptBankDetailRoot.activeInHierarchy)
                {
                    ShowScriptBankSelect();
                    return;
                }
                if (scriptBankSelectRoot != null &&
                    scriptBankSelectRoot.activeInHierarchy)
                {
                    BackFromScriptBankSelect();
                    return;
                }
                ShowTitle();
            }
        }

        private IEnumerator InitializePersistentSessionCoroutine()
        {
            if (synchronousLoading)
            {
                BeginInitializePersistentSession(out var syncSaveRoot, out var syncCanLoad);
                if (syncCanLoad) FinishInitializePersistentSession(syncSaveRoot, persistentSession.TryLoad());
                yield break;
            }
            PreparePersistentSessionStore(out var saveRoot, out var canResolve);
            if (!canResolve)
            {
                persistentSession = new LovePlusPersistentSession(
                    saveStore, "title-preview-empty", localNowProvider: () => LoverDeviceNow);
                yield break;
            }
            var store = saveStore;
            var legacyCursor = SaveSlotName(ReadDefaultSaveSlot());
            Task<(string, LovePlusSaveDocument, LovePlusLoadedSave)?> loadTask;
            if (copyrightSavePreviewTask != null &&
                string.Equals(copyrightSavePreviewRoot, saveRoot, StringComparison.Ordinal) &&
                string.Equals(copyrightSavePreviewCursor, legacyCursor, StringComparison.Ordinal))
            {
                loadTask = copyrightSavePreviewTask;
            }
            else
            {
                loadTask = Task.Run(() =>
                    store.TryResolveAndRestoreTitlePreview(legacyCursor, out var resolvedSlot, out var doc, out var loaded)
                        ? (resolvedSlot, doc, loaded)
                        : ((string, LovePlusSaveDocument, LovePlusLoadedSave)?)null);
            }
            copyrightSavePreviewTask = null;
            while (!loadTask.IsCompleted) yield return null;
            var prepared = loadTask.GetAwaiter().GetResult();
            if (prepared.HasValue)
            {
                persistentSession = LovePlusPersistentSession.CreateFromPreloaded(
                    saveStore, prepared.Value.Item1, prepared.Value.Item2, prepared.Value.Item3,
                    localNowProvider: () => LoverDeviceNow);
            }
            else
            {
                persistentSession = new LovePlusPersistentSession(
                    saveStore, "title-preview-empty", localNowProvider: () => LoverDeviceNow);
            }
            FinishInitializePersistentSession(saveRoot, prepared.HasValue);
        }

        private void InitializePersistentSession()
        {
            BeginInitializePersistentSession(out var saveRoot, out var canLoad);
            if (canLoad) FinishInitializePersistentSession(saveRoot, persistentSession.TryLoad());
        }

        private void PreparePersistentSessionStore(out string saveRoot, out bool canResolve)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.InitializePersistentSession").Auto();
            friendModeDebugTracker.Reset();
            gameSettings = LovePlusGameSettingsStore.Load();
            saveRoot = Path.Combine(Application.persistentDataPath, "LovePlusSaves");
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Debug.isDebugBuild)
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
                {
                    var isolated = intent.Call<bool>("getBooleanExtra", "loveplus.friend_acceptance", false);
                    isolatedDeviceAcceptance = isolated;
                    intent.Call("removeExtra", "loveplus.friend_acceptance");
                    var acceptanceCase = intent.Call<string>("getStringExtra", "loveplus.acceptance_case");
                    intent.Call("removeExtra", "loveplus.acceptance_case");
                    saveRoot = LovePlusDeviceAcceptanceSaves.ResolveRecoveryRoot(
                        Application.persistentDataPath, Debug.isDebugBuild, isolated, acceptanceCase);
                    ConfigureDeviceRecoveryAcceptance(saveRoot, acceptanceCase);
                    if (isolated) Debug.Log("LOVEPLUS_DEVICE_ACCEPTANCE_SAVE_ROOT: " + saveRoot);
                }
            }
#endif
#if UNITY_EDITOR
            // PlayMode smoke tests must never reuse or overwrite a developer's
            // real Editor save slots. Production builds cannot see this
            // process-environment override.
            var editorSaveRoot = Environment.GetEnvironmentVariable(
                "LOVEPLUS_DEMO_SAVE_ROOT");
            if (!string.IsNullOrWhiteSpace(editorSaveRoot))
            {
                saveRoot = Path.GetFullPath(editorSaveRoot);
            }
#endif
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (LovePlusLocalBackup.Pending(saveRoot))
            {
                try
                {
                    LovePlusLocalBackup.Activate(saveRoot);
                }
                catch (Exception error)
                {
                    Debug.LogWarning("Local backup activation: " + error.GetType().Name);
                    if (!Directory.Exists(saveRoot) && LovePlusLocalBackup.Pending(saveRoot)) throw;
                }
            }
#endif
            gallerySaveRoot = saveRoot;
            ObserveCapsuleBootSource(saveRoot);
            saveStore = new LovePlusJsonSaveStore(saveRoot);
            // Seed at process startup, but this initial read is a title
            // preview. Its pending retry must not rewind the stream before the
            // player has actually chosen a file (possibly DATA02).
            _ = ProcessRandom;
            if (profilePreviewOnly)
            {
                Debug.Log("LOVEPLUS_PROFILE_PREVIEW_SESSION: save load skipped");
                canResolve = false;
                return;
            }
            canResolve = true;
        }

        private void BeginInitializePersistentSession(out string saveRoot, out bool canLoad)
        {
            PreparePersistentSessionStore(out saveRoot, out var canResolve);
            var titleSlot = canResolve ? saveStore.ResolveTitlePreviewSlot(SaveSlotName(ReadDefaultSaveSlot())) : null;
            persistentSession = new LovePlusPersistentSession(saveStore, titleSlot ?? "title-preview-empty", localNowProvider: () => LoverDeviceNow);
            if (!canResolve)
            {
                canLoad = false;
                return;
            }
            canLoad = titleSlot != null;
            if (!canLoad)
            {
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_NEW_SESSION: root={saveRoot}");
            }
        }

        private void FinishInitializePersistentSession(string saveRoot, bool loaded)
        {
            if (loaded)
            {
                ObserveLoadedLoginDate();
                Debug.Log(
                    $"LOVEPLUS_MOBILE_SAVE_LOADED: revision={persistentSession.Revision}, " +
                    $"savedAt={persistentSession.SavedAtUtc}, root={saveRoot}");
            }
            else
            {
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_NEW_SESSION: root={saveRoot}");
            }
        }

        private void RefreshDialogueTextResolver()
        {
            var firstPerson = activeOpeningProfile?.FirstPersonStyle == 1 ? "僕" : "俺";
            var profile = persistentSession?.StoryMode?.Profile;
            dialogueTextResolver = new LovePlusDialogueTextResolver(
                capsulePlayback?.Context != null ? CapsuleDialogueProfile(firstPerson) : eventGalleryReplay
                    ? SavedCallingNameProfile(eventGalleryContext.State, eventGalleryContext.Lover,
                        eventGalleryContext.Profile, firstPerson) : profile == null
                    ? LovePlusDialogueProfile.CreateDemo(firstPerson)
                    : SavedCallingNameProfile(IsDeferredScene ? loverDeferred.State : persistentSession.ScenarioState,
                        IsDeferredScene ? loverDeferred.Progression.LoverMode : persistentSession.Progression.LoverMode, profile, firstPerson));
            dialoguePresenter?.SetTextResolver(dialogueTextResolver);
        }

        private void RecreateStoryModeSession()
        {
            if (persistentSession == null || storyModeContent == null)
            {
                storyModeSession = null;
                return;
            }
            storyModeSession = new LovePlusStoryModeSession(
                persistentSession.Progression,
                persistentSession.ScenarioState,
                persistentSession.StoryMode,
                storyModeContent) { CurrentNativeTime = () => LoverLocalNow };
        }

        private bool TrySavePersistentSession(string reason) => TrySaveStoryBoundary(reason, returnToTitle: false);

        private async Task<bool> SaveLoverRoomAsync(bool returnToTitle)
        {
            var reason = returnToTitle ? "lover-save-and-return" : "lover-manual-save";
            if (IsMyroomDebugTest || IsSkipHome || profilePreviewOnly ||
                persistentSession.StoryMode.Phase != LovePlusStoryModePhase.LoverHome)
                return TrySaveStoryBoundary(reason, returnToTitle);
            var session = persistentSession;
            try
            {
                if (ShouldAllowDeveloperTools(Application.isEditor, Debug.isDebugBuild))
                    ObserveFriendModeDebugBoundary(LovePlusFriendModeDebugWriteSource.HostWrite(reason));
                var pending = session.BeginIdleHomeSave(EnsureLoverCapsuleHomeGallery(), returnToTitle);
                // Complete on the Unity thread even when the worker fails so the slot can retry.
                try { await pending.Write; }
                finally { session.CompleteIdleHomeSave(pending); }
                loverHomeSaveNeedsRetry = false;
                InvalidateTitleSaveSummaries();
                TrySyncEventGalleryProgress();
                RefreshPersistentUi();
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_WRITTEN: reason={reason}, revision={session.Revision}");
                return true;
            }
            catch (Exception error)
            {
                loverHomeSaveNeedsRetry = true;
                Debug.LogError($"LOVEPLUS_MOBILE_SAVE_FAILED: reason={reason}, error={error.Message}");
                return false;
            }
        }

        private async Task<bool> SaveRoomBoundaryAsync(bool returnToTitle)
        {
            var reason = returnToTitle ? "room-save-and-return" : "room-manual-save";
            if (IsMyroomDebugTest || IsSkipHome || profilePreviewOnly ||
                IsDreamGalleryPlaying || capsulePlayback != null || IsTravelGalleryPlaying ||
                persistentSession == null || !persistentSession.CanSave || persistentSession.HasScheduledEventCheckpoint)
            {
                return TrySaveStoryBoundary(reason, returnToTitle);
            }
            var session = persistentSession;
            try
            {
                if (ShouldCaptureScenarioDebugTrace())
                {
                    ObserveFriendModeDebugBoundary(
                        LovePlusFriendModeDebugWriteSource.HostWrite(reason));
                }
                var pending = session.BeginIdleBoundarySave(returnToTitle);
                try { await pending.Write; }
                finally { session.CompleteIdleHomeSave(pending); }
                loverHomeSaveNeedsRetry = false;
                InvalidateTitleSaveSummaries();
                TrySyncEventGalleryProgress();
                RefreshPersistentUi();
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_WRITTEN: reason={reason}, revision={session.Revision}");
                return true;
            }
            catch (Exception error)
            {
                loverHomeSaveNeedsRetry = true;
                Debug.LogError($"LOVEPLUS_MOBILE_SAVE_FAILED: reason={reason}, error={error.Message}");
                return false;
            }
        }

        private bool TrySaveStoryBoundary(string reason, bool returnToTitle)
        {
            if (IsMyroomDebugTest) return true;
            if (IsDreamGalleryPlaying || capsulePlayback != null || IsTravelGalleryPlaying) return false;
            if (profilePreviewOnly)
            {
                Debug.Log($"LOVEPLUS_PROFILE_PREVIEW_SAVE_SKIPPED: reason={reason}");
                return false;
            }
            if (!persistentSession.CanSave)
            {
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_SKIPPED: reason={reason}, activeEvent=true");
                return false;
            }
            try
            {
                if (ShouldCaptureScenarioDebugTrace())
                {
                    ObserveFriendModeDebugBoundary(
                        LovePlusFriendModeDebugWriteSource.HostWrite(reason));
                }
                LovePlusSaveDocument SaveBoundary()
                {
                    if (!IsSkipHome && persistentSession.Progression.LoverMode.IsActive &&
                        persistentSession.StoryMode.Phase == LovePlusStoryModePhase.LoverHome)
                    {
                        if (persistentSession.HasScheduledEventCheckpoint)
                            throw new InvalidOperationException("Complete Home common save requires its actual idle Home boundary.");
                        return persistentSession.SaveHomeCommon(EnsureLoverCapsuleHomeGallery());
                    }
                    return persistentSession.Save(returnToTitle: returnToTitle);
                }
                var document = returnToTitle ? persistentSession.SaveAndEndStorySession(SaveBoundary) : SaveBoundary();
                loverHomeSaveNeedsRetry = false;
                InvalidateTitleSaveSummaries();
                // A pending script may have partial history writes in memory.
                // Publish gallery progress only after its boundary commits.
                if (!persistentSession.HasScheduledEventCheckpoint)
                    TrySyncEventGalleryProgress();
                Debug.Log(
                    $"LOVEPLUS_MOBILE_SAVE_WRITTEN: reason={reason}, revision={document.revision}, " +
                    $"savedAt={document.saved_at_utc}");
                RefreshPersistentUi();
                return true;
            }
            catch (Exception exception) when (
                exception is IOException || exception is UnauthorizedAccessException ||
                exception is FormatException || exception is InvalidOperationException || exception is NotSupportedException)
            {
                loverHomeSaveNeedsRetry = true;
                Debug.LogError($"LOVEPLUS_MOBILE_SAVE_FAILED: reason={reason}, error={exception.Message}");
                return false;
            }
        }

        private void SaveFromUi() => TrySavePersistentSession("manual-ui");

        private void ObserveLoadedLoginDate() => persistentSession.ObserveLoginDate(LoverLocalNow.Date);

        private void LoadSavedGame()
        {
            StopOriginalScenario();
            ResetLoverHomeScriptContext();
            if (persistentSession.TryLoad())
            {
                ObserveLoadedLoginDate();
                friendModeDebugTracker.Reset();
                RecreateStoryModeSession();
                Debug.Log($"LOVEPLUS_MOBILE_SAVE_UI_LOADED: revision={persistentSession.Revision}");
                RefreshPersistentUi();
                StartOrContinueStory(preserveScheduledExecution: true, restoreHomeAfterLoad: true);
                return;
            }
            Debug.Log("LOVEPLUS_MOBILE_SAVE_UI_NO_VALID_SAVE");
            ShowNewGameWelcome();
        }

        private void StartNewGame()
        {
            StopOriginalScenario();
            ShowSaveSelect();
        }

        private static string SaveSlotName(int index) => $"save{index + 1:00}";
        private const string LastSelectedSaveSlotKey = "LovePlus.FileSelect.LastSelectedSlot";

        private int ReadDefaultSaveSlot()
        {
            var remembered = PlayerPrefs.GetInt(LastSelectedSaveSlotKey, 0);
            return remembered >= 0 && remembered < saveSlotDocuments.Length ? remembered : 0;
        }

        private void RememberSelectedSaveSlot()
        {
            PlayerPrefs.SetInt(LastSelectedSaveSlotKey, selectedSaveSlot);
            PlayerPrefs.Save();
        }

        private void ShowSaveSelect()
        {
            CreateSaveSelectScreen();
            var continuingContent = titlePresentation.StoryContentActive;
            if (scenarioSessionActive || scenarioDriver != null || scenarioFashionSession?.IsActive == true)
                StopOriginalScenario();
            SetPrimaryPanelsInactiveCore(true, preserveTitlePresentation: true);
            EnsureTitleStoryBackground();
            BindFileSelectSnapshots(continuingContent);
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            selectedSaveSlot = ReadDefaultSaveSlot();
            selectedSaveRetrospect = false;
            previousSaveSlot = selectedSaveSlot;
            saveSlotTransition = 1f;
            saveSelectElapsed = 0f;
            saveSelectForegroundRoot.SetActive(true);
            saveSelectRoot.SetActive(true);
            saveSelectTransition.Open();
            RefreshSaveSelect();
            saveSelectNativeUi.Reset(SelectedSaveHasLover(),selectedSaveRetrospect);
            RefreshSavePlayMode();
            Debug.Log($"LOVEPLUS_FILE_SELECT_OPENED: slot={selectedSaveSlot + 1}");
        }

        private bool SaveSlotInputReady => saveSelectTransition.IsOpen && saveSlotLoadCoroutine == null &&
            saveSlotTransition >= 1f && !saveSelectNativeUi.Busy;

        private void ChangeSaveSlot(int delta) => ChangeSaveSlotWithInput(delta, false);

        private void ChangeSaveSlotWithInput(int delta, bool swipe)
        {
            if (!SaveSlotInputReady)
            {
                return;
            }
            PlayUiSoundEffect(swipe ? 0x01000320u : 0x01000318u);
            previousSaveSlot = selectedSaveSlot;
            selectedSaveSlot = (selectedSaveSlot + delta + saveSlotCards.Length) % saveSlotCards.Length;
            RememberSelectedSaveSlot();
            saveSelectNativeUi.SelectSlot(SelectedSaveHasLover());
            saveSlotTransitionDirection = delta >= 0 ? 1 : -1;
            saveSlotTransition = 0f;
            RefreshSaveSelect();
            Debug.Log($"LOVEPLUS_FILE_SELECT_MOVED: slot={selectedSaveSlot + 1}");
        }

        private void ConfirmSaveSlot()
        {
            if (!SaveSlotInputReady)
            {
                return;
            }
            BeginSelectedSaveLoad();
        }

        private void BeginSelectedSaveLoad()
        {
            RememberSelectedSaveSlot();
            PlayUiSoundEffect(0x01000317u);
            saveSlotLoadingHold = startupSequence?.HoldVisibleLoading(
                showHeart: HasSaveSlotData(selectedSaveSlot));
            saveSlotLoadCoroutine = StartCoroutine(LoadSelectedSaveSlot());
            RefreshSavePlayMode();
        }

        private IEnumerator LoadSelectedSaveSlot()
        {
            var loadingStartedAt = Time.realtimeSinceStartupAsDouble;
            // Let a full visible loading frame reach the display before any
            // synchronous save decoding or room/scenario reconstruction.
            yield return null;
            yield return null;
            try
            {
                retrospectReturnSavePending = false;
                ResetLoverHomeScriptContext();
                persistentSession = new LovePlusPersistentSession(
                    saveStore, SaveSlotName(selectedSaveSlot), localNowProvider: () => LoverDeviceNow, processRandom: ProcessRandom);
                bool hasData;
                if (synchronousLoading)
                {
                    hasData = persistentSession.TryLoad();
                }
                else
                {
                    var session = persistentSession;
                    var loadTask = Task.Run(() => session.TryPrepareLoad(out var doc, out var loaded)
                        ? (doc, loaded)
                        : ((LovePlusSaveDocument, LovePlusLoadedSave)?)null);
                    while (!loadTask.IsCompleted) yield return null;
                    var prepared = loadTask.GetAwaiter().GetResult();
                    hasData = prepared.HasValue;
                    if (hasData) session.ApplyLoadedSave(prepared.Value.Item1, prepared.Value.Item2);
                }
                if (hasData)
                {
                    var lover = persistentSession.Progression.LoverMode;
                    var friendRecovery = !lover.HasNativeRecord || lover.NativeMode is not (2 or 3);
                    if (!TrySelectSavedPlayMode()) yield break;
                    if (!profilePreviewOnly)
                    {
                        var review = persistentSession.ReviewStorySession(DateTimeOffset.UtcNow, friendRecovery);
                        if (review.SceneToken != 0)
                        {
                            var completed = false;
                            yield return PlayStoryRecovery(review, value => completed = value);
                            if (!completed) yield break;
                            saveSlotLoadingHold = startupSequence?.HoldVisibleLoading(showHeart: true);
                        }
                        if (!TryContinueStorySession(review)) yield break;
                    }
                    ObserveLoadedLoginDate();
                }
                friendModeDebugTracker.Reset();
                RecreateStoryModeSession();
                activeOpeningProfile = persistentSession.Progression.OpeningProfile;
                RefreshDialogueTextResolver();
                Debug.Log(
                    $"LOVEPLUS_FILE_SELECT_CONFIRMED: slot={selectedSaveSlot + 1}, " +
                    $"hasData={hasData}");
                if (hasData)
                {
                    StartOrContinueStory(preserveScheduledExecution: true, restoreHomeAfterLoad: true);
                    // A fast room restore still presents a visible white loading
                    // page. Slow restores count their work toward the same time.
                    const double minimumSavedGameLoadingSeconds = .24;
                    while (Time.realtimeSinceStartupAsDouble - loadingStartedAt < minimumSavedGameLoadingSeconds)
                        yield return null;
                    yield return null;
                }
                else
                {
                    const double newGameTransitionSeconds = 0.5;
                    while (Time.realtimeSinceStartupAsDouble - loadingStartedAt < newGameTransitionSeconds)
                    {
                        yield return null;
                    }
                    ShowNewGameWelcome();
                }
            }
            finally
            {
                saveSlotLoadCoroutine = null;
                // A resumed scene may have queued background/model work in
                // this frame. Transfer its hold before retiring the save hold.
                if(startupSequence!=null)RefreshAppearanceLoadingHold();
                saveSlotLoadingHold?.Dispose();
                saveSlotLoadingHold = null;
                RefreshSavePlayMode();
            }
        }

        private void RefreshSaveSelect()
        {
            if (saveSlotInformationText == null)
            {
                return;
            }
            for (var index = 0; index < saveSlotCards.Length; index++)
            {
                var hit = saveSlotCards[index].GetComponentInChildren<LovePlusFileSelectSlotButton>(true);
                hit.name = index == selectedSaveSlot ? "Confirm Selected Slot" : $"Select Save Slot {index + 1}";
            }
            RefreshSaveSlotPortraits();
            RefreshSavePlayMode();
            ApplySaveSlotCarouselPose();
            var summary = FileSelectSummary(selectedSaveSlot);
            if (!summary.has_data)
            {
                RefreshSaveSlotRankStars(0);
                saveInformationPanel.Clear();
                saveSlotInformationText.gameObject.SetActive(true);
                saveSlotInformationText.fontSize = 16;
                saveSlotInformationText.text = "NO DATA";
                saveSlotInformationText.alignment = TextAnchor.MiddleCenter;
                return;
            }
            RefreshSaveSlotInformation(summary);
        }

        private void UpdateSaveSelectAnimation(float deltaSeconds)
        {
            if (saveSelectForegroundRoot == null || !saveSelectForegroundRoot.activeInHierarchy)
            {
                return;
            }
            saveSelectElapsed += deltaSeconds;
            var modeWasBusy = saveSelectNativeUi.Busy;
            saveSelectNativeUi.Advance(deltaSeconds);
            if (modeWasBusy != saveSelectNativeUi.Busy) RefreshSavePlayMode();
            var pageChanged = saveSelectTransition.Advance(deltaSeconds);
            if (!saveSelectForegroundRoot.activeInHierarchy) return;
            if (saveSlotTransition < 1f)
            {
                saveSlotTransition = Mathf.Min(1f, saveSlotTransition + deltaSeconds / 0.32f);
                ApplySaveSlotCarouselPose();
                if (saveSlotTransition >= 1f) RefreshSavePlayMode();
            }
            else if (pageChanged) ApplySaveSlotCarouselPose();
            for (var index = 0; index < saveSlotLabelOrbits.Length; index++)
            {
                if (saveSlotLabelOrbits[index] != null)
                {
                    // Lyt_Dsel_donut.bclan: the label and cross marks travel
                    // together around the donut's outer track.
                    saveSlotLabelOrbits[index].localEulerAngles = new Vector3(
                        0f, 0f, -saveSelectElapsed * 36f - index * 7f);
                }
            }
        }

        private void ApplySaveSlotCarouselPose()
        {
            var moving = saveSlotTransition < 1f;
            var progress = Mathf.SmoothStep(0f, 1f, saveSlotTransition);
            for (var index = 0; index < saveSlotCards.Length; index++)
            {
                var card = saveSlotCards[index];
                var to = SaveSlotRelative(index, selectedSaveSlot);
                var from = moving ? SaveSlotRelative(index, previousSaveSlot) : to;
                var visible = Mathf.Abs(to) <= 1 || moving && Mathf.Abs(from) <= 1;
                var group = card.GetComponent<CanvasGroup>();
                group.alpha = visible ? 1f : 0f;
                group.interactable = visible;
                group.blocksRaycasts = visible;
                if (!visible) continue;
                if (moving)
                {
                    if (Mathf.Abs(to) <= 1) from = to + saveSlotTransitionDirection;
                    else to = from - saveSlotTransitionDirection;
                }
                var position = Vector2.Lerp(SaveSlotPosition(from), SaveSlotPosition(to), progress);
                card.anchoredPosition = Vector2.Lerp(SaveSlotPosition(0), position, saveSelectTransition.Spread);
                float scale = Mathf.Lerp(from == 0 ? .68f : .62f, to == 0 ? .68f : .62f, progress);
                card.localScale = new Vector3(scale * saveSelectTransition.CardWidth, scale, scale);
            }
            saveSlotCards[selectedSaveSlot].SetAsLastSibling();
        }

        private static int SaveSlotRelative(int index, int selection)
        {
            const int count = LovePlusJsonSaveStore.StorySlotCount;
            var relative = (index - selection + count) % count;
            return relative > count / 2 ? relative - count : relative;
        }

        private static Vector2 SaveSlotPosition(int relative) =>
            new Vector2(106f * relative, -102f + 36f * relative);

        private void SubmitNewGame()
        {
            if (profilePreviewOnly)
            {
                newGameErrorText.text = "预览模式不会写入存档。";
                return;
            }
            var missing = MissingProfileEntry();
            if (missing != ProfileEntryStep.Complete)
            {
                SetProfileEntryStep(missing);
                newGameErrorText.text = "请填写完整的个人信息。";
                return;
            }
            foreach (var step in new[]
                     {
                         ProfileEntryStep.FamilyName,
                         ProfileEntryStep.FamilyReading,
                         ProfileEntryStep.GivenName,
                         ProfileEntryStep.GivenReading
                     })
            {
                if (new StringInfo(profileFieldTexts[(int)step].text).LengthInTextElements > 4)
                {
                    SetProfileEntryStep(step);
                    newGameErrorText.text = "姓名和读音最多输入 4 个字符。";
                    return;
                }
            }
            try
            {
                var profile = new LovePlusPlayerProfile(
                    familyNameInput.text,
                    givenNameInput.text,
                    familyReadingInput.text,
                    givenReadingInput.text,
                    handleNameInput.text,
                    selectedBirthMonth,
                    selectedBirthDay,
                    selectedBloodType,
                    selectedBirthplace,
                    selectedFamilyReadingCode,
                    selectedGivenReadingCode);
                CloseProfilePicker();
                newGameErrorText.text = string.Empty;
                profileSaveDialog.ShowDecision(
                    "个人资料登记已完成。\n开始游戏后将无法更改。\n要用这份个人资料开始吗？",
                    () => StartCoroutine(SaveProfileAndOpenStory(profile)));
            }
            catch (Exception exception) when (
                exception is ArgumentException || exception is FormatException ||
                exception is OverflowException)
            {
                newGameErrorText.text = exception.Message;
                Debug.LogWarning("LOVEPLUS_STORY_MODE_PROFILE_REJECTED: " + exception.Message);
            }
        }

        private IEnumerator SaveProfileAndOpenStory(LovePlusPlayerProfile profile)
        {
            var owner = persistentSession;
            profileSaveDialog.ShowProgress("正在保存数据。");
            // Give the loading indicator a rendered frame before serializing the new slot.
            yield return null;
            yield return null;
            if (!newGameRoot.activeInHierarchy || !ReferenceEquals(persistentSession, owner))
                yield break;

            LovePlusPersistentSession newSession;
            try
            {
                newSession = new LovePlusPersistentSession(saveStore, owner.SlotName,
                    localNowProvider: () => LoverDeviceNow, processRandom: ProcessRandom);
                newSession.StartNewGame(profile, deleteExistingSave: false);
                newSession.StoryMode.BeginOpening();
                newSession.StartNewStorySession(DateTimeOffset.UtcNow);
                newSession.Save();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is FormatException || exception is InvalidOperationException || exception is NotSupportedException)
            {
                Debug.LogError("LOVEPLUS_STORY_MODE_INITIAL_SAVE_FAILED: " + exception.Message);
                newSession = null;
            }
            if (newSession == null)
            {
                profileSaveDialog.HideImmediately();
                profileSaveDialog.ShowMessage("存档保存失败，请重试。");
                yield break;
            }

            var transition = LovePlusScreenTransition.ForCanvas(canvas);
            transition.Cover(.16f);
            var cover = transition.Surface;
            var restoreDialogue = false;
            try
            {
                while (ReferenceEquals(transition.Surface, cover) && !transition.IsCovered) yield return null;
                profileSaveDialog.HideImmediately();
                if (!ReferenceEquals(transition.Surface, cover)) yield break;
                StopOriginalScenario();
                persistentSession = newSession;
                friendModeDebugTracker.Reset();
                fashionPresentation.ResetAllCharacters();
                RecreateStoryModeSession();
                activeOpeningProfile = newSession.Progression.OpeningProfile;
                RefreshDialogueTextResolver();
                Debug.Log($"LOVEPLUS_STORY_MODE_NEW_GAME: slot={newSession.SlotName}, revision={newSession.Revision}");
                var opening = storyFlow.RequireScene("p000");
                if (synchronousLoading)
                    StartSceneImmediate(opening, DemoPlayMode.StoryOpening, 0, null, null);
                else
                    yield return RunLoadingTransition(PrepareScene(opening, DemoPlayMode.StoryOpening, 0, null, null));

                // The script load hold ends when the VM starts. P000 still has
                // to publish the station and finish its entrance before line one.
                while (ReferenceEquals(transition.Surface, cover) && ReferenceEquals(persistentSession, newSession) &&
                    (startupSequence.IsLoading || scenarioSessionActive && !scenarioRuntimeCompleted &&
                     (scenarioDriver?.Runtime?.PendingTicket?.Kind != ScenarioTicketKind.Dialogue ||
                      AllPresentationBarrier.IsBusy || screenPresentation.OverlayAlpha > 0f)))
                    yield return null;
                if (!ReferenceEquals(transition.Surface, cover) || !ReferenceEquals(persistentSession, newSession)) yield break;

                // The first line has initialized its text. Keep typing and AUTO
                // at that opening frame while the white surface is removed.
                restoreDialogue = !dialoguePresenter.IsScenarioPaused;
                if (restoreDialogue) dialoguePresenter.SetScenarioPaused(true);
                transition.Finish(.22f);
                while (ReferenceEquals(transition.Surface, cover)) yield return null;
            }
            finally
            {
                if (ReferenceEquals(transition.Surface, cover)) transition.Cancel();
                if (restoreDialogue) dialoguePresenter.SetScenarioPaused(false);
            }
        }

        private void StartOrContinueStory(
            bool preserveScheduledExecution = false, bool restoreHomeAfterLoad = false)
        {
            if (!preserveScheduledExecution || restoreHomeAfterLoad) ResetLoverWakeupSoonGate();
            StopOriginalScenario(preserveScheduledExecution);
            RecreateStoryModeSession();
            var story = persistentSession.StoryMode;
            if (restoreHomeAfterLoad && !persistentSession.HasScheduledEventCheckpoint &&
                story.Phase != LovePlusStoryModePhase.Faulted)
            {
                // Original Home recreates its temporary candidate directory on
                // load, while confirmed ScheduleData keeps action/token/grade.
                // Unity fault/checkpoint recovery resumes an existing boundary.
                storyModeSession.RebuildHomeDirectoryAfterLoad(CurrentStoryDayKind());
            }
            switch (story.Phase)
            {
                case LovePlusStoryModePhase.NewGameSetup:
                    ShowNewGameWelcome();
                    break;
                case LovePlusStoryModePhase.Opening:
                    StartScene(storyFlow.RequireScene("p000"), DemoPlayMode.StoryOpening);
                    break;
                case LovePlusStoryModePhase.Planning:
                    if (story.CurrentDaySchedule == null)
                        storyModeSession.BuildSchedule(CurrentStoryDayKind());
                    ShowRoom();
                    break;
                case LovePlusStoryModePhase.ReadyToExecute:
                    ExecuteNextStorySlot();
                    break;
                case LovePlusStoryModePhase.PresentingNormalResult:
                    ShowNormalActionResult(story.LastNormalResult);
                    break;
                case LovePlusStoryModePhase.ExecutingScenario:
                    var executingEvent = storyModeSession.CurrentExecutingEvent;
                    if (executingEvent == null || !executingEvent.IsEvent)
                    {
                        throw new InvalidOperationException(
                            "Story Mode has no scenario event to resume.");
                    }
                    StartScheduledStoryEvent(executingEvent);
                    break;
                case LovePlusStoryModePhase.DayComplete:
                    ShowRoom();
                    break;
                case LovePlusStoryModePhase.FriendModeCompleted:
                    ShowFriendModeCompletion();
                    break;
                case LovePlusStoryModePhase.LoverHome:
                    ShowLoverSleepBoundary();
                    break;
                case LovePlusStoryModePhase.Faulted:
                    story.RecoverToPlanning();
                    // RecoverToPlanning deliberately restores a pending follow-up to
                    // ExecutingScenario. Do not let the recursive entry immediately
                    // classify that restored event as another interruption.
                    StartOrContinueStory(preserveScheduledExecution: true);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Story Mode cannot resume from phase {story.Phase}.");
            }
        }

        private int CurrentStoryDayKind() =>
            LovePlusFriendModeDayKindResolver.Resolve(
                persistentSession.Progression.Calendar);

        private void StartSceneReplay(string key)
        {
            StartScene(storyFlow.RequireScene(key), DemoPlayMode.SceneReplay);
        }

        private void RefreshPersistentUi()
        {
            if (persistentSession?.Progression == null)
            {
                return;
            }
            var progression = persistentSession.Progression;
            var relation = progression.Relationship(SelectedRelationshipGirl(progression));
            if (dailyDateText != null)
            {
                dailyDateText.text =
                    $"{progression.Calendar.OriginalDate.Month:00}月" +
                    $"{progression.Calendar.OriginalDate.Day:00}日 / " +
                    $"第 {progression.Calendar.Day + 1} 天";
            }
            if (dailyStatsText != null)
            {
                var abilities = new LovePlusPlayerAbilityState(
                    persistentSession.ScenarioState).Snapshot();
                dailyStatsText.text =
                    $"能力0 {abilities[0]:000}　能力1 {abilities[1]:000}\n" +
                    $"能力2 {abilities[2]:000}　能力3 {abilities[3]:000}";
            }
            var saveStatus = persistentSession.HasLoadedSave
                ? $"存档 rev.{persistentSession.Revision}"
                : "暂无存档（新游戏）";
            if (titleSaveStatusText != null)
            {
                titleSaveStatusText.text = string.Empty;
            }
            if (summarySaveStatusText != null)
            {
                summarySaveStatusText.text = saveStatus;
            }
        }

        private static uint SelectedRelationshipGirl(LovePlusProgressionState progression)
        {
            var selected = progression.OpeningProfile.Character;
            return selected >= 0 && selected < LovePlusProgressionState.GirlCount
                ? checked((uint)selected)
                : 0u;
        }

        private void SetScenarioHud(string sceneName, string modeName)
        {
            scenarioHudFallbackSceneName = string.IsNullOrWhiteSpace(sceneName)
                ? "原始场景"
                : sceneName;
            if (scenarioCaptionText != null)
            {
                scenarioCaptionText.text = scenarioHudFallbackSceneName;
            }
            if (scenarioModeText != null)
            {
                scenarioModeText.text = string.IsNullOrWhiteSpace(modeName)
                    ? "FRIEND"
                    : modeName;
            }
            lastScenarioBackgroundId = uint.MaxValue;
            hasScenarioStatusIndicatorState = false;
            RefreshScenarioHudIcons();
        }

        public void SetLpmStatusTextItem(int textItem)
        {
            (lplusHomeSession ?? throw new InvalidOperationException("L+ InfoPlate task is unavailable."))
                .ScriptState.Status.SetTextItem(textItem);
        }

        private string ResolveLpmStatusText(int textItem)
        {
            lpmStatusTextCatalog ??= LovePlusLpmStatusTextCatalog.LoadFromResources();
            return lpmStatusTextCatalog.ResolveItem(textItem);
        }

        private void RefreshScenarioHudIcons()
        {
            RefreshScenarioChromeVisibility();
            RefreshScenarioSpotIndicator();
            var progression = persistentSession?.Progression;
            if (progression == null)
            {
                return;
            }

            var scenarioSeason = ResolveScenarioSeason();
            var showStatus = TryResolveScenarioStatusState(
                progression, out var statusGirl, out var typeIndex, out var feelingIndex);
            hasScenarioStatusIndicatorState = true;
            lastScenarioStatusIndicatorsVisible = showStatus;
            lastScenarioStatusGirl = statusGirl;
            lastScenarioStatusTypeIndex = typeIndex;
            lastScenarioStatusFeelingIndex = feelingIndex;
            foreach (var widgets in scenarioHudInstances)
            {
                var loverTime = CurrentLoverScriptTime;
                var season = loverTime.HasValue
                    ? checked((uint)LovePlusFriendModeHomeRoomResolver.SeasonIndexForMonth(loverTime.Value.Month))
                    : widgets.UsesOriginalCalendarSeason
                    ? checked((uint)LovePlusFriendModeHomeRoomResolver
                        .SeasonIndexForMonth(progression.Calendar.OriginalDate.Month))
                    : scenarioSeason;
                if (loverTime.HasValue && !IsSkipHome)
                    widgets.SeasonBadge.SetMonth(loverTime.Value.Month);
                else
                    widgets.SeasonBadge.SetSeason(season);
                widgets.ModeBadge?.SetModeLabel(loverTime.HasValue ?
                    (IsSkipHome ? "SKIP" : activePlayMode == DemoPlayMode.LplusHome ? "L+" : "RT") : "FRIEND");
                if (widgets.SeasonBadge != null && widgets.SeasonBadge.TryGetComponent<Button>(out var seasonButton))
                    seasonButton.interactable = IsDebugModeEnabled;
                if (widgets.ModeBadge != null && widgets.ModeBadge.TryGetComponent<Button>(out var progressButton))
                    progressButton.interactable = IsDebugModeEnabled && (CanOpenFriendProgress() || (loverTime.HasValue && CanInspectRealtimeScript));
                RefreshScenarioDateHud(widgets, progression.Calendar);

                SetScenarioHudElementVisible(widgets.TypePlateImage, showStatus);
                SetScenarioHudElementVisible(widgets.TypeIconImage, showStatus);
                SetScenarioHudElementVisible(widgets.FeelingPlateImage, showStatus);
                SetScenarioHudElementVisible(widgets.FeelingIconImage, showStatus);
                CenterScenarioStatusIndicators(widgets);
                if (!showStatus)
                {
                    continue;
                }

                SetScenarioSprite(
                    widgets.TypeIconImage,
                    LovePlusStoryFooterArt.Root +
                    $"main_left_icon_{ScenarioGirlResourceName(statusGirl)}_feel{typeIndex:00}");
                SetScenarioSprite(
                    widgets.FeelingIconImage,
                    $"{LovePlusStoryFooterArt.Root}main_left_icon_type{feelingIndex:00}");
            }
        }

        private uint ResolveScenarioSeason()
        {
            if (capsuleInputs != null) return checked((uint)CurrentScenarioCalendarDate().SeasonIndex);
            if (eventGalleryReplay) return checked((uint)galleryReplayDate.SeasonIndex);
            if (CurrentLoverScriptTime.HasValue)
                return checked((uint)CurrentScenarioCalendarDate().SeasonIndex);
            var progression = persistentSession?.Progression;
            if (progression == null)
            {
                return 0;
            }
            return scenarioSeasonControl.Resolve(progression.Calendar.OriginalDate);
        }

        private void RefreshScenarioDateHud(ScenarioHudWidgets widgets, LovePlusCalendarState calendar)
        {
            var dateLabel = widgets.RealDateText;
            if (dateLabel == null) return;
            widgets.RealTimeText?.gameObject.SetActive(false);
            dateLabel.gameObject.SetActive(true);
            if (IsSkipHome)
            {
                ApplySkipDateHudStyle(widgets);
                dateLabel.text = $"{skipSession.Plan.Ordinal}日目（{"日一二三四五六"[skipSession.Plan.Weekday]}）";
                return;
            }

            RestoreSkipDateHudStyle(widgets);
            if (CurrentLoverScriptTime is DateTime date)
            {
                SetRect(dateLabel.rectTransform, new Vector2(-34f, ScenarioTopBarHeight * 0.5f - 8f), new Vector2(68f, 16f));
                dateLabel.alignment = TextAnchor.MiddleLeft;
                dateLabel.fontSize = 10;
                dateLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
                dateLabel.text = $"{date.Day}日（<color=#E86F78>{"日一二三四五六"[(int)date.DayOfWeek]}</color>）";
                if (widgets.RealTimeText != null)
                {
                    var hour = date.Hour % 12;
                    widgets.RealTimeText.gameObject.SetActive(true);
                    SetRect(widgets.RealTimeText.rectTransform, new Vector2(49f, ScenarioTopBarHeight * 0.5f - 8f), new Vector2(64f, 16f));
                    widgets.RealTimeText.alignment = TextAnchor.MiddleRight;
                    widgets.RealTimeText.fontSize = 10;
                    widgets.RealTimeText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    widgets.RealTimeText.text = $"{(date.Hour < 12 ? "AM" : "PM")} {hour:00}:{date.Minute:00}";
                }
                return;
            }

            SetRect(dateLabel.rectTransform, new Vector2(43f, ScenarioTopBarHeight * 0.5f - 8f), new Vector2(103f, 16f));
            dateLabel.alignment = TextAnchor.MiddleCenter;
            dateLabel.fontSize = 10;
            dateLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            var weekday = eventGalleryReplay ? (calendar.Day + 1) % 7 : calendar.FriendDayKind;
            dateLabel.text = $"第 {Mathf.Clamp(calendar.Day + 1, 1, 999)} 日（{"日一二三四五六"[weekday]}）";
        }

        private static void SetScenarioSprite(Image image, string resourcePath)
        {
            if (image == null)
            {
                return;
            }
            var sprite = resourcePath.StartsWith(LovePlusStoryFooterArt.Root, StringComparison.Ordinal)
                ? LovePlusStoryFooterArt.LoadSprite(resourcePath.Substring(LovePlusStoryFooterArt.Root.Length))
                : LovePlus.Content.LovePlusResources.Load<Sprite>(resourcePath);
            if (sprite != null)
            {
                image.sprite = sprite;
            }
        }

        private static void SetScenarioHudElementVisible(Image image, bool visible)
        {
            if (image != null)
            {
                image.gameObject.SetActive(visible);
            }
        }

        private int activeScriptStatusGirl = -1;
        private bool scriptHidStatusGirl;
        private uint lastScenarioStatusGirl;
        private int lastScenarioStatusTypeIndex = -1;
        private int lastScenarioStatusFeelingIndex = -1;

        private bool ShouldShowScenarioStatusIndicators()
        {
            return TryResolveScenarioStatusGirl(out _);
        }

        private bool TryResolveScenarioStatusGirl(out uint girl)
        {
            return LovePlusScenarioStatusIndicatorPolicy.TryResolveEventGirl(
                UsesScenarioStatusFooter(activePlayMode),
                dialogueRoot != null && dialogueRoot.activeSelf,
                activeScriptStatusGirl,
                scriptHidStatusGirl,
                selectedScene?.OpeningCharacter ?? -1,
                selectedScene?.RequiredStoryCharacter ?? -1,
                out girl);
        }

        private bool TryResolveScenarioStatusState(
            LovePlusProgressionState defaultProgression,
            out uint statusGirl,
            out int typeIndex,
            out int feelingIndex)
        {
            typeIndex = 0;
            feelingIndex = 0;
            if (!TryResolveScenarioStatusGirl(out statusGirl) || defaultProgression == null)
            {
                return false;
            }
            // Native 0x6cb6c8 / 0x6caa5c read from the active relationship owner
            // (Lover RTM/Skip/Replay/Date/Travel when active, otherwise Friend Mode).
            var activeProgression = IsDeferredScene && loverDeferred != null ? loverDeferred.Progression :
                activePlayMode == DemoPlayMode.LoverArchiveReplay && LoverArchiveProgression != null ? LoverArchiveProgression :
                activePlayMode == DemoPlayMode.LoverDate && loverDateSession != null ? loverDateSession.Progression :
                activePlayMode == DemoPlayMode.LoverTravel && loverTravelSession != null ? loverTravelSession.Progression :
                activePlayMode == DemoPlayMode.Skip && skipSession != null ? skipSession.Progression :
                activePlayMode == DemoPlayMode.CallingDate && callingDateSession != null ? callingDateSession.Progression :
                activePlayMode == DemoPlayMode.DokodemoDate && dokodemoDateSession != null ? dokodemoDateSession.Progression :
                defaultProgression;
            var lover = activeProgression.LoverMode;
            int characterType;
            int feeling;
            if (lover != null && lover.IsActive && lover.GirlId == (int)statusGirl &&
                lover.CharacterType.HasValue && lover.Feeling.HasValue)
            {
                characterType = lover.CharacterType.Value;
                feeling = lover.Feeling.Value;
            }
            else
            {
                var relation = activeProgression.Relationship(statusGirl);
                characterType = relation.CharacterType;
                feeling = relation.Feeling;
            }
            LovePlusScenarioStatusIndicatorPolicy.ResolveFooterIconIndices(
                statusGirl, characterType, feeling, out typeIndex, out feelingIndex);
            return true;
        }

        // Native MenuEventClockInfo::Setup (code.bin 0x23970c):
        // Modes 0..3 mount MenuEventClockInfoFooter (0x335d70); only mode 4 (L+ Mode, 0x54ed9c) omits it.
        private static bool UsesScenarioStatusFooter(DemoPlayMode playMode)
        {
            switch (playMode)
            {
                case DemoPlayMode.Story:
                case DemoPlayMode.ScheduledEvent:
                case DemoPlayMode.PostActionReaction:
                case DemoPlayMode.DailyActivity:
                case DemoPlayMode.FriendTelephone:
                case DemoPlayMode.LoverShop:
                case DemoPlayMode.LoverQuiz:
                case DemoPlayMode.LoverTelephone:
                case DemoPlayMode.LoverDate:
                case DemoPlayMode.CallingDate:
                case DemoPlayMode.DokodemoDate:
                case DemoPlayMode.Skip:
                case DemoPlayMode.LoverTravel:
                case DemoPlayMode.LoverArchiveReplay:
                case DemoPlayMode.LoverDeferredEvent:
                case DemoPlayMode.StoryRecovery:
                    return true;
                default:
                    return false;
            }
        }

        private void RefreshScenarioStatusVisibilityIfChanged()
        {
            RefreshSkinshipHudChromeVisibility();
            RefreshScenarioSpotIndicator();
            var hudVisible =
                (dialogueRoot != null && dialogueRoot.activeInHierarchy) ||
                (roomRoot != null && roomRoot.activeInHierarchy);
            if (!hudVisible || scenarioHudInstances.Count == 0)
            {
                hasScenarioStatusIndicatorState = false;
                return;
            }

            var visible = TryResolveScenarioStatusState(
                persistentSession?.Progression,
                out var statusGirl,
                out var typeIndex,
                out var feelingIndex);
            if (hasScenarioStatusIndicatorState &&
                visible == lastScenarioStatusIndicatorsVisible &&
                (!visible || (statusGirl == lastScenarioStatusGirl &&
                              typeIndex == lastScenarioStatusTypeIndex &&
                              feelingIndex == lastScenarioStatusFeelingIndex)))
            {
                return;
            }

            RefreshScenarioHudIcons();
        }

        private static string ScenarioGirlResourceName(uint girlSelector)
        {
            switch (girlSelector)
            {
                case 1:
                    return "rinko";
                case 2:
                    return "nene";
                default:
                    return "manaka";
            }
        }

        private static string ScenarioModeLabel(DemoPlayMode playMode)
        {
            switch (playMode)
            {
                case DemoPlayMode.ScriptBankReplay:
                    return "SBIN2";
                case DemoPlayMode.SceneReplay:
                    return "REPLAY";
                case DemoPlayMode.StoryOpening:
                    return "STORY";
                case DemoPlayMode.LoverArchiveReplay:
                    return "回放";
                case DemoPlayMode.LoverDeferredEvent:
                    return "日记";
                case DemoPlayMode.LoverDate:
                    return "DATE";
                case DemoPlayMode.CallingDate:
                    return "REAL";
                case DemoPlayMode.DokodemoDate:
                    return "DOKODEMO";
                case DemoPlayMode.Skip:
                    return "SKIP";
                case DemoPlayMode.LoverTravel:
                    return "TRAVEL";
                default:
                    return "FRIEND";
            }
        }

        private string ScenarioHudSceneName(LovePlusDemoSceneDefinition scene)
        {
            if (scene == null)
            {
                return "原始场景";
            }
            if (activePlayMode == DemoPlayMode.DailyActivity)
            {
                switch (selectedActivity)
                {
                    case "上课":
                        return ResolveLpmStatusText(
                            LovePlusLpmStatusTextCatalog.SchoolStudyItem);
                    case "网球部":
                        return ResolveLpmStatusText(
                            LovePlusLpmStatusTextCatalog.ClubActivityItem);
                    case "休息":
                        return ResolveLpmStatusText(4);
                }
            }
            switch (scene.Key)
            {
                case "p000":
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.GoingOutItem);
                case "t000":
                case "k000":
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.SchoolStudyItem);
                case "a000":
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.PartTimeWorkItem);
                case "t028":
                case "t001-o00":
                case "t001-o05":
                case "t001-o12":
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.ClubActivityItem);
                case "t001-o01":
                case "t001-o04":
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.GoingOutItem);
                default:
                    return ResolveLpmStatusText(
                        LovePlusLpmStatusTextCatalog.GoingOutItem);
            }
        }

        private void RefreshScenarioLocationFromBackground()
        {
            if (activePlayMode == DemoPlayMode.LoverTelephone || scenarioCaptionText == null ||
                dialogueRoot == null ||
                !dialogueRoot.activeInHierarchy)
            {
                return;
            }

            var resource = backgroundPresentation?.Current?.Resource;
            if (resource == null || resource.background_id == lastScenarioBackgroundId)
            {
                return;
            }

            lastScenarioBackgroundId = resource.background_id;
            backgroundSceneNameCatalog ??=
                LovePlusBackgroundSceneNameCatalog.LoadFromResources();
            if (backgroundSceneNameCatalog.TryResolve(
                    resource.background_id, out var sceneName))
            {
                scenarioCaptionText.text = sceneName;
                Debug.Log(
                    "LOVEPLUS_SCENE_NAME: " +
                    $"background={resource.background_id}, " +
                    $"TextResource(0x0303) => {sceneName}");
            }
        }

        private void UpdateScenarioViewportLayout()
        {
            if (backgroundPresentation == null || worldCamera == null || vrCameraActive)
            {
                return;
            }

            var dialogueActive = dialogueRoot != null && dialogueRoot.activeInHierarchy;
            var safeArea = Screen.safeArea;
            if (Screen.width == lastScenarioViewportWidth &&
                Screen.height == lastScenarioViewportHeight &&
                safeArea == lastScenarioViewportSafeArea &&
                dialogueActive == lastScenarioViewportDialogueActive)
            {
                return;
            }

            lastScenarioViewportWidth = Screen.width;
            lastScenarioViewportHeight = Screen.height;
            lastScenarioViewportSafeArea = safeArea;
            lastScenarioViewportDialogueActive = dialogueActive;

            backgroundPresentation.SetViewport(ResolveScenarioContentViewport(
                Screen.width,
                Screen.height,
                dialogueActive));
        }

        public static Rect ResolveScenarioContentViewport(
            int screenWidth,
            int screenHeight,
            bool dialogueActive)
        {
            // Scenario chrome is an overlay. Its visibility must never resize the
            // camera viewport, otherwise both ScaleToCover backgrounds and 3D
            // characters visibly zoom whenever the HUD/dialogue is toggled.
            _ = screenWidth;
            _ = screenHeight;
            _ = dialogueActive;
            return new Rect(0f, 0f, 1f, 1f);
        }

        private IEnumerator RunAutomatedPreview(string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(outputDirectory, "01-title.png"), 2);

            yield return new WaitForSecondsRealtime(1f);
            OpenMainMenu();
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(outputDirectory, "02-main-menu.png"), 2);

            StartNewGame();
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "03-new-game-profile.png"), 2);
            familyNameInput.text = "测试";
            givenNameInput.text = "主人公";
            familyReadingInput.text = "てすと";
            givenReadingInput.text = "しゅじんこう";
            handleNameInput.text = "テスト";
            selectedBirthMonth = 7;
            selectedBirthDay = 22;
            RefreshProfileChoiceValues();
            SetProfileEntryStep(ProfileEntryStep.Complete);
            SubmitNewGame();
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "04-p000-opening-dialogue.png"), 2);
            var reachedOpeningChoice = false;
            for (var index = 0; index < 24; index++)
            {
                if (FindActiveButtonSilent("Scenario Choice 1") != null)
                {
                    reachedOpeningChoice = true;
                    break;
                }
                FindActiveButtonSilent("Advance Dialogue")?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!reachedOpeningChoice)
            {
                Debug.LogError("LOVEPLUS_P000_OPENING_SMOKE_FAILED: room choice was not reached");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "05-p000-room-choice.png"), 2);
            Debug.Log("LOVEPLUS_P000_OPENING_CHOICE_REACHED");

            FindActiveButton("Scenario Choice 1")?.onClick.Invoke();
            var reachedFirstPersonChoice = false;
            for (var index = 0; index < 32; index++)
            {
                if (FindActiveButtonByTextFragment("我的房间") != null)
                {
                    reachedFirstPersonChoice = true;
                    break;
                }
                FindActiveButtonSilent("Advance Dialogue")?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!reachedFirstPersonChoice)
            {
                Debug.LogError(
                    "LOVEPLUS_P000_OPENING_SMOKE_FAILED: first-person choice was not reached");
                Application.Quit(2);
                yield break;
            }
            FindActiveButton("Scenario Choice 2")?.onClick.Invoke();

            var capturedHeroineVisual = false;
            var completedOpening = false;
            for (var index = 0; index < 300; index++)
            {
                if (FindActiveButtonByTextFragment("姊崎宁宁") != null)
                {
                    Debug.LogError(
                        "LOVEPLUS_P000_OPENING_SMOKE_FAILED: unexpected host heroine choice appeared");
                    Application.Quit(2);
                    yield break;
                }
                if (!capturedHeroineVisual && characterRoot.activeInHierarchy &&
                    dialogueAdvanceButton.interactable && !screenPresentation.IsFading &&
                    screenPresentation.OverlayAlpha < 0.05f)
                {
                    capturedHeroineVisual = true;
                    ScreenCapture.CaptureScreenshot(
                        Path.Combine(outputDirectory, "06-p000-manaka-intro.png"), 2);
                    Debug.Log("LOVEPLUS_P000_HEROINE_VISUAL_REACHED: character=0");
                }
                if (roomRoot.activeInHierarchy &&
                    persistentSession.StoryMode.Phase == LovePlusStoryModePhase.Planning)
                {
                    // The 自宅 menu now fronts every planning phase; step through
                    // it exactly like a player tapping the 日程 bar.
                    ShowDaily();
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                if (dailyRoot.activeInHierarchy &&
                    persistentSession.StoryMode.Phase == LovePlusStoryModePhase.Planning)
                {
                    completedOpening = true;
                    break;
                }
                FindActiveButtonSilent("Advance Dialogue")?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!capturedHeroineVisual || !completedOpening)
            {
                Debug.LogError(
                    "LOVEPLUS_P000_OPENING_SMOKE_FAILED: Manaka introduction did not complete");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "07-story-schedule-after-p000.png"), 2);
            // CaptureScreenshot resolves at the end of a later frame, so the
            // schedule has to stay on screen until the file is written.
            yield return new WaitForSecondsRealtime(1f);
            Debug.Log("LOVEPLUS_P000_MANAKA_BRANCH_COMPLETE");

            ShowSceneSelect();
            yield return new WaitForSecondsRealtime(0.5f);
            var requiredReplayLabels = new[]
            {
                "00　故事开场",
                "01　高岭爱花介绍",
                "02　小早川凛子介绍",
                "03　姊崎宁宁介绍",
                "04　爱花路线后续对话"
            };
            if (requiredReplayLabels.Any(label =>
                    FindActiveTextButton(label) == null))
            {
                Debug.LogError(
                    "LOVEPLUS_SCENE_REPLAY_SMOKE_FAILED: scene catalog label missing");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "08-scene-select-all-routes.png"), 2);
            Debug.Log("LOVEPLUS_SCENE_REPLAY_CATALOG_READY: entries=5, routes=all");

            yield return StartCoroutine(RunOpeningReplayPreview(
                "t000", 0,
                Path.Combine(outputDirectory, "09-replay-manaka-introduction.png")));
            if (automatedPreviewFailed)
            {
                yield break;
            }
            yield return StartCoroutine(RunOpeningReplayPreview(
                "k000", 1,
                Path.Combine(outputDirectory, "10b-replay-rinko-introduction.png")));
            if (automatedPreviewFailed)
            {
                yield break;
            }
            yield return StartCoroutine(RunOpeningReplayPreview(
                "a000", 2,
                Path.Combine(outputDirectory, "10c-replay-nene-introduction.png")));
            if (automatedPreviewFailed)
            {
                yield break;
            }
            ConfigureOpeningCharacter(2);
            characterRoot.SetActive(false);

            StopOriginalScenario();
            yield return new WaitForSecondsRealtime(1f);
            ShowRoom();
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "10d-myroom-menu.png"), 2);
            yield return new WaitForSecondsRealtime(0.25f);
            ShowDaily();
            yield return new WaitForSecondsRealtime(0.5f);
            var automatedSchedule = persistentSession.StoryMode.CurrentDaySchedule;
            for (var slot = 0; slot < LovePlusCalendarState.OriginalDayPartCount; slot++)
            {
                var candidateIndex = slot == 0
                    ? automatedSchedule.Slots[slot].Candidates.ToList()
                        .FindIndex(value => value.EventState.IsEvent)
                    : 0;
                if (candidateIndex < 0)
                {
                    candidateIndex = 0;
                }
                for (var selection = 0; selection <= candidateIndex; selection++)
                {
                    SelectStoryScheduleCandidate(slot);
                }
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "11-four-slot-schedule.png"), 2);
            // CaptureScreenshot resolves at the end of a later frame, so the
            // schedule has to stay on screen until the file is written.
            yield return new WaitForSecondsRealtime(1f);
            ConfirmStorySchedule();
            var capturedScheduledEvent = false;
            var reachedNormalResult = false;
            for (var index = 0; index < 600; index++)
            {
                if (!capturedScheduledEvent &&
                    activePlayMode == DemoPlayMode.ScheduledEvent &&
                    dialogueRoot.activeInHierarchy &&
                    dialogueAdvanceButton.interactable &&
                    !screenPresentation.IsFading)
                {
                    capturedScheduledEvent = true;
                    ScreenCapture.CaptureScreenshot(
                        Path.Combine(outputDirectory, "12-scheduled-event.png"), 2);
                }
                if (normalResultRoot.activeInHierarchy &&
                    persistentSession.StoryMode.Phase ==
                        LovePlusStoryModePhase.PresentingNormalResult)
                {
                    reachedNormalResult = true;
                    break;
                }
                FindActiveButtonSilent("Advance Dialogue")?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!capturedScheduledEvent || !reachedNormalResult)
            {
                Debug.LogError(
                    "LOVEPLUS_STORY_MODE_PREVIEW_FAILED: scheduled event or normal result missing");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "13-normal-result.png"), 2);

            var revisionBeforeReload = persistentSession.Revision;
            LoadSavedGame();
            yield return new WaitForSecondsRealtime(0.5f);
            if (!normalResultRoot.activeInHierarchy ||
                persistentSession.Revision != revisionBeforeReload)
            {
                Debug.LogError("LOVEPLUS_STORY_MODE_PREVIEW_FAILED: save resume boundary drifted");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "14-restored-normal-result.png"), 2);
            while (persistentSession.StoryMode.Phase ==
                   LovePlusStoryModePhase.PresentingNormalResult)
            {
                ContinueAfterNormalActionResult();
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (persistentSession.Progression.Calendar.Day != 1 ||
                persistentSession.StoryMode.Phase != LovePlusStoryModePhase.Planning ||
                !roomRoot.activeInHierarchy)
            {
                Debug.LogError("LOVEPLUS_STORY_MODE_PREVIEW_FAILED: next day was not scheduled");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "15-next-day-myroom.png"), 2);
            yield return new WaitForSecondsRealtime(0.5f);
            ShowDaily();
            yield return new WaitForSecondsRealtime(0.5f);
            if (!dailyRoot.activeInHierarchy)
            {
                Debug.LogError("LOVEPLUS_STORY_MODE_PREVIEW_FAILED: next day was not scheduled");
                Application.Quit(2);
                yield break;
            }
            ScreenCapture.CaptureScreenshot(
                Path.Combine(outputDirectory, "16-next-day-schedule.png"), 2);

            yield return new WaitForSecondsRealtime(1f);
            Debug.Log($"LOVEPLUS_STANDALONE_PREVIEW_COMPLETE: {outputDirectory}");
            Application.Quit(0);
        }

        private IEnumerator RunOpeningReplayPreview(
            string sceneKey, int expectedCharacter, string screenshotPath)
        {
            ShowSceneSelect();
            yield return new WaitForSecondsRealtime(0.25f);
            StartSceneReplay(sceneKey);
            var capturedEntry = false;
            for (var index = 0; index < 600; index++)
            {
                if (!capturedEntry && selectedScene.Key == sceneKey &&
                    activePlayMode == DemoPlayMode.SceneReplay &&
                    activeOpeningProfile.Character == expectedCharacter &&
                    characterRoot.activeInHierarchy &&
                    dialogueAdvanceButton.interactable &&
                    !screenPresentation.IsFading &&
                    screenPresentation.OverlayAlpha < 0.05f)
                {
                    yield return StartCoroutine(CaptureScreenshotAndWait(screenshotPath));
                    capturedEntry = true;
                    Debug.Log(
                        "LOVEPLUS_SCENE_REPLAY_ENTRY_REACHED: " +
                        $"scene={sceneKey}, character={expectedCharacter}, isolated=true");
                }
                if (summaryRoot.activeInHierarchy)
                {
                    if (!capturedEntry || characterPresentation.MissingMotionClipCount != 0 ||
                        characterPresentation.MotionRequestCount == 0 ||
                        characterPresentation.MissingFaceClipCount != 0 ||
                        characterPresentation.FaceRequestCount == 0)
                    {
                        automatedPreviewFailed = true;
                        Debug.LogError(
                            "LOVEPLUS_OPENING_MOTION_ROUTE_FAILED: " +
                            $"scene={sceneKey}, captured={capturedEntry}, " +
                            $"requests={characterPresentation.MotionRequestCount}, " +
                            $"missing={characterPresentation.MissingMotionClipCount}, " +
                            $"faceRequests={characterPresentation.FaceRequestCount}, " +
                            $"missingFaces={characterPresentation.MissingFaceClipCount}");
                        Application.Quit(2);
                        yield break;
                    }
                    Debug.Log(
                        "LOVEPLUS_OPENING_MOTION_ROUTE_COMPLETE: " +
                        $"scene={sceneKey}, character={expectedCharacter}, " +
                        $"requests={characterPresentation.MotionRequestCount}, " +
                        $"selectors=[{string.Join(",", characterPresentation.RequestedMotionSelectors)}], " +
                        $"faceRequests={characterPresentation.FaceRequestCount}, " +
                        "missing=0, missingFaces=0");
                    yield break;
                }
                FindActiveButtonSilent("Advance Dialogue")?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.25f);
            }

            automatedPreviewFailed = true;
            Debug.LogError(
                "LOVEPLUS_SCENE_REPLAY_SMOKE_FAILED: " +
                $"scene={sceneKey}, expectedCharacter={expectedCharacter}");
            Application.Quit(2);
        }

        private Button FindActiveButton(string buttonName)
        {
            var result = FindActiveButtonSilent(buttonName);
            if (result != null)
            {
                return result;
            }

            Debug.LogError($"LovePlus automated preview could not find button: {buttonName}");
            return null;
        }

        private Button FindActiveButtonSilent(string buttonName)
        {
            var buttons = canvas.GetComponentsInChildren<Button>(true);
            foreach (var button in buttons)
            {
                if (button.name == buttonName && button.gameObject.activeInHierarchy)
                {
                    return button;
                }
            }
            return null;
        }

        private Button FindActiveButtonByTextFragment(string fragment)
        {
            foreach (var button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (!button.gameObject.activeInHierarchy)
                {
                    continue;
                }
                var label = button.GetComponentInChildren<Text>(true);
                if (label != null && label.text.Contains(fragment))
                {
                    return button;
                }
            }
            return null;
        }

        private Button FindActiveTextButton(string label)
        {
            foreach (var button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (button.gameObject.activeInHierarchy &&
                    button.transform.parent != null &&
                    string.Equals(
                        button.transform.parent.name,
                        label,
                        StringComparison.Ordinal))
                {
                    return button;
                }
            }
            return null;
        }

        public void OnDialogueFinished()
        {
            if (capsulePlayback != null)
            {
                FinishCapsulePlayback(capsulePlayback.Runtime?.Status == ScenarioRuntimeStatus.Completed
                    ? LovePlusCapsulePlaybackSession.ExitKind.End : LovePlusCapsulePlaybackSession.ExitKind.StartStop);
                return;
            }
            if (activePlayMode == DemoPlayMode.LoverDate && loverDateSession != null) return;
            if (activePlayMode == DemoPlayMode.LoverTravel && loverTravelSession != null) return;
            if (activePlayMode == DemoPlayMode.CallingDate && callingDateSession != null) return;
            if (activePlayMode == DemoPlayMode.DokodemoDate && dokodemoDateSession != null) return;
            if (IsDeferredScene) return;
            if (isQuitting)
            {
                return;
            }

            if (eventGalleryReplay)
            {
                ReturnToEventGalleryAfterPlayback();
                return;
            }

            scenarioSessionActive = false;
            scenarioRuntimeCompleted = false;
            scenarioAdvanceRequested = false;
            dialoguePresenter.StopScenarioVoice();
            ResetPortableAudioBoundary("event-complete");
            if (activePlayMode == DemoPlayMode.ScheduledEvent && scenarioRunSucceeded && CurrentRtmEstimate() != null)
            {
                scenarioRunSucceeded = false;
                StartLoverScheduleTransition(() =>
                {
                    ResetPortableScreenBoundary("event-complete");
                    FinishScheduledStoryEvent(true);
                }, LovePlusScreenTransition.TransitionColor.Black);
                return;
            }
            if (!synchronousLoading && activePlayMode == DemoPlayMode.ScheduledEvent && scenarioRunSucceeded &&
                storyModeSession.IsExecutingLoverAction && IsScreenFullyCovered())
            {
                scenarioRunSucceeded = false;
                var coverColor = ResolveSeamlessScreenTransitionColor();
                StartLoverScheduleTransition(() =>
                {
                    ResetPortableScreenBoundary("event-complete");
                    FinishScheduledStoryEvent(true);
                }, coverColor);
                return;
            }
            if (activePlayMode == DemoPlayMode.ScheduledEvent && scenarioRunSucceeded &&
                !friendScheduleTransitionActive && !storyModeSession.IsExecutingLoverAction)
            {
                var needsFriendEstimateWhite = persistentSession.StoryMode.PendingFollowupEvent != null &&
                    persistentSession.StoryMode.LastNormalResult?.NeedsSettlement == true;
                var transition = LovePlusScreenTransition.ForCanvas(canvas);
                if (!transition.IsRunning && (needsFriendEstimateWhite || !synchronousLoading))
                {
                    // Keep the authored fade (e.g. FadeOut to black) in place until Friend's white
                    // schedule cover is 100% opaque, so the previous scene never flashes through
                    // between the black ending and the white transition into the next slot or estimate.
                    var immediateWhiteTakeover = IsScreenFullyCovered() &&
                        ResolveSeamlessScreenTransitionColor() == LovePlusScreenTransition.TransitionColor.White;
                    scenarioRunSucceeded = false;
                    StartFriendScheduleTransition(() =>
                    {
                        ResetPortableScreenBoundary("event-complete");
                        FinishScheduledStoryEvent(true);
                    }, LovePlusScreenTransition.TransitionColor.White, immediateWhiteTakeover);
                    return;
                }
            }
            if (activePlayMode == DemoPlayMode.StoryOpening)
            {
                var succeeded = scenarioRunSucceeded;
                scenarioRunSucceeded = false;
                if (succeeded)
                    LovePlusScreenTransition.ForCanvas(canvas).Play(() =>
                    {
                        ResetPortableScreenBoundary("event-complete");
                        FinishStoryOpening(true);
                    });
                else
                {
                    ResetPortableScreenBoundary("event-complete");
                    FinishStoryOpening(false);
                }
                return;
            }
            ResetPortableScreenBoundary("event-complete");
            if (activePlayMode == DemoPlayMode.ScheduledEvent)
            {
                FinishScheduledStoryEvent(scenarioRunSucceeded);
                scenarioRunSucceeded = false;
                return;
            }
            if (activePlayMode == DemoPlayMode.PostActionReaction)
            {
                FinishPostActionReaction(scenarioRunSucceeded);
                scenarioRunSucceeded = false;
                return;
            }
            if (activePlayMode == DemoPlayMode.FriendTelephone)
            {
                FinishFriendTelephone(scenarioRunSucceeded);
                scenarioRunSucceeded = false;
                return;
            }
            if (scenarioRunSucceeded)
            {
                if (activePlayMode == DemoPlayMode.SceneReplay ||
                    activePlayMode == DemoPlayMode.ScriptBankReplay)
                {
                    persistentSession.CompleteEvent(recordCompletion: false);
                }
                else
                {
                    persistentSession.Progression.Calendar.AdvanceDayPart();
                    persistentSession.CompleteEvent(
                        recordCompletion: activePlayMode == DemoPlayMode.Story);
                }
            }
            else
            {
                persistentSession.AbortEvent();
            }
            if (activePlayMode == DemoPlayMode.ScriptBankReplay)
            {
                scenarioRunSucceeded = false;
                RefreshPersistentUi();
                if (FinishWeatherDebugTest())
                {
                    return;
                }
                if (FinishVoiceBlowDebugTest())
                {
                    return;
                }
                ReturnAfterScriptBankReplay();
                return;
            }
            SetStoryModePanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            CreateSummaryScreen();
            summaryRoot.SetActive(true);
            RefreshScenarioDebugPanel();
            var progression = persistentSession.Progression;
            var relation = progression.Relationship(SelectedRelationshipGirl(progression));
            var isStory = activePlayMode == DemoPlayMode.Story;
            var isReplay = activePlayMode == DemoPlayMode.SceneReplay;
            var isScriptBankReplay = activePlayMode == DemoPlayMode.ScriptBankReplay;
            var nextStoryScene = isStory && scenarioRunSucceeded
                ? storyFlow.FindNextStoryScene(progression)
                : null;
            summaryText.text =
                $"{(isScriptBankReplay ? "全量 SBIN2" : isReplay ? "场景回看" : isStory ? "主线剧情" : "今日活动")}　{selectedActivity}\n\n" +
                $"第 {progression.Calendar.Day + 1:000} 天 / 时段 {progression.Calendar.DayPart + 1}\n" +
                $"友好 {relation.Friendship:000}　心动 {relation.Tokimeki:000}\n\n" +
                (scenarioRunSucceeded
                    ? isScriptBankReplay
                        ? "该段从外部 Scenario IR 执行，不改变主线进度。"
                        : isReplay
                            ? "回看不会改变进度，也可以选择其他已移植场景。"
                        : nextStoryScene != null
                            ? $"下一场景：{nextStoryScene.ShortTitle}"
                            : isStory
                                ? "当前可玩的演示路线已经完成。"
                                : "已完成本次活动。"
                    : "场景失败或中断，未保存进度。");
            summaryPrimaryLabel.text = isStory && nextStoryScene != null
                ? "进入下一场景"
                : isStory
                    ? "前往场景选择"
                    : isReplay
                        ? "前往场景选择"
                        : isScriptBankReplay
                            ? "返回 SBIN2"
                            : "再玩一天";
            scenarioRunSucceeded = false;
            RefreshPersistentUi();
        }

        private void ContinueAfterSummary()
        {
            if (retrospectReturnSavePending)
            {
                TryCompleteRetrospectReturn();
                return;
            }
            if (endingSavePending)
            {
                ShowFriendModeCompletion();
                return;
            }
            if (persistentSession?.Progression?.LoverMode?.CurrentSleep?.Pending != null)
            {
                StartOrContinueStory(preserveScheduledExecution: true);
                return;
            }
            if (persistentSession?.Progression?.FriendMode?.IsCompleted == true &&
                persistentSession.StoryMode.Phase == LovePlusStoryModePhase.FriendModeCompleted)
            {
                ShowFriendModeCompletion();
                return;
            }
            if (activePlayMode == DemoPlayMode.StoryOpening ||
                activePlayMode == DemoPlayMode.ScheduledEvent)
            {
                StartOrContinueStory();
                return;
            }
            if (activePlayMode == DemoPlayMode.Story)
            {
                StartOrContinueStory();
                return;
            }
            if (activePlayMode == DemoPlayMode.SceneReplay)
            {
                ShowSceneSelect();
                return;
            }
            if (activePlayMode == DemoPlayMode.ScriptBankReplay)
            {
                ReturnAfterScriptBankReplay();
                return;
            }
            ShowRoom();
        }

        private void FinishStoryOpening(bool succeeded)
        {
            if (!succeeded)
            {
                persistentSession.AbortEvent();
                ShowStoryModeFailure(
                    "开场未能完成。进度停留在 p000 开始前，可以重新尝试。");
                return;
            }

            persistentSession.CompleteEvent(recordCompletion: true);
            storyModeSession.CompleteOpeningAndBuildSchedule(CurrentStoryDayKind());
            Debug.Log("LOVEPLUS_STORY_MODE_OPENING_COMPLETE: schedule-ready=true");
            ShowRoom();
            ShowFriendIntroductionTutorial();
        }

        private void AbortScheduledScriptAtBoundary(string fault)
        {
            RetireSceneScriptTextCommands();
            DisposeLoverEventArchive();
            DisposeLoverOrdinaryEventQueries();
            StopLoverOutingUi();
            StopLoverQuizUi();
            persistentSession.AbortEvent();
            if (persistentSession.RollbackScheduledEventCheckpoint())
            {
                // The checkpoint covers progression (relationships/mail/calendar),
                // VM state (flags/quests/RNG), and scheduler (cached token/grade).
                // Rebind every host-owned model reference before any save/retry.
                RecreateStoryModeSession();
                activeScenarioState = null;
                activeOpeningProfile = persistentSession.Progression.OpeningProfile;
                RefreshDialogueTextResolver();
            }
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.ExecutingScenario)
                storyModeSession.AbortScheduledEvent(fault);
        }

        private void FinishScheduledStoryEvent(bool succeeded)
        {
            // The selected VM is finished. Detach its callbacks before either
            // publishing or rolling back the roots they captured.
            //Retire wrappers before their underlying name/text owners. Restoring
            //a wrapper's previous delegate after destroying that owner revives it.
            RetireSceneScriptTextCommands();
            DisposeLoverRenewalSkinship();
            if (!succeeded)
            {
                DisposeLoverEventArchive();
                AbortScheduledScriptAtBoundary("ScenarioRuntime did not complete.");
                ShowStoryModeFailure(
                    "剧情脚本未能完成。本时段没有结算，也没有推进时间。");
                return;
            }

            var completingLoverAction = storyModeSession.IsExecutingLoverAction;
            var loverEstimate = completingLoverAction ? CurrentRtmEstimate() : null;
            var loverEstimateClock = loverEstimate != null ? storyModeSession.LoverActionTime : null;
            try
            {
                var completedDiary = CompleteLoverEventArchive();
                DisposeLoverEventArchive();
                DisposeLoverOrdinaryEventQueries();
                persistentSession.CompleteEvent(recordCompletion: true);
                if (completedDiary != null) persistentSession.StoryMode.CommitLoverDiary(completedDiary);
                storyModeSession.CompleteScheduledEvent();
                persistentSession.CommitScheduledEventCheckpoint();
            }
            catch (Exception exception)
            {
                AbortScheduledScriptAtBoundary(exception.Message);
                ShowStoryModeFailure("剧情结算未完成，进度已保留，请重试。");
                return;
            }
            RefreshPersistentUi();
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.LoverHome)
            {
                if (loverEstimateClock.HasValue)
                    ShowLoverScheduleResult(loverEstimate, loverEstimateClock.Value, ShowLoverSleepBoundary);
                else ShowLoverSleepBoundary();
                return;
            }
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.PresentingNormalResult)
            {
                ShowNormalActionResult(persistentSession.StoryMode.LastNormalResult);
                return;
            }
            if (persistentSession.StoryMode.Phase ==
                LovePlusStoryModePhase.FriendModeCompleted)
            {
                ShowFriendModeCompletion();
                return;
            }
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.DayComplete)
            {
                ShowRoom();
                return;
            }
            ExecuteNextStorySlot();
        }

        private void ClearStoryFailureNotice()
        {
            if (storyFailureOverlay == null) return;
            storyFailureOverlay.SetActive(false);
            if (Application.isPlaying) Destroy(storyFailureOverlay);
            else DestroyImmediate(storyFailureOverlay);
            storyFailureOverlay = null;
        }

        private void ShowStoryModeFailure(string message)
        {
            if (FinishWeatherDebugTest(message)) return;
            if (FinishDateTravelDebugTest(message)) return;
            if (FinishTravelDreamDebugTest(message)) return;
            if (FinishVoiceBlowDebugTest(message)) return;
            if (FinishMyroomDebugTest(message)) return;
            ClearStoryFailureNotice();
            if (endingSavePending)
            {
                CreateSummaryScreen();
                characterRoot.SetActive(false);
                fullBleedBackdrop.SetActive(true);
                SetPrimaryPanelsInactive();
                summaryRoot.SetActive(true);
                summaryText.text = message;
                summaryPrimaryLabel.text = "重新尝试";
                RefreshPersistentUi();
                RefreshScenarioDebugPanel();
                return;
            }
            var canReturnToRoom = persistentSession?.HasLoadedSave == true &&
                (persistentSession.Progression?.LoverMode?.IsActive == true ||
                 persistentSession.StoryMode?.OpeningCompleted == true);
            if (canReturnToRoom)
            {
                if (persistentSession.Progression?.LoverMode?.IsActive == true)
                {
                    if (persistentSession.StoryMode?.Phase == LovePlusStoryModePhase.Faulted)
                        storyModeSession?.RecoverLoverHomeFromFault();
                    ShowLoverHomeCore(suppressAutoDispatch: true);
                }
                else
                {
                    ShowRoom();
                }
            }
            else
            {
                characterRoot.SetActive(false);
                fullBleedBackdrop.SetActive(true);
                SetPrimaryPanelsInactive();
                RefreshPersistentUi();
                RefreshScenarioDebugPanel();
            }
            ShowStoryFailureNotice(message, !canReturnToRoom && titlePresentation != null ? (Action)ShowTitle : null);
        }

        private void ShowStoryFailureNotice(string message, Action onDismiss = null)
        {
            ClearStoryFailureNotice();
            var overlay = CreateRectObject("Story Failure Overlay", canvas.transform);
            Stretch((RectTransform)overlay.transform);
            overlay.transform.SetAsLastSibling();
            var overlayCanvas = overlay.AddComponent<Canvas>();
            overlayCanvas.overrideSorting = true;
            overlayCanvas.sortingOrder = (canvas != null ? canvas.sortingOrder : 0) + 15;
            overlay.AddComponent<GraphicRaycaster>();
            overlay.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.42f);
            var dialog = LovePlusInformationDialog.Create(
                overlay.transform, uiFont, "Story Failure Notice", Vector2.zero, "I N F O R M A T I O N");
            dialog.ConfigureSysPopupSounds(PlayUiSoundEffect);
            dialog.ShowAcknowledgement(string.IsNullOrWhiteSpace(message) ? "当前剧情暂时无法播放，已返回房间。" : message, () =>
            {
                ClearStoryFailureNotice();
                onDismiss?.Invoke();
            }, "确定");
            storyFailureOverlay = overlay;
        }

        private void ShowTitle()
        {
            if (capsulePlayback != null && !FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop, returnToList: false)) return;
            ResetLoverWakeupSoonGate();
            HideLoverHome();
            if (titlePresentation.VisitCount > 0)
            {
                ShowTitleMenu();
                return;
            }
            if (synchronousLoading)
            {
                ShowTitleImmediate();
                return;
            }
            if (titleLoading) return;
            titleLoading = true;
            StartCoroutine(RunTitleLoadingTransition());
        }

        private IEnumerator RunTitleLoadingTransition()
        {
            yield return RunLoadingTransition(PrepareTitle());
            titlePresentation?.EnsureBgmStarted();
        }

        private IEnumerator PrepareTitle()
        {
            try
            {
                StopOriginalScenario();
                BeginScriptBankPreparation();
                while (!scriptBankPreparation.IsCompleted) yield return null;
                var character = persistentSession?.HasLoadedSave == true
                    ? persistentSession.Progression.OpeningProfile.Character : -1;
                LovePlusTitleGirlSelection selection = null;
                LovePlusLoadedScenario loaded = null;
                if (character >= 0 && character < OpeningCharacterResources.Length && EnsureScriptBankCatalogLoaded())
                {
                    using (new Unity.Profiling.ProfilerMarker("LovePlus.Loading.TitleSelection").Auto())
                        selection = PrepareTitleGirlSelection(character, LoverLocalNow);
                    var token = selection.Token;
                    var task = Task.Run(() => LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, token));
                    var request = LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(OpeningCharacterResources[character]);
                    // Tick(0) prepares the first original title pose. When NativeMotions
                    // is streamable directly from the ROM pack (or via streaming disk cache),
                    // prewarm the read stream off-thread instead of buffering 130+ MiB in RAM.
                    var canStreamMotions = LovePlus.Content.LovePlusResources.CanOpenReadStream("LovePlusDemo/Characters/NativeMotions");
                    var motionStreamPrep = canStreamMotions
                        ? (copyrightNativeMotionsStreamPreparation ??
                           Task.Run(() => LovePlus.Content.LovePlusResources.PrepareReadStream("LovePlusDemo/Characters/NativeMotions")))
                        : null;
                    copyrightNativeMotionsStreamPreparation = null;
                    var motionRequest = canStreamMotions
                        ? null
                        : LovePlus.Content.LovePlusResources.LoadAsync<TextAsset>("LovePlusDemo/Characters/NativeMotions");
                    while (!task.IsCompleted || !request.isDone ||
                           (motionStreamPrep != null && !motionStreamPrep.IsCompleted) ||
                           (motionRequest != null && !motionRequest.isDone)) yield return null;
                    try { loaded = task.GetAwaiter().GetResult(); }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                        ShowStoryModeFailure("标题资源读取失败，请检查资源包。");
                        yield break;
                    }
                }
                ShowTitleImmediate(selection, loaded);
            }
            finally { titleLoading = false; }
        }

        private void ShowTitleImmediate(LovePlusTitleGirlSelection preparedSelection = null,
            LovePlusLoadedScenario preparedTitle = null)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.ShowTitleImmediate").Auto();
            ClearScreensForTitle();
            titlePresentation.Hide();
            EnsureTitleBgmClipsFreshForDisplay();
            var titleGirlReady = ConfigureTitleGirlFromSave(preparedSelection, preparedTitle);
            var deferTitleBgm = !synchronousLoading && startupSequence != null && startupSequence.IsLoading;
            var selectedTitleBgVariant = LovePlusTitleBackgroundRules.Select(
                LoverLocalNow,
                persistentSession.StoryMode.Profile,
                persistentSession.Progression.ProfileConfessionDate ?? persistentSession.Progression.LoverMode.RelationshipStartedDate,
                persistentSession.Progression.FriendMode.LoverGirlId);
            EnsureOriginalTitleBackgroundVariant(selectedTitleBgVariant);
            titlePresentation.Show(LoverLocalNow, titleGirlReady, titleGirlReady && !titleLoverAppearanceLoading,
                selectedTitleBgVariant,
                deferBgm: deferTitleBgm);
            RefreshTitleBackground(titlePresentation.BackgroundVariant);
            if (!synchronousLoading) PrepareTitleSaveSelection();
            RefreshScenarioDebugPanel();
            Debug.Log(
                $"LOVEPLUS_TITLE_READY: background={titlePresentation.BackgroundVariant}, " +
                $"titleGirl={titleGirlReady}, sbin2={titleGirlReady}");
        }

        private void ClearScreensForTitle()
        {
            CancelTitleSettingsTransition();
            loverScriptStatus?.HideImmediately();
            if (friendProgressPanel != null) friendProgressPanel.Hide();
            RetireScenarioItemSprite();
            ResetLoverHomeScriptContext();
            RetireGalleryProcessPersonEyes();
            roomSaveDialog?.HideImmediately();
            endingSaveDialog?.HideImmediately();
            if (titleUnavailableModalRoot != null)
                titleUnavailableModalRoot.SetActive(false);
            settingsOverlay?.HideImmediately();
            eventGalleryUi?.Hide();
            dataManagementUi?.Hide();
            dokodemoDateUi?.Hide();
            meishiUi?.Hide();
            CleanupVrCameraImmediate();
            ClearVrCameraCachedLplusAppearance();
            StopOriginalScenario();
            RetireLoverCapsuleHomeGallery();
            SetStoryModePanelsInactive();
            characterPresentation?.SetPlaybackPaused(false);
            modelInspectionPage?.Hide();
            modelCommandTestPage?.Hide();
            instructionDebugPage?.Hide();
            backgroundPresentation?.SetBackgroundVisible(false);
            fullBleedBackdrop.SetActive(false);
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            summaryRoot.SetActive(false);
            ClearStoryFailureNotice();
        }

        private void ShowTitleMenu()
        {
            var continuing = titlePresentation.Phase != LovePlusTitlePhase.Hidden && titleRoot.activeSelf;
            ClearScreensForTitle();
            EnsureTitleBgmClipsFreshForDisplay();
            if (titleSaveStatusText != null)
                titleSaveStatusText.text = string.Empty;
            titlePresentation.ShowMenu(LoverLocalNow, LovePlusTitleBackgroundRules.Select(LoverLocalNow,
                persistentSession.StoryMode.Profile,
                persistentSession.Progression.ProfileConfessionDate ?? persistentSession.Progression.LoverMode.RelationshipStartedDate,
                persistentSession.Progression.FriendMode.LoverGirlId));
            if (!continuing) RefreshTitleBackground(titlePresentation.BackgroundVariant);
            RefreshScenarioDebugPanel();
            Debug.Log($"LOVEPLUS_TITLE_MENU_RETURN: continuing={continuing}, background={titlePresentation.BackgroundVariant}");
        }

        private void EnsureTitleStoryBackground()
        {
            if (titlePresentation.Phase == LovePlusTitlePhase.Hidden || !titleRoot.activeSelf)
                ShowTitleMenu();
            titlePresentation.ShowStoryContent();
        }

        private void OpenMainMenu()
        {
            titlePresentation.OnTouchStart();
            RefreshPersistentUi();
            RefreshScenarioDebugPanel();
            Debug.Log("LOVEPLUS_MAIN_MENU_READY");
        }

        private void OpenGameSettingsFromRoom()
        {
            CreateGameSettingsOverlay();
            if (settingsOverlay == null)
            {
                ShowRoomHint("设置资源尚未就绪。");
                return;
            }
            settingsOverlay.Show(
                LovePlusGameSettingsHost.Myroom,
                null,
                roomTopBar,
                roomStatusBar,
                roomContent);
            settingsOverlay.ShowCategories();
            Debug.Log("LOVEPLUS_GAME_SETTINGS_OPENED: host=Myroom");
        }

        private void OpenMainMenuFromOverlay()
        {
            ShowTitle();
            StartCoroutine(OpenTitleMenuAfterIntro());
        }

        private IEnumerator OpenTitleMenuAfterIntro(string processStatus = null)
        {
            while (titleLoading || titlePresentation.Phase == LovePlusTitlePhase.Intro)
            {
                yield return null;
            }
            titlePresentation.OnTouchStart();
            RefreshPersistentUi();
            if (!string.IsNullOrEmpty(processStatus))
            {
                titleSaveStatusText.text = processStatus;
            }
            RefreshScenarioDebugPanel();
        }

        private LovePlusTitleGirlPlayback titleGirlPlayback;

        private bool ConfigureTitleGirlFromSave(LovePlusTitleGirlSelection preparedSelection = null,
            LovePlusLoadedScenario preparedTitle = null)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.ConfigureTitleGirlFromSave").Auto();
            var character = persistentSession?.HasLoadedSave == true
                ? persistentSession.Progression.OpeningProfile.Character : -1;
            if (character < 0 || character >= OpeningCharacterResources.Length ||
                (synchronousLoading && preparedSelection == null && preparedTitle == null &&
                 LovePlus.Content.LovePlusResources.MountedRoot != null))
            {
                characterRoot.SetActive(false);
                return false;
            }
            if (!EnsureScriptBankCatalogLoaded())
            {
                Debug.LogError("LOVEPLUS_TITLE_GIRL_SCRIPT_BANK_MISSING");
                return false;
            }
            var selection = preparedSelection ?? PrepareTitleGirlSelection(character, LoverLocalNow);
            var loaded = preparedTitle ?? LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, selection.Token);
            characterRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            characterRoot.transform.localScale = Vector3.one;
            originalCharacterCoordinateRoot.localPosition = new Vector3(0f, -1.26f, 0f);
            originalCharacterCoordinateRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
            originalCharacterCoordinateRoot.localScale = Vector3.one * 1.55f;
            var axis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)character);
            characterPresentation.MotionCharacterAxis = axis;
            characterPresentation.MotionModelVariantAxis = 0;
            cameraPresentation.CharacterAxis = axis;
            fashionPresentation.ResetCharacter((uint)character);
            SwitchCharacterVisual(OpeningCharacterResources[character]);
            // Embedded title models carry SMAT defaults. Publish the same
            // runtime palette/hair constants used by the scenario appearance
            // path before the portrait is exposed.
            var appearance = fashionPresentation.CaptureState((uint)character);
            ApplyFashionMaterialState(characterVisual, appearance.HairColor,
                appearance.SuntanMode, appearance.SuntanStrength);
            cameraPresentation.SetCamera(0);
            // Title3c76e8 ->230e24 ->1fc33c initializes a new actor and
            // re-enables its+1d7 mouth writer. The shared Unity lip component
            // may still carry a previous script's25/648 disable state.
            var lipSync = GetComponent<LovePlusVoiceLipSync>();
            lipSync.SetEnabled(true);
            if (titleGirlPlayback == null) titleGirlPlayback = gameObject.AddComponent<LovePlusTitleGirlPlayback>();
            titleGirlPlayback.Prepare(persistentSession, characterPresentation, selection, loaded,
                scenarioPresentation.VoiceResolver, dialogueAudioSource, lipSync.StartVoice,
                titlePresentation.VisitCount > 0);
            titlePresentation.RegisterTitleGirlPlayback(titleGirlPlayback, worldCamera, cameraPresentation.OriginalFieldOfViewDegrees);
            titlePresentation.RegisterPendingTitleAppearanceCancellation(CancelPendingTitleLoverAppearance);
            BeginTitleLoverAppearance(selection, loaded);
            characterRoot.SetActive(false);
            return true;
        }

        private void DispatchTitleSelection(LovePlusTitleDispatch dispatch)
        {
            Debug.Log(
                $"LOVEPLUS_TITLE_NATIVE_DISPATCH: selection={dispatch.Selection}, " +
                $"process=0x{dispatch.ProcessId:x2}, " +
                $"conditionalBridge={dispatch.IsConditionalBridge}");
            switch (dispatch.Selection)
            {
                case 0:
                    ShowTitleOptions();
                    return;
                case 1:
                    // GameMode/FileSelect is content on the live Title host.
                    StartNewGame();
                    return;
                case 2:
                    ShowEventGallery();
                    return;
                case 3:
                    ShowDataManagement();
                    return;
                case 4: // CommunicationHome (0x09) — Meishi temporarily masked; return to Main Menu on Release
                    if (ShouldOpenTitleInstructionDebug(dispatch.Selection, Application.isEditor, Debug.isDebugBuild))
                    {
                        titlePresentation.Hide();
                        characterRoot.SetActive(false);
                        backgroundPresentation?.SetBackgroundVisible(true);
                        fullBleedBackdrop.SetActive(true);
                        ShowInstructionDebug();
                    }
                    else
                    {
                        ShowTitleMenu();
                    }
                    return;
                case 5:
                    ShowDokodemoDateHome();
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(dispatch));
            }
        }

        private GameObject titleUnavailableModalRoot;
        private LovePlusInformationDialog titleUnavailableDialog;

        private void ShowTitleUnavailableProcess(string title, int processId)
        {
            ShowTitleMenu();
            if (titleRoot == null) return;
            if (titleUnavailableModalRoot == null)
            {
                titleUnavailableModalRoot = CreateSolidPanel(
                    "Title Unavailable Process Modal",
                    titleRoot.transform,
                    new Color(0f, 0f, 0f, 0.24f));
                var safe = CreateRectObject("Title Unavailable Safe Area", titleUnavailableModalRoot.transform);
                Stretch((RectTransform)safe.transform);
                safe.AddComponent<LovePlusSafeArea>();
                titleUnavailableDialog = LovePlusInformationDialog.Create(
                    safe.transform,
                    uiFont,
                    "Title Unavailable Process Dialog",
                    Vector2.zero,
                    "I N F O R M A T I O N");
                titleUnavailableDialog.ConfigureSysPopupSounds(PlayUiSoundEffect);
            }
            titleUnavailableModalRoot.SetActive(true);
            titleUnavailableModalRoot.transform.SetAsLastSibling();
            titleUnavailableDialog.ShowAcknowledgement(
                $"「{title}」功能暂未开放。",
                () =>
                {
                    if (titleUnavailableModalRoot != null)
                        titleUnavailableModalRoot.SetActive(false);
                },
                "确定");
            Debug.Log($"LOVEPLUS_TITLE_PROCESS_UNAVAILABLE: title={title}, process=0x{processId:x2}");
        }

        private void ShowDaily()
        {
            CreateDailyScreen();
            ResetPortableScreenBoundary("show-daily");
            SetStoryModePanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            EnsureLoverRoomShell();
            dailyRoot.SetActive(true);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            summaryRoot.SetActive(false);
            RefreshPersistentUi();
            RefreshRoomBackground();
            RefreshStoryScheduleUi();
            RefreshScenarioDebugPanel();
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.Planning)
                PrepareFriendScheduleResultModel();
        }

        private void ShowSceneSelect()
        {
            CreateSceneSelectScreen();
            StopOriginalScenario();
            ResetPortableScreenBoundary("show-scene-select");
            SetStoryModePanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            SetStoryModePanelsInactive();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(true);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            summaryRoot.SetActive(false);
            RefreshPersistentUi();
            RefreshScenarioDebugPanel();
        }

        private void ShowScriptBankSelect()
        {
            CreateScriptBankSelectScreen();
            StopOriginalScenario();
            ResetPortableScreenBoundary("show-script-bank-select");
            SetPrimaryPanelsInactive();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(true);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            summaryRoot.SetActive(false);
            EnsureScriptBankTitleBar(
                ref scriptBankSelectTitleBar,
                ref scriptBankSelectFallbackTitleBar,
                scriptBankSelectRoot.transform,
                "Script Bank Title Bar",
                "脚本播放");
            RefreshPersistentUi();
            RefreshScenarioDebugPanel();
            if (scriptBankCatalog == null)
            {
                scriptBankStatusText.text = "正在扫描…";
                RefreshScriptBankList();
                if (scriptBankCatalogCoroutine == null)
                {
                    scriptBankCatalogCoroutine = StartCoroutine(LoadScriptBankCatalogForUi());
                }
                return;
            }
            RefreshScriptBankList();
        }

        private IEnumerator LoadScriptBankCatalogForUi()
        {
            BeginScriptBankPreparation();
            while (!scriptBankPreparation.IsCompleted) yield return null;
            EnsureScriptBankCatalogLoaded();
            scriptBankCatalogCoroutine = null;
            if (scriptBankSelectRoot != null && scriptBankSelectRoot.activeInHierarchy)
            {
                RefreshScriptBankList();
            }
        }

        private bool EnsureScriptBankCatalogLoaded()
        {
            if (scriptBankCatalog != null)
            {
                return true;
            }

            var root = LovePlusExternalContentRoot.DefaultPath;
            try
            {
                BeginScriptBankPreparation();
                var prepared = scriptBankPreparation.GetAwaiter().GetResult();
                scriptBankScan = prepared.scan;
                if (scriptBankScan.Status != LovePlusContentScanStatus.Available)
                {
                    scriptBankPreparation = null; // A later retry can discover installed content.
                    scriptBankEntries = Array.Empty<LovePlusScenarioPlayerCatalogEntry>();
                    if (scriptBankStatusText != null)
                        scriptBankStatusText.text = $"资源未就绪：{scriptBankScan.Status}";
                    Debug.LogWarning($"LOVEPLUS_DEMO_SCRIPT_BANK_CONTENT_UNAVAILABLE: {scriptBankScan.CatalogError}");
                    return false;
                }
                scriptBankCatalog = prepared.catalog;
                var backgroundWarning = prepared.backgroundError;
                if (prepared.backgrounds != null && backgroundPresentation != null)
                    backgroundPresentation.ConfigureExternalContent(prepared.backgrounds);
                else if (backgroundWarning != null)
                    Debug.LogWarning("LOVEPLUS_DEMO_SCRIPT_BANK_BACKGROUND_UNAVAILABLE: " + backgroundWarning);
                scriptBankEntries = scriptBankCatalog.entries
                    .Where(value => value != null)
                    .OrderBy(value => value.script, StringComparer.Ordinal)
                    .ToArray();
                scriptBankPage = 0;
                if (scriptBankStatusText != null)
                {
                    scriptBankStatusText.text = backgroundWarning == null
                        ? $"{scriptBankEntries.Count} 个文件"
                        : $"{scriptBankEntries.Count} 个文件（背景资源不可用）";
                }
                Debug.Log(
                    "LOVEPLUS_DEMO_SCRIPT_BANK_CATALOG_READY: " +
                    $"entries={scriptBankEntries.Count}, version={scriptBankCatalog.catalogVersion}, " +
                    $"content={scriptBankScan.ContentVersion}, root={scriptBankScan.RootPath}");
                return true;
            }
            catch (Exception exception)
            {
                scriptBankCatalog = null;
                scriptBankPreparation = null;
                scriptBankEntries = Array.Empty<LovePlusScenarioPlayerCatalogEntry>();
                if (scriptBankStatusText != null)
                {
                    scriptBankStatusText.text = "目录读取失败，请检查日志";
                }
                Debug.LogError("LOVEPLUS_DEMO_SCRIPT_BANK_CATALOG_FAILED: " + exception);
                return false;
            }
        }

        private void RefreshScriptBankList()
        {
            if (scriptBankPageText == null || scriptBankStatusText == null)
            {
                return;
            }

            LayoutScriptBankSelectScreen();
            var displayRows = BuildScriptBankDisplayRows(out var matchedFileCount);
            var count = displayRows.Count;
            var pageSize = Mathf.Max(1, scriptBankActiveRowCount);
            var maxPage = count == 0
                ? 0
                : Mathf.Max(0, (count - 1) / pageSize);
            scriptBankPage = Mathf.Clamp(scriptBankPage, 0, maxPage);
            scriptBankPageText.text = count == 0
                ? "0 / 0"
                : $"{scriptBankPage + 1} / {maxPage + 1}";

            if (scriptBankCatalog != null)
            {
                var totalCount = scriptBankEntries?.Count ?? 0;
                scriptBankStatusText.text = matchedFileCount == totalCount
                    ? $"{totalCount} 个文件"
                    : $"{matchedFileCount} / {totalCount}";
            }
            scriptBankEmptyText.gameObject.SetActive(
                scriptBankCatalog != null && count == 0);
            scriptBankPreviousPageButton.interactable = count > 0 && scriptBankPage > 0;
            scriptBankNextPageButton.interactable = count > 0 && scriptBankPage < maxPage;
            if (scriptBankPageJumpInput != null && !scriptBankPageJumpInput.isFocused)
            {
                scriptBankPageJumpInput.SetTextWithoutNotify(
                    count == 0 ? string.Empty : (scriptBankPage + 1).ToString());
            }
            if (scriptBankSearchClearButton != null)
            {
                scriptBankSearchClearButton.gameObject.SetActive(
                    !string.IsNullOrEmpty(scriptBankSearchQuery));
            }
            RefreshScriptBankFilterAppearance();

            for (var row = 0; row < scriptBankRowButtons.Count; row++)
            {
                if (row >= scriptBankActiveRowCount)
                {
                    scriptBankRowRoots[row].gameObject.SetActive(false);
                    continue;
                }

                var absoluteIndex = scriptBankPage * pageSize + row;
                var button = scriptBankRowButtons[row];
                var label = scriptBankRowLabels[row];
                var metaLabel = scriptBankRowMetaLabels[row];
                button.onClick.RemoveAllListeners();
                if (absoluteIndex >= count)
                {
                    button.interactable = false;
                    label.text = string.Empty;
                    metaLabel.text = string.Empty;
                    scriptBankRowRoots[row].gameObject.SetActive(false);
                    continue;
                }

                var item = displayRows[absoluteIndex];
                scriptBankRowRoots[row].gameObject.SetActive(true);
                button.interactable = true;
                label.text = item.Label;
                metaLabel.text = item.Meta;
                var click = item.OnClick;
                if (click != null) button.onClick.AddListener(() => click());
            }
        }

        private void LayoutScriptBankSelectScreen()
        {
            if (scriptBankSelectRoot == null || scriptBankBackControl == null)
            {
                return;
            }

            var rootRect = (RectTransform)scriptBankSelectRoot.transform;
            var measuredHeight = rootRect.rect.height;
            var height = measuredHeight;
            if (height < 1f)
            {
                height = Screen.width > 0
                    ? 240f * Screen.height / Screen.width
                    : 426f;
            }
            height = Mathf.Max(320f, height);
            scriptBankLayoutHeight = measuredHeight;
            var halfHeight = height * 0.5f;
            var topSafeInset = ScriptBankTopSafeInset();
            PositionScriptBankTitleBar(
                scriptBankSelectTitleBar,
                scriptBankSelectFallbackTitleBar,
                topSafeInset);

            var cardTop = Mathf.Min(halfHeight - 6f, halfHeight + topSafeInset - 33f);
            var cardBottom = -halfHeight + 36f;
            var cardHeight = Mathf.Max(180f, cardTop - cardBottom);
            if (scriptBankSelectWindow != null)
            {
                SetRect(
                    scriptBankSelectWindow.rectTransform,
                    new Vector2(0f, (cardTop + cardBottom) * 0.5f),
                    new Vector2(228f, cardHeight));
            }

            var searchY = cardTop - 19f;
            SetRect(
                scriptBankSearchControl,
                new Vector2(-29f, searchY),
                new Vector2(154f, 22f));
            SetRect(
                scriptBankStatusControl,
                new Vector2(79f, searchY),
                new Vector2(56f, 20f));

            const float filterGap = 3f;
            var filterWidth = (212f - filterGap * 4f) / 5f;
            var filterY = cardTop - 44f;
            for (var index = 0; index < scriptBankFilterControls.Count; index++)
            {
                var x = -106f + filterWidth * 0.5f +
                    index * (filterWidth + filterGap);
                SetRect(
                    scriptBankFilterControls[index],
                    new Vector2(x, filterY),
                    new Vector2(filterWidth, 21f));
            }

            if (scriptBankSelectDivider != null)
            {
                SetRect(
                    scriptBankSelectDivider,
                    new Vector2(0f, cardTop - 58f),
                    new Vector2(212f, 1f));
            }

            var paginationY = cardBottom + 18f;
            SetRect(
                scriptBankPreviousPageControl,
                new Vector2(-85f, paginationY),
                new Vector2(42f, 22f));
            SetRect(
                scriptBankPageControl,
                new Vector2(-42f, paginationY),
                new Vector2(40f, 20f));
            SetRect(
                scriptBankNextPageControl,
                new Vector2(1f, paginationY),
                new Vector2(42f, 22f));
            if (scriptBankPaginationDivider != null)
            {
                SetRect(
                    scriptBankPaginationDivider,
                    new Vector2(26f, paginationY),
                    new Vector2(1f, 14f));
            }
            SetRect(
                scriptBankJumpLabelControl,
                new Vector2(38f, paginationY),
                new Vector2(18f, 20f));
            SetRect(
                scriptBankJumpInputControl,
                new Vector2(62f, paginationY),
                new Vector2(26f, 20f));
            SetRect(
                scriptBankJumpButtonControl,
                new Vector2(92f, paginationY),
                new Vector2(28f, 22f));

            var listTop = cardTop - 62f;
            var listBottom = cardBottom + 33f;
            var listHeight = Mathf.Max(
                ScriptBankMinimumRowHeight,
                listTop - listBottom);
            scriptBankActiveRowCount = Mathf.Clamp(
                Mathf.FloorToInt(
                    (listHeight + ScriptBankRowGap) /
                    (ScriptBankMinimumRowHeight + ScriptBankRowGap)),
                1,
                ScriptBankMaxRows);
            var rowHeight =
                (listHeight - ScriptBankRowGap * (scriptBankActiveRowCount - 1)) /
                scriptBankActiveRowCount;
            for (var row = 0; row < scriptBankRowRoots.Count; row++)
            {
                SetRect(
                    scriptBankRowRoots[row],
                    new Vector2(
                        0f,
                        listTop - rowHeight * 0.5f -
                            row * (rowHeight + ScriptBankRowGap)),
                    new Vector2(212f, rowHeight));
            }
            SetRect(
                (RectTransform)scriptBankEmptyText.transform,
                new Vector2(0f, (listTop + listBottom) * 0.5f),
                new Vector2(204f, 24f));
        }

        private IReadOnlyList<LovePlusScenarioPlayerCatalogEntry> FilterScriptBankEntries()
        {
            var entries = scriptBankEntries ??
                Array.Empty<LovePlusScenarioPlayerCatalogEntry>();
            var query = scriptBankSearchQuery?.Trim() ?? string.Empty;
            return entries
                .Where(entry =>
                    entry != null &&
                    (scriptBankPrefixFilter == '\0' ||
                        (!string.IsNullOrEmpty(entry.script) &&
                            char.ToLowerInvariant(entry.script[0]) ==
                            scriptBankPrefixFilter)) &&
                    (query.Length == 0 ||
                        (entry.script?.IndexOf(
                            query,
                            StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                        ($"{entry.script}.sbin2").IndexOf(
                            query,
                            StringComparison.OrdinalIgnoreCase) >= 0))
                .ToArray();
        }

        private void OnScriptBankSearchChanged(string value)
        {
            scriptBankSearchQuery = value ?? string.Empty;
            scriptBankExpandedFastEntryId = null;
            scriptBankPage = 0;
            RefreshScriptBankList();
        }

        private void SetScriptBankPrefixFilter(char prefix)
        {
            scriptBankPrefixFilter = char.ToLowerInvariant(prefix);
            scriptBankExpandedFastEntryId = null;
            scriptBankPage = 0;
            RefreshScriptBankList();
        }

        private void RefreshScriptBankFilterAppearance()
        {
            for (var index = 0; index < scriptBankFilterValues.Count; index++)
            {
                var selected = scriptBankFilterValues[index] == scriptBankPrefixFilter;
                if (index < scriptBankFilterButtons.Count && scriptBankFilterButtons[index] != null)
                {
                    scriptBankFilterButtons[index].Selected = selected;
                }
            }
        }

        private void JumpToScriptBankPage()
        {
            var filteredCount = BuildScriptBankDisplayRows(out _).Count;
            var maxPage = filteredCount == 0
                ? 0
                : Mathf.Max(
                    0,
                    (filteredCount - 1) / Mathf.Max(1, scriptBankActiveRowCount));
            if (scriptBankPageJumpInput != null &&
                int.TryParse(scriptBankPageJumpInput.text, out var requestedPage))
            {
                scriptBankPage = Mathf.Clamp(requestedPage - 1, 0, maxPage);
            }
            RefreshScriptBankList();
        }

        private void ChangeScriptBankPage(int delta)
        {
            if (!EnsureScriptBankCatalogLoaded())
            {
                RefreshScriptBankList();
                return;
            }
            var filteredCount = BuildScriptBankDisplayRows(out _).Count;
            var maxPage = filteredCount == 0
                ? 0
                : Mathf.Max(
                    0,
                    (filteredCount - 1) / Mathf.Max(1, scriptBankActiveRowCount));
            scriptBankPage = Mathf.Clamp(scriptBankPage + delta, 0, maxPage);
            RefreshScriptBankList();
        }

        private void SelectScriptBankEntry(LovePlusScenarioPlayerCatalogEntry entry)
        {
            selectedScriptBankEntry = entry ?? throw new ArgumentNullException(nameof(entry));
            selectedScriptBankLoaded = null;
            scriptBankObjectIndex = entry.defaultObjectIndex;
            scriptBankEntrySelector = entry.defaultEntrySelector;
            scriptBankDirectFromSelect = false;
            scriptBankExpandedObjectIndex = -1;
            scriptBankObjectSearchQuery = string.Empty;
            if (scriptBankObjectSearchInput != null)
            {
                scriptBankObjectSearchInput.SetTextWithoutNotify(string.Empty);
            }
            scriptBankResetObjectScroll = true;
            if (TryLoadScriptBankSelection())
            {
                ShowScriptBankDetail();
            }
        }

        private void ShowScriptBankDetail()
        {
            StopOriginalScenario();
            if (selectedScriptBankEntry == null)
            {
                ShowScriptBankSelect();
                return;
            }
            if (selectedScriptBankLoaded == null && !TryLoadScriptBankSelection())
            {
                ShowScriptBankSelect();
                return;
            }

            ResetPortableScreenBoundary("show-script-bank-detail");
            CreateScriptBankDetailScreen();
            SetStoryModePanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(true);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            summaryRoot.SetActive(false);
            EnsureScriptBankTitleBar(
                ref scriptBankDetailTitleBar,
                ref scriptBankDetailFallbackTitleBar,
                scriptBankDetailRoot.transform,
                "Script Bank Detail Title Bar",
                "Object 列表");
            RefreshScriptBankDetail();
            RefreshScenarioDebugPanel();
        }

        private void ShowNewGameWelcome()
        {
            CreateSaveSelectScreen();
            CreateNewGameScreen();
            StopOriginalScenario();
            SetPrimaryPanelsInactiveCore(true, preserveTitlePresentation: true);
            EnsureTitleStoryBackground();
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            saveSelectForegroundRoot.SetActive(false);
            saveSelectRoot.SetActive(true);
            newGameWelcomeRoot.transform.SetAsLastSibling();
            newGameWelcomeRoot.SetActive(true);
            RefreshScenarioDebugPanel();
            Debug.Log("LOVEPLUS_NEW_GAME_WELCOME_OPENED");
        }

        private void ShowNewGameSetup()
        {
            CreateSaveSelectScreen();
            CreateNewGameScreen();
            StopOriginalScenario();
            SetPrimaryPanelsInactiveCore(true, preserveTitlePresentation: true);
            EnsureTitleStoryBackground();
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            saveSelectForegroundRoot.SetActive(false);
            saveSelectRoot.SetActive(true);
            newGameRoot.SetActive(true);
            familyNameInput.text = string.Empty;
            givenNameInput.text = string.Empty;
            familyReadingInput.text = string.Empty;
            givenReadingInput.text = string.Empty;
            selectedFamilyReadingCode = -1;
            selectedGivenReadingCode = -1;
            handleNameInput.text = string.Empty;
            selectedBirthMonth = 0;
            selectedBirthDay = 0;
            selectedBloodType = LovePlusBloodType.Unknown;
            selectedBirthplace = string.Empty;
            RefreshProfileChoiceValues();
            CloseProfilePicker();
            SetProfileEntryStep(ProfileEntryStep.FamilyName);
            newGameErrorText.text = string.Empty;
            RefreshScenarioDebugPanel();
        }

        private void ShowOverwriteConfirmation()
        {
            CreateOverwriteConfirmScreen();
            StopOriginalScenario();
            SetPrimaryPanelsInactiveCore(true, preserveTitlePresentation: true);
            EnsureTitleStoryBackground();
            fullBleedBackdrop.SetActive(false);
            characterRoot.SetActive(false);
            overwriteConfirmRoot.SetActive(true);
            RefreshScenarioDebugPanel();
        }

        private void SelectStoryScheduleCandidate(int slotIndex)
        {
            var schedule = persistentSession.StoryMode.CurrentDaySchedule;
            if (persistentSession.StoryMode.Phase != LovePlusStoryModePhase.Planning ||
                schedule == null)
            {
                return;
            }
            var slot = schedule.Slots[slotIndex];
            var next = slot.CommittedIndex < 0
                ? 0
                : (slot.CommittedIndex + 1) % slot.Candidates.Count;
            PlayUiSoundEffect(0x0100031au);
            storyModeSession.CommitCandidate(slotIndex, next);
            RefreshStoryScheduleUi(slotIndex, 1);
        }

        private void ChangeStoryScheduleCandidate(int slotIndex, int delta)
        {
            var schedule = persistentSession.StoryMode.CurrentDaySchedule;
            if (persistentSession.StoryMode.Phase != LovePlusStoryModePhase.Planning ||
                schedule == null)
            {
                return;
            }
            var slot = schedule.Slots[slotIndex];
            var displayedIndex = slot.CommittedIndex >= 0 ? slot.CommittedIndex : 0;
            var next = (displayedIndex + delta) % slot.Candidates.Count;
            if (next < 0)
            {
                next += slot.Candidates.Count;
            }
            if (slot.Candidates.Count <= 1) return;
            PlayUiSoundEffect(0x01000328u);
            storyModeSession.CommitCandidate(slotIndex, next);
            RefreshStoryScheduleUi(slotIndex);
            storySlotCarousels[slotIndex].Play(delta, next != displayedIndex ? PlayScheduleFlip : (Action)null);
        }

        private void ConfirmStorySchedule()
        {
            StartFriendScheduleTransition(() =>
            {
                storyModeSession.ConfirmSchedule();
                ExecuteNextStorySlotImmediate();
            });
        }

        private void ExecuteNextStorySlot()
        {
            if (friendScheduleTransitionActive) ExecuteNextStorySlotImmediate();
            else StartFriendScheduleTransition(ExecuteNextStorySlotImmediate);
        }

        private bool IsScreenFullyCovered() =>
            screenPresentation != null && screenPresentation.OverlayAlpha >= 0.99f;

        private LovePlusScreenTransition.TransitionColor ResolveSeamlessScreenTransitionColor()
        {
            if (screenPresentation != null)
            {
                var c = screenPresentation.FadeColor;
                if (c.r > 0.5f && c.g > 0.5f && c.b > 0.5f)
                    return LovePlusScreenTransition.TransitionColor.White;
            }
            return LovePlusScreenTransition.TransitionColor.Black;
        }

        private void StartFriendScheduleTransition(
            Action change,
            LovePlusScreenTransition.TransitionColor color = LovePlusScreenTransition.TransitionColor.White,
            bool immediateTakeover = false)
        {
            var transition = LovePlusScreenTransition.ForCanvas(canvas);
            if (!friendScheduleTransitionActive && !transition.IsRunning)
                StartCoroutine(RunFriendScheduleTransition(transition, change, color, immediateTakeover));
        }

        private IEnumerator RunFriendScheduleTransition(
            LovePlusScreenTransition transition,
            Action change,
            LovePlusScreenTransition.TransitionColor color = LovePlusScreenTransition.TransitionColor.White,
            bool immediateTakeover = false)
        {
            var coverSeconds = immediateTakeover && IsScreenFullyCovered() ? 0f : .18f;
            transition.Cover(coverSeconds, color);
            friendScheduleTransitionActive = true;
            var cover = transition.Surface;
            var pausedDialogue = false;
            try
            {
                while (ReferenceEquals(transition.Surface, cover) && !transition.IsCovered) yield return null;
                if (!ReferenceEquals(transition.Surface, cover)) yield break;
                var previousBackground = backgroundPresentation.Current;
                pausedDialogue = !dialoguePresenter.IsScenarioPaused;
                if (pausedDialogue) dialoguePresenter.SetScenarioPaused(true);
                ApplyFriendSchedulePresentation(change);

                var openingDeadline = Time.realtimeSinceStartupAsDouble + 2;
                while (ReferenceEquals(transition.Surface, cover) && (startupSequence.IsLoading || backgroundPresentation.IsLoading ||
                    scenarioSessionActive && Time.realtimeSinceStartupAsDouble < openingDeadline &&
                    !IsScenarioOpeningReady(previousBackground)))
                    yield return null;
                if (!ReferenceEquals(transition.Surface, cover)) yield break;

                transition.Finish(.24f);
                while (ReferenceEquals(transition.Surface, cover)) yield return null;
                if (pausedDialogue)
                {
                    pausedDialogue = false;
                    dialoguePresenter.SetScenarioPaused(false);
                }
                var result = friendScheduleActionPreview;
                friendScheduleActionPreview = null;
                if (result == null || !normalResultRoot.activeInHierarchy) yield break;

                // The action is visible between the two covers. Only the SD
                // summary owns settlement and its presentation clock.
                yield return new WaitForSecondsRealtime(.35f);
                if (!normalResultRoot.activeInHierarchy || transition.IsRunning) yield break;
                transition.Cover(.24f);
                cover = transition.Surface;
                while (ReferenceEquals(transition.Surface, cover) && !transition.IsCovered) yield return null;
                if (!ReferenceEquals(transition.Surface, cover) || !normalResultRoot.activeInHierarchy) yield break;
                ApplyFriendSchedulePresentation(() => PresentNormalActionResult(result));
                while (ReferenceEquals(transition.Surface, cover) && normalResultRoot.activeInHierarchy &&
                    (startupSequence.IsLoading || !normalResultPresenter.IsReadyToReveal))
                    yield return null;
                if (!ReferenceEquals(transition.Surface, cover)) yield break;
                transition.Finish(.24f);
                while (ReferenceEquals(transition.Surface, cover)) yield return null;
            }
            finally
            {
                if (ReferenceEquals(transition.Surface, cover)) transition.Cancel();
                if (pausedDialogue) dialoguePresenter.SetScenarioPaused(false);
                friendScheduleActionPreview = null;
                friendScheduleTransitionActive = false;
            }
        }

        private void ApplyFriendSchedulePresentation(Action change)
        {
            try { change(); }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                ShowStoryModeFailure("日程未能继续，请重试。");
            }
        }

        private void ExecuteNextStorySlotImmediate()
        {
            var execution = storyModeSession.ExecuteNextSlot();
            if (execution.IsStoryEvent)
            {
                StartScheduledStoryEvent(execution.EventState);
                return;
            }
            if (execution.IsSilentSpecial)
            {
                ContinueAfterAcknowledgedNormalAction();
                return;
            }
            OpenNormalActionScreen(execution.NormalResult);
            PrepareFriendScheduleResultModel();
            friendScheduleActionPreview = execution.NormalResult;
            normalResultPresenter.ShowActionPreview();
        }

        private void ContinueAfterNormalActionResult()
        {
            if (loverScheduleResultContinue != null)
            {
                if (LoverScheduleTransitionActive || !normalResultPresenter.PresentationComplete) return;
                var next = loverScheduleResultContinue;
                loverScheduleResultContinue = null;
                next();
                return;
            }
            var result = persistentSession.StoryMode.LastNormalResult;
            if (result == null || result.NeedsSettlement || friendScheduleTransitionActive) return;
            StartFriendScheduleTransition(AcknowledgeNormalActionResult);
        }

        private void AcknowledgeNormalActionResult()
        {
            // Friend Estimate 4e3d04: phase 7 closes the result UI, phase 9
            // (4e29d0) returns to process 5c. It does not inject a grade-picked
            // t142/k142/a142 script. Actual story queries ran before Estimate.
            var followup = storyModeSession.AcknowledgeNormalResult();
            if (followup != null)
            {
                StartScheduledStoryEvent(followup);
                return;
            }
            ContinueAfterAcknowledgedNormalAction();
        }

        private void ContinueAfterAcknowledgedNormalAction()
        {
            if (persistentSession.StoryMode.Phase == LovePlusStoryModePhase.DayComplete)
            {
                ShowRoom();
                return;
            }
            ExecuteNextStorySlot();
        }

        private void FinishPostActionReaction(bool succeeded)
        {
            if (succeeded)
            {
                persistentSession.CompleteEvent(recordCompletion: false);
            }
            else
            {
                persistentSession.AbortEvent();
            }
            // Legacy in-flight compatibility only. New Estimate completion no
            // longer starts PostActionReaction; 4e29d0 goes directly to 5c.
            var followup = storyModeSession.AcknowledgeNormalResult();
            Debug.Log(
                $"LOVEPLUS_STORY_RESULT_REACTION_COMPLETE: succeeded={succeeded}");
            if (followup != null)
            {
                StartScheduledStoryEvent(followup);
                return;
            }
            ContinueAfterAcknowledgedNormalAction();
        }

        private void ShowNormalActionResult(LovePlusNormalActionResult result)
        {
            void OpenResult()
            {
                OpenNormalActionScreen(result);
                PresentNormalActionResult(result);
            }
            if (friendScheduleTransitionActive) OpenResult();
            else StartFriendScheduleTransition(OpenResult);
        }

        private void OpenNormalActionScreen(LovePlusNormalActionResult result, DateTime? loverClock = null)
        {
            CreateNormalResultScreen();
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }
            SetPrimaryPanelsInactive();
            // Result layout intentionally leaves the lower 3DS screen
            // translucent so the action's current rendered location remains
            // visible behind the SD character and effects.
            fullBleedBackdrop.SetActive(false);
            if (loverClock.HasValue) ConfigureScheduleResultBackground(result.ActionId, loverClock);
            else ConfigureNormalActionResultBackground(result.ActionId);
            characterRoot.SetActive(false);
            normalResultRoot.SetActive(true);
        }

        private int FriendScheduleResultHeroine() => LovePlusNormalActionResultPresenter.SelectFriendHeroine(
            persistentSession.Progression, persistentSession.ScenarioState);

        private void PrepareFriendScheduleResultModel()
        {
            CreateNormalResultScreen();
            normalResultPresenter.PrepareSdModel(
                FriendScheduleResultHeroine(), persistentSession.Progression.Calendar.OriginalDate.Month);
        }

        private void PresentNormalActionResult(LovePlusNormalActionResult result)
        {
            CreateNormalResultScreen();
            normalResultPresenter.SetDebugValuesVisible(scenarioDebugPanelVisible);
            normalResultPresenter.Present(
                result,
                audioPresentation,
                FriendScheduleResultHeroine(),
                persistentSession.Progression.Calendar.OriginalDate.Month,
                SettleNormalActionResult,
                () => !friendScheduleTransitionActive ||
                    LovePlusScreenTransition.ForCanvas(canvas).Opacity < 1f);
            RefreshScenarioDebugPanel();
        }

        private LovePlusNormalActionResult SettleNormalActionResult()
        {
            var result = storyModeSession.SettleNormalResult();
            RefreshScenarioDebugPanel();
            return result;
        }

        private void ConfigureNormalActionResultBackground(string actionId) =>
            ConfigureScheduleResultBackground(actionId, null);

        private void ConfigureScheduleResultBackground(string actionId, DateTime? loverClock)
        {
            if (backgroundPresentation == null)
            {
                return;
            }
            ConfigureScenarioBackgroundOwner(
                persistentSession.Progression.OpeningProfile, useFriendScheduleClock: !loverClock.HasValue,
                presentationClock: loverClock);
            backgroundPresentation.SetBackgroundVisible(true);
            var selector =
                LovePlusNormalActionResultPresenter.BackgroundSelectorForAction(actionId);
            if (selector < 0 || selector == 668)
            {
                Debug.LogWarning(
                    "LOVEPLUS_STORY_RESULT_BACKGROUND_UNRESOLVED: " +
                    $"action={actionId}, selector={selector}");
                return;
            }
            backgroundPresentation.SetBackground(checked((uint)selector), 0u);
            Debug.Log(
                "LOVEPLUS_STORY_RESULT_BACKGROUND: " +
                $"action={actionId}, selector={selector}, " +
                $"background={backgroundPresentation.Current?.Resource?.background_id}");
        }

        private void RefreshStoryScheduleUi(int animatedSlot = -1, int selectionDelta = 0)
        {
            if (storySlotButtons[0] == null)
            {
                return;
            }
            var story = persistentSession.StoryMode;
            var schedule = story.CurrentDaySchedule;
            var planning = story.Phase == LovePlusStoryModePhase.Planning && schedule != null;
            for (var index = 0; index < storySlotButtons.Length; index++)
            {
                var button = storySlotButtons[index];
                if (schedule == null)
                {
                    button.interactable = false;
                    storySlotPreviousArrows[index].Interactable = false;
                    storySlotNextArrows[index].Interactable = false;
                    storySlotFarPreviousIcons[index].HideEventMarker();
                    storySlotPreviousIconPlayers[index].HideEventMarker();
                    storySlotIconPlayers[index].HideEventMarker();
                    storySlotNextIconPlayers[index].HideEventMarker();
                    storySlotFarNextIcons[index].HideEventMarker();
                    continue;
                }
                var slot = schedule.Slots[index];
                var count = slot.Candidates.Count;
                var candidateIndex = slot.CommittedIndex >= 0 ? slot.CommittedIndex : 0;
                // The centred default is already a selection, not an empty
                // slot. Keep confirmation in sync with what the carousel shows,
                // including older planning saves that have untouched slots.
                if (planning && slot.CommittedIndex < 0)
                {
                    storyModeSession.CommitCandidate(index, candidateIndex);
                }
                button.interactable = planning;
                storySlotPreviousArrows[index].Interactable = planning && count > 1;
                storySlotNextArrows[index].Interactable = planning && count > 1;
                // The original carousel starts its default icon animation as
                // soon as the page opens; no manual switch is required.
                var visualIndices = LovePlusScheduleCarousel.ResolveCandidateIndices(
                    count, candidateIndex);
                var visualPlayers = new[]
                {
                    storySlotFarPreviousIcons[index],
                    storySlotPreviousIconPlayers[index],
                    storySlotIconPlayers[index],
                    storySlotNextIconPlayers[index],
                    storySlotFarNextIcons[index]
                };
                for (var visualSlot = 0;
                     visualSlot < LovePlusScheduleCarousel.VisualSlotCount;
                     visualSlot++)
                {
                    if (visualIndices[visualSlot] >= 0)
                    {
                        visualPlayers[visualSlot].Show(
                            slot.Candidates[visualIndices[visualSlot]],
                            visualSlot == 2);
                    }
                }
                storySlotCarousels[index].SetVisibleSlots(visualIndices, preserveTransition: index != animatedSlot);
                if (index == animatedSlot)
                {
                    storySlotCarousels[index].Play(selectionDelta);
                }
            }
            var complete = schedule != null && schedule.Slots.All(value =>
                value.CommittedIndex >= 0);
            storyScheduleConfirmButton.interactable = planning && complete;
            RefreshStoryAbilityMeters(schedule);
        }

        private void RefreshStoryAbilityMeters(LovePlusDaySchedule schedule)
        {
            if (friendScheduleAbilities == null)
            {
                return;
            }
            var current = new LovePlusPlayerAbilityState(persistentSession.ScenarioState).Snapshot();
            friendScheduleAbilities.Show(current, EstimateDisplayedStoryAbilityDeltas(schedule));
        }

        private int[] EstimateDisplayedStoryAbilityDeltas(LovePlusDaySchedule schedule)
        {
            var result = new int[LovePlusPlayerAbilityState.AbilityCount];
            if (schedule == null)
            {
                return result;
            }
            // Native 0x6d20bc copies ability records before predicting each
            // slot. Growth flags, decay bands and clamping apply sequentially;
            // the preview does not settle actions or consume the live RNG.
            var liveState = persistentSession.ScenarioState;
            var initial = new LovePlusPlayerAbilityState(liveState).Snapshot();
            var previewState = new ScenarioGameState();
            var previewAbilities = new LovePlusPlayerAbilityState(previewState);
            for (var index = 0; index < result.Length; index++)
            {
                previewAbilities.Set(index, initial[index]);
                for (var flag = 0; flag < 2; flag++)
                {
                    var key = LovePlusOriginalAbilityEffectResolver.AbilityGrowthFlagStateKey(index, flag);
                    previewState.WriteNativeValue(key, liveState.ReadNativeValue(key));
                }
            }
            foreach (var slot in schedule.Slots)
            {
                var candidate = slot.CommittedCandidate ?? slot.Candidates[0];
                if (candidate.EventState.IsEvent ||
                    (candidate.Source == LovePlusScheduleCandidateSource.ForcedSpecial &&
                     candidate.Action.Category == LovePlusFriendModeNativeContract.DateOwnerAdvanceCategory))
                {
                    continue;
                }
                // Grade 2 stores the neutral base row. The original preview
                // applies this directly, without Estimate's grade/modifiers.
                var profile = persistentSession.StoryMode.Profile;
                var deltas = candidate.Action.Category == LovePlusCategory02ActionResolver.Category
                    ? LovePlusFriendOutingAbility.EffectsForIndex(LovePlusFriendOutingAbility.EffectIndex(
                        schedule.GameDay, profile.BirthMonth, profile.BirthDay, slot.Slot))
                    : storyModeContent.RequireNormalAction(candidate.Action).AbilityDeltasForGrade(2);
                for (var index = 0; index < result.Length; index++)
                {
                    LovePlusOriginalAbilityEffectResolver.ApplyEffect(
                        previewAbilities, previewState, index, deltas[index]);
                }
            }
            for (var index = 0; index < result.Length; index++)
            {
                result[index] = previewAbilities.Get(index) - initial[index];
            }
            return result;
        }

        private static string FormatAbilityValue(int value)
        {
            var absolute = Math.Abs((long)value);
            return absolute >= 1000
                ? $"{value / 1000f:0.#}K"
                : value.ToString();
        }

        private static string StoryActionDisplayName(string actionId, string fallback)
        {
            if (actionId != null && actionId.StartsWith("original-", StringComparison.Ordinal) &&
                actionId.Length >= 11 &&
                byte.TryParse(
                    actionId.Substring(9, 2),
                    System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var category))
            {
                return LovePlusOriginalActionDisplayCatalog.ForCategory(category);
            }
            return fallback;
        }

        private void StartScheduledStoryEvent(LovePlusEventState eventState)
        {
            //4b99b4 captures Home clock+64 once, before any resource wait.
            var homeEntryClock = persistentSession.Progression.LoverMode.IsActive ? LoverLocalNow : (DateTime?)null;
            scheduledHomeScriptClock = storyModeSession.IsExecutingLoverHomeInterrupt || storyModeSession.IsExecutingLoverHomeSecondary ? homeEntryClock : null;
            scheduledRecordObservedClock = null;
            if (persistentSession.Progression.LoverMode.IsActive)
            {
                //Capture before resource waits:4b99b4 uses the actual Home clock;
                //controller3 then overlays the event clock for classified events.
                scheduledActionGrade = ObserveLoverHomeActionContext(homeEntryClock.Value);
                if (eventState.Type == 3 && LovePlusLoverDiaryDay.DiaryGroup(eventState.Subtype) != 0)
                {
                    if (storyModeSession.LoverActionTime.HasValue)
                        ObserveLoverHomeActionContext(storyModeSession.LoverActionTime.Value);
                    else { loverHomeActionGrade.Invalidate(); loverHomeActionMap.Invalidate(); }
                }
                //Controller7 overlays a selected historical summary. This host
                //does not yet provide its actual grade row; never retain a
                //known byte from a different process at the nighttime slot4.
                if (eventState.Type == 7)
                {
                    //The original +10c selects current/historical day paths.
                    //This entry has not restored that source; either field may
                    //be overwritten, so do not infer a retained known map.
                    loverHomeActionGrade.Invalidate(); loverHomeActionMap.Invalidate();
                }
                scheduledActionGrade = loverHomeActionGrade.Value;
                scheduledActionMap = loverHomeActionMap.Value;
            }
            //4b6658 captures the public history before its task preparation.
            //The player restart checkpoint must not roll that common root back.
            BeginLoverYouthCapture(eventState);
            if (storyModeSession.IsExecutingLoverAction)
            {
                persistentSession.BeginLoverActionCheckpoint();
                if (storyModeSession.LoverActionTime is DateTime actionClock && CurrentRtmEstimate() != null)
                    normalResultPresenter.PrepareSdModel(persistentSession.Progression.LoverMode.GirlId, actionClock.Month);
            }
            if (storyModeSession.IsExecutingLoverHomeSecondary)
            {
                persistentSession.BeginLoverHomeSecondaryCheckpoint();
            }
            if (storyModeSession.IsExecutingLoverHomeInterrupt)
            {
                persistentSession.BeginLoverInterruptCheckpoint();
            }
            if (storyModeSession.IsExecutingLoverSleepEvent)
            {
                persistentSession.BeginLoverSleepCheckpoint();
            }
            if (TryStartNaturalDream(eventState)) return;
            if (persistentSession.Progression.LoverMode.Availability ==
                LovePlusLoverStateAvailability.NotStarted)
            {
                persistentSession.BeginScheduledEventCheckpoint();
            }
            //3aa030/3a80e0 use a separate live Home observation, not the
            //Type3 event clock or the previous saved RTM observation.
            scheduledRecordObservedClock = homeEntryClock.HasValue ? LoverLocalNow : (DateTime?)null;
            if (synchronousLoading) { StartScheduledStoryEventImmediate(eventState); return; }
            StartCoroutine(RunLoadingTransition(PrepareScheduledStoryEvent(eventState)));
        }

        private IEnumerator PrepareScheduledStoryEvent(LovePlusEventState eventState)
        {
            var youthCapture = loverYouthCapture;
            if (storyModeRoutes.TryResolve(eventState.Token, out var route) &&
                LovePlusScheduledScenarioRoutePolicy.ShouldUsePackagedRoute(route, eventState))
            {
                StartScheduledStoryEventImmediate(eventState);
                yield break;
            }
            BeginScriptBankPreparation();
            while (!scriptBankPreparation.IsCompleted) yield return null;
            if (!IsCurrentYouthPreparation(youthCapture)) yield break;
            if (!EnsureScriptBankCatalogLoaded())
            {
                AbortScheduledScriptAtBoundary("Scheduled script catalog is unavailable.");
                ShowStoryModeFailure("剧情资源尚未就绪，请检查资源包。");
                yield break;
            }
            var token = eventState.Token;
            var task = Task.Run(() =>
            {
                var loaded = LovePlusScenarioPlayerLoader.LoadRoute(scriptBankScan, scriptBankCatalog, token);
                LovePlusScenarioPlayerLoader.PrepareStaticDependencies(loaded, scriptBankScan, scriptBankCatalog,
                    (int)(token & 0xffffu));
                return loaded;
            });
            while (!task.IsCompleted) yield return null;
            if (!IsCurrentYouthPreparation(youthCapture)) yield break;
            try
            {
                var loaded = task.GetAwaiter().GetResult();
                if (!TryStartScriptBankScheduledEvent(eventState, loaded))
                    throw new InvalidOperationException("Prepared scheduled route could not start.");
            }
            catch (Exception exception)
            {
                AbortScheduledScriptAtBoundary(exception.Message);
                ShowStoryModeFailure("这个剧情事件还没有可执行的脚本路由。");
            }
        }

        private void StartScheduledStoryEventImmediate(LovePlusEventState eventState)
        {
            try
            {
                if (storyModeRoutes.TryResolve(eventState.Token, out var route) &&
                    LovePlusScheduledScenarioRoutePolicy.ShouldUsePackagedRoute(
                        route, eventState))
                {
                    route.ValidateEventState(eventState);
                    var scene = storyFlow.RequireScenarioRoute(
                        route.SceneId, route.ObjectIndex, route.ScenarioIrFile);
                    Debug.Log(
                        "LOVEPLUS_STORY_MODE_ROUTE_RESOLVED: " +
                        $"token=0x{eventState.Token:x16}, event={route.StableEventId}, " +
                        $"scene={route.SceneId}, object={route.ObjectIndex}, " +
                        $"entry={route.EntrySelector}");
                    StartScene(
                        scene,
                        DemoPlayMode.ScheduledEvent,
                        route.EntrySelector,
                        route.StableEventId);
                    return;
                }
                if (TryStartScriptBankScheduledEvent(eventState))
                {
                    return;
                }
                throw new KeyNotFoundException(
                    $"No scheduled scenario route exists for token 0x{eventState.Token:x16}.");
            }
            catch (Exception exception) when (
                exception is KeyNotFoundException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                AbortScheduledScriptAtBoundary(exception.Message);
                ShowStoryModeFailure("这个剧情事件还没有可执行的脚本路由。");
            }
        }

        private bool TryStartScriptBankScheduledEvent(LovePlusEventState eventState,
            LovePlusLoadedScenario prepared = null)
        {
            if (eventState == null || !eventState.IsEvent ||
                !EnsureScriptBankCatalogLoaded())
            {
                return false;
            }
            try
            {
                var loaded = prepared ?? LovePlusScenarioPlayerLoader.LoadRoute(
                    scriptBankScan, scriptBankCatalog, eventState.Token);
                var entrySelector = checked((int)(eventState.Token & 0xffffu));
                var scene = new LovePlusDemoSceneDefinition(
                    $"script-route-{eventState.Token:x16}",
                    eventState.StableEventId,
                    loaded.Entry.sceneId,
                    loaded.ScenarioObject.index,
                    $"{loaded.Entry.script}.scenario.json.gz",
                    $"日程剧情　{loaded.Entry.script}/object{loaded.ScenarioObject.index}",
                    $"{loaded.Entry.script} 剧情事件",
                    presentsChoice: loaded.ScenarioObject.blocks
                        .Where(value => value != null)
                        .SelectMany(value => value.operations ?? Array.Empty<ScenarioOperation>())
                        .Any(value => value?.op == "dispatch_id_group"),
                    // The original event host begins behind a black fade. Native
                    // command 33 (on) owns the first character reveal. Starting
                    // dynamic routes visible leaks the previous/base model into
                    // narrator-only entries such as p011/object9.
                    startsWithCharacter:
                        LovePlusScheduledScenarioPresentationPolicy
                            .InitialCharacterVisible(loaded.ScenarioObject),
                    includedInStoryRoute: false,
                    visibleInSceneSelect: false,
                    openingCharacter: eventState.HeroineIndex);
                Debug.Log(
                    "LOVEPLUS_STORY_MODE_SCRIPT_BANK_ROUTE_RESOLVED: " +
                    $"token=0x{eventState.Token:x16}, event={eventState.StableEventId}, " +
                    $"entry={loaded.Entry.id}, object={loaded.ScenarioObject.index}, " +
                    $"selector={entrySelector}");
                StartScene(
                    scene,
                    DemoPlayMode.ScheduledEvent,
                    entrySelector,
                    eventState.StableEventId,
                    loaded);
                return true;
            }
            catch (Exception exception) when (
                exception is KeyNotFoundException ||
                exception is FormatException ||
                exception is IOException ||
                exception is ArgumentException)
            {
                Debug.LogWarning(
                    "LOVEPLUS_STORY_MODE_SCRIPT_BANK_ROUTE_UNAVAILABLE: " +
                    $"token=0x{eventState.Token:x16}, error={exception.Message}");
                return false;
            }
        }

        private void SetStoryModePanelsInactive()
        {
            HideQuestRewardNotice();
            CancelTitleSettingsTransition();
            titlePasswordPage?.Hide();
            titleOptionsRoot?.SetActive(false);
            saveSelectRoot?.SetActive(false);
            newGameRoot?.SetActive(false);
            newGameWelcomeRoot?.SetActive(false);
            overwriteConfirmRoot?.SetActive(false);
            loverScheduleResultContinue = null;
            normalResultPresenter?.StopPresentation();
            normalResultRoot?.SetActive(false);
            friendMailRoot?.SetActive(false);
            friendTelephoneRoot?.SetActive(false);
            todoUi?.HideImmediately();
        }

        private void SetPrimaryPanelsInactive(bool preserveTitleBgm = false) =>
            SetPrimaryPanelsInactiveCore(preserveTitleBgm, false);

        private void SetPrimaryPanelsInactiveCore(bool preserveTitleBgm, bool preserveTitlePresentation)
        {
            CloseHomeGuide();
            CloseFriendScheduleTutorial();
            CancelTitleSettingsTransition();
            itemSpritePresenter?.SetSurfaceVisible(false);
            loverSaveDialog?.HideImmediately();
            endingSaveDialog?.HideImmediately();
            loverRoomShellRoot?.SetActive(false);
            HideLoverIncomingTelephone();
            HideLoverMail();
            HideLoverHome();
            HideLoverTownMap();
            HideLoverWeatherWeb();
            HideLoverCalendar();
            StopLoverScheduleUi();
            StopLoverTelephoneUi();
            StopLoverInventoryUi();
            eventGalleryUi?.Hide();
            dataManagementUi?.Hide();
            dokodemoDateUi?.Hide();
            meishiUi?.Hide();
            if (modelInspectionPage?.IsVisible == true)
            {
                characterPresentation?.SetPlaybackPaused(false);
            }
            modelInspectionPage?.Hide();
            modelCommandTestPage?.Hide();
            instructionDebugPage?.Hide();
            if (!preserveTitlePresentation) titlePresentation?.Hide(preserveTitleBgm);
            dailyRoot?.SetActive(false);
            sceneSelectRoot?.SetActive(false);
            scriptBankSelectRoot?.SetActive(false);
            scriptBankDetailRoot?.SetActive(false);
            dialogueRoot?.SetActive(false);
            roomRoot?.SetActive(false);
            summaryRoot?.SetActive(false);
            friendMailRoot?.SetActive(false);
            friendTelephoneRoot?.SetActive(false);
            todoUi?.HideImmediately();
            SetStoryModePanelsInactive();
        }

        private bool TryLoadScriptBankSelection()
        {
            if (selectedScriptBankEntry == null || !EnsureScriptBankCatalogLoaded())
            {
                return false;
            }
            try
            {
                var loaded = LovePlusScenarioPlayerLoader.Load(
                    scriptBankScan,
                    scriptBankCatalog,
                    selectedScriptBankEntry,
                    scriptBankObjectIndex,
                    scriptBankEntrySelector);
                selectedScriptBankLoaded = loaded;
                scriptBankObjectIndex = loaded.ScenarioObject.index;
                loaded.ScenarioObject.RequireEntryBySelector(scriptBankEntrySelector);
                return true;
            }
            catch (Exception exception)
            {
                selectedScriptBankLoaded = null;
                var detail =
                    $"{selectedScriptBankEntry.id} object{scriptBankObjectIndex}:entry{scriptBankEntrySelector}";
                if (scriptBankStatusText != null)
                {
                    scriptBankStatusText.text = "无法读取脚本段落：" + detail;
                }
                if (scriptBankDetailText != null)
                {
                    scriptBankDetailText.text = "无法读取脚本段落，请返回列表重选。";
                }
                Debug.LogError(
                    "LOVEPLUS_DEMO_SCRIPT_BANK_LOAD_FAILED: " +
                    $"{detail}\n{exception}");
                AppendDebugResource($"Script load failed {detail}: {exception.Message}", true);
                return false;
            }
        }

        private void RefreshScriptBankDetail()
        {
            if (selectedScriptBankEntry == null ||
                selectedScriptBankLoaded == null ||
                scriptBankObjectContent == null)
            {
                return;
            }

            LayoutScriptBankDetailScreen();
            var previousScrollY = scriptBankObjectContent.anchoredPosition.y;
            ClearScriptBankObjectRows();
            var allObjects = CurrentScriptBankObjects();
            var query = scriptBankObjectSearchQuery?.Trim() ?? string.Empty;
            var exactNumber = 0;
            var hasExactNumber = query.Length > 0 && int.TryParse(query, out exactNumber);
            var filteredObjects = FilterScriptBankObjects(allObjects, query, hasExactNumber, exactNumber);
            var exactMatch = hasExactNumber
                ? allObjects.FirstOrDefault(value => value.index == exactNumber)
                : null;

            scriptBankDetailText.text = $"{selectedScriptBankEntry.script}.sbin2";
            if (scriptBankObjectCountText != null)
            {
                scriptBankObjectCountText.text = query.Length == 0
                    ? $"共 {allObjects.Length} 项"
                    : $"匹配 {filteredObjects.Length} / {allObjects.Length}";
            }
            if (scriptBankObjectSearchClearButton != null)
            {
                scriptBankObjectSearchClearButton.gameObject.SetActive(query.Length > 0);
            }
            if (scriptBankObjectJumpButton != null)
            {
                var canJump = exactMatch != null && ScenarioEntries(exactMatch).Length > 0;
                scriptBankObjectJumpButton.interactable = canJump;
                scriptBankObjectJumpButton.Selected = canJump;
            }
            if (scriptBankObjectEmptyText != null)
            {
                scriptBankObjectEmptyText.text = query.Length == 0
                    ? "该文件没有 Object"
                    : $"未找到编号含 {query} 的 Object";
                scriptBankObjectEmptyText.gameObject.SetActive(filteredObjects.Length == 0);
            }

            foreach (var scenarioObject in filteredObjects)
            {
                var isExactMatch = hasExactNumber && scenarioObject.index == exactNumber;
                CreateScriptBankObjectRow(scenarioObject, isExactMatch);
                if (scenarioObject.index != scriptBankExpandedObjectIndex)
                {
                    continue;
                }
                foreach (var entryPoint in ScenarioEntries(scenarioObject))
                {
                    CreateScriptBankEntryRow(scenarioObject, entryPoint);
                }
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scriptBankObjectContent);
            if (scriptBankResetObjectScroll)
            {
                scriptBankObjectScroll.verticalNormalizedPosition = 1f;
                scriptBankResetObjectScroll = false;
                return;
            }
            var maxScroll = Mathf.Max(
                0f,
                scriptBankObjectContent.rect.height - scriptBankObjectViewport.rect.height);
            var contentPosition = scriptBankObjectContent.anchoredPosition;
            contentPosition.y = Mathf.Clamp(previousScrollY, 0f, maxScroll);
            scriptBankObjectContent.anchoredPosition = contentPosition;
        }

        private static ScenarioObjectIr[] FilterScriptBankObjects(
            ScenarioObjectIr[] allObjects,
            string query,
            bool hasExactNumber,
            int exactNumber)
        {
            if (allObjects == null || allObjects.Length == 0 || string.IsNullOrEmpty(query))
            {
                return allObjects ?? Array.Empty<ScenarioObjectIr>();
            }
            return allObjects
                .Where(value =>
                    (hasExactNumber && value.index == exactNumber) ||
                    value.index.ToString().IndexOf(query, StringComparison.Ordinal) >= 0)
                .OrderBy(value =>
                    hasExactNumber && value.index == exactNumber
                        ? 0
                        : value.index.ToString().StartsWith(query, StringComparison.Ordinal)
                            ? 1
                            : 2)
                .ThenBy(value => value.index)
                .ToArray();
        }

        private void OnScriptBankObjectSearchChanged(string value)
        {
            scriptBankObjectSearchQuery = value ?? string.Empty;
            scriptBankResetObjectScroll = true;
            RefreshScriptBankDetail();
        }

        private void JumpToScriptBankObject()
        {
            var query = scriptBankObjectSearchQuery?.Trim() ?? string.Empty;
            if (query.Length == 0 || !int.TryParse(query, out var targetIndex))
            {
                return;
            }
            var target = CurrentScriptBankObjects()
                .FirstOrDefault(value => value.index == targetIndex);
            if (target == null)
            {
                return;
            }
            var entries = ScenarioEntries(target);
            if (entries.Length == 1)
            {
                StartScriptBankObject(target, entries[0]);
                return;
            }
            if (entries.Length > 1)
            {
                scriptBankExpandedObjectIndex = target.index;
                scriptBankResetObjectScroll = true;
                RefreshScriptBankDetail();
            }
        }

        private ScenarioObjectIr[] CurrentScriptBankObjects()
        {
            return selectedScriptBankLoaded?.Document?.objects?
                .Where(value => value != null)
                .OrderBy(value => value.index)
                .ToArray() ?? Array.Empty<ScenarioObjectIr>();
        }

        private static ScenarioEntryPoint[] ScenarioEntries(ScenarioObjectIr scenarioObject)
        {
            return scenarioObject?.entry_points?
                .Where(value => value != null)
                .OrderBy(value => value.selector)
                .ToArray() ?? Array.Empty<ScenarioEntryPoint>();
        }

        private void ToggleScriptBankObject(int objectIndex)
        {
            scriptBankExpandedObjectIndex =
                scriptBankExpandedObjectIndex == objectIndex ? -1 : objectIndex;
            RefreshScriptBankDetail();
        }

        private void StartScriptBankObject(
            ScenarioObjectIr scenarioObject,
            ScenarioEntryPoint entryPoint)
        {
            if (scenarioObject == null || entryPoint == null)
            {
                return;
            }
            scriptBankObjectIndex = scenarioObject.index;
            scriptBankEntrySelector = entryPoint.selector;
            StartScriptBankReplay();
        }

        private void LayoutScriptBankDetailScreen()
        {
            if (scriptBankDetailRoot == null || scriptBankDetailBackControl == null)
            {
                return;
            }

            var rootRect = (RectTransform)scriptBankDetailRoot.transform;
            var measuredHeight = rootRect.rect.height;
            var height = measuredHeight;
            if (height < 1f)
            {
                height = Screen.width > 0
                    ? 240f * Screen.height / Screen.width
                    : 426f;
            }
            height = Mathf.Max(320f, height);
            scriptBankDetailLayoutHeight = measuredHeight;
            var halfHeight = height * 0.5f;
            var topSafeInset = ScriptBankTopSafeInset();
            PositionScriptBankTitleBar(
                scriptBankDetailTitleBar,
                scriptBankDetailFallbackTitleBar,
                topSafeInset);

            var cardTop = Mathf.Min(halfHeight - 6f, halfHeight + topSafeInset - 33f);
            var cardBottom = -halfHeight + 36f;
            var cardHeight = Mathf.Max(180f, cardTop - cardBottom);
            if (scriptBankDetailWindow != null)
            {
                SetRect(
                    scriptBankDetailWindow.rectTransform,
                    new Vector2(0f, (cardTop + cardBottom) * 0.5f),
                    new Vector2(228f, cardHeight));
            }

            var headerY = cardTop - 16f;
            SetRect(
                scriptBankDetailFileControl,
                new Vector2(-42f, headerY),
                new Vector2(128f, 18f));
            if (scriptBankDetailCountControl != null)
            {
                SetRect(
                    scriptBankDetailCountControl,
                    new Vector2(64f, headerY),
                    new Vector2(84f, 16f));
            }

            var searchY = cardTop - 40f;
            if (scriptBankDetailSearchControl != null)
            {
                SetRect(
                    scriptBankDetailSearchControl,
                    new Vector2(-24f, searchY),
                    new Vector2(164f, 23f));
            }
            if (scriptBankDetailJumpControl != null)
            {
                SetRect(
                    scriptBankDetailJumpControl,
                    new Vector2(84f, searchY),
                    new Vector2(44f, 23f));
            }

            if (scriptBankDetailDivider != null)
            {
                SetRect(
                    scriptBankDetailDivider,
                    new Vector2(0f, cardTop - 56f),
                    new Vector2(212f, 1f));
            }

            var viewportTop = cardTop - 60f;
            var viewportBottom = cardBottom + 7f;
            var viewportHeight = Mathf.Max(60f, viewportTop - viewportBottom);
            var viewportCenterY = (viewportTop + viewportBottom) * 0.5f;
            SetRect(
                scriptBankObjectViewport,
                new Vector2(-3f, viewportCenterY),
                new Vector2(206f, viewportHeight));
            SetRect(
                scriptBankObjectScrollbar,
                new Vector2(104f, viewportCenterY),
                new Vector2(4f, viewportHeight));
            if (scriptBankObjectEmptyText != null)
            {
                SetRect(
                    (RectTransform)scriptBankObjectEmptyText.transform,
                    new Vector2(0f, viewportCenterY),
                    new Vector2(196f, 24f));
            }
        }

        private void ClearScriptBankObjectRows()
        {
            for (var index = scriptBankObjectContent.childCount - 1; index >= 0; index--)
            {
                var child = scriptBankObjectContent.GetChild(index).gameObject;
                child.SetActive(false);
                if (Application.isPlaying)
                {
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }
        }

        private void CreateScriptBankObjectRow(
            ScenarioObjectIr scenarioObject,
            bool highlightExactMatch = false)
        {
            var entries = ScenarioEntries(scenarioObject);
            var expanded = scenarioObject.index == scriptBankExpandedObjectIndex;
            var button = LovePlusTexturedButton.Create(
                scriptBankObjectContent,
                uiFont,
                $"Script Bank Object {scenarioObject.index}",
                string.Empty,
                Vector2.zero,
                new Vector2(198f, 26f),
                null,
                fontSize: 9,
                showPattern: false);
            var layout = button.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = 26f;
            layout.minHeight = 26f;
            button.Selected = expanded || highlightExactMatch;

            var marker = CreateRectObject("Accent", button.transform);
            var markerRect = (RectTransform)marker.transform;
            markerRect.anchorMin = new Vector2(0f, 0.22f);
            markerRect.anchorMax = new Vector2(0f, 0.78f);
            markerRect.pivot = new Vector2(0f, 0.5f);
            markerRect.anchoredPosition = new Vector2(6f, 0f);
            markerRect.sizeDelta = new Vector2(2.5f, 0f);
            var markerGraphic = marker.AddComponent<LovePlusRoundedRectGraphic>();
            markerGraphic.Configure(1f);
            markerGraphic.color = entries.Length == 0
                ? new Color32(182, 194, 194, 255)
                : expanded || highlightExactMatch
                    ? new Color32(34, 178, 174, 255)
                    : new Color32(104, 196, 192, 255);
            markerGraphic.raycastTarget = false;

            var label = AddText(
                "Label", button.transform, $"Object {scenarioObject.index}", 9,
                new Color32(34, 34, 34, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            var labelRect = (RectTransform)label.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = new Vector2(0.54f, 1f);
            labelRect.offsetMin = new Vector2(12f, 1f);
            labelRect.offsetMax = new Vector2(-2f, -1f);
            label.alignByGeometry = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            var actionLabel = AddText(
                "Action", button.transform, string.Empty, 8,
                new Color32(31, 120, 118, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleRight);
            var actionRect = (RectTransform)actionLabel.transform;
            actionRect.anchorMin = new Vector2(0.54f, 0f);
            actionRect.anchorMax = Vector2.one;
            actionRect.offsetMin = new Vector2(2f, 1f);
            actionRect.offsetMax = new Vector2(-10f, -1f);
            actionLabel.alignByGeometry = true;
            actionLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            actionLabel.verticalOverflow = VerticalWrapMode.Overflow;
            actionLabel.raycastTarget = false;

            if (entries.Length == 0)
            {
                actionLabel.text = "无可用入口";
                actionLabel.color = new Color32(138, 152, 154, 255);
                button.interactable = false;
                return;
            }
            if (entries.Length == 1)
            {
                var onlyEntry = entries[0];
                actionLabel.text = "运行  ›";
                button.onClick.AddListener(
                    () => StartScriptBankObject(scenarioObject, onlyEntry));
                return;
            }

            actionLabel.text = expanded
                ? $"{entries.Length} 个入口 · 收起"
                : $"{entries.Length} 个入口 · 展开";
            button.onClick.AddListener(() => ToggleScriptBankObject(scenarioObject.index));
        }

        private void CreateScriptBankEntryRow(
            ScenarioObjectIr scenarioObject,
            ScenarioEntryPoint entryPoint)
        {
            var root = CreateRectObject(
                $"Script Bank Object {scenarioObject.index} Entry {entryPoint.selector}",
                scriptBankObjectContent);
            var layout = root.AddComponent<LayoutElement>();
            layout.preferredHeight = 23f;
            layout.minHeight = 23f;

            var pill = CreateRectObject("Entry Pill", root.transform);
            StretchWithInset((RectTransform)pill.transform, 10f, 0f, 0f, 0f);
            var background = pill.AddComponent<LovePlusRoundedRectGraphic>();
            background.ConfigureBorder(
                3f,
                1.5f,
                new Color32(126, 202, 202, 255));
            background.color = new Color32(236, 250, 250, 255);
            var button = pill.AddComponent<Button>();
            button.targetGraphic = background;
            button.onClick.AddListener(
                () => StartScriptBankObject(scenarioObject, entryPoint));

            var label = AddText(
                "Label", pill.transform, $"↳ 入口 {entryPoint.selector}", 8,
                new Color32(38, 66, 68, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            var labelRect = (RectTransform)label.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = new Vector2(0.58f, 1f);
            labelRect.offsetMin = new Vector2(10f, 1f);
            labelRect.offsetMax = new Vector2(-2f, -1f);
            label.alignByGeometry = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            var actionLabel = AddText(
                "Action", pill.transform, "运行  ›", 7,
                new Color32(31, 120, 118, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleRight);
            var actionRect = (RectTransform)actionLabel.transform;
            actionRect.anchorMin = new Vector2(0.58f, 0f);
            actionRect.anchorMax = Vector2.one;
            actionRect.offsetMin = new Vector2(2f, 1f);
            actionRect.offsetMax = new Vector2(-9f, -1f);
            actionLabel.alignByGeometry = true;
            actionLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            actionLabel.verticalOverflow = VerticalWrapMode.Overflow;
            actionLabel.raycastTarget = false;
        }

        private void ChooseActivity(int activity)
        {
            switch (activity)
            {
                case 0:
                    selectedActivity = "上课";
                    selectedScene = storyFlow.RequireScene("t117");
                    break;
                case 1:
                    selectedActivity = "网球部";
                    selectedScene = storyFlow.RequireScene("t028");
                    break;
                default:
                    selectedActivity = "休息";
                    selectedScene = storyFlow.RequireScene("t028");
                    break;
            }

            StartScene(selectedScene, DemoPlayMode.DailyActivity);
        }

        private void StartScene(
            LovePlusDemoSceneDefinition scene,
            DemoPlayMode playMode,
            int entrySelector = 0,
            string persistentEventId = null,
            LovePlusLoadedScenario preparedScenario = null)
        {
            if (!synchronousLoading)
            {
                StartCoroutine(RunLoadingTransition(PrepareScene(scene, playMode, entrySelector,
                    persistentEventId, preparedScenario)));
                return;
            }
            StartSceneImmediate(scene, playMode, entrySelector, persistentEventId, preparedScenario);
        }

        private IEnumerator PrepareScene(LovePlusDemoSceneDefinition scene, DemoPlayMode playMode,
            int entrySelector, string persistentEventId, LovePlusLoadedScenario preparedScenario)
        {
            var youthCapture = playMode == DemoPlayMode.ScheduledEvent ? loverYouthCapture : null;
            var resource = scene.OpeningCharacter >= 0
                ? OpeningCharacterResources[scene.OpeningCharacter]
                : scene.StartsWithCharacter ? BaselineCharacterResource : null;
            if (resource != null)
            {
                var request = LovePlus.Content.LovePlusResources.LoadAsync<GameObject>(resource);
                while (!request.isDone) yield return null;
            }
            if (!IsCurrentYouthPreparation(youthCapture)) yield break;
            StartSceneImmediate(scene, playMode, entrySelector, persistentEventId, preparedScenario);
        }

        private void StartSceneImmediate(LovePlusDemoSceneDefinition scene, DemoPlayMode playMode,
            int entrySelector, string persistentEventId, LovePlusLoadedScenario preparedScenario)
        {
            if (scene == null)
            {
                throw new ArgumentNullException(nameof(scene));
            }
            if (entrySelector < 0 || entrySelector > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(entrySelector));
            }

            StopOriginalScenarioCore(
                preserveScheduledExecution: playMode == DemoPlayMode.ScheduledEvent,
                preserveLoverDate: playMode == DemoPlayMode.LoverDate || playMode == DemoPlayMode.CallingDate ||
                    playMode == DemoPlayMode.DokodemoDate ||
                    playMode == DemoPlayMode.Skip || playMode == DemoPlayMode.LoverTravel || playMode == DemoPlayMode.LoverArchiveReplay ||
                    playMode == DemoPlayMode.LoverDeferredEvent ||
                    playMode == DemoPlayMode.LoverTelephone && IsSkipTelephone);
            if ((playMode == DemoPlayMode.ScheduledEvent || playMode == DemoPlayMode.StoryOpening) &&
                persistentSession?.Progression?.LoverMode?.IsActive != true)
            {
                fashionPresentation?.ResetTransientEquipment();
            }
            PrepareLoverRecipeScene(playMode);
            PrepareLoverHomeTextScene(playMode);
            PrepareHomeScenePresentation(playMode);
            HideLoverHome();
            preparedOriginalScenario = preparedScenario;
            selectedScene = scene;
            activePlayMode = playMode;
            activeScriptStatusGirl = -1;
            scriptHidStatusGirl = false;
            hasScenarioStatusIndicatorState = false;
            if (playMode == DemoPlayMode.StoryOpening ||
                playMode == DemoPlayMode.ScheduledEvent)
                LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, true);
            activeScenarioEntrySelector = entrySelector;
            ResetScenarioDebugTrace($"demo scene {scene.Key}");
            if (playMode != DemoPlayMode.DailyActivity)
            {
                selectedActivity = scene.ShortTitle;
            }
            var openingSeason = ResolveScenarioSeason();
            ConfigureStoryFashionContext();
            activeOpeningProfile = playMode == DemoPlayMode.SceneReplay
                ? new LovePlusOpeningProfileState()
                : playMode == DemoPlayMode.LoverDeferredEvent
                ? loverDeferred.Progression.OpeningProfile
                : playMode == DemoPlayMode.LoverArchiveReplay
                ? loverArchiveContext.Progression.OpeningProfile
                : playMode == DemoPlayMode.LoverDate
                ? loverDateSession.Progression.OpeningProfile
                : playMode == DemoPlayMode.LoverTravel
                ? loverTravelSession.Progression.OpeningProfile
                : playMode == DemoPlayMode.Skip || playMode == DemoPlayMode.LoverTelephone && IsSkipTelephone
                ? skipSession.Progression.OpeningProfile
                : playMode == DemoPlayMode.CallingDate
                ? callingDateSession.Progression.OpeningProfile
                : playMode == DemoPlayMode.DokodemoDate
                ? dokodemoDateSession.Progression.OpeningProfile
                : playMode == DemoPlayMode.LoverQuiz || playMode == DemoPlayMode.LoverShop || playMode == DemoPlayMode.LoverTelephone
                ? LovePlusOpeningProfileState.FromSnapshot(
                    persistentSession.Progression.OpeningProfile.CaptureSnapshot())
                : persistentSession.Progression.OpeningProfile;
            var backgroundContext = LovePlusDemoStoryFlow.OpeningBackgroundContextMask(openingSeason);
            if (playMode == DemoPlayMode.SceneReplay)
                backgroundPresentation.ConfigureRuntimeContext(backgroundContext);
            else
                backgroundContext = ConfigureScenarioBackgroundOwner(
                    activeOpeningProfile, playMode == DemoPlayMode.ScheduledEvent);
            backgroundPresentation.SetBackgroundVisible(true);
            Debug.Log(
                "LOVEPLUS_ANDROID_OPENING_CONTEXT: " +
                $"gameDay={persistentSession.Progression.Calendar.Day}, season={openingSeason}, " +
                $"backgroundMask=0x{backgroundContext:x2}");

            SetStoryModePanelsInactive();
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            summaryRoot.SetActive(false);
            fullBleedBackdrop.SetActive(false);
            var deferExternalCharacterActivation = !synchronousLoading &&
                scenarioFashionSession?.ExternalContentReady == true;
            characterRoot.SetActive(selectedScene.StartsWithCharacter && !deferExternalCharacterActivation);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            RefreshScenarioDebugPanel();
            var isChoice = selectedScene.PresentsChoice;
            if (selectedScene.Key == "t028")
            {
                // The standalone t028 object is normally invoked by an outer event that
                // already selected the location. Use a verified BGParam sample here so
                // the demo exercises the original background path without attributing
                // the selection to object11 itself.
                backgroundPresentation.SetBackground(55, 0);
                // This standalone object is normally entered after the outer event
                // has composed the girl's fashion state. Use the verified original
                // selector 83/variant 0 pair so the demo proves FSP -> package -> GLB.
                fashionPresentation.SetCloth(83, 0, 0);
                Debug.Log("LOVEPLUS_DEMO_ENVIRONMENT: t028 outer-context background selector=55");
            }
            else if (selectedScene.StartsWithCharacter && selectedScene.OpeningCharacter < 0 && !deferExternalCharacterActivation)
            {
                SwitchCharacterVisual(BaselineCharacterResource);
            }
            if (selectedScene.Key != "t028" &&
                (playMode == DemoPlayMode.ScheduledEvent || playMode == DemoPlayMode.Skip) &&
                (playMode == DemoPlayMode.Skip
                    ? skipSession?.Progression?.LoverMode?.IsActive == true
                    : persistentSession?.Progression?.LoverMode?.IsActive == true &&
                      !persistentSession.Progression.IsRetrospectActive) &&
                backgroundPresentation?.IsInitialized == true)
            {
                // Original 3DS Lover Home and Skip Home (0x004c0bf4 -> 0x00364178(0x1e9, clock, 0))
                // pre-seed player room selector 489 before launching scripts (p070 allowance,
                // p079 Skip mail-limit notice, p060 lottery mail, ticket expiry, p001 sleep).
                // Scripts that omit setBackGround inherit this room backdrop instead of leaking
                // a previous classroom, date, or outdoor background.
                var roomOptionMask = playMode == DemoPlayMode.ScheduledEvent &&
                    CurrentLoverScriptTime is DateTime roomClock &&
                    new LovePlusLoverClockRecoveryState(persistentSession.ScenarioState).RoomLightsOff(roomClock)
                    ? 0x200u : 0u;
                backgroundPresentation.SetBackground(489u, roomOptionMask);
            }
            if (playMode == DemoPlayMode.LoverTelephone) EnsureLoverRoomShell();
            SetScenarioHud(playMode == DemoPlayMode.LoverTelephone ? "电话" : ScenarioHudSceneName(selectedScene),
                ScenarioModeLabel(playMode));
            BeginScenarioLoadingPresentation();

            if (!IsTravelGalleryPlaying)
                persistentSession.BeginEvent(
                    string.IsNullOrWhiteSpace(persistentEventId)
                        ? selectedScene.StoryEventId
                        : persistentEventId);
            activeScenarioState = playMode == DemoPlayMode.LoverDeferredEvent
                ? loverDeferred.State
                : playMode == DemoPlayMode.LoverArchiveReplay
                ? LoverArchiveState
                : playMode == DemoPlayMode.LoverDate
                ? loverDateSession.State
                : playMode == DemoPlayMode.LoverTravel
                ? loverTravelSession.State
                : playMode == DemoPlayMode.Skip
                ? skipSession.State
                : playMode == DemoPlayMode.CallingDate
                ? callingDateSession.State
                : playMode == DemoPlayMode.DokodemoDate
                ? dokodemoDateSession.State
                : playMode == DemoPlayMode.LoverTelephone
                ? CreateLoverTelephoneScenarioState()
                : playMode == DemoPlayMode.LoverQuiz
                ? CreateLoverQuizScenarioState()
                : playMode == DemoPlayMode.LoverShop
                ? CreateLoverShopScenarioState()
                : playMode == DemoPlayMode.SceneReplay
                ? new ScenarioGameState()
                : persistentSession.ScenarioState;
            if (selectedScene.OpeningCharacter >= 0)
            {
                ConfigureOpeningCharacter(selectedScene.OpeningCharacter);
                Debug.Log(
                    "LOVEPLUS_SCENE_REPLAY_PROFILE: " +
                    $"scene={selectedScene.Key}, character={selectedScene.OpeningCharacter}, " +
                    "isolated=true");
            }
            RefreshDialogueTextResolver();
            scenarioSessionActive = true;
            scenarioRunSucceeded = false;
            scenarioLoadCoroutine = StartCoroutine(LoadAndRunOriginalScenario());
        }

        private void StartScriptBankReplay(LovePlusLoadedScenario prepared = null,
            LovePlusEventGalleryEntry galleryEntry = null)
        {
            if (prepared == null && !TryLoadScriptBankSelection())
            {
                ShowScriptBankDetail();
                return;
            }

            var loaded = prepared ?? selectedScriptBankLoaded;
            var entry = selectedScriptBankEntry;
            var objectIndex = scriptBankObjectIndex;
            var entrySelector = scriptBankEntrySelector;
            StopOriginalScenario();
            SetPrimaryPanelsInactive();
            eventGalleryReplay = galleryEntry != null;
            currentGalleryEntry = galleryEntry;
            if (eventGalleryReplay) BeginGalleryBackground();
            var replayClock = DateTime.SpecifyKind(weatherDebugOriginal != null ? weatherDebugClock : LoverLocalNow, DateTimeKind.Unspecified);
            scriptBankReplayClock = eventGalleryReplay
                ? LovePlusEventGalleryReplayContext.CaptureClock(replayClock) : replayClock;
            if (eventGalleryReplay)
                galleryReplayDate = LovePlusOriginalCalendarDateSeed.ForDeviceLocalDate(scriptBankReplayClock.Value);
            if (galleryEntry != null)
                eventGalleryContext = new LovePlusEventGalleryPlaybackContext(galleryEntry, scriptBankReplayClock.Value,
                    persistentSession.CaptureCommonBandSettings(), LovePlusFriendMailTextCatalog.LoadFromResources(), ProcessRandom,
                    ReadGalleryPlayerProfile());
            eventGalleryUi?.Hide();
            dataManagementUi?.Hide();
            dokodemoDateUi?.Hide();
            meishiUi?.Hide();
            ResetScenarioDebugTrace(
                $"script bank {entry.id} object{objectIndex}:entry{entrySelector}");
            AppendDebugResource(
                $"Content {scriptBankScan?.ContentVersion ?? "unknown"} " +
                $"{scriptBankScan?.RootPath ?? string.Empty}");
            AppendDebugResource($"IR {entry.packageId}/{entry.fileId}");
            if (!string.IsNullOrEmpty(entry.readablePackageId))
            {
                AppendDebugResource($"Readable {entry.readablePackageId}/{entry.readableFileId}");
            }
            AppendDebugResource(
                $"SceneData {entry.sceneId ?? "none"} objects={loaded.Document.objects.Length} " +
                $"deps={entry.dependencies.Length}");
            activePlayMode = DemoPlayMode.ScriptBankReplay;
            selectedActivity = $"{entry.script}.sbin2 object{objectIndex}:entry{entrySelector}";
            ConfigureStoryFashionContext();
            backgroundPresentation.ConfigureRuntimeContext(
                LovePlusDemoStoryFlow.OpeningBackgroundContextMask(ResolveScenarioSeason()));
            backgroundPresentation.SetBackgroundVisible(true);

            activeScenarioState = galleryEntry == null ? new ScenarioGameState() : eventGalleryContext.State;
            activeOpeningProfile = new LovePlusOpeningProfileState();
            RefreshDialogueTextResolver();
            if (galleryEntry != null)
            {
                fashionPresentation.ResetAllCharacters();
                ConfigureOpeningCharacter(galleryEntry.Girl);
                if (galleryEntry.ReplayRinkoAppearanceFlag >= 0)
                    fashionPresentation.SetMp3Equip(checked((uint)galleryEntry.ReplayRinkoAppearanceFlag), 1);
                characterRoot.SetActive(false);
            }
            else if (entry.script == "p000")
            {
                characterRoot.SetActive(false);
            }
            else if (TryInferOpeningCharacter(entry.script, out var openingCharacter))
            {
                ConfigureOpeningCharacter(openingCharacter);
                characterRoot.SetActive(synchronousLoading || scenarioFashionSession?.ExternalContentReady != true);
            }
            else
            {
                if (synchronousLoading || scenarioFashionSession?.ExternalContentReady != true)
                {
                    SwitchCharacterVisual(BaselineCharacterResource);
                    characterRoot.SetActive(true);
                }
                else
                {
                    characterRoot.SetActive(false);
                }
                cameraPresentation.SetCamera(0);
            }

            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            summaryRoot.SetActive(false);
            fullBleedBackdrop.SetActive(false);
            dialogueRoot.SetActive(false);
            roomRoot.SetActive(false);
            RefreshScenarioDebugPanel();
            SetScriptBankReplayHud();
            if (galleryEntry != null) SetScenarioHud(galleryEntry.Title, "回想");
            BeginScenarioLoadingPresentation();

            persistentSession.BeginEvent(
                $"scriptbank-{entry.script}-{objectIndex}-{entrySelector}");
            scenarioSessionActive = true;
            scenarioRunSucceeded = false;
            scenarioLoadCoroutine = StartCoroutine(
                LoadAndRunScriptBankScenario(loaded, objectIndex, entrySelector));
        }

        private void SetScriptBankReplayHud()
        {
            SetScenarioHud(
                "原始场景",
                ScenarioModeLabel(DemoPlayMode.ScriptBankReplay));
        }

        private IEnumerator LoadAndRunScriptBankScenario(
            LovePlusLoadedScenario loaded,
            int objectIndex,
            int entrySelector)
        {
            yield return null;
            var motionPreparation = scenarioFashionSession.PrepareScenarioMotionsAsync(loaded.ScenarioObject);
            while (!motionPreparation.IsCompleted) yield return null;
            if (motionPreparation.IsFaulted)
            {
                ShowScenarioFailure(motionPreparation.Exception.ToString());
                yield break;
            }
            scenarioLoadCoroutine = null;
            if (!scenarioSessionActive)
            {
                yield break;
            }

            try
            {
                loaded.Presentations?.ResetPresentationCursors();
                var isOpeningScene = IsOpeningScript(loaded.Entry.script);
                var commands = CreateScriptBankScenarioCommands(
                    loaded.Presentations,
                    loaded.Entry.script,
                    isOpeningScene);
                if (scenarioDriver != null)
                {
                    UnsubscribeScenarioDebugTrace();
                    UnsubscribeScenarioDriver(scenarioDriver);
                    Destroy(scenarioDriver);
                }
                scenarioDriver = gameObject.AddComponent<ScenarioRuntimeDriver>();
                scenarioDriver.Initialize(
                    activeScenarioState,
                    commands,
                    loaded.Presentations == null
                        ? null
                        : new SceneDataPresentationDispatchHandler(
                            loaded.Presentations,
                            scenarioPresentation,
                            screenPresentation),
                    loaded.Scripts,
                    new ScenarioTicketCompletionSet(
                        scenarioPresentation,
                        audioPresentation,
                        touchPresentation,
                        backgroundPresentation,
                        eventSpritePresentation,
                        screenPresentation,
                        AllPresentationBarrier,
                        loverDateFreeTime, callingDateFreeTime));
                if (eventGalleryReplay)
                    (eventGalleryContext ?? throw new InvalidOperationException("Gallery private owners were not constructed."))
                        .BindRuntime(scenarioDriver.Runtime, commands, scriptGlobalInputs);
                ConfigureScenarioOwners(commands);
                ConfigureWeatherDebugRuntime(scenarioDriver.Runtime);
                scenarioDriver.Suspended += OnScenarioSuspended;
                scenarioDriver.Completed += OnScenarioCompleted;
                scenarioDriver.Faulted += OnScenarioFaulted;
                if (activePlayMode == DemoPlayMode.ScheduledEvent ||
                    activePlayMode == DemoPlayMode.PostActionReaction ||
                    activePlayMode == DemoPlayMode.StoryOpening)
                {
                    scenarioDriver.Runtime.CommandTalkSearch = storyModeSession?.CreateCommandTalkSearch();
                    var talkRuntime = scenarioDriver.Runtime;
                    if (!CurrentLoverScriptTime.HasValue)
                        storyModeSession?.BindFriendTalk(talkRuntime, () =>
                        {
                            if (!ReferenceEquals(scenarioDriver?.Runtime, talkRuntime))
                                throw new InvalidOperationException("The Friend talk process has retired.");
                        });
                    scenarioDriver.Runtime.SpotVisitContext = CurrentLoverScriptTime.HasValue
                        ? storyModeSession.CreateLoverSpotVisitContext(false) : storyModeSession?.CreateSpotVisitContext();
                }
                SubscribeScenarioDebugTrace(scenarioDriver, commands);

                scenarioRuntimeCompleted = false;
                scenarioAdvanceRequested = false;
                lastScenarioChoice = 0;
                Debug.Log(
                    "LOVEPLUS_DEMO_SCRIPT_BANK_START: " +
                    $"entry={loaded.Entry.id}, object={objectIndex}, entrySelector={entrySelector}, " +
                    $"content={scriptBankScan?.ContentVersion}, root={scriptBankScan?.RootPath}");
                MarkLoverYouthProcessStarted();
                PrepareInitialScenarioFadeCover(loaded.Scripts, loaded.ScenarioObject, entrySelector);
                scenarioDriver.StartScenario(loaded.ScenarioObject, entrySelector);
                EndScenarioLoadingPresentation();
            }
            catch (Exception exception)
            {
                ShowScenarioFailure(exception.ToString());
            }
        }

        private IEnumerator LoadAndRunOriginalScenario()
        {
            var scene = selectedScene;
            var isChoice = scene.PresentsChoice;
            var sceneId = scene.SceneId;
            var objectIndex = scene.UsesOpeningSeasonObject
                ? checked((int)ResolveScenarioSeason())
                : scene.ObjectIndex;
            var loadedScenario = preparedOriginalScenario;
            preparedOriginalScenario = null;
            byte[] indexBytes = null;
            byte[] packBytes = null;
            byte[] irBytes = null;
            var dependencyBytes = new Dictionary<string, byte[]>();
            scenarioLoadError = null;

            if (loadedScenario == null &&
                sceneId.StartsWith("lp2:script:", StringComparison.Ordinal) &&
                EnsureScriptBankCatalogLoaded())
            {
                var entry = scriptBankCatalog.entries.FirstOrDefault(
                    value => value != null &&
                        string.Equals(value.sceneId, sceneId, StringComparison.Ordinal));
                if (entry != null)
                {
                    var selector = activeScenarioEntrySelector;
                    var task = Task.Run(() => LovePlusScenarioPlayerLoader.Load(
                        scriptBankScan, scriptBankCatalog, entry, objectIndex, selector));
                    while (!task.IsCompleted) yield return null;
                    try
                    {
                        loadedScenario = task.GetAwaiter().GetResult();
                        Debug.Log(
                            "LOVEPLUS_STORY_SCRIPT_BANK_SOURCE: " +
                            $"entry={entry.id}, object={objectIndex}, " +
                            $"selector={activeScenarioEntrySelector}, " +
                            $"catalog={scriptBankCatalog.catalogVersion}");
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning(
                            "LOVEPLUS_STORY_SCRIPT_BANK_FALLBACK: " +
                            $"scene={sceneId}, error={exception.Message}");
                    }
                }
            }

            if (loadedScenario == null)
            {
                yield return LoadStreamingAsset(
                    "scene_data_index_v1.json", bytes => indexBytes = bytes);
                if (scenarioLoadError != null)
                {
                    scenarioLoadCoroutine = null;
                    ShowScenarioFailure(scenarioLoadError);
                    yield break;
                }
                yield return LoadStreamingAsset(
                    "loveplus_scene_data_v1.pack", bytes => packBytes = bytes);
                if (scenarioLoadError == null)
                {
                    yield return LoadStreamingAsset(
                        scene.ScenarioIrFile, bytes => irBytes = bytes);
                }
                foreach (var dependency in scene.Dependencies)
                {
                    if (scenarioLoadError != null)
                    {
                        break;
                    }
                    byte[] loadedDependency = null;
                    yield return LoadStreamingAsset(
                        dependency.ScenarioIrFile, bytes => loadedDependency = bytes);
                    if (scenarioLoadError == null)
                    {
                        dependencyBytes.Add(
                            dependency.ScenarioIrFile, loadedDependency);
                    }
                }
            }
            else
            {
                yield return null;
            }

            scenarioLoadCoroutine = null;
            if (!scenarioSessionActive)
            {
                yield break;
            }
            if (scenarioLoadError != null)
            {
                ShowScenarioFailure(scenarioLoadError);
                yield break;
            }

            if (loadedScenario != null)
            {
                var motionPreparation = scenarioFashionSession.PrepareScenarioMotionsAsync(loadedScenario.ScenarioObject);
                while (!motionPreparation.IsCompleted) yield return null;
                if (motionPreparation.IsFaulted)
                {
                    ShowScenarioFailure(motionPreparation.Exception.ToString());
                    yield break;
                }
            }

            try
            {
                ScenarioIrDocument document;
                IScenarioScriptResolver scripts;
                SceneDataPresentationCatalog sceneDataCatalog;
                ScenarioObjectIr startingObject;
                if (loadedScenario != null)
                {
                    document = loadedScenario.Document;
                    scripts = loadedScenario.Scripts;
                    sceneDataCatalog = loadedScenario.Presentations ??
                        throw new FormatException(
                            $"Script-bank scene {sceneId} has no presentation catalog.");
                    startingObject = loadedScenario.ScenarioObject;
                    objectIndex = startingObject.index;
                }
                else
                {
                    document = ScenarioIrDocument.FromJson(
                        Encoding.UTF8.GetString(irBytes));
                    var dependencyDocuments =
                        new Dictionary<string, ScenarioIrDocument>();
                    foreach (var dependency in dependencyBytes)
                    {
                        dependencyDocuments.Add(
                            dependency.Key,
                            ScenarioIrDocument.FromJson(
                                Encoding.UTF8.GetString(dependency.Value)));
                    }

                    var localScripts = new ScenarioScriptCatalog().Add(document);
                    scripts = localScripts;
                    sceneDataCatalog = new SceneDataPresentationCatalog();
                    using (var reader = new SceneDataPackReader(
                               Encoding.UTF8.GetString(indexBytes),
                               new MemoryStream(packBytes, false),
                               true))
                    {
                        sceneDataCatalog.Add(document, reader.ReadScene(sceneId));
                        foreach (var dependency in scene.Dependencies)
                        {
                            var dependencyDocument =
                                dependencyDocuments[dependency.ScenarioIrFile];
                            localScripts.Add(dependencyDocument);
                            sceneDataCatalog.Add(
                                dependencyDocument,
                                reader.ReadScene(dependency.SceneId));
                        }
                    }
                    startingObject = document.RequireObject(objectIndex);
                }

                sceneDataCatalog.ResetPresentationCursors();
                AppendDebugResource(
                    $"SceneData {sceneId} object{objectIndex} deps={scene.Dependencies.Count}");
                var commands = LovePlusNativeCommands.CreateDefault(
                    scenarioPresentation, null, cameraPresentation, backgroundPresentation,
                    fashionPresentation, audioPresentation, touchPresentation, screenPresentation,
                    sceneDataCatalog,
                    eventSpritePresentation,
                    CreateScenarioAllWaitTicket,
                    eventBackgroundSpritePresentation,
                    this,
                    createRegisteredMotionWaitTicket: CreateScenarioAllWaitTicket,
                    createRegisteredTouchWaitTicket: CreateRegisteredSceneTouchWait,
                    createRegisteredTimerWaitTicket: CreateRegisteredTimerWait,
                    characterItems: scenarioFashionSession,
                    scriptGlobals: scriptGlobalInputs);
                RegisterDemoSeasonCommand(commands);

                var isOpeningScene = scene.Key == "p000" || scene.OpeningCharacter >= 0;
                if (scene.Key == "t028")
                    ConfigureDemoT028Wait(commands);
                if (scene.Key == "p000")
                {
                    ConfigureOpeningRoomAndGirl(commands, "p000");
                    commands.Register(102, context =>
                    {
                        return SetOpeningFirstPerson(context);
                    }, replace: true);
                }
                if (isOpeningScene)
                {
                    LovePlusFriendModePortableCommands.Register(
                        commands,
                        activePlayMode == DemoPlayMode.SceneReplay
                            ? null
                            : persistentSession.Progression,
                        visible => characterRoot.SetActive(visible),
                        (girl, command) => RequireOpeningCharacter(girl, command),
                        selector =>
                        {
                            Debug.Log($"LOVEPLUS_ANDROID_SPEAKER_PRESENTATION: faceWindow={selector}");
                            OnScenarioFaceWindowRequested(scenarioDriver?.Runtime, activeScenarioState, selector);
                        },
                        detail => Debug.Log("LOVEPLUS_ANDROID_PORTABLE_FRIEND_MODE: " + detail),
                        createAllWaitTicket: CreateScenarioAllWaitTicket,
                        commitFashion: fashionPresentation.Commit,
                        preserveNativeCharacterCommands: true);
                }

                if (scenarioDriver != null)
                {
                    UnsubscribeScenarioDebugTrace();
                    UnsubscribeScenarioDriver(scenarioDriver);
                    Destroy(scenarioDriver);
                }
                scenarioDriver = gameObject.AddComponent<ScenarioRuntimeDriver>();
                scenarioDriver.Initialize(
                    activeScenarioState,
                    commands,
                    new SceneDataPresentationDispatchHandler(
                        sceneDataCatalog,
                        scenarioPresentation,
                        screenPresentation),
                    scripts,
                    new ScenarioTicketCompletionSet(
                        scenarioPresentation,
                        audioPresentation,
                        touchPresentation,
                        backgroundPresentation,
                        eventSpritePresentation,
                        screenPresentation,
                        AllPresentationBarrier,
                        loverDateFreeTime, callingDateFreeTime));
                ConfigureScenarioOwners(commands);
                scenarioDriver.Suspended += OnScenarioSuspended;
                scenarioDriver.Completed += OnScenarioCompleted;
                scenarioDriver.Faulted += OnScenarioFaulted;
                SubscribeScenarioDebugTrace(scenarioDriver, commands);

                scenarioRuntimeCompleted = false;
                if (activePlayMode == DemoPlayMode.ScheduledEvent ||
                    activePlayMode == DemoPlayMode.PostActionReaction ||
                    activePlayMode == DemoPlayMode.StoryOpening)
                {
                    scenarioDriver.Runtime.CommandTalkSearch = storyModeSession?.CreateCommandTalkSearch();
                    var talkRuntime = scenarioDriver.Runtime;
                    if (!CurrentLoverScriptTime.HasValue)
                        storyModeSession?.BindFriendTalk(talkRuntime, () =>
                        {
                            if (!ReferenceEquals(scenarioDriver?.Runtime, talkRuntime))
                                throw new InvalidOperationException("The Friend talk process has retired.");
                        });
                    scenarioDriver.Runtime.SpotVisitContext = CurrentLoverScriptTime.HasValue
                        ? storyModeSession.CreateLoverSpotVisitContext(false) : storyModeSession?.CreateSpotVisitContext();
                }
                scenarioAdvanceRequested = false;
                lastScenarioChoice = 0;
                Debug.Log(
                    $"LOVEPLUS_ORIGINAL_SCENARIO_START: scene={sceneId} object={objectIndex} " +
                    $"entry={activeScenarioEntrySelector} " +
                    "ir=loveplus-scenario-ir-v6 sceneData=loveplus-scene-data-v1");
                MarkLoverYouthProcessStarted();
                PrepareInitialScenarioFadeCover(scripts, startingObject, activeScenarioEntrySelector);
                scenarioDriver.StartScenario(
                    startingObject,
                    activeScenarioEntrySelector);
                EndScenarioLoadingPresentation();
            }
            catch (Exception exception)
            {
                ShowScenarioFailure(exception.ToString());
            }
        }

        private IEnumerator LoadStreamingAsset(string fileName, Action<byte[]> onLoaded)
        {
            var path = ResolveScenarioAssetPath(fileName);
            if (!path.Contains("://") && !path.StartsWith("jar:", StringComparison.Ordinal))
            {
                var readTask = System.Threading.Tasks.Task.Run(() => File.ReadAllBytes(path));
                while (!readTask.IsCompleted)
                {
                    yield return null;
                }
                if (readTask.IsFaulted)
                {
                    scenarioLoadError = $"Unable to load {fileName}: {readTask.Exception?.GetBaseException().Message}";
                    yield break;
                }
                var bytes = readTask.Result;
                onLoaded(bytes);
                AppendDebugResource($"StreamingAsset {fileName} {bytes.Length} bytes");
                yield break;
            }

            using (var request = UnityWebRequest.Get(path))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    scenarioLoadError = $"Unable to load {fileName}: {request.error}";
                    yield break;
                }

                onLoaded(request.downloadHandler.data);
                AppendDebugResource(
                    $"StreamingAsset {fileName} {request.downloadHandler.data.Length} bytes");
            }
        }

        private static string ResolveScenarioAssetPath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) ||
                !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Scenario asset names must be simple file names.",
                    nameof(fileName));
            }
            var externalDirectory =
                fileName == "scene_data_index_v1.json" ||
                fileName == "loveplus_scene_data_v1.pack"
                    ? "scene-data"
                    : "scenarios";
            var externalPath = Path.Combine(
                LovePlusExternalContentRoot.DefaultPath,
                externalDirectory,
                fileName);
            if (File.Exists(externalPath))
            {
                return externalPath;
            }
            return LovePlusResources.StreamingPath($"LovePlusDemo/Scenario/{fileName}");
        }

        private void RegisterDemoSeasonCommand(NativeCommandRegistry commands)
        {
            if (commands == null)
            {
                throw new ArgumentNullException(nameof(commands));
            }

            ConfigureEventSpriteLookup();
            commands.Register(128, context =>
            {
                var result = LovePlusReviewedStateQueryCommands.ExecuteEnvironmentQuery(context, 128);
                if (!scenarioSeasonControl.HasDebugOverride) return result;
                var calendarDate = CurrentScenarioCalendarDate();
                var season = eventGalleryReplay || capsuleInputs != null ? result.ReturnValue : scenarioSeasonControl.Resolve(calendarDate);
                var source = scenarioSeasonControl.HasDebugOverride
                    ? "debug override"
                    : $"Friend calendar {calendarDate.Year:0000}-{calendarDate.Month:00}-{calendarDate.Day:00}";
                Debug.Log(
                    "LOVEPLUS_ANDROID_ADAPTATION: " +
                    $"getSeason(128) => {season} from {source}");
                return ScenarioCommandResult.Completed(season);
            }, replace: true);
        }

        private static void ConfigureDemoT028Wait(NativeCommandRegistry commands)
        {
            if (!commands.TryGetHandler(1, out var wait))
                throw new InvalidOperationException("The t028 scene requires cmdAllWait.");

            // The original ending waits for its registered fadeout.
            // An empty original wait also lets unrelated presentation continue.
            commands.Register(1, context => context.Runtime.RegisteredAsyncCommands.Count != 0
                ? wait(context)
                : ScenarioCommandResult.CompletedNativeWait((uint)context.Arguments.Count), replace: true);
        }

        private void ConfigureStoryFashionContext()
        {
            // L+ also dresses the heroine between object scripts. At that point
            // the driver can still refer to the previous Home or object VM.
            ScenarioRuntime FashionScript() => !scenarioSessionActive ? null :
                activePlayMode == DemoPlayMode.LplusHome ? lplusScriptRuntime : scenarioDriver?.Runtime;

            fashionPresentation.SetCoordinateEnvironment(new LovePlusFashionCoordinateEnvironment
            {
                AcquireLoverAppearance = AcquireStoryLoverAppearance,
                AcquireDramaHairAppearance = AcquireDramaHairAppearance,
                CurrentLoverAppearance = CurrentLoverAppearance,
                ScriptRelationshipAppearance = ReadScriptFashionRelationshipAppearance,
                CurrentDate = CurrentScenarioCalendarDate,
                CurrentState = () => activeScenarioState ?? persistentSession.ScenarioState,
                CurrentLoverGirl = () => capsulePlayback?.Context != null ? capsulePlayback.Entry.Girl : eventGalleryReplay
                    ? unchecked((int)(eventGalleryContext ?? throw new InvalidOperationException("Gallery private Relationship is unavailable.")).CurrentGirl)
                    : activePlayMode == DemoPlayMode.LoverArchiveReplay
                        ? (LoverArchiveProgression ?? throw new InvalidOperationException("Archive private Relationship is unavailable.")).LoverMode.GirlId
                    : persistentSession.Progression.FriendMode.LoverGirlId,
                CurrentCharacterType = girl => capsulePlayback?.Context != null
                    ? checked((int)capsulePlayback.Context.Reads.CharacterType(girl)) : eventGalleryReplay
                    ? checked((int)(eventGalleryContext ?? throw new InvalidOperationException("Gallery private Relationship is unavailable.")).CharacterType(girl))
                    : activePlayMode == DemoPlayMode.LoverArchiveReplay
                        ? ArchiveFashionCharacterType(girl)
                    : persistentSession.Progression.LoverMode.IsActive && persistentSession.Progression.LoverMode.GirlId == girl
                        ? persistentSession.Progression.LoverMode.CharacterType.Value
                        : persistentSession.Progression.Relationship(girl).CharacterType,
                CurrentRuntimeKind = girl => persistentSession?.Progression?.LoverMode is { IsActive: true } activeLover &&
                    activeLover.GirlId == girl && activeLover.CharacterType.HasValue && activeLover.Feeling.HasValue
                        ? LovePlusGirlFeelingRules.Level(activeLover.CharacterType.Value, activeLover.Feeling.Value)
                        : (int?)null,
                // Home can publish its daily outfit while the finished scene's driver is still attached.
                CurrentScriptUmbrellaMode = () => FashionScript() is ScenarioRuntime vm &&
                    vm.LoverDateStageContext?.IsDisposed != true &&
                    (vm.LoverScriptProcess ?? vm.LoverDateStageContext?.Process)?.Kvs.IsDisposed != true
                    ? LovePlusScriptProcessCommands.GetProcess(vm)?.UmbrellaMode : null,
                CurrentScriptWeather = () => FashionScript() is ScenarioRuntime vm &&
                    (vm.LoverScriptProcess != null || vm.LoverDateStageContext != null) ? vm.ScriptWeather : null,
                CurrentScriptDateUmbrellaPending = () => FashionScript() is ScenarioRuntime vm &&
                    vm.LoverDateStageContext?.IsDisposed != true &&
                    vm.LoverDateStageContext?.DateOwner is LovePlusLoverDateScriptState date
                    ? (byte?)((date.UmbrellaFlags & 2) != 0 ? 1 : 0) : null,
                IsLplusActive = () => lplusHomeSession != null,
                CurrentBackground = () => backgroundPresentation?.CurrentScriptBackground ?? -1,
                CurrentResolvedBackground = () => backgroundPresentation?.Current == null ? -1 :
                    unchecked((short)backgroundPresentation.Current.Resource.background_id),
                CurrentHour = () => capsuleInputs != null ? capsuleInputs.Clock.Hour : eventGalleryReplay ? 12 : CurrentLoverScriptTime.HasValue
                    ? CurrentLoverScriptTime.Value.Hour
                    : LovePlusFriendModeHomeRoomResolver.VirtualHourForSlot(CurrentFriendModeHomeSlot()),
                FriendStoryStage = girl => LovePlusFriendContactMailResolver.QualificationKind(
                    activeScenarioState ?? persistentSession.ScenarioState, (int)girl)
            });
        }

        private int ArchiveFashionCharacterType(uint girl)
        {
            var progression = LoverArchiveProgression ??
                throw new InvalidOperationException("Archive private Relationship is unavailable.");
            var lover = progression.LoverMode;
            return lover.HasNativeRecord && lover.GirlId == girl
                ? lover.CharacterType ?? throw new NotSupportedException("Archive character type is unknown.")
                : progression.Relationship(girl).CharacterType;
        }

        private void ConfigureEventSpriteLookup()
        {
            if (eventSpritePresentation == null ||
                persistentSession?.Progression?.Calendar?.OriginalDate == null)
            {
                return;
            }
            var month = capsuleInputs != null ? capsuleInputs.Clock.Month :
                (eventGalleryReplay ? galleryReplayDate : persistentSession.Progression.Calendar.OriginalDate).Month;
            eventSpritePresentation.ConfigureLookup(
                LovePlusEventSpriteDocument.MaskIndexForMonth(month),
                eventSpritePresentation.EventSpriteVariant);
        }

        private void HideScenarioDialogue()
        {
            ResetScenarioChromeBeat();
            SetPostFadeDialogueOverlayActive(false);
            if (scenarioPresentation != null)
            {
                scenarioPresentation.HideDialogue();
                return;
            }
            dialogueRoot?.SetActive(false);
        }

        private ScenarioAsyncTicket CreateScenarioAllWaitTicket() => CreateScenarioAllWaitTicketCore(null);

        private ScenarioAsyncTicket CreateScenarioAllWaitTicketCore(LovePlusLoverFoodMenuSession orderingMenu) =>
            CreateRegisteredPresentationWait(orderingMenu, null);

        private ScenarioAsyncTicket CreateRegisteredFoodLoadWait(LovePlusLoverFoodManagerState foodLoad) =>
            CreateRegisteredPresentationWait(null, foodLoad);

        private ScenarioAsyncTicket CreateRegisteredFoodKvsWait(LovePlusProcessKvsWait foodKvs) =>
            CreateRegisteredPresentationWait(null, null, foodKvs);

        private ScenarioAsyncTicket CreateRegisteredFoodInputWait(LovePlusFoodInputSession foodInput) =>
            CreateRegisteredPresentationWait(null, null, foodInput: foodInput);

        private ScenarioAsyncTicket CreateRegisteredSceneTouchWait(ScenarioAsyncTicket touchWait)
        {
            // The native command still clears the result to zero when full.
            // Only a retained 212 lets the scene poll and publish that input.
            if (!scenarioDriver.Runtime.RegisteredAsyncCommands.Contains(212u))
                touchPresentation.RetireUnregisteredWait(touchWait, preserveHint: true);
            return CreateRegisteredPresentationWait(null, null, touchWait: touchWait);
        }

        private ScenarioAsyncTicket CreateRegisteredTimerWait(uint durationMilliseconds) =>
            scenarioDriver.Runtime.RegisteredAsyncCommands.Contains(5u)
                ? CreateRegisteredPresentationWait(null, null,
                    timerDeadline: Time.realtimeSinceStartupAsDouble + durationMilliseconds / 1000.0)
                : CreateScenarioAllWaitTicket();

        private ScenarioAsyncTicket CreateRegisteredPresentationWait(
            LovePlusLoverFoodMenuSession orderingMenu, LovePlusLoverFoodManagerState foodLoad,
            LovePlusProcessKvsWait foodKvs = null, LovePlusFoodInputSession foodInput = null,
            ScenarioAsyncTicket touchWait = null,
            LovePlusPhotographySession photography = null, double? timerDeadline = null, uint taskNative = 0,
            Func<bool> taskPending = null)
        {
            var directRegisteredWait = orderingMenu != null || foodLoad != null || foodKvs != null ||
                foodInput != null || touchWait != null || photography != null ||
                timerDeadline.HasValue || taskPending != null;
            var touchReady = false;
            bool IsTouchBusy()
            {
                if (!touchReady) touchReady = touchPresentation?.IsComplete(touchWait) == true;
                return !touchReady;
            }
            var runtime = scenarioDriver?.Runtime;
            var registered = runtime?.RegisteredAsyncCommands;
            var hasRegisteredCommands = registered != null && registered.Count != 0;
            var waitForKissResources = hasRegisteredCommands && registered.Contains(875u);
            var resourceProcess = waitForKissResources ? LovePlusScriptProcessCommands.GetProcess(runtime) : null;
            directRegisteredWait |= waitForKissResources;
            foodInput ??= runtime?.FoodInput;
            orderingMenu ??= loverDateSession?.FoodMenu?.OwnsProcess(runtime) == true ? loverDateSession.FoodMenu :
                loverTravelSession?.FoodMenu?.OwnsProcess(runtime) == true ? loverTravelSession.FoodMenu :
                dokodemoDateFoodMenu?.OwnsProcess(runtime) == true ? dokodemoDateFoodMenu : null;
            var abilitySelection = loverDateAbilitySelection?.IsCurrent(runtime) == true ? loverDateAbilitySelection : null;
            var giftSelection = loverGiftSelection?.IsCurrent(runtime) == true ? loverGiftSelection : null;
            var shopSelection = runtime != null && LovePlusLoverShopSession.TryGet(runtime, out var shopOwner) &&
                shopOwner.OwnsProcess(runtime) ? shopOwner : null;
            var allowanceNotice = ReferenceEquals(loverAllowanceNoticeRuntime, runtime) ? loverAllowanceNoticeTicket : null;
            var tutorialPopup = ReferenceEquals(tutorialPopupRuntime, runtime) ? tutorialPopupSession : null;
            if (allowanceNotice != null && hasRegisteredCommands && registered.Count == 1 && registered[0] == 1022u)
                return allowanceNotice;
            var dateStage = runtime?.LoverDateStageContext;
            var destinationMap = dateStage?.RainyMap ??
                (questDestinationMap?.OwnsProcess(runtime) == true ? questDestinationMap : null);
            var travelDream = runtime?.TravelDream;
            var travelCredits = loverTravelCredits;
            var scheduledCalendar = scheduledTravelInvitation?.Owns(runtime) == true ? scheduledTravelInvitation : null;
            var telephoneInvitation = runtime != null && activePlayMode == DemoPlayMode.LoverTelephone &&
                ReferenceEquals(runtime, loverTelephoneTextRuntime);
            var invitationSelector = scheduledCalendar != null ? scheduledCalendar.PendingTicket :
                telephoneInvitation ? loverInvitationSelectorTicket : null;
            bool IsInvitationSelector(uint id) => scheduledCalendar != null ? id == 122 :
                telephoneInvitation && id is 122 or 124 or 125 or 126 or 898;
            var confirmation = telephoneInvitation ? loverInvitationRetiringMapTicket ?? invitationSelector : null;
            bool IsInvitationSelectorBusy(uint native)
            {
                if (!ReferenceEquals(scenarioDriver?.Runtime, runtime)) return false;
                if (scheduledCalendar != null)
                    return invitationSelector?.Payload == native &&
                        ReferenceEquals(scheduledTravelInvitation, scheduledCalendar) && scheduledCalendar.Owns(runtime) &&
                        ReferenceEquals(scheduledCalendar.PendingTicket, invitationSelector) && scheduledCalendar.PollPending();
                if (activePlayMode != DemoPlayMode.LoverTelephone || !ReferenceEquals(loverTelephoneTextRuntime, runtime))
                    return false;
                if (loverInvitationTransaction?.PollSelectorPresentation(native, runtime) == true)
                    RefreshLoverInvitationText(native);
                // The poll that retires the original read-only map still
                // reports busy. Only a later poll sees the owner absent.
                if (native == 125 && confirmation?.Payload == 125 &&
                    ReferenceEquals(loverInvitationRetiringMapTicket, confirmation))
                {
                    loverInvitationRetiringMapTicket = null;
                    return true;
                }
                return invitationSelector?.Payload == native &&
                    ReferenceEquals(loverInvitationSelectorTicket, invitationSelector);
            }
            var staffRoll = capsuleStaffRoll?.Owns(runtime) == true ? capsuleStaffRoll :
                (loverTravelPreface?.OwnsTravel(runtime) == true ? loverTravelPreface :
                    scenarioStaffRoll?.Owns(runtime) == true ? scenarioStaffRoll : null);
            var legacyCountResources = GetLegacyCountWindowResources(runtime);
            var legacySkinship = GetRegisteredLegacySkinship(runtime);
            var freeTime = activePlayMode == DemoPlayMode.LoverDate ? loverDateFreeTime :
                activePlayMode == DemoPlayMode.CallingDate ? callingDateFreeTime : null;
            var waitForRegisteredFreeTime = hasRegisteredCommands && registered.Contains(526u);
            var lplusTableOwner = activePlayMode == DemoPlayMode.LplusHome &&
                runtime != null && ReferenceEquals(runtime, lplusScriptRuntime) ? lplusPendingScript : null;
            var waitForDestinationMap = (dateStage != null || destinationMap != null) &&
                hasRegisteredCommands && registered.Contains(124u);
            bool IsDestinationMapBusy()
            {
                if (!ReferenceEquals(scenarioDriver?.Runtime, runtime) ||
                    !ReferenceEquals(runtime.LoverDateStageContext, dateStage)) return true;
                if (destinationMap != null && !destinationMap.PollCompletion(runtime)) return true;
                //When the map child is absent,124 reads Process+ec's screen
                //predicate instead of waiting for an unrelated presentation.
                return screenPresentation?.IsFading == true;
            }
            if (runtime?.LoverDateStageContext?.IsReturnStage == true && hasRegisteredCommands &&
                registered.Last() is not (20 or 21 or 50 or 51) && registered.Contains(133u))
            {
                // State6 stops at the first registered133 once DatePlay reaches 39.
                // Preserve earlier releasing polls, including duplicate entries.
                foreach (var native in registered)
                {
                    if (native == 133) break;
                    if (native == 51) ScenarioMotionWaitRules.PollRelease(GetScenarioMotionWaitOwner());
                }
                scenarioPresentation.DialogueCache?.CancelReplayWait();
                return new ScenarioAsyncTicket(ScenarioTicketKind.EndScriptProcess, label: "cmdAllWait:dateReturn");
            }
            if (!directRegisteredWait && activePlayMode == DemoPlayMode.LplusHome && lplusPendingScript?.FoodInput != null)
            {
                var lplusTicket = lplusPendingScript.FoodManager.PendingTicket ??
                    lplusPendingScript.FoodInput.CreateAllWaitTicket();
                if (lplusTicket != null) return lplusTicket;
            }
            if (!directRegisteredWait && (activePlayMode == DemoPlayMode.ScheduledEvent || IsSkipActionScene) &&
                loverQuizActivity == null && scheduledInteraction?.FoodInput != null)
            {
                var scheduledTicket = scheduledInteraction.FoodManager?.PendingTicket ?? scheduledInteraction.FoodInput.CreateAllWaitTicket();
                if (scheduledTicket != null) return scheduledTicket;
            }
            if (!directRegisteredWait && activePlayMode == DemoPlayMode.LoverArchiveReplay && loverArchiveEvent?.FoodInput != null)
            {
                var foodTicket = loverArchiveEvent.FoodManager?.PendingTicket ?? loverArchiveEvent.FoodInput.CreateAllWaitTicket();
                if (foodTicket != null) return foodTicket;
            }
            if (!directRegisteredWait && activePlayMode == DemoPlayMode.LoverTravel && loverTravelSession != null)
            {
                var travelTicket = loverTravelSession.FoodManager?.PendingTicket ?? loverTravelSession.FoodInput?.CreateAllWaitTicket();
                if (travelTicket != null) return travelTicket;
            }
            // State6 polls free-time only for a retained526. An open menu must
            // not replace a direct wait or the commands kept by a full table.
            if (!directRegisteredWait && !hasRegisteredCommands && activePlayMode == DemoPlayMode.CallingDate &&
                freeTime?.CreateAllWaitTicket() is ScenarioAsyncTicket callingTicket)
                return callingTicket;
            if (!directRegisteredWait && activePlayMode == DemoPlayMode.LoverDate && loverDateSession != null)
            {
                var dateTicket = loverDateSession.FoodManager?.PendingTicket ??
                    loverDateSession.FoodInput?.CreateAllWaitTicket() ??
                    (waitForDestinationMap || waitForRegisteredFreeTime ? null : freeTime?.CreateAllWaitTicket());
                if (dateTicket != null)
                {
                    scenarioPresentation.DialogueCache?.CancelReplayWait();
                    return dateTicket;
                }
            }
            var replayTicket = scenarioPresentation.DialogueCache?.TakeReplayWaitTicket(hasRegisteredCommands);
            if (replayTicket != null) return replayTicket;
            if (ScenarioRegisteredAllWait.TryCreate(registered,
                audioPresentation, out var registeredTicket,
                scenarioDriver?.Runtime?.MotionTaskSelector ?? -1)) return registeredTicket;
            //3ec80c drives the actual BookMonth child before reading state13.
            //Its absent/present ownership is not adapted by this host. Do not
            //replace that side effect with an idle presentation barrier. Keep
            //the original final audio/model special dispatch above this guard.
            LovePlusBookMonthSession bookMonthOwner = null;
            if (hasRegisteredCommands && registered.Contains(888u) &&
                !LovePlusBookMonthSession.TryGet(runtime, out bookMonthOwner))
                throw new NotSupportedException("BookMonth task ownership and completion are not restored for native888.");
            bool IsImmediateWithoutTask(uint id) =>
                ScenarioRegisteredAllWait.IsState6Immediate(id) || (id == 369 && taskNative != 369);
            // Original state6 visits only the registered predicates. Both
            // screen fade commands read the same process screen owner.
            if (hasRegisteredCommands && registered.All(id =>
                id == 6 || id == 7 || IsImmediateWithoutTask(id)))
                return registered.Any(id => id == 6 || id == 7) ? screenPresentation?.CreateFadeWaitTicket() : null;
            var hasProcessActor = scenarioSessionActive && characterPresentation != null && characterRoot != null;
            Func<bool> showActorBusy = null;
            if (hasProcessActor && hasRegisteredCommands && registered.Contains(33u))
            {
                var character = characterPresentation;
                var external = IsExternalFashionSurfaceActive() && scenarioFashionSession?.IsActive == true
                    ? scenarioFashionSession : null;
                var sceneResources = runtime.LegacySkinshipResources;
                showActorBusy = () => external?.IsAppearanceLoading == true ||
                    (external?.HasLoadedExternalModel != true && !character.HasBoundPresentationModel) ||
                    (sceneResources != null && (!ReferenceEquals(runtime.LegacySkinshipResources, sceneResources) ||
                                                !sceneResources.SceneReady));
            }
            var waitForMotionFrame = hasRegisteredCommands && registered.Contains(752u);
            var waitForMotionRelease = hasRegisteredCommands && registered.Contains(51u);
            var motion = waitForMotionFrame || waitForMotionRelease
                ? GetScenarioMotionWaitOwner() : null;
            bool IsMotionReleaseBusy() => !ScenarioMotionWaitRules.PollRelease(motion);
            bool IsMotionFrameBusy() => motion != null && !ScenarioMotionWaitRules.HasElapsed(
                runtime.MotionWaitThresholdMilliseconds ??
                    throw new NotSupportedException("Original ScriptProcess+29c motion wait threshold is unavailable."),
                motion.MotionFrame);
            bool HasScopedPredicate(uint id) =>
                (id == 5 && timerDeadline.HasValue) || id == 6 || id == 7 || id == 27 || id == 31 || id == 33 || id == 51 || id == 55 ||
                id == 69 || id == 70 || (id == 124 && waitForDestinationMap) || IsInvitationSelector(id) ||
                (id == 135 && abilitySelection != null) ||
                (id == 474 && screenPresentation?.OwnsMiniDream(runtime) == true) || id == 485 || id == 501 ||
                id == 526 || (id == 562 && foodKvs != null) ||
                id is 564 or 569 or 661 ||
                LovePlusFoodInputSession.UsesRegisteredWait(id) ||
                id == 751 || id == 752 || (id == 816 && orderingMenu != null) ||
                id == 875 || (id == 888 && bookMonthOwner != null) || id == 212 ||
                ((id == 949 || id == 950) && photography != null) ||
                (id == 1021 && tutorialPopup != null) || (id == 1022 && allowanceNotice != null) ||
                (id == 968 && giftSelection != null) ||
                (id == 908 && shopSelection != null) ||
                LovePlusLegacySkinshipSession.UsesRegisteredWait(id) ||
                id is 1042 or 1123 or 1124 or 1129 or 1132 or 1160 ||
                IsRenewalInterludeCommand(id) ||
                (id == taskNative && taskPending != null);
            var onlyScopedCommands = hasRegisteredCommands && registered.All(id =>
                HasScopedPredicate(id) || id == 133 || IsImmediateWithoutTask(id));
            if (!onlyScopedCommands && staffRoll != null && hasRegisteredCommands && registered.Contains(501u))
                throw new NotSupportedException("The staff roll wait contains an unadapted predicate.");
            if (onlyScopedCommands || (hasRegisteredCommands && registered.Any(HasScopedPredicate)))
            {
                // 27 always reaches the global task. 31 requires the process
                // actor, regardless of whether its model is currently visible.
                var camera = cameraPresentation;
                var screen = screenPresentation;
                var background = backgroundPresentation;
                var sprite = eventSpritePresentation;
                return AllPresentationBarrier.CreateScopedWaitTicket(runtime, () =>
                {
                    // 3e9700 polls every entry, even after one reports busy.
                    var busy = false;
                    foreach (var native in registered)
                    {
                        busy |= native switch
                        {
                            5 => timerDeadline.HasValue && Time.realtimeSinceStartupAsDouble < timerDeadline.Value,
                            6 or 7 => screen != null && screen.IsFading,
                            27 => camera != null && camera.IsScriptCameraTaskBusy,
                            31 => camera != null && camera.IsScriptCameraTaskBusy &&
                                (LovePlusCameraPresentationCommands.Read(runtime) is { } cameraInputs
                                    ? cameraInputs.ProcessPresent && cameraInputs.Studio != null : hasProcessActor),
                            33 => showActorBusy?.Invoke() == true,
                            51 => IsMotionReleaseBusy(),
                            55 => background != null && background.IsLoading,
                            69 or 70 => LovePlusEventSpriteCommands.IsBusy(runtime, sprite, native),
                            _ when IsInvitationSelector(native) => IsInvitationSelectorBusy(native),
                            124 => waitForDestinationMap && IsDestinationMapBusy(),
                            135 when abilitySelection != null => ReferenceEquals(loverDateAbilitySelection, abilitySelection) &&
                                abilitySelection.IsCurrent(scenarioDriver?.Runtime) && !abilitySelection.Preparation.PollAbilitySelection(),
                            212 => touchWait != null && IsTouchBusy(),
                            485 => LovePlusLplusTableCommands.IsBusy(runtime),
                            501 => staffRoll?.PollCompletion(runtime) != true,
                            526 => LovePlusFreeTimeAcknowledgementCommands.PollRegistered526(runtime),
                            _ when LovePlusFoodInputSession.UsesRegisteredWait(native) =>
                                LovePlusFoodInputSession.IsRegisteredWaitPending(runtime, native, foodInput),
                            562 => foodKvs?.IsPending == true,
                            564 => LovePlusFoodDrawCommands.IsInitializationPending(runtime),
                            569 => LovePlusFoodDrawCommands.IsFoodsetLoadPending(runtime),
                            661 => LovePlusFoodDrawCommands.IsFoodsetLoadPending(runtime),
                            751 => runtime.MotionStartPending,
                            752 => IsMotionFrameBusy(),
                            816 => orderingMenu != null && !orderingMenu.PollCompletion(),
                            875 => resourceProcess?.HasInteractionOwner == true &&
                                   (!ReferenceEquals(scenarioDriver?.Runtime, runtime) ||
                                    !ReferenceEquals(runtime.LoverDateStageContext, dateStage) ||
                                    resourceProcess.IsInteractionResourceWaitPending(runtime)),
                            888 => bookMonthOwner?.IsBusy(runtime) == true,
                            949 => photography != null && !photography.IsReady,
                            950 => photography != null && !photography.IsEnded,
                            968 when giftSelection != null => ReferenceEquals(loverGiftSelection, giftSelection) &&
                                giftSelection.IsCurrent(scenarioDriver?.Runtime) && !giftSelection.Selection.Poll(),
                            908 when shopSelection != null => ReferenceEquals(scenarioDriver?.Runtime, runtime) &&
                                shopSelection.OwnsProcess(runtime) && !shopSelection.PollCompletion(),
                            1021 => tutorialPopup?.PollBusy() == true,
                            1022 => PollLoverAllowanceNotice(runtime, allowanceNotice),
                            218 or 239 or 242 or 243 or 260 or 862 or 863 => ReferenceEquals(GetRegisteredLegacySkinship(runtime), legacySkinship) &&
                                                       legacySkinship?.PollRegisteredWait(runtime, native) == true,
                            1042 => legacyCountResources != null &&
                                    ReferenceEquals(GetLegacyCountWindowResources(runtime), legacyCountResources) &&
                                    !legacyCountResources.LegacyCountWindowGroupsReady,
                            474 => screenPresentation?.IsMiniDreamPending(runtime) == true,
                            1123 or 1124 or 1129 => travelDream?.IsRegisteredWaitPending(native) == true,
                            1132 => travelCredits?.IsPending(runtime) == true,
                            1160 => background?.IsBackgroundOffsetPending == true,
                            _ when IsRenewalInterludeCommand(native) =>
                                ReferenceEquals(loverRenewalParent, runtime) && renewalInterludeCommand == native,
                            _ when native == taskNative => taskPending?.Invoke() == true,
                            _ => false
                        };
                    }
                    return busy;
                }, includePresentationFallback: !onlyScopedCommands);
            }
            return AllPresentationBarrier.CreateWaitTicket();
        }

        // Original completion predicate 0x3ec80c reports audio stop commands
        // complete immediately; their fades continue independently of scene waits.
        private ScenarioAllPresentationBarrier AllPresentationBarrier =>
            allPresentationBarrier ?? (allPresentationBarrier = CreatePresentationBarrier(true));
        private ScenarioAllPresentationBarrier renewalVoicePresentationBarrier;
        private ScenarioAllPresentationBarrier RenewalVoicePresentationBarrier =>
            renewalVoicePresentationBarrier ?? (renewalVoicePresentationBarrier = CreatePresentationBarrier(false));
        private ScenarioAllPresentationBarrier CreatePresentationBarrier(bool includeRenewal) =>
                new ScenarioAllPresentationBarrier(
                    new Func<bool>[]
                    {
                        () => includeRenewal && renewalInterludeCommand != 0,
                        () => lplusPendingScript?.TableLoad != null,
                        () => screenPresentation != null && screenPresentation.IsFading,
                        () => cameraPresentation != null && cameraPresentation.IsScriptTransitioning,
                        () => backgroundPresentation != null &&
                            (backgroundPresentation.IsBackgroundFading ||
                                backgroundPresentation.IsLoading),
                        () => eventSpritePresentation != null &&
                            eventSpritePresentation.IsLoading
                    },
                    new Func<bool>[]
                    {
                        () => scenarioFashionSession != null &&
                            scenarioFashionSession.IsAppearanceLoading
                    },
                    PortableAppearanceWaitBudgetSeconds,
                    () => Time.realtimeSinceStartupAsDouble);

        private NativeCommandRegistry CreateScriptBankScenarioCommands(
            SceneDataPresentationCatalog sceneDataCatalog,
            string scriptKey,
            bool isOpeningScene)
        {
            var commands = LovePlusNativeCommands.CreateDefault(
                scenarioPresentation, null, cameraPresentation, backgroundPresentation,
                fashionPresentation, audioPresentation, touchPresentation, screenPresentation,
                sceneDataCatalog,
                eventSpritePresentation,
                CreateScenarioAllWaitTicket,
                eventBackgroundSpritePresentation,
                this,
                createRegisteredMotionWaitTicket: CreateScenarioAllWaitTicket,
                createRegisteredTouchWaitTicket: CreateRegisteredSceneTouchWait,
                createRegisteredTimerWaitTicket: CreateRegisteredTimerWait,
                characterItems: scenarioFashionSession,
                scriptGlobals: scriptGlobalInputs);
            RegisterDemoSeasonCommand(commands);

            if (scriptKey == "t028")
                ConfigureDemoT028Wait(commands);

            if (scriptKey == "p000")
            {
                ConfigureOpeningRoomAndGirl(commands, "script-bank-p000");
                commands.Register(102, context =>
                {
                    return SetOpeningFirstPerson(context);
                }, replace: true);
            }

            if (isOpeningScene)
            {
                LovePlusFriendModePortableCommands.Register(
                    commands,
                    null,
                    visible => characterRoot.SetActive(visible),
                    EnsureScriptBankOpeningCharacter,
                    selector =>
                    {
                        Debug.Log($"LOVEPLUS_ANDROID_SPEAKER_PRESENTATION: faceWindow={selector}");
                        OnScenarioFaceWindowRequested(scenarioDriver?.Runtime, activeScenarioState, selector);
                    },
                    detail => Debug.Log("LOVEPLUS_ANDROID_PORTABLE_FRIEND_MODE: " + detail),
                    createAllWaitTicket: CreateScenarioAllWaitTicket,
                    commitFashion: fashionPresentation.Commit,
                    preserveNativeCharacterCommands: true);
            }

            if (eventGalleryReplay)
                LovePlusEventGalleryReplayContext.ConfigureCommands(commands, currentGalleryEntry);
            else
            {
                ConfigureLiveScriptVoiceRecognition(commands);
                ConfigureBookMonthRuntime(commands);
            }
            return commands;
        }

        private static bool IsOpeningScript(string scriptKey) =>
            scriptKey == "p000" || scriptKey == "t000" ||
            scriptKey == "k000" || scriptKey == "a000";

        private static bool TryInferOpeningCharacter(string scriptKey, out int character)
        {
            switch (scriptKey)
            {
                case "t000":
                    character = 0;
                    return true;
                case "k000":
                    character = 1;
                    return true;
                case "a000":
                    character = 2;
                    return true;
                default:
                    character = -1;
                    return false;
            }
        }

        private void ConfigureOpeningRoomAndGirl(NativeCommandRegistry commands, string source)
        {
            var profile = activeOpeningProfile;
            commands.Register(103, context =>
            {
                if (profile == null) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                if (!ReferenceEquals(activeOpeningProfile, profile))
                    throw new InvalidOperationException("The opening room profile has retired.");
                var replay = context.Runtime.LoverScriptProcess?.Replay ?? (eventGalleryReplay ? (byte)2 : (byte)0);
                return profile.WriteNativeRoomStyle(context, replay, style =>
                {
                    backgroundPresentation.ConfigureRoomStyle(style);
                    Debug.Log($"LOVEPLUS_ANDROID_OPENING_STATE: roomStyle={profile.NativeRoomStyle}");
                });
            }, replace: true);
            commands.Register(292, context => ScenarioCommandResult.Completed(
                ResolveOpeningCharacterSelector(context.GameState, source)), replace: true);
        }

        private uint ResolveOpeningCharacterSelector(ScenarioGameState state, string source)
        {
            if (eventGalleryReplay) return checked((uint)currentGalleryEntry.Girl);
            if (activePlayMode == DemoPlayMode.StoryOpening)
            {
                var selected = LovePlusOpeningProfileState.SelectOpeningCharacter(state, persistentSession.Progression.LoverMode);
                if (selected < OpeningCharacterResources.Length && activeOpeningProfile.Character != (int)selected)
                    ConfigureOpeningCharacter((int)selected);
                return selected;
            }
            var character = activeOpeningProfile != null
                ? activeOpeningProfile.Character
                : 0;
            if (selectedScene != null && selectedScene.OpeningCharacter >= 0)
            {
                character = selectedScene.OpeningCharacter;
            }
            character = Mathf.Clamp(character, 0, OpeningCharacterResources.Length - 1);
            if (activeOpeningProfile != null && activeOpeningProfile.Character != character)
            {
                ConfigureOpeningCharacter(character);
            }
            Debug.Log(
                "LOVEPLUS_ANDROID_ADAPTATION: " +
                $"selectOpeningCharacter(292) => {character} from {source} without host choice UI");
            return checked((uint)character);
        }

        private void EnsureScriptBankOpeningCharacter(uint character, string command)
        {
            if (character >= OpeningCharacterResources.Length)
            {
                Debug.LogWarning(
                    $"LOVEPLUS_DEMO_SCRIPT_BANK_CHARACTER_IGNORED: command={command}, girl={character}");
                return;
            }

            var wasVisible = characterRoot.activeSelf;
            if (activeOpeningProfile.Character != character)
            {
                ConfigureOpeningCharacter(checked((int)character));
                characterRoot.SetActive(wasVisible);
                Debug.Log(
                    "LOVEPLUS_DEMO_SCRIPT_BANK_CHARACTER_SWITCH: " +
                    $"command={command}, girl={character}");
            }
        }

        private Task<T> PrepareCatalog<T>(string path, Func<string, T> parse)
        {
            if (!synchronousLoading) return LovePlusCatalogPreparation.ReadResourceAsync(path, parse);
            var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>(path);
            if (asset == null) throw new InvalidDataException("Required catalog is missing: " + path);
            return Task.FromResult(parse(asset.text));
        }

        private async Task<LovePlusTitlePresentationPack> PrepareTitlePackAsync()
        {
            try
            {
                return await PrepareCatalog("LovePlusDemo/Runtime/title_presentation_pack_v1",
                    JsonConvert.DeserializeObject<LovePlusTitlePresentationPack>);
            }
            catch (Exception exception) when (exception is InvalidDataException || exception is JsonException)
            {
                // Keep the existing fallback artwork when this optional pack is absent.
                Debug.LogWarning("LOVEPLUS_TITLE_BCLAN_FALLBACK: " + exception.Message);
                return null;
            }
        }

        private IEnumerator ConfigureScenarioPresentationCoroutine(
            LovePlusPresentationDocument loadedPresentation,
            LovePlusFashionDocument loadedFashion,
            LovePlusCameraPresetDocument cameraDatabase,
            LovePlusBackgroundDocument backgroundDatabase,
            LovePlusEventSpriteDocument eventSpriteDatabase,
            LovePlusAudioDocument audioDatabase)
        {
            if (characterPresentation == null)
            {
                throw new InvalidOperationException(
                    "The staged Manaka character presentation controller is missing.");
            }
            presentationDatabase = loadedPresentation ??
                throw new InvalidOperationException(
                    "The LovePlus presentation database was not loaded.");
            characterPresentation.SetDatabase(presentationDatabase);
            if (!synchronousLoading) yield return null;

            fashionDatabase = loadedFashion ??
                throw new InvalidOperationException(
                    "The external LovePlus fashion database was not loaded.");
            fashionPresentation = gameObject.AddComponent<LovePlusFashionPresentationController>();
            fashionPresentation.Initialize(fashionDatabase);
            fashionPresentation.ItemVisualStateRequested +=
                OnFashionItemVisualStateRequested;
            EnsureScenarioFashionSession();
            fashionPresentation.BindPresentBoxPresentation(
                visible =>
                {
                    if (IsExternalFashionSurfaceActive()) scenarioFashionSession?.SetPresentBoxVisible(visible);
                },
                girl => IsExternalFashionSurfaceActive() && scenarioFashionSession?.IsPresentBoxVisible(girl) == true);
            fashionPresentation.FashionCommitted += OnFashionCommitted;
            fashionPresentation.AppearanceChanged += OnFashionAppearanceChanged;
            if (!synchronousLoading) yield return null;

            if (worldCamera == null || originalCharacterCoordinateRoot == null)
                throw new InvalidOperationException("The character camera or coordinate root is missing.");
            cameraPresentation = gameObject.AddComponent<LovePlusCameraPresentationController>();
            cameraPresentation.Initialize(
                worldCamera,
                originalCharacterCoordinateRoot,
                cameraDatabase,
                characterPresentation.MotionCharacterAxis);
            cameraPresentation.ConfigureCharacterPresentationReadiness(() =>
                LovePlusCameraPresentationController
                    .CharacterPresentationReadyForCameraMove(
                        scenarioFashionSession?.IsActive == true,
                        characterRoot != null && characterRoot.activeSelf,
                        scenarioFashionSession?.IsAppearanceLoading == true,
                        scenarioFashionSession?.HasVisiblePublishedAppearance == true));

            dynamicBackgroundPresentation =
                gameObject.AddComponent<LovePlusDynamicBackgroundPresentationController>();
            dynamicBackgroundPresentation.Initialize(
                worldCamera,
                originalCharacterCoordinateRoot,
                startupContentScan?.Status == TaskStatus.RanToCompletion ? startupContentScan.Result : null,
                importBudget);
            dynamicBackgroundPresentation.BindCurrentCameraSelector(() =>
                unchecked((short)cameraPresentation.CurrentSelector));
            backgroundResourcePreparation = dynamicBackgroundPresentation.PrepareResourcesAsync(synchronousLoading);
            if (!synchronousLoading) yield return null;
            cameraPresentation.ConfigureNativeXReflection(() =>
                dynamicBackgroundPresentation.ReflectNativeCameraX);
            GameObject streetActor = null;
            Transform streetActorHead = null;
            cameraPresentation.ConfigureStreetFraming(() =>
                dynamicBackgroundPresentation.IsMovingScene &&
                !dynamicBackgroundPresentation.IsScene9MovingScene &&
                dynamicBackgroundPresentation.PresentationVisible &&
                storyPhotographyDriver == null,
                () =>
                {
                    var actor = scenarioFashionSession?.ActiveVisual;
                    if (streetActor != actor)
                    {
                        streetActor = actor;
                        streetActorHead = null;
                        actor?.GetComponent<LovePlusModelIdentity>()?.BoneTransforms().TryGetValue(0x21, out streetActorHead);
                    }
                    return streetActorHead != null ? streetActorHead.position : (Vector3?)null;
                });
            cameraPresentation.ConfigureStoryFraming(() => scenarioSessionActive);
            cameraPresentation.LplusActivityTable = LplusActivityTable;
            cameraPresentation.LplusActivityBed = LplusActivityBed;
            cameraPresentation.ConfigureTableDialogueFraming(() => false);
            cameraPresentation.ConfigureSeatedTableFraming(() =>
            {
                if (backgroundPresentation?.HasVisibleSceneObject != true ||
                    characterRoot == null || !characterRoot.activeInHierarchy ||
                    eventSpritePresentation?.IsVisible == true)
                    return false;
                var background = backgroundPresentation.Current?.Resource.background_id ?? 0u;
                var selector = cameraPresentation.CurrentSelector;
                var route = scenarioDriver?.Runtime?.CurrentScenarioObject?.route?.Key ?? 0UL;
                if (route == 0x01003200d3050000UL && background == 10765u && selector == 95u)
                    return worldCamera.aspect < LovePlusCameraPresentationController.OriginalCharacterScreenAspect;
                return RequiresGeneralSeatedTableFraming(actorShadowGirl, selector, background, worldCamera.aspect);
            }, () =>
            {
                var rearEdge = backgroundPresentation.SceneObjectRearEdge;
                var frontEdge = backgroundPresentation.SceneObjectFrontEdge;
                var sideOffset = 0f;
                if (cameraPresentation.CurrentSelector == 95u &&
                    backgroundPresentation.Current?.Resource.background_id == 10765u)
                {
                    var route = scenarioDriver?.Runtime?.CurrentScenarioObject?.route?.Key ?? 0UL;
                    if (route == 0x01003200d3050000UL) // a050 14, library
                        sideOffset = .37f;
                    else if (route != RinkoLibraryNapRoute && HasRinkoLibraryFraming(route))
                        sideOffset = .565f;
                }
                return (rearEdge, frontEdge, sideOffset);
            });
            backgroundPresentation = gameObject.AddComponent<LovePlusBackgroundPresentationController>();
            backgroundPresentation.Initialize(
                worldCamera,
                backgroundDatabase,
                dynamicBackgroundPresentation);
            backgroundPresentation.BindSeatedRoomCamera(HasSeatedRoomCamera);
            backgroundPresentation.BindSeatedTableViewportShift(() =>
                cameraPresentation != null ? cameraPresentation.AppliedSeatedTableViewportShift : Vector2.zero);
            backgroundPresentation.BindCameraSubjectDistance(() =>
                cameraPresentation != null && loverPhotography == null && storyPhotographyDriver == null
                    ? cameraPresentation.EffectiveSubjectDistanceCentimeters
                    : 0f);
            backgroundPresentation.BindPhotographyBackdropScale(() =>
                cameraPresentation != null ? cameraPresentation.PhotographyBackdropScale : 1f);
            cameraPresentation.PoseRendered += backgroundPresentation.RefreshViewport;
            backgroundPresentation.BindBackgroundBlurActor(() =>
            {
                if (!scenarioSessionActive || characterRoot?.activeInHierarchy != true ||
                    eventSpritePresentation?.IsVisible == true) return null;
                return scenarioFashionSession?.HasVisiblePublishedAppearance == true
                    ? scenarioFashionSession.ActiveVisual : characterAvatar?.ActiveVisual;
            });
            backgroundPresentation.BindScriptBackgroundLoading(() => scenarioSessionActive && !synchronousLoading);
            backgroundPresentation.BindSecondaryBackground(safeAreaRoot,
                () => scenarioSessionActive && scenarioTopBarGroup != null &&
                    scenarioTopBarGroup.isActiveAndEnabled && scenarioTopBarGroup.alpha > 0f,
                ScenarioStatusBarHeight);
            if (dialogueHud?.TopBarRoot != null && dialogueHud?.StatusBarRoot != null)
                backgroundPresentation.BindSecondaryBackgroundHudAnchors(
                    (RectTransform)dialogueHud.TopBarRoot.transform,
                    (RectTransform)dialogueHud.StatusBarRoot.transform);
            var sceneContent = startupContentScan?.Status == TaskStatus.RanToCompletion ? startupContentScan.Result : null;
            backgroundPresentation.BindSceneObjects(originalCharacterCoordinateRoot, sceneContent, importBudget,
                root => scenarioFashionSession?.RegisterCharacterSceneSurface(root));
            actorShadow = new LovePlusLplusSceneObjectPresenter(originalCharacterCoordinateRoot, sceneContent, importBudget,
                root => scenarioFashionSession?.RegisterCharacterFloorShadowSurface(root));
            cameraPresentation.ViewportEffectOffsetChanged +=
                backgroundPresentation.SetCameraEffectViewportOffset;
            backgroundPresentation.BindPhotographyScriptClock(() => CurrentLoverScriptTime);
            backgroundPresentation.BindBackgroundClock(CurrentBackgroundClock);
            cameraPresentation.SelectorChanged += backgroundPresentation.SetPhotographyAuxiliaryCamera;
            cameraPresentation.DirectSelectorChanged += backgroundPresentation.ObserveDirectPhotographyCamera;
            worldCamera.cullingMask &= ~(1 << LovePlusBackgroundPresentationController.PhotographyAuxiliaryLayer);
            ConfigureScenarioBackgroundOwner(activeOpeningProfile, useFriendScheduleClock: false);
            if (!synchronousLoading) yield return null;

            eventSpritePresentation =
                gameObject.AddComponent<LovePlusEventSpritePresentationController>();
            eventSpritePresentation.Initialize(
                scenarioArtworkRoot,
                eventSpriteDatabase);
            ConfigureEventSpriteLookup();
            eventSpritePresentation.EventSpriteRequested += OnSpecialGalleryCgRequested;
            eventSpritePresentation.EventSpriteApplied += (resolution, path) =>
            {
                AppendDebugResource(
                    $"EventSprite 0x{resolution.RequestedSelector:x4} " +
                    $"girl={resolution.Girl} {resolution.Asset}");
            };
            eventSpritePresentation.EventSpriteUnavailable += (selector, girl, reason) =>
            {
                AppendDebugResource(
                    $"EventSprite missing 0x{selector:x4} girl={girl} {reason}",
                    true);
            };
            eventSpritePresentation.EventSpriteCleared += () =>
                AppendDebugResource("EventSprite cleared");
            eventSpritePresentation.EventSpriteChanging += HideScenarioDialogue;

            eventBackgroundSpritePresentation = gameObject.AddComponent<
                LovePlusEventBackgroundSpritePresentationController>();
            eventBackgroundSpritePresentation.Initialize(scenarioArtworkRoot);
            eventBackgroundSpritePresentation.EventBackgroundSpriteStarted +=
                (selector, texture) => AppendDebugResource(
                    $"EventBgSprite {selector} {texture}");
            eventBackgroundSpritePresentation.EventBackgroundSpriteEnded += () =>
                AppendDebugResource("EventBgSprite cleared");
            if (!synchronousLoading) yield return null;

            audioPresentation = gameObject.AddComponent<UnityScenarioAudioSink>();
            audioPresentation.Initialize(audioDatabase, dialogueAudioSource);
            ApplyGameSettings();
            audioPresentation.PlaybackStarted += (bus, entry) =>
            {
                Debug.Log($"LOVEPLUS_ORIGINAL_AUDIO: bus={bus}, selector={entry.selector_hex}, name={entry.name}");
                AppendDebugResource($"Audio {bus} {entry.selector_hex} {entry.name}");
            };
            audioPresentation.PlaybackUnavailable += (bus, selector, reason) =>
            {
                Debug.LogWarning(
                    $"LOVEPLUS_ORIGINAL_AUDIO_UNAVAILABLE: bus={bus}, selector=0x{selector:x8}, reason={reason}");
                AppendDebugResource($"Audio missing {bus} 0x{selector:x8} {reason}", true);
            };
            StartAndroidAudioProbeIfRequested();
            touchPresentation = gameObject.AddComponent<UnityScenarioTouchSink>();
            touchPresentation.ConfigureHitResolver(ResolveScenarioTouchRegion);
            ConfigureScenarioTouchInput();
            touchPresentation.TouchIconChanged += selector =>
            {
                Debug.Log($"LOVEPLUS_ORIGINAL_TOUCH_ICON: selector={selector}");
                AppendDebugResource($"TouchIcon selector={selector}");
            };
            touchPresentation.TouchWaitCompleted += status =>
            {
                Debug.Log($"LOVEPLUS_ORIGINAL_TOUCH_COMPLETE: status={status}");
                AppendDebugResource($"Touch complete status={status}");
                ObserveScenarioTouchCompletedForChrome(status);
            };
            screenPresentation = gameObject.AddComponent<UnityScenarioScreenSink>();
            // Place the scenario fade overlay above Dialogue UI (and below Replay Controls)
            // so full-screen fadeout/fadein transitions cover Top Bar, Bottom Bar, and 3D/2D
            // artwork together; static post-fadeout narration temporarily moves it behind Dialogue UI.
            screenPresentation.Initialize(canvas, ScenarioFadeOverlayCeiling);
            screenPresentation.BindRevealReadiness(() => scenarioSessionActive &&
                (backgroundPresentation.IsLoading || backgroundPresentation.IsBackgroundFading ||
                 backgroundPresentation.IsSceneObjectLoading ||
                 eventSpritePresentation.IsLoading ||
                 scenarioFashionSession?.IsAppearanceLoading == true ||
                 (characterRoot != null && characterRoot.activeInHierarchy && IsExternalFashionSurfaceActive() &&
                  scenarioFashionSession != null &&
                  (scenarioFashionSession.IsMotionStartPending ||
                   (scenarioFashionSession.HasLoadedExternalModel && !scenarioFashionSession.IsModelTaskReady)))));
            startupSequence.BindScenarioFade(() => eventGalleryEntryCover != null || friendScheduleTransitionActive ||
                LoverScheduleTransitionActive ||
                screenPresentation.IsFading || screenPresentation.OverlayAlpha > 0f ||
                scenarioSessionActive && scenarioLoadingHold == null &&
                (backgroundPresentation.HasPublishedBackground || eventSpritePresentation.IsVisible ||
                 scenarioFashionSession?.HasVisiblePublishedAppearance == true));
            screenPresentation.ConfigureMiniDreamRoot(scenarioArtworkRoot);
            screenPresentation.MiniDreamRetired += () => scenarioPresentation?.SetForceAutoMessage(false);
            screenPresentation.FadeCovered += HideScenarioDialogue;
            screenPresentation.FadeRequested += (fadeOut, mode, duration) =>
            {
                if (postFadeDialogueOverlayActive && !fadeOut &&
                    scenarioDriver?.Runtime?.PendingTicket?.Kind is not (ScenarioTicketKind.Dialogue or ScenarioTicketKind.Choice))
                {
                    HideScenarioDialogue();
                }
                else
                {
                    SetPostFadeDialogueOverlayActive(false);
                }
                Debug.Log(
                    $"LOVEPLUS_ORIGINAL_FADE: out={fadeOut}, mode={mode}, durationMs={duration}");
                AppendDebugResource($"Fade out={fadeOut} mode={mode} {duration}ms");
            };

            scenarioPresentation = gameObject.AddComponent<UnityScenarioPresentationSink>();
            scenarioPresentation.NativeGyroPresentationOwner = ReadNativeGyroCamera;
            scenarioPresentation.Initialize(
                dialogueAudioSource,
                dialogueRoot,
                dialogueSpeakerText,
                dialogueLineText,
                dialogueOptionsRoot,
                null,
                "LovePlusDemo/Audio/voice_");
            scenarioPresentation.ConfigureMessageVisibilityRoots(dialogueMessageVisibilityRoots);
            externalVoiceLoader = GetComponent<LovePlusExternalScenarioVoiceLoader>() ??
                gameObject.AddComponent<LovePlusExternalScenarioVoiceLoader>();
            externalVoiceLoader.Initialize(scenarioPresentation);
            scenarioPresentation.ForceAutoMessageChanged += enabled => dialoguePresenter?.SetForceAutoMessage(enabled);
            scenarioPresentation.FaceWindowRequested += OnScenarioFaceWindowRequested;
            scenarioPresentation.DialogueRequested += OnScenarioDialogueRequested;
            scenarioPresentation.ChoicesRequested += OnScenarioChoicesRequested;
            scenarioPresentation.VoiceRequested += voiceId =>
            {
                Debug.Log($"LOVEPLUS_ORIGINAL_VOICE: {voiceId:D6}");
                AppendDebugResource($"Voice {voiceId:D6}");
            };
            scenarioPresentation.MotionRequested += (selector, queued) =>
            {
                AppendDebugResource($"Motion 0x{selector:x8} queued={queued}");
                if (scenarioFashionSession?.IsActive == true)
                {
                    scenarioFashionSession.PlayMotion(selector, queued);
                }
                else characterPresentation.RequestMotion(selector, queued);
            };
            characterPresentation.NativeBodyMotionStarted += motion =>
            {
                if (scenarioFashionSession?.IsActive != true)
                    scenarioDriver?.Runtime?.ObserveNativeMotionStart(motion);
            };
            scenarioPresentation.NativeMainMotionRequested += (process, selector, arguments, force) =>
            {
                AppendDebugResource($"Motion 0x{selector:x8} force={force}");
                if (scenarioFashionSession?.IsActive == true)
                    scenarioFashionSession.PlayScriptMotion(process, selector, arguments, force);
                else characterPresentation.RequestScriptMotion(process, selector, arguments, force);
            };
            scenarioPresentation.MotionCommandRequested += (selector, queued, arguments) =>
            {
                AppendDebugResource($"Motion 0x{selector:x8} queued={queued}");
                Debug.Log(
                    $"LOVEPLUS_ORIGINAL_MOTION_ABI: selector={selector}, queued={queued}, " +
                    $"arguments=[{string.Join(",", arguments)}]");
                if (scenarioFashionSession?.IsActive == true)
                {
                    scenarioFashionSession.PlayMotion(
                        selector,
                        queued,
                        arguments);
                }
                else characterPresentation.RequestMotion(selector, queued, arguments);
            };
            scenarioPresentation.MotionQueueRequested += (selector, arguments) =>
            {
                AppendDebugResource($"Motion queue 0x{selector:x8}");
                if (scenarioFashionSession?.IsActive == true)
                    scenarioFashionSession.EnqueueMotion(selector, arguments);
                else characterPresentation.EnqueueMotion(selector, arguments);
            };
            scenarioPresentation.FaceCommandRequested += command =>
            {
                AppendDebugResource($"Face 0x{command.Selector:x8} queued={command.Queued} delay={command.DelayMilliseconds} strength={command.StrengthPercent}");
                if (scenarioFashionSession?.IsActive == true)
                {
                    scenarioFashionSession.ApplyFace(command);
                }
                else characterPresentation.RequestFace(command);
            };
            scenarioPresentation.FaceColorUnlockRequested += () =>
            {
                if (scenarioFashionSession?.IsActive == true)
                {
                    if (scenarioFashionSession.HasLoadedExternalModel) scenarioFashionSession.UnlockFaceColor();
                }
                else if (characterPresentation.HasBoundPresentationModel)
                    characterPresentation.GazeState.FaceColor.UnlockStrength();
            };
            scenarioPresentation.CharacterVisibleRequested += (visible, arguments) =>
            {
                if (visible && arguments.Count > 0)
                {
                    var storyGirl = arguments[arguments.Count - 1];
                    actorShadowGirl = checked((int)storyGirl);
                    backgroundPresentation.SetSceneObjectGirl(checked((int)storyGirl),
                        eventGalleryReplay && currentGalleryEntry?.Kind == LovePlusEventGalleryKind.Memory);
                    var presentationAxis =
                        LovePlusCharacterAxes.PresentationAxisFromStoryGirl(
                            storyGirl);
                    if (characterPresentation.MotionCharacterAxis !=
                        presentationAxis)
                    {
                        characterPresentation.MotionCharacterAxis =
                            presentationAxis;
                        characterPresentation.MotionModelVariantAxis = 0;
                        if (cameraPresentation != null)
                        {
                            cameraPresentation.CharacterAxis = presentationAxis;
                        }
                        // The external session owns the complete visual while
                        // loading/loaded. Rebuilding its hidden fallback here
                        // synchronously loads a second, unused character.
                        // Embedded-only and unavailable-content paths retain
                        // their existing visual switch.
                        if (!IsExternalFashionSurfaceActive() || scenarioFashionSession == null ||
                            !scenarioFashionSession.ExternalContentReady)
                            SwitchCharacterVisual(
                                OpeningCharacterResources[checked((int)storyGirl)]);
                        Debug.Log(
                            "LOVEPLUS_ON_CHARACTER_SWITCH: " +
                            $"storyGirl={storyGirl}, " +
                            $"presentationAxis={presentationAxis}, " +
                            $"resource={OpeningCharacterResources[checked((int)storyGirl)]}");
                    }
                    OnFashionItemVisualStateRequested(
                        fashionPresentation.CaptureItemVisualState(
                            storyGirl));
                }
                if (!visible)
                {
                    // Native 0x3ec0a0 -> 0x3ec154: [ScriptProcess + 0x258] = -1, SetHeroine(-1).
                    activeScriptStatusGirl = -1;
                    scriptHidStatusGirl = true;
                    characterRoot.SetActive(false);
                    backgroundPresentation.SetSceneObjectGirl(-1);
                    scenarioFashionSession?.RetireScriptActor();
                    characterPresentation.RetireItemPoses();
                }
                else
                {
                    // Native 0x3ebb1c -> 0x3ec01c: [ScriptProcess + 0x258] = girl, SetHeroine(girl).
                    if (arguments.Count > 0)
                        activeScriptStatusGirl = checked((int)arguments[arguments.Count - 1]);
                    else if (scenarioFashionSession?.IsActive == true)
                        activeScriptStatusGirl = scenarioFashionSession.SelectedStoryGirl;
                    else
                        activeScriptStatusGirl = actorShadowGirl;
                    scriptHidStatusGirl = false;
                    scenarioFashionSession?.BeginScriptFirstMotionGate();
                    characterRoot.SetActive(true);
                    if (scenarioFashionSession?.IsActive == true)
                    {
                        scenarioFashionSession.SetVisible(true);
                    }
                }
                RefreshScenarioStatusVisibilityIfChanged();
                Debug.Log(
                    $"LOVEPLUS_CHARACTER_VISIBILITY: visible={visible}, " +
                    $"arguments=[{string.Join(",", arguments)}]");
            };
            scenarioPresentation.MotionRegionControlRequested +=
                (region, arguments) =>
                {
                    if (IsExternalFashionSurfaceActive() && scenarioFashionSession?.IsActive == true)
                        scenarioFashionSession.SetMotionRegionControl(region, arguments);
                    else characterPresentation.SetMotionRegionControl(region, arguments);
                };
            scenarioPresentation.FaceTowardCameraRequested +=
                (enabled, delay) =>
                {
                    if (!IsExternalFashionSurfaceActive()) characterPresentation.SetFaceTowardCamera(enabled, delay);
                    else if (scenarioFashionSession?.IsActive == true) scenarioFashionSession.SetFaceTowardCamera(enabled, delay);
                };
            scenarioPresentation.EyesTowardCameraRequested +=
                (enabled, delay) =>
                {
                    if (!IsExternalFashionSurfaceActive()) characterPresentation.SetEyesTowardCamera(enabled, delay);
                    else if (scenarioFashionSession?.IsActive == true) scenarioFashionSession.SetEyesTowardCamera(enabled, delay);
                };
            LovePlusCharacterPresentationController CurrentScriptFaceOwner() =>
                IsExternalFashionSurfaceActive() ? scenarioFashionSession?.ActivePresentation : characterPresentation;
            scenarioPresentation.EyeDirectionRequested += direction =>
                CurrentScriptFaceOwner()?.SetScriptEyeDirection(direction);
            scenarioPresentation.MouthConfigurationRequested += arguments =>
            {
                if (arguments.Count == 3)
                    CurrentScriptFaceOwner()?.SetScriptMouthOpenType(unchecked((int)arguments[2]),
                        unchecked((int)arguments[1]), unchecked((int)arguments[0]));
            };
            scenarioPresentation.MotionCompletionResolver = IsScenarioMotionWaitComplete;
            scenarioPresentation.BackgroundRequested += selector =>
            {
                Debug.Log($"LOVEPLUS_ORIGINAL_BACKGROUND_SELECTOR: {selector}");
                AppendDebugResource($"Background selector={selector}");
            };
            Debug.Log(
                $"LOVEPLUS_PRESENTATION_DATABASE_BOUND: motions={presentationDatabase.motion_selectors.Length}, " +
                $"faces={presentationDatabase.face_presets.Length}, cameras={cameraDatabase.entries.Length}, " +
                $"backgrounds={backgroundDatabase.selection_rows.Length}, " +
                $"eventSprites={eventSpriteDatabase.rows.Length}, " +
                $"audioSelectors={audioDatabase.entries.Length}, " +
                $"fashionSelectors={fashionDatabase.resources.Length}, " +
                $"characterAxis={characterPresentation.MotionCharacterAxis}, " +
                $"modelVariantAxis={characterPresentation.MotionModelVariantAxis}");
            var lipSync = gameObject.AddComponent<LovePlusVoiceLipSync>();
            lipSync.Initialize(
                dialogueAudioSource,
                characterPresentation,
                scenarioFashionSession);
            audioPresentation.LipSyncChanged += lipSync.SetEnabled;
            scenarioPresentation.VoiceStarted += lipSync.StartVoice;
        }

        private IScenarioMotionWaitOwner GetScenarioMotionWaitOwner() =>
            IsExternalFashionSurfaceActive() && scenarioFashionSession?.IsActive == true
                ? (IScenarioMotionWaitOwner)scenarioFashionSession : characterPresentation;

        private bool IsScenarioMotionWaitComplete(ScenarioAsyncTicket ticket) =>
            ScenarioMotionWaitRules.IsComplete(ticket, GetScenarioMotionWaitOwner());

        private static LovePlusPerformanceLibrary LoadExternalPerformanceLibrary(
            LovePlusContentScanResult scan)
        {
            if (scan.Status != LovePlusContentScanStatus.Available)
            {
                throw new InvalidOperationException(
                    "LovePlus 外置资源不可用，Fashion 不允许回退到 APK Resources: " +
                    scan.CatalogError);
            }
            if (!LovePlusPerformanceLibrary.TryCreate(
                    scan,
                    out var library,
                    out var error) ||
                library.Fashion == null)
            {
                throw new InvalidOperationException(
                    "LovePlus 外置 performance-debug/Fashion 数据不可用: " + error);
            }
            return library;
        }

        private void StartAndroidAudioProbeIfRequested()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Debug.isDebugBuild)
            {
                return;
            }
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                const string key = "loveplus.audio_selector";
                var selector = intent.Call<int>("getIntExtra", key, -1);
                if (selector < 0)
                {
                    return;
                }
                Debug.Log($"LOVEPLUS_ANDROID_AUDIO_PROBE_REQUEST: selector=0x{selector:x8}");
                audioPresentation.Play(
                    ScenarioAudioBus.SoundEffect,
                    unchecked((uint)selector),
                    new uint[] { 0, unchecked((uint)selector) });
                StartCoroutine(StopAndroidAudioProbe(unchecked((uint)selector)));
            }
#endif
        }

        private IEnumerator StopAndroidAudioProbe(uint selector)
        {
            const float probeWindowSeconds = 3f;
            yield return new WaitForSecondsRealtime(probeWindowSeconds);
            if (audioPresentation == null)
            {
                yield break;
            }
            audioPresentation.Stop(
                ScenarioAudioBus.SoundEffect,
                new uint[] { 0, selector });
            Debug.Log(
                $"LOVEPLUS_ANDROID_AUDIO_PROBE_STOPPED: selector=0x{selector:x8}, " +
                $"windowSeconds={probeWindowSeconds:0}");
        }

        private void OnScenarioChoicesRequested(IReadOnlyList<SceneChoiceCandidate> choices)
        {
            scenarioAdvanceRequested = false;
            SetPostFadeDialogueOverlayActive(IsStaticOpaqueScenarioCover);
            Debug.Log(
                $"LOVEPLUS_ORIGINAL_CHOICES: count={choices.Count}, " +
                $"records={string.Join(",", choices.Select(value => value.RecordId))}");
            if (capsulePlayback != null) { ShowCapsuleChoices(choices); return; }
            if (activePlayMode == DemoPlayMode.LoverArchiveReplay ||
                activePlayMode == DemoPlayMode.LoverTravel && loverTravelSession?.IsReplay == true &&
                loverTravelSession.HasValidRecordedReplayChoice(choices?.Count ?? 0))
            {
                EndScenarioLoadingPresentation();
                return;
            }
            if (ShowLoverQuizChoices(choices))
            {
                EndScenarioLoadingPresentation();
                return;
            }
            dialoguePresenter.ShowScenarioChoices(choices, OnScenarioChoiceSelected);
            EndScenarioLoadingPresentation();
        }

        private void OnScenarioChoiceSelected(int zeroBasedIndex, SceneChoiceCandidate candidate)
        {
            HideLoverQuizQuestion();
            if (scenarioDriver?.Runtime?.Status != ScenarioRuntimeStatus.Suspended ||
                scenarioDriver.Runtime.PendingTicket?.Kind != ScenarioTicketKind.Choice)
            {
                ShowScenarioFailure("Choice UI completed without a pending Scenario choice ticket.");
                return;
            }

            var ticket = scenarioDriver.Runtime.PendingTicket;
            lastScenarioChoice = zeroBasedIndex + 1;
            var encodedResult = ticket.EncodeChoiceIndex(zeroBasedIndex);
            if (candidate.RecordId != null && candidate.RecordId.StartsWith(
                    "android:p000:opening-character:", StringComparison.Ordinal))
            {
                ConfigureOpeningCharacter(zeroBasedIndex);
            }
            Debug.Log(
                $"LOVEPLUS_ORIGINAL_CHOICE_SELECTED: oneBased={lastScenarioChoice}, " +
                $"runtimeValue={encodedResult}, record={candidate.RecordId}, text={candidate.Text}");
            scenarioDriver.ResumePending(encodedResult);
        }

        private void OnScenarioDialogueRequested(SceneDialogueLine line)
        {
            scenarioDialoguePresentationGeneration++;
            scenarioAdvanceRequested = false;
            SetPostFadeDialogueOverlayActive(IsStaticOpaqueScenarioCover);
            Debug.Log(
                $"LOVEPLUS_ORIGINAL_DIALOGUE: object={line.ObjectId}, record={line.RecordId}, " +
                $"speaker={line.Speaker}, voice={line.VoiceId:D6}, text={line.Text}");
            if (ShowLoverQuizQuestion(line))
            {
                EndScenarioLoadingPresentation();
                return;
            }
            Action advance = OnScenarioAdvance;
            if (capsulePlayback != null) advance = CapsuleAdvanceCallback();
            else if (IsDeferredScene) advance = DeferredAdvanceCallback();
            else if (activePlayMode == DemoPlayMode.LoverArchiveReplay) advance = ArchiveReplayAdvanceCallback();
            dialoguePresenter.ShowScenarioLine(line, advance);
            EndScenarioLoadingPresentation();
            TriggerDialogueLookaheadPreload(line);
        }

        private LovePlusExternalScenarioVoiceLoader externalVoiceLoader;
        private ScenarioObjectIr lastLookaheadObject;
        private string lastLookaheadBlock;

        private void TriggerDialogueLookaheadPreload(SceneDialogueLine line)
        {
            if (synchronousLoading) return;
            if (externalVoiceLoader != null && line != null && line.VoiceId > 0)
            {
                externalVoiceLoader.PreloadVoice(line.VoiceId + 1u);
                externalVoiceLoader.PreloadVoice(line.VoiceId + 2u);
            }
            if (scriptBankScan == null || scriptBankCatalog == null) return;
            var runtime = scenarioDriver?.Runtime;
            var currentObject = runtime?.CurrentScenarioObject;
            var currentBlock = runtime?.CurrentBlockLabel;
            if (currentObject == null || string.IsNullOrEmpty(currentBlock)) return;
            if (ReferenceEquals(lastLookaheadObject, currentObject) &&
                string.Equals(lastLookaheadBlock, currentBlock, StringComparison.Ordinal))
                return;
            lastLookaheadObject = currentObject;
            lastLookaheadBlock = currentBlock;
            var scan = scriptBankScan;
            var catalog = scriptBankCatalog;
            _ = Task.Run(() => LovePlusScenarioPlayerLoader.PrepareLookaheadTargets(
                scan, catalog, currentObject, currentBlock));
        }

        private void ConfigureOpeningCharacter(int character)
        {
            activeOpeningProfile.SetCharacter(character);
            var presentationAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl(
                checked((uint)character));
            characterPresentation.MotionCharacterAxis = presentationAxis;
            characterPresentation.MotionModelVariantAxis = 0;
            cameraPresentation.CharacterAxis = presentationAxis;
            fashionPresentation.InitializeCharacter(checked((uint)character));
            SwitchCharacterVisual(OpeningCharacterResources[character]);
            cameraPresentation.SetCamera(0);
            characterRoot.SetActive(false);
            Debug.Log(
                $"LOVEPLUS_ANDROID_OPENING_STATE: storyGirl={character}, " +
                $"presentationAxis={presentationAxis}, " +
                $"resource={OpeningCharacterResources[character]}");
        }

        private void RequireOpeningCharacter(uint character, string command)
        {
            if (character >= OpeningCharacterResources.Length ||
                activeOpeningProfile.Character != character)
            {
                throw new InvalidOperationException(
                    $"{command} requested character {character}, but p000 selected " +
                    $"{activeOpeningProfile.Character}.");
            }
        }

        private void OnScenarioAdvance()
        {
            if (storyPhotographyDriver != null || ordinaryTouchEntryTicket != null) return;
            if (TryDismissLoverAllowanceNotice()) return;
            dialoguePresenter.StopScenarioVoice();
            scenarioPresentation.StopVoiceSequence();
            scenarioAdvanceRequested = true;
            var runtime = scenarioDriver?.Runtime;
            if (runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue)
            {
                var presentationGeneration = scenarioDialoguePresentationGeneration;
                scenarioDriver.ResumePending();
                if (ReferenceEquals(scenarioDriver?.Runtime, runtime) &&
                    presentationGeneration == scenarioDialoguePresentationGeneration &&
                    runtime.Status == ScenarioRuntimeStatus.Suspended &&
                    runtime.PendingTicket?.Kind != ScenarioTicketKind.Choice &&
                    runtime.PendingTicket?.Label != StoryRecoveryResponseTicket)
                    dialoguePresenter.FadeAdvancedScenarioLine();
                if (dialoguePresenter.AutomaticMessageAdvanceEnabled &&
                    presentationGeneration == scenarioDialoguePresentationGeneration &&
                    scenarioDriver?.Runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                    scenarioDriver.Runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue &&
                    !ReferenceEquals(scenarioDriver.Runtime.PendingTicket, loverAllowanceNoticeTicket) &&
                    scenarioSilentAutoAdvanceCoroutine == null)
                {
                    scenarioSilentAutoAdvanceCoroutine =
                        StartCoroutine(AutoAdvanceSilentScenarioDialogue());
                }
                return;
            }
            if (scenarioRuntimeCompleted)
            {
                HideScenarioDialogue();
                OnDialogueFinished();
            }
        }

        private IEnumerator AutoAdvanceSilentScenarioDialogue()
        {
            // code.bin can issue consecutive Dialogue tickets for one DBIN2
            // presentation record. Only the first owns visible text; AUTO must
            // still acknowledge the following silent tickets.
            yield return null;
            scenarioSilentAutoAdvanceCoroutine = null;
            if (dialoguePresenter != null && dialoguePresenter.AutomaticMessageAdvanceEnabled &&
                scenarioDriver?.Runtime?.Status == ScenarioRuntimeStatus.Suspended &&
                scenarioDriver.Runtime.PendingTicket?.Kind == ScenarioTicketKind.Dialogue)
            {
                OnScenarioAdvance();
            }
        }

        private void OnScenarioSuspended(ScenarioAsyncTicket ticket)
        {
            if (ticket.Label != LovePlusTravelDreamSession.GamePollFrameLabel)
                Debug.Log($"LOVEPLUS_ORIGINAL_SCENARIO_SUSPENDED: {ticket}");
            if (screenPresentation?.HasRetainedBoundaryCover == true &&
                (ticket.Kind == ScenarioTicketKind.Dialogue || ticket.Kind == ScenarioTicketKind.Choice ||
                 ticket.Label == LovePlusTravelDreamSession.GamePollFrameLabel))
            {
                screenPresentation.Fade(false, screenPresentation.LastFadeMode, 550u);
            }
            if (TryHandleScriptVoiceRecognitionTicket(ticket))
                return;
            if (activePlayMode == DemoPlayMode.LoverArchiveReplay && HasLoverArchiveReplay &&
                ticket.Kind == ScenarioTicketKind.Choice)
                StartCoroutine(ResumeLoverArchiveChoice(ticket, scenarioDriver.Runtime, loverArchiveDate, loverArchiveEvent));
            else if (activePlayMode == DemoPlayMode.LoverTravel && loverTravelSession?.IsReplay == true &&
                ticket.Kind == ScenarioTicketKind.Choice &&
                loverTravelSession.HasValidRecordedReplayChoice(checked((int)ticket.Payload)))
                StartCoroutine(ResumeTravelReplayChoice(ticket, scenarioDriver.Runtime, loverTravelSession));
        }

        private void OnScenarioCompleted(uint returnValue)
        {
            RetireScenarioStaffRoll();
            if (FinishWeatherDebugTest()) return;
            if (FinishMyroomDebugTest()) return;
            if (activePlayMode != DemoPlayMode.LoverTravel && FinishVoiceBlowDebugTest()) return;
            if (TryCompleteLoverDeferred()) return;
            if (TryCompleteLoverArchiveReplay()) return;
            if (TryCompleteCallingDate()) return;
            if (TryCompleteDokodemoDate()) return;
            if (TryCompleteTravel()) return;
            if (TryCompleteSkip()) return;
            if (TryCompleteLoverDate()) return;
            if (TryCompleteLoverTelephone(returnValue)) return;
            if (TryCompleteLoverQuiz(returnValue)) return;
            if (TryCompleteLoverShop(returnValue)) return;
            if (!scenarioSessionActive)
            {
                return;
            }

            CompleteLoverYouthReturn();
            try { CommitLoverItemRuntime(); CommitPlayerActiveRuntime(); }
            catch (Exception exception) { OnScenarioFaulted(exception); return; }
            scenarioRuntimeCompleted = true;
            scenarioRunSucceeded = true;
            EndScenarioLoadingPresentation();
            Debug.Log($"LOVEPLUS_ORIGINAL_SCENARIO_COMPLETE: return={returnValue}");
            if (activePlayMode == DemoPlayMode.ScriptBankReplay &&
                !scenarioAdvanceRequested && !eventGalleryReplay)
            {
                dialoguePresenter.ShowScenarioLine(
                    new SceneDialogueLine
                    {
                        Speaker = "脚本执行",
                        Text =
                            "该剧情段没有产生可显示的台词，执行完毕。\n" +
                            $"返回值：{returnValue}"
                    },
                    OnScenarioAdvance);
                Debug.Log(
                    "LOVEPLUS_SCRIPT_BANK_IMMEDIATE_COMPLETION: " +
                    $"activity={selectedActivity}, return={returnValue}");
                return;
            }
            if (activePlayMode != DemoPlayMode.ScriptBankReplay &&
                selectedScene.ShowChoiceDebugResult)
            {
                var encodedResult = scenarioDriver.Runtime.GameState.ReadU8Flag(0x04000219);
                var resetFlag = scenarioDriver.Runtime.GameState.ReadU8Flag(0x04000218);
                Debug.Log(
                    $"LOVEPLUS_ORIGINAL_CHOICE_WRITEBACK: argument[0]={lastScenarioChoice}, " +
                    $"u8[0x04000219]={encodedResult}, u8[0x04000218]={resetFlag}");
                scenarioAdvanceRequested = false;
                dialoguePresenter.ShowScenarioLine(
                    new SceneDialogueLine
                    {
                        Speaker = "脚本分支结果",
                        Text =
                            $"argument[0] = {lastScenarioChoice}\n" +
                            $"flag[0x219] = {encodedResult}, flag[0x218] = {resetFlag}"
                    },
                    OnScenarioAdvance);
                return;
            }
            // A scheduled script can reach END without ever presenting a line to advance.
            if (scenarioAdvanceRequested || eventGalleryReplay ||
                (activePlayMode == DemoPlayMode.ScheduledEvent && !dialoguePresenter.HasScenarioLine))
            {
                OnDialogueFinished();
            }
        }

        private void OnScenarioFaulted(Exception exception)
        {
            if (scenarioSessionActive)
            {
                scenarioDriver?.Runtime?.ReportExternalFailure(exception ??
                    new InvalidOperationException("Unknown ScenarioRuntime fault."));
                ShowScenarioFailure(exception?.ToString() ?? "Unknown ScenarioRuntime fault.");
            }
        }

        private void ShowScenarioFailure(string detail)
        {
            if (FinishDateBenchmarkIfActive(detail)) return;
            if (FinishWeatherDebugTest(detail)) return;
            if (FinishDateTravelDebugTest(detail)) return;
            if (FinishTravelDreamDebugTest(detail)) return;
            if (FinishVoiceBlowDebugTest(detail)) return;
            if (IsMyroomDebugTest)
            {
                Debug.LogWarning("LOVEPLUS_MYROOM_DEBUG_TEST_FAILED: " + detail);
                if (myroomDebugInteractionExit != null)
                {
                    var girl = persistentSession.Progression.LoverMode.GirlId;
                    scenarioDriver?.SetPaused(true);
                    loverRenewalInput?.End();
                    ShowMyroomInteractionRetry("测试剧情发生异常。要重新载入并再试一次吗？",
                        () => { FinishMyroomDebugTest(); StartInteractionTest(girl); });
                    return;
                }
                FinishMyroomDebugTest("测试剧情未能完成。");
                return;
            }
            if (capsulePlayback != null)
            {
                FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.PreparationFailure, new InvalidOperationException(detail));
                return;
            }
            if (scenarioRuntimeCompleted && !scenarioRunSucceeded &&
                scenarioDriver?.Runtime?.Status == ScenarioRuntimeStatus.Faulted) return;
            // A renderer/input callback can fail outside Runtime.Run. Stop its
            // pending ticket before disposing owners and restoring the checkpoint.
            scenarioDriver?.Runtime?.ReportExternalFailure(new InvalidOperationException(detail));
            RetireScenarioStaffRoll();
            RetireTutorialPopup();
            RetireStoryPhotography();
            StopLoverPhotography();
            if (AbortLoverDeferred(detail)) return;
            if (AbortLoverArchiveReplay(detail)) return;
            if (AbortCallingDate(detail)) return;
            if (AbortDokodemoDate(detail)) return;
            if (AbortTravel(detail)) return;
            if (AbortSkip(detail)) return;
            if (AbortLoverDate(detail)) return;
            if (AbortLoverTelephone(detail)) return;
            if (activePlayMode == DemoPlayMode.LoverShop || activePlayMode == DemoPlayMode.LoverQuiz)
            {
                loverShopTransaction = null;
                loverQuizTransaction = null;
                StopOriginalScenario();
                ShowLoverHome();
                loverHomeStatus.text = "这次活动未能完成，请重试。";
                Debug.LogError("LOVEPLUS_LOVER_ACTIVITY_FAILED: " + detail);
                return;
            }
            if (eventGalleryReplay)
            {
                ReturnToEventGallery();
                eventGalleryUi.ShowError("这段回忆播放失败，请重试。");
                Debug.LogError("LOVEPLUS_ORIGINAL_SCENARIO_FAULT: " + detail);
                return;
            }
            scenarioRuntimeCompleted = true;
            scenarioRunSucceeded = false;
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Faulted,
                "Scenario failure: " + detail);
            if (activePlayMode == DemoPlayMode.ScheduledEvent &&
                persistentSession.HasScheduledEventCheckpoint)
            {
                //Release input, resources and voice callbacks before rollback
                //replaces the state roots they captured.
                DisposeLoverRenewalSkinship();
                AbortScheduledScriptAtBoundary(detail);
            }
            else
                persistentSession.AbortEvent();
            ResetPortableScreenBoundary("scenario-failure");
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(true);
            roomRoot.SetActive(false);
            RefreshScenarioDebugPanel();
            SetScenarioHud("运行时错误", "ERROR");
            dialogueSpeakerText.text = "运行时错误";
            dialogueLineText.text = "无法执行原始场景，请检查日志。";
            dialogueAdvanceButton.interactable = true;
            dialoguePresenter.ShowScenarioLine(
                new SceneDialogueLine { Speaker = "运行时错误", Text = dialogueLineText.text },
                OnScenarioAdvance);
            EndScenarioLoadingPresentation();
            Debug.LogError($"LOVEPLUS_ORIGINAL_SCENARIO_FAULT: {detail}");
        }

        private void BeginScenarioLoadingPresentation()
        {
            EndScenarioLoadingPresentation();
            var alreadyCovered = eventGalleryEntryCover != null || friendScheduleTransitionActive ||
                LoverScheduleTransitionActive ||
                (screenPresentation != null && (screenPresentation.IsFading || screenPresentation.OverlayAlpha > 0.01f));
            scenarioLoadingHold = (!synchronousLoading && !alreadyCovered)
                ? startupSequence?.HoldVisibleLoading(showHeart: false)
                : startupSequence?.HoldLoading();
            dialoguePresenter?.PrepareForScenarioLoad();
            ResetScenarioChromeBeat();
            SyncTravelDreamChromeVisibility();
            RefreshSkinshipHudChromeVisibility();
            if (dialoguePresenter == null)
            {
                if (dialogueSpeakerText != null)
                {
                    dialogueSpeakerText.text = string.Empty;
                }
                if (dialogueLineText != null)
                {
                    dialogueLineText.text = string.Empty;
                }
                if (dialogueAdvanceButton != null)
                {
                    dialogueAdvanceButton.interactable = false;
                }
            }
        }

        private void EndScenarioLoadingPresentation()
        {
            if (scenarioLoadingHold == null) return;
            // StartScenario can queue a model import before this coroutine returns.
            // Transfer ownership now; Update would leave a rendered gap and restart
            // the delayed white page in the middle of the same resource load.
            RefreshAppearanceLoadingHold();
            scenarioLoadingHold.Dispose();
            scenarioLoadingHold = null;
        }

        private void StopOriginalScenario(bool preserveScheduledExecution = false) =>
            StopOriginalScenarioCore(preserveScheduledExecution, false);

        private void StopOriginalScenarioCore(bool preserveScheduledExecution, bool preserveLoverDate)
        {
            if (capsulePlayback != null && !capsuleStopping &&
                !FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop, returnToList: false))
                throw new IOException("Capsule common save is still pending; retry its exit before changing scenes.");
            fashionPresentation?.SelectScriptItemMaskOwner(null);
            RetireRelationshipParameterWork();
            RetireEventGalleryContext();
            ReleaseHomeScenePresentationBinding(scenarioDriver?.Runtime);
            fashionPresentation?.SelectScriptItemMaskOwner(null);
            ReleasePresentBoxFraming();
            RetireScenarioStaffRoll();
            if (!preserveScheduledExecution) loverYouthCapture?.RetireCommands();
            if (!preserveLoverDate && IsDeferredScene) loverDeferredStopping = true;
            RetireSceneScriptTextCommands();
            RetireShoppingSwimwearCommands();
            RetireLoverGiftSelection();
            StopScenarioItemSprite(preserveScheduledExecution);
            if (!preserveScheduledExecution) { scheduledHomeScriptClock = null; scheduledRecordObservedClock = null; }
            RetireLoverAllowanceNotice();
            RetireTutorialPopup();
            loverSaveDialog?.HideImmediately();
            endingSaveDialog?.HideImmediately();
            loverRoomShellRoot?.SetActive(false);
            ++titleAppearanceGeneration;
            titleLoverAppearanceLoading = false;
            RetireStoryPhotography();
            StopLoverPhotography();
            StopLplusHome();
            fashionPresentation?.ClearLplusActivityProps();
            DisposeLoverEventArchive();
            DisposeLoverOrdinaryEventQueries();
            scenarioPresentation?.SetForceAutoMessage(false);
            if (scenarioPresentation != null) scenarioPresentation.SpecialVoiceResolver = null;
            DisposeLoverRenewalSkinship();
            if (!preserveLoverDate) StopLoverDeferred();
            if (!preserveLoverDate) StopLoverArchiveReplay();
            if (!preserveLoverDate) StopLoverDateSession();
            if (!preserveLoverDate) StopCallingDateSession();
            if (!preserveLoverDate) StopDokodemoDateSession();
            if (!preserveLoverDate) StopSkipSession();
            DisposeTravelFood();
            if (!preserveLoverDate) StopLoverTravel();
            else
            {
                DisposeTravelDreamRuntime();
                RetireTravelCredits();
            }
            StopLoverQuizUi();
            StopLoverShopUi();
            DisposeLoverShopScriptBindings();
            DisposeLoverTelephoneScriptBindings();
            StopLoverTelephoneUi();
            StopLoverInventoryUi();
            loverItemSession = null;
            playerActiveSession = null;
            StopDreamGalleryPlayback();
            naturalDreamTransaction?.Dispose();
            naturalDreamTransaction = null;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.StopOriginalScenario").Auto();
            EndScenarioLoadingPresentation();
            scenarioFashionGeneration++;
            scenarioFashionSession?.Deactivate();
            backgroundPresentation?.SetSceneObjectGirl(-1);
            activeScriptStatusGirl = -1;
            scriptHidStatusGirl = false;
            hasScenarioStatusIndicatorState = false;
            if (!preserveScheduledExecution && !preserveLoverDate) backgroundPresentation?.RetireSecondaryBackground();
            scenarioSessionActive = false;
            eventGalleryReplay = false;
            RetireGalleryBackground();
            scriptBankReplayClock = null;
            currentGalleryEntry = null;
            scenarioRuntimeCompleted = false;
            scenarioAdvanceRequested = false;
            scenarioRunSucceeded = false;
            lastScenarioChoice = 0;
            scenarioLoadError = null;
            preparedOriginalScenario = null;
            dialoguePresenter?.StopScenarioVoice();
            faceWindowPresenter?.ClearImmediate();
            if (scenarioLoadCoroutine != null)
            {
                StopCoroutine(scenarioLoadCoroutine);
                scenarioLoadCoroutine = null;
            }
            if (scenarioDriver != null)
            {
                UnsubscribeScenarioDebugTrace();
                UnsubscribeScenarioDriver(scenarioDriver);
                LovePlusProcessKvsCommands.RetireStandalone(scenarioDriver.Runtime);
                Destroy(scenarioDriver);
                scenarioDriver = null;
            }
            activeScenarioState = null;
            persistentSession?.AbortEvent();
            eventSpritePresentation?.ResetForScenarioBoundary();
            if (eventBackgroundSpritePresentation != null &&
                eventBackgroundSpritePresentation.CurrentSelector.HasValue)
            {
                eventBackgroundSpritePresentation.ResetForScenarioBoundary();
            }
            if (!preserveScheduledExecution &&
                persistentSession?.StoryMode?.Phase ==
                    LovePlusStoryModePhase.ExecutingScenario &&
                storyModeSession != null)
            {
                AbortScheduledScriptAtBoundary("Scheduled scenario was interrupted.");
            }
            if (!preserveScheduledExecution) CompleteLoverYouthReturn();
            ResetPortableAudioBoundary("stop-original-scenario");
            if (preserveScheduledExecution || preserveLoverDate)
                RetainPortableScreenCover("continue-session");
            else
                ResetPortableScreenBoundary("stop-original-scenario");
            touchPresentation?.CancelPendingTouches();
        }

        private void ResetPortableAudioBoundary(string reason)
        {
            if (audioPresentation == null)
            {
                return;
            }
            audioPresentation.ResetAtPortableBoundary();
            Debug.Log(
                $"LOVEPLUS_PORTABLE_AUDIO_BOUNDARY_RESET: reason={reason}, " +
                $"footstepsActive={audioPresentation.FootstepsActive}");
        }

        private void ResetPortableScreenBoundary(string reason)
        {
            SetPostFadeDialogueOverlayActive(false);
            backgroundPresentation?.ResetAtPortableBoundary();
            if (screenPresentation == null)
            {
                return;
            }
            screenPresentation.ResetAtPortableBoundary();
            Debug.Log(
                $"LOVEPLUS_PORTABLE_SCREEN_BOUNDARY_RESET: reason={reason}, " +
                $"overlayAlpha={screenPresentation.OverlayAlpha:0.###}");
        }

        private void RetainPortableScreenCover(string reason)
        {
            backgroundPresentation?.ResetAtPortableBoundary();
            if (screenPresentation == null) return;
            screenPresentation.RetainOpaqueCoverAtBoundary();
            Debug.Log(
                $"LOVEPLUS_PORTABLE_SCREEN_BOUNDARY_RETAIN: reason={reason}, " +
                $"overlayAlpha={screenPresentation.OverlayAlpha:0.###}");
        }

        private void PrepareInitialScenarioFadeCover(
            IScenarioScriptResolver resolver,
            ScenarioObjectIr startingObject,
            int entrySelector)
        {
            if (screenPresentation == null) return;
            var expectsCover = ScenarioExpectsInitialCover(resolver, startingObject, entrySelector, 0);
            if (expectsCover)
            {
                if (Application.isPlaying && !Application.isBatchMode && !synchronousLoading &&
                    activePlayMode != DemoPlayMode.LoverTelephone &&
                    screenPresentation.OverlayAlpha < 0.99f &&
                    eventGalleryEntryCover == null && !friendScheduleTransitionActive && !LoverScheduleTransitionActive)
                {
                    screenPresentation.CoverForScenarioEntry(1u);
                }
            }
            else if (screenPresentation.HasRetainedBoundaryCover)
            {
                screenPresentation.ResetAtPortableBoundary();
            }
        }

        private static bool ScenarioExpectsInitialCover(
            IScenarioScriptResolver resolver,
            ScenarioObjectIr scenarioObject,
            int entrySelector,
            int depth)
        {
            if (scenarioObject == null || depth > 2 || scenarioObject.blocks == null || scenarioObject.blocks.Length == 0)
                return false;
            ScenarioEntryPoint matchedEntry = null;
            if (scenarioObject.entry_points != null)
            {
                for (var i = 0; i < scenarioObject.entry_points.Length; i++)
                {
                    var candidate = scenarioObject.entry_points[i];
                    if (candidate != null && candidate.selector == entrySelector)
                    {
                        matchedEntry = candidate;
                        break;
                    }
                }
            }
            var startLabel = matchedEntry?.target ?? scenarioObject.blocks[0]?.label;
            if (string.IsNullOrEmpty(startLabel)) return false;

            var blockIndexByLabel = new Dictionary<string, int>(scenarioObject.blocks.Length, StringComparer.Ordinal);
            for (var i = 0; i < scenarioObject.blocks.Length; i++)
            {
                var block = scenarioObject.blocks[i];
                if (block != null && !string.IsNullOrEmpty(block.label) && !blockIndexByLabel.ContainsKey(block.label))
                    blockIndexByLabel.Add(block.label, i);
            }
            if (!blockIndexByLabel.TryGetValue(startLabel, out var startIndex)) return false;

            var queue = new Queue<int>();
            var visited = new HashSet<int>();
            queue.Enqueue(startIndex);
            while (queue.Count > 0 && visited.Count < 64)
            {
                var blockIndex = queue.Dequeue();
                if (!visited.Add(blockIndex)) continue;
                var block = scenarioObject.blocks[blockIndex];
                if (block == null) continue;

                var pathTerminated = false;
                var operations = block.operations;
                if (operations != null)
                {
                    for (var i = 0; i < operations.Length; i++)
                    {
                        var op = operations[i];
                        if (op == null) continue;
                        if (op.op == "dispatch_id")
                        {
                            pathTerminated = true;
                            break;
                        }
                        if (op.op == "call_native")
                        {
                            if (op.function_id == 7) return true; // fadein before fadeout/dialogue
                            if (op.function_id == 6 || op.function == "drStart")
                            {
                                pathTerminated = true;
                                break;
                            }
                        }
                        else if (op.op == "dispatch_token64" && resolver != null &&
                                 resolver.TryResolve(op.target_route_high, op.target_route_low & 0xFFFF0000u, out var targetObj) &&
                                 ScenarioExpectsInitialCover(resolver, targetObj, op.entry_selector, depth + 1))
                        {
                            return true;
                        }
                    }
                }
                if (pathTerminated) continue;

                var term = block.terminator;
                if (term != null)
                {
                    if (!string.IsNullOrEmpty(term.target) && blockIndexByLabel.TryGetValue(term.target, out var targetIdx))
                        queue.Enqueue(targetIdx);
                    if (!string.IsNullOrEmpty(term.fallthrough) && blockIndexByLabel.TryGetValue(term.fallthrough, out var fallIdx))
                        queue.Enqueue(fallIdx);
                    if (term.op != "return" && term.op != "jump" && string.IsNullOrEmpty(term.fallthrough) &&
                        blockIndex + 1 < scenarioObject.blocks.Length)
                    {
                        queue.Enqueue(blockIndex + 1);
                    }
                }
                else if (blockIndex + 1 < scenarioObject.blocks.Length)
                {
                    queue.Enqueue(blockIndex + 1);
                }
            }
            return false;
        }

        private void UnsubscribeScenarioDriver(ScenarioRuntimeDriver driver)
        {
            driver.Suspended -= OnScenarioSuspended;
            driver.Completed -= OnScenarioCompleted;
            driver.Faulted -= OnScenarioFaulted;
        }

        private static bool? cachedHasFriendTraceExportArg;

        private bool ShouldCaptureScenarioDebugTrace()
        {
            if (ShouldAllowDeveloperTools(Application.isEditor, Debug.isDebugBuild))
                return true;
            if (instructionDebugPage != null && instructionDebugPage.gameObject.activeInHierarchy)
                return true;
            if (!cachedHasFriendTraceExportArg.HasValue)
            {
                var args = Environment.GetCommandLineArgs();
                cachedHasFriendTraceExportArg = Array.IndexOf(args, "-loveplusFriendTraceExport") >= 0;
            }
            return cachedHasFriendTraceExportArg.Value;
        }

        private void SubscribeScenarioDebugTrace(
            ScenarioRuntimeDriver driver,
            NativeCommandRegistry commands)
        {
            UnsubscribeScenarioDebugTrace();
            if (!ShouldCaptureScenarioDebugTrace())
            {
                return;
            }
            debugTraceRuntime = driver?.Runtime;
            debugTraceCommands = commands;
            if (debugTraceRuntime == null)
            {
                return;
            }

            ResetScenarioDebugWriteContext();
            ObserveFriendModeDebugBoundary(
                LovePlusFriendModeDebugWriteSource.Observation("scenario-start"));

            debugTraceRuntime.NativeCommandExecuted += OnDebugNativeCommandExecuted;
            debugTraceRuntime.NativeCommandFailed += OnDebugNativeCommandFailed;
            debugTraceRuntime.OperationExecuted += OnDebugOperationExecuted;
            debugTraceRuntime.OperationFailed += OnDebugOperationFailed;
            debugTraceRuntime.OperationSkipped += OnDebugOperationSkipped;
            debugTraceRuntime.TerminatorExecuted += OnDebugTerminatorExecuted;
            debugTraceRuntime.TerminatorFailed += OnDebugTerminatorFailed;
            debugTraceRuntime.ScriptCallStarted += OnDebugScriptCallStarted;
            debugTraceRuntime.ScriptCallReturned += OnDebugScriptCallReturned;
            debugTraceRuntime.ExecutionResumed += OnDebugExecutionResumed;
            debugTraceRuntime.ExecutionCompleted += OnDebugExecutionCompleted;
            debugTraceRuntime.ExecutionFaulted += OnDebugExecutionFaulted;
        }

        private void UnsubscribeScenarioDebugTrace()
        {
            if (debugTraceRuntime == null)
            {
                debugTraceCommands = null;
                return;
            }

            debugTraceRuntime.NativeCommandExecuted -= OnDebugNativeCommandExecuted;
            debugTraceRuntime.NativeCommandFailed -= OnDebugNativeCommandFailed;
            debugTraceRuntime.OperationExecuted -= OnDebugOperationExecuted;
            debugTraceRuntime.OperationFailed -= OnDebugOperationFailed;
            debugTraceRuntime.OperationSkipped -= OnDebugOperationSkipped;
            debugTraceRuntime.TerminatorExecuted -= OnDebugTerminatorExecuted;
            debugTraceRuntime.TerminatorFailed -= OnDebugTerminatorFailed;
            debugTraceRuntime.ScriptCallStarted -= OnDebugScriptCallStarted;
            debugTraceRuntime.ScriptCallReturned -= OnDebugScriptCallReturned;
            debugTraceRuntime.ExecutionResumed -= OnDebugExecutionResumed;
            debugTraceRuntime.ExecutionCompleted -= OnDebugExecutionCompleted;
            debugTraceRuntime.ExecutionFaulted -= OnDebugExecutionFaulted;
            debugTraceRuntime = null;
            debugTraceCommands = null;
            debugScenarioScriptOwner = null;
            debugScenarioRootToken = null;
            debugScenarioTokenStack.Clear();
            debugChoiceTicketId = -1;
            debugChoiceIndex = -1;
            debugChoiceValue = 0;
            debugChoiceEncoding = null;
        }

        private void OnDebugNativeCommandExecuted(
            NativeCommandContext context,
            ScenarioCommandResult result)
        {
            var functionId = checked((uint)context.Operation.function_id);
            var status = context.CompatibilityFallback != null
                ? NativeCommandImplementationStatus.DevelopmentFallback
                : debugTraceCommands?.GetImplementationStatus(functionId) ??
                  NativeCommandImplementationStatus.Unimplemented;
            ObserveFriendModeDebugBoundary(
                CreateScenarioDebugWriteSource(context));
            AppendDebugInstruction(
                status,
                $"#{context.Runtime.ExecutedSteps:00000} fn{functionId} " +
                $"{DebugCommandName(context.Operation)}({FormatDebugArguments(context.Arguments)}) " +
                $"-> {FormatDebugResult(result)}");
        }

        private void OnDebugNativeCommandFailed(
            NativeCommandContext context,
            Exception exception)
        {
            var functionId = checked((uint)context.Operation.function_id);
            var status = debugTraceCommands?.GetImplementationStatus(functionId) ??
                NativeCommandImplementationStatus.Unimplemented;
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Faulted,
                $"#{context.Runtime.ExecutedSteps:00000} fn{functionId} " +
                $"{DebugCommandName(context.Operation)} [{DebugStatusLabel(status)}] -> " +
                $"{exception.GetType().Name}: {exception.Message}");
        }

        private void OnDebugOperationExecuted(ScenarioOperation operation)
        {
            if (operation?.op == "call_native")
            {
                return;
            }

            AppendDebugInstruction(
                DebugOperationStatus(operation),
                FormatDebugOperation(debugTraceRuntime, operation, "done"));
        }

        private void OnDebugOperationFailed(ScenarioOperation operation, Exception exception)
        {
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Faulted,
                FormatDebugOperation(
                    debugTraceRuntime,
                    operation,
                    $"{exception.GetType().Name}: {exception.Message}"));
        }

        private void OnDebugOperationSkipped(ScenarioOperation operation)
        {
            AppendDebugInstruction(
                NativeCommandImplementationStatus.DevelopmentFallback,
                FormatDebugOperation(debugTraceRuntime, operation, "skipped"));
        }

        private void OnDebugTerminatorExecuted(ScenarioTerminator terminator)
        {
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Verified,
                FormatDebugTerminator(debugTraceRuntime, terminator, "done"));
        }

        private void OnDebugTerminatorFailed(ScenarioTerminator terminator, Exception exception)
        {
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Faulted,
                FormatDebugTerminator(
                    debugTraceRuntime,
                    terminator,
                    $"{exception.GetType().Name}: {exception.Message}"));
        }

        private void OnDebugScriptCallStarted(ScenarioOperation operation, ScenarioObjectIr target)
        {
            debugScenarioTokenStack.Push(NormalizeDebugToken(operation?.token_hex));
            AppendDebugResource(
                $"ScriptCall route=0x{operation.target_route_high:x8}{operation.target_route_low:x8} " +
                $"entry={operation.entry_selector} -> object{target.index}");
        }

        private void OnDebugScriptCallReturned(ScenarioObjectIr returned, uint value)
        {
            AppendDebugResource($"ScriptReturn object{returned.index} value=0x{value:x}");
            if (debugScenarioTokenStack.Count > 0)
            {
                debugScenarioTokenStack.Pop();
            }
        }

        private void OnDebugExecutionResumed(ScenarioAsyncTicket ticket, uint value)
        {
            if (ticket != null && ticket.Kind == ScenarioTicketKind.Choice)
            {
                debugChoiceTicketId = ticket.Id;
                debugChoiceValue = value;
                debugChoiceIndex = ticket.ChoiceResultEncoding ==
                    ScenarioChoiceResultEncoding.ZeroBased
                    ? checked((int)value)
                    : checked((int)value - 1);
                debugChoiceEncoding = ticket.ChoiceResultEncoding.ToString();
            }
            AppendDebugResource($"Resume {ticket} value=0x{value:x}");
        }

        private void OnDebugExecutionCompleted(uint value, int steps)
        {
            AppendDebugResource($"Complete return=0x{value:x} steps={steps}");
        }

        private void OnDebugExecutionFaulted(Exception exception)
        {
            AppendDebugInstruction(
                NativeCommandImplementationStatus.Faulted,
                $"Runtime fault: {exception.GetType().Name}: {exception.Message}");
        }

        private void ResetScenarioDebugTrace(string label)
        {
            debugInstructionEvents.Clear();
            debugResourceEvents.Clear();
            debugVerifiedCommandCount = 0;
            debugPortableCommandCount = 0;
            debugMissingCommandCount = 0;
            debugFaultedCommandCount = 0;
            AppendDebugResource("Start " + label);
            RefreshScenarioDebugPanel();
        }

        private void ClearScenarioDebugTrace()
        {
            debugInstructionEvents.Clear();
            debugResourceEvents.Clear();
            debugVerifiedCommandCount = 0;
            debugPortableCommandCount = 0;
            debugMissingCommandCount = 0;
            debugFaultedCommandCount = 0;
            AppendDebugResource("Debug cleared");
            RefreshScenarioDebugPanel();
        }

        private void ToggleScenarioDebugPanel()
        {
            scenarioDebugPanelVisible = !scenarioDebugPanelVisible;
            RefreshScenarioDebugPanel();
        }

        private LovePlusFriendModeDebugSnapshot CaptureFriendModeDebugSnapshot()
        {
            return CaptureFriendModeDebugSnapshot(
                LovePlusFriendModeDebugWriteSource.Observation(
                    FriendModeDebugObservationSource()));
        }

        private LovePlusFriendModeDebugSnapshot CaptureFriendModeDebugSnapshot(
            LovePlusFriendModeDebugWriteSource source)
        {
            if (persistentSession?.Progression == null ||
                persistentSession.ScenarioState == null ||
                persistentSession.StoryMode == null)
            {
                return null;
            }
            var snapshot = LovePlusFriendModeDebugSnapshot.Capture(
                persistentSession.Revision,
                persistentSession.Progression,
                persistentSession.ScenarioState,
                persistentSession.StoryMode);
            return friendModeDebugTracker.Observe(snapshot, source);
        }

        private void ObserveFriendModeDebugBoundary(
            LovePlusFriendModeDebugWriteSource source)
        {
            CaptureFriendModeDebugSnapshot(source);
        }

        private void ResetScenarioDebugWriteContext()
        {
            debugScenarioScriptOwner = activePlayMode == DemoPlayMode.ScriptBankReplay
                ? selectedScriptBankLoaded?.Entry?.sceneId ?? selectedScriptBankEntry?.sceneId
                : selectedScene?.SceneId;
            debugScenarioRootToken = DebugRootToken(selectedScene?.Key);
            debugScenarioTokenStack.Clear();
            debugChoiceTicketId = -1;
            debugChoiceIndex = -1;
            debugChoiceValue = 0;
            debugChoiceEncoding = null;
        }

        private LovePlusFriendModeDebugWriteSource CreateScenarioDebugWriteSource(
            NativeCommandContext context)
        {
            var operation = context?.Operation;
            return new LovePlusFriendModeDebugWriteSource
            {
                source = "native-write",
                script_owner = debugScenarioScriptOwner,
                script_object = context?.Runtime?.ObjectIndex ?? -1,
                token_call_depth = context?.Runtime?.TokenCallDepth ?? 0,
                token = debugScenarioTokenStack.Count > 0
                    ? debugScenarioTokenStack.Peek()
                    : debugScenarioRootToken,
                source_offset = operation?.source_offsets != null &&
                    operation.source_offsets.Length > 0
                        ? operation.source_offsets[0]
                        : -1,
                native_command = operation == null
                    ? -1
                    : checked((int)operation.function_id),
                native_command_name = operation == null
                    ? null
                    : DebugCommandName(operation),
                choice_ticket_id = debugChoiceTicketId,
                choice_index = debugChoiceIndex,
                choice_value = debugChoiceValue,
                choice_encoding = debugChoiceEncoding
            };
        }

        private static string DebugRootToken(string sceneKey)
        {
            const string prefix = "script-route-";
            if (string.IsNullOrEmpty(sceneKey) ||
                !sceneKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var value = sceneKey.Substring(prefix.Length);
            return ulong.TryParse(
                    value,
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out var token)
                ? "0x" + token.ToString("x16")
                : null;
        }

        private static string NormalizeDebugToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            return token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? "0x" + token.Substring(2).ToLowerInvariant()
                : "0x" + token.ToLowerInvariant();
        }

        private string FriendModeDebugObservationSource()
        {
            if (dialogueRoot != null && dialogueRoot.activeInHierarchy) return "剧情";
            if (normalResultRoot != null && normalResultRoot.activeInHierarchy) return "日程结算";
            if (dailyRoot != null && dailyRoot.activeInHierarchy) return "日程安排";
            if (friendMailRoot != null && friendMailRoot.activeInHierarchy) return "邮件";
            if (friendTelephoneRoot != null && friendTelephoneRoot.activeInHierarchy) return "电话";
            if (roomRoot != null && roomRoot.activeInHierarchy) return "我的房间";
            if (summaryRoot != null && summaryRoot.activeInHierarchy) return "场景完成";
            return "状态刷新";
        }

        private void ExportFriendModeDebugSnapshot()
        {
            var snapshot = CaptureFriendModeDebugSnapshot();
            if (snapshot == null)
            {
                AppendDebugResource("Friend Mode state is not initialized", true);
                return;
            }
            try
            {
                var directory = Path.Combine(
                    Application.persistentDataPath,
                    "FriendModeDebug");
                var path = Path.Combine(
                    directory,
                    $"friend-mode-day-{snapshot.game_day:000}-" +
                    $"part-{snapshot.day_part}-rev-{snapshot.save_revision}.json");
                if (TryWriteFriendModeDebugSnapshot(path, out var error))
                {
                    AppendDebugResource("Friend state exported: " + path);
                }
                else
                {
                    AppendDebugResource("Friend state export failed: " + error, true);
                }
            }
            catch (Exception exception)
            {
                AppendDebugResource(
                    "Friend state export failed: " + exception.Message,
                    true);
            }
        }

        private bool TryWriteFriendModeDebugSnapshot(
            string path,
            out string error)
        {
            try
            {
                var snapshot = CaptureFriendModeDebugSnapshot();
                if (snapshot == null)
                {
                    error = "Friend Mode state is not initialized";
                    return false;
                }
                var fullPath = Path.GetFullPath(path);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(
                    fullPath,
                    JsonConvert.SerializeObject(snapshot, Formatting.Indented),
                    new UTF8Encoding(false));
                error = null;
                return true;
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is ArgumentException ||
                exception is NotSupportedException)
            {
                error = exception.Message;
                return false;
            }
        }

        private static void AppendFriendModeDebugSnapshot(
            StringBuilder builder,
            LovePlusFriendModeDebugSnapshot snapshot)
        {
            if (snapshot == null)
            {
                builder.AppendLine("<color=#ffffff>Friend 状态尚未初始化</color>");
                return;
            }
            builder.AppendLine(
                "<color=#ffffff>Friend 状态（只读）</color> " +
                $"day={snapshot.game_day + 1} part={snapshot.day_part} " +
                $"date={snapshot.original_year:0000}-{snapshot.original_month:00}-" +
                $"{snapshot.original_day:00} story={snapshot.story_phase} " +
                $"friend={snapshot.friend_mode_phase} rev={snapshot.save_revision}");
            builder.Append("能力 ");
            foreach (var ability in snapshot.abilities)
            {
                builder.Append(ability.name);
                builder.Append('=');
                builder.Append(ability.value);
                if (ability.last_delta != 0)
                {
                    builder.Append(ability.last_delta > 0 ? "(+" : "(");
                    builder.Append(ability.last_delta);
                    builder.Append(')');
                }
                builder.Append(' ');
            }
            builder.AppendLine();
            foreach (var relation in snapshot.relationships)
            {
                builder.Append(relation.name);
                builder.Append(relation.encountered ? "[已认识] " : "[未认识] ");
                builder.Append($"好感={relation.tokimeki}/{relation.affection_cap} ");
                builder.Append($"剧情阶段={relation.affection_stage} 条件好感阶段={relation.condition_relationship_stage} ");
                builder.Append($"友情={relation.friendship}(Lv{relation.friendship_rank}) ");
                builder.Append($"心情原值={relation.feeling} 档位={relation.feeling_level}/4 " +
                    $"旧兼容评价={relation.evaluation} ");
                builder.Append($"候选主={relation.native_candidate_score} " +
                               $"候选次=心情{relation.feeling} " +
                               $"旧兼容字段={relation.native_tie_break_score} ");
                builder.Append($"性格={relation.character_type} 点=[" +
                               string.Join(",", relation.character_type_points) + "] ");
                builder.Append($"期望={relation.wanted_character_type} ");
                builder.Append($"邮件资格={relation.mail_qualification_kind} 通知={(relation.mail_contact_notified ? 1 : 0)} ");
                builder.Append($"收件446/448={(relation.mail_446_received ? 1 : 0)}/{(relation.mail_448_received ? 1 : 0)} 邮件入口={(relation.mail_menu_enabled ? "开" : "关")} ");
                builder.Append($"旧联系标记={(relation.contact_unlocked ? 1 : 0)} ");
                builder.AppendLine($"邮件={relation.mail_read_count} 电话=" +
                                   relation.telephone_call_count);
            }
            builder.AppendLine(
                $"通信 mailbox={snapshot.mailbox_count} unread={snapshot.unread_mail_count} " +
                $"calls={snapshot.telephone_history_count}");
            builder.AppendLine($"通信独立 owner +10={snapshot.mail_callback_value_10} " +
                $"+1c={snapshot.mail_callback_value_1c}（非女友心情/评价）");
            foreach (var pending in snapshot.pending_mail)
                builder.AppendLine($"待收邮件 id={pending.native_mail_id} girl={pending.girl_selector} " +
                    $"倒计时={pending.remaining_ticks} tick / 余量={snapshot.pending_mail_elapsed_units} " +
                    $"恢复抑制={snapshot.pending_mail_suppress_next_pulse}");
            if (snapshot.quests.Length > 0)
            {
                builder.AppendLine($"ToDo point={snapshot.quest_points}");
                builder.Append("ToDo ");
                foreach (var quest in snapshot.quests)
                {
                    builder.Append($"#{quest.quest_id}:{quest.state_name}");
                    builder.Append($" 计数={quest.current_action_count}");
                    if (quest.native_mode != 0)
                    {
                        builder.Append($" QDAT={quest.native_mode}/期限+{quest.native_deadline_days}天");
                    }
                    if (quest.has_deadline)
                    {
                        builder.Append($"(剩余差={quest.deadline_difference})");
                    }
                    builder.Append(' ');
                }
                builder.AppendLine();
            }
            if (snapshot.schedule_candidates.Length > 0)
            {
                builder.AppendLine("日程候选");
                foreach (var candidate in snapshot.schedule_candidates)
                {
                    builder.Append(candidate.committed ? "* " : "  ");
                    builder.Append($"S{candidate.slot}#{candidate.index} ");
                    builder.Append($"{candidate.source} action=0x{candidate.category:x2}/" +
                                   $"{candidate.variant}/{candidate.extra}");
                    if (!string.IsNullOrEmpty(candidate.token))
                    {
                        builder.Append($" event={candidate.token} girl={candidate.heroine} " +
                                       $"meta={candidate.metadata}");
                    }
                    builder.AppendLine();
                }
            }
            if (snapshot.observed_changes.Length > 0)
            {
                builder.AppendLine("<color=#ffffff>最近状态变化（只读观察）</color>");
                foreach (var change in snapshot.observed_changes)
                {
                    builder.Append('#');
                    builder.Append(change.sequence);
                    builder.Append(' ');
                    builder.Append(change.source);
                    builder.Append(' ');
                    if (!string.IsNullOrEmpty(change.host_writer))
                    {
                        builder.Append("writer=");
                        builder.Append(change.host_writer);
                        builder.Append(' ');
                    }
                    if (!string.IsNullOrEmpty(change.script_owner))
                    {
                        builder.Append(change.script_owner);
                        builder.Append("/object");
                        builder.Append(change.script_object);
                        if (!string.IsNullOrEmpty(change.token))
                        {
                            builder.Append(" token=");
                            builder.Append(change.token);
                        }
                        if (change.native_command >= 0)
                        {
                            builder.Append(" fn");
                            builder.Append(change.native_command);
                            if (!string.IsNullOrEmpty(change.native_command_name))
                            {
                                builder.Append('(');
                                builder.Append(change.native_command_name);
                                builder.Append(')');
                            }
                        }
                        if (change.choice_index >= 0)
                        {
                            builder.Append(" choice#");
                            builder.Append(change.choice_index + 1);
                            builder.Append(" value=");
                            builder.Append(change.choice_value);
                        }
                        if (change.source_offset >= 0)
                        {
                            builder.Append(" @0x");
                            builder.Append(change.source_offset.ToString("x"));
                        }
                        builder.Append(' ');
                    }
                    builder.Append(change.path);
                    builder.Append(": ");
                    builder.Append(change.before);
                    builder.Append(" → ");
                    builder.Append(change.after);
                    if (change.has_numeric_delta)
                    {
                        builder.Append(change.numeric_delta >= 0 ? " (+" : " (");
                        builder.Append(change.numeric_delta);
                        builder.Append(')');
                    }
                    builder.AppendLine();
                }
            }
            builder.AppendLine(
                "<color=#8bd3ff>code.bin " + snapshot.code_bin_sha256 + "</color>");
        }

        private void SetDebugSeasonSelection(int season)
        {
            if (season == LovePlusScenarioSeasonControl.Automatic)
            {
                scenarioSeasonControl.UseGameCalendar();
            }
            else
            {
                scenarioSeasonControl.SetDebugOverride(season);
            }

            var calendarDate = persistentSession.Progression.Calendar.OriginalDate;
            var resolved = scenarioSeasonControl.Resolve(calendarDate);
            var source = scenarioSeasonControl.HasDebugOverride
                ? "override"
                : $"calendar month {calendarDate.Month}";
            Debug.Log(
                $"LOVEPLUS_DEBUG_GET_SEASON_CHANGED: value={resolved}, source={source}");
            AppendDebugResource(
                $"getSeason => {resolved} ({DebugSeasonName(resolved)}, {source}); " +
                "restart scenes whose season branch already ran");
        }

        private void AppendDebugInstruction(
            NativeCommandImplementationStatus status,
            string detail)
        {
            switch (status)
            {
                case NativeCommandImplementationStatus.Verified:
                    debugVerifiedCommandCount++;
                    break;
                case NativeCommandImplementationStatus.Portable:
                    debugPortableCommandCount++;
                    break;
                case NativeCommandImplementationStatus.DevelopmentFallback:
                case NativeCommandImplementationStatus.Unimplemented:
                    debugMissingCommandCount++;
                    break;
                default:
                    debugFaultedCommandCount++;
                    break;
            }

            PushBounded(
                debugInstructionEvents,
                $"<color={DebugStatusColor(status)}>[{DebugStatusLabel(status)}] " +
                $"{EscapeDebugRichText(detail)}</color>",
                ScenarioDebugInstructionLimit);
            RefreshScenarioDebugPanel();
        }

        private void AppendDebugResource(string detail, bool error = false)
        {
            PushBounded(
                debugResourceEvents,
                $"<color={(error ? "#ff6b6b" : "#8bd3ff")}>[资源] " +
                $"{EscapeDebugRichText(detail)}</color>",
                ScenarioDebugResourceLimit);
            RefreshScenarioDebugPanel();
        }

        private void RefreshScenarioDebugPanel()
        {
            var gameplaySurfaceActive =
                (dialogueRoot != null && dialogueRoot.activeInHierarchy) ||
                (dailyRoot != null && dailyRoot.activeInHierarchy) ||
                (normalResultRoot != null && normalResultRoot.activeInHierarchy) ||
                (roomRoot != null && roomRoot.activeInHierarchy) ||
                (friendMailRoot != null && friendMailRoot.activeInHierarchy) ||
                (friendTelephoneRoot != null && friendTelephoneRoot.activeInHierarchy);
            var debugUiAllowed = !myroomDebugInteraction.HasValue && ShouldAllowScenarioDebugUi(
                Application.isEditor,
                Debug.isDebugBuild,
                gameplaySurfaceActive,
                summaryRoot != null && summaryRoot.activeInHierarchy);
            if (scenarioDebugToggleRoot != null)
            {
                LovePlusFriendMailUi.PositionDebugToggle((RectTransform)scenarioDebugToggleRoot.transform,
                    friendMailRoot != null && friendMailRoot.activeInHierarchy);
                scenarioDebugToggleRoot.SetActive(debugUiAllowed);
                if (debugUiAllowed && !scenarioDebugPanelVisible)
                {
                    scenarioDebugToggleRoot.transform.SetAsLastSibling();
                }
            }

            var shouldShow = scenarioDebugPanelVisible && debugUiAllowed;
            if (scenarioDebugPanelRoot != null)
            {
                if (scenarioDebugPanelRoot.activeSelf != shouldShow)
                    scenarioDebugPanelRoot.SetActive(shouldShow);
                if (shouldShow)
                {
                    scenarioDebugPanelRoot.transform.SetAsLastSibling();
                }
            }
            if (!shouldShow || scenarioDebugSummaryText == null || scenarioDebugTraceText == null)
            {
                return;
            }

            var calendarDate = persistentSession?.Progression?.Calendar?.OriginalDate;
            var resolvedSeason = scenarioSeasonControl.Resolve(calendarDate);
            if (scenarioDebugSeasonText != null)
            {
                scenarioDebugSeasonText.text = scenarioSeasonControl.HasDebugOverride
                    ? $"getSeason = {resolvedSeason} {DebugSeasonName(resolvedSeason)}（调试覆盖）"
                    : $"getSeason = {resolvedSeason} {DebugSeasonName(resolvedSeason)}（自动 / {calendarDate?.Month ?? 0} 月）";
            }
            var selectedSeasonButton = scenarioSeasonControl.DebugOverride + 1;
            for (var index = 0; index < scenarioDebugSeasonButtons.Length; index++)
            {
                if (scenarioDebugSeasonButtons[index] != null)
                {
                    scenarioDebugSeasonButtons[index].interactable =
                        index != selectedSeasonButton;
                }
            }

            scenarioDebugSummaryText.text =
                $"<color=#54d878>正确 {debugVerifiedCommandCount}</color>  " +
                $"<color=#ffd166>大体正确 {debugPortableCommandCount}</color>  " +
                $"<color=#ff9f1c>未实现 {debugMissingCommandCount}</color>  " +
                $"<color=#ff3b30>错误 {debugFaultedCommandCount}</color>";
            var builder = new StringBuilder();
            AppendFriendModeDebugSnapshot(builder, CaptureFriendModeDebugSnapshot());
            builder.AppendLine("<color=#ffffff>指令</color>");
            foreach (var value in debugInstructionEvents)
            {
                builder.AppendLine(value);
            }
            builder.AppendLine("<color=#ffffff>资源</color>");
            foreach (var value in debugResourceEvents)
            {
                builder.AppendLine(value);
            }
            scenarioDebugTraceText.text = builder.ToString();
            if (scenarioDebugTraceScroll != null &&
                scenarioDebugTraceContent != null &&
                scenarioDebugPanelRoot != null &&
                scenarioDebugPanelRoot.activeInHierarchy)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(scenarioDebugTraceContent);
                scenarioDebugTraceScroll.verticalNormalizedPosition = 0f;
            }
        }

        private static string DebugSeasonName(uint season)
        {
            switch (season)
            {
                case 0:
                    return "春";
                case 1:
                    return "夏";
                case 2:
                    return "秋";
                case 3:
                    return "冬";
                default:
                    return "?";
            }
        }

        private static bool ShouldAllowDeveloperTools(bool isEditor, bool isDebugBuild) =>
            isEditor || isDebugBuild;

        // Keep the portable command console on Communication in development
        // builds. GalleryHome now owns its original event-gallery navigation.
        private static bool ShouldOpenTitleInstructionDebug(int selection, bool isEditor, bool isDebugBuild) =>
            selection == 4 && ShouldAllowDeveloperTools(isEditor, isDebugBuild);

        private static bool ShouldAllowScenarioDebugUi(
            bool isEditor,
            bool isDebugBuild,
            bool dialogueActive,
            bool summaryActive) =>
            ShouldAllowDeveloperTools(isEditor, isDebugBuild) && (dialogueActive || summaryActive);

        private static void PushBounded(List<string> values, string value, int limit)
        {
            values.Add(value);
            while (values.Count > limit)
            {
                values.RemoveAt(0);
            }
        }

        private static string DebugCommandName(ScenarioOperation operation)
        {
            return string.IsNullOrEmpty(operation.function)
                ? "native"
                : operation.function;
        }

        private static string FormatDebugArguments(IReadOnlyList<uint> arguments)
        {
            if (arguments == null || arguments.Count == 0)
            {
                return string.Empty;
            }

            var count = Math.Min(arguments.Count, 6);
            var builder = new StringBuilder();
            for (var index = 0; index < count; index++)
            {
                if (index > 0)
                {
                    builder.Append(",");
                }
                builder.Append("0x");
                builder.Append(arguments[index].ToString("x"));
            }
            if (arguments.Count > count)
            {
                builder.Append(",...");
            }
            return builder.ToString();
        }

        private static string FormatDebugResult(ScenarioCommandResult result)
        {
            return result.IsSuspended
                ? "suspend " + result.Ticket
                : "ret=0x" + result.ReturnValue.ToString("x");
        }

        private static NativeCommandImplementationStatus DebugOperationStatus(
            ScenarioOperation operation)
        {
            switch (operation?.op)
            {
                case "slot_snapshot":
                case "slot_write":
                case "drop_stack":
                    return NativeCommandImplementationStatus.Verified;
                case "dispatch_id":
                case "dispatch_id_group":
                case "dispatch_token64":
                    return NativeCommandImplementationStatus.Portable;
                case "raw_instruction":
                    return NativeCommandImplementationStatus.Unimplemented;
                default:
                    return NativeCommandImplementationStatus.Unimplemented;
            }
        }

        private static string FormatDebugOperation(
            ScenarioRuntime runtime,
            ScenarioOperation operation,
            string detail)
        {
            var op = operation?.op ?? "missing_operation";
            var builder = new StringBuilder();
            builder.Append("#");
            builder.Append((runtime?.ExecutedSteps ?? 0).ToString("00000"));
            builder.Append(" vm ");
            builder.Append(op);
            builder.Append(" ");
            builder.Append(FormatDebugSource(operation?.source_offsets));

            if (operation != null)
            {
                switch (operation.op)
                {
                    case "slot_snapshot":
                    case "slot_write":
                        builder.Append(" ");
                        builder.Append(operation.domain);
                        builder.Append("[");
                        builder.Append(operation.slot);
                        builder.Append("]");
                        break;
                    case "dispatch_id":
                        builder.Append(" id=");
                        builder.Append(operation.dispatch_id);
                        break;
                    case "dispatch_id_group":
                        builder.Append(" ids=");
                        builder.Append(string.Join(",", operation.dispatch_ids ?? Array.Empty<int>()));
                        break;
                    case "dispatch_token64":
                        builder.Append(" token=");
                        builder.Append(operation.token_hex ?? "<missing>");
                        builder.Append(" entry=");
                        builder.Append(operation.entry_selector);
                        break;
                    case "call_native":
                        builder.Append(" fn");
                        builder.Append(operation.function_id);
                        break;
                }
            }

            builder.Append(" -> ");
            builder.Append(detail);
            return builder.ToString();
        }

        private static string FormatDebugTerminator(
            ScenarioRuntime runtime,
            ScenarioTerminator terminator,
            string detail)
        {
            var builder = new StringBuilder();
            builder.Append("#");
            builder.Append((runtime?.ExecutedSteps ?? 0).ToString("00000"));
            builder.Append(" vm terminator_");
            builder.Append(terminator?.op ?? "missing");
            builder.Append(" block=");
            builder.Append(runtime?.CurrentBlockLabel ?? "<none>");
            if (!string.IsNullOrEmpty(terminator?.target))
            {
                builder.Append(" target=");
                builder.Append(terminator.target);
            }
            if (!string.IsNullOrEmpty(terminator?.fallthrough))
            {
                builder.Append(" fallthrough=");
                builder.Append(terminator.fallthrough);
            }
            builder.Append(" -> ");
            builder.Append(detail);
            return builder.ToString();
        }

        private static string FormatDebugSource(IReadOnlyList<int> sourceOffsets)
        {
            if (sourceOffsets == null || sourceOffsets.Count == 0)
            {
                return "@?";
            }

            return "@0x" + sourceOffsets[0].ToString("x");
        }

        private static string DebugStatusLabel(NativeCommandImplementationStatus status)
        {
            switch (status)
            {
                case NativeCommandImplementationStatus.Verified:
                    return "正确";
                case NativeCommandImplementationStatus.Portable:
                    return "大体正确";
                case NativeCommandImplementationStatus.DevelopmentFallback:
                case NativeCommandImplementationStatus.Unimplemented:
                    return "未实现";
                default:
                    return "错误";
            }
        }

        private static string DebugStatusColor(NativeCommandImplementationStatus status)
        {
            switch (status)
            {
                case NativeCommandImplementationStatus.Verified:
                    return "#54d878";
                case NativeCommandImplementationStatus.Portable:
                    return "#ffd166";
                case NativeCommandImplementationStatus.DevelopmentFallback:
                    return "#ff9f1c";
                case NativeCommandImplementationStatus.Unimplemented:
                    return "#ff6b6b";
                default:
                    return "#ff3b30";
            }
        }

        private static string EscapeDebugRichText(string value)
        {
            return string.IsNullOrEmpty(value)
                ? string.Empty
                : value.Replace("<", "[").Replace(">", "]");
        }

        private void CreateEventSystem()
        {
            if (FindObjectOfType<EventSystem>() != null)
            {
                return;
            }

            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            DontDestroyOnLoad(eventSystem);
        }

        private void CreateWorld()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateWorld").Auto();
            CreateWorldRoots();
            SwitchCharacterVisual(BaselineCharacterResource);
        }

        private void CreateWorldRoots()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateWorldRoots").Auto();
            var cameraObject = new GameObject("Character Camera", typeof(Camera), typeof(AudioListener));
            worldCamera = cameraObject.GetComponent<Camera>();
            worldCamera.orthographic = true;
            worldCamera.orthographicSize = 1.08f;
            worldCamera.nearClipPlane = 0.01f;
            worldCamera.farClipPlane = 20f;
            worldCamera.clearFlags = CameraClearFlags.SolidColor;
            worldCamera.backgroundColor = Color.black;
            cameraObject.transform.position = new Vector3(0f, 0.76f, -5f);

            characterRoot = new GameObject("Manaka Character");
            var coordinateObject = new GameObject("Original Manaka Coordinate");
            originalCharacterCoordinateRoot = coordinateObject.transform;
            originalCharacterCoordinateRoot.SetParent(characterRoot.transform, false);
            originalCharacterCoordinateRoot.localPosition = new Vector3(0f, -1.26f, 0f);
            originalCharacterCoordinateRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
            originalCharacterCoordinateRoot.localScale = Vector3.one * 1.55f;
            coordinateObject.AddComponent<LovePlusNativePresentationSpace>();
            characterPresentation = coordinateObject.AddComponent<LovePlusCharacterPresentationController>();
            characterAvatar = coordinateObject.AddComponent<LovePlusCharacterAvatarController>();
            characterAvatar.Initialize(characterPresentation, ApplyOriginalUnlitMaterials);
            characterRoot.SetActive(false);
        }

        private void SwitchCharacterVisual(string unityResourcePath)
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.SwitchCharacterVisual").Auto();
            var timing = LovePlusModelLoadTiming.Start();
            var characterPrefab = LovePlus.Content.LovePlusResources.Load<GameObject>(unityResourcePath);
            if (characterPrefab == null)
            {
                Debug.LogError($"The LovePlus character GLB could not be loaded: {unityResourcePath}");
                AppendDebugResource($"Character missing {unityResourcePath}", true);
                return;
            }
            AnimationClip[] clips;
            using (new Unity.Profiling.ProfilerMarker("LovePlus.Loading.EmbeddedClips").Auto())
                clips = LovePlus.Content.LovePlusResources.LoadAll<AnimationClip>(unityResourcePath);
            if (!characterAvatar.LoadBaseVisual(characterPrefab, unityResourcePath, clips))
            {
                AppendDebugResource($"Character rejected {unityResourcePath}", true);
                return;
            }
            characterVisual = characterAvatar.ActiveVisual;
            if (presentationDatabase != null)
            {
                characterPresentation.SetDatabase(presentationDatabase);
            }

            var renderers = characterVisual.GetComponentsInChildren<Renderer>(true);
            var bounds = renderers.Length == 0 ? new Bounds() : renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }
            var viewport = worldCamera == null
                ? Vector3.zero
                : worldCamera.WorldToViewportPoint(bounds.center);
            Debug.Log(
                $"LOVEPLUS_CHARACTER_VISUAL_BOUND: resource={unityResourcePath}, " +
                $"renderers={renderers.Length}, clips={clips.Length}, " +
                $"characterAxis={characterPresentation.MotionCharacterAxis}, " +
                $"boundsCenter={bounds.center}, boundsSize={bounds.size}, viewport={viewport}, " +
                "presentationLayers=body+skirt+brow+eye+mouth");
            AppendDebugResource(
                $"Character {unityResourcePath} renderers={renderers.Length} clips={clips.Length}");
            LovePlusModelLoadTiming.Mark(timing, unityResourcePath + "/embedded-switch");
        }

        private IDisposable presentBoxFraming;

        private void ReleasePresentBoxFraming()
        {
            presentBoxFraming?.Dispose();
            presentBoxFraming = null;
        }

        private void OnPresentBoxVisibilityChanged(bool visible)
        {
            // Native 49 (fashionSetPresentBoxVisible) toggles the held box prop
            // without changing the active character camera's FOV or vertical framing.
            ReleasePresentBoxFraming();
        }

        private void OnFashionItemVisualStateRequested(LovePlusFashionItemVisualState state)
        {
            if (state != null && !state.HasCommittedFashion)
                characterPresentation?.SetAutomaticFashionItems(state.StoryGirlAxis, state.ActiveItems);
            if (state == null || state.HasCommittedFashion ||
                scenarioFashionSession == null ||
                !IsExternalFashionSurfaceActive())
            {
                return;
            }
            _ = ApplyExternalItemStateAsync(
                state,
                ++scenarioFashionGeneration);
        }

        private async System.Threading.Tasks.Task ApplyExternalItemStateAsync(
            LovePlusFashionItemVisualState state,
            int generation)
        {
            try
            {
                await scenarioFashionSession.ApplyItemStateAsync(state);
                if (generation != scenarioFashionGeneration ||
                    !IsExternalFashionSurfaceActive() ||
                    !scenarioFashionSession.HasLoadedExternalModel)
                {
                    return;
                }
                scenarioFashionSession.SetVisible(characterRoot.activeSelf);
                AppendDebugResource(
                    "External item fashion " +
                    $"girl={state.StoryGirlAxis} " +
                    $"items=[{string.Join(",", state.ActiveItems)}] " +
                    $"components=[{string.Join(",", scenarioFashionSession.ActiveFashionComponentIds)}]");
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is InvalidDataException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                Debug.LogError(
                    $"LOVEPLUS_EXTERNAL_ITEM_FASHION_FAILED: {exception}",
                    this);
                AppendDebugResource(
                    "External item fashion failed: " + exception.Message,
                    true);
            }
        }

        private bool IsExternalFashionSurfaceActive() =>
            scenarioSessionActive || instructionDebugPage?.IsVisible == true;

        public static string[] ResolveEmbeddedFashionReplacementRoles(
            LovePlusFashionResolution resolution)
            => LovePlusFashionVisualAssembler.ReplacementRoles(resolution);

        private void OnFashionCommitted(LovePlusCommittedFashionState state)
        {
            if (state != null)
                characterPresentation?.SetAutomaticFashionItems(state.StoryGirlAxis, state.NativeActiveItemOrder);
            if (state != null && characterPresentation != null &&
                characterPresentation.MotionCharacterAxis == LovePlusCharacterAxes.PresentationAxisFromStoryGirl(state.StoryGirlAxis))
            {
                characterPresentation.MotionModelVariantAxis = LovePlusNativeMotionCatalog.VariantForClothing(state);
            }
            if (!IsExternalFashionSurfaceActive() || state == null ||
                scenarioFashionSession == null)
            {
                return;
            }
            _ = ApplyExternalScenarioFashionAsync(
                state,
                ++scenarioFashionGeneration);
        }

        private void OnFashionAppearanceChanged(
            LovePlusFashionAppearanceState state)
        {
            if (!IsExternalFashionSurfaceActive() || state == null ||
                scenarioFashionSession == null)
            {
                return;
            }
            _ = ApplyExternalScenarioAppearanceAsync(
                state,
                ++scenarioFashionGeneration);
        }

        private async System.Threading.Tasks.Task
            ApplyExternalScenarioAppearanceAsync(
                LovePlusFashionAppearanceState state,
                int generation)
        {
            try
            {
                await scenarioFashionSession.ApplyAppearanceStateAsync(state);
                if (generation != scenarioFashionGeneration ||
                    !IsExternalFashionSurfaceActive() ||
                    !scenarioFashionSession.HasLoadedExternalModel)
                {
                    return;
                }
                scenarioFashionSession.SetVisible(characterRoot.activeSelf);
                AppendDebugResource(
                    $"External appearance girl={state.StoryGirlAxis} " +
                    $"hair={state.HairResolution?.Selector.ToString() ?? "base"} " +
                    $"RGB=[{string.Join(",", state.HairColor)}]");
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is InvalidDataException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                Debug.LogError(
                    $"LOVEPLUS_SCENARIO_EXTERNAL_APPEARANCE_FAILED: {exception}",
                    this);
                AppendDebugResource(
                    "External appearance failed: " + exception.Message,
                    true);
            }
        }

        private async System.Threading.Tasks.Task ApplyExternalScenarioFashionAsync(
            LovePlusCommittedFashionState state,
            int generation)
        {
            try
            {
                await scenarioFashionSession.ApplyFashionStateAsync(state);
                if (generation != scenarioFashionGeneration ||
                    !IsExternalFashionSurfaceActive() ||
                    !scenarioFashionSession.HasLoadedExternalModel)
                {
                    return;
                }
                scenarioFashionSession.SetVisible(characterRoot.activeSelf);
                AppendDebugResource(
                    $"External fashion {state.Resolution.Selector} " +
                    $"girl={state.StoryGirlAxis} " +
                    $"model={scenarioFashionSession.CurrentVariantId}");
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is InvalidDataException ||
                exception is InvalidOperationException ||
                exception is ArgumentException)
            {
                Debug.LogError(
                    $"LOVEPLUS_SCENARIO_EXTERNAL_FASHION_FAILED: {exception}",
                    this);
                AppendDebugResource(
                    $"External fashion failed selector={state.Resolution.Selector}: " +
                    exception.Message,
                    true);
            }
        }

        private static string BaseResourceForPresentationAxis(int presentationAxis)
        {
            switch (presentationAxis)
            {
                case 0:
                    return OpeningCharacterResources[0];
                case 1:
                    return OpeningCharacterResources[2];
                case 2:
                    return OpeningCharacterResources[1];
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(presentationAxis), presentationAxis,
                        "LovePlus presentation axis must be 0..2.");
            }
        }

        public static void ApplyOriginalUnlitMaterials(GameObject character)
        {
            LovePlusModelSkinning.Configure(character);
            var shader = LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/CharacterUnlit");
            var faceOverlayShader = LovePlus.Content.LovePlusResources.Load<Shader>(
                "LovePlusDemo/Shaders/CharacterUnlitFaceOverlay");
            var eyeShader = LovePlus.Content.LovePlusResources.Load<Shader>(
                "LovePlusDemo/Shaders/CharacterUnlitEye");
            var hairShader = LovePlus.Content.LovePlusResources.Load<Shader>(
                "LovePlusDemo/Shaders/CharacterUnlitHair");
            if (shader == null || faceOverlayShader == null ||
                eyeShader == null || hairShader == null)
            {
                Debug.LogError(
                    "LovePlus character shaders could not be loaded: " +
                    $"base={shader != null}, faceOverlay={faceOverlayShader != null}, " +
                    $"eye={eyeShader != null}, hair={hairShader != null}.");
                return;
            }

            var converted = new Dictionary<Material, Material>();
            var faceOverlays = 0;
            var eyeComposites = 0;
            var hairComposites = 0;
            var renderers = character.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                var sourceMaterials = renderer.sharedMaterials;
                var unlitMaterials = new Material[sourceMaterials.Length];
                for (var index = 0; index < sourceMaterials.Length; index++)
                {
                    var source = sourceMaterials[index];
                    if (source == null)
                    {
                        continue;
                    }

                    if (!converted.TryGetValue(source, out var unlit))
                    {
                        var originalTexture = FindOriginalTexture(source);
                        var facePrefix = OriginalFaceTexturePrefix(originalTexture);
                        if (facePrefix != '\0' &&
                            string.Equals(
                                originalTexture.name,
                                $"Textures__{facePrefix}_eye",
                                StringComparison.Ordinal))
                        {
                            var wetLayer = LoadOriginalFaceLayer(facePrefix, "eye_uru");
                            var lightLayer = LoadOriginalFaceLayer(facePrefix, "eye_light");
                            if (wetLayer == null || lightLayer == null)
                            {
                                Debug.LogError(
                                    $"LOVEPLUS_EYE_LAYERS_MISSING: character={facePrefix}, " +
                                    $"wet={wetLayer != null}, light={lightLayer != null}");
                            }
                            unlit = new Material(eyeShader)
                            {
                                name = $"{source.name} (recovered eye channel compositor)",
                                mainTexture = originalTexture,
                                color = Color.white
                            };
                            unlit.SetTexture("_EyeWetTex", wetLayer);
                            unlit.SetTexture("_EyeLightTex", lightLayer);
                            eyeComposites++;
                        }
                        else if (facePrefix != '\0' &&
                            IsOriginalFaceOverlayTextureName(originalTexture.name))
                        {
                            var overlay = LoadOriginalFaceLayer(facePrefix, "face_02");
                            if (overlay == null)
                            {
                                Debug.LogError(
                                    $"LOVEPLUS_FACE_OVERLAY_MISSING: character={facePrefix}");
                            }
                            unlit = new Material(faceOverlayShader)
                            {
                                name = $"{source.name} (original brow and eyelid overlay)",
                                color = Color.white
                            };
                            ConfigureOriginalFaceOverlayMaterial(
                                unlit,
                                originalTexture,
                                overlay,
                                facePrefix);
                            faceOverlays++;
                        }
                        else if (IsOriginalHairTexture(originalTexture))
                        {
                            unlit = new Material(hairShader)
                            {
                                name = $"{source.name} (recovered hair compositor)",
                            };
                            ConfigureOriginalHairMaterial(
                                unlit,
                                originalTexture);
                            hairComposites++;
                        }
                        else
                        {
                            unlit = new Material(shader)
                            {
                                name = $"{source.name} (original unlit)"
                            };
                            ConfigureOriginalBaseMaterial(
                                unlit,
                                source.name,
                                originalTexture);
                        }
                        converted.Add(source, unlit);
                    }

                    unlitMaterials[index] = unlit;
                }

                renderer.sharedMaterials = unlitMaterials;
            }

            Debug.Log(
                $"LOVEPLUS_UNLIT_MATERIALS: total={converted.Count}, " +
                $"faceOverlays={faceOverlays}, eyeComposites={eyeComposites}, " +
                $"hairComposites={hairComposites}");
        }

        public static bool IsOriginalFaceOverlayTextureName(string textureName) =>
            LovePlusOriginalMaterialConfiguration.IsOriginalFaceOverlayTextureName(textureName);

        public static void ConfigureOriginalFaceOverlayMaterial(
            Material material,
            Texture maskTexture,
            Texture detailTexture,
            char characterPrefix,
            bool requireOriginalTextureArchive = false) =>
            LovePlusOriginalMaterialConfiguration.ConfigureOriginalFaceOverlayMaterial(
                material,
                maskTexture,
                detailTexture,
                characterPrefix,
                requireOriginalTextureArchive);

        public static void ConfigureOriginalBaseMaterial(
            Material material,
            string sourceMaterialName,
            Texture originalTexture) =>
            LovePlusOriginalMaterialConfiguration.ConfigureOriginalBaseMaterial(
                material, sourceMaterialName, originalTexture);

        public static char OriginalCharacterPrefix(string characterId) =>
            LovePlusOriginalMaterialConfiguration.OriginalCharacterPrefix(characterId);

        private static bool IsOriginalHairTexture(Texture texture) =>
            texture != null &&
            IsOriginalHairBaseTextureName(texture.name);

        public static bool IsOriginalHairBaseTextureName(string textureName) =>
            LovePlusOriginalMaterialConfiguration.IsOriginalHairBaseTextureName(textureName);

        public static void ConfigureOriginalHairMaterial(
            Material material,
            Texture originalTexture) =>
            LovePlusOriginalMaterialConfiguration.ConfigureOriginalHairMaterial(material, originalTexture, false);

        public static void ConfigureOriginalHairMaterial(
            Material material,
            Texture originalTexture,
            bool requireOriginalTextureArchive) =>
            LovePlusOriginalMaterialConfiguration.ConfigureOriginalHairMaterial(
                material, originalTexture, requireOriginalTextureArchive);

        private static char OriginalCharacterTexturePrefix(Texture texture) =>
            LovePlusOriginalMaterialConfiguration.OriginalCharacterTexturePrefix(texture);

        internal static Color DefaultOriginalHairColor(char prefix) =>
            LovePlusOriginalMaterialConfiguration.DefaultOriginalHairColor(prefix);

        private static Texture2D LoadOriginalHairSpecularLayer(
            string baseTextureName) =>
            LovePlusOriginalMaterialConfiguration.LoadOriginalHairSpecularLayer(baseTextureName);

        public static void ApplyFashionMaterialState(
            GameObject character,
            LovePlusFashionVisualState state)
        {
            if (state == null)
            {
                return;
            }
            ApplyFashionMaterialState(
                character,
                state.HairColor,
                state.SuntanMode,
                state.SuntanStrength,
                state.ColorKind);
        }

        public static void ApplyFashionMaterialState(
            GameObject character,
            LovePlusCommittedFashionState state)
        {
            if (state == null)
            {
                return;
            }
            ApplyFashionMaterialState(
                character,
                state.HairColor,
                state.SuntanMode,
                state.SuntanStrength,
                state.ColorKind);
        }

        public static void ApplyFashionMaterialState(
            GameObject character,
            IReadOnlyList<uint> hairState,
            uint suntanMode,
            uint? suntanStrength,
            byte colorKind = 0)
        {
            using var profile = FashionMaterialStateMarker.Auto();
            if (character == null || hairState == null || hairState.Count != 3)
            {
                return;
            }
            var hairColor = new Color32(
                checked((byte)hairState[0]),
                checked((byte)hairState[1]),
                checked((byte)hairState[2]),
                byte.MaxValue);
            var suntanLevel = suntanMode == 0
                ? 0u
                : Math.Min(suntanStrength ?? 1u, 3u);

            foreach (var renderer in character.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    ApplyFashionMaterialStateToMaterial(
                        material,
                        hairColor,
                        suntanMode,
                        suntanStrength,
                        colorKind);
                }
            }
            Debug.Log(
                $"LOVEPLUS_FASHION_MATERIAL_STATE: " +
                $"hair=[{string.Join(",", hairState)}], " +
                $"suntan={suntanMode}, " +
                $"level={suntanLevel}");
        }

        internal static void ApplyFashionMaterialStateToMaterial(
            Material material,
            Color hairColor,
            uint suntanMode,
            uint? suntanStrength,
            byte colorKind = 0)
        {
            if (material == null)
            {
                return;
            }
            var texture = FindOriginalTexture(material);
            if (material.HasProperty("_HairColor") &&
                (IsOriginalHairTexture(texture) ||
                 (material.HasProperty("_LovePlusFastTev") &&
                  material.GetFloat("_LovePlusFastTev") == 5)))
            {
                material.SetColor("_HairColor", hairColor);
            }
            // 0x5ba1cc writes constant 1 to every model material,
            // including the face mask branch, not only the hair mesh.
            if (material.HasProperty("_FaceConstant1"))
                material.SetColor("_FaceConstant1", hairColor);
            LovePlusNativeMaterialState.ApplyConstant1(material, hairColor);
            LovePlusNativeMaterialState.ApplyConstant5(material, colorKind);
            LovePlusNativeMaterialState.Apply(material, suntanMode, suntanStrength);
        }

        private static readonly Unity.Profiling.ProfilerMarker FashionMaterialStateMarker =
            new Unity.Profiling.ProfilerMarker("LovePlus.Appearance.MaterialState");

        private static char OriginalFaceTexturePrefix(Texture texture)
        {
            return OriginalCharacterTexturePrefix(texture);
        }

        private static Texture2D LoadOriginalFaceLayer(char prefix, string suffix) =>
            LovePlus.Content.LovePlusResources.Load<Texture2D>(
                $"LovePlusDemo/Characters/FaceLayers/{prefix}_{suffix}");

        private static Texture FindOriginalTexture(Material material)
        {
            var textureProperties = new[] { "_BaseColorTexture", "baseColorTexture", "_BaseMap", "_MainTex" };
            foreach (var property in textureProperties)
            {
                if (!material.HasProperty(property))
                {
                    continue;
                }

                var texture = material.GetTexture(property);
                if (texture != null)
                {
                    return texture;
                }
            }

            return Texture2D.whiteTexture;
        }

        private void CreateCanvas()
        {
            var canvasObject = new GameObject("LovePlus UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(240f, 320f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f;

            fullBleedBackdrop = CreateRectObject("Full Bleed Backdrop", canvas.transform);
            Stretch((RectTransform)fullBleedBackdrop.transform);
            var backdropImage = fullBleedBackdrop.AddComponent<Image>();
            backdropImage.color = Paper;
            backdropImage.raycastTarget = false;

            // Scene artwork covers cutouts and navigation edges; controls keep
            // their safe-area inset above this layer.
            var artwork = CreateRectObject("Fullscreen Scenario Artwork", canvas.transform);
            scenarioArtworkRoot = (RectTransform)artwork.transform;
            Stretch(scenarioArtworkRoot);
            artwork.AddComponent<RectMask2D>();

            var safeArea = CreateRectObject("Android Safe Area", canvas.transform);
            safeAreaRoot = (RectTransform)safeArea.transform;
            Stretch(safeAreaRoot);
            safeArea.AddComponent<LovePlusSafeArea>();
            debugFrameRate = LovePlusDebugFrameRate.Attach(safeAreaRoot, IsFpsOverlayEnabled);
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            debugFrameRate.RequestedSamples = () => gameSettings == null ? 1 : gameSettings.WorldSamples;
            debugFrameRate.WorldSamples = () => worldResolution == null ? 1 : worldResolution.ActiveSamples;
            debugFrameRate.WorldSize = () =>
            {
                if (worldCamera == null || !worldCamera.isActiveAndEnabled) return Vector2Int.zero;
                var size = worldResolution == null ? Vector2Int.zero : worldResolution.ActiveSize;
                return size != Vector2Int.zero ? size : new Vector2Int(worldCamera.pixelWidth, worldCamera.pixelHeight);
            };
#endif
        }

        private void CreateTitleScreen()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateTitleScreen").Auto();
            // Title artwork is full bleed. Interactive screens remain under
            // Android Safe Area, but the recovered grid must reach cutouts and
            // navigation edges on a tall portrait display.
            titleRoot = CreateRectObject("Title Screen", canvas.transform);
            Stretch((RectTransform)titleRoot.transform);
            var titlePaper = titleRoot.AddComponent<Image>();
            titlePaper.color = Color.white;
            titlePaper.raycastTarget = false;
            var backgroundViewport = CreateRectObject(
                "Android Fullscreen Title Background", titleRoot.transform);
            titleBackgroundViewportRoot = (RectTransform)backgroundViewport.transform;
            Stretch(titleBackgroundViewportRoot);
            var backgroundBase = backgroundViewport.AddComponent<Image>();
            backgroundBase.color = new Color32(195, 204, 208, 255);
            backgroundBase.raycastTarget = false;
            backgroundViewport.AddComponent<RectMask2D>();
            // C_com_bg_07_01 is authored with Clamp addressing. uGUI's Tiled
            // mode stretches its edge texels on Android, so repeat the native
            // 256x256 sprite explicitly instead of changing its import mode.
            // Five rows cover tall portrait screens while the RectMask clips
            // the excess without stretching the original grid cells.
            for (var row = -2; row <= 2; row++)
            {
                var grid = AddImage(
                    $"Fullscreen Original Gray Grid {row + 3}",
                    backgroundViewport.transform,
                    "LovePlusDemo/UI/Title/Backgrounds/BG07/C_com_bg_07_01",
                    new Vector2(0f, row * 256f), new Vector2(256f, 256f));
                grid.preserveAspect = false;
                grid.color = new Color32(255, 238, 238, 255);
            }

            var viewport = CreateRectObject("3DS Right Screen 240x320", titleRoot.transform);
            titleViewportRoot = (RectTransform)viewport.transform;
            SetRect(titleViewportRoot, Vector2.zero, new Vector2(240f, 320f));
            var viewportImage = viewport.AddComponent<Image>();
            // Keep the fixed 3DS viewport as a clipping container only. An
            // opaque fill here would cover the full-screen repeated BG07 grid
            // through the middle of tall Android displays.
            viewportImage.color = Color.clear;
            viewportImage.raycastTarget = false;
            viewport.AddComponent<RectMask2D>();
            titleBackgroundRoots.Clear();
            titleBackgroundPlayers.Clear();
            titleBackgroundActs.Clear();
            var backgroundMotes = new List<RectTransform>();
            if (!CreateOriginalTitleBackgroundVariants())
            {
                CreateTitleBackgroundVariant(2, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_02_01", "C_com_bg_02_02", "C_com_bg_02_03",
                    "C_com_bg_02_04", "C_com_bg_02_05", "C_com_bg_02_06",
                    "C_com_bg_02_07", "C_com_bg_02_08"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(5, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_05_02", "C_com_bg_05_03", "C_com_bg_05_04",
                    "C_com_bg_05_05", "C_com_bg_05_06"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(7, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_00_02", "C_com_bg_00_03", "C_com_bg_00_04",
                    "C_com_bg_00_05"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(9, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_09_02", "C_com_bg_09_03", "C_com_bg_09_04",
                    "C_com_bg_09_05", "C_com_bg_09_06", "C_com_bg_09_07",
                    "C_com_bg_09_08"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(10, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_10_02", "C_com_bg_10_03", "C_com_bg_10_04",
                    "C_com_bg_10_05", "C_com_bg_10_06", "C_com_bg_10_07",
                    "C_com_bg_10_08", "C_com_bg_10_09"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(11, "C_com_bg_11_00", new[]
                {
                    "C_com_bg_11_01", "C_com_bg_11_02", "C_com_bg_11_03",
                    "C_com_bg_11_04", "C_com_bg_11_05", "C_com_bg_11_06",
                    "C_com_bg_11_07", "C_com_bg_11_08", "C_com_bg_11_09"
                }, backgroundMotes);
                CreateTitleBackgroundVariant(12, "C_com_bg_07_01", new[]
                {
                    "C_com_bg_12_02", "C_com_bg_12_03", "C_com_bg_12_04"
                }, backgroundMotes);
            }

            LovePlusBclanPanePlayer horizontalLinePlayer = null;
            LovePlusBclanPanePlayer verticalLinePlayer = null;
            LovePlusBclanPanePlayer highlightMarkPlayer = null;
            LovePlusBclanDocument horizontalLineAct = null;
            LovePlusBclanDocument verticalLineAct = null;
            LovePlusBclanDocument highlightMarkAct = null;
            if (!CreateOriginalTitleCommonBackground(
                    out horizontalLinePlayer,
                    out horizontalLineAct,
                    out verticalLinePlayer,
                    out verticalLineAct,
                    out highlightMarkPlayer,
                    out highlightMarkAct))
            {
                AddSolidImage(
                    "Title Cross Vertical (fallback)", titleViewportRoot, Color.white,
                    Vector2.zero, new Vector2(106f, 320f));
                AddSolidImage(
                    "Title Cross Horizontal (fallback)", titleViewportRoot, Color.white,
                    Vector2.zero, new Vector2(240f, 94f));
            }
            titleFullscreenVerticalBarRoot = titleRoot.transform.Find(
                "Native Title horizontal-line") as RectTransform;
            var horizontalBarRoot = titleRoot.transform.Find(
                "Native Title vertical-line") as RectTransform;
            var highlightMarksRoot = titleRoot.transform.Find(
                "Native Title highlight-marks") as RectTransform;
            SetTitleBandOffset(horizontalBarRoot);
            SetTitleBandOffset(highlightMarksRoot);
            // The cross must fill the phone, but remain behind the fixed 3DS
            // interaction viewport so its opaque horizontal strip cannot hide
            // the Touch Start animation.
            titleViewportRoot.SetAsLastSibling();

            var introRoot = CreateRectObject("Title Intro", titleRoot.transform);
            Stretch((RectTransform)introRoot.transform);
            var introGroup = introRoot.AddComponent<CanvasGroup>();
            var logoLayer = CreateRectObject("Title Logo Layer", introRoot.transform);
            Stretch((RectTransform)logoLayer.transform);
            var logoGroup = logoLayer.AddComponent<CanvasGroup>();

            titleTouchRoot = CreateRectObject("Touch Start", titleRoot.transform);
            var touchRect = (RectTransform)titleTouchRoot.transform;
            SetRect(touchRect, Vector2.zero, new Vector2(240f, 320f));
            // The native text pane sits 85 units below its component origin.
            // Move its parent so the BCLAN animation keeps its original coordinates.
            SetBottomCentred(touchRect, TitleTouchCenterFromBottom + 85f);
            var touchGroup = titleTouchRoot.AddComponent<CanvasGroup>();
            LovePlusBclanPanePlayer logoPlayer = null;
            LovePlusBclanPanePlayer touchPlayer = null;
            LovePlusBclanPanePlayer copyrightPlayer = null;
            LovePlusBclanDocument logoAct = null;
            LovePlusBclanDocument touchAct = null;
            LovePlusBclanDocument copyrightAct = null;
            if (!CreateOriginalTitleStateA(
                    logoLayer.transform,
                    introRoot.transform,
                    titleTouchRoot.transform,
                    out logoPlayer,
                    out logoAct,
                    out touchPlayer,
                    out touchAct,
                    out copyrightPlayer,
                    out copyrightAct))
            {
                AddImage(
                    "LovePlus Logo (fallback)", logoLayer.transform,
                    "LovePlusDemo/UI/Title/Title_Logo01",
                    Vector2.zero, new Vector2(184f, 64f));
                AddImage(
                    "LovePlus Subtitle (fallback)", logoLayer.transform,
                    "LovePlusDemo/UI/Title/Title_Logo02",
                    new Vector2(-30f, -28f), new Vector2(128f, 16f));
                var touchText = (RectTransform)CreateRectObject(
                    "Touch Start Text (fallback)", titleTouchRoot.transform).transform;
                SetRect(touchText, new Vector2(0f, -85f), new Vector2(76f, 12f));
                TryCreateTitleLiveText("Pic_btn01_text", touchText);
                var copyrightText = (RectTransform)CreateRectObject(
                    "Copyright (fallback)", introRoot.transform).transform;
                SetRect(copyrightText, new Vector2(0f, -112f), new Vector2(218f, 28f));
                TryCreateTitleLiveText("Pic_Copyright", copyrightText);
            }
            SetTitleBandOffset(
                logoLayer.transform.Find("Native Title logo") as RectTransform);
            var copyrightRoot = introRoot.transform.Find(
                "Native Title copyright") as RectTransform;
            if (copyrightRoot == null)
            {
                copyrightRoot = introRoot.transform.Find(
                    "Copyright (fallback)") as RectTransform;
            }
            SetBottomCentred(copyrightRoot, TitleCopyrightCenterFromBottom);
            var touchButton = AddTransparentButton(
                "Touch Anywhere", titleTouchRoot.transform,
                Vector2.zero, new Vector2(240f, 320f));
            touchButton.interactable = false;

            var touchSurface = CreateRectObject(
                "Title Fullscreen Touch Surface", titleRoot.transform);
            Stretch((RectTransform)touchSurface.transform);
            var touchSurfaceGroup = touchSurface.AddComponent<CanvasGroup>();
            var fullscreenTouchButton = AddTransparentButton(
                "Touch Anywhere Fullscreen", touchSurface.transform,
                Vector2.zero, Vector2.zero);
            Stretch(fullscreenTouchButton.GetComponent<RectTransform>());

            titleMenuRoot = CreateRectObject("Original Title Menu", titleViewportRoot);
            Stretch((RectTransform)titleMenuRoot.transform);
            var menuGroup = titleMenuRoot.AddComponent<CanvasGroup>();
            CreateTitleAnimatedMenuHeading(titleMenuRoot.transform);
            var buttonPositions = new[]
            {
                new Vector2(0f, 51f),
                new Vector2(0f, 93f),
                new Vector2(0f, 9f),
                new Vector2(0f, -117f),
                new Vector2(0f, -33f),
                new Vector2(0f, -75f)
            };
            var buttonRects = new RectTransform[buttonPositions.Length];
            var buttonEffects = new Image[buttonPositions.Length];
            for (var index = 0; index < buttonPositions.Length; index++)
            {
                var captured = index;
                buttonRects[index] = CreateTitleAnimatedMenuButton(
                    titleMenuRoot.transform, index, buttonPositions[index],
                    () => titlePresentation.OnMenuButton(captured),
                    out buttonEffects[index]);
            }
            titleSaveStatusText = AddText(
                "Portable Process Status", titleMenuRoot.transform, string.Empty, 8,
                new Color(0.25f, 0.48f, 0.49f), new Vector2(0f, -140f),
                new Vector2(220f, 16f), TextAnchor.MiddleCenter);

            var titleBgmIntroClip = ResolvePreparedTitleBgmIntroClip();
            var titleBgmLoopClip = ResolveImmediateTitleBgmLoopClip();
            var wantMobilePrebakedTitleBgm = Application.isMobilePlatform && !Application.isEditor;
            var usePrebakedTitleBgm = wantMobilePrebakedTitleBgm &&
                titleBgmIntroClip != null &&
                LovePlusBgmOutputGain.TryPrebakeClipInPlace(titleBgmIntroClip) &&
                (titleBgmLoopClip == null || LovePlusBgmOutputGain.TryPrebakeClipInPlace(titleBgmLoopClip));
            var bgmSource = usePrebakedTitleBgm
                ? LovePlusBgmOutputGain.CreatePrebakedSource(transform)
                : LovePlusBgmOutputGain.CreateSource(transform);
            bgmSource.playOnAwake = false;
            // Title calls the native BGM player with volume 127 (the recovered
            // 0..127 maximum) at code.bin 0x003c9884.
            bgmSource.volume = 1f;
            // Keep the controller alive while Title visuals are hidden so the
            // preserved BGM can complete its intro-to-loop handoff in FileSelect.
            titlePresentation = gameObject.AddComponent<LovePlusTitlePresentationController>();
            titlePresentation.Initialize(
                titleRoot,
                introGroup,
                touchGroup,
                touchSurfaceGroup,
                menuGroup,
                buttonRects,
                buttonEffects,
                backgroundMotes.ToArray(),
                characterRoot,
                originalCharacterCoordinateRoot,
                bgmSource,
                titleBgmIntroClip,
                titleBgmLoopClip,
                PlayUiSoundEffect,
                DispatchTitleSelection);
            // STRM_BGM_NLPP_001 (0x01000021) carries BCSAR archive_volume=140 (140/255)
            // and uses LovePlusNativeBackgroundMusic's 75% voice ducking when BG Girl speaks.
            titlePresentation.ConfigureBgmMix(
                140f / 255f,
                () => titleGirlPlayback != null && titleGirlPlayback.IsVoicePlaying,
                titleVoiceOutputGain);
            titlePresentation.RegisterStoryContentPreparation(PrepareTitleSaveSelection,
                () => titleSavePreparation == null || titleSavePreparation.IsCompleted, CancelTitleSavePreparation);
            titlePresentation.RegisterStateAAnimation(
                logoPlayer,
                logoAct,
                touchPlayer,
                touchAct,
                copyrightPlayer,
                copyrightAct,
                titleTouchRoot.GetComponentsInChildren<CanvasGroup>(true)
                    .FirstOrDefault(group => group.name == "Pic_btn01_text"));
            titlePresentation.RegisterTitleLogoLayer(logoGroup);
            var girlLayer = CreateRectObject("Title BG Girl", introRoot.transform);
            Stretch((RectTransform)girlLayer.transform);
            girlLayer.transform.SetSiblingIndex(logoLayer.transform.GetSiblingIndex() + 1);
            var girlImage = girlLayer.AddComponent<RawImage>();
            girlImage.raycastTarget = false;
            var girlComposite = girlLayer.AddComponent<LovePlusTitleGirlComposite>();
            girlComposite.Initialize(girlImage);
            girlComposite.SetCameraBindingObserver(camera =>
                scenarioFashionSession?.BindSecondaryCharacterCamera(camera));
            titlePresentation.RegisterTitleGirlComposite(girlComposite);
            // Inside Intro: logo, full-screen portrait, copyright/version.
            // Touch Start/menu follow Intro; the background precedes it.
            titleViewportRoot.SetAsLastSibling();
            titleTouchRoot.transform.SetAsLastSibling();
            touchSurface.transform.SetAsLastSibling();
            titlePresentation.RegisterCommonBackgroundAnimation(
                horizontalLinePlayer,
                horizontalLineAct,
                verticalLinePlayer,
                verticalLineAct,
                highlightMarkPlayer,
                highlightMarkAct);
            RegisterTitleAnimatedControls(fullscreenTouchButton, touchButton);
            foreach (var pair in titleBackgroundPlayers)
            {
                titlePresentation.RegisterBackgroundAnimation(
                    pair.Key, pair.Value, titleBackgroundActs[pair.Key]);
            }
            fullscreenTouchButton.onClick.AddListener(titlePresentation.OnTouchStart);
            InitializeTitleFullscreenExtension();
            UpdateTitleFullscreenLayout();
            titlePresentation.Hide();
        }

        private static bool IsValidTitlePresentationPack(LovePlusTitlePresentationPack pack) =>
            pack?.schema == "loveplus-title-presentation-pack-v1" &&
            pack.backgrounds != null &&
            pack.backgrounds.Length == 8 &&
            !pack.backgrounds.Any(value =>
                value?.layout?.schema != LovePlusUiLayoutDocument.SupportedSchema ||
                value.animation?.sections?.pai1 == null);

        private bool TryResolvePreviewTitleBackgroundVariantDuringCopyright(out int variant)
        {
            variant = 0;
            if (titlePackPreparation == null || !titlePackPreparation.IsCompletedSuccessfully ||
                titleNativePreparation == null || !titleNativePreparation.IsCompletedSuccessfully)
            {
                return false;
            }
            var pack = titlePackPreparation.Result;
            if (!IsValidTitlePresentationPack(pack))
                return false;
            if (copyrightSavePreviewTask == null || !copyrightSavePreviewTask.IsCompletedSuccessfully)
                return false;
            try
            {
                var preview = copyrightSavePreviewTask.Result;
                var loaded = preview?.Item3;
                var requestedVariant = loaded?.Progression != null && loaded.StoryMode != null
                    ? LovePlusTitleBackgroundRules.Select(
                        LoverDeviceNow,
                        loaded.StoryMode.Profile,
                        loaded.Progression.ProfileConfessionDate ??
                            loaded.Progression.LoverMode.RelationshipStartedDate,
                        loaded.Progression.FriendMode.LoverGirlId)
                    : 7;
                var initialAsset = pack.backgrounds.FirstOrDefault(a => a.variant == requestedVariant) ??
                                   pack.backgrounds.FirstOrDefault(a => a.variant == 7) ??
                                   pack.backgrounds[0];
                if (initialAsset == null)
                    return false;
                variant = initialAsset.variant;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool TryResolveInitialTitleBackgroundVariantForPrewarm(
            LovePlusTitlePresentationPack pack,
            out int variant)
        {
            variant = 0;
            if (!IsValidTitlePresentationPack(pack))
                return false;
            try
            {
                var requestedVariant = persistentSession?.Progression != null && persistentSession.StoryMode != null
                    ? LovePlusTitleBackgroundRules.Select(
                        LoverLocalNow,
                        persistentSession.StoryMode.Profile,
                        persistentSession.Progression.ProfileConfessionDate ??
                            persistentSession.Progression.LoverMode.RelationshipStartedDate,
                        persistentSession.Progression.FriendMode.LoverGirlId)
                    : 7;
                var initialAsset = pack.backgrounds.FirstOrDefault(a => a.variant == requestedVariant) ??
                                   pack.backgrounds.FirstOrDefault(a => a.variant == 7) ??
                                   pack.backgrounds[0];
                if (initialAsset == null)
                    return false;
                variant = initialAsset.variant;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private AudioClip TryMaterializePreparedTitleBgmIntro()
        {
            if (preparedTitleBgmIntroClip != null)
                return preparedTitleBgmIntroClip;
            if (LovePlus.Content.LovePlusResources.TryGetCachedRomAudioClip(TitleBgmIntroResource, out var cached) && cached != null)
            {
                preparedTitleBgmIntroClip = cached;
                return cached;
            }
            if (titleBgmIntroNativeDecode == null || !titleBgmIntroNativeDecode.IsCompleted)
                return null;
            var decodeTask = titleBgmIntroNativeDecode;
            titleBgmIntroNativeDecode = null;
            if (decodeTask.IsCompletedSuccessfully)
            {
                var (clipName, nativePcm) = decodeTask.Result;
                if (nativePcm != null)
                {
                    using (nativePcm)
                    {
                        var clip = LovePlus.Content.LovePlusVorbisDecoder.CreateClip(clipName, nativePcm);
                        if (titleBgmPrebakedOffThread)
                            LovePlusBgmOutputGain.MarkClipPrebaked(clip);
                        LovePlus.Content.LovePlusResources.RegisterCachedRomAudioClip(TitleBgmIntroResource, clip);
                        preparedTitleBgmIntroClip = clip;
                        return clip;
                    }
                }
            }
            else if (decodeTask.IsFaulted)
            {
                _ = decodeTask.Exception;
            }
            return null;
        }

        private AudioClip ResolvePreparedTitleBgmIntroClip()
        {
            var clip = TryMaterializePreparedTitleBgmIntro();
            if (clip != null)
                return clip;
            if (titleBgmIntroRequest != null && titleBgmIntroRequest.isDone)
                clip = titleBgmIntroRequest.asset as AudioClip;
            clip ??= LovePlus.Content.LovePlusResources.Load<AudioClip>(TitleBgmIntroResource);
            preparedTitleBgmIntroClip = clip;
            return clip;
        }

        private AudioClip ResolveImmediateTitleBgmLoopClip()
        {
            if (preparedTitleBgmLoopClip != null)
                return preparedTitleBgmLoopClip;
            if (LovePlus.Content.LovePlusResources.TryGetCachedRomAudioClip(TitleBgmLoopResource, out var cached) && cached != null)
            {
                preparedTitleBgmLoopClip = cached;
                return cached;
            }
            if (!synchronousLoading)
                return null;
            var clip = LovePlus.Content.LovePlusResources.Load<AudioClip>(TitleBgmLoopResource);
            preparedTitleBgmLoopClip = clip;
            return clip;
        }

        private IEnumerator FinishDeferredTitleBgmLoopCoroutine()
        {
            if (preparedTitleBgmLoopClip != null)
            {
                titlePresentation?.AttachDeferredBgmLoop(preparedTitleBgmLoopClip);
                yield break;
            }

            AudioClip loopClip = null;
            if (titleBgmLoopNativeDecode != null)
            {
                while (titleBgmLoopNativeDecode != null && !titleBgmLoopNativeDecode.IsCompleted)
                    yield return null;
                if (this == null)
                    yield break;
                var decodeTask = titleBgmLoopNativeDecode;
                titleBgmLoopNativeDecode = null;
                if (decodeTask != null && decodeTask.IsCompletedSuccessfully)
                {
                    var (clipName, nativePcm) = decodeTask.Result;
                    if (nativePcm != null)
                    {
                        using (nativePcm)
                        {
                            yield return LovePlus.Content.LovePlusVorbisDecoder.CreateClipChunkedCoroutine(
                                clipName,
                                nativePcm,
                                maxSliceMs: 2,
                                created => loopClip = created);
                        }
                        if (loopClip != null)
                        {
                            if (titleBgmPrebakedOffThread)
                                LovePlusBgmOutputGain.MarkClipPrebaked(loopClip);
                            LovePlus.Content.LovePlusResources.RegisterCachedRomAudioClip(TitleBgmLoopResource, loopClip);
                        }
                    }
                }
                else if (decodeTask != null && decodeTask.IsFaulted)
                {
                    _ = decodeTask.Exception;
                }
            }
            else if (titleBgmLoopRequest != null)
            {
                while (!titleBgmLoopRequest.isDone)
                    yield return null;
                if (this == null)
                    yield break;
                loopClip = titleBgmLoopRequest.asset as AudioClip;
                if (loopClip != null && Application.isMobilePlatform && !Application.isEditor)
                    LovePlusBgmOutputGain.TryPrebakeClipInPlace(loopClip);
            }

            if (this == null)
                yield break;
            if (loopClip == null)
            {
                loopClip = LovePlus.Content.LovePlusResources.Load<AudioClip>(TitleBgmLoopResource);
                if (loopClip != null && Application.isMobilePlatform && !Application.isEditor)
                    LovePlusBgmOutputGain.TryPrebakeClipInPlace(loopClip);
            }
            preparedTitleBgmLoopClip = loopClip;
            if (loopClip != null)
                titlePresentation?.AttachDeferredBgmLoop(loopClip);
        }

        private void DisposeUnconsumedTitleBgmNativeDecodes()
        {
            static void DisposeDecodeTask(Task<(string Name, LovePlus.Content.LovePlusVorbisDecoder.NativeDecodedPcm Pcm)> task)
            {
                if (task == null)
                    return;
                if (task.IsCompletedSuccessfully)
                {
                    task.Result.Pcm?.Dispose();
                }
                else if (task.IsFaulted)
                {
                    _ = task.Exception;
                }
                else
                {
                    _ = task.ContinueWith(t =>
                    {
                        if (t.IsCompletedSuccessfully)
                            t.Result.Pcm?.Dispose();
                        else if (t.IsFaulted)
                            _ = t.Exception;
                    }, TaskScheduler.Default);
                }
            }

            var introTask = titleBgmIntroNativeDecode;
            titleBgmIntroNativeDecode = null;
            DisposeDecodeTask(introTask);

            var loopTask = titleBgmLoopNativeDecode;
            titleBgmLoopNativeDecode = null;
            DisposeDecodeTask(loopTask);
        }

        private IEnumerator PrewarmTitlePackSpritesCoroutine(
            LovePlusTitlePresentationPack pack,
            int activeVariant,
            System.Diagnostics.Stopwatch budget,
            long maxFrameMs,
            Func<long> dynamicBudgetMs,
            Func<bool> shouldContinue)
        {
            if (!IsValidTitlePresentationPack(pack))
                yield break;
            LovePlusTitleOrnamentArt.EnsureCatalogLoaded();
            LovePlusTitleMenuArt.EnsureCatalogLoaded();

            var resources = CollectTitlePackSpriteResources(pack, activeVariant);
            for (var i = 0; i < resources.Count; i++)
            {
                if (shouldContinue != null && !shouldContinue())
                    yield break;
                var id = resources[i];
                if (!prewarmedTitlePackSprites.Add(id))
                    continue;
                var limitMs = dynamicBudgetMs?.Invoke() ?? maxFrameMs;
                if (budget != null && budget.ElapsedMilliseconds >= limitMs)
                {
                    yield return null;
                    budget.Restart();
                    if (shouldContinue != null && !shouldContinue())
                        yield break;
                }
                LoadTitleTextureSprite(id);
            }
        }

        private static List<string> CollectTitlePackSpriteResources(LovePlusTitlePresentationPack pack, int activeVariant)
        {
            var unique = new HashSet<string>(StringComparer.Ordinal)
            {
                "LovePlusDemo/UI/Title/Backgrounds/BG07/C_com_bg_07_01",
            };

            static void AddTexture(HashSet<string> target, string prefix, string rawTexture)
            {
                if (string.IsNullOrEmpty(rawTexture))
                    return;
                var stem = Path.GetFileNameWithoutExtension(rawTexture);
                if (!string.IsNullOrEmpty(stem))
                    target.Add(prefix + stem);
            }

            static void AddLayoutAndActs(
                HashSet<string> target,
                string prefix,
                LovePlusUiLayoutDocument layout,
                bool skipLiveTextPanes,
                IEnumerable<LovePlus.UiAnimation.LovePlusBclanDocument> acts)
            {
                if (layout?.panes != null)
                {
                    for (var i = 0; i < layout.panes.Length; i++)
                    {
                        var pane = layout.panes[i];
                        if (pane == null || pane.type != "pic1" || string.IsNullOrEmpty(pane.default_texture))
                            continue;
                        if (skipLiveTextPanes && (pane.name == "Pic_btn01_text" || pane.name == "Pic_Copyright"))
                            continue;
                        AddTexture(target, prefix, pane.default_texture);
                    }
                }
                if (layout?.textures != null)
                {
                    for (var i = 0; i < layout.textures.Length; i++)
                        AddTexture(target, prefix, layout.textures[i]);
                }
                if (acts == null)
                    return;
                foreach (var act in acts)
                {
                    var textures = act?.sections?.pai1?.textures;
                    if (textures == null)
                        continue;
                    for (var i = 0; i < textures.Length; i++)
                        AddTexture(target, prefix, textures[i]);
                }
            }

            var bgAsset = pack.backgrounds.FirstOrDefault(a => a != null && a.variant == activeVariant) ??
                          pack.backgrounds.FirstOrDefault(a => a != null && a.variant == 7) ??
                          pack.backgrounds[0];
            if (bgAsset != null)
            {
                AddLayoutAndActs(
                    unique,
                    $"LovePlusDemo/UI/Title/Backgrounds/BG{bgAsset.variant:00}/",
                    bgAsset.layout,
                    skipLiveTextPanes: false,
                    bgAsset.animation != null ? new[] { bgAsset.animation } : null);
            }

            var common = pack.common_background;
            if (common != null)
            {
                const string commonPrefix = "LovePlusDemo/UI/Title/Backgrounds/Common/";
                if (common.horizontal_line != null)
                    AddLayoutAndActs(unique, commonPrefix, common.horizontal_line.layout, false, new[] { common.horizontal_line.animation });
                if (common.vertical_line != null)
                    AddLayoutAndActs(unique, commonPrefix, common.vertical_line.layout, false, new[] { common.vertical_line.animation });
                if (common.highlight_marks != null)
                    AddLayoutAndActs(unique, commonPrefix, common.highlight_marks.layout, false, new[] { common.highlight_marks.animation });
            }

            const string titlePrefix = "LovePlusDemo/UI/Title/";
            var stateA = pack.state_a;
            if (stateA != null)
            {
                if (stateA.logo != null)
                    AddLayoutAndActs(unique, titlePrefix, stateA.logo.layout, true, new[] { stateA.logo.animation });
                if (stateA.touch != null)
                    AddLayoutAndActs(unique, titlePrefix, stateA.touch.layout, true, new[] { stateA.touch.animation });
                if (stateA.copyright != null)
                    AddLayoutAndActs(unique, titlePrefix, stateA.copyright.layout, true, new[] { stateA.copyright.animation });
            }

            var menu = pack.menu;
            if (menu != null)
            {
                if (menu.heading != null)
                    AddLayoutAndActs(unique, titlePrefix, menu.heading.layout, true, menu.heading.acts?.Values);
                if (menu.button != null)
                    AddLayoutAndActs(unique, titlePrefix, menu.button.layout, true, menu.button.acts?.Values);
                if (menu.buttons != null)
                {
                    for (var i = 0; i < menu.buttons.Length; i++)
                    {
                        var b = menu.buttons[i];
                        if (b == null) continue;
                        AddTexture(unique, titlePrefix, b.icon);
                        AddTexture(unique, titlePrefix, b.text);
                    }
                }
            }

            var sorted = new List<string>(unique);
            sorted.Sort(StringComparer.Ordinal);
            return sorted;
        }

        private bool CreateOriginalTitleBackgroundVariants()
        {
            var pack = titlePresentationPack;
            if (pack == null)
            {
                var source = LovePlus.Content.LovePlusResources.Load<TextAsset>(
                    "LovePlusDemo/Runtime/title_presentation_pack_v1");
                if (source == null)
                {
                    Debug.LogWarning("LOVEPLUS_TITLE_BCLAN_FALLBACK: presentation pack missing");
                    return false;
                }
                try
                {
                    pack = JsonConvert.DeserializeObject<LovePlusTitlePresentationPack>(source.text);
                }
                catch (JsonException exception)
                {
                    Debug.LogWarning("LOVEPLUS_TITLE_BCLAN_FALLBACK: " + exception.Message);
                    return false;
                }
            }
            if (pack?.schema != "loveplus-title-presentation-pack-v1" ||
                pack.backgrounds == null || pack.backgrounds.Length != 8 ||
                pack.backgrounds.Any(value =>
                    value?.layout?.schema != LovePlusUiLayoutDocument.SupportedSchema ||
                    value.animation?.sections?.pai1 == null))
            {
                Debug.LogWarning("LOVEPLUS_TITLE_BCLAN_FALLBACK: invalid presentation pack");
                return false;
            }

            titlePresentationPack = pack;
            if (synchronousLoading)
            {
                foreach (var asset in pack.backgrounds)
                {
                    CreateOriginalTitleBackgroundVariant(asset);
                }
            }
            else
            {
                var initialVariant = persistentSession != null
                    ? LovePlusTitleBackgroundRules.Select(
                        LoverLocalNow,
                        persistentSession.StoryMode.Profile,
                        persistentSession.Progression.ProfileConfessionDate ?? persistentSession.Progression.LoverMode.RelationshipStartedDate,
                        persistentSession.Progression.FriendMode.LoverGirlId)
                    : 7;
                var initialAsset = pack.backgrounds.FirstOrDefault(a => a.variant == initialVariant) ??
                                   pack.backgrounds.FirstOrDefault(a => a.variant == 7) ??
                                   pack.backgrounds[0];
                CreateOriginalTitleBackgroundVariant(initialAsset);
            }
            Debug.Log(
                "LOVEPLUS_TITLE_BCLAN_READY: variants=" +
                string.Join(",", pack.backgrounds.Select(value => value.variant)));
            return true;
        }

        private void EnsureOriginalTitleBackgroundVariant(int variant)
        {
            if (titleBackgroundRoots.ContainsKey(variant) || titlePresentationPack?.backgrounds == null ||
                titleBackgroundViewportRoot == null)
            {
                return;
            }
            var asset = titlePresentationPack.backgrounds.FirstOrDefault(value => value != null && value.variant == variant);
            if (asset == null)
                return;
            CreateOriginalTitleBackgroundVariant(asset);
            if (titlePresentation != null &&
                titleBackgroundPlayers.TryGetValue(variant, out var player) &&
                titleBackgroundActs.TryGetValue(variant, out var act))
            {
                titlePresentation.RegisterBackgroundAnimation(variant, player, act);
            }
            if (titleBackgroundExtension != null &&
                titleBackgroundRoots.TryGetValue(variant, out var createdRoot))
            {
                titleBackgroundExtension.RegisterTheme(asset, createdRoot);
                titleBackgroundExtension.RefreshNow();
            }
        }

        private void CreateOriginalTitleBackgroundVariant(
            LovePlusTitleBackgroundAsset asset)
        {
            var player = CreateOriginalTitleBackgroundVariantVisual(
                asset,
                titleBackgroundViewportRoot,
                $"Title BG{asset.variant:00}",
                out var root);
            titleBackgroundRoots.Add(asset.variant, root);
            titleBackgroundPlayers.Add(asset.variant, player);
            titleBackgroundActs.Add(asset.variant, asset.animation);
            root.SetActive(false);
        }

        private LovePlusBclanPanePlayer CreateOriginalTitleBackgroundVariantVisual(
            LovePlusTitleBackgroundAsset asset,
            Transform rootParent,
            string rootName,
            out GameObject root)
        {
            root = CreateRectObject(rootName, rootParent);
            Stretch((RectTransform)root.transform);

            var nativeCanvas = CreateRectObject("Native BCLYT Canvas", root.transform);
            var nativeRect = (RectTransform)nativeCanvas.transform;
            // The title is rendered in the rotated, right-hand 3DS screen. Its
            // pane coordinates are already authored for a 240x320 viewport even
            // though the BCLYT header retains the generic 320x240 metadata.
            SetRect(
                nativeRect,
                new Vector2(asset.x, asset.y),
                new Vector2(asset.layout.canvas_width, asset.layout.canvas_height));
            nativeRect.localRotation = Quaternion.Euler(0f, 0f, asset.rotation_z);

            return CreateTitleLayoutPanes(asset.layout, nativeRect,
                $"LovePlusDemo/UI/Title/Backgrounds/BG{asset.variant:00}/", asset.animation);
        }

        private static bool IsTitleBackgroundSurface(string textureName) =>
            string.Equals(textureName, "C_com_bg_07_00.png", StringComparison.Ordinal) ||
            string.Equals(textureName, "C_com_bg_07_01.png", StringComparison.Ordinal) ||
            string.Equals(textureName, "C_com_bg_11_00.png", StringComparison.Ordinal);

        private bool CreateOriginalTitleCommonBackground(
            out LovePlusBclanPanePlayer horizontalLinePlayer,
            out LovePlusBclanDocument horizontalLineAct,
            out LovePlusBclanPanePlayer verticalLinePlayer,
            out LovePlusBclanDocument verticalLineAct,
            out LovePlusBclanPanePlayer highlightMarkPlayer,
            out LovePlusBclanDocument highlightMarkAct)
        {
            horizontalLinePlayer = null;
            horizontalLineAct = null;
            verticalLinePlayer = null;
            verticalLineAct = null;
            highlightMarkPlayer = null;
            highlightMarkAct = null;
            var common = titlePresentationPack?.common_background;
            if (common == null ||
                !IsValidTitleStateAComponent(common.horizontal_line) ||
                !IsValidTitleStateAComponent(common.vertical_line) ||
                !IsValidTitleStateAComponent(common.highlight_marks))
            {
                Debug.LogWarning(
                    "LOVEPLUS_TITLE_COMMON_BG_FALLBACK: Package_05531 is invalid");
                return false;
            }

            const string resourcePrefix =
                "LovePlusDemo/UI/Title/Backgrounds/Common/";
            horizontalLinePlayer = CreateOriginalTitleComponent(
                common.horizontal_line, titleRoot.transform, resourcePrefix);
            verticalLinePlayer = CreateOriginalTitleComponent(
                common.vertical_line, titleRoot.transform, resourcePrefix);
            highlightMarkPlayer = CreateOriginalTitleComponent(
                common.highlight_marks, titleRoot.transform, resourcePrefix);
            horizontalLineAct = common.horizontal_line.animation;
            verticalLineAct = common.vertical_line.animation;
            highlightMarkAct = common.highlight_marks.animation;
            Debug.Log(
                "LOVEPLUS_TITLE_COMMON_BG_READY: Package_05531, " +
                $"hline={horizontalLineAct.sections.pai1.frame_size}, " +
                $"vline={verticalLineAct.sections.pai1.frame_size}, " +
                $"marks={highlightMarkAct.sections.pai1.frame_size}");
            return true;
        }

        private bool CreateOriginalTitleStateA(
            Transform logoParent,
            Transform copyrightParent,
            Transform touchParent,
            out LovePlusBclanPanePlayer logoPlayer,
            out LovePlusBclanDocument logoAct,
            out LovePlusBclanPanePlayer touchPlayer,
            out LovePlusBclanDocument touchAct,
            out LovePlusBclanPanePlayer copyrightPlayer,
            out LovePlusBclanDocument copyrightAct)
        {
            logoPlayer = null;
            logoAct = null;
            touchPlayer = null;
            touchAct = null;
            copyrightPlayer = null;
            copyrightAct = null;
            var state = titlePresentationPack?.state_a;
            if (state == null || !Mathf.Approximately(state.native_width, 240f) ||
                !Mathf.Approximately(state.native_height, 320f) ||
                !IsValidTitleStateAComponent(state.logo) ||
                !IsValidTitleStateAComponent(state.touch) ||
                !IsValidTitleStateAComponent(state.copyright))
            {
                Debug.LogWarning("LOVEPLUS_TITLE_STATE_A_FALLBACK: pack is missing or invalid");
                return false;
            }

            const string resourcePrefix = "LovePlusDemo/UI/Title/";
            logoPlayer = CreateOriginalTitleComponent(
                state.logo, logoParent, resourcePrefix);
            touchPlayer = CreateOriginalTitleComponent(
                state.touch, touchParent, resourcePrefix);
            copyrightPlayer = CreateOriginalTitleComponent(
                state.copyright, copyrightParent, resourcePrefix);
            logoAct = state.logo.animation;
            touchAct = state.touch.animation;
            copyrightAct = state.copyright.animation;
            Debug.Log(
                "LOVEPLUS_TITLE_STATE_A_READY: viewport=240x320, " +
                $"logoFrames={logoAct.sections.pai1.frame_size}, " +
                $"touchFrames={touchAct.sections.pai1.frame_size}");
            return true;
        }

        private static bool IsValidTitleStateAComponent(
            LovePlusTitleStateAComponent component) =>
            component?.layout?.schema == LovePlusUiLayoutDocument.SupportedSchema &&
            component.animation?.sections?.pai1 != null;

        private LovePlusBclanPanePlayer CreateOriginalTitleComponent(
            LovePlusTitleStateAComponent asset,
            Transform parent,
            string resourcePrefix)
        {
            var componentRoot = CreateRectObject(
                $"Native Title {asset.name}", parent);
            SetRect(
                (RectTransform)componentRoot.transform,
                new Vector2(asset.x, asset.y),
                new Vector2(asset.layout.canvas_width, asset.layout.canvas_height));
            componentRoot.transform.localRotation =
                Quaternion.Euler(0f, 0f, asset.rotation_z);
            return CreateTitleLayoutPanes(asset.layout, (RectTransform)componentRoot.transform, resourcePrefix, asset.animation);
        }

        private void CreateTitleBackgroundVariant(
            int variant,
            string baseAsset,
            IReadOnlyList<string> decorativeAssets,
            ICollection<RectTransform> motes)
        {
            var root = CreateRectObject(
                $"Title BG{variant:00}", titleBackgroundViewportRoot);
            Stretch((RectTransform)root.transform);
            titleBackgroundRoots.Add(variant, root);
            var baseImage = AddImage(
                "Native Background Base", root.transform,
                $"LovePlusDemo/UI/Title/Backgrounds/BG{variant:00}/{baseAsset}",
                Vector2.zero, new Vector2(340f, 420f));
            baseImage.preserveAspect = false;
            baseImage.color = new Color(1f, 1f, 1f, variant == 11 ? 0.20f : 0.34f);
            var positions = new[]
            {
                new Vector2(-88f, 116f), new Vector2(78f, 104f),
                new Vector2(-70f, 36f), new Vector2(92f, 18f),
                new Vector2(-96f, -70f), new Vector2(70f, -112f),
                new Vector2(-22f, -128f), new Vector2(104f, 138f),
                new Vector2(12f, 22f)
            };
            for (var index = 0; index < decorativeAssets.Count; index++)
            {
                var image = AddImage(
                    $"Native Mote {index + 1}", root.transform,
                    $"LovePlusDemo/UI/Title/Backgrounds/BG{variant:00}/" +
                    decorativeAssets[index],
                    positions[index % positions.Length],
                    new Vector2(index % 3 == 0 ? 82f : 64f, index % 3 == 0 ? 82f : 64f));
                image.color = new Color(1f, 1f, 1f, 0.42f);
                motes.Add(image.rectTransform);
            }
            root.SetActive(false);
        }

        private void RefreshTitleBackground(int variant)
        {
            EnsureOriginalTitleBackgroundVariant(variant);
            if (!titleBackgroundRoots.ContainsKey(variant))
            {
                variant = 7;
                EnsureOriginalTitleBackgroundVariant(variant);
            }
            foreach (var pair in titleBackgroundRoots)
            {
                pair.Value.SetActive(pair.Key == variant);
            }
        }

        private void CreateModelInspectionPage()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateModelInspectionPage").Auto();
            var pageRoot = CreateRectObject("Model Inspection Page", safeAreaRoot);
            Stretch((RectTransform)pageRoot.transform);
            modelInspectionPage =
                pageRoot.AddComponent<LovePlusModelInspectionPage>();
            modelInspectionPage.Initialize(
                uiFont,
                worldCamera,
                characterAvatar,
                fashionDatabase,
                characterRoot,
                ConfigureModelInspectionCharacter,
                CloseModelInspection);
        }

        private void ShowModelInspection()
        {
            if (modelInspectionPage == null) CreateModelInspectionPage();
            StopOriginalScenario();
            ResetPortableScreenBoundary("show-model-inspection");
            SetPrimaryPanelsInactive();
            fullBleedBackdrop.SetActive(false);
            backgroundPresentation.SetBackgroundVisible(false);
            modelInspectionPage.Show();
            Debug.Log("LOVEPLUS_MODEL_INSPECTION_PAGE_OPENED");
        }

        private void CloseModelInspection()
        {
            characterPresentation.SetPlaybackPaused(false);
            modelInspectionPage.Hide();
            backgroundPresentation.SetBackgroundVisible(true);
            OpenMainMenuFromOverlay();
        }

        private GameObject ConfigureModelInspectionCharacter(int character)
        {
            if (character < 0 || character >= OpeningCharacterResources.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(character));
            }

            characterRoot.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.identity);
            characterRoot.transform.localScale = Vector3.one;
            originalCharacterCoordinateRoot.localPosition =
                new Vector3(0f, -1.26f, 0f);
            originalCharacterCoordinateRoot.localRotation =
                Quaternion.Euler(0f, 180f, 0f);
            originalCharacterCoordinateRoot.localScale = Vector3.one * 1.55f;

            var presentationAxis =
                LovePlusCharacterAxes.PresentationAxisFromStoryGirl(
                    checked((uint)character));
            characterPresentation.MotionCharacterAxis = presentationAxis;
            characterPresentation.MotionModelVariantAxis = 0;
            cameraPresentation.CharacterAxis = presentationAxis;
            fashionPresentation.ResetCharacter(checked((uint)character));
            SwitchCharacterVisual(OpeningCharacterResources[character]);
            characterPresentation.SetPlaybackPaused(true);
            characterRoot.SetActive(true);
            Debug.Log(
                $"LOVEPLUS_MODEL_INSPECTION_INITIAL_FASHION: " +
                $"storyGirl={character}, presentationAxis={presentationAxis}, " +
                $"resource={OpeningCharacterResources[character]}, " +
                $"fashionOverride={characterAvatar.ActiveFashionResourcePath ?? "<none>"}");
            return characterAvatar.ActiveVisual;
        }

        private void CreateModelCommandTestPage()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateModelCommandTestPage").Auto();
            var pageRoot = CreateRectObject("Model Command Test Page", safeAreaRoot);
            Stretch((RectTransform)pageRoot.transform);
            modelCommandTestPage =
                pageRoot.AddComponent<LovePlusModelCommandTestPage>();
            var commands = LovePlusNativeCommands.CreateDefault(
                scenarioPresentation,
                null,
                cameraPresentation,
                backgroundPresentation,
                fashionPresentation,
                audioPresentation,
                touchPresentation,
                screenPresentation,
                null,
                eventSpritePresentation,
                CreateScenarioAllWaitTicket,
                eventBackgroundSpritePresentation);
            RegisterDemoSeasonCommand(commands);
            var runtime = new ScenarioRuntime(new ScenarioGameState(), commands)
            {
                LoverScriptProcess = new LovePlusLoverScriptProcessState()
            };
            runtime.BindScriptClock(new DateTime(2012, 4, 16));
            modelCommandTestPage.Initialize(
                uiFont,
                commands,
                runtime,
                characterPresentation,
                characterAvatar,
                presentationDatabase,
                fashionDatabase,
                characterRoot,
                ConfigureModelCommandTestCharacter,
                ShowTitle, startupPerformanceLibrary, worldCamera);
        }

        private void ShowModelCommandTest()
        {
            if (modelCommandTestPage == null) CreateModelCommandTestPage();
            StopOriginalScenario();
            ResetPortableScreenBoundary("show-model-command-test");
            SetPrimaryPanelsInactive();
            fullBleedBackdrop.SetActive(false);
            backgroundPresentation.SetBackgroundVisible(true);
            backgroundPresentation.SetBackground(55, 0);
            modelCommandTestPage.Show();
            Debug.Log("LOVEPLUS_MODEL_COMMAND_TEST_PAGE_OPENED");
        }

        private void CreateInstructionDebugPage()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateInstructionDebugPage").Auto();
            var pageRoot = CreateRectObject("Instruction Debug Page", safeAreaRoot);
            Stretch((RectTransform)pageRoot.transform);
            instructionDebugPage =
                pageRoot.AddComponent<LovePlusInstructionDebugPage>();
            var commands = LovePlusNativeCommands.CreateDefault(
                scenarioPresentation,
                null,
                cameraPresentation,
                backgroundPresentation,
                fashionPresentation,
                audioPresentation,
                touchPresentation,
                screenPresentation,
                null,
                eventSpritePresentation,
                CreateScenarioAllWaitTicket,
                eventBackgroundSpritePresentation);
            RegisterDemoSeasonCommand(commands);
            var runtime = new ScenarioRuntime(new ScenarioGameState(), commands)
            {
                LoverScriptProcess = new LovePlusLoverScriptProcessState()
            };
            runtime.BindScriptClock(new DateTime(2012, 4, 16));
            LovePlusEventSpriteCommands.Bind(runtime, girl => fashionPresentation.CaptureScriptQueryAppearance(girl,
                LovePlusReviewedStateQueryCommands.BackgroundOverride(runtime)), isDebugProcess: true);
            instructionDebugPage.Initialize(
                uiFont,
                commands,
                runtime,
                fashionDatabase,
                worldCamera,
                characterRoot,
                ResetInstructionDebugFashionSession,
                ShowTitle);
        }

        private void ResetInstructionDebugFashionSession()
        {
            fashionPresentation.ResetAllCharacters();
            scenarioFashionSession?.Deactivate();
            var storyGirl = characterPresentation.MotionCharacterAxis switch
            {
                0 => 0,
                2 => 1,
                1 => 2,
                _ => 0,
            };
            characterPresentation.MotionModelVariantAxis = 0;
            if (startupPerformanceLibrary == null && LovePlus.Content.LovePlusResources.MountedRoot == null)
            {
                try { SwitchCharacterVisual(OpeningCharacterResources[storyGirl]); }
                catch (InvalidOperationException) { }
            }
            characterRoot.SetActive(false);
            Debug.Log(
                "LOVEPLUS_INSTRUCTION_DEBUG_FASHION_SESSION_RESET: " +
                $"storyGirl={storyGirl}");
        }

        private void ShowInstructionDebug()
        {
            if (!ShouldAllowDeveloperTools(Application.isEditor, Debug.isDebugBuild))
                return;
            if (instructionDebugPage == null) CreateInstructionDebugPage();
            StopOriginalScenario();
            ResetPortableScreenBoundary("show-instruction-debug");
            SetPrimaryPanelsInactive();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(false);
            backgroundPresentation.SetBackgroundVisible(true);
            instructionDebugPage.Show();
            Debug.Log("LOVEPLUS_INSTRUCTION_DEBUG_PAGE_OPENED");
        }

        private void ConfigureModelCommandTestCharacter(int character)
        {
            if (character < 0 || character >= OpeningCharacterResources.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(character));
            }
            var presentationAxis = LovePlusCharacterAxes.PresentationAxisFromStoryGirl(
                checked((uint)character));
            characterPresentation.MotionCharacterAxis = presentationAxis;
            characterPresentation.MotionModelVariantAxis = 0;
            cameraPresentation.CharacterAxis = presentationAxis;
            SwitchCharacterVisual(OpeningCharacterResources[character]);
            cameraPresentation.SetCamera(0);
            characterRoot.SetActive(true);
            Debug.Log(
                $"LOVEPLUS_MODEL_COMMAND_TEST_CHARACTER: storyGirl={character}, " +
                $"presentationAxis={presentationAxis}, " +
                $"resource={OpeningCharacterResources[character]}");
        }

        /// <summary>
        /// Portrait reconstruction of Package_05142/FileSelect. The original
        /// upper 3DS display supplied the selected slot's data while the lower
        /// display used five donut instances to make a three-item circular list.
        /// Mobile stacks those two display regions without changing the modulo-3
        /// selection contract recovered at code.bin 0x002e7ddc/0x002e80c8.
        /// </summary>
        private bool saveSelectScreenBuilt;
        private bool newGameScreenBuilt;
        private bool overwriteConfirmScreenBuilt;
        private bool dailyScreenBuilt;
        private bool normalResultScreenBuilt;
        private bool roomScreenBuilt;
        private bool todoScreenBuilt;
        private bool friendCommunicationsScreensBuilt;
        private bool summaryScreenBuilt;
        private bool gameSettingsOverlayBuilt;

        private void EnsureDeferredGameplayScreenRoots()
        {
            if (saveSelectRoot == null && titleRoot != null)
            {
                saveSelectRoot = CreateRectObject("Save File Select", titleRoot.transform);
                Stretch((RectTransform)saveSelectRoot.transform);
                saveSelectRoot.SetActive(false);
            }
            if (newGameRoot == null)
            {
                newGameRoot = CreateRectObject("New Game Profile", canvas.transform);
                Stretch((RectTransform)newGameRoot.transform);
                newGameRoot.SetActive(false);
            }
            if (overwriteConfirmRoot == null)
            {
                overwriteConfirmRoot = CreateSolidPanel("Overwrite Confirmation", safeAreaRoot, Paper);
                overwriteConfirmRoot.SetActive(false);
            }
            if (dailyRoot == null)
            {
                dailyRoot = CreateRectObject("Daily Activity", canvas.transform);
                Stretch((RectTransform)dailyRoot.transform);
                dailyRoot.SetActive(false);
            }
            if (normalResultRoot == null)
            {
                normalResultRoot = CreateSolidPanel("Normal Action Result", safeAreaRoot, Paper);
                normalResultRoot.SetActive(false);
            }
            if (roomRoot == null)
            {
                roomRoot = CreateRectObject("Myroom UI", canvas.transform);
                Stretch((RectTransform)roomRoot.transform);
                roomRoot.SetActive(false);
            }
            if (todoRoot == null)
            {
                todoRoot = CreateRectObject("ToDo UI", canvas.transform);
                Stretch((RectTransform)todoRoot.transform);
                todoRoot.SetActive(false);
            }
            if (friendMailRoot == null)
            {
                friendMailRoot = CreateRectObject("Friend Mail UI", canvas.transform);
                Stretch((RectTransform)friendMailRoot.transform);
                friendMailRoot.SetActive(false);
            }
            if (friendTelephoneRoot == null)
            {
                friendTelephoneRoot = CreateRectObject("Friend Telephone UI", canvas.transform);
                Stretch((RectTransform)friendTelephoneRoot.transform);
                friendTelephoneRoot.SetActive(false);
            }
            if (summaryRoot == null)
            {
                summaryRoot = CreateSolidPanel("Day Summary", safeAreaRoot, Paper);
                summaryRoot.SetActive(false);
            }
        }

        private void CreateSaveSelectScreen()
        {
            if (saveSelectScreenBuilt && saveSelectRoot != null)
                return;
            saveSelectScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateSaveSelectScreen").Auto();
            // Match Title: full-bleed under the Canvas, outside Android Safe Area.
            if (saveSelectRoot == null)
                saveSelectRoot = CreateRectObject("Save File Select", titleRoot.transform);
            if (!synchronousLoading) saveSelectRoot.SetActive(false);
            Stretch((RectTransform)saveSelectRoot.transform);
            var paper = LovePlusWindowFrame.Create(saveSelectRoot.transform, "Upper Information Paper",
                LovePlusWindowStyle.TelephonePlus, new Vector2(0,105), new Vector2(220,222));
            saveInformationPanel=paper.gameObject.AddComponent<LovePlusFileSelectInformationPanel>();
            saveInformationPanel.Initialize(uiFont);
            AddImage("Original Instruction",saveSelectRoot.transform,"LovePlusDemo/UI/FileSelect/D_Select_txt01",
                new Vector2(0,232),new Vector2(256,28)).raycastTarget=false;
            saveSlotInformationText=AddText("Save Information",saveSelectRoot.transform,"NO DATA",16,
                new Color(.38f,.52f,.59f),new Vector2(0,105),new Vector2(202,204),TextAnchor.MiddleCenter);
            saveSelectNativeUi=saveSelectRoot.AddComponent<LovePlusFileSelectNativeUi>();

            var carousel = CreateRectObject(
                "Save Slot Carousel", saveSelectRoot.transform);
            Stretch((RectTransform)carousel.transform);
            saveSlotCarouselRoot = (RectTransform)carousel.transform;
            for (var index = 0; index < saveSlotCards.Length; index++)
            {
                var card = CreateRectObject(
                    $"Save Slot Card {index + 1}", saveSlotCarouselRoot);
                card.AddComponent<CanvasGroup>();
                SetRect((RectTransform)card.transform, new Vector2(0f, -78f),
                    new Vector2(256f, 256f));
                var portrait = AddImage(
                    "Lover Portrait", card.transform,
                    "LovePlusDemo/UI/FileSelect/D_Select_Chr00",
                    Vector2.zero, new Vector2(128f, 128f));
                portrait.raycastTarget = false;
                portrait.gameObject.SetActive(false);
                var cardImage = AddImage(
                    "Original Card", card.transform,
                    $"LovePlusDemo/UI/FileSelect/D_Select_big_data0{index % 3 + 1}",
                    Vector2.zero, new Vector2(256f, 256f));
                cardImage.raycastTarget = false;
                if (index >= 3)
                {
                    var badge = AddSolidImage("New Slot Badge", card.transform, Color.white,
                        new Vector2(0, 4), new Vector2(48, 38));
                    badge.raycastTarget = false;
                    var number = AddFileSelectImage("Badge Number", badge.transform,
                        $"D_Select_slot_number{index + 1:00}", Vector2.zero, new Vector2(48, 38));
                    number.raycastTarget = false;
                    if (number.sprite == null)
                    {
                        number.gameObject.SetActive(false);
                        var fallbackNum = AddText("Badge Number Text", badge.transform,
                            $"{index + 1:00}", 28, new Color32(142, 150, 153, 255),
                            Vector2.zero, new Vector2(48, 38), TextAnchor.MiddleCenter);
                        fallbackNum.fontStyle = FontStyle.Bold;
                        fallbackNum.raycastTarget = false;
                    }
                }
                var orbit = CreateRectObject("Rotating DATA Orbit", card.transform);
                SetRect((RectTransform)orbit.transform, Vector2.zero,
                    new Vector2(256f, 256f));
                var label = AddFileSelectImage(
                    "Original DATA Label", orbit.transform,
                    $"D_Select_big_data_t{index + 1:00}",
                    new Vector2(19f, 47f), new Vector2(256f, 64f));
                label.color = SaveDonutAccent(index);
                label.raycastTarget = false;
                label.rectTransform.localEulerAngles = new Vector3(0f, 0f, -23f);
                if (label.sprite == null) label.gameObject.SetActive(false);
                var upperMarks = AddImage(
                    "Original Upper Cross Marks", orbit.transform,
                    "LovePlusDemo/UI/FileSelect/D_Select_face_mark",
                    new Vector2(-58f, 30f), new Vector2(64f, 32f));
                upperMarks.color = new Color(0.79f, 0.82f, 0.82f, 0.72f);
                upperMarks.rectTransform.localEulerAngles = new Vector3(0f, 0f, 58f);
                upperMarks.raycastTarget = false;
                var lowerMarks = AddImage(
                    "Original Lower Cross Marks", orbit.transform,
                    "LovePlusDemo/UI/FileSelect/D_Select_face_mark01",
                    new Vector2(69f, -20f), new Vector2(64f, 32f));
                lowerMarks.color = new Color(0.79f, 0.82f, 0.82f, 0.72f);
                lowerMarks.rectTransform.localEulerAngles = new Vector3(0f, 0f, 237f);
                lowerMarks.raycastTarget = false;
                var modeLabel = AddImage(
                    "Original Mode Label", orbit.transform,
                    "LovePlusDemo/UI/FileSelect/D_Select_face_txt00",
                    new Vector2(19f, 45f), new Vector2(256f, 64f));
                modeLabel.color = label.color;
                modeLabel.raycastTarget = false;
                modeLabel.rectTransform.localEulerAngles = new Vector3(0f, 0f, -23f);
                modeLabel.gameObject.SetActive(false);
                label.transform.SetAsLastSibling();
                saveSlotLabelOrbits[index] = (RectTransform)orbit.transform;
                saveSlotCards[index] = (RectTransform)card.transform;
                var slot=index;
                var target=AddSolidImage($"Select Save Slot {slot+1}",card.transform,new Color(1,1,1,.001f),
                    Vector2.zero,new Vector2(208,208));
                target.raycastTarget=true;
                var hit=target.gameObject.AddComponent<LovePlusFileSelectSlotButton>();hit.targetGraphic=target;
                hit.Ready = () => SaveSlotInputReady;
                hit.IsCurrent=()=>slot==selectedSaveSlot;
                hit.PageSwipe=delta=>ChangeSaveSlotWithInput(delta, true);
                hit.onClick.AddListener(()=> {
                    if(slot==selectedSaveSlot) {if(hit.ConfirmingSelected)ConfirmSaveSlot();}
                    else ChangeSaveSlot(SaveSlotRelative(slot, selectedSaveSlot) > 0 ? 1 : -1);
                });
            }

            var leftArrow=AddSolidImage("Previous Slot",saveSelectRoot.transform,new Color(1,1,1,.001f),
                new Vector2(-72,-102),new Vector2(32,52));
            leftArrow.raycastTarget=true;
            leftArrow.gameObject.AddComponent<Button>().onClick.AddListener(()=>ChangeSaveSlot(-1));
            saveSelectNativeUi.CreateArrow(leftArrow.transform,true);
            var rightArrow=AddSolidImage("Next Slot",saveSelectRoot.transform,new Color(1,1,1,.001f),
                new Vector2(72,-102),new Vector2(32,52));
            rightArrow.raycastTarget=true;
            rightArrow.gameObject.AddComponent<Button>().onClick.AddListener(()=>ChangeSaveSlot(1));
            saveSelectNativeUi.CreateArrow(rightArrow.transform,false);
            saveSelectNativeUi.CreateMode(saveSelectRoot.transform);

            var modeHit=AddSolidImage("File Select Mode",saveSelectRoot.transform,new Color(1,1,1,.001f),
                Vector2.zero,new Vector2(50,66));
            modeHit.raycastTarget=true;
            modeHit.rectTransform.anchorMin=modeHit.rectTransform.anchorMax=modeHit.rectTransform.pivot=new Vector2(1,0);
            modeHit.rectTransform.anchoredPosition=new Vector2(-8,10);
            var modeButton=modeHit.gameObject.AddComponent<LovePlusFileSelectModeButton>();
            modeButton.targetGraphic=modeHit;
            modeButton.Icon=AddFileSelectImage("Mode Icon",modeHit.transform,"D_Select_b_btn_r01_a",new Vector2(-25,36),new Vector2(48,48));
            modeButton.Caption=AddFileSelectImage("Mode Caption",modeHit.transform,"D_Select_b_btn_r02abc",new Vector2(-25,11),new Vector2(48,12));
            modeButton.onClick.AddListener(ChangeSavePlayMode);saveSelectModeButton=modeButton;
            var back=LovePlusTexturedButton.CreateArced(saveSelectRoot.transform,uiFont,"返回","返回",
                Vector2.zero,arcOnRight:true,onClick:ReturnFromSaveSelect);
            var backRect=(RectTransform)back.transform;
            backRect.anchorMin=backRect.anchorMax=backRect.pivot=Vector2.zero;backRect.anchoredPosition=Vector2.zero;
            saveSelectForegroundRoot = CreateRectObject(
                "File Select Foreground", saveSelectRoot.transform);
            Stretch((RectTransform)saveSelectForegroundRoot.transform);
            var fittedContent=LovePlusOriginalLayoutUi.Rect("Fitted File Select Content",saveSelectForegroundRoot.transform,
                Vector2.zero,new Vector2(240,443));
            var viewport=saveSelectForegroundRoot.AddComponent<LovePlusFileSelectViewport>();viewport.Content=fittedContent;
            // The centered aperture reveals the paper, text and heading at their laid-out sizes.
            var clip = LovePlusOriginalLayoutUi.Rect("Information Reveal", fittedContent,
                Vector2.zero, new Vector2(256, 500));
            clip.gameObject.AddComponent<RectMask2D>();
            saveSelectTransition = saveSelectForegroundRoot.AddComponent<LovePlusFileSelectTransition>();
            saveSelectTransition.Initialize(clip, saveSelectNativeUi.ModeRoot);
            foreach (var name in new[]
                     {
                         "Upper Information Paper", "Original Instruction",
                         "Save Information", "Save Slot Carousel",
                         "Previous Slot", "Next Slot", "Selected Lover Mode Circle", "返回", "File Select Mode"
                     })
            {
                var foregroundItem = saveSelectRoot.transform.Find(name);
                if (foregroundItem == null)
                {
                    throw new InvalidOperationException(
                        "File-select foreground element is missing: " + name);
                }
                var parent = name switch
                {
                    "Upper Information Paper" or "Original Instruction" or "Save Information" => clip,
                    "返回" or "File Select Mode" => saveSelectForegroundRoot.transform,
                    _ => fittedContent
                };
                foregroundItem.SetParent(parent, false);
            }
            // Reparenting assigns sibling order again; keep the arrow hit
            // areas above the overlapping central confirmation after it too.
            leftArrow.transform.SetAsLastSibling();
            rightArrow.transform.SetAsLastSibling();
            viewport.Fit();
            saveSelectRoot.SetActive(false);
        }

        internal void PlayUiSoundEffect(uint selector) => audioPresentation?.PlayUiEffect(selector);

        private void ReturnFromSaveSelect()
        {
            if (!saveSelectTransition.IsOpen || saveSlotLoadCoroutine != null) return;
            PlayUiSoundEffect(0x0100031bu);
            saveSelectTransition.Close(ShowTitle);
        }

        private void CreateNewGameScreen()
        {
            if (newGameScreenBuilt && newGameRoot != null)
                return;
            newGameScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateNewGameScreen").Auto();
            if (newGameRoot == null)
                newGameRoot = CreateRectObject("New Game Profile", canvas.transform);
            if (!synchronousLoading) newGameRoot.SetActive(false);
            Stretch((RectTransform)newGameRoot.transform);
            CreateProfileStationery();
            profileFormRoot = CreateRectObject("Profile Fields", profilePaper);
            Stretch((RectTransform)profileFormRoot.transform);
            CreateProfileFormBase(profileFormRoot.transform);

            familyNameInput = CreateProfileValueInput(
                profileFormRoot.transform, ProfileEntryStep.FamilyName, 0, "姓");
            familyReadingInput = CreateProfileValueChoice(
                profileFormRoot.transform, ProfileEntryStep.FamilyReading, 1,
                "姓读音", () => OpenReadingInitialPicker(true));
            givenNameInput = CreateProfileValueInput(
                profileFormRoot.transform, ProfileEntryStep.GivenName, 2, "名");
            givenReadingInput = CreateProfileValueChoice(
                profileFormRoot.transform, ProfileEntryStep.GivenReading, 3,
                "名读音", () => OpenReadingInitialPicker(false));
            birthMonthInput = CreateProfileValueChoice(
                profileFormRoot.transform, ProfileEntryStep.Birthday, 4,
                "生日", OpenBirthMonthPicker);
            bloodTypeValueText = CreateProfileValueChoice(
                profileFormRoot.transform, ProfileEntryStep.BloodType, 5,
                "血型", OpenBloodTypePicker);
            birthplaceValueText = CreateProfileValueChoice(
                profileFormRoot.transform, ProfileEntryStep.Birthplace, 6,
                "出生地", OpenBirthplaceRegionPicker);
            handleNameInput = CreateProfileValueInput(
                profileFormRoot.transform, ProfileEntryStep.HandleName, 7, "HN");

            ConfigureMobileProfileInput(familyNameInput);
            ConfigureMobileProfileInput(givenNameInput);
            ConfigureMobileProfileInput(handleNameInput);
            familyNameInput.onValueChanged.AddListener(value => LimitProfileInput(familyNameInput, value));
            givenNameInput.onValueChanged.AddListener(value => LimitProfileInput(givenNameInput, value));
            foreach (var input in new[] { familyNameInput, givenNameInput, handleNameInput })
                input.onValueChanged.AddListener(_ => RefreshProfileConfirmState());

            newGameErrorText = AddText(
                "Validation Error", profileSafeRoot, string.Empty, 7,
                new Color(0.78f, 0.2f, 0.28f),
                Vector2.zero, new Vector2(194f, 10f), TextAnchor.MiddleCenter);
            newGameErrorText.rectTransform.anchorMin = newGameErrorText.rectTransform.anchorMax = new Vector2(.5f, 0);
            newGameErrorText.rectTransform.anchoredPosition = new Vector2(0, 39);
            newGameErrorText.raycastTarget = false;
            FinishProfileStationery();

            profileSaveDialog = gameObject.AddComponent<LovePlusMyroomSaveDialog>();
            profileSaveDialog.Initialize(newGameRoot.transform, uiFont, () => false, null, PlayUiSoundEffect);
            CreateProfilePicker();
            profileCursorImage = AddSolidImage(
                "Blinking Profile Input Cursor", newGameRoot.transform,
                Ink, Vector2.zero, new Vector2(1f, 12f));
            profileCursorImage.raycastTarget = false;
            RefreshProfileChoiceValues();
            SetProfileEntryStep(ProfileEntryStep.FamilyName);
            newGameRoot.SetActive(false);

            // The full-canvas transparent face blocks the file-select controls;
            // only the shared dialog's OK can enter the profile form.
            newGameWelcomeRoot = CreateSolidPanel("New Game Welcome", canvas.transform, Color.clear);
            var welcomeSafeArea = CreateRectObject("Welcome Safe Area", newGameWelcomeRoot.transform);
            Stretch((RectTransform)welcomeSafeArea.transform);
            welcomeSafeArea.AddComponent<LovePlusSafeArea>();
            var welcome = LovePlusInformationDialog.Create(
                welcomeSafeArea.transform, uiFont, "New Game Welcome Information", Vector2.zero);
            welcome.ShowAcknowledgement("欢迎来到\nNew Love Plus+!\n首先请登记你的个人资料。", () =>
            {
                if (!newGameWelcomeRoot.activeInHierarchy) return;
                PlayUiSoundEffect(0x01000317u);
                ShowNewGameSetup();
                Debug.Log("LOVEPLUS_NEW_GAME_WELCOME_CONFIRMED");
            });
            newGameWelcomeRoot.SetActive(false);
        }

        private static void ConfigureMobileProfileInput(InputField input)
        {
            input.contentType = InputField.ContentType.Standard;
            input.keyboardType = TouchScreenKeyboardType.Default;
            input.lineType = InputField.LineType.SingleLine;
            // Validation counts Unicode text elements at submission time. A
            // Unity UTF-16 character limit can split emoji/supplementary glyphs.
            input.characterLimit = 0;
        }

        private static void LimitProfileInput(InputField input, string value)
        {
            var elements = StringInfo.GetTextElementEnumerator(value);
            var end = 0;
            for (var count = 0; count < 4 && elements.MoveNext(); count++)
            {
                end = elements.ElementIndex + elements.GetTextElement().Length;
            }
            if (end < value.Length)
            {
                input.SetTextWithoutNotify(value.Substring(0, end));
                input.caretPosition = Mathf.Min(input.caretPosition, end);
            }
        }

        private const float ProfileContentWidth = 138f;
        private const float ProfileLabelHeight = 30f;
        private const float ProfileValueHeight = 30f;
        private static readonly Vector2 ProfileLocalLabelPosition = new Vector2(-71f, 0f);
        private static readonly Vector2 ProfileLocalValuePosition = new Vector2(26f, 0f);

        private void CreateProfileFormBase(Transform parent)
        {
            var row = 0;
            for (var block = 0; block < 6; block++)
            {
                var count = block < 2 ? 2 : 1;
                var group = CreateRectObject("Profile Group " + block, parent);
                var groupRect = (RectTransform)group.transform;
                groupRect.anchorMin = groupRect.anchorMax = new Vector2(.5f, 1);
                groupRect.pivot = new Vector2(.5f, 1);
                profileGroups[block] = groupRect;
                var border = group.AddComponent<LovePlusRoundedRectGraphic>();
                border.color = Color.white;
                border.ConfigureBorder(3, .6f, ProfileOutline, .2f);
                border.raycastTarget = false;
                for (var index = 0; index < count; index++, row++)
                {
                    var item = CreateRectObject("Profile Item " + row, group.transform);
                    var itemRect = (RectTransform)item.transform;
                    itemRect.anchorMin = itemRect.anchorMax = new Vector2(.5f, 1);
                    profileFieldItems[row] = itemRect;
                    var labelObject = CreateRectObject("Profile Label Paper", item.transform);
                    var label = labelObject.AddComponent<LovePlusRoundedRectGraphic>();
                    label.color = index == 1 ? new Color32(242, 240, 218, 255) : ProfileYellow;
                    label.Configure(2);
                    label.raycastTarget = false;
                    SetRect(label.rectTransform, ProfileLocalLabelPosition, new Vector2(50, 30));
                    StretchProfileRow(label.rectTransform);
                    if (index > 0)
                    {
                        var line = AddSolidImage("Reading Divider", item.transform,
                            new Color32(126, 198, 220, 255), Vector2.zero, new Vector2(192.8f, .6f));
                        line.rectTransform.anchorMin = line.rectTransform.anchorMax = new Vector2(.5f, 1);
                        line.rectTransform.anchoredPosition = Vector2.zero;
                        line.raycastTarget = false;
                    }
                }
            }
        }

        private void CreateProfileRowLabel(
            Transform parent, ProfileEntryStep step, string label)
        {
            var band = AddSolidImage(
                label + " Active Band", parent,
                new Color32(100, 255, 254, 0),
                ProfileLocalLabelPosition,
                new Vector2(50f, ProfileLabelHeight));
            StretchProfileRow(band.rectTransform);
            profileFieldBands[(int)step] = band;
            var button = band.gameObject.AddComponent<Button>();
            button.targetGraphic = band;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() =>
            {
                var control = profileFieldControls[(int)step];
                if (control is InputField input)
                {
                    SetProfileEntryStep(step);
                    input.Select();
                    input.ActivateInputField();
                }
                else if (control is Button choice)
                {
                    choice.onClick.Invoke();
                }
            });
            var text = AddText(
                label + " Label", parent, label, 10, Ink,
                ProfileLocalLabelPosition,
                new Vector2(50f, 18f), TextAnchor.MiddleCenter);
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
        }

        private InputField CreateProfileValueInput(
            Transform parent, ProfileEntryStep step, int row, string label)
        {
            var item = profileFieldItems[row];
            CreateProfileRowLabel(item, step, label);
            var root = CreateRectObject(label + " Input", item);
            SetRect((RectTransform)root.transform,
                ProfileLocalValuePosition,
                new Vector2(ProfileContentWidth, ProfileValueHeight));
            StretchProfileRow((RectTransform)root.transform);
            var target = root.AddComponent<Image>();
            target.color = new Color(1f, 1f, 1f, 0.001f);
            var value = AddText(
                "Value", root.transform, string.Empty, 11, Ink,
                Vector2.zero, new Vector2(130f, 18f), TextAnchor.MiddleCenter);
            value.verticalOverflow = VerticalWrapMode.Overflow;
            value.raycastTarget = false;
            var input = root.AddComponent<InputField>();
            input.targetGraphic = target;
            input.textComponent = value;
            input.customCaretColor = true;
            input.caretColor = Ink;
            input.caretWidth = 1;
            input.selectionColor = ProfileGreen;
            var focusEvents = root.AddComponent<EventTrigger>();
            var focus = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            focus.callback.AddListener(_ => SetProfileEntryStep(step));
            focusEvents.triggers.Add(focus);
            profileFieldControls[(int)step] = input;
            profileFieldValues[(int)step] = (RectTransform)root.transform;
            profileFieldTexts[(int)step] = value;
            return input;
        }

        private Text CreateProfileValueChoice(
            Transform parent, ProfileEntryStep step, int row, string label,
            Action openPicker)
        {
            var item = profileFieldItems[row];
            CreateProfileRowLabel(item, step, label);
            var root = CreateRectObject(label + " Choice", item);
            SetRect((RectTransform)root.transform,
                ProfileLocalValuePosition,
                new Vector2(ProfileContentWidth, ProfileValueHeight));
            StretchProfileRow((RectTransform)root.transform);
            var target = root.AddComponent<Image>();
            target.color = new Color(1f, 1f, 1f, 0.001f);
            var value = AddText(
                "Value", root.transform, string.Empty, 11, Ink,
                Vector2.zero, new Vector2(130f, 18f), TextAnchor.MiddleCenter);
            value.verticalOverflow = VerticalWrapMode.Overflow;
            value.raycastTarget = false;
            var button = root.AddComponent<Button>();
            button.targetGraphic = target;
            button.onClick.AddListener(() =>
            {
                SetProfileEntryStep(step);
                openPicker();
            });
            profileFieldControls[(int)step] = button;
            profileFieldValues[(int)step] = (RectTransform)root.transform;
            profileFieldTexts[(int)step] = value;
            return value;
        }

        private void SetProfileEntryStep(ProfileEntryStep step)
        {
            profileEntryStep = step;
            for (var index = 0; index < profileFieldControls.Length; index++)
            {
                profileFieldControls[index].interactable = true;
                var band = profileFieldBands[index];
                band.color = index == (int)step
                    ? ProfileGreen
                    : new Color32(0, 0, 0, 0);
            }
            if (step == ProfileEntryStep.Complete)
            {
                profileCursorImage.gameObject.SetActive(false);
                return;
            }
            var valueRoot = profileFieldValues[(int)step];
            profileCursorImage.transform.SetParent(valueRoot, false);
            profileCursorImage.transform.SetAsFirstSibling();
            SetRect(profileCursorImage.rectTransform,
                new Vector2(ProfileCursorX(step), 0f), new Vector2(1f, 12f));
            profileCursorImage.gameObject.SetActive(profileFieldControls[(int)step] is Button);
        }

        private float ProfileCursorX(ProfileEntryStep step) =>
            Mathf.Clamp(profileFieldTexts[(int)step].preferredWidth * .5f + 1f, 1f, 64f);

        private void AdvanceProfileEntry(ProfileEntryStep completed)
        {
            if (profileEntryStep == completed)
            {
                SetProfileEntryStep((ProfileEntryStep)((int)completed + 1));
            }
        }

        private void UpdateProfileCursor()
        {
            if (newGameRoot == null || !newGameRoot.activeInHierarchy ||
                profileCursorImage == null || profileEntryStep == ProfileEntryStep.Complete)
            {
                return;
            }
            if (!(profileFieldControls[(int)profileEntryStep] is Button)) return;
            var color = profileCursorImage.color;
            color.a = Mathf.FloorToInt(Time.unscaledTime * 2f) % 2 == 0 ? 1f : 0f;
            profileCursorImage.color = color;
            profileCursorImage.rectTransform.anchoredPosition =
                new Vector2(ProfileCursorX(profileEntryStep), 0f);
        }

        private void ReturnFromProfileEntry()
        {
            if (profilePickerMode != ProfilePickerMode.None)
            {
                ReturnFromProfilePicker();
            }
            else
            {
                ShowSaveSelect();
            }
        }

        private void CreateProfilePicker()
        {
            profilePickerDismissRoot = CreateRectObject(
                "Dismiss Profile Picker On Background", newGameRoot.transform);
            Stretch((RectTransform)profilePickerDismissRoot.transform);
            var dismissImage = profilePickerDismissRoot.AddComponent<Image>();
            dismissImage.color = new Color(1f, 1f, 1f, 0.001f);
            dismissImage.raycastTarget = true;
            var dismissButton = profilePickerDismissRoot.AddComponent<Button>();
            dismissButton.targetGraphic = dismissImage;
            dismissButton.transition = Selectable.Transition.None;
            dismissButton.onClick.AddListener(CloseProfilePicker);
            profilePickerDismissRoot.SetActive(false);
            profilePickerRoot = CreateRectObject("Profile Picker", newGameRoot.transform);
            SetRect((RectTransform)profilePickerRoot.transform,
                Vector2.zero, new Vector2(160f, 160f));
            profilePickerFrame = profilePickerRoot.AddComponent<Image>();
            profilePickerFrame.color = ProfileOutline;
            profilePickerFrame.raycastTarget = true;
            profilePickerOuterPaper = AddSolidImage(
                "White Outer Paper", profilePickerRoot.transform, Color.white,
                Vector2.zero, new Vector2(156f, 156f)).rectTransform;
            profilePickerInnerLine = AddSolidImage(
                "Inner Paper Outline", profilePickerRoot.transform,
                new Color32(220, 236, 237, 255),
                Vector2.zero, new Vector2(152f, 152f)).rectTransform;
            profilePickerInnerPaper = AddSolidImage(
                "White Inner Paper", profilePickerRoot.transform, Color.white,
                Vector2.zero, new Vector2(150f, 150f)).rectTransform;
            var content = CreateRectObject("Choices", profilePickerRoot.transform);
            profilePickerContentRoot = (RectTransform)content.transform;
            SetRect(profilePickerContentRoot, Vector2.zero, new Vector2(148f, 146f));
            profilePickerRoot.SetActive(false);
        }

        private void OpenReadingInitialPicker(bool familyName, bool resetQuery = true)
        {
            if (resetQuery)
            {
                profileReadingQuery = string.Empty;
            }
            profilePickerMode = familyName
                ? ProfilePickerMode.FamilyReadingInitial
                : ProfilePickerMode.GivenReadingInitial;
            PrepareProfilePicker();
            var query = AddText(
                "Reading Query", profilePickerContentRoot,
                string.IsNullOrEmpty(profileReadingQuery) ? "选择假名" : profileReadingQuery,
                11, Ink, new Vector2(0f, 83f), new Vector2(154f, 17f),
                TextAnchor.MiddleCenter);
            query.raycastTarget = false;
            var grid = CreateRectObject("Kana Grid", profilePickerContentRoot);
            var gridRect = (RectTransform)grid.transform;
            SetRect(gridRect, new Vector2(0f, -1f), new Vector2(160f, 145f));
            PopulateProfilePickerGrid(
                LovePlusPlayerProfileCatalog.ReadingInitials,
                5,
                value =>
                {
                    var updated = LovePlusPlayerProfileCatalog.AppendReadingKey(
                        profileReadingQuery, value, 4);
                    if (string.Equals(updated, profileReadingQuery, StringComparison.Ordinal))
                    {
                        return;
                    }
                    profileReadingQuery = updated;
                    OpenReadingInitialPicker(familyName, false);
                },
                null,
                9,
                gridRect);
            CreateProfilePickerButton(
                "删除", new Vector2(-43f, -83f), new Vector2(52f, 17f), 9,
                false, () =>
                {
                    if (profileReadingQuery.Length > 0)
                    {
                        var elements = StringInfo.GetTextElementEnumerator(profileReadingQuery);
                        var positions = new List<int>();
                        while (elements.MoveNext())
                        {
                            positions.Add(elements.ElementIndex);
                        }
                        profileReadingQuery = profileReadingQuery.Substring(
                            0, positions[positions.Count - 1]);
                    }
                    OpenReadingInitialPicker(familyName, false);
                });
            CreateProfilePickerButton(
                "候选", new Vector2(43f, -83f), new Vector2(52f, 17f), 9,
                false, () =>
                {
                    if (!string.IsNullOrEmpty(profileReadingQuery))
                    {
                        profileReadingCandidatePage = 0;
                        OpenReadingPicker(familyName);
                    }
                });
        }

        private void OpenReadingPicker(bool familyName)
        {
            profilePickerMode = familyName
                ? ProfilePickerMode.FamilyReading
                : ProfilePickerMode.GivenReading;
            PrepareProfilePicker();
            var readings = LovePlusPlayerProfileCatalog.FindReadings(profileReadingQuery, familyName)
                .Where(value => new StringInfo(value.Reading).LengthInTextElements <= 4)
                .ToArray();
            if (readings.Length == 0)
            {
                AddText(
                    "No Readings", profilePickerContentRoot, "该假名暂无可选读音", 10, Ink,
                    Vector2.zero, new Vector2(140f, 32f), TextAnchor.MiddleCenter);
                return;
            }
            var pageCount = Mathf.CeilToInt(readings.Length / 6f);
            var page = Mathf.Clamp(profileReadingCandidatePage, 0, pageCount - 1);
            var pageReadings = readings.Skip(page * 6).Take(6).ToArray();
            AddText("Reading Filter", profilePickerContentRoot,
                profileReadingQuery + "  " + (page + 1) + "/" + pageCount,
                9, Ink, new Vector2(0f, 74f), new Vector2(140f, 14f),
                TextAnchor.MiddleCenter);
            var list = CreateRectObject("Reading Candidates", profilePickerContentRoot);
            var listRect = (RectTransform)list.transform;
            SetRect(listRect, new Vector2(0f, -1f), new Vector2(148f, 128f));
            PopulateProfilePickerGrid(
                pageReadings.Select(value => value.Reading).ToArray(),
                1,
                value =>
                {
                    var candidate = pageReadings.First(item =>
                        string.Equals(item.Reading, value, StringComparison.Ordinal));
                    (familyName ? familyReadingInput : givenReadingInput).text =
                        candidate.Reading;
                    if (familyName)
                    {
                        selectedFamilyReadingCode = candidate.NativeReadingCode;
                    }
                    else
                    {
                        selectedGivenReadingCode = candidate.NativeReadingCode;
                    }
                    RefreshProfileConfirmState();
                    CloseProfilePicker();
                    AdvanceProfileEntry(familyName
                        ? ProfileEntryStep.FamilyReading
                        : ProfileEntryStep.GivenReading);
                },
                value => string.Equals(
                    (familyName ? familyReadingInput : givenReadingInput).text,
                    value,
                    StringComparison.Ordinal),
                10,
                listRect);
            if (pageCount > 1)
            {
                CreateProfilePickerButton("◀", new Vector2(-49f, -76f),
                    new Vector2(38f, 16f), 9, false, () =>
                    {
                        profileReadingCandidatePage = Mathf.Max(0, page - 1);
                        OpenReadingPicker(familyName);
                    });
                CreateProfilePickerButton("▶", new Vector2(49f, -76f),
                    new Vector2(38f, 16f), 9, false, () =>
                    {
                        profileReadingCandidatePage = Mathf.Min(pageCount - 1, page + 1);
                        OpenReadingPicker(familyName);
                    });
            }
        }

        private void OpenBirthMonthPicker()
        {
            profilePickerMode = ProfilePickerMode.BirthMonth;
            PrepareProfilePicker();
            var values = Enumerable.Range(1, 12).Select(value => value + "月").ToArray();
            PopulateProfilePickerGrid(
                values,
                2,
                value =>
                {
                    selectedBirthMonth = int.Parse(value.TrimEnd('月'));
                    selectedBirthDay = Mathf.Min(
                        selectedBirthDay,
                        DateTime.DaysInMonth(2000, selectedBirthMonth));
                    RefreshProfileChoiceValues();
                    OpenBirthDayPicker();
                },
                value => value == selectedBirthMonth + "月",
                12);
        }

        private void OpenBirthDayPicker()
        {
            profilePickerMode = ProfilePickerMode.BirthDay;
            PrepareProfilePicker();
            var values = Enumerable.Range(
                    1,
                    DateTime.DaysInMonth(2000, selectedBirthMonth))
                .Select(value => value + "日")
                .ToArray();
            PopulateProfilePickerGrid(
                values,
                4,
                value =>
                {
                    selectedBirthDay = int.Parse(value.TrimEnd('日'));
                    RefreshProfileChoiceValues();
                    CloseProfilePicker();
                    AdvanceProfileEntry(ProfileEntryStep.Birthday);
                },
                value => value == selectedBirthDay + "日",
                11);
        }

        private void OpenBloodTypePicker()
        {
            profilePickerMode = ProfilePickerMode.BloodType;
            PrepareProfilePicker();
            var values = new[] { "A型", "B型", "O型", "AB型" };
            PopulateProfilePickerGrid(
                values,
                1,
                value =>
                {
                    selectedBloodType = value == "A型"
                        ? LovePlusBloodType.A
                        : value == "B型"
                            ? LovePlusBloodType.B
                            : value == "O型"
                                ? LovePlusBloodType.O
                                : LovePlusBloodType.AB;
                    RefreshProfileChoiceValues();
                    CloseProfilePicker();
                    AdvanceProfileEntry(ProfileEntryStep.BloodType);
                },
                value => value == LovePlusPlayerProfileCatalog.BloodTypeLabel(selectedBloodType),
                12);
        }

        private void OpenBirthplaceRegionPicker()
        {
            profilePickerMode = ProfilePickerMode.BirthplaceRegion;
            PrepareProfilePicker();
            PopulateProfilePickerGrid(
                LovePlusPlayerProfileCatalog.BirthplaceRegions.Select(value => value.Name).ToArray(),
                1,
                value =>
                {
                    var region = LovePlusPlayerProfileCatalog.BirthplaceRegions.First(
                        candidate => candidate.Name == value);
                    OpenBirthplacePicker(region);
                },
                null,
                11);
        }

        private void OpenBirthplacePicker(LovePlusBirthplaceRegion region)
        {
            profilePickerMode = ProfilePickerMode.Birthplace;
            PrepareProfilePicker();
            PopulateProfilePickerGrid(
                region.Birthplaces,
                1,
                value =>
                {
                    selectedBirthplace = value;
                    RefreshProfileChoiceValues();
                    CloseProfilePicker();
                    AdvanceProfileEntry(ProfileEntryStep.Birthplace);
                },
                value => value == selectedBirthplace,
                11);
        }

        private void PrepareProfilePicker()
        {
            for (var index = profilePickerContentRoot.childCount - 1; index >= 0; index--)
            {
                var child = profilePickerContentRoot.GetChild(index).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            Vector2 frameSize;
            Vector2 contentSize;
            switch (profilePickerMode)
            {
                case ProfilePickerMode.BirthMonth:
                    frameSize = new Vector2(160f, 168f);
                    contentSize = new Vector2(148f, 152f);
                    break;
                case ProfilePickerMode.FamilyReadingInitial:
                case ProfilePickerMode.GivenReadingInitial:
                    frameSize = new Vector2(176f, 210f);
                    contentSize = new Vector2(164f, 194f);
                    break;
                case ProfilePickerMode.BirthDay:
                    frameSize = new Vector2(176f, 180f);
                    contentSize = new Vector2(164f, 164f);
                    break;
                case ProfilePickerMode.BloodType:
                    frameSize = new Vector2(160f, 120f);
                    contentSize = new Vector2(148f, 104f);
                    break;
                case ProfilePickerMode.Birthplace:
                case ProfilePickerMode.BirthplaceRegion:
                    frameSize = new Vector2(164f, 160f);
                    contentSize = new Vector2(152f, 144f);
                    break;
                default:
                    frameSize = new Vector2(160f, 180f);
                    contentSize = new Vector2(148f, 164f);
                    break;
            }
            var activeValue = profileFieldValues[(int)profileEntryStep];
            var valueBottomWorld = activeValue.TransformPoint(
                new Vector3(0f, activeValue.rect.yMin, 0f));
            var valueBottomLocal = profilePickerRoot.transform.parent
                .InverseTransformPoint(valueBottomWorld);
            var pickerParent = profilePickerRoot.transform.parent;
            var corners = new Vector3[4];
            profileSafeRoot.GetWorldCorners(corners);
            var minimum = pickerParent.InverseTransformPoint(corners[0]);
            var maximum = pickerParent.InverseTransformPoint(corners[2]);
            var popupScale = Mathf.Min(1, (maximum.x - minimum.x - 8) / frameSize.x,
                (maximum.y - minimum.y - 8) / frameSize.y);
            profilePickerRoot.transform.localScale = new Vector3(popupScale, popupScale, 1);
            var shownSize = frameSize * popupScale;
            var popupY = valueBottomLocal.y - 4 - shownSize.y * .5f;
            if (popupY - shownSize.y * .5f < minimum.y + 4)
            {
                var top = pickerParent.InverseTransformPoint(activeValue.TransformPoint(
                    new Vector3(0, activeValue.rect.yMax, 0)));
                popupY = top.y + 4 + shownSize.y * .5f;
            }
            popupY = Mathf.Clamp(popupY, minimum.y + 4 + shownSize.y * .5f,
                maximum.y - 4 - shownSize.y * .5f);
            var popupX = Mathf.Clamp(valueBottomLocal.x, minimum.x + 4 + shownSize.x * .5f,
                maximum.x - 4 - shownSize.x * .5f);
            SetRect((RectTransform)profilePickerRoot.transform,
                new Vector2(popupX, popupY), frameSize);
            SetRect(profilePickerOuterPaper, Vector2.zero,
                frameSize - new Vector2(3f, 3f));
            SetRect(profilePickerInnerLine, Vector2.zero,
                frameSize - new Vector2(7f, 8f));
            SetRect(profilePickerInnerPaper, Vector2.zero,
                frameSize - new Vector2(9f, 10f));
            SetRect(profilePickerContentRoot, Vector2.zero, contentSize);
            profilePickerRoot.SetActive(true);
            profilePickerDismissRoot.SetActive(true);
            profilePickerDismissRoot.transform.SetAsLastSibling();
            profilePickerRoot.transform.SetAsLastSibling();
        }

        private void PopulateProfilePickerGrid(
            IReadOnlyList<string> values,
            int columns,
            Action<string> select,
            Func<string, bool> isSelected,
            int fontSize,
            RectTransform gridRoot = null)
        {
            gridRoot = gridRoot ?? profilePickerContentRoot;
            var rows = Mathf.CeilToInt(values.Count / (float)columns);
            var cellWidth = gridRoot.rect.width / columns - 3f;
            var cellHeight = Mathf.Min(25f, gridRoot.rect.height / rows - 2f);
            var totalWidth = columns * (cellWidth + 2f) - 2f;
            var totalHeight = rows * (cellHeight + 2f) - 2f;
            for (var index = 0; index < values.Count; index++)
            {
                var value = values[index];
                var column = index % columns;
                var row = index / columns;
                var position = new Vector2(
                    -totalWidth * 0.5f + cellWidth * 0.5f + column * (cellWidth + 2f),
                    totalHeight * 0.5f - cellHeight * 0.5f - row * (cellHeight + 2f));
                CreateProfilePickerButton(
                    value,
                    position,
                    new Vector2(cellWidth, cellHeight),
                    fontSize,
                    isSelected != null && isSelected(value),
                    () => select(value), gridRoot,
                    shadedBackground: (row + column) % 2 == 0);
            }
        }

        private void CreateProfilePickerButton(
            string label,
            Vector2 position,
            Vector2 size,
            int fontSize,
            bool selected,
            Action action,
            RectTransform parent = null,
            bool shadedBackground = true)
        {
            var root = CreateRectObject(label, parent == null ? profilePickerContentRoot : parent);
            SetRect((RectTransform)root.transform, position, size);
            var image = root.AddComponent<Image>();
            image.color = selected || shadedBackground ? ProfileGreen : Color.white;
            var text = AddText(
                "Label", root.transform, label, fontSize, Ink,
                Vector2.zero, new Vector2(size.x, Mathf.Max(14f, size.y)),
                TextAnchor.MiddleCenter);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            var button = root.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            var restingColor = image.color;
            var pressEvents = root.AddComponent<EventTrigger>();
            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => image.color = ProfileGreen);
            pressEvents.triggers.Add(down);
            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => image.color = restingColor);
            pressEvents.triggers.Add(up);
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => image.color = restingColor);
            pressEvents.triggers.Add(exit);
            button.onClick.AddListener(() =>
            {
                image.color = ProfileGreen;
                action();
            });
        }

        private void RefreshProfileChoiceValues()
        {
            if (birthMonthInput != null)
            {
                birthMonthInput.text = selectedBirthMonth > 0 && selectedBirthDay > 0
                    ? $"{selectedBirthMonth}月 {selectedBirthDay}日"
                    : string.Empty;
            }
            if (bloodTypeValueText != null)
            {
                bloodTypeValueText.text = selectedBloodType == LovePlusBloodType.Unknown
                    ? string.Empty
                    : LovePlusPlayerProfileCatalog.BloodTypeLabel(selectedBloodType);
            }
            if (birthplaceValueText != null)
            {
                birthplaceValueText.text = selectedBirthplace;
            }
            RefreshProfileConfirmState();
        }

        private void CloseProfilePicker()
        {
            profilePickerMode = ProfilePickerMode.None;
            profilePickerRoot?.SetActive(false);
            profilePickerDismissRoot?.SetActive(false);
        }

        private void ReturnFromProfilePicker()
        {
            switch (profilePickerMode)
            {
                case ProfilePickerMode.FamilyReading:
                    OpenReadingInitialPicker(true, false);
                    break;
                case ProfilePickerMode.GivenReading:
                    OpenReadingInitialPicker(false, false);
                    break;
                case ProfilePickerMode.BirthDay:
                    OpenBirthMonthPicker();
                    break;
                case ProfilePickerMode.Birthplace:
                    OpenBirthplaceRegionPicker();
                    break;
                default:
                    CloseProfilePicker();
                    break;
            }
        }

        private void CreateOverwriteConfirmScreen()
        {
            if (overwriteConfirmScreenBuilt && overwriteConfirmRoot != null)
                return;
            overwriteConfirmScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateOverwriteConfirmScreen").Auto();
            if (overwriteConfirmRoot == null)
                overwriteConfirmRoot = CreateSolidPanel(
                    "Overwrite Confirmation", safeAreaRoot, Paper);
            if (!synchronousLoading) overwriteConfirmRoot.SetActive(false);
            LovePlusUiOverlayLayer.Apply(overwriteConfirmRoot, canvas);
            AddImage(
                "Top Pattern", overwriteConfirmRoot.transform,
                "LovePlusDemo/UI/Daily/common_BG_top_RGBA4",
                new Vector2(0f, 150f), new Vector2(240f, 20f));
            AddText(
                "Title", overwriteConfirmRoot.transform, "覆盖存档", 16,
                new Color(0.18f, 0.55f, 0.53f),
                new Vector2(0f, 92f), new Vector2(190f, 28f),
                TextAnchor.MiddleCenter);
            AddText(
                "Message", overwriteConfirmRoot.transform,
                "开始新游戏会覆盖当前存档。", 11, Ink,
                new Vector2(0f, 35f), new Vector2(210f, 60f),
                TextAnchor.MiddleCenter);
            CreateTextButton(
                overwriteConfirmRoot.transform, "继续新游戏",
                new Vector2(0f, -28f), ShowNewGameWelcome);
            CreateTextButton(
                overwriteConfirmRoot.transform, "取消",
                new Vector2(0f, -72f), OpenMainMenuFromOverlay);
            overwriteConfirmRoot.SetActive(false);
        }

        /// <summary>
        /// The 日程 screen, rebuilt from the original two 3DS screens:
        /// Package_05245/ScdStatus supplies the ability meters that filled the
        /// left screen, Package_05246/Schedule the four time-slot selectors that
        /// filled the right one. Portrait merges them by pairing the abilities
        /// two per row (运动/知识 then 感性/魅力) above the slot stack.
        /// </summary>
        private void CreateDailyScreen()
        {
            if (dailyScreenBuilt && dailyRoot != null)
                return;
            dailyScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateDailyScreen").Auto();
            // Parented to the canvas, not the safe area, so the header sits
            // flush against the top of the phone like the original top bar.
            if (dailyRoot == null)
                dailyRoot = CreateRectObject("Daily Activity", canvas.transform);
            if (!synchronousLoading) dailyRoot.SetActive(false);
            Stretch((RectTransform)dailyRoot.transform);
            var backing = dailyRoot.GetComponent<Image>() ?? dailyRoot.AddComponent<Image>();
            backing.color = Paper;
            backing.raycastTarget = false;
            backing.color = Color.clear;
            EnsureRoomEnvironmentCreated();
            var roomBackdrop = loverRoomBackdrop;

            CreateScheduleHeader();
            friendScheduleAbilities = new ScheduleAbilityPanel(this, dailyRoot.transform,
                ScheduleHeaderHeight + 36f, roomBackdrop);

            // The slots ride just above the footer tabs, so the extra height of
            // a tall phone opens up between them and the ability meters.
            var scheduleBlock = CreateBottomAnchoredBlock(
                "Schedule Slots", dailyRoot.transform, 38f,
                ScheduleRowHeight * LovePlusCalendarState.OriginalDayPartCount +
                ScheduleRowGap * (LovePlusCalendarState.OriginalDayPartCount - 1));
            for (var index = 0; index < LovePlusCalendarState.OriginalDayPartCount; index++)
            {
                CreateStoryScheduleRow(
                    scheduleBlock,
                    index,
                    new Vector2(
                        0f,
                        (LovePlusCalendarState.OriginalDayPartCount - 1) *
                        (ScheduleRowHeight + ScheduleRowGap) * 0.5f -
                        index * (ScheduleRowHeight + ScheduleRowGap)));
            }
            CreateScheduleFooterButton(
                dailyRoot.transform, "返回", false,
                () =>
                {
                    PlayUiSoundEffect(0x0100031bu);
                    ShowRoom();
                });
            storyScheduleConfirmButton = CreateScheduleFooterButton(
                dailyRoot.transform, "决定", true,
                () =>
                {
                    PlayUiSoundEffect(0x0100031au);
                    ConfirmStorySchedule();
                });
            dailyRoot.SetActive(false);
        }

        private const float ScheduleFooterHeight = LovePlusArcButtonGraphic.ReferenceHeight;

        private Button CreateScheduleFooterButton(Transform parent, string name, bool confirm, Action onClick,
            bool playPressSound = true)
        {
            var button = LovePlusTexturedButton.CreateArced(parent, uiFont, name, confirm ? "确定" : "返回",
                Vector2.zero, arcOnRight: !confirm, onClick: onClick);
            if (playPressSound) BindRoomSubmenuPressSound(button);
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(confirm ? 1f : 0f, 0f);
            rect.anchoredPosition = Vector2.zero;
            return button;
        }

        /// <summary>A full-width container pinned a fixed distance below the
        /// top edge, so its children keep their spacing on any screen aspect.</summary>
        private static Transform CreateTopAnchoredBlock(
            string name, Transform parent, float topOffset, float height)
        {
            var block = CreateRectObject(name, parent);
            var rect = (RectTransform)block.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ScenarioReferenceWidth, height);
            rect.anchoredPosition = new Vector2(0f, -topOffset - height * 0.5f);
            return block.transform;
        }

        /// <summary>A full-width container pinned a fixed distance above the
        /// bottom edge.</summary>
        private static Transform CreateBottomAnchoredBlock(
            string name, Transform parent, float bottomOffset, float height)
        {
            var block = CreateRectObject(name, parent);
            var rect = (RectTransform)block.transform;
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ScenarioReferenceWidth, height);
            rect.anchoredPosition = new Vector2(0f, bottomOffset + height * 0.5f);
            return block.transform;
        }

        /// <summary>
        /// The original 日程 header strip: the MyroomHeader plus-pattern band
        /// with its five-frame shimmer, the schedule icon and the 日程 title art.
        /// </summary>
        private void CreateScheduleHeader()
        {
            var header = CreateRectObject("Schedule Header", dailyRoot.transform);
            SetTopStretch((RectTransform)header.transform, ScheduleHeaderHeight);
            AddSolidImage(
                "Header Backing", header.transform, Color.white,
                Vector2.zero, new Vector2(ScenarioReferenceWidth, ScheduleHeaderHeight));

            var pattern = AddImage(
                "Header Pattern", header.transform,
                "LovePlusDemo/UI/Schedule/common_BG_top240_00",
                Vector2.zero, new Vector2(240f, ScheduleHeaderHeight));
            pattern.preserveAspect = false;
            pattern.raycastTarget = false;
            pattern.gameObject.AddComponent<LovePlusSpriteFrameAnimation>().Initialize(
                pattern,
                new[]
                {
                    "LovePlusDemo/UI/Schedule/common_BG_top240_00",
                    "LovePlusDemo/UI/Schedule/common_BG_top240_01",
                    "LovePlusDemo/UI/Schedule/common_BG_top240_02",
                    "LovePlusDemo/UI/Schedule/common_BG_top240_03",
                    "LovePlusDemo/UI/Schedule/common_BG_top240_04"
                },
                1.5f);

            // The icon overhangs the strip and reaches into the background,
            // exactly as it does on the original header.
            AddImage(
                "Schedule Icon", header.transform,
                "LovePlusDemo/UI/Schedule/common_icon_scdule_RGBA4_NEW",
                new Vector2(-103f, -6f), new Vector2(40f, 40f));
            LovePlusMyroomHeaderLayout.StyleCaption(AddText("Schedule Title", header.transform, "日 程", 14, Ink,
                Vector2.zero, new Vector2(170, 20), TextAnchor.MiddleCenter));
        }

        private static Vector2 ScheduleFooterGlyphCenter(bool alignLeft)
        {
            return new Vector2(
                alignLeft
                    ? -ScheduleFooterGlyphCenterX
                    : ScheduleFooterGlyphCenterX,
                ScheduleFooterGlyphCenterY);
        }

        /// <summary>
        /// Original 80x30 bottom-tab backgrounds. Myroom supplies the left-side
        /// 返回 plate, while Mail's common confirm plate supplies the matching
        /// right-side silhouette. Both are scaled uniformly to 90 percent.
        /// </summary>
        private Button CreateOriginalFooterTab(
            Transform parent,
            string name,
            string label,
            bool alignLeft,
            Action action,
            bool useOriginalLabel = false)
        {
            var root = CreateRectObject(name, parent);
            var rect = (RectTransform)root.transform;
            rect.anchorMin = new Vector2(alignLeft ? 0f : 1f, 0f);
            rect.anchorMax = new Vector2(alignLeft ? 0f : 1f, 0f);
            rect.pivot = new Vector2(alignLeft ? 0f : 1f, 0f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(
                ScheduleFooterTabWidth,
                ScheduleFooterTabHeight);

            var tab = AddImage(
                "Tab", root.transform,
                alignLeft
                    ? "LovePlusDemo/UI/Myroom/common_modoru_RGBA4"
                    : "LovePlusDemo/UI/Schedule/C_Com_icon_Confirm",
                Vector2.zero,
                new Vector2(
                    ScheduleFooterTabWidth,
                    ScheduleFooterTabHeight));
            tab.preserveAspect = true;
            tab.raycastTarget = false;
            // Both source plates contain baked glyphs. Cover only that compact
            // centre region, then redraw both labels with the same Unity font,
            // size, colour, spacing and baseline so 返回 and 决定 cannot diverge.
            if (!useOriginalLabel)
            {
                var glyphCenter = ScheduleFooterGlyphCenter(alignLeft);
                AddSolidImage(
                    "Glyph Cover", root.transform, Color.white,
                    glyphCenter,
                    new Vector2(
                        ScheduleFooterGlyphCoverWidth,
                        ScheduleFooterGlyphCoverHeight));
                var text = AddText(
                    "Label", root.transform, label,
                    ScheduleFooterLabelFontSize,
                    new Color(0.16f, 0.20f, 0.22f),
                    glyphCenter,
                    new Vector2(
                        ScheduleFooterGlyphCoverWidth,
                        ScheduleFooterGlyphCoverHeight),
                    TextAnchor.MiddleCenter);
                text.raycastTarget = false;
            }
            var button = AddTransparentButton(
                "Button", root.transform, Vector2.zero,
                new Vector2(
                    ScheduleFooterTabWidth,
                    ScheduleFooterTabHeight));
            button.onClick.AddListener(() => action());
            return button;
        }

        /// <summary>
        /// The 自宅 (Myroom) screen: the original bottom-screen menu rebuilt for
        /// one portrait page. Geometry, textures and button animations come from
        /// Package_05360/Myroom (main_lyt_right_0 plus the per-button BCLYT and
        /// BCLAN files); the original 240x320 layout is only tightened vertically
        /// so the shared top bar and status bar fit on the same page.
        /// </summary>
        private void CreateGameSettingsOverlay()
        {
            if (gameSettingsOverlayBuilt && settingsOverlay != null)
                return;
            gameSettingsOverlayBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateGameSettingsOverlay").Auto();
            gameSettings ??= LovePlusGameSettingsStore.Load();
            settingsOverlay = gameObject.AddComponent<LovePlusGameSettingsOverlay>();
            settingsOverlay.Initialize(
                canvas.transform,
                uiFont,
                gameSettings,
                OnGameSettingsChanged, PlayUiSoundEffect);
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            settingsOverlay.LabDatabase = presentationDatabase;
#endif
            settingsOverlay.GuideProvider = () => persistentSession?.Guide;
            settingsOverlay.MicrophoneServiceProvider = EnsureMicrophoneService;
            settingsOverlay.FriendRoomContextProvider = () =>
                persistentSession?.Progression?.FriendMode?.IsActive == true &&
                persistentSession?.Progression?.LoverMode?.IsActive != true;
            settingsOverlay.OnTutorialStateChanged = () =>
            {
                if (persistentSession?.CanSave == true) persistentSession.Save();
            };
            settingsOverlay.BugReportProvider = BuildApplicationBugReport;
            settingsOverlay.DefaultDebugEnvironmentProvider = () => IsDefaultDebugBuild;
            settingsOverlay.SaveDirectoryProvider = () =>
            {
                if (saveStore != null && !string.IsNullOrWhiteSpace(saveStore.LocalRoot))
                    return saveStore.LocalRoot;
                var mobileRoot = Path.Combine(Application.persistentDataPath, "LovePlusSaves");
                return Directory.Exists(mobileRoot)
                    ? mobileRoot
                    : Path.Combine(Application.persistentDataPath, "saves");
            };
            settingsOverlay.ActiveSaveSlotProvider = () =>
                persistentSession?.HasLoadedSave == true ? persistentSession.SlotName : null;
            settingsOverlay.PrepareSaveStoreForExportHandler = () =>
            {
                FlushPendingBrowsingFlagsIfNeeded("diag-export-flush");
                saveStore?.WaitForPendingBackgroundWrites();
            };
            settingsOverlay.CanRunAutomatedDateBenchmarkProvider = () => CanStartAutomatedDateBenchmark;
            settingsOverlay.DefaultAutomatedDateGirlProvider = ResolveDefaultAutomatedDateBenchmarkGirl;
            settingsOverlay.StartAutomatedDateBenchmarkHandler = StartAutomatedLiveHouseDateBenchmarkFromOverlay;
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            settingsOverlay.ActiveWorldSamplesProvider = () =>
                worldResolution != null && worldResolution.ActiveSize != Vector2Int.zero
                    ? worldResolution.ActiveSamples
                    : (gameSettings?.WorldSamples ?? 1);
#endif
            CreateTitleOptions();
            ApplyGameSettings();
        }

        private void OnGameSettingsChanged(LovePlusGameSettingsState updated)
        {
            gameSettings = updated ?? throw new ArgumentNullException(nameof(updated));
            LovePlusGameSettingsStore.Save(gameSettings);
            ApplyGameSettings();
            Debug.Log(
                "LOVEPLUS_GAME_SETTINGS_CHANGED: " +
                $"helpEveryTime={gameSettings.ShowHelpEveryTime}, " +
                $"textSpeed={gameSettings.TextSpeed}, " +
                $"bgm={gameSettings.BgmVolume:F2}, " +
                $"se={gameSettings.SoundEffectVolume:F2}, " +
                $"voice={gameSettings.VoiceVolume:F2}, " +
                $"mic={gameSettings.MicrophoneSensitivity}, " +
                $"micBlow={gameSettings.EnableMicrophoneBlow}, " +
                $"voiceRec={gameSettings.EnableVoiceRecognition}, " +
                $"hdBackgrounds={gameSettings.UseHighDefinitionBackgrounds}, " +
                $"hdCg={gameSettings.UseHighDefinitionCg}");
        }

#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
        private LovePlusWorldResolution worldResolution;

        private void ApplyWorldResolution()
        {
            LovePlusWorldResolution.SetGlobalQuality(gameSettings.ResolutionPercent, gameSettings.WorldSamples);
            if (worldCamera == null) return;
            if (worldResolution == null && (gameSettings.ResolutionPercent < 100 || gameSettings.WorldSamples > 1))
            {
                var output = new GameObject("World Resolution Output", typeof(Camera));
                output.transform.SetParent(worldCamera.transform, false);
                worldResolution = output.AddComponent<LovePlusWorldResolution>();
                worldResolution.Initialize(worldCamera);
            }
            if (worldResolution != null) worldResolution.Configure(gameSettings.ResolutionPercent, gameSettings.WorldSamples);
        }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private void ApplyAndroidDisplayRefreshRate(int targetFps)
        {
            if (targetFps <= 0) return;
            try
            {
                var bestRate = new RefreshRate { numerator = (uint)targetFps, denominator = 1 };
                var modes = Screen.resolutions;
                if (modes != null && modes.Length > 0)
                {
                    var width = Screen.width;
                    var height = Screen.height;
                    var exactDiff = double.MaxValue;
                    var multipleHz = double.MaxValue;
                    var higherHz = double.MaxValue;
                    var highestHz = 0d;
                    RefreshRate? exact = null, multiple = null, higher = null, highest = null;
                    for (var i = 0; i < modes.Length; i++)
                    {
                        var mode = modes[i];
                        if (width > 0 && height > 0 && (mode.width != width || mode.height != height))
                            continue;
                        var hz = mode.refreshRateRatio.value;
                        if (hz <= 0) continue;
                        if (hz > highestHz) { highestHz = hz; highest = mode.refreshRateRatio; }
                        var diff = Math.Abs(hz - targetFps);
                        if (diff <= 1.5 && diff < exactDiff) { exactDiff = diff; exact = mode.refreshRateRatio; }
                        if (hz >= targetFps - 1.5)
                        {
                            var divisor = Math.Max(1, Math.Round(hz / targetFps));
                            if (Math.Abs(hz - divisor * targetFps) <= 1.5 && hz < multipleHz)
                            {
                                multipleHz = hz;
                                multiple = mode.refreshRateRatio;
                            }
                            if (hz < higherHz) { higherHz = hz; higher = mode.refreshRateRatio; }
                        }
                    }
                    bestRate = exact ?? multiple ?? higher ?? highest ?? bestRate;
                }
                if (Screen.width > 0 && Screen.height > 0 &&
                    Math.Abs(Screen.currentResolution.refreshRateRatio.value - bestRate.value) > 0.5)
                {
                    Screen.SetResolution(Screen.width, Screen.height, Screen.fullScreenMode, bestRate);
                }
                using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                activity?.Call("applyTargetFrameRate", targetFps);
            }
            catch (Exception error)
            {
                Debug.LogWarning("LOVEPLUS_ANDROID_REFRESH_RATE: " + error.Message);
            }
        }
#endif

        private void ApplyGameSettings()
        {
            if (gameSettings == null)
            {
                return;
            }
            gameSettings.Clamp();
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            // QualitySettings.vSyncCount > 0 overrides Application.targetFrameRate
            // and locks Android Swappy / iOS CADisplayLink to the boot 60Hz VSync period.
            if (QualitySettings.vSyncCount != 0)
                QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != gameSettings.TargetFps)
                Application.targetFrameRate = gameSettings.TargetFps;
#if UNITY_ANDROID && !UNITY_EDITOR
            ApplyAndroidDisplayRefreshRate(gameSettings.TargetFps);
#endif
            ApplyWorldResolution();
            Shader.SetGlobalFloat("_LovePlusHairQuality", gameSettings.HairQuality);
            scenarioFashionSession?.SetCharacterOutlineEnabled(gameSettings.EnableCharacterOutline);
            loverPhotographyPreview?.SetOutlineEnabled(gameSettings.EnableCharacterOutline);
            void SetOption(string name, LovePlusGameSettingsState.Optimization option) =>
                Shader.SetGlobalFloat(name, (gameSettings.Optimizations & option) != 0 ? 1f : 0f);
            SetOption("_LovePlusFastCharacters", LovePlusGameSettingsState.Optimization.Character);
            SetOption("_LovePlusFastBackgrounds", LovePlusGameSettingsState.Optimization.Background);
            SetOption("_LovePlusNearestMip", LovePlusGameSettingsState.Optimization.NearestMip);
            SetOption("_LovePlusSkipSpecular", LovePlusGameSettingsState.Optimization.SkipSpecular);
            LovePlus.Models.LovePlusNativeMaterialState.SetSimplifiedHardwareMipFilter(
                (gameSettings.Optimizations & LovePlusGameSettingsState.Optimization.NearestMip) != 0);
#endif
            LovePlusFonts.Configure(gameSettings);
            SyncMicrophoneSettings();
            uiFont = LovePlusFonts.Current(LovePlusFontRole.Interface) ?? uiFont;
            titlePresentation?.SetMusicVolume(gameSettings.BgmVolume);
            if (dialogueAudioSource != null)
            {
                dialogueAudioSource.volume = gameSettings.VoiceVolume;
            }
            dialoguePresenter?.SetTypewriterSpeed(
                gameSettings.TypewriterCharactersPerSecond);
            backgroundPresentation?.SetUseHighDefinitionAssets(
                gameSettings.UseHighDefinitionBackgrounds);
            backgroundPresentation?.SetBackgroundBlurEnabled(gameSettings.BlurSceneBackgrounds);
            //Settings are also initialized before a new player's room is
            //selected, and can be changed over Title. Refresh only a live,
            //visible room; ShowRoom still validates the actual saved style.
            if (demoInitialized && roomBackdrops.Any(backdrop => backdrop.Image != null &&
                backdrop.Image.gameObject.activeInHierarchy))
                RefreshRoomBackground();
            eventSpritePresentation?.SetUseHighDefinitionAssets(
                gameSettings.UseHighDefinitionCg);
            eventGalleryUi?.SetUseHighDefinitionCg(gameSettings.UseHighDefinitionCg);
            townMapPresentation?.SetUseHighDefinitionBackgrounds(gameSettings.UseHighDefinitionBackgrounds);
            if (audioPresentation != null)
            {
                audioPresentation.SetUserVolume(
                    ScenarioAudioBus.BackgroundMusic,
                    gameSettings.BgmVolume);
                audioPresentation.SetUserVolume(
                    ScenarioAudioBus.SoundEffect,
                    gameSettings.SoundEffectVolume);
                audioPresentation.SetUserVolume(
                    ScenarioAudioBus.Environment,
                    gameSettings.SoundEffectVolume);
            }
            RefreshDebugFeatureAvailability();
        }

        private void CreateRoomScreen()
        {
            if (roomScreenBuilt && roomRoot != null)
                return;
            roomScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateRoomScreen").Auto();
            if (roomRoot == null)
                roomRoot = CreateRectObject("Myroom UI", canvas.transform);
            if (!synchronousLoading) roomRoot.SetActive(false);
            Stretch((RectTransform)roomRoot.transform);
            var backing = roomRoot.GetComponent<Image>() ?? roomRoot.AddComponent<Image>();
            backing.color = Paper;
            backing.raycastTarget = false;

            backing.color = Color.clear;

            roomContent = CreateRectObject("Myroom Content", roomRoot.transform);
            Stretch((RectTransform)roomContent.transform);

            // Original main_lyt_right rows sat at 122/69/16 with the icon grid at
            // -75/-130 on a full 240x320 page; everything shifts and tightens a
            // little so the top bar (40) and status bar (32) stay visible.
            roomPrimaryActionBar = CreateSharedRoomMenuBar(
                roomContent.transform, 0, new Vector2(0f, MyroomMainBarTopY),
                "日程", "main_icon_scdule_RGBA4_NEW", () =>
                    ShowRoomHelpOrContinue(roomRoot,
                        persistentSession.StoryMode.Phase == LovePlusStoryModePhase.DayComplete
                            ? FriendSleepHelp : FriendScheduleHelp,
                        () => PlayRoomMenuExit(OpenScheduleOrSleepFromRoom)));
            roomMailBar = CreateSharedRoomMenuBar(
                roomContent.transform, 1, new Vector2(0f, MyroomMainBarTopY - MyroomMainBarSpacing),
                "邮件", "main_icon_mail_RGBA4_NEW", () =>
                    ShowRoomHelpOrContinue(roomRoot, FriendMailHelp, () => PlayRoomMenuExit(OpenFriendMailFromRoom)));
            roomTelephoneBar = CreateSharedRoomMenuBar(
                roomContent.transform, 2, new Vector2(0f, MyroomMainBarTopY - MyroomMainBarSpacing * 2f),
                "电话", "main_icon_tel_RGBA4_NEW", () => PlayRoomMenuExit(OpenFriendTelephoneFromRoom));

            // Icon grid: original row1 (calender/web/map/MYdata) and row2
            // (option/game/album/save) columns at -83/-28/27/82.
            roomIconGrid = CreateRectObject("Room Icon Grid", roomContent.transform);
            SetBottomAnchoredRect(
                (RectTransform)roomIconGrid.transform,
                new Vector2(ScenarioReferenceWidth, MyroomIconGridHeight),
                ScenarioStatusBarHeight + MyroomIconGridBottomPadding);
            var iconColumns = new[] { -83f, -28f, 27f, 82f };
            var rowOne = MyroomIconGridRowOffset;
            var rowTwo = -MyroomIconGridRowOffset;
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn04_0", new Vector2(iconColumns[0], rowOne),
                "common_icon_calender_RGBA4", null);
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn05_0", new Vector2(iconColumns[1], rowOne),
                "common_icon_web_RGBA4", null);
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn06_0", new Vector2(iconColumns[2], rowOne),
                "common_icon_map_RGBA4", null);
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn07_0", new Vector2(iconColumns[3], rowOne),
                "common_icon_MYdata_RGBA4", () =>
                    ShowRoomHelpOrContinue(roomRoot, FriendMyDataHelp, () => PlayRoomMenuExit(OpenTodoFromRoom)));
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn09_0", new Vector2(iconColumns[0], rowTwo),
                "common_icon_option_RGBA4", () =>
                    ShowRoomHelpOrContinue(roomRoot, FriendSettingsHelp, () => PlayRoomMenuExit(OpenGameSettingsFromRoom)));
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn11_0", new Vector2(iconColumns[1], rowTwo),
                "common_icon_game_RGBA4", null);
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn10_0", new Vector2(iconColumns[2], rowTwo),
                "common_icon_album_RGBA4", null);
            CreateRoomIconButton(
                roomIconGrid.transform, "main_pts_btn08_0", new Vector2(iconColumns[3], rowTwo),
                "common_icon_save_RGBA4", () => ShowRoomHelpOrContinue(roomRoot, FriendSaveHelp, SaveFromRoom));

            var hintBackground = AddSolidImage(
                "Room Hint Backing", roomContent.transform,
                new Color(0.11f, 0.25f, 0.27f, 0.78f),
                new Vector2(0f, -74f), new Vector2(196f, 22f));
            hintBackground.raycastTarget = false;
            roomHintText = AddText(
                "Room Hint", hintBackground.transform, string.Empty, 9,
                new Color(0.97f, 1f, 1f, 0.98f),
                Vector2.zero, new Vector2(190f, 20f),
                TextAnchor.MiddleCenter);
            roomHintText.raycastTarget = false;
            hintBackground.gameObject.SetActive(false);

            var roomHud = new ScenarioHudWidgets
            {
                UsesOriginalCalendarSeason = true
            };
            scenarioHudInstances.Add(roomHud);
            roomTopBar = CreateOriginalTopBar(
                roomRoot.transform, roomHud, "自　宅", out _, out _).gameObject;
            CreateOriginalStatusBar(roomRoot.transform, roomHud);
            roomStatusBar = roomHud.StatusBarRoot;
            roomSaveDialog = gameObject.AddComponent<LovePlusMyroomSaveDialog>();
            roomSaveDialog.Initialize(
                roomRoot.transform,
                uiFont,
                () => TrySavePersistentSession("room-manual-save"),
                ShowTitle,
                PlayUiSoundEffect,
                roomContent,
                roomTopBar,
                roomStatusBar);
            roomSaveDialog.UseSaveAndReturn(() => TrySaveStoryBoundary("room-save-and-return", returnToTitle: true));
            roomSaveDialog.SaveWhileShowingProgress = SaveRoomBoundaryAsync;
            roomSaveDialog.UseWhiteSaveTransition(canvas);
            roomRoot.SetActive(false);
        }

        private void CreateTodoScreen()
        {
            if (todoScreenBuilt && todoUi != null)
                return;
            todoScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateTodoScreen").Auto();
            if (todoRoot == null)
                todoRoot = CreateRectObject("ToDo UI", canvas.transform);
            Stretch((RectTransform)todoRoot.transform);
            var backing = todoRoot.GetComponent<Image>() ?? todoRoot.AddComponent<Image>();
            backing.color = Paper;
            backing.raycastTarget = false;
            backing.color = Color.clear;

            todoUi = gameObject.AddComponent<LovePlusTodoUi>();
            todoUi.Initialize(
                todoRoot,
                uiFont,
                () => persistentSession.ScenarioState,
                () => Math.Max(0, persistentSession.Progression.Calendar.Day),
                ResolveTodoRelationshipDays,
                () =>
                {
                    if (persistentSession.Progression.LoverMode.IsActive) ReturnToLoverHome();
                    else ShowRoom();
                },
                () => MarkBrowsingViewFlagDirty("todo-status-updated"),
                PlayUiSoundEffect);
            todoUi.ConfigureLoverMenus(
                () => persistentSession?.Progression?.LoverMode?.IsActive == true,
                ShowLoverInventory, ShowCameraEquipment,
                () => persistentSession?.Progression?.LoverMode?.Wallet?.balance,
                HasNewLoverInventory, () => persistentSession.ScenarioState.ReadBitFlag(0x0400069a) != 0,
                () => persistentSession?.Progression?.LoverMode?.IsActive == true ? persistentSession.Progression.LoverMode.GirlId : -1,
                () => persistentSession?.Progression?.LoverMode?.Inventory,
                () => { try { return PhotoAlbum.CountEntries(); } catch { return -1; } },
                () => persistentSession?.Progression?.LoverMode?.IsActive == true ? persistentSession.Progression.LoverMode.Friendship : null);
            todoUi.ConfigureLoverTodos(
                () => storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow,
                () => CreateLoverTodoConditionEvaluator(storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow));
        }

        private bool pendingBrowsingFlagSave;
        private bool audioFrameDispatchPending;

        private void MarkBrowsingViewFlagDirty(string reason)
        {
            if (synchronousLoading || !Application.isPlaying)
            {
                TryPersistBrowsingMutation(reason);
                return;
            }
            if (persistentSession?.CanSave != true || IsMyroomDebugTest || profilePreviewOnly ||
                dateTravelDebugOriginal != null || IsSkipHome) return;
            pendingBrowsingFlagSave = true;
        }

        private void FlushPendingBrowsingFlagsIfNeeded(string reason)
        {
            if (!pendingBrowsingFlagSave) return;
            pendingBrowsingFlagSave = false;
            TryPersistBrowsingMutation(reason);
        }

        private void RunAfterAudioFrame(Action action)
        {
            if (action == null) return;
            if (synchronousLoading || !Application.isPlaying || IsMyroomDebugTest)
            {
                action();
                return;
            }
            if (audioFrameDispatchPending) return;
            StartCoroutine(RunAfterAudioFrameRoutine(action));
        }

        private IEnumerator RunAfterAudioFrameRoutine(Action action)
        {
            audioFrameDispatchPending = true;
            // Let Unity's PostLateUpdate submit AudioSource.Play() to FMOD and draw
            // the button press visual before executing heavy destination construction.
            yield return null;
            audioFrameDispatchPending = false;
            action?.Invoke();
        }

        private void TryPersistBrowsingMutation(string reason)
        {
            pendingBrowsingFlagSave = false;
            if (persistentSession?.CanSave != true || IsMyroomDebugTest || profilePreviewOnly ||
                dateTravelDebugOriginal != null || IsSkipHome) return;
            var preserveHomeResume = ReferenceEquals(loverHomeMenuOwner, persistentSession) &&
                ReferenceEquals(loverHomeMenuState, persistentSession.ScenarioState) &&
                loverHomeMenuRevision == persistentSession.Revision;
            try
            {
                if (Application.isPlaying && !synchronousLoading && !persistentSession.HasScheduledEventCheckpoint)
                {
                    if (persistentSession.TrySaveInBackground(error =>
                        {
                            loverHomeSaveNeedsRetry = true;
                            Debug.LogWarning($"LOVEPLUS_BROWSING_PERSIST_FAILED: reason={reason}, error={error.Message}");
                        }))
                    {
                        if (preserveHomeResume) loverHomeMenuRevision = persistentSession.Revision;
                        InvalidateTitleSaveSummaries();
                        return;
                    }
                }
                persistentSession.Save();
                if (preserveHomeResume) loverHomeMenuRevision = persistentSession.Revision;
                InvalidateTitleSaveSummaries();
            }
            catch (Exception error)
            {
                loverHomeSaveNeedsRetry = true;
                Debug.LogWarning($"LOVEPLUS_BROWSING_PERSIST_FAILED: reason={reason}, error={error.Message}");
            }
        }

        private int ResolveTodoRelationshipDays()
        {
            var progression = persistentSession?.Progression;
            if (progression?.LoverMode?.IsActive != true) return 0;
            var statistics = new LovePlusLoverStatisticsState(persistentSession.ScenarioState);
            if (statistics.TryReadClockTotal(0x10, out var nativeDays))
                return checked((int)Math.Min(nativeDays, (uint)int.MaxValue));
            var started = progression.ProfileConfessionDate ?? progression.LoverMode.RelationshipStartedDate;
            if (!started.HasValue) return 0;
            var observed = storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
            return Math.Max(1, (int)(observed.Date - started.Value.Date).TotalDays + 1);
        }

        private void OpenTodoFromRoom()
        {
            CreateTodoScreen();
            LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, false);
            roomSaveDialog?.HideImmediately();
            endingSaveDialog?.HideImmediately();
            roomRoot.SetActive(false);
            todoRoot.GetComponent<Image>().color = Color.clear;
            EnsureLoverRoomShell();
            todoUi.ShowMainMenu(persistentSession);
            RefreshRoomBackground();
            RefreshHomeBgm();
            Debug.Log("LOVEPLUS_TODO_UI_OPENED");
        }

        private void CreateFriendCommunicationsScreens()
        {
            if (friendCommunicationsScreensBuilt && friendMailUi != null)
                return;
            friendCommunicationsScreensBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateFriendCommunicationsScreens").Auto();
            if (friendMailRoot == null)
                friendMailRoot = CreateRectObject("Friend Mail UI", canvas.transform);
            if (!synchronousLoading) friendMailRoot.SetActive(false);
            Stretch((RectTransform)friendMailRoot.transform);

            friendMailUi = friendMailRoot.AddComponent<LovePlusFriendMailUi>();
            friendMailUi.Initialize(persistentSession, uiFont,
                null, ShowRoom, PlayUiSoundEffect);
            friendMailUi.ConfigureAttachments(ResolveLoverMailPhotoAttachment, IsLoverMailPhotoCapturePending);
            friendMailRoot.SetActive(false);

            if (friendTelephoneRoot == null)
                friendTelephoneRoot = CreateRectObject("Friend Telephone UI", canvas.transform);
            if (!synchronousLoading) friendTelephoneRoot.SetActive(false);
            Stretch((RectTransform)friendTelephoneRoot.transform);
            for (var girl = 0; girl < friendTelephoneButtons.Length; girl++)
            {
                var capturedGirl = girl;
                var contactButton = CreateContactHeroineItem(friendTelephoneRoot.transform,
                    girl, () =>
                    {
                        if (LovePlusMenuSlide.IsPlaying(friendTelephoneRoot.transform)) return;
                        PlayUiSoundEffect(0x0100031au);
                        PlaceFriendTelephoneCall(capturedGirl);
                    });
                BindRoomSubmenuPressSound(contactButton);
                friendTelephoneButtons[girl] = contactButton;
            }
            friendTelephoneStatusText = AddText(
                "Telephone Status", friendTelephoneRoot.transform, string.Empty, 9,
                new Color(0.32f, 0.51f, 0.52f), new Vector2(0f, -104f),
                new Vector2(220f, 30f), TextAnchor.MiddleCenter);
            var telephoneBack = LovePlusMyroomBackButton.Create(friendTelephoneRoot.transform, uiFont, () =>
            {
                if (LovePlusMenuSlide.IsPlaying(friendTelephoneRoot.transform)) return;
                PlayUiSoundEffect(0x0100031bu);
                LovePlusMenuSlide.Play<LovePlusIconMenuItem>((RectTransform)friendTelephoneRoot.transform, ShowRoom);
            });
            BindRoomSubmenuPressSound(telephoneBack);
            friendTelephoneRoot.SetActive(false);
        }

        private void CreateRoomIconButton(
            Transform parent,
            string buttonName,
            Vector2 position,
            string iconResource,
            Action onConfirm)
        {
            var paneToken = buttonName.Replace("main_pts_", string.Empty)
                .Replace("_0", string.Empty);
            var root = CreateRectObject($"Room Icon {paneToken}", parent);
            SetRect(
                (RectTransform)root.transform,
                position,
                new Vector2(MyroomIconButtonSize, MyroomIconButtonSize));
            var animator = root.AddComponent<LovePlusMyroomButtonAnimator>();
            animator.Initialize(buttonName + "_tag", onConfirm, pressOnly: true);
            animator.ConfigureSounds(PlayUiSoundEffect);
            roomMenuTransition.RegisterCompactIcon(animator);

            var anm = CreateRectObject($"main_anm_{paneToken}_0", root.transform);
            SetRect(
                (RectTransform)anm.transform,
                Vector2.zero,
                new Vector2(MyroomIconButtonSize, MyroomIconButtonSize));
            var iconRoot = CreateRectObject($"main_pic_{paneToken}_0", anm.transform);
            SetRect((RectTransform)iconRoot.transform, Vector2.zero, Vector2.one * MyroomIconButtonSize);
            var icon = iconRoot.AddComponent<Image>();
            icon.sprite = LovePlusResources.Load<Sprite>($"LovePlusDemo/UI/RoomIconRedraw/{iconResource}")
                ?? LovePlusResources.Load<Sprite>($"LovePlusDemo/UI/Myroom/{iconResource}");
            icon.preserveAspect = true;
            icon.raycastTarget = false;

            AddRoomTouchPane(
                $"main_bou_{paneToken}_0", root.transform,
                Vector2.zero, new Vector2(MyroomIconTouchSize, MyroomIconTouchSize));

            animator.RegisterPane(anm.name, (RectTransform)anm.transform, null);
            animator.RegisterPane(icon.name, (RectTransform)icon.transform, icon);
            // A missing destination is visibly unavailable, never a clickable placeholder.
            animator.Interactable = onConfirm != null;
        }

        /// <summary>An invisible raycast pane; pointer events bubble up to the
        /// button's <see cref="LovePlusMyroomButtonAnimator"/>.</summary>
        private GameObject AddRoomTouchPane(
            string name, Transform parent, Vector2 position, Vector2 size)
        {
            var result = CreateRectObject(name, parent);
            SetRect((RectTransform)result.transform, position, size);
            var target = result.AddComponent<Image>();
            target.color = new Color(1f, 1f, 1f, 0.001f);
            return result;
        }

        private void OpenScheduleFromRoom()
        {
            storyModeSession.ResetPlanningInputSelections();
            ShowDaily();
            CloseFriendScheduleTutorial();
            friendScheduleTutorial = LovePlusFirstTutorialDialog.ShowFriendSchedule(
                dailyRoot.transform, uiFont, persistentSession, PlayUiSoundEffect);
        }

        private void CloseFriendScheduleTutorial()
        {
            friendScheduleTutorial?.Dispose();
            friendScheduleTutorial = null;
        }

        private void SaveFromRoom()
        {
            roomSaveDialog?.Show();
        }

        private void OpenFriendMailFromRoom()
        {
            CreateFriendCommunicationsScreens();
            // File selection replaces persistentSession after this UI was
            // created. Reading/sending must use the same owner we persist.
            friendMailUi.BindSession(persistentSession);
            LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, true);
            SetPrimaryPanelsInactive();
            EnsureLoverRoomShell();
            friendMailRoot.SetActive(true);
            RefreshRoomBackground();
            friendMailUi.ShowFromRoom();
            RefreshScenarioDebugPanel();
        }

        private void OpenFriendTelephoneFromRoom()
        {
            CreateFriendCommunicationsScreens();
            if (!LovePlusFriendModeTelephoneResolver.IsEnabled(persistentSession.Progression)) return;
            SetPrimaryPanelsInactive();
            EnsureLoverRoomShell("电 话");
            friendTelephoneRoot.SetActive(true);
            RefreshFriendTelephoneScreen();
        }

        private void RefreshFriendTelephoneScreen()
        {
            var progression = persistentSession.Progression;
            var callable = LovePlusFriendModeTelephoneResolver.CallableGirlSelectors(progression);
            for (var girl = 0; girl < friendTelephoneButtons.Length; girl++)
            {
                friendTelephoneButtons[girl].interactable =
                    callable.Contains(girl);
            }
            friendTelephoneStatusText.text =
                LovePlusFriendModeTelephoneResolver.IsEnabled(progression)
                    ? "連絡先を選んで電話します"
                    : "原版朋友模式不提供主动拨号";
        }

        private void PlaceFriendTelephoneCall(int girlSelector)
        {
            var names = new[] { "高嶺 愛花", "小早川 凛子", "姉ヶ崎 寧々" };
            try
            {
                if (!EnsureScriptBankCatalogLoaded())
                {
                    friendTelephoneStatusText.text = "原版電話脚本が見つかりません";
                    return;
                }
                var token = LovePlusFriendModeTelephoneResolver.ConversationToken(
                    persistentSession.Progression, girlSelector);
                var loaded = LovePlusScenarioPlayerLoader.LoadRoute(
                    scriptBankScan, scriptBankCatalog, token);
                persistentSession.ScenarioState.WriteNativeValue(
                    LovePlusNativeStateKeys.NativeCommandValue(106),
                    LovePlusFriendModeTelephoneResolver.NormalFriendTelephoneType);
                pendingFriendTelephoneGirl = girlSelector;
                var scene = new LovePlusDemoSceneDefinition(
                    $"friend-telephone-{girlSelector}-{token:x16}",
                    $"friend-mode:telephone:{girlSelector}:{persistentSession.Progression.Calendar.Day}",
                    loaded.Entry.sceneId,
                    loaded.ScenarioObject.index,
                    $"{loaded.Entry.script}.scenario.json.gz",
                    $"電話　{names[girlSelector]}",
                    $"{names[girlSelector]}への電話",
                    presentsChoice: loaded.ScenarioObject.blocks
                        .Where(value => value != null)
                        .SelectMany(value => value.operations ?? Array.Empty<ScenarioOperation>())
                        .Any(value => value?.op == "dispatch_id_group"),
                    includedInStoryRoute: false,
                    visibleInSceneSelect: false,
                    openingCharacter: girlSelector);
                Debug.Log(
                    "LOVEPLUS_FRIEND_MODE_TELEPHONE_ROUTE: " +
                    $"girl={girlSelector}, type={LovePlusFriendModeTelephoneResolver.NormalFriendTelephoneType}, " +
                    $"token=0x{token:x16}, object={loaded.ScenarioObject.index}");
                StartScene(
                    scene,
                    DemoPlayMode.FriendTelephone,
                    checked((int)(token & 0xffffu)),
                    scene.StoryEventId,
                    loaded);
            }
            catch (Exception exception) when (
                exception is KeyNotFoundException ||
                exception is FormatException ||
                exception is IOException ||
                exception is ArgumentException ||
                exception is InvalidOperationException)
            {
                pendingFriendTelephoneGirl = -1;
                friendTelephoneStatusText.text = "原版電話ルートを開始できません";
                Debug.LogWarning(
                    $"LOVEPLUS_FRIEND_MODE_TELEPHONE_UNAVAILABLE: girl={girlSelector}, " +
                    $"error={exception.Message}");
            }
        }

        private void FinishFriendTelephone(bool succeeded)
        {
            var girl = pendingFriendTelephoneGirl;
            pendingFriendTelephoneGirl = -1;
            if (!succeeded || girl < 0)
            {
                persistentSession.AbortEvent();
            }
            else
            {
                persistentSession.CompleteEvent(recordCompletion: false);
                LovePlusFriendModeTelephoneResolver.RecordCall(
                    persistentSession.Progression,
                    girl,
                    LovePlusFriendModeTelephoneResolver.NormalFriendTelephoneType,
                    LovePlusFriendTelephoneOutcome.Completed);
            }

            SetPrimaryPanelsInactive();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            EnsureLoverRoomShell("电 话");
            friendTelephoneRoot.SetActive(true);
            RefreshFriendTelephoneScreen();
            if (girl >= 0)
            {
                var names = new[] { "高嶺 愛花", "小早川 凛子", "姉ヶ崎 寧々" };
                friendTelephoneStatusText.text = succeeded
                    ? $"{names[girl]}との通話が終わりました"
                    : $"{names[girl]}への電話を中断しました";
            }
            RefreshPersistentUi();
        }

        private void PlayRoomMenuExit(Action onComplete)
        {
            roomMenuTransition.Play(() =>
            {
                onComplete?.Invoke();
                var screenTransitionRunning = canvas != null &&
                    canvas.TryGetComponent<LovePlusScreenTransition>(out var screenTransition) &&
                    screenTransition.IsRunning;
                if (loverTravelTransitioning || lplusEntering || screenTransitionRunning)
                {
                    return;
                }
                if ((roomRoot != null && roomRoot.activeInHierarchy) ||
                    (loverHomeRoot != null && loverHomeRoot.activeInHierarchy &&
                     loverSaveDialog?.IsVisible != true && settingsOverlay?.IsVisible != true))
                {
                    roomMenuTransition.Reset();
                }
            }, MyroomMainMenuExitSpeed);
        }

        private Coroutine roomHintCoroutine;

        private void ShowRoomHint(string message)
        {
            if (roomHintText == null)
            {
                return;
            }
            roomHintText.text = message;
            roomHintText.transform.parent.gameObject.SetActive(true);
            if (roomHintCoroutine != null)
            {
                StopCoroutine(roomHintCoroutine);
            }
            roomHintCoroutine = StartCoroutine(HideRoomHintAfterDelay());
        }

        private IEnumerator HideRoomHintAfterDelay()
        {
            yield return new WaitForSecondsRealtime(2.2f);
            if (roomHintText != null)
            {
                roomHintText.transform.parent.gameObject.SetActive(false);
            }
            roomHintCoroutine = null;
        }

        // Native 27e470 contributes 30,000,000 ns (30 ms) per 3DS engine frame (~33.33 Hz).
        // Pace the live Unity Update loop against this 30 ms step so 60/120 Hz devices
        // match retail delivery timing, while direct UpdateFriendPendingMail() calls stay
        // single-tick deterministic for unit/UI regression tests.
        private const float FriendPendingMailStepSeconds = 0.03f;
        private float friendPendingMailAccumulatorSeconds;

        private void ResetFriendPendingMailPacing() => friendPendingMailAccumulatorSeconds = 0f;

        private void PumpFriendPendingMail(float deltaSeconds)
        {
            if (applicationPaused || deltaSeconds <= 0f)
            {
                friendPendingMailAccumulatorSeconds = 0f;
                return;
            }
            // Cap single-frame delta so OS suspension/hitches never catch up offline time.
            friendPendingMailAccumulatorSeconds += Mathf.Min(deltaSeconds, FriendPendingMailStepSeconds * 4f);
            while (friendPendingMailAccumulatorSeconds >= FriendPendingMailStepSeconds)
            {
                friendPendingMailAccumulatorSeconds -= FriendPendingMailStepSeconds;
                UpdateFriendPendingMail();
            }
        }

        private void UpdateFriendPendingMail()
        {
            // Native 699dac -> 6b144c updates the owner once per engine frame;
            // 6a5080 queues the next frame after rendering completes. Platform
            // suspension does not supply elapsed/catch-up owner updates. Keep
            // that separate from the in-game shared-calendar freeze bit below.
            if (applicationPaused)
            {
                friendPendingMailAccumulatorSeconds = 0f;
                return;
            }
            // Friend 4b0b48(type 42) freezes the shared calendar on Mail Home
            // entry; 4d9230 unfreezes on Home return. It does NOT use RealTime
            // 4b3098's f9 pause. Native 288120 bypasses calendar freeze in
            // slots 1..3, so mail-page visibility alone cannot stop the owner.
            // 4bd08c attaches Mail to FriendHome, alongside the Schedule child;
            // 6b12e8 visits both. 4b0b48(type 5b) does not freeze the calendar.
            // ExecEventStartUp/Command (75/77) also remain FriendHome children.
            // Their +10 entry callback reaches 4e5318 and freezes this same
            // clock, not the Mail owner. Do not include isolated script replays.
            var mailPage = friendMailRoot != null && friendMailRoot.activeInHierarchy;
            var homePage = roomRoot != null && roomRoot.activeInHierarchy;
            var schedulePage = dailyRoot != null && dailyRoot.activeInHierarchy;
            var resultPage = normalResultRoot != null && normalResultRoot.activeInHierarchy;
            var friendEvent = scenarioSessionActive &&
                (activePlayMode == DemoPlayMode.StoryOpening ||
                 activePlayMode == DemoPlayMode.ScheduledEvent);
            if ((!homePage && !mailPage && !schedulePage && !friendEvent && !resultPage) ||
                profilePreviewOnly ||
                persistentSession?.Progression?.FriendMode.IsActive != true ||
                (settingsOverlay != null && settingsOverlay.IsVisible))
            {
                friendPendingMailAccumulatorSeconds = 0f;
                return;
            }
            var pending = persistentSession.Progression.FriendMode.Communications.PendingMail;
            var before = pending.Count;
            // Entry callbacks establish the shared clock. Keep these page
            // checks for restored/constructed UI; Estimate only inherits it.
            if (mailPage || friendEvent)
                LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, true);
            else if (homePage)
                LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, false);
            var delivered = pending.UpdateOwner(persistentSession.Progression, (int)CurrentFriendModeHomeSlot(),
                ownerStateBlocked: LovePlusFriendTimeFlags.IsClockFrozen(persistentSession.ScenarioState),
                state: persistentSession.ScenarioState,
                observedClock: persistentSession.ObservedLocalNow);
            if (pending.Count == before) return;
            if (delivered.Count > 0)
            {
                PlayUiSoundEffect(LovePlusMailRingtoneState.DefaultSound);
                if (!profilePreviewOnly) TryPersistBrowsingMutation("friend-pending-mail-delivered");
                if (friendMailRoot != null && friendMailRoot.activeInHierarchy)
                    friendMailUi?.RefreshLiveMailView();
            }
            RefreshRoomMenuState();
            RefreshScenarioDebugPanel();
        }

        private void ShowRoom()
        {
            CloseFriendScheduleTutorial();
            FlushPendingBrowsingFlagsIfNeeded("return-to-friend-room");
            if (persistentSession?.Progression?.LoverMode?.IsActive == true)
            {
                ShowLoverHome();
                return;
            }
            ObserveAudioHomeMap(knownSource: false);
            HomeProcessPersonEyesOwner();
            LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, false);
            roomSaveDialog?.HideImmediately();
            endingSaveDialog?.HideImmediately();
            todoUi?.HideImmediately();
            roomMenuTransition.Reset();
            ResetPortableScreenBoundary("show-room");
            SetStoryModePanelsInactive();
            scenarioFashionSession?.Deactivate();
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            titlePresentation.Hide();
            dailyRoot.SetActive(false);
            sceneSelectRoot.SetActive(false);
            scriptBankSelectRoot.SetActive(false);
            scriptBankDetailRoot.SetActive(false);
            dialogueRoot.SetActive(false);
            summaryRoot.SetActive(false);
            EnsureLoverRoomShell();
            CreateRoomScreen();
            roomRoot.SetActive(true);
            if (roomHintText != null)
            {
                roomHintText.transform.parent.gameObject.SetActive(false);
            }
            RefreshPersistentUi();
            RefreshRoomMenuState();
            RefreshRoomBackground();
            RefreshHomeBgm();
            RefreshScenarioHudIcons();
            RefreshScenarioDebugPanel();
            ShowQuestRewardNotice(roomRoot);
        }

        private LovePlusFriendModeHomeSlot CurrentFriendModeHomeSlot()
        {
            if (storyModeSession != null)
                return (LovePlusFriendModeHomeSlot)storyModeSession.MailOwnerSlot;
            if (persistentSession?.StoryMode?.Phase == LovePlusStoryModePhase.DayComplete)
            {
                return LovePlusFriendModeHomeSlot.Completed;
            }
            return (LovePlusFriendModeHomeSlot)
                persistentSession.Progression.Calendar.DayPart;
        }

        private void RefreshRoomMenuState()
        {
            if (roomPrimaryActionBar == null || persistentSession?.StoryMode == null)
            {
                return;
            }

            var story = persistentSession.StoryMode;
            var sleeping =
                story.Phase == LovePlusStoryModePhase.DayComplete ||
                (story.Phase == LovePlusStoryModePhase.Faulted &&
                 story.CurrentDaySchedule == null &&
                 story.PendingFollowupEvent != null);
            SetSharedRoomMenuContent(roomPrimaryActionBar,
                sleeping ? "common_icon_sleep" : "main_icon_scdule_RGBA4_NEW",
                sleeping ? "睡觉" : "日程");
            roomPrimaryActionBar.Interactable = true;
            if (roomMailBar != null)
                roomMailBar.Notification.Attention = persistentSession.Progression.FriendMode.Communications.UnreadCount > 0;
            SetRoomNew(roomContent.transform, "Room Icon btn07", todoUi?.HasNewMyData == true);
            if (roomTelephoneBar != null)
            {
                roomTelephoneBar.Interactable =
                    LovePlusFriendModeTelephoneResolver.IsEnabled(
                        persistentSession.Progression);
            }
        }

        private void OpenScheduleOrSleepFromRoom()
        {
            var story = persistentSession.StoryMode;
            if (story.Phase == LovePlusStoryModePhase.DayComplete)
            {
                PlayRoomSleepTransition(roomRoot, SleepAndStartNextDay);
                return;
            }
            if (story.Phase == LovePlusStoryModePhase.Faulted)
            {
                if (story.CurrentDaySchedule == null && story.PendingFollowupEvent != null)
                {
                    PlayRoomSleepTransition(roomRoot, () => StartOrContinueStory());
                }
                else
                {
                    StartOrContinueStory();
                }
                return;
            }
            OpenScheduleFromRoom();
        }

        private void SleepAndStartNextDay()
        {
            var pendingMail = LovePlusFriendModeDayEndMailResolver.Consume(
                persistentSession.ScenarioState,
                persistentSession.Progression);

            if (pendingMail.HasPendingMail)
            {
                CreateFriendCommunicationsScreens();
                Debug.Log(
                    "LOVEPLUS_FRIEND_MODE_DAY_END_MAIL: " +
                    $"girl={pendingMail.GirlSelector}, " +
                    $"flag=0x{pendingMail.PendingFlag:x8}");
                if (friendMailUi != null && friendMailRoot != null)
                {
                    // 004b1a2c -> 004b095c -> process 0x5f (MailHome+0x98 = 1):
                    // auto-present Friend day-end coda mail before advancing to next day.
                    PlayUiSoundEffect(LovePlusMailRingtoneState.DefaultSound);
                    friendMailUi.BindSession(persistentSession);
                    LovePlusFriendTimeFlags.SetClockFrozen(persistentSession.ScenarioState, true);
                    SetPrimaryPanelsInactive();
                    EnsureLoverRoomShell();
                    friendMailRoot.SetActive(true);
                    RefreshRoomBackground();
                    friendMailUi.ShowDayEndReceivedMail(pendingMail.ReceivedMail?.Id, CompleteSleepAfterDayEndMail);
                    RefreshScenarioDebugPanel();
                    return;
                }
            }

            CompleteSleepAfterDayEndMail();
        }

        private void CompleteSleepAfterDayEndMail()
        {
            storyModeSession.SleepAndBuildNextDay();
            if (persistentSession.StoryMode.Phase ==
                LovePlusStoryModePhase.ExecutingScenario)
            {
                StartOrContinueStory();
                return;
            }
            var ordinaryMail = LovePlusFriendModeOrdinaryMailResolver.TryGenerateForCurrentDay(
                persistentSession.ScenarioState,
                persistentSession.Progression);
            Debug.Log(
                "LOVEPLUS_FRIEND_MODE_HOME_SLEEP_COMPLETE: " +
                $"gameDay={persistentSession.Progression.Calendar.Day}, " +
                $"date={persistentSession.Progression.Calendar.OriginalDate.Year:0000}-" +
                $"{persistentSession.Progression.Calendar.OriginalDate.Month:00}-" +
                $"{persistentSession.Progression.Calendar.OriginalDate.Day:00}");
            ShowRoom();
            if (ordinaryMail != null)
            {
                PlayUiSoundEffect(LovePlusMailRingtoneState.DefaultSound);
                Debug.Log(
                    "LOVEPLUS_FRIEND_MODE_ORDINARY_MAIL: " +
                    $"girl={ordinaryMail.GirlSelector}, " +
                    $"mailId={ordinaryMail.NativeMailId}, " +
                    $"slot={ordinaryMail.NativeSlotIndex}");
            }
        }

        private bool endingSavePending;

        private void BeginFriendEndingSaveToTitle(string reason, string failureMessage)
        {
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            SetPrimaryPanelsInactive();
            if (endingSaveDialog == null)
            {
                endingSaveDialog = gameObject.AddComponent<LovePlusMyroomSaveDialog>();
                endingSaveDialog.Initialize(safeAreaRoot, uiFont,
                    () => TrySaveStoryBoundary(reason, returnToTitle: true), ShowTitle, PlayUiSoundEffect);
                endingSaveDialog.UseWhiteSaveTransition(canvas);
            }
            if (endingSaveDialog.BeginAutoSaveAndReturn(
                    () => TrySaveStoryBoundary(reason, returnToTitle: true),
                    () =>
                    {
                        endingSavePending = true;
                        ShowStoryModeFailure(failureMessage);
                    }))
            {
                endingSavePending = false;
            }
            RefreshPersistentUi();
            RefreshScenarioDebugPanel();
        }

        private void ShowFriendModeCompletion()
        {
            if (TryCompleteRetrospectReturn()) return;
            if (persistentSession.Progression.LoverMode.IsActive)
            {
                // 4b095c -> SaveDuring (task 0x37) -> Title (task 5): confession
                // commits the Lover Home boundary, saves via SaveDuring, and returns to Title.
                storyModeSession.EnterLoverHome();
                BeginFriendEndingSaveToTitle("confession-title-handoff",
                    "告白剧情已完成，但保存失败。请重试保存后返回标题。");
                return;
            }
            if (persistentSession.Progression.FriendMode.LoverGirlId < 0)
            {
                // 4b095c -> SaveDuring (task 0x37) -> Title (task 5): graduation
                // saves the terminal FriendModeCompleted state and returns to Title.
                BeginFriendEndingSaveToTitle("graduation-title-handoff",
                    "毕业剧情已完成，但保存失败。请重试保存后返回标题。");
                return;
            }
            characterRoot.SetActive(false);
            fullBleedBackdrop.SetActive(true);
            SetPrimaryPanelsInactive();
            CreateSummaryScreen();
            summaryRoot.SetActive(true);
            summaryText.text = "此存档缺少恋人阶段记录。可以从梦境画廊测试梦境；新存档告白成功后可进入恋人生活。";
            summaryPrimaryLabel.text = "返回标题";
            RefreshPersistentUi();
            RefreshScenarioDebugPanel();
        }

        private void RefreshHomeBgm()
        {
            if (audioPresentation == null || persistentSession?.Progression == null)
            {
                return;
            }

            var date = persistentSession.Progression.Calendar.OriginalDate;
            var dayKind = LovePlusFriendModeDayKindResolver.Resolve(persistentSession.Progression.Calendar);
            var slot = CurrentFriendModeHomeSlot();
            LovePlusFriendModeHomeBgmResolution resolution;
            try
            {
                resolution = LovePlusFriendModeHomeBgmResolver.Resolve(
                    new LovePlusFriendModeHomeBgmRequest(
                        date.Year,
                        date.Month,
                        date.Day,
                        slot,
                        dayKind));
            }
            catch (ArgumentException exception)
            {
                Debug.LogError(
                    "LOVEPLUS_FRIEND_MODE_HOME_BGM_MISSING: " + exception.Message);
                return;
            }

            audioPresentation.PlayHomeMusic(resolution.Selector);
            Debug.Log(
                "LOVEPLUS_FRIEND_MODE_HOME_BGM: " +
                $"date={date.Year:0000}-{date.Month:00}-{date.Day:00}, " +
                $"slot={slot}, dayKind={resolution.DayKind}, hour={resolution.VirtualHour}, " +
                $"time={resolution.TimeIndex}, " +
                $"selector=0x{resolution.Selector:x8}, name={resolution.Name}, " +
                $"restDay={resolution.IsRestDayOverride}");
        }

        /// <summary>One full-viewport room layer, independent of page/header geometry.</summary>
        private Image CreateRoomBackdrop(Transform parent)
        {
            var clip = CreateRectObject("Room Background Clip", parent);
            var clipRect = (RectTransform)clip.transform;
            Stretch(clipRect);
            clip.AddComponent<RectMask2D>();

            var backgroundObject = CreateRectObject(
                "Room Background (rotated source)", clip.transform);
            var rect = (RectTransform)backgroundObject.transform;
            var image = backgroundObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = false;

            image.sprite = roomBackdrops.Select(backdrop => backdrop.Image == null ? null : backdrop.Image.sprite)
                .FirstOrDefault(sprite => sprite != null);
            var rotation = LovePlusBackgroundPresentationController.IsUprightStaticSprite(image.sprite)
                ? 0f : LovePlusBackgroundPresentationController.SourceRotationDegrees;
            rect.localEulerAngles = new Vector3(0f, 0f, rotation);
            var backdrop = new RoomBackdrop { Clip = clipRect, Rect = rect, Image = image };
            roomBackdrops.Add(backdrop);
            clip.AddComponent<LovePlusRoomBackdropCover>().Initialize(image);
            ResizeRoomBackgroundToClip(backdrop);
            return image;
        }

        /// <summary>
        /// Resolves and presents the original selector-489 room JPEG for the
        /// persisted room style, original calendar month and current Home slot.
        /// </summary>
        private void RefreshRoomBackground()
        {
            roomBackdrops.RemoveAll(backdrop => backdrop.Image == null || backdrop.Rect == null);
            if (roomBackdrops.Count == 0 || persistentSession?.Progression == null)
            {
                return;
            }
            var progression = persistentSession.Progression;
            if (TryApplyRoomWallpaper()) return;
            if (TryApplyLoverHomeActionBackground()) return;
            if (loverHomeLocationCaption != null) loverHomeLocationCaption.text = "自　宅";
            if (roomWallpaperSprite != null && roomBackdrops.Any(backdrop => backdrop.Image.sprite == roomWallpaperSprite)) roomBackgroundResourcePath = null;
            var style = progression.OpeningProfile.RoomStyle;
            if (style < 0 || style > 2)
            {
                SetMissingRoomBackground(
                    $"invalid room style {style}; expected 0..2");
                return;
            }
            var slot = IsSkipHome ? (LovePlusFriendModeHomeSlot)skipSession.Plan.CurrentSlot : CurrentFriendModeHomeSlot();
            var realtime = progression.LoverMode.IsActive && !progression.IsRetrospectActive && !IsSkipHome;
            LovePlusFriendModeHomeRoomResolution resolution;
            try
            {
                if (realtime)
                {
                    var time = storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
                    var lightsOff = new LovePlusLoverClockRecoveryState(persistentSession.ScenarioState).RoomLightsOff(time);
                    resolution = LovePlusFriendModeHomeRoomResolver.ResolveRealtime(style, time, lightsOff);
                }
                else
                {
                    resolution = LovePlusFriendModeHomeRoomResolver.Resolve(
                        new LovePlusFriendModeHomeRoomRequest(style,
                            IsSkipHome ? skipSession.EntryClock.Month : progression.Calendar.OriginalDate.Month, slot));
                }
            }
            catch (ArgumentException exception)
            {
                SetMissingRoomBackground(exception.Message);
                return;
            }

            var resourcePath = resolution.ResourcePath;
            if (realtime)
            {
                var time = storyModeSession?.LoverCurrentDay?.ObservedAt ?? LoverLocalNow;
                var recovery = new LovePlusLoverClockRecoveryState(persistentSession.ScenarioState);
                if (!recovery.RoomLightsOff(time) &&
                    recovery.TryReadKnownQuestTimeBits(out var questBits, out var questKnown))
                {
                    var stickyMask = LovePlusLoverClockRecoveryState.ApplyStickyBackgroundPeriodMask(
                        0u, (byte)(questBits & questKnown), time.Hour);
                    if ((stickyMask & 0x60u) != 0)
                    {
                        var season = LovePlusFriendModeHomeRoomResolver.SeasonIndexForMonth(time.Month);
                        var light = (stickyMask & 0x40u) != 0 ? 2 : 1;
                        resourcePath = $"{LovePlusFriendModeHomeRoomResolver.ResourceDirectory}/bg_{style:0000}_{season}{light}";
                    }
                }
            }
            var highDefinitionPath = "LovePlusDemo/HighDefinition/Backgrounds/" + Path.GetFileName(resourcePath);
            var useHighDefinition = gameSettings?.UseHighDefinitionBackgrounds == true;
            var expectedPath = useHighDefinition ? highDefinitionPath : resourcePath;
            var allBackdropsLoaded = true;
            for (var index = 0; index < roomBackdrops.Count; index++)
            {
                if (roomBackdrops[index].Image.sprite == null)
                {
                    allBackdropsLoaded = false;
                    break;
                }
            }
            if (allBackdropsLoaded && string.Equals(expectedPath, roomBackgroundResourcePath, StringComparison.Ordinal))
            {
                return;
            }
            var highDefinitionSprite = useHighDefinition
                ? LovePlus.Content.LovePlusResources.Load<Sprite>(highDefinitionPath) : null;
            if (highDefinitionSprite != null) resourcePath = highDefinitionPath;
            if (resourcePath != roomBackgroundResourcePath || !allBackdropsLoaded)
            {
                var sprite = highDefinitionSprite ?? LovePlus.Content.LovePlusResources.Load<Sprite>(resourcePath);
                if (sprite == null)
                {
                    SetMissingRoomBackground(
                        $"date={progression.Calendar.OriginalDate.Year:0000}-" +
                        $"{progression.Calendar.OriginalDate.Month:00}-" +
                        $"{progression.Calendar.OriginalDate.Day:00}, " +
                        $"slot={slot}, style={style}, " +
                        $"backgroundId={resolution.BackgroundId}, " +
                        $"resource={resourcePath}");
                    return;
                }
                var rotation = LovePlusBackgroundPresentationController.IsUprightStaticSprite(
                    sprite, highDefinitionSprite != null)
                    ? 0f : LovePlusBackgroundPresentationController.SourceRotationDegrees;
                roomBackgroundResourcePath = resourcePath;
                foreach (var backdrop in roomBackdrops)
                {
                    backdrop.Rect.localEulerAngles = new Vector3(0, 0, rotation);
                    backdrop.Image.enabled = true;
                    backdrop.Image.color = Color.white;
                    backdrop.Image.sprite = sprite;
                }
                Debug.Log(
                    "LOVEPLUS_FRIEND_MODE_HOME_ROOM: " +
                    $"date={progression.Calendar.OriginalDate.Year:0000}-" +
                    $"{progression.Calendar.OriginalDate.Month:00}-" +
                    $"{progression.Calendar.OriginalDate.Day:00}, " +
                    $"slot={slot}, hour={resolution.VirtualHour}, " +
                    $"style={style}, season={resolution.SeasonIndex}, " +
                    $"time={resolution.TimeIndex}, " +
                    $"backgroundId={resolution.BackgroundId}, " +
                    $"resource={resourcePath}");
            }

            ResizeRoomBackdrops();
        }

        private void SetMissingRoomBackground(string detail)
        {
            roomBackgroundResourcePath = null;
            foreach (var backdrop in roomBackdrops)
            {
                backdrop.Image.enabled = true;
                backdrop.Image.sprite = null;
                backdrop.Image.color = new Color(0.42f, 0.12f, 0.24f, 1f);
            }
            ShowRoomHint("房间资源缺失");
            Debug.LogError("LOVEPLUS_FRIEND_MODE_HOME_ROOM_MISSING: " + detail);
        }

        private void ResizeRoomBackdrops()
        {
            lastRoomBackdropScreenWidth = Screen.width;
            lastRoomBackdropScreenHeight = Screen.height;
            lastRoomBackdropSafeArea = Screen.safeArea;
            roomBackdrops.RemoveAll(backdrop => backdrop.Image == null || backdrop.Rect == null);
            foreach (var backdrop in roomBackdrops)
            {
                ResizeRoomBackgroundToClip(backdrop);
            }
        }

        private static void ResizeRoomBackgroundToClip(RoomBackdrop backdrop)
        {
            if (backdrop != null) LovePlusRoomBackdropCover.Fit(backdrop.Image, backdrop.Clip);
        }

        private void CreateNormalResultScreen()
        {
            if (normalResultScreenBuilt && normalResultRoot != null)
                return;
            normalResultScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateNormalResultScreen").Auto();
            if (normalResultRoot == null)
                normalResultRoot = CreateSolidPanel("Normal Action Result", safeAreaRoot, Paper);
            if (!synchronousLoading) normalResultRoot.SetActive(false);
            AddImage(
                "Top Pattern", normalResultRoot.transform,
                "LovePlusDemo/UI/Daily/common_BG_top_RGBA4",
                new Vector2(0f, 150f), new Vector2(240f, 20f));
            AddImage(
                "Result Frame", normalResultRoot.transform,
                "LovePlusDemo/UI/Daily/main_flame_RGBA4",
                new Vector2(0f, 112f), new Vector2(224f, 56f));
            AddSolidImage(
                "Result Divider", normalResultRoot.transform,
                new Color(0.27f, 0.60f, 0.60f, 0.34f),
                new Vector2(0f, 78f), new Vector2(224f, 1f));

            var resultAbilityFills = new Image[LovePlusPlayerAbilityState.AbilityCount];
            var resultAbilityValues = new Text[LovePlusPlayerAbilityState.AbilityCount];
            var abilityNames = new[] { "运动", "知识", "感性", "魅力" };
            var abilityColors = new[]
            {
                new Color(0.91f, 0.35f, 0.32f),
                new Color(0.16f, 0.64f, 0.68f),
                new Color(0.82f, 0.64f, 0.18f),
                new Color(0.57f, 0.42f, 0.72f)
            };
            for (var index = 0; index < LovePlusPlayerAbilityState.AbilityCount; index++)
            {
                CreateNormalResultAbilityMeter(
                    index,
                    abilityNames[index],
                    abilityColors[index],
                    new Vector2(-42f, 55f - index * 24f),
                    resultAbilityFills,
                    resultAbilityValues);
            }

            var sdObject = CreateRectObject("SD Character", normalResultRoot.transform);
            SetRect(
                (RectTransform)sdObject.transform,
                new Vector2(88f, 0f), new Vector2(104f, 118f));
            var sdImage = sdObject.AddComponent<RawImage>();
            sdImage.color = Color.clear;
            sdImage.raycastTarget = false;

            var evaluationObject = CreateRectObject(
                "Evaluation", normalResultRoot.transform);
            SetRect(
                (RectTransform)evaluationObject.transform,
                new Vector2(88f, 65f), new Vector2(58f, 58f));
            var evaluationImage = evaluationObject.AddComponent<Image>();
            evaluationImage.preserveAspect = true;
            evaluationImage.raycastTarget = false;
            var evaluationFallback = AddText(
                "Evaluation Fallback", normalResultRoot.transform, string.Empty, 28,
                new Color(0.20f, 0.60f, 0.61f),
                new Vector2(88f, 65f), new Vector2(58f, 58f),
                TextAnchor.MiddleCenter);

            var resultPoints = AddText(
                "Points", normalResultRoot.transform, string.Empty, 8,
                new Color(0.28f, 0.47f, 0.49f),
                new Vector2(-39f, -58f), new Vector2(136f, 18f),
                TextAnchor.MiddleLeft);
            normalResultPresenter =
                normalResultRoot.AddComponent<LovePlusNormalActionResultPresenter>();
            normalResultPresenter.Initialize(
                normalResultRoot,
                evaluationImage,
                evaluationFallback,
                resultAbilityFills,
                resultAbilityValues,
                resultPoints,
                sdImage,
                ContinueAfterNormalActionResult);
            normalResultPresenter.LoadingScreen = startupSequence;
            normalResultPresenter.PreparationFailed += HandleScheduleResultPreparationFailure;
            normalResultRoot.SetActive(false);
        }

        private void CreateNormalResultAbilityMeter(
            int abilityIndex,
            string label,
            Color color,
            Vector2 position,
            Image[] fills,
            Text[] values)
        {
            var root = CreateRectObject(
                $"Result Ability {abilityIndex}",
                normalResultRoot.transform);
            SetRect((RectTransform)root.transform, position, new Vector2(132f, 20f));
            AddText(
                "Label", root.transform, label, 7, Ink,
                new Vector2(-52f, 0f), new Vector2(28f, 16f),
                TextAnchor.MiddleLeft);
            var track = CreateRectObject("Track", root.transform);
            SetRect(
                (RectTransform)track.transform,
                new Vector2(-2f, 0f), new Vector2(72f, 8f));
            var trackImage = track.AddComponent<Image>();
            trackImage.color = new Color(0.18f, 0.28f, 0.29f, 0.16f);
            trackImage.raycastTarget = false;
            fills[abilityIndex] = CreateAbilityFill(
                "Current",
                track.transform,
                new Color(color.r, color.g, color.b, 0.94f));
            values[abilityIndex] = AddText(
                "Value", root.transform, string.Empty, 6,
                new Color(0.24f, 0.42f, 0.43f),
                new Vector2(48f, 0f), new Vector2(48f, 16f),
                TextAnchor.MiddleRight);
        }

        private void EnsureDeferredDebugScreenRoots()
        {
            if (sceneSelectRoot == null)
            {
                sceneSelectRoot = CreateSolidPanel("Playable Scene Select", safeAreaRoot, Paper);
                sceneSelectRoot.SetActive(false);
            }
            if (scriptBankSelectRoot == null)
            {
                scriptBankSelectRoot = CreateSolidPanel("Script Bank Select", safeAreaRoot, Color.clear);
                scriptBankSelectRoot.SetActive(false);
            }
            if (scriptBankDetailRoot == null)
            {
                scriptBankDetailRoot = CreateSolidPanel("Script Bank Detail", safeAreaRoot, Color.clear);
                scriptBankDetailRoot.SetActive(false);
            }
        }

        private void CreateSceneSelectScreen()
        {
            if (sceneSelectScreenBuilt && sceneSelectRoot != null)
                return;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateSceneSelectScreen").Auto();
            if (sceneSelectRoot == null)
                sceneSelectRoot = CreateSolidPanel("Playable Scene Select", safeAreaRoot, Paper);
            sceneSelectScreenBuilt = true;
            AddImage(
                "Top Pattern", sceneSelectRoot.transform,
                "LovePlusDemo/UI/Daily/common_BG_top_RGBA4",
                new Vector2(0f, 150f), new Vector2(240f, 20f));
            AddImage(
                "Scene Select Frame", sceneSelectRoot.transform,
                "LovePlusDemo/UI/Daily/main_flame_RGBA4",
                new Vector2(0f, 110f), new Vector2(224f, 60f));
            AddText(
                "Scene Select Title", sceneSelectRoot.transform, "场景选择",
                16, new Color(0.18f, 0.55f, 0.53f),
                new Vector2(0f, 110f), new Vector2(180f, 30f),
                TextAnchor.MiddleCenter);
            AddText(
                "Scene Select Hint", sceneSelectRoot.transform,
                "按游戏日历进入季节分支 · 三位女主均可回看",
                9, Ink, new Vector2(0f, 76f), new Vector2(220f, 20f),
                TextAnchor.MiddleCenter);

            for (var index = 0; index < storyFlow.SceneSelectScenes.Count; index++)
            {
                var scene = storyFlow.SceneSelectScenes[index];
                CreateCompactTextButton(
                    sceneSelectRoot.transform,
                    scene.ShortTitle,
                    new Vector2(0f, 48f - index * 27f),
                    () => StartSceneReplay(scene.Key));
            }
            AddText(
                "Scene Evidence Boundary", sceneSelectRoot.transform,
                "回看使用隔离状态，不改变主线存档。",
                8, new Color(0.27f, 0.48f, 0.49f),
                new Vector2(0f, -88f), new Vector2(210f, 18f),
                TextAnchor.MiddleCenter);
            CreateCompactTextButton(
                sceneSelectRoot.transform, "全部 SBIN2",
                new Vector2(0f, -114f), ShowScriptBankSelect);
            CreateCompactTextButton(
                sceneSelectRoot.transform, "返回标题",
                new Vector2(0f, -142f), ShowTitle);
            sceneSelectRoot.SetActive(false);
        }

        private void CreateScriptBankSelectScreen()
        {
            if (scriptBankSelectScreenBuilt && scriptBankSelectRoot != null)
                return;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateScriptBankSelectScreen").Auto();
            if (scriptBankSelectRoot == null)
                scriptBankSelectRoot = CreateSolidPanel("Script Bank Select", safeAreaRoot, Color.clear);
            scriptBankSelectScreenBuilt = true;

            EnsureScriptBankTitleBar(
                ref scriptBankSelectTitleBar,
                ref scriptBankSelectFallbackTitleBar,
                scriptBankSelectRoot.transform,
                "Script Bank Title Bar",
                "脚本播放");

            scriptBankSelectWindow = LovePlusWindowFrame.Create(
                scriptBankSelectRoot.transform,
                "Script Bank Window",
                LovePlusWindowStyle.TelephonePlus,
                Vector2.zero,
                new Vector2(228f, 360f));

            scriptBankStatusText = AddText(
                "Script Bank Status", scriptBankSelectRoot.transform,
                string.Empty, 7, new Color32(52, 114, 116, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleRight);
            scriptBankStatusText.alignByGeometry = true;
            scriptBankStatusText.verticalOverflow = VerticalWrapMode.Overflow;
            scriptBankStatusControl = (RectTransform)scriptBankStatusText.transform;

            scriptBankSearchInput = CreateScriptBankInput(
                scriptBankSelectRoot.transform,
                "Script Bank Search",
                "如 a122 / 101 21 3 / 001 16",
                48,
                InputField.ContentType.Standard,
                centered: false,
                onClear: () =>
                {
                    scriptBankSearchInput.text = string.Empty;
                    OnScriptBankSearchChanged(string.Empty);
                },
                out scriptBankSearchClearButton);
            scriptBankSearchControl = (RectTransform)scriptBankSearchInput.transform;
            scriptBankSearchInput.onValueChanged.AddListener(OnScriptBankSearchChanged);

            var filters = new[]
            {
                new KeyValuePair<char, string>('\0', "全部"),
                new KeyValuePair<char, string>('a', "a"),
                new KeyValuePair<char, string>('k', "k"),
                new KeyValuePair<char, string>('t', "t"),
                new KeyValuePair<char, string>('p', "p")
            };
            scriptBankFilterControls.Clear();
            scriptBankFilterButtons.Clear();
            scriptBankFilterValues.Clear();
            foreach (var filter in filters)
            {
                var filterValue = filter.Key;
                var button = CreateScriptBankFilterButton(
                    scriptBankSelectRoot.transform,
                    filter.Value,
                    () => SetScriptBankPrefixFilter(filterValue));
                scriptBankFilterControls.Add((RectTransform)button.transform);
                scriptBankFilterButtons.Add(button);
                scriptBankFilterValues.Add(filterValue);
            }

            scriptBankSelectDivider = CreateScriptBankDivider(
                scriptBankSelectRoot.transform,
                "Script Bank Divider");

            scriptBankRowRoots.Clear();
            scriptBankRowButtons.Clear();
            scriptBankRowLabels.Clear();
            scriptBankRowMetaLabels.Clear();
            for (var index = 0; index < ScriptBankMaxRows; index++)
            {
                CreateScriptBankRowButton(scriptBankSelectRoot.transform);
            }

            scriptBankEmptyText = AddText(
                "Script Bank Empty", scriptBankSelectRoot.transform,
                "没有匹配的 sbin2 文件",
                9, new Color32(82, 118, 120, 255),
                Vector2.zero, new Vector2(204f, 24f),
                TextAnchor.MiddleCenter);

            scriptBankPreviousPageButton = CreateScriptBankFlatButton(
                scriptBankSelectRoot.transform,
                "Script Bank Previous Page",
                "‹ 上页",
                8,
                () => ChangeScriptBankPage(-1));
            scriptBankPreviousPageControl =
                (RectTransform)scriptBankPreviousPageButton.transform;
            scriptBankPageText = AddText(
                "Script Bank Page", scriptBankSelectRoot.transform,
                string.Empty, 8, new Color32(42, 62, 64, 255),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleCenter);
            scriptBankPageText.alignByGeometry = true;
            scriptBankPageText.verticalOverflow = VerticalWrapMode.Overflow;
            scriptBankPageControl = (RectTransform)scriptBankPageText.transform;
            scriptBankNextPageButton = CreateScriptBankFlatButton(
                scriptBankSelectRoot.transform,
                "Script Bank Next Page",
                "下页 ›",
                8,
                () => ChangeScriptBankPage(1));
            scriptBankNextPageControl =
                (RectTransform)scriptBankNextPageButton.transform;

            scriptBankPaginationDivider = CreateScriptBankDivider(
                scriptBankSelectRoot.transform,
                "Script Bank Pagination Divider");

            var jumpLabel = AddText(
                "Script Bank Jump Label", scriptBankSelectRoot.transform,
                "跳至", 7, new Color32(72, 102, 104, 255), Vector2.zero, Vector2.zero,
                TextAnchor.MiddleRight);
            jumpLabel.alignByGeometry = true;
            jumpLabel.verticalOverflow = VerticalWrapMode.Overflow;
            scriptBankJumpLabelControl = (RectTransform)jumpLabel.transform;
            scriptBankPageJumpInput = CreateScriptBankInput(
                scriptBankSelectRoot.transform,
                "Script Bank Page Jump",
                "页",
                4,
                InputField.ContentType.IntegerNumber,
                centered: true,
                onClear: null,
                out _);
            scriptBankJumpInputControl = (RectTransform)scriptBankPageJumpInput.transform;
            scriptBankPageJumpInput.onEndEdit.AddListener(_ => JumpToScriptBankPage());
            var jumpButton = CreateScriptBankFlatButton(
                scriptBankSelectRoot.transform,
                "Script Bank Jump",
                "跳转",
                8,
                JumpToScriptBankPage);
            scriptBankJumpButtonControl = (RectTransform)jumpButton.transform;

            var backButton = LovePlusTexturedButton.CreateArced(
                scriptBankSelectRoot.transform,
                uiFont,
                "Script Bank Back",
                "返回",
                Vector2.zero,
                arcOnRight: true,
                onClick: BackFromScriptBankSelect);
            scriptBankBackControl = (RectTransform)backButton.transform;
            scriptBankBackControl.anchorMin = Vector2.zero;
            scriptBankBackControl.anchorMax = Vector2.zero;
            scriptBankBackControl.pivot = Vector2.zero;
            scriptBankBackControl.anchoredPosition = Vector2.zero;

            RefreshScriptBankList();
            scriptBankSelectRoot.SetActive(false);
        }

        private void CreateScriptBankDetailScreen()
        {
            if (scriptBankDetailScreenBuilt && scriptBankDetailRoot != null)
                return;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateScriptBankDetailScreen").Auto();
            if (scriptBankDetailRoot == null)
                scriptBankDetailRoot = CreateSolidPanel("Script Bank Detail", safeAreaRoot, Color.clear);
            scriptBankDetailScreenBuilt = true;

            EnsureScriptBankTitleBar(
                ref scriptBankDetailTitleBar,
                ref scriptBankDetailFallbackTitleBar,
                scriptBankDetailRoot.transform,
                "Script Bank Detail Title Bar",
                "Object 列表");

            scriptBankDetailWindow = LovePlusWindowFrame.Create(
                scriptBankDetailRoot.transform,
                "Script Bank Detail Window",
                LovePlusWindowStyle.TelephonePlus,
                Vector2.zero,
                new Vector2(228f, 360f));

            scriptBankDetailText = AddText(
                "Script Bank Filename", scriptBankDetailRoot.transform,
                string.Empty, 9, new Color32(34, 34, 34, 255),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleLeft);
            scriptBankDetailText.alignByGeometry = true;
            scriptBankDetailText.horizontalOverflow = HorizontalWrapMode.Overflow;
            scriptBankDetailText.verticalOverflow = VerticalWrapMode.Overflow;
            scriptBankDetailFileControl = (RectTransform)scriptBankDetailText.transform;

            scriptBankObjectCountText = AddText(
                "Script Bank Object Count", scriptBankDetailRoot.transform,
                string.Empty, 7, new Color32(52, 114, 116, 255),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleRight);
            scriptBankObjectCountText.alignByGeometry = true;
            scriptBankObjectCountText.verticalOverflow = VerticalWrapMode.Overflow;
            scriptBankDetailCountControl = (RectTransform)scriptBankObjectCountText.transform;

            scriptBankObjectSearchInput = CreateScriptBankInput(
                scriptBankDetailRoot.transform,
                "Script Bank Object Search",
                "输入 Object 编号，例如 105",
                6,
                InputField.ContentType.IntegerNumber,
                centered: false,
                onClear: () =>
                {
                    scriptBankObjectSearchInput.text = string.Empty;
                    OnScriptBankObjectSearchChanged(string.Empty);
                },
                out scriptBankObjectSearchClearButton);
            scriptBankDetailSearchControl = (RectTransform)scriptBankObjectSearchInput.transform;
            scriptBankObjectSearchInput.onValueChanged.AddListener(OnScriptBankObjectSearchChanged);

            scriptBankObjectJumpButton = CreateScriptBankFlatButton(
                scriptBankDetailRoot.transform,
                "Script Bank Object Jump",
                "直达",
                9,
                JumpToScriptBankObject);
            scriptBankObjectJumpButton.interactable = false;
            scriptBankDetailJumpControl = (RectTransform)scriptBankObjectJumpButton.transform;

            scriptBankDetailDivider = CreateScriptBankDivider(
                scriptBankDetailRoot.transform,
                "Script Bank Detail Divider");

            var viewport = CreateRectObject(
                "Script Bank Object Viewport",
                scriptBankDetailRoot.transform);
            scriptBankObjectViewport = (RectTransform)viewport.transform;
            var viewportImage = viewport.AddComponent<Image>();
            viewportImage.color = new Color(1f, 1f, 1f, 0.001f);
            viewport.AddComponent<RectMask2D>();
            scriptBankObjectScroll = viewport.AddComponent<ScrollRect>();
            scriptBankObjectScroll.viewport = scriptBankObjectViewport;
            scriptBankObjectScroll.horizontal = false;
            scriptBankObjectScroll.vertical = true;
            scriptBankObjectScroll.movementType = ScrollRect.MovementType.Clamped;
            scriptBankObjectScroll.scrollSensitivity = 26f;

            var content = CreateRectObject(
                "Script Bank Object Content",
                viewport.transform);
            scriptBankObjectContent = (RectTransform)content.transform;
            scriptBankObjectContent.anchorMin = new Vector2(0f, 1f);
            scriptBankObjectContent.anchorMax = new Vector2(1f, 1f);
            scriptBankObjectContent.pivot = new Vector2(0.5f, 1f);
            scriptBankObjectContent.anchoredPosition = Vector2.zero;
            scriptBankObjectContent.sizeDelta = Vector2.zero;
            var contentFitter = content.AddComponent<ContentSizeFitter>();
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var contentLayout = content.AddComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(2, 4, 2, 4);
            contentLayout.spacing = 3f;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;
            scriptBankObjectScroll.content = scriptBankObjectContent;

            var scrollbarRoot = CreateRectObject(
                "Script Bank Object Scrollbar",
                scriptBankDetailRoot.transform);
            scriptBankObjectScrollbar = (RectTransform)scrollbarRoot.transform;
            var scrollbarTrack = scrollbarRoot.AddComponent<LovePlusRoundedRectGraphic>();
            scrollbarTrack.Configure(2f);
            scrollbarTrack.color = new Color32(170, 186, 186, 72);
            var scrollbar = scrollbarRoot.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            var slidingArea = CreateRectObject("Sliding Area", scrollbarRoot.transform);
            Stretch((RectTransform)slidingArea.transform);
            var handle = CreateRectObject("Handle", slidingArea.transform);
            var handleRect = (RectTransform)handle.transform;
            Stretch(handleRect);
            var handleGraphic = handle.AddComponent<LovePlusRoundedRectGraphic>();
            handleGraphic.Configure(2f);
            handleGraphic.color = new Color32(84, 174, 172, 224);
            scrollbar.targetGraphic = handleGraphic;
            scrollbar.handleRect = handleRect;
            scriptBankObjectScroll.verticalScrollbar = scrollbar;
            scriptBankObjectScroll.verticalScrollbarVisibility =
                ScrollRect.ScrollbarVisibility.AutoHide;

            scriptBankObjectEmptyText = AddText(
                "Script Bank Object Empty",
                scriptBankDetailRoot.transform,
                "未找到匹配的 Object",
                9,
                new Color32(82, 118, 120, 255),
                Vector2.zero,
                new Vector2(196f, 24f),
                TextAnchor.MiddleCenter);
            scriptBankObjectEmptyText.gameObject.SetActive(false);

            var backButton = LovePlusTexturedButton.CreateArced(
                scriptBankDetailRoot.transform,
                uiFont,
                "Script Bank Detail Back",
                "返回",
                Vector2.zero,
                arcOnRight: true,
                onClick: ShowScriptBankSelect);
            scriptBankDetailBackControl = (RectTransform)backButton.transform;
            scriptBankDetailBackControl.anchorMin = Vector2.zero;
            scriptBankDetailBackControl.anchorMax = Vector2.zero;
            scriptBankDetailBackControl.pivot = Vector2.zero;
            scriptBankDetailBackControl.anchoredPosition = Vector2.zero;

            scriptBankDetailRoot.SetActive(false);
        }

        private Transform CreateOriginalTopBar(
            Transform parent,
            ScenarioHudWidgets widgets,
            string caption,
            out Text captionText,
            out Text modeText)
        {
            var topBar = CreateRectObject("Original Top Bar", parent);
            widgets.TopBarRoot = topBar;
            topBar.SetActive(!LplusOwnsChrome);
            SetTopStretch((RectTransform)topBar.transform, ScenarioTopBarHeight);
            AddSolidImage(
                "Top Opaque Backing",
                topBar.transform,
                Paper,
                Vector2.zero,
                new Vector2(ScenarioReferenceWidth, ScenarioTopBarHeight));
            AddSolidImage(
                "Top Date Grid Backing",
                topBar.transform,
                new Color(0.78f, 0.94f, 0.93f),
                new Vector2(0f, ScenarioTopBarHeight * 0.5f - ScenarioTopDateRowHeight * 0.5f),
                new Vector2(ScenarioReferenceWidth, ScenarioTopDateRowHeight));

            var topFlame = AddImage(
                "Top Flame",
                topBar.transform,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_topflame",
                Vector2.zero,
                new Vector2(240f, ScenarioTopBarHeight));
            topFlame.preserveAspect = false;

            var topLowerAnimationClip = CreateRectObject(
                "Top Lower Animation Clip",
                topBar.transform);
            SetRect(
                (RectTransform)topLowerAnimationClip.transform,
                new Vector2(0f, -10f),
                new Vector2(240f, ScenarioTopBarHeight - ScenarioTopDateRowHeight));
            topLowerAnimationClip.AddComponent<RectMask2D>();

            var topPlus = AddImage(
                "Top Plus Animation",
                topLowerAnimationClip.transform,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_plus00",
                Vector2.zero,
                new Vector2(240f, 40f));
            topPlus.preserveAspect = false;
            topPlus.gameObject.AddComponent<LovePlusSpriteFrameAnimation>().Initialize(
                topPlus,
                new[]
                {
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_plus00",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_plus01",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_plus02",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_plus03"
                },
                1.25f);

            var seasonBadge = CreateRectObject("Season Badge", topBar.transform);
            SetRect((RectTransform)seasonBadge.transform,
                new Vector2(-101f, 1f), new Vector2(60f, 60f));
            widgets.SeasonBadge = seasonBadge.AddComponent<LovePlusHudBadgeGraphic>();
            widgets.SeasonBadge.InitializeSeason(uiFont);
            BindClockSeasonBadge(widgets.SeasonBadge);

            captionText = AddText(
                "Scene Caption",
                topBar.transform,
                caption,
                12,
                new Color(0.22f, 0.30f, 0.32f, 0.9f),
                new Vector2(-1f, -10f),
                new Vector2(104f, 24f),
                TextAnchor.MiddleCenter);
            captionText.horizontalOverflow = HorizontalWrapMode.Wrap;
            captionText.verticalOverflow = VerticalWrapMode.Truncate;

            var friendBadge = CreateRectObject("Mode Friend Icon", topBar.transform);
            SetRect((RectTransform)friendBadge.transform,
                new Vector2(101f, 1f), new Vector2(30f, 37f));
            widgets.ModeBadge = friendBadge.AddComponent<LovePlusHudBadgeGraphic>();
            widgets.ModeBadge.InitializeFriend(uiFont);
            if (widgets == loverHomeHud)
            {
                widgets.ModeBadge.raycastTarget = true;
                var button = friendBadge.AddComponent<Button>();
                button.targetGraphic = widgets.ModeBadge;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(ShowDebugLoverStatus);
                button.interactable = IsDebugModeEnabled;
            }
            else BindFriendProgressBadge(widgets.ModeBadge);
            widgets.RealDateText = AddText("Scenario Date", topBar.transform, "", 10, Ink,
                new Vector2(43f, ScenarioTopBarHeight * 0.5f - 8f), new Vector2(103f, 16f), TextAnchor.MiddleCenter);
            widgets.RealDateText.gameObject.SetActive(false);
            widgets.RealTimeText = AddText("Scenario Time", topBar.transform, "", 10, Ink,
                new Vector2(49f, ScenarioTopBarHeight * 0.5f - 8f), new Vector2(64f, 16f), TextAnchor.MiddleRight);
            widgets.RealTimeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            widgets.RealTimeText.gameObject.SetActive(false);
            // The badge already includes FRIEND; no second label underneath it.
            modeText = null;
            return topBar.transform;
        }

        private void CreateOriginalStatusBar(Transform parent, ScenarioHudWidgets widgets)
        {
            var statusBar = CreateOriginalStatusSurface(parent, "Original Status Bar");
            widgets.StatusBarRoot = statusBar;
            statusBar.SetActive(!LplusOwnsChrome);
            CreateOriginalStatusIndicators(statusBar.transform, widgets);
        }

        private GameObject CreateOriginalStatusSurface(Transform parent, string name)
        {
            var statusBar = CreateRectObject(name, parent);
            SetBottomStretch((RectTransform)statusBar.transform, ScenarioStatusBarHeight);
            AddSolidImage(
                "Status Opaque Backing",
                statusBar.transform,
                StatusPaperOverlay,
                Vector2.zero,
                new Vector2(ScenarioReferenceWidth, ScenarioStatusBarHeight));

            var statusFlame = AddImage(
                "Status Flame",
                statusBar.transform,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_underflame",
                Vector2.zero,
                new Vector2(240f, 32f));
            statusFlame.preserveAspect = false;
            statusFlame.color = StatusTextureOverlay;

            var statusPlus = AddImage(
                "Status Plus Animation",
                statusBar.transform,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus00",
                new Vector2(0f, 0f),
                new Vector2(200f, 16f));
            statusPlus.preserveAspect = false;
            statusPlus.color = StatusTextureOverlay;
            statusPlus.gameObject.AddComponent<LovePlusSpriteFrameAnimation>().Initialize(
                statusPlus,
                new[]
                {
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus00",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus01",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus02",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus03",
                    "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_anime_under_plus04"
                },
                1.5f);

            return statusBar;
        }

        private void CreateOriginalStatusIndicators(Transform parent, ScenarioHudWidgets widgets)
        {
            widgets.TypePlateImage = AddImage(
                "Type Plate",
                parent,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_icon_type",
                new Vector2(ScenarioStatusTypeX, 0f),
                new Vector2(62f, 32f));
            widgets.TypePlateImage.preserveAspect = false;
            widgets.TypeIconImage = AddImage(
                "Type Icon",
                parent,
                LovePlusStoryFooterArt.Root + "main_left_icon_manaka_feel00",
                new Vector2(-61.756756f, -0.421053f),
                new Vector2(21f, 25f));
            widgets.TypeIconImage.sprite = LovePlusStoryFooterArt.LoadSprite("main_left_icon_manaka_feel00");
            widgets.TypeIconImage.gameObject.AddComponent<LovePlusPulse>();

            widgets.FeelingPlateImage = AddImage(
                "Feeling Plate",
                parent,
                "LovePlusDemo/UI/ScenarioHud/ClockInfo/main_left_icon_feeling",
                new Vector2(ScenarioStatusFeelingX, 0f),
                new Vector2(82.5f, 32f));
            widgets.FeelingPlateImage.preserveAspect = false;
            widgets.FeelingIconImage = AddImage(
                "Feeling Icon",
                parent,
                LovePlusStoryFooterArt.Root + "main_left_icon_type02",
                new Vector2(32.413265f, -0.421053f),
                new Vector2(21f, 21f));
            widgets.FeelingIconImage.sprite = LovePlusStoryFooterArt.LoadSprite("main_left_icon_type02");
            widgets.FeelingIconImage.gameObject.AddComponent<LovePlusPulse>();
            widgets.SpotIconImage = AddImage(
                "Spot Icon",
                parent,
                LovePlusStoryFooterArt.Root + "main_left_icon_spot",
                new Vector2(ScenarioStatusSpotX, 0f),
                new Vector2(30f, 24f));
            widgets.SpotIconImage.sprite = LovePlusStoryFooterArt.LoadSprite("main_left_icon_spot");
            widgets.SpotIconImage.preserveAspect = true;
            widgets.SpotIconImage.raycastTarget = false;
            widgets.SpotIconImage.gameObject.SetActive(false);
            CenterScenarioStatusIndicators(widgets);
        }

        private void CreateDialogueScreen()
        {
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateDialogueScreen").Auto();
            dialogueRoot = CreateRectObject("Dialogue UI", canvas.transform);
            if (!synchronousLoading) dialogueRoot.SetActive(false);
            Stretch((RectTransform)dialogueRoot.transform);

            dialogueHud = new ScenarioHudWidgets();
            scenarioHudInstances.Add(dialogueHud);
            var topBar = CreateOriginalTopBar(
                dialogueRoot.transform,
                dialogueHud,
                ResolveLpmStatusText(
                    LovePlusLpmStatusTextCatalog.SchoolStudyItem),
                out scenarioCaptionText,
                out scenarioModeText);
            CreateOriginalStatusBar(dialogueRoot.transform, dialogueHud);
            var dialogueStatusBar = dialogueHud.StatusBarRoot;
            scenarioTopBarGroup = topBar.gameObject.AddComponent<CanvasGroup>();
            legacyKissHudStatus = dialogueStatusBar.AddComponent<CanvasGroup>();

            var box = CreateRectObject("Original Dialogue Window", dialogueRoot.transform);
            var boxRect = (RectTransform)box.transform;
            SetBottomAnchoredRect(
                boxRect,
                new Vector2(ScenarioReferenceWidth, ScenarioDialogueWindowHeight),
                ScenarioStatusBarHeight + ScenarioDialogueBottomPadding);

            var frameCenter = AddImage(
                "Dialogue Frame Center",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_01",
                new Vector2(0f, DialogueBodyCenterY),
                new Vector2(DialogueBodyCenterWidth, DialogueBodyHeight));
            frameCenter.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_01",
                DialogueBodyCenterSourceWidth,
                DialogueBodySourceHeight);
            frameCenter.preserveAspect = false;

            var bodyCapCenterX =
                DialogueBodyCenterWidth * 0.5f + DialogueBodyCapWidth * 0.5f;
            var frameLeft = AddImage(
                "Dialogue Frame Left Arc",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_00",
                new Vector2(-bodyCapCenterX, DialogueBodyCenterY),
                new Vector2(DialogueBodyCapWidth, DialogueBodyHeight));
            frameLeft.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_00",
                DialogueBodyCapSourceWidth,
                DialogueBodySourceHeight);
            frameLeft.preserveAspect = false;

            var frameRight = AddImage(
                "Dialogue Frame Right Arc",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_00",
                new Vector2(bodyCapCenterX, DialogueBodyCenterY),
                new Vector2(DialogueBodyCapWidth, DialogueBodyHeight));
            frameRight.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base_00",
                DialogueBodyCapSourceWidth,
                DialogueBodySourceHeight);
            frameRight.preserveAspect = false;
            frameRight.rectTransform.localScale = new Vector3(-1f, 1f, 1f);

            var namePlateLeftX =
                -ScenarioReferenceWidth * 0.5f + DialogueNameLeftSeamOffset +
                DialogueNameEdgeWidth * 0.5f;
            var namePlateLeft = AddImage(
                "Speaker Name Plate Left",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02",
                new Vector2(
                    namePlateLeftX,
                    DialogueNameCenterY - DialogueNameSeamBleed * 0.5f),
                new Vector2(
                    DialogueNameEdgeWidth,
                    DialogueNameHeight + DialogueNameSeamBleed));
            namePlateLeft.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02",
                DialogueNameSourceSize,
                DialogueNameSourceSize);
            namePlateLeft.preserveAspect = false;
            var namePlateCenterX = -ScenarioReferenceWidth * 0.5f +
                DialogueNameLeftSeamOffset +
                DialogueNameEdgeWidth + DialogueNameCenterWidth * 0.5f;
            var namePlateCenter = AddImage(
                "Speaker Name Plate Center",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                new Vector2(
                    namePlateCenterX,
                    DialogueNameCenterY - DialogueNameSeamBleed * 0.5f),
                new Vector2(
                    DialogueNameCenterWidth,
                    DialogueNameHeight + DialogueNameSeamBleed));
            namePlateCenter.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                DialogueNameSourceSize,
                DialogueNameSourceSize);
            namePlateCenter.preserveAspect = false;
            var namePlateRightX = -ScenarioReferenceWidth * 0.5f +
                DialogueNamePlateWidth - DialogueNameEdgeWidth * 0.5f;
            var namePlateRight = AddImage(
                "Speaker Name Plate Right",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_02",
                new Vector2(namePlateRightX, DialogueNameCenterY),
                new Vector2(DialogueNameEdgeWidth, DialogueNameHeight));
            namePlateRight.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_02",
                DialogueNameSourceSize,
                DialogueNameSourceSize);
            namePlateRight.preserveAspect = false;

            var namePlateChevron = AddImage(
                "Name Plate Chevron",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show",
                new Vector2(DialogueNameChevronX, DialogueNameChevronY),
                new Vector2(16f, 16f));
            var namePlateChevronButton = AddTransparentButton(
                "Name Plate Chevron Button",
                box.transform,
                new Vector2(DialogueNameChevronX, DialogueNameChevronY),
                new Vector2(DialogueNameChevronTouchWidth, 20f));
            var namePlateChevronVisual = namePlateChevronButton.gameObject
                .AddComponent<LovePlusPressedSpriteVisual>();
            namePlateChevronVisual.Initialize(
                namePlateChevron,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show",
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show_on");

            var speaker = AddText(
                "Speaker",
                box.transform,
                string.Empty,
                13,
                new Color(0.08f, 0.12f, 0.13f, 0.98f),
                new Vector2(DialogueSpeakerCenterX, DialogueSpeakerCenterY),
                new Vector2(DialogueSpeakerWidth, 22f),
                TextAnchor.MiddleCenter);
            speaker.horizontalOverflow = HorizontalWrapMode.Overflow;
            speaker.verticalOverflow = VerticalWrapMode.Overflow;
            speaker.raycastTarget = false;
            speaker.maskable = false;

            var autoImage = AddImage(
                "Auto Mode",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_autoplay_off",
                new Vector2(107f, DialogueAutoCenterY),
                new Vector2(82f, DialogueAutoHeight));
            autoImage.preserveAspect = false;
            var autoPlayIcon = AddImage(
                "Auto Mode Play Icon",
                autoImage.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_autoplay_icon",
                new Vector2(-27f, -1f),
                new Vector2(16f, 16f));
            autoPlayIcon.preserveAspect = true;
            autoPlayIcon.raycastTarget = false;
            autoPlayIcon.gameObject.AddComponent<LovePlusAutoPlayIconAnimator>();
            autoPlayIcon.gameObject.SetActive(false);
            var autoButton = AddTransparentButton(
                "Auto Mode Button",
                box.transform,
                new Vector2(107f, 38f),
                new Vector2(56f, 18f));
            var autoButtonVisual = autoButton.gameObject
                .AddComponent<LovePlusAutoModeButtonVisual>();
            autoButtonVisual.Initialize(autoImage);

            var lineViewport = CreateRectObject(
                "Dialogue Line Viewport",
                box.transform);
            SetRect(
                (RectTransform)lineViewport.transform,
                new Vector2(DialogueLineCenterX, DialogueLineCenterY),
                new Vector2(DialogueLineWidth, DialogueLineViewportHeight));
            lineViewport.AddComponent<RectMask2D>();
            var line = AddText(
                "Line",
                lineViewport.transform,
                string.Empty,
                11,
                new Color(1f, 1f, 1f, 0.92f),
                Vector2.zero,
                new Vector2(DialogueLineWidth, DialogueLineContentHeight),
                TextAnchor.UpperLeft);
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.verticalOverflow = VerticalWrapMode.Overflow;
            line.raycastTarget = false;
            var lineScroller = lineViewport.AddComponent<
                LovePlusDialogueTextScroller>();
            lineScroller.Initialize(line, DialogueLineTopPadding);

            var next = AddImage(
                "Next",
                box.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_next_off",
                new Vector2(0f, -33f),
                new Vector2(10f, 10f));
            next.gameObject.AddComponent<LovePlusNextIndicatorAnimator>();

            var advance = AddTransparentButton(
                "Advance Dialogue",
                box.transform,
                Vector2.zero,
                new Vector2(ScenarioReferenceWidth, ScenarioDialogueWindowHeight));
            speaker.transform.SetAsLastSibling();
            line.transform.SetAsLastSibling();
            next.transform.SetAsLastSibling();
            namePlateChevronButton.transform.SetAsLastSibling();
            autoPlayIcon.transform.SetAsLastSibling();
            autoButton.transform.SetAsLastSibling();

            // The collapsed TalkWindow keeps a full-width white/cyan frame line
            // behind the small arrow tab and reuses the normal show arrow
            // upside-down to restore the window.
            var collapsedBar = CreateRectObject(
                "Collapsed Dialogue Bar", dialogueRoot.transform);
            SetBottomAnchoredRect(
                (RectTransform)collapsedBar.transform,
                new Vector2(ScenarioReferenceWidth, DialogueCollapsedBarHeight),
                0f);
            var collapsedTransitionWidth = DialogueNameEdgeWidth;
            var collapsedCenterWidth =
                DialogueCollapsedTabWidth - collapsedTransitionWidth;
            var collapsedCenter = AddImage(
                "Collapsed Dialogue Tab Center",
                collapsedBar.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                new Vector2(
                    -ScenarioReferenceWidth * 0.5f + collapsedCenterWidth * 0.5f,
                    DialogueCollapsedTabY),
                new Vector2(collapsedCenterWidth, DialogueCollapsedBarHeight));
            collapsedCenter.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                DialogueNameSourceSize,
                DialogueNameSourceSize);
            collapsedCenter.preserveAspect = false;
            var collapsedTransition = AddImage(
                "Collapsed Dialogue Tab Transition",
                collapsedBar.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_02",
                new Vector2(
                    -ScenarioReferenceWidth * 0.5f + collapsedCenterWidth +
                    collapsedTransitionWidth * 0.5f,
                    DialogueCollapsedTabY),
                new Vector2(
                    collapsedTransitionWidth,
                    DialogueCollapsedBarHeight));
            collapsedTransition.sprite = LoadTopLeftSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_02",
                DialogueNameSourceSize,
                DialogueNameSourceSize);
            collapsedTransition.preserveAspect = false;
            var collapsedLineLeft = -ScenarioReferenceWidth * 0.5f;
            var collapsedLineWidth = ScenarioReferenceWidth;
            var collapsedLine = AddImage(
                "Collapsed Dialogue Frame Line",
                collapsedBar.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                new Vector2(
                    collapsedLineLeft + collapsedLineWidth * 0.5f,
                    -(DialogueCollapsedBarHeight - DialogueCollapsedLineHeight) * 0.5f),
                new Vector2(collapsedLineWidth, DialogueCollapsedLineHeight));
            collapsedLine.sprite = LoadCroppedSprite(
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_base02_01",
                0,
                0,
                DialogueNameSourceSize,
                Mathf.RoundToInt(DialogueCollapsedLineHeight));
            collapsedLine.preserveAspect = false;
            collapsedLine.transform.SetAsFirstSibling();

            var collapsedArrowX =
                -ScenarioReferenceWidth * 0.5f +
                collapsedCenterWidth * 0.5f;
            var collapsedArrow = AddImage(
                "Collapsed Dialogue Arrow",
                collapsedBar.transform,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show",
                new Vector2(collapsedArrowX, DialogueCollapsedArrowY),
                new Vector2(16f, 16f));
            collapsedArrow.rectTransform.localEulerAngles =
                new Vector3(0f, 0f, 180f);
            var collapsedArrowButton = AddTransparentButton(
                "Collapsed Dialogue Arrow Button",
                collapsedBar.transform,
                new Vector2(collapsedArrowX, DialogueCollapsedTabY),
                new Vector2(24f, DialogueCollapsedBarHeight));
            var collapsedArrowVisual = collapsedArrowButton.gameObject
                .AddComponent<LovePlusPressedSpriteVisual>();
            collapsedArrowVisual.Initialize(
                collapsedArrow,
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show",
                "LovePlusDemo/UI/ScenarioHud/TalkWindow/dat_talkwin_show_on");
            collapsedArrowButton.transform.SetAsLastSibling();
            collapsedBar.SetActive(false);

            var options = CreateRectObject("Dialogue Options", dialogueRoot.transform);
            var optionsRect = (RectTransform)options.transform;
            optionsRect.anchorMin = new Vector2(0.5f, 0.5f);
            optionsRect.anchorMax = new Vector2(0.5f, 0.5f);
            optionsRect.pivot = new Vector2(0.5f, 1f);
            optionsRect.anchoredPosition = new Vector2(0f, 84f);
            optionsRect.sizeDelta = new Vector2(220f, 160f);

            var speakerOverlay = AddText(
                "Speaker Overlay",
                box.transform,
                string.Empty,
                13,
                new Color(0.08f, 0.12f, 0.13f, 0.98f),
                new Vector2(DialogueSpeakerCenterX, 32f),
                new Vector2(DialogueSpeakerWidth, 18f),
                TextAnchor.MiddleLeft);
            speakerOverlay.horizontalOverflow = HorizontalWrapMode.Overflow;
            speakerOverlay.verticalOverflow = VerticalWrapMode.Truncate;
            speakerOverlay.raycastTarget = false;
            speakerOverlay.fontStyle = FontStyle.Bold;
            speakerOverlay.gameObject.SetActive(false);
            speakerOverlay.transform.SetAsLastSibling();

            var speakerFallbackGlyph = AddSolidImage(
                "Speaker Fallback Glyph",
                box.transform,
                Color.white,
                new Vector2(DialogueSpeakerCenterX, DialogueSpeakerCenterY),
                new Vector2(17f, 17f));
            speakerFallbackGlyph.sprite = DialogueSpeakerFallbackGlyphSprite();
            speakerFallbackGlyph.preserveAspect = true;
            speakerFallbackGlyph.raycastTarget = false;
            speakerFallbackGlyph.transform.SetAsLastSibling();

            // The name plate sits on the dialogue window's upper boundary. Keep
            // its text at the dialogue-screen layer so the window branch cannot
            // cull the glyph mesh at that boundary on Android.
            var speakerLayer = CreateRectObject(
                "Dialogue Speaker Layer", dialogueRoot.transform);
            Stretch((RectTransform)speakerLayer.transform);
            speaker.transform.SetParent(speakerLayer.transform, false);
            var speakerRect = speaker.rectTransform;
            speakerRect.anchorMin = new Vector2(0.5f, 0f);
            speakerRect.anchorMax = new Vector2(0.5f, 0f);
            speakerRect.pivot = new Vector2(0.5f, 0.5f);
            speakerRect.anchoredPosition = new Vector2(
                DialogueSpeakerCenterX,
                ScenarioStatusBarHeight + ScenarioDialogueBottomPadding +
                ScenarioDialogueWindowHeight * 0.5f + DialogueSpeakerCenterY);
            speakerRect.sizeDelta = new Vector2(DialogueSpeakerWidth, 22f);
            speaker.transform.SetAsLastSibling();

            autoButton.transform.SetAsLastSibling();
            speaker.transform.SetAsLastSibling();
            speakerFallbackGlyph.transform.SetAsLastSibling();

            var voiceHost = new GameObject("Dialogue Voice Output");
            voiceHost.transform.SetParent(transform, false);
            var audioSource = voiceHost.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
            titleVoiceOutputGain = voiceHost.AddComponent<LovePlusTitleVoiceOutputGain>();
            titlePresentation?.ConfigureBgmMix(
                140f / 255f,
                () => titleGirlPlayback != null && titleGirlPlayback.IsVoicePlaying,
                titleVoiceOutputGain);

            dialogueSpeakerText = speaker;
            dialogueLineText = line;
            dialogueOptionsRoot = optionsRect;
            dialogueAdvanceButton = advance;
            dialogueAudioSource = audioSource;

            var collapseController = dialogueRoot.AddComponent<
                LovePlusDialogueWindowCollapseController>();
            collapseController.Initialize(
                box,
                collapsedBar,
                speakerLayer,
                namePlateChevronButton,
                collapsedArrowButton, (RectTransform)dialogueStatusBar.transform);
            // A script can keep the message box hidden while opening its own
            // choice, as 912 does when asking whether to start a kiss.
            dialogueMessageVisibilityRoots = new[] { box, collapsedBar, speakerLayer };

            dialoguePresenter = gameObject.AddComponent<LovePlusDialoguePresenter>();
            dialoguePresenter.Initialize(
                this,
                dialogueRoot,
                speaker,
                line,
                optionsRect,
                advance,
                audioSource,
                uiFont,
                dialogueTextResolver,
                autoButton,
                autoImage,
                autoPlayIcon,
                autoButtonVisual,
                next,
                speakerFallbackGlyph,
                collapseController,
                lineScroller);
            faceWindowPresenter = gameObject.AddComponent<LovePlusFaceWindowPresenter>();
            faceWindowPresenter.Initialize(
                (RectTransform)dialogueRoot.transform,
                dialoguePresenter,
                collapseController,
                dialogueHud.TopBarRoot != null ? (RectTransform)dialogueHud.TopBarRoot.transform : null,
                dialogueOptionsRoot,
                ResolveActiveHeroineVisualForFaceWindow,
                () => worldCamera,
                () => scenarioPresentation == null || scenarioPresentation.IsNativeMessageVisible);
            faceWindowPresenter.RegisterObstruction(
                () => storyPhotographyButton != null ? storyPhotographyButton.transform as RectTransform : null);
            faceWindowPresenter.RegisterObstruction(
                () => eventGallerySkipButton != null ? eventGallerySkipButton.transform as RectTransform : null);
            faceWindowPresenter.RegisterObstruction(
                () => scenarioDebugToggleRoot != null ? scenarioDebugToggleRoot.transform as RectTransform : null);
            dialoguePresenter.BindFaceWindowPresenter(faceWindowPresenter);
            scenarioDebugOverlayRoot = CreateScenarioDebugOverlay(safeAreaRoot, canvas);
            CreateScenarioDebugToggle(scenarioDebugOverlayRoot.transform);
            CreateEventGallerySkipButton();
            CreateScenarioDebugPanel();
            dialogueRoot.SetActive(false);
        }

        private GameObject ResolveActiveHeroineVisualForFaceWindow()
        {
            if (characterRoot == null || !characterRoot.activeInHierarchy)
                return null;
            return scenarioFashionSession?.IsActive == true
                ? scenarioFashionSession.ActiveVisual
                : characterAvatar?.ActiveVisual;
        }

        private void OnScenarioFaceWindowRequested(ScenarioRuntime runtime, ScenarioGameState state, uint selector)
        {
            var effectiveState = state ?? activeScenarioState ?? persistentSession?.ScenarioState;
            var isReplay = eventGalleryReplay ||
                           activePlayMode == DemoPlayMode.SceneReplay ||
                           runtime?.LoverScriptProcess?.Replay == 1;
            var month = CurrentScenarioCalendarDate()?.Month ?? LoverLocalNow.Month;
            var season = LovePlusFaceWindowCatalog.ComputeSeason(month, isReplay);
            var flag02000019 = effectiveState?.ReadU8Flag(LovePlusFashionCoordinateEnvironment.Context20ByteFlag) ?? 0u;
            var flag03000016 = effectiveState?.ReadU8Flag(LovePlusFashionCoordinateEnvironment.Context21ByteFlag) ?? 0u;
            faceWindowPresenter?.RequestSelector(selector, season, flag02000019, flag03000016);
        }

        private static GameObject CreateScenarioDebugOverlay(Transform safeArea, Canvas owner)
            => CreateScenarioOverlay("Scenario Debug Overlay", safeArea, owner);

        private static GameObject CreateScenarioOverlay(string name, Transform safeArea, Canvas owner)
        {
            // Room/schedule/mail are later siblings of Safe Area on the root
            // canvas. Reordering only the DEBUG child cannot draw above them.
            var root = CreateRectObject(name, safeArea);
            Stretch((RectTransform)root.transform);
            LovePlusUiOverlayLayer.Apply(root, owner);
            return root;
        }

        private void CreateScenarioDebugToggle(Transform topBar)
        {
            if (scenarioDebugToggleRoot != null)
            {
                return;
            }

            var button = CreateSizedTextButton(
                topBar, "DEBUG",
                new Vector2(92f, 140f), new Vector2(36f, 14f), 5,
                ToggleScenarioDebugPanel);
            scenarioDebugToggleRoot = button.transform.parent.gameObject;
            scenarioDebugToggleRoot.SetActive(false);
        }

        private void CreateScenarioDebugPanel()
        {
            scenarioDebugPanelRoot = CreateRectObject("Scenario Debug Panel", scenarioDebugOverlayRoot.transform);
            SetRect(
                (RectTransform)scenarioDebugPanelRoot.transform,
                new Vector2(0f, 47f),
                new Vector2(232f, 224f));
            var background = scenarioDebugPanelRoot.AddComponent<Image>();
            background.color = new Color(0.035f, 0.07f, 0.07f, 0.9f);

            scenarioDebugSummaryText = AddText(
                "Debug Summary",
                scenarioDebugPanelRoot.transform,
                string.Empty,
                6,
                Color.white,
                new Vector2(0f, 97f),
                new Vector2(218f, 17f),
                TextAnchor.MiddleLeft);
            scenarioDebugSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            scenarioDebugSummaryText.verticalOverflow = VerticalWrapMode.Truncate;

            scenarioDebugSeasonText = AddText(
                "Debug Season",
                scenarioDebugPanelRoot.transform,
                string.Empty,
                6,
                new Color(0.72f, 0.94f, 1f),
                new Vector2(0f, 80f),
                new Vector2(218f, 13f),
                TextAnchor.MiddleLeft);
            var seasonLabels = new[] { "自动", "春 0", "夏 1", "秋 2", "冬 3" };
            for (var index = 0; index < scenarioDebugSeasonButtons.Length; index++)
            {
                var capturedSeason = index - 1;
                scenarioDebugSeasonButtons[index] = CreateSizedTextButton(
                    scenarioDebugPanelRoot.transform,
                    seasonLabels[index],
                    new Vector2(-84f + index * 42f, 64f),
                    new Vector2(37f, 16f),
                    6,
                    () => SetDebugSeasonSelection(capturedSeason));
            }

            var traceViewport = CreateRectObject(
                "Debug Trace Viewport",
                scenarioDebugPanelRoot.transform);
            var traceViewportRect = (RectTransform)traceViewport.transform;
            SetRect(traceViewportRect, new Vector2(-4f, -4f), new Vector2(208f, 104f));
            var traceViewportImage = traceViewport.AddComponent<Image>();
            traceViewportImage.color = new Color(1f, 1f, 1f, 0.001f);
            traceViewport.gameObject.AddComponent<RectMask2D>();
            scenarioDebugTraceScroll = traceViewport.gameObject.AddComponent<ScrollRect>();
            scenarioDebugTraceScroll.viewport = traceViewportRect;
            scenarioDebugTraceScroll.horizontal = false;
            scenarioDebugTraceScroll.vertical = true;
            scenarioDebugTraceScroll.movementType = ScrollRect.MovementType.Clamped;
            scenarioDebugTraceScroll.scrollSensitivity = 24f;

            var traceContent = CreateRectObject("Debug Trace Content", traceViewport.transform);
            scenarioDebugTraceContent = (RectTransform)traceContent.transform;
            scenarioDebugTraceContent.anchorMin = new Vector2(0f, 1f);
            scenarioDebugTraceContent.anchorMax = new Vector2(1f, 1f);
            scenarioDebugTraceContent.pivot = new Vector2(0.5f, 1f);
            scenarioDebugTraceContent.anchoredPosition = new Vector2(0f, -4f);
            scenarioDebugTraceContent.sizeDelta = new Vector2(-10f, 0f);
            scenarioDebugTraceText = traceContent.AddComponent<Text>();
            LovePlusFonts.Bind(scenarioDebugTraceText, uiFont);
            scenarioDebugTraceText.fontSize = 6;
            scenarioDebugTraceText.color = Color.white;
            scenarioDebugTraceText.alignment = TextAnchor.UpperLeft;
            scenarioDebugTraceText.text = string.Empty;
            scenarioDebugTraceText.supportRichText = true;
            scenarioDebugTraceText.horizontalOverflow = HorizontalWrapMode.Wrap;
            scenarioDebugTraceText.verticalOverflow = VerticalWrapMode.Overflow;
            var traceFitter = traceContent.AddComponent<ContentSizeFitter>();
            traceFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scenarioDebugTraceScroll.content = scenarioDebugTraceContent;

            var scrollbarRoot = CreateRectObject(
                "Debug Trace Scrollbar",
                scenarioDebugPanelRoot.transform);
            SetRect(
                (RectTransform)scrollbarRoot.transform,
                new Vector2(108f, -4f),
                new Vector2(5f, 104f));
            var scrollbarTrack = scrollbarRoot.AddComponent<Image>();
            scrollbarTrack.color = new Color(1f, 1f, 1f, 0.16f);
            var scrollbar = scrollbarRoot.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            var slidingArea = CreateRectObject("Sliding Area", scrollbarRoot.transform);
            var slidingRect = (RectTransform)slidingArea.transform;
            Stretch(slidingRect);
            slidingRect.offsetMin = new Vector2(1f, 2f);
            slidingRect.offsetMax = new Vector2(-1f, -2f);
            var handle = CreateRectObject("Handle", slidingArea.transform);
            var handleRect = (RectTransform)handle.transform;
            Stretch(handleRect);
            var handleImage = handle.AddComponent<Image>();
            handleImage.color = new Color(0.52f, 0.88f, 0.9f, 0.75f);
            scrollbar.targetGraphic = handleImage;
            scrollbar.handleRect = handleRect;
            scenarioDebugTraceScroll.verticalScrollbar = scrollbar;
            scenarioDebugTraceScroll.verticalScrollbarVisibility =
                ScrollRect.ScrollbarVisibility.Permanent;

            CreateSizedTextButton(
                scenarioDebugPanelRoot.transform, "清空",
                new Vector2(-70f, -98f), new Vector2(48f, 17f), 6,
                ClearScenarioDebugTrace);
            CreateSizedTextButton(
                scenarioDebugPanelRoot.transform, "导出",
                new Vector2(0f, -98f), new Vector2(48f, 17f), 6,
                ExportFriendModeDebugSnapshot);
            CreateSizedTextButton(
                scenarioDebugPanelRoot.transform, "关闭",
                new Vector2(70f, -98f), new Vector2(48f, 17f), 6,
                ToggleScenarioDebugPanel);
            RefreshScenarioDebugPanel();
        }

        private void CreateSummaryScreen()
        {
            if (summaryScreenBuilt && summaryRoot != null)
                return;
            summaryScreenBuilt = true;
            using var profile = new Unity.Profiling.ProfilerMarker("LovePlus.Loading.CreateSummaryScreen").Auto();
            if (summaryRoot == null)
                summaryRoot = CreateSolidPanel("Day Summary", safeAreaRoot, Paper);
            if (!synchronousLoading) summaryRoot.SetActive(false);
            AddImage("Top Pattern", summaryRoot.transform, "LovePlusDemo/UI/Daily/common_BG_top_RGBA4", new Vector2(0f, 150f), new Vector2(240f, 20f));
            AddImage("Summary Frame", summaryRoot.transform, "LovePlusDemo/UI/Daily/main_flame_RGBA4", new Vector2(0f, 105f), new Vector2(224f, 60f));
            AddText("Summary Title", summaryRoot.transform, "场景完成", 16, new Color(0.18f, 0.55f, 0.53f), new Vector2(0f, 105f), new Vector2(180f, 30f), TextAnchor.MiddleCenter);
            summaryText = AddText("Summary", summaryRoot.transform, string.Empty, 12, Ink, new Vector2(0f, 15f), new Vector2(210f, 130f), TextAnchor.MiddleCenter);
            summarySaveStatusText = AddText(
                "Summary Save Status", summaryRoot.transform, string.Empty, 9,
                new Color(0.25f, 0.48f, 0.49f), new Vector2(0f, -61f),
                new Vector2(190f, 18f), TextAnchor.MiddleCenter);
            var primary = CreateTextButton(
                summaryRoot.transform, "进入下一场景",
                new Vector2(0f, -82f), ContinueAfterSummary);
            summaryPrimaryLabel = primary.transform.parent.Find("Label").GetComponent<Text>();
            CreateTextButton(
                summaryRoot.transform, "场景选择",
                new Vector2(0f, -119f), ShowSceneSelect);
            CreateTextButton(
                summaryRoot.transform, "返回标题",
                new Vector2(0f, -151f), ShowTitle);
            RefreshPersistentUi();
        }

        private RectTransform CreateOriginalTitleMenuButton(
            Transform parent,
            int selection,
            Vector2 position,
            Action action,
            out Image effect)
        {
            var root = CreateRectObject($"Title Menu Button {selection + 1}", parent);
            SetRect((RectTransform)root.transform, position, new Vector2(160f, 38f));
            var shadow = AddTitleMenuImage("Shadow", root.transform, "LovePlusDemo/UI/Title/Com_btn_Shadow", Vector2.zero, new Vector2(160f, 38f));
            shadow.preserveAspect = false;
            var baseImage = AddTitleMenuImage("Base", root.transform, "LovePlusDemo/UI/Title/Com_btn_base", Vector2.zero, new Vector2(156f, 34f));
            baseImage.preserveAspect = false;
            effect = AddTitleMenuImage(
                "Effect", root.transform,
                "LovePlusDemo/UI/Title/C_Com_Btn_Efe",
                Vector2.zero, new Vector2(156f, 28f));
            AddTitleMenuImage(
                "Text", root.transform,
                $"LovePlusDemo/UI/Title/Title_btn02_t0{selection + 1}",
                LovePlusTitleMenuArt.TextPosition, new Vector2(100f, 20f));
            AddTitleMenuImage(
                "Icon", root.transform,
                $"LovePlusDemo/UI/Title/Title_btn02_0{selection + 1}",
                new Vector2(-51f, 0f), new Vector2(32f, 32f));
            AddTitleMenuImage(
                "Icon Circle", root.transform,
                "LovePlusDemo/UI/Title/Com_btn_Light",
                new Vector2(-51f, 0f), new Vector2(32f, 32f));
            var button = AddTransparentButton("Button", root.transform, Vector2.zero, new Vector2(160f, 38f));
            button.onClick.AddListener(() => action());
            return (RectTransform)root.transform;
        }

        private void CreateActivityButton(Transform parent, int id, string title, string detail, string iconName, Vector2 position)
        {
            var root = CreateRectObject($"Activity {id + 1}", parent);
            SetRect((RectTransform)root.transform, position, new Vector2(224f, 60f));
            AddImage("Original Frame", root.transform, "LovePlusDemo/UI/Daily/main_flame_RGBA4", Vector2.zero, new Vector2(224f, 60f));
            AddImage("Original Icon", root.transform, $"LovePlusDemo/UI/Daily/{iconName}", new Vector2(-83f, 0f), new Vector2(42f, 42f));
            AddText("Title", root.transform, title, 13, Ink, new Vector2(18f, 10f), new Vector2(148f, 22f), TextAnchor.MiddleLeft);
            AddText("Detail", root.transform, detail, 9, new Color(0.32f, 0.51f, 0.52f), new Vector2(18f, -11f), new Vector2(148f, 18f), TextAnchor.MiddleLeft);
            var button = AddTransparentButton("Select", root.transform, Vector2.zero, new Vector2(224f, 60f));
            button.onClick.AddListener(() => ChooseActivity(id));
        }

        /// <summary>
        /// One original time-slot selector. The row plate is the complete
        /// Scd_TimeLine_{Morning,DayTime,Evening,Night} art (label and the
        /// colour band are baked in); arrows sit at the original ±85 and the
        /// candidate carousel at 0 / ±33, matching Lyt_Scd_Input.
        /// </summary>
        private void CreateStoryScheduleRow(
            Transform parent, int slotIndex, Vector2 position)
        {
            var root = CreateRectObject(
                $"Story Schedule Slot {slotIndex + 1}", parent);
            SetRect(
                (RectTransform)root.transform,
                position,
                new Vector2(ScheduleRowWidth, ScheduleRowHeight));

            CreateScheduleTimePlate(root.transform, slotIndex);

            // Three stacked layers, back to front: the far neighbours carry a
            // drop shadow, the near ones sit slightly faded, and the selection
            // is drawn last at full size.
            storySlotFarPreviousIcons[slotIndex] = CreateStorySlotIcon(
                "Far Previous Candidate Icon", root.transform,
                new Vector2(-38f, -3f), 26f, new Color(0.48f, 0.50f, 0.50f), true);
            storySlotFarNextIcons[slotIndex] = CreateStorySlotIcon(
                "Far Next Candidate Icon", root.transform,
                new Vector2(38f, -3f), 26f, new Color(0.48f, 0.50f, 0.50f), true);
            storySlotPreviousIconPlayers[slotIndex] = CreateStorySlotIcon(
                "Previous Candidate Icon", root.transform,
                new Vector2(-22f, -3f), 30f, new Color(0.70f, 0.72f, 0.72f), false);
            storySlotNextIconPlayers[slotIndex] = CreateStorySlotIcon(
                "Next Candidate Icon", root.transform,
                new Vector2(22f, -3f), 30f, new Color(0.70f, 0.72f, 0.72f), false);
            // The selection overhangs the bar vertically, as it does on the
            // original 3DS row.
            storySlotIconPlayers[slotIndex] = CreateStorySlotIcon(
                "Selected Candidate Icon", root.transform,
                new Vector2(0f, -3f), 44f, Color.white, false);

            storySlotCarousels[slotIndex] = root.AddComponent<LovePlusScheduleCarousel>();
            var carouselPlayers = new[]
            {
                storySlotFarPreviousIcons[slotIndex],
                storySlotPreviousIconPlayers[slotIndex],
                storySlotIconPlayers[slotIndex],
                storySlotNextIconPlayers[slotIndex],
                storySlotFarNextIcons[slotIndex]
            };
            for (var visualSlot = 0;
                 visualSlot < LovePlusScheduleCarousel.VisualSlotCount;
                 visualSlot++)
            {
                storySlotCarousels[slotIndex].Register(
                    visualSlot,
                    (RectTransform)carouselPlayers[visualSlot].transform,
                    carouselPlayers[visualSlot].GetComponent<CanvasGroup>());
            }

            storySlotPreviousArrows[slotIndex] = CreateStorySlotArrow(
                root.transform, true, new Vector2(-88f, -3f),
                () => ChangeStoryScheduleCandidate(slotIndex, 1));
            storySlotNextArrows[slotIndex] = CreateStorySlotArrow(
                root.transform, false, new Vector2(88f, -3f),
                () => ChangeStoryScheduleCandidate(slotIndex, -1));

            storySlotButtons[slotIndex] = AddTransparentButton(
                "Select", root.transform, new Vector2(0f, -3f),
                new Vector2(120f, 30f));
            storySlotButtons[slotIndex].onClick.AddListener(
                () => SelectStoryScheduleCandidate(slotIndex));
        }

        private void CreateScheduleTimePlate(Transform parent, int slot)
        {
            var art = new[] { "Morning", "DayTime", "Evening", "Night" };
            var name = "Scd_TimeLine_" + art[slot];
            var plate = AddImage("Time Plate", parent, "LovePlusDemo/UI/Schedule/" + name,
                Vector2.zero, new Vector2(ScheduleRowWidth, ScheduleRowHeight));
            plate.raycastTarget = false;
            var redrawn = LovePlus.Content.LovePlusResources.Load<Sprite>(ScheduleArtworkRoot + name);
            if (plate.sprite != null && redrawn != null)
                LovePlusHighDefinitionUi.RegisterEmbeddedReplacement(plate.sprite.texture, redrawn.texture);
            plate.sprite = plate.sprite ?? redrawn;
        }

        private static LovePlusStoryScheduleIconPlayer CreateStorySlotIcon(
            string name,
            Transform parent,
            Vector2 position,
            float size,
            Color presentationColor,
            bool shadowed)
        {
            var iconObject = CreateRectObject(name, parent);
            SetRect(
                (RectTransform)iconObject.transform, position, new Vector2(size, size));
            var iconImage = iconObject.AddComponent<LovePlusHighDefinitionUiImage>();
            iconImage.preserveAspect = true;
            iconImage.raycastTarget = false;
            if (shadowed)
            {
                var shadow = iconObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0.20f, 0.24f, 0.26f, 0.55f);
                shadow.effectDistance = new Vector2(1.5f, -1.5f);
            }
            var canvasGroup = iconObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 1f;
            canvasGroup.blocksRaycasts = false;
            var player = iconObject.AddComponent<LovePlusStoryScheduleIconPlayer>();
            // In the original screenshot the 22x24 face resource is rendered
            // as a compact upright badge inside the lower-right quadrant of
            // its own action icon. Scale the badge with every carousel visual
            // so selected and neighbouring candidates keep the same geometry.
            var markerScale = size / 44f;
            var markerObject = CreateRectObject("Event Face", iconObject.transform);
            SetRect(
                (RectTransform)markerObject.transform,
                new Vector2(8f, -9f) * markerScale,
                new Vector2(16.5f, 18f) * markerScale);
            var markerImage = markerObject.AddComponent<LovePlusHighDefinitionUiImage>();
            markerImage.preserveAspect = true;
            markerImage.raycastTarget = false;
            markerObject.SetActive(false);
            player.Initialize(iconImage, markerImage);
            player.SetPresentationColor(presentationColor);
            return player;
        }

        private LovePlusScheduleArrowButton CreateStorySlotArrow(
            Transform parent,
            bool pointsLeft,
            Vector2 position,
            Action activated)
        {
            var root = CreateRectObject(
                pointsLeft ? "Previous" : "Next", parent);
            SetRect((RectTransform)root.transform, position, new Vector2(26f, 28f));
            var hit = root.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0.001f);

            var arrow = AddImage(
                "Arrow", root.transform,
                "LovePlusDemo/UI/Schedule/ItemArrow01_L",
                Vector2.zero, new Vector2(24f, 23f));
            if (!pointsLeft)
            {
                // The original ships a single arrow sprite and mirrors it.
                arrow.transform.localScale = new Vector3(-1f, 1f, 1f);
            }

            var button = root.AddComponent<LovePlusScheduleArrowButton>();
            button.Initialize(pointsLeft, arrow, ScheduleArtworkRoot, activated,
                () => PlayUiSoundEffect(0x01000319u));
            return button;
        }

        private void PlayScheduleFlip() => PlayUiSoundEffect(0x01000320u);

        private InputField CreateProfileInput(
            Transform parent,
            string label,
            string placeholder,
            Vector2 position,
            Vector2 size)
        {
            AddText(
                label + " Label", parent, label, 9, Ink,
                new Vector2(position.x - size.x * 0.5f - 27f, position.y),
                new Vector2(50f, 22f), TextAnchor.MiddleRight);
            var root = CreateRectObject(label + " Input", parent);
            SetRect((RectTransform)root.transform, position, size);
            var background = root.AddComponent<Image>();
            background.color = new Color(1f, 1f, 1f, 0.94f);

            var placeholderText = AddText(
                "Placeholder", root.transform, placeholder, 9,
                new Color(0.45f, 0.58f, 0.59f, 0.72f),
                Vector2.zero, new Vector2(size.x - 12f, size.y - 6f),
                TextAnchor.MiddleLeft);
            var valueText = AddText(
                "Text", root.transform, string.Empty, 9, Ink,
                Vector2.zero, new Vector2(size.x - 12f, size.y - 6f),
                TextAnchor.MiddleLeft);
            valueText.horizontalOverflow = HorizontalWrapMode.Wrap;
            var input = root.AddComponent<InputField>();
            input.targetGraphic = background;
            input.textComponent = valueText;
            input.placeholder = placeholderText;
            input.characterLimit = 16;
            return input;
        }

        private Button CreateTextButton(Transform parent, string label, Vector2 position, Action action)
        {
            var root = CreateRectObject(label, parent);
            SetRect((RectTransform)root.transform, position, new Vector2(160f, 36f));
            var shadow = AddImage("Shadow", root.transform, "LovePlusDemo/UI/Title/Com_btn_Shadow", Vector2.zero, new Vector2(160f, 38f));
            shadow.preserveAspect = false;
            var baseImage = AddImage("Base", root.transform, "LovePlusDemo/UI/Title/Com_btn_base", Vector2.zero, new Vector2(156f, 34f));
            baseImage.preserveAspect = false;
            AddText("Label", root.transform, label, 11, Ink, Vector2.zero, new Vector2(140f, 28f), TextAnchor.MiddleCenter);
            var button = AddTransparentButton("Button", root.transform, Vector2.zero, new Vector2(160f, 36f));
            button.onClick.AddListener(() => action());
            return button;
        }

        private Button CreateSizedTextButton(
            Transform parent,
            string label,
            Vector2 position,
            Vector2 size,
            int fontSize,
            Action action,
            bool buttonOwnsVisuals = false,
            bool createDefaultSurface = true)
        {
            var root = CreateRectObject(label, parent);
            SetRect((RectTransform)root.transform, position, size);
            // Dynamic communications controls hide/update the whole button. Keep
            // their Label and artwork below the returned component, rather than
            // beside a transparent hit target. Other existing callers retain the
            // child-hit-target hierarchy they already use for layout.
            Button button = null;
            if (buttonOwnsVisuals)
            {
                var hitImage = root.AddComponent<Image>();
                hitImage.color = Color.clear;
                button = root.AddComponent<Button>();
                button.targetGraphic = hitImage;
            }
            if (createDefaultSurface)
            {
                var shadow = AddImage(
                    "Shadow", root.transform, "LovePlusDemo/UI/Title/Com_btn_Shadow",
                    Vector2.zero, new Vector2(size.x, size.y + 2f));
                shadow.preserveAspect = false;
                var baseImage = AddImage(
                    "Base", root.transform, "LovePlusDemo/UI/Title/Com_btn_base",
                    Vector2.zero, new Vector2(Mathf.Max(8f, size.x - 4f), Mathf.Max(8f, size.y - 2f)));
                baseImage.preserveAspect = false;
            }
            AddText(
                "Label", root.transform, label, fontSize, Ink,
                Vector2.zero, new Vector2(Mathf.Max(8f, size.x - 10f), Mathf.Max(8f, size.y - 4f)),
                TextAnchor.MiddleCenter);
            if (button == null)
                button = AddTransparentButton("Button", root.transform, Vector2.zero, size);
            button.onClick.AddListener(() => action());
            return button;
        }

        private Button CreateCompactTextButton(
            Transform parent, string label, Vector2 position, Action action)
        {
            var root = CreateRectObject(label, parent);
            SetRect((RectTransform)root.transform, position, new Vector2(160f, 28f));
            var shadow = AddImage(
                "Shadow", root.transform, "LovePlusDemo/UI/Title/Com_btn_Shadow",
                Vector2.zero, new Vector2(160f, 30f));
            shadow.preserveAspect = false;
            var baseImage = AddImage(
                "Base", root.transform, "LovePlusDemo/UI/Title/Com_btn_base",
                Vector2.zero, new Vector2(156f, 26f));
            baseImage.preserveAspect = false;
            AddText(
                "Label", root.transform, label, 9, Ink,
                Vector2.zero, new Vector2(144f, 22f), TextAnchor.MiddleCenter);
            var button = AddTransparentButton(
                "Button", root.transform, Vector2.zero, new Vector2(160f, 28f));
            button.onClick.AddListener(() => action());
            return button;
        }

        private void EnsureScriptBankTitleBar(
            ref LovePlusTitleBar titleBar,
            ref RectTransform fallbackBar,
            Transform parent,
            string name,
            string title)
        {
            if (titleBar != null)
            {
                if (titleBar.Label != null) titleBar.Label.text = title;
                return;
            }
            if (LovePlus.Content.LovePlusResources.Load<Texture2D>(LovePlusTitleBar.PlateResource) != null)
            {
                if (fallbackBar != null)
                {
                    if (Application.isPlaying) Destroy(fallbackBar.gameObject);
                    else DestroyImmediate(fallbackBar.gameObject);
                    fallbackBar = null;
                }
                titleBar = LovePlusTitleBar.Create(parent, uiFont, name, title, topInset: 13f);
                titleBar.transform.SetAsFirstSibling();
                PositionScriptBankTitleBar(titleBar, null, ScriptBankTopSafeInset());
                return;
            }
            if (fallbackBar != null)
            {
                return;
            }
            var bar = CreateRectObject(name, parent);
            fallbackBar = (RectTransform)bar.transform;
            fallbackBar.anchorMin = new Vector2(0.5f, 1f);
            fallbackBar.anchorMax = new Vector2(0.5f, 1f);
            fallbackBar.pivot = new Vector2(0.5f, 1f);
            fallbackBar.anchoredPosition = Vector2.zero;
            fallbackBar.sizeDelta = new Vector2(240f, 27f);
            var face = bar.AddComponent<LovePlusRoundedRectGraphic>();
            face.ConfigureBorder(0f, 0.8f, new Color32(178, 198, 198, 255));
            face.color = new Color32(255, 255, 255, 248);
            face.raycastTarget = false;
            var heading = AddText(
                "Heading", bar.transform, title, LovePlusTitleBar.DefaultFontSize,
                LovePlusTitleBar.TitleColor, Vector2.zero, new Vector2(180f, 24f),
                TextAnchor.MiddleCenter);
            heading.alignByGeometry = true;
            heading.verticalOverflow = VerticalWrapMode.Overflow;
            heading.raycastTarget = false;
            fallbackBar.SetAsFirstSibling();
            PositionScriptBankTitleBar(null, fallbackBar, ScriptBankTopSafeInset());
        }

        private float ScriptBankTopSafeInset()
        {
            if (canvas == null || safeAreaRoot == null)
            {
                return 0f;
            }
            var canvasHeight = ((RectTransform)canvas.transform).rect.height;
            if (canvasHeight < 1f)
            {
                return 0f;
            }
            return Mathf.Max(0f, canvasHeight * (1f - safeAreaRoot.anchorMax.y));
        }

        private static void PositionScriptBankTitleBar(
            LovePlusTitleBar titleBar,
            RectTransform fallbackBar,
            float topSafeInset)
        {
            if (titleBar != null)
            {
                var rect = (RectTransform)titleBar.transform;
                rect.anchoredPosition = new Vector2(0f, topSafeInset - 13f);
            }
            if (fallbackBar != null)
            {
                fallbackBar.anchoredPosition = new Vector2(0f, topSafeInset);
            }
        }

        private RectTransform CreateScriptBankDivider(Transform parent, string name)
        {
            var divider = CreateRectObject(name, parent);
            var image = divider.AddComponent<Image>();
            image.color = new Color32(210, 224, 224, 255);
            image.raycastTarget = false;
            return (RectTransform)divider.transform;
        }

        private InputField CreateScriptBankInput(
            Transform parent,
            string name,
            string placeholder,
            int characterLimit,
            InputField.ContentType contentType) =>
            CreateScriptBankInput(
                parent,
                name,
                placeholder,
                characterLimit,
                contentType,
                centered: false,
                onClear: null,
                out _);

        private InputField CreateScriptBankInput(
            Transform parent,
            string name,
            string placeholder,
            int characterLimit,
            InputField.ContentType contentType,
            bool centered,
            Action onClear,
            out Button clearButton)
        {
            var root = CreateRectObject(name, parent);
            var background = root.AddComponent<LovePlusRoundedRectGraphic>();
            background.ConfigureBorder(
                3f,
                1.25f,
                new Color32(154, 184, 184, 255));
            background.color = new Color32(247, 253, 253, 255);

            var alignment = centered ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            var leftInset = centered ? 4f : 8f;
            var rightInset = centered ? 4f : onClear != null ? 21f : 8f;

            var placeholderText = AddText(
                "Placeholder", root.transform, placeholder, 8,
                new Color32(118, 148, 150, 200),
                Vector2.zero, Vector2.zero, alignment);
            StretchWithInset((RectTransform)placeholderText.transform, leftInset, rightInset, 1f, 1f);
            placeholderText.alignByGeometry = true;
            placeholderText.verticalOverflow = VerticalWrapMode.Overflow;
            placeholderText.raycastTarget = false;

            var valueText = AddText(
                "Text", root.transform, string.Empty, 8, new Color32(34, 34, 34, 255),
                Vector2.zero, Vector2.zero, alignment);
            StretchWithInset((RectTransform)valueText.transform, leftInset, rightInset, 1f, 1f);
            valueText.alignByGeometry = true;
            valueText.horizontalOverflow = HorizontalWrapMode.Overflow;
            valueText.verticalOverflow = VerticalWrapMode.Overflow;
            valueText.raycastTarget = false;

            var input = root.AddComponent<InputField>();
            input.targetGraphic = background;
            input.transition = Selectable.Transition.None;
            input.textComponent = valueText;
            input.placeholder = placeholderText;
            input.characterLimit = characterLimit;
            input.contentType = contentType;
            input.lineType = InputField.LineType.SingleLine;
            input.customCaretColor = true;
            input.caretColor = new Color32(32, 148, 144, 255);
            input.selectionColor = new Color32(119, 255, 255, 118);

            clearButton = null;
            if (onClear != null)
            {
                var clearObj = CreateRectObject("Clear", root.transform);
                var clearRect = (RectTransform)clearObj.transform;
                clearRect.anchorMin = new Vector2(1f, 0.5f);
                clearRect.anchorMax = new Vector2(1f, 0.5f);
                clearRect.pivot = new Vector2(1f, 0.5f);
                clearRect.anchoredPosition = new Vector2(-3f, 0f);
                clearRect.sizeDelta = new Vector2(16f, 16f);
                var clearBg = clearObj.AddComponent<LovePlusRoundedRectGraphic>();
                clearBg.Configure(8f);
                clearBg.color = new Color32(198, 218, 218, 255);
                var clearLabel = AddText(
                    "Label", clearObj.transform, "×", 9, new Color32(58, 86, 88, 255),
                    Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter);
                Stretch((RectTransform)clearLabel.transform);
                clearLabel.alignByGeometry = true;
                clearLabel.verticalOverflow = VerticalWrapMode.Overflow;
                clearLabel.raycastTarget = false;
                clearButton = clearObj.AddComponent<Button>();
                clearButton.targetGraphic = clearBg;
                clearButton.onClick.AddListener(() => onClear());
                clearObj.SetActive(false);
            }
            return input;
        }

        private LovePlusTexturedButton CreateScriptBankFlatButton(
            Transform parent,
            string name,
            string label,
            int fontSize,
            Action action)
        {
            return LovePlusTexturedButton.Create(
                parent,
                uiFont,
                name,
                label,
                Vector2.zero,
                new Vector2(44f, 22f),
                action,
                new RectOffset(2, 2, 1, 1),
                fontSize);
        }

        private LovePlusTexturedButton CreateScriptBankFilterButton(
            Transform parent,
            string label,
            Action action)
        {
            return CreateScriptBankFlatButton(
                parent,
                $"Script Bank Filter {label}",
                label,
                9,
                action);
        }

        private void CreateScriptBankRowButton(Transform parent)
        {
            var root = CreateRectObject("Script Bank Row", parent);
            var rootRect = (RectTransform)root.transform;
            var button = LovePlusTexturedButton.Create(
                root.transform,
                uiFont,
                "Button",
                string.Empty,
                Vector2.zero,
                new Vector2(212f, 22f),
                null,
                fontSize: 8,
                showPattern: false);
            Stretch((RectTransform)button.transform);

            var marker = CreateRectObject("Prefix Marker", root.transform);
            var markerRect = (RectTransform)marker.transform;
            markerRect.anchorMin = new Vector2(0f, 0.22f);
            markerRect.anchorMax = new Vector2(0f, 0.78f);
            markerRect.pivot = new Vector2(0f, 0.5f);
            markerRect.anchoredPosition = new Vector2(6f, 0f);
            markerRect.sizeDelta = new Vector2(2.5f, 0f);
            var markerGraphic = marker.AddComponent<LovePlusRoundedRectGraphic>();
            markerGraphic.Configure(1f);
            markerGraphic.color = new Color32(94, 194, 190, 255);
            markerGraphic.raycastTarget = false;

            var label = AddText(
                "Label", root.transform, string.Empty, 8, new Color32(34, 34, 34, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleLeft);
            var labelRect = (RectTransform)label.transform;
            labelRect.anchorMin = new Vector2(0f, 0f);
            labelRect.anchorMax = new Vector2(0.66f, 1f);
            labelRect.offsetMin = new Vector2(12f, 1f);
            labelRect.offsetMax = new Vector2(-2f, -1f);
            label.alignByGeometry = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            var metaLabel = AddText(
                "Metadata", root.transform, string.Empty, 7,
                new Color32(72, 118, 120, 255),
                Vector2.zero, Vector2.zero, TextAnchor.MiddleRight);
            var metaRect = (RectTransform)metaLabel.transform;
            metaRect.anchorMin = new Vector2(0.66f, 0f);
            metaRect.anchorMax = new Vector2(1f, 1f);
            metaRect.offsetMin = new Vector2(2f, 1f);
            metaRect.offsetMax = new Vector2(-9f, -1f);
            metaLabel.alignByGeometry = true;
            metaLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            metaLabel.verticalOverflow = VerticalWrapMode.Overflow;
            metaLabel.raycastTarget = false;

            scriptBankRowRoots.Add(rootRect);
            scriptBankRowButtons.Add(button);
            scriptBankRowLabels.Add(label);
            scriptBankRowMetaLabels.Add(metaLabel);
        }

        private GameObject CreateSolidPanel(string name, Transform parent, Color color)
        {
            var panel = CreateRectObject(name, parent);
            Stretch((RectTransform)panel.transform);
            panel.AddComponent<Image>().color = color;
            return panel;
        }

        private static GameObject CreateRectObject(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform));
            result.transform.SetParent(parent, false);
            return result;
        }

        private Image AddImage(string name, Transform parent, string resourcePath, Vector2 position, Vector2 size)
        {
            var result = CreateRectObject(name, parent);
            SetRect((RectTransform)result.transform, position, size);
            var image = result.AddComponent<LovePlusHighDefinitionUiImage>();
            image.sprite = LovePlusStoryWindowArt.LoadSprite(resourcePath);
            image.preserveAspect = true;
            return image;
        }

        private static Image AddSolidImage(
            string name,
            Transform parent,
            Color color,
            Vector2 position,
            Vector2 size)
        {
            var result = CreateRectObject(name, parent);
            SetRect((RectTransform)result.transform, position, size);
            var image = result.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Sprite whiteCircleSprite;
        private static Sprite dialogueFrameSprite;
        private static Sprite dialogueNamePlateSprite;
        private static Sprite dialogueNameChevronSprite;
        private static Sprite dialogueSpeakerFallbackGlyphSprite;
        private static readonly Dictionary<string, Sprite> topLeftSpriteCache =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);

        internal static void ClearStaticSpriteCaches()
        {
            dialogueFrameSprite = null;
            dialogueNamePlateSprite = null;
            dialogueNameChevronSprite = null;
            dialogueSpeakerFallbackGlyphSprite = null;
            topLeftSpriteCache.Clear();
        }

        /// <summary>
        /// Cuts one region out of a packed original texture. The offset is
        /// measured from the top-left, matching how the 3DS art sheets are laid
        /// out, and the result is cached per rect.
        /// </summary>
        private static Sprite LoadCroppedSprite(
            string resourcePath,
            int left,
            int topOffset,
            int pixelWidth,
            int pixelHeight)
        {
            var cacheKey = $"{resourcePath}:{left},{topOffset},{pixelWidth}x{pixelHeight}";
            if (topLeftSpriteCache.TryGetValue(cacheKey, out var cached))
            {
                if (cached != null && cached.texture != null)
                    return cached;
                topLeftSpriteCache.Remove(cacheKey);
            }

            var source = LovePlus.Content.LovePlusResources.Load<Sprite>(resourcePath);
            if (source == null)
            {
                return null;
            }

            var sourceRect = source.rect;
            var width = Mathf.Min(pixelWidth, Mathf.RoundToInt(sourceRect.width) - left);
            var height = Mathf.Min(
                pixelHeight, Mathf.RoundToInt(sourceRect.height) - topOffset);
            if (width <= 0 || height <= 0)
            {
                return source;
            }
            var cropped = Sprite.Create(
                source.texture,
                new Rect(
                    sourceRect.x + left,
                    sourceRect.y + sourceRect.height - topOffset - height,
                    width,
                    height),
                new Vector2(0.5f, 0.5f),
                source.pixelsPerUnit,
                0u,
                SpriteMeshType.FullRect);
            cropped.name = $"{source.name}_{left}_{topOffset}_{width}x{height}";
            cropped.hideFlags = HideFlags.HideAndDontSave;
            topLeftSpriteCache.Add(cacheKey, cropped);
            return cropped;
        }

        private static Sprite LoadTopLeftSprite(
            string resourcePath,
            int pixelWidth,
            int pixelHeight)
        {
            var cacheKey = $"{resourcePath}:{pixelWidth}x{pixelHeight}";
            if (topLeftSpriteCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var source = LovePlus.Content.LovePlusResources.Load<Sprite>(resourcePath);
            if (source == null)
            {
                return null;
            }

            var sourceRect = source.rect;
            var width = Mathf.Min(pixelWidth, Mathf.RoundToInt(sourceRect.width));
            var height = Mathf.Min(pixelHeight, Mathf.RoundToInt(sourceRect.height));
            var cropRect = new Rect(
                sourceRect.x,
                sourceRect.y + sourceRect.height - height,
                width,
                height);
            var cropped = Sprite.Create(
                source.texture,
                cropRect,
                new Vector2(0.5f, 0.5f),
                source.pixelsPerUnit,
                0u,
                SpriteMeshType.FullRect);
            cropped.name = $"{source.name}_{width}x{height}_top_left";
            cropped.hideFlags = HideFlags.HideAndDontSave;
            topLeftSpriteCache.Add(cacheKey, cropped);
            return cropped;
        }

        private static Sprite DialogueFrameSprite()
        {
            if (dialogueFrameSprite != null)
            {
                return dialogueFrameSprite;
            }

            const int width = 512;
            const int height = 160;
            var mint = new Color32(173, 228, 226, 246);
            var whiteColor = new Color32(255, 255, 255, 252);
            var bodyColor = new Color32(4, 13, 17, 154);
            dialogueFrameSprite = CreateRuntimeSprite(
                width,
                height,
                3,
                (x, y) =>
                {
                    if (PointInRoundedRect(x, y, 18f, 14f, width - 18f, height - 16f, 23f))
                    {
                        return bodyColor;
                    }
                    if (PointInRoundedRect(x, y, 9f, 7f, width - 9f, height - 8f, 29f))
                    {
                        return whiteColor;
                    }
                    return PointInRoundedRect(x, y, 3f, 3f, width - 3f, height - 3f, 34f)
                        ? mint
                        : new Color32(0, 0, 0, 0);
                });
            return dialogueFrameSprite;
        }

        private static Sprite DialogueNamePlateSprite()
        {
            if (dialogueNamePlateSprite != null)
            {
                return dialogueNamePlateSprite;
            }

            const int width = 280;
            const int height = 64;
            var mint = new Color32(173, 228, 226, 248);
            var whiteColor = new Color32(255, 255, 255, 252);
            dialogueNamePlateSprite = CreateRuntimeSprite(
                width,
                height,
                3,
                (x, y) =>
                {
                    if (PointInRoundedRect(x, y, 6f, 6f, width - 6f, height - 6f, 19f))
                    {
                        return whiteColor;
                    }
                    if (!PointInRoundedRect(x, y, 2f, 2f, width - 2f, height - 2f, 22f))
                    {
                        return new Color32(0, 0, 0, 0);
                    }

                    // The original name tab merges into the dialogue window with a white lower edge.
                    return y <= 11f ? whiteColor : mint;
                });
            return dialogueNamePlateSprite;
        }

        private static Sprite DialogueNameChevronSprite()
        {
            if (dialogueNameChevronSprite != null)
            {
                return dialogueNameChevronSprite;
            }

            const int width = 48;
            const int height = 32;
            var pixels = new Color32[width * height];
            var color = new Color32(126, 217, 212, 235);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var px = x + 0.5f;
                    var py = y + 0.5f;
                    var distance = Mathf.Min(
                        DistanceToSegment(px, py, new Vector2(6f, 26f), new Vector2(24f, 17f)),
                        DistanceToSegment(px, py, new Vector2(24f, 17f), new Vector2(42f, 26f)),
                        DistanceToSegment(px, py, new Vector2(6f, 17f), new Vector2(24f, 8f)),
                        DistanceToSegment(px, py, new Vector2(24f, 8f), new Vector2(42f, 17f)));
                    var coverage = Mathf.Clamp01(4.2f - distance);
                    pixels[y * width + x] = coverage <= 0f
                        ? new Color32(0, 0, 0, 0)
                        : new Color32(color.r, color.g, color.b, (byte)Mathf.RoundToInt(color.a * coverage));
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            dialogueNameChevronSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, width, height),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect);
            dialogueNameChevronSprite.hideFlags = HideFlags.HideAndDontSave;
            return dialogueNameChevronSprite;
        }

        private static Sprite DialogueSpeakerFallbackGlyphSprite()
        {
            if (dialogueSpeakerFallbackGlyphSprite != null)
            {
                return dialogueSpeakerFallbackGlyphSprite;
            }

            const int width = 72;
            const int height = 72;
            var ink = new Color32(76, 86, 88, 246);
            dialogueSpeakerFallbackGlyphSprite = CreateRuntimeSprite(
                width,
                height,
                4,
                (x, y) =>
                {
                    var distance = Mathf.Min(
                        DistanceToSegment(x, y, new Vector2(17f, 55f), new Vector2(53f, 55f)),
                        DistanceToSegment(x, y, new Vector2(20f, 55f), new Vector2(19f, 18f)),
                        DistanceToSegment(x, y, new Vector2(20f, 39f), new Vector2(47f, 39f)),
                        DistanceToSegment(x, y, new Vector2(47f, 39f), new Vector2(47f, 23f)),
                        DistanceToSegment(x, y, new Vector2(19f, 20f), new Vector2(49f, 27f)),
                        DistanceToSegment(x, y, new Vector2(48f, 24f), new Vector2(57f, 17f)));
                    var coverage = Mathf.Clamp01(4.2f - distance);
                    return coverage <= 0f
                        ? new Color32(0, 0, 0, 0)
                        : new Color32(ink.r, ink.g, ink.b, (byte)Mathf.RoundToInt(ink.a * coverage));
                });
            return dialogueSpeakerFallbackGlyphSprite;
        }

        private static Sprite CreateRuntimeSprite(
            int width,
            int height,
            int supersample,
            Func<float, float, Color32> sample)
        {
            var pixels = new Color32[width * height];
            var samples = supersample * supersample;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var alphaSum = 0f;
                    var redSum = 0f;
                    var greenSum = 0f;
                    var blueSum = 0f;
                    for (var subY = 0; subY < supersample; subY++)
                    {
                        for (var subX = 0; subX < supersample; subX++)
                        {
                            var color = sample(
                                x + (subX + 0.5f) / supersample,
                                y + (subY + 0.5f) / supersample);
                            var alpha = color.a / 255f;
                            alphaSum += alpha;
                            redSum += color.r * alpha;
                            greenSum += color.g * alpha;
                            blueSum += color.b * alpha;
                        }
                    }

                    if (alphaSum <= 0f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    pixels[y * width + x] = new Color32(
                        (byte)Mathf.RoundToInt(redSum / alphaSum),
                        (byte)Mathf.RoundToInt(greenSum / alphaSum),
                        (byte)Mathf.RoundToInt(blueSum / alphaSum),
                        (byte)Mathf.RoundToInt(alphaSum / samples * 255f));
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, width, height),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static bool PointInPolygon(IReadOnlyList<Vector2> polygon, float x, float y)
        {
            var inside = false;
            for (var index = 0; index < polygon.Count; index++)
            {
                var previous = index == 0 ? polygon.Count - 1 : index - 1;
                var currentPoint = polygon[index];
                var previousPoint = polygon[previous];
                if ((currentPoint.y > y) == (previousPoint.y > y))
                {
                    continue;
                }

                var intersectX = (previousPoint.x - currentPoint.x) *
                    (y - currentPoint.y) /
                    (previousPoint.y - currentPoint.y) +
                    currentPoint.x;
                if (x < intersectX)
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        private static bool PointInRoundedRect(
            float x,
            float y,
            float left,
            float bottom,
            float right,
            float top,
            float radius)
        {
            if (x < left || x > right || y < bottom || y > top)
            {
                return false;
            }

            var clampedX = Mathf.Clamp(x, left + radius, right - radius);
            var clampedY = Mathf.Clamp(y, bottom + radius, top - radius);
            var dx = x - clampedX;
            var dy = y - clampedY;
            return dx * dx + dy * dy <= radius * radius;
        }

        private static float DistanceToSegment(float x, float y, Vector2 start, Vector2 end)
        {
            var point = new Vector2(x, y);
            var segment = end - start;
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= Mathf.Epsilon)
            {
                return Vector2.Distance(point, start);
            }
            var t = Mathf.Clamp01(Vector2.Dot(point - start, segment) / lengthSquared);
            return Vector2.Distance(point, start + segment * t);
        }

        private static Sprite WhiteCircleSprite()
        {
            if (whiteCircleSprite != null)
            {
                return whiteCircleSprite;
            }

            const int size = 96;
            const float center = (size - 1) * 0.5f;
            const float radius = center - 1f;
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x - center;
                    var dy = y - center;
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = Mathf.Clamp01(radius + 1f - distance);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            whiteCircleSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                size,
                0u,
                SpriteMeshType.FullRect);
            whiteCircleSprite.hideFlags = HideFlags.HideAndDontSave;
            return whiteCircleSprite;
        }

        private Text AddText(string name, Transform parent, string value, int size, Color color, Vector2 position, Vector2 dimensions, TextAnchor anchor)
        {
            var result = CreateRectObject(name, parent);
            SetRect((RectTransform)result.transform, position, dimensions);
            var text = result.AddComponent<Text>();
            LovePlusFonts.Bind(text, uiFont);
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.text = value;
            text.supportRichText = true;
            return text;
        }

        private static void SetTitleBandOffset(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }
            var position = rect.anchoredPosition;
            position.y = TitleBandYOffset;
            rect.anchoredPosition = position;
        }

        private static void SetBottomCentred(RectTransform rect, float centreFromBottom)
        {
            if (rect == null)
            {
                return;
            }
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, centreFromBottom);
        }

        private void UpdateTitleFullscreenLayout()
        {
            if (titleFullscreenVerticalBarRoot == null || titleRoot == null || !titleRoot.activeInHierarchy)
            {
                return;
            }
            var titleRect = (RectTransform)titleRoot.transform;
            if (titleRect.rect.height <= 0f)
            {
                return;
            }
            var scale = titleFullscreenVerticalBarRoot.localScale;
            scale.x = titleRect.rect.height / TitleVerticalBarSourceLength;
            titleFullscreenVerticalBarRoot.localScale = scale;
            titleBackgroundExtension?.RefreshNow();
        }

        private static Button AddTransparentButton(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var result = CreateRectObject(name, parent);
            SetRect((RectTransform)result.transform, position, size);
            var target = result.AddComponent<Image>();
            target.color = new Color(1f, 1f, 1f, 0.001f);
            var button = result.AddComponent<Button>();
            button.targetGraphic = target;
            return button;
        }

        private static void SetRect(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }


        private static void SetTopStretch(RectTransform rect, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, height);
        }

        private static void SetBottomStretch(RectTransform rect, float height)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, height);
        }

        private static void SetBottomAnchoredRect(RectTransform rect, Vector2 size, float bottomOffset)
        {
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, bottomOffset);
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void StretchWithInset(
            RectTransform rect,
            float left,
            float right,
            float bottom,
            float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static void StretchWithTopInset(RectTransform rect, float topInset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = new Vector2(0f, -topInset);
        }

        private void ReleasePreparedResources()
        {
            NotifyDiagnosticsLowMemory();
            ReleaseTownMaps();
            LovePlusScenarioPlayerLoader.ClearPreparedContent();
            LovePlusEmbeddedNativeMaterials.ClearPreparedTextures();
            LovePlusFashionTextureLibrary.ClearSharedCache();
            LovePlusModelDebugLibrary.ClearSharedCache();
            scenarioFashionSession?.ReleasePreparedResources();
            dynamicBackgroundPresentation?.ReleasePreparedResources();
            LovePlusLplusSceneObjectPresenter.ReleaseSharedCaches();
            LovePlusNativeVertexSkin.ClearCache();
            LovePlusLoadedDebugModel.ClearFaceLayerCache();
            normalResultPresenter?.ReleasePreparedSdModel();
            ScheduleUnusedAssetUnload();
        }

        private void OnEnable()
        {
            AudioSettings.OnAudioConfigurationChanged += OnBootstrapAudioConfigurationChanged;
        }

        private void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnBootstrapAudioConfigurationChanged;
        }

        private void OnBootstrapAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (!deviceWasChanged) return;
            LovePlus.Content.LovePlusResources.InvalidateRuntimeAudioCaches();
            var shouldRestartTitleBgm = titlePresentation != null && titlePresentation.IsBgmPlaybackActive;
            var staleIntro = preparedTitleBgmIntroClip;
            var staleLoop = preparedTitleBgmLoopClip;
            preparedTitleBgmIntroClip = null;
            preparedTitleBgmLoopClip = null;
            titleBgmIntroRequest = null;
            titleBgmLoopRequest = null;
            DisposeUnconsumedTitleBgmNativeDecodes();
            titlePresentation?.ClearBgmClipsForDeviceReset();
            if (staleIntro != null)
            {
                if (Application.isPlaying) Destroy(staleIntro);
                else DestroyImmediate(staleIntro);
            }
            if (staleLoop != null)
            {
                if (Application.isPlaying) Destroy(staleLoop);
                else DestroyImmediate(staleLoop);
            }
            if (!shouldRestartTitleBgm) return;
            if (applicationPaused)
            {
                pendingTitleBgmDeviceResetReload = true;
                return;
            }
            ReloadTitleBgmClips(restartPlayback: true);
        }

        private void EnsureTitleBgmClipsFreshForDisplay()
        {
            if (titlePresentation == null || titlePresentation.HasBgmClips) return;
            ReloadTitleBgmClips(restartPlayback: false);
        }

        private void ReloadTitleBgmClips(bool restartPlayback)
        {
            if (titlePresentation == null) return;
            var introClip = ResolvePreparedTitleBgmIntroClip();
            if (introClip != null && Application.isMobilePlatform && !Application.isEditor)
                LovePlusBgmOutputGain.TryPrebakeClipInPlace(introClip);
            var loopClip = ResolveImmediateTitleBgmLoopClip();
            if (loopClip != null && Application.isMobilePlatform && !Application.isEditor)
                LovePlusBgmOutputGain.TryPrebakeClipInPlace(loopClip);
            titlePresentation.ApplyReloadedBgmClips(introClip, loopClip, restartPlayback);
            if (loopClip == null && Application.isPlaying && isActiveAndEnabled)
                StartCoroutine(FinishDeferredTitleBgmLoopCoroutine());
        }

        private void OnDestroy()
        {
            CleanupVrCameraImmediate();
            ClearVrCameraCachedLplusAppearance();
            DisposeMicrophoneAndVoiceSubsystem();
            RetireVoiceBlowDebugPage();
            FinishVoiceBlowDebugTest(showMenu: false);
            FinishWeatherDebugTest(showMenu: false);
            DisposeStandaloneLplusTable();
            loverScriptStatus?.HideImmediately();
            if (friendProgressPanel != null) friendProgressPanel.Hide();
            if (scheduleAbilityAlphaTintMaterial != null)
            {
                if (Application.isPlaying) Destroy(scheduleAbilityAlphaTintMaterial);
                else DestroyImmediate(scheduleAbilityAlphaTintMaterial);
            }
            actorShadow?.Dispose();
            RetireMyroomHitArea();
            RetireStoryPhotography();
            RetireTutorialPopup();
            if (capsulePlayback != null)
            {
                FinishCapsulePlayback(LovePlusCapsulePlaybackSession.ExitKind.StartStop, returnToList: false);
                capsulePlaybackGeneration++;
            }
            capsuleText?.Dispose(); capsuleText = null;
            RetireSceneScriptTextCommands();
            ForgetLoverHomeRecipeMenu();
            ForgetLoverHomeScriptText();
            RetireHomeScenePresentation();
            InvalidateRoomWallpaper();
            startupReadyGate?.Dispose();
            if (startupTimingListener != null) LovePlusModelLoadTiming.Sampled -= startupTimingListener;
            Application.lowMemory -= ReleasePreparedResources;
            LovePlusResources.Unmounted -= ReleaseTownMaps;
            ReleaseTownMaps();
            scenarioFashionSession?.Dispose();
            appearanceLoadingHold?.Dispose();
            scenarioLoadingHold?.Dispose();
            saveSlotLoadingHold?.Dispose();
            saveStore?.WaitForPendingBackgroundWrites();
            DisposeUnconsumedTitleBgmNativeDecodes();
            if (importBudget != null) GLTFast.GltfImport.UnsetDefaultDeferAgent(importBudget);
        }

        private void OnApplicationQuit()
        {
            LovePlusPhotoAlbum.WaitPendingSaves();
            FlushPendingBrowsingFlagsIfNeeded("browsing-flags-quit-flush");
            saveStore?.WaitForPendingBackgroundWrites();
            isQuitting = true;
            if (scenarioFashionSession != null)
            {
                fashionPresentation.FashionCommitted -= OnFashionCommitted;
                fashionPresentation.AppearanceChanged -=
                    OnFashionAppearanceChanged;
                fashionPresentation.ItemVisualStateRequested -=
                    OnFashionItemVisualStateRequested;
                scenarioFashionSession.Dispose();
                scenarioFashionSession = null;
            }
            NotifyDiagnosticsApplicationQuit();
        }

        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            RecordApplicationLidPause(paused);
            microphoneService?.SetApplicationPaused(paused);
            AudioListener.pause = paused;
            audioPresentation?.SetApplicationPaused(paused);
            if (!paused && pendingTitleBgmDeviceResetReload)
            {
                pendingTitleBgmDeviceResetReload = false;
                ReloadTitleBgmClips(restartPlayback: true);
            }
            if (dialogueAudioSource != null)
                UnityScenarioVoicePlayback.Find(dialogueAudioSource)?.SetPaused(paused);
            if (paused)
            {
                LovePlusPhotoAlbum.WaitPendingSaves();
                FlushPendingBrowsingFlagsIfNeeded("browsing-flags-pause-flush");
                saveStore?.WaitForPendingBackgroundWrites();
                ResetFriendPendingMailPacing();
            }
            SyncLplusSystemNotifications(forceReschedule: paused);
            SetVrCameraApplicationPaused(paused);
            SetLoverRenewalPaused(paused);
            WriteDeviceRecoveryLifecycleStatus(paused);
            NotifyDiagnosticsApplicationPause(paused);
        }
    }

}
