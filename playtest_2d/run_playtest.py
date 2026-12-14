"""Batch paired playtest runner comparing Baseline vs Mamdani vs Sugeno vs Tsukamoto in 2D array."""

import argparse
import csv
import json
import pathlib
import time
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.colors import ListedColormap
from scipy import stats

from bots import BOT_PROFILES
from fuzzy import FUZZY_METHODS
from game_env import GameEnv, MazeMap

MODES = ("Baseline", *FUZZY_METHODS)
MODE_COLORS = {
    "Baseline": "#4a7c59",
    "Mamdani": "#c53030",
    "Sugeno": "#dd6b20",
    "Tsukamoto": "#6b46c1",
}
PROFILE_LABELS = {
    "experienced_backward": "Experienced (Jalan Mundur + Senter)",
    "normal_runner": "Normal Runner (Lari ke Exit)",
    "cautious_stealth": "Cautious Stealth (Jalan Pelan)",
    "explorer": "Explorer / Pemula (Eksplorasi)",
}


def run_episode(maze: MazeMap, profile: str, mode: str, seed: int, record_history: bool = False):
    env = GameEnv(maze, mode=mode, seed=seed, record_history=record_history)
    bot = BOT_PROFILES[profile](env)
    while not env.step(*bot.decide(env.dt)):
        pass
    row = env.summary()
    row["profile"] = profile
    row["seed"] = seed
    return row, env


def mcnemar_exact_p(a0_b1: int, a1_b0: int) -> float:
    n = a0_b1 + a1_b0
    if n == 0:
        return 1.0
    return float(stats.binomtest(min(a0_b1, a1_b0), n, 0.5).pvalue)


def safe_wilcoxon(a: list[float], b: list[float]) -> float:
    diff = [x - y for x, y in zip(a, b)]
    if all(abs(d) < 1e-12 for d in diff):
        return 1.0
    return float(stats.wilcoxon(a, b).pvalue)


def _mode_metrics(rows: list[dict]) -> dict:
    n = len(rows)
    caught = [1 if r["outcome"] == "caught" else 0 for r in rows]
    esc = [1 if r["outcome"] == "escaped" else 0 for r in rows]
    to = [1 if r["outcome"] == "timeout" else 0 for r in rows]
    esc_times = [r["time_s"] for r in rows if r["outcome"] == "escaped"]
    death_times = [r["time_s"] for r in rows if r["outcome"] == "caught"]
    return {
        "n": n,
        "catch_rate": sum(caught) / n,
        "escape_rate": sum(esc) / n,
        "timeout_rate": sum(to) / n,
        "caught_count": sum(caught),
        "escaped_count": sum(esc),
        "timeout_count": sum(to),
        "mean_time_all": float(np.mean([r["time_s"] for r in rows])),
        "mean_escape_time": float(np.mean(esc_times)) if esc_times else None,
        "mean_survival_when_caught": float(np.mean(death_times)) if death_times else None,
        "mean_chases": float(np.mean([r["chases"] for r in rows])),
        "mean_freezes": float(np.mean([r["freezes"] for r in rows])),
        "mean_ambushes": float(np.mean([r["ambushes"] for r in rows])),
        "mean_cues": float(np.mean([r["cues"] for r in rows])),
        "mean_max_threat": float(np.mean([r["max_threat"] for r in rows])),
        "mean_threat": float(np.mean([r["mean_threat"] for r in rows])),
        "mean_min_exit_dist": float(np.mean([r["min_exit_dist_m"] for r in rows])),
        "mean_eval_us": float(np.mean([r["mean_eval_us"] for r in rows])),
    }


def _pair_comparison(rows_a: list[dict], rows_b: list[dict]) -> dict:
    n = len(rows_a)
    ca = [1 if r["outcome"] == "caught" else 0 for r in rows_a]
    cb = [1 if r["outcome"] == "caught" else 0 for r in rows_b]
    a0_b1 = sum(1 for x, y in zip(ca, cb) if x == 0 and y == 1)
    a1_b0 = sum(1 for x, y in zip(ca, cb) if x == 1 and y == 0)
    _, fisher_p = stats.fisher_exact([[sum(ca), n - sum(ca)], [sum(cb), n - sum(cb)]])
    return {
        "catch_rate_diff_pp": (sum(cb) - sum(ca)) / n * 100.0,
        "mcnemar_a0_b1": a0_b1,
        "mcnemar_a1_b0": a1_b0,
        "mcnemar_p": mcnemar_exact_p(a0_b1, a1_b0),
        "fisher_p": float(fisher_p),
        "chases_wilcoxon_p": safe_wilcoxon([r["chases"] for r in rows_a], [r["chases"] for r in rows_b]),
        "min_exit_dist_wilcoxon_p": safe_wilcoxon(
            [r["min_exit_dist_m"] for r in rows_a], [r["min_exit_dist_m"] for r in rows_b]
        ),
        "threat_wilcoxon_p": safe_wilcoxon([r["mean_threat"] for r in rows_a], [r["mean_threat"] for r in rows_b]),
    }


def _compute_block(by_mode_rows: dict[str, list[dict]]) -> dict:
    modes_stats = {m: _mode_metrics(by_mode_rows[m]) for m in MODES}
    vs_baseline = {m: _pair_comparison(by_mode_rows["Baseline"], by_mode_rows[m]) for m in FUZZY_METHODS}
    pairwise_fuzzy = {
        f"{m1}_vs_{m2}": _pair_comparison(by_mode_rows[m1], by_mode_rows[m2])
        for m1, m2 in (("Mamdani", "Sugeno"), ("Mamdani", "Tsukamoto"), ("Sugeno", "Tsukamoto"))
    }
    return {
        "n_pairs": len(by_mode_rows["Baseline"]),
        "modes": modes_stats,
        "vs_baseline": vs_baseline,
        "pairwise_fuzzy": pairwise_fuzzy,
    }


def summarize_all(rows: list[dict], profiles: list[str]) -> dict:
    by_profile = {}
    for prof in profiles:
        by_mode = {m: [r for r in rows if r["profile"] == prof and r["mode"] == m] for m in MODES}
        by_profile[prof] = _compute_block(by_mode)

    all_by_mode = {m: [r for r in rows if r["mode"] == m] for m in MODES}
    return {"overall": _compute_block(all_by_mode), "by_profile": by_profile}


def _sig_star(p: float) -> str:
    if p < 0.001:
        return "***"
    if p < 0.01:
        return "**"
    if p < 0.05:
        return "*"
    return "ns"


def make_comparison_charts(summary: dict, profiles: list[str], out_path: pathlib.Path) -> None:
    plt.rcParams["font.family"] = "DejaVu Sans"
    fig, axes = plt.subplots(2, 2, figsize=(15.5, 10.0))
    fig.patch.set_facecolor("white")

    short_names = [
        "Experienced\n(Mundur)",
        "Normal\nRunner",
        "Cautious\nStealth",
        "Explorer\n(Pemula)",
    ]
    if len(profiles) != 4:
        short_names = profiles
    x = np.arange(len(profiles))
    w = 0.20
    offsets = [-1.5 * w, -0.5 * w, 0.5 * w, 1.5 * w]

    # 1. Catch / Death Rate (%) per Profile
    ax = axes[0, 0]
    for idx, mode in enumerate(MODES):
        vals = [summary["by_profile"][p]["modes"][mode]["catch_rate"] * 100.0 for p in profiles]
        bars = ax.bar(x + offsets[idx], vals, w, label=mode, color=MODE_COLORS[mode])
        for p_idx, b in enumerate(bars):
            lbl = f"{b.get_height():.0f}%"
            if mode != "Baseline":
                sig = _sig_star(summary["by_profile"][profiles[p_idx]]["vs_baseline"][mode]["mcnemar_p"])
                lbl = f"{b.get_height():.0f}%\n{sig}"
            ax.text(
                b.get_x() + b.get_width() / 2,
                b.get_height() + 1.5,
                lbl,
                ha="center",
                va="bottom",
                fontsize=7.5,
                fontweight="bold" if mode != "Baseline" else "normal",
            )
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, 118)
    ax.set_ylabel("Catch / Death Rate (%)")
    ax.set_title("1. Tingkat Kematian Pemain (Catch Rate vs Baseline)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False, ncol=4, loc="upper right", fontsize=8.5)

    # 2. Escape Rate (%) per Profile
    ax = axes[0, 1]
    for idx, mode in enumerate(MODES):
        vals = [summary["by_profile"][p]["modes"][mode]["escape_rate"] * 100.0 for p in profiles]
        bars = ax.bar(x + offsets[idx], vals, w, label=mode, color=MODE_COLORS[mode])
        for b in bars:
            ax.text(
                b.get_x() + b.get_width() / 2,
                b.get_height() + 1.5,
                f"{b.get_height():.0f}%",
                ha="center",
                va="bottom",
                fontsize=7.5,
            )
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, 115)
    ax.set_ylabel("Escape Rate (%)")
    ax.set_title("2. Tingkat Keberhasilan Kabur (Escape Rate)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False, ncol=4, loc="upper right", fontsize=8.5)

    # 3. Mean Chases & Ambushes across Profiles
    ax = axes[1, 0]
    max_c = 0.0
    for idx, mode in enumerate(MODES):
        chases = [summary["by_profile"][p]["modes"][mode]["mean_chases"] for p in profiles]
        max_c = max(max_c, max(chases))
        bars = ax.bar(x + offsets[idx], chases, w, label=f"{mode} Chases", color=MODE_COLORS[mode], alpha=0.88)
        for b in bars:
            ax.text(b.get_x() + b.get_width() / 2, b.get_height() + 0.08, f"{b.get_height():.1f}", ha="center", fontsize=7.5)
        if mode != "Baseline":
            amb = [summary["by_profile"][p]["modes"][mode]["mean_ambushes"] for p in profiles]
            ax.plot(x + offsets[idx], amb, "o--", color=MODE_COLORS[mode], linewidth=1.6, markersize=5, label=f"{mode} Ambush")
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, max(3.5, max_c * 1.42))
    ax.set_ylabel("Rata-rata Kejadian / Playtest")
    ax.set_title("3. Frekuensi Chase & Fuzzy Ambush (Titik = Ambush/Run)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False, ncol=2, loc="upper right", fontsize=7.5)

    # 4. Overall Comparison of the 4 Modes: Catch Rate, Mean Threat, Min Exit Dist, Eval Time
    ax = axes[1, 1]
    ov_m = summary["overall"]["modes"]
    mx = np.arange(len(MODES))
    bw = 0.34
    min_dists = [ov_m[m]["mean_min_exit_dist"] for m in MODES]
    threats = [ov_m[m]["mean_threat"] for m in MODES]
    eval_us = [ov_m[m]["mean_eval_us"] for m in MODES]

    b1 = ax.bar(mx - bw / 2, min_dists, bw, label="Mean Min Dist to Exit (m)", color="#319795")
    ax.set_ylim(0, max(min_dists) * 1.35)
    ax.set_ylabel("Jarak Min ke Exit (m)", color="#234e52")
    ax.set_xticks(mx)
    ax.set_xticklabels(
        [f"{m}\n({eval_us[i]:.1f} us/eval)" if m != "Baseline" else "Baseline\n(no fuzzy)" for i, m in enumerate(MODES)],
        fontsize=9,
    )
    for b in b1:
        ax.text(b.get_x() + b.get_width() / 2, b.get_height() + 5, f"{b.get_height():.0f}m", ha="center", fontsize=8.5, fontweight="bold")

    ax2 = ax.twinx()
    b2 = ax2.bar(mx + bw / 2, threats, bw, label="Mean Threat (0-100)", color="#d69e2e")
    ax2.set_ylim(0, 100)
    ax2.set_ylabel("Mean Threat (0-100)", color="#744210")
    for b in b2:
        if b.get_height() > 0:
            ax2.text(b.get_x() + b.get_width() / 2, b.get_height() + 2, f"{b.get_height():.1f}", ha="center", fontsize=8.5, fontweight="bold", color="#744210")

    ax.set_title("4. Perbandingan Keseluruhan: Progres Terhambat, Threat & Kecepatan", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    h1, l1 = ax.get_legend_handles_labels()
    h2, l2 = ax2.get_legend_handles_labels()
    ax.legend(h1 + h2, l1 + l2, frameon=False, loc="upper left", fontsize=8)

    for a in axes.flat:
        a.spines["top"].set_visible(False)
        if a is not ax:
            a.spines["right"].set_visible(False)
    ax2.spines["top"].set_visible(False)

    ov = summary["overall"]
    n_tot = ov["n_pairs"]
    om = ov["modes"]
    fig.suptitle(
        f"Playtest 2D Array: Baseline vs 3 Algoritma Fuzzy (Mamdani, Sugeno, Tsukamoto) — {n_tot} Pasang Skenario",
        fontsize=13.5,
        fontweight="bold",
        y=0.98,
    )
    fig.text(
        0.5,
        0.01,
        f"Overall Catch Rate: Baseline {om['Baseline']['catch_rate']*100:.1f}% | "
        f"Mamdani {om['Mamdani']['catch_rate']*100:.1f}% | "
        f"Sugeno {om['Sugeno']['catch_rate']*100:.1f}% | "
        f"Tsukamoto {om['Tsukamoto']['catch_rate']*100:.1f}%   (* p<0.05, ** p<0.01, *** p<0.001 vs Baseline)",
        ha="center",
        fontsize=9.5,
        color="#333333",
    )
    plt.tight_layout(rect=(0, 0.03, 1, 0.95))
    fig.savefig(out_path, dpi=180)
    plt.close(fig)


def make_replay_chart(maze: MazeMap, rows: list[dict], out_path: pathlib.Path) -> tuple[str, int] | None:
    """Visualize a single paired seed across all 4 modes (Baseline, Mamdani, Sugeno, Tsukamoto)."""
    by_pair: dict[tuple[str, int], dict[str, dict]] = {}
    for r in rows:
        by_pair.setdefault((r["profile"], r["seed"]), {})[r["mode"]] = r

    best_choice = None
    best_score = -1
    for (prof, seed), pair in sorted(by_pair.items()):
        if len(pair) != len(MODES):
            continue
        b = pair["Baseline"]
        if b["outcome"] != "escaped":
            continue
        caught_fuzzy = sum(1 for m in FUZZY_METHODS if pair[m]["outcome"] == "caught")
        amb_fuzzy = sum(1 for m in FUZZY_METHODS if pair[m]["ambushes"] > 0)
        pref_bonus = 2 if prof == "experienced_backward" else (1 if prof == "normal_runner" else 0)
        score = caught_fuzzy * 10 + amb_fuzzy * 3 + pref_bonus
        if score > best_score:
            best_score = score
            best_choice = (prof, seed)

    if best_choice is None:
        best_choice = (rows[0]["profile"], rows[0]["seed"])

    prof, seed = best_choice
    envs = {m: run_episode(maze, prof, m, seed, record_history=True)[1] for m in MODES}

    cmap = ListedColormap(["#f4f1ea", "#222222", "#38a169"])
    fig, axes = plt.subplots(2, 2, figsize=(13.5, 14.5))
    fig.patch.set_facecolor("white")

    for ax, mode in zip(axes.flat, MODES):
        env = envs[mode]
        ax.imshow(maze.grid, cmap=cmap, origin="lower", interpolation="nearest")
        pr = [p[0] for p in env.player_path]
        pc = [p[1] for p in env.player_path]
        ax.plot(pc, pr, color="#2b6cb0", linewidth=2.0, label="Player path")
        ax.scatter([pc[0]], [pr[0]], color="#3182ce", marker="^", s=70, zorder=5, label="Start")
        ax.scatter([pc[-1]], [pr[-1]], color="#1a365d", marker="x" if env.outcome == "caught" else "o", s=70, zorder=6, label="Player end")

        m_colors = ["#e53e3e", "#dd6b20"]
        for i, mp in enumerate(env.monster_paths):
            ax.plot([p[1] for p in mp], [p[0] for p in mp], color=m_colors[i % 2], linewidth=1.2, alpha=0.8, label=f"Monster {i+1}")

        if env.ambush_events:
            ax.scatter(
                [a[3] for a in env.ambush_events],
                [a[2] for a in env.ambush_events],
                color="#9b2c2c",
                edgecolor="yellow",
                marker="*",
                s=180,
                zorder=7,
                label="Fuzzy Ambush",
            )
        extra = f", {len(env.ambush_events)} ambush" if mode != "Baseline" else ""
        ax.set_title(f"{mode}: {env.outcome.upper()} ({env.t:.1f}s{extra})", fontsize=12, fontweight="bold")
        ax.set_xticks([])
        ax.set_yticks([])
        ax.legend(loc="lower right", fontsize=8, framealpha=0.9)

    fig.suptitle(
        f"Replay 2D Array 4 Mode ({PROFILE_LABELS.get(prof, prof)}, Seed #{seed})",
        fontsize=14,
        fontweight="bold",
        y=0.99,
    )
    plt.tight_layout(rect=(0, 0, 1, 0.97))
    fig.savefig(out_path, dpi=170)
    plt.close(fig)
    return best_choice


def write_report(
    maze: MazeMap,
    summary: dict,
    profiles: list[str],
    elapsed_s: float,
    replay_choice: tuple[str, int] | None,
    out_path: pathlib.Path,
) -> None:
    ov = summary["overall"]
    om = ov["modes"]
    vb = ov["vs_baseline"]
    lines = [
        "# Laporan Playtest Simulasi 2D Array: Baseline vs 3 Algoritma Fuzzy (Mamdani, Sugeno, Tsukamoto)",
        "",
        "## 1. Ringkasan Eksekutif",
        f"- **Total run simulasi**: `{ov['n_pairs'] * len(MODES)}` run (`{ov['n_pairs']}` pasang skenario identik across `{len(profiles)}` profil pemain x `{len(MODES)}` mode).",
        f"- **Model Fuzzy (`e3d9d51`)**: 4 input (`Rasio Belakang`, `Waktu Sejak Ancaman`, `Kecepatan Progres`, `Aktivitas Gerak`), 81 aturan, `MixEffects` (`cueLeadTime = 2.0s`, `NearPlayerNodeChance`, `startTimerOnFirstEncounter = true`).",
        f"- **Representasi game**: 2D array integer `{maze.rows} x {maze.cols}` (1 sel = 1.0 m, `shortest_path_start_to_exit = {maze.dist_to_exit_at(*maze.player_start)} m`).",
        "- **Aturan penglihatan**: pemain melihat `3.5 m` dalam gelap atau hingga ujung sorot senter (`15.0 m`, kerucut `55°`), sedangkan monster memiliki penglihatan gelap `20.0 m` (`120°`).",
        f"- **Waktu eksekusi**: `{elapsed_s:.2f}` detik.",
        "",
        "## 2. Perbandingan Keseluruhan (4 Mode)",
        "",
        "| Mode | Catch Rate | Selisih vs Baseline | Escape Rate | Mean Chases | Ambush/Run | Cue/Run | Mean Threat | Min Dist to Exit | Eval Time (us) | McNemar p vs Base |",
        "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for mode in MODES:
        s = om[mode]
        diff_str = "-" if mode == "Baseline" else f"{vb[mode]['catch_rate_diff_pp']:+.2f} pp"
        p_str = "-" if mode == "Baseline" else f"{vb[mode]['mcnemar_p']:.3e}"
        lines.append(
            f"| **{mode}** | {s['catch_rate']*100:.2f}% | {diff_str} | {s['escape_rate']*100:.2f}% | "
            f"{s['mean_chases']:.2f} | {s['mean_ambushes']:.2f} | {s['mean_cues']:.2f} | "
            f"{s['mean_threat']:.2f} | {s['mean_min_exit_dist']:.1f}m | {s['mean_eval_us']:.2f} | {p_str} |"
        )

    lines.extend([
        "",
        "## 3. Catch Rate & Ambush Per Profil Pemain",
        "",
        "| Profil Pemain | Base Catch | Mamdani Catch (Ambush) | Sugeno Catch (Ambush) | Tsukamoto Catch (Ambush) | Base Escape -> Terbaik Fuzzy Escape |",
        "|---|---:|---:|---:|---:|---:|",
    ])
    for p in profiles:
        pm = summary["by_profile"][p]["modes"]
        best_esc = min(pm[m]["escape_rate"] for m in FUZZY_METHODS)
        lines.append(
            f"| {PROFILE_LABELS.get(p, p)} | {pm['Baseline']['catch_rate']*100:.1f}% | "
            f"{pm['Mamdani']['catch_rate']*100:.1f}% ({pm['Mamdani']['mean_ambushes']:.2f}) | "
            f"{pm['Sugeno']['catch_rate']*100:.1f}% ({pm['Sugeno']['mean_ambushes']:.2f}) | "
            f"{pm['Tsukamoto']['catch_rate']*100:.1f}% ({pm['Tsukamoto']['mean_ambushes']:.2f}) | "
            f"{pm['Baseline']['escape_rate']*100:.1f}% -> {best_esc*100:.1f}% |"
        )

    lines.extend([
        "",
        "## 4. Perbandingan Antar-3 Metode Fuzzy (Pairwise)",
        "",
        "| Pasangan Metode | Selisih Catch Rate | McNemar p-value | Threat Wilcoxon p | Chases Wilcoxon p |",
        "|---|---:|---:|---:|---:|",
    ])
    for k, comp in ov["pairwise_fuzzy"].items():
        lines.append(
            f"| `{k.replace('_', ' ')}` | {comp['catch_rate_diff_pp']:+.2f} pp | {comp['mcnemar_p']:.3e} | "
            f"{comp['threat_wilcoxon_p']:.3e} | {comp['chases_wilcoxon_p']:.3e} |"
        )

    lines.extend([
        "",
        "## 5. Artefak Output",
        "- `results.csv`: Data mentah seluruh run simulasi.",
        "- `summary.json`: Ringkasan statistik lengkap dan uji hipotesis.",
        "- `comparison_charts.png`: Grafik perbandingan 4 mode (Catch Rate, Escape Rate, Chase/Ambush, Mean Threat & Speed).",
        f"- `maze_2d_replay.png`: Visualisasi lintasan 2D array 4 mode" + (f" (Profil `{replay_choice[0]}`, Seed `#{replay_choice[1]}`)." if replay_choice else "."),
    ])
    out_path.write_text("\n".join(lines), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description="Paired 2D array playtest: Baseline vs Mamdani vs Sugeno vs Tsukamoto")
    parser.add_argument("--scenarios", type=int, default=100, help="Paired scenarios per bot profile")
    parser.add_argument("--seed", type=int, default=42, help="Base RNG seed")
    parser.add_argument("--profiles", type=str, default="all", help="Comma-separated profiles or 'all'")
    parser.add_argument("--output", type=str, default="playtest_2d/output", help="Output directory")
    args = parser.parse_args()

    profiles = list(BOT_PROFILES.keys()) if args.profiles == "all" else [p.strip() for p in args.profiles.split(",")]
    out_dir = pathlib.Path(args.output)
    out_dir.mkdir(parents=True, exist_ok=True)

    t0 = time.perf_counter()
    maze = MazeMap()
    rows = []
    for prof in profiles:
        for i in range(args.scenarios):
            seed = args.seed + i
            for mode in MODES:
                row, _ = run_episode(maze, prof, mode, seed)
                rows.append(row)
    elapsed = time.perf_counter() - t0

    csv_path = out_dir / "results.csv"
    with csv_path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        writer.writeheader()
        writer.writerows(rows)

    summary = summarize_all(rows, profiles)
    (out_dir / "summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")

    make_comparison_charts(summary, profiles, out_dir / "comparison_charts.png")
    replay_choice = make_replay_chart(maze, rows, out_dir / "maze_2d_replay.png")
    write_report(maze, summary, profiles, elapsed, replay_choice, out_dir / "report.md")

    om = summary["overall"]["modes"]
    vb = summary["overall"]["vs_baseline"]
    print(f"Completed {len(rows)} runs in {elapsed:.2f}s -> {out_dir}")
    for m in MODES:
        s = om[m]
        extra = "" if m == "Baseline" else f"  ({vb[m]['catch_rate_diff_pp']:+.1f} pp, p={vb[m]['mcnemar_p']:.3e})"
        print(
            f"  {m:10s}: Catch={s['catch_rate']*100:5.1f}%  Escape={s['escape_rate']*100:5.1f}%  "
            f"Ambush={s['mean_ambushes']:4.2f}  Threat={s['mean_threat']:5.1f}  Eval={s['mean_eval_us']:5.1f}us{extra}"
        )


if __name__ == "__main__":
    main()
