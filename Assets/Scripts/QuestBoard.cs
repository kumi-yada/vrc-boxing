using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The daily quests on the quest wall panel: the date and time until the next UTC reset, today's three quests with the
// local player's progress (QuestRow prefabs). Everyone sees the same quests
// (DailyQuests picks them from the UTC day), each with their own progress. Purely local; it re-reads DailyQuests every
// refreshSeconds while the local player is within refreshDistance. Wired by hand in the scene.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class QuestBoard : UdonSharpBehaviour
{
    public DailyQuests quests;

    [Header("Views")]
    public TextMeshProUGUI dateLabel;
    public TextMeshProUGUI resetLabel;
    [Tooltip("One per quest slot.")]
    public QuestRowView[] rows;

    [Header("Refresh")]
    public float refreshSeconds = 1f;
    [Tooltip("Only refreshes while the local player is this close (m).")]
    public float refreshDistance = 15f;

    // Localization keys of the month names, January first, with their English fallbacks.
    private readonly string[] MonthKeys = { "quests.month.jan", "quests.month.feb", "quests.month.mar", "quests.month.apr",
        "quests.month.may", "quests.month.jun", "quests.month.jul", "quests.month.aug", "quests.month.sep",
        "quests.month.oct", "quests.month.nov", "quests.month.dec" };
    private readonly string[] EnglishMonths = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    // Scene object, looked up by name on first use. The texts are re-read from the Localization tables only when
    // the language changes; without the manager the English fallbacks stay up.
    private LocalizationManager localization;
    private int _textLanguage = -1;
    private string[] monthNames = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };
    private string _txtLoading = "LOADING...";
    private string _txtUtc = "UTC";
    private string _txtDone = "DONE";
    private string _txtReset = "NEW QUESTS IN {0}H {1}M";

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
        RefreshTexts();
        bool ready = quests != null && quests.IsReady();
        if (rows != null)
        {
            for (int i = 0; i < rows.Length; i++)
                if (rows[i] != null) rows[i].Show(quests, i);
        }

        if (!ready)
        {
            SetText(dateLabel, _txtLoading);
            SetText(resetLabel, "");
            return;
        }
        System.DateTime now = Networking.GetNetworkDateTime();
        string date = (now.Day < 10 ? "0" : "") + now.Day + " " + monthNames[now.Month - 1] + " " + now.Year + " " + _txtUtc;
        SetText(dateLabel, date + "   //   " + quests.GetDoneCount() + "/" + DailyQuests.SLOT_COUNT + " " + _txtDone);
        int minutes = quests.GetMinutesToReset();
        int m = minutes % 60;
        SetText(resetLabel, _txtReset.Replace("{0}", (minutes / 60).ToString()).Replace("{1}", (m < 10 ? "0" : "") + m));
    }

    private void RefreshTexts()
    {
        FindLocalization();
        if (localization == null) return;
        int language = localization.CurrentLanguage;
        if (language == _textLanguage) return;
        _textLanguage = language;
        for (int i = 0; i < monthNames.Length && i < MonthKeys.Length; i++) monthNames[i] = TranslateOr(MonthKeys[i], EnglishMonths[i]);
        _txtLoading = TranslateOr("quests.loading", "LOADING...");
        _txtUtc = TranslateOr("quests.utc", "UTC");
        _txtDone = TranslateOr("quests.done", "DONE");
        _txtReset = TranslateOr("quests.reset", "NEW QUESTS IN {0}H {1}M");
    }

    // The text of `key` in the current language, or the English fallback for keys the tables don't have.
    private string TranslateOr(string key, string fallback)
    {
        string text = localization.GetText(key);
        return text == key ? fallback : text;
    }

    private void FindLocalization()
    {
        if (localization != null) return;
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
