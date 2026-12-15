using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// Shows supporter state from a Supporters component: the name list, the localized
/// blurb and objects that only make sense when supporters exist.
/// Supporters must list this behaviour in its listeners so it gets _OnSupportersChanged.
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class SupporterPanelUI : UdonSharpBehaviour
{
    [Tooltip("Source of the supporter list and checks")]
    public Supporters supporters;

    [Tooltip("If set, all visible supporter display names are written here, one per line")]
    public TextMeshProUGUI listText;

    [Tooltip("Objects deactivated when the supporter list is empty, activated otherwise")]
    public GameObject[] supporterObjects;

    [Tooltip("If set, this text shows a thank-you when the local player is a supporter, supporters.instance when another supporter is in this instance, and supporters.become otherwise")]
    public LocalizedText supporterText;

    [Tooltip("Localization key for the text shown when the local player is a supporter")]
    public string supporterTextMessage = "supporters.thanks";

    private const string SupporterInInstanceTextKey = "supporters.instance";
    private const string SupportersTextKey = "supporters.become";

    public void _OnSupportersChanged()
    {
        _Refresh();
    }

    private void Start()
    {
        // Before the list loads there is nothing to show; _OnSupportersChanged refreshes after loading.
        if (supporters != null && supporters.IsLoaded()) _Refresh();
    }

    public void _Refresh()
    {
        if (supporters == null) return;
        _UpdateListText();
        _UpdateSupporterObjects();
        _UpdateSupporterText();
    }

    private void _UpdateListText()
    {
        if (listText == null) return;
        // Can be null when this runs before Supporters has initialised (Start order), so guard it.
        string[] names = supporters.GetVisibleSupporterNames();
        if (names == null) return;
        listText.text = string.Join("\n", names);
    }

    private void _UpdateSupporterObjects()
    {
        if (supporterObjects == null) return;
        bool hasSupporters = supporters.GetSupporterCount() > 0;
        for (int i = 0; i < supporterObjects.Length; i++)
        {
            if (supporterObjects[i] == null) continue;
            supporterObjects[i].SetActive(hasSupporters);
        }
    }

    private void _UpdateSupporterText()
    {
        if (supporterText == null) return;
        string key;
        if (supporters.IsLocalSupporter()) key = supporterTextMessage;
        else if (supporters.IsSupporterInInstance()) key = SupporterInInstanceTextKey;
        else key = SupportersTextKey;
        supporterText.SetPrefixKeyAndSuffix("", key, "");
    }
}
