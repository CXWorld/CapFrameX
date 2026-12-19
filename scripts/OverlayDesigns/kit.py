"""What the designs are made of: tiles of CapFrameX 1.9's tile document, and the pictures drawn for them."""
import base64
import io
import json
import os

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, '..', '..'))
WORK = os.environ.get('OVERLAY_DESIGN_WORK') or os.path.join(REPO, 'temp', 'overlay-designs')
OUT = os.path.join(WORK, 'out')    # what is built: <id>.tile.json, then <id>.json and pictures of it
OLD = os.path.join(WORK, 'old')    # the designs of 1.9 as tile documents, for what the new ones take over
ICONS = os.path.join(REPO, 'source', 'CapFrameX', 'Icons', 'CX_Concepts', 'Production')
CLEAR = '#00000000'


def rgb(c): c = c.lstrip('#'); return tuple(int(c[i:i + 2], 16) for i in (0, 2, 4)) + ((int(c[6:8], 16),) if len(c) == 8 else (255,))


def uri(im, colors=0):
    b = io.BytesIO()
    if colors: im = im.quantize(colors, method=Image.FASTOCTREE)
    im.save(b, 'PNG', optimize=True)
    return 'data:image/png;base64,' + base64.b64encode(b.getvalue()).decode()


def gradient(w, h, a, b, radius=0, angle=(1, .35), corners=(1, 1, 1, 1), gloss=0.0, s=2):
    """A plate with a gradient from a to b and rounded corners, at twice its size."""
    W, H = int(w * s), int(h * s); x, y = np.meshgrid(np.linspace(0, 1, W), np.linspace(0, 1, H))
    # In steps nobody sees, so that the picture packs into a few kilobytes.
    t = (np.round(np.clip((x * angle[0] + y * angle[1]) / (angle[0] + angle[1]), 0, 1) * 90) / 90)[..., None]
    p = np.array(rgb(a), float) * (1 - t) + np.array(rgb(b), float) * t
    if gloss: p[..., :3] += (255 - p[..., :3]) * gloss * (np.round(np.clip(1 - y * 2.2, 0, 1) * 16) / 16)[..., None]
    im = Image.fromarray(p.round().astype('uint8'), 'RGBA')
    if radius:
        m = Image.new('L', (W * 2, H * 2), 0)
        ImageDraw.Draw(m).rounded_rectangle((0, 0, W * 2 - 1, H * 2 - 1), radius * s * 2, fill=255, corners=tuple(bool(c) for c in corners))
        m = m.resize((W, H), Image.LANCZOS); im.putalpha(Image.fromarray((np.asarray(m, float) * np.asarray(im)[..., 3] / 255).astype('uint8')))
    return im


def polygon(w, h, points, a, b=None, s=3):
    """A shape with a gradient; the points in units of the tile."""
    W, H = int(w * s), int(h * s); m = Image.new('L', (W * 2, H * 2), 0)
    ImageDraw.Draw(m).polygon([(x * s * 2, y * s * 2) for x, y in points], fill=255)
    im = gradient(w, h, a, b or a, s=s); im.putalpha(m.resize(im.size, Image.LANCZOS)); return im


def T(text, x, y, w, size, color='#FFFFFFFF', align='left', h=None):
    return dict(kind='text', text=text, x=x, y=y, frameWidth=w, frameHeight=h or round(size * 1.42), valueSize=size, color=color, align=align, padding=0, backgroundColor=CLEAR, borderWidth=0)


def M(key, x, y, w, size, color='#FFFFFFFF', unit=None, unitSize=None, unitColor=None, align='left', digits=0, scale=1, h=None, **more):
    d = dict(kind='metric', key=key, labelPosition='none', x=x, y=y, frameWidth=w, frameHeight=h or round(size * 1.42), valueSize=size, valueColor=color,
             unit=unit or '', unitSize=unitSize or min(72, max(6, round(size * .55))), unitColor=unitColor or color, align=align, digits=digits, valueScale=scale, padding=0, backgroundColor=CLEAR, borderWidth=0)
    if key.endswith(('Name', 'NameShort', 'Version', 'Driver', 'Api', 'systemTime')):
        for k in ('valueScale', 'digits'): d.pop(k)
    return d | more


def IMG(im, x, y, w, h, colors=0, fit='stretch', opacity=1, layer=None):
    """A picture. A large one gets a layer of its own, 'under' or 'over' the rest: the file holds whatever lies in a
    container three times."""
    return (dict(_layer=layer) if layer else {}) | dict(kind='image', dataUri=uri(im, colors), x=x, y=y, frameWidth=w, frameHeight=h, fit=fit, opacity=opacity, padding=0, backgroundColor=CLEAR, borderWidth=0)


def BOX(x, y, w, h, color=CLEAR, children=(), border=None, bw=0):
    d = dict(kind='container', x=x, y=y, frameWidth=w, frameHeight=h, padding=0, backgroundColor=color, borderWidth=bw, children=list(children))
    if border: d['borderColor'] = border
    return d


def BAR(key, x, y, w, color, track, thickness=8, maximum=100, minimum=0):
    return dict(kind='bar', key=key, label='', x=x, y=y, frameWidth=w, frameHeight=thickness + 2, thickness=thickness, showValue=False, minimum=minimum, maximum=maximum,
                color=color, trackColor=track, padding=0, backgroundColor=CLEAR, borderWidth=0, unit='')


def CHART(x, y, w, h, color, width=3, grid=False, labels=False, labelColor='#FFFFFFFF', gridColor='#FFFFFF33', key='frametimes', lines=None, title=''):
    d = dict(kind='chart', key=key, label=title, x=x, y=y, frameWidth=w, frameHeight=h, color=color, chartLineWidth=width, showBackground=False, showBorder=False, showLabels=labels, currentValue=False,
             showGridLines=grid, labelColor=labelColor, chartBorderColor=gridColor, padding=0, backgroundColor=CLEAR, borderWidth=0, unit='ms')
    if lines: d['chartLines'] = lines
    return d


def design(id, title, w, h, children, font='Bahnschrift', radius=14, values=None, missing='#0B1424A6', **doc):
    """Writes a design: its tile document, and the readings its picture shows in place of the sample's.

    `missing` is the dash of a reading this PC does not have. The renderer draws it in the design's text colour
    whatever the tile says, so it has to be seen on every plate: a dark tone that lets a third of the plate through."""
    layers = {None: [], 'under': [], 'over': []}
    for tile in children: layers[tile.pop('_layer', None)].append(tile)
    body = dict(layout='canvas', width=max(220, w), canvasHeight=max(64, h), padding=0, gap=0, radius=radius, fontFamily=font, gridSize=4, textColor=missing,
                tiles=[*layers['under'], BOX(0, 0, w, h, CLEAR, layers[None]), *layers['over']], _render=dict(name=title, values=values or {})) | doc
    save(id, body)


def save(id, body):
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, id + '.tile.json'), 'w', encoding='utf-8') as file:
        json.dump(body, file)


def mark(size, color=None):
    """The CapFrameX mark, cut to what is drawn."""
    im = Image.open(os.path.join(ICONS, 'CX_A1_Mark_Master.png')).convert('RGBA'); im = im.crop(im.getchannel('A').getbbox())
    if color:
        a = np.asarray(im).copy(); lime = (a[..., 1].astype(int) - a[..., 2] > 60); a[~lime, :3] = rgb(color)[:3]; im = Image.fromarray(a)
    im.thumbnail((size, size), Image.LANCZOS); return im


def LINE(x, y, w, color, thick=1):
    """A thin line: a tile is at least 8 high, so it is a picture with one row in it."""
    im = Image.new('RGBA', (8, 16)); ImageDraw.Draw(im).rectangle((0, 8 - thick, 7, 7 + thick), fill=rgb(color)); return IMG(im, x, y - 4, w, 8)
