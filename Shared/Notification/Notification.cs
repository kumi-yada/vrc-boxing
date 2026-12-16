
using UdonSharp;
using UnityEngine;
using TMPro;

public class Notification : UdonSharpBehaviour
{
    [Header("References")]
    [SerializeField] private GameObject display;
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private TextMeshProUGUI messageText;
    [SerializeField] private SfxSource audioSource;
    [SerializeField] private AudioClip notificationClip;

    [Header("Timing")]
    [SerializeField] private float fadeInDuration = 0.25f;
    [SerializeField] private float fadeOutDuration = 0.25f;
    [SerializeField] private float displayDuration = 3f;

    private const int FadeSteps = 10;

    private const int StateIdle = 0;
    private const int StateFadingIn = 1;
    private const int StateVisible = 2;
    private const int StateFadingOut = 3;

    private int _state = StateIdle;
    private float _fadeInStepDelay;
    private float _fadeOutStepDelay;
    private float _fadeInStepAmount;
    private float _fadeOutStepAmount;

    private string _currentMessage = "";

    // Messages that arrive while one is showing wait here and play in order. When the queue is full
    // the newest message is dropped.
    private const int QueueSize = 8;
    private string[] _queuedMessages = new string[QueueSize];
    private AudioClip[] _queuedClips = new AudioClip[QueueSize];
    private int _queueCount;

    private void Start()
    {
        _fadeInStepDelay = fadeInDuration / FadeSteps;
        _fadeOutStepDelay = fadeOutDuration / FadeSteps;
        _fadeInStepAmount = 1f / FadeSteps;
        _fadeOutStepAmount = 1f / FadeSteps;

        if (display != null) display.SetActive(false);
        if (canvasGroup != null) canvasGroup.alpha = 0f;
    }

    public void Notify(string message)
    {
        Notify(message, null);
    }

    // Same as Notify, but plays the given clip instead of the default
    // notificationClip. A null clip falls back to notificationClip.
    public void Notify(string message, AudioClip clip)
    {
        if (display == null || canvasGroup == null || messageText == null) return;
        if (string.IsNullOrEmpty(message)) return;
        if (message == _currentMessage) return;

        if (_state != StateIdle)
        {
            Enqueue(message, clip);
            return;
        }

        Show(message, clip);
    }

    private void Enqueue(string message, AudioClip clip)
    {
        for (int i = 0; i < _queueCount; i++)
        {
            if (_queuedMessages[i] == message) return;
        }
        if (_queueCount >= QueueSize) return;
        _queuedMessages[_queueCount] = message;
        _queuedClips[_queueCount] = clip;
        _queueCount++;
    }

    private void Show(string message, AudioClip clip)
    {
        if (clip == null) clip = notificationClip;

        _currentMessage = message;
        messageText.text = message;
        display.SetActive(true);
        canvasGroup.alpha = 0f;
        _state = StateFadingIn;

        if (audioSource != null) audioSource.PlayClip(clip);

        SendCustomEventDelayedSeconds(nameof(FadeInStep), _fadeInStepDelay);
    }

    public void FadeInStep()
    {
        if (_state != StateFadingIn) return;

        canvasGroup.alpha += _fadeInStepAmount;
        if (canvasGroup.alpha >= 1f)
        {
            canvasGroup.alpha = 1f;
            _state = StateVisible;
            SendCustomEventDelayedSeconds(nameof(Hide), displayDuration);
        }
        else
        {
            SendCustomEventDelayedSeconds(nameof(FadeInStep), _fadeInStepDelay);
        }
    }

    public void Hide()
    {
        if (_state != StateVisible) return;
        _state = StateFadingOut;
        SendCustomEventDelayedSeconds(nameof(FadeOutStep), _fadeOutStepDelay);
    }

    public void FadeOutStep()
    {
        if (_state != StateFadingOut) return;

        canvasGroup.alpha -= _fadeOutStepAmount;
        if (canvasGroup.alpha <= 0f)
        {
            canvasGroup.alpha = 0f;
            _state = StateIdle;
            if (display != null) display.SetActive(false);
            _currentMessage = "";
            ShowNext();
        }
        else
        {
            SendCustomEventDelayedSeconds(nameof(FadeOutStep), _fadeOutStepDelay);
        }
    }

    private void ShowNext()
    {
        if (_queueCount == 0) return;

        string message = _queuedMessages[0];
        AudioClip clip = _queuedClips[0];
        for (int i = 1; i < _queueCount; i++)
        {
            _queuedMessages[i - 1] = _queuedMessages[i];
            _queuedClips[i - 1] = _queuedClips[i];
        }
        _queueCount--;
        _queuedMessages[_queueCount] = null;
        _queuedClips[_queueCount] = null;

        Show(message, clip);
    }
}
