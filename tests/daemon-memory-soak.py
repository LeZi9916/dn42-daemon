#!/usr/bin/env python3
"""Compare Linux Native AOT daemon memory under an isolated BIRD and OpenSSH workload."""

import argparse
import base64
import concurrent.futures
import contextlib
import csv
import grp
import hashlib
import json
import os
from pathlib import Path
import pwd
import shutil
import signal
import socket
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import uuid


API_SOCKET = Path("/run/dn42-daemon-ssh/api.sock")
SSH_GROUP = "dn42-ssh"
NODE = "memory-soak"
MIB = 1024 * 1024
METRICS = ("Pss", "Pss_Anon", "Rss", "VmHWM")


def command(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True).stdout


def wait_for(predicate, process):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline and process.poll() is None:
        if predicate():
            return
        time.sleep(0.2)
    raise RuntimeError(f"Fixture did not start (exit code {process.poll()}); see the run logs.")


def stop(process):
    if process.poll() is None:
        process.send_signal(signal.SIGTERM)
        try:
            process.wait(timeout=30)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


def background(stack, log_path, args, env=None):
    log = stack.enter_context(log_path.open("wb"))
    process = subprocess.Popen(args, stdout=log, stderr=subprocess.STDOUT, env=env)
    stack.callback(stop, process)
    return process


@contextlib.contextmanager
def fixture(binary, output, gc):
    if API_SOCKET.exists():
        raise RuntimeError(f"Use an isolated Linux VM. An API socket already exists at {API_SOCKET}.")
    with contextlib.ExitStack() as stack:
        work = Path(stack.enter_context(tempfile.TemporaryDirectory(prefix="dn42-soak-", dir="/var/lib")))
        work.chmod(0o755)
        try:
            grp.getgrnam(SSH_GROUP)
        except KeyError:
            command("groupadd", "--system", SSH_GROUP)
            stack.callback(command, "groupdel", SSH_GROUP)
        account = f"dn42-soak-{uuid.uuid4().hex[:8]}"
        command("useradd", "--system", "-M", "-d", str(work), "-s", "/bin/sh",
                "-G", SSH_GROUP, "-p", "x", account)
        stack.callback(command, "userdel", account)

        executable = work / "dn42-daemon"
        shutil.copy2(binary, executable)
        bird_root = work / "bird"
        bird_root.mkdir()
        control = work / "bird.ctl"
        bird_conf = bird_root / "bird.conf"
        bird_conf.write_text("router id 192.0.2.42;\nprotocol device {}\n")
        bird = background(stack, output / "bird.log", (
            "/usr/sbin/bird", "-f", "-c", str(bird_conf), "-s", str(control), "-P", str(work / "bird.pid")
        ))
        wait_for(control.is_socket, bird)

        state_root = work / "state"
        config_path = work / "daemon.json"
        command(str(executable), "init", "--node-name", NODE, "--config", str(config_path), "--storage", str(state_root))
        configuration = json.loads(config_path.read_text())
        configuration["storage"]["runtimeDirectory"] = str(work / "control")
        configuration["network"]["backend"] = "runtime-only"
        configuration["bird"].update(root=str(bird_root), querySocketPath=str(control), manageService=False)
        configuration["sshAccess"]["principals"] = [{
            "uid": pwd.getpwnam(account).pw_uid, "account": account, "role": "Admin"
        }]
        config_path.write_text(json.dumps(configuration))
        env = os.environ.copy()
        if gc is not None:
            env["DOTNET_gcServer"] = gc
        socket_inode = None

        def remove_socket():
            with contextlib.suppress(FileNotFoundError):
                if socket_inode is not None and API_SOCKET.lstat().st_ino == socket_inode:
                    API_SOCKET.unlink()

        stack.callback(remove_socket)
        daemon = background(stack, output / "daemon.log", (
            str(executable), "run", "--config", str(config_path)
        ), env=env)
        wait_for(API_SOCKET.is_socket, daemon)
        socket_inode = API_SOCKET.lstat().st_ino

        client_key, host_key = work / "client", work / "host"
        for key in (client_key, host_key):
            command("ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-f", str(key))
        authorized = work / "authorized"
        shutil.copyfile(client_key.with_suffix(".pub"), authorized)
        authorized.chmod(0o644)
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        known_hosts = work / "known_hosts"
        known_hosts.write_text(f"[127.0.0.1]:{port} " + host_key.with_suffix(".pub").read_text())
        policy = (Path(__file__).resolve().parents[1] / "deploy/sshd/dn42-daemon.conf").read_text()
        policy = policy.replace("/etc/ssh/dn42-authorized-keys/%u", str(authorized))
        policy = policy.replace("/usr/local/bin/dn42-daemon", str(executable))
        sshd_config = work / "sshd_config"
        sshd_config.write_text(
            f"ListenAddress 127.0.0.1\nPort {port}\nHostKey {host_key}\n"
            f"PidFile {work / 'sshd.pid'}\nUsePAM no\nAllowUsers {account}\n{policy}"
        )
        Path("/run/sshd").mkdir(exist_ok=True)
        command("/usr/sbin/sshd", "-t", "-f", str(sshd_config))
        sshd = background(stack, output / "sshd.log", (
            "/usr/sbin/sshd", "-D", "-e", "-f", str(sshd_config)
        ))

        def ssh_ready():
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=1):
                    return True
            except OSError:
                return False

        wait_for(ssh_ready, sshd)
        ssh = ("ssh", "-F", "/dev/null", "-o", "BatchMode=yes",
               "-o", "StrictHostKeyChecking=yes", "-o", f"UserKnownHostsFile={known_hosts}",
               "-o", "IdentitiesOnly=yes", "-i", str(client_key), "-p", str(port),
               "-S", str(work / "ssh-control"))
        remote = f"{account}@127.0.0.1"
        command(*ssh, "-MNf", remote)
        stack.callback(subprocess.run, (*ssh, "-O", "exit", remote),
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        yield daemon.pid, state_root, (*ssh, "-T", remote, "dn42-api-v2")


def http(ssh, path, data):
    body = json.dumps(data, separators=(",", ":")).encode()
    headers = (f"POST {path} HTTP/1.0\r\nHost: dn42.local\r\n"
               f"Content-Length: {len(body)}\r\nContent-Type: application/json\r\n\r\n").encode()
    before = time.monotonic()
    result = subprocess.run(ssh, input=headers + body, capture_output=True, check=True, timeout=45)
    head, separator, response = result.stdout.partition(b"\r\n\r\n")
    if not separator:
        raise RuntimeError(f"Incomplete HTTP response on {path}.")
    return int(head.splitlines()[0].split()[1]), json.loads(response), time.monotonic() - before


def asset_for(index):
    content = str(index).encode().ljust(4 * MIB, b"x")
    digest = hashlib.sha256(content).hexdigest()
    return {
        "id": "load-data", "path": "assets/load-data.txt", "sha256": digest, "size": len(content)
    }, base64.b64encode(content).decode("ascii")


def apply_payload(sequence, generation, revision, asset, upload_asset):
    operation_id = uuid.uuid5(uuid.NAMESPACE_OID, f"dn42-memory-soak-{sequence}").hex
    bird = f"router id 192.0.2.42;\nprotocol device {{}}\ndefine SOAK_REVISION = {revision};\n".encode()
    digest = hashlib.sha256(bird).hexdigest()
    asset_descriptor, asset_blob = asset
    blobs = {digest: base64.b64encode(bird).decode("ascii")}
    if upload_asset:
        blobs[asset_descriptor["sha256"]] = asset_blob
    return {"operationId": operation_id, "manifest": {
        "nodeName": NODE, "baseGeneration": generation, "requestId": operation_id,
        "bird": {
            "blocks": [{"id": "soak", "scope": "Node", "kind": "Raw", "sha256": digest, "size": len(bird)}],
            "assets": [asset_descriptor]
        },
        "blobs": blobs
    }}


def stored_generation(root):
    return json.loads((root / "state.json").read_text())["currentGeneration"]


def memory_row(pid, root):
    proc = Path("/proc") / str(pid)
    fields = {}
    for source in ("smaps_rollup", "status"):
        for line in (proc / source).read_text().splitlines():
            key, _, value = line.partition(":")
            if key in METRICS:
                fields[key] = int(value.split()[0])
    receipts = sum(1 for _ in (root / "apply-operations").glob("*.json"))
    return [*(fields[metric] for metric in METRICS), receipts, stored_generation(root)]


def exercise(ssh, args, start, requests, asset, generation, begin, end, sampled):
    revision = 0
    sequence = 1
    pushes = 0
    burst_count = 0
    next_status = next_push = begin
    next_burst = begin + args.burst_interval

    def request(kind, path, payload):
        code, body, elapsed = http(ssh, path, payload)
        result = body.get("operation", {}).get("result", {})
        requests.writerow([
            round(time.monotonic() - start, 3), kind, code, round(1000 * elapsed, 2),
            result.get("state", {}).get("currentGeneration", generation), result.get("changed", "")
        ])
        return code, body, result

    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        while time.monotonic() < end:
            if sampled.done():
                sampled.result()
            now = time.monotonic()
            if now >= next_burst:
                burst_count += 1
                asset = asset_for(burst_count)
                payloads = [apply_payload(sequence + offset, generation, revision, asset, True) for offset in range(4)]
                sequence += 4
                futures = [pool.submit(http, ssh, "/v2/apply", payload) for payload in payloads]
                successes = 0
                for future in futures:
                    code, body, elapsed = future.result()
                    outcome = body.get("operation", {}).get("result", {})
                    requests.writerow([
                        round(time.monotonic() - start, 3), "burst", code, round(1000 * elapsed, 2),
                        outcome.get("state", {}).get("currentGeneration", generation), outcome.get("changed", "")
                    ])
                    if code == 200 and outcome.get("changed") is True:
                        successes += 1
                    elif code != 409 or body.get("code") != "generation_conflict":
                        raise RuntimeError(f"Unexpected burst result {code}: {body}")
                if successes != 1:
                    raise RuntimeError(f"Expected one burst mutation, observed {successes}.")
                generation += 1
                next_burst += args.burst_interval
            if now >= next_status:
                path = "/v2/state" if round((next_status - begin) / 5) % 2 == 0 else "/v2/status"
                code, body, _ = request("state", path, {})
                if code != 200 or body["state"]["currentGeneration"] != generation:
                    raise RuntimeError(f"Unexpected generation read {code}: {body}")
                next_status += 5
            if now >= next_push:
                pushes += 1
                change = pushes % 10 == 0
                revision += int(change)
                code, body, outcome = request(
                    "apply", "/v2/apply", apply_payload(sequence, generation, revision, asset, False)
                )
                sequence += 1
                if code != 200 or outcome.get("changed") is not change:
                    raise RuntimeError(f"Unexpected apply result {code}: {body}")
                generation += int(change)
                if outcome.get("state", {}).get("currentGeneration") != generation:
                    raise RuntimeError(f"Unexpected apply generation {generation}: {body}")
                next_push += 10
            time.sleep(max(0, min(next_status, next_push, next_burst, end) - time.monotonic()))


def sample(pid, root, start, durations, output, stop_sampling):
    phases = ("warmup", "load", "cooldown")
    ends = [sum(durations[:index + 1]) for index in range(len(durations))]
    with output.open("w", newline="", buffering=1) as handle:
        rows = csv.writer(handle)
        rows.writerow(["elapsed_seconds", "phase", *METRICS, "receipts", "generation"])
        while not stop_sampling.is_set():
            elapsed = time.monotonic() - start
            phase = next((phase for phase, end in zip(phases, ends) if elapsed < end), None)
            if phase is None:
                break
            rows.writerow([round(elapsed, 3), phase, *memory_row(pid, root)])
            stop_sampling.wait(min(5, ends[-1] - elapsed))


def run(binary, args, name, durations, gc=None):
    output = args.output / name
    output.mkdir()
    print(f"Starting {name} ({sum(durations)} seconds)", flush=True)
    with fixture(binary, output, gc) as (pid, root, ssh):
        asset = asset_for(0)
        code, body, _ = http(ssh, "/v2/apply", apply_payload(0, 0, 0, asset, True))
        if code != 200 or body["operation"]["result"]["state"]["currentGeneration"] != 1:
            raise RuntimeError(f"Fixture apply failed with {code}: {body}")
        start = time.monotonic()
        begin = start + durations[0]
        end = begin + durations[1]
        with (output / "requests.csv").open("w", newline="", buffering=1) as handle, \
                concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            requests = csv.writer(handle)
            requests.writerow(["elapsed_seconds", "kind", "status", "duration_ms", "generation", "changed"])
            stop_sampling = threading.Event()
            sampled = pool.submit(sample, pid, root, start, durations, output / "samples.csv", stop_sampling)
            try:
                while time.monotonic() < begin:
                    if sampled.done():
                        sampled.result()
                    time.sleep(min(1, max(0, begin - time.monotonic())))
                exercise(ssh, args, start, requests, asset, 1, begin, end, sampled)
                sampled.result()
            finally:
                stop_sampling.set()
    print(f"Completed {name}", flush=True)
    return name


def summarize(path):
    with (path / "samples.csv").open(newline="") as handle:
        rows = list(csv.DictReader(handle))
    with (path / "requests.csv").open(newline="") as handle:
        requests = list(csv.DictReader(handle))
    warmup = [int(row["Pss"]) for row in rows if row["phase"] == "warmup"]
    load = [row for row in rows if row["phase"] == "load"]
    cooldown = [int(row["Pss"]) for row in rows if row["phase"] == "cooldown"]
    load_anon = [int(row["Pss_Anon"]) for row in load]
    hour = 3600 // 5
    apply_ms = sorted(float(row["duration_ms"]) for row in requests if row["kind"] == "apply")
    return {
        "warmup_pss_kib": statistics.median(warmup) if warmup else None,
        "peak_pss_kib": max(int(row["Pss"]) for row in rows),
        "peak_rss_kib": max(int(row["VmHWM"]) for row in rows),
        "load_peak_pss_kib": max((int(row["Pss"]) for row in load), default=None),
        "load_peak_rss_kib": max((int(row["Rss"]) for row in load), default=None),
        "last_load_hour_anon_delta_kib": (
            statistics.median(load_anon[-hour:]) - statistics.median(load_anon[-2 * hour:-hour])
            if len(load_anon) >= 2 * hour else None
        ),
        "cooldown_pss_kib": statistics.median(cooldown[-min(360, len(cooldown)):]) if cooldown else None,
        "apply_p95_ms": apply_ms[(len(apply_ms) - 1) * 95 // 100] if apply_ms else None,
        "receipts": int(rows[-1]["receipts"]),
        "generation": int(rows[-1]["generation"])
    }, rows


def report(output, names):
    aggregates = {name: summarize(output / name) for name in names}
    (output / "summary.json").write_text(json.dumps(
        {name: aggregate for name, (aggregate, _) in aggregates.items()}, indent=2
    ) + "\n")
    palette = ("#1d4ed8", "#b45309", "#15803d", "#9333ea")
    duration = max(float(row["elapsed_seconds"]) for _, rows in aggregates.values() for row in rows)
    ymax = max(int(row["Pss"]) for _, rows in aggregates.values() for row in rows)
    lines = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 960 400">',
        '<rect width="960" height="400" fill="white"/>',
        '<g font-family="sans-serif" fill="#111827">',
        '<text x="65" y="32" font-size="20">Daemon PSS (MiB)</text>',
        '<path d="M65 55V325H915" fill="none" stroke="#64748b"/>'
    ]
    for index in range(5):
        y = 325 - index * 67.5
        lines.append(f'<text x="55" y="{y + 4}" text-anchor="end">{index * ymax / 4096:.1f}</text>')
    for index in range(5):
        x = 65 + index * 212.5
        lines.append(f'<text x="{x}" y="348" text-anchor="middle">{index * duration / 240:.1f}m</text>')
    for index, (name, (_, rows)) in enumerate(aggregates.items()):
        color = palette[index]
        points = " ".join(
            f'{65 + 850 * float(row["elapsed_seconds"]) / max(duration, 1):.1f},'
            f'{325 - 270 * int(row["Pss"]) / ymax:.1f}'
            for row in rows
        )
        lines.append(f'<polyline points="{points}" fill="none" stroke="{color}" stroke-width="1.5"/>')
        lines.append(f'<text x="{65 + index * 210}" y="382" fill="{color}">{name}</text>')
    lines.append("</g></svg>")
    (output / "pss.svg").write_text("\n".join(lines) + "\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--optimized", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--warmup", type=int, default=30 * 60)
    parser.add_argument("--load", type=int, default=390 * 60)
    parser.add_argument("--cooldown", type=int, default=60 * 60)
    parser.add_argument("--burst-interval", type=int, default=30 * 60)
    parser.add_argument("--gc-comparison", action="store_true", help="add two shorter optimized runs with explicit GC modes")
    args = parser.parse_args()
    if sys.platform != "linux" or os.geteuid():
        parser.error("Run as root in an isolated Linux VM with bird2 and OpenSSH installed.")
    if min(args.warmup, args.load, args.cooldown, args.burst_interval) <= 0:
        parser.error("Durations and burst interval must be positive.")
    args.output.mkdir(parents=True)
    durations = (args.warmup, args.load, args.cooldown)
    variants = [
        (args.baseline, "baseline", durations, None),
        (args.optimized, "optimized", durations, None)
    ]
    if args.gc_comparison:
        short = (min(args.warmup, 300), min(args.load, 1800), min(args.cooldown, 300))
        variants.extend([
            (args.optimized, "server-gc", short, "1"),
            (args.optimized, "workstation-gc", short, "0")
        ])
    names = []
    for binary, name, phase_durations, gc in variants:
        names.append(run(binary, args, name, phase_durations, gc))
        report(args.output, names)


if __name__ == "__main__":
    main()
