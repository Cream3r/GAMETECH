using UnityEditor;
using UnityEngine;

/// <summary>
/// Preview the end screens while in Play mode:
///  Tools > Maze Horror > Preview > You Died
///  Tools > Maze Horror > Preview > You Escaped
/// </summary>
public static class EndScreenPreview
{
    [MenuItem("Tools/Maze Horror/Preview/You Died")]
    static void Died() => GameOverScreen.Show();

    [MenuItem("Tools/Maze Horror/Preview/You Escaped")]
    static void Escaped() => GameOverScreen.ShowEscaped("Time: 3:27");

    [MenuItem("Tools/Maze Horror/Preview/You Died", true)]
    [MenuItem("Tools/Maze Horror/Preview/You Escaped", true)]
    static bool OnlyInPlayMode() => Application.isPlaying;
}
