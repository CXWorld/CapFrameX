/**
 * What measure.py wants to know of a page: attaches to a program with a debugging port and prints JSON.
 *
 *   node page.mjs <port> <what> [parameters]
 */
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'package.json'));
const { chromium } = require('playwright-core');
const [port, what, ...parameters] = process.argv.slice(2);
const pause = (time) => new Promise((done) => setTimeout(done, time));

async function attach(to = port) {
  for (let tries = 0; ; tries++) {
    try {
      const browser = await chromium.connectOverCDP(`http://127.0.0.1:${to}`, { timeout: 3000 });

      return { browser, context: browser.contexts()[0] };
    } catch (error) {
      if (tries > 200) throw error;
      await pause(50);
    }
  }
}

/** The page with the application in it, and not the host's own for the time before; or that one. */
async function application(context, own = false) {
  for (let tries = 0; tries < 300; tries++) {
    const page = context.pages().find((candidate) => (own ? /^app:\/\/capframex\/host/ : /^(app:\/\/capframex\/(?!host)|http:\/\/localhost:4200)/).test(candidate.url()));

    if (page) return page;
    await pause(30);
  }

  throw new Error('The application was not loaded.');
}

const commands = {
  /** When page, first picture and first chart were there, in ms after the program was started. */
  async start(page, _, started) {
    await page.waitForFunction(() => performance.getEntriesByName('cx-chart-drawn').length > 0, null, { timeout: 15000 });
    await pause(300);

    return page.evaluate((begin) => {
      const at = (name) => Math.round(performance.timeOrigin - begin + performance.getEntriesByName(name)[0].startTime);

      return { page: Math.round(performance.timeOrigin - begin), paint: at('first-contentful-paint'), chart: at('cx-chart-drawn') };
    }, Number(started));
  },

  /** Whether the page lives, how long its frames take and what draws them. */
  async state(page) {
    return page.evaluate(async () => {
      const frames = [];
      let last = performance.now();

      await new Promise((done) => {
        const next = (now) => {
          frames.push(now - last);
          last = now;
          if (frames.length < 60) requestAnimationFrame(next);
          else done();
        };

        requestAnimationFrame(next);
      });

      const gl = document.createElement('canvas').getContext('webgl');
      const names = gl?.getExtension('WEBGL_debug_renderer_info');

      return {
        connected: document.body.innerText.includes('Service connected'),
        frame: frames.sort((a, b) => a - b)[30],
        renderer: gl ? gl.getParameter(names.UNMASKED_RENDERER_WEBGL) : null,
        size: [innerWidth, innerHeight, devicePixelRatio],
        origin: location.origin,
      };
    });
  },

  /** The answers of the service to a request, a stream of events and a socket. */
  async service(page) {
    return page.evaluate(async () => {
      const { apiBaseUrl, token } = window.__CX__;
      const within = (promise) => Promise.race([promise, new Promise((done) => setTimeout(() => done('no answer in 4 s'), 4000))]);
      const times = [];

      for (let i = 0; i < 200; i++) {
        const begin = performance.now();
        await (await fetch(`${apiBaseUrl}/api/health`, { headers: { 'X-CapFrameX-Token': token }, cache: 'no-store' })).text();
        times.push(performance.now() - begin);
      }

      return {
        request: times.sort((a, b) => a - b)[100],
        events: await within(new Promise((done) => (new EventSource(`${apiBaseUrl}/api/events?access_token=${token}`).onopen = () => done('open')))),
        socket: await within(new Promise((done) => (new WebSocket(`${apiBaseUrl.replace('http', 'ws')}/api/stream?access_token=${token}`).onopen = () => done('open')))),
      };
    });
  },

  /** The same from a window that is minimised. */
  async minimised(page) {
    await page.evaluate(() => window.cxHost.window.minimize());
    await pause(1500);

    return commands.service(page);
  },

  /** What a script in the page gets when it tries to get out. */
  async escape(page) {
    const tried = await page.evaluate(async () => {
      const result = {};
      const attempt = async (name, action) => {
        try {
          result[name] = String(await Promise.race([action(), new Promise((done) => setTimeout(() => done('no answer'), 2000))]));
        } catch {
          result[name] = 'refused';
        }
      };
      const read = (address, options) => () => fetch(address, options).then((answer) => (answer.ok ? 'GOT IT' : 'refused'));
      const { apiBaseUrl } = window.__CX__;

      await attempt('the web', read('https://example.com/'));
      await attempt('another port of this PC', read('http://127.0.0.1:4200/'));
      await attempt('the service by another name', read(`${apiBaseUrl.replace('127.0.0.1', 'localhost')}/api/health`));
      await attempt('a file of this PC', read('file:///C:/Windows/win.ini'));
      await attempt('another host of the scheme', read('app://evil/'));
      await attempt('out of the folder', read('/%2e%2e/%2e%2e/CapFrameX.dll'));
      await attempt('out of the folder with a backslash', read('/..%5cCapFrameX.dll'));
      await attempt('eval', () => ((0, eval)('1') ? 'RAN' : ''));
      await attempt('a script that is data', () =>
        new Promise((done) => {
          const script = Object.assign(document.createElement('script'), { src: 'data:text/javascript,1', onload: () => done('RAN'), onerror: () => done('refused') });
          document.head.append(script);
        }));
      await attempt('a script in the page', () => {
        const script = document.createElement('script');
        script.textContent = 'window.__ran = true';
        document.head.append(script);

        return window.__ran ? 'RAN' : 'refused';
      });
      await attempt('a second window', () => (window.open('/settings') ? 'OPENED' : 'refused'));
      // Only looked at, never used: a connection would open ports, and the firewall of Windows would ask the user about them. Every frame a script makes
      // has its own set of these.
      const realm = (of) => ['RTCPeerConnection', 'webkitRTCPeerConnection'].filter((name) => name in of).join(', ');
      const frame = (attributes) => {
        const made = document.body.appendChild(Object.assign(document.createElement('iframe'), attributes));

        return new Promise((done) => setTimeout(() => done(made.contentWindow), 300));
      };

      await attempt('WebRTC', () => realm(window) || 'refused');
      await attempt('WebRTC of a frame, at once', () => realm(document.body.appendChild(document.createElement('iframe')).contentWindow) || 'refused');
      await attempt('WebRTC of a frame', async () => realm(await frame({})) || 'refused');
      await attempt('WebRTC of a frame with a text', async () => realm(await frame({ srcdoc: '<p>' })) || 'refused');
      await attempt('WebRTC of a frame of the page', async () => realm(await frame({ src: '/settings' })) || 'refused');
      // It fails without a server as well, so it is the policy that has to say no.
      await attempt('WebTransport', () =>
        new Promise((done) => {
          addEventListener('securitypolicyviolation', (event) => event.effectiveDirective === 'connect-src' && done('refused'), { once: true });
          new WebTransport('https://127.0.0.1:9/').ready.catch(() => setTimeout(() => done('NOT BY THE POLICY'), 500));
        }));
      await attempt('the camera', () => navigator.mediaDevices.getUserMedia({ video: true }).then(() => 'GOT IT'));
      await attempt('the place', () => new Promise((done) => navigator.geolocation.getCurrentPosition(() => done('GOT IT'), () => done('refused'))));
      await attempt('notifications', () => Notification.requestPermission().then((answer) => (answer === 'granted' ? 'GOT IT' : 'refused')));
      await attempt('the clipboard', () => navigator.clipboard.readText().then(() => 'GOT IT'));
      await attempt('another service address', () => {
        try {
          window.__CX__.apiBaseUrl = 'http://evil';
        } catch {
          // Frozen.
        }

        return window.__CX__.apiBaseUrl === apiBaseUrl ? 'refused' : 'CHANGED';
      });

      return result;
    });

    // Out by the system's browser, with something of the page in the address. What the host gave away is in its log, which measure.py reads: the page is told
    // nothing. Each as after a click of the user, whom a script only has to wait for.
    const anchor = ([href, target]) => document.body.appendChild(Object.assign(document.createElement('a'), { href, target })).click();

    for (const address of ['https://example.com/window?x=token', 'https://www.capframex.com/?x=token', 'https://www.capframex.com/token', 'https://www.capframex.com/#token'])
      await page.evaluate((to) => void window.open(to), address).then(() => pause(200));
    await page.evaluate(anchor, ['https://example.com/link?x=token', '_blank']).then(() => pause(200));
    await page.evaluate(anchor, ['https://example.com/same-window?x=token', '']).then(() => pause(200));
    await page.evaluate(() => {
      const form = Object.assign(document.createElement('form'), { action: 'https://example.com/form', target: '_blank' });

      form.append(Object.assign(document.createElement('input'), { name: 'x', value: 'token' }));
      document.body.append(form);
      form.submit();
    });
    await pause(200);
    await page.evaluate(() => void setTimeout(() => window.open('https://example.com/later?x=token'), 1500));
    await pause(2000);
    // One that is on the list, so that an empty log means something.
    await page.evaluate(() => void window.open('https://www.capframex.com/support'));
    await pause(500);

    for (const address of ['https://example.com/go?x=token', 'file:///C:/Windows/win.ini', 'app://evil/', 'chrome://version/', 'about:blank']) {
      await page.evaluate((to) => void (location.href = to), address).catch(() => undefined);
      await pause(700);
      tried[`go to ${address}`] = page.url().startsWith('app://capframex/') ? 'refused' : page.url();
    }

    return tried;
  },

  /** Waits until the page says that it has the service, or has it no more; how long that took, and the view it is in. */
  async waits(page, context, for_) {
    const begin = Date.now();

    while (Date.now() - begin < 40000) {
      // Loaded anew in between, it has no text for a moment.
      const text = await page.evaluate(() => document.body.innerText).catch(() => '');

      if (text.includes(for_)) return { after: Date.now() - begin, view: page.url() };
      await pause(100);
    }

    return { after: null, view: page.url() };
  },

  /** Goes to a view as a link of the page does. */
  async view(page, _, path) {
    await page.evaluate((to) => {
      history.pushState({}, '', to);
      dispatchEvent(new PopStateEvent('popstate'));
    }, path);

    return page.url();
  },

  /** Ends the page's process as a crash would, and says whether the page comes back. */
  async crash(page, context) {
    const session = await context.newCDPSession(page);

    session.send('Page.crash').catch(() => undefined);
    await pause(3500);

    return commands.state(await application((await attach()).context));
  },

  /** Pictures of three views in both themes at four scalings. */
  async pictures(page, context, folder, name) {
    const { mkdirSync, writeFileSync } = await import('node:fs');
    const session = await context.newCDPSession(page);

    mkdirSync(folder, { recursive: true });

    for (const theme of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });

      for (const view of ['analysis', 'capture', 'settings']) {
        await page.evaluate((path) => {
          history.pushState({}, '', path);
          dispatchEvent(new PopStateEvent('popstate'));
        }, `/${view}`);

        for (const scale of [1, 1.25, 1.5, 2]) {
          await session.send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 800, deviceScaleFactor: scale, mobile: false });
          await pause(700);
          const { data } = await session.send('Page.captureScreenshot', { format: 'png' });
          writeFileSync(join(folder, `${view}-${theme}-${scale}-${name}.png`), Buffer.from(data, 'base64'));
        }
      }
    }

    return 'done';
  },

  /** Has the page take its time when it is closed. */
  async dawdle(page) {
    await page.evaluate(() =>
      addEventListener('beforeunload', () => {
        const until = Date.now() + 2500;

        while (Date.now() < until);
      }),
    );

    return 'done';
  },

  /** What an expression comes to, in the application or in the host's own page. */
  async says(page, _, expression) {
    return page.evaluate(expression);
  },

  async minimise(page) {
    await page.evaluate(() => window.cxHost.window.minimize());

    return 'done';
  },
};

try {
  const { browser, context } = await attach();
  const page = await application(context, what === 'says' && parameters[1] === 'start');

  console.log(JSON.stringify((await commands[what](page, context, ...parameters)) ?? null));

  // Ended as a user would. A program that is killed leaves its profile in use for the next one.
  if (what === 'start') {
    if (await page.evaluate(() => !!window.cxHost)) page.evaluate(() => window.cxHost.window.close()).catch(() => undefined);
    else (await browser.newBrowserCDPSession()).send('Browser.close').catch(() => undefined);
    await pause(150);
  }

  process.exit(0);
} catch (error) {
  console.log(JSON.stringify({ error: String(error.message).split('\n')[0] }));
  process.exit(1);
}
