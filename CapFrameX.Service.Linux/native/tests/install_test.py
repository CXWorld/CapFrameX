#!/usr/bin/env python3
"""Tests of packaging/install-user.sh and uninstall-user.sh, and of the manifest that lists both layers.

    python3 install_test.py <native directory> <cmake> <vulkan_instance_test> <layer library> [test name ...]

Every test has a home directory of its own and a systemctl that only writes down what it was asked:
the real one would act on the daemon of whoever runs the tests.
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

CAPTURE, OVERLAY = "VK_LAYER_capframex_capture", "VK_LAYER_CAPFRAMEX_overlay"
SYSTEMCTL = """#!/bin/sh
echo "$*" >> "$HOME/systemctl.log"
case "$*" in *UnitPath*) echo "/run/systemd/user $UNIT_DIRECTORY /usr/lib/systemd/user" ;; esac
"""


class Home:
    """A home directory, a build directory as CMake leaves it, and the scripts run against both."""

    def __init__(self, root, overlay=True, managed=True):
        self.home = root / "home dir & more"  # what a path may hold
        self.build = root / "build"
        self.home.mkdir()
        tools = root / "tools"
        tools.mkdir()
        (tools / "systemctl").write_text(SYSTEMCTL)
        (tools / "systemctl").chmod(0o755)
        self.environment = {
            "HOME": str(self.home), "PATH": f"{tools}:{os.environ['PATH']}",
            "UNIT_DIRECTORY": str(self.home / ".config/systemd/user") if managed else "/somebody/else",
            "XDG_CONFIG_DIRS": str(root / "none"), "XDG_DATA_DIRS": str(root / "system"),
        }
        (self.build / "bin").mkdir(parents=True)
        (self.build / "layer").mkdir()
        (self.build / "bin/capframex-daemon").write_bytes(b"\x7fELF daemon 1")
        shutil.copy(LIBRARY, self.build / "layer/libcapframex_layer.so")
        self.manifests(overlay)

    def manifests(self, overlay):
        """What layer/CMakeLists.txt stages."""
        layer = self.build / "layer"
        single = layer / "capframex_layer.json"
        text = (NATIVE / "layer/capframex_layer.json.in").read_text()
        single.write_text(text.replace("@CFX_LAYER_LIBRARY_PATH@", "./libcapframex_layer.so"))
        if not overlay:
            for name in ("libcfx_osd_vklayer.so", "THIRD-PARTY-NOTICES.txt"):
                (layer / name).unlink(missing_ok=True)
            return
        # The library of the capture stands in for the overlay's, which another repository builds.
        shutil.copy(LIBRARY, layer / "libcfx_osd_vklayer.so")
        (layer / "THIRD-PARTY-NOTICES.txt").write_text("FreeType\n")
        (self.build / "capture.json").write_text(single.read_text())
        (self.build / "overlay.json").write_text(json.dumps({"file_format_version": "1.2.0", "layer": {
            "name": OVERLAY, "type": "GLOBAL", "library_path": "./libcfx_osd_vklayer.so", "api_version": "1.3.0",
            "implementation_version": "7", "description": "overlay",
            "functions": {"vkNegotiateLoaderLayerInterfaceVersion": "vkNegotiateLoaderLayerInterfaceVersion"},
            "disable_environment": {"DISABLE_CAPFRAMEX_VULKAN_LAYER": "1"}}}))
        compose(self.build / "capture.json", self.build / "overlay.json", single)

    def run(self, script, *arguments, expect=0, prefix=()):
        result = subprocess.run([*prefix, "sh", str(NATIVE / "packaging" / script), *map(str, arguments)],
                                env=self.environment, capture_output=True, text=True)
        assert result.returncode == expect, f"{script}: {result.returncode}\n{result.stdout}{result.stderr}"
        return result.stdout + result.stderr

    def install(self, **options):
        return self.run("install-user.sh", self.build, **options)

    @property
    def manifest(self):
        return self.home / ".local/share/vulkan/implicit_layer.d/capframex_layer.json"

    @property
    def libraries(self):
        return self.home / ".local/lib/capframex"

    def layers(self):
        manifest = json.loads(self.manifest.read_text())
        return manifest["layers"] if "layers" in manifest else [manifest["layer"]]

    def systemctl(self):
        """What systemctl was asked since the last call, without the question for its directories."""
        log = self.home / "systemctl.log"
        lines = [l for l in log.read_text().splitlines() if "UnitPath" not in l] if log.exists() else []
        log.unlink(missing_ok=True)
        return lines

    def files(self):
        return sorted(str(p.relative_to(self.home)) for p in self.home.rglob("*") if p.is_file())


def compose(first, second, output):
    subprocess.run([CMAKE, f"-DFIRST={first}", "-DFIRST_LIBRARY=./libcapframex_layer.so", f"-DSECOND={second}",
                    "-DSECOND_LIBRARY=./libcfx_osd_vklayer.so", f"-DOUTPUT={output}", "-P",
                    str(NATIVE / "layer/compose-manifest.cmake")], check=True)


def test_both_layers(root):
    """One manifest, the capture first, every field of the two kept, both libraries by absolute path."""
    home = Home(root)
    output = home.install()
    capture, overlay = home.layers()
    assert (capture["name"], overlay["name"]) == (CAPTURE, OVERLAY)
    assert capture["library_path"] == str(home.libraries / "libcapframex_layer.so")
    assert overlay["library_path"] == str(home.libraries / "libcfx_osd_vklayer.so")
    assert capture["disable_environment"] == {"DISABLE_CAPFRAMEX_LAYER": "1"}
    assert overlay["disable_environment"] == {"DISABLE_CAPFRAMEX_VULKAN_LAYER": "1"}
    assert overlay["implementation_version"] == "7" and len(overlay["functions"]) == 1
    assert home.files() == [
        ".config/systemd/user/capframex-daemon.service", ".local/bin/capframex-daemon",
        ".local/lib/capframex/libcapframex_layer.so", ".local/lib/capframex/libcfx_osd_vklayer.so",
        ".local/share/doc/capframex/THIRD-PARTY-NOTICES.txt",
        ".local/share/vulkan/implicit_layer.d/capframex_layer.json", "systemctl.log"], home.files()
    unit = (home.home / ".config/systemd/user/capframex-daemon.service").read_text()
    assert f"ExecStart={home.home}/.local/bin/capframex-daemon\n" in unit, unit
    assert os.access(home.home / ".local/bin/capframex-daemon", os.X_OK)
    assert "overlay layer installed" in output and "Warning" not in output, output


def test_capture_alone(root):
    """Without the overlay's build the capture is installed as before, and an overlay from before goes."""
    home = Home(root)
    home.install()
    home.manifests(overlay=False)
    output = home.install()
    assert [l["name"] for l in home.layers()] == [CAPTURE]
    assert not (home.libraries / "libcfx_osd_vklayer.so").exists()
    assert not (home.home / ".local/share/doc/capframex").exists()
    assert "without the overlay" in output, output


def test_daemon_restarts_only_when_it_changed(root):
    """An update has to end the old daemon: it may not know what the new service says."""
    home = Home(root)
    home.install()
    assert home.systemctl() == ["--user daemon-reload", "--user enable capframex-daemon.service",
                                "--user restart capframex-daemon.service"]
    home.install()
    assert home.systemctl()[-1] == "--user start capframex-daemon.service"
    (home.build / "bin/capframex-daemon").write_bytes(b"\x7fELF daemon 2")
    home.install()
    assert home.systemctl()[-1] == "--user restart capframex-daemon.service"


def test_leaves_the_daemon_of_another_home_alone(root):
    home = Home(root, managed=False)
    assert "start" in home.install()
    home.run("uninstall-user.sh")
    assert home.systemctl() == []


def test_replaces_in_one_step(root):
    """A program that runs keeps the library it has open, and a copy that fails leaves the old one."""
    home = Home(root)
    home.install()
    installed = home.libraries / "libcfx_osd_vklayer.so"
    before = installed.read_bytes()
    with installed.open("rb") as running:
        (home.build / "layer/libcfx_osd_vklayer.so").write_bytes(before + b"2" * 65536)
        home.install()
        assert running.read() == before
    updated = installed.read_bytes()
    assert len(updated) == len(before) + 65536
    # No file may grow beyond the size of the capture library: the overlay's copy breaks off.
    limit = (LIBRARY.stat().st_size + 1023) // 1024 + 8
    (home.build / "layer/libcfx_osd_vklayer.so").write_bytes(before + b"3" * 65536)
    home.run("install-user.sh", home.build, expect=1,
             prefix=("bash", "-c", f'trap "" XFSZ; ulimit -f {limit}; exec "$@"', "limited"))
    assert installed.read_bytes() == updated
    assert not [f for f in home.files() if ".new." in f], home.files()


def test_incomplete_build_installs_nothing(root):
    home = Home(root)
    (home.build / "layer/libcfx_osd_vklayer.so").unlink()
    assert "not built" in home.install(expect=1)
    assert home.files() == []


def test_names_another_installation(root):
    """The loader takes a layer from the first manifest that names it."""
    home = Home(root)
    other = root / "system/vulkan/implicit_layer.d"
    other.mkdir(parents=True)
    (other / "mangohud.json").write_text('{"layer": {"name": "VK_LAYER_MANGOHUD_overlay"}}')
    assert "Warning" not in home.install()
    (other / "x.json").write_text(json.dumps({"layer": {"name": OVERLAY}}))
    output = home.install()
    assert output.count("Warning") == 1 and str(other / "x.json") in output, output


def test_uninstall(root):
    home = Home(root)
    home.install()
    home.systemctl()
    foreign = home.manifest.parent / "other.json"
    foreign.write_text("{}")
    home.run("uninstall-user.sh")
    assert home.systemctl() == ["--user disable --now capframex-daemon.service", "--user daemon-reload"]
    assert home.files() == [str(foreign.relative_to(home.home))], home.files()
    assert not home.libraries.exists()
    home.run("uninstall-user.sh")  # nothing there: no error


def test_loader_takes_both_in_order(root):
    """The Vulkan loader itself: both layers, the capture nearer to the application, and their switches."""
    home = Home(root)
    home.install()

    def chain(**more):
        result = subprocess.run([INSTANCE], env={
            **home.environment, "VK_LOADER_DEBUG": "layer", "XDG_DATA_DIRS": "/usr/local/share:/usr/share", **more},
                                capture_output=True, text=True)
        if result.returncode == 77:
            return None
        assert result.returncode == 0, result.stdout + result.stderr
        return re.findall(r'Insert(?:ed)? instance layer "(VK_LAYER_(?:capframex_capture|CAPFRAMEX_overlay))"',
                          result.stdout + result.stderr)

    inserted = chain()
    if inserted is None:
        print("    (skipped: no Vulkan loader or driver)")
        return
    # The loader builds the chain from the driver upwards.
    assert inserted == [OVERLAY, CAPTURE], inserted
    assert chain(DISABLE_CAPFRAMEX_VULKAN_LAYER="1") == [CAPTURE]
    assert chain(DISABLE_CAPFRAMEX_LAYER="1") == [OVERLAY]
    assert chain(VK_LAYER_PATH="/nowhere") == [OVERLAY, CAPTURE]


def main():
    if len(sys.argv) < 5:
        print(__doc__)
        return 2
    wanted = sys.argv[5:]
    tests = [(name, function) for name, function in sorted(globals().items())
             if name.startswith("test_") and callable(function) and (not wanted or name in wanted)]
    failed = 0
    for name, function in tests:
        with tempfile.TemporaryDirectory(prefix="cfx-install-") as directory:
            try:
                function(pathlib.Path(directory))
                print(f"ok    {name}")
            except Exception as error:  # noqa: BLE001 - a test runner reports whatever went wrong
                failed += 1
                print(f"FAIL  {name}: {type(error).__name__}: {error}")
    print(f"{len(tests) - failed} of {len(tests)} tests passed")
    return 1 if failed else 0


if __name__ == "__main__":
    NATIVE, CMAKE, INSTANCE, LIBRARY = (pathlib.Path(a) for a in (sys.argv[1:5] + [""] * 4)[:4])
    sys.exit(main())
