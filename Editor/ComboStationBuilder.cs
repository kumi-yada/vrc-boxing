#if UNITY_EDITOR
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Builds the Combo Cutter mode of the training station (TrainingStationBuilder): the frozen holo coach with its
// punch zone, the START pad, the cue player and the marquee.
public static class ComboStationBuilder
{
    private const string MaterialDir = "Assets/Materials/ComboStation";

    // the punch zone keeps its original reach, which now puts it on the coach's chest behind its guard
    private const float ZoneDistance = 0.73f;

    public static ComboStationManager BuildMode(Transform station, HoloUi.HoloKit kit, StationPlayArea playArea, out GameObject startPadGo, out Renderer[] dummyLook)
    {
        Directory.CreateDirectory(MaterialDir);
        Material zoneMat = FadeMaterial("Zone", new Color(0.1f, 0.3f, 0.35f, 0.15f), 1f);

        GameObject root = new GameObject("Combo");
        root.transform.SetParent(station, false);
        ComboStationManager manager = UdonSharpUndo.AddComponent<ComboStationManager>(root);
        ComboCuePlayer cues = UdonSharpUndo.AddComponent<ComboCuePlayer>(root);
        AudioSource audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 1f;
        audio.minDistance = 1.5f;
        audio.maxDistance = 10f;
        audio.rolloffMode = AudioRolloffMode.Linear;
        WireCues(cues, audio);

        // the coach faces -z, toward the player standing on the mat at the origin
        DummyModel.StationPlacement(out float scale, out Quaternion yaw, out Vector3 rootPos);
        Vector3 coachPos = new Vector3(rootPos.x, 0f, rootPos.z);
        GameObject coachGo = new GameObject("HoloCoach");
        coachGo.transform.SetParent(root.transform, false);
        coachGo.transform.localPosition = coachPos;
        GameObject body = new GameObject("Body");
        body.transform.SetParent(coachGo.transform, false);
        Transform b = body.transform;
        Transform head = BuildCoachModel(b, scale, yaw, out Renderer[] coachRenderers);

        ComboHoloCoach coach = UdonSharpUndo.AddComponent<ComboHoloCoach>(coachGo);
        coach.head = head;
        coach.bodyRenderers = coachRenderers;

        GameObject zoneGo = Primitive(PrimitiveType.Cube, "TargetZone", b, new Vector3(-coachPos.x, StationPlayArea.PUNCH_HEIGHT, ZoneDistance - coachPos.z), Vector3.zero, new Vector3(0.34f, 0.3f, 0.06f), zoneMat, true);
        ComboStationTarget zone = PunchableTarget(zoneGo, manager);

        dummyLook = StationLayout.DummyLook(coachGo.transform);

        GameObject padGo = StationLayout.StartPad(kit, root.transform, "RestartPad", HoloUi.Cyan, out Image padFill, out Image padFrame);
        ComboStationTarget pad = PunchableTarget(padGo, manager);
        StationLayout.Bounce(padGo, pad.punchTarget);
        startPadGo = padGo;
        pad.isRestartPad = true;
        // PunchPadBounce gives the pad its hit feel
        pad.squashAmount = 0f;
        pad.tintFill = padFill;
        pad.tintFrame = padFrame;
        pad.darkColor = HoloUi.WithAlpha(HoloUi.Cyan, 0.2f);
        pad.litColor = HoloUi.WithAlpha(HoloUi.GoColor, 0.9f);

        ComboMarquee marquee = BuildMarquee(kit, root.transform);

        manager.zone = zone;
        manager.restartPad = pad;
        manager.coach = coach;
        manager.marquee = marquee;
        manager.cues = cues;
        manager.playArea = playArea;
        return manager;
    }

    // The dummy is frozen in its guard pose at build time and gets no animator controller, so ComboHoloCoach
    // alone moves it: the head mock would otherwise be overwritten every frame.
    private static Transform BuildCoachModel(Transform body, float scale, Quaternion yaw, out Renderer[] renderers)
    {
        GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(DummyModel.LoadModel());
        modelGo.name = "Model";
        modelGo.transform.SetParent(body, false);
        modelGo.transform.localPosition = Vector3.zero;
        modelGo.transform.localRotation = yaw;
        modelGo.transform.localScale = Vector3.one * scale;
        Animator animator = modelGo.GetComponent<Animator>();
        if (animator != null) animator.runtimeAnimatorController = null;

        DummyModel.LoadClip(DummyModel.IdleClip).SampleAnimation(modelGo, 0f);
        Debug.Log($"[ComboStationBuilder] Coach scale {scale:0.000}, root {body.parent.localPosition}, yaw {yaw.eulerAngles.y:0}");

        renderers = StationLayout.HoloDummy(modelGo);
        return DummyModel.FindBone(modelGo.transform, DummyModel.Head);
    }

    // title on top, one flip card per punch, run stats along the bottom; ComboMarquee tints the card fill and frame
    private static ComboMarquee BuildMarquee(HoloUi.HoloKit kit, Transform parent)
    {
        Vector2 size = StationLayout.BoardSize;
        RectTransform board = HoloUi.NewWorldCanvas("Marquee", parent, size, new Vector2(0.5f, 0.5f), StationLayout.BoardScale);
        board.localPosition = StationLayout.BoardPosition;
        board.localRotation = StationLayout.BoardRotation;
        HoloUi.AddPanelChrome(kit, board);
        TextMeshProUGUI title = HoloUi.AddLabel(kit, HoloUi.Place(HoloUi.NewUi("Title", board), 0f, size.y - 20f, size.x - 30f, 18f), 15f, HoloUi.AccentTextColor, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 12f;
        HoloUi.AddDivider(kit, board, size.y - 34f, size.x - 24f);
        HoloUi.AddDivider(kit, board, 54f, size.x - 24f);
        TextMeshProUGUI stats = HoloUi.AddLabel(kit, HoloUi.Place(HoloUi.NewUi("Stats", board), 0f, 30f, size.x - 30f, 38f), 10f, HoloUi.TextColor, TextAlignmentOptions.Center);

        ComboMarquee marquee = UdonSharpUndo.AddComponent<ComboMarquee>(board.gameObject);
        marquee.title = title;
        marquee.stats = stats;
        marquee.cards = new Transform[3];
        marquee.cardFaces = new Image[3];
        marquee.cardFrames = new Image[3];
        marquee.cardIcons = new TMP_Text[3];
        marquee.cardLabels = new TMP_Text[3];
        for (int i = 0; i < 3; i++)
        {
            RectTransform card = HoloUi.Place(HoloUi.NewUi("Card" + (i + 1), board), (i - 1) * 90f, 108f, 76f, 84f);
            marquee.cards[i] = card;
            marquee.cardFaces[i] = HoloUi.AddSliced(HoloUi.Stretch(HoloUi.NewUi("Fill", card)), kit.Panel, kit.Fill, HoloUi.PanelColor, HoloUi.PadSliceScale);
            marquee.cardFrames[i] = HoloUi.AddSliced(HoloUi.Stretch(HoloUi.NewUi("Frame", card)), kit.Glow, kit.Frame, HoloUi.Cyan, HoloUi.PadSliceScale);
            TextMeshProUGUI icon = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Icon", card), 4f, 22f, 4f, 4f), 48f, HoloUi.TextColor, TextAlignmentOptions.Center);
            icon.fontStyle = FontStyles.Bold;
            icon.text = "J";
            TextMeshProUGUI label = HoloUi.AddLabel(kit, HoloUi.Inset(HoloUi.NewUi("Label", card), 4f, 6f, 4f, 64f), 10f, HoloUi.DimTextColor, TextAlignmentOptions.Center);
            label.characterSpacing = 8f;
            label.text = "JAB";
            marquee.cardIcons[i] = icon;
            marquee.cardLabels[i] = label;
        }
        return marquee;
    }

    private static ComboStationTarget PunchableTarget(GameObject go, ComboStationManager manager)
    {
        PunchTarget punch = UdonSharpUndo.AddComponent<PunchTarget>(go);
        ComboStationTarget target = UdonSharpUndo.AddComponent<ComboStationTarget>(go);
        target.manager = manager;
        target.punchTarget = punch;
        punch.hitEventReceiver = target;
        punch.hitEventName = "OnTargetHit";
        return target;
    }

    private static void WireCues(ComboCuePlayer cues, AudioSource audio)
    {
        AudioClip hit = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/hit.wav");
        AudioClip startGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合開始のゴング.mp3");
        AudioClip endGong = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/試合終了のゴング.mp3");
        cues.source = audio;
        cues.clips = new AudioClip[ComboCuePlayer.CUE_COUNT];
        cues.pitches = new float[ComboCuePlayer.CUE_COUNT];
        cues.volumes = new float[ComboCuePlayer.CUE_COUNT];
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_START, hit, 1.6f, 0.4f);
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_RETRY, hit, 0.7f, 0.5f);
        SetCue(cues, ComboCuePlayer.CUE_CALIBRATE_DONE, startGong, 1.4f, 0.6f);
        SetCue(cues, ComboCuePlayer.CUE_ANNOUNCE, hit, 2.0f, 0.35f);
        SetCue(cues, ComboCuePlayer.CUE_STEP_LIT, hit, 2.6f, 0.15f);
        SetCue(cues, ComboCuePlayer.CUE_PERFECT, hit, 1.25f, 1f);
        SetCue(cues, ComboCuePlayer.CUE_GOOD, hit, 0.95f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_MISS, endGong, 0.6f, 0.7f);
        SetCue(cues, ComboCuePlayer.CUE_COMBO_LANDED, startGong, 1.2f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_GUARD_READY, hit, 3f, 0.12f);
        SetCue(cues, ComboCuePlayer.CUE_RUN_COMPLETE, endGong, 1f, 1f);
        SetCue(cues, ComboCuePlayer.CUE_RESTART, startGong, 1f, 0.8f);
        SetCue(cues, ComboCuePlayer.CUE_VR_ONLY, hit, 0.5f, 0.5f);
    }

    private static void SetCue(ComboCuePlayer cues, int id, AudioClip clip, float pitch, float volume)
    {
        cues.clips[id] = clip;
        cues.pitches[id] = pitch;
        cues.volumes[id] = volume;
    }

    private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat, bool triggerBox)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        // holograms and props must never block the player; only punch targets keep a (trigger) collider
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        if (triggerBox)
        {
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            if (type == PrimitiveType.Cylinder) box.size = new Vector3(1f, 2f, 1f);
        }
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    private static Material FadeMaterial(string name, Color color, float emission)
    {
        Material m = LoadOrCreate(name);
        m.SetFloat("_Mode", 2f);
        m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.color = color;
        SetEmission(m, new Color(color.r, color.g, color.b) * emission);
        return m;
    }

    private static void SetEmission(Material m, Color emission)
    {
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        m.SetColor("_EmissionColor", emission);
        EditorUtility.SetDirty(m);
    }

    private static Material LoadOrCreate(string name)
    {
        string path = $"{MaterialDir}/Combo{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
#endif
