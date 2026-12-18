using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// One hit spot on the Reaction Station's sparring dummy (or its START pad):
// owns the lit/dark state and lit-at timestamp, shows the where-to-hit marker
// while lit (turned to face the player, burst on a scored hit), and routes
// PunchTarget hit events to the manager.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ReactionStationPad : UdonSharpBehaviour
{
    public bool isStartPad = false;
    public ReactionStationManager manager;

    [Header("Hit marker")]
    public Renderer marker;
    public float burstDuration = 0.3f;
    public float burstScale = 2f;

    [Header("Button tint")]
    public Image tintFill;
    public Image tintFrame;
    public Color litColor = new Color(0.3f, 1f, 0.65f, 0.9f);
    public Color darkColor = new Color(0.3f, 0.9f, 1f, 0.2f);

    [HideInInspector] public int padIndex = -1; // set by the manager from the pads array; -1 = START pad
    [HideInInspector] public PunchTarget punchTarget;

    private bool lit;
    private float litAt;
    private bool scored;
    private float burstStart = -999f;
    private Material markerMat;
    private Color markerColor;
    private Vector3 markerScale;

    void Start()
    {
        if (punchTarget == null) punchTarget = GetComponent<PunchTarget>();
        // always (re)wire: a PunchTarget re-added or reset in the inspector falls back to its default event name
        if (punchTarget != null)
        {
            punchTarget.hitEventReceiver = this;
            punchTarget.hitEventName = "OnPadHit";
        }
        if (marker != null)
        {
            markerMat = marker.material;
            markerColor = markerMat.color;
            markerScale = marker.transform.localScale;
            marker.enabled = false;
        }
        SetLit(isStartPad);
    }

    void Update()
    {
        if (marker == null) return;
        float b = (Time.time - burstStart) / Mathf.Max(burstDuration, 0.001f);
        bool bursting = b >= 0f && b < 1f;
        if (!lit && !bursting)
        {
            if (marker.enabled) marker.enabled = false;
            return;
        }
        marker.enabled = true;
        FaceViewer();
        if (lit)
        {
            marker.transform.localScale = markerScale;
            markerMat.color = markerColor;
            return;
        }
        marker.transform.localScale = markerScale * Mathf.Lerp(1f, burstScale, b);
        Color c = markerColor;
        c.a *= 1f - b;
        markerMat.color = c;
    }

    public bool IsLit() { return lit; }
    public float LitAt() { return litAt; }
    public bool WasScored() { return scored; }
    public void MarkScored() { scored = true; }

    public void SetLit(bool on)
    {
        lit = on;
        scored = false;
        // only a lit pad is punchable: the detector skips disabled targets, so
        // dark pads play no impact FX / sound / haptics either
        if (punchTarget != null) punchTarget.enabled = on;
        if (on) litAt = Time.time;
        Color c = on ? litColor : darkColor;
        if (tintFill != null) tintFill.color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, Mathf.Lerp(0.3f, 0.7f, c.a));
        if (tintFrame != null) tintFrame.color = new Color(c.r, c.g, c.b, Mathf.Lerp(0.45f, 1f, c.a));
    }

    public void Burst()
    {
        burstStart = Time.time;
    }

    // Hit hook routed from this pad's PunchTarget (hitEventReceiver = this pad,
    // hitEventName = "OnPadHit"); SendCustomEvent carries no parameters, so the
    // punch details are read from punchTarget.LastPunch* by the manager.
    public void OnPadHit()
    {
        if (manager != null) manager.HandlePadHit(this);
    }

    private void FaceViewer()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Vector3 away = marker.transform.position - player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        if (away.sqrMagnitude > 0.000001f) marker.transform.rotation = Quaternion.LookRotation(away);
    }
}
