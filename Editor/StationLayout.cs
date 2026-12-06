#if UNITY_EDITOR
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Placement and sizing shared by the Reaction, Combo and Slip Gate stations, so the three booths read as one set.
// Station space: the player stands on the stance mat at the origin facing +z, the dummy faces back along -z.
public static class StationLayout
{
    public const float StanceMatDiameter = 1.2f;

    // centred above and just behind the dummy, tilted down toward the player; a station needs about 1.4 m of
    // free floor in front of the player for the dummy and the board
    public static readonly Vector3 BoardPosition = new Vector3(0f, 2.35f, 1.3f);
    public static readonly Quaternion BoardRotation = Quaternion.Euler(-15f, 0f, 0f);
    public static readonly Vector2 BoardSize = new Vector2(300f, 200f);
    public const float BoardScale = 0.0045f;
    public const float BoardBodySize = 14f;

    public static readonly Vector3 StartButtonPosition = new Vector3(0.85f, 1.2f, 0.45f);
    public static readonly Vector2 StartButtonSize = new Vector2(100f, 44f);
    public const float StartButtonScale = 0.003f;

    private const string HoloMaterialPath = "Assets/Materials/StationHolo.mat";
    private const string StanceMatMaterialPath = "Assets/Materials/StationStanceMat.mat";
    private static readonly Color StanceMatColor = new Color(0.06f, 0.06f, 0.1f);
    public static readonly Color HoloColor = new Color(0.2f, 0.85f, 1f, 0.35f);

    // the see-through cyan look every station's dummy is drawn with
    public static Material HoloMaterial()
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(HoloMaterialPath);
        if (m == null)
        {
            m = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(m, HoloMaterialPath);
        }
        m.SetFloat("_Mode", 2f);
        m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.color = HoloColor;
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.SetColor("_EmissionColor", new Color(HoloColor.r, HoloColor.g, HoloColor.b) * 0.8f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // matte on purpose: any glow made the mat read as a pressable pad
    public static GameObject StanceMat(Transform parent)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(StanceMatMaterialPath);
        if (m == null)
        {
            m = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(m, StanceMatMaterialPath);
        }
        m.color = StanceMatColor;
        m.SetFloat("_Glossiness", 0.1f);
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        EditorUtility.SetDirty(m);

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = "StanceMat";
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 0.005f, 0f);
        go.transform.localScale = new Vector3(StanceMatDiameter, 0.005f, StanceMatDiameter);
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        return go;
    }

    public static Renderer[] ApplyHolo(GameObject model)
    {
        Material holo = HoloMaterial();
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer r in renderers)
        {
            r.sharedMaterials = Enumerable.Repeat(holo, r.sharedMaterials.Length).ToArray();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        return renderers;
    }

    public static RectTransform Board(HoloUi.HoloKit kit, Transform parent, string name, string title, string footer, out TextMeshProUGUI body)
    {
        return HoloUi.Board(kit, parent, name, BoardPosition, BoardRotation, BoardSize, BoardScale, title, footer, BoardBodySize, out body);
    }

    public static GameObject StartButton(HoloUi.HoloKit kit, Transform parent, string name, Color accent, out Image fill, out Image frame)
    {
        return HoloUi.PunchButton(kit, parent, name, StartButtonPosition, HoloUi.Facing(StartButtonPosition, Vector3.zero),
            StartButtonSize, StartButtonScale, "START", accent, out fill, out frame);
    }
}
#endif
