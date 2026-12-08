using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The tutorial: a hologram panel. It opens on its own the first time the player visits (PlayerData "Tutorial.Seen"),
// always at the fixed spot in front of the world's initial spawn (the spawnAnchor), wherever the player has moved or
// looks by then. From the hand menu's Settings tab (ExcerciseUI calls Open) it opens in front of the player instead,
// and closes itself when the player walks off.
// It can be closed at any time; closing is never required. Pages are text only: a title key and a body key per page, resolved by LocalizedText.
// Pages for VR-only features are skipped for desktop players, who get a page about what they can do instead.
// Buttons are MenuPads: pressed by either index fingertip in VR, clicked with the mouse (UI pointer) on desktop.
// Fully local.
[AddComponentMenu("HomeGym/Tutorial Panel")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class TutorialPanel : UdonSharpBehaviour
{
    public const string KEY_SEEN = "Tutorial.Seen";

    public const int AUDIENCE_ALL = 0;
    public const int AUDIENCE_VR = 1;
    public const int AUDIENCE_DESKTOP = 2;

    [Header("Pages (parallel arrays)")]
    [SerializeField] private string[] pageTitleKeys;
    [SerializeField] private string[] pageBodyKeys;
    [Tooltip("AUDIENCE_ALL, AUDIENCE_VR or AUDIENCE_DESKTOP per page.")]
    [SerializeField] private int[] pageAudience;

    [Header("Panel")]
    [Tooltip("Child holding the whole panel; hidden while closed.")]
    [SerializeField] private Transform deck;
    [SerializeField] private LocalizedText titleText;
    [SerializeField] private LocalizedText bodyText;
    [SerializeField] private TextMeshProUGUI pageLabel;
    [SerializeField] private MenuPad backPad;
    [SerializeField] private MenuPad nextPad;
    [SerializeField] private MenuPad closePad;

    [Header("Placement")]
    [Tooltip("Where the first-visit panel opens: in front of the initial spawn, facing it (the panel's +z points away from the viewer).")]
    [SerializeField] private Transform spawnAnchor;
    [SerializeField] private float distance = 0.9f;
    [SerializeField] private float desktopDistance = 1.2f;
    [SerializeField] private float drop = 0.05f;
    [Tooltip("The panel closes once the head is this far from where it opened.")]
    [SerializeField] private float autoCloseDistance = 3f;

    [Header("Fingertip")]
    [SerializeField] private float fingerRadius = 0.008f;
    [SerializeField] private float fingerTipExtension = 0.018f;

    [Header("Audio")]
    [SerializeField] private AudioSource clickSound;

    private bool _open;
    private int _page;
    private bool _restored;
    private bool _seen;
    private bool _fixedPlacement;
    private Vector3 _anchor;
    private Quaternion _anchorRot = Quaternion.identity;

    void Start()
    {
        if (deck != null) deck.gameObject.SetActive(false);
    }

    public bool IsOpen()
    {
        return _open;
    }

    // Opens at the first page that applies to this player, in front of the head.
    public void Open()
    {
        OpenPanel(false);
    }

    // Opens at the spawn anchor, whatever the player is doing.
    public void OpenAtSpawn()
    {
        OpenPanel(spawnAnchor != null);
    }

    private void OpenPanel(bool atSpawn)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || deck == null) return;
        _page = FirstPage();
        _open = true;
        _fixedPlacement = atSpawn;
        if (atSpawn)
        {
            _anchor = spawnAnchor.position;
            deck.SetPositionAndRotation(_anchor, spawnAnchor.rotation);
        }
        else Place(player);
        deck.gameObject.SetActive(true);
        ShowPage();
        MarkSeen();
    }

    public void Close()
    {
        _open = false;
        if (deck != null) deck.gameObject.SetActive(false);
    }

    private void MarkSeen()
    {
        _seen = true;
        // Writing before restore would be overwritten by the restored data anyway.
        if (_restored) PlayerData.SetBool(KEY_SEEN, true);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        _restored = true;
        bool seen;
        if (PlayerData.TryGetBool(player, KEY_SEEN, out seen) && seen)
        {
            _seen = true;
            return;
        }
        if (_seen)
        {
            // Opened by hand before the data arrived: remember it now.
            PlayerData.SetBool(KEY_SEEN, true);
            return;
        }
        if (!_open) OpenAtSpawn();
    }

    // ── Pages ────────────────────────────────────────────────────────

    private bool PageApplies(int page)
    {
        if (pageTitleKeys == null || page < 0 || page >= pageTitleKeys.Length) return false;
        int audience = pageAudience != null && page < pageAudience.Length ? pageAudience[page] : AUDIENCE_ALL;
        bool vr = Networking.LocalPlayer.IsUserInVR();
        if (audience == AUDIENCE_VR) return vr;
        if (audience == AUDIENCE_DESKTOP) return !vr;
        return true;
    }

    private int FirstPage()
    {
        return Step(-1, 1);
    }

    // The next page in `direction` that applies to this player, or `from` itself if there is none.
    private int Step(int from, int direction)
    {
        if (pageTitleKeys == null) return 0;
        for (int p = from + direction; p >= 0 && p < pageTitleKeys.Length; p += direction)
        {
            if (PageApplies(p)) return p;
        }
        return from < 0 ? 0 : from;
    }

    private void ShowPage()
    {
        if (pageTitleKeys == null || _page < 0 || _page >= pageTitleKeys.Length) return;
        if (titleText != null) titleText.SetKey(pageTitleKeys[_page]);
        if (bodyText != null) bodyText.SetKey(pageBodyKeys[_page]);

        int shown = 0;
        int total = 0;
        for (int p = 0; p < pageTitleKeys.Length; p++)
        {
            if (!PageApplies(p)) continue;
            total++;
            if (p <= _page) shown++;
        }
        if (pageLabel != null) pageLabel.text = shown + " / " + total;

        bool hasBack = Step(_page, -1) != _page;
        bool hasNext = Step(_page, 1) != _page;
        if (backPad != null)
        {
            backPad.gameObject.SetActive(hasBack);
            backPad.ResetPress();
        }
        if (nextPad != null)
        {
            nextPad.gameObject.SetActive(hasNext);
            nextPad.ResetPress();
        }
    }

    // ── Pad events (dispatched by OnPadPressed) ──────────────────────

    public void _OnBack()
    {
        _page = Step(_page, -1);
        ShowPage();
    }

    public void _OnNext()
    {
        _page = Step(_page, 1);
        ShowPage();
    }

    public void _OnClose()
    {
        Close();
    }

    // ── Placement and input ──────────────────────────────────────────

    private void Place(VRCPlayerApi player)
    {
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 forward = head.rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = player.GetRotation() * Vector3.forward;
        forward.y = 0f;
        forward.Normalize();
        _anchor = head.position + forward * (player.IsUserInVR() ? distance : desktopDistance) + Vector3.down * drop;
        // The panel's buttons face the player along -z, so it looks along the direction away from the head.
        _anchorRot = Quaternion.LookRotation(_anchor - head.position, Vector3.up);
        deck.SetPositionAndRotation(_anchor, _anchorRot);
    }

    public override void PostLateUpdate()
    {
        if (!_open) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;

        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        if (!_fixedPlacement && (head.position - _anchor).sqrMagnitude > autoCloseDistance * autoCloseDistance)
        {
            Close();
            return;
        }

        // Desktop avatars' hands don't follow the player's intent, so only the mouse presses pads there.
        if (!player.IsUserInVR()) return;

        Vector3 leftTip = GetFingertip(player, false);
        Vector3 rightTip = GetFingertip(player, true);
        float dt = Time.deltaTime;
        MenuPad pressed = null;
        MenuPad[] pads = { backPad, nextPad, closePad };
        for (int i = 0; i < pads.Length; i++)
        {
            MenuPad pad = pads[i];
            if (pad == null || !pad.gameObject.activeInHierarchy) continue;
            if (pad.Probe(leftTip, rightTip, fingerRadius, dt) && pressed == null) pressed = pad;
        }
        if (pressed != null) OnPadPressed(pressed, true, pressed.pressedByRight);
    }

    // Called by a pad's UI Button when the VRChat pointer clicks it.
    public void PointerPress(MenuPad pad)
    {
        if (!_open || pad == null) return;
        pad.Flash();
        OnPadPressed(pad, false, false);
    }

    private void OnPadPressed(MenuPad pad, bool byFinger, bool rightHand)
    {
        if (clickSound != null) clickSound.Play();
        if (byFinger)
        {
            Networking.LocalPlayer.PlayHapticEventInHand(
                rightHand ? VRC_Pickup.PickupHand.Right : VRC_Pickup.PickupHand.Left, 0.06f, 0.7f, 180f);
        }
        SendCustomEvent(pad.eventName);
    }

    private Vector3 GetFingertip(VRCPlayerApi player, bool right)
    {
        Vector3 distal = player.GetBonePosition(right ? HumanBodyBones.RightIndexDistal : HumanBodyBones.LeftIndexDistal);
        if (distal == Vector3.zero)
        {
            VRCPlayerApi.TrackingData hand = player.GetTrackingData(right
                ? VRCPlayerApi.TrackingDataType.RightHand
                : VRCPlayerApi.TrackingDataType.LeftHand);
            return hand.position + hand.rotation * new Vector3(0f, 0f, 0.07f);
        }
        Vector3 middle = player.GetBonePosition(right ? HumanBodyBones.RightIndexIntermediate : HumanBodyBones.LeftIndexIntermediate);
        Vector3 dir = distal - middle;
        if (middle == Vector3.zero || dir.sqrMagnitude < 0.000001f) return distal;
        return distal + dir.normalized * fingerTipExtension;
    }
}
