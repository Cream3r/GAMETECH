# Laporan Playtest Simulasi 2D Array: Baseline vs Fuzzy Mamdani Director

## 1. Ringkasan Eksekutif
- **Total run simulasi**: `800` run (`400` pasang skenario identik across `4` profil pemain).
- **Representasi game**: 2D array integer `133 x 101` (1 sel = 1.0 m) diekstrak langsung dari `SampleScene.unity` (`shortest_path_start_to_exit = 529 m`).
- **Waktu eksekusi**: `44.47` detik.
- **Catch Rate (Pemain Tertangkap) Keseluruhan**: Baseline `36.50%` -> Fuzzy `75.75%` (**+39.25 pp**, McNemar exact `p = 8.924e-45`, Fisher exact `p = 1.735e-29`).
- **Escape Rate Keseluruhan**: Baseline `53.25%` -> Fuzzy `13.75%`.
- **Rata-rata Chase**: `1.76` -> `2.58` per skenario (`Wilcoxon p = 1.502e-30`), dengan rata-rata `0.83` ambush dan `3.05` cue sound pada mode Fuzzy.

## 2. Perbandingan Per Profil Pemain

| Profil Pemain | N | Catch Rate Base | Catch Rate Fuzzy | Selisih (pp) | Escape Base | Escape Fuzzy | Ambush/Run | McNemar p-value |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Experienced (Jalan Mundur + Senter) | 100 | 14.0% | 89.0% | +75.0 | 86.0% | 11.0% | 1.20 | 5.294e-23 |
| Normal Runner (Lari ke Exit) | 100 | 3.0% | 69.0% | +66.0 | 97.0% | 31.0% | 1.36 | 2.711e-20 |
| Cautious Stealth (Jalan Pelan) | 100 | 70.0% | 87.0% | +17.0 | 30.0% | 13.0% | 0.64 | 7.629e-05 |
| Explorer / Pemula (Eksplorasi) | 100 | 59.0% | 58.0% | -1.0 | 0.0% | 0.0% | 0.12 | 1.000e+00 |

## 3. Metrik Tekanan & Progres Pemain

| Profil Pemain | Chases (Base / Fuzzy) | Freezes (Base / Fuzzy) | Min Dist to Exit (Base / Fuzzy) | Survival Time saat Tertangkap (Base / Fuzzy) |
|---|---:|---:|---:|---:|
| Experienced (Jalan Mundur + Senter) | 1.37 / 2.53 | 1.94 / 2.26 | 47.9m / 212.5m | 25.6s / 40.0s |
| Normal Runner (Lari ke Exit) | 1.86 / 3.13 | 3.24 / 4.67 | 10.0m / 148.3m | 31.0s / 51.0s |
| Cautious Stealth (Jalan Pelan) | 2.04 / 2.89 | 3.13 / 4.14 | 231.0m / 278.4m | 49.2s / 51.6s |
| Explorer / Pemula (Eksplorasi) | 1.79 / 1.78 | 4.10 / 3.86 | 491.3m / 493.3m | 68.4s / 66.0s |

## 4. Contoh Representasi 2D Array (`env.to_2d_array()`)
Legenda: `#` = tembok, `.` = lantai, `P` = pemain, `M` = monster patrol, `C` = monster chase, `F` = monster frozen, `E` = exit.
```text
...........##.....##.........
...........##.....##.........
...........##.....##.....##..
######.....##.....##.....##..
...........##............##..
...........##............##..
...........##............##..
...........##............##..
...........##............##..
#############......##########
#############......##########
...........##......##........
...........##......##........
...........##......##........
...........##......##........
...........##......##........
...........##......##........
...........##......##........
...........##.P....##........
...........##......##........
#############################
```

## 5. Artefak Output
- `results.csv`: Data mentah seluruh run simulasi.
- `summary.json`: Ringkasan statistik lengkap dan p-value.
- `comparison_charts.png`: Grafik perbandingan Catch Rate, Escape Rate, Chase/Ambush, dan Min Distance to Exit.
- `maze_2d_replay.png`: Visualisasi lintasan 2D array berpasangan (Profil `experienced_backward`, Seed `#43`).