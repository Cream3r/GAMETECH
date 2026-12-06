using UnityEngine;

/// <summary>
/// A paper the player can pick up and read.
/// Aim at it and left click (PaperInteractor on the player does that): the paper flies in front of the camera
/// and the whole game pauses. Left click again or Esc: it flies back to its spot and the game continues.
/// Needs a Collider on this object (or a child) so the player's aim can hit it.
/// </summary>
public class ReadablePaper : MonoBehaviour
{
    /// <summary>True while any paper is open (game is paused).</summary>
    public static bool IsReading { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { IsReading = false; All.Clear(); }

    public enum Face { Auto, FrontIsMinusZ_Quad, FrontIsPlusZ, FrontIsPlusY_Plane, FrontIsPlusX, FrontIsMinusX }

    [Header("Holding in front of the camera")]
    [Tooltip("Distance from the camera while reading (m).")]
    public float holdDistance = 0.5f;
    [Tooltip("How much of the screen height the paper fills (0.9 = 90%).")]
    [Range(0.2f, 1f)] public float screenFill = 0.85f;
    [Tooltip("Seconds to fly to / from the camera.")]
    public float moveTime = 0.35f;

    [Header("Orientation (fix it here if the paper is backwards or sideways)")]
    [Tooltip("Which side of the mesh has the writing. Auto guesses from the mesh (works for Quad and Plane).")]
    public Face front = Face.Auto;
    [Tooltip("Turn the paper on the screen if the text is sideways / upside down.")]
    [Range(-180f, 180f)] public float spin = 0f;
    [Tooltip("Tick if you see the back side (mirror text) when reading.")]
    public bool flip = false;

    [Header("Light while reading (so it's readable in the dark)")]
    public bool addReadLight = true;
    public float readLightIntensity = 1.5f;
    public float readLightRange = 2f;

    Vector3 homePos, homeScale;
    Quaternion homeRot;
    Transform cam;
    Light readLight;
    float t;        // 0 = home, 1 = in front of the camera
    int dir;        // +1 opening, -1 closing, 0 idle
    float savedTimeScale = 1f;
    PlayerMovement pausedPlayer;

    public bool IsOpen => dir == 1 || (dir == 0 && t >= 1f);

    public void Open(Camera camera)
    {
        if (IsReading || camera == null) return;
        IsReading = true;
        cam = camera.transform;

        homePos = transform.position;
        homeRot = transform.rotation;
        homeScale = transform.localScale;

        // Pause the whole game.
        savedTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        pausedPlayer = FindFirstObjectByType<PlayerMovement>();
        if (pausedPlayer != null && pausedPlayer.enabled) pausedPlayer.enabled = false; else pausedPlayer = null;

        if (addReadLight)
        {
            readLight = new GameObject("Paper Read Light").AddComponent<Light>();
            readLight.transform.SetParent(cam, false);
            readLight.transform.localPosition = new Vector3(0f, 0.15f, 0.05f);
            readLight.type = LightType.Point;
            readLight.intensity = readLightIntensity;
            readLight.range = readLightRange;
            readLight.shadows = LightShadows.None;
        }

        t = 0f;
        dir = 1;
    }

    public void Close()
    {
        if (!IsReading || cam == null) return;
        dir = -1;
    }

    void LateUpdate()
    {
        if (dir == 0) return;

        t = Mathf.Clamp01(t + dir * Time.unscaledDeltaTime / Mathf.Max(0.01f, moveTime));
        float e = t * t * (3f - 2f * t); // smoothstep

        GetHoldPose(out Vector3 holdPos, out Quaternion holdRot, out Vector3 holdScale);
        transform.position = Vector3.Lerp(homePos, holdPos, e);
        transform.rotation = Quaternion.Slerp(homeRot, holdRot, e);
        transform.localScale = Vector3.Lerp(homeScale, holdScale, e);

        if (dir == 1 && t >= 1f) dir = 0;
        else if (dir == -1 && t <= 0f) Finish();
    }

    void Finish()
    {
        dir = 0;
        transform.SetPositionAndRotation(homePos, homeRot);
        transform.localScale = homeScale;
        if (readLight != null) Destroy(readLight.gameObject);
        Unpause();
    }

    void Unpause()
    {
        Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        AudioListener.pause = false;
        if (pausedPlayer != null) pausedPlayer.enabled = true;
        pausedPlayer = null;
        IsReading = false;
    }

    /// <summary>All papers in the scene (PaperInteractor checks their colliders).</summary>
    public static readonly System.Collections.Generic.List<ReadablePaper> All = new System.Collections.Generic.List<ReadablePaper>();

    /// <summary>The paper's hitbox: its collider(s), e.g. the BoxCollider.</summary>
    public Collider[] Hitboxes { get; private set; }

    void OnEnable()
    {
        Hitboxes = GetComponentsInChildren<Collider>();
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
        if (IsReading && dir != 0) Unpause(); // never leave the game paused
    }

    // --- Where / how the paper sits in front of the camera ---
    void GetHoldPose(out Vector3 pos, out Quaternion rot, out Vector3 scale)
    {
        pos = cam.position + cam.forward * holdDistance;

        GetLocalAxes(out Vector3 normal, out Vector3 up);
        if (flip) normal = -normal;

        // Rotation that turns the mesh's front toward the camera with its "up" pointing screen-up.
        Quaternion meshFrame = Quaternion.LookRotation(normal, up);           // local: forward=normal
        Quaternion target = Quaternion.LookRotation(-cam.forward, cam.up)   // world: forward = toward camera
                            * Quaternion.AngleAxis(spin, Vector3.forward);
        rot = target * Quaternion.Inverse(meshFrame);

        // Scale so it fills screenFill of the view.
        Vector3 size = LocalMeshSize();
        Vector3 right = Vector3.Cross(up, normal);
        float h = Mathf.Abs(Vector3.Dot(Vector3.Scale(size, homeScale), up.normalized));
        float w = Mathf.Abs(Vector3.Dot(Vector3.Scale(size, homeScale), right.normalized));
        Camera c = cam.GetComponent<Camera>();
        float fov = c != null ? c.fieldOfView : 60f;
        float aspect = c != null ? c.aspect : 16f / 9f;
        float viewH = 2f * holdDistance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        float k = 1f;
        if (h > 0.0001f && w > 0.0001f)
            k = Mathf.Min(viewH * screenFill / h, viewH * aspect * screenFill / w);
        scale = homeScale * k;
    }

    Vector3 LocalMeshSize()
    {
        MeshFilter mf = GetComponentInChildren<MeshFilter>();
        if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.bounds.size;
        return Vector3.one;
    }

    void GetLocalAxes(out Vector3 normal, out Vector3 up)
    {
        Face f = front;
        if (f == Face.Auto) f = GuessFront();
        switch (f)
        {
            case Face.FrontIsPlusZ: normal = Vector3.forward; up = Vector3.up; break;
            case Face.FrontIsPlusY_Plane: normal = Vector3.up; up = Vector3.back; break;
            case Face.FrontIsPlusX: normal = Vector3.right; up = Vector3.up; break;
            case Face.FrontIsMinusX: normal = Vector3.left; up = Vector3.up; break;
            default: normal = Vector3.back; up = Vector3.up; break; // Quad
        }
    }

    Face GuessFront()
    {
        MeshFilter mf = GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return Face.FrontIsMinusZ_Quad;
        Vector3 s = Vector3.Scale(mf.sharedMesh.bounds.size, transform.localScale); // a thin-scaled Cube counts too
        Vector3 avg = Vector3.zero;
        Vector3[] n = mf.sharedMesh.normals;
        for (int i = 0; i < n.Length; i++) avg += n[i];

        if (s.y <= s.x && s.y <= s.z) return Face.FrontIsPlusY_Plane;              // flat like a Plane
        if (s.x <= s.y && s.x <= s.z) return avg.x < -0.01f ? Face.FrontIsMinusX : Face.FrontIsPlusX;
        return avg.z > 0.01f ? Face.FrontIsPlusZ : Face.FrontIsMinusZ_Quad;         // flat like a Quad
    }
}
