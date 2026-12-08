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

// Installs the tutorial: a "TutorialPanel" at the scene root (script, hologram deck with a title, body text, page counter and
// BACK / NEXT / CLOSE pads) and writes every tutorial string into the Localization prefab's tables (see TutorialTexts).
// Rerunnable: the panel is rebuilt each time, and existing localization keys are updated in place.
// Run Tools/Home Gym/Build Prefabs afterwards (or once) so the hand menu's Settings tab shows the Tutorial button.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod TutorialInstaller.BuildFromCommandLine -logFile /tmp/tutorial.log
public static class TutorialInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string ProgramPath = "Assets/Scripts/Tutorial/TutorialPanel.cs";
    private const string LocalizationPrefabPath = "Assets/Shared/Localization/Localization.prefab";
    private const string ButtonPrefabPath = "Assets/HomeGym/MenuButton.prefab";
    private const string ClickSoundPath = "Assets/Sounds/決定ボタンを押す6.mp3";
    private const string PanelName = "TutorialPanel";

    // The deck is laid out in hand-menu style units; MenuScale metres each, as the hand menu (2 mm).
    private static readonly Vector2 DeckSize = new Vector2(360f, 250f);
    private const float DeckScale = 0.003f;
    private const float SpawnDistance = 2.2f;
    private const float SpawnHeight = 1.4f;
    private const float PadRestHeight = 0.01f;
    private const float PadTravel = 0.008f;

    [MenuItem("Tools/Home Gym/Install Tutorial")]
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
            Debug.Log("[TutorialInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[TutorialInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(TutorialPanel)) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(ProgramPath);
        if (script == null) throw new Exception("Missing script " + ProgramPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(ProgramPath, ".asset"));
        AssetDatabase.Refresh();
    }

    public static void Install()
    {
        InstallLocalization();
        InstallPanel();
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

    // ── Panel ────────────────────────────────────────────────────────

    private static void InstallPanel()
    {
        HoloKit kit = LoadKit();
        GameObject buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        if (buttonPrefab == null) throw new Exception("Missing " + ButtonPrefabPath + "; run Tools/Home Gym/Build Prefabs first");

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == PanelName) UnityEngine.Object.DestroyImmediate(go);

        GameObject rootGo = new GameObject(PanelName);
        TutorialPanel panel = UdonSharpUndo.AddComponent<TutorialPanel>(rootGo);

        // The deck sits at the root until the script moves it in front of the player.
        GameObject deckGo = new GameObject("Deck");
        deckGo.transform.SetParent(rootGo.transform, false);
        RectTransform canvas = NewWorldCanvas("Canvas", deckGo.transform, DeckSize, new Vector2(0.5f, 0.5f), DeckScale);
        AddPanelChrome(kit, canvas);

        TextMeshProUGUI header = AddLabel(kit, Place(NewUi("Title", canvas), 0f, DeckSize.y - 20f, DeckSize.x - 30f, 18f), 15f, AccentTextColor, TextAlignmentOptions.Center);
        header.fontStyle = FontStyles.Bold;
        header.characterSpacing = 12f;
        header.text = "tutorial.panel.title";
        AddLocalized(header);
        AddDivider(kit, canvas, DeckSize.y - 34f, DeckSize.x - 24f);

        TextMeshProUGUI pageTitle = AddLabel(kit, Place(NewUi("PageTitle", canvas), 0f, DeckSize.y - 52f, DeckSize.x - 40f, 16f), 13f, GoColor, TextAlignmentOptions.Center);
        pageTitle.fontStyle = FontStyles.Bold;
        pageTitle.characterSpacing = 6f;
        LocalizedText titleText = AddLocalized(pageTitle);

        TextMeshProUGUI body = AddLabel(kit, Place(NewUi("Body", canvas), 0f, 112f, DeckSize.x - 44f, 130f), 9f, TextColor, TextAlignmentOptions.TopLeft);
        body.richText = true;
        body.enableWordWrapping = true;
        body.enableAutoSizing = true;
        body.fontSizeMin = 6f;
        LocalizedText bodyText = AddLocalized(body);

        TextMeshProUGUI pageLabel = AddLabel(kit, Place(NewUi("PageLabel", canvas), 0f, 22f, 60f, 12f), 9f, DimTextColor, TextAlignmentOptions.Center);

        MenuPad back = NewPad(buttonPrefab, canvas, "Back", -110f, 22f, 70f, 24f, Cyan, "tutorial.button.back", "_OnBack", panel);
        MenuPad next = NewPad(buttonPrefab, canvas, "Next", 110f, 22f, 70f, 24f, GoColor, "tutorial.button.next", "_OnNext", panel);
        MenuPad close = NewPad(buttonPrefab, canvas, "Close", DeckSize.x * 0.5f - 30f, DeckSize.y - 20f, 44f, 18f, StopColor, "tutorial.button.close", "_OnClose", panel);

        // Pointer clicks (desktop mouse, VR laser).
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        BoxCollider collider = canvas.gameObject.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.center = new Vector3(0f, 0f, 0f);
        collider.size = new Vector3(DeckSize.x, DeckSize.y, 1f);
        canvas.gameObject.AddComponent<VRC.SDK3.Components.VRCUiShape>();

        AudioSource click = AddClick(deckGo.transform);

        // The VRChat pointer only hits the Default layer, like the hand menu's deck.
        SetLayerRecursive(deckGo.transform, 0);

        Transform anchor = new GameObject("SpawnAnchor").transform;
        anchor.SetParent(rootGo.transform, false);
        PlaceAtSpawn(anchor, scene);

        int pageCount = TutorialTexts.PageIds.Length;
        string[] titleKeys = new string[pageCount];
        string[] bodyKeys = new string[pageCount];
        for (int i = 0; i < pageCount; i++)
        {
            titleKeys[i] = TutorialTexts.TitleKey(TutorialTexts.PageIds[i]);
            bodyKeys[i] = TutorialTexts.BodyKey(TutorialTexts.PageIds[i]);
        }
        // Authored text doubles as the key until the panel first opens and picks a page.
        pageTitle.text = titleKeys[0];
        body.text = bodyKeys[0];

        SerializedObject so = new SerializedObject(panel);
        SetStrings(so.FindProperty("pageTitleKeys"), titleKeys);
        SetStrings(so.FindProperty("pageBodyKeys"), bodyKeys);
        SerializedProperty audience = so.FindProperty("pageAudience");
        audience.arraySize = pageCount;
        for (int i = 0; i < pageCount; i++) audience.GetArrayElementAtIndex(i).intValue = TutorialTexts.PageAudience[i];
        so.FindProperty("deck").objectReferenceValue = deckGo.transform;
        so.FindProperty("spawnAnchor").objectReferenceValue = anchor;
        so.FindProperty("titleText").objectReferenceValue = titleText;
        so.FindProperty("bodyText").objectReferenceValue = bodyText;
        so.FindProperty("pageLabel").objectReferenceValue = pageLabel;
        so.FindProperty("backPad").objectReferenceValue = back;
        so.FindProperty("nextPad").objectReferenceValue = next;
        so.FindProperty("closePad").objectReferenceValue = close;
        so.FindProperty("clickSound").objectReferenceValue = click;
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(panel);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    // In front of the first spawn point at standing eye height, turned to face it. The deck centre is at eye level.
    private static void PlaceAtSpawn(Transform anchor, UnityEngine.SceneManagement.Scene scene)
    {
        Transform spawn = null;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            VRC.SDKBase.VRC_SceneDescriptor descriptor = go.GetComponentInChildren<VRC.SDKBase.VRC_SceneDescriptor>(true);
            if (descriptor != null && descriptor.spawns != null && descriptor.spawns.Length > 0) spawn = descriptor.spawns[0];
        }
        if (spawn == null) throw new Exception("No spawn point in the scene's VRC_SceneDescriptor");

        Vector3 forward = spawn.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;
        anchor.position = spawn.position + forward * SpawnDistance + Vector3.up * SpawnHeight;
        anchor.rotation = Quaternion.LookRotation(forward, Vector3.up);
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }

    private static LocalizedText AddLocalized(TextMeshProUGUI label)
    {
        // The authored text is the key; LocalizedText swaps it for the translation on Start.
        LocalizedText localized = UdonSharpUndo.AddComponent<LocalizedText>(label.gameObject);
        localized.LocalizationManagerAutoSet();
        UdonSharpEditorUtility.CopyProxyToUdon(localized);
        return localized;
    }

    private static MenuPad NewPad(GameObject buttonPrefab, RectTransform parent, string name, float x, float y, float width, float height,
        Color accent, string labelKey, string eventName, TutorialPanel panel)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, parent);
        go.name = name;
        Place((RectTransform)go.transform, x, y, width, height);

        MenuPad pad = go.GetComponent<MenuPad>();
        pad.eventName = eventName;
        pad.argument = 0;
        pad.menu = null;
        pad.localUnitsPerMeter = 1f / DeckScale;
        pad.size = new Vector2(width, height) * DeckScale;
        pad.restHeight = PadRestHeight;
        pad.travel = PadTravel;
        pad.baseColor = new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.35f);
        pad.frameColor = WithAlpha(accent, 0.5f);
        pad.glowColor = WithAlpha(accent, 0.6f);
        pad.fill.color = pad.baseColor;
        pad.frame.color = pad.frameColor;
        pad.mover.Find("Face/Tick").GetComponent<Image>().color = WithAlpha(accent, 0.9f);
        pad.label.text = labelKey;
        pad.label.fontSize = 10f;
        pad.label.fontSizeMax = 10f;
        pad.label.fontSizeMin = 5f;
        AddLocalized(pad.label);
        UdonSharpEditorUtility.CopyProxyToUdon(pad);

        // Pointer clicks go straight to the panel instead of through MenuPad.PointerClick (which only knows the hand menu).
        Button button = go.GetComponent<Button>();
        for (int i = button.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
            UnityEditor.Events.UnityEventTools.RemovePersistentListener(button.onClick, i);
        UnityEditor.Events.UnityEventTools.AddStringPersistentListener(button.onClick,
            new UnityEngine.Events.UnityAction<string>(UdonSharpEditorUtility.GetBackingUdonBehaviour(panel).SendCustomEvent), eventName);
        PrefabUtility.RecordPrefabInstancePropertyModifications(button);

        PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad);
        PrefabUtility.RecordPrefabInstancePropertyModifications(UdonSharpEditorUtility.GetBackingUdonBehaviour(pad));
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.fill);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.frame);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.mover.Find("Face/Tick").GetComponent<Image>());
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.label);
        return pad;
    }

    private static AudioSource AddClick(Transform parent)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClickSoundPath);
        if (clip == null) throw new Exception("Missing " + ClickSoundPath);
        GameObject go = new GameObject("ClickSound");
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.volume = 0.6f;
        source.spatialBlend = 0f;
        return source;
    }

    private static void SetStrings(SerializedProperty property, string[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).stringValue = values[i];
    }
}
#endif
