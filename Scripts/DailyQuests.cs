using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Daily quests: three quests a day, the same for every player.
//
// The day is the UTC calendar day of the network (server) clock, Networking.GetNetworkDateTime(), so changing the
// device clock does not skip to tomorrow's quests. Each day picks one quest from each pool
// (workout, station, other) by hashing the day key alone; every client runs the same code on the same day key and
// gets the same three quests. A pick that matches the previous day's is moved on to the next quest in its pool.
//
// Progress comes from PlayerProgress, which forwards every report (exercise sets, station runs, paid-out bag
// punches) here, so quests move with the same counters as XP. Rep, run and punch quests sum over the day; a hold
// quest ("30 s plank") needs one hold that long, so it keeps the longest hold of the day.
//
// Quests adapt to the player's level in steps: a quest starts easy (5 push-ups, 10 squats) and every
// levelsPerStep levels its goal grows by the quest's own step up to its cap (push-ups 5 +2 per step up to 15). The
// reward starts at questXp and grows by xpPerStep every time the goal actually grew. At the first load of a day the
// level is snapshotted (Quests.Level), so a day's goals and rewards stay fixed even if the player levels up meanwhile.
//
// Completing a quest pays its reward (questXp plus xpPerStep per goal step, uncapped).
//
// Key layout (all local player's PlayerData, owned by this behaviour):
//   Quests.Day             int   day key (UTC days since 0001-01-01) the slots below belong to
//   Quests.Level           int   player level the day's goals were scaled for
//   Quests.Exercises       int   bit mask of the exercises (ExcerciseTracker.EXERCISE_*) done today, for the variety quest
//   Quests.ExReps.<ex>     int   reps done today of exercise <ex>, for the single-exercise reps quest
//   Quests.Id.<slot>       int   quest id in that slot (progress is dropped if the pool changed under it)
//   Quests.Progress.<slot> int   progress toward the quest goal, clamped to the goal
//   Quests.Done.<slot>     bool  completed and paid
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
    public const int Q_RUNS = 4;        // target mode (-1 = any), goal runs, summed
    public const int Q_PUNCHES = 5;     // goal punches (bags + stations), summed
    public const int Q_MODE_PUNCHES = 6; // target mode, goal punches / hits in that station, summed
    public const int Q_DODGES = 7;      // goal dodges (Slip Gate), summed
    public const int Q_VARIETY = 9;     // goal different exercises done (counted once each per day)
    public const int Q_EXERCISE_REPS = 10; // goal reps of one exercise (the day's best exercise, sets summed)
    public const int Q_SETS = 8;        // goal finished exercise sets (any exercise), summed

    public const int ANY = -1;

    public const string KEY_DAY = "Quests.Day";
    public const string KEY_LEVEL = "Quests.Level";
    public const string KEY_EXERCISES = "Quests.Exercises";
    public const string KEY_EXERCISE_REPS = "Quests.ExReps.";
    public const string KEY_ID = "Quests.Id.";
    public const string KEY_PROGRESS = "Quests.Progress.";
    public const string KEY_DONE = "Quests.Done.";

    [Tooltip("The scene's PlayerProgress: pays the XP and shows the popups.")]
    public PlayerProgress progress;

    [Header("Rewards")]
    [Tooltip("XP for each completed quest (not counted against the daily activity caps).")]
    public int questXp = 50;

    [Header("Level steps")]
    [Tooltip("Every this many levels a quest's goal grows by its step (until its cap).")]
    public int levelsPerStep = 5;
    [Tooltip("Extra XP for each time the goal has actually grown.")]
    public int xpPerStep = 10;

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
    private int[] qStep;
    private int[] qCap;
    private int[] qGoal;   // the level 1 goal
    private string[] qTitle;      // English, "{s}" for the plural ending
    private string[] qTitleKey;   // Localization key; key + ".one" is the goal-of-1 text where it exists

    // Translated texts, re-read from the Localization tables only when the language changes. The scene's
    // Localization object is looked up by name on first use; without it the English texts stay up.
    private LocalizationManager localization;
    private int _textLanguage = -1;
    private string[] _txtTitle;
    private string[] _txtTitleOne;
    private string _txtWorkout = "WORKOUT";
    private string _txtStation = "STATION";
    private string _txtBonus = "BONUS";
    private string _txtDone = "DONE";
    private string _txtComplete = "QUEST COMPLETE";
    private string _txtSeconds = "{0} / {1} s";

    private bool restored;
    private int dayKey = -1;
    private int questLevel = 1;
    private int exerciseMask;
    private int[] exerciseReps = new int[ExcerciseTracker.EXERCISE_COUNT];
    private int[] slotQuest = new int[SLOT_COUNT];
    private int[] slotGoal = new int[SLOT_COUNT];
    private int[] slotReward = new int[SLOT_COUNT];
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
        qStep = new int[max];
        qCap = new int[max];
        qGoal = new int[max];
        qTitle = new string[max];
        qTitleKey = new string[max];
        poolCount = 0;

        // Ids are positions in this whole list: add new quests at the very end (any category) and don't reorder or
        // remove, or every pick after the change moves (mid-day progress on a moved quest is dropped, never misattributed).
        // AddQuest(category, type, target, start goal, step per levelsPerStep levels, cap, English title, title key)
        AddQuest(CAT_WORKOUT, Q_REPS, ANY, 10, 5, 40, "Do {n} reps in total", "quests.title.reps");
        AddQuest(CAT_WORKOUT, Q_HOLD_TOTAL, ANY, 10, 5, 40, "Hold for {n} s in total", "quests.title.holdtotal");
        AddQuest(CAT_WORKOUT, Q_VARIETY, ANY, 2, 1, 4, "Finish {n} different exercises", "quests.title.variety");
        AddQuest(CAT_WORKOUT, Q_EXERCISE_REPS, ANY, 10, 2, 20, "Do {n} reps in a single exercise", "quests.title.exercisereps");
        AddQuest(CAT_WORKOUT, Q_SETS, ANY, 1, 1, 3, "Finish {n} exercise set{s}", "quests.title.sets");

        AddQuest(CAT_STATION, Q_MODE_PUNCHES, PlayerProgress.MODE_COMBO, 10, 5, 40, "Land {n} punches in Combo Cutter", "quests.title.combo");
        AddQuest(CAT_STATION, Q_MODE_PUNCHES, PlayerProgress.MODE_REACTION, 10, 2, 30, "Hit {n} targets in Reaction", "quests.title.reaction");
        AddQuest(CAT_STATION, Q_DODGES, PlayerProgress.MODE_SLIP_GATE, 10, 2, 30, "Dodge {n} attacks in Slip Gate", "quests.title.dodges");

        AddQuest(CAT_OTHER, Q_PUNCHES, ANY, 30, 10, 100, "Land {n} punches", "quests.title.punches");
        AddQuest(CAT_OTHER, Q_RUNS, ANY, 1, 1, 3, "Play {n} station round{s}", "quests.title.runs");
    }

    private void AddQuest(int category, int type, int target, int goal, int step, int cap, string title, string titleKey)
    {
        if (poolCount >= qType.Length) return;
        qCategory[poolCount] = category;
        qType[poolCount] = type;
        qTarget[poolCount] = target;
        qStep[poolCount] = step;
        qCap[poolCount] = cap;
        qGoal[poolCount] = goal;
        qTitle[poolCount] = title;
        qTitleKey[poolCount] = titleKey;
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
        exerciseMask = 0;
        for (int i = 0; i < exerciseReps.Length; i++) exerciseReps[i] = 0;
        ApplyScaling();
    }

    // ---- level scaling ----

    // How many times the goal has grown at a level: one step per levelsPerStep levels, until the cap is reached.
    public int StepsFor(int quest, int level)
    {
        if (quest < 0 || qStep[quest] <= 0) return 0;
        int steps = Mathf.Max(0, level - 1) / Mathf.Max(1, levelsPerStep);
        int maxSteps = Mathf.Max(0, qCap[quest] - qGoal[quest]) / qStep[quest];
        return Mathf.Min(steps, maxSteps);
    }

    public int GoalFor(int quest, int level)
    {
        if (quest < 0) return 0;
        return qGoal[quest] + qStep[quest] * StepsFor(quest, level);
    }

    public int RewardFor(int quest, int level)
    {
        return questXp + xpPerStep * StepsFor(quest, level);
    }

    private void ApplyScaling()
    {
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            slotGoal[s] = GoalFor(slotQuest[s], questLevel);
            slotReward[s] = RewardFor(slotQuest[s], questLevel);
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
        // exercises done today: what was saved plus whatever was done before the restore
        exerciseMask |= sameDay ? GetInt(KEY_EXERCISES) : 0;
        PlayerData.SetInt(KEY_EXERCISES, exerciseMask);
        for (int i = 0; i < exerciseReps.Length; i++)
        {
            if (sameDay) exerciseReps[i] += GetInt(KEY_EXERCISE_REPS + i);
            PlayerData.SetInt(KEY_EXERCISE_REPS + i, exerciseReps[i]);
        }
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q >= 0 && qType[q] == Q_EXERCISE_REPS) slotProgress[s] = Mathf.Min(slotGoal[s], BestExerciseReps());
            if (q >= 0 && qType[q] == Q_VARIETY) slotProgress[s] = Mathf.Min(slotGoal[s], CountBits(exerciseMask));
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

    private int BestExerciseReps()
    {
        int best = 0;
        for (int i = 0; i < exerciseReps.Length; i++) best = Mathf.Max(best, exerciseReps[i]);
        return best;
    }

    private static int CountBits(int mask)
    {
        int n = 0;
        for (int i = 0; i < 31; i++) if (((mask >> i) & 1) != 0) n++;
        return n;
    }

    public void OnExercise(int exercise, int reps, int holdSeconds)
    {
        CheckDay();
        bool newExercise = false;
        if (exercise >= 0 && exercise < 31 && (reps > 0 || holdSeconds > 0))
        {
            int bit = 1 << exercise;
            newExercise = (exerciseMask & bit) == 0;
            exerciseMask |= bit;
            if (newExercise && restored) PlayerData.SetInt(KEY_EXERCISES, exerciseMask);
        }
        if (exercise >= 0 && exercise < exerciseReps.Length && reps > 0)
        {
            exerciseReps[exercise] += reps;
            if (restored) PlayerData.SetInt(KEY_EXERCISE_REPS + exercise, exerciseReps[exercise]);
        }
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q < 0) continue;
            int type = qType[q];
            if (type == Q_EXERCISE_REPS)
            {
                if (restored && exercise >= 0 && exercise < exerciseReps.Length && reps > 0) Advance(s, exerciseReps[exercise]);   // keeps the larger value
                continue;
            }
            if (type == Q_VARIETY)
            {
                if (newExercise && restored) Advance(s, 1);   // before the restore the mask is counted on load
                continue;
            }
            bool target = qTarget[q] == ANY || qTarget[q] == exercise;
            if (!target) continue;
            if (type == Q_REPS && reps > 0) Advance(s, reps);
            else if ((type == Q_HOLD_BEST || type == Q_HOLD_TOTAL) && holdSeconds > 0) Advance(s, holdSeconds);
            else if (type == Q_SETS && (reps > 0 || holdSeconds > 0)) Advance(s, 1);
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
            else if (type == Q_MODE_PUNCHES && punches > 0) Advance(s, punches);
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

    // Dodged attacks of a finished Slip Gate run.
    public void OnDodges(int modeId, int dodges)
    {
        if (dodges <= 0) return;
        CheckDay();
        for (int s = 0; s < SLOT_COUNT; s++)
        {
            int q = slotQuest[s];
            if (q >= 0 && qType[q] == Q_DODGES && (qTarget[q] == ANY || qTarget[q] == modeId)) Advance(s, dodges);
        }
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
        int merged = qType[quest] == Q_HOLD_BEST || qType[quest] == Q_EXERCISE_REPS ? Mathf.Max(a, b) : a + b;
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

        int reward = slotReward[slot];
        RefreshTexts();
        Announce(_txtComplete + "\n" + GetTitle(slot) + "  +" + reward + " XP", questCompleteClip);
        if (progress != null) progress.AddXp(reward);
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
        RefreshTexts();
        string title = slotGoal[slot] == 1 ? _txtTitleOne[q] : _txtTitle[q];
        return title.Replace("{n}", slotGoal[slot].ToString());
    }

    public string GetCategoryName(int slot)
    {
        int q = GetQuest(slot);
        if (q < 0) return "";
        RefreshTexts();
        switch (qCategory[q])
        {
            case CAT_WORKOUT: return _txtWorkout;
            case CAT_STATION: return _txtStation;
            default: return _txtBonus;
        }
    }

    // "32 / 50", "45 / 60 s", "DONE  +50 XP"
    public string GetProgressText(int slot)
    {
        int q = GetQuest(slot);
        if (q < 0) return "";
        RefreshTexts();
        if (IsDone(slot)) return _txtDone + "  +" + slotReward[slot] + " XP";
        int type = qType[q];
        if (type == Q_HOLD_BEST || type == Q_HOLD_TOTAL)
            return _txtSeconds.Replace("{0}", GetProgress(slot).ToString()).Replace("{1}", slotGoal[slot].ToString());
        return GetProgress(slot) + " / " + slotGoal[slot];
    }

    public int GetDoneCount()
    {
        int n = 0;
        for (int s = 0; s < SLOT_COUNT; s++) if (slotDone[s]) n++;
        return n;
    }

    // Whole minutes (rounded up) until the next UTC midnight, when the quests roll over.
    public int GetMinutesToReset()
    {
        System.DateTime now = Networking.GetNetworkDateTime();
        int secondsLeft = 86400 - (now.Hour * 3600 + now.Minute * 60 + now.Second);
        return (secondsLeft + 59) / 60;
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

    // ---- texts ----

    // Re-reads the quest texts when the language changed (or on first use). Without the Localization object the
    // English texts are used, with the "{s}" plural ending filled in.
    private void RefreshTexts()
    {
        EnsurePool();
        FindLocalization();
        int language = localization != null ? localization.CurrentLanguage : -1;
        if (language == _textLanguage && _txtTitle != null) return;
        _textLanguage = language;
        if (_txtTitle == null)
        {
            _txtTitle = new string[qTitle.Length];
            _txtTitleOne = new string[qTitle.Length];
        }
        for (int i = 0; i < poolCount; i++)
        {
            // a translated title without a ".one" variant is used for a goal of 1 as well
            string key = qTitleKey[i];
            string text = localization != null ? localization.GetText(key) : key;
            bool translated = text != key;
            _txtTitle[i] = translated ? text : qTitle[i].Replace("{s}", "s");
            _txtTitleOne[i] = TranslateOr(key + ".one", translated ? text : qTitle[i].Replace("{s}", ""));
        }
        _txtWorkout = TranslateOr("quests.category.workout", "WORKOUT");
        _txtStation = TranslateOr("quests.category.station", "STATION");
        _txtBonus = TranslateOr("quests.category.bonus", "BONUS");
        _txtDone = TranslateOr("quests.done", "DONE");
        _txtComplete = TranslateOr("quests.complete", "QUEST COMPLETE");
        _txtSeconds = TranslateOr("quests.progress.seconds", "{0} / {1} s");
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
