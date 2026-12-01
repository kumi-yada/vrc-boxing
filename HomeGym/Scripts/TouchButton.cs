
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Dynamics;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class TouchButton : UdonSharpBehaviour
{
    [Header("Hold Settings")]
    [SerializeField, Min(0f)] private float holdTimeSeconds = 0.5f;

    [Header("Event Target")]
    [SerializeField] private UdonBehaviour targetBehaviour;
    [SerializeField] private string targetEventName = "OnButtonPressed";

    [Header("Optional Events")]
    [SerializeField] private UdonBehaviour onPressDownBehaviour;
    [SerializeField] private string onPressDownEventName = "OnPressDown";
    [SerializeField] private UdonBehaviour onPressUpBehaviour;
    [SerializeField] private string onPressUpEventName = "OnPressUp";
    [SerializeField] private UdonBehaviour onActivateBehaviour;
    [SerializeField] private string onActivateEventName = "OnActivate";


    private bool isTouching;
    private bool hasTriggered;
    private float touchStartTime;

    void Start()
    {
        isTouching = false;
        hasTriggered = false;
        touchStartTime = 0f;
    }

    void Update()
    {
        if (!isTouching || hasTriggered)
        {
            return;
        }

        if (Time.time - touchStartTime < holdTimeSeconds)
        {
            return;
        }

        hasTriggered = true;
        // Udon cannot invoke Button.onClick; trigger Udon events directly.
        SendEventToTarget(targetBehaviour, targetEventName);
        SendEventToTarget(onActivateBehaviour, onActivateEventName);
    }

    public override void OnContactEnter(ContactEnterInfo contactInfo)
    {
        isTouching = true;
        hasTriggered = false;
        touchStartTime = Time.time;

        SendEventToTarget(onPressDownBehaviour, onPressDownEventName);
    }

    public override void OnContactExit(ContactExitInfo contactInfo)
    {
        isTouching = false;
        hasTriggered = false;

        SendEventToTarget(onPressUpBehaviour, onPressUpEventName);
    }

    private void SendEventToTarget(UdonBehaviour behaviour, string eventName)
    {
        if (!Utilities.IsValid(behaviour) || string.IsNullOrWhiteSpace(eventName))
        {
            return;
        }

        behaviour.SendCustomEvent(eventName);
    }
}
