using UdonSharp;
using UnityEngine;

// Impact VFX for punch targets: a burst of streak lines flying off the contact point, scaled by how fast the punch
// landed. One instance can serve several targets (a station's dummy hit spots); it polls each
// target's HitCount so it never takes the hit hook from the script that owns it. A target whose gate renderer is
// hidden (the station dummy while the pads stand in for it) plays nothing. Look only, fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchImpactFx : UdonSharpBehaviour
{
    public PunchTarget[] targets;
    public Renderer[] gates;          // optional, parallel to targets; a hidden gate mutes that target
    public Transform fxRoot;          // moved onto the hit point, facing back along the punch

    [Header("Speed range (m/s)")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;

    [Header("SFX (optional: off where another script owns the hit sound, e.g. the punch bags)")]
    public bool playSound;
    private PunchSound punchSound;

    [Header("Streaks")]
    public ParticleSystem streaks;
    public int minStreaks = 5;
    public int maxStreaks = 18;
    public float minStreakSpeed = 2.5f;
    public float maxStreakSpeed = 7f;
    public float minStreakWidth = 0.008f;
    public float maxStreakWidth = 0.018f;

    private int[] seenHits;

    void Start()
    {
        if (fxRoot == null) fxRoot = transform;
        int n = targets != null ? targets.Length : 0;
        seenHits = new int[n];
        for (int i = 0; i < n; i++)
            if (targets[i] != null) seenHits[i] = targets[i].HitCount;
    }

    void Update()
    {
        if (seenHits == null) return;
        for (int i = 0; i < seenHits.Length; i++)
        {
            PunchTarget t = targets[i];
            if (t == null || t.HitCount == seenHits[i]) continue;
            seenHits[i] = t.HitCount;
            if (gates != null && i < gates.Length && gates[i] != null && !gates[i].enabled) continue;
            Play(t);
        }
    }

    public void Play(PunchTarget t)
    {
        float power = Mathf.InverseLerp(softSpeed, hardSpeed, t.LastPunchSpeed);

        Vector3 point = t.LastHitPoint;
        Collider col = t.GetHitCollider();
        if (col != null) point = col.ClosestPoint(point);
        Vector3 dir = t.LastPunchDirection;
        if (dir.sqrMagnitude < 0.0001f) dir = -fxRoot.forward;

        fxRoot.position = point;
        fxRoot.rotation = Quaternion.LookRotation(-dir.normalized);

        PlaySound(power);

        if (streaks != null)
        {
            ParticleSystem.MainModule main = streaks.main;
            main.startSpeedMultiplier = Mathf.Lerp(minStreakSpeed, maxStreakSpeed, power);
            main.startSizeMultiplier = Mathf.Lerp(minStreakWidth, maxStreakWidth, power);
            streaks.Emit(Mathf.RoundToInt(Mathf.Lerp(minStreaks, maxStreaks, power)));
        }
    }

    private void PlaySound(float power)
    {
        if (!playSound) return;
        if (punchSound == null)
        {
            GameObject poolObject = GameObject.Find(PunchSound.ObjectName);
            if (poolObject != null) punchSound = poolObject.GetComponent<PunchSound>();
        }
        if (punchSound == null) return;
        punchSound.Play(fxRoot.position, power);
    }
}
