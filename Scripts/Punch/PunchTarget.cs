using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Attach to any object the player can punch. A target only owns its collider,
// hit hook and last-punch readout. All fist tracking and hit
// detection runs once per frame in the scene's single PunchDetector, which
// calls NotifyPunchHit when a swing connects; LastPunch* is set just before
// hitEventReceiver / hitEventName fires. With impactFx on, each hit also plays
// the scene's shared PunchImpactFx streak burst at the contact point.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class PunchTarget : UdonSharpBehaviour
{
    public TMP_Text readout;    // optional; last punch is written here

    [Header("Hit hook")]
    public UdonSharpBehaviour hitEventReceiver;   // optional; receives hitEventName on each hit
    public string hitEventName = "OnPunchTargetHit";

    [Header("Impact FX")]
    public bool impactFx;                // play the shared PunchImpactFx burst on each hit
    public Renderer impactGate;          // optional; while this renderer is hidden the burst is skipped
    public bool impactSound;             // the burst also plays the hit sound (off where the hook owns it)

    [HideInInspector] public PunchType LastPunchType = PunchType.None; // set just before the hook fires
    [HideInInspector] public float LastPunchSpeed = 0f;
    [HideInInspector] public bool LastPunchWasLeft = false;
    [HideInInspector] public Vector3 LastHitPoint;
    [HideInInspector] public Vector3 LastPunchDirection;
    [HideInInspector] public int HitCount = 0;    // bumped on every hit, for look-only scripts that poll instead of taking the hook

    // per-hand latch/cooldown, driven by PunchDetector; one swing = one hit on this target
    [HideInInspector] public bool[] latched = new bool[2];
    [HideInInspector] public float[] cooldownUntil = new float[2];

    private Collider hitCollider;
    private PunchDetector detector;
    private PunchImpactFx sharedImpactFx;

    void Start()
    {
        hitCollider = GetComponent<Collider>();
        // typeof(userType) is not supported by UdonSharp, so find the detector
        // by GameObject name and use the generic GetComponent instead
        GameObject detectorGO = GameObject.Find("PunchDetector");
        if (detectorGO != null) detector = detectorGO.GetComponent<PunchDetector>();
        if (detector != null)
            detector.Register(this);
        else
            Debug.LogWarning("[PunchTarget] No PunchDetector in the scene; punches on " + gameObject.name + " are disabled");
        if (impactFx)
        {
            GameObject fxGO = GameObject.Find(PunchImpactFx.ObjectName);
            if (fxGO != null) sharedImpactFx = fxGO.GetComponent<PunchImpactFx>();
            if (sharedImpactFx == null)
                Debug.LogWarning("[PunchTarget] No " + PunchImpactFx.ObjectName + " in the scene; " + gameObject.name + " plays no impact FX");
        }
    }

    void OnDestroy()
    {
        if (detector != null) detector.Unregister(this);
    }

    public Collider GetHitCollider() { return hitCollider; }

    // Called by PunchDetector when a swing connects with this target.
    public void NotifyPunchHit(VRCPlayerApi player, bool isLeft, PunchType type, float speed, Vector3 hitPoint, Vector3 direction)
    {
        LastPunchType = type;
        LastPunchSpeed = speed;
        LastPunchWasLeft = isLeft;
        LastHitPoint = hitPoint;
        LastPunchDirection = direction;
        HitCount++;
        if (hitEventReceiver != null && !string.IsNullOrEmpty(hitEventName))
            hitEventReceiver.SendCustomEvent(hitEventName);
        // after the hook, so a hook that hides the gate this hit already mutes it
        if (sharedImpactFx != null && (impactGate == null || impactGate.enabled))
            sharedImpactFx.Play(this, impactSound);
        player.PlayHapticEventInHand(
            isLeft ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right,
            0.1f, Mathf.Clamp01(speed / 8f), 0.5f);
        if (readout != null)
            readout.text = string.Format("{0}  {1}  {2}  {3:0.0} m/s",
                PunchClassifier.TypeName(type), gameObject.name, isLeft ? "L" : "R", speed);
    }
}
