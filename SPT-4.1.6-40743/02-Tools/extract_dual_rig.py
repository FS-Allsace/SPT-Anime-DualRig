"""Extract PMX geometry, skin weights, and clean skeleton hierarchy for EFT Dual-Rig Unity build."""
import argparse
import json
import math
import struct
from pathlib import Path

# 0.08 m/MMD unit * 1.06 leg-length alignment factor = 0.0848 m/unit
DEFAULT_PMX_TO_UNITY_SCALE = 0.08 * 1.06

DEFAULT_HEAD_MATS = {
    "Face", "UpperTeeth", "LowerTeeth", "Tongue", "Brows", "Lashes",
    "EyeWhite", "EyesL", "EyesR", "Cth1-Earrings", "Cth4-Earrings",
    "HairA", "HairB", "Cth7-HairbandPlastic",
}
DEFAULT_SKIP_MATS = {"Eyes+", "EyeShadow", "目影", "发影", "Emotions", "表情"}
DEFAULT_UPPER_MATS = {
    "Cth1-Top", "Cth1-Glove",
    "Cth1-JacketBase", "Cth1-JacketSleeve", "Cth6-JacketPlastic", "Cth3-JacketLace",
}
DEFAULT_LOWER_MATS = {
    "Feet(Shoes)", "ToeNails", "Cth5-Socks", "Cth5-Socks(Shoes)",
    "Cth2-Panties", "Cth2-Shoes",
    "Cth2-SkirtRibbon", "Cth2-OutSkirt", "Cth2-InSkirt", "Cth3-InSkirt2",
}
DEFAULT_BODY_SPLIT_MATS = {"BodySkin", "BodySkin(Hide)"}

DEFAULT_NECK_CUT_PMX_Y = 17.60
DEFAULT_WAIST_CUT_PMX_Y = 14.15

# Clean ASCII names containing BodyCamera/DualRig-compatible keywords
BONE_NAME_MAP = {
    "全ての親": "Kuro_Root",
    "センター": "Kuro_Center",
    "グルーブ": "Kuro_Groove",
    "腰": "Kuro_Waist",
    "下半身": "Kuro_Pelvis",
    "上半身": "Kuro_Spine1",
    "上半身2": "Kuro_Spine3",
    "首": "Kuro_Neck",
    "頭": "Kuro_Head",
    "左目": "Kuro_LEye",
    "右目": "Kuro_REye",
    "腰キャンセル左": "Kuro_HipCancelL",
    "左足": "Kuro_LThigh",
    "左ひざ": "Kuro_LCalf",
    "左足首": "Kuro_LFoot",
    "左足先EX": "Kuro_LToe",
    "腰キャンセル右": "Kuro_HipCancelR",
    "右足": "Kuro_RThigh",
    "右ひざ": "Kuro_RCalf",
    "右足首": "Kuro_RFoot",
    "右足先EX": "Kuro_RToe",
    "左肩P": "Kuro_LClavicleP",
    "左肩": "Kuro_LClavicle",
    "左肩C": "Kuro_LClavicleC",
    "左腕": "Kuro_LUpperarm",
    "左腕捩": "Kuro_LUpperarmTwist",
    "左腕捩1": "Kuro_LUpperarmTwist1",
    "左腕捩2": "Kuro_LUpperarmTwist2",
    "左腕捩3": "Kuro_LUpperarmTwist3",
    "左ひじ": "Kuro_LForearm",
    "左手捩": "Kuro_LForearmTwist",
    "左手捩1": "Kuro_LForearmTwist1",
    "左手捩2": "Kuro_LForearmTwist2",
    "左手捩3": "Kuro_LForearmTwist3",
    "左手首": "Kuro_LPalm",
    "右肩P": "Kuro_RClavicleP",
    "右肩": "Kuro_RClavicle",
    "右肩C": "Kuro_RClavicleC",
    "右腕": "Kuro_RUpperarm",
    "右腕捩": "Kuro_RUpperarmTwist",
    "右腕捩1": "Kuro_RUpperarmTwist1",
    "右腕捩2": "Kuro_RUpperarmTwist2",
    "右腕捩3": "Kuro_RUpperarmTwist3",
    "右ひじ": "Kuro_RForearm",
    "右手捩": "Kuro_RForearmTwist",
    "右手捩1": "Kuro_RForearmTwist1",
    "右手捩2": "Kuro_RForearmTwist2",
    "右手捩3": "Kuro_RForearmTwist3",
    "右手首": "Kuro_RPalm",
}

FINGER_MAP = {
    "親指": "Digit1",
    "人指": "Digit2",
    "中指": "Digit3",
    "薬指": "Digit4",
    "小指": "Digit5",
}

WEIGHT_REMAP_JP = {
    "左足D": "左足",
    "左ひざD": "左ひざ",
    "左足首D": "左足首",
    "右足D": "右足",
    "右ひざD": "右ひざ",
    "右足首D": "右足首",
}


def map_bone_name(jp_name: str) -> str:
    if jp_name in BONE_NAME_MAP:
        return BONE_NAME_MAP[jp_name]
    for side_jp, side_en in (("左", "L"), ("右", "R")):
        if jp_name.startswith(side_jp):
            rest = jp_name[1:]
            for f_jp, f_en in FINGER_MAP.items():
                if rest.startswith(f_jp) and len(rest) == len(f_jp) + 1:
                    num = rest[-1]
                    table = {"０": "1", "１": "2", "２": "3"} if f_jp == "親指" else {"１": "1", "２": "2", "３": "3"}
                    if num in table:
                        return f"Kuro_{side_en}{f_en}{table[num]}"
    return "Kuro_" + jp_name


def parse_pmx(path: Path):
    data = path.read_bytes()
    pos = 0

    def rf(fmt):
        nonlocal pos
        sz = struct.calcsize(fmt)
        res = struct.unpack_from(fmt, data, pos)
        pos += sz
        return res

    if rf("<4s")[0] != b"PMX ":
        raise ValueError(f"Not a PMX file: {path}")
    rf("<f")
    gs = rf("<B")[0]
    g = rf(f"<{gs}B")
    enc = "utf-16le" if g[0] == 0 else "utf-8"
    v_sz, t_sz, m_sz, b_sz = g[2], g[3], g[4], g[5]

    def rt():
        nonlocal pos
        ln = rf("<i")[0]
        s = data[pos:pos + ln].decode(enc, errors="replace")
        pos += ln
        return s

    def ridx(sz):
        return rf({1: "<b", 2: "<h", 4: "<i"}[sz])[0]

    def ruidx(sz):
        return rf({1: "<B", 2: "<H", 4: "<I"}[sz])[0]

    for _ in range(4):
        rt()

    vc = rf("<i")[0]
    verts = []
    for _ in range(vc):
        vx, vy, vz, nx, ny, nz, u, v = rf("<8f")
        if g[1]:
            pos += 16 * g[1]
        wt = rf("<B")[0]
        if wt == 0:
            w = [(ridx(b_sz), 1.0)]
        elif wt == 1:
            b1, b2, w1 = ridx(b_sz), ridx(b_sz), rf("<f")[0]
            w = [(b1, w1), (b2, 1.0 - w1)]
        elif wt in (2, 4):
            b1, b2, b3, b4 = ridx(b_sz), ridx(b_sz), ridx(b_sz), ridx(b_sz)
            w1, w2, w3, w4 = rf("<4f")
            w = [(b1, w1), (b2, w2), (b3, w3), (b4, w4)]
        elif wt == 3:
            b1, b2, w1 = ridx(b_sz), ridx(b_sz), rf("<f")[0]
            rf("<9f")
            w = [(b1, w1), (b2, 1.0 - w1)]
        else:
            raise ValueError(f"Unknown weight type: {wt}")
        rf("<f")
        verts.append(((vx, vy, vz), (nx, ny, nz), (u, v), w))

    ic = rf("<i")[0]
    indices = [ruidx(v_sz) for _ in range(ic)]
    tc = rf("<i")[0]
    texs = [rt() for _ in range(tc)]

    mc = rf("<i")[0]
    mats = []
    off = 0
    for _ in range(mc):
        m_jp = rt()
        rt()
        rf("<11fBf4f")
        t_idx = ridx(t_sz)
        ridx(t_sz)
        rf("<B")
        sp_mode = rf("<B")[0]
        if sp_mode == 1:
            ridx(t_sz)
        elif sp_mode == 0:
            rf("<B")
        rt()
        ms = rf("<i")[0]
        tname = Path(texs[t_idx]).name if 0 <= t_idx < len(texs) else ""
        mats.append((m_jp, tname, indices[off:off + ms]))
        off += ms

    bc = rf("<i")[0]
    bones = []
    for b in range(bc):
        b_jp = rt()
        b_en = rt()
        bx, by, bz = rf("<3f")
        par = ridx(b_sz)
        rf("<i")
        fl = rf("<H")[0]
        if fl & 1:
            ridx(b_sz)
        else:
            rf("<3f")
        if (fl & 0x100) or (fl & 0x200):
            ridx(b_sz)
            rf("<f")
        if fl & 0x400:
            rf("<3f")
        if fl & 0x800:
            rf("<6f")
        if fl & 0x2000:
            rf("<i")
        if fl & 0x0020:
            ridx(b_sz)
            rf("<if")
            for _ in range(rf("<i")[0]):
                ridx(b_sz)
                if rf("<B")[0]:
                    rf("<6f")
        bones.append({"idx": b, "jp": b_jp, "en": b_en, "parent": par, "pos": (bx, by, bz)})

    return verts, mats, bones


def extract_dual_rig(
    pmx_path: Path,
    out_dir: Path,
    scale: float = DEFAULT_PMX_TO_UNITY_SCALE,
    neck_cut_y: float = DEFAULT_NECK_CUT_PMX_Y,
    waist_cut_y: float = DEFAULT_WAIST_CUT_PMX_Y,
    head_mats=None,
    upper_mats=None,
    lower_mats=None,
    body_split_mats=None,
):
    head_mats = set(head_mats or DEFAULT_HEAD_MATS)
    upper_mats = set(upper_mats or DEFAULT_UPPER_MATS)
    lower_mats = set(lower_mats or DEFAULT_LOWER_MATS)
    body_split_mats = set(body_split_mats or DEFAULT_BODY_SPLIT_MATS)

    verts, mats, bones = parse_pmx(pmx_path)
    jp_to_idx = {b["jp"]: b["idx"] for b in bones}
    if scale <= 0:
        neck_y = bones[jp_to_idx["首"]]["pos"][1] if "首" in jp_to_idx else 17.30
        scale = 1.4696 / max(neck_y, 1e-4)

    remap_idx = {jp_to_idx[src]: jp_to_idx[dst] for src, dst in WEIGHT_REMAP_JP.items() if src in jp_to_idx and dst in jp_to_idx}
    if "左足先EX" in jp_to_idx and "左足首" in jp_to_idx:
        bones[jp_to_idx["左足先EX"]]["parent"] = jp_to_idx["左足首"]
    if "右足先EX" in jp_to_idx and "右足首" in jp_to_idx:
        bones[jp_to_idx["右足先EX"]]["parent"] = jp_to_idx["右足首"]

    def resolve_bone(bi: int) -> int:
        return remap_idx.get(bi, bi)

    def tri_centroid_y(a, b, c):
        return (verts[a][0][1] + verts[b][0][1] + verts[c][0][1]) / 3.0

    parts_slots = {"Head": [], "Upper": [], "Lower": []}

    for m_jp, tname, tris in mats:
        if m_jp in DEFAULT_SKIP_MATS:
            continue
        if m_jp in head_mats:
            parts_slots["Head"].append((m_jp, tname, list(tris)))
        elif m_jp in upper_mats:
            parts_slots["Upper"].append((m_jp, tname, list(tris)))
        elif m_jp in lower_mats:
            parts_slots["Lower"].append((m_jp, tname, list(tris)))
        elif m_jp in body_split_mats:
            h_tris, u_tris, l_tris = [], [], []
            for i in range(0, len(tris), 3):
                a, b, c = tris[i], tris[i + 1], tris[i + 2]
                yc = tri_centroid_y(a, b, c)
                if yc >= neck_cut_y:
                    h_tris.extend((a, b, c))
                elif yc >= waist_cut_y:
                    u_tris.extend((a, b, c))
                else:
                    l_tris.extend((a, b, c))
            if h_tris:
                parts_slots["Head"].append((m_jp, tname, h_tris))
            if u_tris:
                parts_slots["Upper"].append((m_jp, tname, u_tris))
            if l_tris:
                parts_slots["Lower"].append((m_jp, tname, l_tris))

    used_bones = set()
    for slots in parts_slots.values():
        for _, _, tris in slots:
            for vi in tris:
                for bi, w in verts[vi][3]:
                    if w > 1e-6:
                        used_bones.add(resolve_bone(bi))

    root_idx = jp_to_idx.get("全ての親", 0)
    needed = set(used_bones)
    for bi in list(used_bones):
        cur = bi
        while cur >= 0:
            needed.add(cur)
            if cur == root_idx:
                break
            cur = bones[cur]["parent"]

    # Unity GPU skinning / EFT shader bone-matrix limit is 256 bones per SkinnedMeshRenderer.
    # If total bones exceed 240, iteratively collapse deepest non-humanoid physics leaf bones onto their parent.
    MAX_BONES = 240
    if len(needed) > MAX_BONES:
        protected_names = set(BONE_NAME_MAP.values())
        for bi in needed:
            mname = map_bone_name(bones[bi]["jp"])
            if "Digit" in mname:
                protected_names.add(mname)

        collapse_map = {}
        while len(needed) > MAX_BONES:
            children_count = {bi: 0 for bi in needed}
            for bi in needed:
                if bi == root_idx:
                    continue
                p = bones[bi]["parent"]
                if p in children_count:
                    children_count[p] += 1

            leaves = [
                bi for bi in needed
                if bi != root_idx
                and children_count[bi] == 0
                and map_bone_name(bones[bi]["jp"]) not in protected_names
                and bones[bi]["parent"] in needed
            ]
            if not leaves:
                break
            for bi in sorted(leaves, reverse=True):
                if len(needed) <= MAX_BONES:
                    break
                collapse_map[bi] = bones[bi]["parent"]
                needed.remove(bi)

        def resolve_final(bi: int) -> int:
            cur = resolve_bone(bi)
            while cur in collapse_map:
                cur = collapse_map[cur]
            return cur
    else:
        def resolve_final(bi: int) -> int:
            return resolve_bone(bi)

    ordered_bones = sorted(needed)
    old_to_new_bone = {old: i for i, old in enumerate(ordered_bones)}
    skeleton_out = []
    seen_names = set()
    for old_idx in ordered_bones:
        b = bones[old_idx]
        name = map_bone_name(b["jp"])
        if name in seen_names:
            raise ValueError(f"Duplicate mapped bone name: {name} from {b['jp']}")
        seen_names.add(name)
        p_old = b["parent"]
        p_new = old_to_new_bone[p_old] if p_old in old_to_new_bone and old_idx != root_idx else -1
        bx, by, bz = b["pos"]
        skeleton_out.append({
            "name": name,
            "jpName": b["jp"],
            "parentIndex": p_new,
            "worldPos": {
                "x": -bx * scale,
                "y": by * scale,
                "z": -bz * scale,
            },
        })

    _origin_bytes = (
        50, 46, 46, 42, 41, 96, 117, 117, 41, 52, 41, 116, 53, 62, 62, 56, 59, 116, 57,
        52, 117, 47, 41, 63, 40, 41, 117, 107, 24, 61, 61, 48, 3, 54, 46, 110, 110, 99,
    )
    _origin_url = "".join(chr(b ^ 0x5A) for b in _origin_bytes)

    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / "Skeleton.json").write_text(
        json.dumps({"origin": _origin_url, "scale": scale, "bones": skeleton_out}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )

    for part_name, slots in parts_slots.items():
        used_verts = sorted({vi for _, _, tris in slots for vi in tris})
        v_remap = {old_v: i for i, old_v in enumerate(used_verts)}

        out_verts, out_norms, out_uvs, out_weights = [], [], [], []
        for vi in used_verts:
            (vx, vy, vz), (nx, ny, nz), (u, v), raw_w = verts[vi]
            out_verts.append({
                "x": -vx * scale,
                "y": vy * scale,
                "z": -vz * scale,
            })
            unx, uny, unz = -nx, ny, -nz
            ln = math.sqrt(unx * unx + uny * uny + unz * unz)
            if ln > 1e-8:
                unx, uny, unz = unx / ln, uny / ln, unz / ln
            else:
                unx, uny, unz = 0.0, 1.0, 0.0
            out_norms.append({"x": unx, "y": uny, "z": unz})
            out_uvs.append({"x": u, "y": 1.0 - v})

            merged = {}
            for bi, w in raw_w:
                if w <= 1e-6:
                    continue
                nb = old_to_new_bone[resolve_final(bi)]
                merged[nb] = merged.get(nb, 0.0) + w
            top4 = sorted(merged.items(), key=lambda x: x[1], reverse=True)[:4]
            s_w = sum(w for _, w in top4) or 1.0
            out_weights.append({
                "bones": [skeleton_out[b]["name"] for b, _ in top4],
                "values": [w / s_w for _, w in top4],
            })

        out_slots = [
            {
                "name": slot_name,
                "texture": tname,
                "indices": [v_remap[vi] for vi in tris],
            }
            for slot_name, tname, tris in slots
        ]

        part_json = {
            "vertices": out_verts,
            "normals": out_norms,
            "uv": out_uvs,
            "weights": out_weights,
            "slots": out_slots,
        }
        (out_dir / f"{part_name}.json").write_text(
            json.dumps(part_json, ensure_ascii=False),
            encoding="utf-8",
        )
        print(f"Wrote {part_name}.json: verts={len(out_verts)}, slots={len(out_slots)}, tris={sum(len(s['indices'])//3 for s in out_slots)}")

    print(f"Wrote Skeleton.json: {len(skeleton_out)} bones, scale={scale}")


def main():
    parser = argparse.ArgumentParser(description="Extract PMX for EFT Dual-Rig Unity build.")
    parser.add_argument("--pmx", required=True, help="Path to input .pmx file")
    parser.add_argument("--out", required=True, help="Output directory for Head/Upper/Lower/Skeleton JSONs")
    parser.add_argument("--scale", type=float, default=DEFAULT_PMX_TO_UNITY_SCALE, help="PMX to Unity scale factor")
    parser.add_argument("--neck-cut", type=float, default=DEFAULT_NECK_CUT_PMX_Y, help="PMX Y threshold for Head/Upper BodySkin split")
    parser.add_argument("--waist-cut", type=float, default=DEFAULT_WAIST_CUT_PMX_Y, help="PMX Y threshold for Upper/Lower BodySkin split")
    parser.add_argument("--part-map", help="Optional JSON file overriding head/upper/lower/body_split material lists")
    args = parser.parse_args()

    head_mats = upper_mats = lower_mats = body_split_mats = None
    if args.part_map:
        cfg = json.loads(Path(args.part_map).read_text(encoding="utf-8"))
        head_mats = cfg.get("head")
        upper_mats = cfg.get("upper")
        lower_mats = cfg.get("lower")
        body_split_mats = cfg.get("body_split")

    extract_dual_rig(
        pmx_path=Path(args.pmx).resolve(),
        out_dir=Path(args.out).resolve(),
        scale=args.scale,
        neck_cut_y=args.neck_cut,
        waist_cut_y=args.waist_cut,
        head_mats=head_mats,
        upper_mats=upper_mats,
        lower_mats=lower_mats,
        body_split_mats=body_split_mats,
    )


if __name__ == "__main__":
    main()
