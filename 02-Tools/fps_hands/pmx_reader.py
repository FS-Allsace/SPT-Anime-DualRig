"""Minimal PMX binary reader for extracting full mesh, material, and bone data."""
import struct
from pathlib import Path


class PmxReader:
    def __init__(self, data: bytes):
        self.data = data
        self.pos = 0
        self.magic, self.ver, gc = self.rf("<4sfB")
        self.g = list(self.rf(f"<{gc}B"))
        self.enc_utf8, self.add_uv, self.v_sz, self.t_sz, self.m_sz, self.b_sz, self.mo_sz, self.rb_sz = self.g[:8]
        self.idx_fmt = {1: "b", 2: "h", 4: "i"}
        self.v_idx_fmt = {1: "B", 2: "H", 4: "i"}

    def rf(self, fmt: str):
        sz = struct.calcsize(fmt)
        res = struct.unpack_from(fmt, self.data, self.pos)
        self.pos += sz
        return res

    def rbytes(self, n: int) -> bytes:
        res = self.data[self.pos:self.pos + n]
        self.pos += n
        return res

    def rt(self) -> str:
        n = self.rf("<i")[0]
        raw = self.rbytes(n)
        return raw.decode("utf-8" if self.enc_utf8 else "utf-16-le", errors="replace")

    def ridx(self, sz: int) -> int:
        return self.rf("<" + self.idx_fmt[sz])[0]

    def rvidx(self, sz: int) -> int:
        return self.rf("<" + self.v_idx_fmt[sz])[0]


def read_pmx_full(path: Path):
    data = path.read_bytes()
    r = PmxReader(data)
    info = [r.rt() for _ in range(4)]

    vc = r.rf("<i")[0]
    verts = []
    for _ in range(vc):
        base_8f = r.rf("<8f")
        add_uvs = r.rbytes(16 * r.add_uv) if r.add_uv else b""
        wt = r.rf("<B")[0]
        if wt == 0:
            w = (r.ridx(r.b_sz),)
        elif wt == 1:
            w = (r.ridx(r.b_sz), r.ridx(r.b_sz), r.rf("<f")[0])
        elif wt in (2, 4):
            bs = [r.ridx(r.b_sz) for _ in range(4)]
            ws = r.rf("<4f")
            w = (bs, ws)
        elif wt == 3:
            b0, b1 = r.ridx(r.b_sz), r.ridx(r.b_sz)
            vals = r.rf("<10f")
            w = (b0, b1, vals)
        else:
            raise ValueError(f"Unsupported weight type {wt}")
        edge = r.rf("<f")[0]
        verts.append({"base": base_8f, "add_uvs": add_uvs, "wt": wt, "w": w, "edge": edge})

    sc = r.rf("<i")[0]
    indices = list(r.rf("<" + r.v_idx_fmt[r.v_sz] * sc))

    tc = r.rf("<i")[0]
    texs = [r.rt() for _ in range(tc)]

    mc = r.rf("<i")[0]
    mats = []
    off = 0
    for _ in range(mc):
        m_jp = r.rt()
        m_en = r.rt()
        props = r.rbytes(65)
        t_idx = r.ridx(r.t_sz)
        sp_idx = r.ridx(r.t_sz)
        sp_m, tf = r.rf("<BB")
        toon_val = r.ridx(r.t_sz) if tf == 0 else r.rf("<B")[0]
        memo = r.rt()
        ms = r.rf("<i")[0]
        mats.append({
            "jp": m_jp, "en": m_en, "props": props, "t_idx": t_idx,
            "sp_idx": sp_idx, "sp_m": sp_m, "tf": tf, "toon": toon_val,
            "memo": memo, "tris": indices[off:off + ms],
        })
        off += ms

    bc = r.rf("<i")[0]
    bones = []
    for _ in range(bc):
        b_jp = r.rt()
        b_en = r.rt()
        pos = r.rf("<3f")
        par = r.ridx(r.b_sz)
        layer = r.rf("<i")[0]
        fl = r.rf("<H")[0]
        tail = r.ridx(r.b_sz) if (fl & 1) else r.rf("<3f")
        inherit = (r.ridx(r.b_sz), r.rf("<f")[0]) if ((fl & 0x100) or (fl & 0x200)) else None
        fixed_axis = r.rf("<3f") if (fl & 0x400) else None
        local_axes = r.rf("<6f") if (fl & 0x800) else None
        ext_key = r.rf("<i")[0] if (fl & 0x2000) else None
        ik = None
        if fl & 0x0020:
            ik_target = r.ridx(r.b_sz)
            ik_loop, ik_lim = r.rf("<if")
            lcnt = r.rf("<i")[0]
            links = []
            for _ in range(lcnt):
                lb = r.ridx(r.b_sz)
                has_lim = r.rf("<B")[0]
                lims = r.rf("<6f") if has_lim else None
                links.append((lb, has_lim, lims))
            ik = (ik_target, ik_loop, ik_lim, links)
        bones.append({
            "jp": b_jp, "en": b_en, "pos": pos, "par": par, "layer": layer,
            "fl": fl, "tail": tail, "inherit": inherit, "fixed_axis": fixed_axis,
            "local_axes": local_axes, "ext_key": ext_key, "ik": ik,
        })

    moc = r.rf("<i")[0]
    morphs = []
    for _ in range(moc):
        mo_jp = r.rt()
        mo_en = r.rt()
        panel, mtype = r.rf("<BB")
        cnt = r.rf("<i")[0]
        offsets = []
        for _ in range(cnt):
            if mtype == 0:
                offsets.append((r.ridx(r.mo_sz), r.rf("<f")[0]))
            elif mtype == 1:
                offsets.append((r.rvidx(r.v_sz), r.rf("<3f")))
            elif mtype == 2:
                offsets.append((r.ridx(r.b_sz), r.rf("<7f")))
            elif mtype in (3, 4, 5, 6, 7):
                offsets.append((r.rvidx(r.v_sz), r.rf("<4f")))
            elif mtype == 8:
                offsets.append((r.ridx(r.m_sz), r.rf("<B28f")))
            elif mtype == 9:
                offsets.append((r.ridx(r.b_sz), r.rf("<4f")))
            elif mtype == 10:
                offsets.append((r.ridx(r.rb_sz), r.rf("<B3f3f")))
        morphs.append({"jp": mo_jp, "en": mo_en, "panel": panel, "type": mtype, "offsets": offsets})

    dfc = r.rf("<i")[0]
    dframes = []
    for _ in range(dfc):
        df_jp = r.rt()
        df_en = r.rt()
        special = r.rf("<B")[0]
        cnt = r.rf("<i")[0]
        elems = []
        for _ in range(cnt):
            ft = r.rf("<B")[0]
            idx = r.ridx(r.mo_sz if ft == 1 else r.b_sz)
            elems.append((ft, idx))
        dframes.append({"jp": df_jp, "en": df_en, "special": special, "elems": elems})

    rbc = r.rf("<i")[0]
    rbs = []
    for _ in range(rbc):
        rb_jp = r.rt()
        rb_en = r.rt()
        bi = r.ridx(r.b_sz)
        rest = r.rf("<BHB9f5fB")
        rbs.append({"jp": rb_jp, "en": rb_en, "bone": bi, "rest": rest})

    jc = r.rf("<i")[0]
    joints = []
    for _ in range(jc):
        j_jp = r.rt()
        j_en = r.rt()
        jtype = r.rf("<B")[0]
        rba = r.ridx(r.rb_sz)
        rbb = r.ridx(r.rb_sz)
        rest = r.rf("<24f")
        joints.append({"jp": j_jp, "en": j_en, "type": jtype, "a": rba, "b": rbb, "rest": rest})

    assert r.pos == len(data), f"EOF mismatch {r.pos} != {len(data)}"
    return {
        "ver": r.ver, "g": r.g, "info": info, "verts": verts,
        "texs": texs, "mats": mats, "bones": bones, "morphs": morphs,
        "dframes": dframes, "rbs": rbs, "joints": joints,
    }
