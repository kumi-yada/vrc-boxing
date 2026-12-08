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
// projector shared by the Reaction, Combo and Slip Gate modes, plus the START pad and the mode pads that pick and start
// one. They stand in the dummy's place until a game starts: START first, then the mode pads.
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
    // each mode's board, as its builder names it
    private const string StartBoardName = "StartBoard";
    private static readonly string[] BoardNames = { "HUD", "Marquee", "Scoreboard" };
    private const string SoundDir = "Assets/Sounds";

    private static readonly Type[] ProgramTypes =
    {
        typeof(StationModeSelector), typeof(StationPlayArea), typeof(PunchTarget), typeof(PunchPadBounce), typeof(StationPower),
        typeof(ReactionStationManager), typeof(ReactionStationPad),
        typeof(ComboStationManager), typeof(ComboStationTarget), typeof(ComboHoloCoach), typeof(ComboMarquee), typeof(ComboCuePlayer),
        typeof(SlipGateManager), typeof(SlipGateDummy), typeof(PlayerProgress), typeof(PunchImpactFx),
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
            WireProgress(root, (ReactionStationManager)managers[0], (ComboStationManager)managers[1], (SlipGateManager)managers[2]);
            DummyHitFx(root.transform, (ReactionStationManager)managers[0], (ComboStationManager)managers[1], dummyLooks);

            // the generic board shown while a pad is up; the mode boards stay hidden until a game is running
            StationLayout.Board(kit, root.transform, StartBoardName, "BOXING", out TextMeshProUGUI startText);
            startText.text = "PUNCH TO START";
            selector.startBoard = startText.canvas.gameObject;
            selector.startText = startText;
            selector.modeBoards = managers.Select((m, i) => m.transform.Find(BoardNames[i]).GetComponent<Canvas>()).ToArray();
            var pips = new List<Image>();
            foreach (Transform board in new[] { selector.startBoard.transform }.Concat(selector.modeBoards.Select(c => c.transform)))
                for (int k = 0; k < HoloUi.PipCount; k++)
                    pips.Add(board.Find("Pip" + k).GetComponent<Image>());
            selector.pips = pips.ToArray();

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

            GameObject pads = new GameObject("Pads");
            pads.transform.SetParent(root.transform, false);
            startPad.transform.SetParent(pads.transform, false);
            menu.transform.SetParent(pads.transform, false);
            Power(root, area, pads, managers, startPad, selector.modeButtons);
            // the pads share the dummy hit sound's audio source (DummyHitFx is built before the prefab is saved)
            Transform hitFx = root.transform.Find("DummyHitFx");
            if (hitFx == null) throw new Exception("DummyHitFx must exist before the mode selector is wired");
            selector.audioSource = hitFx.GetComponent<AudioSource>();
            selector.punchClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/小パンチ.mp3");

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

    // the local progression store; every manager reports its finished run to it, so a rebuild keeps the wiring
    private static void WireProgress(GameObject root, ReactionStationManager reaction, ComboStationManager combo, SlipGateManager slip)
    {
        GameObject go = new GameObject(PlayerProgress.ObjectName);
        go.transform.SetParent(root.transform, false);
        PlayerProgress progress = UdonSharpUndo.AddComponent<PlayerProgress>(go);
        progress.reactionStation = reaction;
        progress.comboStation = combo;
        progress.slipGateStation = slip;
        reaction.runCompleteTarget = progress;
        reaction.runCompleteEvent = "OnReactionRunComplete";
        combo.runCompleteTarget = progress;
        combo.runCompleteEvent = "OnComboRunComplete";
        slip.runCompleteTarget = progress;
        slip.runCompleteEvent = "OnSlipGateRunComplete";
    }

    // the punch bags' streak burst on every dummy target: the reaction hit spots and the combo zone, each muted
    // while its mode's dummy is hidden behind the pads (the slip gate dummy only swings, it takes no punches)
    private static void DummyHitFx(Transform station, ReactionStationManager reaction, ComboStationManager combo, Renderer[][] dummyLooks)
    {
        var targets = new List<PunchTarget>();
        var gates = new List<Renderer>();
        foreach (ReactionStationPad pad in reaction.pads)
        {
            targets.Add(pad.GetComponent<PunchTarget>());
            gates.Add(dummyLooks[0][0]);
        }
        targets.Add(combo.zone.GetComponent<PunchTarget>());
        gates.Add(combo.zone.GetComponent<Renderer>());
        if (targets.Any(t => t == null) || gates.Any(g => g == null)) throw new Exception("A dummy target is missing its PunchTarget or look");

        GameObject fx = new GameObject("DummyHitFx");
        fx.transform.SetParent(station, false);
        PunchImpactFxRig.Build(fx.transform, targets.ToArray(), gates.ToArray(), true);
    }

    // the holograms power up in this order when the player steps in, and down in reverse when they leave
    private static void Power(GameObject root, StationPlayArea area, GameObject pads, UdonSharpBehaviour[] managers,
        GameObject startPad, PunchTarget[] modePads)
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
        parts.Add((startPad.transform, StationPower.STYLE_POP, padsFrom, 1f));
        // the mode pads pop in one after another
        for (int i = 0; i < modePads.Length; i++)
            parts.Add((modePads[i].transform, StationPower.STYLE_POP, padsFrom + 0.08f * i, 0.84f + 0.08f * i));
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
        power.audioSource = audio;
        power.powerUpClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/メニューを開く4.mp3");
        power.powerDownClip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundDir + "/データ表示2.mp3");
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
