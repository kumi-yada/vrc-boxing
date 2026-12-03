using UdonSharp;
using UnityEngine;

// Round-3 hazard: a pool of lane-wide box bars that travel down the lane at
// head height and pass through the head zone. Each bar's roll follows a sine
// over the spawn index (the "wave"), so the high side alternates and the
// player weaves under it. A bar is a hit the first frame the tracked head is
// inside its box (plus headRadius), and a dodge once it has passed the zone.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SlipGateWeaveBars : UdonSharpBehaviour
{
    public SlipGateManager manager;
    public Transform[] bars;
    public BoxCollider[] barColliders;
    public AudioSource cueSource;
    public AudioClip spawnClip;
    public float cueVolume = 0.8f;

    [Header("Wave pattern")]
    public float speed = 2.8f;
    public float spawnDistance = 3.2f;
    public float passDistance = 0.5f;
    public float spawnInterval = 1.6f;
    public float heightOffset = 0f;
    public float tiltDegrees = 15f;
    public int wavePeriod = 6;
    public float headRadius = 0.1f;

    private bool running;
    private float nextSpawnAt;
    private int spawnIndex;
    private Vector3 zoneCenter;
    private Vector3 laneForward = Vector3.forward;
    private float[] dist;
    private int[] waveIndex;
    private bool[] live;
    private bool[] resolved;

    void Start()
    {
        EnsureState();
        Clear();
    }

    private void EnsureState()
    {
        int n = bars != null ? bars.Length : 0;
        if (dist != null && dist.Length == n) return;
        dist = new float[n];
        waveIndex = new int[n];
        live = new bool[n];
        resolved = new bool[n];
    }

    public void Begin(Vector3 center, Vector3 forward)
    {
        EnsureState();
        Clear();
        zoneCenter = center;
        forward.y = 0f;
        laneForward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        running = true;
        spawnIndex = 0;
        nextSpawnAt = Time.time + 0.5f;
    }

    public void StopSpawning() { running = false; }

    public void DelaySpawning(float seconds) { nextSpawnAt += seconds; }

    public bool IsRunning() { return running; }

    public bool AnyLive()
    {
        if (live == null) return false;
        for (int i = 0; i < live.Length; i++) if (live[i]) return true;
        return false;
    }

    public void Clear()
    {
        running = false;
        if (bars == null) return;
        EnsureState();
        for (int i = 0; i < bars.Length; i++)
        {
            live[i] = false;
            resolved[i] = false;
            if (bars[i] != null) bars[i].gameObject.SetActive(false);
        }
    }

    void Update()
    {
        if (bars == null || live == null) return;
        float now = Time.time;
        if (running && now >= nextSpawnAt) Spawn(now);

        // the bar's leading face reaches the head before its center does, so the floor is measured to there
        float maxSpeed = Mathf.Max(spawnDistance - 0.5f, 0.1f) / SlipGateManager.WINDOW_FLOOR;
        float step = Mathf.Min(speed, maxSpeed) * Time.deltaTime;
        for (int i = 0; i < bars.Length; i++)
        {
            if (!live[i]) continue;
            dist[i] -= step;
            Place(i);
            if (!resolved[i] && manager != null)
            {
                BoxCollider col = barColliders != null && i < barColliders.Length ? barColliders[i] : null;
                if (col != null && manager.HeadInsideBox(col, headRadius))
                {
                    resolved[i] = true;
                    manager.OnWeaveBarResolved(true);
                }
                else if (dist[i] < -passDistance)
                {
                    resolved[i] = true;
                    manager.OnWeaveBarResolved(false);
                }
            }
            if (dist[i] < -passDistance - 1f)
            {
                live[i] = false;
                bars[i].gameObject.SetActive(false);
            }
        }
    }

    private void Spawn(float now)
    {
        nextSpawnAt = now + Mathf.Max(spawnInterval, 0.3f);
        for (int i = 0; i < bars.Length; i++)
        {
            if (live[i] || bars[i] == null) continue;
            live[i] = true;
            resolved[i] = false;
            dist[i] = spawnDistance;
            waveIndex[i] = spawnIndex++;
            Place(i);
            bars[i].gameObject.SetActive(true);
            if (cueSource != null && spawnClip != null) cueSource.PlayOneShot(spawnClip, cueVolume);
            return;
        }
    }

    private void Place(int i)
    {
        float period = Mathf.Max(wavePeriod, 1);
        float roll = tiltDegrees * Mathf.Sin(2f * Mathf.PI * waveIndex[i] / period);
        bars[i].position = zoneCenter + laneForward * dist[i] + Vector3.up * heightOffset;
        bars[i].rotation = Quaternion.LookRotation(laneForward, Vector3.up) * Quaternion.Euler(0f, 0f, roll);
    }
}
