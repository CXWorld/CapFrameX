"""The designs of 2.0 for Linux."""
from kit import *

MONO = 'Cascadia Mono'
VALUES = {'gpuNameShort': 'RX 9070 XT', 'gpuName': 'AMD Radeon RX 9070 XT', 'osVersion': 'Arch Linux', 'gpuDriver': 'Mesa 26.1.6', 'graphicsApi': 'Vulkan', 'cpuNameShort': 'Ryzen 7 9800X3D', 'resolution': '2560x1440', 'processName': 'SampleGame'}

# Our own penguin with a headset, one letter per pixel: k coat, w belly, o beak and feet, e eye, b and g the headset, s shade
PENGUIN = '''
......gggggggg......
....gg........gg....
...g..kkkkkkkk..g...
..g..kkkkkkkkkk..g..
..g.kkkkkkkkkkkk.g..
.bbkkwwwkkkkwwwkkbb.
.bbkwwwwwkkwwwwwkbb.
.bbkwweewkkweewwkbb.
.bbkwweewooweewwkbb.
.bbkkwwwoooowwwkkbb.
..kkkkwoooooowkkkk..
..kkkkkwwoowwkkkkb..
.kkkkkwwwwwwwwkkbb..
.kkkkwwwwwwwwwwbbkk.
kkkkwwwwwwwwwwwwkkkk
kkkkwwwwwwwwwwwwkkkk
kkkwwwwwwwwwwwwwwkkk
kkkwwwwwwwwwwwwwwkkk
k.kwwwwwwwwwwwwwwk.k
..kkwwwwwwwwwwwwkk..
..kkkwwwwwwwwwwkkk..
...kkkwwwwwwwwkkk...
..ooookkkkkkkkoooo..
.oooooo......oooooo.
'''.strip('\n').split('\n')


def penguin(px, coat='#2C3354', belly='#FFFFFF', beak='#FFB224', head='#19C2FF', band='#8EE53F'):
    colors = dict(k=coat, w=belly, o=beak, e='#11152A', b=head, g=band, s='#D7DEEA')
    im = Image.new('RGBA', (20, 24)); p = im.load()
    for y, row in enumerate(PENGUIN):
        for x, c in enumerate(row):
            if c != '.': p[x, y] = rgb(colors[c])
    return im.resize((20 * px, 24 * px), Image.NEAREST)


def circle(size, color, s=4):
    im = Image.new('RGBA', (size * s * 2, size * s * 2)); ImageDraw.Draw(im).ellipse((0, 0, size * s * 2 - 1, size * s * 2 - 1), fill=rgb(color)); return im.resize((size * s, size * s), Image.LANCZOS)


# 5 FETCH: the first thing a Linux user shows of a PC: the penguin, a list of what is in it, the row of colours
def fetch():
    W = 590; c = []; H = 408
    GREEN, BLUE, YELLOW, RED, MAGENTA, CYAN, WHITE = '#A6F04BFF', '#7CC0FFFF', '#FFD166FF', '#FF8791FF', '#E58CFFFF', '#4FE3E3FF', '#F8F9FFFF'
    c += [IMG(gradient(W, H - 12, '#3B4480FC', '#553589FC', 14, (.4, 1), corners=(1, 1, 0, 0)), 0, 0, W, H - 12), IMG(gradient(W, 36, '#55609F', '#6A56A8', 14, corners=(1, 1, 0, 0)), 0, 0, W, 36), T('player@linux: ~', 0, 6, W, 18, '#FFFFFFFF', 'center')]
    c += [IMG(circle(15, x), W - 26 - i * 23, 11, 15, 15) for i, x in enumerate(('#FF6B7A', '#FFD166', '#8EE53F'))]
    c += [IMG(penguin(8), 18, 72, 160, 192)]
    x = 204
    c += [T('player', x, 46, 90, 24, GREEN), T('@', x + 85, 46, 20, 24, WHITE), T('linux', x + 99, 46, 110, 24, BLUE), LINE(x, 84, W - x - 20, '#A9B2E6FF')]
    y = 92
    for k, key, col in (('OS', 'osVersion', RED), ('GPU', 'gpuNameShort', YELLOW), (None, 'gpu', YELLOW), ('CPU', 'cpuNameShort', CYAN), (None, 'cpu', CYAN), ('Mesa', 'gpuDriver', GREEN)):
        if k == 'Mesa': c += [T('Drv', x, y, 56, 21, col), M(key, x + 64, y, 300, 21, WHITE)]
        elif k: c += [T(k, x, y, 56, 21, col), M(key, x + 64, y, 310, 21, WHITE)]
        else: c += [M(key + 'Load', x + 64, y, 84, 21, col, '%', 18), M(key + 'Temp', x + 154, y, 100, 21, col, '°C', 18), M(key + 'Power', x + 264, y, 104, 21, col, 'W', 18)]
        y += 30
    c += [IMG(gradient(W, H - 12 - 284, '#1E2350', '#2A1B52', 0), 0, 284, W, H - 12 - 284), M('fpsCurrent', 18, 284, 150, 80, GREEN, h=104), T('FPS', 174, 342, 60, 22, WHITE),
          T('1% low', 238, 302, 96, 20, YELLOW), M('fps1pctLow', 326, 289, 84, 38, WHITE), T('avg', 238, 348, 96, 20, CYAN), M('fps', 326, 335, 84, 38, WHITE), CHART(420, 304, 154, 74, MAGENTA, 3.5)]
    pal = ('#FF6B7A', '#FF9F45', '#FFD166', '#8EE53F', '#4FE3E3', '#6CB6FF', '#9B7BFF', '#E58CFF')
    stripe = gradient(W, 60, pal[0], pal[0], 14, corners=(0, 0, 1, 1)).crop((0, 96, W * 2, 120)); d = ImageDraw.Draw(stripe); alpha = stripe.getchannel('A')
    for i, k in enumerate(pal): d.rectangle((i * stripe.width // 8, 0, (i + 1) * stripe.width // 8 - 1, stripe.height), fill=rgb(k))
    stripe.putalpha(alpha); c += [IMG(stripe, 0, H - 12, W, 12)]
    design('Linux-Fetch', 'FETCH - Terminal', W, H, c, font=MONO, radius=0, missing='#FFFFFFA6', values=VALUES)


def frame(w, h, title_w, a, b, width=3, radius=14, s=2, title_x=18, fill=None):
    """A window of a tiling desktop: an outline in a gradient that its title interrupts."""
    W, H = w * s, h * s; g = np.asarray(gradient(w, h, a, b, 0, (1, 1)), float); k = 2
    def plate(inset):
        m = Image.new('L', (W * k, H * k), 0); i = inset * s * k
        ImageDraw.Draw(m).rounded_rectangle((i, i + 10 * s * k, W * k - 1 - i, H * k - 1 - i), max(1, (radius - inset) * s * k), fill=255); return m
    outer, inner = plate(0), plate(width); ring = Image.fromarray(np.clip(np.asarray(outer, int) - np.asarray(inner, int), 0, 255).astype('uint8'))
    im = Image.new('RGBA', (W, H)); body = Image.new('RGBA', (W, H), rgb(fill)); body.putalpha(outer.resize((W, H), Image.LANCZOS).point(lambda v: v * rgb(fill)[3] // 255)); im.alpha_composite(body)
    line = Image.fromarray(g.astype('uint8'), 'RGBA'); line.putalpha(ring.resize((W, H), Image.LANCZOS)); im.alpha_composite(line)
    im.alpha_composite(gradient(title_w, 22, a, a, 11, s=s), (title_x * s, 0)); return im


# 6 TILING: a desktop of tiled windows: a bar with pills on top, below it windows with the title in their outline
def tiling():
    W = 470; FILL = '#262C5CF2'; INK = '#10132BFF'; WHITE = '#F4F6FFFF'; SOFT = '#B9C3F2FF'; c = []
    pill = lambda x, w, a, b: IMG(gradient(w, 32, a, b, 16), x, 0, w, 32)
    c += [pill(0, 104, '#19C2FF', '#6C8CFF'), T('● 1 2 3', 14, 5, 84, 16, INK), pill(112, 246, '#2B3160', '#3A4180'), M('gpuNameShort', 124, 5, 222, 16, WHITE, align='center'), pill(366, 104, '#FF8AC6', '#FF6B7A'), M('systemTime', 376, 5, 84, 16, INK, align='center')]
    c += [IMG(frame(W, 148, 58, '#8EE53F', '#19C2FF', fill=FILL), 0, 36, W, 148), T('FPS', 18, 37, 58, 16, INK, 'center'), M('fpsCurrent', 20, 60, 210, 84, WHITE, h=110),
          T('1% low', 238, 58, 100, 20, WHITE), M('fps1pctLow', 236, 80, 100, 40, '#FFD166FF'), T('avg', 356, 58, 80, 20, WHITE), M('fps', 354, 80, 100, 40, '#4FE3E3FF'), CHART(236, 130, 218, 46, '#8EE53FFF', 3.5)]
    c[-2], c[-1] = c[-2], c[-1]
    for x, p, title, a, b in ((0, 'gpu', 'gpu', '#FFD166', '#FF6B7A'), (239, 'cpu', 'cpu', '#4FE3E3', '#9B7BFF')):
        c += [IMG(frame(231, 126, 58, a, b, fill=FILL), x, 188, 231, 126), T(title.upper(), x + 18, 189, 58, 16, INK, 'center'), M(p + 'Load', x + 18, 209, 130, 46, WHITE, '%', 24, h=62),
              M(p + 'Temp', x + 18, 264, 90, 24, WHITE, '°C', 16), M(p + 'Power', x + 112, 264, 100, 24, WHITE, 'W', 16, align='right'), BAR(p + 'Load', x + 18, 296, 195, a + 'FF', '#3A4180FF', 7)]
    c += [IMG(frame(W, 62, 58, '#E58CFF', '#6C8CFF', fill=FILL), 0, 318, W, 62), T('MEM', 18, 319, 58, 16, INK, 'center')]
    for x, k, n in ((20, 'vram', 'vram'), (246, 'ram', 'ram')): c += [T(n, x, 345, 64, 20, WHITE), M(k + 'Used', x + 62, 338, 150, 28, WHITE, 'GB', 17, digits=1)]
    design('Linux-Tiling', 'TILING - Tiled Desktop', W, 380, c, font=MONO, radius=0, missing='#FFFFFFA6', values=VALUES)


# 7 ADWAITA: the light GNOME: rows in rounded white lists, coloured round symbols, pills
def adwaita():
    W = 430; BG, CARD, TEXT, MUTED, HAIR = '#F2F2F5F8', '#FFFFFFFF', '#1D1D20FF', '#5E5C64FF', '#00000022'; c = []
    c += [IMG(gradient(W, 486, BG, BG, 18), 0, 0, W, 486), IMG(penguin(1, coat='#241F31'), 16, 11, 25, 30, fit='contain'), T('CapFrameX', 0, 13, W, 18, TEXT, 'center'), M('systemTime', W - 90, 14, 74, 17, MUTED, align='right')]
    c += [IMG(gradient(W - 24, 134, '#3584E4', '#9141AC', 14), 12, 50, W - 24, 134), M('fpsCurrent', 28, 50, 192, 92, '#FFFFFFFF', h=124), T('FPS', 30, 154, 60, 18, '#FFFFFFE6'),
          T('1% Low', 232, 72, 90, 18, '#FFFFFFF0'), M('fps1pctLow', 306, 58, 86, 38, align='right'), T('Average', 232, 130, 90, 18, '#FFFFFFF0'), M('fps', 306, 116, 86, 38, align='right')]
    y = 194
    for p, name, tint, dark in (('gpu', 'gpuNameShort', '#2EC27E', '#1B8553'), ('cpu', 'cpuNameShort', '#FF7800', '#C64600')):
        c += [IMG(gradient(W - 24, 106, CARD, CARD, 14), 12, y, W - 24, 106), IMG(circle(40, tint), 24, y + 12, 40, 40), T(p.upper(), 22, y + 21, 44, 16, '#FFFFFFFF', 'center'), M(name, 76, y + 19, 220, 22, TEXT),
              M(p + 'Load', W - 130, y + 10, 104, 36, TEXT, '%', 20, MUTED, align='right'), LINE(24, y + 62, W - 48, HAIR), M(p + 'Temp', 24, y + 68, 120, 24, dark + 'FF', '°C', 16, MUTED), M(p + 'Power', W - 146, y + 68, 120, 24, dark + 'FF', 'W', 16, MUTED, align='right'),
              BAR(p + 'Load', 140, y + 80, 150, tint + 'FF', '#DEDDDAFF', 8)]
        y += 114
    c += [IMG(gradient(W - 24, 52, CARD, CARD, 14), 12, y, W - 24, 52)]
    for x, k, col in ((26, 'vram', '#813D9C'), (222, 'ram', '#1A5FB4')): c += [T(k.upper(), x, y + 15, 66, 17, col + 'FF'), M(k + 'Used', x + 62, y + 8, 116, 27, TEXT, 'GB', 16, MUTED, align='right', digits=1)]
    design('Linux-Adwaita', 'ADWAITA - Light', W, 486, c, font='Segoe UI', radius=0, values=VALUES)


DESIGNS = (fetch, tiling, adwaita)
