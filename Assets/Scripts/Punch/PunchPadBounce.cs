using UdonSharp;
using UnityEngine;

// Makes a punch pad give under a hit: the visual is knocked back and spreads a little, then springs back.
// Polls PunchTarget.HitCount so it never takes the target's hit hook from the script that owns it.
// Look only, fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchPadBounce : UdonSharpBehaviour
{
    public PunchTarget punch;
    public Transform visual;
    public float knockback = 0.035f;    // m along the pad's facing, at the deepest point
    public float spread = 0.08f;        // extra width at the deepest point
    public float duration = 0.22f;      // s

    private int seenHits;
    private float hitAt = -999f;
    private Vector3 basePos;
    private Vector3 baseScale;
    private float strength = 1f;
    private bool started;

    void Start()
    {
        if (visual == null) visual = transform;
        basePos = visual.localPosition;
        baseScale = visual.localScale;
        if (punch != null) seenHits = punch.HitCount;
        started = true;
    }

    void OnDisable()
    {
        // hidden mid-bounce: come back at rest
        hitAt = -999f;
        if (!started) return;
        visual.localPosition = basePos;
        visual.localScale = baseScale;
    }

    void Update()
    {
        if (punch != null && punch.HitCount != seenHits)
        {
            seenHits = punch.HitCount;
            hitAt = Time.time;
            // harder punches push deeper
            strength = Mathf.Clamp(punch.LastPunchSpeed / 5f, 0.4f, 1.2f);
        }
        float t = (Time.time - hitAt) / Mathf.Max(duration, 0.001f);
        if (t < 0f || t >= 1f)
        {
            if (visual.localPosition != basePos)
            {
                visual.localPosition = basePos;
                visual.localScale = baseScale;
            }
            return;
        }
        // fast in, damped spring out
        float k = Mathf.Sin(Mathf.Sqrt(t) * Mathf.PI) * (1f - t) * strength;
        visual.localPosition = basePos + Vector3.forward * (knockback * k);
        float s = 1f + spread * k;
        visual.localScale = new Vector3(baseScale.x * s, baseScale.y * s, baseScale.z * (1f - spread * k));
    }
}
