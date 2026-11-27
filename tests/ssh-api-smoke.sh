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
created_group=0
created_account=0

cleanup() {
    local result=$?
    set +e
    if (( result != 0 )); then
        sudo cat "$fixture/daemon.log" "$fixture/sshd.log" 2>/dev/null
    fi
    for pidfile in "$fixture/sshd.pid" "$fixture/daemon.pid"; do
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
        -e "s|/usr/local/bin/dn42-daemon|$fixture/dn42-daemon|" deploy/sshd/dn42-daemon.conf
} | sudo tee "$fixture/sshd_config" >/dev/null
sudo /usr/sbin/sshd -t -f "$fixture/sshd_config"
sudo /usr/sbin/sshd -T -f "$fixture/sshd_config" \
    -C "user=$account,host=localhost,addr=127.0.0.1" >"$client_directory/sshd_effective"
grep -Fx 'disableforwarding yes' "$client_directory/sshd_effective"
grep -Fx "forcecommand $fixture/dn42-daemon ssh-stdio" "$client_directory/sshd_effective"
sudo /usr/sbin/sshd -f "$fixture/sshd_config" -E "$fixture/sshd.log"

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
    dotnet test tests/Dn42Daemon.Frontend.Tests -c Release --nologo \
        --filter FullyQualifiedName~ManagedSshAgainstOpenSsh
