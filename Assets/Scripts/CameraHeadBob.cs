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
        bool moving = grounded && player.IsMoving && horizontalSpeed > 0.1f;
        moveBlend = Mathf.MoveTowards(moveBlend, moving ? 1f : 0f, blendSpeed * dt);
        runBlend = Mathf.MoveTowards(runBlend, player.IsRunning ? 1f : 0f, blendSpeed * dt);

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
            if (stepAfter != stepBefore) Footstep?.Invoke(player.IsRunning);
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

        Vector3 offset = new Vector3(side * weight, vertical * weight + landOffset * landWeight, 0f);
        transform.localPosition = restPosition + offset;

        float pitchOffset = nodAngle * weight - landOffset * landingNodPerMeter * landWeight;
        transform.localRotation = Quaternion.Euler(player.Pitch + pitchOffset, 0f, rollAngle * weight);
    }
}
