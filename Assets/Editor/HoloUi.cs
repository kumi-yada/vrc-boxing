#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// The holographic UI kit shared by the hand menu and the training stations.
// Place() positions relative to the parent's bottom centre.
public static class HoloUi
{
    public const string FontPath = "Assets/UI/Audiowide-Regular SDF.asset";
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
        public bool Overlay;
        public Material Text, Panel, Glow;
        public Sprite Fill, Frame, Grid, Ring, Beam, Disc;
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
            Disc = GetSprite("HoloDisc", 128, DiscAlpha, Vector4.zero, false),
        };
    }

    // The same kit drawn on top of everything, for head-locked HUDs that must stay visible through walls,
    // the floor (push-ups, planks) and the player's own avatar. Shares the kit's font and sprites.
    public static HoloKit OverlayKit(HoloKit kit)
    {
        return new HoloKit
        {
            Font = kit.Font,
            Overlay = true,
            Text = GetHoloTextMaterial(kit.Font, true),
            Panel = GetHoloMaterial("HoloPanelOverlay", false, true),
            Glow = GetHoloMaterial("HoloGlowOverlay", true, true),
            Fill = kit.Fill,
            Frame = kit.Frame,
            Grid = kit.Grid,
            Ring = kit.Ring,
            Beam = kit.Beam,
            Disc = kit.Disc,
        };
    }

    public const int PipCount = 5;
    public static float PipRestAlpha(int i) { return 0.9f - i * 0.17f; }

    // A free-standing station display laid out in hand-menu units (the hand menu is 240x220) and scaled up as a whole,
    // so frames, corners and dividers keep the hand menu's proportions at any size.
    public static RectTransform Board(HoloKit kit, Transform parent, string name, Vector3 position, Quaternion rotation,
        Vector2 size, float metersPerUnit, string title, float bodySize, out TextMeshProUGUI body)
    {
        RectTransform board = BoardFrame(kit, parent, name, position, rotation, size, metersPerUnit, !string.IsNullOrEmpty(title), title, out _);
        float top = string.IsNullOrEmpty(title) ? 12f : 42f;
        float bottom = 20f;

        body = AddLabel(kit, Inset(NewUi("Body", board), 12f, bottom, 12f, top), bodySize, TextColor, TextAlignmentOptions.Center);
        body.richText = true;
        return board;
    }

    // The part every station display shares, without a body: the placed world canvas with the panel chrome, the title
    // (`header`, set to `title`) over a divider when `withHeader`, and the pips. Displays with their own content, such
    // as the combo marquee, build on it.
    public static RectTransform BoardFrame(HoloKit kit, Transform parent, string name, Vector3 position, Quaternion rotation,
        Vector2 size, float metersPerUnit, bool withHeader, string title, out TextMeshProUGUI header)
    {
        RectTransform board = NewWorldCanvas(name, parent, size, new Vector2(0.5f, 0.5f), metersPerUnit);
        board.localPosition = position;
        board.localRotation = rotation;
        AddPanelChrome(kit, board);

        header = null;
        if (withHeader)
        {
            header = AddLabel(kit, Place(NewUi("Title", board), 0f, size.y - 20f, size.x - 30f, 18f), 15f, AccentTextColor, TextAlignmentOptions.Center);
            header.fontStyle = FontStyles.Bold;
            header.characterSpacing = 12f;
            header.text = title;
            AddDivider(kit, board, size.y - 34f, size.x - 24f);
        }

        AddPips(kit, board);
        return board;
    }

    public const float PipSize = 4f, PipSpacing = 7f, PipMarginRight = 10f, PipMarginBottom = 9f;

    // The row of squares in a board's bottom right: an instance of the shared HoloPips prefab (children Pip0.., animated by
    // its HoloPips script) anchored to the corner, so any board size works. The station selector starts the chase while calibrating.
    public static RectTransform AddPips(HoloKit kit, RectTransform board)
    {
        RectTransform pips = InstantiateKitPrefab(kit, "HoloPips", board, root => PipsRoot(root), BuildPips);
        pips.name = "Pips";
        return PipsRoot(pips);
    }

    private static RectTransform PipsRoot(RectTransform rt)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-PipMarginRight, PipMarginBottom);
        rt.sizeDelta = new Vector2((PipCount - 1) * PipSpacing + PipSize, PipSize);
        return rt;
    }

    private static void BuildPips(HoloKit kit, RectTransform root)
    {
        var squares = new Image[PipCount];
        for (int i = 0; i < PipCount; i++)
        {
            RectTransform pip = Anchored(NewUi("Pip" + i, root), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(PipSize, PipSize));
            pip.anchoredPosition = new Vector2(PipSize * 0.5f + i * PipSpacing, 0f);
            squares[i] = AddImage(pip, kit.Glow, WithAlpha(Cyan, PipRestAlpha(i)));
        }

        HoloPips chase = UdonSharpUndo.AddComponent<HoloPips>(root.gameObject);
        chase.pips = squares;
        chase.restAlpha = PipRestAlpha(0);
        chase.restStep = PipRestAlpha(0) - PipRestAlpha(1);
        UdonSharpEditorUtility.CopyProxyToUdon(chase);
    }

    // Rotation that turns a canvas at `position` to face a player standing at `viewer` (canvases face along -z).
    public static Quaternion Facing(Vector3 position, Vector3 viewer)
    {
        Vector3 away = position - viewer;
        away.y = 0f;
        return Quaternion.LookRotation(away, Vector3.up);
    }

    // The panel frame (background, grid, frame, corner brackets) is built once into a prefab per kit variant and then
    // instantiated, stretched over `area`, wherever a panel needs it, instead of being rebuilt each time. It is
    // size-independent: everything is anchored to the edges. Delete the prefab to regenerate it after tuning the look.
    public static void AddPanelChrome(HoloKit kit, RectTransform area)
    {
        Stretch(InstantiateKitPrefab(kit, "HoloPanelChrome", area, Stretch, BuildPanelChrome));
    }

    // An instance of the kit's shared prefab `name` (the overlay kit has its own copy, name + "Overlay") under `parent`.
    // The prefab is built on first use: `shape` sizes its new root, `build` fills it with the kit's materials.
    private static RectTransform InstantiateKitPrefab(HoloKit kit, string name, Transform parent,
        Func<RectTransform, RectTransform> shape, Action<HoloKit, RectTransform> build)
    {
        string path = $"{KitRoot}/{name}{(kit.Overlay ? "Overlay" : "")}.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            RectTransform root = shape(NewUi(name, null));
            build(kit, root);
            prefab = PrefabUtility.SaveAsPrefabAsset(root.gameObject, path);
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }
        return (RectTransform)((GameObject)PrefabUtility.InstantiatePrefab(prefab, parent)).transform;
    }

    private static void BuildPanelChrome(HoloKit kit, RectTransform area)
    {
        AddSliced(Stretch(NewUi("Background", area)), kit.Panel, kit.Fill, PanelColor, PanelSliceScale);
        Image grid = AddImage(Inset(NewUi("Grid", area), 5f), kit.Glow, WithAlpha(Cyan, 0.05f));
        grid.sprite = kit.Grid;
        grid.type = Image.Type.Tiled;
        grid.pixelsPerUnitMultiplier = 2f;
        AddSliced(Stretch(NewUi("Frame", area)), kit.Glow, kit.Frame, WithAlpha(Cyan, 0.7f), PanelSliceScale);

        AddCorners(kit, area);
    }

    public const float CornerLength = 16f, CornerThickness = 1.2f, CornerGap = 3f;

    // The four corner brackets of `area`, instances of the shared HoloCorner prefab (Corner0..3: bottom left, bottom
    // right, top left, top right) set just outside the edges. Used by the panel chrome.
    public static void AddCorners(HoloKit kit, RectTransform area)
    {
        float[] angles = { 0f, 90f, 270f, 180f };
        for (int i = 0; i < 4; i++)
        {
            Vector2 corner = new Vector2(i % 2, i / 2);
            RectTransform bracket = InstantiateKitPrefab(kit, "HoloCorner", area, root => Place(root, 0f, 0f, CornerLength, CornerLength), BuildCorner);
            bracket.name = "Corner" + i;
            bracket.anchorMin = corner;
            bracket.anchorMax = corner;
            bracket.pivot = Vector2.zero;
            bracket.anchoredPosition = new Vector2(corner.x * 2f - 1f, corner.y * 2f - 1f) * CornerGap;
            bracket.localRotation = Quaternion.Euler(0f, 0f, angles[i]);
        }
    }

    // One bracket in its bottom left form, its two bars running right and up from the root's pivot (the root's
    // bottom left); the instances turn it by multiples of 90° for the other corners.
    private static void BuildCorner(HoloKit kit, RectTransform root)
    {
        root.pivot = Vector2.zero;
        AddCornerBar(kit, root, "H", new Vector2(CornerLength, CornerThickness));
        AddCornerBar(kit, root, "V", new Vector2(CornerThickness, CornerLength));
    }

    private static void AddCornerBar(HoloKit kit, RectTransform root, string name, Vector2 size)
    {
        RectTransform bar = NewUi(name, root);
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = Vector2.zero;
        bar.pivot = Vector2.zero;
        bar.anchoredPosition = Vector2.zero;
        bar.sizeDelta = size;
        AddImage(bar, kit.Glow, Cyan);
    }

    // The dial's proportions, as fractions of its size: the hole in the middle of the fill band, how far the ticks'
    // centres sit from the dial's centre, the ticks' and the knob's sizes.
    public const float DialHoleRatio = 0.71f;
    public const int DialTickCount = 12;
    private const float DialTickRadius = 0.552f;
    private static readonly Vector2 DialMajorTick = new Vector2(0.017f, 0.075f);
    private static readonly Vector2 DialMinorTick = new Vector2(0.017f, 0.044f);
    private const float DialKnobSize = 0.15f;

    // A break dial `size` units across centred at (x, y) of `parent`: a radial fill band (Track, Fill, Hole on top),
    // twelve ticks and a Knob at the end of the fill on a KnobPivot turned about the centre. An instance of the shared
    // HoloDial prefab; its parts are anchored in fractions of the dial, so any size works. DialFill and DialKnobPivot
    // find the parts a script drives.
    public static RectTransform AddDial(HoloKit kit, RectTransform parent, float x, float y, float size)
    {
        RectTransform dial = InstantiateKitPrefab(kit, "HoloDial", parent, root => Place(root, 0f, 0f, 100f, 100f), BuildDial);
        dial.name = "Dial";
        Place(dial, x, y, size, size);
        // Fields set on a prefab instance by script are only saved once recorded as overrides.
        PrefabUtility.RecordPrefabInstancePropertyModifications(dial.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(dial);
        return dial;
    }

    public static Image DialFill(RectTransform dial)
    {
        return dial.Find("Fill").GetComponent<Image>();
    }

    public static RectTransform DialKnobPivot(RectTransform dial)
    {
        return (RectTransform)dial.Find("KnobPivot");
    }

    private static void BuildDial(HoloKit kit, RectTransform root)
    {
        AddImage(Stretch(NewUi("Track", root)), kit.Glow, WithAlpha(Cyan, 0.12f)).sprite = kit.Disc;
        Image fill = AddImage(Stretch(NewUi("Fill", root)), kit.Glow, WithAlpha(Cyan, 0.75f));
        fill.sprite = kit.Disc;
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 1f / 3f;
        RectTransform hole = Fraction(NewUi("Hole", root), new Vector2(0.5f, 0.5f), new Vector2(DialHoleRatio, DialHoleRatio));
        AddImage(hole, kit.Panel, WithAlpha(PanelColor, 0.95f)).sprite = kit.Disc;

        // Each tick is an instance of the shared HoloDialTick prefab (one glowing bar), clockwise from the top, turned to
        // point outwards; every third is a major tick, longer and brighter. The dial is square, so a bar anchored in
        // fractions keeps its shape when turned.
        for (int i = 0; i < DialTickCount; i++)
        {
            bool major = i % 3 == 0;
            float angle = 360f * i / DialTickCount;
            Vector2 centre = new Vector2(0.5f, 0.5f)
                             + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * DialTickRadius;
            RectTransform tick = InstantiateKitPrefab(kit, "HoloDialTick", root, r => Place(r, 0f, 0f, 1f, 4f), BuildDialTick);
            tick.name = "Tick" + i;
            Fraction(tick, centre, major ? DialMajorTick : DialMinorTick);
            tick.localRotation = Quaternion.Euler(0f, 0f, -angle);
            Image image = tick.GetComponent<Image>();
            image.color = WithAlpha(Cyan, major ? 0.8f : 0.45f);
            PrefabUtility.RecordPrefabInstancePropertyModifications(tick);
            PrefabUtility.RecordPrefabInstancePropertyModifications(image);
        }

        RectTransform knobPivot = Stretch(NewUi("KnobPivot", root));
        knobPivot.localRotation = Quaternion.Euler(0f, 0f, -120f);
        RectTransform knob = Fraction(NewUi("Knob", knobPivot), new Vector2(0.5f, 0.5f + (1f + DialHoleRatio) * 0.25f),
            new Vector2(DialKnobSize, DialKnobSize));
        AddImage(knob, kit.Glow, TextColor).sprite = kit.Disc;
    }

    private static void BuildDialTick(HoloKit kit, RectTransform root)
    {
        AddImage(root, kit.Glow, Cyan);
    }

    // Spans `size` (fractions of the parent) centred on `centre` (a fraction of the parent), so it scales with it.
    private static RectTransform Fraction(RectTransform rt, Vector2 centre, Vector2 size)
    {
        rt.anchorMin = centre - size * 0.5f;
        rt.anchorMax = centre + size * 0.5f;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    public const float DividerHeight = 3f;

    // A horizontal rule `width` wide centred at height y of `parent`: a thin line with a bright core and a dot at each
    // end. Instances of the shared HoloDivider prefab, whose parts are anchored to the root, so any width works.
    public static RectTransform AddDivider(HoloKit kit, RectTransform parent, float y, float width)
    {
        RectTransform divider = InstantiateKitPrefab(kit, "HoloDivider", parent, root => Place(root, 0f, 0f, 100f, DividerHeight), BuildDivider);
        divider.name = "Divider";
        return Place(divider, 0f, y, width, DividerHeight);
    }

    private static void BuildDivider(HoloKit kit, RectTransform root)
    {
        RectTransform line = Anchored(NewUi("Line", root), new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 0.6f));
        AddImage(line, kit.Glow, WithAlpha(Cyan, 0.35f));
        AddImage(Anchored(NewUi("Core", root), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(48f, 1.6f)), kit.Glow, Cyan);
        AddImage(Anchored(NewUi("EndL", root), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(3f, 3f)), kit.Glow, Cyan);
        AddImage(Anchored(NewUi("EndR", root), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(3f, 3f)), kit.Glow, Cyan);
    }

    // Anchored at the given edge points of its parent, centred on them, `size` big (a zero x stretches between them).
    private static RectTransform Anchored(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 size)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = size;
        return rt;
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

    private static Material GetHoloMaterial(string name, bool additive, bool overlay = false)
    {
        Shader shader = Shader.Find("HomeGym/HoloUI");
        if (shader == null) throw new Exception("Missing shader HomeGym/HoloUI");
        Material material = LoadOrCreateMaterial(name, () => new Material(shader));
        material.shader = shader;
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        material.SetFloat("_ZTest", (float)(overlay ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
        material.renderQueue = overlay ? (int)UnityEngine.Rendering.RenderQueue.Overlay : -1;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material GetHoloTextMaterial(TMP_FontAsset font, bool overlay = false)
    {
        Shader shader = Shader.Find(overlay ? "TextMeshPro/Distance Field Overlay" : "TextMeshPro/Distance Field");
        if (shader == null) throw new Exception("Missing TMP distance field shader");
        Material material = LoadOrCreateMaterial(overlay ? "HoloTextOverlay" : "HoloText", () => new Material(font.material));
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

    // Solid out to two thirds of the radius, then a soft falloff to the edge.
    private static float DiscAlpha(float x, float y)
    {
        float r = new Vector2(x - 64f, y - 64f).magnitude / 64f;
        float k = Mathf.Clamp01((1f - r) / 0.35f);
        return k * k * (3f - 2f * k);
    }

    // Brightest at the wrist (bottom), fading toward the panel.
    private static float BeamAlpha(float x, float y)
    {
        float across = 1f - Mathf.Abs(x / 32f - 1f);
        return Mathf.Pow(across, 1.5f) * Mathf.Lerp(1f, 0.25f, y / 64f);
    }
}
#endif
