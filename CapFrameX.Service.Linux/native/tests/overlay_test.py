#!/usr/bin/env python3
"""Tests of the overlay half of capframex-daemon: plays the publisher (the CapFrameX service) and
overlay layers against the built binary.

    python3 overlay_test.py <path to capframex-daemon> [test name ...]

The layers read the daemon's shared memory the way the real one does: the block that came with the
welcome, mapped for reading, and the scenes as the sealed files they are.
"""
import fcntl
import mmap
import os
import signal
import socket
import struct
import sys
import time

import daemon_test
from daemon_test import HEADER, ME, PROCESS, CLIENT_HELLO, LAYER_HELLO, Client, Daemon, Layer

VERSION = 1
LAYER_WELCOME, SCENE = 0x381, 0x382
OVERLAY_LAYER_HELLO, SCENE_REQUEST, REPORT = 0x301, 0x302, 0x303
OVERLAY_CLIENT_HELLO, TARGET, OPTIONS, VALUES = 0x401, 0x402, 0x403, 0x404
SCENE_BEGIN, SCENE_DATA, SCENE_END = 0x405, 0x406, 0x407
CLIENT_WELCOME, OVERLAY_PROCESS, OVERLAY_PROCESS_GONE = 0x481, 0x482, 0x483

MAX_VALUES, MAX_REQUEST, MAX_SCENE = 61440, 65536, 65 * 1024 * 1024
VALUES_OFFSET, SLOTS_OFFSET, SLOT_SIZE, SLOTS, BLOCK_SIZE = 160, 61632, 64, 512, 94400
IDLE, SHOWN, HIDDEN = 0, 1, 2
OWNER_DIED = 0x40000000

STATE = struct.Struct("=IIIIQQQ6II")  # up to scene_size
REPORT_BODY = struct.Struct("=IIIIQ104s")
PROCESS_BODY = struct.Struct("=iiII" + "IIIIQ104s")
F_ADD_SEALS, F_GET_SEALS = 1033, 1034
SEAL_SEAL, SEAL_SHRINK, SEAL_GROW, SEAL_WRITE = 1, 2, 4, 8


class OverlayLayer(Layer):
    """An overlay layer: says hello, maps the block, asks for scenes."""

    def __init__(self, daemon, version=VERSION, pid=ME):
        super().__init__(daemon, hello=False)
        self.block = None
        self.fds = []
        self.send(OVERLAY_LAYER_HELLO, struct.pack("=IIiI", version, 7, pid, 64))
        kind, payload, fds = self.receive_with_descriptors()
        assert kind == LAYER_WELCOME, hex(kind)
        self.version, self.accepted, self.daemon_version, self.slot = struct.unpack("=IIII", payload)
        if self.accepted:
            assert len(fds) == 1, fds
            self.block_fd = fds[0]
            assert os.fstat(self.block_fd).st_size == BLOCK_SIZE
            self.block = mmap.mmap(self.block_fd, BLOCK_SIZE, mmap.MAP_SHARED, mmap.PROT_READ)
            self.idle = self.word()
        else:
            assert not fds

    def receive_with_descriptors(self, timeout=2.0):
        self.sock.settimeout(timeout)
        data, fds, _, _ = socket.recv_fds(self.sock, 65536, 4)
        if not data:
            raise EOFError
        self.fds += fds
        kind, size, _ = HEADER.unpack_from(data)
        assert size == len(data) - HEADER.size
        return kind, data[HEADER.size:], fds

    def word(self):
        """(state, owner) of the layer's slot: the eight bytes a present compares."""
        return struct.unpack_from("=II", self.block, SLOTS_OFFSET + self.slot * SLOT_SIZE)

    def wait_state(self, state, timeout=2.0):
        deadline = time.monotonic() + timeout
        while self.word()[0] != state:
            assert time.monotonic() < deadline, f"the slot says {self.word()}, expected {state}"
            time.sleep(0.002)

    def state(self):
        """The overlay state, read between two equal even sequences."""
        for _ in range(1000):
            values = STATE.unpack_from(self.block)
            if values[2] % 2 == 0:
                text = bytes(self.block[VALUES_OFFSET:VALUES_OFFSET + values[3]])
                if STATE.unpack_from(self.block)[2] == values[2]:
                    names = ("magic version sequence values_size scene_revision values_revision written_ns "
                             "zoom anchor margin_x margin_y flags reserved scene_size").split()
                    result = dict(zip(names, values))
                    result["values"] = text
                    return result
            time.sleep(0.001)
        raise AssertionError("the block never came to rest")

    def wait_for(self, name, value, timeout=2.0):
        deadline = time.monotonic() + timeout
        while self.state()[name] != value:
            assert time.monotonic() < deadline, f"{name} is {self.state()[name]}, expected {value}"
            time.sleep(0.002)

    def request_scene(self, revision):
        self.send(SCENE_REQUEST, struct.pack("=QII", revision, 0, 0))
        kind, payload, fds = self.receive_with_descriptors()
        assert kind == SCENE, hex(kind)
        revision, size, _ = struct.unpack("=QII", payload)
        return revision, size, fds[0] if fds else None

    def report(self, state, revision=0, width=0, height=0, detail=b""):
        self.send(REPORT, REPORT_BODY.pack(state, width, height, 0, revision, detail))

    def close(self):
        if self.block is not None:
            self.block.close()
        for fd in self.fds:
            os.close(fd)
        super().close()


class Publisher(Client):
    """The client that publishes the overlay: the CapFrameX service."""

    def __init__(self, daemon, version=VERSION):
        super().__init__(daemon, hello=False)
        self.send(OVERLAY_CLIENT_HELLO, struct.pack("=II", version, 0))
        self.version, self.accepted, self.daemon_version, _ = struct.unpack("=IIII", self.expect(CLIENT_WELCOME))

    def target(self, pid, visible=True):
        self.send(TARGET, struct.pack("=iI", pid, 1 if visible else 0))

    def options(self, zoom=100, anchor=0, x=30, y=30, flags=0):
        self.send(OPTIONS, struct.pack("=IIIIII", zoom, anchor, x, y, flags, 0))

    def values(self, revision, text):
        self.send(VALUES, struct.pack("=Q", revision) + text)

    def scene(self, revision, data, announced=None, chunk=MAX_REQUEST, end=True):
        self.send(SCENE_BEGIN, struct.pack("=QII", revision, len(data) if announced is None else announced, 0))
        for offset in range(0, len(data), chunk):
            self.send(SCENE_DATA, data[offset:offset + chunk])
        if end:
            self.send(SCENE_END, struct.pack("=Q", revision))

    def expect_overlay_process(self, timeout=2.0):
        values = PROCESS_BODY.unpack(self.expect(OVERLAY_PROCESS, timeout))
        names = "pid layer_pid layer_version pointer_bits state width height reserved scene_revision detail".split()
        result = dict(zip(names, values))
        result["detail"] = result["detail"].split(b"\0")[0].decode()
        return result


# ---- tests ---------------------------------------------------------------------------------------


def test_the_welcome_brings_a_block_that_can_only_be_read(daemon):
    layer = OverlayLayer(daemon)
    assert (layer.version, layer.accepted, layer.daemon_version) == (VERSION, 1, 3)
    state = layer.state()
    assert (state["magic"], state["version"]) == (0x31425843, VERSION)
    assert (state["scene_revision"], state["values_revision"], state["zoom"], state["margin_x"]) == (0, 0, 100, 30)
    assert layer.word() == (IDLE, daemon.process.pid), layer.word()
    try:
        mmap.mmap(layer.block_fd, BLOCK_SIZE, mmap.MAP_SHARED, mmap.PROT_READ | mmap.PROT_WRITE)
        raise AssertionError("a layer could write to the block")
    except PermissionError:
        pass
    assert fcntl.fcntl(layer.block_fd, F_GET_SEALS) & (SEAL_SHRINK | SEAL_GROW) == SEAL_SHRINK | SEAL_GROW
    layer.close()


def test_only_the_target_is_shown(daemon):
    layer, publisher = OverlayLayer(daemon), Publisher(daemon)
    assert publisher.accepted == 1
    publisher.target(ME + 1)
    publisher.options(zoom=120)
    layer.wait_for("zoom", 120)
    assert layer.word() == layer.idle, "another process' overlay reached this one"
    publisher.target(ME)
    layer.wait_state(SHOWN)
    publisher.target(ME, visible=False)
    layer.wait_state(HIDDEN)
    publisher.target(0)
    layer.wait_state(IDLE)
    assert layer.word() == layer.idle
    assert layer.receive(0.2) is None, "a selection sent the layer a message"
    layer.close()


def test_a_target_may_come_before_its_process(daemon):
    publisher = Publisher(daemon)
    publisher.target(ME)
    publisher.values(5, b'{"fps":60}')
    publisher.expect_nothing(0.1)
    layer = OverlayLayer(daemon)
    layer.wait_state(SHOWN)
    assert layer.state()["values"] == b'{"fps":60}' and layer.state()["values_revision"] == 5
    layer.close()


def test_options_and_values_are_the_latest(daemon):
    layer, publisher = OverlayLayer(daemon), Publisher(daemon)
    publisher.options(zoom=150, anchor=3, x=12, y=34, flags=1)
    for revision in range(1, 200):
        publisher.values(revision, b'{"gpuTemp":%d}' % revision)
    layer.wait_for("values_revision", 199)
    state = layer.state()
    assert state["values"] == b'{"gpuTemp":199}'
    assert (state["zoom"], state["anchor"], state["margin_x"], state["margin_y"], state["flags"]) == (150, 3, 12, 34, 1)
    assert 0 <= time.monotonic_ns() - state["written_ns"] < 2_000_000_000
    publisher.values(200, b"x" * MAX_VALUES)
    layer.wait_for("values_revision", 200)
    assert layer.state()["values"] == b"x" * MAX_VALUES
    layer.close()


def test_a_reader_never_sees_half_an_update(daemon):
    layer, publisher = OverlayLayer(daemon), Publisher(daemon)
    blocks = [bytes([65 + n % 26]) * (20000 + n % 7 * 3000) for n in range(400)]
    for revision, block in enumerate(blocks, 1):
        publisher.values(revision, block)
        state = layer.state()
        if state["values_revision"]:
            assert state["values"] == blocks[state["values_revision"] - 1], "a torn read passed the sequence"
    layer.close()


def test_a_scene_arrives_complete_and_sealed(daemon):
    publisher, layer = Publisher(daemon), OverlayLayer(daemon)
    publisher.expect_overlay_process()
    scene = os.urandom(5 * 1024 * 1024 + 17)
    publisher.scene(1, scene)
    layer.wait_for("scene_revision", 1)
    assert layer.state()["scene_size"] == len(scene)
    revision, size, fd = layer.request_scene(1)
    assert (revision, size, os.fstat(fd).st_size) == (1, len(scene), len(scene))
    assert os.pread(fd, len(scene), 0) == scene
    everything = SEAL_SEAL | SEAL_SHRINK | SEAL_GROW | SEAL_WRITE
    assert fcntl.fcntl(fd, F_GET_SEALS) & everything == everything
    # The next scene leaves what a layer holds of this one alone.
    publisher.scene(2, b"B" * 40)
    layer.wait_for("scene_revision", 2)
    assert os.pread(fd, 100, 1000) == scene[1000:1100]
    revision, size, fd = layer.request_scene(1)
    assert (revision, size, os.pread(fd, 100, 0)) == (2, 40, b"B" * 40), "an old request gets the current scene"
    publisher.send(SCENE_BEGIN, struct.pack("=QII", 0, 0, 0))
    layer.wait_for("scene_revision", 0)
    assert layer.request_scene(2) == (0, 0, None)
    layer.close()


def test_a_scene_on_its_way_is_nobodys_business(daemon):
    publisher, layer = Publisher(daemon), OverlayLayer(daemon)
    publisher.scene(1, b"A" * 100)
    layer.wait_for("scene_revision", 1)
    publisher.scene(2, b"B" * 100, announced=200, end=False)
    publisher.values(1, b"{}")
    layer.wait_for("values_revision", 1)
    assert layer.state()["scene_revision"] == 1
    publisher.scene(3, b"C" * 100)  # the second one is given up
    layer.wait_for("scene_revision", 3)
    layer.close()


def test_the_publisher_leaving_ends_the_overlay(daemon):
    layer, publisher = OverlayLayer(daemon), Publisher(daemon)
    publisher.target(ME)
    publisher.options(zoom=200)
    publisher.scene(4, b"A" * 64)
    publisher.values(9, b"{}")
    layer.wait_for("values_revision", 9)
    layer.wait_state(SHOWN)
    publisher.close()
    layer.wait_state(IDLE)
    layer.wait_for("values_revision", 0)
    state = layer.state()
    assert (state["scene_revision"], state["values_revision"], state["values_size"], state["zoom"]) == (0, 0, 0, 100)
    layer.close()


def test_the_newest_publisher_replaces_the_other(daemon):
    layer, first = OverlayLayer(daemon), Publisher(daemon)
    first.target(ME)
    layer.wait_state(SHOWN)
    second = Publisher(daemon)
    assert second.accepted == 1
    second.expect_overlay_process()
    first.expect_closed()
    layer.wait_state(IDLE)
    second.target(ME)
    layer.wait_state(SHOWN)
    layer.close()


def test_the_publisher_learns_what_the_layers_do(daemon):
    early = OverlayLayer(daemon)
    publisher = Publisher(daemon)
    process = publisher.expect_overlay_process()
    assert (process["pid"], process["layer_pid"], process["layer_version"], process["pointer_bits"]) == (ME, ME, 7, 64)
    assert process["state"] == 0
    early.report(1, revision=3, width=1920, height=1080)
    process = publisher.expect_overlay_process()
    assert (process["state"], process["scene_revision"], process["width"], process["height"]) == (1, 3, 1920, 1080)
    early.report(3, revision=4, detail=b"no such widget" + b"x" * 90)
    process = publisher.expect_overlay_process()
    assert process["state"] == 3 and process["detail"].startswith("no such widget") and len(process["detail"]) == 103
    early.close()
    assert struct.unpack_from("=i", publisher.expect(OVERLAY_PROCESS_GONE))[0] == ME


def test_a_process_that_connects_again_has_one_slot(daemon):
    publisher = Publisher(daemon)
    publisher.target(ME)
    layers = []
    for _ in range(SLOTS + 50):  # more than there are slots
        layers.append(OverlayLayer(daemon))
        assert layers[-1].accepted == 1
        publisher.expect_overlay_process()
        if len(layers) > 1:
            layers.pop(0).close()
    layers[0].wait_state(SHOWN)
    publisher.expect_nothing(0.2)  # nobody was told that the process is gone
    layers[0].close()


def test_a_killed_daemon_marks_the_slots(daemon):
    layer, publisher = OverlayLayer(daemon), Publisher(daemon)
    publisher.target(ME)
    layer.wait_state(SHOWN)
    daemon.stop(signal.SIGKILL)
    state, owner = layer.word()
    assert owner & OWNER_DIED, f"the slot says {state}, {owner:#x}"
    layer.close()


def test_a_stopped_daemon_marks_the_slots(daemon):
    layer = OverlayLayer(daemon)
    assert daemon.stop() == 0
    assert layer.word()[1] & OWNER_DIED
    layer.close()


def test_other_versions_are_turned_away(daemon):
    layer = OverlayLayer(daemon, version=VERSION + 1)
    assert (layer.version, layer.accepted) == (VERSION, 0)
    layer.expect_closed()
    publisher = Publisher(daemon, version=VERSION + 1)
    assert (publisher.version, publisher.accepted) == (VERSION, 0)
    publisher.expect_closed()


def test_what_breaks_the_protocol_ends_the_connection(daemon):
    cases = {
        "a zoom of 1000 %": lambda p: p.options(zoom=1000),
        "an anchor that is none": lambda p: p.options(anchor=9),
        "a margin of 100000": lambda p: p.options(x=100000),
        "options cut short": lambda p: p.send(OPTIONS, b"\0" * 8),
        "a target cut short": lambda p: p.send(TARGET, b"\0" * 4),
        "too many values": lambda p: p.values(1, b"x" * (MAX_VALUES + 1)),
        "values without a revision": lambda p: p.send(VALUES, b"\0"),
        "a scene of 65 MiB and a byte": lambda p: p.scene(1, b"", announced=MAX_SCENE + 1, end=False),
        "a scene without a header": lambda p: p.scene(1, b"", announced=8, end=False),
        "more data than announced": lambda p: p.scene(1, b"x" * 101, announced=100, end=False),
        "less data than announced": lambda p: p.scene(1, b"x" * 99, announced=100),
        "data without a scene": lambda p: p.send(SCENE_DATA, b"x"),
        "an end without a scene": lambda p: p.send(SCENE_END, b"\0" * 8),
        "a message beyond the bound": lambda p: p.sock.sendall(HEADER.pack(VALUES, MAX_REQUEST + 1, 0)),
    }
    layer = OverlayLayer(daemon)
    for name, broken in cases.items():
        publisher = Publisher(daemon)
        publisher.target(ME)
        layer.wait_state(SHOWN)
        broken(publisher)
        try:
            publisher.expect_closed()
        except AssertionError:
            raise AssertionError(f"{name} was accepted")
        layer.wait_state(IDLE)
    layer.close()


def test_the_roles_do_not_mix(daemon):
    # A capture layer cannot turn into an overlay layer, nor a capture client into the publisher.
    layer = Layer(daemon)
    layer.send(OVERLAY_LAYER_HELLO, struct.pack("=IIiI", VERSION, 7, ME, 64))
    layer.expect_closed()
    client = Client(daemon)
    client.send(OVERLAY_CLIENT_HELLO, struct.pack("=II", VERSION, 0))
    client.expect_closed()
    # What an overlay layer says in the capture protocol is not heard.
    capture, overlay = Client(daemon), OverlayLayer(daemon)
    overlay.send(LAYER_HELLO, b"\0" * 224)
    overlay.swapchain(1, 1, 800, 600)
    capture.expect_nothing()
    publisher = Publisher(daemon)
    publisher.expect_overlay_process()
    publisher.send(CLIENT_HELLO, struct.pack("=II", 2, 0))
    publisher.expect_nothing()
    overlay.close()


def test_capture_and_overlay_of_one_process_live_side_by_side(daemon):
    """Frames stream while a scene of 20 MiB goes through the same daemon."""
    client, publisher = Client(daemon), Publisher(daemon)
    capture, overlay = Layer(daemon), OverlayLayer(daemon)
    assert client.expect_process()["pid"] == ME
    client.subscribe()
    capture.expect_stream(True)
    publisher.target(ME)
    publisher.sock.setblocking(True)
    for n in range(20):
        publisher.scene(n + 1, bytes([n]) * (1024 * 1024))
        capture.frames(n * 50 + 1, 50)
    received = 0
    while received < 1000:
        payload = client.expect(daemon_test.FRAMES)
        pid, count, dropped, _ = struct.unpack_from("=iIII", payload)
        assert (pid, dropped) == (ME, 0)
        received += count
    assert received == 1000
    overlay.wait_for("scene_revision", 20)
    overlay.wait_state(SHOWN)
    overlay.close()
    publisher.expect_overlay_process()
    publisher.expect(OVERLAY_PROCESS_GONE)
    client.expect_nothing()  # the capture layer of the process is still there
    capture.close()


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    daemon_test.DAEMON = os.path.abspath(sys.argv[1])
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
