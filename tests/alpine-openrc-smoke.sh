#!/usr/bin/env bash
# Run inside a disposable Alpine VM or privileged CI container as root.
set -euo pipefail

[[ ${1:-} && -f $1 && $EUID == 0 && -f /etc/alpine-release ]] || {
    printf 'Usage on a disposable Alpine system as root: %s <release.tar.gz>\n' "$0" >&2
    exit 2
}
[[ ! -e /etc/init.d/dn42-daemon && ! -e /etc/bird/bird.conf ]] || {
    printf 'An existing installation prevents this smoke test.\n' >&2
    exit 1
}

fixture=$(mktemp -d /run/dn42-openrc-ci.XXXXXXXX)
config="$fixture/node config.json"
storage="$fixture/state"
cleanup() {
    if (( $? != 0 )); then
        cat /var/log/dn42-daemon/daemon.log 2>/dev/null || true
    fi
    rm -rf -- "$fixture"
}
trap cleanup EXIT

tar -xzf "$1" -C "$fixture"
(cd "$fixture" && sha256sum -c SHA256SUMS)
file "$fixture/dn42-daemon" | grep -F 'ld-musl'

if [[ ! -f /run/openrc/softlevel ]]; then
    openrc default
fi
# Supply a deterministic network dependency without reconfiguring the CI uplink.
cat >/etc/init.d/dn42-smoke-net <<'NETWORK'
#!/sbin/openrc-run
depend() { provide net; }
start() { return 0; }
NETWORK
chmod 0755 /etc/init.d/dn42-smoke-net
rc-service dn42-smoke-net start
mkdir -p /etc/network /etc/bird
printf '%s\n' 'source /etc/network/interfaces.d/*' >/etc/network/interfaces
printf '%s\n' 'router id 192.0.2.1;' 'protocol device {}' >/etc/bird/bird.conf
printf '%s\n' 'CONF_FILE=/etc/bird/bird.conf' 'SOCK_PATH=/run/bird.ctl' >/etc/conf.d/bird
rc-service bird start

install_args=(--binary "$fixture/dn42-daemon" --node-name alpine-ci --config "$config" --storage "$storage")
bash "$fixture/install.sh" "${install_args[@]}" --dry-run
[[ ! -e /etc/init.d/dn42-daemon ]]
bash "$fixture/install.sh" "${install_args[@]}"
rc-service dn42-daemon status
[[ -L /etc/runlevels/default/dn42-daemon ]]
jq -e '.bird.querySocketPath == "/run/bird.ctl" and .network.backend == "ifupdown"' "$config"

adduser -S -D -H -G dn42-ssh dn42-smoke
python3 - "$config" "$(id -u dn42-smoke)" "$fixture/request.json" <<'MANIFEST'
import base64
import hashlib
import json
import pathlib
import sys

path = pathlib.Path(sys.argv[1])
config = json.loads(path.read_text())
config["sshAccess"]["principals"] = [{"uid": int(sys.argv[2]), "account": "dn42-smoke", "role": "Admin"}]
path.write_text(json.dumps(config))
content = b"router id 192.0.2.42;\nprotocol device {}\n"
digest = hashlib.sha256(content).hexdigest()
manifest = {
    "schemaVersion": 1,
    "nodeName": "alpine-ci",
    "baseGeneration": 0,
    "requestId": "alpine-smoke",
    "bird": {
        "blocks": [{"id": "node.main", "scope": "Node", "kind": "Defines", "enabled": True,
                    "sha256": digest, "size": len(content)}],
        "disabledGlobalBlockIds": [],
        "assets": [],
    },
    "resources": {
        "interfaces": [{"id": "dummy", "name": "dn42ci0", "kind": "Dummy", "desiredState": "Up", "autoStart": True,
                        "addresses": [{"cidr": "192.0.2.42/32", "owned": True}]}],
        "tunnels": [],
        "secrets": [],
    },
    "blobs": {digest: base64.b64encode(content).decode()},
    "secretValues": {},
    "options": {},
}
pathlib.Path(sys.argv[3]).write_text(json.dumps({"manifest": manifest, "operationId": "be221f9d0b6f4268913e92db0a8f88a0"}))
MANIFEST
/usr/local/bin/dn42-daemon access-reload --config "$config"

api_post() {
    sudo -u dn42-smoke curl --silent --show-error --fail-with-body \
        --unix-socket /run/dn42-daemon-ssh/api.sock --json @- "http://localhost/v2/$1"
}
jq '{manifest}' "$fixture/request.json" | api_post validate | tee "$fixture/validation.json"
jq -e '.valid' "$fixture/validation.json"
api_post apply <"$fixture/request.json" | tee "$fixture/apply.json"
jq -e '.operation.state == "Succeeded"' "$fixture/apply.json"
birdc -s /run/bird.ctl show status | grep -F 'Router ID is 192.0.2.42'
ip -4 address show dev dn42ci0 | grep -F '192.0.2.42/32'
test -f /etc/network/interfaces.d/dn42-dn42ci0
bash "$fixture/scripts/smoke-test.sh" --config "$config" --check-bird

# Re-create the interface through the same ifupdown-ng configuration used at boot.
rc-service dn42-daemon stop
ip link delete dev dn42ci0
ifup dn42ci0
ip -4 address show dev dn42ci0 | grep -F '192.0.2.42/32'
rc-service dn42-daemon start
config_digest=$(sha256sum "$config")
bash "$fixture/install.sh" "${install_args[@]}"
rc-service dn42-daemon status
[[ $(sha256sum "$config") == "$config_digest" ]]
bash "$fixture/uninstall.sh" --config "$config" --storage "$storage"
[[ ! -e /etc/init.d/dn42-daemon && ! -L /etc/runlevels/default/dn42-daemon && -f $config ]]
