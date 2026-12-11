
using UdonSharp;
using UnityEngine;
using TMPro;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class LocalizedText : UdonSharpBehaviour
{
    [SerializeField] private LocalizationManager localization;
    [SerializeField] private TextMeshProUGUI textElement;
    [Tooltip("Log every repaint to the console. Off by default: dynamic labels (e.g. cooldown timers) repaint every frame.")]
    [SerializeField] private bool verboseLogging = false;
    [Tooltip("For labels inside a VRCPlayerObject, which every player in the instance gets a copy of: only the local player's own copy registers for language changes, so the other copies don't fill the manager's listener list.")]
    [SerializeField] private bool localPlayerObjectOnly = false;

    private string _prefix = "";
    private string _key;
    private string _suffix = "";
    private string _suffixKey = "";
    // Replaces "{0}" in the translation, for texts that embed a dynamic value
    // (e.g. the hi-lo loss label shows the forfeited amount).
    private string _formatArg = "";
    private bool _started;
    private bool _registered;
    // Set by SetLiteral: _key is shown as it is rather than looked up, until a key is set again.
    private bool _literal;

    public TextMeshProUGUI TextElement => textElement;

    private void Start()
    {
        if (localization == null)
            localization = GameObject.Find("Localization").GetComponent<LocalizationManager>();
        if (textElement == null)
            textElement = GetComponent<TextMeshProUGUI>();
        if (localization == null) return;
        // Only fall back to the authored scene text when no key was already set
        // programmatically. Solitaire (and other scripts) call SetPrefixKeyAndSuffix
        // from their own Start, which may run before this Start: capturing the raw
        // text here would clobber that key with the prefab's placeholder (e.g. the
        // win banner's "You win!"), leaving the label untranslated.
        if (textElement != null && string.IsNullOrEmpty(_key) && !_literal)
            _key = textElement.text;
        _started = true;
        TryRegister();
    }

    // A player-object label that wasn't found under the local player's objects at Start (they may not all have been
    // spawned yet) tries again whenever it is shown.
    private void OnEnable()
    {
        if (_started) TryRegister();
    }

    private void TryRegister()
    {
        if (_registered || localization == null) return;
        if (localPlayerObjectOnly && !IsInLocalPlayerObjects()) return;
        _registered = true;
        localization.Register(this);
        _OnLanguageChanged();
    }

    private bool IsInLocalPlayerObjects()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return false;
        GameObject[] objects = Networking.GetPlayerObjects(local);
        if (objects == null) return false;
        for (Transform t = transform; t != null; t = t.parent)
        {
            for (int i = 0; i < objects.Length; i++)
            {
                if (Utilities.IsValid(objects[i]) && objects[i] == t.gameObject) return true;
            }
        }
        return false;
    }

    // Shows `text` as it is, without looking it up, also after language changes, until a key is set again: for labels
    // whose text the caller builds itself (names it already translated, numbers). Written even before Start.
    public void SetLiteral(string text)
    {
        if (text == null) text = "";
        _literal = true;
        _key = text;
        _prefix = "";
        _suffix = "";
        _suffixKey = "";
        _formatArg = "";
        if (textElement == null) textElement = GetComponent<TextMeshProUGUI>();
        if (textElement != null && textElement.text != text) textElement.text = text;
    }

    public void SetKey(string key)
    {
        _literal = false;
        _key = key;
        _suffix = "";
        _suffixKey = "";
        _formatArg = "";
        _OnLanguageChanged();
    }

    public void SetSuffix(string suffix)
    {
        _suffix = suffix;
        _suffixKey = "";
        _formatArg = "";
        _OnLanguageChanged();
    }

    public void SetKeyAndSuffix(string key, string suffix)
    {
        _literal = false;
        _key = key;
        _suffix = suffix;
        _suffixKey = "";
        _formatArg = "";
        _OnLanguageChanged();
    }

    public void SetPrefixKeyAndSuffix(string prefix, string key, string suffix)
    {
        _literal = false;
        _prefix = prefix;
        _key = key;
        _suffix = suffix;
        _suffixKey = "";
        _formatArg = "";
        _OnLanguageChanged();
    }

    public void SetPrefixKeyAndSuffixKey(string prefix, string key, string suffixKey)
    {
        _literal = false;
        _prefix = prefix;
        _key = key;
        _suffix = "";
        _suffixKey = suffixKey;
        _formatArg = "";
        _OnLanguageChanged();
    }

    public void SetKeyAndFormatArg(string key, string formatArg)
    {
        _literal = false;
        _key = key;
        _formatArg = formatArg == null ? "" : formatArg;
        _suffix = "";
        _suffixKey = "";
        _OnLanguageChanged();
    }

    public void _OnLanguageChanged()
    {
        if (localization == null || textElement == null) return;
        string suffix = string.IsNullOrEmpty(_suffixKey) ? _suffix : localization.GetText(_suffixKey);
        string text = _literal ? _key : localization.GetText(_key);
        if (!string.IsNullOrEmpty(_formatArg)) text = text.Replace("{0}", _formatArg);
        textElement.text = _prefix + text + suffix;
        if (verboseLogging)
            Debug.Log($"[LocalizedText] _OnLanguageChanged '{gameObject.name}' key='{_key}' -> '{textElement.text}'");
    }

#if !COMPILER_UDONSHARP && UNITY_EDITOR

    public void Reset()
    {
        LocalizationManagerAutoSet();
    }

    public void OnValidate()
    {
        LocalizationManagerAutoSet();
    }

    public void LocalizationManagerAutoSet()
    {
        if (textElement == null)
            textElement = GetComponent<TextMeshProUGUI>();
        var foundObject = GameObject.Find("Localization");
        if (foundObject == null || foundObject.Equals(null))
        {
            Debug.LogWarning("LocalizedText: LocalizationManagerがシーンに配置されていません");
        }
        else
        {
            localization = foundObject.GetComponent<LocalizationManager>();
            Debug.Log("LocalizedText: LocalizationManagerを自動設定しました");
        }
    }
#endif
}
