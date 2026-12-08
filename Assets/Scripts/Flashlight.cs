using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Player flashlight. F toggles it. The battery drains while it is on
/// and once it hits 0 the flashlight is dead for good.
/// The monster asks IsIlluminating() to know if it is being lit (and freezes).
/// Put this on the flashlight object under the Main Camera.
/// </summary>
public class Flashlight : MonoBehaviour
{
    public static readonly List<Flashlight> All = new List<Flashlight>();

    [Header("References")]
    [Tooltip("The Spot Light of the flashlight.")]
    public Light spotLight;

    [Header("Battery")]
    [Tooltip("How many seconds the flashlight can stay on in total.")]
    public float maxBattery = 120f;
    public bool startOn = false;

    [Header("Monster detection")]
    [Tooltip("Layers that can block the light (walls). Leave on Everything if unsure.")]
    public LayerMask blockingLayers = ~0;

    [Header("Petunjuk baterai di layar")]
    public bool showBatteryOnScreen = true;
    [Tooltip("Ukuran tulisan baterai.")]
    [Range(8, 100)] public int batteryFontSize = 14;
    [Tooltip("Posisi dari pojok kiri atas layar (pixel).")]
    public Vector2 batteryPosition = new Vector2(10f, 10f);
    public Color batteryTextColor = Color.white;
    public bool batteryBold = false;
    [Tooltip("Centang: ukuran & posisi ikut besar layar (diatur untuk layar 1080p), jadi di layar kecil/web tetap sebanding.")]
    public bool scaleWithScreen = false;

    [Header("Petunjuk awal di tengah layar")]
    [Tooltip("Tampilkan petunjuk saat scene dimulai (juga setiap respawn/restart, karena scene dimuat ulang).")]
    public bool showStartHint = true;
    public string startHintText = "Press F to turn on flashlight";
    [Tooltip("Berapa detik petunjuk tampil.")]
    public float startHintDuration = 5f;
    [Tooltip("Hanya tampil di scene dengan nama ini. Kosongkan = di semua scene.")]
    public string startHintScene = "SampleScene";
    [Range(8, 120)] public int startHintFontSize = 36;
    public Color startHintColor = Color.white;
    [Tooltip("Lama fade in / fade out (detik).")]
    public float startHintFade = 0.5f;
    [Tooltip("Centang: petunjuk langsung hilang begitu senter dinyalakan.")]
    public bool hideHintWhenTurnedOn = false;

    public float Battery { get; private set; }
    public float BatteryPercent => maxBattery > 0f ? Battery / maxBattery : 0f;
    public bool IsOn { get; private set; }
    public bool IsDead => Battery <= 0f;

    Transform owner; // the player, so the light check ignores the player's own collider

    void Awake()
    {
        if (spotLight == null) spotLight = GetComponentInChildren<Light>();
        Battery = maxBattery;
        CharacterController cc = GetComponentInParent<CharacterController>();
        owner = cc != null ? cc.transform : transform.root;
        SetOn(startOn);
    }

    void OnEnable() => All.Add(this);
    void OnDisable() => All.Remove(this);

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.fKey.wasPressedThisFrame && !ReadablePaper.IsReading && !PauseController.IsPaused)
            Toggle();

        if (IsOn)
        {
            Battery = Mathf.Max(0f, Battery - Time.deltaTime);
            if (Battery <= 0f) SetOn(false);
        }

        // Timer petunjuk berhenti saat game di-pause (Time.deltaTime = 0).
        if (hintTimeLeft > 0f)
        {
            hintTimeLeft -= Time.deltaTime;
            if (hideHintWhenTurnedOn && IsOn) hintTimeLeft = Mathf.Min(hintTimeLeft, startHintFade);
        }
    }

    float hintTimeLeft;
    GUIStyle hintStyle;

    void Start()
    {
        bool rightScene = string.IsNullOrEmpty(startHintScene) || gameObject.scene.name == startHintScene;
        hintTimeLeft = showStartHint && rightScene ? startHintDuration : 0f;
    }

    /// <summary>On -> off, off -> on. Use in a Signal Receiver / UnityEvent.</summary>
    public void Toggle() => SetOn(!IsOn);

    /// <summary>Turn on (does nothing if the battery is dead). Use in a Signal Receiver / UnityEvent.</summary>
    public void TurnOn() => SetOn(true);

    /// <summary>Turn off. Use in a Signal Receiver / UnityEvent.</summary>
    public void TurnOff() => SetOn(false);

    public void SetOn(bool on)
    {
        IsOn = on && !IsDead;
        if (spotLight != null) spotLight.enabled = IsOn;
    }

    /// <summary>Is this point inside the light cone, in range, and not behind a wall?</summary>
    public bool IsIlluminating(Vector3 point, Transform target)
    {
        if (!IsOn || spotLight == null) return false;

        Vector3 from = spotLight.transform.position;
        Vector3 toPoint = point - from;
        float dist = toPoint.magnitude;
        if (dist > spotLight.range) return false;

        float angle = Vector3.Angle(spotLight.transform.forward, toPoint);
        if (angle > spotLight.spotAngle * 0.5f) return false;

        return LineOfSight.IsClear(from, point, owner, target, blockingLayers);
    }

    void DrawStartHint()
    {
        if (hintTimeLeft <= 0f) return;
        // Jangan tutupi menu pause, kertas, jumpscare, atau layar akhir.
        if (PauseController.IsPaused || ReadablePaper.IsReading || MonsterJumpscare.IsPlaying ||
            GameOverScreen.IsShown || (EndScreenUI.Instance != null && EndScreenUI.Instance.IsShown)) return;

        float shown = startHintDuration - hintTimeLeft;
        float fade = Mathf.Max(0.01f, startHintFade);
        float alpha = Mathf.Clamp01(Mathf.Min(shown / fade, hintTimeLeft / fade));

        float scale = scaleWithScreen ? Screen.height / 1080f : 1f;
        if (hintStyle == null)
            hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        hintStyle.fontSize = Mathf.Max(1, Mathf.RoundToInt(startHintFontSize * scale));

        Rect r = new Rect(0f, 0f, Screen.width, Screen.height);
        Color c = startHintColor;
        // Bayangan hitam tipis supaya terbaca di tempat terang maupun gelap.
        hintStyle.normal.textColor = new Color(0f, 0f, 0f, c.a * alpha * 0.8f);
        GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), startHintText, hintStyle);
        hintStyle.normal.textColor = new Color(c.r, c.g, c.b, c.a * alpha);
        GUI.Label(r, startHintText, hintStyle);
    }

    GUIStyle batteryStyle;

    void OnGUI()
    {
        DrawStartHint();
        if (!showBatteryOnScreen) return;
        string text = $"Battery: {BatteryPercent * 100f:0}%";

        float scale = scaleWithScreen ? Screen.height / 1080f : 1f;
        if (batteryStyle == null) batteryStyle = new GUIStyle(GUI.skin.label) { wordWrap = false };
        batteryStyle.fontSize = Mathf.Max(1, Mathf.RoundToInt(batteryFontSize * scale));
        batteryStyle.fontStyle = batteryBold ? FontStyle.Bold : FontStyle.Normal;
        batteryStyle.normal.textColor = batteryTextColor;

        Vector2 size = batteryStyle.CalcSize(new GUIContent(text));
        GUI.Label(new Rect(batteryPosition.x * scale, batteryPosition.y * scale, size.x, size.y), text, batteryStyle);
    }
}
