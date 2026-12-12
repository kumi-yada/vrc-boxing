using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// Marquee above the Holo-Coach: one icon card per punch of the called combo (hand + punch, glyph tinted red = left / blue = right), with the run stats underneath.
// Announce() flips every card in with a stagger so a re-announce after a break
// reads as a fresh call; SetStep() recolors cards as steps land.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ComboMarquee : UdonSharpBehaviour
{
    public const int CARD_PENDING = 0;
    public const int CARD_ACTIVE = 1;
    public const int CARD_DONE = 2;
    public const int CARD_BROKEN = 3;

    public TMP_Text title;
    public TMP_Text stats;
    public Transform[] cards;
    public Image[] cardFaces;
    public Image[] cardFrames;
    public TMP_Text[] cardIcons;
    public TMP_Text[] cardLabels;

    [Header("Layout (cards are centered and shrunk to fit when a combo has more than 3 steps)")]
    public float cardSpacing = 90f;
    public float boardUsableWidth = 276f;

    [Header("Flip")]
    public float flipDuration = 0.25f;
    public float flipStagger = 0.15f;

    [Header("Card colors")]
    public Color pendingColor = new Color(0.3f, 0.9f, 1f, 1f);
    public Color activeColor = new Color(1f, 0.85f, 0.3f, 1f);
    public Color doneColor = new Color(0.2f, 1f, 0.35f, 1f);
    public Color brokenColor = new Color(1f, 0.15f, 0.15f, 1f);

    [Header("Hand colors (set by ComboStationManager)")]
    public Color leftHandColor = new Color(1f, 0.2f, 0.2f, 1f);
    public Color rightHandColor = new Color(0.2f, 0.45f, 1f, 1f);

    private Quaternion[] cardBaseRot;
    private float flipStart = -999f;
    private int shownCount;
    private Vector3[] cardBaseScale;
    private float[] cardBaseY;

    void Start()
    {
        int n = cards != null ? cards.Length : 0;
        cardBaseRot = new Quaternion[n];
        cardBaseScale = new Vector3[n];
        cardBaseY = new float[n];
        for (int i = 0; i < n; i++)
        {
            if (cards[i] != null)
            {
                cardBaseRot[i] = cards[i].localRotation;
                cardBaseScale[i] = cards[i].localScale;
                cardBaseY[i] = cards[i].localPosition.y;
            }
            if (i >= shownCount && cards[i] != null) cards[i].gameObject.SetActive(false);
        }
    }

    void Update()
    {
        if (cards == null || cardBaseRot == null) return;
        float elapsed = Time.time - flipStart;
        if (elapsed > flipDuration + flipStagger * cards.Length + 0.1f) return;
        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i] == null) continue;
            float k = Mathf.Clamp01((elapsed - flipStagger * i) / Mathf.Max(flipDuration, 0.001f));
            cards[i].localRotation = cardBaseRot[i] * Quaternion.Euler(0f, (1f - k) * 180f, 0f);
        }
    }

    public void Clear(string text)
    {
        shownCount = 0;
        if (title != null) title.text = text;
        if (cards == null) return;
        for (int i = 0; i < cards.Length; i++)
            if (cards[i] != null) cards[i].gameObject.SetActive(false);
    }

    public void SetHandColors(Color left, Color right)
    {
        leftHandColor = new Color(left.r, left.g, left.b, 1f);
        rightHandColor = new Color(right.r, right.g, right.b, 1f);
    }

    public void SetTitle(string text)
    {
        if (title != null) title.text = text;
    }

    public void SetStats(string text)
    {
        if (stats != null) stats.text = text;
    }

    // labels: each card's punch name, in the player's language (PunchClassifier's English names without them)
    public void Announce(string text, int[] types, int[] hands, string[] labels, int count)
    {
        if (title != null) title.text = text;
        if (cards == null) return;
        shownCount = Mathf.Min(count, cards.Length);
        LayoutCards(shownCount);
        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i] == null) continue;
            bool show = i < shownCount;
            cards[i].gameObject.SetActive(show);
            if (!show) continue;
            bool hasHand = hands != null && i < hands.Length;
            Color handColor = hasHand && hands[i] == ComboStationManager.HAND_LEFT ? leftHandColor : rightHandColor;
            if (cardIcons != null && i < cardIcons.Length && cardIcons[i] != null)
            {
                cardIcons[i].text = HandTag(hands, i) + IconFor(types[i]);
                if (hasHand) cardIcons[i].color = handColor;
            }
            if (cardLabels != null && i < cardLabels.Length && cardLabels[i] != null)
            {
                cardLabels[i].text = labels != null && i < labels.Length ? labels[i] : PunchClassifier.TypeName((PunchType)types[i]);
                if (hasHand) cardLabels[i].color = handColor;
            }
            SetCard(i, CARD_PENDING);
        }
        flipStart = Time.time;
    }

    // Centers the shown cards in a row; past what fits at full spacing they are packed closer and scaled down together.
    private void LayoutCards(int count)
    {
        if (cardBaseScale == null || count <= 0) return;
        float spacing = Mathf.Min(cardSpacing, boardUsableWidth / count);
        float k = spacing / Mathf.Max(cardSpacing, 0.001f);
        for (int i = 0; i < count; i++)
        {
            if (cards[i] == null) continue;
            Vector3 p = cards[i].localPosition;
            cards[i].localPosition = new Vector3((i - (count - 1) * 0.5f) * spacing, p.y, p.z);
            cards[i].localScale = cardBaseScale[i] * k;
        }
    }

    public void SetStep(int activeStep)
    {
        for (int i = 0; i < shownCount; i++)
            SetCard(i, i < activeStep ? CARD_DONE : (i == activeStep ? CARD_ACTIVE : CARD_PENDING));
    }

    public void MarkBroken(int step)
    {
        if (step >= 0 && step < shownCount) SetCard(step, CARD_BROKEN);
    }

    public void MarkAllDone()
    {
        for (int i = 0; i < shownCount; i++) SetCard(i, CARD_DONE);
    }

    private void SetCard(int i, int cardState)
    {
        Color c = pendingColor;
        if (cardState == CARD_ACTIVE) c = activeColor;
        else if (cardState == CARD_DONE) c = doneColor;
        else if (cardState == CARD_BROKEN) c = brokenColor;
        bool pending = cardState == CARD_PENDING;
        if (cardFaces != null && i < cardFaces.Length && cardFaces[i] != null)
            cardFaces[i].color = new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, pending ? 0.35f : 0.6f);
        if (cardFrames != null && i < cardFrames.Length && cardFrames[i] != null)
            cardFrames[i].color = new Color(c.r, c.g, c.b, pending ? 0.4f : 0.9f);
    }

    // small L/R in front of the punch glyph so the hand reads at a glance
    private string HandTag(int[] hands, int i)
    {
        if (hands == null || i >= hands.Length) return "";
        return hands[i] == ComboStationManager.HAND_LEFT ? "<size=60%>L</size>" : "<size=60%>R</size>";
    }

    // Placeholder glyphs until the icon art lands; LiberationSans has no arrows.
    private string IconFor(int type)
    {
        if (type == (int)PunchType.Jab) return "J";
        if (type == (int)PunchType.Hook) return "H";
        if (type == (int)PunchType.Uppercut) return "U";
        return "?";
    }
}
