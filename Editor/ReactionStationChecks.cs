using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Assertions;

// Editor-only checks; no player tracking or open world scene needed.
public static class ReactionStationChecks
{
    [MenuItem("Tools/Home Gym/Validate Reaction Hit Recoil")]
    public static void Run()
    {
        GameObject host = new GameObject("Reaction Hit Checks");
        try
        {
            host.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            ReactionStationManager manager = host.AddUdonSharpComponent<ReactionStationManager>();
            Transform dummy = new GameObject("Dummy").transform;
            dummy.SetParent(host.transform, false);
            Vector3 restPosition = new Vector3(0f, 0.1f, 0.9f);
            Quaternion restRotation = Quaternion.Euler(0f, 180f, 0f);
            dummy.localPosition = restPosition;
            dummy.localRotation = restRotation;
            GameObject target = new GameObject("Pad");
            target.transform.SetParent(dummy, false);
            ReactionStationPad pad = target.AddUdonSharpComponent<ReactionStationPad>();
            pad.punchTarget = target.AddUdonSharpComponent<PunchTarget>();
            pad.punchTarget.LastPunchSpeed = 5f;
            pad.punchTarget.LastPunchDirection = host.transform.forward;
            pad.padIndex = 0;
            manager.pads = new[] { pad };

            // Idle, READY, dark and slow hits never start a reaction.
            manager.HandlePadHit(pad);
            Assert.IsFalse((bool)Get(manager, "recoiling"));
            Set(manager, "state", 1);
            manager.HandlePadHit(pad);
            Assert.IsFalse((bool)Get(manager, "recoiling"));
            Set(manager, "state", 2);
            manager.HandlePadHit(pad);
            Assert.IsFalse((bool)Get(manager, "recoiling"));
            Set(manager, "activePad", 0);
            pad.punchTarget.LastPunchSpeed = 0.1f;
            manager.HandlePadHit(pad);
            Assert.IsFalse((bool)Get(manager, "recoiling"));

            pad.punchTarget.LastPunchSpeed = 5f;
            manager.HandlePadHit(pad);
            Assert.IsTrue((bool)Get(manager, "recoiling"));
            Assert.AreEqual(dummy, manager.dummyRoot); // Existing-prefab fallback.
            float start = (float)Get(manager, "recoilStartedAt");
            Invoke(manager, "UpdateDummyRecoil", start + manager.recoilDuration * 0.18f);
            Assert.IsTrue(Vector3.Distance(dummy.localPosition, restPosition + Vector3.forward * manager.recoilDistance) < 0.0001f);
            Assert.IsTrue(Quaternion.Angle(dummy.localRotation, restRotation) > 1f);

            // Repeated hits are bounded, and completion restores the exact rest pose.
            Invoke(manager, "BeginDummyRecoil", pad);
            start = (float)Get(manager, "recoilStartedAt");
            Invoke(manager, "UpdateDummyRecoil", start + manager.recoilDuration * 0.18f);
            Assert.IsTrue(Vector3.Distance(dummy.localPosition, restPosition) <= manager.recoilDistance + 0.0001f);
            Invoke(manager, "UpdateDummyRecoil", start + manager.recoilDuration + 0.01f);
            Assert.AreEqual(restPosition, dummy.localPosition);
            Assert.AreEqual(restRotation, dummy.localRotation);
            Invoke(manager, "BeginDummyRecoil", pad);
            Invoke(manager, "UpdateDummyRecoil", (float)Get(manager, "recoilStartedAt") + manager.recoilDuration * 0.18f);
            // UdonSharp guards Unity lifecycle events on edit-mode proxies.
            // Test the helper called by OnDisable, not the guarded event wrapper.
            Invoke(manager, "ResetDummyRecoil");
            Assert.AreEqual(restPosition, dummy.localPosition);
            Assert.AreEqual(restRotation, dummy.localRotation);
            Debug.Log("Reaction hit recoil checks passed: hit gating, direction, repeated hits, return and reset. Verify disable cleanup in Play Mode.");
        }
        finally
        {
            // AddUdonSharpComponent schedules backing-behaviour setup via delayCall.
            // Let those callbacks finish before destroying their objects, even on assertion failure.
            EditorApplication.delayCall += () =>
            {
                if (host != null) Object.DestroyImmediate(host);
            };
        }
    }

    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    private static object Get(object target, string field)
    {
        return target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    }

    private static void Invoke(object target, string method, params object[] args)
    {
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    }
}
