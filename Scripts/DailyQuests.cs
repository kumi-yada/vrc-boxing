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
// quest ("60 s plank") needs one hold that long, so it keeps the longest hold of the day.
//
// Completing a quest pays questXp (uncapped). Completing all three advances the quest streak and pays
// streakBonusXp per streak day (up to streakBonusMaxDays). One missed day is forgiven: a gap of a single day keeps
// the streak, after which the grace recharges over graceRechargeDays (0 = every single missed day is forgiven).
//
// Key layout (all local player's PlayerData, owned by this behaviour):
//   Quests.Day             int   day key (UTC days since 0001-01-01) the slots below belong to
//   Quests.Id.<slot>       int   quest id in that slot (progress is dropped if the pool changed under it)
//   Quests.Progress.<slot> int   progress toward the quest goal, clamped to the goal
//   Quests.Done.<slot>     bool  completed and paid
//   Quests.Streak          int   consecutive days with all quests done, ending at StreakDay
//   Quests.StreakDay       int   last day key the streak was advanced
//   Quests.GraceDay        int   the missed day the grace was last spent on (0 = never)
//
// Reports made before OnPlayerRestored are kept in memory and merged into the saved progress on restore;
// completion is only judged after that, so nothing is paid twice.
//
// Lives on a child of the PlayerProgress object, wired into PlayerProgress.quests (DailyQuestsInstaller); the quest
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
    public const string KEY_ID = "Quests.Id.";
    public const string KEY_PROGRESS = "Quests.Progress.";
    public const string KEY_DONE = "Quests.Done.";
    public const string KEY_STREAK = "Quests.Streak";
    public const string KEY_STREAK_DAY = "Quests.StreakDay";
    public const string KEY_GRACE_DAY = "Quests.GraceDay";

    [Tooltip("The scene's PlayerProgress: pays the XP and shows the popups.")]
    public PlayerProgress progress;

    [Header("Rewards")]
    [Tooltip("XP for each completed quest (not counted against the daily activity caps).")]
    public int questXp = 50;
    [Tooltip("Bonus XP per streak day when all of a day's quests are done.")]
    public int streakBonusXp = 20;
    [Tooltip("The streak bonus stops growing after this many days.")]
    public int streakBonusMaxDays = 7;
    [Tooltip("Days after a forgiven missed day before the next one is forgiven. 0 forgives every single missed day.")]
    public int graceRechargeDays = 7;

    [Header("Feedback (local)")]
    public AudioClip questCompleteClip;
    public AudioClip allDoneClip;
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
    private int[] slotQuest = new int[SLOT_COUNT];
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
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_SQUAT, 0, 50, "Do 50 squats");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_PUSHUP, 0, 30, "Do 30 push-ups");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_SITUP, 0, 30, "Do 30 sit-ups");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_LUNGE, 0, 40, "Do 40 lunges");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_JUMPING_JACKS, 0, 60, "Do 60 jumping jacks");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_BURPEES, 0, 15, "Do 15 burpees");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_CALF_RAISE, 0, 50, "Do 50 calf raises");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_RUSSIAN_TWIST, 0, 40, "Do 40 Russian twists");
        AddQuest(CAT_WORKOUT, Q_REPS, ExcerciseTracker.EXERCISE_HIGH_KNEES, 0, 80, "Do 80 high knees");
        AddQuest(CAT_WORKOUT, Q_HOLD_BEST, ExcerciseTracker.EXERCISE_PLANK, 0, 60, "Hold a 60 s plank");
        AddQuest(CAT_WORKOUT, Q_HOLD_BEST, ExcerciseTracker.EXERCISE_SQUAT_HOLD, 0, 45, "Hold a 45 s squat");

        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_COMBO, GRADE_A, 1, "Get an A grade in Combo Cutter");
        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_REACTION, GRADE_A, 1, "Get an A grade in Reaction");
        AddQuest(CAT_STATION, Q_GRADE, PlayerProgress.MODE_SLIP_GATE, GRADE_A, 1, "Get an A grade in Slip Gate");
        AddQuest(CAT_STATION, Q_GRADE, ANY, GRADE_S, 1, "Get an S grade at any station");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_COMBO, 0, 3, "Finish 3 Combo Cutter runs");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_REACTION, 0, 3, "Finish 3 Reaction runs");
        AddQuest(CAT_STATION, Q_RUNS, PlayerProgress.MODE_SLIP_GATE, 0, 3, "Finish 3 Slip Gate runs");
        AddQuest(CAT_STATION, Q_RUNS, ANY, 0, 5, "Finish 5 station runs");

        AddQuest(CAT_OTHER, Q_PUNCHES, ANY, 0, 200, "Land 200 punches");
        AddQuest(CAT_OTHER, Q_PUNCHES, ANY, 0, 400, "Land 400 punches");
        AddQuest(CAT_OTHER, Q_REPS, ANY, 0, 100, "Do 100 reps of any exercise");
        AddQuest(CAT_OTHER, Q_HOLD_TOTAL, ANY, 0, 120, "Hold for 120 s in total");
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
    }

    // Loads today's saved progress over whatever is in memory, or starts a fresh day in PlayerData.
    private void LoadDay()
    {
        bool sameDay = GetInt(KEY_DAY) == dayKey;
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int saved = 0;
            bool done = false;
            if (sameDay && GetInt(KEY_ID + s) == slotQuest[s])
            {
                saved = GetInt(KEY_PROGRESS + s);
                done = GetBool(KEY_DONE + s);
            }
            slotProgress[s] = MergeProgress(slotQuest[s], saved, slotProgress[s]);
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
            else if (type == Q_GRADE && scorePct > 0f && GradeRank(grade) <= qParam[q]) Advance(s, 1);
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
        slotProgress[slot] = MergeProgress(q, slotProgress[slot], amount);
        if (!restored) return;   // merged into the saved progress on restore
        SaveSlot(slot);
        CheckComplete(slot);
    }

    // Longest-hold quests keep the larger value, everything else adds up. Clamped to the goal.
    private int MergeProgress(int quest, int a, int b)
    {
        if (quest < 0) return 0;
        int merged = qType[quest] == Q_HOLD_BEST ? Mathf.Max(a, b) : a + b;
        return Mathf.Clamp(merged, 0, qGoal[quest]);
    }

    private void SaveSlot(int slot)
    {
        PlayerData.SetInt(KEY_PROGRESS + slot, slotProgress[slot]);
        PlayerData.SetBool(KEY_DONE + slot, slotDone[slot]);
    }

    private void CheckComplete(int slot)
    {
        int q = slotQuest[slot];
        if (q < 0 || slotDone[slot] || slotProgress[slot] < qGoal[q]) return;
        slotDone[slot] = true;
        SaveSlot(slot);

        Announce("QUEST COMPLETE\n" + qTitle[q] + "  +" + questXp + " XP", questCompleteClip);
        if (progress != null) progress.AddXp(questXp);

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
        int streak = GetInt(KEY_STREAK);
        int gap = dayKey - last;
        bool forgiven = false;
        if (last > 0 && gap == 1) streak++;
        else if (last > 0 && gap == 2 && GraceAvailable(dayKey - 1))
        {
            streak++;
            forgiven = true;
            PlayerData.SetInt(KEY_GRACE_DAY, dayKey - 1);
        }
        else streak = 1;
        PlayerData.SetInt(KEY_STREAK, streak);
        PlayerData.SetInt(KEY_STREAK_DAY, dayKey);

        int bonus = StreakBonus(streak);
        string message = "ALL DAILY QUESTS DONE!\nSTREAK " + streak + (streak == 1 ? " DAY" : " DAYS") + "  +" + bonus + " XP";
        if (forgiven) message += "\nMissed day forgiven";
        Announce(message, allDoneClip);
        if (progress != null) progress.AddXp(bonus);
    }

    public int StreakBonus(int streak)
    {
        return Mathf.Max(0, streakBonusXp) * Mathf.Clamp(streak, 1, Mathf.Max(1, streakBonusMaxDays));
    }

    // Whether a missed day `missedDay` would be forgiven.
    private bool GraceAvailable(int missedDay)
    {
        int used = GetInt(KEY_GRACE_DAY);
        return used <= 0 || graceRechargeDays <= 0 || missedDay - used >= graceRechargeDays;
    }

    // The streak as it stands today: still alive if yesterday was done, or the day before with the grace unspent.
    public int GetStreak()
    {
        if (!restored) return 0;
        int last = GetInt(KEY_STREAK_DAY);
        if (last <= 0) return 0;
        int gap = dayKey - last;
        if (gap <= 1) return GetInt(KEY_STREAK);
        if (gap == 2 && GraceAvailable(dayKey - 1)) return GetInt(KEY_STREAK);
        return 0;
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
        int q = GetQuest(slot);
        return q >= 0 ? qGoal[q] : 0;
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
        return q >= 0 ? qTitle[q] : "";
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
        if (IsDone(slot)) return "DONE  +" + questXp + " XP";
        int type = qType[q];
        if (type == Q_GRADE) return "+" + questXp + " XP";
        string text = GetProgress(slot) + " / " + qGoal[q];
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

    // Whether a missed day would be forgiven right now.
    public string GetGraceText()
    {
        if (!restored) return "";
        if (graceRechargeDays <= 0) return "1 MISSED DAY IS FORGIVEN";
        int last = GetInt(KEY_STREAK_DAY);
        // yesterday was missed and the grace covers it: say so, it is in use today
        if (last > 0 && dayKey - last == 2 && GraceAvailable(dayKey - 1)) return "MISSED YESTERDAY - FORGIVEN";
        int used = GetInt(KEY_GRACE_DAY);
        // the next day that could be missed is tomorrow
        if (used <= 0 || dayKey + 1 - used >= graceRechargeDays) return "GRACE READY: 1 MISSED DAY";
        int wait = graceRechargeDays - (dayKey + 1 - used);
        return "GRACE BACK IN " + wait + (wait == 1 ? " DAY" : " DAYS");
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
