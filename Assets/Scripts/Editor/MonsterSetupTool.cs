using System.Collections.Generic;
using Unity.AI.Navigation;
using Unity.AI.Navigation.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Menu: Tools > Maze Horror > Setup Monsters
/// In the open scene:
///  1. Bakes a NavMesh over the whole level (player & monsters are ignored).
///  2. Spreads waypoints over the maze floor automatically.
///  3. Places 2 Monster prefabs far from the player, with the waypoints, sounds and jumpscare.
///  4. Adds footstep sound to the Player.
/// Running it again replaces the previous Monsters / Waypoints.
/// </summary>
public class MonsterSetupTool : EditorWindow
{
    GameObject monsterPrefab;
    AudioClip nearSound, screamSound, footstepSound;
    AnimationClip screamAnimation;
    int monsterCount = 2;
    float waypointSpacing = 13f;
    float minDistanceFromWall = 1.5f;
    float startDistanceFromPlayer = 45f;
    float playerBias = 0.7f;
    float huntAfterSeconds = 40f;

    [MenuItem("Tools/Maze Horror/Setup Monsters")]
    static void Open()
    {
        MonsterSetupTool w = GetWindow<MonsterSetupTool>("Setup Monsters");
        w.LoadDefaults();
    }

    void LoadDefaults()
    {
        if (monsterPrefab == null) monsterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Monster.prefab");
        if (nearSound == null) nearSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sound/MonsterNear.wav");
        if (screamSound == null) screamSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sound/MonsterScream.wav");
        if (footstepSound == null) footstepSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sound/Run_on_Concrete_Sound_Effect.wav");
        if (screamAnimation == null)
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath("Assets/Animations/Zombie Scream.fbx"))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { screamAnimation = c; break; }
        }
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("Assets", EditorStyles.boldLabel);
        monsterPrefab = (GameObject)EditorGUILayout.ObjectField("Monster Prefab", monsterPrefab, typeof(GameObject), false);
        screamAnimation = (AnimationClip)EditorGUILayout.ObjectField("Jumpscare Animation", screamAnimation, typeof(AnimationClip), false);
        screamSound = (AudioClip)EditorGUILayout.ObjectField("Scream Sound", screamSound, typeof(AudioClip), false);
        nearSound = (AudioClip)EditorGUILayout.ObjectField("Monster Near Sound", nearSound, typeof(AudioClip), false);
        footstepSound = (AudioClip)EditorGUILayout.ObjectField("Player Footstep Sound", footstepSound, typeof(AudioClip), false);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Settings", EditorStyles.boldLabel);
        monsterCount = EditorGUILayout.IntSlider("Monsters", monsterCount, 1, 4);
        waypointSpacing = EditorGUILayout.FloatField("Waypoint Spacing (m)", waypointSpacing);
        minDistanceFromWall = EditorGUILayout.FloatField("Min Distance From Wall (m)", minDistanceFromWall);
        startDistanceFromPlayer = EditorGUILayout.FloatField("Monster Start Distance (m)", startDistanceFromPlayer);
        playerBias = EditorGUILayout.Slider("Player Bias", playerBias, 0f, 1f);
        huntAfterSeconds = EditorGUILayout.FloatField("Hunt After (s)", huntAfterSeconds);

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(monsterPrefab == null))
        {
            if (GUILayout.Button("Setup Monsters In Open Scene", GUILayout.Height(32))) Setup();
        }
        EditorGUILayout.HelpBox("Undoable with Ctrl+Z. Save the scene afterwards.", MessageType.Info);
    }

    void Setup()
    {
        JumpscareClipSetup.Fix(); // make sure the scream doesn't sink into the floor
        screamAnimation = null;
        LoadDefaults();

        PlayerMovement player = FindFirstObjectByType<PlayerMovement>();
        if (player == null)
        {
            EditorUtility.DisplayDialog("Setup Monsters", "No Player (PlayerMovement) found in the open scene.", "OK");
            return;
        }

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Setup Monsters");
        int group = Undo.GetCurrentGroup();

        // Remove the previous run.
        foreach (string n in new[] { "Monsters", "Waypoints" })
        {
            GameObject old = GameObject.Find(n);
            if (old != null) Undo.DestroyObjectImmediate(old);
        }

        // ---- 1. NavMesh ----
        IgnoreInNavMesh(player.gameObject);
        NavMeshSurface surface = FindFirstObjectByType<NavMeshSurface>();
        if (surface == null)
        {
            GameObject navGo = new GameObject("NavMesh");
            Undo.RegisterCreatedObjectUndo(navGo, "NavMesh");
            surface = navGo.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
        }
        surface.BuildNavMesh(); // in memory, so we can place waypoints right away

        // Ground height = where the player stands.
        float groundY = player.transform.position.y;
        if (NavMesh.SamplePosition(player.transform.position, out NavMeshHit ph, 4f, NavMesh.AllAreas)) groundY = ph.position.y;

        // ---- 2. Waypoints ----
        List<Vector3> points = CreateWaypointPositions(groundY);
        if (points.Count < monsterCount + 2)
        {
            Undo.CollapseUndoOperations(group);
            EditorUtility.DisplayDialog("Setup Monsters",
                $"Only found {points.Count} waypoint spots. Is there a floor with colliders/meshes under the maze?", "OK");
            return;
        }

        GameObject wpRoot = new GameObject("Waypoints");
        Undo.RegisterCreatedObjectUndo(wpRoot, "Waypoints");
        Transform[] waypoints = new Transform[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            GameObject wp = new GameObject($"WP_{i:00}");
            wp.transform.SetParent(wpRoot.transform, false);
            wp.transform.position = points[i];
            waypoints[i] = wp.transform;
        }

        // ---- 3. Monsters ----
        GameObject monstersRoot = new GameObject("Monsters");
        Undo.RegisterCreatedObjectUndo(monstersRoot, "Monsters");
        List<Vector3> spawns = PickSpawnPoints(points, player.transform.position);
        for (int m = 0; m < spawns.Count; m++)
        {
            GameObject monster = (GameObject)PrefabUtility.InstantiatePrefab(monsterPrefab, monstersRoot.transform);
            monster.name = $"Monster {m + 1}";
            Vector3 look = player.transform.position - spawns[m];
            look.y = 0f;
            monster.transform.SetPositionAndRotation(spawns[m],
                look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look) : Quaternion.identity);
            IgnoreInNavMesh(monster);

            MonsterAI ai = monster.GetComponent<MonsterAI>();
            if (ai != null)
            {
                ai.player = player.transform;
                ai.waypoints = waypoints;
                ai.randomOrder = true;
                ai.playerBias = playerBias;
                ai.huntAfterSeconds = huntAfterSeconds;
                EditorUtility.SetDirty(ai);
            }

            MonsterAudio audio = GetOrAdd<MonsterAudio>(monster);
            audio.nearLoop = nearSound;
            audio.chaseScream = screamSound;

            MonsterJumpscare js = GetOrAdd<MonsterJumpscare>(monster);
            js.screamAnimation = screamAnimation;
            js.screamSound = screamSound;
        }

        // ---- 4. Player footsteps ----
        PlayerFootsteps steps = GetOrAdd<PlayerFootsteps>(player.gameObject);
        steps.footstepLoop = footstepSound;
        EditorUtility.SetDirty(steps);

        // Save the NavMesh as an asset (this re-bakes once more, now with monsters ignored).
        NavMeshAssetManager.instance.StartBakingSurfaces(new Object[] { surface });

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Selection.activeGameObject = monstersRoot;
        Debug.Log($"Setup Monsters: {spawns.Count} monsters, {points.Count} waypoints. Save the scene.");
    }

    List<Vector3> CreateWaypointPositions(float groundY)
    {
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        List<Vector3> result = new List<Vector3>();
        if (tri.vertices.Length == 0) return result;

        Bounds b = new Bounds(tri.vertices[0], Vector3.zero);
        foreach (Vector3 v in tri.vertices) b.Encapsulate(v);

        float step = Mathf.Max(2f, waypointSpacing * 0.5f); // sample finer, then thin out by spacing
        for (float x = b.min.x; x <= b.max.x; x += step)
        {
            for (float z = b.min.z; z <= b.max.z; z += step)
            {
                Vector3 probe = new Vector3(x, groundY, z);
                if (!NavMesh.SamplePosition(probe, out NavMeshHit hit, step * 0.5f, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(hit.position.y - groundY) > 1.5f) continue; // not on a roof/platform

                // Keep away from walls.
                if (NavMesh.FindClosestEdge(hit.position, out NavMeshHit edge, NavMesh.AllAreas) &&
                    edge.distance < minDistanceFromWall) continue;

                bool tooClose = false;
                foreach (Vector3 p in result)
                    if ((p - hit.position).sqrMagnitude < waypointSpacing * waypointSpacing * 0.5f) { tooClose = true; break; }
                if (!tooClose) result.Add(hit.position);
            }
        }
        return result;
    }

    List<Vector3> PickSpawnPoints(List<Vector3> points, Vector3 playerPos)
    {
        List<Vector3> spawns = new List<Vector3>();
        for (int m = 0; m < monsterCount; m++)
        {
            Vector3 best = points[0];
            float bestScore = float.MinValue;
            foreach (Vector3 p in points)
            {
                float dPlayer = Vector3.Distance(p, playerPos);
                if (dPlayer < startDistanceFromPlayer * 0.6f) continue; // never right next to the player
                // Close to the wanted start distance, and far from the other monsters.
                float score = -Mathf.Abs(dPlayer - startDistanceFromPlayer * (1f + m * 0.6f));
                foreach (Vector3 s in spawns) score += Mathf.Min(Vector3.Distance(p, s), 40f);
                if (score > bestScore) { bestScore = score; best = p; }
            }
            spawns.Add(best);
        }
        return spawns;
    }

    static void IgnoreInNavMesh(GameObject go)
    {
        NavMeshModifier mod = go.GetComponent<NavMeshModifier>();
        if (mod == null) mod = Undo.AddComponent<NavMeshModifier>(go);
        mod.ignoreFromBuild = true;
        mod.applyToChildren = true;
        EditorUtility.SetDirty(mod);
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T c = go.GetComponent<T>();
        if (c == null) c = Undo.AddComponent<T>(go);
        else Undo.RecordObject(c, "Setup " + typeof(T).Name);
        return c;
    }
}
