using UdonSharp;
using UnityEngine;

// Hit feedback for a punch bag: a thump and an impact burst at the contact point,
// both scaled by how fast the punch landed, and a ripple across the bag's holo shell. Wired as the bag PunchTarget's
// hitEventReceiver. Local only, since the detector only sees the local player's fists.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchBagFx : UdonSharpBehaviour
{
    public PunchTarget punchTarget;
    public Transform fxRoot;

    [Header("Speed range (m/s)")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;

    [Header("SFX")]
    public AudioSource source;
    public AudioClip[] impactClips;   // ordered light -> heavy
    public float minVolume = 0.3f;
    public float maxVolume = 1f;
    public float softPitch = 1.12f;
    public float hardPitch = 0.92f;
    public float pitchJitter = 0.04f;

    [Header("VFX")]
    public ParticleSystem ring;
    public ParticleSystem dust;
    public ParticleSystem sparks;
    public float minRingSize = 0.12f;
    public float maxRingSize = 0.55f;
    public int minDust = 3;
    public int maxDust = 26;
    public float minDustSpeed = 0.3f;
    public float maxDustSpeed = 2.2f;
    public float sparkThreshold = 0.55f; // normalized power above which sparks fly
    public int maxSparks = 14;

    [Header("Holo shell")]
    public Renderer bagRenderer;      // drawn with HomeGym/HoloBag, which ripples out from the hit
    private MaterialPropertyBlock hitBlock;

    public void OnPunchTargetHit()
    {
        if (punchTarget == null) return;
        float power = Mathf.InverseLerp(softSpeed, hardSpeed, punchTarget.LastPunchSpeed);

        Vector3 point = punchTarget.LastHitPoint;
        Collider col = punchTarget.GetHitCollider();
        if (col != null) point = col.ClosestPoint(point);
        Vector3 dir = punchTarget.LastPunchDirection;
        if (dir.sqrMagnitude < 0.0001f) dir = fxRoot != null ? fxRoot.forward : Vector3.forward;

        if (fxRoot != null)
        {
            fxRoot.position = point;
            fxRoot.rotation = Quaternion.LookRotation(-dir.normalized);
        }

        PlaySound(power);
        PlayParticles(power);
        RippleShell(point, power);
    }

    private void RippleShell(Vector3 point, float power)
    {
        if (bagRenderer == null) return;
        if (hitBlock == null) hitBlock = new MaterialPropertyBlock();
        bagRenderer.GetPropertyBlock(hitBlock);
        // HoloBag compares against _Time.y, which counts from level load
        hitBlock.SetFloat("_HitTime", Time.timeSinceLevelLoad);
        hitBlock.SetVector("_HitPoint", point);
        hitBlock.SetFloat("_HitPower", power);
        bagRenderer.SetPropertyBlock(hitBlock);
    }

    private void PlaySound(float power)
    {
        if (source == null || impactClips == null || impactClips.Length == 0) return;
        int last = impactClips.Length - 1;
        int idx = Mathf.Clamp(Mathf.RoundToInt(power * last + Random.Range(-0.3f, 0.3f)), 0, last);
        AudioClip clip = impactClips[idx];
        if (clip == null) return;
        source.pitch = Mathf.Lerp(softPitch, hardPitch, power) + Random.Range(-pitchJitter, pitchJitter);
        source.PlayOneShot(clip, Mathf.Lerp(minVolume, maxVolume, power));
    }

    private void PlayParticles(float power)
    {
        if (ring != null)
        {
            ParticleSystem.MainModule main = ring.main;
            main.startSizeMultiplier = Mathf.Lerp(minRingSize, maxRingSize, power);
            main.startLifetimeMultiplier = Mathf.Lerp(0.14f, 0.3f, power);
            ring.Emit(1);
        }
        if (dust != null)
        {
            ParticleSystem.MainModule main = dust.main;
            main.startSpeedMultiplier = Mathf.Lerp(minDustSpeed, maxDustSpeed, power);
            main.startSizeMultiplier = Mathf.Lerp(0.03f, 0.08f, power);
            dust.Emit(Mathf.RoundToInt(Mathf.Lerp(minDust, maxDust, power)));
        }
        if (sparks != null && power > sparkThreshold)
        {
            float t = Mathf.InverseLerp(sparkThreshold, 1f, power);
            ParticleSystem.MainModule main = sparks.main;
            main.startSpeedMultiplier = Mathf.Lerp(2f, 4.5f, t);
            sparks.Emit(Mathf.Max(1, Mathf.RoundToInt(maxSparks * t)));
        }
    }
}
