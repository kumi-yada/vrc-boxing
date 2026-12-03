#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;

// Builds the home gym prefabs:
//  - HomeGymPlayerObjects.prefab: VRCPlayerObject holding the tracker, scores, exercise HUD and the
//    exercise menu. ExcerciseUI/WorkoutArea locate these via Networking.GetPlayerObjects.
//  - WorkoutArea.prefab: trigger volume in which players may open their exercise menu.
//  - ExerciseHud.prefab: head-locked, always-on-top gauge showing head height against the thresholds.
//  - ExerciseMenu.prefab: the "Wrap Deck" hand menu of physical push pads worn above the off-hand wrist.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HomeGymBuilder.BuildFromCommandLine -logFile /tmp/homegym-build.log
public static class HomeGymBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string PrefabPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string MenuPrefabPath = Root + "/ExerciseMenu.prefab";
    private const string WorkoutAreaPrefabPath = Root + "/WorkoutArea.prefab";
    private const string HudPrefabPath = Root + "/ExerciseHud.prefab";
    private const string HudTextMaterialPath = Root + "/HudTextOverlay.mat";
    private const string OverlayMaterialPath = "Assets/Shared/Notification/AlwaysOnTopUI.mat";
    private const string MaterialsRoot = Root + "/Materials";
    private const string LeatherMaterialPath = Root + "/Models/Leather.mat";
    private const string RepSoundPath = Root + "/Sounds/pickupCoin.wav";
    private const string ClickSoundPath = Root + "/Sounds/Press.mp3";
    private const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
    private const int UiLayer = 5;

    private static readonly Vector3 StandaloneAreaSize = new Vector3(4f, 3f, 4f);

    [MenuItem("Tools/Home Gym/Build Prefabs")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        UdonSharpCompilerV1.CompileSync();
        RelinkSerializedPrograms();
        BuildAll();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            RelinkSerializedPrograms();
            BuildAll();
            AssetDatabase.SaveAssets();
            Debug.Log("[HomeGymBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[HomeGymBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void BuildAll()
    {
        BuildWorkoutAreaPrefab();
        BuildMenuPrefab();
        BuildHudPrefab();
        BuildPlayerObjects();
    }

    private static void EnsureProgramAssets()
    {
        Type[] types =
        {
            typeof(ExcerciseTracker), typeof(ExcerciseUI), typeof(ExerciseScores), typeof(MenuPad),
            typeof(HudFollower), typeof(WorkoutArea), typeof(ExerciseHud),
        };
        bool created = false;
        foreach (Type t in types)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = $"{Root}/Scripts/{t.Name}.cs";
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (script == null) throw new Exception("Missing script " + scriptPath);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    // Prefabs copied from the home-gym project reference compiled programs that were never
    // committed there, so point them at the ones regenerated here.
    private static void RelinkSerializedPrograms()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            bool changed = false;
            foreach (UdonBehaviour behaviour in contents.GetComponentsInChildren<UdonBehaviour>(true))
            {
                AbstractUdonProgramSource source = behaviour.programSource;
                if (source == null) continue;
                SerializedObject so = new SerializedObject(behaviour);
                SerializedProperty prop = so.FindProperty("serializedProgramAsset");
                if (prop.objectReferenceValue == source.SerializedProgramAsset) continue;
                prop.objectReferenceValue = source.SerializedProgramAsset;
                so.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
            if (changed) PrefabUtility.SaveAsPrefabAsset(contents, path);
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void BuildWorkoutAreaPrefab()
    {
        GameObject area = new GameObject("WorkoutArea");
        try
        {
            AddWorkoutArea(area, StandaloneAreaSize);
            PrefabUtility.SaveAsPrefabAsset(area, WorkoutAreaPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(area);
        }
    }

    private static void AddWorkoutArea(GameObject go, Vector3 size)
    {
        BoxCollider box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        box.center = new Vector3(0f, size.y * 0.5f, 0f);
        UdonSharpUndo.AddComponent<WorkoutArea>(go);
    }

    private static void BuildPlayerObjects()
    {
        GameObject root = new GameObject("HomeGymPlayerObjects");
        try
        {
            root.AddComponent<VRCPlayerObject>();

            GameObject hud = InstantiatePrefab(HudPrefabPath, root.transform);
            GameObject menu = InstantiatePrefab(MenuPrefabPath, root.transform);

            GameObject scoresGo = new GameObject("ExerciseScores");
            scoresGo.transform.SetParent(root.transform, false);
            UdonSharpUndo.AddComponent<ExerciseScores>(scoresGo);

            GameObject trackerGo = new GameObject("ExerciseTracker");
            trackerGo.transform.SetParent(root.transform, false);
            ExcerciseTracker tracker = UdonSharpUndo.AddComponent<ExcerciseTracker>(trackerGo);

            Transform repSound = menu.transform.Find("RepSound");
            if (repSound == null) throw new Exception("ExerciseMenu is missing RepSound");

            // Values tuned in the home-gym scene, which override the script defaults.
            SerializedObject so = new SerializedObject(tracker);
            so.FindProperty("calibrationDuration").floatValue = 2f;
            so.FindProperty("positionSmoothing").floatValue = 5f;
            so.FindProperty("repCompleteSFX").objectReferenceValue = repSound.GetComponent<AudioSource>();
            so.ApplyModifiedPropertiesWithoutUndo();

            ExerciseHud hudScript = hud.GetComponent<ExerciseHud>();
            SerializedObject hudSo = new SerializedObject(hudScript);
            hudSo.FindProperty("tracker").objectReferenceValue = tracker;
            hudSo.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(hudScript);

            GameObject indicator = BuildHoldIndicator(root.transform, out Image indicatorFill);
            ExcerciseUI menuScript = menu.GetComponent<ExcerciseUI>();
            SerializedObject menuSo = new SerializedObject(menuScript);
            menuSo.FindProperty("holdIndicator").objectReferenceValue = indicator;
            menuSo.FindProperty("holdIndicatorFill").objectReferenceValue = indicatorFill;
            menuSo.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(menuScript);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // ── Wrap Deck hand menu ─────────────────────────────────────────
    // Deck space: origin at the bottom edge (the wrist cuff), +y up, the pads face the player along -z.
    private const float DeckWidth = 0.24f;
    private const float DeckHeight = 0.22f;
    private const float TuneWidth = 0.15f;
    private const float PadRestHeight = 0.012f;
    private const float PadTravel = 0.008f;

    private static readonly Color PlateColor = new Color(0.08f, 0.085f, 0.1f, 1f);
    private static readonly Color TrimColor = new Color(0.95f, 0.72f, 0.25f, 1f);
    private static readonly Color TapeColor = new Color(0.9f, 0.88f, 0.82f, 1f);
    private static readonly Color RedPadColor = new Color(0.72f, 0.08f, 0.08f, 1f);
    private static readonly Color DarkPadColor = new Color(0.17f, 0.18f, 0.21f, 1f);
    private static readonly Color GlowColor = new Color(1f, 0.75f, 0.25f, 1f);
    private static readonly Color InkColor = new Color(0.12f, 0.12f, 0.14f, 1f);
    private static readonly Color TextColor = new Color(1f, 1f, 1f, 0.95f);
    private static readonly Color DimTextColor = new Color(1f, 1f, 1f, 0.6f);

    private class DeckKit
    {
        public TMP_FontAsset Font;
        public Material Plate, Trim, Tape, RedPad, DarkPad;
    }

    private static void BuildMenuPrefab()
    {
        DeckKit kit = new DeckKit
        {
            Font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath),
            Plate = GetDeckMaterial("MenuPlate", PlateColor, false, 0.45f),
            Trim = GetDeckMaterial("MenuTrim", TrimColor, false, 0.7f),
            Tape = GetDeckMaterial("MenuTape", TapeColor, true, 0.15f),
            RedPad = GetDeckMaterial("MenuPadRed", RedPadColor, true, 0.35f),
            DarkPad = GetDeckMaterial("MenuPadDark", DarkPadColor, true, 0.35f),
        };
        if (kit.Font == null) throw new Exception("Missing " + FontPath);
        kit.Trim.SetColor("_EmissionColor", TrimColor * 0.4f);

        GameObject root = new GameObject("ExerciseMenu");
        try
        {
            AudioSource repSound = AddAudio(root.transform, "RepSound", RepSoundPath, 0.6f);
            AudioSource clickSound = AddAudio(root.transform, "ClickSound", ClickSoundPath, 0.5f);

            Transform tape = NewBox("Tape", root.transform, Vector3.zero, Vector3.one, kit.Tape);
            tape.gameObject.SetActive(false);

            Transform deck = NewChild("Deck", root.transform, Vector3.zero);
            Transform body = NewChild("Body", deck, Vector3.zero);
            NewBox("Plate", body, new Vector3(0f, DeckHeight * 0.5f, 0.004f), new Vector3(DeckWidth, DeckHeight, 0.008f), kit.Plate);
            NewBox("Cuff", body, new Vector3(0f, 0.008f, 0.001f), new Vector3(DeckWidth + 0.012f, 0.016f, 0.016f), kit.Tape);
            NewBox("Trim", body, new Vector3(0f, DeckHeight - 0.0015f, -0.001f), new Vector3(DeckWidth, 0.003f, 0.01f), kit.Trim);

            float tabY = DeckHeight - 0.024f;
            MenuPad trainTab = NewPad(kit, body, "TrainTab", new Vector2(-0.0575f, tabY), new Vector2(0.105f, 0.03f), kit.Tape, TapeColor, InkColor, "TRAIN", 0.13f, "_OnTrainTab", 0);
            MenuPad settingsTab = NewPad(kit, body, "SettingsTab", new Vector2(0.0575f, tabY), new Vector2(0.105f, 0.03f), kit.Tape, TapeColor, InkColor, "SETTINGS", 0.13f, "_OnSettingsTab", 0);
            TextMeshPro header = NewText(kit, body, "Header", new Vector2(0f, DeckHeight - 0.058f), new Vector2(DeckWidth - 0.02f, 0.022f), 0.15f, TrimColor, TextAlignmentOptions.Center);
            header.fontStyle = FontStyles.Bold;

            Transform listPage = NewChild("ListPage", body, Vector3.zero);
            MenuPad[] listPads = new MenuPad[6];
            for (int i = 0; i < listPads.Length; i++)
            {
                Vector2 pos = new Vector2(i % 2 == 0 ? -0.0575f : 0.0575f, 0.125f - (i / 2) * 0.04f);
                listPads[i] = NewPad(kit, listPage, "Slot" + i, pos, new Vector2(0.105f, 0.032f), kit.DarkPad, DarkPadColor, TextColor, "", 0.12f, "_OnListPad", i);
            }

            Transform sessionPage = NewChild("SessionPage", body, Vector3.zero);
            TextMeshPro count = NewText(kit, sessionPage, "Count", new Vector2(-0.05f, 0.112f), new Vector2(0.12f, 0.05f), 0.45f, TextColor, TextAlignmentOptions.Center);
            count.fontStyle = FontStyles.Bold;
            TextMeshPro unit = NewText(kit, sessionPage, "Unit", new Vector2(-0.05f, 0.08f), new Vector2(0.12f, 0.012f), 0.08f, DimTextColor, TextAlignmentOptions.Center);
            TextMeshPro best = NewText(kit, sessionPage, "Best", new Vector2(0.06f, 0.12f), new Vector2(0.1f, 0.016f), 0.1f, TrimColor, TextAlignmentOptions.Center);
            TextMeshPro status = NewText(kit, sessionPage, "Status", new Vector2(0.06f, 0.092f), new Vector2(0.1f, 0.03f), 0.075f, DimTextColor, TextAlignmentOptions.Center);
            status.enableWordWrapping = true;
            MenuPad start = NewPad(kit, sessionPage, "Start", new Vector2(-0.0575f, 0.04f), new Vector2(0.105f, 0.034f), kit.RedPad, RedPadColor, TextColor, "START", 0.14f, "_OnStart", 0);
            MenuPad back = NewPad(kit, sessionPage, "Back", new Vector2(0.0575f, 0.04f), new Vector2(0.105f, 0.034f), kit.DarkPad, DarkPadColor, TextColor, "< BACK", 0.12f, "_OnBack", 0);
            MenuPad finish = NewPad(kit, sessionPage, "Finish", new Vector2(0f, 0.04f), new Vector2(0.15f, 0.034f), kit.RedPad, RedPadColor, TextColor, "FINISH", 0.14f, "_OnFinish", 0);

            Transform settingsPage = NewChild("SettingsPage", body, Vector3.zero);
            string[] settingNames = { "Menu hand", "Exercise HUD", "Rep sound", "Haptics", "Wrist tuck" };
            MenuPad[] settingPads = new MenuPad[settingNames.Length];
            for (int i = 0; i < settingNames.Length; i++)
            {
                float y = 0.13f - i * 0.027f;
                NewText(kit, settingsPage, "Label" + i, new Vector2(-0.045f, y), new Vector2(0.13f, 0.02f), 0.11f, TextColor, TextAlignmentOptions.Left).text = settingNames[i];
                settingPads[i] = NewPad(kit, settingsPage, "Setting" + i, new Vector2(0.07f, y), new Vector2(0.07f, 0.022f), kit.DarkPad, DarkPadColor, TextColor, "", 0.1f, "_OnSettingPad", i);
            }

            float tuneX = DeckWidth * 0.5f + 0.012f + TuneWidth * 0.5f;
            Transform tuneDeck = NewChild("TuneDeck", body, new Vector3(tuneX, 0f, 0f));
            NewBox("Plate", tuneDeck, new Vector3(0f, DeckHeight * 0.5f, 0.004f), new Vector3(TuneWidth, DeckHeight, 0.008f), kit.Plate);
            NewBox("Trim", tuneDeck, new Vector3(0f, DeckHeight - 0.0015f, -0.001f), new Vector3(TuneWidth, 0.003f, 0.01f), kit.Trim);
            TextMeshPro tuneTitle = NewText(kit, tuneDeck, "Title", new Vector2(0f, DeckHeight - 0.02f), new Vector2(TuneWidth - 0.02f, 0.018f), 0.11f, TrimColor, TextAlignmentOptions.Center);
            tuneTitle.text = "TUNE (SUPPORTER)";
            MenuPad[] tunePads = new MenuPad[12];
            TextMeshPro[] tuneLabels = new TextMeshPro[6];
            for (int i = 0; i < tuneLabels.Length; i++)
            {
                float y = DeckHeight - 0.048f - i * 0.028f;
                tuneLabels[i] = NewText(kit, tuneDeck, "Value" + i, new Vector2(-0.025f, y), new Vector2(0.09f, 0.02f), 0.09f, TextColor, TextAlignmentOptions.Left);
                tunePads[i * 2] = NewPad(kit, tuneDeck, "Minus" + i, new Vector2(0.035f, y), new Vector2(0.024f, 0.022f), kit.DarkPad, DarkPadColor, TextColor, "-", 0.16f, "_OnTunePad", i * 2);
                tunePads[i * 2 + 1] = NewPad(kit, tuneDeck, "Plus" + i, new Vector2(0.063f, y), new Vector2(0.024f, 0.022f), kit.DarkPad, DarkPadColor, TextColor, "+", 0.16f, "_OnTunePad", i * 2 + 1);
            }

            // TextMeshPro only initialises on active objects, so pages are hidden after their text exists.
            sessionPage.gameObject.SetActive(false);
            settingsPage.gameObject.SetActive(false);
            tuneDeck.gameObject.SetActive(false);
            deck.gameObject.SetActive(false);

            ExcerciseUI ui = UdonSharpUndo.AddComponent<ExcerciseUI>(root);
            SerializedObject so = new SerializedObject(ui);
            so.FindProperty("deck").objectReferenceValue = deck;
            so.FindProperty("deckBody").objectReferenceValue = body;
            so.FindProperty("tape").objectReferenceValue = tape;
            so.FindProperty("tuneDeck").objectReferenceValue = tuneDeck;
            so.FindProperty("clickSound").objectReferenceValue = clickSound;
            so.FindProperty("repSound").objectReferenceValue = repSound;
            so.FindProperty("trainTab").objectReferenceValue = trainTab;
            so.FindProperty("settingsTab").objectReferenceValue = settingsTab;
            so.FindProperty("headerLabel").objectReferenceValue = header;
            so.FindProperty("listPage").objectReferenceValue = listPage.gameObject;
            SetArray(so.FindProperty("listPads"), listPads);
            so.FindProperty("sessionPage").objectReferenceValue = sessionPage.gameObject;
            so.FindProperty("startPad").objectReferenceValue = start;
            so.FindProperty("finishPad").objectReferenceValue = finish;
            so.FindProperty("backPad").objectReferenceValue = back;
            so.FindProperty("countLabel").objectReferenceValue = count;
            so.FindProperty("unitLabel").objectReferenceValue = unit;
            so.FindProperty("bestLabel").objectReferenceValue = best;
            so.FindProperty("statusLabel").objectReferenceValue = status;
            so.FindProperty("settingsPage").objectReferenceValue = settingsPage.gameObject;
            SetArray(so.FindProperty("settingPads"), settingPads);
            SetArray(so.FindProperty("tunePads"), tunePads);
            SetArray(so.FindProperty("tuneLabels"), tuneLabels);
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ui);

            PrefabUtility.SaveAsPrefabAsset(root, MenuPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static MenuPad NewPad(DeckKit kit, Transform parent, string name, Vector2 pos, Vector2 size, Material material,
        Color baseColor, Color textColor, string text, float fontSize, string eventName, int argument)
    {
        const float capDepth = 0.012f;
        Transform root = NewChild(name, parent, new Vector3(pos.x, pos.y, 0f));
        Transform mover = NewChild("Mover", root, Vector3.zero);
        Transform cap = NewBox("Cap", mover, new Vector3(0f, 0f, -PadRestHeight + capDepth * 0.5f), new Vector3(size.x, size.y, capDepth), material);
        TextMeshPro label = NewText(kit, mover, "Label", Vector2.zero, size * 0.9f, fontSize, textColor, TextAlignmentOptions.Center);
        label.transform.localPosition = new Vector3(0f, 0f, -PadRestHeight - 0.0005f);
        label.text = text;
        label.fontStyle = FontStyles.Bold;

        MenuPad pad = UdonSharpUndo.AddComponent<MenuPad>(root.gameObject);
        pad.eventName = eventName;
        pad.argument = argument;
        pad.mover = mover;
        pad.capRenderer = cap.GetComponent<Renderer>();
        pad.label = label;
        pad.size = size;
        pad.restHeight = PadRestHeight;
        pad.travel = PadTravel;
        pad.baseColor = baseColor;
        pad.glowColor = GlowColor;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
        return pad;
    }

    // TextMeshPro (3D) font size is a tenth of the em height in metres, so 0.1 ≈ 1 cm.
    private static TextMeshPro NewText(DeckKit kit, Transform parent, string name, Vector2 pos, Vector2 size, float fontSize,
        Color color, TextAlignmentOptions alignment)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(pos.x, pos.y, -0.001f);
        TextMeshPro text = go.AddComponent<TextMeshPro>();
        text.font = kit.Font;
        text.rectTransform.sizeDelta = size;
        text.enableAutoSizing = true;
        text.fontSizeMax = fontSize;
        text.fontSizeMin = fontSize * 0.5f;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.text = "";
        return text;
    }

    private static Transform NewChild(string name, Transform parent, Vector3 localPosition)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        return go.transform;
    }

    // Colliders are stripped: pads are pressed by fingertip tests in ExcerciseUI, and colliders would let the pointer and physics interfere.
    private static Transform NewBox(string name, Transform parent, Vector3 localPosition, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = scale;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return go.transform;
    }

    private static AudioSource AddAudio(Transform parent, string name, string clipPath, float volume)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
        if (clip == null) throw new Exception("Missing " + clipPath);
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.volume = volume;
        source.spatialBlend = 0f;
        return source;
    }

    // Pads borrow only the gym mat's leather normal map: its albedo is black and would swallow the tint.
    private static Material GetDeckMaterial(string name, Color color, bool leatherGrain, float smoothness)
    {
        if (!AssetDatabase.IsValidFolder(MaterialsRoot)) AssetDatabase.CreateFolder(Root, "Materials");
        string path = $"{MaterialsRoot}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Standard")) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_Color", color);
        material.SetFloat("_Glossiness", smoothness);
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        material.SetColor("_EmissionColor", Color.black);

        Texture normal = null;
        if (leatherGrain)
        {
            Material leather = AssetDatabase.LoadAssetAtPath<Material>(LeatherMaterialPath);
            if (leather == null) throw new Exception("Missing " + LeatherMaterialPath);
            normal = leather.GetTexture("_BumpMap");
        }
        material.SetTexture("_BumpMap", normal);
        material.SetTextureScale("_MainTex", new Vector2(0.15f, 0.15f));
        if (normal != null) material.EnableKeyword("_NORMALMAP");
        else material.DisableKeyword("_NORMALMAP");
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    // One head-locked anchor carries three canvases spread across the view, each turned to face the eye.
    // Canvas units are millimetres (scale 0.001), so sizes below read as physical sizes at the HUD.
    private static void BuildHudPrefab()
    {
        Material overlay = AssetDatabase.LoadAssetAtPath<Material>(OverlayMaterialPath);
        if (overlay == null) throw new Exception("Missing " + OverlayMaterialPath);
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new Exception("Missing " + FontPath);
        Material textMaterial = GetHudTextMaterial(font);
        Sprite rounded = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        Sprite knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        Color panelColor = new Color(0.04f, 0.05f, 0.08f, 0.6f);
        const float distance = 0.55f;

        GameObject root = new GameObject("ExerciseHud");
        try
        {
            root.layer = UiLayer;
            HudFollower follower = UdonSharpUndo.AddComponent<HudFollower>(root);
            follower.distance = distance;
            follower.sideOffset = 0f;
            follower.verticalOffset = 0f;
            follower.smooth = 12f;
            UdonSharpEditorUtility.CopyProxyToUdon(follower);

            GameObject content = new GameObject("Content");
            content.layer = UiLayer;
            content.transform.SetParent(root.transform, false);

            RectTransform title = NewHudCanvas("TitleCanvas", content.transform, new Vector2(150f, 24f), new Vector2(0f, 0.2f), distance);
            AddPanel(Stretch(NewUi("Background", title)), overlay, rounded, panelColor);
            TextMeshProUGUI exerciseLabel = AddText(Stretch(NewUi("Exercise", title)), font, textMaterial, 13f, new Color(1f, 1f, 1f, 0.85f));
            exerciseLabel.fontStyle = FontStyles.Bold;

            RectTransform side = NewHudCanvas("GaugeCanvas", content.transform, new Vector2(90f, 230f), new Vector2(0.3f, -0.02f), distance);
            AddPanel(Stretch(NewUi("Background", side)), overlay, rounded, panelColor);
            TextMeshProUGUI countLabel = AddText(TopBand(NewUi("Count", side), -8f, 46f), font, textMaterial, 42f, Color.white);
            countLabel.fontStyle = FontStyles.Bold;
            TextMeshProUGUI unitLabel = AddText(TopBand(NewUi("Unit", side), -54f, 12f), font, textMaterial, 9f, new Color(1f, 1f, 1f, 0.6f));

            RectTransform gauge = NewUi("Gauge", side);
            gauge.anchorMin = Vector2.zero;
            gauge.anchorMax = Vector2.one;
            gauge.offsetMin = new Vector2(0f, 16f);
            gauge.offsetMax = new Vector2(0f, -80f);

            RectTransform track = NewUi("Track", gauge);
            track.anchorMin = new Vector2(0.5f, 0f);
            track.anchorMax = new Vector2(0.5f, 1f);
            track.sizeDelta = new Vector2(8f, 0f);
            AddImage(track, overlay, new Color(1f, 1f, 1f, 0.15f));

            RectTransform zone = NewUi("Zone", track);
            zone.anchorMin = Vector2.zero;
            zone.anchorMax = new Vector2(1f, 0f);
            zone.pivot = new Vector2(0.5f, 0f);
            zone.sizeDelta = new Vector2(10f, 0f);
            Image zoneImage = AddImage(zone, overlay, new Color(0.35f, 0.95f, 0.55f, 0.2f));

            RectTransform lineB = BottomAnchored(NewUi("LineB", track), new Vector2(48f, 3f));
            Image lineBImage = AddImage(lineB, overlay, Color.white);
            RectTransform lineA = BottomAnchored(NewUi("LineA", track), new Vector2(48f, 3f));
            Image lineAImage = AddImage(lineA, overlay, Color.white);
            RectTransform marker = BottomAnchored(NewUi("Marker", track), new Vector2(20f, 20f));
            Image markerImage = AddImage(marker, overlay, Color.white);
            markerImage.sprite = knob;

            RectTransform prompt = NewHudCanvas("PromptCanvas", content.transform, new Vector2(170f, 32f), new Vector2(0f, -0.15f), distance);
            AddPanel(Stretch(NewUi("Background", prompt)), overlay, rounded, panelColor);
            TextMeshProUGUI promptLabel = AddText(Stretch(NewUi("Prompt", prompt)), font, textMaterial, 18f, Color.white);
            promptLabel.fontStyle = FontStyles.Bold;

            ExerciseHud hud = UdonSharpUndo.AddComponent<ExerciseHud>(root);
            SerializedObject so = new SerializedObject(hud);
            so.FindProperty("content").objectReferenceValue = content;
            so.FindProperty("gauge").objectReferenceValue = gauge.gameObject;
            so.FindProperty("promptPanel").objectReferenceValue = prompt.gameObject;
            so.FindProperty("track").objectReferenceValue = track;
            so.FindProperty("zone").objectReferenceValue = zone;
            so.FindProperty("lineA").objectReferenceValue = lineA;
            so.FindProperty("lineB").objectReferenceValue = lineB;
            so.FindProperty("marker").objectReferenceValue = marker;
            so.FindProperty("zoneImage").objectReferenceValue = zoneImage;
            so.FindProperty("lineAImage").objectReferenceValue = lineAImage;
            so.FindProperty("lineBImage").objectReferenceValue = lineBImage;
            so.FindProperty("markerImage").objectReferenceValue = markerImage;
            so.FindProperty("exerciseLabel").objectReferenceValue = exerciseLabel;
            so.FindProperty("countLabel").objectReferenceValue = countLabel;
            so.FindProperty("unitLabel").objectReferenceValue = unitLabel;
            so.FindProperty("promptLabel").objectReferenceValue = promptLabel;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(hud);

            PrefabUtility.SaveAsPrefabAsset(root, HudPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // Radial ring shown at the right hand while the menu gesture is held; ExcerciseUI positions it and drives the fill.
    private static GameObject BuildHoldIndicator(Transform parent, out Image fill)
    {
        Material overlay = AssetDatabase.LoadAssetAtPath<Material>(OverlayMaterialPath);
        if (overlay == null) throw new Exception("Missing " + OverlayMaterialPath);
        Sprite knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

        RectTransform canvas = NewUi("MenuHoldIndicator", parent);
        canvas.sizeDelta = new Vector2(50f, 50f);
        canvas.localScale = Vector3.one * 0.001f;
        canvas.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;

        AddImage(Stretch(NewUi("Background", canvas)), overlay, new Color(0.04f, 0.05f, 0.08f, 0.6f)).sprite = knob;

        fill = AddImage(Stretch(NewUi("Fill", canvas)), overlay, new Color(0.35f, 0.95f, 0.55f, 1f));
        fill.sprite = knob;
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 0f;

        RectTransform hole = NewUi("Hole", canvas);
        hole.sizeDelta = new Vector2(34f, 34f);
        AddImage(hole, overlay, new Color(0.04f, 0.05f, 0.08f, 0.85f)).sprite = knob;

        canvas.gameObject.SetActive(false);
        return canvas.gameObject;
    }

    // The anchor sits `distance` ahead of the eye, so offset canvases are rotated to face back along the eye ray.
    private static RectTransform NewHudCanvas(string name, Transform parent, Vector2 size, Vector2 offset, float distance)
    {
        RectTransform rt = NewUi(name, parent);
        rt.sizeDelta = size;
        rt.localPosition = new Vector3(offset.x, offset.y, 0f);
        rt.localRotation = Quaternion.LookRotation(new Vector3(offset.x, offset.y, distance));
        rt.localScale = Vector3.one * 0.001f;
        Canvas canvas = rt.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        return rt;
    }

    private static void AddPanel(RectTransform rt, Material material, Sprite sprite, Color color)
    {
        Image image = AddImage(rt, material, color);
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
    }

    // TMP's SDF shaders can't use AlwaysOnTopUI, so text gets TMP's own overlay (ZTest Always) variant.
    private static Material GetHudTextMaterial(TMP_FontAsset font)
    {
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(HudTextMaterialPath);
        if (existing != null) return existing;
        Shader shader = Shader.Find("TextMeshPro/Mobile/Distance Field Overlay");
        if (shader == null) throw new Exception("Missing TMP overlay shader");
        Material material = new Material(font.material) { name = "HudTextOverlay" };
        material.shader = shader;
        AssetDatabase.CreateAsset(material, HudTextMaterialPath);
        return material;
    }

    private static RectTransform NewUi(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = UiLayer;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static RectTransform Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    private static RectTransform TopBand(RectTransform rt, float top, float height)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, top);
        rt.sizeDelta = new Vector2(-8f, height);
        return rt;
    }

    private static RectTransform BottomAnchored(RectTransform rt, Vector2 size)
    {
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.sizeDelta = size;
        return rt;
    }

    private static Image AddImage(RectTransform rt, Material material, Color color)
    {
        Image image = rt.gameObject.AddComponent<Image>();
        image.material = material;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TextMeshProUGUI AddText(RectTransform rt, TMP_FontAsset font, Material material, float size, Color color)
    {
        TextMeshProUGUI text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSharedMaterial = material;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.raycastTarget = false;
        return text;
    }

    private static GameObject InstantiatePrefab(string path, Transform parent)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new Exception("Missing prefab " + path);
        return (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
    }
}
#endif
