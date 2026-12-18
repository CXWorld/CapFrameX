#!/bin/sh
# Removes what install-user.sh installed. Programs that are running keep the layers until they exit.
set -eu

data=${XDG_DATA_HOME:-$HOME/.local/share}
config=${XDG_CONFIG_HOME:-$HOME/.config}

# Only the session that reads the unit: see install-user.sh.
systemd=
reads_the_unit() {
    command -v systemctl > /dev/null 2>&1 || return 1
    case " $(systemctl --user show --property=UnitPath --value 2> /dev/null) " in
        *" $config/systemd/user "*) return 0 ;;
    esac
    return 1
}
if reads_the_unit; then
    systemd=yes
    systemctl --user disable --now capframex-daemon.service 2> /dev/null || true
fi

# The manifest before the libraries it names.
rm -f "$data/vulkan/implicit_layer.d/capframex_layer.json"
rm -f "$HOME/.local/lib/capframex/libcapframex_layer.so" "$HOME/.local/lib/capframex/libcfx_osd_vklayer.so"
rmdir "$HOME/.local/lib/capframex" 2> /dev/null || true
rm -f "$data/doc/capframex/THIRD-PARTY-NOTICES.txt"
rmdir "$data/doc/capframex" 2> /dev/null || true
rm -f "$config/systemd/user/capframex-daemon.service"
rm -f "$HOME/.local/bin/capframex-daemon"

# The sockets belong to the daemon and go with it; its lock file is all that is left.
rm -f "$HOME/.config/capframex/capframex-daemon.lock"

[ -z "$systemd" ] || systemctl --user daemon-reload

echo "CapFrameX layers and daemon removed."
