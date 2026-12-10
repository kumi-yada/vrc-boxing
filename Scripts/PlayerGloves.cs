using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Per-player glove state (lives on a VRCPlayerObject, so every player owns one).
// leftGlove/rightGlove are the hand followers (GloveFollow); each follower holds
// one child mesh per skin. leftSkins[i]/rightSkins[i] are the meshes for skin i —
// add a new skin by adding a child under both followers and appending it to both
// arrays, then point a BoxGloves rack at that index.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class PlayerGloves : UdonSharpBehaviour
{
    public const int NoSkin = -1;

    public GameObject leftGlove;
    public GameObject rightGlove;

    [Tooltip("Mesh root for each skin under the left follower. Index = skin id.")]
    public GameObject[] leftSkins;
    [Tooltip("Mesh root for each skin under the right follower. Index = skin id.")]
    public GameObject[] rightSkins;

    [UdonSynced]
    private int equippedSkin = NoSkin;

    void Start()
    {
        if (Networking.LocalPlayer != null && Networking.IsOwner(gameObject))
        {
            Networking.SetOwner(Networking.LocalPlayer, leftGlove);
            Networking.SetOwner(Networking.LocalPlayer, rightGlove);
        }

        ApplySkin();
    }

    public int GetEquippedSkin()
    {
        return equippedSkin;
    }

    public bool IsEquipped()
    {
        return equippedSkin != NoSkin;
    }

    // Equips `skin`, or takes the gloves off if that skin is already on.
    public void ToggleSkin(int skin)
    {
        SetSkin(equippedSkin == skin ? NoSkin : skin);
    }

    public void Unequip()
    {
        SetSkin(NoSkin);
    }

    public void SetSkin(int skin)
    {
        if (!Networking.IsOwner(gameObject))
            return;

        if (skin < NoSkin || skin >= SkinCount())
            skin = NoSkin;
        if (skin == equippedSkin)
            return;

        equippedSkin = skin;
        ApplySkin();
        RequestSerialization();
    }

    public override void OnDeserialization()
    {
        ApplySkin();
    }

    // With no skin arrays wired, the followers themselves are the single skin 0.
    private int SkinCount()
    {
        int left = leftSkins == null ? 0 : leftSkins.Length;
        int right = rightSkins == null ? 0 : rightSkins.Length;
        int count = Mathf.Max(left, right);
        return count == 0 ? 1 : count;
    }

    private void ApplySkin()
    {
        // editor preview (no VRChat client): show skin 0 so the meshes can be posed
        int skin = Networking.LocalPlayer == null ? 0 : equippedSkin;
        bool show = skin != NoSkin;

        ShowSkin(leftSkins, skin);
        ShowSkin(rightSkins, skin);
        if (leftGlove != null) leftGlove.SetActive(show);
        if (rightGlove != null) rightGlove.SetActive(show);
    }

    private void ShowSkin(GameObject[] skins, int skin)
    {
        if (skins == null)
            return;
        for (int i = 0; i < skins.Length; i++)
            if (skins[i] != null)
                skins[i].SetActive(i == skin);
    }
}
