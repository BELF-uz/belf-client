#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -eq 0 ]; then
  echo "usage: verify-runtime-package.sh PAYLOAD_OR_BINARY [...]" >&2
  exit 2
fi

for payload_root in "$@"; do
  if [ ! -e "$payload_root" ]; then
    echo "runtime payload does not exist: $payload_root" >&2
    exit 1
  fi

  desktop_found=0
  while IFS= read -r -d '' entry; do
    name=${entry##*/}
    lower_name=$(printf '%s' "$name" | tr '[:upper:]' '[:lower:]')
    case "$lower_name" in
      belf-desktop|belf-desktop.exe)
        desktop_found=1
        ;;
      rustc|rustc.exe|cargo|cargo.exe|rustup|rustup.exe|.cargo|node|node.exe|node_modules|npm|npm.cmd|npm.exe|npx|npx.cmd|dotnet|dotnet.exe|msbuild|msbuild.exe)
        echo "developer toolchain found in runtime payload: $entry" >&2
        exit 1
        ;;
    esac
  done < <(find "$payload_root" -print0)

  if [ "$desktop_found" -ne 1 ]; then
    echo "belf-desktop executable was not found in the runtime payload: $payload_root" >&2
    exit 1
  fi
done

echo "runtime payload contains BELF and no developer toolchain executables"
