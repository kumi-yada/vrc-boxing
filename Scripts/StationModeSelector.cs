using UdonSharp;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One training station, several games. Until a game is running the dummy is hidden and punch pads stand in its
// place: first just START; punching it swaps START for one pad per mode, and punching a mode pad makes that mode's
// game live (its board, its manager on the shared StationPlayArea) and starts it, so the pads go away and the dummy
// comes back. The mode pads fall back to START after a while or when the player leaves the area. While a game is
// paused START comes back too: picking the paused mode resumes it, picking another drops it. Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationModeSelector : UdonSharpBehaviour
{
    private const int STAGE_START = 0;
    private const int STAGE_MODES = 1;
    private const int STAGE_GAME = 2;

    [Header("Wiring (one entry per mode, same order everywhere)")]
    public StationPlayArea playArea;
    public GameObject[] modeRoots;
    public UdonSharpBehaviour[] modeManagers;
    public PunchTarget[] modeButtons;
    public Image[] buttonFills;
    public Image[] buttonFrames;

    [Header("START pad")]
    public GameObject startPad;
    public PunchTarget startPunch;
    public Image startFill;
    public Image startFrame;

    [Header("Stage (what stands in front of the player)")]
    [Tooltip("Parent of the mode pads, shown after START is punched.")]
    public GameObject menu;
    [Tooltip("Every mode's dummy renderers, hidden while a pad is up. Renderers, not GameObjects, so the dummies' scripts and animators keep running.")]
    public Renderer[] dummyRenderers;

    [Header("Boards")]
    [Tooltip("Generic BOXING board shown while START or the mode pads are up")]
    public GameObject startBoard;
    public TextMeshProUGUI startText;
    [Tooltip("Every mode's own board canvas, hidden while the generic board is up. Canvases, not GameObjects, so the modes keep updating their text.")]
    public Canvas[] modeBoards;
    [Tooltip("The squares in every board's bottom right, 5 per board, chased while the area calibrates")]
    public Image[] pips;
    public float pipChaseSpeed = 1.6f;

    [Header("Sound")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;
    private PunchSound punchSound;
    private TutorialGuide guide;
    private bool guideLookedUp;

    public int defaultMode = 0;
    public float minPunchSpeed = 1.5f;
    [Tooltip("s the mode pads stay up without a pick before START comes back")]
    public float modeMenuTimeout = 15f;
    [Tooltip("s after the mode pads appear before they take a hit; the middle one stands where START was, so this keeps the punch that hit START from picking it")]
    public float modeArmDelay = 0.4f;

    [Header("Pad tint")]
    [Tooltip("START when it can be punched, and the mode that is paused or was played last")]
    public Color litColor = new Color(0.3f, 1f, 0.65f, 0.9f);
    [Tooltip("START outside the play area or on desktop")]
    public Color darkColor = new Color(0.3f, 0.9f, 1f, 0.2f);
    public Color availableColor = new Color(0.3f, 0.9f, 1f, 0.5f);

    private int current = -1;
    private int stage = -1;
    private float modesShownAt;
    private int startLook = -1;
    private bool pipsChasing;
    private const int PIP_COUNT = 5;

    void Start()
    {
        Activate(Mathf.Clamp(defaultMode, 0, modeRoots.Length - 1));
        SetStage(CanSwitch() ? STAGE_START : STAGE_GAME);
    }

    void Update()
    {
        PaintPips();
        if (!CanSwitch())
        {
            if (stage != STAGE_GAME) SetStage(STAGE_GAME);
            return;
        }
        if (stage == STAGE_GAME) SetStage(STAGE_START);
        else if (stage == STAGE_MODES && (Time.time - modesShownAt > modeMenuTimeout || (playArea != null && !playArea.IsInside())))
            SetStage(STAGE_START);
        if (stage == STAGE_START) PaintStart();
    }

    public void OnStartPad()
    {
        if (stage != STAGE_START) return;
        if (startPunch != null && startPunch.LastPunchSpeed < minPunchSpeed) return;
        if (playArea != null && !playArea.CanStart()) return;
        PlayPunch(startPunch);
        SetStage(STAGE_MODES);
    }

    public void OnModeButton0() { Pick(0); }
    public void OnModeButton1() { Pick(1); }
    public void OnModeButton2() { Pick(2); }

    private void Pick(int mode)
    {
        if (stage != STAGE_MODES || mode >= modeRoots.Length) return;
        if (Time.time - modesShownAt < modeArmDelay) return;
        if (modeButtons[mode] != null && modeButtons[mode].LastPunchSpeed < minPunchSpeed) return;
        if (playArea == null || !playArea.CanStart()) return;
        PlayPunch(modeButtons[mode]);
        if (mode != current)
        {
            if (playArea.GetState() == StationPlayArea.AREA_PAUSED)
            {
                if (modeManagers[current] != null) modeManagers[current].SendCustomEvent(StationPlayArea.EVENT_ABORT);
                playArea.NotifyGameOver();
            }
            Activate(mode);
        }
        // the area tells the now-live manager when calibration is done, resuming it if it was the paused one
        if (!playArea.RequestStart()) return;
        SetStage(STAGE_GAME);
        // the first time a mode is picked, its tutorial card shows up beside the dummy
        if (FindGuide()) guide.ShowStationMode(mode, playArea, transform);
    }

    private bool FindGuide()
    {
        if (guide != null) return true;
        if (guideLookedUp) return false;
        guideLookedUp = true;
        GameObject found = GameObject.Find(TutorialGuide.ObjectName);
        if (found != null) guide = found.GetComponent<TutorialGuide>();
        return guide != null;
    }

    private void PlayPunch(PunchTarget pad)
    {
        if (pad == null) return;
        if (punchSound == null)
        {
            GameObject poolObject = GameObject.Find(PunchSound.ObjectName);
            if (poolObject != null) punchSound = poolObject.GetComponent<PunchSound>();
        }
        if (punchSound == null) return;
        punchSound.Play(pad.transform.position, Mathf.InverseLerp(softSpeed, hardSpeed, pad.LastPunchSpeed));
    }

    private void Activate(int mode)
    {
        current = mode;
        for (int i = 0; i < modeRoots.Length; i++)
            if (modeRoots[i] != null) modeRoots[i].SetActive(i == current);
        if (playArea != null) playArea.station = modeManagers[current];
        PaintModes();
    }

    private void SetStage(int next)
    {
        stage = next;
        if (stage == STAGE_MODES) modesShownAt = Time.time;
        if (startPad != null) startPad.SetActive(stage == STAGE_START);
        if (menu != null) menu.SetActive(stage == STAGE_MODES);
        bool pad = stage != STAGE_GAME;
        if (startBoard != null) startBoard.SetActive(pad);
        if (startText != null) startText.text = stage == STAGE_MODES ? "PUNCH THE MODE" : "PUNCH TO START";
        if (modeBoards != null)
            for (int i = 0; i < modeBoards.Length; i++)
                if (modeBoards[i] != null) modeBoards[i].enabled = !pad;
        bool dummy = stage == STAGE_GAME;
        if (dummyRenderers != null)
            for (int i = 0; i < dummyRenderers.Length; i++)
                if (dummyRenderers[i] != null) dummyRenderers[i].enabled = dummy;
        startLook = -1;
        if (stage == STAGE_START) PaintStart();
    }

    // the squares are a static fade, except while calibrating, when a bright spot runs along them like a loader
    private void PaintPips()
    {
        bool calibrating = playArea != null && playArea.GetState() == StationPlayArea.AREA_CALIBRATING;
        if (!calibrating && !pipsChasing) return;
        pipsChasing = calibrating;
        if (pips == null) return;
        for (int i = 0; i < pips.Length; i++)
        {
            if (pips[i] == null) continue;
            int k = i % PIP_COUNT;
            float alpha = 0.9f - k * 0.17f;
            if (calibrating)
            {
                float head = Mathf.Repeat(Time.time * pipChaseSpeed, 1f) * (PIP_COUNT + 2f) - 1f;
                alpha = Mathf.Lerp(0.12f, 1f, Mathf.Clamp01(1f - Mathf.Abs(k - head) / 2f));
            }
            Color c = pips[i].color;
            pips[i].color = new Color(c.r, c.g, c.b, alpha);
        }
    }

    private bool CanSwitch()
    {
        if (playArea == null) return true;
        int state = playArea.GetState();
        return state == StationPlayArea.AREA_IDLE || state == StationPlayArea.AREA_PAUSED;
    }

    private void PaintStart()
    {
        int look = playArea == null || playArea.CanStart() ? 1 : 0;
        if (look == startLook) return;
        startLook = look;
        Tint(startFill, startFrame, look == 1 ? litColor : darkColor);
    }

    private void PaintModes()
    {
        for (int i = 0; i < modeButtons.Length; i++)
        {
            Image fill = buttonFills != null && i < buttonFills.Length ? buttonFills[i] : null;
            Image frame = buttonFrames != null && i < buttonFrames.Length ? buttonFrames[i] : null;
            Tint(fill, frame, i == current ? litColor : availableColor);
        }
    }

    private void Tint(Image fill, Image frame, Color c)
    {
        if (fill != null) fill.color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
        if (frame != null) frame.color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
    }
}
