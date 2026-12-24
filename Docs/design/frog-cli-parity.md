# The commands and options of the two frogs

Written by `Tools/FrogCliSelfHost/tests/parity/commands.py --write` from the sources of the C# frog (`Tools/FrogCli`) and of
the frog written in Froglet (`Tools/FrogCliSelfHost/src/Cli`): do not edit it. An option is listed under a command when the
code of the command reads it. The notes come from `commands.tsv` beside the script.

| | both | only C# | only new |
|---|---|---|---|
| commands | 29 | 16 | 7 |
| options | 107 | 248 | 165 |

The new frog's command line takes every option of the C# frog's (`CommandNames.flet`). Where a command of this frog does
nothing with one that changes what the C# frog's does, it refuses it (`unportedOptions`).

| Command | Option | Where | Note |
|---|---|---|---|
| (every command) | `--help` | both |  |
| (every command) | `--moss-classes` | only C# |  |
| (every command) | `--no-color` | both |  |
| (every command) | `--page-reset` | only C# |  |
| (every command) | `--plain` | both |  |
| (every command) | `--version` | both |  |
| `add` |  | both |  |
| `add` | `--allow-build` | only new |  |
| `add` | `--allow-capability` | only C# |  |
| `add` | `--allow-native-tool` | only C# |  |
| `add` | `--allow-network-build` | only C# |  |
| `add` | `--allow-new` | only C# |  |
| `add` | `--allow-signer-change` | only C# |  |
| `add` | `--cargo` | only C# |  |
| `add` | `--cc` | only C# |  |
| `add` | `--cxx` | only C# |  |
| `add` | `--features` | only new |  |
| `add` | `--from-source` | only C# |  |
| `add` | `--frozen` | only C# |  |
| `add` | `--no-syntax` | only C# |  |
| `add` | `--offline` | both |  |
| `add` | `--prebuilt` | only C# |  |
| `add` | `--registry` | only C# |  |
| `add` | `--syntax` | only C# |  |
| `ai` |  | both |  |
| `ai` | `--accept` | both |  |
| `ai` | `--accept-findings` | both |  |
| `ai` | `--allow-new` | only C# | of `frog ai enable`, for a registry over HTTP: this frog reaches none |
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
| `api` | `--registry` | only C# |  |
| `api` | `--replay-check` | only new |  |
| `api` | `--skip` | only new |  |
| `api` | `--surface` | only new |  |
| `api` | `--target` | only new |  |
| `api` | `--warnings` | only new |  |
| `audit` |  | only new |  |
| `audit` | `--bytecode` | only new |  |
| `audit` | `--format` | only new |  |
| `audit` | `--java-release` | only new |  |
| `audit` | `--strict` | only new |  |
| `audit` | `--surface` | only new |  |
| `audit` | `--target` | only new |  |
| `audit` | `--update` | only new |  |
| `bind` |  | only C# | reads its own command line; its library is Froglet.Packages.Native/Bind |
| `bind` | `--check` | only C# |  |
| `bind` | `--clang` | only C# |  |
| `bind` | `--lang` | only C# |  |
| `bind` | `--lib` | only C# |  |
| `bind` | `--out` | only C# |  |
| `bind` | `--package` | only C# |  |
| `bind` | `--prefix` | only C# |  |
| `bind` | `--rules` | only C# |  |
| `brief` |  | only new |  |
| `brief` | `--lines` | only new |  |
| `build` |  | both |  |
| `build` | `--allow-capability` | both |  |
| `build` | `--allow-network-build` | only C# |  |
| `build` | `--allow-new` | only C# |  |
| `build` | `--allow-signer-change` | only C# |  |
| `build` | `--arg` | only new |  |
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
| `build` | `--dry-run` | only new |  |
| `build` | `--embed-native` | only C# |  |
| `build` | `--engine` | both |  |
| `build` | `--entry` | both |  |
| `build` | `--for` | only new |  |
| `build` | `--format` | only new |  |
| `build` | `--from-source` | only C# |  |
| `build` | `--hybrid` | only C# |  |
| `build` | `--hybrid-profile` | only C# |  |
| `build` | `--invoke` | only new |  |
| `build` | `--java` | both |  |
| `build` | `--java-package` | both |  |
| `build` | `--java-release` | both |  |
| `build` | `--keep-all` | only new |  |
| `build` | `--key` | only C# |  |
| `build` | `--lib` | both |  |
| `build` | `--llvm` | both |  |
| `build` | `--llvm-jit` | only C# |  |
| `build` | `--malloc` | only C# |  |
| `build` | `--mod` | only C# |  |
| `build` | `--name` | both |  |
| `build` | `--native` | both |  |
| `build` | `--no-cache` | only new |  |
| `build` | `--no-fix` | only new |  |
| `build` | `--no-sign` | only C# |  |
| `build` | `--only` | only new |  |
| `build` | `--output` | both |  |
| `build` | `--package` | only C# |  |
| `build` | `--page` | both |  |
| `build` | `--pgo-generate` | only C# |  |
| `build` | `--pgo-use` | only C# |  |
| `build` | `--prebuilt` | only C# |  |
| `build` | `--print-native-files` | only C# |  |
| `build` | `--python` | both |  |
| `build` | `--python-package` | only C# |  |
| `build` | `--quiet` | only new |  |
| `build` | `--registry` | only C# |  |
| `build` | `--replay-check` | only new |  |
| `build` | `--runtime` | only new |  |
| `build` | `--shared` | both |  |
| `build` | `--skip` | only new |  |
| `build` | `--static` | both |  |
| `build` | `--strip` | only C# |  |
| `build` | `--surface` | only new |  |
| `build` | `--target` | both |  |
| `build` | `--verbose` | only new |  |
| `build` | `--warnings` | only new |  |
| `build` | `--wheel-version` | only C# |  |
| `bundled` |  | both |  |
| `bundled` | `--json` | both |  |
| `bundled` | `--output` | both |  |
| `check` |  | both |  |
| `check` | `--allow-capability` | both |  |
| `check` | `--allow-network-build` | only C# |  |
| `check` | `--allow-new` | only C# |  |
| `check` | `--allow-signer-change` | only C# |  |
| `check` | `--bytecode` | only new |  |
| `check` | `--cargo` | only C# |  |
| `check` | `--cc` | only C# |  |
| `check` | `--ccmel` | only new |  |
| `check` | `--cxx` | only C# |  |
| `check` | `--dry-run` | only new |  |
| `check` | `--entry` | only new |  |
| `check` | `--format` | only new |  |
| `check` | `--from-source` | only C# |  |
| `check` | `--java-release` | only new |  |
| `check` | `--lib` | only new |  |
| `check` | `--llvm` | only new |  |
| `check` | `--native` | only new |  |
| `check` | `--no-cache` | only new |  |
| `check` | `--no-fix` | only new |  |
| `check` | `--only` | only new |  |
| `check` | `--output` | only new |  |
| `check` | `--prebuilt` | only C# |  |
| `check` | `--quiet` | only new |  |
| `check` | `--registry` | only C# |  |
| `check` | `--replay-check` | only new |  |
| `check` | `--skip` | only new |  |
| `check` | `--surface` | only new |  |
| `check` | `--target` | both |  |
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
| `diagnose` | `--bytecode` | only C# |  |
| `diagnose` | `--cargo` | only C# |  |
| `diagnose` | `--cc` | both |  |
| `diagnose` | `--clang` | only new |  |
| `diagnose` | `--cxx` | only C# |  |
| `diagnose` | `--dev` | only C# |  |
| `diagnose` | `--embed-native` | only C# |  |
| `diagnose` | `--engine` | only C# |  |
| `diagnose` | `--entry` | only C# |  |
| `diagnose` | `--from-source` | only C# |  |
| `diagnose` | `--hybrid` | only C# |  |
| `diagnose` | `--hybrid-profile` | only C# |  |
| `diagnose` | `--il` | only C# |  |
| `diagnose` | `--invoke` | only C# |  |
| `diagnose` | `--java-release` | only C# |  |
| `diagnose` | `--llvm` | only C# |  |
| `diagnose` | `--llvm-jit` | only C# |  |
| `diagnose` | `--malloc` | only C# |  |
| `diagnose` | `--max-instructions` | only C# |  |
| `diagnose` | `--native-out` | only C# |  |
| `diagnose` | `--output` | only C# |  |
| `diagnose` | `--pgo-generate` | only C# |  |
| `diagnose` | `--pgo-use` | only C# |  |
| `diagnose` | `--port` | only C# |  |
| `diagnose` | `--prebuilt` | only C# |  |
| `diagnose` | `--registry` | only C# |  |
| `diagnose` | `--runtime` | only new |  |
| `diagnose` | `--seconds` | only C# |  |
| `diagnose` | `--stack-depth` | only C# |  |
| `diagnose` | `--tracy-wait` | only C# |  |
| `diagnose` | `--vm` | only C# |  |
| `doc` |  | both |  |
| `doc` | `--all` | only new |  |
| `doc` | `--json` | both |  |
| `doc` | `--output` | both |  |
| `doctor` |  | both |  |
| `doctor` | `--cc` | only new |  |
| `doctor` | `--clang` | only new |  |
| `doctor` | `--ides` | both |  |
| `doctor` | `--runtime` | only new |  |
| `example` |  | only new |  |
| `examples` |  | both |  |
| `examples` | `--json` | both |  |
| `examples` | `--output` | both |  |
| `examples` | `--tiers` | both |  |
| `explain` |  | both |  |
| `explain` | `--json` | both |  |
| `extension` |  | only C# |  |
| `extension` | `--check` | only C# |  |
| `extension` | `--expect-integrity` | only C# |  |
| `extension` | `--json` | only C# |  |
| `extension` | `--output` | only C# |  |
| `extension` | `--registry` | only C# |  |
| `extension` | `--trust-generator` | only C# |  |
| `extension` | `--yes` | only C# |  |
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
| `fix` | `--report` | only new |  |
| `fix` | `--rules` | only new |  |
| `fix` | `--skip` | only new |  |
| `fix` | `--surface` | only new |  |
| `fix` | `--target` | only new |  |
| `fmt` |  | only C# |  |
| `help` |  | both |  |
| `info` |  | both |  |
| `info` | `= frog show` | both |  |
| `info` | `--allow-build` | only new |  |
| `info` | `--allow-capability` | only new |  |
| `info` | `--frozen` | only new |  |
| `info` | `--json` | both |  |
| `info` | `--offline` | only new |  |
| `info` | `--registry` | only C# |  |
| `init` |  | both |  |
| `init` | `--lib` | both |  |
| `init` | `--no-agent-files` | only new |  |
| `init` | `--template` | both |  |
| `init` | `--ui` | only new |  |
| `install` |  | both |  |
| `install` | `= frog i` | both |  |
| `install` | `--allow-build` | only new |  |
| `install` | `--allow-capability` | both |  |
| `install` | `--allow-native-tool` | only C# |  |
| `install` | `--allow-network-build` | only C# |  |
| `install` | `--allow-new` | only C# |  |
| `install` | `--allow-signer-change` | only C# |  |
| `install` | `--cargo` | only C# |  |
| `install` | `--cc` | only C# |  |
| `install` | `--cxx` | only C# |  |
| `install` | `--expect-integrity` | only C# |  |
| `install` | `--from-source` | only C# |  |
| `install` | `--frozen` | both |  |
| `install` | `--gui` | only C# |  |
| `install` | `--json` | only C# |  |
| `install` | `--offline` | both |  |
| `install` | `--prebuilt` | only C# |  |
| `install` | `--registry` | only C# |  |
| `install` | `--root` | only C# |  |
| `install` | `--trust-generator` | only C# |  |
| `install` | `--yes` | only C# |  |
| `java` |  | only C# |  |
| `java` | `--force` | only C# |  |
| `java` | `--output` | only C# |  |
| `key` |  | only C# |  |
| `key` | `--key` | only C# |  |
| `key` | `--label` | only C# |  |
| `key` | `--registry` | only C# |  |
| `list` |  | both |  |
| `list` | `= frog ls` | both |  |
| `list` | `--allow-build` | only new |  |
| `list` | `--allow-capability` | only new |  |
| `list` | `--frozen` | only new |  |
| `list` | `--offline` | only new |  |
| `login` |  | only C# |  |
| `login` | `--registry` | only C# |  |
| `logout` |  | only C# |  |
| `logout` | `--registry` | only C# |  |
| `lower` |  | both |  |
| `lower` | `--bytecode` | only new |  |
| `lower` | `--format` | only new |  |
| `lower` | `--java-release` | only new |  |
| `lower` | `--map` | both |  |
| `lower` | `--surface` | only new |  |
| `lower` | `--target` | only new |  |
| `lsp` |  | only new |  |
| `lsp` | `--verbose` | only new |  |
| `mcp` |  | both |  |
| `mcp` | `--allow-native` | only C# |  |
| `migrate` |  | both |  |
| `migrate` | `--allow-capability` | only C# |  |
| `migrate` | `--allow-native-tool` | only C# |  |
| `migrate` | `--allow-network-build` | only C# |  |
| `migrate` | `--allow-new` | only C# |  |
| `migrate` | `--allow-signer-change` | only C# |  |
| `migrate` | `--bytecode` | only new |  |
| `migrate` | `--cargo` | only C# |  |
| `migrate` | `--cc` | only C# |  |
| `migrate` | `--check` | both |  |
| `migrate` | `--cxx` | only C# |  |
| `migrate` | `--from-source` | only C# |  |
| `migrate` | `--frozen` | only C# |  |
| `migrate` | `--java-release` | only new |  |
| `migrate` | `--list` | only new |  |
| `migrate` | `--no-install` | only C# |  |
| `migrate` | `--offline` | only C# |  |
| `migrate` | `--owner` | only C# |  |
| `migrate` | `--prebuilt` | only C# |  |
| `migrate` | `--recursive` | only C# |  |
| `migrate` | `--registry` | only C# |  |
| `migrate` | `--surface` | only new |  |
| `migrate` | `--target` | only new |  |
| `migrate` | `--to` | only new |  |
| `new` |  | both |  |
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
| `publish` |  | only C# |  |
| `publish` | `--dry-run` | only C# |  |
| `publish` | `--key` | only C# |  |
| `publish` | `--no-sign` | only C# |  |
| `publish` | `--no-source` | only C# |  |
| `publish` | `--registry` | only C# |  |
| `python` |  | only C# |  |
| `python` | `--force` | only C# |  |
| `python` | `--output` | only C# |  |
| `registry` |  | only C# |  |
| `registry` | `--host` | only C# |  |
| `registry` | `--packages` | only C# |  |
| `registry` | `--port` | only C# |  |
| `registry` | `--read-token` | only C# |  |
| `registry` | `--root` | only C# |  |
| `registry` | `--scope` | only C# |  |
| `registry` | `--token` | only C# |  |
| `remove` |  | both |  |
| `remove` | `= frog rm` | both |  |
| `remove` | `--allow-build` | only new |  |
| `remove` | `--allow-capability` | both |  |
| `remove` | `--allow-native-tool` | only C# |  |
| `remove` | `--allow-network-build` | only C# |  |
| `remove` | `--allow-new` | only C# |  |
| `remove` | `--allow-signer-change` | only C# |  |
| `remove` | `--cargo` | only C# |  |
| `remove` | `--cc` | only C# |  |
| `remove` | `--cxx` | only C# |  |
| `remove` | `--from-source` | only C# |  |
| `remove` | `--frozen` | only C# |  |
| `remove` | `--offline` | both |  |
| `remove` | `--prebuilt` | only C# |  |
| `remove` | `--registry` | only C# |  |
| `run` |  | both |  |
| `run` | `--allow-capability` | both |  |
| `run` | `--allow-network-build` | only C# |  |
| `run` | `--allow-new` | only C# |  |
| `run` | `--allow-signer-change` | only C# |  |
| `run` | `--arg` | only new |  |
| `run` | `--bytecode` | both |  |
| `run` | `--cargo` | only C# |  |
| `run` | `--cc` | both |  |
| `run` | `--ccmel` | only new |  |
| `run` | `--chunks` | only new |  |
| `run` | `--clang` | only new |  |
| `run` | `--compare` | only new |  |
| `run` | `--cxx` | only C# |  |
| `run` | `--dev` | both |  |
| `run` | `--dry-run` | only new |  |
| `run` | `--embed-native` | only C# |  |
| `run` | `--engine` | both |  |
| `run` | `--entry` | both |  |
| `run` | `--fletvm` | only new |  |
| `run` | `--format` | only new |  |
| `run` | `--from-source` | only C# |  |
| `run` | `--hybrid` | only C# |  |
| `run` | `--hybrid-profile` | only C# |  |
| `run` | `--invoke` | both |  |
| `run` | `--java-release` | both |  |
| `run` | `--keep-all` | only new |  |
| `run` | `--lib` | only new |  |
| `run` | `--llvm` | both |  |
| `run` | `--llvm-jit` | only C# |  |
| `run` | `--malloc` | only C# |  |
| `run` | `--max-instructions` | both |  |
| `run` | `--name` | only new |  |
| `run` | `--native` | only new |  |
| `run` | `--native-out` | both |  |
| `run` | `--no-cache` | only new |  |
| `run` | `--no-fix` | only new |  |
| `run` | `--only` | only new |  |
| `run` | `--output` | both |  |
| `run` | `--pgo-generate` | only C# |  |
| `run` | `--pgo-use` | only C# |  |
| `run` | `--port` | both |  |
| `run` | `--prebuilt` | only C# |  |
| `run` | `--quiet` | only new |  |
| `run` | `--registry` | only C# |  |
| `run` | `--release` | only new |  |
| `run` | `--replay-check` | only new |  |
| `run` | `--runtime` | only new |  |
| `run` | `--seconds` | only C# |  |
| `run` | `--shared` | only new |  |
| `run` | `--skip` | only new |  |
| `run` | `--stack-depth` | only C# |  |
| `run` | `--static` | only new |  |
| `run` | `--surface` | only new |  |
| `run` | `--target` | only new |  |
| `run` | `--tracy-wait` | only C# |  |
| `run` | `--verbose` | only new |  |
| `run` | `--warnings` | only new |  |
| `search` |  | both |  |
| `search` | `--all` | only C# |  |
| `search` | `--json` | only C# |  |
| `search` | `--kind` | only C# |  |
| `search` | `--registry` | only C# |  |
| `setup` |  | only C# |  |
| `setup` | `--allow-new` | only C# |  |
| `setup` | `--allow-signer-change` | only C# |  |
| `setup` | `--force` | only C# |  |
| `setup` | `--from` | only C# |  |
| `setup` | `--no-pond` | only C# |  |
| `setup` | `--only` | only C# |  |
| `setup` | `--registry` | only C# |  |
| `setup` | `--yes` | only C# |  |
| `showcase` |  | only C# |  |
| `showcase` | `--showcase-frames` | only C# |  |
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
| `test` | `--no-cache` | only new |  |
| `test` | `--no-fix` | only new |  |
| `test` | `--only` | only new |  |
| `test` | `--prebuilt` | only C# |  |
| `test` | `--registry` | only C# |  |
| `test` | `--replay-check` | only new |  |
| `test` | `--runs` | only new |  |
| `test` | `--runtime` | only new |  |
| `test` | `--seed` | only new |  |
| `test` | `--skip` | only new |  |
| `test` | `--surface` | only new |  |
| `test` | `--target` | only new |  |
| `test` | `--verbose` | only new |  |
| `test` | `--warnings` | only new |  |
| `tier` |  | only C# |  |
| `tier` | `--cc` | only C# |  |
| `tier` | `--json` | only C# |  |
| `tier` | `--output` | only C# |  |
| `tier` | `--serve` | only C# |  |
| `tool` |  | only C# |  |
| `tool` | `--all` | only C# |  |
| `tool` | `--allow-capability` | only C# |  |
| `tool` | `--allow-native-tool` | only C# |  |
| `tool` | `--allow-network-build` | only C# |  |
| `tool` | `--allow-new` | only C# |  |
| `tool` | `--allow-signer-change` | only C# |  |
| `tool` | `--as` | only C# |  |
| `tool` | `--cargo` | only C# |  |
| `tool` | `--cc` | only C# |  |
| `tool` | `--cxx` | only C# |  |
| `tool` | `--from-source` | only C# |  |
| `tool` | `--frozen` | only C# |  |
| `tool` | `--json` | only C# |  |
| `tool` | `--prebuilt` | only C# |  |
| `tool` | `--prune` | only C# |  |
| `tool` | `--registry` | only C# |  |
| `tool` | `--shim` | only C# |  |
| `tool` | `--yes` | only C# |  |
| `trace` |  | both |  |
| `trace` | `--list` | both |  |
| `update` |  | both |  |
| `update` | `= frog up` | both |  |
| `update` | `--allow-build` | only new |  |
| `update` | `--allow-capability` | only C# |  |
| `update` | `--allow-native-tool` | only C# |  |
| `update` | `--allow-network-build` | only C# |  |
| `update` | `--allow-new` | only C# |  |
| `update` | `--allow-signer-change` | only C# |  |
| `update` | `--cargo` | only C# |  |
| `update` | `--cc` | only C# |  |
| `update` | `--cxx` | only C# |  |
| `update` | `--force` | only C# |  |
| `update` | `--from` | only C# |  |
| `update` | `--from-source` | only C# |  |
| `update` | `--frozen` | only C# |  |
| `update` | `--offline` | both |  |
| `update` | `--prebuilt` | only C# |  |
| `update` | `--registry` | only C# |  |
| `update` | `--self` | only C# |  |
| `update` | `--yes` | only C# |  |
| `version` |  | only new | the C# frog has `frog --version` alone |
| `x` |  | only C# |  |
| `yank` |  | only C# |  |
| `yank` | `--registry` | only C# |  |
| `yank` | `--undo` | only C# |  |
