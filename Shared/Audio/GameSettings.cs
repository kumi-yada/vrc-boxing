using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The player's own settings, kept on the scene root "VRCBoxingSettings". The hand menu changes them here and everything
// else reads them from here. For now it holds the SFX volume; it saves with the player's other data and is restored
// when the player's data arrives, so the level is right from the start of the session.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class GameSettings : UdonSharpBehaviour
{
    // A generic "Settings" lookup can resolve a VRChat/client UI object instead of our world settings.
    public const string ObjectName = "VRCBoxingSettings";
    public const string ObjectPath = "/VRCBoxingSettings";
    public const int SFX_COUNT = 4;
    public const int SFX_DEFAULT = 3;
    private const string KEY_SFX = "HandMenu.SfxLevel";
    private const string KEY_AUTOFINISH = "Settings.Autofinish";

    // Volume scale per level: Off, Low, Medium, High.
    private readonly float[] _sfxLevels = { 0f, 0.25f, 0.6f, 1f };
    private int _sfxLevel = SFX_DEFAULT;
    private bool _autofinish = false;

    public int GetSfxLevel()
    {
        return _sfxLevel;
    }

    public float GetSfxVolume()
    {
        return _sfxLevels[_sfxLevel];
    }

    public void SetSfxLevel(int level)
    {
        _sfxLevel = Mathf.Clamp(level, 0, SFX_COUNT - 1);
        PlayerData.SetInt(KEY_SFX, _sfxLevel);
    }

    // Finish an exercise automatically once the player has stopped doing reps/holds for a while. Off by default.
    public bool GetAutofinish()
    {
        return _autofinish;
    }

    public void SetAutofinish(bool on)
    {
        _autofinish = on;
        PlayerData.SetBool(KEY_AUTOFINISH, on);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        int level;
        if (PlayerData.TryGetInt(player, KEY_SFX, out level)) _sfxLevel = Mathf.Clamp(level, 0, SFX_COUNT - 1);
        bool autofinish;
        if (PlayerData.TryGetBool(player, KEY_AUTOFINISH, out autofinish)) _autofinish = autofinish;
    }
}
