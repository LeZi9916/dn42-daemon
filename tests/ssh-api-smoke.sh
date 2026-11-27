#!/usr/bin/env bash
# Exercises the published Linux daemon and the managed desktop transport on an
# isolated CI runner. The fixture uses a separate loopback sshd and temporary keys.
set -euo pipefail

[[ $(uname -s) == Linux ]] || { printf '%s\n' 'Linux is required for the SSH API smoke test.' >&2; exit 1; }
[[ $# == 1 && -x $1 ]] || { printf '%s\n' 'Usage: bash tests/ssh-api-smoke.sh <linux-aot-binary>' >&2; exit 2; }
if sudo test -e /run/dn42-daemon-ssh/api.sock; then
    printf '%s\n' 'An existing management socket prevents this isolated test.' >&2
    exit 1
fi

source_binary=$(realpath "$1")
client_directory=$(mktemp -d)
fixture=$(sudo mktemp -d /run/dn42-ssh-ci.XXXXXXXX)
suffix=${fixture##*.}
account="dn42-ci-${suffix,,}"
port=48172
legacy_port=48173
created_group=0
created_account=0
control_socket="$client_directory/control"

cleanup() {
    local result=$?
    set +e
    if (( result != 0 )); then
        sudo cat "$fixture/daemon.log" "$fixture/sshd.log" 2>/dev/null
    fi
    if [[ -S $control_socket ]]; then
        ssh -F /dev/null -S "$control_socket" -O exit -p "$port" "$account@127.0.0.1" >/dev/null 2>&1
    fi
    for pidfile in "$fixture/sshd.pid" "$fixture/sshd_legacy.pid" "$fixture/daemon.pid"; do
        if sudo test -f "$pidfile"; then
            sudo kill -TERM "$(sudo cat "$pidfile")" 2>/dev/null
        fi
    done
    if (( created_account )); then
        sudo userdel "$account"
    fi
    if (( created_group )); then
        sudo groupdel dn42-ssh
    fi
    sudo rm -rf -- "$fixture"
    rm -rf -- "$client_directory"
}
trap cleanup EXIT

sudo chmod 0755 "$fixture"
sudo install -d -m 0755 "$fixture/authorized"
sudo install -d -m 0755 /run/sshd
if ! getent group dn42-ssh >/dev/null; then
    sudo groupadd --system dn42-ssh
    created_group=1
fi
# The unusable hash 'x' permits account lookup without an SSH password login.
sudo useradd --system -M -d "$fixture" -s /bin/sh -G dn42-ssh -p x "$account"
created_account=1

ssh-keygen -q -t ed25519 -N '' -f "$client_directory/client"
ssh-keygen -q -t ed25519 -N '' -f "$client_directory/host"
sudo install -m 0600 "$client_directory/host" "$fixture/host"
sudo install -m 0644 "$client_directory/client.pub" "$fixture/authorized/$account"
sudo install -m 0755 "$source_binary" "$fixture/dn42-daemon"

# The CI-only handler exercises the output boundary using ordinary SSH command streams.
sudo tee "$fixture/ssh-fixture" >/dev/null <<'SSH_FIXTURE'
#!/bin/sh
case "${SSH_ORIGINAL_COMMAND:-}" in
    dn42-api-v2) exec "$(dirname "$0")/dn42-daemon" ssh-stdio ;;
    dn42-test-receive-window) exec head -c 1048576 /dev/zero ;;
    dn42-test-stderr-limit) exec head -c 65536 /dev/zero >&2 ;;
    *) exit 1 ;;
esac
SSH_FIXTURE
sudo chmod 0755 "$fixture/ssh-fixture"

config="$fixture/daemon.json"
sudo "$fixture/dn42-daemon" init --node-name ci-ssh --config "$config" --storage "$fixture/state"
sudo python3 - "$config" "$fixture" "$account" "$(id -u "$account")" <<'CONFIGURE'
import json
import sys

path, directory, account, user_id = sys.argv[1:]
with open(path, encoding="utf-8") as handle:
    config = json.load(handle)

config["storage"]["runtimeDirectory"] = directory + "/control"
config["network"]["backend"] = "runtime-only"
config["bird"]["enabled"] = False
config["sshAccess"]["principals"] = [{"uid": int(user_id), "account": account, "role": "ReadOnly"}]

with open(path, "w", encoding="utf-8") as handle:
    json.dump(config, handle)
CONFIGURE

{
    printf 'ListenAddress 127.0.0.1\nPort %s\nHostKey %s/host\nPidFile %s/sshd.pid\n' "$port" "$fixture" "$fixture"
    printf 'UsePAM no\nPermitRootLogin no\nAllowUsers %s\n' "$account"
    sed -e "s|/etc/ssh/dn42-authorized-keys|$fixture/authorized|" \
        -e "s|/usr/local/bin/dn42-daemon|$fixture/ssh-fixture|" deploy/sshd/dn42-daemon.conf
} | sudo tee "$fixture/sshd_config" >/dev/null
sudo bash deploy/sshd/check-policy.sh "$account" localhost 127.0.0.1 127.0.0.1 "$port" \
    "$fixture/sshd_config" "$fixture/ssh-fixture" "$fixture/authorized/%u"
{
    printf 'AcceptEnv LD_*\n'
    sudo cat "$fixture/sshd_config"
} | sudo tee "$fixture/sshd_config_unsafe" >/dev/null
if sudo bash deploy/sshd/check-policy.sh "$account" localhost 127.0.0.1 127.0.0.1 "$port" \
    "$fixture/sshd_config_unsafe" "$fixture/ssh-fixture" "$fixture/authorized/%u"; then
    printf '%s\n' 'The SSH policy checker accepted untrusted environment settings.' >&2
    exit 1
fi
sudo /usr/sbin/sshd -f "$fixture/sshd_config" -E "$fixture/sshd.log"
{
    printf 'KexAlgorithms diffie-hellman-group14-sha1\n'
    sudo sed -e "s/^Port $port\$/Port $legacy_port/" \
        -e 's|/sshd.pid$|/sshd_legacy.pid|' "$fixture/sshd_config"
} | sudo tee "$fixture/sshd_config_legacy" >/dev/null
sudo /usr/sbin/sshd -f "$fixture/sshd_config_legacy" -E "$fixture/sshd.log"


sudo bash -c 'printf "%s\n" "$$" >"$1"; shift; exec "$@"' shell \
    "$fixture/daemon.pid" "$fixture/dn42-daemon" run --config "$config" 2>&1 |
    sudo tee "$fixture/daemon.log" >/dev/null &
for attempt in {1..50}; do
    if sudo test -S /run/dn42-daemon-ssh/api.sock; then
        break
    fi
    sleep 0.2
done

[[ $(sudo stat -c '%a %U %G' /run/dn42-daemon-ssh/api.sock) == '660 root dn42-ssh' ]]
daemon_pid=$(sudo cat "$fixture/daemon.pid")
if sudo ss -ltnp | grep -F "pid=$daemon_pid,"; then
    printf '%s\n' 'The daemon unexpectedly opened a TCP listener.' >&2
    exit 1
fi
if sudo -u "$account" test -r "$fixture/control/control.sock"; then
    printf '%s\n' 'The SSH account can read the root-only control socket.' >&2
    exit 1
fi

pin=$(ssh-keygen -lf "$client_directory/host.pub" -E sha256 | awk '{print $2}')
DN42_SSH_SMOKE_PUBLIC_PIN="$pin" DN42_SSH_SMOKE_USER="$account" \
    DN42_SSH_SMOKE_KEY="$client_directory/client" DN42_SSH_SMOKE_PORT="$port" \
    DN42_SSH_SMOKE_LEGACY_PORT="$legacy_port" \
    dotnet test tests/Dn42Daemon.Frontend.Tests -c Release --nologo \
        --filter 'FullyQualifiedName~ManagedSshAgainstOpenSsh|FullyQualifiedName~SshReceiveIntegrationTests'


# Reuse the same authenticated SSH transport after withdrawing its application grant.
known_hosts="$client_directory/known_hosts"
printf '[127.0.0.1]:%s %s\n' "$port" "$(awk '{print $1, $2}' "$client_directory/host.pub")" > "$known_hosts"
ssh_options=(
    -F /dev/null -p "$port" -i "$client_directory/client"
    -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes
    -o "UserKnownHostsFile=$known_hosts" -o GlobalKnownHostsFile=/dev/null
    -o ConnectTimeout=5
)
destination="$account@127.0.0.1"
ssh "${ssh_options[@]}" -S "$control_socket" -M -N -f "$destination"

request_info() {
    printf 'GET /v2/info HTTP/1.1\r\nHost: dn42.local\r\nConnection: close\r\n\r\n' |
        timeout 10 ssh "${ssh_options[@]}" -T -S "$1" "$destination" dn42-api-v2
}

before_revocation=$(request_info "$control_socket")
grep -q '^HTTP/1.1 200 ' <<<"$before_revocation"
sudo python3 - "$config" <<'REVOKE'
import json
import sys

path = sys.argv[1]
with open(path, encoding="utf-8") as handle:
    config = json.load(handle)
config["sshAccess"]["principals"] = []
with open(path, "w", encoding="utf-8") as handle:
    json.dump(config, handle)
REVOKE
sudo "$fixture/dn42-daemon" access-reload --config "$config"
ssh "${ssh_options[@]}" -S "$control_socket" -O check "$destination"
for transport in "$control_socket" none; do
    after_revocation=$(request_info "$transport" 2>/dev/null || true)
    if grep -q '^HTTP/1.1 200 ' <<<"$after_revocation"; then
        printf '%s\n' 'A revoked SSH account still has API access.' >&2
        exit 1
    fi
done
printf '%s\n' 'Revoked account denied through the existing and a fresh SSH transport.'
