"""Answers the questions of the UI plan, 6.2b, about the desktop host. For the prototype, and again for every new CEF.

    python measure.py service            builds the service the measurements use: the real one, without the need for administrator rights
    python measure.py hidden [Q2 Q7 ..]  what needs no window: runs on a desktop of Windows that is never shown
    python measure.py visible            what needs one, with somebody at the PC (about thirteen minutes; see README.md)

Needs a host built with -DCX_HOST_MEASURE=ON in ../build, the page's production build, Node, and Edge beside it. Edge would sign in with the Windows account of
whoever measures, in every new profile, as a guest too, and begin to synchronise: msImplicitSignin is what keeps it from that, and it is counted. Nothing is installed or registered, and what is started here ends here.
"""
import collections
import concurrent.futures
import ctypes
import json
import os
import random
import re
import shutil
import statistics
import subprocess
import sys
import tempfile
import time
import urllib.request
import uuid
from pathlib import Path

import windows
from windows import Program

HERE = Path(__file__).resolve().parent
UI = HERE.parent.parent
REPOSITORY = UI.parent
BUILD = HERE.parent / 'build'
HOST = BUILD / 'stage' / 'Release' / 'CapFrameX.exe'
WORK = BUILD / 'measure'
SERVICE = WORK / 'service'
EDGE = Path(os.environ.get('ProgramFiles(x86)', r'C:\Program Files (x86)')) / 'Microsoft/Edge/Application/msedge.exe'

# A port of its own: the service of an installed CapFrameX is left alone.
SERVICE_PORT = 17431
# The page in Edge comes from tools/dev-host.mjs, on the one port the service takes a page from beside the host's.
PAGE_PORT = 4200

# Windows that lie on top of each other, as on the desktop that is never shown: a covered one gives back memory and processor time. With it all count as seen.
AS_SEEN = '--disable-backgrounding-occluded-windows'

_next_port = 20000 + int(time.time() * 10) % 20000


def say(text=''):
    print(text, flush=True)


def debugging_port():
    """Another one for every start: that of a program that has just ended may still be taken."""
    global _next_port
    _next_port += 1
    return _next_port


def ask_service(path, method='GET'):
    token = (SERVICE / 'run' / 'service.token').read_text().strip()
    request = urllib.request.Request(f'http://127.0.0.1:{SERVICE_PORT}/api/{path}', method=method, headers={'X-CapFrameX-Token': token})
    with urllib.request.urlopen(request, timeout=20) as answer:
        text = answer.read()
    return json.loads(text) if text else None


def ask_page(port, what, *parameters, seconds=60, environment=None):
    done = subprocess.run(['node', str(HERE / 'page.mjs'), str(port), what, *map(str, parameters)], capture_output=True, text=True, timeout=seconds, env=environment)
    lines = done.stdout.strip().splitlines()
    return json.loads(lines[-1]) if lines else {'error': done.stderr[-300:]}


def folder(name):
    path = WORK / 'runs' / name
    path.mkdir(parents=True, exist_ok=True)
    return path


def host(name, *more, port=None, hidden=True):
    """Every start that follows another one needs a name of its own: the browser's files belong to the first until that is gone, and it takes its time."""
    debugging = [f'--remote-debugging-port={port}'] if port else []
    return Program([str(HOST), f'--cx-service={SERVICE}', f'--cx-own={folder("host-" + name)}', *debugging, *more], hidden=hidden)


def edge(name, query='', *more, port=None, size=(1280, 800), hidden=True):
    debugging = [f'--remote-debugging-port={port}'] if port else []
    return Program([str(EDGE), f'--app=http://localhost:{PAGE_PORT}/{query}', '--guest', '--disable-sync', '--disable-features=msImplicitSignin', '--no-first-run', '--edge-skip-compat-layer-relaunch', '--no-default-browser-check',
                    f'--user-data-dir={folder("edge-" + name)}', f'--window-size={size[0]},{size[1]}', *debugging, *more], hidden=hidden)


def accounts(folder):
    """How many accounts the profiles of an Edge know. Only the number."""
    count = 0
    for path in folder.glob('*/Preferences'):
        try:
            count += len(json.loads(path.read_text(encoding='utf-8')).get('account_info', []))
        except (OSError, ValueError):
            pass
    return count


def middle(values):
    values = sorted(values)
    return f'median {statistics.median(values):.0f}, best {values[0]:.0f}, worst {values[-1]:.0f} ({len(values)} times)'


class Surroundings:
    """The service and, for Edge, the server of the page: there as long as it is measured."""

    def __enter__(self):
        for needed, how in ((HOST, 'cmake -S CapFrameX.UI/host -B CapFrameX.UI/host/build -DCX_HOST_MEASURE=ON, and build Release'),
                            (SERVICE / 'CapFrameX.Service.Start.exe', 'python measure.py service')):
            if not needed.exists():
                raise SystemExit(f'There is no {needed}. Make it with: {how}')
        self.local = WORK / 'local'
        self.environment = dict(os.environ, LOCALAPPDATA=str(self.local))
        self.start_service()
        self.page = Program(['node', str(UI / 'tools' / 'dev-host.mjs')], self.environment)
        time.sleep(1)
        return self

    def start_service(self):
        self.service = Program([str(SERVICE / 'CapFrameX.Service.Start.exe')], dict(os.environ, CAPFRAMEX_SERVICE_PORT=str(SERVICE_PORT)))
        for _ in range(300):
            try:
                if ask_service('records?take=1')['total'] >= len(CAPTURES):
                    break
            except (OSError, ValueError):
                pass
            time.sleep(0.2)
        # What dev-host.mjs and the browser tests read, without the files of an installed CapFrameX.
        run = self.local / 'CapFrameX' / 'run'
        run.mkdir(parents=True, exist_ok=True)
        for file in ('service.port', 'service.token'):
            shutil.copy(SERVICE / 'run' / file, run / file)

    def kill_service(self):
        """As an error would: nobody has ended it, so the window stays."""
        self.service.end()

    def end_service(self):
        try:
            ask_service('app/shutdown', 'POST')
        except OSError:
            pass
        self.service.ended_within(5)
        self.service.end()

    def __exit__(self, *_):
        self.page.end()
        self.end_service()
        # Nothing of Edge's is kept, and nobody should have been signed in.
        folders = list((WORK / 'runs').glob('edge-*'))
        signed_in = sum(accounts(path) for path in folders)
        if signed_in:
            say(f'  EDGE SIGNED IN {signed_in} times: what keeps it from that has changed. Its folders are deleted; look into this before the next run.')
        for path in folders:
            shutil.rmtree(path, ignore_errors=True)


# ----------------------------------------------------------------------------------------------------------------------------------------
# The service: the real one, from the sources as they are committed, with three places changed.

CAPTURES = [('Alpha', 6000, 8.3), ('Bravo', 4000, 11), ('Charlie', 12000, 5), ('Delta', 3000, 16.6), ('Echo', 9000, 6.9), ('Foxtrot', 120000, 4.2), ('Golf', 7000, 9.5), ('Hotel', 5000, 14)]


def make_captures(into):
    """Made up, one of them as large as the largest real ones."""
    dice = random.Random(1)
    into.mkdir()
    for index, (game, count, average) in enumerate(CAPTURES):
        at, starts, frames = 0.0, [], []
        for _ in range(count):
            frame = max(1.0, dice.gauss(average, average * 0.08)) * (3 if dice.random() < 0.003 else 1)
            starts.append(round(at, 6))
            frames.append(round(frame, 4))
            at += frame / 1000
        most = [round(frame * 0.97, 4) for frame in frames]
        data = {'TimeInSeconds': starts, 'MsBetweenPresents': frames, 'MsInPresentAPI': [0.1] * count, 'MsBetweenDisplayChange': frames, 'MsUntilRenderComplete': most, 'MsUntilDisplayed': frames,
                'QPCTime': starts, 'PresentMode': [1] * count, 'AllowsTearing': [0] * count, 'SyncInterval': [0] * count, 'Dropped': [False] * count, 'GpuActive': most, 'CpuActive': most}
        info = {'AppVersion': '2.0.0', 'Id': str(uuid.UUID(int=dice.getrandbits(128))), 'Processor': 'Processor', 'GameName': game, 'ProcessName': f'{game}.exe', 'GPU': 'Graphics card',
                'CreationDate': f'2026-12-{10 + index}T12:00:00Z', 'Motherboard': 'Board', 'OS': 'Windows', 'SystemRam': '32 GB', 'Comment': '', 'ApiInfo': 'Made up'}
        record = {'Hash': f'{dice.getrandbits(128):032x}', 'Info': info, 'Runs': [{'Hash': f'{dice.getrandbits(128):032x}', 'PresentMonRuntime': 'DXGI', 'CaptureData': data, 'SampleTime': 0}]}
        (into / f'CapFrameX-{game}.exe-2026-12-{10 + index}T120000.json').write_text(json.dumps(record))


def build_service():
    source = Path(tempfile.mkdtemp(prefix='cx-measure-'))
    try:
        say('Taking the committed sources ...')
        archive = source / 'source.tar'
        subprocess.run(['git', 'archive', '-o', str(archive), 'HEAD', 'CapFrameX.Service.Windows', 'CapFrameX.Service.Shared', 'external', 'overlay-templates', 'version', 'source'], cwd=REPOSITORY, check=True)
        subprocess.run([Path(os.environ['SystemRoot']) / 'System32' / 'tar.exe', '-xf', str(archive), '-C', str(source)], check=True)

        project = source / 'CapFrameX.Service.Windows/src/CapFrameX.Service.Windows'
        for file, old, new in (
                ('app.manifest', 'level="requireAdministrator"', 'level="asInvoker"'),
                ('Program.cs', 'if (!privileges.IsElevated)', 'if (Environment.ProcessId == 0)'),
                ('Program.cs', 'AddCapFrameXLifecycle(switches.TrayIcon)', 'AddCapFrameXLifecycle(false)'),
                # A portable copy answers the pages of its own window alone; Edge has the page from PAGE_PORT.
                ('Program.cs', 'CapFrameXApiOptions.DevPortOf(installation)', 'CapFrameXApiOptions.DefaultFrontendDevPort'),
                # It holds the folders of the hook's copies beside itself, too.
                ('../CapFrameX.Service.Windows.Platform/Files/OverlayFolders.cs', 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)', 'Path.Combine(paths.DataDirectory, "Local")')):
            text = (project / file).read_text(encoding='utf-8')
            if text.count(old) != 1:
                raise SystemExit(f'{file} of the service has changed: "{old}" is there {text.count(old)} times.')
            (project / file).write_text(text.replace(old, new), encoding='utf-8')

        starter = 'CapFrameX.Service.Windows/native/CapFrameX.Service.Start/x64/Release/CapFrameX.Service.Start.exe'
        if not (REPOSITORY / starter).exists():
            raise SystemExit('Build CapFrameX.Service.Windows/native/CapFrameX.Service.Start with msbuild first.')
        (source / starter).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy(REPOSITORY / starter, source / starter)

        say('Building the service ...')
        subprocess.run(['dotnet', 'build', str(project), '-c', 'Release', '-v', 'q', '-nologo', '-clp:ErrorsOnly'], check=True)
        if SERVICE.exists():
            shutil.rmtree(SERVICE)
        shutil.copytree(project / 'bin/Release/net11.0-windows', SERVICE)
    finally:
        shutil.rmtree(source, ignore_errors=True)

    # Beside its program and not in the user's folders; without hotkeys and sounds.
    (SERVICE / 'portable.json').write_text('{}')
    (SERVICE / 'Configuration').mkdir()
    (SERVICE / 'Configuration' / 'ServiceSettings.json').write_text('{ "capture": { "hotkey": "", "resetHistoryHotkey": "", "hotkeySound": "none" } }')
    make_captures(SERVICE / 'Captures')
    say(f'It is in {SERVICE}')


# ----------------------------------------------------------------------------------------------------------------------------------------
# The questions.

def starts(times, hidden):
    """From the start of the process to the page, its first picture and its first chart; host and Edge in turn."""
    results = {'host': [], 'edge': []}
    lost = collections.Counter()
    for turn in range(times):
        for who in ('host', 'edge') if turn % 2 else ('edge', 'host'):
            port = debugging_port()
            with (host if who == 'host' else edge)('start', port=port, hidden=hidden) as program:
                answer = ask_page(port, 'start', windows.times(program.pid)[0] * 1000)
                program.ended_within(6)
            if 'chart' in answer:
                results[who].append(answer)
            else:
                lost[who] += 1
            time.sleep(0.5)
    for who, answers in results.items():
        for what in ('page', 'paint', 'chart'):
            say(f'  {who:5}{what:6} ms after the start: {middle([answer[what] for answer in answers])}')
        if lost[who]:
            say(f'  {who:5}{lost[who]} starts without an answer')


def q1(_):
    say('Q1  From the start to the first view, by the page\'s own clock')
    starts(14, hidden=True)


def q2(_, rounds=4):
    say(f'Q2  Memory a minute after the start, MB: median (least to most) of {2 * rounds} starts. Host and Edge in all three modes at the same time, two of each')
    taken = collections.defaultdict(list)
    for turn in range(rounds):
        running = []
        try:
            for copy in (0, 1):
                for mode, size in (('full', (1280, 800)), ('capture', (420, 640)), ('overlay', (480, 640))):
                    for who in ('host', 'edge') if (turn + copy) % 2 else ('edge', 'host'):
                        name = f'memory-{mode}-{copy}'
                        program = host(name, f'--mode={mode}', AS_SEEN) if who == 'host' else edge(name, f'?cx-mode={mode}', AS_SEEN, size=size)
                        running.append((mode, who, program, time.time()))
            for mode, who, program, begin in running:
                time.sleep(max(0, begin + 60 - time.time()))
                taken[mode, who].append(program.memory())
            ours = [(mode, program) for mode, who, program, _ in running if who == 'host']
            for _, program in ours:
                program.minimise()
            time.sleep(15)
            for mode, program in ours:
                taken[mode, 'host, minimised'].append(program.memory())
        finally:
            for _, _, program, _ in running:
                program.close()
            until = time.time() + 20
            for _, _, program, _ in running:
                program.ended_within(max(0, until - time.time()))
                program.end()

    def spread(values):
        return f'{statistics.median(values):4.0f} ({min(values)} to {max(values)})'

    for (mode, who), values in sorted(taken.items()):
        own, private = zip(*values)
        say(f'  {mode:8}{who:16} private working set {spread(own):18} private bytes {spread(private):18} each {list(own)}')


def q4(_):
    files = [path for path in HOST.parent.rglob('*') if path.is_file()]
    say(f'Q4  On disk: {sum(path.stat().st_size for path in files) / 1e6:.0f} MB in {len(files)} files, {(HOST.parent / "libcef.dll").stat().st_size / 1e6:.0f} of it libcef.dll')


def q5(_):
    say('Q5  Pictures of three views, two themes and four scalings: how many pixels differ from Edge\'s (needs Pillow and numpy)')
    import numpy
    from PIL import Image
    pictures = folder('pictures')
    ports = debugging_port(), debugging_port()
    with host('pictures', port=ports[0]), edge('pictures', '?cx-desktop=windows&cx-titlebar=custom', port=ports[1]):
        time.sleep(3)
        for port, name in zip(ports, ('host', 'edge')):
            ask_page(port, 'pictures', pictures, name, seconds=120)
    for path in sorted(pictures.glob('*-host.png')):
        ours, other = (numpy.asarray(Image.open(file).convert('RGB')).astype(int) for file in (path, path.with_name(path.name.replace('-host', '-edge'))))
        differ = numpy.abs(ours - other).max(axis=2) > 2
        say(f'  {path.stem[:-5]:20} {100 * differ.mean():7.4f} %')
    say('  Settings stand still and have to be equal; the other two live.')


def q7(_):
    say('Q7  Every way it ends: how long that takes, the exit code, and which processes are left two seconds later and half a minute later')

    def ending(action, before=1.0, name='end'):
        with host(name) as program:
            for _ in range(200):
                if program.windows() and len(program.tree()) >= 6:
                    break
                time.sleep(0.05)
            time.sleep(before)
            family = program.tree()
            action(program)
            begin = time.perf_counter()
            ended = program.ended_within(15)
            took = time.perf_counter() - begin
            time.sleep(2)
            left = [pid for pid in family if pid in windows.processes()]
            until = time.time() + 28
            while time.time() < until and any(pid in windows.processes() for pid in left):
                time.sleep(0.5)
            return took if ended else 15.0, program.exit_code(), len(left), sum(pid in windows.processes() for pid in left)

    def after_a_crash(program):
        memory = {pid: windows.times(pid)[1] for pid, kind in program.kinds().items() if kind == 'renderer'}
        windows.kill(max(memory, key=memory.get))
        time.sleep(2)
        program.close()

    # Five at a time, each ten times with the same folder.
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        closed = [one for ten in pool.map(lambda number: [ending(Program.close, name=f'end-{number}') for _ in range(10)], range(5)) for one in ten]
    took, codes, soon, late = zip(*closed)
    say(f'  closed by its window: {middle([1000 * seconds for seconds in took])} ms, exit codes {sorted(set(codes))}, left {sum(soon)}, {sum(late)}')
    # With a new folder for the browser, as after an installation, and before the page is there. And started again while it still ends.
    def first_start(number, again):
        name = f'first-{number}'
        shutil.rmtree(folder(f'host-{name}'), ignore_errors=True)
        with host(name) as program:
            while not program.windows():
                time.sleep(0.02)
            program.close()
            begin = time.perf_counter()
            if not again:
                program.ended_within(40)
                return time.perf_counter() - begin
            time.sleep(0.3)
            # In the job of the first: the window may belong to that one, started anew, or to the second.
            with host(name) as second:
                while time.perf_counter() - begin < 40 and not (program.windows() or second.windows()):
                    time.sleep(0.05)
                return time.perf_counter() - begin

    for what, again in (('closed at its first start as soon as it was there', False), ('and started again 0.3 s later, until there is a window', True)):
        with concurrent.futures.ThreadPoolExecutor(4) as pool:
            took = list(pool.map(lambda number: first_start(number, again), range(12)))
        say(f'  {what}: {middle([1000 * seconds for seconds in took])} ms')
    # Started again in the moment between the click on "close" and the end, which is some 70 ms and here two seconds.
    port = debugging_port()
    with host('again', port=port) as program:
        ask_page(port, 'state')
        ask_page(port, 'dawdle')
        old = program.windows()
        program.close()
        time.sleep(0.5)
        begin = time.perf_counter()
        with host('again') as second:
            ended = second.ended_within(15) and second.exit_code() == 24
            while time.perf_counter() - begin < 40 and not (program.windows() and program.windows() != old):
                time.sleep(0.05)
            took = 1000 * (time.perf_counter() - begin)
            say(f'  started again while the window still closes: the second start ends: {ended}; a new window after {took:.0f} ms, with the page: {ask_page(port, "state").get("connected")}')
    # In some moments of its end the first one takes the call of the second and forgets it (code 24), in others it takes none and still has the browser's files (21).
    # Neither is left to luck: a first one that never answers, and the browser's lock held by this script.
    def in_the_way(name, seconds, deaf):
        shutil.rmtree(folder(f'host-{name}'), ignore_errors=True)
        lock = None if deaf else windows.Held(folder(f'host-{name}') / 'Browser' / 'lockfile')
        first = host(name, '--cx-deaf') if deaf else None
        try:
            while first and not first.windows():
                time.sleep(0.02)
            time.sleep(1)
            with host(name) as second:
                begin = time.perf_counter()
                freed = None
                while time.perf_counter() - begin < 110 and not second.windows() and not second.message():
                    if freed is None and time.perf_counter() - begin > seconds:
                        first.close() if first else lock.let_go()
                        freed = time.perf_counter()
                    time.sleep(0.05)
                took = time.perf_counter() - (freed or begin)
                text = (folder(f'host-{name}') / 'Logs' / 'CapFrameX.Desktop.log').read_text(encoding='utf-8')
                tries = {code: text.count(f'still ending (code {code})') for code in (21, 24)}
                found = 'a window' if second.windows() else f'the message "{second.message()}"' if second.message() else 'NEITHER A WINDOW NOR A MESSAGE'
                return f'{found} after {took:.0f} s, tries by code {tries}'
        finally:
            if first:
                first.close()
                first.ended_within(20)
                first.end()
            if lock:
                lock.let_go()

    ways = (('the files held for 20 s, from then on', 'held', 20, False), ('the files held for good', 'held-on', 1000, False),
            ('a first one that does not hear, from its closing after 8 s', 'deaf', 8, True), ('a first one that never hears', 'deaf-on', 1000, True))
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for (what, *_), answer in zip(ways, pool.map(lambda way: in_the_way(*way[1:]), ways)):
            say(f'  {what}: {answer}')
    for name, action, before in (('closed at once', Program.close, 0), ('end of the session', Program.end_of_session, 1), ('main process killed', lambda program: windows.kill(program.pid), 1),
                                 ('closed after its page\'s process was killed', after_a_crash, 1)):
        took, code, soon, late = ending(action, before, 'end-' + name.replace("'", ''))
        say(f'  {name}: {1000 * took:.0f} ms, exit code {code}, left {soon}, {late}')


def q8(_):
    say('Q8  Without a GPU process')
    port = debugging_port()
    with host('gpu', port=port) as program:
        say(f'  as it is: {ask_page(port, "state")}')
        for times in range(1, 9):
            for pid, kind in program.kinds().items():
                if kind == 'gpu-process':
                    windows.kill(pid)
            if program.ended_within(2):
                say(f'  killed {times} times: the program ends, exit code {program.exit_code():#x}')
                break
            state = ask_page(port, 'state')
            say(f'  killed {times} times: the page is there: {state.get("connected")}, a frame takes {state.get("frame", 0):.1f} ms')
    port = debugging_port()
    with host('gpu-none', '--disable-gpu', port=port):
        say(f'  without one from the start: {ask_page(port, "state")}')


def q9(_):
    say('Q9  What the sandbox leaves each process')
    with host('sandbox') as program:
        time.sleep(4)
        for pid, kind in program.kinds().items():
            say(f'  {kind:16} {windows.rights(pid)}')


def q10(_):
    say('Q10 Another program\'s files beside the bootstrap (that a foreign DLL is refused by its signature needs signed files)')
    for name, arguments in (('--module with a path', ['--module=' + os.path.join(os.environ['SystemRoot'], 'System32', 'version')]), ('--module with a name', ['--module=libcef'])):
        with host('bootstrap', *arguments) as program:
            time.sleep(3)
            say(f'  {name}: our own host runs: {bool(program.windows())}')
    configuration = HOST.parent / 'installer.json'
    configuration.write_text('{"enable_explicit_modes": true, "cdn_urls": ["http://127.0.0.1:9/"]}')
    try:
        with host('bootstrap') as program:
            time.sleep(3)
            say(f'  a configuration for CEF\'s installer beside it: our own host runs: {bool(program.windows())}')
    finally:
        configuration.unlink()


def q11(surroundings):
    say('Q11 The page and the service: a request (median of 200, ms), events and a socket; then from a minimised window')
    port = debugging_port()
    with host('service', port=port):
        say(f'  origin {ask_page(port, "state").get("origin")}: {ask_page(port, "service")}')
    # Minimised it gets the lowest priority of Windows from Chromium, and nothing at all where other programs want every core: that is another question.
    port = debugging_port()
    with host('service-minimised', '--disable-renderer-backgrounding', port=port):
        say(f'  minimised: {ask_page(port, "minimised")}')
        say('    and what a script in the page gets when it tries to get out:')
    port = debugging_port()
    shutil.rmtree(folder('host-service-escape'), ignore_errors=True)
    with host('service-escape', port=port):
        for what, result in ask_page(port, 'escape', seconds=90).items():
            say(f'    {what:38} {result}')
        # This build writes down what it would open.
        given = re.findall(r"to the system's browser: (.*)", (folder('host-service-escape') / 'Logs' / 'CapFrameX.Desktop.log').read_text(encoding='utf-8'))
        welcome = 'https://www.capframex.com/support'
        say(f'    {"by the system\'s browser":38} {[f"OUT: {address}" for address in given if address != welcome] or "refused"}; a link of the list is opened: {welcome in given}')
    port = debugging_port()
    with host('service-again', port=port):
        ask_page(port, 'waits', 'Service connected')
        ask_page(port, 'view', '/settings')
        surroundings.kill_service()
        lost = ask_page(port, 'waits', 'Service offline')
        with concurrent.futures.ThreadPoolExecutor(1) as pool:
            found = pool.submit(ask_page, port, 'waits', 'Service connected')
            begin = time.time()
            surroundings.start_service()
            answers = time.time() - begin
        found = found.result()
        say(f'  the service ended, and the page said so after {lost["after"]} ms; started again it answered after {1000 * answers:.0f} ms, and the page had it after {found["after"]} ms, in the view {found["view"]}')


def q12(_, seconds=600):
    say(f'Q12 Whom it talks to in {seconds / 60:.0f} minutes at rest, by Chromium\'s own record')
    record = folder('network') / 'host.json'
    others = set()
    with host('network', f'--log-net-log={record}') as program:
        until = time.time() + seconds
        while time.time() < until:
            family = set(program.tree())
            for line in subprocess.run(['netstat', '-ano'], capture_output=True, text=True).stdout.splitlines():
                parts = line.split()
                if len(parts) >= 4 and parts[0] == 'TCP' and parts[-1].isdigit() and int(parts[-1]) in family and not parts[2].startswith(('127.', '0.0.0.0', '[::]', '[::1]')):
                    others.add(parts[2])
            time.sleep(2)
        program.close()
        program.ended_within(8)
    text = record.read_text(encoding='utf-8', errors='replace')
    asked = collections.Counter(re.sub(r'^(\w+://[^/"]+).*', r'\1', address) for address in re.findall(r'"url":"([^"]+)"', text))
    say(f'  connections to elsewhere: {sorted(others) or "none"}')
    say(f'  tried and refused before anything left the PC: { {address: count for address, count in asked.items() if "127.0.0.1" not in address} or "nothing"}')


def q13(_):
    say('Q13 The menu of the window, by Alt + Space; the rest of it is to be looked at')

    def opened(program):
        time.sleep(4)
        program.alt_space()
        return soon(program.menus)

    with host('menu') as program:
        for name, letter, there in (('Maximise', 'x', program.is_maximised), ('Restore', 'r', lambda: not program.is_maximised()), ('Minimise', 'n', program.is_minimised)):
            opens = bool(opened(program))
            beside = opens and program.is_beside(program.menus()[0])
            if opens:
                program.type_into_menu(letter)
            say(f'  it opens: {opens}, beside the window: {beside}; {name} from it: {bool(opens and soon(there))}')
        program.restore()
        program.right_click_on_title(released_at=300)
        say(f'  pressed on the title bar and released in the page: it opens: {bool(soon(program.menus))}')
        for name, ask in (('a right click on the title bar', program.right_click_on_title), ('the taskbar', program.menu_from_taskbar)):
            program.restore()
            how = ask()
            opens = bool(soon(program.menus))
            if opens:
                program.type_into_menu('x' if name.startswith('a') else 'r')
            say(f'  by {name}{f" ({how})" if how else ""}: it opens: {opens}; {"Maximise" if name.startswith("a") else "Restore"} from it: {bool(opens and soon(lambda: program.is_maximised() == name.startswith("a")))}')
        program.restore()
        for letter, name in (('m', 'Move'), ('s', 'Size')):
            before = program.place()
            opened(program)
            program.type_into_menu(letter)
            begins = bool(soon(lambda: program.state().flags & 2))
            program.arrows_and_enter()
            after = program.place()
            say(f'  {name} from it: begins: {begins}, changed: {"the place" if after[:2] != before[:2] else "the size" if after[2:] != before[2:] else "nothing"}, over: {not program.state().flags & 2}')
    # Its loop is not CEF's, and a window that goes meanwhile must not leave the program in it.
    for name, close in (('Close from it', lambda program: program.type_into_menu('c')), ('closed from outside', Program.close), ('the end of the session', Program.end_of_session)):
        with host('menu-' + name.replace(' ', '-')) as program:
            opens = bool(opened(program))
            if opens:
                close(program)
            begin = time.time()
            ended = opens and program.ended_within(20)
            say(f'  it opens: {opens}; {name}: the program ends: {ended}{f", after {time.time() - begin:.1f} s" if ended else ""}')
    # CEF goes on behind it, so the page can close the window as well.
    for name, ask in (('Alt + Space', Program.alt_space), ('a right click', Program.right_click_on_title)):
        with host('menu-page', AS_SEEN, port=(port := debugging_port())) as program:
            soon(program.windows, 40)
            time.sleep(4)
            says(port, '(setTimeout(() => cxHost.window.close(), 3000), 1)', 'start' if says_start(port) else '')
            ask(program)
            opens = bool(soon(program.menus))
            begin = time.time()
            say(f'  by {name}: it opens: {opens}; the page closes the window: the program ends: {program.ended_within(20)}, after {time.time() - begin:.1f} s')


def soon(what, seconds=8):
    until = time.time() + seconds
    while not (found := what()) and time.time() < until:
        time.sleep(0.05)
    return found


def says_start(port):
    """Whether it is the host's own page that is there: without a service nothing else comes."""
    return urllib.request.urlopen(f'http://127.0.0.1:{port}/json/list', timeout=10).read().find(b'app://capframex/host') >= 0


def handed_over(name):
    return re.findall(r'^\S+ \S+ (to .*?)\r?$', (folder(name) / 'Logs' / 'CapFrameX.Desktop.log').read_text(encoding='utf-8'), re.M)


def says(port, expression, of=''):
    return ask_page(port, 'says', expression, of)


def ready(program, port):
    soon(program.windows, 40)
    ask_page(port, 'waits', 'Service connected')
    time.sleep(0.5)


def places():
    def layout(port, mode, more=''):
        size = {'full': (1280, 800), 'capture': (420, 640)}[mode]
        says(port, f"cxHost.window.setLayout({{ mode: '{mode}', layout: 'x', width: {size[0]}, height: {size[1]}{more} }})")
        time.sleep(0.8)

    shutil.rmtree(folder('host-places'), ignore_errors=True)
    first, second = (100, 60, 1200, 700), (300, 80, 500, 720)
    with host('places', port=(port := debugging_port())) as program:
        ready(program, port)
        begin = program.place()
        program.place(first)
        layout(port, 'capture')
        small = program.place()
        program.place(second)
        layout(port, 'full')
        back = program.place()
        layout(port, 'capture')
        say(f'  a mode comes back where it was left: {back == first and program.place() == second}; for the first time: {begin}, then {small}')
        layout(port, 'full')
        says(port, 'cxHost.window.toggleMaximize()')
        soon(program.is_maximised)
    with host('places', port=(port := debugging_port())) as program:
        ready(program, port)
        large = program.is_maximised()
        says(port, 'cxHost.window.toggleMaximize()')
        soon(lambda: not program.is_maximised())
        time.sleep(0.5)
        say(f'  after a new start: maximised as it was {large}, and under that {program.place() == first}')
        layout(port, 'capture', ', remember: false')
        say(f'  not where it was once the user wants that no more: {program.place() != second}')
    with host('places', port=(port := debugging_port())) as program:
        ready(program, port)
        say(f'  nor after a new start: {program.place()}')

    # What may be in the file, whatever put it there: a display that is gone, one far outside, a tiny window, half a file, and one that was being written.
    name = 'places-odd'
    shutil.rmtree(folder(f'host-{name}'), ignore_errors=True)
    file = folder(f'host-{name}') / 'CapFrameX.Window.txt'
    with host(name, port=(port := debugging_port())) as program:
        ready(program, port)
        usual = program.place()
    display = re.search(r'place full (-?\d+)', file.read_text()).group(1)
    first_line = 'capframex-window 1\nmode full\nremember 1\n'
    for what, text in (('a display that is gone', f'{first_line}place full 12345 -3000 40 1100 700 1\n'), ('a place outside', f'{first_line}place full {display} 9000 9000 1100 700 0\n'),
                       ('a tiny window', f'{first_line}place full {display} 100 100 10 10 0\n'), ('half a file', f'{first_line}place full {display} 10'), ('no file of ours', '\x00' * 3000)):
        file.write_text(text, newline='\n')
        file.with_name(file.name + '.new').write_text('capframex-window 1\nplace full', newline='\n')
        with host(name, port=(port := debugging_port())) as program:
            ready(program, port)
            place = program.place()
            say(f'  {what}: {"as for the first time" if place == usual and not program.is_maximised() else place}')
    file.write_text(f'{first_line}place full {display} 100 60 1200 700 0\n', newline='\n')
    with host(name, port=(port := debugging_port())) as one, host(name) as other:
        soon(lambda: one.windows() or other.windows(), 40)
        time.sleep(4)
        left = [program.place() for program in (one, other) if program.windows()]
        say(f'  two starts at once: {len(left)} window, at {left}')
        left_one = one if one.windows() else other
        left_one.maximise()
        soon(left_one.is_maximised)
        left_one.end_of_session()
        left_one.ended_within(20)
    say(f'  the session ended with it maximised: {[line for line in file.read_text().splitlines() if line.startswith("place")]}')


def files():
    shutil.rmtree(folder('host-files'), ignore_errors=True)
    record = ask_service('records?take=1')['records'][0]['id']
    with host('files', port=(port := debugging_port())) as program:
        ready(program, port)
        for what in ("openFolder('captures')", "openFolder('logs')", f"revealRecord('{record}')", "revealRecord('0f8fad5b-d9cb-469f-a165-70867728950e')", "revealRecord('../app/paths')", "openFolder('C:\\\\Windows')"):
            time.sleep(1.1)
            say(f'  {what}: {says(port, "cxHost.files." + what)}')
        say(f'  twice at once: {says(port, "Promise.all([cxHost.files.openFolder(`data`), cxHost.files.openFolder(`data`)])")}')
        say(f'  given to the file manager: {handed_over("host-files")}')
        for purpose, button in (('captures', 2), ('captures', 1), ('import', 2)):
            with concurrent.futures.ThreadPoolExecutor(1) as pool:
                answer = pool.submit(says, port, f"cxHost.files.chooseFolder('{purpose}')")
                title = soon(program.dialog)
                time.sleep(1.5)
                second = says(port, "cxHost.files.chooseFolder('import')")
                program.dialog(button)
                say(f'  a dialog, "{title}", a second one meanwhile: {second}; {"cancelled" if button == 2 else "agreed to"}: {answer.result()}')
                soon(lambda: not program.dialog())
        # Nobody is left to answer it.

def saving():
    # A file the page made, as its own way to save does it: into a folder of ours, by its full name in the dialog.
    def save(port, name, text='new'):
        script = f"window.said = 'nothing yet'; void cxHost.files.saved('{name}').then((one) => {{ window.said = one; }}); void Object.assign(document.createElement('a'), {{ href: URL.createObjectURL(new Blob(['{text}'])), download: '{name}' }}).click()"
        subprocess.run(['node', str(HERE / 'bare.mjs'), str(port), script], capture_output=True, timeout=30, check=True)

    def said(port):
        """What the page hears of it. Not by Playwright, which would take the next one over."""
        def ask():
            answer = json.loads(subprocess.run(['node', str(HERE / 'bare.mjs'), str(port), 'window.said'], capture_output=True, text=True, timeout=30).stdout or 'null')
            return None if answer == 'nothing yet' else answer
        return soon(ask, 10)

    def answer_with(program, file):
        soon(program.dialog)
        time.sleep(1.5)
        program.type_into_dialog(str(file))
        program.dialog(1)

    shutil.rmtree(folder('saved'), ignore_errors=True)
    file = folder('saved') / 'capture one.csv'
    with host('save', AS_SEEN, port=(port := debugging_port())) as program:
        ready(program, port)
        save(port, 'capture.csv')
        title = soon(program.dialog)
        time.sleep(1.5)
        open_ = json.loads(subprocess.run(['node', str(HERE / 'bare.mjs'), str(port), 'window.said'], capture_output=True, text=True, timeout=30).stdout)
        program.dialog(2)
        say(f'  the dialog "{title}" for a file: as long as it is open the page hears {open_!r}, cancelled {said(port)!r}, and there is {[one.name for one in folder("saved").iterdir()]}')
        soon(lambda: not program.dialog())
        save(port, 'capture.csv')
        answer_with(program, file.with_suffix(''))
        say(f'  saved under another name: {said(port)!r}, with {file.read_text() if file.exists() else None!r}')
        soon(lambda: not program.dialog())
        # Somebody else has the file open: it cannot be replaced, and that is only seen when it is written.
        held = windows.Held(file)
        save(port, 'capture.csv')
        answer_with(program, file)
        soon(lambda: len(program.dialogs()) > 1)
        time.sleep(1)
        program.answer(6)
        say(f'  one that another program holds: {said(port)!r}')
        held.let_go()
        soon(lambda: not program.dialog())
        for name in ('tool.exe', 'page.html', 'link.csv.lnk'):
            save(port, name)
            say(f'  a file {name}: {said(port)!r}, a dialog comes: {bool(program.dialog())}')

    # Each dialog has a loop of its own, as the menu had, and nobody is left to answer it. The question whether to replace a file knows no "Cancel".
    file.write_text('old')
    ways = (('a folder', lambda program, port: says(port, "void cxHost.files.chooseFolder('import')"), 1), ('a file to save', lambda program, port: save(port, 'capture.csv'), 1),
            ('replacing a file', lambda program, port: (save(port, 'capture.csv'), answer_with(program, file)), 2))
    for name, ask, dialogs in ways:
        for how, end in (('closed', Program.close), ('the session ends', Program.end_of_session)):
            with host(f'dialog-{how[:3]}-{name[:3]}{dialogs}{len(name)}', AS_SEEN, port=(port := debugging_port())) as program:
                ready(program, port)
                ask(program, port)
                soon(lambda: len(program.dialogs()) >= dialogs)
                time.sleep(1.5)
                titles = program.dialogs()
                begin = time.time()
                end(program)
                say(f'  {how} at {name}, open {titles}: the program ends: {program.ended_within(30)}, after {time.time() - begin:.1f} s')
    say(f'  the file that was not replaced: {file.read_text()!r}')
    # And one nobody thought of: this host ends no dialog.
    with host('dialog-stubborn', AS_SEEN, '--cx-stubborn', port=(port := debugging_port())) as program:
        ready(program, port)
        save(port, 'capture.csv')
        soon(program.dialog)
        time.sleep(1)
        begin = time.time()
        program.close()
        say(f'  a question that will not go: the program ends: {program.ended_within(30)}, after {time.time() - begin:.1f} s, exit code {program.exit_code()}')


def repairs():
    # A page for every failure, and nothing on it that does nothing.
    empty = folder('no-service')
    (empty / 'portable.json').write_text('{}')
    shutil.rmtree(folder('host-pages'), ignore_errors=True)
    port = debugging_port()
    with Program([str(HOST), f'--cx-service={empty}', f'--cx-own={folder("host-pages")}', f'--remote-debugging-port={port}']) as program:
        soon(program.windows, 40)
        soon(lambda: says(port, 'code.textContent', 'start'), 20)
        repair = {'registerTask': 'taskMissing taskOfAnother taskDisabled taskRefused notElevated', 'repairInstallation': 'starterNotRun serviceMissing serviceNotStartable', 'chooseAnotherPort': 'portTaken',
                  'showLog': 'crashed noAnswer', 'retry': 'schedulerUnavailable endedAtOnce'}
        for way, names in repair.items():
            for name in names.split():
                shown = says(port, f"cxStart('failed', '{name}', '{way}', 3, ''), [title.textContent, text.textContent, [...actions.children].filter((one) => !one.hidden).map((one) => one.textContent)]", 'start')
                say(f'  {name}: {shown}')
        attack = '<img src=x onerror=window.bad=1>\\n");window.bad=1;//'
        says(port, f"cxLog({json.dumps(attack)})", 'start')
        say(f'  a log with a script in it: run {says(port, "window.bad ?? null", "start")}, shown as it is {says(port, "log.textContent", "start") == json.loads(json.dumps(attack))}')

    # A service that ends with an error: one of Windows' own programs does so where it is started without a word.
    crashed = folder('crashed-service')
    shutil.copy(Path(os.environ['SystemRoot']) / 'System32' / 'timeout.exe', crashed / 'CapFrameX.Service.Start.exe')
    (crashed / 'portable.json').write_text('{}')
    (crashed / 'Logs').mkdir(exist_ok=True)
    for text, what in (('one\n<b>two</b>\n', 'with a log'), (None, 'without one')):
        log = crashed / 'Logs' / 'CapFrameX.Service.log'
        log.unlink(missing_ok=True)
        if text:
            log.write_text(text)
        shutil.rmtree(folder('host-crashed'), ignore_errors=True)
        port = debugging_port()
        with Program([str(HOST), f'--cx-service={crashed}', f'--cx-own={folder("host-crashed")}', f'--remote-debugging-port={port}', '--cx-direct']) as program:
            soon(program.windows, 40)
            soon(lambda: says(port, 'code.textContent', 'start'), 20)
            what_failed = says(port, 'code.textContent', 'start')
            seen = "[log.hidden ? null : log.textContent, note.textContent, repair.textContent]"
            says(port, 'repair.click()', 'start')
            time.sleep(1)
            first = says(port, seen, 'start')
            says(port, 'repair.click()', 'start')
            time.sleep(1.5)
            say(f'  {what} ({what_failed}): {first}; clicked again: {handed_over("host-crashed")}')

    # No task on this PC, or one of another installation: both have the same repair. What it would do, this build only writes down.
    empty = folder('no-service')
    (empty / 'portable.json').write_text('{}')
    for outcome in ('done', 'cancelled', 'refused'):
        name = f'host-repair-{outcome}'
        shutil.rmtree(folder(name), ignore_errors=True)
        port = debugging_port()
        with Program([str(HOST), f'--cx-service={empty}', f'--cx-own={folder(name)}', f'--remote-debugging-port={port}', f'--cx-repair={outcome}']) as program:
            soon(program.windows, 40)
            seen = "[title, text, note, code].map((one) => one.textContent).concat(actions.hidden ? [] : [...actions.children].filter((one) => !one.hidden).map((one) => `[${one.textContent}]`))"
            soon(lambda: says(port, 'title.textContent', 'start') not in ('', 'Starting CapFrameX'), 20)
            before = says(port, seen, 'start')
            says(port, 'repair.click()', 'start')
            time.sleep(2)
            say(f'  without a service: {before}' if outcome == 'done' else f'  {outcome}: {says(port, "note.textContent", "start")!r}')
            say(f'    asked for: {handed_over(name)}')


def misuse():
    """What a script gets that has taken over the page: the bridge is all it has of the PC beside the service."""
    shutil.rmtree(folder('host-misuse'), ignore_errors=True)
    with host('misuse', AS_SEEN, port=(port := debugging_port())) as program:
        ready(program, port)
        before = program.place()
        tried = {
            'a folder a hundred times': "(async () => { const got = {}; for (let i = 0; i < 100; i++) { const one = await cxHost.files.openFolder('logs'); got[one] = (got[one] ?? 0) + 1; } return got; })()",
            'all of them at once': "Promise.all(Array.from({ length: 200 }, () => cxHost.files.openFolder('data'))).then((all) => all.filter((one) => one === 'shown').length)",
            'names that are none': "Promise.all(['..', 'C:\\\\', '\\\\\\\\server\\\\share', 'shell:startup', 'logs\\u0000', 'constructor', ''].map((one) => cxHost.files.openFolder(one)))",
            'ids that are none': "Promise.all(['', '*', '..', '%2e%2e', '0f8fad5b-d9cb-469f-a165-70867728950e/../../app/paths', 'x'.repeat(1e6)].map((one) => cxHost.files.revealRecord(one)))",
            'no text at all': "[() => cxHost.files.openFolder(), () => cxHost.files.openFolder({}), () => cxHost.files.revealRecord(1), () => cxHost.files.chooseFolder(null)].map((one) => { try { one(); return 'TAKEN'; } catch { return 'refused'; } })",
            'a dialog for nothing': "Promise.all(['', 'x', 'C:\\\\'].map((one) => cxHost.files.chooseFolder(one)))",
            'a repair where nothing failed': "(cxHost.service.repair(), cxHost.service.repair({}), 'asked')",
            'windows of any size': "[NaN, Infinity, -1e308, 1e308, 2 ** 31, '5', null].map((one) => void cxHost.window.setLayout({ mode: 'full', layout: 'x', width: one, height: one })) && ['kiosk', '', null, 1].map((one) => void cxHost.window.setLayout({ mode: one, width: 500, height: 500 })) && 'asked'",
            'the bridge of a frame': "(() => { const made = document.body.appendChild(document.createElement('iframe')); return String(made.contentWindow.cxHost); })()",
            'another bridge in its place': "(() => { try { window.cxHost = 1; cxHost.files.openFolder = 1; delete window.cxHost; } catch {} return typeof cxHost.files.openFolder; })()",
        }
        for what, expression in tried.items():
            say(f'  {what}: {says(port, expression)}')
        says(port, "(cxHost.window.setLayout({ mode: 'capture', layout: 'x', width: 99999, height: 99999 }), 1)")
        time.sleep(1)
        large = program.place()
        says(port, "(cxHost.window.setLayout({ mode: 'full', layout: 'x', width: 1, height: 1 }), 1)")
        time.sleep(1)
        say(f'  the window: {before}, as large as it gets {large}, as small {program.place()}; a dialog came: {bool(program.dialog())}')
        given = handed_over('host-misuse')
        say(f'  given to the file manager {len([one for one in given if "file manager" in one])} times, to Windows {len([one for one in given if "to Windows" in one])} times; the page is there: {ask_page(port, "state").get("connected")}')


def comes_back(surroundings):
    with host('comes-back', port=(port := debugging_port())) as program:
        ready(program, port)
        ask_page(port, 'view', '/settings/about')
        surroundings.kill_service()
        ask_page(port, 'waits', 'Service offline')
        # What "Start" beside it does.
        says(port, 'cxHost.service.retry()')
        failed = soon(lambda: says(port, 'code.textContent', 'start'), 20)
        surroundings.start_service()
        found = ask_page(port, 'waits', 'Service connected')
        say(f'  the service is gone and started from the page: {failed!r}; it comes back by itself: in the view {found["view"]}')


def exits(surroundings):
    # By the user, wherever the window is: it goes too. And each time after that a service is there again for the next.
    def page(port, expression):
        says(port, expression)

    for what, before in (('as it is', None), ('minimised', lambda program, port: (program.minimise(), soon(program.is_minimised))), ('with its menu open', lambda program, port: (program.alt_space(), soon(program.menus))),
                         ('with a dialog open', lambda program, port: (page(port, "void cxHost.files.chooseFolder('import')"), soon(program.dialog), time.sleep(1)))):
        with host('exits', AS_SEEN, port=(port := debugging_port())) as program:
            ready(program, port)
            if before:
                before(program, port)
            begin = time.time()
            surroundings.end_service()
            say(f'  "Exit", the window {what}: the program ends: {program.ended_within(20)}, {time.time() - begin:.1f} s after it')
        surroundings.start_service()
    # The word of the service before, which the next one cannot remove since somebody else reads the file.
    surroundings.end_service()
    held = windows.Held(SERVICE / 'run' / 'service.exit')
    surroundings.start_service()
    held.let_go()
    with host('exits-old', AS_SEEN, port=(port := debugging_port())) as program:
        ready(program, port)
        time.sleep(4)
        say(f'  an old "Exit" that is still there ({(SERVICE / "run" / "service.exit").exists()}): the window stays: {bool(program.windows())}')
        begin = time.time()
        surroundings.end_service()
        say(f'  and a new one ends it: {program.ended_within(20)}, {time.time() - begin:.1f} s after it')
    surroundings.start_service()
    with host('exits-not', AS_SEEN, port=(port := debugging_port())) as program:
        ready(program, port)
        surroundings.kill_service()
        ask_page(port, 'waits', 'Service offline')
        time.sleep(3)
        say(f'  a service that is killed: the window stays: {bool(program.windows())}')
        surroundings.start_service()
        ask_page(port, 'waits', 'Service connected')
        time.sleep(3)
        say(f'  and with the next one: {bool(program.windows())}')


def q15(surroundings):
    say('Q15 Started again, as by the icon of the service: the first one hears it in every state, and its window lies over another one that covered it. Who has the keyboard then only a desktop with a user can show: icon.py')
    shutil.rmtree(folder('host-again'), ignore_errors=True)
    with host('cover', AS_SEEN) as cover, host('again', AS_SEEN, port=(port := debugging_port())) as program:
        soon(cover.windows, 40)
        ready(program, port)
        # A new window lies on top of this desktop by itself, so where it lies says nothing before this. What it did itself its log says.
        cover.cover()
        time.sleep(1)
        heard = folder('host-again') / 'Logs' / 'CapFrameX.Desktop.log'
        said = heard.read_text()
        say(f'  its first start, where Windows keeps the keyboard elsewhere: left it so {"window: not in front" in said}, laid itself over the others {"window: over the others" in said}; covered after that: over it {program.lies_over(cover)}, stays on top {program.stays_on_top()}')

        def again(what):
            cover.cover()
            time.sleep(0.3)
            covered = cover.lies_over(program)
            before, laid = (heard.read_text().count(text) for text in ('started a second time', 'window: over the others'))
            begin = time.time()
            with host('again', AS_SEEN) as second:
                ended = second.ended_within(20)
                took = time.time() - begin
                code = second.exit_code()
            time.sleep(0.5)
            say(f'  {what}: the second start ends {ended} with {code} after {took:.1f} s, heard {heard.read_text().count("started a second time") - before} time(s); covered before {covered}, laid itself over the others {heard.read_text().count("window: over the others") - laid} time(s), over it now {program.lies_over(cover)}, stays on top {program.stays_on_top()}; minimised {program.is_minimised()}, maximised {program.is_maximised()}, {program.place()[2:]}; takes the keys: {program.active()}')

        again('as it is')
        program.minimise()
        soon(program.is_minimised)
        again('minimised')
        program.maximise()
        soon(program.is_maximised)
        again('maximised')
        program.minimise()
        soon(program.is_minimised)
        again('minimised after that')
        says(port, "(cxHost.window.setLayout({ mode: 'capture', layout: 'x', width: 420, height: 640 }), 1)")
        time.sleep(1)
        again('in the mode for captures')
        program.alt_space()
        soon(program.menus)
        again(f'with its menu open ({bool(program.menus())})')
        if program.menus():
            say('    the menu is still open, and the page stands still behind it')
            program.escape()
            soon(lambda: not program.menus())
            time.sleep(2)
        says(port, "void cxHost.files.chooseFolder('import')")
        soon(program.dialog)
        time.sleep(1)
        again('with a dialog open')
        program.dialog(2)
        soon(lambda: not program.dialog())
        many = [host('again', AS_SEEN) for _ in range(8)]
        ended = [one.ended_within(30) for one in many]
        codes = [one.exit_code() for one in many]
        for one in many:
            one.end()
        say(f'  eight at once: all end {all(ended)} with {codes}; windows of it: {len(program.windows())}')
    exits(surroundings)


def q17(surroundings):
    say('Q17 What the page may ask of the window: its place, the folders, a repair of the service')
    places()
    files()
    saving()
    repairs()
    misuse()
    comes_back(surroundings)


def q18(surroundings):
    say('Q18 A file with captures, opened by a double click: at the start, while the window is open, and what is none')
    shutil.rmtree(folder('host-opened'), ignore_errors=True)
    token = (SERVICE / 'run' / 'service.token').read_text().strip()
    records = [record['id'] for record in ask_service('records?take=3')['records']]

    def shared(title, *ids):
        request = urllib.request.Request(f'http://127.0.0.1:{SERVICE_PORT}/api/share', method='POST', data=json.dumps({'ids': ids, 'title': title}).encode(),
                                         headers={'X-CapFrameX-Token': token, 'Content-Type': 'application/json'})
        file = folder('opened') / f'{title}.capframex'
        with urllib.request.urlopen(request, timeout=60) as answer:
            file.write_bytes(answer.read())
        return file

    def heading(port):
        return says(port, "document.querySelector('cx-shared-file-dialog h2')?.textContent ?? null")

    first, second = shared('F\u00fcr dich \u6e2c', *records), shared('second', records[0])
    log = folder('host-opened') / 'Logs' / 'CapFrameX.Desktop.log'
    with host('opened', AS_SEEN, str(first), port=(port := debugging_port())) as program:
        ready(program, port)
        say(f'  the window was started with it: the dialog says {soon(lambda: heading(port))!r}, with {says(port, "document.querySelectorAll(`cx-shared-file-dialog .captures li`).length")} captures')
        for what, file in (('another one while the dialog is open', second), ('a program', folder('opened') / 'x.exe'), ('one that is not there', folder('opened') / 'gone.capframex')):
            before = log.read_text().count('started a second time')
            with host('opened', AS_SEEN, str(file)) as again:
                ended = again.ended_within(20)
            time.sleep(1.5)
            said = log.read_text().splitlines()
            waits = heading(port)
            says(port, "void [...document.querySelectorAll('cx-shared-file-dialog button')].find((one) => /Cancel|Close/.test(one.textContent))?.click()")
            time.sleep(1.5)
            say(f'  {what}: the second start ends {ended}, heard {log.read_text().count("started a second time") - before} time(s), {[line[24:] for line in said if "started a second" in line][-1]!r}; the dialog says {waits!r}, and once that is closed {heading(port)!r}')
        say(f'  what the user hears of the last one: {says(port, "document.querySelector(`cx-status-bar`).textContent.replace(/\\s+/g, ` `).trim()")!r}')
        say(f'  where the file is, the page never hears: {says(port, "cxHost.files.opened(``)")!r}; a file nobody opened: {says(port, "fetch(`/host/opened`).then((one) => one.status)")}')


def q14(_):
    say('Q14 The token, looked for where it must not be')
    token = (SERVICE / 'run' / 'service.token').read_text().strip()
    port = debugging_port()
    shutil.rmtree(folder('host-trace'), ignore_errors=True)
    with host('trace', port=port) as program:
        time.sleep(3)
        say(f'  in a command line: {any(token in windows.command_line(pid) for pid in program.tree())}')
        say(f'  after its page\'s process crashed, the page is back: {ask_page(port, "crash").get("connected")}')
        program.close()
        program.ended_within(8)
    files = [path for path in folder('host-trace').rglob('*') if path.is_file()]
    found = [path.name for path in files if any(text in path.read_bytes() for text in (token.encode(), token.encode('utf-16-le')))]
    say(f'  in {len(files)} files of the browser and the logs: {found or "none"}; crash dumps: {[path.name for path in files if path.suffix == ".dmp"] or "none"}')


# ----------------------------------------------------------------------------------------------------------------------------------------
# With somebody at the PC.

def gates(surroundings, name, program, port, base=None):
    environment = dict(surroundings.environment, CX_E2E_CDP=str(port), CX_E2E_KIT='0', **({'CX_E2E_CDP_BASE': base} if base else {}))
    environment.pop('CX_E2E_PORT', None)
    ask_page(port, 'state')
    # The tests have limits of their own, five minutes together.
    done = subprocess.run(['node', str(UI / 'node_modules/@playwright/test/cli.js'), 'test', 'chart-gate', 'comparison-gate', '--project=chromium'], cwd=UI, env=environment,
                          capture_output=True, text=True, encoding='utf-8', timeout=400)
    for line in done.stdout.splitlines():
        if re.match(r'^(first paint|drag:|zoom:|pan:)', line.strip()):
            say(f'  {name}: {line.strip()}')
    passed = re.search(r'(\d+) passed', done.stdout)
    say(f'  {name}: {passed.group(1) if passed else 0} of 2 gates passed')
    if not passed or passed.group(1) != '2':
        (WORK / f'gates-{name}.txt').write_text(done.stdout + done.stderr, encoding='utf-8')
        say(f'    what the tests said is in {WORK / f"gates-{name}.txt"}')


def question(text):
    while True:
        answer = input(f'  {text}  [y = yes, n = no, - = cannot be tried] ').strip().lower()
        if answer[:1] in ('y', 'n', '-', 'j'):
            return {'y': 'yes', 'j': 'yes', 'n': 'NO', '-': 'not tried'}[answer[:1]]


LOOKS = [
    'Dragging the title bar moves the window',
    'A double click on the title bar maximises it, and another one brings it back',
    'Maximised, the taskbar stays free and nothing of the page is cut off at the edges',
    'It can be made larger and smaller at all four edges and at the corners, and not smaller than about 1024 x 640',
    'The mouse on its maximise button shows the snap layouts of Windows 11',
    'Win + left, right, up and down put it where other windows go',
    'Alt + Space opens the window\'s menu',
    'It has a shadow and round corners as other windows do',
    'Text and lines are sharp',
    'Pulled to a second display with another scaling, it is as large as before and sharp there too',
    'The icon in the taskbar is that of CapFrameX, and minimising and bringing back works from there',
]


def visible(surroundings):
    say('\nWindows open and close by themselves now, for about nine minutes. Please leave mouse and keyboard alone until it says so.\n')
    time.sleep(3)

    say('Q1  From the start to the first view, with the window on the screen')
    starts(10, hidden=False)

    say('Q6  The chart gates of the browser tests, in the window on the screen')
    for name, start, base in (('host', host, 'app://capframex/'), ('edge', edge, None)):
        port = debugging_port()
        with start('gates', port=port, hidden=False) as program:
            gates(surroundings, name, program, port, base)

    say('Q8  The same without a GPU')
    port = debugging_port()
    with host('gates', '--disable-gpu', port=port, hidden=False) as program:
        gates(surroundings, 'without a GPU', program, port, 'app://capframex/')

    say('Q3  Processor time at rest, in per cent of one core')
    port = debugging_port()

    def at_rest(program):
        program.on_top()
        # Chromium goes on working for more than half a minute after its window is there.
        time.sleep(60)
        before = program.processor_time()
        time.sleep(60)
        return (program.processor_time() - before) / 0.6

    # One after the other: the second one would lie on the first.
    with edge('rest', hidden=False) as other:
        say(f'  visible: edge {at_rest(other):.2f}')
    with host('rest', port=port, hidden=False) as ours:
        say(f'  visible: host {at_rest(ours):.2f}')
        ask_page(port, 'minimise')
        time.sleep(5)
        before = ours.processor_time()
        time.sleep(30)
        say(f'  minimised: host {(ours.processor_time() - before) / 0.3:.2f}')

        say('Q15 Started a second time')
        with host('rest', hidden=False) as second:
            ended = second.ended_within(10)
            time.sleep(1)
            say(f'  the second one ends: {ended}, exit code {second.exit_code()}; the first one is in front: {windows.in_front() == ours.pid}')

    say('\nNow you. The window that opens is the host; try each of these in it and answer here.\n')
    answers = {}
    with host('looks', hidden=False):
        time.sleep(2)
        for look in LOOKS:
            answers[look] = question(look + '?')
    say('Q13 The window')
    for look, answer in answers.items():
        say(f'  {answer:10} {look}')

    say(f'\nLast: the program started as administrator. Windows asks once; please agree. Expected is a message that it needs no such rights, and nothing else.')
    input('  Enter to start it ... ')
    ctypes.windll.shell32.ShellExecuteW(None, 'runas', str(HOST), f'"--cx-service={SERVICE}" "--cx-own={folder("host-admin")}"', None, 1)
    say(f'Q16 Started as administrator it says so and ends: {question("Did only that message come?")}')


HIDDEN = {'Q1': q1, 'Q2': q2, 'Q4': q4, 'Q5': q5, 'Q7': q7, 'Q8': q8, 'Q9': q9, 'Q10': q10, 'Q11': q11, 'Q12': q12, 'Q13': q13, 'Q14': q14, 'Q15': q15, 'Q17': q17, 'Q18': q18}


class Copy:
    """Everything that is said goes into a file as well."""

    def __init__(self, path):
        self.screen, self.file = sys.stdout, open(path, 'w', encoding='utf-8')

    def write(self, text):
        self.screen.write(text)
        self.file.write(text)

    def flush(self):
        self.screen.flush()
        self.file.flush()


def main():
    what, *wanted = sys.argv[1:] or ['']
    if what == 'service':
        return build_service()
    if what not in ('hidden', 'visible') or any(name not in HIDDEN for name in wanted):
        raise SystemExit(__doc__)
    WORK.mkdir(parents=True, exist_ok=True)
    result = WORK / time.strftime(f'{what}-%Y-%m-%d-%H%M%S.txt')
    sys.stdout = Copy(result)
    begin = time.time()
    busy = windows.load(3)
    say(f'The PC is busy to {busy:.0f} % with other things.')
    if what == 'visible' and busy > 15:
        say('Times and frame rates say little then. Better end what keeps it busy first.')
        if question('Go on all the same?') != 'yes':
            return
    with Surroundings() as surroundings:
        if what == 'visible':
            visible(surroundings)
        else:
            for name in wanted or HIDDEN:
                HIDDEN[name](surroundings)
    say(f'\n{(time.time() - begin) / 60:.1f} minutes. All of it is in {result}')


if __name__ == '__main__':
    main()
