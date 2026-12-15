using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The local player's stay in the boxing ring arena, from the moment RingWorldTransition has built the arena around
// them until they respawn or press LEAVE:
//   1. HEIGHT: like at the training stations (StationPlayArea), they hold a relaxed guard while the avatar is scaled
//      so the head in guard stance sits at StationPlayArea.PLAY_EYE_HEIGHT.
//   2. ROOM: they walk around their real room and reach out to its edges; RingRoomBoundary draws the outline as walls.
//      FINISH locks it.
//   3. PLAYING: the room is locked, the walls stay faint and light up when the player gets close, and `game` gets EVENT_START.
// Controller locomotion (walk, run, strafe, jump) and manual avatar scaling are off for the whole stay, so the
// player only moves physically and the arena stays lined up with the room. Everything comes back when they leave.
// Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingArenaSession : UdonSharpBehaviour
{
    public const int STATE_OFF = 0;
    public const int STATE_HEIGHT = 1;
    public const int STATE_SETTLE = 2;
    public const int STATE_ROOM = 3;
    public const int STATE_PLAYING = 4;

    public const string EVENT_START = "_OnRingGameStart";
    public const string EVENT_END = "_OnRingGameEnd";

    private const int CAL_RELAXED_GUARD = 0;
    private const int CAL_TRACKING_LOST = 1;
    private const int CAL_STAND_UP = 2;
    private const int CAL_STAND_STILL = 3;
    private const int CAL_RAISE_GUARD = 4;
    private const int CAL_HOLD_STILL = 5;

    public RingRoomBoundary boundary;
    [Tooltip("Gets EVENT_START once the room is locked and EVENT_END when the player leaves")]
    public UdonSharpBehaviour game;
    [Tooltip("Where LEAVE takes the player back to, e.g. the ring in the gym")]
    public Transform returnPoint;

    [Header("Height (same tolerances as StationPlayArea, in m at play height)")]
    public float calibrationDuration = 2.5f;
    public float settleDuration = 1f;
    public float maxMove = 0.2f;
    public float handTolerance = 0.1f;
    public float headTolerance = 0.06f;
    public float guardMaxDrop = 0.6f;
    public float minUprightRatio = 0.8f;

    [Header("Panel (follows the player lazily)")]
    public Transform panel;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI bodyText;
    public TextMeshProUGUI statusText;
    public GameObject finishButton;
    public TextMeshProUGUI finishText;
    public GameObject leaveButton;
    public TextMeshProUGUI leaveText;
    public float panelDistance = 0.75f;
    public float panelDrop = -0.2f;
    [Tooltip("The panel moves back in front of the player once they look this far away from it (degrees)")]
    public float panelRecenterAngle = 40f;
    public float panelSmooth = 6f;

    [Header("Sound")]
    public SfxSource audioSource;
    public AudioClip calibrateLoopClip;
    public AudioClip heightDoneClip;
    public AudioClip lockClip;

    private int state = STATE_OFF;
    private float stateStartedAt;

    // movement saved on entering
    private float savedWalk;
    private float savedRun;
    private float savedStrafe;
    private float savedJump;
    private bool savedManualScaling;

    // height
    private float calStartedAt;
    private Vector3 calRootStart;
    private int calSamples;
    private float calSumHead;
    private Vector3 calSumL;
    private Vector3 calSumR;
    private int calMessage;
    private Vector3 sampleL;
    private Vector3 sampleR;
    private bool scaled;
    private float originalEyeHeight;
    private float appliedEyeHeight;

    // panel
    private Vector3 panelTarget;
    private Quaternion panelTargetRot;
    private bool panelPlaced;

    private LocalizationManager localization;
    private int textLanguage = -1;
    private string txtTitle = "ROOM SETUP";
    private string txtHeight = "RAISE YOUR GUARD, HOLD STILL";
    private string[] txtCalMessages = { "HOLD A RELAXED GUARD", "TRACKING LOST", "STAND UP STRAIGHT", "STAND STILL", "RAISE YOUR GUARD", "HOLD STILL" };
    private string txtGetReady = "GET READY";
    private string txtRoom = "WALK AROUND YOUR ROOM\nReach out to its edges and corners, then press FINISH";
    private string txtRoomTooSmall = "KEEP WALKING - THE SPACE IS TOO SMALL";
    private string txtRoomReady = "SPACE OK - PRESS FINISH WHEN DONE";
    private string txtFinish = "FINISH";
    private string txtLeave = "LEAVE";
    private string txtVrOnly = "VR ONLY";

    void Start()
    {
        GameObject loc = GameObject.Find("Localization");
        if (loc != null) localization = loc.GetComponent<LocalizationManager>();
        if (panel != null) panel.gameObject.SetActive(false);
    }

    public int GetState() { return state; }
    public bool IsActive() { return state != STATE_OFF; }

    // Called by RingWorldTransition once the arena has been built around the player.
    public void _Begin()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || state != STATE_OFF) return;
        savedWalk = player.GetWalkSpeed();
        savedRun = player.GetRunSpeed();
        savedStrafe = player.GetStrafeSpeed();
        savedJump = player.GetJumpImpulse();
        savedManualScaling = player.GetManualAvatarScalingAllowed();
        LockMovement(player);
        scaled = false;
        panelPlaced = false;
        if (panel != null) panel.gameObject.SetActive(true);
        if (player.IsUserInVR()) StartHeight(player);
        else Enter(STATE_HEIGHT); // desktop: stays on the VR ONLY panel until LEAVE
        RefreshPanel();
    }

    // The LEAVE button: back to the ring in the gym.
    public void _Leave()
    {
        if (state == STATE_OFF) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        End();
        if (Utilities.IsValid(player) && returnPoint != null) player.TeleportTo(returnPoint.position, returnPoint.rotation);
    }

    // The FINISH button: locks the room and starts the game.
    public void _FinishRoom()
    {
        if (state != STATE_ROOM || boundary == null || !boundary.CanLock()) return;
        boundary.Lock();
        Enter(STATE_PLAYING);
        if (panel != null) panel.gameObject.SetActive(false);
        Play(lockClip);
        if (game != null) game.SendCustomEvent(EVENT_START);
    }

    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        End();
    }

    public override void OnAvatarChanged(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal || state == STATE_OFF) return;
        if (state == STATE_HEIGHT || state == STATE_SETTLE)
        {
            // the new avatar brings its own height; measure again
            scaled = false;
            if (player.IsUserInVR()) StartHeight(player);
            return;
        }
        // the play height only depends on the eye height setting, so the old one fits the new avatar too
        if (scaled)
        {
            originalEyeHeight = player.GetAvatarEyeHeightAsMeters();
            player.SetAvatarEyeHeightByMeters(appliedEyeHeight);
        }
        // a new avatar can come with its own locomotion settings
        LockMovement(player);
    }

    void Update()
    {
        if (state == STATE_OFF) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        float now = Time.time;

        if (state == STATE_HEIGHT && player.IsUserInVR()) TickHeight(player, now);
        else if (state == STATE_SETTLE && now - stateStartedAt >= settleDuration)
        {
            Enter(STATE_ROOM);
            if (boundary != null) boundary.BeginCapture();
        }
        if (state != STATE_PLAYING) RefreshPanel();
    }

    public override void PostLateUpdate()
    {
        if (state == STATE_OFF || state == STATE_PLAYING || panel == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 fwd = head.rotation * Vector3.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        fwd.Normalize();

        // only move when the player has turned away from it or walked off, so it holds still to be pointed at
        Vector3 toPanel = panelTarget - head.position;
        toPanel.y = 0f;
        float scale = Mathf.Max(player.GetAvatarEyeHeightAsMeters(), 0.2f) / StationPlayArea.PLAY_EYE_HEIGHT;
        float distance = panelDistance * scale;
        if (!panelPlaced || Vector3.Angle(fwd, toPanel) > panelRecenterAngle || Mathf.Abs(toPanel.magnitude - distance) > 0.35f * scale)
        {
            panelTarget = head.position + fwd * distance + Vector3.up * (panelDrop * scale);
            panelTargetRot = Quaternion.LookRotation(fwd, Vector3.up);
        }
        if (!panelPlaced)
        {
            panelPlaced = true;
            panel.position = panelTarget;
            panel.rotation = panelTargetRot;
        }
        float k = 1f - Mathf.Exp(-panelSmooth * Time.deltaTime);
        panel.position = Vector3.Lerp(panel.position, panelTarget, k);
        panel.rotation = Quaternion.Slerp(panel.rotation, panelTargetRot, k);
        panel.localScale = new Vector3(scale, scale, scale);
    }

    private void Enter(int next)
    {
        state = next;
        stateStartedAt = Time.time;
    }

    private void End()
    {
        if (state == STATE_OFF) return;
        bool wasPlaying = state == STATE_PLAYING;
        Enter(STATE_OFF);
        StopCalibrationLoop();
        if (boundary != null) boundary.Clear();
        if (panel != null) panel.gameObject.SetActive(false);
        VRCPlayerApi player = Networking.LocalPlayer;
        if (Utilities.IsValid(player))
        {
            player.SetWalkSpeed(savedWalk);
            player.SetRunSpeed(savedRun);
            player.SetStrafeSpeed(savedStrafe);
            player.SetJumpImpulse(savedJump);
            player.SetManualAvatarScalingAllowed(savedManualScaling);
            if (scaled) player.SetAvatarEyeHeightByMeters(originalEyeHeight);
        }
        scaled = false;
        if (wasPlaying && game != null) game.SendCustomEvent(EVENT_END);
    }

    private void LockMovement(VRCPlayerApi player)
    {
        player.SetWalkSpeed(0f);
        player.SetRunSpeed(0f);
        player.SetStrafeSpeed(0f);
        player.SetJumpImpulse(0f);
        player.SetManualAvatarScalingAllowed(false);
    }

    // ---- height, the same capture as StationPlayArea ----

    private void StartHeight(VRCPlayerApi player)
    {
        Enter(STATE_HEIGHT);
        if (boundary != null) boundary.Clear();
        StartCalibrationLoop();
        RestartCapture(player, CAL_RELAXED_GUARD);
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

    private void TickHeight(VRCPlayerApi player, float now)
    {
        float head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position.y - player.GetPosition().y;
        if (head <= 0.05f || !SampleGuard(player)) { RestartCapture(player, CAL_TRACKING_LOST); return; }
        if (head < player.GetAvatarEyeHeightAsMeters() * minUprightRatio) { RestartCapture(player, CAL_STAND_UP); return; }

        float k = Mathf.Clamp(head / StationPlayArea.PLAY_EYE_HEIGHT, 0.25f, 4f);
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

        if (now - calStartedAt >= calibrationDuration && calSamples >= 10) FinishHeight(player);
    }

    private bool SampleGuard(VRCPlayerApi player)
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

    private void FinishHeight(VRCPlayerApi player)
    {
        float head = calSumHead / calSamples;
        float eye = player.GetAvatarEyeHeightAsMeters();
        if (eye <= 0f) { RestartCapture(player, CAL_TRACKING_LOST); return; }
        float desired = Mathf.Clamp(eye * StationPlayArea.PLAY_EYE_HEIGHT / head,
            player.GetAvatarEyeHeightMinimumAsMeters(), player.GetAvatarEyeHeightMaximumAsMeters());
        if (Mathf.Abs(desired - eye) > 0.01f)
        {
            if (!scaled) originalEyeHeight = eye;
            scaled = true;
            appliedEyeHeight = desired;
            player.SetAvatarEyeHeightByMeters(desired);
        }
        StopCalibrationLoop();
        Play(heightDoneClip);
        // the scale takes a moment to apply; the room capture starts after it, at the new height
        Enter(STATE_SETTLE);
    }

    // ---- panel ----

    private void RefreshPanel()
    {
        RefreshTexts();
        VRCPlayerApi player = Networking.LocalPlayer;
        bool vr = Utilities.IsValid(player) && player.IsUserInVR();
        string body;
        string status = "";
        bool canFinish = false;
        if (!vr) body = txtVrOnly;
        else if (state == STATE_HEIGHT)
        {
            body = txtHeight;
            float left = Mathf.Max(0f, calibrationDuration - (Time.time - calStartedAt));
            status = string.Format("{0}  {1:0.0}s", txtCalMessages[calMessage], left);
        }
        else if (state == STATE_SETTLE) body = txtGetReady;
        else
        {
            body = txtRoom;
            canFinish = boundary != null && boundary.CanLock();
            if (boundary != null)
                status = canFinish ? txtRoomReady : txtRoomTooSmall;
        }
        if (titleText != null) titleText.text = txtTitle;
        if (bodyText != null && bodyText.text != body) bodyText.text = body;
        if (statusText != null && statusText.text != status) statusText.text = status;
        if (finishButton != null && finishButton.activeSelf != canFinish) finishButton.SetActive(canFinish);
        if (leaveButton != null && !leaveButton.activeSelf) leaveButton.SetActive(true);
    }

    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == textLanguage) return;
        textLanguage = language;
        txtTitle = TranslateOr("ring.setup.title", "ROOM SETUP");
        txtHeight = TranslateOr("stations.calibrating", "RAISE YOUR GUARD, HOLD STILL");
        txtCalMessages[CAL_RELAXED_GUARD] = TranslateOr("stations.calibrate.relaxedguard", "HOLD A RELAXED GUARD");
        txtCalMessages[CAL_TRACKING_LOST] = TranslateOr("stations.calibrate.trackinglost", "TRACKING LOST");
        txtCalMessages[CAL_STAND_UP] = TranslateOr("stations.calibrate.standup", "STAND UP STRAIGHT");
        txtCalMessages[CAL_STAND_STILL] = TranslateOr("stations.calibrate.standstill", "STAND STILL");
        txtCalMessages[CAL_RAISE_GUARD] = TranslateOr("stations.calibrate.raiseguard", "RAISE YOUR GUARD");
        txtCalMessages[CAL_HOLD_STILL] = TranslateOr("stations.calibrate.holdstill", "HOLD STILL");
        txtGetReady = TranslateOr("stations.getready", "GET READY");
        txtRoom = TranslateOr("ring.setup.room", "WALK AROUND YOUR ROOM\nReach out to its edges and corners, then press FINISH");
        txtRoomTooSmall = TranslateOr("ring.setup.toosmall", "KEEP WALKING - THE SPACE IS TOO SMALL");
        txtRoomReady = TranslateOr("ring.setup.ready", "SPACE OK - PRESS FINISH WHEN DONE");
        txtFinish = TranslateOr("ring.setup.finish", "FINISH");
        txtLeave = TranslateOr("ring.setup.leave", "LEAVE");
        txtVrOnly = TranslateOr("stations.vronly", "VR ONLY");
        if (finishText != null) finishText.text = txtFinish;
        if (leaveText != null) leaveText.text = txtLeave;
    }

    private string TranslateOr(string key, string english)
    {
        if (localization == null) return english;
        string text = localization.GetText(key);
        return text == key ? english : text;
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
}
