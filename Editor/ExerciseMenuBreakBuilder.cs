#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static HoloUi;

// Puts the wrist menu's break timer and set counter on the exercise menu's Train details, in the right-hand column
// the threshold tuning used to take, and moves the tuning to a canvas of its own to the right of the main panel.
// Safe to run again: each step is skipped once it is done.
//  - TuneDeck moves under a new TunePanel canvas (its own chrome and pointer target) beside the Panel, turned a little
//    towards the player; ExcerciseUI.tuneDeck then points at TunePanel, which it shows to supporters only.
//  - DetailPage gets BreakColumn: the dial (finger drag or pointer segments), the time in its middle, START BREAK and
//    the set counter with - / +. ExcerciseUI drives it through the player's ExerciseWristMenu. The dial is a
//    HoloDial instance; a column built before that has its hand-built dial swapped for one.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod ExerciseMenuBreakBuilder.BuildFromCommandLine -logFile /tmp/exercise-menu-break.log
public static class ExerciseMenuBreakBuilder
{
    private const string MenuPrefabPath = "Assets/HomeGym/ExerciseMenu.prefab";
    private const string ButtonPrefabPath = "Assets/HomeGym/MenuButton.prefab";

    // The column the tuning took on the panel (panel units, from the panel's bottom centre).
    private const float ColumnX = 123f;
    private const float ColumnY = 114f;
    private const float ColumnWidth = 130f;
    private const float ColumnHeight = 192f;

    // Inside the column (from its bottom centre).
    private const float DialY = 128f;
    private const float DialSize = 84f;
    private const float DialHole = DialSize * DialHoleRatio;
    private const int DialSegments = DialTickCount;
    private const float BreakPadY = 62f;
    private const float SetRowY = 24f;

    // The tuning canvas: as tall as the panel, this wide, this far right of it, turned this far towards the player.
    private const float TuneWidth = 150f;
    private const float TuneGap = 12f;
    private const float TuneYaw = 20f;

    [MenuItem("Tools/Home Gym/Build Exercise Menu Break Column")]
    public static void BuildMenu()
    {
        UdonSharpCompilerV1.CompileSync();
        Patch(LoadKit());
        AssetDatabase.SaveAssets();
        Debug.Log("[ExerciseMenuBreakBuilder] Build finished.");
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
            Debug.LogError($"[ExerciseMenuBreakBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void Patch(HoloKit kit)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(MenuPrefabPath);
        try
        {
            ExcerciseUI ui = contents.GetComponent<ExcerciseUI>();
            if (ui == null) throw new Exception(MenuPrefabPath + " has no ExcerciseUI on its root");
            SerializedObject so = new SerializedObject(ui);
            // The column copies the tuning's rail, so it is built while the tuning is still in place.
            bool changed = AddBreakColumn(kit, so, ui);
            changed |= AddRecalibratePad(so, ui);
            changed |= ReplaceHandBuiltDial(kit, so);
            changed |= MoveTuneDeck(kit, so);
            if (!changed)
            {
                Debug.Log("[ExerciseMenuBreakBuilder] Nothing to do.");
                return;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ui);
            PrefabUtility.SaveAsPrefabAsset(contents, MenuPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ── Break column ─────────────────────────────────────────────────

    private static bool AddBreakColumn(HoloKit kit, SerializedObject so, ExcerciseUI ui)
    {
        SerializedProperty columnProp = so.FindProperty("breakColumn");
        if (columnProp.objectReferenceValue != null) return false;
        GameObject detailPage = (GameObject)so.FindProperty("detailPage").objectReferenceValue;
        MenuPad finish = (MenuPad)so.FindProperty("finishPad").objectReferenceValue;
        if (detailPage == null || finish == null) throw new Exception("ExerciseMenu has no detail page or finish pad");
        GameObject button = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        if (button == null) throw new Exception("Missing prefab " + ButtonPrefabPath);
        float scale = 1f / finish.localUnitsPerMeter;

        RectTransform column = Place(NewUi("BreakColumn", detailPage.transform), ColumnX, ColumnY, ColumnWidth, ColumnHeight);

        // The tuning's rail parts the column from the details, as it did for the tuning.
        Transform tune = (Transform)so.FindProperty("tuneDeck").objectReferenceValue;
        Transform rail = tune != null ? FindChild(tune, "Rail") : null;
        if (rail != null)
        {
            GameObject copy = UnityEngine.Object.Instantiate(rail.gameObject, column);
            copy.name = "Rail";
            copy.SetActive(true);
        }

        // ── Dial: an instance of the shared HoloDial prefab (fill band, ticks, knob)
        RectTransform dial = AddDial(kit, column, 0f, DialY, DialSize);
        Image fill = DialFill(dial);
        RectTransform knobPivot = DialKnobPivot(dial);

        TextMeshProUGUI time = AddLabel(kit, Place(NewUi("Time", column), 0f, DialY + 4f, 50f, 20f), 17f, TextColor, TextAlignmentOptions.Center);
        time.fontStyle = FontStyles.Bold;
        time.text = "1:00";
        TextMeshProUGUI caption = AddLabel(kit, Place(NewUi("TimeCaption", column), 0f, DialY - 12f, 44f, 8f), 6.5f, DimTextColor, TextAlignmentOptions.Center);
        caption.characterSpacing = 10f;
        caption.text = "BREAK";

        // Pointer targets around the band: segment i sets the break to (i + 1) twelfths of the dial.
        MenuPad[] segments = new MenuPad[DialSegments];
        float segmentRadius = (DialSize + DialHole) * 0.25f;
        for (int i = 0; i < DialSegments; i++)
        {
            float angle = 2f * Mathf.PI * (i + 1) / DialSegments;
            segments[i] = WristMenuBuilder.NewSegment(dial, "Segment" + i, new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * segmentRadius, i, 16f, scale);
        }

        MenuPad breakPad = NewPad(button, column, finish, "Break", 0f, BreakPadY, 112f, 26f, GoColor, "START", 11f, "_OnBreak", scale);
        MenuPad setMinus = NewPad(button, column, finish, "SetMinus", -44f, SetRowY, 26f, 22f, Cyan, "-", 16f, "_OnSetMinus", scale);
        MenuPad setPlus = NewPad(button, column, finish, "SetPlus", 44f, SetRowY, 26f, 22f, Cyan, "+", 16f, "_OnSetPlus", scale);
        TextMeshProUGUI sets = AddLabel(kit, Place(NewUi("Sets", column), 0f, SetRowY, 58f, 16f), 11f, TextColor, TextAlignmentOptions.Center);
        sets.fontStyle = FontStyles.Bold;
        sets.characterSpacing = 4f;
        sets.text = "SET 1";

        WristMenuBuilder.SetLayerRecursive(column, finish.gameObject.layer);
        foreach (MenuPad pad in column.GetComponentsInChildren<MenuPad>(true))
        {
            pad.menu = ui;
            pad.wristMenu = null;
            UdonSharpEditorUtility.CopyProxyToUdon(pad);
            if (PrefabUtility.IsPartOfPrefabInstance(pad)) WristMenuBuilder.RecordPadOverrides(pad);
        }
        RecordInstances(column);

        columnProp.objectReferenceValue = column.gameObject;
        so.FindProperty("breakPad").objectReferenceValue = breakPad;
        so.FindProperty("setMinusPad").objectReferenceValue = setMinus;
        so.FindProperty("setPlusPad").objectReferenceValue = setPlus;
        SerializedProperty segmentsProp = so.FindProperty("dialSegments");
        segmentsProp.arraySize = segments.Length;
        for (int i = 0; i < segments.Length; i++) segmentsProp.GetArrayElementAtIndex(i).objectReferenceValue = segments[i];
        so.FindProperty("breakTimeLabel").objectReferenceValue = time;
        so.FindProperty("breakCaptionLabel").objectReferenceValue = caption;
        so.FindProperty("setLabel").objectReferenceValue = sets;
        so.FindProperty("breakDial").objectReferenceValue = dial;
        so.FindProperty("breakDialFill").objectReferenceValue = fill;
        so.FindProperty("breakKnobPivot").objectReferenceValue = knobPivot;
        so.FindProperty("panelUnitsPerMeter").floatValue = finish.localUnitsPerMeter;
        so.FindProperty("breakDialInnerRadius").floatValue = DialHole * 0.5f - 8f;
        so.FindProperty("breakDialOuterRadius").floatValue = DialSize * 0.5f + 10f;
        so.FindProperty("breakDialIdleColor").colorValue = WithAlpha(Cyan, 0.75f);
        so.FindProperty("breakDialRunningColor").colorValue = WithAlpha(GoColor, 0.85f);
        return true;
    }

    // RECALIBRATE, a small pad under START / FINISH: the exercise keeps its calibration until the player leaves, so this
    // is the way to measure the standing height again.
    private static bool AddRecalibratePad(SerializedObject so, ExcerciseUI ui)
    {
        SerializedProperty padProp = so.FindProperty("recalibratePad");
        if (padProp.objectReferenceValue != null) return false;
        MenuPad start = (MenuPad)so.FindProperty("startPad").objectReferenceValue;
        MenuPad finish = (MenuPad)so.FindProperty("finishPad").objectReferenceValue;
        if (start == null || finish == null) throw new Exception("ExerciseMenu has no start or finish pad");
        GameObject button = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        if (button == null) throw new Exception("Missing prefab " + ButtonPrefabPath);
        RectTransform startRect = (RectTransform)start.transform;
        RectTransform parent = (RectTransform)startRect.parent;
        const float height = 16f;
        float width = Mathf.Min(startRect.sizeDelta.x, 70f);
        float y = startRect.anchoredPosition.y - startRect.sizeDelta.y * 0.5f - height * 0.5f - 6f;

        MenuPad pad = NewPad(button, parent, finish, "Recalibrate", startRect.anchoredPosition.x, y, width, height, Cyan,
            "RECALIBRATE", 7f, "_OnRecalibrate", 1f / finish.localUnitsPerMeter);
        WristMenuBuilder.SetLayerRecursive(pad.transform, finish.gameObject.layer);
        pad.menu = ui;
        pad.wristMenu = null;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
        if (PrefabUtility.IsPartOfPrefabInstance(pad)) WristMenuBuilder.RecordPadOverrides(pad);
        RecordInstances(pad.transform);
        padProp.objectReferenceValue = pad;
        return true;
    }

    // Columns built before the dial was a prefab have a hand-built one; it is swapped for a HoloDial instance in its
    // place, and its pointer segments move over to the new dial.
    private static bool ReplaceHandBuiltDial(HoloKit kit, SerializedObject so)
    {
        RectTransform old = so.FindProperty("breakDial").objectReferenceValue as RectTransform;
        if (old == null || PrefabUtility.IsPartOfPrefabInstance(old.gameObject)) return false;
        RectTransform column = (RectTransform)old.parent;
        RectTransform dial = AddDial(kit, column, old.anchoredPosition.x, old.anchoredPosition.y, old.sizeDelta.x);
        dial.SetSiblingIndex(old.GetSiblingIndex());
        for (int i = old.childCount - 1; i >= 0; i--)
        {
            Transform child = old.GetChild(i);
            if (child.name.StartsWith("Segment")) child.SetParent(dial, false);
        }
        // Keep the segments in order, after the dial's own parts.
        for (int i = 0; i < DialSegments; i++)
        {
            Transform segment = dial.Find("Segment" + i);
            if (segment != null) segment.SetAsLastSibling();
        }
        UnityEngine.Object.DestroyImmediate(old.gameObject);
        WristMenuBuilder.SetLayerRecursive(dial, column.gameObject.layer);
        RecordInstances(dial);

        so.FindProperty("breakDial").objectReferenceValue = dial;
        so.FindProperty("breakDialFill").objectReferenceValue = DialFill(dial);
        so.FindProperty("breakKnobPivot").objectReferenceValue = DialKnobPivot(dial);
        so.FindProperty("breakDialInnerRadius").floatValue = DialHole * 0.5f - 8f;
        so.FindProperty("breakDialOuterRadius").floatValue = DialSize * 0.5f + 10f;
        return true;
    }

    // A pad as the wrist menu builds them, pressed as deep and as far as the menu's own FINISH.
    private static MenuPad NewPad(GameObject button, RectTransform parent, MenuPad like, string name, float x, float y,
        float width, float height, Color accent, string text, float fontSize, string eventName, float scale)
    {
        MenuPad pad = WristMenuBuilder.NewPad(button, parent, name, x, y, width, height, accent, text, fontSize, eventName, 0, scale);
        pad.restHeight = like.restHeight;
        pad.travel = like.travel;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
        WristMenuBuilder.RecordPadOverrides(pad);
        return pad;
    }

    // ── Tuning canvas ────────────────────────────────────────────────

    private static bool MoveTuneDeck(HoloKit kit, SerializedObject so)
    {
        SerializedProperty tuneProp = so.FindProperty("tuneDeck");
        RectTransform deck = tuneProp.objectReferenceValue as RectTransform;
        if (deck == null) throw new Exception("ExerciseMenu has no tune deck");
        // Already moved: tuneDeck is the TunePanel canvas.
        if (deck.GetComponent<Canvas>() != null) return false;
        RectTransform panel = deck.parent as RectTransform;
        Canvas panelCanvas = panel != null ? panel.GetComponent<Canvas>() : null;
        if (panelCanvas == null) throw new Exception("The tune deck is not directly under the menu's panel canvas");

        float scale = panel.localScale.x;
        float height = panel.sizeDelta.y;
        // Pivot at its bottom left, set just right of the panel's right edge at the panel's bottom.
        RectTransform canvas = NewWorldCanvas("TunePanel", panel.parent, new Vector2(TuneWidth, height), Vector2.zero, scale);
        canvas.SetSiblingIndex(panel.GetSiblingIndex() + 1);
        canvas.localPosition = panel.localPosition + panel.localRotation * new Vector3(
            (panel.sizeDelta.x * (1f - panel.pivot.x) + TuneGap) * scale, -panel.sizeDelta.y * panel.pivot.y * scale, 0f);
        // Positive yaw brings its far edge towards the player (the canvas faces -z).
        canvas.localRotation = panel.localRotation * Quaternion.Euler(0f, TuneYaw, 0f);
        canvas.GetComponent<Canvas>().additionalShaderChannels = panelCanvas.additionalShaderChannels;
        WristMenuBuilder.AddPointerTarget(canvas, new Vector3(TuneWidth * 0.5f, height * 0.5f, 0f), new Vector2(TuneWidth, height));
        AddPanelChrome(kit, canvas);

        deck.SetParent(canvas, false);
        deck.anchorMin = new Vector2(0.5f, 0f);
        deck.anchorMax = new Vector2(0.5f, 0f);
        deck.anchoredPosition = new Vector2(0f, height * 0.5f);
        deck.gameObject.SetActive(true);
        // The rail parted the tuning from the details; on its own panel it has nothing to part.
        Transform rail = FindChild(deck, "Rail");
        if (rail != null) rail.gameObject.SetActive(false);

        WristMenuBuilder.SetLayerRecursive(canvas, panel.gameObject.layer);
        RecordInstances(canvas);
        canvas.gameObject.SetActive(false);
        tuneProp.objectReferenceValue = canvas;
        return true;
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static Transform FindChild(Transform root, string name)
    {
        foreach (Transform child in root)
        {
            if (child.name == name) return child;
        }
        return null;
    }

    // Changes made by script to nested prefab instances (layers, parents) are only saved once recorded as overrides.
    private static void RecordInstances(Transform root)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) continue;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }
    }
}
#endif
