#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Installs the XP/level feedback. Rerunnable: existing objects are reconfigured, not duplicated.
//  - HomeGymPlayerObjects.prefab gets a LevelTag child (PlayerLevelTag): the synced level label above each
//    player's head plus the level-up burst. HomeGymBuilder adds it too when it rebuilds that prefab.
//  - The scene's PlayerProgress object (created at the scene root if missing) gets a LevelUpNotification child,
//    an instance of the shared Notification popup, and the level-up sound.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod LevelSystemInstaller.BuildFromCommandLine -logFile /tmp/levels.log
public static class LevelSystemInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string PlayerObjectsPath = "Assets/HomeGym/HomeGymPlayerObjects.prefab";
    private const string NotificationPrefabPath = "Assets/Shared/Notification/Notification.prefab";
    private const string LevelUpClipPath = "Assets/Sounds/試合開始のゴング.mp3";
    private const string MaterialDir = "Assets/Materials/LevelUp";
    private const string TagName = "LevelTag";
    private const string NotificationName = "LevelUpNotification";

    private static readonly Color Gold = new Color(1f, 0.85f, 0.3f, 1f);

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(PlayerProgress), "Assets/Scripts/PlayerProgress.cs"),
        (typeof(PlayerLevelTag), "Assets/Scripts/PlayerLevelTag.cs"),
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

    public static void EnsureProgramAssets()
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
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerObjectsPath);
        try
        {
            AddLevelTag(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root, PlayerObjectsPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        WireScene();
        AssetDatabase.SaveAssets();
    }

    // ── Level tag (on the VRCPlayerObject) ──────────────────────────

    public static PlayerLevelTag AddLevelTag(Transform playerObjects)
    {
        Transform tagT = Child(playerObjects, TagName);
        PlayerLevelTag tag = tagT.GetComponent<PlayerLevelTag>();
        if (tag == null) tag = UdonSharpUndo.AddComponent<PlayerLevelTag>(tagT.gameObject);

        // the label: a world-space TextMeshPro, scaled down so font size 1 is ~1 cm
        Transform displayT = Child(tagT, "Display");
        displayT.localScale = Vector3.one * 0.1f;
        TextMeshPro text = displayT.GetComponent<TextMeshPro>();
        if (text == null) text = displayT.gameObject.AddComponent<TextMeshPro>();
        text.font = HoloUi.LoadKit().Font;
        text.fontSize = 2.4f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.color = Gold;
        text.rectTransform.sizeDelta = new Vector2(20f, 6f);
        text.text = "LV 1\n<size=60%>ROOKIE</size>";
        MeshRenderer textRenderer = text.GetComponent<MeshRenderer>();
        textRenderer.shadowCastingMode = ShadowCastingMode.Off;
        textRenderer.receiveShadows = false;
        displayT.gameObject.SetActive(false);

        ParticleSystem burst = Burst(tagT);
        AudioSource audio = burst.GetComponent<AudioSource>();
        if (audio == null) audio = burst.gameObject.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.loop = false;
        audio.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(LevelUpClipPath);
        audio.volume = 0.6f;
        audio.spatialBlend = 1f;
        audio.dopplerLevel = 0f;
        audio.minDistance = 2f;
        audio.maxDistance = 25f;
        audio.rolloffMode = AudioRolloffMode.Logarithmic;
        if (audio.clip == null) throw new Exception("Missing level-up clip " + LevelUpClipPath);

        tag.display = displayT.gameObject;
        tag.label = text;
        tag.burst = burst;
        tag.burstAudio = audio;
        UdonSharpEditorUtility.CopyProxyToUdon(tag);
        return tag;
    }

    // A gold fountain of sparks and a rising ring of light around the player.
    private static ParticleSystem Burst(Transform parent)
    {
        Transform t = Child(parent, "Burst");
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

    // ── Scene: popup + sound on the PlayerProgress object ───────────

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
