#!/usr/bin/env bash
# MovieRoom signalling server (ntfy) - easy install for Ubuntu (Oracle Cloud and others)
#
#   One line:   curl -fsSL https://raw.githubusercontent.com/polemarxos/MovieRoom/main/server/install-ntfy.sh | sudo bash
#   Install:    sudo bash install-ntfy.sh            (uses port 8085)
#               sudo bash install-ntfy.sh 9000       (another port)
#   Remove:     sudo bash install-ntfy.sh --uninstall
#
# Safe to run again: it only fixes what is missing.

set -euo pipefail

PORT="8085"
ACTION="install"
for a in "$@"; do
    case "$a" in
        --uninstall|uninstall) ACTION="uninstall" ;;
        ''|*[!0-9]*) echo "Unknown option: $a"; exit 1 ;;
        *) PORT="$a" ;;
    esac
done

green() { printf '\033[1;32m%s\033[0m\n' "$*"; }
yellow() { printf '\033[1;33m%s\033[0m\n' "$*"; }
red() { printf '\033[1;31m%s\033[0m\n' "$*"; }
step() { printf '\n\033[1;36m==> %s\033[0m\n' "$*"; }

if [ "$(id -u)" -ne 0 ]; then
    red "Please run it with sudo:  sudo bash $0 $*"
    exit 1
fi
if ! command -v apt-get >/dev/null; then
    red "This script is for Ubuntu/Debian (apt)."
    exit 1
fi
if [ "$PORT" -lt 1 ] || [ "$PORT" -gt 65535 ]; then
    red "Port must be between 1 and 65535."
    exit 1
fi

export DEBIAN_FRONTEND=noninteractive
CONF="/etc/ntfy/server.yml"

save_firewall() {
    if command -v netfilter-persistent >/dev/null; then
        netfilter-persistent save >/dev/null 2>&1 || true
    fi
}

# ---------------------------------------------------------------- uninstall
if [ "$ACTION" = "uninstall" ]; then
    step "Removing ntfy"
    OLDPORT=$(grep -oP '^listen-http:\s*"?[^:]*:\K[0-9]+' "$CONF" 2>/dev/null || echo "$PORT")
    systemctl disable --now ntfy >/dev/null 2>&1 || true
    apt-get remove -y ntfy >/dev/null 2>&1 || true
    while iptables -C INPUT -p tcp --dport "$OLDPORT" -m comment --comment movieroom-ntfy -j ACCEPT 2>/dev/null; do
        iptables -D INPUT -p tcp --dport "$OLDPORT" -m comment --comment movieroom-ntfy -j ACCEPT
    done
    if command -v ufw >/dev/null && grep -q "Status: active" <<<"$(ufw status)"; then
        ufw delete allow "$OLDPORT"/tcp >/dev/null 2>&1 || true
    fi
    save_firewall
    rm -f /etc/apt/sources.list.d/ntfy.list /etc/apt/keyrings/ntfy.gpg
    green "Done. ntfy is removed and port $OLDPORT is closed on the server."
    yellow "You can also remove the port $OLDPORT rule from the Oracle Cloud Security List."
    exit 0
fi

# ---------------------------------------------------------------- install
step "1/6  Installing what is needed"
apt-get update -qq
apt-get install -y -qq curl ca-certificates apt-transport-https iptables >/dev/null
# keeps the firewall rule after a reboot (answers its questions automatically)
echo iptables-persistent iptables-persistent/autosave_v4 boolean true | debconf-set-selections
echo iptables-persistent iptables-persistent/autosave_v6 boolean true | debconf-set-selections
apt-get install -y -qq iptables-persistent >/dev/null

step "2/6  Adding the official ntfy package source"
ARCH=$(dpkg --print-architecture)
mkdir -p /etc/apt/keyrings
curl -fsSL -o /etc/apt/keyrings/ntfy.gpg https://archive.ntfy.sh/apt/keyring.gpg
echo "deb [arch=$ARCH signed-by=/etc/apt/keyrings/ntfy.gpg] https://archive.ntfy.sh/apt stable main" > /etc/apt/sources.list.d/ntfy.list
apt-get update -qq

step "3/6  Installing ntfy"
apt-get install -y -qq ntfy >/dev/null
green "ntfy installed ($ARCH)"

step "4/6  Writing the settings ($CONF)"
mkdir -p /etc/ntfy /var/cache/ntfy
if [ -f "$CONF" ] && ! grep -q "MovieRoom" "$CONF"; then
    cp "$CONF" "$CONF.backup-$(date +%Y%m%d-%H%M%S)"
    yellow "Your old settings were kept as a backup next to it."
fi
cat > "$CONF" <<EOF
# MovieRoom signalling server - written by install-ntfy.sh
listen-http: ":$PORT"
cache-file: "/var/cache/ntfy/cache.db"
# MovieRoom only needs messages for a short time
cache-duration: "1h"
# limits against abuse (MovieRoom uses very little)
visitor-request-limit-burst: 120
visitor-request-limit-replenish: "5s"
visitor-message-daily-limit: 3000
EOF
chown -R ntfy:ntfy /var/cache/ntfy 2>/dev/null || true

step "5/6  Starting ntfy"
systemctl enable ntfy >/dev/null 2>&1
systemctl restart ntfy
sleep 2
if grep -q '"healthy":true' <<<"$(curl -fsS "http://127.0.0.1:$PORT/v1/health" || true)"; then
    green "ntfy is running on port $PORT"
else
    red "ntfy did not start. Last log lines:"
    journalctl -u ntfy -n 20 --no-pager || true
    exit 1
fi

step "6/6  Opening port $PORT on the server's firewall"
if ! iptables -C INPUT -p tcp --dport "$PORT" -m comment --comment movieroom-ntfy -j ACCEPT 2>/dev/null; then
    # put it first so Oracle's default REJECT rule doesn't block it
    iptables -I INPUT 1 -p tcp --dport "$PORT" -m comment --comment movieroom-ntfy -j ACCEPT
fi
if command -v ufw >/dev/null && grep -q "Status: active" <<<"$(ufw status)"; then
    ufw allow "$PORT"/tcp >/dev/null
fi
save_firewall
green "Port $PORT is open on the server"

IP=$(curl -fsS -4 --max-time 5 https://api.ipify.org 2>/dev/null || curl -fsS -4 --max-time 5 https://ifconfig.me 2>/dev/null || echo "YOUR-SERVER-IP")

echo
green "============================================================"
green " Done! Your MovieRoom signalling server is ready."
green "============================================================"
echo
echo " In MovieRoom: Settings > Signalling service, type:"
echo
printf '     \033[1;37mhttp://%s:%s\033[0m\n' "$IP" "$PORT"
echo
echo " (on your PC and on every friend's PC)"
echo
yellow " ONE THING LEFT, on the Oracle Cloud website:"
echo "   Networking > Virtual cloud networks > your VCN > Security Lists"
echo "   > Default Security List > Add Ingress Rules:"
echo "       Source CIDR:            0.0.0.0/0"
echo "       IP Protocol:            TCP"
echo "       Destination Port Range: $PORT"
echo
echo " Then open  http://$IP:$PORT  in your PC's browser to check -"
echo " the ntfy page should appear."
echo
