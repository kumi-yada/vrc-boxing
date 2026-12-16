using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Assertions;

// Run with the world scene open. Checks the same lookups used by the menu and audio at runtime.
public static class SfxSettingsChecks
{
    [MenuItem("Tools/Home Gym/Validate SFX Settings")]
    public static void Run()
    {
        GameObject settingsObject = GameObject.Find(GameSettings.ObjectName);
        Assert.IsNotNull(settingsObject, "Open the world scene containing Settings first.");
        GameSettings settings = settingsObject.GetComponent<GameSettings>();
        Assert.IsNotNull(settings, "Settings must have a GameSettings component.");

        GameObject host = new GameObject("SFX Settings Checks");
        try
        {
            ExcerciseUI menu = host.AddUdonSharpComponent<ExcerciseUI>();
            Invoke(menu, "FindGameSettings");
            Assert.AreEqual(settings, Get(menu, "gameSettings"));

            host.AddComponent<AudioSource>();
            SfxSource source = host.AddUdonSharpComponent<SfxSource>();
            Assert.IsTrue((bool)Invoke(source, "Ready"));
            Assert.AreEqual(settings, Get(source, "_settings"));
            Assert.AreEqual(settings.GetSfxVolume(), (float)Invoke(source, "Scale"));

            AudioPool pool = host.AddUdonSharpComponent<AudioPool>();
            Assert.AreEqual(settings.GetSfxVolume(), (float)Invoke(pool, "SfxScale"));
            Assert.AreEqual(settings, Get(pool, "_settings"));
            Debug.Log("SFX settings lookup checks passed for the menu, source and pool.");
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    private static object Get(object target, string field)
    {
        return target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(target);
    }

    private static object Invoke(object target, string method)
    {
        return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(target, null);
    }
}
