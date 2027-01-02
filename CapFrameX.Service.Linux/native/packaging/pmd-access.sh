#!/bin/sh
# Lets whoever sits at this PC use a BENCHLAB, the power measurement device (root):
#
#   /etc/udev/rules.d/70-capframex-pmd.rules
#
#   sudo pmd-access.sh install|remove|status
#
# Linux keeps serial ports for a group (dialout, on Arch uucp) that a new user is not in. The rule
# opens this one device to the person at the screen and nobody else, for as long as they are signed in.
#
# A Powenetics v2 has no rule. It is a plain USB serial adapter: its numbers on USB are those of
# the adapter's chip, which 3D printers, controllers and modems have as well, and a rule for them
# would open all of these to every program of the user. Whoever has one joins the group:
#
#   sudo usermod -aG dialout <user>
set -eu

root=${CFX_SYSTEM_ROOT:-} # a stand-in for the tests
name=70-capframex-pmd.rules
rule=$root/etc/udev/rules.d/$name

needs_root() {
    [ -n "$root" ] || [ "$(id -u)" = 0 ] || { echo "pmd-access.sh $1 changes who may use a device and runs as root (sudo)." >&2; exit 1; }
}

reload() { udevadm control --reload; }

# The serial ports with the numbers of a BENCHLAB.
ports() {
    for tty in "$root"/sys/class/tty/ttyACM*; do
        [ "$(cat "$tty/device/../idVendor" 2> /dev/null):$(cat "$tty/device/../idProduct" 2> /dev/null)" = 0483:5740 ] || continue
        echo "/dev/${tty##*/}"
    done
}

install_rule() {
    mkdir -p "$(dirname "$rule")"
    cp "$(dirname "$0")/$name" "$rule.new"
    chmod 644 "$rule.new"
    mv -f "$rule.new" "$rule"
    reload
    # For one that is connected already.
    udevadm trigger --action=change --subsystem-match=tty --property-match=ID_MODEL_ID=5740
    echo "BENCHLAB: whoever sits at this PC may use it from now on."
}

remove_rule() {
    if [ -f "$rule" ]; then
        rm -f "$rule"
        reload
        echo "BENCHLAB: the rule is gone. One that is connected stays open to you until it is unplugged."
    fi
}

status() {
    if [ -f "$rule" ]; then echo "rule: installed"; else echo "rule: not installed"; fi
    for port in $(ports); do
        if [ -r "$root$port" ] && [ -w "$root$port" ]; then echo "$port: $(id -un) may use it"; else echo "$port: $(id -un) may not use it"; fi
    done
}

case ${1:-} in
    install) needs_root install; install_rule ;;
    remove) needs_root remove; remove_rule ;;
    status) status ;;
    *) echo "usage: pmd-access.sh install|remove|status" >&2; exit 2 ;;
esac
