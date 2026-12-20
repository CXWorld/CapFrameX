#!/usr/bin/env python3
"""Shows hotkeys as the layers read them: a client of capframex-daemon, as the service is one.

    cfx-hotkeys.py [--socket-dir DIR] [--match NAME] [--seconds S] [--no-subscribe] [combination ...]

A combination is modifiers and a key: f11, alt+r, ctrl+shift+f9 (f1 to f24, letters, digits).
Without one it is f11 and alt+r, the service's defaults. It subscribes to every process with the
layer (or to those whose name contains --match), prints what each layer says about its keys and
every press, with the time from the press being read in the game until it arrived here.
"""
import argparse
import os
import select
import socket
import struct
import time

HEADER = struct.Struct("=IIQ")
HOTKEY = struct.Struct("=IIII")
PRESS = struct.Struct("=iIQ")
MODIFIERS = {"ctrl": 1, "alt": 2, "shift": 4, "super": 8, "win": 8}
ROWS = ((16, "qwertyuiop"), (30, "asdfghjkl"), (44, "zxcvbnm"), (2, "1234567890"))
FLAGS = {2: "reads keys", 4: "cannot read keys", 8: "X11", 16: "Wayland"}


def combination(text):
    *modifiers, key = text.lower().split("+")
    if key[0] == "f" and key[1:].isdigit():
        number = int(key[1:])
        code = 58 + number if number <= 10 else 76 + number if number <= 12 else 170 + number
        keysym = 0xffbd + number
    else:
        code = next(first + row.index(key) for first, row in ROWS if key in row)
        keysym = ord(key)
    return sum(MODIFIERS[m] for m in modifiers), keysym, code


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--socket-dir", default=os.environ.get("CAPFRAMEX_SOCKET_DIR", os.path.expanduser("~/.config/capframex")))
    parser.add_argument("--match", default="")
    parser.add_argument("--seconds", type=float, default=0, help="0: until it is interrupted")
    parser.add_argument("--no-subscribe", action="store_true", help="name hotkeys, but ask for no process")
    parser.add_argument("combinations", nargs="*", default=["f11", "alt+r"])
    options = parser.parse_args()

    daemon = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    daemon.connect(os.path.join(options.socket_dir, "capframex-client.sock"))

    def send(kind, payload):
        daemon.sendall(HEADER.pack(kind, len(payload), 0) + payload)

    names, buffer, started, presses = {}, b"", time.monotonic(), 0
    send(0x201, struct.pack("=II", 2, 0))

    while options.seconds == 0 or time.monotonic() - started < options.seconds:
        if not select.select([daemon], [], [], 0.2)[0]:
            continue
        data = daemon.recv(1 << 20)
        if not data:
            raise SystemExit("the daemon closed the connection")
        buffer += data
        while len(buffer) >= HEADER.size:
            kind, size, _ = HEADER.unpack_from(buffer)
            if len(buffer) < HEADER.size + size:
                break
            payload, buffer = buffer[HEADER.size:HEADER.size + size], buffer[HEADER.size + size:]
            at = f"{time.monotonic() - started:7.2f} s "
            if kind == 0x281:
                _, accepted, version, features = struct.unpack("=IIII", payload)
                print(f"{at} daemon {version}, {'hotkeys' if features & 1 else 'NO hotkeys'}", flush=True)
                if not accepted:
                    raise SystemExit("the daemon speaks another protocol version")
                hotkeys = [combination(text) for text in options.combinations]
                body = b"".join(HOTKEY.pack(number + 1, *hotkey) for number, hotkey in enumerate(hotkeys))
                send(0x204, struct.pack("=II", len(hotkeys), 0) + body.ljust(8 * HOTKEY.size, b"\0"))
            elif kind == 0x282:
                pid, _, flags, layer = struct.unpack_from("=iiII", payload)
                name = payload[72:328].split(b"\0")[0].decode(errors="replace")
                state = ", ".join(text for bit, text in FLAGS.items() if flags & bit) or "-"
                if names.get(pid) != (name, state):
                    print(f"{at} {name} ({pid}), layer {layer}: {state}", flush=True)
                if pid not in names and options.match.lower() in name.lower() and not options.no_subscribe:
                    send(0x202, struct.pack("=iI", pid, 0))
                names[pid] = (name, state)
            elif kind == 0x283:
                pid = struct.unpack_from("=i", payload)[0]
                print(f"{at} {names.pop(pid, ('?',))[0]} ({pid}) is gone", flush=True)
            elif kind == 0x285:
                pid, number, pressed = PRESS.unpack(payload)
                presses += 1
                late = (time.clock_gettime_ns(time.CLOCK_MONOTONIC) - pressed) / 1e6
                print(f"{at} {options.combinations[number - 1]} pressed in {names.get(pid, ('?',))[0]} ({pid}), {late:.2f} ms ago", flush=True)

    print(f"{presses} press(es)")


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
