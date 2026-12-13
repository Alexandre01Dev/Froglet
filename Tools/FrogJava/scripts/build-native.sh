#!/usr/bin/env bash
# Builds FletVm's embedding library for this machine (Tools/FletVm/Embed.flet as a shared C library, with the
# libraries its native tiers load beside it) into <output folder>, which build-runtime.sh puts in the jar.
#
#   scripts/build-native.sh <output folder>
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:?usage: build-native.sh <output folder>}"
cd "$here/../FletVm"
frog build --lib Embed.flet --shared --name fletvm_embed -o "$out"
