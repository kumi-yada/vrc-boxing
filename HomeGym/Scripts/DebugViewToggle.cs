
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Persistence;
using VRC.Udon;

public class DebugViewToggle : UdonSharpBehaviour
{
    [SerializeField] private float saveIntervalSeconds = 0.25f;
    [SerializeField] private float saveMinDelta = 0.5f;

    public GameObject debugWorld;
    public GameObject settingsMenu;
    public Slider widthSlider;
    public Slider heightSlider;

    private DebugView view;
    private RectTransform viewRect;
    private float lastSavedWidth;
    private float lastSavedHeight;
    private float nextWidthSaveTime;
    private float nextHeightSaveTime;
    private bool hasSavedWidth;
    private bool hasSavedHeight;

    void Start()
    {
        view = Find(Networking.LocalPlayer);
        if (view != null)
        {
            view.gameObject.SetActive(false);
            settingsMenu.SetActive(false);
            debugWorld.SetActive(false);
        }
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        if (view != null)
        {
            Debug.Log("Debug view found and hidden on start.", this);
            if (PlayerData.TryGetFloat(player, "DebugViewWidth", out float savedWidth))
            {
                widthSlider.value = savedWidth;
                Debug.Log($"Restored saved debug view width: {savedWidth}", this);
            }

            if (PlayerData.TryGetFloat(player, "DebugViewHeight", out float savedHeight))
            {
                heightSlider.value = savedHeight;
                Debug.Log($"Restored saved debug view height: {savedHeight}", this);
            }
        }
    }

    void Interact()
    {
        if (view == null)
        {
            view = Find(Networking.LocalPlayer);
        }
        if (view != null)
        {
            SetViewWidth();
            SetViewHeight();
            viewRect = view.GetComponent<RectTransform>();
            view.gameObject.SetActive(!view.gameObject.activeSelf);
            if (settingsMenu != null)
            {
                settingsMenu.SetActive(view.gameObject.activeSelf);
            }

            if (debugWorld != null)
            {
                debugWorld.SetActive(view.gameObject.activeSelf);
            }
        }
    }

    public void SetViewWidth()
    {
        if (viewRect != null)
        {
            float width = widthSlider.value;
            viewRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);

            if (Time.time < nextWidthSaveTime) return;
            if (hasSavedWidth && Mathf.Abs(width - lastSavedWidth) < saveMinDelta) return;

            PlayerData.SetFloat("DebugViewWidth", width);
            lastSavedWidth = width;
            hasSavedWidth = true;
            nextWidthSaveTime = Time.time + saveIntervalSeconds;
        }
    }

    public void SetViewHeight()
    {
        if (viewRect != null)
        {
            float height = heightSlider.value;
            viewRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            if (Time.time < nextHeightSaveTime) return;
            if (hasSavedHeight && Mathf.Abs(height - lastSavedHeight) < saveMinDelta) return;

            PlayerData.SetFloat("DebugViewHeight", height);
            lastSavedHeight = height;
            hasSavedHeight = true;
            nextHeightSaveTime = Time.time + saveIntervalSeconds;
        }
    }

    private DebugView Find(VRCPlayerApi player)
    {
        var objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            DebugView foundScript = objects[i].GetComponentInChildren<DebugView>();
            if (Utilities.IsValid(foundScript)) return foundScript;
        }
        return null;
    }
}
