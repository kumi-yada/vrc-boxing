using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The local player's physical play space inside the boxing ring arena. While capturing, every head and hand position
// the player reaches grows a convex outline on the floor, drawn as holographic walls; Lock() freezes it. After that
// the walls stay faintly visible (lockedColor) and the ones the player's head or hands get close to light up, with a
// warning sound and hand haptics when they get very close.
//
// The outline is kept in the playspace's own frame (TrackingDataType.Origin): this transform follows the origin every
// frame, so the walls stay on the real room's edges even if the player snap-turns. Positions are recorded at the eye
// height the player had when the capture started; if it changes later the walls are scaled with it, because the
// playspace scales with the avatar. Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingRoomBoundary : UdonSharpBehaviour
{
    [Header("Walls")]
    [Tooltip("An inactive quad with the HoloRoomGrid material; one copy is made per outline edge")]
    public Renderer wallTemplate;
    public float wallHeight = 2.2f;
    [Tooltip("Size of one grid cell on the walls (m)")]
    public float wallCellSize = 0.25f;
    [Tooltip("Most corners the outline keeps; smaller corners are dropped first")]
    public int maxCorners = 32;

    [Header("Capture")]
    [Tooltip("A new position only extends the outline once it is this far outside it (m), so tracking jitter adds no corners")]
    public float growThreshold = 0.03f;
    [Tooltip("Corners closer than this to the line through their neighbours are dropped (m)")]
    public float straightenTolerance = 0.02f;
    [Tooltip("The outline only counts as a room (CanLock) from this floor area on (m²)")]
    public float minArea = 1f;
    public Color captureColor = new Color(0.1f, 0.85f, 1f, 0.35f);

    [Header("Warning")]
    [Tooltip("Look of the walls after Lock() while the player is far from them; alpha 0 hides them")]
    public Color lockedColor = new Color(0.1f, 0.85f, 1f, 0.08f);
    [Tooltip("Walls start fading in when the head or a hand gets this close (m)")]
    public float warnDistance = 0.5f;
    [Tooltip("Fully visible, with the warning sound and haptics, from this close (m)")]
    public float dangerDistance = 0.15f;
    public Color warnColor = new Color(1f, 0.55f, 0.1f, 0.6f);
    public Color dangerColor = new Color(1f, 0.2f, 0.25f, 0.9f);
    public SfxSource audioSource;
    [Tooltip("Played whenever the head or a hand comes within the danger distance")]
    public AudioClip warnClip;
    public float hapticInterval = 0.25f;

    private bool capturing;
    private bool locked;
    private float recordedEyeHeight = 1f;

    // the convex outline, counter-clockwise in the origin frame's xz plane (Vector2.y is z)
    private Vector2[] corners;
    private int cornerCount;
    private Vector2[] scratch;
    private Vector2[] sorted;

    private Renderer[] walls;
    private Material[] wallMats;
    private float[] wallLook;
    private bool wallsDirty;

    private bool inDanger;
    private float lastHapticAt;
    private float closest = float.MaxValue;

    void Start()
    {
        int cap = Mathf.Max(maxCorners, 3);
        corners = new Vector2[cap + 4];
        scratch = new Vector2[cap + 4];
        sorted = new Vector2[cap + 4];
        walls = new Renderer[cap + 4];
        wallMats = new Material[cap + 4];
        wallLook = new float[cap + 4];
        if (wallTemplate != null) wallTemplate.gameObject.SetActive(false);
        Clear();
    }

    public bool IsCapturing() { return capturing; }
    public bool IsLocked() { return locked; }
    public int CornerCount() { return cornerCount; }
    // Smallest distance of the head or a hand to the outline (m, in the world); negative when outside it.
    // float.MaxValue while there is no outline.
    public float ClosestDistance() { return closest; }
    public bool InDanger() { return inDanger; }

    public bool CanLock()
    {
        return capturing && cornerCount >= 3 && Area() >= minArea;
    }

    // Floor area of the outline (m², at the recorded eye height).
    public float Area()
    {
        float a = 0f;
        for (int i = 0; i < cornerCount; i++)
        {
            Vector2 p = corners[i];
            Vector2 q = corners[(i + 1) % cornerCount];
            a += p.x * q.y - q.x * p.y;
        }
        return Mathf.Abs(a) * 0.5f;
    }

    // Starts a fresh outline. The player's current eye height is the scale everything is recorded at.
    public void BeginCapture()
    {
        Clear();
        VRCPlayerApi player = Networking.LocalPlayer;
        if (Utilities.IsValid(player)) recordedEyeHeight = Mathf.Max(player.GetAvatarEyeHeightAsMeters(), 0.05f);
        capturing = true;
    }

    public void Lock()
    {
        if (!capturing) return;
        capturing = false;
        locked = true;
        // re-tint every wall in its locked look
        for (int i = 0; i < cornerCount; i++) wallLook[i] = -1f;
    }

    public void Clear()
    {
        capturing = false;
        locked = false;
        cornerCount = 0;
        inDanger = false;
        closest = float.MaxValue;
        if (walls == null) return;
        for (int i = 0; i < walls.Length; i++)
            if (walls[i] != null && walls[i].gameObject.activeSelf) walls[i].gameObject.SetActive(false);
    }

    // The outline in the world: corner i at floor level. Valid for i < CornerCount().
    public Vector3 CornerWorld(int i)
    {
        Vector2 c = corners[Mathf.Clamp(i, 0, Mathf.Max(cornerCount - 1, 0))];
        return transform.TransformPoint(new Vector3(c.x, 0f, c.y));
    }

    public override void PostLateUpdate()
    {
        if (!capturing && !locked) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        FollowOrigin(player);

        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 left = player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand).position;
        Vector3 right = player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand).position;
        Vector2 h = ToLocal(head);
        Vector2 l = ToLocal(left);
        Vector2 r = ToLocal(right);

        if (capturing)
        {
            Grow(h);
            Grow(l);
            Grow(r);
            if (wallsDirty) LayoutWalls();
        }
        UpdateDistances(player, h, l, r);
    }

    // this transform sits on the playspace origin, upright, scaled by how much the avatar grew since the capture
    private void FollowOrigin(VRCPlayerApi player)
    {
        VRCPlayerApi.TrackingData origin = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Origin);
        Vector3 fwd = origin.rotation * Vector3.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        transform.position = origin.position;
        transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
        float scale = Mathf.Max(player.GetAvatarEyeHeightAsMeters(), 0.05f) / recordedEyeHeight;
        transform.localScale = new Vector3(scale, scale, scale);
    }

    private Vector2 ToLocal(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        return new Vector2(p.x, p.z);
    }

    // ---- outline ----

    private void Grow(Vector2 p)
    {
        if (cornerCount >= 3 && SignedDistance(p) > -growThreshold) return;
        if (cornerCount < 3)
        {
            for (int i = 0; i < cornerCount; i++)
                if ((corners[i] - p).sqrMagnitude < growThreshold * growThreshold) return;
        }
        // the hull of the old corners plus the new point is the hull of everything seen so far
        int n = 0;
        for (int i = 0; i < cornerCount; i++) scratch[n++] = corners[i];
        scratch[n++] = p;
        Hull(n);
        Straighten();
        while (cornerCount > Mathf.Max(maxCorners, 3)) DropSmallestCorner();
        wallsDirty = true;
    }

    // Andrew's monotone chain over scratch[0..n), counter-clockwise into corners.
    private void Hull(int n)
    {
        // insertion sort by x, then z; n stays tiny
        for (int i = 0; i < n; i++)
        {
            Vector2 v = scratch[i];
            int j = i - 1;
            while (j >= 0 && (sorted[j].x > v.x || (sorted[j].x == v.x && sorted[j].y > v.y)))
            {
                sorted[j + 1] = sorted[j];
                j--;
            }
            sorted[j + 1] = v;
        }
        if (n < 3)
        {
            for (int i = 0; i < n; i++) corners[i] = sorted[i];
            cornerCount = n;
            return;
        }

        int k = 0;
        for (int i = 0; i < n; i++)
        {
            while (k >= 2 && Cross(scratch[k - 2], scratch[k - 1], sorted[i]) <= 0f) k--;
            scratch[k++] = sorted[i];
        }
        int lower = k + 1;
        for (int i = n - 2; i >= 0; i--)
        {
            while (k >= lower && Cross(scratch[k - 2], scratch[k - 1], sorted[i]) <= 0f) k--;
            scratch[k++] = sorted[i];
        }
        cornerCount = k - 1;
        for (int i = 0; i < cornerCount; i++) corners[i] = scratch[i];
    }

    private float Cross(Vector2 o, Vector2 a, Vector2 b)
    {
        return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
    }

    // drops corners that barely bend the outline, so slow walking along a wall leaves one long wall
    private void Straighten()
    {
        bool changed = true;
        while (changed && cornerCount > 3)
        {
            changed = false;
            for (int i = 0; i < cornerCount && cornerCount > 3; i++)
            {
                if (CornerBend(i) < straightenTolerance)
                {
                    RemoveCorner(i);
                    changed = true;
                    break;
                }
            }
        }
    }

    // how far corner i sticks out from the line through its neighbours
    private float CornerBend(int i)
    {
        Vector2 a = corners[(i + cornerCount - 1) % cornerCount];
        Vector2 b = corners[i];
        Vector2 c = corners[(i + 1) % cornerCount];
        float len = (c - a).magnitude;
        if (len < 0.0001f) return 0f;
        return Mathf.Abs(Cross(a, c, b)) / len;
    }

    private void DropSmallestCorner()
    {
        int best = 0;
        float bestBend = float.MaxValue;
        for (int i = 0; i < cornerCount; i++)
        {
            float bend = CornerBend(i);
            if (bend < bestBend)
            {
                bestBend = bend;
                best = i;
            }
        }
        RemoveCorner(best);
    }

    private void RemoveCorner(int index)
    {
        for (int i = index; i < cornerCount - 1; i++) corners[i] = corners[i + 1];
        cornerCount--;
    }

    // Distance of p to the outline in the recorded frame: positive inside, negative outside (for a convex outline the
    // nearest edge line is the nearest edge from the inside; outside it is a good enough estimate).
    private float SignedDistance(Vector2 p)
    {
        float d = float.MaxValue;
        for (int i = 0; i < cornerCount; i++)
        {
            float e = EdgeLineDistance(i, p);
            if (e < d) d = e;
        }
        return d;
    }

    // distance of p to edge i's line, positive on the inner side (the outline is counter-clockwise)
    private float EdgeLineDistance(int i, Vector2 p)
    {
        Vector2 a = corners[i];
        Vector2 b = corners[(i + 1) % cornerCount];
        float len = (b - a).magnitude;
        if (len < 0.0001f) return float.MaxValue;
        return Cross(a, b, p) / len;
    }

    private float SegmentDistance(int i, Vector2 p)
    {
        Vector2 a = corners[i];
        Vector2 ab = corners[(i + 1) % cornerCount] - a;
        float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return (a + ab * t - p).magnitude;
    }

    // ---- walls ----

    private void LayoutWalls()
    {
        wallsDirty = false;
        if (wallTemplate == null) return;
        int edges = cornerCount >= 3 ? cornerCount : 0;
        for (int i = 0; i < walls.Length; i++)
        {
            if (i >= edges)
            {
                if (walls[i] != null && walls[i].gameObject.activeSelf) walls[i].gameObject.SetActive(false);
                continue;
            }
            if (walls[i] == null) MakeWall(i);
            Vector2 a = corners[i];
            Vector2 b = corners[(i + 1) % cornerCount];
            Vector2 d = b - a;
            float length = d.magnitude;
            Vector2 mid = (a + b) * 0.5f;
            // a quad shows its face towards -Z, so +Z points out of the room and the player inside sees it
            Vector3 outward = new Vector3(d.y, 0f, -d.x);
            Transform t = walls[i].transform;
            t.localPosition = new Vector3(mid.x, wallHeight * 0.5f, mid.y);
            t.localRotation = outward.sqrMagnitude > 0.000001f ? Quaternion.LookRotation(outward, Vector3.up) : Quaternion.identity;
            t.localScale = new Vector3(Mathf.Max(length, 0.001f), wallHeight, 1f);
            wallMats[i].SetVector("_Cells", new Vector4(Mathf.Max(1f, length / wallCellSize), Mathf.Max(1f, wallHeight / wallCellSize), 0f, 0f));
            wallLook[i] = -1f;
            if (!walls[i].gameObject.activeSelf) walls[i].gameObject.SetActive(true);
        }
    }

    private void MakeWall(int i)
    {
        GameObject copy = Object.Instantiate(wallTemplate.gameObject);
        copy.name = "Wall" + i;
        copy.transform.SetParent(transform, false);
        walls[i] = copy.GetComponent<Renderer>();
        wallMats[i] = walls[i].material;
        wallLook[i] = -1f;
    }

    // look: 0 = locked and far (lockedColor), 1 = fully in warnColor, 2 = danger; while capturing every wall shows captureColor
    private void SetWallLook(int i, float look)
    {
        if (walls[i] == null || Mathf.Abs(wallLook[i] - look) < 0.01f) return;
        wallLook[i] = look;
        bool visible = capturing || look > 0f || lockedColor.a > 0f;
        if (walls[i].gameObject.activeSelf != visible) walls[i].gameObject.SetActive(visible);
        if (!visible) return;
        Color c;
        if (capturing) c = captureColor;
        else if (look <= 1f) c = Color.Lerp(lockedColor, warnColor, look);
        else c = Color.Lerp(warnColor, dangerColor, look - 1f);
        wallMats[i].color = c;
    }

    private void UpdateDistances(VRCPlayerApi player, Vector2 h, Vector2 l, Vector2 r)
    {
        if (cornerCount < 3)
        {
            closest = float.MaxValue;
            inDanger = false;
            return;
        }
        // the frame is scaled by the avatar's growth since the capture; distances are reported in the world
        float scale = transform.localScale.x;
        closest = Mathf.Min(SignedDistance(h), Mathf.Min(SignedDistance(l), SignedDistance(r))) * scale;

        float warn = Mathf.Max(warnDistance, dangerDistance + 0.01f);
        for (int i = 0; i < cornerCount; i++)
        {
            if (capturing)
            {
                SetWallLook(i, 1f);
                continue;
            }
            float d = Mathf.Min(SegmentDistance(i, h), Mathf.Min(SegmentDistance(i, l), SegmentDistance(i, r))) * scale;
            // also treat being past the wall as touching it
            float inner = Mathf.Min(EdgeLineDistance(i, h), Mathf.Min(EdgeLineDistance(i, l), EdgeLineDistance(i, r))) * scale;
            if (inner < 0f) d = 0f;
            float look;
            if (d >= warn) look = 0f;
            else if (d > dangerDistance) look = 1f - (d - dangerDistance) / (warn - dangerDistance);
            else look = 1f + (1f - d / Mathf.Max(dangerDistance, 0.001f));
            SetWallLook(i, Mathf.Clamp(look, 0f, 2f));
        }

        if (!locked)
        {
            inDanger = false;
            return;
        }
        bool danger = closest < dangerDistance;
        if (danger && !inDanger && audioSource != null) audioSource.PlayClip(warnClip);
        inDanger = danger;
        if (Time.time - lastHapticAt >= hapticInterval)
        {
            bool buzzed = false;
            if (SignedDistance(l) * scale < dangerDistance)
            {
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, 0.1f, 0.6f, 160f);
                buzzed = true;
            }
            if (SignedDistance(r) * scale < dangerDistance)
            {
                player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, 0.1f, 0.6f, 160f);
                buzzed = true;
            }
            if (buzzed) lastHapticAt = Time.time;
        }
    }
}
