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
/// Holding the right stick down, or holding both fists together in front of the body with the palms facing
/// each other and pulling them apart, opens a large panel of push buttons in front of the player, turned to
/// face the head, which then stays fixed in the world where it opened. It can be opened anywhere.
/// Either hand's index fingertip presses the pads, and the VRChat UI pointer can click them too.
/// Bringing both fists back together the same way (or the stick hold) closes it.
/// On desktop the B key opens and closes it, a little further away, and the mouse clicks the pads.
/// </summary>
[AddComponentMenu("HomeGym/Exercise UI")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExcerciseUI : UdonSharpBehaviour
{
    private const int TAB_TRAIN = 0;
    private const int TAB_PROGRESS = 1;
    private const int TAB_QUESTS = 2;
    private const int TAB_SETTINGS = 3;

    private const int SETTING_HUD = 0;
    private const int SETTING_REP_SOUND = 1;
    private const int SETTING_HAPTICS = 2;
    private const int SETTING_TUCK = 3;
    private const int SETTING_COUNT = 4;

    private const int TUNE_COUNT = 6;

    [Header("Menu Gesture")]
    [SerializeField] private float holdToToggleSeconds = 0.5f;
    [Range(0.1f, 1f)]
    [SerializeField] private float stickDownThreshold = 0.7f;

    [Header("Desktop")]
    [SerializeField] private KeyCode desktopToggleKey = KeyCode.B;

    [Header("Fist Gesture")]
    [Tooltip("Wrists closer than this count as fists held together.")]
    [SerializeField] private float fistsTogetherDistance = 0.25f;
    [Tooltip("Wrists further apart than this count as fists pulled apart.")]
    [SerializeField] private float fistsApartDistance = 0.4f;
    [Tooltip("Seconds allowed to go from together to apart (or back) for it to count.")]
    [SerializeField] private float fistGestureWindow = 1f;
    [Tooltip("Minimum cosine between each palm and the direction to the other hand (1 = pointing straight at it).")]
    [Range(0f, 1f)]
    [SerializeField] private float palmFacingDot = 0.5f;
    [Tooltip("Minimum distance of each hand in front of the head.")]
    [SerializeField] private float fistsMinReach = 0.15f;
    [Tooltip("A hand counts as a fist when its middle fingertip is closer to the wrist than this times its knuckle.")]
    [SerializeField] private float fistCurlRatio = 1.15f;

    [Header("Debug")]
    [Tooltip("Log every step of the fist gesture (pose checks, distance phases, toggles) to the console.")]
    [SerializeField] private bool debugGestureLog = false;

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
    [SerializeField] private AudioSource clickSound;
    [SerializeField] private AudioClip openClip;
    [SerializeField] private AudioClip closeClip;
    [SerializeField] private AudioSource repSound;

    [Header("Tabs")]
    [Tooltip("The tab strip across the top, in TAB_* order. Each tab's pad argument is its index.")]
    [SerializeField] private MenuPad[] tabPads;

    [Header("Train Sidebar")]
    [Tooltip("Left column: muscle groups, or the exercises of the chosen group.")]
    [SerializeField] private GameObject sidebar;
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
    [Tooltip("Panel units the details slide right to sit centred while the tuning column is hidden.")]
    [SerializeField] private float detailCenterShift;
    [SerializeField] private TextMeshProUGUI nameLabel;
    [SerializeField] private TextMeshProUGUI infoLabel;
    [SerializeField] private MenuPad startPad;
    [SerializeField] private MenuPad finishPad;
    [SerializeField] private TextMeshProUGUI countLabel;
    [SerializeField] private TextMeshProUGUI unitLabel;
    [SerializeField] private TextMeshProUGUI bestLabel;
    [SerializeField] private TextMeshProUGUI statusLabel;

    [Header("Settings Page")]
    [SerializeField] private GameObject settingsPage;
    [SerializeField] private MenuPad[] settingPads;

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

    [Header("Quests Page")]
    [Tooltip("Quest day streak on the left; today's three daily quests (DailyQuests slots) on the right.")]
    [SerializeField] private GameObject questsPage;
    [SerializeField] private TextMeshProUGUI streakLabel;
    [SerializeField] private TextMeshProUGUI streakUnitLabel;
    [SerializeField] private TextMeshProUGUI streakBonusLabel;
    [SerializeField] private TextMeshProUGUI streakGraceLabel;
    [SerializeField] private TextMeshProUGUI questHeaderLabel;
    [SerializeField] private TextMeshProUGUI questResetLabel;
    [Tooltip("Per quest slot.")]
    [SerializeField] private TextMeshProUGUI[] questCategoryLabels;
    [SerializeField] private TextMeshProUGUI[] questTitleLabels;
    [SerializeField] private TextMeshProUGUI[] questValueLabels;
    [Tooltip("Left-pivoted bar fills, scaled along x by the progress toward each quest's goal.")]
    [SerializeField] private RectTransform[] questBarFills;

    [Header("Threshold Tuning")]
    [Tooltip("Only supporters get the tuning deck. Falls back to the scene object named 'Supporters'.")]
    [SerializeField] private Supporters supporters;
    [Tooltip("Per parameter: minus pad then plus pad.")]
    [SerializeField] private MenuPad[] tunePads;
    [SerializeField] private TextMeshProUGUI[] tuneLabels;

    private bool _menuOpen;
    private bool _initialized;
    private bool _stickDown;
    private float _holdTimer;
    private bool _holdConsumed;

    private bool _leftGrip;
    private bool _rightGrip;
    private bool _fistPose;
    private bool _fistLatched;
    private float _fistsTogetherTime = -100f;
    private float _fistsApartTime = -100f;
    // Per-hand results of the last pose check, index 0 = left, 1 = right.
    private Vector3[] _handPalm = new Vector3[2];
    private bool[] _handHasPalm = new bool[2];
    private int[] _handFail = new int[2];
    private float _facingLeft;
    private float _facingRight;
    private string _lastFistStatus = "";
    private float _lastGap = -1f;
    private int _lastGapPhase = -1;

    private int _tab = TAB_TRAIN;
    private string[] _exerciseGroups;
    private string _selectedGroup = "";
    private int[] _slotExercise;
    private int _lastTrackerState = -1;
    private int _lastRepCount = -1;
    private int _lastExercise = -2;
    private int _lastTuneExercise = -2;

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
    private bool _restored;

    private float _progressRefreshTimer;

    private bool _supportersLookedUp;
    private bool _supporterResolved;
    private bool _isSupporter;

    private ExerciseScores scores;
    private PlayerProgress progress;
    private DailyQuests quests;
    private ExcerciseTracker tracker;
    private ExerciseHud hud;

    void Start()
    {
        _menuOpen = false;
        _unfold = 0f;
        if (deck != null) deck.gameObject.SetActive(false);
        SetHoldIndicatorVisible(false);
        CollectPads();
    }

    private void CollectPads()
    {
        int count = tabPads.Length + 3 + listPads.Length + settingPads.Length + tunePads.Length;
        _pads = new MenuPad[count];
        int n = 0;
        for (int i = 0; i < tabPads.Length; i++) _pads[n++] = tabPads[i];
        _pads[n++] = startPad;
        _pads[n++] = finishPad;
        _pads[n++] = groupBackPad;
        for (int i = 0; i < listPads.Length; i++) _pads[n++] = listPads[i];
        for (int i = 0; i < settingPads.Length; i++) _pads[n++] = settingPads[i];
        for (int i = 0; i < tunePads.Length; i++) _pads[n++] = tunePads[i];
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
            if (tracker == null) tracker = objects[i].GetComponentInChildren<ExcerciseTracker>();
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
        int count = ExcerciseTracker.EXERCISE_COUNT;
        string[] groups = new string[count];
        int groupCount = 0;
        for (int i = 0; i < count; i++)
        {
            string group = tracker.GetExerciseGroup(i);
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
        for (int i = 0; i < groupCount; i++) _exerciseGroups[i] = groups[i];
    }

    void Update()
    {
        if (!Networking.IsOwner(gameObject)) return;
        UpdateHoldGesture();
        UpdateFistGesture();
        UpdateDesktopKey();

        if (!_menuOpen || tracker == null) return;

        if (ResolveSupporterStatus())
        {
            RefreshPage();
            return;
        }

        if (_tab == TAB_PROGRESS || _tab == TAB_QUESTS)
        {
            _progressRefreshTimer -= Time.deltaTime;
            if (_progressRefreshTimer <= 0f)
            {
                _progressRefreshTimer = progressRefreshSeconds;
                if (_tab == TAB_QUESTS) RefreshQuests();
                else RefreshProgress();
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
        else if (state == ExcerciseTracker.STATE_CALIBRATING
                 || (state == ExcerciseTracker.STATE_TRACKING && tracker.IsHoldExercise(exercise)))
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
        // Squeezing both fists for the close gesture can pull the trigger while the pointer is over a pad.
        if (!Networking.IsOwner(gameObject) || !_interactive || pad == null || _fistPose) return;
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

    // ── Workout Area (called by WorkoutArea triggers) ────────────────
    // The menu opens anywhere now; these stay so existing WorkoutArea volumes keep compiling and working.

    public void EnterWorkoutArea()
    {
    }

    public void ExitWorkoutArea()
    {
    }

    // ── Menu Gesture (hold right stick down) ─────────────────────────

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

    // ── Menu Gesture (fists together, palms forward, pull apart / push together) ──

    public override void InputGrab(bool value, UdonInputEventArgs args)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (args.handType == HandType.LEFT) _leftGrip = value;
        else _rightGrip = value;
    }

    // Records when the fists were last seen together and last seen apart; going from one to the other within
    // the window toggles the menu: together → apart opens it, apart → together closes it.
    private void UpdateFistGesture()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        bool inVr = Utilities.IsValid(player) && player.IsUserInVR();
        _fistPose = inVr && IsFistPose(player);
        if (debugGestureLog && inVr) LogFistPose();
        if (!_fistPose)
        {
            if (_fistLatched) GestureLog("fist pose released: re-armed");
            _fistLatched = false;
            _fistsTogetherTime = -100f;
            _fistsApartTime = -100f;
            _lastGapPhase = -1;
            return;
        }
        // After a toggle the fists have to open (or leave the pose) before the gesture can fire again.
        if (_fistLatched) return;

        float now = Time.time;
        float gap = Vector3.Distance(
            player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position,
            player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position);
        int phase = gap < fistsTogetherDistance ? 0 : (gap > fistsApartDistance ? 2 : 1);
        if (debugGestureLog && phase != _lastGapPhase)
        {
            string[] names = { "together", "between", "apart" };
            GestureLog("wrist gap " + Fmt(gap) + "m -> " + names[phase]
                       + " (together < " + Fmt(fistsTogetherDistance) + ", apart > " + Fmt(fistsApartDistance)
                       + ", menu " + (_menuOpen ? "open" : "closed") + ")");
        }
        _lastGapPhase = phase;

        if (phase == 0)
        {
            if (_menuOpen && now - _fistsApartTime <= fistGestureWindow)
            {
                FireFistGesture(player, "fists pushed together within " + Fmt(fistGestureWindow) + "s of apart");
                return;
            }
            if (now - _fistsTogetherTime > fistGestureWindow)
            {
                PulseBothHands(player, 0.04f, 0.3f);
                GestureLog("fists together: starting window of " + Fmt(fistGestureWindow) + "s");
            }
            _fistsTogetherTime = now;
        }
        else if (phase == 2)
        {
            if (!_menuOpen && now - _fistsTogetherTime <= fistGestureWindow)
            {
                FireFistGesture(player, "fists pulled apart within " + Fmt(fistGestureWindow) + "s of together");
                return;
            }
            _fistsApartTime = now;
        }
    }

    private void FireFistGesture(VRCPlayerApi player, string reason)
    {
        _fistLatched = true;
        _fistsTogetherTime = -100f;
        _fistsApartTime = -100f;
        GestureLog("TOGGLE (" + reason + ", wrist gap " + Fmt(Vector3.Distance(
            player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position,
            player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position)) + "m)");
        ToggleMenu();
        PulseBothHands(player, 0.15f, 0.6f);
    }

    // ── Gesture debug logging (enable with the Debug Gesture Log checkbox) ──

    private void GestureLog(string message)
    {
        if (debugGestureLog) Debug.Log("[ExcerciseUI gesture] " + message);
    }

    private string Fmt(float value)
    {
        return (Mathf.Round(value * 100f) / 100f) + "";
    }

    // Logs the per-hand pose checks only when they change, so the console is not flooded every frame.
    private void LogFistPose()
    {
        string status = "L[" + HandStatus(0) + "] R[" + HandStatus(1) + "]";
        if (status == _lastFistStatus) return;
        _lastFistStatus = status;
        GestureLog("pose " + status + " facing L=" + Fmt(_facingLeft) + " R=" + Fmt(_facingRight)
                   + " -> " + (_fistPose ? "FIST POSE" : "no fist pose"));
    }

    private string HandStatus(int h)
    {
        if (_handFail[h] == 1) return "too close to head";
        if (_handFail[h] == 2) return "not curled (grip not held)";
        if (_handFail[h] == 3) return "palm direction unreadable";
        return "fist ok" + (_handHasPalm[h] ? "" : " (no finger bones, palm skipped)");
    }

    private bool IsFistPose(VRCPlayerApi player)
    {
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 forward = head.rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) return false;
        forward.Normalize();

        bool leftFist = CheckFistHand(player, 0, _leftGrip, head.position, forward);
        bool rightFist = CheckFistHand(player, 1, _rightGrip, head.position, forward);
        _facingLeft = 0f;
        _facingRight = 0f;
        if (!leftFist || !rightFist) return false;

        // Both palms must face the other hand: each palm normal points at the opposite wrist.
        Vector3 leftWrist = player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        Vector3 rightWrist = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        Vector3 leftToRight = rightWrist - leftWrist;
        if (leftToRight.sqrMagnitude < 0.0001f) return false;
        leftToRight.Normalize();

        bool leftFaces = !_handHasPalm[0] || Vector3.Dot(_handPalm[0], leftToRight) >= palmFacingDot;
        bool rightFaces = !_handHasPalm[1] || Vector3.Dot(_handPalm[1], -leftToRight) >= palmFacingDot;
        if (_handHasPalm[0]) _facingLeft = Vector3.Dot(_handPalm[0], leftToRight);
        if (_handHasPalm[1]) _facingRight = Vector3.Dot(_handPalm[1], -leftToRight);
        return leftFaces && rightFaces;
    }

    // Fills _handFail[h] (0 = ok, 1 = too close to head, 2 = not curled, 3 = palm unreadable) and _handPalm[h].
    private bool CheckFistHand(VRCPlayerApi player, int h, bool grip, Vector3 headPos, Vector3 forward)
    {
        bool right = h == 1;
        _handHasPalm[h] = false;
        _handPalm[h] = Vector3.zero;
        _handFail[h] = 0;
        Vector3 wrist = player.GetTrackingData(right
            ? VRCPlayerApi.TrackingDataType.RightHand
            : VRCPlayerApi.TrackingDataType.LeftHand).position;
        if (Vector3.Dot(wrist - headPos, forward) < fistsMinReach)
        {
            _handFail[h] = 1;
            return false;
        }

        Vector3 hand = player.GetBonePosition(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        Vector3 index = player.GetBonePosition(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
        Vector3 middle = player.GetBonePosition(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
        Vector3 little = player.GetBonePosition(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
        Vector3 tip = player.GetBonePosition(right ? HumanBodyBones.RightMiddleDistal : HumanBodyBones.LeftMiddleDistal);
        bool hasFingers = hand != Vector3.zero && index != Vector3.zero && middle != Vector3.zero
                          && little != Vector3.zero && tip != Vector3.zero;

        // Without finger bones only the grip button can say it is a fist, and the palm can't be checked.
        if (!hasFingers)
        {
            if (!grip) _handFail[h] = 2;
            return grip;
        }

        bool curled = (tip - hand).sqrMagnitude < (middle - hand).sqrMagnitude * fistCurlRatio * fistCurlRatio;
        if (!grip && !curled)
        {
            _handFail[h] = 2;
            return false;
        }

        // Palm normal from the knuckle line: fingers run along hand→middle, index→little runs across the knuckles.
        Vector3 along = middle - hand;
        Vector3 across = index - little;
        Vector3 palm = right ? Vector3.Cross(along, across) : Vector3.Cross(across, along);
        if (palm.sqrMagnitude < 0.0000001f)
        {
            _handFail[h] = 3;
            return false;
        }
        _handPalm[h] = palm.normalized;
        _handHasPalm[h] = true;
        return true;
    }

    private void PulseBothHands(VRCPlayerApi player, float duration, float amplitude)
    {
        player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, duration, amplitude, 150f);
        player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, duration, amplitude, 150f);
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
        if (_selectedGroup == "" && selected != ExcerciseTracker.EXERCISE_NONE) _selectedGroup = tracker.GetExerciseGroup(selected);
        RefreshPage();
        if (clickSound != null && openClip != null) clickSound.PlayOneShot(openClip);
        Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 0.5f, 150f);
    }

    private void CloseMenu()
    {
        if (_menuOpen && clickSound != null && closeClip != null) clickSound.PlayOneShot(closeClip);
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
        tracker.ResetReps();
        tracker.Recalibrate();
        RefreshPage();
    }

    public void _OnFinish()
    {
        tracker.StopTracking();
        int exercise = tracker.GetSelectedExercise();
        int score = tracker.IsHoldExercise(exercise)
            ? Mathf.FloorToInt(tracker.GetHoldTime())
            : tracker.GetRepCount();
        if (scores != null && exercise != ExcerciseTracker.EXERCISE_NONE)
        {
            scores.SetExerciseScore(exercise, score);
        }
        ReportProgress(exercise);
        RefreshPage();
    }

    private void ReportProgress(int exercise)
    {
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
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
        }
        ApplySettings();
        SaveSettings();
        RefreshPage();
    }

    public void _OnTunePad()
    {
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
        int param = _padArg / 2;
        float direction = _padArg % 2 == 0 ? -1f : 1f;
        bool ratio = param < 2;
        float value = GetTuneValue(exercise, param) + direction * (ratio ? 0.01f : 5f);
        value = ratio ? Mathf.Clamp(value, 0f, 2f) : Mathf.Clamp(value, ExcerciseTracker.MIN_PITCH, 60f);
        SetTuneValue(exercise, param, value);
        RefreshTune(exercise);
    }

    // ── Page Refresh ─────────────────────────────────────────────────

    private void RefreshPage()
    {
        if (tracker == null) return;
        int state = tracker.GetCurrentState();
        int exercise = tracker.GetSelectedExercise();
        bool train = _tab == TAB_TRAIN;
        bool none = exercise == ExcerciseTracker.EXERCISE_NONE;

        for (int i = 0; i < tabPads.Length; i++) SetLatched(tabPads[i], i == _tab);
        SetActive(sidebar, train);
        SetActive(detailPage, train && !none);
        SetActive(detailEmpty, train && none);
        SetActive(progressPage, _tab == TAB_PROGRESS);
        SetActive(questsPage, _tab == TAB_QUESTS);
        SetActive(settingsPage, _tab == TAB_SETTINGS);

        bool tune = train && !none && IsLocalSupporter();
        if (tuneDeck != null) SetActive(tuneDeck.gameObject, tune);
        if (detailPage != null)
        {
            Vector3 p = detailPage.transform.localPosition;
            p.x = tune ? 0f : detailCenterShift;
            detailPage.transform.localPosition = p;
        }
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
        if (_tab == TAB_PROGRESS)
        {
            _progressRefreshTimer = progressRefreshSeconds;
            RefreshProgress();
            return;
        }
        if (_tab == TAB_QUESTS)
        {
            _progressRefreshTimer = progressRefreshSeconds;
            RefreshQuests();
            return;
        }
        if (!train) return;
        RefreshListPads(exercise);
        if (none) return;

        SetText(nameLabel, tracker.GetExerciseName(exercise).ToUpper());
        SetText(infoLabel, tracker.GetExerciseGroup(exercise).ToUpper() + "  //  " + (tracker.IsHoldExercise(exercise) ? "HOLD" : "REPS"));
        SetActive(startPad.gameObject, state == ExcerciseTracker.STATE_IDLE);
        SetActive(finishPad.gameObject, state != ExcerciseTracker.STATE_IDLE);
        UpdateSessionText();
    }

    // The sidebar lists the muscle groups, or the chosen group's exercises under the sticky back button.
    private void RefreshListPads(int selectedExercise)
    {
        for (int i = 0; i < listPads.Length; i++) _slotExercise[i] = ExcerciseTracker.EXERCISE_NONE;
        bool inGroup = _selectedGroup != "";
        if (groupBackPad != null)
        {
            SetActive(groupBackPad.gameObject, inGroup);
            if (inGroup) groupBackPad.SetLabel("< " + _selectedGroup.ToUpper());
        }
        if (sidebarCaption != null) SetActive(sidebarCaption.gameObject, !inGroup);

        if (!inGroup)
        {
            for (int i = 0; i < listPads.Length; i++)
            {
                bool used = i < _exerciseGroups.Length;
                SetActive(listPads[i].gameObject, used);
                SetLatched(listPads[i], false);
                if (used) listPads[i].SetLabel(_exerciseGroups[i]);
            }
            return;
        }

        int slot = 0;
        for (int e = 0; e < ExcerciseTracker.EXERCISE_COUNT && slot < listPads.Length; e++)
        {
            if (tracker.GetExerciseGroup(e) != _selectedGroup) continue;
            _slotExercise[slot] = e;
            listPads[slot].SetLabel(tracker.GetExerciseName(e));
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
        // The look-away tuck was removed; keep its leftover pad out of sight.
        SetActive(settingPads[SETTING_TUCK].gameObject, false);
    }

    private void UpdateSessionText()
    {
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
        int state = tracker.GetCurrentState();
        bool hold = tracker.IsHoldExercise(exercise);

        if (state == ExcerciseTracker.STATE_CALIBRATING)
        {
            SetText(countLabel, Mathf.CeilToInt(tracker.GetRemainingCalibrationTime()).ToString());
            SetText(unitLabel, "GET READY");
            SetText(statusLabel, "Stand tall and still");
        }
        else
        {
            SetText(countLabel, hold ? FormatTime(tracker.GetHoldTime()) : tracker.GetRepCount().ToString());
            SetText(unitLabel, hold ? "TIME" : "REPS");
            SetText(statusLabel, GetStatusText(state, exercise, hold));
        }

        if (scores == null)
        {
            SetText(bestLabel, "");
            return;
        }
        int best = scores.GetExerciseScore(exercise);
        SetText(bestLabel, hold ? "BEST " + FormatTime(best) : "BEST " + best);
    }

    private string GetStatusText(int state, int exercise, bool hold)
    {
        if (state == ExcerciseTracker.STATE_IDLE) return "Press START when ready";
        if (!hold) return "Go!";
        string name = tracker.GetExerciseName(exercise).ToLower();
        return tracker.GetIsInHoldPosition() ? "Holding " + name : "Get into " + name + " position";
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
            SetText(xpLabel, "PROGRESS UNAVAILABLE");
            SetText(nextLevelLabel, "");
            SetText(totalXpLabel, "");
            SetText(dailyHeaderLabel, "TODAY'S XP");
            SetBar(xpBarFill, 0f);
            for (int i = 0; i < PlayerProgress.ACT_COUNT; i++) SetActivityRow(i, "", 0f);
            return;
        }

        int level = progress.GetLevel();
        int into = progress.GetXpIntoLevel();
        int needed = progress.GetXpToNextLevel();
        SetText(levelLabel, level.ToString());
        SetText(titleLabel, PlayerProgress.TitleForLevel(level).ToUpper());
        if (level >= PlayerProgress.MAX_LEVEL)
        {
            SetText(xpLabel, "MAX LEVEL");
            SetText(nextLevelLabel, "");
            SetBar(xpBarFill, 1f);
        }
        else
        {
            SetText(xpLabel, into + " / " + needed + " XP");
            SetText(nextLevelLabel, (needed - into) + " XP TO LV " + (level + 1));
            SetBar(xpBarFill, needed > 0 ? (float)into / needed : 0f);
        }
        SetText(totalXpLabel, "TOTAL " + progress.GetXp() + " XP");

        SetText(dailyHeaderLabel, "TODAY'S XP");
        for (int i = 0; i < PlayerProgress.ACT_COUNT; i++)
        {
            int earned = progress.GetDailyXp(i);
            int cap = progress.GetDailyXpCap(i);
            int left = Mathf.Max(0, cap - earned);
            string value = earned + " / " + cap + "  -  " + (left > 0 ? left + " LEFT" : "CAPPED");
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
        switch (activity)
        {
            case PlayerProgress.ACT_EXERCISE: return "EXERCISES";
            case PlayerProgress.ACT_BAG: return "PUNCH BAGS";
            case PlayerProgress.ACT_STATION + PlayerProgress.MODE_REACTION: return "REACTION";
            case PlayerProgress.ACT_STATION + PlayerProgress.MODE_COMBO: return "COMBO";
            case PlayerProgress.ACT_STATION + PlayerProgress.MODE_SLIP_GATE: return "SLIP GATE";
            default: return "ACTIVITY " + activity;
        }
    }

    // ── Quests ───────────────────────────────────────────────────────

    // DailyQuests hangs off PlayerProgress (its quests field).
    private bool FindQuests()
    {
        if (quests != null) return true;
        if (!FindProgress()) return false;
        quests = progress.quests;
        return quests != null;
    }

    private void RefreshQuests()
    {
        if (questsPage == null) return;
        bool ready = FindQuests() && quests.IsReady();
        if (!ready)
        {
            SetText(streakLabel, "-");
            SetText(streakUnitLabel, "DAY STREAK");
            SetText(streakBonusLabel, "");
            SetText(streakGraceLabel, "");
            SetText(questHeaderLabel, "DAILY QUESTS");
            SetText(questResetLabel, quests == null ? "QUESTS UNAVAILABLE" : "LOADING...");
            for (int i = 0; i < DailyQuests.SLOT_COUNT; i++) SetQuestRow(i, "", "", "", 0f);
            return;
        }

        int streak = quests.GetStreak();
        SetText(streakLabel, streak.ToString());
        SetText(streakUnitLabel, streak == 1 ? "DAY STREAK" : "DAYS STREAK");
        SetText(streakBonusLabel, quests.GetBonusText());
        SetText(streakGraceLabel, quests.GetGraceText());
        SetText(questHeaderLabel, "DAILY QUESTS  " + quests.GetDoneCount() + "/" + DailyQuests.SLOT_COUNT);
        SetText(questResetLabel, quests.GetResetText());
        for (int i = 0; i < DailyQuests.SLOT_COUNT; i++)
        {
            SetQuestRow(i, quests.GetCategoryName(i), quests.GetTitle(i).ToUpper(), quests.GetProgressText(i), quests.GetFraction(i));
        }
    }

    private void SetQuestRow(int slot, string category, string title, string value, float fraction)
    {
        if (questCategoryLabels != null && slot < questCategoryLabels.Length) SetText(questCategoryLabels[slot], category);
        if (questTitleLabels != null && slot < questTitleLabels.Length) SetText(questTitleLabels[slot], title);
        if (questValueLabels != null && slot < questValueLabels.Length) SetText(questValueLabels[slot], value);
        if (questBarFills != null && slot < questBarFills.Length) SetBar(questBarFills[slot], fraction);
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
        if (repSound != null) repSound.mute = !_repSoundOn;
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
        if (_initialized) ApplySettings();
        if (_menuOpen) RefreshPage();
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void SetToggle(MenuPad pad, bool on)
    {
        pad.SetLabel(on ? "ON" : "OFF");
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
