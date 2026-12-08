using UnityEngine;

/// <summary>
/// Player footstep sound (Footsteps_Run loop: run sound, played slower and quieter when walking).
/// Running = normal speed and volume. Walking = slower and quieter. Standing = silent.
/// Put this on the Player (same object as PlayerMovement).
/// </summary>
[RequireComponent(typeof(PlayerMovement))]
public class PlayerFootsteps : MonoBehaviour
{
    public AudioClip footstepLoop;

    [Header("Run")]
    [Range(0f, 1f)] public float runVolume = 0.7f;
    public float runPitch = 1f;

    [Header("Walk")]
    [Range(0f, 1f)] public float walkVolume = 0.3f;
    public float walkPitch = 0.7f;

    [Tooltip("How fast the sound fades in/out.")]
    public float fadeSpeed = 6f;

    PlayerMovement movement;
    CharacterController controller;
    AudioSource source;

    void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        controller = GetComponent<CharacterController>();
        source = gameObject.AddComponent<AudioSource>();
        source.clip = footstepLoop;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f; // 2D: it's your own feet
        source.volume = 0f;
    }

    void Update()
    {
        if (footstepLoop == null) return;

        bool grounded = controller == null || controller.isGrounded;
        bool moving = movement.enabled && movement.IsMoving && grounded;
        bool running = moving && movement.IsRunning;

        float targetVolume = moving ? (running ? runVolume : walkVolume) : 0f;
        source.volume = Mathf.MoveTowards(source.volume, targetVolume, fadeSpeed * Time.deltaTime);
        source.pitch = Mathf.MoveTowards(source.pitch, running ? runPitch : walkPitch, fadeSpeed * Time.deltaTime);

        if (source.volume > 0.001f && !source.isPlaying) source.Play();
        else if (source.volume <= 0.001f && source.isPlaying) source.Pause();
    }

    /// <summary>Silence footsteps (used by the jumpscare).</summary>
    public void StopAll()
    {
        if (source != null) source.Stop();
        enabled = false;
    }
}
