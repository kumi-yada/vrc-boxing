using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

[AddComponentMenu("HomeGym/Exercise HUD")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ExerciseHud : UdonSharpBehaviour
{
    [SerializeField] private ExcerciseTracker tracker;

    [Header("Layout")]
    [SerializeField] private GameObject content;
    [SerializeField] private GameObject gauge;
    [SerializeField] private GameObject promptPanel;
    [SerializeField] private RectTransform track;
    [SerializeField] private RectTransform zone;
    [SerializeField] private RectTransform lineA;
    [SerializeField] private RectTransform lineB;
    [SerializeField] private RectTransform marker;

    [Header("Graphics")]
    [SerializeField] private Image zoneImage;
    [SerializeField] private Image lineAImage;
    [SerializeField] private Image lineBImage;
    [SerializeField] private Image markerImage;

    [Header("Text")]
    [SerializeField] private TextMeshProUGUI exerciseLabel;
    [SerializeField] private TextMeshProUGUI countLabel;
    [SerializeField] private TextMeshProUGUI unitLabel;
    [SerializeField] private TextMeshProUGUI promptLabel;

    [Header("Colors")]
    // Matches the holo kit: GoColor, TextColor and a dimmed Cyan, with an amber warning.
    [SerializeField] private Color goodColor = new Color(0.3f, 1f, 0.65f, 1f);
    [SerializeField] private Color activeColor = new Color(0.86f, 0.97f, 1f, 1f);
    [SerializeField] private Color dimColor = new Color(0.3f, 0.9f, 1f, 0.3f);
    [SerializeField] private Color warnColor = new Color(1f, 0.7f, 0.25f, 1f);

    [Header("Gauge")]
    [Tooltip("Minimum headroom shown above and below the thresholds, as a fraction of standing head height.")]
    [SerializeField] private float minPadding = 0.12f;
    [SerializeField] private float repPunchScale = 0.35f;
    [SerializeField] private float repPunchDecay = 6f;

    private int _lastCount = -1;
    private int _lastExercise = -2;
    private int _lastState = -1;
    private string _lastPrompt = "";
    private float _punch;
    private bool _hudEnabled = true;

    // The exercise name comes from the Localization tables (key "exercise." + English name without spaces or dashes),
    // as on the exercise menu, looked up again when the exercise or the language changes. Without the
    // manager or the key the English name stays up.
    private LocalizationManager localization;
    private int _nameLanguage = -1;

    // Unit captions under the count, read from the same tables as the exercise menu's live count.
    private string _txtGetReady = "GET READY";
    private string _txtReps = "REPS";
    private string _txtTime = "TIME";

    // Prompts under the gauge, from the hud.* keys.
    private string _txtStandTall = "STAND TALL";
    private string _txtHold = "HOLD";
    private string _txtGoLower = "GO LOWER";
    private string _txtGoHigher = "GO HIGHER";
    private string _txtComeUp = "COME UP";
    private string _txtGoDown = "GO DOWN";
    private string _txtLookDown = "LOOK DOWN";
    private string _txtLookUp = "LOOK UP";
    private string _txtLevelHead = "LEVEL YOUR HEAD";

    void Start()
    {
        if (!Networking.IsOwner(gameObject))
        {
            gameObject.SetActive(false);
            return;
        }
        content.SetActive(false);
    }

    void Update()
    {
        if (tracker == null) return;
        if (!_hudEnabled)
        {
            if (content.activeSelf) content.SetActive(false);
            return;
        }

        int state = tracker.GetCurrentState();
        int exercise = tracker.GetSelectedExercise();
        bool visible = exercise != ExcerciseTracker.EXERCISE_NONE && state != ExcerciseTracker.STATE_IDLE;
        if (content.activeSelf != visible) content.SetActive(visible);
        if (!visible)
        {
            _lastState = -1;
            return;
        }

        int language = GetLanguage();
        if (exercise != _lastExercise || language != _nameLanguage)
        {
            _lastExercise = exercise;
            if (language != _nameLanguage)
            {
                _nameLanguage = language;
                _txtGetReady = Translate("exercise.getready", "GET READY");
                _txtReps = Translate("exercise.reps", "REPS");
                _txtTime = Translate("exercise.time", "TIME");
                _txtStandTall = Translate("hud.standtall", "STAND TALL");
                _txtHold = Translate("hud.hold", "HOLD");
                _txtGoLower = Translate("hud.golower", "GO LOWER");
                _txtGoHigher = Translate("hud.gohigher", "GO HIGHER");
                _txtComeUp = Translate("hud.comeup", "COME UP");
                _txtGoDown = Translate("hud.godown", "GO DOWN");
                _txtLookDown = Translate("hud.lookdown", "LOOK DOWN");
                _txtLookUp = Translate("hud.lookup", "LOOK UP");
                _txtLevelHead = Translate("hud.levelhead", "LEVEL YOUR HEAD");
                _lastCount = -1; // SetCount only rewrites the unit when the count changes.
            }
            exerciseLabel.text = GetExerciseName(exercise).ToUpper();
        }

        if (state != _lastState)
        {
            _lastState = state;
            _lastCount = -1;
        }

        if (state == ExcerciseTracker.STATE_CALIBRATING)
        {
            if (gauge.activeSelf) gauge.SetActive(false);
            SetCount(Mathf.CeilToInt(tracker.GetRemainingCalibrationTime()), _txtGetReady);
            SetPrompt(_txtStandTall, activeColor);
            return;
        }

        // Show a head gauge for exercises whose head-height condition can be tuned.
        bool headGauge = tracker.UsesHeadGauge(exercise);
        if (gauge.activeSelf != headGauge) gauge.SetActive(headGauge);

        bool hold = tracker.IsHoldExercise(exercise);
        int count = hold ? Mathf.FloorToInt(tracker.GetHoldTime()) : tracker.GetRepCount();
        if (count > _lastCount && _lastCount >= 0 && !hold) _punch = 1f;
        SetCount(count, hold ? _txtTime : _txtReps);

        _punch = Mathf.Max(0f, _punch - Time.deltaTime * repPunchDecay);
        countLabel.transform.localScale = Vector3.one * (1f + _punch * repPunchScale);

        if (headGauge) UpdateGauge(exercise, hold);
        else
        {
            string angleHint = GetAngleHint(exercise);
            SetPrompt(angleHint != "" ? angleHint : tracker.GetExerciseHint(exercise), activeColor);
        }
    }

    public void SetHudEnabled(bool hudEnabled)
    {
        _hudEnabled = hudEnabled;
        _lastState = -1;
        _lastExercise = -2;
    }

    private int GetLanguage()
    {
        if (localization == null)
        {
            GameObject found = GameObject.Find("Localization");
            if (found != null) localization = found.GetComponent<LocalizationManager>();
            if (localization == null) return -1;
        }
        return localization.CurrentLanguage;
    }

    private string GetExerciseName(int exercise)
    {
        string english = tracker.GetExerciseName(exercise);
        if (localization == null) return english;
        string key = "exercise." + english.ToLower().Replace(" ", "").Replace("-", "");
        string text = localization.GetText(key);
        return text != key ? text : english;
    }

    private string Translate(string key, string fallback)
    {
        if (localization == null) return fallback;
        string text = localization.GetText(key);
        return text != key ? text : fallback;
    }

    private void UpdateGauge(int exercise, bool hold)
    {
        float a = tracker.GetGaugeLineA(exercise);
        float b = tracker.GetGaugeLineB(exercise);
        float lo = Mathf.Min(a, b);
        float hi = Mathf.Max(a, b);
        // Delta exercises move only a few centimetres; zoom in rather than using
        // the normal standing-height padding, which would hide that movement.
        float padding = tracker.IsDeltaExercise(exercise) ? 0.005f / tracker.GetCalibratedHeight() : minPadding;
        float pad = Mathf.Max(padding, hi - lo);
        lo = Mathf.Max(0f, lo - pad);
        hi = hi + pad;

        float height = track.rect.height;
        float ratio = tracker.GetGaugeValue(exercise);
        float yA = Mathf.InverseLerp(lo, hi, a) * height;
        float yB = Mathf.InverseLerp(lo, hi, b) * height;

        SetY(lineA, yA);
        SetY(lineB, yB);
        SetY(marker, Mathf.InverseLerp(lo, hi, ratio) * height);

        string angleHint = GetAngleHint(exercise);

        if (tracker.UsesHeadZone(exercise))
        {
            float bottom = Mathf.Min(yA, yB);
            SetZone(bottom, Mathf.Abs(yB - yA));

            bool holding = tracker.GetIsInHoldPosition();
            Color edge = holding ? goodColor : activeColor;
            lineAImage.color = edge;
            lineBImage.color = edge;
            zoneImage.color = WithAlpha(goodColor, holding ? 0.45f : 0.2f);
            markerImage.color = holding ? goodColor : warnColor;

            if (holding) SetPrompt(hold ? _txtHold : tracker.GetExerciseHint(exercise), goodColor);
            else if (ratio >= b) SetPrompt(_txtGoLower, warnColor);
            else if (ratio <= a) SetPrompt(_txtGoHigher, warnColor);
            else SetPrompt(angleHint, warnColor);
            return;
        }

        bool reachedBottom = tracker.GetIsInDownPhase();
        bool riseFirst = a > b;
        if (reachedBottom)
        {
            if (riseFirst) SetZone(0f, yB);
            else SetZone(yB, height - yB);
        }
        else
        {
            if (riseFirst) SetZone(yA, height - yA);
            else SetZone(0f, yA);
        }

        lineAImage.color = reachedBottom ? dimColor : goodColor;
        lineBImage.color = reachedBottom ? goodColor : dimColor;
        zoneImage.color = WithAlpha(goodColor, 0.3f);

        if (reachedBottom)
        {
            markerImage.color = goodColor;
            SetPrompt(riseFirst ? "LOWER BACK DOWN" : _txtComeUp, goodColor);
        }
        else if (angleHint != "")
        {
            markerImage.color = warnColor;
            SetPrompt(angleHint, warnColor);
        }
        else
        {
            markerImage.color = activeColor;
            SetPrompt(riseFirst ? tracker.GetExerciseHint(exercise) : _txtGoDown, goodColor);
        }
    }

    private string GetAngleHint(int exercise)
    {
        float pitch = tracker.GetHeadPitch();
        float minPitch = tracker.GetExercisePitch(exercise);
        float maxPitch = tracker.GetExerciseMaxPitch(exercise);
        if (minPitch > ExcerciseTracker.MIN_PITCH && pitch < minPitch) return _txtLookDown;
        if (maxPitch > ExcerciseTracker.MIN_PITCH && pitch > maxPitch) return _txtLookUp;

        float side = tracker.GetHeadSidePitch();
        float minSide = tracker.GetExerciseSidePitch(exercise);
        float maxSide = tracker.GetExerciseSideMaxPitch(exercise);
        if (minSide > ExcerciseTracker.MIN_PITCH && side < minSide) return _txtLevelHead;
        if (maxSide > ExcerciseTracker.MIN_PITCH && side > maxSide) return _txtLevelHead;
        return "";
    }

    private void SetCount(int count, string unit)
    {
        if (count == _lastCount) return;
        _lastCount = count;
        countLabel.text = count.ToString();
        unitLabel.text = unit;
    }

    private void SetPrompt(string prompt, Color color)
    {
        promptLabel.color = color;
        if (prompt == _lastPrompt) return;
        _lastPrompt = prompt;
        promptLabel.text = prompt;
        promptPanel.SetActive(prompt != "");
    }

    private void SetZone(float bottom, float size)
    {
        zone.anchoredPosition = new Vector2(zone.anchoredPosition.x, bottom);
        zone.sizeDelta = new Vector2(zone.sizeDelta.x, size);
    }

    private static void SetY(RectTransform rt, float y)
    {
        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, y);
    }

    private static Color WithAlpha(Color c, float alpha)
    {
        return new Color(c.r, c.g, c.b, alpha);
    }
}
