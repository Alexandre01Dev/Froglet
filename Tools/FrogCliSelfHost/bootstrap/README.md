# Bootstrap without an installed Froglet compiler

Use this route only when a native seed is unavailable. The ordinary build takes a native `FROG`.
The C# host is frozen at the Git commit in `managed.rev`. A full clone includes this commit.
The bootstrap extracts its CLI and the referenced projects into a new directory outside the checkout.
The host needs the .NET 10 SDK and NuGet dependencies. The native stages also need Clang.

Run these commands from the repository root in Bash on macOS or Linux.

```sh
scratch=$(mktemp -d)
bash Tools/FrogCliSelfHost/bootstrap/build.sh "$scratch/host"
export CSFROG="$scratch/host/source/Tools/FrogCli/bin/Release/net10.0/frog"
"$CSFROG" --version
export OUT="$scratch/native"
bash Tools/FrogCliSelfHost/selfcompile.sh --bootstrap --fixed-point
"$OUT/frog-next" --version
```

`stage0.flet` runs on the managed VM. It builds the first native compiler. The native stages then rebuild
the compiler and compare bytecode. A successful build of the C# host alone verifies only the first step.

To inspect the complete historical implementation, including its tests, use
`bash scripts/recover-managed.sh "$scratch/history" full`. This command only extracts files.
It leaves the current checkout and the user's installed tools alone. Older registry server builds
use the same revision. See [the build guide](../../../HANDOVER-native.md) for the offline checks.
