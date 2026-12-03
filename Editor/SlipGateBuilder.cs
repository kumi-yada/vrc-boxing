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

// Generates the gray-box Slip Gate booth prefab (Assets/Scenes/SlipGateStation.prefab),
// its placeholder telegraph beeps (Assets/Sounds/SlipGate) and drops one instance
// into the world scene if it is missing. Rerunnable: the prefab is rebuilt from
// scratch and the scene instance keeps its overrides.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod SlipGateBuilder.BuildFromCommandLine -logFile /tmp/slipgate-build.log
public static class SlipGateBuilder
{
    private const string PrefabPath = "Assets/Scenes/SlipGateStation.prefab";
    private const string MaterialDir = "Assets/Materials/SlipGate";
    private const string SoundDir = "Assets/Sounds/SlipGate";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private static readonly Vector3 ScenePosition = new Vector3(-6f, 0f, -3f);

    private static readonly Color Cyan = new Color(0f, 0.95f, 1f, 1f);
    private static readonly Color Orange = new Color(1f, 0.5f, 0f, 1f);
    private static readonly Color Magenta = new Color(1f, 0f, 0.85f, 1f);

    private const float DefaultHeadY = StationPlayArea.PLAY_EYE_HEIGHT;
    private const int SampleRate = 44100;

    [MenuItem("Tools/Slip Gate/Build Prefab")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        Build(true);
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            Build(true);
            AssetDatabase.SaveAssets();
            Debug.Log("[SlipGateBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SlipGateBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAssets()
    {
        Type[] types = { typeof(SlipGateManager), typeof(SlipGateArm), typeof(SlipGateWeaveBars) };
        bool created = false;
        foreach (Type t in types)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = $"Assets/Scripts/SlipGate/{t.Name}.cs";
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (script == null) throw new Exception("Missing script " + scriptPath);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    private static void Build(bool placeInScene)
    {
        Directory.CreateDirectory(MaterialDir);
        Material floor = OpaqueMaterial("Floor", new Color(0.32f, 0.32f, 0.32f));
        Material stance = OpaqueMaterial("Stance", new Color(0.5f, 0.5f, 0.5f));
        Material fence = OpaqueMaterial("Fence", new Color(0.45f, 0.45f, 0.45f));
        Material rail = OpaqueMaterial("Rail", new Color(0.22f, 0.22f, 0.22f));
        Material armMat = OpaqueMaterial("Arm", new Color(0.58f, 0.58f, 0.58f));
        Material mittMat = OpaqueMaterial("Mitt", new Color(0.8f, 0.8f, 0.8f));
        Material bandMat = OpaqueMaterial("Band", new Color(0.25f, 0.25f, 0.25f));
        SetEmission(bandMat, Color.black);
        Material padMat = OpaqueMaterial("Pad", new Color(0.62f, 0.62f, 0.62f));
        Material buttonMat = OpaqueMaterial("ComfortButton", new Color(0.42f, 0.42f, 0.42f));
        Material board = OpaqueMaterial("Board", new Color(0.05f, 0.05f, 0.05f));
        Material zoneMat = FadeMaterial("HeadZone", new Color(0.7f, 0.7f, 0.7f, 0.12f));
        Material barMat = OpaqueMaterial("WeaveBar", Orange);
        SetEmission(barMat, Orange * 0.6f);

        AudioClip[] telegraphClips = GenerateBeeps(out AudioClip dodgeClip);
        AudioClip hitClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        AudioClip startGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        AudioClip endGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合終了のゴング.mp3");

        GameObject root = new GameObject("SlipGateStation");
        try
        {
            SlipGateManager manager = UdonSharpUndo.AddComponent<SlipGateManager>(root);
            AudioSource feedback = AddAudio(root, 0.3f);

            Primitive(PrimitiveType.Cube, "Floor", root.transform, new Vector3(0f, 0.01f, 1f), Vector3.zero, new Vector3(2f, 0.02f, 4f), floor, ColliderMode.None);
            Primitive(PrimitiveType.Cube, "StanceMark", root.transform, new Vector3(0f, 0.022f, 0f), Vector3.zero, new Vector3(0.5f, 0.005f, 0.5f), stance, ColliderMode.None);
            Primitive(PrimitiveType.Cube, "FenceL", root.transform, new Vector3(-1.04f, 0.5f, 1f), Vector3.zero, new Vector3(0.08f, 1f, 4f), fence, ColliderMode.Solid);
            Primitive(PrimitiveType.Cube, "FenceR", root.transform, new Vector3(1.04f, 0.5f, 1f), Vector3.zero, new Vector3(0.08f, 1f, 4f), fence, ColliderMode.Solid);
            Primitive(PrimitiveType.Cube, "EndWall", root.transform, new Vector3(0f, 1.4f, 3.05f), Vector3.zero, new Vector3(2.16f, 2.8f, 0.1f), fence, ColliderMode.Solid);

            GameObject zoneGo = Primitive(PrimitiveType.Cube, "HeadZone", root.transform, new Vector3(0f, DefaultHeadY, 0f), Vector3.zero, new Vector3(0.32f, 0.3f, 0.32f), zoneMat, ColliderMode.Trigger);
            zoneGo.layer = 2;

            SlipGateArm left = BuildArm("ArmL", root.transform, new Vector3(-0.6f, StationPlayAreaInstaller.SlipGateSideArmHeight, 0f), rail, armMat, mittMat, bandMat);
            SlipGateArm center = BuildArm("ArmC", root.transform, new Vector3(0f, StationPlayAreaInstaller.SlipGateCenterArmHeight, 0f), rail, armMat, mittMat, bandMat);
            SlipGateArm right = BuildArm("ArmR", root.transform, new Vector3(0.6f, StationPlayAreaInstaller.SlipGateSideArmHeight, 0f), rail, armMat, mittMat, bandMat);

            Primitive(PrimitiveType.Cube, "StartPost", root.transform, new Vector3(0.7f, 0.48f, 0.3f), Vector3.zero, new Vector3(0.08f, 0.96f, 0.08f), fence, ColliderMode.None);
            GameObject padGo = Primitive(PrimitiveType.Cylinder, "StartPad", root.transform, new Vector3(0.7f, 1f, 0.3f), Vector3.zero, new Vector3(0.3f, 0.04f, 0.3f), padMat, ColliderMode.Trigger);
            padGo.GetComponent<BoxCollider>().size = new Vector3(1f, 3f, 1f);
            PunchTarget pad = UdonSharpUndo.AddComponent<PunchTarget>(padGo);
            pad.hitEventReceiver = manager;
            pad.hitEventName = "OnStartPadHit";
            Text("StartLabel", root.transform, new Vector3(0.7f, 1.16f, 0.3f), Vector3.zero, "START", 0.6f, new Vector2(0.5f, 0.15f));

            GameObject buttonGo = Primitive(PrimitiveType.Cylinder, "ComfortButton", root.transform, new Vector3(-0.6f, 0.02f, -0.55f), Vector3.zero, new Vector3(0.4f, 0.02f, 0.4f), buttonMat, ColliderMode.None);
            TMP_Text comfortLabel = Text("ComfortLabel", root.transform, new Vector3(-0.6f, 0.05f, -0.55f), new Vector3(90f, 0f, 0f), "WEAVE BARS\nON", 0.45f, new Vector2(0.38f, 0.2f));

            GameObject boardGo = new GameObject("Scoreboard");
            boardGo.transform.SetParent(root.transform, false);
            boardGo.transform.localPosition = new Vector3(0f, 2.3f, 2.98f);
            Primitive(PrimitiveType.Cube, "Backboard", boardGo.transform, new Vector3(0f, 0f, 0.02f), Vector3.zero, new Vector3(1.9f, 0.8f, 0.02f), board, ColliderMode.None);
            TMP_Text scoreboard = Text("Text", boardGo.transform, Vector3.zero, Vector3.zero, "SLIP GATE", 0.8f, new Vector2(1.8f, 0.75f));

            GameObject weaveGo = new GameObject("WeaveBars");
            weaveGo.transform.SetParent(root.transform, false);
            weaveGo.transform.localPosition = new Vector3(0f, DefaultHeadY, 2.9f);
            SlipGateWeaveBars weave = UdonSharpUndo.AddComponent<SlipGateWeaveBars>(weaveGo);
            weave.cueSource = AddAudio(weaveGo, 0.8f);
            weave.manager = manager;
            const int barCount = 4;
            weave.bars = new Transform[barCount];
            weave.barColliders = new BoxCollider[barCount];
            for (int i = 0; i < barCount; i++)
            {
                GameObject bar = Primitive(PrimitiveType.Cube, "Bar" + (i + 1), weaveGo.transform, Vector3.zero, Vector3.zero, new Vector3(1.96f, 0.15f, 0.15f), barMat, ColliderMode.Trigger);
                bar.layer = 2;
                bar.SetActive(false);
                weave.bars[i] = bar.transform;
                weave.barColliders[i] = bar.GetComponent<BoxCollider>();
            }

            manager.leftArm = left;
            manager.centerArm = center;
            manager.rightArm = right;
            manager.weaveBars = weave;
            manager.startPad = pad;
            manager.headZone = zoneGo.GetComponent<BoxCollider>();
            manager.comfortButton = buttonGo.transform;
            manager.comfortLabel = comfortLabel;
            manager.scoreboard = scoreboard;
            manager.feedbackSource = feedback;
            manager.dodgeClip = dodgeClip;
            manager.hitClip = hitClip;
            manager.roundStartClip = startGong;
            manager.runEndClip = endGong;
            manager.telegraphColors = new[] { Cyan, Orange, Magenta };
            manager.telegraphClips = telegraphClips;
            manager.windowCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
            manager.playArea = StationPlayAreaInstaller.Install(root.transform, StationPlayAreaInstaller.SlipGateAreaCenter, StationPlayAreaInstaller.SlipGateAreaSize);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        if (placeInScene) PlaceInScene();
    }

    private static SlipGateArm BuildArm(string name, Transform parent, Vector3 railOrigin, Material rail, Material armMat, Material mittMat, Material bandMat)
    {
        GameObject armRoot = new GameObject(name);
        armRoot.transform.SetParent(parent, false);
        Transform t = armRoot.transform;

        Primitive(PrimitiveType.Cube, "Rail", t, new Vector3(railOrigin.x, railOrigin.y + 0.11f, 2f), Vector3.zero, new Vector3(0.06f, 0.06f, 1.8f), rail, ColliderMode.None);
        Transform rest = Empty("CarriageRest", t, new Vector3(railOrigin.x, railOrigin.y, 2.6f));
        Transform strike = Empty("CarriageStrike", t, new Vector3(railOrigin.x, railOrigin.y, 1.15f));
        GameObject carriage = Primitive(PrimitiveType.Cube, "Carriage", t, rest.localPosition, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), rail, ColliderMode.None);
        GameObject shaft = Primitive(PrimitiveType.Capsule, "Shaft", t, rest.localPosition + new Vector3(0f, 0f, -0.15f), new Vector3(90f, 0f, 0f), new Vector3(0.14f, 0.15f, 0.14f), armMat, ColliderMode.None);
        GameObject mitt = Primitive(PrimitiveType.Sphere, "Mitt", t, rest.localPosition + new Vector3(0f, 0f, -0.3f), Vector3.zero, new Vector3(0.17f, 0.17f, 0.17f), mittMat, ColliderMode.None);
        GameObject band = Primitive(PrimitiveType.Cylinder, "WristBand", t, rest.localPosition + new Vector3(0f, 0f, -0.19f), new Vector3(90f, 0f, 0f), new Vector3(0.13f, 0.025f, 0.13f), bandMat, ColliderMode.None);

        SlipGateArm arm = UdonSharpUndo.AddComponent<SlipGateArm>(armRoot);
        arm.carriage = carriage.transform;
        arm.carriageRest = rest;
        arm.carriageStrike = strike;
        arm.shaft = shaft.transform;
        arm.mitt = mitt.transform;
        arm.band = band.transform;
        arm.bandRenderer = band.GetComponent<Renderer>();
        arm.cueSource = AddAudio(carriage, 0.8f);
        arm.windUpCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        arm.sweepCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(1f, 1f, 2f, 2f));
        return arm;
    }

    private static AudioSource AddAudio(GameObject go, float spatial)
    {
        AudioSource audio = go.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = spatial;
        audio.minDistance = 1.5f;
        audio.maxDistance = 12f;
        audio.rolloffMode = AudioRolloffMode.Linear;
        return audio;
    }

    // one distinct placeholder tone per telegraph type, so each is identifiable without looking
    private static AudioClip[] GenerateBeeps(out AudioClip dodgeClip)
    {
        Directory.CreateDirectory(SoundDir);
        AudioClip slip = Beep("telegraph_slip", 1320f, 1320f, 0.06f, 2, 0.04f);
        AudioClip duck = Beep("telegraph_duck", 520f, 260f, 0.2f, 1, 0f);
        AudioClip lean = Beep("telegraph_leanback", 620f, 1240f, 0.2f, 1, 0f);
        dodgeClip = Beep("dodge_tick", 1760f, 1760f, 0.035f, 1, 0f);
        return new[] { slip, duck, lean };
    }

    private static AudioClip Beep(string name, float f0, float f1, float pulse, int pulses, float gap)
    {
        string path = $"{SoundDir}/{name}.wav";
        int pulseSamples = Mathf.RoundToInt(pulse * SampleRate);
        int gapSamples = Mathf.RoundToInt(gap * SampleRate);
        int total = pulses * pulseSamples + (pulses - 1) * gapSamples;
        short[] data = new short[total];
        int fade = Mathf.Min(SampleRate / 200, pulseSamples / 2);
        int w = 0;
        for (int p = 0; p < pulses; p++)
        {
            double phase = 0;
            for (int i = 0; i < pulseSamples; i++)
            {
                float k = (float)i / pulseSamples;
                phase += 2.0 * Math.PI * Mathf.Lerp(f0, f1, k) / SampleRate;
                float env = Mathf.Min(1f, Mathf.Min(i, pulseSamples - 1 - i) / (float)Mathf.Max(fade, 1));
                data[w++] = (short)(Math.Sin(phase) * env * 0.6 * short.MaxValue);
            }
            if (p < pulses - 1) w += gapSamples;
        }
        WriteWav(path, data);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }

    private static void WriteWav(string path, short[] samples)
    {
        using (BinaryWriter bw = new BinaryWriter(File.Create(path)))
        {
            int dataBytes = samples.Length * 2;
            bw.Write(new[] { 'R', 'I', 'F', 'F' });
            bw.Write(36 + dataBytes);
            bw.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)1);
            bw.Write(SampleRate);
            bw.Write(SampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(new[] { 'd', 'a', 't', 'a' });
            bw.Write(dataBytes);
            foreach (short s in samples) bw.Write(s);
        }
    }

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == "SlipGateStation") return;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = ScenePosition;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private enum ColliderMode { None, Trigger, Solid }

    private static Transform Empty(string name, Transform parent, Vector3 pos)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        return go.transform;
    }

    private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat, ColliderMode mode)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        if (mode != ColliderMode.None)
        {
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = mode == ColliderMode.Trigger;
            if (type == PrimitiveType.Cylinder) box.size = new Vector3(1f, 2f, 1f);
        }
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    private static TMP_Text Text(string name, Transform parent, Vector3 pos, Vector3 euler, string text, float size, Vector2 rect)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        TextMeshPro tmp = go.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = size;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Overflow;
        tmp.richText = true;
        tmp.color = Color.white;
        tmp.rectTransform.sizeDelta = rect;
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        return tmp;
    }

    private static Material FadeMaterial(string name, Color color)
    {
        Material m = LoadOrCreate(name);
        m.SetFloat("_Mode", 2f);
        m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.color = color;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material OpaqueMaterial(string name, Color color)
    {
        Material m = LoadOrCreate(name);
        m.color = color;
        m.DisableKeyword("_EMISSION");
        EditorUtility.SetDirty(m);
        return m;
    }

    private static void SetEmission(Material m, Color emission)
    {
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.SetColor("_EmissionColor", emission);
        EditorUtility.SetDirty(m);
    }

    private static Material LoadOrCreate(string name)
    {
        string path = $"{MaterialDir}/Slip{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
#endif
