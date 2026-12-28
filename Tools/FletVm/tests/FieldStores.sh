#!/usr/bin/env bash
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "$2/field-stores.XXXXXX")
mkdir -p "$work/Host" "$work/StandardLibrary"
cp -R "$here/../Bytecode" "$here/../Runtime" "$work/"
cp "$here/../Host/"{Floats,Text}.flet "$work/Host/"
cp "$here/../StandardLibrary/"{StandardFletModule,JsonCalls}.flet "$work/StandardLibrary/"
cp "$here/FieldStores.flet" "$work/main.flet"
"$1" build --native --release "$work/main.flet" -o "$work/stores"
"$work/stores"
