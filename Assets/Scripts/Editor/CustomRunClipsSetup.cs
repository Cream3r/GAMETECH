using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Setup Custom Run Clips
///  1. Sets Assets/Animations/Custom/Fast Run.fbx and Injured Run.fbx to Humanoid rig,
///     makes the clips loop and bakes root rotation / height into the pose.
///  2. Drags the clips (and Kevin's Run01_Forward) into every MonsterAI in the open scene.
/// </summary>
public static class CustomRunClipsSetup
{
    const string FastRunPath = "Assets/Animations/Custom/Fast Run.fbx";
    const string InjuredRunPath = "Assets/Animations/Custom/Injured Run.fbx";
    const string KevinRunPath = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Movement/Run/HumanM@Run01_Forward.fbx";

    [MenuItem("Tools/Maze Horror/Setup Custom Run Clips")]
    public static void Setup()
    {
        bool ok = SetupClip(FastRunPath, "Fast Run") & SetupClip(InjuredRunPath, "Injured Run");
        if (!ok) return;

        AnimationClip kevin = LoadClip(KevinRunPath);
        AnimationClip fast = LoadClip(FastRunPath);
        AnimationClip injured = LoadClip(InjuredRunPath);

        int count = 0;
        foreach (MonsterAI monster in Object.FindObjectsByType<MonsterAI>(FindObjectsSortMode.None))
        {
            Undo.RecordObject(monster, "Assign run clips");
            monster.kevinRunClip = kevin;
            monster.fastRunClip = fast;
            monster.injuredRunClip = injured;
            EditorUtility.SetDirty(monster);
            count++;
        }
        if (count > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

        Debug.Log($"Custom run clips set up. Assigned to {count} monster(s) in the open scene. Save the scene to keep it.");
    }

    static bool SetupClip(string path, string clipName)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError("Can't find " + path);
            return false;
        }

        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.SaveAndReimport();
        }

        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
        if (clips == null || clips.Length == 0)
        {
            Debug.LogError("No animation found in " + path);
            return false;
        }

        foreach (ModelImporterClipAnimation c in clips)
        {
            c.name = clipName;
            c.loopTime = true;
            c.loopPose = true;
            // Root rotation & height baked into the pose so the monster doesn't drift/tilt.
            c.lockRootRotation = true;
            c.keepOriginalOrientation = true;
            c.lockRootHeightY = true;
            c.keepOriginalPositionY = true;
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
        return true;
    }

    static AnimationClip LoadClip(string path)
    {
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (o is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                return clip;
        }
        return null;
    }
}
