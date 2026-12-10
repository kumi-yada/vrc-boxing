#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using static HoloUi;

// Builds the home gym prefabs:
//  - HomeGymPlayerObjects.prefab: VRCPlayerObject holding the tracker, scores, exercise HUD and the
//    exercise menu. ExcerciseUI locates these via Networking.GetPlayerObjects.
//  - ExerciseHud.prefab: head-locked, always-on-top holo gauge showing head height against the thresholds.
//  - ExerciseMenu.prefab: the holographic menu opened in front of the player, pressed by either fingertip or the UI pointer.
//  - MenuButton.prefab: the pad button every button on the exercise menu is an instance of.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod HomeGymBuilder.BuildFromCommandLine -logFile /tmp/homegym-build.log
public static class HomeGymBuilder
{
    private const string Root = "Assets/HomeGym";
    private const string PrefabPath = Root + "/HomeGymPlayerObjects.prefab";
    private const string MenuPrefabPath = Root + "/ExerciseMenu.prefab";
    private const string ButtonPrefabPath = Root + "/MenuButton.prefab";
    private const string HudPrefabPath = Root + "/ExerciseHud.prefab";
    private const string GuideImageDir = Root + "/Guide";
    private const string RepSoundPath = "Assets/Sounds/pickupCoin.wav";
    private const string ClickSoundPath = "Assets/Sounds/決定ボタンを押す6.mp3";

    [MenuItem("Tools/Home Gym/Build Prefabs")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        UdonSharpCompilerV1.CompileSync();
        RelinkSerializedPrograms();
        BuildAll();
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            RelinkSerializedPrograms();
            BuildAll();
            AssetDatabase.SaveAssets();
            Debug.Log("[HomeGymBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[HomeGymBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void BuildAll()
    {
        HoloKit kit = LoadKit();
        HoloKit overlayKit = OverlayKit(kit);
        // the Quests tab is made of the quest prefabs the quest wall panel uses too
        QuestUiPrefabs.Build(kit);
        BuildMenuPrefab(kit);
        BuildHudPrefab(overlayKit);
        BuildPlayerObjects(overlayKit);
    }

    private static void EnsureProgramAssets()
    {
        // The quest and tutorial programs live in Assets/Scripts rather than under Root.
        (Type type, string path)[] questPrograms =
        {
            (typeof(DailyQuests), "Assets/Scripts/DailyQuests.cs"),
            (typeof(QuestBoard), "Assets/Scripts/QuestBoard.cs"),
            (typeof(QuestRowView), "Assets/Scripts/QuestRowView.cs"),
            (typeof(QuestStreakView), "Assets/Scripts/QuestStreakView.cs"),
            // the menu tells the open-menu hint when it has been opened
            (typeof(MenuHint), "Assets/Scripts/Tutorial/MenuHint.cs"),
        };
        foreach (var (type, path) in questPrograms)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(type) != null) continue;
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (script == null) throw new Exception("Missing script " + path);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(path, ".asset"));
            AssetDatabase.Refresh();
        }
        Type[] types =
        {
            typeof(ExcerciseTracker), typeof(ExcerciseUI), typeof(ExerciseScores), typeof(MenuPad),
            typeof(HudFollower), typeof(ExerciseHud),
        };
        bool created = false;
        foreach (Type t in types)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = $"{Root}/Scripts/{t.Name}.cs";
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (script == null) throw new Exception("Missing script " + scriptPath);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    // Prefabs copied from the home-gym project reference compiled programs that were never
    // committed there, so point them at the ones regenerated here.
    private static void RelinkSerializedPrograms()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            bool changed = false;
            foreach (UdonBehaviour behaviour in contents.GetComponentsInChildren<UdonBehaviour>(true))
            {
                AbstractUdonProgramSource source = behaviour.programSource;
                if (source == null) continue;
                SerializedObject so = new SerializedObject(behaviour);
                SerializedProperty prop = so.FindProperty("serializedProgramAsset");
                if (prop.objectReferenceValue == source.SerializedProgramAsset) continue;
                prop.objectReferenceValue = source.SerializedProgramAsset;
                so.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
            if (changed) PrefabUtility.SaveAsPrefabAsset(contents, path);
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void BuildPlayerObjects(HoloKit overlayKit)
    {
        GameObject root = new GameObject("HomeGymPlayerObjects");
        try
        {
            root.AddComponent<VRCPlayerObject>();

            GameObject hud = InstantiatePrefab(HudPrefabPath, root.transform);
            GameObject menu = InstantiatePrefab(MenuPrefabPath, root.transform);

            GameObject scoresGo = new GameObject("ExerciseScores");
            scoresGo.transform.SetParent(root.transform, false);
            UdonSharpUndo.AddComponent<ExerciseScores>(scoresGo);

            GameObject trackerGo = new GameObject("ExerciseTracker");
            trackerGo.transform.SetParent(root.transform, false);
            ExcerciseTracker tracker = UdonSharpUndo.AddComponent<ExcerciseTracker>(trackerGo);

            Transform repSound = menu.transform.Find("RepSound");
            if (repSound == null) throw new Exception("ExerciseMenu is missing RepSound");

            // Values tuned in the home-gym scene, which override the script defaults.
            SerializedObject so = new SerializedObject(tracker);
            so.FindProperty("calibrationDuration").floatValue = 2f;
            so.FindProperty("positionSmoothing").floatValue = 5f;
            so.FindProperty("repCompleteSFX").objectReferenceValue = repSound.GetComponent<SfxSource>() ?? UdonSharpUndo.AddComponent<SfxSource>(repSound.gameObject);
            so.ApplyModifiedPropertiesWithoutUndo();

            ExerciseHud hudScript = hud.GetComponent<ExerciseHud>();
            SerializedObject hudSo = new SerializedObject(hudScript);
            hudSo.FindProperty("tracker").objectReferenceValue = tracker;
            hudSo.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(hudScript);

            GameObject indicator = BuildHoldIndicator(overlayKit, root.transform, out Image indicatorFill);
            ExcerciseUI menuScript = menu.GetComponent<ExcerciseUI>();
            SerializedObject menuSo = new SerializedObject(menuScript);
            menuSo.FindProperty("holdIndicator").objectReferenceValue = indicator;
            menuSo.FindProperty("holdIndicatorFill").objectReferenceValue = indicatorFill;
            menuSo.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(menuScript);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // ── Holographic menu ────────────────────────────────────────────
    // Panel space is a world-space canvas laid out in hand-menu units (MenuScale metres each): origin at the bottom
    // edge (the emitter), +y up, the buttons face the player along -z. The Deck pivot sits at the panel centre.
    // Landscape layout, top to bottom: a strip of TabSlots equal tab slots (the menu panels; unused slots stay
    // empty), then the content area shared by the pages. Content buttons are ContentButtonScale of their layout cell.
    private const float PanelWidth = 400f;
    private const float PanelHeight = 260f;
    private const float PanelMargin = 12f;
    private const float ContentWidth = PanelWidth - 2f * PanelMargin;
    private const int TabSlots = 7;
    private const float TabGap = 4f;
    private const float TabHeight = 26f;
    private const float TabY = PanelHeight - PanelMargin - TabHeight * 0.5f;
    // Content area: y from ContentBottom up to ContentTop (just under the tab strip), x across ContentWidth.
    private const float ContentTop = TabY - TabHeight * 0.5f - 12f;
    private const float ContentBottom = 18f;
    // Train tab: the sidebar takes the left of the content area, the details the larger rest. The supporter tuning
    // column sits at the right edge; the details column sits between it and the sidebar and slides over by
    // DetailShift to the centre of the details area when the column is hidden.
    private const float SidebarWidth = 110f;
    private const float SidebarX = -ContentWidth * 0.5f + SidebarWidth * 0.5f;
    private const float DetailLeft = -ContentWidth * 0.5f + SidebarWidth + 12f;
    private const float DetailAreaX = (DetailLeft + ContentWidth * 0.5f) * 0.5f;
    private const float TuneWidth = 130f;
    private const float TuneX = PanelWidth * 0.5f - PanelMargin - TuneWidth * 0.5f;
    private const float DetailWidth = TuneX - TuneWidth * 0.5f - 12f - DetailLeft;
    private const float DetailX = DetailLeft + DetailWidth * 0.5f;
    private const float DetailShift = DetailAreaX - DetailX;
    private const float ContentButtonScale = 0.85f;
    private const float MenuScale = 2f * Mm;
    private const float PadRestHeight = 0.01f;
    private const float PadTravel = 0.008f;
    // The VRChat pointer only reaches canvases on the UI layer while its own menu is open.
    private const int PointerLayer = 0;

    // Progress tab: the level card on the left, today's XP per activity on the right.
    private const float LevelCardWidth = 140f;
    private const float LevelCardX = -ContentWidth * 0.5f + LevelCardWidth * 0.5f;
    private const float DailyLeft = -ContentWidth * 0.5f + LevelCardWidth + 12f;
    private const float DailyWidth = ContentWidth * 0.5f - DailyLeft;
    private const float DailyX = DailyLeft + DailyWidth * 0.5f;

    // Tabs across the top strip, in slot order. A tab's index is its pad argument (ExcerciseUI TAB_* constants).
    private static readonly string[] TabNames = { "TRAIN", "PROGRESS", "QUESTS", "SETTINGS", "GUIDE" };

    private static void BuildMenuPrefab(HoloKit kit)
    {
        GameObject button = BuildMenuButtonPrefab(kit);

        GameObject root = new GameObject("ExerciseMenu");
        try
        {
            AudioSource repSound = AddAudio(root.transform, "RepSound", RepSoundPath, 0.6f);
            AudioSource clickSound = AddAudio(root.transform, "ClickSound", ClickSoundPath, 0.5f);

            Transform deck = NewChild("Deck", root.transform, Vector3.zero);
            Transform body = NewChild("Body", deck, new Vector3(0f, -PanelHeight * MenuScale * 0.5f, 0f));
            RectTransform panel = NewWorldCanvas("Panel", body, new Vector2(PanelWidth, PanelHeight), new Vector2(0.5f, 0f), MenuScale);
            AddPointerTarget(panel, new Vector3(0f, PanelHeight * 0.5f, 0f), new Vector2(PanelWidth, PanelHeight));
            AddPanelChrome(kit, panel);

            Place(AddImage(NewUi("Emitter", panel), kit.Glow, Cyan).rectTransform, 0f, -3f, 64f, 1.6f);
            Place(AddImage(NewUi("EmitterHalo", panel), kit.Glow, WithAlpha(Cyan, 0.25f)).rectTransform, 0f, -3f, 110f, 0.8f);

            // ── Tab strip
            float tabWidth = (ContentWidth - (TabSlots - 1) * TabGap) / TabSlots;
            MenuPad[] tabPads = new MenuPad[TabNames.Length];
            for (int i = 0; i < tabPads.Length; i++)
            {
                float x = -ContentWidth * 0.5f + tabWidth * 0.5f + i * (tabWidth + TabGap);
                tabPads[i] = NewPad(button, panel, TabNames[i].Substring(0, 1) + TabNames[i].Substring(1).ToLower() + "Tab",
                    x, TabY, tabWidth, TabHeight, Cyan, TabNames[i], 10f, "_OnTab", i);
            }

            // ── Train sidebar: caption or sticky group back button, then the groups or the group's exercises
            RectTransform sidebar = Stretch(NewUi("Sidebar", panel));
            float sidebarTop = ContentTop - 12f;
            TextMeshProUGUI caption = AddLabel(kit, Place(NewUi("Caption", sidebar), SidebarX, sidebarTop, SidebarWidth - 10f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            caption.characterSpacing = 10f;
            caption.text = "MUSCLE GROUP";
            MenuPad groupBack = NewContentPad(button, sidebar, "GroupBack", SidebarX, sidebarTop, SidebarWidth, 26f, Cyan, "< BACK", 11f, "_OnGroupBack", 0);
            MenuPad[] listPads = new MenuPad[6];
            for (int i = 0; i < listPads.Length; i++)
            {
                float y = sidebarTop - 32f - i * 27f;
                listPads[i] = NewContentPad(button, sidebar, "Slot" + i, SidebarX, y, SidebarWidth, 28f, Cyan, "", 11f, "_OnListPad", i);
            }
            Place(AddImage(NewUi("Rail", sidebar), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform,
                DetailLeft - 6f, (ContentTop + ContentBottom) * 0.5f, 0.6f, ContentTop - ContentBottom - 4f);

            // ── Train details: the selected exercise, its best, the live count and START / FINISH
            TextMeshProUGUI empty = AddLabel(kit, Place(NewUi("DetailEmpty", panel), DetailAreaX, (ContentTop + ContentBottom) * 0.5f, 200f, 14f), 9f, DimTextColor, TextAlignmentOptions.Center);
            empty.characterSpacing = 10f;
            empty.text = "SELECT AN EXERCISE";

            RectTransform detailPage = Stretch(NewUi("DetailPage", panel));
            TextMeshProUGUI exerciseName = AddLabel(kit, Place(NewUi("Name", detailPage), DetailX, ContentTop - 16f, DetailWidth, 20f), 15f, AccentTextColor, TextAlignmentOptions.Center);
            exerciseName.fontStyle = FontStyles.Bold;
            exerciseName.characterSpacing = 8f;
            TextMeshProUGUI info = AddLabel(kit, Place(NewUi("Info", detailPage), DetailX, ContentTop - 32f, DetailWidth, 9f), 6.5f, DimTextColor, TextAlignmentOptions.Center);
            info.characterSpacing = 8f;
            Place(AddImage(NewUi("Rule", detailPage), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform, DetailX, ContentTop - 40f, DetailWidth, 0.6f);
            // The ring sprite's inner line sits at 0.74 of its half-size (radius ~32.5 here); the count and unit boxes
            // keep their corners inside it, so auto-size shrinks a long time like "10:00" before it reaches the ring.
            Image ring = AddImage(Place(NewUi("Ring", detailPage), DetailX, 127f, 88f, 88f), kit.Glow, WithAlpha(Cyan, 0.55f));
            ring.sprite = kit.Ring;
            TextMeshProUGUI count = AddLabel(kit, Place(NewUi("Count", detailPage), DetailX, 134f, 46f, 26f), 28f, TextColor, TextAlignmentOptions.Center);
            count.fontStyle = FontStyles.Bold;
            TextMeshProUGUI unit = AddLabel(kit, Place(NewUi("Unit", detailPage), DetailX, 112f, 38f, 8f), 7f, DimTextColor, TextAlignmentOptions.Center);
            unit.characterSpacing = 10f;
            TextMeshProUGUI best = AddLabel(kit, Place(NewUi("Best", detailPage), DetailX, 80f, DetailWidth, 12f), 10f, AccentTextColor, TextAlignmentOptions.Center);
            best.fontStyle = FontStyles.Bold;
            best.characterSpacing = 6f;
            TextMeshProUGUI status = AddLabel(kit, Place(NewUi("Status", detailPage), DetailX, 62f, DetailWidth, 20f), 8f, TextColor, TextAlignmentOptions.Center);
            status.enableWordWrapping = true;
            MenuPad start = NewContentPad(button, detailPage, "Start", DetailX, 34f, DetailWidth, 34f, GoColor, "START", 14f, "_OnStart", 0);
            MenuPad finish = NewContentPad(button, detailPage, "Finish", DetailX, 34f, DetailWidth, 34f, StopColor, "FINISH", 14f, "_OnFinish", 0);

            // ── Settings: label + toggle pairs in two columns, filled row by row
            RectTransform settingsPage = Stretch(NewUi("SettingsPage", panel));
            string[] settingNames = { "Exercise HUD", "Rep sound", "Haptics" };
            MenuPad[] settingPads = new MenuPad[settingNames.Length];
            float columnWidth = (ContentWidth - 8f) * 0.5f;
            for (int i = 0; i < settingNames.Length; i++)
            {
                float column = (i % 2 == 0 ? -1f : 1f) * (columnWidth + 8f) * 0.5f;
                float y = ContentTop - 18f - (i / 2) * 32f;
                AddLabel(kit, Place(NewUi("Label" + i, settingsPage), column - 32f, y, columnWidth - 68f, 14f), 10f, TextColor, TextAlignmentOptions.Left).text = settingNames[i].ToUpper();
                if (i > 1 && i % 2 == 0) Place(AddImage(NewUi("Rule" + i / 2, settingsPage), kit.Glow, WithAlpha(Cyan, 0.12f)).rectTransform, 0f, y + 16f, ContentWidth, 0.5f);
                settingPads[i] = NewContentPad(button, settingsPage, "Setting" + i, column + columnWidth * 0.5f - 30f, y, 60f, 24f, Cyan, "", 10f, "_OnSettingPad", i);
            }

            // Language: one toggle per language (the active one latched) on a row of its own under the settings.
            const int languagePadCount = 4;
            float languageY = ContentTop - 18f - 2 * 32f;
            Place(AddImage(NewUi("Rule" + 99, settingsPage), kit.Glow, WithAlpha(Cyan, 0.12f)).rectTransform, 0f, languageY + 16f, ContentWidth, 0.5f);
            TextMeshProUGUI languageCaption = AddLabel(kit, Place(NewUi("LanguageLabel", settingsPage), -ContentWidth * 0.5f + 70f, languageY, 120f, 14f), 10f, TextColor, TextAlignmentOptions.Left);
            languageCaption.text = "LANGUAGE";
            MenuPad[] languagePads = new MenuPad[languagePadCount];
            float languagePadWidth = 64f;
            for (int i = 0; i < languagePadCount; i++)
            {
                float x = ContentWidth * 0.5f - languagePadWidth * 0.5f - 4f - (languagePadCount - 1 - i) * (languagePadWidth + 4f);
                languagePads[i] = NewContentPad(button, settingsPage, "Language" + i, x, languageY, languagePadWidth, 24f, Cyan, "", 9f, "_OnLanguagePad", i);
            }

            // SFX volume: Off / Low / Medium / High toggles (the active one latched) on a row under the language.
            const int sfxPadCount = 4;
            float sfxY = languageY - 32f;
            Place(AddImage(NewUi("Rule" + 98, settingsPage), kit.Glow, WithAlpha(Cyan, 0.12f)).rectTransform, 0f, sfxY + 16f, ContentWidth, 0.5f);
            TextMeshProUGUI sfxCaption = AddLabel(kit, Place(NewUi("SfxLabel", settingsPage), -ContentWidth * 0.5f + 70f, sfxY, 120f, 14f), 10f, TextColor, TextAlignmentOptions.Left);
            sfxCaption.text = "SFX VOLUME";
            MenuPad[] sfxPads = new MenuPad[sfxPadCount];
            for (int i = 0; i < sfxPadCount; i++)
            {
                float x = ContentWidth * 0.5f - languagePadWidth * 0.5f - 4f - (sfxPadCount - 1 - i) * (languagePadWidth + 4f);
                sfxPads[i] = NewContentPad(button, settingsPage, "Sfx" + i, x, sfxY, languagePadWidth, 24f, Cyan, "", 9f, "_OnSfxPad", i);
            }

            // ── Progress: level, title and XP bar on the left, today's XP against each activity's daily cap on the right
            RectTransform progressPage = Stretch(NewUi("ProgressPage", panel));
            float progressTop = ContentTop - 12f;
            TextMeshProUGUI levelCaption = AddLabel(kit, Place(NewUi("LevelCaption", progressPage), LevelCardX, progressTop, LevelCardWidth - 10f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            levelCaption.characterSpacing = 10f;
            levelCaption.text = "LEVEL";
            Image levelRing = AddImage(Place(NewUi("Ring", progressPage), LevelCardX, progressTop - 42f, 64f, 64f), kit.Glow, WithAlpha(Cyan, 0.55f));
            levelRing.sprite = kit.Ring;
            TextMeshProUGUI level = AddLabel(kit, Place(NewUi("Level", progressPage), LevelCardX, progressTop - 40f, 56f, 32f), 28f, TextColor, TextAlignmentOptions.Center);
            level.fontStyle = FontStyles.Bold;
            TextMeshProUGUI levelTitle = AddLabel(kit, Place(NewUi("Title", progressPage), LevelCardX, progressTop - 86f, LevelCardWidth - 10f, 14f), 12f, AccentTextColor, TextAlignmentOptions.Center);
            levelTitle.fontStyle = FontStyles.Bold;
            levelTitle.characterSpacing = 8f;
            RectTransform xpFill = AddBar(kit, progressPage, "XpBar", LevelCardX, progressTop - 106f, LevelCardWidth - 10f, 5f, Cyan);
            TextMeshProUGUI xpText = AddLabel(kit, Place(NewUi("Xp", progressPage), LevelCardX, progressTop - 120f, LevelCardWidth - 10f, 11f), 9f, TextColor, TextAlignmentOptions.Center);
            TextMeshProUGUI nextLevel = AddLabel(kit, Place(NewUi("NextLevel", progressPage), LevelCardX, progressTop - 134f, LevelCardWidth - 10f, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
            nextLevel.characterSpacing = 6f;
            TextMeshProUGUI totalXp = AddLabel(kit, Place(NewUi("TotalXp", progressPage), LevelCardX, ContentBottom + 10f, LevelCardWidth - 10f, 10f), 7f, DimTextColor, TextAlignmentOptions.Center);
            totalXp.characterSpacing = 6f;
            Place(AddImage(NewUi("Rail", progressPage), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform,
                DailyLeft - 6f, (ContentTop + ContentBottom) * 0.5f, 0.6f, ContentTop - ContentBottom - 4f);

            TextMeshProUGUI dailyHeader = AddLabel(kit, Place(NewUi("DailyCaption", progressPage), DailyX, progressTop, DailyWidth - 10f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            dailyHeader.characterSpacing = 10f;
            int activityCount = PlayerProgress.ACT_COUNT;
            TextMeshProUGUI[] activityNames = new TextMeshProUGUI[activityCount];
            TextMeshProUGUI[] activityValues = new TextMeshProUGUI[activityCount];
            RectTransform[] activityFills = new RectTransform[activityCount];
            float rowLeft = DailyLeft + 4f;
            float rowWidth = DailyWidth - 8f;
            float rowStep = (progressTop - 14f - ContentBottom) / activityCount;
            for (int i = 0; i < activityCount; i++)
            {
                float y = progressTop - 24f - i * rowStep;
                activityNames[i] = AddLabel(kit, Place(NewUi("Activity" + i, progressPage), rowLeft + 45f, y, 90f, 12f), 9f, TextColor, TextAlignmentOptions.Left);
                activityNames[i].fontStyle = FontStyles.Bold;
                activityValues[i] = AddLabel(kit, Place(NewUi("ActivityValue" + i, progressPage), rowLeft + rowWidth - 60f, y, 120f, 11f), 8f, AccentTextColor, TextAlignmentOptions.Right);
                activityFills[i] = AddBar(kit, progressPage, "ActivityBar" + i, rowLeft + rowWidth * 0.5f, y - 10f, rowWidth, 3f, GoColor);
            }

            // ── Quests: the quest streak card on the left (where the level card sits), today's three quests on the right.
            // Both are the shared quest prefabs (QuestUiPrefabs), the same ones on the quest wall panel.
            RectTransform questsPage = Stretch(NewUi("QuestsPage", panel));
            QuestStreakView questStreak = QuestUiPrefabs.NewStreak(questsPage, "QuestStreak",
                LevelCardX, progressTop + 6f - QuestUiPrefabs.StreakSize.y * 0.5f, 1f);
            Place(AddImage(NewUi("Rail", questsPage), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform,
                DailyLeft - 6f, (ContentTop + ContentBottom) * 0.5f, 0.6f, ContentTop - ContentBottom - 4f);

            TextMeshProUGUI questHeader = AddLabel(kit, Place(NewUi("QuestCaption", questsPage), DailyX, progressTop, DailyWidth - 10f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            questHeader.characterSpacing = 10f;
            TextMeshProUGUI questReset = AddLabel(kit, Place(NewUi("QuestReset", questsPage), DailyX, progressTop - 12f, DailyWidth - 10f, 9f), 6.5f, DimTextColor, TextAlignmentOptions.Center);
            questReset.characterSpacing = 6f;
            QuestRowView[] questRows = new QuestRowView[DailyQuests.SLOT_COUNT];
            float questRowStep = (progressTop - 26f - ContentBottom) / questRows.Length;
            for (int i = 0; i < questRows.Length; i++)
            {
                // row centre: its top sits where the category line used to start
                float y = progressTop - 34f + 4.5f - QuestUiPrefabs.RowHeight * 0.5f - i * questRowStep;
                questRows[i] = QuestUiPrefabs.NewRow(questsPage, "Quest" + i, DailyX, y, DailyWidth - 8f, 1f);
            }

            // ── Guide: pages of three columns (title, image, short text) across the content area, BACK / NEXT under them.
            // Texts start as localization keys; ExcerciseUI swaps in the translations.
            RectTransform guidePage = Stretch(NewUi("GuidePage", panel));
            int guidePageCount = ExcerciseUI.GUIDE_PAGE_COUNT, guideColumns = ExcerciseUI.GUIDE_COLUMNS;
            GameObject[] guidePages = new GameObject[guidePageCount];
            TextMeshProUGUI[] guidePageLabels = new TextMeshProUGUI[guidePageCount];
            TextMeshProUGUI[] guideTitles = new TextMeshProUGUI[guidePageCount * guideColumns];
            TextMeshProUGUI[] guideBodies = new TextMeshProUGUI[guidePageCount * guideColumns];
            float columnStep = ContentWidth / guideColumns;
            float guideColumnWidth = columnStep - 10f;
            float guideImageWidth = guideColumnWidth - 8f;
            float guideImageHeight = guideImageWidth * 9f / 16f;
            float guideHeaderY = ContentTop - 6f;
            float guideTitleY = guideHeaderY - 20f;
            float guideImageY = guideTitleY - 10f - guideImageHeight * 0.5f;
            float guideBodyTop = guideImageY - guideImageHeight * 0.5f - 5f;
            float guideBodyBottom = ContentBottom + 26f;
            for (int p = 0; p < guidePageCount; p++)
            {
                RectTransform page = Stretch(NewUi("Page" + p, guidePage));
                guidePages[p] = page.gameObject;
                guidePageLabels[p] = AddLabel(kit, Place(NewUi("Heading", page), 0f, guideHeaderY, ContentWidth - 20f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
                guidePageLabels[p].characterSpacing = 10f;
                guidePageLabels[p].text = ExcerciseUI.GuidePageKey(p);
                for (int c = 0; c < guideColumns; c++)
                {
                    int column = p * guideColumns + c;
                    float x = -ContentWidth * 0.5f + columnStep * (c + 0.5f);
                    RectTransform col = Stretch(NewUi("Column" + c, page));
                    if (c > 0)
                        Place(AddImage(NewUi("Rail", col), kit.Glow, WithAlpha(Cyan, 0.25f)).rectTransform,
                            x - columnStep * 0.5f, (guideTitleY + 8f + guideBodyBottom) * 0.5f, 0.6f, guideTitleY + 8f - guideBodyBottom);
                    TextMeshProUGUI title = AddLabel(kit, Place(NewUi("Title", col), x, guideTitleY, guideColumnWidth, 14f), 11f, AccentTextColor, TextAlignmentOptions.Center);
                    title.fontStyle = FontStyles.Bold;
                    title.characterSpacing = 6f;
                    title.text = ExcerciseUI.GuideTitleKey(column);
                    guideTitles[column] = title;
                    GuideImage(kit, col, ExcerciseUI.GuideColumnId(column), x, guideImageY, guideImageWidth, guideImageHeight);
                    TextMeshProUGUI text = AddLabel(kit, Place(NewUi("Body", col), x, (guideBodyTop + guideBodyBottom) * 0.5f, guideColumnWidth, guideBodyTop - guideBodyBottom), 8f, TextColor, TextAlignmentOptions.Top);
                    text.richText = true;
                    text.enableWordWrapping = true;
                    text.text = ExcerciseUI.GuideBodyKey(column);
                    guideBodies[column] = text;
                }
                if (p > 0) page.gameObject.SetActive(false);
            }
            float guideNavY = ContentBottom + 8f;
            MenuPad guideBack = NewContentPad(button, guidePage, "GuideBack", -ContentWidth * 0.5f + 50f, guideNavY, 100f, 24f, Cyan, "< BACK", 10f, "_OnGuideBack", 0);
            MenuPad guideNext = NewContentPad(button, guidePage, "GuideNext", ContentWidth * 0.5f - 50f, guideNavY, 100f, 24f, GoColor, "NEXT >", 10f, "_OnGuideNext", 0);
            TextMeshProUGUI guidePageNumber = AddLabel(kit, Place(NewUi("PageNumber", guidePage), 0f, guideNavY, 60f, 10f), 8f, DimTextColor, TextAlignmentOptions.Center);
            guidePageNumber.characterSpacing = 6f;
            guidePageNumber.text = "1 / " + guidePageCount;

            // ── Supporter tuning column, right of the session page
            RectTransform tuneDeck = Place(NewUi("TuneDeck", panel), TuneX, (ContentTop + ContentBottom) * 0.5f, TuneWidth, ContentTop - ContentBottom);
            float tuneHeight = ContentTop - ContentBottom;
            Place(AddImage(NewUi("Rail", tuneDeck), kit.Glow, WithAlpha(Cyan, 0.35f)).rectTransform, -TuneWidth * 0.5f - 6f, tuneHeight * 0.5f, 0.6f, tuneHeight - 8f);
            TextMeshProUGUI tuneTitle = AddLabel(kit, Place(NewUi("Title", tuneDeck), 0f, tuneHeight - 10f, TuneWidth - 10f, 12f), 9f, AccentTextColor, TextAlignmentOptions.Center);
            tuneTitle.fontStyle = FontStyles.Bold;
            tuneTitle.characterSpacing = 10f;
            tuneTitle.text = "TUNE // SUPPORTER";
            AddDivider(kit, tuneDeck, tuneHeight - 21f, TuneWidth - 10f);
            MenuPad[] tunePads = new MenuPad[12];
            TextMeshProUGUI[] tuneLabels = new TextMeshProUGUI[6];
            for (int i = 0; i < tuneLabels.Length; i++)
            {
                float y = tuneHeight - 38f - i * 25f;
                tuneLabels[i] = AddLabel(kit, Place(NewUi("Value" + i, tuneDeck), -23f, y, 76f, 14f), 9f, TextColor, TextAlignmentOptions.Left);
                tunePads[i * 2] = NewContentPad(button, tuneDeck, "Minus" + i, 28f, y, 24f, 20f, Cyan, "-", 16f, "_OnTunePad", i * 2);
                tunePads[i * 2 + 1] = NewContentPad(button, tuneDeck, "Plus" + i, 52f, y, 24f, 20f, Cyan, "+", 16f, "_OnTunePad", i * 2 + 1);
            }

            // TextMeshPro only initialises on active objects, so pages are hidden after their text exists.
            detailPage.gameObject.SetActive(false);
            progressPage.gameObject.SetActive(false);
            questsPage.gameObject.SetActive(false);
            settingsPage.gameObject.SetActive(false);
            guidePage.gameObject.SetActive(false);
            tuneDeck.gameObject.SetActive(false);
            deck.gameObject.SetActive(false);
            SetLayerRecursive(deck, PointerLayer);

            ExcerciseUI ui = UdonSharpUndo.AddComponent<ExcerciseUI>(root);
            SerializedObject so = new SerializedObject(ui);
            so.FindProperty("deck").objectReferenceValue = deck;
            so.FindProperty("deckBody").objectReferenceValue = body;
            so.FindProperty("tuneDeck").objectReferenceValue = tuneDeck;
            so.FindProperty("clickSound").objectReferenceValue = UdonSharpUndo.AddComponent<SfxSource>(clickSound.gameObject);
            so.FindProperty("openClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/メニューを開く1.mp3");
            so.FindProperty("closeClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/データ表示2.mp3");
            so.FindProperty("repSound").objectReferenceValue = repSound;
            SetArray(so.FindProperty("tabPads"), tabPads);
            so.FindProperty("sidebar").objectReferenceValue = sidebar.gameObject;
            SetArray(so.FindProperty("listPads"), listPads);
            so.FindProperty("groupBackPad").objectReferenceValue = groupBack;
            so.FindProperty("sidebarCaption").objectReferenceValue = caption;
            so.FindProperty("detailPage").objectReferenceValue = detailPage.gameObject;
            so.FindProperty("detailEmpty").objectReferenceValue = empty.gameObject;
            so.FindProperty("detailCenterShift").floatValue = DetailShift;
            so.FindProperty("nameLabel").objectReferenceValue = exerciseName;
            so.FindProperty("infoLabel").objectReferenceValue = info;
            so.FindProperty("startPad").objectReferenceValue = start;
            so.FindProperty("finishPad").objectReferenceValue = finish;
            so.FindProperty("countLabel").objectReferenceValue = count;
            so.FindProperty("unitLabel").objectReferenceValue = unit;
            so.FindProperty("bestLabel").objectReferenceValue = best;
            so.FindProperty("statusLabel").objectReferenceValue = status;
            so.FindProperty("progressPage").objectReferenceValue = progressPage.gameObject;
            so.FindProperty("levelLabel").objectReferenceValue = level;
            so.FindProperty("titleLabel").objectReferenceValue = levelTitle;
            so.FindProperty("xpBarFill").objectReferenceValue = xpFill;
            so.FindProperty("xpLabel").objectReferenceValue = xpText;
            so.FindProperty("nextLevelLabel").objectReferenceValue = nextLevel;
            so.FindProperty("totalXpLabel").objectReferenceValue = totalXp;
            so.FindProperty("dailyHeaderLabel").objectReferenceValue = dailyHeader;
            SetArray(so.FindProperty("activityNameLabels"), activityNames);
            SetArray(so.FindProperty("activityValueLabels"), activityValues);
            SetArray(so.FindProperty("activityBarFills"), activityFills);
            so.FindProperty("questsPage").objectReferenceValue = questsPage.gameObject;
            so.FindProperty("questStreak").objectReferenceValue = questStreak;
            SetArray(so.FindProperty("questRows"), questRows);
            so.FindProperty("questHeaderLabel").objectReferenceValue = questHeader;
            so.FindProperty("questResetLabel").objectReferenceValue = questReset;
            so.FindProperty("settingsPage").objectReferenceValue = settingsPage.gameObject;
            SetArray(so.FindProperty("settingPads"), settingPads);
            SetArray(so.FindProperty("languagePads"), languagePads);
            so.FindProperty("languageCaptionLabel").objectReferenceValue = languageCaption;
            SetArray(so.FindProperty("sfxPads"), sfxPads);
            so.FindProperty("sfxCaptionLabel").objectReferenceValue = sfxCaption;
            so.FindProperty("guidePage").objectReferenceValue = guidePage.gameObject;
            SetArray(so.FindProperty("guidePages"), guidePages);
            SetArray(so.FindProperty("guidePageLabels"), guidePageLabels);
            SetArray(so.FindProperty("guideTitleLabels"), guideTitles);
            SetArray(so.FindProperty("guideBodyLabels"), guideBodies);
            so.FindProperty("guideBackPad").objectReferenceValue = guideBack;
            so.FindProperty("guideNextPad").objectReferenceValue = guideNext;
            so.FindProperty("guidePageNumber").objectReferenceValue = guidePageNumber;
            SetArray(so.FindProperty("tunePads"), tunePads);
            SetArray(so.FindProperty("tuneLabels"), tuneLabels);
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(ui);

            foreach (MenuPad pad in deck.GetComponentsInChildren<MenuPad>(true))
            {
                pad.menu = ui;
                UdonSharpEditorUtility.CopyProxyToUdon(pad);
                RecordPadOverrides(pad);
            }

            PrefabUtility.SaveAsPrefabAsset(root, MenuPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // A guide column's picture: Assets/HomeGym/Guide/<id>.png (imported as a Sprite) inside a holo frame. Until that
    // file exists, the frame shows a dim placeholder; drop the picture in and rebuild.
    private static void GuideImage(HoloKit kit, RectTransform parent, string id, float x, float y, float width, float height)
    {
        RectTransform box = Place(NewUi("Image", parent), x, y, width, height);
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(GuideImageDir + "/" + id + ".png");
        if (sprite != null)
        {
            Image picture = Stretch(NewUi("Picture", box)).gameObject.AddComponent<Image>();
            picture.sprite = sprite;
            picture.preserveAspect = true;
            picture.raycastTarget = false;
        }
        else
        {
            AddImage(Stretch(NewUi("Placeholder", box)), kit.Panel, WithAlpha(Cyan, 0.06f));
            TextMeshProUGUI label = AddLabel(kit, Stretch(NewUi("Label", box)), 7f, DimTextColor, TextAlignmentOptions.Center);
            label.characterSpacing = 8f;
            label.text = "IMAGE";
        }
        AddSliced(Stretch(NewUi("Frame", box)), kit.Glow, kit.Frame, WithAlpha(Cyan, 0.5f), PadSliceScale);
    }

    // A thin track with a fill pivoted on its left edge; returns the fill, which ExcerciseUI scales along x (0 = empty).
    private static RectTransform AddBar(HoloKit kit, RectTransform parent, string name, float x, float y, float width, float height, Color color)
    {
        RectTransform track = Place(AddImage(NewUi(name, parent), kit.Glow, WithAlpha(color, 0.15f)).rectTransform, x, y, width, height);
        RectTransform fill = NewUi("Fill", track);
        fill.pivot = new Vector2(0f, 0.5f);
        Stretch(fill);
        AddImage(fill, kit.Glow, WithAlpha(color, 0.85f));
        fill.localScale = new Vector3(0f, 1f, 1f);
        return fill;
    }

    // The one button every pad on the menu is an instance of.
    // Root (pressed by fingertip tests, clicked by the pointer) > Mover (sinks with the finger) > Face (floats PadRestHeight
    // in front of the panel) > Fill, Frame, Tick, Label. Instances only override placement, label, accent and event.
    private static GameObject BuildMenuButtonPrefab(HoloKit kit)
    {
        RectTransform root = Place(NewUi("MenuButton", null), 0f, 0f, 100f, 32f);
        try
        {
            RectTransform mover = Stretch(NewUi("Mover", root));
            RectTransform face = Stretch(NewUi("Face", mover));
            face.anchoredPosition3D = new Vector3(0f, 0f, -PadRestHeight / MenuScale);

            Image fill = AddSliced(Stretch(NewUi("Fill", face)), kit.Panel, kit.Fill, Color.white, PadSliceScale);
            Image frame = AddSliced(Stretch(NewUi("Frame", face)), kit.Glow, kit.Frame, Color.white, PadSliceScale);

            RectTransform tick = NewUi("Tick", face);
            tick.anchorMin = new Vector2(0f, 0.25f);
            tick.anchorMax = new Vector2(0f, 0.75f);
            tick.pivot = new Vector2(0f, 0.5f);
            tick.anchoredPosition = new Vector2(3f, 0f);
            tick.sizeDelta = new Vector2(1.5f, 0f);
            AddImage(tick, kit.Glow, Color.white);

            TextMeshProUGUI label = AddLabel(kit, Inset(NewUi("Label", face), 6f, 2f, 4f, 2f), 12f, TextColor, TextAlignmentOptions.Center);
            label.fontStyle = FontStyles.Bold;
            label.characterSpacing = 4f;

            MenuPad pad = UdonSharpUndo.AddComponent<MenuPad>(root.gameObject);
            pad.mover = mover;
            pad.fill = fill;
            pad.frame = frame;
            pad.label = label;
            pad.localUnitsPerMeter = 1f / MenuScale;
            pad.size = root.sizeDelta * MenuScale;
            pad.restHeight = PadRestHeight;
            pad.travel = PadTravel;
            StylePad(pad, Cyan, "BUTTON", 12f);

            // Pointer clicks: the fill is the raycast target; MenuPad draws its own pressed look.
            fill.raycastTarget = true;
            Button uiButton = root.gameObject.AddComponent<Button>();
            uiButton.transition = Selectable.Transition.None;
            uiButton.navigation = new Navigation { mode = Navigation.Mode.None };
            uiButton.targetGraphic = fill;
            UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(pad);
            UnityEventTools.AddStringPersistentListener(uiButton.onClick, new UnityAction<string>(udon.SendCustomEvent), nameof(MenuPad.PointerClick));

            SetLayerRecursive(root, PointerLayer);
            return PrefabUtility.SaveAsPrefabAsset(root.gameObject, ButtonPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }
    }

    private static MenuPad NewPad(GameObject buttonPrefab, RectTransform parent, string name, float x, float y, float width, float height,
        Color accent, string text, float fontSize, string eventName, int argument)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, parent);
        go.name = name;
        Place((RectTransform)go.transform, x, y, width, height);

        MenuPad pad = go.GetComponent<MenuPad>();
        pad.eventName = eventName;
        pad.argument = argument;
        pad.size = new Vector2(width, height) * MenuScale;
        StylePad(pad, accent, text, fontSize);
        RecordPadOverrides(pad);
        return pad;
    }

    // A button inside a page: placed on its layout cell but drawn ContentButtonScale of it, label scaled to match.
    private static MenuPad NewContentPad(GameObject buttonPrefab, RectTransform parent, string name, float x, float y, float width, float height,
        Color accent, string text, float fontSize, string eventName, int argument)
    {
        return NewPad(buttonPrefab, parent, name, x, y, width * ContentButtonScale, height * ContentButtonScale,
            accent, text, fontSize * ContentButtonScale, eventName, argument);
    }

    // Fields set directly on a prefab instance are only saved once they are recorded as overrides.
    private static void RecordPadOverrides(MenuPad pad)
    {
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.transform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad);
        PrefabUtility.RecordPrefabInstancePropertyModifications(UdonSharpEditorUtility.GetBackingUdonBehaviour(pad));
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.fill);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.frame);
        PrefabUtility.RecordPrefabInstancePropertyModifications(TickOf(pad));
        PrefabUtility.RecordPrefabInstancePropertyModifications(pad.label);
    }

    private static Image TickOf(MenuPad pad)
    {
        return pad.mover.Find("Face/Tick").GetComponent<Image>();
    }

    // Colours, label and font size of a pad; writes the proxy fields through to its UdonBehaviour.
    private static void StylePad(MenuPad pad, Color accent, string text, float fontSize)
    {
        pad.baseColor = new Color(accent.r * 0.35f, accent.g * 0.35f, accent.b * 0.35f, 0.35f);
        pad.frameColor = WithAlpha(accent, 0.5f);
        pad.glowColor = WithAlpha(accent, 0.6f);
        pad.fill.color = pad.baseColor;
        pad.frame.color = pad.frameColor;
        TickOf(pad).color = WithAlpha(accent, 0.9f);

        pad.label.text = text;
        pad.label.fontSize = fontSize;
        pad.label.fontSizeMax = fontSize;
        pad.label.fontSizeMin = fontSize * 0.5f;
        UdonSharpEditorUtility.CopyProxyToUdon(pad);
    }

    // Makes a world canvas clickable by the VRChat pointer. The collider is a trigger so the player can't bump into it.
    private static void AddPointerTarget(RectTransform canvas, Vector3 center, Vector2 size)
    {
        canvas.gameObject.AddComponent<GraphicRaycaster>();
        BoxCollider collider = canvas.gameObject.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.center = center;
        collider.size = new Vector3(size.x, size.y, 1f);
        canvas.gameObject.AddComponent<VRCUiShape>();
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayerRecursive(child, layer);
    }

    private static Transform NewChild(string name, Transform parent, Vector3 localPosition)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        return go.transform;
    }

    private static AudioSource AddAudio(Transform parent, string name, string clipPath, float volume)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
        if (clip == null) throw new Exception("Missing " + clipPath);
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.volume = volume;
        source.spatialBlend = 0f;
        return source;
    }

    private static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    // One head-locked anchor carries three canvases spread across the view, each turned to face the eye.
    // Canvas units are millimetres (scale 0.001), so sizes below read as physical sizes at the HUD.
    // Drawn with the holo kit's overlay materials so it matches the menu and stations but stays on top of the world.
    private static void BuildHudPrefab(HoloKit kit)
    {
        const float distance = 0.55f;

        GameObject root = new GameObject("ExerciseHud");
        try
        {
            root.layer = UiLayer;
            HudFollower follower = UdonSharpUndo.AddComponent<HudFollower>(root);
            follower.distance = distance;
            follower.sideOffset = 0f;
            follower.verticalOffset = 0f;
            follower.smooth = 12f;
            UdonSharpEditorUtility.CopyProxyToUdon(follower);

            GameObject content = new GameObject("Content");
            content.layer = UiLayer;
            content.transform.SetParent(root.transform, false);

            RectTransform title = NewHudCanvas("TitleCanvas", content.transform, new Vector2(160f, 26f), new Vector2(0f, 0.2f), distance);
            AddPanelChrome(kit, title);
            TextMeshProUGUI exerciseLabel = AddLabel(kit, Inset(NewUi("Exercise", title), 10f, 3f, 10f, 3f), 12f, AccentTextColor, TextAlignmentOptions.Center);
            exerciseLabel.fontStyle = FontStyles.Bold;
            exerciseLabel.characterSpacing = 10f;

            const float sideWidth = 90f, sideHeight = 230f;
            RectTransform side = NewHudCanvas("GaugeCanvas", content.transform, new Vector2(sideWidth, sideHeight), new Vector2(0.3f, -0.02f), distance);
            AddPanelChrome(kit, side);
            TextMeshProUGUI countLabel = AddLabel(kit, TopBand(NewUi("Count", side), -8f, 46f), 40f, TextColor, TextAlignmentOptions.Center);
            countLabel.fontStyle = FontStyles.Bold;
            TextMeshProUGUI unitLabel = AddLabel(kit, TopBand(NewUi("Unit", side), -54f, 12f), 8f, DimTextColor, TextAlignmentOptions.Center);
            unitLabel.characterSpacing = 10f;
            AddDivider(kit, side, sideHeight - 72f, sideWidth - 20f);

            RectTransform gauge = NewUi("Gauge", side);
            gauge.anchorMin = Vector2.zero;
            gauge.anchorMax = Vector2.one;
            gauge.offsetMin = new Vector2(0f, 16f);
            gauge.offsetMax = new Vector2(0f, -84f);

            RectTransform track = NewUi("Track", gauge);
            track.anchorMin = new Vector2(0.5f, 0f);
            track.anchorMax = new Vector2(0.5f, 1f);
            track.sizeDelta = new Vector2(4f, 0f);
            AddImage(track, kit.Glow, WithAlpha(Cyan, 0.2f));
            for (int i = 0; i <= 4; i++)
            {
                RectTransform tick = NewUi("Tick" + i, track);
                tick.anchorMin = new Vector2(0.5f, i / 4f);
                tick.anchorMax = new Vector2(0.5f, i / 4f);
                tick.sizeDelta = new Vector2(i % 2 == 0 ? 14f : 8f, 0.6f);
                AddImage(tick, kit.Glow, WithAlpha(Cyan, 0.45f));
            }

            RectTransform zone = NewUi("Zone", track);
            zone.anchorMin = Vector2.zero;
            zone.anchorMax = new Vector2(1f, 0f);
            zone.pivot = new Vector2(0.5f, 0f);
            zone.sizeDelta = new Vector2(12f, 0f);
            Image zoneImage = AddImage(zone, kit.Glow, WithAlpha(GoColor, 0.2f));

            RectTransform lineB = BottomAnchored(NewUi("LineB", track), new Vector2(48f, 2f));
            Image lineBImage = AddImage(lineB, kit.Glow, TextColor);
            RectTransform lineA = BottomAnchored(NewUi("LineA", track), new Vector2(48f, 2f));
            Image lineAImage = AddImage(lineA, kit.Glow, TextColor);
            RectTransform marker = BottomAnchored(NewUi("Marker", track), new Vector2(18f, 18f));
            Image markerImage = AddImage(marker, kit.Glow, TextColor);
            markerImage.sprite = kit.Disc;

            RectTransform prompt = NewHudCanvas("PromptCanvas", content.transform, new Vector2(170f, 32f), new Vector2(0f, -0.15f), distance);
            AddPanelChrome(kit, prompt);
            TextMeshProUGUI promptLabel = AddLabel(kit, Inset(NewUi("Prompt", prompt), 12f, 4f, 12f, 4f), 16f, TextColor, TextAlignmentOptions.Center);
            promptLabel.fontStyle = FontStyles.Bold;
            promptLabel.characterSpacing = 8f;

            ExerciseHud hud = UdonSharpUndo.AddComponent<ExerciseHud>(root);
            SerializedObject so = new SerializedObject(hud);
            so.FindProperty("content").objectReferenceValue = content;
            so.FindProperty("gauge").objectReferenceValue = gauge.gameObject;
            so.FindProperty("promptPanel").objectReferenceValue = prompt.gameObject;
            so.FindProperty("track").objectReferenceValue = track;
            so.FindProperty("zone").objectReferenceValue = zone;
            so.FindProperty("lineA").objectReferenceValue = lineA;
            so.FindProperty("lineB").objectReferenceValue = lineB;
            so.FindProperty("marker").objectReferenceValue = marker;
            so.FindProperty("zoneImage").objectReferenceValue = zoneImage;
            so.FindProperty("lineAImage").objectReferenceValue = lineAImage;
            so.FindProperty("lineBImage").objectReferenceValue = lineBImage;
            so.FindProperty("markerImage").objectReferenceValue = markerImage;
            so.FindProperty("exerciseLabel").objectReferenceValue = exerciseLabel;
            so.FindProperty("countLabel").objectReferenceValue = countLabel;
            so.FindProperty("unitLabel").objectReferenceValue = unitLabel;
            so.FindProperty("promptLabel").objectReferenceValue = promptLabel;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(hud);

            PrefabUtility.SaveAsPrefabAsset(root, HudPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // Holo ring shown at the right hand while the menu stick gesture is held; ExcerciseUI positions it and drives the fill.
    private static GameObject BuildHoldIndicator(HoloKit kit, Transform parent, out Image fill)
    {
        RectTransform canvas = NewUi("MenuHoldIndicator", parent);
        canvas.sizeDelta = new Vector2(50f, 50f);
        canvas.localScale = Vector3.one * Mm;
        canvas.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;

        AddImage(Stretch(NewUi("Background", canvas)), kit.Panel, PanelColor).sprite = kit.Disc;

        fill = AddImage(Stretch(NewUi("Fill", canvas)), kit.Glow, WithAlpha(Cyan, 0.8f));
        fill.sprite = kit.Disc;
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 0f;

        RectTransform hole = NewUi("Hole", canvas);
        hole.sizeDelta = new Vector2(34f, 34f);
        AddImage(hole, kit.Panel, WithAlpha(PanelColor, 0.95f)).sprite = kit.Disc;

        AddImage(Stretch(NewUi("Ring", canvas)), kit.Glow, WithAlpha(Cyan, 0.7f)).sprite = kit.Ring;

        canvas.gameObject.SetActive(false);
        return canvas.gameObject;
    }

    // The anchor sits `distance` ahead of the eye, so offset canvases are rotated to face back along the eye ray.
    private static RectTransform NewHudCanvas(string name, Transform parent, Vector2 size, Vector2 offset, float distance)
    {
        RectTransform rt = NewUi(name, parent);
        rt.sizeDelta = size;
        rt.localPosition = new Vector3(offset.x, offset.y, 0f);
        rt.localRotation = Quaternion.LookRotation(new Vector3(offset.x, offset.y, distance));
        rt.localScale = Vector3.one * 0.001f;
        Canvas canvas = rt.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        return rt;
    }

    private static RectTransform TopBand(RectTransform rt, float top, float height)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, top);
        rt.sizeDelta = new Vector2(-8f, height);
        return rt;
    }

    private static RectTransform BottomAnchored(RectTransform rt, Vector2 size)
    {
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.sizeDelta = size;
        return rt;
    }

    private static GameObject InstantiatePrefab(string path, Transform parent)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new Exception("Missing prefab " + path);
        return (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
    }
}
#endif
