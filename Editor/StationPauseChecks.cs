#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System;
using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// No Test Framework package required. Also callable with
// -batchmode -executeMethod StationPauseChecks.Run in the full Unity project.
public static class StationPauseChecks
{
    [MenuItem("Tools/Boxing/Run Station Pause Checks")]
    public static void Run()
    {
        GameObject root = new GameObject("StationPauseChecks (temporary)");
        try
        {
            StationPlayArea area = root.AddUdonSharpComponent<StationPlayArea>();
            StationModeSelector selector = root.AddUdonSharpComponent<StationModeSelector>();
            selector.playArea = area;
            selector.modeRoots = new GameObject[0];
            selector.modeButtons = new PunchTarget[0];
            selector.menu = Child(root, "Mode pads");
            selector.difficultyMenu = Child(root, "Difficulty pads");
            selector.startBoard = Child(root, "Generic board");
            Canvas board = Child(root, "Mode board").AddComponent<Canvas>();
            selector.modeBoards = new[] { board };

            int[] lockedStates = { StationPlayArea.AREA_CALIBRATING, StationPlayArea.AREA_SETTLING,
                StationPlayArea.AREA_PLAYING, StationPlayArea.AREA_PAUSED };
            foreach (int state in lockedStates)
            {
                Set(area, "state", state);
                Invoke(selector, "Update");
                Require(!selector.menu.activeSelf && !selector.difficultyMenu.activeSelf, "pads hidden in state " + state);
                Require(!selector.startBoard.activeSelf && board.enabled, "mode board retained in state " + state);
            }

            Set(area, "pausedAt", 10f);
            Set(area, "inside", false);
            area.pauseTimeout = 60f;
            Invoke(area, "TickPause", 69.9f);
            Require(area.GetState() == StationPlayArea.AREA_PAUSED, "run retained before timeout");
            Require(area.StatusText() == "PAUSED - STEP BACK IN", "paused prompt has no mode selection");

            // An interrupted resume returns to paused, not idle or a new run.
            Set(area, "state", StationPlayArea.AREA_CALIBRATING);
            Set(area, "resumeAfterCalibration", true);
            Invoke(area, "CancelCalibration");
            Require(area.GetState() == StationPlayArea.AREA_PAUSED, "cancelled resume retains run");
            Invoke(selector, "Update");
            Require(!selector.menu.activeSelf, "cancelled resume does not show mode selection");

            // Expiry wins even when the player is already back inside.
            Set(area, "pausedAt", 10f);
            Set(area, "inside", true);
            Invoke(area, "TickPause", 70f);
            Require(area.GetState() == StationPlayArea.AREA_IDLE, "timeout wins on re-entry");
            Require(!(bool)Get(area, "resumeAfterCalibration"), "expired resume flag cleared");
            Invoke(selector, "Update");
            Require(selector.menu.activeSelf && selector.startBoard.activeSelf, "mode selection returns after expiry");
            Require(!selector.difficultyMenu.activeSelf && !board.enabled, "expired run board hidden");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
        Debug.Log("[StationPauseChecks] All checks passed. Verify VR re-entry/calibration in ClientSim or Build and Test.");
    }

    private static GameObject Child(GameObject root, string name)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(root.transform, false);
        return child;
    }

    private static object Invoke(object target, string method, params object[] args)
    {
        return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    }

    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    private static object Get(object target, string field)
    {
        return target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    }

    private static void Require(bool passed, string label)
    {
        if (!passed) throw new Exception("[StationPauseChecks] Failed: " + label);
    }
}
#endif
