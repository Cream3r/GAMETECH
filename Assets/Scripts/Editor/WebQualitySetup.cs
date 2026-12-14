using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Menu: Tools > Maze Horror > Apply Web Quality Settings
/// Makes the Web build look like the PC build:
///  - Web uses the "PC" quality level (full render scale, flashlight shadows, better shadows) instead of "Mobile",
///  - 4x MSAA anti-aliasing on the PC URP asset,
///  - bigger default web canvas (1280x720),
///  - Decompression Fallback on (the game still loads on hosts that don't serve Brotli correctly).
/// Done through Unity's own API so the open editor doesn't overwrite it.
/// </summary>
public static class WebQualitySetup
{
    /// <summary>
    /// Menu: Tools > Maze Horror > Revert Web Quality Settings
    /// Puts back the settings from before "Apply Web Quality Settings" (the "low Quality Build" state):
    /// Web uses "Mobile", PC URP asset MSAA off, web canvas 960x600, Decompression Fallback off.
    /// </summary>
    [MenuItem("Tools/Maze Horror/Revert Web Quality Settings")]
    static void Revert()
    {
        var log = new System.Text.StringBuilder("Web settings put back to before:\n");

        int mobile = System.Array.IndexOf(QualitySettings.names, "Mobile");
        int pc = System.Array.IndexOf(QualitySettings.names, "PC");
        if (mobile >= 0)
        {
            Object qualityAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
            SerializedObject so = new SerializedObject(qualityAsset);
            SerializedProperty map = so.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < map.arraySize; i++)
            {
                SerializedProperty pair = map.GetArrayElementAtIndex(i);
                if (pair.FindPropertyRelative("first").stringValue == "WebGL")
                    pair.FindPropertyRelative("second").intValue = mobile;
            }
            // The PC level's own anti-aliasing field (Unity copied the 4x MSAA there too).
            SerializedProperty levels = so.FindProperty("m_QualitySettings");
            if (pc >= 0 && pc < levels.arraySize)
            {
                SerializedProperty aa = levels.GetArrayElementAtIndex(pc).FindPropertyRelative("antiAliasing");
                if (aa != null) aa.intValue = 0;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("- Web default quality: Mobile");
        }

        if (pc >= 0 && QualitySettings.GetRenderPipelineAssetAt(pc) is UniversalRenderPipelineAsset urp)
        {
            Undo.RecordObject(urp, "Revert Web MSAA");
            urp.msaaSampleCount = 1;
            EditorUtility.SetDirty(urp);
            log.AppendLine("- " + urp.name + ": MSAA off");
        }

        PlayerSettings.defaultWebScreenWidth = 960;
        PlayerSettings.defaultWebScreenHeight = 600;
        log.AppendLine("- Default web canvas: 960x600");

        PlayerSettings.WebGL.decompressionFallback = false;
        log.AppendLine("- Decompression Fallback: off");

        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
        EditorUtility.DisplayDialog("Web Quality", log.ToString(), "OK");
    }

    [MenuItem("Tools/Maze Horror/Apply Web Quality Settings")]
    static void Apply()
    {
        var log = new System.Text.StringBuilder("Web quality settings:\n");

        // 1) Web default quality level -> "PC"
        string[] names = QualitySettings.names;
        int pc = System.Array.IndexOf(names, "PC");
        if (pc < 0)
        {
            EditorUtility.DisplayDialog("Web Quality", "No quality level named 'PC' found. Nothing changed.", "OK");
            return;
        }
        Object qualityAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
        SerializedObject so = new SerializedObject(qualityAsset);
        SerializedProperty map = so.FindProperty("m_PerPlatformDefaultQuality");
        bool found = false;
        for (int i = 0; i < map.arraySize; i++)
        {
            SerializedProperty pair = map.GetArrayElementAtIndex(i);
            if (pair.FindPropertyRelative("first").stringValue == "WebGL")
            {
                pair.FindPropertyRelative("second").intValue = pc;
                found = true;
            }
        }
        if (!found)
        {
            map.InsertArrayElementAtIndex(map.arraySize);
            SerializedProperty pair = map.GetArrayElementAtIndex(map.arraySize - 1);
            pair.FindPropertyRelative("first").stringValue = "WebGL";
            pair.FindPropertyRelative("second").intValue = pc;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
        log.AppendLine("- Web default quality: PC");

        // 2) 4x MSAA on the PC URP asset
        RenderPipelineAsset rp = QualitySettings.GetRenderPipelineAssetAt(pc);
        if (rp is UniversalRenderPipelineAsset urp)
        {
            Undo.RecordObject(urp, "Web MSAA");
            urp.msaaSampleCount = 4;
            urp.renderScale = 1f;
            EditorUtility.SetDirty(urp);
            log.AppendLine("- " + urp.name + ": MSAA 4x, Render Scale 1");
        }
        else log.AppendLine("- PC level has no URP asset: MSAA not changed");

        // 3) Bigger default canvas
        PlayerSettings.defaultWebScreenWidth = 1280;
        PlayerSettings.defaultWebScreenHeight = 720;
        log.AppendLine("- Default web canvas: 1280x720");

        // 4) Decompression fallback
        PlayerSettings.WebGL.decompressionFallback = true;
        log.AppendLine("- Decompression Fallback: on");

        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
        EditorUtility.DisplayDialog("Web Quality", log.ToString(), "OK");
    }
}
