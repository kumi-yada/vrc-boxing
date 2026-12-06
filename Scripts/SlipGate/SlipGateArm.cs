using UdonSharp;
using UnityEngine;

// One blockout spar arm: a carriage sliding on a box rail, a capsule shaft
// stretched from the carriage to a sphere mitt, and a wrist band whose color
// is the telegraph. The manager schedules an attack with absolute times and
// owns hit resolution; this only drives the pose and fires the color + beep
// on the first frame at or after telegraphAt so they always land together
// with the start of the wind-up.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SlipGateArm : UdonSharpBehaviour
{
    [Header("Rig")]
    public Transform carriage;
    public Transform carriageRest;
    public Transform carriageStrike;
    public Transform shaft;
    public Transform mitt;
    public Transform band;
    public Renderer bandRenderer;
    public float shaftRadius = 0.07f;
    public float bandOffset = 0.11f;

    [Header("Telegraph (index = SlipGateManager.ATTACK_*)")]
    public Color[] telegraphColors = new Color[3];
    public Color idleBandColor = new Color(0.25f, 0.25f, 0.25f, 1f);
    public AudioSource cueSource;
    public AudioClip[] cueClips = new AudioClip[3];
    public float cueVolume = 0.9f;

    [Header("Motion curves (0..1 time -> 0..1 travel)")]
    public AnimationCurve windUpCurve;
    public AnimationCurve sweepCurve;
    public float followThroughTime = 0.12f;
    public float returnTime = 0.3f;

    [Header("Paths (m, relative to the head-zone center)")]
    public float straightPull = 0.7f;
    public float straightThrough = 0.2f;
    public float hookWide = 0.65f;
    public float hookForward = 0.25f;
    public float hookThrough = 0.5f;
    public float uppercutDrop = 0.55f;
    public float uppercutForward = 0.3f;
    public float uppercutThrough = 0.45f;
    public float restReach = 0.3f;

    [HideInInspector] public int attackType = -1;
    [HideInInspector] public float hitAt;

    private bool active;
    private bool telegraphed;
    private bool resolved;
    private float telegraphAt;
    private float sweepStartAt;
    private float followEndAt;
    private float endAt;
    private Vector3 windUpPoint;
    private Vector3 hitPoint;
    private Vector3 throughPoint;
    private Vector3 laneForward = Vector3.forward;
    private Material bandMat;

    void Start()
    {
        if (bandRenderer != null) bandMat = bandRenderer.material;
        SetBand(idleBandColor);
        PoseRest();
    }

    public bool IsBusy() { return active; }

    public bool NeedsResolve(float now) { return active && !resolved && now >= hitAt; }

    public bool IsTelegraphing(float now) { return active && !resolved && now >= telegraphAt; }

    public void MarkResolved() { resolved = true; }

    public float FreeAt() { return active ? endAt : 0f; }

    public void Begin(int type, Vector3 zoneCenter, Vector3 forward, float tTelegraph, float tHit, float sweepDuration)
    {
        if (tHit - tTelegraph < SlipGateManager.WINDOW_FLOOR) tHit = tTelegraph + SlipGateManager.WINDOW_FLOOR;
        float window = tHit - tTelegraph;
        sweepDuration = Mathf.Clamp(sweepDuration, 0.05f, window * 0.9f);

        attackType = type;
        telegraphAt = tTelegraph;
        hitAt = tHit;
        sweepStartAt = tHit - sweepDuration;
        followEndAt = tHit + followThroughTime;
        endAt = followEndAt + returnTime;
        active = true;
        telegraphed = false;
        resolved = false;

        laneForward = forward;
        laneForward.y = 0f;
        laneForward = laneForward.sqrMagnitude > 0.0001f ? laneForward.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, laneForward);
        Vector3 strike = carriageStrike != null ? carriageStrike.position : transform.position;
        float side = Vector3.Dot(strike - zoneCenter, right) >= 0f ? 1f : -1f;

        hitPoint = zoneCenter;
        if (type == SlipGateManager.ATTACK_STRAIGHT)
        {
            windUpPoint = zoneCenter + laneForward * straightPull;
            throughPoint = zoneCenter - laneForward * straightThrough;
        }
        else if (type == SlipGateManager.ATTACK_HOOK)
        {
            windUpPoint = zoneCenter + right * side * hookWide + laneForward * hookForward;
            throughPoint = zoneCenter - right * side * hookThrough;
        }
        else
        {
            windUpPoint = zoneCenter - Vector3.up * uppercutDrop + laneForward * uppercutForward;
            throughPoint = zoneCenter + Vector3.up * uppercutThrough;
        }
    }

    public void Stop()
    {
        active = false;
        telegraphed = false;
        resolved = false;
        attackType = -1;
        SetBand(idleBandColor);
        PoseRest();
    }

    void Update()
    {
        if (!active) return;
        float now = Time.time;
        if (now < telegraphAt) return;

        if (!telegraphed)
        {
            telegraphed = true;
            if (telegraphColors != null && attackType >= 0 && attackType < telegraphColors.Length)
                SetBand(telegraphColors[attackType]);
            if (cueSource != null && cueClips != null && attackType >= 0 && attackType < cueClips.Length && cueClips[attackType] != null)
                cueSource.PlayOneShot(cueClips[attackType], cueVolume);
        }

        Vector3 carriageStart = carriageRest != null ? carriageRest.position : carriage.position;
        Vector3 carriageEnd = carriageStrike != null ? carriageStrike.position : carriage.position;
        Vector3 restMitt = carriageStart - laneForward * restReach;

        if (now < sweepStartAt)
        {
            float k = Curve(windUpCurve, Mathf.InverseLerp(telegraphAt, sweepStartAt, now));
            Pose(Vector3.Lerp(carriageStart, carriageEnd, k), Vector3.Lerp(restMitt, windUpPoint, k));
        }
        else if (now < hitAt)
        {
            float k = Curve(sweepCurve, Mathf.InverseLerp(sweepStartAt, hitAt, now));
            Pose(carriageEnd, Vector3.Lerp(windUpPoint, hitPoint, k));
        }
        else if (now < followEndAt)
        {
            float k = Mathf.InverseLerp(hitAt, followEndAt, now);
            Pose(carriageEnd, Vector3.Lerp(hitPoint, throughPoint, k));
        }
        else if (now < endAt)
        {
            SetBand(idleBandColor);
            float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(followEndAt, endAt, now));
            Pose(Vector3.Lerp(carriageEnd, carriageStart, k), Vector3.Lerp(throughPoint, restMitt, k));
        }
        else
        {
            active = false;
            attackType = -1;
            SetBand(idleBandColor);
            PoseRest();
        }
    }

    private float Curve(AnimationCurve c, float t)
    {
        if (c == null || c.length == 0) return t;
        return c.Evaluate(t);
    }

    private void PoseRest()
    {
        if (carriage == null) return;
        Vector3 c = carriageRest != null ? carriageRest.position : carriage.position;
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
        Pose(c, c - fwd * restReach);
    }

    private void Pose(Vector3 carriagePos, Vector3 mittPos)
    {
        if (carriage != null) carriage.position = carriagePos;
        if (mitt != null) mitt.position = mittPos;
        Vector3 d = mittPos - carriagePos;
        float len = d.magnitude;
        if (len < 0.001f) return;
        Vector3 dir = d / len;
        Quaternion rot = Quaternion.FromToRotation(Vector3.up, dir);
        if (shaft != null)
        {
            shaft.position = carriagePos + d * 0.5f;
            shaft.rotation = rot;
            shaft.localScale = new Vector3(shaftRadius * 2f, len * 0.5f, shaftRadius * 2f);
        }
        if (band != null)
        {
            band.position = mittPos - dir * bandOffset;
            band.rotation = rot;
        }
    }

    private void SetBand(Color c)
    {
        if (bandMat == null) return;
        bandMat.color = c;
        bandMat.SetColor("_EmissionColor", new Color(c.r, c.g, c.b, 1f) * 1.5f);
    }
}
