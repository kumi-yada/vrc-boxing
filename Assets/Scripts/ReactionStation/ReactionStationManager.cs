using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Reaction Station (Punch-a-Lite): hit spots on the sparring dummy light up one
// at a time and stay lit until punched. A 60 s run scores each hit by reaction time and ends
// with score / hits / avg + fastest reaction / letter grade. Starting, the
// calibration and pausing on leaving go through the StationPlayArea. Fully local to
// each player (no [UdonSynced] fields, no network traffic), exactly how
// PunchTarget already works; hits arrive via the PunchTarget hit hook routed
// through ReactionStationPad.OnPadHit.
//
// The HUD texts come from the Localization tables (stations.* keys), and are English without the manager or a key.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ReactionStationManager : UdonSharpBehaviour
{
    private const int STATE_IDLE = 0;
    private const int STATE_READY = 1;
    private const int STATE_RUNNING = 2;
    private const int STATE_PAUSED = 3;

    [Header("Wiring")]
    public ReactionStationPad[] pads;       // the dummy's hit spots, in ring order (neighbours never follow each other)
    public ReactionStationPad startPad;     // punching this in Idle starts a run
    public TMP_Text hud;                    // debug HUD
    public StationPlayArea playArea;

    [Header("Dummy hit reaction (local)")]
    public Transform dummyRoot;             // parent of the animated model, never an animated bone
    public float recoilDuration = 0.22f;
    public float recoilDistance = 0.035f;    // m at a 5 m/s punch
    public float recoilAngle = 3f;          // degrees at a 5 m/s punch

    private bool dummyPoseCached;
    private Vector3 dummyBasePosition;
    private Quaternion dummyBaseRotation;
    private Vector3 recoilOffset;
    private Vector3 recoilEuler;
    private float recoilStartedAt;
    private bool recoiling;

    [Header("Run tuning")]
    public float runDuration = 60f;         // s
    public float readyDuration = 1.5f;      // s "READY" phase before the run begins
    public float minGlobalHitInterval = 0.1f; // s; hits register at most this often
    public int recentPadCount = 2;          // never reuse one of the last N pads
    public float guardRadius = 0.2f;        // m; the next pad lights only once both hands are back in the calibrated guard
    public float minPadPunchSpeed = 1.5f;   // m/s; slower contacts on a lit pad are ignored

    [Header("Scoring (by reaction time, s)")]
    public float fastReaction = 0.35f;      // <= this scores maxPoints
    public float slowReaction = 1.5f;       // >= this scores minPoints; linear between
    public int maxPoints = 100;
    public int minPoints = 25;

    [Header("Grades (by average reaction time, s)")]
    public float gradeS = 0.45f;
    public float gradeA = 0.65f;
    public float gradeB = 0.9f;
    public float gradeC = 1.2f;

    [Header("Difficulty (easy, medium, hard)")]
    [Tooltip("s between a hit and the next pad lighting")]
    public float[] nextPadDelays = { 0.45f, 0.25f, 0.1f };
    [Tooltip("Scales fastReaction, slowReaction and the grade thresholds: below 1 a hit has to come quicker for the same points and grade")]
    public float[] reactionScales = { 1.3f, 1f, 0.8f };
    // set by the StationModeSelector before a game starts (StationPlayArea.DIFFICULTY_*); read when a run starts
    [HideInInspector] public int difficulty = StationPlayArea.DIFFICULTY_MEDIUM;

    [Header("Events")]
    public UdonSharpBehaviour runCompleteTarget;
    public string runCompleteEvent = "OnRunComplete";
    public UdonSharpBehaviour padActivatedTarget;
    public string padActivatedEvent = "OnPadActivated";
    public UdonSharpBehaviour hitTarget;
    public string hitEvent = "OnHit";

    [Header("Results (last completed run)")]
    [HideInInspector] public int lastScore;
    [HideInInspector] public int lastHits;
    [HideInInspector] public float lastAvgReaction;
    [HideInInspector] public float lastFastestReaction;
    [HideInInspector] public string lastGrade = "";
    [HideInInspector] public float lastDuration;

    [Header("Common result (read by PlayerProgress after runCompleteEvent)")]
    [HideInInspector] public int resultModeId = 0;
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
    private float readyEndTime;
    private float nextPadAt;
    private float runEndTime;
    private float runRemaining;
    private int activePad = -1;
    private float lastAcceptedHitTime = -999f;
    private int runScore;
    private int runHits;
    private float runReactionSum;
    private float runFastestReaction = -1f;
    private bool hasResults;
    private int runDifficulty = StationPlayArea.DIFFICULTY_MEDIUM;
    private float runPadDelay = 0.25f;
    private float runReactionScale = 1f;
    private int[] recentPads;   // ring buffer of the last recentPadCount used pad indices
    private int recentHead;
    private int recentCount;

    // Scene object, looked up by name in Start; the HUD texts are re-read from its tables only when the language changes.
    private LocalizationManager localization;
    private int textLanguage = -1;
    private string txtLive = "TIME {0:0.0}  SCORE {1}  HITS {2}";
    private string txtResult = "SCORE {0}  HITS {1}";
    private string txtTimes = "AVG {0:0.000}s  BEST {1:0.000}s  GRADE {2}";
    private string txtReady = "READY";
    private string txtGuardUp = "GUARD UP";

    void Start()
    {
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
        int size = recentPadCount < 1 ? 1 : recentPadCount;
        recentPads = new int[size];
        recentHead = 0;
        recentCount = 0;
        if (pads != null)
        {
            for (int i = 0; i < pads.Length; i++)
            {
                if (pads[i] == null) continue;
                pads[i].padIndex = i;
                if (pads[i].manager == null) pads[i].manager = this;
                pads[i].SetLit(false);
            }
        }
        if (startPad != null && startPad.manager == null) startPad.manager = this;
        if (playArea != null) playArea.station = this;
        else Debug.LogWarning("[ReactionStation] No StationPlayArea wired; the station cannot start");
        UpdateHud();
    }

    void Update()
    {
        UpdateDummyRecoil(Time.time);
        RefreshStartPad();
        if (state == STATE_IDLE || state == STATE_PAUSED)
        {
            if (Time.frameCount % 6 == 0) UpdateHud();
            return;
        }
        // local player gone mid-run: silently abort, no results published
        if (Networking.LocalPlayer == null) { AbortRun(); return; }
        if (state == STATE_RUNNING)
        {
            // strictly greater: a punch on the run's final frame still counts,
            // discarding happens only after the punch checks
            if (Time.time > runEndTime) { EndRun(); return; }
            if (activePad < 0 && Time.time >= nextPadAt && HandsInGuard()) ActivateNextPad();
            if (Time.frameCount % 6 == 0) UpdateHud();
        }
    }

    private void RefreshStartPad()
    {
        if (startPad == null) return;
        bool want = playArea != null && playArea.CanStart();
        if (startPad.IsLit() != want) startPad.SetLit(want);
    }

    public void _OnAreaGameStart()
    {
        if (pads == null || pads.Length == 0) { playArea.NotifyGameOver(); return; }
        StartRun();
    }

    public void _OnAreaGameResume()
    {
        if (state != STATE_PAUSED) return;
        EnterReady();
    }

    public void _OnAreaGamePause()
    {
        if (state != STATE_READY && state != STATE_RUNNING) return;
        if (state == STATE_RUNNING) runRemaining = Mathf.Max(0f, runEndTime - Time.time);
        if (activePad >= 0 && pads[activePad] != null) pads[activePad].SetLit(false);
        activePad = -1;
        state = STATE_PAUSED;
        UpdateHud();
    }

    public void _OnAreaGameAbort()
    {
        if (state == STATE_PAUSED) AbortRun();
    }

    // Entry point for every pad hit (routed from ReactionStationPad.OnPadHit).
    public void HandlePadHit(ReactionStationPad pad)
    {
        if (pad == null) return;
        if (state == STATE_IDLE || state == STATE_PAUSED)
        {
            if (pad.isStartPad && playArea != null) playArea.RequestStart();
            return;
        }
        if (state != STATE_RUNNING) return;          // READY phase: ignore
        // only the lit pad scores; a dedicated START pad (padIndex -1) never
        // matches activePad, so punching START mid-run does nothing — and an
        // arc pad marked isStartPad still scores normally when it lights up
        if (activePad < 0 || pad.padIndex != activePad) return;
        if (pad.WasScored()) return;                 // same pad scores at most once
        if (pad.punchTarget != null && pad.punchTarget.LastPunchSpeed < minPadPunchSpeed) return;
        float now = Time.time;
        if (now - lastAcceptedHitTime < minGlobalHitInterval) return;

        lastAcceptedHitTime = now;
        pad.MarkScored();
        pad.SetLit(false);
        pad.Burst();
        BeginDummyRecoil(pad);
        activePad = -1;

        float reaction = now - pad.LitAt();
        int points = ScoreForReaction(reaction);
        runScore += points;
        runHits++;
        runReactionSum += reaction;
        if (runFastestReaction < 0f || reaction < runFastestReaction) runFastestReaction = reaction;

        FireEvent(hitTarget, hitEvent);
        UpdateHud();
        nextPadAt = now + runPadDelay;
    }

    private void BeginDummyRecoil(ReactionStationPad pad)
    {
        // Also works on existing station prefabs without rebuilding or Inspector wiring.
        if (dummyRoot == null) dummyRoot = transform.Find("Dummy");
        if (dummyRoot == null || recoilDuration <= 0f) return;
        if (!dummyPoseCached)
        {
            dummyBasePosition = dummyRoot.localPosition;
            dummyBaseRotation = dummyRoot.localRotation;
            dummyPoseCached = true;
        }

        PunchTarget punch = pad.punchTarget;
        Vector3 direction = punch != null ? punch.LastPunchDirection : Vector3.zero;
        // Work in station space, not the model's imported facing direction.
        if (dummyRoot.parent != null) direction = dummyRoot.parent.InverseTransformDirection(direction);
        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.forward;
        direction.Normalize();
        float strength = punch != null ? Mathf.Clamp(punch.LastPunchSpeed / 5f, 0.4f, 1.2f) : 0.6f;
        recoilOffset = direction * (recoilDistance * strength);
        recoilEuler = new Vector3(direction.z, 0f, -direction.x) * (recoilAngle * strength);
        recoilStartedAt = Time.time;
        recoiling = true;
    }

    private void UpdateDummyRecoil(float now)
    {
        if (!recoiling || dummyRoot == null) return;
        float t = (now - recoilStartedAt) / Mathf.Max(recoilDuration, 0.001f);
        if (t >= 1f)
        {
            ResetDummyRecoil();
            return;
        }
        // Fast impact, then a smooth return. Always offset the rest pose so hits cannot accumulate drift.
        float envelope = t < 0.18f ? Mathf.Clamp01(t / 0.18f) : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.18f) / 0.82f);
        dummyRoot.localPosition = dummyBasePosition + recoilOffset * envelope;
        dummyRoot.localRotation = Quaternion.Euler(recoilEuler * envelope) * dummyBaseRotation;
    }

    private void ResetDummyRecoil()
    {
        if (dummyPoseCached && dummyRoot != null)
        {
            dummyRoot.localPosition = dummyBasePosition;
            dummyRoot.localRotation = dummyBaseRotation;
        }
        recoiling = false;
    }

    void OnDisable()
    {
        ResetDummyRecoil();
    }

    private void StartRun()
    {
        runDifficulty = Mathf.Clamp(difficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
        runPadDelay = StationPlayArea.ForDifficulty(nextPadDelays, runDifficulty, 0.25f);
        runReactionScale = Mathf.Max(0.05f, StationPlayArea.ForDifficulty(reactionScales, runDifficulty, 1f));
        runRemaining = runDuration;
        runScore = 0;
        runHits = 0;
        runReactionSum = 0f;
        runFastestReaction = -1f;
        activePad = -1;
        lastAcceptedHitTime = -999f;
        recentHead = 0;
        recentCount = 0;
        EnterReady();
    }

    private void EnterReady()
    {
        state = STATE_READY;
        activePad = -1;
        readyEndTime = Time.time + readyDuration;
        if (pads != null)
            for (int i = 0; i < pads.Length; i++)
                if (pads[i] != null) pads[i].SetLit(false);
        SendCustomEventDelayedSeconds("_BeginRun", readyDuration);
        UpdateHud();
    }

    // delayed by readyDuration from EnterReady; the timestamp guard rejects stale
    // events from an aborted or paused earlier READY phase
    public void _BeginRun()
    {
        if (state != STATE_READY) return;
        if (Time.time < readyEndTime - 0.001f) return;
        state = STATE_RUNNING;
        runEndTime = Time.time + runRemaining;
        nextPadAt = Time.time;
        UpdateHud();
    }

    private bool HandsInGuard()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        return playArea == null || (Utilities.IsValid(player) && playArea.InGuard(player, guardRadius));
    }

    private void ActivateNextPad()
    {
        int idx = PickNextPad();
        if (idx < 0) { EndRun(); return; }
        activePad = idx;
        pads[idx].SetLit(true);
        RecordRecent(idx);
        FireEvent(padActivatedTarget, padActivatedEvent);
        UpdateHud();
    }

    // random, but never the pad that just played, never adjacent to it on the
    // arc, and never one of the last recentPadCount pads used
    private int PickNextPad()
    {
        int n = pads.Length;
        int last = -1;
        if (recentCount > 0)
            last = recentPads[(recentHead - 1 + recentPads.Length) % recentPads.Length];
        for (int attempt = 0; attempt < 64; attempt++)
        {
            int idx = Random.Range(0, n);
            if (IsPadAllowed(idx, last, n)) return idx;
        }
        for (int idx = 0; idx < n; idx++)
            if (IsPadAllowed(idx, last, n)) return idx;
        return -1;
    }

    private bool IsPadAllowed(int idx, int last, int n)
    {
        if (idx == last) return false;
        if (last >= 0)
        {
            if (idx == (last + 1) % n) return false;
            if (idx == (last - 1 + n) % n) return false;
        }
        for (int i = 0; i < recentCount; i++)
            if (recentPads[i] == idx) return false;
        return true;
    }

    private void RecordRecent(int idx)
    {
        recentPads[recentHead] = idx;
        recentHead = (recentHead + 1) % recentPads.Length;
        if (recentCount < recentPads.Length) recentCount++;
    }

    private void EndRun()
    {
        if (state != STATE_RUNNING) return;
        if (activePad >= 0 && pads[activePad] != null) pads[activePad].SetLit(false);
        activePad = -1;
        lastScore = runScore;
        lastHits = runHits;
        lastDuration = runDuration;
        lastAvgReaction = runHits > 0 ? runReactionSum / runHits : 0f;
        lastFastestReaction = runHits > 0 ? runFastestReaction : 0f;
        lastGrade = GradeFor(lastAvgReaction, runHits);
        resultScorePct = runHits > 0 ? Mathf.Clamp(100f * runScore / ((float)runHits * maxPoints), 0f, 100f) : 0f;
        resultGrade = lastGrade;
        resultDifficulty = runDifficulty;
        resultDuration = lastDuration;
        resultPunches = runHits;
        hasResults = true;
        runsCompleted++;
        state = STATE_IDLE;   // instantly back to Idle; START can be re-punched
        if (playArea != null)
        {
            playArea.NotifyGameOver();
            playArea.PlayEndGong();
        }
        ReportToProgress();
        FireEvent(runCompleteTarget, runCompleteEvent);
        UpdateHud();
    }

    private void AbortRun()
    {
        state = STATE_IDLE;
        activePad = -1;
        if (pads != null)
            for (int i = 0; i < pads.Length; i++)
                if (pads[i] != null) pads[i].SetLit(false);
        if (playArea != null) playArea.NotifyGameOver();
        UpdateHud();
    }

    // maxPoints at <= fastReaction, minPoints at >= slowReaction (both scaled by the difficulty), linear in between
    private int ScoreForReaction(float reaction)
    {
        float fast = fastReaction * runReactionScale;
        float slow = slowReaction * runReactionScale;
        if (reaction <= fast) return maxPoints;
        if (reaction >= slow) return minPoints;
        float span = slow - fast;
        if (span <= 0f) return minPoints;
        float t = (reaction - fast) / span;
        return Mathf.RoundToInt(Mathf.Lerp(maxPoints, minPoints, t));
    }

    private string GradeFor(float avgReaction, int hits)
    {
        if (hits <= 0) return "D";
        float k = runReactionScale;
        if (avgReaction < gradeS * k) return "S";
        if (avgReaction < gradeA * k) return "A";
        if (avgReaction < gradeB * k) return "B";
        if (avgReaction < gradeC * k) return "C";
        return "D";
    }

    private void FireEvent(UdonSharpBehaviour target, string eventName)
    {
        if (target != null && !string.IsNullOrEmpty(eventName))
            target.SendCustomEvent(eventName);
    }

    private void UpdateHud()
    {
        if (hud == null) return;
        RefreshTexts();
        string status = playArea != null ? playArea.StatusText() : "";
        if (state == STATE_IDLE)
        {
            // the last run's summary stays up until the next one starts
            if (hasResults)
                hud.text = string.Format(txtResult, lastScore, lastHits) + "\n"
                    + string.Format(txtTimes, lastAvgReaction, lastFastestReaction, lastGrade) + "\n" + status;
            else
                hud.text = status;
        }
        else if (state == STATE_PAUSED)
        {
            hud.text = string.Format(txtLive, runRemaining, runScore, runHits) + "\n" + status;
        }
        else if (state == STATE_READY)
        {
            hud.text = txtReady + "\n" + (playArea != null ? playArea.DifficultyText(runDifficulty) : StationPlayArea.DifficultyName(runDifficulty));
        }
        else
        {
            hud.text = string.Format(txtLive, Mathf.Max(0f, runEndTime - Time.time), runScore, runHits)
                + (activePad < 0 && Time.time >= nextPadAt ? "\n" + txtGuardUp : "");
        }
    }

    // Re-reads the HUD texts from the Localization tables when the language has changed.
    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == textLanguage) return;
        textLanguage = language;
        txtLive = TranslateOr("stations.reaction.live", "TIME {0:0.0}  SCORE {1}  HITS {2}");
        txtResult = TranslateOr("stations.reaction.result", "SCORE {0}  HITS {1}");
        txtTimes = TranslateOr("stations.reaction.times", "AVG {0:0.000}s  BEST {1:0.000}s  GRADE {2}");
        txtReady = TranslateOr("stations.run.ready", "READY");
        txtGuardUp = TranslateOr("stations.guardup", "GUARD UP");
    }

    // The text of `key` in the current language, or the English fallback without the manager or the key.
    private string TranslateOr(string key, string english)
    {
        if (localization == null) return english;
        string text = localization.GetText(key);
        return text == key ? english : text;
    }
}
