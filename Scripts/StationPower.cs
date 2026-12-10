using UdonSharp;
using VRC.Udon;
using UnityEngine;

// Powers the training station's holograms up while the local player stands in the play area and down when they
// leave, so an empty station is just the stance mat and a dark projector. One power level runs along a timeline and
// every part animates in its own window of it, so powering up plays in order (lens and floor glow, the beam rising,
// the boards opening, the pads popping in) and powering down plays the same thing backwards. Look only: the games,
// the mode selector and the play area keep running underneath. Fully local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StationPower : UdonSharpBehaviour
{
    public const int STYLE_DISC = 0;    // grows out from its centre
    public const int STYLE_BEAM = 1;    // rises from its base
    public const int STYLE_PANEL = 2;   // a thin line that widens, then opens up and down
    public const int STYLE_POP = 3;     // grows with a little overshoot

    // nothing is ever scaled to exactly zero, so no renderer or collider ends up degenerate
    private const float MIN_SCALE = 0.0001f;
    private const float BACK_C1 = 1.70158f;
    private const float BACK_C3 = BACK_C1 + 1f;

    public StationPlayArea playArea;

    [Header("Parts (same order in every array; windows are 0..1 of the power-up)")]
    public Transform[] parts;
    public int[] partStyles;
    public float[] partStarts;
    public float[] partEnds;

    [Header("Pads")]
    [Tooltip("Parent of every punch pad: switched off entirely while the pads are fully powered down")]
    public GameObject padsRoot;
    [Tooltip("Power level the pads start appearing at; padsRoot is active above it")]
    public float padsFrom = 0.55f;

    [Header("Projector lens")]
    public Renderer lens;
    public float lensEnd = 0.2f;

    [Header("Timing (s)")]
    public float powerUpTime = 1.4f;
    public float powerDownTime = 0.7f;

    [Header("Sound")]
    public AudioSource audioSource;
    public AudioClip powerUpClip;
    public AudioClip powerDownClip;

    private Vector3[] baseScales;
    private float level;
    private float shownLevel = -1f;
    private bool on;
    private Material lensMat;
    private Color lensEmission;

    void Start()
    {
        int n = parts != null ? parts.Length : 0;
        baseScales = new Vector3[n];
        for (int i = 0; i < n; i++)
            if (parts[i] != null) baseScales[i] = parts[i].localScale;
        if (lens != null)
        {
            lensMat = lens.material;
            lensEmission = lensMat.GetColor("_EmissionColor");
        }
        level = 0f;
        Apply();
    }

    private AudioPool _sfxPool;

    // Plays through the shared pool's SFX volume; unscaled when the pool isn't found.
    private void PlaySfx(AudioSource source, AudioClip clip, float volume)
    {
        if (source == null || clip == null) return;
        if (_sfxPool == null)
        {
            GameObject poolObject = GameObject.Find(AudioPool.ObjectName);
            if (poolObject != null) _sfxPool = (AudioPool)poolObject.GetComponent(typeof(UdonBehaviour));
        }
        if (_sfxPool != null) _sfxPool.PlayOnSource(source, clip, volume);
        else source.PlayOneShot(clip, volume);
    }

    void Update()
    {
        bool want = playArea == null || playArea.IsInside();
        if (want != on)
        {
            on = want;
            AudioClip clip = on ? powerUpClip : powerDownClip;
            PlaySfx(audioSource, clip, 1f);
        }
        float target = on ? 1f : 0f;
        if (level == target && shownLevel == level) return;
        float rate = Time.deltaTime / Mathf.Max(on ? powerUpTime : powerDownTime, 0.01f);
        level = Mathf.MoveTowards(level, target, rate);
        Apply();
    }

    private void Apply()
    {
        shownLevel = level;
        for (int i = 0; i < baseScales.Length; i++)
        {
            Transform t = parts[i];
            if (t == null) continue;
            float span = Mathf.Max(partEnds[i] - partStarts[i], 0.001f);
            float k = Mathf.Clamp01((level - partStarts[i]) / span);
            t.localScale = Shape(baseScales[i], partStyles[i], k);
        }
        if (padsRoot != null)
        {
            bool pads = level > padsFrom;
            if (padsRoot.activeSelf != pads) padsRoot.SetActive(pads);
        }
        if (lensMat != null)
        {
            float k = Mathf.Clamp01(level / Mathf.Max(lensEnd, 0.001f));
            // a couple of flickers while it warms up
            if (k > 0f && k < 1f && Mathf.Repeat(k * 5f, 1f) < 0.25f) k *= 0.3f;
            lensMat.SetColor("_EmissionColor", lensEmission * k);
        }
    }

    private Vector3 Shape(Vector3 b, int style, float k)
    {
        float off = MIN_SCALE;
        if (k <= 0f) return b * off;
        if (style == STYLE_BEAM)
        {
            float e = EaseOut(k);
            return new Vector3(b.x * Mathf.Lerp(0.3f, 1f, e), b.y * Mathf.Max(e, off), b.z * Mathf.Lerp(0.3f, 1f, e));
        }
        if (style == STYLE_PANEL)
        {
            float wide = EaseOut(Mathf.Clamp01(k * 2f));
            float tall = EaseOut(Mathf.Clamp01(k * 2f - 1f));
            return new Vector3(b.x * Mathf.Max(wide, off), b.y * Mathf.Lerp(0.02f, 1f, tall), b.z);
        }
        if (style == STYLE_POP) return b * Mathf.Max(EaseOutBack(k), off);
        return b * Mathf.Max(EaseOut(k), off);
    }

    private float EaseOut(float k)
    {
        float r = 1f - k;
        return 1f - r * r * r;
    }

    private float EaseOutBack(float k)
    {
        float r = k - 1f;
        return 1f + BACK_C3 * r * r * r + BACK_C1 * r * r;
    }
}
