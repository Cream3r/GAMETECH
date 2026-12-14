using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Menu: Tools > Maze Horror > Add Sensitivity Slider
/// Adds a "SENSITIVITY" label + slider under the VOLUME slider in the Settings panel of MainMenu and SampleScene
/// (copy of the volume slider, so it looks the same) and connects it to SettingsController.sensitivitySlider.
/// Saves both scenes, then reopens your scene. Run it again = it rebuilds the slider (no duplicates).
/// </summary>
public static class SensitivitySliderSetup
{
    static readonly string[] Scenes = { "Assets/Scenes/MainMenu.unity", "Assets/Scenes/SampleScene.unity" };

    // Layout under the volume slider (panel units). Volume slider is at y -75.
    const float LabelOffsetY = -35f;   // label 35 below the volume slider
    const float SliderOffsetY = -70f;  // new slider 70 below the volume slider
    const float MinSens = 0.02f, MaxSens = 0.3f;

    [MenuItem("Tools/Maze Horror/Add Sensitivity Slider")]
    static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = SceneManager.GetActiveScene().path;
        var log = new System.Text.StringBuilder("Sensitivity slider:\n");

        foreach (string path in Scenes)
        {
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            SettingsController ctl = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                ctl = root.GetComponentInChildren<SettingsController>(true);
                if (ctl != null) break;
            }
            if (ctl == null || ctl.volumeSlider == null)
            {
                log.AppendLine($"- {scene.name}: no SettingsController with a Volume Slider, skipped");
                continue;
            }

            Slider vol = ctl.volumeSlider;
            Transform panel = vol.transform.parent;

            // Remove an older copy (so running the menu twice doesn't make two).
            foreach (string old in new[] { "SliderSensitivity", "LabelSensitivity" })
            {
                Transform t = panel.Find(old);
                if (t != null) Object.DestroyImmediate(t.gameObject);
            }

            // Slider: copy of the volume slider.
            GameObject sGo = Object.Instantiate(vol.gameObject, panel);
            sGo.name = "SliderSensitivity";
            sGo.transform.SetSiblingIndex(vol.transform.GetSiblingIndex() + 1);
            RectTransform volRt = (RectTransform)vol.transform;
            RectTransform sRt = (RectTransform)sGo.transform;
            sRt.anchoredPosition = volRt.anchoredPosition + new Vector2(0f, SliderOffsetY);
            Slider s = sGo.GetComponent<Slider>();
            s.onValueChanged = new Slider.SliderEvent(); // no listeners copied from the volume slider
            s.minValue = MinSens;
            s.maxValue = MaxSens;
            s.wholeNumbers = false;
            s.value = Mathf.Clamp(ctl.defaultSensitivity, MinSens, MaxSens);

            // Label, styled like the VOLUME text printed on the panel picture.
            GameObject lGo = new GameObject("LabelSensitivity", typeof(RectTransform));
            lGo.transform.SetParent(panel, false);
            lGo.transform.SetSiblingIndex(sGo.transform.GetSiblingIndex());
            RectTransform lRt = (RectTransform)lGo.transform;
            lRt.anchorMin = lRt.anchorMax = volRt.anchorMin;
            lRt.pivot = new Vector2(0.5f, 0.5f);
            lRt.sizeDelta = new Vector2(260f, 26f);
            lRt.anchoredPosition = volRt.anchoredPosition + new Vector2(0f, LabelOffsetY);
            TextMeshProUGUI label = lGo.AddComponent<TextMeshProUGUI>();
            label.text = "SENSITIVITY";
            if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = 20;
            label.characterSpacing = 8f;
            label.color = new Color(0.93f, 0.93f, 0.93f, 1f);
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;

            Undo.RecordObject(ctl, "Sensitivity slider");
            ctl.sensitivitySlider = s;
            EditorUtility.SetDirty(ctl);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            log.AppendLine($"- {scene.name}: added under '{vol.name}' in '{panel.name}'");
        }

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene, OpenSceneMode.Single);
        Debug.Log(log.ToString());
        EditorUtility.DisplayDialog("Sensitivity Slider", log.ToString(), "OK");
    }
}
