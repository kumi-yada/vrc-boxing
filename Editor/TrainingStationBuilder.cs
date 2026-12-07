#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Generates the training station prefab (Assets/Scenes/TrainingStation.prefab): one stance mat, play area and holo
// projector shared by the Reaction, Combo and Slip Gate modes, plus the START pad and the mode pads that pick and start
// one. They stand in the dummy's place until a game starts: START first, then the mode pads.
// Places one instance in the world scene where the three separate stations used to stand, removing them.
// Rerunnable: the prefab is rebuilt from scratch and the scene instance keeps its overrides.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod TrainingStationBuilder.BuildFromCommandLine -logFile /tmp/training-build.log
public static class TrainingStationBuilder
{
    private const string PrefabPath = "Assets/Scenes/TrainingStation.prefab";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string RootName = "TrainingStation";
    private static readonly Vector3 ScenePosition = new Vector3(4.2f, 0f, 0f);
    private static readonly Quaternion SceneRotation = Quaternion.Euler(0f, 90f, 0f);
    private static readonly string[] ReplacedStations = { "ReactionStation", "ComboStation", "SlipGateStation" };

    private static readonly string[] ModeLabels = { "REACTION", "COMBO", "DODGE" };

    private static readonly Type[] ProgramTypes =
    {
        typeof(StationModeSelector), typeof(StationPlayArea), typeof(PunchTarget), typeof(PunchPadBounce),
        typeof(ReactionStationManager), typeof(ReactionStationPad),
        typeof(ComboStationManager), typeof(ComboStationTarget), typeof(ComboHoloCoach), typeof(ComboMarquee), typeof(ComboCuePlayer),
        typeof(SlipGateManager), typeof(SlipGateDummy),
    };

    [MenuItem("Tools/Training Station/Build Prefab")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        Build();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            Build();
            AssetDatabase.SaveAssets();
            Debug.Log("[TrainingStationBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[TrainingStationBuilder] Build failed.\n{ex}");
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
        GameObject root = new GameObject(RootName);
        try
        {
            StationModeSelector selector = UdonSharpUndo.AddComponent<StationModeSelector>(root);
            StationLayout.StanceMat(root.transform);
            StationLayout.HoloProjector(root.transform);
            StationPlayArea area = StationPlayAreaInstaller.Install(root.transform);
            HoloUi.HoloKit kit = HoloUi.LoadKit();

            var dummyLooks = new Renderer[3][];
            UdonSharpBehaviour[] managers =
            {
                ReactionStationBuilder.BuildMode(root.transform, kit, area, out dummyLooks[0]),
                ComboStationBuilder.BuildMode(root.transform, kit, area, out dummyLooks[1]),
                SlipGateBuilder.BuildMode(root.transform, kit, area, out dummyLooks[2]),
            };

            GameObject startPad = StationLayout.StartPad(kit, root.transform, "StartPad", HoloUi.GoColor, out Image startFill, out Image startFrame);
            PunchTarget startPunch = UdonSharpUndo.AddComponent<PunchTarget>(startPad);
            StationLayout.Bounce(startPad, startPunch);
            startPunch.hitEventReceiver = selector;
            startPunch.hitEventName = "OnStartPad";
            selector.startPad = startPad;
            selector.startPunch = startPunch;
            selector.startFill = startFill;
            selector.startFrame = startFrame;

            GameObject menu = new GameObject("ModeSelect");
            menu.transform.SetParent(root.transform, false);
            int n = managers.Length;
            selector.modeButtons = new PunchTarget[n];
            selector.buttonFills = new Image[n];
            selector.buttonFrames = new Image[n];
            for (int i = 0; i < n; i++)
            {
                GameObject pad = StationLayout.ModePad(kit, menu.transform, i, n, ModeLabels[i], out Image fill, out Image frame);
                PunchTarget punch = UdonSharpUndo.AddComponent<PunchTarget>(pad);
                StationLayout.Bounce(pad, punch);
                punch.hitEventReceiver = selector;
                punch.hitEventName = "OnModeButton" + i;
                selector.modeButtons[i] = punch;
                selector.buttonFills[i] = fill;
                selector.buttonFrames[i] = frame;
            }
            // START comes first, the mode pads only after it is punched
            menu.SetActive(false);

            selector.menu = menu;
            selector.dummyRenderers = dummyLooks.SelectMany(r => r).ToArray();
            selector.playArea = area;
            selector.modeManagers = managers;
            selector.modeRoots = managers.Select(m => m.gameObject).ToArray();
            // only the default mode starts awake, so the others' managers never grab the play area at load
            for (int i = 0; i < n; i++) managers[i].gameObject.SetActive(i == selector.defaultMode);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        PlaceInScene();
    }

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool placed = false;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == RootName) placed = true;
            else if (ReplacedStations.Contains(go.name)) UnityEngine.Object.DestroyImmediate(go);
        }
        if (!placed)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetPositionAndRotation(ScenePosition, SceneRotation);
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }
}
#endif
