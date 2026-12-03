using TMPro;
using UdonSharp;
using UnityEngine;

// A physical push pad on the hand menu. ExcerciseUI feeds it the pressing fingertip every frame;
// the pad sinks with the finger and reports a press once it is pushed past the click point.
[AddComponentMenu("HomeGym/Menu Pad")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenuPad : UdonSharpBehaviour
{
    public string eventName;
    public int argument;

    public Transform mover;
    public Renderer capRenderer;
    public TextMeshPro label;

    public Vector2 size = new Vector2(0.1f, 0.03f);
    public float restHeight = 0.012f;
    public float travel = 0.008f;

    public Color baseColor = new Color(0.7f, 0.1f, 0.1f, 1f);
    public Color glowColor = new Color(1f, 0.75f, 0.25f, 1f);

    [Tooltip("Latched pads stay partly pushed in and glow, used for the active tab and ON toggles.")]
    public bool latched;

    private const float ClickPoint = 0.75f;
    private const float ReleasePoint = 0.35f;
    private const float ArmRange = 0.08f;
    private const float HoverRange = 0.035f;

    private bool _armed;
    private bool _down;
    private bool _hover;
    private float _push;
    private float _shownPush = -1f;
    private float _shownGlow = -1f;
    private Material _material;

    public void SetLabel(string text)
    {
        if (label != null && label.text != text) label.text = text;
    }

    public void ResetPress()
    {
        _armed = false;
        _down = false;
        _hover = false;
        _push = 0f;
    }

    public bool Probe(Vector3 tipWorld, float radius, float deltaTime)
    {
        Vector3 p = transform.InverseTransformPoint(tipWorld);
        float hx = size.x * 0.5f + radius * 0.5f;
        float hy = size.y * 0.5f + radius * 0.5f;
        bool inFootprint = Mathf.Abs(p.x) <= hx && Mathf.Abs(p.y) <= hy;
        float contact = p.z + radius + restHeight;
        float target = 0f;
        bool pressed = false;

        if (!inFootprint || p.z > 0.01f || p.z < -ArmRange)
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
        float rest = latched ? travel * 0.6f : 0f;
        float push = Mathf.Max(_push, rest);
        // Pushing follows the finger exactly; springing back is eased so the release is visible.
        float shown = _shownPush < 0f || push >= _shownPush ? push : Mathf.Lerp(_shownPush, push, deltaTime * 18f);
        if (mover != null && Mathf.Abs(shown - _shownPush) > 0.00002f)
        {
            _shownPush = shown;
            mover.localPosition = new Vector3(0f, 0f, shown);
        }

        float glow = _down ? 1f : latched ? 0.55f : _hover ? 0.25f : 0f;
        if (Mathf.Abs(glow - _shownGlow) < 0.001f || capRenderer == null) return;
        _shownGlow = glow;
        if (_material == null) _material = capRenderer.material;
        _material.SetColor("_Color", Color.Lerp(baseColor, glowColor, glow * 0.35f));
        _material.SetColor("_EmissionColor", glowColor * (glow * 0.6f));
    }

    public void RefreshLook()
    {
        _shownGlow = -1f;
        _shownPush = -1f;
    }
}
