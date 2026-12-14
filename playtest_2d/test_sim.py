"""Unit tests for the 2D array maze simulator and all 3 fuzzy methods (Mamdani, Sugeno, Tsukamoto)."""

import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from bots import BOT_PROFILES
from fuzzy import FUZZY_METHODS, FuzzyDirector, build_director_fis
from game_env import GameEnv, MazeMap, PlayerState


def scalar_fuzzy_reference(fis, ratio: float, time_s: float, speed: float, activity: float) -> float:
    """Pure-Python scalar reference matching FuzzyLogic.cs MamdaniSystem.Evaluate()."""
    vals = (ratio, time_s, speed, activity)
    clamped = [max(fis.inputs[i].min, min(fis.inputs[i].max, vals[i])) for i in range(4)]
    strengths = [min(r.antecedents[i].membership(clamped[i]) for i in range(4)) for r in fis.rules]

    if fis.method == "Sugeno":
        num = 0.0
        den = 0.0
        for r, s in zip(fis.rules, strengths):
            if s <= 0.0:
                continue
            k = fis.output.sets.index(r.consequent)
            z = fis.sugeno_constants[k]
            num += s * z
            den += s
        return num / den if den > 0.0 else fis.output.min

    if fis.method == "Tsukamoto":
        num = 0.0
        den = 0.0
        for r, s in zip(fis.rules, strengths):
            if s <= 0.0:
                continue
            o = r.consequent
            k = fis.output.sets.index(o)
            z = (o.d - s * (o.d - o.c)) if k == 0 else (o.a + s * (o.b - o.a))
            num += s * z
            den += s
        return num / den if den > 0.0 else fis.output.min

    n = fis.resolution
    step = (fis.output.max - fis.output.min) / (n - 1)
    num = 0.0
    den = 0.0
    for k in range(n):
        y = fis.output.min + k * step
        mu = 0.0
        for r, s in zip(fis.rules, strengths):
            if s <= 0.0:
                continue
            mu = max(mu, min(s, r.consequent.membership(y)))
        num += y * mu
        den += mu
    return num / den if den > 0.0 else fis.output.min


def test_three_fuzzy_methods():
    cases = [
        (0.0, 0.0, 0.0, 0.0),      # Rendah / Pasif
        (0.9, 60.0, 6.5, 0.95),    # Sangat Tinggi / Agresif
        (0.45, 25.0, 3.5, 0.5),    # Tengah / Normal
        (0.2, 30.0, 5.0, 0.7),     # Campuran Sedang-Tinggi
        (0.8, 12.0, 1.0, 0.2),     # Campuran mundur tapi pelan
    ]
    for method in FUZZY_METHODS:
        fis, *_ = build_director_fis(method=method)
        assert len(fis.rules) == 81
        for r, t, sp, act in cases:
            got = fis.evaluate(r, t, sp, act)
            ref = scalar_fuzzy_reference(fis, r, t, sp, act)
            assert abs(got - ref) < 1e-6, f"{method} mismatch: {got} vs {ref}"
            assert 0.0 <= got <= 100.0

        # Monotonicity sanity: full threat > zero threat
        low = fis.evaluate(*cases[0])
        high = fis.evaluate(*cases[1])
        assert high > low + 40.0, f"{method} low={low} high={high}"

    # Verify MixEffects and DominantLevel
    d = FuzzyDirector(method="Mamdani")
    assert d.dominant_level(10.0) == 0
    assert d.dominant_level(45.0) == 1
    assert d.dominant_level(70.0) == 2
    assert d.dominant_level(95.0) == 3
    mix = d.mix_effects(60.0)  # midway between Sedang (10) and Tinggi (60)
    assert 15.0 < mix.action_chance < 55.0


def test_maze_2d_array():
    maze = MazeMap()
    assert maze.rows == 133 and maze.cols == 101
    sr, sc = maze.player_start
    assert maze.grid[sr, sc] == 0
    assert maze.dist_to_exit[sr, sc] > 400
    for _, mr, mc in maze.monster_spawns:
        assert maze.grid[mr, mc] == 0
        assert maze.dist_to_exit[mr, mc] >= 0

    assert maze.has_los(sr + 0.5, sc + 0.5, sr + 3.5, sc + 0.5) is True
    assert maze.has_los(sr + 0.5, sc + 0.5, sr + 0.5, sc + 15.5) is False

    env = GameEnv(maze, mode="Baseline", seed=7)
    arr = env.to_2d_array()
    assert len(arr) == maze.rows and len(arr[0]) == maze.cols
    flat = {ch for row in arr for ch in row}
    assert {"#", ".", "E", "P"}.issubset(flat)


def test_monster_first_encounter_and_near_node():
    maze = MazeMap()
    env = GameEnv(maze, mode="Mamdani", seed=11)
    m = env.monsters[0]
    assert m.has_seen_player is False

    # Place monster 5m ahead of player along open corridor and shine flashlight
    env.player.yaw = math.pi * 0.5
    m.r = env.player.r + 4.0
    m.c = env.player.c
    env.player.flashlight.set_on(True)

    env.t = 5.0
    m.step(env, 0.1)
    assert m.state == "Frozen"
    assert m.has_seen_player is True
    assert m.last_saw_player_time == 5.0

    # Keeping light on does NOT reset last_saw_player_time
    env.t = 8.0
    m.step(env, 0.1)
    assert m.last_saw_player_time == 5.0

    # near_player_node_chance = 1.0 picks closest waypoint when wait_timer completes
    m.state = "Patrol"
    m.near_player_node_chance = 1.0
    m.wait_timer = m.wait_at_waypoint
    _, wr, wc = maze.waypoints[m.waypoint_index]
    m.r, m.c = wr + 0.5, wc + 0.5
    m._update_patrol(env, 0.1)
    assert m.waypoint_index == m._closest_waypoint_to_player(env)


def test_determinism_and_mode_invariants():
    maze = MazeMap()

    def run_once(mode: str):
        env = GameEnv(maze, mode=mode, seed=123)
        bot = BOT_PROFILES["experienced_backward"](env)
        while not env.step(*bot.decide(env.dt)):
            pass
        return env.summary()

    for mode in ("Baseline", *FUZZY_METHODS):
        s1 = run_once(mode)
        s2 = run_once(mode)
        d1 = {k: v for k, v in s1.items() if k != "mean_eval_us"}
        d2 = {k: v for k, v in s2.items() if k != "mean_eval_us"}
        assert d1 == d2, f"Non-deterministic {mode}: {d1} vs {d2}"
        assert s1["mode"] == mode
        if mode == "Baseline":
            assert s1["ambushes"] == 0 and s1["cues"] == 0 and s1["mean_eval_us"] == 0.0
        else:
            assert s1["mean_eval_us"] > 0.0


def test_dark_and_flashlight_vision():
    maze = MazeMap.__new__(MazeMap)
    maze.rows, maze.cols = 25, 25
    maze.grid_py = [[0] * 25 for _ in range(25)]

    p = PlayerState(2.5, 12.5)
    p.yaw = math.pi * 0.5  # facing +r

    p.flashlight.set_on(False)
    assert p.can_see_in_light(maze, 5.5, 12.5) is True   # 3.0 m ahead
    assert p.can_see_in_light(maze, 7.5, 12.5) is False  # 5.0 m ahead

    p.flashlight.set_on(True)
    assert p.can_see_in_light(maze, 12.5, 12.5) is True   # 10.0 m straight ahead
    assert p.can_see_in_light(maze, 18.0, 12.5) is False  # 15.5 m (past 15 m tip)
    ang = math.radians(38.0)
    assert p.can_see_in_light(maze, 2.5 + 8.0 * math.cos(ang), 12.5 + 8.0 * math.sin(ang)) is False

    p.flashlight.step(240.0)
    assert p.flashlight.is_on is False
    assert p.can_see_in_light(maze, 12.5, 12.5) is False
    assert p.can_see_in_light(maze, 5.5, 12.5) is True


if __name__ == "__main__":
    test_three_fuzzy_methods()
    test_maze_2d_array()
    test_monster_first_encounter_and_near_node()
    test_determinism_and_mode_invariants()
    test_dark_and_flashlight_vision()
    print("All unit tests passed!")
