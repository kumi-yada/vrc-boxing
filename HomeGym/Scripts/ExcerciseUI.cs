
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.Udon.Common;

/// <summary>
/// Per-player exercise menu (lives under a VRCPlayerObject; only the owner's copy is ever shown).
/// While inside a WorkoutArea, holding the right stick down toggles the menu in front of the player.
/// Provides exercise selection buttons, calibration, rep display, and stop/reset controls.
/// </summary>
[AddComponentMenu("HomeGym/Exercise UI")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExcerciseUI : UdonSharpBehaviour
{
    [Header("Menu Gesture")]
    [SerializeField] private float holdToToggleSeconds = 2f;
    [Range(0.1f, 1f)]
    [SerializeField] private float stickDownThreshold = 0.7f;
    [Tooltip("Horizontal distance in metres the menu spawns in front of the player.")]
    [SerializeField] private float menuDistance = 0.6f;

    [Header("Hold Indicator")]
    [SerializeField] private GameObject holdIndicator;
    [SerializeField] private Image holdIndicatorFill;
    [Tooltip("Seconds the stick must be held before the indicator appears, so quick flicks don't flash it.")]
    [SerializeField] private float holdIndicatorDelay = 0.15f;
    [SerializeField] private Vector3 holdIndicatorOffset = new Vector3(0f, 0.08f, 0f);

    [Header("UI Root")]
    [Tooltip("The Canvas or root GameObject to show/hide when the player enters the workout area.")]
    [SerializeField] private GameObject uiPanel;

    // ── Exercise Selection Panel ─────────────────────────────────────
    [Header("Selection Panel")]
    [Tooltip("Root object for the exercise-selection buttons. Hidden during tracking.")]
    [SerializeField] private GameObject selectionPanel;
    [Tooltip("Parent transform where exercise buttons will be instantiated.")]
    [SerializeField] private Transform exerciseButtonContainer;
    [Tooltip("Button prefab used for dynamic exercise buttons (must include Button + TMP text).")]
    [SerializeField] private GameObject exerciseButtonPrefab;

    // ── Tracking Panel ───────────────────────────────────────────────
    [Header("Tracking Panel")]
    [Tooltip("Root object for the active-tracking display. Hidden during selection.")]
    [SerializeField] private GameObject trackingPanel;
    [SerializeField] private GameObject startButton;
    [SerializeField] private GameObject finishButton;
    [SerializeField] private GameObject backButton;

    [SerializeField] private TextMeshProUGUI exerciseLabel;
    [SerializeField] private TextMeshProUGUI repCountLabel;
    [SerializeField] private TextMeshProUGUI statusLabel;
    [SerializeField] private TextMeshProUGUI scoreLabel;

    // ── Threshold Sliders ────────────────────────────────────────────
    [Header("Threshold Sliders")]
    [Tooltip("Only supporters get the threshold slider panel. Leave empty to hide it for everyone.")]
    [SerializeField] private Supporters supporters;
    [SerializeField] private GameObject sliderPanel;
    [SerializeField] private Slider sliderA;
    [SerializeField] private TextMeshProUGUI sliderALabel;

    [SerializeField] private Slider sliderB;
    [SerializeField] private TextMeshProUGUI sliderBLabel;

    [SerializeField] private Slider sliderPitch;
    [SerializeField] private TextMeshProUGUI sliderPitchLabel;

    [SerializeField] private Slider sliderMaxPitch;
    [SerializeField] private TextMeshProUGUI sliderMaxPitchLabel;

    [SerializeField] private Slider sliderSidePitch;
    [SerializeField] private TextMeshProUGUI sliderSidePitchLabel;

    [SerializeField] private Slider sliderSideMaxPitch;
    [SerializeField] private TextMeshProUGUI sliderSideMaxPitchLabel;

    // ── Internal ─────────────────────────────────────────────────────
    private bool _menuOpen;
    private bool _initialized;
    private int _workoutAreaCount;
    private bool _stickDown;
    private float _holdTimer;
    private bool _holdConsumed;
    private int _lastTrackerState = -1;
    private int _lastRepCount = -1;
    private int _lastExercise = -1;
    private int _lastSliderExercise = -2; // tracks which exercise the sliders were last seeded for
    private bool _supporterResolved;
    private bool _isSupporter;
    private string[] _exerciseGroups;
    private string _selectedGroup = "";
    private bool _showingGroupButtons = true;

    private ExerciseScores scores;
    private ExcerciseTracker tracker;

    // ── Lifecycle ────────────────────────────────────────────────────

    void Start()
    {
        _menuOpen = false;
        HideUI();
        SetHoldIndicatorVisible(false);
    }

    // Deferred until first open: the tracker is a sibling player object whose Start
    // (which registers the exercises) is not guaranteed to have run before ours.
    private bool EnsureInitialized()
    {
        if (_initialized) return true;
        scores = FindScores(Networking.LocalPlayer);
        tracker = FindTracker(Networking.LocalPlayer);
        if (tracker == null) return false;
        BuildDynamicExerciseButtons();
        _initialized = true;
        return true;
    }

    private void BuildDynamicExerciseButtons()
    {
        if (tracker == null || exerciseButtonContainer == null || exerciseButtonPrefab == null) return;
        CacheExerciseGroups();
        RebuildSelectionButtons();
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

            if (!exists)
            {
                groups[groupCount] = group;
                groupCount++;
            }
        }

        _exerciseGroups = new string[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            _exerciseGroups[i] = groups[i];
        }
    }

    private void ClearSelectionButtons()
    {
        if (exerciseButtonContainer == null) return;

        for (int i = exerciseButtonContainer.childCount - 1; i >= 0; i--)
        {
            Transform child = exerciseButtonContainer.GetChild(i);
            if (child != null)
            {
                Destroy(child.gameObject);
            }
        }
    }

    private void RebuildSelectionButtons()
    {
        if (tracker == null || exerciseButtonContainer == null || exerciseButtonPrefab == null) return;

        ClearSelectionButtons();

        if (_showingGroupButtons)
        {
            BuildGroupButtons();
        }
        else
        {
            BuildExerciseButtonsForGroup(_selectedGroup);
        }
    }

    private void BuildGroupButtons()
    {
        if (_exerciseGroups == null) return;

        for (int i = 0; i < _exerciseGroups.Length; i++)
        {
            string group = _exerciseGroups[i];
            GameObject buttonObj = Instantiate(exerciseButtonPrefab, exerciseButtonContainer);
            buttonObj.name = $"ExerciseGroupButton_{i}_{group}";

            ExerciseButton button = buttonObj.GetComponent<ExerciseButton>();
            if (button != null)
            {
                button.SetGroupButton(group, this, i);
            }
        }
    }

    private void BuildExerciseButtonsForGroup(string group)
    {
        GameObject backButtonObj = Instantiate(exerciseButtonPrefab, exerciseButtonContainer);
        backButtonObj.name = "ExerciseGroupBackButton";
        ExerciseButton backButtonComponent = backButtonObj.GetComponent<ExerciseButton>();
        if (backButtonComponent != null)
        {
            backButtonComponent.SetBackButton(this, "← Back to Groups", 0);
        }

        int count = ExcerciseTracker.EXERCISE_COUNT;
        int buttonIndex = 1;
        for (int i = 0; i < count; i++)
        {
            if (tracker.GetExerciseGroup(i) != group) continue;

            GameObject buttonObj = Instantiate(exerciseButtonPrefab, exerciseButtonContainer);
            buttonObj.name = $"ExerciseButton_{buttonIndex}_{tracker.GetExerciseName(i)}";

            ExerciseButton button = buttonObj.GetComponent<ExerciseButton>();
            if (button != null)
            {
                button.SetExerciseId(i, tracker, buttonIndex);
            }
            buttonIndex++;
        }
    }

    public void OnExerciseGroupSelected(string group)
    {
        _selectedGroup = group;
        _showingGroupButtons = false;
        RebuildSelectionButtons();
    }

    public void OnBackToExerciseGroups()
    {
        _selectedGroup = "";
        _showingGroupButtons = true;
        RebuildSelectionButtons();
    }


    private ExerciseScores FindScores(VRCPlayerApi player)
    {
        var objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            ExerciseScores foundScript = objects[i].GetComponentInChildren<ExerciseScores>();
            if (Utilities.IsValid(foundScript)) return foundScript;
        }
        return null;
    }

    private ExcerciseTracker FindTracker(VRCPlayerApi player)
    {
        var objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            ExcerciseTracker foundScript = objects[i].GetComponentInChildren<ExcerciseTracker>();
            if (Utilities.IsValid(foundScript)) return foundScript;
        }
        return null;
    }

    void Update()
    {
        if (!Networking.IsOwner(gameObject)) return;
        UpdateHoldGesture();

        if (!_menuOpen || tracker == null) return;

        if (ResolveSupporterStatus())
        {
            RefreshPanels();
            return;
        }

        // Poll the tracker state each frame and refresh UI when it changes
        int state = tracker.GetCurrentState();
        int reps = tracker.GetRepCount();
        int exercise = tracker.GetSelectedExercise();

        if (state != _lastTrackerState || reps != _lastRepCount || exercise != _lastExercise)
        {
            _lastTrackerState = state;
            _lastRepCount = reps;
            _lastExercise = exercise;
            RefreshPanels();
        }
        else if (state == ExcerciseTracker.STATE_CALIBRATING)
        {
            UpdateStatus(state);
        }
        else if (state == ExcerciseTracker.STATE_TRACKING
                 && tracker.IsHoldExercise(exercise))
        {
            // Hold exercises need continuous updates for the timer display
            UpdateTrackingDisplay();
            UpdateStatus(state);
        }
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

        PlaceInFrontOfPlayer();
        _menuOpen = true;
        ShowUI();
        Networking.LocalPlayer.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 0.5f, 150f);
    }

    private void CloseMenu()
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        HideUI();
    }

    private void PlaceInFrontOfPlayer()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        Vector3 forward = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = player.GetRotation() * Vector3.forward;
            forward.y = 0f;
        }
        forward.Normalize();

        transform.SetPositionAndRotation(
            player.GetPosition() + forward * menuDistance,
            Quaternion.LookRotation(forward, Vector3.up));
    }

    /// <summary>Called by the Stop button.</summary>
    public void OnStop()
    {
        if (tracker == null) return;
        tracker.ResetExercise();
        OnBackToExerciseGroups();
        RefreshPanels();
    }

    public void OnExerciseFinished()
    {
        if (tracker == null) return;
        tracker.StopTracking();
        int exercise = tracker.GetSelectedExercise();
        int score = tracker.IsHoldExercise(exercise)
            ? Mathf.FloorToInt(tracker.GetHoldTime())
            : tracker.GetRepCount();
        if (scores != null && exercise != ExcerciseTracker.EXERCISE_NONE)
        {
            scores.SetExerciseScore(exercise, score);
        }
        RefreshPanels();
    }

    public void OnStart()
    {
        if (tracker == null) return;
        tracker.ResetReps();
        tracker.Recalibrate();
        RefreshPanels();
    }

    // ── UI Visibility ────────────────────────────────────────────────

    private void ShowUI()
    {
        if (uiPanel != null)
        {
            uiPanel.SetActive(true);
        }
        _lastTrackerState = -1; // force refresh
        _lastRepCount = -1;
        RefreshPanels();
    }

    private void HideUI()
    {
        if (uiPanel != null)
        {
            uiPanel.SetActive(false);
        }

        if (sliderPanel != null)
        {
            sliderPanel.SetActive(false);
        }
    }

    // ── Panel Refresh ────────────────────────────────────────────────

    private void RefreshPanels()
    {
        if (tracker == null) return;

        int state = tracker.GetCurrentState();
        int exercise = tracker.GetSelectedExercise();
        bool isNone = exercise == ExcerciseTracker.EXERCISE_NONE;

        // Toggle selection vs tracking panels
        if (selectionPanel != null) selectionPanel.SetActive(isNone);
        if (trackingPanel != null) trackingPanel.SetActive(!isNone);
        if (startButton != null) startButton.SetActive(state == ExcerciseTracker.STATE_IDLE);
        if (backButton != null) backButton.SetActive(state == ExcerciseTracker.STATE_IDLE);
        if (finishButton != null) finishButton.SetActive(state == ExcerciseTracker.STATE_TRACKING);
        if (sliderPanel != null)
        {
            bool uiVisible = uiPanel == null || uiPanel.activeSelf;
            sliderPanel.SetActive(uiVisible && !isNone && IsLocalSupporter());
        }

        // Re-seed sliders when the exercise changes
        if (exercise != _lastSliderExercise)
        {
            _lastSliderExercise = exercise;
            RefreshSliders(exercise);
        }

        UpdateTrackingDisplay();
        UpdateStatus(state);
    }

    private void UpdateTrackingDisplay()
    {
        int exercise = tracker.GetSelectedExercise();
        bool isHold = tracker.IsHoldExercise(exercise);

        // Exercise name
        if (exerciseLabel != null)
        {
            exerciseLabel.text = tracker.GetExerciseName(exercise);
        }

        // Rep count or hold time
        if (repCountLabel != null)
        {
            if (isHold)
            {
                repCountLabel.text = FormatTime(tracker.GetHoldTime());
            }
            else
            {
                repCountLabel.text = tracker.GetRepCount().ToString();
            }
        }

        if (scoreLabel != null)
        {
            if (scores == null || exercise == ExcerciseTracker.EXERCISE_NONE)
            {
                scoreLabel.text = "";
                return;
            }
            int score = scores.GetExerciseScore(exercise);
            scoreLabel.text = isHold
                ? $"Best: {FormatTime(score)}"
                : $"Best: {score}";
        }
    }

    private void UpdateStatus(int state)
    {
        if (statusLabel != null)
        {
            switch (state)
            {
                case ExcerciseTracker.STATE_CALIBRATING:
                    statusLabel.text = "Stand still — calibrating... " + Mathf.CeilToInt(tracker.GetRemainingCalibrationTime()) + "s";
                    break;
                case ExcerciseTracker.STATE_TRACKING:
                    int currentExercise = tracker.GetSelectedExercise();
                    if (tracker.IsHoldExercise(currentExercise))
                    {
                        string exerciseName = tracker.GetExerciseName(currentExercise).ToLower();
                        statusLabel.text = tracker.GetIsInHoldPosition()
                            ? $"Holding {exerciseName} — keep going!"
                            : $"Get into {exerciseName} position!";
                    }
                    else
                    {
                        statusLabel.text = "Ready — start exercising!";
                    }
                    break;
                default:
                    statusLabel.text = "";
                    break;
            }
        }
    }

    // ── Slider Callbacks (wire Slider.OnValueChanged → these methods) ──

    /// <summary>Called by the A-slider's OnValueChanged event.</summary>
    public void OnSliderAChanged()
    {
        if (tracker == null || sliderA == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
        tracker.SetExerciseValueA(exercise, sliderA.value);
        if (sliderALabel != null) sliderALabel.text = $"A: {sliderA.value:F2}";
    }

    /// <summary>Called by the B-slider's OnValueChanged event.</summary>
    public void OnSliderBChanged()
    {
        if (tracker == null || sliderB == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
        tracker.SetExerciseValueB(exercise, sliderB.value);
        if (sliderBLabel != null) sliderBLabel.text = $"B: {sliderB.value:F2}";
    }

    /// <summary>Called by the Pitch-slider's OnValueChanged event.</summary>
    public void OnSliderPitchChanged()
    {
        if (tracker == null || sliderPitch == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;
        tracker.SetExercisePitch(exercise, sliderPitch.value);
        if (sliderPitchLabel != null) sliderPitchLabel.text = $"P: {sliderPitch.value:F1}°";
    }

    /// <summary>Called by the Max-Pitch-slider's OnValueChanged event.</summary>
    public void OnSliderMaxPitchChanged()
    {
        if (tracker == null || sliderMaxPitch == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;

        float maxPitch = sliderMaxPitch.value;
        tracker.SetExerciseMaxPitch(exercise, maxPitch);

        if (sliderMaxPitchLabel != null)
        {
            sliderMaxPitchLabel.text = $"Max P: {maxPitch:F1}°";
        }
    }

    /// <summary>Called by the Side-Pitch-slider's OnValueChanged event.</summary>
    public void OnSliderSidePitchChanged()
    {
        if (tracker == null || sliderSidePitch == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;

        float sidePitch = sliderSidePitch.value;
        tracker.SetExerciseSidePitch(exercise, sidePitch);

        if (sliderSidePitchLabel != null)
        {
            sliderSidePitchLabel.text = $"Side P: {sidePitch:F1}°";
        }
    }

    /// <summary>Called by the Side-Max-Pitch-slider's OnValueChanged event.</summary>
    public void OnSliderSideMaxPitchChanged()
    {
        if (tracker == null || sliderSideMaxPitch == null) return;
        int exercise = tracker.GetSelectedExercise();
        if (exercise == ExcerciseTracker.EXERCISE_NONE) return;

        float sideMaxPitch = sliderSideMaxPitch.value;
        tracker.SetExerciseSideMaxPitch(exercise, sideMaxPitch);

        if (sliderSideMaxPitchLabel != null)
        {
            sliderSideMaxPitchLabel.text = $"Max Side P: {sideMaxPitch:F1}°";
        }
    }

    /// <summary>Seeds the sliders with the current exercise thresholds.</summary>
    private void RefreshSliders(int exercise)
    {
        if (tracker == null || exercise == ExcerciseTracker.EXERCISE_NONE) return;

        float a     = tracker.GetExerciseValueA(exercise);
        float b     = tracker.GetExerciseValueB(exercise);
        float pitch = tracker.GetExercisePitch(exercise);
        float maxPitch = tracker.GetExerciseMaxPitch(exercise);
        float sidePitch = tracker.GetExerciseSidePitch(exercise);
        float sideMaxPitch = tracker.GetExerciseSideMaxPitch(exercise);

        if (sliderA != null)
        {
            sliderA.SetValueWithoutNotify(a);
            if (sliderALabel != null) sliderALabel.text = $"A: {a:F2}";
        }
        if (sliderB != null)
        {
            sliderB.SetValueWithoutNotify(b);
            if (sliderBLabel != null) sliderBLabel.text = $"B: {b:F2}";
        }
        if (sliderPitch != null)
        {
            sliderPitch.SetValueWithoutNotify(pitch);
            if (sliderPitchLabel != null) sliderPitchLabel.text = $"P: {pitch:F1}°";
        }
        if (sliderMaxPitch != null)
        {
            sliderMaxPitch.SetValueWithoutNotify(maxPitch);
            if (sliderMaxPitchLabel != null)
            {
                sliderMaxPitchLabel.text = $"Max P: {maxPitch:F1}°";
            }
        }
        if (sliderSidePitch != null)
        {
            sliderSidePitch.SetValueWithoutNotify(sidePitch);
            if (sliderSidePitchLabel != null)
            {
                sliderSidePitchLabel.text = $"Side: {sidePitch:F1}°";
            }
        }
        if (sliderSideMaxPitch != null)
        {
            sliderSideMaxPitch.SetValueWithoutNotify(sideMaxPitch);
            if (sliderSideMaxPitchLabel != null)
            {
                sliderSideMaxPitchLabel.text = $"Max Side: {sideMaxPitch:F1}°";
            }
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private bool IsLocalSupporter()
    {
        ResolveSupporterStatus();
        return _isSupporter;
    }

    // Returns true only on the call that resolves the status, so the caller knows to refresh.
    private bool ResolveSupporterStatus()
    {
        if (_supporterResolved || supporters == null || !supporters.IsLoaded()) return false;
        _supporterResolved = true;
        _isSupporter = supporters.IsSupporter(Networking.LocalPlayer);
        return true;
    }

    /// <summary>Formats seconds into M:SS display.</summary>
    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.FloorToInt(seconds);
        int mins = totalSeconds / 60;
        int secs = totalSeconds % 60;
        return $"{mins}:{secs:D2}";
    }
}
