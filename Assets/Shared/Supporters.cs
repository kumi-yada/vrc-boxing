using UdonSharp;
using UnityEngine;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>
/// Loads the supporter list from a GitHub gist once at init.
/// Expected gist content, one display name per line:
/// ChouKuma
/// Mikan
/// __HiddenName__
/// Display of the list lives in SupporterPanelUI, which listens for _OnSupportersChanged.
/// Names wrapped in double underscores count as supporters but are hidden
/// from the displayed list. Udon cannot access account IDs at runtime, so supporter checks match by
/// display name.
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class Supporters : UdonSharpBehaviour
{
    [Header("Gist Source")]
    [Tooltip("Raw gist URL. Open the gist, press Raw, copy the URL, e.g. https://gist.githubusercontent.com/<user>/<gistId>/raw. Must be a VRCUrl because Udon blocks building URLs from runtime strings.")]
    public VRCUrl gistUrl;

    [Header("Listeners")]
    [Tooltip("Behaviours (e.g. SupporterPanelUI) that get the custom event _OnSupportersChanged when the list finishes loading and whenever instance supporter presence changes. Perks should re-evaluate there. Until then every check reports false.")]
    public UdonSharpBehaviour[] listeners;

    private const int MaxRetries = 3;
    private const float RetryDelaySeconds = 6f; // string downloads are limited to one per 5s

    private const string HiddenMarker = "__";

    private string[] _names = new string[0];
    private bool[] _hidden = new bool[0];
    private int _count;
    private int _retryCount;
    private bool _loaded;
    private bool _supporterInInstance;

    public bool IsLoaded()
    {
        return _loaded;
    }

    public int GetSupporterCount()
    {
        return _count;
    }

    // Perk rule: perks for the supporter alone (cosmetic/convenience) check
    // IsLocalSupporter(); anything that speeds up progression checks
    // IsSupporterInInstance() so the whole instance benefits.
    // All checks are false until the list has loaded (or if it never loads).
    public bool IsLocalSupporter()
    {
        return IsSupporter(Networking.LocalPlayer);
    }

    public bool IsSupporter(VRCPlayerApi player)
    {
        if (!_loaded) return false;
        if (!Utilities.IsValid(player)) return false;
        return _FindNameIndex(player.displayName) >= 0;
    }

    // True when any player currently in this instance is on the supporter list.
    // Supporter benefits apply instance-wide, so consumers should check this
    // instead of IsSupporter(Networking.LocalPlayer).
    public bool IsSupporterInInstance()
    {
        return _loaded && _supporterInInstance;
    }

    public bool IsSupporterDisplayName(string displayName)
    {
        if (!_loaded) return false;
        return _FindNameIndex(displayName) >= 0;
    }

    public string GetSupporterName(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return null;
        int index = _FindNameIndex(player.displayName);
        if (index < 0) return null;
        return _names[index];
    }

    public string[] GetSupporterNames()
    {
        string[] names = new string[_count];
        for (int i = 0; i < _count; i++)
        {
            names[i] = _names[i];
        }
        return names;
    }

    // Names that are not wrapped in the hidden marker, in list order.
    public string[] GetVisibleSupporterNames()
    {
        int visible = 0;
        for (int i = 0; i < _count; i++)
        {
            if (!_hidden[i]) visible++;
        }
        string[] names = new string[visible];
        int n = 0;
        for (int i = 0; i < _count; i++)
        {
            if (_hidden[i]) continue;
            names[n++] = _names[i];
        }
        return names;
    }

    public void _Reload()
    {
        if (gistUrl == null)
        {
            Debug.LogWarning("[Supporters] gistUrl not set");
            return;
        }
        VRCStringDownloader.LoadUrl(gistUrl, (IUdonEventReceiver)this);
    }

    private void Start()
    {
        _Reload();
    }

    public void _RetryLoad()
    {
        VRCStringDownloader.LoadUrl(gistUrl, (IUdonEventReceiver)this);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        _retryCount = 0;
        _ParseSupporters(result.Result);
        _loaded = true;
        _supporterInInstance = _ScanPlayersForSupporter();
        _NotifyListeners();
        Debug.Log($"[Supporters] Loaded {_count} supporters");
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        if (!_loaded) return; // the load-scan below already covers players present then
        bool before = _supporterInInstance;
        if (IsSupporter(player)) _supporterInInstance = true;
        if (before != _supporterInInstance) _NotifyListeners();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (!_loaded) return;
        bool before = _supporterInInstance;
        _supporterInInstance = _ScanPlayersForSupporter(player);
        if (before != _supporterInInstance) _NotifyListeners();
    }

    // Checks every player in the instance against the loaded list. The leaving
    // player is skipped because the player list may still contain them.
    private bool _ScanPlayersForSupporter(VRCPlayerApi exclude = null)
    {
        int count = VRCPlayerApi.GetPlayerCount();
        if (count <= 0) return false;
        VRCPlayerApi[] players = new VRCPlayerApi[count];
        VRCPlayerApi.GetPlayers(players);
        for (int i = 0; i < players.Length; i++)
        {
            if (!Utilities.IsValid(players[i])) continue;
            if (exclude != null && players[i].playerId == exclude.playerId) continue;
            if (_FindNameIndex(players[i].displayName) >= 0) return true;
        }
        return false;
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (_retryCount < MaxRetries)
        {
            _retryCount++;
            Debug.LogWarning($"[Supporters] Load error {result.ErrorCode} ({result.Error}), retry {_retryCount}/{MaxRetries}");
            SendCustomEventDelayedSeconds(nameof(_RetryLoad), RetryDelaySeconds);
        }
        else
        {
            Debug.LogError($"[Supporters] Load failed after {MaxRetries} retries: {result.ErrorCode} {result.Error}");
        }
    }

    private void _NotifyListeners()
    {
        if (listeners == null) return;
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i] == null) continue;
            listeners[i].SendCustomEvent("_OnSupportersChanged");
        }
    }

    private void _ParseSupporters(string content)
    {
        if (content == null) content = "";
        string[] lines = content.Replace("\r\n", "\n").Replace("\t", " ").Split('\n');
        _names = new string[lines.Length];
        _hidden = new bool[lines.Length];
        _count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string name = lines[i].Trim();
            bool hidden = false;
            if (name.Length > HiddenMarker.Length * 2 && name.StartsWith(HiddenMarker) && name.EndsWith(HiddenMarker))
            {
                name = name.Substring(HiddenMarker.Length, name.Length - HiddenMarker.Length * 2).Trim();
                hidden = true;
            }
            if (name == "") continue;
            _names[_count] = name;
            _hidden[_count] = hidden;
            _count++;
        }
    }

    private int _FindNameIndex(string displayName)
    {
        if (displayName == null) return -1;
        for (int i = 0; i < _count; i++)
        {
            if (_names[i] == displayName) return i;
        }
        return -1;
    }
}
