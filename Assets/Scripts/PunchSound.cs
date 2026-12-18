using UdonSharp;
using UnityEngine;

// The one punch hit sound. Lives on the AudioPool object; the punch bags, the dummy targets and the mode pads call
// Play with the hit position and a 0..1 power, and the clip (a slot in the AudioPool's clips list), volume and pitch
// are decided here only. Faster punches play louder and lower.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class PunchSound : UdonSharpBehaviour
{
    public const string ObjectName = "AudioPool";

    public AudioPool pool;
    [Tooltip("Index of the punch clip in the AudioPool's clips list")]
    public int clipIndex = 0;
    public float minVolume = 0.3f;
    public float maxVolume = 1f;
    public float softPitch = 1.12f;
    public float hardPitch = 0.92f;
    public float pitchJitter = 0.04f;

    public void Play(Vector3 position, float power)
    {
        if (pool == null) return;
        float pitch = Mathf.Lerp(softPitch, hardPitch, power) + Random.Range(-pitchJitter, pitchJitter);
        pool.PlayLocalIndexShaped(clipIndex, position, Mathf.Lerp(minVolume, maxVolume, power), pitch);
    }
}
