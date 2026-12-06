using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// End screens as a normal Canvas in the scene, so you can edit them in the Hierarchy/Inspector.
///  - "You Died" panel: shown after the jumpscare.
///  - "You Escaped" panel: shown when the player walks into Finish.
/// Both panels are hidden automatically when the game starts.
/// To edit one: tick its GameObject active, change texts/colors/layout, then untick it again.
/// </summary>
public class EndScreenUI : MonoBehaviour
{
    public static EndScreenUI Instance { get; private set; }

    [Header("Parts")]
    [Tooltip("Full-screen black image that fades in first.")]
    public Image fadeBlack;
    public CanvasGroup diedPanel;
    public CanvasGroup escapedPanel;
    [Tooltip("Optional. Text on the Escaped panel that shows the time (e.g. 'Time: 3:27').")]
    public Text escapedTimeText;

    [Header("Timing")]
    public float fadeToBlackTime = 1.2f;
    public float panelFadeTime = 0.6f;
    [Range(0f, 1f)] public float blackAlpha = 1f;

    [Header("Keys")]
    [Tooltip("R or Enter restarts once the panel is visible.")]
    public bool keyboardRestart = true;

    CanvasGroup shown;

    /// <summary>True once YOU DIED / YOU ESCAPED is showing.</summary>
    public bool IsShown => shown != null;

    void Awake()
    {
        Instance = this;
        if (fadeBlack != null)
        {
            fadeBlack.gameObject.SetActive(true);
            fadeBlack.color = new Color(fadeBlack.color.r, fadeBlack.color.g, fadeBlack.color.b, 0f);
            fadeBlack.raycastTarget = false;
        }
        Hide(diedPanel);
        Hide(escapedPanel);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    static void Hide(CanvasGroup g)
    {
        if (g == null) return;
        g.alpha = 0f;
        g.interactable = false;
        g.blocksRaycasts = false;
        g.gameObject.SetActive(false);
    }

    public void ShowDied() => Show(diedPanel);

    public void ShowEscaped(string timeText)
    {
        if (escapedTimeText != null)
        {
            escapedTimeText.gameObject.SetActive(!string.IsNullOrEmpty(timeText));
            if (!string.IsNullOrEmpty(timeText)) escapedTimeText.text = timeText;
        }
        Show(escapedPanel);
    }

    void Show(CanvasGroup panel)
    {
        if (shown != null || panel == null) return;
        shown = panel;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        StartCoroutine(FadeIn(panel));
    }

    IEnumerator FadeIn(CanvasGroup panel)
    {
        if (fadeBlack != null)
        {
            fadeBlack.raycastTarget = true;
            Color c = fadeBlack.color;
            for (float t = 0f; t < fadeToBlackTime; t += Time.unscaledDeltaTime)
            {
                fadeBlack.color = new Color(c.r, c.g, c.b, blackAlpha * t / fadeToBlackTime);
                yield return null;
            }
            fadeBlack.color = new Color(c.r, c.g, c.b, blackAlpha);
        }

        panel.gameObject.SetActive(true);
        for (float t = 0f; t < panelFadeTime; t += Time.unscaledDeltaTime)
        {
            panel.alpha = t / panelFadeTime;
            yield return null;
        }
        panel.alpha = 1f;
        panel.interactable = true;
        panel.blocksRaycasts = true;
    }

    void Update()
    {
        if (!keyboardRestart || shown == null || shown.alpha < 1f) return;
        Keyboard kb = Keyboard.current;
        if (kb != null && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)) Restart();
    }

    /// <summary>Hook this to a Button's OnClick.</summary>
    public void Restart() => GameOverScreen.Restart();
}
