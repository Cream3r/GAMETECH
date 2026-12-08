using System.Collections.Generic;
using Fuzzy;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// Dynamic difficulty with Fuzzy Mamdani.
///
/// Problem: experienced players walk the last part of the maze BACKWARDS, keeping the flashlight
/// on the monster behind them (a lit monster is frozen) and navigating with the minimap.
///
/// Inputs (crisp -> fuzzy):
///  1. Rasio Belakang (0..1): share of the last few seconds the player was moving while the camera
///     faced against the movement direction.            Sets: Rendah, Sedang, Tinggi
///  2. Waktu Sejak Ancaman (s): seconds since any monster last saw the player (an ambush also counts).
///                                                       Sets: Baru, Sedang, Lama
///  3. Progres (0..1): how far the player is ahead of ALL monsters on the way to the exit.
///     lead = min over monsters of (monster route length to exit - player route length to exit), in m.
///     Progres = clamp01(lead / progressFullLead). 0 = a monster is still ahead (or level).
///                                                       Sets: Rendah, Sedang, Tinggi
/// Output:
///     Tingkat Ancaman (0..100).                         Sets: Rendah, Sedang, Tinggi, Sangat Tinggi
///
/// What the output does:
///  - below cueThreshold      : nothing.
///  - cueThreshold..ambush    : a monster sound (nearLoop) plays from a point ahead of the player.
///  - above ambushThreshold   : chance that the monster furthest from the player (not lit, not chasing)
///                              is moved to a hidden spot ahead of the player and starts chasing.
///
/// Press F3 to show / hide the debug overlay (also works in builds).
/// </summary>
public class FuzzyDirector : MonoBehaviour
{
    [Header("References (filled automatically if empty)")]
    public PlayerMovement player;
    public Camera playerCamera;
    [Tooltip("The exit. Spawn spots are picked along the NavMesh route from the player to here.")]
    public Transform exit;
    public MonsterAI[] monsters;

    [Header("Input 1 - Rasio Belakang")]
    [Tooltip("Length of the sliding window (seconds).")]
    public float windowSeconds = 8f;
    [Tooltip("Samples per second in the window.")]
    public int samplesPerSecond = 10;
    [Tooltip("dot(camera forward, move direction) below this = walking backwards. -0.3 is about > 107 degrees.")]
    [Range(-1f, 0f)] public float backwardDot = -0.3f;
    [Tooltip("Player must move faster than this (m/s) for a sample to count as walking backwards.")]
    public float minMoveSpeed = 0.5f;

    [Header("Input 3 - Progres (ahead of both monsters, via NavMesh route to the exit)")]
    [Tooltip("Lead (m) over the monster closest to the exit at which Progres reaches 1.")]
    public float progressFullLead = 30f;
    [Tooltip("A route that stops this close (m) to the exit collider counts as reaching the exit (the Finish box blocks the baked NavMesh).")]
    public float exitReachTolerance = 3f;

    [Header("Evaluation")]
    [Tooltip("Seconds between fuzzy evaluations.")]
    public float evaluateInterval = 0.5f;

    [Header("Output -> actions")]
    [Range(0f, 100f)] public float cueThreshold = 40f;
    [Range(0f, 100f)] public float ambushThreshold = 70f;
    [Tooltip("Seconds between two cue sounds.")]
    public float cueCooldown = 12f;
    [Tooltip("Seconds between two ambush rolls while the threat is above the threshold.")]
    public float ambushCheckInterval = 2f;
    [Tooltip("Chance per roll = threat / 100 * this.")]
    [Range(0f, 1f)] public float ambushChanceScale = 0.35f;
    [Tooltip("Seconds after an ambush before another one can happen.")]
    public float ambushCooldown = 30f;

    [Header("Spawn spot (always on the NavMesh route to the exit)")]
    [Tooltip("Spots are looked for this far ahead of the player (meters along the route to the exit).")]
    public float minAheadDistance = 8f;
    public float maxAheadDistance = 15f;
    [Tooltip("The walking path from the spot to the player must be at least this long (no instant catch).")]
    public float minPathToPlayer = 6f;
    [Tooltip("Heading check: the player's movement is compared with the direction to the route point this many meters ahead. Ambush only if moving towards the exit.")]
    public float routeLookahead = 5f;
    [Tooltip("Layers that block the player's view of the spot (walls).")]
    public LayerMask viewBlockingLayers = ~0;

    [Header("Cue sound (uses a monster's MonsterAudio.nearLoop)")]
    [Range(0f, 1f)] public float cueVolume = 0.9f;
    public float cueDuration = 2.5f;
    public float cueMaxDistance = 25f;

    [Header("Debug")]
    public bool showOverlay = false;
    public bool logToConsole = true;

    // ---- runtime ----
    public float BackwardRatio { get; private set; }
    public float TimeSinceThreat { get; private set; }
    public float Progress { get; private set; }
    /// <summary>Meters the player is ahead of the monster closest to the exit (negative = a monster is ahead).</summary>
    public float Lead { get; private set; }
    public float Threat { get; private set; }

    MamdaniSystem fis;
    FuzzyVariable inRatio, inTime, inProgress, outThreat;
    CharacterController playerController;

    bool[] samples;
    int sampleIndex, sampleCount;
    float sampleTimer, evalTimer, ambushTimer;
    float lastCueTime = -999f, lastAmbushTime = -999f;
    string lastAction = "-";

    AudioSource cueSource;
    float cueStopTime;

    // ---------------- Setup ----------------

    void Awake()
    {
        BuildFuzzySystem();

        if (player == null) player = FindFirstObjectByType<PlayerMovement>();
        if (player != null)
        {
            playerController = player.GetComponent<CharacterController>();
            if (playerCamera == null && player.cameraTransform != null) playerCamera = player.cameraTransform.GetComponent<Camera>();
        }
        if (playerCamera == null) playerCamera = Camera.main;
        if (exit == null)
        {
            FinishZone f = FindFirstObjectByType<FinishZone>();
            if (f != null) exit = f.transform;
        }
        if (monsters == null || monsters.Length == 0) monsters = FindObjectsByType<MonsterAI>(FindObjectsSortMode.None);

        samples = new bool[Mathf.Max(1, Mathf.RoundToInt(windowSeconds * samplesPerSecond))];

        GameObject go = new GameObject("Fuzzy Cue Sound");
        go.transform.SetParent(transform, false);
        cueSource = go.AddComponent<AudioSource>();
        cueSource.playOnAwake = false;
        cueSource.spatialBlend = 1f;
        cueSource.rolloffMode = AudioRolloffMode.Linear;
        cueSource.minDistance = 2f;
        cueSource.maxDistance = cueMaxDistance;
        cueSource.dopplerLevel = 0f;
    }

    /// <summary>The whole fuzzy model: membership functions and the 27 rules.</summary>
    void BuildFuzzySystem()
    {
        inRatio = new FuzzyVariable("Rasio Belakang", 0f, 1f)
            .Add(FuzzySet.Trapezoid("Rendah", 0f, 0f, 0.15f, 0.35f))
            .Add(FuzzySet.Triangle("Sedang", 0.2f, 0.45f, 0.7f))
            .Add(FuzzySet.Trapezoid("Tinggi", 0.55f, 0.75f, 1f, 1f));

        inTime = new FuzzyVariable("Waktu Sejak Ancaman", 0f, 120f)
            .Add(FuzzySet.Trapezoid("Baru", 0f, 0f, 10f, 25f))
            .Add(FuzzySet.Triangle("Sedang", 15f, 35f, 55f))
            .Add(FuzzySet.Trapezoid("Lama", 45f, 70f, 120f, 120f));

        inProgress = new FuzzyVariable("Progres", 0f, 1f)
            .Add(FuzzySet.Trapezoid("Rendah", 0f, 0f, 0.1f, 0.3f))
            .Add(FuzzySet.Triangle("Sedang", 0.15f, 0.4f, 0.65f))
            .Add(FuzzySet.Trapezoid("Tinggi", 0.5f, 0.75f, 1f, 1f));

        outThreat = new FuzzyVariable("Tingkat Ancaman", 0f, 100f)
            .Add(FuzzySet.Trapezoid("Rendah", 0f, 0f, 15f, 35f))
            .Add(FuzzySet.Triangle("Sedang", 20f, 45f, 65f))
            .Add(FuzzySet.Triangle("Tinggi", 50f, 70f, 85f))
            .Add(FuzzySet.Trapezoid("Sangat Tinggi", 75f, 90f, 100f, 100f));

        fis = new MamdaniSystem(outThreat, inRatio, inTime, inProgress);

        // table[progres][rasio][waktu]. Columns: Waktu Baru, Sedang, Lama.
        string[][,] table = {
            // Progres Rendah (a monster is still ahead): the original 9 rules.
            new string[,] {
                /* Rasio Rendah */ { "Rendah", "Rendah", "Sedang" },
                /* Rasio Sedang */ { "Rendah", "Sedang", "Tinggi" },
                /* Rasio Tinggi */ { "Sedang", "Tinggi", "Sangat Tinggi" },
            },
            // Progres Sedang (just got past both monsters).
            new string[,] {
                /* Rasio Rendah */ { "Rendah", "Sedang", "Tinggi" },
                /* Rasio Sedang */ { "Rendah", "Sedang", "Tinggi" },
                /* Rasio Tinggi */ { "Sedang", "Tinggi", "Sangat Tinggi" },
            },
            // Progres Tinggi (well ahead of both monsters): also forward-facing players get ambushed.
            new string[,] {
                /* Rasio Rendah */ { "Rendah", "Tinggi", "Sangat Tinggi" },
                /* Rasio Sedang */ { "Sedang", "Tinggi", "Sangat Tinggi" },
                /* Rasio Tinggi */ { "Sedang", "Sangat Tinggi", "Sangat Tinggi" },
            },
        };
        string[] lmh = { "Rendah", "Sedang", "Tinggi" };
        string[] timeSets = { "Baru", "Sedang", "Lama" };
        for (int p = 0; p < 3; p++)
            for (int r = 0; r < 3; r++)
                for (int t = 0; t < 3; t++)
                    fis.AddRule(new FuzzyRule(outThreat.Get(table[p][r, t]),
                        inRatio.Get(lmh[r]), inTime.Get(timeSets[t]), inProgress.Get(lmh[p])));
    }

    // ---------------- Loop ----------------

    bool GameIsRunning =>
        !PauseController.IsPaused && !ReadablePaper.IsReading && !MonsterJumpscare.IsPlaying &&
        !GameOverScreen.IsShown && !(EndScreenUI.Instance != null && EndScreenUI.Instance.IsShown);

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.f3Key.wasPressedThisFrame) showOverlay = !showOverlay;

        if (cueSource.isPlaying && Time.time >= cueStopTime) cueSource.Stop();

        if (player == null || !GameIsRunning) return;

        SampleBackward();

        evalTimer -= Time.deltaTime;
        if (evalTimer <= 0f)
        {
            evalTimer = evaluateInterval;
            Evaluate();
            Act();
        }
    }

    /// <summary>Input 1: fills the sliding window with "was walking backwards" samples.</summary>
    void SampleBackward()
    {
        sampleTimer -= Time.deltaTime;
        if (sampleTimer > 0f) return;
        sampleTimer = 1f / Mathf.Max(1, samplesPerSecond);

        bool backward = false;
        Vector3 v = playerController != null ? playerController.velocity : Vector3.zero;
        v.y = 0f;
        Transform cam = player.cameraTransform != null ? player.cameraTransform : playerCamera.transform;
        Vector3 look = cam.forward;
        look.y = 0f;
        if (v.magnitude > minMoveSpeed && look.sqrMagnitude > 0.001f)
            backward = Vector3.Dot(look.normalized, v.normalized) < backwardDot;

        samples[sampleIndex] = backward;
        sampleIndex = (sampleIndex + 1) % samples.Length;
        if (sampleCount < samples.Length) sampleCount++;

        int n = 0;
        for (int i = 0; i < sampleCount; i++) if (samples[i]) n++;
        BackwardRatio = sampleCount > 0 ? (float)n / samples.Length : 0f;
    }

    void Evaluate()
    {
        // Input 2: the most recent time any monster saw the player.
        float last = 0f;
        foreach (MonsterAI m in monsters)
            if (m != null) last = Mathf.Max(last, m.LastSawPlayerTime);
        TimeSinceThreat = Time.time - last;

        // Input 3: how far the player is ahead of every monster on the way to the exit.
        LastRouteProblem = "";
        Lead = ComputeLead();
        Progress = Mathf.Clamp01(Lead / Mathf.Max(0.01f, progressFullLead));

        Threat = fis.Evaluate(BackwardRatio, TimeSinceThreat, Progress);
    }

    /// <summary>
    /// min over monsters of (monster route length to exit - player route length to exit).
    /// Positive = the player is closer to the exit than every monster (both monsters are behind).
    /// Monsters whose route can't be computed are skipped. No route at all = -1 (counts as not past).
    /// </summary>
    float ComputeLead()
    {
        float playerLen = RouteLengthToExit(player.transform.position);
        if (playerLen < 0f) return -1f;
        float lead = float.MaxValue;
        foreach (MonsterAI m in monsters)
        {
            if (m == null) continue;
            float len = RouteLengthToExit(m.transform.position);
            if (len < 0f) continue;
            lead = Mathf.Min(lead, len - playerLen);
        }
        return lead == float.MaxValue ? -1f : lead;
    }

    NavMeshPath routePath;
    /// <summary>NavMesh route length from a point to the exit, or -1 if there is none.</summary>
    float RouteLengthToExit(Vector3 from)
    {
        if (routePath == null) routePath = new NavMeshPath();
        if (!TryRouteToExit(from, routePath, out _, out string why))
        {
            LastRouteProblem = why;
            return -1f;
        }
        return PathLength(routePath.corners);
    }

    /// <summary>Why the last route to the exit failed (shown in the F3 overlay). Empty = OK.</summary>
    public string LastRouteProblem { get; private set; } = "";

    /// <summary>
    /// NavMesh route from a point to the exit.
    /// The Finish object is a solid box when the NavMesh is baked, so the NavMesh stops in front of it
    /// (and may even sit on top of it). So: the target is the bottom of the exit collider on the side
    /// closest to 'from', and a PARTIAL path counts as reaching the exit if it ends within
    /// exitReachTolerance meters of the exit collider.
    /// </summary>
    bool TryRouteToExit(Vector3 from, NavMeshPath path, out NavMeshHit start, out string reason)
    {
        start = default;
        reason = null;
        if (exit == null) { reason = "no exit (FinishZone) set"; return false; }
        if (!NavMesh.SamplePosition(from, out start, 3f, NavMesh.AllAreas)) { reason = "player/monster not on NavMesh"; return false; }

        Collider exitCol = exit.GetComponent<Collider>();
        Vector3 target = exit.position;
        if (exitCol != null)
        {
            target = exitCol.ClosestPoint(from);
            target.y = exitCol.bounds.min.y;
        }
        if (!NavMesh.SamplePosition(target, out NavMeshHit end, 5f, NavMesh.AllAreas)) { reason = "exit not on NavMesh"; return false; }

        if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path) || path.corners.Length < 2)
        { reason = "no route to the exit"; return false; }
        if (path.status == NavMeshPathStatus.PathComplete) return true;

        if (path.status == NavMeshPathStatus.PathPartial)
        {
            Vector3 last = path.corners[path.corners.Length - 1];
            float gap = exitCol != null ? Mathf.Sqrt(exitCol.bounds.SqrDistance(last)) : Vector3.Distance(last, exit.position);
            if (gap <= exitReachTolerance) return true;
            reason = $"route stops {gap:0.0} m from the exit (tolerance {exitReachTolerance:0.0} m)";
            return false;
        }
        reason = "no complete route to the exit";
        return false;
    }

    void Act()
    {
        if (Threat >= ambushThreshold)
        {
            if (Time.time - lastAmbushTime < ambushCooldown) return;
            ambushTimer -= evaluateInterval;
            if (ambushTimer > 0f) return;
            ambushTimer = ambushCheckInterval;

            float chance = Threat / 100f * ambushChanceScale;
            if (Random.value < chance) TryAmbush();
            return;
        }

        ambushTimer = 0f; // next time the threat gets high, roll right away
        if (Threat >= cueThreshold && Time.time - lastCueTime >= cueCooldown) TryCue();
    }

    // ---------------- Actions ----------------

    void TryAmbush()
    {
        MonsterAI monster = PickAmbushMonster();
        if (monster == null) { Log("Ambush skipped: no free monster (all lit or chasing)."); return; }

        List<Vector3> spots = RouteCandidates(true, out string why);
        if (spots.Count == 0) { Log("Ambush skipped: " + why + "."); return; }
        Shuffle(spots);
        foreach (Vector3 p in spots)
        {
            if (!IsValidSpawn(p, monster)) continue;
            if (monster.Ambush(p))
            {
                lastAmbushTime = Time.time;
                lastAction = $"AMBUSH: {monster.name} @ {Time.time:0}s";
                Log($"Ambush: {monster.name} moved ahead of the player (threat {Threat:0}, ratio {BackwardRatio:0.00}, time {TimeSinceThreat:0}s).");
                return;
            }
        }
        Log("Ambush skipped: no hidden spot on the route to the exit.");
    }

    void TryCue()
    {
        lastCueTime = Time.time; // also on failure, so it doesn't retry every evaluation
        AudioClip clip = null;
        foreach (MonsterAI m in monsters)
        {
            MonsterAudio a = m != null ? m.GetComponent<MonsterAudio>() : null;
            if (a != null && a.nearLoop != null) { clip = a.nearLoop; break; }
        }
        if (clip == null) { Log("Cue skipped: no MonsterAudio.nearLoop clip found."); return; }

        List<Vector3> spots = RouteCandidates(false, out string why);
        if (spots.Count == 0) { Log("Cue skipped: " + why + "."); return; }

        cueSource.transform.position = spots[Random.Range(0, spots.Count)] + Vector3.up * 1.6f;
        cueSource.clip = clip;
        cueSource.volume = cueVolume;
        cueSource.time = Random.Range(0f, Mathf.Max(0f, clip.length - cueDuration));
        cueSource.Play();
        cueStopTime = Time.time + cueDuration;
        lastAction = $"CUE sound @ {Time.time:0}s";
        Log($"Cue: monster sound ahead of the player (threat {Threat:0}).");
    }

    /// <summary>The monster furthest from the player that is not lit (frozen) and not chasing.</summary>
    MonsterAI PickAmbushMonster()
    {
        MonsterAI best = null;
        float bestDist = -1f;
        foreach (MonsterAI m in monsters)
        {
            if (m == null || !m.enabled || m.IsFrozen || m.CurrentState == MonsterAI.State.Chase) continue;
            float d = (m.transform.position - player.transform.position).sqrMagnitude;
            if (d > bestDist) { bestDist = d; best = m; }
        }
        return best;
    }

    // ---------------- Spawn spots ----------------

    /// <summary>
    /// NavMesh points minAheadDistance..maxAheadDistance ahead of the player, ONLY on the NavMesh
    /// route (shortest path) from the player to the exit. No other direction is ever used.
    /// requireHeadingToExit = true (ambush): returns nothing unless the player is moving towards the
    /// exit along that route (or standing still). The check compares the movement with the direction
    /// to the route point routeLookahead meters ahead, so standing next to a corner doesn't fool it.
    /// requireHeadingToExit = false (cue sound): route points are returned whatever the heading.
    /// </summary>
    List<Vector3> RouteCandidates(bool requireHeadingToExit, out string reason)
    {
        List<Vector3> result = new List<Vector3>();
        reason = null;
        if (exit == null) { reason = "no exit (FinishZone) set"; return result; }

        NavMeshPath path = new NavMeshPath();
        if (!TryRouteToExit(player.transform.position, path, out NavMeshHit start, out reason)) return result;

        if (requireHeadingToExit)
        {
            Vector3 move = playerController != null ? playerController.velocity : Vector3.zero;
            move.y = 0f;
            if (move.magnitude > minMoveSpeed)
            {
                Vector3 toRoute = PointOnPath(path.corners, routeLookahead) - start.position;
                toRoute.y = 0f;
                if (toRoute.sqrMagnitude > 0.01f && Vector3.Dot(toRoute.normalized, move.normalized) <= 0f)
                { reason = "player is moving away from the route to the exit"; return result; }
            }
        }

        float routeLength = PathLength(path.corners);
        for (float d = minAheadDistance; d <= maxAheadDistance && d < routeLength; d += 1f)
            result.Add(PointOnPath(path.corners, d));
        if (result.Count == 0) reason = $"exit closer than {minAheadDistance:0} m";
        return result;
    }

    /// <summary>The point 'distance' meters along a path (clamped to its end).</summary>
    static Vector3 PointOnPath(Vector3[] corners, float distance)
    {
        for (int i = 0; i < corners.Length - 1; i++)
        {
            float seg = Vector3.Distance(corners[i], corners[i + 1]);
            if (distance <= seg) return Vector3.Lerp(corners[i], corners[i + 1], distance / Mathf.Max(0.001f, seg));
            distance -= seg;
        }
        return corners[corners.Length - 1];
    }

    /// <summary>Hidden from the camera, not lit, and far enough to walk from.</summary>
    bool IsValidSpawn(Vector3 p, MonsterAI monster)
    {
        float h = monster.Agent != null ? monster.Agent.height : 2f;
        Vector3 body = p + Vector3.up * h * 0.5f;
        Vector3 head = p + Vector3.up * h * 0.9f;

        if (CameraCanSee(body) || CameraCanSee(head)) return false;

        foreach (Flashlight f in Flashlight.All)
            if (f.IsIlluminating(body, null) || f.IsIlluminating(head, null)) return false;

        NavMeshPath path = new NavMeshPath();
        if (!NavMesh.CalculatePath(p, player.transform.position, NavMesh.AllAreas, path)) return false;
        if (path.status != NavMeshPathStatus.PathComplete) return false;
        return PathLength(path.corners) >= minPathToPlayer;
    }

    bool CameraCanSee(Vector3 point)
    {
        if (playerCamera == null) return false;
        Vector3 vp = playerCamera.WorldToViewportPoint(point);
        bool inFrustum = vp.z > 0f && vp.x > -0.1f && vp.x < 1.1f && vp.y > -0.1f && vp.y < 1.1f;
        if (!inFrustum) return false;
        return LineOfSight.IsClear(playerCamera.transform.position, point, player.transform, null, viewBlockingLayers);
    }

    static float PathLength(Vector3[] c)
    {
        float l = 0f;
        for (int i = 0; i < c.Length - 1; i++) l += Vector3.Distance(c[i], c[i + 1]);
        return l;
    }

    static void Shuffle(List<Vector3> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    void Log(string msg)
    {
        if (logToConsole) Debug.Log("[Fuzzy] " + msg);
    }

    // ---------------- Debug overlay (F3) ----------------

    GUIStyle style;
    float overlayHeight = 520f;
    Texture2D white;

    void OnGUI()
    {
        if (!showOverlay || fis == null) return;
        if (style == null) style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        if (white == null) white = Texture2D.whiteTexture;

        const float w = 470f;
        float x = Screen.width - w - 10f, y = 10f;
        GUI.Box(new Rect(x - 6f, y - 4f, w + 12f, overlayHeight), GUIContent.none);
        float top = y;

        Line(ref x, ref y, $"<b>FUZZY DIRECTOR</b>  (F3)");
        Line(ref x, ref y, $"Rasio Belakang: <b>{BackwardRatio:0.00}</b>   " + Memberships(inRatio, BackwardRatio));
        Line(ref x, ref y, $"Waktu Sejak Ancaman: <b>{TimeSinceThreat:0.0}s</b>   " + Memberships(inTime, TimeSinceThreat));
        Line(ref x, ref y, $"Progres: <b>{Progress:0.00}</b> (unggul {Lead:0.0} m)   " + Memberships(inProgress, Progress));
        if (!string.IsNullOrEmpty(LastRouteProblem)) Line(ref x, ref y, $"<color=#ff7777>Rute: {LastRouteProblem}</color>");
        y += 4f;

        Line(ref x, ref y, "<b>Aturan aktif</b>");
        foreach (FuzzyRule r in fis.rules)
        {
            if (r.strength <= 0f) continue;
            Line(ref x, ref y, $"  {r.strength:0.00}  IF Rasio {r.antecedents[0].name} AND Waktu {r.antecedents[1].name} AND Progres {r.antecedents[2].name} THEN {r.consequent.name}");
        }
        y += 4f;

        // Aggregated output shape + centroid.
        Line(ref x, ref y, $"<b>Tingkat Ancaman: {Threat:0.0}</b>   " + Memberships(outThreat, Threat));
        Rect graph = new Rect(x, y, w, 70f);
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(graph, white);
        if (fis.lastAggregate != null)
        {
            int n = fis.lastAggregate.Length;
            float colW = graph.width / n;
            GUI.color = new Color(1f, 0.55f, 0.2f, 0.9f);
            for (int i = 0; i < n; i++)
            {
                float hgt = fis.lastAggregate[i] * graph.height;
                GUI.DrawTexture(new Rect(graph.x + i * colW, graph.yMax - hgt, Mathf.Max(1f, colW), hgt), white);
            }
        }
        GUI.color = new Color(1f, 1f, 0.3f, 0.6f);
        GUI.DrawTexture(new Rect(graph.x + graph.width * cueThreshold / 100f, graph.y, 1f, graph.height), white);
        GUI.color = new Color(1f, 0.2f, 0.2f, 0.8f);
        GUI.DrawTexture(new Rect(graph.x + graph.width * ambushThreshold / 100f, graph.y, 1f, graph.height), white);
        GUI.color = Color.cyan;
        GUI.DrawTexture(new Rect(graph.x + graph.width * Threat / 100f - 1f, graph.y, 2f, graph.height), white);
        GUI.color = Color.white;
        y += graph.height + 4f;

        string zone = Threat >= ambushThreshold ? "<color=#ff5555>AMBUSH ZONE</color>"
                    : Threat >= cueThreshold ? "<color=#ffff66>CUE ZONE</color>" : "aman";
        Line(ref x, ref y, $"Zona: {zone}");
        Line(ref x, ref y, $"Cooldown cue: {Mathf.Max(0f, cueCooldown - (Time.time - lastCueTime)):0}s   ambush: {Mathf.Max(0f, ambushCooldown - (Time.time - lastAmbushTime)):0}s");
        Line(ref x, ref y, $"Aksi terakhir: {lastAction}");
        foreach (MonsterAI m in monsters)
            if (m != null) Line(ref x, ref y, $"  {m.name}: {m.CurrentState}");
        overlayHeight = y - top + 8f; // box fits the content (used next frame)
    }

    void Line(ref float x, ref float y, string text)
    {
        GUI.Label(new Rect(x, y, 470f, 20f), text, style);
        y += 18f;
    }

    static string Memberships(FuzzyVariable v, float x)
    {
        float[] m = v.Fuzzify(x);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < m.Length; i++)
        {
            if (m[i] <= 0f) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(v.sets[i].name).Append('=').Append(m[i].ToString("0.00"));
        }
        return sb.ToString();
    }
}
