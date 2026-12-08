using TMPro;
using UdonSharp;
using UnityEngine;

// The quest day streak card: the streak in a ring, its unit, today's bonus and the missed-day grace. The QuestStreak
// prefab carries it; the hand menu's Quests tab and the quest wall panel use instances of it (built by QuestUiPrefabs).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class QuestStreakView : UdonSharpBehaviour
{
    public TextMeshProUGUI streakLabel;
    public TextMeshProUGUI unitLabel;
    public TextMeshProUGUI bonusLabel;
    public TextMeshProUGUI graceLabel;

    public void Show(DailyQuests quests)
    {
        if (quests == null || !quests.IsReady())
        {
            SetText(streakLabel, "-");
            SetText(unitLabel, "DAY STREAK");
            SetText(bonusLabel, "");
            SetText(graceLabel, "");
            return;
        }
        int streak = quests.GetStreak();
        SetText(streakLabel, streak.ToString());
        SetText(unitLabel, streak == 1 ? "DAY STREAK" : "DAYS STREAK");
        SetText(bonusLabel, quests.GetBonusText());
        SetText(graceLabel, quests.GetGraceText());
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
