"""Renders a gallery of every model in assets/models/*.glb, one row per file.
    python art/blender/render_gallery.py OUT.png [files...]
"""
import bpy, math, os, sys
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.normpath(os.path.join(HERE, '..', '..', 'assets', 'models'))
sys.path.insert(0, HERE)
import millbrook_kit as kit

args = [a for a in sys.argv[1:] if not a.startswith('-')]
out = args[0] if args else '/tmp/gallery.png'
files = args[1:] or ['trees', 'cars', 'vehicles', 'people', 'props']
# people and props are small: draw them bigger so they read
SCALE = {'people': 3.0, 'props': 1.6}

sc, coll = kit.reset_scene()
sc.cycles.samples = 48
kit.big_ground(coll, -400, -400, 400, 400, '#c9d4bf')
# lay each file out as a row that runs straight across the picture: with the camera at yaw -45 the
# screen's right is (1, -1) on the ground and "up the picture" is (1, 1)
R = Vector((1, -1, 0)).normalized()
U = Vector((1, 1, 0)).normalized()
TURN = math.radians(160)            # models face +x: turn them so the front looks out towards the left
PAINT = ['#d9443a', '#2c5ea8', '#e9e9e6', '#4f9a72', '#e0b23a', '#8f979e', '#f08c3c', '#3c64b4', '#a050a0', '#40a8a0']
SKINS = ['#f5ccb0', '#e3ad87', '#c28c66', '#8c6142', '#5c3d2b']
HAIRS = ['#2a1c14', '#4d3322', '#8c6138', '#d9b373', '#9e4d29']
PER_ROW = 7

def hexcol(h):
    h = h.lstrip('#')
    return tuple(pow(int(h[i:i + 2], 16) / 255, 2.2) for i in (0, 2, 4)) + (1,)

def paint(o, k):
    # give each model a sample paint, clothes, skin and hair so the gallery isn't all white
    for slot in o.material_slots:
        m = slot.material
        if m is None: continue
        base = m.name.split('.')[0]
        pick = {'tint': PAINT, 'skin': SKINS, 'hair': HAIRS}.get(base)
        if pick is None: continue
        m2 = m.copy()
        bsdf = m2.node_tree.nodes.get('Principled BSDF') if m2.use_nodes else None
        if bsdf: bsdf.inputs['Base Color'].default_value = hexcol(pick[k % len(pick)])
        slot.material = m2

v = 0.0
rows = []
k = 0
for f in files:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=os.path.join(MODELS, f + '.glb'))
    objs = sorted([o for o in bpy.data.objects if o not in before and o.type == 'MESH'], key=lambda o: o.name)
    s = SCALE.get(f, 1.0)
    u = 0.0
    depth = 0.0
    for n_, o in enumerate(objs):
        if n_ > 0 and n_ % PER_ROW == 0:
            rows.append((v, u)); v += depth + 4.0; u = 0.0; depth = 0.0
        paint(o, k); k += 1
        o.scale = (s, s, s)
        o.rotation_mode = 'XYZ'
        o.rotation_euler.z += TURN
        bpy.context.view_layer.update()
        bb = [o.matrix_world @ Vector(c) for c in o.bound_box]
        cen = sum(bb, Vector()) / 8
        span = max((b - cen).dot(R) for b in bb) * 2
        dep = max((b - cen).dot(U) for b in bb) * 2
        target = R * (u + span / 2) - U * v
        o.location += Vector((target.x - cen.x, target.y - cen.y, 0))
        u += span + 1.5 * s
        depth = max(depth, dep)
    rows.append((v, u))
    v += depth + 4.0
width = max(r[1] for r in rows)
centre = R * (width / 2) - U * (v / 2)
kit.camera(sc, (centre.x, centre.y + 0, 2), max(width * 1.08, (0.6 * v + 6) / 0.555), 1800, 1000)
kit.render(sc, out)
