
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A pair of gloves placed in the room. Clicking it equips `skinIndex` on the
// local player's PlayerGloves (clicking again while wearing that skin takes
// them off). Place one rack per skin, each with its own skinIndex.
// While the local player wears this rack's skin, the rack shows it as taken:
// displayModel is hidden, wornIndicator is shown and the interact text changes.
// The gloves on display float up and down and spin to draw attention.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BoxGloves : UdonSharpBehaviour
{
    public PlayerGloves playerGloves;

    [Tooltip("Skin number this rack equips: the child order under GloveL/GloveR.")]
    public int skinIndex = 0;

    [Header("Worn indicator (all optional)")]
    [Tooltip("Gloves on display; hidden while you are wearing this skin.")]
    public GameObject displayModel;
    [Tooltip("Shown only while you are wearing this skin (e.g. a highlight or tag).")]
    public GameObject wornIndicator;
    public string takeText = "Take Gloves";
    public string returnText = "Return Gloves";

    [Header("Display animation")]
    [Tooltip("Mesh to float and spin. Falls back to displayModel, then to this GameObject (the gloves mesh is its child).")]
    public Transform animatedModel;
    [Tooltip("Float speed multiplier.")]
    public float floatSpeed = 2f;
    [Tooltip("How far up and down the gloves travel, in parent-local units.")]
    public float floatAmount = 0.03f;
    [Tooltip("Spin speed around the vertical axis, in degrees per second.")]
    public float spinSpeed = 45f;

    private PlayerGloves localGloves;
    private bool retryPending;
    private Transform animTransform;
    private Vector3 animStartLocalPos;
    private Quaternion animStartLocalRot;

    void Start()
    {
        if (animatedModel != null) animTransform = animatedModel;
        else if (displayModel != null) animTransform = displayModel.transform;
        else animTransform = transform;
        animStartLocalPos = animTransform.localPosition;
        animStartLocalRot = animTransform.localRotation;

        OnWornSkinChanged(PlayerGloves.NoSkin);
        FindLocalGloves();
    }

    void Update()
    {
        if (animTransform == null || !animTransform.gameObject.activeInHierarchy)
            return;

        float t = Time.time;
        animTransform.localPosition = animStartLocalPos + Vector3.up * (Mathf.Sin(t * floatSpeed) * floatAmount);
        animTransform.localRotation = Quaternion.Euler(0f, t * spinSpeed % 360f, 0f) * animStartLocalRot;
    }

    // The local player's objects may spawn after this Start, so retry until found.
    public void RetryFindLocalGloves()
    {
        retryPending = false;
        FindLocalGloves();
    }

    private void FindLocalGloves()
    {
        if (localGloves != null || retryPending)
            return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (local == null)
            return;
        if (playerGloves == null)
        {
            Debug.LogWarning("[BoxGloves] " + name + ": playerGloves is not assigned, so this rack cannot equip gloves.", this);
            return;
        }

        Component found = local.FindComponentInPlayerObjects(playerGloves);
        if (found == null)
        {
            retryPending = true;
            SendCustomEventDelayedSeconds(nameof(RetryFindLocalGloves), 1f);
            return;
        }

        localGloves = (PlayerGloves)found;
        localGloves.RegisterRack(this);
    }

    public override void Interact()
    {
        FindLocalGloves();
        if (localGloves == null)
            return;

        localGloves.ToggleSkin(skinIndex);
    }

    // Called by the local player's PlayerGloves whenever their worn skin changes.
    public void OnWornSkinChanged(int wornSkin)
    {
        bool worn = wornSkin == skinIndex;
        if (displayModel != null) displayModel.SetActive(!worn);
        if (wornIndicator != null) wornIndicator.SetActive(worn);
        InteractionText = worn ? returnText : takeText;
    }
}
