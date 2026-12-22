"""The designs of CapFrameX 1.9 for 2.0: the same families, values and pictures, bright and large enough for a video."""
from kit import *

W = 460; WHITE = '#FFFFFFFF'

# The designs keep the file names and the names of 1.9, so whoever had one active has its successor.
SUCCESSORS = {
    'REDLINE': 'AMD-Ryzen-Radeon-REDLINE', 'APEX-3D': 'RTX-50-Ryzen-3D-APEX', 'AURORA': 'Panther-Lake-Arc-Aurora', 'AQUALINE': 'AQUALINE-GeForce-RTX', 'ICELINE': 'ICELINE-Vertical',
    'FUSION-Ryzen': 'RTX-50-Ryzen-FUSION', 'FUSION-ARL': 'RTX-50-Core-Ultra-FUSION-ARL', 'FUSION-RPL': 'RTX-50-Core-FUSION-RPL', 'CAPTURE-SESSION': 'Capture-Session',
    **{f'BLUELINE-X{n}': f'BLUELINE-Core-Ultra-X{n}' for n in '975'}, **{f'BLUELINE-{n}': f'BLUELINE-Core-{n}' for n in '975'},
    **{f'BLACKWELL-50{n}0': f'Blackwell-Thermals-RTX-50{n}0' for n in '9876'}, **{f'ANIME-{n}': f'Anime-{n}' for n in ('Cherry-Blossom', 'Neon-Night', 'Lunar')},
}


def doc(name):
    with open(os.path.join(OLD, name + '.doc.json'), encoding='utf-8') as file: return json.load(file)


def art(name):
    """A picture out of a design of 1.9: its file name and the path of the tile."""
    design_name, path = name.rsplit('-', 1); tiles = doc(design_name)['tiles']
    for index in path.split('.'): tile = tiles[int(index)]; tiles = tile.get('children') or []
    return Image.open(io.BytesIO(base64.b64decode(tile['dataUri'].split(',')[1]))).convert('RGBA')

GEFORCE = {'gpuNameShort': 'RTX 5080', 'gpuName': 'NVIDIA GeForce RTX 5080'}; RADEON = {'gpuNameShort': 'RX 9070 XT', 'gpuName': 'AMD Radeon RX 9070 XT'}; ARC = {'gpuNameShort': 'Arc B580', 'gpuName': 'Intel Arc B580'}
RYZEN = {'cpuNameShort': 'Ryzen 7 9800X3D', 'cpuName': 'AMD Ryzen 7 9800X3D'}; CORE = {'cpuNameShort': 'Core Ultra 9 285K', 'cpuName': 'Intel Core Ultra 9 285K'}


def plate(x, y, w, h, a, b, r=16, gloss=.10, angle=(1, .35)): return IMG(gradient(w, h, a, b, r, angle, gloss=gloss), x, y, w, h)


def split(y, a, a2, b, b2, at=.49, slant=.10, w=W, h=136):
    """Two colours that meet at a slanted edge rather than mixing to brown."""
    im = gradient(w, h, a, a2, 16, gloss=.10); right = gradient(w, h, b, b2, 16, gloss=.10); m = Image.new('L', (w * 4, h * 4), 0)
    ImageDraw.Draw(m).polygon([((at + slant / 2) * w * 4, 0), (w * 4, 0), (w * 4, h * 4), ((at - slant / 2) * w * 4, h * 4)], fill=255); im.paste(right, (0, 0), m.resize(im.size, Image.LANCZOS)); return IMG(im, 0, y, w, h)


def walk(tiles):
    for t in tiles:
        yield t; yield from walk(t.get('children') or [])


def members(name, key): return next(t for t in walk(doc(name)['tiles']) if t['kind'] == 'group' and t.get('groupKey') == key and t.get('groupDisplay') == 'bar')


def bars(name, key, x, y, w, h, color, track, count=None):
    """The loads of the cores as a row of bars, without a title of its own."""
    shown = members(name, key)['groupMembers'][:count]; n = len(shown)
    return dict(kind='group', label=' ', key=key, groupKey=key, groupDisplay='bar', groupColumns=n, groupBarOrientation='vertical', groupShowValues=False, groupShowLabels=False, groupMembers=shown, groupBarHeight=h - 2,
                unit='%', minimum=0, maximum=100, color=color, trackColor=track, titleColor=CLEAR, x=x, y=y - 18, frameWidth=w, frameHeight=h + 26, padding=0, backgroundColor=CLEAR, borderWidth=0)


def hero(y, a, b, title, ink=WHITE, low='#FFF0B8FF', w=W, x=0, size=92, logo=False):
    c = [plate(x, y, w, 136, a, b), M('fpsCurrent', x + 22, y + 16, 220, size, ink, h=118), T('FPS', x + 24, y + 11, 60, 18, ink)]
    if title: c += [T(title, x + 70, y + 11, 190, 18, ink)]
    return c + [T('1% LOW', x + w - 206, y + 30, 90, 18, ink), M('fps1pctLow', x + w - 120, y + 12, 100, 46, low, align='right'), T('AVG', x + w - 206, y + 88, 90, 18, ink), M('fps', x + w - 120, y + 70, 100, 46, ink, align='right')]


def pace(y, a, b, line, ink, h=84, w=W, x=0, threshold=None):
    lines = [dict(series='frametimes', kind='value', color=line)] + ([dict(series='frametimes', kind='stutter', factor=2.5, color=threshold)] if threshold else [])
    return [plate(x, y, w, h, a, b, gloss=0), T('FRAME TIME', x + 20, y + 10, 130, 18, ink), M('frametime', x + 20, y + 29, 130, 34, ink, 'ms', 18, digits=1), CHART(x + 158, y + 10, w - 178, h - 20, line, 3, lines=lines if threshold else None)]


def stat(x, y, w, caption, key, unit, ink, cap, size=28, digits=0, scale=1, align='left'):
    return [T(caption, x, y, w, 17, cap, align), M(key, x, y + 18, w, size, ink, unit, round(size * .58), align=align, digits=digits, scale=scale)]


def mem(y, left, right, w=W):
    h = (w - 8) // 2; c = []
    for x, key, name, (a, b, ink) in ((0, 'vram', 'VRAM', left), (h + 8, 'ram', 'RAM', right)):
        c += [plate(x, y, h, 58, a, b), T(name, x + 18, y + 17, 80, 19, ink), M(key + 'Used', x + 84, y + 7, h - 100, 32, ink, 'GB', 18, align='right', digits=1)]
    return c


def values4(p, x, y, w, ink, cap, size=27):
    s = w / 4; out = []
    for i, (n, k, u, d, f) in enumerate((('LOAD', 'Load', '%', 0, 1), ('TEMP', 'Temp', '°C', 0, 1), ('CLOCK', 'Clock', 'GHz', 2, .001), ('POWER', 'Power', 'W', 0, 1))): out += stat(round(x + i * s), y, round(s) - 2, n, p + k, u, ink, cap, size, d, f)
    return out


def out(name, h, c, values, w=W, font='Bahnschrift', radius=16):
    id = SUCCESSORS.get(name, name); design(id, doc(id)['name'], w, h, c, font=font, radius=radius, values=values)


def redline():
    c = hero(0, '#D90B24', '#FF6238', 'REDLINE'); c += pace(144, '#FFF6F3', '#FFDCD3', '#E3122BFF', '#5A0611FF')
    c += [plate(0, 236, W, 118, '#FFFFFF', '#FFDAD2', gloss=0), IMG(art('AMD-Ryzen-Radeon-REDLINE-5.0'), 18, 246, 124, 40, fit='contain'), M('gpuNameShort', 160, 252, W - 180, 24, '#3B040CFF', align='right')] + values4('gpu', 20, 294, W - 30, '#2A0308FF', '#C20D24FF')
    c += [plate(0, 362, W, 142, '#FFFFFF', '#FFE1B8', gloss=0), IMG(art('AMD-Ryzen-Radeon-REDLINE-6.0').resize((320, 320), Image.LANCZOS), 14, 374, 118, 118, 128, layer='over'), M('cpuNameShort', 150, 370, 296, 23, '#3A1A00FF')]
    for i, a in enumerate((('LOAD', 'cpuLoad', '%', 0, 1), ('TEMP', 'cpuTemp', '°C', 0, 1), ('CLOCK', 'cpuClock', 'GHz', 2, .001), ('POWER', 'cpuPower', 'W', 0, 1))):
        c += [T(a[0], 150 + i % 2 * 158, 407 + i // 2 * 46, 68, 17, '#B84A00FF'), M(a[1], 206 + i % 2 * 162, 396 + i // 2 * 46, 98 - i % 2 * 10, 28, '#2B1300FF', a[2], 16, digits=a[3], scale=a[4])]
    c += [plate(0, 512, W, 84, '#FFB347', '#F0620F'), T('CORES', 18, 520, 100, 18, '#2B1000FF'), bars('AMD-Ryzen-Radeon-REDLINE', 'role:cpu-loads', 18, 540, W - 36, 48, '#FFFFFFFF', '#7A2A0055')]
    c += mem(604, ('#D90B24', '#FF4A3D', WHITE), ('#FFB347', '#F57C1F', '#2B1000FF')); out('REDLINE', 662, c, RADEON | RYZEN)


def fusion():
    for name, old, badge, ids, a, b, light, ink, cap, title in (
            ('FUSION-Ryzen', 'RTX-50-Ryzen-FUSION', '6.0', ('role:cpu-loads',), '#FFB347', '#F0620F', '#FFE1B8', '#2B1300FF', '#B84A00FF', 'FUSION RYZEN'),
            ('FUSION-ARL', 'RTX-50-Core-Ultra-FUSION-ARL', '6.0', ('role:cpu-loads|P', 'role:cpu-loads|E'), '#4B5BFF', '#19B5FF', '#CFE0FF', '#0A123FFF', '#2A3FD0FF', 'FUSION ULTRA'),
            ('FUSION-RPL', 'RTX-50-Core-FUSION-RPL', '6.0', ('role:cpu-loads|P', 'role:cpu-loads|E'), '#0A7BE0', '#22C4FF', '#C6ECFF', '#00233FFF', '#0068B8FF', 'FUSION CORE')):
        ryzen = len(ids) == 1
        c = hero(0, '#3E9B00', b if ryzen else a, title); c[0] = split(0, '#4C9C00', '#7DC400', '#FF8A1F' if ryzen else a, '#E8500A' if ryzen else b); c += pace(144, '#F6FFEA', light, '#4F9A00FF', '#17310AFF', threshold='#E5332AFF')
        c += [plate(0, 236, W, 118, '#FFFFFF', '#DDF7B4', gloss=0), IMG(art(old + '-5.0'), 18, 246, 168, 34, fit='contain'), M('gpuNameShort', 200, 250, W - 220, 24, '#13270AFF', align='right')] + values4('gpu', 20, 294, W - 30, '#0F2108FF', '#437F00FF')
        c += [plate(0, 362, W, 142, '#FFFFFF', light, gloss=0), IMG(art(f'{old}-{badge}').resize((320, 320), Image.LANCZOS), 14, 374, 118, 118, 160, layer='over'), M('cpuNameShort', 150, 370, 296, 23, ink)]
        for i, t in enumerate((('LOAD', 'cpuLoad', '%', 0, 1), ('TEMP', 'cpuTemp', '°C', 0, 1), ('CLOCK' if ryzen else 'P MAX', 'cpuClock' if ryzen else 'cpuPCoreClock', 'GHz', 2, .001), ('POWER', 'cpuPower', 'W', 0, 1))):
            c += [T(t[0], 150 + i % 2 * 158, 407 + i // 2 * 46, 68, 17, cap), M(t[1], 206 + i % 2 * 162, 396 + i // 2 * 46, 98 - i % 2 * 10, 28, ink, t[2], 16, digits=t[3], scale=t[4])]
        c += [plate(0, 512, W, 84, a, b)]; tink = '#2B1000FF' if ryzen else WHITE
        if ryzen: c += [T('CORES', 18, 520, 100, 18, tink), bars(old, ids[0], 18, 540, W - 36, 48, '#FFFFFFFF', '#7A2A0055')]
        else: c += [T('P-CORES', 18, 520, 100, 18, tink), bars(old, ids[0], 18, 540, 172, 48, '#FFFFFFFF', '#001A5A55'), T('E-CORES', 206, 520, 100, 18, tink), bars(old, ids[1], 206, 540, 236, 48, '#D8FF7AFF', '#001A5A55')]
        c += mem(604, ('#A6E22E', '#6DB800', '#13270AFF'), (a, b, tink)); out(name, 662, c, GEFORCE | (RYZEN if ryzen else CORE if 'ARL' in name else {'cpuNameShort': 'i9-14900K'}))


def apex():
    c = hero(0, '#4CA300', '#E3122B', 'APEX'); c[0] = split(0, '#4C9C00', '#7DC400', '#E3122B', '#FF5A3D'); c += pace(144, '#F6FFEA', '#FFE3DD', '#4F9A00FF', '#17310AFF')
    c += [plate(0, 236, W, 122, '#C6F24A', '#76B900'), M('gpuNameShort', 18, 244, 260, 26, '#13270AFF'), T('GEFORCE', W - 158, 249, 140, 20, '#13270AFF', 'right')] + values4('gpu', 20, 296, W - 30, '#0F2108FF', '#1F3D05FF', 28)
    c += [plate(0, 366, W, 122, '#C4001F', '#FF5A3D'), M('cpuNameShort', 18, 374, 300, 26), plate(W - 92, 376, 74, 30, '#FFD36B', '#FF9F2E', 10), T('X3D', W - 92, 378, 74, 20, '#3A1000FF', 'center')] + values4('cpu', 20, 426, W - 30, WHITE, '#FFE0D8FF', 28)
    c += mem(496, ('#A6E22E', '#6DB800', '#13270AFF'), ('#E3122B', '#FF5A3D', WHITE)); out('APEX-3D', 554, c, GEFORCE | RYZEN)


def blueline():
    for tier in ('X9', 'X7', 'X5', '9', '7', '5'):
        x = tier[0] == 'X'; old = 'BLUELINE-Core-' + ('Ultra-' if x else '') + tier
        a, b, light, ink, cap, two = ('#2F3FF0', '#9A41D4', '#E3E0FF', '#0E0B45FF', '#4B2FC8FF', '#E9B8FFFF') if x else ('#0060C8', '#3ABDF3', '#CDEEFF', '#00264DFF', '#0068B8FF', '#E6D8FFFF')
        c = [IMG(art(old + '-0'), 0, 0, 128, 144, layer='over'), plate(136, 0, W - 136, 144, a, b), T('NOVA LAKE', 154, 9, 150, 19, WHITE), T('FPS', W - 64, 9, 46, 19, WHITE, 'right'), M('fpsCurrent', 152, 20, 180, 80, h=104),
             T('1% LOW', 154, 113, 70, 18), M('fps1pctLow', 222, 102, 60, 30, '#FFF0B8FF'), T('AVG', 314, 113, 44, 18), M('fps', 360, 102, 70, 30)]
        c += pace(152, '#FFFFFF', light, b + 'FF' if x else a + 'FF', ink, threshold='#FF5A4DFF')
        c += [plate(0, 244, W, 104, a, b)]
        for key, t, px, pw, col in (('P', 'P-CORES', 18, 118, '#FFFFFFFF'), ('E', 'E-CORES', 152, 210, two), ('LPE', 'LP-E', 378, 64, '#CFFF8AFF')): c += [T(t, px, 252, 78 if key == 'LPE' else 110, 18, WHITE), bars(old, 'role:cpu-loads|' + key, px, 276, pw, 62, col, '#00104055')]
        c += [plate(0, 356, W, 112, '#FFFFFF', light, gloss=0), M('cpuNameShort', 18, 362, 300, 22, ink)] + stat(20, 396, 100, 'LOAD', 'cpuLoad', '%', ink, cap) + stat(122, 396, 100, 'TEMP', 'cpuTemp', '°C', ink, cap) + stat(224, 396, 112, 'P MAX', 'cpuPCoreClock', 'GHz', ink, cap, digits=2, scale=.001) + stat(344, 396, 110, 'E MAX', 'cpuECoreClock', 'GHz', ink, cap, digits=2, scale=.001)
        c += [M('cpuPower', W - 130, 362, 112, 24, ink, 'W', 16, align='right')]
        c += [plate(0, 476, W, 112, b, a), M('gpuNameShort', 18, 482, 300, 22)] + values4('gpu', 20, 516, W - 30, WHITE, '#E6ECFFFF')
        c += mem(596, (a, b, WHITE), ('#FFFFFF', light, ink)); out('BLUELINE-' + tier, 654, c, GEFORCE | {'cpuNameShort': ('Core Ultra ' if x else 'Core ') + tier})


def aurora():
    x, y = np.meshgrid(np.linspace(0, 1, W * 2), np.linspace(0, 1, 272)); p = np.zeros((272, W * 2, 4)); p[..., 3] = 255
    for col, cx, cy, s in (((12, 92, 200), .5, .5, 9), ((0, 214, 190), .12 , .25, .36), ((70, 140, 255), .5, .9, .4), ((160, 70, 255), .95, .25, .42)):
        k = np.exp(-(((x - cx) / s) ** 2 + ((y - cy + .16 * np.sin(x * 7)) / (s * 1.6)) ** 2))[..., None]; p[..., :3] = p[..., :3] * (1 - k) + np.array(col) * k
    im = Image.fromarray(p.astype('uint8'), 'RGBA'); im.putalpha(gradient(W, 136, '#fff0f0', '#ffffff', 16).getchannel('A'))
    c = hero(0, '#0BA5A0', '#7A3FE0', 'PANTHER LAKE', low='#D9FFE0FF'); c[0] = IMG(im, 0, 0, W, 136, layer='under'); c += pace(144, '#FFFFFF', '#D6F7F2', '#00A79BFF', '#04302EFF')
    c += [plate(0, 236, W, 112, '#5CF0DA', '#27B7F0'), T('INTEL ARC', 18, 243, 150, 21, '#04262DFF'), M('gpuNameShort', 170, 242, W - 190, 22, '#04262DFF', align='right')] + values4('gpu', 20, 276, W - 30, '#04262DFF', '#063E49FF')
    c += [plate(0, 356, W, 112, '#6C4DFF', '#C05CFF'), T('CORE ULTRA', 18, 363, 150, 21), M('cpuNameShort', 170, 362, W - 190, 22, align='right')] + values4('cpu', 20, 396, W - 30, WHITE, '#EFE3FFFF')
    c += [plate(0, 476, W, 84, '#FFFFFF', '#DDE9FF', gloss=0)]
    for g, t, px, pw, col, n in (('P', 'P-CORES', 18, 108, '#2F7BFFFF', 4), ('E', 'E-CORES', 142, 190, '#9A4DFFFF', 8), ('LPE', 'LP-E', 348, 94, '#00B5A5FF', 4)): c += [T(t, px, 483, 100, 18, '#1A1C45FF'), bars('BLUELINE-Core-Ultra-X9', 'role:cpu-loads|' + g, px, 504, pw, 48, col, '#1A1C4522', n)]
    c += mem(568, ('#5CF0DA', '#27B7F0', '#04262DFF'), ('#6C4DFF', '#C05CFF', WHITE)); out('AURORA', 626, c, {'gpuNameShort': 'Arc B390', 'cpuNameShort': 'Ultra X7 358H'})


def vertical(name, blocks, fps, vals, w=300, head=26, full=False):
    """Two lists under the names of the parts, and the frame rate."""
    c = []; y = 0
    for p, memory, a, b, ink in blocks:
        c += [plate(0, y, w, 236, a, b, angle=(.5, 1)), M(p + ('Name' if full else 'NameShort'), 18, y + 7, w - 36, head, ink), LINE(18, y + 47, w - 36, ink[:7] + '77')]
        for i, (l, k, u, d, f) in enumerate((('USAGE', p + 'Load', '%', 0, 1), ('TEMP', p + 'Temp', '°C', 0, 1), ('CLOCK', p + 'Clock', 'GHz', 2, .001), ('POWER', p + 'Power', 'W', 0, 1), (*memory, 'GB', 1, 1))):
            c += [T(l, 18, y + 59 + i * 35, 100, 20, ink), M(k, 110, y + 52 + i * 35, w - 128, 29, ink, u, 18, align='right', digits=d, scale=f)]
        y += 244
    a, b, ink, low = fps
    c += [plate(0, y, w, 128, a, b), M('fpsCurrent', 16, y - 1, 180, 76, ink, 'FPS', 20, h=100), CHART(18, y + 90, w - 150, 28, low, 3), T('1% LOW', w - 116, y + 9, 98, 17, ink, 'right'), M('fps1pctLow', w - 116, y + 25, 98, 32, low, align='right'), T('AVG', w - 116, y + 66, 98, 17, ink, 'right'), M('fps', w - 116, y + 82, 98, 32, ink, align='right')]
    out(name, y + 128, c, vals, w)


def duoline():
    G = dict(GeForce=('#B8EC3C', '#76B900', '#0F2300FF', GEFORCE), Radeon=('#FF5B4D', '#D4001F', WHITE, RADEON), Arc=('#C9B5FF', '#8C63FF', '#170A3DFF', ARC)); C = dict(Ryzen=('#FFC04D', '#F2701A', '#2B1000FF', RYZEN), Intel=('#8FE0FF', '#20A4FF', '#00203DFF', CORE))
    for g, p in (('GeForce', 'Ryzen'), ('GeForce', 'Intel'), ('Radeon', 'Ryzen'), ('Radeon', 'Intel'), ('Arc', 'Intel')):
        vertical(f'DUOLINE-{g}-{p}', [('gpu', ('VRAM', 'vramUsed'), *G[g][:3]), ('cpu', ('RAM', 'ramUsed'), *C[p][:3])], ('#0052F0', '#12B5FF', WHITE, '#D9FF8AFF'), G[g][3] | C[p][3])


def iceline(): vertical('ICELINE', [('gpu', ('VRAM', 'vramUsed'), '#F4FEFF', '#A9ECFF', '#053B52FF'), ('cpu', ('RAM', 'ramUsed'), '#FFFFFF', '#C9DDF2', '#0F2C47FF')], ('#0CB4DC', '#0A6FD8', '#FFFFFFFF', '#E9FFB0FF'), GEFORCE | RYZEN, 320, 22, True)


def aqualine():
    w = 380; c = []; y = 0; ink = WHITE; soft = '#E3FFFDFF'
    ring = lambda h: (lambda o, i: (o.paste(i, (6, 6), i), o)[1])(gradient(w, h, '#FFFFFF', '#CFFFFA', 18), gradient(w - 6, h - 6, '#00B8C9', '#1769E0', 15))
    c += [IMG(ring(166), 0, 0, w, 166), dict(kind='icon', glyph='\uEC4A', family='Segoe MDL2 Assets', x=18, y=10, frameWidth=34, frameHeight=34, valueSize=24, color=ink, padding=0, backgroundColor=CLEAR, borderWidth=0), T('FRAMERATE', 54, 14, 150, 19), M('fpsCurrent', 18, 28, 210, 84, ink, 'FPS', 22, h=110),
          T('1% LOW', 236, 24, 64, 18), M('fps1pctLow', 304, 12, 58, 34, '#E9FF9AFF', align='right'), T('AVG', 236, 72, 60, 18), M('fps', 304, 60, 58, 34, align='right'), CHART(20, 122, 250, 34, '#E9FF9AFF', 3), M('frametime', 276, 122, 86, 24, ink, 'ms', 16, align='right', digits=1)]
    eye = art('AQUALINE-GeForce-RTX-1.0'); e = np.asarray(eye).copy(); e[..., :3] = 255; eye = Image.fromarray(e); y = 174
    for p, name, m, icon in (('gpu', 'gpuNameShort', ('VRAM', 'vramUsed'), IMG(eye, 20, 0, 32, 22, fit='contain')), ('cpu', 'cpuNameShort', ('RAM', 'ramUsed'), dict(kind='icon', glyph='\uE950', family='Segoe MDL2 Assets', x=18, y=0, frameWidth=34, frameHeight=34, valueSize=24, color=ink, padding=0, backgroundColor=CLEAR, borderWidth=0))):
        icon = icon | dict(y=y + (17 if p == 'gpu' else 11)); c += [IMG(ring(172), 0, y, w, 172), icon, M(name, 60, y + 11, 300, 24)]
        for i, (t, k, u, d, f) in enumerate((('USAGE', p + 'Load', '%', 0, 1), ('TEMP', p + 'Temp', '°C', 0, 1), ('POWER', p + 'Power', 'W', 0, 1))): c += stat(22 + i * 118, y + 50, 110, t, k, u, ink, soft, 32, d, f)
        c += stat(22, y + 110, 170, 'CLOCK', p + 'Clock', 'MHz', ink, soft, 28) + stat(198, y + 110, 160, m[0], m[1], 'GB', ink, soft, 28, 1); y += 180
    out('AQUALINE', y - 8, c, GEFORCE | RYZEN, w)


def blackwell():
    k = 1.15; w = round(440 * k); r = lambda v: round(v * k)
    for model in ('5090', '5080', '5070', '5060'):
        d = doc('Blackwell-Thermals-RTX-' + model); board = np.asarray(art(f'Blackwell-Thermals-RTX-{model}-1.0'), float); L = board[..., :3] @ np.array([.3, .59, .11]) / 255; sat = np.ptp(board[..., :3], axis=2) / 255
        t = np.clip(L * 2.6, 0, 1)[..., None]; new = np.array([7, 92, 52]) * (1 - t) + np.array([196, 255, 120]) * t; keep = np.clip((sat - .12) * 5, 0, 1)[..., None] * np.clip(L * 4, 0, 1)[..., None]
        new = new * (1 - keep) + np.clip(board[..., :3] * 1.7, 0, 255) * keep; im = Image.fromarray(np.dstack([new, board[..., 3]]).clip(0, 255).astype('uint8'), 'RGBA')
        H = r(384); c = [plate(0, 0, w, 60, '#C6F24A', '#76B900'), T('BLACKWELL THERMALS', 18, 14, 290, 25, '#0F2300FF'), M('gpuNameShort', w - 190, 12, 172, 26, '#0F2300FF', align='right'), IMG(im, 0, 68, w, H, 128, layer='under')]
        for t in d['tiles'][1]['children'][1:]:
            x, y, fw, fh = r(t['x']), 68 + r(t['y']), r(t['frameWidth']), r(t['frameHeight'])
            if t['key'].startswith('vramChip'): c += [M(t['key'], x + 1, y + 1, fw - 2, fh - 2, '#0F2300FF', '°', 18, align='center', h=fh - 2, label=t['label'], labelPosition='top', labelSize=12, labelColor='#2C6A00FF', backgroundColor='#F3FFE2FF') | dict(valueSize=22)]
        cx = 68 + r(1) ; X, Y, S = r(220 if model == '5090' else 220), 68 + r(192), r(120)
        c += [plate(X - S // 2, Y - S // 2, S, S, '#FFFFFF', '#E2FFC0', 10, gloss=0), T('HOT SPOT', X - S // 2, Y - 62, S, 17, '#7A2A00FF', 'center'), M('gpuHotSpot', X - S // 2, Y - 46, S, 40, '#D63A00FF', '°C', 20, align='center'), T('CORE', X - S // 2, Y + 6, S, 17, '#2C6A00FF', 'center'), M('gpuTemp', X - S // 2, Y + 20, S, 30, '#2C6A00FF', '°C', 17, align='center')]
        y = 76 + H; s = (w - 24) // 4
        for i, (t, key, u, a, b, ink) in enumerate((('VRAM MAX', 'vramTemp', '°C', '#FFC84D', '#FF8A1F', '#2B1000FF'), ('SPREAD', 'vramTempSpread', '°C', '#6FD6FF', '#2AA0FF', '#00203DFF'), ('POWER', 'gpuPower', 'W', '#C6F24A', '#76B900', '#0F2300FF'), ('FAN', 'gpuFan', 'RPM', '#FFFFFF', '#DDE7EE', '#16222CFF'))):
            c += [plate(i * (s + 8), y, s, 76, a, b)] + stat(i * (s + 8) + 4, y + 9, s - 8, t, key, u, ink, ink, 28, align='center')
        out('BLACKWELL-' + model, y + 76, c, {'gpuNameShort': 'RTX ' + model}, w, radius=8)


def anime():
    for name, font, a, b, ink, low, l1, l2, dark, line, r1, r2 in (
            ('Cherry-Blossom', 'Yu Gothic UI', '#FF2E7E', '#FF86B5', WHITE, '#FFF4C2FF', '#FFFFFF', '#FFD9E8', '#6B0F38FF', '#FF2E7EFF', '#FF2E7EFF', '#A05CFFFF'),
            ('Neon-Night', 'Bahnschrift', '#7A1FFF', '#FF21C8', WHITE, '#8CFBFFFF', '#19E6FF', '#5C8DFF', '#0B0836FF', '#0B0836FF', '#FF21C8FF', '#FFFFFFFF'),
            ('Lunar', 'Microsoft YaHei UI', '#C8102E', '#FF6A2E', WHITE, '#FFE27AFF', '#FFE08A', '#FFB52E', '#4A0A05FF', '#B80E22FF', '#C8102EFF', '#8A3B00FF')):
        d = doc('Anime-' + name); w = 440; k = w / 380; i0, i1 = d['tiles'][0], d['tiles'][1]; top = min(i0['y'], i1['y']); r = lambda v: round(v * k); c = []
        hy = r(i0['y'] - top); c += [IMG(art(f'Anime-{name}-0'), r(i0['x']), hy, r(i0['frameWidth']), r(i0['frameHeight']), layer='under'), IMG(art(f'Anime-{name}-1'), r(i1['x']), r(i1['y'] - top), r(i1['frameWidth']), r(i1['frameHeight']), layer='under')]
        c += [plate(16, hy + 42, 96, 34, a, b, 10), T('● LIVE', 16, hy + 46, 96, 19, WHITE, 'center'), T('@channel_name', 18, hy + 88, 240, 27, dark if name[0] == 'C' else WHITE)]
        y = hy + r(i0['frameHeight']) + 8
        c += [plate(0, y, w, 124, a, b), M('fpsCurrent', 20, y + 8, 220, 88, ink, 'FPS', 22, h=114), T('1% Low', w - 190, y + 25, 90, 19, ink), M('fps1pctLow', w - 110, y + 8, 92, 42, low, align='right'), T('Avg', w - 190, y + 80, 90, 19, ink), M('fps', w - 110, y + 63, 92, 42, ink, align='right')]
        y += 132; c += pace(y, l1, l2, line, dark, w=w); y += 92
        for i, (t, key, u, col) in enumerate((('GPU', 'gpuLoad', '%', r1), ('GPU', 'gpuTemp', '°C', r1), ('CPU', 'cpuLoad', '%', r2), ('CPU', 'cpuTemp', '°C', r2))):
            s = (w - 8) // 2; x = i % 2 * (s + 8); yy = y + i // 2 * 78
            c += [plate(x, yy, s, 70, l1, l2, gloss=0), T(t, x + 16, yy + 14, 60, 22, dark), M(key, x + 80, yy + 5, s - 96, 34, dark, u, 20, align='right'), BAR(key, x + 16, yy + 50, s - 32, col, dark[:7] + '30', 9)]
        out('ANIME-' + name, y + 148, c, GEFORCE | RYZEN, w, font)


def capture():
    c = [plate(0, 0, W, 56, '#0052F0', '#12B5FF'), IMG(art('Capture-Session-0.0').crop((0, 0, 1280, 256)), 12, 11, 170, 34, fit='contain'), M('captureStatus', 190, 14, 160, 22, '#FFFFFFFF', align='right'), M('captureTimer', 356, 14, 86, 22, '#D9FF8AFF', 's', 18, align='right')]
    c += [plate(0, 64, W, 60, '#FFFFFF', '#DCEBFF', gloss=0), M('processName', 18, 78, 200, 22, '#0B2A5BFF'), M('upscalerVersion', 190, 80, 170, 19, '#0B4FA8FF', align='right'), M('frameGenerationFactor', 366, 75, 76, 25, '#0B2A5BFF', align='right')]
    for m in c[-3:]: m.pop('valueScale', None), m.pop('digits', None)
    for m in (c[2],): m.pop('valueScale', None), m.pop('digits', None)
    c += hero(132, '#0052F0', '#7A3FF2', '', low='#D9FF8AFF'); ink, cap = '#10141AFF', '#0B4FA8FF'
    c += [plate(0, 276, W, 124, '#FFFFFF', '#E6F0FF', gloss=0)]
    for i, (t, k, u, d) in enumerate((('0.1% LOW', 'fps0dot1pctLow', '', 0), ('P1', 'fpsP1', '', 0), ('P0.2', 'fpsP0dot2', '', 0), ('GPU BUSY', 'gpuActiveTime', 'ms', 1), ('LATENCY', 'pcLatency', 'ms', 1), ('STUTTER', 'stuttering', '%', 1))): c += stat(20 + i % 3 * 148, 283 + i // 3 * 57, 140, t, k, u, ink, cap, 28, d)
    c += pace(408, '#16224A', '#24356F', '#8EE53FFF', WHITE, threshold='#FF6B5AFF')
    c += [plate(0, 500, W, 170, '#FFFFFF', '#E6F0FF', gloss=0), dict(kind='runHistory', label='Run History', runs=3, valueSize=18, x=18, y=508, frameWidth=W - 36, frameHeight=160, padding=0, backgroundColor=CLEAR, borderWidth=0, titleColor=ink, color='#0271F9FF', labelColor='#3C4A60FF', valueColor=ink)]
    out('CAPTURE-SESSION', 670, c, {})


def strip():
    """The strip without plates behind its values: they carry an outline, which is the text itself, dark and a little
    aside in eight directions. The sideways part is in the padding: a full-width design stretches the places and the
    widths of its tiles with the screen, and an outline must not become wider with it.

    The names are tiles of their own. Under its value the renderer puts a name as far below as the value is large, so
    values of two sizes and their names never stood on common lines, and little was left above the wide chart."""
    d = doc('Performance-Strip'); name = d.pop('name'); charts = [t for t in d['tiles'] if t['kind'] == 'chart']; tiles = []
    # All in units of 1.5 px at 1080p. The large value sits as high as its outline allows; `base` is where Bahnschrift stands
    # in a line of 1.3 times its size, `cap` how high its figures and capitals are.
    room, reach, base, cap = 4, 1.7, 1.044, .71; row, gap = 88, 8; large, small, caption = 48, 31, 14
    values = room + 2 ** .5 * reach + base * large; names = values + 10 + cap * caption
    for t in charts:
        t.pop('path', None); t.update(chartBackgroundColor='#0A3BB8E0', chartBorderColor='#FFFFFFFF', labelColor=WHITE, color='#C8FF5AFF', chartLineWidth=2.5); [l.update(color='#C8FF5AFF') for l in t.get('chartLines') or []]
    charts[0].update(frameHeight=row); charts[1].update(y=row + gap)

    def outlined(t, x, w, baseline, size, colors, ink):
        for right, down, color in [(reach * np.cos(i * np.pi / 4), reach * np.sin(i * np.pi / 4), '#071026FF') for i in range(8)] + [(0, 0, ink)]:
            padding = round(room - right, 2)
            tiles.append(t | dict(x=x, y=round(baseline - base * size + down - padding, 2), frameWidth=w, frameHeight=max(24, round(1.3 * size + 2 * padding + .5)), valueSize=size, padding=padding, **dict.fromkeys(colors, color)))

    # Wide enough for the 8888.8 FPS of a menu with the padding of the outline's left copy: a wider value would shrink, and each copy by another share.
    for key, title, x, w, size, unit, ink in (('fps', 'AVERAGE', 780, 140, small, 14, '#8FE3FFFF'), ('fps1pctLow', '1% LOW', 928, 140, small, 14, '#C8FF5AFF'), ('fpsCurrent', 'FRAME RATE', 1076, 204, large, 20, WHITE)):
        outlined(M(key, 0, 0, 0, size, unit='FPS', unitSize=unit, align='right', digits=1, label=title), x, w, values, size, ('valueColor', 'unitColor'), ink)
        outlined(T(title, 0, 0, 0, caption, align='right'), x, w, names, caption, ('color',), ink)
    save('Performance-Strip', d | dict(canvasHeight=row + gap + charts[1]['frameHeight'], tiles=[charts[0], *tiles, charts[1]], _render=dict(name=name, values={})))


DESIGNS = (redline, fusion, apex, blueline, aurora, duoline, iceline, aqualine, blackwell, anime, capture, strip)
