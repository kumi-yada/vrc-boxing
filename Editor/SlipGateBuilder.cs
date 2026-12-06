#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Generates the Slip Gate station prefab (Assets/Scenes/SlipGateStation.prefab)
// with the animated sparring dummy (Assets/Models/dummy_target.fbx), its animator
// controller, its placeholder telegraph beeps (Assets/Sounds/SlipGate) and drops one
// instance into the world scene if it is missing. Rerunnable: the prefab is rebuilt
// from scratch and the scene instance keeps its overrides.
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
    private const string ControllerPath = "Assets/Animations/SlipGate/SlipGateDummy.controller";
    private static readonly Vector3 ScenePosition = new Vector3(-6f, 0f, -3f);

    // index = attackType * 2 + rear, matching SlipGateDummy
    private static readonly string[] PunchClips = { "LeadJab", "BackJab", "LeadHook", "BackHook", "LeadUpper", "BackUpper" };
    // the hand bone is the wrist, so stopping it this far short of the eyes puts the glove on the face
    private const float JabWristGap = 0.12f;
    private const float GloveDiameter = 0.15f;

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
        Type[] types = { typeof(SlipGateManager), typeof(SlipGateDummy) };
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
        Material stance = OpaqueMaterial("StanceMat", new Color(0.06f, 0.06f, 0.1f));
        SetEmission(stance, new Color(0.05f, 0.25f, 0.3f));
        Material gloveMat = OpaqueMaterial("Glove", new Color(0.25f, 0.25f, 0.25f));
        SetEmission(gloveMat, Color.black);
        Material zoneMat = FadeMaterial("HeadZone", new Color(0.3f, 0.9f, 1f, 0.06f));
        SetEmission(zoneMat, new Color(0.03f, 0.1f, 0.12f));

        AudioClip[] telegraphClips = GenerateBeeps(out AudioClip dodgeClip);
        AudioClip hitClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        AudioClip startGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        AudioClip endGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合終了のゴング.mp3");

        GameObject dummyModel = DummyModel.LoadModel();
        AnimationClip idleClip = DummyModel.LoadClip(DummyModel.IdleClip);
        AnimationClip[] punchClips = PunchClips.Select(DummyModel.LoadClip).ToArray();
        AnimatorController controller = BuildController(idleClip, punchClips);

        GameObject root = new GameObject("SlipGateStation");
        try
        {
            SlipGateManager manager = UdonSharpUndo.AddComponent<SlipGateManager>(root);
            AudioSource feedback = AddAudio(root, 0.3f);

            Primitive(PrimitiveType.Cylinder, "StanceMat", root.transform, new Vector3(0f, 0.005f, 0f), Vector3.zero, new Vector3(1.2f, 0.005f, 1.2f), stance, ColliderMode.None);

            GameObject zoneGo = Primitive(PrimitiveType.Cube, "HeadZone", root.transform, new Vector3(0f, DefaultHeadY, 0f), Vector3.zero, new Vector3(0.32f, 0.3f, 0.32f), zoneMat, ColliderMode.Trigger);
            zoneGo.layer = 2;

            SlipGateDummy dummy = BuildDummy(root.transform, dummyModel, controller, idleClip, punchClips, gloveMat);

            HoloUi.HoloKit kit = HoloUi.LoadKit();
            Vector3 padPos = new Vector3(0.85f, 1.2f, 0.45f);
            GameObject padGo = HoloUi.PunchButton(kit, root.transform, "StartPad", padPos, HoloUi.Facing(padPos, Vector3.zero),
                new Vector2(100f, 44f), 0.003f, "START", HoloUi.GoColor, out _, out _);
            PunchTarget pad = UdonSharpUndo.AddComponent<PunchTarget>(padGo);
            pad.hitEventReceiver = manager;
            pad.hitEventName = "OnStartPadHit";

            Vector3 boardPos = new Vector3(-1.05f, 1.55f, 0.75f);
            HoloUi.Board(kit, root.transform, "Scoreboard", boardPos, HoloUi.Facing(boardPos, Vector3.zero),
                new Vector2(300f, 170f), 0.0035f, "SLIP GATE", "STATION 03 // DODGE LINK", 14f, out TextMeshProUGUI scoreboard);

            manager.dummy = dummy;
            manager.startPad = pad;
            manager.headZone = zoneGo.GetComponent<BoxCollider>();
            manager.scoreboard = scoreboard;
            manager.textColor = HoloUi.TextColor;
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

    private static SlipGateDummy BuildDummy(Transform parent, GameObject model, AnimatorController controller, AnimationClip idleClip, AnimationClip[] punchClips, Material gloveMat)
    {
        float[] contact = new float[punchClips.Length];
        float[] lengths = new float[punchClips.Length];
        Vector3 jabWrist = Vector3.zero;
        Vector3 jabHips = Vector3.zero;

        // measured on a throwaway copy so sampling never leaves posed bones as overrides on the saved instance
        GameObject probe = UnityEngine.Object.Instantiate(model);
        try
        {
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probe.transform.localScale = Vector3.one;
            Transform hips = DummyModel.FindBone(probe.transform, DummyModel.Hips);
            for (int i = 0; i < punchClips.Length; i++)
            {
                AnimationClip clip = punchClips[i];
                Transform hand = DummyModel.FindBone(probe.transform, i % 2 == 0 ? DummyModel.LeadHand : DummyModel.RearHand);
                lengths[i] = clip.length;
                contact[i] = ContactTime(probe, clip, hand, hips);
                if (i != 0) continue;
                clip.SampleAnimation(probe, contact[i]);
                jabWrist = hand.position;
                jabHips = hips.position;
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(probe);
        }

        Vector3 facing = jabWrist - jabHips;
        facing.y = 0f;
        Quaternion yaw = Quaternion.Euler(0f, Vector3.SignedAngle(facing, Vector3.back, Vector3.up), 0f);
        float scale = DefaultHeadY / Mathf.Max(jabWrist.y, 0.1f);
        Vector3 target = new Vector3(0f, DefaultHeadY, JabWristGap);
        Vector3 rootPos = target - yaw * (jabWrist * scale);
        rootPos.y = 0f;

        // the U# behaviour lives on a plain parent: as an added component on the nested model instance it fails to serialize
        GameObject go = new GameObject("Dummy");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = rootPos;
        go.transform.localRotation = yaw;

        GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(model);
        modelGo.name = "Model";
        modelGo.transform.SetParent(go.transform, false);
        modelGo.transform.localPosition = Vector3.zero;
        modelGo.transform.localRotation = Quaternion.identity;
        modelGo.transform.localScale = Vector3.one * scale;

        Animator animator = modelGo.GetComponent<Animator>();
        if (animator == null) animator = modelGo.AddComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        SlipGateDummy dummy = UdonSharpUndo.AddComponent<SlipGateDummy>(go);
        dummy.animator = animator;
        dummy.leadGlove = AddGlove(DummyModel.FindBone(modelGo.transform, DummyModel.LeadHand), gloveMat);
        dummy.rearGlove = AddGlove(DummyModel.FindBone(modelGo.transform, DummyModel.RearHand), gloveMat);
        dummy.cueSource = AddAudio(go, 0.8f);
        dummy.idleState = "Idle";
        dummy.clipStates = PunchClips.ToArray();
        dummy.contactTimes = contact;
        dummy.clipLengths = lengths;

        for (int i = 0; i < PunchClips.Length; i++)
            Debug.Log($"[SlipGateBuilder] {PunchClips[i]}: contact {contact[i]:0.00}s of {lengths[i]:0.00}s");
        Debug.Log($"[SlipGateBuilder] Dummy scale {scale:0.000}, root {rootPos}, yaw {yaw.eulerAngles.y:0}");
        return dummy;
    }

    // contact = the frame the punching hand is farthest from the hips, i.e. full extension
    private static float ContactTime(GameObject probe, AnimationClip clip, Transform hand, Transform hips)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(clip.length * 120f));
        float best = -1f;
        float bestT = 0f;
        for (int s = 0; s <= steps; s++)
        {
            float t = clip.length * s / steps;
            clip.SampleAnimation(probe, t);
            float d = (hand.position - hips.position).sqrMagnitude;
            if (d <= best) continue;
            best = d;
            bestT = t;
        }
        return bestT;
    }

    private static Renderer AddGlove(Transform hand, Material mat)
    {
        Transform middle = DummyModel.FindBone(hand, hand.name.Replace("Hand", "HandMiddle") + "1");
        GameObject glove = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        glove.name = "TelegraphGlove";
        UnityEngine.Object.DestroyImmediate(glove.GetComponent<Collider>());
        glove.transform.SetParent(hand, false);
        glove.transform.position = Vector3.Lerp(hand.position, middle.position, 0.9f);
        glove.transform.localScale = Vector3.one * (GloveDiameter / Mathf.Max(hand.lossyScale.x, 0.0001f));
        Renderer r = glove.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return r;
    }

    private static AnimatorController BuildController(AnimationClip idleClip, AnimationClip[] punchClips)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
        AssetDatabase.DeleteAsset(ControllerPath);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter(new AnimatorControllerParameter { name = "PunchSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        AnimatorState idle = sm.AddState("Idle");
        idle.motion = idleClip;
        sm.defaultState = idle;
        for (int i = 0; i < punchClips.Length; i++)
        {
            AnimatorState state = sm.AddState(PunchClips[i]);
            state.motion = punchClips[i];
            state.speedParameterActive = true;
            state.speedParameter = "PunchSpeed";
            AnimatorStateTransition back = state.AddTransition(idle);
            back.hasExitTime = true;
            back.exitTime = 1f;
            back.hasFixedDuration = true;
            back.duration = 0.2f;
        }
        EditorUtility.SetDirty(controller);
        return controller;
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

    private enum ColliderMode { None, Trigger }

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
            box.isTrigger = true;
            if (type == PrimitiveType.Cylinder) box.size = new Vector3(1f, 2f, 1f);
        }
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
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
