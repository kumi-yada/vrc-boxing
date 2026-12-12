using UdonSharp;
using UnityEngine;

// Sits on the root of the ring's Pylon prefab. RingWorldTransition calls SetRise while the local player enters and
// leaves the ring: every child except the solid Base and the Emitter is holographic and grows up from the floor (scaling in Y and
// moving in Y by the same factor keeps its bottom on the floor). Fully local, no syncing.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingPylon : UdonSharpBehaviour
{
    [Tooltip("Names of the children that stay put and always stay visible; every other child animates")]
    public string[] fixedChildNames = new string[] { "Base", "Emitter" };

    private bool cached;
    private Transform[] parts;
    private float[] baseScaleY;
    private float[] basePosY;
    private int partCount;

    // k: 0 = holographic parts hidden, 1 = fully risen. Parts are hidden entirely at 0.
    public void SetRise(float k)
    {
        if (!cached) Cache();
        bool visible = k > 0f;
        for (int i = 0; i < partCount; i++)
        {
            Transform part = parts[i];
            if (part.gameObject.activeSelf != visible) part.gameObject.SetActive(visible);
            if (!visible) continue;
            Vector3 scale = part.localScale;
            scale.y = Mathf.Max(baseScaleY[i] * k, 0.0001f);
            part.localScale = scale;
            Vector3 pos = part.localPosition;
            pos.y = basePosY[i] * k;
            part.localPosition = pos;
        }
    }

    private bool IsFixed(string childName)
    {
        for (int i = 0; i < fixedChildNames.Length; i++)
            if (fixedChildNames[i] == childName) return true;
        return false;
    }

    // Lazy so it works whichever of this Start and the caller's runs first.
    private void Cache()
    {
        cached = true;
        int count = transform.childCount;
        parts = new Transform[count];
        baseScaleY = new float[count];
        basePosY = new float[count];
        int n = 0;
        for (int i = 0; i < count; i++)
        {
            Transform child = transform.GetChild(i);
            if (IsFixed(child.name)) continue;
            parts[n] = child;
            baseScaleY[n] = child.localScale.y;
            basePosY[n] = child.localPosition.y;
            n++;
        }
        partCount = n;
    }
}
