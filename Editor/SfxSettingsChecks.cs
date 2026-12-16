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
        GameObject settingsObject = GameObject.Find(GameSettings.ObjectPath);
        Assert.IsNotNull(settingsObject, "Open the world scene containing the VRCBoxingSettings root first.");
        GameSettings settings = settingsObject.GetComponent<GameSettings>();
        Assert.IsNotNull(settings, "VRCBoxingSettings must have a GameSettings component.");

        GameObject host = new GameObject("SFX Settings Checks");
        int previousLevel = settings.GetSfxLevel();
        try
        {
            // Simulate unrelated client UI objects, including a nested object with our root's name.
            new GameObject("Settings").transform.SetParent(host.transform);
            new GameObject(GameSettings.ObjectName).transform.SetParent(host.transform);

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

            MenuPad[] pads = CreatePads(host, GameSettings.SFX_COUNT);
            Set(menu, "settingPads", CreatePads(host, 3));
            Set(menu, "languagePads", new MenuPad[0]);
            Set(menu, "sfxPads", pads);
            float[] volumes = { 0f, 0.25f, 0.6f, 1f };
            for (int level = 0; level < GameSettings.SFX_COUNT; level++)
            {
                // Exercise each displayed level without writing editor test values into PlayerData.
                Set(settings, "_sfxLevel", level);
                Invoke(menu, "RefreshSettingPads");
                for (int i = 0; i < pads.Length; i++) Assert.AreEqual(i == level, pads[i].latched);
                Assert.AreEqual(volumes[level], (float)Invoke(source, "Scale"));
                Assert.AreEqual(volumes[level], (float)Invoke(pool, "SfxScale"));
            }
            Debug.Log("SFX settings checks passed: collision-safe lookups, active pads and audio levels.");
        }
        finally
        {
            Set(settings, "_sfxLevel", previousLevel);
            Object.DestroyImmediate(host);
        }
    }

    private static MenuPad[] CreatePads(GameObject host, int count)
    {
        MenuPad[] pads = new MenuPad[count];
        for (int i = 0; i < count; i++)
        {
            GameObject pad = new GameObject("Test Pad " + i);
            pad.transform.SetParent(host.transform);
            pads[i] = pad.AddUdonSharpComponent<MenuPad>();
        }
        return pads;
    }

    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(target, value);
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
