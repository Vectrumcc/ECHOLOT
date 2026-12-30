#!/bin/bash
# Measures frame times in eight places of the game. Plug in the charger, close the browser and other programs, start this, and leave the
# computer alone for about ten minutes. The result is written next to this file: results/perf-<date>.txt and .json.
# Options of --perf can be added: ./measure.sh --displays classic,integrated --quality niedrig compares the two kinds of displays.
cd "$(dirname "$0")" || exit 1
mkdir -p results
./echolot.x86_64 -- --perf --out "$PWD/results" "$@" --quality mittel,niedrig
