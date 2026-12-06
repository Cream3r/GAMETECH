using UnityEngine;
using UnityEngine.SceneManagement;

// Jalan paling akhir supaya bisa mengunci pose kamera setelah script lain selesai.
[DefaultExecutionOrder(10000)]
public class PauseController : MonoBehaviour
{
    [Header("Tombol keyboard")]
    public KeyCode tombolPause = KeyCode.Escape;
    public KeyCode tombolControls = KeyCode.C;

    [Header("Drag dari Hierarchy")]
    public GameObject panelPause;
    public GameObject panelSettings;
    public GameObject panelControls;

    [Header("Scene")]
    public string namaSceneMainMenu = "MainMenu";

    [Header("Script player yang perlu di-disable saat pause")]
    public MonoBehaviour[] scriptPlayerUntukDisable;

    [Header("Drag CameraHeadBob dari Main Camera (biar posisi direset pas pause)")]
    public CameraHeadBob headBob;

    [Header("Debug")]
    [Tooltip("Kunci pose player + kamera selama pause, dan tulis di Console apa yang berubah.")]
    public bool kunciPoseSaatPause = true;
    public bool logDebug = true;

    bool isPaused = false;
    bool controlsDariHud = false;

    Transform camTf;
    Transform rootTf;
    Vector3 savedCamLocalPos;
    Quaternion savedCamLocalRot;
    Vector3 savedRootPos;
    Quaternion savedRootRot;
    bool poseSaved = false;
    bool driftSudahDilog = false;

    void Start()
    {
        if (panelPause != null) panelPause.SetActive(false);
        if (panelSettings != null) panelSettings.SetActive(false);
        if (panelControls != null) panelControls.SetActive(false);
        Time.timeScale = 1f;
        AudioListener.pause = false;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // Cari kamera dan root player
        if (headBob != null) camTf = headBob.transform;
        else if (Camera.main != null) camTf = Camera.main.transform;

        if (headBob != null && headBob.player != null) rootTf = headBob.player.transform;
        else if (camTf != null) rootTf = camTf.root;
    }

    void Update()
    {
        if (Input.GetKeyDown(tombolPause))
        {
            if (panelSettings != null && panelSettings.activeSelf) { TutupSettings(); return; }
            if (panelControls != null && panelControls.activeSelf) { TutupControls(); return; }

            if (isPaused) Resume(); else Pause();
        }

        if (Input.GetKeyDown(tombolControls))
        {
            if (panelSettings != null && panelSettings.activeSelf) return;

            if (panelControls != null && panelControls.activeSelf) TutupControls();
            else BukaControls();
        }
    }

    void LateUpdate()
    {
        if (!isPaused || !poseSaved || !kunciPoseSaatPause) return;
        if (camTf == null || rootTf == null) return;

        float driftRoot = Vector3.Distance(rootTf.position, savedRootPos);
        float driftCam = Vector3.Distance(camTf.localPosition, savedCamLocalPos);
        float driftRot = Quaternion.Angle(camTf.localRotation, savedCamLocalRot);

        if (logDebug && !driftSudahDilog && (driftRoot > 0.01f || driftCam > 0.01f || driftRot > 0.5f))
        {
            driftSudahDilog = true;
            Debug.LogWarning(
                "[PauseController] Pose berubah SAAT PAUSE!\n" +
                $"Player root: {savedRootPos} -> {rootTf.position} (selisih {driftRoot:F3})\n" +
                $"Kamera local pos: {savedCamLocalPos} -> {camTf.localPosition} (selisih {driftCam:F3})\n" +
                $"Kamera local rot: selisih {driftRot:F1} derajat\n" +
                "Cari script/Animator/Timeline lain yang menggerakkan Player atau Main Camera.");
        }

        // Paksa balik ke pose saat pause dimulai
        rootTf.SetPositionAndRotation(savedRootPos, savedRootRot);
        camTf.localPosition = savedCamLocalPos;
        camTf.localRotation = savedCamLocalRot;
    }

    void FreezeSemua()
    {
        driftSudahDilog = false;

        Vector3 camPosSebelum = camTf != null ? camTf.localPosition : Vector3.zero;
        Quaternion camRotSebelum = camTf != null ? camTf.localRotation : Quaternion.identity;

        if (rootTf != null)
        {
            savedRootPos = rootTf.position;
            savedRootRot = rootTf.rotation;
        }

        // Reset kamera DULU, lalu disable komponennya supaya LateUpdate-nya
        // tidak menimpa posisi hasil reset.
        if (headBob != null)
        {
            headBob.ResetToRest();
            headBob.enabled = false;
        }

        if (camTf != null)
        {
            float geser = Vector3.Distance(camPosSebelum, camTf.localPosition);

            if (logDebug)
                Debug.Log($"[PauseController] Kamera sebelum reset: {camPosSebelum}, sesudah reset: {camTf.localPosition} (selisih {geser:F3})");

            // Bob normal paling banyak menggeser ~0.5 meter. Kalau lebih, berarti
            // restPosition di CameraHeadBob salah -> jangan pakai hasil reset.
            if (geser > 0.5f)
            {
                Debug.LogWarning("[PauseController] ResetToRest memindahkan kamera terlalu jauh. restPosition kemungkinan salah (kamera dipindah script lain setelah Awake). Pose sebelum reset dipakai.");
                camTf.localPosition = camPosSebelum;
                camTf.localRotation = camRotSebelum;
            }

            savedCamLocalPos = camTf.localPosition;
            savedCamLocalRot = camTf.localRotation;
            poseSaved = true;
        }

        Time.timeScale = 0f;
        AudioListener.pause = true; // hentikan semua suara (langkah kaki, monster, dll)
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (scriptPlayerUntukDisable != null)
        {
            foreach (var s in scriptPlayerUntukDisable)
            {
                if (s != null) s.enabled = false;
            }
        }
    }

    void UnfreezeSemua()
    {
        poseSaved = false;

        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (headBob != null) headBob.enabled = true;

        if (scriptPlayerUntukDisable != null)
        {
            foreach (var s in scriptPlayerUntukDisable)
            {
                if (s != null) s.enabled = true;
            }
        }
    }

    public void Pause()
    {
        isPaused = true;
        FreezeSemua();
        if (panelPause != null) panelPause.SetActive(true);
    }

    public void Resume()
    {
        isPaused = false;
        UnfreezeSemua();
        if (panelPause != null) panelPause.SetActive(false);
    }

    public void BukaSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(true);
        if (panelPause != null) panelPause.SetActive(false);
    }

    public void TutupSettings()
    {
        if (panelSettings != null) panelSettings.SetActive(false);
        if (panelPause != null) panelPause.SetActive(true);
    }

    public void BukaControls()
    {
        controlsDariHud = (panelPause == null || !panelPause.activeSelf);

        if (controlsDariHud)
        {
            isPaused = true;
            FreezeSemua();
        }

        if (panelControls != null) panelControls.SetActive(true);
        if (panelPause != null) panelPause.SetActive(false);
    }

    public void TutupControls()
    {
        if (panelControls != null) panelControls.SetActive(false);

        if (controlsDariHud) Resume();
        else if (panelPause != null) panelPause.SetActive(true);
    }

    public void RestartGame()
    {
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void ExitToMenu()
    {
        Time.timeScale = 1f;
        AudioListener.pause = false;
        // Kursor harus bebas supaya tombol di MainMenu bisa diklik
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(namaSceneMainMenu);
    }
}