using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The local player's progression store: the one owner of every "Progress.*" PlayerData key.
//
// Key layout (Progress.Version = 1):
//   Progress.Version                 int    layout version, written on first restore (bump + migrate in Migrate)
//   Progress.Xp                      int    total XP
//   Progress.Reps / .HoldSeconds / .Punches / .StationRuns   int   lifetime totals
//   Progress.BestScore.<modeId>      float  best score % for a station mode
//   Progress.BestGrade.<modeId>      string grade of that best run
//   Progress.LastDay                 int    last active local calendar day (days since 0001-01-01)
//   Progress.Streak                  int    consecutive active days, ending at LastDay
//
// Writes made before OnPlayerRestored are queued (same idea as ExerciseScores) and flushed on restore:
// counters queue as summed deltas, bests as the highest score seen, the active day as the latest day.
// Station managers send runCompleteEvent here (wired in TrainingStationBuilder); the home gym calls
// ReportExercise. Keep this object always active, it is found by name (PlayerProgress.ObjectName).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class PlayerProgress : UdonSharpBehaviour
{
    public const string ObjectName = "PlayerProgress";
    public const int VERSION = 1;

    public const int MODE_REACTION = 0;
    public const int MODE_COMBO = 1;
    public const int MODE_SLIP_GATE = 2;
    public const int MODE_COUNT = 3;

    public const string KEY_VERSION = "Progress.Version";
    public const string KEY_XP = "Progress.Xp";
    public const string KEY_REPS = "Progress.Reps";
    public const string KEY_HOLD_SECONDS = "Progress.HoldSeconds";
    public const string KEY_PUNCHES = "Progress.Punches";
    public const string KEY_STATION_RUNS = "Progress.StationRuns";
    public const string KEY_BEST_SCORE = "Progress.BestScore.";
    public const string KEY_BEST_GRADE = "Progress.BestGrade.";
    public const string KEY_LAST_DAY = "Progress.LastDay";
    public const string KEY_STREAK = "Progress.Streak";

    private const long TICKS_PER_DAY = 864000000000L;

    [Header("Station managers (read on their run-complete events)")]
    public ReactionStationManager reactionStation;
    public ComboStationManager comboStation;
    public SlipGateManager slipGateStation;

    private bool restored;
    private DataDictionary pendingAdds = new DataDictionary();       // key -> int delta
    private DataDictionary pendingBestScore = new DataDictionary();  // modeId -> float
    private DataDictionary pendingBestGrade = new DataDictionary();  // modeId -> string
    private int pendingDay = -1;

    // ---- station events (SendCustomEvent, no arguments) ----

    public void OnReactionRunComplete()
    {
        if (reactionStation != null)
            ReportStationRun(reactionStation.resultModeId, reactionStation.resultScorePct, reactionStation.resultGrade,
                reactionStation.resultDuration, reactionStation.resultPunches);
    }

    public void OnComboRunComplete()
    {
        if (comboStation != null)
            ReportStationRun(comboStation.resultModeId, comboStation.resultScorePct, comboStation.resultGrade,
                comboStation.resultDuration, comboStation.resultPunches);
    }

    public void OnSlipGateRunComplete()
    {
        if (slipGateStation != null)
            ReportStationRun(slipGateStation.resultModeId, slipGateStation.resultScorePct, slipGateStation.resultGrade,
                slipGateStation.resultDuration, slipGateStation.resultPunches);
    }

    // ---- reporting ----

    public void ReportStationRun(int modeId, float scorePct, string grade, float duration, int punches)
    {
        AddInt(KEY_STATION_RUNS, 1);
        if (punches > 0) AddInt(KEY_PUNCHES, punches);
        SetBestScore(modeId, scorePct, grade);
        TouchDay();
    }

    public void ReportExercise(int reps, float holdSeconds)
    {
        if (reps > 0) AddInt(KEY_REPS, reps);
        int seconds = Mathf.FloorToInt(holdSeconds);
        if (seconds > 0) AddInt(KEY_HOLD_SECONDS, seconds);
        TouchDay();
    }

    public void AddXp(int xp)
    {
        if (xp > 0) AddInt(KEY_XP, xp);
    }

    // ---- reads (0 / "" when never set) ----

    public int GetXp() { return GetInt(KEY_XP); }
    public int GetTotalReps() { return GetInt(KEY_REPS); }
    public int GetTotalHoldSeconds() { return GetInt(KEY_HOLD_SECONDS); }
    public int GetTotalPunches() { return GetInt(KEY_PUNCHES); }
    public int GetTotalStationRuns() { return GetInt(KEY_STATION_RUNS); }
    public int GetStreak() { return GetInt(KEY_STREAK); }
    public int GetLastDay() { return GetInt(KEY_LAST_DAY); }

    public float GetBestScore(int modeId)
    {
        if (PlayerData.TryGetFloat(Networking.LocalPlayer, KEY_BEST_SCORE + modeId, out float score)) return score;
        return 0f;
    }

    public string GetBestGrade(int modeId)
    {
        if (PlayerData.TryGetString(Networking.LocalPlayer, KEY_BEST_GRADE + modeId, out string grade)) return grade;
        return "";
    }

    // ---- queued writers ----

    private int GetInt(string key)
    {
        if (PlayerData.TryGetInt(Networking.LocalPlayer, key, out int value)) return value;
        return 0;
    }

    private void AddInt(string key, int delta)
    {
        if (!restored)
        {
            int queued = pendingAdds.TryGetValue(key, out DataToken t) ? t.Int : 0;
            pendingAdds[key] = queued + delta;
            return;
        }
        PlayerData.SetInt(key, GetInt(key) + delta);
    }

    private void SetBestScore(int modeId, float score, string grade)
    {
        if (!restored)
        {
            if (!pendingBestScore.TryGetValue(modeId, out DataToken t) || score > t.Float)
            {
                pendingBestScore[modeId] = score;
                pendingBestGrade[modeId] = grade;
            }
            return;
        }
        // a first run always records, even a 0% one, so the mode shows a grade
        bool first = !PlayerData.TryGetFloat(Networking.LocalPlayer, KEY_BEST_SCORE + modeId, out float previous);
        if (!first && score <= previous) return;
        PlayerData.SetFloat(KEY_BEST_SCORE + modeId, score);
        PlayerData.SetString(KEY_BEST_GRADE + modeId, grade);
    }

    private static int Today()
    {
        return (int)(DateTime.Now.Ticks / TICKS_PER_DAY);
    }

    private void TouchDay()
    {
        int day = Today();
        if (!restored)
        {
            if (day > pendingDay) pendingDay = day;
            return;
        }
        int last = GetInt(KEY_LAST_DAY);
        if (last == day && GetInt(KEY_STREAK) > 0) return;
        int streak = GetInt(KEY_STREAK);
        PlayerData.SetInt(KEY_STREAK, (last > 0 && day == last + 1) ? streak + 1 : 1);
        PlayerData.SetInt(KEY_LAST_DAY, day);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        restored = true;
        Migrate();

        DataList keys = pendingAdds.GetKeys();
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i].String;
            AddInt(key, pendingAdds[key].Int);
        }
        pendingAdds.Clear();

        DataList modes = pendingBestScore.GetKeys();
        for (int i = 0; i < modes.Count; i++)
        {
            int modeId = modes[i].Int;
            SetBestScore(modeId, pendingBestScore[modeId].Float, pendingBestGrade[modeId].String);
        }
        pendingBestScore.Clear();
        pendingBestGrade.Clear();

        if (pendingDay >= 0)
        {
            pendingDay = -1;
            TouchDay();
        }
    }

    // Bring older layouts up to VERSION; add a step per bump.
    private void Migrate()
    {
        int version = GetInt(KEY_VERSION);
        if (version >= VERSION) return;
        // version 0 = fresh player, nothing to convert
        PlayerData.SetInt(KEY_VERSION, VERSION);
    }
}
