
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// Trigger volume in which the local player may open their exercise menu.
/// Place on a GameObject with a trigger collider.
/// </summary>
[AddComponentMenu("HomeGym/Workout Area")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class WorkoutArea : UdonSharpBehaviour
{
    private const float FindRetrySeconds = 1f;

    private ExcerciseUI _ui;
    private bool _localInside;
    private bool _reportedInside;
    private bool _retryPending;

    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        _localInside = true;
        SyncWithUI();
    }

    public override void OnPlayerTriggerExit(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        _localInside = false;
        SyncWithUI();
    }

    public void _RetrySync()
    {
        _retryPending = false;
        SyncWithUI();
    }

    private void SyncWithUI()
    {
        if (_localInside == _reportedInside) return;

        if (_ui == null) _ui = FindUI(Networking.LocalPlayer);
        if (_ui == null)
        {
            // Player objects may not be spawned yet when the player joins inside the area.
            if (!_retryPending)
            {
                _retryPending = true;
                SendCustomEventDelayedSeconds(nameof(_RetrySync), FindRetrySeconds);
            }
            return;
        }

        _reportedInside = _localInside;
        if (_localInside) _ui.EnterWorkoutArea();
        else _ui.ExitWorkoutArea();
    }

    private ExcerciseUI FindUI(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return null;
        var objects = Networking.GetPlayerObjects(player);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!Utilities.IsValid(objects[i])) continue;
            ExcerciseUI found = objects[i].GetComponentInChildren<ExcerciseUI>();
            if (Utilities.IsValid(found)) return found;
        }
        return null;
    }
}
