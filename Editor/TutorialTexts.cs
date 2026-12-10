#if UNITY_EDITOR
// Every tutorial string, as { key, English, Japanese }: one card per place (TutorialGuide PLACE_*, keys from
// TutorialGuide.TitleKey / BodyKey), the card's own labels and the hand menu hint. TutorialInstaller writes them into the
// Localization prefab; tables for other languages stay empty and fall back to English until they are translated.
// Cue colours are rich text, the same as on the stations: red left / blue right, cyan slip, orange duck, magenta lean back.
public static class TutorialTexts
{
    public const string CyanTag = "<color=#4DE6FF>";
    public const string OrangeTag = "<color=#FFA030>";
    public const string MagentaTag = "<color=#FF44D8>";
    public const string RedTag = "<color=#FF4D5A>";
    public const string BlueTag = "<color=#4D8CFF>";
    public const string EndTag = "</color>";

    public const string CardCaptionKey = "tutorial.panel.title";
    public const string CloseKey = "tutorial.button.close";
    public const string HintVrKey = "tutorial.hint.vr";
    public const string HintVrSubKey = "tutorial.hint.vrsub";
    public const string HintDesktopKey = "tutorial.hint.desktop";

    private static string Title(int place) { return TutorialGuide.TitleKey(place); }
    private static string Body(int place) { return TutorialGuide.BodyKey(place, true); }

    public static readonly string[][] Entries =
    {
        // ── Card and hint
        new[] { CardCaptionKey, "TUTORIAL", "チュートリアル" },
        new[] { CloseKey, "CLOSE", "閉じる" },
        new[] { HintVrKey, "OPEN MENU", "メニューを開く" },
        new[] { HintVrSubKey, "hold the stick down", "スティックを下に長押し" },
        new[] { HintDesktopKey, "PRESS B FOR MENU", "Bキーでメニュー" },

        // ── Punching bags
        new[] { Title(TutorialGuide.PLACE_BAGS), "PUNCHING BAGS", "サンドバッグ" },
        new[] { Body(TutorialGuide.PLACE_BAGS),
            "Punch freely on these bags to warm up or practice.\n\nEvery hit gives you a small amount of XP.",
            "ウォームアップや練習に、自由にサンドバッグを打ちましょう。\n\nヒットするたびに少しだけXPがもらえます。" },

        // ── Station modes
        new[] { Title(TutorialGuide.PLACE_REACTION), "REACTION", "リアクション" },
        new[] { Body(TutorialGuide.PLACE_REACTION),
            "Hit the target as fast as possible once it shows up.",
            "的が現れたら、できるだけ速く打ちましょう。" },

        new[] { Title(TutorialGuide.PLACE_COMBO), "COMBO", "コンボ" },
        new[] { Body(TutorialGuide.PLACE_COMBO),
            "Hit the combos that show up.\n\n" + RedTag + "Red" + EndTag + " = left hand\n" + BlueTag + "Blue" + EndTag + " = right hand",
            "表示されるコンボを打ちましょう。\n\n" + RedTag + "赤" + EndTag + "＝左手\n" + BlueTag + "青" + EndTag + "＝右手" },

        new[] { Title(TutorialGuide.PLACE_DODGE), "DODGE", "ドッジ" },
        new[] { Body(TutorialGuide.PLACE_DODGE),
            "Dodge the attacks:\n\n" +
            "• Jabs: " + CyanTag + "slip to the side" + EndTag + "\n" +
            "• Hooks: " + OrangeTag + "duck" + EndTag + "\n" +
            "• Uppercuts: " + MagentaTag + "lean back" + EndTag,
            "攻撃をよけましょう：\n\n" +
            "• ジャブ：" + CyanTag + "横によける" + EndTag + "\n" +
            "• フック：" + OrangeTag + "しゃがむ" + EndTag + "\n" +
            "• アッパー：" + MagentaTag + "のけぞる" + EndTag },

        // ── Boxing ring
        new[] { Title(TutorialGuide.PLACE_RING), "BOXING RING", "ボクシングリング" },
        new[] { Body(TutorialGuide.PLACE_RING),
            "Fight in a virtual environment against various enemies.",
            "バーチャル空間で、さまざまな敵と戦いましょう。" },

        // ── Hand menu
        new[] { Title(TutorialGuide.PLACE_MENU), "HAND MENU", "ハンドメニュー" },
        new[] { Body(TutorialGuide.PLACE_MENU),
            "<b>Open it anywhere:</b> hold the right stick down for half a second.\n" +
            "<b>Navigate:</b> push a button with either index finger.\n" +
            "<b>Close it:</b> hold the stick down again, or walk away.\n\n" +
            "Train exercises, check your level and daily quests, change settings, and read these tutorials again here.",
            "<b>どこでも開けます：</b>右スティックを下に0.5秒間押し続けます。\n" +
            "<b>操作：</b>どちらかの人差し指でボタンを押します。\n" +
            "<b>閉じる：</b>もう一度スティックを下に押し続けるか、離れます。\n\n" +
            "トレーニング、レベルやデイリークエストの確認、設定の変更、このチュートリアルの見直しができます。" },
        new[] { TutorialGuide.BodyKey(TutorialGuide.PLACE_MENU, false),
            "<b>Open it anywhere:</b> press B.\n" +
            "<b>Navigate:</b> click the buttons with the mouse.\n" +
            "<b>Close it:</b> press B again, or walk away.\n\n" +
            "Check your level and daily quests, change settings, and read these tutorials again here. " +
            "The training stations are VR only: they track your hands and head.",
            "<b>どこでも開けます：</b>Bキーを押します。\n" +
            "<b>操作：</b>マウスでボタンをクリックします。\n" +
            "<b>閉じる：</b>もう一度Bキーを押すか、離れます。\n\n" +
            "レベルやデイリークエストの確認、設定の変更、このチュートリアルの見直しができます。" +
            "トレーニングステーションは手と頭の動きを追跡するため、VR専用です。" },
    };
}
#endif
