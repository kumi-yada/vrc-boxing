using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A player's level and title floating above their head. Lives on a VRCPlayerObject, so every player owns one and
// everyone has a copy of each. The owner's PlayerProgress pushes the level in with SetLevel (on restore and on every
// level-up); it is synced to everyone else, late joiners included. Each client positions the tag over the owner's
// head and turns it to face the local viewer; the owner's own tag stays hidden. When the synced level goes up
// (not on the first value a client sees) the burst plays at the owner, with the burst sound for everyone but the
// owner, who already hears the level-up popup.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class PlayerLevelTag : UdonSharpBehaviour
{
    [Header("Wiring")]
    public GameObject display;          // the floating label; hidden until a level is known
    public TMP_Text label;
    public ParticleSystem burst;        // world-space, not playing on awake
    public AudioSource burstAudio;      // optional, on the burst

    [Header("Placement")]
    [Tooltip("Height of the label above the owner's head (m).")]
    public float headOffset = 0.4f;
    [Tooltip("The label is hidden for viewers further away than this (m).")]
    public float maxViewDistance = 15f;

    [UdonSynced] private int level;

    private int shownLevel;
    private VRCPlayerApi owner;
    private bool ownerIsLocal;

    private void Start()
    {
        RefreshOwner();
        Apply();
    }

    // Owner only: set the level everyone sees.
    public void SetLevel(int newLevel)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (newLevel == level && shownLevel == newLevel) return;
        level = newLevel;
        RequestSerialization();
        Apply();
    }

    public int GetLevel() { return shownLevel; }

    public override void OnDeserialization()
    {
        Apply();
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        RefreshOwner();
        Apply();
    }

    private void RefreshOwner()
    {
        owner = Networking.GetOwner(gameObject);
        ownerIsLocal = Utilities.IsValid(owner) && owner.isLocal;
    }

    private void Apply()
    {
        if (shownLevel > 0 && level > shownLevel) PlayBurst();
        shownLevel = level;
        if (label != null && level > 0)
        {
            label.text = "LV " + level + "\n<size=60%>" + PlayerProgress.TitleForLevel(level).ToUpper() + "</size>";
        }
        if (display != null) display.SetActive(level > 0 && !ownerIsLocal);
    }

    private void PlayBurst()
    {
        if (burst == null || !Utilities.IsValid(owner)) return;
        burst.transform.position = owner.GetPosition() + Vector3.up;
        burst.Play();
        if (burstAudio != null && !ownerIsLocal) burstAudio.Play();
    }

    public override void PostLateUpdate()
    {
        if (display == null || !display.activeSelf) return;
        if (!Utilities.IsValid(owner))
        {
            RefreshOwner();
            return;
        }
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;

        Vector3 head = owner.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 viewer = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Transform t = display.transform;
        t.position = head + Vector3.up * headOffset;

        Vector3 toViewer = viewer - t.position;
        bool visible = toViewer.sqrMagnitude <= maxViewDistance * maxViewDistance;
        if (label != null && label.enabled != visible) label.enabled = visible;
        if (!visible) return;
        toViewer.y = 0f;
        // text reads front-on when the transform's forward points away from the viewer
        if (toViewer.sqrMagnitude > 0.0001f) t.rotation = Quaternion.LookRotation(-toViewer);
    }
}
