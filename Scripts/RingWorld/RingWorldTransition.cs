using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Takes the local player from the boxing ring into the BoxingRingWorld arena. While they stand in the ring a start
// prompt shows up (RingWorldStartButton); starting fades the view to black through a sphere of hex tiles kept around
// the head (HomeGym/HoloHexTransition), teleports the player to the centre of the arena while it is black, holds
// the black for a moment and then flips the tiles away in a wave starting from one point in front of the player, so
// the arena looks like it is being built around them. Fully local: only the player who started sees the effect.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RingWorldTransition : UdonSharpBehaviour
{
    private const int STATE_IDLE = 0;
    private const int STATE_FADING = 1;
    private const int STATE_HOLD = 2;
    private const int STATE_BUILDING = 3;

    [Header("Ring (local XZ box centred on this transform)")]
    public Vector2 ringSize = new Vector2(1.62f, 1.62f);
    public float exitMargin = 0.2f;
    [Tooltip("Shown while the local player stands in the ring and no transition is running")]
    public GameObject prompt;
    [Tooltip("Hidden while the prompt is shown, e.g. the ring's notice board")]
    public GameObject hideWhilePrompt;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI bodyText;
    public TextMeshProUGUI startText;

    [Header("Ring frame")]
    [Tooltip("Pylons at the ring corners. Each pylon's Base and Emitter stay; its other children (the hologram post and pad) rise up out of the emitter while the local player is in the ring")]
    public Transform pylons;
    [Tooltip("Ropes between the pylons, three per side; once the pylons are up each grows out of its side's starting pylon (right to left seen from outside the ring)")]
    public Transform ropes;
    public float pylonsRiseTime = 0.35f;
    public float ropesRiseTime = 0.45f;
    [Tooltip("Hiding plays the same animation backwards, this many times faster")]
    public float hideSpeed = 1.6f;

    [Header("Floor grid")]
    [Tooltip("The ring's floor grid. Left empty, the Canvas next to this object under HoloRing.")]
    public Renderer floorGrid;
    [Tooltip("Same look as the training station's play area (StationPlayArea): color while nobody is in the ring")]
    public Color floorIdleColor = new Color(0.1f, 0.6f, 0.7f, 0.12f);
    [Tooltip("Color while the local player stands in the ring")]
    public Color floorInsideColor = new Color(0.1f, 0.95f, 1f, 0.3f);
    [Tooltip("How fast the grid fades between its idle and inside look (fraction per second)")]
    public float floorFadeSpeed = 6f;

    [Header("Destination")]
    [Tooltip("The player is teleported to this transform, facing its forward. Left empty, the scene's BoxingRingWorld.")]
    public Transform destination;
    [Tooltip("Where the build wave starts, in the destination's local space (default: on the floor ahead of the player)")]
    public Vector3 revealOffset = new Vector3(0f, 0f, 2.5f);
    public bool immobilizeDuringTransition = true;

    [Header("Effect")]
    public Renderer shell;
    [Tooltip("Distance of the hex tiles from the eyes (m). It always covers the whole view; bigger reads as a larger space around the player.")]
    public float shellRadius = 10f;
    public float fadeTime = 0.8f;
    [Tooltip("Plain black, after the teleport and before the build starts")]
    public float holdTime = 0.7f;
    public float buildTime = 3.2f;

    [Header("Sound")]
    public SfxSource audioSource;
    public AudioClip startClip;
    public AudioClip buildClip;
    public AudioClip doneClip;

    private int state = STATE_IDLE;
    private float stateStartedAt;
    private bool inside;
    private Material shellMat;
    private Transform shellT;
    private Material floorMat;
    private float floorBlend;
    private Vector3 originWorld;
    // starts true so the first ShowPrompt(false) in Start hides the prompt the builder leaves active
    private bool promptShown = true;
    private bool noticeWasActive;
    // 0 = ring frame hidden, 1 = fully shown; pylons use the first part of the range, ropes the rest
    private float frameT;
    private Transform[] holoParts;
    private Vector3[] holoPos;
    private Vector3[] holoScale;
    private float[] holoPivotY;
    private int holoCount;
    private int ropeCount;
    private Vector3[] ropeStart;
    private Vector3[] ropeDir;
    private float[] ropeLength;

    // Scene object, looked up by name in Start; the prompt is re-read from its tables when the language changes and
    // stays English without it.
    private LocalizationManager localization;
    private int textLanguage = -1;

    void Start()
    {
        GameObject loc = GameObject.Find("Localization");
        if (loc != null) localization = loc.GetComponent<LocalizationManager>();
        if (destination == null)
        {
            GameObject found = GameObject.Find("BoxingRingWorld");
            if (found != null) destination = found.transform;
        }
        if (shell != null)
        {
            shellMat = shell.material;
            shellT = shell.transform;
            shell.gameObject.SetActive(false);
        }
        if (floorGrid == null && transform.parent != null)
        {
            Transform canvas = transform.parent.Find("Canvas");
            if (canvas != null) floorGrid = canvas.GetComponent<Renderer>();
        }
        if (floorGrid != null)
        {
            floorMat = floorGrid.material;
            floorMat.color = floorIdleColor;
        }
        ShowPrompt(false);
        CachePylons();
        CacheRopes();
        SetFrame(0f);
    }

    void Update()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        UpdateFrame();
        UpdateFloorGrid();

        if (state == STATE_IDLE)
        {
            UpdateInside(player);
            ShowPrompt(inside && CanTransition());
            return;
        }

        float k = (Time.time - stateStartedAt) / Mathf.Max(StateDuration(), 0.01f);
        if (state == STATE_FADING)
        {
            SetLook(Smooth(k), 0f);
            if (k >= 1f) ArriveInBlack(player);
        }
        else if (state == STATE_HOLD)
        {
            SetLook(1f, 0f);
            if (k >= 1f)
            {
                Enter(STATE_BUILDING);
                Play(buildClip);
            }
        }
        else if (state == STATE_BUILDING)
        {
            SetLook(1f, k);
            if (k >= 1f) Finish(player);
        }
    }

    public override void PostLateUpdate()
    {
        if (state == STATE_IDLE || shellT == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        // the shader centres the tiles on the camera itself; the object follows the head for the wave origin
        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        shellT.position = head;
        shellT.rotation = Quaternion.identity;
        shellT.localScale = Vector3.one * shellRadius;
        if (shellMat != null)
        {
            Vector3 toOrigin = originWorld - head;
            if (toOrigin.sqrMagnitude < 0.0001f) toOrigin = Vector3.down;
            shellMat.SetVector("_Origin", toOrigin.normalized);
        }
    }

    public bool CanTransition()
    {
        return state == STATE_IDLE && destination != null && shellMat != null;
    }

    // Called by the start button.
    public void _StartTransition()
    {
        if (!CanTransition()) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        ShowPrompt(false);
        if (immobilizeDuringTransition) player.Immobilize(true);
        // not used until the build starts after the teleport; just keeps the shader's origin sensible until then
        originWorld = player.GetPosition() + player.GetRotation() * revealOffset;
        SetLook(0f, 0f);
        shell.gameObject.SetActive(true);
        Enter(STATE_FADING);
        Play(startClip);
    }

    private void ArriveInBlack(VRCPlayerApi player)
    {
        player.TeleportTo(destination.position, destination.rotation);
        originWorld = destination.TransformPoint(revealOffset);
        inside = false;
        Enter(STATE_HOLD);
    }

    private void Finish(VRCPlayerApi player)
    {
        Enter(STATE_IDLE);
        SetLook(0f, 0f);
        shell.gameObject.SetActive(false);
        if (immobilizeDuringTransition) player.Immobilize(false);
        Play(doneClip);
    }

    private void Enter(int next)
    {
        state = next;
        stateStartedAt = Time.time;
    }

    private float StateDuration()
    {
        if (state == STATE_FADING) return fadeTime;
        if (state == STATE_HOLD) return holdTime;
        return buildTime;
    }

    private void SetLook(float fade, float progress)
    {
        if (shellMat == null) return;
        shellMat.SetFloat("_Fade", fade);
        shellMat.SetFloat("_Progress", Mathf.Clamp01(progress));
    }

    // the floor grid glows stronger while the local player is in the ring, like the training station's floor marker
    private void UpdateFloorGrid()
    {
        if (floorMat == null) return;
        float target = inside ? 1f : 0f;
        if (floorBlend == target) return;
        floorBlend = Mathf.MoveTowards(floorBlend, target, Mathf.Max(floorFadeSpeed, 0.01f) * Time.deltaTime);
        floorMat.color = Color.Lerp(floorIdleColor, floorInsideColor, floorBlend);
    }

    private float FrameDuration()
    {
        return Mathf.Max(pylonsRiseTime, 0.01f) + Mathf.Max(ropesRiseTime, 0.01f);
    }

    private void UpdateFrame()
    {
        if (pylons == null && ropes == null) return;
        float target = inside ? FrameDuration() : 0f;
        if (Mathf.Approximately(frameT, target)) return;
        float speed = inside ? 1f : hideSpeed;
        SetFrame(Mathf.MoveTowards(frameT, target, Time.deltaTime * speed));
    }

    // The hologram parts of every pylon: all children except Base and Emitter, which stay visible. They grow out of
    // the emitter's height (their own pylon's), so the pivot is that height in the pylon's local space.
    private void CachePylons()
    {
        if (pylons == null) return;
        int count = 0;
        for (int p = 0; p < pylons.childCount; p++) count += pylons.GetChild(p).childCount;
        holoParts = new Transform[count];
        holoPos = new Vector3[count];
        holoScale = new Vector3[count];
        holoPivotY = new float[count];
        int n = 0;
        for (int p = 0; p < pylons.childCount; p++)
        {
            Transform pylon = pylons.GetChild(p);
            Transform emitter = pylon.Find("Emitter");
            float pivot = emitter != null ? emitter.localPosition.y : 0f;
            for (int c = 0; c < pylon.childCount; c++)
            {
                Transform part = pylon.GetChild(c);
                if (part == emitter || part.name == "Base") continue;
                holoParts[n] = part;
                holoPos[n] = part.localPosition;
                holoScale[n] = part.localScale;
                holoPivotY[n] = pivot;
                n++;
            }
        }
        holoCount = n;
    }

    // Remembers where each rope runs (from its start pylon, in Ropes' local space) before it gets scaled down.
    // Seen from outside the ring each rope grows from the right end to the left end, i.e. the four sides chase
    // each other around the ring: the start is the end at -dir, with dir = (z, 0, -x) of the rope's position.
    private void CacheRopes()
    {
        if (ropes == null) return;
        ropeCount = ropes.childCount;
        ropeStart = new Vector3[ropeCount];
        ropeDir = new Vector3[ropeCount];
        ropeLength = new float[ropeCount];
        for (int i = 0; i < ropeCount; i++)
        {
            Transform rope = ropes.GetChild(i);
            Vector3 c = rope.localPosition;
            Vector3 dir = new Vector3(c.z, 0f, -c.x).normalized;
            // a cylinder mesh is 2 units tall along its local Y
            float length = rope.localScale.y * 2f;
            ropeDir[i] = dir;
            ropeLength[i] = length;
            ropeStart[i] = c - dir * (length * 0.5f);
        }
    }

    private void SetFrame(float t)
    {
        frameT = t;
        float pylonDur = Mathf.Max(pylonsRiseTime, 0.01f);
        float ropeDur = Mathf.Max(ropesRiseTime, 0.01f);
        float pylonK = Mathf.Clamp01(t / pylonDur);
        float ropeK = Mathf.Clamp01((t - pylonDur) / ropeDur);

        float rise = EaseOut(pylonK);
        for (int i = 0; i < holoCount; i++)
        {
            Transform part = holoParts[i];
            bool visible = pylonK > 0f;
            if (part.gameObject.activeSelf != visible) part.gameObject.SetActive(visible);
            if (!visible) continue;
            Vector3 pos = holoPos[i];
            pos.y = holoPivotY[i] + (pos.y - holoPivotY[i]) * rise;
            Vector3 scale = holoScale[i];
            scale.y *= rise;
            part.localPosition = pos;
            part.localScale = scale;
        }

        if (ropes == null) return;
        bool ropesVisible = ropeK > 0f;
        if (ropes.gameObject.activeSelf != ropesVisible) ropes.gameObject.SetActive(ropesVisible);
        if (!ropesVisible) return;
        float grown = EaseOut(ropeK);
        for (int i = 0; i < ropeCount; i++)
        {
            Transform rope = ropes.GetChild(i);
            float length = ropeLength[i] * grown;
            Vector3 scale = rope.localScale;
            scale.y = Mathf.Max(length * 0.5f, 0.0001f);
            rope.localScale = scale;
            rope.localPosition = ropeStart[i] + ropeDir[i] * (length * 0.5f);
        }
    }

    private float EaseOut(float k)
    {
        return 1f - (1f - k) * (1f - k);
    }

    private void UpdateInside(VRCPlayerApi player)
    {
        Vector3 local = transform.InverseTransformPoint(player.GetPosition());
        float margin = inside ? exitMargin : 0f;
        inside = Mathf.Abs(local.x) <= ringSize.x * 0.5f + margin
              && Mathf.Abs(local.z) <= ringSize.y * 0.5f + margin
              && Mathf.Abs(local.y) < 1.5f;
    }

    // the notice only comes back if the prompt was what hid it
    private void ShowPrompt(bool show)
    {
        if (show == promptShown) return;
        promptShown = show;
        if (show) RefreshTexts();
        if (prompt != null) prompt.SetActive(show);
        if (hideWhilePrompt == null) return;
        if (show)
        {
            noticeWasActive = hideWhilePrompt.activeSelf;
            hideWhilePrompt.SetActive(false);
        }
        else if (noticeWasActive) hideWhilePrompt.SetActive(true);
    }

    private void RefreshTexts()
    {
        int language = localization != null ? localization.CurrentLanguage : 0;
        if (language == textLanguage) return;
        textLanguage = language;
        if (titleText != null) titleText.text = TranslateOr("tutorial.ring.title", "BOXING RING");
        if (bodyText != null) bodyText.text = TranslateOr("ring.enter.body", "ENTER THE VIRTUAL ARENA");
        if (startText != null) startText.text = TranslateOr("ring.enter.start", "START");
    }

    // The text of `key` in the current language, or the English fallback without the manager or the key.
    private string TranslateOr(string key, string english)
    {
        if (localization == null) return english;
        string text = localization.GetText(key);
        return text == key ? english : text;
    }

    private float Smooth(float k)
    {
        k = Mathf.Clamp01(k);
        return k * k * (3f - 2f * k);
    }

    private void Play(AudioClip clip)
    {
        if (audioSource != null) audioSource.PlayClip(clip);
    }
}
