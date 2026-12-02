using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

public class HudFollower : UdonSharpBehaviour
{
    public float distance = 0.6f;
    public float verticalOffset = -0.08f;
    public float sideOffset = 0f;
    public float smooth = 12f;

    void LateUpdate()
    {
        var lp = Networking.LocalPlayer;
        if (lp == null) return;

        // Offsets and up vector are head-relative so the HUD stays readable when lying face down (push-ups, planks).
        var head = lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 targetPos = head.position + head.rotation * new Vector3(sideOffset, verticalOffset, distance);
        Quaternion targetRot = Quaternion.LookRotation(targetPos - head.position, head.rotation * Vector3.up);

        transform.position = Vector3.Lerp(transform.position, targetPos, Time.deltaTime * smooth);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * smooth);
    }
}
