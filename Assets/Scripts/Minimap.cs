using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Round minimap in the upper right corner.
///  - The map is built at Start from the walls' colliders (works for any maze, also in the dark).
///  - Fog of war: only what the player has actually seen is drawn (walls block the view).
///  - Rotates with the player: the arrow always points up.
///  - The exit appears once the player has seen it.
///  - No monsters are shown.
/// Put this on the Player (the object with PlayerMovement).
/// </summary>
public class Minimap : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The exit. If empty, an object named 'Finish' is used.")]
    public Transform exit;

    [Header("Look")]
    [Tooltip("Size of the minimap on a 1920x1080 screen (pixels).")]
    public float size = 260f;
    public float margin = 24f;
    [Tooltip("How many meters from the center to the edge of the minimap.")]
    public float viewRadius = 28f;
    public Color wallColor = new Color(0.85f, 0.82f, 0.75f, 1f);
    public Color floorColor = new Color(0.12f, 0.12f, 0.14f, 0.9f);
    public Color unexploredColor = new Color(0f, 0f, 0f, 0.75f);
    public Color playerColor = new Color(0.3f, 0.65f, 1f, 1f);
    public Color exitColor = new Color(0.3f, 0.9f, 0.35f, 1f);

    [Header("Map building")]
    [Tooltip("Map resolution (pixels per meter).")]
    public float pixelsPerMeter = 2f;
    [Tooltip("Colliders shorter than this are floors, not walls.")]
    public float minWallHeight = 1.5f;
    [Tooltip("Thin walls (planes) are drawn at least this thick (m).")]
    public float minWallThickness = 1f;

    [Header("Exploring")]
    [Tooltip("How far the player 'sees' for the map (m). Walls block it.")]
    public float revealRadius = 14f;
    public int revealRays = 72;
    public float revealInterval = 0.1f;

    // Map data
    Texture2D texture;
    Color32[] pixels;
    bool[] isWall;
    bool[] explored;
    int width, height;
    Vector2 mapMin; // world XZ of pixel (0,0)

    // UI
    GameObject canvasGo;
    RectTransform mapRect;
    RectTransform exitMarker;
    bool exitFound;
    float revealTimer;
    RectInt dirty;
    bool hasDirty;

    void Start()
    {
        if (exit == null)
        {
            GameObject finish = GameObject.Find("Finish");
            if (finish != null) exit = finish.transform;
        }
        BuildMap();
        BuildUI();
        Reveal();
    }

    // ---------------------------------------------------------------- Map

    struct WallShape { public Vector2 a, b, c, d; public bool quad; public Rect aabb; }

    void BuildMap()
    {
        List<WallShape> shapes = new List<WallShape>();
        Rect total = new Rect();
        bool first = true;

        foreach (Collider col in FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (col.isTrigger || !col.enabled) continue;
            if (col.GetComponentInParent<PlayerMovement>() != null) continue;
            if (col.GetComponentInParent<MonsterAI>() != null) continue;
            if (exit != null && col.transform.IsChildOf(exit)) continue; // the exit is a marker, not a wall
            Bounds b = col.bounds;
            if (b.size.y < minWallHeight) continue;                 // floor / flat
            if (b.size.x * b.size.z > 1500f) continue;               // big platform / ceiling

            WallShape s = new WallShape();
            if (col is BoxCollider box)
            {
                Transform t = box.transform;
                Vector3 c = box.center, h = box.size * 0.5f;
                s.a = XZ(t.TransformPoint(c + new Vector3(-h.x, 0f, -h.z)));
                s.b = XZ(t.TransformPoint(c + new Vector3(h.x, 0f, -h.z)));
                s.c = XZ(t.TransformPoint(c + new Vector3(h.x, 0f, h.z)));
                s.d = XZ(t.TransformPoint(c + new Vector3(-h.x, 0f, h.z)));
                s.quad = true;
                s.aabb = RectFrom(s.a, s.b, s.c, s.d);
                // Very thin box: treat like an AABB with minimum thickness.
                if (s.aabb.width < minWallThickness || s.aabb.height < minWallThickness)
                {
                    s.quad = false;
                    s.aabb = Thicken(s.aabb);
                }
            }
            else
            {
                s.quad = false;
                s.aabb = Thicken(new Rect(b.min.x, b.min.z, b.size.x, b.size.z));
            }
            shapes.Add(s);
            if (first) { total = s.aabb; first = false; }
            else total = Rect.MinMaxRect(Mathf.Min(total.xMin, s.aabb.xMin), Mathf.Min(total.yMin, s.aabb.yMin),
                                         Mathf.Max(total.xMax, s.aabb.xMax), Mathf.Max(total.yMax, s.aabb.yMax));
        }

        if (first) total = new Rect(transform.position.x - 50f, transform.position.z - 50f, 100f, 100f);
        total.xMin -= 10f; total.yMin -= 10f; total.xMax += 10f; total.yMax += 10f;

        mapMin = total.min;
        width = Mathf.CeilToInt(total.width * pixelsPerMeter);
        height = Mathf.CeilToInt(total.height * pixelsPerMeter);
        isWall = new bool[width * height];
        explored = new bool[width * height];
        pixels = new Color32[width * height];
        Color32 unexplored = unexploredColor;
        for (int i = 0; i < pixels.Length; i++) pixels[i] = unexplored;

        foreach (WallShape s in shapes) RasterWall(s);

        texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply();
    }

    Rect Thicken(Rect r)
    {
        if (r.width < minWallThickness) { float c = r.center.x; r.xMin = c - minWallThickness * 0.5f; r.xMax = c + minWallThickness * 0.5f; }
        if (r.height < minWallThickness) { float c = r.center.y; r.yMin = c - minWallThickness * 0.5f; r.yMax = c + minWallThickness * 0.5f; }
        return r;
    }

    void RasterWall(WallShape s)
    {
        Vector2Int p0 = WorldToPixel(s.aabb.min), p1 = WorldToPixel(s.aabb.max);
        for (int y = Mathf.Max(0, p0.y); y <= Mathf.Min(height - 1, p1.y); y++)
        {
            for (int x = Mathf.Max(0, p0.x); x <= Mathf.Min(width - 1, p1.x); x++)
            {
                if (s.quad)
                {
                    Vector2 w = PixelToWorld(x, y);
                    if (!InQuad(w, s.a, s.b, s.c, s.d)) continue;
                }
                isWall[y * width + x] = true;
            }
        }
    }

    static bool InQuad(Vector2 p, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(d - c, p - c), s4 = Cross(a - d, p - d);
        bool neg = s1 < 0 || s2 < 0 || s3 < 0 || s4 < 0;
        bool pos = s1 > 0 || s2 > 0 || s3 > 0 || s4 > 0;
        return !(neg && pos);
    }

    static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
    static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);
    static Rect RectFrom(params Vector2[] pts)
    {
        Vector2 min = pts[0], max = pts[0];
        foreach (Vector2 p in pts) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    Vector2Int WorldToPixel(Vector2 w) =>
        new Vector2Int(Mathf.FloorToInt((w.x - mapMin.x) * pixelsPerMeter), Mathf.FloorToInt((w.y - mapMin.y) * pixelsPerMeter));
    Vector2 PixelToWorld(int x, int y) =>
        new Vector2(mapMin.x + (x + 0.5f) / pixelsPerMeter, mapMin.y + (y + 0.5f) / pixelsPerMeter);

    // ---------------------------------------------------------------- Exploring

    void Update()
    {
        if (canvasGo != null) canvasGo.SetActive(!MonsterJumpscare.IsPlaying);

        revealTimer -= Time.deltaTime;
        if (revealTimer <= 0f)
        {
            revealTimer = revealInterval;
            Reveal();
        }
        UpdateUI();
    }

    void Reveal()
    {
        if (pixels == null) return;
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        Vector2 o = XZ(origin);
        float step = 0.5f / pixelsPerMeter;

        for (int r = 0; r < revealRays; r++)
        {
            float ang = r * Mathf.PI * 2f / revealRays;
            Vector3 dir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            float dist = revealRadius;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, revealRadius, ~0, QueryTriggerInteraction.Ignore)
                && hit.collider.GetComponentInParent<MonsterAI>() == null)
                dist = hit.distance + 1f; // include the wall itself
            Vector2 d2 = new Vector2(dir.x, dir.z);
            for (float t = 0f; t <= dist; t += step) MarkExplored(o + d2 * t);
        }
        MarkExplored(o);

        if (hasDirty) FlushDirty();

        if (!exitFound && exit != null)
        {
            Vector2Int p = WorldToPixel(XZ(exit.position));
            if (InMap(p) && explored[p.y * width + p.x]) exitFound = true;
        }
    }

    bool InMap(Vector2Int p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height;

    void MarkExplored(Vector2 world)
    {
        Vector2Int p = WorldToPixel(world);
        if (!InMap(p)) return;
        int i = p.y * width + p.x;
        if (explored[i]) return;
        explored[i] = true;
        pixels[i] = isWall[i] ? (Color32)wallColor : (Color32)floorColor;
        if (!hasDirty) { dirty = new RectInt(p.x, p.y, 1, 1); hasDirty = true; }
        else
        {
            int xMin = Mathf.Min(dirty.xMin, p.x), yMin = Mathf.Min(dirty.yMin, p.y);
            int xMax = Mathf.Max(dirty.xMax, p.x + 1), yMax = Mathf.Max(dirty.yMax, p.y + 1);
            dirty = new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
        }
    }

    void FlushDirty()
    {
        hasDirty = false;
        Color32[] block = new Color32[dirty.width * dirty.height];
        for (int y = 0; y < dirty.height; y++)
            System.Array.Copy(pixels, (dirty.y + y) * width + dirty.x, block, y * dirty.width, dirty.width);
        texture.SetPixels32(dirty.x, dirty.y, dirty.width, dirty.height, block);
        texture.Apply();
    }

    // ---------------------------------------------------------------- UI

    void BuildUI()
    {
        canvasGo = new GameObject("Minimap Canvas");
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1f;

        Sprite circle = CreateCircleSprite(256);

        // Ring (frame)
        Image ring = NewImage(canvasGo.transform, "Minimap Frame", circle, new Color(0.05f, 0.05f, 0.05f, 0.95f));
        RectTransform ringRt = ring.rectTransform;
        ringRt.anchorMin = ringRt.anchorMax = ringRt.pivot = new Vector2(1f, 1f);
        ringRt.anchoredPosition = new Vector2(-margin, -margin);
        ringRt.sizeDelta = new Vector2(size + 8f, size + 8f);

        // Round mask
        Image maskImg = NewImage(ringRt, "Minimap Mask", circle, Color.white);
        maskImg.rectTransform.sizeDelta = new Vector2(size, size);
        Mask mask = maskImg.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        // Map (moves & rotates)
        GameObject mapGo = new GameObject("Map", typeof(RectTransform));
        mapGo.transform.SetParent(maskImg.transform, false);
        RawImage raw = mapGo.AddComponent<RawImage>();
        raw.texture = texture;
        raw.raycastTarget = false;
        mapRect = raw.rectTransform;
        float uiPerPixel = size / (2f * viewRadius * pixelsPerMeter);
        mapRect.sizeDelta = new Vector2(width, height) * uiPerPixel;

        // Exit marker (child of the map so it moves with it)
        exitMarker = NewImage(mapRect, "Exit", circle, exitColor).rectTransform;
        exitMarker.sizeDelta = new Vector2(16f, 16f);
        exitMarker.anchorMin = exitMarker.anchorMax = Vector2.zero;
        exitMarker.gameObject.SetActive(false);
        if (exit != null)
        {
            Vector2 local = (XZ(exit.position) - mapMin) * pixelsPerMeter * uiPerPixel;
            exitMarker.anchoredPosition = local;
        }

        // Player arrow (center, always points up)
        GameObject arrowGo = new GameObject("Player Arrow", typeof(RectTransform));
        arrowGo.transform.SetParent(ringRt, false);
        Image arrow = arrowGo.AddComponent<Image>();
        arrow.sprite = CreateArrowSprite(64);
        arrow.color = playerColor;
        arrow.raycastTarget = false;
        arrow.rectTransform.sizeDelta = new Vector2(22f, 22f);
    }

    void UpdateUI()
    {
        if (mapRect == null) return;
        Vector2 p = (XZ(transform.position) - mapMin) * pixelsPerMeter;
        mapRect.pivot = new Vector2(p.x / width, p.y / height);
        mapRect.anchoredPosition = Vector2.zero;
        mapRect.localEulerAngles = new Vector3(0f, 0f, transform.eulerAngles.y);
        if (exitMarker != null && exitFound && !exitMarker.gameObject.activeSelf) exitMarker.gameObject.SetActive(true);
    }

    static Image NewImage(Transform parent, string name, Sprite sprite, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Sprite CreateCircleSprite(int res)
    {
        Texture2D t = new Texture2D(res, res, TextureFormat.RGBA32, false);
        float r = res * 0.5f;
        Color32[] px = new Color32[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                byte a = (byte)(Mathf.Clamp01(r - d) * 255f);
                px[y * res + x] = new Color32(255, 255, 255, a);
            }
        t.SetPixels32(px);
        t.Apply();
        return Sprite.Create(t, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f));
    }

    static Sprite CreateArrowSprite(int res)
    {
        Texture2D t = new Texture2D(res, res, TextureFormat.RGBA32, false);
        Color32[] px = new Color32[res * res];
        Vector2 top = new Vector2(res * 0.5f, res * 0.95f), left = new Vector2(res * 0.12f, res * 0.08f),
                right = new Vector2(res * 0.88f, res * 0.08f), notch = new Vector2(res * 0.5f, res * 0.3f);
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                bool inside = InTri(p, top, left, notch) || InTri(p, top, notch, right);
                px[y * res + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
        t.SetPixels32(px);
        t.Apply();
        return Sprite.Create(t, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f));
    }

    static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }
}
