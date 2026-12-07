#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using static HoloUi;

// Builds the home gym prefabs:
//  - HomeGymPlayerObjects.prefab: VRCPlayerObject holding the tracker, scores, exercise HUD and the
//    exercise menu. ExcerciseUI/WorkoutArea locate these via Networking.GetPlayerObjects.
//  - WorkoutArea.prefab: trigger volume marking a workout spot (the menu itself opens anywhere).
//  - ExerciseHud.prefab: head-locked, always-on-top gauge showing head height against the thresholds.
//  - ExerciseMenu.prefab: the holographic menu opened in front of the player, pressed by either fingertip or the UI pointer.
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
    private const string RepSoundPath = Root + "/Sounds/pickupCoin.wav";
    private const string ClickSoundPath = Root + "/Sounds/Press.mp3";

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

    // ── Holographic menu ────────────────────────────────────────────
    // Panel space is a world-space canvas laid out in hand-menu units (MenuScale metres each): origin at the bottom
    // edge (the emitter), +y up, the buttons face the player along -z. The Deck pivot sits at the panel centre.
    private const float PanelWidth = 240f;
    private const float PanelHeight = 220f;
    private const float TuneWidth = 150f;
    private const float MenuScale = 2f * Mm;
    private const float PadRestHeight = 0.01f;
    private const float PadTravel = 0.008f;
    // The VRChat pointer only reaches canvases on the UI layer while its own menu is open.
    private const int PointerLayer = 0;

    private static void BuildMenuPrefab()
    {
        HoloKit kit = LoadKit();

        GameObject root = new GameObject("ExerciseMenu");
        try
        {
            AudioSource repSound = AddAudio(root.transform, "RepSound", RepSoundPath, 0.6f);
            AudioSource clickSound = AddAudio(root.transform, "ClickSound", ClickSoundPath, 0.5f);

            Transform deck = NewChild("Deck", root.transform, Vector3.zero);
            Transform body = NewChild("Body", deck, new Vector3(0f, -PanelHeight * MenuScale * 0.5f, 0f));
            RectTransform panel = NewWorldCanvas("Panel", body, new Vector2(PanelWidth, PanelHeight), new Vector2(0.5f, 0f), MenuScale);
            AddPointerTarget(panel, new Vector3(0f, PanelHeight * 0.5f, 0f), new Vector2(PanelWidth, PanelHeight));
            AddPanelChrome(kit, panel);

            Place(AddImage(NewUi("Emitter", panel), kit.Glow, Cyan).rectTransform, 0f, -3f, 64f, 1.6f);
            Place(AddImage(NewUi("EmitterHalo", panel), kit.Glow, WithAlpha(Cyan, 0.25f)).rectTransform, 0f, -3f, 110f, 0.8f);

            const float tabY = 196f;
            MenuPad trainTab = NewPad(kit, panel, "TrainTab", -57.5f, tabY, 105f, 28f, Cyan, "TRAIN", 12f, "_OnTrainTab", 0);
            MenuPad settingsTab = NewPad(kit, panel, "SettingsTab", 57.5f, tabY, 105f, 28f, Cyan, "SETTINGS", 12f, "_OnSettingsTab", 0);

            TextMeshProUGUI header = AddLabel(kit, Place(NewUi("Header", panel), 0f, 166f, 200f, 18f), 15f, AccentTextColor, TextAlignmentOptions.Center);
            header.fontStyle = FontStyles.Bold;
            header.characterSpacing = 12f;
            AddDivider(kit, panel, 152f, PanelWidth - 24f);

            TextMeshProUGUI footer = AddLabel(kit, Place(NewUi("Footer", panel), -50f, 11f, 120f, 7f), 6f, DimTextColor, TextAlignmentOptions.Left);
            footer.characterSpacing = 8f;
            footer.text = "HOMEGYM // HOLO LINK";
            for (int i = 0; i < 5; i++)
            {
                Place(AddImage(NewUi("Pip" + i, panel), kit.Glow, WithAlpha(Cyan, 0.9f - i * 0.17f)).rectTransform, 70f + i * 7f, 11f, 4f, 4f);
            }

            RectTransform listPage = Stretch(NewUi("ListPage", panel));
            MenuPad[] listPads = new MenuPad[6];
            for (int i = 0; i < listPads.Length; i++)
            {
                float x = i % 2 == 0 ? -57.5f : 57.5f;
                float y = 125f - (i / 2) * 40f;
                listPads[i] = NewPad(kit, listPage, "Slot" + i, x, y, 105f, 32f, Cyan, "", 12f, "_OnListPad", i);
            }

            RectTransform sessionPage = Stretch(NewUi("SessionPage", panel));
            Image ring = AddImage(Place(NewUi("Ring", sessionPage), -50f, 103f, 78f, 78f), kit.Glow, WithAlpha(Cyan, 0.55f));
            ring.sprite = kit.Ring;
            TextMeshProUGUI count = AddLabel(kit, Place(NewUi("Count", sessionPage), -50f, 108f, 64f, 40f), 40f, TextColor, TextAlignmentOptions.Center);
            count.fontStyle = FontStyles.Bold;
            TextMeshProUGUI unit = AddLabel(kit, Place(NewUi("Unit", sessionPage), -50f, 84f, 50f, 9f), 7f, DimTextColor, TextAlignmentOptions.Center);
            unit.characterSpacing = 10f;
            TextMeshProUGUI best = AddLabel(kit, Place(NewUi("Best", sessionPage), 58f, 124f, 104f, 14f), 11f, AccentTextColor, TextAlignmentOptions.Left);
            best.fontStyle = FontStyles.Bold;
            best.characterSpacing = 6f;
            Place(AddImage(NewUi("BestRule", sessionPage), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform, 58f, 114f, 104f, 0.6f);
            TextMeshProUGUI status = AddLabel(kit, Place(NewUi("Status", sessionPage), 58f, 96f, 104f, 28f), 8f, TextColor, TextAlignmentOptions.TopLeft);
            status.enableWordWrapping = true;
            MenuPad start = NewPad(kit, sessionPage, "Start", -57.5f, 40f, 105f, 34f, GoColor, "START", 14f, "_OnStart", 0);
            MenuPad back = NewPad(kit, sessionPage, "Back", 57.5f, 40f, 105f, 34f, Cyan, "< BACK", 12f, "_OnBack", 0);
            MenuPad finish = NewPad(kit, sessionPage, "Finish", 0f, 40f, 150f, 34f, StopColor, "FINISH", 14f, "_OnFinish", 0);

            RectTransform settingsPage = Stretch(NewUi("SettingsPage", panel));
            string[] settingNames = { "Exercise HUD", "Rep sound", "Haptics", "Auto hide" };
            MenuPad[] settingPads = new MenuPad[settingNames.Length];
            for (int i = 0; i < settingNames.Length; i++)
            {
                float y = 135f - i * 26f;
                AddLabel(kit, Place(NewUi("Label" + i, settingsPage), -45f, y, 130f, 14f), 10f, TextColor, TextAlignmentOptions.Left).text = settingNames[i].ToUpper();
                if (i > 0) Place(AddImage(NewUi("Rule" + i, settingsPage), kit.Glow, WithAlpha(Cyan, 0.12f)).rectTransform, 0f, y + 13f, PanelWidth - 30f, 0.5f);
                settingPads[i] = NewPad(kit, settingsPage, "Setting" + i, 70f, y, 70f, 22f, Cyan, "", 10f, "_OnSettingPad", i);
            }

            float tuneX = PanelWidth * 0.5f + 14f + TuneWidth * 0.5f;
            RectTransform tuneDeck = Place(NewUi("TuneDeck", panel), tuneX, PanelHeight * 0.5f, TuneWidth, PanelHeight);
            tuneDeck.gameObject.AddComponent<Canvas>();
            AddPointerTarget(tuneDeck, Vector3.zero, new Vector2(TuneWidth, PanelHeight));
            AddPanelChrome(kit, tuneDeck);
            TextMeshProUGUI tuneTitle = AddLabel(kit, Place(NewUi("Title", tuneDeck), 0f, PanelHeight - 20f, TuneWidth - 20f, 12f), 9f, AccentTextColor, TextAlignmentOptions.Center);
            tuneTitle.fontStyle = FontStyles.Bold;
            tuneTitle.characterSpacing = 10f;
            tuneTitle.text = "TUNE // SUPPORTER";
            AddDivider(kit, tuneDeck, PanelHeight - 32f, TuneWidth - 20f);
            MenuPad[] tunePads = new MenuPad[12];
            TextMeshProUGUI[] tuneLabels = new TextMeshProUGUI[6];
            for (int i = 0; i < tuneLabels.Length; i++)
            {
                float y = PanelHeight - 52f - i * 28f;
                tuneLabels[i] = AddLabel(kit, Place(NewUi("Value" + i, tuneDeck), -25f, y, 90f, 14f), 9f, TextColor, TextAlignmentOptions.Left);
                tunePads[i * 2] = NewPad(kit, tuneDeck, "Minus" + i, 35f, y, 24f, 22f, Cyan, "-", 16f, "_OnTunePad", i * 2);
                tunePads[i * 2 + 1] = NewPad(kit, tuneDeck, "Plus" + i, 63f, y, 24f, 22f, Cyan, "+", 16f, "_OnTunePad", i * 2 + 1);
            }

            // TextMeshPro only initialises on active objects, so pages are hidden after their text exists.
            sessionPage.gameObject.SetActive(false);
            settingsPage.gameObject.SetActive(false);
            tuneDeck.gameObject.SetActive(false);
            deck.gameObject.SetActive(false);
            SetLayerRecursive(deck, PointerLayer);

            ExcerciseUI ui = UdonSharpUndo.AddComponent<ExcerciseUI>(root);
            SerializedObject so = new SerializedObject(ui);
            so.FindProperty("deck").objectReferenceValue = deck;
            so.FindProperty("deckBody").objectReferenceValue = body;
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

            foreach (MenuPad pad in deck.GetComponentsInChildren<MenuPad>(true))
            {
                pad.menu = ui;
                UdonSharpEditorUtility.CopyProxyToUdon(pad);
            }

            PrefabUtility.SaveAsPrefabAsset(root, MenuPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // Root (pressed by fingertip tests, clicked by the pointer) > Mover (sinks with the finger) > Face (floats PadRestHeight in front of the panel).
    private static MenuPad NewPad(HoloKit kit, RectTransform parent, string name, float x, float y, float width, float height,
        Color accent, string text, float fontSize, string eventName, int argument)
    {
        RectTransform root = Place(NewUi(name, parent), x, y, width, height);
        RectTransform mover = Stretch(NewUi("Mover", root));
        RectTransform face = Stretch(NewUi("Face", mover));
        face.anchoredPosition3D = new Vector3(0f, 0f, -PadRestHeight / MenuScale);

        Color baseColor = new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.35f);
        Color frameColor = WithAlpha(accent, 0.5f);
        Image fill = AddSliced(Stretch(NewUi("Fill", face)), kit.Panel, kit.Fill, baseColor, PadSliceScale);
        Image frame = AddSliced(Stretch(NewUi("Frame", face)), kit.Glow, kit.Frame, frameColor, PadSliceScale);

        RectTransform tick = NewUi("Tick", face);
        tick.anchorMin = new Vector2(0f, 0.25f);
        tick.anchorMax = new Vector2(0f, 0.75f);
        tick.pivot = new Vector2(0f, 0.5f);
        tick.anchoredPosition = new Vector2(3f, 0f);
        tick.sizeDelta = new Vector2(1.5f, 0f);
        AddImage(tick, kit.Glow, WithAlpha(accent, 0.9f));

        TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", face), 6f, 2f, 4f, 2f), fontSize, TextColor, TextAlignmentOptions.Center);
        label.text = text;
        label.fontStyle = FontStyles.Bold;
        label.characterSpacing = 4f;

        MenuPad pad = UdonSharpUndo.AddComponent<MenuPad>(root.gameObject);
        pad.eventName = eventName;
        pad.argument = argument;
        pad.mover = mover;
        pad.fill = fill;
        pad.frame = frame;
        pad.label = label;
        pad.localUnitsPerMeter = 1f / MenuScale;
        pad.size = new Vector2(width, height) * MenuScale;
        pad.restHeight = PadRestHeight;
        pad.travel = PadTravel;
        pad.baseColor = baseColor;
        pad.frameColor = frameColor;
        pad.glowColor = WithAlpha(accent, 0.6f);
        UdonSharpEditorUtility.CopyProxyToUdon(pad);

        // Pointer clicks: the fill is the raycast target; MenuPad draws its own pressed look.
        fill.raycastTarget = true;
        Button button = root.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.targetGraphic = fill;
        UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(pad);
        UnityEventTools.AddStringPersistentListener(button.onClick, new UnityAction<string>(udon.SendCustomEvent), nameof(MenuPad.PointerClick));
        return pad;
    }

    // Makes a world canvas clickable by the VRChat pointer. The collider is a trigger so the player can't bump into it.
    private static void AddPointerTarget(RectTransform canvas, Vector3 center, Vector2 size)
    {
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        BoxCollider collider = canvas.gameObject.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.center = center;
        collider.size = new Vector3(size.x, size.y, 1f);
        canvas.gameObject.AddComponent<VRCUiShape>();
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }

    private static Transform NewChild(string name, Transform parent, Vector3 localPosition)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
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

        fill = AddImage(Stretch(NewUi("Fill", canvas)), overlay, Cyan);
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
