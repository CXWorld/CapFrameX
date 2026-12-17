#!/bin/sh
# Installs the layer and the daemon for the calling user only, without root:
#
#   ~/.local/lib/capframex/libcapframex_layer.so
#   ~/.local/share/vulkan/implicit_layer.d/capframex_layer.json   (every Vulkan program of the user loads it)
#   ~/.local/bin/capframex-daemon
#   ~/.config/systemd/user/capframex-daemon.service               (enabled and started, where systemd runs)
#
#   install-user.sh <build directory>
#
# A distribution package installs the same files below /usr instead (cmake --install).
# Undo: uninstall-user.sh.
set -eu

build=${1:?usage: install-user.sh <build directory>}
layer=$build/layer/libcapframex_layer.so
daemon=$build/bin/capframex-daemon

for file in "$layer" "$daemon"; do
    [ -f "$file" ] || { echo "not built: $file" >&2; exit 1; }
done

data=${XDG_DATA_HOME:-$HOME/.local/share}
library_directory=$HOME/.local/lib/capframex
manifest_directory=$data/vulkan/implicit_layer.d
unit_directory=${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user

install -D -m 755 "$layer" "$library_directory/libcapframex_layer.so"
install -D -m 755 "$daemon" "$HOME/.local/bin/capframex-daemon"

# An absolute path: nothing puts ~/.local/lib on the dynamic loader's search path.
mkdir -p "$manifest_directory"
sed "s|\"library_path\": \"[^\"]*\"|\"library_path\": \"$library_directory/libcapframex_layer.so\"|" \
    "$build/layer/capframex_layer.json" > "$manifest_directory/capframex_layer.json"

mkdir -p "$unit_directory"
sed "s|^ExecStart=.*|ExecStart=$HOME/.local/bin/capframex-daemon|" \
    "$(dirname "$0")/capframex-daemon.service.in" > "$unit_directory/capframex-daemon.service"

if command -v systemctl > /dev/null 2>&1 && systemctl --user show-environment > /dev/null 2>&1; then
    systemctl --user daemon-reload
    systemctl --user enable --now capframex-daemon.service
    echo "capframex-daemon runs as a systemd user service."
else
    echo "No systemd user session here: start $HOME/.local/bin/capframex-daemon yourself."
fi

echo "Layer installed. Programs started from now on load it; DISABLE_CAPFRAMEX_LAYER=1 keeps one out."
