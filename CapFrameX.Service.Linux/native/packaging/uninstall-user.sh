#!/bin/sh
# Removes what install-user.sh installed. Programs that are running keep the layer until they exit.
set -eu

data=${XDG_DATA_HOME:-$HOME/.local/share}
unit_directory=${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user

if command -v systemctl > /dev/null 2>&1 && systemctl --user show-environment > /dev/null 2>&1; then
    systemctl --user disable --now capframex-daemon.service 2> /dev/null || true
fi

rm -f "$unit_directory/capframex-daemon.service"
rm -f "$data/vulkan/implicit_layer.d/capframex_layer.json"
rm -f "$HOME/.local/lib/capframex/libcapframex_layer.so"
rmdir "$HOME/.local/lib/capframex" 2> /dev/null || true
rm -f "$HOME/.local/bin/capframex-daemon"

# The sockets belong to the daemon and go with it; its lock file is all that is left.
rm -f "$HOME/.config/capframex/capframex-daemon.lock"

if command -v systemctl > /dev/null 2>&1 && systemctl --user show-environment > /dev/null 2>&1; then
    systemctl --user daemon-reload
fi

echo "CapFrameX layer and daemon removed."
