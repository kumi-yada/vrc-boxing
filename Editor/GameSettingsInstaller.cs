#if UNITY_EDITOR
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// Adds the scene's "Settings" object (GameSettings) if it isn't there yet. SfxSource and AudioPool read the player's
// SFX volume from it, and the hand menu changes it there.
public static class GameSettingsInstaller
{
    [MenuItem("Tools/Audio/Add Settings Object")]
    public static void Install()
    {
        GameObject existing = GameObject.Find(GameSettings.ObjectName);
        if (existing != null && existing.GetComponent<GameSettings>() != null)
        {
            Selection.activeGameObject = existing;
            return;
        }
        GameObject go = new GameObject(GameSettings.ObjectName);
        UdonSharpUndo.AddComponent<GameSettings>(go);
        Undo.RegisterCreatedObjectUndo(go, "Add Settings Object");
        Selection.activeGameObject = go;
    }
}
#endif
