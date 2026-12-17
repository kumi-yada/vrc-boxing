using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// The level leaderboard on its wall panel: the players in the instance ranked by level, with title and XP. Reads each
// player's Progress.Xp from their PlayerData (PlayerProgress owns the key; nothing extra is synced) and turns it into a
// level and title with PlayerProgress.LevelForXp / TitleForLevel. A player is listed only once their data has loaded
// (OnPlayerRestored). Refreshes on membership/language changes and XP updates, coalesced to the next frame;
// unrelated PlayerData changes do not redraw it. Purely local. Wired by hand in the scene.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class LevelBoard : UdonSharpBehaviour
{
    [Header("Views (one entry per row, best first)")]
    public TextMeshProUGUI[] rankLabels;
    public TextMeshProUGUI[] nameLabels;
    [Tooltip("\"LV 12  CONTENDER\"")]
    public TextMeshProUGUI[] levelLabels;
    public TextMeshProUGUI[] xpLabels;
    public TextMeshProUGUI footerLabel;

    // ids of the players whose data has loaded
    private DataList _restored = new DataList();
    private bool _refreshQueued;

    // Scene object, looked up by name in Start; the board registers with it to redraw on a language change. Level
    // titles are re-read from the Localization tables only when the language changes; without the manager they stay
    // in English (PlayerProgress.TitleForLevel).
    private LocalizationManager localization;
    private int _textLanguage = -1;
    private const int TITLE_COUNT = 6;
    private string[] _titleNames = new string[TITLE_COUNT];

    void Start()
    {
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
        if (localization != null) localization.Register(this);
        Refresh();
    }

    public void _OnLanguageChanged()
    {
        Refresh();
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return;
        DataToken id = new DataToken(player.playerId);
        if (!_restored.Contains(id)) _restored.Add(id);
        Refresh();
    }

    public override void OnPlayerDataUpdated(VRCPlayerApi player, PlayerData.Info[] infos)
    {
        if (!Utilities.IsValid(player) || infos == null) return;
        for (int i = 0; i < infos.Length; i++)
        {
            // infos includes unchanged keys too, not just the keys modified by this update.
            if (infos[i].Key != PlayerProgress.KEY_XP || infos[i].State == PlayerData.State.Unchanged) continue;
            Refresh();
            return;
        }
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        Refresh();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player != null) _restored.Remove(new DataToken(player.playerId));
        // the leaver can still be in GetPlayers during this event; the redraw skips them
        Refresh();
    }

    public void Refresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        SendCustomEventDelayedFrames(nameof(_RefreshQueued), 1);
    }

    public void _RefreshQueued()
    {
        if (!_refreshQueued) return;
        _refreshQueued = false;
        RefreshTexts();
        int rows = nameLabels == null ? 0 : nameLabels.Length;

        int count = VRCPlayerApi.GetPlayerCount();
        VRCPlayerApi[] players = new VRCPlayerApi[count];
        VRCPlayerApi.GetPlayers(players);

        // keep the loaded players with their XP, then sort by XP, highest first (levels rise with XP)
        VRCPlayerApi[] listed = new VRCPlayerApi[count];
        int[] xps = new int[count];
        int n = 0;
        for (int i = 0; i < count; i++)
        {
            VRCPlayerApi p = players[i];
            if (!Utilities.IsValid(p)) continue;
            if (!_restored.Contains(new DataToken(p.playerId))) continue;
            int xp = 0;
            PlayerData.TryGetInt(p, PlayerProgress.KEY_XP, out xp);
            listed[n] = p;
            xps[n] = xp;
            n++;
        }
        for (int i = 1; i < n; i++)
        {
            VRCPlayerApi p = listed[i];
            int xp = xps[i];
            int j = i - 1;
            while (j >= 0 && xps[j] < xp)
            {
                listed[j + 1] = listed[j];
                xps[j + 1] = xps[j];
                j--;
            }
            listed[j + 1] = p;
            xps[j + 1] = xp;
        }

        for (int r = 0; r < rows; r++)
        {
            if (r < n)
            {
                int level = PlayerProgress.LevelForXp(xps[r]);
                SetText(Get(rankLabels, r), (r + 1).ToString());
                SetText(Get(nameLabels, r), listed[r].displayName.ToUpper());
                SetText(Get(levelLabels, r), "LV " + level + "  " + TitleName(level));
                SetText(Get(xpLabels, r), xps[r] + " XP");
            }
            else
            {
                SetText(Get(rankLabels, r), "");
                SetText(Get(nameLabels, r), "");
                SetText(Get(levelLabels, r), "");
                SetText(Get(xpLabels, r), "");
            }
        }

        if (footerLabel != null)
        {
            if (n == 0) SetText(footerLabel, "LOADING...");
            else if (n > rows) SetText(footerLabel, "+" + (n - rows) + " MORE");
            else SetText(footerLabel, n + (n == 1 ? " PLAYER" : " PLAYERS"));
        }
    }

    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == _textLanguage) return;
        _textLanguage = language;
        for (int i = 0; i < TITLE_COUNT; i++)
        {
            int level = i * PlayerProgress.LEVELS_PER_TITLE;
            string title = PlayerProgress.TitleForLevel(level);
            if (localization != null)
            {
                string key = PlayerProgress.TitleKeyForLevel(level);
                string text = localization.GetText(key);
                if (text != key) title = text;
            }
            _titleNames[i] = title.ToUpper();
        }
    }

    // The translated, upper-cased title of `level`.
    private string TitleName(int level)
    {
        int i = Mathf.Min(level / PlayerProgress.LEVELS_PER_TITLE, TITLE_COUNT - 1);
        return _titleNames[i];
    }

    private TextMeshProUGUI Get(TextMeshProUGUI[] labels, int i)
    {
        if (labels == null || i >= labels.Length) return null;
        return labels[i];
    }

    private void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
