#!/bin/sh
# Installs the CapFrameX telemetry helper for one user (root):
#
#   /usr/local/libexec/capframex-telemetry-helper
#   /etc/systemd/system/capframex-telemetry-helper@.socket and @.service
#   capframex-telemetry-helper@<uid>.socket, enabled and started
#
# and with --lowlevel the second unit, which reads registers (stage 2):
#
#   /etc/systemd/system/capframex-telemetry-helper-lowlevel@.socket and @.service
#   /etc/modules-load.d/capframex-msr.conf (the msr module, loaded now and at every boot)
#   capframex-telemetry-helper-lowlevel@<uid>.socket, enabled and started
#
# It also has the kernel load its driver for the monitoring chip of a desktop's mainboard, unless
# --no-mainboard says not to (mainboard-driver.sh says what that changes).
#
#   sudo install-helper.sh <build directory> [--lowlevel] [--no-mainboard] [--user <name or uid>]
#
# The user is the one who called sudo unless --user names another. The helper runs only when that
# user's CapFrameX service asks it for a value, as a dynamic user with CAP_PERFMON alone (the
# low-level one with CAP_SYS_RAWIO and CAP_DAC_READ_SEARCH); nothing else changes on the machine.
# A distribution package installs the same files below /usr.
# Undo: uninstall-helper.sh.
set -eu

build=
user=${SUDO_UID:-}
lowlevel=
mainboard=1

while [ $# -gt 0 ]; do
    case $1 in
        --user) user=${2:?--user needs a name or a uid}; shift 2 ;;
        --lowlevel) lowlevel=1; shift ;;
        --no-mainboard) mainboard=; shift ;;
        -*) echo "unknown option: $1" >&2; exit 2 ;;
        *) build=$1; shift ;;
    esac
done

[ -n "$build" ] || { echo "usage: install-helper.sh <build directory> [--lowlevel] [--no-mainboard] [--user <name or uid>]" >&2; exit 2; }
[ "$(id -u)" = 0 ] || { echo "install-helper.sh installs a system service and runs as root (sudo)." >&2; exit 1; }
[ -n "$user" ] || { echo "no user: run it through sudo, or give --user" >&2; exit 2; }

uid=$(id -u "$user") || { echo "no such user: $user" >&2; exit 1; }
[ "$uid" != 0 ] || { echo "the helper serves an ordinary user, not root" >&2; exit 1; }

program=$build/bin/capframex-telemetry-helper
[ -f "$program" ] || { echo "not built: $program" >&2; exit 1; }

packaging=$(dirname "$0")
libexec=/usr/local/libexec
units=/etc/systemd/system

install -D -m 755 -o root -g root "$program" "$libexec/capframex-telemetry-helper"

units_to_install="capframex-telemetry-helper@.service capframex-telemetry-helper@.socket"
[ -n "$lowlevel" ] && units_to_install="$units_to_install capframex-telemetry-helper-lowlevel@.service capframex-telemetry-helper-lowlevel@.socket"

for unit in $units_to_install; do
    sed "s|@CFX_HELPER_PATH@|$libexec/capframex-telemetry-helper|" "$packaging/$unit.in" > "$units/$unit"
    chmod 644 "$units/$unit"
done

if [ -n "$lowlevel" ]; then
    # The registers are read through the msr driver's devices.
    echo msr > /etc/modules-load.d/capframex-msr.conf
    modprobe msr
fi

systemctl daemon-reload
systemctl enable --now "capframex-telemetry-helper@$uid.socket"
[ -z "$lowlevel" ] || systemctl enable --now "capframex-telemetry-helper-lowlevel@$uid.socket"

echo "Telemetry helper installed for uid $uid: /run/capframex-telemetry-helper/$uid/helper.sock"
[ -z "$lowlevel" ] || echo "Low-level telemetry helper installed for uid $uid: /run/capframex-telemetry-helper/$uid/lowlevel.sock"

# Without it only the sensors of the board are missing, so a failure here fails nothing.
[ -z "$mainboard" ] || sh "$packaging/mainboard-driver.sh" install || echo "The driver of the mainboard's monitoring chip was not set up." >&2
