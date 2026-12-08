#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static HoloUi;

// The two pieces of daily quest UI shared by the hand menu's Quests tab (HomeGymBuilder) and the quest wall panel
// (DailyQuestsInstaller), saved as prefabs so both show the quests the same way:
//  - QuestRow.prefab (QuestRowView): category, title, progress text and bar of one quest. Width-flexible: the labels
//    and bar are anchored to the row's edges, so an instance sets its width with sizeDelta.
//  - QuestStreak.prefab (QuestStreakView): "QUEST STREAK" caption, the streak in a ring, its unit, bonus and grace.
// Laid out in hand-menu units; an instance is placed and scaled by its canvas. Built on the Default layer (the hand
// menu's pointer layer), so placing them in the menu changes nothing on the instances but their placement.
// Rebuilt on every run inside the existing prefab: its children are replaced but the root (which instances override
// for their placement) keeps its identity, so instances in the scene and the hand menu follow the new layout.
public static class QuestUiPrefabs
{
    public const string RowPrefabPath = "Assets/Scenes/QuestRow.prefab";
    public const string StreakPrefabPath = "Assets/Scenes/QuestStreak.prefab";

    public const float RowHeight = 34f;
    public static readonly Vector2 StreakSize = new Vector2(130f, 150f);

    private const int PrefabLayer = 0;

    public static void Build(HoloKit kit)
    {
        BuildRow(kit);
        BuildStreak(kit);
    }

    private static void BuildRow(HoloKit kit)
    {
        RectTransform root = OpenPrefab(RowPrefabPath, "QuestRow", new Vector2(220f, RowHeight), out bool loaded);
        try
        {
            TextMeshProUGUI category = AddLabel(kit, TopStrip(NewUi("Category", root), 0f, 0.7f, 0f, 9f), 6.5f, DimTextColor, TextAlignmentOptions.Left);
            category.characterSpacing = 8f;
            TextMeshProUGUI title = AddLabel(kit, TopStrip(NewUi("Title", root), 0f, 0.72f, 10f, 13f), 9f, TextColor, TextAlignmentOptions.Left);
            title.fontStyle = FontStyles.Bold;
            TextMeshProUGUI value = AddLabel(kit, TopStrip(NewUi("Value", root), 0.72f, 1f, 10f, 12f), 8f, AccentTextColor, TextAlignmentOptions.Right);

            RectTransform track = NewUi("Bar", root);
            track.anchorMin = Vector2.zero;
            track.anchorMax = new Vector2(1f, 0f);
            track.pivot = new Vector2(0.5f, 0f);
            track.offsetMin = new Vector2(0f, 1f);
            track.offsetMax = new Vector2(0f, 4f);
            AddImage(track, kit.Glow, WithAlpha(GoColor, 0.15f));
            RectTransform fill = NewUi("Fill", track);
            fill.pivot = new Vector2(0f, 0.5f);
            Stretch(fill);
            AddImage(fill, kit.Glow, WithAlpha(GoColor, 0.85f));
            fill.localScale = new Vector3(0f, 1f, 1f);

            QuestRowView view = root.GetComponent<QuestRowView>();
            if (view == null) view = UdonSharpUndo.AddComponent<QuestRowView>(root.gameObject);
            view.categoryLabel = category;
            view.titleLabel = title;
            view.valueLabel = value;
            view.barFill = fill;
            UdonSharpEditorUtility.CopyProxyToUdon(view);

            SetLayerRecursive(root, PrefabLayer);
            PrefabUtility.SaveAsPrefabAsset(root.gameObject, RowPrefabPath);
        }
        finally
        {
            ClosePrefab(root, loaded);
        }
    }

    private static void BuildStreak(HoloKit kit)
    {
        Vector2 size = StreakSize;
        RectTransform root = OpenPrefab(StreakPrefabPath, "QuestStreak", size, out bool loaded);
        try
        {
            float w = size.x - 10f;
            TextMeshProUGUI caption = AddLabel(kit, Place(NewUi("Caption", root), 0f, size.y - 8f, w, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            caption.characterSpacing = 10f;
            caption.text = "QUEST STREAK";
            Image ring = AddImage(Place(NewUi("Ring", root), 0f, size.y - 50f, 64f, 64f), kit.Glow, WithAlpha(GoColor, 0.55f));
            ring.sprite = kit.Ring;
            TextMeshProUGUI streak = AddLabel(kit, Place(NewUi("Streak", root), 0f, size.y - 48f, 56f, 32f), 28f, TextColor, TextAlignmentOptions.Center);
            streak.fontStyle = FontStyles.Bold;
            TextMeshProUGUI unit = AddLabel(kit, Place(NewUi("Unit", root), 0f, size.y - 94f, w, 12f), 10f, AccentTextColor, TextAlignmentOptions.Center);
            unit.fontStyle = FontStyles.Bold;
            unit.characterSpacing = 8f;
            TextMeshProUGUI bonus = AddLabel(kit, Place(NewUi("Bonus", root), 0f, size.y - 116f, w, 11f), 8f, TextColor, TextAlignmentOptions.Center);
            TextMeshProUGUI grace = AddLabel(kit, Place(NewUi("Grace", root), 0f, size.y - 132f, w, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
            grace.characterSpacing = 4f;

            QuestStreakView view = root.GetComponent<QuestStreakView>();
            if (view == null) view = UdonSharpUndo.AddComponent<QuestStreakView>(root.gameObject);
            view.streakLabel = streak;
            view.unitLabel = unit;
            view.bonusLabel = bonus;
            view.graceLabel = grace;
            UdonSharpEditorUtility.CopyProxyToUdon(view);

            SetLayerRecursive(root, PrefabLayer);
            PrefabUtility.SaveAsPrefabAsset(root.gameObject, StreakPrefabPath);
        }
        finally
        {
            ClosePrefab(root, loaded);
        }
    }

    // The root of the prefab at `path` with its children removed (opened for editing), or a new root if there is none.
    private static RectTransform OpenPrefab(string path, string name, Vector2 size, out bool loaded)
    {
        loaded = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        RectTransform root = loaded
            ? (RectTransform)PrefabUtility.LoadPrefabContents(path).transform
            : NewUi(name, null);
        for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
        return Place(root, 0f, 0f, size.x, size.y);
    }

    private static void ClosePrefab(RectTransform root, bool loaded)
    {
        if (loaded) PrefabUtility.UnloadPrefabContents(root.gameObject);
        else UnityEngine.Object.DestroyImmediate(root.gameObject);
    }

    // A QuestRow instance under `parent`, centred at (x, y) in its canvas units, `width` wide on the canvas.
    public static QuestRowView NewRow(RectTransform parent, string name, float x, float y, float width, float scale)
    {
        RectTransform rt = Instantiate(RowPrefabPath, parent, name, x, y, new Vector2(width / scale, RowHeight), scale);
        return rt.GetComponent<QuestRowView>();
    }

    // A QuestStreak instance under `parent`, centred at (x, y) in its canvas units.
    public static QuestStreakView NewStreak(RectTransform parent, string name, float x, float y, float scale)
    {
        RectTransform rt = Instantiate(StreakPrefabPath, parent, name, x, y, StreakSize, scale);
        return rt.GetComponent<QuestStreakView>();
    }

    private static RectTransform Instantiate(string path, RectTransform parent, string name, float x, float y, Vector2 size, float scale)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new Exception("Missing prefab " + path);
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = name;
        RectTransform rt = Place((RectTransform)go.transform, x, y, size.x, size.y);
        rt.localScale = Vector3.one * scale;
        // fields set directly on a prefab instance are only saved once recorded as overrides
        PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        PrefabUtility.RecordPrefabInstancePropertyModifications(rt);
        return rt;
    }

    // Anchored across [xMin, xMax] of the parent's width, `top` below its top edge, `height` tall.
    private static RectTransform TopStrip(RectTransform rt, float xMin, float xMax, float top, float height)
    {
        rt.anchorMin = new Vector2(xMin, 1f);
        rt.anchorMax = new Vector2(xMax, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(0f, -top - height);
        rt.offsetMax = new Vector2(0f, -top);
        return rt;
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }
}
#endif
