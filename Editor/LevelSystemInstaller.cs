#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Installs the level-up feedback on the scene's PlayerProgress object (created at the scene root if missing):
// a LevelUpNotification child (an instance of the shared Notification popup), the level-up sound, and a
// LevelUpBurst particle child. Rerunnable: existing objects are reconfigured, not duplicated.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod LevelSystemInstaller.BuildFromCommandLine -logFile /tmp/levels.log
public static class LevelSystemInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string NotificationPrefabPath = "Assets/Shared/Notification/Notification.prefab";
    private const string LevelUpClipPath = "Assets/Sounds/試合開始のゴング.mp3";
    private const string MaterialDir = "Assets/Materials/LevelUp";
    private const string BurstName = "LevelUpBurst";
    private const string NotificationName = "LevelUpNotification";

    private static readonly Color Gold = new Color(1f, 0.85f, 0.3f, 1f);

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(PlayerProgress), "Assets/Scripts/PlayerProgress.cs"),
        (typeof(Notification), "Assets/Shared/Notification/Notification.cs"),
    };

    [MenuItem("Tools/Progress/Install Level System")]
    public static void InstallMenu()
    {
        EnsureProgramAssets();
        // a program asset made just now has no compiled program yet, and adding its component would fail
        UdonSharpCompilerV1.CompileSync();
        Install();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            Install();
            Debug.Log("[LevelSystemInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[LevelSystemInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAssets()
    {
        bool created = false;
        foreach (var (type, path) in Programs)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(type) != null) continue;
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (script == null) throw new Exception("Missing script " + path);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(path, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    public static void Install()
    {
        WireScene();
        AssetDatabase.SaveAssets();
    }

    // A gold fountain of sparks at the player's feet.
    private static ParticleSystem Burst(Transform parent)
    {
        Transform t = Child(parent, BurstName);
        ParticleSystem ps = t.GetComponent<ParticleSystem>();
        if (ps == null) ps = t.gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.duration = 1.5f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        main.startColor = new ParticleSystem.MinMaxGradient(Gold, new Color(1f, 1f, 0.8f, 1f));
        main.gravityModifier = 0.6f;
        main.maxParticles = 200;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 80),
            new ParticleSystem.Burst(0.25f, 40),
        });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.35f;
        t.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // cone points up

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = fade;

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sharedMaterial = SparkMaterial();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return ps;
    }

    private static Material SparkMaterial()
    {
        const string shaderName = "Legacy Shaders/Particles/Additive";
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        Directory.CreateDirectory(MaterialDir);
        string path = MaterialDir + "/LevelUpSpark.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.shader = shader;
        mat.mainTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        mat.SetColor("_TintColor", new Color(1f, 0.8f, 0.4f, 0.6f));
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ── Scene: popup, sound and burst on the PlayerProgress object ──

    private static void WireScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject progressGo = null;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == PlayerProgress.ObjectName) progressGo = go;
        }
        if (progressGo == null)
        {
            progressGo = new GameObject(PlayerProgress.ObjectName);
            EditorSceneManager.MoveGameObjectToScene(progressGo, scene);
        }
        PlayerProgress progress = progressGo.GetComponent<PlayerProgress>();
        if (progress == null) progress = UdonSharpUndo.AddComponent<PlayerProgress>(progressGo);

        Transform popupT = progressGo.transform.Find(NotificationName);
        if (popupT == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NotificationPrefabPath);
            if (prefab == null) throw new Exception("Missing " + NotificationPrefabPath);
            GameObject popup = (GameObject)PrefabUtility.InstantiatePrefab(prefab, progressGo.transform);
            popup.name = NotificationName;
            popupT = popup.transform;
        }
        Notification notification = popupT.GetComponentInChildren<Notification>(true);
        if (notification == null) throw new Exception(NotificationPrefabPath + " has no Notification");

        progress.notification = notification;
        progress.levelUpClip = AssetDatabase.LoadAssetAtPath<AudioClip>(LevelUpClipPath);
        if (progress.levelUpClip == null) throw new Exception("Missing level-up clip " + LevelUpClipPath);
        progress.levelUpBurst = Burst(progressGo.transform);
        UdonSharpEditorUtility.CopyProxyToUdon(progress);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static Transform Child(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        if (t == null)
        {
            t = new GameObject(name).transform;
            t.SetParent(parent, false);
        }
        return t;
    }
}
#endif
