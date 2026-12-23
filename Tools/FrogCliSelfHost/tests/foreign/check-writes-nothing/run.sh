# `frog check` of a project that uses a folder, whose frog.lock is missing or old: read with the lock that an install would write, and not written.
export USERPROFILE="$dir/home"
mkdir -p app/phys traps && cd app || exit
for name in mv sh rm mkdir cmd env cp; do printf '#!/bin/sh\necho "%s" >> "%s/ran"\nexit 1\n' $name "$dir" > "../traps/$name" && chmod +x "../traps/$name"; done
printf 'project app {\n    version = "0.1.0"\n    include std\n    dependencies { phys { path = "phys" } }\n}\n' > project.pad
printf 'project phys {\n    version = "0.1.0"\n    include std\n}\n' > phys/project.pad
printf 'export fun two(): Int { return 2; }\n' > phys/phys.flet
printf 'import phys.{two}\n\nprint(two());\n' > main.flet
state() { find . | LC_ALL=C sort; find . -type f -exec cksum {} + | LC_ALL=C sort; }
checked() {
    state > ../before
    echo "\$ frog check $*"; PATH="$dir/traps:$PATH" "$frog" check "$@" 2>&1 | sed 's/ (.*//'
    state | cmp -s - ../before && echo "   nothing was written" || echo "   something was written: $(ls -A | tr '\n' ' ')"
    if [ -e "$dir/ran" ]; then echo "   started: $(sort -u "$dir/ran" | tr '\n' ' ')"; rm "$dir/ran"; else echo "   nothing was started"; fi
}
echo "== without a frog.lock"
checked main.flet
echo "== with one that is current"
"$frog" run main.flet
checked main.flet
echo "== with an old one"
sed 's/"0.1.0"/"0.0.9"/' frog.lock > ../old && cp ../old frog.lock
checked main.flet
echo "== a folder that asks for more than it was granted"
printf 'project phys {\n    version = "0.1.0"\n    include std\n    capabilities fs\n}\n' > phys/project.pad
checked main.flet
