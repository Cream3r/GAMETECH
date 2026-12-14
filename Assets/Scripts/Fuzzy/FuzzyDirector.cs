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
///  3. Kecepatan Progres (m/s): how fast the player's NavMesh route length to the exit shrank over the
///     last progressWindowSeconds. Getting lost / wrong turns = low, a player who knows the way = high.
///     Clamped to 0..SpeedMax (7.5 m/s = the player's run speed).      Sets: Lambat, Sedang, Cepat
///  4. Aktivitas Gerak (0..1): average over the last activityWindowSeconds of
///     standing still = 0, walking = 0.5, running = 1.   Sets: Pasif, Normal, Agresif
/// Output:
///     Tingkat Ancaman (0..100).                         Sets: Rendah, Sedang, Tinggi, Sangat Tinggi
///
/// What the output does: every output set (Rendah, Sedang, Tinggi, Sangat Tinggi) has its own effect
/// settings (ThreatEffect). The crisp threat belongs to some sets at once, so the effect used is the
/// average of those settings weighted by the membership degrees:
///  - action chance : chance per roll of an action: the cue sound (nearLoop) plays at a hidden spot ahead
///                    of the player, and cueLeadTime seconds later the monster furthest from the player
///                    (not lit, not chasing) appears there and chases. Cue and ambush always come together.
///  - node chance   : chance that a patrolling monster picks the waypoint closest to the player next.
///  - roll interval : seconds between rolls.
///  - max rolls     : action rolls each set allows after every monster encounter (not mixed: a roll
///                    counts for the set the threat belongs to most).
///
/// Press O to show / hide the debug overlay and I to switch the inference method (also in builds;
/// no F-keys, so a browser build does not open the browser's own features).
/// </summary>
/// <summary>Output set of a rule (Tingkat Ancaman).</summary>
public enum ThreatLevel { Rendah, Sedang, Tinggi, SangatTinggi }

/// <summary>What one Tingkat Ancaman set does in the game. Mixed by membership degree at run time.</summary>
[System.Serializable]
public class ThreatEffect
{
    public string name;
    [Tooltip("Peluang (%) per undian terjadi aksi: suara monster (cue) diputar di titik spawn di depan pemain, lalu setelah jeda monster muncul di titik itu dan mengejar (ambush). Cue dan ambush selalu terjadi bersama.")]
    [UnityEngine.Serialization.FormerlySerializedAs("ambushChance")]
    [Range(0f, 100f)] public float actionChance;
    [Tooltip("Peluang (%) monster yang sedang patroli memilih node terdekat ke pemain saat memilih node berikutnya.")]
    [Range(0f, 100f)] public float nearNodeChance;
    [Tooltip("Jarak waktu (detik) antar undian aksi.")]
    [Range(0.5f, 10f)] public float rollInterval = 1f;
    [Tooltip("Jatah undian aksi tingkat ini setelah setiap pertemuan dengan monster (atau ambush). Undian dihitung ke tingkat dengan derajat keanggotaan terbesar.")]
    [Range(0, 30)] public int maxAmbushRolls = 10;

    public ThreatEffect(string name, float action, float node, float interval, int maxRolls)
    {
        this.name = name; actionChance = action; nearNodeChance = node; rollInterval = interval; maxAmbushRolls = maxRolls;
    }
}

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

    [Header("Himpunan Rasio Belakang (0-1) - bisa digeser saat Play")]
    [Tooltip("Rendah: derajat 1 dari 0 sampai nilai ini.")]
    [Range(0f, 1f)] public float rendahFullUntil = 0.15f;
    [Tooltip("Rendah: derajat turun dan menjadi 0 di nilai ini.")]
    [Range(0f, 1f)] public float rendahZeroAt = 0.35f;
    [Tooltip("Sedang (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, 1f)] public float rasioSedangStart = 0.2f;
    [Tooltip("Sedang (segitiga): puncak, derajat 1.")]
    [Range(0f, 1f)] public float rasioSedangPeak = 0.45f;
    [Tooltip("Sedang (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, 1f)] public float rasioSedangEnd = 0.7f;
    [Tooltip("Tinggi: mulai naik dari 0 di nilai ini.")]
    [Range(0f, 1f)] public float tinggiStart = 0.55f;
    [Tooltip("Tinggi: derajat 1 dari nilai ini sampai 1.")]
    [Range(0f, 1f)] public float tinggiFullFrom = 0.75f;

    /// <summary>Top of the Waktu Sejak Ancaman range (s).</summary>
    public const float TimeMax = 120f;

    [Header("Input 2 - Waktu Sejak Ancaman")]
    [Tooltip("Aktif: waktu tetap 0 dan tidak ada cue/ambush sampai pemain pertama kali dilihat monster.")]
    public bool startTimerOnFirstEncounter = true;

    [Header("Himpunan Waktu Sejak Ancaman (detik) - bisa digeser saat Play")]
    [Tooltip("Baru: derajat 1 dari 0 sampai nilai ini.")]
    [Range(0f, TimeMax)] public float baruFullUntil = 10f;
    [Tooltip("Baru: derajat turun dan menjadi 0 di nilai ini.")]
    [Range(0f, TimeMax)] public float baruZeroAt = 25f;
    [Tooltip("Sedang (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, TimeMax)] public float waktuSedangStart = 15f;
    [Tooltip("Sedang (segitiga): puncak, derajat 1.")]
    [Range(0f, TimeMax)] public float waktuSedangPeak = 35f;
    [Tooltip("Sedang (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, TimeMax)] public float waktuSedangEnd = 55f;
    [Tooltip("Lama: mulai naik dari 0 di nilai ini.")]
    [Range(0f, TimeMax)] public float lamaStart = 45f;
    [Tooltip("Lama: derajat 1 dari nilai ini sampai TimeMax.")]
    [Range(0f, TimeMax)] public float lamaFullFrom = 70f;

    [Header("Input 3 - Kecepatan Progres (route length to the exit, via NavMesh)")]
    [Tooltip("Sliding window (seconds of play) over which the route-length decrease is measured.")]
    public float progressWindowSeconds = 10f;

    /// <summary>Top of the Kecepatan Progres range (m/s) = the player's run speed (Player prefab: 7.5 m/s).</summary>
    public const float SpeedMax = 7.5f;

    [Header("Himpunan Kecepatan Progres (m/s) - bisa digeser saat Play")]
    [Tooltip("Lambat: derajat 1 dari 0 sampai nilai ini.")]
    [Range(0f, SpeedMax)] public float lambatFullUntil = 0.5f;
    [Tooltip("Lambat: derajat turun dan menjadi 0 di nilai ini.")]
    [Range(0f, SpeedMax)] public float lambatZeroAt = 1.1f;
    [Tooltip("Sedang (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, SpeedMax)] public float sedangStart = 0.5f;
    [Tooltip("Sedang (segitiga): puncak, derajat 1.")]
    [Range(0f, SpeedMax)] public float sedangPeak = 1.2f;
    [Tooltip("Sedang (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, SpeedMax)] public float sedangEnd = 1.9f;
    [Tooltip("Cepat: mulai naik dari 0 di nilai ini.")]
    [Range(0f, SpeedMax)] public float cepatStart = 1.4f;
    [Tooltip("Cepat: derajat 1 dari nilai ini sampai SpeedMax.")]
    [Range(0f, SpeedMax)] public float cepatFullFrom = 2.4f;
    [Tooltip("A route that stops this close (m) to the exit collider counts as reaching the exit (the Finish box blocks the baked NavMesh).")]
    public float exitReachTolerance = 3f;

    [Header("Input 4 - Aktivitas Gerak (diam = 0, jalan = 0.5, lari = 1)")]
    [Tooltip("Sliding window (seconds) over which the activity samples are averaged.")]
    public float activityWindowSeconds = 10f;

    [Header("Himpunan Aktivitas Gerak (0-1) - bisa digeser saat Play")]
    [Tooltip("Pasif: derajat 1 dari 0 sampai nilai ini.")]
    [Range(0f, 1f)] public float pasifFullUntil = 0.15f;
    [Tooltip("Pasif: derajat turun dan menjadi 0 di nilai ini.")]
    [Range(0f, 1f)] public float pasifZeroAt = 0.4f;
    [Tooltip("Normal (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, 1f)] public float normalStart = 0.25f;
    [Tooltip("Normal (segitiga): puncak, derajat 1 (0.5 = selalu jalan).")]
    [Range(0f, 1f)] public float normalPeak = 0.5f;
    [Tooltip("Normal (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, 1f)] public float normalEnd = 0.75f;
    [Tooltip("Agresif: mulai naik dari 0 di nilai ini.")]
    [Range(0f, 1f)] public float agresifStart = 0.6f;
    [Tooltip("Agresif: derajat 1 dari nilai ini sampai 1.")]
    [Range(0f, 1f)] public float agresifFullFrom = 0.85f;

    /// <summary>
    /// The 27 base rules (used for Aktivitas Normal). Index = kecepatan * 9 + rasio * 3 + waktu,
    /// each 0 = Lambat/Rendah/Baru, 1 = Sedang, 2 = Cepat/Tinggi/Lama.
    /// </summary>
    public static readonly ThreatLevel[] BaseRules27 = {
        // Kecepatan Lambat (lost / still learning the maze): mild.        Waktu: Baru, Sedang, Lama
        ThreatLevel.Rendah, ThreatLevel.Rendah, ThreatLevel.Sedang,             // Rasio Rendah  (R1-R3)
        ThreatLevel.Rendah, ThreatLevel.Sedang, ThreatLevel.Sedang,             // Rasio Sedang  (R4-R6)
        ThreatLevel.Sedang, ThreatLevel.Tinggi, ThreatLevel.SangatTinggi,       // Rasio Tinggi  (R7-R9)
        // Kecepatan Sedang: no ambush unless walking backwards most of the time.
        ThreatLevel.Rendah, ThreatLevel.Sedang, ThreatLevel.Sedang,             // R10-R12
        ThreatLevel.Rendah, ThreatLevel.Sedang, ThreatLevel.Sedang,             // R13-R15
        ThreatLevel.Sedang, ThreatLevel.Tinggi, ThreatLevel.SangatTinggi,       // R16-R18
        // Kecepatan Cepat (knows the way): also forward-facing players get ambushed.
        ThreatLevel.Rendah, ThreatLevel.Tinggi, ThreatLevel.SangatTinggi,       // R19-R21
        ThreatLevel.Sedang, ThreatLevel.Tinggi, ThreatLevel.SangatTinggi,       // R22-R24
        ThreatLevel.Sedang, ThreatLevel.SangatTinggi, ThreatLevel.SangatTinggi, // R25-R27
    };

    public const int RuleCount = 81;

    /// <summary>
    /// 81 rules from 27: Aktivitas Normal = the 27, Pasif = one level lower, Agresif = one level higher.
    /// Index = aktivitas * 27 + kecepatan * 9 + rasio * 3 + waktu (= rule number - 1).
    /// </summary>
    public static ThreatLevel[] ExpandRules(ThreatLevel[] base27)
    {
        var all = new ThreatLevel[RuleCount];
        for (int i = 0; i < 27; i++)
        {
            int v = (int)base27[i];
            all[i] = (ThreatLevel)Mathf.Max(v - 1, 0);                                   // Pasif
            all[27 + i] = base27[i];                                                      // Normal
            all[54 + i] = (ThreatLevel)Mathf.Min(v + 1, (int)ThreatLevel.SangatTinggi);   // Agresif
        }
        return all;
    }

    public static readonly ThreatLevel[] DefaultRules = ExpandRules(BaseRules27);

    [Tooltip("Basis 81 aturan (diedit lewat tabel di Inspector).")]
    public ThreatLevel[] ruleTable = (ThreatLevel[])DefaultRules.Clone();

    [Header("Metode Inferensi (tombol I untuk ganti saat main)")]
    [Tooltip("Mamdani: centroid. Sugeno: konstanta per tingkat. Tsukamoto: sisi miring himpunan output.")]
    public FuzzyMethod method = FuzzyMethod.Mamdani;

    [Header("Konstanta Sugeno orde-0 (0-100)")]
    [Tooltip("Default dikalibrasi agar hasil Sugeno semirip mungkin dengan Mamdani (tombol kalibrasi di bawah).")]
    [Range(0f, 100f)] public float sugenoRendah = 15f;
    [Range(0f, 100f)] public float sugenoSedang = 42f;
    [Range(0f, 100f)] public float sugenoTinggi = 66f;
    [Range(0f, 100f)] public float sugenoSangatTinggi = 87f;

    [Header("Himpunan Output Tingkat Ancaman (0-100) - bisa digeser saat Play")]
    [Tooltip("Rendah: derajat 1 dari 0 sampai nilai ini.")]
    [Range(0f, 100f)] public float outRendahFullUntil = 15f;
    [Tooltip("Rendah: derajat turun dan menjadi 0 di nilai ini.")]
    [Range(0f, 100f)] public float outRendahZeroAt = 35f;
    [Tooltip("Sedang (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, 100f)] public float outSedangStart = 20f;
    [Tooltip("Sedang (segitiga): puncak, derajat 1.")]
    [Range(0f, 100f)] public float outSedangPeak = 45f;
    [Tooltip("Sedang (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, 100f)] public float outSedangEnd = 65f;
    [Tooltip("Tinggi (segitiga): mulai naik dari 0 di nilai ini.")]
    [Range(0f, 100f)] public float outTinggiStart = 50f;
    [Tooltip("Tinggi (segitiga): puncak, derajat 1.")]
    [Range(0f, 100f)] public float outTinggiPeak = 70f;
    [Tooltip("Tinggi (segitiga): kembali 0 di nilai ini.")]
    [Range(0f, 100f)] public float outTinggiEnd = 85f;
    [Tooltip("Sangat Tinggi: mulai naik dari 0 di nilai ini.")]
    [Range(0f, 100f)] public float outSangatTinggiStart = 75f;
    [Tooltip("Sangat Tinggi: derajat 1 dari nilai ini sampai 100.")]
    [Range(0f, 100f)] public float outSangatTinggiFullFrom = 90f;

    [Header("Evaluation")]
    [Tooltip("Seconds between fuzzy evaluations.")]
    public float evaluateInterval = 0.5f;

    [Header("Pengaruh tiap tingkat ancaman (dicampur sesuai derajat keanggotaan)")]
    [Tooltip("Urutan: Rendah, Sedang, Tinggi, Sangat Tinggi.")]
    public ThreatEffect[] effects = DefaultEffects();

    public static ThreatEffect[] DefaultEffects() => new[]
    {
        //               name            action node  interval maxRolls
        new ThreatEffect("Rendah",          0f,   0f,  1f, 10),
        new ThreatEffect("Sedang",          0f,  20f,  1f, 10),
        new ThreatEffect("Tinggi",         60f,  40f,  1f, 10),
        new ThreatEffect("Sangat Tinggi",  90f,  60f,  1f, 10),
    };

    [Tooltip("Detik antara suara cue dan monster muncul di titik spawn.")]
    [Range(0f, 10f)] public float cueLeadTime = 2f;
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
    /// <summary>Input 4: average activity (diam 0, jalan 0.5, lari 1) over the window.</summary>
    public float Activity { get; private set; }
    public float TimeSinceThreat { get; private set; }
    /// <summary>True while the timer waits for the first monster encounter (no actions then).</summary>
    public bool WaitingForFirstEncounter { get; private set; }
    /// <summary>Route length (m) shrinking per second over the window. Negative = moving away from the exit.</summary>
    public float ProgressSpeed { get; private set; }
    /// <summary>Current NavMesh route length (m) from the player to the exit, -1 if unknown.</summary>
    public float RouteLength { get; private set; } = -1f;
    public float Threat { get; private set; }
    /// <summary>Effect settings mixed for the current threat (see MixEffects).</summary>
    public ThreatEffect Current { get; private set; } = new ThreatEffect("Campuran", 0f, 0f, 1f, 10);

    MamdaniSystem fis;
    FuzzyVariable inRatio, inTime, inProgress, inActivity, outThreat;
    CharacterController playerController;

    bool[] samples;
    float[] activitySamples;
    int activityIndex, activityCount;
    int sampleIndex, sampleCount;
    float sampleTimer, evalTimer, rollTimer;
    readonly int[] ambushRollsUsed = new int[4]; // per output set, since the last encounter
    float lastThreatStamp = -1f;
    float lastAmbushTime = -999f;
    // Action in progress: the cue is playing at pendingSpot, the monster appears there at pendingTime.
    bool pending;
    Vector3 pendingSpot;
    float pendingTime;
    string lastAction = "-";

    // Kecepatan Progres window: (play time, route length) samples.
    readonly List<Vector2> routeSamples = new List<Vector2>();
    float playTime;

    AudioSource cueSource;
    float cueStopTime;

    // ---------------- Setup ----------------

    /// <summary>
    /// Method chosen while playing (key I or Inspector). Static, so it survives a scene reload
    /// (death / restart) but not closing the game or stopping Play Mode.
    /// </summary>
    static FuzzyMethod? chosenMethod;

    // Also clears it when the Editor starts Play Mode without a domain reload.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetChosenMethod() => chosenMethod = null;

    void Awake()
    {
        if (chosenMethod.HasValue) method = chosenMethod.Value;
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
        activitySamples = new float[Mathf.Max(1, Mathf.RoundToInt(activityWindowSeconds * samplesPerSecond))];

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

    /// <summary>The whole fuzzy model: membership functions and the 81 rules.</summary>
    void BuildFuzzySystem()
    {
        // Shapes come from the Inspector sliders (see ApplyInspectorSets).
        inRatio = new FuzzyVariable("Rasio Belakang", 0f, 1f)
            .Add(FuzzySet.Trapezoid("Rendah", 0f, 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Sedang", 0f, 0f, 0f))
            .Add(FuzzySet.Trapezoid("Tinggi", 0f, 0f, 1f, 1f));

        // Shapes come from the Inspector sliders (see ApplyInspectorSets).
        inTime = new FuzzyVariable("Waktu Sejak Ancaman", 0f, TimeMax)
            .Add(FuzzySet.Trapezoid("Baru", 0f, 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Sedang", 0f, 0f, 0f))
            .Add(FuzzySet.Trapezoid("Lama", 0f, 0f, TimeMax, TimeMax));

        // m/s. Shapes come from the Inspector sliders (see ApplyInspectorSets).
        inProgress = new FuzzyVariable("Kecepatan Progres", 0f, SpeedMax)
            .Add(FuzzySet.Trapezoid("Lambat", 0f, 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Sedang", 0f, 0f, 0f))
            .Add(FuzzySet.Trapezoid("Cepat", 0f, 0f, SpeedMax, SpeedMax));

        // Shapes come from the Inspector sliders (see ApplyInspectorSets).
        inActivity = new FuzzyVariable("Aktivitas Gerak", 0f, 1f)
            .Add(FuzzySet.Trapezoid("Pasif", 0f, 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Normal", 0f, 0f, 0f))
            .Add(FuzzySet.Trapezoid("Agresif", 0f, 0f, 1f, 1f));

        // Shapes come from the Inspector sliders (see ApplyInspectorSets).
        outThreat = new FuzzyVariable("Tingkat Ancaman", 0f, 100f)
            .Add(FuzzySet.Trapezoid("Rendah", 0f, 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Sedang", 0f, 0f, 0f))
            .Add(FuzzySet.Triangle("Tinggi", 0f, 0f, 0f))
            .Add(FuzzySet.Trapezoid("Sangat Tinggi", 0f, 0f, 100f, 100f));
        ApplyInspectorSets();

        fis = new MamdaniSystem(outThreat, inRatio, inTime, inProgress, inActivity);

        BuildRules();
        ApplyMethod();
    }

    /// <summary>Passes the chosen method and the Sugeno constants to the inference system.</summary>
    void ApplyMethod()
    {
        if (fis == null) return;
        fis.method = method;
        fis.sugenoConstants = new[] { sugenoRendah, sugenoSedang, sugenoTinggi, sugenoSangatTinggi };
    }

    /// <summary>
    /// Sets the 4 Sugeno constants so that Sugeno gives results as close as possible to Mamdani
    /// (least squares) with the current sets and rules. Inputs are sampled on a 9x9x9x9 grid from
    /// each input's minimum to the point where its highest set becomes full (beyond that nothing changes).
    /// Returns the RMS difference to Mamdani, and the mean difference of the resulting ambush chance (%-points).
    /// </summary>
    public (float rms, float ambushChanceDiff) FitSugenoToMamdani()
    {
        if (fis == null) BuildFuzzySystem();
        ApplyInspectorSets();
        BuildRules();
        FuzzyMethod keep = fis.method;

        FuzzyVariable[] ins = fis.inputs;
        const int n = 9;
        var xtx = new double[4, 4];
        var xty = new double[4];
        var rows = new List<(float[] row, float y)>();
        float[] x = new float[ins.Length];
        int total = 1;
        for (int i = 0; i < ins.Length; i++) total *= n;
        for (int idx = 0; idx < total; idx++)
        {
            int rest = idx;
            for (int i = 0; i < ins.Length; i++)
            {
                FuzzySet top = ins[i].sets[ins[i].sets.Count - 1];
                x[i] = Mathf.Lerp(ins[i].min, top.b, (rest % n) / (float)(n - 1));
                rest /= n;
            }
            fis.ComputeStrengths(x);
            float y = fis.Centroid();
            float[] row = new float[4];
            float sum = 0f;
            foreach (FuzzyRule r in fis.rules)
            {
                if (r.strength <= 0f) continue;
                row[outThreat.sets.IndexOf(r.consequent)] += r.strength;
                sum += r.strength;
            }
            if (sum <= 0f) continue;
            for (int a = 0; a < 4; a++) row[a] /= sum;
            rows.Add((row, y));
            for (int a = 0; a < 4; a++)
            {
                xty[a] += row[a] * y;
                for (int b = 0; b < 4; b++) xtx[a, b] += row[a] * row[b];
            }
        }

        // Small pull towards the current values, so a level no rule uses keeps its value.
        float[] current = { sugenoRendah, sugenoSedang, sugenoTinggi, sugenoSangatTinggi };
        for (int a = 0; a < 4; a++) { xtx[a, a] += 1e-6; xty[a] += 1e-6 * current[a]; }
        double[] c = Solve4(xtx, xty);

        sugenoRendah = Mathf.Clamp(Mathf.Round((float)c[0]), 0f, 100f);
        sugenoSedang = Mathf.Clamp(Mathf.Round((float)c[1]), 0f, 100f);
        sugenoTinggi = Mathf.Clamp(Mathf.Round((float)c[2]), 0f, 100f);
        sugenoSangatTinggi = Mathf.Clamp(Mathf.Round((float)c[3]), 0f, 100f);
        float[] k = { sugenoRendah, sugenoSedang, sugenoTinggi, sugenoSangatTinggi };

        double se = 0; float ambushDiff = 0f;
        foreach (var (row, y) in rows)
        {
            float pred = row[0] * k[0] + row[1] * k[1] + row[2] * k[2] + row[3] * k[3];
            se += (pred - y) * (pred - y);
            ambushDiff += Mathf.Abs(MixEffects(pred).actionChance - MixEffects(y).actionChance);
        }
        fis.method = keep;
        ApplyMethod();
        return rows.Count > 0 ? ((float)System.Math.Sqrt(se / rows.Count), ambushDiff / rows.Count) : (0f, 0f);
    }

    /// <summary>Solves a 4x4 linear system with Gaussian elimination (partial pivoting).</summary>
    static double[] Solve4(double[,] m, double[] v)
    {
        const int n = 4;
        var a = (double[,])m.Clone();
        var b = (double[])v.Clone();
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++) if (System.Math.Abs(a[r, col]) > System.Math.Abs(a[piv, col])) piv = r;
            for (int k = 0; k < n; k++) { double t = a[col, k]; a[col, k] = a[piv, k]; a[piv, k] = t; }
            { double t = b[col]; b[col] = b[piv]; b[piv] = t; }
            for (int r = col + 1; r < n; r++)
            {
                double f = a[r, col] / a[col, col];
                for (int k = col; k < n; k++) a[r, k] -= f * a[col, k];
                b[r] -= f * b[col];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = b[r];
            for (int k = r + 1; k < n; k++) s -= a[r, k] * x[k];
            x[r] = s / a[r, r];
        }
        return x;
    }

    public static string ThreatLevelName(ThreatLevel l) => l == ThreatLevel.SangatTinggi ? "Sangat Tinggi" : l.ToString();

    /// <summary>
    /// Makes sure ruleTable has 81 entries. An old 27-rule table (saved before Aktivitas Gerak existed)
    /// is kept as the Normal block and expanded; anything else falls back to the defaults.
    /// </summary>
    public static ThreatLevel[] FixRuleTable(ThreatLevel[] table)
    {
        if (table != null && table.Length == RuleCount) return table;
        if (table != null && table.Length == 27) return ExpandRules(table);
        return (ThreatLevel[])DefaultRules.Clone();
    }

    /// <summary>(Re)creates the 81 rules from ruleTable. Called at start and when the table changes in the Inspector.</summary>
    void BuildRules()
    {
        ruleTable = FixRuleTable(ruleTable);
        string[] lmh = { "Rendah", "Sedang", "Tinggi" };
        string[] speedSets = { "Lambat", "Sedang", "Cepat" };
        string[] timeSets = { "Baru", "Sedang", "Lama" };
        string[] activitySets = { "Pasif", "Normal", "Agresif" };
        fis.rules.Clear();
        for (int a = 0; a < 3; a++)
            for (int p = 0; p < 3; p++)
                for (int r = 0; r < 3; r++)
                    for (int t = 0; t < 3; t++)
                        fis.AddRule(new FuzzyRule(outThreat.Get(ThreatLevelName(ruleTable[a * 27 + p * 9 + r * 3 + t])),
                            inRatio.Get(lmh[r]), inTime.Get(timeSets[t]), inProgress.Get(speedSets[p]), inActivity.Get(activitySets[a])));
    }

    /// <summary>Keeps the slider values in order (each point not left of the previous one).</summary>
    void OrderSliders()
    {
        outRendahZeroAt = Mathf.Max(outRendahZeroAt, outRendahFullUntil);
        outSedangPeak = Mathf.Max(outSedangPeak, outSedangStart);
        outSedangEnd = Mathf.Max(outSedangEnd, outSedangPeak);
        outTinggiPeak = Mathf.Max(outTinggiPeak, outTinggiStart);
        outTinggiEnd = Mathf.Max(outTinggiEnd, outTinggiPeak);
        outSangatTinggiFullFrom = Mathf.Max(outSangatTinggiFullFrom, outSangatTinggiStart);

        rendahZeroAt = Mathf.Max(rendahZeroAt, rendahFullUntil);
        rasioSedangPeak = Mathf.Max(rasioSedangPeak, rasioSedangStart);
        rasioSedangEnd = Mathf.Max(rasioSedangEnd, rasioSedangPeak);
        tinggiFullFrom = Mathf.Max(tinggiFullFrom, tinggiStart);

        baruZeroAt = Mathf.Max(baruZeroAt, baruFullUntil);
        waktuSedangPeak = Mathf.Max(waktuSedangPeak, waktuSedangStart);
        waktuSedangEnd = Mathf.Max(waktuSedangEnd, waktuSedangPeak);
        lamaFullFrom = Mathf.Max(lamaFullFrom, lamaStart);

        pasifZeroAt = Mathf.Max(pasifZeroAt, pasifFullUntil);
        normalPeak = Mathf.Max(normalPeak, normalStart);
        normalEnd = Mathf.Max(normalEnd, normalPeak);
        agresifFullFrom = Mathf.Max(agresifFullFrom, agresifStart);

        lambatZeroAt = Mathf.Max(lambatZeroAt, lambatFullUntil);
        sedangPeak = Mathf.Max(sedangPeak, sedangStart);
        sedangEnd = Mathf.Max(sedangEnd, sedangPeak);
        cepatFullFrom = Mathf.Max(cepatFullFrom, cepatStart);
    }

    /// <summary>Copies the slider values into all input and output sets. The rules use the same set objects.</summary>
    void ApplyInspectorSets()
    {
        OrderSliders();
        FuzzySet oR = outThreat.Get("Rendah"), oS = outThreat.Get("Sedang"), oT = outThreat.Get("Tinggi"), oST = outThreat.Get("Sangat Tinggi");
        oR.a = 0f; oR.b = 0f; oR.c = outRendahFullUntil; oR.d = outRendahZeroAt;
        oS.a = outSedangStart; oS.b = outSedangPeak; oS.c = outSedangPeak; oS.d = outSedangEnd;
        oT.a = outTinggiStart; oT.b = outTinggiPeak; oT.c = outTinggiPeak; oT.d = outTinggiEnd;
        oST.a = outSangatTinggiStart; oST.b = outSangatTinggiFullFrom; oST.c = 100f; oST.d = 100f;

        FuzzySet rendah = inRatio.Get("Rendah"), rSedang = inRatio.Get("Sedang"), tinggi = inRatio.Get("Tinggi");
        rendah.a = 0f; rendah.b = 0f; rendah.c = rendahFullUntil; rendah.d = rendahZeroAt;
        rSedang.a = rasioSedangStart; rSedang.b = rasioSedangPeak; rSedang.c = rasioSedangPeak; rSedang.d = rasioSedangEnd;
        tinggi.a = tinggiStart; tinggi.b = tinggiFullFrom; tinggi.c = 1f; tinggi.d = 1f;

        FuzzySet baru = inTime.Get("Baru"), wSedang = inTime.Get("Sedang"), lama = inTime.Get("Lama");
        baru.a = 0f; baru.b = 0f; baru.c = baruFullUntil; baru.d = baruZeroAt;
        wSedang.a = waktuSedangStart; wSedang.b = waktuSedangPeak; wSedang.c = waktuSedangPeak; wSedang.d = waktuSedangEnd;
        lama.a = lamaStart; lama.b = lamaFullFrom; lama.c = TimeMax; lama.d = TimeMax;

        FuzzySet lambat = inProgress.Get("Lambat"), sedang = inProgress.Get("Sedang"), cepat = inProgress.Get("Cepat");
        lambat.a = 0f; lambat.b = 0f; lambat.c = lambatFullUntil; lambat.d = lambatZeroAt;
        sedang.a = sedangStart; sedang.b = sedangPeak; sedang.c = sedangPeak; sedang.d = sedangEnd;
        cepat.a = cepatStart; cepat.b = cepatFullFrom; cepat.c = SpeedMax; cepat.d = SpeedMax;

        FuzzySet pasif = inActivity.Get("Pasif"), normal = inActivity.Get("Normal"), agresif = inActivity.Get("Agresif");
        pasif.a = 0f; pasif.b = 0f; pasif.c = pasifFullUntil; pasif.d = pasifZeroAt;
        normal.a = normalStart; normal.b = normalPeak; normal.c = normalPeak; normal.d = normalEnd;
        agresif.a = agresifStart; agresif.b = agresifFullFrom; agresif.c = 1f; agresif.d = 1f;
    }

    // Inspector change (also in Play mode): apply right away.
    void OnValidate()
    {
        // Changed in the Inspector during Play: keep it after a restart too.
        if (Application.isPlaying && fis != null) chosenMethod = method;

        // Always exactly one effect entry per output set, named after it.
        if (effects == null || effects.Length != 4) effects = DefaultEffects();
        string[] names = { "Rendah", "Sedang", "Tinggi", "Sangat Tinggi" };
        for (int k = 0; k < 4; k++) if (effects[k] != null) effects[k].name = names[k];

        OrderSliders();
        if (outThreat != null) ApplyInspectorSets();
        if (fis != null) BuildRules();
        ApplyMethod();
    }

    // ---------------- Loop ----------------

    bool GameIsRunning =>
        !PauseController.IsPaused && !ReadablePaper.IsReading && !MonsterJumpscare.IsPlaying &&
        !GameOverScreen.IsShown && !(EndScreenUI.Instance != null && EndScreenUI.Instance.IsShown);

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.oKey.wasPressedThisFrame) showOverlay = !showOverlay;
        if (kb != null && kb.iKey.wasPressedThisFrame)
        {
            method = (FuzzyMethod)(((int)method + 1) % 3);
            chosenMethod = method;
            ApplyMethod();
            Log($"Metode inferensi: {method}");
        }

        if (cueSource.isPlaying && Time.time >= cueStopTime) cueSource.Stop();
        if (pending && Time.time >= pendingTime) FinishAction();

        if (player == null || !GameIsRunning) return;

        playTime += Time.deltaTime;
        SampleBackward();

        evalTimer -= Time.deltaTime;
        if (evalTimer <= 0f)
        {
            evalTimer = evaluateInterval;
            Evaluate();
            if (!WaitingForFirstEncounter) Act();
        }
    }

    /// <summary>Inputs 1 and 4: fills the sliding windows with "walking backwards" and activity samples.</summary>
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

        // Input 4: diam 0, jalan 0.5, lari 1 (based on actual movement, so pushing into a wall counts as diam).
        float activity = v.magnitude <= minMoveSpeed ? 0f : (player.IsRunning ? 1f : 0.5f);
        activitySamples[activityIndex] = activity;
        activityIndex = (activityIndex + 1) % activitySamples.Length;
        if (activityCount < activitySamples.Length) activityCount++;
        float sum = 0f;
        for (int i = 0; i < activityCount; i++) sum += activitySamples[i];
        Activity = activityCount > 0 ? sum / activityCount : 0.5f;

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
        bool met = false;
        foreach (MonsterAI m in monsters)
            if (m != null && m.HasSeenPlayer) { met = true; break; }
        WaitingForFirstEncounter = startTimerOnFirstEncounter && !met;
        TimeSinceThreat = WaitingForFirstEncounter ? 0f : Time.time - last;
        // A new encounter (or ambush) gives a fresh set of ambush rolls.
        if (last != lastThreatStamp) { lastThreatStamp = last; System.Array.Clear(ambushRollsUsed, 0, 4); }

        // Input 3: how fast the route to the exit is getting shorter.
        LastRouteProblem = "";
        UpdateProgressSpeed();

        Threat = fis.Evaluate(BackwardRatio, TimeSinceThreat, Mathf.Clamp(ProgressSpeed, 0f, SpeedMax), Activity);
        Current = MixEffects(Threat);

        // Patrol: chance to head for the waypoint closest to the player (none before the first encounter).
        float node = WaitingForFirstEncounter ? 0f : Current.nearNodeChance / 100f;
        foreach (MonsterAI m in monsters)
            if (m != null) m.NearPlayerNodeChance = node;
    }

    /// <summary>
    /// Kecepatan Progres = (route length at the start of the window - route length now) / elapsed time.
    /// Uses play time only (pause / reading / jumpscare don't count). If the route can't be computed
    /// this time, the previous value is kept. Less than 2 s of data = 0 (start of the game).
    /// </summary>
    void UpdateProgressSpeed()
    {
        RouteLength = RouteLengthToExit(player.transform.position);
        if (RouteLength < 0f) return;

        routeSamples.Add(new Vector2(playTime, RouteLength));
        // Keep one sample at or before the window start, so the window is always full length.
        while (routeSamples.Count > 2 && routeSamples[1].x <= playTime - progressWindowSeconds)
            routeSamples.RemoveAt(0);

        Vector2 oldest = routeSamples[0];
        float dt = playTime - oldest.x;
        ProgressSpeed = dt >= 2f ? (oldest.y - RouteLength) / dt : 0f;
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

    /// <summary>Why the last route to the exit failed (shown in the debug overlay). Empty = OK.</summary>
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

    /// <summary>Output set (0 = Rendah .. 3 = Sangat Tinggi) the threat belongs to most.</summary>
    public int DominantLevel(float threat)
    {
        int best = 0; float bestMu = -1f;
        for (int k = 0; k < 4; k++)
        {
            float mu = outThreat != null ? outThreat.sets[k].Membership(threat) : 0f;
            if (mu > bestMu) { bestMu = mu; best = k; }
        }
        return best;
    }

    /// <summary>
    /// The effect settings for a crisp threat: average of the per-set settings, weighted by how much the
    /// threat belongs to each output set. Falls back to the first set (Rendah) if it belongs to none.
    /// </summary>
    public ThreatEffect MixEffects(float threat)
    {
        if (effects == null || effects.Length != 4) effects = DefaultEffects();
        float w, sum = 0f, action = 0f, node = 0f, interval = 0f;
        for (int k = 0; k < 4; k++)
        {
            w = outThreat != null ? outThreat.sets[k].Membership(threat) : (k == 0 ? 1f : 0f);
            if (w <= 0f) continue;
            sum += w;
            action += w * effects[k].actionChance;
            node += w * effects[k].nearNodeChance;
            interval += w * effects[k].rollInterval;
        }
        if (sum <= 0f)
        {
            ThreatEffect e = effects[0];
            return new ThreatEffect("Campuran", e.actionChance, e.nearNodeChance, e.rollInterval, e.maxAmbushRolls);
        }
        int dominant = DominantLevel(threat);
        return new ThreatEffect("Campuran", action / sum, node / sum, interval / sum, effects[dominant].maxAmbushRolls);
    }

    /// <summary>
    /// Every Current.rollInterval seconds, roll once with Current.actionChance (if no action is in progress,
    /// the ambush cooldown is over and the dominant output set still has rolls left since the last encounter).
    /// Each set has its own roll budget, so rolls at a low threat don't use up the rolls of a higher one.
    /// A successful roll starts an action: cue first, ambush cueLeadTime seconds later (see StartAction).
    /// </summary>
    void Act()
    {
        if (pending) return;
        ThreatEffect e = Current;
        rollTimer -= evaluateInterval;
        if (rollTimer > 0f) return;
        rollTimer = e.rollInterval;

        int level = DominantLevel(Threat);
        if (e.actionChance <= 0f || ambushRollsUsed[level] >= effects[level].maxAmbushRolls
            || Time.time - lastAmbushTime < ambushCooldown) return;

        ambushRollsUsed[level]++;
        if (Random.value * 100f < e.actionChance) StartAction();
    }

    // ---------------- Actions (cue + ambush, always together) ----------------

    /// <summary>
    /// Picks a hidden spawn spot ahead of the player for a free monster, plays the cue sound there and
    /// schedules the ambush at the same spot cueLeadTime seconds later. Nothing happens (no cue either)
    /// if there is no free monster or no valid spot, so a cue always means an ambush follows.
    /// </summary>
    void StartAction()
    {
        MonsterAI monster = PickAmbushMonster();
        if (monster == null) { Log("Action skipped: no free monster (all lit or chasing)."); return; }

        List<Vector3> spots = RouteCandidates(true, out string why);
        if (spots.Count == 0) { Log("Action skipped: " + why + "."); return; }
        Shuffle(spots);
        foreach (Vector3 p in spots)
        {
            if (!IsValidSpawn(p, monster)) continue;
            PlayCue(p);
            pending = true;
            pendingSpot = p;
            pendingTime = Time.time + cueLeadTime;
            lastAction = $"CUE @ {Time.time:0}s, ambush dalam {cueLeadTime:0.0}s";
            Log($"Cue: monster sound at the spawn spot, ambush in {cueLeadTime:0.0}s (threat {Threat:0}, ratio {BackwardRatio:0.00}, time {TimeSinceThreat:0}s).");
            if (cueLeadTime <= 0f) FinishAction();
            return;
        }
        Log("Action skipped: no hidden spot on the route to the exit.");
    }

    /// <summary>
    /// The ambush part of an action. Uses the cue spot if it is still hidden from the player, otherwise the
    /// valid spot closest to it. The monster is picked again (the first one may have been lit meanwhile).
    /// </summary>
    void FinishAction()
    {
        pending = false;
        MonsterAI monster = PickAmbushMonster();
        if (monster == null) { Log("Ambush after cue failed: no free monster (all lit or chasing)."); lastAction = "CUE tanpa ambush (monster tidak bebas)"; return; }

        Vector3 spot = pendingSpot;
        if (!IsValidSpawn(spot, monster))
        {
            List<Vector3> spots = RouteCandidates(false, out _);
            spots.Sort((a, b) => (a - pendingSpot).sqrMagnitude.CompareTo((b - pendingSpot).sqrMagnitude));
            bool found = false;
            foreach (Vector3 p in spots)
                if (IsValidSpawn(p, monster)) { spot = p; found = true; break; }
            if (!found) { Log("Ambush after cue failed: the spot is visible now and no other hidden spot."); lastAction = "CUE tanpa ambush (titik terlihat)"; return; }
        }

        if (monster.Ambush(spot))
        {
            lastAmbushTime = Time.time;
            lastAction = $"CUE + AMBUSH: {monster.name} @ {Time.time:0}s";
            Log($"Ambush: {monster.name} appeared at the cue spot (threat {Threat:0}).");
        }
        else Log("Ambush after cue failed: could not place the monster on the NavMesh.");
    }

    void PlayCue(Vector3 spot)
    {
        AudioClip clip = null;
        foreach (MonsterAI m in monsters)
        {
            MonsterAudio a = m != null ? m.GetComponent<MonsterAudio>() : null;
            if (a != null && a.nearLoop != null) { clip = a.nearLoop; break; }
        }
        if (clip == null) { Log("Cue sound missing: no MonsterAudio.nearLoop clip found."); return; }

        float duration = Mathf.Max(cueDuration, cueLeadTime);
        cueSource.transform.position = spot + Vector3.up * 1.6f;
        cueSource.clip = clip;
        cueSource.volume = cueVolume;
        cueSource.time = Random.Range(0f, Mathf.Max(0f, clip.length - duration));
        cueSource.Play();
        cueStopTime = Time.time + duration;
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

    // ---------------- Debug overlay (O) ----------------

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

        Line(ref x, ref y, $"<b>FUZZY DIRECTOR</b>  (O)   Metode: <b><color=#66ddff>{method}</color></b>  (I = ganti)");
        Line(ref x, ref y, $"Rasio Belakang: <b>{BackwardRatio:0.00}</b>   " + Memberships(inRatio, BackwardRatio));
        Line(ref x, ref y, $"Waktu Sejak Ancaman: <b>{TimeSinceThreat:0.0}s</b>   " + Memberships(inTime, TimeSinceThreat));
        if (WaitingForFirstEncounter) Line(ref x, ref y, "<color=#ffcc66>Menunggu pertemuan pertama dengan monster (tidak ada aksi)</color>");
        Line(ref x, ref y, $"Kecepatan Progres: <b>{ProgressSpeed:0.00} m/s</b> (rute {RouteLength:0} m)   " + Memberships(inProgress, Mathf.Clamp(ProgressSpeed, 0f, SpeedMax)));
        Line(ref x, ref y, $"Aktivitas Gerak: <b>{Activity:0.00}</b>   " + Memberships(inActivity, Activity));
        if (!string.IsNullOrEmpty(LastRouteProblem)) Line(ref x, ref y, $"<color=#ff7777>Rute: {LastRouteProblem}</color>");
        y += 4f;

        Line(ref x, ref y, "<b>Aturan aktif</b>  (Rasio, Waktu, Kecepatan, Aktivitas)");
        for (int i = 0; i < fis.rules.Count; i++)
        {
            FuzzyRule r = fis.rules[i];
            if (r.strength <= 0f) continue;
            string z = method == FuzzyMethod.Mamdani ? "" : $"  z={r.crispOutput:0}";
            Line(ref x, ref y, $"  R{i + 1}  {r.strength:0.00}  {r.antecedents[0].name}, {r.antecedents[1].name}, {r.antecedents[2].name}, {r.antecedents[3].name}  =>  {r.consequent.name}{z}");
        }
        y += 4f;

        // Mamdani: aggregated output shape + centroid. Sugeno / Tsukamoto: one bar per rule at its z, height = strength.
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
        else
        {
            GUI.color = new Color(1f, 0.55f, 0.2f, 0.9f);
            foreach (FuzzyRule r in fis.rules)
            {
                if (r.strength <= 0f) continue;
                float hgt = r.strength * graph.height;
                GUI.DrawTexture(new Rect(graph.x + graph.width * r.crispOutput / 100f - 1.5f, graph.yMax - hgt, 3f, hgt), white);
            }
        }
        GUI.color = Color.cyan;
        GUI.DrawTexture(new Rect(graph.x + graph.width * Threat / 100f - 1f, graph.y, 2f, graph.height), white);
        GUI.color = Color.white;
        y += graph.height + 4f;

        ThreatEffect e = Current;
        Line(ref x, ref y, $"Efek: <color=#ff7777>aksi (cue + ambush) {e.actionChance:0}%</color>   node dekat pemain {e.nearNodeChance:0}%");
        int lv = DominantLevel(Threat);
        Line(ref x, ref y, $"Undian tiap {e.rollInterval:0.0}s   sisa undian {effects[lv].name}: {Mathf.Max(0, effects[lv].maxAmbushRolls - ambushRollsUsed[lv])}/{effects[lv].maxAmbushRolls}");
        Line(ref x, ref y, pending ? $"<color=#ffff66>Cue berbunyi, monster muncul dalam {Mathf.Max(0f, pendingTime - Time.time):0.0}s</color>"
                                   : $"Cooldown aksi: {Mathf.Max(0f, ambushCooldown - (Time.time - lastAmbushTime)):0}s");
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
