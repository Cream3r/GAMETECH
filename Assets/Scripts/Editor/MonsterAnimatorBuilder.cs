using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Menu: Tools > Maze Horror > Create Monster Animator
/// Builds Assets/Animations/MonsterAnimator.controller with a "Speed" blend tree:
///   0   = Kevin Iglesias HumanM@Idle01
///   0.5 = Kevin Iglesias HumanM@Walk01_Forward
///   1   = Kevin Iglesias HumanM@Run01_Forward
/// </summary>
public static class MonsterAnimatorBuilder
{
    const string Root = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
    const string IdlePath = Root + "Idles/HumanM@Idle01.fbx";
    const string WalkPath = Root + "Movement/Walk/HumanM@Walk01_Forward.fbx";
    const string RunPath = Root + "Movement/Run/HumanM@Run01_Forward.fbx";
    const string OutFolder = "Assets/Animations";
    const string OutPath = OutFolder + "/MonsterAnimator.controller";

    [MenuItem("Tools/Maze Horror/Create Monster Animator")]
    public static void Create()
    {
        AnimationClip idle = LoadClip(IdlePath);
        AnimationClip walk = LoadClip(WalkPath);
        AnimationClip run = LoadClip(RunPath);
        if (idle == null || walk == null || run == null)
        {
            Debug.LogError("MonsterAnimatorBuilder: could not find one of the Kevin Iglesias clips. Check the paths in MonsterAnimatorBuilder.cs.");
            return;
        }

        if (!AssetDatabase.IsValidFolder(OutFolder))
            AssetDatabase.CreateFolder("Assets", "Animations");

        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(OutPath) != null)
        {
            if (!EditorUtility.DisplayDialog("Monster Animator", OutPath + " already exists. Replace it?", "Replace", "Cancel"))
                return;
            AssetDatabase.DeleteAsset(OutPath);
        }

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(OutPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);

        AnimatorState state = controller.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = "Speed";
        tree.useAutomaticThresholds = false;
        tree.AddChild(idle, 0f);
        tree.AddChild(walk, 0.5f);
        tree.AddChild(run, 1f);
        controller.layers[0].stateMachine.defaultState = state;

        AssetDatabase.SaveAssets();
        Selection.activeObject = controller;
        Debug.Log("Created " + OutPath);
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
