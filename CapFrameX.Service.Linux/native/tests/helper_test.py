#!/usr/bin/env python3
"""Tests of the telemetry helper: plays clients against cfx-helper-test, the helper built with
counters and sysfs from files.

    python3 helper_test.py <path to cfx-helper-test> [test name ...]

Every test builds a machine of its own in a temporary directory - the sysfs files of perf's PMUs
and made-up counters (helper/fake_counters.c) - and starts a helper on it, so nothing here needs a
capability or touches the hardware.
"""
import os
import shutil
import socket
import struct
import subprocess
import sys
import tempfile
import time

PROTOCOL = 1
MAGIC = 0x50484643

HELLO, SUBSCRIBE, UNSUBSCRIBE = 0x01, 0x02, 0x03
CATALOG, VALUES = 0x81, 0x82
POWER, SHARE, FREQUENCY = 1, 2, 3
RAPL, I915, XE = 1, 2, 3
OK, PENDING, UNAVAILABLE = 0, 1, 2

HEADER = struct.Struct("<II")
HELLO_MESSAGE = struct.Struct("<II")
CATALOG_HEADER = struct.Struct("<8I")
VALUE_INFO = struct.Struct("<IIIiiI8x32s64s")
SUBSCRIBE_HEADER = struct.Struct("<II")
VALUES_HEADER = struct.Struct("<QQIIII")
READING = struct.Struct("<qII")

assert (HEADER.size, CATALOG_HEADER.size, VALUE_INFO.size, VALUES_HEADER.size, READING.size) == (8, 32, 128, 32, 16)

HELPER = None
RAPL_JOULES = 2.3283064365386962890625e-10


class Machine:
    """sysfs as the helper reads it, and the counters behind its events."""

    def __init__(self):
        self.root = tempfile.mkdtemp(prefix="cfx-helper-test-")

    def write(self, path, text):
        full = os.path.join(self.root, path.lstrip("/"))
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w") as handle:
            handle.write(text + "\n")

    def counter(self, pmu_type, config, rate, cpu=0, base=1000):
        self.write(f"/fake-counters/{pmu_type}-{config:x}-{cpu}", f"{base} {rate}")

    def failing_counter(self, pmu_type, config, cpu=0):
        self.write(f"/fake-counters/{pmu_type}-{config:x}-{cpu}", "fail")

    def laptop(self):
        """The test machine of the plan: RAPL with four domains, the UHD 770 on i915, and a card on xe."""
        power = "/sys/bus/event_source/devices/power"
        self.write(f"{power}/type", "30")
        self.write(f"{power}/cpumask", "0")
        self.write(f"{power}/format/event", "config:0-7")
        for name, event in (("energy-cores", 1), ("energy-pkg", 2), ("energy-gpu", 4), ("energy-psys", 5)):
            self.write(f"{power}/events/{name}", f"event=0x{event:02x}")
            self.write(f"{power}/events/{name}.scale", "2.3283064365386962890625e-10")
            self.write(f"{power}/events/{name}.unit", "Joules")
        self.write("/sys/devices/system/cpu/cpu0/topology/physical_package_id", "0")

        i915 = "/sys/bus/event_source/devices/i915"
        self.write(f"{i915}/type", "27")
        self.write(f"{i915}/cpumask", "0")
        self.write(f"{i915}/format/i915_eventid", "config:0-20")
        for name, config, unit in (("rcs0-busy", 0x0, "ns"), ("rcs0-wait", 0x1, "ns"), ("vcs0-busy", 0x200000, "ns"),
                                   ("actual-frequency", 0x100000, "M"), ("rc6-residency", 0x100003, "ns"),
                                   ("interrupts", 0x100002, None)):
            self.write(f"{i915}/events/{name}", f"config=0x{config:x}")
            if unit:
                self.write(f"{i915}/events/{name}.unit", unit)
        os.makedirs(os.path.join(self.root, "sys/bus/pci/drivers/i915/0000:00:02.0"))

        xe = "/sys/bus/event_source/devices/xe_0000_03_00.0"
        self.write(f"{xe}/type", "40")
        self.write(f"{xe}/cpumask", "0")
        for term, bits in (("gt", "60-63"), ("engine_class", "20-27"), ("engine_instance", "12-19"), ("event", "0-11")):
            self.write(f"{xe}/format/{term}", f"config:{bits}")
        self.write(f"{xe}/events/gt-c6-residency", "event=0x01")
        self.write(f"{xe}/events/gt-c6-residency.unit", "ms")
        self.write(f"{xe}/events/engine-active-ticks", "event=0x02")
        self.write(f"{xe}/events/engine-total-ticks", "event=0x03")

        # Other PMUs the helper has no business with.
        self.write("/sys/bus/event_source/devices/cpu_core/type", "4")
        self.write("/sys/bus/event_source/devices/nvidia_smmu/type", "50")

        self.counter(30, 0x02, 18.523 / RAPL_JOULES)   # 18.52 W
        self.counter(30, 0x01, 12.904 / RAPL_JOULES)   # 12.90 W
        self.failing_counter(30, 0x04)
        self.counter(30, 0x05, 23.06 / RAPL_JOULES)
        self.counter(27, 0x0, 0.731e9)                  # 73.1 % busy
        self.counter(27, 0x200000, 0.0)
        self.counter(27, 0x100000, 1349)                # 1349 MHz
        self.counter(27, 0x100003, 0.25e9)
        self.counter(40, 0x2, 600e6)                    # rcs0: 600 of 1000 ticks
        self.counter(40, 0x3, 1000e6)
        self.counter(40, 0x1, 900)                      # 900 ms of C6 per second
        return self

    def ryzen(self):
        """The second test PC's processor as kernel 7.3.9 shows it, a Ryzen 7 9800X3D (8 cores, 16
        threads): perf's power PMU with energy-pkg alone on cpu0, and beside it the power_core PMU
        with one energy-core counter per core on its first thread, which the helper has no use for."""
        power = "/sys/bus/event_source/devices/power"
        self.write(f"{power}/type", "14")
        self.write(f"{power}/cpumask", "0")
        self.write(f"{power}/format/event", "config:0-7")
        self.write(f"{power}/events/energy-pkg", "event=0x02")
        self.write(f"{power}/events/energy-pkg.scale", "2.3283064365386962890625e-10")
        self.write(f"{power}/events/energy-pkg.unit", "Joules")
        core = "/sys/bus/event_source/devices/power_core"
        self.write(f"{core}/type", "15")
        self.write(f"{core}/cpumask", "0-7")
        self.write(f"{core}/format/event", "config:0-7")
        self.write(f"{core}/events/energy-core", "event=0x01")
        self.write(f"{core}/events/energy-core.scale", "2.3283064365386962890625e-10")
        self.write(f"{core}/events/energy-core.unit", "Joules")
        for cpu in range(16):
            self.write(f"/sys/devices/system/cpu/cpu{cpu}/topology/physical_package_id", "0")
        self.counter(14, 0x02, 31.982 / RAPL_JOULES)   # 31.98 W
        for cpu in range(8):
            self.counter(15, 0x01, 0.8 / RAPL_JOULES, cpu=cpu)
        return self

    def alder_lake(self):
        """The test laptop's processor for the low-level helper: two P-cores with two threads, one
        E-core whose VID reads 0, a package on cpu0; its registers and the ring clock's file."""
        for cpu, core in ((0, 0), (1, 0), (2, 4), (3, 16)):
            self.write(f"/sys/devices/system/cpu/cpu{cpu}/topology/core_id", str(core))
            self.write(f"/sys/devices/system/cpu/cpu{cpu}/topology/physical_package_id", "0")
            self.write(f"/fake-registers/cpu{cpu}", "1")
        self.write("/sys/devices/system/cpu/cpu4/online", "0")   # offline: no topology
        self.write("/sys/devices/system/cpu/intel_uncore_frequency/package_00_die_00/current_freq_khz", "3400000")
        vid = lambda volts: round(volts * 8192) << 32
        self.write("/fake-registers/0-198", hex(vid(1.024) | 0x2400))
        self.write("/fake-registers/2-198", hex(vid(0.9) | 0x1e00))
        self.write("/fake-registers/3-198", hex(0x1e00))       # no VID
        self.write("/fake-registers/0-ce", hex(25 << 8))
        self.write("/fake-registers/0-64f", hex((1 << 11) | (1 << 12) | (1 << 27)))  # PL2, max turbo; a log bit
        self.write("/fake-registers/tsc", "1000 2.5e9")
        return self

    def ryzen_registers(self):
        """An AMD processor for the low-level helper: four cores, the second threads after the first of
        all cores. The upper half of the register and the fields beside the VID as on the second test PC."""
        for cpu in range(8):
            self.write(f"/sys/devices/system/cpu/cpu{cpu}/topology/core_id", str(cpu % 4))
            self.write(f"/sys/devices/system/cpu/cpu{cpu}/topology/physical_package_id", "0")
            self.write(f"/fake-registers/cpu{cpu}", "1")
        for cpu, vid in enumerate((31, 201, 250, 0)):
            self.write(f"/fake-registers/{cpu}-c0010293", hex(0x40 << 32 | 1 << 22 | vid << 14 | 0x3AC))
        return self

    def cleanup(self):
        shutil.rmtree(self.root, ignore_errors=True)


class Helper:
    def __init__(self, machine, uid=None, idle_exit_ms=10000, lowlevel=None):
        self.machine = machine
        self.socket_path = os.path.join(machine.root, "helper.sock")
        self.log = open(os.path.join(machine.root, "helper.log"), "ab")
        self.process = subprocess.Popen(
            [HELPER, "--uid", str(os.getuid() if uid is None else uid), "--socket", self.socket_path, "--debug",
             "--root", machine.root, "--fake-counters", "--idle-exit-ms", str(idle_exit_ms)]
            + ([] if lowlevel is None else ["--lowlevel", "--fake-registers", "--cpu", lowlevel]),
            stderr=self.log)
        deadline = time.monotonic() + 3
        while not os.path.exists(self.socket_path):
            if self.process.poll() is not None or time.monotonic() > deadline:
                raise AssertionError("the helper did not come up: " + self.read_log())
            time.sleep(0.01)

    def read_log(self):
        if not self.log.closed:
            self.log.flush()
        with open(self.log.name, "rb") as log:
            return log.read().decode(errors="replace")

    def stop(self):
        if self.process.poll() is None:
            self.process.terminate()
        code = self.process.wait(3)
        self.log.close()
        return code

    def cleanup(self):
        if self.process.poll() is None:
            self.process.kill()
            self.process.wait()
        if not self.log.closed:
            self.log.close()


class Client:
    def __init__(self, helper):
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
        self.sock.connect(helper.socket_path)

    def send(self, kind, payload=b"", size=None):
        self.sock.send(HEADER.pack(kind, len(payload) if size is None else size) + payload)

    def greet(self):
        """Says hello to a helper that may have turned this client away already, which closes the connection under the message."""
        try:
            self.send(HELLO, HELLO_MESSAGE.pack(MAGIC, PROTOCOL))
        except (BrokenPipeError, ConnectionResetError):
            pass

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
        kind, size = HEADER.unpack_from(data)
        assert size == len(data) - HEADER.size, "a message whose header does not fit it"
        return kind, data[HEADER.size:]

    def is_closed(self, timeout=2.0):
        """Whether the helper closes the connection within timeout; whatever it sends meanwhile is passed over."""
        deadline = time.monotonic() + timeout
        try:
            while time.monotonic() < deadline:
                if self.receive(max(deadline - time.monotonic(), 0.01)) is None:
                    return False
            return False
        except EOFError:
            return True

    def hello(self, version=PROTOCOL, magic=MAGIC):
        self.send(HELLO, HELLO_MESSAGE.pack(magic, version))
        return self.catalog()

    def catalog(self):
        values, total, accepted = [], None, None
        while total is None or len(values) < total:
            message = self.receive()
            assert message is not None, "no catalogue"
            kind, payload = message
            assert kind == CATALOG, f"expected a catalogue, got {kind:#x}"
            magic, version, accepted, access, total, first, count, _ = CATALOG_HEADER.unpack_from(payload)
            assert magic == MAGIC and version == PROTOCOL
            assert first == len(values)
            assert len(payload) == CATALOG_HEADER.size + count * VALUE_INFO.size
            for i in range(count):
                id_, kind_, source, package, cpu, interval, device, name = VALUE_INFO.unpack_from(
                    payload, CATALOG_HEADER.size + i * VALUE_INFO.size)
                values.append({"id": id_, "kind": kind_, "source": source, "package": package, "cpu": cpu,
                               "interval": interval, "device": device.rstrip(b"\0").decode(),
                               "name": name.rstrip(b"\0").decode()})
            if not accepted:
                break
        return {"accepted": accepted, "values": values}

    def subscribe(self, interval_ms, ids):
        self.send(SUBSCRIBE, SUBSCRIBE_HEADER.pack(interval_ms, len(ids)) + b"".join(struct.pack("<I", i) for i in ids))

    def values(self, timeout=2.0):
        message = self.receive(timeout)
        assert message is not None, "no values"
        kind, payload = message
        assert kind == VALUES, f"expected values, got {kind:#x}"
        time_ns, interval_ns, sequence, count, interval_ms, _ = VALUES_HEADER.unpack_from(payload)
        assert len(payload) == VALUES_HEADER.size + count * READING.size
        readings = {}
        for i in range(count):
            value, id_, status = READING.unpack_from(payload, VALUES_HEADER.size + i * READING.size)
            readings[id_] = (status, value)
        return {"time": time_ns, "interval": interval_ns, "sequence": sequence, "interval_ms": interval_ms,
                "readings": readings}

    def close(self):
        self.sock.close()


def by_name(catalog, name, device=None):
    found = [v for v in catalog["values"] if v["name"] == name and (device is None or v["device"] == device)]
    assert len(found) == 1, f"{name} {device}: {found}"
    return found[0]["id"]


def run(machine_factory=Machine.laptop, **helper_options):
    def decorate(test):
        def wrapper():
            machine = machine_factory(Machine())
            helper = Helper(machine, **helper_options)
            try:
                test(helper)
            except BaseException:
                sys.stderr.write("--- helper log\n" + helper.read_log())
                raise
            finally:
                helper.cleanup()
                machine.cleanup()
        wrapper.__name__ = test.__name__
        return wrapper
    return decorate


# ---- the catalogue ----------------------------------------------------------------------------

@run()
def test_catalog_lists_rapl_and_the_gpus_engines_and_nothing_else(helper):
    catalog = Client(helper).hello()
    assert catalog["accepted"] == 1
    names = [(v["source"], v["device"], v["name"]) for v in catalog["values"]]
    assert names == [
        (RAPL, "", "energy-pkg"), (RAPL, "", "energy-cores"), (RAPL, "", "energy-gpu"), (RAPL, "", "energy-psys"),
        (I915, "0000:00:02.0", "actual-frequency"), (I915, "0000:00:02.0", "rc6-residency"),
        (I915, "0000:00:02.0", "rcs0-busy"), (I915, "0000:00:02.0", "vcs0-busy"),
        (XE, "0000:03:00.0", "rcs0-busy"), (XE, "0000:03:00.0", "bcs0-busy"), (XE, "0000:03:00.0", "vcs0-busy"),
        (XE, "0000:03:00.0", "vecs0-busy"), (XE, "0000:03:00.0", "ccs0-busy"), (XE, "0000:03:00.0", "rc6-residency"),
    ], names
    assert [v["id"] for v in catalog["values"]] == list(range(len(names)))
    kinds = {v["name"]: v["kind"] for v in catalog["values"] if v["source"] != XE}
    assert kinds["energy-pkg"] == POWER and kinds["rcs0-busy"] == SHARE and kinds["actual-frequency"] == FREQUENCY
    assert all(v["package"] == 0 for v in catalog["values"] if v["source"] == RAPL)
    assert all(v["package"] == -1 and v["cpu"] == -1 for v in catalog["values"] if v["source"] != RAPL)
    assert all(v["interval"] == 100 for v in catalog["values"])


@run(machine_factory=Machine.ryzen)
def test_on_a_ryzen_the_package_is_the_one_value_and_the_cores_counters_are_not_opened(helper):
    client = Client(helper)
    catalog = client.hello()
    assert [(v["source"], v["package"], v["name"]) for v in catalog["values"]] == [(RAPL, 0, "energy-pkg")], catalog
    client.subscribe(250, [0])
    assert client.values()["readings"][0][0] == PENDING
    status, value = client.values()["readings"][0]
    assert status == OK and abs(value - 3198) <= 1, (status, value)
    log = helper.read_log()
    assert log.count("counter open") == 1, log


@run(machine_factory=lambda machine: machine)
def test_a_machine_without_the_pmus_has_an_empty_catalogue(helper):
    catalog = Client(helper).hello()
    assert catalog["accepted"] == 1 and catalog["values"] == []


@run()
def test_nothing_is_opened_before_a_subscription_and_everything_is_closed_after_it(helper):
    client = Client(helper)
    catalog = client.hello()
    time.sleep(0.3)
    assert "counter open" not in helper.read_log()

    package = by_name(catalog, "energy-pkg")
    render = by_name(catalog, "rcs0-busy", "0000:00:02.0")
    client.subscribe(100, [package, render])
    client.values()
    log = helper.read_log()
    assert log.count("counter open") == 2, log

    client.send(UNSUBSCRIBE)
    time.sleep(0.3)
    log = helper.read_log()
    assert log.count("counter close") == 2, log

    # A connection that closes closes its counters too.
    client.subscribe(100, [package])
    client.values()
    client.close()
    time.sleep(0.3)
    log = helper.read_log()
    assert log.count("counter open") == 3 and log.count("counter close") == 3, log


# ---- slowly, and no raw counters --------------------------------------------------------------

@run()
def test_a_subscription_at_10_ms_is_answered_at_100_ms_on_the_grid(helper):
    client = Client(helper)
    catalog = client.hello()
    client.subscribe(10, [by_name(catalog, "energy-pkg")])
    first = client.values()
    messages = [first]
    end = time.monotonic() + 1.0
    while time.monotonic() < end:
        messages.append(client.values())
    assert all(m["interval_ms"] == 100 for m in messages)
    assert 9 <= len(messages) <= 13, len(messages)
    gaps = [(b["time"] - a["time"]) / 1e6 for a, b in zip(messages, messages[1:])]
    assert all(80 <= gap <= 120 for gap in gaps), gaps
    # The moments are the helper's: grid points of CLOCK_MONOTONIC, whenever the client asked.
    assert all(m["time"] % 100_000_000 < 20_000_000 for m in messages), [m["time"] % 100_000_000 for m in messages]
    assert [m["sequence"] for m in messages] == list(range(len(messages)))


@run()
def test_values_are_averages_in_the_units_of_their_kinds(helper):
    client = Client(helper)
    catalog = client.hello()
    ids = {name: by_name(catalog, name, device) for name, device in (
        ("energy-pkg", None), ("energy-cores", None), ("energy-psys", None), ("rcs0-busy", "0000:00:02.0"),
        ("actual-frequency", None), ("rc6-residency", "0000:00:02.0"), ("vcs0-busy", "0000:00:02.0"))}
    xe_render = by_name(catalog, "rcs0-busy", "0000:03:00.0")
    xe_c6 = by_name(catalog, "rc6-residency", "0000:03:00.0")
    client.subscribe(250, list(ids.values()) + [xe_render, xe_c6])

    first = client.values()
    assert first["interval"] == 0
    assert all(status == PENDING for status, _ in first["readings"].values()), first

    second = client.values()
    assert abs(second["interval"] - 250_000_000) < 30_000_000, second["interval"]
    readings = second["readings"]
    # A fake counter counts whole units, as the real ones do: over 250 ms the frequency (MHz times
    # seconds) and C6 (milliseconds) move in steps of 4 MHz and 0.4 %, the others far finer.
    expected = {"energy-pkg": (1852, 1), "energy-cores": (1290, 1), "energy-psys": (2306, 1), "rcs0-busy": (731, 1),
                "actual-frequency": (1349, 5), "rc6-residency": (250, 1), "vcs0-busy": (0, 0)}
    for name, (value, tolerance) in expected.items():
        status, actual = readings[ids[name]]
        assert status == OK and abs(actual - value) <= tolerance, (name, status, actual)
    assert readings[xe_render][0] == OK and abs(readings[xe_render][1] - 600) <= 1, readings[xe_render]
    assert readings[xe_c6][0] == OK and abs(readings[xe_c6][1] - 900) <= 5, readings[xe_c6]


@run()
def test_a_counter_that_cannot_be_opened_or_read_is_unavailable(helper):
    client = Client(helper)
    catalog = client.hello()
    gpu = by_name(catalog, "energy-gpu")              # its counter fails to read
    video = by_name(catalog, "vcs0-busy", "0000:03:00.0")  # its counter does not exist
    package = by_name(catalog, "energy-pkg")
    client.subscribe(100, [gpu, video, package])
    client.values()
    readings = client.values()["readings"]
    assert readings[gpu] == (UNAVAILABLE, 0) and readings[video] == (UNAVAILABLE, 0)
    assert readings[package][0] == OK


@run()
def test_a_value_that_stays_in_a_new_subscription_keeps_its_last_sample(helper):
    client = Client(helper)
    catalog = client.hello()
    package, cores = by_name(catalog, "energy-pkg"), by_name(catalog, "energy-cores")
    client.subscribe(100, [package])
    client.values()
    assert client.values()["readings"][package][0] == OK

    client.subscribe(100, [package, cores])
    message = client.values()
    assert message["readings"][package][0] == OK and message["readings"][cores][0] == PENDING, message
    assert client.values()["readings"][cores][0] == OK

    # Another interval is another grid: every value starts over.
    client.subscribe(200, [package, cores])
    message = client.values()
    while message["interval_ms"] != 200:
        message = client.values()
    assert all(status == PENDING for status, _ in message["readings"].values()), message


# ---- who may ask, and how ---------------------------------------------------------------------

@run(uid=os.getuid() + 1)
def test_a_client_of_another_user_is_turned_away(helper):
    client = Client(helper)
    client.greet()
    assert client.is_closed()
    assert "refused a client of uid" in helper.read_log()


@run()
def test_at_most_four_clients(helper):
    clients = [Client(helper) for _ in range(4)]
    for client in clients:
        assert client.hello()["accepted"] == 1
    fifth = Client(helper)
    fifth.greet()
    assert fifth.is_closed()

    clients[0].close()
    time.sleep(0.2)
    assert Client(helper).hello()["accepted"] == 1


@run()
def test_a_client_of_another_version_is_told_and_closed(helper):
    client = Client(helper)
    catalog = client.hello(version=PROTOCOL + 1)
    assert catalog["accepted"] == 0 and catalog["values"] == []
    assert client.is_closed()


@run()
def test_whatever_breaks_the_protocol_ends_the_connection(helper):
    def fresh(greet=True):
        client = Client(helper)
        if greet:
            client.hello()
        return client

    cases = {
        "an unknown type": lambda c: c.send(0x7f, b"\0" * 8),
        "a header that lies about the size": lambda c: c.send(UNSUBSCRIBE, b"", size=4),
        "a short message": lambda c: c.sock.send(b"\x01\x00"),
        "an unsubscription with a payload": lambda c: c.send(UNSUBSCRIBE, b"\0" * 4),
        "a second hello": lambda c: c.send(HELLO, HELLO_MESSAGE.pack(MAGIC, PROTOCOL)),
        "an id beyond the catalogue": lambda c: c.subscribe(100, [999]),
        "an id twice": lambda c: c.subscribe(100, [0, 0]),
        "a count that does not fit the size": lambda c: c.send(SUBSCRIBE, SUBSCRIBE_HEADER.pack(100, 3) + struct.pack("<I", 0)),
        "a count beyond the limit": lambda c: c.send(SUBSCRIBE, SUBSCRIBE_HEADER.pack(100, 513) + b"\0" * 4 * 513),
    }
    for name, break_it in cases.items():
        client = fresh()
        break_it(client)
        assert client.is_closed(), name

    for name, break_it in {
        "a subscription before the hello": lambda c: c.subscribe(100, [0]),
        "a hello without the magic": lambda c: c.send(HELLO, HELLO_MESSAGE.pack(0x12345678, PROTOCOL)),
    }.items():
        client = fresh(greet=False)
        break_it(client)
        assert client.is_closed(), name

    # The helper itself is still there for the next client.
    assert fresh(greet=False).hello()["accepted"] == 1


# ---- the low-level helper: registers --------------------------------------------------------

LIMITS = ["limit-prochot", "limit-thermal", "limit-residency-state", "limit-average-thermal", "limit-vr-thermal",
          "limit-vr-current", "limit-electrical", "limit-pl1", "limit-pl2", "limit-max-turbo", "limit-turbo-attenuation"]
REGISTER, KERNEL = 4, 5
VOLTAGE, FLAG = 4, 5


@run(machine_factory=Machine.alder_lake, lowlevel="GenuineIntel:6:151")
def test_the_low_level_catalogue_is_the_register_table_of_the_processor(helper):
    catalog = Client(helper).hello()
    names = [(v["source"], v["package"], v["cpu"], v["name"]) for v in catalog["values"]]
    assert names == [(REGISTER, 0, -1, "core-voltage"), (REGISTER, 0, -1, "bus-clock"), (KERNEL, 0, -1, "uncore-clock")] \
        + [(REGISTER, 0, -1, name) for name in LIMITS] \
        + [(REGISTER, 0, 0, "core-vid"), (REGISTER, 0, 2, "core-vid"), (REGISTER, 0, 3, "core-vid")], names
    assert all(v["interval"] == 1000 for v in catalog["values"])
    kinds = {v["name"]: v["kind"] for v in catalog["values"]}
    assert (kinds["core-voltage"], kinds["bus-clock"], kinds["uncore-clock"], kinds["limit-pl2"]) == (VOLTAGE, FREQUENCY, FREQUENCY, FLAG)


@run(machine_factory=Machine.alder_lake, lowlevel="GenuineIntel:6:151")
def test_registers_are_read_once_a_second_and_handed_out_decoded(helper):
    client = Client(helper)
    catalog = client.hello()
    ids = {(v["name"], v["cpu"]): v["id"] for v in catalog["values"]}
    time.sleep(0.2)
    assert "counter open" not in helper.read_log()

    client.subscribe(100, list(ids.values()))
    first = client.values(3)
    second = client.values(3)
    assert first["interval_ms"] == 1000 and 900 <= (second["time"] - first["time"]) / 1e6 <= 1100, (first, second)

    # Instantaneous values are there at once; the bus clock is the counter's rate, which takes two.
    assert first["readings"][ids["bus-clock", -1]] == (PENDING, 0)
    readings = second["readings"]
    assert readings[ids["core-voltage", -1]] == (OK, 1024)
    assert readings[ids["core-vid", 0]] == (OK, 1024)
    assert readings[ids["core-vid", 2]] == (OK, 900)
    assert readings[ids["core-vid", 3]] == (UNAVAILABLE, 0)   # a VID of 0 is none
    assert readings[ids["bus-clock", -1]] == (OK, 100)
    assert readings[ids["uncore-clock", -1]] == (OK, 3400)
    flags = {name: readings[ids[name, -1]] for name in LIMITS}
    assert flags == {name: (OK, 1 if name in ("limit-pl2", "limit-max-turbo") else 0) for name in LIMITS}, flags


@run(machine_factory=Machine.alder_lake, lowlevel="GenuineIntel:6:85")
def test_a_model_the_windows_reader_does_not_list_has_no_limit_reasons(helper):
    names = [v["name"] for v in Client(helper).hello()["values"]]
    assert "core-voltage" in names and not any(name.startswith("limit-") for name in names), names


@run(machine_factory=Machine.ryzen_registers, lowlevel="AuthenticAMD:26:224")
def test_a_processor_without_a_table_has_an_empty_catalogue(helper):
    """Zen 6: nobody knows how it encodes the VID, so there is no value."""
    catalog = Client(helper).hello()
    assert catalog["accepted"] == 1 and catalog["values"] == []


def core_vids(helper):
    client = Client(helper)
    catalog = client.hello()
    assert [(v["source"], v["kind"], v["package"], v["cpu"], v["name"], v["interval"]) for v in catalog["values"]] \
        == [(REGISTER, VOLTAGE, 0, cpu, "core-vid", 1000) for cpu in range(4)], catalog["values"]
    client.subscribe(1000, [v["id"] for v in catalog["values"]])
    readings = client.values(3)["readings"]
    return [readings[v["id"]] for v in catalog["values"]]


@run(machine_factory=Machine.ryzen_registers, lowlevel="AuthenticAMD:26:68")
def test_a_zen_5_core_asks_for_its_voltage_in_the_code_of_svi3(helper):
    """31 and 201 are a Ryzen 7 9800X3D at idle and at 4.7 GHz: 0.400 and 1.250 V. 0 is "off", which no core that answers is."""
    assert core_vids(helper) == [(OK, 400), (OK, 1250), (OK, 1495), (UNAVAILABLE, 0)]


@run(machine_factory=Machine.ryzen_registers, lowlevel="AuthenticAMD:25:33")
def test_a_zen_3_core_asks_for_its_voltage_in_the_code_of_svi2(helper):
    """It counts down from 1.55 V, and its last codes stand for "off"."""
    assert core_vids(helper) == [(OK, 1356), (OK, 294), (UNAVAILABLE, 0), (UNAVAILABLE, 0)]


def test_every_amd_processor_has_the_interface_of_its_generation():
    """The same processors as in the service's AmdRegisterReaderTests. 31 is 0.400 V with SVI3 and 1.356 V with SVI2."""
    expected = {(0x17, 0x08): 1356, (0x17, 0x71): 1356, (0x17, 0xA0): 400, (0x19, 0x18): 400, (0x19, 0x21): 1356, (0x19, 0x44): 400,
                (0x19, 0x61): 400, (0x1A, 0x24): 400, (0x1A, 0x44): 400, (0x15, 0x02): None, (0x1A, 0x51): None, (0x1A, 0xE0): None, (0x1B, 0x00): None}
    for (family, model), millivolts in expected.items():
        machine = Machine().ryzen_registers()
        helper = Helper(machine, lowlevel=f"AuthenticAMD:{family}:{model}")
        try:
            client = Client(helper)
            values = client.hello()["values"]
            assert bool(values) == (millivolts is not None), (hex(family), hex(model), values)
            if values:
                client.subscribe(1000, [values[0]["id"]])
                assert client.values(3)["readings"][values[0]["id"]] == (OK, millivolts), (hex(family), hex(model))
        finally:
            helper.cleanup()
            machine.cleanup()


@run(machine_factory=Machine.alder_lake, lowlevel="GenuineIntel:6:151")
def test_a_cpu_whose_registers_cannot_be_opened_reads_unavailable(helper):
    os.remove(os.path.join(helper.machine.root, "fake-registers/cpu2"))
    client = Client(helper)
    ids = {(v["name"], v["cpu"]): v["id"] for v in client.hello()["values"]}
    client.subscribe(1000, [ids["core-vid", 0], ids["core-vid", 2]])
    readings = client.values(3)["readings"]
    assert readings[ids["core-vid", 0]] == (OK, 1024) and readings[ids["core-vid", 2]] == (UNAVAILABLE, 0), readings


# ---- lifetime ---------------------------------------------------------------------------------

@run(idle_exit_ms=300)
def test_the_helper_leaves_after_its_last_client(helper):
    client = Client(helper)
    client.hello()
    time.sleep(0.8)
    assert helper.process.poll() is None, "left while a client was connected"
    client.close()
    assert helper.process.wait(2) == 0
    assert "no client for 300 ms" in helper.read_log()


def test_the_filter_refuses_to_open_anything_for_writing():
    directory = tempfile.mkdtemp(prefix="cfx-helper-test-")
    try:
        path = os.path.join(directory, "register")
        with open(path, "w") as handle:
            handle.write("0")
        result = subprocess.run([HELPER, "--check-filter", path], capture_output=True, text=True, timeout=5)
        assert result.returncode == 0, result.stdout + result.stderr
        assert result.stdout.strip() == "write Permission denied, read opened", result.stdout
    finally:
        shutil.rmtree(directory, ignore_errors=True)


def main():
    global HELPER
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    HELPER = os.path.abspath(sys.argv[1])
    wanted = set(sys.argv[2:])
    tests = [(name, test) for name, test in globals().items() if name.startswith("test_") and callable(test)]
    failed = 0
    for name, test in tests:
        if wanted and name not in wanted:
            continue
        start = time.monotonic()
        try:
            test()
            print(f"ok    {name} ({time.monotonic() - start:.1f} s)")
        except Exception as error:
            failed += 1
            print(f"FAIL  {name}: {type(error).__name__}: {error}")
    print(f"{failed} failed" if failed else "all passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
