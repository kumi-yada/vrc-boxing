#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// Adds the speed-scaled, holo-coloured hit SFX/VFX rig (HitFx child with PunchBagFx and PunchImpactFx) to the punch
// bag prefab and hooks it to the bag's PunchTarget. Rerunnable: an existing HitFx
// child is reconfigured, not duplicated.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod PunchBagFxInstaller.BuildFromCommandLine -logFile /tmp/bagfx.log
public static class PunchBagFxInstaller
{
    private const string PrefabPath = "Assets/Scenes/PunchBag.prefab";
    private const string ScriptPath = "Assets/Scripts/Punch/PunchBagFx.cs";
    private const string ImpactScriptPath = "Assets/Scripts/Punch/PunchImpactFx.cs";
    private const string SoundDir = "Assets/Sounds/PunchBag";

    [MenuItem("Tools/Punch Bag/Install Hit FX")]
    public static void InstallMenu()
    {
        EnsureProgramAsset();
        // a program asset made just now has no compiled program yet, and adding its component would fail
        UdonSharpCompilerV1.CompileSync();
        Install();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAsset();
            UdonSharpCompilerV1.CompileSync();
            Install();
            Debug.Log("[PunchBagFxInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[PunchBagFxInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        EnsureProgramAsset(typeof(PunchBagFx), ScriptPath);
        EnsureProgramAsset(typeof(PunchImpactFx), ImpactScriptPath);
    }

    private static void EnsureProgramAsset(Type type, string scriptPath)
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(type) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
        if (script == null) throw new Exception("Missing script " + scriptPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    public static void Install()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            PunchTarget target = root.GetComponentInChildren<PunchTarget>(true);
            if (target == null) throw new Exception("PunchBag prefab has no PunchTarget");

            Transform fxT = root.transform.Find("HitFx");
            if (fxT == null)
            {
                fxT = new GameObject("HitFx").transform;
                fxT.SetParent(root.transform, false);
            }
            fxT.localPosition = new Vector3(0f, 1.2f, 0f);
            fxT.localRotation = Quaternion.identity;

            AudioSource audio = fxT.GetComponent<AudioSource>();
            if (audio == null) audio = fxT.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = false;
            audio.spatialBlend = 1f;
            audio.dopplerLevel = 0f;
            audio.minDistance = 1f;
            audio.maxDistance = 15f;
            audio.rolloffMode = AudioRolloffMode.Logarithmic;

            PunchImpactFxRig.Build(fxT, new[] { target }, null);

            PunchBagFx fx = fxT.GetComponent<PunchBagFx>();
            if (fx == null) fx = UdonSharpUndo.AddComponent<PunchBagFx>(fxT.gameObject);
            fx.punchTarget = target;
            fx.fxRoot = fxT;
            fx.source = audio;
            fx.impactClips = new[]
            {
                AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/bag_light.wav"),
                AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/bag_medium.wav"),
                AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/bag_heavy.wav"),
            };
            foreach (AudioClip c in fx.impactClips)
                if (c == null) throw new Exception("Missing bag impact clip in " + SoundDir);
            UdonSharpEditorUtility.CopyProxyToUdon(fx);

            target.hitEventReceiver = fx;
            target.hitEventName = nameof(PunchBagFx.OnPunchTargetHit);
            UdonSharpEditorUtility.CopyProxyToUdon(target);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.SaveAssets();
    }
}
#endif
