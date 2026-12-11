using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// A labelled button that opens a field holding a link, so players can select the link and copy it out (worlds can't
// open web pages). Set `text` and `link` on an instance; Start shows them on the label and in the field.
// Clicked with the VRChat UI pointer: the Button on the prefab's Button child calls Toggle. The field is read-only,
// so it can be selected and copied (Ctrl+A, Ctrl+C) but not edited.
[AddComponentMenu("Shared/Link Button")]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LinkButton : UdonSharpBehaviour
{
    [Tooltip("Shown on the button.")]
    public string text;
    [Tooltip("Shown in the field the button opens.")]
    public string link;

    public TextMeshProUGUI label;
    [Tooltip("Shows '+' while the field is closed and '-' while it is open.")]
    public TextMeshProUGUI indicator;
    public InputField field;
    [Tooltip("Shown and hidden by Toggle; the field (or its parent) that sits under the button.")]
    public GameObject fieldRoot;

    void Start()
    {
        if (label != null) label.text = text;
        if (field != null) field.text = link;
        SetOpen(fieldRoot != null && fieldRoot.activeSelf);
    }

    public void Toggle()
    {
        SetOpen(fieldRoot == null || !fieldRoot.activeSelf);
    }

    public void Close()
    {
        SetOpen(false);
    }

    private void SetOpen(bool open)
    {
        if (fieldRoot != null) fieldRoot.SetActive(open);
        if (indicator != null) indicator.text = open ? "-" : "+";
    }
}
