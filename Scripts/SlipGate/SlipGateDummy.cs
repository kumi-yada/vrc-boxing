using UdonSharp;
using VRC.Udon;
using UnityEngine;

// The sparring dummy: plays the punch clips from dummy_target.fbx so each clip's
// contact frame lands exactly on the attack's hit moment, and lights the punching
// hand's glove in the telegraph color with the cue beep at the telegraph moment.
// The manager schedules attacks into slots with absolute times and owns hit
// resolution; slot 0 is a single attack or a chain's opener, slot 1 the follow-up.
// Clip index = attackType * 2 + (rear hand ? 1 : 0); orthodox stance, so the lead
// hand is the left one.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SlipGateDummy : UdonSharpBehaviour
{
    public const int SLOTS = 2;

    private const int PHASE_FREE = 0;
    private const int PHASE_SCHEDULED = 1;
    private const int PHASE_TELEGRAPHED = 2;
    private const int PHASE_SWINGING = 3;
    private const int PHASE_RECOVERING = 4;

    [Header("Rig")]
    public Animator animator;
    public Renderer leadGlove;
    public Renderer rearGlove;
    public string idleState = "Idle";
    public string speedParameter = "PunchSpeed";
    public float crossFade = 0.08f;

    [Header("Clips (index = attackType * 2 + rear), filled by SlipGateBuilder from the imported takes")]
    public string[] clipStates = new string[6];
    public float[] contactTimes = new float[6];
    public float[] clipLengths = new float[6];
    [Tooltip("How long after the hit the dummy counts as busy; the rest of the clip still plays unless the next attack cuts it.")]
    public float recoverTime = 0.45f;

    [Header("Telegraph (index = SlipGateManager.ATTACK_*)")]
    public Color[] telegraphColors = new Color[3];
    public Color idleGloveColor = new Color(0.25f, 0.25f, 0.25f, 1f);
    public float gloveGlow = 1.5f;
    public AudioSource cueSource;
    public AudioClip[] cueClips = new AudioClip[3];
    public float cueVolume = 0.9f;

    private int[] phase = new int[SLOTS];
    private int[] slotType = new int[SLOTS];
    private bool[] slotRear = new bool[SLOTS];
    private bool[] slotResolved = new bool[SLOTS];
    private float[] telegraphAt = new float[SLOTS];
    private float[] swingAt = new float[SLOTS];
    private float[] hitAt = new float[SLOTS];
    private float[] freeAt = new float[SLOTS];
    private float[] swingSpeed = new float[SLOTS];
    private Material leadMat;
    private Material rearMat;

    void Start()
    {
        if (leadGlove != null) leadMat = leadGlove.material;
        if (rearGlove != null) rearMat = rearGlove.material;
        if (animator != null) animator.SetFloat(speedParameter, 1f);
        SetGlove(false, idleGloveColor);
        SetGlove(true, idleGloveColor);
    }

    public bool IsBusy()
    {
        for (int i = 0; i < SLOTS; i++)
            if (phase[i] != PHASE_FREE) return true;
        return false;
    }

    public bool IsTelegraphing(int slot, float now)
    {
        return phase[slot] != PHASE_FREE && !slotResolved[slot] && now >= telegraphAt[slot];
    }

    public bool NeedsResolve(int slot, float now)
    {
        return phase[slot] != PHASE_FREE && !slotResolved[slot] && now >= hitAt[slot];
    }

    public void MarkResolved(int slot) { slotResolved[slot] = true; }

    public int AttackType(int slot) { return slotType[slot]; }

    public float HitAt(int slot) { return hitAt[slot]; }

    public void Schedule(int slot, int type, bool rear, float tTelegraph, float tHit)
    {
        if (tHit - tTelegraph < SlipGateManager.WINDOW_FLOOR) tHit = tTelegraph + SlipGateManager.WINDOW_FLOOR;
        int clip = ClipIndex(type, rear);
        float contact = contactTimes != null && clip < contactTimes.Length ? Mathf.Max(contactTimes[clip], 0.01f) : 0.3f;
        float length = clipLengths != null && clip < clipLengths.Length ? Mathf.Max(clipLengths[clip], contact) : contact;
        float window = tHit - tTelegraph;
        // natural speed when the window allows it; only a window shorter than the wind-up speeds the swing up
        float speed = Mathf.Max(1f, contact / window);

        slotType[slot] = type;
        slotRear[slot] = rear;
        slotResolved[slot] = false;
        telegraphAt[slot] = tTelegraph;
        swingSpeed[slot] = speed;
        swingAt[slot] = tHit - contact / speed;
        hitAt[slot] = tHit;
        freeAt[slot] = tHit + Mathf.Min(recoverTime, length - contact);
        phase[slot] = PHASE_SCHEDULED;
    }

    public void Stop()
    {
        for (int i = 0; i < SLOTS; i++)
        {
            phase[i] = PHASE_FREE;
            slotResolved[i] = false;
        }
        SetGlove(false, idleGloveColor);
        SetGlove(true, idleGloveColor);
        if (animator != null)
        {
            animator.SetFloat(speedParameter, 1f);
            animator.CrossFadeInFixedTime(idleState, 0.2f);
        }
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
        float now = Time.time;
        for (int i = 0; i < SLOTS; i++)
        {
            int p = phase[i];
            if (p == PHASE_FREE) continue;

            if (p == PHASE_SCHEDULED && now >= telegraphAt[i])
            {
                p = PHASE_TELEGRAPHED;
                int type = slotType[i];
                if (telegraphColors != null && type < telegraphColors.Length) SetGlove(slotRear[i], telegraphColors[type]);
                if (cueSource != null && cueClips != null && type < cueClips.Length && cueClips[type] != null)
                    PlaySfx(cueSource, cueClips[type], cueVolume);
            }
            if (p == PHASE_TELEGRAPHED && now >= swingAt[i])
            {
                p = PHASE_SWINGING;
                int clip = ClipIndex(slotType[i], slotRear[i]);
                if (animator != null && clipStates != null && clip < clipStates.Length)
                {
                    animator.SetFloat(speedParameter, swingSpeed[i]);
                    animator.CrossFadeInFixedTime(clipStates[clip], crossFade);
                }
            }
            if (p == PHASE_SWINGING && now >= hitAt[i])
            {
                p = PHASE_RECOVERING;
                if (animator != null) animator.SetFloat(speedParameter, 1f);
            }
            if (p == PHASE_RECOVERING && now >= freeAt[i])
            {
                p = PHASE_FREE;
                if (!GloveInUse(slotRear[i], i)) SetGlove(slotRear[i], idleGloveColor);
            }
            phase[i] = p;
        }
    }

    private bool GloveInUse(bool rear, int except)
    {
        for (int i = 0; i < SLOTS; i++)
            if (i != except && phase[i] >= PHASE_TELEGRAPHED && slotRear[i] == rear) return true;
        return false;
    }

    private int ClipIndex(int type, bool rear)
    {
        return Mathf.Clamp(type, 0, 2) * 2 + (rear ? 1 : 0);
    }

    private void SetGlove(bool rear, Color c)
    {
        Material m = rear ? rearMat : leadMat;
        if (m == null) return;
        m.color = c;
        m.SetColor("_EmissionColor", new Color(c.r, c.g, c.b, 1f) * gloveGlow);
    }
}
