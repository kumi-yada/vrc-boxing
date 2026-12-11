using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// A labelled button that is itself an input field holding a link: clicking it opens VRChat's text input with the
// link, from which players can copy it (worlds can't open web pages). Set `text` and `link` on an instance; Start
// shows `text` on the label and puts `link` in the field. The field's own text is invisible, so the button only shows
// the label. Whatever a player types is thrown away: the field's onEndEdit calls RestoreLink.
[AddComponentMenu("Shared/Link Button")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LinkButton : UdonSharpBehaviour
{
    [Tooltip("Shown on the button.")]
    public string text;
    [Tooltip("Put in VRChat's text input when the button is clicked.")]
    public string link;

    public TextMeshProUGUI label;
    public InputField field;

    void Start()
    {
        if (label != null) label.text = text;
        RestoreLink();
    }

    public void RestoreLink()
    {
        if (field != null && field.text != link) field.text = link;
    }
}
