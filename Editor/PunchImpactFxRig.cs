#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Builds the punch impact VFX rig (PunchImpactFx with a flash ring and a streak-line burst) under a parent, for
// the punch bags (PunchBagFxInstaller) and the training station's dummy targets (TrainingStationBuilder).
// Rerunnable: existing children are reconfigured, and the old dust/spark dot emitters are removed.
public static class PunchImpactFxRig
{
    private const string MaterialDir = "Assets/Materials/PunchBagFx";
    private const string StreakPath = MaterialDir + "/Streak.png";
    private const string RingTexturePath = "Assets/HomeGym/Materials/HoloRing.png";
    private const string SmallPunchPath = "Assets/Sounds/小パンチ.mp3";
    private static readonly string[] Retired = { "Dust", "Sparks" };

    // withSound adds the speed-scaled hit sound; the punch bags leave it off because PunchBagFx plays theirs
    public static PunchImpactFx Build(Transform fxT, PunchTarget[] targets, Renderer[] gates, bool withSound = false)
    {
        Material ringMat = ParticleMaterial("ImpactRing",
            AssetDatabase.LoadAssetAtPath<Texture2D>(RingTexturePath), new Color(0.35f, 0.9f, 1f, 0.5f));
        Material streakMat = ParticleMaterial("ImpactStreak", StreakTexture(), new Color(0.45f, 0.92f, 1f, 0.5f));

        foreach (string name in Retired)
        {
            Transform old = fxT.Find(name);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        }

        ParticleSystem ring = ChildParticles(fxT, "Ring");
        SetupRing(ring, ringMat);
        ParticleSystem streaks = ChildParticles(fxT, "Streaks");
        SetupStreaks(streaks, streakMat);

        PunchImpactFx fx = fxT.GetComponent<PunchImpactFx>();
        if (fx == null) fx = UdonSharpUndo.AddComponent<PunchImpactFx>(fxT.gameObject);
        fx.targets = targets;
        fx.gates = gates;
        fx.fxRoot = fxT;
        fx.ring = ring;
        fx.streaks = streaks;
        if (withSound)
        {
            AudioSource audio = fxT.GetComponent<AudioSource>();
            if (audio == null) audio = fxT.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = false;
            audio.spatialBlend = 1f;
            audio.dopplerLevel = 0f;
            audio.minDistance = 1f;
            audio.maxDistance = 15f;
            audio.rolloffMode = AudioRolloffMode.Logarithmic;
            fx.source = audio;
            fx.hitClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SmallPunchPath);
        }
        UdonSharpEditorUtility.CopyProxyToUdon(fx);
        return fx;
    }

    // A thin bright line, tapered at both ends, lying along u: stretched billboards lay u along the velocity.
    private static Texture2D StreakTexture()
    {
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(StreakPath);
        if (existing == null)
        {
            const int w = 128, h = 16;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float across = Mathf.Abs((y + 0.5f) / h - 0.5f) * 2f;
                float core = Mathf.Exp(-across * across / 0.04f);
                float glow = Mathf.Exp(-across * across / 0.25f) * 0.25f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    float along = Mathf.Pow(Mathf.Sin(u * Mathf.PI), 0.7f);
                    float a = Mathf.Clamp01((core + glow) * along);
                    if (x == 0 || x == w - 1 || y == 0 || y == h - 1) a = 0f;
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            Directory.CreateDirectory(MaterialDir);
            File.WriteAllBytes(StreakPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(StreakPath);
        }
        TextureImporter imp = AssetImporter.GetAtPath(StreakPath) as TextureImporter;
        if (imp == null) throw new Exception("Missing texture " + StreakPath);
        imp.textureType = TextureImporterType.Default;
        imp.alphaIsTransparency = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.mipmapEnabled = true;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(StreakPath);
    }

    private static Material ParticleMaterial(string name, Texture2D tex, Color tint)
    {
        const string shaderName = "Legacy Shaders/Particles/Additive";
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

    // PunchImpactFx drives these through *Multiplier at runtime; in TwoConstants mode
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

    // Speed lines: fast, short-lived stretched billboards fanning out of the contact point back toward the
    // puncher. Their length follows their speed, so they snap out long and shrink as the drag slows them.
    private static void SetupStreaks(ParticleSystem ps, Material mat)
    {
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
        main.startSpeed = ScalableRange(0.5f);
        main.startSize = ScalableRange(0.6f);
        main.startColor = new Color(0.8f, 0.97f, 1f, 1f);
        main.gravityModifier = 0f;
        main.maxParticles = 120;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 75f;
        shape.radius = 0.04f;
        shape.radiusThickness = 0f;    // spawn on the rim so the lines start as a ring, not a dot

        ParticleSystem.LimitVelocityOverLifetimeModule limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 0.5f;
        limit.dampen = 0.15f;

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = Fade(Color.white, 0.4f);

        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.lengthScale = 2f;
        r.velocityScale = 0.035f;
        r.cameraVelocityScale = 0f;
        r.sharedMaterial = mat;
    }
}
#endif
