using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The daily quests on the quest wall panel: the date and time until the next UTC reset, today's three quests with the
// local player's progress (QuestRow prefabs) and the quest streak (QuestStreak prefab). Everyone sees the same quests
// (DailyQuests picks them from the UTC day), each with their own progress. Purely local; it re-reads DailyQuests every
// refreshSeconds while the local player is within refreshDistance. Built and wired by DailyQuestsInstaller.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class QuestBoard : UdonSharpBehaviour
{
    public DailyQuests quests;

    [Header("Views")]
    public TextMeshProUGUI dateLabel;
    public TextMeshProUGUI resetLabel;
    [Tooltip("One per quest slot.")]
    public QuestRowView[] rows;
    public QuestStreakView streak;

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
        bool ready = quests != null && quests.IsReady();
        if (rows != null)
        {
            for (int i = 0; i < rows.Length; i++)
                if (rows[i] != null) rows[i].Show(quests, i);
        }
        if (streak != null) streak.Show(quests);

        if (!ready)
        {
            SetText(dateLabel, "LOADING...");
            SetText(resetLabel, "");
            return;
        }
        System.DateTime now = Networking.GetNetworkDateTime();
        string date = (now.Day < 10 ? "0" : "") + now.Day + " " + monthNames[now.Month - 1] + " " + now.Year + " UTC";
        SetText(dateLabel, date + "   //   " + quests.GetDoneCount() + "/" + DailyQuests.SLOT_COUNT + " DONE");
        SetText(resetLabel, quests.GetResetText());
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
