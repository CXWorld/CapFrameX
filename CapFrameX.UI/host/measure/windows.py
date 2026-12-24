"""What measure.py needs of Windows: programs on a desktop that is never shown, their process trees, and what those cost.

Only ctypes and the standard library. A program that is started here belongs to a job, so it and everything it started ends with the
measurement, whatever happens to that.
"""
import ctypes
import re
import subprocess
import threading
import time
from ctypes import wintypes

kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)
user32 = ctypes.WinDLL('user32', use_last_error=True)
advapi32 = ctypes.WinDLL('advapi32', use_last_error=True)
psapi = ctypes.WinDLL('psapi', use_last_error=True)
ntdll = ctypes.WinDLL('ntdll')
shell32 = ctypes.WinDLL('shell32')

DESKTOP = 'cx-never-shown'
_desktop = None


class StartupInfo(ctypes.Structure):
    _fields_ = [('size', wintypes.DWORD), ('reserved', wintypes.LPWSTR), ('desktop', wintypes.LPWSTR), ('title', wintypes.LPWSTR),
                *((name, wintypes.DWORD) for name in ('x', 'y', 'width', 'height', 'columns', 'rows', 'fill', 'flags')),
                ('show', wintypes.WORD), ('reserved_size', wintypes.WORD), ('reserved_data', ctypes.c_void_p),
                ('input', wintypes.HANDLE), ('output', wintypes.HANDLE), ('error', wintypes.HANDLE)]


class ProcessInformation(ctypes.Structure):
    _fields_ = [('process', wintypes.HANDLE), ('thread', wintypes.HANDLE), ('pid', wintypes.DWORD), ('tid', wintypes.DWORD)]


class JobLimits(ctypes.Structure):
    _fields_ = [('user_time', ctypes.c_int64), ('job_time', ctypes.c_int64), ('flags', wintypes.DWORD), ('least', ctypes.c_size_t), ('most', ctypes.c_size_t), ('active', wintypes.DWORD),
                ('affinity', ctypes.c_size_t), ('priority', wintypes.DWORD), ('scheduling', wintypes.DWORD), ('io', ctypes.c_uint64 * 6), ('memory', ctypes.c_size_t * 4)]


class ProcessEntry(ctypes.Structure):
    _fields_ = [('size', wintypes.DWORD), ('usage', wintypes.DWORD), ('pid', wintypes.DWORD), ('heap', ctypes.c_void_p), ('module', wintypes.DWORD), ('threads', wintypes.DWORD),
                ('parent', wintypes.DWORD), ('priority', ctypes.c_long), ('flags', wintypes.DWORD), ('name', wintypes.WCHAR * 260)]


class MemoryCounters(ctypes.Structure):
    _fields_ = [('size', wintypes.DWORD), ('faults', wintypes.DWORD), *((name, ctypes.c_size_t) for name in (
        'peak', 'working_set', 'peak_paged', 'paged', 'peak_nonpaged', 'nonpaged', 'pagefile', 'peak_pagefile', 'private', 'private_working_set', 'shared_commit'))]


class GuiState(ctypes.Structure):
    _fields_ = [('size', wintypes.DWORD), ('flags', wintypes.DWORD), *((name, wintypes.HWND) for name in ('active', 'focus', 'capture', 'menu', 'moved', 'caret')), ('rect', wintypes.RECT)]


class UnicodeString(ctypes.Structure):
    _fields_ = [('length', wintypes.USHORT), ('capacity', wintypes.USHORT), ('text', ctypes.c_void_p)]


EnumWindowsCallback = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

for function, result, *arguments in (
        (user32.CreateDesktopW, wintypes.HANDLE, wintypes.LPCWSTR, ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p),
        (user32.EnumDesktopWindows, wintypes.BOOL, wintypes.HANDLE, EnumWindowsCallback, wintypes.LPARAM),
        (user32.PostMessageW, wintypes.BOOL, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM),
        (user32.SendMessageTimeoutW, ctypes.c_ssize_t, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM, wintypes.UINT, wintypes.UINT, ctypes.c_void_p),
        (user32.GetForegroundWindow, wintypes.HWND),
        (user32.GetWindowThreadProcessId, wintypes.DWORD, wintypes.HWND, ctypes.POINTER(wintypes.DWORD)),
        (user32.GetClassNameW, ctypes.c_int, wintypes.HWND, wintypes.LPWSTR, ctypes.c_int),
        (user32.IsWindowVisible, wintypes.BOOL, wintypes.HWND),
        (user32.GetDlgItem, wintypes.HWND, wintypes.HWND, ctypes.c_int),
        (user32.GetDlgCtrlID, ctypes.c_int, wintypes.HWND),
        (user32.GetWindow, wintypes.HWND, wintypes.HWND, wintypes.UINT),
        (user32.IsWindowEnabled, wintypes.BOOL, wintypes.HWND),
        (user32.GetWindowTextW, ctypes.c_int, wintypes.HWND, wintypes.LPWSTR, ctypes.c_int),
        (user32.IsIconic, wintypes.BOOL, wintypes.HWND),
        (user32.IsZoomed, wintypes.BOOL, wintypes.HWND),
        (user32.GetGUIThreadInfo, wintypes.BOOL, wintypes.DWORD, ctypes.POINTER(GuiState)),
        (user32.ClientToScreen, wintypes.BOOL, wintypes.HWND, ctypes.POINTER(wintypes.POINT)),
        (user32.SetWindowPos, wintypes.BOOL, wintypes.HWND, wintypes.HWND, *[ctypes.c_int] * 4, wintypes.UINT),
        (user32.GetWindowRect, wintypes.BOOL, wintypes.HWND, ctypes.POINTER(wintypes.RECT)),
        (user32.SetThreadDesktop, wintypes.BOOL, wintypes.HANDLE),
        (user32.AttachThreadInput, wintypes.BOOL, wintypes.DWORD, wintypes.DWORD, wintypes.BOOL),
        (kernel32.GetCurrentThreadId, wintypes.DWORD),
        (kernel32.OpenProcess, wintypes.HANDLE, wintypes.DWORD, wintypes.BOOL, wintypes.DWORD),
        (kernel32.CloseHandle, wintypes.BOOL, wintypes.HANDLE),
        (kernel32.CreateFileW, wintypes.HANDLE, wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE),
        (user32.FindWindowExW, wintypes.HWND, wintypes.HWND, wintypes.HWND, wintypes.LPCWSTR, wintypes.LPCWSTR),
        (kernel32.TerminateProcess, wintypes.BOOL, wintypes.HANDLE, wintypes.UINT),
        (kernel32.WaitForSingleObject, wintypes.DWORD, wintypes.HANDLE, wintypes.DWORD),
        (kernel32.GetExitCodeProcess, wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)),
        (kernel32.GetProcessTimes, wintypes.BOOL, wintypes.HANDLE, *[ctypes.POINTER(wintypes.FILETIME)] * 4),
        (kernel32.CreateToolhelp32Snapshot, wintypes.HANDLE, wintypes.DWORD, wintypes.DWORD),
        (kernel32.Process32FirstW, wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(ProcessEntry)),
        (kernel32.Process32NextW, wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(ProcessEntry)),
        (kernel32.CreateJobObjectW, wintypes.HANDLE, ctypes.c_void_p, wintypes.LPCWSTR),
        (kernel32.SetInformationJobObject, wintypes.BOOL, wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD),
        (kernel32.AssignProcessToJobObject, wintypes.BOOL, wintypes.HANDLE, wintypes.HANDLE),
        (kernel32.QueryInformationJobObject, wintypes.BOOL, wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p),
        (kernel32.TerminateJobObject, wintypes.BOOL, wintypes.HANDLE, wintypes.UINT),
        (kernel32.ResumeThread, wintypes.DWORD, wintypes.HANDLE),
        (psapi.GetProcessMemoryInfo, wintypes.BOOL, wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD),
        (ntdll.NtQueryInformationProcess, ctypes.c_long, wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.ULONG, ctypes.POINTER(wintypes.ULONG)),
        (advapi32.OpenProcessToken, wintypes.BOOL, wintypes.HANDLE, wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE)),
        (advapi32.GetTokenInformation, wintypes.BOOL, wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)),
        (advapi32.GetSidSubAuthorityCount, ctypes.POINTER(ctypes.c_ubyte), ctypes.c_void_p),
        (advapi32.GetSidSubAuthority, ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p, wintypes.DWORD),
        (advapi32.IsTokenRestricted, wintypes.BOOL, wintypes.HANDLE)):
    function.restype = result
    function.argtypes = arguments


def never_shown():
    """The desktop nobody sees. Programs draw there as anywhere else; nothing of it gets to a display."""
    global _desktop
    if not _desktop:
        _desktop = user32.CreateDesktopW(DESKTOP, None, None, 0, 0x10000000, None)
        if not _desktop:
            raise ctypes.WinError(ctypes.get_last_error())
    return _desktop


class _Process:
    """A handle for as long as it is used; None where Windows does not give one."""

    def __init__(self, pid, access=0x1000):
        self.handle = kernel32.OpenProcess(access, False, pid)

    def __enter__(self):
        return self.handle

    def __exit__(self, *_):
        if self.handle:
            kernel32.CloseHandle(self.handle)


class Program:
    """A started program with everything it starts."""

    def __init__(self, arguments, environment=None, hidden=True):
        startup = StartupInfo()
        startup.size = ctypes.sizeof(startup)
        if hidden:
            never_shown()
            startup.desktop = f'winsta0\\{DESKTOP}'
        block = None
        if environment is not None:
            ordered = sorted(environment.items(), key=lambda item: item[0].upper())
            block = ctypes.create_unicode_buffer(''.join(f'{name}={value}\0' for name, value in ordered) + '\0')

        self.job = kernel32.CreateJobObjectW(None, None)
        limits = JobLimits()
        limits.flags = 0x2000  # all of it ends when nobody holds the job any more
        kernel32.SetInformationJobObject(self.job, 9, ctypes.byref(limits), ctypes.sizeof(limits))

        started = ProcessInformation()
        line = ctypes.create_unicode_buffer(subprocess.list2cmdline(arguments))
        # Suspended, until it is in the job; without a console; with an environment of wide characters.
        if not kernel32.CreateProcessW(None, line, None, None, False, 0x08000000 | 0x4 | 0x400, block, None, ctypes.byref(startup), ctypes.byref(started)):
            raise ctypes.WinError(ctypes.get_last_error())
        kernel32.AssignProcessToJobObject(self.job, started.process)
        kernel32.ResumeThread(started.thread)
        kernel32.CloseHandle(started.thread)
        self.handle, self.pid, self.hidden = started.process, started.pid, hidden

    def ended_within(self, seconds):
        return kernel32.WaitForSingleObject(self.handle, int(seconds * 1000)) == 0

    def exit_code(self):
        code = wintypes.DWORD()
        kernel32.GetExitCodeProcess(self.handle, ctypes.byref(code))
        return code.value

    def end(self):
        """Ends whatever is left of it."""
        if self.job:
            kernel32.TerminateJobObject(self.job, 9)
            kernel32.CloseHandle(self.job)
            self.job = None
            self.ended_within(5)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        # As a user would, and by force only what does not go. Chromium gives some of its threads so little priority that on a busy PC they need many
        # seconds to end, by force as well.
        self.close()
        until = time.time() + 20
        while self.tree() and time.time() < until:
            time.sleep(0.05)
        self.end()

    def tree(self):
        """All its processes: those of the job, since a program may start itself anew and go, as Edge does."""
        class Members(ctypes.Structure):
            _fields_ = [('assigned', wintypes.DWORD), ('count', wintypes.DWORD), ('pids', ctypes.c_size_t * 200)]
        members = Members()
        if not self.job or not kernel32.QueryInformationJobObject(self.job, 3, ctypes.byref(members), ctypes.sizeof(members), None):
            return []
        return list(members.pids[:members.count])

    def windows(self, also_unseen=False):
        """Its own windows; by itself only the ones of a browser that are there to be seen."""
        found, family = [], self.tree()

        def look(window, _):
            pid = wintypes.DWORD()
            user32.GetWindowThreadProcessId(window, ctypes.byref(pid))
            name = ctypes.create_unicode_buffer(100)
            user32.GetClassNameW(window, name, 100)
            if pid.value in family and (also_unseen or (name.value.startswith('Chrome_WidgetWin') and user32.IsWindowVisible(window))):
                found.append(window)
            return True

        user32.EnumDesktopWindows(never_shown() if self.hidden else None, EnumWindowsCallback(look), 0)
        return found

    def message(self):
        """What a message box of it says, or nothing where there is none."""
        for window in self.windows(also_unseen=True):
            name = ctypes.create_unicode_buffer(100)
            user32.GetClassNameW(window, name, 100)
            text, child = [], None
            while name.value == '#32770' and (child := user32.FindWindowExW(window, child, 'Static', None)):
                part = ctypes.create_unicode_buffer(500)
                user32.SendMessageTimeoutW(child, 0xD, 500, ctypes.addressof(part), 2, 2000, None)
                text.append(part.value)
            if any(text):
                return ''.join(text)
        return ''

    def maximise(self):
        for window in self.windows()[:1]:
            user32.PostMessageW(window, 0x112, 0xF030, 0)

    def restore(self):
        for window in self.windows()[:1]:
            user32.PostMessageW(window, 0x112, 0xF120, 0)
        time.sleep(0.5)

    def escape(self):
        user32.PostMessageW(self.windows()[0], 0x100, 0x1B, 0x00010001)

    def on_top(self):
        """Above all other windows, without the keyboard: a covered one does less."""
        until = time.time() + 40
        while not self.windows() and time.time() < until:
            time.sleep(0.05)
        for window in self.windows():
            user32.SetWindowPos(window, -1, 0, 0, 0, 0, 0x13)

    def close(self):
        """As its button does."""
        for window in self.windows()[:1]:
            user32.PostMessageW(window, 0x10, 0, 0)

    def minimise(self):
        """As its button does; a page that gets no processor time is not needed for it."""
        for window in self.windows()[:1]:
            user32.PostMessageW(window, 0x112, 0xF020, 0)

    def menus(self):
        """The menus of Windows it has open."""
        def is_menu(window):
            name = ctypes.create_unicode_buffer(100)
            user32.GetClassNameW(window, name, 100)
            return name.value == '#32768' and user32.IsWindowVisible(window)
        return [window for window in self.windows(also_unseen=True) if is_menu(window)]

    def state(self, thread_id=None):
        """Which of its windows holds the mouse, and whether one is being moved or sized (flag 2)."""
        state = GuiState()
        state.size = ctypes.sizeof(state)
        asked = []

        def ask():
            # Of another desktop Windows says nothing, and that only by its answer.
            user32.SetThreadDesktop(never_shown())
            asked.append(user32.GetGUIThreadInfo(thread_id or user32.GetWindowThreadProcessId(self.windows()[0], ctypes.byref(wintypes.DWORD())), ctypes.byref(state)))

        thread = threading.Thread(target=ask)
        thread.start()
        thread.join()
        if not asked or not asked[0]:
            raise ctypes.WinError(ctypes.get_last_error())
        return state

    def alt_space(self):
        """The two keys, for a program on the desktop that is never shown: nobody types there, so Alt is held in the program's own state of the keys."""
        def press():
            user32.SetThreadDesktop(never_shown())
            window = self.windows()[0]
            own, its = kernel32.GetCurrentThreadId(), user32.GetWindowThreadProcessId(window, ctypes.byref(wintypes.DWORD()))
            held = (ctypes.c_ubyte * 256)()
            held[0x12] = held[0xA4] = 0x80
            user32.AttachThreadInput(own, its, True)
            for key, more in ((0x12, 0x20380001), (0x20, 0x20390001)):
                user32.SetKeyboardState(held)
                user32.PostMessageW(window, 0x104, key, more)
                time.sleep(0.3)
            user32.SetKeyboardState((ctypes.c_ubyte * 256)())
            user32.AttachThreadInput(own, its, False)
        # A thread of its own, since one with a window cannot change its desktop, and this one keeps it.
        thread = threading.Thread(target=press)
        thread.start()
        thread.join()

    def arrows_and_enter(self):
        """What the user does after "Move" and "Size" of the menu."""
        for key, more in ((0x27, 0x01000001), (0x27, 0x01000001), (0x28, 0x01000001), (0x0D, 0x001C0001)):
            user32.PostMessageW(self.windows()[0], 0x100, key, more)
            time.sleep(0.15)
        time.sleep(0.5)

    def right_click_on_title(self, x=300, y=12, released_at=12):
        """As it arrives with a real mouse: the press at the window that lies on top there, and the release at the one that holds the mouse by then. Sent to the
        program's own window both of them were found to work, twice, and did not for the first person who tried."""
        window, corner, over = self.windows()[0], wintypes.POINT(0, 0), []
        user32.ClientToScreen(window, ctypes.byref(corner))
        press = (corner.y + y) << 16 | (corner.x + x)

        def look(child, _):
            # From the top down; one that calls itself transparent, or is a picture only, gets nothing.
            answer = ctypes.c_size_t()
            user32.SendMessageTimeoutW(child, 0x84, 0, press, 2, 2000, ctypes.byref(answer))
            if user32.IsWindowVisible(child) and answer.value == 2:
                over.append(child)
            return True

        user32.EnumChildWindows(window, EnumWindowsCallback(look), 0)
        user32.PostMessageW(over[0] if over else window, 0xA4, 2, press)
        time.sleep(0.3)
        state = self.state()
        holder = state.capture or (over[0] if over else window)
        within = released_at << 16 | x
        user32.PostMessageW(holder, 0x205 if state.capture else 0xA5, 0 if state.capture else 2, within if state.capture else (corner.y + released_at) << 16 | (corner.x + x))
        return {'pressed on': 'another window over it' if over else 'the window', 'released at': 'the window, which holds the mouse' if state.capture == window else 'the one over it, which holds the mouse' if state.capture else 'the same, since nobody holds the mouse'}

    def menu_from_taskbar(self):
        left, top, *_ = self.place()
        user32.PostMessageW(self.windows()[0], 0x313, 0, (top + 200) << 16 | (left + 200))

    def type_into_menu(self, letter):
        user32.PostMessageW(self.windows()[0], 0x102, ord(letter), 1)

    def lies_over(self, other):
        """Whether its window lies over that of another program."""
        order = []

        def look(window, _):
            order.append(window)
            return True

        user32.EnumDesktopWindows(never_shown() if self.hidden else None, EnumWindowsCallback(look), 0)
        return order.index(self.windows()[0]) < order.index(other.windows()[0])

    def stays_on_top(self):
        """Whether it has the flag for lying over all others for good."""
        return bool(user32.GetWindowLongW(self.windows()[0], -20) & 8)

    def cover(self):
        """Puts its window over all others, for once."""
        for after in (-1, -2):
            user32.SetWindowPos(self.windows()[0], after, 0, 0, 0, 0, 0x13)

    def active(self):
        """What takes the keys in it, as Windows has it: the window, or the title of a dialog, which has a thread of its own."""
        window = self.windows()[0]
        threads = {}
        for one in self.windows(also_unseen=True):
            if user32.IsWindowVisible(one) and user32.IsWindowEnabled(one):
                threads.setdefault(user32.GetWindowThreadProcessId(one, ctypes.byref(wintypes.DWORD())), one)
        titles = []
        for thread in threads:
            if active := self.state(thread).active:
                name = ctypes.create_unicode_buffer(200)
                user32.GetWindowTextW(active, name, 200)
                titles.append('the window' if active == window else name.value)
        # The window's own thread names it as long as it lives; one with a dialog says more.
        return next((title for title in titles if title != 'the window'), titles[0] if titles else 'nothing')

    def place(self, to=None):
        """Where its window is, in pixels; or puts it there."""
        window, own = self.windows()[0], wintypes.RECT()
        if to:
            user32.SetWindowPos(window, None, *to, 0x14)
        user32.GetWindowRect(window, ctypes.byref(own))
        return own.left, own.top, own.right - own.left, own.bottom - own.top

    def dialog(self, press=None):
        """The title of a dialog it has open, if there is one; and presses one of its buttons, 1 for OK and 2 for Cancel."""
        for window in self.windows(also_unseen=True):
            name = ctypes.create_unicode_buffer(200)
            user32.GetClassNameW(window, name, 200)
            if name.value == '#32770' and user32.IsWindowVisible(window):
                user32.GetWindowTextW(window, name, 200)
                if press:
                    user32.PostMessageW(user32.GetDlgItem(window, press), 0xF5, 0, 0)
                return name.value
        return ''

    def dialogs(self):
        """The titles of all it has open."""
        titles = []
        for window in self.windows(also_unseen=True):
            name = ctypes.create_unicode_buffer(200)
            user32.GetClassNameW(window, name, 200)
            if name.value == '#32770' and user32.IsWindowVisible(window):
                user32.GetWindowTextW(window, name, 200)
                titles.append(name.value)
        return titles

    def answer(self, button):
        """A question over a dialog: 6 is its "Yes"."""
        for window in self.windows(also_unseen=True):
            name = ctypes.create_unicode_buffer(200)
            user32.GetClassNameW(window, name, 200)
            owner = user32.GetWindow(window, 4)
            if name.value == '#32770' and owner:
                user32.GetClassNameW(owner, name, 200)
                if name.value == '#32770':
                    user32.PostMessageW(window, 0x466, button, 0)

    def type_into_dialog(self, text):
        """Into the field with the name of a file."""
        def field(child, _):
            name = ctypes.create_unicode_buffer(100)
            user32.GetClassNameW(child, name, 100)
            if name.value == 'Edit' and user32.IsWindowVisible(child) and user32.GetDlgCtrlID(child) == 1001:
                typed = ctypes.create_unicode_buffer(text)
                user32.SendMessageTimeoutW(child, 0xC, 0, ctypes.addressof(typed), 2, 3000, None)
            return True
        for window in self.windows(also_unseen=True):
            name = ctypes.create_unicode_buffer(100)
            user32.GetClassNameW(window, name, 100)
            if name.value == '#32770':
                user32.EnumChildWindows(window, EnumWindowsCallback(field), 0)

    def is_beside(self, menu):
        """Whether a menu of it begins outside of its window."""
        its, own = wintypes.RECT(), wintypes.RECT()
        user32.GetWindowRect(menu, ctypes.byref(its))
        user32.GetWindowRect(self.windows()[0], ctypes.byref(own))
        return not (own.left <= its.left < own.right and own.top <= its.top < own.bottom)

    def is_minimised(self):
        return any(user32.IsIconic(window) for window in self.windows())

    def is_maximised(self):
        return any(user32.IsZoomed(window) for window in self.windows())

    def end_of_session(self):
        for message, flag in ((0x11, 0), (0x16, 1)):
            for window in self.windows(also_unseen=True):
                user32.SendMessageTimeoutW(window, message, flag, 0, 2, 2000, None)

    def memory(self):
        """Private working set and private bytes of all its processes together, in MB."""
        sums = [0, 0]
        for pid in self.tree():
            with _Process(pid) as process:
                counters = MemoryCounters()
                counters.size = ctypes.sizeof(counters)
                if process and psapi.GetProcessMemoryInfo(process, ctypes.byref(counters), counters.size):
                    sums[0] += counters.private_working_set
                    sums[1] += counters.private
        return [round(value / 2**20) for value in sums]

    def processor_time(self):
        """In seconds, with that of the processes that have ended."""
        class Accounting(ctypes.Structure):
            _fields_ = [('user', ctypes.c_int64), ('kernel', ctypes.c_int64), ('period_user', ctypes.c_int64), ('period_kernel', ctypes.c_int64), *((name, wintypes.DWORD) for name in (
                'faults', 'processes', 'active', 'terminated'))]
        accounting = Accounting()
        kernel32.QueryInformationJobObject(self.job, 1, ctypes.byref(accounting), ctypes.sizeof(accounting), None)
        return (accounting.user + accounting.kernel) / 1e7

    def kinds(self):
        return {pid: kind(pid) for pid in self.tree()}


def processes():
    """Every process: its parent and its name."""
    snapshot = kernel32.CreateToolhelp32Snapshot(2, 0)
    entry = ProcessEntry()
    entry.size = ctypes.sizeof(entry)
    found = {}
    more = kernel32.Process32FirstW(snapshot, ctypes.byref(entry))
    while more:
        found[entry.pid] = (entry.parent, entry.name)
        more = kernel32.Process32NextW(snapshot, ctypes.byref(entry))
    kernel32.CloseHandle(snapshot)
    return found


def command_line(pid):
    with _Process(pid) as process:
        buffer, length = ctypes.create_string_buffer(65536), wintypes.ULONG()
        if not process or ntdll.NtQueryInformationProcess(process, 60, buffer, len(buffer), ctypes.byref(length)) != 0:
            return ''
        text = UnicodeString.from_buffer(buffer)
        return ctypes.wstring_at(text.text, text.length // 2)


def kind(pid):
    """What a process of Chromium does; "main" where it does not say."""
    line = command_line(pid)
    process = re.search(r'--type=([\w-]+)', line)
    service = re.search(r'--utility-sub-type=[\w.]*?(\w+)(?:\s|$)', line)
    return service.group(1) if service else process.group(1) if process else 'main'


def times(pid):
    """When it was started, in seconds since 1970, and the processor time it took."""
    with _Process(pid) as process:
        created, ended, kernel, user = (wintypes.FILETIME() for _ in range(4))
        if not process or not kernel32.GetProcessTimes(process, *(ctypes.byref(value) for value in (created, ended, kernel, user))):
            return 0, 0
        seconds = [(value.dwHighDateTime << 32 | value.dwLowDateTime) / 1e7 for value in (created, kernel, user)]
        return seconds[0] - 11644473600, seconds[1] + seconds[2]


def rights(pid):
    """The integrity level and whether the token is a restricted one: what the sandbox leaves a process."""
    with _Process(pid) as process:
        token, length = wintypes.HANDLE(), wintypes.DWORD()
        if not process or not advapi32.OpenProcessToken(process, 8, ctypes.byref(token)):
            return 'unknown'
        buffer = ctypes.create_string_buffer(256)
        advapi32.GetTokenInformation(token, 25, buffer, len(buffer), ctypes.byref(length))
        sid = ctypes.cast(buffer, ctypes.POINTER(ctypes.c_void_p))[0]
        level = advapi32.GetSidSubAuthority(sid, advapi32.GetSidSubAuthorityCount(sid)[0] - 1)[0]
        restricted = bool(advapi32.IsTokenRestricted(token))
        kernel32.CloseHandle(token)
        name = {0: 'untrusted', 0x1000: 'low', 0x2000: 'medium', 0x3000: 'high'}.get(level, hex(level))
        return name + (', restricted' if restricted else '')


def load(seconds):
    """How busy the whole PC is, in per cent."""
    def read():
        idle, kernel, user = (wintypes.FILETIME() for _ in range(3))
        kernel32.GetSystemTimes(*(ctypes.byref(value) for value in (idle, kernel, user)))
        idle, kernel, user = (value.dwHighDateTime << 32 | value.dwLowDateTime for value in (idle, kernel, user))
        return idle, kernel + user  # the time of the kernel has the idle time in it
    idle, everything = read()
    time.sleep(seconds)
    later_idle, later = read()
    return 100 * (1 - (later_idle - idle) / (later - everything))


def kill(pid):
    with _Process(pid, 1) as process:
        if process:
            kernel32.TerminateProcess(process, 7)


class Held:
    """A file that nobody else gets, as long as this lasts."""

    def __init__(self, path):
        path.parent.mkdir(parents=True, exist_ok=True)
        self.handle = kernel32.CreateFileW(str(path), 0xC0000000, 0, None, 4, 0, None)
        if self.handle == wintypes.HANDLE(-1).value:
            raise ctypes.WinError(ctypes.get_last_error())

    def let_go(self):
        if self.handle:
            kernel32.CloseHandle(self.handle)
            self.handle = None

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.let_go()


def in_front():
    """The program whose window is in front."""
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(user32.GetForegroundWindow(), ctypes.byref(pid))
    return pid.value
