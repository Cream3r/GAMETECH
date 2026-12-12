"""Player bot profiles for paired Baseline vs Fuzzy playtests."""

import math
from game_env import DIRS4, GameEnv, wrap_angle


class BaseBot:
    """Base bot with human perception limits and reaction latency."""

    def __init__(self, env: GameEnv):
        self.env = env
        self.rng = env.bot_rng
        self.known_threat_id: int | None = None
        self.react_timer = 0.0
        self.pending_threat_id: int | None = None
        self.freeze_hold_timer = 0.0
        self.encountered_any = False

    def _perceive_threat(self, dt: float) -> tuple[int | None, float]:
        """Return (monster_index, distance) of perceived threat, respecting FOV & reaction delay."""
        env = self.env
        p = env.player
        visible_best = None
        visible_d = float("inf")
        audible_best = None
        audible_d = float("inf")

        for idx, m in enumerate(env.monsters):
            d = math.hypot(m.r - p.r, m.c - p.c)
            if p.camera_can_see(env.maze, m.r, m.c) and d <= 20.0:
                self.encountered_any = True
                if d < visible_d:
                    visible_d = d
                    visible_best = idx
            elif (m.state == "Chase" or d <= 12.0) and d <= 18.0:
                if d < audible_d:
                    audible_d = d
                    audible_best = idx

        # Direct visual contact is immediate
        if visible_best is not None:
            self.known_threat_id = visible_best
            self.pending_threat_id = None
            self.react_timer = 0.0
            return visible_best, visible_d

        # Behind-camera chase/sound requires human reaction latency (0.35..0.65s)
        if audible_best is not None:
            self.encountered_any = True
            if self.known_threat_id == audible_best:
                return audible_best, audible_d
            if self.pending_threat_id != audible_best:
                self.pending_threat_id = audible_best
                self.react_timer = self.rng.uniform(0.35, 0.65)
            else:
                self.react_timer -= dt
                if self.react_timer <= 0.0:
                    self.known_threat_id = audible_best
                    self.pending_threat_id = None
                    return audible_best, audible_d
        else:
            self.pending_threat_id = None
            if self.known_threat_id is not None:
                m = env.monsters[self.known_threat_id]
                if math.hypot(m.r - p.r, m.c - p.c) > 22.0:
                    self.known_threat_id = None

        if self.known_threat_id is not None:
            m = env.monsters[self.known_threat_id]
            d = math.hypot(m.r - p.r, m.c - p.c)
            if d <= 20.0:
                return self.known_threat_id, d
        return None, float("inf")

    def _exit_direction(self, lookahead: int = 3) -> tuple[float, float]:
        p = self.env.player
        route = self.env.maze.trace_route_to_exit(p.r, p.c, max_steps=lookahead + 1)
        if len(route) >= 2:
            tr, tc = route[min(lookahead, len(route) - 1)]
            dr = (tr + 0.5) - p.r
            dc = (tc + 0.5) - p.c
            n = math.hypot(dr, dc)
            if n > 1e-4:
                return dr / n, dc / n
        return 1.0, 0.0

    def decide(self, dt: float) -> tuple[tuple[float, float], bool, float, bool]:
        raise NotImplementedError


class ExperiencedBackwardBot(BaseBot):
    """
    Experienced player who navigates toward the exit while walking BACKWARDS
    with the flashlight pointed behind to keep pursuing monsters frozen.
    """

    def __init__(self, env: GameEnv):
        super().__init__(env)
        self.aim_lock_timer = 0.0

    def decide(self, dt: float) -> tuple[tuple[float, float], bool, float, bool]:
        env = self.env
        p = env.player
        move_r, move_c = self._exit_direction(lookahead=2)
        move_yaw = math.atan2(move_r, move_c)

        threat_idx, threat_d = self._perceive_threat(dt)
        exit_dist = env.maze.dist_to_exit_at(p.r, p.c)
        backward_phase = self.encountered_any or (0 <= exit_dist <= 420)

        run = True
        flashlight_on = False
        desired_yaw = move_yaw

        if threat_idx is not None and threat_d <= 15.5 and p.flashlight.battery > 0.0:
            m = env.monsters[threat_idx]
            desired_yaw = math.atan2(m.r - p.r, m.c - p.c)
            flashlight_on = True
            # Slow down slightly when actively holding flashlight aim on a close monster
            run = threat_d > 5.0
        elif backward_phase:
            # Walk backwards toward the exit, sweeping flashlight behind
            desired_yaw = wrap_angle(move_yaw + math.pi)
            flashlight_on = p.flashlight.battery > 0.0 and env.t > 5.0
            run = True

        return (move_r, move_c), run, desired_yaw, flashlight_on


class NormalRunnerBot(BaseBot):
    """
    Normal player running forward toward the exit with occasional wrong-turn detours
    and reactive flashlight freezes when encountering a monster.
    """

    def __init__(self, env: GameEnv):
        super().__init__(env)
        self.detour_timer = 0.0
        self.detour_dir = (0.0, 0.0)
        self.check_timer = 0.0

    def decide(self, dt: float) -> tuple[tuple[float, float], bool, float, bool]:
        env = self.env
        p = env.player
        exit_r, exit_c = self._exit_direction(lookahead=2)
        move_r, move_c = exit_r, exit_c

        # Occasional minor wrong turn at intersections (when not actively chased)
        self.check_timer -= dt
        threat_idx, threat_d = self._perceive_threat(dt)
        if threat_idx is None and self.detour_timer <= 0.0 and self.check_timer <= 0.0:
            self.check_timer = 1.5
            pr_i, pc_i = int(p.r), int(p.c)
            open_dirs = [
                (dr, dc)
                for dr, dc in DIRS4
                if env.maze.is_walkable(pr_i + dr, pc_i + dc)
            ]
            if len(open_dirs) >= 3 and self.rng.random() < 0.18:
                dr, dc = self.rng.choice(open_dirs)
                self.detour_dir = (float(dr), float(dc))
                self.detour_timer = self.rng.uniform(1.0, 2.0)

        if self.detour_timer > 0.0 and threat_idx is None:
            self.detour_timer -= dt
            move_r, move_c = self.detour_dir

        desired_yaw = math.atan2(move_r, move_c)
        flashlight_on = False
        run = True

        if threat_idx is not None and threat_d <= 14.5:
            m = env.monsters[threat_idx]
            desired_yaw = math.atan2(m.r - p.r, m.c - p.c)
            flashlight_on = p.flashlight.battery > 0.0
            if threat_d < 8.0:
                # Back away from close threat while shining light
                move_r, move_c = exit_r, exit_c
                run = True

        return (move_r, move_c), run, desired_yaw, flashlight_on


class CautiousStealthBot(BaseBot):
    """Cautious player who mostly walks quietly and freezes monsters carefully."""

    def decide(self, dt: float) -> tuple[tuple[float, float], bool, float, bool]:
        env = self.env
        p = env.player
        move_r, move_c = self._exit_direction(lookahead=2)
        desired_yaw = math.atan2(move_r, move_c)
        threat_idx, threat_d = self._perceive_threat(dt)

        run = False
        flashlight_on = False
        if threat_idx is not None and threat_d <= 15.0:
            m = env.monsters[threat_idx]
            desired_yaw = math.atan2(m.r - p.r, m.c - p.c)
            flashlight_on = p.flashlight.battery > 0.0
            if threat_d < 7.0:
                run = True

        return (move_r, move_c), run, desired_yaw, flashlight_on


class ExplorerBot(BaseBot):
    """Beginner explorer without full minimap route, guided by visited counts + rough goal direction."""

    def __init__(self, env: GameEnv):
        super().__init__(env)
        self.visited = [[0] * env.maze.cols for _ in range(env.maze.rows)]
        self.target_cell: tuple[int, int] | None = None

    def decide(self, dt: float) -> tuple[tuple[float, float], bool, float, bool]:
        env = self.env
        p = env.player
        pr_i, pc_i = int(p.r), int(p.c)
        if env.maze.in_bounds(pr_i, pc_i):
            self.visited[pr_i][pc_i] += 1

        if (
            self.target_cell is None
            or (pr_i, pc_i) == self.target_cell
            or not env.maze.is_walkable(*self.target_cell)
        ):
            best_score = float("inf")
            best_cell = (pr_i, pc_i)
            for dr, dc in DIRS4:
                nr, nc = pr_i + dr, pc_i + dc
                if not env.maze.is_walkable(nr, nc):
                    continue
                d_exit = env.maze.dist_to_exit_py[nr][nc]
                # Weak heuristic + exploration memory + randomness
                score = self.visited[nr][nc] * 12.0 + (0.12 * d_exit if d_exit >= 0 else 999.0) + self.rng.uniform(0.0, 6.0)
                if score < best_score:
                    best_score = score
                    best_cell = (nr, nc)
            self.target_cell = best_cell

        tr, tc = self.target_cell
        mr = (tr + 0.5) - p.r
        mc = (tc + 0.5) - p.c
        mlen = math.hypot(mr, mc)
        move_r, move_c = (mr / mlen, mc / mlen) if mlen > 1e-4 else (1.0, 0.0)
        desired_yaw = math.atan2(move_r, move_c)

        threat_idx, threat_d = self._perceive_threat(dt)
        run = threat_idx is not None
        flashlight_on = False
        if threat_idx is not None and threat_d <= 14.5:
            m = env.monsters[threat_idx]
            desired_yaw = math.atan2(m.r - p.r, m.c - p.c)
            flashlight_on = p.flashlight.battery > 0.0

        return (move_r, move_c), run, desired_yaw, flashlight_on


BOT_PROFILES = {
    "experienced_backward": ExperiencedBackwardBot,
    "normal_runner": NormalRunnerBot,
    "cautious_stealth": CautiousStealthBot,
    "explorer": ExplorerBot,
}
