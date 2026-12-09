#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Puts the shared AudioPool at the root of the world scene: one object named AudioPool with a pool of spatial
// AudioSources as children. The punch FX, mode selector and combo cues all find it by name at runtime.
// Rerunnable: an existing AudioPool is left alone.
public static class AudioPoolInstaller
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string ScriptPath = "Assets/Scripts/AudioPool.cs";
    private const string PunchSoundScriptPath = "Assets/Scripts/PunchSound.cs";
    private const string PunchClipPath = "Assets/Sounds/punch.mp3";
    private const int SourceCount = 8;

    [MenuItem("Tools/Audio/Install Audio Pool")]
    public static void Install()
    {
        EnsureProgramAsset(typeof(AudioPool), ScriptPath);
        EnsureProgramAsset(typeof(PunchSound), PunchSoundScriptPath);
        // a program asset made just now has no compiled program yet, and adding its component would fail
        UdonSharpCompilerV1.CompileSync();

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == AudioPool.ObjectName) return;
        }

        GameObject root = new GameObject(AudioPool.ObjectName);
        AudioPool pool = UdonSharpUndo.AddComponent<AudioPool>(root);
        // slot 0 is the punch hit sound, the only place its clip is assigned
        AudioClip punch = AssetDatabase.LoadAssetAtPath<AudioClip>(PunchClipPath);
        if (punch == null) throw new Exception("Missing " + PunchClipPath);
        var poolSo = new SerializedObject(pool);
        SerializedProperty clips = poolSo.FindProperty("clips");
        clips.arraySize = 1;
        clips.GetArrayElementAtIndex(0).objectReferenceValue = punch;
        poolSo.ApplyModifiedProperties();
        UdonSharpEditorUtility.CopyProxyToUdon(pool);
        PunchSound punchSound = UdonSharpUndo.AddComponent<PunchSound>(root);
        punchSound.pool = pool;
        punchSound.clipIndex = 0;
        UdonSharpEditorUtility.CopyProxyToUdon(punchSound);
        for (int i = 0; i < SourceCount; i++)
        {
            GameObject child = new GameObject("Source" + i);
            child.transform.SetParent(root.transform, false);
            AudioSource audio = child.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = false;
            audio.spatialBlend = 1f;
            audio.dopplerLevel = 0f;
            audio.minDistance = 1f;
            audio.maxDistance = 15f;
            audio.rolloffMode = AudioRolloffMode.Logarithmic;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static void EnsureProgramAsset(Type type, string scriptPath)
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(type) != null) return;
        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
        if (script == null) throw new Exception("Missing script " + scriptPath);
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = script;
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
        AssetDatabase.Refresh();
    }
}
#endif
