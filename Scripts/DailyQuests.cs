using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Daily quests: three quests a day, the same for every player, plus a quest day streak.
//
// The day is the UTC calendar day of the network (server) clock, Networking.GetNetworkDateTime(), so changing the
// device clock neither skips to tomorrow's quests nor saves a streak. Each day picks one quest from each pool
// (workout, station, other) by hashing the day key alone; every client runs the same code on the same day key and
// gets the same three quests. A pick that matches the previous day's is moved on to the next quest in its pool.
//
// Progress comes from PlayerProgress, which forwards every report (exercise sets, station runs, paid-out bag
// punches) here, so quests move with the same counters as XP. Rep, run and punch quests sum over the day; a hold
// quest ("30 s plank") needs one hold that long, so it keeps the longest hold of the day.
//
// Quests adapt to the player's level: at the first load of a day the level is snapshotted (Quests.Level) and the
// goals, the grade needed and the XP reward are scaled from it, so they stay fixed for the rest of the day even if
// the player levels up meanwhile. Pool goals are the level 1 values; see ScaleFor, GoalFor, ParamFor and RewardFor.
//
// Completing a quest pays its reward (questXp scaled by level, uncapped). Completing all three advances the quest streak and pays
// streakBonusXp per streak day (up to streakBonusMaxDays). A missed day ends the streak: the next day with all
// quests done starts again at 1.
//
// Key layout (all local player's PlayerData, owned by this behaviour):
//   Quests.Day             int   day key (UTC days since 0001-01-01) the slots below belong to
//   Quests.Level           int   player level the day's goals were scaled for
//   Quests.Id.<slot>       int   quest id in that slot (progress is dropped if the pool changed under it)
//   Quests.Progress.<slot> int   progress toward the quest goal, clamped to the goal
//   Quests.Done.<slot>     bool  completed and paid
//   Quests.Streak          int   consecutive days with all quests done, ending at StreakDay
//   Quests.StreakDay       int   last day key the streak was advanced
//
// Reports made before OnPlayerRestored are kept in memory and merged into the saved progress on restore;
// completion is only judged after that, so nothing is paid twice.
//
// Lives on a child of the PlayerProgress object, wired into PlayerProgress.quests; the quest
// board and the hand menu read it.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class DailyQuests : UdonSharpBehaviour
{
    public const int SLOT_COUNT = 3;

    public const int CAT_WORKOUT = 0;
    public const int CAT_STATION = 1;
    public const int CAT_OTHER = 2;

    public const int Q_REPS = 0;        // target exercise (-1 = any), goal reps, summed
    public const int Q_HOLD_BEST = 1;   // target exercise, goal seconds, longest single hold
    public const int Q_HOLD_TOTAL = 2;  // target exercise (-1 = any), goal seconds, summed
    public const int Q_GRADE = 3;       // target mode (-1 = any), param = worst grade rank that counts, goal 1
    public const int Q_RUNS = 4;        // target mode (-1 = any), goal runs, summed
    public const int Q_PUNCHES = 5;     // goal punches (bags + stations), summed

    public const int ANY = -1;

    // grade ranks, best first
    public const int GRADE_S = 0;
    public const int GRADE_A = 1;
    public const int GRADE_B = 2;
    public const int GRADE_C = 3;
    public const int GRADE_D = 4;

    public const string KEY_DAY = "Quests.Day";
    public const string KEY_LEVEL = "Quests.Level";
    public const string KEY_ID = "Quests.Id.";
    public const string KEY_PROGRESS = "Quests.Progress.";
    public const string KEY_DONE = "Quests.Done.";
    public const string KEY_STREAK = "Quests.Streak";
    public const string KEY_STREAK_DAY = "Quests.StreakDay";

    [Tooltip("The scene's PlayerProgress: pays the XP and shows the popups.")]
    public PlayerProgress progress;

    [Header("Rewards")]
    [Tooltip("XP for each completed quest (not counted against the daily activity caps).")]
    public int questXp = 50;
    [Tooltip("Bonus XP per streak day when all of a day's quests are done.")]
    public int streakBonusXp = 20;
    [Tooltip("The streak bonus stops growing after this many days.")]
    public int streakBonusMaxDays = 7;

    [Header("Level scaling")]
    [Tooltip("Goal and XP reward grow by this fraction of the base per level above 1 (0.08 = +8% per level).")]
    public float scalePerLevel = 0.08f;
    [Tooltip("Goals and rewards stop growing at this multiple of the base.")]
    public float maxScale = 3f;
    [Tooltip("Grade quests ask for one grade better every this many levels (S is the limit).")]
    public int levelsPerGradeStep = 15;

    [Header("Feedback (local)")]
    public AudioClip questCompleteClip;
    [Tooltip("Seconds between checks for the UTC day rolling over while the world is open.")]
    public float dayCheckSeconds = 15f;

    private const long TICKS_PER_DAY = 864000000000L;
    // The pick hash uses int arithmetic only (Udon exposes no % or bitwise operators on long) and keeps every value
    // below HASH_PRIME, so h * h + small stays under 2^31 and Udon's overflow check never trips.
    private const int HASH_PRIME = 46337;   // largest prime with p * p < 2^31
    private const int HASH_SALT = 20823;

    // quest pool, parallel arrays indexed by quest id
    private int poolCount;
    private int[] qCategory;
    private int[] qType;
    private int[] qTarget;
    private int[] qParam;
    private int[] qGoal;
    private string[] qTitle;

    private bool restored;
    private int dayKey = -1;
    private int questLevel = 1;
    private int[] slotQuest = new int[SLOT_COUNT];
    private int[] slotGoal = new int[SLOT_COUNT];
    private int[] slotParam = new int[SLOT_COUNT];
    private int[] slotProgress = new int[SLOT_COUNT];
    private bool[] slotDone = new bool[SLOT_COUNT];

    void Start()
    {
        EnsurePool();
        PickDay(Today());
        SendCustomEventDelayedSeconds(nameof(_DayTick), dayCheckSeconds);
    }

    // ---- quest pool ----

    private void EnsurePool()
    {
        if (qType != null) return;
        int max = 40;
        qCategory = new int[max];
        qType = new int[max];
        qTarget = new int[max];
        qParam = new int[max];
        qGoal = new int[max];
        qTitle = new string[max];
        poolCount = 0;

        // Ids are positions in this whole list: add new quests at the very end (any category) and don't reorder or
        // remove, or every pick after the change moves (mid-day progress on a moved quest is dropped, never misattributed).
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_SQUAT, 0, 30, "Do {n} squats");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_PUSHUP, 0, 15, "Do {n} push-ups");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_SITUP, 0, 20, "Do {n} sit-ups");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_LUNGE, 0, 24, "Do {n} lunges");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_JUMPING_JACKS, 0, 40, "Do {n} jumping jacks");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_BURPEES, 0, 8, "Do {n} burpees");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_CALF_RAISE, 0, 30, "Do {n} calf raises");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_RUSSIAN_TWIST, 0, 24, "Do {n} Russian twists");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_HIGH_KNEES, 0, 50, "Do {n} high knees");
        AddQuest(CAT_WORKOUT, Q_HOLD_BEST, ExcerciseTracker.EXERCISE_PLANK, 0, 30, "Hold a {n} s plank");
        AddQuest(CAT_WORKOUT, Q_HOLD_BEST, ExcerciseTracker.EXERCISE_SQUAT_HOLD, 0, 20, "Hold a {n} s squat");

        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_COMBO, GRADE_B, 1, "Get a {g} grade or better in Combo Cutter");
        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_REACTION, GRADE_B, 1, "Get a {g} grade or better in Reaction");
        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_SLIP_GATE, GRADE_B, 1, "Get a {g} grade or better in Slip Gate");
        AddQuest(CAT_STATION, Q_GRADE, ANY, GRADE_A, 1, "Get a {g} grade or better at any station");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_COMBO, 0, 2, "Finish {n} Combo Cutter runs");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_REACTION, 0, 2, "Finish {n} Reaction runs");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_SLIP_GATE, 0, 2, "Finish {n} Slip Gate runs");
        AddQuest(CAT_STATION, Q_RUNS, ANY, 0, 3, "Finish {n} station runs");

        AddQuest(CAT_OTHER, Q_PUNCHES, ANY, 0, 100, "Land {n} punches");
        AddQuest(CAT_OTHER, Q_PUNCHES, ANY, 0, 200, "Land {n} punches");
        AddQuest(CAT_OTHER, Q_REPS, ANY, 0, 60, "Do {n} reps of any exercise");
        AddQuest(CAT_OTHER, Q_HOLD_TOTAL, ANY, 0, 60, "Hold for {n} s in total");
    }

    private void AddQuest(int category, int type, int target, int param, int goal, string title)
    {
        if (poolCount >= qType.Length) return;
        qCategory[poolCount] = category;
        qType[poolCount] = type;
        qTarget[poolCount] = target;
        qParam[poolCount] = param;
        qGoal[poolCount] = goal;
        qTitle[poolCount] = title;
        poolCount++;
    }

    // ---- the day ----

    // UTC calendar day of the network clock, as days since 0001-01-01.
    public static int Today()
    {
        // GetNetworkDateTime is the server clock in UTC, unaffected by the device clock
        return (int)(Networking.GetNetworkDateTime().Ticks / TICKS_PER_DAY);
    }

    // Slot s of a day holds a quest of category s. Depends on the day key only, so every client agrees.
    public int QuestForDay(int day, int slot)
    {
        EnsurePool();
        int count = CountInCategory(slot);
        if (count == 0) return -1;
        int index = RawPick(day, slot, count);
        // don't serve yesterday's quest again (against yesterday's unshifted pick, so it never recurses)
        if (count > 1 && index == RawPick(day - 1, slot, count)) index = (index + 1) % count;
        return NthInCategory(slot, index);
    }

    private static int RawPick(int day, int slot, int count)
    {
        return Hash(day * 3 + slot + HASH_SALT) % count;
    }

    // Rounds of squaring mod a prime (non-linear, so neighbouring days give unrelated picks). x is a day key
    // (about 740 000 today), so x / HASH_PRIME stays tiny for millennia.
    private static int Hash(int x)
    {
        int h = x % HASH_PRIME;
        int high = x / HASH_PRIME;
        for (int i = 0; i < 4; i++) h = (h * h + 7919 + high + i * 12391) % HASH_PRIME;
        return h;
    }

    private int CountInCategory(int category)
    {
        int count = 0;
        for (int i = 0; i < poolCount; i++) if (qCategory[i] == category) count++;
        return count;
    }

    private int NthInCategory(int category, int n)
    {
        for (int i = 0; i < poolCount; i++)
        {
            if (qCategory[i] != category) continue;
            if (n == 0) return i;
            n--;
        }
        return -1;
    }

    // Sets up the slots for `day` with empty progress (the saved state is loaded on top by LoadDay).
    private void PickDay(int day)
    {
        dayKey = day;
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            slotQuest[s] = QuestForDay(day, s);
            slotProgress[s] = 0;
            slotDone[s] = false;
        }
        questLevel = 1;
        ApplyScaling();
    }

    // ---- level scaling ----

    public float ScaleFor(int level)
    {
        return Mathf.Clamp(1f + Mathf.Max(0, level - 1) * scalePerLevel, 1f, Mathf.Max(1f, maxScale));
    }

    // Base goal scaled for a level; big goals round to 5 so they read cleanly. Single-shot goals (grade quests) stay 1.
    public int GoalFor(int quest, int level)
    {
        if (quest < 0) return 0;
        int baseGoal = qGoal[quest];
        if (qType[quest] == Q_GRADE) return baseGoal;
        int goal = Mathf.Max(baseGoal, Mathf.RoundToInt(baseGoal * ScaleFor(level)));
        if (goal >= 40) goal = (goal + 2) / 5 * 5;
        return goal;
    }

    // Worst grade rank that counts: one step better every levelsPerGradeStep levels.
    public int ParamFor(int quest, int level)
    {
        if (quest < 0) return 0;
        if (qType[quest] != Q_GRADE) return qParam[quest];
        return Mathf.Max(GRADE_S, qParam[quest] - (level - 1) / Mathf.Max(1, levelsPerGradeStep));
    }

    public int RewardFor(int level)
    {
        return Mathf.RoundToInt(questXp * ScaleFor(level));
    }

    private void ApplyScaling()
    {
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            slotGoal[s] = GoalFor(slotQuest[s], questLevel);
            slotParam[s] = ParamFor(slotQuest[s], questLevel);
        }
    }

    // Loads today's saved progress over whatever is in memory, or starts a fresh day in PlayerData.
    private void LoadDay()
    {
        bool sameDay = GetInt(KEY_DAY) == dayKey;
        int savedLevel = GetInt(KEY_LEVEL);
        // keep the level the day started with; a day saved before level scaling existed counts as level 1
        questLevel = sameDay ? Mathf.Max(1, savedLevel) : (progress != null ? progress.GetLevel() : 1);
        ApplyScaling();
        PlayerData.SetInt(KEY_LEVEL, questLevel);
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int saved = 0;
            bool done = false;
            if (sameDay && GetInt(KEY_ID + s) == slotQuest[s])
            {
                saved = GetInt(KEY_PROGRESS + s);
                done = GetBool(KEY_DONE + s);
            }
            slotProgress[s] = MergeProgress(s, saved, slotProgress[s]);
            slotDone[s] = done;
        }
        if (!sameDay) PlayerData.SetInt(KEY_DAY, dayKey);
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            PlayerData.SetInt(KEY_ID + s, slotQuest[s]);
            SaveSlot(s);
        }
        for (int s = 0; s < SLOT_COUNT; s++) CheckComplete(s);
    }

    public void _DayTick()
    {
        SendCustomEventDelayedSeconds(nameof(_DayTick), Mathf.Max(1f, dayCheckSeconds));
        CheckDay();
    }

    // Rolls over to the new day's quests if the UTC day changed since they were picked.
    private void CheckDay()
    {
        int today = Today();
        if (today == dayKey) return;
        PickDay(today);
        if (restored) LoadDay();
    }

    // ---- reports (from PlayerProgress) ----

    public void OnExercise(int exercise, int reps, int holdSeconds)
    {
        CheckDay();
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q < 0) continue;
            int type = qType[q];
            bool target = qTarget[q] == ANY || qTarget[q] == exercise;
            if (!target) continue;
            if (type == Q_REPS && reps > 0) Advance(s, reps);
            else if ((type == Q_HOLD_BEST || type == Q_HOLD_TOTAL) && holdSeconds > 0) Advance(s, holdSeconds);
        }
    }

    public void OnStationRun(int modeId, float scorePct, string grade, int punches)
    {
        CheckDay();
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q < 0) continue;
            int type = qType[q];
            if (type == Q_PUNCHES)
            {
                if (punches > 0) Advance(s, punches);
                continue;
            }
            if (qTarget[q] != ANY && qTarget[q] != modeId) continue;
            if (type == Q_RUNS) Advance(s, 1);
            else if (type == Q_GRADE && scorePct > 0f && GradeRank(grade) <= slotParam[s]) Advance(s, 1);
        }
    }

    public void OnPunches(int punches)
    {
        if (punches <= 0) return;
        CheckDay();
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q >= 0 && qType[q] == Q_PUNCHES) Advance(s, punches);
        }
    }

    public static int GradeRank(string grade)
    {
        if (grade == "S") return GRADE_S;
        if (grade == "A") return GRADE_A;
        if (grade == "B") return GRADE_B;
        if (grade == "C") return GRADE_C;
        return GRADE_D;
    }

    private void Advance(int slot, int amount)
    {
        if (slotDone[slot]) return;
        int q = slotQuest[slot];
        slotProgress[slot] = MergeProgress(slot, slotProgress[slot], amount);
        if (!restored) return;   // merged into the saved progress on restore
        SaveSlot(slot);
        CheckComplete(slot);
    }

    // Longest-hold quests keep the larger value, everything else adds up. Clamped to the goal.
    // Before the restore the day's level (so the goal) isn't known yet: progress isn't clamped then, only on load.
    private int MergeProgress(int slot, int a, int b)
    {
        int quest = slotQuest[slot];
        if (quest < 0) return 0;
        int merged = qType[quest] == Q_HOLD_BEST ? Mathf.Max(a, b) : a + b;
        return restored ? Mathf.Clamp(merged, 0, slotGoal[slot]) : Mathf.Max(0, merged);
    }

    private void SaveSlot(int slot)
    {
        PlayerData.SetInt(KEY_PROGRESS + slot, slotProgress[slot]);
        PlayerData.SetBool(KEY_DONE + slot, slotDone[slot]);
    }

    private void CheckComplete(int slot)
    {
        int q = slotQuest[slot];
        if (q < 0 || slotDone[slot] || slotProgress[slot] < slotGoal[slot]) return;
        slotDone[slot] = true;
        SaveSlot(slot);

        int reward = RewardFor(questLevel);
        Announce("QUEST COMPLETE\n" + GetTitle(slot) + "  +" + reward + " XP", questCompleteClip);
        if (progress != null) progress.AddXp(reward);

        if (AllDone()) OnAllDone();
    }

    private bool AllDone()
    {
        for (int s = 0; s < SLOT_COUNT; s++) if (slotQuest[s] >= 0 && !slotDone[s]) return false;
        return true;
    }

    // ---- streak ----

    private void OnAllDone()
    {
        int last = GetInt(KEY_STREAK_DAY);
        if (last == dayKey) return;
        int streak = last > 0 && dayKey - last == 1 ? GetInt(KEY_STREAK) + 1 : 1;
        PlayerData.SetInt(KEY_STREAK, streak);
        PlayerData.SetInt(KEY_STREAK_DAY, dayKey);

        int bonus = StreakBonus(streak);
        if (progress != null) progress.AddXp(bonus);
    }

    public int StreakBonus(int streak)
    {
        return Mathf.Max(0, streakBonusXp) * Mathf.Clamp(streak, 1, Mathf.Max(1, streakBonusMaxDays));
    }

    // The streak as it stands today: still alive if today or yesterday was done.
    public int GetStreak()
    {
        if (!restored) return 0;
        int last = GetInt(KEY_STREAK_DAY);
        if (last <= 0) return 0;
        return dayKey - last <= 1 ? GetInt(KEY_STREAK) : 0;
    }

    public bool IsStreakDoneToday()
    {
        return restored && GetInt(KEY_STREAK_DAY) == dayKey;
    }

    // What finishing today's quests would make the streak.
    public int GetNextStreak()
    {
        if (IsStreakDoneToday()) return GetInt(KEY_STREAK);
        return GetStreak() + 1;
    }

    // ---- reads for the board and the hand menu ----

    public bool IsReady() { return restored && poolCount > 0; }
    public int GetDayKey() { return dayKey; }
    public int GetQuest(int slot) { return slot >= 0 && slot < SLOT_COUNT ? slotQuest[slot] : -1; }
    public bool IsDone(int slot) { return slot >= 0 && slot < SLOT_COUNT && slotDone[slot]; }
    public int GetProgress(int slot) { return slot >= 0 && slot < SLOT_COUNT ? slotProgress[slot] : 0; }

    public int GetGoal(int slot)
    {
        return slot >= 0 && slot < SLOT_COUNT ? slotGoal[slot] : 0;
    }

    public float GetFraction(int slot)
    {
        if (IsDone(slot)) return 1f;
        int goal = GetGoal(slot);
        return goal > 0 ? Mathf.Clamp01((float)GetProgress(slot) / goal) : 0f;
    }

    public string GetTitle(int slot)
    {
        int q = GetQuest(slot);
        if (q < 0) return "";
        string[] grades = { "S", "A", "B", "C", "D" };
        return qTitle[q].Replace("{n}", slotGoal[slot].ToString()).Replace("{g}", grades[Mathf.Clamp(slotParam[slot], 0, 4)]);
    }

    public string GetCategoryName(int slot)
    {
        int q = GetQuest(slot);
        if (q < 0) return "";
        switch (qCategory[q])
        {
            case CAT_WORKOUT: return "WORKOUT";
            case CAT_STATION: return "STATION";
            default: return "BONUS";
        }
    }

    // "32 / 50", "45 / 60 s", "DONE  +50 XP"; a grade quest is all or nothing.
    public string GetProgressText(int slot)
    {
        int q = GetQuest(slot);
        if (q < 0) return "";
        if (IsDone(slot)) return "DONE  +" + RewardFor(questLevel) + " XP";
        int type = qType[q];
        if (type == Q_GRADE) return "+" + RewardFor(questLevel) + " XP";
        string text = GetProgress(slot) + " / " + slotGoal[slot];
        if (type == Q_HOLD_BEST || type == Q_HOLD_TOTAL) text += " s";
        return text;
    }

    public int GetDoneCount()
    {
        int n = 0;
        for (int s = 0; s < SLOT_COUNT; s++) if (slotDone[s]) n++;
        return n;
    }

    public string GetStreakText()
    {
        int streak = GetStreak();
        return streak + (streak == 1 ? " DAY" : " DAYS");
    }

    // One line under the streak: today's bonus, or what it was.
    public string GetBonusText()
    {
        if (!restored) return "";
        if (IsStreakDoneToday()) return "TODAY'S BONUS EARNED";
        return "FINISH ALL 3: +" + StreakBonus(GetNextStreak()) + " XP";
    }

    // Time until the next UTC midnight, "5H 12M".
    public string GetResetText()
    {
        System.DateTime now = Networking.GetNetworkDateTime();
        int secondsLeft = 86400 - (now.Hour * 3600 + now.Minute * 60 + now.Second);
        int minutes = (secondsLeft + 59) / 60;
        int m = minutes % 60;
        return "NEW QUESTS IN " + (minutes / 60) + "H " + (m < 10 ? "0" : "") + m + "M";
    }

    // ---- persistence ----

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        EnsurePool();
        restored = true;
        int today = Today();
        if (today != dayKey) PickDay(today);   // pending reports of another day are dropped
        LoadDay();
    }

    private void Announce(string message, AudioClip clip)
    {
        if (progress != null) progress.Announce(message, clip);
    }

    private int GetInt(string key)
    {
        if (PlayerData.TryGetInt(Networking.LocalPlayer, key, out int value)) return value;
        return 0;
    }

    private bool GetBool(string key)
    {
        if (PlayerData.TryGetBool(Networking.LocalPlayer, key, out bool value)) return value;
        return false;
    }
}
