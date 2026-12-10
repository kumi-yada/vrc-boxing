
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A pair of gloves placed in the room. Clicking it equips `skinIndex` on the
// local player's PlayerGloves (clicking again while wearing that skin takes
// them off). Place one rack per skin, each with its own skinIndex.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BoxGloves : UdonSharpBehaviour
{
    public PlayerGloves playerGloves;

    [Tooltip("Index into PlayerGloves.leftSkins/rightSkins that this rack equips.")]
    public int skinIndex = 0;

    public override void Interact()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (local == null || playerGloves == null)
            return;

        Component found = local.FindComponentInPlayerObjects(playerGloves);
        if (found == null)
            return;

        ((PlayerGloves)found).ToggleSkin(skinIndex);
    }
}
