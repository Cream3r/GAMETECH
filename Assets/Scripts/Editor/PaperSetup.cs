using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Setup Readable Papers
/// Makes papers readable in the open scene:
///  - the selected objects, or (if nothing is selected) every object named "Kertas..." or using a "Kertas..." material,
///  - gives each one a collider (thick enough to be clicked) and ReadablePaper,
///  - adds PaperInteractor (aim dot + "Click to read") to the Player.
/// </summary>
public static class PaperSetup
{
    [MenuItem("Tools/Maze Horror/Setup Readable Papers")]
    static void Setup()
    {
        List<GameObject> papers = new List<GameObject>();
        if (Selection.gameObjects.Length > 0)
            papers.AddRange(Selection.gameObjects);
        else
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (IsKertas(r) && !papers.Contains(r.gameObject)) papers.Add(r.gameObject);

        if (papers.Count == 0)
        {
            EditorUtility.DisplayDialog("Readable Papers",
                "No paper found. Select the paper object(s) in the Hierarchy and run this again.", "OK");
            return;
        }

        foreach (GameObject go in papers)
        {
            if (go.GetComponentInChildren<Collider>() == null)
            {
                BoxCollider box = Undo.AddComponent<BoxCollider>(go);
                MakeThick(box);
            }
            else if (go.TryGetComponent(out BoxCollider b)) { Undo.RecordObject(b, "Thicken"); MakeThick(b); }

            if (go.GetComponent<ReadablePaper>() == null) Undo.AddComponent<ReadablePaper>(go);
        }

        PlayerMovement player = Object.FindFirstObjectByType<PlayerMovement>();
        string playerMsg = "No Player (PlayerMovement) found: add PaperInteractor to the player by hand.";
        if (player != null)
        {
            if (player.GetComponent<PaperInteractor>() == null) Undo.AddComponent<PaperInteractor>(player.gameObject);
            playerMsg = "PaperInteractor is on " + player.name + ".";
        }

        EditorSceneManager.MarkSceneDirty(papers[0].scene);
        Selection.objects = papers.ToArray();
        Debug.Log("Readable papers set up: " + string.Join(", ", papers.ConvertAll(p => p.name)) + ". " + playerMsg + " Save the scene.");
    }

    static bool IsKertas(Renderer r)
    {
        if (r.gameObject.name.ToLower().Contains("kertas")) return true;
        foreach (Material m in r.sharedMaterials)
            if (m != null && m.name.ToLower().StartsWith("kertas")) return true;
        return false;
    }

    // A Quad / Plane gets a box with ~0 thickness, which is hard to hit. Give it about 2 cm.
    static void MakeThick(BoxCollider box)
    {
        Vector3 size = box.size;
        Vector3 s = box.transform.lossyScale;
        for (int i = 0; i < 3; i++)
        {
            float minLocal = 0.02f / Mathf.Max(0.0001f, Mathf.Abs(s[i]));
            if (size[i] < minLocal) size[i] = minLocal;
        }
        box.size = size;
    }
}
