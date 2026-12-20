#!/usr/bin/env python3
"""Tests of capframex-daemon: plays layers and clients against the built binary.

    python3 daemon_test.py <path to capframex-daemon> [test name ...]

Every test starts a daemon of its own in a temporary directory, so nothing here touches a daemon
the user runs. The layers these tests play live in this very process, so the process the daemon
announces is this interpreter.
"""
import hashlib
import os
import shutil
import signal
import socket
import stat
import struct
import subprocess
import sys
import tempfile
import threading
import time

PROTOCOL = 2

LAYER_HELLO, LAYER_SWAPCHAIN, LAYER_FRAMES = 0x101, 0x102, 0x103
LAYER_HOTKEY_PRESSED, LAYER_HOTKEY_STATE = 0x104, 0x105
LAYER_WELCOME, LAYER_STREAM, LAYER_HOTKEYS = 0x181, 0x182, 0x183
CLIENT_HELLO, CLIENT_SUBSCRIBE, CLIENT_UNSUBSCRIBE = 0x201, 0x202, 0x203
CLIENT_HOTKEYS = 0x204
CLIENT_WELCOME, PROCESS, PROCESS_GONE, FRAMES, HOTKEY_PRESSED = 0x281, 0x282, 0x283, 0x284, 0x285

HEADER = struct.Struct("=IIQ")
FRAME = struct.Struct("=QQQQQQQII")
HELLO = struct.Struct("=IIiIIIII128s64s")
SWAPCHAIN = struct.Struct("=IIIIIIIIIIII256s")
WELCOME = struct.Struct("=IIII")
HOTKEY = struct.Struct("=IIII")
PROCESS_INFO = struct.Struct("=ii16I256s4096s4096s128s64s256s256s")
PROCESS_FIELDS = (
    "pid layer_pid flags layer_version pointer_bits swapchain_count width height format color_space "
    "present_mode min_image_count vendor_id device_id driver_version api_version engine_version "
    "application_version name executable_path program_path application_name engine_name gpu_name launcher").split()

assert (HEADER.size, FRAME.size, HELLO.size, SWAPCHAIN.size, WELCOME.size, PROCESS_INFO.size) == (16, 64, 224, 304, 16, 9224)

DAEMON = None
ME = os.getpid()


class Daemon:
    def __init__(self, directory=None):
        self.directory = directory or tempfile.mkdtemp(prefix="cfx-test-")
        self.owns_directory = directory is None
        self.log = open(os.path.join(self.directory, "daemon.log"), "ab")
        self.process = subprocess.Popen([DAEMON, "--socket-dir", self.directory, "--debug"], stderr=self.log)
        self.layer_path = os.path.join(self.directory, "capframex-layer.sock")
        self.client_path = os.path.join(self.directory, "capframex-client.sock")

    def wait_ready(self, timeout=3.0):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            # A socket file alone says nothing: a killed daemon leaves its files behind.
            probe = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            try:
                probe.connect(self.client_path)
                return self
            except OSError:
                pass
            finally:
                probe.close()
            if self.process.poll() is not None:
                break
            time.sleep(0.01)
        raise AssertionError("the daemon did not come up: " + self.read_log())

    def read_log(self):
        if not self.log.closed:
            self.log.flush()
        with open(self.log.name, "rb") as log:
            return log.read().decode(errors="replace")

    def stop(self, sig=signal.SIGTERM, timeout=3.0):
        if self.process.poll() is None:
            self.process.send_signal(sig)
        code = self.process.wait(timeout)
        self.log.close()
        return code

    def cleanup(self):
        if self.process.poll() is None:
            self.process.kill()
            self.process.wait()
        if not self.log.closed:
            self.log.close()
        if self.owns_directory:
            shutil.rmtree(self.directory, ignore_errors=True)


class Layer:
    """One connection of a Vulkan layer."""

    def __init__(self, daemon, hello=True, version=PROTOCOL, build=2):
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
        self.sock.connect(daemon.layer_path)
        if hello:
            self.send(LAYER_HELLO, HELLO.pack(version, build, ME, 64, 0x403000, 7, 9, 0, b"TestApp.exe", b"TestEngine"))
            if version == PROTOCOL:
                welcome = self.expect(LAYER_WELCOME)
                assert WELCOME.unpack(welcome)[1] == 1, "the daemon did not accept the layer"

    def send(self, kind, payload=b"", size=None):
        self.sock.send(HEADER.pack(kind, len(payload) if size is None else size, 0) + payload)

    def receive(self, timeout=2.0):
        """The next message as (type, payload); None when nothing came; EOFError when closed."""
        self.sock.settimeout(timeout)
        try:
            data = self.sock.recv(65536)
        except socket.timeout:
            return None
        except ConnectionResetError:
            raise EOFError
        if not data:
            raise EOFError
        kind, size, _ = HEADER.unpack_from(data)
        assert size == len(data) - HEADER.size
        return kind, data[HEADER.size:]

    def expect(self, kind, timeout=2.0):
        message = self.receive(timeout)
        assert message is not None, f"no message, expected {kind:#x}"
        assert message[0] == kind, f"got {message[0]:#x}, expected {kind:#x}"
        return message[1]

    def expect_stream(self, enabled):
        assert struct.unpack_from("=I", self.expect(LAYER_STREAM))[0] == (1 if enabled else 0)

    def expect_closed(self, timeout=2.0):
        deadline = time.monotonic() + timeout
        try:
            while time.monotonic() < deadline:
                self.receive(max(0.01, deadline - time.monotonic()))
        except EOFError:
            return
        raise AssertionError("the daemon kept the layer's connection")

    def expect_hotkeys(self, *hotkeys):
        """The hotkeys as (modifiers, keysym, key code); the daemon leaves the clients' numbers out."""
        payload = self.expect(LAYER_HOTKEYS)
        count = struct.unpack_from("=II", payload)[0]
        assert len(payload) == 136
        assert [HOTKEY.unpack_from(payload, 8 + 16 * n) for n in range(count)] == [(0, *hotkey) for hotkey in hotkeys]

    def press(self, hotkey, at=4711):
        self.send(LAYER_HOTKEY_PRESSED, HOTKEY.pack(0, *hotkey) + struct.pack("=Q", at))

    def swapchain(self, number, state, width=0, height=0, gpu=b"", present_mode=2):
        self.send(LAYER_SWAPCHAIN, SWAPCHAIN.pack(number, state, width, height, 44, 0, present_mode, 3, 0x10de, 0x25b8, 1, 0, gpu))

    @staticmethod
    def frame_bytes(first, count, swapchain=1):
        return b"".join(
            FRAME.pack(n, n * 1000 + 500, n * 1000 + 600, n * 1000 - 500, n * 1000 - 400, 0, 0, swapchain, 0)
            for n in range(first, first + count))

    def frames(self, first, count, dropped=0, swapchain=1):
        payload = self.frame_bytes(first, count, swapchain)
        self.send(LAYER_FRAMES, struct.pack("=II", count, dropped) + payload)
        return payload

    def close(self):
        self.sock.close()


class Client:
    """One connection of a client, the CapFrameX service."""

    def __init__(self, daemon, hello=True, version=PROTOCOL):
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.sock.connect(daemon.client_path)
        self.buffer = bytearray()
        if hello:
            self.send(CLIENT_HELLO, struct.pack("=II", version, 0))
            if version == PROTOCOL:
                assert WELCOME.unpack(self.expect(CLIENT_WELCOME))[1] == 1, "the daemon did not accept the client"

    def send(self, kind, payload=b""):
        self.sock.sendall(HEADER.pack(kind, len(payload), 0) + payload)

    def subscribe(self, pid=ME):
        self.send(CLIENT_SUBSCRIBE, struct.pack("=iI", pid, 0))

    def hotkeys(self, *hotkeys):
        """Each as (number, modifiers, keysym, key code)."""
        entries = b"".join(HOTKEY.pack(*hotkey) for hotkey in hotkeys)
        self.send(CLIENT_HOTKEYS, struct.pack("=II", len(hotkeys), 0) + entries.ljust(128, b"\0"))

    def unsubscribe(self, pid=ME):
        self.send(CLIENT_UNSUBSCRIBE, struct.pack("=iI", pid, 0))

    def receive(self, timeout=2.0):
        deadline = time.monotonic() + timeout
        while True:
            if len(self.buffer) >= HEADER.size:
                kind, size, _ = HEADER.unpack_from(self.buffer)
                if len(self.buffer) >= HEADER.size + size:
                    payload = bytes(self.buffer[HEADER.size:HEADER.size + size])
                    del self.buffer[:HEADER.size + size]
                    return kind, payload
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                return None
            self.sock.settimeout(remaining)
            try:
                data = self.sock.recv(1 << 20)
            except socket.timeout:
                return None
            except ConnectionResetError:
                raise EOFError
            if not data:
                raise EOFError
            self.buffer += data

    def expect(self, kind, timeout=2.0):
        message = self.receive(timeout)
        assert message is not None, f"no message, expected {kind:#x}"
        assert message[0] == kind, f"got {message[0]:#x}, expected {kind:#x}"
        return message[1]

    def expect_process(self, timeout=2.0):
        values = PROCESS_INFO.unpack(self.expect(PROCESS, timeout))
        return {name: (value.split(b"\0")[0].decode() if isinstance(value, bytes) else value)
                for name, value in zip(PROCESS_FIELDS, values)}

    def expect_nothing(self, timeout=0.3):
        message = self.receive(timeout)
        assert message is None, f"unexpected message {message[0]:#x}"

    def expect_closed(self, timeout=2.0):
        deadline = time.monotonic() + timeout
        try:
            while time.monotonic() < deadline:
                self.receive(max(0.01, deadline - time.monotonic()))
        except EOFError:
            return
        raise AssertionError("the daemon kept the client's connection")

    def close(self):
        self.sock.close()


# ---- tests ---------------------------------------------------------------------------------------


def test_process_is_announced_with_what_proc_says(daemon):
    client = Client(daemon)
    client.expect_nothing()
    layer = Layer(daemon)
    process = client.expect_process()
    executable = os.readlink("/proc/self/exe")
    assert process["pid"] == ME and process["layer_pid"] == ME
    assert process["executable_path"] == executable, process["executable_path"]
    assert process["name"] == os.path.basename(executable)
    assert process["application_name"] == "TestApp.exe" and process["engine_name"] == "TestEngine"
    assert (process["pointer_bits"], process["layer_version"], process["api_version"]) == (64, 2, 0x403000)
    assert (process["engine_version"], process["application_version"]) == (7, 9)
    assert process["flags"] == 0 and process["swapchain_count"] == 0
    layer.close()
    assert struct.unpack_from("=i", client.expect(PROCESS_GONE))[0] == ME


def test_late_client_gets_the_processes_there_are(daemon):
    layer = Layer(daemon)
    layer.swapchain(1, 1, 2560, 1440, b"Test GPU")
    time.sleep(0.1)
    client = Client(daemon)
    process = client.expect_process()
    assert (process["pid"], process["width"], process["height"], process["gpu_name"]) == (ME, 2560, 1440, "Test GPU")
    client.expect_nothing()
    layer.close()


def test_swapchains_describe_the_process(daemon):
    client = Client(daemon)
    layer = Layer(daemon)
    client.expect_process()
    layer.swapchain(1, 1, 1920, 1080, b"First GPU", present_mode=2)
    process = client.expect_process()
    assert (process["swapchain_count"], process["width"], process["height"]) == (1, 1920, 1080)
    assert (process["gpu_name"], process["present_mode"], process["format"]) == ("First GPU", 2, 44)
    assert (process["vendor_id"], process["device_id"], process["min_image_count"]) == (0x10de, 0x25b8, 3)
    layer.swapchain(2, 1, 3840, 2160, b"Second GPU", present_mode=0)
    process = client.expect_process()
    assert (process["swapchain_count"], process["width"], process["gpu_name"], process["present_mode"]) == (2, 3840, "Second GPU", 0)
    layer.swapchain(2, 0)
    process = client.expect_process()
    assert (process["swapchain_count"], process["width"], process["gpu_name"]) == (1, 1920, "First GPU")
    layer.swapchain(1, 0)
    process = client.expect_process()
    assert (process["swapchain_count"], process["width"], process["height"]) == (0, 0, 0)
    layer.swapchain(9, 0)  # one the daemon never heard of
    client.expect_nothing()


def test_a_layer_streams_only_while_somebody_subscribed(daemon):
    layer = Layer(daemon)
    first, second = Client(daemon), Client(daemon)
    first.expect_process()
    second.expect_process()
    assert layer.receive(0.3) is None, "a layer nobody asked was told to stream"
    first.subscribe()
    layer.expect_stream(True)
    second.subscribe()
    first.subscribe()  # twice is once
    assert layer.receive(0.3) is None
    first.unsubscribe()
    assert layer.receive(0.3) is None, "the layer was stopped although a client still subscribes"
    second.close()  # a client that leaves takes its subscriptions along
    layer.expect_stream(False)
    first.subscribe(ME + 1)  # somebody else's frames
    assert layer.receive(0.3) is None


def test_a_subscription_may_come_before_its_process(daemon):
    client = Client(daemon)
    client.subscribe()
    time.sleep(0.1)
    layer = Layer(daemon)
    layer.expect_stream(True)
    client.expect_process()
    sent = layer.frames(1, 3)
    pid, count, dropped, _ = struct.unpack_from("=iIII", client.expect(FRAMES))
    assert (pid, count, dropped) == (ME, 3, 0)


def test_frames_arrive_complete_and_in_order(daemon):
    """189,000 frames in 3,000 messages, sent as fast as the socket takes them."""
    client = Client(daemon)
    layer = Layer(daemon)
    client.expect_process()
    client.subscribe()
    layer.expect_stream(True)

    messages, per_message = 3000, 63
    received = hashlib.sha256()
    counts = {"frames": 0, "messages": 0, "dropped": 0, "wrong_pid": 0}
    numbers_in_order = [True]
    done = threading.Event()

    def read():
        expected = 1
        try:
            while counts["frames"] < messages * per_message:
                message = client.receive(5.0)
                if message is None:
                    break
                kind, payload = message
                if kind != FRAMES:
                    continue
                pid, count, dropped, _ = struct.unpack_from("=iIII", payload)
                frames = payload[16:]
                counts["wrong_pid"] += pid != ME
                counts["dropped"] += dropped
                counts["messages"] += 1
                counts["frames"] += count
                assert len(frames) == count * FRAME.size
                for index in range(count):
                    if FRAME.unpack_from(frames, index * FRAME.size)[0] != expected:
                        numbers_in_order[0] = False
                    expected += 1
                received.update(frames)
        finally:
            done.set()

    reader = threading.Thread(target=read, daemon=True)
    reader.start()
    sent = hashlib.sha256()
    started = time.monotonic()
    for index in range(messages):
        sent.update(layer.frames(1 + index * per_message, per_message, dropped=5 if index == 10 else 0))
    assert done.wait(20), "not every frame arrived"
    elapsed = time.monotonic() - started
    assert counts["frames"] == messages * per_message, counts
    assert counts["messages"] == messages and counts["wrong_pid"] == 0
    assert counts["dropped"] == 5, "the layer's drop count did not come through"
    assert numbers_in_order[0], "frames out of order"
    assert sent.digest() == received.digest(), "frames arrived changed"
    print(f"    {counts['frames']} frames in {elapsed:.2f} s ({counts['frames'] / elapsed:,.0f} per second)")


def test_only_the_subscribed_process_is_forwarded(daemon):
    client = Client(daemon)
    layer = Layer(daemon)
    client.expect_process()
    layer.frames(1, 2)  # nobody subscribed: a layer that sends anyway is not passed on
    client.expect_nothing()
    client.subscribe(ME + 1)
    layer.frames(3, 2)
    client.expect_nothing()
    client.subscribe()
    layer.expect_stream(True)
    layer.frames(5, 2)
    assert struct.unpack_from("=iI", client.expect(FRAMES)) == (ME, 2)


def test_client_requests_may_be_split_and_joined(daemon):
    layer = Layer(daemon)
    time.sleep(0.05)
    client = Client(daemon, hello=False)
    hello = HEADER.pack(CLIENT_HELLO, 8, 0) + struct.pack("=II", PROTOCOL, 0)
    subscribe = HEADER.pack(CLIENT_SUBSCRIBE, 8, 0) + struct.pack("=iI", ME, 0)
    for byte in hello:  # one byte per write
        client.sock.sendall(bytes([byte]))
    client.expect(CLIENT_WELCOME)
    client.expect_process()
    unsubscribe = HEADER.pack(CLIENT_UNSUBSCRIBE, 8, 0) + struct.pack("=iI", ME, 0)
    client.sock.sendall(subscribe + unsubscribe + subscribe)  # three messages in one write
    layer.expect_stream(True)
    layer.expect_stream(False)
    layer.expect_stream(True)
    client.send(0x2ff, b"x" * 100)  # a request of a later protocol is skipped, not an error
    layer.frames(1, 1)
    client.expect(FRAMES)


def test_layers_that_break_the_protocol_are_dropped(daemon):
    silent = Layer(daemon, hello=False)
    silent.frames(1, 1)  # frames before a hello
    silent.expect_closed()

    lying = Layer(daemon)
    lying.send(LAYER_FRAMES, struct.pack("=II", 1, 0) + Layer.frame_bytes(1, 1), size=999)
    lying.expect_closed()

    empty = Layer(daemon)
    empty.send(LAYER_FRAMES, struct.pack("=II", 0, 0))
    empty.expect_closed()

    short = Layer(daemon)
    short.send(LAYER_FRAMES, struct.pack("=II", 3, 0) + Layer.frame_bytes(1, 2))
    short.expect_closed()

    many = Layer(daemon)
    many.send(LAYER_FRAMES, struct.pack("=II", 64, 0) + Layer.frame_bytes(1, 64))
    many.expect_closed()

    huge = Layer(daemon)
    huge.sock.send(b"\0" * 20000)
    huge.expect_closed()

    tiny = Layer(daemon)
    tiny.sock.send(b"\x01\x02\x03")
    tiny.expect_closed()

    Client(daemon)  # the daemon is still there
    survivor = Layer(daemon)
    survivor.send(0x1ff, b"later protocol")  # an unknown message is skipped
    survivor.swapchain(1, 1, 800, 600)
    assert survivor.receive(0.2) is None


def test_another_protocol_version_is_turned_away(daemon):
    layer = Layer(daemon, version=1)
    welcome = WELCOME.unpack(layer.expect(LAYER_WELCOME))
    assert welcome[0] == PROTOCOL and welcome[1] == 0, welcome
    layer.expect_closed()

    client = Client(daemon, version=99)
    welcome = WELCOME.unpack(client.expect(CLIENT_WELCOME))
    assert welcome[0] == PROTOCOL and welcome[1] == 0, welcome
    client.expect_closed()

    watcher = Client(daemon)
    watcher.expect_nothing()  # the turned away layer was never announced


def test_clients_that_break_the_protocol_are_dropped(daemon):
    rude = Client(daemon, hello=False)
    rude.subscribe()
    rude.expect_closed()

    greedy = Client(daemon)
    greedy.sock.sendall(HEADER.pack(CLIENT_SUBSCRIBE, 1 << 20, 0))
    greedy.expect_closed()

    Client(daemon)


def test_a_client_that_does_not_read_is_dropped_and_holds_nobody_up(daemon):
    """One client never reads. The daemon keeps 8 MB for it, then lets it go; meanwhile the
    layer's sends never wait and a second client gets every frame."""
    layer = Layer(daemon)
    stuck, reader = Client(daemon), Client(daemon)
    stuck.expect_process()
    reader.expect_process()
    stuck.subscribe()
    reader.subscribe()
    layer.expect_stream(True)

    messages, per_message = 4000, 63  # 16 MB of frames
    total = {"frames": 0}
    done = threading.Event()

    def read():
        while total["frames"] < messages * per_message:
            message = reader.receive(5.0)
            if message is None:
                break
            if message[0] == FRAMES:
                total["frames"] += struct.unpack_from("=iI", message[1])[1]
        done.set()

    threading.Thread(target=read, daemon=True).start()
    longest = 0.0
    for index in range(messages):
        before = time.monotonic()
        layer.frames(1 + index * per_message, per_message)
        longest = max(longest, time.monotonic() - before)
    assert done.wait(20) and total["frames"] == messages * per_message, total
    assert longest < 0.5, f"a send of the layer took {longest:.3f} s"
    stuck.expect_closed(5.0)
    assert "does not read" in daemon.read_log()
    print(f"    longest send of the layer: {longest * 1000:.2f} ms")


def test_a_process_that_connects_again_replaces_itself(daemon):
    client = Client(daemon)
    first = Layer(daemon)
    client.expect_process()
    client.subscribe()
    first.expect_stream(True)
    second = Layer(daemon)  # the same process, a new connection
    second.expect_stream(True)
    assert client.expect_process()["pid"] == ME
    client.expect_nothing()  # and no word that the process is gone
    first.expect_closed()
    second.frames(1, 1)
    client.expect(FRAMES)
    second.close()
    client.expect(PROCESS_GONE)


def test_sockets_are_the_users_alone(daemon):
    for path in (daemon.layer_path, daemon.client_path):
        mode = os.stat(path).st_mode
        assert stat.S_ISSOCK(mode) and stat.S_IMODE(mode) == 0o600, oct(mode)


def test_sigterm_stops_it_and_removes_the_sockets(daemon):
    layer, client = Layer(daemon), Client(daemon)
    client.subscribe()
    started = time.monotonic()
    code = daemon.stop(signal.SIGTERM)
    assert code == 0, code
    assert time.monotonic() - started < 1.0
    assert not os.path.exists(daemon.layer_path) and not os.path.exists(daemon.client_path)
    layer.expect_closed()
    client.expect_closed()


def test_a_second_daemon_leaves_the_first_alone(daemon):
    second = subprocess.run([DAEMON, "--socket-dir", daemon.directory], stderr=subprocess.PIPE, timeout=5)
    assert second.returncode == 0 and b"already serves" in second.stderr, second
    client = Client(daemon)  # the first one still answers
    Layer(daemon)
    client.expect_process()


def test_it_starts_over_what_a_killed_daemon_left(daemon):
    daemon.stop(signal.SIGKILL)
    assert os.path.exists(daemon.client_path), "the test wants leftovers"
    successor = Daemon(daemon.directory).wait_ready()
    try:
        client = Client(successor)
        Layer(successor)
        assert client.expect_process()["pid"] == ME
    finally:
        successor.cleanup()


def test_it_refuses_a_relative_directory(daemon):
    result = subprocess.run([DAEMON, "--socket-dir", "relative/path"], stderr=subprocess.PIPE, timeout=5)
    assert result.returncode == 2, result


F11, ALT_R, F9 = (0, 0xffc8, 87), (2, 0x72, 19), (0, 0xffc6, 67)


def test_a_layer_is_told_the_hotkeys_of_those_who_subscribed_to_it(daemon):
    layer = Layer(daemon, build=3)
    first, second = Client(daemon), Client(daemon)
    first.hotkeys((1, *F11), (2, *ALT_R))
    assert layer.receive(0.3) is None, "a process nobody subscribed to was told hotkeys"
    first.subscribe()
    layer.expect_stream(True)
    layer.expect_hotkeys(F11, ALT_R)
    second.hotkeys((1, *F9), (9, *F11))  # F11 is wanted twice and named once
    assert layer.receive(0.3) is None
    second.subscribe()
    layer.expect_hotkeys(*((F9, F11, ALT_R)))  # the client that connected last comes first
    first.hotkeys((2, *ALT_R))
    assert layer.receive(0.3) is None, "the layer was told what it knows"
    first.unsubscribe()
    layer.expect_hotkeys(F9, F11)
    second.hotkeys()
    layer.expect_hotkeys()
    second.hotkeys((1, *F9))
    layer.expect_hotkeys(F9)
    second.close()
    layer.expect_stream(False)
    layer.expect_hotkeys()


def test_a_press_goes_to_the_clients_that_named_it(daemon):
    layer = Layer(daemon, build=3)
    first, second, third = Client(daemon), Client(daemon), Client(daemon)
    for client in (first, second, third):
        client.expect_process()
    first.hotkeys((1, *F11), (2, *ALT_R))
    second.hotkeys((77, *F11))
    third.hotkeys((5, *F11))
    first.subscribe()
    second.subscribe()
    assert layer.receive() is not None and layer.receive() is not None
    time.sleep(0.2)
    layer.press(F11, at=123456789)
    assert struct.unpack("=iIQ", first.expect(HOTKEY_PRESSED)) == (ME, 1, 123456789)
    assert struct.unpack("=iIQ", second.expect(HOTKEY_PRESSED)) == (ME, 77, 123456789)
    layer.press(ALT_R)
    assert struct.unpack("=iIQ", first.expect(HOTKEY_PRESSED)) == (ME, 2, 4711)
    layer.press(F9)  # nobody's
    for client in (first, second, third):
        client.expect_nothing()


def test_a_layer_from_before_the_hotkeys_is_not_told_any(daemon):
    layer = Layer(daemon, build=2)
    client = Client(daemon)
    assert client.expect_process()["layer_version"] == 2
    client.hotkeys((1, *F11))
    client.subscribe()
    layer.expect_stream(True)
    assert layer.receive(0.3) is None
    layer.frames(1, 3)
    client.expect(FRAMES)


def test_the_process_says_whether_its_keys_are_read(daemon):
    layer = Layer(daemon, build=3)
    client = Client(daemon)
    assert client.expect_process()["flags"] & 30 == 0
    layer.send(LAYER_HOTKEY_STATE, struct.pack("=II", 1, 1))  # nobody asked
    client.expect_nothing()
    client.hotkeys((1, *F11))
    client.subscribe()
    layer.expect_stream(True)
    layer.expect_hotkeys(F11)
    layer.send(LAYER_HOTKEY_STATE, struct.pack("=II", 1, 1))
    assert client.expect_process()["flags"] & 30 == 2 | 8
    layer.send(LAYER_HOTKEY_STATE, struct.pack("=II", 1, 1))  # the same again
    client.expect_nothing()
    layer.send(LAYER_HOTKEY_STATE, struct.pack("=II", 2, 2))
    assert client.expect_process()["flags"] & 30 == 4 | 16
    layer.send(LAYER_HOTKEY_STATE, struct.pack("=II", 0, 0))
    assert client.expect_process()["flags"] & 30 == 0


def test_hotkey_messages_that_break_the_protocol(daemon):
    for kind in (LAYER_HOTKEY_PRESSED, LAYER_HOTKEY_STATE):
        layer = Layer(daemon, build=3)
        layer.send(kind, b"\0" * 12)
        layer.expect_closed()
    client = Client(daemon)
    client.send(CLIENT_HOTKEYS, struct.pack("=II", 9, 0) + bytes(128))
    client.expect_closed()
    client = Client(daemon)
    client.send(CLIENT_HOTKEYS, struct.pack("=II", 1, 0) + bytes(16))
    client.expect_closed()


def test_the_daemon_says_that_it_knows_hotkeys(daemon):
    client = Client(daemon, hello=False)
    client.send(CLIENT_HELLO, struct.pack("=II", PROTOCOL, 0))
    assert WELCOME.unpack(client.expect(CLIENT_WELCOME))[3] & 1 == 1


def main():
    global DAEMON
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    DAEMON = os.path.abspath(sys.argv[1])
    wanted = sys.argv[2:]
    tests = [(name, function) for name, function in sorted(globals().items())
             if name.startswith("test_") and callable(function) and (not wanted or name in wanted)]
    failed = 0
    for name, function in tests:
        daemon = Daemon().wait_ready()
        try:
            function(daemon)
            print(f"ok    {name}")
        except Exception as error:  # noqa: BLE001 - a test runner reports whatever went wrong
            failed += 1
            print(f"FAIL  {name}: {type(error).__name__}: {error}")
            print("      daemon log:\n        " + daemon.read_log().strip().replace("\n", "\n        "))
        finally:
            daemon.cleanup()
    print(f"{len(tests) - failed} of {len(tests)} tests passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
