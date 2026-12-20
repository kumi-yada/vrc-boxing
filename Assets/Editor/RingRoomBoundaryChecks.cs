#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System;
using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// Also callable with -batchmode -executeMethod RingRoomBoundaryChecks.Run.
public static class RingRoomBoundaryChecks
{
    [MenuItem("Tools/Boxing/Run Room Boundary Checks")]
    public static void Run()
    {
        GameObject root = new GameObject("RingRoomBoundaryChecks (temporary)");
        Material material = null;
        try
        {
            Shader shader = Shader.Find("HomeGym/HoloRoomGrid");
            Require(shader != null, "grid shader available");
            material = new Material(shader);
            Require(Mathf.Approximately(material.GetFloat("_BoundaryReveal"), 1f), "other grid users default to full visibility");

            RingRoomBoundary boundary = root.AddUdonSharpComponent<RingRoomBoundary>();
            Invoke(boundary, "Start");
            CheckCaptureGeometry(boundary);
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            wall.transform.SetParent(root.transform, false);
            Renderer renderer = wall.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            Set(boundary, "walls", new[] { renderer });
            Set(boundary, "wallMats", new[] { material });
            Set(boundary, "wallLook", new[] { -1f });
            Set(boundary, "cornerCount", 1);

            Set(boundary, "capturing", true);
            Look(boundary, 1f);
            Require(Reveal(material) == 1f && material.color == boundary.captureColor, "capture shows full grid");
            Invoke(boundary, "SetLocked");
            Set(boundary, "capturing", false);
            Look(boundary, 0f);
            Require(Reveal(material) == 0f && wall.activeSelf, "locked room keeps only floor outline");
            Require(material.color == boundary.lockedColor, "floor outline uses saved idle tint");

            Look(boundary, 0.5f);
            Require(Reveal(material) == 0.5f, "approaching wall fades in grid");
            Look(boundary, 1f);
            Require(Reveal(material) == 1f && material.color == boundary.warnColor, "warning shows full grid");
            Look(boundary, 2f);
            Require(Reveal(material) == 1f && material.color == boundary.dangerColor, "danger keeps full grid");
            Look(boundary, 0f);
            Require(Reveal(material) == 0f, "retreat hides grid again");

            Set(boundary, "previewing", true);
            Set(boundary, "wallLook", new[] { -1f });
            Look(boundary, 1f);
            Require(Reveal(material) == 1f && material.color == boundary.captureColor, "saved room preview shows full grid");
            boundary.LockSaved();
            Look(boundary, 0f);
            Require(Reveal(material) == 0f, "confirmed saved room returns to floor outline");
            boundary.Clear();
            Require(!wall.activeSelf, "clearing hides outline and grid");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            if (material != null) UnityEngine.Object.DestroyImmediate(material);
        }
        Debug.Log("[RingRoomBoundaryChecks] All checks passed. Verify floor outline and proximity fade in VR Build and Test.");
    }

    private static float Reveal(Material material) { return material.GetFloat("_BoundaryReveal"); }
    private static void CheckCaptureGeometry(RingRoomBoundary boundary)
    {
        // A diagonal initial reach and a walk around the room used to select different hull-edge angles.
        Vector2[] reached = {
            new Vector2(-0.3f, 0f), new Vector2(0.3f, 0.2f), new Vector2(0f, 0.6f),
            new Vector2(1.4f, 1.1f), new Vector2(-1.2f, 1.5f), new Vector2(-1.6f, -0.8f),
            new Vector2(1.8f, -1.3f)
        };
        Vector3 previousMin = Vector3.zero;
        Vector3 previousMax = Vector3.zero;
        for (int i = 0; i < reached.Length; i++)
        {
            Invoke(boundary, "Grow", reached[i]);
            if (i < 2) continue;
            Require(boundary.CornerCount() == 4, "capture has four corners");
            Vector3 min = boundary.CornerWorld(0);
            Vector3 max = boundary.CornerWorld(2);
            Vector3 alongX = boundary.CornerWorld(1) - min;
            Vector3 alongZ = boundary.CornerWorld(3) - min;
            Require(alongX.x > 0f && Mathf.Abs(alongX.z) < 0.0001f
                && alongZ.z > 0f && Mathf.Abs(alongZ.x) < 0.0001f, "walking never rotates walls");
            if (i > 2)
                Require(min.x <= previousMin.x && min.z <= previousMin.z
                    && max.x >= previousMax.x && max.z >= previousMax.z, "walls only expand");
            for (int j = 0; j <= i; j++)
                Require(reached[j].x >= min.x && reached[j].x <= max.x
                    && reached[j].y >= min.z && reached[j].y <= max.z, "room contains all reached points");
            previousMin = min;
            previousMax = max;
        }
        Set(boundary, "capturing", true);
        Require(boundary.CanLock(), "expanded room can be locked");
        boundary.Lock();
        boundary.ShowSaved();
        Require(boundary.CornerWorld(0) == previousMin && boundary.CornerWorld(2) == previousMax,
            "saved room preserves fixed bounds");
        boundary.LockSaved();
        boundary.Clear();
        Invoke(boundary, "Grow", Vector2.zero);
        Invoke(boundary, "Grow", new Vector2(0.5f, 0f));
        Invoke(boundary, "Grow", new Vector2(0f, 0.5f));
        Require(Mathf.Approximately(boundary.Area(), 0.25f), "fresh capture discards old bounds");
        boundary.Clear();
    }

    private static void Look(RingRoomBoundary boundary, float look) { Invoke(boundary, "SetWallLook", 0, look); }
    private static void Invoke(object target, string method, params object[] args)
    {
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    }
    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }
    private static void Require(bool passed, string label)
    {
        if (!passed) throw new Exception("[RingRoomBoundaryChecks] Failed: " + label);
    }
}
#endif
