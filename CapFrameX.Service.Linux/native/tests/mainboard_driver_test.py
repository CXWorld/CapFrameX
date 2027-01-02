#!/usr/bin/env python3
"""Tests of packaging/mainboard-driver.sh: which driver of the kernel it has loaded, and what it leaves alone.

    python3 mainboard_driver_test.py <native directory> [test name ...]

Every test has a system of its own: a folder for /etc and /sys, and a modprobe that loads a driver
by making the folders the kernel would make. No root and no chip needed.
"""
import os
import pathlib
import subprocess
import sys
import tempfile

MODPROBE = """#!/bin/sh
# CHIPS: the drivers that find one. ALONE: those that load without one.
echo "$*" >> "$CFX_SYSTEM_ROOT/modprobe.log"
sys=$CFX_SYSTEM_ROOT/sys
if [ "$1" = -r ]; then rm -r "$sys/module/$2"; exit 0; fi
case " $CHIPS $ALONE " in *" $1 "*) ;; *) echo "No such device" >&2; exit 1 ;; esac
mkdir -p "$sys/module/$1"
case " $CHIPS " in *" $1 "*) mkdir -p "$sys/bus/platform/drivers/$1/$1.656" ;; esac
"""


class System:
    def __init__(self, root, chassis="3", chips="", alone="", loaded=()):
        self.root = root
        tools = root / "tools"
        tools.mkdir()
        (tools / "modprobe").write_text(MODPROBE)
        (tools / "modprobe").chmod(0o755)
        dmi = root / "sys/class/dmi/id"
        dmi.mkdir(parents=True)
        (dmi / "chassis_type").write_text(chassis + "\n")
        self.environment = {"PATH": f"{tools}:{os.environ['PATH']}", "CFX_SYSTEM_ROOT": str(root), "CHIPS": chips, "ALONE": alone}
        for driver in loaded:
            (root / "sys/module" / driver).mkdir(parents=True)
            (root / "sys/bus/platform/drivers" / driver / f"{driver}.656").mkdir(parents=True)

    def run(self, *arguments, expect=0):
        result = subprocess.run(["sh", str(NATIVE / "packaging/mainboard-driver.sh"), *arguments], env=self.environment, capture_output=True, text=True)
        assert result.returncode == expect, f"{arguments}: {result.returncode}\n{result.stdout}{result.stderr}"
        return result.stdout + result.stderr

    @property
    def drivers(self):
        conf = self.root / "etc/modules-load.d/capframex-mainboard.conf"
        return [line for line in conf.read_text().splitlines() if not line.startswith("#")] if conf.exists() else None

    @property
    def calls(self):
        log = self.root / "modprobe.log"
        return log.read_text().splitlines() if log.exists() else []


def test_the_driver_that_finds_a_chip_is_loaded_at_every_boot(root):
    system = System(root, chips="nct6775")
    assert "nct6775 loaded" in system.run("install")
    assert system.drivers == ["nct6775"], system.drivers
    assert system.calls == ["nct6775", "nct6683", "it87"], system.calls  # without options
    assert "nct6775: reads a chip, loaded at boot for CapFrameX" in system.run("status")


def test_a_board_with_two_chips_has_both(root):
    system = System(root, chips="nct6683 it87")
    system.run("install")
    assert system.drivers == ["nct6683", "it87"], system.drivers


def test_without_a_chip_nothing_stays(root):
    system = System(root, alone="it87")
    assert "no driver of this kernel" in system.run("install")
    assert system.drivers is None and not (root / "sys/module/it87").exists()
    assert system.calls[-1] == "-r it87", system.calls


def test_a_notebook_is_left_alone(root):
    for chassis in ("8", "9", "10", "14", "30", "31", "32", "1", "2", ""):
        (root / chassis.zfill(3)).mkdir()
        system = System(root / chassis.zfill(3), chassis=chassis, chips="nct6775")
        assert "not a desktop" in system.run("install"), chassis
        assert system.drivers is None and not system.calls, chassis


def test_a_driver_somebody_else_loads_stays_theirs(root):
    system = System(root, chips="nct6775", loaded=["nct6775"])
    assert "is loaded already, by something else" in system.run("install")
    assert system.drivers is None and "nct6775" not in system.calls, system.calls


def test_a_second_installation_keeps_the_driver(root):
    system = System(root, chips="nct6775")
    system.run("install")
    system.run("install")
    assert system.drivers == ["nct6775"] and system.calls.count("nct6775") == 1, system.calls


def test_remove_takes_the_file_and_nothing_else(root):
    system = System(root, chips="nct6775")
    system.run("install")
    other = root / "etc/modules-load.d/other.conf"
    other.write_text("i2c-dev\n")
    assert "no longer loaded at boot" in system.run("remove")
    assert system.drivers is None and other.exists() and (root / "sys/module/nct6775").exists()
    assert system.run("remove") == ""


def test_an_unknown_word_is_refused(root):
    assert "usage" in System(root).run("--force", expect=2)


def main():
    global NATIVE
    NATIVE = pathlib.Path(sys.argv[1]).resolve()
    tests = {name: test for name, test in globals().items() if name.startswith("test_")}
    for name in sys.argv[2:] or tests:
        with tempfile.TemporaryDirectory(prefix="cfx mainboard ") as folder:
            tests[name](pathlib.Path(folder))
        print(f"ok   {name}")


if __name__ == "__main__":
    main()
