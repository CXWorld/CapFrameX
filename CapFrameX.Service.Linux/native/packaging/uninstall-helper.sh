#!/bin/sh
# Removes what install-helper.sh installed, for every user it was installed for (root).
#   sudo uninstall-helper.sh
# A helper that runs is stopped; its socket directory goes with its socket units.
set -eu

[ "$(id -u)" = 0 ] || { echo "uninstall-helper.sh removes a system service and runs as root (sudo)." >&2; exit 1; }

units=/etc/systemd/system

for unit in $(systemctl list-units --all --plain --no-legend 'capframex-telemetry-helper*@*' | awk '{print $1}'); do
    systemctl disable --now "$unit" 2> /dev/null || systemctl stop "$unit" 2> /dev/null || true
done

for unit in $(systemctl list-unit-files --plain --no-legend 'capframex-telemetry-helper*@*.socket' | awk '{print $1}'); do
    systemctl disable "$unit" 2> /dev/null || true
done

rm -f "$units"/capframex-telemetry-helper@.service "$units"/capframex-telemetry-helper@.socket
rm -f "$units"/capframex-telemetry-helper-lowlevel@.service "$units"/capframex-telemetry-helper-lowlevel@.socket
rm -f /usr/local/libexec/capframex-telemetry-helper
rm -f /etc/modules-load.d/capframex-msr.conf
sh "$(dirname "$0")/mainboard-driver.sh" remove
rmdir /run/capframex-telemetry-helper/* /run/capframex-telemetry-helper 2> /dev/null || true

systemctl daemon-reload
systemctl reset-failed 'capframex-telemetry-helper*' 2> /dev/null || true

echo "CapFrameX telemetry helper removed. A module it had loaded (msr) stays loaded until the next boot."
