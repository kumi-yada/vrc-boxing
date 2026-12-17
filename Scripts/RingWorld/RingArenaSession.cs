using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The local player's stay in the boxing ring arena, from the moment RingWorldTransition has teleported them there
// (the view still black) until they respawn or press LEAVE:
//   1. HEIGHT: like at the training stations (StationPlayArea), they hold a relaxed guard while the avatar is scaled
//      so the head in guard stance sits at StationPlayArea.PLAY_EYE_HEIGHT.
//   2. ROOM: they walk around their real room and reach out to its edges; RingRoomBoundary draws the outline as walls.
//      FINISH locks it (READY), and the transition then builds the arena around them. The locked room is remembered
//      until the player leaves the instance, so on later visits CONFIRM shows it instead: CONFIRM reuses it, NEW ROOM
//      starts a fresh capture. RESTART (the same pad) throws away a capture in progress and starts over.
//   3. PLAYING: once the arena is visible (_StartGame) `game` gets EVENT_START; the walls stay faint and light up
//      when the player gets close.
//      The hand-menu gesture opens PAUSED with Resume, Restart room calibration and Leave. Recalibration keeps the
//      same run paused until the transition reveals the newly locked room; it resumes instead of starting again.
// Steps 1 and 2 happen in the black, so the panel, the walls and two hand markers are drawn above the transition's
// tiles (render queue above Overlay+10, set up by RingArenaSessionBuilder). The panel's pads work with the laser
// and also by holding a hand in them, since the laser may not show in the black.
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
    public const int STATE_READY = 4;
    public const int STATE_PLAYING = 5;
    // showing the remembered room: CONFIRM or NEW ROOM
    public const int STATE_CONFIRM = 6;
    public const int STATE_PAUSED = 7;

    public const string EVENT_START = "_OnRingGameStart";
    public const string EVENT_END = "_OnRingGameEnd";
    public const string EVENT_PAUSE = "_OnRingGamePause";
    public const string EVENT_RESUME = "_OnRingGameResume";

    private const int CAL_RELAXED_GUARD = 0;
    private const int CAL_TRACKING_LOST = 1;
    private const int CAL_STAND_UP = 2;
    private const int CAL_STAND_STILL = 3;
    private const int CAL_RAISE_GUARD = 4;
    private const int CAL_HOLD_STILL = 5;

    public RingRoomBoundary boundary;
    [Tooltip("Local game: handles EVENT_START, EVENT_PAUSE, EVENT_RESUME and EVENT_END. Pause must freeze timers, scoring and hazards; resume preserves the run.")]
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
    public GameObject newRoomButton;
    public TextMeshProUGUI newRoomText;
    public GameObject leaveButton;
    public TextMeshProUGUI leaveText;
    public float panelDistance = 0.75f;
    public float panelDrop = -0.2f;
    [Tooltip("The panel moves back in front of the player once they look this far away from it (degrees)")]
    public float panelRecenterAngle = 40f;
    public float panelSmooth = 6f;
    [Tooltip("Seconds a hand has to stay inside a pad to press it")]
    public float touchHoldTime = 0.4f;
    [Tooltip("Same for NEW ROOM / RESTART, longer as it throws the capture away")]
    public float redoTouchHoldTime = 1f;

    [Header("Hands (shown while setting up, as the avatar is hidden by the black)")]
    public Transform leftHandMarker;
    public Transform rightHandMarker;

    [Header("Sound")]
    public SfxSource audioSource;
    public AudioClip calibrateLoopClip;
    public AudioClip heightDoneClip;
    public AudioClip lockClip;

    private int state = STATE_OFF;
    private bool gameStarted;
    private bool rebuildingRoom;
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
    private BoxCollider finishCollider;
    private BoxCollider leaveCollider;
    private BoxCollider newRoomCollider;
    // when a hand went into the FINISH (0), LEAVE (1) and NEW ROOM (2) pads, -1 while none is in
    private float[] touchedAt = { -1f, -1f, -1f };

    private LocalizationManager localization;
    private int textLanguage = -1;
    private string txtTitle = "ROOM SETUP";
    private string txtHeight = "RAISE YOUR GUARD, HOLD STILL";
    private string[] txtCalMessages = { "HOLD A RELAXED GUARD", "TRACKING LOST", "STAND UP STRAIGHT", "STAND STILL", "RAISE YOUR GUARD", "HOLD STILL" };
    private string txtGetReady = "GET READY";
    private string txtRoom = "WALK AROUND YOUR ROOM\nReach out to its edges and corners, then press FINISH. Made a mistake? RESTART";
    private string txtRoomTooSmall = "KEEP WALKING - THE SPACE IS TOO SMALL";
    private string txtRoomReady = "SPACE OK - PRESS FINISH WHEN DONE";
    private string txtFinish = "FINISH";
    private string txtConfirm = "CONFIRM";
    private string txtNewRoom = "NEW ROOM";
    private string txtRestart = "RESTART";
    private string txtSaved = "YOUR SAVED ROOM\nCheck that the walls match your room, then CONFIRM or set up a NEW ROOM";
    private int shownFinishLabel = -1;
    private int shownRedoLabel = -1;
    private string txtLeave = "LEAVE";
    private string txtVrOnly = "VR ONLY";

    void Start()
    {
        GameObject loc = GameObject.Find("Localization");
        if (loc != null) localization = loc.GetComponent<LocalizationManager>();
        if (finishButton != null) finishCollider = finishButton.GetComponent<BoxCollider>();
        if (leaveButton != null) leaveCollider = leaveButton.GetComponent<BoxCollider>();
        if (newRoomButton != null) newRoomCollider = newRoomButton.GetComponent<BoxCollider>();
        ShowSetup(false);
    }

    public int GetState() { return state; }
    public bool IsActive() { return state != STATE_OFF; }
    public bool IsRebuildingRoom() { return rebuildingRoom; }

    // The hand menu owns the hold gesture; setup deliberately ignores it.
    public void _TogglePauseMenu()
    {
        if (state == STATE_PAUSED) _FinishRoom();
        else if (state == STATE_PLAYING)
        {
            Enter(STATE_PAUSED);
            panelPlaced = false;
            for (int i = 0; i < touchedAt.Length; i++) touchedAt[i] = -1f;
            ShowSetup(true);
            RefreshPanel();
            if (game != null) game.SendCustomEvent(EVENT_PAUSE);
        }
    }

    // Called by RingWorldTransition once the player is in the arena, while the view is still black.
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
        for (int i = 0; i < touchedAt.Length; i++) touchedAt[i] = -1f;
        ShowSetup(true);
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

    // The RESUME / FINISH / CONFIRM button: resumes directly from pause, or locks the room so the transition sees
    // READY and builds the arena around it before starting/resuming gameplay.
    public void _FinishRoom()
    {
        if (state == STATE_PAUSED)
        {
            Enter(STATE_PLAYING);
            ShowSetup(false);
            if (game != null) game.SendCustomEvent(EVENT_RESUME);
            return;
        }
        if (boundary == null) return;
        if (state == STATE_CONFIRM) boundary.LockSaved();
        else if (state == STATE_ROOM && boundary.CanLock()) boundary.Lock();
        else return;
        Enter(STATE_READY);
        ShowSetup(false);
        Play(lockClip);
    }

    // The NEW ROOM / RESTART button: drops the remembered room or the capture so far from view and starts a fresh
    // capture (a remembered room stays remembered until the new one is locked).
    public void _NewRoom()
    {
        if (state == STATE_PAUSED)
        {
            // Keep the run paused; the transition covers capture and rebuilds the arena.
            rebuildingRoom = true;
            panelPlaced = false;
            for (int i = 0; i < touchedAt.Length; i++) touchedAt[i] = -1f;
            StartRoomCapture();
            RefreshPanel();
            return;
        }
        if (state != STATE_CONFIRM && state != STATE_ROOM) return;
        StartRoomCapture();
    }

    private void StartRoomCapture()
    {
        Enter(STATE_ROOM);
        if (boundary != null) boundary.BeginCapture();
    }

    // Called by RingWorldTransition once the arena is fully visible.
    public void _StartGame()
    {
        if (state != STATE_READY) return;
        Enter(STATE_PLAYING);
        rebuildingRoom = false;
        bool resume = gameStarted;
        gameStarted = true;
        if (game != null) game.SendCustomEvent(resume ? EVENT_RESUME : EVENT_START);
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
            if (boundary != null && boundary.HasSaved())
            {
                Enter(STATE_CONFIRM);
                boundary.ShowSaved();
            }
            else StartRoomCapture();
        }
        if (!InSetup() && state != STATE_PAUSED) return;
        RefreshPanel();
        if (Touched(player, finishButton, finishCollider, 0, touchHoldTime)) _FinishRoom();
        else if (Touched(player, newRoomButton, newRoomCollider, 2, redoTouchHoldTime)) _NewRoom();
        else if (Touched(player, leaveButton, leaveCollider, 1, touchHoldTime)) _Leave();
    }

    private bool InSetup()
    {
        return state == STATE_HEIGHT || state == STATE_SETTLE || state == STATE_ROOM || state == STATE_CONFIRM;
    }

    private void ShowSetup(bool show)
    {
        if (panel != null) panel.gameObject.SetActive(show);
        if (leftHandMarker != null) leftHandMarker.gameObject.SetActive(show);
        if (rightHandMarker != null) rightHandMarker.gameObject.SetActive(show);
    }

    // True once a hand has stayed inside the pad's collider for holdTime; touchedAt[slot] keeps when it went in.
    private bool Touched(VRCPlayerApi player, GameObject button, BoxCollider box, int slot, float holdTime)
    {
        if (button == null || box == null || !button.activeInHierarchy || !player.IsUserInVR())
        {
            touchedAt[slot] = -1f;
            return false;
        }
        bool inside = InBox(box, player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position)
                   || InBox(box, player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position);
        if (!inside)
        {
            touchedAt[slot] = -1f;
            return false;
        }
        if (touchedAt[slot] < 0f) touchedAt[slot] = Time.time;
        if (Time.time - touchedAt[slot] < holdTime) return false;
        touchedAt[slot] = -1f;
        return true;
    }

    // a little deeper than the collider, so a hand pushed through the pad still counts
    private bool InBox(BoxCollider box, Vector3 world)
    {
        Vector3 p = box.transform.InverseTransformPoint(world) - box.center;
        Vector3 half = box.size * 0.5f;
        return Mathf.Abs(p.x) <= half.x && Mathf.Abs(p.y) <= half.y && Mathf.Abs(p.z) <= half.z + 0.05f;
    }

    public override void PostLateUpdate()
    {
        if (!InSetup() && state != STATE_PAUSED) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if (leftHandMarker != null) leftHandMarker.position = player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        if (rightHandMarker != null) rightHandMarker.position = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        if (panel == null) return;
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
        bool wasPlaying = gameStarted;
        gameStarted = false;
        rebuildingRoom = false;
        Enter(STATE_OFF);
        StopCalibrationLoop();
        if (boundary != null) boundary.Clear();
        ShowSetup(false);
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
        bool canRedo = false;
        if (state == STATE_PAUSED)
        {
            body = "Resume boxing, restart room calibration,\nor leave to the training room.";
            canFinish = true;
            canRedo = true;
        }
        else if (!vr) body = txtVrOnly;
        else if (state == STATE_HEIGHT)
        {
            body = txtHeight;
            float left = Mathf.Max(0f, calibrationDuration - (Time.time - calStartedAt));
            status = string.Format("{0}  {1:0.0}s", txtCalMessages[calMessage], left);
        }
        else if (state == STATE_SETTLE) body = txtGetReady;
        else if (state == STATE_CONFIRM)
        {
            body = txtSaved;
            canFinish = true;
            canRedo = true;
        }
        else
        {
            body = txtRoom;
            canFinish = boundary != null && boundary.CanLock();
            // nothing to start over from until the first walls are up
            canRedo = boundary != null && boundary.CornerCount() > 0;
            if (boundary != null)
                status = canFinish ? txtRoomReady : txtRoomTooSmall;
        }
        if (titleText != null) titleText.text = state == STATE_PAUSED ? "GAME PAUSED" : txtTitle;
        if (bodyText != null && bodyText.text != body) bodyText.text = body;
        if (statusText != null && statusText.text != status) statusText.text = status;
        if (finishButton != null && finishButton.activeSelf != canFinish) finishButton.SetActive(canFinish);
        if (newRoomButton != null && newRoomButton.activeSelf != canRedo) newRoomButton.SetActive(canRedo);
        int finishLabel = state == STATE_PAUSED ? 2 : (state == STATE_CONFIRM ? 1 : 0);
        if (finishText != null && finishLabel != shownFinishLabel)
        {
            shownFinishLabel = finishLabel;
            finishText.text = finishLabel == 2 ? "RESUME" : (finishLabel == 1 ? txtConfirm : txtFinish);
        }
        if (newRoomText != null && finishLabel != shownRedoLabel)
        {
            shownRedoLabel = finishLabel;
            newRoomText.text = finishLabel == 2 ? "RESTART ROOM\nCALIBRATION" : (finishLabel == 1 ? txtNewRoom : txtRestart);
        }
        if (leaveButton != null && !leaveButton.activeSelf) leaveButton.SetActive(true);
        if (leaveText != null) leaveText.text = state == STATE_PAUSED ? "LEAVE TO\nTRAINING ROOM" : txtLeave;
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
        txtRoom = TranslateOr("ring.setup.room", "WALK AROUND YOUR ROOM\nReach out to its edges and corners, then press FINISH. Made a mistake? RESTART");
        txtRoomTooSmall = TranslateOr("ring.setup.toosmall", "KEEP WALKING - THE SPACE IS TOO SMALL");
        txtRoomReady = TranslateOr("ring.setup.ready", "SPACE OK - PRESS FINISH WHEN DONE");
        txtFinish = TranslateOr("ring.setup.finish", "FINISH");
        txtConfirm = TranslateOr("ring.setup.confirm", "CONFIRM");
        txtNewRoom = TranslateOr("ring.setup.newroom", "NEW ROOM");
        txtRestart = TranslateOr("ring.setup.restart", "RESTART");
        txtSaved = TranslateOr("ring.setup.saved", "YOUR SAVED ROOM\nCheck that the walls match your room, then CONFIRM or set up a NEW ROOM");
        txtLeave = TranslateOr("ring.setup.leave", "LEAVE");
        txtVrOnly = TranslateOr("stations.vronly", "VR ONLY");
        shownFinishLabel = -1;
        shownRedoLabel = -1;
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
