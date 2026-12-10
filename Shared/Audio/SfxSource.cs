using UdonSharp;
using UnityEngine;
using VRC.Udon;

// Sits on an AudioSource object and plays its sounds scaled by the player's SFX volume (GameSettings). Scripts that
// make sound hold one of these instead of the AudioSource. The source keeps its own volume as the base level.
[RequireComponent(typeof(AudioSource))]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SfxSource : UdonSharpBehaviour
{
    [Tooltip("Left empty, the AudioSource on this object.")]
    public AudioSource source;

    private GameSettings _settings;
    private float _baseVolume = -1f;

    private bool Ready()
    {
        if (source == null) source = GetComponent<AudioSource>();
        if (source == null) return false;
        if (_baseVolume < 0f) _baseVolume = source.volume;
        if (_settings == null)
        {
            GameObject settingsObject = GameObject.Find(GameSettings.ObjectName);
            if (settingsObject != null) _settings = (GameSettings)settingsObject.GetComponent(typeof(UdonBehaviour));
        }
        return true;
    }

    private float Scale()
    {
        return _settings != null ? _settings.GetSfxVolume() : 1f;
    }

    // Plays the source's own clip.
    public void Play()
    {
        if (!Ready() || source.clip == null) return;
        source.PlayOneShot(source.clip, Scale());
    }

    public void PlayClip(AudioClip clip)
    {
        PlayClipScaled(clip, 1f);
    }

    public void PlayClipScaled(AudioClip clip, float volume)
    {
        if (clip == null || !Ready()) return;
        source.PlayOneShot(clip, volume * Scale());
    }

    // Looping sound; the level is read when it starts.
    public void PlayLoop(AudioClip clip)
    {
        if (clip == null || !Ready()) return;
        source.Stop();
        source.clip = clip;
        source.loop = true;
        source.volume = _baseVolume * Scale();
        source.Play();
    }

    public void StopLoop()
    {
        if (!Ready()) return;
        source.Stop();
        source.loop = false;
        source.clip = null;
        source.volume = _baseVolume;
    }

    public bool IsLooping(AudioClip clip)
    {
        return Ready() && source.clip == clip && source.isPlaying;
    }
}
