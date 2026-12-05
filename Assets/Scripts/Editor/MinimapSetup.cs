using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Add Minimap To Player (in the open scene).
/// Menu: Tools > Maze Horror > Setup Finish (adds FinishZone to the "Finish" object).
/// </summary>
public static class MinimapSetup
{
    [MenuItem("Tools/Maze Horror/Setup Finish")]
    static void SetupFinish()
    {
        GameObject finish = GameObject.Find("Finish");
        if (finish == null)
        {
            EditorUtility.DisplayDialog("Finish", "No object named 'Finish' found in the open scene.", "OK");
            return;
        }
        if (finish.GetComponent<Collider>() == null) Undo.AddComponent<BoxCollider>(finish);
        if (finish.GetComponent<FinishZone>() == null) Undo.AddComponent<FinishZone>(finish);
        EditorSceneManager.MarkSceneDirty(finish.scene);
        Selection.activeGameObject = finish;
        Debug.Log("FinishZone added to 'Finish'. Walking into it shows the YOU ESCAPED screen.");
    }

    [MenuItem("Tools/Maze Horror/Add Minimap To Player")]
    static void Add()
    {
        PlayerMovement player = Object.FindFirstObjectByType<PlayerMovement>();
        if (player == null)
        {
            EditorUtility.DisplayDialog("Minimap", "No Player (PlayerMovement) found in the open scene.", "OK");
            return;
        }
        Minimap map = player.GetComponent<Minimap>();
        if (map == null) map = Undo.AddComponent<Minimap>(player.gameObject);
        GameObject finish = GameObject.Find("Finish");
        if (map.exit == null && finish != null)
        {
            Undo.RecordObject(map, "Set exit");
            map.exit = finish.transform;
        }
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Selection.activeGameObject = player.gameObject;
        Debug.Log("Minimap added to " + player.name + (map.exit != null ? " (exit: " + map.exit.name + ")." : " (no exit found, set it by hand)."));
    }
}
