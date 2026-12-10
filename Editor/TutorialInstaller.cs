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
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static HoloUi;

// Installs the tutorial: a "MenuHint" at the scene root (the "open menu" label for the right controller, the edge-of-view
// arrow and the desktop "press B" label, shown until the hand menu has been opened once) and writes every tutorial string,
// the hand menu Guide tab's included, into the Localization prefab's tables (see TutorialTexts), dropping tutorial keys
// that are no longer used. Removes the earlier "TutorialPanel" and "TutorialGuide" objects.
// Rerunnable: the hint is rebuilt each time, and existing localization keys are updated in place.
// Run Tools/Home Gym/Build Prefabs too so the hand menu has the Guide tab.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod TutorialInstaller.BuildFromCommandLine -logFile /tmp/tutorial.log
public static class TutorialInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string LocalizationPrefabPath = "Assets/Shared/Localization/Localization.prefab";
    private static readonly string[] OldObjectNames = { "TutorialPanel", "TutorialGuide" };

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(MenuHint), "Assets/Scripts/Tutorial/MenuHint.cs"),
    };

    // Hint canvases are in millimetres.
    private static readonly Vector2 ControllerHintSize = new Vector2(110f, 50f);
    private static readonly Vector2 EdgeArrowSize = new Vector2(40f, 40f);
    private static readonly Vector2 DesktopHintSize = new Vector2(150f, 26f);

    [MenuItem("Tools/Home Gym/Install Tutorial")]
    public static void InstallMenu()
    {
        EnsureProgramAssets();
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
            Debug.Log("[TutorialInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[TutorialInstaller] Install failed.\n{ex}");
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
        InstallLocalization();
        InstallScene();
    }

    // ── Localization ─────────────────────────────────────────────────

    private static void InstallLocalization()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(LocalizationPrefabPath);
        try
        {
            LocalizationManager manager = root.GetComponentInChildren<LocalizationManager>(true);
            if (manager == null) throw new Exception("No LocalizationManager in " + LocalizationPrefabPath);

            SerializedObject managerSo = new SerializedObject(manager);
            SerializedProperty keys = managerSo.FindProperty("keys");
            SerializedProperty tableRefs = managerSo.FindProperty("tables");
            int tableCount = tableRefs.arraySize;

            SerializedObject[] tableSos = new SerializedObject[tableCount];
            string[] codes = new string[tableCount];
            for (int t = 0; t < tableCount; t++)
            {
                LanguageTable table = (LanguageTable)tableRefs.GetArrayElementAtIndex(t).objectReferenceValue;
                tableSos[t] = new SerializedObject(table);
                codes[t] = tableSos[t].FindProperty("languageCode").stringValue;
            }

            // Tutorial keys the old single panel used (its pages, BACK / NEXT) go, with their row in every table.
            HashSet<string> current = new HashSet<string>(TutorialTexts.Entries.Select(e => e[0]));
            for (int i = keys.arraySize - 1; i >= 0; i--)
            {
                string key = keys.GetArrayElementAtIndex(i).stringValue;
                if (!key.StartsWith("tutorial.") || current.Contains(key)) continue;
                keys.DeleteArrayElementAtIndex(i);
                for (int t = 0; t < tableCount; t++)
                {
                    SerializedProperty texts = tableSos[t].FindProperty("texts");
                    if (i < texts.arraySize) texts.DeleteArrayElementAtIndex(i);
                }
            }

            foreach (string[] entry in TutorialTexts.Entries)
            {
                int index = IndexOfKey(keys, entry[0]);
                if (index < 0)
                {
                    index = keys.arraySize;
                    keys.arraySize = index + 1;
                    keys.GetArrayElementAtIndex(index).stringValue = entry[0];
                }

                for (int t = 0; t < tableCount; t++)
                {
                    SerializedProperty texts = tableSos[t].FindProperty("texts");
                    // Every table must reach the key's index; missing translations stay empty and fall back to English.
                    if (texts.arraySize <= index) texts.arraySize = index + 1;
                    texts.GetArrayElementAtIndex(index).stringValue = TextFor(entry, codes[t]);
                }
            }

            managerSo.ApplyModifiedPropertiesWithoutUndo();
            for (int t = 0; t < tableCount; t++)
            {
                tableSos[t].ApplyModifiedPropertiesWithoutUndo();
                UdonSharpEditorUtility.CopyProxyToUdon((LanguageTable)tableSos[t].targetObject);
            }
            UdonSharpEditorUtility.CopyProxyToUdon(manager);
            PrefabUtility.SaveAsPrefabAsset(root, LocalizationPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static string TextFor(string[] entry, string languageCode)
    {
        if (languageCode == "en") return entry[1];
        if (languageCode == "ja") return entry[2];
        return "";
    }

    private static int IndexOfKey(SerializedProperty keys, string key)
    {
        for (int i = 0; i < keys.arraySize; i++)
            if (keys.GetArrayElementAtIndex(i).stringValue == key) return i;
        return -1;
    }

    // ── Scene ────────────────────────────────────────────────────────

    private static void InstallScene()
    {
        HoloKit overlayKit = OverlayKit(LoadKit());
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (OldObjectNames.Contains(go.name) || go.name == MenuHint.ObjectName) UnityEngine.Object.DestroyImmediate(go);

        BuildMenuHint(overlayKit, scene);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    // ── Menu hint ────────────────────────────────────────────────────

    private static void BuildMenuHint(HoloKit kit, UnityEngine.SceneManagement.Scene scene)
    {
        GameObject hintGo = new GameObject(MenuHint.ObjectName);
        SceneManager.MoveGameObjectToScene(hintGo, scene);
        MenuHint hint = UdonSharpUndo.AddComponent<MenuHint>(hintGo);

        // Above the right controller: the label on a panel, an arrow under it pointing down at the controller. The canvas
        // pivot is the arrow tip.
        RectTransform controller = NewHintCanvas("ControllerHint", hintGo.transform, ControllerHintSize, new Vector2(0.5f, 0f));
        const float arrowHeight = 12f;
        RectTransform plate = Place(NewUi("Plate", controller), 0f, arrowHeight + 4f + (ControllerHintSize.y - arrowHeight - 4f) * 0.5f,
            ControllerHintSize.x, ControllerHintSize.y - arrowHeight - 4f);
        AddPanelChrome(kit, plate);
        TextMeshProUGUI open = AddLabel(kit, Place(NewUi("Label", plate), 0f, 22f, ControllerHintSize.x - 12f, 14f), 12f, AccentTextColor, TextAlignmentOptions.Center);
        open.fontStyle = FontStyles.Bold;
        open.characterSpacing = 8f;
        open.text = TutorialTexts.HintVrKey;
        AddLocalized(open);
        TextMeshProUGUI sub = AddLabel(kit, Place(NewUi("Sub", plate), 0f, 9f, ControllerHintSize.x - 12f, 9f), 7f, DimTextColor, TextAlignmentOptions.Center);
        sub.characterSpacing = 4f;
        sub.text = TutorialTexts.HintVrSubKey;
        AddLocalized(sub);
        Chevron(kit, controller, 0f, 0f, 16f, 2.4f, true);

        // At the edge of the view: an arrow pointing along +y, turned by the script towards the controller.
        RectTransform edge = NewHintCanvas("EdgeArrow", hintGo.transform, EdgeArrowSize, new Vector2(0.5f, 0.5f));
        Image disc = AddImage(Place(NewUi("Disc", edge), 0f, EdgeArrowSize.y * 0.5f, EdgeArrowSize.x, EdgeArrowSize.y), kit.Panel, PanelColor);
        disc.sprite = kit.Disc;
        Image ringImage = AddImage(Place(NewUi("Ring", edge), 0f, EdgeArrowSize.y * 0.5f, EdgeArrowSize.x, EdgeArrowSize.y), kit.Glow, WithAlpha(Cyan, 0.7f));
        ringImage.sprite = kit.Ring;
        Chevron(kit, edge, 0f, EdgeArrowSize.y * 0.5f + 7f, 14f, 3f, false);
        Chevron(kit, edge, 0f, EdgeArrowSize.y * 0.5f - 2f, 14f, 3f, false);

        // Desktop: bottom right of the view.
        RectTransform desktop = NewHintCanvas("DesktopHint", hintGo.transform, DesktopHintSize, new Vector2(0.5f, 0.5f));
        AddPanelChrome(kit, desktop);
        TextMeshProUGUI press = AddLabel(kit, Inset(NewUi("Label", desktop), 10f, 3f, 10f, 3f), 11f, AccentTextColor, TextAlignmentOptions.Center);
        press.fontStyle = FontStyles.Bold;
        press.characterSpacing = 8f;
        press.text = TutorialTexts.HintDesktopKey;
        AddLocalized(press);

        controller.gameObject.SetActive(false);
        edge.gameObject.SetActive(false);
        desktop.gameObject.SetActive(false);

        SerializedObject so = new SerializedObject(hint);
        so.FindProperty("controllerHint").objectReferenceValue = controller;
        so.FindProperty("edgeArrow").objectReferenceValue = edge;
        so.FindProperty("desktopHint").objectReferenceValue = desktop;
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(hint);
    }

    private static RectTransform NewHintCanvas(string name, Transform parent, Vector2 size, Vector2 pivot)
    {
        return NewWorldCanvas(name, parent, size, pivot, Mm);
    }

    // Two glowing bars meeting at the tip (x, y), pointing down or up.
    private static void Chevron(HoloKit kit, RectTransform parent, float x, float y, float armLength, float thickness, bool down)
    {
        float c = armLength * 0.5f * Mathf.Sqrt(0.5f);
        float side = down ? 1f : -1f;
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? -1f : 1f;
            RectTransform arm = Place(NewUi("Arrow" + i, parent), x + sx * c, y + side * c, armLength, thickness);
            arm.localRotation = Quaternion.Euler(0f, 0f, sx * side * 45f);
            AddImage(arm, kit.Glow, WithAlpha(Cyan, 0.95f));
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static LocalizedText AddLocalized(TextMeshProUGUI label)
    {
        // The authored text is the key; LocalizedText swaps it for the translation on Start.
        LocalizedText localized = UdonSharpUndo.AddComponent<LocalizedText>(label.gameObject);
        localized.LocalizationManagerAutoSet();
        UdonSharpEditorUtility.CopyProxyToUdon(localized);
        return localized;
    }
}
#endif
