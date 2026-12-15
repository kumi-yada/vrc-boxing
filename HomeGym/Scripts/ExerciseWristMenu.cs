using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

/// <summary>
/// Quick access menu on the left wrist while an exercise is running (lives under a VRCPlayerObject; only the owner's
/// copy is ever shown). It shows while the player looks at their left hand held palm up, VR only, and can be turned
/// off in the menu's settings ("Exercise Wrist Menu").
/// It holds a break timer set on a watch-like dial (drag the right fingertip around it, or point at it with the
/// VRChat pointer), a set counter that counts a set each time a break starts, and FINISH for the running exercise.
/// The right index fingertip presses its pads, as on the big menu.
/// The break timer and the set counter live here; the exercise menu (ExcerciseUI) shows and drives the same ones
/// through the public methods below, so both always agree.
/// </summary>
[AddComponentMenu("HomeGym/Exercise Wrist Menu")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExerciseWristMenu : UdonSharpBehaviour
{
    // PlayerData keys. The enabled flag is toggled on the menu's settings page (ExcerciseUI), which shares the key.
    public const string KEY_ENABLED = "HandMenu.WristMenu";
    public const string KEY_BREAK_SECONDS = "HandMenu.BreakSeconds";
    private const string KEY_HAPTICS = "HandMenu.Haptics";

    [Header("Panel")]
    [Tooltip("Placed over the left palm each frame; shown only while the gesture holds.")]
    [SerializeField] private Transform panel;
    [Tooltip("Scaled as the panel pops open.")]
    [SerializeField] private Transform panelBody;
    [Tooltip("Canvas units per metre (the canvas is scaled down to physical size).")]
    [SerializeField] private float localUnitsPerMeter = 666.67f;
    [SerializeField] private float popSeconds = 0.12f;

    [Header("Wrist Gesture")]
    [Tooltip("How far above the palm the panel floats (metres).")]
    [SerializeField] private float palmHover = 0.07f;
    [Tooltip("Palm normal against the direction to the head: dot needed to show, and to stay shown.")]
    [SerializeField] private float showFacing = 0.35f;
    [SerializeField] private float hideFacing = 0.1f;
    [Tooltip("View direction against the direction to the hand: dot needed to show, and to stay shown.")]
    [SerializeField] private float showGaze = 0.6f;
    [SerializeField] private float hideGaze = 0.4f;
    [Tooltip("Seconds the gesture must hold before the panel shows, and must be lost before it hides.")]
    [SerializeField] private float showDelay = 0.12f;
    [SerializeField] private float hideDelay = 0.35f;
    [Tooltip("The hand further than this from the head (metres) never shows the panel.")]
    [SerializeField] private float maxHandDistance = 0.8f;

    [Header("Fingertip")]
    [SerializeField] private float fingerRadius = 0.008f;
    [SerializeField] private float fingerTipExtension = 0.018f;

    [Header("Pads")]
    [SerializeField] private MenuPad breakPad;
    [SerializeField] private MenuPad setMinusPad;
    [SerializeField] private MenuPad setPlusPad;
    [SerializeField] private MenuPad finishPad;
    [Tooltip("Invisible pointer targets around the dial, clockwise from the top; segment i sets (i + 1) / count of the dial.")]
    [SerializeField] private MenuPad[] dialSegments;

    [Header("Labels")]
    [SerializeField] private TextMeshProUGUI exerciseLabel;
    [SerializeField] private TextMeshProUGUI countLabel;
    [SerializeField] private TextMeshProUGUI timeLabel;
    [SerializeField] private TextMeshProUGUI timeCaption;
    [SerializeField] private TextMeshProUGUI setLabel;

    [Header("Dial")]
    [Tooltip("Centre of the dial; finger positions are read in its space.")]
    [SerializeField] private RectTransform dial;
    [Tooltip("Radial fill showing the break length, or the time left while the break runs.")]
    [SerializeField] private Image dialFill;
    [Tooltip("Turned about the dial centre so its child knob sits at the end of the fill.")]
    [SerializeField] private RectTransform knobPivot;
    [Tooltip("Band of the dial the fingertip drags along, in canvas units from the centre.")]
    [SerializeField] private float dialInnerRadius = 9f;
    [SerializeField] private float dialOuterRadius = 28f;
    [Tooltip("How far in front of (and behind) the dial face the fingertip may be to turn it, in metres.")]
    [SerializeField] private float dialReach = 0.025f;
    [Tooltip("A full turn of the dial.")]
    [SerializeField] private int dialMaxSeconds = 180;
    [SerializeField] private int dialStepSeconds = 5;
    [SerializeField] private int defaultBreakSeconds = 60;

    [Header("Colours")]
    [SerializeField] private Color dialIdleColor = new Color(0.3f, 0.9f, 1f, 0.75f);
    [SerializeField] private Color dialRunningColor = new Color(0.3f, 1f, 0.65f, 0.85f);

    [Header("Audio")]
    [SerializeField] private SfxSource clickSound;
    [Tooltip("Played as the panel shows; left empty, showing it only buzzes the left hand.")]
    [SerializeField] private AudioClip openClip;
    [SerializeField] private AudioClip breakStartClip;
    [Tooltip("Played on each of the last seconds of a break.")]
    [SerializeField] private AudioClip countdownClip;
    [SerializeField] private int countdownSeconds = 3;
    [SerializeField] private AudioClip breakEndClip;

    // The wrist menu is switched off for now: it never shows, whatever the saved setting says.
    private const bool WRIST_MENU_AVAILABLE = false;
    private bool _enabled = true;
    private bool _haptics = true;
    private bool _restored;

    private ExcerciseTracker tracker;
    private ExcerciseUI menu;

    private MenuPad[] _pads;
    private int _padArg;

    private bool _shown;
    private float _gestureTimer;
    // Debug logging: why the panel is not showing (logged when it changes) and the gesture values (throttled).
    private const string LOG = "[WristMenu] ";
    private string _lastBlock = "";
    private float _nextGestureLog;
    private float _pop;
    private bool _interactive;

    private int _breakSeconds;
    private bool _breakRunning;
    private float _breakEnd;
    private int _lastCountdown;
    private bool _dialDragging;
    // Set while a dial turns; saved once it has rested a moment rather than on every step.
    private bool _breakDirty;
    private float _lastDialTurn;

    private int _sets = 1;
    // The exercise whose set counter this is: the last one started. Only one set count is active at a time.
    private int _startedExercise = ExcerciseTracker.EXERCISE_NONE;
    private int _lastState = -1;
    private int _lastExercise = -2;

    // Texts come from the Localization tables (keys "wristmenu.*"), re-read only when the language changes, as
    // ExcerciseUI does, so each player's copy doesn't register its own listener and the panel doesn't look keys up
    // every frame. Without the manager the English fallbacks stay up.
    private LocalizationManager localization;
    private int _textLanguage = -1;
    private string _txtGetReady = "GET READY";
    private string _txtReps = "{0}  REPS";
    private string _txtHold = "{0}  HOLD";
    private string _txtBreak = "BREAK";
    private string _txtRest = "REST";
    private string _txtSet = "SET {0}";
    private string _txtNextSet = "NEXT SET {0}";
    private string _txtStartBreak = "START";
    private string _txtSkipBreak = "SKIP BREAK";
    // The shown name of _nameExercise, looked up again when the exercise or the language changes.
    private int _nameExercise = -2;
    private string _txtExerciseName = "";

    void Start()
    {
        // The saved length may already have been restored.
        if (_breakSeconds <= 0) _breakSeconds = ClampBreak(defaultBreakSeconds);
        CollectPads();
        if (panel != null) panel.gameObject.SetActive(false);
    }

    // The dial segments are pointer targets only (the finger turns the dial itself), so they are not probed.
    private void CollectPads()
    {
        _pads = new MenuPad[4];
        _pads[0] = breakPad;
        _pads[1] = setMinusPad;
        _pads[2] = setPlusPad;
        _pads[3] = finishPad;
    }

    // The tracker and the menu are sibling player objects.
    private bool FindSiblings()
    {
        if (tracker != null && menu != null) return true;
        GameObject[] objects = Networking.GetPlayerObjects(Networking.LocalPlayer);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            if (tracker == null) tracker = objects[i].GetComponentInChildren<ExcerciseTracker>();
            if (menu == null) menu = objects[i].GetComponentInChildren<ExcerciseUI>();
        }
        return tracker != null;
    }

    // ── Settings (pushed by ExcerciseUI when toggled) ───────────────

    public void ApplySettings(bool enabled, bool haptics)
    {
        _enabled = enabled && WRIST_MENU_AVAILABLE;
        _haptics = haptics;
        if (!_enabled) Hide();
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal || !Networking.IsOwner(gameObject)) return;
        _restored = true;
        bool flag;
        if (PlayerData.TryGetBool(player, KEY_ENABLED, out flag)) _enabled = flag && WRIST_MENU_AVAILABLE;
        if (PlayerData.TryGetBool(player, KEY_HAPTICS, out flag)) _haptics = flag;
        int seconds;
        if (PlayerData.TryGetInt(player, KEY_BREAK_SECONDS, out seconds)) _breakSeconds = ClampBreak(seconds);
        if (!_enabled) Hide();
    }

    // ── Session ──────────────────────────────────────────────────────

    void Update()
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (!FindSiblings()) return;

        int state = tracker.GetCurrentState();
        int exercise = tracker.GetSelectedExercise();
        // Starting a set ends the break. Starting a different exercise than the last one begins again at set 1.
        // Merely selecting an exercise changes nothing here, so the counter stays with the one that was started.
        if (state != ExcerciseTracker.STATE_IDLE && _lastState == ExcerciseTracker.STATE_IDLE)
        {
            if (exercise != _startedExercise) _sets = 1;
            _startedExercise = exercise;
            if (_breakRunning) StopBreak(false);
        }
        if (exercise != _lastExercise && _breakRunning) StopBreak(false);
        _lastState = state;
        _lastExercise = exercise;

        if (_breakRunning) UpdateBreak();
        if (_breakDirty && Time.time - _lastDialTurn > 0.5f)
        {
            _breakDirty = false;
            SaveBreakSeconds();
        }
    }

    private bool SessionRunning()
    {
        return tracker != null && tracker.GetCurrentState() != ExcerciseTracker.STATE_IDLE;
    }

    private void UpdateBreak()
    {
        float left = _breakEnd - Time.time;
        if (left <= 0f)
        {
            StopBreak(true);
            return;
        }
        int whole = Mathf.CeilToInt(left);
        if (whole != _lastCountdown)
        {
            _lastCountdown = whole;
            if (whole <= countdownSeconds && clickSound != null) clickSound.PlayClip(countdownClip);
        }
    }

    private void StartBreak()
    {
        _breakRunning = true;
        _breakEnd = Time.time + _breakSeconds;
        _lastCountdown = _breakSeconds + 1;
        if (clickSound != null) clickSound.PlayClip(breakStartClip);
    }

    private void StopBreak(bool finished)
    {
        _breakRunning = false;
        if (!finished) return;
        if (clickSound != null) clickSound.PlayClip(breakEndClip);
        if (_haptics)
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.5f, 1f, 220f);
            player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.5f, 1f, 220f);
        }
    }

    // ── Placement and input ──────────────────────────────────────────

    public override void PostLateUpdate()
    {
        if (panel == null) { LogBlock("panel reference is not assigned"); return; }
        if (!Networking.IsOwner(gameObject)) { LogBlock("local player does not own this wrist menu object"); return; }
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        float dt = Time.deltaTime;

        if (!_enabled) { LogBlock("disabled in settings"); Hide(); return; }
        if (!player.IsUserInVR()) { LogBlock("player is not in VR"); Hide(); return; }
        if (!SessionRunning()) { LogBlock("no exercise running (tracker " + (tracker == null ? "not found" : "idle") + ")"); Hide(); return; }

        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 wrist = player.GetBonePosition(HumanBodyBones.LeftHand);
        Vector3 index = player.GetBonePosition(HumanBodyBones.LeftIndexProximal);
        Vector3 little = player.GetBonePosition(HumanBodyBones.LeftLittleProximal);
        if (little == Vector3.zero) little = player.GetBonePosition(HumanBodyBones.LeftRingProximal);
        // Avatars without hand bones give no palm to read.
        if (wrist == Vector3.zero || index == Vector3.zero || little == Vector3.zero)
        {
            LogBlock("left hand bones missing (wrist " + (wrist == Vector3.zero ? "no" : "ok") + ", index " + (index == Vector3.zero ? "no" : "ok") + ", little/ring " + (little == Vector3.zero ? "no" : "ok") + ")");
            Hide();
            return;
        }

        // Left hand: index to the thumb side, little finger to the other; their cross product points out of the palm.
        Vector3 palm = Vector3.Cross(index - wrist, little - wrist);
        if (palm.sqrMagnitude < 0.0000001f)
        {
            LogBlock("palm normal is degenerate");
            Hide();
            return;
        }
        palm.Normalize();
        LogBlock("");
        Vector3 palmCenter = (wrist + (index + little) * 0.5f) * 0.5f;
        Vector3 toHead = head.position - palmCenter;
        float distance = toHead.magnitude;
        if (distance < 0.0001f) return;
        toHead /= distance;

        Vector3 rightTip = GetRightFingertip(player);
        bool wanted = WantShown(palm, toHead, head.rotation * Vector3.forward, distance, rightTip);
        if (Time.time >= _nextGestureLog)
        {
            _nextGestureLog = Time.time + 1f;
            Debug.Log(LOG + "gesture: wanted=" + wanted + " shown=" + _shown + " distance=" + distance.ToString("F2") + "/" + maxHandDistance
                + " facing=" + Vector3.Dot(palm, toHead).ToString("F2") + " (need " + (_shown ? hideFacing : showFacing) + ")"
                + " gaze=" + Vector3.Dot(head.rotation * Vector3.forward, -toHead).ToString("F2") + " (need " + (_shown ? hideGaze : showGaze) + ")"
                + " timer=" + _gestureTimer.ToString("F2"), this);
        }
        UpdateGesture(wanted, dt);
        if (!_shown && _pop <= 0f) return;

        Vector3 position = palmCenter + palm * palmHover;
        Vector3 away = position - head.position;
        if (away.sqrMagnitude > 0.000001f)
        {
            panel.SetPositionAndRotation(position, Quaternion.LookRotation(away, head.rotation * Vector3.up));
        }

        UpdatePop(dt);
        UpdatePads(rightTip, dt);
        if (_interactive) UpdateDial(rightTip);
        RefreshPanel();
    }

    private bool WantShown(Vector3 palm, Vector3 toHead, Vector3 headForward, float distance, Vector3 rightTip)
    {
        if (distance > maxHandDistance) return false;
        float facing = Vector3.Dot(palm, toHead);
        float gaze = Vector3.Dot(headForward, -toHead);
        if (!_shown) return facing > showFacing && gaze > showGaze;
        // A finger busy on the panel keeps it up while the wrist wobbles.
        if (_interactive && FingerNearPanel(rightTip)) return facing > 0f;
        return facing > hideFacing && gaze > hideGaze;
    }

    private bool FingerNearPanel(Vector3 tip)
    {
        Vector3 p = panel.InverseTransformPoint(tip);
        return Mathf.Abs(p.z) < 0.06f && Mathf.Abs(p.x) < 0.08f && Mathf.Abs(p.y) < 0.11f;
    }

    private void UpdateGesture(bool wanted, float dt)
    {
        if (wanted == _shown)
        {
            _gestureTimer = 0f;
            return;
        }
        _gestureTimer += dt;
        if (_gestureTimer < (wanted ? showDelay : hideDelay)) return;
        _gestureTimer = 0f;
        _shown = wanted;
        Debug.Log(LOG + (_shown ? "gesture held, showing panel" : "gesture lost, hiding panel"), this);
        if (_shown)
        {
            if (clickSound != null) clickSound.PlayClip(openClip);
            if (_haptics) Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.08f, 0.4f, 150f);
        }
        _dialDragging = false;
    }

    // Logs why the panel can't show, once per change of reason; an empty reason means nothing blocks it.
    private void LogBlock(string reason)
    {
        if (reason == _lastBlock) return;
        _lastBlock = reason;
        if (reason == "") Debug.Log(LOG + "all preconditions met, evaluating gesture", this);
        else Debug.Log(LOG + "not showing: " + reason, this);
    }

    private void Hide()
    {
        _shown = false;
        _gestureTimer = 0f;
        _dialDragging = false;
        if (_pop > 0f || (panel != null && panel.gameObject.activeSelf))
        {
            _pop = 0f;
            SetInteractive(false, 0f);
            if (panel != null) panel.gameObject.SetActive(false);
        }
    }

    private void UpdatePop(float dt)
    {
        _pop = Mathf.MoveTowards(_pop, _shown ? 1f : 0f, dt / Mathf.Max(0.01f, popSeconds));
        if (_pop <= 0f)
        {
            if (panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
            return;
        }
        if (!panel.gameObject.activeSelf)
        {
            Debug.Log(LOG + "activating panel " + panel.name, this);
            panel.gameObject.SetActive(true);
        }
        if (panelBody != null)
        {
            float s = Mathf.Lerp(0.6f, 1f, _pop * (2f - _pop));
            panelBody.localScale = new Vector3(s, s, 1f);
        }
    }

    private void SetInteractive(bool interactive, float dt)
    {
        if (interactive == _interactive) return;
        _interactive = interactive;
        for (int i = 0; i < _pads.Length; i++)
        {
            if (_pads[i] != null) _pads[i].Idle(dt);
        }
    }

    private void UpdatePads(Vector3 rightTip, float dt)
    {
        SetInteractive(_shown && _pop >= 1f, dt);
        if (!_interactive) return;

        // Only the right hand can reach the panel on the left wrist; the left fingertip is kept far away.
        Vector3 farAway = rightTip + Vector3.up * 100f;
        MenuPad pressed = null;
        for (int i = 0; i < _pads.Length; i++)
        {
            MenuPad pad = _pads[i];
            if (pad == null || !pad.gameObject.activeInHierarchy) continue;
            if (pad.Probe(farAway, rightTip, fingerRadius, dt) && pressed == null) pressed = pad;
        }
        if (pressed != null) OnPadPressed(pressed, true);
    }

    // Dragging the fingertip around the dial band sets the break length, like turning a kitchen timer.
    private void UpdateDial(Vector3 tip)
    {
        if (dial == null || _breakRunning)
        {
            _dialDragging = false;
            return;
        }
        int seconds = ReadDial(dial, localUnitsPerMeter, dialInnerRadius, dialOuterRadius, tip);
        if (seconds < 0)
        {
            _dialDragging = false;
            return;
        }
        TurnDial(seconds, _dialDragging, true);
        _dialDragging = true;
    }

    // The break length the fingertip points at on a dial face (whole steps, clockwise from the top), or -1 while
    // the tip is off the dial's band. Shared with the exercise menu's dial.
    public int ReadDial(RectTransform dialFace, float unitsPerMeter, float innerRadius, float outerRadius, Vector3 tip)
    {
        Vector3 p = dialFace.InverseTransformPoint(tip);
        float z = p.z / unitsPerMeter;
        float r = new Vector2(p.x, p.y).magnitude;
        if (z > 0.008f || z < -dialReach || r < innerRadius || r > outerRadius) return -1;
        float angle = Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg;
        if (angle < 0f) angle += 360f;
        return Mathf.RoundToInt(angle / 360f * dialMaxSeconds / dialStepSeconds) * dialStepSeconds;
    }

    // Sets the break length from a dial read. Past the top the angle wraps; while dragging, it holds at whichever end
    // the finger came from.
    public void TurnDial(int seconds, bool dragging, bool rightHand)
    {
        if (_breakRunning) return;
        if (dragging && Mathf.Abs(seconds - _breakSeconds) > dialMaxSeconds / 2)
        {
            seconds = _breakSeconds > dialMaxSeconds / 2 ? dialMaxSeconds : dialStepSeconds;
        }
        seconds = ClampBreak(seconds);
        if (seconds == _breakSeconds) return;
        _breakSeconds = seconds;
        _breakDirty = true;
        _lastDialTurn = Time.time;
        if (_haptics)
        {
            Networking.LocalPlayer.PlayHapticEventInHand(
                rightHand ? VRC_Pickup.PickupHand.Right : VRC_Pickup.PickupHand.Left, 0.02f, 0.25f, 200f);
        }
    }

    private int ClampBreak(int seconds)
    {
        return Mathf.Clamp(seconds, dialStepSeconds, dialMaxSeconds);
    }

    private void SaveBreakSeconds()
    {
        if (_restored) PlayerData.SetInt(KEY_BREAK_SECONDS, _breakSeconds);
    }

    private Vector3 GetRightFingertip(VRCPlayerApi player)
    {
        Vector3 distal = player.GetBonePosition(HumanBodyBones.RightIndexDistal);
        if (distal == Vector3.zero)
        {
            VRCPlayerApi.TrackingData hand = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand);
            return hand.position + hand.rotation * new Vector3(0f, 0f, 0.07f);
        }
        Vector3 middle = player.GetBonePosition(HumanBodyBones.RightIndexIntermediate);
        Vector3 dir = distal - middle;
        if (middle == Vector3.zero || dir.sqrMagnitude < 0.000001f) return distal;
        return distal + dir.normalized * fingerTipExtension;
    }

    // Called by a pad's UI Button when the VRChat pointer clicks it.
    public void PointerPress(MenuPad pad)
    {
        if (!Networking.IsOwner(gameObject) || !_interactive || pad == null) return;
        pad.Flash();
        OnPadPressed(pad, false);
    }

    private void OnPadPressed(MenuPad pad, bool byFinger)
    {
        if (clickSound != null) clickSound.Play();
        if (_haptics && byFinger) Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.06f, 0.7f, 180f);
        _padArg = pad.argument;
        SendCustomEvent(pad.eventName);
    }

    // ── Pad events (dispatched by OnPadPressed) ──────────────────────

    public void _OnBreak()
    {
        ToggleBreak();
    }

    public void _OnSetMinus()
    {
        StepSets(-1);
    }

    public void _OnSetPlus()
    {
        StepSets(1);
    }

    public void _OnFinish()
    {
        if (_breakRunning) StopBreak(false);
        if (menu != null) menu.FinishFromWrist();
        else if (tracker != null) tracker.StopTracking();
        Hide();
    }

    public void _OnDialSegment()
    {
        if (dialSegments != null) SetBreakFromSegment(_padArg, dialSegments.Length);
    }

    // ── Shared with the exercise menu ────────────────────────────────

    // Starts a break, or skips the one running. A break only starts once the set is finished.
    public void ToggleBreak()
    {
        if (_breakRunning) StopBreak(false);
        else if (CanBreak()) StartBreak();
    }

    // True when the selected exercise is the one that was started (so the break and set counter belong to it).
    public bool IsSelectedExerciseStarted()
    {
        if (tracker == null) return false;
        int exercise = tracker.GetSelectedExercise();
        return exercise != ExcerciseTracker.EXERCISE_NONE && exercise == _startedExercise;
    }

    public bool CanBreak()
    {
        return IsSelectedExerciseStarted() && !SessionRunning();
    }

    // Called by ExcerciseUI when a running set is finished: the counter moves on to the next set.
    public void OnSetFinished()
    {
        _sets = Mathf.Clamp(_sets + 1, 1, 99);
    }

    public void StepSets(int delta)
    {
        _sets = Mathf.Clamp(_sets + delta, 1, 99);
    }

    // Segment `index` of `count` around a dial sets the break to (index + 1) / count of a full turn.
    public void SetBreakFromSegment(int index, int count)
    {
        if (_breakRunning || count <= 0) return;
        _breakSeconds = ClampBreak(Mathf.RoundToInt((index + 1) * (float)dialMaxSeconds / count));
        SaveBreakSeconds();
    }

    public bool IsBreakRunning()
    {
        return _breakRunning;
    }

    public int GetBreakSeconds()
    {
        return _breakSeconds;
    }

    public float GetBreakTimeLeft()
    {
        return _breakRunning ? Mathf.Max(0f, _breakEnd - Time.time) : 0f;
    }

    public int GetSets()
    {
        return _sets;
    }

    // How full a dial is drawn: the time left of the running break, or the break length out of a full turn.
    public float GetDialFraction()
    {
        if (_breakRunning) return _breakSeconds > 0 ? GetBreakTimeLeft() / _breakSeconds : 0f;
        return (float)_breakSeconds / dialMaxSeconds;
    }

    // ── Display ──────────────────────────────────────────────────────

    private void RefreshTexts()
    {
        if (localization == null)
        {
            GameObject found = GameObject.Find("Localization");
            if (found != null) localization = found.GetComponent<LocalizationManager>();
            if (localization == null) return;
        }
        int language = localization.CurrentLanguage;
        if (language == _textLanguage) return;
        _textLanguage = language;
        _txtGetReady = localization.GetText("wristmenu.getready");
        _txtReps = localization.GetText("wristmenu.reps");
        _txtHold = localization.GetText("wristmenu.hold");
        _txtBreak = localization.GetText("wristmenu.break");
        _txtRest = localization.GetText("wristmenu.rest");
        _txtSet = localization.GetText("wristmenu.set");
        _txtNextSet = localization.GetText("wristmenu.nextset");
        _txtStartBreak = localization.GetText("wristmenu.startbreak");
        _txtSkipBreak = localization.GetText("wristmenu.skipbreak");
        if (finishPad != null) finishPad.SetLabel(localization.GetText("wristmenu.finish"));
        _nameExercise = -2;
    }

    // The exercise name as the exercise menu shows it (key "exercise." + English name without spaces or dashes).
    private string GetExerciseName(int exercise)
    {
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return "";
        if (exercise != _nameExercise)
        {
            _nameExercise = exercise;
            string english = tracker.GetExerciseName(exercise);
            _txtExerciseName = english;
            if (localization != null)
            {
                string key = "exercise." + english.ToLower().Replace(" ", "").Replace("-", "");
                string text = localization.GetText(key);
                if (text != key) _txtExerciseName = text;
            }
        }
        return _txtExerciseName;
    }

    private void RefreshPanel()
    {
        RefreshTexts();
        int exercise = tracker.GetSelectedExercise();
        int state = tracker.GetCurrentState();
        bool hold = exercise != ExcerciseTracker.EXERCISE_NONE && tracker.IsHoldExercise(exercise);

        SetText(exerciseLabel, GetExerciseName(exercise).ToUpper());
        if (state == ExcerciseTracker.STATE_CALIBRATING) SetText(countLabel, _txtGetReady);
        else SetText(countLabel, hold ? _txtHold.Replace("{0}", FormatTime(tracker.GetHoldTime()))
                                      : _txtReps.Replace("{0}", tracker.GetRepCount().ToString()));

        float fraction = GetDialFraction();
        SetText(timeLabel, FormatTime(_breakRunning ? Mathf.Ceil(GetBreakTimeLeft()) : (float)_breakSeconds));
        SetText(timeCaption, _breakRunning ? _txtRest : _txtBreak);
        if (dialFill != null)
        {
            dialFill.fillAmount = fraction;
            dialFill.color = _breakRunning ? dialRunningColor : dialIdleColor;
        }
        if (knobPivot != null) knobPivot.localRotation = Quaternion.Euler(0f, 0f, -360f * fraction);

        SetText(setLabel, (SessionRunning() ? _txtSet : _txtNextSet).Replace("{0}", _sets.ToString()));
        if (breakPad != null)
        {
            breakPad.SetLabel(_breakRunning ? _txtSkipBreak : _txtStartBreak);
            SetLatched(breakPad, _breakRunning);
        }
    }

    private void SetLatched(MenuPad pad, bool latched)
    {
        if (pad == null || pad.latched == latched) return;
        pad.latched = latched;
        pad.RefreshLook();
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }

    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.FloorToInt(seconds);
        int mins = totalSeconds / 60;
        int secs = totalSeconds % 60;
        return $"{mins}:{secs:D2}";
    }
}
