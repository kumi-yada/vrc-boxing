using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// Points new players at the hand menu until they have opened it once (PlayerData ExcerciseUI.KEY_MENU_OPENED; ExcerciseUI
// writes it and calls MarkOpened on the first open, which also shows the menu's Guide tab).
//  - VR: "OPEN MENU" with an arrow pointing down at the right controller, floating just above it and turned to the head.
//    The arrow bobs down towards the controller and hides once the controller is in the middle of the view.
//    While the controller is outside the middle of the view, an arrow at the edge of the view points towards it.
//  - Desktop: "PRESS B FOR MENU" in the bottom right of the view.
// The hint canvases are drawn on top of the world. Fully local.
[AddComponentMenu("HomeGym/Menu Hint")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenuHint : UdonSharpBehaviour
{
    public const string ObjectName = "MenuHint";

    [Tooltip("Seconds after the player's data is loaded before the hint shows up, so it doesn't land on a loading screen.")]
    [SerializeField] private float startDelay = 3f;

    [Header("VR")]
    [Tooltip("Label with an arrow pointing down at its bottom edge, pivot at the arrow tip. Faces the player along -z.")]
    [SerializeField] private Transform controllerHint;
    [SerializeField] private Vector3 controllerOffset = new Vector3(0f, 0.05f, 0f);
    [Tooltip("Parts of the controller hint's down arrow. Bobbed down towards the controller, hidden while it is looked at.")]
    [SerializeField] private Transform[] controllerArrows;
    [Tooltip("How far the controller arrow bobs down, in the hint's local units.")]
    [SerializeField] private float controllerBob = 8f;
    [Tooltip("Arrow pointing along its local +y. Kept at the edge of the view, turned towards the controller.")]
    [SerializeField] private Transform edgeArrow;
    [Tooltip("Degrees off the view centre beyond which the controller counts as not being looked at.")]
    [SerializeField] private float lookCone = 22f;
    [SerializeField] private float edgeDistance = 0.5f;
    [SerializeField] private float edgeRadius = 0.2f;
    [SerializeField] private float edgeBob = 0.012f;

    [Header("Desktop")]
    [SerializeField] private Transform desktopHint;
    [Tooltip("Head space position of the desktop hint: right and down of the view centre.")]
    [SerializeField] private Vector3 desktopOffset = new Vector3(0.3f, -0.2f, 0.5f);

    private float _readyAt = -1f;
    private bool _restored;
    private bool _opened;
    private Vector3[] _arrowRest;

    void Start()
    {
        int arrowCount = controllerArrows != null ? controllerArrows.Length : 0;
        _arrowRest = new Vector3[arrowCount];
        for (int i = 0; i < arrowCount; i++)
            if (controllerArrows[i] != null) _arrowRest[i] = controllerArrows[i].localPosition;

        SetVisible(controllerHint, false);
        SetVisible(edgeArrow, false);
        SetVisible(desktopHint, false);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        bool opened;
        if (PlayerData.TryGetBool(player, ExcerciseUI.KEY_MENU_OPENED, out opened) && opened) _opened = true;
        _restored = true;
        _readyAt = Time.time + startDelay;
    }

    public void MarkOpened()
    {
        _opened = true;
    }

    public override void PostLateUpdate()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;

        if (_opened || !_restored || Time.time < _readyAt)
        {
            SetVisible(controllerHint, false);
            SetVisible(edgeArrow, false);
            SetVisible(desktopHint, false);
            // Once opened, the hint is done for good.
            if (_opened) enabled = false;
            return;
        }

        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        if (player.IsUserInVR())
        {
            SetVisible(desktopHint, false);
            UpdateVr(player, head);
        }
        else
        {
            SetVisible(controllerHint, false);
            SetVisible(edgeArrow, false);
            UpdateDesktop(head);
        }
    }

    private void UpdateVr(VRCPlayerApi player, VRCPlayerApi.TrackingData head)
    {
        Vector3 hand = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        Vector3 local = Quaternion.Inverse(head.rotation) * (hand - head.position);
        bool lookedAt = Vector3.Angle(Vector3.forward, local) <= lookCone;

        if (controllerHint != null)
        {
            Vector3 pos = hand + controllerOffset;
            Vector3 away = pos - head.position;
            if (away.sqrMagnitude > 0.0001f)
                controllerHint.SetPositionAndRotation(pos, Quaternion.LookRotation(away, Vector3.up));
            SetVisible(controllerHint, true);
            UpdateControllerArrows(!lookedAt);
        }

        if (edgeArrow == null) return;
        if (lookedAt)
        {
            SetVisible(edgeArrow, false);
            return;
        }

        // Direction across the view towards the controller; straight behind the head counts as down.
        Vector2 across = new Vector2(local.x, local.y);
        if (across.sqrMagnitude < 0.000001f) across = Vector2.down;
        across.Normalize();
        float bob = edgeBob * (0.5f + 0.5f * Mathf.Sin(Time.time * 6f));
        Vector3 offset = new Vector3(across.x, across.y, 0f) * (edgeRadius + bob) + Vector3.forward * edgeDistance;
        float roll = Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg - 90f;
        edgeArrow.SetPositionAndRotation(head.position + head.rotation * offset,
            head.rotation * Quaternion.LookRotation(offset) * Quaternion.Euler(0f, 0f, roll));
        SetVisible(edgeArrow, true);
    }

    // Bobs the arrow parts down along the arrow direction (towards the controller) and back.
    private void UpdateControllerArrows(bool visible)
    {
        if (controllerArrows == null) return;
        float bob = controllerBob * (0.5f - 0.5f * Mathf.Cos(Time.time * 6f));
        for (int i = 0; i < controllerArrows.Length; i++)
        {
            Transform arrow = controllerArrows[i];
            if (arrow == null) continue;
            SetVisible(arrow, visible);
            if (visible) arrow.localPosition = _arrowRest[i] + Vector3.down * bob;
        }
    }

    private void UpdateDesktop(VRCPlayerApi.TrackingData head)
    {
        if (desktopHint == null) return;
        desktopHint.SetPositionAndRotation(head.position + head.rotation * desktopOffset,
            head.rotation * Quaternion.LookRotation(desktopOffset));
        SetVisible(desktopHint, true);
    }

    private void SetVisible(Transform t, bool visible)
    {
        if (t != null && t.gameObject.activeSelf != visible) t.gameObject.SetActive(visible);
    }
}
