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
// The first run also migrates the menu UI that used to live on GymMat into ExerciseMenu.prefab.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HomeGymBuilder.BuildFromCommandLine -logFile /tmp/homegym-build.log
public static class HomeGymBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string PrefabPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string GymMatPrefabPath = Root + "/GymMat.prefab";
    private const string MenuPrefabPath = Root + "/ExerciseMenu.prefab";
    private const string WorkoutAreaPrefabPath = Root + "/WorkoutArea.prefab";
    private const string HudPrefabPath = Root + "/ExerciseHud.prefab";
    private const string HudTextMaterialPath = Root + "/HudTextOverlay.mat";
    private const string OverlayMaterialPath = "Assets/Shared/Notification/AlwaysOnTopUI.mat";
    private const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
    private const int UiLayer = 5;

    private static readonly Vector3 MatAreaSize = new Vector3(1.5f, 3f, 3f);
    private static readonly Vector3 StandaloneAreaSize = new Vector3(4f, 3f, 4f);

    [MenuItem("Tools/Home Gym/Build Prefabs")]
    public static void BuildMenu()
    {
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
        MigrateGymMatMenu();
        BuildWorkoutAreaPrefab();
        BuildHudPrefab();
        BuildPlayerObjects();
    }

    private static void EnsureProgramAssets()
    {
        Type[] types =
        {
            typeof(ExcerciseTracker), typeof(ExcerciseUI), typeof(ExerciseScores), typeof(ExerciseButton),
            typeof(TouchButton), typeof(AnimationButton), typeof(HudFollower), typeof(UiShapeFix),
            typeof(WorkoutArea), typeof(ExerciseHud),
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

    // Moves GymMat's WorkoutArea subtree (ExcerciseUI + canvases + rep sound) into its own prefab,
    // keeping all button/slider event wiring, and leaves GymMat with just a trigger area.
    private static void MigrateGymMatMenu()
    {
        GameObject mat = PrefabUtility.LoadPrefabContents(GymMatPrefabPath);
        try
        {
            Transform area = mat.transform.Find("WorkoutArea");
            if (area == null || area.GetComponent<ExcerciseUI>() == null)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(MenuPrefabPath) == null)
                    throw new Exception("GymMat has no menu to migrate and ExerciseMenu.prefab is missing");
                return;
            }

            GameObject matArea = new GameObject("WorkoutArea");
            matArea.transform.SetParent(mat.transform, false);
            AddWorkoutArea(matArea, MatAreaSize);

            GameObject menu = area.gameObject;
            UnityEngine.Object.DestroyImmediate(menu.GetComponent<BoxCollider>());
            menu.name = "ExerciseMenu";
            menu.transform.SetParent(null, false);
            menu.transform.localPosition = Vector3.zero;
            menu.transform.localRotation = Quaternion.identity;

            // The menu root is placed menuDistance in front of the player, so the canvases sit on it
            // instead of 1.07 m ahead of the mat centre.
            foreach (string canvasName in new[] { "Canvas", "ExerciseSettings" })
            {
                Transform canvas = menu.transform.Find(canvasName);
                if (canvas == null) throw new Exception("ExerciseMenu is missing " + canvasName);
                Vector3 p = canvas.localPosition;
                canvas.localPosition = new Vector3(p.x, p.y, 0f);
                canvas.gameObject.SetActive(false);
            }

            PrefabUtility.SaveAsPrefabAsset(menu, MenuPrefabPath);
            PrefabUtility.SaveAsPrefabAsset(mat, GymMatPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(mat);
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
