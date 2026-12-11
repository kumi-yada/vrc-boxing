using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Slip Gate Station: punch the start pad in the lane -> calibration via the
// StationPlayArea -> one timed session of telegraphed punches from the sparring
// dummy at a constant pace -> grade -> punch the pad again. There is no health:
// hits only count against the grade. Leaving the lane pauses the run; resuming
// restarts the session clock where it stopped, after a fresh READY countdown. Fully local, VR-only. Every attack is resolved from the tracked HMD
// position against the head zone at the punch's hit moment. The head zone
// follows the head during the READY countdown (held until the player stands
// upright) and is locked for the session; each attack waits for the head to return
// to it, and a dodge must leave it the way the telegraph asks. telegraphColors /
// telegraphClips here are the single source of the telegraph language and are
// pushed to the dummy in Start.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SlipGateManager : UdonSharpBehaviour
{
    public const float WINDOW_FLOOR = 0.45f;

    public const int ATTACK_STRAIGHT = 0;
    public const int ATTACK_HOOK = 1;
    public const int ATTACK_UPPERCUT = 2;

    private const int STATE_IDLE = 0;
    private const int STATE_READY = 1;
    private const int STATE_SESSION = 2;
    private const int STATE_RESULTS = 3;
    private const int STATE_PAUSED = 4;

    [Header("Wiring")]
    public SlipGateDummy dummy;
    public PunchTarget startPad;
    public StationPlayArea playArea;
    public BoxCollider headZone;
    public TMP_Text scoreboard;
    public SfxSource feedbackSource;
    public AudioClip dodgeClip;
    public AudioClip hitClip;

    [Header("Telegraph language (index = ATTACK_*: straight/slip, hook/duck, uppercut/lean back)")]
    public Color[] telegraphColors =
    {
        new Color(0f, 0.95f, 1f, 1f),
        new Color(1f, 0.5f, 0f, 1f),
        new Color(1f, 0f, 0.85f, 1f),
    };
    public AudioClip[] telegraphClips = new AudioClip[3];

    [Header("Head zone")]
    public Vector3 headZoneSize = new Vector3(0.32f, 0.3f, 0.32f);
    [Tooltip("An attack only launches once the head is back inside the zone grown by this much (m); the session clock is frozen meanwhile.")]
    public float neutralMargin = 0.05f;
    [Tooltip("A dodge only counts when the head left the zone the way the telegraph asks (sideways for straights, down for hooks, back for uppercuts) and that axis is the dominant one, measured relative to the zone's half-size.")]
    public bool requireDodgeDirection = true;

    [Header("Dodge quality (lead = how long the dodge was held before the hit, excess = head travel past the zone edge)")]
    public float perfectLead = 0.3f;
    public float goodLead = 0.6f;
    public float perfectExcess = 0.12f;
    public float goodExcess = 0.25f;
    public Color perfectFlash = new Color(1f, 0.85f, 0.1f, 1f);

    [Header("Run")]
    public float sessionDuration = 60f;
    public float readyDuration = 3f;
    public float firstAttackDelay = 1f;
    public float restartDebounce = 1f;
    public float minPadPunchSpeed = 1.5f;

    [Header("Pace by difficulty: easy, medium, hard (constant for the whole session)")]
    [Tooltip("Telegraph window (s) for every attack; never below WINDOW_FLOOR.")]
    public float[] telegraphWindows = { 1.5f, 1.2f, 0.9f };
    [Tooltip("Pause (s) after each attack lands before the next one.")]
    public float[] attackGaps = { 1.4f, 1f, 0.6f };
    [Tooltip("Chance 0..1 that an attack is a straight -> hook chain from the other hand.")]
    public float[] chainChances = { 0.1f, 0.25f, 0.4f };
    // set by the StationModeSelector before a game starts (StationPlayArea.DIFFICULTY_*); read when a run starts
    [HideInInspector] public int difficulty = StationPlayArea.DIFFICULTY_MEDIUM;

    [Header("Chains")]
    public float chainGap = 0f;

    [Header("Score (points per attack; a hit scores 0; run score % = average over every attack)")]
    public float pointsPerfect = 100f;
    public float pointsGood = 85f;
    public float pointsOk = 60f;

    [Header("Grades (score %)")]
    public float gradeS = 90f;
    public float gradeA = 75f;
    public float gradeB = 60f;

    [Header("Feedback")]
    public Color textColor = Color.white;
    public Color dodgeFlash = new Color(0.2f, 1f, 0.35f, 1f);
    public Color hitFlash = new Color(1f, 0.15f, 0.15f, 1f);
    public float flashDuration = 0.35f;

    [Header("Run complete (PlayerProgress)")]
    public UdonSharpBehaviour runCompleteTarget;
    public string runCompleteEvent = "OnSlipGateRunComplete";

    [Header("Progression hook (logged stub while unset)")]
    public UdonSharpBehaviour progressionHook;
    public string beltExpEvent = "OnSlipGateBeltExp";
    public string streakEvent = "OnSlipGateDodgeStreak";
    public int streakEventThreshold = 30;

    [HideInInspector] public string stationId = "slip_gate";
    [HideInInspector] public string lastGrade = "";
    [HideInInspector] public int lastDodges;
    [HideInInspector] public int lastHits;
    [HideInInspector] public float lastDodgeRate;
    [HideInInspector] public int lastBestStreak;
    [HideInInspector] public int lastPerfects;
    [HideInInspector] public int lastGoods;
    [HideInInspector] public int lastOks;
    [HideInInspector] public float lastScore;

    [Header("Common result (read by PlayerProgress after runCompleteEvent)")]
    [HideInInspector] public int resultModeId = 2;
    [HideInInspector] public int resultDifficulty = StationPlayArea.DIFFICULTY_MEDIUM;
    [HideInInspector] public float resultScorePct;
    [HideInInspector] public string resultGrade = "";
    [HideInInspector] public float resultDuration;
    [HideInInspector] public int resultPunches;
    // counts finished runs, so the StationModeSelector can tell one ended (and keep its board up for the summary)
    [HideInInspector] public int runsCompleted;
    private PlayerProgress progress;

    // the scene's single PlayerProgress object is found by name; without one the run just isn't recorded
    private void ReportToProgress()
    {
        if (progress == null)
        {
            GameObject go = GameObject.Find(PlayerProgress.ObjectName);
            if (go != null) progress = (PlayerProgress)go.GetComponent(typeof(UdonBehaviour));
        }
        if (progress != null) progress.ReportDodges(resultModeId, lastDodges);
        if (progress != null) progress.ReportStationRun(resultModeId, resultDifficulty, resultScorePct, resultGrade, resultDuration, resultPunches);
    }

    private int state = STATE_IDLE;

    private int dodges;
    private int hits;
    private int streak;
    private int bestStreak;
    private bool streakEventFired;
    private int perfects;
    private int goods;
    private int oks;
    private int gradedAttacks;
    private float[] validSince = new float[SlipGateDummy.SLOTS];

    private float readyEndsAt;
    private float sessionEndsAt;
    private float nextAttackAt;
    private float restartArmedAt;
    private float sessionRemaining;
    private bool resumeSession;
    private int lastType = -1;
    private int sameTypeRun;
    private string lastCall = "";
    private int runDifficulty = StationPlayArea.DIFFICULTY_MEDIUM;
    private float telegraphWindow = 1.2f;
    private float attackGap = 1f;
    private float chainChance = 0.25f;

    private Vector3 zoneCenter;
    private bool inLane;
    private bool waitingForCenter;
    private bool waitingForUpright;
    private bool hasResults;

    private Color flashColor;
    private float flashUntil;

    void Start()
    {
        if (dummy != null)
        {
            dummy.telegraphColors = telegraphColors;
            dummy.cueClips = telegraphClips;
        }
        else Debug.LogWarning("[SlipGate] No SlipGateDummy wired; no attacks will launch");
        if (startPad != null)
        {
            startPad.hitEventReceiver = this;
            startPad.hitEventName = "OnStartPadHit";
        }
        if (playArea != null) playArea.station = this;
        else Debug.LogWarning("[SlipGate] No StationPlayArea wired; the station cannot start");
        if (headZone != null) zoneCenter = headZone.transform.position;
        ApplyZone();
        UpdateScoreboard();
    }

    void Update()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null) return;
        float now = Time.time;
        bool vr = player.IsUserInVR();
        bool wasInLane = inLane;

        inLane = playArea != null && playArea.IsInside();

        if ((state == STATE_READY || state == STATE_SESSION) && !vr)
        {
            AbortRun();
        }
        else if (state == STATE_READY)
        {
            zoneCenter = HeadPosition(player);
            ApplyZone();
            // the zone locks where the head is when the countdown ends, so a crouch here would become the neutral stance
            waitingForUpright = !IsUpright(player);
            if (waitingForUpright) readyEndsAt += Time.deltaTime;
            else if (now >= readyEndsAt) BeginSession(now);
        }
        else if (state == STATE_SESSION)
        {
            TickSession(now);
        }

        UpdateFlash(now);
        if (wasInLane != inLane || Time.frameCount % 6 == 0) UpdateScoreboard();
    }

    private void TickSession(float now)
    {
        Vector3 off = HeadOffset();
        bool inside = HeadInsideBox(headZone, 0f);
        for (int i = 0; i < SlipGateDummy.SLOTS; i++)
        {
            if (dummy == null || !dummy.IsTelegraphing(i, now)) { validSince[i] = -1f; continue; }
            if (!DodgeValid(dummy.AttackType(i), off, inside)) validSince[i] = -1f;
            else if (validSince[i] < 0f) validSince[i] = now;
        }

        for (int i = 0; i < SlipGateDummy.SLOTS; i++)
        {
            if (dummy == null || !dummy.NeedsResolve(i, now)) continue;
            dummy.MarkResolved(i);
            ResolveAttack(dummy.AttackType(i), dummy.HitAt(i), validSince[i], off);
            validSince[i] = -1f;
            if (state != STATE_SESSION) return;
        }

        bool timeUp = now >= sessionEndsAt;
        bool busy = dummy != null && dummy.IsBusy();
        waitingForCenter = false;
        if (!timeUp && now >= nextAttackAt && !busy)
        {
            if (HeadInsideBox(headZone, neutralMargin)) LaunchAttack(now);
            else HoldForCenter();
        }

        if (!timeUp || busy) return;
        FinishRun();
    }

    private void LaunchAttack(float now)
    {
        if (dummy == null) { nextAttackAt = now + 1f; return; }
        float window = telegraphWindow;
        bool rear = Random.value < 0.5f;
        float lastHit;

        if (Random.value < chainChance)
        {
            dummy.Schedule(0, ATTACK_STRAIGHT, rear, now, now + window);
            float t2 = now + window + Mathf.Max(chainGap, 0f);
            dummy.Schedule(1, ATTACK_HOOK, !rear, t2, t2 + window);
            lastHit = t2 + window;
            NoteType(ATTACK_HOOK);
        }
        else
        {
            int type = PickType();
            dummy.Schedule(0, type, rear, now, now + window);
            lastHit = now + window;
            NoteType(type);
        }
        nextAttackAt = lastHit + Mathf.Max(attackGap, 0f);
    }

    private void HoldForCenter()
    {
        waitingForCenter = true;
        sessionEndsAt += Time.deltaTime;
    }

    private Vector3 HeadOffset()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null) return Vector3.zero;
        return Quaternion.Inverse(transform.rotation) * (HeadPosition(player) - zoneCenter);
    }

    private bool DodgeValid(int type, Vector3 off, bool inside)
    {
        if (inside) return false;
        if (!requireDodgeDirection) return true;
        Vector3 half = headZoneSize * 0.5f;
        float nx = Mathf.Abs(off.x) / Mathf.Max(half.x, 0.001f);
        float ny = Mathf.Abs(off.y) / Mathf.Max(half.y, 0.001f);
        float nz = Mathf.Abs(off.z) / Mathf.Max(half.z, 0.001f);
        // the asked axis must dominate, otherwise one diagonal duck-slip-lean would beat every telegraph
        if (type == ATTACK_STRAIGHT) return nx > 1f && nx >= ny && nx >= nz;
        if (type == ATTACK_HOOK) return off.y < 0f && ny > 1f && ny >= nx && ny >= nz;
        return off.z < 0f && nz > 1f && nz >= nx && nz >= ny;
    }

    private float AxisHalf(int type, Vector3 off)
    {
        Vector3 half = headZoneSize * 0.5f;
        if (!requireDodgeDirection)
        {
            float nx = Mathf.Abs(off.x) / Mathf.Max(half.x, 0.001f);
            float ny = Mathf.Abs(off.y) / Mathf.Max(half.y, 0.001f);
            float nz = Mathf.Abs(off.z) / Mathf.Max(half.z, 0.001f);
            if (nx >= ny && nx >= nz) return half.x;
            return ny >= nz ? half.y : half.z;
        }
        if (type == ATTACK_STRAIGHT) return half.x;
        if (type == ATTACK_HOOK) return half.y;
        return half.z;
    }

    private void ResolveAttack(int type, float hitAt, float dodgedSince, Vector3 off)
    {
        gradedAttacks++;
        if (dodgedSince < 0f)
        {
            Resolve(true, "HIT");
            return;
        }

        float lead = Mathf.Max(0f, hitAt - dodgedSince);
        float excess = Mathf.Max(0f, off.magnitude - AxisHalf(type, off));
        int timing = lead <= perfectLead ? 2 : (lead <= goodLead ? 1 : 0);
        int economy = excess <= perfectExcess ? 2 : (excess <= goodExcess ? 1 : 0);
        int tier = Mathf.Min(timing, economy);

        string call;
        if (tier == 2) { perfects++; call = "PERFECT"; }
        else if (tier == 1) { goods++; call = "GOOD"; }
        else { oks++; call = "OK"; }
        if (timing < 2 && economy < 2) call += " - EARLY, TOO FAR";
        else if (timing < 2) call += " - EARLY";
        else if (economy < 2) call += " - TOO FAR";

        Resolve(false, call);
        if (tier == 2) Flash(perfectFlash);
    }

    private bool IsUpright(VRCPlayerApi player)
    {
        float ratio = playArea != null ? playArea.minUprightRatio : 0f;
        float head = HeadPosition(player).y - player.GetPosition().y;
        return head >= player.GetAvatarEyeHeightAsMeters() * ratio;
    }

    private int PickType()
    {
        int type = Random.Range(0, 3);
        if (type == lastType && sameTypeRun >= 2) type = (type + Random.Range(1, 3)) % 3;
        return type;
    }

    private void NoteType(int type)
    {
        sameTypeRun = type == lastType ? sameTypeRun + 1 : 1;
        lastType = type;
    }

    private void Resolve(bool hit, string call)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (hit)
        {
            hits++;
            streak = 0;
            lastCall = call;
            Flash(hitFlash);
            PlayFeedback(hitClip, 1f);
            if (player != null)
            {
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.2f, 1f, 0.5f);
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 1f, 0.5f);
            }
        }
        else
        {
            dodges++;
            streak++;
            if (streak > bestStreak) bestStreak = streak;
            lastCall = call;
            Flash(dodgeFlash);
            PlayFeedback(dodgeClip, 0.6f);
            if (!streakEventFired && streak >= streakEventThreshold)
            {
                streakEventFired = true;
                FireProgression(streakEvent, string.Format("{0}-dodge streak", streak));
            }
        }
        UpdateScoreboard();
    }

    public bool HeadInsideBox(BoxCollider box, float margin)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (box == null || player == null) return false;
        Transform t = box.transform;
        Vector3 local = t.InverseTransformPoint(HeadPosition(player)) - box.center;
        Vector3 s = t.lossyScale;
        Vector3 half = box.size * 0.5f;
        return Mathf.Abs(local.x) <= half.x + margin / Mathf.Max(Mathf.Abs(s.x), 0.0001f)
            && Mathf.Abs(local.y) <= half.y + margin / Mathf.Max(Mathf.Abs(s.y), 0.0001f)
            && Mathf.Abs(local.z) <= half.z + margin / Mathf.Max(Mathf.Abs(s.z), 0.0001f);
    }

    private Vector3 HeadPosition(VRCPlayerApi player)
    {
        return player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
    }

    public void OnStartPadHit()
    {
        if (startPad != null && startPad.LastPunchSpeed < minPadPunchSpeed) return;
        if (Time.time < restartArmedAt) return;
        if (playArea != null) playArea.RequestStart();
    }

    public void _OnAreaGameStart()
    {
        StartRun(Time.time);
    }

    public void _OnAreaGameResume()
    {
        if (state != STATE_PAUSED) return;
        EnterReady(Time.time);
    }

    public void _OnAreaGamePause()
    {
        if (state != STATE_READY && state != STATE_SESSION) return;
        float now = Time.time;
        // attacks in flight are dropped unresolved: they count as neither dodge nor hit
        StopHazards();
        resumeSession = state == STATE_SESSION;
        if (resumeSession) sessionRemaining = Mathf.Max(0f, sessionEndsAt - now);
        state = STATE_PAUSED;
        lastCall = "";
        UpdateScoreboard();
    }

    public void _OnAreaGameAbort()
    {
        if (state == STATE_PAUSED) AbortRun();
    }

    private void StartRun(float now)
    {
        StopHazards();
        runDifficulty = Mathf.Clamp(difficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
        telegraphWindow = StationPlayArea.ForDifficulty(telegraphWindows, runDifficulty, 1.2f);
        if (telegraphWindow < WINDOW_FLOOR)
        {
            Debug.LogWarning("[SlipGate] telegraph window below the 0.45 s floor; clamping");
            telegraphWindow = WINDOW_FLOOR;
        }
        attackGap = StationPlayArea.ForDifficulty(attackGaps, runDifficulty, 1f);
        chainChance = StationPlayArea.ForDifficulty(chainChances, runDifficulty, 0.25f);
        dodges = 0;
        hits = 0;
        streak = 0;
        bestStreak = 0;
        streakEventFired = false;
        perfects = 0;
        goods = 0;
        oks = 0;
        gradedAttacks = 0;
        lastType = -1;
        sameTypeRun = 0;
        resumeSession = false;
        lastCall = "";
        flashUntil = 0f;
        restartArmedAt = now + restartDebounce;
        EnterReady(now);
    }

    private void EnterReady(float now)
    {
        StopHazards();
        state = STATE_READY;
        readyEndsAt = now + readyDuration;
        UpdateScoreboard();
    }

    private void BeginSession(float now)
    {
        state = STATE_SESSION;
        if (resumeSession)
        {
            resumeSession = false;
            sessionEndsAt = now + sessionRemaining;
        }
        else
        {
            sessionEndsAt = now + sessionDuration;
        }
        nextAttackAt = now + firstAttackDelay;
        UpdateScoreboard();
    }

    private void FinishRun()
    {
        StopHazards();
        int total = dodges + hits;
        lastDodges = dodges;
        lastHits = hits;
        lastDodgeRate = total > 0 ? (float)dodges / total : 0f;
        lastBestStreak = bestStreak;
        lastPerfects = perfects;
        lastGoods = goods;
        lastOks = oks;
        lastScore = gradedAttacks > 0 ? (perfects * pointsPerfect + goods * pointsGood + oks * pointsOk) / gradedAttacks : 0f;
        lastGrade = GradeFor(lastScore);
        resultScorePct = lastScore;
        resultGrade = lastGrade;
        resultDifficulty = runDifficulty;
        resultDuration = sessionDuration;
        resultPunches = 0;   // the slip gate has no punches, only dodges
        hasResults = true;
        runsCompleted++;
        state = STATE_RESULTS;
        restartArmedAt = Time.time + restartDebounce;
        if (playArea != null) playArea.NotifyGameOver();
        if (playArea != null) playArea.PlayEndGong();   // the start and end gongs belong to the play area
        UpdateScoreboard();
        FireProgression(beltExpEvent, string.Format("belt exp payout, grade {0}, {1}/{2} dodges, best streak {3}, score {4:0}%",
            lastGrade, lastDodges, total, lastBestStreak, lastScore));
        ReportToProgress();
        if (runCompleteTarget != null && !string.IsNullOrEmpty(runCompleteEvent))
            runCompleteTarget.SendCustomEvent(runCompleteEvent);
    }

    private void AbortRun()
    {
        StopHazards();
        state = STATE_IDLE;
        resumeSession = false;
        lastCall = "";
        if (playArea != null) playArea.NotifyGameOver();
        UpdateScoreboard();
    }

    private void StopHazards()
    {
        if (dummy != null) dummy.Stop();
    }

    public string GradeFor(float score)
    {
        if (score >= gradeS) return "S";
        if (score >= gradeA) return "A";
        if (score >= gradeB) return "B";
        return "C";
    }

    private void FireProgression(string eventName, string description)
    {
        if (progressionHook != null && !string.IsNullOrEmpty(eventName))
            progressionHook.SendCustomEvent(eventName);
        else
            Debug.Log("[SlipGate] progression stub " + eventName + ": " + description);
    }

    private void ApplyZone()
    {
        if (headZone == null) return;
        Transform t = headZone.transform;
        t.position = zoneCenter;
        t.rotation = transform.rotation;
        t.localScale = headZoneSize;
    }

    private void PlayFeedback(AudioClip clip, float volume)
    {
        if (feedbackSource != null) feedbackSource.PlayClipScaled(clip, volume);
    }

    private void Flash(Color c)
    {
        flashColor = c;
        flashUntil = Time.time + flashDuration;
        if (scoreboard != null) scoreboard.color = c;
    }

    private void UpdateFlash(float now)
    {
        if (flashUntil <= 0f || scoreboard == null) return;
        if (now >= flashUntil)
        {
            flashUntil = 0f;
            scoreboard.color = textColor;
            return;
        }
        scoreboard.color = Color.Lerp(textColor, flashColor, (flashUntil - now) / Mathf.Max(flashDuration, 0.001f));
    }

    private string Hex(int type)
    {
        if (telegraphColors == null || type >= telegraphColors.Length) return "FFFFFF";
        Color c = telegraphColors[type];
        return string.Format("{0:X2}{1:X2}{2:X2}",
            Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f), Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f), Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f));
    }

    private void UpdateScoreboard()
    {
        if (scoreboard == null) return;
        string status = playArea != null ? playArea.StatusText() : "";
        if (state == STATE_RESULTS)
        {
            int total = lastDodges + lastHits;
            scoreboard.text = string.Format("GRADE {0}  SCORE {1:0}%\nRUN COMPLETE\nDODGE {2}/{3}  ({4:0}%)\nPERFECT {5}  GOOD {6}  OK {7}\nBEST STREAK {8}\n{9}",
                lastGrade, lastScore, lastDodges, total, lastDodgeRate * 100f, lastPerfects, lastGoods, lastOks,
                lastBestStreak, status);
        }
        else if (state == STATE_IDLE)
        {
            string legend = string.Format("<color=#{0}>SLIP</color>  <color=#{1}>DUCK</color>  <color=#{2}>LEAN BACK</color>",
                Hex(ATTACK_STRAIGHT), Hex(ATTACK_HOOK), Hex(ATTACK_UPPERCUT));
            string last = hasResults
                ? string.Format("\nLAST  GRADE {0}  SCORE {1:0}%  BEST STREAK {2}", lastGrade, lastScore, lastBestStreak)
                : "";
            scoreboard.text = legend + "\n" + status + last;
        }
        else if (state == STATE_PAUSED)
        {
            scoreboard.text = string.Format("PAUSED\nDODGE {0}  HIT {1}  BEST {2}\n{3}",
                dodges, hits, bestStreak, status);
        }
        else if (state == STATE_READY)
        {
            string getSet = waitingForUpright ? "STAND UP STRAIGHT"
                : string.Format("{0}  GET SET {1:0.0}", (playArea != null ? playArea.DifficultyText(runDifficulty) : StationPlayArea.DifficultyName(runDifficulty)), Mathf.Max(0f, readyEndsAt - Time.time));
            scoreboard.text = string.Format("{0}\nDODGE {1}  HIT {2}  BEST {3}",
                getSet, dodges, hits, bestStreak);
        }
        else if (state == STATE_SESSION)
        {
            float left = Mathf.Max(0f, sessionEndsAt - Time.time);
            scoreboard.text = string.Format("{0}:{1:00}\nDODGE {2}  HIT {3}  STREAK {4}  BEST {5}\n{6}",
                Mathf.FloorToInt(left / 60f), Mathf.FloorToInt(left % 60f),
                dodges, hits, streak, bestStreak, waitingForCenter ? "BACK TO CENTER" : lastCall);
        }
    }
}
