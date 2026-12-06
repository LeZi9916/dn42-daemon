#!/usr/bin/env bash
#
# dn42-daemon uninstaller for Linux systemd and OpenRC nodes.
#
# Default: stop/disable the service, remove the unit and binary.
#          Keeps /etc/dn42-daemon, /var/lib/dn42-daemon and /etc/bird.
#
# --purge       additionally removes config and state (typed confirmation).
# --purge-bird  additionally removes ONLY the generated Bird files
#               (/etc/bird/bird.conf, /etc/bird/blocks, /etc/bird/assets),
#               requires --node-name and a typed confirmation.
#
# /etc/bird itself is never deleted by this script.
#
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)

CONFIG_PATH="/etc/dn42-daemon/daemon.json"
STORAGE_ROOT="/var/lib/dn42-daemon"
BIRD_ROOT="/etc/bird"
NODE_NAME=""
PURGE=0
PURGE_BIRD=0
DRY_RUN=0

BINARY_PATH="/usr/local/bin/dn42-daemon"
UNIT_PATH="/etc/systemd/system/dn42-daemon.service"
PERSIST_UNIT_PATH="/etc/systemd/system/dn42-daemon-network-persist.service"
OPENRC_PATH="/etc/init.d/dn42-daemon"
OPENRC_CONFIG_PATH="/etc/dn42-daemon/openrc-config-path"
NM_DISPATCHER_PATH="/etc/NetworkManager/dispatcher.d/90-dn42-daemon"
HOOK_SCRIPT_PATH="/usr/local/lib/dn42-daemon/network-persist.sh"
SSH_CONFIG_SAMPLE="/usr/local/share/dn42-daemon/sshd_config.conf"
SSH_POLICY_CHECK="/usr/local/share/dn42-daemon/check-sshd-policy"
DROPIN_DIR="/etc/systemd/system/dn42-daemon.service.d"
BIRD_DROPIN_PATH="/etc/systemd/system/bird.service.d/10-after-dn42-daemon.conf"
SERVICE_NAME="dn42-daemon.service"
PERSIST_SERVICE_NAME="dn42-daemon-network-persist.service"

usage() {
    cat <<'EOF'
dn42-daemon uninstall script

Usage:
  sudo ./uninstall.sh [options]

Options:
  --config <path>      daemon.json path (default /etc/dn42-daemon/daemon.json)
  --storage <dir>      State directory (default /var/lib/dn42-daemon)
  --node-name <name>   Node name, required with --purge-bird
  --bird-root <dir>    Bird configuration root (default /etc/bird)
  --purge              Also remove configuration and state (keeps /etc/bird)
  --purge-bird         Also remove generated Bird files (keeps legacy conf.d etc.)
  --dry-run            Print actions without changing the system
  -h, --help           Show this help

Safety:
  * /etc/bird is NEVER removed as a whole.
  * --purge and --purge-bird require an interactive typed confirmation.
  * Legacy /etc/bird/conf.d, templates, peers and other files are left alone.
EOF
}

log() { printf '[uninstall] %s\n' "$*"; }
warn() { printf '[uninstall] warning: %s\n' "$*" >&2; }
die() { printf '[uninstall] error: %s\n' "$*" >&2; exit 1; }
usage_error() { printf '[uninstall] error: %s\n' "$*" >&2; usage >&2; exit 2; }

run() {
    if (( DRY_RUN )); then
        printf '[dry-run]'
        printf ' %q' "$@"
        printf '\n'
        return 0
    fi
    "$@"
}

assert_safe_path() {
    local path=$1
    [[ -n $path ]] || die "refusing to delete an empty path"
    [[ $path == /* ]] || die "refusing to delete a non-absolute path: ${path}"
    [[ $path != *".."* ]] || die "refusing to delete a path containing '..': ${path}"
    case "$path" in
        /|/etc|/etc/bird|/var|/var/lib|/var/log|/usr|/usr/local|/usr/local/bin|/root|/home|/boot|/opt|/srv|/run|/tmp)
            die "refusing to delete protected path: ${path}"
            ;;
    esac
}

confirm() {
    local prompt=$1
    local expected=$2
    if (( DRY_RUN )); then
        log "[dry-run] would require confirmation: ${prompt}"
        return 0
    fi
    if [[ ! -t 0 ]]; then
        die "confirmation required but no interactive terminal is available; re-run from a terminal"
    fi
    local answer=""
    printf '%s\n' "$prompt"
    read -r -p "> " answer || true
    if [[ $answer != "$expected" ]]; then
        die "confirmation did not match; aborting without changes"
    fi
}

# ---------------------------------------------------------------- arguments

while (($# > 0)); do
    case "$1" in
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
        --node-name)
            [[ $# -ge 2 ]] || usage_error "--node-name requires a value"
            NODE_NAME=$2
            shift 2
            ;;
        --bird-root)
            [[ $# -ge 2 ]] || usage_error "--bird-root requires a value"
            BIRD_ROOT=$2
            shift 2
            ;;
        --purge)
            PURGE=1
            shift
            ;;
        --purge-bird)
            PURGE_BIRD=1
            shift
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

[[ $CONFIG_PATH == /* ]] || usage_error "--config must be an absolute path"
[[ $STORAGE_ROOT == /* ]] || usage_error "--storage must be an absolute path"
[[ $BIRD_ROOT == /* ]] || usage_error "--bird-root must be an absolute path"

if (( PURGE_BIRD )); then
    [[ -n $NODE_NAME ]] || usage_error "--purge-bird requires --node-name (used as the confirmation token)"
    [[ $NODE_NAME =~ ^[a-z0-9][a-z0-9-]{0,31}$ ]] || usage_error "invalid node name: ${NODE_NAME}"
fi

if (( PURGE )); then
    assert_safe_path "$STORAGE_ROOT"
    assert_safe_path "$CONFIG_PATH"
    assert_safe_path "$(dirname -- "$CONFIG_PATH")"
fi

# ---------------------------------------------------------------- preflight

[[ $(uname -s) == "Linux" ]] || die "this script only supports Linux (found: $(uname -s))"

if (( DRY_RUN )); then
    if (( EUID != 0 )); then
        warn "not running as root; dry-run only, nothing will be changed"
    fi
else
    (( EUID == 0 )) || die "must be run as root (try: sudo $0 ...)"
fi

# ---------------------------------------------------------------- service

BIRD_RESTART="systemctl restart bird"
if [[ -f $OPENRC_PATH ]] && command -v rc-service >/dev/null 2>&1; then
    BIRD_RESTART="rc-service bird restart"
    SERVICE_REMOVED="$OPENRC_PATH"
    run rc-service dn42-daemon stop || warn "OpenRC service was not running or could not be stopped"
    run rc-update del dn42-daemon default || warn "OpenRC service was not enabled"
    run rm -f -- "$OPENRC_PATH" "$OPENRC_CONFIG_PATH"
elif command -v systemctl >/dev/null 2>&1; then
    SERVICE_REMOVED="$UNIT_PATH and $PERSIST_UNIT_PATH"
    log "stopping ${SERVICE_NAME}"
    run systemctl stop "$SERVICE_NAME" || warn "service was not running or could not be stopped"

    log "stopping ${PERSIST_SERVICE_NAME}"
    run systemctl stop "$PERSIST_SERVICE_NAME" || warn "persistence unit was not running or could not be stopped"

    log "disabling ${SERVICE_NAME}"
    run systemctl disable "$SERVICE_NAME" || warn "service was not enabled"

    log "disabling ${PERSIST_SERVICE_NAME}"
    run systemctl disable "$PERSIST_SERVICE_NAME" || warn "persistence unit was not enabled"

    log "removing unit files"
    if [[ -f $UNIT_PATH ]]; then
        run rm -f -- "$UNIT_PATH"
    fi
    if [[ -f $PERSIST_UNIT_PATH ]]; then
        run rm -f -- "$PERSIST_UNIT_PATH"
    fi
    if [[ -d $DROPIN_DIR ]]; then
        run rm -rf -- "$DROPIN_DIR"
    fi
    if [[ -f $BIRD_DROPIN_PATH ]]; then
        log "removing BIRD ordering drop-in ${BIRD_DROPIN_PATH}"
        BIRD_DROPIN_REMOVED=$BIRD_DROPIN_PATH
        run rm -f -- "$BIRD_DROPIN_PATH"
        # Keep the directory when it still holds operator drop-ins such as override.conf.
        run rmdir --ignore-fail-on-non-empty "$(dirname -- "$BIRD_DROPIN_PATH")" 2>/dev/null || true
    fi

    run systemctl daemon-reload || warn "systemctl daemon-reload failed"
    run systemctl reset-failed "$SERVICE_NAME" 2>/dev/null || true
    run systemctl reset-failed "$PERSIST_SERVICE_NAME" 2>/dev/null || true
else
    warn "no installed OpenRC service or systemctl found; skipping service removal"
fi

log "removing NetworkManager dispatcher and managed hook"
if [[ -f $NM_DISPATCHER_PATH ]]; then
    run rm -f -- "$NM_DISPATCHER_PATH"
fi
if [[ -f $HOOK_SCRIPT_PATH ]] && grep -q 'Managed by dn42-daemon' "$HOOK_SCRIPT_PATH"; then
    run rm -f -- "$HOOK_SCRIPT_PATH"
fi

if [[ -f $SSH_CONFIG_SAMPLE ]]; then
    run rm -f -- "$SSH_CONFIG_SAMPLE"
fi
if [[ -f $SSH_POLICY_CHECK ]]; then
    run rm -f -- "$SSH_POLICY_CHECK"
fi
warn "SSH accounts, authorization files, and live sshd rules require separate removal."

log "removing binary"
if [[ -f $BINARY_PATH ]]; then
    run rm -f -- "$BINARY_PATH"
else
    warn "binary not found: ${BINARY_PATH}"
fi

# ---------------------------------------------------------------- purge

if (( PURGE )); then
    log "the following will be removed:"
    printf '  config : %s\n' "$CONFIG_PATH"
    printf '  state  : %s\n' "$STORAGE_ROOT"
    if [[ -d $STORAGE_ROOT ]]; then
        du -sh "$STORAGE_ROOT" 2>/dev/null || true
    fi
    confirm "Type PURGE to delete the configuration and state above." "PURGE"

    if [[ -f $CONFIG_PATH ]]; then
        run rm -f -- "$CONFIG_PATH"
    else
        warn "config not found: ${CONFIG_PATH}"
    fi
    rmdir "$(dirname -- "$CONFIG_PATH")" 2>/dev/null || true

    if [[ -d $STORAGE_ROOT ]]; then
        run rm -rf -- "$STORAGE_ROOT"
    else
        warn "state directory not found: ${STORAGE_ROOT}"
    fi
fi

# ---------------------------------------------------------------- bird

if (( PURGE_BIRD )); then
    BIRD_CONF="${BIRD_ROOT}/bird.conf"
    BLOCKS_DIR="${BIRD_ROOT}/blocks"
    ASSETS_DIR="${BIRD_ROOT}/assets"

    if [[ ! -d $BIRD_ROOT ]]; then
        die "Bird root not found: ${BIRD_ROOT}"
    fi
    if [[ ! -f $BIRD_CONF && ! -d $BLOCKS_DIR && ! -d $ASSETS_DIR ]]; then
        warn "no generated Bird files found under ${BIRD_ROOT}; nothing to remove"
        PURGE_BIRD=0
    elif [[ -f $BIRD_CONF ]] && ! head -n 1 "$BIRD_CONF" | grep -q 'Generated by dn42-daemon'; then
        die "${BIRD_CONF} does not look like a dn42-daemon generated file; refusing to touch ${BIRD_ROOT}"
    fi

    if (( PURGE_BIRD )); then
        if [[ ! -f $BIRD_CONF ]]; then
            warn "no generated bird.conf found; only blocks/ and assets/ will be removed"
        fi

        log "the following generated Bird files will be removed:"
        printf '  %s\n' "$BIRD_CONF"
        printf '  %s\n' "$BLOCKS_DIR"
        printf '  %s\n' "$ASSETS_DIR"
        warn "legacy /etc/bird/conf.d, templates, peers and custom files will NOT be removed"
        confirm "Type the node name '${NODE_NAME}' to delete the generated Bird configuration." "$NODE_NAME"

        if [[ -f $BIRD_CONF ]]; then
            run rm -f -- "$BIRD_CONF"
        fi
        if [[ -d $BLOCKS_DIR ]]; then
            run rm -rf -- "$BLOCKS_DIR"
        fi
        if [[ -d $ASSETS_DIR ]]; then
            run rm -rf -- "$ASSETS_DIR"
        fi
    fi
fi

# ---------------------------------------------------------------- summary

printf '\n'
log "uninstall complete"
if [[ -n ${SERVICE_REMOVED:-} ]]; then
    printf '  removed : service %s\n' "$SERVICE_REMOVED"
fi
if [[ -n ${BIRD_DROPIN_REMOVED:-} ]]; then
    printf '  removed : BIRD ordering drop-in %s\n' "$BIRD_DROPIN_REMOVED"
fi
printf '  removed : binary %s, dispatcher %s\n' "$BINARY_PATH" "$NM_DISPATCHER_PATH"
if (( PURGE )); then
    printf '  removed : config %s, state %s\n' "$CONFIG_PATH" "$STORAGE_ROOT"
else
    printf '  kept    : config %s\n' "$CONFIG_PATH"
    printf '  kept    : state  %s\n' "$STORAGE_ROOT"
fi
if (( PURGE_BIRD )); then
    printf '  removed : generated Bird files under %s (bird.conf, blocks/, assets/)\n' "$BIRD_ROOT"
else
    printf '  kept    : all Bird files under %s\n' "$BIRD_ROOT"
fi
printf '\n'

cat <<EOF
Notes:
  * ${BIRD_ROOT} itself was not deleted, and legacy conf.d/templates/peers
    files remain. If Bird is still running, reload or restart it as needed:
      birdc configure      # expected to fail after bird.conf removal
      ${BIRD_RESTART}
  * Native backend fragments in /etc/systemd/network, /etc/netplan and
    /etc/NetworkManager/system-connections are intentionally kept because
    deleting them can disconnect the node. Remove dn42-* managed files
    manually after verifying no interface depends on them.
  * To reinstall later, keep (or restore) ${CONFIG_PATH} and ${STORAGE_ROOT}.
  * Secrets and the node PGP key live under ${STORAGE_ROOT}; --purge deletes them.
EOF
