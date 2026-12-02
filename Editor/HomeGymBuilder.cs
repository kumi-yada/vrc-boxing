#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.Udon;

// Builds the home gym prefabs:
//  - HomeGymPlayerObjects.prefab: VRCPlayerObject holding the tracker, scores, debug view and the
//    exercise menu. ExcerciseUI/DebugView/WorkoutArea locate these via Networking.GetPlayerObjects.
//  - WorkoutArea.prefab: trigger volume in which players may open their exercise menu.
// The first run also migrates the menu UI that used to live on GymMat into ExerciseMenu.prefab.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HomeGymBuilder.BuildFromCommandLine -logFile /tmp/homegym-build.log
public static class HomeGymBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string PrefabPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string DebugWorldPrefabPath = Root + "/DebugWorld.prefab";
    private const string GymMatPrefabPath = Root + "/GymMat.prefab";
    private const string MenuPrefabPath = Root + "/ExerciseMenu.prefab";
    private const string WorkoutAreaPrefabPath = Root + "/WorkoutArea.prefab";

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
        BuildPlayerObjects();
    }

    private static void EnsureProgramAssets()
    {
        Type[] types =
        {
            typeof(ExcerciseTracker), typeof(ExcerciseUI), typeof(ExerciseScores), typeof(ExerciseButton),
            typeof(TouchButton), typeof(AnimationButton), typeof(HudFollower), typeof(UiShapeFix),
            typeof(DebugView), typeof(DebugViewToggle), typeof(WorkoutArea),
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

            InstantiatePrefab(DebugWorldPrefabPath, root.transform);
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

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static GameObject InstantiatePrefab(string path, Transform parent)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new Exception("Missing prefab " + path);
        return (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
    }
}
#endif
