using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

/// <summary>
/// Loads another scene when the Timeline finishes.
/// Put this on the same GameObject as the Playable Director.
///  - Automatic: loads the scene the moment the Timeline ends.
///  - Or call LoadNextScene() from a Signal Receiver at any time.
/// The scene must be in File > Build Profiles > Scene List.
/// </summary>
[RequireComponent(typeof(PlayableDirector))]
public class TimelineSceneLoader : MonoBehaviour
{
    [Tooltip("Exact name of the scene to load (as in the Build Profiles scene list).")]
    public string sceneName;

    [Tooltip("Load the scene automatically when the Timeline ends. Director Wrap Mode must be 'None'.")]
    public bool loadWhenTimelineEnds = true;

    [Tooltip("Load the next scene in the background while the Timeline plays, so the switch is instant.")]
    public bool preloadDuringTimeline = true;

    PlayableDirector director;
    AsyncOperation preload;
    bool loading;

    void Awake()
    {
        director = GetComponent<PlayableDirector>();
    }

    void OnEnable()
    {
        director.played += OnPlayed;
        director.stopped += OnStopped;
    }

    void OnDisable()
    {
        director.played -= OnPlayed;
        director.stopped -= OnStopped;
    }

    void Start()
    {
        // Play On Awake can start the Director before our 'played' listener exists.
        if (director.state == PlayState.Playing) OnPlayed(director);
    }

    void OnPlayed(PlayableDirector d)
    {
        if (!preloadDuringTimeline || preload != null || string.IsNullOrEmpty(sceneName)) return;
        preload = SceneManager.LoadSceneAsync(sceneName);
        if (preload != null) preload.allowSceneActivation = false; // wait until the Timeline is done
    }

    void OnStopped(PlayableDirector d)
    {
        if (loadWhenTimelineEnds) LoadNextScene();
    }

    /// <summary>Switch to the scene now. Can be called from a Signal Receiver.</summary>
    public void LoadNextScene()
    {
        if (loading) return;
        if (string.IsNullOrEmpty(sceneName))
        {
            Debug.LogError("TimelineSceneLoader: Scene Name is empty.", this);
            return;
        }
        loading = true;

        if (preload != null) preload.allowSceneActivation = true; // already loaded in the background
        else SceneManager.LoadScene(sceneName);
    }
}
