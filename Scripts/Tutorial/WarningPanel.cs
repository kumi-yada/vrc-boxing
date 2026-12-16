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

    [Tooltip("Seconds for the panel to shrink away when closed. Zero hides it immediately.")]
    [SerializeField] private float closeDuration = 0.2f;

    [Tooltip("Local sound played when the panel starts closing, through the shared SFX pool.")]
    [SerializeField] private AudioClip closeSound;

    private AudioPool _audioPool;
    private float _showAt = -1f;
    private float _closeStartedAt = -1f;
    private Vector3 _panelScale;
    private bool _visible;

    void Start()
    {
        if (panel != null) _panelScale = panel.transform.localScale;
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
        if (_closeStartedAt >= 0f)
        {
            float progress = closeDuration <= 0f ? 1f : Mathf.Clamp01((Time.time - _closeStartedAt) / closeDuration);
            if (progress >= 1f)
            {
                _closeStartedAt = -1f;
                SetVisible(false);
                if (panel != null) panel.transform.localScale = _panelScale;
            }
            else if (panel != null)
            {
                panel.transform.localScale = _panelScale * (1f - Mathf.SmoothStep(0f, 1f, progress));
            }
        }

        if (_showAt < 0f || Time.time < _showAt) return;
        _showAt = -1f;
        Show();
    }

    private void Show()
    {
        if (panel == null) return;
        _closeStartedAt = -1f;
        panel.transform.localScale = _panelScale;
        if (doNotShowAgain != null) doNotShowAgain.isOn = false;
        SetVisible(true);
    }

    private void SetVisible(bool visible)
    {
        _visible = visible;
        if (panel == null) return;
        Canvas canvas = panel.GetComponent<Canvas>();
        if (canvas != null) canvas.enabled = visible;
        SetInteractable(visible);
    }

    private void SetInteractable(bool interactable)
    {
        if (panel == null) return;
        GraphicRaycaster raycaster = panel.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.enabled = interactable;
        Collider[] colliders = panel.GetComponents<Collider>();
        for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = interactable;
    }

    // Wired to the close button's onClick.
    public void Close()
    {
        if (!_visible || _closeStartedAt >= 0f) return;
        if (doNotShowAgain != null && doNotShowAgain.isOn) PlayerData.SetBool(KEY_HIDE, true);
        SetInteractable(false);
        _closeStartedAt = Time.time;
        if (closeSound != null)
        {
            if (_audioPool == null)
            {
                GameObject poolObject = GameObject.Find(AudioPool.ObjectName);
                if (poolObject != null) _audioPool = poolObject.GetComponent<AudioPool>();
            }
            if (_audioPool != null) _audioPool.PlayLocal(closeSound, panel != null ? panel.transform.position : transform.position);
        }
    }
}
