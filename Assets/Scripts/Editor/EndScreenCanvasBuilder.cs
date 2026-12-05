using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Menu: Tools > Maze Horror > Create End Screen Canvas
/// Builds an editable "End Screens" Canvas in the open scene:
///   End Screens (Canvas + EndScreenUI)
///   ├─ Fade Black
///   ├─ You Died Panel     (Title, Restart Button)
///   └─ You Escaped Panel  (Title, Time, Restart Button)
/// Both panels are left inactive so they don't cover the Game view while you work.
/// Tick a panel active to edit it, untick it when done (the game hides them anyway).
/// </summary>
public static class EndScreenCanvasBuilder
{
    [MenuItem("Tools/Maze Horror/Create End Screen Canvas")]
    static void Create()
    {
        EndScreenUI existing = Object.FindFirstObjectByType<EndScreenUI>(FindObjectsInactive.Include);
        if (existing != null)
        {
            if (!EditorUtility.DisplayDialog("End Screens", "An End Screens canvas already exists. Replace it?", "Replace", "Cancel"))
            {
                Selection.activeGameObject = existing.gameObject;
                return;
            }
            Undo.DestroyObjectImmediate(existing.gameObject);
        }

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // Canvas
        GameObject root = new GameObject("End Screens", typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(root, "Create End Screens");
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();
        EndScreenUI ui = root.AddComponent<EndScreenUI>();

        // EventSystem (new Input System)
        if (Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include) == null)
        {
            GameObject es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            Undo.RegisterCreatedObjectUndo(es, "Create EventSystem");
        }

        // Fade
        Image black = NewImage(root.transform, "Fade Black", new Color(0f, 0f, 0f, 0f));
        Stretch(black.rectTransform);
        black.raycastTarget = false;
        ui.fadeBlack = black;

        // You Died
        CanvasGroup died = NewPanel(root.transform, "You Died Panel");
        Text diedTitle = NewText(died.transform, "Title", "YOU DIED", font, 140, new Color(0.7f, 0f, 0f), new Vector2(0f, 140f), new Vector2(1600f, 220f));
        diedTitle.fontStyle = FontStyle.Bold;
        NewButton(died.transform, "Restart Button", "RESTART", font, new Vector2(0f, -100f), ui);
        ui.diedPanel = died;

        // You Escaped
        CanvasGroup escaped = NewPanel(root.transform, "You Escaped Panel");
        Text escTitle = NewText(escaped.transform, "Title", "YOU ESCAPED", font, 140, new Color(0.85f, 0.85f, 0.7f), new Vector2(0f, 160f), new Vector2(1600f, 220f));
        escTitle.fontStyle = FontStyle.Bold;
        ui.escapedTimeText = NewText(escaped.transform, "Time", "Time: 0:00", font, 44, new Color(0.8f, 0.8f, 0.8f), new Vector2(0f, 30f), new Vector2(1600f, 80f));
        NewButton(escaped.transform, "Restart Button", "PLAY AGAIN", font, new Vector2(0f, -110f), ui);
        ui.escapedPanel = escaped;

        died.gameObject.SetActive(false);
        escaped.gameObject.SetActive(false);

        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
        Debug.Log("End Screens canvas created. Tick 'You Died Panel' or 'You Escaped Panel' active to edit, untick when done. Save the scene.");
    }

    static CanvasGroup NewPanel(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Stretch((RectTransform)go.transform);
        CanvasGroup g = go.AddComponent<CanvasGroup>();
        return g;
    }

    static Image NewImage(Transform parent, string name, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static Text NewText(Transform parent, string name, string text, Font font, int size, Color color, Vector2 pos, Vector2 boxSize)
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
        t.raycastTarget = false;
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = boxSize;
        return t;
    }

    static void NewButton(Transform parent, string name, string label, Font font, Vector2 pos, EndScreenUI ui)
    {
        Image img = NewImage(parent, name, new Color(0.15f, 0.15f, 0.15f, 1f));
        img.rectTransform.anchoredPosition = pos;
        img.rectTransform.sizeDelta = new Vector2(380f, 100f);
        Button b = img.gameObject.AddComponent<Button>();
        ColorBlock cb = b.colors;
        cb.highlightedColor = new Color(0.35f, 0.35f, 0.35f);
        cb.pressedColor = new Color(0.5f, 0.1f, 0.1f);
        b.colors = cb;
        UnityEventTools.AddPersistentListener(b.onClick, ui.Restart); // visible in the Button's OnClick list

        Text t = NewText(img.transform, "Label", label, font, 48, Color.white, Vector2.zero, Vector2.zero);
        Stretch(t.rectTransform);
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
