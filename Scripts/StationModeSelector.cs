using UdonSharp;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One training station, several games. Until a game is running the dummy is hidden and punch pads stand in its
// place: first one pad per mode ("SELECT A MODE"); punching a mode swaps them for the EASY / MEDIUM / HARD pads, and
// punching one of those hands the difficulty to that mode's manager, makes its game live (its board, its manager on
// the shared StationPlayArea) and starts it, so the pads go away and the dummy comes back. The difficulty pads fall
// back to the mode pads after a while or when the player leaves the area. While a game is paused the mode pads come
// back too: picking the paused mode resumes it at the difficulty it was started with, picking another drops it.
// Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationModeSelector : UdonSharpBehaviour
{
    private const int STAGE_MODES = 0;
    private const int STAGE_DIFFICULTY = 1;
    private const int STAGE_GAME = 2;

    // the field every mode manager reads its difficulty from when a run starts
    private const string DifficultyVariable = "difficulty";

    [Header("Wiring (one entry per mode, same order everywhere)")]
    public StationPlayArea playArea;
    public GameObject[] modeRoots;
    public UdonSharpBehaviour[] modeManagers;
    [Tooltip("Shown on the board above the difficulty pads")]
    public string[] modeNames;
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

    [Header("Stage (what stands in front of the player)")]
    [Tooltip("Parent of the mode pads, shown whenever no game is running.")]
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
    private bool shownPaused;
    private bool pipsChasing;

    void Start()
    {
        difficulty = Mathf.Clamp(defaultDifficulty, 0, StationPlayArea.DIFFICULTY_COUNT - 1);
        Activate(Mathf.Clamp(defaultMode, 0, modeRoots.Length - 1));
        SetStage(CanSwitch() ? STAGE_MODES : STAGE_GAME);
    }

    void Update()
    {
        PaintPips();
        if (!CanSwitch())
        {
            if (stage != STAGE_GAME) SetStage(STAGE_GAME);
            return;
        }
        if (stage == STAGE_GAME) SetStage(STAGE_MODES);
        else if (stage == STAGE_DIFFICULTY && (Time.time - menuShownAt > difficultyMenuTimeout || (playArea != null && !playArea.IsInside())))
            SetStage(STAGE_MODES);
        PaintMenu();
    }

    public void OnModeButton0() { PickMode(0); }
    public void OnModeButton1() { PickMode(1); }
    public void OnModeButton2() { PickMode(2); }

    public void OnDifficultyButton0() { PickDifficulty(0); }
    public void OnDifficultyButton1() { PickDifficulty(1); }
    public void OnDifficultyButton2() { PickDifficulty(2); }

    private void PickMode(int mode)
    {
        if (stage != STAGE_MODES || mode >= modeRoots.Length) return;
        if (!Armed()) return;
        if (modeButtons[mode] != null && modeButtons[mode].LastPunchSpeed < minPunchSpeed) return;
        if (playArea == null || !playArea.CanStart()) return;
        // the paused game resumes at the difficulty it was started with; the area tells its manager when calibration is done
        if (mode == current && playArea.GetState() == StationPlayArea.AREA_PAUSED)
        {
            if (playArea.RequestStart()) SetStage(STAGE_GAME);
            return;
        }
        chosen = mode;
        if (difficultyMenu == null) StartChosen();
        else SetStage(STAGE_DIFFICULTY);
    }

    private void PickDifficulty(int level)
    {
        if (stage != STAGE_DIFFICULTY || level >= StationPlayArea.DIFFICULTY_COUNT) return;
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
        // a paused game of another mode is dropped for the new one
        if (playArea.GetState() == StationPlayArea.AREA_PAUSED)
        {
            if (modeManagers[current] != null) modeManagers[current].SendCustomEvent(StationPlayArea.EVENT_ABORT);
            playArea.NotifyGameOver();
        }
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
        stage = next;
        menuShownAt = Time.time;
        if (menu != null) menu.SetActive(stage == STAGE_MODES);
        if (difficultyMenu != null) difficultyMenu.SetActive(stage == STAGE_DIFFICULTY);
        bool pad = stage != STAGE_GAME;
        if (startBoard != null) startBoard.SetActive(pad);
        if (modeBoards != null)
            for (int i = 0; i < modeBoards.Length; i++)
                if (modeBoards[i] != null) modeBoards[i].enabled = !pad;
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
        int state = playArea.GetState();
        return state == StationPlayArea.AREA_IDLE || state == StationPlayArea.AREA_PAUSED;
    }

    // pad tints and the board text, redone only when what they show changes
    private void PaintMenu()
    {
        bool ready = playArea == null || playArea.CanStart();
        bool paused = playArea != null && playArea.GetState() == StationPlayArea.AREA_PAUSED;
        if (!menuDirty && ready == shownReady && paused == shownPaused) return;
        menuDirty = false;
        shownReady = ready;
        shownPaused = paused;

        for (int i = 0; i < modeButtons.Length; i++)
        {
            Image fill = buttonFills != null && i < buttonFills.Length ? buttonFills[i] : null;
            Image frame = buttonFrames != null && i < buttonFrames.Length ? buttonFrames[i] : null;
            Tint(fill, frame, !ready ? darkColor : i == current ? litColor : availableColor);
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

        if (startText == null) return;
        if (stage == STAGE_DIFFICULTY)
        {
            startText.text = ModeName(chosen) + "\nSELECT DIFFICULTY";
            return;
        }
        string text = "SELECT A MODE";
        if (paused) text += "\n" + ModeName(current) + " PAUSED - PICK IT TO RESUME";
        else if (!ready && playArea != null) text += "\n" + playArea.StatusText();
        startText.text = text;
    }

    private string ModeName(int mode)
    {
        if (modeNames != null && mode >= 0 && mode < modeNames.Length && !string.IsNullOrEmpty(modeNames[mode])) return modeNames[mode];
        return "MODE " + (mode + 1);
    }

    private void Tint(Image fill, Image frame, Color c)
    {
        if (fill != null) fill.color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
        if (frame != null) frame.color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
    }
}
