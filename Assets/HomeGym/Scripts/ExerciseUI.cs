using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

/// <summary>
/// Holographic menu (lives under a VRCPlayerObject; only the owner's copy is ever shown).
/// Holding the right stick down opens a large panel of push buttons in front of the player, turned to
/// face the head, which then stays fixed in the world where it opened. It can be opened anywhere.
/// Either hand's index fingertip presses the pads, and the VRChat UI pointer can click them too.
/// Holding the stick again closes it.
/// On desktop the B key opens and closes it, a little further away, and the mouse clicks the pads.
/// </summary>
[AddComponentMenu("HomeGym/Exercise UI")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExerciseUI : UdonSharpBehaviour
{
    private const int TAB_TRAIN = 0;
    private const int TAB_PROGRESS = 1;
    private const int TAB_SETTINGS = 2;
    private const int TAB_GUIDE = 3;

    private const int SETTING_HUD = 0;
    private const int SETTING_REP_SOUND = 1;
    private const int SETTING_HAPTICS = 2;
    private const int SETTING_AUTOFINISH = 3;
    private const int SETTING_COUNT = 4;

    private const float AUTOFINISH_SECONDS = 5f;

    private const int TUNE_COUNT = 6;

    // Localization keys of the SFX levels, in GameSettings level order.
    private readonly string[] SfxKeys = { "settings.off", "settings.sfx.low", "settings.sfx.medium", "settings.sfx.high" };
    // Localization keys of the Progress page's activity names, in PlayerProgress ACT_* order.
    private readonly string[] ActivityKeys = { "progress.activity.exercise", "progress.activity.bag", "progress.activity.reaction", "progress.activity.combo", "progress.activity.slipgate" };
    // Localization keys of the level titles, one per PlayerProgress.LEVELS_PER_TITLE levels as in TitleForLevel.
    private readonly string[] TitleKeys = { "progress.title.rookie", "progress.title.contender", "progress.title.champion", "progress.title.undisputed", "progress.title.legend", "progress.title.halloffamer" };
    // The fixed labels (tab names, captions, the Guide's texts) carry a LocalizedText with their key, put there by
    // Tools > Home Gym > Localize Exercise Menu Labels; only texts that change at runtime are looked up here.

    // The Guide tab: GUIDE_PAGE_COUNT pages of GUIDE_COLUMNS columns, each a title, an image and a short text.
    // Texts are localization keys, set in the Localization prefab's tables.
    public const int GUIDE_PAGE_COUNT = 2;
    public const int GUIDE_COLUMNS = 3;
    // PlayerData flag: the menu has been opened before. The first open shows the Guide; MenuHint shows until it is set.
    public const string KEY_MENU_OPENED = "Tutorial.MenuOpened";

    // Column ids, page by page: what the gym offers, then the three station modes.
    public static string GuideColumnId(int column)
    {
        switch (column)
        {
            case 0: return "bags";
            case 1: return "stations";
            case 2: return "ring";
            case 3: return "reaction";
            case 4: return "combo";
            default: return "dodge";
        }
    }

    // Exercise and group names are keyed by their English name without spaces or dashes.
    // New names fall back to English until their translations are added.
    public static string NameKey(string prefix, string englishName)
    {
        return prefix + englishName.ToLower().Replace(" ", "").Replace("-", "");
    }

    public static string GuidePageKey(int page)
    {
        return "tutorial.page" + page + ".title";
    }

    public static string GuideTitleKey(int column)
    {
        return "tutorial." + GuideColumnId(column) + ".title";
    }

    public static string GuideBodyKey(int column)
    {
        return "tutorial." + GuideColumnId(column) + ".body";
    }

    [Header("Menu Stick Hold")]
    [SerializeField] private float holdToToggleSeconds = 0.5f;
    [Range(0.1f, 1f)]
    [SerializeField] private float stickDownThreshold = 0.7f;

    [Header("Desktop")]
    [SerializeField] private KeyCode desktopToggleKey = KeyCode.B;

    [Header("Hold Indicator")]
    [SerializeField] private GameObject holdIndicator;
    [SerializeField] private Image holdIndicatorFill;
    [Tooltip("Seconds the stick must be held before the indicator appears, so quick flicks don't flash it.")]
    [SerializeField] private float holdIndicatorDelay = 0.15f;
    [SerializeField] private Vector3 holdIndicatorOffset = new Vector3(0f, 0.08f, 0f);

    [Header("Deck")]
    [Tooltip("Pivot at the centre of the main panel.")]
    [SerializeField] private Transform deck;
    [SerializeField] private Transform deckBody;
    [Tooltip("The threshold tuning panel, a separate canvas to the right of the main panel; shown only to supporters.")]
    [SerializeField] private Transform tuneDeck;
    [Tooltip("Horizontal distance from the head to the panel centre when it opens.")]
    [SerializeField] private float menuDistance = 0.45f;
    [Tooltip("How far below eye level the panel centre opens.")]
    [SerializeField] private float menuDrop = 0.12f;
    [Tooltip("Desktop has no arms to reach with, so the panel opens further away to fit the screen.")]
    [SerializeField] private float desktopMenuDistance = 0.8f;
    [SerializeField] private float desktopMenuDrop = 0.05f;
    [Tooltip("The deck stays where it was opened; it closes once the head moves this far away from it.")]
    [SerializeField] private float autoCloseDistance = 1.5f;
    [SerializeField] private float unfoldSeconds = 0.22f;

    [Header("Fingertip")]
    [SerializeField] private float fingerRadius = 0.008f;
    [Tooltip("Distance past the distal index joint to the fingertip.")]
    [SerializeField] private float fingerTipExtension = 0.018f;

    [Header("Audio")]
    [SerializeField] private SfxSource clickSound;
    [SerializeField] private AudioClip openClip;
    [SerializeField] private AudioClip closeClip;
    [SerializeField] private SfxSource repSound;

    [Header("Tabs")]
    [Tooltip("The tab strip across the top. Each tab's pad argument is its TAB_* index, which picks its label and page.")]
    [SerializeField] private MenuPad[] tabPads;

    [Header("Train Page")]
    [Tooltip("Parent of the sidebar and the details; shown only on the Train tab.")]
    [SerializeField] private GameObject trainPage;

    [Header("Train Sidebar")]
    [SerializeField] private MenuPad[] listPads;
    [Tooltip("Sticky button at the top of the sidebar, back from a group's exercises to the groups.")]
    [SerializeField] private MenuPad groupBackPad;
    [Tooltip("Shown in place of the back button while the groups are listed.")]
    [SerializeField] private TextMeshProUGUI sidebarCaption;

    [Header("Train Details")]
    [Tooltip("Right side: the selected exercise with its start button and live count.")]
    [SerializeField] private GameObject detailPage;
    [Tooltip("Shown on the right while no exercise is selected.")]
    [SerializeField] private GameObject detailEmpty;
    [SerializeField] private TextMeshProUGUI nameLabel;
    [SerializeField] private TextMeshProUGUI infoLabel;
    [SerializeField] private MenuPad startPad;
    [SerializeField] private MenuPad finishPad;
    [Tooltip("Optional: measures the standing height again. Shown while the exercise is not being calibrated; the calibration is otherwise kept until the player leaves.")]
    [SerializeField] private MenuPad recalibratePad;
    [SerializeField] private TextMeshProUGUI countLabel;
    [SerializeField] private TextMeshProUGUI unitLabel;
    [SerializeField] private TextMeshProUGUI bestLabel;
    [SerializeField] private TextMeshProUGUI statusLabel;

    [Header("Rest Timer and Sets")]
    [SerializeField] private GameObject timerButtons;
    [Tooltip("Each pad's argument is its duration in minutes.")]
    [SerializeField] private MenuPad[] timerPads = new MenuPad[0];
    [SerializeField] private Image timerRing;
    [SerializeField] private TextMeshProUGUI setLabel;
    [Tooltip("Optional sound played when the timer expires or is stopped manually.")]
    [SerializeField] private SfxSource timerStoppedSfx;

    [Header("Settings Page")]
    [SerializeField] private GameObject settingsPage;
    [Tooltip("Toggles in SETTING_* order: Exercise HUD, Rep sound, Haptics, Autofinish.")]
    [SerializeField] private MenuPad[] settingPads;
    [Tooltip("Caption of the Autofinish toggle; its text is the settings.autofinish key.")]
    [SerializeField] private TextMeshProUGUI autofinishCaptionLabel;
    [Tooltip("One toggle per language (LocalizationManager table order); pads beyond the language count stay hidden.")]
    [SerializeField] private MenuPad[] languagePads;
    [SerializeField] private TextMeshProUGUI languageCaptionLabel;
    [Tooltip("SFX volume toggles in order Off, Low, Medium, High.")]
    [SerializeField] private MenuPad[] sfxPads;
    [SerializeField] private TextMeshProUGUI sfxCaptionLabel;

    [Header("Progress Page")]
    [Tooltip("Level, title and XP bar on the left; today's XP per activity (PlayerProgress ACT_* order) on the right.")]
    [SerializeField] private GameObject progressPage;
    [SerializeField] private TextMeshProUGUI levelLabel;
    [SerializeField] private TextMeshProUGUI titleLabel;
    [Tooltip("Left-pivoted bar fill, scaled along x by the progress through the current level.")]
    [SerializeField] private RectTransform xpBarFill;
    [SerializeField] private TextMeshProUGUI xpLabel;
    [SerializeField] private TextMeshProUGUI nextLevelLabel;
    [SerializeField] private TextMeshProUGUI totalXpLabel;
    [SerializeField] private TextMeshProUGUI dailyHeaderLabel;
    [Tooltip("Per activity, in PlayerProgress ACT_* order.")]
    [SerializeField] private TextMeshProUGUI[] activityNameLabels;
    [SerializeField] private TextMeshProUGUI[] activityValueLabels;
    [Tooltip("Left-pivoted bar fills, scaled along x by the share of the daily cap already earned.")]
    [SerializeField] private RectTransform[] activityBarFills;
    [Tooltip("Seconds between re-reads of the progress while the tab is shown (bag hits and station runs land meanwhile).")]
    [SerializeField] private float progressRefreshSeconds = 1f;


    [Header("Guide Page")]
    [SerializeField] private GameObject guidePage;
    [Tooltip("One root per guide page, each holding its three columns.")]
    [SerializeField] private GameObject[] guidePages;
    [Tooltip("Per page: its heading.")]
    [SerializeField] private TextMeshProUGUI[] guidePageLabels;
    [Tooltip("Per column, page by page (GuideColumnId order).")]
    [SerializeField] private TextMeshProUGUI[] guideTitleLabels;
    [SerializeField] private TextMeshProUGUI[] guideBodyLabels;
    [SerializeField] private MenuPad guideBackPad;
    [SerializeField] private MenuPad guideNextPad;
    [SerializeField] private TextMeshProUGUI guidePageNumber;

    [Header("Threshold Tuning")]
    [Tooltip("Only supporters get the tuning deck. Falls back to the scene object named 'Supporters'.")]
    [SerializeField] private Supporters supporters;
    [Tooltip("Per parameter: minus pad then plus pad.")]
    [SerializeField] private MenuPad[] tunePads;
    [SerializeField] private TextMeshProUGUI[] tuneLabels;

    private bool _menuOpen;
    private RingArenaSession ringSession;
    private bool _initialized;
    private bool _stickDown;
    private float _holdTimer;
    private bool _holdConsumed;

    private int _tab = TAB_TRAIN;
    private string[] _exerciseGroups;
    private string _selectedGroup = "";
    private int[] _slotExercise;
    private int _lastTrackerState = -1;
    private int _lastRepCount = -1;
    private int _lastExercise = -2;
    private int _lastTuneExercise = -2;
    private bool _timerRunning;
    private float _timerEndTime;
    private float _timerDuration;
    private int _setExercise = ExerciseTracker.EXERCISE_NONE;
    private int _completedSets;
    // Session-only snapshot: browsing calls SelectExercise, which clears the tracker's live counts.
    private float _lastSessionCount;

    private MenuPad[] _pads;
    private int _padArg;
    private float _unfold;
    private bool _interactive;
    private float _recoil;
    private bool _snapNextFrame;
    private Vector3 _anchorPos;
    private Quaternion _anchorRot = Quaternion.identity;

    private bool _hudOn = true;
    private bool _repSoundOn = true;
    private bool _hapticsOn = true;
    private GameSettings gameSettings;
    private bool _restored;

    private float _progressRefreshTimer;

    private bool _supportersLookedUp;
    private bool _supporterResolved;
    private bool _isSupporter;

    // Scene objects, looked up by name on first use (this object lives in a player-object prefab).
    private MenuHint menuHint;
    private LocalizationManager localization;
    private int _guidePage;

    // Train and Settings texts from the Localization tables, re-read only when the language changes (RefreshTexts).
    // Without the manager the English fallbacks stay up.
    private int _textLanguage = -1;
    private string[] _exerciseNames;
    private string[] _groupNames;
    private string _txtHold = "HOLD";
    private string _txtReps = "REPS";
    private string _txtOn = "ON";
    private string _txtOff = "OFF";
    // Live session texts; {0} is the count or the (lowercased) exercise name.
    private string _txtGetReady = "GET READY";
    private string _txtTime = "TIME";
    private string _txtBest = "BEST {0}";
    private string _txtStandStill = "Stand tall and still";
    private string _txtPressStart = "Press START when ready";
    private string _txtGo = "Go!";
    private string _txtHolding = "Holding {0}";
    private string _txtGetInto = "Get into {0} position";
    private string[] _sfxNames = { "OFF", "LOW", "MEDIUM", "HIGH" };
    // Progress texts, the activity names in PlayerProgress ACT_* order.
    private string[] _activityNames = { "EXERCISES", "PUNCH BAGS", "REACTION", "COMBO", "SLIP GATE" };
    private string _txtProgressUnavailable = "PROGRESS UNAVAILABLE";
    private string _txtTodayXp = "TODAY'S XP";
    private string _txtMaxLevel = "MAX LEVEL";
    private string _txtTotalXp = "TOTAL {0} XP";
    private string _txtToLevel = "{0} XP TO LV {1}";
    private string _txtLeft = "{0} LEFT";
    private string _txtCapped = "CAPPED";
    // Translated level titles in TitleKeys order; null entries fall back to PlayerProgress.TitleForLevel.
    private string[] _titleNames = new string[6];
    private bool _menuOpenedBefore;

    private ExerciseScores scores;
    private PlayerProgress progress;
    private ExerciseTracker tracker;
    private ExerciseHud hud;

    void Start()
    {
        _menuOpen = false;
        _unfold = 0f;
        if (deck != null) deck.gameObject.SetActive(false);
        SetHoldIndicatorVisible(false);
        CollectPads();
        GameObject ring = GameObject.Find("RingArenaSession");
        if (ring != null) ringSession = ring.GetComponent<RingArenaSession>();
    }

    private void CollectPads()
    {
        // The tuning panel's Reset is a nested MenuButton, separate from the twelve +/- pads.
        // Bind it once here so both its pointer click and finger probe use the reset event,
        // even if the duplicated button still has its original Recalibrate event serialized.
        MenuPad tuneResetPad = null;
        if (tuneDeck != null)
        {
            MenuPad[] deckPads = tuneDeck.GetComponentsInChildren<MenuPad>(true);
            for (int i = 0; i < deckPads.Length; i++)
            {
                if (deckPads[i].gameObject.name != "Reset") continue;
                tuneResetPad = deckPads[i];
                tuneResetPad.menu = this;
                tuneResetPad.eventName = "_OnTuneReset";
                tuneResetPad.SetLabel("RESET");
                break;
            }
        }
        int count = tabPads.Length + 9 + listPads.Length + settingPads.Length + languagePads.Length + sfxPads.Length + tunePads.Length + timerPads.Length;
        if (tuneResetPad != null) count++;
        _pads = new MenuPad[count];
        int n = 0;
        for (int i = 0; i < tabPads.Length; i++) _pads[n++] = tabPads[i];
        _pads[n++] = startPad;
        _pads[n++] = finishPad;
        _pads[n++] = recalibratePad;
        _pads[n++] = groupBackPad;
        _pads[n++] = guideBackPad;
        _pads[n++] = guideNextPad;
        for (int i = 0; i < listPads.Length; i++) _pads[n++] = listPads[i];
        for (int i = 0; i < settingPads.Length; i++) _pads[n++] = settingPads[i];
        for (int i = 0; i < languagePads.Length; i++) _pads[n++] = languagePads[i];
        for (int i = 0; i < sfxPads.Length; i++) _pads[n++] = sfxPads[i];
        for (int i = 0; i < tunePads.Length; i++) _pads[n++] = tunePads[i];
        if (tuneResetPad != null) _pads[n++] = tuneResetPad;
        for (int i = 0; i < timerPads.Length; i++)
        {
            _pads[n++] = timerPads[i];
            if (timerPads[i] != null) timerPads[i].SetLabel(timerPads[i].argument + " MIN");
        }
    }

    // Deferred until first open: the tracker is a sibling player object whose Start
    // (which registers the exercises) is not guaranteed to have run before ours.
    private bool EnsureInitialized()
    {
        if (_initialized) return true;
        VRCPlayerApi player = Networking.LocalPlayer;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            if (tracker == null) tracker = objects[i].GetComponentInChildren<ExerciseTracker>();
            if (scores == null) scores = objects[i].GetComponentInChildren<ExerciseScores>();
            if (hud == null) hud = objects[i].GetComponentInChildren<ExerciseHud>();
        }
        if (tracker == null) return false;
        CacheExerciseGroups();
        _slotExercise = new int[listPads.Length];
        ApplySettings();
        _initialized = true;
        return true;
    }

    private void CacheExerciseGroups()
    {
        int count = tracker.GetAvailableExerciseCount();
        string[] groups = new string[count];
        int groupCount = 0;
        for (int i = 0; i < count; i++)
        {
            string group = tracker.GetExerciseGroup(tracker.GetAvailableExercise(i));
            bool exists = false;
            for (int g = 0; g < groupCount; g++)
            {
                if (groups[g] == group)
                {
                    exists = true;
                    break;
                }
            }
            if (!exists) groups[groupCount++] = group;
        }

        _exerciseGroups = new string[groupCount];
        _groupNames = new string[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            _exerciseGroups[i] = groups[i];
            _groupNames[i] = groups[i];
        }
        _exerciseNames = new string[ExerciseTracker.EXERCISE_COUNT];
        for (int i = 0; i < _exerciseNames.Length; i++) _exerciseNames[i] = tracker.GetExerciseName(i);
    }

    void Update()
    {
        if (!Networking.IsOwner(gameObject)) return;
        // A menu already open when entering the arena must not cover room setup.
        if (ringSession != null && ringSession.IsActive() && _menuOpen)
        {
            CloseMenu();
            _unfold = 0f;
            _interactive = false;
            if (deck != null) deck.gameObject.SetActive(false);
        }
        UpdateHoldGesture();
        UpdateDesktopKey();

        if (tracker == null) return;
        UpdateTimer();
        UpdateAutofinish();
        if (!_menuOpen) return;

        if (ResolveSupporterStatus())
        {
            RefreshPage();
            return;
        }

        if (_tab == TAB_PROGRESS)
        {
            _progressRefreshTimer -= Time.deltaTime;
            if (_progressRefreshTimer <= 0f)
            {
                _progressRefreshTimer = progressRefreshSeconds;
                RefreshProgress();
            }
        }

        int state = tracker.GetCurrentState();
        int reps = tracker.GetRepCount();
        int exercise = tracker.GetSelectedExercise();
        if (state != _lastTrackerState || reps != _lastRepCount || exercise != _lastExercise)
        {
            _lastTrackerState = state;
            _lastRepCount = reps;
            _lastExercise = exercise;
            RefreshPage();
        }
        else if (_timerRunning || state == ExerciseTracker.STATE_CALIBRATING
                 || (state == ExerciseTracker.STATE_TRACKING && tracker.IsHoldExercise(exercise)))
        {
            UpdateSessionText();
        }
    }

    public override void PostLateUpdate()
    {
        if (!Networking.IsOwner(gameObject) || deck == null) return;
        if (!_menuOpen && _unfold <= 0f) return;

        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        float dt = Time.deltaTime;

        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 leftTip = GetFingertip(player, false);
        Vector3 rightTip = GetFingertip(player, true);

        if (_snapNextFrame && PlaceInFront(head)) _snapNextFrame = false;
        if (_menuOpen && (head.position - _anchorPos).sqrMagnitude > autoCloseDistance * autoCloseDistance) CloseMenu();

        HoldPlace(head, leftTip, rightTip, dt);
        UpdateUnfold(dt);
        UpdatePads(leftTip, rightTip, dt);
    }

    // Opens level with the view direction (ignoring head pitch), a little below the eyes, turned to face the head.
    private bool PlaceInFront(VRCPlayerApi.TrackingData head)
    {
        Vector3 forward = head.rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = head.rotation * Vector3.up;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) return false;
        forward.Normalize();

        bool vr = Networking.LocalPlayer.IsUserInVR();
        Vector3 anchor = head.position + forward * (vr ? menuDistance : desktopMenuDistance)
                         + Vector3.down * (vr ? menuDrop : desktopMenuDrop);
        _anchorRot = Quaternion.LookRotation(anchor - head.position, Vector3.up);
        _anchorPos = anchor;
        return true;
    }

    private void HoldPlace(VRCPlayerApi.TrackingData head, Vector3 leftTip, Vector3 rightTip, float dt)
    {
        _recoil = Mathf.MoveTowards(_recoil, 0f, dt * 8f);
        deck.SetPositionAndRotation(_anchorPos + _anchorRot * Vector3.forward * (_recoil * 0.004f), _anchorRot);
    }

    private void UpdateUnfold(float dt)
    {
        float target = _menuOpen ? 1f : 0f;
        _unfold = Mathf.MoveTowards(_unfold, target, dt / Mathf.Max(0.01f, unfoldSeconds));

        if (_unfold <= 0f)
        {
            if (deck.gameObject.activeSelf) deck.gameObject.SetActive(false);
            return;
        }
        if (!deck.gameObject.activeSelf) deck.gameObject.SetActive(true);

        if (deckBody != null)
        {
            float rise = target > 0f ? EaseOutBack(_unfold) : _unfold * _unfold;
            deckBody.localScale = new Vector3(Mathf.Lerp(0.55f, 1f, _unfold), Mathf.Max(0.001f, rise), 1f);
        }
    }

    private void UpdatePads(Vector3 leftTip, Vector3 rightTip, float dt)
    {
        bool interactive = _menuOpen && _unfold >= 1f;
        if (interactive != _interactive)
        {
            _interactive = interactive;
            for (int i = 0; i < _pads.Length; i++)
            {
                if (_pads[i] != null) _pads[i].Idle(dt);
            }
        }
        if (!interactive) return;

        // Desktop avatars' hands don't follow the player's intent, so only the mouse presses pads there.
        if (!Networking.LocalPlayer.IsUserInVR())
        {
            for (int i = 0; i < _pads.Length; i++)
            {
                if (_pads[i] != null && _pads[i].gameObject.activeInHierarchy) _pads[i].Idle(dt);
            }
            return;
        }

        MenuPad pressed = null;
        for (int i = 0; i < _pads.Length; i++)
        {
            MenuPad pad = _pads[i];
            if (pad == null || !pad.gameObject.activeInHierarchy) continue;
            if (pad.Probe(leftTip, rightTip, fingerRadius, dt) && pressed == null) pressed = pad;
        }
        if (pressed != null) OnPadPressed(pressed, true, pressed.pressedByRight);
    }

    private Vector3 GetFingertip(VRCPlayerApi player, bool right)
    {
        Vector3 distal = player.GetBonePosition(right ? HumanBodyBones.RightIndexDistal : HumanBodyBones.LeftIndexDistal);
        if (distal == Vector3.zero)
        {
            // Avatars without finger bones: approximate the fingertip ahead of the controller.
            VRCPlayerApi.TrackingData hand = player.GetTrackingData(right
                ? VRCPlayerApi.TrackingDataType.RightHand
                : VRCPlayerApi.TrackingDataType.LeftHand);
            return hand.position + hand.rotation * new Vector3(0f, 0f, 0.07f);
        }
        Vector3 middle = player.GetBonePosition(right ? HumanBodyBones.RightIndexIntermediate : HumanBodyBones.LeftIndexIntermediate);
        Vector3 dir = distal - middle;
        if (middle == Vector3.zero || dir.sqrMagnitude < 0.000001f) return distal;
        return distal + dir.normalized * fingerTipExtension;
    }

    // Called by a pad's UI Button when the VRChat pointer clicks it.
    public void PointerPress(MenuPad pad)
    {
        if (!Networking.IsOwner(gameObject) || !_interactive || pad == null) return;
        pad.Flash();
        OnPadPressed(pad, false, false);
    }

    private void OnPadPressed(MenuPad pad, bool byFinger, bool rightHand)
    {
        if (clickSound != null) clickSound.Play();
        if (_hapticsOn && byFinger)
        {
            Networking.LocalPlayer.PlayHapticEventInHand(
                rightHand ? VRC_Pickup.PickupHand.Right : VRC_Pickup.PickupHand.Left, 0.06f, 0.7f, 180f);
        }
        _recoil = 1f;
        _padArg = pad.argument;
        SendCustomEvent(pad.eventName);
    }

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float t = x - 1f;
        return 1f + c3 * t * t * t + c1 * t * t;
    }

    // ── Menu stick hold (hold right stick down) ─────────────────────────

    public override void InputLookVertical(float value, UdonInputEventArgs args)
    {
        if (!Networking.IsOwner(gameObject)) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null || !player.IsUserInVR()) return;
        _stickDown = value < -stickDownThreshold;
    }

    private void UpdateHoldGesture()
    {
        if (!_stickDown)
        {
            _holdTimer = 0f;
            _holdConsumed = false;
            SetHoldIndicatorVisible(false);
            return;
        }
        if (_holdConsumed) return;

        _holdTimer += Time.deltaTime;
        if (_holdTimer < holdToToggleSeconds)
        {
            UpdateHoldIndicator();
            return;
        }

        _holdConsumed = true;
        SetHoldIndicatorVisible(false);
        ToggleMenu();
    }

    private void ToggleMenu()
    {
        if (ringSession != null && ringSession.IsActive())
        {
            ringSession._TogglePauseMenu();
            return;
        }
        if (_menuOpen) CloseMenu();
        else OpenMenu();
    }

    // ── Desktop key ──────────────────────────────────────────────────

    private void UpdateDesktopKey()
    {
        if (!Input.GetKeyDown(desktopToggleKey)) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || player.IsUserInVR()) return;
        ToggleMenu();
    }

    private void UpdateHoldIndicator()
    {
        if (holdIndicator == null || _holdTimer < holdIndicatorDelay)
        {
            SetHoldIndicatorVisible(false);
            return;
        }

        VRCPlayerApi player = Networking.LocalPlayer;
        Vector3 hand = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position + holdIndicatorOffset;
        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 toHand = hand - head;
        if (toHand.sqrMagnitude > 0.0001f)
        {
            holdIndicator.transform.SetPositionAndRotation(hand, Quaternion.LookRotation(toHand, Vector3.up));
        }

        if (holdIndicatorFill != null)
        {
            holdIndicatorFill.fillAmount = Mathf.InverseLerp(holdIndicatorDelay, holdToToggleSeconds, _holdTimer);
        }
        SetHoldIndicatorVisible(true);
    }

    private void SetHoldIndicatorVisible(bool visible)
    {
        if (holdIndicator != null && holdIndicator.activeSelf != visible) holdIndicator.SetActive(visible);
    }

    private void OpenMenu()
    {
        if (!EnsureInitialized()) return;
        _menuOpen = true;
        _snapNextFrame = true;
        _lastTrackerState = -1;
        _lastExercise = -2;
        // Reopen on the group of the exercise still selected, so the sidebar shows it.
        int selected = tracker.GetSelectedExercise();
        if (_selectedGroup == "" && selected != ExerciseTracker.EXERCISE_NONE) _selectedGroup = tracker.GetExerciseGroup(selected);
        // The very first open shows what there is to do here.
        if (!_menuOpenedBefore)
        {
            _menuOpenedBefore = true;
            _tab = TAB_GUIDE;
            _guidePage = 0;
            if (_restored) PlayerData.SetBool(KEY_MENU_OPENED, true);
        }
        if (FindMenuHint()) menuHint.MarkOpened();
        RefreshPage();
        if (clickSound != null) clickSound.PlayClip(openClip);
        Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 0.5f, 150f);
    }

    private void CloseMenu()
    {
        if (_menuOpen && clickSound != null) clickSound.PlayClip(closeClip);
        _menuOpen = false;
    }

    // ── Pad events (dispatched by OnPadPressed) ──────────────────────

    public void _OnTab()
    {
        _tab = _padArg;
        RefreshPage();
    }

    public void _OnListPad()
    {
        if (_selectedGroup == "")
        {
            if (_padArg < _exerciseGroups.Length) _selectedGroup = _exerciseGroups[_padArg];
        }
        else
        {
            int exercise = _slotExercise[_padArg];
            // Pressing the exercise already shown keeps a running session going.
            if (exercise >= 0 && exercise != tracker.GetSelectedExercise()) tracker.SelectExercise(exercise);
        }
        RefreshPage();
    }

    public void _OnGroupBack()
    {
        _selectedGroup = "";
        RefreshPage();
    }

    public void _OnStart()
    {
        if (tracker == null) return;
        if (_timerRunning)
        {
            StopTimer();
            return;
        }
        if (tracker.GetCurrentState() != ExerciseTracker.STATE_IDLE) return;
        PrepareExerciseSession();
        tracker.ResetReps();
        tracker.BeginExercise();
        RefreshPage();
    }

    public void _OnRecalibrate()
    {
        if (tracker == null || _timerRunning) return;
        PrepareExerciseSession();
        tracker.ResetReps();
        tracker.Recalibrate();
        RefreshPage();
    }

    public void _OnTimer()
    {
        if (tracker == null || _timerRunning || _padArg <= 0) return;
        if (tracker.GetSelectedExercise() == ExerciseTracker.EXERCISE_NONE
            || tracker.GetCurrentState() != ExerciseTracker.STATE_IDLE) return;
        _timerDuration = _padArg * 60f;
        _timerEndTime = Time.time + _timerDuration;
        _timerRunning = true;
        RefreshPage();
    }

    private void UpdateTimer()
    {
        if (_timerRunning && Time.time >= _timerEndTime) StopTimer();
    }

    private void StopTimer()
    {
        if (!_timerRunning) return;
        _timerRunning = false;
        if (timerStoppedSfx != null) timerStoppedSfx.Play();
        RefreshPage();
    }

    // Only starting a different exercise replaces the previous exercise's session history.
    private void PrepareExerciseSession()
    {
        int exercise = tracker.GetSelectedExercise();
        if (exercise == _setExercise) return;
        _setExercise = exercise;
        _completedSets = 0;
        _lastSessionCount = 0f;
    }

    // Finishes the running exercise once the player has done no rep / hold for AUTOFINISH_SECONDS after starting it.
    private void UpdateAutofinish()
    {
        if (tracker.GetCurrentState() != ExerciseTracker.STATE_TRACKING) return;
        if (tracker.GetSecondsSinceActivity() < AUTOFINISH_SECONDS) return;
        FindGameSettings();
        if (gameSettings == null || !gameSettings.GetAutofinish()) return;
        _OnFinish();
    }

    public void _OnFinish()
    {
        if (tracker == null || _timerRunning || tracker.GetCurrentState() == ExerciseTracker.STATE_IDLE) return;
        bool tracking = tracker.GetCurrentState() == ExerciseTracker.STATE_TRACKING;
        tracker.StopTracking();
        int exercise = tracker.GetSelectedExercise();
        int score = tracker.IsHoldExercise(exercise)
            ? Mathf.FloorToInt(tracker.GetHoldTime())
            : tracker.GetRepCount();
        // Cancelling calibration or an empty session is not a completed set.
        if (tracking)
        {
            _lastSessionCount = tracker.IsHoldExercise(exercise) ? tracker.GetHoldTime() : tracker.GetRepCount();
            if (score > 0) _completedSets++;
        }
        if (scores != null && exercise != ExerciseTracker.EXERCISE_NONE)
        {
            scores.SetExerciseScore(exercise, score);
        }
        ReportProgress(exercise);
        RefreshPage();
    }

    private void ReportProgress(int exercise)
    {
        if (exercise == ExerciseTracker.EXERCISE_NONE) return;
        if (!FindProgress()) return;
        if (tracker.IsHoldExercise(exercise)) progress.ReportExerciseSet(exercise, 0, tracker.GetHoldTime());
        else progress.ReportExerciseSet(exercise, tracker.GetRepCount(), 0f);
    }

    public void _OnSettingPad()
    {
        switch (_padArg)
        {
            case SETTING_HUD: _hudOn = !_hudOn; break;
            case SETTING_REP_SOUND: _repSoundOn = !_repSoundOn; break;
            case SETTING_HAPTICS: _hapticsOn = !_hapticsOn; break;
            case SETTING_AUTOFINISH:
                FindGameSettings();
                if (gameSettings != null) gameSettings.SetAutofinish(!gameSettings.GetAutofinish());
                break;
        }
        ApplySettings();
        SaveSettings();
        RefreshPage();
    }

    public void _OnLanguagePad()
    {
        FindLocalization();
        if (localization == null) return;
        localization.SetLanguage(_padArg);
        RefreshPage();
    }

    public void _OnSfxPad()
    {
        FindGameSettings();
        if (gameSettings == null) return;
        gameSettings.SetSfxLevel(_padArg);
        RefreshPage();
    }

    public void _OnGuideBack()
    {
        if (_guidePage > 0) _guidePage--;
        RefreshGuide();
    }

    public void _OnGuideNext()
    {
        if (_guidePage < GUIDE_PAGE_COUNT - 1) _guidePage++;
        RefreshGuide();
    }

    public void _OnTunePad()
    {
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExerciseTracker.EXERCISE_NONE) return;
        int param = _padArg / 2;
        float direction = _padArg % 2 == 0 ? -1f : 1f;
        bool ratio = param < 2;
        float value = GetTuneValue(exercise, param) + direction * (ratio ? 0.01f : 5f);
        value = ratio ? Mathf.Clamp(value, 0f, 2f) : Mathf.Clamp(value, ExerciseTracker.MIN_PITCH, 80f);
        SetTuneValue(exercise, param, value);
        RefreshTune(exercise);
    }

    public void _OnTuneReset()
    {
        if (!EnsureInitialized()) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExerciseTracker.EXERCISE_NONE) return;
        tracker.ResetExerciseTuning(exercise);
        RefreshTune(exercise);
    }

    // ── Page Refresh ─────────────────────────────────────────────────

    private void RefreshPage()
    {
        if (tracker == null) return;
        RefreshTexts();
        int state = tracker.GetCurrentState();
        int exercise = tracker.GetSelectedExercise();
        bool train = _tab == TAB_TRAIN;
        bool none = exercise == ExerciseTracker.EXERCISE_NONE;

        for (int i = 0; i < tabPads.Length; i++) if (tabPads[i] != null) SetLatched(tabPads[i], tabPads[i].argument == _tab);
        SetActive(trainPage, train);
        SetActive(detailPage, train && !none);
        SetActive(detailEmpty, train && none);
        SetActive(progressPage, _tab == TAB_PROGRESS);
        SetActive(settingsPage, _tab == TAB_SETTINGS);
        SetActive(guidePage, _tab == TAB_GUIDE);

        bool tune = train && !none && IsLocalSupporter();
        if (tuneDeck != null) SetActive(tuneDeck.gameObject, tune);
        if (tune && exercise != _lastTuneExercise)
        {
            _lastTuneExercise = exercise;
            RefreshTune(exercise);
        }

        if (_tab == TAB_SETTINGS)
        {
            RefreshSettingPads();
            return;
        }
        if (_tab == TAB_GUIDE)
        {
            RefreshGuide();
            return;
        }
        if (_tab == TAB_PROGRESS)
        {
            _progressRefreshTimer = progressRefreshSeconds;
            RefreshProgress();
            return;
        }
        if (!train) return;
        RefreshListPads(exercise);
        if (none) return;

        SetText(nameLabel, _exerciseNames[exercise].ToUpper());
        SetText(infoLabel, GetGroupName(tracker.GetExerciseGroup(exercise)).ToUpper() + "  //  "
                           + (tracker.IsHoldExercise(exercise) ? _txtHold : _txtReps));
        SetActive(startPad.gameObject, state == ExerciseTracker.STATE_IDLE);
        startPad.SetLabel(_timerRunning ? "Stop" : "START");
        SetActive(finishPad.gameObject, state != ExerciseTracker.STATE_IDLE);
        if (recalibratePad != null) SetActive(recalibratePad.gameObject, tracker.HasCalibration() && !_timerRunning && state == ExerciseTracker.STATE_IDLE);
        SetActive(timerButtons, !_timerRunning && state == ExerciseTracker.STATE_IDLE);
        if (setLabel != null)
        {
            SetActive(setLabel.gameObject, exercise == _setExercise && _completedSets > 0);
            SetText(setLabel, "Set " + _completedSets);
        }
        UpdateSessionText();
    }

    // The sidebar lists the muscle groups, or the chosen group's exercises under the sticky back button.
    private void RefreshListPads(int selectedExercise)
    {
        for (int i = 0; i < listPads.Length; i++) _slotExercise[i] = ExerciseTracker.EXERCISE_NONE;
        bool inGroup = _selectedGroup != "";
        if (groupBackPad != null)
        {
            SetActive(groupBackPad.gameObject, inGroup);
            if (inGroup) groupBackPad.SetLabel("< " + GetGroupName(_selectedGroup).ToUpper());
        }
        if (sidebarCaption != null) SetActive(sidebarCaption.gameObject, !inGroup);

        if (!inGroup)
        {
            for (int i = 0; i < listPads.Length; i++)
            {
                bool used = i < _exerciseGroups.Length;
                SetActive(listPads[i].gameObject, used);
                SetLatched(listPads[i], false);
                if (used) listPads[i].SetLabel(_groupNames[i]);
            }
            return;
        }

        int slot = 0;
        for (int i = 0; i < tracker.GetAvailableExerciseCount() && slot < listPads.Length; i++)
        {
            int e = tracker.GetAvailableExercise(i);
            if (tracker.GetExerciseGroup(e) != _selectedGroup) continue;
            _slotExercise[slot] = e;
            listPads[slot].SetLabel(_exerciseNames[e]);
            SetActive(listPads[slot].gameObject, true);
            SetLatched(listPads[slot], e == selectedExercise);
            slot++;
        }
        for (; slot < listPads.Length; slot++) SetActive(listPads[slot].gameObject, false);
    }

    private void RefreshSettingPads()
    {
        SetToggle(settingPads[SETTING_HUD], _hudOn);
        SetToggle(settingPads[SETTING_REP_SOUND], _repSoundOn);
        SetToggle(settingPads[SETTING_HAPTICS], _hapticsOn);

        FindGameSettings();
        // The fourth toggle is Autofinish; off unless the player turned it on.
        if (settingPads.Length > SETTING_AUTOFINISH)
        {
            SetToggle(settingPads[SETTING_AUTOFINISH], gameSettings != null && gameSettings.GetAutofinish());
            if (autofinishCaptionLabel != null)
            {
                SetActive(autofinishCaptionLabel.gameObject, true);
                SetText(autofinishCaptionLabel, TranslateOr("settings.autofinish", "AUTOFINISH"));
            }
        }
        int sfxLevel = gameSettings != null ? gameSettings.GetSfxLevel() : -1;
        for (int i = 0; i < sfxPads.Length && i < _sfxNames.Length; i++)
        {
            sfxPads[i].SetLabel(_sfxNames[i]);
            SetLatched(sfxPads[i], i == sfxLevel);
        }

        FindLocalization();
        int languages = localization != null ? localization.LanguageCount : 0;
        int current = localization != null ? localization.CurrentLanguage : -1;
        for (int i = 0; i < languagePads.Length; i++)
        {
            bool shown = i < languages;
            SetActive(languagePads[i].gameObject, shown);
            if (!shown) continue;
            languagePads[i].SetLabel(localization.GetLanguageName(i));
            SetLatched(languagePads[i], i == current);
        }
    }

    // ── Guide ────────────────────────────────────────────────────────

    // Shows the current page with BACK / NEXT as far as there are pages. The page texts are LocalizedText labels.
    private void RefreshGuide()
    {
        if (guidePages != null)
        {
            for (int i = 0; i < guidePages.Length; i++) SetActive(guidePages[i], i == _guidePage);
        }
        if (guideBackPad != null) SetActive(guideBackPad.gameObject, _guidePage > 0);
        if (guideNextPad != null) SetActive(guideNextPad.gameObject, _guidePage < GUIDE_PAGE_COUNT - 1);
        SetText(guidePageNumber, (_guidePage + 1) + " / " + GUIDE_PAGE_COUNT);
    }

    private string Translate(string key)
    {
        return localization != null ? localization.GetText(key) : key;
    }

    // As Translate, but keeps the English text for keys the tables don't have (e.g. an exercise added since).
    private string TranslateOr(string key, string fallback)
    {
        string text = Translate(key);
        return text == key ? fallback : text;
    }

    // Re-reads the texts the menu builds at runtime (exercise and group names, Train, Settings and Progress
    // values) when the language has changed since the last time.
    private void RefreshTexts()
    {
        if (_exerciseNames == null) return;
        FindLocalization();
        if (localization == null) return;
        int language = localization.CurrentLanguage;
        if (language == _textLanguage) return;
        _textLanguage = language;

        for (int i = 0; i < _exerciseNames.Length; i++)
        {
            string english = tracker.GetExerciseName(i);
            _exerciseNames[i] = TranslateOr(NameKey("exercise.", english), english);
        }
        for (int i = 0; i < _groupNames.Length; i++)
        {
            _groupNames[i] = TranslateOr(NameKey("group.", _exerciseGroups[i]), _exerciseGroups[i]);
        }
        _txtHold = Translate("exercise.hold");
        _txtReps = Translate("exercise.reps");
        _txtOn = Translate("settings.on");
        _txtOff = Translate("settings.off");
        _txtGetReady = Translate("exercise.getready");
        _txtTime = Translate("exercise.time");
        _txtBest = Translate("exercise.best");
        _txtStandStill = Translate("exercise.standstill");
        _txtPressStart = Translate("exercise.pressstart");
        if (recalibratePad != null) recalibratePad.SetLabel(TranslateOr("exercise.recalibrate", "RECALIBRATE"));
        _txtGo = Translate("exercise.go");
        _txtHolding = Translate("exercise.holding");
        _txtGetInto = Translate("exercise.getinto");
        for (int i = 0; i < _sfxNames.Length && i < SfxKeys.Length; i++) _sfxNames[i] = Translate(SfxKeys[i]);
        for (int i = 0; i < _activityNames.Length && i < ActivityKeys.Length; i++) _activityNames[i] = TranslateOr(ActivityKeys[i], _activityNames[i]);
        _txtProgressUnavailable = TranslateOr("progress.unavailable", _txtProgressUnavailable);
        _txtTodayXp = TranslateOr("progress.todayxp", _txtTodayXp);
        _txtMaxLevel = TranslateOr("progress.maxlevel", _txtMaxLevel);
        _txtTotalXp = TranslateOr("progress.totalxp", _txtTotalXp);
        _txtToLevel = TranslateOr("progress.tolevel", _txtToLevel);
        _txtLeft = TranslateOr("progress.left", _txtLeft);
        _txtCapped = TranslateOr("progress.capped", _txtCapped);
        for (int i = 0; i < _titleNames.Length && i < TitleKeys.Length; i++)
            _titleNames[i] = TranslateOr(TitleKeys[i], PlayerProgress.TitleForLevel(i * PlayerProgress.LEVELS_PER_TITLE));
    }

    // The shown name of one of the tracker's (English) exercise groups.
    private string GetGroupName(string group)
    {
        for (int i = 0; i < _exerciseGroups.Length; i++)
        {
            if (_exerciseGroups[i] == group) return _groupNames[i];
        }
        return group;
    }

    private void FindLocalization()
    {
        if (localization != null) return;
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
    }

    private bool FindMenuHint()
    {
        if (menuHint != null) return true;
        GameObject found = GameObject.Find(MenuHint.ObjectName);
        if (found != null) menuHint = found.GetComponent<MenuHint>();
        return menuHint != null;
    }

    private void UpdateSessionText()
    {
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExerciseTracker.EXERCISE_NONE) return;
        int state = tracker.GetCurrentState();
        bool hold = tracker.IsHoldExercise(exercise);

        if (timerRing != null)
        {
            timerRing.type = _timerRunning ? Image.Type.Filled : Image.Type.Simple;
            timerRing.fillMethod = Image.FillMethod.Radial360;
            timerRing.fillOrigin = (int)Image.Origin360.Top;
            // Counter-clockwise remaining fill makes the emptied sector advance clockwise.
            timerRing.fillClockwise = false;
            timerRing.fillAmount = _timerRunning ? Mathf.Clamp01((_timerEndTime - Time.time) / _timerDuration) : 1f;
        }

        if (_timerRunning)
        {
            SetText(countLabel, FormatTime(Mathf.CeilToInt(Mathf.Max(0f, _timerEndTime - Time.time))));
            SetText(unitLabel, "REST");
            SetText(statusLabel, "Stop the timer to start an exercise");
        }
        else if (state == ExerciseTracker.STATE_CALIBRATING)
        {
            SetText(countLabel, Mathf.CeilToInt(tracker.GetRemainingCalibrationTime()).ToString());
            SetText(unitLabel, _txtGetReady);
            SetText(statusLabel, _txtStandStill);
        }
        else
        {
            float count = state == ExerciseTracker.STATE_IDLE && exercise == _setExercise
                ? _lastSessionCount
                : (hold ? tracker.GetHoldTime() : tracker.GetRepCount());
            SetText(countLabel, hold ? FormatTime(count) : Mathf.FloorToInt(count).ToString());
            SetText(unitLabel, hold ? _txtTime : _txtReps);
            SetText(statusLabel, GetStatusText(state, exercise, hold));
        }

        if (scores == null)
        {
            SetText(bestLabel, "");
            return;
        }
        int best = scores.GetExerciseScore(exercise);
        SetText(bestLabel, _txtBest.Replace("{0}", hold ? FormatTime(best) : best.ToString()));
    }

    private string GetStatusText(int state, int exercise, bool hold)
    {
        if (state == ExerciseTracker.STATE_IDLE) return _txtPressStart;
        if (!hold) return _txtGo;
        string name = _exerciseNames[exercise].ToLower();
        return (tracker.GetIsInHoldPosition() ? _txtHolding : _txtGetInto).Replace("{0}", name);
    }

    // ── Progress ─────────────────────────────────────────────────────

    // PlayerProgress is one scene object found by name; absent in scenes without it.
    private bool FindProgress()
    {
        if (progress != null) return true;
        GameObject go = GameObject.Find(PlayerProgress.ObjectName);
        if (go != null) progress = (PlayerProgress)go.GetComponent(typeof(UdonBehaviour));
        return progress != null;
    }

    private void RefreshProgress()
    {
        if (progressPage == null) return;
        if (!FindProgress())
        {
            SetText(levelLabel, "-");
            SetText(titleLabel, "");
            SetText(xpLabel, _txtProgressUnavailable);
            SetText(nextLevelLabel, "");
            SetText(totalXpLabel, "");
            SetText(dailyHeaderLabel, _txtTodayXp);
            SetBar(xpBarFill, 0f);
            for (int i = 0; i < PlayerProgress.ACT_COUNT; i++) SetActivityRow(i, "", 0f);
            return;
        }

        int level = progress.GetLevel();
        int into = progress.GetXpIntoLevel();
        int needed = progress.GetXpToNextLevel();
        SetText(levelLabel, level.ToString());
        SetText(titleLabel, GetTitle(level).ToUpper());
        if (level >= PlayerProgress.MAX_LEVEL)
        {
            SetText(xpLabel, _txtMaxLevel);
            SetText(nextLevelLabel, "");
            SetBar(xpBarFill, 1f);
        }
        else
        {
            SetText(xpLabel, into + " / " + needed + " XP");
            SetText(nextLevelLabel, _txtToLevel.Replace("{0}", (needed - into).ToString()).Replace("{1}", (level + 1).ToString()));
            SetBar(xpBarFill, needed > 0 ? (float)into / needed : 0f);
        }
        SetText(totalXpLabel, _txtTotalXp.Replace("{0}", progress.GetXp().ToString()));

        SetText(dailyHeaderLabel, _txtTodayXp);
        for (int i = 0; i < PlayerProgress.ACT_COUNT; i++)
        {
            int earned = progress.GetDailyXp(i);
            int cap = progress.GetDailyXpCap(i);
            int left = Mathf.Max(0, cap - earned);
            string value = earned + " / " + cap + "  -  " + (left > 0 ? _txtLeft.Replace("{0}", left.ToString()) : _txtCapped);
            SetActivityRow(i, value, cap > 0 ? (float)earned / cap : 0f);
        }
    }

    private void SetActivityRow(int activity, string value, float fraction)
    {
        if (activityNameLabels != null && activity < activityNameLabels.Length)
            SetText(activityNameLabels[activity], GetActivityName(activity));
        if (activityValueLabels != null && activity < activityValueLabels.Length)
            SetText(activityValueLabels[activity], value);
        if (activityBarFills != null && activity < activityBarFills.Length)
            SetBar(activityBarFills[activity], fraction);
    }

    private string GetActivityName(int activity)
    {
        if (activity >= 0 && activity < _activityNames.Length) return _activityNames[activity];
        return "ACTIVITY " + activity;
    }

    // The level's title in the current language; titles step every LEVELS_PER_TITLE levels and the last one stays.
    private string GetTitle(int level)
    {
        int index = Mathf.Clamp(level / PlayerProgress.LEVELS_PER_TITLE, 0, _titleNames.Length - 1);
        string title = _titleNames[index];
        return title != null ? title : PlayerProgress.TitleForLevel(level);
    }

    private void SetBar(RectTransform fill, float fraction)
    {
        if (fill == null) return;
        Vector3 scale = new Vector3(Mathf.Clamp01(fraction), 1f, 1f);
        if (fill.localScale != scale) fill.localScale = scale;
    }

    // ── Threshold Tuning ─────────────────────────────────────────────

    private void RefreshTune(int exercise)
    {
        if (tuneLabels == null) return;
        for (int i = 0; i < TUNE_COUNT && i < tuneLabels.Length; i++)
        {
            float v = GetTuneValue(exercise, i);
            SetText(tuneLabels[i], GetTuneName(i) + "  " + (i < 2 ? $"{v:F2}" : $"{v:F0}°"));
        }
    }

    private string GetTuneName(int param)
    {
        switch (param)
        {
            case 0: return "A";
            case 1: return "B";
            case 2: return "Pitch";
            case 3: return "Max P";
            case 4: return "Side";
            default: return "Max Side";
        }
    }

    private float GetTuneValue(int exercise, int param)
    {
        switch (param)
        {
            case 0: return tracker.GetExerciseValueA(exercise);
            case 1: return tracker.GetExerciseValueB(exercise);
            case 2: return tracker.GetExercisePitch(exercise);
            case 3: return tracker.GetExerciseMaxPitch(exercise);
            case 4: return tracker.GetExerciseSidePitch(exercise);
            default: return tracker.GetExerciseSideMaxPitch(exercise);
        }
    }

    private void SetTuneValue(int exercise, int param, float value)
    {
        switch (param)
        {
            case 0: tracker.SetExerciseValueA(exercise, value); break;
            case 1: tracker.SetExerciseValueB(exercise, value); break;
            case 2: tracker.SetExercisePitch(exercise, value); break;
            case 3: tracker.SetExerciseMaxPitch(exercise, value); break;
            case 4: tracker.SetExerciseSidePitch(exercise, value); break;
            default: tracker.SetExerciseSideMaxPitch(exercise, value); break;
        }
    }

    // ── Settings ─────────────────────────────────────────────────────

    private void ApplySettings()
    {
        if (hud != null) hud.SetHudEnabled(_hudOn);
        if (repSound != null)
        {
            AudioSource source = repSound.source;
            if (source == null) source = repSound.GetComponent<AudioSource>();
            if (source != null) source.mute = !_repSoundOn;
        }
    }

    private void FindGameSettings()
    {
        if (gameSettings != null) return;
        GameObject found = GameObject.Find(GameSettings.ObjectPath);
        if (found != null) gameSettings = found.GetComponent<GameSettings>();
    }

    private void SaveSettings()
    {
        // Writing before restore would be overwritten by the restored data anyway.
        if (!_restored) return;
        PlayerData.SetBool("HandMenu.Hud", _hudOn);
        PlayerData.SetBool("HandMenu.RepSound", _repSoundOn);
        PlayerData.SetBool("HandMenu.Haptics", _hapticsOn);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal || !Networking.IsOwner(gameObject)) return;
        _restored = true;
        bool value;
        if (PlayerData.TryGetBool(player, "HandMenu.Hud", out value)) _hudOn = value;
        if (PlayerData.TryGetBool(player, "HandMenu.RepSound", out value)) _repSoundOn = value;
        if (PlayerData.TryGetBool(player, "HandMenu.Haptics", out value)) _hapticsOn = value;
        
        if (PlayerData.TryGetBool(player, KEY_MENU_OPENED, out value) && value) _menuOpenedBefore = true;
        // Opened before the data arrived: remember it now.
        else if (_menuOpenedBefore) PlayerData.SetBool(KEY_MENU_OPENED, true);
        if (_initialized) ApplySettings();
        if (_menuOpen) RefreshPage();
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void SetToggle(MenuPad pad, bool on)
    {
        pad.SetLabel(on ? _txtOn : _txtOff);
        SetLatched(pad, on);
    }

    private void SetLatched(MenuPad pad, bool latched)
    {
        if (pad == null || pad.latched == latched) return;
        pad.latched = latched;
        pad.RefreshLook();
    }

    private void SetActive(GameObject go, bool active)
    {
        if (go != null && go.activeSelf != active) go.SetActive(active);
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }

    private bool IsLocalSupporter()
    {
        ResolveSupporterStatus();
        return _isSupporter;
    }

    // Returns true only on the call that resolves the status, so the caller knows to refresh.
    private bool ResolveSupporterStatus()
    {
        if (_supporterResolved) return false;
        if (supporters == null && !_supportersLookedUp)
        {
            _supportersLookedUp = true;
            GameObject found = GameObject.Find("Supporters");
            if (found != null) supporters = found.GetComponent<Supporters>();
        }
        if (supporters == null || !supporters.IsLoaded()) return false;
        _supporterResolved = true;
        _isSupporter = supporters.IsSupporter(Networking.LocalPlayer);
        return true;
    }

    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.FloorToInt(seconds);
        int mins = totalSeconds / 60;
        int secs = totalSeconds % 60;
        return $"{mins}:{secs:D2}";
    }
}
