using UnityEditor;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Fix Zombie Scream Import
/// Mixamo clips imported with default settings let the body sink/float when the monster
/// doesn't use root motion, so the head (and the jumpscare camera locked to it) goes down.
/// This bakes root height (based on the feet), rotation and position into the pose,
/// so the monster stays standing on the spot while it screams.
/// </summary>
public static class JumpscareClipSetup
{
    const string ClipPath = "Assets/Animations/Zombie Scream.fbx";

    [MenuItem("Tools/Maze Horror/Fix Zombie Scream Import")]
    public static void Fix()
    {
        ModelImporter importer = AssetImporter.GetAtPath(ClipPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError("Can't find " + ClipPath);
            return;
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
            Debug.LogError("No animation found in " + ClipPath);
            return;
        }

        foreach (ModelImporterClipAnimation c in clips)
        {
            // (Name is left as is so the monsters' reference to this clip stays valid.)
            c.loopTime = false;

            // Height: stay on the floor (based on feet), no sinking.
            c.lockRootHeightY = true;
            c.heightFromFeet = true;
            c.keepOriginalPositionY = false;

            // Rotation & position: stay in place, keep facing the player.
            c.lockRootRotation = true;
            c.keepOriginalOrientation = true;
            c.lockRootPositionXZ = true;
            c.keepOriginalPositionXZ = true;
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
        Debug.Log("Zombie Scream import fixed: root height/rotation/position baked into pose.");
    }
}
