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
    // VR: menu, flow, modes, training. Desktop: menu (desktop version), training.
    public static readonly string[] PageIds = { "menu", "menudesktop", "flow", "modes", "training" };
    public static readonly int[] PageAudience = { 1, 2, 1, 1, 0 };

    public static string TitleKey(string page) { return "tutorial." + page + ".title"; }
    public static string BodyKey(string page) { return "tutorial." + page + ".body"; }

    public static readonly string[][] Entries =
    {
        // ── Panel chrome
        new[] { "tutorial.panel.title", "TUTORIAL", "チュートリアル" },
        new[] { "tutorial.button.back", "BACK", "戻る" },
        new[] { "tutorial.button.next", "NEXT", "次へ" },
        new[] { "tutorial.button.close", "CLOSE", "閉じる" },

        // ── Hand menu (VR)
        new[] { TitleKey("menu"), "THE HAND MENU", "ハンドメニュー" },
        new[] { BodyKey("menu"),
            "<b>Open it anywhere:</b> hold the right stick down for half a second.\n" +
            "<b>Navigate:</b> push a button with either index finger.\n" +
            "<b>Close it:</b> hold the stick down again, or walk away.\n\n" +
            "Replay this tutorial any time from Settings > Tutorial.",
            "<b>どこでも開けます：</b>右スティックを下に0.5秒間押し続けます。\n" +
            "<b>操作：</b>どちらかの人差し指でボタンを押します。\n" +
            "<b>閉じる：</b>もう一度スティックを下に押し続けるか、離れます。\n\n" +
            "このチュートリアルは設定 > チュートリアルからいつでも見直せます。" },

        // ── Hand menu and what desktop can do
        new[] { TitleKey("menudesktop"), "ON DESKTOP", "デスクトップでは" },
        new[] { BodyKey("menudesktop"),
            "<b>The hand menu:</b> press B to open and close it, click buttons with the mouse. Replay this tutorial from Settings > Tutorial.\n\n" +
            "<b>The training stations are VR only.</b> They track your hands and head, which a desktop avatar can't do.\n\n" +
            "<b>You can still:</b>\n" +
            "\u2022 check your level, XP and daily quests in the hand menu\n" +
            "\u2022 read the leaderboards and quest boards on the walls\n" +
            "\u2022 change settings and your language\n" +
            "\u2022 explore the gym and watch other players train",
            "<b>ハンドメニュー：</b>Bキーで開閉し、マウスでボタンをクリックします。このチュートリアルは設定 > チュートリアルから見直せます。\n\n" +
            "<b>トレーニングステーションはVR専用です。</b>手と頭の動きを追跡するため、デスクトップのアバターでは使えません。\n\n" +
            "<b>デスクトップでもできること：</b>\n" +
            "\u2022 ハンドメニューでレベル、XP、デイリークエストを確認\n" +
            "\u2022 壁のランキングやクエストボードを見る\n" +
            "\u2022 設定や言語の変更\n" +
            "\u2022 ジムを見て回り、他のプレイヤーのトレーニングを見る" },

        // ── Station flow
        new[] { TitleKey("flow"), "STATION FLOW", "ステーションの流れ" },
        new[] { BodyKey("flow"),
            "<b>1.</b> Step onto the square in front of the station.\n" +
            "<b>2.</b> Punch the START pad.\n" +
            "<b>3.</b> Pick a mode.\n" +
            "<b>4.</b> Hold your guard still while it calibrates.\n" +
            "<b>5.</b> Play. Step out of the square to pause; step back in and punch START to continue.\n\n" +
            "When a run ends, punch START to go again.",
            "<b>1.</b> ステーション前の四角いエリアに入ります。\n" +
            "<b>2.</b> STARTパッドをパンチします。\n" +
            "<b>3.</b> モードを選びます。\n" +
            "<b>4.</b> キャリブレーション中はガードの構えで静止します。\n" +
            "<b>5.</b> プレイ開始。エリアから出ると一時停止し、戻ってSTARTをパンチすると再開します。\n\n" +
            "終了したら、STARTをパンチでもう一度。" },

        // ── Modes
        new[] { TitleKey("modes"), "THE THREE MODES", "3つのモード" },
        new[] { BodyKey("modes"),
            "<b>Reaction:</b> punch each lit spot, then bring your hands back to your guard.\n\n" +
            "<b>Combo:</b> " + RedTag + "red" + EndTag + " = left hand, " + BlueTag + "blue" + EndTag + " = right hand. " +
            "J = jab, H = hook, U = uppercut. Throw the sequence in order.\n\n" +
            "<b>Slip Gate:</b> dodge by colour: " + CyanTag + "cyan" + EndTag + " = slip, " +
            OrangeTag + "orange" + EndTag + " = duck, " + MagentaTag + "magenta" + EndTag + " = lean back.",
            "<b>リアクション：</b>光った的をパンチし、手をガードの位置へ戻します。\n\n" +
            "<b>コンボ：</b>" + RedTag + "赤" + EndTag + "＝左手、" + BlueTag + "青" + EndTag + "＝右手。" +
            "J＝ジャブ、H＝フック、U＝アッパー。順番どおりに打ちます。\n\n" +
            "<b>スリップゲート：</b>色に合わせてよけます：" + CyanTag + "シアン" + EndTag + "＝スリップ、" +
            OrangeTag + "オレンジ" + EndTag + "＝ダック、" + MagentaTag + "マゼンタ" + EndTag + "＝のけぞる。" },

        // ── Training and progression
        new[] { TitleKey("training"), "TRAINING AND PROGRESS", "トレーニングと成長" },
        new[] { BodyKey("training"),
            "<b>Train:</b> pick an exercise in the Train tab (group, exercise, START) and calibrate standing. " +
            "A rep counts when you complete the movement and return to the start. HUD, rep sound and haptics can be switched in Settings.\n\n" +
            "<b>Progress:</b> exercises, bag hits and station runs earn XP (daily cap per activity). XP raises your level. " +
            "Three daily quests; stay active on consecutive days to grow your streak.",
            "<b>トレーニング：</b>トレーニングタブで種目を選び（部位、種目、START）、立った姿勢でキャリブレーションします。" +
            "動作をやり切って開始位置に戻ると1回とカウントされます。HUD、レップ音、触覚は設定で切り替えられます。\n\n" +
            "<b>成長：</b>トレーニング、サンドバッグ、ステーションのプレイでXPがもらえます（種目ごとに1日の上限あり）。" +
            "XPでレベルが上がります。デイリークエストは3つ。連続した日に活動するとストリークが伸びます。" },
    };
}
#endif
