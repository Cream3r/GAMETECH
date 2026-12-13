using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Add Fuzzy Director (in the open scene, meant for SampleScene).
/// Creates a "Fuzzy Director" object and fills in the player, camera, exit and monsters.
/// </summary>
public static class FuzzyDirectorSetup
{
    [MenuItem("Tools/Maze Horror/Add Fuzzy Director")]
    static void Add()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "SampleScene" &&
            !EditorUtility.DisplayDialog("Fuzzy Director",
                $"The open scene is '{scene.name}', not 'SampleScene'. Add the Fuzzy Director here anyway?", "Add", "Cancel"))
            return;

        FuzzyDirector director = Object.FindFirstObjectByType<FuzzyDirector>();
        if (director == null)
        {
            GameObject go = new GameObject("Fuzzy Director");
            Undo.RegisterCreatedObjectUndo(go, "Add Fuzzy Director");
            director = Undo.AddComponent<FuzzyDirector>(go);
        }

        Undo.RecordObject(director, "Setup Fuzzy Director");
        PlayerMovement player = Object.FindFirstObjectByType<PlayerMovement>();
        director.player = player;
        if (player != null && player.cameraTransform != null) director.playerCamera = player.cameraTransform.GetComponent<Camera>();
        FinishZone finish = Object.FindFirstObjectByType<FinishZone>();
        if (finish != null) director.exit = finish.transform;
        director.monsters = Object.FindObjectsByType<MonsterAI>(FindObjectsSortMode.InstanceID);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = director.gameObject;

        string missing = "";
        if (director.player == null) missing += " player";
        if (director.playerCamera == null) missing += " camera";
        if (director.exit == null) missing += " exit(FinishZone)";
        if (director.monsters.Length == 0) missing += " monsters";
        Debug.Log($"Fuzzy Director ready: {director.monsters.Length} monster(s)." +
                  (missing.Length > 0 ? " Not found, set by hand:" + missing : "") + " Save the scene. O in Play mode shows the overlay, I switches the method.");
    }
}
