using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// A holographic push button on the hand menu. ExcerciseUI feeds it both index fingertips every frame;
// the button sinks with the nearer finger and reports a press once it is pushed past the click point.
// It can also be clicked with the VRChat UI pointer: a UI Button on the same object calls PointerClick.
[AddComponentMenu("HomeGym/Menu Pad")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenuPad : UdonSharpBehaviour
{
    public string eventName;
    public int argument;
    [Tooltip("Receives pointer clicks.")]
    public ExcerciseUI menu;
    [Tooltip("Receives pointer clicks for pads on the wrist menu (left empty on the big menu).")]
    public ExerciseWristMenu wristMenu;

    public Transform mover;
    public Image fill;
    public Image frame;
    public TextMeshProUGUI label;

    [Tooltip("The button lives inside a canvas, so its local units are not metres.")]
    public float localUnitsPerMeter = 1000f;

    [Tooltip("Pressable area in metres. Taken from the RectTransform on Start, so resizing the button is enough.")]
    public Vector2 size = new Vector2(0.1f, 0.03f);
    public float restHeight = 0.012f;
    public float travel = 0.008f;

    public Color baseColor = new Color(0.1f, 0.45f, 0.6f, 0.25f);
    public Color frameColor = new Color(0.3f, 0.9f, 1f, 0.45f);
    public Color glowColor = new Color(0.3f, 0.9f, 1f, 0.6f);

    [Tooltip("Latched pads stay partly pushed in and glow, used for the active tab and ON toggles.")]
    public bool latched;

    private const float ClickPoint = 0.75f;
    private const float ReleasePoint = 0.35f;
    private const float ArmRange = 0.08f;
    private const float HoverRange = 0.035f;
    private const float FlashSeconds = 0.18f;

    private bool _armed;
    private bool _down;
    private bool _hover;
    private float _push;
    private float _shownPush = -1f;
    private float _shownGlow = -1f;
    private float _flash;

    [HideInInspector] public bool pressedByRight;

    // The label's LocalizedText (from the MenuButton prefab), looked up on first use: SetLabel may come before Start.
    private LocalizedText _localizedLabel;
    private bool _localizedLabelLooked;

    void Start()
    {
        RectTransform rect = GetComponent<RectTransform>();
        if (rect != null && localUnitsPerMeter > 0f) size = rect.rect.size / localUnitsPerMeter;
    }

    // Shows `text` as it is. Pads whose label is a fixed localization key don't call this: their LocalizedText shows
    // the key's translation. Text set here goes through the LocalizedText, so a language change doesn't put the
    // prefab's key back over it.
    public void SetLabel(string text)
    {
        if (!_localizedLabelLooked)
        {
            _localizedLabelLooked = true;
            if (label != null) _localizedLabel = label.GetComponent<LocalizedText>();
        }
        if (_localizedLabel != null) _localizedLabel.SetLiteral(text);
        else if (label != null && label.text != text) label.text = text;
    }

    public void ResetPress()
    {
        _armed = false;
        _down = false;
        _hover = false;
        _push = 0f;
    }

    // Called by the UI Button's onClick (pointer click). The menu decides whether the click counts.
    public void PointerClick()
    {
        if (menu != null) menu.PointerPress(this);
        else if (wristMenu != null) wristMenu.PointerPress(this);
    }

    // Lights the pad up briefly, for presses that didn't come from a finger pushing it in.
    public void Flash()
    {
        _flash = FlashSeconds;
    }

    // Probes both fingertips; when both are over the pad, the one pushed in deeper drives it.
    public bool Probe(Vector3 leftTip, Vector3 rightTip, float radius, float deltaTime)
    {
        float hx = size.x * 0.5f + radius * 0.5f;
        float hy = size.y * 0.5f + radius * 0.5f;
        Vector3 pl = transform.InverseTransformPoint(leftTip) / localUnitsPerMeter;
        Vector3 pr = transform.InverseTransformPoint(rightTip) / localUnitsPerMeter;
        bool inLeft = Mathf.Abs(pl.x) <= hx && Mathf.Abs(pl.y) <= hy && pl.z <= 0.01f && pl.z >= -ArmRange;
        bool inRight = Mathf.Abs(pr.x) <= hx && Mathf.Abs(pr.y) <= hy && pr.z <= 0.01f && pr.z >= -ArmRange;
        bool useRight = inRight && (!inLeft || pr.z > pl.z);
        Vector3 p = useRight ? pr : pl;
        bool inFootprint = inLeft || inRight;
        float contact = p.z + radius + restHeight;
        float target = 0f;
        bool pressed = false;

        if (!inFootprint)
        {
            _armed = false;
            _hover = false;
        }
        else if (contact <= 0f)
        {
            // Only a finger approaching from the front may press, so brushing in from the side or behind does nothing.
            _armed = true;
            _hover = p.z > -HoverRange;
        }
        else if (_armed)
        {
            _hover = true;
            target = Mathf.Min(contact, travel);
        }

        _push = target;
        if (!_down && _armed && _push >= travel * ClickPoint)
        {
            _down = true;
            pressed = true;
            pressedByRight = useRight;
        }
        else if (_down && _push < travel * ReleasePoint)
        {
            _down = false;
        }

        UpdateVisual(deltaTime);
        return pressed;
    }

    public void Idle(float deltaTime)
    {
        ResetPress();
        UpdateVisual(deltaTime);
    }

    private void UpdateVisual(float deltaTime)
    {
        _flash = Mathf.Max(0f, _flash - deltaTime);
        float rest = latched ? travel * 0.6f : 0f;
        float push = Mathf.Max(_push, rest);
        // Pushing follows the finger exactly; springing back is eased so the release is visible.
        float shown = _shownPush < 0f || push >= _shownPush ? push : Mathf.Lerp(_shownPush, push, deltaTime * 18f);
        if (mover != null && Mathf.Abs(shown - _shownPush) > 0.00002f)
        {
            _shownPush = shown;
            mover.localPosition = new Vector3(0f, 0f, shown * localUnitsPerMeter);
        }

        float glow = _down || _flash > 0f ? 1f : latched ? 0.55f : _hover ? 0.25f : 0f;
        if (Mathf.Abs(glow - _shownGlow) < 0.001f) return;
        _shownGlow = glow;
        if (fill != null) fill.color = Color.Lerp(baseColor, glowColor, glow);
        Color edge = glowColor;
        edge.a = 1f;
        if (frame != null) frame.color = Color.Lerp(frameColor, edge, glow);
    }

    public void RefreshLook()
    {
        _shownGlow = -1f;
        _shownPush = -1f;
    }
}
