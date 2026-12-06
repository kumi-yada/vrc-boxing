using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// One training station, several games: punching a mode button swaps which game's dummy, START button and board are
// live and hands the shared StationPlayArea to that game's manager. A game that is calibrating or playing keeps the
// station; a paused one is dropped when another mode is picked. Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationModeSelector : UdonSharpBehaviour
{
    [Header("Wiring (one entry per mode, same order everywhere)")]
    public StationPlayArea playArea;
    public GameObject[] modeRoots;
    public UdonSharpBehaviour[] modeManagers;
    public PunchTarget[] modeButtons;
    public Image[] buttonFills;
    public Image[] buttonFrames;

    public int defaultMode = 0;
    public float minPunchSpeed = 1.5f;

    [Header("Button tint")]
    public Color selectedColor = new Color(0.3f, 1f, 0.65f, 0.9f);
    public Color availableColor = new Color(0.3f, 0.9f, 1f, 0.5f);
    public Color lockedColor = new Color(0.3f, 0.9f, 1f, 0.1f);

    private int current = -1;
    private bool locked;

    void Start()
    {
        locked = !CanSwitch();
        Activate(Mathf.Clamp(defaultMode, 0, modeRoots.Length - 1));
    }

    void Update()
    {
        bool nowLocked = !CanSwitch();
        if (nowLocked == locked) return;
        locked = nowLocked;
        Paint();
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
        Paint();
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
            Color c = i == current ? selectedColor : locked ? lockedColor : availableColor;
            if (buttonFills != null && i < buttonFills.Length && buttonFills[i] != null)
                buttonFills[i].color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
            if (buttonFrames != null && i < buttonFrames.Length && buttonFrames[i] != null)
                buttonFrames[i].color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
        }
    }
}
