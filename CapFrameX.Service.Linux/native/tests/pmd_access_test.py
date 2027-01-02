#!/usr/bin/env python3
"""Tests of packaging/pmd-access.sh: the rule that opens a BENCHLAB to the person at the screen.

    python3 pmd_access_test.py <native directory> [test name ...]

Every test has a system of its own: a folder for /etc, /sys and /dev, and an udevadm that only says
what it was asked for. No root and no device needed. Where the real udevadm can check a rule
(systemd 254), it checks this one.
"""
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

RULE = "70-capframex-pmd.rules"


class System:
    def __init__(self, root):
        self.root = root
        tools = root / "tools"
        tools.mkdir()
        (tools / "udevadm").write_text('#!/bin/sh\necho "$*" >> "$CFX_SYSTEM_ROOT/udevadm.log"\n')
        (tools / "udevadm").chmod(0o755)
        self.environment = {"PATH": f"{tools}:{os.environ['PATH']}", "CFX_SYSTEM_ROOT": str(root)}
        self.rule = root / "etc/udev/rules.d" / RULE

    def connect(self, name, vendor, product, mode=0o600):
        """A device as the kernel shows it: its numbers are one above the interface the port belongs to."""
        device = self.root / "sys/devices/usb1" / f"1-{name[-1]}"
        interface = device / "interface"
        (interface / "tty" / name).mkdir(parents=True)
        (device / "idVendor").write_text(vendor + "\n")
        (device / "idProduct").write_text(product + "\n")
        (interface / "tty" / name / "device").symlink_to("../../../interface")
        (self.root / "sys/class/tty").mkdir(parents=True, exist_ok=True)
        (self.root / "sys/class/tty" / name).symlink_to(f"../../devices/usb1/{device.name}/interface/tty/{name}")
        (self.root / "dev").mkdir(exist_ok=True)
        (self.root / "dev" / name).touch()
        (self.root / "dev" / name).chmod(mode)

    def run(self, *arguments, expect=0):
        result = subprocess.run(["sh", str(NATIVE / "packaging/pmd-access.sh"), *arguments], env=self.environment, capture_output=True, text=True)
        assert result.returncode == expect, f"{arguments}: {result.returncode}\n{result.stdout}{result.stderr}"
        return result.stdout + result.stderr

    @property
    def calls(self):
        log = self.root / "udevadm.log"
        return log.read_text().splitlines() if log.exists() else []


def test_the_rule_is_put_in_its_place_and_told_to_udev(root):
    system = System(root)
    assert "may use it from now on" in system.run("install")
    assert system.rule.read_bytes() == (NATIVE / "packaging" / RULE).read_bytes()
    assert system.rule.stat().st_mode & 0o777 == 0o644
    assert [path.name for path in system.rule.parent.iterdir()] == [RULE]
    assert system.calls == ["control --reload", "trigger --action=change --subsystem-match=tty --property-match=ID_MODEL_ID=5740"], system.calls
    system.run("install")
    assert "rule: installed" in system.run("status")


def test_remove_takes_the_rule_and_nothing_else(root):
    system = System(root)
    system.run("install")
    other = system.rule.parent / "99-other.rules"
    other.write_text("")
    assert "the rule is gone" in system.run("remove")
    assert not system.rule.exists() and other.exists()
    assert system.calls[-1] == "control --reload"
    calls = len(system.calls)
    assert system.run("remove") == "" and len(system.calls) == calls


def test_status_says_who_may_use_what_is_connected(root):
    system = System(root)
    assert system.run("status") == "rule: not installed\n"
    system.connect("ttyACM0", "0483", "5740")
    system.connect("ttyACM1", "2341", "0043")
    assert re.fullmatch(r"rule: not installed\n/dev/ttyACM0: \S+ may use it\n", system.run("status")), system.run("status")
    if os.getuid() != 0:
        (root / "dev/ttyACM0").chmod(0)
        assert "/dev/ttyACM0: " in system.run("status") and "may not use it" in system.run("status")


def test_the_rule_is_for_this_device_and_in_time(root):
    lines = [line for line in (NATIVE / "packaging" / RULE).read_text().splitlines() if line and not line.startswith("#")]
    assert len(lines) == 1, lines
    for part in ('SUBSYSTEM=="tty"', 'ATTRS{idVendor}=="0483"', 'ATTRS{idProduct}=="5740"', 'TAG+="uaccess"'):
        assert part in lines[0], part
    assert "MODE" not in lines[0] and "GROUP" not in lines[0]
    assert RULE < "73-seat-late.rules"
    if shutil.which("udevadm") and subprocess.run(["udevadm", "verify", "--help"], capture_output=True).returncode == 0:
        result = subprocess.run(["udevadm", "verify", str(NATIVE / "packaging" / RULE)], capture_output=True, text=True)
        assert result.returncode == 0, result.stdout + result.stderr


def test_an_unknown_word_is_refused(root):
    assert "usage" in System(root).run("--force", expect=2)


def main():
    global NATIVE
    NATIVE = pathlib.Path(sys.argv[1]).resolve()
    tests = {name: test for name, test in globals().items() if name.startswith("test_")}
    for name in sys.argv[2:] or tests:
        with tempfile.TemporaryDirectory(prefix="cfx pmd ") as folder:
            tests[name](pathlib.Path(folder))
        print(f"ok   {name}")


if __name__ == "__main__":
    main()
