using UdonSharp;
using UnityEngine;

// The one punch impact feedback in the scene: a burst of streak lines flying off the contact point and the hit sound,
// both scaled by how fast the punch landed. Lives on the ImpactFx object; every PunchTarget calls Play when it is hit. The streaks
// simulate in world space, so moving fxRoot to the next hit leaves earlier bursts where they were and one emitter
// serves every target. Look only, fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchImpactFx : UdonSharpBehaviour
{
    public const string ObjectName = "ImpactFx";

    public Transform fxRoot;          // moved onto the hit point, facing back along the punch

    [Header("Speed range (m/s)")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;

    private PunchSound punchSound;

    [Header("Streaks")]
    public ParticleSystem streaks;
    public int minStreaks = 5;
    public int maxStreaks = 18;
    public float minStreakSpeed = 2.5f;
    public float maxStreakSpeed = 7f;
    public float minStreakWidth = 0.008f;
    public float maxStreakWidth = 0.018f;

    void Start()
    {
        if (fxRoot == null) fxRoot = transform;
    }

    public void Play(PunchTarget t)
    {
        if (fxRoot == null) fxRoot = transform;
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
        if (punchSound == null)
        {
            GameObject poolObject = GameObject.Find(PunchSound.ObjectName);
            if (poolObject != null) punchSound = poolObject.GetComponent<PunchSound>();
        }
        if (punchSound == null) return;
        punchSound.Play(fxRoot.position, power);
    }
}
