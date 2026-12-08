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
using UnityEngine.UI;
using static HoloUi;

// Installs the daily quests in the scene:
//  - a DailyQuests child of the PlayerProgress object (run Tools/Progress/Install Level System first), wired both
//    ways with PlayerProgress, with its popup sounds. A child, not a second behaviour on PlayerProgress itself: the
//    stations find PlayerProgress with GetComponent(typeof(UdonBehaviour)), which takes the first one.
//  - the QuestBoard: a holo board on the south wall beside the spawn, listing today's quests, the local player's
//    progress, the time to the next UTC reset and the quest streak
// Rerunnable: the board's content is rebuilt each time, but an existing QuestBoard root keeps its transform, so the
// board can be moved in the scene and stays where it was put.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod DailyQuestsInstaller.BuildFromCommandLine -logFile /tmp/quests.log
public static class DailyQuestsInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string QuestCompleteClipPath = "Assets/Sounds/pickupCoin.wav";
    private const string AllDoneClipPath = "Assets/Sounds/試合終了のゴング.mp3";
    private const string BoardRootName = "QuestBoard";
    private const string BoardCanvasName = "Board";
    private const string QuestsName = "DailyQuests";

    // South wall (inner face at z = -3.65), left of the spawn (0, 0, -3.02), clear of the punch bags from x = -3.1.
    private static readonly Vector3 DefaultBoardPosition = new Vector3(-1.7f, 1.55f, -3.58f);
    private static readonly Vector2 BoardSize = new Vector2(320f, 220f);
    private const float BoardScale = 0.0045f;

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(DailyQuests), "Assets/Scripts/DailyQuests.cs"),
        (typeof(QuestBoard), "Assets/Scripts/QuestBoard.cs"),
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

    private static void EnsureProgramAssets()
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
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject progressGo = null;
        GameObject boardGo = null;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == PlayerProgress.ObjectName) progressGo = go;
            if (go.name == BoardRootName) boardGo = go;
        }
        if (progressGo == null) throw new Exception("No " + PlayerProgress.ObjectName + " in the scene; run Tools/Progress/Install Level System first");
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

        if (boardGo == null)
        {
            boardGo = new GameObject(BoardRootName);
            EditorSceneManager.MoveGameObjectToScene(boardGo, scene);
            boardGo.transform.position = DefaultBoardPosition;
            // read from inside the room, looking toward the wall
            boardGo.transform.rotation = Facing(DefaultBoardPosition, DefaultBoardPosition + Vector3.forward);
        }
        BuildBoard(boardGo, quests);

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

    // ── The board ──
    // Canvas units laid out like the station boards (origin at the bottom centre, +y up), scaled by BoardScale:
    // title, date and reset time, three quest rows (category, title, progress, bar), then the streak.
    private static void BuildBoard(GameObject root, DailyQuests quests)
    {
        Transform old = root.transform.Find(BoardCanvasName);
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

        HoloKit kit = LoadKit();
        Vector2 size = BoardSize;
        RectTransform board = NewWorldCanvas(BoardCanvasName, root.transform, size, new Vector2(0.5f, 0.5f), BoardScale);
        AddPanelChrome(kit, board);

        TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", board), 0f, size.y - 20f, size.x - 30f, 18f), 15f, AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        title.text = "DAILY QUESTS";
        AddDivider(kit, board, size.y - 34f, size.x - 24f);

        TextMeshProUGUI date = AddLabel(kit, Place(NewUi("Date", board), 0f, size.y - 46f, size.x - 30f, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
        date.characterSpacing = 6f;

        const float rowLeft = -145f;
        const float rowWidth = 290f;
        const float rowStep = 36f;
        int count = DailyQuests.SLOT_COUNT;
        TextMeshProUGUI[] categories = new TextMeshProUGUI[count];
        TextMeshProUGUI[] titles = new TextMeshProUGUI[count];
        TextMeshProUGUI[] values = new TextMeshProUGUI[count];
        RectTransform[] fills = new RectTransform[count];
        for (int i = 0; i < count; i++)
        {
            float y = size.y - 64f - i * rowStep;
            categories[i] = AddLabel(kit, Place(NewUi("Category" + i, board), rowLeft + 50f, y, 100f, 9f), 6.5f, DimTextColor, TextAlignmentOptions.Left);
            categories[i].characterSpacing = 8f;
            titles[i] = AddLabel(kit, Place(NewUi("Quest" + i, board), rowLeft + 100f, y - 11f, 200f, 13f), 10f, TextColor, TextAlignmentOptions.Left);
            titles[i].fontStyle = FontStyles.Bold;
            values[i] = AddLabel(kit, Place(NewUi("Value" + i, board), rowLeft + rowWidth - 40f, y - 11f, 80f, 12f), 9f, AccentTextColor, TextAlignmentOptions.Right);
            fills[i] = AddBar(kit, board, "Bar" + i, 0f, y - 22f, rowWidth, 3f, GoColor);
        }

        AddDivider(kit, board, 50f, size.x - 24f);
        TextMeshProUGUI streak = AddLabel(kit, Place(NewUi("Streak", board), 0f, 38f, size.x - 30f, 13f), 10f, AccentTextColor, TextAlignmentOptions.Center);
        streak.fontStyle = FontStyles.Bold;
        streak.characterSpacing = 8f;
        TextMeshProUGUI bonus = AddLabel(kit, Place(NewUi("Bonus", board), -70f, 22f, 140f, 10f), 7f, TextColor, TextAlignmentOptions.Center);
        TextMeshProUGUI grace = AddLabel(kit, Place(NewUi("Grace", board), 70f, 22f, 140f, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
        grace.characterSpacing = 4f;
        AddPips(kit, board, size);

        QuestBoard view = root.GetComponent<QuestBoard>();
        if (view == null) view = UdonSharpUndo.AddComponent<QuestBoard>(root);
        view.quests = quests;
        view.dateLabel = date;
        view.streakLabel = streak;
        view.bonusLabel = bonus;
        view.graceLabel = grace;
        view.categoryLabels = categories;
        view.titleLabels = titles;
        view.valueLabels = values;
        view.barFills = fills;
        UdonSharpEditorUtility.CopyProxyToUdon(view);
    }

    // A thin track with a fill pivoted on its left edge; returns the fill, which QuestBoard scales along x.
    private static RectTransform AddBar(HoloKit kit, RectTransform parent, string name, float x, float y, float width, float height, Color color)
    {
        RectTransform track = Place(AddImage(NewUi(name, parent), kit.Glow, WithAlpha(color, 0.15f)).rectTransform, x, y, width, height);
        RectTransform fill = NewUi("Fill", track);
        fill.pivot = new Vector2(0f, 0.5f);
        Stretch(fill);
        AddImage(fill, kit.Glow, WithAlpha(color, 0.85f));
        fill.localScale = new Vector3(0f, 1f, 1f);
        return fill;
    }
}
#endif
