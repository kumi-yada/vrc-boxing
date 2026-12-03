using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Combo Cutter Station: step into the play area -> punch the start pad -> guard
// calibration (StationPlayArea) -> a fixed ladder of called combos punched into
// one cyan zone on the Holo-Coach -> accuracy % and C/B/A/S grade. Leaving the
// area pauses the run; resuming re-announces the interrupted combo. Fully local (no [UdonSynced]),
// VR-only; hits arrive via the zone's PunchTarget hook through
// ComboStationTarget.OnTargetHit. Timed phases are driven from Update against
// phaseEndsAt so a stale delayed event can never fire into a newer run.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ComboStationManager : UdonSharpBehaviour
{
    private const int STATE_IDLE = 0;
    private const int STATE_ANNOUNCE = 1;
    private const int STATE_STEP = 2;
    private const int STATE_GAP = 3;
    private const int STATE_BREAK = 4;
    private const int STATE_LANDED = 5;
    private const int STATE_RESULTS = 6;
    private const int STATE_PAUSED = 7;

    private const int PERFECT_POINTS = 100;
    private const int GOOD_POINTS = 50;

    private const string IdleMarquee = "COMBO CUTTER\nPUNCH START";

    [Header("Wiring")]
    public ComboStationTarget zone;
    public ComboStationTarget restartPad;
    public ComboHoloCoach coach;
    public ComboMarquee marquee;
    public ComboCuePlayer cues;
    public TMP_Text scoreboard;
    public StationPlayArea playArea;

    [Header("Guard (m from the calibrated guard; a combo opens from guardRadius, later steps from chainGuardRadius)")]
    public float guardRadius = 0.15f;
    public float chainGuardRadius = 0.25f;

    [Header("Ladder (J = jab, H = hook, U = uppercut)")]
    public string[] comboNames = { "Jab-Hook", "Jab-Uppercut", "Hook-Uppercut", "Jab-Hook-Uppercut", "Uppercut-Hook-Jab", "Hook-Jab-Uppercut" };
    public string[] comboSequences = { "JH", "JU", "HU", "JHU", "UHJ", "HJU" };

    [Header("Form grading (m/s)")]
    public float ignoreBelowSpeed = 1.5f;
    public float minPunchSpeed = 2.5f;
    public float perfectSpeed = 4.5f;

    [Header("Timing (s)")]
    public float announceDuration = 1.2f;
    public float stepGap = 0.12f;
    public float breakDuration = 0.9f;
    public float landedDuration = 0.9f;
    public float stallTimeout = 10f;
    public float restartDebounce = 1f;
    public float flashDuration = 0.35f;
    public float guardBobInterval = 0.4f;

    [Header("Grades (accuracy %)")]
    public float gradeS = 95f;
    public float gradeA = 80f;
    public float gradeB = 60f;

    [Header("Colors")]
    public Color successColor = new Color(0.2f, 1f, 0.35f, 0.9f);
    public Color breakColor = new Color(1f, 0.15f, 0.15f, 0.9f);

    [Header("Events")]
    public UdonSharpBehaviour runCompleteTarget;
    public string runCompleteEvent = "OnComboRunComplete";

    [HideInInspector] public float lastAccuracy;
    [HideInInspector] public string lastGrade = "";
    [HideInInspector] public int lastPoints;
    [HideInInspector] public int lastPunches;
    [HideInInspector] public int lastBestStreak;

    private int state = STATE_IDLE;
    private float phaseEndsAt;

    private int[][] comboTypes;
    private int comboCount;

    private bool guardCaptured;
    private Vector3 guardL;
    private Vector3 guardR;
    private bool outOfGuard;
    private bool inGuard;
    private bool inChainGuard;
    private int lastAreaState = -1;
    private float lastGuardBob = -999f;

    private int comboIndex;
    private int step;
    private float stepLitAt;
    private int runPoints;
    private int runPunches;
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
        if (marquee != null) marquee.Clear(IdleMarquee);
        if (playArea != null) playArea.station = this;
        else Debug.LogWarning("[ComboStation] No StationPlayArea wired; the station cannot start");
        UpdateScoreboard();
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
        comboCount = 0;
        for (int i = 0; i < n; i++)
        {
            string seq = comboSequences[i];
            if (string.IsNullOrEmpty(seq)) continue;
            int[] types = new int[seq.Length];
            bool ok = true;
            for (int c = 0; c < seq.Length; c++)
            {
                types[c] = TypeForCode(seq[c]);
                if (types[c] == (int)PunchType.None) ok = false;
            }
            if (!ok)
            {
                Debug.LogWarning("[ComboStation] Skipping combo with bad sequence: " + seq);
                continue;
            }
            comboTypes[comboCount++] = types;
        }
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
            if (Time.frameCount % 6 == 0) UpdateScoreboard();
            return;
        }
        lastAreaState = -1;

        TickGuard(player, now);

        if (state == STATE_ANNOUNCE)
        {
            if (now >= phaseEndsAt && inGuard) LightStep();
        }
        else if (state == STATE_STEP)
        {
            if (now - stepLitAt >= stallTimeout)
            {
                // a stall is a "no contact" MISS, so it costs one punch of accuracy
                runPunches++;
                Break("STALL");
            }
        }
        else if (state == STATE_GAP)
        {
            if (now >= phaseEndsAt && inChainGuard) LightStep();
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
                if (comboIndex >= comboCount) FinishRun();
                else Announce();
            }
        }

        if (Time.frameCount % 6 == 0) UpdateScoreboard();
    }

    private void TickGuard(VRCPlayerApi player, float now)
    {
        inGuard = false;
        inChainGuard = false;
        if (!guardCaptured || playArea == null || !playArea.SampleGuard(player)) return;
        float dl = Vector3.Distance(playArea.LastSampleLeft(), guardL);
        float dr = Vector3.Distance(playArea.LastSampleRight(), guardR);
        inGuard = dl <= guardRadius && dr <= guardRadius;
        inChainGuard = dl <= chainGuardRadius && dr <= chainGuardRadius;
        if (!inGuard) { outOfGuard = true; return; }
        if (!outOfGuard) return;
        outOfGuard = false;
        if (now - lastGuardBob < guardBobInterval) return;
        lastGuardBob = now;
        Cue(ComboCuePlayer.CUE_GUARD_READY);
        if (coach != null) coach.GuardBob();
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
        UpdateScoreboard();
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
        comboIndex = 0;
        runPoints = 0;
        runPunches = 0;
        streak = 0;
        bestStreak = 0;
        comboTries = 0;
        lastJudgement = "";
        outOfGuard = false;
        if (comboCount == 0) { FinishRun(); return; }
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
            marquee.Announce(string.Format("COMBO {0}/{1}\n{2}", comboIndex + 1, comboCount, ComboName(comboIndex)), types, types.Length);
        }
        UpdateScoreboard();
    }

    private void LightStep()
    {
        state = STATE_STEP;
        stepLitAt = Time.time;
        Cue(ComboCuePlayer.CUE_STEP_LIT);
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

        if (state == STATE_STEP)
        {
            GradePunch((int)zone.punchTarget.LastPunchType, speed);
        }
        else if (state == STATE_ANNOUNCE || state == STATE_GAP)
        {
            runPunches++;
            Break("EARLY");
        }
    }

    private void GradePunch(int type, float speed)
    {
        runPunches++;
        int expected = comboTypes[comboIndex][step];
        if (type != expected)
        {
            Break(string.Format("{0} - WANTED {1}", PunchClassifier.TypeName((PunchType)type), PunchClassifier.TypeName((PunchType)expected)));
            return;
        }
        if (speed < minPunchSpeed)
        {
            Break(string.Format("TOO SLOW {0:0.0} m/s", speed));
            return;
        }

        bool perfect = speed >= perfectSpeed;
        runPoints += perfect ? PERFECT_POINTS : GOOD_POINTS;
        streak++;
        if (streak > bestStreak) bestStreak = streak;
        lastJudgement = string.Format("{0}  {1}  {2:0.0} m/s", perfect ? "PERFECT" : "GOOD", PunchClassifier.TypeName((PunchType)type), speed);

        Cue(perfect ? ComboCuePlayer.CUE_PERFECT : ComboCuePlayer.CUE_GOOD);
        if (zone != null) zone.Flash(successColor, flashDuration);
        if (perfect && coach != null) coach.Flash(successColor, flashDuration);

        step++;
        if (step >= comboTypes[comboIndex].Length)
        {
            ComboLanded();
            return;
        }
        state = STATE_GAP;
        phaseEndsAt = Time.time + stepGap;
        if (zone != null) zone.SetLit(false);
        if (marquee != null) marquee.SetStep(step);
        UpdateScoreboard();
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
        UpdateScoreboard();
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
            marquee.SetTitle(string.Format("COMBO {0}/{1}\nLANDED!", comboIndex + 1, comboCount));
        }
        UpdateScoreboard();
    }

    private void FinishRun()
    {
        lastPoints = runPoints;
        lastPunches = runPunches;
        lastBestStreak = bestStreak;
        lastAccuracy = AccuracyPercent(runPoints, runPunches);
        lastGrade = GradeFor(lastAccuracy);
        hasResults = true;
        state = STATE_RESULTS;
        restartArmedAt = Time.time + restartDebounce;
        if (zone != null) zone.SetLit(false);
        if (restartPad != null) restartPad.SetLit(false);
        if (playArea != null) playArea.NotifyGameOver();
        Cue(ComboCuePlayer.CUE_RUN_COMPLETE);
        if (marquee != null) marquee.Clear("GRADE " + lastGrade + "\nPUNCH START");
        UpdateScoreboard();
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
        if (areaState == StationPlayArea.AREA_CALIBRATING) marquee.Clear("RAISE YOUR GUARD\nHOLD STILL");
        else if (areaState == StationPlayArea.AREA_SETTLING) marquee.Clear("GET READY");
        else if (state == STATE_PAUSED) marquee.Clear("PAUSED");
        else if (state == STATE_RESULTS) marquee.Clear("GRADE " + lastGrade + "\nPUNCH START");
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
        UpdateScoreboard();
    }

    private bool WaitingForGuard()
    {
        if (Time.time < phaseEndsAt) return false;
        if (state == STATE_ANNOUNCE) return !inGuard;
        if (state == STATE_GAP) return !inChainGuard;
        return false;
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
        if (comboNames != null && i < comboNames.Length && !string.IsNullOrEmpty(comboNames[i])) return comboNames[i];
        return "COMBO " + (i + 1);
    }

    private void Cue(int cue)
    {
        if (cues != null) cues.Play(cue);
    }

    private void UpdateScoreboard()
    {
        if (scoreboard == null) return;
        string results = hasResults
            ? string.Format("LAST  {0:0.0}%  GRADE {1}  BEST STREAK {2}", lastAccuracy, lastGrade, lastBestStreak)
            : "";

        string status = playArea != null ? playArea.StatusText() : "";
        if (state == STATE_IDLE)
        {
            scoreboard.text = "COMBO CUTTER\n" + status + "\n" + results;
        }
        else if (state == STATE_RESULTS)
        {
            scoreboard.text = string.Format(
                "ACCURACY {0:0.0}%\nGRADE {1}\nPOINTS {2} / {3}  BEST STREAK {4}\n{5}",
                lastAccuracy, lastGrade, lastPoints, lastPunches * PERFECT_POINTS, lastBestStreak, status);
        }
        else if (state == STATE_PAUSED)
        {
            scoreboard.text = string.Format("COMBO {0}/{1}  ACCURACY {2:0.0}%\n{3}",
                comboIndex + 1, comboCount, AccuracyPercent(runPoints, runPunches), status);
        }
        else
        {
            string stall = state == STATE_STEP
                ? string.Format("  STALL {0:0}", Mathf.Max(0f, stallTimeout - (Time.time - stepLitAt)))
                : "";
            if (WaitingForGuard()) stall = "  GUARD UP";
            scoreboard.text = string.Format(
                "COMBO {0}/{1}  TRY {2}\nACCURACY {3:0.0}%  STREAK {4}{5}\n{6}",
                comboIndex + 1, comboCount, comboTries, AccuracyPercent(runPoints, runPunches), streak, stall, lastJudgement);
        }
    }
}
