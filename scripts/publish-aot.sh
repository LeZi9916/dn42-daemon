#!/usr/bin/env bash
#
# Publish the dn42-daemon Native AOT binary for Linux.
#
# Must run on Linux: Native AOT cannot cross-compile the operating system from
# Windows. Use a Linux container/CI runner, or scripts/publish-aot.ps1 for
# a win-x64 analysis build only.
#
# Usage:
#   scripts/publish-aot.sh                      # linux-x64
#   scripts/publish-aot.sh --runtime linux-arm64
#   scripts/publish-aot.sh --runtime linux-musl-x64
#   scripts/publish-aot.sh --runtime all
#
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
REPO_ROOT=$(cd -- "${SCRIPT_DIR}/.." && pwd)
PROJECT="${REPO_ROOT}/src/Dn42Daemon.Daemon/Dn42Daemon.Daemon.csproj"
ARTIFACTS_ROOT="${REPO_ROOT}/artifacts"

RUNTIME=""
CONFIGURATION="Release"
PACKAGE=1

usage() {
    cat <<'EOF'
dn42-daemon Linux Native AOT publish script

Usage:
  scripts/publish-aot.sh [options]

Options:
  -r, --runtime <rid>      linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64, or all
                           Default: linux-x64 on glibc, native architecture on musl
                           all: x64 and arm64 for the host libc (requires both toolchains)
  -c, --configuration <c>  Build configuration (default Release)
  -o, --output <dir>       Output directory (default artifacts/aot/<rid>)
      --no-package         Do not create artifacts/dn42-daemon-<rid>.tar.gz
  -h, --help               Show this help

Requirements:
  * Linux host (any distribution with a supported clang/libc toolchain)
  * .NET SDK 10.0.4xx (see global.json)
  * clang, linker and zlib development headers (Alpine: clang build-base zlib-dev musl-utils)
EOF
}

log() { printf '[publish] %s\n' "$*"; }
warn() { printf '[publish] warning: %s\n' "$*" >&2; }
die() { printf '[publish] error: %s\n' "$*" >&2; exit 1; }

OUTPUT_DIR=""

while (($# > 0)); do
    case "$1" in
        -r|--runtime)
            [[ $# -ge 2 ]] || die "--runtime requires a value"
            RUNTIME=$2
            shift 2
            ;;
        -c|--configuration)
            [[ $# -ge 2 ]] || die "--configuration requires a value"
            CONFIGURATION=$2
            shift 2
            ;;
        -o|--output)
            [[ $# -ge 2 ]] || die "--output requires a value"
            OUTPUT_DIR=$2
            shift 2
            ;;
        --no-package)
            PACKAGE=0
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            die "unknown argument: $1"
            ;;
    esac
done

case "$RUNTIME" in
    ""|linux-x64|linux-arm64|linux-musl-x64|linux-musl-arm64|all) ;;
    *) die "unsupported runtime '${RUNTIME}'" ;;
esac

if [[ $RUNTIME == all && -n $OUTPUT_DIR ]]; then
    die "--output cannot be combined with --runtime all"
fi

# ---------------------------------------------------------------- preflight

[[ $(uname -s) == "Linux" ]] || die "Native AOT for Linux must be built on Linux (Windows cannot cross-build the OS)."

HOST_ARCH=$(uname -m)
RID_PREFIX=linux
LDD_VERSION=$(ldd --version 2>&1 || true)
if [[ -f /etc/alpine-release || $LDD_VERSION == *"musl libc"* ]]; then
    RID_PREFIX=linux-musl
fi
if [[ -z $RUNTIME ]]; then
    case "$RID_PREFIX:$HOST_ARCH" in
        linux-musl:aarch64|linux-musl:arm64) RUNTIME=linux-musl-arm64 ;;
        linux-musl:*) RUNTIME=linux-musl-x64 ;;
        *) RUNTIME=linux-x64 ;;
    esac
fi
case "$RUNTIME" in
    all) RUNTIMES=("${RID_PREFIX}-x64" "${RID_PREFIX}-arm64") ;;
    "${RID_PREFIX}-x64"|"${RID_PREFIX}-arm64") RUNTIMES=("$RUNTIME") ;;
    *) die "target '${RUNTIME}' requires a matching libc build host or container" ;;
esac

command -v dotnet >/dev/null 2>&1 || die "dotnet SDK not found in PATH"
[[ -f $PROJECT ]] || die "project not found: ${PROJECT}"
[[ -f ${REPO_ROOT}/global.json ]] || warn "global.json not found; SDK version is not pinned"

log "dotnet: $(dotnet --version)"
if ! dotnet --list-sdks | grep -q '^10\.'; then
    warn "no .NET 10 SDK detected; global.json requires 10.0.401 (rollForward latestFeature)"
fi

command -v clang >/dev/null 2>&1 || die "clang not found. Install it, e.g.: apt-get install -y clang"

ZLIB_OK=0
for header in /usr/include/zlib.h /usr/local/include/zlib.h; do
    if [[ -f $header ]]; then
        ZLIB_OK=1
        break
    fi
done
if (( ! ZLIB_OK )) && command -v pkg-config >/dev/null 2>&1 && pkg-config --exists zlib 2>/dev/null; then
    ZLIB_OK=1
fi
if (( ! ZLIB_OK )); then
    die "zlib development files not found (Alpine: zlib-dev; Debian/Ubuntu: zlib1g-dev; RHEL/Fedora: zlib-devel)"
fi

if (( EUID == 0 )); then
    warn "building as root; prefer a normal user (root-owned obj/bin files may break later builds)"
fi

# ---------------------------------------------------------------- publish

read_version() {
    local file="${REPO_ROOT}/src/Dn42Daemon.Daemon/Versioning/DaemonVersionInfo.cs"
    if [[ -f $file ]]; then
        sed -n 's/.*Version = "\([^"]*\)".*/\1/p' "$file" | head -n 1
    fi
}

VERSION=$(read_version)
[[ -n $VERSION ]] || VERSION="0.0.0"
log "daemon version: ${VERSION}"

mkdir -p "$ARTIFACTS_ROOT"

for RID in "${RUNTIMES[@]}"; do
    DEST="${OUTPUT_DIR:-${ARTIFACTS_ROOT}/aot/${RID}}"
    log "publishing ${RID} (${CONFIGURATION}) -> ${DEST}"
    rm -rf -- "$DEST"
    mkdir -p "$DEST"

    dotnet publish "$PROJECT" \
        --configuration "$CONFIGURATION" \
        --runtime "$RID" \
        --self-contained true \
        -p:PublishAot=true \
        -p:StripSymbols=true \
        -p:InvariantGlobalization=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        --output "$DEST"

    BINARY="${DEST}/dn42-daemon"
    [[ -f $BINARY ]] || die "publish did not produce ${BINARY}"
    chmod 0755 "$BINARY"

    if command -v file >/dev/null 2>&1 && ! file -b "$BINARY" | grep -q 'ELF'; then
        die "published binary is not a Linux ELF file: ${BINARY}"
    fi

    if [[ (${RID##*-} == x64 && $HOST_ARCH == x86_64) || (${RID##*-} == arm64 && ($HOST_ARCH == aarch64 || $HOST_ARCH == arm64)) ]]; then
        log "smoke check: ${BINARY} version"
        "$BINARY" version || die "published binary failed to run 'version'"
    else
        warn "skipping execution check for ${RID} on ${HOST_ARCH}"
    fi

    (
        cd "$DEST"
        sha256sum dn42-daemon > SHA256SUMS
    )
    log "sha256: $(cut -d' ' -f1 "${DEST}/SHA256SUMS")"
    log "binary size: $(du -h "$BINARY" | cut -f1)"

    if (( PACKAGE )); then
        BUNDLE="${ARTIFACTS_ROOT}/dn42-daemon-${RID}.tar.gz"
        STAGE=$(mktemp -d)
        trap 'rm -rf -- "${STAGE:-}"' EXIT
        install -m 0755 "$BINARY" "${STAGE}/dn42-daemon"
        install -m 0644 "${DEST}/SHA256SUMS" "${STAGE}/SHA256SUMS"
        install -m 0755 "${REPO_ROOT}/deploy/install.sh" "${STAGE}/install.sh"
        install -m 0755 "${REPO_ROOT}/deploy/uninstall.sh" "${STAGE}/uninstall.sh"
        install -d -m 0755 "${STAGE}/systemd" "${STAGE}/openrc" "${STAGE}/sshd" "${STAGE}/networkmanager" "${STAGE}/scripts"
        install -m 0644 "${REPO_ROOT}/deploy/systemd/dn42-daemon.service" "${STAGE}/systemd/dn42-daemon.service"
        install -m 0644 "${REPO_ROOT}/deploy/systemd/dn42-daemon-network-persist.service" "${STAGE}/systemd/dn42-daemon-network-persist.service"
        install -m 0755 "${REPO_ROOT}/deploy/openrc/dn42-daemon" "${STAGE}/openrc/dn42-daemon"
        install -m 0644 "${REPO_ROOT}/deploy/sshd/dn42-daemon.conf" "${STAGE}/sshd/dn42-daemon.conf"
        install -m 0755 "${REPO_ROOT}/deploy/sshd/check-policy.sh" "${STAGE}/sshd/check-policy.sh"
        install -m 0755 "${REPO_ROOT}/deploy/networkmanager/90-dn42-daemon" "${STAGE}/networkmanager/90-dn42-daemon"
        install -m 0755 "${REPO_ROOT}/scripts/smoke-test.sh" "${STAGE}/scripts/smoke-test.sh"
        tar -C "$STAGE" -czf "$BUNDLE" .
        rm -rf -- "$STAGE"
        trap - EXIT
        log "bundle: ${BUNDLE} ($(du -h "$BUNDLE" | cut -f1))"
    fi
done

log "done"
