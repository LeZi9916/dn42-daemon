#!/usr/bin/env bash
#
# dn42-daemon installer for Linux systemd nodes.
#
# - Installs the Native AOT binary to /usr/local/bin/dn42-daemon
# - Installs the hardened systemd unit
# - Runs `dn42-daemon init` when no configuration exists
# - Enables and (re)starts the service
# - Ships a restricted SSH configuration example for manual installation
#
# Usage: sudo ./install.sh --binary ./dn42-daemon --node-name ca1 [options]
#
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
UNIT_SOURCE="${SCRIPT_DIR}/systemd/dn42-daemon.service"
PERSIST_UNIT_SOURCE="${SCRIPT_DIR}/systemd/dn42-daemon-network-persist.service"
NM_DISPATCHER_SOURCE="${SCRIPT_DIR}/networkmanager/90-dn42-daemon"
SSH_CONFIG_SOURCE="${SCRIPT_DIR}/sshd/dn42-daemon.conf"
SSH_POLICY_CHECK_SOURCE="${SCRIPT_DIR}/sshd/check-policy.sh"

BINARY=""
NODE_NAME=""
CONFIG_PATH="/etc/dn42-daemon/daemon.json"
STORAGE_ROOT="/var/lib/dn42-daemon"
BACKEND="ifupdown"
DRY_RUN=0

DEFAULT_CONFIG_PATH="/etc/dn42-daemon/daemon.json"
DEFAULT_STORAGE_ROOT="/var/lib/dn42-daemon"
UNIT_PATH="/etc/systemd/system/dn42-daemon.service"
PERSIST_UNIT_PATH="/etc/systemd/system/dn42-daemon-network-persist.service"
NM_DISPATCHER_PATH="/etc/NetworkManager/dispatcher.d/90-dn42-daemon"
HOOK_DIR="/usr/local/lib/dn42-daemon"
BINARY_PATH="/usr/local/bin/dn42-daemon"
DROPIN_DIR="/etc/systemd/system/dn42-daemon.service.d"
SSH_CONFIG_SAMPLE_DIR="/usr/local/share/dn42-daemon"
SSH_GROUP="dn42-ssh"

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
  --backend <name>       Interface backend: ifupdown, systemd-networkd,
                         netplan, networkmanager or runtime-only (default ifupdown)
  --network-backend <name>  Alias for --backend
  --dry-run              Print actions without changing the system
  -h, --help             Show this help

Notes:
  * Linux + systemd + root are required (except --dry-run).
  * Requires: OpenSSH server, bird, birdc, ip, and python3.
  * Native backends additionally need networkctl (systemd-networkd),
    netplan (netplan) or nmcli (networkmanager).
  * Existing configuration must already use schemaVersion 2 and is never overwritten.
  * SSH accounts, keys, and live sshd configuration are managed separately.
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
require_absolute "$CONFIG_PATH" config
require_absolute "$STORAGE_ROOT" storage

BACKEND=$(printf '%s' "$BACKEND" | tr '[:upper:]' '[:lower:]')
case "$BACKEND" in
    ifupdown|systemd-networkd|netplan|networkmanager|runtime-only) ;;
    *) usage_error "unsupported backend '${BACKEND}' (use ifupdown, systemd-networkd, netplan, networkmanager or runtime-only)" ;;
esac

if [[ $BACKEND == "runtime-only" ]]; then
    warn "backend 'runtime-only' does not persist interfaces; state is lost after reboot"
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
check_command "OpenSSH server" /usr/sbin/sshd sshd
check_command "python3" python3
check_command "getent" getent
check_command "groupadd" /usr/sbin/groupadd groupadd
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
[[ -f $SSH_CONFIG_SOURCE ]] || die "SSH configuration example not found: ${SSH_CONFIG_SOURCE}"
[[ -f $SSH_POLICY_CHECK_SOURCE ]] || die "SSH policy checker not found: ${SSH_POLICY_CHECK_SOURCE}"
if [[ $BACKEND == "networkmanager" ]]; then
    [[ -f $NM_DISPATCHER_SOURCE ]] || die "NetworkManager dispatcher not found: ${NM_DISPATCHER_SOURCE}"
fi

if [[ -e $CONFIG_PATH ]] && (( ! DRY_RUN )); then
    if ! python3 - "$CONFIG_PATH" <<'CHECK_SCHEMA'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
raise SystemExit(0 if isinstance(document, dict) and document.get("schemaVersion") == 2 else 1)
CHECK_SCHEMA
    then
        die "migrate ${CONFIG_PATH} to schemaVersion 2 before installing; see docs/migration.md"
    fi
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
if [[ ! -d $(dirname -- "$CONFIG_PATH") ]]; then
    run install -d -m 0700 "$(dirname -- "$CONFIG_PATH")"
fi
run install -d -m 0700 "$STORAGE_ROOT"

if [[ -f $CONFIG_PATH ]] && (( ! DRY_RUN )); then
    candidate="$BINARY"
    if [[ $candidate != /* ]]; then
        candidate="$PWD/$candidate"
    fi
    log "validating the existing configuration with the candidate binary"
    "$candidate" doctor --config "$CONFIG_PATH" ||
        die "the candidate rejected ${CONFIG_PATH}; the installed binary was left in place"
fi

if ! getent group "$SSH_GROUP" >/dev/null 2>&1; then
    log "creating the SSH API socket group"
    run groupadd --system "$SSH_GROUP"
fi
log "installing the SSH configuration example without changing sshd"
run install -d -m 0755 "$SSH_CONFIG_SAMPLE_DIR"
run install -m 0644 "$SSH_CONFIG_SOURCE" "${SSH_CONFIG_SAMPLE_DIR}/sshd_config.conf"
run install -m 0755 "$SSH_POLICY_CHECK_SOURCE" "${SSH_CONFIG_SAMPLE_DIR}/check-sshd-policy"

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

set_initial_backend() {
    if (( DRY_RUN )); then
        log "[dry-run] would set network.backend=${BACKEND}"
        return 0
    fi
    DN42_BACKEND="$BACKEND" \
    python3 - "$CONFIG_PATH" <<'PY'
import json
import os
import sys

path = sys.argv[1]
with open(path, encoding="utf-8") as handle:
    document = json.load(handle)

document.setdefault("network", {})["backend"] = os.environ["DN42_BACKEND"]

with open(path, "w", encoding="utf-8", newline="\n") as handle:
    json.dump(document, handle, indent=2)
    handle.write("\n")
PY
    chmod 0600 "$CONFIG_PATH" 2>/dev/null || true
    log "updated ${CONFIG_PATH}: backend=${BACKEND}"
}

if [[ -f $CONFIG_PATH ]]; then
    log "configuration already exists, leaving it unchanged: ${CONFIG_PATH}"
    if ! grep -q "\"nodeName\"[[:space:]]*:[[:space:]]*\"${NODE_NAME}\"" "$CONFIG_PATH"; then
        warn "configuration nodeName does not match --node-name '${NODE_NAME}'; check ${CONFIG_PATH}"
    fi
    if [[ $BACKEND != "ifupdown" ]]; then
        warn "--backend is only applied when the configuration is created;"
        warn "edit ${CONFIG_PATH} manually and restart the service to change them"
    fi
    warn "existing configuration is used as-is; verify storage.root matches --storage '${STORAGE_ROOT}'"
else
    log "creating configuration with dn42-daemon init"
    run "$BINARY_PATH" init --node-name "$NODE_NAME" --config "$CONFIG_PATH" --storage "$STORAGE_ROOT"
    set_initial_backend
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

printf '\n'
log "installation complete"
printf '  binary   : %s\n' "$BINARY_PATH"
printf '  config   : %s\n' "$CONFIG_PATH"
printf '  storage  : %s\n' "$STORAGE_ROOT"
printf '  unit     : %s\n' "$UNIT_PATH"
printf '  persist  : %s\n' "$PERSIST_UNIT_PATH"
printf '  backend  : %s (requested)\n' "$BACKEND"
printf '  SSH API  : %s\n' "/run/dn42-daemon-ssh/api.sock"
printf '  sshd example : %s\n' "${SSH_CONFIG_SAMPLE_DIR}/sshd_config.conf"
printf '  sshd policy  : %s\n' "${SSH_CONFIG_SAMPLE_DIR}/check-sshd-policy"
printf '\n'

cat <<EOF
Next steps:
  1. Provision dedicated non-root Unix accounts in the dn42-ssh group.
     Keep the accounts' homes and authorized-key files root-controlled.
  2. Review the sshd configuration example, install the relevant Match block
     and public keys, then run check-sshd-policy before reloading sshd.
  3. Add each exact UID, account and role in sshAccess.principals in
     ${CONFIG_PATH}, then reload dn42-daemon.service or run:
       sudo dn42-daemon access-reload --config ${CONFIG_PATH}
  4. Verify the node SSH host key out of band and record its SHA256
     fingerprint in the desktop client's local node profile.
  5. Check systemctl status dn42-daemon and run scripts/smoke-test.sh.

This installer leaves the host firewall, live sshd policy and existing Bird
configuration files in place.
EOF
