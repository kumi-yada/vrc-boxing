using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Per-place tutorials: one short hologram card per place, shown the first time the player gets there and never again once
// the player has closed it with its CLOSE pad (PlayerData "Tutorial.Place.<id>"). Leaving the place only hides the card,
// so it comes back the next time they get there.
//  - Punching bags and the boxing ring: entering one of the place's zones (boxes, see zoneBoxes) opens the card in front of
//    the head; it tags along, re-centring once the player looks away, so it can still be pressed or clicked.
//  - Station modes: picking a mode whose card hasn't been closed yet (StationModeSelector calls ShowStationMode) opens it at
//    the station, beside the dummy, fixed in place; it hides when the player steps out of the play area.
//  - The hand menu has no card; MenuHint points at the menu until it has been opened once, under PLACE_MENU's key.
// Every place's text can be read again in the hand menu's Guide tab (ExcerciseUI uses TitleKey / BodyKey).
// The close pad is pressed by either index fingertip in VR, clicked with the pointer on desktop. Fully local.
[AddComponentMenu("HomeGym/Tutorial Guide")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class TutorialGuide : UdonSharpBehaviour
{
    public const string ObjectName = "TutorialGuide";

    // Guide tab order. The station modes follow StationModeSelector's (and PlayerProgress MODE_*) order.
    public const int PLACE_BAGS = 0;
    public const int PLACE_REACTION = 1;
    public const int PLACE_COMBO = 2;
    public const int PLACE_DODGE = 3;
    public const int PLACE_RING = 4;
    public const int PLACE_MENU = 5;
    public const int PLACE_COUNT = 6;

    public static string PlaceId(int place)
    {
        switch (place)
        {
            case PLACE_BAGS: return "bags";
            case PLACE_REACTION: return "reaction";
            case PLACE_COMBO: return "combo";
            case PLACE_DODGE: return "dodge";
            case PLACE_RING: return "ring";
            default: return "menu";
        }
    }

    public static string TitleKey(int place)
    {
        return "tutorial." + PlaceId(place) + ".title";
    }

    // The hand menu opens differently on desktop, so it has a second text.
    public static string BodyKey(int place, bool vr)
    {
        if (place == PLACE_MENU && !vr) return "tutorial.menudesktop.body";
        return "tutorial." + PlaceId(place) + ".body";
    }

    public static string SeenKey(int place)
    {
        return "Tutorial.Place." + PlaceId(place);
    }

    public static int StationModePlace(int mode)
    {
        return PLACE_REACTION + mode;
    }

    [Header("Card")]
    [Tooltip("Child holding the whole card, pivot at its centre; hidden while closed. Its buttons face the player along -z.")]
    [SerializeField] private Transform deck;
    [SerializeField] private LocalizedText titleText;
    [SerializeField] private LocalizedText bodyText;
    [SerializeField] private MenuPad closePad;
    [SerializeField] private AudioSource clickSound;
    [SerializeField] private AudioClip openClip;

    [Header("Zones (parallel arrays)")]
    [Tooltip("Boxes on the floor: the player is inside one when their feet are within its local XZ square of side 1 (so the box's scale is its size).")]
    [SerializeField] private Transform[] zoneBoxes;
    [Tooltip("PLACE_* per zone box. A place may have several boxes.")]
    [SerializeField] private int[] zonePlaces;

    [Header("In front of the head")]
    [SerializeField] private float distance = 0.8f;
    [SerializeField] private float desktopDistance = 1.1f;
    [SerializeField] private float drop = 0.12f;
    [Tooltip("Degrees the view may turn away from the card before it glides back in front.")]
    [SerializeField] private float followAngle = 28f;
    [SerializeField] private float followSpeed = 4f;

    [Header("At a station (station space: the player stands at the origin facing +z)")]
    [Tooltip("Beside the dummy, off to the right, so it doesn't cover the game.")]
    [SerializeField] private Vector3 stationOffset = new Vector3(0.62f, 1.5f, 0.85f);

    [Header("Fingertip")]
    [SerializeField] private float fingerRadius = 0.008f;
    [SerializeField] private float fingerTipExtension = 0.018f;

    private bool _restored;
    private bool[] _seen = new bool[PLACE_COUNT];
    private bool[] _inside = new bool[PLACE_COUNT];
    private bool[] _nowInside = new bool[PLACE_COUNT];

    private int _shown = -1;
    private bool _follow;
    private bool _recentring;
    private bool _targetValid;
    private StationPlayArea _stationArea;
    private Vector3 _anchorPos;
    private Quaternion _anchorRot = Quaternion.identity;

    void Start()
    {
        if (deck != null) deck.gameObject.SetActive(false);
    }

    public bool IsSeen(int place)
    {
        return place >= 0 && place < PLACE_COUNT && _seen[place];
    }

    public bool IsRestored()
    {
        return _restored;
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        for (int p = 0; p < PLACE_COUNT; p++)
        {
            bool seen;
            if (PlayerData.TryGetBool(player, SeenKey(p), out seen) && seen) _seen[p] = true;
            // Closed before the data arrived: remember it now.
            else if (_seen[p]) PlayerData.SetBool(SeenKey(p), true);
        }
        _restored = true;
    }

    // Counts a place as done without showing its card; the hand menu calls it for PLACE_MENU when it first opens.
    public void MarkSeen(int place)
    {
        if (place < 0 || place >= PLACE_COUNT || _seen[place]) return;
        _seen[place] = true;
        // Writing before restore would be overwritten by the restored data anyway; OnPlayerRestored writes it then.
        if (_restored) PlayerData.SetBool(SeenKey(place), true);
    }

    // Called by a station when a mode is picked and its game is starting.
    public void ShowStationMode(int mode, StationPlayArea area, Transform station)
    {
        int place = StationModePlace(mode);
        if (!_restored || IsSeen(place) || station == null || deck == null || place > PLACE_DODGE) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;

        Vector3 pos = station.TransformPoint(stationOffset);
        Vector3 eye = station.TransformPoint(new Vector3(0f, StationPlayArea.PLAY_EYE_HEIGHT, 0f));
        Vector3 away = pos - eye;
        away.y = 0f;
        if (away.sqrMagnitude < 0.0001f) away = station.forward;
        Show(place, false, area);
        _anchorPos = pos;
        _anchorRot = Quaternion.LookRotation(away.normalized, Vector3.up);
        deck.SetPositionAndRotation(_anchorPos, _anchorRot);
    }

    // Hides the card without counting it as seen.
    public void Hide()
    {
        if (_shown < 0) return;
        _shown = -1;
        _stationArea = null;
        if (deck != null) deck.gameObject.SetActive(false);
    }

    public void _OnClose()
    {
        if (clickSound != null) clickSound.Play();
        // Only closing it by hand counts as seen.
        MarkSeen(_shown);
        Hide();
    }

    private void Show(int place, bool follow, StationPlayArea area)
    {
        if (deck == null) return;
        // Only one card at a time; the one it replaces isn't counted as seen.
        if (_shown >= 0 && _shown != place) Hide();
        _shown = place;
        _follow = follow;
        _recentring = false;
        _stationArea = area;
        bool vr = Networking.LocalPlayer.IsUserInVR();
        if (titleText != null) titleText.SetKey(TitleKey(place));
        if (bodyText != null) bodyText.SetKey(BodyKey(place, vr));
        if (closePad != null) closePad.ResetPress();
        deck.gameObject.SetActive(true);
        if (clickSound != null && openClip != null) clickSound.PlayOneShot(openClip);
    }

    // ── Zones ────────────────────────────────────────────────────────

    void Update()
    {
        if (!_restored) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;

        if (zoneBoxes != null && zonePlaces != null)
        {
            for (int p = 0; p < PLACE_COUNT; p++) _nowInside[p] = false;
            Vector3 feet = player.GetPosition();
            int count = Mathf.Min(zoneBoxes.Length, zonePlaces.Length);
            for (int i = 0; i < count; i++)
            {
                int place = zonePlaces[i];
                Transform box = zoneBoxes[i];
                if (box == null || place < 0 || place >= PLACE_COUNT || _nowInside[place]) continue;
                Vector3 local = box.InverseTransformPoint(feet);
                if (Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.z) <= 0.5f) _nowInside[place] = true;
            }
            for (int p = 0; p < PLACE_COUNT; p++)
            {
                bool now = _nowInside[p];
                if (now == _inside[p]) continue;
                _inside[p] = now;
                if (now && !_seen[p]) ShowFollowing(p, player);
                else if (!now && _shown == p) Hide();
            }
        }

        if (_shown >= 0 && _stationArea != null && !_stationArea.IsInside()) Hide();
    }

    private void ShowFollowing(int place, VRCPlayerApi player)
    {
        Show(place, true, null);
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 target = FollowTarget(player, head);
        if (!_targetValid) target = head.position + player.GetRotation() * Vector3.forward * distance;
        _anchorPos = target;
        _anchorRot = Facing(target, head.position);
        deck.SetPositionAndRotation(_anchorPos, _anchorRot);
    }

    // ── Placement and input ──────────────────────────────────────────

    public override void PostLateUpdate()
    {
        if (_shown < 0 || deck == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        float dt = Time.deltaTime;

        if (_follow) Follow(player, dt);

        // Desktop avatars' hands don't follow the player's intent, so only the mouse presses the pad there.
        if (!player.IsUserInVR() || closePad == null || !closePad.gameObject.activeInHierarchy) return;
        Vector3 leftTip = GetFingertip(player, false);
        Vector3 rightTip = GetFingertip(player, true);
        if (closePad.Probe(leftTip, rightTip, fingerRadius, dt))
        {
            closePad.Flash();
            player.PlayHapticEventInHand(closePad.pressedByRight ? VRC_Pickup.PickupHand.Right : VRC_Pickup.PickupHand.Left, 0.06f, 0.7f, 180f);
            _OnClose();
        }
    }

    // Stays put while the player reads or reaches for it; once the view turns too far away (or the player walks off),
    // it glides back in front of the head.
    private void Follow(VRCPlayerApi player, float dt)
    {
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 target = FollowTarget(player, head);
        if (!_targetValid) return;

        Vector3 toCard = _anchorPos - head.position;
        Vector3 toTarget = target - head.position;
        toCard.y = 0f;
        toTarget.y = 0f;
        float angle = Vector3.Angle(toCard, toTarget);
        float range = player.IsUserInVR() ? distance : desktopDistance;
        float drift = Mathf.Abs(toCard.magnitude - range);
        if (!_recentring && (angle > followAngle || drift > range * 0.6f)) _recentring = true;
        if (_recentring)
        {
            _anchorPos = Vector3.Lerp(_anchorPos, target, 1f - Mathf.Exp(-followSpeed * dt));
            if (Vector3.Distance(_anchorPos, target) < 0.02f) _recentring = false;
        }
        else
        {
            // Keep the height with the head, so crouching or standing up doesn't leave the card behind.
            _anchorPos.y = Mathf.Lerp(_anchorPos.y, target.y, 1f - Mathf.Exp(-followSpeed * dt));
        }
        _anchorRot = Facing(_anchorPos, head.position);
        deck.SetPositionAndRotation(_anchorPos, _anchorRot);
    }

    // Level with the view direction (ignoring head pitch), a little below the eyes. Sets _targetValid.
    private Vector3 FollowTarget(VRCPlayerApi player, VRCPlayerApi.TrackingData head)
    {
        Vector3 forward = head.rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = head.rotation * Vector3.up;
        forward.y = 0f;
        _targetValid = forward.sqrMagnitude >= 0.0001f;
        if (!_targetValid) return Vector3.zero;
        forward.Normalize();
        return head.position + forward * (player.IsUserInVR() ? distance : desktopDistance) + Vector3.down * drop;
    }

    // The card's buttons face the player along -z, so it looks along the direction away from the head.
    private Quaternion Facing(Vector3 position, Vector3 headPosition)
    {
        Vector3 away = position - headPosition;
        if (away.sqrMagnitude < 0.0001f) return deck.rotation;
        return Quaternion.LookRotation(away, Vector3.up);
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
