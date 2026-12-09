"""EFT first-person hand alignment, slot partitioning & bind-repair engine for PMX models."""
import json
import math
import os
import shutil
from collections import Counter
from pathlib import Path

import numpy as np

from pmx_reader import read_pmx_full

SCRIPT_DIR = Path(__file__).resolve().parent
REF_JSON_DEFAULT = SCRIPT_DIR / "eft_ref_template.json"
KURO_MATCAP = SCRIPT_DIR / "c_KuroSSR0101_slg_cloth6_matcap.png"
ZUANSHI_MATCAP = SCRIPT_DIR / "c_ClukaySSR0104_slg_zuanshi1_matcap_d.png"

EFT_BODY_UNIT = 0.026485
EFT_BODY_POS_Y = -0.02442958764731884
EFT_BODY_POS_Z = 0.022909175604581833
EFT_HEAD_SCALE = 1.215000033378601
# Standard Clukay calibrated (neck_bone_y - foot_y) in meters so GFL2 heads/shoulders align cleanly with EFT Base Human
TARGET_NECK_FROM_GROUND_M = 1.5259

BONE_MAP_EFT = {
    "全ての親": "Base_HumanPelvis",
    "センター": "Base_HumanPelvis",
    "グルーブ": "Base_HumanPelvis",
    "腰": "Base_HumanPelvis",
    "下半身": "Base_HumanPelvis",
    "上半身": "Base_HumanSpine1",
    "上半身2": "Base_HumanSpine3",
    "首": "Base_HumanNeck",
    "頭": "Base_HumanHead",
    "左肩P": "Base_HumanLCollarbone",
    "左肩": "Base_HumanLCollarbone",
    "左肩C": "Base_HumanLCollarbone",
    "左腕": "Base_HumanLUpperarm",
    "左腕捩": "Base_HumanLUpperarm",
    "左腕捩1": "Base_HumanLUpperarm",
    "左腕捩2": "Base_HumanLUpperarm",
    "左腕捩3": "Base_HumanLUpperarm",
    "左ひじ": "Base_HumanLForearm1",
    "左手捩1": "Base_HumanLForearm1",
    "左手捩": "Base_HumanLForearm2",
    "左手捩2": "Base_HumanLForearm2",
    "左手捩3": "Base_HumanLForearm3",
    "左手首": "Base_HumanLPalm",
    "右肩P": "Base_HumanRCollarbone",
    "右肩": "Base_HumanRCollarbone",
    "右肩C": "Base_HumanRCollarbone",
    "右腕": "Base_HumanRUpperarm",
    "右腕捩": "Base_HumanRUpperarm",
    "右腕捩1": "Base_HumanRUpperarm",
    "右腕捩2": "Base_HumanRUpperarm",
    "右腕捩3": "Base_HumanRUpperarm",
    "右ひじ": "Base_HumanRForearm1",
    "右手捩1": "Base_HumanRForearm1",
    "右手捩": "Base_HumanRForearm2",
    "右手捩2": "Base_HumanRForearm2",
    "右手捩3": "Base_HumanRForearm3",
    "右手首": "Base_HumanRPalm",
    "左足": "Base_HumanLThigh1",
    "左足D": "Base_HumanLThigh1",
    "左Butt": "Base_HumanLThigh1",
    "左Butt1": "Base_HumanLThigh1",
    "左Butt2": "Base_HumanLThigh1",
    "左ひざ": "Base_HumanLCalf",
    "左ひざD": "Base_HumanLCalf",
    "左足首": "Base_HumanLFoot",
    "左足首D": "Base_HumanLFoot",
    "左足先EX": "Base_HumanLToe",
    "左足首先": "Base_HumanLToe",
    "右足": "Base_HumanRThigh1",
    "右足D": "Base_HumanRThigh1",
    "右Butt": "Base_HumanRThigh1",
    "右Butt1": "Base_HumanRThigh1",
    "右Butt2": "Base_HumanRThigh1",
    "右ひざ": "Base_HumanRCalf",
    "右ひざD": "Base_HumanRCalf",
    "右足首": "Base_HumanRFoot",
    "右足首D": "Base_HumanRFoot",
    "右足先EX": "Base_HumanRToe",
    "右足首先": "Base_HumanRToe",
}

FINGER_JP = {"親指": "Digit1", "人指": "Digit2", "中指": "Digit3", "薬指": "Digit4", "小指": "Digit5"}
for side_jp, side_en in (("左", "L"), ("右", "R")):
    for f_jp, f_en in FINGER_JP.items():
        if f_jp == "親指":
            pairs_j = (("\uff10", "1"), ("0", "1"), ("\uff11", "2"), ("1", "2"), ("\uff12", "3"), ("2", "3"))
        else:
            pairs_j = (("\uff11", "1"), ("1", "1"), ("\uff12", "2"), ("2", "2"), ("\uff13", "3"), ("3", "3"))
        for j_jp, j_num in pairs_j:
            BONE_MAP_EFT[f"{side_jp}{f_jp}{j_jp}"] = f"Base_Human{side_en}{f_en}{j_num}"


def rot_between(u: np.ndarray, v: np.ndarray) -> np.ndarray:
    u = u / (np.linalg.norm(u) + 1e-12)
    v = v / (np.linalg.norm(v) + 1e-12)
    c = float(np.clip(np.dot(u, v), -1.0, 1.0))
    if c > 0.999999:
        return np.eye(3, dtype=np.float64)
    if c < -0.999999:
        ortho = np.array([1.0, 0.0, 0.0]) if abs(u[0]) < 0.9 else np.array([0.0, 1.0, 0.0])
        axis = np.cross(u, ortho)
        axis /= np.linalg.norm(axis)
        K = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
        return np.eye(3) + 2.0 * (K @ K)
    axis = np.cross(u, v)
    K = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + K + (K @ K) / (1.0 + c)


def palm_frame(origin, index, middle, little) -> np.ndarray:
    fwd = middle - origin
    fwd /= np.linalg.norm(fwd)
    lat = index - little
    lat = lat - fwd * np.dot(fwd, lat)
    lat /= np.linalg.norm(lat)
    up = np.cross(fwd, lat)
    return np.column_stack([fwd, lat, up])


def segment_affine(a, b, c, d, roll=None):
    av = b - a
    bv = d - c
    axis = av / np.linalg.norm(av)
    stretch = np.eye(3) + (np.linalg.norm(bv) / np.linalg.norm(av) - 1.0) * np.outer(axis, axis)
    if roll is not None:
        rot = rot_between(roll @ av, bv) @ roll
    else:
        rot = rot_between(av, bv)
    lin = rot @ stretch
    off = c - lin @ a
    return lin, off


def extract_weights(v, bones, bone_map):
    wt = v["wt"]
    w = v["w"]
    if wt == 0:
        pairs = [(w[0], 1.0)]
    elif wt in (1, 3):
        val = w[2][0] if wt == 3 else w[2]
        pairs = [(w[0], val), (w[1], 1.0 - val)]
    else:
        pairs = [(bi, val) for bi, val in zip(w[0], w[1]) if bi >= 0 and val > 1e-6]

    merged = {}
    for bi, val in pairs:
        if bi < 0 or bi >= len(bones):
            continue
        jp = bones[bi]["jp"]
        if jp in bone_map:
            en = bone_map[jp]
        elif jp.startswith("Hair"):
            en = "Base_HumanHead"
        else:
            par = bones[bi]["par"]
            while par >= 0 and bones[par]["jp"] not in bone_map:
                par = bones[par]["par"]
            en = bone_map[bones[par]["jp"]] if par >= 0 else "Base_HumanSpine3"
        merged[en] = merged.get(en, 0.0) + val

    top4 = sorted(merged.items(), key=lambda x: x[1], reverse=True)[:4]
    s_w = sum(x[1] for x in top4) or 1.0
    return [x[0] for x in top4], [float(x[1] / s_w) for x in top4]


def run_rebind(cfg: dict) -> dict:
    work_dir = Path(cfg["work_dir"])
    pmx_path = Path(cfg["pmx_path"])
    tex_src = pmx_path.parent
    out_dir = work_dir / "eft_rebind_input"
    ref = json.loads(Path(cfg.get("ref_json", REF_JSON_DEFAULT)).read_text(encoding="utf-8"))

    model = read_pmx_full(pmx_path)
    verts, mats, texs, bones = model["verts"], model["mats"], model["texs"], model["bones"]
    bone_map = dict(BONE_MAP_EFT)
    bone_map.update(cfg.get("bone_map_extra", {}))

    target = {
        b["name"]: np.array([b["origin"]["x"], b["origin"]["y"], b["origin"]["z"]], dtype=np.float64)
        for b in ref["upper"]["bones"]
    }
    hand_allowed = {b["name"] for b in ref["hand"]["bones"]}

    all_pmx_y = [v["base"][1] for v in verts]
    y_ground_pmx = min(all_pmx_y)
    b_map = {b["jp"]: np.array(b["pos"], dtype=np.float64) for b in bones}
    neck_pmx_y = float(b_map["首"][1])
    neck_pmx_z = float(b_map["首"][2])

    pmx_to_world_m = float(cfg["pmx_to_world_m"]) if cfg.get("pmx_to_world_m") else (
        TARGET_NECK_FROM_GROUND_M / (neck_pmx_y - y_ground_pmx)
    )
    neck_cut_pmx_y = float(cfg.get("neck_cut_pmx_y", neck_pmx_y + 0.25))
    waist_cut_pmx_y = float(cfg["waist_cut_pmx_y"])
    eft_neck_mesh_y = target["Base_HumanNeck"][1]

    def pmx_to_body_mesh(p):
        px, py, pz = p
        mx = (-px) * pmx_to_world_m / EFT_BODY_UNIT
        my = ((pz - neck_pmx_z) * pmx_to_world_m) / EFT_BODY_UNIT + eft_neck_mesh_y
        mz = ((py - y_ground_pmx) * pmx_to_world_m - EFT_BODY_POS_Y) / EFT_BODY_UNIT
        return np.array([mx, my, mz], dtype=np.float64)

    def pmx_norm_to_body_mesh(n):
        nx, ny, nz = n
        v = np.array([-nx, nz, ny], dtype=np.float64)
        ln = np.linalg.norm(v)
        return v / ln if ln > 1e-8 else np.array([0.0, 0.0, 1.0])

    source = {jp: pmx_to_body_mesh(pos) for jp, pos in b_map.items()}
    progressive = bool(cfg.get("progressive_arm_fit"))
    arm_fit_mode = cfg.get("arm_fit_mode", "default")
    transforms = {}
    upperarm_elbow_blend = {}
    placement_errors = []
    shoulder_bands = {}
    arm_measurements = {}
    for side_jp, side_en in (("左", "L"), ("右", "R")):
        prefix = f"Base_Human{side_en}"
        sh = source[f"{side_jp}腕"]
        el = source[f"{side_jp}ひじ"]
        wr = source[f"{side_jp}手首"]
        ts, te, tw = target[prefix + "Upperarm"], target[prefix + "Forearm1"], target[prefix + "Palm"]
        src_frame = palm_frame(wr, source[f"{side_jp}人指１"], source[f"{side_jp}中指１"], source[f"{side_jp}小指１"])
        dst_frame = palm_frame(tw, target[prefix + "Digit21"], target[prefix + "Digit31"], target[prefix + "Digit51"])
        palm_rot = dst_frame @ src_frame.T
        palm_linear = palm_rot
        if progressive:
            # Fit across the knuckle fan as well as along the wrist-to-knuckle axis.
            # A synthetic normal landmark preserves hand thickness and resolves the plane.
            knuckles = ("人指１", "中指１", "薬指１", "小指１")
            src_fan = np.stack([source[side_jp + name] - wr for name in knuckles])
            dst_fan = np.stack([target[f"{prefix}Digit{i}1"] - tw for i in range(2, 6)])
            src_plane = (src_fan @ src_frame)[:, :2]
            dst_plane = (dst_fan @ dst_frame)[:, :2]
            fit = np.linalg.lstsq(src_plane, dst_plane, rcond=None)[0].T
            if not np.isfinite(fit).all() or np.linalg.det(fit) < 0.10:
                raise ValueError(f"{side_jp}: degenerate palm landmark fit")
            local = np.eye(3)
            local[:2, :2] = fit
            if arm_fit_mode == "fps_exact":
                local[2, 2] = float(np.clip(np.sqrt(max(0.1, float(np.linalg.det(fit)))), 1.05, 1.38))
            palm_linear = dst_frame @ local @ src_frame.T
            if arm_fit_mode == "default":
                lateral_sign = 1.0 if sh[0] > 0 else -1.0
                shoulder_bands[prefix] = (lateral_sign, abs(sh[0]), ts - sh)
            arm_measurements[side_en] = {
                "upper_m": (float(np.linalg.norm(sh-el) * EFT_BODY_UNIT), float(np.linalg.norm(ts-te) * EFT_BODY_UNIT)),
                "forearm_m": (float(np.linalg.norm(el-wr) * EFT_BODY_UNIT), float(np.linalg.norm(te-tw) * EFT_BODY_UNIT)),
                "palm_m": (float(np.linalg.norm(src_fan[1]) * EFT_BODY_UNIT), float(np.linalg.norm(dst_fan[1]) * EFT_BODY_UNIT)),
                "knuckle_fan_max_error_mm": float(np.max(np.linalg.norm(src_fan @ palm_linear.T - dst_fan, axis=1)) * EFT_BODY_UNIT * 1000),
            }

        if arm_fit_mode in ("forearm_only", "stretch_upperarm_no_shoulder"):
            transforms[prefix + "Upperarm"] = segment_affine(sh, el, sh, te)
            if arm_fit_mode == "forearm_only":
                r_ua = rot_between(el - sh, te - sh)
                upperarm_elbow_blend[prefix + "Upperarm"] = (sh, el, r_ua, sh - r_ua @ sh)
            ua_checks = (("Upperarm", el, te),)
        elif arm_fit_mode == "rounded_shoulder":
            sh_tgt = np.array([
                sh[0] + 0.45 * (ts[0] - sh[0]),
                sh[1] + 0.55 * (ts[1] - sh[1]),
                sh[2] - 0.45,
            ], dtype=np.float64)
            transforms[prefix + "Upperarm"] = segment_affine(sh, el, sh_tgt, te)
            lateral_sign = 1.0 if sh[0] > 0 else -1.0
            shoulder_bands[prefix] = (lateral_sign, abs(sh[0]), sh_tgt - sh)
            ua_checks = (("Upperarm", el, te),)
        else:
            transforms[prefix + "Upperarm"] = segment_affine(sh, el, ts, te)
            ua_checks = (("Upperarm", sh, ts), ("Upperarm", el, te))
        fore = segment_affine(el, wr, te, tw, palm_rot)
        for fn in ("Forearm1", "Forearm2", "Forearm3"):
            transforms[prefix + fn] = fore
        transforms[prefix + "Palm"] = (palm_linear, tw - palm_linear @ wr)

        for bn, p0, q0 in ua_checks + (("Forearm1", el, te), ("Forearm1", wr, tw), ("Palm", wr, tw)):
            lin, off = transforms[prefix + bn]
            placement_errors.append(np.linalg.norm(lin @ p0 + off - q0) * EFT_BODY_UNIT)

        for f_idx, f_jp in enumerate(("親指", "人指", "中指", "薬指", "小指"), 1):
            nums = "０１２" if f_idx == 1 else "１２３"
            orig = [source[f"{side_jp}{f_jp}{n}"] for n in nums]
            keys = [f"{prefix}Digit{f_idx}{j}" for j in (1, 2, 3)]
            dest = [target[k] for k in keys]
            for j in (0, 1):
                transforms[keys[j]] = segment_affine(orig[j], orig[j + 1], dest[j], dest[j + 1], palm_rot)
                lin, off = transforms[keys[j]]
                for k in (j, j + 1):
                    placement_errors.append(np.linalg.norm(lin @ orig[k] + off - dest[k]) * EFT_BODY_UNIT)
            rot_tip = rot_between(palm_rot @ (orig[2] - orig[1]), dest[2] - dest[1])
            lin_tip = rot_tip @ palm_rot
            if arm_fit_mode == "fps_exact":
                src_seg = max(1e-4, float(np.linalg.norm(orig[2] - orig[1])))
                dst_seg = float(np.linalg.norm(dest[2] - dest[1]))
                tip_scale = float(np.clip(dst_seg / src_seg, 0.85, 1.60))
                tip_axis = (dest[2] - dest[1]) / (dst_seg + 1e-12)
                stretch_tip = np.eye(3) + (tip_scale - 1.0) * np.outer(tip_axis, tip_axis)
                lin_tip = stretch_tip @ lin_tip
            transforms[keys[2]] = (lin_tip, dest[2] - lin_tip @ orig[2])
            placement_errors.append(np.linalg.norm(lin_tip @ orig[2] + transforms[keys[2]][1] - dest[2]) * EFT_BODY_UNIT)

    norm_transforms = {k: np.linalg.inv(lin).T for k, (lin, _) in transforms.items()}
    shoulder_by_bone = {
        bone: band for prefix, band in shoulder_bands.items()
        for bone in (prefix + "Collarbone", prefix + "Upperarm")
    }

    def outer_shoulder_weight(pt, band):
        sign, shoulder_x, _ = band
        # The medial half of the chest remains in the original silhouette.
        t = np.clip((sign * pt[0] - shoulder_x * .56) / (shoulder_x * .44), 0, 1)
        return t * t * (3 - 2 * t)

    head_mats = set(cfg["head_mats"])
    upper_mats = set(cfg["upper_mats"])
    lower_mats = set(cfg["lower_mats"])
    skin_split_mats = set(cfg.get("skin_split_mats", ["BodySkin"]))
    waist_split_mats = set(cfg.get("waist_split_mats", []))
    neck_split_mats = set(cfg.get("neck_split_mats", []))
    hand_mats = set(cfg["hand_mats"])
    skipped_mats = set(cfg.get("skip_mats", []))

    part_slots = {"Head": [], "Upper": [], "Lower": []}

    def tri_cy(a, b, c):
        return (verts[a]["base"][1] + verts[b]["base"][1] + verts[c]["base"][1]) / 3.0

    arm_eft_bones = {
        b for b in bone_map.values()
        if any(k in b for k in ("Collarbone", "Upperarm", "Forearm", "Palm", "Digit"))
    }

    def is_arm_tri(a, b, c) -> bool:
        for vi in (a, b, c):
            bnames, bvals = extract_weights(verts[vi], bones, bone_map)
            if sum(val for bn, val in zip(bnames, bvals) if bn in arm_eft_bones) >= 0.35:
                return True
        return False

    for m in mats:
        jp = m["jp"]
        if jp in skipped_mats:
            continue
        tname = Path(texs[m["t_idx"]]).name if 0 <= m["t_idx"] < len(texs) else ""
        tname = cfg.get("texture_overrides", {}).get(jp, tname)
        tris = m["tris"]
        if jp in head_mats:
            part_slots["Head"].append((jp, tname, list(tris)))
        elif jp in upper_mats:
            part_slots["Upper"].append((jp, tname, list(tris)))
        elif jp in lower_mats:
            part_slots["Lower"].append((jp, tname, list(tris)))
        elif jp in skin_split_mats:
            h_t, u_t, l_t = [], [], []
            for i in range(0, len(tris), 3):
                a, b, c = tris[i], tris[i + 1], tris[i + 2]
                yc = tri_cy(a, b, c)
                if yc >= neck_cut_pmx_y:
                    h_t.extend((a, b, c))
                elif is_arm_tri(a, b, c) or yc >= waist_cut_pmx_y:
                    u_t.extend((a, b, c))
                else:
                    l_t.extend((a, b, c))
            if h_t: part_slots["Head"].append((jp, tname, h_t))
            if u_t: part_slots["Upper"].append((jp, tname, u_t))
            if l_t: part_slots["Lower"].append((jp, tname, l_t))
        elif jp in waist_split_mats:
            u_t, l_t = [], []
            for i in range(0, len(tris), 3):
                a, b, c = tris[i], tris[i + 1], tris[i + 2]
                (u_t if (is_arm_tri(a, b, c) or tri_cy(a, b, c) >= waist_cut_pmx_y) else l_t).extend((a, b, c))
            if u_t: part_slots["Upper"].append((jp, tname, u_t))
            if l_t: part_slots["Lower"].append((jp, tname, l_t))
        elif jp in neck_split_mats:
            h_t, u_t = [], []
            for i in range(0, len(tris), 3):
                a, b, c = tris[i], tris[i + 1], tris[i + 2]
                (h_t if tri_cy(a, b, c) >= neck_cut_pmx_y else u_t).extend((a, b, c))
            if h_t: part_slots["Head"].append((jp, tname, h_t))
            if u_t: part_slots["Upper"].append((jp, tname, u_t))
        else:
            raise ValueError(f"Unmapped material slot in {cfg['character']}: {jp}")

    neck_body_z = pmx_to_body_mesh((0.0, neck_cut_pmx_y, neck_pmx_z))[2]

    def neck_weight(body_z: float) -> float:
        dz = (body_z - neck_body_z) * EFT_BODY_UNIT
        t = min(1.0, max(0.0, (dz + 0.022) / 0.052))
        return t * t * (3.0 - 2.0 * t)

    def build_part_json(part_name: str, apply_arm_repair: bool):
        slots = part_slots[part_name]
        used_vs = sorted({vi for _, _, ts in slots for vi in ts})
        vmap = {ov: nv for nv, ov in enumerate(used_vs)}

        out_v, out_n, out_uv, out_w = [], [], [], []
        before_pts, after_pts = [], []

        for ov in used_vs:
            v = verts[ov]
            pt = pmx_to_body_mesh(v["base"][:3])
            nm = pmx_norm_to_body_mesh(v["base"][3:6])
            before_pts.append(pt)

            bnames, bvals = extract_weights(v, bones, bone_map)
            if apply_arm_repair:
                pos_acc = np.zeros(3, dtype=np.float64)
                nrm_acc = np.zeros(3, dtype=np.float64)
                for bn, val in zip(bnames, bvals):
                    band = shoulder_by_bone.get(bn)
                    fraction = outer_shoulder_weight(pt, band) if band is not None else 1.0
                    if bn in upperarm_elbow_blend:
                        sh_p, el_p, rot_lin, rot_off = upperarm_elbow_blend[bn]
                        seg_p = el_p - sh_p
                        t_el = float(np.clip(np.dot(pt - sh_p, seg_p) / (float(np.dot(seg_p, seg_p)) or 1.0), 0.0, 1.0))
                        lin, off = transforms[bn]
                        pt_rot = rot_lin @ pt + rot_off
                        pt_str = lin @ pt + off
                        w_str = t_el ** 1.5
                        pt_bn = pt_rot + w_str * (pt_str - pt_rot)
                        nm_rot = rot_lin @ nm
                        nm_str = norm_transforms[bn] @ nm
                        nm_bn = nm_rot + w_str * (nm_str - nm_rot)
                        pos_acc += pt_bn * val
                        nrm_acc += nm_bn * val
                    elif bn in transforms:
                        lin, off = transforms[bn]
                        pos_acc += (pt + fraction * (lin @ pt + off - pt)) * val
                        nrm_acc += (nm + fraction * (norm_transforms[bn] @ nm - nm)) * val
                    elif band is not None:
                        pos_acc += (pt + fraction * band[2]) * val
                        nrm_acc += nm * val
                    else:
                        pos_acc += pt * val
                        nrm_acc += nm * val
                pt = pos_acc
                ln = np.linalg.norm(nrm_acc)
                nm = nrm_acc / ln if ln > 1e-8 else nm

            after_pts.append(pt)
            out_v.append(pt)
            out_n.append(nm)
            out_uv.append((float(v["base"][6]), float(1.0 - v["base"][7])))
            out_w.append({"bones": bnames, "values": bvals})

        max_spike_ratio = 1.0
        spikes = 0
        if apply_arm_repair:
            for _, _, ts in slots:
                for i in range(0, len(ts), 3):
                    ia, ib, ic = vmap[ts[i]], vmap[ts[i + 1]], vmap[ts[i + 2]]
                    for u, vv in ((ia, ib), (ib, ic), (ic, ia)):
                        old_l = np.linalg.norm(before_pts[u] - before_pts[vv])
                        new_l = np.linalg.norm(after_pts[u] - after_pts[vv])
                        if old_l * EFT_BODY_UNIT > 0.003:
                            ratio = new_l / old_l
                            if ratio > 3.0 and new_l * EFT_BODY_UNIT > 0.042:
                                spikes += 1
                                max_spike_ratio = max(max_spike_ratio, float(ratio))
            print(f"  [{cfg['character']} {part_name}] arm repair spikes={spikes} max_ratio={max_spike_ratio:.2f}")

        remapped_slots = [
            {"name": sname, "texture": tname, "indices": [vmap[vi] for vi in ts]}
            for sname, tname, ts in slots
        ]
        return out_v, out_n, out_uv, out_w, remapped_slots, spikes

    up_v, up_n, up_uv, up_w, up_slots, up_spikes = build_part_json("Upper", apply_arm_repair=True)
    if progressive and up_spikes:
        raise RuntimeError(f"Progressive arm fit rejected {up_spikes} long-edge spikes")
    lo_v, lo_n, lo_uv, lo_w, lo_slots, _ = build_part_json("Lower", apply_arm_repair=False)

    neck_skin_mats = set(cfg.get("neck_skin_mats", ["BodySkin"]))

    upper_neck_ring = set()
    for s in up_slots:
        if s["name"] not in neck_skin_mats:
            continue
        for vi in set(s["indices"]):
            pt = up_v[vi]
            if pt[2] < neck_body_z - 0.022 / EFT_BODY_UNIT - 1e-4:
                continue
            if progressive:
                weights = up_w[vi]
                if sum(w for bone, w in zip(weights["bones"], weights["values"]) if bone in arm_eft_bones) >= 0.35:
                    continue
            amt = neck_weight(pt[2])
            up_w[vi] = {"bones": ["Base_HumanHead", "Base_HumanNeck"], "values": [amt, 1.0 - amt]}
            if abs(pt[2] - neck_body_z) < 1.5:
                upper_neck_ring.add(tuple(np.round(pt, 5)))

    hand_chosen = []
    for s in up_slots:
        if s["name"] not in hand_mats:
            continue
        sel = []
        idxs = s["indices"]
        for i in range(0, len(idxs), 3):
            tri = (idxs[i], idxs[i + 1], idxs[i + 2])
            if all(sum(val for bn, val in zip(up_w[vi]["bones"], up_w[vi]["values"]) if bn in hand_allowed) >= 0.5 for vi in tri):
                sel.extend(tri)
        if sel:
            hand_chosen.append({"name": s["name"], "texture": s["texture"], "indices": sel})

    hand_ids = sorted({vi for s in hand_chosen for vi in s["indices"]})
    h_remap = {ov: nv for nv, ov in enumerate(hand_ids)}
    hand_weights = []
    for ov in hand_ids:
        pairs = [(bn, val) for bn, val in zip(up_w[ov]["bones"], up_w[ov]["values"]) if bn in hand_allowed]
        tot = sum(val for _, val in pairs) or 1.0
        hand_weights.append({"bones": [bn for bn, _ in pairs], "values": [val / tot for _, val in pairs]})

    # Hard guard: ensure all 30 finger digit bones actually appear in Hand weights (prevents silent fullwidth fallback!)
    used_hand_bones = {bn for hw in hand_weights for bn in hw["bones"]}
    expected_digits = {f"Base_Human{s}Digit{f}{j}" for s in ("L", "R") for f in range(1, 6) for j in (1, 2, 3)}
    missing_digits = sorted(expected_digits - used_hand_bones)
    if missing_digits:
        raise RuntimeError(f"[{cfg['character']}] Missing finger digit weights in Hands: {missing_digits}")

    hd_v, hd_n, hd_uv, _, hd_slots, _ = build_part_json("Head", apply_arm_repair=False)
    head_neck_ring = set()
    hd_neck_weights = [0.0] * len(hd_v)
    for s in hd_slots:
        if s["name"] not in neck_skin_mats:
            continue
        for vi in set(s["indices"]):
            pt = hd_v[vi]
            hd_neck_weights[vi] = 1.0 - neck_weight(pt[2])
            if abs(pt[2] - neck_body_z) < 1.5:
                head_neck_ring.add(tuple(np.round(pt, 5)))

    def body_mesh_to_head_mesh(pt):
        wx = pt[0] * EFT_BODY_UNIT
        wy = pt[2] * EFT_BODY_UNIT + EFT_BODY_POS_Y
        wz = -pt[1] * EFT_BODY_UNIT + EFT_BODY_POS_Z
        return np.array([wx / EFT_HEAD_SCALE, (-wz) / EFT_HEAD_SCALE, wy / EFT_HEAD_SCALE], dtype=np.float64)

    hd_v_local = [body_mesh_to_head_mesh(pt) for pt in hd_v]

    shared_neck = upper_neck_ring & head_neck_ring
    if shared_neck:
        gap = max(
            max(min(np.linalg.norm(np.array(a) - np.array(b)) for b in shared_neck) for a in shared_neck),
            0.0,
        ) * EFT_BODY_UNIT
        print(f"  [{cfg['character']}] scale={pmx_to_world_m:.5f} neck_shared={len(shared_neck)} neck_gap={gap*1000:.3f}mm hand_err={max(placement_errors)*1000:.3f}mm")
    elif cfg.get("allow_choker_neck_gap"):
        gap = 0.0
        print(f"  [{cfg['character']}] scale={pmx_to_world_m:.5f} neck_gap=choker-covered hand_err={max(placement_errors)*1000:.3f}mm")
    else:
        raise RuntimeError(f"Missing neck seam ring vertices for {cfg['character']} (neck_cut_pmx_y={neck_cut_pmx_y})")

    def vecs_to_dicts(arr):
        return [{"x": float(v[0]), "y": float(v[1]), "z": float(v[2])} for v in arr]

    def uv_to_dicts(arr):
        return [{"x": float(u), "y": float(v)} for u, v in arr]

    out_dir.mkdir(parents=True, exist_ok=True)
    body_out = out_dir / "Body"
    head_out = out_dir / "Head"
    body_out.mkdir(exist_ok=True)
    head_out.mkdir(exist_ok=True)

    upper_json = {"vertices": vecs_to_dicts(up_v), "normals": vecs_to_dicts(up_n), "uv": uv_to_dicts(up_uv), "weights": up_w, "slots": up_slots}
    lower_json = {"vertices": vecs_to_dicts(lo_v), "normals": vecs_to_dicts(lo_n), "uv": uv_to_dicts(lo_uv), "weights": lo_w, "slots": lo_slots}
    hands_json = {
        "vertices": vecs_to_dicts([up_v[i] for i in hand_ids]),
        "normals": vecs_to_dicts([up_n[i] for i in hand_ids]),
        "uv": uv_to_dicts([up_uv[i] for i in hand_ids]),
        "weights": hand_weights,
        "slots": [{"name": s["name"], "texture": s["texture"], "indices": [h_remap[i] for i in s["indices"]]} for s in hand_chosen],
    }
    head_json = {"vertices": vecs_to_dicts(hd_v_local), "normals": vecs_to_dicts(hd_n), "uv": uv_to_dicts(hd_uv), "neckWeights": hd_neck_weights, "slots": hd_slots}

    (body_out / "Upper.json").write_text(json.dumps(upper_json), encoding="utf-8")
    (body_out / "Lower.json").write_text(json.dumps(lower_json), encoding="utf-8")
    (body_out / "Hands.json").write_text(json.dumps(hands_json), encoding="utf-8")
    (head_out / "mesh.json").write_text(json.dumps(head_json), encoding="utf-8")

    # Stage all PNGs/BMPs into eft_rebind_input/Tex/
    tex_out = out_dir / "Tex"
    tex_out.mkdir(exist_ok=True)
    for sub in ("Textures", "normalmap", "spa"):
        sd = tex_src / sub
        if not sd.exists():
            continue
        for f in sd.rglob("*"):
            if f.is_file() and f.suffix.lower() in {".png", ".bmp"}:
                shutil.copyfile(f, tex_out / f.name)
    for fallback in (KURO_MATCAP, ZUANSHI_MATCAP):
        if fallback.exists() and not (tex_out / fallback.name).exists():
            shutil.copyfile(fallback, tex_out / fallback.name)

    # Export World-Space preview OBJ (Head + Upper + Lower) for visual seam/hand verification
    obj_path = work_dir / "inspect" / f"{cfg['bundle_prefix']}_rebound_world.obj"
    mtl_path = obj_path.with_suffix(".mtl")
    obj_lines = [f"mtllib {mtl_path.name}"]
    mtl_lines = []
    v_off = 1
    for pname, d, is_head in (("Head", head_json, True), ("Upper", upper_json, False), ("Lower", lower_json, False)):
        for v in d["vertices"]:
            if is_head:
                wx, wy, wz = v["x"] * EFT_HEAD_SCALE, v["z"] * EFT_HEAD_SCALE, -v["y"] * EFT_HEAD_SCALE
            else:
                wx, wy, wz = v["x"] * EFT_BODY_UNIT, v["z"] * EFT_BODY_UNIT + EFT_BODY_POS_Y, -v["y"] * EFT_BODY_UNIT + EFT_BODY_POS_Z
            obj_lines.append(f"v {wx:.6f} {wy:.6f} {wz:.6f}")
        for uv in d["uv"]:
            obj_lines.append(f"vt {uv['x']:.6f} {uv['y']:.6f}")
        for si, s in enumerate(d["slots"]):
            if s["name"] == "Eyes+":
                continue
            sname = f"{pname}_{si}_{''.join(c if c.isalnum() else '_' for c in s['name'])}"
            mtl_lines.extend([f"newmtl {sname}", "Kd 1.0 1.0 1.0"])
            tp = tex_out / s["texture"]
            if s["texture"] and tp.exists():
                mtl_lines.append(f"map_Kd {Path(os.path.relpath(tp, mtl_path.parent)).as_posix()}")
            mtl_lines.append("")
            obj_lines.extend([f"g {sname}", f"usemtl {sname}"])
            idxs = s["indices"]
            for i in range(0, len(idxs), 3):
                a, b, c = idxs[i] + v_off, idxs[i + 1] + v_off, idxs[i + 2] + v_off
                obj_lines.append(f"f {a}/{a} {b}/{b} {c}/{c}")
        v_off += len(d["vertices"])
    mtl_path.write_text("\n".join(mtl_lines), encoding="utf-8")
    obj_path.write_text("\n".join(obj_lines), encoding="utf-8")

    # Save prep manifest & write build_spec.json for Unity Gfl2CharacterMixBuild
    prep_meta = {
        "character": cfg["character"],
        "bundle_prefix": cfg["bundle_prefix"],
        "source_pmx": str(pmx_path),
        "pmx_to_world_scale": round(pmx_to_world_m, 6),
        "neck_cut_pmx_y": neck_cut_pmx_y,
        "waist_cut_pmx_y": waist_cut_pmx_y,
        "neck_gap_mm": round(gap * 1000, 3),
        "arm_joint_max_error_mm": round(max(placement_errors) * 1000, 3),
        "arm_repair_spikes": up_spikes,
        "arm_fit": "progressive" if progressive else "legacy",
        "arm_dimensions_source_target": arm_measurements,
        "head_world_y_range_m": [round(min(v["z"] * EFT_HEAD_SCALE for v in head_json["vertices"]), 4),
                                 round(max(v["z"] * EFT_HEAD_SCALE for v in head_json["vertices"]), 4)],
        "lower_world_y_min_m": round(min(v["z"] * EFT_BODY_UNIT + EFT_BODY_POS_Y for v in lower_json["vertices"]), 4),
        "counts": {
            "Head": {"verts": len(hd_v_local), "slots": len(hd_slots)},
            "Upper": {"verts": len(up_v), "slots": len(up_slots)},
            "Lower": {"verts": len(lo_v), "slots": len(lo_slots)},
            "Hands": {"verts": len(hand_ids), "slots": len(hand_chosen)},
        },
        "rebound_world_obj": str(obj_path),
    }
    (out_dir / "prep_manifest.json").write_text(json.dumps(prep_meta, ensure_ascii=False, indent=2), encoding="utf-8")
    return prep_meta
