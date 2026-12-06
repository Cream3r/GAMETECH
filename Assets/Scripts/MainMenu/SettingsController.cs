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

    public void SetVolume(float nilai)
    {
        AudioListener.volume = nilai;
        if (persenText != null) persenText.text = Mathf.RoundToInt(nilai * 100f) + "%";
        PlayerPrefs.SetFloat("volume", nilai);
    }
}