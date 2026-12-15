using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// "Be cautious of your surroundings" notice shown in front of the player on spawn. Local only.
// Shown on every spawn until the player ticks "Do not show again" and closes it; that choice is kept in PlayerData
// (KEY_HIDE). The panel is placed once, at the spawn position in front of the player, and stays there until closed.
[AddComponentMenu("HomeGym/Warning Panel")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class WarningPanel : UdonSharpBehaviour
{
    public const string KEY_HIDE = "Warning.Hide";

    [Tooltip("The panel's visual root, switched on/off. Must not be this object if this object has to keep running.")]
    [SerializeField] private GameObject panel;
    [SerializeField] private Toggle doNotShowAgain;

    [Tooltip("Metres in front of the player's head, along the horizontal view direction.")]
    [SerializeField] private float distance = 1.2f;
    [Tooltip("Metres the panel centre sits above the head.")]
    [SerializeField] private float heightOffset = -0.1f;
    [Tooltip("Seconds after the player's data is loaded before the panel shows, so it doesn't land on a loading screen.")]
    [SerializeField] private float showDelay = 1.5f;

    private float _showAt = -1f;

    void Start()
    {
        if (panel != null) panel.SetActive(false);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        bool hide;
        if (PlayerData.TryGetBool(player, KEY_HIDE, out hide) && hide) return;
        _showAt = Time.time + showDelay;
    }

    public override void PostLateUpdate()
    {
        if (_showAt < 0f || Time.time < _showAt) return;
        _showAt = -1f;
        Show();
    }

    private void Show()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || panel == null) return;

        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 forward = Vector3.ProjectOnPlane(head.rotation * Vector3.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f) forward = player.GetRotation() * Vector3.forward;
        forward.Normalize();

        Vector3 position = head.position + forward * distance + Vector3.up * heightOffset;
        // The canvas faces the player along -z, like the other hints.
        panel.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Vector3.up));
        if (doNotShowAgain != null) doNotShowAgain.isOn = false;
        panel.SetActive(true);
    }

    // Wired to the close button's onClick.
    public void Close()
    {
        if (doNotShowAgain != null && doNotShowAgain.isOn) PlayerData.SetBool(KEY_HIDE, true);
        if (panel != null) panel.SetActive(false);
    }
}
