using UnityEngine;

/// <summary>
/// Put this on the "Finish" object. When the player walks into it:
/// everything stops (player, monsters, sounds) and the "YOU ESCAPED" end screen appears,
/// showing how long the escape took.
/// The collider is switched to a trigger at start so the player can walk into it.
/// </summary>
[RequireComponent(typeof(Collider))]
public class FinishZone : MonoBehaviour
{
    [Tooltip("Turn the collider into a trigger at start (needed so the player can walk into it).")]
    public bool makeTrigger = true;
    [Tooltip("Hide the Finish object's own mesh (e.g. if it's just an invisible zone).")]
    public bool hideMesh = false;
    [Tooltip("Show the time it took on the end screen.")]
    public bool showTime = true;

    bool finished;

    void Awake()
    {
        Collider col = GetComponent<Collider>();
        if (makeTrigger) col.isTrigger = true;
        if (hideMesh)
        {
            Renderer r = GetComponent<Renderer>();
            if (r != null) r.enabled = false;
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (finished || MonsterJumpscare.IsPlaying) return;
        PlayerMovement player = other.GetComponentInParent<PlayerMovement>();
        if (player == null) return;
        finished = true;

        // Stop the world.
        foreach (MonsterAI m in FindObjectsByType<MonsterAI>(FindObjectsSortMode.None)) m.StopAI();
        foreach (MonsterAudio a in FindObjectsByType<MonsterAudio>(FindObjectsSortMode.None)) a.StopAll();
        foreach (MonsterJumpscare j in FindObjectsByType<MonsterJumpscare>(FindObjectsSortMode.None)) j.enabled = false;
        player.enabled = false;
        foreach (PlayerFootsteps f in player.GetComponentsInChildren<PlayerFootsteps>()) f.StopAll();
        foreach (CameraHeadBob b in player.GetComponentsInChildren<CameraHeadBob>()) b.enabled = false;
        foreach (Minimap m in player.GetComponentsInChildren<Minimap>()) m.enabled = false;

        string subtitle = null;
        if (showTime)
        {
            int seconds = Mathf.FloorToInt(Time.timeSinceLevelLoad);
            subtitle = $"Time: {seconds / 60}:{seconds % 60:00}";
        }
        GameOverScreen.ShowEscaped(subtitle);
    }
}
