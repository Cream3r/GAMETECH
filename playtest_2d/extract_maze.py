"""Extract SampleScene.unity maze geometry into a 1m/cell 2D array (maze_data.json)."""

import collections
import json
import pathlib
import re
import subprocess

BRANCH_SCENE = "origin/Untuk-FP-KK-Zain-jangan-di-merge:Assets/Scenes/SampleScene.unity"
X0, X1 = -56, 44  # inclusive -> 101 cols (1.0 m/cell)
Z0, Z1 = -4, 128  # inclusive -> 133 rows (1.0 m/cell)
W = X1 - X0 + 1
H = Z1 - Z0 + 1


def quat_rot(q, v):
    qx, qy, qz, qw = q
    vx, vy, vz = v
    tx = 2.0 * (qy * vz - qz * vy)
    ty = 2.0 * (qz * vx - qx * vz)
    tz = 2.0 * (qx * vy - qy * vx)
    return (
        vx + qw * tx + (qy * tz - qz * ty),
        vy + qw * ty + (qz * tx - qx * tz),
        vz + qw * tz + (qx * ty - qy * tx),
    )


def parse_vec3(doc, key, default=(0.0, 0.0, 0.0)):
    m = re.search(rf"{key}:\s*\{{x:\s*([^,]+),\s*y:\s*([^,]+),\s*z:\s*([^}}]+)\}}", doc)
    return tuple(map(float, m.groups())) if m else default


def parse_quat(doc, key):
    m = re.search(
        rf"{key}:\s*\{{x:\s*([^,]+),\s*y:\s*([^,]+),\s*z:\s*([^,]+),\s*w:\s*([^}}]+)\}}",
        doc,
    )
    return tuple(map(float, m.groups())) if m else (0.0, 0.0, 0.0, 1.0)


def parse_scene(txt):
    by_id = {}
    for d in txt.split("--- !u!")[1:]:
        m = re.match(r"(\d+)\s+&(\d+)", d)
        if m:
            by_id[m.group(2)] = (m.group(1), d)
    return by_id


def transform_points(by_id, tid, pts):
    cur = tid
    for _ in range(25):
        if cur not in by_id:
            break
        d = by_id[cur][1]
        pos = parse_vec3(d, "m_LocalPosition")
        rot = parse_quat(d, "m_LocalRotation")
        scl = parse_vec3(d, "m_LocalScale", (1.0, 1.0, 1.0))
        npts = []
        for x, y, z in pts:
            rx, ry, rz = quat_rot(rot, (x * scl[0], y * scl[1], z * scl[2]))
            npts.append((rx + pos[0], ry + pos[1], rz + pos[2]))
        pts = npts
        p = re.search(r"m_Father:\s*\{fileID:\s*(\d+)\}", d)
        if not p or p.group(1) == "0":
            break
        cur = p.group(1)
    return pts


def world_aabb(by_id, tid, center=(0.0, 0.0, 0.0), size=(1.0, 1.0, 1.0)):
    cx, cy, cz = center
    sx, sy, sz = size
    pts = [
        (cx + dx * sx * 0.5, cy + dy * sy * 0.5, cz + dz * sz * 0.5)
        for dx in (-1, 1)
        for dy in (-1, 1)
        for dz in (-1, 1)
    ]
    wpts = transform_points(by_id, tid, pts)
    xs = [p[0] for p in wpts]
    zs = [p[2] for p in wpts]
    return min(xs), max(xs), min(zs), max(zs)


def go_transform_id(by_id, go_id):
    if go_id not in by_id:
        return None
    for cid in re.findall(r"component:\s*\{fileID:\s*(\d+)\}", by_id[go_id][1]):
        if cid in by_id and by_id[cid][0] == "4":
            return cid
    return None


def world_to_cell(x, z):
    c = max(0, min(W - 1, int(x - X0)))
    r = max(0, min(H - 1, int(z - Z0)))
    return r, c


def main():
    txt = subprocess.check_output(
        ["git", "show", BRANCH_SCENE], text=True, encoding="utf-8", errors="replace"
    )
    by_id = parse_scene(txt)

    wall_boxes = []
    waypoints_raw = []
    finish_box = None
    entities = {}

    # 1. BoxColliders (143 maze walls) + Finish + Named GOs (Waypoints, Planes)
    for fid, (cid, doc) in by_id.items():
        if cid == "65":  # BoxCollider
            gm = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", doc)
            if not gm or gm.group(1) not in by_id:
                continue
            go_id = gm.group(1)
            nm_m = re.search(r"m_Name:\s*(.+)", by_id[go_id][1])
            nm = nm_m.group(1).strip() if nm_m else ""
            if nm in ("Kertas", "Kertas (1)"):
                continue
            tid = go_transform_id(by_id, go_id)
            if not tid:
                continue
            bsize = parse_vec3(doc, "m_Size", (1.0, 1.0, 1.0))
            bcenter = parse_vec3(doc, "m_Center", (0.0, 0.0, 0.0))
            box = world_aabb(by_id, tid, bcenter, bsize)
            if nm == "Finish":
                finish_box = box
            else:
                wall_boxes.append(box)
        elif cid == "1":  # GameObject
            nm_m = re.search(r"m_Name:\s*(.+)", doc)
            if not nm_m:
                continue
            nm = nm_m.group(1).strip()
            if re.match(r"^WP_\d+$", nm):
                tid = go_transform_id(by_id, fid)
                if tid:
                    wp = transform_points(by_id, tid, [(0.0, 0.0, 0.0)])[0]
                    waypoints_raw.append((nm, wp[0], wp[2]))
            elif nm in ("Plane", "Plane (1)", "Plane (2)", "Plane (3)", "Plane (4)"):
                tid = go_transform_id(by_id, fid)
                if tid:
                    # Unity Plane mesh is 10x10 in local XZ, give 1.0m thickness in local Y
                    wall_boxes.append(world_aabb(by_id, tid, (0.0, 0.0, 0.0), (10.0, 1.0, 10.0)))

    # 2. PrefabInstances: Monster 1, Monster 2, Player, and entrance corridor Walls
    for fid, (cid, doc) in by_id.items():
        if cid != "1001":
            continue
        nm_m = re.search(r"propertyPath:\s*m_Name\s*\n\s*value:\s*(.+)", doc)
        if not nm_m:
            continue
        nm = nm_m.group(1).strip()
        pos_map = {
            k: float(v)
            for k, v in re.findall(
                r"propertyPath:\s*m_LocalPosition\.([xyz])\s*\n\s*value:\s*([^\n]+)", doc
            )
        }
        rot_map = {
            k: float(v)
            for k, v in re.findall(
                r"propertyPath:\s*m_LocalRotation\.([xyzw])\s*\n\s*value:\s*([^\n]+)", doc
            )
        }
        if nm in ("Monster 1", "Monster 2", "Player"):
            entities[nm] = (pos_map.get("x", 0.0), pos_map.get("z", 0.0))
        elif nm in ("Wall", "Wall (1)"):
            # Wall.prefab default scale is (30, 10, 1), size (1, 1, 1)
            px, pz = pos_map.get("x", 0.0), pos_map.get("z", 0.0)
            q = (
                rot_map.get("x", 0.0),
                rot_map.get("y", 0.0),
                rot_map.get("z", 0.0),
                rot_map.get("w", 1.0),
            )
            pts = [
                (dx * 15.0, dy * 5.0, dz * 0.5)
                for dx in (-1, 1)
                for dy in (-1, 1)
                for dz in (-1, 1)
            ]
            wpts = [quat_rot(q, p) for p in pts]
            xs = [p[0] + px for p in wpts]
            zs = [p[2] + pz for p in wpts]
            wall_boxes.append((min(xs), max(xs), min(zs), max(zs)))

    # 3. Rasterize wall AABBs onto 1.0m grid (0=floor, 1=wall, 2=exit)
    grid = [[0] * W for _ in range(H)]
    margin = 0.15  # keeps 1.0m aligned walls 1-cell thick and prevents 0.5m walls from leaking
    for x0, x1, z0, z1 in wall_boxes:
        c0 = max(0, int(x0 - X0) - 1)
        c1 = min(W - 1, int(x1 - X0) + 1)
        r0 = max(0, int(z0 - Z0) - 1)
        r1 = min(H - 1, int(z1 - Z0) + 1)
        for r in range(r0, r1 + 1):
            cz0 = Z0 + r + margin
            cz1 = Z0 + r + 1.0 - margin
            if z1 < cz0 or z0 > cz1:
                continue
            for c in range(c0, c1 + 1):
                cx0 = X0 + c + margin
                cx1 = X0 + c + 1.0 - margin
                if x1 >= cx0 and x0 <= cx1:
                    grid[r][c] = 1

    # Seal outer 1-cell border
    for c in range(W):
        grid[0][c] = 1
        grid[H - 1][c] = 1
    for r in range(H):
        grid[r][0] = 1
        grid[r][W - 1] = 1

    # Mark exit cells from Finish zone (z in [125, 127], x in finish_box)
    fx0, fx1, fz0, fz1 = finish_box
    exit_cells = []
    for r in range(H - 5, H - 1):
        cz = Z0 + r + 0.5
        if cz < fz0 - 2.0 or cz > fz1:
            continue
        for c in range(1, W - 1):
            cx = X0 + c + 0.5
            if fx0 <= cx <= fx1 and grid[r][c] == 0:
                grid[r][c] = 2
                exit_cells.append([r, c])

    def snap_walkable(r, c):
        if grid[r][c] != 1:
            return r, c
        for dr, dc in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nr, nc = r + dr, c + dc
            if 0 <= nr < H and 0 <= nc < W and grid[nr][nc] != 1:
                return nr, nc
        return None

    start = snap_walkable(*world_to_cell(*entities["Player"]))
    m1 = snap_walkable(*world_to_cell(*entities["Monster 1"]))
    m2 = snap_walkable(*world_to_cell(*entities["Monster 2"]))
    assert start is not None and m1 is not None and m2 is not None, "Invalid spawn cell"
    assert exit_cells, "No exit cells placed"

    # 4. BFS connectivity from start
    dist = {start: 0}
    q = collections.deque([start])
    while q:
        r, c = q.popleft()
        for dr, dc in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nr, nc = r + dr, c + dc
            if 0 <= nr < H and 0 <= nc < W and grid[nr][nc] != 1 and (nr, nc) not in dist:
                dist[(nr, nc)] = dist[(r, c)] + 1
                q.append((nr, nc))

    exit_dists = [dist[tuple(ec)] for ec in exit_cells if tuple(ec) in dist]
    assert exit_dists, "Exit is not reachable from player start!"
    assert m1 in dist and m2 in dist, "Monsters not reachable from player start!"

    waypoints = []
    for nm, wx, wz in sorted(waypoints_raw):
        cell = snap_walkable(*world_to_cell(wx, wz))
        if cell is not None and cell in dist:
            waypoints.append({"name": nm, "r": cell[0], "c": cell[1]})

    out = {
        "bounds": {"x0": X0, "x1": X1, "z0": Z0, "z1": Z1, "rows": H, "cols": W, "cell_size_m": 1.0},
        "grid": grid,
        "player_start": list(start),
        "exit_cells": exit_cells,
        "monsters": [
            {"name": "Monster 1", "r": m1[0], "c": m1[1]},
            {"name": "Monster 2", "r": m2[0], "c": m2[1]},
        ],
        "waypoints": waypoints,
        "stats": {
            "wall_boxes_parsed": len(wall_boxes),
            "reachable_cells": len(dist),
            "shortest_path_start_to_exit_m": min(exit_dists),
            "reachable_waypoints": len(waypoints),
            "total_waypoints": len(waypoints_raw),
        },
    }

    out_path = pathlib.Path(__file__).resolve().parent / "maze_data.json"
    out_path.write_text(json.dumps(out), encoding="utf-8")
    print(f"Saved {out_path}")
    print(json.dumps(out["stats"], indent=2))


if __name__ == "__main__":
    main()
