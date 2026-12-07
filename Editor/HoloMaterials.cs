#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

// Materials shared across the holo room, the punch bags and the training station. Parts that only differed by a few
// tuning values use one material each here, so the scene keeps fewer materials (and batches better).
public static class HoloMaterials
{
    private const string Dir = "Assets/Materials";

    // the dark gunmetal for every solid surface: the room's floor, walls and ceiling, kick plates and pylon bases,
    // the stance mat, the dummy projector's housing and the punch bags' emitters and anchors
    public static Material Metal()
    {
        Material m = LoadOrCreate("Metal", "Standard");
        m.color = new Color(0.07f, 0.085f, 0.11f);
        m.SetFloat("_Metallic", 0.55f);
        m.SetFloat("_Glossiness", 0.6f);
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        return m;
    }

    private static Material LoadOrCreate(string name, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        string path = $"{Dir}/{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }
}
#endif
