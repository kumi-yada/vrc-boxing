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

// Builds Assets/HomeGym/HomeGymPlayerObjects.prefab. In the original home-gym world this
// hierarchy only existed in the scene; ExcerciseUI/DebugView locate the tracker via
// Networking.GetPlayerObjects, so it must live under a VRCPlayerObject.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HomeGymBuilder.BuildFromCommandLine -logFile /tmp/homegym-build.log
public static class HomeGymBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string PrefabPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string DebugWorldPrefabPath = Root + "/DebugWorld.prefab";

    [MenuItem("Tools/Home Gym/Build Player Objects Prefab")]
    public static void BuildMenu()
    {
        RelinkSerializedPrograms();
        Build();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            RelinkSerializedPrograms();
            Build();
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

    private static void EnsureProgramAssets()
    {
        Type[] types =
        {
            typeof(ExcerciseTracker), typeof(ExcerciseUI), typeof(ExerciseScores), typeof(ExerciseButton),
            typeof(TouchButton), typeof(AnimationButton), typeof(HudFollower), typeof(UiShapeFix),
            typeof(DebugView), typeof(DebugViewToggle),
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

    private static void Build()
    {
        GameObject root = new GameObject("HomeGymPlayerObjects");
        try
        {
            root.AddComponent<VRCPlayerObject>();

            GameObject debugPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DebugWorldPrefabPath);
            if (debugPrefab == null) throw new Exception("Missing prefab " + DebugWorldPrefabPath);
            PrefabUtility.InstantiatePrefab(debugPrefab, root.transform);

            GameObject scoresGo = new GameObject("ExerciseScores");
            scoresGo.transform.SetParent(root.transform, false);
            UdonSharpUndo.AddComponent<ExerciseScores>(scoresGo);

            GameObject trackerGo = new GameObject("ExerciseTracker");
            trackerGo.transform.SetParent(root.transform, false);
            ExcerciseTracker tracker = UdonSharpUndo.AddComponent<ExcerciseTracker>(trackerGo);

            // Values tuned in the home-gym scene, which override the script defaults.
            SerializedObject so = new SerializedObject(tracker);
            so.FindProperty("calibrationDuration").floatValue = 2f;
            so.FindProperty("positionSmoothing").floatValue = 5f;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
#endif
