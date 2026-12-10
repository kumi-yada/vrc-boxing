
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A pair of gloves placed in the room. Clicking it equips `skinIndex` on the
// local player's PlayerGloves (clicking again while wearing that skin takes
// them off). Place one rack per skin, each with its own skinIndex.
// While the local player wears this rack's skin, the rack shows it as taken:
// displayModel is hidden, wornIndicator is shown and the interact text changes.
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

    private PlayerGloves localGloves;
    private bool retryPending;

    void Start()
    {
        OnWornSkinChanged(PlayerGloves.NoSkin);
        FindLocalGloves();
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
        if (local == null || playerGloves == null)
            return;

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
