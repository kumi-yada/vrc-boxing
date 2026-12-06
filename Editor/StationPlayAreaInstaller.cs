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
        floorT.localScale = new Vector3(AreaSize.x, 0.004f, AreaSize.y);
        Renderer floorRenderer = floorT.GetComponent<Renderer>();
        floorRenderer.sharedMaterial = FloorMaterial();
        floorRenderer.shadowCastingMode = ShadowCastingMode.Off;
        floorRenderer.receiveShadows = false;

        area.size = AreaSize;
        area.floorMarker = floorRenderer;
        area.audioSource = audio;
        area.calibrateStartClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        area.calibrateRetryClip = area.calibrateStartClip;
        area.calibrateDoneClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        UdonSharpEditorUtility.CopyProxyToUdon(area);
        return area;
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
