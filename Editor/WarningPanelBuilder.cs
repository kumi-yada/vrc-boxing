#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using static HoloUi;

// Adds the spawn warning panel (WarningPanel): title, image placeholder, warning text, a "Do not show again" checkbox
// in the bottom left and the CLOSE button in the bottom right. WarningPanel moves the panel in front of the player on
// spawn. Replace the sprite of the "Image" child with the real picture.
// Rerunnable: the "WarningPanel" root in the scene is rebuilt from scratch.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod WarningPanelBuilder.BuildFromCommandLine -logFile /tmp/warning-panel.log
public static class WarningPanelBuilder
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string RootName = "WarningPanel";

    private static readonly Vector2 BoardSize = new Vector2(240f, 220f);
    private const float MetersPerUnit = 0.0025f;

    [MenuItem("Tools/Warning Panel/Build")]
    public static void BuildMenu()
    {
        EnsureProgramAsset();
        UdonSharpCompilerV1.CompileSync();
        Build();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAsset();
            UdonSharpCompilerV1.CompileSync();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Build();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log("[WarningPanelBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[WarningPanelBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(WarningPanel)) != null) return;
        string scriptPath = AssetDatabase.FindAssets("WarningPanel t:MonoScript")
            .Select(AssetDatabase.GUIDToAssetPath)
            .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == "WarningPanel");
        if (scriptPath == null) throw new Exception("Missing script for WarningPanel");
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    private static void Build()
    {
        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == RootName) Undo.DestroyObjectImmediate(go);

        GameObject root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build warning panel");
        WarningPanel script = UdonSharpUndo.AddComponent<WarningPanel>(root);

        // Drawn on top of everything so it is never hidden inside a wall at the spawn.
        HoloKit kit = OverlayKit(LoadKit());
        RectTransform board = NewWorldCanvas("Panel", root.transform, BoardSize, new Vector2(0.5f, 0.5f), MetersPerUnit);
        AddPanelChrome(kit, board);
        board.gameObject.AddComponent<VRCUiShape>();
        board.gameObject.AddComponent<GraphicRaycaster>();

        TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", board), 0f, BoardSize.y - 20f, BoardSize.x - 30f, 20f), 16f, StopColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        title.text = "WARNING";
        AddDivider(kit, board, BoardSize.y - 36f, BoardSize.x - 24f);

        // Placeholder for the artwork.
        RectTransform image = Place(NewUi("Image", board), 0f, 132f, 120f, 62f);
        AddSliced(image, kit.Panel, kit.Frame, DimTextColor, PanelSliceScale);
        TextMeshProUGUI imageLabel = AddLabel(kit, Inset(NewUi("Label", image), 4f), 10f, DimTextColor, TextAlignmentOptions.Center);
        imageLabel.text = "IMAGE";

        TextMeshProUGUI body = AddLabel(kit, Inset(NewUi("Body", board), 14f, 48f, 14f, 92f), 11f, TextColor, TextAlignmentOptions.Center);
        body.enableWordWrapping = true;
        body.text = "Be cautious of your surroundings.\nClear some space around you before you play, and watch out for furniture, walls, people and pets.";

        Toggle toggle = BuildToggle(kit, board, -BoardSize.x / 2f + 14f + 62f, 22f);
        Button close = BuildCloseButton(kit, board, BoardSize.x / 2f - 14f - 40f, 22f);

        UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(script);
        UnityEventTools.AddStringPersistentListener(close.onClick, new UnityAction<string>(udon.SendCustomEvent), nameof(WarningPanel.Close));

        SerializedObject so = new SerializedObject(script);
        so.FindProperty("panel").objectReferenceValue = board.gameObject;
        so.FindProperty("doNotShowAgain").objectReferenceValue = toggle;
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(script);

        // Parked at the origin until WarningPanel shows it at the spawn.
        board.gameObject.SetActive(false);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
    }

    // Checkbox with its label, `x` being the centre of the control from the board centre.
    private static Toggle BuildToggle(HoloKit kit, RectTransform board, float x, float y)
    {
        RectTransform row = Place(NewUi("DoNotShowAgain", board), x, y, 124f, 16f);
        RectTransform box = NewUi("Box", row);
        box.anchorMin = box.anchorMax = new Vector2(0f, 0.5f);
        box.pivot = new Vector2(0f, 0.5f);
        box.anchoredPosition = Vector2.zero;
        box.sizeDelta = new Vector2(14f, 14f);
        Image boxImage = AddSliced(box, kit.Panel, kit.Frame, Cyan, PanelSliceScale);
        boxImage.raycastTarget = true;

        RectTransform tick = Inset(NewUi("Checkmark", box), 3f);
        Image tickImage = AddSliced(tick, kit.Glow, kit.Fill, GoColor, PanelSliceScale);

        TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", row), 20f, 0f, 0f, 0f), 9f, TextColor, TextAlignmentOptions.Left);
        label.text = "Do not show again";

        Toggle toggle = row.gameObject.AddComponent<Toggle>();
        toggle.transition = Selectable.Transition.None;
        toggle.navigation = new Navigation { mode = Navigation.Mode.None };
        toggle.targetGraphic = boxImage;
        toggle.graphic = tickImage;
        toggle.isOn = false;
        // The row itself must catch pointer hits so the label is clickable too.
        row.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0f);
        return toggle;
    }

    private static Button BuildCloseButton(HoloKit kit, RectTransform board, float x, float y)
    {
        RectTransform rt = Place(NewUi("CloseButton", board), x, y, 80f, 24f);
        Image bg = AddSliced(rt, kit.Panel, kit.Frame, Cyan, PanelSliceScale);
        bg.raycastTarget = true;
        TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", rt), 4f), 11f, AccentTextColor, TextAlignmentOptions.Center);
        label.fontStyle = FontStyles.Bold;
        label.text = "CLOSE";

        Button button = rt.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.targetGraphic = bg;
        return button;
    }
}
#endif
