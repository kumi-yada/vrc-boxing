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
//   Progress.XpDay                   int    local day the DailyXp counters below belong to
//   Progress.DailyXp.<activity>      int    XP earned from an activity (ACT_*) on XpDay, capped at dailyXpCap
//
// XP and levels: every activity converts its result into XP (see the XP table in the inspector), capped per activity
// per local day so grinding one activity pays no more than a mix. The level is derived from Progress.Xp, never
// stored: XpForLevel(n) = 100 * n^1.5 is the XP from level n to n+1, levels start at 1, and every 10 levels
// earns a title (TitleForLevel). On a level-up the owner gets a popup and sound, and the level is pushed to their
// PlayerLevelTag (a PlayerObject), which syncs it to everyone and plays the burst.
//
// Writes made before OnPlayerRestored are queued (same idea as ExerciseScores) and flushed on restore:
// counters queue as summed deltas, bests as the highest score seen, the active day as the latest day.
// Add ONE active object with this behaviour to the scene root, named PlayerProgress.ObjectName. Every station
// manager (any number of stations) calls ReportStationRun with its result fields when a run finishes, and the
// home gym calls ReportExercise; both find it by name.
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
    public const string KEY_XP_DAY = "Progress.XpDay";
    public const string KEY_DAILY_XP = "Progress.DailyXp.";

    // XP activities: each has its own daily cap. Station activities are ACT_STATION + modeId.
    public const int ACT_EXERCISE = 0;
    public const int ACT_BAG = 1;
    public const int ACT_STATION = 2;
    public const int ACT_COUNT = ACT_STATION + MODE_COUNT;
    public const int ACT_UNCAPPED = -1;

    public const int MAX_LEVEL = 999;
    public const int LEVELS_PER_TITLE = 10;

    [Header("XP table")]
    [Tooltip("XP per rep of a finished rep exercise.")]
    public float xpPerRep = 2f;
    [Tooltip("XP per second of a finished hold exercise.")]
    public float xpPerHoldSecond = 1f;
    [Tooltip("XP for a graded station run, by grade S, A, B, C, D (any other grade counts as D). A 0% run earns nothing.")]
    public int[] xpPerGrade = { 60, 45, 30, 20, 10 };
    [Tooltip("Punch bag shadow boxing: one XP per this many bag hits.")]
    public int bagPunchesPerXp = 3;
    [Tooltip("Bag hits are banked and paid out this long after the last one (or once a full batch is in), so the bag doesn't write PlayerData on every punch.")]
    public float bagFlushDelay = 3f;
    public int bagFlushBatch = 30;

    [Header("Daily cap")]
    [Tooltip("Most XP one activity (exercises, the bags, each station mode) pays per local calendar day.")]
    public int dailyXpCap = 400;

    [Header("Level-up feedback (owner only; the burst is on the PlayerLevelTag)")]
    public Notification notification;
    public AudioClip levelUpClip;

    private const long TICKS_PER_DAY = 864000000000L;

    private bool restored;
    private DataDictionary pendingAdds = new DataDictionary();       // key -> int delta
    private DataDictionary pendingBestScore = new DataDictionary();  // modeId -> float
    private DataDictionary pendingBestGrade = new DataDictionary();  // modeId -> string
    private int pendingDay = -1;
    private DataDictionary pendingXp = new DataDictionary();         // activity -> raw (uncapped) int XP

    private int bagPunches;          // bag hits not yet paid out
    private int bagFlushToken;       // invalidates older delayed flushes
    private PlayerLevelTag levelTag;
    private int tagRetries;

    // ---- reporting ----

    public void ReportStationRun(int modeId, float scorePct, string grade, float duration, int punches)
    {
        AddInt(KEY_STATION_RUNS, 1);
        if (punches > 0) AddInt(KEY_PUNCHES, punches);
        SetBestScore(modeId, scorePct, grade);
        TouchDay();
        if (modeId >= 0 && modeId < MODE_COUNT) GrantXp(ACT_STATION + modeId, StationRunXp(scorePct, grade));
    }

    public void ReportExercise(int reps, float holdSeconds)
    {
        if (reps > 0) AddInt(KEY_REPS, reps);
        int seconds = Mathf.FloorToInt(holdSeconds);
        if (seconds > 0) AddInt(KEY_HOLD_SECONDS, seconds);
        TouchDay();
        float xp = Mathf.Max(0, reps) * xpPerRep + Mathf.Max(0, seconds) * xpPerHoldSecond;
        GrantXp(ACT_EXERCISE, Mathf.FloorToInt(xp));
    }

    // One hit on a punch bag (shadow boxing). Banked and paid out in batches; see bagFlushDelay.
    public void ReportBagPunch()
    {
        bagPunches++;
        if (bagPunches >= bagFlushBatch)
        {
            _FlushBagPunches();
            return;
        }
        bagFlushToken++;
        SendCustomEventDelayedSeconds(nameof(_BagFlushTimer), bagFlushDelay);
    }

    public void _BagFlushTimer()
    {
        // only the timer armed by the latest hit flushes
        if (--bagFlushToken > 0) return;
        bagFlushToken = 0;
        _FlushBagPunches();
    }

    public void _FlushBagPunches()
    {
        int per = Mathf.Max(1, bagPunchesPerXp);
        int paid = bagPunches / per * per;
        if (paid <= 0) return;
        // the remainder carries over to the next batch
        bagPunches -= paid;
        AddInt(KEY_PUNCHES, paid);
        TouchDay();
        GrantXp(ACT_BAG, paid / per);
    }

    // Uncapped XP (bonuses, events).
    public void AddXp(int xp)
    {
        GrantXp(ACT_UNCAPPED, xp);
    }

    public int StationRunXp(float scorePct, string grade)
    {
        if (scorePct <= 0f || xpPerGrade == null || xpPerGrade.Length == 0) return 0;
        int index = 4;
        if (grade == "S") index = 0;
        else if (grade == "A") index = 1;
        else if (grade == "B") index = 2;
        else if (grade == "C") index = 3;
        if (index >= xpPerGrade.Length) index = xpPerGrade.Length - 1;
        return Mathf.Max(0, xpPerGrade[index]);
    }

    // ---- levels ----

    // XP needed to go from level n to n + 1.
    public static int XpForLevel(int n)
    {
        if (n < 1) n = 1;
        return Mathf.FloorToInt(100f * Mathf.Pow(n, 1.5f));
    }

    // Total XP at which level n starts (level 1 starts at 0).
    public static int TotalXpForLevel(int n)
    {
        int total = 0;
        for (int k = 1; k < n && k < MAX_LEVEL; k++) total += XpForLevel(k);
        return total;
    }

    public static int LevelForXp(int xp)
    {
        int level = 1;
        int next = XpForLevel(1);
        while (level < MAX_LEVEL && xp >= next)
        {
            xp -= next;
            level++;
            next = XpForLevel(level);
        }
        return level;
    }

    // A new title every LEVELS_PER_TITLE levels: 1-9 Rookie, 10-19 Contender, 20-29 Champion, ...; the last one stays.
    public static string TitleForLevel(int level)
    {
        // a switch, not a static array: statics are per-behaviour in Udon, and other behaviours call this
        switch (level / LEVELS_PER_TITLE)
        {
            case 0: return "Rookie";
            case 1: return "Contender";
            case 2: return "Champion";
            case 3: return "Undisputed";
            case 4: return "Legend";
            default: return "Hall of Famer";
        }
    }

    public int GetLevel() { return LevelForXp(GetXp()); }

    // XP earned so far towards the next level, and the XP that level needs.
    public int GetXpIntoLevel() { int level = GetLevel(); return GetXp() - TotalXpForLevel(level); }
    public int GetXpToNextLevel() { return XpForLevel(GetLevel()); }

    public int GetDailyXp(int activity)
    {
        if (GetInt(KEY_XP_DAY) != Today()) return 0;
        return GetInt(KEY_DAILY_XP + activity);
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

    // ---- XP ----

    // Adds XP for an activity, trimmed to what is left of its daily cap. Queued raw until restore.
    private void GrantXp(int activity, int xp)
    {
        if (xp <= 0) return;
        if (!restored)
        {
            int queued = pendingXp.TryGetValue(activity, out DataToken t) ? t.Int : 0;
            pendingXp[activity] = queued + xp;
            return;
        }

        if (activity >= 0)
        {
            int today = Today();
            if (GetInt(KEY_XP_DAY) != today)
            {
                for (int i = 0; i < ACT_COUNT; i++) PlayerData.SetInt(KEY_DAILY_XP + i, 0);
                PlayerData.SetInt(KEY_XP_DAY, today);
            }
            int earned = GetInt(KEY_DAILY_XP + activity);
            xp = Mathf.Min(xp, Mathf.Max(0, dailyXpCap - earned));
            if (xp <= 0) return;
            PlayerData.SetInt(KEY_DAILY_XP + activity, earned + xp);
        }

        int before = GetXp();
        int levelBefore = LevelForXp(before);
        PlayerData.SetInt(KEY_XP, before + xp);
        int levelAfter = LevelForXp(before + xp);
        if (levelAfter > levelBefore) OnLevelUp(levelAfter, levelBefore);
    }

    private void OnLevelUp(int level, int previous)
    {
        if (notification != null)
        {
            string title = TitleForLevel(level);
            string message = "LEVEL UP!  LV " + level;
            // crossing into a new title band
            if (title != TitleForLevel(previous)) message += "\nNew title: " + title.ToUpper();
            else message += "  " + title.ToUpper();
            notification.Notify(message, levelUpClip);
        }
        PublishLevel();
    }

    // Pushes the current level to the local player's PlayerLevelTag, which syncs it to everyone.
    public void PublishLevel()
    {
        if (!restored) return;
        if (levelTag == null) levelTag = FindLevelTag();
        if (levelTag == null)
        {
            // the PlayerObjects may not be spawned yet; give them a little while
            if (tagRetries++ < 10) SendCustomEventDelayedSeconds(nameof(PublishLevel), 2f);
            return;
        }
        levelTag.SetLevel(GetLevel());
    }

    private PlayerLevelTag FindLevelTag()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(local);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            PlayerLevelTag found = objects[i].GetComponentInChildren<PlayerLevelTag>();
            if (Utilities.IsValid(found)) return found;
        }
        return null;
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

        DataList activities = pendingXp.GetKeys();
        for (int i = 0; i < activities.Count; i++)
        {
            int activity = activities[i].Int;
            GrantXp(activity, pendingXp[activity].Int);
        }
        pendingXp.Clear();

        PublishLevel();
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
