#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System;
using System.Reflection;
using TMPro;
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
            selector.modeRoots = new GameObject[3];
            selector.modeNames = new[] { "REACTION", "COMBO", "DODGE" };
            selector.modeButtons = new PunchTarget[3];
            selector.menu = Child(root, "Mode pads");
            selector.difficultyMenu = Child(root, "Difficulty pads");
            selector.startBoard = Child(root, "Generic board");
            selector.startText = selector.startBoard.AddComponent<TextMeshProUGUI>();
            Set(selector, "current", 0);
            for (int i = 0; i < 3; i++)
            {
                GameObject pad = Child(selector.menu, "Mode" + i);
                selector.modeButtons[i] = pad.AddUdonSharpComponent<PunchTarget>();
                Child(Child(Child(pad, "Pad"), "Face"), "Label").AddComponent<TextMeshProUGUI>();
            }
            Canvas board = Child(root, "Mode board").AddComponent<Canvas>();
            selector.modeBoards = new[] { board };

            int[] lockedStates = { StationPlayArea.AREA_CALIBRATING, StationPlayArea.AREA_SETTLING,
                StationPlayArea.AREA_PLAYING };
            foreach (int state in lockedStates)
            {
                Set(area, "state", state);
                Invoke(selector, "Update");
                Require(!selector.menu.activeSelf && !selector.difficultyMenu.activeSelf, "pads hidden in state " + state);
                Require(!selector.startBoard.activeSelf && board.enabled, "mode board retained in state " + state);
            }

            Set(area, "state", StationPlayArea.AREA_PAUSED);
            Set(area, "inside", false);
            Require(!area.RequestQuit(), "cannot quit from outside");
            Require(area.StatusText() == "PAUSED - STEP BACK IN", "paused prompt has no mode selection");
            Set(area, "inside", true);
            for (int i = 0; i < 3; i++) Invoke(selector, "Update");
            Require(area.GetState() == StationPlayArea.AREA_PAUSED, "re-entry and menu updates do not resume or abort");
            Require(selector.menu.activeSelf && !selector.difficultyMenu.activeSelf, "pause choices shown without difficulty pads");
            Require(selector.startBoard.activeSelf && !board.enabled, "pause prompt replaces mode board");
            Require(selector.startText.text == "REACTION\nPAUSED\nCONTINUE OR QUIT", "pause prompt has only continue/quit");
            Require(Label(selector, 0) == "CONTINUE" && Label(selector, 2) == "QUIT", "outer pads labelled continue/quit");
            Require(!selector.modeButtons[1].gameObject.activeSelf, "middle mode pad hidden");
            Require(!area.RequestStart(), "old start pads cannot bypass pause choices");

            // An interrupted resume returns to paused, not idle or a new run.
            Set(area, "state", StationPlayArea.AREA_CALIBRATING);
            Set(area, "resumeAfterCalibration", true);
            Invoke(area, "CancelCalibration");
            Require(area.GetState() == StationPlayArea.AREA_PAUSED, "cancelled resume retains run");
            Invoke(selector, "Update");
            Require(selector.menu.activeSelf && Label(selector, 0) == "CONTINUE", "cancelled resume returns to pause choices");

            // Only an explicit quit discards the run.
            Set(area, "inside", true);
            Require(area.RequestQuit(), "explicit quit accepted");
            Require(area.GetState() == StationPlayArea.AREA_IDLE, "quit returns to idle");
            Require(!(bool)Get(area, "resumeAfterCalibration"), "quit clears resume flag");
            Invoke(selector, "Update");
            Require(selector.menu.activeSelf && selector.startBoard.activeSelf, "mode selection returns after quit");
            for (int i = 0; i < 3; i++)
            {
                Require(selector.modeButtons[i].gameObject.activeSelf, "mode pad restored " + i);
                Require(Label(selector, i) == selector.modeNames[i], "mode label restored " + i);
            }
            Require(!area.RequestQuit(), "duplicate quit ignored");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
        Debug.Log("[StationPauseChecks] All checks passed. Verify VR Continue/calibration in Build and Test.");
    }

    private static string Label(StationModeSelector selector, int index)
    {
        return selector.modeButtons[index].transform.Find("Pad/Face/Label").GetComponent<TextMeshProUGUI>().text;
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
