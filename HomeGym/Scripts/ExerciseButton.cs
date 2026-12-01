
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using TMPro;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ExerciseButton : UdonSharpBehaviour
{
    private const int BUTTON_MODE_EXERCISE = 0;
    private const int BUTTON_MODE_GROUP = 1;
    private const int BUTTON_MODE_BACK = 2;

    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private float gap = 0.15f;

    public int exerciseId;
    public ExcerciseTracker tracker;
    private ExcerciseUI ui;
    private string groupName;
    private int buttonMode = BUTTON_MODE_EXERCISE;

    private RectTransform rectTransform;

    void Start()
    {
    }

    public void SetExerciseId(int id, ExcerciseTracker tracker)
    {
        SetExerciseId(id, tracker, id);
    }

    public void SetExerciseId(int id, ExcerciseTracker tracker, int rowIndex)
    {
        buttonMode = BUTTON_MODE_EXERCISE;
        exerciseId = id;
        this.tracker = tracker;
        ui = null;
        groupName = "";

        if (label != null)
        {
            label.text = tracker.GetExerciseName(exerciseId);
        }

        rectTransform = GetComponent<RectTransform>();
        SetRowPosition(rowIndex);
    }

    public void SetGroupButton(string group, ExcerciseUI uiController, int rowIndex)
    {
        buttonMode = BUTTON_MODE_GROUP;
        tracker = null;
        ui = uiController;
        groupName = group;

        if (label != null)
        {
            label.text = group;
        }

        rectTransform = GetComponent<RectTransform>();
        SetRowPosition(rowIndex);
    }

    public void SetBackButton(ExcerciseUI uiController, string text, int rowIndex)
    {
        buttonMode = BUTTON_MODE_BACK;
        tracker = null;
        ui = uiController;
        groupName = "";

        if (label != null)
        {
            label.text = text;
        }

        rectTransform = GetComponent<RectTransform>();
        SetRowPosition(rowIndex);
    }

    private void SetRowPosition(int rowIndex)
    {
        if (rectTransform == null) return;
        rectTransform.anchoredPosition = new Vector2(
            rectTransform.anchoredPosition.x,
            -rowIndex * gap);
    }

    public void OnButtonPressed()
    {
        switch (buttonMode)
        {
            case BUTTON_MODE_EXERCISE:
                if (tracker != null)
                {
                    tracker.SelectExercise(exerciseId);
                    Debug.Log($"Selected exercise {exerciseId} - {tracker.GetExerciseName(exerciseId)}", this);
                }
                break;

            case BUTTON_MODE_GROUP:
                if (ui != null)
                {
                    ui.OnExerciseGroupSelected(groupName);
                }
                break;

            case BUTTON_MODE_BACK:
                if (ui != null)
                {
                    ui.OnBackToExerciseGroups();
                }
                break;
        }
    }

    public ExcerciseTracker FindTracker(VRCPlayerApi player)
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
}