#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// The Reaction station prefab is hand-built, so only its HUD is generated: this swaps the HUD
// for a holo board in the shared station style. Rerunnable: the old HUD is replaced each time.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod ReactionStationHudBuilder.BuildFromCommandLine -logFile /tmp/reaction-hud.log
public static class ReactionStationHudBuilder
{
    private const string PrefabPath = "Assets/Scenes/ReactionStation.prefab";
    private static readonly Vector3 HudPosition = new Vector3(0f, 1.86f, 0.72f);

    [MenuItem("Tools/Reaction Station/Build HUD")]
    public static void Build()
    {
        HoloUi.HoloKit kit = HoloUi.LoadKit();
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            ReactionStationManager manager = root.GetComponent<ReactionStationManager>();
            if (manager == null) throw new Exception(PrefabPath + " has no ReactionStationManager");
            Transform old = root.transform.Find("HUD");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

            HoloUi.Board(kit, root.transform, "HUD", HudPosition, Quaternion.identity,
                new Vector2(260f, 110f), 0.0028f, "REACTION", "STATION 01 // REFLEX LINK", 12f, out TextMeshProUGUI text);
            text.text = "PUNCH START";
            manager.hud = text;
            UdonSharpEditorUtility.CopyProxyToUdon(manager);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            Build();
            AssetDatabase.SaveAssets();
            Debug.Log("[ReactionStationHudBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[ReactionStationHudBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }
}
#endif
