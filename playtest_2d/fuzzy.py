"""Exact 1:1 port of Assets/Scripts/Fuzzy/FuzzyLogic.cs and FuzzyDirector.cs."""

import math
import numpy as np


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


class MamdaniSystem:
    """Mamdani inference: min-AND, min-implication, max-aggregation, 201-pt centroid."""

    def __init__(self, output: FuzzyVariable, *inputs: FuzzyVariable, resolution: int = 201):
        self.output = output
        self.inputs = inputs
        self.resolution = resolution
        self.rules: list[FuzzyRule] = []
        self._y = np.linspace(output.min, output.max, resolution)
        self._out_vecs = {s.name: s.membership_vec(self._y) for s in output.sets}
        self._rule_out_idx: list[int] = []
        self._out_names = [s.name for s in output.sets]
        self._out_mat = np.stack([self._out_vecs[n] for n in self._out_names], axis=0)
        self.last_aggregate = np.zeros(resolution, dtype=np.float64)

    def add_rule(self, rule: FuzzyRule) -> None:
        if len(rule.antecedents) != len(self.inputs):
            raise ValueError("A rule needs one set per input.")
        self.rules.append(rule)
        self._rule_out_idx.append(self._out_names.index(rule.consequent.name))

    def evaluate(self, *crisp: float) -> float:
        clamped = [
            max(self.inputs[i].min, min(self.inputs[i].max, float(crisp[i])))
            for i in range(len(self.inputs))
        ]
        # Aggregate max strength per output linguistic set (equivalent to max over clipped sets)
        out_strength = [0.0] * len(self._out_names)
        for idx, r in enumerate(self.rules):
            s = 1.0
            for i in range(len(self.inputs)):
                m = r.antecedents[i].membership(clamped[i])
                if m < s:
                    s = m
                if s <= 0.0:
                    break
            r.strength = s
            if s > 0.0:
                oi = self._rule_out_idx[idx]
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


def build_director_fis() -> tuple[MamdaniSystem, FuzzyVariable, FuzzyVariable, FuzzyVariable, FuzzyVariable]:
    in_ratio = (
        FuzzyVariable("Rasio Belakang", 0.0, 1.0)
        .add(FuzzySet.trapezoid("Rendah", 0.0, 0.0, 0.15, 0.35))
        .add(FuzzySet.triangle("Sedang", 0.2, 0.45, 0.7))
        .add(FuzzySet.trapezoid("Tinggi", 0.55, 0.75, 1.0, 1.0))
    )
    in_time = (
        FuzzyVariable("Waktu Sejak Ancaman", 0.0, 120.0)
        .add(FuzzySet.trapezoid("Baru", 0.0, 0.0, 10.0, 25.0))
        .add(FuzzySet.triangle("Sedang", 15.0, 35.0, 55.0))
        .add(FuzzySet.trapezoid("Lama", 45.0, 70.0, 120.0, 120.0))
    )
    in_progress = (
        FuzzyVariable("Progres", 0.0, 1.0)
        .add(FuzzySet.trapezoid("Rendah", 0.0, 0.0, 0.1, 0.3))
        .add(FuzzySet.triangle("Sedang", 0.15, 0.4, 0.65))
        .add(FuzzySet.trapezoid("Tinggi", 0.5, 0.75, 1.0, 1.0))
    )
    out_threat = (
        FuzzyVariable("Tingkat Ancaman", 0.0, 100.0)
        .add(FuzzySet.trapezoid("Rendah", 0.0, 0.0, 15.0, 35.0))
        .add(FuzzySet.triangle("Sedang", 20.0, 45.0, 65.0))
        .add(FuzzySet.triangle("Tinggi", 50.0, 70.0, 85.0))
        .add(FuzzySet.trapezoid("Sangat Tinggi", 75.0, 90.0, 100.0, 100.0))
    )

    fis = MamdaniSystem(out_threat, in_ratio, in_time, in_progress)
    # table[progres][rasio][waktu]
    table = [
        [
            ["Rendah", "Rendah", "Sedang"],
            ["Rendah", "Sedang", "Tinggi"],
            ["Sedang", "Tinggi", "Sangat Tinggi"],
        ],
        [
            ["Rendah", "Sedang", "Tinggi"],
            ["Rendah", "Sedang", "Tinggi"],
            ["Sedang", "Tinggi", "Sangat Tinggi"],
        ],
        [
            ["Rendah", "Tinggi", "Sangat Tinggi"],
            ["Sedang", "Tinggi", "Sangat Tinggi"],
            ["Sedang", "Sangat Tinggi", "Sangat Tinggi"],
        ],
    ]
    lmh = ["Rendah", "Sedang", "Tinggi"]
    time_sets = ["Baru", "Sedang", "Lama"]
    for p in range(3):
        for r in range(3):
            for t in range(3):
                fis.add_rule(
                    FuzzyRule(
                        out_threat.get(table[p][r][t]),
                        in_ratio.get(lmh[r]),
                        in_time.get(time_sets[t]),
                        in_progress.get(lmh[p]),
                    )
                )
    return fis, in_ratio, in_time, in_progress, out_threat


class FuzzyDirector:
    """Port of FuzzyDirector.cs using exact SampleScene.unity Inspector parameters."""

    def __init__(self):
        self.fis, self.in_ratio, self.in_time, self.in_progress, self.out_threat = build_director_fis()

        # SampleScene.unity Inspector values
        self.window_seconds = 8.0
        self.samples_per_second = 10
        self.backward_dot = -0.3
        self.min_move_speed = 0.5
        self.progress_full_lead = 15.0
        self.evaluate_interval = 0.5

        self.cue_threshold = 40.0
        self.ambush_threshold = 60.0
        self.cue_cooldown = 12.0
        self.ambush_check_interval = 1.0
        self.ambush_chance_scale = 1.0
        self.ambush_cooldown = 10.0

        self.min_ahead_distance = 8.0
        self.max_ahead_distance = 15.0
        self.min_path_to_player = 6.0
        self.route_lookahead = 5.0

        # Runtime
        self.n_samples = max(1, round(self.window_seconds * self.samples_per_second))
        self.samples = [False] * self.n_samples
        self.sample_index = 0
        self.sample_count = 0
        self.sample_timer = 0.0
        self.eval_timer = 0.0
        self.ambush_timer = 0.0
        self.last_cue_time = -999.0
        self.last_ambush_time = -999.0

        self.backward_ratio = 0.0
        self.time_since_threat = 0.0
        self.lead = 0.0
        self.progress = 0.0
        self.threat = 0.0

        self.cue_count = 0
        self.ambush_count = 0
        self.last_cue_pos: tuple[float, float] | None = None
        self.last_cue_at = -999.0

    def step(self, env, dt: float) -> None:
        self._sample_backward(env.player, dt)
        self.eval_timer -= dt
        if self.eval_timer <= 0.0:
            self.eval_timer = self.evaluate_interval
            self._evaluate(env)
            self._act(env)

    def _sample_backward(self, player, dt: float) -> None:
        self.sample_timer -= dt
        if self.sample_timer > 0.0:
            return
        self.sample_timer = 1.0 / max(1, self.samples_per_second)

        backward = False
        vr, vc = player.vr, player.vc
        speed = math.hypot(vr, vc)
        if speed > self.min_move_speed:
            fr = math.sin(player.yaw)
            fc = math.cos(player.yaw)
            dot = (fr * vr + fc * vc) / speed
            backward = dot < self.backward_dot

        self.samples[self.sample_index] = backward
        self.sample_index = (self.sample_index + 1) % self.n_samples
        if self.sample_count < self.n_samples:
            self.sample_count += 1
        n_true = sum(1 for x in self.samples[: self.sample_count] if x)
        self.backward_ratio = n_true / self.n_samples

    def _evaluate(self, env) -> None:
        last = max(m.last_saw_player_time for m in env.monsters)
        self.time_since_threat = env.t - last

        self.lead = self._compute_lead(env)
        self.progress = max(0.0, min(1.0, self.lead / max(0.01, self.progress_full_lead)))
        self.threat = self.fis.evaluate(self.backward_ratio, self.time_since_threat, self.progress)

    def _compute_lead(self, env) -> float:
        p_len = env.maze.dist_to_exit_at(env.player.r, env.player.c)
        if p_len < 0:
            return -1.0
        best_lead = float("inf")
        for m in env.monsters:
            m_len = env.maze.dist_to_exit_at(m.r, m.c)
            if m_len >= 0:
                diff = float(m_len - p_len)
                if diff < best_lead:
                    best_lead = diff
        return -1.0 if best_lead == float("inf") else best_lead

    def _act(self, env) -> None:
        if self.threat >= self.ambush_threshold:
            if env.t - self.last_ambush_time < self.ambush_cooldown:
                return
            self.ambush_timer -= self.evaluate_interval
            if self.ambush_timer > 0.0:
                return
            self.ambush_timer = self.ambush_check_interval

            chance = (self.threat / 100.0) * self.ambush_chance_scale
            if env.rng.random() < chance:
                self._try_ambush(env)
            return

        self.ambush_timer = 0.0
        if self.threat >= self.cue_threshold and env.t - self.last_cue_time >= self.cue_cooldown:
            self._try_cue(env)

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
            if speed > self.min_move_speed:
                la_idx = min(int(self.route_lookahead), len(route) - 1)
                tr, tc = route[la_idx]
                to_r, to_c = tr - route[0][0], tc - route[0][1]
                norm = math.hypot(to_r, to_c)
                if norm > 0.01:
                    if (to_r * env.player.vr + to_c * env.player.vc) <= 0.0:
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
        # Path distance from candidate to player must be >= min_path_to_player
        p_dist = env.get_player_bfs_dist(int(sr), int(sc))
        if p_dist < 0:
            return False
        return float(p_dist) >= self.min_path_to_player

    def _try_ambush(self, env) -> None:
        monster = self._pick_ambush_monster(env)
        if monster is None:
            return
        spots = self._route_candidates(env, require_heading=True)
        if not spots:
            return
        env.rng.shuffle(spots)
        for sr, sc in spots:
            if not self._is_valid_spawn(env, sr, sc):
                continue
            if monster.ambush(sr, sc, env.player, env.t):
                self.last_ambush_time = env.t
                self.ambush_count += 1
                env.ambush_events.append((env.t, monster.name, sr, sc))
                return

    def _try_cue(self, env) -> None:
        self.last_cue_time = env.t
        spots = self._route_candidates(env, require_heading=False)
        if not spots:
            return
        pos = spots[env.rng.randrange(len(spots))]
        self.cue_count += 1
        self.last_cue_pos = pos
        self.last_cue_at = env.t
