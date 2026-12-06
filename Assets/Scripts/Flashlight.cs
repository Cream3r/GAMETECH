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

    [Header("Debug")]
    public bool showBatteryOnScreen = true;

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

    void OnGUI()
    {
        if (!showBatteryOnScreen) return;
        string text = IsDead ? "Flashlight: DEAD" : $"Flashlight: {(IsOn ? "ON" : "OFF")}  Battery: {BatteryPercent * 100f:0}%";
        GUI.Label(new Rect(10, 10, 400, 25), text);
    }
}
