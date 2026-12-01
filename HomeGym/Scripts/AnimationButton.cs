
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using UnityEngine.UI;
using TMPro;

public class AnimationButton : UdonSharpBehaviour
{

    [Header("Interaction Feedback")]
    [SerializeField] private Image backgroundGraphic;
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private Color idleColor = new Color(0.12f, 0.22f, 0.28f, 0.75f);
    [SerializeField] private Color hoverColor = new Color(0.2f, 0.55f, 0.66f, 0.95f);
    [SerializeField] private Color textDefaultColor = new Color(1.0f, 1.0f, 1.0f, 1.0f);
    [SerializeField] private Color textHoverColor = new Color(1.0f, 1.0f, 1.0f, 1.0f);
    [SerializeField] private float scaleLerpSpeed = 20f;
    [SerializeField] private float hoverScale = 1.05f;
    [SerializeField] private float pressedScale = 0.98f;
    [SerializeField] private AudioSource hoverSfx;
    [SerializeField] private AudioSource clickSfx;
    
    private Vector3 targetScale = Vector3.one;
    private bool isHovering;

    private RectTransform rectTransform;

    void Start()
    {
        rectTransform = GetComponent<RectTransform>();
        if (backgroundGraphic == null)
        {
            backgroundGraphic = GetComponent<Image>();
        }

        targetScale = Vector3.one;
        ApplyVisualState();
    }

    void Update()
    {
        if (rectTransform == null)
        {
            return;
        }

        rectTransform.localScale = Vector3.Lerp(
            rectTransform.localScale,
            targetScale,
            Time.deltaTime * scaleLerpSpeed);
    }

    public void OnPointerEnter()
    {
        isHovering = true;
        targetScale = Vector3.one * hoverScale;
        ApplyVisualState();
        if (hoverSfx != null)
        {
            hoverSfx.Play();
        }
    }
    
    public void OnPointerExit()
    {
        isHovering = false;
        targetScale = Vector3.one;
        ApplyVisualState();
    }

    public void OnClicked()
    {
        targetScale = Vector3.one * pressedScale;
        ApplyVisualState();
        if (clickSfx != null)
        {
            clickSfx.Play();
        }
    }

    private void ApplyVisualState()
    {
        if (backgroundGraphic != null)
        {
            if (isHovering)
            {
                backgroundGraphic.color = hoverColor;
            }
            else
            {
                backgroundGraphic.color = idleColor;
            }
        }
        if (label != null)
        {
            if (isHovering)
            {
                label.color = textHoverColor;
            }
            else
            {
                label.color = textDefaultColor;
            }
        }
    }
}
