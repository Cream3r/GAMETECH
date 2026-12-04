using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Monster brain.
///  Patrol      - walks between waypoints (walk animation).
///  Investigate - heard a noise: walks to it, looks around, goes back to patrol.
///  Chase       - sees the player (light or dark doesn't matter): runs after them (run animation).
///                If it loses sight it runs to the last place it saw the player, looks around, then patrols.
///  Frozen      - a flashlight is on it: it can't move at all.
///                When the light leaves: sees player -> Chase, otherwise -> Patrol.
/// Needs a NavMeshAgent and a baked NavMesh on the maze.
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class MonsterAI : MonoBehaviour
{
    public enum State { Patrol, Investigate, Chase, Frozen }

    [Header("References")]
    [Tooltip("The Player (the object with PlayerMovement / CharacterController).")]
    public Transform player;
    public Animator animator;
    [Tooltip("Optional. Where the monster sees from. If empty, uses the top of the NavMeshAgent.")]
    public Transform eyes;

    [Header("Patrol")]
    public Transform[] waypoints;
    [Tooltip("Off = go through waypoints in order. On = pick a random one each time.")]
    public bool randomOrder = false;
    public float waitAtWaypoint = 2f;

    [Header("Speed")]
    public float walkSpeed = 1.5f;
    public float runSpeed = 4.5f;

    [Header("Vision (works in the dark too)")]
    public float viewDistance = 20f;
    [Range(1f, 360f)] public float viewAngle = 120f;
    [Tooltip("Layers that block vision (walls). Leave on Everything if unsure.")]
    public LayerMask visionBlockingLayers = ~0;

    [Header("Hearing")]
    [Tooltip("1 = normal. 2 = hears noises from twice as far.")]
    public float hearingMultiplier = 1f;

    [Header("Investigate")]
    [Tooltip("How long it looks around after reaching a noise / last seen position.")]
    public float lookAroundTime = 3f;
    public float lookAroundTurnSpeed = 90f;

    [Header("Frozen")]
    [Tooltip("On = the animation pauses mid-pose while lit. Off = it plays idle.")]
    public bool pauseAnimationWhenFrozen = true;

    [Header("Animator")]
    [Tooltip("Float parameter: 0 = idle, 0.5 = walk, 1 = run.")]
    public string speedParameter = "Speed";

    public enum RunAnimation { KevinRun, FastRun, InjuredRun }

    [Header("Run Animation (can change during Play mode)")]
    public RunAnimation runAnimation = RunAnimation.KevinRun;
    [Tooltip("The run clip inside the Animator Controller (Kevin Iglesias HumanM@Run01_Forward). This is the one that gets replaced.")]
    public AnimationClip kevinRunClip;
    public AnimationClip fastRunClip;
    public AnimationClip injuredRunClip;
    [Tooltip("Stops the AI and plays the run animation on the spot, so you can compare the run animations.")]
    public bool previewRunInPlace = false;

    [Header("Debug")]
    [SerializeField] State state = State.Patrol;
    public State CurrentState => state;

    NavMeshAgent agent;
    CharacterController playerController;
    int waypointIndex;
    float waitTimer;
    float lookTimer;
    bool arrivedAtTarget;
    Vector3 targetPosition;
    float chaseRepathTimer;
    AnimatorOverrideController overrideController;
    RunAnimation appliedRunAnimation;
    bool wasPreviewing;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null) animator.applyRootMotion = false;
        if (player != null) playerController = player.GetComponent<CharacterController>();
        SetupRunOverride();
    }

    // ---------------- Run animation swap ----------------

    void SetupRunOverride()
    {
        if (animator == null || animator.runtimeAnimatorController == null || kevinRunClip == null) return;
        overrideController = new AnimatorOverrideController(animator.runtimeAnimatorController);
        animator.runtimeAnimatorController = overrideController;
        ApplyRunAnimation();
    }

    void ApplyRunAnimation()
    {
        appliedRunAnimation = runAnimation;
        if (overrideController == null) return;

        AnimationClip clip = kevinRunClip;
        if (runAnimation == RunAnimation.FastRun && fastRunClip != null) clip = fastRunClip;
        if (runAnimation == RunAnimation.InjuredRun && injuredRunClip != null) clip = injuredRunClip;
        overrideController[kevinRunClip] = clip;
    }

    bool UpdatePreview()
    {
        if (previewRunInPlace)
        {
            wasPreviewing = true;
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
            if (animator != null)
            {
                animator.speed = 1f;
                animator.SetFloat(speedParameter, 1f);
            }
            return true;
        }
        if (wasPreviewing)
        {
            wasPreviewing = false;
            agent.isStopped = false;
            StartPatrol(true);
        }
        return false;
    }

    void OnEnable() => NoiseSystem.NoiseMade += OnNoise;
    void OnDisable() => NoiseSystem.NoiseMade -= OnNoise;

    void Start()
    {
        StartPatrol(false);
    }

    void Update()
    {
        if (runAnimation != appliedRunAnimation) ApplyRunAnimation();
        if (UpdatePreview()) return;

        // 1. Flashlight on me? -> can't move.
        if (IsLitByFlashlight())
        {
            if (state != State.Frozen) EnterFrozen();
            return;
        }

        bool seesPlayer = CanSeePlayer();

        // 2. Light just left me.
        if (state == State.Frozen)
        {
            ExitFrozen();
            if (seesPlayer) StartChase();
            else StartPatrol(true);
        }

        // 3. Spotted the player -> chase.
        if (seesPlayer && state != State.Chase) StartChase();

        switch (state)
        {
            case State.Patrol: UpdatePatrol(); break;
            case State.Investigate: UpdateInvestigate(); break;
            case State.Chase: UpdateChase(seesPlayer); break;
        }

        UpdateAnimator();
    }

    // ---------------- States ----------------

    void StartPatrol(bool resume)
    {
        state = State.Patrol;
        agent.speed = walkSpeed;
        waitTimer = 0f;
        if (waypoints == null || waypoints.Length == 0) { agent.ResetPath(); return; }
        if (!resume && randomOrder) waypointIndex = Random.Range(0, waypoints.Length);
        GoToWaypoint();
    }

    void GoToWaypoint()
    {
        Transform wp = waypoints[waypointIndex];
        if (wp != null) agent.SetDestination(wp.position);
    }

    void UpdatePatrol()
    {
        if (waypoints == null || waypoints.Length == 0) return;
        if (!ReachedDestination()) return;

        waitTimer += Time.deltaTime;
        if (waitTimer < waitAtWaypoint) return;

        waitTimer = 0f;
        if (randomOrder && waypoints.Length > 1)
        {
            int next;
            do { next = Random.Range(0, waypoints.Length); } while (next == waypointIndex);
            waypointIndex = next;
        }
        else
        {
            waypointIndex = (waypointIndex + 1) % waypoints.Length;
        }
        GoToWaypoint();
    }

    void StartInvestigate(Vector3 position, float speed)
    {
        state = State.Investigate;
        agent.speed = speed;
        targetPosition = position;
        arrivedAtTarget = false;
        lookTimer = 0f;
        agent.SetDestination(position);
    }

    void UpdateInvestigate()
    {
        if (!arrivedAtTarget)
        {
            if (ReachedDestination()) arrivedAtTarget = true;
            return;
        }

        // Look around.
        transform.Rotate(0f, lookAroundTurnSpeed * Time.deltaTime, 0f);
        lookTimer += Time.deltaTime;
        if (lookTimer >= lookAroundTime) StartPatrol(true);
    }

    void StartChase()
    {
        state = State.Chase;
        agent.speed = runSpeed;
        chaseRepathTimer = 0f;
    }

    void UpdateChase(bool seesPlayer)
    {
        if (seesPlayer)
        {
            targetPosition = player.position;
            chaseRepathTimer -= Time.deltaTime;
            if (chaseRepathTimer <= 0f)
            {
                chaseRepathTimer = 0.15f;
                agent.SetDestination(targetPosition);
            }
        }
        else
        {
            // Lost sight: run to last seen position, then look around there.
            StartInvestigate(targetPosition, runSpeed);
        }
    }

    void EnterFrozen()
    {
        state = State.Frozen;
        agent.isStopped = true;
        agent.velocity = Vector3.zero;
        if (animator != null)
        {
            if (pauseAnimationWhenFrozen) animator.speed = 0f;
            else animator.SetFloat(speedParameter, 0f);
        }
    }

    void ExitFrozen()
    {
        agent.isStopped = false;
        if (animator != null) animator.speed = 1f;
    }

    // ---------------- Senses ----------------

    void OnNoise(Vector3 position, float radius)
    {
        if (state == State.Frozen) return;
        if (Vector3.Distance(transform.position, position) > radius * hearingMultiplier) return;

        if (state == State.Chase)
        {
            targetPosition = position; // keeps chasing towards the sound
            return;
        }
        // Investigate (also updates the target if it hears a newer noise).
        StartInvestigate(position, walkSpeed);
    }

    Vector3 EyePosition => eyes != null ? eyes.position : transform.position + Vector3.up * agent.height * 0.9f;

    bool CanSeePlayer()
    {
        if (player == null) return false;

        Vector3 eye = EyePosition;
        foreach (Vector3 p in PlayerPoints())
        {
            Vector3 toPlayer = p - eye;
            if (toPlayer.magnitude > viewDistance) continue;

            Vector3 flat = new Vector3(toPlayer.x, 0f, toPlayer.z);
            if (Vector3.Angle(transform.forward, flat) > viewAngle * 0.5f) continue;

            if (LineOfSight.IsClear(eye, p, transform, player, visionBlockingLayers)) return true;
        }
        return false;
    }

    Vector3[] playerPoints = new Vector3[2];
    Vector3[] PlayerPoints()
    {
        if (playerController != null)
        {
            Bounds b = playerController.bounds;
            playerPoints[0] = b.center;
            playerPoints[1] = b.center + Vector3.up * b.extents.y * 0.8f;
        }
        else
        {
            playerPoints[0] = player.position;
            playerPoints[1] = player.position + Vector3.up;
        }
        return playerPoints;
    }

    bool IsLitByFlashlight()
    {
        Vector3 body = transform.position + Vector3.up * agent.height * 0.5f;
        Vector3 head = transform.position + Vector3.up * agent.height * 0.9f;
        foreach (Flashlight f in Flashlight.All)
        {
            if (f.IsIlluminating(body, transform) || f.IsIlluminating(head, transform)) return true;
        }
        return false;
    }

    // ---------------- Helpers ----------------

    bool ReachedDestination()
    {
        if (agent.pathPending) return false;
        return agent.remainingDistance <= agent.stoppingDistance + 0.2f;
    }

    void UpdateAnimator()
    {
        if (animator == null) return;
        float v = agent.velocity.magnitude;
        float value;
        if (v <= walkSpeed) value = walkSpeed > 0f ? 0.5f * (v / walkSpeed) : 0f;
        else value = 0.5f + 0.5f * Mathf.Clamp01((v - walkSpeed) / Mathf.Max(0.01f, runSpeed - walkSpeed));
        animator.SetFloat(speedParameter, value, 0.1f, Time.deltaTime);
    }

    void OnDrawGizmosSelected()
    {
        float h = GetComponent<NavMeshAgent>() != null ? GetComponent<NavMeshAgent>().height : 2f;
        Vector3 eye = eyes != null ? eyes.position : transform.position + Vector3.up * h * 0.9f;

        Gizmos.color = Color.red;
        Vector3 left = Quaternion.Euler(0, -viewAngle * 0.5f, 0) * transform.forward;
        Vector3 right = Quaternion.Euler(0, viewAngle * 0.5f, 0) * transform.forward;
        Gizmos.DrawLine(eye, eye + left * viewDistance);
        Gizmos.DrawLine(eye, eye + right * viewDistance);

        if (waypoints != null)
        {
            Gizmos.color = Color.cyan;
            for (int i = 0; i < waypoints.Length; i++)
            {
                if (waypoints[i] == null) continue;
                Gizmos.DrawSphere(waypoints[i].position, 0.25f);
                Transform next = waypoints[(i + 1) % waypoints.Length];
                if (!randomOrder && next != null) Gizmos.DrawLine(waypoints[i].position, next.position);
            }
        }
    }
}
