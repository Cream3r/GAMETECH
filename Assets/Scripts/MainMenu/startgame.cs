using UnityEngine;
using UnityEngine.SceneManagement;

public class MenuController : MonoBehaviour
{
    [Header("Nama scene (harus sama persis, termasuk spasi)")]
    public string namaSceneGame = "Test bot";

    [Header("Opsional: panel settings")]
    public GameObject panelSettings;

    public void MulaiGame()
    {
        SceneManager.LoadScene(namaSceneGame);
    }

    public void BukaSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(true);
        else Debug.Log("Panel Settings belum dibuat");
    }

    public void TutupSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(false);
    }

    public void KeluarGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
}