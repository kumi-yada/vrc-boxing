#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Adds the shared StationPlayArea to the Reaction, Combo and Slip Gate station
// prefabs and lines their punch targets and spar arms up with the shared heights.
// Rerunnable: an existing PlayArea child is reconfigured, not duplicated. The
// station builders call Install too, so a rebuilt prefab comes out the same.
public static class StationPlayAreaInstaller
{
    private const string ReactionPrefab = "Assets/Scenes/ReactionStation.prefab";
    private const string ComboPrefab = "Assets/Scenes/ComboStation.prefab";
    private const string SlipGatePrefab = "Assets/Scenes/SlipGateStation.prefab";
    private const string MaterialPath = "Assets/Materials/StationPlayArea.mat";

    public static readonly Vector2 ReactionAreaSize = new Vector2(1.2f, 1.0f);
    public static readonly Vector2 ComboAreaSize = new Vector2(1.2f, 1.2f);
    public static readonly Vector3 SlipGateAreaCenter = new Vector3(0f, 0f, 1f);
    public static readonly Vector2 SlipGateAreaSize = new Vector2(2f, 4f);

    // straights come from punch height, hooks swing in from eye level
    public const float SlipGateCenterArmHeight = StationPlayArea.PUNCH_HEIGHT;
    public const float SlipGateSideArmHeight = StationPlayArea.PLAY_EYE_HEIGHT;

    [MenuItem("Tools/Stations/Install Play Areas")]
    public static void InstallAll()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(StationPlayArea)) == null)
            throw new Exception("StationPlayArea has no U# program asset yet; let the scripts compile and retry");

        EditPrefab(ReactionPrefab, root =>
        {
            ReactionStationManager m = root.GetComponent<ReactionStationManager>();
            m.playArea = Install(root.transform, Vector3.zero, ReactionAreaSize);
            AlignReactionPads(m);
            UdonSharpEditorUtility.CopyProxyToUdon(m);
        });
        EditPrefab(ComboPrefab, root =>
        {
            ComboStationManager m = root.GetComponent<ComboStationManager>();
            m.playArea = Install(root.transform, Vector3.zero, ComboAreaSize);
            if (m.zone != null) SetHeightAboveRoot(root.transform, m.zone.transform, StationPlayArea.PUNCH_HEIGHT);
            Transform label = root.transform.Find("RestartLabel");
            if (label != null) label.GetComponent<TMP_Text>().text = "START";
            UdonSharpEditorUtility.CopyProxyToUdon(m);
        });
        EditPrefab(SlipGatePrefab, root =>
        {
            SlipGateManager m = root.GetComponent<SlipGateManager>();
            m.playArea = Install(root.transform, SlipGateAreaCenter, SlipGateAreaSize);
            AlignArm(root.transform, m.centerArm, SlipGateCenterArmHeight);
            AlignArm(root.transform, m.leftArm, SlipGateSideArmHeight);
            AlignArm(root.transform, m.rightArm, SlipGateSideArmHeight);
            UdonSharpEditorUtility.CopyProxyToUdon(m);
        });
        AssetDatabase.SaveAssets();
        Debug.Log("[StationPlayAreaInstaller] Play areas installed on all three stations.");
    }

    public static StationPlayArea Install(Transform stationRoot, Vector3 center, Vector2 size)
    {
        Transform areaT = stationRoot.Find("PlayArea");
        if (areaT == null)
        {
            areaT = new GameObject("PlayArea").transform;
            areaT.SetParent(stationRoot, false);
        }
        areaT.localPosition = center;
        areaT.localRotation = Quaternion.identity;
        areaT.localScale = Vector3.one;

        StationPlayArea area = areaT.GetComponent<StationPlayArea>();
        if (area == null) area = UdonSharpUndo.AddComponent<StationPlayArea>(areaT.gameObject);

        AudioSource audio = areaT.GetComponent<AudioSource>();
        if (audio == null) audio = areaT.gameObject.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 1f;
        audio.minDistance = 1.5f;
        audio.maxDistance = 10f;
        audio.rolloffMode = AudioRolloffMode.Linear;

        Transform floorT = areaT.Find("Floor");
        if (floorT == null)
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Floor";
            UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
            floorT = floor.transform;
            floorT.SetParent(areaT, false);
        }
        floorT.localPosition = new Vector3(0f, 0.03f, 0f);
        floorT.localRotation = Quaternion.identity;
        floorT.localScale = new Vector3(size.x, 0.004f, size.y);
        Renderer floorRenderer = floorT.GetComponent<Renderer>();
        floorRenderer.sharedMaterial = FloorMaterial();
        floorRenderer.shadowCastingMode = ShadowCastingMode.Off;
        floorRenderer.receiveShadows = false;

        area.size = size;
        area.floorMarker = floorRenderer;
        area.audioSource = audio;
        area.calibrateStartClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        area.calibrateRetryClip = area.calibrateStartClip;
        area.calibrateDoneClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        UdonSharpEditorUtility.CopyProxyToUdon(area);
        return area;
    }

    private static void AlignReactionPads(ReactionStationManager m)
    {
        if (m.startPad == null) return;
        // the start pad is the centre of the arc, so it defines the arc's height
        float delta = StationPlayArea.PUNCH_HEIGHT - m.startPad.transform.localPosition.y;
        if (Mathf.Abs(delta) < 0.0001f) return;
        m.startPad.transform.localPosition += Vector3.up * delta;
        if (m.pads == null) return;
        foreach (ReactionStationPad pad in m.pads)
            if (pad != null) pad.transform.localPosition += Vector3.up * delta;
    }

    private static void AlignArm(Transform root, SlipGateArm arm, float height)
    {
        if (arm == null || arm.carriageRest == null) return;
        float delta = height - root.InverseTransformPoint(arm.carriageRest.position).y;
        if (Mathf.Abs(delta) < 0.0001f) return;
        foreach (Transform child in arm.transform) child.position += root.up * delta;
    }

    public static void SetHeightAboveRoot(Transform root, Transform t, float height)
    {
        Vector3 p = root.InverseTransformPoint(t.position);
        p.y = height;
        t.position = root.TransformPoint(p);
    }

    private static void EditPrefab(string path, Action<GameObject> edit)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static Material FloorMaterial()
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (m != null) return m;
        m = new Material(Shader.Find("Standard"));
        m.SetFloat("_Mode", 2f);
        m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.renderQueue = (int)RenderQueue.Transparent;
        m.color = new Color(0.1f, 0.6f, 0.7f, 0.12f);
        AssetDatabase.CreateAsset(m, MaterialPath);
        return m;
    }
}
#endif
