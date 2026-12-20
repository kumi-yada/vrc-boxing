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
