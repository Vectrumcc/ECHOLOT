#!/bin/bash
# Builds a program to give away:  apps/godot/scripts/build.sh [Linux|Windows] [test]
# Result: apps/godot/build/echolot-linux/ and echolot-linux.tar.zst (or -windows and .zip). Needs the export templates.
# test: a build that still knows the switches of game/Main.Tests.cs and plays without an account with them, for quit.sh and crew.sh.
# It lies in echolot-linux-test/ and is never given away, so it is not packed either.
set -e
cd "$(dirname "$0")/.."
kind=${1:-Linux}; name=echolot-${kind,,}; how=release
case ${2:-} in "") ;; test) name+=-test; how=debug ;; *) sed -n '2,5s/^# \{0,1\}//p' "$0"; exit 2 ;; esac
out=$PWD/build/$name
[ "$kind" = Windows ] && program=echolot.exe || program=echolot.x86_64
node tools/assets.mjs | tail -1
scripts/import.sh > /dev/null 2>&1
rm -rf "build/$name"; mkdir -p "$out"
log=$(mktemp); godot --headless --path game --export-$how "$kind" "$out/$program" > "$log" 2>&1 || { tail -30 "$log"; exit 1; }
grep -E "^ERROR" "$log" | sort | uniq -c | head || true
[ -s "$out/${program%.*}.pck" ] || { echo "no pack was written"; tail -30 "$log"; exit 1; }
if [ $how = debug ]; then echo "$out/$program"
elif [ "$kind" = Linux ]; then
  cp scripts/portable/* "$out/"; chmod +x "$out"/*.sh "$out/$program"
  tar -C build --zstd -cf "build/$name.tar.zst" "$name"; ls -lh "build/$name.tar.zst"
else
  (cd build && zip -qr "$name.zip" "$name"); ls -lh "build/$name.zip"
fi
du -sh "$out"
