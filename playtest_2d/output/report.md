# Laporan Playtest Simulasi 2D Array: Baseline vs Fuzzy Mamdani Director

## 1. Ringkasan Eksekutif
- **Total run simulasi**: `800` run (`400` pasang skenario identik across `4` profil pemain).
- **Representasi game**: 2D array integer `133 x 101` (1 sel = 1.0 m) diekstrak langsung dari `SampleScene.unity` (`shortest_path_start_to_exit = 529 m`).
- **Aturan penglihatan**: pemain hanya melihat `3.5 m` dalam gelap atau hingga ujung sorot senter (`15.0 m`, kerucut `55°`), sedangkan monster memiliki penglihatan gelap `20.0 m` (`120°`).
- **Waktu eksekusi**: `55.78` detik.
- **Catch Rate (Pemain Tertangkap) Keseluruhan**: Baseline `38.00%` -> Fuzzy `77.50%` (**+39.50 pp**, McNemar exact `p = 6.686e-43`, Fisher exact `p = 3.697e-30`).
- **Escape Rate Keseluruhan**: Baseline `52.50%` -> Fuzzy `12.75%`.
- **Rata-rata Chase**: `1.73` -> `2.53` per skenario (`Wilcoxon p = 8.172e-34`), dengan rata-rata `0.82` ambush dan `2.96` cue sound pada mode Fuzzy.

## 2. Perbandingan Per Profil Pemain

| Profil Pemain | N | Catch Rate Base | Catch Rate Fuzzy | Selisih (pp) | Escape Base | Escape Fuzzy | Ambush/Run | McNemar p-value |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Experienced (Jalan Mundur + Senter) | 100 | 14.0% | 89.0% | +75.0 | 86.0% | 11.0% | 1.20 | 5.294e-23 |
| Normal Runner (Lari ke Exit) | 100 | 6.0% | 73.0% | +67.0 | 94.0% | 27.0% | 1.28 | 2.372e-19 |
| Cautious Stealth (Jalan Pelan) | 100 | 70.0% | 87.0% | +17.0 | 30.0% | 13.0% | 0.69 | 7.629e-05 |
| Explorer / Pemula (Eksplorasi) | 100 | 62.0% | 61.0% | -1.0 | 0.0% | 0.0% | 0.12 | 1.000e+00 |

## 3. Metrik Tekanan & Progres Pemain

| Profil Pemain | Chases (Base / Fuzzy) | Freezes (Base / Fuzzy) | Min Dist to Exit (Base / Fuzzy) | Survival Time saat Tertangkap (Base / Fuzzy) |
|---|---:|---:|---:|---:|
| Experienced (Jalan Mundur + Senter) | 1.37 / 2.53 | 1.94 / 2.26 | 47.9m / 212.4m | 25.6s / 40.0s |
| Normal Runner (Lari ke Exit) | 1.75 / 2.95 | 3.15 / 4.52 | 19.8m / 159.2m | 35.8s / 50.2s |
| Cautious Stealth (Jalan Pelan) | 2.02 / 2.70 | 3.08 / 3.82 | 226.4m / 266.8m | 50.9s / 54.9s |
| Explorer / Pemula (Eksplorasi) | 1.76 / 1.93 | 4.00 / 4.05 | 491.4m / 492.5m | 78.8s / 76.5s |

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