using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Per-player glove state (lives on a VRCPlayerObject, so every player owns one).
// leftGlove/rightGlove are the hand followers (GloveFollow). Every direct child of
// a follower is one skin, numbered by hierarchy order: child i of GloveL and child i
// of GloveR together are skin i. To add a skin, add a mesh as the next child under
// both followers, then point a BoxGloves rack at that index.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class PlayerGloves : UdonSharpBehaviour
{
    public const int NoSkin = -1;

    public GameObject leftGlove;
    public GameObject rightGlove;

    private GameObject[] leftSkins;
    private GameObject[] rightSkins;

    [UdonSynced]
    private int equippedSkin = NoSkin;

    // BoxGloves racks in the room that show the local player's worn skin.
    // Only ever filled on the local player's own instance.
    private BoxGloves[] racks = new BoxGloves[4];
    private int rackCount = 0;

    void Start()
    {
        leftSkins = CollectSkins(leftGlove);
        rightSkins = CollectSkins(rightGlove);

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

    // Called by each BoxGloves rack once it finds the local player's gloves.
    public void RegisterRack(BoxGloves rack)
    {
        if (rack == null)
            return;
        for (int i = 0; i < rackCount; i++)
            if (racks[i] == rack) return;
        if (rackCount >= racks.Length)
        {
            BoxGloves[] grown = new BoxGloves[racks.Length * 2];
            for (int i = 0; i < rackCount; i++) grown[i] = racks[i];
            racks = grown;
        }
        racks[rackCount++] = rack;
        rack.OnWornSkinChanged(equippedSkin);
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

    private GameObject[] CollectSkins(GameObject follower)
    {
        if (follower == null)
            return new GameObject[0];
        Transform t = follower.transform;
        GameObject[] skins = new GameObject[t.childCount];
        for (int i = 0; i < skins.Length; i++)
            skins[i] = t.GetChild(i).gameObject;
        return skins;
    }

    // A follower with no children is itself the single skin 0.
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

        for (int i = 0; i < rackCount; i++)
            if (racks[i] != null)
                racks[i].OnWornSkinChanged(equippedSkin);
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
