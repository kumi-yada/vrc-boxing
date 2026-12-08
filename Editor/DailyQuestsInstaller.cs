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

// Installs the daily quests in the scene:
//  - a DailyQuests child of the PlayerProgress object (run Tools/Progress/Install Level System first), wired both
//    ways with PlayerProgress, with its popup sounds. A child, not a second behaviour on PlayerProgress itself: the
//    stations find PlayerProgress with GetComponent(typeof(UdonBehaviour)), which takes the first one.
//  - the quest UI on the QuestPanel (a HoloWallPanel instance at the scene root, placed by hand; its grid is the
//    backdrop): a QuestUI canvas child with the title, date and time to the next UTC reset, today's quests as
//    QuestRow prefab instances and the streak as a QuestStreak prefab instance (QuestUiPrefabs, shared with the hand
//    menu), driven by QuestBoard.
// Rerunnable: the QuestUI child is rebuilt each time and sized to the panel's current scale, so the panel can be
// moved or resized in the scene and the installer rerun. The standalone QuestBoard root an earlier version of this
// installer made is removed.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod DailyQuestsInstaller.BuildFromCommandLine -logFile /tmp/quests.log
public static class DailyQuestsInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string QuestCompleteClipPath = "Assets/Sounds/pickupCoin.wav";
    private const string AllDoneClipPath = "Assets/Sounds/試合終了のゴング.mp3";
    private const string QuestsName = "DailyQuests";
    private const string PanelName = "QuestPanel";
    private const string UiName = "QuestUI";
    private const string OldBoardRootName = "QuestBoard";

    // Canvas units (hand-menu proportions) on the panel; the canvas is BoardScale m per unit whatever the panel's scale.
    // 260 x 420 units = 1.17 x 1.89 m, inside the 1.3 x 2.3 m panel.
    private static readonly Vector2 BoardSize = new Vector2(260f, 420f);
    private const float BoardScale = 0.0045f;
    // just in front of the panel's grid, toward the room
    private const float PanelGap = 0.01f;

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(DailyQuests), "Assets/Scripts/DailyQuests.cs"),
        (typeof(QuestBoard), "Assets/Scripts/QuestBoard.cs"),
        (typeof(QuestRowView), "Assets/Scripts/QuestRowView.cs"),
        (typeof(QuestStreakView), "Assets/Scripts/QuestStreakView.cs"),
    };

    [MenuItem("Tools/Progress/Install Daily Quests")]
    public static void InstallMenu()
    {
        EnsureProgramAssets();
        // a program asset made just now has no compiled program yet, and adding its component would fail
        UdonSharpCompilerV1.CompileSync();
        Install();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            Install();
            Debug.Log("[DailyQuestsInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[DailyQuestsInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    // Also used by HomeGymBuilder, whose hand menu holds the quest prefabs.
    public static void EnsureProgramAssets()
    {
        bool created = false;
        foreach (var (type, path) in Programs)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(type) != null) continue;
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (script == null) throw new Exception("Missing script " + path);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(path, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    public static void Install()
    {
        HoloKit kit = LoadKit();
        QuestUiPrefabs.Build(kit);

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject progressGo = null;
        GameObject panelGo = null;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == PlayerProgress.ObjectName) progressGo = go;
            if (go.name == PanelName) panelGo = go;
            // the board an earlier version of this installer put up on its own
            if (go.name == OldBoardRootName && go.GetComponent<QuestBoard>() != null) UnityEngine.Object.DestroyImmediate(go);
        }
        if (progressGo == null) throw new Exception("No " + PlayerProgress.ObjectName + " in the scene; run Tools/Progress/Install Level System first");
        if (panelGo == null) throw new Exception("No " + PanelName + " at the scene root; place a HoloWallPanel named " + PanelName + " where the quests should show");
        PlayerProgress progress = progressGo.GetComponent<PlayerProgress>();
        if (progress == null) throw new Exception(PlayerProgress.ObjectName + " has no PlayerProgress");

        Transform questsT = progressGo.transform.Find(QuestsName);
        if (questsT == null)
        {
            questsT = new GameObject(QuestsName).transform;
            questsT.SetParent(progressGo.transform, false);
        }
        DailyQuests quests = questsT.GetComponent<DailyQuests>();
        if (quests == null) quests = UdonSharpUndo.AddComponent<DailyQuests>(questsT.gameObject);
        quests.progress = progress;
        quests.questCompleteClip = LoadClip(QuestCompleteClipPath);
        quests.allDoneClip = LoadClip(AllDoneClipPath);
        UdonSharpEditorUtility.CopyProxyToUdon(quests);

        progress.quests = quests;
        UdonSharpEditorUtility.CopyProxyToUdon(progress);

        BuildPanelUi(kit, panelGo.transform, quests);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    private static AudioClip LoadClip(string path)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) throw new Exception("Missing clip " + path);
        return clip;
    }

    // ── The quest UI on the panel ──
    // A canvas child of the panel (the panel's quad and the canvas both show their front toward the panel's -z),
    // counter-scaled against the panel's non-uniform scale so canvas units stay square. Laid out top to bottom (origin
    // at the bottom centre, +y up): title, date and reset time, the three quest rows, then the streak card.
    private static void BuildPanelUi(HoloKit kit, Transform panel, DailyQuests quests)
    {
        Transform old = panel.Find(UiName);
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

        Vector2 size = BoardSize;
        RectTransform canvas = NewWorldCanvas(UiName, panel, size, new Vector2(0.5f, 0.5f), BoardScale);
        Vector3 panelScale = panel.lossyScale;
        canvas.localScale = new Vector3(BoardScale / panelScale.x, BoardScale / panelScale.y, BoardScale / panelScale.z);
        canvas.localPosition = new Vector3(0f, 0f, -PanelGap / panelScale.z);

        float width = size.x - 24f;
        TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", canvas), 0f, size.y - 24f, width, 22f), 18f, AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        title.text = "DAILY QUESTS";
        AddDivider(kit, canvas, size.y - 42f, width);
        TextMeshProUGUI date = AddLabel(kit, Place(NewUi("Date", canvas), 0f, size.y - 56f, width, 11f), 8f, TextColor, TextAlignmentOptions.Center);
        date.characterSpacing = 6f;
        TextMeshProUGUI reset = AddLabel(kit, Place(NewUi("Reset", canvas), 0f, size.y - 69f, width, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
        reset.characterSpacing = 6f;

        // rows drawn a little larger than in the hand menu: the panel is read from a few metres away
        const float rowScale = 1.15f;
        const float rowStep = 58f;
        QuestRowView[] rows = new QuestRowView[DailyQuests.SLOT_COUNT];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = QuestUiPrefabs.NewRow(canvas, "Quest" + i, 0f, size.y - 105f - i * rowStep, width, rowScale);

        AddDivider(kit, canvas, 166f, width);
        QuestStreakView streak = QuestUiPrefabs.NewStreak(canvas, "QuestStreak", 0f, 160f - QuestUiPrefabs.StreakSize.y * 0.5f, 1f);

        QuestBoard board = UdonSharpUndo.AddComponent<QuestBoard>(canvas.gameObject);
        board.quests = quests;
        board.dateLabel = date;
        board.resetLabel = reset;
        board.rows = rows;
        board.streak = streak;
        UdonSharpEditorUtility.CopyProxyToUdon(board);
    }
}
#endif
