using UdonSharp;
using UnityEngine;
using VRC.Udon;

// Bag-only hit feedback: a ripple across the bag's holo shell, scaled by how fast the punch landed. Wired as the bag
// PunchTarget's hitEventReceiver; the streaks and hit sound come from the scene's shared PunchImpactFx, like on every
// target. Local only, since the detector only sees the local player's fists.
// Every hit at least softSpeed also counts as shadow boxing for the scene's PlayerProgress (bag XP).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PunchBagFx : UdonSharpBehaviour
{
    public PunchTarget punchTarget;

    [Header("Speed range (m/s)")]
    public float softSpeed = 1.5f;
    public float hardSpeed = 7f;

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
}
