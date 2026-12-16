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

    [Tooltip("The panel's canvas root. It may be this object: the panel is hidden by disabling its Canvas and colliders, never by deactivating the object, so this script keeps running.")]
    [SerializeField] private GameObject panel;
    [SerializeField] private Toggle doNotShowAgain;

    [Tooltip("Seconds after the player's data is loaded before the panel shows, so it doesn't land on a loading screen.")]
    [SerializeField] private float showDelay = 1.5f;

    private float _showAt = -1f;

    void Start()
    {
        SetVisible(false);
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
        SetVisible(true);
    }

    private void SetVisible(bool visible)
    {
        if (panel == null) return;
        Canvas canvas = panel.GetComponent<Canvas>();
        if (canvas != null) canvas.enabled = visible;
        Collider[] colliders = panel.GetComponents<Collider>();
        for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = visible;
    }

    // Wired to the close button's onClick.
    public void Close()
    {
        if (doNotShowAgain != null && doNotShowAgain.isOn) PlayerData.SetBool(KEY_HIDE, true);
        SetVisible(false);
    }
}
