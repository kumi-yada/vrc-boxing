using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon.Common;

/// <summary>
/// Holographic hand menu (lives under a VRCPlayerObject; only the owner's copy is ever shown).
/// While inside a WorkoutArea, holding the right stick down projects a panel of push buttons above
/// the off-hand wrist, which then stays fixed in the world where it opened. The other hand's index
/// fingertip presses the pads; there is no pointer interaction.
/// Looking away from the deck tucks it away until it is looked at again.
/// </summary>
[AddComponentMenu("HomeGym/Exercise UI")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExcerciseUI : UdonSharpBehaviour
{
    private const int TAB_TRAIN = 0;
    private const int TAB_SETTINGS = 1;

    private const int SETTING_HAND = 0;
    private const int SETTING_HUD = 1;
    private const int SETTING_REP_SOUND = 2;
    private const int SETTING_HAPTICS = 3;
    private const int SETTING_TUCK = 4;
    private const int SETTING_COUNT = 5;

    private const int TUNE_COUNT = 6;

    [Header("Menu Gesture")]
    [SerializeField] private float holdToToggleSeconds = 0.5f;
    [Range(0.1f, 1f)]
    [SerializeField] private float stickDownThreshold = 0.7f;

    [Header("Hold Indicator")]
    [SerializeField] private GameObject holdIndicator;
    [SerializeField] private Image holdIndicatorFill;
    [Tooltip("Seconds the stick must be held before the indicator appears, so quick flicks don't flash it.")]
    [SerializeField] private float holdIndicatorDelay = 0.15f;
    [SerializeField] private Vector3 holdIndicatorOffset = new Vector3(0f, 0.08f, 0f);

    [Header("Deck")]
    [SerializeField] private Transform deck;
    [SerializeField] private Transform deckBody;
    [SerializeField] private Transform beam;
    [SerializeField] private Transform tuneDeck;
    [SerializeField] private float wristLift = 0.06f;
    [Tooltip("Shifts the deck toward the body midline so it doesn't sit over the outside of the wrist.")]
    [SerializeField] private float midlineShift = 0.04f;
    [Tooltip("The deck stays where it was opened; it closes once the head moves this far away from it.")]
    [SerializeField] private float autoCloseDistance = 1.5f;
    [SerializeField] private float unfoldSeconds = 0.22f;
    [SerializeField] private float revealAngle = 35f;
    [SerializeField] private float tuckAngle = 55f;
    [SerializeField] private float beamWidth = 0.05f;

    [Header("Fingertip")]
    [SerializeField] private float fingerRadius = 0.008f;
    [Tooltip("Distance past the distal index joint to the fingertip.")]
    [SerializeField] private float fingerTipExtension = 0.018f;

    [Header("Audio")]
    [SerializeField] private AudioSource clickSound;
    [SerializeField] private AudioSource repSound;

    [Header("Tabs")]
    [SerializeField] private MenuPad trainTab;
    [SerializeField] private MenuPad settingsTab;
    [SerializeField] private TextMeshProUGUI headerLabel;

    [Header("Train Pages")]
    [SerializeField] private GameObject listPage;
    [SerializeField] private MenuPad[] listPads;
    [SerializeField] private GameObject sessionPage;
    [SerializeField] private MenuPad startPad;
    [SerializeField] private MenuPad finishPad;
    [SerializeField] private MenuPad backPad;
    [SerializeField] private TextMeshProUGUI countLabel;
    [SerializeField] private TextMeshProUGUI unitLabel;
    [SerializeField] private TextMeshProUGUI bestLabel;
    [SerializeField] private TextMeshProUGUI statusLabel;

    [Header("Settings Page")]
    [SerializeField] private GameObject settingsPage;
    [SerializeField] private MenuPad[] settingPads;

    [Header("Threshold Tuning")]
    [Tooltip("Only supporters get the tuning deck. Falls back to the scene object named 'Supporters'.")]
    [SerializeField] private Supporters supporters;
    [Tooltip("Per parameter: minus pad then plus pad.")]
    [SerializeField] private MenuPad[] tunePads;
    [SerializeField] private TextMeshProUGUI[] tuneLabels;

    private bool _menuOpen;
    private bool _initialized;
    private int _workoutAreaCount;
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

    private MenuPad[] _pads;
    private int _padArg;
    private float _unfold;
    private bool _revealed = true;
    private bool _interactive;
    private float _recoil;
    private bool _snapNextFrame;
    private Vector3 _anchorPos;
    private Quaternion _anchorRot = Quaternion.identity;
    private Vector3 _beamOrigin;
    private float _tuneDeckX;

    private bool _rightHanded;
    private bool _hudOn = true;
    private bool _repSoundOn = true;
    private bool _hapticsOn = true;
    private bool _tuckOn = true;
    private bool _restored;

    private bool _supportersLookedUp;
    private bool _supporterResolved;
    private bool _isSupporter;

    private ExerciseScores scores;
    private ExcerciseTracker tracker;
    private ExerciseHud hud;

    void Start()
    {
        if (tuneDeck != null) _tuneDeckX = Mathf.Abs(tuneDeck.localPosition.x);
        _menuOpen = false;
        _unfold = 0f;
        if (deck != null) deck.gameObject.SetActive(false);
        if (beam != null) beam.gameObject.SetActive(false);
        SetHoldIndicatorVisible(false);
        CollectPads();
    }

    private void CollectPads()
    {
        int count = 2 + 3 + listPads.Length + settingPads.Length + tunePads.Length;
        _pads = new MenuPad[count];
        int n = 0;
        _pads[n++] = trainTab;
        _pads[n++] = settingsTab;
        _pads[n++] = startPad;
        _pads[n++] = finishPad;
        _pads[n++] = backPad;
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

        if (!_menuOpen || tracker == null) return;

        if (ResolveSupporterStatus())
        {
            RefreshPage();
            return;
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

        VRCPlayerApi.TrackingData hand = player.GetTrackingData(_rightHanded
            ? VRCPlayerApi.TrackingDataType.RightHand
            : VRCPlayerApi.TrackingDataType.LeftHand);
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 tip = GetFingertip(player, !_rightHanded);

        if (_snapNextFrame && PlaceAtHand(hand.position, head.position)) _snapNextFrame = false;
        if (_menuOpen && (head.position - _anchorPos).sqrMagnitude > autoCloseDistance * autoCloseDistance) CloseMenu();

        HoldPlace(head, tip, dt);
        UpdateUnfold(dt);
        UpdateBeam();
        UpdatePads(tip, dt);
    }

    private bool PlaceAtHand(Vector3 handPos, Vector3 headPos)
    {
        Vector3 anchor = handPos + Vector3.up * wristLift;
        Vector3 toAnchor = anchor - headPos;
        if (toAnchor.sqrMagnitude < 0.0001f) return false;
        _anchorRot = Quaternion.LookRotation(toAnchor, Vector3.up);
        _anchorPos = anchor + _anchorRot * new Vector3(_rightHanded ? -midlineShift : midlineShift, 0f, 0f);
        _beamOrigin = handPos;
        return true;
    }

    private void HoldPlace(VRCPlayerApi.TrackingData head, Vector3 tip, float dt)
    {
        _recoil = Mathf.MoveTowards(_recoil, 0f, dt * 8f);
        deck.SetPositionAndRotation(_anchorPos + _anchorRot * Vector3.forward * (_recoil * 0.004f), _anchorRot);

        if (!_tuckOn)
        {
            _revealed = true;
            return;
        }
        Vector3 toAnchor = _anchorPos - head.position;
        float angle = Vector3.Angle(head.rotation * Vector3.forward, toAnchor);
        bool fingerNear = (tip - _anchorPos).sqrMagnitude < 0.04f;
        if (_revealed && angle > tuckAngle && !fingerNear) _revealed = false;
        else if (!_revealed && angle < revealAngle) _revealed = true;
    }

    private void UpdateUnfold(float dt)
    {
        float target = _menuOpen && _revealed ? 1f : 0f;
        _unfold = Mathf.MoveTowards(_unfold, target, dt / Mathf.Max(0.01f, unfoldSeconds));

        if (_unfold <= 0f)
        {
            if (deck.gameObject.activeSelf) deck.gameObject.SetActive(false);
            if (beam != null && beam.gameObject.activeSelf) beam.gameObject.SetActive(false);
            return;
        }
        if (!deck.gameObject.activeSelf) deck.gameObject.SetActive(true);

        if (deckBody != null)
        {
            float rise = target > 0f ? EaseOutBack(_unfold) : _unfold * _unfold;
            deckBody.localScale = new Vector3(Mathf.Lerp(0.55f, 1f, _unfold), Mathf.Max(0.001f, rise), 1f);
        }
    }

    // A projection beam runs from where the wrist was at open time to the panel's emitter edge.
    // The beam is a 1x1 canvas quad, so its scale is its size in metres; its y axis runs along the span.
    private void UpdateBeam()
    {
        if (beam == null) return;
        Vector3 handPos = _beamOrigin;
        Vector3 end = Vector3.Lerp(handPos, deck.position, Mathf.Clamp01(_unfold * 1.3f));
        Vector3 span = end - handPos;
        float length = span.magnitude;
        if (length < 0.002f || Vector3.Cross(span, deck.forward).sqrMagnitude < 0.000001f)
        {
            if (beam.gameObject.activeSelf) beam.gameObject.SetActive(false);
            return;
        }
        if (!beam.gameObject.activeSelf) beam.gameObject.SetActive(true);
        beam.SetPositionAndRotation(handPos + span * 0.5f, Quaternion.LookRotation(deck.forward, span));
        beam.localScale = new Vector3(beamWidth * Mathf.Lerp(0.3f, 1f, _unfold), length, 1f);
    }

    private void UpdatePads(Vector3 tip, float dt)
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

        MenuPad pressed = null;
        for (int i = 0; i < _pads.Length; i++)
        {
            MenuPad pad = _pads[i];
            if (pad == null || !pad.gameObject.activeInHierarchy) continue;
            if (pad.Probe(tip, fingerRadius, dt) && pressed == null) pressed = pad;
        }
        if (pressed != null) OnPadPressed(pressed);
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

    private void OnPadPressed(MenuPad pad)
    {
        if (clickSound != null) clickSound.Play();
        if (_hapticsOn)
        {
            Networking.LocalPlayer.PlayHapticEventInHand(
                _rightHanded ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right, 0.06f, 0.7f, 180f);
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

    public void EnterWorkoutArea()
    {
        if (!Networking.IsOwner(gameObject)) return;
        _workoutAreaCount++;
    }

    public void ExitWorkoutArea()
    {
        if (!Networking.IsOwner(gameObject)) return;
        _workoutAreaCount = Mathf.Max(0, _workoutAreaCount - 1);
        if (_workoutAreaCount == 0) CloseMenu();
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
        if (!_stickDown || _workoutAreaCount == 0)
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
        if (_menuOpen) CloseMenu();
        else OpenMenu();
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
        if (_workoutAreaCount == 0 || !EnsureInitialized()) return;
        _menuOpen = true;
        _revealed = true;
        _snapNextFrame = true;
        _lastTrackerState = -1;
        _lastExercise = -2;
        RefreshPage();
        Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 0.5f, 150f);
    }

    private void CloseMenu()
    {
        _menuOpen = false;
    }

    // ── Pad events (dispatched by OnPadPressed) ──────────────────────

    public void _OnTrainTab()
    {
        _tab = TAB_TRAIN;
        RefreshPage();
    }

    public void _OnSettingsTab()
    {
        _tab = TAB_SETTINGS;
        RefreshPage();
    }

    public void _OnListPad()
    {
        if (_selectedGroup == "")
        {
            if (_padArg < _exerciseGroups.Length) _selectedGroup = _exerciseGroups[_padArg];
        }
        else if (_padArg == 0)
        {
            _selectedGroup = "";
        }
        else if (_slotExercise[_padArg] >= 0)
        {
            tracker.SelectExercise(_slotExercise[_padArg]);
        }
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
        RefreshPage();
    }

    public void _OnBack()
    {
        tracker.ResetExercise();
        RefreshPage();
    }

    public void _OnSettingPad()
    {
        switch (_padArg)
        {
            case SETTING_HAND: _rightHanded = !_rightHanded; break;
            case SETTING_HUD: _hudOn = !_hudOn; break;
            case SETTING_REP_SOUND: _repSoundOn = !_repSoundOn; break;
            case SETTING_HAPTICS: _hapticsOn = !_hapticsOn; break;
            case SETTING_TUCK: _tuckOn = !_tuckOn; break;
        }
        ApplySettings();
        SaveSettings();
        if (_padArg == SETTING_HAND) _snapNextFrame = true;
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

        SetLatched(trainTab, train);
        SetLatched(settingsTab, !train);
        SetActive(listPage, train && none);
        SetActive(sessionPage, train && !none);
        SetActive(settingsPage, !train);

        bool tune = train && !none && IsLocalSupporter();
        if (tuneDeck != null)
        {
            SetActive(tuneDeck.gameObject, tune);
            Vector3 p = tuneDeck.localPosition;
            tuneDeck.localPosition = new Vector3(_rightHanded ? -_tuneDeckX : _tuneDeckX, p.y, p.z);
        }
        if (tune && exercise != _lastTuneExercise)
        {
            _lastTuneExercise = exercise;
            RefreshTune(exercise);
        }

        if (!train)
        {
            SetHeader("SETTINGS");
            RefreshSettingPads();
            return;
        }
        if (none)
        {
            SetHeader(_selectedGroup == "" ? "TRAIN" : _selectedGroup.ToUpper());
            RefreshListPads();
            return;
        }

        SetHeader(tracker.GetExerciseName(exercise).ToUpper());
        SetActive(startPad.gameObject, state == ExcerciseTracker.STATE_IDLE);
        SetActive(backPad.gameObject, state == ExcerciseTracker.STATE_IDLE);
        SetActive(finishPad.gameObject, state != ExcerciseTracker.STATE_IDLE);
        UpdateSessionText();
    }

    private void RefreshListPads()
    {
        for (int i = 0; i < listPads.Length; i++) _slotExercise[i] = ExcerciseTracker.EXERCISE_NONE;

        if (_selectedGroup == "")
        {
            for (int i = 0; i < listPads.Length; i++)
            {
                bool used = i < _exerciseGroups.Length;
                SetActive(listPads[i].gameObject, used);
                if (used) listPads[i].SetLabel(_exerciseGroups[i]);
            }
            return;
        }

        listPads[0].SetLabel("< BACK");
        SetActive(listPads[0].gameObject, true);
        int slot = 1;
        for (int e = 0; e < ExcerciseTracker.EXERCISE_COUNT && slot < listPads.Length; e++)
        {
            if (tracker.GetExerciseGroup(e) != _selectedGroup) continue;
            _slotExercise[slot] = e;
            listPads[slot].SetLabel(tracker.GetExerciseName(e));
            SetActive(listPads[slot].gameObject, true);
            slot++;
        }
        for (; slot < listPads.Length; slot++) SetActive(listPads[slot].gameObject, false);
    }

    private void RefreshSettingPads()
    {
        settingPads[SETTING_HAND].SetLabel(_rightHanded ? "RIGHT" : "LEFT");
        SetToggle(settingPads[SETTING_HUD], _hudOn);
        SetToggle(settingPads[SETTING_REP_SOUND], _repSoundOn);
        SetToggle(settingPads[SETTING_HAPTICS], _hapticsOn);
        SetToggle(settingPads[SETTING_TUCK], _tuckOn);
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
        if (!_tuckOn) _revealed = true;
    }

    private void SaveSettings()
    {
        // Writing before restore would be overwritten by the restored data anyway.
        if (!_restored) return;
        PlayerData.SetBool("HandMenu.RightHand", _rightHanded);
        PlayerData.SetBool("HandMenu.Hud", _hudOn);
        PlayerData.SetBool("HandMenu.RepSound", _repSoundOn);
        PlayerData.SetBool("HandMenu.Haptics", _hapticsOn);
        PlayerData.SetBool("HandMenu.Tuck", _tuckOn);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal || !Networking.IsOwner(gameObject)) return;
        _restored = true;
        bool value;
        if (PlayerData.TryGetBool(player, "HandMenu.RightHand", out value)) _rightHanded = value;
        if (PlayerData.TryGetBool(player, "HandMenu.Hud", out value)) _hudOn = value;
        if (PlayerData.TryGetBool(player, "HandMenu.RepSound", out value)) _repSoundOn = value;
        if (PlayerData.TryGetBool(player, "HandMenu.Haptics", out value)) _hapticsOn = value;
        if (PlayerData.TryGetBool(player, "HandMenu.Tuck", out value)) _tuckOn = value;
        if (_initialized) ApplySettings();
        if (_menuOpen) RefreshPage();
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void SetHeader(string text)
    {
        SetText(headerLabel, text);
    }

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
