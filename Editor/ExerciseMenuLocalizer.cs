#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

/// <summary>
/// Puts a LocalizedText on every fixed label of the exercise menu, with the label's text set to its localization key,
/// so the labels follow the language without ExcerciseUI looking them up. The menu lives under a VRCPlayerObject,
/// so every LocalizedText is set to localPlayerObjectOnly: only the local player's copy registers for language changes.
///
/// Safe to run again: labels that already have a LocalizedText get it updated rather than a second one.
/// Labels whose text is set at runtime (exercise and group names, on/off values, SFX levels, languages, progress)
/// must not have one, as it would put its key back over that text on every language change: the tool removes any
/// other LocalizedText from the menu, and the one on the MenuButton prefab, which every pad (also the wrist menu's)
/// would inherit. The pads with a fixed label (tabs, START, FINISH, BACK, NEXT) get their own instead.
/// </summary>
public static class ExerciseMenuLocalizer
{
    private const string MenuPrefabPath = "Assets/HomeGym/ExerciseMenu.prefab";
    private const string MenuButtonPrefabPath = "Assets/HomeGym/MenuButton.prefab";

    // Tab names by the tab pad's argument (its ExcerciseUI TAB_* index).
    private static readonly string[] TabKeys = { "menu.tab.train", "menu.tab.progress", "menu.tab.quests", "menu.tab.settings", "menu.tab.guide" };
    // The settings page's Label0.. captions, in ExcerciseUI SETTING_* order.
    private static readonly string[] SettingCaptionKeys = { "settings.hud", "settings.repsound", "settings.haptics" };

    [MenuItem("Tools/Home Gym/Localize Exercise Menu Labels")]
    public static void Localize()
    {
        RemoveFromMenuButton();

        GameObject root = PrefabUtility.LoadPrefabContents(MenuPrefabPath);
        try
        {
            ExcerciseUI ui = root.GetComponentInChildren<ExcerciseUI>(true);
            if (ui == null)
            {
                Debug.LogError($"[ExerciseMenuLocalizer] No ExcerciseUI in {MenuPrefabPath}; nothing changed.");
                return;
            }

            var labels = new List<KeyValuePair<TextMeshProUGUI, string>>();
            var missing = new List<string>();
            CollectLabels(ui, labels, missing);

            var localized = new HashSet<TextMeshProUGUI>();
            foreach (KeyValuePair<TextMeshProUGUI, string> entry in labels)
            {
                Localize(entry.Key, entry.Value);
                localized.Add(entry.Key);
            }
            int removed = RemoveOthers(root, localized);
            RemoveUnusedOverrides(root);

            PrefabUtility.SaveAsPrefabAsset(root, MenuPrefabPath);
            foreach (string name in missing) Debug.LogWarning($"[ExerciseMenuLocalizer] Not found, skipped: {name}");
            Debug.Log($"[ExerciseMenuLocalizer] Localized {labels.Count} labels and removed {removed} other LocalizedTexts in {MenuPrefabPath}.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // The MenuButton prefab's label is set at runtime on most pads, so it doesn't carry a LocalizedText itself.
    private static void RemoveFromMenuButton()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(MenuButtonPrefabPath);
        try
        {
            LocalizedText[] found = root.GetComponentsInChildren<LocalizedText>(true);
            if (found.Length == 0) return;
            foreach (LocalizedText text in found) Remove(text);
            PrefabUtility.SaveAsPrefabAsset(root, MenuButtonPrefabPath);
            Debug.Log($"[ExerciseMenuLocalizer] Removed {found.Length} LocalizedText from {MenuButtonPrefabPath}.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // Removes every LocalizedText in the menu that isn't on one of the fixed labels.
    private static int RemoveOthers(GameObject root, HashSet<TextMeshProUGUI> keep)
    {
        int removed = 0;
        foreach (LocalizedText text in root.GetComponentsInChildren<LocalizedText>(true))
        {
            TextMeshProUGUI label = text.GetComponent<TextMeshProUGUI>();
            if (label != null && keep.Contains(label)) continue;
            if (PrefabUtility.IsPartOfPrefabInstance(text) && !PrefabUtility.IsAddedComponentOverride(text))
            {
                Debug.LogWarning($"[ExerciseMenuLocalizer] '{text.gameObject.name}' gets its LocalizedText from a nested prefab; remove it there.", text);
                continue;
            }
            Remove(text);
            removed++;
        }
        return removed;
    }

    private static void Remove(LocalizedText text)
    {
        UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(text);
        UnityEngine.Object.DestroyImmediate(text);
        if (backing != null) UnityEngine.Object.DestroyImmediate(backing);
    }

    // Drops the overrides left pointing at removed components (e.g. the MenuButton prefab's LocalizedText).
    private static void RemoveUnusedOverrides(GameObject root)
    {
        var instances = new List<GameObject>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) instances.Add(t.gameObject);
        }
        if (instances.Count > 0) PrefabUtility.RemoveUnusedOverrides(instances.ToArray(), InteractionMode.AutomatedAction);
    }

    private static void CollectLabels(ExcerciseUI ui, List<KeyValuePair<TextMeshProUGUI, string>> labels, List<string> missing)
    {
        var so = new SerializedObject(ui);

        SerializedProperty tabs = so.FindProperty("tabPads");
        for (int i = 0; i < tabs.arraySize; i++)
        {
            MenuPad pad = tabs.GetArrayElementAtIndex(i).objectReferenceValue as MenuPad;
            if (pad == null || pad.argument < 0 || pad.argument >= TabKeys.Length)
            {
                missing.Add($"tabPads[{i}]");
                continue;
            }
            AddPad(pad, TabKeys[pad.argument], $"tabPads[{i}]", labels, missing);
        }

        AddPad(so.FindProperty("startPad").objectReferenceValue as MenuPad, "exercise.start", "startPad", labels, missing);
        AddPad(so.FindProperty("finishPad").objectReferenceValue as MenuPad, "exercise.finish", "finishPad", labels, missing);
        AddPad(so.FindProperty("guideBackPad").objectReferenceValue as MenuPad, "menu.back", "guideBackPad", labels, missing);
        AddPad(so.FindProperty("guideNextPad").objectReferenceValue as MenuPad, "menu.next", "guideNextPad", labels, missing);

        AddField(so, "sidebarCaption", "menu.musclegroup", labels, missing);
        AddField(so, "sfxCaptionLabel", "settings.sfx", labels, missing);
        AddField(so, "wristMenuCaptionLabel", "settings.wristmenu", labels, missing);
        AddField(so, "languageCaptionLabel", "settings.language", labels, missing);
        AddField(so, "wristHintLabel", "wristmenu.hint", labels, missing);

        GameObject detailEmpty = so.FindProperty("detailEmpty").objectReferenceValue as GameObject;
        Add(detailEmpty != null ? detailEmpty.GetComponent<TextMeshProUGUI>() : null, "menu.selectexercise", "detailEmpty", labels, missing);

        Transform tuneDeck = so.FindProperty("tuneDeck").objectReferenceValue as Transform;
        Transform tuneTitle = tuneDeck != null ? tuneDeck.Find("Title") : null;
        Add(tuneTitle != null ? tuneTitle.GetComponent<TextMeshProUGUI>() : null, "menu.tune", "tuneDeck/Title", labels, missing);

        GameObject settingsPage = so.FindProperty("settingsPage").objectReferenceValue as GameObject;
        for (int i = 0; i < SettingCaptionKeys.Length; i++)
        {
            Transform caption = settingsPage != null ? settingsPage.transform.Find("Label" + i) : null;
            Add(caption != null ? caption.GetComponent<TextMeshProUGUI>() : null, SettingCaptionKeys[i], "settingsPage/Label" + i, labels, missing);
        }

        SerializedProperty pages = so.FindProperty("guidePageLabels");
        for (int i = 0; i < pages.arraySize; i++)
            Add(pages.GetArrayElementAtIndex(i).objectReferenceValue as TextMeshProUGUI, ExcerciseUI.GuidePageKey(i), $"guidePageLabels[{i}]", labels, missing);
        SerializedProperty titles = so.FindProperty("guideTitleLabels");
        for (int i = 0; i < titles.arraySize; i++)
            Add(titles.GetArrayElementAtIndex(i).objectReferenceValue as TextMeshProUGUI, ExcerciseUI.GuideTitleKey(i), $"guideTitleLabels[{i}]", labels, missing);
        SerializedProperty bodies = so.FindProperty("guideBodyLabels");
        for (int i = 0; i < bodies.arraySize; i++)
            Add(bodies.GetArrayElementAtIndex(i).objectReferenceValue as TextMeshProUGUI, ExcerciseUI.GuideBodyKey(i), $"guideBodyLabels[{i}]", labels, missing);
    }

    private static void AddPad(MenuPad pad, string key, string name, List<KeyValuePair<TextMeshProUGUI, string>> labels, List<string> missing)
    {
        Add(pad != null ? pad.label : null, key, name, labels, missing);
    }

    private static void AddField(SerializedObject so, string field, string key, List<KeyValuePair<TextMeshProUGUI, string>> labels, List<string> missing)
    {
        SerializedProperty property = so.FindProperty(field);
        Add(property != null ? property.objectReferenceValue as TextMeshProUGUI : null, key, field, labels, missing);
    }

    private static void Add(TextMeshProUGUI label, string key, string name, List<KeyValuePair<TextMeshProUGUI, string>> labels, List<string> missing)
    {
        if (label == null) missing.Add(name);
        else labels.Add(new KeyValuePair<TextMeshProUGUI, string>(label, key));
    }

    // The label shows its key in the editor; LocalizedText reads it as the key at Start and shows the translation.
    private static void Localize(TextMeshProUGUI label, string key)
    {
        var text = new SerializedObject(label);
        text.FindProperty("m_text").stringValue = key;
        text.ApplyModifiedPropertiesWithoutUndo();

        LocalizedText localized = label.GetComponent<LocalizedText>();
        if (localized == null) localized = UdonSharpUndo.AddComponent<LocalizedText>(label.gameObject);
        // The LocalizationManager is left to LocalizedText's Start: a prefab can't keep a reference to the scene's.
        var so = new SerializedObject(localized);
        SerializedProperty ownOnly = so.FindProperty("localPlayerObjectOnly");
        if (ownOnly == null) throw new System.InvalidOperationException("LocalizedText has no localPlayerObjectOnly field; let Unity recompile the scripts first.");
        so.FindProperty("textElement").objectReferenceValue = label;
        ownOnly.boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(localized);
    }
}
#endif
