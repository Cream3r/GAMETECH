"""Membership function plots for FuzzyDirector.
Usage: python Docs/fuzzy_membership_figure.py Docs/fuzzy_membership.png
Keep the numbers in sync with FuzzyDirector.BuildFuzzySystem() and the Inspector values below."""
import sys
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

out = sys.argv[1] if len(sys.argv) > 1 else "fuzzy_membership.png"

# Inspector values used for the annotations.
PROGRESS_FULL_LEAD = 15.0   # m
CUE_THRESHOLD = 40.0
AMBUSH_THRESHOLD = 60.0


def trap(x, a, b, c, d):
    y = np.zeros_like(x, dtype=float)
    y[(x >= b) & (x <= c)] = 1.0
    if b > a:
        m = (x >= a) & (x < b)
        y[m] = (x[m] - a) / (b - a)
    else:
        y[(x >= a) & (x < b)] = 1.0
    if d > c:
        m = (x > c) & (x <= d)
        y[m] = (d - x[m]) / (d - c)
    return y


BLUE, ORANGE, RED, DARK = "#2b6cb0", "#dd8a1f", "#c53030", "#6b1d1d"

variables = [
    dict(title="Input 1: Rasio Belakang", xlabel="rasio (0–1)", rng=(0, 1), sets=[
        ("Rendah", (0, 0, 0.15, 0.35), BLUE),
        ("Sedang", (0.2, 0.45, 0.45, 0.7), ORANGE),
        ("Tinggi", (0.55, 0.75, 1, 1), RED)]),
    dict(title="Input 2: Waktu Sejak Ancaman", xlabel="detik", rng=(0, 120), sets=[
        ("Baru", (0, 0, 10, 25), BLUE),
        ("Sedang", (15, 35, 35, 55), ORANGE),
        ("Lama", (45, 70, 120, 120), RED)]),
    dict(title="Input 3: Progres", xlabel="progres (0–1)", rng=(0, 1), sets=[
        ("Rendah", (0, 0, 0.1, 0.3), BLUE),
        ("Sedang", (0.15, 0.4, 0.4, 0.65), ORANGE),
        ("Tinggi", (0.5, 0.75, 1, 1), RED)]),
    dict(title="Output: Tingkat Ancaman", xlabel="ancaman (0–100)", rng=(0, 100), sets=[
        ("Rendah", (0, 0, 15, 35), BLUE),
        ("Sedang", (20, 45, 45, 65), ORANGE),
        ("Tinggi", (50, 70, 70, 85), RED),
        ("Sangat Tinggi", (75, 90, 100, 100), DARK)]),
]

plt.rcParams["font.family"] = "DejaVu Sans"
fig, axes = plt.subplots(2, 2, figsize=(14, 8.6))
fig.patch.set_facecolor("white")

for ax, v in zip(axes.flat, variables):
    lo, hi = v["rng"]
    x = np.linspace(lo, hi, 2001)
    for name, p, col in v["sets"]:
        y = trap(x, *p)
        ax.plot(x, y, color=col, linewidth=2.4, label=name)
        ax.fill_between(x, y, color=col, alpha=0.10)
        # label at the top of each set
        peak = (p[1] + p[2]) / 2
        span = hi - lo
        ha = "left" if peak - lo < 0.06 * span else ("right" if hi - peak < 0.06 * span else "center")
        px = lo + 0.01 * span if ha == "left" else (hi - 0.01 * span if ha == "right" else peak)
        ax.text(px, 1.06, name, color=col, ha=ha, va="bottom", fontsize=10.5, fontweight="bold")
    ax.set_xlim(lo, hi)
    ax.set_ylim(0, 1.2)
    ax.set_yticks([0, 0.5, 1])
    ax.set_ylabel("derajat keanggotaan μ", fontsize=10)
    ax.set_xlabel(v["xlabel"], fontsize=10)
    ax.set_title(v["title"], fontsize=13, fontweight="bold", loc="left", pad=10)
    ax.grid(axis="y", color="#e5e5e5", linewidth=0.8)
    ax.set_axisbelow(True)
    for s in ("top", "right"):
        ax.spines[s].set_visible(False)

# Progres: second axis in meters of lead over the monsters.
ax_p = axes[1, 0]
sec = ax_p.secondary_xaxis("top", functions=(lambda p: p * PROGRESS_FULL_LEAD, lambda m: m / PROGRESS_FULL_LEAD))
sec.set_xlabel(f"unggul atas kedua monster (m), Progress Full Lead = {PROGRESS_FULL_LEAD:g} m", fontsize=9, color="#555555")
sec.tick_params(labelsize=9, colors="#555555")
ax_p.set_title("Input 3: Progres", fontsize=13, fontweight="bold", loc="left", pad=34)

# Output: action thresholds from the Inspector.
ax_o = axes[1, 1]
for xv, label, col in [(CUE_THRESHOLD, f"Cue ≥ {CUE_THRESHOLD:g}", "#8a7a00"), (AMBUSH_THRESHOLD, f"Ambush ≥ {AMBUSH_THRESHOLD:g}", "#b00020")]:
    ax_o.axvline(xv, ymax=1.0 / 1.2, color=col, linestyle="--", linewidth=1.4)
    ax_o.text(xv, 0.06, label, color=col, fontsize=9.5, fontweight="bold", ha="center", va="bottom",
              bbox=dict(boxstyle="round,pad=0.25", facecolor="white", edgecolor=col, linewidth=1))

fig.suptitle("Fungsi Keanggotaan Fuzzy Director (Mamdani)", fontsize=16, fontweight="bold", y=0.995)
fig.text(0.5, 0.01, "Bentuk: trapesium (a, b, c, d); segitiga = trapesium dengan b = c. "
         "Inferensi: AND = min, implikasi = min, agregasi = max, defuzzifikasi = centroid.",
         ha="center", fontsize=10, color="#444444")
plt.tight_layout(rect=(0, 0.03, 1, 0.97), h_pad=2.2, w_pad=3)
fig.savefig(out, dpi=200)
print("saved", out)
