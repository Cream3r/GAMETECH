using UnityEngine;

/// <summary>
/// Monster sounds.
///  - MonsterNear: 3D loop stuck to the monster, louder the closer you are.
///  - MonsterScream: plays when the monster starts chasing (with a cooldown so it doesn't spam).
/// Put this on the monster (same object as MonsterAI).
/// </summary>
[RequireComponent(typeof(MonsterAI))]
public class MonsterAudio : MonoBehaviour
{
    [Header("Near (3D loop)")]
    public AudioClip nearLoop;
    [Range(0f, 1f)] public float nearVolume = 0.8f;
    [Tooltip("Full volume closer than this (m).")]
    public float nearMinDistance = 3f;
    [Tooltip("Silent further than this (m).")]
    public float nearMaxDistance = 25f;

    [Header("Scream when chase starts")]
    public AudioClip chaseScream;
    [Range(0f, 1f)] public float screamVolume = 1f;
    public float screamMaxDistance = 45f;
    [Tooltip("Seconds before it can scream again.")]
    public float screamCooldown = 15f;

    MonsterAI ai;
    AudioSource nearSource;
    AudioSource screamSource;
    float lastScreamTime = -999f;

    void Awake()
    {
        ai = GetComponent<MonsterAI>();
        nearSource = CreateSource("Near Sound", nearMinDistance, nearMaxDistance);
        nearSource.clip = nearLoop;
        nearSource.loop = true;
        nearSource.volume = nearVolume;
        screamSource = CreateSource("Scream Sound", 4f, screamMaxDistance);
    }

    AudioSource CreateSource(string name, float min, float max)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.6f;
        AudioSource s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.spatialBlend = 1f;                       // 3D
        s.rolloffMode = AudioRolloffMode.Linear;   // predictable "audible from X m"
        s.minDistance = min;
        s.maxDistance = max;
        s.dopplerLevel = 0f;
        return s;
    }

    void OnEnable()
    {
        if (ai != null) ai.ChaseStarted += OnChaseStarted;
        if (nearSource != null && nearLoop != null)
        {
            nearSource.time = Random.Range(0f, nearLoop.length); // two monsters don't sound in sync
            nearSource.Play();
        }
    }

    void OnDisable()
    {
        if (ai != null) ai.ChaseStarted -= OnChaseStarted;
    }

    void OnChaseStarted()
    {
        if (chaseScream == null || Time.time - lastScreamTime < screamCooldown) return;
        lastScreamTime = Time.time;
        screamSource.PlayOneShot(chaseScream, screamVolume);
    }

    /// <summary>Silence everything (used by the jumpscare, which plays its own scream).</summary>
    public void StopAll()
    {
        if (nearSource != null) nearSource.Stop();
        if (screamSource != null) screamSource.Stop();
        enabled = false;
    }
}
