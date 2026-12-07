#if UNITY_EDITOR
using System;
using System.IO;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Restyles the punch bag prefab (Assets/Scenes/PunchBag.prefab) for the holo room:
//  - the bag is drawn with HomeGym/HoloBag (dark glossy shell, glowing seams, climbing scan band, hit ripple) and
//    its top band becomes a light strip
//  - the bag, which floats 0.26 m off the floor, is held by light: a floor emitter throwing a beam up into its base,
//    and hard-light tethers from its top to an anchor in the ceiling
//  - PunchBagFx gets the bag's renderer so each punch ripples across the shell
// The bag's collider, PunchTarget and hit FX are left alone. Rerunnable: the HoloRig child is rebuilt each time.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod PunchBagHoloInstaller.BuildFromCommandLine -logFile /tmp/bag-holo.log
public static class PunchBagHoloInstaller
{
    private const string PrefabPath = "Assets/Scenes/PunchBag.prefab";
    private const string MaterialDir = "Assets/Materials/HoloBag";
    private const string BeamMeshPath = "Assets/Materials/StationProjector/HoloBeam.asset";
    private const string BagName = "punchbag";
    private const string RigName = "HoloRig";

    // the bag model, in prefab space: an octagon 0.41 m across hanging from 0.26 m to 1.71 m
    private const float BagRadius = 0.207f;
    private const float BagBottom = 0.26f;
    private const float BagTop = 1.71f;
    // the beam mesh StationLayout makes: radius 0.06 at the bottom, 0.24 at the top, 0.94 tall
    private const float BeamMeshTopRadius = 0.24f;
    private const float BeamMeshHeight = 0.94f;

    private static readonly Color Cyan = new Color(0.2f, 0.85f, 1f, 1f);

    [MenuItem("Tools/Punch Bag/Holo Restyle")]
    public static void InstallMenu() => Install();

    public static void BuildFromCommandLine()
    {
        try
        {
            Install();
            Debug.Log("[PunchBagHoloInstaller] Install finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[PunchBagHoloInstaller] Install failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    public static void Install()
    {
        Directory.CreateDirectory(MaterialDir);
        Material shell = LoadOrCreate("BagShell", "HomeGym/HoloBag");
        shell.SetColor("_Color", new Color(0.03f, 0.04f, 0.06f));
        shell.SetColor("_HoloColor", Cyan);
        Material band = LoadOrCreate("BagBand", "HomeGym/HoloRoomStrip");
        band.SetColor("_Color", Cyan);
        band.SetFloat("_Intensity", 2f);
        band.SetVector("_PulseAxis", Vector3.up);
        band.SetFloat("_PulseBoost", 0f);
        Material metal = LoadOrCreate("BagMetal", "Standard");
        metal.color = new Color(0.08f, 0.09f, 0.11f);
        metal.SetFloat("_Metallic", 0.85f);
        metal.SetFloat("_Glossiness", 0.65f);
        Material lens = LoadOrCreate("BagLens", "HomeGym/HoloRoomStrip");
        lens.SetColor("_Color", Cyan);
        lens.SetFloat("_Intensity", 2.5f);
        lens.SetFloat("_PulseBoost", 0f);
        Material beam = LoadOrCreate("BagBeam", "HomeGym/HoloBeam");
        beam.color = new Color(Cyan.r, Cyan.g, Cyan.b, 0.55f);
        beam.SetFloat("_TopFade", 0.15f);
        Material glow = LoadOrCreate("BagFloorGlow", "HomeGym/HoloProjectorGlow");
        glow.color = new Color(Cyan.r, Cyan.g, Cyan.b, 0.5f);
        Material tether = LoadOrCreate("BagTether", "HomeGym/HoloRope");
        tether.SetColor("_Color", new Color(0.55f, 0.92f, 1f, 0.7f));
        tether.SetFloat("_Core", 0.3f);
        tether.SetFloat("_DashCount", 4f);
        tether.SetFloat("_DashSpeed", -0.6f);
        Mesh beamMesh = AssetDatabase.LoadAssetAtPath<Mesh>(BeamMeshPath);
        if (beamMesh == null) throw new Exception("Missing " + BeamMeshPath + " (build the training station first)");
        AssetDatabase.SaveAssets();

        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Transform bag = root.transform.Find(BagName);
            if (bag == null) throw new Exception("PunchBag prefab has no " + BagName + " child");
            MeshRenderer bagRenderer = bag.GetComponent<MeshRenderer>();
            if (bagRenderer == null) throw new Exception(BagName + " has no MeshRenderer");
            // slot 0 is the leather body, slot 1 the dark band round the top
            Material[] mats = bagRenderer.sharedMaterials;
            mats[0] = shell;
            if (mats.Length > 1) mats[1] = band;
            bagRenderer.sharedMaterials = mats;

            Transform old = root.transform.Find(RigName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            Transform rig = new GameObject(RigName).transform;
            rig.SetParent(root.transform, false);
            // the bag's long axis, in prefab space
            Vector3 axis = root.transform.InverseTransformPoint(bag.position);
            rig.localPosition = new Vector3(axis.x, 0f, axis.z);

            Emitter(rig, metal, lens, beam, glow, beamMesh);
            Tethers(rig, metal, lens, tether);

            PunchBagFx fx = root.GetComponentInChildren<PunchBagFx>(true);
            if (fx == null) throw new Exception("PunchBag prefab has no PunchBagFx (run Tools/Punch Bag/Install Hit FX first)");
            fx.bagRenderer = bagRenderer;
            UdonSharpEditorUtility.CopyProxyToUdon(fx);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.SaveAssets();
    }

    // a floor projector under the bag throwing a beam up into its base
    private static void Emitter(Transform rig, Material metal, Material lens, Material beam, Material glow, Mesh beamMesh)
    {
        Transform emitter = new GameObject("Emitter").transform;
        emitter.SetParent(rig, false);
        Part(PrimitiveType.Cylinder, "Housing", emitter, new Vector3(0f, 0.02f, 0f), new Vector3(0.34f, 0.02f, 0.34f), metal, true);
        Part(PrimitiveType.Cylinder, "Lens", emitter, new Vector3(0f, 0.042f, 0f), new Vector3(0.16f, 0.002f, 0.16f), lens, false);
        GameObject pool = Part(PrimitiveType.Quad, "FloorGlow", emitter, new Vector3(0f, 0.003f, 0f), new Vector3(1.1f, 1.1f, 1f), glow, false);
        pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        const float beamBottom = 0.044f;
        GameObject beamGo = new GameObject("Beam");
        beamGo.transform.SetParent(emitter, false);
        beamGo.transform.localPosition = new Vector3(0f, beamBottom, 0f);
        float widen = BagRadius * 0.9f / BeamMeshTopRadius;
        beamGo.transform.localScale = new Vector3(widen, (BagBottom - beamBottom) / BeamMeshHeight, widen);
        beamGo.AddComponent<MeshFilter>().sharedMesh = beamMesh;
        MeshRenderer r = beamGo.AddComponent<MeshRenderer>();
        r.sharedMaterial = beam;
        Unlit(r);
    }

    // four light strands from the top of the bag converging on an anchor in the ceiling
    private static void Tethers(Transform rig, Material metal, Material lens, Material tether)
    {
        Transform tethers = new GameObject("Tethers").transform;
        tethers.SetParent(rig, false);
        float ceiling = HoloRoomBuilder.Height;
        Part(PrimitiveType.Cylinder, "Anchor", tethers, new Vector3(0f, ceiling - 0.03f, 0f), new Vector3(0.22f, 0.03f, 0.22f), metal, true);
        Part(PrimitiveType.Cylinder, "AnchorLens", tethers, new Vector3(0f, ceiling - 0.062f, 0f), new Vector3(0.12f, 0.002f, 0.12f), lens, false);

        Vector3 top = new Vector3(0f, ceiling - 0.06f, 0f);
        const float strandRadius = 0.012f;
        for (int i = 0; i < 4; i++)
        {
            float a = (i * 90f + 22.5f) * Mathf.Deg2Rad;
            Vector3 bottom = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * BagRadius * 0.7f + Vector3.up * BagTop;
            Vector3 span = top - bottom;
            GameObject strand = Part(PrimitiveType.Cylinder, "Strand" + i, tethers, (top + bottom) * 0.5f,
                new Vector3(strandRadius * 2f, span.magnitude * 0.5f, strandRadius * 2f), tether, false);
            strand.transform.localRotation = Quaternion.FromToRotation(Vector3.up, span.normalized);
        }
    }

    private static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool lit)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        if (!lit) Unlit(r);
        return go;
    }

    private static void Unlit(Renderer r)
    {
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private static Material LoadOrCreate(string name, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        string path = $"{MaterialDir}/{name}.mat";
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
