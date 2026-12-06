using System;
using UnityEngine;

/// <summary>
/// First person head bob / footstep impact.
///  - Camera dips sharply when each foot hits the ground, then rises smoothly.
///  - Sways left/right and tilts a little (roll) with each step.
///  - Running = faster, bigger bob + a small forward nod on each step.
///  - Landing from a fall = springy dip (bigger the longer you fell).
/// Put this on the Main Camera (child of the Player).
/// </summary>
[DefaultExecutionOrder(100)] // run after PlayerMovement
public class CameraHeadBob : MonoBehaviour
{
    [Header("References")]
    public PlayerMovement player;

    [Header("On / Off")]
    public bool headBobEnabled = true;

    [Header("Walk")]
    [Tooltip("Footsteps per second while walking.")]
    public float walkStepsPerSecond = 1.8f;
    [Tooltip("How far the camera goes down on each step (meters).")]
    public float walkBobHeight = 0.04f;
    [Tooltip("Left/right sway (meters).")]
    public float walkSway = 0.025f;
    [Tooltip("Side tilt in degrees.")]
    public float walkRoll = 0.6f;
    [Tooltip("Forward nod in degrees on each step.")]
    public float walkNod = 0.3f;

    [Header("Run")]
    public float runStepsPerSecond = 2.8f;
    public float runBobHeight = 0.09f;
    public float runSway = 0.05f;
    public float runRoll = 1.4f;
    public float runNod = 1.2f;

    [Header("Smoothing")]
    [Tooltip("How fast the bob fades in/out when you start/stop moving.")]
    public float blendSpeed = 6f;

    [Header("Landing Impact")]
    [Tooltip("Falls slower than this (m/s) don't cause an impact.")]
    public float minLandingSpeed = 3f;
    [Tooltip("How strong the landing dip is per m/s of fall speed.")]
    public float landingStrength = 0.06f;
    public float maxLandingDip = 0.35f;
    public float landingSpringStiffness = 120f;
    public float landingSpringDamping = 14f;
    [Tooltip("Degrees the camera nods down per meter of landing dip.")]
    public float landingNodPerMeter = 25f;

    [Header("Timeline (keyframe these on an Animation Track bound to the Player)")]
    [Tooltip("On = ignore keyboard input and use the Timeline values below.")]
    public bool timelineOverride = false;
    [Tooltip("0 = standing still, 1 = full walking/running bob.")]
    [Range(0f, 1f)] public float timelineMove = 0f;
    [Tooltip("0 = walk bob, 1 = run bob.")]
    [Range(0f, 1f)] public float timelineRun = 0f;
    [Tooltip("Extra random shake for scary moments. 0 = none, 1 = strong. Works in gameplay too.")]
    [Range(0f, 1f)] public float timelineShake = 0f;

    [Header("Shake")]
    [Tooltip("Max position shake (meters) when Timeline Shake = 1.")]
    public float shakePosition = 0.05f;
    [Tooltip("Max rotation shake (degrees) when Timeline Shake = 1.")]
    public float shakeRotation = 2.5f;
    [Tooltip("How fast the shake jitters.")]
    public float shakeFrequency = 20f;

    /// <summary>Fired every time a foot hits the ground. bool = was running. Use it for footstep sounds later.</summary>
    public event Action<bool> Footstep;

    CharacterController controller;
    Vector3 restPosition;
    float phase;
    float moveBlend;
    float runBlend;
    bool wasGrounded = true;
    float airVerticalSpeed;
    float landOffset;
    float landVelocity;

    void Awake()
    {
        if (player == null) player = GetComponentInParent<PlayerMovement>();
        if (player != null) controller = player.GetComponent<CharacterController>();
        restPosition = transform.localPosition;
    }

    void LateUpdate()
    {
        if (player == null || controller == null) return;
        float dt = Time.deltaTime;

        bool grounded = controller.isGrounded;
        Vector3 vel = controller.velocity;
        float horizontalSpeed = new Vector3(vel.x, 0f, vel.z).magnitude;

        // ---- Blend in/out ----
        bool moving;
        bool running;
        float moveTarget;
        float runTarget;
        if (timelineOverride)
        {
            moveTarget = timelineMove;
            runTarget = timelineRun;
            moving = timelineMove > 0.01f;
            running = timelineRun > 0.5f;
        }
        else
        {
            moving = grounded && player.IsMoving && horizontalSpeed > 0.1f;
            running = player.IsRunning;
            moveTarget = moving ? 1f : 0f;
            runTarget = running ? 1f : 0f;
        }
        moveBlend = Mathf.MoveTowards(moveBlend, moveTarget, blendSpeed * dt);
        runBlend = Mathf.MoveTowards(runBlend, runTarget, blendSpeed * dt);

        float stepsPerSecond = Mathf.Lerp(walkStepsPerSecond, runStepsPerSecond, runBlend);
        float bobHeight = Mathf.Lerp(walkBobHeight, runBobHeight, runBlend);
        float sway = Mathf.Lerp(walkSway, runSway, runBlend);
        float roll = Mathf.Lerp(walkRoll, runRoll, runBlend);
        float nod = Mathf.Lerp(walkNod, runNod, runBlend);

        // ---- Step phase (one step = PI) ----
        if (moving)
        {
            int stepBefore = Mathf.FloorToInt(phase / Mathf.PI);
            phase += dt * stepsPerSecond * Mathf.PI;
            int stepAfter = Mathf.FloorToInt(phase / Mathf.PI);
            if (stepAfter != stepBefore) Footstep?.Invoke(running);
            if (phase > Mathf.PI * 1000f) phase -= Mathf.PI * 1000f;
        }

        // |sin| has a sharp corner at each footfall -> feels like an impact.
        float step01 = Mathf.Abs(Mathf.Sin(phase));          // 0 at footfall, 1 mid-step
        float vertical = (step01 - 1f) * bobHeight;           // lowest at footfall
        float side = Mathf.Cos(phase) * sway;                 // left on one foot, right on the other
        float rollAngle = -Mathf.Cos(phase) * roll;
        float nodAngle = (1f - step01) * nod;                 // nod down at footfall

        // ---- Landing impact (spring) ----
        if (!grounded) airVerticalSpeed = vel.y;
        if (grounded && !wasGrounded && -airVerticalSpeed > minLandingSpeed)
        {
            float impact = Mathf.Min(-airVerticalSpeed * landingStrength, maxLandingDip);
            landVelocity -= impact * landingSpringStiffness * 0.15f;
        }
        wasGrounded = grounded;

        landVelocity += (-landingSpringStiffness * landOffset - landingSpringDamping * landVelocity) * dt;
        landOffset += landVelocity * dt;
        landOffset = Mathf.Clamp(landOffset, -maxLandingDip, maxLandingDip);

        // ---- Apply ----
        float weight = headBobEnabled ? moveBlend : 0f;
        float landWeight = headBobEnabled ? 1f : 0f;

        // ---- Random shake (Perlin noise, smooth but jittery) ----
        Vector3 shakePos = Vector3.zero;
        Vector3 shakeRot = Vector3.zero;
        if (timelineShake > 0.001f)
        {
            float t = Time.time * shakeFrequency;
            float s = timelineShake * timelineShake; // feels more natural than linear
            shakePos = new Vector3(Noise(t, 0f), Noise(t, 10f), 0f) * shakePosition * s;
            shakeRot = new Vector3(Noise(t, 20f), Noise(t, 30f), Noise(t, 40f)) * shakeRotation * s;
        }

        Vector3 offset = new Vector3(side * weight, vertical * weight + landOffset * landWeight, 0f) + shakePos;
        transform.localPosition = restPosition + offset;

        float pitchOffset = nodAngle * weight - landOffset * landingNodPerMeter * landWeight;
        transform.localRotation = Quaternion.Euler(
            player.Pitch + pitchOffset + shakeRot.x,
            shakeRot.y,
            rollAngle * weight + shakeRot.z);
    }

    /// <summary>Where the camera would be without any bob/shake (world space). Used for aiming.</summary>
    public Vector3 RestWorldPosition =>
        transform.parent != null ? transform.parent.TransformPoint(restPosition) : restPosition;

    /// <summary>Camera rotation without bob nod/roll/shake (world space): only the player's look.</summary>
    public Quaternion RestWorldRotation
    {
        get
        {
            Quaternion local = Quaternion.Euler(player != null ? player.Pitch : 0f, 0f, 0f);
            return transform.parent != null ? transform.parent.rotation * local : local;
        }
    }

    /// <summary>Perlin noise in the range -1..1.</summary>
    static float Noise(float t, float seed)
    {
        return Mathf.PerlinNoise(t, seed) * 2f - 1f;
    }

    /// <summary>
    /// Balikin kamera ke posisi diam dan hapus semua sisa state bob.
    /// Dipanggil PauseController sebelum CameraHeadBob di-disable.
    /// </summary>
    public void ResetToRest()
    {
        transform.localPosition = restPosition;
        if (player != null)
            transform.localRotation = Quaternion.Euler(player.Pitch, 0f, 0f);

        landOffset = 0f;
        landVelocity = 0f;
        phase = 0f;
        moveBlend = 0f;
        runBlend = 0f;
        wasGrounded = true;
        airVerticalSpeed = 0f;
    }
}