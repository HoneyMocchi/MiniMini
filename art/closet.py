# 미니밍 코스튬을 Blender(Cycles)로 렌더합니다.
#   blender -b --factory-startup -P art/closet.py -- <출력 폴더> [이름,이름] [샘플 수]
# 좌표: 카메라는 정면 직교이고 640px = 6.4단위입니다. 화면의 (px, py)는 x = (px-320)/100, z = (320-py)/100 입니다.
# 몸은 원화 윤곽을 돌려 만든 대역입니다. 홀드아웃이라 그림에는 남지 않지만, 뒤로 돌아간 부분을 가리고 색을 반사합니다.
import bpy, sys, math, random
from mathutils import Vector, Matrix
args = sys.argv[sys.argv.index('--') + 1:]
OUT = args[0]; ONLY = args[1].split(',') if len(args) > 1 and args[1] != 'all' else None; SPP = int(args[2]) if len(args) > 2 else 96
random.seed(7)
# 원화에서 잰 몸의 반폭(py: px)
PROF = [(129, 0), (133, 24), (137, 38), (145, 58), (153, 77), (161, 91), (169, 105), (185, 127), (201, 144), (217, 159.5), (233, 172.5), (249, 184), (265, 195), (281, 204), (297, 211.5), (313, 217.5), (329, 222), (353, 226), (377, 227.5), (401, 224), (425, 218), (449, 206), (465, 193), (481, 176), (497, 152), (513, 128), (530, 60), (534, 0)]
DEPTH = .92
def rad(z):
    py = 320 - z * 100
    for (a, ra), (b, rb) in zip(PROF, PROF[1:]):
        if a <= py <= b: return (ra + (rb - ra) * (py - a) / (b - a)) / 100
    return 0
def front(x, z):   # 그 자리의 몸 앞면 y(카메라는 -y 쪽)
    r = rad(z); return -DEPTH * math.sqrt(max(0, r * r - x * x))

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    s.render.engine = 'CYCLES'; s.cycles.samples = SPP; s.cycles.use_denoising = True
    try:
        p = bpy.context.preferences.addons['cycles'].preferences; p.compute_device_type = 'OPTIX'; p.get_devices()
        for d in p.devices: d.use = d.type == 'OPTIX'
        s.cycles.device = 'GPU'
    except Exception as e: print('GPU 없이 렌더합니다', e)
    s.render.resolution_x = s.render.resolution_y = 640; s.render.film_transparent = True
    s.render.image_settings.file_format = 'PNG'; s.render.image_settings.color_mode = 'RGBA'
    s.view_settings.view_transform = 'Standard'; s.view_settings.look = 'None'
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); s.collection.objects.link(cam)
    cam.data.type = 'ORTHO'; cam.data.ortho_scale = 6.4; cam.location = (0, -12, 0); cam.rotation_euler = (math.pi / 2, 0, 0); s.camera = cam
    return s

def light(kind):
    s = bpy.context.scene
    for o in [o for o in s.objects if o.type == 'LIGHT']: bpy.data.objects.remove(o)
    w = bpy.data.worlds.new('w'); s.world = w; w.use_nodes = True
    bg = w.node_tree.nodes['Background']
    def area(loc, size, power, col):
        l = bpy.data.lights.new('a', 'AREA'); l.size = size; l.energy = power; l.color = col
        o = bpy.data.objects.new('a', l); s.collection.objects.link(o); o.location = loc
        o.rotation_euler = (Vector((0, 0, .3)) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    if kind == 'day':
        bg.inputs[0].default_value = (1, .86, .78, 1); bg.inputs[1].default_value = .58
        area((-3, -7, 6), 5, 430, (1, .96, .9)); area((4, -6, 1), 5, 95, (1, .9, .86)); area((0, -3, -5), 5, 130, (1, .5, .3))
    else:
        bg.inputs[0].default_value = (.62, .55, .86, 1); bg.inputs[1].default_value = .42
        area((-6, -4, 1.2), 2.5, 420, (1, .6, .3)); area((3.5, -6, 5), 4, 260, (.72, .74, 1)); area((0, -4, -5), 4, 150, (1, .45, .4))

def mat(name, col, rough=.65, metal=0, sheen=0, sss=0, bump=None, alpha=1, coat=0, emit=0):
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; b = nt.nodes['Principled BSDF']
    def lin(c): return tuple((v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4) for v in c)
    rgb = lin([int(col[i:i + 2], 16) / 255 for i in (1, 3, 5)]) if isinstance(col, str) else None
    if rgb: b.inputs['Base Color'].default_value = (*rgb, 1)
    b.inputs['Roughness'].default_value = rough; b.inputs['Metallic'].default_value = metal; b.inputs['Alpha'].default_value = alpha
    b.inputs['Sheen Weight'].default_value = sheen; b.inputs['Coat Weight'].default_value = coat
    b.inputs['Subsurface Weight'].default_value = sss; b.inputs['Subsurface Radius'].default_value = (.25, .12, .08)
    if emit: b.inputs['Emission Color'].default_value = (*rgb, 1); b.inputs['Emission Strength'].default_value = emit
    if bump:
        kind, scale, strength = bump
        tc = nt.nodes.new('ShaderNodeTexCoord'); mp = nt.nodes.new('ShaderNodeMapping'); bp = nt.nodes.new('ShaderNodeBump')
        if kind == 'noise': t = nt.nodes.new('ShaderNodeTexNoise'); t.inputs['Scale'].default_value = scale; h = t.outputs[0]
        else: t = nt.nodes.new('ShaderNodeTexWave'); t.wave_type = 'BANDS' if kind == 'band' else 'RINGS'; t.bands_direction = 'Z' if kind == 'band' else t.bands_direction; t.rings_direction = 'Z'; t.inputs['Scale'].default_value = scale; t.inputs['Distortion'].default_value = 1.2; h = t.outputs[1]
        bp.inputs['Strength'].default_value = strength; bp.inputs['Distance'].default_value = .04
        nt.links.new(tc.outputs['Object'], mp.inputs[0]); nt.links.new(mp.outputs[0], t.inputs[0]); nt.links.new(h, bp.inputs['Height']); nt.links.new(bp.outputs[0], b.inputs['Normal'])
    return m
def vcol(m, layer='c'):   # 꼭짓점 색을 바탕색으로
    nt = m.node_tree; a = nt.nodes.new('ShaderNodeVertexColor'); a.layer_name = layer
    nt.links.new(a.outputs[0], nt.nodes['Principled BSDF'].inputs['Base Color']); return m
def srgb(h): return [((v / 12.92) if v <= .04045 else ((v + .055) / 1.055) ** 2.4) for v in (int(h[i:i + 2], 16) / 255 for i in (1, 3, 5))]

def obj(name, verts, faces, m, smooth=True):
    me = bpy.data.meshes.new(name); me.from_pydata(verts, [], faces); me.update()
    if smooth: me.polygons.foreach_set('use_smooth', [True] * len(me.polygons))
    if m: me.materials.append(m)
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); return o
def lathe(name, pts, m, seg=96, depth=1.0):   # (반지름, z) 목록을 돌립니다
    v = [(r * math.cos(2 * math.pi * i / seg), r * math.sin(2 * math.pi * i / seg) * depth, z) for r, z in pts for i in range(seg)]
    f = [(j * seg + i, j * seg + (i + 1) % seg, (j + 1) * seg + (i + 1) % seg, (j + 1) * seg + i) for j in range(len(pts) - 1) for i in range(seg)]
    return obj(name, v, f, m)
def tube(name, path, r, m, closed=True, seg=20, flat=1.0, up=None):   # 길을 따라가는 관. flat < 1이면 바깥쪽으로 납작합니다
    n = len(path); v = []
    for i in range(n):
        p = Vector(path[i]); a = Vector(path[(i - 1) % n] if closed or i else path[i]); b = Vector(path[(i + 1) % n] if closed or i < n - 1 else path[i])
        t = (b - a).normalized(); u = Vector(up or (0, 0, 1)); s = t.cross(u).normalized(); u = s.cross(t).normalized()
        rr = r(i / n) if callable(r) else r
        for k in range(seg):
            q = 2 * math.pi * k / seg; v.append(p + s * math.cos(q) * rr * flat + u * math.sin(q) * rr)
    m2 = n if closed else n - 1
    f = [(i * seg + k, i * seg + (k + 1) % seg, ((i + 1) % n) * seg + (k + 1) % seg, ((i + 1) % n) * seg + k) for i in range(m2) for k in range(seg)]
    if not closed: f += [tuple(range(seg)), tuple((n - 1) * seg + k for k in range(seg))]
    return obj(name, v, f, m)
def ball(loc, r, m, scale=(1, 1, 1), name='ball'):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, radius=r, location=loc); o = bpy.context.object; o.scale = scale; o.name = name
    bpy.ops.object.shade_smooth(); o.data.materials.append(m); return o
def fur(o, length=.07, count=5000, child=12, thick=.006):
    o.modifiers.new('fur', 'PARTICLE_SYSTEM'); st = o.particle_systems[0].settings
    st.type = 'HAIR'; st.count = count; st.hair_length = length; st.child_type = 'INTERPOLATED'; st.rendered_child_count = child
    st.brownian_factor = .012; st.roughness_1 = .01; st.roughness_2 = .02; st.root_radius = thick * 100; st.tip_radius = thick * 25; st.radius_scale = .01; st.material = 1
def paint(o, fn):
    a = o.data.color_attributes.new('c', 'FLOAT_COLOR', 'POINT')
    for i, v in enumerate(o.data.vertices): a.data[i].color = (*fn(v.co), 1)
def group(objs, matrix):
    for o in objs: o.matrix_world = matrix @ o.matrix_world
    bpy.context.view_layer.update()
def about(center, rx=0, ry=0, rz=0):
    c = Matrix.Translation(center); return c @ Matrix.Rotation(math.radians(ry), 4, 'Y') @ Matrix.Rotation(math.radians(rx), 4, 'X') @ Matrix.Rotation(math.radians(rz), 4, 'Z') @ c.inverted()
def ringpath(z, grow=1.0, seg=128, tilt=0, dip=0):   # 몸을 두르는 고리. dip만큼 앞쪽이 내려와 둥글게 감긴 것이 정면에서도 보입니다
    out = []
    for i in range(seg):
        a = 2 * math.pi * i / seg; h = z + tilt * math.cos(a) + dip * math.sin(a); R = rad(h) * grow
        out.append((R * math.cos(a), R * DEPTH * math.sin(a), h))
    return out

RAIN = ['#ff8a65', '#ffc857', '#6ee7b7', '#60c5fa', '#a78bfa', '#f472b6']
def rainbow(t):
    t = (t % 1) * 6; i = int(t); f = t - i; a, b = srgb(RAIN[i % 6]), srgb(RAIN[(i + 1) % 6]); return [x + (y - x) * f for x, y in zip(a, b)]

# ── 코스튬 ──
def party():
    pts = [(.74 * (1 - t) + .02, 1.62 + 1.2 * t) for t in [i / 40 for i in range(41)]]
    c = lathe('cone', pts, vcol(mat('cone', None, .55)))
    paint(c, lambda p: rainbow((p.z - 1.62) / 1.2 * 1.1 + math.atan2(p.y, p.x) / (2 * math.pi)) if (math.atan2(p.y, p.x) / (2 * math.pi) * 3 + (p.z - 1.62) * 2.2) % 1 > .32 else srgb('#fff7ee'))
    top = ball((0, 0, 2.84), .17, mat('pom', '#fbeee0', .9, sheen=.4, emit=.05)); fur(top, .07, 2600, 10, .004)
    trim = [ball((.76 * math.cos(a), .76 * math.sin(a), 1.62), .1, bpy.data.materials['pom']) for a in (2 * math.pi * i / 22 for i in range(22))]
    return [c, top, *trim], Matrix.Translation((.05, -.45, .02)) @ about((0, 0, 1.6), 12, 9)
def straw():
    m = mat('straw', '#ecc57c', .7, bump=('ring', 5.5, .8)); m2 = mat('dome', '#efcb86', .7, bump=('band', 6, .8))
    brim = lathe('brim', [(.7, 1.62), (1.1, 1.6), (1.5, 1.55), (1.9, 1.47), (2.0, 1.45), (2.02, 1.42), (1.98, 1.4), (1.5, 1.49), (1.1, 1.54), (.7, 1.56)], m)
    dome = lathe('dome', [(1.12, 1.55), (1.12, 1.75), (1.08, 2.02), (.98, 2.24), (.8, 2.38), (.5, 2.46), (.2, 2.48), (.001, 2.485)], m2)
    band = lathe('band', [(1.13, 1.6), (1.155, 1.62), (1.15, 1.86), (1.12, 1.87)], mat('ribbon', '#ee6f86', .5, sheen=.4))
    return [brim, dome, band], Matrix.Translation((.02, -.5, .1)) @ about((0, 0, 1.6), 17, 8)
def beanie():
    m = mat('knit', '#5f9fe8', .85, sheen=.5, bump=('band', 5, 1.0))
    c = lathe('cap', [(1.62 * math.cos(t) ** .72 if t < 1.56 else .001, 1.22 + .92 * math.sin(t)) for t in [math.pi / 2 * k / 32 for k in range(33)]], m, depth=.98)
    cuff = lathe('cuff', [(1.6, .98), (1.7, .99), (1.76, 1.06), (1.77, 1.2), (1.74, 1.33), (1.66, 1.38), (1.58, 1.37)], None, seg=192, depth=.98)
    for v in cuff.data.vertices:   # 골지
        a = math.atan2(v.co.y, v.co.x); k = 1 + .012 * math.cos(a * 44); v.co.x *= k; v.co.y *= k
    cuff.data.materials.append(mat('cuff', '#fdf1e4', .85, sheen=.5))
    pom = ball((0, 0, 2.3), .28, mat('pom', '#fbeee0', .9, sheen=.4, emit=.05)); fur(pom, .1, 5000, 10, .004)
    return [c, cuff, pom], Matrix.Translation((.04, -.12, .03)) @ about((0, 0, 1.2), 7, 6)
def headphone():
    path = []
    for i in range(65):
        a = math.pi * i / 64; path.append((2.1 * math.cos(a), -.25, 0.3 + 1.78 * math.sin(a) ** .8))
    band = tube('band', path, .1, mat('band', '#c9b8f2', .4, coat=.4), closed=False, flat=2.2, up=(0, 1, 0))
    out = [band]
    for s in (-1, 1):   # 컵은 정면에서 둥근 면이 보이게 앞으로 돌립니다
        q = Matrix.Translation((s * 2.0, -.95, .02)) @ Matrix.Rotation(s * -.62, 4, 'Z')
        for r, off, col, thick in ((.56, 0, 'pad', .3), (.52, .14, 'cup', .3)):
            m = mat('pad', '#4a3b63', .8) if col == 'pad' else mat('cup', '#8b6af0', .3, coat=.6)
            o = ball((0, 0, 0), r, m); o.matrix_world = q @ Matrix.Translation((s * off, 0, 0)) @ Matrix.Diagonal((thick, .95, 1, 1)); out.append(o)
        o = tube('ring', [(s * .27, .28 * math.cos(a), .28 * math.sin(a)) for a in (2 * math.pi * i / 48 for i in range(48))], .035, mat('led', '#7ff0d0', .3, emit=1), up=(1, 0, .01)); o.matrix_world = q; out.append(o)
    group(out, about((0, 0, .2), 0, 0, 0))
    return out, Matrix.Identity(4)
def flowers():
    out = []; cols = ['#ff8a65', '#ffc857', '#f472b6', '#8fb8ff', '#c3a5ff', '#fff6ee']
    pts = ringpath(1.32, 1.06, 22, .08, .3)
    out.append(tube('vine', ringpath(1.31, 1.05, 128, .08, .3), .06, mat('vine', '#7da957', .7)))
    leaf = mat('leaf', '#8fbf63', .7, sheen=.2)
    for i, p in enumerate(pts):
        p = Vector(p); n = Vector((p.x, p.y / DEPTH ** 2, .45)).normalized(); q = n.to_track_quat('Z', 'Y').to_matrix().to_4x4(); q.translation = p + n * .06
        big = i % 2 == 0; r = .2 if big else .12; c = mat('petal', cols[i % 6 if not big else (i // 2) % 6], .6, sheen=.4, sss=.15)
        for k in range(5):
            a = 2 * math.pi * k / 5 + i; o = ball((0, 0, 0), r * .62, c, (1, .78, .32)); o.matrix_world = q @ Matrix.Rotation(a, 4, 'Z') @ Matrix.Translation((r * .72, 0, 0)) @ Matrix.Rotation(-.25, 4, 'Y') @ Matrix.Diagonal((1, .78, .32, 1)); out.append(o)
        o = ball((0, 0, 0), r * .36, mat('core', '#ffd76a' if i % 12 != 2 else '#e98d4a', .7)); o.matrix_world = q @ Matrix.Translation((0, 0, .03)); out.append(o)
        if not big:
            for sgn in (-1, 1):
                o = ball((0, 0, 0), .15, leaf, (1.5, .55, .2)); o.matrix_world = q @ Matrix.Translation((0, sgn * .16, -.05)) @ Matrix.Rotation(sgn * 1.2, 4, 'Z') @ Matrix.Diagonal((1.5, .55, .2, 1)); out.append(o)
    return out, Matrix.Identity(4)
def crown():
    seg = 160; gold = mat('gold', '#f6b93b', .24, 1, coat=.3); R = .82
    top = lambda a: 2.0 + .42 * (abs(((a / (2 * math.pi) * 7) % 1) - .5) * 2) ** 1.25
    v = []; 
    for ring in range(4):
        for i in range(seg):
            a = 2 * math.pi * i / seg; r = R * (1 + .07 * (ring in (1, 2))) + (0 if ring in (0, 3) else 0); r = R if ring in (0, 1) else R - .07
            z = 1.6 if ring in (0, 3) else top(a); r2 = r + (.12 * (z - 1.6)); v.append((r2 * math.cos(a), r2 * math.sin(a), z))
    f = [(j * seg + i, j * seg + (i + 1) % seg, ((j + 1) % 4) * seg + (i + 1) % seg, ((j + 1) % 4) * seg + i) for j in range(4) for i in range(seg)]
    c = obj('crown', v, f, gold); out = [c]
    for z, r in ((1.63, .055), (1.84, .03)): out.append(tube('rim', [((R + .12 * (z - 1.6) + .01) * math.cos(a), (R + .12 * (z - 1.6) + .01) * math.sin(a), z) for a in (2 * math.pi * i / 96 for i in range(96))], r, gold))
    gem = ['#ff6b81', '#5ec8ff', '#7be3b0', '#b58cff', '#ffb24d', '#ff8fd0', '#6fa8ff']
    for k in range(7):
        a = 2 * math.pi * k / 7; r = R + .12 * .42 - .03
        out.append(ball((r * math.cos(a), r * math.sin(a), 2.46), .075, gold))
        r = R + .03; out.append(ball((r * math.cos(a), r * math.sin(a), 1.735), .078, mat('gem', gem[k], .08, coat=1, emit=.25), (1, 1, .9)))
    return out, Matrix.Translation((.04, -.35, .1)) @ about((0, 0, 1.6), 13, 10, 13)
def eyewear(lens):
    out = []; frame = mat('frame', '#6b4a3f' if not lens else '#2b2530', .3, coat=.6)
    for s in (-1, 1):
        cx, cz = s * .64, -.15; y = front(cx, cz) - .12
        ring = [(cx + .43 * math.cos(q), y - .02 + .1 * s * math.cos(q), cz + (.43 if not lens else .37) * math.sin(q)) for q in (2 * math.pi * i / 72 for i in range(72))]
        out.append(tube('rim', ring, .042 if not lens else .05, frame, up=(0, -1, .01)))
        if lens: 
            m = vcol(mat('lens', None, .08, coat=1)); o = ball((cx, y, cz), .42, m, (1, .12, .86)); o.rotation_euler = (0, 0, .23 * s); paint(o, lambda p: [a + (b - a) * min(1, max(0, p.z / .84 + .5)) for a, b in zip(srgb('#f0709a'), srgb('#3b2c5c'))]); out.append(o)
        path = [(s * (1.07 + t * .62), front(s * (1.07 + t * .62), cz + .1) - .1 + .14 * t ** 3, cz + .06 + .16 * t) for t in [i / 24 for i in range(25)]]
        out.append(tube('arm', path, .035, frame, closed=False))
    y = front(0, -.1) - .14
    out.append(tube('bridge', [(-.23 + .46 * t, y, -.1 + .09 * math.sin(math.pi * t)) for t in [i / 16 for i in range(17)]], .038, frame, closed=False))
    return out, Matrix.Identity(4)
def glasses(): return eyewear(False)
def shades(): return eyewear(True)
def bow():
    m = vcol(mat('silk', None, .5, sheen=.6)); out = []; z = -.92; y = front(0, z) - .14
    for s in (-1, 1):
        N, M = 28, 40; v = []
        for i in range(N + 1):
            t = i / N; w = .09 + .27 * math.sin(min(1, t * 1.15) * math.pi / 2) ** 1.3; d = .1 + .1 * math.sin(math.pi * min(1, t * 1.05))
            if t > .9: w *= 1 - (t - .9) * 3.2; d *= 1 - (t - .9) * 5
            for k in range(M): q = 2 * math.pi * k / M; v.append((s * (.06 + .62 * t), d * math.cos(q) + .1 * t * t, w * math.sin(q) * (1 + .03 * math.cos(q * 6))))
        f = [(i * M + k, i * M + (k + 1) % M, (i + 1) * M + (k + 1) % M, (i + 1) * M + k) for i in range(N) for k in range(M)] + [tuple(N * M + k for k in range(M))]
        o = obj('wing', v, f, m); paint(o, lambda p: srgb('#fff3e8') if ((p.x * 5.2 + (round(p.z * 5.2) % 2) * .5) % 1 - .5) ** 2 + ((p.z * 5.2 + .5) % 1 - .5) ** 2 < .06 else srgb('#ef5f7f')); o.location = (0, y, z); out.append(o)
        sm = o.modifiers.new('s', 'SUBSURF'); sm.levels = sm.render_levels = 1
    out.append(ball((0, y - .07, z), .13, mat('knot', '#e24d70', .5, sheen=.6), (1, .9, 1.25)))
    return out, Matrix.Identity(4)
def scarf():
    m = vcol(mat('wool', None, .9, sheen=.5, bump=('noise', 34, .5))); out = []
    def stripe(t): return srgb(['#ffb24d', '#fff1e0', '#f2738c', '#fff1e0', '#6fb6f2', '#fff1e0'][int(t * 24) % 6])
    band = tube('band', ringpath(-.72, 1.0, 192, 0, .3), .2, m, seg=28, flat=.7); paint(band, lambda p: stripe((math.atan2(p.y, p.x) / (2 * math.pi)) % 1)); out.append(band)
    knot = ball((.42, front(.42, -1.02) - .2, -1.02), .24, m, (1.05, .75, 1)); paint(knot, lambda p: srgb('#f2738c')); out.append(knot)
    N = 30; path = [(.46 + .14 * t, front(.5, -1.1 - .75 * t) - .17 - .03 * t, -1.1 - .75 * t) for t in [i / N for i in range(N + 1)]]
    v = []; 
    for i, p in enumerate(path):
        for k in range(24): q = 2 * math.pi * k / 24; v.append((p[0] + .235 * math.cos(q), p[1] + .075 * math.sin(q), p[2]))
    f = [(i * 24 + k, i * 24 + (k + 1) % 24, (i + 1) * 24 + (k + 1) % 24, (i + 1) * 24 + k) for i in range(N) for k in range(24)] + [tuple(range(24)), tuple(N * 24 + k for k in range(24))]
    tail = obj('tail', v, f, m); paint(tail, lambda p: stripe((-1.1 - p.z) * .27)); out.append(tail)
    for k in range(9): out.append(tube('fringe', [(.6 - .2 + .05 * k + .01 * math.sin(k), path[-1][1], -1.85 - .16 * t) for t in (0, .5, 1)], .022, mat('fr', '#fff1e0', .9), closed=False, seg=8, up=(0, 1, 0)))
    fur(tail, .022, 3000, 8, .003)
    return out, Matrix.Identity(4)

ITEMS = dict(party=party, straw=straw, beanie=beanie, headphone=headphone, flowers=flowers, crown=crown, glasses=glasses, shades=shades, bow=bow, scarf=scarf)
for name, make in ITEMS.items():
    if ONLY and name not in ONLY: continue
    s = reset()
    zs = [(320 - py) / 100 for py, _ in PROF]
    body = lathe('body', [(max(.001, rad(z) * .985), z) for z in zs], mat('body', '#f3e2d2', .8), seg=128, depth=DEPTH)
    body.is_holdout = True
    objs, m = make(); group(objs, m)
    for kind in ('day', 'night'):
        light(kind); s.render.filepath = f'{OUT}/{name}-{kind}.png'; bpy.ops.render.render(write_still=True)
    # 법선: R = 오른쪽, G = 위(poses/field.webp와 같은 약속)
    nm = bpy.data.materials.new('n'); nm.use_nodes = True; nt = nm.node_tree; nt.nodes.clear()
    g = nt.nodes.new('ShaderNodeNewGeometry'); sp = nt.nodes.new('ShaderNodeSeparateXYZ'); cb = nt.nodes.new('ShaderNodeCombineXYZ'); em = nt.nodes.new('ShaderNodeEmission'); ou = nt.nodes.new('ShaderNodeOutputMaterial')
    nt.links.new(g.outputs['Normal'], sp.inputs[0])
    for i, o in ((0, 0), (1, 2)):
        a = nt.nodes.new('ShaderNodeMath'); a.operation = 'MULTIPLY_ADD'; a.inputs[1].default_value = a.inputs[2].default_value = .5; nt.links.new(sp.outputs[o], a.inputs[0]); nt.links.new(a.outputs[0], cb.inputs[i])
    cb.inputs[2].default_value = .7; nt.links.new(cb.outputs[0], em.inputs[0]); nt.links.new(em.outputs[0], ou.inputs[0])
    bpy.context.view_layer.material_override = nm; s.view_settings.view_transform = 'Raw'; s.cycles.samples = 12
    s.render.filepath = f'{OUT}/{name}-field.png'; bpy.ops.render.render(write_still=True)
    print('완료', name)
