#!/usr/bin/env python3
"""Reads the CapFrameX telemetry helper as the service does.

    cfx-helper.py [--socket PATH] list
    cfx-helper.py [--socket PATH] watch [--interval MS] [--seconds N] [--filter TEXT] [--raw]

list   the values the helper has on this machine
watch  subscribes to the values that match the filter and prints every message: the helper's
       interval, then each value in its unit (W, %, MHz, V, flag). --raw prints the numbers as sent.

The socket is the calling user's, /run/capframex-telemetry-helper/<uid>/helper.sock, unless --socket
names another one (the low-level helper's lowlevel.sock beside it, or a test helper's).
"""
import argparse
import os
import socket
import struct
import sys
import time

MAGIC, VERSION = 0x50484643, 1
HELLO, SUBSCRIBE, UNSUBSCRIBE, CATALOG, VALUES = 0x01, 0x02, 0x03, 0x81, 0x82
HEADER, CATALOG_HEADER = struct.Struct("<II"), struct.Struct("<8I")
VALUE_INFO = struct.Struct("<IIIiiI8x32s64s")
VALUES_HEADER, READING = struct.Struct("<QQIIII"), struct.Struct("<qII")
KINDS = {1: ("power", "W", 100), 2: ("share", "%", 10), 3: ("frequency", "MHz", 1), 4: ("voltage", "V", 1000), 5: ("flag", "", 1)}
SOURCES = {1: "rapl", 2: "i915", 3: "xe", 4: "register", 5: "kernel"}
STATUS = {0: "", 1: "pending", 2: "unavailable"}


def connect(path):
    sock = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
    sock.connect(path)
    sock.send(HEADER.pack(HELLO, 8) + struct.pack("<II", MAGIC, VERSION))
    values, total = [], None
    while total is None or len(values) < total:
        data = sock.recv(65536)
        if not data:
            sys.exit("the helper closed the connection")
        kind, size = HEADER.unpack_from(data)
        if kind != CATALOG:
            sys.exit(f"expected the catalogue, got message {kind:#x}")
        magic, version, accepted, access, total, first, count, _ = CATALOG_HEADER.unpack_from(data, 8)
        if not accepted:
            sys.exit(f"the helper speaks protocol {version}, not {VERSION}")
        for i in range(count):
            id_, kind_, source, package, cpu, interval, device, name = VALUE_INFO.unpack_from(
                data, 8 + CATALOG_HEADER.size + i * VALUE_INFO.size)
            values.append(dict(id=id_, kind=kind_, source=SOURCES.get(source, str(source)), package=package, cpu=cpu,
                               interval=interval, device=device.rstrip(b"\0").decode(), name=name.rstrip(b"\0").decode()))
    return sock, values, access


def label(value):
    where = value["device"] or (f"package {value['package']}" if value["package"] >= 0 else "")
    if value["cpu"] >= 0:
        where += f" cpu {value['cpu']}"
    return f"{value['source']} {where} {value['name']}".replace("  ", " ")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--socket", default=f"/run/capframex-telemetry-helper/{os.getuid()}/helper.sock")
    parser.add_argument("command", choices=["list", "watch"])
    parser.add_argument("--interval", type=int, default=1000)
    parser.add_argument("--seconds", type=float, default=10)
    parser.add_argument("--filter", default="")
    parser.add_argument("--raw", action="store_true")
    options = parser.parse_args()

    sock, values, access = connect(options.socket)
    if options.command == "list":
        print(f"{len(values)} values, access {access:#x}")
        for value in values:
            print(f"{value['id']:4d}  {KINDS[value['kind']][0]:9s} every {value['interval']:4d} ms  {label(value)}")
        return 0

    chosen = [v for v in values if options.filter in label(v)]
    if not chosen:
        sys.exit("no value matches the filter")
    by_id = {v["id"]: v for v in chosen}
    ids = [v["id"] for v in chosen]
    sock.send(HEADER.pack(SUBSCRIBE, 8 + 4 * len(ids)) + struct.pack(f"<II{len(ids)}I", options.interval, len(ids), *ids))
    end = time.monotonic() + options.seconds
    sock.settimeout(max(options.interval / 1000 * 3, 1))
    while time.monotonic() < end:
        data = sock.recv(65536)
        if not data:
            sys.exit("the helper closed the connection")
        kind, size = HEADER.unpack_from(data)
        time_ns, interval_ns, sequence, count, interval_ms, _ = VALUES_HEADER.unpack_from(data, 8)
        parts = []
        for i in range(count):
            number, id_, status = READING.unpack_from(data, 8 + VALUES_HEADER.size + i * READING.size)
            name, unit, divisor = KINDS[by_id[id_]["kind"]]
            text = STATUS[status] or (str(number) if options.raw else f"{number / divisor:g} {unit}".strip())
            parts.append(f"{by_id[id_]['name']}={text}")
        print(f"{time_ns / 1e9:14.3f}  {interval_ns / 1e6:7.1f} ms  " + "  ".join(parts), flush=True)
    sock.send(HEADER.pack(UNSUBSCRIBE, 0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
