using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Combo Cutter Station: step into the play area -> punch the start pad -> guard
// calibration (StationPlayArea) -> a fixed ladder of called combos punched into
// one cyan zone on the Holo-Coach -> accuracy % and C/B/A/S grade. Every step
// names the hand and the punch; there is no clock on the player: once the combo
// is called and the guard is up the zone stays lit until the combo lands or
// breaks, and each punch is judged only on hand, type and speed. Leaving the
// area pauses the run; resuming re-announces the interrupted combo. Fully local (no [UdonSynced]),
// VR-only; hits arrive via the zone's PunchTarget hook through
// ComboStationTarget.OnTargetHit. The station's own short phases (announce,
// break, landed) are driven from Update against phaseEndsAt so a stale delayed
// event can never fire into a newer run.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ComboStationManager : UdonSharpBehaviour
{
    private const int STATE_IDLE = 0;
    private const int STATE_ANNOUNCE = 1;
    private const int STATE_STEP = 2;
    private const int STATE_BREAK = 3;
    private const int STATE_LANDED = 4;
    private const int STATE_RESULTS = 5;
    private const int STATE_PAUSED = 6;

    public const int HAND_LEFT = 0;
    public const int HAND_RIGHT = 1;

    private const int PERFECT_POINTS = 100;
    private const int GOOD_POINTS = 50;

    private const string IdleMarquee = "COMBO CUTTER";

    [Header("Wiring")]
    public ComboStationTarget zone;
    public ComboStationTarget restartPad;
    public ComboHoloCoach coach;
    public ComboMarquee marquee;
    public ComboCuePlayer cues;
    public StationPlayArea playArea;

    [Header("Guard (m from the calibrated guard; a combo opens only with both hands inside it)")]
    public float guardRadius = 0.15f;

    // one hand + punch pair per step: L/R = left/right hand, J = jab (straight), H = hook, U = uppercut;
    // spaces are ignored. Names use orthodox terms (jab = left straight, cross = right straight).
    [Header("Ladder (steps like \"LJ RJ LH\": L/R hand + J/H/U punch)")]
    public string[] comboNames = { "Jab-Cross", "Jab-Lead Hook", "Jab-Rear Uppercut", "Jab-Cross-Hook", "Jab-Uppercut-Hook", "Cross-Hook-Cross", "Jab-Cross-Hook-Cross", "Jab-Cross-Uppercut-Hook" };
    public string[] comboSequences = { "LJ RJ", "LJ LH", "LJ RU", "LJ RJ LH", "LJ RU LH", "RJ LH RJ", "LJ RJ LH RJ", "LJ RJ RU LH" };

    [Header("Form grading (m/s)")]
    public float ignoreBelowSpeed = 1.5f;

    [Header("Difficulty (easy, medium, hard)")]
    [Tooltip("How many combos of the ladder a run plays, from the top; 0 plays the whole ladder")]
    public int[] combosPerDifficulty = { 4, 6, 0 };
    [Tooltip("m/s a punch needs to count; slower breaks the combo")]
    public float[] minPunchSpeeds = { 2f, 2.5f, 3f };
    [Tooltip("m/s a punch needs to count as PERFECT")]
    public float[] perfectSpeeds = { 3.8f, 4.5f, 5.2f };
    // set by the StationModeSelector before a game starts (StationPlayArea.DIFFICULTY_*); read when a run starts
    [HideInInspector] public int difficulty = StationPlayArea.DIFFICULTY_MEDIUM;

    [Header("Station pacing (s); the player is never timed")]
    public float announceDuration = 1.2f;
    public float breakDuration = 0.9f;
    public float landedDuration = 0.9f;
    public float restartDebounce = 1f;
    public float flashDuration = 0.35f;
    public float guardCueInterval = 0.4f;

    [Header("Grades (accuracy %)")]
    public float gradeS = 95f;
    public float gradeA = 80f;
    public float gradeB = 60f;

    [Header("Colors")]
    public Color successColor = new Color(0.2f, 1f, 0.35f, 0.9f);
    public Color breakColor = new Color(1f, 0.15f, 0.15f, 0.9f);
    // each step is shown in its hand's color: the zone while it waits for that step, the marquee cards and the stats text
    public Color leftHandColor = new Color(1f, 0.2f, 0.2f, 0.8f);
    public Color rightHandColor = new Color(0.2f, 0.45f, 1f, 0.8f);

    [Header("Events")]
    public UdonSharpBehaviour runCompleteTarget;
    public string runCompleteEvent = "OnComboRunComplete";

    [HideInInspector] public float lastAccuracy;
    [HideInInspector] public string lastGrade = "";
    [HideInInspector] public int lastPoints;
    [HideInInspector] public int lastPunches;
    [HideInInspector] public int lastBestStreak;

    [Header("Common result (read by PlayerProgress after runCompleteEvent)")]
    [HideInInspector] public int resultModeId = 1;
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
        if (progress != null) progress.ReportStationRun(resultModeId, resultDifficulty, resultScorePct, resultGrade, resultDuration, resultPunches);
    }

    private int state = STATE_IDLE;
    private float phaseEndsAt;

    private int[][] comboTypes;
    private int[][] comboHands;
    private string[] comboSourceNames;
    private int comboCount;      // combos in the parsed ladder
    private int runComboCount;   // of those, how many this run plays (the difficulty's share, from the top)
    private int runDifficulty = StationPlayArea.DIFFICULTY_MEDIUM;
    private float runMinSpeed = 2.5f;
    private float runPerfectSpeed = 4.5f;

    private bool guardCaptured;
    private Vector3 guardL;
    private Vector3 guardR;
    private bool outOfGuard;
    private bool inGuard;
    private int lastAreaState = -1;
    private float lastGuardCue = -999f;

    private int comboIndex;
    private int step;
    private int runPoints;
    private int runPunches;
    private float runStartedAt;
    private int streak;
    private int bestStreak;
    private int comboTries;
    private string lastJudgement = "";
    private float restartArmedAt;
    private bool hasResults;

    void Start()
    {
        ParseLadder();
        WireTarget(zone);
        WireTarget(restartPad);
        if (zone != null) zone.SetLit(false);
        if (restartPad != null) restartPad.SetLit(false);
        if (marquee != null)
        {
            marquee.SetHandColors(leftHandColor, rightHandColor);
            marquee.Clear(IdleMarquee);
        }
        if (playArea != null) playArea.station = this;
        else Debug.LogWarning("[ComboStation] No StationPlayArea wired; the station cannot start");
        UpdateStats();
    }

    private void WireTarget(ComboStationTarget t)
    {
        if (t == null) return;
        if (t.manager == null) t.manager = this;
        if (t.punchTarget == null) t.punchTarget = t.GetComponent<PunchTarget>();
        if (t.punchTarget != null && t.punchTarget.hitEventReceiver == null)
        {
            t.punchTarget.hitEventReceiver = t;
            t.punchTarget.hitEventName = "OnTargetHit";
        }
    }

    private void ParseLadder()
    {
        int n = comboSequences != null ? comboSequences.Length : 0;
        comboTypes = new int[n][];
        comboHands = new int[n][];
        comboSourceNames = new string[n];
        comboCount = 0;
        for (int i = 0; i < n; i++)
        {
            string seq = comboSequences[i];
            if (string.IsNullOrEmpty(seq)) continue;
            string codes = seq.Replace(" ", "").Replace("-", "");
            bool ok = codes.Length > 0 && codes.Length % 2 == 0;
            int steps = codes.Length / 2;
            int[] types = new int[steps];
            int[] hands = new int[steps];
            for (int c = 0; ok && c < steps; c++)
            {
                hands[c] = HandForCode(codes[c * 2]);
                types[c] = TypeForCode(codes[c * 2 + 1]);
                if (hands[c] < 0 || types[c] == (int)PunchType.None) ok = false;
            }
            if (!ok)
            {
                Debug.LogWarning("[ComboStation] Skipping combo with bad sequence (want hand + punch pairs like \"LJ RH\"): " + seq);
                continue;
            }
            comboTypes[comboCount] = types;
            comboHands[comboCount] = hands;
            comboSourceNames[comboCount] = comboNames != null && i < comboNames.Length ? comboNames[i] : null;
            comboCount++;
        }
    }

    private int HandForCode(char c)
    {
        if (c == 'L' || c == 'l') return HAND_LEFT;
        if (c == 'R' || c == 'r') return HAND_RIGHT;
        return -1;
    }

    public static string HandName(int hand)
    {
        return hand == HAND_LEFT ? "LEFT" : "RIGHT";
    }

    public Color HandColor(int hand)
    {
        return hand == HAND_LEFT ? leftHandColor : rightHandColor;
    }

    // the hand's name wrapped in a TMP color tag in that hand's color
    private string ColoredHand(int hand)
    {
        Color c = HandColor(hand);
        return string.Format("<color=#{0}{1}{2}>{3}</color>", Hex(c.r), Hex(c.g), Hex(c.b), HandName(hand));
    }

    private string Hex(float channel)
    {
        return Mathf.RoundToInt(Mathf.Clamp01(channel) * 255f).ToString("X2");
    }

    // tint the lit zone with the hand the current step wants
    private void TintZoneForStep()
    {
        if (zone == null || comboIndex >= runComboCount || step >= comboHands[comboIndex].Length) return;
        zone.SetLitColor(HandColor(comboHands[comboIndex][step]));
    }

    private int TypeForCode(char c)
    {
        if (c == 'J' || c == 'j') return (int)PunchType.Jab;
        if (c == 'H' || c == 'h') return (int)PunchType.Hook;
        if (c == 'U' || c == 'u') return (int)PunchType.Uppercut;
        return (int)PunchType.None;
    }

    void Update()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null)
        {
            if (state != STATE_IDLE) GoIdle();
            return;
        }

        float now = Time.time;
        RefreshStartPad(now);

        if (state == STATE_IDLE || state == STATE_RESULTS || state == STATE_PAUSED)
        {
            FollowAreaOnMarquee();
            if (Time.frameCount % 6 == 0) UpdateStats();
            return;
        }
        lastAreaState = -1;

        TickGuard(player, now);

        if (state == STATE_ANNOUNCE)
        {
            if (now >= phaseEndsAt && inGuard) LightStep();
        }
        else if (state == STATE_BREAK)
        {
            if (now >= phaseEndsAt) Announce();
        }
        else if (state == STATE_LANDED)
        {
            if (now >= phaseEndsAt)
            {
                comboIndex++;
                comboTries = 0;
                if (comboIndex >= runComboCount) FinishRun();
                else Announce();
            }
        }

        if (Time.frameCount % 6 == 0) UpdateStats();
    }

    private void TickGuard(VRCPlayerApi player, float now)
    {
        inGuard = false;
        if (!guardCaptured || playArea == null || !playArea.SampleGuard(player)) return;
        float dl = Vector3.Distance(playArea.LastSampleLeft(), guardL);
        float dr = Vector3.Distance(playArea.LastSampleRight(), guardR);
        inGuard = dl <= guardRadius && dr <= guardRadius;
        if (!inGuard) { outOfGuard = true; return; }
        if (!outOfGuard) return;
        outOfGuard = false;
        if (now - lastGuardCue < guardCueInterval) return;
        lastGuardCue = now;
        Cue(ComboCuePlayer.CUE_GUARD_READY);
    }

    private void RefreshStartPad(float now)
    {
        if (restartPad == null) return;
        bool want = playArea != null && playArea.CanStart() && now >= restartArmedAt;
        if (restartPad.IsLit() != want) restartPad.SetLit(want);
    }

    public void _OnAreaGameStart()
    {
        CaptureGuard();
        StartRun();
    }

    public void _OnAreaGameResume()
    {
        if (state != STATE_PAUSED) return;
        CaptureGuard();
        outOfGuard = false;
        // the interrupted combo is replayed from its first step without costing a try
        comboTries--;
        Announce();
    }

    public void _OnAreaGamePause()
    {
        if (state == STATE_IDLE || state == STATE_RESULTS || state == STATE_PAUSED) return;
        state = STATE_PAUSED;
        if (zone != null) zone.SetLit(false);
        UpdateStats();
    }

    public void _OnAreaGameAbort()
    {
        if (state == STATE_PAUSED) GoIdle();
    }

    private void CaptureGuard()
    {
        guardL = playArea.GuardLeft();
        guardR = playArea.GuardRight();
        guardCaptured = true;
    }

    private void StartRun()
    {
        runDifficulty = Mathf.Clamp(difficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
        runMinSpeed = StationPlayArea.ForDifficulty(minPunchSpeeds, runDifficulty, 2.5f);
        runPerfectSpeed = StationPlayArea.ForDifficulty(perfectSpeeds, runDifficulty, 4.5f);
        runComboCount = comboCount;
        if (combosPerDifficulty != null && combosPerDifficulty.Length > 0)
        {
            int want = combosPerDifficulty[Mathf.Clamp(runDifficulty, 0, combosPerDifficulty.Length - 1)];
            if (want > 0 && want < comboCount) runComboCount = want;
        }
        comboIndex = 0;
        runPoints = 0;
        runPunches = 0;
        runStartedAt = Time.time;
        streak = 0;
        bestStreak = 0;
        comboTries = 0;
        lastJudgement = "";
        outOfGuard = false;
        if (runComboCount == 0) { FinishRun(); return; }
        Announce();
    }

    private void Announce()
    {
        state = STATE_ANNOUNCE;
        step = 0;
        comboTries++;
        phaseEndsAt = Time.time + announceDuration;
        if (zone != null) zone.SetLit(false);
        Cue(ComboCuePlayer.CUE_ANNOUNCE);
        if (marquee != null)
        {
            int[] types = comboTypes[comboIndex];
            marquee.Announce(string.Format("COMBO {0}/{1}\n{2}", comboIndex + 1, runComboCount, ComboName(comboIndex)), types, comboHands[comboIndex], types.Length);
        }
        UpdateStats();
    }

    // the zone stays lit for the whole combo; the player throws each step whenever ready
    private void LightStep()
    {
        state = STATE_STEP;
        Cue(ComboCuePlayer.CUE_STEP_LIT);
        TintZoneForStep();
        if (zone != null) zone.SetLit(true);
        if (marquee != null) marquee.SetStep(step);
    }

    public void HandleTargetHit(ComboStationTarget target)
    {
        if (target == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null || !player.IsUserInVR()) return;

        if (target == restartPad) { HandleStartPad(); return; }
        if (target != zone || zone.punchTarget == null) return;

        float speed = zone.punchTarget.LastPunchSpeed;
        // a glove drifting through the zone is not a thrown punch at all
        if (speed < ignoreBelowSpeed) return;

        // punches into the dark zone (while the combo is being called or between combos) are not judged
        if (state != STATE_STEP) return;
        GradePunch(zone.punchTarget.LastPunchWasLeft ? HAND_LEFT : HAND_RIGHT, (int)zone.punchTarget.LastPunchType, speed);
    }

    private void GradePunch(int hand, int type, float speed)
    {
        runPunches++;
        int expectedHand = comboHands[comboIndex][step];
        int expected = comboTypes[comboIndex][step];
        if (hand != expectedHand)
        {
            Break(string.Format("{0} HAND - WANTED {1} {2}", ColoredHand(hand), ColoredHand(expectedHand), PunchClassifier.TypeName((PunchType)expected)));
            return;
        }
        if (type != expected)
        {
            Break(string.Format("{0} - WANTED {1}", PunchClassifier.TypeName((PunchType)type), PunchClassifier.TypeName((PunchType)expected)));
            return;
        }
        if (speed < runMinSpeed)
        {
            Break(string.Format("TOO SLOW {0:0.0} m/s", speed));
            return;
        }

        bool perfect = speed >= runPerfectSpeed;
        runPoints += perfect ? PERFECT_POINTS : GOOD_POINTS;
        streak++;
        if (streak > bestStreak) bestStreak = streak;
        lastJudgement = string.Format("{0}  {1} {2}  {3:0.0} m/s", perfect ? "PERFECT" : "GOOD", ColoredHand(hand), PunchClassifier.TypeName((PunchType)type), speed);

        Cue(perfect ? ComboCuePlayer.CUE_PERFECT : ComboCuePlayer.CUE_GOOD);
        if (zone != null) zone.Flash(successColor, flashDuration);
        if (perfect && coach != null) coach.Flash(successColor, flashDuration);

        step++;
        if (step >= comboTypes[comboIndex].Length)
        {
            ComboLanded();
            return;
        }
        TintZoneForStep();
        if (marquee != null) marquee.SetStep(step);
        UpdateStats();
    }

    // the miss is already counted in runPunches by the caller; a break never
    // ends the run, it only re-announces the same combo after breakDuration
    private void Break(string reason)
    {
        state = STATE_BREAK;
        phaseEndsAt = Time.time + breakDuration;
        streak = 0;
        lastJudgement = "MISS  " + reason;
        Cue(ComboCuePlayer.CUE_MISS);
        if (zone != null)
        {
            zone.SetLit(false);
            zone.Flash(breakColor, flashDuration);
        }
        if (coach != null)
        {
            coach.Flash(breakColor, flashDuration);
            coach.Mock();
        }
        if (marquee != null) marquee.MarkBroken(step);
        UpdateStats();
    }

    private void ComboLanded()
    {
        state = STATE_LANDED;
        phaseEndsAt = Time.time + landedDuration;
        Cue(ComboCuePlayer.CUE_COMBO_LANDED);
        if (zone != null) zone.SetLit(false);
        if (coach != null) coach.Flash(successColor, flashDuration * 2f);
        if (marquee != null)
        {
            marquee.MarkAllDone();
            marquee.SetTitle(string.Format("COMBO {0}/{1}\nLANDED!", comboIndex + 1, runComboCount));
        }
        UpdateStats();
    }

    private void FinishRun()
    {
        lastPoints = runPoints;
        lastPunches = runPunches;
        lastBestStreak = bestStreak;
        lastAccuracy = AccuracyPercent(runPoints, runPunches);
        lastGrade = GradeFor(lastAccuracy);
        resultScorePct = lastAccuracy;
        resultGrade = lastGrade;
        resultDifficulty = runDifficulty;
        resultDuration = Time.time - runStartedAt;
        resultPunches = lastPunches;
        hasResults = true;
        runsCompleted++;
        state = STATE_RESULTS;
        restartArmedAt = Time.time + restartDebounce;
        if (zone != null) zone.SetLit(false);
        if (restartPad != null) restartPad.SetLit(false);
        if (playArea != null)
        {
            playArea.NotifyGameOver();
            playArea.PlayEndGong();
        }
        Cue(ComboCuePlayer.CUE_RUN_COMPLETE);
        if (marquee != null) marquee.Clear("GRADE " + lastGrade);
        UpdateStats();
        ReportToProgress();
        if (runCompleteTarget != null && !string.IsNullOrEmpty(runCompleteEvent))
            runCompleteTarget.SendCustomEvent(runCompleteEvent);
    }

    private void HandleStartPad()
    {
        if (Time.time < restartArmedAt) return;
        if (playArea == null || !playArea.RequestStart()) return;
        Cue(ComboCuePlayer.CUE_RESTART);
        if (restartPad != null) restartPad.Flash(successColor, flashDuration);
    }

    private void FollowAreaOnMarquee()
    {
        if (playArea == null || marquee == null) return;
        int areaState = playArea.GetState();
        if (areaState == lastAreaState) return;
        lastAreaState = areaState;
        if (areaState == StationPlayArea.AREA_CALIBRATING) marquee.Clear("CALIBRATING");
        else if (areaState == StationPlayArea.AREA_SETTLING) marquee.Clear("GET READY");
        else if (state == STATE_PAUSED) marquee.Clear("PAUSED");
        else if (state == STATE_RESULTS) marquee.Clear("GRADE " + lastGrade);
        else marquee.Clear(IdleMarquee);
    }

    private void GoIdle()
    {
        state = STATE_IDLE;
        guardCaptured = false;
        if (zone != null) zone.SetLit(false);
        if (restartPad != null) restartPad.SetLit(false);
        if (marquee != null) marquee.Clear(IdleMarquee);
        if (playArea != null) playArea.NotifyGameOver();
        UpdateStats();
    }

    private bool WaitingForGuard()
    {
        return state == STATE_ANNOUNCE && Time.time >= phaseEndsAt && !inGuard;
    }

    public float AccuracyPercent(int points, int punches)
    {
        if (punches <= 0) return 0f;
        return 100f * points / (PERFECT_POINTS * (float)punches);
    }

    public string GradeFor(float accuracy)
    {
        if (accuracy >= gradeS) return "S";
        if (accuracy >= gradeA) return "A";
        if (accuracy >= gradeB) return "B";
        return "C";
    }

    private string ComboName(int i)
    {
        if (comboSourceNames != null && i < comboSourceNames.Length && !string.IsNullOrEmpty(comboSourceNames[i])) return comboSourceNames[i];
        return "COMBO " + (i + 1);
    }

    private void Cue(int cue)
    {
        if (cues != null) cues.Play(cue);
    }

    private void UpdateStats()
    {
        if (marquee == null) return;
        // while settling the title already reads GET READY
        string status = playArea != null && playArea.GetState() != StationPlayArea.AREA_SETTLING ? playArea.StatusText() : "";
        if (state == STATE_IDLE)
        {
            string results = hasResults
                ? string.Format("LAST {0:0.0}%  GRADE {1}  BEST STREAK {2}", lastAccuracy, lastGrade, lastBestStreak)
                : "";
            marquee.SetStats(status + "\n" + results);
        }
        else if (state == STATE_RESULTS)
        {
            marquee.SetStats(string.Format("ACCURACY {0:0.0}%  POINTS {1}/{2}  BEST STREAK {3}\n{4}",
                lastAccuracy, lastPoints, lastPunches * PERFECT_POINTS, lastBestStreak, status));
        }
        else if (state == STATE_PAUSED)
        {
            marquee.SetStats(string.Format("COMBO {0}/{1}  ACCURACY {2:0.0}%\n{3}",
                comboIndex + 1, runComboCount, AccuracyPercent(runPoints, runPunches), status));
        }
        else
        {
            string next = "";
            if (WaitingForGuard()) next = "  GUARD UP";
            else if (state == STATE_STEP)
                next = string.Format("  NEXT {0} {1}", ColoredHand(comboHands[comboIndex][step]), PunchClassifier.TypeName((PunchType)comboTypes[comboIndex][step]));
            marquee.SetStats(string.Format("TRY {0}  ACCURACY {1:0.0}%  STREAK {2}{3}\n{4}",
                comboTries, AccuracyPercent(runPoints, runPunches), streak, next, lastJudgement));
        }
    }
}
