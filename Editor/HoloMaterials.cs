#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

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

    // the cyan light trim: the room's baseboard, wall seams and ring apron/halo, the punch bags' band and lenses and
    // the dummy projector's lens, all with the baseboard's slow diagonal chase
    public static Material Trim()
    {
        Material m = LoadOrCreate("Trim", "HomeGym/HoloRoomStrip");
        m.SetColor("_Color", HoloRoomBuilder.Cyan);
        m.SetFloat("_Intensity", 1.8f);
        m.SetVector("_PulseAxis", new Vector3(1f, 0f, 1f).normalized);
        m.SetFloat("_PulseSpacing", 5f);
        m.SetFloat("_PulseSpeed", 5f * 0.35f);
        m.SetFloat("_PulseBoost", 1.4f);
        m.SetFloat("_Breathe", 0.15f);
        return m;
    }

    // the energy strands: the ring's ropes and the punch bags' ceiling tethers
    public static Material Rope()
    {
        Material m = LoadOrCreate("Rope", "HomeGym/HoloRope");
        m.SetColor("_Color", new Color(0.55f, 0.92f, 1f, 0.75f));
        m.SetFloat("_Core", 0.3f);
        m.SetFloat("_DashCount", 6f);
        m.SetFloat("_DashSpeed", 0.4f);
        return m;
    }

    // the soft light pool on the floor: under the dummy projector and the bag emitters, and the ring's emblem
    public static Material FloorGlow()
    {
        Material m = LoadOrCreate("FloorGlow", "HomeGym/HoloProjectorGlow");
        m.color = new Color(HoloRoomBuilder.Cyan.r, HoloRoomBuilder.Cyan.g, HoloRoomBuilder.Cyan.b, 0.5f);
        return m;
    }

    // the light cone thrown up by the dummy projector and the bag emitters
    public static Material Beam()
    {
        Material m = LoadOrCreate("Beam", "HomeGym/HoloBeam");
        m.color = new Color(HoloRoomBuilder.Cyan.r, HoloRoomBuilder.Cyan.g, HoloRoomBuilder.Cyan.b, 0.5f);
        m.SetFloat("_TopFade", 0.25f);
        return m;
    }

    // the faint see-through target volumes: the combo mode's punch zone and the slip gate's head zone
    public static Material Zone()
    {
        Material m = LoadOrCreate("Zone", "Standard");
        Color color = new Color(0.1f, 0.3f, 0.35f, 0.15f);
        m.SetFloat("_Mode", 2f);
        m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.color = color;
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.SetColor("_EmissionColor", new Color(color.r, color.g, color.b));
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
