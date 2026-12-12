#if UNITY_EDITOR
using System;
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

// Builds the exercise wrist menu and wires it into the home gym prefabs. Safe to run again: it rebuilds the wrist
// prefab and leaves the parts already added to the other prefabs alone.
//  - ExerciseWristMenu.prefab: the panel over the left palm (ExerciseWristMenu), its pads instances of MenuButton.prefab.
//  - HomeGymPlayerObjects.prefab: gets an ExerciseWristMenu instance (ExcerciseUI and the wrist menu find each other
//    through the player objects).
//  - ExerciseMenu.prefab: gets the "Exercise Wrist Menu" toggle on the settings page (fourth settingPads entry, in
//    the free right-hand slot of the second row) and the wrist menu hint under FINISH on the details page.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod WristMenuBuilder.BuildFromCommandLine -logFile /tmp/wrist-menu-build.log
public static class WristMenuBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string WristPrefabPath = Root + "/ExerciseWristMenu.prefab";
    private const string PlayerObjectsPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string MenuPrefabPath = Root + "/ExerciseMenu.prefab";
    private const string ButtonPrefabPath = Root + "/MenuButton.prefab";
    private const string ScriptPath = Root + "/Scripts/ExerciseWristMenu.cs";
    private const string ClickSoundPath = "Assets/Sounds/決定ボタンを押す6.mp3";

    // Canvas units are WristScale metres. The panel is PanelWidth x PanelHeight units, pivot at its centre.
    private const float WristScale = 0.0015f;
    private const float PanelWidth = 76f;
    private const float PanelHeight = 118f;
    private const float DialY = 72f;
    private const float DialSize = 44f;
    private const float DialHole = 31f;
    private const int DialSegments = 12;
    private const float PadTravel = 0.006f;
    // The VRChat pointer only reaches canvases on the UI layer while its own menu is open.
    private const int PointerLayer = 0;

    // English placeholder; ExcerciseUI replaces it with the wristmenu.hint text.
    private const string HintText = "TURN YOUR LEFT PALM UP FOR THE WRIST MENU";

    [MenuItem("Tools/Home Gym/Build Exercise Wrist Menu")]
    public static void BuildMenu()
    {
        EnsureProgramAsset();
        UdonSharpCompilerV1.CompileSync();
        BuildAll();
        AssetDatabase.SaveAssets();
        Debug.Log("[WristMenuBuilder] Build finished.");
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            BuildMenu();
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[WristMenuBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void BuildAll()
    {
        HoloKit kit = LoadKit();
        GameObject wristPrefab = BuildWristPrefab(kit);
        AddToPlayerObjects(wristPrefab);
        PatchExerciseMenu(kit);
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(ExerciseWristMenu)) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath);
        if (script == null) throw new Exception("Missing script " + ScriptPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, System.IO.Path.ChangeExtension(ScriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    // ── Wrist panel ──────────────────────────────────────────────────
    // ExerciseWristMenu (root) > Panel (placed over the palm, faces the head) > Body (pops open) > Canvas.
    // Top to bottom: exercise name, live count, divider, the break dial with the time in its middle, START BREAK,
    // the set counter with - / +, FINISH.
    private static GameObject BuildWristPrefab(HoloKit kit)
    {
        GameObject button = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        if (button == null) throw new Exception("Missing prefab " + ButtonPrefabPath);

        GameObject root = new GameObject("ExerciseWristMenu");
        try
        {
            AudioSource click = AddAudio(root.transform, "ClickSound", ClickSoundPath, 0.5f);

            Transform panel = NewChild("Panel", root.transform);
            Transform body = NewChild("Body", panel);
            RectTransform canvas = NewWorldCanvas("Canvas", body, new Vector2(PanelWidth, PanelHeight), new Vector2(0.5f, 0.5f), WristScale);
            AddPointerTarget(canvas, new Vector3(0f, 0f, 0f), new Vector2(PanelWidth, PanelHeight));
            AddPanelChrome(kit, canvas);

            // Children are laid out from the bottom centre of the panel (Place), the canvas pivot is its centre.
            TextMeshProUGUI exercise = AddLabel(kit, Place(NewUi("Exercise", canvas), 0f, 110f, PanelWidth - 12f, 8f), 6f, AccentTextColor, TextAlignmentOptions.Center);
            exercise.fontStyle = FontStyles.Bold;
            exercise.characterSpacing = 6f;
            TextMeshProUGUI count = AddLabel(kit, Place(NewUi("Count", canvas), 0f, 102f, PanelWidth - 12f, 7f), 5f, TextColor, TextAlignmentOptions.Center);
            count.characterSpacing = 6f;
            AddDivider(kit, canvas, 96f, PanelWidth - 14f);

            // ── Dial: a radial fill band (track, fill, hole on top), twelve ticks, a knob at the end of the fill
            RectTransform dial = Place(NewUi("Dial", canvas), 0f, DialY, DialSize, DialSize);
            AddImage(Stretch(NewUi("Track", dial)), kit.Glow, WithAlpha(Cyan, 0.12f)).sprite = kit.Disc;
            Image fill = AddImage(Stretch(NewUi("Fill", dial)), kit.Glow, WithAlpha(Cyan, 0.75f));
            fill.sprite = kit.Disc;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Radial360;
            fill.fillOrigin = (int)Image.Origin360.Top;
            fill.fillClockwise = true;
            fill.fillAmount = 1f / 3f;
            RectTransform hole = NewUi("Hole", dial);
            hole.sizeDelta = new Vector2(DialHole, DialHole);
            AddImage(hole, kit.Panel, WithAlpha(PanelColor, 0.95f)).sprite = kit.Disc;
            for (int i = 0; i < DialSegments; i++)
            {
                RectTransform tickPivot = NewUi("Tick" + i, dial);
                tickPivot.localRotation = Quaternion.Euler(0f, 0f, -360f * i / DialSegments);
                RectTransform tick = NewUi("Mark", tickPivot);
                tick.anchoredPosition = new Vector2(0f, DialSize * 0.5f + 2.5f);
                tick.sizeDelta = new Vector2(0.8f, i % 3 == 0 ? 3.5f : 2f);
                AddImage(tick, kit.Glow, WithAlpha(Cyan, i % 3 == 0 ? 0.8f : 0.45f));
            }
            RectTransform knobPivot = NewUi("KnobPivot", dial);
            knobPivot.localRotation = Quaternion.Euler(0f, 0f, -120f);
            RectTransform knob = NewUi("Knob", knobPivot);
            knob.anchoredPosition = new Vector2(0f, (DialSize + DialHole) * 0.25f);
            knob.sizeDelta = new Vector2(7f, 7f);
            AddImage(knob, kit.Glow, TextColor).sprite = kit.Disc;

            TextMeshProUGUI time = AddLabel(kit, Place(NewUi("Time", canvas), 0f, DialY + 2f, 24f, 10f), 9f, TextColor, TextAlignmentOptions.Center);
            time.fontStyle = FontStyles.Bold;
            time.text = "1:00";
            TextMeshProUGUI timeCaption = AddLabel(kit, Place(NewUi("TimeCaption", canvas), 0f, DialY - 7f, 22f, 4f), 3.5f, DimTextColor, TextAlignmentOptions.Center);
            timeCaption.characterSpacing = 10f;
            timeCaption.text = "BREAK";

            // Pointer targets around the band: segment i sets the break to (i + 1) twelfths of the dial.
            MenuPad[] segments = new MenuPad[DialSegments];
            float segmentRadius = (DialSize + DialHole) * 0.25f;
            for (int i = 0; i < DialSegments; i++)
            {
                float angle = 2f * Mathf.PI * (i + 1) / DialSegments;
                segments[i] = NewSegment(dial, "Segment" + i, new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * segmentRadius, i);
            }

            MenuPad breakPad = NewPad(button, canvas, "Break", 0f, 39f, PanelWidth - 10f, 12f, GoColor, "START BREAK", 6f, "_OnBreak", 0);
            MenuPad setMinus = NewPad(button, canvas, "SetMinus", -26f, 22f, 14f, 11f, Cyan, "-", 9f, "_OnSetMinus", 0);
            MenuPad setPlus = NewPad(button, canvas, "SetPlus", 26f, 22f, 14f, 11f, Cyan, "+", 9f, "_OnSetPlus", 0);
            TextMeshProUGUI sets = AddLabel(kit, Place(NewUi("Sets", canvas), 0f, 22f, 34f, 9f), 6.5f, TextColor, TextAlignmentOptions.Center);
            sets.fontStyle = FontStyles.Bold;
            sets.characterSpacing = 4f;
            sets.text = "SET 1";
            MenuPad finish = NewPad(button, canvas, "Finish", 0f, 7f, 40f, 8f, StopColor, "FINISH", 5.5f, "_OnFinish", 0);

            SetLayerRecursive(panel, PointerLayer);

            ExerciseWristMenu menu = UdonSharpUndo.AddComponent<ExerciseWristMenu>(root);
            SerializedObject so = new SerializedObject(menu);
            so.FindProperty("panel").objectReferenceValue = panel;
            so.FindProperty("panelBody").objectReferenceValue = body;
            so.FindProperty("localUnitsPerMeter").floatValue = 1f / WristScale;
            so.FindProperty("breakPad").objectReferenceValue = breakPad;
            so.FindProperty("setMinusPad").objectReferenceValue = setMinus;
            so.FindProperty("setPlusPad").objectReferenceValue = setPlus;
            so.FindProperty("finishPad").objectReferenceValue = finish;
            SetArray(so.FindProperty("dialSegments"), segments);
            so.FindProperty("exerciseLabel").objectReferenceValue = exercise;
            so.FindProperty("countLabel").objectReferenceValue = count;
            so.FindProperty("timeLabel").objectReferenceValue = time;
            so.FindProperty("timeCaption").objectReferenceValue = timeCaption;
            so.FindProperty("setLabel").objectReferenceValue = sets;
            so.FindProperty("dial").objectReferenceValue = dial;
            so.FindProperty("dialFill").objectReferenceValue = fill;
            so.FindProperty("knobPivot").objectReferenceValue = knobPivot;
            so.FindProperty("dialInnerRadius").floatValue = DialHole * 0.5f - 6f;
            so.FindProperty("dialOuterRadius").floatValue = DialSize * 0.5f + 7f;
            so.FindProperty("dialIdleColor").colorValue = WithAlpha(Cyan, 0.75f);
            so.FindProperty("dialRunningColor").colorValue = WithAlpha(GoColor, 0.85f);
            so.FindProperty("clickSound").objectReferenceValue = UdonSharpUndo.AddComponent<SfxSource>(click.gameObject);
            so.FindProperty("breakStartClip").objectReferenceValue = LoadClip("Assets/Sounds/データ表示1.mp3");
            so.FindProperty("countdownClip").objectReferenceValue = LoadClip("Assets/Sounds/ビープ音3.mp3");
            so.FindProperty("breakEndClip").objectReferenceValue = LoadClip("Assets/Sounds/試合開始のゴング.mp3");
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(menu);

            foreach (MenuPad pad in panel.GetComponentsInChildren<MenuPad>(true))
            {
                pad.menu = null;
                pad.wristMenu = menu;
                UdonSharpEditorUtility.CopyProxyToUdon(pad);
                if (PrefabUtility.IsPartOfPrefabInstance(pad)) RecordPadOverrides(pad);
            }

            // TextMeshPro only initialises on active objects, so the panel is hidden after its text exists.
            panel.gameObject.SetActive(false);
            return PrefabUtility.SaveAsPrefabAsset(root, WristPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    internal static AudioClip LoadClip(string path)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) Debug.LogWarning("[WristMenuBuilder] Missing " + path);
        return clip;
    }

    // An instance of the menu's button prefab, rescaled from the big menu's canvas units to the wrist canvas (or a
    // canvas of the given scale, metres per unit).
    internal static MenuPad NewPad(GameObject buttonPrefab, RectTransform parent, string name, float x, float y, float width, float height,
        Color accent, string text, float fontSize, string eventName, int argument, float scale = WristScale)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, parent);
        go.name = name;
        Place((RectTransform)go.transform, x, y, width, height);

        MenuPad pad = go.GetComponent<MenuPad>();
        // The face floats a fixed number of canvas units in front of the panel, so its rest height follows the scale.
        Transform face = pad.mover.Find("Face");
        float faceUnits = face != null ? -face.localPosition.z : 5f;
        pad.eventName = eventName;
        pad.argument = argument;
        pad.localUnitsPerMeter = 1f / scale;
        pad.size = new Vector2(width, height) * scale;
        pad.restHeight = faceUnits * scale;
        pad.travel = PadTravel;
        StylePad(pad, accent, text, fontSize);
        RecordPadOverrides(pad);
        return pad;
    }

    // An invisible pointer target on the dial: a raycast image, a UI Button and a bare MenuPad carrying the segment.
    internal static MenuPad NewSegment(RectTransform dial, string name, Vector2 position, int index, float size = 9f, float scale = WristScale)
    {
        RectTransform rt = NewUi(name, dial);
        rt.anchoredPosition = position;
        rt.sizeDelta = new Vector2(size, size);
        Image target = rt.gameObject.AddComponent<Image>();
        target.color = new Color(1f, 1f, 1f, 0f);
        target.raycastTarget = true;

        MenuPad pad = UdonSharpUndo.AddComponent<MenuPad>(rt.gameObject);
        pad.eventName = "_OnDialSegment";
        pad.argument = index;
        pad.localUnitsPerMeter = 1f / scale;
        pad.size = rt.sizeDelta * scale;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
        AddPointerClick(rt.gameObject, target, pad);
        return pad;
    }

    private static void AddPointerClick(GameObject go, Graphic target, MenuPad pad)
    {
        Button uiButton = go.AddComponent<Button>();
        uiButton.transition = Selectable.Transition.None;
        uiButton.navigation = new Navigation { mode = Navigation.Mode.None };
        uiButton.targetGraphic = target;
        UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(pad);
        UnityEventTools.AddStringPersistentListener(uiButton.onClick, new UnityAction<string>(udon.SendCustomEvent), nameof(MenuPad.PointerClick));
    }

    // ── Player objects ───────────────────────────────────────────────

    private static void AddToPlayerObjects(GameObject wristPrefab)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(PlayerObjectsPath);
        try
        {
            if (contents.GetComponentInChildren<ExerciseWristMenu>(true) != null) return;
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(wristPrefab, contents.transform);
            instance.name = "ExerciseWristMenu";
            PrefabUtility.SaveAsPrefabAsset(contents, PlayerObjectsPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ── Exercise menu: settings toggle and the hint ─────────────────

    private static void PatchExerciseMenu(HoloKit kit)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(MenuPrefabPath);
        try
        {
            ExcerciseUI ui = contents.GetComponent<ExcerciseUI>();
            if (ui == null) throw new Exception(MenuPrefabPath + " has no ExcerciseUI on its root");
            SerializedObject so = new SerializedObject(ui);
            bool changed = AddWristSetting(so, ui);
            changed |= AddWristHint(kit, so);
            if (!changed) return;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ui);
            PrefabUtility.SaveAsPrefabAsset(contents, MenuPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // The fourth toggle goes in the free right-hand slot of the second settings row: the column of setting 1 (right,
    // first row) at the height of setting 2 (left, second row). Its label is a copy of setting 1's label.
    private static bool AddWristSetting(SerializedObject so, ExcerciseUI ui)
    {
        SerializedProperty pads = so.FindProperty("settingPads");
        if (pads.arraySize > 3) return false;
        if (pads.arraySize < 3) throw new Exception("Expected three setting pads on " + MenuPrefabPath);
        MenuPad right = (MenuPad)pads.GetArrayElementAtIndex(1).objectReferenceValue;
        MenuPad below = (MenuPad)pads.GetArrayElementAtIndex(2).objectReferenceValue;
        RectTransform rightRt = (RectTransform)right.transform;
        RectTransform belowRt = (RectTransform)below.transform;
        Transform page = right.transform.parent;

        Transform rightLabel = page.Find("Label1");
        Transform belowLabel = page.Find("Label2");
        if (rightLabel != null && belowLabel != null)
        {
            GameObject label = UnityEngine.Object.Instantiate(rightLabel.gameObject, page);
            label.name = "Label3";
            RectTransform labelRt = (RectTransform)label.transform;
            labelRt.anchoredPosition = new Vector2(((RectTransform)rightLabel).anchoredPosition.x, ((RectTransform)belowLabel).anchoredPosition.y);
            // English placeholder; ExcerciseUI replaces it with the settings.wristmenu text.
            TextMeshProUGUI caption = label.GetComponent<TextMeshProUGUI>();
            caption.text = "EXERCISE WRIST MENU";
            so.FindProperty("wristMenuCaptionLabel").objectReferenceValue = caption;
        }
        else
        {
            Debug.LogWarning("[WristMenuBuilder] Settings labels Label1/Label2 not found; add the EXERCISE WRIST MENU label by hand.");
        }

        GameObject buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, page);
        go.name = "Setting3";
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rightRt.anchorMin;
        rt.anchorMax = rightRt.anchorMax;
        rt.pivot = rightRt.pivot;
        rt.sizeDelta = rightRt.sizeDelta;
        rt.anchoredPosition = new Vector2(rightRt.anchoredPosition.x, belowRt.anchoredPosition.y);
        rt.SetSiblingIndex(right.transform.GetSiblingIndex() + 1);

        MenuPad pad = go.GetComponent<MenuPad>();
        pad.eventName = right.eventName;
        pad.argument = 3;
        pad.menu = ui;
        pad.wristMenu = null;
        pad.localUnitsPerMeter = right.localUnitsPerMeter;
        pad.size = right.size;
        pad.restHeight = right.restHeight;
        pad.travel = right.travel;
        pad.baseColor = right.baseColor;
        pad.frameColor = right.frameColor;
        pad.glowColor = right.glowColor;
        pad.fill.color = right.fill.color;
        pad.frame.color = right.frame.color;
        TickOf(pad).color = TickOf(right).color;
        pad.label.text = "ON";
        pad.label.fontSize = right.label.fontSize;
        pad.label.fontSizeMax = right.label.fontSizeMax;
        pad.label.fontSizeMin = right.label.fontSizeMin;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
        SetLayerRecursive(go.transform, right.gameObject.layer);
        RecordPadOverrides(pad);

        pads.arraySize = 4;
        pads.GetArrayElementAtIndex(3).objectReferenceValue = pad;
        return true;
    }

    // A dim line under FINISH on the details page; ExcerciseUI shows it while an exercise runs.
    private static bool AddWristHint(HoloKit kit, SerializedObject so)
    {
        SerializedProperty hintProp = so.FindProperty("wristHintLabel");
        if (hintProp.objectReferenceValue != null) return false;
        MenuPad finish = (MenuPad)so.FindProperty("finishPad").objectReferenceValue;
        GameObject detailPage = (GameObject)so.FindProperty("detailPage").objectReferenceValue;
        if (finish == null || detailPage == null) throw new Exception("ExerciseMenu has no finish pad or detail page");

        RectTransform finishRt = (RectTransform)finish.transform;
        RectTransform rt = NewUi("WristHint", detailPage.transform);
        rt.anchorMin = finishRt.anchorMin;
        rt.anchorMax = finishRt.anchorMax;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(finishRt.sizeDelta.x + 30f, 8f);
        rt.anchoredPosition = finishRt.anchoredPosition + new Vector2(0f, -finishRt.sizeDelta.y * 0.5f - 6f);
        TextMeshProUGUI hint = AddLabel(kit, rt, 6f, AccentTextColor, TextAlignmentOptions.Center);
        hint.characterSpacing = 6f;
        hint.text = HintText;
        SetLayerRecursive(rt, finish.gameObject.layer);
        rt.gameObject.SetActive(false);
        hintProp.objectReferenceValue = hint;
        return true;
    }

    // ── Helpers (as the menu's pads are built) ──────────────────────

    internal static void StylePad(MenuPad pad, Color accent, string text, float fontSize)
    {
        pad.baseColor = new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.35f);
        pad.frameColor = WithAlpha(accent, 0.5f);
        pad.glowColor = WithAlpha(accent, 0.6f);
        pad.fill.color = pad.baseColor;
        pad.frame.color = pad.frameColor;
        TickOf(pad).color = WithAlpha(accent, 0.9f);

        pad.label.text = text;
        pad.label.fontSize = fontSize;
        pad.label.fontSizeMax = fontSize;
        pad.label.fontSizeMin = fontSize * 0.5f;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
    }

    internal static Image TickOf(MenuPad pad)
    {
        return pad.mover.Find("Face/Tick").GetComponent<Image>();
    }

    // Fields set directly on a prefab instance are only saved once they are recorded as overrides.
    internal static void RecordPadOverrides(MenuPad pad)
    {
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.transform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad);
        PrefabUtility.RecordPrefabInstancePropertyModifications(UdonSharpEditorUtility.GetBackingUdonBehaviour(pad));
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.fill);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.frame);
        PrefabUtility.RecordPrefabInstancePropertyModifications(TickOf(pad));
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.label);
    }

    // Makes a world canvas clickable by the VRChat pointer. The collider is a trigger so the player can't bump into it.
    internal static void AddPointerTarget(RectTransform canvas, Vector3 center, Vector2 size)
    {
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        BoxCollider collider = canvas.gameObject.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.center = center;
        collider.size = new Vector3(size.x, size.y, 1f);
        canvas.gameObject.AddComponent<VRCUiShape>();
    }

    internal static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }

    private static Transform NewChild(string name, Transform parent)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static AudioSource AddAudio(Transform parent, string name, string clipPath, float volume)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = LoadClip(clipPath);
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
}
#endif
