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
using UnityEngine.UI;

// Generates the training station prefab (Assets/Scenes/TrainingStation.prefab): one stance mat, play area and holo
// projector shared by the Reaction, Combo and Slip Gate modes, plus the mode pads and the difficulty pads that pick and
// start one. They stand in the dummy's place until a game starts: the mode pads first, then the difficulty pads.
// The holograms (projector beam and glow, boards, pads) are powered down until the player steps into the play area.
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
    // their Localization keys, for the names on the start board (ModeLabels is the English fallback)
    private static readonly string[] ModeLabelKeys = { "stations.mode.reaction", "stations.mode.combo", "stations.mode.dodge" };
    // the PlayerProgress mode each one reports its runs under, for the best-runs labels
    private static readonly int[] ModeIds = { PlayerProgress.MODE_REACTION, PlayerProgress.MODE_COMBO, PlayerProgress.MODE_SLIP_GATE };
    // StationPlayArea.DIFFICULTY_* order; cushion and accent colours go from green to red
    private static readonly string[] DifficultyLabels = { "EASY", "MEDIUM", "HARD" };
    private static readonly Color[] DifficultyHolos =
    {
        new Color(0.15f, 0.6f, 0.35f, 1f),
        new Color(0.6f, 0.45f, 0.1f, 1f),
        new Color(0.6f, 0.15f, 0.15f, 1f),
    };
    // each mode's board, as its builder names it
    private const string StartBoardName = "StartBoard";
    private static readonly string[] BoardNames = { "HUD", "Marquee", "Scoreboard" };
    private const string SoundDir = "Assets/Sounds";

    private static readonly Type[] ProgramTypes =
    {
        typeof(StationModeSelector), typeof(StationPlayArea), typeof(PunchTarget), typeof(PunchPadBounce), typeof(StationPower),
        typeof(ReactionStationManager), typeof(ReactionStationPad),
        typeof(ComboStationManager), typeof(ComboStationTarget), typeof(ComboHoloCoach), typeof(ComboMarquee), typeof(ComboCuePlayer),
        typeof(SlipGateManager), typeof(SlipGateDummy),
    };

    [MenuItem("Tools/Training Station/Build Prefab")]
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

            // the generic board shown while a pad is up; the mode boards stay hidden until a game is running
            StationLayout.Board(kit, root.transform, StartBoardName, "BOXING", out TextMeshProUGUI startText);
            startText.text = "SELECT A MODE";
            selector.startBoard = startText.canvas.gameObject;
            selector.startText = startText;
            selector.bestsText = BestsGrid(kit, startText);
            selector.modeBoards = managers.Select((m, i) => m.transform.Find(BoardNames[i]).GetComponent<Canvas>()).ToArray();
            selector.pipRows = new[] { selector.startBoard.transform }.Concat(selector.modeBoards.Select(c => c.transform))
                .Select(board => board.Find("Pips").GetComponent<HoloPips>()).ToArray();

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
            selector.modeNames = ModeLabels.ToArray();
            selector.modeNameKeys = ModeLabelKeys.ToArray();
            selector.modeIds = ModeIds.ToArray();

            GameObject difficultyMenu = new GameObject("DifficultySelect");
            difficultyMenu.transform.SetParent(root.transform, false);
            int d = DifficultyLabels.Length;
            selector.difficultyButtons = new PunchTarget[d];
            selector.difficultyFills = new Image[d];
            selector.difficultyFrames = new Image[d];
            selector.difficultyBestLabels = new TextMeshProUGUI[d];
            for (int i = 0; i < d; i++)
            {
                GameObject pad = StationLayout.DifficultyPad(kit, difficultyMenu.transform, i, d, DifficultyLabels[i], DifficultyHolos[i],
                    selector.difficultyColors[i], out Image fill, out Image frame, out TextMeshProUGUI best);
                PunchTarget punch = UdonSharpUndo.AddComponent<PunchTarget>(pad);
                StationLayout.Bounce(pad, punch);
                punch.hitEventReceiver = selector;
                punch.hitEventName = "OnDifficultyButton" + i;
                selector.difficultyButtons[i] = punch;
                selector.difficultyFills[i] = fill;
                selector.difficultyFrames[i] = frame;
                selector.difficultyBestLabels[i] = best;
            }
            // the mode pads come first, the difficulty pads only after a mode is punched
            difficultyMenu.SetActive(false);

            GameObject pads = new GameObject("Pads");
            pads.transform.SetParent(root.transform, false);
            menu.transform.SetParent(pads.transform, false);
            difficultyMenu.transform.SetParent(pads.transform, false);
            Power(root, area, pads, managers, selector.modeButtons, selector.difficultyButtons);

            selector.menu = menu;
            selector.difficultyMenu = difficultyMenu;
            selector.dummyRenderers = dummyLooks.SelectMany(r => r).ToArray();
            selector.dummyTargets = DummyTargets((ReactionStationManager)managers[0], (ComboStationManager)managers[1]);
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

    // the start board's body moves up to make room for the local player's best runs, one row per mode
    private static TextMeshProUGUI BestsGrid(HoloUi.HoloKit kit, TextMeshProUGUI body)
    {
        const float gridBottom = 22f;
        const float gridHeight = 70f;
        RectTransform board = (RectTransform)body.rectTransform.parent;
        body.rectTransform.offsetMin = new Vector2(body.rectTransform.offsetMin.x, gridBottom + gridHeight + 4f);
        RectTransform rt = HoloUi.NewUi("Bests", board);
        HoloUi.Stretch(rt);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.offsetMin = new Vector2(24f, gridBottom);
        rt.offsetMax = new Vector2(-24f, gridBottom + gridHeight);
        TextMeshProUGUI grid = HoloUi.AddLabel(kit, rt, 11f, HoloUi.TextColor, TextAlignmentOptions.Left);
        grid.richText = true;
        grid.lineSpacing = 4f;
        return grid;
    }

    // the punchable parts of the dummies: the reaction hit spots and the combo zone (the slip gate dummy only swings,
    // it takes no punches); the selector disables them while the dummy is hidden behind the pads
    private static PunchTarget[] DummyTargets(ReactionStationManager reaction, ComboStationManager combo)
    {
        var targets = reaction.pads.Select(p => p.GetComponent<PunchTarget>()).ToList();
        targets.Add(combo.zone.GetComponent<PunchTarget>());
        if (targets.Any(t => t == null)) throw new Exception("A dummy target is missing its PunchTarget");
        return targets.ToArray();
    }

    // the holograms power up in this order when the player steps in, and down in reverse when they leave
    private static void Power(GameObject root, StationPlayArea area, GameObject pads, UdonSharpBehaviour[] managers,
        PunchTarget[] modePads, PunchTarget[] difficultyPads)
    {
        Transform projector = root.transform.Find("HoloProjector");
        var parts = new List<(Transform t, int style, float start, float end)>
        {
            (projector.Find("FloorGlow"), StationPower.STYLE_DISC, 0f, 0.3f),
            (projector.Find("Beam"), StationPower.STYLE_BEAM, 0.08f, 0.45f),
        };
        parts.Add((root.transform.Find(StartBoardName), StationPower.STYLE_PANEL, 0.3f, 0.8f));
        for (int i = 0; i < managers.Length; i++)
            parts.Add((managers[i].transform.Find(BoardNames[i]), StationPower.STYLE_PANEL, 0.3f, 0.8f));
        const float padsFrom = 0.55f;
        // the pads of a row pop in one after another; the difficulty row stands in the mode row's spots and is
        // only shown on its own, so it shares the same windows
        for (int i = 0; i < modePads.Length; i++)
            parts.Add((modePads[i].transform, StationPower.STYLE_POP, padsFrom + 0.08f * i, 0.84f + 0.08f * i));
        for (int i = 0; i < difficultyPads.Length; i++)
            parts.Add((difficultyPads[i].transform, StationPower.STYLE_POP, padsFrom + 0.08f * i, 0.84f + 0.08f * i));
        if (parts.Any(p => p.t == null)) throw new Exception("A powered station part is missing");

        StationPower power = UdonSharpUndo.AddComponent<StationPower>(root);
        power.playArea = area;
        power.parts = parts.Select(p => p.t).ToArray();
        power.partStyles = parts.Select(p => p.style).ToArray();
        power.partStarts = parts.Select(p => p.start).ToArray();
        power.partEnds = parts.Select(p => Mathf.Min(p.end, 1f)).ToArray();
        power.padsRoot = pads;
        power.padsFrom = padsFrom;
        power.lens = projector.Find("Lens").GetComponent<Renderer>();

        AudioSource audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 1f;
        audio.volume = 0.35f;
        audio.minDistance = 1.5f;
        audio.maxDistance = 10f;
        audio.rolloffMode = AudioRolloffMode.Linear;
        power.audioSource = UdonSharpUndo.AddComponent<SfxSource>(audio.gameObject);
        power.powerUpClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/メニューを開く4.mp3");
        power.powerDownClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/データ表示2.mp3");
    }

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool placed = false;
        GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (ReplacedStations.Contains(go.name)) UnityEngine.Object.DestroyImmediate(go);
        }
        // instances may sit under a parent object, so look through the whole hierarchy, not just the roots
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == RootName || PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == prefabAsset)
                {
                    placed = true;
                    break;
                }
            }
            if (placed) break;
        }
        if (!placed)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset, scene);
            instance.transform.SetPositionAndRotation(ScenePosition, SceneRotation);
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }
}
#endif
