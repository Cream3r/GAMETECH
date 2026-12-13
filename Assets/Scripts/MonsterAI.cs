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

    /// <summary>Set by FuzzyDirector: chance (0..1) to pick the waypoint closest to the player as the next one.</summary>
    public float NearPlayerNodeChance { get; set; }

    [Header("Hunting (meet the player more often)")]
    [Tooltip("0 = waypoints picked fully at random. 1 = strongly prefers waypoints close to the player.")]
    [Range(0f, 1f)] public float playerBias = 0.7f;
    [Tooltip("Distance (m) over which the preference fades. Smaller = only waypoints really close to the player get picked.")]
    public float biasFalloff = 30f;
    [Tooltip("If the monster hasn't seen the player for this many seconds, it walks straight to the waypoint closest to the player. 0 = off.")]
    public float huntAfterSeconds = 40f;

    [Header("Catch / Jumpscare")]
    [Tooltip("While chasing, getting this close to the player triggers the jumpscare (MonsterJumpscare component).")]
    public float catchDistance = 1.6f;

    /// <summary>Fired when the monster starts chasing the player (used for the scream sound).</summary>
    public event System.Action ChaseStarted;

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

    [Header("Responsiveness (stops state flickering)")]
    [Tooltip("After losing sight, keep chasing the player's real position this many seconds before giving up and going to the last seen spot.")]
    public float loseSightGraceTime = 2f;
    [Tooltip("While investigating, ignore new noises for this many seconds (footsteps make a noise every 0.3s).")]
    public float noiseReactCooldown = 1f;
    [Tooltip("Only repath if the new destination is at least this far from the current one.")]
    public float minDestinationChange = 0.75f;
    [Tooltip("Turn speed (degrees/sec) when walking.")]
    public float walkTurnSpeed = 300f;
    [Tooltip("Turn speed (degrees/sec) when chasing.")]
    public float chaseTurnSpeed = 720f;
    [Tooltip("How fast it speeds up / slows down / changes direction.")]
    public float acceleration = 25f;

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
    public bool IsFrozen => state == State.Frozen;
    public NavMeshAgent Agent => agent;
    /// <summary>
    /// Time.time of the last frame this monster really saw the player, or of its last FuzzyDirector ambush.
    /// Unlike lastEncounterTime it is NOT reset by the hunting logic, so FuzzyDirector can use it.
    /// </summary>
    public float LastSawPlayerTime { get; private set; }
    /// <summary>True once this monster has seen the player at least once.</summary>
    public bool HasSeenPlayer { get; private set; }

    NavMeshAgent agent;
    CharacterController playerController;
    int waypointIndex;
    float waitTimer;
    float lookTimer;
    bool arrivedAtTarget;
    Vector3 targetPosition;
    float chaseRepathTimer;
    float lastSeenTime = -999f;
    float lastNoiseTime = -999f;
    float lastEncounterTime;
    AnimatorOverrideController overrideController;
    RunAnimation appliedRunAnimation;
    bool wasPreviewing;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        agent.updateRotation = false; // we turn the monster ourselves (faster, per state)
        agent.acceleration = acceleration;
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null) animator.applyRootMotion = false;
        if (player == null)
        {
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null) player = pm.transform;
        }
        if (player != null) playerController = player.GetComponent<CharacterController>();
        lastEncounterTime = Time.time;
        LastSawPlayerTime = Time.time;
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
        agent.acceleration = acceleration; // so you can tweak it in Play mode
        if (UpdatePreview()) return;

        // 1. Flashlight on me? -> can't move.
        if (IsLitByFlashlight())
        {
            if (state != State.Frozen) EnterFrozen();
            // Being lit by the player within view range counts as the first encounter (FuzzyDirector waits
            // for it), so a player can't delay it by always lighting monsters first. Only the first time:
            // keeping the light on later does NOT reset "Waktu Sejak Ancaman".
            if (!HasSeenPlayer && PlayerInViewRange())
            {
                HasSeenPlayer = true;
                LastSawPlayerTime = Time.time;
            }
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
        if (seesPlayer) { lastEncounterTime = Time.time; LastSawPlayerTime = Time.time; HasSeenPlayer = true; }
        if (seesPlayer && state != State.Chase) StartChase();

        switch (state)
        {
            case State.Patrol: UpdatePatrol(); break;
            case State.Investigate: UpdateInvestigate(); break;
            case State.Chase: UpdateChase(seesPlayer); break;
        }

        UpdateRotation(seesPlayer);
        UpdateAnimator();

        // 4. Caught the player -> jumpscare.
        if (state == State.Chase && seesPlayer && player != null)
        {
            Vector3 d = player.position - transform.position;
            d.y = 0f;
            if (d.magnitude <= catchDistance)
            {
                MonsterJumpscare js = GetComponent<MonsterJumpscare>();
                if (js != null) js.Trigger();
            }
        }
    }

    void UpdateRotation(bool seesPlayer)
    {
        if (state == State.Frozen) return;
        if (state == State.Investigate && arrivedAtTarget) return; // look-around turns by itself

        Vector3 dir = agent.desiredVelocity;
        // Close to a visible player: face them directly.
        if (state == State.Chase && seesPlayer && player != null &&
            Vector3.Distance(transform.position, player.position) < 3f)
            dir = player.position - transform.position;

        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) return;

        float turnSpeed = state == State.Chase ? chaseTurnSpeed : walkTurnSpeed;
        Quaternion target = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);
    }

    void SetDestinationIfChanged(Vector3 position)
    {
        if (!agent.hasPath && !agent.pathPending ||
            (agent.destination - position).sqrMagnitude > minDestinationChange * minDestinationChange)
            agent.SetDestination(position);
    }

    // ---------------- States ----------------

    void StartPatrol(bool resume)
    {
        state = State.Patrol;
        agent.speed = walkSpeed;
        waitTimer = 0f;
        if (waypoints == null || waypoints.Length == 0) { agent.ResetPath(); return; }
        if (!resume && randomOrder) waypointIndex = PickWeightedWaypoint();
        GoToWaypoint();
    }

    /// <summary>
    /// Random waypoint, but waypoints near the player are more likely (playerBias).
    /// Weight = exp(-distanceToPlayer / biasFalloff * playerBias * 3).
    /// </summary>
    int PickWeightedWaypoint()
    {
        int count = waypoints.Length;
        if (count == 1) return 0;
        if (player == null || playerBias <= 0f) return RandomOtherThan(waypointIndex);

        float total = 0f;
        float[] weights = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (i == waypointIndex || waypoints[i] == null) continue;
            // Skip the spot the monster is already standing on.
            if ((waypoints[i].position - transform.position).sqrMagnitude < 4f) continue;
            float d = Vector3.Distance(waypoints[i].position, player.position);
            weights[i] = Mathf.Exp(-d / Mathf.Max(1f, biasFalloff) * playerBias * 3f) + 0.0001f;
            total += weights[i];
        }
        if (total <= 0f) return RandomOtherThan(waypointIndex);

        float r = Random.value * total;
        for (int i = 0; i < count; i++)
        {
            r -= weights[i];
            if (weights[i] > 0f && r <= 0f) return i;
        }
        return RandomOtherThan(waypointIndex);
    }

    int RandomOtherThan(int current)
    {
        int next;
        do { next = Random.Range(0, waypoints.Length); } while (next == current && waypoints.Length > 1);
        return next;
    }

    int ClosestWaypointToPlayer()
    {
        int best = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i < waypoints.Length; i++)
        {
            if (waypoints[i] == null) continue;
            float d = (waypoints[i].position - player.position).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    void GoToWaypoint()
    {
        Transform wp = waypoints[waypointIndex];
        if (wp != null) agent.SetDestination(wp.position);
    }

    void UpdatePatrol()
    {
        if (waypoints == null || waypoints.Length == 0) return;

        // Haven't met the player for a while -> head straight for them.
        if (huntAfterSeconds > 0f && player != null && Time.time - lastEncounterTime > huntAfterSeconds)
        {
            lastEncounterTime = Time.time;
            waitTimer = 0f;
            waypointIndex = ClosestWaypointToPlayer();
            GoToWaypoint();
            return;
        }

        if (!ReachedDestination()) return;

        waitTimer += Time.deltaTime;
        if (waitTimer < waitAtWaypoint) return;

        waitTimer = 0f;
        if (player != null && NearPlayerNodeChance > 0f && Random.value < NearPlayerNodeChance)
        {
            waypointIndex = ClosestWaypointToPlayer();
        }
        else if (randomOrder && waypoints.Length > 1)
        {
            waypointIndex = PickWeightedWaypoint();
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
        lastSeenTime = Time.time;
        if (state == State.Chase) return;
        state = State.Chase;
        agent.speed = runSpeed;
        chaseRepathTimer = 0f;
        ChaseStarted?.Invoke();
    }

    /// <summary>
    /// Used by FuzzyDirector: teleport to a spot (on the NavMesh, out of the player's view)
    /// and start chasing the player right away. Returns false if the warp failed.
    /// </summary>
    public bool Ambush(Vector3 position)
    {
        if (!enabled || player == null) return false;
        if (state == State.Frozen) ExitFrozen();
        if (!agent.Warp(position)) return false;

        agent.ResetPath();
        agent.isStopped = false;
        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toPlayer);

        lastEncounterTime = Time.time;
        // An ambush counts as a threat: resets FuzzyDirector's "Waktu Sejak Ancaman",
        // so it can't ambush again right after the cooldown if this monster never sees the player.
        LastSawPlayerTime = Time.time;
        if (state == State.Chase) state = State.Patrol; // so StartChase runs fully (speed, scream)
        StartChase();
        targetPosition = player.position;
        agent.SetDestination(targetPosition);
        return true;
    }

    /// <summary>Stops all movement and turns the AI off (used by the jumpscare).</summary>
    public void StopAI()
    {
        if (agent != null && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }
        if (animator != null) animator.speed = 1f;
        enabled = false;
    }

    void UpdateChase(bool seesPlayer)
    {
        if (seesPlayer) lastSeenTime = Time.time;

        // Short memory: keeps chasing for a moment after losing sight (corners, view edge),
        // so it doesn't flip Chase -> Investigate -> Chase every frame.
        if (Time.time - lastSeenTime <= loseSightGraceTime)
        {
            targetPosition = player.position;
            chaseRepathTimer -= Time.deltaTime;
            if (chaseRepathTimer <= 0f)
            {
                chaseRepathTimer = 0.2f;
                SetDestinationIfChanged(targetPosition);
            }
        }
        else
        {
            // Really lost them: run to last known position, then look around there.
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
            // Hearing the player while chasing counts as still tracking them.
            lastSeenTime = Time.time;
            return;
        }

        if (state == State.Investigate)
        {
            // Footsteps come every 0.3s: don't restart on every one.
            if (Time.time - lastNoiseTime < noiseReactCooldown) return;
            lastNoiseTime = Time.time;
            targetPosition = position;
            if (arrivedAtTarget && Vector3.Distance(transform.position, position) > minDestinationChange)
            {
                arrivedAtTarget = false; // stop looking around, go to the new sound
                lookTimer = 0f;
            }
            SetDestinationIfChanged(position);
            return;
        }

        // Patrol -> investigate.
        lastNoiseTime = Time.time;
        StartInvestigate(position, walkSpeed);
    }

    Vector3 EyePosition => eyes != null ? eyes.position : transform.position + Vector3.up * agent.height * 0.9f;

    /// <summary>Player within viewDistance and not behind a wall (view angle ignored: used while lit).</summary>
    bool PlayerInViewRange()
    {
        if (player == null) return false;
        Vector3 eye = EyePosition;
        foreach (Vector3 p in PlayerPoints())
        {
            if ((p - eye).magnitude > viewDistance) continue;
            if (LineOfSight.IsClear(eye, p, transform, player, visionBlockingLayers)) return true;
        }
        return false;
    }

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
