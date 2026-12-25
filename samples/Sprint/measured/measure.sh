#!/bin/bash
# measure.sh [rounds] - the seven versions of the function side by side: builds them, holds their pictures against
# each other, and times their cold starts in the emulator that AWS publishes.
#
# Linux on x64, with the .NET 10 SDK, clang or gcc, curl, xz and /usr/bin/python3. It downloads the emulator and
# Node.js, checks both by their SHA-256, and gets Amazon's packages from nuget.org. Everything goes to $WORK
# (/var/tmp/sprint), the result too: cold.json. Nothing is sent to AWS.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
export WORK="${WORK:-/var/tmp/sprint}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}"
mkdir -p "$WORK/fn" "$WORK/src"

# fetch <address> <sha-256> <file>: downloads a file once, and stops when it is not the one that was meant.
fetch() {
  [ -f "$3" ] || curl -fsSL --max-time 300 "$1" -o "$3"
  echo "$2  $3" | sha256sum -c --quiet
}
fetch https://github.com/aws/aws-lambda-runtime-interface-emulator/releases/download/v1.38/aws-lambda-rie-x86_64 \
  5ccd1df155e92aa3eb055e60fba492afdebf424626a7983b13a39aa5c2b71616 "$WORK/aws-lambda-rie"
fetch https://nodejs.org/dist/v24.24.0/node-v24.24.0-linux-x64.tar.xz \
  e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17 "$WORK/node.tar.xz"
[ -x "$WORK/node" ] || tar -xJf "$WORK/node.tar.xz" -C "$WORK" --strip-components=2 node-v24.24.0-linux-x64/bin/node
chmod +x "$WORK/aws-lambda-rie"

# publish <name> <project> [options]: each in a copy of its own, so that they can be built at the same time.
publish() {
  local name=$1 project=$2
  shift 2
  rm -rf "${WORK:?}/src/$name" "${WORK:?}/fn/$name"
  mkdir -p "$WORK/src/$name/Sprint"
  cp "$here/../../global.json" "$WORK/src/$name/"
  tar -C "$here/.." --exclude=bin --exclude=obj --exclude='*.zip' -cf - . | tar -C "$WORK/src/$name/Sprint" -xf -
  if ! dotnet publish "$WORK/src/$name/Sprint/$project" -c Release -o "$WORK/fn/$name" "$@" > "$WORK/$name.log" 2>&1; then
    tail -20 "$WORK/$name.log"
    return 1
  fi
  rm -f "$WORK/fn/$name"/*.dbg "$WORK/fn/$name"/*.pdb
}
publish assembly Bars &              builds=($!)
publish csharp-asm Function &        builds+=($!)
publish csharp-own measured/OwnLoop & builds+=($!)
publish amazon-aot measured/Amazon -p:Kind=Aot & builds+=($!)
publish amazon-jit measured/Amazon -p:Kind=Jit & builds+=($!)
for build in "${builds[@]}"; do wait "$build"; done
mkdir -p "$WORK/fn/node" "$WORK/fn/python"
{ echo "#!$WORK/node"; tail -n +2 "$here/node/bootstrap"; } > "$WORK/fn/node/bootstrap"      # by its full path: "env" would be one more program to start
cp "$here/python/bootstrap" "$WORK/fn/python/"
chmod +x "$WORK"/fn/*/bootstrap

fn="$WORK/fn"
"$WORK/node" --version
/usr/bin/python3 --version
dotnet --version
python3 "$here/same.py" 3000 csharp-asm="$fn/csharp-asm" assembly="$fn/assembly" csharp-own="$fn/csharp-own" node="$fn/node" python="$fn/python"
uptime
python3 "$here/cold.py" "$WORK/aws-lambda-rie" "${1:-41}" "$WORK/cold.json" assembly="$fn/assembly" csharp-asm="$fn/csharp-asm" csharp-own="$fn/csharp-own" \
  amazon-aot="$fn/amazon-aot" amazon-jit="$fn/amazon-jit" node="$fn/node" python="$fn/python"
uptime
