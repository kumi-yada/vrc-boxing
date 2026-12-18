#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Adds what takes over once the player arrives in the BoxingRingWorld arena (RingArenaSession): the room setup panel
// that follows the player (title, instructions, status line, FINISH / CONFIRM, NEW ROOM and LEAVE pads), the RingRoomBoundary with its wall
// template, two hand markers and the sounds, and hooks it up to the ring's RingWorldTransition.
// The setup happens while the transition's hex tiles still cover the view (queue Overlay+10, ZTest Always), so the
// panel, the walls and the hand markers get their own material copies in Assets/Materials/RingArena drawn after them.
// Rerunnable: the RingArenaSession object under BoxingRingWorld is rebuilt from scratch; the only other change is the
// transition's `session` field.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod RingArenaSessionBuilder.BuildFromCommandLine -logFile /tmp/ring-arena-session.log
public static class RingArenaSessionBuilder
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string RootName = "RingArenaSession";
    private const string DestinationName = "BoxingRingWorld";
    private const string RingPath = "HoloRoom/HoloRing";
    private const string WallMaterialPath = "Assets/Materials/HoloRoom/RoomBoundary.mat";
    private const string AboveDir = "Assets/Materials/RingArena";
    private const string HandMaterialPath = AboveDir + "/HandMarker.mat";
    // after the transition's tiles at Overlay+10
    private const int AboveTransitionQueue = (int)RenderQueue.Overlay + 20;
    private const float HandMarkerSize = 0.07f;
    private const string SoundDir = "Assets/Sounds";

    private static readonly Vector2 BoardSize = new Vector2(240f, 110f);
    private static readonly Vector2 ButtonSize = new Vector2(76f, 36f);
    private const float MetersPerUnit = 0.0022f;
    // button centres below the board's centre, in board units
    private const float ButtonDrop = 85f;
    // three pads in a row under the board: LEAVE, NEW ROOM / RESTART, FINISH / CONFIRM
    private const float ButtonSpread = 82f;

    private static readonly Type[] ProgramTypes = { typeof(RingArenaSession), typeof(RingRoomBoundary), typeof(RingArenaButton) };

    [MenuItem("Tools/Boxing Ring/Build Arena Session")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        // a program asset made just now has no compiled program yet, and adding its component would fail
        UdonSharpCompilerV1.CompileSync();
        Build();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Build();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log("[RingArenaSessionBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[RingArenaSessionBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAssets()
    {
        bool created = false;
        foreach (Type t in ProgramTypes)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = AssetDatabase.FindAssets($"{t.Name} t:MonoScript")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == t.Name);
            if (scriptPath == null) throw new Exception("Missing script for " + t.Name);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    private static void Build()
    {
        Scene scene = SceneManager.GetActiveScene();
        Transform destination = FindInScene(scene, DestinationName);
        if (destination == null) throw new Exception($"Missing {DestinationName} in the open scene");
        Transform ring = FindInScene(scene, RingPath);
        RingWorldTransition transition = ring != null ? ring.GetComponentInChildren<RingWorldTransition>(true) : null;
        if (transition == null) Debug.LogWarning("[RingArenaSessionBuilder] No RingWorldTransition under " + RingPath + "; hook up its session by hand");

        Transform old = destination.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

        GameObject root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build boxing ring arena session");
        root.transform.SetParent(destination, false);

        RingArenaSession session = UdonSharpUndo.AddComponent<RingArenaSession>(root);
        session.returnPoint = ring;

        // the player walks all over the arena, so the sounds play flat instead of from one spot
        AudioSource audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 0f;
        audio.volume = 0.8f;
        SfxSource sfx = UdonSharpUndo.AddComponent<SfxSource>(root);
        session.audioSource = sfx;
        session.calibrateLoopClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/データ表示1.mp3");
        session.heightDoneClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/成功音.wav");
        // the gong comes from the transition once the arena is visible
        session.lockClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/決定ボタンを押す53.mp3");

        EnsureFolder(AboveDir);
        session.boundary = BuildBoundary(root.transform, sfx);
        BuildPanel(root.transform, session);
        session.leftHandMarker = BuildHandMarker(root.transform, "LeftHandMarker");
        session.rightHandMarker = BuildHandMarker(root.transform, "RightHandMarker");

        UdonSharpEditorUtility.CopyProxyToUdon(session);

        if (transition != null)
        {
            Undo.RecordObject(transition, "Hook up the arena session");
            transition.session = session;
            UdonSharpEditorUtility.CopyProxyToUdon(transition);
            EditorUtility.SetDirty(transition);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
    }

    private static RingRoomBoundary BuildBoundary(Transform parent, SfxSource sfx)
    {
        GameObject go = new GameObject("RoomBoundary");
        go.transform.SetParent(parent, false);
        RingRoomBoundary boundary = UdonSharpUndo.AddComponent<RingRoomBoundary>(go);

        // one copy per outline edge is made at runtime; RingRoomBoundary sets its size, grid cells and colour
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
        wall.name = "WallTemplate";
        UnityEngine.Object.DestroyImmediate(wall.GetComponent<Collider>());
        wall.transform.SetParent(go.transform, false);
        Renderer r = wall.GetComponent<Renderer>();
        r.sharedMaterial = WallMaterial(boundary.captureColor);
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        wall.SetActive(false);

        boundary.wallTemplate = r;
        boundary.audioSource = sfx;
        boundary.warnClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/ビープ音3.mp3");
        UdonSharpEditorUtility.CopyProxyToUdon(boundary);
        return boundary;
    }

    // same grid as the training station's play area floor (StationPlayAreaInstaller), lighter so walls stay see-through
    private static Material WallMaterial(Color color)
    {
        Shader shader = Shader.Find("HomeGym/HoloRoomGrid");
        if (shader == null) throw new Exception("Missing shader HomeGym/HoloRoomGrid");
        Material m = AssetDatabase.LoadAssetAtPath<Material>(WallMaterialPath);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, WallMaterialPath);
        }
        m.shader = shader;
        m.color = color;
        m.SetFloat("_Gain", 2.5f);
        m.SetVector("_Cells", new Vector4(8f, 8f, 0f, 0f));
        m.SetFloat("_MajorEvery", 4f);
        m.SetFloat("_LineWidth", 0.03f);
        m.SetFloat("_GridAlpha", 0.3f);
        m.SetFloat("_FrameWidth", 0.01f);
        m.SetFloat("_FrameAlpha", 1.5f);
        m.SetFloat("_ScanSpeed", 0.2f);
        m.SetFloat("_ScanAlpha", 0.4f);
        m.SetFloat("_WaveAlpha", 0f);
        m.SetFloat("_EdgeFade", 0f);
        m.renderQueue = AboveTransitionQueue;
        EditorUtility.SetDirty(m);
        return m;
    }

    // a small holo ball on each hand, the only sign of the hands while the view is black
    private static Transform BuildHandMarker(Transform parent, string name)
    {
        GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = name;
        UnityEngine.Object.DestroyImmediate(ball.GetComponent<Collider>());
        ball.transform.SetParent(parent, false);
        ball.transform.localScale = Vector3.one * HandMarkerSize;
        Renderer r = ball.GetComponent<Renderer>();
        r.sharedMaterial = HandMaterial();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        ball.SetActive(false);
        return ball.transform;
    }

    private static Material HandMaterial()
    {
        Shader shader = Shader.Find("HomeGym/HoloGlove");
        if (shader == null) throw new Exception("Missing shader HomeGym/HoloGlove");
        Material m = AssetDatabase.LoadAssetAtPath<Material>(HandMaterialPath);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, HandMaterialPath);
        }
        m.shader = shader;
        m.color = new Color(0.3f, 0.9f, 1f, 0.6f);
        m.renderQueue = AboveTransitionQueue;
        EditorUtility.SetDirty(m);
        return m;
    }

    // Swaps every UI material under `root` for a copy drawn after the transition's tiles (one copy per material, kept
    // in AboveDir so reruns reuse them).
    private static void DrawAboveTransition(GameObject root)
    {
        Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
        {
            if (g is TMP_Text text) text.fontSharedMaterial = AboveCopy(text.fontSharedMaterial, copies);
            else g.material = AboveCopy(g.material, copies);
            EditorUtility.SetDirty(g);
        }
    }

    private static Material AboveCopy(Material source, Dictionary<Material, Material> copies)
    {
        if (source == null) return null;
        if (copies.TryGetValue(source, out Material done)) return done;
        string path = $"{AboveDir}/{source.name.Replace(" ", "")}AboveTransition.mat";
        Material copy = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (copy == null)
        {
            copy = new Material(source);
            AssetDatabase.CreateAsset(copy, path);
        }
        copy.shader = source.shader;
        copy.CopyPropertiesFromMaterial(source);
        copy.renderQueue = AboveTransitionQueue;
        EditorUtility.SetDirty(copy);
        copies[source] = copy;
        return copy;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
    }

    // The panel the session keeps in front of the player: a board with the instructions and status, and the FINISH and
    // LEAVE pads under it. The panel's forward points away from the player. Built from the overlay kit so nothing in
    // the arena hides it, then moved after the transition's tiles.
    private static void BuildPanel(Transform parent, RingArenaSession session)
    {
        HoloUi.HoloKit kit = HoloUi.OverlayKit(HoloUi.LoadKit());
        GameObject panel = new GameObject("Panel");
        panel.transform.SetParent(parent, false);
        session.panel = panel.transform;

        RectTransform board = HoloUi.Board(kit, panel.transform, "Board", Vector3.zero, Quaternion.identity, BoardSize, MetersPerUnit,
            "ROOM SETUP", 11f, out TextMeshProUGUI body);
        body.text = "RAISE YOUR GUARD, HOLD STILL";
        session.bodyText = body;
        session.titleText = board.Find("Title").GetComponent<TextMeshProUGUI>();

        // the status line sits under the body, above the pips
        RectTransform bodyRt = body.rectTransform;
        bodyRt.offsetMin = new Vector2(bodyRt.offsetMin.x, 34f);
        TextMeshProUGUI status = HoloUi.AddLabel(kit, HoloUi.Place(HoloUi.NewUi("Status", board), 0f, 24f, BoardSize.x - 30f, 16f),
            10f, HoloUi.AccentTextColor, TextAlignmentOptions.Center);
        status.text = "";
        session.statusText = status;

        Vector3 finishPos = new Vector3(ButtonSpread * MetersPerUnit, -ButtonDrop * MetersPerUnit, 0f);
        Vector3 leavePos = new Vector3(-ButtonSpread * MetersPerUnit, -ButtonDrop * MetersPerUnit, 0f);
        session.finishButton = BuildButton(kit, panel.transform, "FinishButton", finishPos, session, "_FinishRoom", "Finish",
            "FINISH", HoloUi.GoColor, out TextMeshProUGUI finishLabel);
        session.finishText = finishLabel;
        Vector3 newRoomPos = new Vector3(0f, -ButtonDrop * MetersPerUnit, 0f);
        session.newRoomButton = BuildButton(kit, panel.transform, "NewRoomButton", newRoomPos, session, "_NewRoom", "New room",
            "NEW ROOM", HoloUi.AccentTextColor, out TextMeshProUGUI newRoomLabel);
        session.newRoomText = newRoomLabel;
        session.newRoomButton.SetActive(false);
        session.leaveButton = BuildButton(kit, panel.transform, "LeaveButton", leavePos, session, "_Leave", "Leave",
            "LEAVE", HoloUi.StopColor, out TextMeshProUGUI leaveLabel);
        session.leaveText = leaveLabel;
        session.finishButton.SetActive(false);
        DrawAboveTransition(panel);
        panel.SetActive(false);
    }

    // A pad with an interactable collider on the default layer (the UI layer is not reliably interactable), so it works
    // with the VR laser, a hand or a desktop click. Same build as the ring's START pad.
    private static GameObject BuildButton(HoloUi.HoloKit kit, Transform parent, string name, Vector3 position,
        RingArenaSession session, string eventName, string interactText, string text, Color color, out TextMeshProUGUI label)
    {
        GameObject button = new GameObject(name);
        button.transform.SetParent(parent, false);
        button.transform.localPosition = position;
        BoxCollider collider = button.AddComponent<BoxCollider>();
        collider.size = new Vector3(ButtonSize.x * MetersPerUnit, ButtonSize.y * MetersPerUnit, 0.04f);
        collider.isTrigger = true;

        RingArenaButton script = UdonSharpUndo.AddComponent<RingArenaButton>(button);
        script.session = session;
        script.eventName = eventName;
        UdonSharpEditorUtility.CopyProxyToUdon(script);
        UdonSharpEditorUtility.GetBackingUdonBehaviour(script).interactText = interactText;

        RectTransform canvas = HoloUi.NewWorldCanvas("Canvas", button.transform, ButtonSize, new Vector2(0.5f, 0.5f), MetersPerUnit);
        HoloUi.AddPanelChrome(kit, canvas);
        label = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Label", canvas), 5f), 12f, color, TextAlignmentOptions.Center);
        label.fontStyle = FontStyles.Bold;
        label.characterSpacing = 6f;
        label.text = text;
        return button;
    }

    // `path` from a root object of the scene (inactive objects included), or the first object named `path` anywhere.
    private static Transform FindInScene(Scene scene, string path)
    {
        string[] parts = path.Split('/');
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name != parts[0]) continue;
            Transform t = parts.Length > 1 ? go.transform.Find(string.Join("/", parts.Skip(1))) : go.transform;
            if (t != null) return t;
        }
        if (parts.Length > 1) return null;
        foreach (GameObject go in scene.GetRootGameObjects())
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                if (t.name == path) return t;
        return null;
    }
}
#endif
