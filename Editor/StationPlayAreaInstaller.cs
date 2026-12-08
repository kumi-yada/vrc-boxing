#if UNITY_EDITOR
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Adds the StationPlayArea the training station's modes share, centred on the stance mat.
public static class StationPlayAreaInstaller
{
    private const string MaterialPath = "Assets/Materials/StationPlayArea.mat";

    public static readonly Vector2 AreaSize = new Vector2(1.2f, 1.2f);
    // height of the square above the floor; the projector is set above it so the two do not intersect
    public const float SquareHeight = 0.03f;

    public static StationPlayArea Install(Transform stationRoot)
    {
        Transform areaT = stationRoot.Find("PlayArea");
        if (areaT == null)
        {
            areaT = new GameObject("PlayArea").transform;
            areaT.SetParent(stationRoot, false);
        }
        areaT.localPosition = Vector3.zero;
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

        // a flat holo grid square; StationPlayArea tints it per state through the material colour
        Transform floorT = areaT.Find("Floor");
        if (floorT != null && floorT.GetComponent<MeshFilter>().sharedMesh.name != "Quad")
        {
            UnityEngine.Object.DestroyImmediate(floorT.gameObject);
            floorT = null;
        }
        if (floorT == null)
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            floor.name = "Floor";
            UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
            floorT = floor.transform;
            floorT.SetParent(areaT, false);
        }
        floorT.localPosition = new Vector3(0f, SquareHeight, 0f);
        floorT.localRotation = Quaternion.Euler(90f, 0f, 0f);
        floorT.localScale = new Vector3(AreaSize.x, AreaSize.y, 1f);
        Renderer floorRenderer = floorT.GetComponent<Renderer>();
        floorRenderer.sharedMaterial = FloorMaterial(area.idleColor);
        floorRenderer.shadowCastingMode = ShadowCastingMode.Off;
        floorRenderer.receiveShadows = false;
        floorRenderer.lightProbeUsage = LightProbeUsage.Off;
        floorRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        area.size = AreaSize;
        area.floorMarker = floorRenderer;
        area.audioSource = audio;
        area.calibrateLoopClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/データ表示1.mp3");
        area.calibrateRetryClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/ビープ音3.mp3");
        area.gameStartClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        area.gameEndClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合終了のゴング.mp3");
        UdonSharpEditorUtility.CopyProxyToUdon(area);
        return area;
    }

    // the state colours keep low alphas (0.06 to 0.3), so _Gain lifts them into a readable grid
    private static Material FloorMaterial(Color idle)
    {
        Shader shader = Shader.Find("HomeGym/HoloRoomGrid");
        if (shader == null) throw new System.Exception("Missing shader HomeGym/HoloRoomGrid");
        Material m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, MaterialPath);
        }
        m.shader = shader;
        m.color = idle;
        m.SetFloat("_Gain", 3.5f);
        m.SetVector("_Cells", new Vector4(6f, 6f, 0f, 0f));
        m.SetFloat("_MajorEvery", 3f);
        m.SetFloat("_LineWidth", 0.03f);
        m.SetFloat("_GridAlpha", 0.25f);
        m.SetFloat("_FrameWidth", 0.012f);
        m.SetFloat("_FrameAlpha", 1.2f);
        m.SetFloat("_ScanSpeed", 0.25f);
        m.SetFloat("_ScanAlpha", 0.5f);
        m.SetFloat("_WaveAlpha", 0f);
        m.SetFloat("_EdgeFade", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }
}
#endif
