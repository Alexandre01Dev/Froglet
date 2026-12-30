# The commands and options of the two frogs

Written by `Tools/FrogCliSelfHost/tests/parity/commands.py --write` from the sources of the C# frog (`Tools/FrogCli`) and of
the frog written in Froglet (`Tools/FrogCliSelfHost/src/Cli`): do not edit it. An option is listed under a command when the
code of the command reads it. The notes come from `commands.tsv` beside the script.

| | both | only C# | only new |
|---|---|---|---|
| commands | 45 | 0 | 12 |
| options | 239 | 132 | 292 |

These are static reads. A parser accepting an option does not establish that its behavior matches.
Explicit refusals in `unportedOptions` follow.

- `frog build --mod`
- `frog build --package`
- `frog build --hybrid`
- `frog build --hybrid-profile`
- `frog build --llvm-jit`
- `frog build --embed-native`
- `frog build --page-reset`
- `frog build --moss-classes`
- `frog run --hybrid`
- `frog run --hybrid-profile`
- `frog run --llvm-jit`
- `frog run --embed-native`
- `frog run --tracy`
- `frog run --tracy-wait`
- `frog run --seconds`
- `frog run --stack-depth`
- `frog diagnose --native-out`
- `frog mcp --allow-native`

Options the C# frog reads on a command line and the new one refuses: `--il`.

| Command | Option | Where | Note |
|---|---|---|---|
| (every command) | `--help` | both |  |
| (every command) | `--moss-classes` | both |  |
| (every command) | `--no-color` | both |  |
| (every command) | `--page-reset` | both |  |
| (every command) | `--plain` | both |  |
| (every command) | `--version` | both |  |
| `add` |  | both |  |
| `add` | `--allow-build` | only new |  |
| `add` | `--allow-capability` | both |  |
| `add` | `--allow-native-tool` | both |  |
| `add` | `--allow-network-build` | only C# |  |
| `add` | `--allow-new` | both |  |
| `add` | `--allow-signer-change` | both |  |
| `add` | `--as` | only new |  |
| `add` | `--cargo` | only C# |  |
| `add` | `--cc` | only C# |  |
| `add` | `--cxx` | only C# |  |
| `add` | `--features` | only new |  |
| `add` | `--from-source` | only C# |  |
| `add` | `--frozen` | both |  |
| `add` | `--no-syntax` | only C# |  |
| `add` | `--offline` | both |  |
| `add` | `--prebuilt` | only C# |  |
| `add` | `--registry` | both |  |
| `add` | `--syntax` | only C# |  |
| `add` | `--yes` | only new |  |
| `ai` |  | both |  |
| `ai` | `--accept` | both |  |
| `ai` | `--accept-findings` | both |  |
| `ai` | `--allow-new` | only C# | HTTP support for package lookup does not imply support in ai enable |
| `ai` | `--check` | both |  |
| `ai` | `--force` | only C# |  |
| `ai` | `--offline` | both |  |
| `ai` | `--registry` | both |  |
| `ai` | `--server-command` | only C# |  |
| `ai` | `--to` | both |  |
| `ai` | `--user` | only new |  |
| `ai` | `--yes` | only C# | read by the C# frog's nested commands only |
| `api` |  | both |  |
| `api` | `--bytecode` | only new |  |
| `api` | `--dry-run` | only new |  |
| `api` | `--format` | only new |  |
| `api` | `--java-release` | only new |  |
| `api` | `--json` | both |  |
| `api` | `--lib` | only new |  |
| `api` | `--no-cache` | only new |  |
| `api` | `--no-fix` | only new |  |
| `api` | `--only` | only new |  |
| `api` | `--platform` | only new |  |
| `api` | `--registry` | only C# |  |
| `api` | `--replay-check` | only new |  |
| `api` | `--role` | only new |  |
| `api` | `--skip` | only new |  |
| `api` | `--surface` | only new |  |
| `api` | `--target` | only new |  |
| `api` | `--variant` | only new |  |
| `api` | `--warnings` | only new |  |
| `audit` |  | only new |  |
| `audit` | `--bytecode` | only new |  |
| `audit` | `--format` | only new |  |
| `audit` | `--java-release` | only new |  |
| `audit` | `--platform` | only new |  |
| `audit` | `--role` | only new |  |
| `audit` | `--strict` | only new |  |
| `audit` | `--surface` | only new |  |
| `audit` | `--target` | only new |  |
| `audit` | `--update` | only new |  |
| `audit` | `--variant` | only new |  |
| `bench` |  | only new |  |
| `bench` | `--entry` | only new |  |
| `bench` | `--exe` | only new |  |
| `bench` | `--gc` | only new |  |
| `bench` | `--json` | only new |  |
| `bench` | `--memory` | only new |  |
| `bench` | `--runs` | only new |  |
| `bench` | `--vs` | only new |  |
| `bench` | `--warmup` | only new |  |
| `bind` |  | both | has its own parser in each CLI. The native implementation handles a subset of C declarations |
| `bind` | `--check` | both |  |
| `bind` | `--clang` | both |  |
| `bind` | `--lang` | both |  |
| `bind` | `--lib` | both |  |
| `bind` | `--out` | both |  |
| `bind` | `--package` | both |  |
| `bind` | `--prefix` | both |  |
| `bind` | `--rules` | both |  |
| `brief` |  | only new |  |
| `brief` | `--lines` | only new |  |
| `build` |  | both |  |
| `build` | `--allow-capability` | both |  |
| `build` | `--allow-network-build` | only C# |  |
| `build` | `--allow-new` | both |  |
| `build` | `--allow-signer-change` | both |  |
| `build` | `--arg` | only new |  |
| `build` | `--budget` | only new |  |
| `build` | `--bytecode` | both |  |
| `build` | `--cargo` | only C# |  |
| `build` | `--cc` | both |  |
| `build` | `--ccmel` | both |  |
| `build` | `--chunks` | only new |  |
| `build` | `--clang` | only new |  |
| `build` | `--class` | both |  |
| `build` | `--compare` | only new |  |
| `build` | `--cxx` | only C# |  |
| `build` | `--dev` | both |  |
| `build` | `--direct-js` | only new |  |
| `build` | `--dry-run` | only new |  |
| `build` | `--embed-native` | only C# |  |
| `build` | `--engine` | both |  |
| `build` | `--entry` | both |  |
| `build` | `--for` | only new |  |
| `build` | `--format` | only new |  |
| `build` | `--from-source` | only C# |  |
| `build` | `--frozen` | only new |  |
| `build` | `--gc` | only new |  |
| `build` | `--gc-preallocate` | only new |  |
| `build` | `--gc-warning` | only new |  |
| `build` | `--hybrid` | only C# |  |
| `build` | `--hybrid-profile` | only C# |  |
| `build` | `--invoke` | only new |  |
| `build` | `--java` | both |  |
| `build` | `--java-package` | both |  |
| `build` | `--java-release` | both |  |
| `build` | `--join-sheets` | only new |  |
| `build` | `--keep-all` | only new |  |
| `build` | `--key` | only C# |  |
| `build` | `--lib` | both |  |
| `build` | `--llvm` | both |  |
| `build` | `--llvm-jit` | only C# |  |
| `build` | `--malloc` | both |  |
| `build` | `--mod` | only C# |  |
| `build` | `--name` | both |  |
| `build` | `--native` | both |  |
| `build` | `--no-cache` | only new |  |
| `build` | `--no-direct-js` | only new |  |
| `build` | `--no-fix` | only new |  |
| `build` | `--no-install` | only new |  |
| `build` | `--no-optimize` | only new |  |
| `build` | `--no-sign` | only C# |  |
| `build` | `--offline` | only new |  |
| `build` | `--only` | only new |  |
| `build` | `--output` | both |  |
| `build` | `--package` | only C# |  |
| `build` | `--page` | both |  |
| `build` | `--pgo-generate` | both |  |
| `build` | `--pgo-use` | both |  |
| `build` | `--platform` | only new |  |
| `build` | `--prebuilt` | only C# |  |
| `build` | `--print-native-files` | both |  |
| `build` | `--python` | both |  |
| `build` | `--python-package` | both |  |
| `build` | `--quiet` | only new |  |
| `build` | `--registry` | both |  |
| `build` | `--replay-check` | only new |  |
| `build` | `--report` | only new |  |
| `build` | `--role` | only new |  |
| `build` | `--runtime` | only new |  |
| `build` | `--shared` | both |  |
| `build` | `--skip` | only new |  |
| `build` | `--static` | both |  |
| `build` | `--strip` | both |  |
| `build` | `--surface` | only new |  |
| `build` | `--target` | both |  |
| `build` | `--trust` | only new |  |
| `build` | `--variant` | only new |  |
| `build` | `--verbose` | only new |  |
| `build` | `--vm` | only new |  |
| `build` | `--warnings` | only new |  |
| `build` | `--web` | only new |  |
| `build` | `--wheel-version` | both |  |
| `bundled` |  | both |  |
| `bundled` | `--json` | both |  |
| `bundled` | `--output` | both |  |
| `check` |  | both |  |
| `check` | `--allow-capability` | both |  |
| `check` | `--allow-network-build` | only C# |  |
| `check` | `--allow-new` | both |  |
| `check` | `--allow-signer-change` | both |  |
| `check` | `--bytecode` | only new |  |
| `check` | `--cargo` | only C# |  |
| `check` | `--cc` | only C# |  |
| `check` | `--ccmel` | only new |  |
| `check` | `--cxx` | only C# |  |
| `check` | `--dry-run` | only new |  |
| `check` | `--entry` | only new |  |
| `check` | `--format` | only new |  |
| `check` | `--from-source` | only C# |  |
| `check` | `--frozen` | only new |  |
| `check` | `--java-release` | only new |  |
| `check` | `--lib` | only new |  |
| `check` | `--llvm` | only new |  |
| `check` | `--native` | only new |  |
| `check` | `--no-cache` | only new |  |
| `check` | `--no-fix` | only new |  |
| `check` | `--no-install` | only new |  |
| `check` | `--offline` | only new |  |
| `check` | `--only` | only new |  |
| `check` | `--output` | only new |  |
| `check` | `--platform` | only new |  |
| `check` | `--prebuilt` | only C# |  |
| `check` | `--quiet` | only new |  |
| `check` | `--registry` | both |  |
| `check` | `--replay-check` | only new |  |
| `check` | `--role` | only new |  |
| `check` | `--skip` | only new |  |
| `check` | `--surface` | only new |  |
| `check` | `--target` | both |  |
| `check` | `--variant` | only new |  |
| `check` | `--verbose` | only new |  |
| `check` | `--warnings` | only new |  |
| `check` | `--watch` | only new |  |
| `config` |  | both |  |
| `config` | `= frog project` | both |  |
| `config` | `--advanced` | both |  |
| `config` | `--allow-new` | both |  |
| `config` | `--gui` | both |  |
| `config` | `--json` | both |  |
| `config` | `--registry` | both |  |
| `config` | `--root` | both |  |
| `debug` |  | both |  |
| `debug` | `--es` | only new |  |
| `debug` | `--no-es` | only new |  |
| `debug` | `--output` | only new |  |
| `debug` | `--rename-interface-variable` | only new |  |
| `debug` | `--revision` | only new |  |
| `debug` | `--target-env` | only new |  |
| `debug` | `--vulkan-semantics` | only new |  |
| `dew` |  | only new |  |
| `dew` | `--engine` | only new |  |
| `dew` | `--output` | only new |  |
| `dew` | `--slang` | only new |  |
| `dew` | `--target` | only new |  |
| `dew` | `--targets` | only new |  |
| `diagnose` |  | both |  |
| `diagnose` | `--allow-capability` | only C# |  |
| `diagnose` | `--allow-network-build` | only C# |  |
| `diagnose` | `--allow-new` | only C# |  |
| `diagnose` | `--allow-signer-change` | only C# |  |
| `diagnose` | `--arg` | only C# |  |
| `diagnose` | `--bytecode` | only C# |  |
| `diagnose` | `--cargo` | only C# |  |
| `diagnose` | `--cc` | only C# |  |
| `diagnose` | `--ccmel` | only C# |  |
| `diagnose` | `--cxx` | only C# |  |
| `diagnose` | `--dev` | only C# |  |
| `diagnose` | `--embed-native` | only C# |  |
| `diagnose` | `--engine` | only C# |  |
| `diagnose` | `--entry` | both |  |
| `diagnose` | `--from-source` | only C# |  |
| `diagnose` | `--hybrid` | only C# |  |
| `diagnose` | `--hybrid-profile` | only C# |  |
| `diagnose` | `--il` | only C# |  |
| `diagnose` | `--invoke` | both |  |
| `diagnose` | `--java-release` | only C# |  |
| `diagnose` | `--list` | only new |  |
| `diagnose` | `--llvm` | only C# |  |
| `diagnose` | `--llvm-jit` | only C# |  |
| `diagnose` | `--malloc` | only C# |  |
| `diagnose` | `--max-instructions` | only C# |  |
| `diagnose` | `--native` | both |  |
| `diagnose` | `--native-out` | only C# |  |
| `diagnose` | `--output` | both |  |
| `diagnose` | `--pgo-generate` | only C# |  |
| `diagnose` | `--pgo-use` | only C# |  |
| `diagnose` | `--port` | only C# |  |
| `diagnose` | `--prebuilt` | only C# |  |
| `diagnose` | `--profiler` | only new |  |
| `diagnose` | `--registry` | only C# |  |
| `diagnose` | `--seconds` | both |  |
| `diagnose` | `--slow-ms` | only new |  |
| `diagnose` | `--stack-depth` | both |  |
| `diagnose` | `--target` | only C# |  |
| `diagnose` | `--tracy` | only C# |  |
| `diagnose` | `--tracy-wait` | only C# |  |
| `diagnose` | `--vm` | both |  |
| `doc` |  | both |  |
| `doc` | `--all` | only new |  |
| `doc` | `--check` | only new |  |
| `doc` | `--declarations` | only new |  |
| `doc` | `--examples` | only new |  |
| `doc` | `--filter` | only new |  |
| `doc` | `--frogpkg` | only new |  |
| `doc` | `--json` | both |  |
| `doc` | `--language-bundle` | only new |  |
| `doc` | `--output` | both |  |
| `doc` | `--run-outputs` | only new |  |
| `doctor` |  | both |  |
| `doctor` | `--cc` | only new |  |
| `doctor` | `--clang` | only new |  |
| `doctor` | `--ides` | both |  |
| `doctor` | `--runtime` | only new |  |
| `doctor` | `--toolchain` | only new |  |
| `embed` |  | only new |  |
| `embed` | `--bytecode` | only new |  |
| `embed` | `--format` | only new |  |
| `embed` | `--java-release` | only new |  |
| `embed` | `--json` | only new |  |
| `embed` | `--moss-tokens` | only new |  |
| `embed` | `--no-cache` | only new |  |
| `embed` | `--output` | only new |  |
| `embed` | `--platform` | only new |  |
| `embed` | `--quiet` | only new |  |
| `embed` | `--release` | only new |  |
| `embed` | `--role` | only new |  |
| `embed` | `--surface` | only new |  |
| `embed` | `--target` | only new |  |
| `embed` | `--types` | only new |  |
| `embed` | `--types-out` | only new |  |
| `embed` | `--variant` | only new |  |
| `embed` | `--verbose` | only new |  |
| `example` |  | only new |  |
| `examples` |  | both |  |
| `examples` | `--json` | both |  |
| `examples` | `--output` | both |  |
| `examples` | `--pages` | only new |  |
| `examples` | `--target` | only new |  |
| `examples` | `--tiers` | both |  |
| `examples` | `--transcripts` | only new |  |
| `explain` |  | both |  |
| `explain` | `--json` | both |  |
| `export` |  | only new |  |
| `export` | `--format` | only new |  |
| `export` | `--list` | only new |  |
| `export` | `--name` | only new |  |
| `export` | `--output` | only new |  |
| `extension` |  | both |  |
| `extension` | `= frog ext` | both |  |
| `extension` | `--all` | only new |  |
| `extension` | `--check` | only C# |  |
| `extension` | `--expect-integrity` | both |  |
| `extension` | `--json` | both |  |
| `extension` | `--kind` | only new |  |
| `extension` | `--output` | both |  |
| `extension` | `--registry` | both |  |
| `extension` | `--trust-generator` | both |  |
| `extension` | `--yes` | both |  |
| `facts` |  | both |  |
| `facts` | `--json` | both |  |
| `facts` | `--no-packages` | both |  |
| `facts` | `--syntax-only` | both |  |
| `facts` | `--target` | both |  |
| `fix` |  | only new |  |
| `fix` | `--bytecode` | only new |  |
| `fix` | `--dry-run` | only new |  |
| `fix` | `--hook` | only new |  |
| `fix` | `--java-release` | only new |  |
| `fix` | `--list` | only new |  |
| `fix` | `--only` | only new |  |
| `fix` | `--platform` | only new |  |
| `fix` | `--report` | only new |  |
| `fix` | `--role` | only new |  |
| `fix` | `--rules` | only new |  |
| `fix` | `--skip` | only new |  |
| `fix` | `--surface` | only new |  |
| `fix` | `--target` | only new |  |
| `fix` | `--variant` | only new |  |
| `fmt` |  | both |  |
| `fmt` | `= frog format` | both |  |
| `help` |  | both |  |
| `info` |  | both |  |
| `info` | `= frog show` | both |  |
| `info` | `--allow-build` | only new |  |
| `info` | `--allow-capability` | only new |  |
| `info` | `--frozen` | only new |  |
| `info` | `--json` | both |  |
| `info` | `--offline` | only new |  |
| `info` | `--registry` | both |  |
| `init` |  | both |  |
| `init` | `--agent-files` | only new |  |
| `init` | `--lib` | both |  |
| `init` | `--no-agent-files` | only new |  |
| `init` | `--template` | both |  |
| `init` | `--ui` | only new |  |
| `install` |  | both |  |
| `install` | `= frog i` | both |  |
| `install` | `--all` | only new |  |
| `install` | `--allow-build` | only new |  |
| `install` | `--allow-capability` | both |  |
| `install` | `--allow-native-tool` | both |  |
| `install` | `--allow-network-build` | only C# |  |
| `install` | `--allow-new` | both |  |
| `install` | `--allow-signer-change` | both |  |
| `install` | `--as` | only new |  |
| `install` | `--cargo` | only C# |  |
| `install` | `--cc` | only C# |  |
| `install` | `--cxx` | only C# |  |
| `install` | `--expect-integrity` | both |  |
| `install` | `--from-source` | only C# |  |
| `install` | `--frozen` | both |  |
| `install` | `--gui` | both |  |
| `install` | `--json` | both |  |
| `install` | `--kind` | only new |  |
| `install` | `--offline` | both |  |
| `install` | `--output` | only new |  |
| `install` | `--prebuilt` | only C# |  |
| `install` | `--registry` | both |  |
| `install` | `--root` | only C# |  |
| `install` | `--trust-generator` | both |  |
| `install` | `--yes` | both |  |
| `java` |  | both |  |
| `java` | `--force` | both |  |
| `java` | `--output` | both |  |
| `key` |  | both |  |
| `key` | `--key` | both |  |
| `key` | `--label` | both |  |
| `key` | `--registry` | both |  |
| `key` | `--token` | only new |  |
| `list` |  | both |  |
| `list` | `= frog ls` | both |  |
| `list` | `--allow-build` | only new |  |
| `list` | `--allow-capability` | only new |  |
| `list` | `--frozen` | only new |  |
| `list` | `--offline` | only new |  |
| `login` |  | both |  |
| `login` | `--registry` | both |  |
| `login` | `--token` | only new |  |
| `logout` |  | both |  |
| `logout` | `--registry` | both |  |
| `logout` | `--token` | only new |  |
| `lower` |  | both |  |
| `lower` | `--bytecode` | only new |  |
| `lower` | `--format` | only new |  |
| `lower` | `--java-release` | only new |  |
| `lower` | `--map` | both |  |
| `lower` | `--platform` | only new |  |
| `lower` | `--role` | only new |  |
| `lower` | `--surface` | only new |  |
| `lower` | `--target` | only new |  |
| `lower` | `--variant` | only new |  |
| `lsp` |  | only new |  |
| `lsp` | `--verbose` | only new |  |
| `mcp` |  | both |  |
| `mcp` | `--allow-native` | only C# |  |
| `migrate` |  | both |  |
| `migrate` | `--allow-build` | only new |  |
| `migrate` | `--allow-capability` | both |  |
| `migrate` | `--allow-native-tool` | both |  |
| `migrate` | `--allow-network-build` | only C# |  |
| `migrate` | `--allow-new` | both |  |
| `migrate` | `--allow-signer-change` | both |  |
| `migrate` | `--as` | only new |  |
| `migrate` | `--bytecode` | only new |  |
| `migrate` | `--cargo` | only C# |  |
| `migrate` | `--cc` | only C# |  |
| `migrate` | `--check` | both |  |
| `migrate` | `--cxx` | only C# |  |
| `migrate` | `--from-source` | only C# |  |
| `migrate` | `--frozen` | both |  |
| `migrate` | `--java-release` | only new |  |
| `migrate` | `--list` | only new |  |
| `migrate` | `--no-install` | both |  |
| `migrate` | `--offline` | both |  |
| `migrate` | `--owner` | both |  |
| `migrate` | `--platform` | only new |  |
| `migrate` | `--prebuilt` | only C# |  |
| `migrate` | `--recursive` | both |  |
| `migrate` | `--registry` | both |  |
| `migrate` | `--role` | only new |  |
| `migrate` | `--surface` | only new |  |
| `migrate` | `--target` | only new |  |
| `migrate` | `--to` | only new |  |
| `migrate` | `--variant` | only new |  |
| `migrate` | `--yes` | only new |  |
| `new` |  | both |  |
| `new` | `--agent-files` | only new |  |
| `new` | `--allow-new` | both |  |
| `new` | `--base-dir` | both |  |
| `new` | `--catalog` | both |  |
| `new` | `--dep` | both |  |
| `new` | `--description` | both |  |
| `new` | `--extension` | both |  |
| `new` | `--forbid` | both |  |
| `new` | `--from-json` | both |  |
| `new` | `--gui` | both |  |
| `new` | `--json` | both |  |
| `new` | `--kind` | both |  |
| `new` | `--lib` | both |  |
| `new` | `--license` | both |  |
| `new` | `--no-agent-files` | only new |  |
| `new` | `--no-open` | both |  |
| `new` | `--no-ui` | both |  |
| `new` | `--open` | both |  |
| `new` | `--platforms` | both |  |
| `new` | `--registry` | both |  |
| `new` | `--root` | only C# | read by the C# frog's nested commands only |
| `new` | `--targets` | both |  |
| `new` | `--template` | both |  |
| `new` | `--trust-generator` | both |  |
| `new` | `--trusted-form` | both |  |
| `new` | `--ui` | both |  |
| `new` | `--vm` | only C# | how the C# frog runs an extension's generator |
| `new` | `--wizard` | both |  |
| `new` | `--yes` | only C# | trusts an extension's generator |
| `profiler` |  | only new |  |
| `profiler` | `--allow-capability` | only new |  |
| `publish` |  | both |  |
| `publish` | `--dry-run` | both |  |
| `publish` | `--key` | both |  |
| `publish` | `--label` | only new |  |
| `publish` | `--no-sign` | both |  |
| `publish` | `--no-source` | only C# |  |
| `publish` | `--registry` | both |  |
| `publish` | `--token` | only new |  |
| `python` |  | both |  |
| `python` | `--force` | both |  |
| `python` | `--output` | both |  |
| `registry` |  | both |  |
| `registry` | `--host` | both |  |
| `registry` | `--packages` | both |  |
| `registry` | `--port` | both |  |
| `registry` | `--private` | only new |  |
| `registry` | `--read-token` | both |  |
| `registry` | `--root` | both |  |
| `registry` | `--scope` | both |  |
| `registry` | `--token` | both |  |
| `remove` |  | both |  |
| `remove` | `= frog rm` | both |  |
| `remove` | `--allow-build` | only new |  |
| `remove` | `--allow-capability` | both |  |
| `remove` | `--allow-native-tool` | both |  |
| `remove` | `--allow-network-build` | only C# |  |
| `remove` | `--allow-new` | both |  |
| `remove` | `--allow-signer-change` | both |  |
| `remove` | `--as` | only new |  |
| `remove` | `--cargo` | only C# |  |
| `remove` | `--cc` | only C# |  |
| `remove` | `--cxx` | only C# |  |
| `remove` | `--from-source` | only C# |  |
| `remove` | `--frozen` | both |  |
| `remove` | `--offline` | both |  |
| `remove` | `--prebuilt` | only C# |  |
| `remove` | `--registry` | both |  |
| `remove` | `--yes` | only new |  |
| `run` |  | both |  |
| `run` | `--allow-capability` | both |  |
| `run` | `--allow-network-build` | only C# |  |
| `run` | `--allow-new` | both |  |
| `run` | `--allow-signer-change` | both |  |
| `run` | `--arg` | both |  |
| `run` | `--budget` | only new |  |
| `run` | `--bytecode` | both |  |
| `run` | `--cargo` | only C# |  |
| `run` | `--cc` | both |  |
| `run` | `--ccmel` | both |  |
| `run` | `--chunks` | only new |  |
| `run` | `--clang` | only new |  |
| `run` | `--compare` | only new |  |
| `run` | `--cxx` | only C# |  |
| `run` | `--dev` | both |  |
| `run` | `--direct-js` | only new |  |
| `run` | `--dry-run` | only new |  |
| `run` | `--embed-native` | only C# |  |
| `run` | `--engine` | both |  |
| `run` | `--entry` | both |  |
| `run` | `--fletvm` | only new |  |
| `run` | `--format` | only new |  |
| `run` | `--from-source` | only C# |  |
| `run` | `--frozen` | only new |  |
| `run` | `--gc` | only new |  |
| `run` | `--gc-preallocate` | only new |  |
| `run` | `--gc-warning` | only new |  |
| `run` | `--hybrid` | only C# |  |
| `run` | `--hybrid-profile` | only C# |  |
| `run` | `--il` | only C# |  |
| `run` | `--invoke` | both |  |
| `run` | `--java-release` | both |  |
| `run` | `--join-sheets` | only new |  |
| `run` | `--keep-all` | only new |  |
| `run` | `--lib` | only new |  |
| `run` | `--llvm` | both |  |
| `run` | `--llvm-jit` | only C# |  |
| `run` | `--malloc` | both |  |
| `run` | `--max-instructions` | both |  |
| `run` | `--name` | only new |  |
| `run` | `--native` | both |  |
| `run` | `--native-out` | both |  |
| `run` | `--no-cache` | only new |  |
| `run` | `--no-direct-js` | only new |  |
| `run` | `--no-fix` | only new |  |
| `run` | `--no-install` | only new |  |
| `run` | `--no-optimize` | only new |  |
| `run` | `--offline` | only new |  |
| `run` | `--only` | only new |  |
| `run` | `--output` | both |  |
| `run` | `--pgo-generate` | both |  |
| `run` | `--pgo-use` | both |  |
| `run` | `--platform` | only new |  |
| `run` | `--port` | both |  |
| `run` | `--prebuilt` | only C# |  |
| `run` | `--quiet` | only new |  |
| `run` | `--registry` | both |  |
| `run` | `--release` | only new |  |
| `run` | `--replay-check` | only new |  |
| `run` | `--report` | only new |  |
| `run` | `--role` | only new |  |
| `run` | `--runtime` | only new |  |
| `run` | `--seconds` | only C# |  |
| `run` | `--shared` | only new |  |
| `run` | `--skip` | only new |  |
| `run` | `--stack-depth` | only C# |  |
| `run` | `--static` | only new |  |
| `run` | `--surface` | only new |  |
| `run` | `--target` | both |  |
| `run` | `--tracy` | only C# |  |
| `run` | `--tracy-wait` | only C# |  |
| `run` | `--trust` | only new |  |
| `run` | `--variant` | only new |  |
| `run` | `--verbose` | only new |  |
| `run` | `--vm` | both |  |
| `run` | `--warnings` | only new |  |
| `search` |  | both |  |
| `search` | `--all` | both |  |
| `search` | `--foreign` | only new |  |
| `search` | `--json` | both |  |
| `search` | `--kind` | both |  |
| `search` | `--registry` | both |  |
| `setup` |  | both |  |
| `setup` | `--allow-new` | only C# |  |
| `setup` | `--allow-signer-change` | only C# |  |
| `setup` | `--force` | both |  |
| `setup` | `--from` | only C# |  |
| `setup` | `--no-pond` | only C# |  |
| `setup` | `--only` | both |  |
| `setup` | `--registry` | only C# |  |
| `setup` | `--yes` | both |  |
| `showcase` |  | both |  |
| `showcase` | `--showcase-frames` | both |  |
| `test` |  | both |  |
| `test` | `--allow-capability` | both |  |
| `test` | `--allow-network-build` | only C# |  |
| `test` | `--allow-new` | only C# |  |
| `test` | `--allow-signer-change` | only C# |  |
| `test` | `--bytecode` | only new |  |
| `test` | `--cargo` | only C# |  |
| `test` | `--cc` | both |  |
| `test` | `--clang` | only new |  |
| `test` | `--contracts` | only new |  |
| `test` | `--cxx` | only C# |  |
| `test` | `--dry-run` | only new |  |
| `test` | `--filter` | only new |  |
| `test` | `--format` | only new |  |
| `test` | `--from-source` | only C# |  |
| `test` | `--java-release` | only new |  |
| `test` | `--lib` | only new |  |
| `test` | `--max-instructions` | both |  |
| `test` | `--max-seconds` | only new |  |
| `test` | `--native` | only new |  |
| `test` | `--no-cache` | only new |  |
| `test` | `--no-fix` | only new |  |
| `test` | `--no-install` | only new |  |
| `test` | `--only` | only new |  |
| `test` | `--platform` | only new |  |
| `test` | `--prebuilt` | only C# |  |
| `test` | `--registry` | only C# |  |
| `test` | `--replay-check` | only new |  |
| `test` | `--role` | only new |  |
| `test` | `--runs` | only new |  |
| `test` | `--runtime` | only new |  |
| `test` | `--seed` | only new |  |
| `test` | `--skip` | only new |  |
| `test` | `--surface` | only new |  |
| `test` | `--target` | only new |  |
| `test` | `--variant` | only new |  |
| `test` | `--verbose` | only new |  |
| `test` | `--warnings` | only new |  |
| `tier` |  | both |  |
| `tier` | `--cc` | both |  |
| `tier` | `--json` | both |  |
| `tier` | `--output` | both |  |
| `tier` | `--serve` | both |  |
| `tool` |  | both |  |
| `tool` | `= frog tools` | both |  |
| `tool` | `--all` | both |  |
| `tool` | `--allow-capability` | both |  |
| `tool` | `--allow-native-tool` | both |  |
| `tool` | `--allow-network-build` | only C# |  |
| `tool` | `--allow-new` | both |  |
| `tool` | `--allow-signer-change` | both |  |
| `tool` | `--as` | both |  |
| `tool` | `--cargo` | only C# |  |
| `tool` | `--cc` | only C# |  |
| `tool` | `--cxx` | only C# |  |
| `tool` | `--from-source` | only C# |  |
| `tool` | `--frozen` | both |  |
| `tool` | `--json` | both |  |
| `tool` | `--offline` | only new |  |
| `tool` | `--prebuilt` | only C# |  |
| `tool` | `--prune` | both |  |
| `tool` | `--registry` | both |  |
| `tool` | `--shim` | both |  |
| `tool` | `--yes` | both |  |
| `trace` |  | both |  |
| `trace` | `--list` | both |  |
| `translate` |  | only new |  |
| `translate` | `--format` | only new |  |
| `translate` | `--from` | only new |  |
| `translate` | `--map` | only new |  |
| `translate` | `--to` | only new |  |
| `update` |  | both |  |
| `update` | `= frog up` | both |  |
| `update` | `--allow-build` | only new |  |
| `update` | `--allow-capability` | both |  |
| `update` | `--allow-native-tool` | both |  |
| `update` | `--allow-network-build` | only C# |  |
| `update` | `--allow-new` | both |  |
| `update` | `--allow-signer-change` | both |  |
| `update` | `--as` | only new |  |
| `update` | `--cargo` | only C# |  |
| `update` | `--cc` | only C# |  |
| `update` | `--cxx` | only C# |  |
| `update` | `--force` | only C# |  |
| `update` | `--from` | only C# |  |
| `update` | `--from-source` | only C# |  |
| `update` | `--frozen` | both |  |
| `update` | `--offline` | both |  |
| `update` | `--prebuilt` | only C# |  |
| `update` | `--registry` | both |  |
| `update` | `--self` | both |  |
| `update` | `--yes` | both |  |
| `version` |  | only new | the C# frog has `frog --version` alone |
| `x` |  | both |  |
| `x` | `--allow-native-tool` | only C# |  |
| `x` | `--frozen` | only C# |  |
| `x` | `--list` | both |  |
| `x` | `--registry` | only C# |  |
| `yank` |  | both |  |
| `yank` | `--registry` | both |  |
| `yank` | `--token` | only new |  |
| `yank` | `--undo` | both |  |
