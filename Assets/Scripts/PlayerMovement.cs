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
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void Update()
    {
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (kb == null || mouse == null) return;

        // ---- Look ----
        Vector2 look = mouse.delta.ReadValue() * mouseSensitivity;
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
