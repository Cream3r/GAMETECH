import sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import Rectangle, Patch

out = sys.argv[1]

lmh = ["Rendah", "Sedang", "Tinggi"]
waktu = ["Baru", "Sedang", "Lama"]
# table[kecepatan][rasio][waktu] - same as FuzzyDirector.BuildFuzzySystem()
table = [
    [["Rendah", "Rendah", "Sedang"], ["Rendah", "Sedang", "Sedang"], ["Sedang", "Tinggi", "Sangat Tinggi"]],
    [["Rendah", "Sedang", "Sedang"], ["Rendah", "Sedang", "Sedang"], ["Sedang", "Tinggi", "Sangat Tinggi"]],
    [["Rendah", "Tinggi", "Sangat Tinggi"], ["Sedang", "Tinggi", "Sangat Tinggi"], ["Sedang", "Sangat Tinggi", "Sangat Tinggi"]],
]
colors = {"Rendah": "#fde9b8", "Sedang": "#f9b25e", "Tinggi": "#e4572e", "Sangat Tinggi": "#8c1c13"}
text_color = {"Rendah": "#3a2a00", "Sedang": "#3a1a00", "Tinggi": "white", "Sangat Tinggi": "white"}
subtitles = ["Kecepatan Progres LAMBAT\n(tersesat / masih belajar rute)",
             "Kecepatan Progres SEDANG",
             "Kecepatan Progres CEPAT\n(sudah hafal jalan ke Finish)"]

plt.rcParams["font.family"] = "DejaVu Sans"
fig, axes = plt.subplots(1, 3, figsize=(16, 6.4))
fig.patch.set_facecolor("white")

for p, ax in enumerate(axes):
    ax.set_xlim(0, 3)
    ax.set_ylim(0, 3)
    ax.invert_yaxis()
    ax.set_aspect("equal")
    for r in range(3):
        for t in range(3):
            o = table[p][r][t]
            n = p * 9 + r * 3 + t + 1
            ax.add_patch(Rectangle((t, r), 1, 1, facecolor=colors[o], edgecolor="white", linewidth=3))
            ax.text(t + 0.5, r + 0.27, f"R{n}", ha="center", va="center", fontsize=10, color=text_color[o], alpha=0.85)
            ax.text(t + 0.5, r + 0.64, o.replace(" ", chr(10)), ha="center", va="center", linespacing=1.0, fontsize=12.5, fontweight="bold", color=text_color[o])
    ax.set_xticks([0.5, 1.5, 2.5])
    ax.set_xticklabels(waktu, fontsize=11)
    ax.set_yticks([0.5, 1.5, 2.5])
    ax.set_yticklabels(lmh, fontsize=11)
    ax.xaxis.set_ticks_position("top")
    ax.xaxis.set_label_position("top")
    ax.set_xlabel("Waktu Sejak Ancaman", fontsize=11, labelpad=8)
    if p == 0:
        ax.set_ylabel("Rasio Belakang", fontsize=11)
    ax.tick_params(length=0)
    for s in ax.spines.values():
        s.set_visible(False)
    ax.set_title(subtitles[p], fontsize=12.5, fontweight="bold", pad=44)

fig.suptitle("Basis Aturan Fuzzy Mamdani: Tingkat Ancaman (27 aturan)", fontsize=16, fontweight="bold", y=0.99)
fig.legend(handles=[Patch(facecolor=colors[k], label=k) for k in colors], title="Output: Tingkat Ancaman",
           loc="lower center", ncol=4, frameon=False, fontsize=11, title_fontsize=11, bbox_to_anchor=(0.5, 0.0))
fig.text(0.5, 0.135, "Bentuk aturan: JIKA Rasio Belakang = baris DAN Waktu Sejak Ancaman = kolom DAN Kecepatan Progres = panel MAKA Tingkat Ancaman = isi sel",
         ha="center", fontsize=10.5, color="#444444")
plt.subplots_adjust(left=0.06, right=0.98, top=0.78, bottom=0.2, wspace=0.18)
fig.savefig(out, dpi=200)
print("saved", out)
