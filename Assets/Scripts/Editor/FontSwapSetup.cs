using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;

/// <summary>
/// Menu: Tools > Maze Horror > Use Special Elite Font
/// Puts Special Elite (typewriter font, Apache 2.0, free for games) on the menu buttons and pause buttons
/// that used the old Nightwalk Greaper font.
///  1) Makes "SpecialElite SDF" (TextMeshPro font asset) from Assets/fonts/SpecialElite/SpecialElite-Regular.ttf.
///  2) Opens MainMenu and SampleScene, puts the new font on those 7 texts with a size that keeps every
///     word on one line inside its 100 px button (buttons and layout stay the same). Saves both scenes,
///     then reopens your scene.
/// </summary>
public static class FontSwapSetup
{
    const string TtfPath = "Assets/fonts/SpecialElite/SpecialElite-Regular.ttf";
    const string AssetPath = "Assets/fonts/SpecialElite/SpecialElite SDF.asset";
    const string AssetName = "SpecialElite SDF";

    // Exactly the text components that used the old font (their ID in the scene file), and their new size.
    // Special Elite is wide, so: menu 18 ("Start Game" just fits 100 px), pause 21 ("SETTINGs" just fits 100 px).
    static readonly Dictionary<string, Dictionary<ulong, float>> Targets = new Dictionary<string, Dictionary<ulong, float>>
    {
        { "Assets/Scenes/MainMenu.unity", new Dictionary<ulong, float>
            { { 1683943006, 18 } /* Start Game */, { 1472542195, 18 } /* Settings */, { 226620385, 18 } /* Controls */ } },
        { "Assets/Scenes/SampleScene.unity", new Dictionary<ulong, float>
            { { 839772617, 21 } /* RESUME */, { 1097625869, 21 } /* EXIT */, { 1169315194, 21 } /* RESTART */, { 1652886188, 21 } /* SETTINGs */ } },
    };

    [MenuItem("Tools/Maze Horror/Use Special Elite Font")]
    static void Run()
    {
        TMP_FontAsset font = GetOrCreateFontAsset();
        if (font == null) return;

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = SceneManager.GetActiveScene().path;

        var log = new System.Text.StringBuilder("Special Elite font:\n");

        foreach (var sceneEntry in Targets)
        {
            Scene scene = EditorSceneManager.OpenScene(sceneEntry.Key, OpenSceneMode.Single);
            int changed = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true))
                {
                    ulong id = GlobalObjectId.GetGlobalObjectIdSlow(t).targetObjectId;
                    if (!sceneEntry.Value.TryGetValue(id, out float size)) continue;

                    Undo.RecordObject(t, "Use Special Elite");
                    t.font = font;
                    t.fontSharedMaterial = font.material;
                    t.fontSize = size;
                    t.enableAutoSizing = false;
                    t.textWrappingMode = TextWrappingModes.NoWrap; // never break a button word into 2 lines
                    EditorUtility.SetDirty(t);
                    changed++;
                    log.AppendLine($"- {System.IO.Path.GetFileNameWithoutExtension(sceneEntry.Key)}: \"{t.text}\" size {size}");
                }
            if (changed > 0) EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene, OpenSceneMode.Single);
        Debug.Log(log.ToString());
        EditorUtility.DisplayDialog("Special Elite", log.ToString(), "OK");
    }

    static TMP_FontAsset GetOrCreateFontAsset()
    {
        TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
        if (existing != null) return existing;

        Font ttf = AssetDatabase.LoadAssetAtPath<Font>(TtfPath);
        if (ttf == null)
        {
            EditorUtility.DisplayDialog("Special Elite", "Font file not found: " + TtfPath, "OK");
            return null;
        }

        TMP_FontAsset fa = TMP_FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
        if (fa == null)
        {
            EditorUtility.DisplayDialog("Special Elite", "Could not make a font asset from " + TtfPath, "OK");
            return null;
        }
        fa.name = AssetName;
        AssetDatabase.CreateAsset(fa, AssetPath);
        fa.material.name = fa.name + " Material";
        fa.atlasTexture.name = fa.name + " Atlas";
        AssetDatabase.AddObjectToAsset(fa.material, fa);
        AssetDatabase.AddObjectToAsset(fa.atlasTexture, fa);

        // Pre-fill normal letters, numbers and symbols so the text shows right away.
        string chars = "";
        for (char c = ' '; c <= '~'; c++) chars += c;
        fa.TryAddCharacters(chars);

        EditorUtility.SetDirty(fa);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(AssetPath);
        return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
    }
}
