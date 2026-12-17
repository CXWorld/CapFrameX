#!/usr/bin/env python3
"""Reads frames from capframex-daemon as the CapFrameX service does, for a look at what a layer
delivers without the service: which processes have the layer, and for those it subscribes to the
frame count, what got lost on the way, and the frame times.

    cfx-frames.py [--match NAME] [--seconds N] [--csv FILE] [--socket-dir DIR] [--wait N]

Without --match it subscribes to every process the daemon announces.
"""
import argparse
import os
import socket
import struct
import sys
import time

PROTOCOL = 2
CLIENT_HELLO, CLIENT_SUBSCRIBE = 0x201, 0x202
CLIENT_WELCOME, PROCESS, PROCESS_GONE, FRAMES = 0x281, 0x282, 0x283, 0x284

HEADER = struct.Struct("=IIQ")
FRAME = struct.Struct("=QQQQQQQII")
WELCOME = struct.Struct("=IIII")
PROCESS_INFO = struct.Struct("=ii16I256s4096s4096s128s64s256s256s")
PROCESS_FIELDS = (
    "pid layer_pid flags layer_version pointer_bits swapchain_count width height format color_space "
    "present_mode min_image_count vendor_id device_id driver_version api_version engine_version "
    "application_version name executable_path program_path application_name engine_name gpu_name launcher").split()
PRESENT_MODES = {0: "IMMEDIATE", 1: "MAILBOX", 2: "FIFO", 3: "FIFO_RELAXED"}


def quantile(ordered, share):
    position = (len(ordered) - 1) * share
    lower = int(position)
    upper = min(lower + 1, len(ordered) - 1)
    return ordered[lower] + (ordered[upper] - ordered[lower]) * (position - lower)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--match", help="subscribe only to processes whose name contains this")
    parser.add_argument("--seconds", type=float, default=10.0, help="how long to read frames (default 10)")
    parser.add_argument("--wait", type=float, default=15.0, help="how long to wait for a first frame (default 15)")
    parser.add_argument("--csv", help="write every frame to this file")
    parser.add_argument("--socket-dir", default=os.environ.get("CAPFRAMEX_SOCKET_DIR")
                        or os.path.expanduser("~/.config/capframex"))
    arguments = parser.parse_args()

    connection = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    try:
        connection.connect(os.path.join(arguments.socket_dir, "capframex-client.sock"))
    except OSError as error:
        print(f"no daemon in {arguments.socket_dir}: {error}")
        return 1
    connection.sendall(HEADER.pack(CLIENT_HELLO, 8, 0) + struct.pack("=II", PROTOCOL, 0))

    buffer = bytearray()
    processes = {}
    frames = {}    # pid -> list of frame tuples
    dropped = {}   # pid -> frames the layer threw away
    first_frame = None
    deadline = time.monotonic() + arguments.wait

    while time.monotonic() < deadline:
        connection.settimeout(max(0.01, deadline - time.monotonic()))
        try:
            data = connection.recv(1 << 20)
        except socket.timeout:
            break
        if not data:
            print("the daemon closed the connection")
            break
        buffer += data
        while len(buffer) >= HEADER.size:
            kind, size, _ = HEADER.unpack_from(buffer)
            if len(buffer) < HEADER.size + size:
                break
            payload = bytes(buffer[HEADER.size:HEADER.size + size])
            del buffer[:HEADER.size + size]
            if kind == CLIENT_WELCOME:
                version, accepted, daemon, _ = WELCOME.unpack(payload)
                if not accepted:
                    print(f"the daemon speaks protocol {version}, this tool {PROTOCOL}")
                    return 1
            elif kind == PROCESS:
                values = PROCESS_INFO.unpack(payload)
                info = {name: (value.split(b"\0")[0].decode(errors="replace") if isinstance(value, bytes) else value)
                        for name, value in zip(PROCESS_FIELDS, values)}
                known = info["pid"] in processes
                processes[info["pid"]] = info
                if not known:
                    wanted = arguments.match is None or arguments.match.lower() in info["name"].lower()
                    print(f"process {info['pid']}: {info['name']}  [{info['executable_path']}]"
                          f"{'  wine, program ' + (info['program_path'] or 'unknown') if info['flags'] & 1 else ''}"
                          f"  app '{info['application_name']}'"
                          f" engine '{info['engine_name']}'  launcher '{info['launcher']}'"
                          f"{'' if wanted else '  (not subscribed)'}")
                    if wanted:
                        connection.sendall(HEADER.pack(CLIENT_SUBSCRIBE, 8, 0) + struct.pack("=iI", info["pid"], 0))
            elif kind == PROCESS_GONE:
                pid = struct.unpack_from("=i", payload)[0]
                print(f"process {pid} is gone")
            elif kind == FRAMES:
                pid, count, lost, _ = struct.unpack_from("=iIII", payload)
                dropped[pid] = dropped.get(pid, 0) + lost
                target = frames.setdefault(pid, [])
                for index in range(count):
                    target.append(FRAME.unpack_from(payload, 16 + index * FRAME.size))
                if first_frame is None:
                    first_frame = time.monotonic()
                    deadline = first_frame + arguments.seconds

    if not frames:
        print("no frames" + ("" if processes else " and no process with the layer"))
        return 1

    for pid, rows in frames.items():
        info = processes.get(pid, {})
        print(f"\n{info.get('name', '?')} (pid {pid}) on {info.get('gpu_name', '?')}, "
              f"{info.get('width', 0)}x{info.get('height', 0)}, "
              f"{PRESENT_MODES.get(info.get('present_mode'), info.get('present_mode'))}")
        by_swapchain = {}
        for row in rows:
            by_swapchain.setdefault(row[7], []).append(row)
        for swapchain, chain in sorted(by_swapchain.items()):
            numbers = [row[0] for row in chain]
            presented = numbers[-1] - numbers[0] + 1
            between = sorted((row[1] - row[3]) / 1e6 for row in chain)
            in_present = [(row[2] - row[1]) / 1e6 for row in chain]
            busy = [(row[1] - row[4]) / 1e6 for row in chain]
            duration = (chain[-1][1] - chain[0][3]) / 1e9
            mean = sum(between) / len(between)
            out_of_order = sum(1 for a, b in zip(numbers, numbers[1:]) if b <= a)
            print(f"  swap chain {swapchain}: {len(chain)} frames received, {presented} presented, "
                  f"{presented - len(chain)} missing, {out_of_order} out of order")
            print(f"    {duration:.2f} s, {len(chain) / duration:.1f} fps, frame time mean {mean:.4f} ms, "
                  f"median {quantile(between, 0.5):.4f}, P99 {quantile(between, 0.99):.3f}, max {between[-1]:.3f} ms")
            print(f"    in the present call mean {sum(in_present) / len(in_present):.4f} ms, "
                  f"CPU busy mean {sum(busy) / len(busy):.4f} ms")
            shown = [row for row in chain if row[5] != 0]
            if shown:
                until = sorted((row[5] - row[1]) / 1e6 for row in shown)
                between = sorted((b[5] - a[5]) / 1e6 for a, b in zip(shown, shown[1:]))
                backwards = sum(1 for value in between if value < 0)
                print(f"    display times: {len(shown)} of {len(chain)} frames; present to display mean "
                      f"{sum(until) / len(until):.3f} ms, min {until[0]:.3f}, median {quantile(until, 0.5):.3f}, "
                      f"max {until[-1]:.3f}")
                if between:
                    print(f"    between display changes: mean {sum(between) / len(between):.4f} ms, "
                          f"median {quantile(between, 0.5):.4f}, min {between[0]:.4f}, max {between[-1]:.4f}, "
                          f"{backwards} going backwards")
                complete = sorted((row[6] - row[1]) / 1e6 for row in chain if row[6] != 0)
                if complete:
                    print(f"    queue operations end: {len(complete)} frames, mean "
                          f"{sum(complete) / len(complete):.3f} ms after the present began, max {complete[-1]:.3f}")
            else:
                print("    display times: none")
        print(f"  frames the layer dropped because the daemon did not read: {dropped.get(pid, 0)}")

    if arguments.csv:
        with open(arguments.csv, "w") as output:
            output.write("pid,swapchain,frame,present_start_ns,present_end_ns,previous_start_ns,previous_end_ns,"
                         "displayed_ns,render_complete_ns,ms_between_presents,ms_in_present,ms_cpu_busy,"
                         "ms_until_displayed\n")
            for pid, rows in frames.items():
                for row in rows:
                    until = f"{(row[5] - row[1]) / 1e6:.6f}" if row[5] else ""
                    output.write(f"{pid},{row[7]},{row[0]},{row[1]},{row[2]},{row[3]},{row[4]},{row[5]},{row[6]},"
                                 f"{(row[1] - row[3]) / 1e6:.6f},{(row[2] - row[1]) / 1e6:.6f},"
                                 f"{(row[1] - row[4]) / 1e6:.6f},{until}\n")
        print(f"\nframes written to {arguments.csv}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
