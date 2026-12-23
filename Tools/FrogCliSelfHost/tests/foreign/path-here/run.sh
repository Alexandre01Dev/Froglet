# What frog starts to read a project, and to build it. The project was just cloned, and has programs with the names of those of the machine:
# each writes its name in `ran` when it is started. A PATH that holds `.`, or that ends with `:`, asks for the programs of the folder one is in.
mkdir traps clone && cd clone || exit
names="cmd sh bash env mv cp rm mkdir mktemp curl ps lsof sed stat readlink getconf xargs tr awk sha256sum shasum clang cc ld git cargo rustc python3 java javac"
for name in $names; do
    printf '#!/bin/sh\necho "%s" >> "%s/ran"\nexit 1\n' "$name" "$dir" > "../traps/$name" && chmod +x "../traps/$name" && cp "../traps/$name" .
done
mkdir phys
printf 'project clone {\n    version = "0.1.0"\n    include std\n    dependencies { phys { path = "phys" } }\n}\n' > project.pad
printf 'project phys {\n    version = "0.1.0"\n    include std\n}\n' > phys/project.pad
printf 'export fun two(): Int { return 2; }\n' > phys/phys.flet
printf 'int half(int n);\n' > physics.h && printf '#include "physics.h"\nint half(int n) { return n / 2; }\n' > physics.c
printf 'using interop.c;\n\nimport physics.{half}\nimport phys.{two}\n\nprint(half(4) + two());\n' > main.flet
ran() { if [ -e "$dir/ran" ]; then echo "   started: $(sort -u "$dir/ran" | tr '\n' ' ')"; rm "$dir/ran"; else echo "   nothing of these names was started"; fi; }
session() { # what an editor says: a file is opened, then all is closed
    python3 -I - "$PWD" <<'P'
import json, sys
uri = "file://" + sys.argv[1]
def say(**m):
    body = json.dumps(dict(jsonrpc="2.0", **m)); sys.stdout.write(f"Content-Length: {len(body.encode())}\r\n\r\n{body}")
say(id=1, method="initialize", params={"processId": None, "rootUri": uri, "capabilities": {}})
say(method="initialized", params={})
say(method="textDocument/didOpen", params={"textDocument": {"uri": uri + "/main.flet", "languageId": "froglet", "version": 1, "text": open("main.flet").read()}})
say(id=2, method="textDocument/hover", params={"textDocument": {"uri": uri + "/main.flet"}, "position": {"line": 3, "character": 7}})
say(id=3, method="shutdown"); say(method="exit")
P
}
session > ../session
echo "== read, when the machine's own programs write their names: nothing is started"
for step in "check main.flet" "check --no-fix main.flet" "doc physics.h" "audit" "list" "fix --dry-run main.flet"; do echo "\$ frog $step"; PATH="$dir/traps:$PATH" "$frog" $step > ../said 2>&1; ran; done
echo "\$ frog lsp"; PATH="$dir/traps:$PATH" "$frog" lsp < ../session | grep -o '"id":2,"result":{"contents"' ; ran
"$frog" install > /dev/null
for path in "$PATH:" "$PATH:." ".:$PATH"; do
    case "$path" in *:) echo "== built, with a PATH that ends with :" ;; *:.) echo "== built, with . at the end of PATH" ;; *) echo "== built, with . before all" ;; esac
    for step in "check main.flet" "install" "build --native main.flet -o app"; do
        echo "\$ frog $step"; PATH="$path" FROG_NO_CACHE=1 "$frog" $step 2>&1 | sed -E 's/ \([0-9]+ functions.*//'; ran
    done
    ./app; rm -f app
done
