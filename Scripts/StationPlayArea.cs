using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Shared entry flow for every training station: step into the area, punch a
// mode and a difficulty on the station's pads, hold a guard while the play height is calibrated, play.
// The avatar is scaled so the head in guard stance sits at PLAY_EYE_HEIGHT, which
// is what all station geometry is built around; the original height comes back
// when the player leaves the area. Leaving mid-game pauses it, and a paused game
// automatically recalibrates and resumes when the player returns, since the avatar
// was restored in between. The mode and difficulty stay locked until the pause expires. Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationPlayArea : UdonSharpBehaviour
{
    public const float PLAY_EYE_HEIGHT = 1.6f;
    public const float PUNCH_HEIGHT = 1.4f;

    public const int AREA_IDLE = 0;
    public const int AREA_CALIBRATING = 1;
    public const int AREA_SETTLING = 2;
    public const int AREA_PLAYING = 3;
    public const int AREA_PAUSED = 4;

    // picked on the station's difficulty pads before a game starts; each mode scales its own pace and
    // strictness by it, and PlayerProgress pays more XP for the harder ones
    public const int DIFFICULTY_EASY = 0;
    public const int DIFFICULTY_MEDIUM = 1;
    public const int DIFFICULTY_HARD = 2;
    public const int DIFFICULTY_COUNT = 3;

    // what the calibration currently asks of the player, shown under the calibration prompt (StatusText)
    private const int CAL_RELAXED_GUARD = 0;
    private const int CAL_TRACKING_LOST = 1;
    private const int CAL_STAND_UP = 2;
    private const int CAL_STAND_STILL = 3;
    private const int CAL_RAISE_GUARD = 4;
    private const int CAL_HOLD_STILL = 5;

    public const string EVENT_START = "_OnAreaGameStart";
    public const string EVENT_RESUME = "_OnAreaGameResume";
    public const string EVENT_PAUSE = "_OnAreaGamePause";
    public const string EVENT_ABORT = "_OnAreaGameAbort";

    [Header("Area (local XZ box centred on this transform)")]
    public Vector2 size = new Vector2(1.2f, 1.2f);
    public float exitMargin = 0.3f;
    public float exitGrace = 1.5f;

    [Header("Calibration (tolerances in m at play height)")]
    public float calibrationDuration = 2.5f;
    public float settleDuration = 1f;
    public float maxMove = 0.2f;
    public float handTolerance = 0.1f;
    public float headTolerance = 0.06f;
    public float guardMaxDrop = 0.6f;
    [Tooltip("Tracked head height must reach this fraction of the avatar eye height, so a crouch is not calibrated as standing. 0 disables.")]
    public float minUprightRatio = 0.8f;

    [Header("Pause")]
    public float pauseTimeout = 60f;

    [Header("Feedback")]
    public Renderer floorMarker;
    public Color idleColor = new Color(0.1f, 0.6f, 0.7f, 0.12f);
    public Color insideColor = new Color(0.1f, 0.95f, 1f, 0.3f);
    public Color playingColor = new Color(0.1f, 0.95f, 1f, 0.06f);
    public Color pausedColor = new Color(1f, 0.55f, 0f, 0.3f);
    public SfxSource audioSource;
    [Tooltip("Loops for as long as the calibration runs")]
    public AudioClip calibrateLoopClip;
    [Tooltip("Played whenever a station game starts (not on a resume after a pause)")]
    public AudioClip gameStartClip;
    [Tooltip("Played by the stations when a game finishes (PlayEndGong)")]
    public AudioClip gameEndClip;

    [HideInInspector] public UdonSharpBehaviour station;

    private int state = AREA_IDLE;
    private bool inside;
    private float outsideSince = -1f;
    private bool resumeAfterCalibration;
    private float pausedAt;
    private float settleEndsAt;

    private float calStartedAt;
    private Vector3 calRootStart;
    private int calSamples;
    private float calSumHead;
    private Vector3 calSumL;
    private Vector3 calSumR;
    private int calMessage = CAL_RELAXED_GUARD;
    private Vector3 sampleL;
    private Vector3 sampleR;
    private Vector3 guardL;
    private Vector3 guardR;

    private bool scaled;
    private float originalEyeHeight;
    private float appliedEyeHeight;
    private float appliedAt;

    private Material floorMat;
    private int floorLook = -1;

    // Scene object, looked up by name in Start, for the difficulty names the modes show (DifficultyText) and the
    // status line (StatusText); they are re-read from its tables only when the language changes, and are English
    // without the manager or a key.
    private LocalizationManager localization;
    private int textLanguage = -1;
    private string[] txtDifficulties = { "EASY", "MEDIUM", "HARD" };
    private string txtVrOnly = "VR ONLY";
    private string txtCalibrating = "RAISE YOUR GUARD, HOLD STILL";
    private string[] txtCalMessages = { "HOLD A RELAXED GUARD", "TRACKING LOST", "STAND UP STRAIGHT", "STAND STILL", "RAISE YOUR GUARD", "HOLD STILL" };
    private string txtGetReady = "GET READY";
    private string txtPausedStepIn = "PAUSED - STEP BACK IN";
    private string txtSelectMode = "SELECT A MODE";

    void Start()
    {
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
        textLanguage = -1; // anything read before the manager was found is plain English
        if (floorMarker != null) floorMat = floorMarker.material;
        UpdateFloor();
    }

    void Update()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        float now = Time.time;

        bool wasInside = inside;
        UpdateInside(player, now);
        if (wasInside && !inside) OnLeft();

        if (state == AREA_CALIBRATING) TickCalibration(player, now);
        else if (state == AREA_SETTLING && now >= settleEndsAt) BeginPlay();
        else if (state == AREA_PAUSED) TickPause(now);
        UpdateFloor();
    }

    private void TickPause(float now)
    {
        // Expiry wins even on the frame the player returns. RequestStart still checks
        // VR and area membership, and calibrates before sending the resume event.
        if (now - pausedAt >= pauseTimeout)
        {
            state = AREA_IDLE;
            resumeAfterCalibration = false;
            Fire(EVENT_ABORT);
        }
        else if (inside) RequestStart();
    }

    public override void OnAvatarChanged(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        // the new avatar brings its own height, so the saved one no longer applies
        // and the calibration that scaled the old one is stale
        scaled = false;
        if (state == AREA_PLAYING) Pause();
        else if (state == AREA_CALIBRATING || state == AREA_SETTLING) CancelCalibration();
    }

    public bool IsInside() { return inside; }
    public int GetState() { return state; }
    public Vector3 GuardLeft() { return guardL; }
    public Vector3 GuardRight() { return guardR; }
    public Vector3 LastSampleLeft() { return sampleL; }
    public Vector3 LastSampleRight() { return sampleR; }

    public bool CanStart()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || !player.IsUserInVR() || !inside) return false;
        return state == AREA_IDLE || (state == AREA_PAUSED && Time.time - pausedAt < pauseTimeout);
    }

    public bool RequestStart()
    {
        if (!CanStart()) return false;
        resumeAfterCalibration = state == AREA_PAUSED;
        state = AREA_CALIBRATING;
        StartCalibrationLoop();
        RestartCapture(Networking.LocalPlayer, CAL_RELAXED_GUARD);
        return true;
    }

    // the stations call this when a run finishes (not when it is aborted)
    public void PlayEndGong()
    {
        Play(gameEndClip);
    }

    public void NotifyGameOver()
    {
        state = AREA_IDLE;
        resumeAfterCalibration = false;
    }

    // The play area's prompt for the local player, in the current language; empty while a game is being played.
    public string StatusText()
    {
        RefreshTexts();
        VRCPlayerApi player = Networking.LocalPlayer;
        if (inside && Utilities.IsValid(player) && !player.IsUserInVR()) return txtVrOnly;
        if (state == AREA_CALIBRATING)
        {
            float left = Mathf.Max(0f, calibrationDuration - (Time.time - calStartedAt));
            return string.Format("{0}\n{1}  {2:0.0}s", txtCalibrating, txtCalMessages[calMessage], left);
        }
        if (state == AREA_SETTLING) return txtGetReady;
        if (state == AREA_PAUSED) return txtPausedStepIn;
        if (state == AREA_PLAYING) return "";
        return inside ? txtSelectMode : "";
    }

    // The English name of a difficulty, the fallback for DifficultyText and for anything without a play area.
    public static string DifficultyName(int difficulty)
    {
        // a switch, not a static array: statics are per-behaviour in Udon, and other behaviours call this
        switch (difficulty)
        {
            case DIFFICULTY_EASY: return "EASY";
            case DIFFICULTY_HARD: return "HARD";
            default: return "MEDIUM";
        }
    }

    // The Localization key of a difficulty's name (stations.difficulty.*).
    public static string DifficultyKey(int difficulty)
    {
        switch (difficulty)
        {
            case DIFFICULTY_EASY: return "stations.difficulty.easy";
            case DIFFICULTY_HARD: return "stations.difficulty.hard";
            default: return "stations.difficulty.medium";
        }
    }

    // The name of a difficulty in the current language, English without the Localization manager or the key.
    public string DifficultyText(int difficulty)
    {
        RefreshTexts();
        return txtDifficulties[Mathf.Clamp(difficulty, 0, DIFFICULTY_COUNT - 1)];
    }

    // Re-reads the difficulty names and status texts from the Localization tables when the language has changed.
    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == textLanguage) return;
        textLanguage = language;
        for (int i = 0; i < DIFFICULTY_COUNT; i++) txtDifficulties[i] = TranslateOr(DifficultyKey(i), DifficultyName(i));
        txtVrOnly = TranslateOr("stations.vronly", "VR ONLY");
        txtCalibrating = TranslateOr("stations.calibrating", "RAISE YOUR GUARD, HOLD STILL");
        txtCalMessages[CAL_RELAXED_GUARD] = TranslateOr("stations.calibrate.relaxedguard", "HOLD A RELAXED GUARD");
        txtCalMessages[CAL_TRACKING_LOST] = TranslateOr("stations.calibrate.trackinglost", "TRACKING LOST");
        txtCalMessages[CAL_STAND_UP] = TranslateOr("stations.calibrate.standup", "STAND UP STRAIGHT");
        txtCalMessages[CAL_STAND_STILL] = TranslateOr("stations.calibrate.standstill", "STAND STILL");
        txtCalMessages[CAL_RAISE_GUARD] = TranslateOr("stations.calibrate.raiseguard", "RAISE YOUR GUARD");
        txtCalMessages[CAL_HOLD_STILL] = TranslateOr("stations.calibrate.holdstill", "HOLD STILL");
        txtGetReady = TranslateOr("stations.getready", "GET READY");
        txtPausedStepIn = TranslateOr("stations.paused.stepin", "PAUSED - STEP BACK IN");
        txtSelectMode = TranslateOr("stations.selectmode", "SELECT A MODE");
    }

    // The text of `key` in the current language, or the English fallback without the manager or the key.
    private string TranslateOr(string key, string english)
    {
        if (localization == null) return english;
        string text = localization.GetText(key);
        return text == key ? english : text;
    }

    // a mode's tuning value for a difficulty from its easy/medium/hard table; fallback if the table is empty
    public static float ForDifficulty(float[] values, int difficulty, float fallback)
    {
        if (values == null || values.Length == 0) return fallback;
        return values[Mathf.Clamp(difficulty, 0, values.Length - 1)];
    }

    public bool InGuard(VRCPlayerApi player, float radius)
    {
        if (!SampleGuard(player)) return false;
        return Vector3.Distance(sampleL, guardL) <= radius && Vector3.Distance(sampleR, guardR) <= radius;
    }

    // head-relative hand offsets in the player's yaw frame, so guard checks
    // survive the player turning in place
    public bool SampleGuard(VRCPlayerApi player)
    {
        Vector3 head = player.GetBonePosition(HumanBodyBones.Head);
        Vector3 lh = player.GetBonePosition(HumanBodyBones.LeftHand);
        Vector3 rh = player.GetBonePosition(HumanBodyBones.RightHand);
        if (head == Vector3.zero || lh == Vector3.zero || rh == Vector3.zero) return false;
        Quaternion inv = Quaternion.Inverse(player.GetRotation());
        sampleL = inv * (lh - head);
        sampleR = inv * (rh - head);
        return true;
    }

    private void UpdateInside(VRCPlayerApi player, float now)
    {
        Vector3 local = transform.InverseTransformPoint(player.GetPosition());
        float margin = inside ? exitMargin : 0f;
        bool within = Mathf.Abs(local.x) <= size.x * 0.5f + margin
                   && Mathf.Abs(local.z) <= size.y * 0.5f + margin
                   && Mathf.Abs(local.y) < 1.5f;
        if (within)
        {
            inside = true;
            outsideSince = -1f;
            return;
        }
        if (!inside) return;
        // lunging into a punch or a deep slip can swing the player capsule past
        // the edge, so during play only a sustained exit counts as leaving
        if (state == AREA_PLAYING)
        {
            if (outsideSince < 0f) outsideSince = now;
            if (now - outsideSince < exitGrace) return;
        }
        inside = false;
        outsideSince = -1f;
    }

    private void OnLeft()
    {
        if (state == AREA_PLAYING) Pause();
        else if (state == AREA_CALIBRATING || state == AREA_SETTLING) CancelCalibration();
        RestoreHeight();
    }

    private void Pause()
    {
        state = AREA_PAUSED;
        pausedAt = Time.time;
        Fire(EVENT_PAUSE);
    }

    private void CancelCalibration()
    {
        StopCalibrationLoop();
        state = resumeAfterCalibration ? AREA_PAUSED : AREA_IDLE;
        pausedAt = Time.time;
    }

    private void RestartCapture(VRCPlayerApi player, int message)
    {
        calSamples = 0;
        calSumHead = 0f;
        calSumL = Vector3.zero;
        calSumR = Vector3.zero;
        calStartedAt = Time.time;
        calRootStart = player.GetPosition();
        calMessage = message;
    }

    private void TickCalibration(VRCPlayerApi player, float now)
    {
        float head = HeadHeight(player);
        if (head <= 0.05f || !SampleGuard(player)) { RestartCapture(player, CAL_TRACKING_LOST); return; }
        if (head < player.GetAvatarEyeHeightAsMeters() * minUprightRatio) { RestartCapture(player, CAL_STAND_UP); return; }

        // tolerances are tuned for a play-height body, so scale them to the current one
        float k = Mathf.Clamp(head / PLAY_EYE_HEIGHT, 0.25f, 4f);
        Vector3 moved = player.GetPosition() - calRootStart;
        moved.y = 0f;
        if (moved.magnitude > maxMove * k) { RestartCapture(player, CAL_STAND_STILL); return; }
        if (sampleL.y < -guardMaxDrop * k || sampleR.y < -guardMaxDrop * k) { RestartCapture(player, CAL_RAISE_GUARD); return; }

        if (calSamples >= 10)
        {
            if (Mathf.Abs(head - calSumHead / calSamples) > headTolerance * k
                || Vector3.Distance(sampleL, calSumL / calSamples) > handTolerance * k
                || Vector3.Distance(sampleR, calSumR / calSamples) > handTolerance * k)
            {
                RestartCapture(player, CAL_HOLD_STILL);
                return;
            }
        }

        calSumHead += head;
        calSumL += sampleL;
        calSumR += sampleR;
        calSamples++;

        if (now - calStartedAt >= calibrationDuration && calSamples >= 10) FinishCalibration(player, now);
    }

    private void FinishCalibration(VRCPlayerApi player, float now)
    {
        float head = calSumHead / calSamples;
        float eye = player.GetAvatarEyeHeightAsMeters();
        if (eye <= 0f) { RestartCapture(player, CAL_TRACKING_LOST); return; }

        float desired = Mathf.Clamp(eye * PLAY_EYE_HEIGHT / head,
            player.GetAvatarEyeHeightMinimumAsMeters(), player.GetAvatarEyeHeightMaximumAsMeters());
        float ratio = desired / eye;
        guardL = calSumL / calSamples * ratio;
        guardR = calSumR / calSamples * ratio;

        if (Mathf.Abs(desired - eye) > 0.01f)
        {
            if (!scaled) originalEyeHeight = eye;
            scaled = true;
            appliedEyeHeight = desired;
            appliedAt = now;
            player.SetAvatarEyeHeightByMeters(desired);
        }

        StopCalibrationLoop();
        state = AREA_SETTLING;
        settleEndsAt = now + settleDuration;
    }

    private void BeginPlay()
    {
        state = AREA_PLAYING;
        if (!resumeAfterCalibration) Play(gameStartClip);
        Fire(resumeAfterCalibration ? EVENT_RESUME : EVENT_START);
        resumeAfterCalibration = false;
    }

    private void RestoreHeight()
    {
        if (!scaled) return;
        scaled = false;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        // a height the player picked themselves mid-game wins over the saved one;
        // the grace covers the frames before a fresh scale is reported back
        if (Time.time - appliedAt > 2f && Mathf.Abs(player.GetAvatarEyeHeightAsMeters() - appliedEyeHeight) > 0.02f) return;
        player.SetAvatarEyeHeightByMeters(originalEyeHeight);
    }

    private float HeadHeight(VRCPlayerApi player)
    {
        return player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position.y - player.GetPosition().y;
    }

    private void Fire(string eventName)
    {
        if (station != null) station.SendCustomEvent(eventName);
    }

    private void StartCalibrationLoop()
    {
        if (audioSource == null || calibrateLoopClip == null) return;
        audioSource.PlayLoop(calibrateLoopClip);
    }

    private void StopCalibrationLoop()
    {
        if (audioSource == null || !audioSource.IsLooping(calibrateLoopClip)) return;
        audioSource.StopLoop();
    }

    private void Play(AudioClip clip)
    {
        if (audioSource != null) audioSource.PlayClip(clip);
    }

    private void UpdateFloor()
    {
        if (floorMat == null) return;
        int look;
        if (state == AREA_PAUSED) look = 3;
        else if (state == AREA_PLAYING) look = 2;
        else look = inside ? 1 : 0;
        if (look == floorLook) return;
        floorLook = look;
        Color c = look == 3 ? pausedColor : look == 2 ? playingColor : look == 1 ? insideColor : idleColor;
        floorMat.color = c;
        floorMat.SetColor("_EmissionColor", new Color(c.r, c.g, c.b, 1f) * c.a * 2f);
    }
}
