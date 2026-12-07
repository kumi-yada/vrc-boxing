using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// One training station, several games. Until a game is started (and while one is paused) the dummy is hidden and
// punch pads stand in its place: one per mode plus the live mode's START pad. Punching a mode pad swaps which game's
// START pad and board are live and hands the shared StationPlayArea to that game's manager. Once START is punched
// the pads go away and the dummy comes back for the game. A paused game is dropped when another mode is picked.
// Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationModeSelector : UdonSharpBehaviour
{
    [Header("Wiring (one entry per mode, same order everywhere)")]
    public StationPlayArea playArea;
    public GameObject[] modeRoots;
    public UdonSharpBehaviour[] modeManagers;
    public GameObject[] startPads;
    public PunchTarget[] modeButtons;
    public Image[] buttonFills;
    public Image[] buttonFrames;

    [Header("Stage (what stands in front of the player)")]
    [Tooltip("Shown only while no game is running: the mode pads.")]
    public GameObject menu;
    [Tooltip("Every mode's dummy renderers, hidden while the menu is up. Renderers, not GameObjects, so the dummies' scripts and animators keep running.")]
    public Renderer[] dummyRenderers;

    public int defaultMode = 0;
    public float minPunchSpeed = 1.5f;

    [Header("Pad tint")]
    public Color selectedColor = new Color(0.3f, 1f, 0.65f, 0.9f);
    public Color availableColor = new Color(0.3f, 0.9f, 1f, 0.5f);

    private int current = -1;
    private bool menuUp;

    void Start()
    {
        menuUp = CanSwitch();
        Activate(Mathf.Clamp(defaultMode, 0, modeRoots.Length - 1));
    }

    void Update()
    {
        bool want = CanSwitch();
        if (want == menuUp) return;
        menuUp = want;
        ApplyStage();
    }

    public void OnModeButton0() { Pick(0); }
    public void OnModeButton1() { Pick(1); }
    public void OnModeButton2() { Pick(2); }

    private void Pick(int mode)
    {
        if (mode == current || mode >= modeRoots.Length) return;
        if (modeButtons[mode] != null && modeButtons[mode].LastPunchSpeed < minPunchSpeed) return;
        if (!CanSwitch()) return;
        if (playArea != null && playArea.GetState() == StationPlayArea.AREA_PAUSED)
        {
            if (modeManagers[current] != null) modeManagers[current].SendCustomEvent(StationPlayArea.EVENT_ABORT);
            playArea.NotifyGameOver();
        }
        Activate(mode);
    }

    private void Activate(int mode)
    {
        current = mode;
        for (int i = 0; i < modeRoots.Length; i++)
            if (modeRoots[i] != null) modeRoots[i].SetActive(i == current);
        if (playArea != null) playArea.station = modeManagers[current];
        ApplyStage();
        Paint();
    }

    // menu and START pad while idle or paused, the dummy while calibrating or playing
    private void ApplyStage()
    {
        if (menu != null) menu.SetActive(menuUp);
        if (startPads != null)
            for (int i = 0; i < startPads.Length; i++)
                if (startPads[i] != null) startPads[i].SetActive(menuUp);
        if (dummyRenderers != null)
            for (int i = 0; i < dummyRenderers.Length; i++)
                if (dummyRenderers[i] != null) dummyRenderers[i].enabled = !menuUp;
    }

    private bool CanSwitch()
    {
        if (playArea == null) return true;
        int state = playArea.GetState();
        return state == StationPlayArea.AREA_IDLE || state == StationPlayArea.AREA_PAUSED;
    }

    private void Paint()
    {
        for (int i = 0; i < modeButtons.Length; i++)
        {
            Color c = i == current ? selectedColor : availableColor;
            if (buttonFills != null && i < buttonFills.Length && buttonFills[i] != null)
                buttonFills[i].color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
            if (buttonFrames != null && i < buttonFrames.Length && buttonFrames[i] != null)
                buttonFrames[i].color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
        }
    }
}
