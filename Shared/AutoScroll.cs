using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Scrolls a ScrollRect up and down automatically, bouncing at both ends.
/// Does nothing while the content fits inside the viewport.
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class AutoScroll : UdonSharpBehaviour
{
    [Tooltip("ScrollRect to auto-scroll vertically. Leave empty to disable.")]
    public ScrollRect scrollRect;

    [Tooltip("Scroll speed in normalized units per second (fraction of content height).")]
    public float speed = 0.1f;

    private int _scrollDirection = -1;

    private void Update()
    {
        if (scrollRect == null) return;
        if (speed <= 0f) return;
        if (!_HasScrollableContent()) return;

        Vector2 pos = scrollRect.normalizedPosition;
        pos.y += _scrollDirection * speed * Time.deltaTime;

        if (pos.y >= 1f)
        {
            pos.y = 1f;
            _scrollDirection = -1;
        }
        else if (pos.y <= 0f)
        {
            pos.y = 0f;
            _scrollDirection = 1;
        }

        scrollRect.normalizedPosition = pos;
    }

    private bool _HasScrollableContent()
    {
        RectTransform content = scrollRect.content;
        if (content == null) return false;

        RectTransform viewport = scrollRect.viewport;
        if (viewport == null) viewport = (RectTransform)scrollRect.transform;

        return content.rect.height > viewport.rect.height + 0.01f;
    }
}
