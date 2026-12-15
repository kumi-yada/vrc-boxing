#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using static HoloUi;

// Builds Shared/Supporters/SupporterPanel.prefab: a holographic world-space panel that lists the supporters (through
// its own Supporters, SupporterPanelUI and AutoScroll components), a "Become a supporter" text and a Patreon and a Twitter
// icon button (LinkButton instances). Drag the prefab into the scene and then set on the instance:
//  - Supporters > gistUrl (the same raw gist URL as the scene's other Supporters, if any)
//  - the Patreon / Twitter LinkButton "link" fields (placeholders until set)
// The "Become a supporter" text switches to a thank-you for supporters and to a note when one is in the instance.
// The icon buttons show a letter glyph; to use real logos add an Image to the button and assign a sprite.
// Rerunnable: the prefab is rebuilt in place, so instances in scenes keep following it.
public static class SupporterPanelBuilder
{
    public const string PrefabPath = "Assets/Shared/Supporters/SupporterPanel.prefab";
    private const string LinkButtonPath = "Assets/Shared/LinkButton/LinkButton.prefab";

    private static readonly Vector2 BoardSize = new Vector2(240f, 300f);
    private const float MetersPerUnit = 0.0025f;
    private const float IconSize = 28f;

    [MenuItem("Tools/Supporter Panel/Build Prefab")]
    public static void Build()
    {
        GameObject linkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LinkButtonPath);
        if (linkPrefab == null) throw new Exception("Missing " + LinkButtonPath);
        System.IO.Directory.CreateDirectory("Assets/Shared/Supporters");

        HoloKit kit = LoadKit();
        bool loaded = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
        RectTransform root = loaded
            ? (RectTransform)PrefabUtility.LoadPrefabContents(PrefabPath).transform
            : NewWorldCanvas("SupporterPanel", null, BoardSize, new Vector2(0.5f, 0.5f), MetersPerUnit);
        try
        {
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
            root.sizeDelta = BoardSize;
            if (root.GetComponent<VRCUiShape>() == null) root.gameObject.AddComponent<VRCUiShape>();
            if (root.GetComponent<GraphicRaycaster>() == null) root.gameObject.AddComponent<GraphicRaycaster>();

            AddPanelChrome(kit, root);

            TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", root), 0f, BoardSize.y - 20f, BoardSize.x - 30f, 20f), 16f, AccentTextColor, TextAlignmentOptions.Center);
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 12f;
            title.text = "SUPPORTERS";
            AddDivider(kit, root, BoardSize.y - 36f, BoardSize.x - 24f);

            // Scrolling list: viewport (clipped) > content (grows with the text) > names.
            RectTransform scroll = Inset(NewUi("Scroll", root), 14f, 108f, 14f, 44f);
            RectTransform viewport = Stretch(NewUi("Viewport", scroll));
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = NewUi("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            TextMeshProUGUI list = AddLabel(kit, NewUi("Names", content), 11f, TextColor, TextAlignmentOptions.Top);
            list.enableAutoSizing = false;
            list.fontSize = 11f;
            list.enableWordWrapping = true;
            list.lineSpacing = 12f;
            VerticalLayoutGroup layoutGroup = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            layoutGroup.childForceExpandWidth = true;
            layoutGroup.childForceExpandHeight = false;
            ScrollRect scrollRect = scroll.gameObject.AddComponent<ScrollRect>();
            scrollRect.viewport = viewport;
            scrollRect.content = content;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 20f;

            AddDivider(kit, root, 100f, BoardSize.x - 24f);

            TextMeshProUGUI blurb = AddLabel(kit, Inset(NewUi("Blurb", root), 14f, 46f, 14f, BoardSize.y - 98f), 11f, TextColor, TextAlignmentOptions.Center);
            blurb.enableAutoSizing = true;
            blurb.enableWordWrapping = true;
            blurb.text = "supporters.become"; // localization key: the default English text is "Become a supporter to playtest features earlier"

            // SupporterPanelUI swaps the blurb between supporters.become / supporters.instance / supporters.thanks.
            LocalizedText blurbText = blurb.GetComponent<LocalizedText>();
            if (blurbText == null) blurbText = UdonSharpUndo.AddComponent<LocalizedText>(blurb.gameObject);
            SerializedObject blurbProxy = new SerializedObject(blurbText);
            blurbProxy.FindProperty("textElement").objectReferenceValue = blurb;
            blurbProxy.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(blurbText);

            float gap = 14f;
            BuildIconButton(linkPrefab, root, "PatreonButton", -(IconSize + gap) / 2f, 24f, "P", "https://www.patreon.com/");
            BuildIconButton(linkPrefab, root, "TwitterButton", (IconSize + gap) / 2f, 24f, "X", "https://twitter.com/");

            Supporters supporters = root.GetComponent<Supporters>();
            if (supporters == null) supporters = UdonSharpUndo.AddComponent<Supporters>(root.gameObject);

            SupporterPanelUI ui = root.GetComponent<SupporterPanelUI>();
            if (ui == null) ui = UdonSharpUndo.AddComponent<SupporterPanelUI>(root.gameObject);
            ui.supporters = supporters;
            ui.listText = list;
            ui.supporterText = blurbText;
            UdonSharpEditorUtility.CopyProxyToUdon(ui);

            AutoScroll autoScroll = root.GetComponent<AutoScroll>();
            if (autoScroll == null) autoScroll = UdonSharpUndo.AddComponent<AutoScroll>(root.gameObject);
            autoScroll.scrollRect = scrollRect;
            autoScroll.speed = 0.1f;
            UdonSharpEditorUtility.CopyProxyToUdon(autoScroll);

            supporters.listeners = new UdonSharpBehaviour[] { ui };
            UdonSharpEditorUtility.CopyProxyToUdon(supporters);

            PrefabUtility.SaveAsPrefabAsset(root.gameObject, PrefabPath);
            Debug.Log("[SupporterPanelBuilder] Saved " + PrefabPath);
        }
        finally
        {
            if (loaded) PrefabUtility.UnloadPrefabContents(root.gameObject);
            else UnityEngine.Object.DestroyImmediate(root.gameObject);
        }
    }

    // A square LinkButton showing `glyph`; the label stays a child so a sprite can be added next to it.
    private static void BuildIconButton(GameObject linkPrefab, RectTransform parent, string name, float x, float y, string glyph, string link)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(linkPrefab, parent);
        go.name = name;
        Place((RectTransform)go.transform, x, y, IconSize, IconSize);
        LayoutElement layout = go.GetComponent<LayoutElement>();
        if (layout != null)
        {
            layout.minHeight = IconSize;
            layout.preferredHeight = IconSize;
        }
        LinkButton button = go.GetComponent<LinkButton>();
        button.text = glyph;
        button.link = link;
        UdonSharpEditorUtility.CopyProxyToUdon(button);
        PrefabUtility.RecordPrefabInstancePropertyModifications(button);
        PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
    }
}
#endif
