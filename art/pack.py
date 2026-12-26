# closet.py가 그린 640px 그림을 잘라 web/poses/closet에 넣고, 자리를 web/lib/closet.js의 BOX에 적습니다.
#   python art/pack.py <렌더 폴더>
# 원화에서 만드는 것도 있습니다: 색만 다른 베레, 그리고 모자에 가려 검게 구워졌던 자리를 메운 잎.
import sys, os, json, re
import numpy as np, cv2
from PIL import Image
src = sys.argv[1]; web = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'web'); out = os.path.join(web, 'poses', 'closet'); os.makedirs(out, exist_ok=True)
BOX = {}
def save(name, kind, a):
    a = a.copy(); a[a[..., 3] < 3] = 0
    Image.fromarray(a, 'RGBA').save(os.path.join(out, f'{name}-{kind}.webp'), quality=92, method=6)
for name in ['party', 'straw', 'beanie', 'headphone', 'flowers', 'crown', 'glasses', 'shades', 'bow', 'scarf']:
    im = {k: np.array(Image.open(f'{src}/{name}-{k}.png').convert('RGBA')) for k in ('day', 'night', 'field')}
    ys, xs = np.where(im['day'][..., 3] > 6); l, t, r, b = max(0, xs.min() - 1), max(0, ys.min() - 1), min(640, xs.max() + 2), min(640, ys.max() + 2)
    BOX[name] = [int(r - l), int(b - t), int(l), int(t)]
    for k, a in im.items(): save(name, k, a[t:b, l:r])
sheet = {k: np.array(Image.open(os.path.join(web, 'poses', f'{k}-parts.webp')).convert('RGBA')) for k in ('day', 'night')}
field = np.array(Image.open(os.path.join(web, 'poses', 'field.webp')).convert('RGB').resize((1024, 621), Image.BICUBIC))
def cut(a, x, y, w, h): return a[y:y + h, x:x + w]
def normals(x, y, w, h): return np.dstack([cut(field, x, y, w, h), cut(sheet['day'], x, y, w, h)[..., 3]])
# 베레 색 바꾸기: 색상만 돌리고 밝기는 그대로 둡니다
for name, hue, sat in (('beret', None, 1), ('beret-mint', 158, .72), ('beret-sky', 207, .92), ('beret-lilac', 262, .72)):
    BOX[name] = [356, 224, 189, 56]
    for k in ('day', 'night'):
        a = cut(sheet[k], 476, 4, 356, 224).copy()
        if hue is None: save(name, k, a); continue
        h = cv2.cvtColor(a[..., :3].astype(np.float32) / 255, cv2.COLOR_RGB2HSV)
        base = 4; d = (h[..., 0] - base + 180) % 360 - 180; h[..., 0] = (hue + d) % 360; h[..., 1] *= sat; h[..., 2] = np.clip(h[..., 2] * .98, 0, 1)
        a[..., :3] = np.clip(cv2.cvtColor(h, cv2.COLOR_HSV2RGB) * 255, 0, 255); save(name, k, a)
    save(name, 'field', normals(476, 4, 356, 224))
# 잎: 검은 자리를 반대쪽 잎(좌우 뒤집기)으로 메우고, 그래도 남은 곳은 둘레 색으로 채웁니다
L1, L2 = (420, 438, 144, 120), (572, 438, 144, 119)
for k in ('day', 'night'):
    a, b = cut(sheet[k], *L1).copy(), cut(sheet[k], *L2).copy()
    dark = lambda q: cv2.dilate(((q[..., :3].max(2) < 60) & (q[..., 3] > 20)).astype(np.uint8), np.ones((9, 9)))
    fill = lambda q, m: np.dstack([cv2.inpaint(q[..., :3].copy(), (m | (q[..., 3] < 8)).astype(np.uint8), 5, cv2.INPAINT_TELEA), q[..., 3]])
    a = fill(a, dark(a)); m = dark(b); mir = a[:119, ::-1]; mm = cv2.GaussianBlur(m.astype(np.float32), (0, 0), 5)[..., None]
    mm = np.maximum(mm, m[..., None]); ok = mir[..., 3:] > 40
    # 두 잎은 받는 빛이 달라서, 이어지는 자리의 평균색을 맞춘 뒤 붙입니다
    edge = (cv2.dilate(m, np.ones((25, 25))) > 0) & (m == 0) & (b[..., 3] > 200) & (mir[..., 3] > 200)
    mir = mir.astype(np.float32); mir[..., :3] = np.clip(mir[..., :3] * (b[edge][:, :3].mean(0) / mir[edge][:, :3].mean(0)), 0, 255)
    base = fill(b, m)[..., :3].astype(np.float32); b[..., :3] = np.where(ok, base * (1 - mm) + mir[..., :3] * mm, base).astype(np.uint8)
    save('leaf1', k, a); save('leaf2', k, b)
save('leaf1', 'field', normals(*L1)); save('leaf2', 'field', normals(*L2)); BOX['leaf1'] = [144, 120, 70, 98]; BOX['leaf2'] = [144, 119, 426, 98]
p = os.path.join(web, 'lib', 'closet.js'); s = open(p, encoding='utf-8').read()
s = re.sub(r"const BOX = \{.*\};", 'const BOX = ' + json.dumps(BOX) + ';', s); open(p, 'w', encoding='utf-8', newline='\n').write(s)
print(BOX); print(sum(os.path.getsize(os.path.join(out, f)) for f in os.listdir(out)) // 1024, 'KB')
