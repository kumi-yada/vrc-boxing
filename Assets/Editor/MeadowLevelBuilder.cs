#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Level 1 of the ring arena: a sunny meadow with a dirt road running through the player's room.
// Everything is generated (terrain, grass, trees, rocks, flowers, fence, mountains, sky) with a fixed seed, so reruns
// give the same map. Rerunnable: the Level1Meadow object under BoxingRingWorld and the assets in GeneratedDir are
// rebuilt from scratch.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod MeadowLevelBuilder.BuildFromCommandLine -logFile /tmp/meadow-level.log
public static class MeadowLevelBuilder
{
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private const string DestinationName = "BoxingRingWorld";
    private const string RootName = "Level1Meadow";
    private const string LevelDir = "Assets/RingLevels/Meadow";
    private const string GeneratedDir = LevelDir + "/Generated";
    private const string GrassDir = GeneratedDir + "/Grass";
    private const string SkyTexturePath = LevelDir + "/sky_23_2k.png";
    private const int Seed = 1207;

    private const float FieldSize = 400f;
    private const float GridStep = 2.5f;
    private const int MaskResolution = 1024;
    private const float MaskRange = 8f;
    private const float FlatRadius = 14f;
    private const float ClearRadius = 8f;
    private const float GrassRadius = 32f;
    private const float GrassChunk = 10f;
    private const float GrassMaxDensity = 60f;
    private const float GrassMinDensity = 12f;
    private const float SkyRadius = 900f;

    private static readonly Vector3 SunDir = new Vector3(0.6f, 0.65f, -0.45f).normalized;
    private static readonly Color SunColor = new Color(1f, 0.96f, 0.86f);
    private static readonly Color ShadowColor = new Color(0.56f, 0.63f, 0.84f);
    private const float SkyRotation = 0f;
    private static readonly Color GrassDark = new Color(0.2f, 0.5f, 0.15f);
    private static readonly Color GrassLight = new Color(0.44f, 0.7f, 0.2f);
    private static readonly Color GrassDry = new Color(0.68f, 0.72f, 0.3f);
    private static readonly Color GrassTip = new Color(0.82f, 0.92f, 0.42f);
    private static readonly Vector2 WindDir = new Vector2(1f, 0.4f);

    private struct Tree
    {
        public Vector3 pos;
        public float trunkHeight;
        public float canopyRadius;
        public bool far;
    }

    private struct Rock
    {
        public Vector3 pos;
        public Vector3 size;
        public float yaw;
    }

    private static List<Tree> trees;
    private static Color hazeColor;

    [MenuItem("Tools/Boxing Ring/Build Level 1 Meadow")]
    public static void BuildMenu()
    {
        EnsureProgramAsset();
        UdonSharpCompilerV1.CompileSync();
        Build();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAsset();
            UdonSharpCompilerV1.CompileSync();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Build();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log("[MeadowLevelBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[MeadowLevelBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAsset()
    {
        if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(typeof(RingLevelScenery)) != null) return;
        string scriptPath = AssetDatabase.FindAssets("RingLevelScenery t:MonoScript")
            .Select(AssetDatabase.GUIDToAssetPath)
            .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == nameof(RingLevelScenery));
        if (scriptPath == null) throw new Exception("Missing script for RingLevelScenery");
        UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
        AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
        AssetDatabase.Refresh();
    }

    private static void Build()
    {
        Scene scene = SceneManager.GetActiveScene();
        Transform destination = scene.GetRootGameObjects().Select(g => g.transform).FirstOrDefault(t => t.name == DestinationName);
        if (destination == null) throw new Exception($"Missing {DestinationName} in the open scene");

        EnsureFolder(GeneratedDir);
        EnsureFolder(GrassDir);

        trees = PlaceTrees();
        List<Rock> rocks = PlaceRocks();

        Texture2D sky = ImportSkyTexture();
        hazeColor = HorizonColor(SkyTexturePath);
        Texture2D mask = BuildMask();
        Material groundMat = GroundMaterial(mask);
        Material grassMat = GrassMaterial();
        Material propMat = ToonMaterial("Props", 0.05f, 0.1f, 0.2f, CullMode.Back);
        Material foliageMat = ToonMaterial("Foliage", 0.0f, 0.22f, 0.3f, CullMode.Back);
        Material flowerMat = ToonMaterial("Flowers", 0.05f, 0.15f, 0f, CullMode.Off);
        Material farMat = ToonMaterial("Mountains", 0.1f, 0.25f, 0f, CullMode.Back);
        Material skyMat = SkyMaterial(sky);

        Transform old = destination.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        HideTestCubes(destination);

        GameObject root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build level 1 meadow");
        root.transform.SetParent(destination, false);
        GameObject scenery = new GameObject("Scenery");
        scenery.transform.SetParent(root.transform, false);
        Transform s = scenery.transform;

        Mesh ground = SaveMesh(BuildGround(), GeneratedDir + "/Ground.asset");
        GameObject groundGo = AddRenderer(s, "Ground", ground, groundMat);
        groundGo.AddComponent<MeshCollider>().sharedMesh = ground;

        BuildGrass(AddGroup(s, "Grass"), grassMat);
        AddRenderer(s, "Trees", SaveMesh(BuildTrees().ToMesh("Trees"), GeneratedDir + "/Trees.asset"), foliageMat);
        AddRenderer(s, "Bushes", SaveMesh(BuildBushes().ToMesh("Bushes"), GeneratedDir + "/Bushes.asset"), foliageMat);
        AddRenderer(s, "Rocks", SaveMesh(BuildRocks(rocks).ToMesh("Rocks"), GeneratedDir + "/Rocks.asset"), propMat);
        AddRenderer(s, "Fence", SaveMesh(BuildFence().ToMesh("Fence"), GeneratedDir + "/Fence.asset"), propMat);
        AddRenderer(s, "Flowers", SaveMesh(BuildFlowers().ToMesh("Flowers"), GeneratedDir + "/Flowers.asset"), flowerMat);
        AddRenderer(s, "Mountains", SaveMesh(BuildMountains().ToMesh("Mountains"), GeneratedDir + "/Mountains.asset"), farMat);
        BuildSky(s, skyMat);
        BuildMotes(s);

        RingLevelScenery visibility = UdonSharpUndo.AddComponent<RingLevelScenery>(root);
        visibility.scenery = scenery;
        visibility.session = destination.GetComponentInChildren<RingArenaSession>(true);
        UdonSharpEditorUtility.CopyProxyToUdon(visibility);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
    }

    // The placeholder cubes would float in the middle of the meadow.
    private static void HideTestCubes(Transform destination)
    {
        Transform test = destination.Find("TestWorld");
        if (test == null) return;
        foreach (Transform child in test)
        {
            if (!child.name.StartsWith("Cube") || !child.gameObject.activeSelf) continue;
            Undo.RecordObject(child.gameObject, "Hide test cubes");
            child.gameObject.SetActive(false);
        }
    }

    // ---- terrain ----

    private static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    // Straight through the player's room, meandering only further out.
    private static float RoadX(float z)
    {
        float ramp = Smooth(8f, 60f, Mathf.Abs(z));
        return (16f * Mathf.Sin(z * 0.021f) + 6f * Mathf.Sin(z * 0.047f + 1.3f)) * ramp;
    }

    private static float RoadHalfWidth(float z)
    {
        return 2f + 0.25f * Mathf.Sin(z * 0.13f) + 0.2f * Mathf.Sin(z * 0.051f + 2f);
    }

    private static float RoadDistance(float x, float z)
    {
        float slope = RoadX(z + 0.5f) - RoadX(z - 0.5f);
        return Mathf.Abs(x - RoadX(z)) / Mathf.Sqrt(1f + slope * slope);
    }

    // > 0 on the road, metres from its edge
    private static float RoadEdge(float x, float z)
    {
        return RoadHalfWidth(z) - RoadDistance(x, z);
    }

    private static float Height(float x, float z)
    {
        float r = Mathf.Sqrt(x * x + z * z);
        float n = Mathf.PerlinNoise(x * 0.012f + 11.3f, z * 0.012f + 7.9f)
            + 0.35f * Mathf.PerlinNoise(x * 0.031f + 3.1f, z * 0.031f + 5.7f);
        float hills = Mathf.Max((n - 0.6f) * 13f, -1.5f) * Smooth(FlatRadius, 60f, r);
        float rise = Smooth(80f, 195f, r) * (18f + 14f * Mathf.PerlinNoise(x * 0.02f + 50f, z * 0.02f + 80f));
        float roadHeight = Smooth(50f, 190f, Mathf.Abs(z)) * 6f;
        float halfWidth = RoadHalfWidth(z);
        return Mathf.Lerp(roadHeight, hills + rise, Smooth(halfWidth + 1.5f, halfWidth + 14f, RoadDistance(x, z)));
    }

    private static Vector3 Ground(float x, float z) => new Vector3(x, Height(x, z), z);

    private static Vector3 GroundNormal(float x, float z)
    {
        const float e = 0.5f;
        float dx = Height(x + e, z) - Height(x - e, z);
        float dz = Height(x, z + e) - Height(x, z - e);
        return new Vector3(-dx, 2f * e, -dz).normalized;
    }

    private static Mesh BuildGround()
    {
        int n = Mathf.RoundToInt(FieldSize / GridStep) + 1;
        Vector3[] verts = new Vector3[n * n];
        Vector2[] uvs = new Vector2[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = -FieldSize * 0.5f + i * GridStep;
                float z = -FieldSize * 0.5f + j * GridStep;
                verts[j * n + i] = Ground(x, z);
                uvs[j * n + i] = new Vector2(x / FieldSize + 0.5f, z / FieldSize + 0.5f);
            }
        int[] tris = new int[(n - 1) * (n - 1) * 6];
        int k = 0;
        for (int j = 0; j < n - 1; j++)
            for (int i = 0; i < n - 1; i++)
            {
                int a = j * n + i;
                tris[k++] = a; tris[k++] = a + n; tris[k++] = a + 1;
                tris[k++] = a + 1; tris[k++] = a + n; tris[k++] = a + n + 1;
            }
        Mesh mesh = new Mesh { name = "Ground", indexFormat = verts.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---- shadows baked from the tree canopies ----

    private static float Shadow(float x, float z)
    {
        float shadow = 0f;
        Vector2 away = new Vector2(-SunDir.x, -SunDir.z) / SunDir.y;
        foreach (Tree t in trees)
        {
            float canopyHeight = t.trunkHeight + t.canopyRadius * 0.4f;
            Vector2 centre = new Vector2(t.pos.x, t.pos.z) + away * canopyHeight;
            float d = Vector2.Distance(new Vector2(x, z), centre);
            float radius = t.canopyRadius * 1.05f;
            if (d > radius) continue;
            shadow = Mathf.Max(shadow, Smooth(radius, radius * 0.55f, d) * 0.85f);
        }
        return shadow;
    }

    private static Texture2D BuildMask()
    {
        string path = GeneratedDir + "/GroundMask.png";
        Texture2D tex = new Texture2D(MaskResolution, MaskResolution, TextureFormat.RGBA32, false, true);
        Color32[] pixels = new Color32[MaskResolution * MaskResolution];
        for (int j = 0; j < MaskResolution; j++)
            for (int i = 0; i < MaskResolution; i++)
            {
                float x = ((i + 0.5f) / MaskResolution - 0.5f) * FieldSize;
                float z = ((j + 0.5f) / MaskResolution - 0.5f) * FieldSize;
                float road = Mathf.Clamp01(0.5f + RoadEdge(x, z) / MaskRange);
                float shadow = Shadow(x, z);
                pixels[j * MaskResolution + i] = new Color32((byte)Mathf.RoundToInt(road * 255f), (byte)Mathf.RoundToInt(shadow * 255f), 0, 255);
            }
        tex.SetPixels32(pixels);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.sRGBTexture = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.mipmapEnabled = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Trilinear;
        importer.maxTextureSize = MaskResolution;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ---- placement ----

    private static float Rand(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

    private static Vector2 RandomRing(System.Random rng, float minR, float maxR)
    {
        float a = Rand(rng, 0f, Mathf.PI * 2f);
        float r = Mathf.Sqrt(Rand(rng, minR * minR, maxR * maxR));
        return new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
    }

    private static bool Clear(Vector2 p, List<Tree> placed, float spacing, float roadMargin)
    {
        if (p.magnitude < ClearRadius) return false;
        if (-RoadEdge(p.x, p.y) < roadMargin) return false;
        foreach (Tree t in placed)
            if (Vector2.Distance(p, new Vector2(t.pos.x, t.pos.z)) < spacing) return false;
        return true;
    }

    private static Tree MakeTree(Vector2 p, float scale, bool far)
    {
        return new Tree
        {
            pos = Ground(p.x, p.y),
            trunkHeight = 3.2f * scale,
            canopyRadius = 2.4f * scale,
            far = far,
        };
    }

    private static List<Tree> PlaceTrees()
    {
        System.Random rng = new System.Random(Seed);
        List<Tree> placed = new List<Tree>
        {
            // a big landmark tree ahead and to the left of the road
            MakeTree(new Vector2(-11f, 19f), 1.5f, false),
        };
        for (int attempt = 0; attempt < 400 && placed.Count < 13; attempt++)
        {
            Vector2 p = RandomRing(rng, 13f, 45f);
            if (Clear(p, placed, 8f, 4.5f)) placed.Add(MakeTree(p, Rand(rng, 0.85f, 1.2f), false));
        }
        for (int g = 0; g < 14; g++)
        {
            Vector2 centre = RandomRing(rng, 55f, 175f);
            int count = rng.Next(3, 9);
            for (int attempt = 0; attempt < count * 6 && count > 0; attempt++)
            {
                Vector2 p = centre + RandomRing(rng, 0f, 14f);
                if (!Clear(p, placed, 5f, 6f)) continue;
                placed.Add(MakeTree(p, Rand(rng, 1f, 1.5f), true));
                count--;
            }
        }
        for (int attempt = 0; attempt < 200; attempt++)
        {
            Vector2 p = RandomRing(rng, 45f, 180f);
            if (Clear(p, placed, 10f, 6f)) placed.Add(MakeTree(p, Rand(rng, 1f, 1.4f), true));
            if (placed.Count >= 95) break;
        }
        return placed;
    }

    private static List<Rock> PlaceRocks()
    {
        System.Random rng = new System.Random(Seed + 1);
        List<Rock> rocks = new List<Rock>();
        for (int attempt = 0; attempt < 300 && rocks.Count < 34; attempt++)
        {
            bool small = rocks.Count < 18;
            Vector2 p = small ? RandomRing(rng, ClearRadius, 40f) : RandomRing(rng, 18f, 150f);
            float edge = -RoadEdge(p.x, p.y);
            if (p.magnitude < ClearRadius || edge < (small ? 0.4f : 4f)) continue;
            if (small && edge > 6f) continue;
            float size = small ? Rand(rng, 0.25f, 0.6f) : Rand(rng, 0.9f, 2.6f);
            rocks.Add(new Rock
            {
                pos = Ground(p.x, p.y),
                size = new Vector3(size * Rand(rng, 1f, 1.6f), size * Rand(rng, 0.55f, 0.9f), size * Rand(rng, 0.9f, 1.3f)),
                yaw = Rand(rng, 0f, 360f),
            });
        }
        return rocks;
    }

    // ---- meshes ----

    private class MeshData
    {
        public readonly List<Vector3> verts = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<Vector2> uv0 = new List<Vector2>();
        public readonly List<Vector2> uv1 = new List<Vector2>();
        public readonly List<int> tris = new List<int>();

        public int Count => verts.Count;

        public int Add(Vector3 pos, Vector3 normal, Color color, Vector2 a = default, Vector2 b = default)
        {
            verts.Add(pos);
            normals.Add(normal);
            colors.Add(color);
            uv0.Add(a);
            uv1.Add(b);
            return verts.Count - 1;
        }

        public void Tri(int a, int b, int c)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }

        public Mesh ToMesh(string name)
        {
            Mesh mesh = new Mesh { name = name, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    // Vertex colours are not converted to linear by Unity, unlike material colours.
    private static Color Albedo(Color srgb, float light) => new Color(srgb.linear.r, srgb.linear.g, srgb.linear.b, light);

    private static Color Vary(System.Random rng, Color c, float amount)
    {
        float k = 1f + Rand(rng, -amount, amount);
        return new Color(c.r * k, c.g * k, c.b * k);
    }

    private static readonly Dictionary<int, (Vector3[] verts, int[] tris)> icoCache = new Dictionary<int, (Vector3[], int[])>();

    private static (Vector3[] verts, int[] tris) Icosphere(int subdivisions)
    {
        if (icoCache.TryGetValue(subdivisions, out var cached)) return cached;
        float t = (1f + Mathf.Sqrt(5f)) / 2f;
        List<Vector3> v = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
        List<int> f = new List<int>
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        for (int s = 0; s < subdivisions; s++)
        {
            Dictionary<long, int> mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(key, out int m)) return m;
                v.Add(((v[a] + v[b]) * 0.5f).normalized);
                mid[key] = v.Count - 1;
                return v.Count - 1;
            }
            List<int> next = new List<int>();
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            f = next;
        }
        var result = (v.ToArray(), f.ToArray());
        icoCache[subdivisions] = result;
        return result;
    }

    private static float Lump(Vector3 p, float seed)
    {
        return Mathf.PerlinNoise(p.x * 1.7f + p.y * 0.9f + seed, p.z * 1.7f - p.y * 0.6f + seed * 0.37f) - 0.5f;
    }

    // One soft blob of a canopy. Normals lean towards the canopy's centre so all blobs shade as one fluffy mass.
    private static void AddBlob(MeshData md, Vector3 centre, float radius, Vector3 canopyCentre, float bottom, float top,
        Color dark, Color light, float shadowLight, float wind, int subdivisions, float seed)
    {
        var (verts, tris) = Icosphere(subdivisions);
        int start = md.Count;
        foreach (Vector3 p in verts)
        {
            Vector3 pos = centre + p * radius * (1f + Lump(p * 2f, seed) * 0.3f);
            Vector3 outward = (pos - canopyCentre).normalized;
            Vector3 normal = Vector3.Lerp(p, outward, 0.7f).normalized;
            float h = Mathf.Clamp01(Mathf.InverseLerp(bottom, top, pos.y));
            Color c = Color.Lerp(dark, light, Mathf.Pow(h, 0.8f));
            float light01 = Mathf.Lerp(shadowLight, 1f, h);
            md.Add(pos, normal, Albedo(c, light01), default, new Vector2(wind * h, 0f));
        }
        for (int i = 0; i < tris.Length; i += 3) md.Tri(start + tris[i], start + tris[i + 1], start + tris[i + 2]);
    }

    private static void AddTube(MeshData md, Vector3 a, Vector3 b, float ra, float rb, int sides, Color color, float lightA, float lightB)
    {
        Vector3 axis = (b - a).normalized;
        Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 fwd = Vector3.Cross(side, axis);
        int start = md.Count;
        for (int i = 0; i <= sides; i++)
        {
            float ang = i * Mathf.PI * 2f / sides;
            Vector3 dir = side * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
            md.Add(a + dir * ra, dir, Albedo(color, lightA));
            md.Add(b + dir * rb, dir, Albedo(color, lightB));
        }
        for (int i = 0; i < sides; i++)
        {
            int k = start + i * 2;
            md.Tri(k, k + 1, k + 2);
            md.Tri(k + 2, k + 1, k + 3);
        }
    }

    private static readonly Color[] CanopyDark =
    {
        new Color(0.16f, 0.4f, 0.17f), new Color(0.2f, 0.44f, 0.14f), new Color(0.14f, 0.36f, 0.2f), new Color(0.36f, 0.46f, 0.12f),
    };
    private static readonly Color[] CanopyLight =
    {
        new Color(0.46f, 0.72f, 0.26f), new Color(0.56f, 0.78f, 0.28f), new Color(0.38f, 0.66f, 0.32f), new Color(0.78f, 0.8f, 0.3f),
    };
    private static readonly Color TrunkColor = new Color(0.47f, 0.33f, 0.24f);

    private static MeshData BuildTrees()
    {
        System.Random rng = new System.Random(Seed + 2);
        MeshData md = new MeshData();
        foreach (Tree t in trees)
        {
            int palette = rng.NextDouble() < 0.12 ? 3 : rng.Next(0, 3);
            Color dark = Vary(rng, CanopyDark[palette], 0.08f);
            Color light = Vary(rng, CanopyLight[palette], 0.06f);
            Vector3 lean = new Vector3(Rand(rng, -0.25f, 0.25f), 0f, Rand(rng, -0.25f, 0.25f)) * t.trunkHeight * 0.3f;
            Vector3 baseP = t.pos + Vector3.down * 0.3f;
            Vector3 topP = t.pos + Vector3.up * t.trunkHeight + lean;
            float trunkR = t.canopyRadius * 0.11f;
            AddTube(md, baseP, topP, trunkR * 1.35f, trunkR * 0.7f, t.far ? 5 : 8, TrunkColor, 0.35f, 0.1f);
            if (!t.far)
            {
                for (int b = 0; b < 2; b++)
                {
                    Vector3 from = Vector3.Lerp(baseP, topP, Rand(rng, 0.55f, 0.75f));
                    Vector3 dir = new Vector3(Rand(rng, -1f, 1f), 0.9f, Rand(rng, -1f, 1f)).normalized;
                    AddTube(md, from, from + dir * t.canopyRadius * 0.7f, trunkR * 0.5f, trunkR * 0.25f, 5, TrunkColor, 0.3f, 0.15f);
                }
            }

            float r = t.canopyRadius;
            Vector3 centre = topP + Vector3.up * r * 0.4f;
            float bottom = centre.y - r * 0.9f;
            float top = centre.y + r * 0.95f;
            int sub = t.far ? 1 : 2;
            float seed = Rand(rng, 0f, 100f);
            AddBlob(md, centre, r * 0.78f, centre, bottom, top, dark, light, 0.55f, 0.05f, sub, seed);
            int blobs = t.far ? 4 : rng.Next(6, 9);
            for (int i = 0; i < blobs; i++)
            {
                float a = (i + Rand(rng, -0.3f, 0.3f)) / blobs * Mathf.PI * 2f;
                float y = Rand(rng, -0.35f, 0.45f);
                Vector3 offset = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r * Rand(rng, 0.45f, 0.62f) + Vector3.up * y * r;
                AddBlob(md, centre + offset, r * Rand(rng, 0.42f, 0.58f), centre, bottom, top, dark, light, 0.55f, 0.05f, sub, seed + i * 7.3f);
            }
            AddBlob(md, centre + Vector3.up * r * 0.55f, r * 0.45f, centre, bottom, top, dark, light, 0.55f, 0.05f, sub, seed + 91f);
        }
        return md;
    }

    private static MeshData BuildBushes()
    {
        System.Random rng = new System.Random(Seed + 3);
        MeshData md = new MeshData();
        int placed = 0;
        for (int attempt = 0; attempt < 600 && placed < 45; attempt++)
        {
            Vector2 p = RandomRing(rng, ClearRadius, 80f);
            float edge = -RoadEdge(p.x, p.y);
            if (edge < 1.2f) continue;
            // most bushes hug the road, the way a path is framed in a painted landscape
            if (edge > 7f && rng.NextDouble() < 0.7) continue;
            Vector3 g = Ground(p.x, p.y);
            float size = Rand(rng, 0.5f, 0.95f);
            int palette = rng.Next(0, 3);
            Color dark = Vary(rng, CanopyDark[palette], 0.08f);
            Color light = Vary(rng, CanopyLight[palette], 0.06f);
            float light01 = 1f - Shadow(p.x, p.y);
            Vector3 centre = g + Vector3.up * size * 0.35f;
            float bottom = g.y;
            float top = g.y + size * 1.3f;
            int count = rng.Next(3, 5);
            float seed = Rand(rng, 0f, 100f);
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = new Vector3(Rand(rng, -0.6f, 0.6f), Rand(rng, 0f, 0.4f), Rand(rng, -0.6f, 0.6f)) * size;
                AddBlob(md, centre + offset, size * Rand(rng, 0.5f, 0.7f), centre, bottom, top, dark, light,
                    0.6f * light01, 0.03f, 1, seed + i * 5.1f);
            }
            placed++;
        }
        return md;
    }

    // Faceted, with a mossy top: flat normals per face.
    private static MeshData BuildRocks(List<Rock> rocks)
    {
        System.Random rng = new System.Random(Seed + 4);
        MeshData md = new MeshData();
        Color moss = new Color(0.42f, 0.6f, 0.22f);
        var (verts, tris) = Icosphere(1);
        foreach (Rock rock in rocks)
        {
            Color stone = Vary(rng, new Color(0.62f, 0.62f, 0.66f), 0.08f);
            Quaternion rot = Quaternion.Euler(0f, rock.yaw, 0f);
            Vector3 centre = rock.pos + Vector3.up * rock.size.y * 0.35f;
            float seed = Rand(rng, 0f, 100f);
            float light01 = 1f - Shadow(rock.pos.x, rock.pos.z);
            Vector3[] p = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i] * (1f + Lump(verts[i] * 1.5f, seed) * 0.45f);
                v = Vector3.Scale(v, rock.size);
                if (v.y < -rock.size.y * 0.3f) v.y = -rock.size.y * 0.3f;
                p[i] = centre + rot * v;
            }
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = p[tris[i]], b = p[tris[i + 1]], c = p[tris[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                Color col = Color.Lerp(stone, moss, Smooth(0.55f, 0.85f, n.y));
                int k = md.Add(a, n, Albedo(col, light01));
                md.Add(b, n, Albedo(col, light01));
                md.Add(c, n, Albedo(col, light01));
                md.Tri(k, k + 1, k + 2);
            }
        }
        return md;
    }

    private static void AddBox(MeshData md, Vector3 centre, Quaternion rot, Vector3 size, Color color, float light01)
    {
        Vector3 h = size * 0.5f;
        Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        foreach (Vector3 n in dirs)
        {
            Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
            Vector3 w = Vector3.Cross(n, u);
            int k = md.Count;
            Vector3 c = Vector3.Scale(n, h);
            Vector3 du = Vector3.Scale(u, h);
            Vector3 dw = Vector3.Scale(w, h);
            Vector3 wn = rot * n;
            md.Add(centre + rot * (c - du - dw), wn, Albedo(color, light01));
            md.Add(centre + rot * (c + du - dw), wn, Albedo(color, light01));
            md.Add(centre + rot * (c + du + dw), wn, Albedo(color, light01));
            md.Add(centre + rot * (c - du + dw), wn, Albedo(color, light01));
            md.Tri(k, k + 1, k + 2);
            md.Tri(k, k + 2, k + 3);
        }
    }

    private static MeshData BuildFence()
    {
        System.Random rng = new System.Random(Seed + 5);
        MeshData md = new MeshData();
        AddFenceRun(md, rng, 1f, 15f, 47f);
        AddFenceRun(md, rng, -1f, -38f, -17f);
        return md;
    }

    private static void AddFenceRun(MeshData md, System.Random rng, float side, float fromZ, float toZ)
    {
        Color wood = new Color(0.62f, 0.45f, 0.3f);
        List<Vector3> posts = new List<Vector3>();
        for (float z = fromZ; z <= toZ; z += 2.6f)
        {
            float x = RoadX(z) + side * (RoadHalfWidth(z) + 1f);
            posts.Add(Ground(x, z));
        }
        for (int i = 0; i < posts.Count; i++)
        {
            Vector3 p = posts[i];
            Quaternion tilt = Quaternion.Euler(Rand(rng, -5f, 5f), Rand(rng, 0f, 90f), Rand(rng, -5f, 5f));
            float light01 = 1f - Shadow(p.x, p.z);
            AddBox(md, p + Vector3.up * 0.5f, tilt, new Vector3(0.14f, 1.2f, 0.14f), Vary(rng, wood, 0.08f), light01);
            if (i == posts.Count - 1) continue;
            // a gap here and there so the fence looks lived in
            if (rng.NextDouble() < 0.15) continue;
            Vector3 q = posts[i + 1];
            Vector3 dir = q - p;
            Quaternion along = Quaternion.LookRotation(dir.normalized);
            foreach (float y in new[] { 0.45f, 0.85f })
            {
                Vector3 mid = (p + q) * 0.5f + Vector3.up * (y + Rand(rng, -0.03f, 0.03f));
                AddBox(md, mid, along, new Vector3(0.06f, 0.1f, dir.magnitude + 0.1f), Vary(rng, wood, 0.08f), light01);
            }
        }
    }

    private static readonly Color[][] FlowerKinds =
    {
        new[] { new Color(0.98f, 0.97f, 0.92f), new Color(1f, 0.82f, 0.25f) },
        new[] { new Color(1f, 0.86f, 0.3f), new Color(1f, 0.6f, 0.15f) },
        new[] { new Color(0.62f, 0.78f, 1f), new Color(0.95f, 0.95f, 0.85f) },
        new[] { new Color(1f, 0.72f, 0.82f), new Color(1f, 0.92f, 0.6f) },
    };

    private static MeshData BuildFlowers()
    {
        System.Random rng = new System.Random(Seed + 6);
        MeshData md = new MeshData();
        Color stem = new Color(0.3f, 0.55f, 0.2f);
        for (int patch = 0; patch < 55; patch++)
        {
            Vector2 centre = RandomRing(rng, 3f, GrassRadius - 4f);
            int kind = rng.Next(0, FlowerKinds.Length);
            int count = rng.Next(8, 26);
            for (int i = 0; i < count; i++)
            {
                Vector2 p = centre + RandomRing(rng, 0f, 1.8f);
                if (RoadEdge(p.x, p.y) > -0.3f) continue;
                Color[] colors = FlowerKinds[rng.NextDouble() < 0.85 ? kind : rng.Next(0, FlowerKinds.Length)];
                Vector3 g = Ground(p.x, p.y);
                Vector3 n = GroundNormal(p.x, p.y);
                float light01 = 1f - Shadow(p.x, p.y);
                float height = Rand(rng, 0.4f, 0.6f);
                float radius = Rand(rng, 0.05f, 0.085f);
                Vector3 head = g + Vector3.up * height + new Vector3(Rand(rng, -0.04f, 0.04f), 0f, Rand(rng, -0.04f, 0.04f));
                float wind = 0.04f;

                Vector3 sideDir = Quaternion.Euler(0f, Rand(rng, 0f, 180f), 0f) * Vector3.right * 0.006f;
                int s0 = md.Add(g - sideDir, n, Albedo(stem, light01));
                md.Add(g + sideDir, n, Albedo(stem, light01));
                md.Add(head + sideDir, n, Albedo(stem, light01), default, new Vector2(wind, 0f));
                md.Add(head - sideDir, n, Albedo(stem, light01), default, new Vector2(wind, 0f));
                md.Tri(s0, s0 + 1, s0 + 2);
                md.Tri(s0, s0 + 2, s0 + 3);

                Quaternion tilt = Quaternion.Euler(Rand(rng, -20f, 20f), Rand(rng, 0f, 360f), Rand(rng, -20f, 20f));
                Vector3 up = tilt * Vector3.up;
                int c = md.Add(head + up * 0.01f, up, Albedo(colors[1], light01), default, new Vector2(wind, 0f));
                const int ring = 10;
                for (int k = 0; k < ring; k++)
                {
                    float a = k * Mathf.PI * 2f / ring;
                    float rr = k % 2 == 0 ? radius : radius * 0.4f;
                    Vector3 pos = head + tilt * new Vector3(Mathf.Cos(a) * rr, 0f, Mathf.Sin(a) * rr);
                    md.Add(pos, up, Albedo(colors[0], light01), default, new Vector2(wind, 0f));
                }
                for (int k = 0; k < ring; k++) md.Tri(c, c + 1 + (k + 1) % ring, c + 1 + k);
            }
        }
        return md;
    }

    private static MeshData BuildMountains()
    {
        System.Random rng = new System.Random(Seed + 7);
        MeshData md = new MeshData();
        Color forest = new Color(0.3f, 0.48f, 0.3f);
        Color rock = new Color(0.55f, 0.56f, 0.62f);
        Color snow = new Color(0.96f, 0.97f, 1f);
        const int peaks = 15;
        const int rings = 12;
        const int segments = 28;
        for (int m = 0; m < peaks; m++)
        {
            float ang = (m + Rand(rng, -0.3f, 0.3f)) / peaks * Mathf.PI * 2f;
            float dist = Rand(rng, 330f, 520f);
            float height = Rand(rng, 90f, 235f);
            float baseR = Rand(rng, 110f, 180f);
            float seed = Rand(rng, 0f, 100f);
            Vector3 centre = new Vector3(Mathf.Cos(ang) * dist, -12f, Mathf.Sin(ang) * dist);
            List<Vector3> v = new List<Vector3>();
            List<int> t = new List<int>();
            for (int k = 0; k < rings; k++)
            {
                float f = (float)k / rings;
                for (int s = 0; s < segments; s++)
                {
                    float a = s * Mathf.PI * 2f / segments;
                    float ridge = Mathf.PerlinNoise(Mathf.Cos(a) * 1.6f + seed, Mathf.Sin(a) * 1.6f + f * 2f + seed);
                    float radius = baseR * (1f - f) * (0.7f + 0.6f * ridge);
                    float y = height * (1f - Mathf.Pow(1f - f, 1.6f)) * (0.85f + 0.3f * ridge * f);
                    v.Add(centre + new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius));
                }
            }
            v.Add(centre + Vector3.up * height * 1.02f);
            for (int k = 0; k < rings - 1; k++)
                for (int s = 0; s < segments; s++)
                {
                    int a = k * segments + s, b = k * segments + (s + 1) % segments;
                    t.AddRange(new[] { a, b + segments, b, a, a + segments, b + segments });
                }
            int tip = v.Count - 1;
            for (int s = 0; s < segments; s++)
                t.AddRange(new[] { (rings - 1) * segments + s, tip, (rings - 1) * segments + (s + 1) % segments });

            Mesh temp = new Mesh();
            temp.SetVertices(v);
            temp.SetTriangles(t, 0);
            temp.RecalculateNormals();
            Vector3[] normals = temp.normals;
            UnityEngine.Object.DestroyImmediate(temp);

            int start = md.Count;
            bool snowy = height > 170f;
            for (int i = 0; i < v.Count; i++)
            {
                float h = (v[i].y - centre.y) / height;
                Color c = Color.Lerp(forest, rock, Smooth(0.25f, 0.55f, h));
                if (snowy) c = Color.Lerp(c, snow, Smooth(0.72f, 0.82f, h + (Mathf.PerlinNoise(v[i].x * 0.03f, v[i].z * 0.03f) - 0.5f) * 0.15f));
                md.Add(v[i], normals[i], Albedo(c, 1f));
            }
            foreach (int i in t) md.tris.Add(start + i);
        }
        return md;
    }

    // ---- grass ----

    private static void BuildGrass(Transform parent, Material mat)
    {
        HashSet<string> written = new HashSet<string>();
        int totalBlades = 0;
        int chunks = Mathf.CeilToInt(GrassRadius / GrassChunk);
        for (int cz = -chunks; cz < chunks; cz++)
            for (int cx = -chunks; cx < chunks; cx++)
            {
                MeshData md = new MeshData();
                int blades = BuildGrassChunk(md, cx, cz);
                if (blades == 0) continue;
                totalBlades += blades;
                string name = $"Grass_{cx}_{cz}";
                Mesh mesh = md.ToMesh(name);
                Bounds b = mesh.bounds;
                b.Expand(1f);
                mesh.bounds = b;
                string path = $"{GrassDir}/{name}.asset";
                written.Add(path);
                AddRenderer(parent, name, SaveMesh(mesh, path), mat);
            }
        foreach (string guid in AssetDatabase.FindAssets("t:Mesh", new[] { GrassDir }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!written.Contains(path)) AssetDatabase.DeleteAsset(path);
        }
        Debug.Log($"[MeadowLevelBuilder] {totalBlades} grass blades in {written.Count} chunks, {trees.Count} trees");
    }

    private static int BuildGrassChunk(MeshData md, int cx, int cz)
    {
        System.Random rng = new System.Random(Seed + cx * 7919 + cz * 104729);
        int samples = Mathf.RoundToInt(GrassChunk * GrassChunk * GrassMaxDensity);
        int blades = 0;
        for (int i = 0; i < samples; i++)
        {
            float x = (cx + (float)rng.NextDouble()) * GrassChunk;
            float z = (cz + (float)rng.NextDouble()) * GrassChunk;
            float r = Mathf.Sqrt(x * x + z * z);
            double keep = rng.NextDouble();
            if (r > GrassRadius) continue;
            float density = Mathf.Lerp(GrassMaxDensity, GrassMinDensity, Smooth(4f, GrassRadius, r));
            if (keep * GrassMaxDensity > density) continue;

            float height = 0.3f * Rand(rng, 0.65f, 1.35f) * (0.7f + 0.8f * Mathf.PerlinNoise(x * 0.15f + 40f, z * 0.15f + 40f));
            float edge = RoadEdge(x, z);
            if (edge > 0.15f) continue;
            if (edge > -0.35f)
            {
                if (rng.NextDouble() < 0.5) continue;
                height *= 0.6f;
            }
            AddBlade(md, rng, x, z, height);
            blades++;
        }
        return blades;
    }

    private static void AddBlade(MeshData md, System.Random rng, float x, float z, float height)
    {
        Vector3 root = Ground(x, z);
        Vector3 normal = GroundNormal(x, z);
        float yaw = Rand(rng, 0f, Mathf.PI * 2f);
        Vector3 side = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
        Vector3 lean = new Vector3(-side.z, 0f, side.x) * (Rand(rng, -0.35f, 0.35f) * height)
            + new Vector3(Rand(rng, -0.1f, 0.1f), 0f, Rand(rng, -0.1f, 0.1f)) * height;
        float width = 0.05f * Rand(rng, 0.8f, 1.3f);
        float random = (float)rng.NextDouble();
        float light01 = 1f - Shadow(x, z);
        Vector2 uvRoot = new Vector2(root.x, root.z);
        Vector2 uvBlade = new Vector2(root.y, height);
        Color Data(float h) => new Color(h, random, light01, 1f);

        int k = md.Count;
        md.Add(root - side * width * 0.5f, normal, Data(0f), uvRoot, uvBlade);
        md.Add(root + side * width * 0.5f, normal, Data(0f), uvRoot, uvBlade);
        Vector3 mid = root + Vector3.up * height * 0.5f + lean * 0.25f;
        md.Add(mid - side * width * 0.4f, normal, Data(0.5f), uvRoot, uvBlade);
        md.Add(mid + side * width * 0.4f, normal, Data(0.5f), uvRoot, uvBlade);
        md.Add(root + Vector3.up * height + lean, normal, Data(1f), uvRoot, uvBlade);
        md.Tri(k, k + 2, k + 1);
        md.Tri(k + 1, k + 2, k + 3);
        md.Tri(k + 2, k + 4, k + 3);
    }

    // ---- sky and motes ----

    private static void BuildSky(Transform parent, Material mat)
    {
        GameObject sky = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sky.name = "Sky";
        UnityEngine.Object.DestroyImmediate(sky.GetComponent<Collider>());
        sky.transform.SetParent(parent, false);
        sky.transform.localScale = Vector3.one * SkyRadius * 2f;
        ConfigureRenderer(sky.GetComponent<MeshRenderer>(), mat);
    }

    private static void BuildMotes(Transform parent)
    {
        GameObject go = new GameObject("Motes");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 1.6f, 0f);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 12f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.055f);
        main.startColor = new Color(1f, 0.98f, 0.85f, 0.85f);
        main.maxParticles = 250;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 18f;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(26f, 3f, 26f);

        ParticleSystem.VelocityOverLifetimeModule velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(0.12f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.02f);
        velocity.z = new ParticleSystem.MinMaxCurve(0.05f);

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.15f;
        noise.frequency = 0.3f;

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = fade;

        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = MotesMaterial();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    // ---- materials ----

    private static Material LoadOrCreateMaterial(string name, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        string path = $"{GeneratedDir}/{name}.mat";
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

    private static void SetLighting(Material m)
    {
        m.SetVector("_SunDir", new Vector4(SunDir.x, SunDir.y, SunDir.z, 0f));
        m.SetColor("_SunColor", SunColor);
        m.SetColor("_ShadowColor", ShadowColor);
        m.SetColor("_HazeColor", hazeColor);
        m.SetFloat("_HazeStart", 30f);
        m.SetFloat("_HazeDensity", 0.004f);
        m.SetFloat("_HazeMax", 0.85f);
        m.SetColor("_GrassDark", GrassDark);
        m.SetColor("_GrassLight", GrassLight);
        m.SetColor("_GrassDry", GrassDry);
        m.SetVector("_WindDir", new Vector4(WindDir.x, WindDir.y, 0f, 0f));
        m.SetFloat("_GustScale", 0.06f);
        m.SetFloat("_GustSpeed", 0.35f);
    }

    private static Material GroundMaterial(Texture2D mask)
    {
        Material m = LoadOrCreateMaterial("Ground", "RingLevels/Meadow/Ground");
        SetLighting(m);
        m.SetTexture("_Mask", mask);
        m.SetFloat("_MaskRange", MaskRange);
        m.SetFloat("_RoadHalfWidth", RoadHalfWidth(0f));
        m.SetColor("_DirtColor", new Color(0.72f, 0.56f, 0.38f));
        m.SetColor("_DirtLight", new Color(0.86f, 0.73f, 0.53f));
        m.SetColor("_DirtDark", new Color(0.52f, 0.38f, 0.26f));
        return m;
    }

    private static Material GrassMaterial()
    {
        Material m = LoadOrCreateMaterial("Grass", "RingLevels/Meadow/Grass");
        SetLighting(m);
        m.SetColor("_TipColor", GrassTip);
        m.SetFloat("_RootDarken", 0.72f);
        m.SetColor("_GustTint", new Color(0.92f, 0.96f, 0.62f));
        m.SetFloat("_FadeStart", GrassRadius - 12f);
        m.SetFloat("_FadeEnd", GrassRadius - 1f);
        m.SetFloat("_Sway", 0.05f);
        m.SetFloat("_WindStrength", 0.35f);
        return m;
    }

    private static Material ToonMaterial(string name, float rampCenter, float rampSoftness, float rim, CullMode cull)
    {
        Material m = LoadOrCreateMaterial(name, "RingLevels/Meadow/Toon");
        SetLighting(m);
        m.SetFloat("_RampCenter", rampCenter);
        m.SetFloat("_RampSoftness", rampSoftness);
        m.SetColor("_RimColor", new Color(1f, 0.97f, 0.85f));
        m.SetFloat("_RimStrength", rim);
        m.SetFloat("_Cull", (float)cull);
        return m;
    }

    private static Material SkyMaterial(Texture2D panorama)
    {
        Material m = LoadOrCreateMaterial("Sky", "RingLevels/Meadow/Sky");
        m.SetTexture("_MainTex", panorama);
        m.SetColor("_Tint", Color.white);
        m.SetFloat("_Exposure", 1f);
        m.SetFloat("_Rotation", SkyRotation);
        return m;
    }

    private static Texture2D ImportSkyTexture()
    {
        TextureImporter importer = AssetImporter.GetAtPath(SkyTexturePath) as TextureImporter;
        if (importer == null) throw new Exception("Missing sky texture " + SkyTexturePath);
        importer.textureType = TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.sRGBTexture = true;
        importer.mipmapEnabled = true;
        importer.wrapModeU = TextureWrapMode.Repeat;
        importer.wrapModeV = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.maxTextureSize = 4096;
        // smooth sky gradients band badly with the default compression
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(SkyTexturePath);
    }

    // Distant hills and mountains fade into this, so it has to match the panorama just above its horizon.
    private static Color HorizonColor(string path)
    {
        Texture2D tex = new Texture2D(2, 2);
        tex.LoadImage(File.ReadAllBytes(path));
        int fromRow = Mathf.RoundToInt(tex.height * 0.5f);
        int toRow = Mathf.RoundToInt(tex.height * 0.54f);
        Color sum = Color.black;
        int count = 0;
        for (int y = fromRow; y < toRow; y++)
            for (int x = 0; x < tex.width; x += 4)
            {
                sum += tex.GetPixel(x, y);
                count++;
            }
        UnityEngine.Object.DestroyImmediate(tex);
        Color avg = sum / count;
        avg.a = 1f;
        return avg;
    }

    private static Material MotesMaterial()
    {
        Material m = LoadOrCreateMaterial("Motes", "Legacy Shaders/Particles/Alpha Blended");
        m.SetTexture("_MainTex", AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd"));
        m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        return m;
    }

    // ---- scene helpers ----

    private static Transform AddGroup(Transform parent, string name)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static GameObject AddRenderer(Transform parent, string name, Mesh mesh, Material mat)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        ConfigureRenderer(go.AddComponent<MeshRenderer>(), mat);
        return go;
    }

    private static void ConfigureRenderer(MeshRenderer r, Material mat)
    {
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    // Overwrites in place so the scene keeps its references to the asset.
    private static Mesh SaveMesh(Mesh mesh, string path)
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
        EditorUtility.CopySerialized(mesh, existing);
        UnityEngine.Object.DestroyImmediate(mesh);
        EditorUtility.SetDirty(existing);
        return existing;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
#endif
