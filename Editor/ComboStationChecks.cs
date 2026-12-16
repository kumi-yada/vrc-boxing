using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Assertions;

// Editor-only regression checks; no player tracking or open world scene needed.
public static class ComboStationChecks
{
    [MenuItem("Tools/Home Gym/Validate Immediate Combo Hits")]
    public static void Run()
    {
        GameObject host = new GameObject("Combo Station Checks");
        try
        {
            ComboStationManager manager = host.AddUdonSharpComponent<ComboStationManager>();
            Invoke(manager, "ParseLadder");
            Set(manager, "runComboCount", manager.comboSequences.Length);
            manager.zone = host.AddUdonSharpComponent<ComboStationTarget>();

            // No guard capture or elapsed time: showing the combo enables it.
            CheckReady(manager);
            Punch(manager, ComboStationManager.HAND_LEFT, PunchType.Jab);
            Assert.AreEqual(1, (int)Get(manager, "step"));
            Punch(manager, ComboStationManager.HAND_RIGHT, PunchType.Jab);
            Assert.AreEqual(4, (int)Get(manager, "state"));
            Assert.IsFalse(manager.zone.IsLit());

            // The second combo and retries are immediately punchable too.
            Set(manager, "comboIndex", 1);
            CheckReady(manager);
            Punch(manager, ComboStationManager.HAND_LEFT, PunchType.Jab);
            Assert.AreEqual(1, (int)Get(manager, "step"));
            CheckReady(manager);

            manager.playArea = host.AddUdonSharpComponent<StationPlayArea>();
            manager._OnAreaGamePause();
            Assert.IsFalse(manager.zone.IsLit());
            manager._OnAreaGameResume();
            Assert.AreEqual(2, (int)Get(manager, "state"));
            Assert.AreEqual(0, (int)Get(manager, "step"));
            Assert.IsTrue(manager.zone.IsLit());
            Debug.Log("Immediate combo hit checks passed: first combo, second combo, retry and resume.");
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    private static void CheckReady(ComboStationManager manager)
    {
        Invoke(manager, "Announce");
        Assert.AreEqual(2, (int)Get(manager, "state"));
        Assert.AreEqual(0, (int)Get(manager, "step"));
        Assert.IsTrue(manager.zone.IsLit());
    }

    private static void Punch(ComboStationManager manager, int hand, PunchType type)
    {
        manager.GetType().GetMethod("GradePunch", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(manager, new object[] { hand, (int)type, 6f });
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
