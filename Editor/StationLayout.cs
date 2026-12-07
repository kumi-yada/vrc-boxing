#if UNITY_EDITOR
using System.IO;
using System.Linq;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Placement and sizing shared by the Reaction, Combo and Slip Gate modes of the training station.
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

    // While no game is running the dummy is hidden and punch pads stand where it does, their faces on the dummy's
    // face plane so they sit at the same straight-punch reach, all at head height: first the big START pad, then in
    // its place the mode pads in a row (StationModeSelector ignores the mode pads for a moment after they appear, so
    // the punch that hit START can't carry on into the middle one).
    public const float ModePadDiameter = 0.2f;
    public const float ModePadSpacing = 0.3f;
    public const float ModePadHeight = StationPlayArea.PLAY_EYE_HEIGHT - 0.1f;
    public const float StartPadDiameter = 0.28f;
    public const float StartPadHeight = ModePadHeight;
    // the head bone sits about a head's depth behind the face
    private const float FaceInFrontOfHeadBone = 0.1f;
    private const float PadDepth = 0.12f;

    // drawn like the slip gate dummy's gloves: see-through with a near-solid rim and scan bands, so the pads read
    // as projected by the same holo projector as the dummy they stand in for
    public static readonly Color StartPadHolo = new Color(0.15f, 0.6f, 0.35f, 1f);
    public static readonly Color ModePadHolo = new Color(0.1f, 0.45f, 0.55f, 1f);
    // the strike disc is filled in darker so the label on it stays readable
    private static readonly Color StrikeHolo = new Color(0.02f, 0.1f, 0.13f, 1f);

    private const string HoloMaterialPath = "Assets/Materials/StationHolo.mat";
    private const string StanceMatMaterialPath = "Assets/Materials/StationStanceMat.mat";
    private const string MetalMaterialPath = "Assets/Materials/Metal.mat";
    private const string ProjectorDir = "Assets/Materials/StationProjector";
    private const string PadDir = "Assets/Materials/StationPads";
    private const string StanceDir = "Assets/Materials/StationStance";
    private const string BeamMeshPath = ProjectorDir + "/HoloBeam.asset";
    private static readonly Color StanceMatColor = new Color(0.04f, 0.045f, 0.065f);
    public static readonly Color HoloColor = new Color(0.2f, 0.85f, 1f, 0.35f);

    // the dark gunmetal shared by every metal trim: the room's kick plates and ring pylon bases, the stance mat's bevel,
    // the dummy projector's housing and the punch bags' emitters and anchors
    public static Material Metal()
    {
        Material m = StanceMaterial(MetalMaterialPath, "Standard");
        m.color = new Color(0.08f, 0.09f, 0.11f);
        m.SetFloat("_Metallic", 0.85f);
        m.SetFloat("_Glossiness", 0.65f);
        m.DisableKeyword("_EMISSION");
        m.enableInstancing = true;
        return m;
    }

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

    // A dark gunmetal disc in the holo room's style. The face stays matte on purpose (any glow there made the mat read
    // as a pressable pad), so the holo look lives on its edge only: a metal bevel ring, a thin dim light ring round the
    // rim and faint dial ticks marking the eight directions.
    public static GameObject StanceMat(Transform parent)
    {
        Material face = StanceMaterial(StanceMatMaterialPath, "Standard");
        face.color = StanceMatColor;
        face.SetFloat("_Metallic", 0.35f);
        face.SetFloat("_Glossiness", 0.2f);
        face.DisableKeyword("_EMISSION");
        face.SetColor("_EmissionColor", Color.black);
        Material bevel = Metal();
        Material edge = StanceMaterial(StanceDir + "/StanceEdge.mat", "HomeGym/HoloRoomStrip");
        edge.SetColor("_Color", new Color(HoloColor.r, HoloColor.g, HoloColor.b));
        edge.SetFloat("_Intensity", 0.7f);
        edge.SetVector("_PulseAxis", Vector3.right);
        edge.SetFloat("_PulseBoost", 0f);
        edge.SetFloat("_Breathe", 0.2f);
        Material tick = StanceMaterial(StanceDir + "/StanceTick.mat", "HomeGym/HoloRoomStrip");
        tick.SetColor("_Color", new Color(HoloColor.r, HoloColor.g, HoloColor.b));
        tick.SetFloat("_Intensity", 0.35f);
        tick.SetFloat("_PulseBoost", 0f);
        tick.SetFloat("_Breathe", 0f);

        GameObject go = new GameObject("StanceMat");
        go.transform.SetParent(parent, false);
        Transform t = go.transform;
        float d = StanceMatDiameter;
        // cylinder primitives are 2 tall, so a y scale of h/2 makes them h thick
        MatPart(PrimitiveType.Cylinder, "Bevel", t, new Vector3(0f, 0.006f, 0f), new Vector3(d + 0.06f, 0.006f, d + 0.06f), bevel, true);
        MatPart(PrimitiveType.Cylinder, "Edge", t, new Vector3(0f, 0.0125f, 0f), new Vector3(d + 0.015f, 0.0005f, d + 0.015f), edge, false);
        MatPart(PrimitiveType.Cylinder, "Face", t, new Vector3(0f, 0.0135f, 0f), new Vector3(d - 0.01f, 0.0005f, d - 0.01f), face, true);
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f;
            float len = i % 2 == 0 ? 0.08f : 0.045f;
            GameObject mark = MatPart(PrimitiveType.Cube, "Tick" + i, t, Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0.0142f, d * 0.5f - 0.02f - len * 0.5f),
                new Vector3(0.008f, 0.001f, len), tick, false);
            mark.transform.localRotation = Quaternion.Euler(0f, a, 0f);
        }
        return go;
    }

    private static GameObject MatPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool lit)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = lit;
        return go;
    }

    private static Material StanceMaterial(string path, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new System.Exception("Missing shader " + shaderName);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        EditorUtility.SetDirty(m);
        return m;
    }

    // every mode's dummy stands on the same spot, so one floor projector under it casts them all up
    public static void HoloProjector(Transform stationRoot)
    {
        DummyModel.StationPlacement(out float scale, out _, out Vector3 rootPos);
        Projector(stationRoot, stationRoot.TransformPoint(rootPos), scale);
    }

    public static Renderer[] HoloDummy(GameObject model)
    {
        Material holo = HoloMaterial();
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(false);
        foreach (Renderer r in renderers)
        {
            r.sharedMaterials = Enumerable.Repeat(holo, r.sharedMaterials.Length).ToArray();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        return renderers;
    }

    // sizes are in dummy-model units, where the torso's lowest edge sits at about 0.93 and the hips are ~0.45 wide
    private static void Projector(Transform parent, Vector3 floor, float unit)
    {
        Directory.CreateDirectory(ProjectorDir);
        Material housing = Metal();
        Material lens = ProjectorMaterial("Lens", "Standard");
        lens.color = new Color(0.1f, 0.3f, 0.35f);
        lens.EnableKeyword("_EMISSION");
        lens.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        lens.SetColor("_EmissionColor", new Color(HoloColor.r, HoloColor.g, HoloColor.b) * 2.5f);
        Material beam = ProjectorMaterial("Beam", "HomeGym/HoloBeam");
        beam.color = new Color(HoloColor.r, HoloColor.g, HoloColor.b, 0.5f);
        Material glow = ProjectorMaterial("FloorGlow", "HomeGym/HoloProjectorGlow");
        glow.color = new Color(HoloColor.r, HoloColor.g, HoloColor.b, 0.6f);

        GameObject root = new GameObject("HoloProjector");
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(floor, Quaternion.identity);
        root.transform.localScale = Vector3.one * unit / root.transform.parent.lossyScale.y;
        Transform t = root.transform;

        ProjectorPart(PrimitiveType.Cylinder, "Housing", t, new Vector3(0f, 0.018f, 0f), new Vector3(0.4f, 0.018f, 0.4f), housing, true);
        ProjectorPart(PrimitiveType.Cylinder, "Collar", t, new Vector3(0f, 0.045f, 0f), new Vector3(0.24f, 0.012f, 0.24f), housing, true);
        ProjectorPart(PrimitiveType.Cylinder, "Lens", t, new Vector3(0f, 0.058f, 0f), new Vector3(0.15f, 0.002f, 0.15f), lens, false);
        GameObject glowGo = ProjectorPart(PrimitiveType.Quad, "FloorGlow", t, new Vector3(0f, 0.003f, 0f), new Vector3(1.1f, 1.1f, 1f), glow, false);
        glowGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        const float beamBottom = 0.06f;
        GameObject beamGo = new GameObject("Beam");
        beamGo.transform.SetParent(t, false);
        beamGo.transform.localPosition = new Vector3(0f, beamBottom, 0f);
        beamGo.AddComponent<MeshFilter>().sharedMesh = BeamMesh(0.06f, 0.24f, 1.0f - beamBottom);
        MeshRenderer beamRenderer = beamGo.AddComponent<MeshRenderer>();
        beamRenderer.sharedMaterial = beam;
        beamRenderer.shadowCastingMode = ShadowCastingMode.Off;
        beamRenderer.receiveShadows = false;
    }

    private static GameObject ProjectorPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool castShadows)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = castShadows;
        return go;
    }

    private static Material ProjectorMaterial(string name, string shader)
    {
        string path = $"{ProjectorDir}/Projector{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = Shader.Find(shader);
        EditorUtility.SetDirty(m);
        return m;
    }

    // open truncated cone, uv.y 0 at the emitter and 1 at the top as HoloBeam expects
    private static Mesh BeamMesh(float bottomRadius, float topRadius, float height)
    {
        const int sides = 48;
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(BeamMeshPath);
        if (mesh == null)
        {
            mesh = new Mesh { name = "HoloBeam" };
            AssetDatabase.CreateAsset(mesh, BeamMeshPath);
        }
        mesh.Clear();

        var vertices = new Vector3[(sides + 1) * 2];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[sides * 6];
        float slope = (bottomRadius - topRadius) / height;
        for (int i = 0; i <= sides; i++)
        {
            float u = (float)i / sides;
            float a = u * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 n = new Vector3(dir.x, slope, dir.z).normalized;
            vertices[i * 2] = dir * bottomRadius;
            vertices[i * 2 + 1] = dir * topRadius + Vector3.up * height;
            normals[i * 2] = n;
            normals[i * 2 + 1] = n;
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
            if (i == sides) continue;
            int b = i * 2;
            int k = i * 6;
            triangles[k] = b;
            triangles[k + 1] = b + 1;
            triangles[k + 2] = b + 2;
            triangles[k + 3] = b + 2;
            triangles[k + 4] = b + 1;
            triangles[k + 5] = b + 3;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    public static RectTransform Board(HoloUi.HoloKit kit, Transform parent, string name, string title, string footer, out TextMeshProUGUI body)
    {
        return HoloUi.Board(kit, parent, name, BoardPosition, BoardRotation, BoardSize, BoardScale, title, footer, BoardBodySize, out body);
    }

    public static GameObject StartPad(HoloUi.HoloKit kit, Transform parent, string name, Color accent, out Image fill, out Image frame)
    {
        Vector3 position = new Vector3(0f, StartPadHeight, PadFaceZ());
        return PunchPad(kit, parent, name, position, StartPadDiameter, "START", PadMaterial("StartHolo", StartPadHolo, 0.3f), accent, out fill, out frame);
    }

    public static GameObject ModePad(HoloUi.HoloKit kit, Transform parent, int index, int count, string label, out Image fill, out Image frame)
    {
        Vector3 position = new Vector3((index - (count - 1) * 0.5f) * ModePadSpacing, ModePadHeight, PadFaceZ());
        return PunchPad(kit, parent, "Mode" + label, position, ModePadDiameter, label, PadMaterial("ModeHolo", ModePadHolo, 0.3f), HoloUi.Cyan, out fill, out frame);
    }

    // z of the pads' faces: on the dummy's face, so a pad is exactly as far away as the dummy it stands in for
    public static float PadFaceZ()
    {
        return DummyModel.StationHeadPosition().z - FaceInFrontOfHeadBone;
    }

    // A holographic focus mitt facing the player at the station origin: the plain root carries the trigger collider and
    // scripts, the "Pad" child (cushion, strike disc, glow ring, label, halo) is what PunchPadBounce knocks back.
    // fill is the halo glowing around the rim, frame the ring on the strike disc; both are tinted for state.
    public static GameObject PunchPad(HoloUi.HoloKit kit, Transform parent, string name, Vector3 position, float diameter,
        string label, Material cushion, Color accent, out Image fill, out Image frame)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = position;
        root.transform.localRotation = HoloUi.Facing(position, Vector3.zero);

        // deep enough that a fast fist can't pass through between two physics frames
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(diameter, diameter, 0.16f);
        box.center = new Vector3(0f, 0f, 0.04f);

        GameObject visual = new GameObject("Pad");
        visual.transform.SetParent(root.transform, false);

        // a flattened ball for the padded cushion, its front at z = 0, with a flat strike disc pressed into the dome
        const float strikeRatio = 0.62f;
        const float strikeFront = -0.01f;
        float domeAtStrikeEdge = PadDepth * 0.5f * (1f - Mathf.Sqrt(1f - strikeRatio * strikeRatio));
        float strikeBack = domeAtStrikeEdge + 0.006f;
        PadPart(PrimitiveType.Sphere, "Cushion", visual.transform, new Vector3(0f, 0f, PadDepth * 0.5f),
            new Vector3(diameter, diameter, PadDepth), cushion);
        GameObject strike = PadPart(PrimitiveType.Cylinder, "Strike", visual.transform, new Vector3(0f, 0f, (strikeFront + strikeBack) * 0.5f),
            new Vector3(diameter * strikeRatio, (strikeBack - strikeFront) * 0.5f, diameter * strikeRatio), PadMaterial("StrikeHolo", StrikeHolo, 0.85f));
        strike.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        float mm = diameter / HoloUi.Mm;
        RectTransform face = HoloUi.NewWorldCanvas("Face", visual.transform, new Vector2(mm, mm), new Vector2(0.5f, 0.5f), HoloUi.Mm);
        face.localPosition = new Vector3(0f, 0f, strikeFront - 0.0015f);

        fill = HoloUi.AddImage(HoloUi.Place(HoloUi.NewUi("Halo", face), 0f, mm * 0.5f, mm * 1.45f, mm * 1.45f), kit.Glow,
            new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.45f));
        fill.sprite = kit.Disc;
        // behind the cushion: it glows through the see-through pad and spills past its rim
        Vector3 haloPos = fill.rectTransform.localPosition;
        fill.rectTransform.localPosition = new Vector3(haloPos.x, haloPos.y, (PadDepth + 0.005f - face.localPosition.z) / HoloUi.Mm);

        frame = HoloUi.AddImage(HoloUi.Place(HoloUi.NewUi("Ring", face), 0f, mm * 0.5f, mm * 0.7f, mm * 0.7f), kit.Glow, HoloUi.WithAlpha(accent, 0.7f));
        frame.sprite = kit.Ring;

        TextMeshProUGUI text = HoloUi.AddLabel(kit, HoloUi.Place(HoloUi.NewUi("Label", face), 0f, mm * 0.5f, mm * 0.5f, mm * 0.2f),
            mm * 0.14f, HoloUi.TextColor, TextAlignmentOptions.Center);
        text.text = label;
        text.fontStyle = FontStyles.Bold;
        text.characterSpacing = 4f;
        return root;
    }

    // after the caller has put its PunchTarget on the pad: make the pad give under that target's hits
    public static void Bounce(GameObject pad, PunchTarget punch)
    {
        PunchPadBounce bounce = UdonSharpUndo.AddComponent<PunchPadBounce>(pad);
        bounce.punch = punch;
        bounce.visual = pad.transform.Find("Pad");
    }

    // what gets hidden while the pads stand in for the dummy; the reaction hit markers are left to their own script
    public static Renderer[] DummyLook(Transform dummy)
    {
        return dummy.GetComponentsInChildren<Renderer>(true).Where(r => r.name != "Marker").ToArray();
    }

    private static GameObject PadPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    // coreAlpha: how much the see-through middle fills in; the rim is near-solid either way
    private static Material PadMaterial(string name, Color color, float coreAlpha)
    {
        Shader shader = Shader.Find("HomeGym/HoloGlove");
        if (shader == null) throw new System.Exception("Missing shader HomeGym/HoloGlove");
        Directory.CreateDirectory(PadDir);
        string path = $"{PadDir}/Pad{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        m.color = color;
        m.SetFloat("_CoreAlpha", coreAlpha);
        m.SetFloat("_RimPower", 2f);
        m.SetFloat("_Brightness", 1.4f);
        // just under the canvas queue, so the ring and label on the face draw over the pad and not behind it
        m.renderQueue = (int)RenderQueue.Transparent - 1;
        EditorUtility.SetDirty(m);
        return m;
    }
}
#endif
