#!/usr/bin/env bash
# PadRoles.sh <self-hosted frog> <scratch directory>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/pad-roles.XXXXXX")
cd "$work"
refused() {
    local expected=$1
    shift
    if "$frog" check --no-fix "$@" >problem 2>&1 || ! grep -Fq "$expected" problem; then
        cat problem >&2
        echo "Expected refusal containing $expected" >&2
        exit 1
    fi
}
mkdir -p src/{vault,tools,common,lib} demo
cat > demo/roles.pad <<'PAD'
project {
    role client { annotation = true }
    role server { annotation = true }
    role worker
    family backend = [server, worker]
    library api { backend = [lib.common]; server = [lib.data] }
}
PAD
cat > project.pad <<'PAD'
project {
    include std
    import std.platforms
    import demo.roles
    variant dev
    variant prod
    sources = "src"
    entrypoints { client = "src/page.flet"; server = "src/start.flet"; worker = "src/start.flet" }
    files {
        backend = ["common/{module}.flet"]
        server = ["vault/{module}.flet"]
        dev + server = ["tools/D_{module}.flet"]
        server + dev + linux = ["tools/Only_{module}.flet"]
    }
    library api { dev + server = [lib.dev] }
}
PAD
echo 'export fun apiName(): String { return "core" }' > src/api.flet
echo 'role server
export fun data(): String { return "data" }' > src/lib/data.flet
echo 'role backend
export fun common(): String { return "backend" }' > src/lib/common.flet
echo 'role server
variant dev
export fun devTools(): String { return "dev" }' > src/lib/dev.flet
echo 'role backend
export fun job(): String { return "shared" }' > src/common/job.flet
echo 'role server
export fun job(): String { return "vault" }' > src/vault/job.flet
echo 'role server
variant dev
export fun job(): String { return "development" }' > src/tools/D_job.flet
echo 'variant dev
role server
platform linux
export fun job(): String { return "linux" }' > src/tools/Only_job.flet
cat > src/start.flet <<'FLET'
role backend
include api;
include job;
@server
class Store { fun read(): String { return data() } }
@role(worker)
fun label(): String { return "queue" }
@server
fun label(): String { return Store().read() }
@variant(dev) @role(server)
fun label(): String { return devTools() }
print(when role { backend => common() }, job(), label())
FLET
cat > src/page.flet <<'FLET'
role client
include api;
@server
class PrivateStore { fun read(): String { return neverCompiled() } }
@client
fun title(): String { return "page" }
print(apiName(), title())
FLET
[[ $("$frog" run --role server --variant prod) == "backend vault data" ]]
[[ $("$frog" run --role worker) == "backend shared queue" ]]
[[ $("$frog" run --role client --variant dev) == "core page" ]]
[[ $("$frog" run --role server --variant dev) =~ ^backend\ (development|linux)\ dev$ ]]
"$frog" build --role client --platform web --variant prod -o web >/dev/null
test -s web/index.html
if grep -q 'neverCompiled\|PrivateStore' web/*.js; then exit 1; fi
echo "ok   role entries, family, conditional libraries, functions, types, shorthand and branch"
"$frog" check --role server --platform linux --variant dev >/dev/null
echo 'export fun job(): String { return "missing header" }' > src/tools/Only_job.flet
refused FLET4131 --role server --platform linux --variant dev
echo 'role client
variant dev
platform linux
export fun job(): String { return "wrong header" }' > src/tools/Only_job.flet
refused FLET4129 --role server --platform linux --variant dev
echo "ok   three axes in any order, required and conflicting headers"
refused FLET4102 --role client --role server
refused FLET4101 --role unknown src/page.flet
refused FLET4129 --role server src/page.flet
cat > src/mixed.flet <<'FLET'
@server
import lib.data.{data};
@role(worker)
include notInstalled;
@client
fun label(): String { return "client" }
@server
fun label(): String { return data() }
print(label())
FLET
[[ $("$frog" run --role client src/mixed.flet) == "client" ]]
[[ $("$frog" run --role server src/mixed.flet) == "data" ]]
refused notInstalled --role worker src/mixed.flet
echo "ok   role annotations on named and whole-module imports"
echo 'print(PrivateStore().read())' >> src/page.flet
refused PrivateStore --role client
echo 'role client
include link;' > src/page.flet
echo 'include lib.data;' > src/link.flet
refused FLET4129 --role client
echo 'include vault.job;' > src/link.flet
echo 'export fun job(): String { return "internal" }' > src/vault/job.flet
sed 's/^    sources/    requireHeader = false; sources/' project.pad > relaxed
cp relaxed project.pad
refused FLET4129 --role client
echo "ok   client cannot reach server declarations, imports or files named directly through another module"
cat > src/marker_test.flet <<'FLET'
@server
fun testMarker() {
    if (when variant { dev => false, _ => true }) { panic("not dev") }
}
FLET
"$frog" test --role server --variant dev src/marker_test.flet
echo 'project { include std; role a; role b; files { a + b = ["{module}.flet"] } }' > project.pad
refused 'Unknown selector' src/page.flet
echo 'project { include std; import std.platforms; role worker; family invalid = [ios, worker] }' > project.pad
refused 'mixes platforms and roles' src/page.flet
echo 'project { include std; import demo.roles.{backend}; entrypoints { server = "../oops.flet" } }' > project.pad
refused 'relative' src/page.flet
echo "ok   tests, invalid selectors, mixed families and out-of-project entries"
