using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class SettingsController : MonoBehaviour
{
    public static bool SfxAktif
    {
        get { return PlayerPrefs.GetInt("sfx", 1) == 1; }
    }

    [Header("Drag dari Hierarchy")]
    public Toggle sfxToggle;
    public Toggle bgmToggle;
    public Slider volumeSlider;
    public TMP_Text persenText;
    public AudioSource bgmSource;    // drag AudioSource musik di sini, sisanya otomatis dianggap SFX

    [Header("Sensitivitas mouse (opsional)")]
    public Slider sensitivitySlider;
    [Tooltip("Sensitivitas awal kalau pemain belum pernah mengubahnya (sama dengan PlayerMovement).")]
    public float defaultSensitivity = 0.1f;

    /// <summary>Sensitivitas mouse yang disimpan (dipakai PlayerMovement saat mulai).</summary>
    public static bool AdaSensitivitas => PlayerPrefs.HasKey("sensitivity");
    public static float Sensitivitas => PlayerPrefs.GetFloat("sensitivity", 0.1f);

    void Start()
    {
        bool sfx = PlayerPrefs.GetInt("sfx", 1) == 1;
        bool bgm = PlayerPrefs.GetInt("bgm", 1) == 1;
        float volume = PlayerPrefs.GetFloat("volume", 0.5f);

        sfxToggle.SetIsOnWithoutNotify(sfx);
        if (bgmToggle != null) bgmToggle.SetIsOnWithoutNotify(bgm);
        volumeSlider.SetValueWithoutNotify(volume);

        sfxToggle.onValueChanged.AddListener(SetSfx);
        if (bgmToggle != null) bgmToggle.onValueChanged.AddListener(SetBgm);
        volumeSlider.onValueChanged.AddListener(SetVolume);

        if (sensitivitySlider != null)
        {
            float sens = PlayerPrefs.GetFloat("sensitivity", defaultSensitivity);
            sensitivitySlider.SetValueWithoutNotify(sens);
            sensitivitySlider.onValueChanged.AddListener(SetSensitivity);
            SetSensitivity(sens);
        }

        SetSfx(sfx);
        SetBgm(bgm);
        SetVolume(volume);
    }

    public void SetSfx(bool aktif)
    {
        PlayerPrefs.SetInt("sfx", aktif ? 1 : 0);

        // Cari SEMUA AudioSource yang ada di scene saat ini (termasuk yang nonaktif)
        AudioSource[] semuaAudio = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        foreach (var src in semuaAudio)
        {
            if (src == null) continue;
            if (bgmSource != null && src == bgmSource) continue; // skip BGM, itu diatur toggle terpisah
            src.mute = !aktif;
        }
    }

    public void SetBgm(bool aktif)
    {
        if (bgmSource != null) bgmSource.mute = !aktif;
        PlayerPrefs.SetInt("bgm", aktif ? 1 : 0);
    }

    public void SetSensitivity(float nilai)
    {
        PlayerPrefs.SetFloat("sensitivity", nilai);
        foreach (PlayerMovement pm in FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            pm.mouseSensitivity = nilai;
    }

    public void SetVolume(float nilai)
    {
        AudioListener.volume = nilai;
        if (persenText != null) persenText.text = Mathf.RoundToInt(nilai * 100f) + "%";
        PlayerPrefs.SetFloat("volume", nilai);
    }
}