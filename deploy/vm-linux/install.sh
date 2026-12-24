#!/usr/bin/env bash
# Installs or upgrades one service on a Linux VM as a systemd service. Run as root.
#   ./install.sh <name> <published folder> <version>     e.g. ./install.sh audit ./linux-x64/audit 0.1.0
#   ./install.sh <name> --rollback <version>             switch back to a version already on this machine
set -euo pipefail
name=${1:?name}; source=${2:?folder}; version=${3:?version}
[[ $name =~ ^[a-z0-9-]+$ && $version =~ ^[A-Za-z0-9._-]+$ ]] || { echo "Bad name or version" >&2; exit 1; }
base=/opt/platform/$name; target=$base/$version; settings=/etc/platform/$name.json

id platform &>/dev/null || useradd --system --no-create-home --shell /usr/sbin/nologin platform
if ! ldconfig -p | grep -q libicuuc; then echo "Install the ICU library first (RHEL: dnf install libicu)." >&2; exit 1; fi

if [ "$source" != --rollback ]; then
  [ ! -e "$target" ] || { echo "$target already exists; use a new version number." >&2; exit 1; }
  install -d "$base"
  cp -r "$source" "$target"
  chown -R root:root "$target"; chmod -R u=rwX,go=rX "$target"
fi
exe=$(find "$target" -maxdepth 1 -name '*.runtimeconfig.json' -printf '%f\n' | sed 's/\.runtimeconfig\.json$//' | head -1)
[ -n "$exe" ] || { echo "No program found in $target" >&2; exit 1; }
chmod 755 "$target/$exe"

install -d -m 750 -g platform /etc/platform
install -d -m 750 -o platform -g platform "/var/lib/platform/$name"
if [ ! -f "$settings" ]; then echo "Create $settings (see deploy/settings), then run: $0 $name --rollback $version   (sets permissions and starts it)"; fi

ln -sfn "$target" "$base/current"
cat > "/etc/systemd/system/platform-$name.service" <<UNIT
[Unit]
Description=Platform $name
After=network-online.target
Wants=network-online.target

[Service]
Type=notify
User=platform
WorkingDirectory=$base/current
ExecStart=$base/current/$exe
Environment=PLATFORM_CONFIG=$settings
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=/var/lib/platform/$name

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
if [ -f "$settings" ]; then
  chown root:platform "$settings"; chmod 640 "$settings"
  systemctl enable "platform-$name"
  systemctl restart "platform-$name"
  systemctl --no-pager --lines=0 status "platform-$name"
fi
