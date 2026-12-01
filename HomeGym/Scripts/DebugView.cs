
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;

/// <summary>
/// Debug overlay that displays live state from an ExcerciseTracker.
/// Assign each TMP_Text label in the Inspector and point Tracker at the
/// ExcerciseTracker component in the scene.
/// </summary>
[AddComponentMenu("HomeGym/Debug View")]
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class DebugView : UdonSharpBehaviour
{
    [Header("Labels")]
    [SerializeField] private TMP_Text stateLabel;
    [SerializeField] private TMP_Text exerciseLabel;
    [SerializeField] private TMP_Text repCountLabel;
    [SerializeField] private TMP_Text calibratedHeightLabel;
    [SerializeField] private TMP_Text headHeightLabel;
    [SerializeField] private TMP_Text headPitchLabel;
    [SerializeField] private TMP_Text headSidePitchLabel;
    [SerializeField] private TMP_Text holdTimeLabel;
    [SerializeField] private TMP_Text holdPositionLabel;

    [Header("Height Slider")]
    [SerializeField] private RectTransform handleA;
    [SerializeField] private RectTransform handleB;
    [SerializeField] private RectTransform handleDefault;
    [SerializeField] private RectTransform heightSliderRect;
    [SerializeField] private Slider heightSlider;

    private ExcerciseTracker tracker;

    // ── Lifecycle ────────────────────────────────────────────────────

    void Start()
    {
        if (tracker == null)
        {
            tracker = FindTracker(Networking.LocalPlayer);
        }
    }

    void Update()
    {
        if (tracker == null) return;

        int   state            = tracker.GetCurrentState();
        int   exercise         = tracker.GetSelectedExercise();
        int   repCount         = tracker.GetRepCount();
        float calibHeight      = tracker.GetCalibratedHeight();
        float smoothedHeight   = tracker.GetSmoothedHeadHeight();
        float headHeightPerc   = tracker.GetHeadHeightPercentage();
        float headPitch        = tracker.GetHeadPitch();
        float headSidePitch    = tracker.GetHeadSidePitch();

        SetLabel(stateLabel,         "State",               StateToString(state));
        SetLabel(exerciseLabel,      "Exercise",            tracker.GetExerciseName(exercise));
        SetLabel(repCountLabel,      "Reps",                repCount.ToString());
        SetLabel(calibratedHeightLabel, "Cal. Height", calibHeight.ToString("F1") + "m");
        SetLabel(headHeightLabel,    "Height", smoothedHeight.ToString("F1") + "m / " + headHeightPerc.ToString("F2"));
        SetLabel(headPitchLabel,    "Pitch",         headPitch.ToString("F1") + "°");
        SetLabel(headSidePitchLabel, "Side Pitch",   headSidePitch.ToString("F1") + "°");

        float holdTime         = tracker.GetHoldTime();
        bool  inHoldPosition   = tracker.GetIsInHoldPosition();
        SetLabel(holdTimeLabel,      "Hold Time",     holdTime.ToString("F1") + "s");
        SetLabel(holdPositionLabel,  "Hold Pos",      inHoldPosition ? "HOLDING" : "NO");

        float height = heightSliderRect.rect.height / heightSlider.maxValue;
        float a = tracker.GetExerciseValueA(exercise);
        handleA.anchoredPosition = new Vector2(handleA.anchoredPosition.x, a * height);

        float b = tracker.GetExerciseValueB(exercise);
        handleB.anchoredPosition = new Vector2(handleB.anchoredPosition.x, b * height);

        heightSlider.value = headHeightPerc;
        handleDefault.anchoredPosition = new Vector2(handleDefault.anchoredPosition.x, height);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private ExcerciseTracker FindTracker(VRCPlayerApi player)
    {
        var objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            ExcerciseTracker foundScript = objects[i].GetComponentInChildren<ExcerciseTracker>();
            if (Utilities.IsValid(foundScript)) return foundScript;
        }
        return null;
    }

    private void SetLabel(TMP_Text label, string key, string value)
    {
        if (label == null) return;
        label.text = key + ": " + value;
    }

    private string StateToString(int state)
    {
        switch (state)
        {
            case ExcerciseTracker.STATE_IDLE:        return "Idle";
            case ExcerciseTracker.STATE_CALIBRATING: return "Calibrating";
            case ExcerciseTracker.STATE_TRACKING:    return "Tracking";
            default:                                 return "Unknown (" + state + ")";
        }
    }


}
