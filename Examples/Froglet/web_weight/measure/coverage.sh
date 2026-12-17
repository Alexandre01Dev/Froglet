#!/usr/bin/env bash
# coverage.sh <frog> [out folder]: frog build --target web of every .fletx application of the repository (scratch, /tmp/ww)
set -u
frog=$1
root=$(cd "$(dirname "$0")/../../../.." && pwd)
export FROG_REPO_ROOT=$root
out=${2:-/tmp/ww/cov}
mkdir -p $out
targets=(
Examples/Froglet/fletx/counter
Examples/Froglet/fletx/form-variants
Examples/Froglet/fletx/shared-store
Examples/Froglet/fletx/styles
Examples/Froglet/include_css/good.fletx
Examples/Froglet/include_html/main.flet
Examples/Froglet/include_html/screen.fletx
Examples/Froglet/selfhost_moss/good.fletx
Examples/Froglet/selfhost_screen_checks/fixed.fletx
Examples/Froglet/web_one_runtime/main.flet
Examples/Froglet/web_one_runtime/screen.fletx
Examples/Froglet/web_weight/counter/app.fletx
Examples/Froglet/web_weight/filter/app.fletx
Examples/modular/ribbit
Examples/modular/ribbit-module/web/app.fletx
Examples/Extensions/lilyframe/examples/hello-window/ui/app.fletx
Examples/Extensions/lilyframe/templates/desktop-app/ui/app.fletx
Tools/ProjectWindow
Tools/ProjectWindow/src/project.fletx
Froglet.Registry/Web/Ui
Froglet.Registry/Web/Ui/site.fletx
Froglet.Registry/Web/Ui/home.fletx
Site
Site/shell/site.fletx
Site/content/en/book/$(ls $root/Site/content/en/book | head -1)
Site/content/en/book
Site/examples/notes/fletx/counter
Site/examples/notes/fletx/props
Site/examples/notes/fletx/shared-store
Site/examples/std/ui/state-needs-page
Editors/Ribbit.Fgram/fgram.fletx
)
printf '%s\t%s\t%s\t%s\t%s\n' target exit seconds bytes first-error-line
for t in "${targets[@]}"; do
  name=$(echo "$t" | tr '/' '_')
  o=$out/$name
  rm -rf "$o"; mkdir -p "$o"
  dir=$root/$t; [ -f "$dir" ] && dir=$(dirname "$dir")
  s=$(date +%s)
  (cd "$dir" && timeout 300 "$frog" build --target web "$root/$t" -o "$o") > "$o.log" 2>&1
  code=$?
  e=$(( $(date +%s) - s ))
  bytes=$(du -sb "$o" | cut -f1)
  err=$(grep -m1 -E '(^| )(error|Error|exception|FLET[A-Z]*[0-9]+)' "$o.log" | cut -c1-220)
  [ $code -ne 0 ] && [ -z "$err" ] && err=$(head -1 "$o.log" | cut -c1-220)
  printf '%s\t%s\t%s\t%s\t%s\n' "$t" "$code" "$e" "$bytes" "$err"
done
