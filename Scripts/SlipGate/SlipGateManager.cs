using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Slip Gate Station: punch the start pad in the lane -> calibration via the
// StationPlayArea -> 3 rounds of telegraphed punches from the sparring dummy ->
// grade -> punch the pad again. Leaving the lane pauses the run; resuming
// restarts the interrupted round's clock where it stopped, after a fresh READY
// countdown. Fully local, VR-only. Every attack is resolved from the tracked HMD
// position against the head zone at the punch's hit moment. The head zone
// follows the head during the READY countdown (held until the player stands
// upright) and is locked for the round; each attack waits for the head to return
// to it, and a dodge must leave it the way the telegraph asks. telegraphColors /
// telegraphClips here are the single source of the telegraph language and are
// pushed to the dummy in Start. With constantPace on, the run is one timed
// session at a fixed telegraph window and gap instead of ramping rounds.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SlipGateManager : UdonSharpBehaviour
{
    public const float WINDOW_FLOOR = 0.45f;

    public const int ATTACK_STRAIGHT = 0;
    public const int ATTACK_HOOK = 1;
    public const int ATTACK_UPPERCUT = 2;

    private const int STATE_IDLE = 0;
    private const int STATE_READY = 1;
    private const int STATE_ROUND = 2;
    private const int STATE_RESULTS = 3;
    private const int STATE_PAUSED = 4;

    [Header("Wiring")]
    public SlipGateDummy dummy;
    public PunchTarget startPad;
    public StationPlayArea playArea;
    public BoxCollider headZone;
    public TMP_Text scoreboard;
    public AudioSource feedbackSource;
    public AudioClip dodgeClip;
    public AudioClip hitClip;
    public AudioClip roundStartClip;
    public AudioClip runEndClip;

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
    [Tooltip("An attack only launches once the head is back inside the zone grown by this much (m); the round clock is frozen meanwhile.")]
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
    public int roundCount = 3;
    public float roundDuration = 45f;
    public int maxHearts = 5;
    public float readyDuration = 3f;
    public float firstAttackDelay = 1f;
    public float restartDebounce = 1f;
    public float minPadPunchSpeed = 1.5f;

    [Header("Telegraph windows (s), run progress 0..1 -> windowCurve -> lerp start..end")]
    public float windowStart = 1.2f;
    public float windowEnd = 0.45f;
    public AnimationCurve windowCurve;
    public float gapStart = 1.1f;
    public float gapEnd = 0.5f;

    [Header("Chains (straight -> hook from the other hand)")]
    public int chainFromRound = 2;
    public float[] chainChanceByRound = { 0f, 0.35f, 0.55f };
    public float chainGap = 0f;

    [Header("Constant pace (one timed session, no rounds, no speed ramp; overrides Run rounds, windows and chains)")]
    public bool constantPace = false;
    public float sessionDuration = 120f;
    [Tooltip("Telegraph window (s) for every attack; never below WINDOW_FLOOR.")]
    public float constantWindow = 0.8f;
    [Tooltip("Pause (s) after each attack lands before the next one.")]
    public float constantGap = 0.8f;
    [Tooltip("Chance 0..1 that an attack is a straight -> hook chain.")]
    public float constantChainChance = 0.25f;

    [Header("Grades (dodge rate 0..1, longest streak, clean rounds, arm dodge quality 0..1)")]
    public float gradeSRate = 0.95f;
    public int gradeSStreak = 30;
    public int gradeSClean = 2;
    public float gradeSQuality = 0.75f;
    public float gradeARate = 0.85f;
    public int gradeAStreak = 15;
    public int gradeAClean = 1;
    public float gradeAQuality = 0.55f;
    public float gradeBRate = 0.7f;
    public int gradeBStreak = 8;

    [Header("Feedback")]
    public Color textColor = Color.white;
    public Color dodgeFlash = new Color(0.2f, 1f, 0.35f, 1f);
    public Color hitFlash = new Color(1f, 0.15f, 0.15f, 1f);
    public float flashDuration = 0.35f;

    [Header("Progression hook (logged stub while unset)")]
    public UdonSharpBehaviour progressionHook;
    public string beltExpEvent = "OnSlipGateBeltExp";
    public string streakEvent = "OnSlipGateDodgeStreak";
    public int streakEventThreshold = 30;

    [HideInInspector] public string stationId = "slip_gate";
    [HideInInspector] public string lastGrade = "";
    [HideInInspector] public bool lastCompleted;
    [HideInInspector] public int lastDodges;
    [HideInInspector] public int lastHits;
    [HideInInspector] public float lastDodgeRate;
    [HideInInspector] public int lastBestStreak;
    [HideInInspector] public int lastCleanRounds;
    [HideInInspector] public int lastRoundsCompleted;
    [HideInInspector] public int lastPerfects;
    [HideInInspector] public int lastGoods;
    [HideInInspector] public int lastOks;
    [HideInInspector] public float lastQuality;

    private int state = STATE_IDLE;

    private int round;
    private int hearts;
    private int dodges;
    private int hits;
    private int streak;
    private int bestStreak;
    private int cleanRounds;
    private int roundHits;
    private int roundsCompleted;
    private bool streakEventFired;
    private int perfects;
    private int goods;
    private int oks;
    private int gradedAttacks;
    private float[] validSince = new float[SlipGateDummy.SLOTS];

    private float readyEndsAt;
    private float roundStartedAt;
    private float roundEndsAt;
    private float nextAttackAt;
    private float restartArmedAt;
    private float roundRemaining;
    private bool resumeRound;
    private float currentWindow;
    private int lastType = -1;
    private int sameTypeRun;
    private string lastCall = "";

    private Vector3 zoneCenter;
    private bool inLane;
    private bool waitingForCenter;
    private bool waitingForUpright;
    private bool hasResults;

    private Color flashColor;
    private float flashUntil;

    void Start()
    {
        if (windowEnd < WINDOW_FLOOR)
        {
            Debug.LogWarning("[SlipGate] windowEnd below the 0.45 s floor; clamping");
            windowEnd = WINDOW_FLOOR;
        }
        if (windowStart < windowEnd) windowStart = windowEnd;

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

        if ((state == STATE_READY || state == STATE_ROUND) && !vr)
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
            else if (now >= readyEndsAt) BeginRound(now);
        }
        else if (state == STATE_ROUND)
        {
            TickRound(now);
        }

        UpdateFlash(now);
        if (wasInLane != inLane || Time.frameCount % 6 == 0) UpdateScoreboard();
    }

    private void TickRound(float now)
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
            if (state != STATE_ROUND) return;
        }

        bool roundOver = now >= roundEndsAt;
        bool busy = dummy != null && dummy.IsBusy();
        waitingForCenter = false;
        if (!roundOver && now >= nextAttackAt && !busy)
        {
            if (HeadInsideBox(headZone, neutralMargin)) LaunchAttack(now);
            else HoldForCenter();
        }

        if (!roundOver || busy) return;
        EndRound(now);
    }

    private void LaunchAttack(float now)
    {
        if (dummy == null) { nextAttackAt = now + 1f; return; }
        float p = RunProgress(now);
        float window = CurrentWindowAt(now);
        bool rear = Random.value < 0.5f;
        float lastHit;

        if ((constantPace || round >= chainFromRound) && Random.value < ChainChance())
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
        currentWindow = window;
        nextAttackAt = lastHit + (constantPace ? Mathf.Max(constantGap, 0f) : Mathf.Lerp(gapStart, gapEnd, p));
    }

    private void HoldForCenter()
    {
        waitingForCenter = true;
        float dt = Time.deltaTime;
        roundStartedAt += dt;
        roundEndsAt += dt;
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

    private float ChainChance()
    {
        if (constantPace) return Mathf.Clamp01(constantChainChance);
        if (chainChanceByRound == null || chainChanceByRound.Length == 0) return 0f;
        int i = Mathf.Clamp(round - 1, 0, chainChanceByRound.Length - 1);
        return chainChanceByRound[i];
    }

    private int RoundCount()
    {
        return constantPace ? 1 : Mathf.Max(roundCount, 1);
    }

    private float RoundDuration()
    {
        return constantPace ? sessionDuration : roundDuration;
    }

    private float CurrentWindowAt(float now)
    {
        if (constantPace) return Mathf.Max(constantWindow, WINDOW_FLOOR);
        return WindowAt(RunProgress(now));
    }

    private float RunProgress(float now)
    {
        int rounds = RoundCount();
        float duration = RoundDuration();
        float inRound = duration > 0f ? Mathf.Clamp01((now - roundStartedAt) / duration) : 1f;
        return Mathf.Clamp01((round - 1 + inRound) / rounds);
    }

    public float WindowAt(float progress)
    {
        float k = progress;
        if (windowCurve != null && windowCurve.length > 0) k = Mathf.Clamp01(windowCurve.Evaluate(progress));
        return Mathf.Max(Mathf.Lerp(windowStart, windowEnd, k), WINDOW_FLOOR);
    }

    private void Resolve(bool hit, string call)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (hit)
        {
            hits++;
            roundHits++;
            hearts--;
            streak = 0;
            lastCall = call;
            Flash(hitFlash);
            PlayFeedback(hitClip, 1f);
            if (player != null)
            {
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.2f, 1f, 0.5f);
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.2f, 1f, 0.5f);
            }
            if (hearts <= 0)
            {
                hearts = 0;
                FinishRun(false);
                return;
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
        if (state != STATE_READY && state != STATE_ROUND) return;
        float now = Time.time;
        // attacks in flight are dropped unresolved: they count as neither dodge nor hit
        StopHazards();
        resumeRound = state == STATE_ROUND;
        if (resumeRound) roundRemaining = Mathf.Max(0f, roundEndsAt - now);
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
        round = 1;
        hearts = maxHearts;
        dodges = 0;
        hits = 0;
        streak = 0;
        bestStreak = 0;
        cleanRounds = 0;
        roundHits = 0;
        roundsCompleted = 0;
        streakEventFired = false;
        perfects = 0;
        goods = 0;
        oks = 0;
        gradedAttacks = 0;
        lastType = -1;
        sameTypeRun = 0;
        currentWindow = constantPace ? Mathf.Max(constantWindow, WINDOW_FLOOR) : windowStart;
        resumeRound = false;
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

    private void BeginRound(float now)
    {
        state = STATE_ROUND;
        if (resumeRound)
        {
            resumeRound = false;
            roundStartedAt = now - (RoundDuration() - roundRemaining);
            roundEndsAt = now + roundRemaining;
        }
        else
        {
            roundHits = 0;
            roundStartedAt = now;
            roundEndsAt = now + RoundDuration();
        }
        nextAttackAt = now + firstAttackDelay;
        currentWindow = CurrentWindowAt(now);
        PlayFeedback(roundStartClip, 0.8f);
        UpdateScoreboard();
    }

    private void EndRound(float now)
    {
        if (roundHits == 0) cleanRounds++;
        roundsCompleted = round;
        if (round >= RoundCount())
        {
            FinishRun(true);
            return;
        }
        round++;
        EnterReady(now);
    }

    private void FinishRun(bool completed)
    {
        StopHazards();
        int total = dodges + hits;
        lastCompleted = completed;
        lastDodges = dodges;
        lastHits = hits;
        lastDodgeRate = total > 0 ? (float)dodges / total : 0f;
        lastBestStreak = bestStreak;
        lastCleanRounds = cleanRounds;
        lastRoundsCompleted = roundsCompleted;
        lastPerfects = perfects;
        lastGoods = goods;
        lastOks = oks;
        lastQuality = gradedAttacks > 0 ? (perfects * 3f + goods * 2f + oks) / (gradedAttacks * 3f) : 0f;
        lastGrade = GradeFor(lastDodgeRate, bestStreak, cleanRounds, lastQuality);
        hasResults = true;
        state = STATE_RESULTS;
        restartArmedAt = Time.time + restartDebounce;
        if (playArea != null) playArea.NotifyGameOver();
        PlayFeedback(runEndClip, 1f);
        UpdateScoreboard();
        FireProgression(beltExpEvent, string.Format("belt exp payout, grade {0}, {1}/{2} dodges, best streak {3}, clean rounds {4}, quality {5:0}%, completed {6}",
            lastGrade, lastDodges, total, lastBestStreak, lastCleanRounds, lastQuality * 100f, lastCompleted));
    }

    private void AbortRun()
    {
        StopHazards();
        state = STATE_IDLE;
        resumeRound = false;
        lastCall = "";
        if (playArea != null) playArea.NotifyGameOver();
        UpdateScoreboard();
    }

    private void StopHazards()
    {
        if (dummy != null) dummy.Stop();
    }

    public string GradeFor(float rate, int longestStreak, int clean, float quality)
    {
        // clean rounds only grade a round-based run
        bool cleanS = constantPace || clean >= gradeSClean;
        bool cleanA = constantPace || clean >= gradeAClean;
        if (rate >= gradeSRate && longestStreak >= gradeSStreak && cleanS && quality >= gradeSQuality) return "S";
        if (rate >= gradeARate && longestStreak >= gradeAStreak && cleanA && quality >= gradeAQuality) return "A";
        if (rate >= gradeBRate && longestStreak >= gradeBStreak) return "B";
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
        if (feedbackSource != null && clip != null) feedbackSource.PlayOneShot(clip, volume);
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

    private string HeartBar()
    {
        string s = "";
        for (int i = 0; i < maxHearts; i++) s += i < hearts ? "#" : "-";
        return "[" + s + "]";
    }

    private void UpdateScoreboard()
    {
        if (scoreboard == null) return;
        string status = playArea != null ? playArea.StatusText() : "";
        if (state == STATE_IDLE)
        {
            string legend = string.Format("<color=#{0}>SLIP</color>  <color=#{1}>DUCK</color>  <color=#{2}>LEAN BACK</color>",
                Hex(ATTACK_STRAIGHT), Hex(ATTACK_HOOK), Hex(ATTACK_UPPERCUT));
            string last = hasResults
                ? string.Format("\nLAST  GRADE {0}  {1}/{2}  BEST STREAK {3}", lastGrade, lastDodges, lastDodges + lastHits, lastBestStreak)
                : "";
            scoreboard.text = legend + "\n" + status + last;
        }
        else if (state == STATE_PAUSED)
        {
            scoreboard.text = string.Format("{0}\nHEARTS {1}\nDODGE {2}  HIT {3}  BEST {4}\n{5}",
                RoundLabel(), HeartBar(), dodges, hits, bestStreak, status);
        }
        else if (state == STATE_READY)
        {
            string getSet = waitingForUpright ? "STAND UP STRAIGHT" : string.Format("GET SET {0:0.0}", Mathf.Max(0f, readyEndsAt - Time.time));
            scoreboard.text = string.Format("{0}\n{1}\nHEARTS {2}\nDODGE {3}  HIT {4}  BEST {5}",
                RoundLabel(), getSet, HeartBar(), dodges, hits, bestStreak);
        }
        else if (state == STATE_ROUND)
        {
            float left = Mathf.Max(0f, roundEndsAt - Time.time);
            scoreboard.text = string.Format("{0}   {1}:{2:00}\nHEARTS {3}\nDODGE {4}  HIT {5}  STREAK {6}  BEST {7}\nWINDOW {8:0.00}s\n{9}",
                RoundLabel(), Mathf.FloorToInt(left / 60f), Mathf.FloorToInt(left % 60f), HeartBar(),
                dodges, hits, streak, bestStreak, currentWindow, waitingForCenter ? "BACK TO CENTER" : lastCall);
        }
        else
        {
            int total = lastDodges + lastHits;
            string outcome = lastCompleted ? "RUN COMPLETE" : (constantPace ? "DOWN" : string.Format("DOWN IN ROUND {0}", round));
            string clean = constantPace ? "" : string.Format("  CLEAN ROUNDS {0}", lastCleanRounds);
            scoreboard.text = string.Format("GRADE {0}\n{1}\nDODGE {2}/{3}  ({4:0}%)\nPERFECT {5}  GOOD {6}  OK {7}  QUALITY {8:0}%\nBEST STREAK {9}{10}\n{11}",
                lastGrade, outcome, lastDodges, total, lastDodgeRate * 100f, lastPerfects, lastGoods, lastOks, lastQuality * 100f,
                lastBestStreak, clean, status);
        }
    }

    private string RoundLabel()
    {
        return constantPace ? "SESSION" : string.Format("ROUND {0}/{1}", round, RoundCount());
    }
}
