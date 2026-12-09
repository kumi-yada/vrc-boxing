using UdonSharp;
using UnityEngine;
using VRC.Udon;

// Hit feedback for a punch bag: a thump at the contact point, scaled by how fast the punch landed, and a ripple
// across the bag's holo shell. Wired as the bag PunchTarget's hitEventReceiver; the streak burst is the
// PunchImpactFx on the same HitFx object. Local only, since the detector only sees the local player's fists.
// Every hit at least softSpeed also counts as shadow boxing for the scene's PlayerProgress (bag XP).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchBagFx : UdonSharpBehaviour
{
    public PunchTarget punchTarget;
    public Transform fxRoot;

    [Header("Speed range (m/s)")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;

    [Header("SFX")]
    private AudioPool audioPool;
    public AudioClip[] impactClips;   // ordered light -> heavy
    public float minVolume = 0.3f;
    public float maxVolume = 1f;
    public float softPitch = 1.12f;
    public float hardPitch = 0.92f;
    public float pitchJitter = 0.04f;

    [Header("Holo shell")]
    public Renderer bagRenderer;      // drawn with HomeGym/HoloBag, which ripples out from the hit
    private MaterialPropertyBlock hitBlock;
    private PlayerProgress progress;

    public void OnPunchTargetHit()
    {
        if (punchTarget == null) return;
        float power = Mathf.InverseLerp(softSpeed, hardSpeed, punchTarget.LastPunchSpeed);

        Vector3 point = punchTarget.LastHitPoint;
        Collider col = punchTarget.GetHitCollider();
        if (col != null) point = col.ClosestPoint(point);
        // the sound plays from the contact point
        if (fxRoot != null) fxRoot.position = point;

        PlaySound(power);
        RippleShell(point, power);
        if (punchTarget.LastPunchSpeed >= softSpeed) ReportToProgress();
    }

    // the scene's single PlayerProgress object is found by name; without one the hit just isn't recorded
    private void ReportToProgress()
    {
        if (progress == null)
        {
            GameObject go = GameObject.Find(PlayerProgress.ObjectName);
            if (go != null) progress = (PlayerProgress)go.GetComponent(typeof(UdonBehaviour));
        }
        if (progress != null) progress.ReportBagPunch();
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
        if (impactClips == null || impactClips.Length == 0) return;
        if (audioPool == null)
        {
            GameObject poolObject = GameObject.Find(AudioPool.ObjectName);
            if (poolObject != null) audioPool = poolObject.GetComponent<AudioPool>();
        }
        if (audioPool == null) return;
        int last = impactClips.Length - 1;
        int idx = Mathf.Clamp(Mathf.RoundToInt(power * last + Random.Range(-0.3f, 0.3f)), 0, last);
        AudioClip clip = impactClips[idx];
        if (clip == null) return;
        float pitch = Mathf.Lerp(softPitch, hardPitch, power) + Random.Range(-pitchJitter, pitchJitter);
        audioPool.PlayLocalShaped(clip, fxRoot.position, Mathf.Lerp(minVolume, maxVolume, power), pitch);
    }
}
