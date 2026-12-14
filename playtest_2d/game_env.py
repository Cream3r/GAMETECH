"""2D array-based horror maze game engine matching MonsterAI, PlayerMovement, and Flashlight."""

import collections
import json
import math
import pathlib
import random
import numpy as np

from fuzzy import FUZZY_METHODS, FuzzyDirector

DATA_PATH = pathlib.Path(__file__).resolve().parent / "maze_data.json"
DIRS4 = ((-1, 0), (1, 0), (0, -1), (0, 1))


def wrap_angle(a: float) -> float:
    return (a + math.pi) % (2.0 * math.pi) - math.pi


def rotate_towards(current: float, target: float, max_delta: float) -> float:
    diff = wrap_angle(target - current)
    if abs(diff) <= max_delta:
        return target
    return wrap_angle(current + math.copysign(max_delta, diff))


class MazeMap:
    """Shared read-only 2D grid and precomputed distance fields."""

    def __init__(self, json_path: pathlib.Path = DATA_PATH):
        data = json.loads(json_path.read_text(encoding="utf-8"))
        self.grid = np.array(data["grid"], dtype=np.int8)
        self.grid_py: list[list[int]] = self.grid.tolist()
        self.rows, self.cols = self.grid.shape
        self.player_start = tuple(data["player_start"])
        self.exit_cells = [tuple(x) for x in data["exit_cells"]]
        self.monster_spawns = [(m["name"], m["r"], m["c"]) for m in data["monsters"]]
        self.waypoints = [(w["name"], w["r"], w["c"]) for w in data["waypoints"]]

        self.dist_to_exit_py = self.bfs_multi(self.exit_cells)
        self.dist_to_exit = np.array(self.dist_to_exit_py, dtype=np.int32)
        self.wp_dists = [self.bfs_multi([(r, c)]) for _, r, c in self.waypoints]

    def in_bounds(self, r: int, c: int) -> bool:
        return 0 <= r < self.rows and 0 <= c < self.cols

    def is_walkable(self, r: int, c: int) -> bool:
        return 0 <= r < self.rows and 0 <= c < self.cols and self.grid_py[r][c] != 1

    def dist_to_exit_at(self, r: float, c: float) -> int:
        ri, ci = int(r), int(c)
        if 0 <= ri < self.rows and 0 <= ci < self.cols:
            return self.dist_to_exit_py[ri][ci]
        return -1

    def bfs_multi(self, sources: list[tuple[int, int]], max_dist: int | None = None) -> list[list[int]]:
        rows, cols = self.rows, self.cols
        dist = [[-1] * cols for _ in range(rows)]
        grid = self.grid_py
        q = collections.deque()
        for sr, sc in sources:
            if 0 <= sr < rows and 0 <= sc < cols and grid[sr][sc] != 1 and dist[sr][sc] == -1:
                dist[sr][sc] = 0
                q.append((sr, sc))
        while q:
            r, c = q.popleft()
            d = dist[r][c]
            if max_dist is not None and d >= max_dist:
                continue
            nd = d + 1
            if r > 0 and grid[r - 1][c] != 1 and dist[r - 1][c] == -1:
                dist[r - 1][c] = nd
                q.append((r - 1, c))
            if r + 1 < rows and grid[r + 1][c] != 1 and dist[r + 1][c] == -1:
                dist[r + 1][c] = nd
                q.append((r + 1, c))
            if c > 0 and grid[r][c - 1] != 1 and dist[r][c - 1] == -1:
                dist[r][c - 1] = nd
                q.append((r, c - 1))
            if c + 1 < cols and grid[r][c + 1] != 1 and dist[r][c + 1] == -1:
                dist[r][c + 1] = nd
                q.append((r, c + 1))
        return dist

    def has_los(self, r0: float, c0: float, r1: float, c1: float) -> bool:
        """Amanatides-Woo grid DDA raycast; returns False if any wall cell lies between points."""
        r = int(math.floor(r0))
        c = int(math.floor(c0))
        end_r = int(math.floor(r1))
        end_c = int(math.floor(c1))
        if not self.is_walkable(r, c) or not self.is_walkable(end_r, end_c):
            return False
        if r == end_r and c == end_c:
            return True

        dr = r1 - r0
        dc = c1 - c0
        step_r = 1 if dr > 0.0 else (-1 if dr < 0.0 else 0)
        step_c = 1 if dc > 0.0 else (-1 if dc < 0.0 else 0)

        if step_r != 0:
            t_max_r = ((r + (1 if step_r > 0 else 0)) - r0) / dr
            t_delta_r = abs(1.0 / dr)
        else:
            t_max_r = float("inf")
            t_delta_r = float("inf")

        if step_c != 0:
            t_max_c = ((c + (1 if step_c > 0 else 0)) - c0) / dc
            t_delta_c = abs(1.0 / dc)
        else:
            t_max_c = float("inf")
            t_delta_c = float("inf")

        max_steps = abs(end_r - r) + abs(end_c - c) + 4
        for _ in range(max_steps):
            if t_max_r < t_max_c:
                r += step_r
                t_max_r += t_delta_r
            elif t_max_c < t_max_r:
                c += step_c
                t_max_c += t_delta_c
            else:
                # Diagonal grid-line crossing: both adjacent cells must be clear
                if not self.is_walkable(r + step_r, c) or not self.is_walkable(r, c + step_c):
                    return False
                r += step_r
                c += step_c
                t_max_r += t_delta_r
                t_max_c += t_delta_c

            if not self.is_walkable(r, c):
                return False
            if r == end_r and c == end_c:
                return True
        return True

    def move_with_collision(self, r: float, c: float, dr: float, dc: float, radius: float = 0.28) -> tuple[float, float]:
        """Slide smoothly along walls without clipping into 1m wall cells."""
        grid = self.grid_py
        rows, cols = self.rows, self.cols

        def collides(nr: float, nc: float) -> bool:
            for rr in (int(math.floor(nr - radius)), int(math.floor(nr + radius))):
                for cc in (int(math.floor(nc - radius)), int(math.floor(nc + radius))):
                    if not (0 <= rr < rows and 0 <= cc < cols) or grid[rr][cc] == 1:
                        return True
            return False

        nr = r + dr
        if collides(nr, c):
            nr = r
        nc = c + dc
        if collides(nr, nc):
            nc = c
        return nr, nc

    def trace_route_to_exit(self, r: float, c: float, max_steps: int = 40) -> list[tuple[int, int]]:
        ri, ci = int(r), int(c)
        if not self.is_walkable(ri, ci):
            return []
        d_map = self.dist_to_exit_py
        d = d_map[ri][ci]
        if d < 0:
            return []
        path = [(ri, ci)]
        rows, cols = self.rows, self.cols
        for _ in range(max_steps):
            if d == 0:
                break
            best = None
            best_d = d
            for dr, dc in DIRS4:
                nr, nc = ri + dr, ci + dc
                if 0 <= nr < rows and 0 <= nc < cols:
                    nd = d_map[nr][nc]
                    if 0 <= nd < best_d:
                        best_d = nd
                        best = (nr, nc)
            if best is None:
                break
            ri, ci = best
            d = best_d
            path.append((ri, ci))
        return path

    def next_step_on_map(self, dist_map: list[list[int]], r: float, c: float) -> tuple[float, float] | None:
        ri, ci = int(r), int(c)
        if not (0 <= ri < self.rows and 0 <= ci < self.cols):
            return None
        cur_d = dist_map[ri][ci]
        if cur_d < 0:
            return None
        if cur_d == 0:
            return ri + 0.5, ci + 0.5
        best = None
        best_d = cur_d
        rows, cols = self.rows, self.cols
        for dr, dc in DIRS4:
            nr, nc = ri + dr, ci + dc
            if 0 <= nr < rows and 0 <= nc < cols:
                nd = dist_map[nr][nc]
                if 0 <= nd < best_d:
                    best_d = nd
                    best = (nr + 0.5, nc + 0.5)
        return best


class FlashlightState:
    def __init__(self):
        self.max_battery = 240.0
        self.battery = 240.0
        self.range = 15.0
        self.cos_half_angle = math.cos(math.radians(55.0 * 0.5))
        self.is_on = False

    def set_on(self, on: bool) -> None:
        self.is_on = bool(on and self.battery > 0.0)

    def step(self, dt: float) -> None:
        if self.is_on:
            self.battery = max(0.0, self.battery - dt)
            if self.battery <= 0.0:
                self.is_on = False

    def is_illuminating(self, maze: MazeMap, pr: float, pc: float, pyaw: float, tr: float, tc: float) -> bool:
        if not self.is_on:
            return False
        dr = tr - pr
        dc = tc - pc
        d2 = dr * dr + dc * dc
        if d2 > self.range * self.range or d2 < 1e-8:
            return d2 < 1e-8
        dist = math.sqrt(d2)
        dot = (math.sin(pyaw) * dr + math.cos(pyaw) * dc) / dist
        if dot < self.cos_half_angle:
            return False
        return maze.has_los(pr, pc, tr, tc)


class PlayerState:
    def __init__(self, r: float, c: float):
        self.r = r
        self.c = c
        self.yaw = math.pi * 0.5  # facing +Z (upwards into the maze)
        self.vr = 0.0
        self.vc = 0.0

        self.walk_speed = 4.0
        self.run_speed = 7.5
        self.walk_noise_radius = 3.0
        self.run_noise_radius = 15.0
        self.noise_interval = 0.3
        self.noise_timer = 0.0

        self.is_moving = False
        self.is_running = False
        self.dark_vision_range = 3.5  # matches Player Point Light range in SampleScene
        self.cam_cos_half = math.cos(math.radians(45.0))  # 90 deg horizontal FOV
        self.flashlight = FlashlightState()

    def camera_can_see(self, maze: MazeMap, tr: float, tc: float) -> bool:
        dr = tr - self.r
        dc = tc - self.c
        d2 = dr * dr + dc * dc
        if d2 < 1e-8:
            return True
        dist = math.sqrt(d2)
        dot = (math.sin(self.yaw) * dr + math.cos(self.yaw) * dc) / dist
        if dot < self.cam_cos_half:
            return False
        return maze.has_los(self.r, self.c, tr, tc)

    def can_see_in_light(self, maze: MazeMap, tr: float, tc: float) -> bool:
        """Player vision: 3.5 m in darkness, or up to the 15 m / 55 deg flashlight beam tip."""
        if not self.camera_can_see(maze, tr, tc):
            return False
        if math.hypot(tr - self.r, tc - self.c) <= self.dark_vision_range:
            return True
        return self.flashlight.is_illuminating(maze, self.r, self.c, self.yaw, tr, tc)


class MonsterState:
    """Exact port of MonsterAI.cs state machine on 2D array."""

    def __init__(self, name: str, r: float, c: float, yaw: float):
        self.name = name
        self.r = r
        self.c = c
        self.yaw = yaw

        # Monster.prefab parameters
        self.walk_speed = 5.5
        self.run_speed = 10.5
        self.view_distance = 20.0
        self.cos_half_view = math.cos(math.radians(120.0 * 0.5))
        self.catch_distance = 1.6
        self.hearing_multiplier = 1.0
        self.wait_at_waypoint = 2.0
        self.random_order = True
        self.player_bias = 0.7
        self.bias_falloff = 30.0
        self.hunt_after_seconds = 40.0
        self.look_around_time = 3.0
        self.look_around_turn_speed = math.radians(90.0)
        self.lose_sight_grace_time = 2.0
        self.noise_react_cooldown = 1.0

        self.state = "Patrol"
        self.speed = self.walk_speed
        self.waypoint_index = 0
        self.wait_timer = 0.0
        self.look_timer = 0.0
        self.arrived_at_target = False
        self.target_pos = (r, c)
        self.investigate_dist_map: list[list[int]] | None = None
        self.investigate_cell: tuple[int, int] | None = None

        self.last_seen_time = -999.0
        self.last_noise_time = -999.0
        self.last_encounter_time = 0.0
        self.last_saw_player_time = 0.0
        self.has_seen_player = False
        self.near_player_node_chance = 0.0

        self.chase_count = 0
        self.freeze_count = 0
        self.frozen_time = 0.0

    def start_patrol(self, env: "GameEnv", resume: bool) -> None:
        self.state = "Patrol"
        self.speed = self.walk_speed
        self.wait_timer = 0.0
        if not env.maze.waypoints:
            return
        if not resume and self.random_order:
            self.waypoint_index = self._pick_weighted_waypoint(env)

    def _pick_weighted_waypoint(self, env: "GameEnv") -> int:
        wps = env.maze.waypoints
        count = len(wps)
        if count <= 1:
            return 0
        pr, pc = env.player.r, env.player.c
        weights = [0.0] * count
        total = 0.0
        falloff = max(1.0, self.bias_falloff)
        for i, (_, wr, wc) in enumerate(wps):
            if i == self.waypoint_index:
                continue
            wr_f, wc_f = wr + 0.5, wc + 0.5
            if (wr_f - self.r) ** 2 + (wc_f - self.c) ** 2 < 4.0:
                continue
            d = math.hypot(wr_f - pr, wc_f - pc)
            w = math.exp(-d / falloff * self.player_bias * 3.0) + 0.0001
            weights[i] = w
            total += w
        if total <= 0.0:
            return self._random_other_than(count, env.rng)
        r = env.rng.random() * total
        for i, w in enumerate(weights):
            r -= w
            if w > 0.0 and r <= 0.0:
                return i
        return self._random_other_than(count, env.rng)

    def _random_other_than(self, count: int, rng: random.Random) -> int:
        if count <= 1:
            return 0
        nxt = rng.randrange(count)
        while nxt == self.waypoint_index:
            nxt = rng.randrange(count)
        return nxt

    def _closest_waypoint_to_player(self, env: "GameEnv") -> int:
        pr, pc = env.player.r, env.player.c
        best = 0
        best_d2 = float("inf")
        for i, (_, wr, wc) in enumerate(env.maze.waypoints):
            d2 = (wr + 0.5 - pr) ** 2 + (wc + 0.5 - pc) ** 2
            if d2 < best_d2:
                best_d2 = d2
                best = i
        return best

    def _move_towards(self, env: "GameEnv", tr: float, tc: float, dist_map: list[list[int]] | None, dt: float) -> bool:
        dr = tr - self.r
        dc = tc - self.c
        d = math.hypot(dr, dc)
        if d <= 0.65:
            return True
        step_target = env.maze.next_step_on_map(dist_map, self.r, self.c) if dist_map is not None else (tr, tc)
        if step_target is None:
            step_target = (tr, tc)
        sr = step_target[0] - self.r
        sc = step_target[1] - self.c
        sd = math.hypot(sr, sc)
        if sd > 1e-6:
            move = min(sd, self.speed * dt)
            nr, nc = env.maze.move_with_collision(self.r, self.c, (sr / sd) * move, (sc / sd) * move)
            self.r, self.c = nr, nc
            desired_yaw = math.atan2(sr, sc)
            turn = math.radians(720.0 if self.state == "Chase" else 300.0)
            self.yaw = rotate_towards(self.yaw, desired_yaw, turn * dt)
        return math.hypot(tr - self.r, tc - self.c) <= 0.65

    def start_investigate(self, env: "GameEnv", tr: float, tc: float, speed: float) -> None:
        self.state = "Investigate"
        self.speed = speed
        self.target_pos = (tr, tc)
        self.arrived_at_target = False
        self.look_timer = 0.0
        cell = (int(tr), int(tc))
        if self.investigate_cell != cell:
            self.investigate_cell = cell
            self.investigate_dist_map = env.maze.bfs_multi([cell])

    def start_chase(self, t: float) -> None:
        self.last_seen_time = t
        if self.state == "Chase":
            return
        self.state = "Chase"
        self.speed = self.run_speed
        self.chase_count += 1

    def ambush(self, sr: float, sc: float, player: PlayerState, t: float) -> bool:
        self.r, self.c = sr, sc
        dr = player.r - sr
        dc = player.c - sc
        if dr * dr + dc * dc > 1e-4:
            self.yaw = math.atan2(dr, dc)
        self.last_encounter_time = t
        self.last_saw_player_time = t
        if self.state == "Chase":
            self.state = "Patrol"
        self.start_chase(t)
        self.target_pos = (player.r, player.c)
        return True

    def player_in_view_range(self, env: "GameEnv") -> bool:
        """Within view_distance and clear LOS (view angle ignored, used while lit)."""
        pr, pc = env.player.r, env.player.c
        dr = pr - self.r
        dc = pc - self.c
        if dr * dr + dc * dc > self.view_distance * self.view_distance:
            return False
        return env.maze.has_los(self.r, self.c, pr, pc)

    def can_see_player(self, env: "GameEnv") -> bool:
        pr, pc = env.player.r, env.player.c
        dr = pr - self.r
        dc = pc - self.c
        d2 = dr * dr + dc * dc
        if d2 > self.view_distance * self.view_distance:
            return False
        if d2 < 1e-8:
            return True
        dist = math.sqrt(d2)
        dot = (math.sin(self.yaw) * dr + math.cos(self.yaw) * dc) / dist
        if dot < self.cos_half_view:
            return False
        return env.maze.has_los(self.r, self.c, pr, pc)

    def on_noise(self, env: "GameEnv", nr: float, nc: float, radius: float) -> None:
        if self.state == "Frozen":
            return
        if math.hypot(self.r - nr, self.c - nc) > radius * self.hearing_multiplier:
            return
        if self.state == "Chase":
            self.last_seen_time = env.t
            return
        if self.state == "Investigate":
            if env.t - self.last_noise_time < self.noise_react_cooldown:
                return
            self.last_noise_time = env.t
            self.target_pos = (nr, nc)
            cell = (int(nr), int(nc))
            if self.investigate_cell != cell:
                self.investigate_cell = cell
                self.investigate_dist_map = env.maze.bfs_multi([cell])
            if self.arrived_at_target and math.hypot(self.r - nr, self.c - nc) > 0.75:
                self.arrived_at_target = False
                self.look_timer = 0.0
            return
        self.last_noise_time = env.t
        self.start_investigate(env, nr, nc, self.walk_speed)

    def step(self, env: "GameEnv", dt: float) -> bool:
        """Advance monster by dt. Returns True if player was caught."""
        lit = env.player.flashlight.is_illuminating(
            env.maze, env.player.r, env.player.c, env.player.yaw, self.r, self.c
        )
        if lit:
            if self.state != "Frozen":
                self.state = "Frozen"
                self.freeze_count += 1
            self.frozen_time += dt
            if not self.has_seen_player and self.player_in_view_range(env):
                self.has_seen_player = True
                self.last_saw_player_time = env.t
            return False

        sees = self.can_see_player(env)
        if self.state == "Frozen":
            if sees:
                self.start_chase(env.t)
            else:
                self.start_patrol(env, resume=True)

        if sees:
            self.last_encounter_time = env.t
            self.last_saw_player_time = env.t
            self.has_seen_player = True
            if self.state != "Chase":
                self.start_chase(env.t)

        if self.state == "Patrol":
            self._update_patrol(env, dt)
        elif self.state == "Investigate":
            self._update_investigate(env, dt)
        elif self.state == "Chase":
            self._update_chase(env, sees, dt)

        if self.state == "Chase" and sees:
            if math.hypot(env.player.r - self.r, env.player.c - self.c) <= self.catch_distance:
                return True
        return False

    def _update_patrol(self, env: "GameEnv", dt: float) -> None:
        wps = env.maze.waypoints
        if not wps:
            return
        if self.hunt_after_seconds > 0.0 and env.t - self.last_encounter_time > self.hunt_after_seconds:
            self.last_encounter_time = env.t
            self.wait_timer = 0.0
            self.waypoint_index = self._closest_waypoint_to_player(env)
            return
        _, wr, wc = wps[self.waypoint_index]
        arrived = self._move_towards(env, wr + 0.5, wc + 0.5, env.maze.wp_dists[self.waypoint_index], dt)
        if not arrived:
            return
        self.wait_timer += dt
        if self.wait_timer < self.wait_at_waypoint:
            return
        self.wait_timer = 0.0
        if self.near_player_node_chance > 0.0 and env.rng.random() < self.near_player_node_chance:
            self.waypoint_index = self._closest_waypoint_to_player(env)
        elif self.random_order and len(wps) > 1:
            self.waypoint_index = self._pick_weighted_waypoint(env)
        else:
            self.waypoint_index = (self.waypoint_index + 1) % len(wps)

    def _update_investigate(self, env: "GameEnv", dt: float) -> None:
        if not self.arrived_at_target:
            tr, tc = self.target_pos
            if self._move_towards(env, tr, tc, self.investigate_dist_map, dt):
                self.arrived_at_target = True
            return
        self.yaw = wrap_angle(self.yaw + self.look_around_turn_speed * dt)
        self.look_timer += dt
        if self.look_timer >= self.look_around_time:
            self.start_patrol(env, resume=True)

    def _update_chase(self, env: "GameEnv", sees: bool, dt: float) -> None:
        if sees:
            self.last_seen_time = env.t
        if env.t - self.last_seen_time <= self.lose_sight_grace_time:
            self.target_pos = (env.player.r, env.player.c)
            if sees and math.hypot(env.player.r - self.r, env.player.c - self.c) < 3.0:
                self._move_towards(env, env.player.r, env.player.c, None, dt)
            else:
                self._move_towards(env, env.player.r, env.player.c, env.get_player_bfs_map(), dt)
        else:
            self.start_investigate(env, self.target_pos[0], self.target_pos[1], self.run_speed)


class GameEnv:
    """Complete 2D array horror maze simulation."""

    def __init__(self, maze: MazeMap, mode: str = "Baseline", seed: int = 42, record_history: bool = False):
        if mode != "Baseline" and mode not in FUZZY_METHODS:
            raise ValueError(f"Unknown mode: {mode}")
        self.maze = maze
        self.mode = mode
        self.rng = random.Random(seed)
        self.bot_rng = random.Random(seed + 1000003)
        self.dt = 0.1
        self.max_time = 240.0
        self.t = 0.0
        self.record_history = record_history

        sr, sc = maze.player_start
        self.player = PlayerState(sr + 0.5, sc + 0.5)
        self.monsters = [
            MonsterState(name, mr + 0.5, mc + 0.5, self.rng.uniform(-math.pi, math.pi))
            for name, mr, mc in maze.monster_spawns
        ]
        for m in self.monsters:
            m.start_patrol(self, resume=False)

        self.director = None if mode == "Baseline" else FuzzyDirector(method=mode, seed=seed)

        # Cached player BFS map (recomputed at most every 0.2s when needed)
        self._player_bfs_map: list[list[int]] | None = None
        self._player_bfs_cell: tuple[int, int] | None = None
        self._player_bfs_t = -999.0

        self.outcome = "running"
        self.min_exit_dist = float(maze.dist_to_exit_at(self.player.r, self.player.c))
        self.max_threat = 0.0
        self.threat_sum = 0.0
        self.threat_ticks = 0
        self.backward_ratio_sum = 0.0
        self.progress_speed_sum = 0.0
        self.activity_sum = 0.0
        self.ambush_events: list[tuple[float, str, float, float]] = []

        self.player_path: list[tuple[float, float]] = [(self.player.r, self.player.c)] if record_history else []
        self.monster_paths: list[list[tuple[float, float]]] = (
            [[(m.r, m.c)] for m in self.monsters] if record_history else []
        )

    def get_player_bfs_map(self) -> list[list[int]]:
        cell = (int(self.player.r), int(self.player.c))
        if (
            self._player_bfs_map is None
            or (cell != self._player_bfs_cell and self.t - self._player_bfs_t >= 0.2)
        ):
            self._player_bfs_cell = cell
            self._player_bfs_t = self.t
            self._player_bfs_map = self.maze.bfs_multi([cell])
        return self._player_bfs_map

    def get_player_bfs_dist(self, r: int, c: int) -> int:
        m = self.get_player_bfs_map()
        if not self.maze.in_bounds(r, c):
            return -1
        return m[r][c]

    def step(self, move_dir: tuple[float, float], run: bool, desired_yaw: float, flashlight_on: bool) -> bool:
        """Advance world by dt. Returns True when episode ends."""
        if self.outcome != "running":
            return True

        dt = self.dt
        self.t += dt

        # 1. Player movement & flashlight
        p = self.player
        p.flashlight.set_on(flashlight_on)
        p.flashlight.step(dt)
        p.yaw = rotate_towards(p.yaw, desired_yaw, math.radians(270.0) * dt)

        mr, mc = move_dir
        mlen = math.hypot(mr, mc)
        if mlen > 0.01:
            mr /= mlen
            mc /= mlen
            p.is_moving = True
            p.is_running = run
            spd = p.run_speed if run else p.walk_speed
            nr, nc = self.maze.move_with_collision(p.r, p.c, mr * spd * dt, mc * spd * dt)
            p.vr = (nr - p.r) / dt
            p.vc = (nc - p.c) / dt
            p.r, p.c = nr, nc
        else:
            p.is_moving = False
            p.is_running = False
            p.vr = 0.0
            p.vc = 0.0

        # Player noise pulse
        if p.is_moving:
            p.noise_timer -= dt
            if p.noise_timer <= 0.0:
                p.noise_timer = p.noise_interval
                rad = p.run_noise_radius if p.is_running else p.walk_noise_radius
                for m in self.monsters:
                    m.on_noise(self, p.r, p.c, rad)
        else:
            p.noise_timer = 0.0

        ed = self.maze.dist_to_exit_at(p.r, p.c)
        if ed >= 0 and ed < self.min_exit_dist:
            self.min_exit_dist = float(ed)

        # Win check
        pr_i, pc_i = int(p.r), int(p.c)
        if self.maze.in_bounds(pr_i, pc_i) and self.maze.grid_py[pr_i][pc_i] == 2:
            self.outcome = "escaped"
            return True

        # 2. Monsters
        for m in self.monsters:
            if m.step(self, dt):
                self.outcome = "caught"
                if self.record_history:
                    self._record()
                return True

        # 3. Fuzzy Director
        if self.director is not None:
            self.director.step(self, dt)
            self.max_threat = max(self.max_threat, self.director.threat)
            self.threat_sum += self.director.threat
            self.threat_ticks += 1
            self.backward_ratio_sum += self.director.backward_ratio
            self.progress_speed_sum += self.director.progress_speed
            self.activity_sum += self.director.activity

        if self.record_history:
            self._record()

        if self.t >= self.max_time:
            self.outcome = "timeout"
            return True
        return False

    def _record(self) -> None:
        self.player_path.append((self.player.r, self.player.c))
        for i, m in enumerate(self.monsters):
            self.monster_paths[i].append((m.r, m.c))

    def to_2d_array(self) -> list[list[str]]:
        """Full 2D array representation of the current game state."""
        char_map = {0: ".", 1: "#", 2: "E"}
        arr = [[char_map[int(v)] for v in row] for row in self.maze.grid]
        p = self.player
        if p.flashlight.is_on:
            pr_i, pc_i = int(p.r), int(p.c)
            for rr in range(max(0, pr_i - 15), min(self.maze.rows, pr_i + 16)):
                for cc in range(max(0, pc_i - 15), min(self.maze.cols, pc_i + 16)):
                    if arr[rr][cc] == "." and p.flashlight.is_illuminating(
                        self.maze, p.r, p.c, p.yaw, rr + 0.5, cc + 0.5
                    ):
                        arr[rr][cc] = "*"
        for m in self.monsters:
            mr, mc = int(m.r), int(m.c)
            if self.maze.in_bounds(mr, mc):
                arr[mr][mc] = "F" if m.state == "Frozen" else ("C" if m.state == "Chase" else "M")
        pr, pc = int(p.r), int(p.c)
        if self.maze.in_bounds(pr, pc):
            arr[pr][pc] = "P"
        return arr

    def summary(self) -> dict:
        d = self.director
        return {
            "mode": self.mode,
            "outcome": self.outcome,
            "time_s": round(self.t, 2),
            "chases": sum(m.chase_count for m in self.monsters),
            "freezes": sum(m.freeze_count for m in self.monsters),
            "frozen_time_s": round(sum(m.frozen_time for m in self.monsters), 2),
            "ambushes": d.ambush_count if d else 0,
            "cues": d.cue_count if d else 0,
            "max_threat": round(self.max_threat, 2),
            "mean_threat": round(self.threat_sum / max(1, self.threat_ticks), 2),
            "mean_backward_ratio": round(self.backward_ratio_sum / max(1, self.threat_ticks), 3),
            "mean_progress_speed": round(self.progress_speed_sum / max(1, self.threat_ticks), 3),
            "mean_activity": round(self.activity_sum / max(1, self.threat_ticks), 3),
            "mean_eval_us": round(d.eval_time_us_sum / max(1, d.eval_count), 2) if d else 0.0,
            "min_exit_dist_m": round(self.min_exit_dist, 1),
            "battery_left_s": round(self.player.flashlight.battery, 1),
        }
