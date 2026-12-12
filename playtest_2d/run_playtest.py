"""Batch paired playtest runner comparing Baseline MonsterAI vs FuzzyDirector in 2D array."""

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
from game_env import GameEnv, MazeMap


PROFILE_LABELS = {
    "experienced_backward": "Experienced (Jalan Mundur + Senter)",
    "normal_runner": "Normal Runner (Lari ke Exit)",
    "cautious_stealth": "Cautious Stealth (Jalan Pelan)",
    "explorer": "Explorer / Pemula (Eksplorasi)",
}


def run_episode(maze: MazeMap, profile: str, use_fuzzy: bool, seed: int, record_history: bool = False):
    env = GameEnv(maze, use_fuzzy=use_fuzzy, seed=seed, record_history=record_history)
    bot = BOT_PROFILES[profile](env)
    while not env.step(*bot.decide(env.dt)):
        pass
    row = env.summary()
    row["profile"] = profile
    row["seed"] = seed
    return row, env


def mcnemar_exact_p(b_esc_f_caught: int, b_caught_f_esc: int) -> float:
    n = b_esc_f_caught + b_caught_f_esc
    if n == 0:
        return 1.0
    return float(stats.binomtest(min(b_esc_f_caught, b_caught_f_esc), n, 0.5).pvalue)


def safe_wilcoxon(a: list[float], b: list[float]) -> float:
    diff = [x - y for x, y in zip(a, b)]
    if all(abs(d) < 1e-12 for d in diff):
        return 1.0
    return float(stats.wilcoxon(a, b).pvalue)


def safe_mannwhitney(a: list[float], b: list[float]) -> float:
    if not a or not b:
        return 1.0
    if len(set(a)) == 1 and len(set(b)) == 1 and a[0] == b[0]:
        return 1.0
    return float(stats.mannwhitneyu(a, b, alternative="two-sided").pvalue)


def summarize_pairs(rows: list[dict], profiles: list[str]) -> dict:
    by_profile = {}
    for prof in profiles:
        base = [r for r in rows if r["profile"] == prof and r["mode"] == "Baseline"]
        fuzz = [r for r in rows if r["profile"] == prof and r["mode"] == "Fuzzy"]
        by_profile[prof] = _compute_stats(base, fuzz)

    all_base = [r for r in rows if r["mode"] == "Baseline"]
    all_fuzz = [r for r in rows if r["mode"] == "Fuzzy"]
    return {"overall": _compute_stats(all_base, all_fuzz), "by_profile": by_profile}


def _compute_stats(base: list[dict], fuzz: list[dict]) -> dict:
    n = len(base)
    b_caught = [1 if r["outcome"] == "caught" else 0 for r in base]
    f_caught = [1 if r["outcome"] == "caught" else 0 for r in fuzz]
    b_esc = [1 if r["outcome"] == "escaped" else 0 for r in base]
    f_esc = [1 if r["outcome"] == "escaped" else 0 for r in fuzz]
    b_to = [1 if r["outcome"] == "timeout" else 0 for r in base]
    f_to = [1 if r["outcome"] == "timeout" else 0 for r in fuzz]

    # McNemar discordants on death/caught
    b0_f1 = sum(1 for bc, fc in zip(b_caught, f_caught) if bc == 0 and fc == 1)
    b1_f0 = sum(1 for bc, fc in zip(b_caught, f_caught) if bc == 1 and fc == 0)
    mcnemar_p = mcnemar_exact_p(b0_f1, b1_f0)

    bc_sum, fc_sum = sum(b_caught), sum(f_caught)
    _, fisher_p = stats.fisher_exact([[bc_sum, n - bc_sum], [fc_sum, n - fc_sum]])

    b_esc_times = [r["time_s"] for r in base if r["outcome"] == "escaped"]
    f_esc_times = [r["time_s"] for r in fuzz if r["outcome"] == "escaped"]
    b_death_times = [r["time_s"] for r in base if r["outcome"] == "caught"]
    f_death_times = [r["time_s"] for r in fuzz if r["outcome"] == "caught"]

    b_chases = [r["chases"] for r in base]
    f_chases = [r["chases"] for r in fuzz]
    b_freezes = [r["freezes"] for r in base]
    f_freezes = [r["freezes"] for r in fuzz]
    b_min_dist = [r["min_exit_dist_m"] for r in base]
    f_min_dist = [r["min_exit_dist_m"] for r in fuzz]

    return {
        "n_pairs": n,
        "baseline": {
            "catch_rate": bc_sum / n,
            "escape_rate": sum(b_esc) / n,
            "timeout_rate": sum(b_to) / n,
            "caught_count": bc_sum,
            "escaped_count": sum(b_esc),
            "timeout_count": sum(b_to),
            "mean_time_all": float(np.mean([r["time_s"] for r in base])),
            "mean_escape_time": float(np.mean(b_esc_times)) if b_esc_times else None,
            "mean_survival_when_caught": float(np.mean(b_death_times)) if b_death_times else None,
            "mean_chases": float(np.mean(b_chases)),
            "mean_freezes": float(np.mean(b_freezes)),
            "mean_ambushes": 0.0,
            "mean_cues": 0.0,
            "mean_min_exit_dist": float(np.mean(b_min_dist)),
        },
        "fuzzy": {
            "catch_rate": fc_sum / n,
            "escape_rate": sum(f_esc) / n,
            "timeout_rate": sum(f_to) / n,
            "caught_count": fc_sum,
            "escaped_count": sum(f_esc),
            "timeout_count": sum(f_to),
            "mean_time_all": float(np.mean([r["time_s"] for r in fuzz])),
            "mean_escape_time": float(np.mean(f_esc_times)) if f_esc_times else None,
            "mean_survival_when_caught": float(np.mean(f_death_times)) if f_death_times else None,
            "mean_chases": float(np.mean(f_chases)),
            "mean_freezes": float(np.mean(f_freezes)),
            "mean_ambushes": float(np.mean([r["ambushes"] for r in fuzz])),
            "mean_cues": float(np.mean([r["cues"] for r in fuzz])),
            "mean_max_threat": float(np.mean([r["max_threat"] for r in fuzz])),
            "mean_min_exit_dist": float(np.mean(f_min_dist)),
        },
        "comparison": {
            "catch_rate_diff_pp": (fc_sum - bc_sum) / n * 100.0,
            "mcnemar_b0_f1": b0_f1,
            "mcnemar_b1_f0": b1_f0,
            "mcnemar_p": mcnemar_p,
            "fisher_p": float(fisher_p),
            "chases_wilcoxon_p": safe_wilcoxon(b_chases, f_chases),
            "min_exit_dist_wilcoxon_p": safe_wilcoxon(b_min_dist, f_min_dist),
            "escape_time_mw_p": safe_mannwhitney(b_esc_times, f_esc_times),
        },
    }


def make_comparison_charts(summary: dict, profiles: list[str], out_path: pathlib.Path) -> None:
    plt.rcParams["font.family"] = "DejaVu Sans"
    fig, axes = plt.subplots(2, 2, figsize=(14, 9.5))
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
    w = 0.36

    b_stats = [summary["by_profile"][p]["baseline"] for p in profiles]
    f_stats = [summary["by_profile"][p]["fuzzy"] for p in profiles]
    comps = [summary["by_profile"][p]["comparison"] for p in profiles]

    # 1. Catch / Death Rate (%)
    ax = axes[0, 0]
    b_cr = [s["catch_rate"] * 100 for s in b_stats]
    f_cr = [s["catch_rate"] * 100 for s in f_stats]
    bars1 = ax.bar(x - w / 2, b_cr, w, label="Baseline (MonsterAI)", color="#4a7c59")
    bars2 = ax.bar(x + w / 2, f_cr, w, label="Fuzzy (Mamdani Director)", color="#c53030")
    for idx, (b1, b2, comp) in enumerate(zip(bars1, bars2, comps)):
        ax.text(b1.get_x() + b1.get_width() / 2, b1.get_height() + 1.5, f"{b1.get_height():.1f}%", ha="center", fontsize=9)
        sig = "***" if comp["mcnemar_p"] < 0.001 else ("**" if comp["mcnemar_p"] < 0.01 else ("*" if comp["mcnemar_p"] < 0.05 else "ns"))
        ax.text(b2.get_x() + b2.get_width() / 2, b2.get_height() + 1.5, f"{b2.get_height():.1f}%\n({sig})", ha="center", fontsize=9, fontweight="bold", color="#8c1c13")
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, 118)
    ax.set_ylabel("Catch / Death Rate (%)")
    ax.set_title("1. Tingkat Kematian Pemain (Catch Rate)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False)

    # 2. Escape Rate (%)
    ax = axes[0, 1]
    b_er = [s["escape_rate"] * 100 for s in b_stats]
    f_er = [s["escape_rate"] * 100 for s in f_stats]
    bars1 = ax.bar(x - w / 2, b_er, w, label="Baseline (MonsterAI)", color="#2b6cb0")
    bars2 = ax.bar(x + w / 2, f_er, w, label="Fuzzy (Mamdani Director)", color="#dd6b20")
    for b1, b2 in zip(bars1, bars2):
        ax.text(b1.get_x() + b1.get_width() / 2, b1.get_height() + 1.5, f"{b1.get_height():.1f}%", ha="center", fontsize=9)
        ax.text(b2.get_x() + b2.get_width() / 2, b2.get_height() + 1.5, f"{b2.get_height():.1f}%", ha="center", fontsize=9, fontweight="bold")
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, 115)
    ax.set_ylabel("Escape Rate (%)")
    ax.set_title("2. Tingkat Keberhasilan Kabur (Escape Rate)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False)

    # 3. Mean Chases & Ambushes
    ax = axes[1, 0]
    b_ch = [s["mean_chases"] for s in b_stats]
    f_ch = [s["mean_chases"] for s in f_stats]
    f_am = [s["mean_ambushes"] for s in f_stats]
    ax.bar(x - w / 2, b_ch, w, label="Baseline Chases", color="#718096")
    ax.bar(x + w / 2, f_ch, w, label="Fuzzy Chases", color="#d69e2e")
    ax.plot(x + w / 2, f_am, "o--", color="#9b2c2c", linewidth=2, markersize=7, label="Fuzzy Ambushes / Run")
    for idx in range(len(profiles)):
        ax.text(x[idx] - w / 2, b_ch[idx] + 0.15, f"{b_ch[idx]:.1f}", ha="center", fontsize=8.5)
        ax.text(x[idx] + w / 2, f_ch[idx] + 0.15, f"{f_ch[idx]:.1f}", ha="center", fontsize=8.5, fontweight="bold")
        ax.text(x[idx] + w / 2 + 0.08, f_am[idx] + 0.18, f"{f_am[idx]:.1f}", fontsize=8.5, color="#9b2c2c", fontweight="bold")
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylim(0, max(f_ch) * 1.38)
    ax.set_ylabel("Rata-rata Kejadian per Playtest")
    ax.set_title("3. Frekuensi Chase & Fuzzy Ambush", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False, loc="upper right")

    # 4. Mean Closest Distance to Exit (m) — smaller means closer to winning
    ax = axes[1, 1]
    b_md = [s["mean_min_exit_dist"] for s in b_stats]
    f_md = [s["mean_min_exit_dist"] for s in f_stats]
    bars1 = ax.bar(x - w / 2, b_md, w, label="Baseline", color="#319795")
    bars2 = ax.bar(x + w / 2, f_md, w, label="Fuzzy", color="#805ad5")
    for b1, b2 in zip(bars1, bars2):
        ax.text(b1.get_x() + b1.get_width() / 2, b1.get_height() + 3, f"{b1.get_height():.0f}m", ha="center", fontsize=8.5)
        ax.text(b2.get_x() + b2.get_width() / 2, b2.get_height() + 3, f"{b2.get_height():.0f}m", ha="center", fontsize=8.5, fontweight="bold")
    ax.set_xticks(x)
    ax.set_xticklabels(short_names, fontsize=9.5)
    ax.set_ylabel("Jarak Minimum ke Exit (m)")
    ax.set_title("4. Rata-rata Jarak Terdekat ke Exit (Lebih Besar = Lebih Terhambat)", fontweight="bold", loc="left")
    ax.grid(axis="y", color="#eeeeee")
    ax.set_axisbelow(True)
    ax.legend(frameon=False)

    for ax in axes.flat:
        ax.spines["top"].set_visible(False)
        ax.spines["right"].set_visible(False)

    ov = summary["overall"]
    n_tot = ov["n_pairs"]
    fig.suptitle(
        f"Playtest Simulasi 2D Array: Baseline MonsterAI vs Fuzzy Mamdani Director ({n_tot} Pasang Skenario)",
        fontsize=14,
        fontweight="bold",
        y=0.98,
    )
    fig.text(
        0.5,
        0.01,
        f"Overall Catch Rate: Baseline {ov['baseline']['catch_rate']*100:.1f}% -> Fuzzy {ov['fuzzy']['catch_rate']*100:.1f}% "
        f"(+{ov['comparison']['catch_rate_diff_pp']:.1f} pp, McNemar p={ov['comparison']['mcnemar_p']:.2e}). "
        "* p<0.05, ** p<0.01, *** p<0.001",
        ha="center",
        fontsize=10,
        color="#333333",
    )
    plt.tight_layout(rect=(0, 0.03, 1, 0.95))
    fig.savefig(out_path, dpi=180)
    plt.close(fig)


def make_replay_chart(maze: MazeMap, rows: list[dict], out_path: pathlib.Path) -> tuple[str, int] | None:
    """Pick a paired seed where Baseline escaped and Fuzzy caught, and visualize both 2D trajectories."""
    by_pair = {}
    for r in rows:
        by_pair.setdefault((r["profile"], r["seed"]), {})[r["mode"]] = r

    chosen = None
    for pref in ("experienced_backward", "normal_runner", "cautious_stealth", "explorer"):
        for (prof, seed), pair in sorted(by_pair.items()):
            if prof != pref:
                continue
            b, f = pair.get("Baseline"), pair.get("Fuzzy")
            if b and f and b["outcome"] == "escaped" and f["outcome"] == "caught" and f["ambushes"] > 0:
                chosen = (prof, seed)
                break
        if chosen:
            break

    if chosen is None:
        # Fallback: any seed with ambushes
        for (prof, seed), pair in sorted(by_pair.items()):
            if pair.get("Fuzzy", {}).get("ambushes", 0) > 0:
                chosen = (prof, seed)
                break
    if chosen is None:
        return None

    prof, seed = chosen
    _, env_b = run_episode(maze, prof, False, seed, record_history=True)
    _, env_f = run_episode(maze, prof, True, seed, record_history=True)

    cmap = ListedColormap(["#f4f1ea", "#222222", "#38a169"])
    fig, axes = plt.subplots(1, 2, figsize=(13, 8.2))
    fig.patch.set_facecolor("white")

    for ax, env, title in [
        (axes[0], env_b, f"Baseline (MonsterAI)\nOutcome: {env_b.outcome.upper()} ({env_b.t:.1f}s)"),
        (axes[1], env_f, f"Fuzzy Mamdani Director\nOutcome: {env_f.outcome.upper()} ({env_f.t:.1f}s, {len(env_f.ambush_events)} ambush)"),
    ]:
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
        ax.set_title(title, fontsize=11.5, fontweight="bold")
        ax.set_xticks([])
        ax.set_yticks([])
        ax.legend(loc="lower right", fontsize=8, framealpha=0.9)

    fig.suptitle(
        f"Contoh Replay 2D Array ({PROFILE_LABELS.get(prof, prof)}, Seed #{seed})",
        fontsize=13.5,
        fontweight="bold",
        y=0.98,
    )
    plt.tight_layout(rect=(0, 0, 1, 0.94))
    fig.savefig(out_path, dpi=180)
    plt.close(fig)
    return chosen


def write_report(
    maze: MazeMap,
    summary: dict,
    profiles: list[str],
    elapsed_s: float,
    replay_choice: tuple[str, int] | None,
    out_path: pathlib.Path,
) -> None:
    ov = summary["overall"]
    lines = [
        "# Laporan Playtest Simulasi 2D Array: Baseline vs Fuzzy Mamdani Director",
        "",
        "## 1. Ringkasan Eksekutif",
        f"- **Total run simulasi**: `{ov['n_pairs'] * 2}` run (`{ov['n_pairs']}` pasang skenario identik across `{len(profiles)}` profil pemain).",
        f"- **Representasi game**: 2D array integer `{maze.rows} x {maze.cols}` (1 sel = 1.0 m) diekstrak langsung dari `SampleScene.unity` (`shortest_path_start_to_exit = {maze.dist_to_exit_at(*maze.player_start)} m`).",
        "- **Aturan penglihatan**: pemain hanya melihat `3.5 m` dalam gelap atau hingga ujung sorot senter (`15.0 m`, kerucut `55°`), sedangkan monster memiliki penglihatan gelap `20.0 m` (`120°`).",
        f"- **Waktu eksekusi**: `{elapsed_s:.2f}` detik.",
        f"- **Catch Rate (Pemain Tertangkap) Keseluruhan**: Baseline `{ov['baseline']['catch_rate']*100:.2f}%` -> Fuzzy `{ov['fuzzy']['catch_rate']*100:.2f}%` (**{ov['comparison']['catch_rate_diff_pp']:+.2f} pp**, McNemar exact `p = {ov['comparison']['mcnemar_p']:.3e}`, Fisher exact `p = {ov['comparison']['fisher_p']:.3e}`).",
        f"- **Escape Rate Keseluruhan**: Baseline `{ov['baseline']['escape_rate']*100:.2f}%` -> Fuzzy `{ov['fuzzy']['escape_rate']*100:.2f}%`.",
        f"- **Rata-rata Chase**: `{ov['baseline']['mean_chases']:.2f}` -> `{ov['fuzzy']['mean_chases']:.2f}` per skenario (`Wilcoxon p = {ov['comparison']['chases_wilcoxon_p']:.3e}`), dengan rata-rata `{ov['fuzzy']['mean_ambushes']:.2f}` ambush dan `{ov['fuzzy']['mean_cues']:.2f}` cue sound pada mode Fuzzy.",
        "",
        "## 2. Perbandingan Per Profil Pemain",
        "",
        "| Profil Pemain | N | Catch Rate Base | Catch Rate Fuzzy | Selisih (pp) | Escape Base | Escape Fuzzy | Ambush/Run | McNemar p-value |",
        "|---|---:|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for p in profiles:
        st = summary["by_profile"][p]
        b, f, c = st["baseline"], st["fuzzy"], st["comparison"]
        lines.append(
            f"| {PROFILE_LABELS.get(p, p)} | {st['n_pairs']} | {b['catch_rate']*100:.1f}% | {f['catch_rate']*100:.1f}% | "
            f"{c['catch_rate_diff_pp']:+.1f} | {b['escape_rate']*100:.1f}% | {f['escape_rate']*100:.1f}% | "
            f"{f['mean_ambushes']:.2f} | {c['mcnemar_p']:.3e} |"
        )

    lines.extend([
        "",
        "## 3. Metrik Tekanan & Progres Pemain",
        "",
        "| Profil Pemain | Chases (Base / Fuzzy) | Freezes (Base / Fuzzy) | Min Dist to Exit (Base / Fuzzy) | Survival Time saat Tertangkap (Base / Fuzzy) |",
        "|---|---:|---:|---:|---:|",
    ])
    for p in profiles:
        st = summary["by_profile"][p]
        b, f = st["baseline"], st["fuzzy"]
        bs = f"{b['mean_survival_when_caught']:.1f}s" if b["mean_survival_when_caught"] is not None else "-"
        fs = f"{f['mean_survival_when_caught']:.1f}s" if f["mean_survival_when_caught"] is not None else "-"
        lines.append(
            f"| {PROFILE_LABELS.get(p, p)} | {b['mean_chases']:.2f} / {f['mean_chases']:.2f} | "
            f"{b['mean_freezes']:.2f} / {f['mean_freezes']:.2f} | "
            f"{b['mean_min_exit_dist']:.1f}m / {f['mean_min_exit_dist']:.1f}m | {bs} / {fs} |"
        )

    # Sample 2D array slice around start
    env_sample = GameEnv(maze, use_fuzzy=True, seed=42)
    arr = env_sample.to_2d_array()
    sr, sc = maze.player_start
    snippet = "\n".join(
        "".join(arr[r][max(0, sc - 14) : min(maze.cols, sc + 15)])
        for r in range(min(maze.rows - 1, sr + 18), max(-1, sr - 3), -1)
    )

    lines.extend([
        "",
        "## 4. Contoh Representasi 2D Array (`env.to_2d_array()`)",
        "Legenda: `#` = tembok, `.` = lantai, `P` = pemain, `M` = monster patrol, `C` = monster chase, `F` = monster frozen, `E` = exit.",
        "```text",
        snippet,
        "```",
        "",
        "## 5. Artefak Output",
        "- `results.csv`: Data mentah seluruh run simulasi.",
        "- `summary.json`: Ringkasan statistik lengkap dan p-value.",
        "- `comparison_charts.png`: Grafik perbandingan Catch Rate, Escape Rate, Chase/Ambush, dan Min Distance to Exit.",
        f"- `maze_2d_replay.png`: Visualisasi lintasan 2D array berpasangan" + (f" (Profil `{replay_choice[0]}`, Seed `#{replay_choice[1]}`)." if replay_choice else "."),
    ])
    out_path.write_text("\n".join(lines), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description="Paired 2D array playtest: Baseline vs FuzzyDirector")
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
            r_base, _ = run_episode(maze, prof, False, seed)
            r_fuzz, _ = run_episode(maze, prof, True, seed)
            rows.append(r_base)
            rows.append(r_fuzz)
    elapsed = time.perf_counter() - t0

    csv_path = out_dir / "results.csv"
    fieldnames = list(rows[0].keys())
    with csv_path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)

    summary = summarize_pairs(rows, profiles)
    (out_dir / "summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")

    make_comparison_charts(summary, profiles, out_dir / "comparison_charts.png")
    replay_choice = make_replay_chart(maze, rows, out_dir / "maze_2d_replay.png")
    write_report(maze, summary, profiles, elapsed, replay_choice, out_dir / "report.md")

    ov = summary["overall"]
    print(f"Completed {len(rows)} runs in {elapsed:.2f}s -> {out_dir}")
    print(
        f"Overall Catch Rate: Baseline {ov['baseline']['catch_rate']*100:.1f}% vs Fuzzy {ov['fuzzy']['catch_rate']*100:.1f}% "
        f"(+{ov['comparison']['catch_rate_diff_pp']:.1f} pp, McNemar p={ov['comparison']['mcnemar_p']:.3e})"
    )
    for p in profiles:
        st = summary["by_profile"][p]
        print(
            f"  {p:22s}: Base={st['baseline']['catch_rate']*100:5.1f}%  Fuzzy={st['fuzzy']['catch_rate']*100:5.1f}%  "
            f"Ambushes={st['fuzzy']['mean_ambushes']:4.2f}  McNemar p={st['comparison']['mcnemar_p']:.3e}"
        )


if __name__ == "__main__":
    main()
