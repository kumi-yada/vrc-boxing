using UdonSharp;
using UnityEngine;

// The START pad on the boxing ring's prompt: interacting with it (laser, hand or desktop click) starts the
// transition into the arena.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingWorldStartButton : UdonSharpBehaviour
{
    public RingWorldTransition transition;

    public override void Interact()
    {
        if (transition != null) transition._StartTransition();
    }
}
