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
using UnityEngine.UI;
using static HoloUi;

// Installs the per-place tutorials: a "TutorialGuide" at the scene root with
//  - the TutorialGuide script and its card (caption, title, body text and a CLOSE pad), shown at one place at a time,
//  - Zones: one floor box around all the punching bags (the "Bags" root's PunchBag children) and one around the holo ring,
//  - MenuHint: the "open menu" label for the right controller, the edge-of-view arrow and the desktop "press B" label,
// and writes every tutorial string into the Localization prefab's tables (see TutorialTexts), dropping tutorial keys that
// are no longer used. Removes the old single-panel "TutorialPanel".
// Rerunnable: the guide is rebuilt each time, and existing localization keys are updated in place.
// Run Tools/Home Gym/Build Prefabs afterwards (or once) so the hand menu has the Guide tab.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod TutorialInstaller.BuildFromCommandLine -logFile /tmp/tutorial.log
public static class TutorialInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string LocalizationPrefabPath = "Assets/Shared/Localization/Localization.prefab";
    private const string ButtonPrefabPath = "Assets/HomeGym/MenuButton.prefab";
    private const string ClickSoundPath = "Assets/Sounds/決定ボタンを押す6.mp3";
    private const string OpenSoundPath = "Assets/Sounds/メニューを開く1.mp3";
    private const string OldPanelName = "TutorialPanel";
    private const string BagsRootName = "Bags";
    private const string BagPrefix = "PunchBag";
    private const string RingName = "HoloRing";
    private const string RingPylonsName = "Pylons";

    private static readonly (Type type, string path)[] Programs =
    {
        (typeof(TutorialGuide), "Assets/Scripts/Tutorial/TutorialGuide.cs"),
        (typeof(MenuHint), "Assets/Scripts/Tutorial/MenuHint.cs"),
    };

    // The card is laid out in canvas units, CardScale metres each.
    private static readonly Vector2 CardSize = new Vector2(200f, 120f);
    private const float CardScale = 0.0025f;
    private const float PadRestHeight = 0.01f;
    private const float PadTravel = 0.008f;

    // Floor zones: the box spanning every bag plus a margin on each side (the player stands about an arm's length off a
    // bag; kept small so the zone stays clear of the spawn and the ring), and the ring's square plus a margin.
    private const float BagZoneMargin = 0.5f;
    private const float RingZoneMargin = 0.25f;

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
        HoloKit kit = LoadKit();
        HoloKit overlayKit = OverlayKit(kit);
        GameObject buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
        if (buttonPrefab == null) throw new Exception("Missing " + ButtonPrefabPath + "; run Tools/Home Gym/Build Prefabs first");

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == OldPanelName || go.name == TutorialGuide.ObjectName) UnityEngine.Object.DestroyImmediate(go);

        GameObject rootGo = new GameObject(TutorialGuide.ObjectName);
        TutorialGuide guide = UdonSharpUndo.AddComponent<TutorialGuide>(rootGo);

        BuildCard(kit, buttonPrefab, rootGo.transform, guide, out Transform deck, out LocalizedText title, out LocalizedText body,
            out MenuPad close, out AudioSource click);
        BuildZones(scene, rootGo.transform, out Transform[] zoneBoxes, out int[] zonePlaces);

        SerializedObject so = new SerializedObject(guide);
        so.FindProperty("deck").objectReferenceValue = deck;
        so.FindProperty("titleText").objectReferenceValue = title;
        so.FindProperty("bodyText").objectReferenceValue = body;
        so.FindProperty("closePad").objectReferenceValue = close;
        so.FindProperty("clickSound").objectReferenceValue = click;
        so.FindProperty("openClip").objectReferenceValue = LoadClip(OpenSoundPath);
        SerializedProperty boxes = so.FindProperty("zoneBoxes");
        boxes.arraySize = zoneBoxes.Length;
        for (int i = 0; i < zoneBoxes.Length; i++) boxes.GetArrayElementAtIndex(i).objectReferenceValue = zoneBoxes[i];
        SerializedProperty places = so.FindProperty("zonePlaces");
        places.arraySize = zonePlaces.Length;
        for (int i = 0; i < zonePlaces.Length; i++) places.GetArrayElementAtIndex(i).intValue = zonePlaces[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(guide);

        BuildMenuHint(overlayKit, rootGo.transform, guide);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    // ── Card ─────────────────────────────────────────────────────────

    // The deck pivot is the card's centre; the script moves it in front of the player or beside a station.
    private static void BuildCard(HoloKit kit, GameObject buttonPrefab, Transform root, TutorialGuide guide, out Transform deck,
        out LocalizedText titleText, out LocalizedText bodyText, out MenuPad close, out AudioSource click)
    {
        GameObject deckGo = new GameObject("Card");
        deckGo.transform.SetParent(root, false);
        deck = deckGo.transform;
        RectTransform canvas = NewWorldCanvas("Canvas", deck, CardSize, new Vector2(0.5f, 0.5f), CardScale);
        AddPanelChrome(kit, canvas);

        float top = CardSize.y;
        TextMeshProUGUI caption = AddLabel(kit, Place(NewUi("Caption", canvas), -20f, top - 12f, CardSize.x - 80f, 10f), 7f, DimTextColor, TextAlignmentOptions.Left);
        caption.characterSpacing = 10f;
        caption.text = TutorialTexts.CardCaptionKey;
        AddLocalized(caption);

        TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", canvas), 0f, top - 31f, CardSize.x - 24f, 18f), 14f, AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 8f;
        // Authored text doubles as the key until the card first opens and picks a place.
        title.text = TutorialGuide.TitleKey(TutorialGuide.PLACE_BAGS);
        titleText = AddLocalized(title);
        AddDivider(kit, canvas, top - 43f, CardSize.x - 24f);

        float bodyTop = top - 50f;
        const float bodyBottom = 8f;
        TextMeshProUGUI body = AddLabel(kit, Place(NewUi("Body", canvas), 0f, (bodyTop + bodyBottom) * 0.5f, CardSize.x - 28f, bodyTop - bodyBottom), 9f, TextColor, TextAlignmentOptions.Left);
        body.richText = true;
        body.enableWordWrapping = true;
        body.fontSizeMin = 5f;
        body.text = TutorialGuide.BodyKey(TutorialGuide.PLACE_BAGS, true);
        bodyText = AddLocalized(body);

        close = NewPad(buttonPrefab, canvas, "Close", CardSize.x * 0.5f - 30f, top - 12f, 46f, 16f, StopColor, TutorialTexts.CloseKey, "_OnClose", guide);

        // Pointer clicks (desktop mouse, VR laser).
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        BoxCollider collider = canvas.gameObject.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.center = Vector3.zero;
        collider.size = new Vector3(CardSize.x, CardSize.y, 1f);
        canvas.gameObject.AddComponent<VRC.SDK3.Components.VRCUiShape>();

        click = AddClick(deck);

        // The VRChat pointer only hits the Default layer, like the hand menu's deck.
        SetLayerRecursive(deck, 0);
    }

    // ── Zones ────────────────────────────────────────────────────────

    private static void BuildZones(UnityEngine.SceneManagement.Scene scene, Transform root, out Transform[] boxes, out int[] places)
    {
        Transform zones = new GameObject("Zones").transform;
        zones.SetParent(root, false);
        var boxList = new List<Transform>();
        var placeList = new List<int>();

        GameObject bags = scene.GetRootGameObjects().FirstOrDefault(go => go.name == BagsRootName);
        if (bags == null) throw new Exception("No '" + BagsRootName + "' root in the scene");
        Vector3[] bagPositions = bags.transform.Cast<Transform>().Where(t => t.name.StartsWith(BagPrefix)).Select(t => t.position).ToArray();
        if (bagPositions.Length == 0) throw new Exception("No punching bags under '" + BagsRootName + "'");
        float minX = bagPositions.Min(p => p.x) - BagZoneMargin, maxX = bagPositions.Max(p => p.x) + BagZoneMargin;
        float minZ = bagPositions.Min(p => p.z) - BagZoneMargin, maxZ = bagPositions.Max(p => p.z) + BagZoneMargin;
        boxList.Add(NewZone(zones, "Bags", new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f), Quaternion.identity,
            new Vector2(maxX - minX, maxZ - minZ)));
        placeList.Add(TutorialGuide.PLACE_BAGS);

        Transform ring = scene.GetRootGameObjects()
            .SelectMany(go => go.GetComponentsInChildren<Transform>(true))
            .FirstOrDefault(t => t.name == RingName);
        if (ring == null) throw new Exception("No '" + RingName + "' in the scene");
        Transform pylons = ring.Find(RingPylonsName);
        float halfX = 0.75f, halfZ = 0.75f;
        if (pylons != null && pylons.childCount > 0)
        {
            halfX = pylons.Cast<Transform>().Max(t => Mathf.Abs(ring.InverseTransformPoint(t.position).x));
            halfZ = pylons.Cast<Transform>().Max(t => Mathf.Abs(ring.InverseTransformPoint(t.position).z));
        }
        Vector3 r = ring.position;
        Vector3 forward = ring.forward;
        forward.y = 0f;
        Quaternion ringRot = forward.sqrMagnitude < 0.0001f ? Quaternion.identity : Quaternion.LookRotation(forward.normalized, Vector3.up);
        boxList.Add(NewZone(zones, "Ring", new Vector3(r.x, 0f, r.z), ringRot,
            new Vector2(2f * (halfX + RingZoneMargin), 2f * (halfZ + RingZoneMargin))));
        placeList.Add(TutorialGuide.PLACE_RING);

        boxes = boxList.ToArray();
        places = placeList.ToArray();
    }

    // TutorialGuide reads a zone as its transform's local XZ square of side 1, so the scale is the size.
    private static Transform NewZone(Transform parent, string name, Vector3 position, Quaternion rotation, Vector2 size)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.SetPositionAndRotation(position, rotation);
        t.localScale = new Vector3(size.x, 1f, size.y);
        return t;
    }

    // ── Menu hint ────────────────────────────────────────────────────

    private static void BuildMenuHint(HoloKit kit, Transform root, TutorialGuide guide)
    {
        GameObject hintGo = new GameObject("MenuHint");
        hintGo.transform.SetParent(root, false);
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
        so.FindProperty("guide").objectReferenceValue = guide;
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
        Color accent, string labelKey, string eventName, TutorialGuide guide)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, parent);
        go.name = name;
        Place((RectTransform)go.transform, x, y, width, height);

        MenuPad pad = go.GetComponent<MenuPad>();
        pad.eventName = eventName;
        pad.argument = 0;
        pad.menu = null;
        pad.localUnitsPerMeter = 1f / CardScale;
        pad.size = new Vector2(width, height) * CardScale;
        pad.restHeight = PadRestHeight;
        pad.travel = PadTravel;
        pad.baseColor = new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.35f);
        pad.frameColor = WithAlpha(accent, 0.5f);
        pad.glowColor = WithAlpha(accent, 0.6f);
        pad.fill.color = pad.baseColor;
        pad.frame.color = pad.frameColor;
        pad.mover.Find("Face/Tick").GetComponent<Image>().color = WithAlpha(accent, 0.9f);
        pad.label.text = labelKey;
        pad.label.fontSize = 8f;
        pad.label.fontSizeMax = 8f;
        pad.label.fontSizeMin = 4f;
        AddLocalized(pad.label);
        UdonSharpEditorUtility.CopyProxyToUdon(pad);

        // Pointer clicks go straight to the guide instead of through MenuPad.PointerClick (which only knows the hand menu).
        Button button = go.GetComponent<Button>();
        for (int i = button.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
            UnityEditor.Events.UnityEventTools.RemovePersistentListener(button.onClick, i);
        UnityEditor.Events.UnityEventTools.AddStringPersistentListener(button.onClick,
            new UnityEngine.Events.UnityAction<string>(UdonSharpEditorUtility.GetBackingUdonBehaviour(guide).SendCustomEvent), eventName);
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

    private static AudioClip LoadClip(string path)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) throw new Exception("Missing " + path);
        return clip;
    }

    private static AudioSource AddClick(Transform parent)
    {
        GameObject go = new GameObject("ClickSound");
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = LoadClip(ClickSoundPath);
        source.playOnAwake = false;
        source.volume = 0.6f;
        source.spatialBlend = 0f;
        return source;
    }
}
#endif
