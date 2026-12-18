using UdonSharp;
using UnityEngine;

// The see-through sparring torso. Purely presentational: a mocking head-bob
// on a combo break and a body color flash.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ComboHoloCoach : UdonSharpBehaviour
{
    public Transform head;
    public Renderer[] bodyRenderers;
    public Color baseColor = new Color(0.2f, 0.85f, 1f, 0.35f);

    [Header("Cues")]
    public float mockDuration = 0.9f;
    public float mockAngle = 18f;
    public float mockRate = 4f;

    private Quaternion headBaseRot;
    private float mockStart = -999f;
    private Color flashColor;
    private float flashUntil;
    private float flashDuration;
    private Material[] mats;

    void Start()
    {
        if (head != null) headBaseRot = head.localRotation;
        int n = bodyRenderers != null ? bodyRenderers.Length : 0;
        mats = new Material[n];
        for (int i = 0; i < n; i++)
            if (bodyRenderers[i] != null) mats[i] = bodyRenderers[i].material;
        ApplyColor(baseColor);
    }

    void Update()
    {
        float t = Time.time;
        if (head != null)
        {
            float mk = (t - mockStart) / mockDuration;
            if (mk >= 0f && mk < 1f)
            {
                float env = 1f - mk;
                float a = Mathf.Sin(mk * mockRate * 2f * Mathf.PI) * mockAngle * env;
                head.localRotation = headBaseRot * Quaternion.Euler(Mathf.Abs(a) * 0.5f, 0f, a);
            }
            else
            {
                head.localRotation = headBaseRot;
            }
        }

        if (flashUntil > 0f)
        {
            if (t >= flashUntil)
            {
                flashUntil = 0f;
                ApplyColor(baseColor);
            }
            else
            {
                ApplyColor(Color.Lerp(baseColor, flashColor, (flashUntil - t) / Mathf.Max(flashDuration, 0.001f)));
            }
        }
    }

    public void Mock() { mockStart = Time.time; }

    public void Flash(Color color, float duration)
    {
        flashColor = color;
        flashDuration = duration;
        flashUntil = Time.time + duration;
        ApplyColor(color);
    }

    private void ApplyColor(Color c)
    {
        if (mats == null) return;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] == null) continue;
            mats[i].color = c;
            mats[i].SetColor("_EmissionColor", new Color(c.r, c.g, c.b, 1f) * 0.8f);
        }
    }
}
