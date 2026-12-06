#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// The holographic UI kit shared by the hand menu and the training stations.
// Place() positions relative to the parent's bottom centre.
public static class HoloUi
{
    public const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
    public const int UiLayer = 5;
    public const float Mm = 0.001f;
    public const float PanelSliceScale = 2.5f;
    public const float PadSliceScale = 5f;
    private const string KitRoot = "Assets/HomeGym";
    private const string MaterialsRoot = KitRoot + "/Materials";

    public static readonly Color Cyan = new Color(0.3f, 0.9f, 1f, 1f);
    public static readonly Color PanelColor = new Color(0.015f, 0.06f, 0.1f, 0.78f);
    public static readonly Color TextColor = new Color(0.86f, 0.97f, 1f, 1f);
    public static readonly Color DimTextColor = new Color(0.3f, 0.9f, 1f, 0.6f);
    public static readonly Color AccentTextColor = new Color(0.5f, 0.95f, 1f, 1f);
    public static readonly Color GoColor = new Color(0.3f, 1f, 0.65f, 1f);
    public static readonly Color StopColor = new Color(1f, 0.32f, 0.42f, 1f);

    public class HoloKit
    {
        public TMP_FontAsset Font;
        public Material Text, Panel, Glow;
        public Sprite Fill, Frame, Grid, Ring, Beam;
    }

    public static HoloKit LoadKit()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new Exception("Missing " + FontPath);
        return new HoloKit
        {
            Font = font,
            Text = GetHoloTextMaterial(font),
            Panel = GetHoloMaterial("HoloPanel", false),
            Glow = GetHoloMaterial("HoloGlow", true),
            Fill = GetSprite("HoloFill", 64, (x, y) => Mathf.Clamp01(Chamfer(x, y, 64f, 14f) + 0.5f), new Vector4(20, 20, 20, 20), false),
            Frame = GetSprite("HoloFrame", 64, FrameAlpha, new Vector4(20, 20, 20, 20), false),
            Grid = GetSprite("HoloGrid", 32, GridAlpha, Vector4.zero, true),
            Ring = GetSprite("HoloRing", 256, RingAlpha, Vector4.zero, false),
            Beam = GetSprite("HoloBeam", 64, BeamAlpha, Vector4.zero, false),
        };
    }

    // A free-standing station display laid out in hand-menu units (the hand menu is 240x220) and scaled up as a whole,
    // so frames, corners and dividers keep the hand menu's proportions at any size.
    public static RectTransform Board(HoloKit kit, Transform parent, string name, Vector3 position, Quaternion rotation,
        Vector2 size, float metersPerUnit, string title, string footer, float bodySize, out TextMeshProUGUI body)
    {
        RectTransform board = NewWorldCanvas(name, parent, size, new Vector2(0.5f, 0.5f), metersPerUnit);
        board.localPosition = position;
        board.localRotation = rotation;
        AddPanelChrome(kit, board);

        float top = 12f;
        if (!string.IsNullOrEmpty(title))
        {
            TextMeshProUGUI header = AddLabel(kit, Place(NewUi("Title", board), 0f, size.y - 20f, size.x - 30f, 18f), 15f, AccentTextColor, TextAlignmentOptions.Center);
            header.fontStyle = FontStyles.Bold;
            header.characterSpacing = 12f;
            header.text = title;
            AddDivider(kit, board, size.y - 34f, size.x - 24f);
            top = 42f;
        }

        float bottom = 12f;
        if (!string.IsNullOrEmpty(footer))
        {
            TextMeshProUGUI foot = AddLabel(kit, Place(NewUi("Footer", board), -20f, 11f, size.x - 80f, 7f), 6f, DimTextColor, TextAlignmentOptions.Left);
            foot.characterSpacing = 8f;
            foot.text = footer;
            for (int i = 0; i < 5; i++)
                Place(AddImage(NewUi("Pip" + i, board), kit.Glow, WithAlpha(Cyan, 0.9f - i * 0.17f)).rectTransform, size.x * 0.5f - 40f + i * 7f, 11f, 4f, 4f);
            bottom = 20f;
        }

        body = AddLabel(kit, Inset(NewUi("Body", board), 12f, bottom, 12f, top), bodySize, TextColor, TextAlignmentOptions.Center);
        body.richText = true;
        return board;
    }

    // A punchable holo button in hand-menu units: the plain root carries the trigger collider and scripts, the canvas face sits on it.
    public static GameObject PunchButton(HoloKit kit, Transform parent, string name, Vector3 position, Quaternion rotation,
        Vector2 size, float metersPerUnit, string text, Color accent, out Image fill, out Image frame)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = position;
        root.transform.localRotation = rotation;

        // deep enough that a fast fist can't pass through between two physics frames
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(size.x * metersPerUnit, size.y * metersPerUnit, 0.16f);
        box.center = new Vector3(0f, 0f, 0.04f);

        RectTransform face = NewWorldCanvas("Face", root.transform, size, new Vector2(0.5f, 0.5f), metersPerUnit);
        fill = AddSliced(Stretch(NewUi("Fill", face)), kit.Panel, kit.Fill, new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.45f), PadSliceScale);
        frame = AddSliced(Stretch(NewUi("Frame", face)), kit.Glow, kit.Frame, WithAlpha(accent, 0.7f), PadSliceScale);

        RectTransform tick = NewUi("Tick", face);
        tick.anchorMin = new Vector2(0f, 0.25f);
        tick.anchorMax = new Vector2(0f, 0.75f);
        tick.pivot = new Vector2(0f, 0.5f);
        tick.anchoredPosition = new Vector2(3f, 0f);
        tick.sizeDelta = new Vector2(1.5f, 0f);
        AddImage(tick, kit.Glow, WithAlpha(accent, 0.9f));

        TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", face), 6f, 2f, 4f, 2f), size.y * 0.45f, TextColor, TextAlignmentOptions.Center);
        label.text = text;
        label.fontStyle = FontStyles.Bold;
        label.characterSpacing = 4f;
        return root;
    }

    // Rotation that turns a canvas at `position` to face a player standing at `viewer` (canvases face along -z).
    public static Quaternion Facing(Vector3 position, Vector3 viewer)
    {
        Vector3 away = position - viewer;
        away.y = 0f;
        return Quaternion.LookRotation(away, Vector3.up);
    }

    public static void AddPanelChrome(HoloKit kit, RectTransform area)
    {
        AddSliced(Stretch(NewUi("Background", area)), kit.Panel, kit.Fill, PanelColor, PanelSliceScale);
        Image grid = AddImage(Inset(NewUi("Grid", area), 5f), kit.Glow, WithAlpha(Cyan, 0.05f));
        grid.sprite = kit.Grid;
        grid.type = Image.Type.Tiled;
        grid.pixelsPerUnitMultiplier = 2f;
        AddSliced(Stretch(NewUi("Frame", area)), kit.Glow, kit.Frame, WithAlpha(Cyan, 0.7f), PanelSliceScale);

        const float length = 16f, thickness = 1.2f, gap = 3f;
        for (int i = 0; i < 4; i++)
        {
            Vector2 corner = new Vector2(i % 2, i / 2);
            Vector2 outward = new Vector2(corner.x * 2f - 1f, corner.y * 2f - 1f) * gap;
            AddCornerBar(kit, area, "Corner" + i + "H", corner, outward, new Vector2(length, thickness));
            AddCornerBar(kit, area, "Corner" + i + "V", corner, outward, new Vector2(thickness, length));
        }
    }

    private static void AddCornerBar(HoloKit kit, RectTransform area, string name, Vector2 corner, Vector2 offset, Vector2 size)
    {
        RectTransform bar = NewUi(name, area);
        bar.anchorMin = corner;
        bar.anchorMax = corner;
        bar.pivot = corner;
        bar.anchoredPosition = offset;
        bar.sizeDelta = size;
        AddImage(bar, kit.Glow, Cyan);
    }

    public static void AddDivider(HoloKit kit, RectTransform parent, float y, float width)
    {
        Place(AddImage(NewUi("Divider", parent), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform, 0f, y, width, 0.6f);
        Place(AddImage(NewUi("DividerCore", parent), kit.Glow, Cyan).rectTransform, 0f, y, 48f, 1.6f);
        Place(AddImage(NewUi("DividerEndL", parent), kit.Glow, Cyan).rectTransform, -width * 0.5f, y, 3f, 3f);
        Place(AddImage(NewUi("DividerEndR", parent), kit.Glow, Cyan).rectTransform, width * 0.5f, y, 3f, 3f);
    }

    public static RectTransform NewWorldCanvas(string name, Transform parent, Vector2 size, Vector2 pivot, float scale)
    {
        RectTransform rt = NewUi(name, parent);
        rt.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        rt.pivot = pivot;
        rt.sizeDelta = size;
        rt.localPosition = Vector3.zero;
        rt.localRotation = Quaternion.identity;
        rt.localScale = Vector3.one * scale;
        return rt;
    }

    public static RectTransform NewUi(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = UiLayer;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    public static RectTransform Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    public static RectTransform Place(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
        return rt;
    }

    public static RectTransform Inset(RectTransform rt, float all)
    {
        return Inset(rt, all, all, all, all);
    }

    public static RectTransform Inset(RectTransform rt, float left, float bottom, float right, float top)
    {
        Stretch(rt);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
        return rt;
    }

    public static Image AddImage(RectTransform rt, Material material, Color color)
    {
        Image image = rt.gameObject.AddComponent<Image>();
        image.material = material;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    public static Image AddSliced(RectTransform rt, Material material, Sprite sprite, Color color, float sliceScale)
    {
        Image image = AddImage(rt, material, color);
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = sliceScale;
        return image;
    }

    public static TextMeshProUGUI AddLabel(HoloKit kit, RectTransform rt, float size, Color color, TextAlignmentOptions alignment)
    {
        TextMeshProUGUI text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = kit.Font;
        text.fontSharedMaterial = kit.Text;
        text.enableAutoSizing = true;
        text.fontSizeMax = size;
        text.fontSizeMin = size * 0.5f;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.text = "";
        return text;
    }

    public static Color WithAlpha(Color color, float alpha)
    {
        color.a = alpha;
        return color;
    }

    private static Material GetHoloMaterial(string name, bool additive)
    {
        Shader shader = Shader.Find("HomeGym/HoloUI");
        if (shader == null) throw new Exception("Missing shader HomeGym/HoloUI");
        Material material = LoadOrCreateMaterial(name, () => new Material(shader));
        material.shader = shader;
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material GetHoloTextMaterial(TMP_FontAsset font)
    {
        Shader shader = Shader.Find("TextMeshPro/Distance Field");
        if (shader == null) throw new Exception("Missing TMP distance field shader");
        Material material = LoadOrCreateMaterial("HoloText", () => new Material(font.material));
        material.shader = shader;
        material.SetTexture("_MainTex", font.material.GetTexture("_MainTex"));
        material.EnableKeyword("GLOW_ON");
        material.SetColor("_GlowColor", WithAlpha(Cyan, 0.5f));
        material.SetFloat("_GlowOffset", 0f);
        material.SetFloat("_GlowInner", 0.05f);
        material.SetFloat("_GlowOuter", 0.25f);
        material.SetFloat("_GlowPower", 0.6f);
        ShaderUtilities.UpdateShaderRatios(material);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material LoadOrCreateMaterial(string name, Func<Material> create)
    {
        if (!AssetDatabase.IsValidFolder(MaterialsRoot)) AssetDatabase.CreateFolder(KitRoot, "Materials");
        string path = $"{MaterialsRoot}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = create();
        material.name = name;
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // Holo sprites are drawn procedurally so the look can be tuned here without an image editor.
    private static Sprite GetSprite(string name, int size, Func<float, float, float> alpha, Vector4 border, bool tiled)
    {
        if (!AssetDatabase.IsValidFolder(MaterialsRoot)) AssetDatabase.CreateFolder(KitRoot, "Materials");
        string path = $"{MaterialsRoot}/{name}.png";
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(x + 0.5f, y + 0.5f)) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        texture.SetPixels32(pixels);
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spriteBorder = border;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.wrapMode = tiled ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Trilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null) throw new Exception("Failed to import " + path);
        return sprite;
    }

    // Signed distance (pixels, positive inside) to a square with its corners cut at 45°.
    private static float Chamfer(float x, float y, float size, float cut)
    {
        float dx = Mathf.Min(x - 1f, size - 1f - x);
        float dy = Mathf.Min(y - 1f, size - 1f - y);
        return Mathf.Min(Mathf.Min(dx, dy), (dx + dy - cut) * 0.70710678f);
    }

    private static float FrameAlpha(float x, float y)
    {
        const float line = 3f;
        float d = Chamfer(x, y, 64f, 14f);
        float inside = Mathf.Clamp01(d + 0.5f);
        float edge = Mathf.Clamp01(line + 0.5f - d);
        float innerGlow = 0.3f * Mathf.Exp(-(d - line) / 3f);
        return inside * Mathf.Max(edge, innerGlow);
    }

    private static float GridAlpha(float x, float y)
    {
        bool line = x < 1f || y < 1f;
        bool node = (x < 3f || x > 31f) && (y < 3f || y > 31f);
        return node ? 1f : line ? 0.5f : 0f;
    }

    private static float RingAlpha(float x, float y)
    {
        Vector2 p = new Vector2(x - 128f, y - 128f) / 128f;
        float r = p.magnitude;
        float px = 1f / 128f;
        float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / (px * 1.5f));
        float inner = 0.35f * Mathf.Clamp01(1f - Mathf.Abs(r - 0.74f) / px);

        float angle = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg + 360f;
        float minor = Mathf.Repeat(angle, 6f);
        float major = Mathf.Repeat(angle, 30f);
        bool majorTick = Mathf.Min(major, 30f - major) < 1f && r > 0.86f && r < 0.99f;
        bool minorTick = Mathf.Min(minor, 6f - minor) < 0.6f && r > 0.89f && r < 0.95f;
        float ticks = majorTick ? 1f : minorTick ? 0.55f : 0f;
        return Mathf.Max(Mathf.Max(ring, inner), ticks);
    }

    // Brightest at the wrist (bottom), fading toward the panel.
    private static float BeamAlpha(float x, float y)
    {
        float across = 1f - Mathf.Abs(x / 32f - 1f);
        return Mathf.Pow(across, 1.5f) * Mathf.Lerp(1f, 0.25f, y / 64f);
    }
}
#endif
