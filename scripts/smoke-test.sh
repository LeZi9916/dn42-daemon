#!/usr/bin/env bash
#
# Manual smoke test checklist for an installed dn42-daemon node.
#
# Read-only by design:
#   * runs `dn42-daemon version` / `doctor`
#   * checks the Unix API socket and optionally reads the API through SSH
#   * optionally runs `bird -p` (config parse only, no reload)
# It never changes interfaces, routes, firewall rules or Bird configuration.
#
# Usage:
#   scripts/smoke-test.sh
#   scripts/smoke-test.sh --binary ./artifacts/aot/linux-x64/dn42-daemon --config /tmp/daemon.json
#   scripts/smoke-test.sh --check-bird
#
set -euo pipefail

BINARY="/usr/local/bin/dn42-daemon"
CONFIG="/etc/dn42-daemon/daemon.json"
API_SOCKET="/run/dn42-daemon-ssh/api.sock"
SSH_HOST=""
SSH_USER=""
SSH_PORT=22
SSH_KEY=""
SSH_KNOWN_HOSTS="${HOME}/.ssh/known_hosts"
UNIT="dn42-daemon.service"
CHECK_BIRD=0

PASS=0
FAIL=0
SKIP=0

usage() {
    cat <<'EOF'
dn42-daemon smoke test (read-only)

Options:
  --binary <path>    dn42-daemon binary (default /usr/local/bin/dn42-daemon)
  --config <path>    daemon.json path (default /etc/dn42-daemon/daemon.json)
  --ssh-host <host>  Also verify the API through this SSH host
  --ssh-user <name>  Dedicated SSH account for the API check
  --ssh-port <port>  SSH port (default 22)
  --ssh-key <path>   Explicit private key or public key loaded in the local agent
  --known-hosts <path>  Verified OpenSSH host key file (default ~/.ssh/known_hosts)
  --unit <name>      systemd unit (default dn42-daemon.service)
  --check-bird       Also run `bird -p -c /etc/bird/bird.conf` (parse only)
  -h, --help         Show this help

Exit code: 0 when no check failed, 1 otherwise. Skipped checks do not fail.
EOF
}

while (($# > 0)); do
    case "$1" in
        --binary) BINARY=${2:?--binary requires a value}; shift 2 ;;
        --config) CONFIG=${2:?--config requires a value}; shift 2 ;;
        --ssh-host) SSH_HOST=${2:?--ssh-host requires a value}; shift 2 ;;
        --ssh-user) SSH_USER=${2:?--ssh-user requires a value}; shift 2 ;;
        --ssh-port) SSH_PORT=${2:?--ssh-port requires a value}; shift 2 ;;
        --ssh-key) SSH_KEY=${2:?--ssh-key requires a value}; shift 2 ;;
        --known-hosts) SSH_KNOWN_HOSTS=${2:?--known-hosts requires a value}; shift 2 ;;
        --unit) UNIT=${2:?--unit requires a value}; shift 2 ;;
        --check-bird) CHECK_BIRD=1; shift ;;
        -h|--help) usage; exit 0 ;;
        *) printf 'unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
    esac
done

if [[ -n $SSH_HOST || -n $SSH_USER || -n $SSH_KEY ]]; then
    if [[ -z $SSH_HOST || -z $SSH_USER || -z $SSH_KEY ]]; then
        printf '%s\n' 'The optional SSH check requires --ssh-host, --ssh-user and --ssh-key.' >&2
        exit 2
    fi
    if [[ ! $SSH_PORT =~ ^[0-9]{1,5}$ ]] || (( 10#$SSH_PORT < 1 || 10#$SSH_PORT > 65535 )); then
        printf '%s\n' 'The SSH port must be between 1 and 65535.' >&2
        exit 2
    fi
fi

pass() { PASS=$((PASS + 1)); printf 'PASS  %s\n' "$*"; }
fail() { FAIL=$((FAIL + 1)); printf 'FAIL  %s\n' "$*"; }
skip() { SKIP=$((SKIP + 1)); printf 'SKIP  %s\n' "$*"; }
section() { printf '\n== %s ==\n' "$*"; }

printf 'dn42-daemon smoke test\n'
printf '  binary : %s\n' "$BINARY"
printf '  config : %s\n' "$CONFIG"
printf '  api    : %s\n' "$API_SOCKET"
printf '  unit   : %s\n' "$UNIT"
printf '  time   : %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"

section "artifacts"
if [[ -x $BINARY ]]; then
    pass "binary exists and is executable: ${BINARY}"
else
    fail "binary missing or not executable: ${BINARY}"
fi

if [[ -f $CONFIG ]]; then
    pass "configuration exists: ${CONFIG}"
else
    fail "configuration missing: ${CONFIG}"
fi

section "cli"
if [[ -x $BINARY ]]; then
    if version=$("$BINARY" version 2>&1); then
        pass "version: ${version}"
    else
        fail "version failed: ${version}"
    fi

    if [[ -f $CONFIG ]]; then
        doctor_output=$("$BINARY" doctor --config "$CONFIG" 2>&1) && doctor_status=0 || doctor_status=$?
        if (( doctor_status == 0 )); then
            pass "doctor passed"
        else
            fail "doctor failed (exit ${doctor_status}): ${doctor_output}"
        fi
    else
        skip "doctor (no configuration)"
    fi
else
    skip "version/doctor (binary missing)"
fi

section "configuration"
if [[ -f $CONFIG ]] && command -v python3 >/dev/null 2>&1; then
    if python3 -m json.tool "$CONFIG" >/dev/null 2>&1; then
        pass "daemon.json is valid JSON"
    else
        fail "daemon.json is not valid JSON"
    fi
else
    skip "JSON validation (python3 or config missing)"
fi

section "service"
if [[ -d /run/systemd/system ]] && command -v systemctl >/dev/null 2>&1; then
    if systemctl is-active --quiet "$UNIT"; then
        pass "unit is active: ${UNIT}"
    else
        fail "unit is not active: ${UNIT} (journalctl -u ${UNIT} -n 50)"
    fi

    if systemctl is-enabled --quiet "$UNIT" 2>/dev/null; then
        pass "unit is enabled"
    else
        fail "unit is not enabled"
    fi
elif [[ -f /run/openrc/softlevel ]] && command -v rc-service >/dev/null 2>&1; then
    if rc-service "${UNIT%.service}" status >/dev/null 2>&1; then
        pass "OpenRC service is started: ${UNIT%.service}"
    else
        fail "OpenRC service is stopped: ${UNIT%.service} (see /var/log/dn42-daemon/daemon.log)"
    fi
    if [[ -L /etc/runlevels/default/${UNIT%.service} ]]; then
        pass "OpenRC service is enabled"
    else
        fail "OpenRC service is not enabled in the default runlevel"
    fi
else
    skip "service checks (systemd or OpenRC not found)"
fi

section "ssh api"
if [[ -S $API_SOCKET ]]; then
    socket_access=$(stat -c '%a %U %G' "$API_SOCKET" 2>/dev/null || true)
    if [[ $socket_access == "660 root dn42-ssh" ]]; then
        pass "management socket owner and access mode"
    else
        fail "unexpected management socket owner or mode: ${socket_access}"
    fi
else
    fail "management socket missing: ${API_SOCKET}"
fi

if [[ -z $SSH_HOST ]]; then
    skip "remote API checks (no SSH target provided)"
elif ! command -v ssh >/dev/null 2>&1 || ! command -v python3 >/dev/null 2>&1 || ! command -v timeout >/dev/null 2>&1; then
    fail "remote API checks require OpenSSH, python3 and timeout"
elif [[ ! -r $SSH_KEY || ! -r $SSH_KNOWN_HOSTS ]]; then
    fail "the selected SSH identity and trusted host key files must be readable"
else
    ssh_response=$(mktemp)
    trap 'rm -f -- "$ssh_response"' EXIT
    quoted_known_hosts=${SSH_KNOWN_HOSTS//\\/\\\\}
    quoted_known_hosts=${quoted_known_hosts//\"/\\\"}
    for endpoint in health info; do
        request_id=$(python3 -c 'import uuid; print(uuid.uuid4().hex)')
        if printf 'GET /v2/%s HTTP/1.1\r\nHost: dn42-api.invalid\r\nX-Dn42-Request-Id: %s\r\nConnection: close\r\n\r\n' \
                "$endpoint" "$request_id" |
                timeout --kill-after=2 12 ssh -F none -T -p "$SSH_PORT" -l "$SSH_USER" \
                    -o BatchMode=yes -o StrictHostKeyChecking=yes -o GlobalKnownHostsFile=none \
                    -o "UserKnownHostsFile=\"$quoted_known_hosts\"" -o UpdateHostKeys=no \
                    -o IdentitiesOnly=yes -i "$SSH_KEY" -- "$SSH_HOST" dn42-api-v2 >"$ssh_response" &&
                python3 - "$ssh_response" "$request_id" "$endpoint" <<'CHECK_RESPONSE'
import http.client
import json
import sys

class CapturedSocket:
    def makefile(self, mode):
        return open(sys.argv[1], mode)

response = http.client.HTTPResponse(CapturedSocket())
response.begin()
document = json.loads(response.read(65536))
assert response.status == 200, response.status
assert response.getheader("X-Dn42-Request-Id") == sys.argv[2]
if sys.argv[3] == "health":
    assert document["status"] == "ok"
else:
    assert document["protocolVersion"] == 2
    assert document["nodeName"] and document["actor"]
CHECK_RESPONSE
        then
            pass "GET /v2/${endpoint} over SSH"
        else
            fail "GET /v2/${endpoint} over SSH"
        fi
    done
fi

section "state layout"
STATE_ROOT="/var/lib/dn42-daemon"
BIRD_ROOT="/etc/bird"
BIRD_FILE="bird.conf"
if [[ -f $CONFIG ]] && command -v python3 >/dev/null 2>&1; then
    mapfile -t config_paths < <(python3 - "$CONFIG" <<'PATHS'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    config = json.load(handle)
print(config.get("storage", {}).get("root", "/var/lib/dn42-daemon"))
print(config.get("bird", {}).get("root", "/etc/bird"))
print(config.get("bird", {}).get("configFile", "bird.conf"))
PATHS
    )
    if (( ${#config_paths[@]} == 3 )); then
        STATE_ROOT=${config_paths[0]}
        BIRD_ROOT=${config_paths[1]}
        BIRD_FILE=${config_paths[2]}
    fi
fi
if [[ -d $STATE_ROOT ]]; then
    mode=$(stat -c '%a' "$STATE_ROOT" 2>/dev/null || echo "?")
    if [[ $mode == "700" ]]; then
        pass "state root mode 0700"
    else
        fail "state root mode is ${mode} (expected 700): ${STATE_ROOT}"
    fi

    if [[ -f ${STATE_ROOT}/state.json ]]; then
        mode=$(stat -c '%a' "${STATE_ROOT}/state.json" 2>/dev/null || echo "?")
        if [[ $mode == "600" ]]; then
            pass "state.json mode 0600"
        else
            fail "state.json mode is ${mode} (expected 600)"
        fi
    else
        skip "state.json (no apply has completed yet)"
    fi

    if [[ -d ${STATE_ROOT}/generations ]] && compgen -G "${STATE_ROOT}/generations/*" >/dev/null; then
        count=$(find "${STATE_ROOT}/generations" -mindepth 1 -maxdepth 1 -type d | wc -l | tr -d ' ')
        pass "generations present: ${count}"
    else
        skip "generations (none yet)"
    fi

    if [[ -d ${STATE_ROOT}/audit ]]; then
        count=$(find "${STATE_ROOT}/audit" -type f -name 'audit-*.jsonl' | wc -l | tr -d ' ')
        pass "audit log files present: ${count}"
    else
        skip "audit log (none yet)"
    fi
else
    fail "state root missing: ${STATE_ROOT}"
fi

section "bird generated config"
BIRD_CONF="${BIRD_ROOT}/${BIRD_FILE}"
if [[ -f $BIRD_CONF ]]; then
    if head -n 1 "$BIRD_CONF" | grep -q 'Generated by dn42-daemon'; then
        pass "${BIRD_CONF} is generated by dn42-daemon"
    else
        skip "generated configuration (existing BIRD file at ${BIRD_CONF})"
    fi
else
    skip "generated configuration (missing ${BIRD_CONF})"
fi

if (( CHECK_BIRD )); then
    section "bird parse check"
    if command -v bird >/dev/null 2>&1 && [[ -f $BIRD_CONF ]]; then
        if output=$(bird -p -c "$BIRD_CONF" 2>&1); then
            pass "bird -p accepted the generated configuration"
        else
            fail "bird -p rejected the configuration: ${output}"
        fi
    else
        skip "bird binary or configuration missing"
    fi
fi

section "summary"
printf 'passed: %d  failed: %d  skipped: %d\n' "$PASS" "$FAIL" "$SKIP"
if (( FAIL > 0 )); then
    printf 'result: FAILED\n'
    exit 1
fi
printf 'result: OK\n'
