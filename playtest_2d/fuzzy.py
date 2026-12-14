"""Exact 1:1 port of FuzzyLogic.cs & FuzzyDirector.cs (Mamdani, Sugeno, Tsukamoto; 4 inputs, 81 rules)."""

import math
import random
import time
import numpy as np


THREAT_LEVEL_NAMES = ("Rendah", "Sedang", "Tinggi", "Sangat Tinggi")
FUZZY_METHODS = ("Mamdani", "Sugeno", "Tsukamoto")

# Exact 81-rule table decoded from Assets/Scenes/SampleScene.unity
# Index = activity * 27 + speed * 9 + ratio * 3 + time
# 0=Rendah, 1=Sedang, 2=Tinggi, 3=Sangat Tinggi
DEFAULT_RULE_TABLE = (
    # Pasif (activity = 0)
    0, 0, 0, 0, 0, 0, 0, 1, 2,
    0, 0, 0, 0, 0, 0, 0, 1, 2,
    0, 1, 2, 0, 1, 2, 0, 2, 2,
    # Normal (activity = 1)
    0, 1, 2, 1, 1, 2, 2, 2, 3,
    0, 1, 2, 1, 2, 2, 2, 2, 3,
    0, 2, 3, 1, 3, 3, 2, 3, 3,
    # Agresif (activity = 2)
    1, 2, 2, 2, 2, 2, 2, 3, 3,
    1, 2, 3, 2, 3, 3, 3, 3, 3,
    1, 3, 3, 2, 3, 3, 3, 3, 3,
)


class ThreatEffect:
    """What one Tingkat Ancaman set does in the game."""

    def __init__(self, name: str, action_chance: float, near_node_chance: float, roll_interval: float, max_ambush_rolls: int):
        self.name = name
        self.action_chance = float(action_chance)
        self.near_node_chance = float(near_node_chance)
        self.roll_interval = float(roll_interval)
        self.max_ambush_rolls = int(max_ambush_rolls)


class FuzzySet:
    """Trapezoid membership function (a, b, c, d); triangle when b == c."""

    def __init__(self, name: str, a: float, b: float, c: float, d: float):
        self.name = name
        self.a = float(a)
        self.b = float(b)
        self.c = float(c)
        self.d = float(d)

    @classmethod
    def triangle(cls, name: str, a: float, peak: float, d: float) -> "FuzzySet":
        return cls(name, a, peak, peak, d)

    @classmethod
    def trapezoid(cls, name: str, a: float, b: float, c: float, d: float) -> "FuzzySet":
        return cls(name, a, b, c, d)

    def membership(self, x: float) -> float:
        if x < self.a or x > self.d:
            return 0.0
        if self.b <= x <= self.c:
            return 1.0
        if x < self.b:
            return 1.0 if (self.b - self.a) <= 0.0 else (x - self.a) / (self.b - self.a)
        return 1.0 if (self.d - self.c) <= 0.0 else (self.d - x) / (self.d - self.c)

    def membership_vec(self, xs: np.ndarray) -> np.ndarray:
        y = np.zeros_like(xs, dtype=np.float64)
        y[(xs >= self.b) & (xs <= self.c)] = 1.0
        if self.b > self.a:
            m = (xs >= self.a) & (xs < self.b)
            y[m] = (xs[m] - self.a) / (self.b - self.a)
        if self.d > self.c:
            m = (xs > self.c) & (xs <= self.d)
            y[m] = (self.d - xs[m]) / (self.d - self.c)
        return y


class FuzzyVariable:
    def __init__(self, name: str, vmin: float, vmax: float):
        self.name = name
        self.min = float(vmin)
        self.max = float(vmax)
        self.sets: list[FuzzySet] = []
        self._by_name: dict[str, FuzzySet] = {}

    def add(self, s: FuzzySet) -> "FuzzyVariable":
        self.sets.append(s)
        self._by_name[s.name] = s
        return self

    def get(self, set_name: str) -> FuzzySet:
        return self._by_name[set_name]

    def fuzzify(self, x: float) -> list[float]:
        xc = max(self.min, min(self.max, float(x)))
        return [s.membership(xc) for s in self.sets]


class FuzzyRule:
    def __init__(self, consequent: FuzzySet, *antecedents: FuzzySet):
        self.consequent = consequent
        self.antecedents = antecedents
        self.strength = 0.0
        self.crisp_output = 0.0


class FuzzyInferenceSystem:
    """Fuzzy inference system supporting Mamdani, Sugeno (orde-0), and Tsukamoto."""

    def __init__(
        self,
        output: FuzzyVariable,
        *inputs: FuzzyVariable,
        method: str = "Mamdani",
        sugeno_constants: tuple[float, ...] = (15.0, 42.0, 66.0, 87.0),
        resolution: int = 201,
    ):
        if method not in FUZZY_METHODS:
            raise ValueError(f"Unknown fuzzy method: {method}")
        self.output = output
        self.inputs = inputs
        self.method = method
        self.sugeno_constants = list(sugeno_constants)
        self.resolution = resolution
        self.rules: list[FuzzyRule] = []

        self._y = np.linspace(output.min, output.max, resolution)
        self._out_sets = output.sets
        self._out_names = [s.name for s in output.sets]
        self._out_mat = np.stack([s.membership_vec(self._y) for s in output.sets], axis=0)
        self._rule_ant_idx: list[tuple[int, ...]] = []
        self._rule_out_idx: list[int] = []
        self.last_aggregate: np.ndarray | None = None

    def add_rule(self, rule: FuzzyRule) -> None:
        if len(rule.antecedents) != len(self.inputs):
            raise ValueError("A rule needs one set per input.")
        self.rules.append(rule)
        ant_idx = tuple(self.inputs[i].sets.index(rule.antecedents[i]) for i in range(len(self.inputs)))
        self._rule_ant_idx.append(ant_idx)
        self._rule_out_idx.append(self._out_names.index(rule.consequent.name))

    def compute_strengths(self, *crisp: float) -> None:
        fuzzified = [self.inputs[i].fuzzify(crisp[i]) for i in range(len(self.inputs))]
        for r, ant_idx in zip(self.rules, self._rule_ant_idx):
            s = 1.0
            for i, si in enumerate(ant_idx):
                m = fuzzified[i][si]
                if m < s:
                    s = m
                if s <= 0.0:
                    break
            r.strength = s

    def evaluate(self, *crisp: float) -> float:
        self.compute_strengths(*crisp)
        if self.method == "Sugeno":
            self.last_aggregate = None
            return self._weighted_average_sugeno()
        if self.method == "Tsukamoto":
            self.last_aggregate = None
            return self._weighted_average_tsukamoto()
        return self._centroid()

    def _weighted_average_sugeno(self) -> float:
        num = 0.0
        den = 0.0
        consts = self.sugeno_constants
        for r, oi in zip(self.rules, self._rule_out_idx):
            s = r.strength
            if s <= 0.0:
                continue
            z = consts[oi] if oi < len(consts) else self.output.min
            r.crisp_output = z
            num += s * z
            den += s
        return num / den if den > 0.0 else self.output.min

    def _weighted_average_tsukamoto(self) -> float:
        num = 0.0
        den = 0.0
        out_sets = self._out_sets
        for r, oi in zip(self.rules, self._rule_out_idx):
            s = r.strength
            if s <= 0.0:
                continue
            o = out_sets[oi]
            z = (o.d - s * (o.d - o.c)) if oi == 0 else (o.a + s * (o.b - o.a))
            r.crisp_output = z
            num += s * z
            den += s
        return num / den if den > 0.0 else self.output.min

    def _centroid(self) -> float:
        out_strength = [0.0] * len(self._out_names)
        for r, oi in zip(self.rules, self._rule_out_idx):
            s = r.strength
            if s > out_strength[oi]:
                out_strength[oi] = s

        agg = np.zeros(self.resolution, dtype=np.float64)
        for oi, st in enumerate(out_strength):
            if st > 0.0:
                agg = np.maximum(agg, np.minimum(st, self._out_mat[oi]))
        self.last_aggregate = agg
        den = float(agg.sum())
        if den <= 0.0:
            return self.output.min
        return float((self._y * agg).sum() / den)


def build_director_fis(method: str = "Mamdani") -> tuple[FuzzyInferenceSystem, tuple[FuzzyVariable, ...], FuzzyVariable]:
    """Build the 4-input, 81-rule fuzzy system matching SampleScene.unity Inspector values."""
    in_ratio = (
        FuzzyVariable("Rasio Belakang", 0.0, 1.0)
        .add(FuzzySet.trapezoid("Rendah", 0.0, 0.0, 0.15, 0.35))
        .add(FuzzySet.triangle("Sedang", 0.2, 0.45, 0.7))
        .add(FuzzySet.trapezoid("Tinggi", 0.55, 0.75, 1.0, 1.0))
    )
    in_time = (
        FuzzyVariable("Waktu Sejak Ancaman", 0.0, 120.0)
        .add(FuzzySet.trapezoid("Baru", 0.0, 0.0, 10.0, 15.0))
        .add(FuzzySet.triangle("Sedang", 10.0, 25.0, 40.0))
        .add(FuzzySet.trapezoid("Lama", 25.0, 40.0, 120.0, 120.0))
    )
    in_progress = (
        FuzzyVariable("Kecepatan Progres", 0.0, 7.5)
        .add(FuzzySet.trapezoid("Lambat", 0.0, 0.0, 2.5, 3.5))
        .add(FuzzySet.triangle("Sedang", 2.5, 3.5, 4.5))
        .add(FuzzySet.trapezoid("Cepat", 3.5, 5.5, 7.5, 7.5))
    )
    in_activity = (
        FuzzyVariable("Aktivitas Gerak", 0.0, 1.0)
        .add(FuzzySet.trapezoid("Pasif", 0.0, 0.0, 0.15, 0.4))
        .add(FuzzySet.triangle("Normal", 0.25, 0.5, 0.75))
        .add(FuzzySet.trapezoid("Agresif", 0.6, 0.85, 1.0, 1.0))
    )
    out_threat = (
        FuzzyVariable("Tingkat Ancaman", 0.0, 100.0)
        .add(FuzzySet.trapezoid("Rendah", 0.0, 0.0, 15.0, 35.0))
        .add(FuzzySet.triangle("Sedang", 20.0, 45.0, 65.0))
        .add(FuzzySet.triangle("Tinggi", 50.0, 70.0, 85.0))
        .add(FuzzySet.trapezoid("Sangat Tinggi", 75.0, 90.0, 100.0, 100.0))
    )

    fis = FuzzyInferenceSystem(
        out_threat,
        in_ratio,
        in_time,
        in_progress,
        in_activity,
        method=method,
        sugeno_constants=(15.0, 42.0, 66.0, 87.0),
    )

    lmh = ("Rendah", "Sedang", "Tinggi")
    speed_sets = ("Lambat", "Sedang", "Cepat")
    time_sets = ("Baru", "Sedang", "Lama")
    activity_sets = ("Pasif", "Normal", "Agresif")
    for a in range(3):
        for p in range(3):
            for r in range(3):
                for t in range(3):
                    lvl = DEFAULT_RULE_TABLE[a * 27 + p * 9 + r * 3 + t]
                    fis.add_rule(
                        FuzzyRule(
                            out_threat.get(THREAT_LEVEL_NAMES[lvl]),
                            in_ratio.get(lmh[r]),
                            in_time.get(time_sets[t]),
                            in_progress.get(speed_sets[p]),
                            in_activity.get(activity_sets[a]),
                        )
                    )
    return fis, (in_ratio, in_time, in_progress, in_activity), out_threat


class FuzzyDirector:
    """Port of FuzzyDirector.cs (e3d9d51) using exact SampleScene.unity Inspector parameters."""

    def __init__(self, method: str = "Mamdani", seed: int = 42):
        self.method = method
        self.rng = random.Random(seed + 2000003)
        self.fis, self.input_vars, self.out_threat = build_director_fis(method=method)

        # SampleScene.unity Inspector values
        self.window_seconds = 8.0
        self.samples_per_second = 10
        self.backward_dot = -0.3
        self.min_move_speed = 4.0

        self.start_timer_on_first_encounter = True
        self.progress_window_seconds = 10.0
        self.speed_max = 7.5
        self.activity_window_seconds = 10.0
        self.evaluate_interval = 0.5

        self.effects = [
            ThreatEffect("Rendah", 0.0, 70.0, 1.0, 10),
            ThreatEffect("Sedang", 10.0, 70.0, 1.0, 10),
            ThreatEffect("Tinggi", 60.0, 80.0, 1.0, 10),
            ThreatEffect("Sangat Tinggi", 90.0, 90.0, 1.0, 10),
        ]

        self.cue_lead_time = 2.0
        self.ambush_cooldown = 10.0
        self.min_ahead_distance = 8.0
        self.max_ahead_distance = 15.0
        self.min_path_to_player = 6.0
        self.route_lookahead = 5.0

        # Runtime state
        self.n_samples = max(1, round(self.window_seconds * self.samples_per_second))
        self.samples = [False] * self.n_samples
        self.sample_index = 0
        self.sample_count = 0

        self.n_activity = max(1, round(self.activity_window_seconds * self.samples_per_second))
        self.activity_samples = [0.0] * self.n_activity
        self.activity_index = 0
        self.activity_count = 0

        self.sample_timer = 0.0
        self.eval_timer = 0.0
        self.roll_timer = 0.0
        self.ambush_rolls_used = [0, 0, 0, 0]
        self.last_threat_stamp = -1.0
        self.last_ambush_time = -999.0

        self.pending = False
        self.pending_spot: tuple[float, float] = (0.0, 0.0)
        self.pending_time = 0.0

        self.route_samples: list[tuple[float, float]] = []

        self.backward_ratio = 0.0
        self.activity = 0.5
        self.time_since_threat = 0.0
        self.waiting_for_first_encounter = True
        self.progress_speed = 0.0
        self.route_length = -1.0
        self.threat = 0.0
        self.current = ThreatEffect("Campuran", 0.0, 0.0, 1.0, 10)

        self.cue_count = 0
        self.ambush_count = 0
        self.last_cue_pos: tuple[float, float] | None = None
        self.last_cue_at = -999.0

        self.eval_time_us_sum = 0.0
        self.eval_count = 0

    def step(self, env, dt: float) -> None:
        if self.pending and env.t >= self.pending_time:
            self._finish_action(env)

        self._sample_backward(env.player, dt)
        self.eval_timer -= dt
        if self.eval_timer <= 0.0:
            self.eval_timer = self.evaluate_interval
            self._evaluate(env)
            if not self.waiting_for_first_encounter:
                self._act(env)

    def _sample_backward(self, player, dt: float) -> None:
        self.sample_timer -= dt
        if self.sample_timer > 0.0:
            return
        self.sample_timer = 1.0 / max(1, self.samples_per_second)

        backward = False
        vr, vc = player.vr, player.vc
        speed = math.hypot(vr, vc)
        # Epsilon guard so walk_speed == 4.0 does not falsely exceed min_move_speed=4.0
        above_min = speed > self.min_move_speed + 1e-6
        if above_min:
            fr = math.sin(player.yaw)
            fc = math.cos(player.yaw)
            dot = (fr * vr + fc * vc) / speed
            backward = dot < self.backward_dot

        act = 0.0 if not above_min else (1.0 if player.is_running else 0.5)
        self.activity_samples[self.activity_index] = act
        self.activity_index = (self.activity_index + 1) % self.n_activity
        if self.activity_count < self.n_activity:
            self.activity_count += 1
        self.activity = (
            sum(self.activity_samples[: self.activity_count]) / self.activity_count
            if self.activity_count > 0
            else 0.5
        )

        self.samples[self.sample_index] = backward
        self.sample_index = (self.sample_index + 1) % self.n_samples
        if self.sample_count < self.n_samples:
            self.sample_count += 1
        n_true = sum(1 for x in self.samples[: self.sample_count] if x)
        self.backward_ratio = n_true / self.n_samples

    def _update_progress_speed(self, env) -> None:
        r_len = env.maze.dist_to_exit_at(env.player.r, env.player.c)
        if r_len < 0:
            return
        self.route_length = float(r_len)
        self.route_samples.append((env.t, self.route_length))
        while len(self.route_samples) > 2 and self.route_samples[1][0] <= env.t - self.progress_window_seconds:
            self.route_samples.pop(0)
        oldest_t, oldest_len = self.route_samples[0]
        dt_win = env.t - oldest_t
        self.progress_speed = (oldest_len - self.route_length) / dt_win if dt_win >= 2.0 else 0.0

    def _evaluate(self, env) -> None:
        last = max(m.last_saw_player_time for m in env.monsters)
        met = any(m.has_seen_player for m in env.monsters)
        self.waiting_for_first_encounter = self.start_timer_on_first_encounter and not met
        self.time_since_threat = 0.0 if self.waiting_for_first_encounter else env.t - last

        if last != self.last_threat_stamp:
            self.last_threat_stamp = last
            self.ambush_rolls_used = [0, 0, 0, 0]

        self._update_progress_speed(env)
        clamped_speed = max(0.0, min(self.speed_max, self.progress_speed))

        t0 = time.perf_counter_ns()
        self.threat = self.fis.evaluate(self.backward_ratio, self.time_since_threat, clamped_speed, self.activity)
        self.eval_time_us_sum += (time.perf_counter_ns() - t0) / 1000.0
        self.eval_count += 1

        self.current = self.mix_effects(self.threat)
        node = 0.0 if self.waiting_for_first_encounter else self.current.near_node_chance / 100.0
        for m in env.monsters:
            m.near_player_node_chance = node

    def dominant_level(self, threat: float) -> int:
        best = 0
        best_mu = -1.0
        for k, s in enumerate(self.out_threat.sets):
            mu = s.membership(threat)
            if mu > best_mu:
                best_mu = mu
                best = k
        return best

    def mix_effects(self, threat: float) -> ThreatEffect:
        total_w = 0.0
        action = 0.0
        node = 0.0
        interval = 0.0
        for k, s in enumerate(self.out_threat.sets):
            w = s.membership(threat)
            if w <= 0.0:
                continue
            ef = self.effects[k]
            total_w += w
            action += w * ef.action_chance
            node += w * ef.near_node_chance
            interval += w * ef.roll_interval
        if total_w <= 0.0:
            e0 = self.effects[0]
            return ThreatEffect("Campuran", e0.action_chance, e0.near_node_chance, e0.roll_interval, e0.max_ambush_rolls)
        dom = self.dominant_level(threat)
        return ThreatEffect(
            "Campuran",
            action / total_w,
            node / total_w,
            interval / total_w,
            self.effects[dom].max_ambush_rolls,
        )

    def _act(self, env) -> None:
        if self.pending:
            return
        e = self.current
        self.roll_timer -= self.evaluate_interval
        if self.roll_timer > 0.0:
            return
        self.roll_timer = e.roll_interval

        level = self.dominant_level(self.threat)
        if (
            e.action_chance <= 0.0
            or self.ambush_rolls_used[level] >= self.effects[level].max_ambush_rolls
            or env.t - self.last_ambush_time < self.ambush_cooldown
        ):
            return

        self.ambush_rolls_used[level] += 1
        if self.rng.random() * 100.0 < e.action_chance:
            self._start_action(env)

    def _pick_ambush_monster(self, env):
        best = None
        best_d2 = -1.0
        for m in env.monsters:
            if m.state in ("Frozen", "Chase"):
                continue
            dr = m.r - env.player.r
            dc = m.c - env.player.c
            d2 = dr * dr + dc * dc
            if d2 > best_d2:
                best_d2 = d2
                best = m
        return best

    def _route_candidates(self, env, require_heading: bool) -> list[tuple[float, float]]:
        pr, pc = env.player.r, env.player.c
        route = env.maze.trace_route_to_exit(pr, pc, max_steps=40)
        if len(route) < 2:
            return []

        if require_heading:
            speed = math.hypot(env.player.vr, env.player.vc)
            if speed > self.min_move_speed + 1e-6:
                la_idx = min(int(self.route_lookahead), len(route) - 1)
                tr, tc = route[la_idx]
                to_r, to_c = tr - route[0][0], tc - route[0][1]
                norm = math.hypot(to_r, to_c)
                if norm > 0.01 and (to_r * env.player.vr + to_c * env.player.vc) <= 0.0:
                    return []

        d_min = int(self.min_ahead_distance)
        d_max = int(self.max_ahead_distance)
        return [(rr + 0.5, cc + 0.5) for rr, cc in route[d_min : d_max + 1]]

    def _is_valid_spawn(self, env, sr: float, sc: float) -> bool:
        if env.player.camera_can_see(env.maze, sr, sc):
            return False
        if env.player.flashlight.is_illuminating(
            env.maze, env.player.r, env.player.c, env.player.yaw, sr, sc
        ):
            return False
        p_dist = env.get_player_bfs_dist(int(sr), int(sc))
        if p_dist < 0:
            return False
        return float(p_dist) >= self.min_path_to_player

    def _start_action(self, env) -> None:
        monster = self._pick_ambush_monster(env)
        if monster is None:
            return
        spots = self._route_candidates(env, require_heading=True)
        if not spots:
            return
        self.rng.shuffle(spots)
        for sr, sc in spots:
            if not self._is_valid_spawn(env, sr, sc):
                continue
            self.cue_count += 1
            self.last_cue_pos = (sr, sc)
            self.last_cue_at = env.t
            self.pending = True
            self.pending_spot = (sr, sc)
            self.pending_time = env.t + self.cue_lead_time
            if self.cue_lead_time <= 0.0:
                self._finish_action(env)
            return

    def _finish_action(self, env) -> None:
        self.pending = False
        monster = self._pick_ambush_monster(env)
        if monster is None:
            return
        spot = self.pending_spot
        if not self._is_valid_spawn(env, spot[0], spot[1]):
            spots = self._route_candidates(env, require_heading=False)
            spots.sort(key=lambda a: (a[0] - spot[0]) ** 2 + (a[1] - spot[1]) ** 2)
            found = None
            for cand in spots:
                if self._is_valid_spawn(env, cand[0], cand[1]):
                    found = cand
                    break
            if found is None:
                return
            spot = found

        if monster.ambush(spot[0], spot[1], env.player, env.t):
            self.last_ambush_time = env.t
            self.ambush_count += 1
            env.ambush_events.append((env.t, monster.name, spot[0], spot[1]))
