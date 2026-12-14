# Laporan Playtest Simulasi 2D Array: Baseline vs 3 Algoritma Fuzzy (Mamdani, Sugeno, Tsukamoto)

## 1. Ringkasan Eksekutif
- **Total run simulasi**: `1600` run (`400` pasang skenario identik across `4` profil pemain x `4` mode).
- **Model Fuzzy (`e3d9d51`)**: 4 input (`Rasio Belakang`, `Waktu Sejak Ancaman`, `Kecepatan Progres`, `Aktivitas Gerak`), 81 aturan, `MixEffects` (`cueLeadTime = 2.0s`, `NearPlayerNodeChance`, `startTimerOnFirstEncounter = true`).
- **Representasi game**: 2D array integer `133 x 101` (1 sel = 1.0 m, `shortest_path_start_to_exit = 529 m`).
- **Aturan penglihatan**: pemain melihat `3.5 m` dalam gelap atau hingga ujung sorot senter (`15.0 m`, kerucut `55°`), sedangkan monster memiliki penglihatan gelap `20.0 m` (`120°`).
- **Waktu eksekusi**: `121.64` detik.

## 2. Perbandingan Keseluruhan (4 Mode)

| Mode | Catch Rate | Selisih vs Baseline | Escape Rate | Mean Chases | Ambush/Run | Cue/Run | Mean Threat | Min Dist to Exit | Eval Time (us) | McNemar p vs Base |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **Baseline** | 38.00% | - | 52.50% | 1.73 | 0.00 | 0.00 | 0.00 | 196.4m | 0.00 | - |
| **Mamdani** | 81.50% | +43.50 pp | 8.75% | 2.50 | 0.82 | 0.90 | 33.67 | 324.9m | 44.04 | 7.797e-45 |
| **Sugeno** | 82.00% | +44.00 pp | 8.00% | 2.46 | 0.79 | 0.86 | 33.22 | 326.9m | 28.77 | 3.684e-47 |
| **Tsukamoto** | 81.75% | +43.75 pp | 8.75% | 2.54 | 0.84 | 0.92 | 35.93 | 328.2m | 28.83 | 6.450e-49 |

## 3. Catch Rate & Ambush Per Profil Pemain

| Profil Pemain | Base Catch | Mamdani Catch (Ambush) | Sugeno Catch (Ambush) | Tsukamoto Catch (Ambush) | Base Escape -> Terbaik Fuzzy Escape |
|---|---:|---:|---:|---:|---:|
| Experienced (Jalan Mundur + Senter) | 14.0% | 98.0% (0.85) | 98.0% (0.85) | 98.0% (0.88) | 86.0% -> 2.0% |
| Normal Runner (Lari ke Exit) | 6.0% | 90.0% (1.79) | 93.0% (1.77) | 86.0% (1.78) | 94.0% -> 7.0% |
| Cautious Stealth (Jalan Pelan) | 70.0% | 77.0% (0.31) | 77.0% (0.20) | 81.0% (0.31) | 30.0% -> 19.0% |
| Explorer / Pemula (Eksplorasi) | 62.0% | 61.0% (0.34) | 60.0% (0.33) | 62.0% (0.38) | 0.0% -> 0.0% |

## 4. Perbandingan Antar-3 Metode Fuzzy (Pairwise)

| Pasangan Metode | Selisih Catch Rate | McNemar p-value | Threat Wilcoxon p | Chases Wilcoxon p |
|---|---:|---:|---:|---:|
| `Mamdani vs Sugeno` | +0.50 pp | 7.744e-01 | 5.310e-08 | 4.535e-02 |
| `Mamdani vs Tsukamoto` | +0.25 pp | 1.000e+00 | 1.661e-20 | 9.359e-01 |
| `Sugeno vs Tsukamoto` | -0.25 pp | 1.000e+00 | 9.530e-34 | 1.968e-01 |

## 5. Artefak Output
- `results.csv`: Data mentah seluruh run simulasi.
- `summary.json`: Ringkasan statistik lengkap dan uji hipotesis.
- `comparison_charts.png`: Grafik perbandingan 4 mode (Catch Rate, Escape Rate, Chase/Ambush, Mean Threat & Speed).
- `maze_2d_replay.png`: Visualisasi lintasan 2D array 4 mode (Profil `experienced_backward`, Seed `#43`).