using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// "Be cautious of your surroundings" notice shown on spawn. Local only.
// Shown on every spawn until the player ticks "Do not show again" and closes it; that choice is kept in PlayerData
// (KEY_HIDE). The panel is not moved: it appears at the position it has in the scene.
[AddComponentMenu("HomeGym/Warning Panel")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class WarningPanel : UdonSharpBehaviour
{
    public const string KEY_HIDE = "Warning.Hide";

    [Tooltip("The panel's visual root, switched on/off. Must not be this object if this object has to keep running.")]
    [SerializeField] private GameObject panel;
    [SerializeField] private Toggle doNotShowAgain;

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
        if (panel == null) return;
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
