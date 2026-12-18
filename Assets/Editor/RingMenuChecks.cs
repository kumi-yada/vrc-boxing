#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System;
using System.Reflection;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

// No Test Framework dependency; also callable with -executeMethod RingMenuChecks.Run.
public static class RingMenuChecks
{
    [MenuItem("Tools/Boxing Ring/Run Menu Checks")]
    public static void Run()
    {
        GameObject root = new GameObject("RingMenuChecks (temporary)");
        try
        {
            RingArenaSession session = root.AddUdonSharpComponent<RingArenaSession>();
            session.panel = Child(root, "Panel").transform;
            session.titleText = Label(session.panel.gameObject, "Title");
            session.bodyText = Label(session.panel.gameObject, "Body");
            session.finishButton = Child(session.panel.gameObject, "Finish");
            session.finishText = Label(session.finishButton, "Label");
            session.newRoomButton = Child(session.panel.gameObject, "NewRoom");
            session.newRoomText = Label(session.newRoomButton, "Label");
            session.leaveButton = Child(session.panel.gameObject, "Leave");
            session.leaveText = Label(session.leaveButton, "Label");

            int[] setup = { RingArenaSession.STATE_OFF, RingArenaSession.STATE_HEIGHT,
                RingArenaSession.STATE_SETTLE, RingArenaSession.STATE_ROOM,
                RingArenaSession.STATE_CONFIRM, RingArenaSession.STATE_READY };
            foreach (int state in setup)
            {
                Set(session, "state", state);
                session._TogglePauseMenu();
                Require(session.GetState() == state, "gesture cannot bypass setup " + state);
            }

            Set(session, "state", RingArenaSession.STATE_READY);
            session._StartGame();
            Require(session.GetState() == RingArenaSession.STATE_PLAYING, "start after reveal");
            Require((bool)Get(session, "gameStarted"), "run started");
            session._TogglePauseMenu();
            Require(session.GetState() == RingArenaSession.STATE_PAUSED, "gesture pauses");
            Require(session.panel.gameObject.activeSelf, "pause panel visible");
            Require(session.titleText.text == "GAME PAUSED", "pause title");
            Require(session.finishText.text == "RESUME", "resume choice");
            Require(session.newRoomText.text == "RESTART ROOM\nCALIBRATION", "recalibration choice");
            Require(session.leaveText.text == "LEAVE TO\nTRAINING ROOM", "leave destination");
            Require(session.finishButton.activeSelf && session.newRoomButton.activeSelf && session.leaveButton.activeSelf,
                "all pause actions visible");

            session._FinishRoom();
            Require(session.GetState() == RingArenaSession.STATE_PLAYING, "resume button resumes");
            Require(!session.panel.gameObject.activeSelf, "resume hides panel");
            session._TogglePauseMenu();
            session._TogglePauseMenu();
            Require(session.GetState() == RingArenaSession.STATE_PLAYING, "second hold resumes");

            session._TogglePauseMenu();
            session._NewRoom();
            Require(session.GetState() == RingArenaSession.STATE_ROOM && session.IsRebuildingRoom(), "restart captures room");
            Require((bool)Get(session, "gameStarted"), "restart retains run");
            session._TogglePauseMenu();
            Require(session.GetState() == RingArenaSession.STATE_ROOM, "hold cannot resume during capture");
            Set(session, "state", RingArenaSession.STATE_READY);
            session._StartGame();
            Require(session.GetState() == RingArenaSession.STATE_PLAYING && !session.IsRebuildingRoom(), "reveal resumes run");

            // End must clean up from pause, capture and reveal, not just PLAYING.
            int[] exits = { RingArenaSession.STATE_PAUSED, RingArenaSession.STATE_ROOM, RingArenaSession.STATE_READY };
            foreach (int state in exits)
            {
                Set(session, "state", state);
                Set(session, "gameStarted", true);
                Set(session, "rebuildingRoom", true);
                session._Leave();
                Require(!session.IsActive() && !session.IsRebuildingRoom(), "leave clears state " + state);
                Require(!(bool)Get(session, "gameStarted"), "leave ends retained run " + state);
                Require(!session.panel.gameObject.activeSelf, "leave hides menu " + state);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
        Debug.Log("[RingMenuChecks] All checks passed. Verify input, touch and game callbacks in VR Build and Test.");
    }

    private static GameObject Child(GameObject parent, string name)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent.transform, false);
        return child;
    }

    private static TextMeshProUGUI Label(GameObject parent, string name)
    {
        return Child(parent, name).AddComponent<TextMeshProUGUI>();
    }

    private static FieldInfo Field(string name)
    {
        return typeof(RingArenaSession).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
    }

    private static void Set(RingArenaSession session, string name, object value) { Field(name).SetValue(session, value); }
    private static object Get(RingArenaSession session, string name) { return Field(name).GetValue(session); }
    private static void Require(bool passed, string message)
    {
        if (!passed) throw new Exception("[RingMenuChecks] Failed: " + message);
    }
}
#endif
