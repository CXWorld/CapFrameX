#!/bin/sh
# Installs the layers and the daemon for the calling user only, without root:
#
#   ~/.local/lib/capframex/libcapframex_layer.so
#   ~/.local/lib/capframex/libcfx_osd_vklayer.so                  (the overlay, where the build has it)
#   ~/.local/share/vulkan/implicit_layer.d/capframex_layer.json   (every Vulkan program of the user loads them)
#   ~/.local/share/doc/capframex/THIRD-PARTY-NOTICES.txt          (with the overlay)
#   ~/.local/bin/capframex-daemon
#   ~/.config/systemd/user/capframex-daemon.service               (enabled and started, where systemd runs)
#
#   install-user.sh <build directory>
#
# Run it again to update: programs that are running keep the layers they loaded, a daemon that changed
# is restarted. The build has the overlay when it was configured with CFX_OVERLAY_LAYER_DIR
# (../README.md, "Install").
#
# A distribution package installs the same files below /usr instead (cmake --install).
# Undo: uninstall-user.sh.
set -eu

build=${1:?usage: install-user.sh <build directory>}
layer=$build/layer/libcapframex_layer.so
overlay=$build/layer/libcfx_osd_vklayer.so
notices=$build/layer/THIRD-PARTY-NOTICES.txt
manifest=$build/layer/capframex_layer.json
daemon=$build/bin/capframex-daemon
unit=$(dirname "$0")/capframex-daemon.service.in

grep -qs libcfx_osd_vklayer "$manifest" || overlay=

for file in "$layer" "$manifest" "$daemon" "$unit" ${overlay:+"$overlay" "$notices"}; do
    [ -f "$file" ] || { echo "not built: $file" >&2; exit 1; }
done

data=${XDG_DATA_HOME:-$HOME/.local/share}
config=${XDG_CONFIG_HOME:-$HOME/.config}
library_directory=$HOME/.local/lib/capframex
installed_manifest=$data/vulkan/implicit_layer.d/capframex_layer.json
installed_notices=$data/doc/capframex/THIRD-PARTY-NOTICES.txt
installed_daemon=$HOME/.local/bin/capframex-daemon
installed_unit=$config/systemd/user/capframex-daemon.service

# Puts standard input in a file's place in one step. Half a library is worse than none: Steam's
# container does not start with one, so that no Proton game would run until it is gone.
incomplete=
trap '[ -z "$incomplete" ] || rm -f "$incomplete"' EXIT
trap 'exit 1' HUP INT TERM
put() { # <mode> <file>
    mkdir -p "$(dirname "$2")"
    incomplete=$2.new.$$
    cat > "$incomplete"
    chmod "$1" "$incomplete"
    sync "$incomplete" 2> /dev/null || true
    mv -f "$incomplete" "$2"
    incomplete=
}

# For the replacement of a sed command that is delimited by |.
escaped() { printf '%s\n' "$1" | sed 's/[&|\\]/\\&/g'; }

# The libraries before the manifest that names them.
put 755 "$library_directory/libcapframex_layer.so" < "$layer"
if [ -n "$overlay" ]; then
    put 755 "$library_directory/libcfx_osd_vklayer.so" < "$overlay"
    put 644 "$installed_notices" < "$notices"
fi

# Absolute paths: nothing puts ~/.local/lib on the dynamic loader's search path.
text=$(sed "s|\(\"library_path\" *: *\"\)[^\"]*/\([^/\"]*\"\)|\1$(escaped "$library_directory")/\2|" "$manifest")
put 644 "$installed_manifest" <<EOF
$text
EOF

if [ -z "$overlay" ]; then
    rm -f "$library_directory/libcfx_osd_vklayer.so" "$installed_notices"
    rmdir "$data/doc/capframex" 2> /dev/null || true
fi

text=$(sed "s|^ExecStart=.*|ExecStart=$(escaped "$installed_daemon")|" "$unit")
changed=
cmp -s "$daemon" "$installed_daemon" || changed=yes
[ "$text" = "$(cat "$installed_unit" 2> /dev/null)" ] || changed=yes
put 755 "$installed_daemon" < "$daemon"
put 644 "$installed_unit" <<EOF
$text
EOF

# systemd's user session, but only the one that reads the unit just written: with another HOME
# (a test, a package's staging directory) it would be somebody else's daemon.
reads_the_unit() {
    command -v systemctl > /dev/null 2>&1 || return 1
    case " $(systemctl --user show --property=UnitPath --value 2> /dev/null) " in
        *" $config/systemd/user "*) return 0 ;;
    esac
    return 1
}
if reads_the_unit; then
    systemctl --user daemon-reload
    systemctl --user enable capframex-daemon.service
    if [ -n "$changed" ]; then
        systemctl --user restart capframex-daemon.service
    else
        systemctl --user start capframex-daemon.service
    fi
    echo "capframex-daemon runs as a systemd user service."
else
    echo "No systemd user session here: start $installed_daemon yourself."
fi

# The loader takes a layer from the first manifest that names it.
old_ifs=$IFS
IFS=:
for directory in "$config" ${XDG_CONFIG_DIRS:-/etc/xdg} /etc "$data" ${XDG_DATA_HOME:+"$HOME/.local/share"} ${XDG_DATA_DIRS:-/usr/local/share:/usr/share}; do
    for other in "$directory"/vulkan/implicit_layer.d/*.json; do
        [ -f "$other" ] && [ "$other" != "$installed_manifest" ] || continue
        grep -qE '"VK_LAYER_(capframex_capture|CAPFRAMEX_overlay)"' "$other" || continue
        echo "Warning: $other installs a CapFrameX layer as well; programs may load that one instead." >&2
    done
done
IFS=$old_ifs

if [ -n "$overlay" ]; then
    echo "Capture and overlay layer installed. Programs started from now on load them;"
    echo "DISABLE_CAPFRAMEX_LAYER=1 keeps the capture out of one, DISABLE_CAPFRAMEX_VULKAN_LAYER=1 the overlay."
else
    echo "Capture layer installed, without the overlay. Programs started from now on load it;"
    echo "DISABLE_CAPFRAMEX_LAYER=1 keeps one out."
fi
