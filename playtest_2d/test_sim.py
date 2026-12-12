"""Unit tests and verification for the 2D array maze simulator and Mamdani fuzzy engine."""

import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from bots import BOT_PROFILES
from fuzzy import build_director_fis
from game_env import GameEnv, MazeMap, PlayerState


def scalar_mamdani_reference(fis, ratio: float, time_s: float, progress: float) -> float:
    """Pure-Python scalar reference matching FuzzyLogic.cs MamdaniSystem.Evaluate()."""
    clamped = [
        max(fis.inputs[0].min, min(fis.inputs[0].max, ratio)),
        max(fis.inputs[1].min, min(fis.inputs[1].max, time_s)),
        max(fis.inputs[2].min, min(fis.inputs[2].max, progress)),
    ]
    strengths = []
    for r in fis.rules:
        s = min(r.antecedents[i].membership(clamped[i]) for i in range(3))
        strengths.append(s)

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


def test_mamdani_fuzzy():
    fis, *_ = build_director_fis()
    cases = [
        (0.0, 0.0, 0.0, 0.0, 25.0),
        (0.9, 90.0, 0.9, 75.0, 100.0),
        (0.45, 35.0, 0.4, 30.0, 60.0),
        (0.0, 60.0, 0.9, 75.0, 100.0),
        (0.8, 15.0, 0.1, 35.0, 65.0),
    ]
    for r, t, p, lo, hi in cases:
        got = fis.evaluate(r, t, p)
        ref = scalar_mamdani_reference(fis, r, t, p)
        assert abs(got - ref) < 1e-6, f"Vectorized vs scalar mismatch: {got} vs {ref}"
        assert lo <= got <= hi, f"Unexpected threat {got} for ({r}, {t}, {p}); expected [{lo}, {hi}]"


def test_maze_2d_array():
    maze = MazeMap()
    assert maze.rows == 133 and maze.cols == 101
    sr, sc = maze.player_start
    assert maze.grid[sr, sc] == 0
    assert maze.dist_to_exit[sr, sc] > 400
    for _, mr, mc in maze.monster_spawns:
        assert maze.grid[mr, mc] == 0
        assert maze.dist_to_exit[mr, mc] >= 0

    # Open corridor LOS along bottom entrance vs across a wall
    assert maze.has_los(sr + 0.5, sc + 0.5, sr + 3.5, sc + 0.5) is True
    assert maze.has_los(sr + 0.5, sc + 0.5, sr + 0.5, sc + 15.5) is False

    env = GameEnv(maze, use_fuzzy=False, seed=7)
    arr = env.to_2d_array()
    assert len(arr) == maze.rows and len(arr[0]) == maze.cols
    flat = {ch for row in arr for ch in row}
    assert {"#", ".", "E", "P"}.issubset(flat)


def test_determinism_and_baseline_invariants():
    maze = MazeMap()

    def run_once(use_fuzzy: bool):
        env = GameEnv(maze, use_fuzzy=use_fuzzy, seed=123)
        bot = BOT_PROFILES["experienced_backward"](env)
        while not env.step(*bot.decide(env.dt)):
            pass
        return env.summary()

    s1 = run_once(False)
    s2 = run_once(False)
    assert s1 == s2, f"Non-deterministic Baseline: {s1} vs {s2}"
    assert s1["ambushes"] == 0 and s1["cues"] == 0

    f1 = run_once(True)
    f2 = run_once(True)
    assert f1 == f2, f"Non-deterministic Fuzzy: {f1} vs {f2}"


def test_dark_and_flashlight_vision():
    maze = MazeMap.__new__(MazeMap)
    maze.rows, maze.cols = 25, 25
    maze.grid_py = [[0] * 25 for _ in range(25)]

    p = PlayerState(2.5, 12.5)
    p.yaw = math.pi * 0.5  # facing +r

    # Flashlight OFF: dark vision limited to 3.5 m
    p.flashlight.set_on(False)
    assert p.can_see_in_light(maze, 5.5, 12.5) is True   # 3.0 m ahead
    assert p.can_see_in_light(maze, 7.5, 12.5) is False  # 5.0 m ahead

    # Flashlight ON: reaches up to 15.0 m inside 55 deg cone, never past beam tip
    p.flashlight.set_on(True)
    assert p.can_see_in_light(maze, 12.5, 12.5) is True   # 10.0 m straight ahead
    assert p.can_see_in_light(maze, 18.0, 12.5) is False  # 15.5 m (past 15 m tip)
    # 8.0 m at 38 deg off-axis: inside 90 deg camera FOV, outside 55 deg spotlight cone
    ang = math.radians(38.0)
    assert p.can_see_in_light(maze, 2.5 + 8.0 * math.cos(ang), 12.5 + 8.0 * math.sin(ang)) is False

    # Battery drained -> falls back to 3.5 m dark vision
    p.flashlight.step(240.0)
    assert p.flashlight.is_on is False
    assert p.can_see_in_light(maze, 12.5, 12.5) is False
    assert p.can_see_in_light(maze, 5.5, 12.5) is True


if __name__ == "__main__":
    test_mamdani_fuzzy()
    test_maze_2d_array()
    test_determinism_and_baseline_invariants()
    test_dark_and_flashlight_vision()
    print("All unit tests passed!")
