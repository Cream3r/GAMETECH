using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

/// <summary>
/// Jumpscare: when the monster catches the player (MonsterAI calls Trigger()),
///  - everything stops (player, all monsters, their sounds),
///  - the monster turns to the player and plays the Zombie Scream animation + scream sound,
///  - the player's camera flies to the monster's face and stays locked on it (with shake and a face light),
///  - then the Game Over screen appears.
/// Put this on the monster (same object as MonsterAI).
/// Tip: tick "Debug Key J" and press J in Play mode to test/tune the camera without being caught.
/// </summary>
[DefaultExecutionOrder(1000)] // after CameraHeadBob / PlayerMovement
public class MonsterJumpscare : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }

    [Header("Animation & Sound")]
    public AnimationClip screamAnimation;
    public AudioClip screamSound;
    [Range(0f, 1f)] public float screamVolume = 1f;
    [Tooltip("Seconds before the Game Over screen. 0 = length of the scream animation.")]
    public float duration = 0f;

    [Header("Camera on the monster's face")]
    [Tooltip("How far in front of the face the camera sits (m).")]
    public float faceDistance = 0.9f;
    [Tooltip("Camera height relative to the head bone (m). Negative = a bit lower, looking up at the face.")]
    public float cameraHeightOffset = -0.05f;
    [Tooltip("Where the camera looks, relative to the head bone (m).")]
    public float lookHeightOffset = 0.05f;
    [Tooltip("How fast the camera snaps to the face. Higher = more sudden.")]
    public float snapSpeed = 18f;
    public float cameraFieldOfView = 60f;
    [Tooltip("0 = camera stays perfectly still at the face (stable). 1 = camera follows every head movement of the animation.")]
    [Range(0f, 1f)] public float followHeadMovement = 0f;

    [Header("Shake")]
    public float shakePosition = 0.03f;
    public float shakeRotation = 2f;
    public float shakeFrequency = 25f;

    [Header("Face light (so the face is visible in the dark)")]
    public bool addFaceLight = true;
    public Color faceLightColor = new Color(1f, 0.85f, 0.75f);
    public float faceLightIntensity = 3f;
    public float faceLightRange = 4f;

    [Header("Debug")]
    [Tooltip("Press J in Play mode to trigger this jumpscare (for tuning the camera).")]
    public bool debugKeyJ = false;

    MonsterAI ai;
    Animator animator;
    Transform head;
    Transform playerRoot;
    Camera cam;
    PlayableGraph graph;
    bool running;
    float startTime;
    Vector3 startHeadLocal; // head position at the start, relative to the monster
    Vector3 startForward;

    void Awake()
    {
        ai = GetComponent<MonsterAI>();
        animator = ai != null && ai.animator != null ? ai.animator : GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
    }

    void OnEnable() => IsPlaying = false;

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Debug key only exists in the Editor and in Development Builds, never in a normal build.
        if (debugKeyJ && !IsPlaying && Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame)
            Trigger();
#endif
    }

    public void Trigger()
    {
        if (IsPlaying) return;
        IsPlaying = true;
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        // --- Find the player & camera ---
        PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
        playerRoot = pm != null ? pm.transform : (ai != null ? ai.player : null);
        cam = playerRoot != null ? playerRoot.GetComponentInChildren<Camera>() : Camera.main;
        if (cam == null) cam = Camera.main;

        // --- Stop everything ---
        foreach (MonsterAI m in FindObjectsByType<MonsterAI>(FindObjectsSortMode.None)) m.StopAI();
        foreach (MonsterAudio a in FindObjectsByType<MonsterAudio>(FindObjectsSortMode.None)) a.StopAll();
        if (playerRoot != null)
        {
            if (pm != null) pm.enabled = false;
            foreach (CameraHeadBob b in playerRoot.GetComponentsInChildren<CameraHeadBob>()) b.enabled = false;
            foreach (PlayerFootsteps f in playerRoot.GetComponentsInChildren<PlayerFootsteps>()) f.StopAll();
            foreach (Flashlight f in playerRoot.GetComponentsInChildren<Flashlight>()) f.enabled = false; // no more toggling
        }
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        if (agent != null) agent.updatePosition = false;

        // --- Monster faces the player ---
        if (playerRoot != null)
        {
            Vector3 toPlayer = playerRoot.position - transform.position;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(toPlayer);
        }

        // Remember where the face is now, so the camera can stay there even if the animation moves the head.
        Vector3 headNow = head != null ? head.position : transform.position + Vector3.up * 1.8f;
        startHeadLocal = transform.InverseTransformPoint(headNow);
        startForward = transform.forward;

        // --- Animation ---
        if (animator != null && screamAnimation != null)
        {
            animator.speed = 1f;
            AnimationPlayableUtilities.PlayClip(animator, screamAnimation, out graph);
        }

        // --- Sound (2D, right in your ears) ---
        if (screamSound != null && cam != null)
        {
            AudioSource s = cam.gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0f;
            s.playOnAwake = false;
            s.PlayOneShot(screamSound, screamVolume);
        }

        // --- Camera setup ---
        if (cam != null)
        {
            cam.nearClipPlane = 0.03f;
            cam.fieldOfView = cameraFieldOfView;
            if (addFaceLight)
            {
                Light l = new GameObject("Jumpscare Face Light").AddComponent<Light>();
                l.transform.SetParent(cam.transform, false);
                l.type = LightType.Point;
                l.color = faceLightColor;
                l.intensity = faceLightIntensity;
                l.range = faceLightRange;
                l.shadows = LightShadows.None;
            }
        }

        if (cam != null)
        {
            camBasePos = cam.transform.position;
            camBaseRot = cam.transform.rotation;
        }
        running = true;
        startTime = Time.time;

        float wait = duration > 0f ? duration : (screamAnimation != null ? screamAnimation.length : 3f);
        yield return new WaitForSeconds(wait);

        GameOverScreen.Show();
    }

    void LateUpdate()
    {
        if (!running || cam == null) return;

        // Stable point = where the head was when the jumpscare started.
        Vector3 stableHead = transform.TransformPoint(startHeadLocal);
        Vector3 liveHead = head != null ? head.position : stableHead;
        Vector3 headPos = Vector3.Lerp(stableHead, liveHead, followHeadMovement);
        Vector3 forward = startForward;

        Vector3 targetPos = headPos + forward * faceDistance + Vector3.up * cameraHeightOffset;
        Vector3 lookAt = headPos + Vector3.up * lookHeightOffset;

        // Shake
        float t = (Time.time - startTime) * shakeFrequency;
        Vector3 shake = new Vector3(Noise(t, 1f), Noise(t, 2f), 0f) * shakePosition;
        Vector3 shakeRot = new Vector3(Noise(t, 3f), Noise(t, 4f), Noise(t, 5f)) * shakeRotation;

        // Smooth the base pose separately, then add shake on top (so shake never makes it drift).
        float k = 1f - Mathf.Exp(-snapSpeed * Time.deltaTime);
        camBasePos = Vector3.Lerp(camBasePos, targetPos, k);
        camBaseRot = Quaternion.Slerp(camBaseRot, Quaternion.LookRotation(lookAt - targetPos), k);

        Transform c = cam.transform;
        c.rotation = camBaseRot * Quaternion.Euler(shakeRot);
        c.position = camBasePos + c.TransformVector(shake);
    }

    Vector3 camBasePos;
    Quaternion camBaseRot;

    static float Noise(float t, float seed) => Mathf.PerlinNoise(t, seed) * 2f - 1f;

    void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }

    void OnDrawGizmosSelected()
    {
        Animator a = GetComponentInChildren<Animator>();
        Transform h = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
        Vector3 headPos = h != null ? h.position : transform.position + Vector3.up * 1.8f;
        Vector3 camPos = headPos + transform.forward * faceDistance + Vector3.up * cameraHeightOffset;
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(camPos, 0.08f);
        Gizmos.DrawLine(camPos, headPos + Vector3.up * lookHeightOffset);
    }
}
