using System.Collections.Generic;
using System.Text.RegularExpressions;
using Unity.AI.Navigation;
using Unity.AI.Navigation.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Maze Builder
/// Builds the maze from Assets/Maze/maze_layout.txt in the open scene using the Wall prefab
/// (same wall as Test bot: 10 m tall, 1 m thick, Brick 2 material).
/// Running it again rebuilds the maze (the old "Maze" object is replaced).
/// </summary>
public class MazeBuilder : EditorWindow
{
    TextAsset layout;
    GameObject wallPrefab;
    Material floorMaterial;
    float cellSize = 7f;        // Test bot walls are ~6.9 m apart
    float wallThickness = 1f;
    float wallHeight = 10f;
    Vector3 mazeCenter = Vector3.zero;
    float floorMargin = 2f;     // extra floor (in cells) around the maze
    bool deleteOldCubes = true;
    bool movePlayerToEntrance = true;
    bool bakeNavMesh = true;

    static readonly Regex OldCubeName = new Regex(@"^Cube( \(\d+\))?$");

    [MenuItem("Tools/Maze Horror/Maze Builder")]
    static void Open()
    {
        MazeBuilder w = GetWindow<MazeBuilder>("Maze Builder");
        w.LoadDefaults();
    }

    void LoadDefaults()
    {
        if (layout == null) layout = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Maze/maze_layout.txt");
        if (wallPrefab == null) wallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Wall.prefab");
        if (floorMaterial == null)
            floorMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Brick Texture LITE/Textures/S1_Black_White/Materials/Plane 3D_lambert1_MetallicSmoothness.mat");
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);
        layout = (TextAsset)EditorGUILayout.ObjectField("Maze Layout", layout, typeof(TextAsset), false);
        wallPrefab = (GameObject)EditorGUILayout.ObjectField("Wall Prefab", wallPrefab, typeof(GameObject), false);
        floorMaterial = (Material)EditorGUILayout.ObjectField("Floor Material", floorMaterial, typeof(Material), false);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Size", EditorStyles.boldLabel);
        cellSize = EditorGUILayout.FloatField("Cell Size (m)", cellSize);
        wallThickness = EditorGUILayout.FloatField("Wall Thickness (m)", wallThickness);
        wallHeight = EditorGUILayout.FloatField("Wall Height (m)", wallHeight);
        mazeCenter = EditorGUILayout.Vector3Field("Maze Center", mazeCenter);
        floorMargin = EditorGUILayout.FloatField("Floor Margin (cells)", floorMargin);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Options", EditorStyles.boldLabel);
        deleteOldCubes = EditorGUILayout.Toggle("Delete old 'Cube (n)' walls", deleteOldCubes);
        movePlayerToEntrance = EditorGUILayout.Toggle("Move Player to bottom entrance", movePlayerToEntrance);
        bakeNavMesh = EditorGUILayout.Toggle("Bake NavMesh", bakeNavMesh);

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(layout == null || wallPrefab == null))
        {
            if (GUILayout.Button("Build Maze In Open Scene", GUILayout.Height(32)))
                Build();
        }
        EditorGUILayout.HelpBox("Everything is undoable (Ctrl+Z). Save the scene afterwards.", MessageType.Info);
    }

    // ------------------------------------------------------------

    void Build()
    {
        if (!ParseLayout(layout.text, out bool[,] H, out bool[,] V, out int cols, out int rows))
        {
            Debug.LogError("Maze Builder: could not read the layout file.");
            return;
        }

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Build Maze");
        int group = Undo.GetCurrentGroup();

        // Remove old stuff.
        int removed = 0;
        if (deleteOldCubes)
        {
            List<GameObject> old = new List<GameObject>();
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (OldCubeName.IsMatch(t.name) && t.GetComponent<MeshRenderer>() != null) old.Add(t.gameObject);
            if (old.Count > 0 &&
                !EditorUtility.DisplayDialog("Maze Builder", $"Delete {old.Count} old 'Cube (n)' walls?", "Delete", "Cancel"))
                return;
            foreach (GameObject g in old)
            {
                if (g == null) continue; // already removed with its parent
                Undo.DestroyObjectImmediate(g);
                removed++;
            }
        }
        GameObject previous = GameObject.Find("Maze");
        if (previous != null) Undo.DestroyObjectImmediate(previous);

        float width = cols * cellSize;
        float depth = rows * cellSize;
        float half = wallThickness * 0.5f;

        GameObject root = new GameObject("Maze");
        Undo.RegisterCreatedObjectUndo(root, "Build Maze");
        root.transform.position = mazeCenter;
        Transform walls = new GameObject("Walls").transform;
        walls.SetParent(root.transform, false);

        // Node positions (local to root). Column 0 = left (-X), row 0 = top (+Z).
        float NodeX(int i) => -width * 0.5f + i * cellSize;
        float NodeZ(int j) => depth * 0.5f - j * cellSize;

        bool HorizontalTouches(int i, int j) =>
            (i - 1 >= 0 && H[j, i - 1]) || (i < cols && H[j, i]);

        int wallCount = 0;

        // Horizontal runs (along X).
        for (int j = 0; j <= rows; j++)
        {
            int i = 0;
            while (i < cols)
            {
                if (!H[j, i]) { i++; continue; }
                int a = i;
                while (i < cols && H[j, i]) i++;
                int b = i;
                float x0 = NodeX(a) - half, x1 = NodeX(b) + half;
                SpawnWall(walls, new Vector3((x0 + x1) * 0.5f, wallHeight * 0.5f, NodeZ(j)), x1 - x0, false,
                    $"Wall H{j} ({a}-{b})");
                wallCount++;
            }
        }

        // Vertical runs (along Z). They stop at horizontal walls' faces (no overlapping faces = no flicker).
        for (int i = 0; i <= cols; i++)
        {
            int j = 0;
            while (j < rows)
            {
                if (!V[j, i]) { j++; continue; }
                int a = j;
                while (j < rows && V[j, i]) j++;
                int b = j;
                float zTop = NodeZ(a) + (HorizontalTouches(i, a) ? -half : half);
                float zBottom = NodeZ(b) + (HorizontalTouches(i, b) ? half : -half);
                if (zTop - zBottom <= 0.01f) continue;
                SpawnWall(walls, new Vector3(NodeX(i), wallHeight * 0.5f, (zTop + zBottom) * 0.5f), zTop - zBottom, true,
                    $"Wall V{i} ({a}-{b})");
                wallCount++;
            }
        }

        // Floor.
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.SetParent(root.transform, false);
        float margin = floorMargin * cellSize * 2f;
        floor.transform.localPosition = new Vector3(0f, -0.5f, 0f);
        floor.transform.localScale = new Vector3(width + margin, 1f, depth + margin);
        if (floorMaterial != null) floor.GetComponent<MeshRenderer>().sharedMaterial = floorMaterial;
        WallTextureTiling ft = floor.AddComponent<WallTextureTiling>();
        ft.mode = WallTextureTiling.Mode.Floor;
        ft.tilesPerMeter = new Vector2(0.25f, 0.25f);
        ft.Apply();

        // Player at the bottom entrance, facing into the maze.
        string playerInfo = "";
        if (movePlayerToEntrance)
        {
            int entrance = -1;
            for (int i = 0; i < cols; i++) if (!H[rows, i]) { entrance = i; break; }
            PlayerMovement player = FindFirstObjectByType<PlayerMovement>();
            if (player != null && entrance >= 0)
            {
                Undo.RecordObject(player.transform, "Move Player");
                Vector3 local = new Vector3(NodeX(entrance) + cellSize * 0.5f, 0f, NodeZ(rows) - cellSize * 0.5f);
                Vector3 pos = root.transform.TransformPoint(local);
                pos.y = Mathf.Max(player.transform.position.y, 1.1f);
                player.transform.SetPositionAndRotation(pos, Quaternion.identity);
                playerInfo = $" Player moved to the bottom entrance (column {entrance}).";
            }
            else playerInfo = " (No PlayerMovement found in the scene, player not moved.)";
        }

        // NavMesh for the monster.
        if (bakeNavMesh)
        {
            NavMeshSurface surface = Undo.AddComponent<NavMeshSurface>(root);
            surface.collectObjects = CollectObjects.Children;
            NavMeshAssetManager.instance.StartBakingSurfaces(new Object[] { surface });
        }

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
        Debug.Log($"Maze Builder: built {wallCount} walls ({width} x {depth} m), removed {removed} old cubes.{playerInfo} Save the scene.");
    }

    void SpawnWall(Transform parent, Vector3 localPos, float length, bool alongZ, string name)
    {
        GameObject wall = (GameObject)PrefabUtility.InstantiatePrefab(wallPrefab, parent);
        wall.name = name;
        wall.transform.localPosition = localPos;
        wall.transform.localRotation = alongZ ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
        wall.transform.localScale = new Vector3(length, wallHeight, wallThickness);
        WallTextureTiling tiling = wall.GetComponent<WallTextureTiling>();
        if (tiling == null) tiling = wall.AddComponent<WallTextureTiling>();
        tiling.Apply();
    }

    /// <summary>
    /// Layout format: lines "H 0101..." (rows+1 lines, cols chars, 1 = wall on that cell's top edge)
    /// and "V 0101..." (rows lines, cols+1 chars, 1 = wall on that cell's left edge).
    /// </summary>
    static bool ParseLayout(string text, out bool[,] H, out bool[,] V, out int cols, out int rows)
    {
        List<string> h = new List<string>(), v = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("H ")) h.Add(line.Substring(2).Trim());
            else if (line.StartsWith("V ")) v.Add(line.Substring(2).Trim());
        }
        rows = v.Count;
        cols = h.Count > 0 ? h[0].Length : 0;
        H = new bool[rows + 1, cols];
        V = new bool[rows, cols + 1];
        if (rows == 0 || cols == 0 || h.Count != rows + 1) return false;
        for (int j = 0; j <= rows; j++)
            for (int i = 0; i < cols; i++) H[j, i] = h[j][i] == '1';
        for (int j = 0; j < rows; j++)
        {
            if (v[j].Length != cols + 1) return false;
            for (int i = 0; i <= cols; i++) V[j, i] = v[j][i] == '1';
        }
        return true;
    }
}
