#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System;
using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// No Test Framework package required. Also callable with
// -batchmode -executeMethod PunchDetectionChecks.Run in the full Unity project.
public static class PunchDetectionChecks
{
    [MenuItem("Tools/Boxing/Run Punch Detection Checks")]
    public static void Run()
    {
        Vector3 head = new Vector3(0f, 1.6f, 0f);
        Vector3 target = new Vector3(0f, 1.4f, 0.73f);
        CheckType("left straight", new Vector3(0.02f, 0f, 0.1f), head, target, PunchType.Jab);
        CheckType("right straight", new Vector3(-0.02f, 0f, 0.1f), head, target, PunchType.Jab);
        CheckType("rising straight", new Vector3(0f, 0.07f, 0.1f), head, target, PunchType.Jab);
        CheckType("left hook", new Vector3(0.1f, 0f, 0.02f), head, target, PunchType.Hook);
        CheckType("right hook", new Vector3(-0.1f, 0f, 0.02f), head, target, PunchType.Hook);
        CheckType("uppercut", new Vector3(0f, 0.1f, 0.04f), head, target, PunchType.Uppercut);
        CheckType("stationary", Vector3.zero, head, target, PunchType.None);

        GameObject root = new GameObject("PunchDetectionChecks (temporary)");
        try
        {
            PunchDetector detector = root.AddUdonSharpComponent<PunchDetector>();
            Invoke(detector, "InitHistory");
            Invoke(detector, "PushHistory", 0, Vector3.zero, 0f);
            Invoke(detector, "PushHistory", 0, new Vector3(0f, 0f, 0.1f), 0.05f);
            // The hand starts turning sideways near impact. Including the
            // entire frame would replace the incoming straight with a hook.
            Invoke(detector, "PushHistory", 0, new Vector3(0.2f, 0f, 0.1f), 0.15f);
            Vector3 contact = new Vector3(0.05f, 0f, 0.1f);
            object[] sample = { 0, contact, 0.075f, 0.1f, 0f };
            Vector3 start = (Vector3)Invoke(detector, "SampleBackByDistance", sample);
            Require(Vector3.Distance(start, new Vector3(0f, 0f, 0.05f)) < 0.0001f, "contact window interpolation");
            Require(Mathf.Abs((float)sample[4] - 0.025f) < 0.0001f, "contact time interpolation");
            CheckType("pre-contact straight", contact - start, head, target, PunchType.Jab);

            Invoke(detector, "InitHistory");
            // InitHistory is normally called once; reset counters for this case.
            typeof(PunchDetector).GetField("histHead", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detector, new int[2]);
            typeof(PunchDetector).GetField("histCount", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detector, new int[2]);
            Invoke(detector, "PushHistory", 0, Vector3.zero, 0f);
            Invoke(detector, "PushHistory", 0, Vector3.forward, 1f);
            object[] stale = { 0, Vector3.forward, 1f, 0.5f, 0f };
            start = (Vector3)Invoke(detector, "SampleBackByDistance", stale);
            Require(Mathf.Abs(start.z - 0.85f) < 0.0001f, "stale motion excluded");
            Require(Mathf.Abs((float)stale[4] - 0.85f) < 0.0001f, "history age bounded");

            GameObject pad = new GameObject("Thin pad");
            pad.transform.SetParent(root.transform, false);
            BoxCollider box = pad.AddComponent<BoxCollider>();
            box.size = new Vector3(0.34f, 0.3f, 0.06f);
            // More nearby colliders than the old eight-entry overlap buffer.
            for (int i = 0; i < 12; i++)
            {
                GameObject prop = new GameObject("Nearby collider");
                prop.transform.SetParent(root.transform, false);
                prop.AddComponent<BoxCollider>();
            }
            Physics.SyncTransforms();
            Require((bool)Invoke(detector, "OverlapsAt", box, new Vector3(0f, 0f, -0.12f)), "crowded thin-pad hit");
            Require(!(bool)Invoke(detector, "OverlapsAt", box, new Vector3(0f, 0f, -0.14f)), "outside fist radius");
            SphereCollider sphere = pad.AddComponent<SphereCollider>();
            sphere.radius = 0.15f;
            Require((bool)Invoke(detector, "OverlapsAt", sphere, new Vector3(0f, 0f, -0.24f)), "sphere hit");
            Require(!(bool)Invoke(detector, "OverlapsAt", sphere, new Vector3(0f, 0f, -0.27f)), "sphere miss");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
        Debug.Log("[PunchDetectionChecks] All checks passed.");
    }

    private static object Invoke(PunchDetector detector, string method, params object[] args)
    {
        return typeof(PunchDetector).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(detector, args);
    }

    private static void CheckType(string label, Vector3 travel, Vector3 head, Vector3 target, PunchType expected)
    {
        Require(PunchClassifier.Classify(travel, head, target) == expected, label);
    }

    private static void Require(bool passed, string label)
    {
        if (!passed) throw new Exception("[PunchDetectionChecks] Failed: " + label);
    }
}
#endif
