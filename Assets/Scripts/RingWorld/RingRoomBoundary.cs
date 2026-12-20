using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The local player's physical play space inside the boxing ring arena, always a rectangle. While capturing, every head
// and hand position the player reaches grows a convex outline on the floor, and the smallest rectangle around it (at
// any angle) is drawn as four holographic walls; Lock() freezes it and remembers it until the player leaves the
// instance, so a later visit can show it again (ShowSaved) and reuse it (LockSaved) instead of a new capture. After that
// only the floor outline stays visible (lockedColor) and walls the player's head or hands get close to fade in, with a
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
    [Tooltip("An inactive quad with the HoloRoomGrid material; one copy is made per side of the room")]
    public Renderer wallTemplate;
    public float wallHeight = 2.2f;
    [Tooltip("Size of one grid cell on the walls (m)")]
    public float wallCellSize = 0.25f;
    [Tooltip("Most corners the outline the rectangle is fitted around keeps; smaller corners are dropped first")]
    public int maxHullCorners = 32;

    [Header("Capture")]
    [Tooltip("A new position only extends the outline once it is this far outside it (m), so tracking jitter adds no corners")]
    public float growThreshold = 0.03f;
    [Tooltip("Corners closer than this to the line through their neighbours are dropped (m)")]
    public float straightenTolerance = 0.02f;
    [Tooltip("The rectangle only counts as a room (CanLock) from this floor area on (m²)")]
    public float minArea = 1f;
    public Color captureColor = new Color(0.1f, 0.85f, 1f, 0.35f);

    [Header("Warning")]
    [Tooltip("Look of the floor outline after Lock() while the player is far from the walls; alpha 0 hides it")]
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
    // showing the saved room for the player to confirm
    private bool previewing;
    private bool locked;
    private float recordedEyeHeight = 1f;

    // the last locked room and the eye height it was recorded at; kept through Clear()
    private Vector2[] savedCorners;
    private bool hasSaved;
    private float savedEyeHeight = 1f;

    // the convex outline of everything reached, counter-clockwise in the origin frame's xz plane (Vector2.y is z)
    private Vector2[] hull;
    private int hullCount;
    // the room: the rectangle fitted around the hull, counter-clockwise, 4 corners or none yet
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
        int cap = Mathf.Max(maxHullCorners, 3) + 4;
        hull = new Vector2[cap];
        scratch = new Vector2[cap];
        sorted = new Vector2[cap];
        corners = new Vector2[4];
        savedCorners = new Vector2[4];
        walls = new Renderer[4];
        wallMats = new Material[4];
        wallLook = new float[4];
        if (wallTemplate != null) wallTemplate.gameObject.SetActive(false);
        Clear();
    }

    public bool IsCapturing() { return capturing; }
    public bool HasSaved() { return hasSaved; }
    public bool IsLocked() { return locked; }
    public int CornerCount() { return cornerCount; }
    // Smallest distance of the head or a hand to the room's walls (m, in the world); negative when outside them.
    // float.MaxValue while there is no room yet.
    public float ClosestDistance() { return closest; }
    public bool InDanger() { return inDanger; }

    public bool CanLock()
    {
        return capturing && cornerCount == 4 && Area() >= minArea;
    }

    // Floor area of the room rectangle (m², at the recorded eye height).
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

    // Locks the captured room and remembers it.
    public void Lock()
    {
        if (!capturing) return;
        capturing = false;
        for (int i = 0; i < 4; i++) savedCorners[i] = corners[i];
        savedEyeHeight = recordedEyeHeight;
        hasSaved = true;
        SetLocked();
    }

    // Shows the remembered room's walls (in the capture look) for the player to confirm or redo.
    public void ShowSaved()
    {
        if (!hasSaved) return;
        Clear();
        for (int i = 0; i < 4; i++) corners[i] = savedCorners[i];
        cornerCount = 4;
        recordedEyeHeight = savedEyeHeight;
        previewing = true;
        wallsDirty = true;
    }

    // Locks the remembered room as shown by ShowSaved.
    public void LockSaved()
    {
        if (!previewing) return;
        previewing = false;
        SetLocked();
    }

    private void SetLocked()
    {
        locked = true;
        // re-tint every wall in its locked look
        for (int i = 0; i < cornerCount; i++) wallLook[i] = -1f;
    }

    // Hides the walls and drops the current room; the remembered one stays.
    public void Clear()
    {
        capturing = false;
        previewing = false;
        locked = false;
        hullCount = 0;
        cornerCount = 0;
        inDanger = false;
        closest = float.MaxValue;
        if (walls == null) return;
        for (int i = 0; i < walls.Length; i++)
            if (walls[i] != null && walls[i].gameObject.activeSelf) walls[i].gameObject.SetActive(false);
    }

    // The room in the world: corner i (0..3, counter-clockwise seen from above) at floor level. Valid once CornerCount() is 4.
    public Vector3 CornerWorld(int i)
    {
        Vector2 c = corners[Mathf.Clamp(i, 0, Mathf.Max(cornerCount - 1, 0))];
        return transform.TransformPoint(new Vector3(c.x, 0f, c.y));
    }

    public override void PostLateUpdate()
    {
        if (!capturing && !previewing && !locked) return;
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
        }
        if (wallsDirty) LayoutWalls();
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
        if (hullCount >= 3 && HullDistance(p) > -growThreshold) return;
        if (hullCount < 3)
        {
            for (int i = 0; i < hullCount; i++)
                if ((hull[i] - p).sqrMagnitude < growThreshold * growThreshold) return;
        }
        // the hull of the old hull corners plus the new point is the hull of everything seen so far
        int n = 0;
        for (int i = 0; i < hullCount; i++) scratch[n++] = hull[i];
        scratch[n++] = p;
        Hull(n);
        Straighten();
        while (hullCount > Mathf.Max(maxHullCorners, 3)) DropSmallestCorner();
        FitRectangle();
        wallsDirty = true;
    }

    // Andrew's monotone chain over scratch[0..n), counter-clockwise into hull.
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
            for (int i = 0; i < n; i++) hull[i] = sorted[i];
            hullCount = n;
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
        hullCount = k - 1;
        for (int i = 0; i < hullCount; i++) hull[i] = scratch[i];
    }

    private float Cross(Vector2 o, Vector2 a, Vector2 b)
    {
        return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
    }

    // The smallest rectangle around the hull: one of its sides always lies along a hull edge, so every edge direction
    // is tried. The corners come out counter-clockwise.
    private void FitRectangle()
    {
        if (hullCount < 3)
        {
            cornerCount = 0;
            return;
        }
        float bestArea = float.MaxValue;
        for (int e = 0; e < hullCount; e++)
        {
            Vector2 d = hull[(e + 1) % hullCount] - hull[e];
            if (d.sqrMagnitude < 0.000001f) continue;
            Vector2 u = d.normalized;
            Vector2 v = new Vector2(-u.y, u.x);
            float minU = float.MaxValue;
            float maxU = -float.MaxValue;
            float minV = float.MaxValue;
            float maxV = -float.MaxValue;
            for (int i = 0; i < hullCount; i++)
            {
                float pu = Vector2.Dot(hull[i], u);
                float pv = Vector2.Dot(hull[i], v);
                if (pu < minU) minU = pu;
                if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv;
                if (pv > maxV) maxV = pv;
            }
            float area = (maxU - minU) * (maxV - minV);
            if (area >= bestArea) continue;
            bestArea = area;
            corners[0] = u * minU + v * minV;
            corners[1] = u * maxU + v * minV;
            corners[2] = u * maxU + v * maxV;
            corners[3] = u * minU + v * maxV;
        }
        cornerCount = bestArea < float.MaxValue ? 4 : 0;
    }

    // drops hull corners that barely bend it, so slow walking along a wall leaves one long edge
    private void Straighten()
    {
        bool changed = true;
        while (changed && hullCount > 3)
        {
            changed = false;
            for (int i = 0; i < hullCount && hullCount > 3; i++)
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

    // how far hull corner i sticks out from the line through its neighbours
    private float CornerBend(int i)
    {
        Vector2 a = hull[(i + hullCount - 1) % hullCount];
        Vector2 b = hull[i];
        Vector2 c = hull[(i + 1) % hullCount];
        float len = (c - a).magnitude;
        if (len < 0.0001f) return 0f;
        return Mathf.Abs(Cross(a, c, b)) / len;
    }

    private void DropSmallestCorner()
    {
        int best = 0;
        float bestBend = float.MaxValue;
        for (int i = 0; i < hullCount; i++)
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
        for (int i = index; i < hullCount - 1; i++) hull[i] = hull[i + 1];
        hullCount--;
    }

    // distance of p to the hull, positive inside (the nearest edge line, see SignedDistance)
    private float HullDistance(Vector2 p)
    {
        float d = float.MaxValue;
        for (int i = 0; i < hullCount; i++)
        {
            Vector2 a = hull[i];
            Vector2 b = hull[(i + 1) % hullCount];
            float len = (b - a).magnitude;
            if (len < 0.0001f) continue;
            float e = Cross(a, b, p) / len;
            if (e < d) d = e;
        }
        return d;
    }

    // Distance of p to the room rectangle in the recorded frame: positive inside, negative outside (inside a convex
    // shape the nearest edge line is the nearest edge; outside it is a good enough estimate).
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

    // distance of p to wall i's line, positive on the inner side (the corners are counter-clockwise)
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
            // Keep a 1.5 cm line at floor level when the full wall grid is hidden.
            wallMats[i].SetFloat("_BoundaryFloorHeight", 0.015f / Mathf.Max(wallHeight, 0.001f));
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

    // look: 0 = floor outline only (lockedColor), 1 = full wall in warnColor, 2 = danger; while capturing or previewing
    // every wall shows the full grid in captureColor.
    private void SetWallLook(int i, float look)
    {
        if (walls[i] == null || Mathf.Abs(wallLook[i] - look) < 0.01f) return;
        wallLook[i] = look;
        bool visible = capturing || previewing || look > 0f || lockedColor.a > 0f;
        if (walls[i].gameObject.activeSelf != visible) walls[i].gameObject.SetActive(visible);
        if (!visible) return;
        Color c;
        if (capturing || previewing) c = captureColor;
        else if (look <= 1f) c = Color.Lerp(lockedColor, warnColor, look);
        else c = Color.Lerp(warnColor, dangerColor, look - 1f);
        wallMats[i].color = c;
        wallMats[i].SetFloat("_BoundaryReveal", capturing || previewing ? 1f : Mathf.Clamp01(look));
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
            if (capturing || previewing)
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
