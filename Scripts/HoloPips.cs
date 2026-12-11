using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// The row of squares in a station board's bottom right (the HoloPips prefab). At rest they are a static fade; while
// chasing, a bright spot runs along them like a loader. Idle rows are disabled, so they cost no Update.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class HoloPips : UdonSharpBehaviour
{
    [Tooltip("The squares, left to right")]
    public Image[] pips;
    [Tooltip("Sweeps of the row per second while chasing")]
    public float chaseSpeed = 1.6f;
    [Tooltip("Alpha of the first square at rest; each next one is restStep lower")]
    public float restAlpha = 0.9f;
    public float restStep = 0.17f;
    [Tooltip("Alpha of the squares the bright spot is not near")]
    public float chaseDimAlpha = 0.12f;

    void Start()
    {
        if (!enabled) return;
        enabled = false;
        PaintRest();
    }

    public void SetChasing(bool chasing)
    {
        if (enabled == chasing) return;
        enabled = chasing;
        if (!chasing) PaintRest();
    }

    void Update()
    {
        int count = pips.Length;
        float head = Mathf.Repeat(Time.time * chaseSpeed, 1f) * (count + 2f) - 1f;
        for (int i = 0; i < count; i++)
            SetAlpha(i, Mathf.Lerp(chaseDimAlpha, 1f, Mathf.Clamp01(1f - Mathf.Abs(i - head) / 2f)));
    }

    private void PaintRest()
    {
        for (int i = 0; i < pips.Length; i++) SetAlpha(i, restAlpha - i * restStep);
    }

    private void SetAlpha(int i, float alpha)
    {
        if (pips[i] == null) return;
        Color c = pips[i].color;
        pips[i].color = new Color(c.r, c.g, c.b, alpha);
    }
}
