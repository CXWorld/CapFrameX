"""The window by the icon of the service, on a real desktop (UI plan 6.2b, Q15; Windows service plan 2.3).

    python icon.py            with somebody at the PC: one prompt of Windows and seven things to click, about three minutes
    python icon.py end        only the first and the last two of them
    python icon.py front      only whether the window comes to the front, five things to click, and who is there instead

What no test can do: the service with administrator rights, its icon beside the clock, and a window that really comes to the front. The person only clicks; what comes
of it this looks at by itself, and it goes on with the next step then. The program with the window is the build for users (build/user, -DCX_HOST_MEASURE=OFF, target
stage), the service that of CapFrameX.Service.Windows (Release). Both are put into a folder of their own, portable: no setting, no capture and no log of an installed
CapFrameX is touched, no task and no variable is registered, and no hotkey is taken. All of it ends with the last step, or by Ctrl+C.
"""
import ctypes
import json
import shutil
import sys
import threading
import time
import urllib.request
from ctypes import wintypes
from pathlib import Path

import windows
from measure import BUILD, REPOSITORY, WORK, Copy, make_captures, say
from windows import kernel32, shell32, user32

SERVICE = REPOSITORY / 'CapFrameX.Service.Windows/src/CapFrameX.Service.Windows/bin/Release/net11.0-windows'
STAGE = BUILD / 'user' / 'stage' / 'Release'
# As somebody might call it.
PLACE = WORK / 'Icon & Söhne (Test)'
PORT = 17337
PATIENCE = 180


class Running(windows.Program):
    """A program that somebody else has started."""

    def __init__(self, pid):
        self.pid, self.hidden, self.job = pid, False, None
        self.handle = kernel32.OpenProcess(0x101000, False, pid)

    def tree(self):
        every, family = windows.processes(), [self.pid]
        for pid in family:
            family += [child for child, (parent, _) in every.items() if parent == pid and child not in family]
        return family


def name_of(pid, every=None):
    name = (every or windows.processes()).get(pid, (0, ''))[1]
    return name.decode(errors='replace') if isinstance(name, bytes) else name


def path_of(pid):
    with windows._Process(pid) as process:
        buffer, size = ctypes.create_unicode_buffer(1000), wintypes.DWORD(1000)
        return buffer.value if process and kernel32.QueryFullProcessImageNameW(process, 0, buffer, ctypes.byref(size)) else ''


def hosts():
    """The programs with the window, without what they start. By one list of all programs: with a new one for each it took 6 s, and the person was elsewhere by then."""
    ours, every = str(PLACE / 'CapFrameX.exe').lower(), windows.processes()
    return [pid for pid in every if name_of(pid, every) == 'CapFrameX.exe' and path_of(pid).lower() == ours and '--type=' not in windows.command_line(pid)]


def until(what, seconds=PATIENCE):
    end = time.time() + seconds
    while time.time() < end:
        if found := what():
            return found
        time.sleep(0.03)
    return None


def comes_to_the_front(program, seconds=5):
    """How long that takes, or nothing where it only blinks in the taskbar."""
    begin = time.time()
    return f'{time.time() - begin:.1f} s after it was seen' if until(lambda: windows.in_front() == program.pid, seconds) else 'NO'


class Front:
    """Writes down which program is in front, by its name only, for as long as this runs."""

    def __init__(self):
        self.seen, self.other = [], None
        threading.Thread(target=self.look, daemon=True).start()

    def look(self):
        last = None
        while True:
            window = user32.GetForegroundWindow()
            if window != last:
                last, pid, kind = window, windows.in_front(), ctypes.create_unicode_buffer(100)
                user32.GetClassNameW(window, kind, 100)
                name = name_of(pid) or 'nothing'
                self.seen.append((time.time(), name, kind.value))
                if name not in ('nothing', 'explorer.exe', 'CapFrameX.exe', 'CapFrameX.Service.Windows.exe'):
                    self.other = window
            time.sleep(0.01)

    def since(self, begin):
        return ', '.join(f'{when - begin:+.2f} s {name} ({kind})' for when, name, kind in self.seen if when > begin - 0.5) or 'no change'


def lies_over(window, other):
    """Whether one window lies over another one, whoever has the keyboard. Nothing where there is no other."""
    order = []

    def look(one, _):
        order.append(one)
        return True

    user32.EnumWindows(windows.EnumWindowsCallback(look), 0)
    return order.index(window) < order.index(other) if window in order and other in order else None


def clicks():
    """How often the service was asked for the window, by its own log."""
    return sum('Tray: open.' in line for line in log())


def answers():
    try:
        return urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{PORT}/api/health', headers={'X-CapFrameX-Token': (PLACE / 'service/run/service.token').read_text().strip()}), timeout=2).status == 200
    except OSError:
        return False


def end_service():
    try:
        token = (PLACE / 'service/run/service.token').read_text().strip()
        urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{PORT}/api/app/shutdown', method='POST', headers={'X-CapFrameX-Token': token}), timeout=3)
    except OSError:
        pass


def log():
    file = PLACE / 'service/Logs/CapFrameX.Service.log'
    lines = file.read_text(encoding='utf-8', errors='replace').splitlines() if file.exists() else []
    return [line for line in lines if 'Tray' in line or 'Explorer' in line]


def step(number, text):
    say(f'\n{number}. {text}')


def prepare():
    for needed, how in ((STAGE / 'CapFrameX.exe', 'cmake -S CapFrameX.UI/host -B CapFrameX.UI/host/build/user -DCX_HOST_MEASURE=OFF, and build Release'), (SERVICE / 'CapFrameX.Service.Windows.exe', 'dotnet build CapFrameX.Service.Windows.sln -c Release')):
        if not needed.exists():
            raise SystemExit(f'There is no {needed}. Make it with: {how}')
    if hosts():
        raise SystemExit('The window of an earlier run is still open. Please close it first.')
    if PLACE.exists():
        shutil.rmtree(PLACE)
    shutil.copytree(STAGE, PLACE, ignore=shutil.ignore_patterns('service'))
    shutil.copytree(SERVICE, PLACE / 'service')
    (PLACE / 'service/portable.json').write_text('{}')
    (PLACE / 'service/Configuration').mkdir(exist_ok=True)
    (PLACE / 'service/Configuration/ServiceSettings.json').write_text('{ "capture": { "hotkey": "", "resetHistoryHotkey": "", "hotkeySound": "none" } }')
    make_captures(PLACE / 'service/Captures')


def by_hand(what):
    """What the person does. Not done, it is not counted against the program."""
    found = until(what)
    if not found:
        raise SystemExit(f'   nobody did that within {PATIENCE} s, so this ends here')
    return found


def run(part):
    say('Windows asks once whether the CapFrameX service may have administrator rights. Please agree.')
    if shell32.ShellExecuteW(None, 'runas', str(PLACE / 'service/CapFrameX.Service.Windows.exe'), None, str(PLACE / 'service'), 0) <= 32:
        raise SystemExit('Windows did not start it: the prompt was answered with "No", or nobody answered.')
    if not until(answers, 60):
        raise SystemExit(f'The service does not answer. Its log is in {PLACE / "service/Logs"}')
    if part == 'front':
        return only_the_front()

    step(1, 'Click ONCE on the CapFrameX icon beside the clock. It may be behind the little arrow there.')
    first = by_hand(hosts)
    program = Running(first[0])
    until(program.windows, 30)
    front = comes_to_the_front(program)
    time.sleep(3)
    parent = windows.processes().get(program.pid, (0, ''))[0]
    say(f'   the window is there, in front: {front}')
    say(f'   started by {name_of(parent)} ({path_of(parent)}), and not by the service')
    say(f'   rights: {json.dumps({kind: windows.rights(pid) for pid, kind in program.kinds().items()})}; the service has: {[windows.rights(pid) for pid in windows.processes() if path_of(pid) == str(PLACE / "service/CapFrameX.Service.Windows.exe")]}')

    if part != 'end':
        in_every_state(program)

    step(6, 'Close CapFrameX with its X, and click on the icon AT ONCE.')
    by_hand(lambda: not program.windows())
    begin = time.time()
    again = by_hand(lambda: next((one for one in map(Running, hosts()) if one.windows()), None))
    say(f'   a window is there {time.time() - begin:.1f} s after the other had gone, in front: {comes_to_the_front(again)}')

    step(7, 'RIGHT click on the icon and choose "Exit". CapFrameX is to close too, by itself.')
    by_hand(lambda: not answers())
    begin = time.time()
    say(f'   the service has ended; the window has {"closed" if until(lambda: not again.windows(), 10) else "NOT closed"}, {time.time() - begin:.1f} s after that')


def only_the_front():
    """Where the window is after a click, and which programs were in front meanwhile. Goes on whatever comes of it."""
    front = Front()

    def after_a_click(program=None, wanted=None, before=None):
        before = clicks() if before is None else before
        by_hand(lambda: clicks() > before)
        begin = time.time()
        # Not the one before it, which may still be ending.
        program = program or by_hand(lambda: next((one for one in map(Running, hosts()) if one.windows()), None))
        took = until(lambda: windows.in_front() == program.pid and (wanted is None or wanted()), 5) and time.time() - begin
        time.sleep(2)
        there = program.windows()
        say(f'   in front: {f"after {took:.1f} s" if took else "NO"}, two seconds later {"still" if windows.in_front() == program.pid else "NOT"}; over the other window: {lies_over(there[0], front.other) if there else "it has been closed"}; windows: {len(hosts())}')
        say(f'   in front from the click on: {front.since(begin)}')
        return program

    def another_one():
        by_hand(lambda: front.seen and front.seen[-1][1] not in ('nothing', 'explorer.exe', 'CapFrameX.exe', 'CapFrameX.Service.Windows.exe'))
        say('   another one is in front')

    step(1, 'Click on a large window of another program, and then ONCE on the CapFrameX icon beside the clock (maybe behind the little arrow there).')
    another_one()
    program = after_a_click()
    step(2, 'Click on the other window again, and then ONCE on the icon.')
    another_one()
    after_a_click(program)
    step(3, 'Click on the other window again, and then DOUBLE click on the icon.')
    another_one()
    after_a_click(program)
    step(4, 'In CapFrameX: Settings, "Paths and storage", "Browse...". Leave the dialog open, click on the other window, and then ONCE on the icon.')
    by_hand(program.dialog)
    another_one()

    def dialog():
        title = ctypes.create_unicode_buffer(200)
        user32.GetWindowTextW(user32.GetForegroundWindow(), title, 200)
        return title.value == program.dialog()
    after_a_click(program, dialog)
    say(f'   the dialog has the keyboard, and not the window behind it: {"yes" if dialog() else "NO"}')
    step(5, 'Cancel the dialog, close CapFrameX with its X, and click ONCE on the icon AT ONCE.')
    before = clicks()
    by_hand(lambda: not program.windows())
    after_a_click(before=before)
    step('That was all', 'The rest ends by itself.')


def in_every_state(program):
    step(2, 'Minimise that window, and click once on the icon.')
    by_hand(program.is_minimised)
    say('   it is minimised')
    by_hand(lambda: not program.is_minimised())
    say(f'   it is back, in front: {comes_to_the_front(program)}; still one window: {hosts() == [program.pid]}')

    step(3, 'Click on another window that covers CapFrameX, and then DOUBLE click on the icon.')
    by_hand(lambda: name_of(windows.in_front()) not in ('CapFrameX.exe', 'explorer.exe', '') and windows.in_front() != program.pid)
    say(f'   another one is in front')
    say(f'   in front again: {"yes" if until(lambda: windows.in_front() == program.pid) else "NO"}')
    time.sleep(2)
    say(f'   still one window: {hosts() == [program.pid]}')

    step(4, 'Click on the other window again, then RIGHT click on the icon and choose "Open CapFrameX".')
    by_hand(lambda: name_of(windows.in_front()) not in ('CapFrameX.exe', 'explorer.exe', '') and windows.in_front() != program.pid)
    say(f'   in front again: {"yes" if until(lambda: windows.in_front() == program.pid) else "NO"}')

    step(5, 'In CapFrameX: Settings, "Paths and storage", "Browse...". Leave the dialog open, click on the other window, and then once on the icon.')
    by_hand(program.dialog)
    by_hand(lambda: name_of(windows.in_front()) not in ('CapFrameX.exe', 'explorer.exe', '') and windows.in_front() != program.pid)

    def dialog_in_front():
        title = ctypes.create_unicode_buffer(200)
        user32.GetWindowTextW(user32.GetForegroundWindow(), title, 200)
        return windows.in_front() == program.pid and title.value == program.dialog()
    say(f'   the dialog is in front, and not the window behind it: {"yes" if until(dialog_in_front) else "NO"}')
    say('   Please cancel the dialog now.')
    by_hand(lambda: not program.dialog())


def main():
    kernel32.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    result = WORK / time.strftime('icon-%Y-%m-%d-%H%M%S.txt')
    prepare()
    sys.stdout = Copy(result)
    try:
        run(sys.argv[1] if len(sys.argv) > 1 else '')
    finally:
        end_service()
        for pid in hosts():
            Running(pid).close()
        say('\nWhat the service has of it:')
        for line in log():
            say('   ' + line)
        host = PLACE / 'service/Logs/CapFrameX.Desktop.log'
        say('\nAnd the window:')
        for line in host.read_text(encoding='utf-8', errors='replace').splitlines() if host.exists() else []:
            say('   ' + line)
        say(f'\nAll of it is in {result}')


if __name__ == '__main__':
    main()
