/*
 * CapFrameX 2.0 UI mockups - shell and drawing.
 *
 * Builds the application window around the view templates of this page: the title bar the page
 * draws itself (with the window buttons of Windows 11, GNOME or KDE Plasma), the rail, the status
 * bar. Charts are drawn from seeded pseudo-random series, so every render shows the same picture.
 *
 * State lives in the URL hash:
 * #view=analysis&theme=dark&os=windows[&look=uniform][&diff=on][&zoom=100][&bare=1].
 * "bare" shows the window alone at its real size, which is what a screenshot baseline needs
 * (with "deco" it keeps the title bar KWin draws). "shot" is for pictures to publish: the window on
 * the platform's desktop, without the controls of this page, labelled as a concept with sample
 * data unless "label=0".
 *
 * Two looks. "Adapted" (the default, decided 2026-12-07) follows the desktop: on GNOME header bars
 * per pane, no status bar, Adwaita surfaces and controls; on KDE Plasma the title bar KWin draws, a
 * toolbar below it, Breeze surfaces and controls; on Windows the application's own title bar with
 * Fluent control shapes. The font is the desktop's. "Uniform" is the first proposal: one look
 * everywhere, in which only the window buttons, the corners and the texts the service supplies per
 * platform (`data-only`) differ. Layout, content and charts are the same in both and on every
 * platform; a skin is tokens, control shapes and the shell's header, nothing in a view.
 * "Differences" outlines the platform texts and window buttons, and a switch of the platform
 * outlines them for a moment by itself.
 */
(() => {
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];
  const ic = (name, cls = '') => `<svg class="i ${cls}" aria-hidden="true"><use href="#i-${name}"/></svg>`;

  const RAIL = [
    { id: 'capture', ic: 'camera', label: 'Capture' },
    { id: 'analysis', ic: 'chart-line', label: 'Analysis' },
    { id: 'overlay', ic: 'eye', label: 'Overlay' },
    { id: 'comparison', ic: 'arrows-left-right', label: 'Compare' },
    { id: 'aggregation', ic: 'stack-2', label: 'Aggregate' },
    { id: 'sensor', ic: 'activity', label: 'Sensors' },
    { id: 'report', ic: 'file-description', label: 'Report' },
    { id: 'cloud', ic: 'cloud', label: 'Cloud' },
  ];
  const VIEWS = [
    ['analysis', 'Analysis'], ['capture', 'Capture'], ['overlay', 'Overlay'], ['comparison', 'Comparison'],
    ['sensor', 'Sensors'], ['settings', 'Settings'], ['capture-compact', 'Capture mode (compact)'],
    ['aggregation', 'Aggregation'],
    ['report', 'Report'],
  ];
  const THEMES = [['dark', 'Dark'], ['light', 'Light']];
  const PLATFORMS = [['windows', 'Windows 11'], ['gnome', 'Linux · GNOME'], ['kde', 'Linux · KDE Plasma'], ['cachyos', 'Linux · CachyOS']];
  // A distribution is its desktop with settings of its own. CachyOS ships KDE Plasma with stock
  // Breeze Dark (cachyos-kde-settings), so only the desktop around the window differs from "kde".
  const DESKTOP_OF = { cachyos: 'kde' };
  const LOOKS = [['adapted', 'Adapted to the desktop'], ['uniform', 'Uniform']];
  const DIFFS = [['off', 'Off'], ['on', 'Outline']];
  const ZOOMS = [['fit', 'Fit'], ['100', '100 %']];

  const LOGO = `<svg width="24" height="24" viewBox="0 0 32 32" aria-label="CapFrameX"><rect width="32" height="32" rx="7" fill="#0271f9"/><path d="M14 9.5H9.2L6 12.7v6.6l3.2 3.2H14" fill="none" stroke="#fff" stroke-width="2.6" stroke-linejoin="round" stroke-linecap="round"/><path d="M16.5 9.5l10 13" stroke="#fff" stroke-width="2.6" stroke-linecap="round"/><path d="M26.5 9.5l-10 13" stroke="#8ee53f" stroke-width="2.6" stroke-linecap="round"/></svg>`;

  const glyph = (d, w = 1) => `<svg width="10" height="10" viewBox="0 0 10 10" fill="none" stroke="currentColor" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"><path d="${d}"/></svg>`;
  const WINDOW_BUTTONS =
    `<div class="wc win11"><button title="Minimize">${glyph('M0 5.5h10')}</button><button title="Maximize">${glyph('M.5 .5h9v9h-9z')}</button><button class="x" title="Close">${glyph('M0 0l10 10M10 0L0 10')}</button></div>` +
    `<div class="wc adw"><button title="Minimize">${glyph('M2 7.5h6', 1.4)}</button><button title="Maximize">${glyph('M2.2 2.2h5.6v5.6H2.2z', 1.4)}</button><button title="Close">${glyph('M2.2 2.2l5.6 5.6M7.8 2.2L2.2 7.8', 1.4)}</button></div>` +
    `<div class="wc breeze"><button title="Minimize">${glyph('M1.5 3.5L5 7l3.5-3.5', 1.3)}</button><button title="Maximize">${glyph('M1.5 6.5L5 3l3.5 3.5', 1.3)}</button><button class="x" title="Close">${glyph('M1.5 1.5l7 7M8.5 1.5l-7 7', 1.3)}</button></div>`;

  const state = { view: 'analysis', theme: 'dark', os: 'windows', look: 'adapted', diff: 'off', zoom: 'fit', bare: false };

  function readHash() {
    const p = new URLSearchParams(location.hash.slice(1));
    for (const key of ['view', 'theme', 'os', 'look', 'diff', 'zoom']) if (p.get(key)) state[key] = p.get(key);
    state.bare = p.get('bare') === '1';
    state.deco = p.get('deco') === '1';
    state.shot = p.get('shot') === '1';
    state.label = p.get('label') !== '0';
  }

  function writeHash() {
    const p = new URLSearchParams({ view: state.view, theme: state.theme, os: state.os });
    if (state.look !== 'adapted') p.set('look', state.look);
    if (state.diff !== 'off') p.set('diff', state.diff);
    if (state.zoom !== 'fit') p.set('zoom', state.zoom);
    if (state.shot) p.set('shot', '1');
    if (state.shot && !state.label) p.set('label', '0');
    if (state.bare) p.set('bare', '1');
    if (state.bare && state.deco) p.set('deco', '1');
    // A preview pane may show the page from an address whose history cannot be rewritten.
    try { history.replaceState(null, '', '#' + p); } catch { /* the state still lives in memory */ }
  }

  /* ---------- series ---------- */
  function mulberry(a) {
    return () => {
      a |= 0; a = (a + 0x6d2b79f5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  /** A frame-time-like series: slow drift, frame-to-frame jitter, a few small hitches, set spikes. */
  function gen({ seed = 1, n = 600, base = 7, jit = 1.6, drift = 1, hitch = 0.012, spikes = [] }) {
    const r = mulberry(seed);
    const out = [];
    let wander = 0;
    for (let i = 0; i < n; i++) {
      wander = (wander + (r() - 0.5) * jit * 0.35 * drift) * 0.97;
      let v = base + wander + (r() - 0.5) * jit;
      if (r() < hitch) v += r() * jit * 2.2;
      out.push(Math.max(base * 0.3, v));
    }
    for (const [i, v] of spikes) out[i] = v;
    return out;
  }

  const movingAverage = (d, w) => d.map((_, i) => {
    let sum = 0, count = 0;
    for (let k = Math.max(0, i - w); k <= Math.min(d.length - 1, i + w); k++) { sum += d[k]; count++; }
    return sum / count;
  });

  const CHARTS = {
    'an-ft': {
      y: [0, 28], yTicks: [0, 5, 10, 15, 20, 25], x: 60, xTicks: [0, 10, 20, 30, 40, 50, 60], unit: 'ms',
      series: [{ seed: 7, n: 760, base: 7, jit: 1.9, spikes: [[396, 26.4], [397, 12.8], [131, 14.9], [612, 16.2]], color: 'var(--series-1)', area: true }],
      average: true, threshold: { v: 17.6, label: 'Stutter threshold · 2.5 × average' },
      annot: { s: 0, i: 396, label: '26.4 ms spike' },
      cursor: { f: 0.27, title: '16.21 s', rows: [['Frame time', '7.4 ms'], ['FPS', '135.1'], ['Moving average', '7.1 ms']] },
    },
    'cap-live': {
      y: [0, 16], yTicks: [0, 4, 8, 12], x: 20, xTicks: [0, 5, 10, 15, 20], xSuffix: ' s', unit: 'ms',
      series: [{ seed: 21, n: 380, base: 6.9, jit: 1.7, part: 0.62, color: 'var(--series-1)', area: true }],
      average: true, now: 0.62,
    },
    'cmp-ft': {
      y: [0, 26], yTicks: [0, 10, 20], x: 60, xTicks: [0, 15, 30, 45, 60], unit: 'ms',
      series: [
        { seed: 31, n: 420, base: 9.5, jit: 1.5, color: 'var(--series-1)' },
        { seed: 32, n: 420, base: 9.7, jit: 1.7, color: 'var(--series-2)' },
        { seed: 33, n: 420, base: 10.3, jit: 2.0, color: 'var(--series-3)' },
        { seed: 34, n: 420, base: 13.0, jit: 3.6, hitch: 0.03, color: 'var(--series-4)' },
      ],
    },
    'sen-temp': {
      y: [40, 100], yTicks: [40, 60, 80, 100], x: 120, xTicks: [0, 30, 60, 90, 120], unit: '°C',
      series: [
        { seed: 41, n: 240, base: 84, jit: 0.9, drift: 2.4, hitch: 0, color: 'var(--series-2)' },
        { seed: 42, n: 240, base: 71, jit: 0.6, drift: 2.2, hitch: 0, color: 'var(--series-1)' },
        { seed: 43, n: 240, base: 62, jit: 1.6, drift: 3, hitch: 0, color: 'var(--series-3)' },
      ],
    },
    'sen-power': {
      y: [0, 600], yTicks: [0, 200, 400, 600], x: 120, xTicks: [0, 30, 60, 90, 120], unit: 'W',
      series: [
        { seed: 51, n: 240, base: 412, jit: 26, drift: 1.6, hitch: 0, color: 'var(--series-1)', area: true },
        { seed: 52, n: 240, base: 118, jit: 14, drift: 2, hitch: 0, color: 'var(--series-3)' },
      ],
    },
    'cc-live': {
      y: [0, 18], yTicks: [6, 12], yLabels: false, xLabels: false,
      series: [{ seed: 21, n: 200, base: 6.9, jit: 1.7, part: 0.62, color: 'var(--series-1)', area: true }], now: 0.62,
    },
    osd: {
      y: [0, 22], yTicks: [5.5, 11, 16.5], yLabels: false, xLabels: false, fixed: true,
      series: [{ seed: 61, n: 150, base: 6.9, jit: 1.8, spikes: [[96, 15.5]], color: '#3fe06a' }],
      threshold: { v: 17.3, color: '#ff7352' },
    },
  };

  let uid = 0;

  function drawChart(el) {
    const c = CHARTS[el.dataset.chart];
    const W = el.clientWidth, H = el.clientHeight;
    const m = { l: c.yLabels === false ? 2 : 34, r: c.yLabels === false ? 2 : 10, t: 8, b: c.xLabels === false ? 3 : 20 };
    const pw = W - m.l - m.r, ph = H - m.t - m.b, [y0, y1] = c.y;
    const Y = (v) => m.t + ph * (1 - (Math.min(y1, Math.max(y0, v)) - y0) / (y1 - y0));
    const grid = c.fixed ? 'rgb(255 255 255 / .12)' : 'var(--line)';
    let svg = `<svg width="${W}" height="${H}">`, html = '';

    for (const t of c.yTicks) {
      const y = Math.round(Y(t)) + 0.5;
      svg += `<line x1="${m.l}" x2="${W - m.r}" y1="${y}" y2="${y}" style="stroke:${grid}"/>`;
      if (c.yLabels !== false) svg += `<text class="ax" x="${m.l - 7}" y="${y + 3.5}" text-anchor="end">${t}</text>`;
    }
    if (c.yLabels !== false) svg += `<text class="ax" x="${m.l + 6}" y="${m.t + 11}">${c.unit}</text>`;
    if (c.xLabels !== false) {
      c.xTicks.forEach((t, k) => {
        const x = m.l + (pw * t) / c.x;
        const anchor = k === 0 ? 'start' : k === c.xTicks.length - 1 ? 'end' : 'middle';
        svg += `<text class="ax" x="${x}" y="${H - 4}" text-anchor="${anchor}">${t}${c.xSuffix ?? (k === c.xTicks.length - 1 ? ' s' : '')}</text>`;
      });
    }

    c.series.forEach((s, index) => {
      const data = gen(s);
      const shown = s.part ? Math.round(data.length * s.part) : data.length;
      const X = (i) => m.l + (pw * i) / (data.length - 1);
      const line = (d) => d.slice(0, shown).map((v, i) => (i ? 'L' : 'M') + X(i).toFixed(1) + ' ' + Y(v).toFixed(1)).join('');

      if (s.area) {
        const id = 'g' + ++uid;
        svg += `<defs><linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:${s.color};stop-opacity:.26"/><stop offset="1" style="stop-color:${s.color};stop-opacity:0"/></linearGradient></defs>`;
        svg += `<path d="${line(data)}L${X(shown - 1).toFixed(1)} ${m.t + ph}L${m.l} ${m.t + ph}Z" fill="url(#${id})"/>`;
      }
      svg += `<path d="${line(data)}" fill="none" style="stroke:${s.color}" stroke-width="${c.series.length > 1 ? 1.15 : 1.25}" stroke-linejoin="round"/>`;
      if (c.average && index === 0) {
        svg += `<path d="${line(movingAverage(data, 22))}" fill="none" style="stroke:var(--text)" stroke-width="1.5" opacity=".55"/>`;
      }
      if (c.annot && c.annot.s === index) {
        const x = X(c.annot.i), y = Y(data[c.annot.i]);
        svg += `<line x1="${x}" x2="${x}" y1="${y}" y2="${m.t + ph}" style="stroke:var(--alert)" stroke-dasharray="2 3" opacity=".6"/><circle cx="${x}" cy="${y}" r="3.5" style="fill:var(--alert)"/>`;
        html += `<div class="annot" style="left:${x + 9}px;top:${y - 9}px">${c.annot.label}</div>`;
      }
      if (c.cursor && index === 0) {
        const i = Math.round((data.length - 1) * c.cursor.f), x = X(i), y = Y(data[i]);
        svg += `<line x1="${x}" x2="${x}" y1="${m.t}" y2="${m.t + ph}" style="stroke:var(--text-3)"/><circle cx="${x}" cy="${y}" r="3.5" style="fill:var(--bg-card);stroke:${s.color}" stroke-width="2"/>`;
        html += `<div class="tip" style="left:${x + 12}px;top:${m.t + 6}px"><h6>${c.cursor.title}</h6>${c.cursor.rows.map(([k, v]) => `<span>${k}</span><b>${v}</b>`).join('')}</div>`;
      }
    });

    if (c.threshold) {
      const y = Math.round(Y(c.threshold.v)) + 0.5, color = c.threshold.color ?? 'var(--alert)';
      svg += `<line x1="${m.l}" x2="${W - m.r}" y1="${y}" y2="${y}" style="stroke:${color}" stroke-dasharray="5 4" opacity=".75"/>`;
      if (c.threshold.label) svg += `<text class="ax" x="${W - m.r - 2}" y="${y - 5}" text-anchor="end" style="fill:${color}">${c.threshold.label}</text>`;
    }
    if (c.now) {
      const x = m.l + pw * c.now;
      svg += `<line x1="${x}" x2="${x}" y1="${m.t}" y2="${m.t + ph}" style="stroke:var(--alert)" opacity=".8"/>`;
    }
    el.innerHTML = svg + '</svg>' + html;
  }

  /** data-spark="seed,base,jitter[,spikeIndex,spikeValue]" */
  function drawSpark(el) {
    const [seed, base, jit, si, sv] = el.dataset.spark.split(',').map(Number);
    const data = gen({ seed, n: 64, base, jit, drift: 1.6, spikes: si ? [[si, sv]] : [] });
    const lo = Math.min(...data), hi = Math.max(...data), span = hi - lo || 1;
    const points = data.map((v, i) => `${((100 * i) / (data.length - 1)).toFixed(1)},${(18 - (16 * (v - lo)) / span).toFixed(1)}`);
    el.setAttribute('viewBox', '0 0 100 20');
    el.setAttribute('preserveAspectRatio', 'none');
    el.innerHTML = (el.dataset.fill ? `<polygon points="0,20 ${points.join(' ')} 100,20" fill="currentColor" opacity=".16"/>` : '') +
      `<polyline points="${points.join(' ')}" fill="none" stroke="currentColor" stroke-width="1.2" vector-effect="non-scaling-stroke" stroke-linejoin="round"/>`;
  }

  /** data-ring="value[,value...]" data-colors="var(--good),..." data-size="64" data-width="6" */
  function drawRing(el) {
    const size = Number(el.dataset.size ?? 64), width = Number(el.dataset.width ?? 6);
    const values = el.dataset.ring.split(',').map(Number);
    const colors = (el.dataset.colors ?? 'var(--good),var(--alert),var(--warn)').split(',');
    const r = (size - width) / 2, len = 2 * Math.PI * r;
    let offset = 0, arcs = '';
    values.forEach((v, i) => {
      const part = (len * v) / 100;
      arcs += `<circle cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" style="stroke:${colors[i]}" stroke-width="${width}" stroke-dasharray="${Math.max(part - (values.length > 1 ? 1.5 : 0), 0.01)} ${len}" stroke-dashoffset="${-offset}" stroke-linecap="${values.length > 1 ? 'butt' : 'round'}" transform="rotate(-90 ${size / 2} ${size / 2})"/>`;
      offset += part;
    });
    el.innerHTML = `<svg width="${size}" height="${size}" style="display:block"><circle cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" style="stroke:var(--bg-inset)" stroke-width="${width}"/>${arcs}</svg>`;
  }

  /* ---------- shell ---------- */
  function titleBar(template, compact) {
    const mode = compact
      ? `<button class="ibtn" title="Switch to the full application">${ic('layout-sidebar')}</button>`
      : `<button class="btn ghost sm" title="App mode: Full, Capture, Overlay">${ic('layout-sidebar')}Full${ic('chevron-down')}</button><button class="ibtn" title="Help">${ic('help-circle')}</button>`;
    return `<header class="tb">
      <div class="logo">${LOGO}</div>
      <div class="ttl"><b>CapFrameX</b><span>${template.dataset.title}</span></div>
      ${compact ? '<span></span>' : `<div class="cmd">${ic('search')}<span>Search captures, games and actions</span><kbd>Ctrl K</kbd></div>`}
      <div class="tb-tools">${mode}</div>
      ${WINDOW_BUTTONS}
    </header>`;
  }

  /** GNOME: a header bar per pane instead of one title bar; the state pill stands in for the status bar. */
  function headerBar(template, compact, capturing) {
    const menu = `<button class="ibtn" title="Main menu: app mode, help, about">${ic('menu-2')}</button>`;
    if (compact) {
      return `<header class="hb"><div><button class="ibtn" title="Switch to the full application">${ic('layout-sidebar')}</button></div>
        <b class="hb-t">${template.dataset.title}</b><div class="hb-r">${menu}${WINDOW_BUTTONS}</div></header>`;
    }
    const pill = capturing
      ? '<span class="state"><i class="dot rec"></i>Recording · run 2 of 3</span>'
      : '<span class="state"><i class="dot"></i>Ready<kbd>F11</kbd></span>';
    return `<header class="hb"><div><button class="ibtn" title="Hide the sidebar">${ic('layout-sidebar')}</button></div>
      <div class="cmd">${ic('search')}<span>Search captures, games and actions</span><kbd>Ctrl K</kbd></div>
      <div class="hb-r">${pill}${menu}${WINDOW_BUTTONS}</div></header>`;
  }

  /** KDE Plasma: the title bar belongs to KWin and lies outside the application's own area. */
  function kwinTitleBar(template) {
    return `<header class="kwin"><span class="kw-i">${LOGO}</span><span class="kw-t">${template.dataset.title} — CapFrameX</span>${WINDOW_BUTTONS}</header>`;
  }

  /** KDE Plasma: what the title bar of the other platforms holds sits in a toolbar. */
  function toolBar(compact, capturing) {
    const capture = capturing
      ? `<button class="btn ghost">${ic('player-stop')}Stop capture<kbd>F11</kbd></button>`
      : `<button class="btn ghost">${ic('player-record')}Start capture<kbd>F11</kbd></button>`;
    const mode = `<button class="btn ghost" title="App mode: Full, Capture, Overlay">${ic('layout-sidebar')}Full mode${compact ? '' : ic('chevron-down')}</button>`;
    const search = `<div class="cmd">${ic('search')}<span>Search captures, games and actions</span><kbd>Ctrl K</kbd></div>`;
    return `<div class="ktb">${compact ? '' : capture}${mode}<span class="grow"></span>${compact ? '' : search}<button class="ibtn" title="Menu">${ic('menu-2')}</button></div>`;
  }

  function rail(active, withLogo = false) {
    const link = (item) => `<a class="${item.id === active ? 'on' : ''}" title="${item.label}" data-go="${item.id}">${ic(item.ic)}<span>${item.label}</span></a>`;
    return `<nav class="rail">${withLogo ? `<span class="rail-logo">${LOGO}</span>` : ''}${RAIL.map(link).join('')}<span class="sp"></span>${link({ id: 'settings', ic: 'settings', label: 'Settings' })}</nav>`;
  }

  function statusBar(compact, capturing) {
    const service = '<span><i class="dot"></i>Service connected</span>';
    if (compact) return `<footer class="sb">${service}<span class="sp"></span><span>2.0.0 preview</span></footer>`;
    const capture = capturing ? '<i class="dot rec"></i>Capture: <b>recording run 2 of 3</b>' : `${ic('camera')}Capture: <b>ready</b>`;
    return `<footer class="sb">${service}
      <span>${capture}<kbd>F11</kbd></span>
      <span>${ic('app-window')}Cyberpunk2077.exe</span>
      <span>${ic('eye')}Overlay: <b>on</b></span>
      <span>${ic('activity')}Sensors: <b>logging</b></span>
      <span class="sp"></span>
      <span data-only="windows">${ic('shield-check')}Service elevated</span>
      <span data-only="windows">ReBAR · HAGS · Game Mode</span>
      <span data-only="gnome">Wayland · Mesa</span>
      <span data-only="kde">Wayland · NVIDIA</span>
      <span data-only="linux">${ic('bolt')}GameMode active</span>
      <span>${ic('arrow-up-circle')}2.0.0 preview</span>
    </footer>`;
  }

  function mockBar() {
    const pick = (key, options) => `<div class="pick">${options.map(([id, label]) => `<button class="${state[key] === id ? 'on' : ''}" data-set="${key}:${id}">${label}</button>`).join('')}</div>`;
    $('#bar').innerHTML = `<strong>CapFrameX 2.0 · UI mockups</strong>
      <div class="grp">View ${pick('view', VIEWS)}</div>
      <div class="grp">Theme ${pick('theme', THEMES)}</div>
      <div class="grp">Platform ${pick('os', PLATFORMS)}</div>
      <div class="grp">Look ${pick('look', LOOKS)}</div>
      <div class="grp">Differences ${pick('diff', DIFFS)}</div>
      <div class="grp">Zoom ${pick('zoom', ZOOMS)}</div>`;
  }

  /** The desktop's own bar, outside the window: what the platform switch changes most visibly. */
  function desktop() {
    // The generator finds an icon by the literal call of ic() with its name, so each use spells it out.
    const app = (svg) => `<span class="dk-ic">${svg}</span>`;
    const running = `<span class="dk-ic on">${LOGO}</span>`;
    const bars = {
      windows: ['bottom', 'w11', `<span></span>
        <span class="dk-apps"><span class="dk-ic" style="color:#4cc2ff">${ic('brand-windows')}</span><span class="dk-search">${ic('search')}Search</span>${app(ic('folder'))}${app(ic('world'))}${app(ic('brand-steam'))}${running}</span>
        <span class="dk-tray">${ic('chevron-up')}${ic('wifi')}${ic('volume')}${ic('battery-3')}<span class="dk-clock">16:12<br>07/12/2026</span></span>`],
      gnome: ['top', 'gnome', `<span class="dk-ws"><i></i><i></i><i></i></span><span>7 Dec&nbsp;&nbsp;16:12</span>
        <span class="dk-tray">${ic('wifi')}${ic('volume')}${ic('power')}</span>`],
      kde: ['bottom', 'kde', `<span class="dk-apps"><span class="dk-ic" style="color:#3daee9">${ic('apps')}</span>${app(ic('folder'))}${app(ic('brand-firefox'))}${app(ic('brand-steam'))}${running}</span><span></span>
        <span class="dk-tray">${ic('clipboard')}${ic('bluetooth')}${ic('wifi')}${ic('volume')}${ic('battery-3')}<span class="dk-clock">16:12<br>2026-12-07</span></span>`],
    };
    // CachyOS' panel as its settings lay it out: launcher, pager, tasks (settings, files, browser), tray, clock, show desktop.
    bars.cachyos = ['bottom', 'kde', `<span class="dk-apps"><span class="dk-ic" style="color:#1dc7b5">${ic('apps')}</span><span class="dk-pager"><i class="on"></i><i></i></span>${app(ic('settings'))}${app(ic('folder'))}${app(ic('world'))}${running}</span><span></span>
        <span class="dk-tray">${ic('clipboard')}${ic('bell')}${ic('wifi')}${ic('volume')}${ic('battery-3')}<span class="dk-clock">16:12<br>2026-12-07</span>${ic('device-desktop')}</span>`];
    const [edge, cls, html] = bars[state.os] ?? bars.windows;
    for (const side of ['top', 'bottom']) {
      const bar = $('#desk-' + side);
      bar.className = 'desk' + (side === edge ? ' ' + cls : '');
      bar.innerHTML = side === edge ? html : '';
    }
  }

  /** The view's caption, and what the chosen platform changes in this view. */
  function note(template, win) {
    const label = PLATFORMS.find(([id]) => id === state.os)?.[1] ?? state.os;
    const specific = $$('[data-only]', win).filter((e) => e.offsetParent !== null).length;
    const texts = specific === 0 ? 'no platform-specific text in this view' : `${specific} platform-specific text${specific === 1 ? '' : 's'} in this view`;
    const adapted = {
      windows: 'the application\'s own title bar with the Windows caption buttons, Fluent shapes for controls and tabs, Segoe UI Variable',
      gnome: 'a header bar per pane instead of a title bar, a state pill instead of the status bar, Adwaita surfaces, radii and controls, GNOME\'s accent colour, Adwaita Sans (which is Inter)',
      kde: 'the title bar KWin draws with a toolbar below it, Breeze surfaces, frames and controls, the Plasma accent colour, Noto Sans',
    };
    const desk = DESKTOP_OF[state.os] ?? state.os;
    const distro = state.os === 'cachyos' ? ' CachyOS ships KDE Plasma with stock Breeze Dark, so this is the KDE Plasma look; its own are the panel layout and the wallpaper (the backdrop here is not its wallpaper).' : '';
    const tail = state.look === 'adapted'
      ? `adapted to the desktop: ${adapted[desk] ?? adapted.windows}.${distro} Layout, content and charts are the same on every platform; ${texts}.`
      : `uniform look: only the window buttons and corners follow the platform; ${texts}.`;
    $('#note').innerHTML = `${template.dataset.note ?? ''}<br><b>${label}</b> · ${tail}`;
  }

  let flashTimer;

  /** Outlines for a moment what a switch of the platform changed. */
  function flash() {
    const root = document.documentElement;
    root.classList.remove('osflash');
    void root.offsetWidth;
    root.classList.add('osflash');
    clearTimeout(flashTimer);
    flashTimer = setTimeout(() => root.classList.remove('osflash'), 3200);
  }

  function fit() {
    const win = $('#win'), wrap = $('#wrap');
    if (state.bare || state.zoom === '100') { win.style.transform = ''; win.style.marginBottom = ''; return; }
    const w = win.offsetWidth, h = win.offsetHeight, note = state.shot ? 18 : $('#note').offsetHeight + 14;
    const scale = Math.min(1, (wrap.clientWidth - 32) / w, (wrap.clientHeight - 30 - note) / h);
    win.style.transform = `scale(${scale})`;
    win.style.marginBottom = `${h * (scale - 1)}px`;
  }

  function render() {
    const template = document.getElementById('v-' + state.view) ?? document.getElementById('v-analysis');
    const root = document.documentElement;
    root.dataset.theme = state.theme;
    const desk = DESKTOP_OF[state.os] ?? state.os;
    root.dataset.os = desk;
    root.dataset.distro = desk === state.os ? '' : state.os;
    const skin = state.look === 'adapted' ? desk : 'cx';
    root.dataset.skin = skin;
    root.classList.toggle('bare', state.bare);
    root.classList.toggle('deco', state.bare && state.deco);
    root.classList.toggle('shot', state.shot && !state.bare);
    root.classList.toggle('nolabel', !state.label);
    root.classList.toggle('diff', state.diff === 'on');
    root.classList.toggle('z100', state.zoom === '100');

    const compact = template.dataset.layout === 'compact';
    const [w, h] = (template.dataset.size ?? '1280x800').split('x');
    const win = $('#win');
    win.className = 'win' + (compact ? ' compact' : '');
    win.style.setProperty('--w', w + 'px');
    const capturing = template.dataset.capturing === '1';
    // KWin's title bar is not part of the application's area: it adds to the window, not to the view.
    const decorated = skin === 'kde' && (!state.bare || state.deco);
    const decoration = decorated ? 30 : 0;
    win.style.setProperty('--h', Number(h) + decoration + 'px');

    const body = `<div class="body">${compact ? '' : rail(template.dataset.rail)}${template.innerHTML}</div>`;
    if (skin === 'gnome' && compact) {
      win.innerHTML = headerBar(template, true, capturing) + body;
    } else if (skin === 'gnome') {
      const parts = document.createElement('div');
      parts.innerHTML = template.innerHTML;
      win.innerHTML = `<div class="body">${rail(template.dataset.rail, true)}${parts.querySelector('.list').outerHTML}
        <div class="pane">${headerBar(template, false, capturing)}${parts.querySelector('.ws').outerHTML}</div></div>`;
    } else if (skin === 'kde') {
      win.innerHTML = (decorated ? kwinTitleBar(template) : '') + toolBar(compact, capturing) + body + statusBar(compact, capturing);
    } else {
      win.innerHTML = titleBar(template, compact) + body + statusBar(compact, capturing);
    }
    if (skin === 'cx') $$('[data-adapt]', win).forEach((e) => e.classList.remove('on'));

    $$('i[data-i]', win).forEach((e) => { e.outerHTML = ic(e.dataset.i, e.className); });
    mockBar();
    desktop();
    note(template, win);
    $$('[data-chart]', win).forEach(drawChart);
    $$('[data-spark]', win).forEach(drawSpark);
    $$('[data-ring]', win).forEach(drawRing);
    fit();
    writeHash();
  }

  document.addEventListener('click', (event) => {
    const set = event.target.closest('[data-set]');
    if (set) {
      const [key, value] = set.dataset.set.split(':');
      const platformChanged = key === 'os' && state.os !== value;
      state[key] = value;
      render();
      if (platformChanged) flash();
      return;
    }
    const go = event.target.closest('[data-go]');
    if (go && document.getElementById('v-' + go.dataset.go)) { state.view = go.dataset.go; render(); }
  });
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
    const index = VIEWS.findIndex(([id]) => id === state.view), step = event.key === 'ArrowRight' ? 1 : -1;
    state.view = VIEWS[(index + step + VIEWS.length) % VIEWS.length][0];
    render();
  });
  addEventListener('resize', fit);
  addEventListener('hashchange', () => { readHash(); render(); });

  readHash();
  (document.fonts?.ready ?? Promise.resolve()).then(render);
})();
