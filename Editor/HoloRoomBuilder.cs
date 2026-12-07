#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Generates the holographic boxing room (Assets/Scenes/HoloRoom.prefab) that replaces the plain room model:
//  - a dark gunmetal shell (floor, walls, ceiling, with colliders) on the old room's 12 x 7.3 x 3.05 m footprint, so
//    the training station, punch bags and workout area keep their places
//  - wall panelling split by glowing seams, a chasing light strip along the floor and ceiling edges, holo grid panels
//    on the long walls and a title board on the north wall
//  - a holo grid over the whole floor with a scan wave rippling out of the ring
//  - a hard-light boxing ring under the north wall's title board, with a WORK IN PROGRESS notice standing in it: grid canvas, corner pylons in red / blue / neutral, energy
//    ropes and a matching light halo in the ceiling. Everything in the ring is light only (no colliders) so players
//    walk straight through it.
// Places one instance in the world scene, switches off the old room model (the punch bags under Room stay), and
// cools the scene lighting so the emissive trim reads. Also restyles the punch bags (PunchBagHoloInstaller).
// Rerunnable: the prefab is rebuilt from scratch and the scene instance keeps its overrides.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HoloRoomBuilder.BuildFromCommandLine -logFile /tmp/holo-room-build.log
public static class HoloRoomBuilder
{
    private const string PrefabPath = "Assets/Scenes/HoloRoom.prefab";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string MaterialDir = "Assets/Materials/HoloRoom";
    private const string RootName = "HoloRoom";
    // the old room model, under the scene's Room object
    private const string OldRoomParent = "Room";
    private const string OldRoomName = "room";

    // interior, matching the old room's colliders
    private const float HalfX = 6f;
    private const float HalfZ = 3.65f;
    public const float Height = 3.05f;
    private const float ShellThickness = 0.2f;

    private const float RingHalf = 1.25f;
    // pulled toward the north wall, under the HOLO BOXING board
    private static readonly Vector3 RingCentre = new Vector3(0f, 0f, 1.7f);
    private static readonly float[] RopeHeights = { 0.35f, 0.6f, 0.85f };
    private const float RopeRadius = 0.018f;
    private const float PostHeight = 0.95f;

    private const float KickHeight = 0.12f;
    private const float StripHeight = 0.025f;
    private const float CrownHeight = Height - 0.18f;
    private const float PanelWidth = 1.5f;
    private const float PanelDepth = 0.03f;

    private static readonly Color Cyan = new Color(0.2f, 0.85f, 1f, 1f);
    private static readonly Color DeepBlue = new Color(0.12f, 0.35f, 1f, 1f);
    private static readonly Color CornerRed = new Color(1f, 0.18f, 0.28f, 1f);
    private static readonly Color CornerBlue = new Color(0.2f, 0.45f, 1f, 1f);
    private static readonly Color CornerNeutral = new Color(0.85f, 0.95f, 1f, 1f);

    private class Kit
    {
        public Material Floor, Wall, Panel, Ceiling, Metal;
        public Material Baseboard, Crown, Seam, CeilingBar, Apron;
        public Material FloorGrid, WallGrid, RingCanvas, RingEmblem, Rope;
        public Material[] Corner = new Material[4];
        public Material[] CornerSolid = new Material[4];
    }

    [MenuItem("Tools/Holo Room/Build Prefab")]
    public static void BuildMenu() => Build();

    public static void BuildFromCommandLine()
    {
        try
        {
            Build();
            AssetDatabase.SaveAssets();
            Debug.Log("[HoloRoomBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[HoloRoomBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void Build()
    {
        Directory.CreateDirectory(MaterialDir);
        Kit kit = LoadKit();
        GameObject root = new GameObject(RootName);
        try
        {
            Shell(root.transform, kit);
            Walls(root.transform, kit);
            Ceiling(root.transform, kit);
            FloorGrid(root.transform, kit);
            Ring(root.transform, kit);
            Signs(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
        // the punch bags hang in this room, so they are restyled with it
        PunchBagFxInstaller.Install();
        PunchBagHoloInstaller.Install();
        PlaceInScene();
    }

    // ---------------------------------------------------------------- materials

    private static Kit LoadKit()
    {
        var kit = new Kit
        {
            Floor = Standard("Floor", new Color(0.03f, 0.035f, 0.048f), 0.6f, 0.82f),
            Wall = Standard("Wall", new Color(0.045f, 0.055f, 0.075f), 0.45f, 0.45f),
            Panel = Standard("Panel", new Color(0.07f, 0.085f, 0.11f), 0.55f, 0.6f),
            Ceiling = Standard("Ceiling", new Color(0.02f, 0.024f, 0.032f), 0.3f, 0.3f),
            Metal = Standard("Metal", new Color(0.08f, 0.09f, 0.11f), 0.85f, 0.65f),

            Baseboard = Strip("Baseboard", Cyan, 1.8f, new Vector3(1f, 0f, 1f).normalized, 5f, 1.4f),
            Crown = Strip("Crown", DeepBlue, 1.4f, new Vector3(-1f, 0f, -1f).normalized, 7f, 1f),
            Seam = Strip("Seam", Cyan, 0.9f, Vector3.up, 3.5f, 0.6f),
            CeilingBar = Strip("CeilingBar", new Color(0.75f, 0.92f, 1f), 1.6f, Vector3.right, 12f, 0f),
            Apron = Strip("Apron", Cyan, 2.2f, new Vector3(1f, 0f, 1f).normalized, 2.5f, 1.2f),

            FloorGrid = Grid("FloorGrid", new Color(Cyan.r, Cyan.g, Cyan.b, 0.45f), new Vector2(HalfX * 4f, HalfZ * 4f), 4f, 0.025f, 0.22f, 0.003f, 0.6f, 0.04f, 0.15f, 0.5f),
            WallGrid = Grid("WallGrid", new Color(Cyan.r, Cyan.g, Cyan.b, 0.4f), new Vector2(6f, 10f), 5f, 0.03f, 0.18f, 0.012f, 0.8f, 0.08f, 0.5f, 0f),
            RingCanvas = Grid("RingCanvas", new Color(Cyan.r, Cyan.g, Cyan.b, 0.55f), new Vector2(6f, 6f), 3f, 0.03f, 0.3f, 0.006f, 1.4f, 0.1f, 0.45f, 0f),
            RingEmblem = Shaded("RingEmblem", "HomeGym/HoloProjectorGlow", new Color(Cyan.r, Cyan.g, Cyan.b, 0.35f)),
            Rope = HoloTube("Rope", new Color(0.55f, 0.92f, 1f, 0.75f), 0.3f),
        };
        Color[] corners = { CornerRed, CornerNeutral, CornerBlue, CornerNeutral };
        string[] names = { "Red", "NeutralA", "Blue", "NeutralB" };
        for (int i = 0; i < 4; i++)
        {
            kit.Corner[i] = HoloTube("Post" + names[i], new Color(corners[i].r, corners[i].g, corners[i].b, 0.85f), 0.45f);
            kit.CornerSolid[i] = Strip("Cap" + names[i], corners[i], 2f, Vector3.up, 1f, 0f);
        }
        AssetDatabase.SaveAssets();
        return kit;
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

    private static Material Standard(string name, Color color, float metallic, float smoothness)
    {
        Material m = LoadOrCreate(name, "Standard");
        m.color = color;
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Glossiness", smoothness);
        m.DisableKeyword("_EMISSION");
        return m;
    }

    private static Material Strip(string name, Color color, float intensity, Vector3 pulseAxis, float pulseSpacing, float pulseBoost)
    {
        Material m = LoadOrCreate(name, "HomeGym/HoloRoomStrip");
        m.SetColor("_Color", color);
        m.SetFloat("_Intensity", intensity);
        m.SetVector("_PulseAxis", pulseAxis);
        m.SetFloat("_PulseSpacing", pulseSpacing);
        m.SetFloat("_PulseSpeed", pulseSpacing * 0.35f);
        m.SetFloat("_PulseBoost", pulseBoost);
        return m;
    }

    private static Material Grid(string name, Color color, Vector2 cells, float majorEvery, float lineWidth, float gridAlpha,
        float frameWidth, float frameAlpha, float scanSpeed, float scanAlpha, float waveAlpha)
    {
        Material m = LoadOrCreate(name, "HomeGym/HoloRoomGrid");
        m.SetColor("_Color", color);
        m.SetVector("_Cells", new Vector4(cells.x, cells.y, 0f, 0f));
        m.SetFloat("_MajorEvery", majorEvery);
        m.SetFloat("_LineWidth", lineWidth);
        m.SetFloat("_GridAlpha", gridAlpha);
        m.SetFloat("_FrameWidth", frameWidth);
        m.SetFloat("_FrameAlpha", frameAlpha);
        m.SetFloat("_ScanSpeed", scanSpeed);
        m.SetFloat("_ScanAlpha", scanAlpha);
        m.SetVector("_WaveCenter", new Vector4(RingCentre.x, RingCentre.z, 0f, 0f));
        m.SetFloat("_WaveAlpha", waveAlpha);
        return m;
    }

    private static Material HoloTube(string name, Color color, float core)
    {
        Material m = LoadOrCreate(name, "HomeGym/HoloRope");
        m.SetColor("_Color", color);
        m.SetFloat("_Core", core);
        return m;
    }

    private static Material Shaded(string name, string shader, Color color)
    {
        Material m = LoadOrCreate(name, shader);
        m.color = color;
        return m;
    }

    // ---------------------------------------------------------------- geometry

    private static GameObject Group(string name, Transform parent)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    // solid parts keep their collider only when asked; lit surfaces cast and receive shadows, light parts don't
    private static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat,
        bool collider = false, bool lit = false)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        if (!collider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = lit ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = lit;
        r.lightProbeUsage = lit ? LightProbeUsage.BlendProbes : LightProbeUsage.Off;
        r.reflectionProbeUsage = lit ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off;
        // HoloRope reads object space, which static batching would bake away
        if (mat.shader.name != "HomeGym/HoloRope")
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    // a flat quad lying on the floor (faces up)
    private static GameObject FloorQuad(string name, Transform parent, Vector3 pos, Vector2 size, Material mat)
    {
        GameObject go = Part(PrimitiveType.Quad, name, parent, pos, new Vector3(size.x, size.y, 1f), mat);
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        return go;
    }

    private static void Shell(Transform root, Kit kit)
    {
        Transform shell = Group("Shell", root).transform;
        float t = ShellThickness;
        float w = HalfX * 2f + t * 2f, d = HalfZ * 2f + t * 2f;
        Part(PrimitiveType.Cube, "Floor", shell, new Vector3(0f, -t * 0.5f, 0f), new Vector3(w, t, d), kit.Floor, true, true);
        Part(PrimitiveType.Cube, "Ceiling", shell, new Vector3(0f, Height + t * 0.5f, 0f), new Vector3(w, t, d), kit.Ceiling, true, true);
        float h = Height + t * 2f;
        Part(PrimitiveType.Cube, "WallNorth", shell, new Vector3(0f, Height * 0.5f, HalfZ + t * 0.5f), new Vector3(w, h, t), kit.Wall, true, true);
        Part(PrimitiveType.Cube, "WallSouth", shell, new Vector3(0f, Height * 0.5f, -HalfZ - t * 0.5f), new Vector3(w, h, t), kit.Wall, true, true);
        Part(PrimitiveType.Cube, "WallEast", shell, new Vector3(HalfX + t * 0.5f, Height * 0.5f, 0f), new Vector3(t, h, d), kit.Wall, true, true);
        Part(PrimitiveType.Cube, "WallWest", shell, new Vector3(-HalfX - t * 0.5f, Height * 0.5f, 0f), new Vector3(t, h, d), kit.Wall, true, true);
    }

    private static void Walls(Transform root, Kit kit)
    {
        Transform walls = Group("WallTrim", root).transform;
        // each wall as (name, centre of its inner face on the floor, direction along it, length, holo grid panels)
        WallRun(walls, kit, "North", new Vector3(0f, 0f, HalfZ), Vector3.right, HalfX * 2f, true);
        WallRun(walls, kit, "South", new Vector3(0f, 0f, -HalfZ), Vector3.left, HalfX * 2f, true);
        // the short walls stay plain behind the training station's boards and the workout area
        WallRun(walls, kit, "East", new Vector3(HalfX, 0f, 0f), Vector3.back, HalfZ * 2f, false);
        WallRun(walls, kit, "West", new Vector3(-HalfX, 0f, 0f), Vector3.forward, HalfZ * 2f, false);

        Transform corners = Group("CornerLights", walls).transform;
        for (int i = 0; i < 4; i++)
        {
            float x = (i % 2 == 0 ? -1f : 1f) * (HalfX - 0.03f);
            float z = (i / 2 == 0 ? -1f : 1f) * (HalfZ - 0.03f);
            Part(PrimitiveType.Cube, "Corner" + i, corners, new Vector3(x, Height * 0.5f, z), new Vector3(0.06f, Height, 0.06f), kit.Seam);
        }
    }

    private static void WallRun(Transform parent, Kit kit, string name, Vector3 baseCentre, Vector3 along, float length, bool holoPanels)
    {
        Transform wall = Group(name, parent).transform;
        // local space: x along the wall, z out of it into the room, origin at the floor in the middle of the wall
        wall.localPosition = baseCentre;
        wall.localRotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, along), Vector3.up);

        // kick plate, baseboard light, crown light
        Part(PrimitiveType.Cube, "Kick", wall, new Vector3(0f, KickHeight * 0.5f, 0.04f), new Vector3(length, KickHeight, 0.08f), kit.Metal, false, true);
        Part(PrimitiveType.Cube, "Baseboard", wall, new Vector3(0f, KickHeight + StripHeight * 0.5f, 0.05f), new Vector3(length, StripHeight, 0.1f), kit.Baseboard);
        Part(PrimitiveType.Cube, "Crown", wall, new Vector3(0f, CrownHeight + StripHeight * 0.5f, 0.02f), new Vector3(length, StripHeight, 0.04f), kit.Crown);

        int panels = Mathf.Max(1, Mathf.RoundToInt(length / PanelWidth));
        float pitch = length / panels;
        float bottom = KickHeight + StripHeight + 0.04f;
        float top = CrownHeight - 0.04f;
        float panelHeight = top - bottom;
        const float seamWidth = 0.03f;
        for (int i = 0; i < panels; i++)
        {
            float x = -length * 0.5f + pitch * (i + 0.5f);
            Part(PrimitiveType.Cube, "Panel" + i, wall, new Vector3(x, bottom + panelHeight * 0.5f, PanelDepth * 0.5f),
                new Vector3(pitch - seamWidth * 2f, panelHeight, PanelDepth), kit.Panel, false, true);
            if (i > 0)
                Part(PrimitiveType.Cube, "Seam" + i, wall, new Vector3(-length * 0.5f + pitch * i, bottom + panelHeight * 0.5f, 0.008f),
                    new Vector3(seamWidth, panelHeight, 0.016f), kit.Seam);

            // every other panel carries a holo grid, mirrored about the middle, which stays free for the title board
            int fromMiddle = Mathf.RoundToInt(Mathf.Abs(i - (panels - 1) * 0.5f) - 0.5f);
            if (holoPanels && fromMiddle % 2 == 1)
            {
                GameObject grid = Part(PrimitiveType.Quad, "HoloPanel" + i, wall, new Vector3(x, bottom + panelHeight * 0.5f, PanelDepth + 0.004f),
                    new Vector3(pitch - 0.2f, panelHeight - 0.3f, 1f), kit.WallGrid);
                // quads face -z, turn this one to face into the room (+z)
                grid.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }
        }
    }

    private static void Ceiling(Transform root, Kit kit)
    {
        Transform ceiling = Group("CeilingLights", root).transform;
        float y = Height - 0.015f;
        // two long light bars over the training and bag areas, broken where one would cross the ring's halo
        float barHalf = HalfX - 0.6f;
        float haloGap = RingHalf + 0.3f;
        foreach (float z in new[] { -2.3f, 2.3f })
        {
            string name = z < 0f ? "BarSouth" : "BarNorth";
            if (Mathf.Abs(z - RingCentre.z) > haloGap)
            {
                Part(PrimitiveType.Cube, name, ceiling, new Vector3(0f, y, z), new Vector3(barHalf * 2f, 0.03f, 0.14f), kit.CeilingBar);
                continue;
            }
            float left = RingCentre.x - haloGap, right = RingCentre.x + haloGap;
            Part(PrimitiveType.Cube, name + "W", ceiling, new Vector3((-barHalf + left) * 0.5f, y, z), new Vector3(left + barHalf, 0.03f, 0.14f), kit.CeilingBar);
            Part(PrimitiveType.Cube, name + "E", ceiling, new Vector3((barHalf + right) * 0.5f, y, z), new Vector3(barHalf - right, 0.03f, 0.14f), kit.CeilingBar);
        }
        // the halo above the ring, mirroring its canvas
        Transform halo = Group("RingHalo", ceiling).transform;
        halo.localPosition = new Vector3(RingCentre.x, 0f, RingCentre.z);
        Square(halo, "Halo", RingHalf, y, 0.08f, 0.03f, kit.Apron);
        Square(halo, "HaloInner", RingHalf - 0.35f, y, 0.03f, 0.03f, kit.Crown);
    }

    // four bars outlining a square of half-size `half` at height y
    private static void Square(Transform parent, string name, float half, float y, float width, float thickness, Material mat)
    {
        float len = half * 2f + width;
        Part(PrimitiveType.Cube, name + "N", parent, new Vector3(0f, y, half), new Vector3(len, thickness, width), mat);
        Part(PrimitiveType.Cube, name + "S", parent, new Vector3(0f, y, -half), new Vector3(len, thickness, width), mat);
        Part(PrimitiveType.Cube, name + "E", parent, new Vector3(half, y, 0f), new Vector3(width, thickness, len - width * 2f), mat);
        Part(PrimitiveType.Cube, name + "W", parent, new Vector3(-half, y, 0f), new Vector3(width, thickness, len - width * 2f), mat);
    }

    private static void FloorGrid(Transform root, Kit kit)
    {
        FloorQuad("FloorGrid", root, new Vector3(0f, 0.002f, 0f), new Vector2(HalfX * 2f, HalfZ * 2f), kit.FloorGrid);
    }

    private static void Ring(Transform root, Kit kit)
    {
        Transform ring = Group("HoloRing", root).transform;
        ring.localPosition = RingCentre;
        FloorQuad("Canvas", ring, new Vector3(0f, 0.004f, 0f), new Vector2(RingHalf * 2f, RingHalf * 2f), kit.RingCanvas);
        FloorQuad("Emblem", ring, new Vector3(0f, 0.006f, 0f), new Vector2(RingHalf * 0.95f, RingHalf * 0.95f), kit.RingEmblem);
        Square(ring, "Apron", RingHalf + 0.06f, 0.004f, 0.035f, 0.008f, kit.Apron);

        // corners go round the ring: red at north-west, blue diagonally opposite at south-east
        Vector3[] corners =
        {
            new Vector3(-RingHalf, 0f, RingHalf),
            new Vector3(RingHalf, 0f, RingHalf),
            new Vector3(RingHalf, 0f, -RingHalf),
            new Vector3(-RingHalf, 0f, -RingHalf),
        };
        Transform posts = Group("Pylons", ring).transform;
        for (int i = 0; i < 4; i++)
        {
            Transform pylon = Group("Pylon" + i, posts).transform;
            pylon.localPosition = corners[i];
            Part(PrimitiveType.Cylinder, "Base", pylon, new Vector3(0f, 0.03f, 0f), new Vector3(0.28f, 0.03f, 0.28f), kit.Metal, false, true);
            Part(PrimitiveType.Cylinder, "Emitter", pylon, new Vector3(0f, 0.062f, 0f), new Vector3(0.18f, 0.003f, 0.18f), kit.CornerSolid[i]);
            Part(PrimitiveType.Cylinder, "Post", pylon, new Vector3(0f, 0.065f + PostHeight * 0.5f, 0f), new Vector3(0.09f, PostHeight * 0.5f, 0.09f), kit.Corner[i]);
            // a solid-light pad behind the ropes, like a turnbuckle cover, in the corner's colour
            Part(PrimitiveType.Cylinder, "Pad", pylon, new Vector3(0f, (RopeHeights[0] + RopeHeights[RopeHeights.Length - 1]) * 0.5f, 0f),
                new Vector3(0.13f, (RopeHeights[RopeHeights.Length - 1] - RopeHeights[0]) * 0.5f + 0.08f, 0.13f), kit.Corner[i]);
            Part(PrimitiveType.Sphere, "Cap", pylon, new Vector3(0f, 0.065f + PostHeight, 0f), Vector3.one * 0.07f, kit.CornerSolid[i]);
        }

        Transform ropes = Group("Ropes", ring).transform;
        for (int side = 0; side < 4; side++)
        {
            Vector3 a = corners[side], b = corners[(side + 1) % 4];
            Vector3 mid = (a + b) * 0.5f;
            float length = Vector3.Distance(a, b);
            // the cylinder's length runs along its local y
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, (b - a).normalized);
            for (int r = 0; r < RopeHeights.Length; r++)
            {
                GameObject rope = Part(PrimitiveType.Cylinder, $"Rope{side}_{r}", ropes, mid + Vector3.up * RopeHeights[r],
                    new Vector3(RopeRadius * 2f, length * 0.5f, RopeRadius * 2f), kit.Rope);
                rope.transform.localRotation = rot;
            }
        }
    }

    private static void Signs(Transform root)
    {
        HoloUi.HoloKit kit = HoloUi.LoadKit();
        Transform signs = Group("Signs", root).transform;
        // canvases face along -z, so the board on the north wall looks straight on
        Sign(kit, signs, "NorthSign", new Vector3(0f, 2.05f, HalfZ - 0.06f), Quaternion.identity,
            "HOLO BOXING", "STRIKE  ·  SLIP  ·  REPEAT", "RING.SYS ONLINE");
        // the ring isn't playable yet: a notice stands in the middle of it, facing the room
        Sign(kit, signs, "RingNotice", RingCentre + new Vector3(0f, 1.45f, 0f), Quaternion.identity,
            "NOTICE", "<color=#FFB347>WORK IN PROGRESS</color>", "RING.SYS OFFLINE", new Vector2(200f, 75f), 0.008f);
    }

    private static void Sign(HoloUi.HoloKit kit, Transform parent, string name, Vector3 position, Quaternion rotation,
        string title, string body, string footer, Vector2? size = null, float metersPerUnit = 0.0105f)
    {
        HoloUi.Board(kit, parent, name, position, rotation, size ?? new Vector2(260f, 90f), metersPerUnit,
            title, footer, 11f, out TextMeshProUGUI text);
        text.characterSpacing = 10f;
        text.text = body;
    }

    // ---------------------------------------------------------------- scene

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool placed = false;
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == RootName) placed = true;
            if (go.name == OldRoomParent)
            {
                Transform old = go.transform.Find(OldRoomName);
                if (old != null) old.gameObject.SetActive(false);
            }
            if (go.name == "Directional Light" && go.TryGetComponent(out Light sun))
            {
                sun.color = new Color(0.78f, 0.88f, 1f);
                sun.intensity = 0.75f;
            }
        }
        if (!placed)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        // cool, dimmer ambient so the trim and holograms carry the room
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.34f, 0.42f, 0.52f);
        RenderSettings.ambientEquatorColor = new Color(0.2f, 0.26f, 0.34f);
        RenderSettings.ambientGroundColor = new Color(0.09f, 0.11f, 0.15f);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }
}
#endif
