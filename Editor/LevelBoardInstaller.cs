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
using static HoloUi;

// Installs the level leaderboard on the LevelPanel (a HoloWallPanel instance at the scene root, placed by hand like the
// QuestPanel): a LevelUI canvas child with the title, a header and one row per listed player, driven by LevelBoard.
// Rerunnable: the LevelUI child is rebuilt each time and sized to the panel's current scale.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod LevelBoardInstaller.BuildFromCommandLine -logFile /tmp/levelboard.log
public static class LevelBoardInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string ProgramPath = "Assets/Scripts/LevelBoard.cs";
    private const string PanelName = "LevelPanel";
    private const string UiName = "LevelUI";

    private static readonly Vector2 BoardSize = new Vector2(260f, 420f);
    private const float BoardScale = 0.0045f;
    private const float PanelGap = 0.01f;
    private const int RowCount = 10;

    [MenuItem("Tools/Progress/Install Level Board")]
    public static void InstallMenu()
    {
        EnsureProgramAsset();
        UdonSharpCompilerV1.CompileSync();
        Install();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAsset();
            UdonSharpCompilerV1.CompileSync();
            Install();
            Debug.Log("[LevelBoardInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[LevelBoardInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(LevelBoard)) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(ProgramPath);
        if (script == null) throw new Exception("Missing script " + ProgramPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(ProgramPath, ".asset"));
        AssetDatabase.Refresh();
    }

    public static void Install()
    {
        HoloKit kit = LoadKit();
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject panelGo = null;
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == PanelName) panelGo = go;
        if (panelGo == null) throw new Exception("No " + PanelName + " at the scene root; place a HoloWallPanel named " + PanelName + " where the leaderboard should show");

        Transform panel = panelGo.transform;
        Transform old = panel.Find(UiName);
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

        Vector2 size = BoardSize;
        RectTransform canvas = NewWorldCanvas(UiName, panel, size, new Vector2(0.5f, 0.5f), BoardScale);
        Vector3 s = panel.lossyScale;
        canvas.localScale = new Vector3(BoardScale / s.x, BoardScale / s.y, BoardScale / s.z);
        canvas.localPosition = new Vector3(0f, 0f, -PanelGap / s.z);

        float width = size.x - 24f;
        TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", canvas), 0f, size.y - 24f, width, 22f), 18f, AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        title.text = "LEVEL BOARD";
        AddDivider(kit, canvas, size.y - 42f, width);

        float left = -width * 0.5f;
        float rowStep = 34f;
        var ranks = new TextMeshProUGUI[RowCount];
        var names = new TextMeshProUGUI[RowCount];
        var levels = new TextMeshProUGUI[RowCount];
        var xps = new TextMeshProUGUI[RowCount];
        for (int i = 0; i < RowCount; i++)
        {
            float y = size.y - 68f - i * rowStep;
            ranks[i] = AddLabel(kit, Place(NewUi("Rank" + i, canvas), left + 10f, y, 20f, 14f), 10f, AccentTextColor, TextAlignmentOptions.Center);
            names[i] = AddLabel(kit, Place(NewUi("Name" + i, canvas), left + 24f + (width - 90f) * 0.5f, y + 7f, width - 90f, 14f), 9f, TextColor, TextAlignmentOptions.Left);
            names[i].fontStyle = FontStyles.Bold;
            levels[i] = AddLabel(kit, Place(NewUi("Level" + i, canvas), left + 24f + (width - 90f) * 0.5f, y - 6f, width - 90f, 11f), 6.5f, DimTextColor, TextAlignmentOptions.Left);
            xps[i] = AddLabel(kit, Place(NewUi("Xp" + i, canvas), left + width - 33f, y, 66f, 14f), 8f, AccentTextColor, TextAlignmentOptions.Right);
        }

        AddDivider(kit, canvas, 30f, width);
        TextMeshProUGUI footer = AddLabel(kit, Place(NewUi("Footer", canvas), 0f, 16f, width, 12f), 7f, DimTextColor, TextAlignmentOptions.Center);
        footer.characterSpacing = 6f;

        LevelBoard board = UdonSharpUndo.AddComponent<LevelBoard>(canvas.gameObject);
        board.rankLabels = ranks;
        board.nameLabels = names;
        board.levelLabels = levels;
        board.xpLabels = xps;
        board.footerLabel = footer;
        UdonSharpEditorUtility.CopyProxyToUdon(board);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }
}
#endif
