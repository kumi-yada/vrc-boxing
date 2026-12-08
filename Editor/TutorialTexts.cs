#if UNITY_EDITOR
// The tutorial's pages and every string on the panel, as { key, English, Japanese }. TutorialInstaller writes them into
// the Localization prefab; tables for other languages stay empty and fall back to English until they are translated.
// Cue colours are rich text, the same as on the stations: cyan slip, orange duck, magenta lean back.
public static class TutorialTexts
{
    public const string CyanTag = "<color=#4DE6FF>";
    public const string OrangeTag = "<color=#FFA030>";
    public const string MagentaTag = "<color=#FF44D8>";
    public const string RedTag = "<color=#FF4D5A>";
    public const string BlueTag = "<color=#4D8CFF>";
    public const string EndTag = "</color>";

    // Page order matters. Audience: 0 = everyone, 1 = VR only, 2 = desktop only.
    public static readonly string[] PageIds = { "menu", "desktop", "flow", "reaction", "combo", "slip", "training", "progress" };
    public static readonly int[] PageAudience = { 0, 2, 1, 1, 1, 1, 0, 0 };

    public static string TitleKey(string page) { return "tutorial." + page + ".title"; }
    public static string BodyKey(string page) { return "tutorial." + page + ".body"; }

    public static readonly string[][] Entries =
    {
        // ── Panel chrome
        new[] { "tutorial.panel.title", "TUTORIAL", "チュートリアル" },
        new[] { "tutorial.button.back", "BACK", "戻る" },
        new[] { "tutorial.button.next", "NEXT", "次へ" },
        new[] { "tutorial.button.close", "CLOSE", "閉じる" },

        // ── Hand menu
        new[] { TitleKey("menu"), "THE HAND MENU", "ハンドメニュー" },
        new[] { BodyKey("menu"),
            "<b>Open it anywhere.</b>\n" +
            "VR: hold the right stick down for half a second. Desktop: press B.\n\n" +
            "<b>Navigate.</b>\n" +
            "VR: push a button with either index finger. Desktop: click it with the mouse.\n\n" +
            "<b>Close it.</b>\n" +
            "Hold the stick down again (VR) or press B again (desktop). It also closes when you walk away.\n\n" +
            "Replay this tutorial any time from Settings > Tutorial.",
            "<b>どこでも開けます。</b>\n" +
            "VR：右スティックを下に0.5秒間押し続けます。デスクトップ：Bキー。\n\n" +
            "<b>操作。</b>\n" +
            "VR：どちらかの人差し指でボタンを押します。デスクトップ：マウスでクリックします。\n\n" +
            "<b>閉じる。</b>\n" +
            "もう一度スティックを下に押し続ける（VR）か、Bキーを押します（デスクトップ）。離れると自動で閉じます。\n\n" +
            "このチュートリアルは設定 > チュートリアルからいつでも見直せます。" },

        // ── Desktop
        new[] { TitleKey("desktop"), "PLAYING ON DESKTOP", "デスクトップでは" },
        new[] { BodyKey("desktop"),
            "<b>The training stations are VR only.</b> They track your hands and head, which a desktop avatar can't do. Stepping on a station shows VR ONLY.\n\n" +
            "<b>You can still:</b>\n" +
            "• open the hand menu with B and look at your level, XP and daily quests\n" +
            "• check the leaderboards and quest boards on the walls\n" +
            "• change settings and your language\n" +
            "• explore the gym and watch other players train",
            "<b>トレーニングステーションはVR専用です。</b>手と頭の動きを追跡するため、デスクトップのアバターでは使えません。ステーションに乗ると「VR ONLY」と表示されます。\n\n" +
            "<b>デスクトップでもできること：</b>\n" +
            "• Bキーでハンドメニューを開き、レベル、XP、デイリークエストを確認\n" +
            "• 壁のランキングやクエストボードを見る\n" +
            "• 設定や言語の変更\n" +
            "• ジムを見て回り、他のプレイヤーのトレーニングを見る" },

        // ── Station flow
        new[] { TitleKey("flow"), "STATION FLOW", "ステーションの流れ" },
        new[] { BodyKey("flow"),
            "<b>1.</b> Step onto the square in front of the station.\n" +
            "<b>2.</b> Punch the START pad.\n" +
            "<b>3.</b> Pick a mode: Reaction, Combo or Slip Gate.\n" +
            "<b>4.</b> Hold your guard still while the area calibrates. Your height is fitted to the station.\n" +
            "<b>5.</b> Play. Step out of the square to pause; step back in and punch START to continue.\n\n" +
            "When a run ends, punch START to go again.",
            "<b>1.</b> ステーション前の四角いエリアに入ります。\n" +
            "<b>2.</b> STARTパッドをパンチします。\n" +
            "<b>3.</b> モードを選びます：リアクション、コンボ、スリップゲート。\n" +
            "<b>4.</b> キャリブレーション中はガードの構えで静止します。身長がステーションに合わせられます。\n" +
            "<b>5.</b> プレイ開始。エリアから出ると一時停止し、戻ってSTARTをパンチすると再開します。\n\n" +
            "終了したら、STARTをパンチでもう一度。" },

        // ── Modes
        new[] { TitleKey("reaction"), "MODE: REACTION", "モード：リアクション" },
        new[] { BodyKey("reaction"),
            "Spots on the sparring dummy light up one at a time. <b>Punch each lit spot</b> as fast as you can.\n\n" +
            "After every hit, <b>bring your hands back to your guard</b> before the next spot lights up.",
            "スパーリングダミーの的が1つずつ光ります。光った的を<b>できるだけ速くパンチ</b>しましょう。\n\n" +
            "一発ごとに、次の的が光る前に<b>手をガードの位置へ戻して</b>ください。" },
        new[] { TitleKey("combo"), "MODE: COMBO", "モード：コンボ" },
        new[] { BodyKey("combo"),
            "Targets show a punch sequence to throw in order.\n\n" +
            RedTag + "<b>Red</b>" + EndTag + " = left hand.  " + BlueTag + "<b>Blue</b>" + EndTag + " = right hand.\n\n" +
            "<b>J</b> = jab (straight)\n<b>H</b> = hook\n<b>U</b> = uppercut\n\n" +
            "So a red J then a blue H is a left jab into a right hook. Finish the whole combo to move up the ladder.",
            "ターゲットに、順番どおりに打つパンチが表示されます。\n\n" +
            RedTag + "<b>赤</b>" + EndTag + "＝左手　" + BlueTag + "<b>青</b>" + EndTag + "＝右手\n\n" +
            "<b>J</b>＝ジャブ（ストレート）\n<b>H</b>＝フック\n<b>U</b>＝アッパー\n\n" +
            "たとえば赤のJのあと青のHなら、左ジャブから右フックです。コンボを最後まで打つと次の段階に進みます。" },
        new[] { TitleKey("slip"), "MODE: SLIP GATE", "モード：スリップゲート" },
        new[] { BodyKey("slip"),
            "Gates come at you. Dodge to match the colour:\n\n" +
            CyanTag + "<b>CYAN</b>" + EndTag + " = slip\n" +
            OrangeTag + "<b>ORANGE</b>" + EndTag + " = duck\n" +
            MagentaTag + "<b>MAGENTA</b>" + EndTag + " = lean back\n\n" +
            "Stay inside the square and keep your guard up while you dodge.",
            "ゲートが迫ってきます。色に合わせてよけましょう。\n\n" +
            CyanTag + "<b>シアン</b>" + EndTag + "＝スリップ（よける）\n" +
            OrangeTag + "<b>オレンジ</b>" + EndTag + "＝ダック（かがむ）\n" +
            MagentaTag + "<b>マゼンタ</b>" + EndTag + "＝後ろにのけぞる\n\n" +
            "エリアの中で、ガードを上げたままよけましょう。" },

        // ── Training
        new[] { TitleKey("training"), "TRAINING", "トレーニング" },
        new[] { BodyKey("training"),
            "<b>Pick an exercise</b> in the hand menu's Train tab: choose a muscle group, then an exercise, then START.\n\n" +
            "<b>Calibrate standing.</b> Stand tall and still when asked; this is your baseline.\n\n" +
            "<b>A rep</b> counts when you complete the movement and return to the start position; the count shows in the menu and on the HUD. Hold exercises count seconds instead.\n\n" +
            "<b>Settings:</b> the exercise HUD, the rep sound and haptic feedback can each be turned on or off.",
            "ハンドメニューの「トレーニング」タブで<b>種目を選びます</b>：部位、種目、STARTの順に選びます。\n\n" +
            "<b>立った姿勢でキャリブレーション。</b>指示が出たらまっすぐ立って静止します。これが基準になります。\n\n" +
            "<b>1回</b>は、動作をやり切って開始位置に戻るとカウントされます。回数はメニューとHUDに表示されます。キープ系の種目は秒数を数えます。\n\n" +
            "<b>設定：</b>エクササイズHUD、レップ音、触覚フィードバックは個別にオン／オフできます。" },

        // ── Progression
        new[] { TitleKey("progress"), "PROGRESSION", "成長のしくみ" },
        new[] { BodyKey("progress"),
            "<b>XP.</b> Exercises, punch bag hits and station runs all earn XP, with a daily cap per activity.\n\n" +
            "<b>Levels.</b> Enough XP raises your level and title. See it in the Progress tab.\n\n" +
            "<b>Daily quests.</b> Three new quests every day (Quests tab).\n\n" +
            "<b>Streak.</b> Stay active on consecutive days to grow your streak.",
            "<b>XP。</b>トレーニング、サンドバッグ、ステーションのプレイでXPがもらえます。種目ごとに1日の上限があります。\n\n" +
            "<b>レベル。</b>XPが貯まるとレベルと称号が上がります。「進捗」タブで確認できます。\n\n" +
            "<b>デイリークエスト。</b>毎日3つの新しいクエストがあります（クエストタブ）。\n\n" +
            "<b>ストリーク。</b>連続した日に活動すると、ストリークが伸びます。" },
    };
}
#endif
