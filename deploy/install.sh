#!/usr/bin/env bash
#
# dn42-daemon installer for Linux systemd nodes.
#
# - Installs the Native AOT binary to /usr/local/bin/dn42-daemon
# - Installs the hardened systemd unit
# - Runs `dn42-daemon init` when no configuration exists
# - Enables and (re)starts the service
# - Never modifies firewall rules and never deletes /etc/bird
#
# Usage: sudo ./install.sh --binary ./dn42-daemon --node-name ca1 [options]
#
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
UNIT_SOURCE="${SCRIPT_DIR}/systemd/dn42-daemon.service"
PERSIST_UNIT_SOURCE="${SCRIPT_DIR}/systemd/dn42-daemon-network-persist.service"
NM_DISPATCHER_SOURCE="${SCRIPT_DIR}/networkmanager/90-dn42-daemon"

BINARY=""
NODE_NAME=""
CONFIG_PATH="/etc/dn42-daemon/daemon.json"
STORAGE_ROOT="/var/lib/dn42-daemon"
LISTEN="http://127.0.0.1:8787"
BACKEND="ifupdown"
DRY_RUN=0
USER_CIDRS=0
CIDRS=()

DEFAULT_CONFIG_PATH="/etc/dn42-daemon/daemon.json"
DEFAULT_STORAGE_ROOT="/var/lib/dn42-daemon"
UNIT_PATH="/etc/systemd/system/dn42-daemon.service"
PERSIST_UNIT_PATH="/etc/systemd/system/dn42-daemon-network-persist.service"
NM_DISPATCHER_PATH="/etc/NetworkManager/dispatcher.d/90-dn42-daemon"
HOOK_DIR="/usr/local/lib/dn42-daemon"
BINARY_PATH="/usr/local/bin/dn42-daemon"
DROPIN_DIR="/etc/systemd/system/dn42-daemon.service.d"

usage() {
    cat <<'EOF'
dn42-daemon install script

Usage:
  sudo ./install.sh --binary <path> --node-name <name> [options]

Required:
  --binary <path>        Native AOT Linux binary to install
  --node-name <name>     Node name (^[a-z0-9][a-z0-9-]{0,31}$)

Options:
  --config <path>        daemon.json path (default /etc/dn42-daemon/daemon.json)
  --storage <dir>        State directory (default /var/lib/dn42-daemon)
  --listen <url>         Listen URL (default http://127.0.0.1:8787, http only)
  --allowed-cidr <cidr>  Allowed client CIDR, repeatable (default loopback only)
  --backend <name>       Interface backend: ifupdown, systemd-networkd,
                         netplan, networkmanager or runtime-only (default ifupdown)
  --network-backend <name>  Alias for --backend
  --dry-run              Print actions without changing the system
  -h, --help             Show this help

Notes:
  * Linux + systemd + root are required (except --dry-run).
  * Requires: gpg, ssh-keygen, bird, birdc, ip.
  * Native backends additionally need networkctl (systemd-networkd),
    netplan (netplan) or nmcli (networkmanager).
  * Existing configuration is never overwritten.
  * Firewall rules are NOT modified. /etc/bird is NOT deleted.
EOF
}

log() { printf '[install] %s\n' "$*"; }
warn() { printf '[install] warning: %s\n' "$*" >&2; }
die() { printf '[install] error: %s\n' "$*" >&2; exit 1; }
usage_error() { printf '[install] error: %s\n' "$*" >&2; usage >&2; exit 2; }

run() {
    if (( DRY_RUN )); then
        printf '[dry-run]'
        printf ' %q' "$@"
        printf '\n'
        return 0
    fi
    "$@"
}

write_file() {
    local dest=$1
    local content=$2
    if (( DRY_RUN )); then
        printf '[dry-run] write %s:\n%s\n' "$dest" "$content"
        return 0
    fi
    install -d -m 0755 "$(dirname -- "$dest")"
    printf '%s\n' "$content" >"$dest"
    chmod 0644 "$dest"
}

require_absolute() {
    local value=$1 name=$2
    [[ -n $value ]] || usage_error "--${name} must not be empty"
    [[ $value == /* ]] || usage_error "--${name} must be an absolute path: ${value}"
}

check_command() {
    local name=$1
    shift
    local candidate
    for candidate in "$@"; do
        if [[ -x $candidate ]] || command -v "$candidate" >/dev/null 2>&1; then
            return 0
        fi
    done
    if (( DRY_RUN )); then
        warn "missing dependency: ${name} (dry-run continues)"
        return 0
    fi
    die "missing dependency: ${name}. Install it before running this script."
}

# ---------------------------------------------------------------- arguments

while (($# > 0)); do
    case "$1" in
        --binary)
            [[ $# -ge 2 ]] || usage_error "--binary requires a value"
            BINARY=$2
            shift 2
            ;;
        --node-name)
            [[ $# -ge 2 ]] || usage_error "--node-name requires a value"
            NODE_NAME=$2
            shift 2
            ;;
        --config)
            [[ $# -ge 2 ]] || usage_error "--config requires a value"
            CONFIG_PATH=$2
            shift 2
            ;;
        --storage)
            [[ $# -ge 2 ]] || usage_error "--storage requires a value"
            STORAGE_ROOT=$2
            shift 2
            ;;
        --listen)
            [[ $# -ge 2 ]] || usage_error "--listen requires a value"
            LISTEN=$2
            shift 2
            ;;
        --allowed-cidr)
            [[ $# -ge 2 ]] || usage_error "--allowed-cidr requires a value"
            CIDRS+=("$2")
            USER_CIDRS=1
            shift 2
            ;;
        --backend|--network-backend)
            [[ $# -ge 2 ]] || usage_error "$1 requires a value"
            BACKEND=$2
            shift 2
            ;;
        --dry-run)
            DRY_RUN=1
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            usage_error "unknown argument: $1"
            ;;
    esac
done

[[ -n $BINARY ]] || usage_error "--binary is required"
[[ -n $NODE_NAME ]] || usage_error "--node-name is required"
[[ $NODE_NAME =~ ^[a-z0-9][a-z0-9-]{0,31}$ ]] || usage_error "invalid node name: ${NODE_NAME}"
[[ $LISTEN == http://* ]] || usage_error "--listen must be an absolute http:// URL: ${LISTEN}"
require_absolute "$CONFIG_PATH" config
require_absolute "$STORAGE_ROOT" storage

if ((${#CIDRS[@]} == 0)); then
    CIDRS=("127.0.0.1/32" "::1/128")
fi

case "$LISTEN" in
    http://127.*|http://localhost*|http://\[::1\]*) NON_LOOPBACK=0 ;;
    *) NON_LOOPBACK=1 ;;
esac

BACKEND=$(printf '%s' "$BACKEND" | tr '[:upper:]' '[:lower:]')
case "$BACKEND" in
    ifupdown|systemd-networkd|netplan|networkmanager|runtime-only) ;;
    *) usage_error "unsupported backend '${BACKEND}' (use ifupdown, systemd-networkd, netplan, networkmanager or runtime-only)" ;;
esac

if [[ $BACKEND == "runtime-only" ]]; then
    warn "backend 'runtime-only' does not persist interfaces; state is lost after reboot"
fi

if (( NON_LOOPBACK )) && (( USER_CIDRS == 0 )); then
    warn "--listen is not a loopback address but no --allowed-cidr was given;"
    warn "only loopback clients would be accepted. Add --allowed-cidr <cidr> or use an SSH tunnel."
fi

# ---------------------------------------------------------------- preflight

log "checking platform"
[[ $(uname -s) == "Linux" ]] || die "this installer only supports Linux (found: $(uname -s))"

if (( DRY_RUN )); then
    if (( EUID != 0 )); then
        warn "not running as root; dry-run only, nothing will be changed"
    fi
else
    (( EUID == 0 )) || die "must be run as root (try: sudo $0 ...)"
fi

[[ -d /run/systemd/system ]] || die "systemd is not the init system on this host"
check_command "systemctl" systemctl

log "checking dependencies"
check_command "gpg" gpg
check_command "ssh-keygen" ssh-keygen
check_command "bird" /usr/sbin/bird bird
check_command "birdc" /usr/sbin/birdc birdc
check_command "ip" ip /usr/sbin/ip /sbin/ip

case "$BACKEND" in
    systemd-networkd)
        check_command "networkctl" networkctl /usr/bin/networkctl
        ;;
    netplan)
        check_command "netplan" netplan /usr/sbin/netplan /usr/bin/netplan
        ;;
    networkmanager)
        check_command "nmcli" nmcli /usr/bin/nmcli
        ;;
esac

if [[ ! -f $BINARY ]]; then
    if (( DRY_RUN )); then
        warn "binary not found: ${BINARY} (dry-run continues)"
    else
        die "binary not found: ${BINARY}"
    fi
fi
if [[ -f $BINARY && ! -x $BINARY ]]; then
    if (( DRY_RUN )); then
        warn "binary is not executable: ${BINARY} (dry-run continues)"
    else
        die "binary is not executable: ${BINARY}"
    fi
fi
if [[ -f $BINARY ]] && command -v file >/dev/null 2>&1; then
    if ! file -b "$BINARY" | grep -q 'ELF'; then
        if (( DRY_RUN )); then
            warn "binary does not look like a Linux ELF file: ${BINARY} (dry-run continues)"
        else
            die "binary does not look like a Linux ELF file (Windows AOT cannot run on Linux): ${BINARY}"
        fi
    fi
fi
[[ -f $UNIT_SOURCE ]] || die "systemd unit not found: ${UNIT_SOURCE}"
[[ -f $PERSIST_UNIT_SOURCE ]] || die "physical persistence unit not found: ${PERSIST_UNIT_SOURCE}"
if [[ $BACKEND == "networkmanager" ]]; then
    [[ -f $NM_DISPATCHER_SOURCE ]] || die "NetworkManager dispatcher not found: ${NM_DISPATCHER_SOURCE}"
fi

if [[ ! -d /etc/bird ]]; then
    warn "/etc/bird does not exist; creating it (Bird itself is not installed by this script)"
    run install -d -m 0755 /etc/bird
fi

case "$BACKEND" in
    ifupdown)
        for dir in /etc/network/interfaces.d /etc/network/if-up.d; do
            if [[ ! -d $dir ]]; then
                warn "missing ${dir}; interface persistence will not work until it is created"
            fi
        done
        ;;
    systemd-networkd)
        run install -d -m 0755 /etc/systemd/network
        ;;
    netplan)
        run install -d -m 0755 /etc/netplan
        ;;
    networkmanager)
        run install -d -m 0700 /etc/NetworkManager/system-connections
        run install -d -m 0755 /etc/NetworkManager/dispatcher.d
        ;;
esac
run install -d -m 0755 "$HOOK_DIR"

# ---------------------------------------------------------------- install

log "creating directories"
run install -d -m 0755 /usr/local/bin
run install -d -m 0700 "$(dirname -- "$CONFIG_PATH")"
run install -d -m 0700 "$STORAGE_ROOT"

log "installing binary to ${BINARY_PATH}"
run install -m 0755 "$BINARY" "$BINARY_PATH"

log "installing systemd unit to ${UNIT_PATH}"
run install -m 0644 "$UNIT_SOURCE" "$UNIT_PATH"

log "installing physical persistence unit to ${PERSIST_UNIT_PATH}"
run install -m 0644 "$PERSIST_UNIT_SOURCE" "$PERSIST_UNIT_PATH"

if [[ $BACKEND == "networkmanager" ]]; then
    log "installing NetworkManager dispatcher to ${NM_DISPATCHER_PATH}"
    run install -m 0755 "$NM_DISPATCHER_SOURCE" "$NM_DISPATCHER_PATH"
fi

DROPIN=""
if [[ $STORAGE_ROOT != "$DEFAULT_STORAGE_ROOT" ]]; then
    DROPIN+="# Custom storage root from deploy/install.sh
[Service]
ReadWritePaths=${STORAGE_ROOT}
"
fi
if [[ $CONFIG_PATH != "$DEFAULT_CONFIG_PATH" ]]; then
    DROPIN+="
# Custom configuration path from deploy/install.sh
[Unit]
ConditionPathExists=
ConditionPathExists=${CONFIG_PATH}
[Service]
ExecStartPre=
ExecStartPre=-${BINARY_PATH} doctor --config ${CONFIG_PATH}
ExecStart=
ExecStart=${BINARY_PATH} run --config ${CONFIG_PATH}
"
fi
if [[ -n $DROPIN ]]; then
    log "writing drop-in ${DROPIN_DIR}/10-install.conf"
    write_file "${DROPIN_DIR}/10-install.conf" "$DROPIN"
fi

# ---------------------------------------------------------------- config

patch_config() {
    if (( DRY_RUN )); then
        log "[dry-run] would set listen=${LISTEN} backend=${BACKEND} allowedCidrs=${CIDRS[*]}"
        return 0
    fi
    if ! command -v python3 >/dev/null 2>&1; then
        warn "python3 not found; leaving listen/allowedCidrs/backend at generated defaults"
        warn "edit ${CONFIG_PATH} manually: listen=${LISTEN}, backend=${BACKEND}, allowedCidrs=${CIDRS[*]}"
        return 0
    fi
    DN42_LISTEN="$LISTEN" \
    DN42_BACKEND="$BACKEND" \
    DN42_CIDRS="$(printf '%s\n' "${CIDRS[@]}")" \
    python3 - "$CONFIG_PATH" <<'PY'
import json
import os
import sys

path = sys.argv[1]
with open(path, encoding="utf-8") as handle:
    document = json.load(handle)

document["listen"] = [os.environ["DN42_LISTEN"]]
document["allowedCidrs"] = [line for line in os.environ["DN42_CIDRS"].splitlines() if line]
document.setdefault("network", {})["backend"] = os.environ["DN42_BACKEND"]

with open(path, "w", encoding="utf-8", newline="\n") as handle:
    json.dump(document, handle, indent=2)
    handle.write("\n")
PY
    chmod 0600 "$CONFIG_PATH" 2>/dev/null || true
    log "updated ${CONFIG_PATH}: listen=${LISTEN}, backend=${BACKEND}"
}

if [[ -f $CONFIG_PATH ]]; then
    log "configuration already exists, leaving it unchanged: ${CONFIG_PATH}"
    if ! grep -q "\"nodeName\"[[:space:]]*:[[:space:]]*\"${NODE_NAME}\"" "$CONFIG_PATH"; then
        warn "configuration nodeName does not match --node-name '${NODE_NAME}'; check ${CONFIG_PATH}"
    fi
    if [[ $LISTEN != "http://127.0.0.1:8787" ]] || (( USER_CIDRS )) || [[ $BACKEND != "ifupdown" ]]; then
        warn "--listen/--allowed-cidr/--backend are only applied when the configuration is created;"
        warn "edit ${CONFIG_PATH} manually and restart the service to change them"
    fi
    warn "existing configuration is used as-is; verify storage.root matches --storage '${STORAGE_ROOT}'"
else
    log "creating configuration with dn42-daemon init"
    run "$BINARY_PATH" init --node-name "$NODE_NAME" --config "$CONFIG_PATH" --storage "$STORAGE_ROOT"
    patch_config
fi

# ---------------------------------------------------------------- service

log "enabling dn42-daemon.service"
run systemctl daemon-reload
run systemctl enable dn42-daemon.service
log "enabling dn42-daemon-network-persist.service"
run systemctl enable dn42-daemon-network-persist.service

if systemctl is-active --quiet dn42-daemon.service 2>/dev/null; then
    log "restarting dn42-daemon.service"
    run systemctl restart dn42-daemon.service
else
    log "starting dn42-daemon.service"
    run systemctl start dn42-daemon.service
fi

if (( ! DRY_RUN )); then
    sleep 1
    if systemctl is-active --quiet dn42-daemon.service; then
        log "service is active"
    else
        warn "service is not active; inspect: journalctl -u dn42-daemon -n 100 --no-pager"
    fi
fi

# ---------------------------------------------------------------- summary

FINGERPRINT=""
FINGERPRINT_FILE="${STORAGE_ROOT}/identity/node.fingerprint"
if [[ -r $FINGERPRINT_FILE ]]; then
    FINGERPRINT=$(tr -d '[:space:]' <"$FINGERPRINT_FILE")
fi

printf '\n'
log "installation complete"
printf '  binary   : %s\n' "$BINARY_PATH"
printf '  config   : %s\n' "$CONFIG_PATH"
printf '  storage  : %s\n' "$STORAGE_ROOT"
printf '  unit     : %s\n' "$UNIT_PATH"
printf '  persist  : %s\n' "$PERSIST_UNIT_PATH"
printf '  backend  : %s (requested)\n' "$BACKEND"
printf '  listen   : %s\n' "$LISTEN"
printf '  allowed  : %s\n' "${CIDRS[*]}"
if [[ -n $FINGERPRINT ]]; then
    printf '  pgp fpr  : %s\n' "$FINGERPRINT"
else
    printf '  pgp fpr  : (not generated yet)\n'
fi
printf '\n'

cat <<EOF
Next steps:
  1. Verify the node identity fingerprint out-of-band before trusting it:
       sudo cat ${FINGERPRINT_FILE}
       sudo gpg --homedir ${STORAGE_ROOT}/gnupg --with-colons --fingerprint
     init generates the node PGP identity (RSA-4096 sign + encr) automatically.
     If it is missing, ensure gpg is installed and re-run init --force.

  2. Add client trust entries (identity prefixes: pgp:<FPR> / ssh:<principal>):
       sudo dn42-daemon trust add --type pgp --name laptop --role admin \\
         --file client.pub.asc --config ${CONFIG_PATH}
       sudo dn42-daemon trust add --type ssh --name alice --role readonly \\
         --principal alice --file ~/.ssh/id_ed25519.pub --config ${CONFIG_PATH}

  3. Check the daemon:
       sudo systemctl status dn42-daemon --no-pager
       sudo journalctl -u dn42-daemon -n 50 --no-pager
       curl -fsS http://127.0.0.1:8787/v1/health

  4. Remote access (recommended): use an SSH tunnel instead of opening a port:
       ssh -N -L 8787:127.0.0.1:8787 root@<node>

  5. Firewall rules were NOT changed by this script. If you bound to a
     non-loopback address, restrict port 8787 to the intended sources yourself.

  6. /etc/bird was not deleted or replaced. Legacy conf.d/templates/peers
     files are left in place; review them before removing anything.
EOF
