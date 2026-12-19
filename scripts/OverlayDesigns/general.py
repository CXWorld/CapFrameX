"""The designs of 2.0 for every PC."""
from kit import *

BLUE, SKY, LIME, AMBER, ORANGE, VIOLET, PINK = '#0271F9', '#19C2FF', '#A6F04B', '#FFC23D', '#FF8A1F', '#7B3FF2', '#F0369A'
INK = '#0B1424'

# 1 SPECTRUM: one colour per thing, the colour on the plate and the text in black or white on it
def spectrum():
    W = 460; c = []
    c += [IMG(gradient(W, 136, '#0052F0', '#12B5FF', 16, gloss=.10), 0, 0, W, 136),
          M('fpsCurrent', 22, 16, 226, 92, h=118), IMG(mark(116, '#FFFFFF'), 22, 12, 34, 20, fit='contain'), T('FPS', 64, 11, 80, 18, '#FFFFFFE6'),
          T('1% LOW', 250, 30, 90, 18, '#FFFFFFE6'), M('fps1pctLow', 340, 12, 100, 46, '#D9FF8AFF', align='right'),
          T('AVG', 250, 88, 90, 18, '#FFFFFFE6'), M('fps', 340, 70, 100, 46, align='right')]
    c += [IMG(gradient(W, 92, '#1B2440', '#26345E', 16), 0, 144, W, 92),
          T('FRAME TIME', 22, 151, 140, 19, '#E3EBFF'), M('frametime', 22, 170, 130, 38, LIME, 'ms', 20, digits=1),
          CHART(160, 156, 282, 70, LIME, 3)]
    for x, key, name, a, b in ((0, 'gpu', 'gpuNameShort', '#B9F24D', '#35D07F'), (234, 'cpu', 'cpuNameShort', '#FFD23F', '#FF8A1F')):
        w = 226; dim = INK + 'CC'
        c += [IMG(gradient(w, 148, a, b, 16, gloss=.12), x, 244, w, 148), M(name, x + 18, 252, w - 30, 21, INK),
              M(key + 'Load', x + 18, 274, 130, 58, INK, '%', 28, h=78),
              M(key + 'Temp', x + 18, 348, 84, 25, INK, '°C', 17), M(key + 'Power', x + 110, 348, 100, 25, INK, 'W', 17, align='right')]
    for x, key, name, a, b in ((0, 'vram', 'VRAM', '#6B2BEB', '#A855F7'), (234, 'ram', 'RAM', '#D61F7E', '#FF5C8A')):
        c += [IMG(gradient(226, 58, a, b, 16, gloss=.10), x, 400, 226, 58), T(name, x + 18, 417, 80, 19, '#FFFFFFE6'),
              M(key + 'Used', x + 84, 407, 126, 32, '#FFFFFFFF', 'GB', 18, align='right', digits=1)]
    design('Spectrum', 'SPECTRUM', W, 458, c, radius=16)

# 2 DAYLIGHT: the light theme of 2.0 as an overlay: white cards, dark figures, colour where something is measured
def daylight():
    W = 440; TEXT, MUTED = '#10141AFF', '#4D5665FF'; CARD = '#FFFFFFF5'; LINE = '#0F172A1F'; c = []
    c += [BOX(0, 0, W, 204, CARD, border=LINE, bw=1), M('fpsCurrent', 20, 12, 236, 94, '#0263DDFF', h=122), T('FPS', 24, 9, 60, 19, MUTED),
          IMG(gradient(178, 50, '#C9F59A', '#B2EE74', 12), 248, 14, 178, 50), T('1% LOW', 260, 26, 84, 20, '#1F4708FF'), M('fps1pctLow', 338, 17, 78, 34, '#173503FF', align='right'),
          IMG(gradient(178, 50, '#BBDBFF', '#9CC9FF', 12), 248, 70, 178, 50), T('AVG', 260, 82, 84, 20, '#083C82FF'), M('fps', 338, 73, 78, 34, '#052C61FF', align='right'),
          CHART(20, 126, 306, 66, '#0271F9FF', 3.5), M('frametime', 330, 144, 92, 28, TEXT, 'ms', 16, MUTED, align='right', digits=1)]
    y = 212
    for key, name, tint, dark in (('gpu', 'gpuNameShort', '#17B26A', '#0C7A46'), ('cpu', 'cpuNameShort', '#F97316', '#B64A05')):
        c += [BOX(0, y, W, 118, CARD, border=LINE, bw=1), IMG(gradient(8, 86, tint, tint, 8, corners=(0, 1, 1, 0)), 0, y + 16, 8, 86), M(name, 24, y + 7, 300, 22, dark + 'FF'),
              M(key + 'Load', 24, y + 34, 130, 40, TEXT, '%', 22, MUTED), M(key + 'Temp', 164, y + 34, 130, 40, TEXT, '°C', 22, MUTED), M(key + 'Power', 290, y + 34, 130, 40, TEXT, 'W', 22, MUTED, align='right'),
              BAR(key + 'Load', 24, y + 94, W - 46, tint + 'FF', '#E6EAF0FF', 9)]
        y += 126
    c += [BOX(0, y, W, 60, CARD, border=LINE, bw=1)]
    for x, key, name, dark in ((24, 'vram', 'VRAM', '#6D28D9'), (236, 'ram', 'RAM', '#BE185D')):
        c += [T(name, x, y + 19, 70, 19, dark + 'FF'), M(key + 'Used', x + 60, y + 10, 124, 30, TEXT, 'GB', 18, MUTED, align='right', digits=1)]
    design('Daylight', 'DAYLIGHT', W, y + 60, c, radius=14)

# 3 SCOREBOARD: the GPU against the CPU, the frame rate in the middle, as a match on television
def scoreboard():
    W, H = 1180, 130; c = []; b = 88
    c += [IMG(polygon(470, b, [(29, 0), (470, 0), (470, b), (0, b)], '#12B866', '#9BEF3F'), 0, 0, 470, b),
          IMG(polygon(470, b, [(0, 0), (441, 0), (470, b), (0, b)], '#FFC233', '#FF6A1F'), 710, 0, 470, b),
          IMG(polygon(324, H, [(0, 0), (324, 0), (290, H), (34, H)], '#0A49E0', '#14A8FF'), 428, 0, 324, H)]
    G, O = '#04240FFF', '#2E1000FF'
    c += [M('gpuNameShort', 48, 5, 220, 25, G), M('gpuTemp', 48, 36, 100, 35, G, '°C', 21), M('gpuPower', 152, 36, 120, 35, G, 'W', 21), M('gpuLoad', 270, 5, 150, 58, G, '%', 30, align='right', h=78)]
    c += [M('cpuNameShort', 912, 5, 220, 25, O, align='right'), M('cpuTemp', 1032, 36, 100, 35, O, '°C', 21, align='right'), M('cpuPower', 908, 36, 120, 35, O, 'W', 21, align='right'), M('cpuLoad', 762, 5, 150, 58, O, '%', 30, h=78)]
    c += [M('fpsCurrent', 480, 0, 220, 80, '#FFFFFFFF', 'FPS', 22, '#FFFFFFE6', align='center', h=100), T('1% LOW', 474, 97, 80, 19, '#FFFFFFFF'), M('fps1pctLow', 544, 90, 56, 27, '#D9FF8AFF'),
          T('AVG', 618, 97, 50, 19, '#FFFFFFFF'), M('fps', 659, 90, 56, 27)]
    design('Scoreboard', 'SCOREBOARD', W, H, c, radius=0)

# 4 SHORTS: for vertical videos and small screens: three numbers nobody can miss
def shorts():
    W = 420; c = []
    c += [IMG(gradient(W, 190, '#0247E8', '#8B2BFF', 28, gloss=.14), 0, 0, W, 190), M('fpsCurrent', 10, 12, W - 20, 128, '#FFFFFFFF', align='center', h=176),
          IMG(gradient(206, 92, '#C8FF5A', '#4BE08A', 24, gloss=.10), 0, 198, 206, 92), T('1% LOW', 20, 207, 120, 20, INK), M('fps1pctLow', 20, 226, 166, 46, INK),
          IMG(gradient(206, 92, '#FFD447', '#FF7A1A', 24, gloss=.10), 214, 198, 206, 92), M('gpuTemp', 234, 226, 170, 46, INK, '°C', 26), T('GPU', 234, 207, 120, 20, INK),
          IMG(mark(160, '#FFFFFF'), 20, 14, 56, 30, fit='contain'), T('FPS', W - 90, 16, 70, 24, '#FFFFFFE6', 'right')]
    design('Shorts', 'SHORTS', W, 290, c, radius=24)


DESIGNS = (spectrum, daylight, scoreboard, shorts)
