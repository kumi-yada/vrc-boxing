using UdonSharp;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// One training station, several games. Until a game is running the dummy is hidden and punch pads stand in its
// place: first one pad per mode ("SELECT A MODE"); punching a mode swaps them for the EASY / MEDIUM / HARD pads, and
// punching one of those hands the difficulty to that mode's manager, makes its game live (its board, its manager on
// the shared StationPlayArea) and starts it, so the pads go away and the dummy comes back. The difficulty pads fall
// back to the mode pads after a while or when the player leaves the area. A paused game offers only CONTINUE and
// QUIT on the outer mode pads. Continue recalibrates; Quit returns to mode selection. No automatic resume or abort.
// When a run finishes, its mode's board stays up with the run's summary in place of the generic board, until the
// player picks a mode or resultsDuration passes. Fully local.
//
// Best runs: the local player's best grade and score per mode and difficulty (PlayerProgress's BestScore/BestGrade
// keys, read straight from PlayerData) show as a grid on the generic board and, once a mode is picked, under each
// difficulty pad. They are repainted with the pads, when the local player's data loads, or when a displayed best
// changes. The menuDirty flag coalesces updates until the menu is painted; unrelated saves do not repaint it.
//
// Mode/difficulty and best-runs text comes from the Localization tables (stations.* keys),
// and is English without the manager or a key. Continue/Quit wording is English for now.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationModeSelector : UdonSharpBehaviour
{
    private const int STAGE_MODES = 0;
    private const int STAGE_DIFFICULTY = 1;
    private const int STAGE_GAME = 2;
    private const int STAGE_PAUSED = 3;

    // the field every mode manager reads its difficulty from when a run starts
    private const string DifficultyVariable = "difficulty";

    [Header("Wiring (one entry per mode, same order everywhere)")]
    public StationPlayArea playArea;
    public GameObject[] modeRoots;
    public UdonSharpBehaviour[] modeManagers;
    [Tooltip("Shown on the board above the difficulty pads and in the bests grid; the English fallback of modeNameKeys")]
    public string[] modeNames;
    [Tooltip("Localization key of each mode's name (stations.mode.*); a mode without one shows its modeNames entry")]
    public string[] modeNameKeys;
    public PunchTarget[] modeButtons;
    public Image[] buttonFills;
    public Image[] buttonFrames;

    [Header("Difficulty pads (easy, medium, hard: StationPlayArea.DIFFICULTY_*)")]
    [Tooltip("Parent of the difficulty pads, shown after a mode is punched. Without it a mode starts straight away at the default difficulty.")]
    public GameObject difficultyMenu;
    public PunchTarget[] difficultyButtons;
    public Image[] difficultyFills;
    public Image[] difficultyFrames;
    public Color[] difficultyColors =
    {
        new Color(0.3f, 1f, 0.55f, 1f),
        new Color(1f, 0.8f, 0.25f, 1f),
        new Color(1f, 0.3f, 0.3f, 1f),
    };
    public int defaultDifficulty = StationPlayArea.DIFFICULTY_MEDIUM;

    [Header("Best runs (optional)")]
    [Tooltip("PlayerProgress.MODE_* of each mode, same order as the modes; a mode without an entry uses its index")]
    public int[] modeIds;
    [Tooltip("One per difficulty pad, under it: the picked mode's best at that difficulty")]
    public TextMeshProUGUI[] difficultyBestLabels;
    [Tooltip("On the generic board: every mode's best at every difficulty")]
    public TextMeshProUGUI bestsText;
    [Tooltip("Left edge of each difficulty column in the bests grid, % of its width")]
    public float[] bestsColumns = { 34f, 56f, 78f };

    [Header("Stage (what stands in front of the player)")]
    [Tooltip("Parent of the mode pads, also reused for Continue/Quit while paused.")]
    public GameObject menu;
    [Tooltip("Every mode's dummy renderers, hidden while a pad is up. Renderers, not GameObjects, so the dummies' scripts and animators keep running.")]
    public Renderer[] dummyRenderers;
    [Tooltip("Every mode's dummy hit targets, disabled while a pad is up so the hidden dummy takes no punches.")]
    public PunchTarget[] dummyTargets;

    [Header("Boards")]
    [Tooltip("Generic BOXING board shown while the mode or difficulty pads are up")]
    public GameObject startBoard;
    public TextMeshProUGUI startText;
    [Tooltip("Every mode's own board canvas, hidden while the generic board is up. Canvases, not GameObjects, so the modes keep updating their text.")]
    public Canvas[] modeBoards;
    [Tooltip("The pip row in every board's bottom right, chased while the area calibrates")]
    public HoloPips[] pipRows;

    public int defaultMode = 0;
    public float minPunchSpeed = 1.5f;
    [Tooltip("s the difficulty pads stay up without a pick before the mode pads come back")]
    public float difficultyMenuTimeout = 15f;
    [Tooltip("s a finished run's board (its summary) stays up in place of the generic board, unless a mode is picked first")]
    public float resultsDuration = 60f;
    [Tooltip("s after a row of pads appears before it takes a hit; the difficulty pads stand where the mode pads were, so this keeps the punch that picked a mode from also picking a difficulty")]
    public float menuArmDelay = 0.4f;

    [Header("Pad tint")]
    [Tooltip("The mode that is paused or was played last")]
    public Color litColor = new Color(0.3f, 1f, 0.65f, 0.9f);
    [Tooltip("Every pad outside the play area or on desktop")]
    public Color darkColor = new Color(0.3f, 0.9f, 1f, 0.2f);
    public Color availableColor = new Color(0.3f, 0.9f, 1f, 0.5f);

    private int current = -1;
    private int chosen = -1;
    private int difficulty;
    private int stage = -1;
    private float menuShownAt;
    private bool menuDirty = true;
    private bool shownReady;
    private bool pipsChasing;
    // a run just finished: its mode's board shows the summary instead of the generic board
    private bool showingResults;
    private int runsAtGameStart;

    // Scene object, looked up by name in Start; the selector registers with it to repaint on a language change.
    // The board texts are re-read from the Localization tables only when the language changes.
    private LocalizationManager localization;
    private int textLanguage = -1;
    private string txtSelectMode = "SELECT A MODE";
    private string txtSelectDifficulty = "SELECT DIFFICULTY";
    private string txtModeFallback = "MODE {0}";
    private string[] txtModes = new string[0];
    private string txtBestRuns = "BEST RUNS";
    private string txtBest = "BEST";
    private string txtNoRun = "NO RUN YET";
    private string[] txtDifficulties = { "EASY", "MEDIUM", "HARD" };

    void Start()
    {
        GameObject found = GameObject.Find("Localization");
        if (found != null) localization = found.GetComponent<LocalizationManager>();
        if (localization != null) localization.Register(this);
        difficulty = Mathf.Clamp(defaultDifficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
        Activate(Mathf.Clamp(defaultMode, 0, modeRoots.Length - 1));
        SetStage(CanSwitch() ? STAGE_MODES : STAGE_GAME);
    }

    void Update()
    {
        PaintPips();
        if (playArea != null && playArea.GetState() == StationPlayArea.AREA_PAUSED)
        {
            if (stage != STAGE_PAUSED) SetStage(STAGE_PAUSED);
            PaintMenu();
            return;
        }
        if (!CanSwitch())
        {
            if (stage != STAGE_GAME) SetStage(STAGE_GAME);
            return;
        }
        if (stage == STAGE_GAME || stage == STAGE_PAUSED)
        {
            // the game ended: finished (its manager counted a run) rather than quit or called off while calibrating
            showingResults = RunsCompleted() > runsAtGameStart;
            SetStage(STAGE_MODES);
        }
        else if (showingResults && Time.time - menuShownAt > resultsDuration)
        {
            showingResults = false;
            ShowBoards();
        }
        else if (stage == STAGE_DIFFICULTY && (Time.time - menuShownAt > difficultyMenuTimeout || (playArea != null && !playArea.IsInside())))
            SetStage(STAGE_MODES);
        PaintMenu();
    }

    public void _OnLanguageChanged()
    {
        menuDirty = true;
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (Utilities.IsValid(player) && player.isLocal) menuDirty = true;
    }

    // a finished run can write a new best after the pads are already back
    public override void OnPlayerDataUpdated(VRCPlayerApi player, PlayerData.Info[] infos)
    {
        if (!Utilities.IsValid(player) || !player.isLocal || infos == null || menuDirty) return;
        for (int i = 0; i < infos.Length; i++)
        {
            // PlayerData reports every key, including unchanged bests on unrelated settings/quest updates.
            if (infos[i].State == PlayerData.State.Unchanged) continue;
            string key = infos[i].Key;
            if (string.IsNullOrEmpty(key)) continue;
            if (!key.StartsWith(PlayerProgress.KEY_BEST_SCORE) && !key.StartsWith(PlayerProgress.KEY_BEST_GRADE)) continue;
            for (int mode = 0; mode < modeRoots.Length; mode++)
            {
                int id = modeIds != null && mode < modeIds.Length ? modeIds[mode] : mode;
                for (int level = 0; level < StationPlayArea.DIFFICULTY_COUNT; level++)
                {
                    if (key != PlayerProgress.BestScoreKey(id, level) && key != PlayerProgress.BestGradeKey(id, level)) continue;
                    menuDirty = true;
                    return;
                }
            }
        }
    }

    public void OnModeButton0() { PickMode(0); }
    public void OnModeButton1() { PickMode(1); }
    public void OnModeButton2() { PickMode(2); }

    public void OnDifficultyButton0() { PickDifficulty(0); }
    public void OnDifficultyButton1() { PickDifficulty(1); }
    public void OnDifficultyButton2() { PickDifficulty(2); }

    private void PickMode(int mode)
    {
        if (stage == STAGE_PAUSED)
        {
            PickPauseAction(mode);
            return;
        }
        if (stage != STAGE_MODES || !CanSwitch() || mode >= modeRoots.Length) return;
        if (!Armed()) return;
        if (modeButtons[mode] != null && modeButtons[mode].LastPunchSpeed < minPunchSpeed) return;
        if (playArea == null || !playArea.CanStart()) return;
        chosen = mode;
        if (difficultyMenu == null) StartChosen();
        else SetStage(STAGE_DIFFICULTY);
    }

    private void PickPauseAction(int mode)
    {
        if (!Armed() || playArea == null || !playArea.CanStart()) return;
        if (mode < 0 || mode >= modeButtons.Length) return;
        if (modeButtons[mode] != null && modeButtons[mode].LastPunchSpeed < minPunchSpeed) return;
        if (mode == 0)
        {
            if (playArea.RequestContinue()) SetStage(STAGE_GAME);
        }
        else if (mode == modeButtons.Length - 1)
        {
            if (playArea.RequestQuit()) SetStage(STAGE_MODES);
        }
    }

    private void PickDifficulty(int level)
    {
        if (stage != STAGE_DIFFICULTY || !CanSwitch() || level >= StationPlayArea.DIFFICULTY_COUNT) return;
        if (!Armed()) return;
        PunchTarget pad = difficultyButtons != null && level < difficultyButtons.Length ? difficultyButtons[level] : null;
        if (pad != null && pad.LastPunchSpeed < minPunchSpeed) return;
        if (playArea == null || !playArea.CanStart()) return;
        difficulty = level;
        StartChosen();
    }

    private void StartChosen()
    {
        if (chosen < 0 || chosen >= modeRoots.Length) return;
        if (chosen != current) Activate(chosen);
        if (modeManagers[current] != null) modeManagers[current].SetProgramVariable(DifficultyVariable, difficulty);
        // the area tells the now-live manager when calibration is done
        if (playArea.RequestStart()) SetStage(STAGE_GAME);
    }

    private bool Armed()
    {
        return Time.time - menuShownAt >= menuArmDelay;
    }

    private void Activate(int mode)
    {
        current = mode;
        for (int i = 0; i < modeRoots.Length; i++)
            if (modeRoots[i] != null) modeRoots[i].SetActive(i == current);
        if (playArea != null) playArea.station = modeManagers[current];
        menuDirty = true;
    }

    private void SetStage(int next)
    {
        if (next == STAGE_GAME && stage != STAGE_GAME) runsAtGameStart = RunsCompleted();
        if (next != STAGE_MODES) showingResults = false;
        stage = next;
        menuShownAt = Time.time;
        ConfigureModePads();
        if (menu != null) menu.SetActive(stage == STAGE_MODES || stage == STAGE_PAUSED);
        if (difficultyMenu != null) difficultyMenu.SetActive(stage == STAGE_DIFFICULTY);
        bool pad = stage != STAGE_GAME;
        ShowBoards();
        bool dummy = stage == STAGE_GAME;
        if (dummyRenderers != null)
            for (int i = 0; i < dummyRenderers.Length; i++)
                if (dummyRenderers[i] != null) dummyRenderers[i].enabled = dummy;
        if (dummyTargets != null)
            for (int i = 0; i < dummyTargets.Length; i++)
                if (dummyTargets[i] != null) dummyTargets[i].enabled = dummy;
        menuDirty = true;
        if (pad) PaintMenu();
    }

    // Reuse the existing outer pads so already-built station prefabs need no new
    // scene wiring. Their events still route through OnModeButton0/1/2.
    private void ConfigureModePads()
    {
        if (modeButtons == null) return;
        RefreshTexts();
        bool paused = stage == STAGE_PAUSED;
        for (int i = 0; i < modeButtons.Length; i++)
        {
            if (modeButtons[i] == null) continue;
            modeButtons[i].gameObject.SetActive(!paused || i == 0 || i == modeButtons.Length - 1);
            Transform label = modeButtons[i].transform.Find("Pad/Face/Label");
            if (label == null) continue;
            TextMeshProUGUI text = label.GetComponent<TextMeshProUGUI>();
            if (text != null) text.text = paused ? (i == 0 ? "CONTINUE" : "QUIT") : ModeName(i);
        }
    }

    // the generic board while the pads are up, except right after a run, when its mode's board keeps the summary up
    private void ShowBoards()
    {
        bool generic = stage != STAGE_GAME && !showingResults;
        if (startBoard != null) startBoard.SetActive(generic);
        if (modeBoards != null)
            for (int i = 0; i < modeBoards.Length; i++)
                if (modeBoards[i] != null) modeBoards[i].enabled = !generic;
    }

    // the live mode's finished runs so far (its manager's runsCompleted), 0 without one
    private int RunsCompleted()
    {
        if (current < 0 || modeManagers == null || current >= modeManagers.Length || modeManagers[current] == null) return 0;
        object runs = modeManagers[current].GetProgramVariable("runsCompleted");
        return runs != null ? (int)runs : 0;
    }

    // the pips are a static fade, except while calibrating, when a bright spot runs along them like a loader
    private void PaintPips()
    {
        bool calibrating = playArea != null && playArea.GetState() == StationPlayArea.AREA_CALIBRATING;
        if (calibrating == pipsChasing) return;
        pipsChasing = calibrating;
        if (pipRows == null) return;
        for (int i = 0; i < pipRows.Length; i++)
            if (pipRows[i] != null) pipRows[i].SetChasing(calibrating);
    }

    private bool CanSwitch()
    {
        if (playArea == null) return true;
        return playArea.GetState() == StationPlayArea.AREA_IDLE;
    }

    // pad tints and the board text, redone only when what they show changes
    private void PaintMenu()
    {
        bool ready = playArea == null || playArea.CanStart();
        if (!menuDirty && ready == shownReady) return;
        menuDirty = false;
        shownReady = ready;

        for (int i = 0; i < modeButtons.Length; i++)
        {
            Image fill = buttonFills != null && i < buttonFills.Length ? buttonFills[i] : null;
            Image frame = buttonFrames != null && i < buttonFrames.Length ? buttonFrames[i] : null;
            bool highlighted = stage == STAGE_PAUSED ? i == 0 : i == current;
            Tint(fill, frame, !ready ? darkColor : highlighted ? litColor : availableColor);
        }
        int pads = difficultyButtons != null ? difficultyButtons.Length : 0;
        for (int i = 0; i < pads; i++)
        {
            Image fill = difficultyFills != null && i < difficultyFills.Length ? difficultyFills[i] : null;
            Image frame = difficultyFrames != null && i < difficultyFrames.Length ? difficultyFrames[i] : null;
            Color c = difficultyColors != null && i < difficultyColors.Length ? difficultyColors[i] : availableColor;
            // the last difficulty picked stands out
            Tint(fill, frame, !ready ? darkColor : new Color(c.r, c.g, c.b, i == difficulty ? 0.9f : 0.5f));
        }
        RefreshTexts();
        ConfigureModePads();
        if (stage == STAGE_PAUSED)
        {
            if (bestsText != null) bestsText.text = "";
            if (startText != null) startText.text = ModeName(current) + "\nPAUSED\nCONTINUE OR QUIT";
            return;
        }
        PaintBests();

        if (startText == null) return;
        if (stage == STAGE_DIFFICULTY)
        {
            startText.text = ModeName(chosen) + "\n" + txtSelectDifficulty;
            return;
        }
        string text = txtSelectMode;
        if (!ready && playArea != null) text += "\n" + playArea.StatusText();
        startText.text = text;
    }

    // the grid on the generic board (the picked mode's row stands out while its difficulty pads are up) and the
    // picked mode's best under each difficulty pad
    private void PaintBests()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;

        int labels = difficultyBestLabels != null ? difficultyBestLabels.Length : 0;
        for (int i = 0; i < labels; i++)
        {
            TextMeshProUGUI label = difficultyBestLabels[i];
            if (label == null) continue;
            string best = stage == STAGE_DIFFICULTY ? BestText(local, chosen, i) : "";
            label.text = best == "" ? (stage == STAGE_DIFFICULTY ? txtNoRun : "") : txtBest + "  " + best;
        }

        if (bestsText == null) return;
        int columns = bestsColumns != null ? Mathf.Min(bestsColumns.Length, StationPlayArea.DIFFICULTY_COUNT) : 0;
        string text = "<alpha=#99>" + txtBestRuns;
        for (int d = 0; d < columns; d++)
            text += "<pos=" + Mathf.RoundToInt(bestsColumns[d]) + "%>" + Colored(DifficultyColor(d), DifficultyText(d));
        for (int m = 0; m < modeRoots.Length; m++)
        {
            bool dim = stage == STAGE_DIFFICULTY && m != chosen;
            text += "\n" + (dim ? "<alpha=#66>" : "<alpha=#FF>") + ModeName(m);
            for (int d = 0; d < columns; d++)
            {
                string best = BestText(local, m, d);
                text += "<pos=" + Mathf.RoundToInt(bestsColumns[d]) + "%>" + (best == "" ? "-" : best);
            }
        }
        bestsText.text = text;
    }

    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == textLanguage) return;
        textLanguage = language;
        txtBestRuns = TranslateOr("stations.bestruns", "BEST RUNS");
        txtBest = TranslateOr("stations.best", "BEST");
        txtNoRun = TranslateOr("stations.norun", "NO RUN YET");
        for (int d = 0; d < txtDifficulties.Length; d++)
            txtDifficulties[d] = TranslateOr(StationPlayArea.DifficultyKey(d), StationPlayArea.DifficultyName(d));
        txtSelectMode = TranslateOr("stations.selectmode", "SELECT A MODE");
        txtSelectDifficulty = TranslateOr("stations.selectdifficulty", "SELECT DIFFICULTY");
        txtModeFallback = TranslateOr("stations.mode.fallback", "MODE {0}");
        int modes = modeRoots != null ? modeRoots.Length : 0;
        if (txtModes.Length != modes) txtModes = new string[modes];
        for (int m = 0; m < modes; m++)
        {
            string english = modeNames != null && m < modeNames.Length ? modeNames[m] : "";
            string key = modeNameKeys != null && m < modeNameKeys.Length ? modeNameKeys[m] : "";
            txtModes[m] = string.IsNullOrEmpty(key) ? english : TranslateOr(key, english);
        }
    }

    // The text of `key` in the current language, or the English fallback without the manager or the key.
    private string TranslateOr(string key, string fallback)
    {
        if (localization == null) return fallback;
        string text = localization.GetText(key);
        return text == key ? fallback : text;
    }

    private string DifficultyText(int level)
    {
        return level >= 0 && level < txtDifficulties.Length ? txtDifficulties[level] : StationPlayArea.DifficultyName(level);
    }

    // "A 87%", or "" with no run of that mode at that difficulty yet
    private string BestText(VRCPlayerApi local, int mode, int level)
    {
        if (mode < 0) return "";
        int id = modeIds != null && mode < modeIds.Length ? modeIds[mode] : mode;
        if (!PlayerData.TryGetFloat(local, PlayerProgress.BestScoreKey(id, level), out float score)) return "";
        string grade;
        if (!PlayerData.TryGetString(local, PlayerProgress.BestGradeKey(id, level), out grade)) grade = "";
        string pct = Mathf.RoundToInt(score) + "%";
        return string.IsNullOrEmpty(grade) ? pct : grade + " " + pct;
    }

    private Color DifficultyColor(int level)
    {
        if (difficultyColors != null && level < difficultyColors.Length) return difficultyColors[level];
        return availableColor;
    }

    private string Colored(Color c, string text)
    {
        return "<color=#" + Hex(c.r) + Hex(c.g) + Hex(c.b) + ">" + text + "</color>";
    }

    private string Hex(float channel)
    {
        return Mathf.RoundToInt(Mathf.Clamp01(channel) * 255f).ToString("X2");
    }

    private string ModeName(int mode)
    {
        if (mode >= 0 && mode < txtModes.Length && !string.IsNullOrEmpty(txtModes[mode])) return txtModes[mode];
        return string.Format(txtModeFallback, mode + 1);
    }

    private void Tint(Image fill, Image frame, Color c)
    {
        if (fill != null) fill.color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
        if (frame != null) frame.color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
    }
}
