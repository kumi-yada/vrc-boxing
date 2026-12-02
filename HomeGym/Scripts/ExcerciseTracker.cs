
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
///   3. Register the exercise in InitExercises().
///   4. Add a public Select*() method (required by VRC SendCustomEvent).
/// </summary>
[AddComponentMenu("HomeGym/Exercise Tracker")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExcerciseTracker : UdonSharpBehaviour
{
    // ── Exercise IDs (used as array indices) ─────────────────────────
    public const int EXERCISE_NONE = -1;
    public const int EXERCISE_PUSHUP = 0;
    public const int EXERCISE_SQUAT = 1;
    public const int EXERCISE_SITUP = 2;
    public const int EXERCISE_JUMPING_ROPE = 3;
    public const int EXERCISE_PLANK = 4;
    public const int EXERCISE_SQUAT_HOLD = 5;
    public const int EXERCISE_COUNT = 6;

    // ── Tracker state constants ──────────────────────────────────────
    public const int STATE_IDLE = 0;
    public const int STATE_CALIBRATING = 1;
    public const int STATE_TRACKING = 2;

    // ── Tracking mode constants ──────────────────────────────────────
    // Determines how head position is evaluated for each exercise.
    private const int TRACK_RATIO_REP = 0;  // rep counting on head height / calibrated standing height
    private const int TRACK_DELTA_REP = 1;  // rep counting on head height - calibrated standing height (m)
    private const int TRACK_HOLD      = 2;  // hold position for time

    // ── Exercise groups ──────────────────────────────────────────────
    public const string GROUP_UPPER_BODY = "Upper Body";
    public const string GROUP_CORE       = "Core";
    public const string GROUP_LEGS       = "Legs";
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
    [SerializeField] private AudioSource repCompleteSFX;

    // ── Exercise Config (populated in InitExercises) ────────────────
    private string[] _names;
    private int[]    _modes;
    private float[]  _threshA;  // down ratio | min ratio | jump-up delta (m)
    private float[]  _threshB;  // up ratio   | max ratio | jump-down delta (m)
    private float[]  _pitch;    // min pitch (0 = no pitch check)
    private float[]  _maxPitch; // max pitch (> min pitch = enabled)
    private float[]  _sidePitch;    // min sideways pitch/roll (0 = no check)
    private float[]  _sideMaxPitch; // max sideways pitch/roll (> min = enabled)
    private string[] _groups;   // display group/category per exercise

    // ── Internal State ───────────────────────────────────────────────
    private VRCPlayerApi _localPlayer;
    private int _currentState = STATE_IDLE;
    private int _selectedExercise = EXERCISE_NONE;
    private int _repCount;

    // Calibration
    private float _calibratedHeight;
    private Vector3 _calibratedPosition;
    private float _calibrationTimer;
    private Vector3 _calibrationPosAccum;
    private int _calibrationSampleCount;

    // Rep detection
    private bool _isInDownPhase;
    private float _lastRepTime;

    // Smoothed head tracking
    private float _smoothedHeadHeight;
    private bool _smoothedInitialized;
    private float _headPitch;
    private float _headSidePitch;

    // Hold exercises
    private float _holdTime;
    private bool _isInHoldPosition;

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
        _groups  = new string[EXERCISE_COUNT];

        // A/B are fractions of the calibrated standing head height, derived from the
        // original metre values tuned for a ~1.65 m standing eye height.
        //       ID                     Name            Group             Mode             A        B        MinPitch   MaxPitch   MinSidePitch MaxSidePitch
        Register(EXERCISE_PUSHUP,       "Push-Up",      GROUP_UPPER_BODY, TRACK_RATIO_REP, 0.15f,   0.24f,   20f,       MIN_PITCH);
        Register(EXERCISE_SITUP,        "Sit-Up",       GROUP_CORE,       TRACK_RATIO_REP, 0.21f,   0.24f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_PLANK,        "Plank",        GROUP_CORE,       TRACK_HOLD,      0.19f,   0.29f,   20f,       MIN_PITCH);
        Register(EXERCISE_SQUAT_HOLD,   "Squat Hold",   GROUP_LEGS,       TRACK_HOLD,      0.68f,   0.85f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_SQUAT,        "Squat",        GROUP_LEGS,       TRACK_RATIO_REP, 0.75f,   0.85f,   MIN_PITCH, MIN_PITCH);
        Register(EXERCISE_JUMPING_ROPE, "Jumping Rope", GROUP_CARDIO,     TRACK_RATIO_REP, 1.00f,   1.03f,   MIN_PITCH, MIN_PITCH);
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
    }

    // ── Public API (called from UI buttons via SendCustomEvent) ──────

    public void Recalibrate()
    {
        if (_selectedExercise == EXERCISE_NONE) return;
        StartCalibration();
    }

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
    }

    public void ResetReps()
    {
        _repCount = 0;
        _isInDownPhase = false;
    }

    public void SelectExercise(int exercise)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _currentState = STATE_IDLE;
        _selectedExercise = exercise;
        _repCount = 0;
        _isInDownPhase = false;
        _smoothedInitialized = false;
        _holdTime = 0f;
        _isInHoldPosition = false;
    }


    public void SetExerciseValueA(int exercise, float a)
    {
        if (exercise < 0 || exercise >= EXERCISE_COUNT) return;
        _threshA[exercise] = a;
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
        }

        _currentState = STATE_TRACKING;
        _isInDownPhase = false;
        _repCount = 0;
        _lastRepTime = Time.time;
        _smoothedInitialized = false;
        _holdTime = 0f;
        _isInHoldPosition = false;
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
        }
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
            if (headRatio < downRatio && pitchOk && sidePitchOk)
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
        }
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

        _repCount++;
        _lastRepTime = Time.time;
        if (repCompleteSFX != null)
        {
            repCompleteSFX.Play();
        }
    }
}
