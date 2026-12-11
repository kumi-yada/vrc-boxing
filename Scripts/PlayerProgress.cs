using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The local player's progression store: the one owner of every "Progress.*" PlayerData key.
//
// Key layout (Progress.Version = 2):
//   Progress.Version                 int    layout version, written on first restore (bump + migrate in Migrate)
//   Progress.Xp                      int    total XP
//   Progress.Reps / .HoldSeconds / .Punches / .StationRuns   int   lifetime totals
//   Progress.BestScore.<modeId>.<difficulty>   float  best score % for a station mode at a difficulty
//   Progress.BestGrade.<modeId>.<difficulty>   string grade of that best run
//                                    (difficulty = StationPlayArea.DIFFICULTY_*)
//   Progress.LastDay                 int    last active local calendar day (days since 0001-01-01)
//   Progress.XpDay                   int    local day the DailyXp counters below belong to
//   Progress.DailyXp.<activity>      int    XP earned from an activity (ACT_*) on XpDay, capped at GetDailyXpCap
//
// Version 1 kept one best per mode (Progress.BestScore.<modeId> / Progress.BestGrade.<modeId>, no difficulty). Those
// runs were played at what is now MEDIUM, so Migrate copies them to the MEDIUM keys; the old keys are left in place
// (PlayerData has no delete) and no longer read or written.
//
// XP and levels: every activity converts its result into XP (see the XP table in the inspector), capped per activity
// per local day so grinding one activity pays no more than a mix. The level is derived from Progress.Xp, never
// stored: XpForLevel(n) = min(5000, 100 * n^1.3) is the XP from level n to n+1, levels start at 1, and every 10 levels
// earns a title (TitleForLevel). On a level-up the local player gets a popup with a sound and a burst at their
// feet. All of it is local; other players can read Progress.Xp from PlayerData (e.g. for a leaderboard).
//
// Daily quests (DailyQuests, a child of this object, owner of the "Quests.*" keys) get every report forwarded, so
// they move with the same counters. Popups from both go through Announce, which queues a message while another
// one is still showing instead of replacing it.
//
// Writes made before OnPlayerRestored are queued (same idea as ExerciseScores) and flushed on restore:
// counters queue as summed deltas, bests as the highest score seen, the active day as the latest day.
// Add ONE active object with this behaviour to the scene root, named PlayerProgress.ObjectName. Every station
// manager (any number of stations) calls ReportStationRun with its result fields and difficulty when a run finishes, and the
// home gym calls ReportExerciseSet; both find it by name.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class PlayerProgress : UdonSharpBehaviour
{
    public const string ObjectName = "PlayerProgress";
    public const int VERSION = 2;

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
    public const string KEY_XP_DAY = "Progress.XpDay";
    public const string KEY_DAILY_XP = "Progress.DailyXp.";

    // XP activities: each has its own daily cap. Station activities are ACT_STATION + modeId.
    public const int ACT_EXERCISE = 0;
    public const int ACT_BAG = 1;
    public const int ACT_STATION = 2;
    public const int ACT_COUNT = ACT_STATION + MODE_COUNT;
    public const int ACT_UNCAPPED = -1;

    public const int MAX_LEVEL = 999;
    public const int MAX_XP_PER_LEVEL = 5000;   // the curve is flat from level 21
    public const int LEVELS_PER_TITLE = 10;

    [Header("XP table")]
    [Tooltip("XP per rep of a finished rep exercise.")]
    public float xpPerRep = 2f;
    [Tooltip("XP per second of a finished hold exercise.")]
    public float xpPerHoldSecond = 1f;
    [Tooltip("XP for a graded station run, by grade S, A, B, C, D (any other grade counts as D). A 0% run earns nothing.")]
    public int[] xpPerGrade = { 60, 45, 30, 20, 10 };
    [Tooltip("Station run XP multiplier by difficulty: easy, medium, hard (StationPlayArea.DIFFICULTY_*). Applied before the daily cap.")]
    public float[] xpPerDifficulty = { 1f, 1.5f, 2f };
    [Tooltip("Punch bag shadow boxing: one XP per this many bag hits.")]
    public int bagPunchesPerXp = 2;
    [Tooltip("Bag hits are banked and paid out this long after the last one (or once a full batch is in), so the bag doesn't write PlayerData on every punch.")]
    public float bagFlushDelay = 3f;
    public int bagFlushBatch = 30;

    [Header("Daily cap")]
    [Tooltip("Most XP the exercises pay per local calendar day.")]
    public int dailyXpCap = 300;
    [Tooltip("Most XP the punch bags pay per local calendar day.")]
    public int bagDailyXpCap = 100;
    [Tooltip("Most XP each station mode pays per local calendar day.")]
    public int stationDailyXpCap = 200;

    [Header("Level-up feedback (local)")]
    public Notification notification;
    public AudioClip levelUpClip;
    [Tooltip("World-space burst, not playing on awake; moved to the player and played on a level-up.")]
    public ParticleSystem levelUpBurst;
    [Tooltip("Seconds a popup stays up before the next queued one replaces it (Notification fade in + display + fade out).")]
    public float announceSeconds = 3.6f;

    [Header("Daily quests")]
    [Tooltip("Gets every report forwarded. Optional.")]
    public DailyQuests quests;

    private const long TICKS_PER_DAY = 864000000000L;

    private bool restored;
    private DataDictionary pendingAdds = new DataDictionary();       // key -> int delta
    private DataDictionary pendingBests = new DataDictionary();      // "<modeId>.<difficulty>" -> [modeId, difficulty, score, grade]
    private int pendingDay = -1;
    private DataDictionary pendingXp = new DataDictionary();         // activity -> raw (uncapped) int XP

    private int bagPunches;          // bag hits not yet paid out
    private int bagFlushToken;       // invalidates older delayed flushes

    private const int ANNOUNCE_QUEUE = 6;
    private string[] announceMessages = new string[ANNOUNCE_QUEUE];
    private AudioClip[] announceClips = new AudioClip[ANNOUNCE_QUEUE];
    private int announceCount;
    private float announceBusyUntil;

    // Scene object, looked up by name on first use; without it the level-up popup stays in English.
    private LocalizationManager localization;

    // ---- reporting ----

    // Attacks dodged in a finished Slip Gate run (call before ReportStationRun); only feeds the dodge quests.
    public void ReportDodges(int modeId, int dodges)
    {
        if (quests != null) quests.OnDodges(modeId, dodges);
    }

    // difficulty: the StationPlayArea.DIFFICULTY_* the run was played at, scales its XP
    public void ReportStationRun(int modeId, int difficulty, float scorePct, string grade, float duration, int punches)
    {
        AddInt(KEY_STATION_RUNS, 1);
        if (punches > 0) AddInt(KEY_PUNCHES, punches);
        SetBestScore(modeId, difficulty, scorePct, grade);
        TouchDay();
        if (modeId >= 0 && modeId < MODE_COUNT) GrantXp(ACT_STATION + modeId, StationRunXp(difficulty, scorePct, grade));
        if (quests != null) quests.OnStationRun(modeId, scorePct, grade, punches);
    }

    // A finished exercise set of unknown exercise (counts for XP and the "any exercise" quests only).
    public void ReportExercise(int reps, float holdSeconds)
    {
        ReportExerciseSet(-1, reps, holdSeconds);
    }

    // A finished exercise set: exercise is an ExcerciseTracker.EXERCISE_* id, reps for a rep exercise, holdSeconds
    // for a hold.
    public void ReportExerciseSet(int exercise, int reps, float holdSeconds)
    {
        if (reps > 0) AddInt(KEY_REPS, reps);
        int seconds = Mathf.FloorToInt(holdSeconds);
        if (seconds > 0) AddInt(KEY_HOLD_SECONDS, seconds);
        TouchDay();
        float xp = Mathf.Max(0, reps) * xpPerRep + Mathf.Max(0, seconds) * xpPerHoldSecond;
        GrantXp(ACT_EXERCISE, Mathf.FloorToInt(xp));
        if (quests != null) quests.OnExercise(exercise, Mathf.Max(0, reps), Mathf.Max(0, seconds));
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
        if (quests != null) quests.OnPunches(paid);
    }

    // Uncapped XP (bonuses, events).
    public void AddXp(int xp)
    {
        GrantXp(ACT_UNCAPPED, xp);
    }

    public int StationRunXp(int difficulty, float scorePct, string grade)
    {
        if (scorePct <= 0f || xpPerGrade == null || xpPerGrade.Length == 0) return 0;
        float multiplier = 1f;
        if (xpPerDifficulty != null && xpPerDifficulty.Length > 0)
            multiplier = xpPerDifficulty[Mathf.Clamp(difficulty, 0, xpPerDifficulty.Length - 1)];
        int index = 4;
        if (grade == "S") index = 0;
        else if (grade == "A") index = 1;
        else if (grade == "B") index = 2;
        else if (grade == "C") index = 3;
        if (index >= xpPerGrade.Length) index = xpPerGrade.Length - 1;
        return Mathf.Max(0, Mathf.RoundToInt(xpPerGrade[index] * multiplier));
    }

    // ---- levels ----

    // XP needed to go from level n to n + 1.
    public static int XpForLevel(int n)
    {
        if (n < 1) n = 1;
        return Mathf.Min(MAX_XP_PER_LEVEL, Mathf.FloorToInt(100f * Mathf.Pow(n, 1.3f)));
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

    // The Localization key of TitleForLevel(level), e.g. "progress.title.rookie".
    public static string TitleKeyForLevel(int level)
    {
        switch (level / LEVELS_PER_TITLE)
        {
            case 0: return "progress.title.rookie";
            case 1: return "progress.title.contender";
            case 2: return "progress.title.champion";
            case 3: return "progress.title.undisputed";
            case 4: return "progress.title.legend";
            default: return "progress.title.halloffamer";
        }
    }

    public int GetLevel() { return LevelForXp(GetXp()); }

    // XP earned so far towards the next level, and the XP that level needs.
    public int GetXpIntoLevel() { int level = GetLevel(); return GetXp() - TotalXpForLevel(level); }
    public int GetXpToNextLevel() { return XpForLevel(GetLevel()); }

    // Most XP an activity pays per day: stationDailyXpCap for station modes, bagDailyXpCap for the bags,
    // dailyXpCap for the exercises.
    public int GetDailyXpCap(int activity)
    {
        if (activity >= ACT_STATION) return stationDailyXpCap;
        if (activity == ACT_BAG) return bagDailyXpCap;
        return dailyXpCap;
    }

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
    public int GetLastDay() { return GetInt(KEY_LAST_DAY); }

    // Best run of a station mode at a difficulty (StationPlayArea.DIFFICULTY_*); bests at other difficulties don't count.
    public float GetBestScore(int modeId, int difficulty)
    {
        if (PlayerData.TryGetFloat(Networking.LocalPlayer, BestScoreKey(modeId, difficulty), out float score)) return score;
        return 0f;
    }

    public string GetBestGrade(int modeId, int difficulty)
    {
        if (PlayerData.TryGetString(Networking.LocalPlayer, BestGradeKey(modeId, difficulty), out string grade)) return grade;
        return "";
    }

    public static string BestScoreKey(int modeId, int difficulty)
    {
        return KEY_BEST_SCORE + modeId + "." + ClampDifficulty(difficulty);
    }

    public static string BestGradeKey(int modeId, int difficulty)
    {
        return KEY_BEST_GRADE + modeId + "." + ClampDifficulty(difficulty);
    }

    private static int ClampDifficulty(int difficulty)
    {
        return Mathf.Clamp(difficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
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
            xp = Mathf.Min(xp, Mathf.Max(0, GetDailyXpCap(activity) - earned));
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
        FindLocalization();
        string title = TranslateOr(TitleKeyForLevel(level), TitleForLevel(level)).ToUpper();
        string message = TranslateOr("progress.levelup", "LEVEL UP!  LV {0}").Replace("{0}", level.ToString());
        // crossing into a new title band
        if (TitleKeyForLevel(level) != TitleKeyForLevel(previous)) message += "\n" + TranslateOr("progress.newtitle", "New title: {0}").Replace("{0}", title);
        else message += "  " + title;
        Announce(message, levelUpClip);
        if (levelUpBurst != null && Utilities.IsValid(Networking.LocalPlayer))
        {
            levelUpBurst.transform.position = Networking.LocalPlayer.GetPosition();
            levelUpBurst.Play();
        }
    }

    // The text of `key` in the current language, or the English fallback without the manager or for missing keys.
    private string TranslateOr(string key, string fallback)
    {
        if (localization == null) return fallback;
        string text = localization.GetText(key);
        return text == key ? fallback : text;
    }

    private void FindLocalization()
    {
        if (localization != null) return;
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
    }

    // ---- popups ----

    // Shows a popup on the progress notification, or queues it while another one is still up.
    public void Announce(string message, AudioClip clip)
    {
        if (notification == null || string.IsNullOrEmpty(message)) return;
        if (Time.time >= announceBusyUntil && announceCount == 0)
        {
            ShowAnnouncement(message, clip);
            return;
        }
        if (announceCount >= ANNOUNCE_QUEUE) return;   // a burst this long is not worth showing in full
        announceMessages[announceCount] = message;
        announceClips[announceCount] = clip;
        announceCount++;
        if (announceCount == 1) SendCustomEventDelayedSeconds(nameof(_NextAnnouncement), Mathf.Max(0.1f, announceBusyUntil - Time.time));
    }

    public void _NextAnnouncement()
    {
        if (announceCount == 0) return;
        float wait = announceBusyUntil - Time.time;
        if (wait > 0.05f)
        {
            SendCustomEventDelayedSeconds(nameof(_NextAnnouncement), wait);
            return;
        }
        string message = announceMessages[0];
        AudioClip clip = announceClips[0];
        for (int i = 1; i < announceCount; i++)
        {
            announceMessages[i - 1] = announceMessages[i];
            announceClips[i - 1] = announceClips[i];
        }
        announceCount--;
        announceMessages[announceCount] = null;
        announceClips[announceCount] = null;
        ShowAnnouncement(message, clip);
        if (announceCount > 0) SendCustomEventDelayedSeconds(nameof(_NextAnnouncement), announceSeconds);
    }

    private void ShowAnnouncement(string message, AudioClip clip)
    {
        announceBusyUntil = Time.time + announceSeconds;
        notification.Notify(message, clip);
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

    private void SetBestScore(int modeId, int difficulty, float score, string grade)
    {
        difficulty = ClampDifficulty(difficulty);
        if (!restored)
        {
            string slot = modeId + "." + difficulty;
            if (!pendingBests.TryGetValue(slot, out DataToken t) || score > t.DataList[2].Float)
            {
                DataList best = new DataList();
                best.Add(modeId);
                best.Add(difficulty);
                best.Add(score);
                best.Add(grade);
                pendingBests[slot] = best;
            }
            return;
        }
        // a first run always records, even a 0% one, so the mode shows a grade
        string scoreKey = BestScoreKey(modeId, difficulty);
        bool first = !PlayerData.TryGetFloat(Networking.LocalPlayer, scoreKey, out float previous);
        if (!first && score <= previous) return;
        PlayerData.SetFloat(scoreKey, score);
        PlayerData.SetString(BestGradeKey(modeId, difficulty), grade);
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
        if (last == day) return;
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

        DataList bests = pendingBests.GetValues();
        for (int i = 0; i < bests.Count; i++)
        {
            DataList best = bests[i].DataList;
            SetBestScore(best[0].Int, best[1].Int, best[2].Float, best[3].String);
        }
        pendingBests.Clear();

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
    }

    // Bring older layouts up to VERSION; add a step per bump.
    private void Migrate()
    {
        int version = GetInt(KEY_VERSION);
        if (version >= VERSION) return;
        // version 0 = fresh player; each step is a no-op when its old keys are missing
        if (version < 2) MigrateBestsToDifficulty();
        PlayerData.SetInt(KEY_VERSION, VERSION);
    }

    // 1 -> 2: the per-mode bests become the MEDIUM bests (the old runs used today's medium tuning). Runs before
    // OnPlayerRestored are still queued, so a MEDIUM key here can only come from an earlier partial migration; the
    // higher score wins.
    private void MigrateBestsToDifficulty()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        for (int modeId = 0; modeId < MODE_COUNT; modeId++)
        {
            if (!PlayerData.TryGetFloat(local, KEY_BEST_SCORE + modeId, out float score)) continue;
            string grade;
            if (!PlayerData.TryGetString(local, KEY_BEST_GRADE + modeId, out grade)) grade = "";
            string scoreKey = BestScoreKey(modeId, StationPlayArea.DIFFICULTY_MEDIUM);
            if (PlayerData.TryGetFloat(local, scoreKey, out float existing) && existing >= score) continue;
            PlayerData.SetFloat(scoreKey, score);
            PlayerData.SetString(BestGradeKey(modeId, StationPlayArea.DIFFICULTY_MEDIUM), grade);
        }
    }
}
