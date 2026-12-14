"""Generate synchronized 2x2 animated GIFs (Baseline, Mamdani, Sugeno, Tsukamoto) for each agent profile."""

import argparse
import csv
import math
import pathlib
import sys
import time
import numpy as np
from PIL import Image, ImageDraw, ImageFont

PLAYTEST_DIR = pathlib.Path(__file__).resolve().parent
if str(PLAYTEST_DIR) not in sys.path:
    sys.path.insert(0, str(PLAYTEST_DIR))

from bots import BOT_PROFILES
from fuzzy import FUZZY_METHODS
from game_env import GameEnv, MazeMap

MODES = ("Baseline", *FUZZY_METHODS)
PROFILE_LABELS = {
    "experienced_backward": "Experienced (Jalan Mundur + Senter)",
    "normal_runner": "Normal Runner (Lari ke Exit)",
    "cautious_stealth": "Cautious Stealth (Jalan Pelan)",
    "explorer": "Explorer / Pemula (Eksplorasi)",
}

# Colors (RGB)
COL_FLOOR = np.array([244, 241, 234], dtype=np.uint8)
COL_WALL = np.array([34, 34, 34], dtype=np.uint8)
COL_EXIT = np.array([56, 161, 105], dtype=np.uint8)
COL_DARK_TINT = np.array([214, 230, 248], dtype=np.uint8)
COL_LIGHT_TINT = np.array([253, 224, 71], dtype=np.uint8)

HUD_BG = (24, 26, 32)
CANVAS_BG = (15, 17, 21)
MODE_ACCENTS = {
    "Baseline": (104, 180, 128),
    "Mamdani": (239, 68, 68),
    "Sugeno": (249, 115, 22),
    "Tsukamoto": (167, 139, 250),
}
OUTCOME_COLORS = {
    "escaped": (74, 222, 128),
    "caught": (248, 113, 113),
    "timeout": (250, 204, 21),
}


def load_font(size: int) -> ImageFont.ImageFont:
    try:
        return ImageFont.load_default(size=size)
    except TypeError:
        return ImageFont.load_default()


def pick_seed(results_csv: pathlib.Path, profile: str) -> int:
    """Pick the most illustrative paired seed from results.csv for this profile."""
    if not results_csv.exists():
        return 43
    by_seed: dict[int, dict[str, dict]] = {}
    with results_csv.open("r", encoding="utf-8") as f:
        for row in csv.DictReader(f):
            if row["profile"] != profile:
                continue
            by_seed.setdefault(int(row["seed"]), {})[row["mode"]] = row

    best_seed = 43
    best_score = -1.0
    for seed, pair in sorted(by_seed.items()):
        if len(pair) != len(MODES):
            continue
        base_out = pair["Baseline"]["outcome"]
        base_esc = 1 if base_out == "escaped" else 0
        fuzzy_caught = sum(1 for m in FUZZY_METHODS if pair[m]["outcome"] == "caught")
        fuzzy_amb = sum(int(pair[m]["ambushes"]) for m in FUZZY_METHODS)
        fuzzy_chases = sum(int(pair[m]["chases"]) for m in FUZZY_METHODS)
        # Prefer seeds where Baseline escaped and fuzzy modes ambushed & caught
        score = base_esc * 100.0 + fuzzy_caught * 20.0 + min(fuzzy_amb, 6) * 5.0 + fuzzy_chases * 0.5
        if score > best_score:
            best_score = score
            best_seed = seed
    return best_seed


def record_snapshots(maze: MazeMap, profile: str, mode: str, seed: int) -> list[dict]:
    """Run one episode and capture lightweight per-tick snapshots."""
    env = GameEnv(maze, mode=mode, seed=seed, record_history=False)
    bot = BOT_PROFILES[profile](env)
    snaps = []

    def snap():
        d = env.director
        snaps.append({
            "t": env.t,
            "outcome": env.outcome,
            "p": (env.player.r, env.player.c, env.player.yaw, env.player.flashlight.is_on, env.player.flashlight.battery),
            "m": [(m.r, m.c, m.state) for m in env.monsters],
            "threat": d.threat if d else 0.0,
            "pending": d.pending if d else False,
            "pending_spot": d.pending_spot if d else (0.0, 0.0),
            "ambushes": list(env.ambush_events),
        })

    snap()
    while not env.step(*bot.decide(env.dt)):
        snap()
    snap()
    return snaps


def build_base_maze_rgb(maze: MazeMap, scale: int) -> np.ndarray:
    """Pre-render flipped (north-up) maze RGB array of shape (rows*scale, cols*scale, 3)."""
    grid_up = maze.grid[::-1, :]
    base = np.empty((maze.rows, maze.cols, 3), dtype=np.uint8)
    base[grid_up == 0] = COL_FLOOR
    base[grid_up == 1] = COL_WALL
    base[grid_up == 2] = COL_EXIT
    return np.repeat(np.repeat(base, scale, axis=0), scale, axis=1)


def to_px(r: float, c: float, rows: int, scale: int) -> tuple[float, float]:
    return c * scale, (rows - r) * scale


def render_panel(
    maze: MazeMap,
    base_rgb: np.ndarray,
    snaps: list[dict],
    step_idx: int,
    mode: str,
    scale: int,
    hud_h: int,
    font_hud: ImageFont.ImageFont,
    font_small: ImageFont.ImageFont,
) -> Image.Image:
    idx = min(step_idx, len(snaps) - 1)
    s = snaps[idx]
    pr, pc, pyaw, fl_on, _ = s["p"]

    # Copy base maze and tint dark vision + flashlight cone directly on grid cells
    arr = base_rgb.copy()
    pr_i, pc_i = int(pr), int(pc)
    cos_half = math.cos(math.radians(27.5))
    fr, fc = math.sin(pyaw), math.cos(pyaw)
    rows, cols = maze.rows, maze.cols
    grid_py = maze.grid_py

    for rr in range(max(0, pr_i - 15), min(rows, pr_i + 16)):
        y0 = (rows - 1 - rr) * scale
        for cc in range(max(0, pc_i - 15), min(cols, pc_i + 16)):
            if grid_py[rr][cc] != 0:
                continue
            dr = (rr + 0.5) - pr
            dc = (cc + 0.5) - pc
            d2 = dr * dr + dc * dc
            if d2 > 225.0:
                continue
            in_cone = False
            if fl_on and d2 > 1e-6:
                dist = math.sqrt(d2)
                if (fr * dr + fc * dc) / dist >= cos_half and maze.has_los(pr, pc, rr + 0.5, cc + 0.5):
                    in_cone = True
            if in_cone:
                arr[y0 : y0 + scale, cc * scale : (cc + 1) * scale] = COL_LIGHT_TINT
            elif d2 <= 12.25 and maze.has_los(pr, pc, rr + 0.5, cc + 0.5):
                arr[y0 : y0 + scale, cc * scale : (cc + 1) * scale] = COL_DARK_TINT

    map_img = Image.fromarray(arr, mode="RGB")
    draw = ImageDraw.Draw(map_img)

    # Trails up to current tick (subsampled every 2 ticks for cleanliness)
    m_colors = [(220, 38, 38), (234, 88, 12)]
    for mi in range(len(s["m"])):
        m_pts = [to_px(snaps[k]["m"][mi][0], snaps[k]["m"][mi][1], rows, scale) for k in range(0, idx + 1, 2)]
        last_pt = to_px(s["m"][mi][0], s["m"][mi][1], rows, scale)
        if not m_pts or m_pts[-1] != last_pt:
            m_pts.append(last_pt)
        if len(m_pts) >= 2:
            draw.line(m_pts, fill=(245, 165, 165) if mi == 0 else (251, 191, 146), width=1)

    p_pts = [to_px(snaps[k]["p"][0], snaps[k]["p"][1], rows, scale) for k in range(0, idx + 1, 2)]
    p_last = to_px(pr, pc, rows, scale)
    if not p_pts or p_pts[-1] != p_last:
        p_pts.append(p_last)
    if len(p_pts) >= 2:
        draw.line(p_pts, fill=(37, 99, 235), width=max(2, scale - 1))

    # Pending cue ring (2s warning before ambush)
    if s["pending"]:
        cx, cy = to_px(s["pending_spot"][0], s["pending_spot"][1], rows, scale)
        rad = scale * 2.2
        draw.ellipse((cx - rad, cy - rad, cx + rad, cy + rad), outline=(234, 179, 8), width=2)

    # Ambush stars (yellow-outlined red cross/diamond)
    for _, _, ar, ac in s["ambushes"]:
        ax_p, ay_p = to_px(ar, ac, rows, scale)
        rad = scale * 2.0
        draw.polygon(
            [(ax_p, ay_p - rad), (ax_p + rad, ay_p), (ax_p, ay_p + rad), (ax_p - rad, ay_p)],
            fill=(220, 38, 38),
            outline=(250, 204, 21),
        )

    # Monsters
    for mi, (mr, mc, mstate) in enumerate(s["m"]):
        mx, my = to_px(mr, mc, rows, scale)
        col = m_colors[mi % 2]
        if mstate == "Frozen":
            rad = scale * 1.4
            draw.rectangle((mx - rad, my - rad, mx + rad, my + rad), fill=(6, 182, 212), outline=(15, 23, 42), width=1)
        elif mstate == "Chase":
            rad = scale * 1.6
            draw.ellipse((mx - rad - 1, my - rad - 1, mx + rad + 1, my + rad + 1), fill=(255, 255, 255))
            draw.ellipse((mx - rad, my - rad, mx + rad, my + rad), fill=col, outline=(127, 29, 29), width=1)
        else:
            rad = scale * 1.25
            draw.ellipse((mx - rad, my - rad, mx + rad, my + rad), fill=col, outline=(255, 255, 255), width=1)

    # Player marker + facing arrow
    px, py = p_last
    prad = scale * 1.35
    if s["outcome"] == "caught":
        draw.line((px - prad, py - prad, px + prad, py + prad), fill=(30, 58, 138), width=3)
        draw.line((px - prad, py + prad, px + prad, py - prad), fill=(30, 58, 138), width=3)
    else:
        draw.ellipse((px - prad, py - prad, px + prad, py + prad), fill=(37, 99, 235), outline=(255, 255, 255), width=1)
        ax_end = px + fc * scale * 2.4
        ay_end = py - fr * scale * 2.4
        draw.line((px, py, ax_end, ay_end), fill=(30, 64, 175), width=2)

    # Compose panel with top HUD bar
    pw, ph = map_img.size
    panel = Image.new("RGB", (pw, ph + hud_h), HUD_BG)
    panel.paste(map_img, (0, hud_h))
    hd = ImageDraw.Draw(panel)

    accent = MODE_ACCENTS[mode]
    hd.rectangle((0, 0, pw, 3), fill=accent)
    status = s["outcome"].upper() if s["outcome"] != "running" else f"t={s['t']:.1f}s"
    status_col = OUTCOME_COLORS.get(s["outcome"], (226, 232, 240))
    hd.text((6, 6), mode, fill=accent, font=font_hud)
    hd.text((6, 20), f"Amb:{len(s['ambushes'])}  Thr:{s['threat']:.0f}", fill=(203, 213, 225), font=font_small)

    # Right side status + mini threat bar
    hd.text((pw - 95, 6), status, fill=status_col, font=font_hud)
    bar_x0, bar_y0, bar_w, bar_h = pw - 95, 22, 87, 7
    hd.rectangle((bar_x0, bar_y0, bar_x0 + bar_w, bar_y0 + bar_h), fill=(51, 65, 85))
    fill_w = int(bar_w * max(0.0, min(1.0, s["threat"] / 100.0)))
    if fill_w > 0:
        hd.rectangle((bar_x0, bar_y0, bar_x0 + fill_w, bar_y0 + bar_h), fill=accent)
    return panel


def generate_gif(
    maze: MazeMap,
    base_rgb: np.ndarray,
    profile: str,
    seed: int,
    out_path: pathlib.Path,
    scale: int,
    fps: int,
    max_frames: int,
) -> tuple[int, float]:
    all_snaps = {m: record_snapshots(maze, profile, m, seed) for m in MODES}
    max_len = max(len(v) for v in all_snaps.values())
    if max_len <= max_frames:
        indices = list(range(max_len))
    else:
        indices = sorted(set(int(round(x)) for x in np.linspace(0, max_len - 1, max_frames)))
        if indices[-1] != max_len - 1:
            indices.append(max_len - 1)

    hud_h = 34
    pad = 8
    header_h = 32
    footer_h = 26
    pw = maze.cols * scale
    ph = maze.rows * scale + hud_h
    cw = pad * 3 + pw * 2
    ch = header_h + pad * 3 + ph * 2 + footer_h

    font_title = load_font(15)
    font_hud = load_font(12)
    font_small = load_font(11)

    frames = []
    positions = [
        ("Baseline", pad, header_h + pad),
        ("Mamdani", pad * 2 + pw, header_h + pad),
        ("Sugeno", pad, header_h + pad * 2 + ph),
        ("Tsukamoto", pad * 2 + pw, header_h + pad * 2 + ph),
    ]

    for step_idx in indices:
        canvas = Image.new("RGB", (cw, ch), CANVAS_BG)
        cd = ImageDraw.Draw(canvas)
        cd.text(
            (pad, 7),
            f"Agent: {PROFILE_LABELS.get(profile, profile)}   |   Seed #{seed}",
            fill=(248, 250, 252),
            font=font_title,
        )
        for mode, px0, py0 in positions:
            pan = render_panel(maze, base_rgb, all_snaps[mode], step_idx, mode, scale, hud_h, font_hud, font_small)
            canvas.paste(pan, (px0, py0))

        cd.text(
            (pad, ch - footer_h + 5),
            "Legenda: Biru=Player | Kuning=Senter(15m) | Merah/Oranye=Monster(Chase=halo) | Cyan=Frozen | Bintang=Ambush",
            fill=(148, 163, 184),
            font=font_small,
        )
        frames.append(canvas.quantize(colors=128, method=Image.Quantize.FASTOCTREE, dither=Image.Dither.NONE))

    frame_ms = max(40, int(1000 / fps))
    durations = [frame_ms] * (len(frames) - 1) + [2000]
    out_path.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(
        out_path,
        save_all=True,
        append_images=frames[1:],
        duration=durations,
        loop=0,
        optimize=True,
    )
    size_kb = out_path.stat().st_size / 1024.0
    return len(frames), size_kb


def main():
    parser = argparse.ArgumentParser(description="Generate 2x2 animated GIFs for each agent profile")
    parser.add_argument("--profiles", type=str, default="all", help="Comma-separated profiles or 'all'")
    parser.add_argument("--seed", type=str, default="auto", help="Seed integer or 'auto' (picks illustrative seed)")
    parser.add_argument("--scale", type=int, default=3, help="Pixels per 1m cell")
    parser.add_argument("--fps", type=int, default=10, help="Playback FPS")
    parser.add_argument("--max-frames", type=int, default=150, help="Max frames per GIF")
    parser.add_argument("--output", type=str, default="playtest_2d/output/gifs", help="Output folder")
    args = parser.parse_args()

    t0 = time.perf_counter()
    maze = MazeMap(PLAYTEST_DIR / "maze_data.json")
    base_rgb = build_base_maze_rgb(maze, args.scale)
    results_csv = PLAYTEST_DIR / "output" / "results.csv"
    out_dir = pathlib.Path(args.output)
    profiles = list(BOT_PROFILES.keys()) if args.profiles == "all" else [p.strip() for p in args.profiles.split(",")]

    for prof in profiles:
        seed = pick_seed(results_csv, prof) if args.seed == "auto" else int(args.seed)
        out_path = out_dir / f"{prof}.gif"
        n_frames, size_kb = generate_gif(maze, base_rgb, prof, seed, out_path, args.scale, args.fps, args.max_frames)
        print(f"Saved {out_path} (seed=#{seed}, frames={n_frames}, size={size_kb:.1f} KB)")

    print(f"All GIFs generated in {time.perf_counter() - t0:.2f}s")


if __name__ == "__main__":
    main()
