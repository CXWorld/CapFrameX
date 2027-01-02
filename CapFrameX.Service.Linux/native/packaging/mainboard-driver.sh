#!/bin/sh
# Has the kernel load its driver for this mainboard's monitoring chip, so that CapFrameX can show
# fan speeds, voltages and the temperatures of the board (root):
#
#   /etc/modules-load.d/capframex-mainboard.conf (the driver that found a chip, at every boot)
#
#   sudo mainboard-driver.sh install|remove|status
#
# These drivers belong to the kernel, but nothing loads them by itself: the chip sits where no
# device announces itself, so a driver has to look. Each is asked once; one that finds no chip
# refuses to load and leaves nothing behind. Only on a desktop: a notebook has an embedded
# controller in that place, which its own drivers read. No option of a driver is set, none is
# forced, and nothing is written for a driver something else loads already.
set -eu

root=${CFX_SYSTEM_ROOT:-} # a stand-in for the tests
conf=$root/etc/modules-load.d/capframex-mainboard.conf
drivers="nct6775 nct6683 it87"

loaded() { [ -d "$root/sys/module/$1" ]; }

# A driver that found its chip has a device: /sys/bus/platform/drivers/nct6775/nct6775.656.
bound() { ls -d "$root/sys/bus/platform/drivers/$1/$1".* > /dev/null 2>&1; }

ours() { grep -qx "$1" "$conf" 2> /dev/null; }

desktop() {
    # The form factors of the SMBIOS that are no notebook, tablet or handheld.
    case $(cat "$root/sys/class/dmi/id/chassis_type" 2> /dev/null) in
        3 | 4 | 5 | 6 | 7 | 13 | 15 | 16 | 17 | 23 | 24 | 35 | 36) return 0 ;;
    esac
    return 1
}

needs_root() {
    [ -n "$root" ] || [ "$(id -u)" = 0 ] || { echo "mainboard-driver.sh $1 changes what the system loads and runs as root (sudo)." >&2; exit 1; }
}

install_driver() {
    if ! desktop; then
        echo "Mainboard sensors: not a desktop, nothing to load."
        return
    fi

    found=
    others=

    for driver in $drivers; do
        if loaded "$driver"; then
            if bound "$driver"; then
                if ours "$driver"; then found="$found $driver"; else others="$others $driver"; fi
            fi
        elif modprobe "$driver" 2> /dev/null; then
            if bound "$driver"; then found="$found $driver"; else modprobe -r "$driver" 2> /dev/null || true; fi
        fi
    done

    if [ -n "$found" ]; then
        mkdir -p "$(dirname "$conf")"
        {
            echo "# The monitoring chip of this mainboard, for CapFrameX. Written by mainboard-driver.sh."
            for driver in $found; do echo "$driver"; done
        } > "$conf"
        echo "Mainboard sensors:$found loaded, now and at every boot."
    else
        rm -f "$conf"
        [ -n "$others" ] || echo "Mainboard sensors: no driver of this kernel knows the monitoring chip."
    fi

    [ -z "$others" ] || echo "Mainboard sensors:$others is loaded already, by something else."
}

remove_driver() {
    if [ -f "$conf" ]; then
        rm -f "$conf"
        echo "Mainboard sensors: the driver is no longer loaded at boot. It stays loaded until then."
    fi
}

status() {
    for driver in $drivers; do
        if ! loaded "$driver"; then state="not loaded"; elif bound "$driver"; then state="reads a chip"; else state="loaded, without a chip"; fi
        if ours "$driver"; then state="$state, loaded at boot for CapFrameX"; fi
        echo "$driver: $state"
    done
}

case ${1:-} in
    install) needs_root install; install_driver ;;
    remove) needs_root remove; remove_driver ;;
    status) status ;;
    *) echo "usage: mainboard-driver.sh install|remove|status" >&2; exit 2 ;;
esac
