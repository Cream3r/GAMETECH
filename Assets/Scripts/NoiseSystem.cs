using System;
using UnityEngine;

/// <summary>
/// Global "sound" broadcast. Anything can make a noise; anything can listen.
/// The player calls MakeNoise while walking/running, the monster listens.
/// </summary>
public static class NoiseSystem
{
    /// <summary>position, radius (how far away it can be heard)</summary>
    public static event Action<Vector3, float> NoiseMade;

    public static void MakeNoise(Vector3 position, float radius)
    {
        NoiseMade?.Invoke(position, radius);
    }
}
