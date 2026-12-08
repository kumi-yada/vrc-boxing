using TMPro;
using UdonSharp;
using UnityEngine;

// One daily quest line: category, title, progress text and a progress bar. The QuestRow prefab carries it, and both
// the hand menu's Quests tab and the quest wall panel use instances of that prefab (built by QuestUiPrefabs).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class QuestRowView : UdonSharpBehaviour
{
    public TextMeshProUGUI categoryLabel;
    public TextMeshProUGUI titleLabel;
    public TextMeshProUGUI valueLabel;
    [Tooltip("Left-pivoted bar fill, scaled along x by the progress toward the quest's goal.")]
    public RectTransform barFill;

    // Shows quest slot `slot` of today's quests; blank while the quests aren't loaded.
    public void Show(DailyQuests quests, int slot)
    {
        if (quests == null || !quests.IsReady())
        {
            Clear();
            return;
        }
        Set(quests.GetCategoryName(slot), quests.GetTitle(slot).ToUpper(), quests.GetProgressText(slot), quests.GetFraction(slot));
    }

    public void Clear()
    {
        Set("", "", "", 0f);
    }

    private void Set(string category, string title, string value, float fraction)
    {
        SetText(categoryLabel, category);
        SetText(titleLabel, title);
        SetText(valueLabel, value);
        if (barFill != null)
        {
            Vector3 scale = new Vector3(Mathf.Clamp01(fraction), 1f, 1f);
            if (barFill.localScale != scale) barFill.localScale = scale;
        }
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
