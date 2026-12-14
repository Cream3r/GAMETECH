using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// First person movement. WASD move, mouse look, hold Left Shift to run.
/// Walking makes a small noise, running makes a big noise (monster can hear it).
/// Put this on the Player. The Main Camera must be a child of the Player.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The Main Camera (child of the Player).")]
    public Transform cameraTransform;

    [Header("Speed")]
    public float walkSpeed = 2.5f;
    public float runSpeed = 5.5f;
    public float gravity = -20f;

    [Header("Mouse Look")]
    public float mouseSensitivity = 0.1f;
    public float maxLookAngle = 85f;

    [Header("Mouse Look - anti putar sendiri")]
    [Tooltip("Jumlah frame yang diabaikan setiap kali mouse baru dikunci lagi (setelah pause, Alt+Tab, klik ke game).")]
    public int ignoreFramesAfterLock = 3;
    [Tooltip("Gerakan mouse dalam 1 frame (pixel) di atas angka ini dicurigai lonjakan salah (bug browser/lag).")]
    public float spikeMinPixels = 250f;
    [Tooltip("Lonjakan dibuang hanya kalau juga sekian kali lebih besar dari frame sebelumnya. Gerakan cepat yang wajar naik pelan-pelan, jadi tidak ikut dibuang.")]
    public float spikeRatio = 4f;
    [Tooltip("Tulis di Console setiap kali ada lonjakan yang dibuang.")]
    public bool logSpikes = false;

    [Header("Noise (how far the monster can hear you)")]
    public float walkNoiseRadius = 3f;
    public float runNoiseRadius = 15f;
    [Tooltip("Seconds between noise 'pulses' while moving (like footsteps).")]
    public float noiseInterval = 0.3f;

    public bool IsRunning { get; private set; }
    public bool IsMoving { get; private set; }
    /// <summary>Current up/down look angle of the camera (used by CameraHeadBob).</summary>
    public float Pitch => pitch;

    CharacterController controller;
    bool wasLocked;
    int skipFrames;
    float lastDeltaSize;
    float pitch;
    float verticalVelocity;
    float noiseTimer;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        if (cameraTransform == null)
        {
            Camera cam = GetComponentInChildren<Camera>();
            if (cam != null) cameraTransform = cam.transform;
        }
    }

    void Start()
    {
        // Pakai sensitivitas dari menu Settings kalau pemain pernah mengubahnya.
        if (SettingsController.AdaSensitivitas) mouseSensitivity = SettingsController.Sensitivitas;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    /// <summary>
    /// Mouse movement of this frame, without the wrong jumps that make the camera spin by itself:
    /// nothing while the cursor isn't locked or the game window isn't focused, nothing for a few frames
    /// right after the cursor gets locked again, and single-frame spikes are thrown away.
    /// </summary>
    // Script was off (pause, paper, cutscene): treat the next locked frame as "just locked again".
    void OnEnable()
    {
        wasLocked = false;
        lastDeltaSize = 0f;
    }

    Vector2 FilteredMouseDelta(Mouse mouse)
    {
        Vector2 delta = mouse.delta.ReadValue();

        bool locked = Cursor.lockState == CursorLockMode.Locked && Application.isFocused;
        if (!locked)
        {
            wasLocked = false;
            lastDeltaSize = 0f;
            return Vector2.zero;
        }
        if (!wasLocked)
        {
            wasLocked = true;
            skipFrames = ignoreFramesAfterLock;
        }
        if (skipFrames > 0)
        {
            skipFrames--;
            lastDeltaSize = 0f;
            return Vector2.zero;
        }

        float size = delta.magnitude;
        if (size > spikeMinPixels && size > lastDeltaSize * spikeRatio + 20f)
        {
            if (logSpikes) Debug.Log($"[PlayerMovement] Lonjakan mouse dibuang: {size:0} px (frame sebelumnya {lastDeltaSize:0} px)");
            lastDeltaSize = size * 0.25f; // a real fast flick continues next frame and then passes
            return Vector2.zero;
        }
        lastDeltaSize = size;
        return delta;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (kb == null || mouse == null) return;

        // ---- Look ----
        Vector2 look = FilteredMouseDelta(mouse) * mouseSensitivity;
        transform.Rotate(0f, look.x, 0f);
        pitch = Mathf.Clamp(pitch - look.y, -maxLookAngle, maxLookAngle);
        if (cameraTransform != null)
            cameraTransform.localRotation = Quaternion.Euler(pitch, 0f, 0f);

        // ---- Move ----
        Vector2 input = Vector2.zero;
        if (kb.wKey.isPressed) input.y += 1;
        if (kb.sKey.isPressed) input.y -= 1;
        if (kb.dKey.isPressed) input.x += 1;
        if (kb.aKey.isPressed) input.x -= 1;
        input = Vector2.ClampMagnitude(input, 1f);

        IsMoving = input.sqrMagnitude > 0.01f;
        IsRunning = IsMoving && kb.leftShiftKey.isPressed;
        float speed = IsRunning ? runSpeed : walkSpeed;

        Vector3 move = (transform.right * input.x + transform.forward * input.y) * speed;

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;
        move.y = verticalVelocity;

        controller.Move(move * Time.deltaTime);

        // ---- Noise ----
        if (IsMoving && controller.isGrounded)
        {
            noiseTimer -= Time.deltaTime;
            if (noiseTimer <= 0f)
            {
                noiseTimer = noiseInterval;
                NoiseSystem.MakeNoise(transform.position, IsRunning ? runNoiseRadius : walkNoiseRadius);
            }
        }
        else
        {
            noiseTimer = 0f;
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 1f, 0f, 0.4f);
        Gizmos.DrawWireSphere(transform.position, walkNoiseRadius);
        Gizmos.color = new Color(1f, 0.4f, 0f, 0.4f);
        Gizmos.DrawWireSphere(transform.position, runNoiseRadius);
    }
}
