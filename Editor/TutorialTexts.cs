#if UNITY_EDITOR
// Every tutorial string, as { key, English, Japanese }: the hand menu Guide tab's pages and columns (keys from
// ExcerciseUI.GuidePageKey / GuideTitleKey / GuideBodyKey) and the open-menu hint. TutorialInstaller writes them into the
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

    public const string HintVrKey = "tutorial.hint.vr";
    public const string HintVrSubKey = "tutorial.hint.vrsub";
    public const string HintDesktopKey = "tutorial.hint.desktop";

    // Guide columns in ExcerciseUI.GuideColumnId order.
    private const int Bags = 0, Stations = 1, Ring = 2, Reaction = 3, Combo = 4, Dodge = 5;

    private static string Title(int column) { return ExcerciseUI.GuideTitleKey(column); }
    private static string Body(int column) { return ExcerciseUI.GuideBodyKey(column); }

    public static readonly string[][] Entries =
    {
        // ── Open-menu hint
        new[] { HintVrKey, "OPEN MENU", "メニューを開く" },
        new[] { HintVrSubKey, "hold the stick down", "スティックを下に長押し" },
        new[] { HintDesktopKey, "PRESS B FOR MENU", "Bキーでメニュー" },

        // ── Settings page
        new[] { "settings.language", "LANGUAGE", "言語" },
        new[] { "settings.sfx", "SFX VOLUME", "効果音の音量" },

        // ── Page 1: what there is to do here
        new[] { ExcerciseUI.GuidePageKey(0), "WHAT YOU CAN DO HERE", "ここでできること" },
        new[] { Title(Bags), "BAGS & EXERCISES", "サンドバッグと筋トレ" },
        new[] { Body(Bags),
            "Punch freely on the punching bags, or start exercises from the Train tab of this menu.",
            "サンドバッグを自由に打ったり、このメニューのトレーニングタブから筋トレを始めたりできます。" },
        new[] { Title(Stations), "TRAINING STATIONS", "トレーニングステーション" },
        new[] { Body(Stations),
            "Move to the stations to practice boxing techniques like reaction speed, dodges or punch combos.",
            "ステーションに移動して、反応速度、よける動き、パンチのコンボなどのボクシング技術を練習できます。" },
        new[] { Title(Ring), "BOXING RING", "ボクシングリング" },
        new[] { Body(Ring),
            "Fight in a virtual environment against different enemies to show off your skills.",
            "バーチャル空間でさまざまな敵と戦い、腕前を見せつけましょう。" },

        // ── Page 2: the station modes
        new[] { ExcerciseUI.GuidePageKey(1), "TRAINING STATION MODES", "ステーションのモード" },
        new[] { Title(Reaction), "REACTION", "リアクション" },
        new[] { Body(Reaction),
            "Hit each target as fast as possible once it shows up.",
            "的が現れたら、できるだけ速く打ちましょう。" },
        new[] { Title(Combo), "COMBO", "コンボ" },
        new[] { Body(Combo),
            "Hit the combos that show up. " + RedTag + "Red" + EndTag + " is your left hand, " + BlueTag + "blue" + EndTag + " your right.",
            "表示されるコンボを打ちましょう。" + RedTag + "赤" + EndTag + "は左手、" + BlueTag + "青" + EndTag + "は右手です。" },
        new[] { Title(Dodge), "DODGE", "ドッジ" },
        new[] { Body(Dodge),
            "Dodge the attacks: " + CyanTag + "slip" + EndTag + " jabs to the side, " + OrangeTag + "duck" + EndTag + " hooks, " +
            MagentaTag + "lean back" + EndTag + " from uppercuts.",
            "攻撃をよけましょう。ジャブは" + CyanTag + "横によける" + EndTag + "、フックは" + OrangeTag + "しゃがむ" + EndTag +
            "、アッパーは" + MagentaTag + "のけぞる" + EndTag + "。" },
    };
}
#endif
