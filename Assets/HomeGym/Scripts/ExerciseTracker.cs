
using UdonSharp;
using UnityEngine;
using TMPro;
using VRC.SDKBase;

/// <summary>
/// Tracks exercise repetitions and hold times using VR head tracking data.
/// The player selects an exercise, calibrates their standing position,
/// then performs the exercise while the tracker counts reps or hold time.
///
/// To add a new exercise:
///   1. Add a new EXERCISE_* constant and increment EXERCISE_COUNT.
///   2. Add values directly in InitExercises().
///   3. Add the ID to _availableExercises in the desired menu order.
/// Existing IDs must never be reused, including retired exercises.
/// </summary>
[AddComponentMenu("HomeGym/Exercise Tracker")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExerciseTracker : UdonSharpBehaviour
{
    // ── Exercise IDs (used as array indices) ─────────────────────────
    public const int EXERCISE_NONE = -1;
    public const int EXERCISE_PUSHUP = 0;
    public const int EXERCISE_SQUAT = 1;
    public const int EXERCISE_SITUP = 2;
    public const int EXERCISE_JUMPING_ROPE = 3;
    public const int EXERCISE_PLANK = 4;
    public const int EXERCISE_SQUAT_HOLD = 5;
    public const int EXERCISE_PIKE_PUSHUP = 6;
    public const int EXERCISE_DIAMOND_PUSHUP = 7;
    public const int EXERCISE_PULL_UP = 8;
    public const int EXERCISE_LUNGE = 9;
    public const int EXERCISE_CALF_RAISE = 10;
    public const int EXERCISE_JUMP_SQUAT = 11;
    public const int EXERCISE_RUSSIAN_TWIST = 12;
    public const int EXERCISE_SUPERMAN = 13;
    public const int EXERCISE_SHOULDER_TAP = 14;
    public const int EXERCISE_JUMPING_JACKS = 15;
    public const int EXERCISE_HIGH_KNEES = 16;
    public const int EXERCISE_BURPEES = 17;
    // New exercises are appended: scores are saved per ID, so never renumber.
    public const int EXERCISE_SIDE_LUNGE = 18;
    public const int EXERCISE_COUNT = 19;

    // Display order is separate from persistent IDs. Retired IDs remain reserved.
    private readonly int[] _availableExercises = {
        EXERCISE_PUSHUP, EXERCISE_PIKE_PUSHUP, EXERCISE_PULL_UP,
        EXERCISE_SQUAT, EXERCISE_SIDE_LUNGE, EXERCISE_CALF_RAISE,
        EXERCISE_SITUP, EXERCISE_RUSSIAN_TWIST, EXERCISE_PLANK, EXERCISE_SUPERMAN,
        EXERCISE_JUMPING_JACKS, EXERCISE_BURPEES
    };

    // ── Tracker state constants ──────────────────────────────────────
    public const int STATE_IDLE = 0;
    public const int STATE_CALIBRATING = 1;
    public const int STATE_TRACKING = 2;

    // ── Tracking mode constants ──────────────────────────────────────
    // Determines how head position is evaluated for each exercise.
    private const int TRACK_RATIO_REP = 0;  // rep counting on head height / calibrated standing height
    private const int TRACK_DELTA_REP = 1;  // rep counting on head height - calibrated standing height (m)
    private const int TRACK_HOLD      = 2;  // hold position for time
    private const int TRACK_PULL_UP   = 3;  // head against the hands on a bar (A = chin-up gap m, B = hanging gap m)
    private const int TRACK_HAND_LIFT = 4;  // hands at different heights while low, e.g. plank shoulder taps (A = lift m, B = re-arm m)
    private const int TRACK_HANDS_UP  = 5;  // both hands above the head, then back down (A = above head m, B = below head m)
    private const int TRACK_HAND_SWEEP = 6; // hands swing side to side, one rep per switch (A/B = min/max head ratio)
    private const int TRACK_SIDE_LUNGE = 7; // lower and move sideways, then return upright to the centre

    private const float HAND_LIFT_MAX_RATIO  = 0.5f;  // hand lifts only count while low (plank position)
    private const float HAND_SWEEP_SIDE_DISTANCE = 0.20f; // hands must reach this far to either side (m)

    // ── Exercise groups ──────────────────────────────────────────────
    public const string GROUP_UPPER_BODY = "Upper";
    public const string GROUP_CORE       = "Core";
    public const string GROUP_LOWER_BODY = "Lower";
    public const string GROUP_CARDIO     = "Cardio";

    public const float MIN_PITCH = -60f; // Minimum possible pitch (looking straight down)

    // ── General Settings ─────────────────────────────────────────────
    [Header("General")]
    [Tooltip("Duration in seconds the player must stand still for calibration.")]
    [SerializeField] private float calibrationDuration = 3.0f;
    [Tooltip("Minimum seconds between reps to prevent double-counting.")]
    [SerializeField] private float minRepInterval = 0.3f;
    [Tooltip("Smoothing factor for head position (0 = no smoothing, higher = more smooth).")]
    [SerializeField] private float positionSmoothing = 8f;

    [Header("Sound Effects")]
    [SerializeField] private SfxSource repCompleteSFX;

    // ── Exercise Config (populated in InitExercises) ────────────────
    private string[] _names;
    private int[]    _modes;
    private float[]  _threshA;  // down ratio | min ratio | jump-up delta (m)
    private float[]  _threshB;  // up ratio   | max ratio | jump-down delta (m)
    private float[]  _pitch;    // min pitch (0 = no pitch check)
    private float[]  _maxPitch; // max pitch (> min pitch = enabled)
    private float[]  _sidePitch;    // min sideways pitch/roll (0 = no check)
    private float[]  _sideMaxPitch; // max sideways pitch/roll (> min = enabled)
    private float[]  _defaultTuneValues; // six values per exercise, captured from Register (never mutated by tuning)
    private string[] _groups;   // display group/category per exercise
    private string[] _hints;    // prompt shown on the HUD for exercises without a head height gauge
    private float[]  _handGap;  // max distance between the hands (m) for a rep to count, 0 = unused

    // ── Internal State ───────────────────────────────────────────────
    private VRCPlayerApi _localPlayer;
    private int _currentState = STATE_IDLE;
    private int _selectedExercise = EXERCISE_NONE;
    private int _repCount;

    // Calibration
    private float _calibratedHeight;
    private bool _hasCalibration; // kept across exercises and sessions until the player leaves the world
    private Vector3 _calibratedPosition;
    private float _calibrationTimer;
    private Vector3 _calibrationPosAccum;
    private int _calibrationSampleCount;

    // Rep detection
    private bool _isInDownPhase;
    private float _lastRepTime;

    // Smoothed head tracking
    private float _smoothedHeadHeight;
    private float _pullUpGap; // hands minus head height (m), shown on the HUD gauge
    private float _pullUpLeftHeight; // hand heights above the feet when the hang arms
    private float _pullUpRightHeight;
    private const float PULL_UP_HAND_DROP_TOLERANCE = 0.05f; // allow small tracking/grip movement (m)
    private bool _smoothedInitialized;
    private float _headPitch;
    private float _headSidePitch;

    // Hold exercises
    private float _holdTime;
    private bool _isInHoldPosition;

    // Time of the last counted rep / last moment in the hold position, once the player has started the exercise.
    private float _lastActivityTime;
    private bool _hasActivity;

    // Hand tracking
    private float _calibratedYaw;
    private int _lastSweepSide;
    private bool _handGateOk;
    private Vector3 _lungeOrigin;
    private bool _lungeReady;
    private int _lungeSide;
    private int _nextLungeSide = -1;
    private string _lungeHint = "CENTER";

    // ── Lifecycle ────────────────────────────────────────────────────

    void Start()
    {
        _localPlayer = Networking.LocalPlayer;
        _currentState = STATE_IDLE;
        _selectedExercise = EXERCISE_NONE;
        InitExercises();
    }

    void Update()
    {
        if (_localPlayer == null) return;

        switch (_currentState)
        {
            case STATE_CALIBRATING:
                ProcessCalibration();
                break;
            case STATE_TRACKING:
                ProcessTracking();
                break;
        }
    }

    // ── Exercise Registration ────────────────────────────────────────
    // To add a new exercise, add a Register() call here.

    private void InitExercises()
    {
        _names   = new string[EXERCISE_COUNT];
        _modes   = new int[EXERCISE_COUNT];
        _threshA = new float[EXERCISE_COUNT];
        _threshB = new float[EXERCISE_COUNT];
        _pitch   = new float[EXERCISE_COUNT];
        _maxPitch = new float[EXERCISE_COUNT];
        _sidePitch = new float[EXERCISE_COUNT];
        _sideMaxPitch = new float[EXERCISE_COUNT];
        _defaultTuneValues = new float[EXERCISE_COUNT * 6];
        _groups  = new string[EXERCISE_COUNT];
        _hints   = new string[EXERCISE_COUNT];
        _handGap = new float[EXERCISE_COUNT];

        // A/B are fractions of the calibrated standing head height, derived from the
        // original metre values tuned for a ~1.65 m standing eye height.
        //       ID                     Name            Group             Mode             A        B        MinPitch   MaxPitch   MinSidePitch MaxSidePitch
        Register(EXERCISE_PUSHUP,       "Push Up",      GROUP_UPPER_BODY, TRACK_RATIO_REP, 0.20f,   0.25f,   20f,       MIN_PITCH);
        Register(EXERCISE_PIKE_PUSHUP,  "Pike Push",    GROUP_UPPER_BODY, TRACK_RATIO_REP, 0.18f,   0.22f,   50f,       80f);
        Register(EXERCISE_DIAMOND_PUSHUP, "Diamond Push-Up", GROUP_UPPER_BODY, TRACK_RATIO_REP, 0.15f, 0.24f, 20f,     MIN_PITCH);
        _handGap[EXERCISE_DIAMOND_PUSHUP] = 0.18f; // hands together under the chest
        Register(EXERCISE_PULL_UP,      "Pull-Up",      GROUP_UPPER_BODY, TRACK_PULL_UP,   0.08f,   0.20f,   MIN_PITCH, MIN_PITCH);
        _hints[EXERCISE_PULL_UP] = "HANG, THEN CHIN TO HANDS";

        Register(EXERCISE_SQUAT,        "Squats",       GROUP_LOWER_BODY, TRACK_RATIO_REP, 0.75f,   0.85f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_SIDE_LUNGE,   "Side Lunges",  GROUP_LOWER_BODY, TRACK_SIDE_LUNGE, 0.85f,  0.90f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_SQUAT_HOLD,   "Squat Hold",   GROUP_LOWER_BODY, TRACK_HOLD,      0.68f,   0.85f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_LUNGE,        "Lunge",        GROUP_LOWER_BODY, TRACK_RATIO_REP, 0.80f,   0.90f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_CALF_RAISE,   "Calf Raises",  GROUP_LOWER_BODY, TRACK_DELTA_REP, 0.04f,   0.015f,  MIN_PITCH, MIN_PITCH);
        _hints[EXERCISE_CALF_RAISE] = "RISE ON YOUR TOES";
        Register(EXERCISE_JUMP_SQUAT,   "Jump Squat",   GROUP_LOWER_BODY, TRACK_RATIO_REP, 0.80f,   1.03f,   MIN_PITCH, MIN_PITCH);

        Register(EXERCISE_SITUP,        "Sit ups",      GROUP_CORE,       TRACK_RATIO_REP, 0.30f,   0.33f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_PLANK,        "Plank",        GROUP_CORE,       TRACK_HOLD,      0.15f,   0.30f,   20f,       MIN_PITCH);
        Register(EXERCISE_RUSSIAN_TWIST, "Russian Twist", GROUP_CORE,     TRACK_HAND_SWEEP, 0.25f,  0.45f,   MIN_PITCH, MIN_PITCH);
        _hints[EXERCISE_RUSSIAN_TWIST] = "TWIST SIDE TO SIDE";
        Register(EXERCISE_SUPERMAN,     "Superman",     GROUP_CORE,       TRACK_HOLD,      0.15f,   0.30f,   MIN_PITCH, 60f); // prone, chest lifted, looking forward
        Register(EXERCISE_SHOULDER_TAP, "Shoulder Tap", GROUP_CORE,       TRACK_HAND_LIFT, 0.12f,   0.05f,   20f,       MIN_PITCH);
        _hints[EXERCISE_SHOULDER_TAP] = "LIFT A HAND";

        Register(EXERCISE_JUMPING_ROPE, "Jumping Rope", GROUP_CARDIO,     TRACK_RATIO_REP, 1.00f,   1.03f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_JUMPING_JACKS, "Jumping Jacks", GROUP_CARDIO,   TRACK_HANDS_UP,  0.05f,   0.35f,   MIN_PITCH, MIN_PITCH);
        _hints[EXERCISE_JUMPING_JACKS] = "HANDS OVERHEAD";
        Register(EXERCISE_HIGH_KNEES,   "High Knees",   GROUP_CARDIO,     TRACK_DELTA_REP, 0.02f,   0.005f,  MIN_PITCH, MIN_PITCH);
        _hints[EXERCISE_HIGH_KNEES] = "KEEP DRIVING YOUR KNEES";
        Register(EXERCISE_BURPEES,      "Burpees",      GROUP_CARDIO,     TRACK_RATIO_REP, 0.40f,   1.03f,   MIN_PITCH, MIN_PITCH);
    }

    private void Register(
        int id,
        string name,
        string group,
        int mode,
        float a,
        float b,
        float minPitch,
        float maxPitch,
        float minSidePitch = MIN_PITCH,
        float maxSidePitch = MIN_PITCH)
    {
        _names[id]   = name;
        _modes[id]   = mode;
        _threshA[id] = a;
        _threshB[id] = b;
        _groups[id] = group;
        _pitch[id]   = minPitch;
        _maxPitch[id] = maxPitch;
        _sidePitch[id] = minSidePitch;
        _sideMaxPitch[id] = maxSidePitch;
        int offset = id * 6;
        _defaultTuneValues[offset] = a;
        _defaultTuneValues[offset + 1] = b;
        _defaultTuneValues[offset + 2] = minPitch;
        _defaultTuneValues[offset + 3] = maxPitch;
        _defaultTuneValues[offset + 4] = minSidePitch;
        _defaultTuneValues[offset + 5] = maxSidePitch;
    }

    // ── Public API (called from UI buttons via SendCustomEvent) ──────

    public void Recalibrate()
    {
        if (_selectedExercise == EXERCISE_NONE) return;
        StartCalibration();
    }

    /// <summary>Starts the selected exercise, reusing the calibration from earlier if there is one.</summary>
    public void BeginExercise()
    {
        if (_selectedExercise == EXERCISE_NONE) return;
        if (_hasCalibration) StartTracking();
        else StartCalibration();
    }

    public bool HasCalibration()                { return _hasCalibration; }

    public void StopTracking()
    {
        _currentState = STATE_IDLE;
    }

    public void ResetExercise()
    {
        _currentState = STATE_IDLE;
        _selectedExercise = EXERCISE_NONE;
        _repCount = 0;
        _isInDownPhase = false;
        _smoothedInitialized = false;
        _holdTime = 0f;
        _isInHoldPosition = false;
        _hasActivity = false;
        ResetHandState();
    }

    public void ResetReps()
    {
        _repCount = 0;
        _isInDownPhase = false;
        ResetHandState();
    }

    public void SelectExercise(int exercise)
    {
        if (!IsAvailableExercise(exercise)) return;
        _currentState = STATE_IDLE;
        _selectedExercise = exercise;
        _repCount = 0;
        _isInDownPhase = false;
        _smoothedInitialized = false;
        _holdTime = 0f;
        _isInHoldPosition = false;
        _hasActivity = false;
        ResetHandState();
    }

    private void ResetHandState()
    {
        _lastSweepSide = 0;
        _lungeReady = false;
        _lungeSide = 0;
        _nextLungeSide = -1;
        _lungeHint = "CENTER";
    }

    public void SetExerciseValueA(int exercise, float a)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _threshA[exercise] = a;
    }

    /// <summary>Restores this exercise's registered tuning defaults for this player only.</summary>
    public void ResetExerciseTuning(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT || _defaultTuneValues == null) return;
        int offset = exercise * 6;
        _threshA[exercise] = _defaultTuneValues[offset];
        _threshB[exercise] = _defaultTuneValues[offset + 1];
        _pitch[exercise] = _defaultTuneValues[offset + 2];
        _maxPitch[exercise] = _defaultTuneValues[offset + 3];
        _sidePitch[exercise] = _defaultTuneValues[offset + 4];
        _sideMaxPitch[exercise] = _defaultTuneValues[offset + 5];
        if (exercise == _selectedExercise)
        {
            // A partial rep under the old thresholds must not complete under the defaults.
            _isInDownPhase = false;
            _isInHoldPosition = false;
            ResetHandState();
        }
    }

    public void SetExerciseValueB(int exercise, float b)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _threshB[exercise] = b;
    }

    public void SetExercisePitch(int exercise, float pitch)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _pitch[exercise] = pitch;
    }

    public void SetExerciseMaxPitch(int exercise, float maxPitch)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _maxPitch[exercise] = maxPitch;
    }

    public void SetExerciseSidePitch(int exercise, float sidePitch)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _sidePitch[exercise] = sidePitch;
    }

    public void SetExerciseSideMaxPitch(int exercise, float sideMaxPitch)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _sideMaxPitch[exercise] = sideMaxPitch;
    }

    // ── Read-only accessors ──────────────────────────────────────────

    public int GetAvailableExerciseCount() { return _availableExercises.Length; }

    public int GetAvailableExercise(int index)
    {
        return index >= 0 && index < _availableExercises.Length ? _availableExercises[index] : EXERCISE_NONE;
    }

    public bool IsAvailableExercise(int exercise)
    {
        for (int i = 0; i < _availableExercises.Length; i++)
            if (_availableExercises[i] == exercise) return true;
        return false;
    }

    public int GetCurrentState()                { return _currentState; }
    public int GetSelectedExercise()            { return _selectedExercise; }
    public int GetRepCount()                    { return _repCount; }
    public float GetCalibratedHeight()          { return _calibratedHeight; }
    public float GetRemainingCalibrationTime()  { return Mathf.Max(0f, calibrationDuration - _calibrationTimer); }
    public float GetSmoothedHeadHeight()        { return _smoothedHeadHeight; }
    public float GetHeadHeightPercentage()      { return (_calibratedHeight > 0f) ? _smoothedHeadHeight / _calibratedHeight : 0f; }
    public float GetHeadPitch()                 { return _headPitch; }
    public float GetHeadSidePitch()             { return _headSidePitch; }
    public float GetHoldTime()                  { return _holdTime; }
    /// <summary>Seconds since the player last did a rep or held the position, or -1 before they have started.</summary>
    public float GetSecondsSinceActivity() { return (_currentState == STATE_TRACKING && _hasActivity) ? Time.time - _lastActivityTime : -1f; }
    public bool GetIsInHoldPosition()           { return _isInHoldPosition; }
    public bool GetIsInDownPhase()              { return _isInDownPhase; }
    public float GetExerciseValueA(int exercise) { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _threshA[exercise] : 0f; }
    public float GetExerciseValueB(int exercise) { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _threshB[exercise] : 0f; }
    public float GetExercisePitch(int exercise)  { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _pitch[exercise]   : 0f; }
    public float GetExerciseMaxPitch(int exercise) { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _maxPitch[exercise] : 0f; }
    public float GetExerciseSidePitch(int exercise) { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _sidePitch[exercise] : 0f; }
    public float GetExerciseSideMaxPitch(int exercise) { return (exercise >= 0 && exercise < EXERCISE_COUNT) ? _sideMaxPitch[exercise] : 0f; }

    /// <summary>Returns the display name for an exercise ID.</summary>
    public string GetExerciseName(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return "—";
        return _names[exercise];
    }

    /// <summary>Returns true if the exercise is hold/time-based rather than rep-based.</summary>
    public bool IsHoldExercise(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return false;
        return _modes[exercise] == TRACK_HOLD;
    }

    /// <summary>True when the HUD gauge of head height against the thresholds describes this exercise.</summary>
    public bool UsesHeadGauge(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return false;
        return _modes[exercise] == TRACK_RATIO_REP || _modes[exercise] == TRACK_DELTA_REP || _modes[exercise] == TRACK_HOLD || _modes[exercise] == TRACK_PULL_UP || _modes[exercise] == TRACK_HAND_SWEEP;
    }

    /// <summary>True when the head must stay between A/B, rather than cross them to complete a rep.</summary>
    public bool UsesHeadZone(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return false;
        return _modes[exercise] == TRACK_HOLD || _modes[exercise] == TRACK_HAND_SWEEP;
    }

    public bool IsDeltaExercise(int exercise)
    {
        return exercise >= 0 && exercise < EXERCISE_COUNT && _modes[exercise] == TRACK_DELTA_REP;
    }

    // The gauge plots a value that rises as the player goes up. Pull-ups plot the head's closeness to the hands
    // (offset minus gap) so the hang line sits below the chin line like the down/up lines of the other exercises.
    private const float PULL_UP_GAUGE_OFFSET = 1.5f;

    /// <summary>Gauge line where the rep arms (upper line for delta exercises).</summary>
    public float GetGaugeLineA(int exercise)
    {
        if (IsPullUp(exercise)) return PULL_UP_GAUGE_OFFSET - GetExerciseValueB(exercise);
        if (IsDeltaExercise(exercise)) return _calibratedHeight > 0f ? 1f + GetExerciseValueA(exercise) / _calibratedHeight : 1f;
        return GetExerciseValueA(exercise);
    }

    /// <summary>Gauge line where the rep completes (lower line for delta exercises).</summary>
    public float GetGaugeLineB(int exercise)
    {
        if (IsPullUp(exercise)) return PULL_UP_GAUGE_OFFSET - GetExerciseValueA(exercise);
        if (IsDeltaExercise(exercise)) return _calibratedHeight > 0f ? 1f + GetExerciseValueB(exercise) / _calibratedHeight : 1f;
        return GetExerciseValueB(exercise);
    }

    /// <summary>Current value for the gauge marker, on the same scale as the gauge lines.</summary>
    public float GetGaugeValue(int exercise)
    {
        if (IsPullUp(exercise)) return PULL_UP_GAUGE_OFFSET - _pullUpGap;
        return GetHeadHeightPercentage();
    }

    private bool IsPullUp(int exercise)
    {
        return exercise >= 0 && exercise < EXERCISE_COUNT && _modes[exercise] == TRACK_PULL_UP;
    }

    /// <summary>Returns the prompt for exercises that have no head height gauge.</summary>
    public string GetExerciseHint(int exercise)
    {
        if (exercise == EXERCISE_SIDE_LUNGE) return _lungeHint;
        if (exercise < 0 || exercise >= EXERCISE_COUNT || _hints[exercise] == null) return "";
        return _hints[exercise];
    }

    /// <summary>Returns the category/group for an exercise ID.</summary>
    public string GetExerciseGroup(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return "—";
        return _groups[exercise];
    }

    // ── Calibration ──────────────────────────────────────────────────

    private void StartCalibration()
    {
        _currentState = STATE_CALIBRATING;
        _calibrationTimer = 0f;
        _calibrationPosAccum = Vector3.zero;
        _calibrationSampleCount = 0;
    }

    private void ProcessCalibration()
    {
        _calibrationPosAccum += GetHeadPositionAboveFeet();
        _calibrationSampleCount++;
        _calibrationTimer += Time.deltaTime;

        if (_calibrationTimer >= calibrationDuration)
        {
            FinishCalibration();
        }
    }

    private void FinishCalibration()
    {
        if (_calibrationSampleCount > 0)
        {
            _calibratedPosition = _calibrationPosAccum / _calibrationSampleCount;
            _calibratedHeight = _calibratedPosition.y;
            _hasCalibration = _calibratedHeight > 0f;
        }
        // A calibration that measured nothing leaves the previous one (if any) in place.
        if (!_hasCalibration)
        {
            _currentState = STATE_IDLE;
            return;
        }
        StartTracking();
    }

    private void StartTracking()
    {
        _calibratedYaw = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation.eulerAngles.y;
        _lungeOrigin = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;

        _currentState = STATE_TRACKING;
        _isInDownPhase = false;
        _repCount = 0;
        _lastRepTime = Time.time;
        _smoothedInitialized = false;
        _holdTime = 0f;
        _isInHoldPosition = false;
        _hasActivity = false;
        ResetHandState();
    }

    // Measured from the player's feet so the thresholds don't depend on where the floor is in world space.
    private Vector3 GetHeadPositionAboveFeet()
    {
        Vector3 head = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        head.y -= _localPlayer.GetPosition().y;
        return head;
    }

    // ── Tracking Engine ──────────────────────────────────────────────

    private void ProcessTracking()
    {
        if (_selectedExercise < 0 || _selectedExercise >= EXERCISE_COUNT || _calibratedHeight <= 0f)
        {
            _currentState = STATE_IDLE;
            return;
        }

        VRCPlayerApi.TrackingData headData =
            _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);

        float rawHeight = headData.position.y - _localPlayer.GetPosition().y;

        if (!_smoothedInitialized)
        {
            _smoothedHeadHeight = rawHeight;
            _smoothedInitialized = true;
        }
        else
        {
            _smoothedHeadHeight = Mathf.Lerp(
                _smoothedHeadHeight, rawHeight, Time.deltaTime * positionSmoothing);
        }

        _headPitch = ExtractPitch(headData.rotation);
        _headSidePitch = ExtractSidePitch(headData.rotation);

        // Data-driven dispatch — no per-exercise switch needed
        int   mode = _modes[_selectedExercise];
        float a    = _threshA[_selectedExercise];
        float b    = _threshB[_selectedExercise];
        float p    = _pitch[_selectedExercise];
        float pMax = _maxPitch[_selectedExercise];
        float sp    = _sidePitch[_selectedExercise];
        float spMax = _sideMaxPitch[_selectedExercise];

        UpdateHandGate(mode, _selectedExercise);

        switch (mode)
        {
            case TRACK_RATIO_REP:
                TrackRatioRep(_smoothedHeadHeight / _calibratedHeight, a, b, p, pMax, sp, spMax);
                break;
            case TRACK_DELTA_REP:
                TrackDeltaRep(_smoothedHeadHeight, a, b, p, pMax, sp, spMax);
                break;
            case TRACK_HOLD:
                TrackHold(_smoothedHeadHeight / _calibratedHeight, a, b, p, pMax, sp, spMax);
                break;
            case TRACK_PULL_UP:
                TrackPullUp(headData, a, b);
                break;
            case TRACK_HAND_LIFT:
                TrackHandLift(_smoothedHeadHeight / _calibratedHeight, a, b, p, pMax);
                break;
            case TRACK_HANDS_UP:
                TrackHandsUp(headData, a, b);
                break;
            case TRACK_HAND_SWEEP:
                TrackHandSweep(headData, _smoothedHeadHeight / _calibratedHeight, a, b, p, pMax, sp, spMax);
                break;
            case TRACK_SIDE_LUNGE:
                // Use the same tracking sample for height and lateral position, not a delayed height
                // against an instantaneous sideways shift (which can miss the bottom of a lunge).
                TrackSideLunge(headData, rawHeight / _calibratedHeight, a, b);
                break;
        }
    }

    // Exercises with a hand gap limit (e.g. diamond push-up) only start a rep while the hands are that close.
    private void UpdateHandGate(int mode, int exercise)
    {
        float maxGap = _handGap[exercise];
        if (maxGap <= 0f)
        {
            _handGateOk = true;
            return;
        }
        Vector3 left = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        Vector3 right = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        _handGateOk = Vector3.Distance(left, right) <= maxGap;
    }

    private float ExtractPitch(Quaternion rotation)
    {
        Vector3 euler = rotation.eulerAngles;
        float pitch = euler.x;
        if (pitch > 180f) pitch -= 360f;
        return pitch;
    }

    private float ExtractSidePitch(Quaternion rotation)
    {
        Vector3 euler = rotation.eulerAngles;
        float sidePitch = euler.z;
        if (sidePitch > 180f) sidePitch -= 360f;
        return sidePitch;
    }

    // ── Generic Tracking Methods ─────────────────────────────────────
    private void TrackRatioRep(
        float headRatio,
        float downRatio,
        float upRatio,
        float minPitch,
        float maxPitch,
        float minSidePitch,
        float maxSidePitch)
    {
        bool pitchOk     = IsPitchInRange(minPitch, maxPitch);
        bool sidePitchOk = IsSidePitchInRange(minSidePitch, maxSidePitch);

        if (!_isInDownPhase)
        {
            if (headRatio < downRatio && pitchOk && sidePitchOk && _handGateOk)
                _isInDownPhase = true;
        }
        else if (headRatio > upRatio)
        {
            _isInDownPhase = false;
            CountRep();
        }
    }

    private void TrackDeltaRep(
        float headHeight,
        float upDelta,
        float downDelta,
        float minPitch,
        float maxPitch,
        float minSidePitch,
        float maxSidePitch)
    {
        if (!IsPitchInRange(minPitch, maxPitch) || !IsSidePitchInRange(minSidePitch, maxSidePitch)) return;

        float delta = headHeight - _calibratedHeight;

        if (!_isInDownPhase)
        {
            if (delta > upDelta)
                _isInDownPhase = true;
        }
        else if (delta < downDelta)
        {
            _isInDownPhase = false;
            CountRep();
        }
    }

    private void TrackHold(
        float headRatio,
        float minRatio,
        float maxRatio,
        float minPitch,
        float maxPitch,
        float minSidePitch,
        float maxSidePitch)
    {
        bool  belowMax  = headRatio < maxRatio;
        bool  aboveMin  = headRatio > minRatio;
        bool  pitchOk   = IsPitchInRange(minPitch, maxPitch);
        bool  sidePitchOk = IsSidePitchInRange(minSidePitch, maxSidePitch);

        _isInHoldPosition = belowMax && aboveMin && pitchOk && sidePitchOk;
        if (_isInHoldPosition)
        {
            _holdTime += Time.deltaTime;
            MarkActivity();
        }
    }

    // ── Hand / lateral tracking ──────────────────────────────────────

    // One rep per lowered lateral lunge and upright return. A squat in place is not a side lunge.
    // Lateral thresholds scale with standing height; either side may be used, with no foot trackers required.
    private void TrackSideLunge(VRCPlayerApi.TrackingData headData, float headRatio, float downRatio, float upRatio)
    {
        float signedSide = Vector3.Dot(headData.position - _lungeOrigin,
            Quaternion.Euler(0f, _calibratedYaw, 0f) * Vector3.right) / _calibratedHeight;
        float side = Mathf.Abs(signedSide);
        // Separate outward/centre limits provide hysteresis, scaled to the player's height.
        bool atCentre = side <= 0.10f;
        bool centred = headRatio >= upRatio && atCentre;

        if (!_lungeReady)
        {
            if (centred) _lungeReady = true;
            _lungeHint = !atCentre ? "CENTER" : !centred ? "STAND UP" : "MOVE LEFT";
            return;
        }
        if (!_isInDownPhase)
        {
            int direction = side > 0.10f ? (signedSide < 0f ? -1 : 1) : _nextLungeSide;
            _lungeHint = direction < 0 ? "MOVE LEFT" : "MOVE RIGHT";
            if (side >= 0.12f)
            {
                _lungeHint = "LOWER";
                if (headRatio <= downRatio)
                {
                    _isInDownPhase = true;
                    _lungeSide = signedSide < 0f ? -1 : 1;
                    _lungeHint = "CENTER";
                }
            }
        }
        else if (centred)
        {
            _isInDownPhase = false;
            CountRep();
            _nextLungeSide = -_lungeSide;
            _lungeHint = _nextLungeSide < 0 ? "MOVE LEFT" : "MOVE RIGHT";
        }
        else
        {
            _lungeHint = atCentre ? "STAND UP" : "CENTER";
        }
    }

    // Pull-up: keep both hands above calibrated standing head height, hang, then pull within chinGap.
    private void TrackPullUp(VRCPlayerApi.TrackingData headData, float chinGap, float hangGap)
    {
        float feetY = _localPlayer.GetPosition().y;
        float leftHeight = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position.y - feetY;
        float rightHeight = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position.y - feetY;
        TrackPullUpHeights(headData.position.y - feetY, leftHeight, rightHeight, chinGap, hangGap);
    }

    private void TrackPullUpHeights(float headHeight, float leftHeight, float rightHeight, float chinGap, float hangGap)
    {
        float gap = (leftHeight + rightHeight) * 0.5f - headHeight;
        _pullUpGap = gap;

        // All heights use the same feet-relative frame as calibration.
        bool handsDropped = _isInDownPhase
            && (leftHeight < _pullUpLeftHeight - PULL_UP_HAND_DROP_TOLERANCE
                || rightHeight < _pullUpRightHeight - PULL_UP_HAND_DROP_TOLERANCE);
        if (leftHeight <= _calibratedHeight || rightHeight <= _calibratedHeight || handsDropped)
        {
            // Dropping either hand invalidates the hang; require a fresh one before counting.
            _isInDownPhase = false;
            return;
        }

        if (!_isInDownPhase)
        {
            if (gap > hangGap)
            {
                _pullUpLeftHeight = leftHeight;
                _pullUpRightHeight = rightHeight;
                _isInDownPhase = true;
            }
        }
        else
        {
            // Only head movement towards the original bar height can complete the rep.
            // Even tolerated hand movement must not move the target (or the HUD gauge).
            _pullUpGap = (_pullUpLeftHeight + _pullUpRightHeight) * 0.5f - headHeight;
            if (_pullUpGap < chinGap && gap < chinGap)
            {
                _isInDownPhase = false;
                CountRep();
            }
        }
    }

    // Plank shoulder taps: a rep each time one hand comes off the floor, re-armed when the hands are level again.
    private void TrackHandLift(float headRatio, float liftHeight, float levelHeight, float minPitch, float maxPitch)
    {
        float leftY = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position.y;
        float rightY = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position.y;
        float diff = Mathf.Abs(leftY - rightY);

        if (!_isInDownPhase)
        {
            if (diff > liftHeight && headRatio < HAND_LIFT_MAX_RATIO && IsPitchInRange(minPitch, maxPitch))
            {
                _isInDownPhase = true;
                CountRep();
            }
        }
        else if (diff < levelHeight)
        {
            _isInDownPhase = false;
        }
    }

    // Jumping jacks: both hands above the head, then both back down below it.
    private void TrackHandsUp(VRCPlayerApi.TrackingData headData, float aboveHead, float belowHead)
    {
        float headY = headData.position.y;
        float leftRel = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position.y - headY;
        float rightRel = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position.y - headY;

        if (!_isInDownPhase)
        {
            if (leftRel > aboveHead && rightRel > aboveHead) _isInDownPhase = true;
        }
        else if (leftRel < -belowHead && rightRel < -belowHead)
        {
            _isInDownPhase = false;
            CountRep();
        }
    }

    // Russian twist: the hands' midpoint swings to the other side of the head (in the calibrated facing direction).
    private void TrackHandSweep(VRCPlayerApi.TrackingData headData, float headRatio,
        float minRatio, float maxRatio, float minPitch, float maxPitch, float minSidePitch, float maxSidePitch)
    {
        _isInHoldPosition = headRatio > minRatio && headRatio < maxRatio
            && IsPitchInRange(minPitch, maxPitch) && IsSidePitchInRange(minSidePitch, maxSidePitch);
        if (!_isInHoldPosition)
        {
            // Leaving the target zone breaks the sequence; re-enter before starting a new twist.
            _lastSweepSide = 0;
            return;
        }

        Vector3 left = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        Vector3 right = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        Vector3 mid = (left + right) * 0.5f - headData.position;
        float side = Vector3.Dot(mid, Quaternion.Euler(0f, _calibratedYaw, 0f) * Vector3.right);

        int newSide = 0;
        if (side > HAND_SWEEP_SIDE_DISTANCE) newSide = 1;
        else if (side < -HAND_SWEEP_SIDE_DISTANCE) newSide = -1;
        if (newSide == 0 || newSide == _lastSweepSide) return;

        bool switched = _lastSweepSide != 0;
        _lastSweepSide = newSide;
        if (switched) CountRep();
    }

    private bool IsPitchInRange(float minPitch, float maxPitch)
    {
        if (minPitch > MIN_PITCH && _headPitch < minPitch) return false;
        if (maxPitch > MIN_PITCH && _headPitch > maxPitch) return false;
        return true;
    }

    private bool IsSidePitchInRange(float minSidePitch, float maxSidePitch)
    {
        if (minSidePitch > MIN_PITCH && _headSidePitch < minSidePitch) return false;
        if (maxSidePitch > MIN_PITCH && _headSidePitch > maxSidePitch) return false;
        return true;
    }

    private void CountRep()
    {
        if (Time.time - _lastRepTime < minRepInterval) return;
        AddRep();
    }

    private void MarkActivity()
    {
        _hasActivity = true;
        _lastActivityTime = Time.time;
    }

    private void AddRep()
    {
        _repCount++;
        _lastRepTime = Time.time;
        MarkActivity();
        if (repCompleteSFX != null)
        {
            repCompleteSFX.Play();
        }
    }
}
