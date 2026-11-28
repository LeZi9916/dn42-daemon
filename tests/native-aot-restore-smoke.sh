#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 1 ]]; then
    printf 'Usage: %s <runtime-identifier>\n' "$0" >&2
    exit 2
fi

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

# A RID-specific restore includes the ILCompiler and runtime packs used by Native AOT.
dotnet restore src/Dn42Daemon.Daemon/Dn42Daemon.Daemon.csproj \
    --runtime "$1" \
    -p:NuGetAudit=true \
    -warnaserror:NU1903
