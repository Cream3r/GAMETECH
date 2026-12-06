using UnityEngine;
using UnityEngine.InputSystem;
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

    /// <summary>True while the pause menu / controls panel has the game paused.</summary>
    public static bool IsPaused { get; private set; }

    bool isPaused = false;
    float kunciMouseSampai = -1f; // sampai kapan mouse dipaksa terkunci lagi setelah resume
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
        IsPaused = false;

        // Cari CameraHeadBob sendiri kalau belum di-drag.
        if (headBob == null) headBob = FindFirstObjectByType<CameraHeadBob>();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // Cari kamera dan root player
        if (headBob != null) camTf = headBob.transform;
        else if (Camera.main != null) camTf = Camera.main.transform;

        if (headBob != null && headBob.player != null) rootTf = headBob.player.transform;
        else if (camTf != null) rootTf = camTf.root;

        if (logDebug)
            Debug.Log($"[PauseController] Siap. Pause={tombolPause} (panel: {(panelPause != null ? panelPause.name : "KOSONG")}), Controls={tombolControls} (panel: {(panelControls != null ? panelControls.name : "KOSONG")})");
    }

    void Update()
    {
        // Di Editor, Esc selalu melepas kunci mouse. Setelah resume, kunci lagi beberapa frame
        // supaya Esc yang dipakai untuk menutup pause tidak membuat mouse tetap lepas.
        if (!isPaused && Time.unscaledTime < kunciMouseSampai && Cursor.lockState != CursorLockMode.Locked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        bool pausePressed = Ditekan(tombolPause);
        bool controlsPressed = Ditekan(tombolControls);
        if (!pausePressed && !controlsPressed) return;

        // Jangan buka pause/controls saat baca kertas, saat jumpscare, atau saat layar YOU DIED / YOU ESCAPED.
        if (!isPaused)
        {
            string alasan = null;
            if (ReadablePaper.IsReading) alasan = "sedang baca kertas";
            else if (MonsterJumpscare.IsPlaying) alasan = "jumpscare sedang jalan";
            else if (GameOverScreen.IsShown || (EndScreenUI.Instance != null && EndScreenUI.Instance.IsShown)) alasan = "layar YOU DIED / YOU ESCAPED";
            if (alasan != null)
            {
                if (logDebug) Debug.Log("[PauseController] Tombol diabaikan: " + alasan);
                return;
            }
        }

        if (pausePressed)
        {
            if (logDebug) Debug.Log("[PauseController] " + tombolPause + " ditekan");
            if (panelSettings != null && panelSettings.activeSelf) { TutupSettings(); return; }
            if (panelControls != null && panelControls.activeSelf) { TutupControls(); return; }

            if (isPaused) Resume(); else Pause();
            return;
        }

        if (controlsPressed)
        {
            if (logDebug) Debug.Log("[PauseController] " + tombolControls + " ditekan");
            if (panelSettings != null && panelSettings.activeSelf) return;

            if (panelControls != null && panelControls.activeSelf) TutupControls();
            else BukaControls();
        }
    }

    // Baca tombol lewat Input System baru (sama seperti PlayerMovement), jadi tidak tergantung setting "Active Input Handling".
    static bool Ditekan(KeyCode kode)
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return false;
        if (!System.Enum.TryParse(kode.ToString(), out Key key) || key == Key.None) return false;
        return kb[key].wasPressedThisFrame;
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

        IsPaused = true;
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
        IsPaused = false;
        kunciMouseSampai = Time.unscaledTime + 0.3f;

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
        IsPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void ExitToMenu()
    {
        IsPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        // Kursor harus bebas supaya tombol di MainMenu bisa diklik
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(namaSceneMainMenu);
    }
}