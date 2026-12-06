using UnityEngine;
using UnityEngine.SceneManagement;

public class MenuController : MonoBehaviour
{
    [Header("Nama scene game (sama persis, termasuk spasi)")]
    public string namaSceneGame = "Test bot";

    [Header("Drag dari Hierarchy")]
    public GameObject menuUtama;      // MenuButtons
    public GameObject panelSettings;  // PanelSettings
    public GameObject panelControls;  // PanelControls (isi gambar controls)

    void Start()
    {
        // Kondisi awal: menu utama tampil, panel lain tersembunyi
        if (panelSettings != null) panelSettings.SetActive(false);
        if (panelControls != null) panelControls.SetActive(false);
        if (menuUtama != null) menuUtama.SetActive(true);
    }

    public void MulaiGame()
    {
        SceneManager.LoadScene(namaSceneGame);
    }

    public void BukaSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(true);
        if (menuUtama != null) menuUtama.SetActive(false);
    }

    public void TutupSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(false);
        if (menuUtama != null) menuUtama.SetActive(true);
    }

    public void BukaControls()
    {
        if (panelControls != null) panelControls.SetActive(true);
        if (menuUtama != null) menuUtama.SetActive(false);
    }

    public void TutupControls()
    {
        if (panelControls != null) panelControls.SetActive(false);
        if (menuUtama != null) menuUtama.SetActive(true);
    }

    public void KeluarGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
}