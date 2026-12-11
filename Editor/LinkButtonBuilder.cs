#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharp;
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

// Builds the LinkButton prefab and fills the Assets panel on the video wall (VideoWallSide/Assets) with one per credit.
// Safe to run again: the prefab is rebuilt in place (instances keep their text and link) and the panel's list is
// replaced.
//  - LinkButton.prefab (LinkButton): a holo button with a label over a read-only field holding the link, which the
//    button opens and closes. Laid out by a VerticalLayoutGroup so it grows while the field is open; meant to sit in
//    a parent VerticalLayoutGroup (as in the Assets panel), which then pushes the buttons below it down.
//  - Assets panel (open scene): made clickable by the VRChat pointer (Default layer, raycaster, trigger collider,
//    VRCUiShape), the QuestBoard left over from copying the quest wall panel removed, and a "Links" list of LinkButtons
//    added under the title.
//
// Headless (with the world scene as the project's open scene):
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod LinkButtonBuilder.BuildFromCommandLine -logFile /tmp/link-button-build.log
public static class LinkButtonBuilder
{
    private const string Root = "Assets/Shared/LinkButton";
    public const string PrefabPath = Root + "/LinkButton.prefab";
    private const string ScriptPath = Root + "/LinkButton.cs";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string LegacyFontPath = "Assets/UI/Audiowide-Regular.ttf";
    private const string PanelPath = "VideoWallSide/Assets";

    // The panel's credits, top to bottom.
    private static readonly string[,] Credits =
    {
        { "VRCPlayersOnlyMirror", "https://booth.pm/en/items/2685621" },
        { "LuraSwitch2", "https://booth.pm/en/items/1969082" },
        { "YamaPlayer", "https://booth.pm/en/items/4768863" },
        { "LMMS", "https://lmms.io/" },
        { "Audiowide Font", "https://fonts.google.com/specimen/Audiowide" },
        { "Mixamo", "https://www.mixamo.com/" },
    };

    // Prefab units: the prefab is built for canvases laid out like the quest wall and Assets panels.
    public const float Width = 220f;
    public const float ButtonHeight = 26f;
    public const float FieldHeight = 22f;
    private const float Gap = 3f;
    private const float LabelSize = 10f;
    private const int LinkFontSize = 9;
    private static readonly Color BaseColor = new Color(0.105f, 0.315f, 0.35f, 0.6f);
    private static readonly Color FrameColor = new Color(0.3f, 0.9f, 1f, 0.5f);
    private static readonly Color FieldColor = new Color(0.01f, 0.04f, 0.07f, 0.9f);

    // The Assets panel's list, in its canvas units (the panel is 260x420, pivot at its centre; the title sits at 396
    // and the divider under it at 378, measured from the bottom).
    private const float ListTop = 366f;
    private const float ListBottom = 22f;
    private const float ListWidth = 230f;
    private const float ListSpacing = 6f;
    // The legacy Text in the link field is rasterised per canvas unit; without this its glyphs are 9 pixels tall.
    private const float DynamicPixelsPerUnit = 4f;
    // The VRChat pointer only reaches canvases on the UI layer while its own menu is open.
    private const int PointerLayer = 0;

    [MenuItem("Tools/Home Gym/Build Link Button And Asset List")]
    public static void BuildMenu()
    {
        EnsureProgramAsset();
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        HoloKit kit = LoadKit();
        GameObject prefab = BuildPrefab(kit);
        FillAssetsPanel(prefab);
        AssetDatabase.SaveAssets();
        Debug.Log("[LinkButtonBuilder] Build finished.");
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            if (SceneManager.GetActiveScene().path != ScenePath) EditorSceneManager.OpenScene(ScenePath);
            BuildMenu();
            EditorSceneManager.SaveOpenScenes();
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[LinkButtonBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(LinkButton)) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath);
        if (script == null) throw new Exception("Missing script " + ScriptPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, System.IO.Path.ChangeExtension(ScriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    // ── Prefab ───────────────────────────────────────────────────────
    // LinkButton (LinkButton, VerticalLayoutGroup)
    //   Button (Image, Button > LinkButton.Toggle): Frame, Label (left), Indicator (+/-, right)
    //   Field (Image, read-only InputField, starts hidden): Text (legacy Text, the link)
    private static GameObject BuildPrefab(HoloKit kit)
    {
        Font legacyFont = AssetDatabase.LoadAssetAtPath<Font>(LegacyFontPath);
        if (legacyFont == null) throw new Exception("Missing font " + LegacyFontPath);

        bool loaded = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
        RectTransform root = loaded
            ? (RectTransform)PrefabUtility.LoadPrefabContents(PrefabPath).transform
            : NewUi("LinkButton", null);
        try
        {
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
            Place(root, 0f, 0f, Width, ButtonHeight);

            VerticalLayoutGroup layout = GetOrAdd<VerticalLayoutGroup>(root.gameObject);
            layout.spacing = Gap;
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // Button
            RectTransform button = NewUi("Button", root);
            SetHeight(button, ButtonHeight);
            Image fill = AddSliced(button, kit.Panel, kit.Fill, BaseColor, PadSliceScale);
            fill.raycastTarget = true;
            AddSliced(Stretch(NewUi("Frame", button)), kit.Glow, kit.Frame, FrameColor, PadSliceScale);
            TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", button), 10f, 0f, 26f, 0f), LabelSize, TextColor, TextAlignmentOptions.Left);
            label.characterSpacing = 4f;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.text = "LINK";
            RectTransform indicatorRt = NewUi("Indicator", button);
            indicatorRt.anchorMin = new Vector2(1f, 0f);
            indicatorRt.anchorMax = new Vector2(1f, 1f);
            indicatorRt.pivot = new Vector2(1f, 0.5f);
            indicatorRt.anchoredPosition = new Vector2(-8f, 0f);
            indicatorRt.sizeDelta = new Vector2(16f, 0f);
            TextMeshProUGUI indicator = AddLabel(kit, indicatorRt, LabelSize + 2f, AccentTextColor, TextAlignmentOptions.Center);
            indicator.text = "+";

            Button uiButton = button.gameObject.AddComponent<Button>();
            uiButton.navigation = new Navigation { mode = Navigation.Mode.None };
            uiButton.targetGraphic = fill;
            uiButton.transition = Selectable.Transition.ColorTint;
            uiButton.colors = new ColorBlock
            {
                normalColor = new Color(0.6f, 0.6f, 0.6f, 0.6f),
                highlightedColor = Color.white,
                pressedColor = Color.white,
                selectedColor = new Color(0.6f, 0.6f, 0.6f, 0.6f),
                disabledColor = new Color(0.3f, 0.3f, 0.3f, 0.3f),
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };

            // Field
            RectTransform fieldRt = NewUi("Field", root);
            SetHeight(fieldRt, FieldHeight);
            Image fieldBg = AddSliced(fieldRt, kit.Panel, kit.Fill, FieldColor, PadSliceScale);
            fieldBg.raycastTarget = true;
            AddSliced(Stretch(NewUi("Frame", fieldRt)), kit.Glow, kit.Frame, WithAlpha(Cyan, 0.3f), PadSliceScale);
            RectTransform textRt = Inset(NewUi("Text", fieldRt), 8f, 2f, 8f, 2f);
            Text linkText = textRt.gameObject.AddComponent<Text>();
            linkText.font = legacyFont;
            linkText.fontSize = LinkFontSize;
            linkText.color = AccentTextColor;
            linkText.alignment = TextAnchor.MiddleLeft;
            linkText.horizontalOverflow = HorizontalWrapMode.Overflow;
            linkText.verticalOverflow = VerticalWrapMode.Overflow;
            linkText.supportRichText = false;
            linkText.raycastTarget = false;
            linkText.text = "https://";

            InputField input = fieldRt.gameObject.AddComponent<InputField>();
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.targetGraphic = fieldBg;
            input.transition = Selectable.Transition.None;
            input.textComponent = linkText;
            input.lineType = InputField.LineType.SingleLine;
            input.readOnly = true;
            input.caretColor = AccentTextColor;
            input.selectionColor = WithAlpha(Cyan, 0.35f);
            input.text = "https://";
            fieldRt.gameObject.SetActive(false);

            LinkButton link = root.GetComponent<LinkButton>();
            if (link == null) link = UdonSharpUndo.AddComponent<LinkButton>(root.gameObject);
            link.text = "LINK";
            link.link = "https://";
            link.label = label;
            link.indicator = indicator;
            link.field = input;
            link.fieldRoot = fieldRt.gameObject;
            UdonSharpEditorUtility.CopyProxyToUdon(link);

            UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(link);
            UnityEventTools.AddStringPersistentListener(uiButton.onClick, new UnityAction<string>(udon.SendCustomEvent), nameof(LinkButton.Toggle));

            SetLayerRecursive(root, PointerLayer);
            return PrefabUtility.SaveAsPrefabAsset(root.gameObject, PrefabPath);
        }
        finally
        {
            if (loaded) PrefabUtility.UnloadPrefabContents(root.gameObject);
            else UnityEngine.Object.DestroyImmediate(root.gameObject);
        }
    }

    // ── Assets panel ─────────────────────────────────────────────────

    private static void FillAssetsPanel(GameObject prefab)
    {
        RectTransform panel = FindPanel();
        foreach (QuestBoard leftover in panel.GetComponents<QuestBoard>())
            UdonSharpEditorUtility.DestroyImmediate(leftover);

        MakeClickable(panel);

        Transform old = panel.Find("Links");
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

        RectTransform list = NewUi("Links", panel);
        list.anchorMin = new Vector2(0.5f, 0f);
        list.anchorMax = new Vector2(0.5f, 0f);
        list.pivot = new Vector2(0.5f, 1f);
        list.anchoredPosition = new Vector2(0f, ListTop);
        list.sizeDelta = new Vector2(ListWidth, ListTop - ListBottom);
        VerticalLayoutGroup layout = list.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = ListSpacing;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        for (int i = 0; i < Credits.GetLength(0); i++)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, list);
            go.name = "Link_" + Credits[i, 0].Replace(" ", "");
            LinkButton link = go.GetComponent<LinkButton>();
            link.text = Credits[i, 0];
            link.link = Credits[i, 1];
            // Shown in the editor as well; Start sets them again from text and link.
            link.label.text = Credits[i, 0];
            link.field.text = Credits[i, 1];
            link.field.textComponent.text = Credits[i, 1];
            UdonSharpEditorUtility.CopyProxyToUdon(link);
            PrefabUtility.RecordPrefabInstancePropertyModifications(link);
            PrefabUtility.RecordPrefabInstancePropertyModifications(UdonSharpEditorUtility.GetBackingUdonBehaviour(link));
            PrefabUtility.RecordPrefabInstancePropertyModifications(link.label);
            PrefabUtility.RecordPrefabInstancePropertyModifications(link.field);
            PrefabUtility.RecordPrefabInstancePropertyModifications(link.field.textComponent);
        }

        SetLayerRecursive(panel, PointerLayer);
        EditorSceneManager.MarkSceneDirty(panel.gameObject.scene);
    }

    // The panel may be switched off in the scene, so it is looked up by path through the scene roots rather than with
    // GameObject.Find.
    private static RectTransform FindPanel()
    {
        string[] parts = PanelPath.Split('/');
        foreach (GameObject top in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (top.name != parts[0]) continue;
            Transform found = top.transform.Find(string.Join("/", parts, 1, parts.Length - 1));
            if (found is RectTransform rt && rt.GetComponent<Canvas>() != null) return rt;
        }
        throw new Exception($"No canvas at {PanelPath} in the open scene; open {ScenePath} first.");
    }

    // Makes the panel's world canvas clickable by the VRChat pointer. The collider is a trigger so the player can't
    // bump into it.
    private static void MakeClickable(RectTransform panel)
    {
        GameObject go = panel.gameObject;
        GetOrAdd<GraphicRaycaster>(go);
        BoxCollider collider = GetOrAdd<BoxCollider>(go);
        collider.isTrigger = true;
        Vector2 size = panel.sizeDelta;
        collider.center = new Vector3((0.5f - panel.pivot.x) * size.x, (0.5f - panel.pivot.y) * size.y, 0f);
        collider.size = new Vector3(size.x, size.y, 1f);
        GetOrAdd<VRCUiShape>(go);
        CanvasScaler scaler = GetOrAdd<CanvasScaler>(go);
        scaler.dynamicPixelsPerUnit = DynamicPixelsPerUnit;
        scaler.referencePixelsPerUnit = 100f;
    }

    private static void SetHeight(RectTransform rt, float height)
    {
        LayoutElement element = rt.gameObject.AddComponent<LayoutElement>();
        element.minHeight = height;
        element.preferredHeight = height;
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T component = go.GetComponent<T>();
        return component != null ? component : go.AddComponent<T>();
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }
}
#endif
