#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Adds the speed-scaled, holo-coloured hit SFX/VFX rig (HitFx child + PunchBagFx) to the punch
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
    private const string MaterialDir = "Assets/Materials/PunchBagFx";
    private const string SoftDotPath = MaterialDir + "/SoftDot.png";
    private const string RingTexturePath = "Assets/HomeGym/Materials/HoloRing.png";
    private const string SoundDir = "Assets/Sounds/PunchBag";

    [MenuItem("Tools/Punch Bag/Install Hit FX")]
    public static void InstallMenu()
    {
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
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(PunchBagFx)) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath);
        if (script == null) throw new Exception("Missing script " + ScriptPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(ScriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    public static void Install()
    {
        ConfigureSoftDotImport();
        Material ringMat = ParticleMaterial("ImpactRing", "Legacy Shaders/Particles/Additive",
            AssetDatabase.LoadAssetAtPath<Texture2D>(RingTexturePath), new Color(0.35f, 0.9f, 1f, 0.5f));
        // the bags are hard light, so a hit sheds glowing motes rather than dust
        Material dustMat = ParticleMaterial("ImpactDust", "Legacy Shaders/Particles/Additive",
            AssetDatabase.LoadAssetAtPath<Texture2D>(SoftDotPath), new Color(0.25f, 0.75f, 1f, 0.5f));
        Material sparkMat = ParticleMaterial("ImpactSpark", "Legacy Shaders/Particles/Additive",
            AssetDatabase.LoadAssetAtPath<Texture2D>(SoftDotPath), new Color(0.6f, 0.95f, 1f, 0.5f));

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

            ParticleSystem ring = ChildParticles(fxT, "Ring");
            SetupRing(ring, ringMat);
            ParticleSystem dust = ChildParticles(fxT, "Dust");
            SetupDust(dust, dustMat);
            ParticleSystem sparks = ChildParticles(fxT, "Sparks");
            SetupSparks(sparks, sparkMat);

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
            fx.ring = ring;
            fx.dust = dust;
            fx.sparks = sparks;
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

    private static void ConfigureSoftDotImport()
    {
        TextureImporter imp = AssetImporter.GetAtPath(SoftDotPath) as TextureImporter;
        if (imp == null) throw new Exception("Missing texture " + SoftDotPath);
        imp.textureType = TextureImporterType.Default;
        imp.alphaIsTransparency = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.mipmapEnabled = true;
        imp.SaveAndReimport();
    }

    private static Material ParticleMaterial(string name, string shaderName, Texture2D tex, Color tint)
    {
        Directory.CreateDirectory(MaterialDir);
        string path = $"{MaterialDir}/{name}.mat";
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.shader = shader;
        mat.mainTexture = tex;
        mat.SetColor("_TintColor", tint);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static ParticleSystem ChildParticles(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        if (t == null)
        {
            t = new GameObject(name).transform;
            t.SetParent(parent, false);
        }
        t.localPosition = Vector3.zero;
        t.localRotation = Quaternion.identity;
        ParticleSystem ps = t.GetComponent<ParticleSystem>();
        if (ps == null) ps = t.gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return ps;
    }

    // PunchBagFx drives these through *Multiplier at runtime; in TwoConstants mode
    // that setter only moves the max, while in TwoCurves mode it scales both ends.
    private static ParticleSystem.MinMaxCurve ScalableRange(float minFraction)
    {
        return new ParticleSystem.MinMaxCurve(1f,
            AnimationCurve.Constant(0f, 1f, minFraction), AnimationCurve.Constant(0f, 1f, 1f));
    }

    private static Gradient Fade(Color c, float holdUntil)
    {
        Gradient g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, holdUntil), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    private static void SetupRing(ParticleSystem ps, Material mat)
    {
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = 0.2f;
        main.startSpeed = 0f;
        main.startSize = 0.3f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.8f, 0.97f, 1f, 0.9f);
        main.gravityModifier = 0f;
        main.maxParticles = 16;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.25f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f)));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = Fade(Color.white, 0.15f);

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sharedMaterial = mat;
    }

    private static void SetupDust(ParticleSystem ps, Material mat)
    {
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        main.startSpeed = ScalableRange(0.4f);
        main.startSize = ScalableRange(0.6f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.7f, 0.95f, 1f, 0.6f);
        main.gravityModifier = 0f;
        main.maxParticles = 200;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 60f;
        shape.radius = 0.03f;

        ParticleSystem.LimitVelocityOverLifetimeModule limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 10f;
        limit.drag = 4f;

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.8f, 1f, 2f));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = Fade(Color.white, 0.3f);

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sharedMaterial = mat;
    }

    private static void SetupSparks(ParticleSystem ps, Material mat)
    {
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.startSpeed = ScalableRange(0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.022f);
        main.startColor = new Color(0.85f, 0.98f, 1f, 1f);
        main.gravityModifier = 1f;
        main.maxParticles = 100;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 40f;
        shape.radius = 0.02f;

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = Fade(Color.white, 0.5f);

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.lengthScale = 2f;
        r.velocityScale = 0.04f;
        r.sharedMaterial = mat;
    }
}
#endif
