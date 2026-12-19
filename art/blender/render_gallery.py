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
y = 0.0
rows = []
for f in files:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=os.path.join(MODELS, f + '.glb'))
    objs = sorted([o for o in bpy.data.objects if o not in before and o.type == 'MESH'], key=lambda o: o.name)
    s = SCALE.get(f, 1.0)
    x = 0.0
    depth = 0.0
    for o in objs:
        o.scale = (s, s, s)
        bpy.context.view_layer.update()
        bb = [o.matrix_world @ Vector(c) for c in o.bound_box]
        w = max(v.x for v in bb) - min(v.x for v in bb)
        d = max(v.y for v in bb) - min(v.y for v in bb)
        o.location.x += x - min(v.x for v in bb)
        o.location.y += y
        x += w + 2.0
        depth = max(depth, d)
    rows.append((y, x))
    y -= depth + 5.0
width = max(r[1] for r in rows)
cx, cy = width / 2, y / 2
kit.camera(sc, (cx, cy, 0), max(width, -y * 1.6) * 0.62, 1800, 1100)
kit.render(sc, out)
