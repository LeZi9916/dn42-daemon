#!/usr/bin/env bash
# Checks the effective OpenSSH policy without reloading or changing the SSH service.
set -euo pipefail

if (( $# < 5 || $# > 8 )); then
    printf '%s\n' 'Usage: check-policy.sh <account> <client-host> <client-ip> <node-ip> <node-port> [sshd-config] [daemon-binary] [authorized-keys-template]' >&2
    exit 2
fi

account=$1
client_host=$2
client_ip=$3
node_ip=$4
node_port=$5
sshd_config=${6:-/etc/ssh/sshd_config}
daemon_binary=${7:-/usr/local/bin/dn42-daemon}
authorized_keys=${8:-/etc/ssh/dn42-authorized-keys/%u}

if [[ ! $account =~ ^[A-Za-z_][A-Za-z0-9_.-]*$ ||
      ! $client_host =~ ^[A-Za-z0-9_.:-]+$ ||
      ! $client_ip =~ ^[A-Fa-f0-9:.]+$ ||
      ! $node_ip =~ ^[A-Fa-f0-9:.]+$ ||
      ! $node_port =~ ^[1-9][0-9]{0,4}$ ]] || (( node_port > 65535 )); then
    printf '%s\n' 'Invalid sshd connection context.' >&2
    exit 2
fi

if [[ $(id -u -- "$account") == '0' ]] || [[ " $(id -nG -- "$account") " != *' dn42-ssh '* ]]; then
    printf '%s\n' 'The account must be non-root and a member of dn42-ssh.' >&2
    exit 1
fi

sshd_binary=$(command -v sshd || true)
sshd_binary=${sshd_binary:-/usr/sbin/sshd}
"$sshd_binary" -t -f "$sshd_config"
effective=$("$sshd_binary" -T -f "$sshd_config" \
    -C "user=$account,host=$client_host,addr=$client_ip,laddr=$node_ip,lport=$node_port")
python3 - "$account" "$daemon_binary" "$authorized_keys" 3<<<"$effective" <<'CHECK_POLICY'
import os
import re
import sys

account, daemon_binary, authorized_keys = sys.argv[1:]
options = {}
with os.fdopen(3, encoding="utf-8") as source:
    for line in source:
        key, separator, value = line.rstrip("\n").partition(" ")
        if separator:
            options.setdefault(key, []).append(value)

required = {
    "forcecommand": daemon_binary + " ssh-stdio",
    "authenticationmethods": "publickey",
    "pubkeyauthentication": "yes",
    "passwordauthentication": "no",
    "kbdinteractiveauthentication": "no",
    "authorizedkeysfile": authorized_keys,
    "authorizedkeyscommand": "none",
    "trustedusercakeys": "none",
    "disableforwarding": "yes",
    "permittunnel": "no",
    "permittty": "no",
    "permituserrc": "no",
    "permituserenvironment": "no",
    "strictmodes": "yes",
}

invalid = [name for name, value in required.items() if options.get(name) != [value]]
locale_only = re.compile(r"(?:LANG|LC_(?:[A-Z_]+|\*))\Z")
for name in ("acceptenv", "setenv"):
    values = [word for entry in options.get(name, []) for word in entry.split()]
    if any(not locale_only.fullmatch(word.partition("=")[0] if name == "setenv" else word)
           for word in values if word != "none"):
        invalid.append(name)

if invalid:
    print(f"Unsafe effective sshd settings for {account}: {', '.join(invalid)}", file=sys.stderr)
    sys.exit(1)

print(f"Effective sshd management policy verified for {account}.")
CHECK_POLICY
