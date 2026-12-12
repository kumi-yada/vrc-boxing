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

// Adds the way into the BoxingRingWorld arena to the holo room's ring (RingWorldTransition): a start prompt with a
// START pad that shows up while the local player stands in the ring, and the sphere of hex tiles the transition is drawn
// with (HomeGym/HoloHexTransition). The tile mesh is a Goldberg sphere (hexagons plus the 12 unavoidable pentagons)
// generated here, so tiles meet edge to edge with no gaps or overlaps.
// Rerunnable: the RingWorldTransition object under HoloRoom/HoloRing is rebuilt from scratch; nothing else in the
// scene is touched except the ring's WIP notice, which the prompt hides while it is up.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod BoxingRingTransitionBuilder.BuildFromCommandLine -logFile /tmp/ring-transition.log
public static class BoxingRingTransitionBuilder
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string RootName = "RingWorldTransition";
    private const string RingPath = "HoloRoom/HoloRing";
    private const string DestinationName = "BoxingRingWorld";
    private const string NoticeName = "RingNotice";
    private const string MeshPath = "Assets/Models/HoloHexShell.asset";
    private const string MaterialPath = "Assets/Materials/HoloHexTransition.mat";
    private const string SoundDir = "Assets/Sounds";

    // tiles per icosahedron edge: 10f²+2 tiles, about 9° each at 8 (642 tiles, 3.8k triangles)
    private const int Frequency = 8;
    // the ring's apron runs at ±0.81 m around the HoloRing origin
    private static readonly Vector2 RingSize = new Vector2(1.62f, 1.62f);
    // the prompt stands over the ring's back half (the ring is against the north wall), facing the room
    private static readonly Vector3 BoardPosition = new Vector3(0f, 1.6f, 0.5f);
    private static readonly Vector3 ButtonPosition = new Vector3(0f, 1.22f, 0.5f);
    private static readonly Vector2 BoardSize = new Vector2(240f, 96f);
    private static readonly Vector2 ButtonSize = new Vector2(150f, 46f);
    private const float MetersPerUnit = 0.0025f;
    // how far out the hex tiles sit around the eyes
    private const float ShellRadius = 10f;

    private static readonly Type[] ProgramTypes = { typeof(RingWorldTransition), typeof(RingWorldStartButton) };

    [MenuItem("Tools/Boxing Ring/Build World Transition")]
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
            Debug.Log("[BoxingRingTransitionBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[BoxingRingTransitionBuilder] Build failed.\n{ex}");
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
        Transform ring = FindInScene(scene, RingPath);
        if (ring == null) throw new Exception($"Missing {RingPath} in the open scene");
        Transform destination = FindInScene(scene, DestinationName);
        if (destination == null) throw new Exception($"Missing {DestinationName} in the open scene");
        Transform notice = FindInScene(scene, NoticeName);

        Transform old = ring.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

        GameObject root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build boxing ring world transition");
        root.transform.SetParent(ring, false);

        RingWorldTransition transition = UdonSharpUndo.AddComponent<RingWorldTransition>(root);
        transition.ringSize = RingSize;
        transition.shellRadius = ShellRadius;
        transition.destination = destination;
        transition.ropes = ring.Find("Ropes");
        transition.hideWhilePrompt = notice != null ? notice.gameObject : null;

        // heard wherever the player ends up, so it plays flat instead of from the ring
        AudioSource audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 0f;
        audio.volume = 0.8f;
        transition.audioSource = UdonSharpUndo.AddComponent<SfxSource>(root);
        transition.startClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/メニューを開く4.mp3");
        transition.buildClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/データ表示2.mp3");
        transition.doneClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/試合開始のゴング.mp3");
        transition.openClip = transition.startClip;
        transition.closeClip = transition.buildClip;

        transition.shell = BuildShell(root.transform);

        HoloUi.HoloKit kit = HoloUi.LoadKit();
        GameObject prompt = new GameObject("Prompt");
        prompt.transform.SetParent(root.transform, false);
        transition.prompt = prompt;

        HoloUi.Board(kit, prompt.transform, "Board", BoardPosition, Quaternion.identity, BoardSize, MetersPerUnit,
            "BOXING RING", 14f, out TextMeshProUGUI body);
        body.text = "ENTER THE VIRTUAL ARENA";
        transition.bodyText = body;
        transition.titleText = prompt.transform.Find("Board/Title").GetComponent<TextMeshProUGUI>();
        transition.startText = BuildStartButton(kit, prompt.transform, transition);

        UdonSharpEditorUtility.CopyProxyToUdon(transition);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
    }

    // The START pad: a small holo panel with an interactable collider on the default layer (the UI layer is not
    // reliably interactable), so it works with the VR laser, a hand or a desktop click.
    private static TextMeshProUGUI BuildStartButton(HoloUi.HoloKit kit, Transform parent, RingWorldTransition transition)
    {
        GameObject button = new GameObject("StartButton");
        button.transform.SetParent(parent, false);
        button.transform.localPosition = ButtonPosition;
        BoxCollider collider = button.AddComponent<BoxCollider>();
        collider.size = new Vector3(ButtonSize.x * MetersPerUnit, ButtonSize.y * MetersPerUnit, 0.04f);
        // interactable without being something to bump into
        collider.isTrigger = true;

        RingWorldStartButton start = UdonSharpUndo.AddComponent<RingWorldStartButton>(button);
        start.transition = transition;
        UdonSharpEditorUtility.CopyProxyToUdon(start);
        UdonSharpEditorUtility.GetBackingUdonBehaviour(start).interactText = "Start";

        RectTransform canvas = HoloUi.NewWorldCanvas("Canvas", button.transform, ButtonSize, new Vector2(0.5f, 0.5f), MetersPerUnit);
        HoloUi.AddPanelChrome(kit, canvas);
        TextMeshProUGUI label = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Label", canvas), 8f), 20f, HoloUi.GoColor, TextAlignmentOptions.Center);
        label.fontStyle = FontStyles.Bold;
        label.characterSpacing = 12f;
        label.text = "START";
        return label;
    }

    private static Renderer BuildShell(Transform parent)
    {
        GameObject shell = new GameObject("Shell");
        shell.transform.SetParent(parent, false);
        shell.AddComponent<MeshFilter>().sharedMesh = ShellMesh();
        MeshRenderer renderer = shell.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = ShellMaterial();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.allowOcclusionWhenDynamic = false;
        shell.SetActive(false);
        return renderer;
    }

    private static Material ShellMaterial()
    {
        Shader shader = Shader.Find("HomeGym/HoloHexTransition");
        if (shader == null) throw new Exception("Missing shader HomeGym/HoloHexTransition");
        Material m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, MaterialPath);
        }
        m.shader = shader;
        m.SetColor("_Color", HoloMaterials.Cyan * 1.6f);
        m.SetFloat("_Fade", 0f);
        m.SetFloat("_Progress", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // A unit Goldberg sphere: the dual of an icosahedron subdivided `Frequency` times. Every vertex of the subdivided
    // icosahedron becomes one tile whose corners are the centres of the triangles around it. Each tile is a fan from its
    // centre with its front faces turned inward (the viewer sits at the centre); uv0.x runs 0 at the tile centre to 1 on
    // its rim, uv0.y is a per-tile random and uv1 holds the tile centre, for HomeGym/HoloHexTransition.
    private static Mesh ShellMesh()
    {
        BuildGeodesic(Frequency, out List<Vector3> points, out List<int[]> triangles);

        var around = new List<int>[points.Count];
        for (int i = 0; i < points.Count; i++) around[i] = new List<int>(6);
        for (int t = 0; t < triangles.Count; t++)
            foreach (int v in triangles[t]) around[v].Add(t);

        var centroids = new Vector3[triangles.Count];
        for (int t = 0; t < triangles.Count; t++)
        {
            int[] tri = triangles[t];
            centroids[t] = (points[tri[0]] + points[tri[1]] + points[tri[2]]).normalized;
        }

        var vertices = new List<Vector3>();
        var uv0 = new List<Vector4>();
        var uv1 = new List<Vector4>();
        var indices = new List<int>();
        var random = new System.Random(1234);

        for (int i = 0; i < points.Count; i++)
        {
            Vector3 n = points[i];
            Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(n, u);
            List<int> corners = around[i].OrderBy(t => Mathf.Atan2(Vector3.Dot(centroids[t], w), Vector3.Dot(centroids[t], u))).ToList();

            float seed = (float)random.NextDouble();
            Vector4 centre = new Vector4(n.x, n.y, n.z, 0f);
            int first = vertices.Count;
            vertices.Add(n);
            uv0.Add(new Vector4(0f, seed, 0f, 0f));
            uv1.Add(centre);
            foreach (int t in corners)
            {
                vertices.Add(centroids[t]);
                uv0.Add(new Vector4(1f, seed, 0f, 0f));
                uv1.Add(centre);
            }
            for (int k = 0; k < corners.Count; k++)
            {
                int a = first, b = first + 1 + k, c = first + 1 + (k + 1) % corners.Count;
                // Unity's front faces are clockwise as seen, so cross(b - a, c - a) points at the viewer
                Vector3 facing = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (Vector3.Dot(facing, n) > 0f) (b, c) = (c, b);
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
        }

        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (mesh == null)
        {
            mesh = new Mesh();
            AssetDatabase.CreateAsset(mesh, MeshPath);
        }
        mesh.Clear();
        mesh.name = "HoloHexShell";
        mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uv1);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        // the shader centres the sphere on the camera wherever the object is, so it must never be culled
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // Icosahedron with each face cut into frequency² triangles, every point pushed out onto the unit sphere.
    private static void BuildGeodesic(int frequency, out List<Vector3> points, out List<int[]> triangles)
    {
        float p = (1f + Mathf.Sqrt(5f)) * 0.5f;
        Vector3[] ico =
        {
            new Vector3(-1, p, 0), new Vector3(1, p, 0), new Vector3(-1, -p, 0), new Vector3(1, -p, 0),
            new Vector3(0, -1, p), new Vector3(0, 1, p), new Vector3(0, -1, -p), new Vector3(0, 1, -p),
            new Vector3(p, 0, -1), new Vector3(p, 0, 1), new Vector3(-p, 0, -1), new Vector3(-p, 0, 1),
        };
        int[] faces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };

        var found = new Dictionary<Vector3Int, int>();
        var pts = new List<Vector3>();
        int Point(Vector3 v)
        {
            v.Normalize();
            var key = new Vector3Int(Mathf.RoundToInt(v.x * 100000f), Mathf.RoundToInt(v.y * 100000f), Mathf.RoundToInt(v.z * 100000f));
            if (found.TryGetValue(key, out int index)) return index;
            index = pts.Count;
            pts.Add(v);
            found.Add(key, index);
            return index;
        }

        triangles = new List<int[]>();
        for (int f = 0; f < faces.Length; f += 3)
        {
            Vector3 a = ico[faces[f]].normalized, b = ico[faces[f + 1]].normalized, c = ico[faces[f + 2]].normalized;
            var grid = new int[frequency + 1, frequency + 1];
            for (int i = 0; i <= frequency; i++)
                for (int j = 0; j <= frequency - i; j++)
                    grid[i, j] = Point(a + (b - a) * i / frequency + (c - a) * j / frequency);
            for (int i = 0; i < frequency; i++)
            {
                for (int j = 0; j < frequency - i; j++)
                {
                    triangles.Add(new[] { grid[i, j], grid[i + 1, j], grid[i, j + 1] });
                    if (i + j < frequency - 1) triangles.Add(new[] { grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1] });
                }
            }
        }
        points = pts;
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
