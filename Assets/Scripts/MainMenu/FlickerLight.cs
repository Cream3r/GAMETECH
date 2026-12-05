using UnityEngine;
using System.Collections;

public class FlickerLight : MonoBehaviour
{
    [Header("Kedipan halus")]
    public float smoothSpeed = 2f;
    [Range(0f, 1f)] public float smoothAmount = 0.1f;

    [Header("Kedip (jarang)")]
    public Vector2 jedaAntarKedip = new Vector2(8f, 20f);
    public Vector2Int jumlahKedipBeruntun = new Vector2Int(2, 4); // tak tak tak
    public Vector2 jedaTiapKlik = new Vector2(0.05f, 0.18f);
    public Vector2 durasiMati = new Vector2(0.1f, 0.3f);
    [Range(0f, 1f)] public float blackoutIntensity = 0f;

    [Header("Monster")]
    public GameObject monster;
    [Range(0f, 1f)] public float peluangMuncul = 0.5f;
    public float lamaMonsterTerlihat = 0.15f;

    [Header("Suara klik senter")]
    public AudioClip[] suaraKlikSenter;   // isi 1 atau lebih, dipilih acak
    [Range(0f, 1f)] public float volumeKlik = 1f;
    public Vector2 variasiPitch = new Vector2(0.95f, 1.05f);

    Light lampu;
    AudioSource sumberSuara;
    float baseIntensity;
    float seed;
    float blackoutFactor = 1f;

    void Awake()
    {
        lampu = GetComponent<Light>();
        baseIntensity = lampu.intensity;
        seed = Random.value * 100f;
        if (monster != null) monster.SetActive(false);

        sumberSuara = GetComponent<AudioSource>();
        if (sumberSuara == null) sumberSuara = gameObject.AddComponent<AudioSource>();
        sumberSuara.playOnAwake = false;
        sumberSuara.spatialBlend = 0f;
    }

    void Start()
    {
        StartCoroutine(KedipRoutine());
    }

    void Update()
    {
        float noise = Mathf.PerlinNoise(seed, Time.time * smoothSpeed);
        float factor = 1f - smoothAmount * (1f - noise);
        lampu.intensity = baseIntensity * factor * blackoutFactor;
    }

    void Klik()
    {
        if (suaraKlikSenter == null || suaraKlikSenter.Length == 0) return;
        AudioClip klip = suaraKlikSenter[Random.Range(0, suaraKlikSenter.Length)];
        if (klip == null) return;
        sumberSuara.pitch = Random.Range(variasiPitch.x, variasiPitch.y);
        sumberSuara.PlayOneShot(klip, volumeKlik);
    }

    void Mati() { blackoutFactor = blackoutIntensity; Klik(); }
    void Nyala() { blackoutFactor = 1f; Klik(); }

    IEnumerator KedipRoutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(Random.Range(jedaAntarKedip.x, jedaAntarKedip.y));

            bool munculkan = monster != null && Random.value < peluangMuncul;

            // kedip beruntun: tak tak tak
            int jumlah = Random.Range(jumlahKedipBeruntun.x, jumlahKedipBeruntun.y + 1);
            for (int i = 0; i < jumlah; i++)
            {
                Mati();
                yield return new WaitForSeconds(Random.Range(jedaTiapKlik.x, jedaTiapKlik.y));
                Nyala();
                yield return new WaitForSeconds(Random.Range(jedaTiapKlik.x, jedaTiapKlik.y));
            }

            if (munculkan)
            {
                // mati, lalu nyala sekilas dengan monster
                Mati();
                yield return new WaitForSeconds(Random.Range(durasiMati.x, durasiMati.y));

                monster.SetActive(true);
                Nyala();
                yield return new WaitForSeconds(lamaMonsterTerlihat);

                monster.SetActive(false);
                Mati();
                yield return new WaitForSeconds(Random.Range(0.1f, 0.25f));
                Nyala();
            }
        }
    }
}