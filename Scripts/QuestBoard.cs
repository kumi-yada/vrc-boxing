using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The daily quest board in the world: today's three quests with the local player's progress, the time until the
// next UTC reset, and the quest streak. Everyone sees the same quests (DailyQuests picks them from the UTC day),
// each with their own progress. Purely local; it re-reads DailyQuests every refreshSeconds while the local player
// is within refreshDistance. Built and wired by DailyQuestsInstaller.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class QuestBoard : UdonSharpBehaviour
{
    public DailyQuests quests;

    [Header("Labels")]
    public TextMeshProUGUI dateLabel;
    public TextMeshProUGUI streakLabel;
    public TextMeshProUGUI bonusLabel;
    public TextMeshProUGUI graceLabel;
    [Tooltip("Per quest slot.")]
    public TextMeshProUGUI[] categoryLabels;
    public TextMeshProUGUI[] titleLabels;
    public TextMeshProUGUI[] valueLabels;
    [Tooltip("Left-pivoted bar fills, scaled along x by the progress toward each quest's goal.")]
    public RectTransform[] barFills;

    [Header("Refresh")]
    public float refreshSeconds = 1f;
    [Tooltip("Only refreshes while the local player is this close (m).")]
    public float refreshDistance = 15f;

    private string[] monthNames = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    void Start()
    {
        Refresh();
        SendCustomEventDelayedSeconds(nameof(_Tick), refreshSeconds);
    }

    public void _Tick()
    {
        SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(0.2f, refreshSeconds));
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if (Vector3.Distance(player.GetPosition(), transform.position) > refreshDistance) return;
        Refresh();
    }

    public void Refresh()
    {
        if (quests == null || !quests.IsReady())
        {
            SetText(dateLabel, "LOADING...");
            SetText(streakLabel, "");
            SetText(bonusLabel, "");
            SetText(graceLabel, "");
            for (int i = 0; i < DailyQuests.SLOT_COUNT; i++) SetRow(i, "", "", "", 0f);
            return;
        }

        System.DateTime now = Networking.GetNetworkDateTime();
        string date = (now.Day < 10 ? "0" : "") + now.Day + " " + monthNames[now.Month - 1] + " " + now.Year + " UTC";
        SetText(dateLabel, date + "   //   " + quests.GetResetText());

        SetText(streakLabel, "STREAK  " + quests.GetStreakText() + (quests.IsStreakDoneToday() ? "" : "  //  " + quests.GetDoneCount() + "/" + DailyQuests.SLOT_COUNT + " TODAY"));
        SetText(bonusLabel, quests.GetBonusText());
        SetText(graceLabel, quests.GetGraceText());
        for (int i = 0; i < DailyQuests.SLOT_COUNT; i++)
            SetRow(i, quests.GetCategoryName(i), quests.GetTitle(i).ToUpper(), quests.GetProgressText(i), quests.GetFraction(i));
    }

    private void SetRow(int slot, string category, string title, string value, float fraction)
    {
        if (categoryLabels != null && slot < categoryLabels.Length) SetText(categoryLabels[slot], category);
        if (titleLabels != null && slot < titleLabels.Length) SetText(titleLabels[slot], title);
        if (valueLabels != null && slot < valueLabels.Length) SetText(valueLabels[slot], value);
        if (barFills != null && slot < barFills.Length && barFills[slot] != null)
        {
            Vector3 scale = new Vector3(Mathf.Clamp01(fraction), 1f, 1f);
            if (barFills[slot].localScale != scale) barFills[slot].localScale = scale;
        }
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
