"""Builds Millbrook's fixed-shape models in Blender and exports them as .glb files for the game.

Run with Blender 4.2+ (or the bpy module):
    blender --background --python art/blender/build_assets.py
    python art/blender/build_assets.py            (with `pip install bpy`)

Output goes to assets/models/. Each object in a .glb is one model; the game finds it by name.

Material names carry meaning for the game's shaders (they become vertex colours):
    tint      takes the per-instance colour (car paint, bus line colour, clothes)
    skin      takes the per-instance skin tone
    hair      takes the per-instance hair colour
    lit       glows at night (lamps, destination blinds)
    c_RRGGBB  a fixed colour
Axes: Blender +X is the model's front, +Z is up. Cars and service vehicles are centred on the origin;
buses, trams, cabs, vans and lorries have their front at x = 0 and extend backwards (-X).
"""
import bpy, bmesh, math, os, random, sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, '..', '..', 'assets', 'models'))

# ------------------------------------------------------------------ materials

_mats = {}

def lin(h):
    h = h.lstrip('#')
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92 for v in c) + (1.0,)

def M(name, col='#ffffff'):
    """A material. name is tint / skin / hair / lit, or a hex colour for a fixed colour."""
    if name.startswith('#'):
        col, name = name, 'c_' + name[1:].lower()
    key = name
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = lin(col)
    b.inputs['Roughness'].default_value = 0.8
    _mats[key] = m
    return m

TINT = lambda: M('tint')
SKIN = lambda: M('skin', '#d8a888')
HAIR = lambda: M('hair', '#4a3428')
LIT = lambda c='#ffe08a': M('lit', c)
GLASS = lambda: M('#3a4c60')
TYRE = lambda: M('#24262a')

# ------------------------------------------------------------------ geometry

class Model:
    """Collects boxes, cylinders and blobs for one model and makes a single mesh object."""
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.mats = []

    def _mi(self, m):
        if m not in self.mats:
            self.mats.append(m)
        return self.mats.index(m)

    def _faces(self, verts, faces, m):
        bv = [self.bm.verts.new(v) for v in verts]
        mi = self._mi(m)
        for f in faces:
            try:
                face = self.bm.faces.new([bv[i] for i in f])
                face.material_index = mi
            except ValueError:
                pass

    def box(self, cx, cy, z0, sx, sy, sz, m, rz=0.0, taper=0.0):
        """Axis box centred at (cx, cy), from z0 up by sz. taper narrows the top in x and y (metres)."""
        hx, hy = sx / 2, sy / 2
        c, s = math.cos(rz), math.sin(rz)
        def P(x, y, z):
            return (cx + x * c - y * s, cy + x * s + y * c, z)
        tx, ty = max(hx - taper, 0.01), max(hy - taper, 0.01)
        v = [P(-hx, -hy, z0), P(hx, -hy, z0), P(hx, hy, z0), P(-hx, hy, z0),
             P(-tx, -ty, z0 + sz), P(tx, -ty, z0 + sz), P(tx, ty, z0 + sz), P(-tx, ty, z0 + sz)]
        f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        self._faces(v, f, m)

    def wedge(self, x0, x1, y0, y1, z0, zf, zb, m):
        """A block whose top slopes from height zf at x1 (front) to zb at x0 (back): windscreens, bonnets."""
        v = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0), (x0, y0, zb), (x1, y0, zf), (x1, y1, zf), (x0, y1, zb)]
        f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        self._faces(v, f, m)

    def cyl(self, cx, cy, z0, r, h, m, n=8, axis='z', r2=None):
        r2 = r if r2 is None else r2
        ring0, ring1 = [], []
        for k in range(n):
            a = 2 * math.pi * (k + 0.5) / n
            ca, sa = math.cos(a), math.sin(a)
            if axis == 'z':
                ring0.append((cx + r * ca, cy + r * sa, z0)); ring1.append((cx + r2 * ca, cy + r2 * sa, z0 + h))
            else:  # along y: wheels. (cx, cy) is the centre of the near face, z0 the axle height
                ring0.append((cx + r * ca, cy, z0 + r * sa)); ring1.append((cx + r2 * ca, cy + h, z0 + r2 * sa))
        v = ring0 + ring1
        f = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))]
        f += [(k, (k + 1) % n, n + (k + 1) % n, n + k) for k in range(n)]
        self._faces(v, f, m)

    def blob(self, cx, cy, cz, rx, ry, rz, m, subdiv=1):
        tmp = bmesh.new()
        bmesh.ops.create_icosphere(tmp, subdivisions=subdiv, radius=1.0)
        v = [(cx + p.co.x * rx, cy + p.co.y * ry, cz + p.co.z * rz) for p in tmp.verts]
        f = [tuple(p.index for p in face.verts) for face in tmp.faces]
        tmp.free()
        self._faces(v, f, m)

    def wheels(self, xs, half_w, r=0.33, w=0.24):
        for x in xs:
            for s in (-1, 1):
                y = s * half_w - (w if s > 0 else 0)
                self.cyl(x, y, r, r, w, TYRE(), n=10, axis='y')
                hub = y + (w + 0.01 if s > 0 else -0.01)
                self.cyl(x, hub, r, r * 0.45, 0.01 * s, M('#b8bcc2'), n=8, axis='y')

    def done(self, coll, bevel=0.0):
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
        me = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(me)
        self.bm.free()
        for m in self.mats:
            me.materials.append(m)
        ob = bpy.data.objects.new(self.name, me)
        coll.objects.link(ob)
        if bevel > 0:
            md = ob.modifiers.new('bevel', 'BEVEL')
            md.width = bevel; md.segments = 1; md.limit_method = 'ANGLE'
        return ob

# ------------------------------------------------------------------ trees

def trees(coll):
    trunk, birch = M('#6b5240'), M('#dcd6cc')
    t = Model('tree_broad')                       # big round oak/sycamore
    t.cyl(0, 0, 0, 0.28, 2.6, trunk, n=6, r2=0.2)
    t.blob(0, 0, 4.4, 2.7, 2.7, 2.2, M('#5e8a45'))
    t.blob(1.0, -0.6, 3.6, 1.7, 1.7, 1.4, M('#6f9a4e'))
    t.blob(-0.9, 0.8, 4.9, 1.6, 1.6, 1.4, M('#6f9a4e'))
    t.done(coll)
    t = Model('tree_round')                       # smaller street/garden tree
    t.cyl(0, 0, 0, 0.18, 2.0, trunk, n=6)
    t.blob(0, 0, 3.3, 1.8, 1.8, 1.6, M('#86a85a'))
    t.blob(0.6, -0.4, 2.8, 1.1, 1.1, 1.0, M('#93ad64'))
    t.done(coll)
    t = Model('tree_birch')
    t.cyl(0, 0, 0, 0.13, 3.2, birch, n=6)
    t.blob(0, 0, 3.9, 1.1, 1.1, 1.6, M('#93ad64'))
    t.blob(-0.3, 0.2, 5.0, 0.8, 0.8, 1.0, M('#86a85a'))
    t.done(coll)
    t = Model('tree_conifer')
    t.cyl(0, 0, 0, 0.2, 1.4, trunk, n=6)
    t.cyl(0, 0, 1.0, 2.1, 3.4, M('#3f6b45'), n=7, r2=1.0)
    t.cyl(0, 0, 3.4, 1.6, 3.0, M('#4a7a4c'), n=7, r2=0.5)
    t.cyl(0, 0, 5.6, 1.0, 2.2, M('#558553'), n=7, r2=0.05)
    t.done(coll)
    t = Model('tree_poplar')
    t.cyl(0, 0, 0, 0.15, 1.5, trunk, n=6)
    t.blob(0, 0, 4.5, 1.2, 1.2, 3.4, M('#6f9a4e'))
    t.done(coll)

# ------------------------------------------------------------------ cars

def car_body(name, coll, length, width, kind):
    c = Model(name)
    L, W = length, width
    hw = W / 2
    tint = TINT()
    # lower body with soft taper at the top
    c.box(0, 0, 0.28, L, W, 0.55, tint, taper=0.04)
    if kind == 'hatch':
        c.wedge(-L / 2 + 0.05, L / 2 - 1.1, -hw + 0.12, hw - 0.12, 0.83, 1.42, 1.4, tint)
        c.wedge(-L / 2 + 0.1, L / 2 - 1.15, -hw + 0.1, hw - 0.1, 0.92, 1.3, 1.3, GLASS())
    elif kind == 'saloon':
        c.wedge(-L / 2 + 0.7, L / 2 - 1.2, -hw + 0.12, hw - 0.12, 0.83, 1.4, 1.38, tint)
        c.wedge(-L / 2 + 0.75, L / 2 - 1.25, -hw + 0.1, hw - 0.1, 0.92, 1.28, 1.28, GLASS())
    elif kind == 'estate':
        c.wedge(-L / 2 + 0.08, L / 2 - 1.2, -hw + 0.12, hw - 0.12, 0.83, 1.45, 1.47, tint)
        c.wedge(-L / 2 + 0.12, L / 2 - 1.25, -hw + 0.1, hw - 0.1, 0.92, 1.33, 1.35, GLASS())
        c.box(-0.4, -hw + 0.25, 1.47, 2.4, 0.06, 0.06, M('#2a2c30'))
        c.box(-0.4, hw - 0.25, 1.47, 2.4, 0.06, 0.06, M('#2a2c30'))
    elif kind == 'suv':
        c.box(0, 0, 0.28, L, W, 0.75, tint, taper=0.04)
        c.wedge(-L / 2 + 0.08, L / 2 - 1.05, -hw + 0.12, hw - 0.12, 1.03, 1.72, 1.74, tint)
        c.wedge(-L / 2 + 0.12, L / 2 - 1.1, -hw + 0.1, hw - 0.1, 1.1, 1.6, 1.62, GLASS())
        c.box(0, 0, 0.18, L + 0.06, W + 0.04, 0.22, M('#3a3d42'))
    else:  # mpv / small van-car
        c.wedge(-L / 2 + 0.05, L / 2 - 0.8, -hw + 0.12, hw - 0.12, 0.83, 1.55, 1.7, tint)
        c.wedge(-L / 2 + 0.1, L / 2 - 0.85, -hw + 0.1, hw - 0.1, 0.92, 1.45, 1.58, GLASS())
    # lights and bumpers
    for s in (-1, 1):
        c.box(L / 2 - 0.02, s * (hw - 0.3), 0.6, 0.06, 0.32, 0.14, LIT('#fff6dc'))
        c.box(-L / 2 + 0.02, s * (hw - 0.3), 0.62, 0.06, 0.3, 0.14, M('#c8302a'))
    c.box(L / 2 - 0.05, 0, 0.3, 0.14, W - 0.1, 0.22, M('#3a3d42'))
    c.box(-L / 2 + 0.05, 0, 0.3, 0.14, W - 0.1, 0.22, M('#3a3d42'))
    c.wheels([L / 2 - 0.85, -L / 2 + 0.8], hw, r=0.34 if kind != 'suv' else 0.38)
    return c

def cars(coll):
    for name, L, W, k in [('car_hatch', 4.0, 1.75, 'hatch'), ('car_saloon', 4.6, 1.8, 'saloon'), ('car_estate', 4.6, 1.8, 'estate'),
                          ('car_suv', 4.5, 1.9, 'suv'), ('car_mpv', 4.4, 1.8, 'mpv')]:
        car_body(name, coll, L, W, k).done(coll)

# ------------------------------------------------------------------ service and transport vehicles

def blue_bar(m, x, z, w=1.2):
    m.box(x, 0, z, 0.3, w, 0.14, M('#2f5fd0'))

def vehicles(coll):
    white, hivis, green = M('#f2f2ee'), M('#e6e94a'), M('#3fa560')
    red = M('#c8302a')
    # fire engine (centred, 8.5 m)
    v = Model('veh_fire')
    v.box(0.3, 0, 0.45, 8.0, 2.4, 2.55, red)
    v.wedge(2.7, 4.25, -1.18, 1.18, 1.6, 2.9, 3.0, red)
    v.box(3.6, 0, 1.6, 1.1, 2.42, 1.0, GLASS())
    v.box(-0.6, 0, 3.0, 6.6, 1.1, 0.22, M('#c9cdd2'))           # ladder
    for k in range(9):
        v.box(-3.6 + k * 0.75, 0, 3.22, 0.08, 1.0, 0.05, M('#c9cdd2'))
    v.box(0.3, -1.21, 1.0, 8.0, 0.04, 0.3, hivis)
    v.box(0.3, 1.21, 1.0, 8.0, 0.04, 0.3, hivis)
    for k in range(3):
        v.box(-2.6 + k * 1.7, -1.22, 1.5, 1.4, 0.04, 1.2, M('#a82822'))
        v.box(-2.6 + k * 1.7, 1.22, 1.5, 1.4, 0.04, 1.2, M('#a82822'))
    blue_bar(v, 3.5, 3.0, 1.6)
    v.wheels([2.8, -1.4, -2.6], 1.2, r=0.5, w=0.32)
    v.done(coll)
    # police car (centred)
    v = car_body('veh_police', coll, 4.6, 1.8, 'estate')
    v.box(0, -0.91, 0.45, 4.5, 0.03, 0.35, M('#2f5fd0'))
    v.box(0, 0.91, 0.45, 4.5, 0.03, 0.35, M('#2f5fd0'))
    for k in range(4):
        v.box(-1.55 + k * 1.05, -0.925, 0.45, 0.52, 0.03, 0.35, hivis)
        v.box(-1.55 + k * 1.05, 0.925, 0.45, 0.52, 0.03, 0.35, hivis)
    blue_bar(v, 0.0, 1.47, 1.1)
    v.done(coll)
    # ambulance (centred, 6 m)
    v = Model('veh_ambulance')
    v.box(-0.4, 0, 0.4, 4.4, 2.2, 2.5, M('#f3e83a'))
    v.box(2.3, 0, 0.4, 1.0, 2.0, 1.2, M('#f3e83a'))
    v.wedge(1.8, 2.9, -0.98, 0.98, 1.6, 1.9, 2.65, GLASS())
    for k in range(6):
        for s in (-1, 1):
            v.box(-2.3 + k * 0.75, s * 1.11, 1.0, 0.37, 0.03, 0.35, green if k % 2 == 0 else M('#2f5fd0'))
            v.box(-2.3 + k * 0.75 + 0.37, s * 1.11, 1.35, 0.37, 0.03, 0.35, M('#2f5fd0') if k % 2 == 0 else green)
    blue_bar(v, 1.5, 2.9, 1.5)
    v.wheels([1.9, -1.6], 1.05, r=0.38)
    v.done(coll)
    # hearse (centred, 5.4 m)
    v = Model('veh_hearse')
    v.box(0, 0, 0.28, 5.4, 1.85, 0.6, M('#1d1f24'))
    v.wedge(-2.6, 1.2, -0.85, 0.85, 0.88, 1.5, 1.55, M('#1d1f24'))
    v.box(-0.9, 0, 0.95, 3.2, 1.72, 0.5, M('#5c6470'))
    v.box(-0.9, 0, 1.2, 3.0, 0.4, 0.08, M('#c9b07a'))
    v.wheels([1.8, -1.8], 0.92)
    v.done(coll)
    # bin lorry (centred, 8.5 m)
    v = Model('veh_binlorry')
    v.box(3.1, 0, 0.45, 2.2, 2.45, 2.55, white)
    v.box(3.95, 0, 1.6, 0.5, 2.46, 1.1, GLASS())
    v.box(-0.9, 0, 0.6, 5.8, 2.4, 2.7, M('#4f9a52'), taper=0.08)
    v.box(-3.9, 0, 0.5, 0.6, 2.3, 2.6, M('#3d7a40'))
    v.box(-0.9, -1.21, 1.2, 5.6, 0.03, 0.25, hivis); v.box(-0.9, 1.21, 1.2, 5.6, 0.03, 0.25, hivis)
    v.box(3.1, 0, 3.0, 0.3, 0.6, 0.18, M('#f0a020'))
    v.wheels([3.0, -1.6, -2.8], 1.2, r=0.5, w=0.32)
    v.done(coll)

    tint = TINT()
    # single-deck bus, front at 0
    v = Model('veh_bus')
    v.box(-5.75, 0, 0.35, 11.5, 2.5, 2.7, tint, taper=0.05)
    v.box(-5.75, -1.255, 1.3, 10.6, 0.04, 1.05, GLASS()); v.box(-5.75, 1.255, 1.3, 10.6, 0.04, 1.05, GLASS())
    v.box(-0.05, 0, 0.7, 0.1, 2.3, 1.9, GLASS())
    v.box(-0.07, 0, 2.62, 0.08, 1.6, 0.32, LIT('#ffb43a'))
    v.box(-5.75, 0, 3.05, 9.0, 2.2, 0.12, white)
    v.box(-5.75, 0, 0.35, 11.52, 2.52, 0.35, M('#3a3d42'))
    v.wheels([-1.9, -8.8], 1.25, r=0.48, w=0.3)
    v.done(coll)
    # double-decker, front at 0
    v = Model('veh_dd')
    v.box(-5.6, 0, 0.35, 11.2, 2.5, 4.0, tint, taper=0.06)
    for z in (1.25, 2.85):
        v.box(-5.6, -1.255, z, 10.6, 0.04, 0.85, GLASS()); v.box(-5.6, 1.255, z, 10.6, 0.04, 0.85, GLASS())
    v.box(-0.05, 0, 0.75, 0.1, 2.3, 1.4, GLASS()); v.box(-0.05, 0, 2.85, 0.1, 2.3, 0.85, GLASS())
    v.box(-0.07, 0, 2.25, 0.08, 1.6, 0.35, LIT('#ffb43a'))
    v.box(-5.6, 0, 0.35, 11.22, 2.52, 0.35, M('#3a3d42'))
    v.box(-5.6, -1.26, 2.2, 11.0, 0.03, 0.18, white); v.box(-5.6, 1.26, 2.2, 11.0, 0.03, 0.18, white)
    v.wheels([-1.9, -8.6], 1.25, r=0.48, w=0.3)
    v.done(coll)
    # one tram car, front at 0, 14.4 m
    v = Model('veh_tram')
    v.box(-7.2, 0, 0.3, 14.0, 2.65, 0.8, tint)
    v.box(-7.2, 0, 1.1, 14.0, 2.65, 2.2, white, taper=0.06)
    v.box(-7.2, -1.33, 1.5, 13.0, 0.04, 1.2, GLASS()); v.box(-7.2, 1.33, 1.5, 13.0, 0.04, 1.2, GLASS())
    v.wedge(-0.6, 0.2, -1.2, 1.2, 0.3, 2.7, 3.3, GLASS())
    v.box(-7.2, 0, 3.3, 13.6, 2.4, 0.18, tint)
    v.box(-7.2, 0, 3.48, 2.4, 0.3, 0.35, M('#3a3d42'))
    v.box(-7.2, 0, 3.83, 0.08, 1.6, 0.7, M('#3a3d42'), rz=0.0)
    v.box(-7.2, 0, 4.5, 0.15, 1.8, 0.08, M('#3a3d42'))
    v.box(0.05, 0, 2.9, 0.08, 1.4, 0.28, LIT('#ffb43a'))
    v.done(coll)
    # black cab, front at 0, 4.6 m
    v = Model('veh_blackcab')
    v.box(-2.3, 0, 0.3, 4.6, 1.8, 0.7, tint, taper=0.05)
    v.wedge(-4.5, -1.25, -0.82, 0.82, 1.0, 1.85, 1.85, tint)
    v.wedge(-4.4, -1.3, -0.84, 0.84, 1.1, 1.72, 1.72, GLASS())
    v.box(-2.3, 0, 1.85, 0.4, 0.22, 0.16, LIT('#ffb43a'))
    v.box(-0.03, 0, 0.35, 0.08, 1.2, 0.35, M('#c9cdd2'))
    for s in (-1, 1):
        v.box(-0.02, s * 0.6, 0.65, 0.05, 0.25, 0.15, LIT('#fff6dc'))
    v.wheels([-0.85, -3.75], 0.9, r=0.36)
    v.done(coll)
    # minicab: a saloon with a roof sign, front at 0
    v = car_body('veh_minicab', coll, 4.4, 1.8, 'saloon')
    v.bm.verts.ensure_lookup_table()
    for p in v.bm.verts:
        p.co.x -= 2.2
    v.box(-2.4, 0, 1.4, 0.55, 0.25, 0.22, M('#e0b040'))
    v.done(coll)
    # delivery van, front at 0, 6.2 m
    v = Model('veh_van')
    v.box(-3.6, 0, 0.35, 5.0, 2.0, 2.3, white, taper=0.04)
    v.box(-3.6, -1.005, 1.0, 4.8, 0.03, 0.5, tint); v.box(-3.6, 1.005, 1.0, 4.8, 0.03, 0.5, tint)
    v.box(-0.55, 0, 0.35, 1.1, 1.95, 1.0, white)
    v.wedge(-1.1, -0.05, -0.95, 0.95, 1.35, 1.6, 2.6, GLASS())
    for s in (-1, 1):
        v.box(-0.02, s * 0.7, 0.75, 0.05, 0.3, 0.14, LIT('#fff6dc'))
    v.wheels([-0.9, -5.0], 1.0, r=0.38)
    v.done(coll)
    # articulated lorry, front at 0, 13.5 m
    v = Model('veh_lorry')
    v.box(-1.2, 0, 0.5, 2.3, 2.5, 2.7, tint, taper=0.06)
    v.box(-0.06, 0, 1.75, 0.1, 2.3, 1.0, GLASS())
    v.box(-1.2, 0, 3.2, 1.8, 2.2, 0.5, tint, taper=0.2)
    v.box(-7.9, 0, 1.05, 11.2, 2.55, 2.9, M('#d6d8dc'))
    v.box(-7.9, -1.285, 2.9, 11.0, 0.03, 0.5, tint); v.box(-7.9, 1.285, 2.9, 11.0, 0.03, 0.5, tint)
    v.box(-2.3, 0, 0.6, 1.2, 1.6, 0.3, M('#3a3d42'))
    v.wheels([-0.9, -11.0, -12.3], 1.25, r=0.5, w=0.32)
    v.done(coll)

# ------------------------------------------------------------------ people

def person(name, coll, h=1.75, build=1.0, uniform=None, hat=None, stick=False, skirt=False, bag=None, bike=False):
    p = Model(name)
    s = h / 1.75
    legs_m = M('#2f3644') if uniform is None else uniform.get('legs', M('#1f2430'))
    top_m = TINT() if uniform is None else uniform['top']
    leg_z = 0 if not bike else 0.55
    if bike:
        fr = M('#2a2c30')
        for x in (-0.55, 0.55):
            p.cyl(x, -0.02, 0.35, 0.34, 0.04, fr, n=10, axis='y')
        p.box(0, 0, 0.55, 1.1, 0.05, 0.06, fr)
        p.box(0.35, 0, 0.55, 0.05, 0.05, 0.5, fr)
        p.box(0.3, 0, 1.05, 0.05, 0.5, 0.05, fr)
        p.box(-0.2, 0, 0.6, 0.05, 0.05, 0.45, fr)
        p.box(-0.18, 0, 1.03, 0.25, 0.12, 0.06, fr)
    if not bike:
        if skirt:
            p.box(0, 0, 0.0, 0.16 * s, 0.26 * s, 0.5 * s, SKIN())
            p.box(0, 0, 0.45 * s, 0.26 * s, 0.34 * s, 0.4 * s, legs_m, taper=-0.03)
        else:
            for y in (-0.08, 0.08):
                p.box(0, y * s * build, 0, 0.15 * s, 0.13 * s, 0.85 * s, legs_m)
        p.box(0.02, 0, 0, 0.22 * s, 0.3 * s * build, 0.08, M('#2a2c30'))
        torso_z = 0.82 * s
    else:
        p.box(0.1, 0, 0.62, 0.12, 0.3, 0.45, legs_m, rz=0)
        torso_z = 1.05
    # torso and arms
    p.box(0, 0, torso_z, 0.24 * s, 0.38 * s * build, 0.58 * s, top_m, taper=0.02)
    for y in (-1, 1):
        p.box(0.0 if not bike else 0.12, y * 0.23 * s * build, torso_z + 0.06 * s, 0.11 * s, 0.1 * s, 0.5 * s, top_m)
        p.box(0.0 if not bike else 0.2, y * 0.23 * s * build, torso_z - 0.02 * s, 0.1 * s, 0.09 * s, 0.1 * s, SKIN())
    # head
    hz = torso_z + 0.6 * s
    p.box(0, 0, torso_z + 0.56 * s, 0.09 * s, 0.09 * s, 0.06 * s, SKIN())
    p.blob(0, 0, hz + 0.12 * s, 0.11 * s, 0.1 * s, 0.13 * s, SKIN(), subdiv=1)
    if hat is None:
        p.blob(-0.02 * s, 0, hz + 0.18 * s, 0.12 * s, 0.11 * s, 0.09 * s, HAIR(), subdiv=1)
    else:
        hat(p, hz, s)
    if uniform is not None and 'hivis' in uniform:
        for y in (-1, 1):
            p.box(0, y * 0.19 * s * build, torso_z + 0.15 * s, 0.25 * s, 0.02, 0.06, uniform['hivis'])
        p.box(0, 0, torso_z + 0.15 * s, 0.25 * s, 0.39 * s * build, 0.06, uniform['hivis'])
    if stick:
        p.box(0.22, 0.2, 0, 0.04, 0.04, 0.85, M('#6b5240'))
    if bag:
        p.box(-0.17 * s, 0, torso_z + 0.1 * s, 0.14 * s, 0.3 * s, 0.38 * s, M(bag))
    return p

def people(coll):
    person('ped_adult', coll).done(coll)
    person('ped_adult_skirt', coll, h=1.68, build=0.92, skirt=True).done(coll)
    person('ped_teen', coll, h=1.62, build=0.92, bag='#2a2c30').done(coll)
    person('ped_child', coll, h=1.2, build=0.95, bag='#c8382e').done(coll)
    person('ped_older', coll, h=1.66, stick=True).done(coll)
    # school uniform: tint is the blazer/jumper colour picked per school
    person('ped_pupil', coll, h=1.4, build=0.95, uniform={'top': TINT(), 'legs': M('#3a3f4a')}, bag='#2a2c30').done(coll)
    def bobby(p, hz, s):
        p.blob(0, 0, hz + 0.21 * s, 0.13 * s, 0.12 * s, 0.07 * s, M('#1d2330'))
        p.box(0.02, 0, hz + 0.12 * s, 0.26 * s, 0.24 * s, 0.04, M('#1d2330'))
    def helmet(col):
        def f(p, hz, s):
            p.blob(0, 0, hz + 0.19 * s, 0.13 * s, 0.13 * s, 0.1 * s, M(col))
        return f
    person('ped_police', coll, uniform={'top': M('#1d2330'), 'hivis': M('#e6e94a')}, hat=bobby).done(coll)
    person('ped_paramedic', coll, uniform={'top': M('#2f6b4f'), 'legs': M('#2f6b4f'), 'hivis': M('#e6e94a')}).done(coll)
    person('ped_firefighter', coll, build=1.1, uniform={'top': M('#2a2c30'), 'legs': M('#2a2c30'), 'hivis': M('#e6e94a')}, hat=helmet('#f2c230')).done(coll)
    person('ped_nurse', coll, h=1.68, uniform={'top': M('#3b6fb0'), 'legs': M('#3b6fb0')}).done(coll)
    person('ped_bincrew', coll, uniform={'top': M('#e9752a'), 'legs': M('#2f3644'), 'hivis': M('#f2f2ee')}).done(coll)
    person('ped_cyclist', coll, bike=True, hat=helmet('#3fa560')).done(coll)

# ------------------------------------------------------------------ props

def props(coll):
    p = Model('prop_streetlight')
    p.cyl(0, 0, 0, 0.09, 6.2, M('#3a3d42'), n=6, r2=0.06)
    p.box(0.45, 0, 6.1, 1.1, 0.18, 0.08, M('#3a3d42'))
    p.box(0.85, 0, 5.98, 0.45, 0.24, 0.14, M('#3a3d42'))
    p.box(0.85, 0, 5.93, 0.38, 0.18, 0.05, LIT('#fff2c8'))
    p.done(coll)
    p = Model('prop_bench')
    for x in (-0.7, 0.7):
        p.box(x, 0, 0, 0.06, 0.45, 0.45, M('#3a3d42'))
    p.box(0, 0, 0.42, 1.7, 0.42, 0.05, M('#8a6a4a'))
    p.box(0, 0.2, 0.47, 1.7, 0.05, 0.42, M('#8a6a4a'))
    p.done(coll)
    p = Model('prop_wheeliebin')
    p.box(0, 0, 0.04, 0.58, 0.7, 1.0, TINT(), taper=-0.02)
    p.box(0, 0, 1.04, 0.62, 0.74, 0.05, TINT())
    p.done(coll)
    p = Model('prop_postbox')
    p.cyl(0, 0, 0, 0.26, 1.4, M('#c8302a'), n=10)
    p.blob(0, 0, 1.4, 0.27, 0.27, 0.12, M('#c8302a'))
    p.box(0.24, 0, 1.05, 0.06, 0.2, 0.04, M('#1d1f24'))
    p.done(coll)
    p = Model('prop_trafficlight')
    p.cyl(0, 0, 0, 0.08, 2.4, M('#3a3d42'), n=6)
    p.box(0, 0, 2.3, 0.3, 0.32, 0.9, M('#1d1f24'))
    p.done(coll)

# ------------------------------------------------------------------ export

GROUPS = {'trees': trees, 'cars': cars, 'vehicles': vehicles, 'people': people, 'props': props}

def export(name, build):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _mats.clear()
    coll = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(coll)
    build(coll)
    path = os.path.join(OUT, name + '.glb')
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', export_apply=True, export_yup=True,
                              export_texcoords=False, export_attributes=False, export_extras=False)
    print('wrote', path, len(coll.objects), 'models')

if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    only = [a for a in sys.argv[sys.argv.index('--') + 1:]] if '--' in sys.argv else []
    for n, f in GROUPS.items():
        if not only or n in only:
            export(n, f)
