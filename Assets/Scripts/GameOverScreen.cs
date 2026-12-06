using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Game Over screen built from code (no prefab needed): fades to black, shows "YOU DIED"
/// and a Restart button (or press R / Enter). Call GameOverScreen.Show().
/// </summary>
public class GameOverScreen : MonoBehaviour
{
    public static string Title = "YOU DIED";
    public static float FadeTime = 1.2f;

    static GameOverScreen instance;

    /// <summary>True while the code-built end screen is showing.</summary>
    public static bool IsShown => instance != null;

    Image black;
    CanvasGroup content;

    /// <summary>The "YOU DIED" screen. Uses the scene's End Screens canvas if there is one.</summary>
    public static void Show()
    {
        if (EndScreenUI.Instance != null && EndScreenUI.Instance.diedPanel != null) { EndScreenUI.Instance.ShowDied(); return; }
        Show(Title, new Color(0.7f, 0f, 0f), null);
    }

    /// <summary>The "YOU ESCAPED" screen. Uses the scene's End Screens canvas if there is one.</summary>
    public static void ShowEscaped(string subtitle)
    {
        if (EndScreenUI.Instance != null && EndScreenUI.Instance.escapedPanel != null) { EndScreenUI.Instance.ShowEscaped(subtitle); return; }
        Show("YOU ESCAPED", new Color(0.85f, 0.85f, 0.7f), subtitle);
    }

    /// <summary>Generic end screen: title, its color, and an optional smaller line under it.</summary>
    public static void Show(string titleText, Color titleColor, string subtitleText)
    {
        if (instance != null) return;

        // Canvas
        GameObject root = new GameObject("Game Over Screen");
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        root.AddComponent<GraphicRaycaster>();
        instance = root.AddComponent<GameOverScreen>();

        // EventSystem for the button (new Input System).
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            GameObject es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // Black background
        instance.black = CreateImage(root.transform, "Black", Color.black);
        Stretch(instance.black.rectTransform);
        instance.black.color = new Color(0f, 0f, 0f, 0f);

        // Content (title + button), fades in after the black
        GameObject contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(root.transform, false);
        Stretch((RectTransform)contentGo.transform);
        instance.content = contentGo.AddComponent<CanvasGroup>();
        instance.content.alpha = 0f;

        Text title = CreateText(contentGo.transform, "Title", titleText, font, 140, titleColor);
        title.rectTransform.anchoredPosition = new Vector2(0f, 140f);
        title.rectTransform.sizeDelta = new Vector2(1600f, 220f);

        if (!string.IsNullOrEmpty(subtitleText))
        {
            Text sub = CreateText(contentGo.transform, "Subtitle", subtitleText, font, 44, new Color(0.8f, 0.8f, 0.8f));
            sub.rectTransform.anchoredPosition = new Vector2(0f, 20f);
            sub.rectTransform.sizeDelta = new Vector2(1600f, 80f);
        }

        Image buttonImage = CreateImage(contentGo.transform, "Restart Button", new Color(0.15f, 0.15f, 0.15f, 1f));
        buttonImage.rectTransform.anchoredPosition = new Vector2(0f, -100f);
        buttonImage.rectTransform.sizeDelta = new Vector2(380f, 100f);
        Button button = buttonImage.gameObject.AddComponent<Button>();
        button.onClick.AddListener(Restart);
        Text label = CreateText(buttonImage.transform, "Label", "RESTART", font, 48, Color.white);
        Stretch(label.rectTransform);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        instance.StartCoroutine(instance.FadeIn());
    }

    IEnumerator FadeIn()
    {
        for (float t = 0f; t < FadeTime; t += Time.unscaledDeltaTime)
        {
            black.color = new Color(0f, 0f, 0f, t / FadeTime);
            yield return null;
        }
        black.color = Color.black;
        for (float t = 0f; t < 0.6f; t += Time.unscaledDeltaTime)
        {
            content.alpha = t / 0.6f;
            yield return null;
        }
        content.alpha = 1f;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (content != null && content.alpha >= 1f && kb != null &&
            (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
            Restart();
    }

    public static void Restart()
    {
        instance = null;
        Scene scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
        // Works in the editor even if the scene isn't in the Build Profiles scene list.
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
            scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.buildIndex);
#endif
    }

    static Image CreateImage(Transform parent, string name, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static Text CreateText(Transform parent, string name, string text, Font font, int size, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Text t = go.AddComponent<Text>();
        t.text = text;
        t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
