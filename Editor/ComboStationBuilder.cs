#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Generates the placeholder Combo Cutter booth prefab (Assets/Scenes/ComboStation.prefab)
// and drops one instance into the world scene if it is missing. Rerunnable: the
// prefab is rebuilt from scratch and the scene instance keeps its overrides.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod ComboStationBuilder.BuildFromCommandLine -logFile /tmp/combo-build.log
public static class ComboStationBuilder
{
    private const string PrefabPath = "Assets/Scenes/ComboStation.prefab";
    private const string MaterialDir = "Assets/Materials/ComboStation";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private static readonly Vector3 ScenePosition = new Vector3(3f, 0f, 1.02f);

    private static readonly Color Cyan = new Color(0.1f, 0.95f, 1f, 1f);
    // the head bone sits at the base of the skull, a little under eye height
    private const float CoachHeadHeight = 1.55f;
    // where the punch zone sat in front of the player before the coach had a guard
    private const float ZoneDistance = 0.73f;
    // the hand bone is the wrist, so this also covers the glove in front of it
    private const float GloveClearance = 0.12f;

    [MenuItem("Tools/Combo Station/Build Prefab")]
    public static void BuildMenu()
    {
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
            Debug.Log("[ComboStationBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[ComboStationBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAssets()
    {
        Type[] types =
        {
            typeof(ComboStationManager), typeof(ComboStationTarget), typeof(ComboHoloCoach),
            typeof(ComboMarquee), typeof(ComboCuePlayer),
        };
        bool created = false;
        foreach (Type t in types)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = $"Assets/Scripts/ComboStation/{t.Name}.cs";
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
        Material holo = FadeMaterial("Holo", new Color(0.2f, 0.85f, 1f, 0.35f), 0.8f);
        Material zoneMat = FadeMaterial("Zone", new Color(0.1f, 0.3f, 0.35f, 0.15f), 1f);
        Material beam = FadeMaterial("Beam", new Color(0.2f, 0.85f, 1f, 0.06f), 0.3f);
        Material projector = OpaqueMaterial("Projector", new Color(0.05f, 0.1f, 0.12f), Cyan * 1.5f);
        Material matMat = OpaqueMaterial("StanceMat", new Color(0.06f, 0.06f, 0.1f), new Color(0.05f, 0.25f, 0.3f));

        GameObject root = new GameObject("ComboStation");
        try
        {
            ComboStationManager manager = UdonSharpUndo.AddComponent<ComboStationManager>(root);
            ComboCuePlayer cues = UdonSharpUndo.AddComponent<ComboCuePlayer>(root);
            AudioSource audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.minDistance = 1.5f;
            audio.maxDistance = 10f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            WireCues(cues, audio);

            Primitive(PrimitiveType.Cylinder, "StanceMat", root.transform,
                new Vector3(0f, 0.005f, 0f), Vector3.zero, new Vector3(1.2f, 0.005f, 1.2f), matMat, false);

            // the coach faces -z, toward the player standing on the mat at the origin
            GameObject coachGo = new GameObject("HoloCoach");
            coachGo.transform.SetParent(root.transform, false);
            GameObject body = new GameObject("Body");
            body.transform.SetParent(coachGo.transform, false);
            Transform b = body.transform;
            Transform head = BuildCoachModel(b, holo, out Renderer[] coachRenderers, out float guardFront);

            // the zone floats just in front of the guard, and the coach stands back so the zone keeps its reach
            float zoneZ = Mathf.Min(-0.17f, guardFront - GloveClearance);
            float coachZ = ZoneDistance - zoneZ;
            coachGo.transform.localPosition = new Vector3(0f, 0f, coachZ);
            Primitive(PrimitiveType.Cylinder, "ProjectorDisc", root.transform,
                new Vector3(0f, 0.02f, coachZ), Vector3.zero, new Vector3(0.7f, 0.02f, 0.7f), projector, false);
            Primitive(PrimitiveType.Cylinder, "ProjectorBeam", root.transform,
                new Vector3(0f, 0.5f, coachZ), Vector3.zero, new Vector3(0.55f, 0.48f, 0.55f), beam, false);

            ComboHoloCoach coach = UdonSharpUndo.AddComponent<ComboHoloCoach>(coachGo);
            coach.body = b;
            coach.head = head;
            coach.bodyRenderers = coachRenderers;

            GameObject zoneGo = Primitive(PrimitiveType.Cube, "TargetZone", b, new Vector3(0f, StationPlayArea.PUNCH_HEIGHT, zoneZ), Vector3.zero, new Vector3(0.34f, 0.3f, 0.06f), zoneMat, true);
            ComboStationTarget zone = PunchableTarget(zoneGo, manager);

            HoloUi.HoloKit kit = HoloUi.LoadKit();
            Vector3 padPos = new Vector3(0.85f, 1.2f, 0.45f);
            GameObject padGo = HoloUi.PunchButton(kit, root.transform, "RestartPad", padPos, HoloUi.Facing(padPos, Vector3.zero),
                new Vector2(100f, 44f), 0.003f, "START", HoloUi.Cyan, out Image padFill, out Image padFrame);
            ComboStationTarget pad = PunchableTarget(padGo, manager);
            pad.isRestartPad = true;
            pad.squashAmount = 0.1f;
            pad.tintFill = padFill;
            pad.tintFrame = padFrame;
            pad.darkColor = HoloUi.WithAlpha(HoloUi.Cyan, 0.2f);
            pad.litColor = HoloUi.WithAlpha(HoloUi.GoColor, 0.9f);

            ComboMarquee marquee = BuildMarquee(kit, root.transform, coachZ + 0.25f);

            Vector3 boardPos = new Vector3(-1.05f, 1.55f, 0.75f);
            HoloUi.Board(kit, root.transform, "Scoreboard", boardPos, HoloUi.Facing(boardPos, Vector3.zero),
                new Vector2(280f, 150f), 0.0035f, "COMBO CUTTER", "STATION 02 // COMBO LINK", 14f, out TextMeshProUGUI scoreboard);

            manager.zone = zone;
            manager.restartPad = pad;
            manager.coach = coach;
            manager.marquee = marquee;
            manager.cues = cues;
            manager.scoreboard = scoreboard;
            manager.playArea = StationPlayAreaInstaller.Install(root.transform, Vector3.zero, StationPlayAreaInstaller.ComboAreaSize);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        if (placeInScene) PlaceInScene();
    }

    // The dummy is frozen in its guard pose at build time and gets no animator controller, so ComboHoloCoach
    // alone moves it: the body bob/sway and the head mock would otherwise be overwritten every frame.
    private static Transform BuildCoachModel(Transform body, Material holo, out Renderer[] renderers, out float guardFront)
    {
        GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(DummyModel.LoadModel());
        modelGo.name = "Model";
        modelGo.transform.SetParent(body, false);
        modelGo.transform.localPosition = Vector3.zero;
        modelGo.transform.localRotation = Quaternion.identity;
        modelGo.transform.localScale = Vector3.one;
        Animator animator = modelGo.GetComponent<Animator>();
        if (animator != null) animator.runtimeAnimatorController = null;

        DummyModel.LoadClip(DummyModel.IdleClip).SampleAnimation(modelGo, 0f);
        Transform hips = DummyModel.FindBone(modelGo.transform, DummyModel.Hips);
        Transform head = DummyModel.FindBone(modelGo.transform, DummyModel.Head);
        Vector3 guard = (DummyModel.FindBone(modelGo.transform, DummyModel.LeadHand).position
            + DummyModel.FindBone(modelGo.transform, DummyModel.RearHand).position) * 0.5f;

        Vector3 facing = body.InverseTransformVector(guard - hips.position);
        facing.y = 0f;
        Quaternion yaw = Quaternion.Euler(0f, Vector3.SignedAngle(facing, Vector3.back, Vector3.up), 0f);
        float scale = CoachHeadHeight / Mathf.Max(body.InverseTransformPoint(head.position).y, 0.1f);
        modelGo.transform.localRotation = yaw;
        modelGo.transform.localScale = Vector3.one * scale;
        Vector3 hipsLocal = body.InverseTransformPoint(hips.position);
        modelGo.transform.localPosition = new Vector3(-hipsLocal.x, 0f, -hipsLocal.z);

        guardFront = Mathf.Min(body.InverseTransformPoint(DummyModel.FindBone(modelGo.transform, DummyModel.LeadHand).position).z,
            body.InverseTransformPoint(DummyModel.FindBone(modelGo.transform, DummyModel.RearHand).position).z);
        Debug.Log($"[ComboStationBuilder] Coach scale {scale:0.000}, yaw {yaw.eulerAngles.y:0}, guard front {guardFront:0.00}");

        renderers = modelGo.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer r in renderers)
        {
            r.sharedMaterials = Enumerable.Repeat(holo, r.sharedMaterials.Length).ToArray();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        return head;
    }

    // title on top, one flip card per punch below; ComboMarquee tints the card fill and frame
    private static ComboMarquee BuildMarquee(HoloUi.HoloKit kit, Transform parent, float z)
    {
        Vector2 size = new Vector2(300f, 150f);
        RectTransform board = HoloUi.NewWorldCanvas("Marquee", parent, size, new Vector2(0.5f, 0.5f), 0.005f);
        board.localPosition = new Vector3(0f, 2.3f, z);
        board.localRotation = Quaternion.Euler(-15f, 0f, 0f);
        HoloUi.AddPanelChrome(kit, board);
        TextMeshProUGUI title = HoloUi.AddLabel(kit, HoloUi.Place(HoloUi.NewUi("Title", board), 0f, size.y - 20f, size.x - 30f, 18f), 15f, HoloUi.AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        HoloUi.AddDivider(kit, board, size.y - 34f, size.x - 24f);

        ComboMarquee marquee = UdonSharpUndo.AddComponent<ComboMarquee>(board.gameObject);
        marquee.title = title;
        marquee.cards = new Transform[3];
        marquee.cardFaces = new Image[3];
        marquee.cardFrames = new Image[3];
        marquee.cardIcons = new TMP_Text[3];
        marquee.cardLabels = new TMP_Text[3];
        for (int i = 0; i < 3; i++)
        {
            RectTransform card = HoloUi.Place(HoloUi.NewUi("Card" + (i + 1), board), (i - 1) * 90f, 56f, 76f, 84f);
            marquee.cards[i] = card;
            marquee.cardFaces[i] = HoloUi.AddSliced(HoloUi.Stretch(HoloUi.NewUi("Fill", card)), kit.Panel, kit.Fill, HoloUi.PanelColor, HoloUi.PadSliceScale);
            marquee.cardFrames[i] = HoloUi.AddSliced(HoloUi.Stretch(HoloUi.NewUi("Frame", card)), kit.Glow, kit.Frame, HoloUi.Cyan, HoloUi.PadSliceScale);
            TextMeshProUGUI icon = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Icon", card), 4f, 22f, 4f, 4f), 48f, HoloUi.TextColor, TextAlignmentOptions.Center);
            icon.fontStyle = FontStyles.Bold;
            icon.text = "J";
            TextMeshProUGUI label = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Label", card), 4f, 6f, 4f, 64f), 10f, HoloUi.DimTextColor, TextAlignmentOptions.Center);
            label.characterSpacing = 8f;
            label.text = "JAB";
            marquee.cardIcons[i] = icon;
            marquee.cardLabels[i] = label;
        }
        return marquee;
    }

    private static ComboStationTarget PunchableTarget(GameObject go, ComboStationManager manager)
    {
        PunchTarget punch = UdonSharpUndo.AddComponent<PunchTarget>(go);
        ComboStationTarget target = UdonSharpUndo.AddComponent<ComboStationTarget>(go);
        target.manager = manager;
        punch.hitEventReceiver = target;
        punch.hitEventName = "OnTargetHit";
        return target;
    }

    private static void WireCues(ComboCuePlayer cues, AudioSource audio)
    {
        AudioClip hit = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        AudioClip startGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        AudioClip endGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合終了のゴング.mp3");
        cues.source = audio;
        cues.clips = new AudioClip[ComboCuePlayer.CUE_COUNT];
        cues.pitches = new float[ComboCuePlayer.CUE_COUNT];
        cues.volumes = new float[ComboCuePlayer.CUE_COUNT];
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_START, hit, 1.6f, 0.4f);
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_RETRY, hit, 0.7f, 0.5f);
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_DONE, startGong, 1.4f, 0.6f);
        SetCue(cues, ComboCuePlayer.CUE_ANNOUNCE, hit, 2.0f, 0.35f);
        SetCue(cues, ComboCuePlayer.CUE_STEP_LIT, hit, 2.6f, 0.15f);
        SetCue(cues, ComboCuePlayer.CUE_PERFECT, hit, 1.25f, 1f);
        SetCue(cues, ComboCuePlayer.CUE_GOOD, hit, 0.95f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_MISS, endGong, 0.6f, 0.7f);
        SetCue(cues, ComboCuePlayer.CUE_COMBO_LANDED, startGong, 1.2f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_GUARD_READY, hit, 3f, 0.12f);
        SetCue(cues, ComboCuePlayer.CUE_RUN_COMPLETE, endGong, 1f, 1f);
        SetCue(cues, ComboCuePlayer.CUE_RESTART, startGong, 1f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_VR_ONLY, hit, 0.5f, 0.5f);
    }

    private static void SetCue(ComboCuePlayer cues, int id, AudioClip clip, float pitch, float volume)
    {
        cues.clips[id] = clip;
        cues.pitches[id] = pitch;
        cues.volumes[id] = volume;
    }

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == "ComboStation") return;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = ScenePosition;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat, bool triggerBox)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        // holograms and props must never block the player; only punch targets keep a (trigger) collider
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        if (triggerBox)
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

    private static Material FadeMaterial(string name, Color color, float emission)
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
        SetEmission(m, new Color(color.r, color.g, color.b) * emission);
        return m;
    }

    private static Material OpaqueMaterial(string name, Color color, Color emission)
    {
        Material m = LoadOrCreate(name);
        m.color = color;
        SetEmission(m, emission);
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
        string path = $"{MaterialDir}/Combo{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
#endif
