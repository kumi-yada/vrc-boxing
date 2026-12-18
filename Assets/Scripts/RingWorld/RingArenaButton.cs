using UdonSharp;
using UnityEngine;

// A button on the arena's room setup panel (FINISH, LEAVE): interacting with it (laser, hand or desktop click) sends
// `eventName` to the RingArenaSession.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingArenaButton : UdonSharpBehaviour
{
    public RingArenaSession session;
    public string eventName = "_FinishRoom";

    public override void Interact()
    {
        if (session != null) session.SendCustomEvent(eventName);
    }
}
