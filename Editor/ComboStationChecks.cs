using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Assertions;

// Editor-only regression checks; no player tracking or open world scene needed.
public static class ComboStationChecks
{
    [MenuItem("Tools/Home Gym/Validate Combo Guard Transitions")]
    public static void Run()
    {
        GameObject host = new GameObject("Combo Station Checks");
        try
        {
            ComboStationManager manager = host.AddUdonSharpComponent<ComboStationManager>();
            Invoke(manager, "ParseLadder");
            Set(manager, "runComboCount", manager.comboSequences.Length);

            // Return to guard during the call, then begin moving before it ends.
            Announce(manager);
            Set(manager, "inGuard", true);
            Open(manager, 9f);
            Assert.AreEqual(1, (int)Get(manager, "state"), "The call must finish before the zone opens.");
            Set(manager, "inGuard", false);
            Open(manager, 10f);
            Assert.AreEqual(2, (int)Get(manager, "state"), "An early guard return must not be forgotten.");

            // The second combo must not inherit the first combo's ready flag.
            Set(manager, "comboIndex", 1);
            Announce(manager);
            Open(manager, 10f);
            Assert.AreEqual(1, (int)Get(manager, "state"));
            Set(manager, "inGuard", true);
            Open(manager, 11f);
            Assert.AreEqual(2, (int)Get(manager, "state"), "A late guard return must still open the combo.");

            // Retry/resume use Announce too: neither may inherit stale readiness
            // or the previous frame's inGuard value.
            Announce(manager);
            Assert.IsFalse((bool)Get(manager, "guardReady"));
            Assert.IsFalse((bool)Get(manager, "inGuard"));
            Open(manager, 20f);
            Assert.AreEqual(1, (int)Get(manager, "state"));
            Set(manager, "inGuard", true);
            Open(manager, 21f);
            Assert.AreEqual(2, (int)Get(manager, "state"));
            Debug.Log("Combo guard transition checks passed: early return, second combo, late return and retry reset.");
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    private static void Announce(ComboStationManager manager)
    {
        Invoke(manager, "Announce");
        Set(manager, "phaseEndsAt", 10f);
    }

    private static void Open(ComboStationManager manager, float now)
    {
        manager.GetType().GetMethod("TryOpenCombo", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(manager, new object[] { now });
    }

    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    private static object Get(object target, string field)
    {
        return target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
    }
}
