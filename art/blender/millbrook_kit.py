"""Millbrook building kit: procedural UK buildings for Blender (bpy).

Every building is built from a seed, so each placed building gets its own mix of
walls, roof shape and colour, windows, doors, porches, chimneys and garden bits.
Local axes: x along the street, -y is the front (facing the road), z up. Metres.
"""
import bpy, bmesh, math, random
from mathutils import Vector, Matrix

# ------------------------------------------------------------------ palette
# Clean, slightly desaturated colours. Linear values are derived from sRGB hex.

def hexcol(h):
    h = h.lstrip('#')
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92 for v in c) + (1.0,)

BRICK = ['#b5654a', '#a85a44', '#c27a5c', '#9c5a48', '#c98f6b', '#d9b48a']   # reds, then buff/yellow stock
RENDER = ['#f3efe6', '#ece4d4', '#dfe6e4', '#e9dcc9', '#d8dfd0', '#f0e2d0', '#cfd6dc']  # whites, creams, sage, pale blue
ROOF = {'slate': '#4a5260', 'slate2': '#565d6b', 'terracotta': '#b4573c', 'brown': '#7a4f3e',
        'grey': '#6d7178', 'charcoal': '#3b3f46'}
DOOR = ['#c8382e', '#1f3a5f', '#2f6b4f', '#1d1f24', '#e0b040', '#6b8fa3', '#7b3b5b', '#f2f2ee', '#3d6e7a']
FRAME = {'white': '#f4f4f0', 'anthracite': '#3a3d42', 'cream': '#ece6d6', 'oak': '#8a6a4a'}
CAR = ['#d9443a', '#2c5ea8', '#e9e9e6', '#2a2c30', '#8f979e', '#3d7a5c', '#e0b23a', '#6f3e8c']

_mats = {}

def mat(name, col, rough=0.85, metal=0.0, emit=None):
    key = (name, col, rough, metal)
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = hexcol(col) if isinstance(col, str) else col
    b.inputs['Roughness'].default_value = rough
    b.inputs['Metallic'].default_value = metal
    if name in ('officeglass', 'glass'):
        b.inputs['Specular IOR Level'].default_value = 0.25
    _mats[key] = m
    return m

def glass():
    return mat('glass', '#2b3c52', rough=0.12)

# ------------------------------------------------------------------ mesh helpers

class B:
    """Collects geometry for one building, then makes one object per material."""
    def __init__(self, name, at=(0, 0, 0), rot=0.0):
        self.name = name
        self.parts = {}   # material -> (verts, faces, bevel)
        self.m = Matrix.Translation(Vector(at)) @ Matrix.Rotation(rot, 4, 'Z')

    def _add(self, m, verts, faces, bevel):
        key = (m.name, bevel)
        if key not in self.parts:
            self.parts[key] = (m, [], [])
        _, V, F = self.parts[key]
        o = len(V)
        V.extend(self.m @ Vector(v) for v in verts)
        F.extend(tuple(i + o for i in f) for f in faces)

    def box(self, cx, cy, z0, sx, sy, sz, m, bevel=0.03, rz=0.0):
        hx, hy = sx / 2, sy / 2
        c, s = math.cos(rz), math.sin(rz)
        pts = [(-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)]
        pts = [(cx + x * c - y * s, cy + x * s + y * c) for x, y in pts]
        v = [(x, y, z0) for x, y in pts] + [(x, y, z0 + sz) for x, y in pts]
        f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        self._add(m, v, f, bevel)

    def poly(self, verts, faces, m, bevel=0.0):
        self._add(m, verts, faces, bevel)

    def cyl(self, cx, cy, z0, r, h, m, n=10, bevel=0.0):
        v = []
        for k in range(n):
            a = 2 * math.pi * k / n
            v.append((cx + r * math.cos(a), cy + r * math.sin(a), z0))
        for k in range(n):
            a = 2 * math.pi * k / n
            v.append((cx + r * math.cos(a), cy + r * math.sin(a), z0 + h))
        f = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))]
        f += [(k, (k + 1) % n, n + (k + 1) % n, n + k) for k in range(n)]
        self._add(m, v, f, bevel)

    def blob(self, cx, cy, cz, rx, ry, rz, m, subdiv=1):
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
        v = [(cx + p.co.x * rx, cy + p.co.y * ry, cz + p.co.z * rz) for p in bm.verts]
        f = [tuple(p.index for p in face.verts) for face in bm.faces]
        bm.free()
        self._add(m, v, f, 0.0)

    def done(self, coll):
        objs = []
        for (mname, bevel), (m, V, F) in self.parts.items():
            me = bpy.data.meshes.new(f'{self.name}_{mname}')
            me.from_pydata([tuple(v) for v in V], [], F)
            bm = bmesh.new(); bm.from_mesh(me)
            bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
            bm.to_mesh(me); bm.free()
            me.materials.append(m)
            ob = bpy.data.objects.new(me.name, me)
            if bevel > 0:
                md = ob.modifiers.new('bevel', 'BEVEL')
                md.width = bevel; md.segments = 2; md.limit_method = 'ANGLE'
                md.harden_normals = False
            for p in me.polygons:
                p.use_smooth = False
            coll.objects.link(ob)
            objs.append(ob)
        return objs

# ------------------------------------------------------------------ roofs

def gable_roof(b, x0, x1, d, eave, rise, m, wall_m, over=0.35, end_over=(True, True), y0=None):
    """Ridge along x. Front at y=-d/2. Gable end walls in wall_m."""
    yf, yb = -d / 2, d / 2
    ox0 = over if end_over[0] else 0.0
    ox1 = over if end_over[1] else 0.0
    t = 0.18
    for sgn in (-1, 1):  # front slope then back slope, as thin slabs
        ye = yf - over if sgn < 0 else yb + over
        drop = over * rise / (d / 2)
        v = [(x0 - ox0, ye, eave - drop), (x1 + ox1, ye, eave - drop), (x1 + ox1, 0, eave + rise), (x0 - ox0, 0, eave + rise)]
        v += [(x, y, z + t) for x, y, z in v]
        f = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
        b.poly(v, f, m, bevel=0.02)
    # ridge tile
    b.box((x0 + x1) / 2, 0, eave + rise + 0.05, x1 - x0 + ox0 + ox1, 0.28, 0.16, m, bevel=0.04)
    for x, on in ((x0, end_over[0]), (x1, end_over[1])):
        if on:
            b.poly([(x, yf, eave), (x, yb, eave), (x, 0, eave + rise)], [(0, 1, 2)], wall_m)

def hip_roof(b, x0, x1, d, eave, rise, m, over=0.35):
    w = x1 - x0
    t = 0.18
    drop = over * rise / (d / 2)
    X0, X1, Y0, Y1, Z = x0 - over, x1 + over, -d / 2 - over, d / 2 + over, eave - drop
    inset = min(d / 2 + over, (w + 2 * over) / 2 - 0.3)
    r0, r1 = X0 + inset, X1 - inset
    top = eave + rise
    v = [(X0, Y0, Z), (X1, Y0, Z), (X1, Y1, Z), (X0, Y1, Z), (r0, 0, top), (r1, 0, top)]
    vt = [(x, y, z + t) for x, y, z in v]
    f = [(0, 1, 5, 4), (2, 3, 4, 5), (3, 0, 4), (1, 2, 5), (0, 3, 2, 1)]
    b.poly(v, f, m, bevel=0.0)
    ft = [(6, 7, 11, 10), (8, 9, 10, 11), (9, 6, 10), (7, 8, 11)]
    b.poly(v + vt, ft + [(0, 1, 7, 6), (1, 2, 8, 7), (2, 3, 9, 8), (3, 0, 6, 9)], m, bevel=0.0)
    b.box((r0 + r1) / 2, 0, top + t - 0.02, max(r1 - r0, 0.3), 0.26, 0.12, m, bevel=0.03)

def flat_roof(b, x0, x1, y0, y1, z, m_top, m_edge, parapet=0.45):
    b.box((x0 + x1) / 2, (y0 + y1) / 2, z, x1 - x0 - 0.1, y1 - y0 - 0.1, 0.06, m_top, bevel=0)
    th = 0.25
    b.box((x0 + x1) / 2, y0 + th / 2, z, x1 - x0, th, parapet, m_edge, bevel=0.02)
    b.box((x0 + x1) / 2, y1 - th / 2, z, x1 - x0, th, parapet, m_edge, bevel=0.02)
    b.box(x0 + th / 2, (y0 + y1) / 2, z, th, y1 - y0, parapet, m_edge, bevel=0.02)
    b.box(x1 - th / 2, (y0 + y1) / 2, z, th, y1 - y0, parapet, m_edge, bevel=0.02)

def on_slope(b, x0, x1, t0, t1, d, eave, rise, m, over=0.35, lift=0.12, thick=0.06, front=True):
    """A panel lying on the front (or back) slope of a gable/hip roof. t = 0 at eave, 1 at ridge."""
    sgn = -1 if front else 1
    ye = sgn * (d / 2 + over)
    drop = over * rise / (d / 2)
    ze = eave - drop + 0.18
    def P(x, t, up):
        y = ye * (1 - t); z = ze + (eave + rise + 0.18 - ze) * t
        n = Vector((0, sgn * rise, (d / 2 + over))).normalized()
        return tuple(Vector((x, y, z)) + n * up)
    v = [P(x0, t0, lift), P(x1, t0, lift), P(x1, t1, lift), P(x0, t1, lift),
         P(x0, t0, lift + thick), P(x1, t0, lift + thick), P(x1, t1, lift + thick), P(x0, t1, lift + thick)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    b.poly(v, f, m, bevel=0.01)

# ------------------------------------------------------------------ facade parts

def window(b, x, z, w, h, y, face, style, frame_m, sill_m, side=False):
    """face=-1 for the front (y negative), +1 back. side: on an x face at position x, y is the along coord."""
    g = glass()
    def B(cx, cy, z0, sx, sy, sz, m, bev=0.01):
        if side:
            b.box(cy, cx, z0, sy, sx, sz, m, bevel=bev)
        else:
            b.box(cx, cy, z0, sx, sy, sz, m, bevel=bev)
    out = face
    fr = 0.09
    B(x, y + out * 0.03, z - fr, w + 2 * fr, 0.08, h + 2 * fr, frame_m)
    B(x, y + out * 0.07, z, w, 0.02, h, g, 0)
    if style == 'sash':
        B(x, y + out * 0.085, z + h * 0.5 - 0.03, w, 0.03, 0.06, frame_m, 0)
        for k in (1, 2):
            B(x - w / 2 + w * k / 3, y + out * 0.085, z, 0.035, 0.03, h, frame_m, 0)
    elif style == 'casement':
        B(x, y + out * 0.085, z, 0.06, 0.03, h, frame_m, 0)
        B(x, y + out * 0.085, z + h * 0.72, w, 0.03, 0.05, frame_m, 0)
    elif style == 'georgian':
        for k in (1, 2):
            B(x - w / 2 + w * k / 3, y + out * 0.085, z, 0.03, 0.03, h, frame_m, 0)
            B(x, y + out * 0.085, z + h * k / 3, w, 0.03, 0.03, frame_m, 0)
    elif style == 'modern':
        B(x - w / 6, y + out * 0.085, z, 0.05, 0.03, h, frame_m, 0)
    B(x, y + out * 0.12, z - fr - 0.07, w + 0.36, 0.22, 0.08, sill_m, 0.01)

def door(b, x, y, face, col, frame_m, style='panel', w=1.0, h=2.1):
    dm = mat('door', col, rough=0.5)
    b.box(x, y + face * 0.03, 0, w + 0.2, 0.08, h + 0.12, frame_m, bevel=0.01)
    b.box(x, y + face * 0.07, 0, w, 0.02, h, dm, bevel=0)
    if style == 'panel':
        b.box(x, y + face * 0.085, h * 0.62, w * 0.55, 0.02, h * 0.28, glass(), bevel=0)
    elif style == 'fanlight':
        b.box(x, y + face * 0.07, h + 0.12, w + 0.2, 0.06, 0.4, frame_m, bevel=0.01)
        b.box(x, y + face * 0.1, h + 0.16, w, 0.02, 0.3, glass(), bevel=0)
    elif style == 'slot':
        b.box(x + w * 0.28, y + face * 0.085, 0.25, 0.14, 0.02, h - 0.5, glass(), bevel=0)
    # step
    b.box(x, y + face * 0.25, -0.02, w + 0.5, 0.5, 0.17, mat('step', '#c9c6be'), bevel=0.02)

def chimney(b, x, y, base, top, wall_m, pots=2):
    b.box(x, y, base, 0.75, 0.6 + 0.3 * (pots - 1), top - base, wall_m, bevel=0.03)
    b.box(x, y, top, 0.85, 0.7 + 0.3 * (pots - 1), 0.12, mat('coping', '#bdb8ae'), bevel=0.02)
    pm = mat('pot', '#b65f3e')
    for k in range(pots):
        b.cyl(x, y - 0.15 * (pots - 1) + 0.3 * k, top + 0.12, 0.11, 0.35, pm, n=8)

def wheelie_bins(b, x, y, r):
    cols = ['#2b2d31', '#3d7a4a', '#2f5f9e', '#7a5232']
    r.shuffle(cols)
    for k in range(r.choice([1, 2, 3])):
        bm_ = mat('bin', cols[k], rough=0.6)
        b.box(x + k * 0.7, y, 0, 0.58, 0.7, 1.05, bm_, bevel=0.04)

def car(b, x, y, r, rz=0.0):
    c = mat('car', r.choice(CAR), rough=0.35)
    dark = mat('tyre', '#202226')
    ca, sa = math.cos(rz), math.sin(rz)
    def L(u, v):  # local car coords -> lot coords
        return x + u * ca - v * sa, y + u * sa + v * ca
    cx, cy = L(0, 0)
    b.box(cx, cy, 0.25, 4.1, 1.75, 0.65, c, bevel=0.12, rz=rz)
    gx, gy = L(-0.2, 0)
    b.box(gx, gy, 0.85, 2.2, 1.55, 0.55, glass(), bevel=0.1, rz=rz)
    tx, ty = L(-0.25, 0)
    b.box(tx, ty, 1.36, 1.9, 1.5, 0.08, c, bevel=0.03, rz=rz)
    for u in (-1.3, 1.3):
        for v in (-0.8, 0.8):
            wx, wy = L(u, v)
            b.box(wx, wy, 0.0, 0.65, 0.25, 0.6, dark, bevel=0.08, rz=rz)

def tree(b, x, y, r, scale=1.0, kind=None):
    kind = kind or r.choice(['round', 'round', 'tall', 'birch'])
    trunk = mat('trunk', '#6b5240' if kind != 'birch' else '#dcd6cc')
    greens = ['#6f9a4e', '#5e8a45', '#86a85a', '#4f7a43', '#93ad64']
    leaf = mat('leaf', r.choice(greens), rough=0.9)
    s = scale * r.uniform(0.85, 1.15)
    if kind == 'round':
        b.cyl(x, y, 0, 0.16 * s, 2.0 * s, trunk, n=6)
        b.blob(x, y, 3.2 * s, 1.7 * s, 1.7 * s, 1.5 * s, leaf, 1)
        b.blob(x + 0.6 * s, y - 0.4 * s, 2.7 * s, 1.1 * s, 1.1 * s, 1.0 * s, leaf, 1)
    elif kind == 'tall':
        b.cyl(x, y, 0, 0.14 * s, 1.6 * s, trunk, n=6)
        b.blob(x, y, 3.6 * s, 1.1 * s, 1.1 * s, 2.4 * s, leaf, 1)
    else:
        b.cyl(x, y, 0, 0.12 * s, 3.0 * s, trunk, n=6)
        b.blob(x, y, 3.6 * s, 1.0 * s, 1.0 * s, 1.5 * s, leaf, 1)
        b.blob(x - 0.3 * s, y + 0.2 * s, 4.6 * s, 0.7 * s, 0.7 * s, 0.9 * s, leaf, 1)

def hedge(b, x0, x1, y, h=1.0, w=0.7, rz=0.0):
    b.box((x0 + x1) / 2, y, 0, abs(x1 - x0), w, h, mat('hedge', '#4f7a43', rough=0.95), bevel=0.18)

def low_wall(b, x0, x1, y, m, h=0.7):
    b.box((x0 + x1) / 2, y, 0, abs(x1 - x0), 0.25, h, m, bevel=0.02)
    b.box((x0 + x1) / 2, y, h, abs(x1 - x0) + 0.05, 0.32, 0.08, mat('coping', '#bdb8ae'), bevel=0.01)

def fence(b, x0, x1, y, h=1.3, along_y=False):
    m = mat('fence', '#b08f6e', rough=0.9)
    if along_y:
        b.box(x0, (y + x1) / 2, 0, 0.08, abs(x1 - y), h, m, bevel=0.01)
    else:
        b.box((x0 + x1) / 2, y, 0, abs(x1 - x0), 0.08, h, m, bevel=0.01)

def ground(b, x0, y0, x1, y1, m, z=0.0, th=0.04):
    b.box((x0 + x1) / 2, (y0 + y1) / 2, z, abs(x1 - x0), abs(y1 - y0), th, m, bevel=0)

def lawn_m(r):
    return mat('lawn', r.choice(['#7fa857', '#78a052', '#86ad5e']), rough=0.95)

# ------------------------------------------------------------------ variations

def pick_walls(r, brick_bias=0.6):
    if r.random() < brick_bias:
        c = r.choice(BRICK)
        return mat('brick', c, 0.9), c
    c = r.choice(RENDER)
    return mat('render', c, 0.9), c

def pick_frames(r, modern_bias=0.3):
    k = 'anthracite' if r.random() < modern_bias else r.choice(['white', 'white', 'white', 'cream', 'oak'])
    return mat('frame_' + k, FRAME[k], 0.5), k

# ------------------------------------------------------------------ house types

FLOOR = 2.7

def house_body(b, x0, x1, d, floors, wall_m, r, frame_m, wstyle, door_x, door_col, door_style,
               front_windows, back_windows=None, bay=None, porch=None, sill_m=None):
    sill_m = sill_m or mat('sill', '#d9d4ca')
    eave = floors * FLOOR + 0.3
    b.box((x0 + x1) / 2, 0, 0, x1 - x0, d, eave, wall_m, bevel=0.03)
    # plinth
    b.box((x0 + x1) / 2, 0, 0, x1 - x0 + 0.06, d + 0.06, 0.35, mat('plinth', '#8c8a86'), bevel=0.01)
    ww, wh = {'sash': (0.95, 1.55), 'casement': (1.3, 1.2), 'georgian': (1.0, 1.4), 'modern': (1.7, 1.45)}[wstyle]
    for f in range(floors):
        zb = f * FLOOR + 0.9
        for x in front_windows:
            if f == 0 and bay and abs(x - bay) < 0.1:
                continue
            if f == 0 and abs(x - door_x) < 0.9:
                continue
            window(b, x, zb, ww, wh, -d / 2, -1, wstyle, frame_m, sill_m)
        for x in (back_windows if back_windows is not None else front_windows):
            window(b, x, zb, 1.2, 1.15, d / 2, 1, 'casement' if wstyle != 'modern' else 'modern', frame_m, sill_m)
    if bay is not None:
        bw, bd = 2.5, 0.85
        b.box(bay, -d / 2 - bd / 2, 0, bw, bd, 0.85, wall_m, bevel=0.02)
        b.box(bay, -d / 2 - bd / 2, 0.85, bw - 0.1, bd - 0.05, 1.55, glass(), bevel=0)
        for k in (-1, 0, 1):
            b.box(bay + k * (bw / 2 - 0.06) * (1 if k else 0), -d / 2 - bd + 0.06, 0.85, 0.12, 0.12, 1.55, frame_m, bevel=0)
        b.box(bay, -d / 2 - bd / 2, 0.85 + 1.55, bw + 0.15, bd + 0.15, 0.2, frame_m, bevel=0.02)
        b.box(bay, -d / 2 - bd / 2 + 0.05, 2.6, bw, bd, 0.35, mat('lead', '#5d6570', 0.6), bevel=0.06)
    if porch == 'box':
        pw, pd = 2.0, 1.4
        b.box(door_x, -d / 2 - pd / 2, 0, pw, pd, 2.5, wall_m, bevel=0.02)
        b.box(door_x, -d / 2 - pd / 2, 2.5, pw + 0.2, pd + 0.2, 0.3, mat('lead', '#5d6570', 0.6), bevel=0.05)
        door(b, door_x, -d / 2 - pd, -1, door_col, frame_m, door_style, w=0.95)
    else:
        door(b, door_x, -d / 2, -1, door_col, frame_m, door_style)
        if porch == 'canopy':
            b.box(door_x, -d / 2 - 0.45, 2.45, 1.7, 0.9, 0.14, mat('canopy', '#f4f4f0', 0.5), bevel=0.03)
        elif porch == 'gable':
            hm = mat('canopy', '#f4f4f0', 0.5)
            for s in (-1, 1):
                v = [(door_x + s * 0.95, -d / 2 - 1.0, 2.4), (door_x, -d / 2 - 1.0, 2.95), (door_x, -d / 2, 2.95), (door_x + s * 0.95, -d / 2, 2.4)]
                vt = [(x, y, z + 0.1) for x, y, z in v]
                b.poly(v + vt, [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)], hm, bevel=0.01)
    return eave


def detached(name, at, rot, seed, coll, lot_w=15.0, lot_d=30.0):
    r = random.Random(seed)
    b = B(name, at, rot)
    wall_m, wall_c = pick_walls(r, 0.55)
    frame_m, frame_k = pick_frames(r, 0.35)
    roof_k = r.choice(['slate', 'slate2', 'terracotta', 'brown', 'grey', 'charcoal'])
    roof_m = mat('roof_' + roof_k, ROOF[roof_k], 0.75)
    wstyle = 'modern' if frame_k == 'anthracite' and r.random() < 0.7 else r.choice(['casement', 'casement', 'georgian', 'sash'])
    roof_type = r.choice(['gable', 'hip', 'hip', 'cross'])
    w, d = r.choice([8.4, 9.0, 9.6]), r.choice([7.6, 8.2])
    x0, x1 = -w / 2 - 1.2, w / 2 - 1.2
    hy = -lot_d / 2 + 7.0 + d / 2
    sub = B(name + '_h', (0, 0, 0), 0)
    sub.m = b.m @ Matrix.Translation((0, hy, 0))
    door_x = x0 + w * r.choice([0.5, 0.38, 0.62])
    bay = r.choice([None, None, x0 + w * 0.22]) if roof_type != 'cross' else None
    porch = r.choice(['canopy', 'gable', 'box', None])
    door_col = r.choice(DOOR)
    fw = [x0 + w * 0.2, x0 + w * 0.8] + ([x0 + w * 0.5] if abs(door_x - (x0 + w * 0.5)) > 1 else [])
    eave = house_body(sub, x0, x1, d, 2, wall_m, r, frame_m, wstyle, door_x, door_col,
                      r.choice(['panel', 'slot', 'panel']), fw, bay=bay, porch=porch)
    rise = r.uniform(2.6, 3.4)
    if roof_type == 'gable':
        gable_roof(sub, x0, x1, d, eave, rise, roof_m, wall_m)
    else:
        hip_roof(sub, x0, x1, d, eave, rise, roof_m)
    if roof_type == 'cross':
        # front gable wing
        gx = x0 + w * 0.72 if door_x < x0 + w * 0.55 else x0 + w * 0.28
        gw = 3.6
        sub2 = B(name + '_w', (0, 0, 0), 0)
        sub2.m = sub.m @ Matrix.Translation((gx, -d / 2 - 0.6, 0)) @ Matrix.Rotation(math.pi / 2, 4, 'Z')
        sub2.box(0, 0, 0, 2.4, gw, eave, wall_m, bevel=0.03)
        gable_roof(sub2, -1.2, 1.2 + 0.0, gw, eave, rise * 0.9, roof_m, wall_m, end_over=(True, False))
        sub2.done(coll)
        window(sub, gx, 0.9, 1.4, 1.3, -d / 2 - 1.8, -1, wstyle if wstyle != 'sash' else 'casement', frame_m, mat('sill', '#d9d4ca'))
        window(sub, gx, 0.9 + FLOOR, 1.2, 1.2, -d / 2 - 1.8, -1, wstyle if wstyle != 'sash' else 'casement', frame_m, mat('sill', '#d9d4ca'))
    if r.random() < 0.6:
        cx = r.choice([x0 + 0.6, x1 - 0.6])
        chimney(sub, cx, 0.6 if roof_type == 'gable' else 0.0, eave, eave + rise + 0.9, wall_m if wall_c in BRICK else mat('brick', BRICK[0], 0.9), pots=r.choice([1, 2]))
    if r.random() < 0.4:
        n = r.choice([4, 6, 8])
        cols = n // 2
        pm = mat('solar', '#1c2a44', 0.25)
        sx = x0 + 0.8
        pw = min(1.05, (w - 2.4) / cols)
        for c in range(cols):
            for row in range(2):
                on_slope(sub, sx + c * pw + 0.03, sx + (c + 1) * pw - 0.03, 0.15 + row * 0.38, 0.5 + row * 0.38, d, eave, rise, pm, lift=0.05)
    elif r.random() < 0.4:
        for k in range(r.choice([1, 2])):
            xx = x0 + w * (0.3 + 0.4 * k)
            on_slope(sub, xx - 0.4, xx + 0.4, 0.45, 0.7, d, eave, rise, glass(), lift=0.02)
    # garage
    if r.random() < 0.5:
        gm = wall_m
        gw_ = 3.2
        gx0 = x1
        sub.box(gx0 + gw_ / 2, 0.4, 0, gw_, d - 0.8, 2.6, gm, bevel=0.03)
        sub.box(gx0 + gw_ / 2, 0.4, 2.6, gw_ + 0.2, d - 0.6, 0.18, mat('lead', '#5d6570', 0.6), bevel=0.04)
        gd = mat('gdoor', r.choice(['#f2f2ee', '#3a3d42', '#2f5f7e', '#8a6a4a']), 0.5)
        sub.box(gx0 + gw_ / 2, 0.4 - (d - 0.8) / 2 - 0.03, 0.05, 2.5, 0.06, 2.1, gd, bevel=0.01)
        for k in range(1, 5):
            sub.box(gx0 + gw_ / 2, 0.4 - (d - 0.8) / 2 - 0.07, 0.05 + k * 0.42, 2.5, 0.02, 0.03, mat('tyre', '#202226'), bevel=0)
    sub.done(coll)
    garden(b, r, lot_w, lot_d, hy, d, door_x, x1, wall_m)
    b.done(coll)


def garden(b, r, lot_w, lot_d, hy, d, door_x, drive_x, wall_m, drive=True, front_kind=None):
    lm = lawn_m(r)
    ground(b, -lot_w / 2, -lot_d / 2, lot_w / 2, lot_d / 2, lm)
    path = mat('path', '#d8d2c4', 0.9)
    ground(b, door_x - 0.6, -lot_d / 2, door_x + 0.6, hy - d / 2, path, z=0.04, th=0.02)
    dx = 0
    if drive:
        dm = mat('drive', r.choice(['#b9b5ac', '#a59f94', '#c4bcae']), 0.9)
        dx = min(drive_x + 1.8, lot_w / 2 - 1.8)
        ground(b, dx - 1.6, -lot_d / 2, dx + 1.6, hy - d / 2 + 6.5, dm, z=0.04, th=0.02)
        if r.random() < 0.65:
            car(b, dx, -lot_d / 2 + 4.6, r, rz=math.pi / 2)
    # patio at back
    ground(b, -lot_w / 2 + 1, hy + d / 2, lot_w / 2 - 1, hy + d / 2 + 3, mat('patio', '#cfc8ba', 0.9), z=0.04, th=0.02)
    front_kind = front_kind or r.choice(['hedge', 'wall', 'open', 'hedge', 'fence'])
    fy = -lot_d / 2 + 0.4
    gaps = [(door_x - 0.8, door_x + 0.8)]
    if drive:
        gaps.append((dx - 1.7, dx + 1.7))
    gaps.sort()
    segs, cur = [], -lot_w / 2 + 0.2
    for a, c in gaps:
        if a > cur + 0.4:
            segs.append((cur, a))
        cur = max(cur, c)
    if lot_w / 2 - 0.2 > cur + 0.4:
        segs.append((cur, lot_w / 2 - 0.2))
    wm2 = wall_m if r.random() < 0.5 else mat('brick', BRICK[1], 0.9)
    for a, c in segs:
        if front_kind == 'hedge':
            hedge(b, a, c, fy, 0.9, 0.6)
        elif front_kind == 'wall':
            low_wall(b, a, c, fy, wm2)
        elif front_kind == 'fence':
            b.box((a + c) / 2, fy, 0, c - a, 0.1, 0.9, mat('fence_g', '#5f6a6e', 0.7), bevel=0.01)
    # back fences
    fence(b, -lot_w / 2, lot_w / 2, lot_d / 2 - 0.05)
    fence(b, -lot_w / 2 + 0.05, hy + d / 2, lot_d / 2, along_y=True)
    if r.random() < 0.5:
        sx = r.uniform(-lot_w / 2 + 2, lot_w / 2 - 3)
        sm = mat('shed', r.choice(['#7d6a52', '#5f7f78', '#8c9aa0']), 0.9)
        b.box(sx, lot_d / 2 - 1.6, 0, 2.2, 1.8, 2.0, sm, bevel=0.02)
        b.box(sx, lot_d / 2 - 1.6, 2.0, 2.5, 2.1, 0.12, mat('felt', '#3b3f46'), bevel=0.02)
    if r.random() < 0.7:
        tree(b, r.uniform(-lot_w / 2 + 2, lot_w / 2 - 2), lot_d / 2 - r.uniform(3, 6), r, 1.0)
    if r.random() < 0.3:
        tree(b, -lot_w / 2 + 1.5, -lot_d / 2 + 2.5, r, 0.7, 'tall')
    wheelie_bins(b, door_x + 1.3 if door_x < 0 else door_x - 2.8, hy - d / 2 - 1.2, r)


def semi_pair(name, at, rot, seed, coll, lot_w=12.0, lot_d=30.0):
    """Two mirrored halves. They share the roof, but each owner has changed their half."""
    r = random.Random(seed)
    roof_k = r.choice(['slate', 'terracotta', 'brown', 'grey', 'slate2'])
    roof_m = mat('roof_' + roof_k, ROOF[roof_k], 0.75)
    base_wall, base_c = pick_walls(r, 0.6)
    roof_type = r.choice(['hip', 'gable', 'hip'])
    w, d = 6.0, 8.0
    rise = r.uniform(2.8, 3.3)
    hy = -lot_d / 2 + 6.5 + d / 2
    bay_shared = r.random() < 0.5
    for side in (-1, 1):
        rr = random.Random(seed * 7 + side)
        b = B(f'{name}_{side}', at, rot)
        b.m = b.m @ Matrix.Translation((side * lot_w / 2, 0, 0))
        sub = B(f'{name}_{side}h', (0, 0, 0), 0)
        sub.m = b.m @ Matrix.Translation((-side * lot_w / 2 + side * w / 2, hy, 0))
        wall_m = base_wall if rr.random() < 0.6 else mat('render', rr.choice(RENDER), 0.9)
        frame_m, frame_k = pick_frames(rr, 0.3)
        wstyle = 'modern' if frame_k == 'anthracite' else rr.choice(['casement', 'casement', 'sash'])
        door_x = side * (w / 2 - 1.0)       # doors at the outer ends
        fw = [-side * (w / 2 - 1.8), side * (w / 2 - 1.0)]
        bay = -side * (w / 2 - 1.8) if bay_shared else None
        porch = rr.choice(['canopy', 'gable', 'box', None])
        eave = house_body(sub, -w / 2, w / 2, d, 2, wall_m, rr, frame_m, wstyle, door_x, rr.choice(DOOR),
                          rr.choice(['panel', 'slot']), fw, bay=bay, porch=porch)
        x0, x1 = -w / 2, w / 2
        if roof_type == 'hip':
            # half of a hipped roof: hip on the outer end only
            over = 0.35
            drop = over * rise / (d / 2)
            Z = eave - drop
            Xo = side * (w / 2 + over); Xi = -side * w / 2
            Y0, Y1 = -d / 2 - over, d / 2 + over
            ro = Xo - side * (d / 2 + over)
            top = eave + rise
            v = [(Xi, Y0, Z), (Xo, Y0, Z), (Xo, Y1, Z), (Xi, Y1, Z), (ro, 0, top), (Xi, 0, top)]
            vt = [(x, y, z + 0.18) for x, y, z in v]
            f = [(0, 1, 4, 5), (2, 3, 5, 4), (1, 2, 4)]
            ft = [(6, 7, 10, 11), (8, 9, 11, 10), (7, 8, 10)]
            sub.poly(v + vt, f + ft + [(0, 6, 7, 1), (1, 7, 8, 2), (2, 8, 9, 3)], roof_m)
            sub.box((ro + Xi) / 2, 0, top + 0.12, abs(ro - Xi), 0.26, 0.12, roof_m, bevel=0.03)
        else:
            gable_roof(sub, x0, x1, d, eave, rise, roof_m, wall_m, end_over=(side < 0, side > 0))
        if side == 1:
            chimney(sub, -w / 2, 0.0, eave, eave + rise + 0.9, mat('brick', BRICK[0], 0.9), pots=4)
        if rr.random() < 0.4:
            pm = mat('solar', '#1c2a44', 0.25)
            for c in range(3):
                for row in range(2):
                    xx = -side * 0.2 - side * c * 1.0
                    on_slope(sub, min(xx, xx - side * 0.95), max(xx, xx - side * 0.95), 0.15 + row * 0.38, 0.5 + row * 0.38, d, eave, rise, pm, lift=0.05)
        sub.done(coll)
        garden(b, rr, lot_w, lot_d, hy, d, door_x + side * (w / 2) - side * w / 2 + (-side * lot_w / 2 + side * w / 2),
               side * 3 - 1.8, wall_m)
        b.done(coll)


def terrace_row(name, at, rot, seed, coll, n=8, unit=5.0, lot_d=26.0):
    """Victorian terrace: one long slate roof, each house personalised."""
    r = random.Random(seed)
    base_c = r.choice(BRICK[:4])
    base_wall = mat('brick', base_c, 0.9)
    roof_m = mat('roof_slate', ROOF['slate'], 0.75)
    d = 9.0
    hy = -lot_d / 2 + 3.2 + d / 2
    rise = 2.6
    total = n * unit
    for i in range(n):
        rr = random.Random(seed * 101 + i)
        cx = -total / 2 + unit * (i + 0.5)
        b = B(f'{name}_{i}', at, rot)
        b.m = b.m @ Matrix.Translation((cx, 0, 0))
        sub = B(f'{name}_{i}h', (0, 0, 0), 0)
        sub.m = b.m @ Matrix.Translation((0, hy, 0))
        painted = rr.random() < 0.3
        wall_m = mat('render', rr.choice(RENDER), 0.9) if painted else base_wall
        upvc = rr.random() < 0.45
        frame_m, frame_k = (pick_frames(rr, 0.35) if upvc else (mat('frame_white', FRAME['white'], 0.5), 'white'))
        wstyle = 'sash' if not upvc else ('modern' if frame_k == 'anthracite' else 'casement')
        mirror = 1 if i % 2 == 0 else -1
        door_x = mirror * (unit / 2 - 0.95)
        bay = -mirror * 0.8 if rr.random() < 0.8 else None
        fw = [-mirror * 0.8, door_x] if True else []
        eave = house_body(sub, -unit / 2, unit / 2, d, 2, wall_m, rr, frame_m, wstyle, door_x, rr.choice(DOOR),
                          'fanlight' if not upvc else rr.choice(['panel', 'fanlight']), [-mirror * 0.8, mirror * (unit / 2 - 0.95)],
                          back_windows=[-mirror * 1.0], bay=bay, porch=None)
        gable_roof(sub, -unit / 2, unit / 2, d, eave, rise, roof_m, wall_m, end_over=(i == 0, i == n - 1))
        if i % 2 == 1:
            chimney(sub, -unit / 2, 0.0, eave, eave + rise + 1.0, base_wall, pots=4)
        if rr.random() < 0.3:
            on_slope(sub, -0.5, 0.5, 0.35, 0.65, d, eave, rise, glass(), lift=0.02, front=rr.random() < 0.5)
        if rr.random() < 0.25:
            pm = mat('solar', '#1c2a44', 0.25)
            for c in range(3):
                on_slope(sub, -1.6 + c * 1.07, -0.6 + c * 1.07, 0.2, 0.55, d, eave, rise, pm, lift=0.05, front=False)
        if rr.random() < 0.25:  # satellite dish
            sub.cyl(unit / 2 - 0.6, -d / 2 - 0.15, eave - 1.0, 0.32, 0.08, mat('dish', '#e6e6e2', 0.4), n=10)
        # rear outrigger
        sub.box(-mirror * 1.0 + mirror * 0.0, d / 2 + 2.0, 0, 2.6, 4.0, 2.9, base_wall, bevel=0.03)
        sub.box(-mirror * 1.0, d / 2 + 2.0, 2.9, 2.8, 4.2, 0.18, mat('felt', '#3b3f46'), bevel=0.03)
        sub.done(coll)
        # tiny front garden + low wall, back yard
        lm = lawn_m(rr)
        ground(b, -unit / 2, -lot_d / 2, unit / 2, lot_d / 2, lm)
        ground(b, door_x - 0.6, -lot_d / 2, door_x + 0.6, hy - d / 2, mat('tiles', rr.choice(['#c9b8a0', '#b8a08a', '#d8d2c4']), 0.8), z=0.04, th=0.02)
        if door_x > 0:
            low_wall(b, -unit / 2, door_x - 0.7, -lot_d / 2 + 0.3, base_wall, h=0.6)
        else:
            low_wall(b, door_x + 0.7, unit / 2, -lot_d / 2 + 0.3, base_wall, h=0.6)
        if rr.random() < 0.35:
            hedge(b, -mirror * 0.9 - 0.9, -mirror * 0.9 + 0.9, -lot_d / 2 + 1.0, 0.9, 0.6)
        wheelie_bins(b, -mirror * 1.4 - 0.5, -lot_d / 2 + 1.5, rr)
        fence(b, -unit / 2, unit / 2, lot_d / 2 - 0.05, h=1.8)
        fence(b, unit / 2 - 0.05, hy + d / 2, lot_d / 2, h=1.8, along_y=True)
        if rr.random() < 0.3:
            tree(b, rr.uniform(-1.5, 1.5), lot_d / 2 - 2.5, rr, 0.75)
        b.done(coll)


def flats(name, at, rot, seed, coll, w=24.0, d=13.0, floors=4, lot_d=30.0):
    r = random.Random(seed)
    b = B(name, at, rot)
    brick_c = r.choice(BRICK)
    wall_m = mat('brick', brick_c, 0.9)
    accent_m = mat('clad', r.choice(['#e8e3d8', '#4b5a66', '#d27a4a', '#6f8f7a', '#e0b65a', '#9aa7b3']), 0.6)
    frame_m = mat('frame_anthracite', FRAME['anthracite'], 0.5)
    hy = -lot_d / 2 + 6 + d / 2
    sub = B(name + 'h', (0, 0, 0), 0)
    sub.m = b.m @ Matrix.Translation((0, hy, 0))
    H = floors * 3.0 + 0.4
    sub.box(0, 0, 0, w, d, H, wall_m, bevel=0.04)
    # cladded top floor / stair core
    core_x = r.choice([-w / 4, 0, w / 4])
    sub.box(core_x, -d / 2 - 0.2, 0, 3.2, 0.5, H + 1.0, accent_m, bevel=0.04)
    for f in range(floors):
        z = f * 3.0 + 0.9
        bays = int(w // 4)
        for k in range(bays):
            x = -w / 2 + (k + 0.5) * w / bays
            if abs(x - core_x) < 2.2:
                continue
            for face, y in ((-1, -d / 2), (1, d / 2)):
                window(sub, x, z, 1.9, 1.6, y, face, 'modern', frame_m, mat('sill', '#9aa0a6'))
            if f > 0 and k % 2 == 0:  # balcony with glass balustrade
                sub.box(x, -d / 2 - 0.75, z - 0.95, 2.6, 1.5, 0.18, mat('slab', '#d9d6cf'), bevel=0.02)
                sub.box(x, -d / 2 - 1.47, z - 0.77, 2.6, 0.06, 1.0, mat('balglass', '#9fb9c8', 0.1), bevel=0)
                sub.box(x, -d / 2 - 1.47, z + 0.2, 2.6, 0.08, 0.05, frame_m, bevel=0)
    for f in range(floors):
        for k in range(int(d // 4)):
            y = -d / 2 + (k + 0.5) * d / int(d // 4)
            for xs in (-1, 1):
                window(sub, xs * w / 2, f * 3.0 + 0.9, 1.4, 1.5, y, xs, 'modern', frame_m, mat('sill', '#9aa0a6'), side=True)
    door(sub, core_x, -d / 2 - 0.45, -1, '#3a3d42', frame_m, 'slot', w=1.6, h=2.4)
    sub.box(core_x, -d / 2 - 1.5, 2.7, 3.8, 2.2, 0.2, accent_m, bevel=0.03)
    flat_roof(sub, -w / 2, w / 2, -d / 2, d / 2, H, mat('rooftop', '#9a9c9f'), accent_m if r.random() < 0.5 else wall_m)
    if r.random() < 0.6:
        pm = mat('solar', '#1c2a44', 0.25)
        for k in range(6):
            sub.box(-w / 2 + 2.5 + k * 2.2, 1.0, H + 0.1, 1.8, 3.0, 0.15, pm, bevel=0.01)
    sub.done(coll)
    lm = lawn_m(r)
    ground(b, -w / 2 - 4, -lot_d / 2, w / 2 + 4, lot_d / 2, lm)
    ground(b, core_x - 1.0, -lot_d / 2, core_x + 1.0, hy - d / 2, mat('path', '#d8d2c4'), z=0.04, th=0.02)
    pk = mat('asphalt', '#5a5e63', 0.9)
    ground(b, -w / 2 - 4, hy + d / 2 + 1, w / 2 + 4, lot_d / 2, pk, z=0.04, th=0.02)
    for k in range(7):
        x = -w / 2 - 1 + k * 3.2
        if r.random() < 0.6:
            car(b, x + 1.4, lot_d / 2 - 3.0, r, rz=math.pi / 2)
    for k in range(3):
        tree(b, -w / 2 - 2 + k * (w + 4) / 2, -lot_d / 2 + 2.5, r, 1.0)
    # bin store
    b.box(w / 2 + 2.0, hy - d / 2 + 1, 0, 2.5, 3.5, 1.6, mat('timber', '#8a6a4a', 0.9), bevel=0.03)
    b.done(coll)


def shop(name, at, rot, seed, coll, unit=6.5, lot_d=22.0, first=False, last=False):
    """High-street unit: shopfront with fascia, 1-2 floors of flats above, varied parapets and roofs."""
    r = random.Random(seed)
    b = B(name, at, rot)
    d = 12.0
    hy = -lot_d / 2 + 2 + d / 2
    sub = B(name + 'h', (0, 0, 0), 0)
    sub.m = b.m @ Matrix.Translation((0, hy, 0))
    floors = r.choice([2, 3, 3])
    wall_m, wall_c = pick_walls(r, 0.55)
    frame_m = mat('frame_white', FRAME['white'], 0.5) if r.random() < 0.7 else mat('frame_anthracite', FRAME['anthracite'], 0.5)
    H = 4.0 + (floors - 1) * 3.0
    sub.box(0, 0, 0, unit, d, H, wall_m, bevel=0.03)
    # shopfront
    brand = r.choice(['#2f6b4f', '#1f3a5f', '#c8382e', '#e0b040', '#3a3d42', '#7b3b5b', '#3d6e7a', '#d27a4a', '#f2f2ee'])
    bm_ = mat('brand', brand, 0.45)
    sub.box(0, -d / 2 - 0.12, 0, unit - 0.3, 0.25, 4.0, bm_, bevel=0.02)
    sub.box(0, -d / 2 - 0.25, 0.5, unit - 1.0, 0.04, 2.6, glass(), bevel=0)
    sub.box(0, -d / 2 - 0.27, 0.45, unit - 0.9, 0.06, 0.08, frame_m, bevel=0)
    sub.box(r.choice([-1, 1]) * (unit / 2 - 1.2), -d / 2 - 0.27, 0.05, 1.1, 0.06, 2.5, mat('door', '#1d1f24', 0.5), bevel=0)
    # fascia board with a light sign strip
    sub.box(0, -d / 2 - 0.32, 3.15, unit - 0.4, 0.2, 0.75, bm_, bevel=0.03)
    sub.box(0, -d / 2 - 0.43, 3.33, (unit - 1.6) * r.uniform(0.5, 0.9), 0.03, 0.35, mat('signtext', '#f6f3ea' if brand not in ('#f2f2ee', '#e0b040') else '#1d1f24', 0.5), bevel=0)
    if r.random() < 0.45:
        aw = mat('awning', r.choice(['#c8382e', '#2f6b4f', '#1f3a5f', '#e0b040', '#ece4d4']), 0.8)
        v = [(-unit / 2 + 0.3, -d / 2 - 0.3, 3.0), (unit / 2 - 0.3, -d / 2 - 0.3, 3.0), (unit / 2 - 0.3, -d / 2 - 1.9, 2.4), (-unit / 2 + 0.3, -d / 2 - 1.9, 2.4)]
        vt = [(x, y, z + 0.06) for x, y, z in v]
        sub.poly(v + vt, [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)], aw)
    ws = r.choice(['sash', 'sash', 'casement', 'georgian'])
    for f in range(1, floors):
        z = 4.0 + (f - 1) * 3.0 + 0.7
        for x in (-unit / 4, unit / 4):
            window(sub, x, z, 1.0, 1.6, -d / 2, -1, ws, frame_m, mat('sill', '#d9d4ca'))
            window(sub, x, z, 1.1, 1.3, d / 2, 1, 'casement', frame_m, mat('sill', '#d9d4ca'))
    top = r.choice(['gable', 'parapet', 'flat', 'dutch'])
    if top == 'gable':
        gable_roof(sub, -unit / 2, unit / 2, d, H, 3.2, mat('roof_slate', ROOF['slate'], 0.75), wall_m, end_over=(first, last))
    elif top == 'dutch':
        # shaped front gable facing the street, ridge front-to-back
        s2 = B(name + 'g', (0, 0, 0), 0)
        s2.m = sub.m @ Matrix.Rotation(math.pi / 2, 4, 'Z')
        gable_roof(s2, -d / 2, d / 2, unit, H, 3.0, mat('roof_slate', ROOF['slate2'], 0.75), wall_m, over=0.05)
        s2.done(coll)
        sub.box(0, -d / 2 + 0.1, H, unit, 0.3, 2.2, wall_m, bevel=0.03)
        sub.box(0, -d / 2 + 0.1, H + 2.2, 2.0, 0.3, 1.0, wall_m, bevel=0.03)
        window(sub, 0, H + 0.4, 0.9, 1.2, -d / 2 - 0.05, -1, 'sash', frame_m, mat('sill', '#d9d4ca'))
    else:
        flat_roof(sub, -unit / 2, unit / 2, -d / 2, d / 2, H, mat('rooftop', '#9a9c9f'), wall_m, parapet=0.9 if top == 'parapet' else 0.4)
        if top == 'parapet':
            sub.box(0, -d / 2 + 0.1, H + 0.9, unit + 0.1, 0.4, 0.18, mat('coping', '#bdb8ae'), bevel=0.02)
    sub.done(coll)
    pave = mat('pave', '#d4d0c8', 0.9)
    ground(b, -unit / 2, -lot_d / 2, unit / 2, hy - d / 2, pave)
    ground(b, -unit / 2, hy + d / 2, unit / 2, lot_d / 2, mat('yard', '#a9a59c', 0.9))
    fence(b, -unit / 2, unit / 2, lot_d / 2 - 0.05, h=1.8)
    b.done(coll)


def office(name, at, rot, seed, coll, w=22.0, d=16.0, lot_d=30.0):
    r = random.Random(seed)
    b = B(name, at, rot)
    floors = r.choice([4, 5, 6])
    hy = -lot_d / 2 + 7 + d / 2
    sub = B(name + 'h', (0, 0, 0), 0)
    sub.m = b.m @ Matrix.Translation((0, hy, 0))
    H = floors * 3.6
    gl = mat('officeglass', r.choice(['#2c4258', '#30545c', '#3a4656']), 0.25, 0.0)
    sub.box(0, 0, 0, w - 0.4, d - 0.4, H, gl, bevel=0.0)
    fin = mat('fin', r.choice(['#e8e3d8', '#c9cdd2', '#3a3d42', '#c98f6b']), 0.55)
    for f in range(floors + 1):
        sub.box(0, 0, f * 3.6 - 0.2, w, d, 0.4, fin, bevel=0.02)
    for k in range(int(w // 1.6) + 1):
        x = -w / 2 + k * w / int(w // 1.6)
        sub.box(x, -d / 2 - 0.1, 0, 0.18, 0.5, H, fin, bevel=0.01)
    for k in range(int(d // 1.6) + 1):
        y = -d / 2 + k * d / int(d // 1.6)
        sub.box(-w / 2 - 0.1, y, 0, 0.5, 0.18, H, fin, bevel=0.01)
    sub.box(w / 4, 0, H + 0.2, 6.0, 5.0, 2.4, mat('plant', '#9a9c9f'), bevel=0.04)
    sub.box(0, -d / 2 - 1.5, 3.4, 7.0, 3.0, 0.3, fin, bevel=0.04)
    sub.done(coll)
    ground(b, -w / 2 - 3, -lot_d / 2, w / 2 + 3, lot_d / 2, mat('plaza', '#cbc6bc', 0.9))
    for k in range(4):
        x = -w / 2 + k * w / 3
        b.box(x, -lot_d / 2 + 2.2, 0, 2.6, 1.2, 0.5, mat('planter', '#5d6570'), bevel=0.05)
        tree(b, x, -lot_d / 2 + 2.2, r, 0.8, 'tall')
    b.done(coll)

# ------------------------------------------------------------------ streets

def road(coll, x0, x1, y, width=7.3, pave_w=2.4, along='x'):
    b = B('road', (0, 0, 0), 0)
    am = mat('asphalt', '#55595f', 0.92)
    pm = mat('pave', '#d4d0c8', 0.9)
    km = mat('kerb', '#b9b6af', 0.85)
    lm = mat('roadline', '#f2f2ee', 0.6)
    if along == 'x':
        ground(b, x0, y - width / 2, x1, y + width / 2, am, z=-0.02, th=0.04)
        for s in (-1, 1):
            yc = y + s * (width / 2 + pave_w / 2)
            ground(b, x0, yc - pave_w / 2, x1, yc + pave_w / 2, pm, z=0.0, th=0.12)
            b.box((x0 + x1) / 2, y + s * (width / 2 + 0.08), 0, x1 - x0, 0.16, 0.14, km, bevel=0.02)
        x = x0 + 1
        while x < x1 - 3:
            b.box(x + 1.5, y, 0.02, 3.0, 0.14, 0.01, lm, bevel=0)
            x += 9.0
        # streetlights on the far pavement
        post = mat('post', '#3a3d42', 0.5)
        x = x0 + 8
        while x < x1:
            for s in (-1, 1):
                yy = y + s * (width / 2 + 0.5)
                b.cyl(x + (0 if s > 0 else 15), yy, 0.1, 0.08, 6.0, post, n=6)
                b.box(x + (0 if s > 0 else 15), yy - s * 0.5, 5.9, 0.3, 1.2, 0.18, post, bevel=0.02)
            x += 30
    else:
        ground(b, y - width / 2, x0, y + width / 2, x1, am, z=-0.02, th=0.04)
        for s in (-1, 1):
            xc = y + s * (width / 2 + pave_w / 2)
            ground(b, xc - pave_w / 2, x0, xc + pave_w / 2, x1, pm, z=0.0, th=0.12)
        yv = x0 + 1
        while yv < x1 - 3:
            b.box(y, yv + 1.5, 0.02, 0.14, 3.0, 0.01, lm, bevel=0)
            yv += 9.0
    b.done(coll)

# ------------------------------------------------------------------ scene

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _mats.clear()
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = 48
    sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 4
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.exposure = -0.3
    w = bpy.data.worlds.new('w'); sc.world = w
    w.use_nodes = True
    bg = w.node_tree.nodes['Background']
    bg.inputs['Color'].default_value = hexcol('#cfe0ee')
    bg.inputs['Strength'].default_value = 0.9
    sun = bpy.data.lights.new('sun', 'SUN')
    sun.energy = 4.2
    sun.angle = math.radians(4)
    sun.color = hexcol('#fff1dc')[:3]
    so = bpy.data.objects.new('sun', sun)
    so.rotation_euler = (math.radians(54), math.radians(0), math.radians(-28))
    sc.collection.objects.link(so)
    coll = bpy.data.collections.new('city'); sc.collection.children.link(coll)
    return sc, coll

def big_ground(coll, x0, y0, x1, y1, col='#9bb57a'):
    b = B('field', (0, 0, 0), 0)
    ground(b, x0, y0, x1, y1, mat('field', col, 0.95), z=-0.06, th=0.04)
    b.done(coll)

def camera(sc, target, scale, w=1600, h=1000, yaw=-45, pitch=55):
    cam = bpy.data.cameras.new('cam')
    cam.type = 'ORTHO'; cam.ortho_scale = scale
    cam.clip_end = 2000
    co = bpy.data.objects.new('cam', cam)
    co.rotation_euler = (math.radians(pitch), 0, math.radians(yaw))
    fwd = co.rotation_euler.to_matrix() @ Vector((0, 0, -1))
    co.location = Vector(target) - fwd * 400
    sc.collection.objects.link(co)
    sc.camera = co
    sc.render.resolution_x = w; sc.render.resolution_y = h
    return co

def render(sc, path):
    sc.render.filepath = path
    sc.render.image_settings.file_format = 'PNG'
    bpy.ops.render.render(write_still=True)


def park(coll, x0, y0, x1, y1, seed):
    r = random.Random(seed)
    b = B('park', (0, 0, 0), 0)
    ground(b, x0, y0, x1, y1, mat('parkgrass', '#7aa553', 0.95))
    pm = mat('gravel', '#e2d8c2', 0.95)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    ground(b, x0, cy - 1.2, x1, cy + 1.2, pm, z=0.04, th=0.02)
    ground(b, cx - 1.2, y0, cx + 1.2, y1, pm, z=0.04, th=0.02)
    b.cyl(cx, cy, 0.04, 3.2, 0.06, pm, n=20)
    b.cyl(cx, cy, 0.1, 1.6, 0.5, mat('stone', '#bdb8ae'), n=16)
    b.cyl(cx, cy, 0.55, 1.4, 0.02, mat('water', '#6fa3c0', 0.1), n=16)
    for k in range(10):
        tx = r.uniform(x0 + 3, x1 - 3); ty = r.uniform(y0 + 3, y1 - 3)
        if abs(tx - cx) < 3 or abs(ty - cy) < 3:
            continue
        tree(b, tx, ty, r, 1.2)
    bench = mat('bench', '#8a6a4a', 0.8)
    for s_ in (-1, 1):
        b.box(cx + s_ * 7, cy - 1.8, 0, 1.8, 0.5, 0.45, bench, bevel=0.03)
        b.box(cx + s_ * 7, cy - 2.0, 0.45, 1.8, 0.1, 0.5, bench, bevel=0.02)
    hedge(b, x0, x1, y1 - 0.4, 0.8, 0.6)
    b.done(coll)


def bus_shelter(coll, x, y, rot=0.0):
    b = B('shelter', (x, y, 0), rot)
    fr = mat('post', '#3a3d42', 0.5)
    b.box(0, 0, 0, 3.6, 1.3, 0.05, mat('pave', '#d4d0c8'), bevel=0)
    b.box(0, 0.6, 0.1, 3.4, 0.06, 2.2, mat('balglass', '#9fb9c8', 0.1), bevel=0)
    for xx in (-1.7, 1.7):
        b.box(xx, 0, 0.1, 0.08, 1.3, 2.4, fr, bevel=0)
    b.box(0, 0, 2.5, 3.8, 1.5, 0.12, fr, bevel=0.03)
    b.box(2.3, -0.5, 0, 0.1, 0.1, 2.8, fr, bevel=0)
    b.box(2.3, -0.5, 2.6, 0.5, 0.05, 0.5, mat('busflag', '#c8382e', 0.5), bevel=0.02)
    b.done(coll)
