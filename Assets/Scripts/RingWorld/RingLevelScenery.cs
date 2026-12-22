using UdonSharp;
using UnityEngine;

// The arena floats above the gym, so its scenery would otherwise be drawn (and paid for) from the gym too.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingLevelScenery : UdonSharpBehaviour
{
    public RingArenaSession session;
    public GameObject scenery;

    private bool shown = true;

    void Start()
    {
        // RingArenaSessionBuilder recreates the session object, which drops a reference set in the editor
        if (session == null)
        {
            GameObject found = GameObject.Find("RingArenaSession");
            if (found != null) session = found.GetComponent<RingArenaSession>();
        }
        Show(session == null);
    }

    void Update()
    {
        bool want = session == null || session.IsActive();
        if (want != shown) Show(want);
    }

    private void Show(bool value)
    {
        shown = value;
        if (scenery != null) scenery.SetActive(value);
    }
}
