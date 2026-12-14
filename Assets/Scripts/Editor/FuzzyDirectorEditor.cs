using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector for FuzzyDirector: the normal fields, plus the 81-rule base drawn as 9 tables of 3x3:
/// one group per Aktivitas Gerak set (Pasif, Normal, Agresif), and inside it one table per
/// Kecepatan Progres set (Lambat, Sedang, Cepat). Every cell is a dropdown for the output.
/// Changes apply right away, also in Play mode.
/// </summary>
[CustomEditor(typeof(FuzzyDirector))]
public class FuzzyDirectorEditor : Editor
{
    static readonly string[] ActivityNames = { "PASIF", "NORMAL", "AGRESIF" };
    static readonly string[] SpeedNames = { "LAMBAT", "SEDANG", "CEPAT" };
    static readonly string[] RatioNames = { "Rendah", "Sedang", "Tinggi" };
    static readonly string[] TimeNames = { "Baru", "Sedang", "Lama" };
    static readonly string[] OutputNames = { "Rendah", "Sedang", "Tinggi", "Sangat Tinggi" };
    static readonly Color[] OutputColors =
    {
        new Color(0.99f, 0.91f, 0.72f), // Rendah
        new Color(0.98f, 0.70f, 0.37f), // Sedang
        new Color(0.89f, 0.34f, 0.18f), // Tinggi
        new Color(0.70f, 0.15f, 0.10f), // Sangat Tinggi
    };

    const float RowLabelWidth = 95f;
    const float RuleNumberWidth = 30f;

    bool showRules = true;
    string fitResult;
    readonly bool[] showActivity = { false, true, false };

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "ruleTable");

        EditorGUILayout.Space(6);
        if (GUILayout.Button("Kalibrasi konstanta Sugeno agar mirip Mamdani"))
        {
            serializedObject.ApplyModifiedProperties();
            var director = (FuzzyDirector)target;
            Undo.RecordObject(director, "Kalibrasi Sugeno");
            var (rms, ambushDiff) = director.FitSugenoToMamdani();
            EditorUtility.SetDirty(director);
            fitResult = $"Konstanta: {director.sugenoRendah:0} / {director.sugenoSedang:0} / {director.sugenoTinggi:0} / {director.sugenoSangatTinggi:0}. " +
                        $"Selisih rata-rata (RMS) dengan Mamdani: {rms:0.0}. Selisih peluang ambush rata-rata: {ambushDiff:0.0} poin persen.";
            serializedObject.Update();
        }
        if (!string.IsNullOrEmpty(fitResult)) EditorGUILayout.HelpBox(fitResult, MessageType.Info);

        SerializedProperty table = serializedObject.FindProperty("ruleTable");
        if (table.arraySize != FuzzyDirector.RuleCount) MigrateOrReset(table);

        EditorGUILayout.Space(10);
        showRules = EditorGUILayout.Foldout(showRules, $"Basis Aturan Tingkat Ancaman ({FuzzyDirector.RuleCount} aturan)", true, EditorStyles.foldoutHeader);
        if (showRules)
        {
            EditorGUILayout.HelpBox(
                "JIKA Rasio Belakang = baris DAN Waktu Sejak Ancaman = kolom DAN Kecepatan Progres = tabel " +
                "DAN Aktivitas Gerak = grup MAKA Tingkat Ancaman = isi sel. Perubahan langsung berlaku, juga saat Play.",
                MessageType.None);

            for (int a = 0; a < 3; a++)
            {
                EditorGUILayout.Space(6);
                showActivity[a] = EditorGUILayout.Foldout(showActivity[a],
                    $"Aktivitas Gerak {ActivityNames[a]}  (R{a * 27 + 1}-R{a * 27 + 27})", true, EditorStyles.foldoutHeader);
                if (!showActivity[a]) continue;
                EditorGUI.indentLevel++;
                for (int p = 0; p < 3; p++) DrawPanel(table, a, p);
                EditorGUI.indentLevel--;
            }

            List<string> problems = FindInconsistencies(table);
            if (problems.Count > 0)
            {
                const int maxShown = 12;
                string text = string.Join("\n", problems.GetRange(0, Mathf.Min(maxShown, problems.Count)));
                if (problems.Count > maxShown) text += $"\n... dan {problems.Count - maxShown} lainnya";
                EditorGUILayout.HelpBox("Aturan tidak konsisten (input lebih tinggi tapi ancaman lebih rendah):\n" + text, MessageType.Warning);
            }

            EditorGUILayout.Space(4);
            if (GUILayout.Button("Isi Pasif dan Agresif dari Normal (turun / naik 1 tingkat)")) FillFromNormal(table);
            if (GUILayout.Button("Reset aturan ke default")) ResetToDefault(table);
        }

        serializedObject.ApplyModifiedProperties();
    }

    static int Index(int a, int p, int r, int t) => a * 27 + p * 9 + r * 3 + t;

    void DrawPanel(SerializedProperty table, int a, int p)
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Kecepatan Progres " + SpeedNames[p], EditorStyles.boldLabel);

        // Column headers.
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Rasio \\ Waktu", EditorStyles.miniLabel, GUILayout.Width(RowLabelWidth));
        for (int t = 0; t < 3; t++)
            GUILayout.Label(TimeNames[t], EditorStyles.centeredGreyMiniLabel, GUILayout.ExpandWidth(true));
        EditorGUILayout.EndHorizontal();

        for (int r = 0; r < 3; r++)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(RatioNames[r], GUILayout.Width(RowLabelWidth));
            for (int t = 0; t < 3; t++)
            {
                int index = Index(a, p, r, t);
                SerializedProperty cell = table.GetArrayElementAtIndex(index);

                GUILayout.Label("R" + (index + 1), EditorStyles.miniLabel, GUILayout.Width(RuleNumberWidth));
                Color before = GUI.backgroundColor;
                GUI.backgroundColor = OutputColors[Mathf.Clamp(cell.enumValueIndex, 0, OutputColors.Length - 1)];
                cell.enumValueIndex = EditorGUILayout.Popup(cell.enumValueIndex, OutputNames, GUILayout.MinWidth(60f));
                GUI.backgroundColor = before;
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    /// <summary>
    /// A rule is inconsistent if raising one input by one step (Aktivitas, Kecepatan, Rasio or Waktu)
    /// gives a LOWER threat than before.
    /// </summary>
    static List<string> FindInconsistencies(SerializedProperty table)
    {
        var problems = new List<string>();
        string[] inputNames = { "Aktivitas", "Kecepatan", "Rasio", "Waktu" };
        for (int a = 0; a < 3; a++)
            for (int p = 0; p < 3; p++)
                for (int r = 0; r < 3; r++)
                    for (int t = 0; t < 3; t++)
                    {
                        int i = Index(a, p, r, t);
                        int[,] next = { { a + 1, p, r, t }, { a, p + 1, r, t }, { a, p, r + 1, t }, { a, p, r, t + 1 } };
                        for (int k = 0; k < 4; k++)
                        {
                            if (next[k, 0] > 2 || next[k, 1] > 2 || next[k, 2] > 2 || next[k, 3] > 2) continue;
                            int j = Index(next[k, 0], next[k, 1], next[k, 2], next[k, 3]);
                            int vi = table.GetArrayElementAtIndex(i).enumValueIndex;
                            int vj = table.GetArrayElementAtIndex(j).enumValueIndex;
                            if (vj < vi)
                                problems.Add($"R{j + 1} ({OutputNames[vj]}) < R{i + 1} ({OutputNames[vi]}), {inputNames[k]} naik");
                        }
                    }
        return problems;
    }

    static ThreatLevel[] Read(SerializedProperty table)
    {
        var values = new ThreatLevel[table.arraySize];
        for (int i = 0; i < values.Length; i++) values[i] = (ThreatLevel)table.GetArrayElementAtIndex(i).enumValueIndex;
        return values;
    }

    static void Write(SerializedProperty table, ThreatLevel[] values)
    {
        table.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) table.GetArrayElementAtIndex(i).enumValueIndex = (int)values[i];
    }

    /// <summary>An old 27-rule table becomes the Normal block; any other size is reset.</summary>
    static void MigrateOrReset(SerializedProperty table) => Write(table, FuzzyDirector.FixRuleTable(Read(table)));

    static void ResetToDefault(SerializedProperty table) => Write(table, (ThreatLevel[])FuzzyDirector.DefaultRules.Clone());

    /// <summary>Keeps the Normal block and rebuilds Pasif (one level lower) and Agresif (one level higher) from it.</summary>
    static void FillFromNormal(SerializedProperty table)
    {
        ThreatLevel[] all = Read(table);
        var normal = new ThreatLevel[27];
        System.Array.Copy(all, 27, normal, 0, 27);
        Write(table, FuzzyDirector.ExpandRules(normal));
    }
}
