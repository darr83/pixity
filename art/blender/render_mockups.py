import sys, math, time
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import millbrook_kit as kit

OUT = sys.argv[1] if len(sys.argv) > 1 else '/tmp/out'
which = sys.argv[2].split(',') if len(sys.argv) > 2 else ['grid', 'street', 'high', 'close']
samples = int(sys.argv[3]) if len(sys.argv) > 3 else 48
scale = float(sys.argv[4]) if len(sys.argv) > 4 else 1.0
PI = math.pi

def go(name, build, target, ortho, w=1600, h=1000):
    sc, coll = kit.reset_scene()
    sc.cycles.samples = samples
    build(coll)
    kit.camera(sc, target, ortho, int(w * scale), int(h * scale))
    t = time.time()
    kit.render(sc, f'{OUT}/{name}.png')
    print(name, 'rendered in', round(time.time() - t), 's', flush=True)

def grid(coll):
    # 4 x 3 detached / semis, each from its own seed
    kit.big_ground(coll, -150, -150, 200, 220)
    seeds = [11, 23, 37, 41, 58, 64, 72, 89, 95, 103, 117, 131]
    for i, s in enumerate(seeds):
        cx, cy = (i % 4) * 17.0, (i // 4) * 33.0
        if i in (2, 5, 11):
            kit.semi_pair(f's{i}', (cx, cy, 0), 0, s, coll, lot_w=8.0)
        else:
            kit.detached(f'd{i}', (cx, cy, 0), 0, s, coll)

def street(coll):
    kit.big_ground(coll, -250, -200, 300, 200)
    kit.road(coll, -110, 130, 0)
    # north side: houses face the road (fronts visible)
    x = -95
    kit.terrace_row('t1', (x + 20, 18, 0), 0, 5, coll, n=8)
    x += 42
    for k in range(2):
        kit.semi_pair(f'sp{k}', (x + 12, 20, 0), 0, 200 + k, coll)
        x += 24
    for k in range(4):
        kit.detached(f'dn{k}', (x + 7.5, 20, 0), 0, 300 + k, coll)
        x += 15.5
    # south side: backs and gardens toward the camera
    x = -95
    for k in range(3):
        kit.detached(f'ds{k}', (x + 7.5, -20, 0), PI, 400 + k, coll)
        x += 15.5
    kit.flats('fl', (x + 16, -20, 0), PI, 7, coll)
    x += 34
    for k in range(3):
        kit.semi_pair(f'ss{k}', (x + 12, -20, 0), PI, 500 + k, coll)
        x += 24
    kit.terrace_row('t2', (x + 22, -18, 0), PI, 9, coll, n=8)

def high(coll):
    kit.big_ground(coll, -200, -150, 250, 150)
    kit.road(coll, -90, 110, 0, pave_w=4.0)
    x = -60
    for k in range(10):
        kit.shop(f'sh{k}', (x + 3.25, 15.2, 0), 0, 600 + k, coll, first=k == 0, last=k == 9)
        x += 6.5
    kit.office('of', (x + 15, 21, 0), 0, 3, coll)
    kit.flats('fl2', (-80, 21, 0), 0, 12, coll, floors=5, w=22)
    kit.park(coll, -60, -40, 5, -5.7, 3)
    kit.bus_shelter(coll, 20, -6.0, math.pi)
    kit.shop('ss0', (40, -15.2, 0), PI, 700, coll, first=True)
    kit.shop('ss1', (33.5, -15.2, 0), PI, 701, coll)
    kit.shop('ss2', (27, -15.2, 0), PI, 702, coll, last=True)

def close(coll):
    kit.big_ground(coll, -150, -150, 150, 150)
    kit.road(coll, -55, 55, 0)
    kit.terrace_row('t1', (-12, 18, 0), 0, 21, coll, n=6)
    kit.semi_pair('sp', (24, 20, 0), 0, 211, coll)

scenes = {
    'grid': (grid, (26, 36, 0), 112),
    'street': (street, (5, 0, 0), 118),
    'high': (high, (2, 6, 0), 105),
    'close': (close, (4, 14, 0), 62),
}
for n in which:
    f, tgt, o = scenes[n]
    go(n, f, tgt, o)
