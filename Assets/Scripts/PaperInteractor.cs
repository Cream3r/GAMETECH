using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Put this on the Player. Shows a small dot in the screen center and "Click to read" when aiming at a ReadablePaper.
/// Left click or E: read the paper. Left click / E again, or Esc: put it back.
/// </summary>
public class PaperInteractor : MonoBehaviour
{
    [Tooltip("Camera to aim from. Empty = the camera under the player.")]
    public Camera cam;
    [Tooltip("How far the player can reach a paper (m).")]
    public float reach = 2.5f;
    [Tooltip("Layers the aim ray can hit.")]
    public LayerMask aimMask = ~0;
    [Tooltip("E also opens and closes the paper (same as left click).")]
    public bool useEKey = true;

    [Header("Hint")]
    public string hintText = "Click / E to read";
    public bool showDot = true;
    public Color dotColor = new Color(1f, 1f, 1f, 0.6f);
    public float dotSize = 6f;

    ReadablePaper current;   // paper being read
    ReadablePaper aimed;     // paper under the crosshair
    CameraHeadBob headBob;
    GameObject uiRoot;
    Image dot;
    Text hint;
    readonly RaycastHit[] hits = new RaycastHit[16];

    void Start()
    {
        if (cam == null) cam = GetComponentInChildren<Camera>();
        if (cam == null) cam = Camera.main;
        BuildUI();
    }

    void OnDestroy()
    {
        if (uiRoot != null) Destroy(uiRoot);
    }

    void Update()
    {
        Mouse mouse = Mouse.current;
        Keyboard kb = Keyboard.current;
        bool click = (mouse != null && mouse.leftButton.wasPressedThisFrame) || (useEKey && kb != null && kb.eKey.wasPressedThisFrame);
        bool esc = kb != null && kb.escapeKey.wasPressedThisFrame;

        // Reading: click / Esc closes.
        if (current != null)
        {
            if (current.IsOpen && (click || esc)) current.Close();
            if (!ReadablePaper.IsReading) current = null;
            SetUI(false, false);
            return;
        }

        bool blocked = MonsterJumpscare.IsPlaying || PauseController.IsPaused || Cursor.lockState != CursorLockMode.Locked || cam == null;
        aimed = blocked ? null : FindAimedPaper();

        if (aimed != null && click)
        {
            current = aimed;
            current.Open(cam);
            SetUI(false, false);
            return;
        }

        SetUI(!blocked && showDot, aimed != null);
    }

    ReadablePaper FindAimedPaper()
    {
        // Aim from where the camera would be WITHOUT head bob, so walking/running doesn't move the aim.
        Ray ray = new Ray(cam.transform.position, cam.transform.forward);
        if (headBob == null) headBob = cam.GetComponent<CameraHeadBob>();
        if (headBob != null && headBob.enabled && headBob.player != null)
            ray = new Ray(headBob.RestWorldPosition, headBob.RestWorldRotation * Vector3.forward);

        // 1) Test the papers' own hitboxes (their BoxCollider) directly: if the center of the screen
        //    is inside the box, it counts. The floor or the paper mesh can't get in the way.
        ReadablePaper found = null;
        float best = reach;
        foreach (ReadablePaper p in ReadablePaper.All)
        {
            if (p.Hitboxes == null) continue;
            foreach (Collider c in p.Hitboxes)
            {
                if (c == null || !c.enabled) continue;
                if (c.Raycast(ray, out RaycastHit h, best)) { best = h.distance; found = p; }
            }
        }
        if (found == null) return null;

        // 2) Only a wall that is clearly in front of the paper blocks it (no reading through walls).
        int n = Physics.RaycastNonAlloc(ray, hits, best, aimMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (c.transform.IsChildOf(transform)) continue;                 // the player
            if (c.GetComponentInParent<ReadablePaper>() != null) continue; // a paper
            if (hits[i].distance < best - 0.1f) return null;               // a wall in front
        }
        return found;
    }

    void SetUI(bool showDotNow, bool showHint)
    {
        if (dot != null) dot.enabled = showDotNow;
        if (hint != null) hint.enabled = showHint;
    }

    void BuildUI()
    {
        uiRoot = new GameObject("Paper Hint UI");
        Canvas canvas = uiRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500; // under the end screens (1000)
        CanvasScaler scaler = uiRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject d = new GameObject("Dot", typeof(RectTransform));
        d.transform.SetParent(uiRoot.transform, false);
        dot = d.AddComponent<Image>();
        dot.sprite = CircleSprite(64);
        dot.color = dotColor;
        dot.raycastTarget = false;
        dot.rectTransform.sizeDelta = new Vector2(dotSize, dotSize);

        GameObject h = new GameObject("Hint", typeof(RectTransform));
        h.transform.SetParent(uiRoot.transform, false);
        hint = h.AddComponent<Text>();
        hint.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        hint.text = hintText;
        hint.fontSize = 30;
        hint.color = new Color(1f, 1f, 1f, 0.85f);
        hint.alignment = TextAnchor.MiddleCenter;
        hint.horizontalOverflow = HorizontalWrapMode.Overflow;
        hint.raycastTarget = false;
        hint.rectTransform.anchoredPosition = new Vector2(0f, -50f);
        hint.rectTransform.sizeDelta = new Vector2(600f, 50f);
        Shadow s = h.AddComponent<Shadow>();
        s.effectColor = new Color(0f, 0f, 0f, 0.8f);

        SetUI(false, false);
    }

    static Sprite CircleSprite(int res)
    {
        Texture2D t = new Texture2D(res, res, TextureFormat.RGBA32, false);
        float r = res * 0.5f;
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(r - dist)));
            }
        t.Apply();
        return Sprite.Create(t, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f));
    }
}
